// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Transaction blocks on the host's internal stores (specs/Language.md#transactions, specs/HostRuntime.md#storage): the
// verbs stage pending rows in GesStorage, the commit writes them. A rejected block skips its remaining verbs; nothing a
// verb does is a script fault.
extension GesVirtualMachine {
    private static let wholeRecord = UInt16.max
    private static let elementFlag: UInt8 = 0x20
    private static let withHandleFlag: UInt8 = 0x20
    private static let checkedCastFlag: UInt8 = 0x40
    private static let overwriteFlag: UInt8 = 0x20
    private static let keyedFlag: UInt8 = 0x40

    var storage: GesStorage { handleContext!.storage }

    func executeTransactionBegin(_ instruction: GesBytecodeInstruction) {
        let overwrite = instruction.modifiers & Self.overwriteFlag != 0
        transactionCursor = 0
        transactionRow = -1
        transactionReplay = 0
        if instruction.modifiers & Self.keyedFlag == 0 {
            storage.begin(overwrite: overwrite)
            return
        }
        // The key is checked before the block begins, so a fault leaves no open block behind.
        if value(Int(instruction.word1)).isFailure {
            storage.begin(overwrite: overwrite)
            _ = storage.rejectFailure(value(Int(instruction.word1)), nil, "")
            return
        }
        guard let key = GesIdempotencyKeys.keyOf(0, value(Int(instruction.word1))) else {
            raiseError(GesDiagnosticCodes.runtimeInvalidTransactionKey)
            return
        }
        // A repeat of a live key skips the body; its commit binds the first result.
        let first = storage.begin(overwrite: overwrite, key: key)
        if first != 0 {
            transactionReplay = first
            ip = Int(instruction.word2)
        }
    }

    // Whether a verb writes nothing: a failure that its place takes is a value, but that of the cast in front of the verb is none.
    private static func clears(_ value: GesValue, isCast: Bool) -> Bool { isCast ? value.isNothing : value.clears }

    func executeTransactionStore(_ instruction: GesBytecodeInstruction) throws {
        let storage = self.storage
        if storage.rejected || rejectsFailure(storage, instruction, isCast: instruction.modifiers & Self.checkedCastFlag != 0, isSet: true) { return }
        if let routed = storage.routed(text(instruction.word1)) {
            try recordStore(storage, routed, instruction)
            return
        }

        guard let (store, row) = try pendingRow(storage, instruction) else { return }
        let value = writtenValue(Int(instruction.a))
        if instruction.c == Self.wholeRecord {
            if !storage.readRecord(row, value) { storage.reject(.typeMismatch) }
            return
        }

        let field = store.operandField(Int(instruction.c))
        if field < 0 {
            storage.reject(.typeMismatch)
            return
        }

        let slot = storage.field(row, field)
        // A nothing written as such stays nothing even where the cast to the field's type turns it into a value, such as Text.
        let isCast = instruction.modifiers & Self.checkedCastFlag != 0
        let written = isCast && self.value(Int(instruction.d)).isNothing
        let element = instruction.modifiers & Self.elementFlag != 0
        // An external store's date and time places cast what the block writes, as the replay of a change request does.
        var cast = value
        if store.external && !GesStatePlaces.castTemporal(storage, store.stateField(field), element ? 1 : 0, .set, &cast) { return }
        if element {
            if Self.clears(value, isCast: isCast) || written {
                storage.reject(.typeMismatch)
                return
            }

            guard let index = Self.elementIndex(storage, slot, self.value(Int(instruction.b))) else { return }
            var copy = slot.listValue!
            copy[index] = cast
            storage.setField(row, field, .list(copy))
            return
        }

        if Self.clears(value, isCast: isCast) || written {
            // A cast that turned a value into nothing is a type mismatch; a nothing written as such clears to the default.
            if !written && isCast {
                storage.reject(.typeMismatch)
            } else {
                storage.setField(row, field, store.defaults[field])
            }
            return
        }

        storage.setField(row, field, cast)
    }

