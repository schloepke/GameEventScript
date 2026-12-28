// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Complete, host-independent validation shared by reading, writing, and loading.
enum GesProgramValidator {
    /// Checks complete Program structure, references, debug data and resource metadata without resolving host imports.
    ///
    /// - Throws: `GesProgramFormatError` with a stable classification on failure.
    static func validate(_ p: GameEventScriptProgram) throws {
        if p.formatVersion != 1 { throw failure(.unsupportedFormatVersion) }
        if !GesNames.module(p.moduleName) { throw failure(.invalidProgram, 1) }
        if [p.stringConstants.count, p.uint16IndexLists.count, p.bindings.count, p.code.count].contains(where: { $0 > 65535 }) { throw failure(.tooManyEntries) }
        var ids: Set<UInt64> = []
        var functions: Set<String> = []
        var predicates: Set<String> = []
        var signatures: Set<String> = []
        var records: Set<String> = []
        var changeRequestTypes: Set<String> = []
        var validatedAlternatives: Set<UnsafeRawPointer> = []
        var maxRegisters: UInt16 = 0
        var maxDepth: UInt16 = 0
        var handleTypeNames: Set<String> = []
        var storeTypeNames: Set<String> = []
        var storeTypes: [(index: Int, layout: GesStoreTypeLayout)] = []
        for (index, binding) in p.bindings.enumerated() {
            let stringCount = p.stringConstants.count
            if binding.kind == .handleType {
                if Int(binding.name) >= stringCount { throw failure(.invalidStringIndex, 4, index) }
                try validateHandleTypeBinding(p, binding, index, &handleTypeNames)
                continue
            }
            if binding.kind == .storeType {
                if Int(binding.name) >= stringCount { throw failure(.invalidStringIndex, 4, index) }
                let layout = try validateStoreTypeBinding(p, binding, index, &handleTypeNames)
                storeTypeNames.insert(p.stringConstants[Int(binding.name)])
                storeTypes.append((index, layout))
                continue
            }
            let textIndices = [binding.name] + binding.argumentNames + binding.requiredTags + binding.excludedTags
            if textIndices.contains(where: { Int($0) >= stringCount }) { throw failure(.invalidStringIndex, 4, index) }
            // A group set shared with an earlier handler already passed these checks.
            if let identity = binding.tagAlternativesIdentity, !validatedAlternatives.contains(identity),
                binding.requiredTagAlternatives.contains(where: { $0.contains(where: { Int($0) >= stringCount }) })
            {
                throw failure(.invalidStringIndex, 4, index)
            }
            let name = p.stringConstants[Int(binding.name)]
            let valid: Bool
            switch binding.kind {
            case .messageHandler, .messageNameHandler: valid = GesNames.message(name)
            case .outboundMessage: valid = GesNames.type(name)
            case .function, .predicate, .exportedFunction: valid = GesNames.plain(name)
            case .record, .externalType, .changeRequestHandler: valid = GesNames.type(name)
            case .extensionCall: valid = GesNames.extensionName(name)
            case .handleType, .storeType: valid = false
            }
            if !valid { throw failure(.invalidProgram, 4, index) }
            var names: Set<String> = []
            for argument in binding.argumentNames {
                let text = p.stringConstants[Int(argument)]
                if text == "_" { continue }
                if !GesNames.plain(text) || !names.insert(text).inserted { throw failure(.invalidProgram, 4, index) }
            }
            // A message-name handler receives exactly one direct `:Message` argument under the fixed synthetic label.
            if binding.kind == .messageNameHandler, binding.argumentNames.count != 1 || !GesText.scalarEqual(p.stringConstants[Int(binding.argumentNames[0])], "message") { throw failure(.invalidProgram, 4, index) }
            // A change request handler receives the fixed `request` argument, has no ID or tags, and is unique per type.
            if binding.kind == .changeRequestHandler,
                binding.argumentNames.count != 1 || !GesText.scalarEqual(p.stringConstants[Int(binding.argumentNames[0])], "request") || binding.id != .max
                    || !binding.requiredTags.isEmpty || !binding.excludedTags.isEmpty || binding.tagAlternativesIdentity != nil || !changeRequestTypes.insert(name).inserted
            {
                throw failure(.invalidProgram, 4, index)
            }
            for tag in binding.requiredTags + binding.excludedTags { if !GesNames.plain(p.stringConstants[Int(tag)]) { throw failure(.invalidProgram, 4, index) } }
            try validateTagAlternatives(p, binding, index, &validatedAlternatives)
            try validateResolvedArguments(binding, index)
            if binding.kind == .function || binding.kind == .predicate || binding.kind == .exportedFunction {
                // An exported function shares the names and signatures of the functions.
                let signature = "\(binding.kind == .predicate):\(name)(" + binding.argumentNames.map { p.stringConstants[Int($0)] }.joined(separator: ",") + ")"
                if !signatures.insert(signature).inserted { throw failure(.invalidProgram, 4, index) }
                if binding.kind == .predicate { predicates.insert(name) } else { functions.insert(name) }
            }
            // Casts and `parse` find a Record constructor by its name, so each name has exactly one indexed binding.
            if binding.kind == .record, binding.id == .max || !records.insert(name).inserted { throw failure(.invalidProgram, 4, index) }
            let key = binding.isHandler ? (UInt64(1) << 63) | (UInt64(binding.kind.rawValue) << 32) | (UInt64(binding.name) << 16) | UInt64(binding.id) : (UInt64(binding.kind.rawValue) << 16) | UInt64(binding.id)
            if binding.id != .max, !ids.insert(key).inserted { throw failure(.duplicateBindingId, 4, index) }
            if binding.isExecutable {
                if binding.entryAddress == .max || Int(binding.entryAddress) >= p.code.count { throw failure(.invalidEntryAddress, 4, index) }
            } else if binding.entryAddress != .max {
                throw failure(.invalidEntryAddress, 4, index)
            }
            if binding.isEntryPoint {
                maxRegisters = max(maxRegisters, binding.requiredRegisterCount)
                maxDepth = max(maxDepth, binding.requiredCallStackDepth)
            }
        }
        // A store's state is a record of the Program and its root another handle type of it.
        for (index, layout) in storeTypes {
            if !records.contains(p.stringConstants[Int(layout.stateName)]) { throw failure(.invalidProgram, 4, index) }
            if layout.rooted && !handleTypeNames.contains(p.stringConstants[Int(layout.rootName)]) { throw failure(.invalidProgram, 4, index) }
        }
        if !functions.isDisjoint(with: predicates) { throw failure(.invalidProgram, 4) }
        if maxRegisters != p.requiredRegisterCount || maxDepth != p.requiredCallStackDepth { throw failure(.invalidResourceMetadata, 1) }
        if !p.stringConstants.contains(where: { GesText.scalarEqual($0, p.moduleName) }) { throw failure(.invalidStringIndex, 1) }
        // A list is validated once per role; later references only check what depends on their instruction.
        var validatedLists: [Int: Set<UInt16>?] = [:]
        // A tag or type name shared by many instructions is checked once, so that a long name cannot make validation quadratic.
        var validatedNames: Set<Int> = []
        var paths: [UInt16: (indexes: Int, records: Int, endsInElement: Bool)] = [:]
        for (index, instruction) in p.code.enumerated() { try validateInstruction(p, instruction, index, ids, handleTypeNames, storeTypeNames, &validatedLists, &validatedNames, &paths) }
        try GesProgramDebugValidator.validate(p)
        try GesProgramDebugValidator.validateOpaque(p)
        try GesProgramCallGraphValidator.validate(p)
    }

