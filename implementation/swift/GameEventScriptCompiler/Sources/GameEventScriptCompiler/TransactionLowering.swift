// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Lowering of transaction blocks, their verbs and `@X(key)` (specs/Language.md#transactions, specs/Bytecode.md#transactions).
// Each transaction opcode names its internal store by the bare type name in its StringIndex.
extension GesCompiler {
    // The field immediate of a TransactionStore that writes a whole entry.
    static let wholeRecordField = 0xFFFF
    private static let overwriteFlag: UInt8 = 0x20
    // The TransactionBegin flag of a keyed block, whose word1 holds the key and word2 the label of its commit.
    static let keyedFlag: UInt8 = 0x40
    private static let elementFlag: UInt8 = 0x20
    private static let checkedCastFlag: UInt8 = 0x40
    private static let withHandleFlag: UInt8 = 0x20

    private static func operands(_ a: Int, _ b: Int, _ c: Int, _ d: Int) -> UInt64 {
        UInt64(UInt16(truncatingIfNeeded: a)) | UInt64(UInt16(truncatingIfNeeded: b)) << 16 | UInt64(UInt16(truncatingIfNeeded: c)) << 32 | UInt64(UInt16(truncatingIfNeeded: d)) << 48
    }

    func transactionStatement(_ overwrite: Bool, _ key: GesExpression?, _ body: [GesStatement], _ binding: String?, _ location: GesSourceLocation, _ r: GesRoutine, _ scope: GesScope) throws {
        let outer = transactionWrites
        transactionWrites = []
        var commit: Int?
        if let key {
            // The key is evaluated once, before the block begins, on the state before it.
            let register = try expression(key, r, scope)
            r.location = location
            commit = r.newLabel()
            r.emit(.transactionBegin, 0, register, commit!, flags: (overwrite ? Self.overwriteFlag : 0) | Self.keyedFlag)
        } else {
            r.emit(.transactionBegin, flags: overwrite ? Self.overwriteFlag : 0)
        }
        try statements(body, r, GesScope(scope))
        r.location = location
        for write in transactionWrites! where write.type.isInternal && Self.needsNormalization(write.record) { transactionNormalization(write, r) }
        transactionWrites = outer
        guard let binding else {
            if let commit { r.place(commit) }
            r.emit(.transactionCommit)
            return
        }
        let handle = r.local()
        r.symbols.append((binding, handle, false))
        scope.values[binding] = handle
        scope.types[binding] = "@" + GesHandleType.transactionTypeName
        if let commit { r.place(commit) }
        r.emit(.transactionCommit, handle, flags: Self.withHandleFlag)
    }

    // A record whose constructor clamps, computes or bounds a field passes every written entry through it before the
    // commit, so that the store holds only what the constructor could have built.
    private static func needsNormalization(_ record: GesRecord) -> Bool {
        record.fields.contains { $0.computed != nil || $0.isTypedList || ($0.minimum != nil && $0.maximum != nil) }
    }

    private func transactionNormalization(_ write: GesVerbTarget, _ r: GesRoutine) {
        let store = builder.text(write.type.name)
        let row = r.temporary()
        let record = r.temporary()
        let loop = r.mark()
        let next = r.emit(.transactionNext, row, store)
        var fields: [Int] = []
        for field in write.record.fields where field.label != nil {
            let value = r.temporary()
            r.emit(.memberAccess, value, builder.text(field.name), row)
            fields.append(value)
        }
        stage(fields, r)
        createRecord(record, write.record, r)
        r.emit(.transactionReplace, 0, store, record)
        r.emit(.jump, 0, 0, loop)
        r.mark([next])
    }

    // Before the first verb that may create an entry, the store learns its fields from the constructor without arguments.
    private func transactionDefaults(_ target: GesVerbTarget, _ r: GesRoutine) {
        let store = builder.text(target.type.name)
        let skip = r.emit(.transactionDefaults, 0, store)
        var staged = 0
        for field in target.record.fields where field.label != nil {
            r.emit(.stageNothing)
            staged += 1
        }
        r.maxStage = max(r.maxStage, staged)
        let record = r.temporary()
        createRecord(record, target.record, r)
        r.emit(.transactionVerb, 0, store, record, payload: Self.operands(0, 0, 0, Int(GesTransactionVerbKind.setDefaults.rawValue)))
        r.mark([skip])
    }

    private func createRecord(_ d: Int, _ record: GesRecord, _ r: GesRoutine) {
        r.emit(.createRecord, d, builder.recordIDs[record.name] ?? records.keys.sorted(by: GesText.scalarLess).firstIndex(of: record.name)!)
        r.dependencies.insert(callableSignature(record.name, record.fields.compactMap(\.label)))
    }