    func executeTransactionArithmetic(_ instruction: GesBytecodeInstruction) throws {
        let storage = self.storage
        if storage.rejected || rejectsFailure(storage, instruction, isCast: false, isSet: false) { return }
        if let routed = storage.routed(text(instruction.word1)) {
            try recordArithmetic(storage, routed, instruction)
            return
        }

        guard let (store, row) = try pendingRow(storage, instruction) else { return }
        let field = store.operandField(Int(instruction.c))
        if field < 0 {
            storage.reject(.typeMismatch)
            return
        }

        let op = GesTransactionOperator(rawValue: instruction.d) ?? .add
        let operand = value(Int(instruction.a))
        let slot = storage.field(row, field)
        if instruction.modifiers & Self.elementFlag != 0 {
            guard let index = Self.elementIndex(storage, slot, value(Int(instruction.b))) else { return }
            var copy = slot.listValue!
            switch Self.combine(op, &copy[index], operand) {
            case .mismatch: storage.reject(.typeMismatch)
            case .notANumber: rejectInvalidMath(storage, instruction, index)
            case .changed: storage.setField(row, field, .list(copy))
            }
            return
        }

        if slot.kind == .list {
            var copy = slot.listValue!
            for index in 0..<copy.count {
                switch Self.combine(op, &copy[index], operand) {
                case .mismatch:
                    storage.reject(.typeMismatch)
                    return
                case .notANumber:
                    rejectInvalidMath(storage, instruction, index)
                    return
                case .changed: break
                }
            }
            storage.setField(row, field, .list(copy))
            return
        }

        var result = slot
        switch Self.combine(op, &result, operand) {
        case .mismatch: storage.reject(.typeMismatch)
        case .notANumber: rejectInvalidMath(storage, instruction, -1)
        case .changed: storage.setField(row, field, result)
        }
    }

    // Rejects the block for an arithmetic verb whose operands are numbers that have no result, at the field or an element of it.
    private func rejectInvalidMath(_ storage: GesStorage, _ instruction: GesBytecodeInstruction, _ element: Int) {
        storage.rejectInvalidMath(element)
        storage.placeFailure(value(Int(instruction.word2)).handleValue, verbField(storage, instruction))
    }

    // A verb at a place inside a field of an entry (specs/Language.md#transactions): the entry of an owned external type is written
    // as the replay of a change request writes it, a routed one takes one operation, and an internal store writes into the records
    // of the Program, whose constructors run when the block ends.
    func executeTransactionPath(_ instruction: GesBytecodeInstruction) throws {
        let storage = self.storage
        if instruction.d == GesPathVerb.defaults {
            if storage.store(text(instruction.word1))?.place(text(instruction.c)) != nil { ip = Int(instruction.word2) }
            return
        }

        if storage.rejected { return }
        if instruction.d == GesPathVerb.setDefaults {
            setPathDefaults(storage, instruction)
            return
        }

        let verb = GesChangeVerb(pathVerb: instruction.d)!
        var operand = verb == .removeFirst ? .nothing : writtenValue(Int(instruction.a))
        if rejectsFailureAtPath(storage, instruction, operand) { return }
        if instruction.modifiers & Self.checkedCastFlag != 0 {
            // A nothing written as such stays nothing; a cast that turned a value into nothing is a type mismatch.
            if value(Int(program.uint16IndexLists[Int(instruction.b)].last!)).isNothing {
                operand = .nothing
            } else if operand.isNothing {
                storage.reject(.typeMismatch)
                return
            }
        }

        var path = linked!.changePath(instruction.c)
        if let routed = storage.routed(text(instruction.word1)) {
            let target = value(Int(instruction.word2))
            guard let entry = Self.routedEntry(storage, routed, target) else { return }
            if operand.clears && (verb == .append || verb == .set && path.endsInElement) {
                storage.reject(.typeMismatch)
                return
            }

            if !fillIndexes(storage, &path, instruction.b) { return }
            let base = GesChangeOperation.carriesBase(verb, path) ? try routedBase(storage, routed, entry, target, path) : nil
            storage.record(routed, GesChangeOperation(recorded: verb, routed.type.name, entry, path, operand, base, view: try Self.routedView(routed, target)))
            return
        }

        guard let (store, row) = try pendingRow(storage, instruction), !storage.rejected, fillIndexes(storage, &path, instruction.b) else { return }
        if store.type.isInternal {
            // An internal store takes no failure, so one here is that of the cast to the element's type.
            if operand.isFailure { operand = .nothing }
            guard let place = store.place(text(instruction.c)), place.field >= 0 else {
                storage.reject(.typeMismatch)
                return
            }
            var slot = storage.field(row, place.field)
            if GesStatePlaces.write(storage, place, &slot, path, 0, verb, operand, .nothing) {
                storage.setField(row, place.field, slot)
            } else {
                storage.placeFailure(value(Int(instruction.word2)).handleValue, path)
            }
            return
        }
        guard let state = store.type.resolved.state else {
            storage.reject(.typeMismatch)
            return
        }
        let missing = GesStatePlaces.missing(state, path)
        if missing != .none {
            storage.reject(missing)
            return
        }
        let field = store.fieldIndex(path.name!)
        var slot = storage.field(row, field)
        if GesStatePlaces.write(storage, state, &slot, path, verb, operand) {
            storage.setField(row, field, slot)
        } else {
            storage.placeFailure(value(Int(instruction.word2)).handleValue, path)
        }
    }