    // The resolved arguments of a message handler name distinct argument positions in ascending order
    // (specs/BinaryFormat.md#required-payloads).
    private static func validateResolvedArguments(_ binding: GesBindingSegment.Entry, _ index: Int) throws {
        let positions = binding.resolvedArguments
        if positions.isEmpty { return }
        if binding.kind != .messageHandler { throw failure(.invalidProgram, 4, index) }
        for (offset, position) in positions.enumerated() where Int(position) >= binding.argumentNames.count || (offset > 0 && position <= positions[offset - 1]) {
            throw failure(.invalidProgram, 4, index)
        }
    }

    // Each alternative group of a handler holds at least two distinct tags; a single tag belongs to requiredTags.
    // Group sets shared by several handlers (as the Program reader produces) are checked once.
    private static func validateTagAlternatives(_ p: GameEventScriptProgram, _ binding: GesBindingSegment.Entry, _ index: Int, _ validated: inout Set<UnsafeRawPointer>) throws {
        guard let identity = binding.tagAlternativesIdentity else { return }
        if !binding.isHandler { throw failure(.invalidProgram, 4, index) }
        if !validated.insert(identity).inserted { return }
        // Plain names are ASCII, so String equality in the Set equals scalar equality.
        for group in binding.requiredTagAlternatives {
            var names: Set<String> = []
            for tag in group {
                let text = p.stringConstants[Int(tag)]
                if !GesNames.plain(text) || !names.insert(text).inserted { throw failure(.invalidProgram, 4, index) }
            }
            if names.count < 2 { throw failure(.invalidProgram, 4, index) }
        }
    }

    // A handle type import: a unique type name, its four-word schema hash, the first state read or the sentinel, and no
    // ID, tags or resources (specs/BinaryFormat.md#required-payloads).
    private static func validateHandleTypeBinding(_ p: GameEventScriptProgram, _ binding: GesBindingSegment.Entry, _ index: Int, _ names: inout Set<String>) throws {
        let name = p.stringConstants[Int(binding.name)]
        if !GesNames.type(name) || binding.argumentNames.count != 4 || binding.id != .max || !binding.requiredTags.isEmpty || !binding.excludedTags.isEmpty
            || !binding.requiredTagAlternatives.isEmpty || !binding.resolvedArguments.isEmpty || binding.requiredRegisterCount != 0 || binding.requiredCallStackDepth != 0
        {
            throw failure(.invalidProgram, 4, index)
        }
        if binding.entryAddress != .max && Int(binding.entryAddress) >= p.code.count { throw failure(.invalidEntryAddress, 4, index) }
        if !names.insert(name).inserted { throw failure(.invalidProgram, 4, index) }
    }

