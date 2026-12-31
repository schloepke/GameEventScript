// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Lowering of handle types: parameter and field checks, `is @Name`, identity members and state reads, as
// GesCompilerHandles of the C# compiler (specs/Language.md#handles, specs/Bytecode.md#canonical-opcode-field-map).
extension GesCompiler {
    // A parameter or field of a handle type keeps a matching handle and turns any other value into nothing.
    func handleTypeCast(_ d: Int, _ value: Int, _ typeName: String, _ r: GesRoutinePlan) {
        let alternatives = GesHandleTypeNames.alternatives(typeName)
        if alternatives.count == 1 {
            namedHandleTypes.insert(GesHandleTypeNames.split(typeName).name)
            r.emit(.castCustom, d, value, builder.text(typeName))
            return
        }
        let matches = r.temporary()
        if GesHandleTypeNames.hasProjection(typeName) {
            // Each alternative gives its own view, so a matching value casts to the alternative it matched.
            var labels: [Int] = []
            for alternative in alternatives {
                namedHandleTypes.insert(GesHandleTypeNames.split(alternative).name)
                r.emit(.checkCustomType, matches, value, builder.text(alternative))
                labels.append(r.emit(.jumpIfTrue, 0, matches))
            }
            r.emit(.loadNothing, d)
            var ends = [r.emit(.jump)]
            for (index, alternative) in alternatives.enumerated() {
                r.mark([labels[index]])
                r.emit(.castCustom, d, value, builder.text(alternative))
                if index < alternatives.count - 1 { ends.append(r.emit(.jump)) }
            }
            r.mark(ends)
            return
        }
        var keep: [Int] = []
        for alternative in alternatives {
            namedHandleTypes.insert(GesHandleTypeNames.split(alternative).name)
            r.emit(.checkCustomType, matches, value, builder.text(alternative))
            keep.append(r.emit(.jumpIfTrue, 0, matches))
        }
        r.emit(.loadNothing, d)
        let done = r.emit(.jump)
        r.mark(keep)
        if d != value { r.emit(.move, d, value) }
        r.mark([done])
    }