    // Records what an internal store needs for a verb at a path: a default record for each record on it and the bound of its List.
    private func setPathDefaults(_ storage: GesStorage, _ instruction: GesBytecodeInstruction) {
        let name = text(instruction.word1)
        guard storage.routed(name) == nil, let store = Self.storeOf(storage, name) else { return }
        let records = program.uint16IndexLists[Int(instruction.b)].map { value(Int($0)).withoutFailures }
        let field = store.fieldIndex(linked!.changePath(instruction.c).name!)
        store.setPlace(text(instruction.c), GesStoredPlace(field: field, records: records, bound: instruction.a > 0 ? Int64(instruction.a) : .max))
    }

    // Gives a verb's path the indexes its registers hold; false rejects. The place's List checks them against its length.
    private func fillIndexes(_ storage: GesStorage, _ path: inout GesChangePath, _ registers: UInt16) -> Bool {
        let list = program.uint16IndexLists[Int(registers)]
        var position = 0
        return path.fill {
            defer { position += 1 }
            return Self.routedIndex(storage, value(Int(list[position])))
        }
    }

    func executeTransactionVerb(_ instruction: GesBytecodeInstruction) throws {
        let storage = self.storage
        if storage.rejected { return }
        let kind = GesTransactionVerbKind(rawValue: instruction.d) ?? .reject
        if kind == .reject {
            storage.reject(GesTransactionReason(rawValue: instruction.c) ?? .none)
            return
        }

        if kind != .setDefaults && kind != .removeStore && rejectsFailureInVerb(storage, kind, instruction) { return }

        if let routed = storage.routed(text(instruction.word1)) {
            try recordVerb(storage, routed, kind, instruction)
            return
        }

        guard let store = Self.storeOf(storage, text(instruction.word1)) else { return }
        let y = Int(instruction.word2)
        switch kind {
        case .setDefaults:
            store.setDefaults(value(y))
            return
        case .removeStore:
            if try !shadowAll(storage, store, nil) { return }
            storage.removeAll(store, nil)
            return
        case .removeEntry:
            if let key = Self.entryKey(storage, store, value(y)) {
                try loadShadow(storage, store, key)
                storage.remove(store, key)
            }
            return
        case .removeParts:
            guard let root = value(y).handleValue, !root.hasPart, let rootType = store.type.root, root.typeName == rootType.name, store.type.takesId(root) else {
                storage.reject(.typeMismatch)
                return
            }
            if try !shadowAll(storage, store, root) { return }
            storage.removeAll(store, root)
            return
        default: break
        }

        guard let (_, row) = try pendingRow(storage, instruction) else { return }
        let field = store.operandField(Int(instruction.c))
        if field < 0 {
            storage.reject(.typeMismatch)
            return
        }

        let slot = storage.field(row, field)
        if slot.kind != .list && slot.kind != .nothing {
            storage.reject(.typeMismatch)
            return
        }

        let items = slot.listValue ?? []
        if kind == .append {
            var value = writtenValue(Int(instruction.a))
            // An internal store takes no failure, so one here is that of the cast to the element's type.
            if Self.clears(value, isCast: !store.external) {
                storage.reject(.typeMismatch)
                return
            }
            if store.external && !GesStatePlaces.castTemporal(storage, store.stateField(field), 0, .append, &value) { return }

            if items.count >= Int(instruction.b) {
                storage.reject(.indexOutOfBounds)
                return
            }

            var grown = items
            grown.append(value)
            storage.setField(row, field, .list(grown))
            return
        }

        if items.isEmpty {
            storage.reject(.indexOutOfBounds)
            return
        }

        storage.setField(row, field, .list(Array(items.dropFirst())))
    }