    // An internal store type: a unique type name, the layout words of `GesStoreTypeLayout`, no ID, tags, entry or
    // resources.
    private static func validateStoreTypeBinding(_ p: GameEventScriptProgram, _ binding: GesBindingSegment.Entry, _ index: Int, _ names: inout Set<String>) throws -> GesStoreTypeLayout {
        let name = p.stringConstants[Int(binding.name)]
        if !GesNames.type(name) || binding.argumentNames.count != GesStoreTypeLayout.wordCount || binding.id != .max || binding.entryAddress != .max || !binding.requiredTags.isEmpty
            || !binding.excludedTags.isEmpty || !binding.requiredTagAlternatives.isEmpty || !binding.resolvedArguments.isEmpty || binding.requiredRegisterCount != 0
            || binding.requiredCallStackDepth != 0
        {
            throw failure(.invalidProgram, 4, index)
        }
        let layout = GesStoreTypeLayout.read(binding.argumentNames)
        let strings = p.stringConstants.count
        let valid =
            Int(layout.stateName) < strings && GesNames.type(p.stringConstants[Int(layout.stateName)])
            && layout.flags & ~GesStoreTypeLayout.knownFlags == 0
            && (!layout.parted || layout.rooted)
            && (layout.rooted ? Int(layout.rootName) < strings && GesNames.type(p.stringConstants[Int(layout.rootName)]) : layout.rootName == GesStoreTypeLayout.noRoot)
            && validStoreKey(!layout.rooted, layout.flags & GesStoreTypeLayout.idText != 0, layout.idMinimum, layout.idMaximum, layout.idMaxLength)
            && validStoreKey(layout.parted, layout.flags & GesStoreTypeLayout.partText != 0, layout.partMinimum, layout.partMaximum, layout.partMaxLength)
            && layout.entryBytes >= 8 + ownKeyBytes(layout)
        if !valid || !names.insert(name).inserted { throw failure(.invalidProgram, 4, index) }
        return layout
    }

    // The bytes of the store's own key at its largest, the id or the part; a root adds its own, which another binding holds.
    private static func ownKeyBytes(_ layout: GesStoreTypeLayout) -> Int64 {
        if layout.rooted { return !layout.parted ? 0 : layout.flags & GesStoreTypeLayout.partText != 0 ? 2 + Int64(layout.partMaxLength) : 8 }
        return layout.flags & GesStoreTypeLayout.idText != 0 ? 2 + Int64(layout.idMaxLength) : 8
    }

    // A key that is present is a Text with a positive maximum or an integer range; one that is absent is all zero.
    private static func validStoreKey(_ present: Bool, _ text: Bool, _ minimum: Int64, _ maximum: Int64, _ maxLength: UInt32) -> Bool {
        if !present { return !text && minimum == 0 && maximum == 0 && maxLength == 0 }
        return text ? minimum == 0 && maximum == 0 && maxLength > 0 : minimum <= maximum && maxLength == 0
    }

    // Whether an `@Name`, `@Name(:P)`, `@Name~` or `@Name(:P)~` type operand names a handle type binding; nil for any
    // other type name.
    private static func isHandleTypeOperand(_ text: String, _ handleTypeNames: Set<String>) -> Bool? {
        // A lowercase `@name` is a handle meta member such as `@id` or `@cached`, not a handle type name.
        let bytes = Array(text.utf8.prefix(2))
        guard bytes.count == 2, bytes[0] == UInt8(ascii: "@"), !(UInt8(ascii: "a")...UInt8(ascii: "z")).contains(bytes[1]) else { return nil }
        var name = text.utf8.last == UInt8(ascii: "~") ? Substring(text.unicodeScalars.dropFirst().dropLast()) : Substring(text.unicodeScalars.dropFirst())
        if let open = name.firstIndex(of: "(") {
            let afterOpen = name.index(after: open)
            guard name.last == ")", afterOpen < name.endIndex, name[afterOpen] == ":" else { return false }
            let start = name.index(after: afterOpen)
            let end = name.index(before: name.endIndex)
            guard start < end, GesText.isUpperName(String(name[start..<end])) else { return false }
            name = name[..<open]
        }
        // The host owns the built-in `@Transaction` and `@Conflict`, which need no binding.
        if name == Substring(GesHandleType.transactionTypeName) || name == Substring(GesHandleType.conflictTypeName) { return true }
        return handleTypeNames.contains(String(name))
    }