    // `@X[:count]` and the other store reads, with a root those of one root's parts (specs/Language.md#stores). Reads of
    // values or entries read states, so the type's binding needs a resolver at the first of them.
    // `iterate` writes an iterator that reads the store lazily, or Nothing, instead of a List; `selector` replaces the read.
    func storeReadExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope, iterate: Bool = false, selector: GesStoreSelector? = nil) throws {
        guard case .storeRead(let typeName, let rootExpression, let sourceRead) = e.kind else { preconditionFailure() }
        let read = selector ?? sourceRead
        let name = GesHandleTypeNames.split(typeName).name
        switch read {
        case .entryBytes:
            namedHandleTypes.insert(name)
            r.emit(.loadInteger, d, payload: .init(bits: UInt64(bitPattern: entryBytes(handleTypes[name]!))))
            return
        case .bytes:
            namedHandleTypes.insert(name)
            r.emit(.storeBytes, d, builder.text(name))
            return
        default: break
        }
        let root = try rootExpression.map { try expression($0, r, scope) }
        let opcode: GesBytecodeOpCode
        switch read {
        case .count: opcode = root == nil ? .countStore : .countParts
        case .keys: opcode = root == nil ? .keysOfStore : .keysOfParts
        case .values: opcode = root == nil ? .valuesOfStore : .valuesOfParts
        case .entries: opcode = root == nil ? .entriesOfStore : .entriesOfParts
        case .bytes, .entryBytes: preconditionFailure()
        }
        storeRead(opcode, d, root, typeName, r, iterate: iterate)
    }

    // An assembled or source store read; an assembled one names its type like a source one when the module declares it.
    func storeRead(_ opcode: GesBytecodeOpCode, _ d: Int, _ root: Int?, _ typeName: String, _ r: GesRoutinePlan, iterate: Bool = false) {
        let name = GesHandleTypeNames.split(typeName).name
        if typeName.hasPrefix("@"), handleTypes[name] != nil { namedHandleTypes.insert(name) }
        var payload: UInt64 = 0
        if [.valuesOfStore, .entriesOfStore, .valuesOfParts, .entriesOfParts].contains(opcode) {
            builder.handleStateReads.append([name])
            payload = UInt64(builder.handleStateReads.count)
        }
        r.emit(opcode, d, root ?? 0, builder.text(typeName), payload: .init(bits: payload), flags: iterate ? 0x20 : 0)
    }

    // A store read of keys, values or entries that only feeds one iterator reads the store lazily: its register holds
    // that iterator, or Nothing, instead of a List (specs/Language.md#lazy-store-reads).
    func tryEmitLazyStoreSource(_ source: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope) throws -> Int? {
        if case .name(let name) = source.kind, let binding = scope.get(name) {
            try emitDeferredStoreRead(binding, r, scope, iterate: true)
            return isLazyStoreSource(binding, r) ? binding : nil
        }
        guard case .storeRead(_, _, let read) = source.kind, [.keys, .values, .entries].contains(read) else { return nil }
        let d = r.temporary()
        try storeReadExpression(source, d, r, scope, iterate: true)
        r.lazyStoreSources.insert(d)
        return d
    }

    func isLazyStoreSource(_ source: Int, _ r: GesRoutinePlan) -> Bool { r.lazyStoreSources.contains(source) }

    // Opens an iterator over source or jumps when source has none; a lazy store read already is that iterator.
    func iteratorCreateOrJump(_ iterator: Int, _ source: Int, _ r: GesRoutinePlan) -> (iterator: Int, jump: Int) {
        guard r.lazyStoreSources.remove(source) != nil else { return (iterator, r.emit(.iteratorCreateOrJump, iterator, source)) }
        return (source, r.emit(.jumpIfNothing, 0, source))
    }

    // `is @Name` and `is @Name~` check the handle type and, with `~`, a carried version.
    func handleTypeCheck(_ d: Int, _ value: Int, _ typeName: String, _ r: GesRoutinePlan) {
        namedHandleTypes.insert(GesHandleTypeNames.split(typeName).name)
        r.emit(.checkCustomType, d, value, builder.text(typeName))
    }

    // The meta members `h.@...` read the identity and the local view of a handle without its state; any other member
    // of a statically typed handle reads its state, which the binding of each possible type locates.
    func handleMemberAccess(_ target: GesExpression, _ member: String, _ d: Int, _ value: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard let typeName = staticTypeName(target, scope), GesHandleTypeNames.isHandleType(typeName) else {
            r.emit(.memberAccess, d, builder.text(member), value)
            return
        }
        switch member {
        case "@id":
            // A type with a root and without a part holds its root's id as its own, so its identity reads as a root
            // without a part. An id of several values reads as its value, which the host's type gives, so like a state
            // read it needs the type registered (specs/Language.md#handle-meta-members).
            let idKey = GesHandleTypeNames.hasRootWithoutPart(typeName, handleTypes) ? "@rootId" : "@id"
            if let idTypes = GesHandleTypeNames.idValueTypes(typeName, handleTypes) {
                for name in idTypes { namedHandleTypes.insert(name) }
                builder.handleStateReads.append(idTypes)
                r.emit(.memberAccess, d, builder.text(idKey), value, payload: .init(bits: UInt64(builder.handleStateReads.count)))
            } else {
                r.emit(.memberAccess, d, builder.text(idKey), value)
            }
        case "@root":
            if let root = GesHandleTypeNames.commonRoot(typeName, handleTypes) {
                namedHandleTypes.insert(root.name)
                r.emit(.memberAccess, d, builder.text("@" + root.name), value)
            } else {
                r.emit(.memberAccess, d, builder.text(member), value)
            }
        case "@version", "@part", "@cached", "@resolved", "@missing":
            for name in GesHandleTypeNames.names(typeName) { namedHandleTypes.insert(name) }
            r.emit(.memberAccess, d, builder.text(member), value)
        default:
            let names = GesHandleTypeNames.names(typeName)
            for name in names { namedHandleTypes.insert(name) }
            var stateTarget = value
            // A parameter already holds its view; a handle from elsewhere, such as a Record field a message delivered,
            // takes the static view first, so the read never sees more than the type allows.
            if GesHandleTypeNames.hasProjection(typeName) && !target.isName {
                stateTarget = r.temporary()
                handleTypeCast(stateTarget, value, typeName, r)
            }
            builder.handleStateReads.append(names)
            r.emit(.memberAccess, d, builder.text(member), stateTarget, payload: .init(bits: UInt64(builder.handleStateReads.count)))
        }
    }

    // `h as :State` and `h as :P` of a statically typed handle read the state of the alternatives with that state schema
    // or projection, which the returned names carry as the resolver duty. `c as :P` of any other value projects a Record
    // with a projection of a handle type's state, which the Program names so that the host links the schema it was
    // compiled against; it reads no state and needs no resolver.
    func noteHandleStateCast(_ value: GesExpression, _ type: String, _ scope: GesScope) -> [String]? {
        if let typeName = staticTypeName(value, scope), GesHandleTypeNames.isHandleType(typeName) {
            var reads: [String]?
            for name in GesHandleTypeNames.names(typeName) {
                if let handle = handleTypes[name], handle.stateName == type || handle.findProjection(type) != nil {
                    namedHandleTypes.insert(name)
                    reads = (reads ?? []) + [name]
                }
            }
            return reads
        }
        for name in handleTypeOrder where handleTypes[name]?.findProjection(type) != nil {
            namedHandleTypes.insert(name)
            return nil
        }
        return nil
    }

    // The static type of an expression as far as handle lowering needs it: bindings with a declared type, record and
    // schema type fields, `h.@root` of types with a root and casts.
    func staticTypeName(_ e: GesExpression, _ scope: GesScope) -> String? {
        switch e.kind {
        case .name(let name): return scope.type(name)
        case .cast(_, let type): return type
        case .store(let typeName, let root, _) where root != nil: return typeName
        case .member(let target, let member):
            guard let targetType = staticTypeName(target, scope) else { return nil }
            if GesHandleTypeNames.isHandleType(targetType) {
                return member == "@root" ? GesHandleTypeNames.commonRoot(targetType, handleTypes).map { "@" + $0.name } : nil
            }
            return (records[targetType] ?? schemaTypes[targetType])?.fields.first { $0.name == member }?.type
        default: return nil
        }
    }
}