    func executeTransactionNext(_ instruction: GesBytecodeInstruction) {
        let storage = self.storage
        let store = storage.store(text(instruction.word1))
        let row = storage.rejected || store == nil ? -1 : storage.next(store!, &transactionCursor)
        if row < 0 {
            transactionCursor = 0
            transactionRow = -1
            ip = Int(instruction.word2)
            return
        }

        transactionRow = row
        setValue(Int(instruction.word0), store!.recordOf(storage.fields(row)))
    }

    func executeTransactionReplace(_ instruction: GesBytecodeInstruction) {
        let storage = self.storage
        guard !storage.rejected, transactionRow >= 0, let store = storage.store(text(instruction.word1)) else { return }
        let fields = storage.fields(transactionRow)
        var scratch = [GesValue](repeating: .nothing, count: fields.count)
        // The written fields hold no failure. What the constructor makes of them may: a computed field's is a plain nothing in a
        // state, and one in place of a written value breaks the field's rule below.
        if !store.readRecord(value(Int(instruction.word2)).withoutFailures, into: &scratch, 0) {
            storage.reject(.fieldRule)
            return
        }

        // The constructor clamps and recomputes; a field it turns from a value into nothing broke a field rule.
        var source = fields.startIndex
        for field in 0..<scratch.count {
            if scratch[field].isNothing && !fields[source].isNothing {
                storage.reject(.fieldRule)
                return
            }
            source += 1
        }

        for field in 0..<scratch.count { storage.setField(transactionRow, field, scratch[field]) }
    }

    func executeTransactionCommit(_ instruction: GesBytecodeInstruction) throws {
        let id: Int64
        if transactionReplay != 0 {
            id = transactionReplay
            transactionReplay = 0
        } else {
            id = try storage.commit(handleContext!.runtimeObserver, self)
            if storage.pendingSend != nil { try handleContext!.sendChange() }
            if !storage.events.isEmpty { handleContext!.fireStoreWatchers() }
        }
        transactionCursor = 0
        transactionRow = -1
        handleContext!.budget.endBlock()
        if instruction.modifiers & Self.withHandleFlag == 0 { return }
        let handle = GesHandle.fromWire(typeName: GesHandleType.transactionTypeName, id: .integer(id), version: .nothing, part: .nothing, isKeyed: false)
        setValue(Int(instruction.word0), .handle(handle))
    }

    func executeMakeHandle(_ instruction: GesBytecodeInstruction) {
        let destination = Int(instruction.word0)
        // The log @Transaction is no store, but its entries have handles too.
        let name = text(instruction.word1)
        guard let type = name == GesHandleType.transactionTypeName ? GesHandleType.transaction : withoutHost ? linked!.declaredHandleType(name) : storage.store(name)?.type,
            let handle = Self.makeStoreHandle(type, value(Int(instruction.word2)), instruction.modifiers & Self.elementFlag != 0, value(Int(instruction.a)))
        else {
            let parts = instruction.modifiers & Self.elementFlag != 0 ? [value(Int(instruction.word2)), value(Int(instruction.a))] : [value(Int(instruction.word2))]
            setValue(destination, GesValue.firstFailure(parts))
            return
        }

        setValue(destination, .handle(handle))
    }

    func executeStoreBytes(_ instruction: GesBytecodeInstruction) { setInteger(Int(instruction.word0), storage.bytesOf(text(instruction.word1))) }

    func executeTransactionDefaults(_ instruction: GesBytecodeInstruction) {
        if storage.store(text(instruction.word1))?.hasDefaults == true { ip = Int(instruction.word2) }
    }

