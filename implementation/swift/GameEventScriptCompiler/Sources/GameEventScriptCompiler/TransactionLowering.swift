// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// A record a block writes into and, by field in first-write order, the records inside it that verbs at nested paths write. A
// field's record is one for every element of its List.
final class GesWrittenRecord {
    let definition: GesRecord
    private(set) var inner: [(field: String, inList: Bool, record: GesWrittenRecord)] = []

    init(_ definition: GesRecord) { self.definition = definition }

    func into(_ step: GesVerbStep) -> GesWrittenRecord {
        if let written = inner.first(where: { $0.field == step.field }) { return written.record }
        let added = GesWrittenRecord(step.record)
        inner.append((step.field, step.inList, added))
        return added
    }

    // A record whose constructor clamps, computes or bounds a field passes every written entry through it before the commit, so
    // that the store holds only what the constructor could have built; so does one with such a written record inside.
    var needsNormalization: Bool { definition.fields.contains { $0.hasRule } || inner.contains { $0.record.needsNormalization } }
}

extension GesField {
    // Whether the constructor may change the field's value: it clamps, computes or bounds it.
    fileprivate var hasRule: Bool { computed != nil || isTypedList || (minimum != nil && maximum != nil) }
}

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

    // The operand word that carries the bound of a List; a List without a bound has none.
    private func listBoundOperand(_ field: GesField, _ location: GesSourceLocation) throws -> Int {
        if field.listBound > Int64(UInt16.max) {
            throw compileError(
                GesDiagnosticCodes.compileNumericLimitExceeded,
                location,
                symbol: field.name,
                phase: .compile,
                message: "The List '\(field.name)' is bounded to \(field.listBound) elements, but a verb reaches only Lists of at most \(UInt16.max)."
            )
        }
        return Int(max(field.listBound, 0))
    }

    // The operand word that names a field; 0xFFFF names the whole entry.
    private func fieldOperand(_ index: Int, _ location: GesSourceLocation) throws -> Int {
        if index >= Self.wholeRecordField {
            throw compileError(GesDiagnosticCodes.compileNumericLimitExceeded, location, phase: .compile, message: "A verb reaches only the first \(Self.wholeRecordField) fields of a record.")
        }
        return index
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
        for write in transactionWrites! where write.type.isInternal && write.record.needsNormalization { transactionNormalization(write.type.name, write.record, r) }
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

    private func transactionNormalization(_ type: String, _ write: GesWrittenRecord, _ r: GesRoutine) {
        let store = builder.text(type)
        let row = r.temporary()
        let record = r.temporary()
        let loop = r.mark()
        let next = r.emit(.transactionNext, row, store)
        var fields: [Int] = []
        for field in write.definition.fields where field.label != nil {
            let value = r.temporary()
            r.emit(.memberAccess, value, builder.text(field.name), row)
            fields.append(value)
            innerNormalization(write, field, value, r)
        }
        stage(fields, r)
        createRecord(record, write.definition, r)
        r.emit(.transactionReplace, 0, store, record)
        r.emit(.jump, 0, 0, loop)
        r.mark([next])
    }

    // Replaces what a field of a written record holds by what the constructors of the written records inside it make of it.
    private func innerNormalization(_ outer: GesWrittenRecord, _ field: GesField, _ value: Int, _ r: GesRoutine) {
        guard let (_, inList, inner) = outer.inner.first(where: { $0.field == field.name }), inner.needsNormalization else { return }
        if !inList {
            recordNormalization(inner, value, r)
            return
        }

        let iterator = r.temporary()
        let builder = r.temporary()
        let item = r.temporary()
        let absent = r.emit(.iteratorCreateOrJump, iterator, value)
        r.emit(.listBuilderCreate, builder)
        let loop = r.mark()
        let end = r.emit(.iteratorNext, item, iterator)
        recordNormalization(inner, item, r)
        r.emit(.listBuilderAdd, 0, builder, item)
        r.emit(.jump, 0, 0, loop)
        r.mark([end])
        r.emit(.iteratorClose, 0, iterator)
        r.emit(.listBuilderFinish, value, builder)
        r.mark([absent])
    }

    // Passes a record inside an entry through its constructor, the records inside it first. TransactionReplace checks the entry's
    // own fields; here a field with a rule that had a value and has none now rejects the block.
    private func recordNormalization(_ write: GesWrittenRecord, _ value: Int, _ r: GesRoutine) {
        var kept = [r.emit(.jumpIfNothing, 0, value)]
        var fields: [Int] = []
        for field in write.definition.fields {
            let before = r.temporary()
            r.emit(.memberAccess, before, builder.text(field.name), value)
            fields.append(before)
            if field.label != nil { innerNormalization(write, field, before, r) }
        }

        stage(zip(fields, write.definition.fields).filter { $0.1.label != nil }.map(\.0), r)
        createRecord(value, write.definition, r)
        var broken: [Int] = []
        for (before, field) in zip(fields, write.definition.fields) where field.hasRule {
            let after = r.temporary()
            let absent = r.emit(.jumpIfNothing, 0, before)
            r.emit(.memberAccess, after, builder.text(field.name), value)
            broken.append(r.emit(.jumpIfNothing, 0, after))
            r.mark([absent])
        }
        if !broken.isEmpty {
            kept.append(r.emit(.jump))
            r.mark(broken)
            r.emit(.transactionVerb, payload: .init(0, 0, Int(GesTransactionReason.fieldRule.rawValue), Int(GesTransactionVerbKind.reject.rawValue)))
        }
        r.mark(kept)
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
        r.emit(.transactionVerb, 0, store, record, payload: .init(0, 0, 0, Int(GesTransactionVerbKind.setDefaults.rawValue)))
        r.mark([skip])
    }

    // Before a verb at a nested path, the store learns the records the path goes through from their constructors without
    // arguments, which an absent one is made from, and the bound of the List at its end. A store that knows them also knows its
    // fields.
    private func pathDefaults(_ target: GesVerbTarget, _ steps: [GesVerbStep], _ location: GesSourceLocation, _ r: GesRoutine) throws {
        let store = builder.text(target.type.name)
        let path = builder.text(target.path!)
        let skip = r.emit(.transactionPath, 0, store, payload: .init(0, 0, path, Int(GesPathVerb.defaults)))
        transactionDefaults(target, r)
        var defaults: [Int] = []
        for step in steps {
            let parameters = step.record.fields.count { $0.label != nil }
            for _ in 0..<parameters { r.emit(.stageNothing) }
            r.maxStage = max(r.maxStage, parameters)
            let record = r.temporary()
            createRecord(record, step.record, r)
            defaults.append(record)
        }
        r.emit(.transactionPath, 0, store, payload: .init(try listBoundOperand(target.field!, location), builder.list(defaults), path, Int(GesPathVerb.setDefaults)))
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
            r.emit(.transactionVerb, 0, store, handle, payload: .init(0, 0, 0, Int(kind.rawValue)))
            return
        }

        // An external store applies its schema's defaults and rules itself when the block commits.
        let external = !target.type.isInternal
        noteWrite(target)
        if let steps = target.steps { try pathDefaults(target, steps, location, r) } else if !external { transactionDefaults(target, r) }
        let handle = try expression(target.handle!, r, scope)
        if let path = target.path {
            // A place inside a field: the indexes from left to right, then the value. The host checks and converts it for an
            // external type; in an internal store a value that `set` or `append` writes is cast to the type of its place here.
            var indexes = try target.indexes.map { try expression($0, r, scope) }
            var operand = try value.map { try expression($0, r, scope) } ?? 0
            var checkedCast = false
            if target.steps != nil, let field = target.field, verb == .append || verb == .set && (target.index != nil || !field.isTypedList) {
                let cast = r.temporary()
                try self.cast(cast, operand, field.elementType ?? field.type, r)
                checkedCast = verb == .set
                if checkedCast { indexes.append(operand) }
                operand = cast
            }
            let verbs: [GesVerbKind: GesChangeVerb] = [
                .set: .set, .add: .add, .subtract: .subtract, .scale: .scale, .raise: .raise, .lower: .lower, .append: .append, .removeFirst: .removeFirst,
            ]
            r.emit(
                .transactionPath,
                0,
                store,
                handle,
                payload: .init(operand, builder.list(indexes), builder.text(path), Int(verbs[verb]!.pathVerb!)),
                flags: checkedCast ? Self.checkedCastFlag : 0
            )
            return
        }
        let field = target.field
        let fieldIndex = target.fieldIndex < 0 ? Self.wholeRecordField : try fieldOperand(target.fieldIndex, location)
        let element = try target.index.map { try expression($0, r, scope) }
        let elementFlag = element == nil ? 0 : Self.elementFlag
        switch verb {
        case .set:
            let value = try expression(value!, r, scope)
            let typeName: String? = field.flatMap { field in element != nil ? field.elementType : field.isTypedList ? nil : field.type }
            guard let typeName, !external else {
                r.emit(.transactionStore, 0, store, handle, payload: .init(value, element ?? 0, fieldIndex, 0), flags: elementFlag)
                return
            }
            let cast = r.temporary()
            try self.cast(cast, value, typeName, r)
            r.emit(.transactionStore, 0, store, handle, payload: .init(cast, element ?? 0, fieldIndex, value), flags: elementFlag | Self.checkedCastFlag)
        case .append:
            let value = try expression(value!, r, scope)
            var cast = value
            if !external {
                cast = r.temporary()
                try self.cast(cast, value, field!.elementType!, r)
            }
            let bound = field!.listBound > 0 ? try listBoundOperand(field!, location) : 0xFFFF
            r.emit(.transactionVerb, 0, store, handle, payload: .init(cast, bound, fieldIndex, Int(GesTransactionVerbKind.append.rawValue)))
        case .removeFirst:
            r.emit(.transactionVerb, 0, store, handle, payload: .init(0, 0, fieldIndex, Int(GesTransactionVerbKind.removeFirst.rawValue)))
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
            r.emit(.transactionArithmetic, 0, store, handle, payload: .init(value, element ?? 0, fieldIndex, Int(op.rawValue)), flags: elementFlag)
        }
    }

    private func noteWrite(_ target: GesVerbTarget) {
        let root: GesWrittenRecord
        if let written = transactionWrites!.first(where: { $0.type === target.type }) {
            root = written.record
        } else {
            root = GesWrittenRecord(target.record)
            transactionWrites!.append((target.type, root))
        }
        var written = root
        for step in target.steps ?? [] { written = written.into(step) }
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
        r.emit(.makeHandle, d, builder.text(name), key, payload: .init(partKey ?? 0), flags: partKey == nil ? 0 : Self.elementFlag)
    }
}