    func verbStatement(_ verb: GesVerbKind, _ path: GesExpression, _ value: GesExpression?, _ location: GesSourceLocation, _ r: GesRoutine, _ scope: GesScope) throws {
        guard transactionWrites != nil else {
            throw compileError("compile.unsupportedConstruct", location, phase: .compile, message: "GameEventScript store verbs belong in a transaction block.")
        }
        let target: GesVerbTarget
        switch GesVerbPaths.resolve(path, { scope.type($0) }, handleTypes, records) {
        case .success(let resolved): target = resolved
        case .failure(let failure): throw compileError("compile.unsupportedConstruct", location, phase: .compile, message: failure.message)
        }
        let store = builder.text(target.type.name)
        // The verb alone may name the type, as in `remove @Invoice(account)`.
        namedHandleTypes.insert(target.type.name)
        if verb == .remove {
            let kind: GesTransactionVerbKind
            var handle = 0
            switch target.kind {
            case .store: kind = .removeStore
            case .parts:
                guard case .store(_, let root?, _) = target.handle!.kind else { preconditionFailure("A parts path names a root.") }
                kind = .removeParts
                handle = try expression(root, r, scope)
            default:
                kind = .removeEntry
                handle = try expression(target.handle!, r, scope)
            }
            r.emit(.transactionVerb, 0, store, handle, payload: Self.operands(0, 0, 0, Int(kind.rawValue)))
            return
        }

        // An external store applies its schema's defaults and rules itself when the block commits.
        let external = !target.type.isInternal
        noteWrite(target)
        if !external { transactionDefaults(target, r) }
        let handle = try expression(target.handle!, r, scope)
        if let path = target.path {
            // A place inside a field: the indexes from left to right, then the value. The host checks and converts it.
            let indexes = try target.indexes.map { try expression($0, r, scope) }
            let operand = try value.map { try expression($0, r, scope) } ?? 0
            let verbs: [GesVerbKind: GesChangeVerb] = [
                .set: .set, .add: .add, .subtract: .subtract, .scale: .scale, .raise: .raise, .lower: .lower, .append: .append, .removeFirst: .removeFirst,
            ]
            r.emit(.transactionPath, 0, store, handle, payload: Self.operands(operand, builder.list(indexes), builder.text(path), Int(verbs[verb]!.pathVerb!)))
            return
        }
        let field = target.field
        let fieldIndex = target.fieldIndex < 0 ? Self.wholeRecordField : target.fieldIndex
        let element = try target.index.map { try expression($0, r, scope) }
        let elementFlag = element == nil ? 0 : Self.elementFlag
        switch verb {
        case .set:
            let value = try expression(value!, r, scope)
            let typeName: String? = field.flatMap { field in element != nil ? field.elementType : field.isTypedList ? nil : field.type }
            guard let typeName, !external else {
                r.emit(.transactionStore, 0, store, handle, payload: Self.operands(value, element ?? 0, fieldIndex, 0), flags: elementFlag)
                return
            }
            let cast = r.temporary()
            try self.cast(cast, value, typeName, r)
            r.emit(.transactionStore, 0, store, handle, payload: Self.operands(cast, element ?? 0, fieldIndex, value), flags: elementFlag | Self.checkedCastFlag)
        case .append:
            let value = try expression(value!, r, scope)
            var cast = value
            if !external {
                cast = r.temporary()
                try self.cast(cast, value, field!.elementType!, r)
            }
            let bound = field!.listBound > 0 ? Int(field!.listBound) : 0xFFFF
            r.emit(.transactionVerb, 0, store, handle, payload: Self.operands(cast, bound, fieldIndex, Int(GesTransactionVerbKind.append.rawValue)))
        case .removeFirst:
            r.emit(.transactionVerb, 0, store, handle, payload: Self.operands(0, 0, fieldIndex, Int(GesTransactionVerbKind.removeFirst.rawValue)))
        default:
            let value = try expression(value!, r, scope)
            let op: GesTransactionOperator =
                switch verb {
                case .add: .add
                case .subtract: .subtract
                case .scale: .scale
                case .raise: .raise
                default: .lower
                }
            r.emit(.transactionArithmetic, 0, store, handle, payload: Self.operands(value, element ?? 0, fieldIndex, Int(op.rawValue)), flags: elementFlag)
        }
    }

    private func noteWrite(_ target: GesVerbTarget) {
        if transactionWrites!.contains(where: { $0.type === target.type }) { return }
        transactionWrites!.append(target)
    }

    // `@X(key)` and `@X(root, part)` make the handle of one entry; a key outside the type's range gives nothing.
    func storeHandleExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutine, _ scope: GesScope) throws {
        guard case .store(let typeName, let root, let part) = e.kind else { preconditionFailure("A store handle lowers a store expression.") }
        let name = String(typeName.dropFirst())
        guard let type = handleTypes[name], type.isInternal, let root else {
            throw compileError("compile.unsupportedConstruct", e.location, phase: .compile, message: "GameEventScript binary compiler cannot make a handle of '\(typeName)'.")
        }
        if let rootType = type.root, !rootType.isInternal { namedHandleTypes.insert(rootType.name) }
        let key = try expression(root, r, scope)
        let partKey = try part.map { try expression($0, r, scope) }
        r.emit(.makeHandle, d, builder.text(name), key, payload: UInt64(UInt16(truncatingIfNeeded: partKey ?? 0)), flags: partKey == nil ? 0 : Self.elementFlag)
    }
}