    // The handle of an entry of an internal type from its id, or its root and part; nil for a key outside the type's range.
    private static func makeStoreHandle(_ type: GesHandleType, _ idOrRoot: GesValue, _ hasPart: Bool, _ part: GesValue) -> GesHandle? {
        guard let rootType = type.root else {
            guard let key = type.id, let id = keyValue(key, idOrRoot) else { return nil }
            return GesHandle.fromWire(typeName: type.name, id: id, version: .nothing, part: .nothing, isKeyed: false)
        }
        guard let root = idOrRoot.handleValue, !root.hasPart, root.typeName == rootType.name else { return nil }
        if !hasPart { return GesHandle.fromWire(typeName: type.name, id: root.id, version: .nothing, part: .nothing, isKeyed: false) }
        guard let partKey = type.part, let partValue = keyValue(partKey, part) else { return nil }
        return GesHandle.fromWire(typeName: type.name, id: root.id, version: .nothing, part: partValue, isKeyed: true)
    }

    // A key value inside the key's range: an integer between its bounds, or a Text of at most maxLength UTF-8 bytes.
    private static func keyValue(_ key: GesHandleKey, _ value: GesValue) -> GesValue? {
        if key.isText {
            guard value.kind == .text else { return nil }
            return key.maxLength <= 0 || Int64(value.textValue!.utf8.count) <= key.maxLength ? value : nil
        }

        let integer: Int64
        if value.kind == .integer && value.unit == .none {
            integer = value.integerValue!
        } else if value.kind == .float, value.unit == .none, let float = value.floatValue, float.rounded(.down) == float, float >= -9.2233720368547758E18, float < 9.2233720368547758E18 {
            integer = Int64(float)
        } else {
            return nil
        }
        return integer >= key.minimum && integer <= key.maximum ? .integer(integer) : nil
    }

    private static func storeOf(_ storage: GesStorage, _ typeName: String) -> GesInternalStore? {
        guard let store = storage.store(typeName) else {
            storage.reject(.notOwned)
            return nil
        }
        if store.readOnly {
            storage.reject(.readOnly)
            return nil
        }
        return store
    }

    // The key of an entry of the store from a handle of its type, without version, ref or projection; nil rejects.
    private static func entryKey(_ storage: GesStorage, _ store: GesInternalStore, _ value: GesValue) -> GesHandle? {
        guard let handle = value.handleValue, handle.typeName == store.type.name, store.type.takesId(handle) else {
            storage.reject(.typeMismatch)
            return nil
        }

        return handle.hasVersion || !handle.ref.isNothing || !handle.projection.isEmpty ? handle.withView(.nothing, "") : handle
    }

    // The store and pending row of the entry an instruction's object register names, inserted with defaults if missing.
    private func pendingRow(_ storage: GesStorage, _ instruction: GesBytecodeInstruction) throws -> (GesInternalStore, Int)? {
        guard let store = Self.storeOf(storage, text(instruction.word1)), let key = Self.entryKey(storage, store, value(Int(instruction.word2))) else { return nil }
        try loadShadow(storage, store, key)
        return (store, storage.upsert(store, key))
    }

    // Loads a writable native source's committed entry into its shadow the first time a block touches it, so the block
    // starts from the state the source reads (specs/HostRuntime.md#sources).
    private func loadShadow(_ storage: GesStorage, _ store: GesInternalStore, _ key: GesHandle) throws {
        if store.source == nil || storage.hasRow(store, key) { return }
        let state = try resolveHandleState(key)
        // An entry the party may not see cannot be changed through it.
        if state.notVisible {
            storage.reject(.sourceFailed)
            return
        }
        storage.shadow(store, key, state.state)
    }

    // Loads every entry of a writable native source, or of one root's parts, before a block removes them; a source that
    // does not list its entries rejects the block.
    private func shadowAll(_ storage: GesStorage, _ store: GesInternalStore, _ root: GesHandle?) throws -> Bool {
        if store.source == nil { return true }
        guard let binding = staged?[store.type.name] ?? linked!.handleResolvers?[store.type.name], let handles = try GesHandleStates.handles(binding, root) else {
            storage.reject(.sourceFailed)
            return false
        }
        for handle in handles { try loadShadow(storage, store, handle) }
        return true
    }