    // The DU word of a watching send (specs/Bytecode.md#deferred-send-instructions): the CU register only when named, reserved bits zero.
    private static func validWatchOperands(_ p: GameEventScriptProgram, _ i: GesBytecodeInstruction) -> Bool {
        let word = i.d
        let condition = word & GesWatchWord.conditionMask
        let named = word & GesWatchWord.named != 0
        let entryEvent = condition <= GesWatchCondition.removal.rawValue
        let bound = Int(word >> GesWatchWord.boundShift)
        if condition > GesWatchCondition.result.rawValue || word & 0x00c0 != 0 || !named && i.c != 0 { return false }
        if i.modifiers & 0x20 != 0 && (!entryEvent || !named) { return false }
        if word & GesWatchWord.store != 0 && !entryEvent { return false }
        if bound == 0 { return true }
        return entryEvent && i.modifiers & 0x80 == 0 && Int(i.word2) < p.uint16IndexLists.count && bound <= p.uint16IndexLists[Int(i.word2)].count
    }

    static func failure(_ code: GesProgramFormatErrorCode, _ section: UInt16? = nil, _ entry: Int? = nil) -> GesProgramFormatError { .init(code, sectionType: section, entryIndex: entry) }

    static func validateInstruction(
        _ p: GameEventScriptProgram,
        _ i: GesBytecodeInstruction,
        _ index: Int,
        _ ids: Set<UInt64>,
        _ handleTypeNames: Set<String>,
        _ storeTypeNames: Set<String>,
        _ validatedLists: inout [Int: Set<UInt16>?],
        _ validatedNames: inout Set<Int>,
        _ paths: inout [UInt16: (indexes: Int, records: Int, endsInElement: Bool)]
    ) throws {
        if !validModifiers(i) { throw failure(.invalidOperand, 16, index) }
        if i.opcode.isResultSend {
            let watch = i.opcode.isWatchSend
            if !i.opcode.isNamedSend && !watch && i.c != 0 || !watch && i.d != 0 || i.modifiers & 0x40 == 0 && i.a != 0
                || i.modifiers & 0x80 != 0 && i.word2 != 0 || (i.opcode == .emitInstant || i.opcode == .publishInstant) && i.b != 0 || watch && !validWatchOperands(p, i)
            {
                throw failure(.invalidOperand, 16, index)
            }
        } else if [.iteratorCreate, .iteratorCreateOrJump].contains(i.opcode) {
            if i.payload != 0 || i.opcode == .iteratorCreate && i.word2 != 0 { throw failure(.invalidOperand, 16, index) }
        } else if i.opcode == .iteratorNext {
            if i.payload != 0 { throw failure(.invalidOperand, 16, index) }
        } else if [.move, .add, .subtract, .multiply, .divide, .power, .integerDivide, .modulo, .remainder, .min, .max, .negate, .abs, .clamp].contains(i.opcode) {
            if i.opcode == .clamp ? i.payload & ~UInt64(0xffff) != 0 : i.payload != 0 { throw failure(.invalidOperand, 16, index) }
        } else if i.opcode.isTransaction {
            if !validTransactionOperands(i) { throw failure(.invalidOperand, 16, index) }
        } else if i.opcode == .parseLiteral {
            if i.word2 != 0 || i.payload != 0 { throw failure(.invalidOperand, 16, index) }
        }
        if i.opcode == .cartesian && i.payload != 0 { throw failure(.invalidOperand, 16, index) }
        if (i.opcode == .subscribe || i.opcode == .unsubscribe) && (i.a != 2 && i.word2 != 0 || i.b != 0 || i.c != 0 || i.d != 0 || i.a > 2) {
            throw failure(.invalidOperand, 16, index)
        }
        if i.opcode == .cancelTimers && (i.word2 != 0 || i.b != 0 || i.c != 0 || i.d != 0 || i.a > 2 || i.a != 0 && i.word1 != 0) { throw failure(.invalidOperand, 16, index) }
        // A repeated keyed block continues at its own commit, which lies after the begin.
        if i.opcode == .transactionBegin && i.modifiers & 0x40 != 0
            && (Int(i.word2) <= index || Int(i.word2) >= p.code.count || p.code[Int(i.word2)].opcode != .transactionCommit)
        {
            throw failure(.invalidOperand, 16, index)
        }
        if [.createVector, .createPoint].contains(i.opcode) && !(0...3).contains(i.signedWord1) { throw failure(.invalidOperand, 16, index) }
        if [.constructData, .splitText].contains(i.opcode) && (i.b != 0 || i.c != 0 || i.d != 0 || i.opcode == .splitText && (i.a > 1 || i.a == 1 && i.word2 != 0)) { throw failure(.invalidOperand, 16, index) }
        for (position, operand) in i.operands.enumerated() {
            if operand.isRegister {
                if i.register(operand, position) == .max { throw failure(.invalidOperand, 16, index) }
            } else if operand.isAddress {
                if Int(i.address(operand)) >= p.code.count { throw failure(.invalidJumpAddress, 16, index) }
            } else if operand == .storeName {
                if Int(i.word1) >= p.stringConstants.count { throw failure(.invalidStringIndex, 16, index) }
                // An internal store has a StoreType binding, an external handle type its HandleType binding; the host's
                // log @Transaction and its @Conflict need none.
                let storeName = p.stringConstants[Int(i.word1)]
                if !storeTypeNames.contains(storeName) && !handleTypeNames.contains(storeName) && storeName != GesHandleType.transactionTypeName
                    && storeName != GesHandleType.conflictTypeName
                {
                    throw failure(.invalidOperand, 16, index)
                }
            } else if operand == .changePath {
                if Int(i.c) >= p.stringConstants.count { throw failure(.invalidStringIndex, 16, index) }
                // A path shared by many instructions is read once. One name is a whole field, which a verb of an external type may
                // name this way, but which holds no records whose defaults a store would learn.
                if paths[i.c] == nil {
                    guard let (path, indexes) = GesChangePath.parseTemplate(p.stringConstants[Int(i.c)]) else { throw failure(.invalidOperand, 16, index) }
                    paths[i.c] = (indexes, path.lastStep, path.endsInElement)
                }
                if i.d == GesPathVerb.defaults || i.d == GesPathVerb.setDefaults, paths[i.c]!.1 == 0 { throw failure(.invalidOperand, 16, index) }
                let verb = GesChangeVerb(pathVerb: i.d)
                if paths[i.c]!.endsInElement && (verb == .append || verb == .removeFirst) { throw failure(.invalidOperand, 16, index) }
            } else if operand == .typeName && i.opcode == .loadType {
                if Int(i.word1) >= p.stringConstants.count { throw failure(.invalidStringIndex, 16, index) }
                // A type value is stored as its canonical reference text, such as `:Quantity(m)` or `@Unit`; source writes no List
                // type, which only documents and `parse` read.
                let reference = p.stringConstants[Int(i.word1)]
                guard let parts = GesTypeReferenceText.parse(reference), parts.category != .list, parts.text.unicodeScalars.elementsEqual(reference.unicodeScalars) else {
                    throw failure(.invalidOperand, 16, index)
                }
            } else if operand.isString {
                let stringIndex = operand == .customTypeName ? i.word2 : i.word1
                if Int(stringIndex) >= p.stringConstants.count { throw failure(.invalidStringIndex, 16, index) }
                // Casts and checks name handle types as `@Name` or `@Name~`, which need a handle type binding of that name.
                if operand == .customTypeName, i.opcode == .castCustom || i.opcode == .checkCustomType, let known = isHandleTypeOperand(p.stringConstants[Int(stringIndex)], handleTypeNames) {
                    if !known { throw failure(.invalidOperand, 16, index) }
                    continue
                }
                // Store reads name a handle type binding as `@Name` or `@Name(:P)`, without `~`.
                if operand == .customTypeName, i.opcode.isStoreRead {
                    let storeName = p.stringConstants[Int(stringIndex)]
                    if isHandleTypeOperand(storeName, handleTypeNames) != true || storeName.utf8.last == UInt8(ascii: "~") { throw failure(.invalidOperand, 16, index) }
                    continue
                }
                // `h.root` of a type with a root names its root type as the member `@Root`, which needs a handle type binding.
                if operand == .memberName, i.opcode == .memberAccess, let known = isHandleTypeOperand(p.stringConstants[Int(stringIndex)], handleTypeNames) {
                    if !known || p.stringConstants[Int(stringIndex)].utf8.last == UInt8(ascii: "~") { throw failure(.invalidOperand, 16, index) }
                    continue
                }
                if operand == .tag || operand == .customTypeName {
                    let checked = Int(stringIndex) << 1 | (operand == .tag ? 0 : 1)
                    if !validatedNames.contains(checked) {
                        let text = p.stringConstants[Int(stringIndex)]
                        if operand == .tag && !GesNames.plain(text) || operand == .customTypeName && !GesNames.type(text) { throw failure(.invalidOperand, 16, index) }
                        validatedNames.insert(checked)
                    }
                }
            } else if operand.isList {
                let listIndex = Int(i.list(operand))
                if listIndex >= p.uint16IndexLists.count { throw failure(.invalidListIndex, 16, index) }
                let key = listIndex << 8 | Int(operand.rawValue)
                if let known = validatedLists[key] {
                    if let members = known, members.contains(i.word1) { throw failure(.invalidOperand, 16, index) }
                    continue
                }
                let values = p.uint16IndexLists[listIndex]
                var members: Set<UInt16>?
                if operand == .targetRegisterList {
                    var targets = Set<UInt16>()
                    for value in values where !targets.insert(value).inserted { throw failure(.invalidOperand, 16, index) }
                    if values.isEmpty || targets.contains(i.word1) { throw failure(.invalidOperand, 16, index) }
                    members = targets
                }
                if operand == .sourceRegisterList && values.count < 2 { throw failure(.invalidOperand, 16, index) }
                validatedLists[key] = .some(members)
                var seen: Set<String> = []
                for (element, value) in p.uint16IndexLists[listIndex].enumerated() {
                    if !operand.isTextList {
                        if value == .max { throw failure(.invalidOperand, 16, index) }
                        continue
                    }
                    if Int(value) >= p.stringConstants.count { throw failure(.invalidStringIndex, 16, index) }
                    let text = p.stringConstants[Int(value)]
                    if operand == .messageShapeList && element == 0 {
                        if !GesNames.type(text) { throw failure(.invalidOperand, 16, index) }
                        continue
                    }
                    if text != "_" && !GesNames.plain(text) { throw failure(.invalidOperand, 16, index) }
                    if operand != .keyNameList && text != "_", !seen.insert(text).inserted { throw failure(.invalidOperand, 16, index) }
                }
            } else {
                switch operand {
                // Handles are a value kind only; Programs check handle types by name, never by kind operand.
                case .typeKind: if GesBytecodeTypeKind(rawValue: i.word2) == nil || i.word2 == GesBytecodeTypeKind.handle.rawValue { throw failure(.invalidOperand, 16, index) }
                case .patternKind: if GesBytecodePatternKind(rawValue: i.a) == nil { throw failure(.invalidOperand, 16, index) }
                case .seriesKind: if GesBytecodeSeriesKind(rawValue: i.word2) == nil { throw failure(.invalidOperand, 16, index) }
                case .outboundMessage, .recordReference, .externalReference:
                    let kind: GesBinaryBindKind = operand == .outboundMessage ? .outboundMessage : operand == .recordReference ? .record : i.opcode == .callExternal ? .extensionCall : .externalType
                    let id = operand == .outboundMessage && !i.opcode.isResultSend ? i.word0 : i.word1
                    if !ids.contains(UInt64(kind.rawValue) << 16 | UInt64(id)) { throw failure(.invalidOperand, 16, index) }
                default: break
                }
            }
        }
        if i.opcode == .transactionPath && i.d != GesPathVerb.defaults {
            // One register for each index, and with CheckedCast the uncast one; or one default record for each record of the path.
            let path = paths[i.c]!
            let registers = i.d == GesPathVerb.setDefaults ? path.records : path.indexes + (i.modifiers & 0x40 != 0 ? 1 : 0)
            if p.uint16IndexLists[Int(i.b)].count != registers { throw failure(.invalidOperand, 16, index) }
        }
        if i.opcode == .failure {
            // Only the creation with details reads a second register.
            guard GesFailureMode(rawValue: i.a) != nil, i.b == 0, i.c == 0, i.d == 0, i.a == GesFailureMode.createWithDetails.rawValue || i.word2 == 0 else { throw failure(.invalidOperand, 16, index) }
        }
        if i.opcode == .constructData {
            let type = p.stringConstants[Int(i.word1)]
            if type != "handlerSet" && p.uint16IndexLists[Int(i.a)].count > GesLiteralForms.maxParameters { throw failure(.invalidOperand, 16, index) }
            let labels = p.uint16IndexLists[Int(i.a)].map { p.stringConstants[Int($0)] }
            if type == "vector" || type == "point" || type == "type" || !GesLiteralForms.types.contains(type) || GesLiteralForms.positions(type, labels) == nil || labels.count != p.uint16IndexLists[Int(i.word2)].count {
                throw failure(.invalidOperand, 16, index)
            }
        }
    }