extension GesCompiler {
    // Every internal type the modules declare becomes a StoreType binding, whether or not the Program names it, so that the
    // host keeps its store; an external root becomes a HandleType binding, which checks its schema hash.
    func addStoreTypes() {
        for type in handleTypes.values {
            if !type.isInternal || type === GesHandleType.transaction || type === GesHandleType.conflict { continue }
            let root = type.root
            if let root, !root.isInternal { namedHandleTypes.insert(root.name) }
            let id = StoreKeyBounds(root == nil ? type.id : nil)
            let part = StoreKeyBounds(type.part)
            let hash: UInt64 = storeTypeHash(type)
            builder.storeTypes[type.name] = .init(
                hash: hash,
                stateName: type.stateName,
                rootName: root?.name,
                hasPart: part.present,
                idText: id.text,
                idMinimum: id.minimum,
                idMaximum: id.maximum,
                idMaxLength: id.maxLength,
                partText: part.text,
                partMinimum: part.minimum,
                partMaximum: part.maximum,
                partMaxLength: part.maxLength,
                entryBytes: entryBytes(type)
            )
        }
    }

    // The bounds of an id or part as a StoreType binding writes them; zero for a missing key and the unused side of a
    // Text or Number key. Plain typed values keep the binding's initializer cheap to type-check on every toolchain.
    private struct StoreKeyBounds {
        let present: Bool
        let text: Bool
        let minimum: Int64
        let maximum: Int64
        let maxLength: UInt32

        init(_ key: GesHandleKey?) {
            guard let key else {
                present = false
                text = false
                minimum = 0
                maximum = 0
                maxLength = 0
                return
            }
            present = true
            text = key.isText
            minimum = key.isText ? 0 : key.minimum
            maximum = key.isText ? 0 : key.maximum
            maxLength = key.isText ? UInt32(key.maxLength) : 0
        }
    }

    // The hash of an internal type covers its identity and the fields of its state record, so that two Programs whose
    // records differ cannot share one store (specs/HostRuntime.md#storage).
    func storeTypeHash(_ type: GesHandleType) -> UInt64 {
        var form = type.canonicalForm
        if let record = records[type.stateName] { appendFieldForms(&form, record, 0) }
        // FNV-1a 64 over the UTF-8 bytes, as the schema canonical hash.
        var hash: UInt64 = 14_695_981_039_346_656_037
        for byte in form.utf8 { hash = (hash ^ UInt64(byte)) &* 1_099_511_628_211 }
        return hash
    }