    // Records a store verb on a type another host owns as a change request operation (specs/HostRuntime.md#change-requests);
    // the owner checks the state, so the writer rejects only what no request can carry.
    private func recordStore(_ storage: GesStorage, _ routed: GesRoutedType, _ instruction: GesBytecodeInstruction) throws {
        guard let entry = Self.routedEntry(storage, routed, value(Int(instruction.word2))) else { return }
        let view = try Self.routedView(routed, value(Int(instruction.word2)))
        let value = writtenValue(Int(instruction.a))
        let field = instruction.c
        if field == Self.wholeRecord {
            if value.isNothing {
                storage.reject(.typeMismatch)
            } else {
                storage.record(routed, GesChangeOperation(recorded: .set, routed.type.name, entry, .entry, value, try routedBase(storage, routed, entry, self.value(Int(instruction.word2)), .entry), view: view))
            }
            return
        }

        if Int(field) >= routed.fieldNames.count {
            storage.reject(.typeMismatch)
            return
        }

        let cast = instruction.modifiers & Self.checkedCastFlag != 0
        let written = cast && self.value(Int(instruction.d)).isNothing
        var index = 0
        if instruction.modifiers & Self.elementFlag != 0 {
            if Self.clears(value, isCast: cast) || written {
                storage.reject(.typeMismatch)
                return
            }
            guard let element = Self.routedIndex(storage, self.value(Int(instruction.b))) else { return }
            index = element
        } else if value.isNothing && !written && cast {
            storage.reject(.typeMismatch)
            return
        }

        let path = GesChangePath(routed.fieldNames[Int(field)], index)
        storage.record(routed, GesChangeOperation(recorded: .set, routed.type.name, entry, path, written ? .nothing : value, try routedBase(storage, routed, entry, self.value(Int(instruction.word2)), path), view: view))
    }

    private func recordArithmetic(_ storage: GesStorage, _ routed: GesRoutedType, _ instruction: GesBytecodeInstruction) throws {
        guard let entry = Self.routedEntry(storage, routed, value(Int(instruction.word2))) else { return }
        let field = Int(instruction.c)
        if field >= routed.fieldNames.count {
            storage.reject(.typeMismatch)
            return
        }

        var index = 0
        if instruction.modifiers & Self.elementFlag != 0 {
            guard let element = Self.routedIndex(storage, value(Int(instruction.b))) else { return }
            index = element
        }

        let verb: GesChangeVerb =
            switch GesTransactionOperator(rawValue: instruction.d) ?? .add {
            case .add: .add
            case .subtract: .subtract
            case .scale: .scale
            case .raise: .raise
            default: .lower
            }
        let view = try Self.routedView(routed, value(Int(instruction.word2)))
        storage.record(routed, GesChangeOperation(recorded: verb, routed.type.name, entry, GesChangePath(routed.fieldNames[field], index), value(Int(instruction.a)), view: view))
    }

    private func recordVerb(_ storage: GesStorage, _ routed: GesRoutedType, _ kind: GesTransactionVerbKind, _ instruction: GesBytecodeInstruction) throws {
        let name = routed.type.name
        let y = Int(instruction.word2)
        switch kind {
        case .setDefaults:
            // The owner's defaults apply; the writer keeps none.
            return
        case .removeStore:
            storage.record(routed, GesChangeOperation(recorded: .removeAll, name, nil, .entry, .nothing))
            return
        case .removeEntry:
            if let key = Self.routedEntry(storage, routed, value(y)) {
                let view = try Self.routedView(routed, value(y))
                storage.record(routed, GesChangeOperation(recorded: .remove, name, key, .entry, .nothing, try routedBase(storage, routed, key, value(y), .entry), view: view))
            }
            return
        case .removeParts:
            guard let root = value(y).handleValue, !root.hasPart, let rootType = routed.type.root, root.typeName == rootType.name, routed.type.takesId(root) else {
                storage.reject(.typeMismatch)
                return
            }
            let key = root.hasVersion || !root.ref.isNothing || !root.projection.isEmpty ? root.withView(.nothing, "") : root
            storage.record(routed, GesChangeOperation(recorded: .removeAll, name, key, .entry, .nothing))
            return
        default: break
        }

        guard let entry = Self.routedEntry(storage, routed, value(y)) else { return }
        let field = Int(instruction.c)
        if field >= routed.fieldNames.count {
            storage.reject(.typeMismatch)
            return
        }

        let view = try Self.routedView(routed, value(y))
        let path = GesChangePath(routed.fieldNames[field])
        if kind == .append {
            let value = writtenValue(Int(instruction.a))
            if value.clears {
                storage.reject(.typeMismatch)
            } else {
                storage.record(routed, GesChangeOperation(recorded: .append, name, entry, path, value, view: view))
            }
            return
        }

        storage.record(routed, GesChangeOperation(recorded: .removeFirst, name, entry, path, .nothing, try routedBase(storage, routed, entry, value(y), path), view: view))
    }