    // The bits each opcode defines in its Modifiers byte (specs/Bytecode.md#modifiers); every other bit must be zero.
    private static let modifierMasks: [UInt8] = {
        var masks = [UInt8](repeating: 0, count: 256)

        func set(_ mask: UInt8, _ opcodes: [GesBytecodeOpCode]) {
            for opcode in opcodes { masks[Int(opcode.rawValue)] = mask }
        }

        set(GesBytecodeInstruction.unitFieldMask, [.loadInteger, .loadFloat, .stageInteger, .stageFloat, .castUnit, .checkUnit])
        set(0x20, [.call, .callExternal])  // NormalizeResultAsPredicate
        set(0x40, [.move, .add, .subtract, .multiply, .divide, .power, .integerDivide, .modulo, .remainder, .min, .max, .negate, .abs, .clamp])  // Numeric
        set(GesBytecodeInstruction.keepFailureFlag, [.cast])
        set(0x40, [.parseLiteral])  // Strict
        set(0x20, [.keysOfStore, .valuesOfStore, .entriesOfStore, .keysOfParts, .valuesOfParts, .entriesOfParts])  // Iterate
        set(iteratorModeMask, [.iteratorCreate, .iteratorCreateOrJump])
        set(0x20, [.iteratorNext])  // Components
        set(0xc0, [.emitInstant, .emitAfter, .publishInstant, .publishAfter])  // WithTags, Indirect
        set(0xe0, [.emitNamed, .publishNamed, .emitOn, .publishOn])  // Repeat, WithTags, Indirect
        set(0x60, [.transactionBegin])  // Overwrite, Keyed
        set(0x60, [.transactionStore])  // Element, CheckedCast
        set(0x40, [.transactionPath])  // CheckedCast
        set(0x20, [.transactionArithmetic, .makeHandle])  // Element
        set(0x20, [.transactionCommit])  // WithHandle
        return masks
    }()