    // One line per field and, after a field whose type or List element is a script record or schema type, that type's
    // fields between `{` and `}` lines, to the nesting depth the entry bound reads.
    func appendFieldForms(_ form: inout String, _ record: GesRecord, _ depth: Int) {
        for field in record.fields {
            // A schema type field without a script type reads as `unknown` here and as empty in C#; the hash writes it empty.
            form += "field " + field.name + " " + (field.type == "unknown" ? "" : field.type)
            if let element = field.elementType { form += " of " + element }
            if field.listBound > 0 { form += (field.listExact ? " exactly " : " max ") + String(field.listBound) }
            form += "\n"
            let nestedName = field.elementType ?? field.type
            guard depth < 8, let nested = records[nestedName] ?? schemaTypes[nestedName] else { continue }
            form += "{\n"
            appendFieldForms(&form, nested, depth + 1)
            form += "}\n"
        }
    }

    // The logical bytes of one entry of an internal type with its lists full (specs/HostRuntime.md#storage): 8, the key
    // with a Text at its maximum length, and each field; a Text field counts its length prefix only, since record Text
    // has no bound.
    func entryBytes(_ type: GesHandleType) -> Int64 {
        var bytes = 8 + Self.keyBytes(type)
        if let record = records[type.stateName] { bytes += recordBytes(record, 0) }
        return bytes
    }

    static func keyBytes(_ type: GesHandleType) -> Int64 {
        let key = type.root == nil ? type.id : type.part
        var bytes: Int64 = 0
        if let key { bytes = key.isText ? key.maxLength + 2 : 8 }
        guard let root = type.root else { return bytes }
        return keyBytes(root) + bytes
    }

    func recordBytes(_ record: GesRecord, _ depth: Int) -> Int64 {
        var bytes: Int64 = 0
        for field in record.fields {
            bytes += field.isTypedList ? 4 + field.listBound * typeBytes(field.elementType!, depth) : typeBytes(field.type, depth)
        }
        return bytes
    }

    func typeBytes(_ typeName: String, _ depth: Int) -> Int64 {
        if typeName.count > 1 && typeName.hasPrefix("@") {
            return handleTypes[GesHandleTypeNames.split(typeName).name].map(Self.keyBytes) ?? 8
        }
        switch typeName.split(separator: "(", maxSplits: 1, omittingEmptySubsequences: false).first.map(String.init) ?? typeName {
        case "boolean": return 1
        case "tag": return 4
        case "text": return 2
        case "vector", "point": return 24
        case "range": return 16
        case "bytes", "dice": return 4
        default: break
        }
        if depth < 8, let nested = records[typeName] ?? schemaTypes[typeName] { return recordBytes(nested, depth + 1) }
        return 8
    }
}

extension GesBytecodeOpCode {
    // The store reads `countStore` through `entriesOfParts`.
    fileprivate var isStoreReadOpcode: Bool { rawValue >= Self.countStore.rawValue && rawValue <= Self.entriesOfParts.rawValue }
}

extension GesExpression {
    // Whether the expression is a bare name, such as a parameter.
    fileprivate var isName: Bool {
        if case .name = kind { return true }
        return false
    }
}

extension GesBinaryBuilder {
    // Handle type imports follow all other bindings in scalar name order, each with its hash as four raw words, least
    // significant first, and the address of the first state read or the sentinel (specs/BinaryFormat.md#required-payloads).
    // State reads carry the 1-based index of their type list in the payload until here; this clears it.
    func handleTypeBinds(_ code: inout [GesBinaryBuilder.PlanInstruction]) -> [(name: String, words: [UInt16], entryAddress: UInt16)] {
        guard !handleTypes.isEmpty || !handleStateReads.isEmpty else { return [] }
        var firstReads: [String: UInt16] = [:]
        for address in code.indices {
            let instruction = code[address]
            if (instruction.opcode == .memberAccess || instruction.opcode == .castCustom || instruction.opcode.isStoreReadOpcode) && instruction.payload.bits != 0 {
                for name in handleStateReads[Int(instruction.payload.bits) - 1] where firstReads[name] == nil { firstReads[name] = UInt16(address) }
                code[address] = .init(opcode: instruction.opcode, modifiers: instruction.modifiers, word0: instruction.word0, word1: instruction.word1, word2: instruction.word2, payload: 0)
            }
        }
        return handleTypes.keys.sorted(by: GesText.scalarLess).map { name in
            let hash = handleTypes[name]!.hash
            let words = [UInt16(truncatingIfNeeded: hash), UInt16(truncatingIfNeeded: hash >> 16), UInt16(truncatingIfNeeded: hash >> 32), UInt16(truncatingIfNeeded: hash >> 48)]
            return (name, words, firstReads[name] ?? 0xFFFF)
        }
    }

}