    // The base an operation on a `conflicts keep` or `without overwrite` type carries (specs/HostRuntime.md#change-bases): the value the running
    // invocation read of the entry, field or element, or absent when it read the entry as missing. None in an overwrite
    // block, for a place an earlier operation of the block replaced, or without a visible read of the entry. Through a projected
    // handle the base comes from the state read through it, which proves no absence and holds no whole entry; with a single
    // view the full state the invocation read serves it too.
    private func routedBase(_ storage: GesStorage, _ routed: GesRoutedType, _ entry: GesHandle, _ target: GesValue, _ path: GesChangePath) throws -> GesChangeBase? {
        if (routed.type.conflicts != .keep && !routed.type.forbidsOverwrite) || storage.overwrite || storage.replaced(routed.type.name, entry, path) { return nil }
        let projection = target.handleValue?.projection ?? ""
        let views = try !projection.isEmpty && GameEventScriptHost.hasViews(routed)
        if !views, let read = handleStates[GesHandleStateComparer(entry)] {
            if read.notVisible { return nil }
            return read.state.isNothing ? .absent : try GesSchemaValues.changeBase(routed.type, read.state, path)
        }
        if projection.isEmpty { return nil }
        return path.isEntry ? nil : try routedViewBase(routed, entry, projection, path)
    }

    // The base of a place of the state that a projection shows, from the projected state the invocation read. A field the view
    // takes from inside a record proves nothing when it is absent: the record itself may be missing.
    private func routedViewBase(_ routed: GesRoutedType, _ entry: GesHandle, _ view: String, _ path: GesChangePath) throws -> GesChangeBase? {
        guard let projection = routed.type.findProjection(view), let read = handleStates[GesHandleStateComparer(entry.withView(.nothing, view))],
            let state = routed.type.resolved.state, let taken = projection.declaration.taking(state, path), let fields = read.state.asMap
        else { return nil }
        // A field the view names as the state does is read with its siblings, as in the full state.
        let name = projection.declaration.fields[taken.field].name
        if taken.steps == 1 && GesText.scalarEqual(name, path.name!) { return try GesSchemaValues.changeBase(routed.type, read.state, path) }
        guard var value = fields.get(name) else {
            return taken.steps > 1 ? nil : try GesSchemaValues.changeBase(routed.type, .map(GesValueMap(canonicalKeys: [], values: [])), path)
        }
        for step in stride(from: taken.steps - 1, through: 0, by: -1) { value = .map(GesValueMap(canonicalKeys: [path.step(step).name], values: [value])) }
        return try GesSchemaValues.changeBase(routed.type, value, path)
    }

    // The view a change through a handle names (specs/HostRuntime.md#several-views): its projection on a type whose owner
    // shares several, otherwise none.
    private static func routedView(_ routed: GesRoutedType, _ value: GesValue) throws -> String {
        guard let handle = value.handleValue, !handle.projection.isEmpty, try GameEventScriptHost.hasViews(routed) else { return "" }
        return handle.projection
    }

    // The entry of a routed type from a handle of it, without version, ref or projection; nil rejects.
    private static func routedEntry(_ storage: GesStorage, _ routed: GesRoutedType, _ value: GesValue) -> GesHandle? {
        guard let handle = value.handleValue, handle.typeName == routed.type.name, routed.type.takesId(handle) else {
            storage.reject(.typeMismatch)
            return nil
        }

        return handle.hasVersion || !handle.ref.isNothing || !handle.projection.isEmpty ? handle.withView(.nothing, "") : handle
    }

    // A one-based list element position for a routed operation; the owner checks it against the list.
    private static func routedIndex(_ storage: GesStorage, _ index: GesValue) -> Int? {
        guard index.kind == .integer, index.unit == .none, let position = index.integerValue else {
            storage.reject(.typeMismatch)
            return nil
        }

        if position < 1 || position > Int64(Int32.max) {
            storage.reject(.indexOutOfBounds)
            return nil
        }

        return Int(position)
    }