    // The iterator creation mode field (bits 5...7, modes 0...6).
    private static let iteratorModeMask: UInt8 = 0xe0

    // Only defined bits are set, a unit field holds a defined UnitId, an iterator mode field one of the modes 0...6, and a cast
    // keeps failures only where it would give a value for one.
    private static func validModifiers(_ i: GesBytecodeInstruction) -> Bool {
        let mask = modifierMasks[Int(i.opcode.rawValue)]
        if i.modifiers & ~mask != 0 { return false }
        if mask == GesBytecodeInstruction.unitFieldMask { return GesQuantityUnit(unitID: i.modifiers) != nil }
        if i.opcode == .cast { return i.modifiers == 0 || GesBytecodeTypeKind(rawValue: i.word2)?.castGivesValue == true }
        return mask != iteratorModeMask || i.modifiers != iteratorModeMask
    }

    // The words a transaction instruction leaves unused are zero, its verb and reason are known and an element names a field.
    private static func validTransactionOperands(_ i: GesBytecodeInstruction) -> Bool {
        let element = i.modifiers & 0x20 != 0
        switch i.opcode {
        case .transactionBegin:
            // A keyed begin reads its key from X and jumps to its commit at Y on a repeat.
            return i.word0 == 0 && i.payload == 0 && (i.modifiers & 0x40 != 0 || i.word1 == 0 && i.word2 == 0)
        case .transactionArithmetic:
            return i.word0 == 0 && i.c != .max && (element || i.b == 0) && i.d <= GesTransactionOperator.lower.rawValue
        case .transactionStore:
            let checkedCast = i.modifiers & 0x40 != 0
            return i.word0 == 0 && (element ? i.c != .max : i.b == 0) && (checkedCast || i.d == 0)
        case .transactionVerb:
            if i.word0 != 0 || i.b != 0 && i.d != GesTransactionVerbKind.append.rawValue { return false }
            switch GesTransactionVerbKind(rawValue: i.d) {
            case .append: return i.c != .max && i.b != 0
            case .removeFirst: return i.a == 0 && i.c != .max
            case .setDefaults, .removeEntry, .removeParts: return i.a == 0 && i.c == 0
            case .removeStore: return i.word2 == 0 && i.a == 0 && i.c == 0
            case .reject: return i.word1 == 0 && i.word2 == 0 && i.a == 0 && (GesTransactionReason.storageLimit.rawValue...GesTransactionReason.notOwned.rawValue).contains(i.c)
            case nil: return false
            }
        case .transactionPath:
            if i.word0 != 0 || i.modifiers & 0x40 != 0 && i.d != GesChangeVerb.set.pathVerb { return false }
            switch i.d {
            case GesPathVerb.defaults: return i.a == 0 && i.b == 0
            case GesPathVerb.setDefaults: return i.word2 == 0
            default: return GesChangeVerb(pathVerb: i.d).map { $0 != .removeFirst || i.a == 0 } ?? false
            }
        case .transactionNext:
            return i.payload == 0
        case .transactionDefaults, .transactionReplace:
            return i.word0 == 0 && i.payload == 0
        case .transactionCommit:
            return (element || i.word0 == 0) && i.word1 == 0 && i.word2 == 0 && i.payload == 0
        case .makeHandle:
            return i.b == 0 && i.c == 0 && i.d == 0 && (element || i.a == 0)
        default:
            return i.word2 == 0 && i.payload == 0
        }
    }