    // The index of a list element inside the list's bounds; anything else rejects the block.
    static func elementIndex(_ storage: GesStorage, _ list: GesValue, _ index: GesValue) -> Int? {
        guard let items = list.listValue else {
            storage.reject(list.isNothing ? .indexOutOfBounds : .typeMismatch)
            return nil
        }

        guard index.kind == .integer, index.unit == .none, let position = index.integerValue else {
            storage.reject(.typeMismatch)
            return nil
        }

        // Positions are 1-based, as in reads.
        if position < 1 || position > Int64(items.count) {
            storage.reject(.indexOutOfBounds)
            return nil
        }

        return Int(position) - 1
    }

    enum ArithmeticStatus {
        case changed
        case mismatch
        case notANumber
    }

    private static func numeric(_ value: GesValue) -> Double { value.kind == .integer ? Double(value.integerValue!) : value.floatValue! }

    private static func isNumber(_ value: GesValue) -> Bool { value.kind == .integer || value.kind == .float || value.kind == .percentage }

    // Applies an arithmetic verb to one number: units must agree (a scale factor is unitless or a percentage), a
    // percentage adds to a quantity by its own magnitude, and a result that is not a number leaves the target as it is.
    static func combine(_ op: GesTransactionOperator, _ target: inout GesValue, _ operand: GesValue) -> ArithmeticStatus {
        if target.isTemporalValue { return combineTemporal(op, &target, operand) }
        guard isNumber(target), isNumber(operand) else { return .mismatch }
        let result: GesValue
        switch op {
        case .add, .subtract:
            let sign: Double = op == .add ? 1 : -1
            if target.kind == .percentage {
                guard operand.kind == .percentage else { return .mismatch }
                result = .percentage(target.floatValue! + sign * operand.floatValue!)
            } else if operand.kind == .percentage {
                guard target.unit.acceptsPercentage else { return .mismatch }
                let base = numeric(target)
                result = .float(base + sign * base * operand.floatValue!, unit: target.unit)
            } else if target.unit != operand.unit {
                return .mismatch
            } else if target.kind == .integer && operand.kind == .integer {
                let (exact, overflow) = op == .add ? target.integerValue!.addingReportingOverflow(operand.integerValue!) : target.integerValue!.subtractingReportingOverflow(operand.integerValue!)
                result = overflow ? .float(numeric(target) + sign * numeric(operand), unit: target.unit) : .integer(exact, unit: target.unit)
            } else {
                result = .float(numeric(target) + sign * numeric(operand), unit: target.unit)
            }
        case .scale:
            if operand.kind != .percentage && operand.unit != .none { return .mismatch }
            if target.kind == .percentage {
                result = .percentage(target.floatValue! * numeric(operand))
            } else if target.kind == .integer && operand.kind == .integer, case (let product, let overflow) = target.integerValue!.multipliedReportingOverflow(by: operand.integerValue!), !overflow {
                result = .integer(product, unit: target.unit)
            } else {
                result = .float(numeric(target) * numeric(operand), unit: target.unit)
            }
        case .raise, .lower:
            if (target.kind == .percentage) != (operand.kind == .percentage) || target.unit != operand.unit { return .mismatch }
            let take = op == .raise ? numeric(operand) > numeric(target) : numeric(operand) < numeric(target)
            result = take ? operand : target
        }

        if result.isNothing { return .notANumber }
        target = result
        return .changed
    }

    // Applies an arithmetic verb to a date or time value (specs/Language.md#transactions): `add` and `subtract` take a Duration or a
    // seconds Quantity as `target ± operand` does, `raise` and `lower` the later or earlier of two values of the type that compare,
    // and `scale` none. A result that is no value of the type is a mismatch.
    private static func combineTemporal(_ op: GesTransactionOperator, _ target: inout GesValue, _ operand: GesValue) -> ArithmeticStatus {
        let result: GesValue
        switch op {
        case .add, .subtract:
            if GesTemporalOperations.readDuration(operand) == nil { return .mismatch }
            result = op == .add ? GesTemporalOperations.add(target, operand) : GesTemporalOperations.subtract(target, operand)
        case .raise, .lower:
            guard let order = GesTemporalOperations.compare(target, operand) else { return .mismatch }
            result = (op == .raise ? order < 0 : order > 0) ? operand : target
        case .scale:
            return .mismatch
        }

        if result.kind != target.kind { return .mismatch }
        target = result
        return .changed
    }
}