    static func validateFrame(_ p: GameEventScriptProgram, _ i: GesBytecodeInstruction, _ index: Int, _ length: Int, _ lists: GesProgramListMembers) throws {
        for (position, operand) in i.operands.enumerated() {
            if operand.isRegister && Int(i.register(operand, position)) >= length { throw failure(.invalidOperand, 16, index) }
            if operand.isList && !operand.isTextList && lists.max(Int(i.list(operand))) >= length { throw failure(.invalidOperand, 16, index) }
        }

    }
}

extension GesOperand {
    var isRegister: Bool { self != .outboundMessage && (rawValue <= Self.auxDRegister.rawValue || self == .faceRegister) }
    var isAddress: Bool { (Self.jumpTarget.rawValue...Self.valueEntry.rawValue).contains(rawValue) }
    var isString: Bool { (Self.string.rawValue...Self.changePath.rawValue).contains(rawValue) && self != .typeKind && self != .patternKind && self != .seriesKind }
    var isList: Bool { (Self.messageShapeList.rawValue...Self.tagRegisterList.rawValue).contains(rawValue) }
    var isTextList: Bool { self == .messageShapeList || self == .argumentNameList || self == .keyNameList }
}

extension GesBytecodeInstruction {
    var operands: [GesOperand] {
        // Normal iterators reuse the fixed operand table instead of allocating a dynamic list.
        if (opcode == .iteratorCreate || opcode == .iteratorCreateOrJump) && modifiers == 0 { return opcode.operands }
        if [.iteratorCreate, .iteratorCreateOrJump].contains(opcode) {
            let mode = modifiers >> 5
            let source: GesOperand = mode == 0 || mode == 6 ? .collectionRegister : .sourceRegisterList
            return opcode == .iteratorCreate ? [.targetRegister, source] : [.targetRegister, source, .jumpTarget]
        }
        if opcode == .iteratorNext && modifiers & 32 != 0 { return [.targetRegisterList, .iteratorRegister, .jumpTarget] }
        if opcode.isResultSend {
            var result: [GesOperand] = [.targetRegister]
            result += modifiers & 0x80 != 0 ? [.messageRegister] : [.outboundMessage, .argumentRegisterList]
            if modifiers & 0x40 != 0 { result.append(.tagRegisterList) }
            if opcode == .emitAfter || opcode == .publishAfter { result.append(.auxBRegister) }
            if opcode.isNamedSend { result += [.auxBRegister, .auxCRegister] }
            if opcode.isWatchSend {
                result.append(.auxBRegister)
                if d & GesWatchWord.named != 0 { result.append(.auxCRegister) }
                result.append(.watchCondition)
            }
            return result
        }
        if (opcode == .subscribe || opcode == .unsubscribe) && a == 2 { return [.targetRegister, .sourceRegister, .rightRegister, .countImmediate] }
        if opcode == .failure && a == GesFailureMode.createWithDetails.rawValue { return opcode.operands + [.rightRegister] }
        if opcode == .cancelTimers && a == 0 { return [.targetRegister, .sourceRegister, .countImmediate] }
        if opcode.isTransaction { return transactionOperands }
        if opcode == .hasPattern || opcode == .takePattern {
            if a == 1 { return opcode.operands + [.countImmediate, .faceRegister] }
            if a == 0 { return opcode.operands + [.countImmediate] }
        }
        return opcode.operands
    }

    // The flag- and verb-dependent transaction layouts (C# `GesOpcodePrinter`).
    private var transactionOperands: [GesOperand] {
        let element = modifiers & 0x20 != 0
        switch opcode {
        case .transactionArithmetic: return element ? opcode.operands + [.auxBRegister] : opcode.operands
        case .transactionStore:
            var result = opcode.operands
            if element { result.append(.auxBRegister) }
            if modifiers & 0x40 != 0 { result.append(.auxDRegister) }
            return result
        case .transactionVerb:
            switch GesTransactionVerbKind(rawValue: d) {
            case .append: return [.verbKind, .storeName, .objectRegister, .valueRegister, .fieldImmediate, .countImmediate]
            case .removeFirst: return [.verbKind, .storeName, .objectRegister, .fieldImmediate]
            case .setDefaults, .removeEntry, .removeParts: return [.verbKind, .storeName, .objectRegister]
            case .removeStore: return [.verbKind, .storeName]
            default: return opcode.operands
            }
        case .transactionPath:
            switch d {
            case GesChangeVerb.removeFirst.pathVerb: return [.pathVerb, .storeName, .objectRegister, .changePath, .indexRegisterList]
            case GesPathVerb.defaults: return [.pathVerb, .storeName, .changePath, .jumpTarget]
            case GesPathVerb.setDefaults: return [.pathVerb, .storeName, .changePath, .recordRegisterList, .countImmediate]
            default: return opcode.operands
            }
        case .transactionBegin: return modifiers & 0x40 != 0 ? [.sourceRegister, .jumpTarget] : []
        case .transactionCommit: return element ? [.targetRegister] : []
        case .makeHandle: return element ? opcode.operands + [.auxARegister] : opcode.operands
        default: return opcode.operands
        }
    }

    func register(_ operand: GesOperand, _ position: Int) -> UInt16 {
        switch operand {
        case .targetRegister, .outboundMessage: word0
        case .rightRegister, .objectRegister, .itemRegister, .keyRegister, .indexRegister, .defaultRegister, .needleRegister, .toRegister, .minimumRegister: word2
        case .valueRegister, .auxItemBindingRegister, .stepRegister, .maximumRegister, .auxARegister: a
        case .itemBindingRegister: position >= 3 ? a : word2
        case .weightRegister: opcode == .takeWeighted ? a : word2
        case .auxBRegister, .faceRegister: b
        case .auxCRegister: c
        case .auxDRegister: d
        default: word1
        }
    }

    func address(_ operand: GesOperand) -> UInt16 {
        switch operand {
        case .projectionEntry, .keyEntry: a
        case .valueEntry: b
        default: word2
        }
    }

    func string(_ operand: GesOperand) -> UInt16 { operand == .customTypeName ? word2 : operand == .changePath ? c : word1 }

    func list(_ operand: GesOperand) -> UInt16 {
        switch operand {
        case .sourceRegisterList: word1
        case .targetRegisterList: word0
        case .messageShapeList where opcode == .loadMessage: word1
        case .keyNameList: word1
        case .argumentNameList where opcode == .constructData: a
        case .captureRegisterList, .indexRegisterList, .recordRegisterList: b
        case .tagRegisterList where opcode.isResultSend: a
        case .tagRegisterList where opcode == .emitMessageWithTags || opcode == .publishMessageWithTags: word1
        default: word2
        }
    }
}

/// ASCII grammars used at the binary boundary; no Unicode normalization is applied.
