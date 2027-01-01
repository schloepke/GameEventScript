// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

extension GesCompiler {
    // Nested blocks and expressions recurse through `statements` and `expression`. Each statement and expression form
    // lowers in its own function, so that an unoptimized build does not reserve stack for the locals of every form on
    // each level.
    func statements(_ body: [GesStatement], _ r: GesRoutinePlan, _ scope: GesScope) throws {
        var deferredLet: Int?
        for (index, statement) in body.enumerated() {
            let awaitingUse = deferredLet
            deferredLet = nil
            r.location = statement.location
            if case .letBinding = statement.kind {
                deferredLet = try letStatement(statement, body, index, r, scope)
            } else {
                try self.statement(statement, r, scope)
            }
            if let awaitingUse { try requireNoDeferredStoreRead(awaitingUse, r) }
        }
    }

    // The register of the binding when its store read waits for its use.
    private func letStatement(_ statement: GesStatement, _ body: [GesStatement], _ index: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws -> Int? {
        guard case .letBinding(let name, let value) = statement.kind else { preconditionFailure() }
        let deferRead = canDeferStoreLet(name, value, body, index)
        let d = try letBinding(name, value, r, scope, deferRead: deferRead)
        return deferRead ? d : nil
    }

    // Only the forms whose statements nest keep their payload apart from this frame, which stands once per level of nesting.
    private func statement(_ statement: GesStatement, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        switch statement.kind {
        case .condition, .loop, .seeded, .transaction: try nestingStatement(statement, r, scope)
        default: try plainStatement(statement, r, scope)
        }
    }

    private func nestingStatement(_ statement: GesStatement, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        switch statement.kind {
        case .condition(let conditions, let yes, let no): try conditionStatement(conditions, yes, no, statement.location, r, scope)
        case .loop(let names, let sequence, let range, let body): try loopStatement(names, sequence, range, body, statement.location, r, scope)
        case .seeded(let seed, let body):
            try randomPush(seed, r, scope)
            randomScopes += 1
            try statements(body, r, GesScope(scope))
            randomScopes -= 1
            r.location = statement.location
            r.emit(.randomPop)
        case .transaction(let overwrite, let key, let body, let binding): try transactionStatement(overwrite, key, body, binding, statement.location, r, scope)
        default: preconditionFailure()
        }
    }

    private func plainStatement(_ statement: GesStatement, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        switch statement.kind {
        case .assembly(let block): try assembly(block, r, scope)
        case .expression(let value): _ = try expression(value, r, scope)
        case .publish(let publish, let message, let tags): try publishStatement(publish, message, tags, r, scope)
        case .verb(let verb, let path, let value): try verbStatement(verb, path, value, statement.location, r, scope)
        case .result(let value): try returnStatement(value, r, scope)
        case .error: throw invariantViolation("The compiler lowers no source with a syntax error.", statement.location)
        case .refusal(let entry, let place, let detail): try refusalStatement(entry, place, detail, r, scope)
        case .decision(let accept, let detail): try decisionStatement(accept, detail, statement.location, r, scope)
        case .letBinding, .condition, .loop, .seeded, .transaction: preconditionFailure()
        }
    }

    private func decisionStatement(_ accept: Bool, _ detail: String?, _ location: GesSourceLocation, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        // With collected issues, accept and reject return the issues followed by the detail, Nothing without one.
        if let refusals {
            let plain = r.emit(.jumpIfNotTrue, 0, refusals.refused)
            let detailRegister = r.temporary()
            if let detail { r.emit(.loadTag, detailRegister, builder.text(detail)) } else { r.emit(.loadNothing, detailRegister) }
            r.emit(.listBuilderAdd, 0, refusals.builder, detailRegister)
            let issues = r.temporary()
            r.emit(.listBuilderFinish, issues, refusals.builder)
            r.emit(.returnValue, 0, issues)
            r.mark([plain])
        }
        // accept returns true, reject false, reject #detail the Tag (specs/Bytecode.md#entry-tables). As in C#, the
        // generated load has no source range, so it carries no mapping.
        let value = GesExpression(.literal(detail.map { .tag($0) } ?? .boolean(accept)), location.withoutRange)
        r.emit(.returnValue, 0, try expression(value, r, scope))
    }

    // The result is computed inside the `random with` bodies around the statement, which end before the frame does.
    func returnStatement(_ value: GesExpression?, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        endRoutine(try value.map { try expression($0, r, scope) }, r)
    }

    // The function ends here, so whatever reads the expression's register is never reached.
    func failExpression(_ e: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .fail(let tag, let details) = e.kind else { preconditionFailure() }
        let tagRegister = try expression(tag, r, scope)
        let detailsRegister = try details.map { try expression($0, r, scope) }
        let failure = r.temporary()
        createFailure(failure, tagRegister, detailsRegister, r)
        endRoutine(failure, r)
    }

    // A failure from a tag and optional details, which hands on a failure in place of the tag.
    func createFailure(_ d: Int, _ tag: Int, _ details: Int?, _ r: GesRoutinePlan) {
        r.emit(.failure, d, tag, details ?? 0, payload: .init(Int((details == nil ? GesFailureMode.create : .createWithDetails).rawValue)))
    }

    // Ends the routine from inside its open `random with` scopes.
    func endRoutine(_ result: Int?, _ r: GesRoutinePlan) {
        for _ in 0..<randomScopes { r.emit(.randomPop) }
        if let result { r.emit(.returnValue, 0, result) } else { r.emit(.returnVoid) }
    }

    // `refuse`: one issue, a List of the entry, the place's template with `[]` for each index (Nothing for the whole entry), the
    // detail (Nothing without one) and the indexes from left to right, added to the handler's list builder.
    func refusalStatement(_ entry: GesExpression, _ place: [GesRefusalStep]?, _ detail: String?, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard let refusals else { throw invariantViolation("Only a change request handler refuses.", r.location) }
        let entryRegister = try expression(entry, r, scope)
        var indexes: [Int] = []
        var template: String?
        if let place {
            var text = ""
            for step in place {
                text += (text.isEmpty ? "" : ".") + step.name
                guard let index = step.index else { continue }
                text += "[]"
                indexes.append(try expression(index, r, scope))
            }
            template = text
        }
        r.emit(.stageRegister, 0, entryRegister)
        if let template { r.emit(.stageText, 0, builder.text(template)) } else { r.emit(.stageNothing) }
        if let detail { r.emit(.stageTag, 0, builder.text(detail)) } else { r.emit(.stageNothing) }
        for index in indexes { r.emit(.stageRegister, 0, index) }
        r.maxStage = max(r.maxStage, 3 + indexes.count)
        let issue = r.temporary()
        r.emit(.createList, issue)
        let add = r.emit(.jumpIfTrue, 0, refusals.refused)
        r.emit(.listBuilderCreate, refusals.builder)
        r.emit(.loadTrue, refusals.refused)
        r.mark([add])
        r.emit(.listBuilderAdd, 0, refusals.builder, issue)
    }

    func publishStatement(_ publish: Bool, _ message: GesExpression, _ tags: [GesExpression], _ r: GesRoutinePlan, _ scope: GesScope) throws {
        let tagRegisters = try tags.map { try expression($0, r, scope) }
        if case .message(let name, let arguments) = message.kind {
            let regs = try arguments.map { try expression($0.value, r, scope) }
            let bind = builder.importBinding(.outboundMessage, name, arguments.map(\.label))
            r.emit(publish ? (tags.isEmpty ? .publishMessage : .publishMessageWithTags) : (tags.isEmpty ? .emitMessage : .emitMessageWithTags), bind, tags.isEmpty ? 0 : builder.list(tagRegisters), builder.list(regs))
        } else {
            let reg = try expression(message, r, scope)
            r.emit(publish ? (tags.isEmpty ? .publishMessageValue : .publishMessageValueWithTags) : (tags.isEmpty ? .emitMessageValue : .emitMessageValueWithTags), 0, reg, tags.isEmpty ? 0 : builder.list(tagRegisters))
        }
    }

    func conditionStatement(
        _ conditions: [(binding: String?, value: GesExpression, location: GesSourceLocation)],
        _ yes: [GesStatement],
        _ no: [GesStatement],
        _ location: GesSourceLocation,
        _ r: GesRoutinePlan,
        _ scope: GesScope
    ) throws {
        let child = GesScope(scope)
        var branches: [Int] = []
        for (binding, value, _) in conditions { branches.append(r.emit(.jumpIfNotTrue, 0, try condition(binding, value, r, child))) }
        try statements(yes, r, child)
        r.location = location
        let end = r.emit(.jump)
        r.mark(branches)
        try statements(no, r, GesScope(scope))
        r.mark([end])
    }

    // The register an `if` condition tests.
    func condition(_ binding: String?, _ value: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope) throws -> Int {
        guard let binding else { return try expression(value, r, scope) }
        // As in C#: an ordinary let statement, then a presence check of the binding.
        let bound = try letBinding(binding, value, r, scope)
        let reg = r.temporary()
        // The synthetic presence check has no source range in C#, so it carries no mapping.
        let outer = r.location
        r.location = outer.withoutRange
        r.emit(.hasValue, reg, bound)
        r.location = outer
        return reg
    }

    func loopStatement(_ names: [String], _ sequence: GesExpression, _ range: Bool, _ body: [GesStatement], _ location: GesSourceLocation, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        let child = GesScope(scope)
        let items = names.map { name in
            let item = r.local()
            child.values[name] = item
            r.symbols.append((name, item, false))
            return item
        }
        let iterator = try iterator(sequence, range, r, scope, lazy: !Self.containsTransaction(body))
        let start = r.mark()
        let next = r.emit(.iteratorNext, items.count == 1 ? items[0] : builder.list(items), iterator, flags: items.count == 1 ? 0 : 32)
        try statements(body, r, child)
        r.location = location
        r.emit(.jump, 0, 0, start)
        r.mark([next])
        r.emit(.iteratorClose, 0, iterator)
    }

    static func containsTransaction(_ statements: [GesStatement]) -> Bool {
        statements.contains { statement in
            switch statement.kind {
            case .transaction: return true
            case .condition(_, let yes, let no): return containsTransaction(yes) || containsTransaction(no)
            case .loop(_, _, _, let body), .seeded(_, let body): return containsTransaction(body)
            default: return false
            }
        }
    }

    func randomPush(_ seed: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        if let value = scalarConstant(seed), let i = value.integerValue, !value.hasUnit {
            r.emit(.randomPushConstant, payload: .init(bits: UInt64(bitPattern: i)))
        } else {
            let value = try expression(seed, r, scope)
            r.emit(.randomPush, 0, value)
        }
    }

    // A lazy store read is the iterator itself; IteratorNext ends at once when it wrote Nothing. A body that commits
    // reads the List before its first commit instead (specs/Language.md#lazy-store-reads).
    func iterator(_ e: GesExpression, _ range: Bool, _ r: GesRoutinePlan, _ scope: GesScope, lazy: Bool = true) throws -> Int {
        if !range, lazy, let source = try tryEmitLazyStoreSource(e, r, scope) {
            r.lazyStoreSources.remove(source)
            return source
        }
        let target = r.temporary()
        if range, case .range(let from, let to, let step) = e.kind {
            if let a = scalarConstant(from)?.integerValue, let b = scalarConstant(to)?.integerValue, let c = step.map({ scalarConstant($0)?.integerValue }) ?? 1, [a, b, c].allSatisfy({ $0 >= Int16.min && $0 <= Int16.max }),
                scalarConstant(from)?.hasUnit == false, scalarConstant(to)?.hasUnit == false, step == nil || scalarConstant(step!)?.hasUnit == false
            {
                r.emit(.createRangeIteratorShort, target, Int(a), Int(b), payload: .init(bits: UInt64(UInt16(bitPattern: Int16(c)))))
                return target
            }
            let a = try expression(from, r, scope)
            let b = try expression(to, r, scope)
            if let step {
                let c = try expression(step, r, scope)
                r.emit(.createRangeIteratorWithStep, target, a, b, payload: .init(c))
            } else {
                r.emit(.createRangeIterator, target, a, b)
            }
        } else if isCombinedSource(e) {
            var invalid: [Int] = []
            _ = try componentIterator(target, e, &invalid, r, scope)
            r.mark(invalid)
        } else {
            let value = try expression(e, r, scope)
            r.emit(.iteratorCreate, target, value)
        }
        return target
    }

    // A local binding in its own register, as C# declares it for `let`.
    // A deferred store read waits for its single use (CompilerLazyBindings.swift).
    func letBinding(_ name: String, _ value: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope, deferRead: Bool = false) throws -> Int {
        let isHidden = name.hasPrefix(GesSyntaxBinder.hiddenPrefix)
        let d = isHidden ? r.temporary() : r.local()
        // Declared before its value is evaluated, so the symbol precedes bindings declared inside the value.
        if !isHidden { r.symbols.append((name, d, false)) }
        scope.values[name] = d
        if deferRead { r.deferredStoreReads[d] = value } else { _ = try expression(value, r, scope, destination: d) }
        if knownNonList(value, r, scope) { r.nonListBindings.insert(d) }
        if let type = staticTypeName(value, scope) { scope.types[name] = type }
        // As C# ClassifyHandlerSignature: a Handler literal or an alias of a binding with a known signature.
        switch value.kind {
        case .handler(_, let parameters): scope.handlers[name] = parameters.map(\.label)
        case .name(let other): if let labels = scope.handler(other) { scope.handlers[name] = labels }
        default: break
        }
        return d
    }

    // The bytecode's code of what a deferred send waits for.
    static func condition(_ kind: GesWatchKind) -> GesWatchCondition {
        switch kind {
        case .change: .change
        case .creation: .creation
        case .removal: .removal
        case .success: .success
        case .failure: .failure
        case .conflict: .conflict
        case .result: .result
        }
    }

    func literal(_ value: GesConstant, _ target: Int, _ r: GesRoutinePlan) throws {
        let flag = value.unit.unitID
        switch value.kind {
        case .nothing: r.emit(.loadNothing, target)
        case .boolean: r.emit(value.isTrue ? .loadTrue : .loadFalse, target)
        case .integer: r.emit(.loadInteger, target, payload: .init(bits: UInt64(bitPattern: value.integerValue!)), flags: flag)
        case .float: r.emit(.loadFloat, target, payload: .init(bits: value.number.bitPattern), flags: flag)
        case .percentage: r.emit(.loadPercentage, target, payload: .init(bits: value.number.bitPattern))
        case .text: r.emit(.loadText, target, builder.text(value.textValue!))
        case .tag: r.emit(.loadTag, target, builder.text(value.textValue!))
        default: throw invariantViolation("The compiler cannot load a literal of the kind \(value.kind).", r.location)
        }
    }

    // The dispatcher binds no payloads: an unoptimized build reserves stack for the bindings of every case on each
    // call, so each form function reads its own.
    func expression(_ e: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope, destination: Int? = nil) throws -> Int {
        // A read of the register reaches a deferred store read; a plain read keeps the enclosing location, as in C#.
        if !r.deferredStoreReads.isEmpty && destination == nil { try readDeferredName(e, r, scope) }
        let oldLocation = r.location
        r.location = e.location
        defer { r.location = oldLocation }
        if let register = try boundValue(e, r, scope, destination: destination) { return register }
        let d = destination ?? r.temporary()
        if try !scalarLiteral(e, d, r) { try form(e, d, r, scope) }
        return d
    }

    private func readDeferredName(_ e: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        if case .name(let name) = e.kind, let register = scope.get(name) { try emitDeferredStoreRead(register, r, scope, iterate: false) }
    }

    private func boundValue(_ e: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope, destination: Int?) throws -> Int? {
        switch e.kind {
        case .name: try nameValue(e, r, scope, destination: destination)
        case .constant: try expression(constantValue(e), r, scope, destination: destination)
        default: nil
        }
    }

    // Apart from `expression`, because each look at the kind reserves a copy of it in an unoptimized build.
    private func form(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        switch e.kind {
        case .name, .constant: break
        case .assembly, .literal, .handler, .typeValue, .dice, .series: try leafExpression(e, d, r, scope)
        case .unary: try unaryExpression(e, d, r, scope)
        case .binary: try binaryExpression(e, d, r, scope)
        case .between: try betweenExpression(e, d, r, scope)
        case .cast, .check, .signatureCheck: try castExpression(e, d, r, scope)
        case .call: try callExpression(e, d, r, scope)
        case .predicate: try predicateExpression(e, d, r, scope)
        case .extensionCall: try extensionCallExpression(e, d, r, scope)
        case .send: try sendExpression(e, d, r, scope)
        case .watch: try watchExpression(e, d, r, scope)
        case .cancel: try cancelExpression(e, d, r, scope)
        case .subscribe: try subscribeExpression(e, d, r, scope)
        case .fail: try failExpression(e, r, scope)
        case .message: try messageExpression(e, d, r, scope)
        case .constructor: try constructorExpression(e, d, r, scope)
        case .list, .map: try collectionLiteral(e, d, r, scope)
        case .objectPattern: preconditionFailure("an object pattern stands only in its selector")
        case .member: try memberExpression(e, d, r, scope)
        case .storeRead: try storeReadExpression(e, d, r, scope)
        case .store: try storeHandleExpression(e, d, r, scope)
        case .combined: try combinedExpression(e, d, r, scope)
        case .selector: try selectorExpression(e, d, r, scope)
        case .intrinsic: try intrinsicExpression(e, d, r, scope)
        case .range: try rangeExpression(e, d, r, scope)
        case .random: try randomExpression(e, d, r, scope)
        case .seeded: try seededExpression(e, d, r, scope)
        case .choice: try choiceExpression(e, d, r, scope)
        case .generated: try generatedExpression(e, d, r, scope)
        }
    }

    func nameValue(_ e: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope, destination: Int?) throws -> Int {
        guard case .name(let name) = e.kind else { preconditionFailure() }
        guard let value = scope.get(name) else { throw compileError("compile.unresolvedSymbol", e.location, symbol: name, phase: .compile) }
        if destination != nil { try emitDeferredStoreRead(value, r, scope, iterate: false) }
        if let destination, destination != value {
            r.emit(.move, destination, value)
            return destination
        }
        return value
    }

    // The constant's value at the location of its use.
    func constantValue(_ e: GesExpression) throws -> GesExpression {
        guard case .constant(let name) = e.kind else { preconditionFailure() }
        guard let value = constants[name] else { throw invariantViolation("Constant '$\(name)' is not defined.", e.location, symbol: name) }
        return GesExpression(value.kind, e.location)
    }

    // Loads a scalar literal into `d`; false for every other expression.
    func scalarLiteral(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan) throws -> Bool {
        guard let value = scalarConstant(e), [.nothing, .boolean, .integer, .float, .percentage, .text, .tag].contains(value.kind) else { return false }
        try literal(value, d, r)
        return true
    }

    // Forms without nested expressions, and inline assembly.
    func leafExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        switch e.kind {
        case .assembly(let block): try assembly(block, r, scope, destination: d)
        case .literal(let value): try literal(value, d, r)
        case .handler(let name, let parameters): r.emit(.loadHandler, d, 0, builder.textList([name] + parameters.map(\.label)))
        case .typeValue(let typeName):
            guard let reference = GesTypeValueNames.referenceText(typeName) else { throw invariantViolation("':Type' cannot hold '\(typeName)'.", e.location, symbol: typeName) }
            r.emit(.loadType, d, builder.text(reference))
        case .dice(let count, let sides):
            if count > Int(Int16.max) || sides > Int(Int16.max) { throw invariantViolation("The count of a roll passes the limit of its instruction.", e.location) }
            r.emit(.createDice, d, count, sides)
        case .series(let kind): r.emit(.createSeries, d, 0, kind == "fibonacci" ? 1 : 2)
        default: preconditionFailure()
        }
    }

    func unaryExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .unary(let op, let input) = e.kind else { preconditionFailure() }
        if op == .predicate, case .extensionCall(let ns, let function, let args) = input.kind {
            let regs = try args.map { try expression($0.value, r, scope) }
            r.emit(.callExternal, d, builder.importBinding(.extensionCall, ns + "." + function, args.map(\.label)), builder.list(regs), flags: 0x20)
            return
        }
        let a = try expression(input, r, scope)
        if op == .predicate {
            r.emit(.loadTrue, d)
            r.emit(.equal, d, a, d)
        } else {
            r.emit(op.opcode, d, a, payload: op.failureMode.map { .init(Int($0.rawValue)) } ?? 0, flags: op == .parseStrict ? 64 : 0)
        }
    }

    func binaryExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .binary(let op, let left, let right) = e.kind else { preconditionFailure() }
        if op == .default { return try defaultFallback(left, right, d, r, scope) }
        let a = try expression(left, r, scope)
        let short = shortCircuit(op, a, d, r)
        let b = try expression(right, r, scope)
        if op == .multiply && !knownNonList(left, r, scope) && !knownNonList(right, r, scope) {
            listOrNumberProduct(a, b, d, r)
        } else {
            r.emit(op.opcode, d, a, b)
        }
        if let short { r.mark([short]) }
    }

    // `a default b` evaluates b only when a has no value (specs/Language.md#presence-and-emptiness). A scalar literal left operand decides
    // at compile time which operand remains; a scalar literal fallback has no effect, so it keeps the single Default opcode, as in C#.
    func defaultFallback(_ left: GesExpression, _ right: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        if let value = defaultLiteral(left) {
            _ = try expression(value.hasValue ? left : right, r, scope, destination: d)
            return
        }
        let a = try expression(left, r, scope)
        if defaultLiteral(right) != nil {
            r.emit(.default, d, a, try expression(right, r, scope))
            return
        }
        let check = r.temporary()
        r.emit(.hasValue, check, a)
        r.emit(.move, d, a)
        let end = r.emit(.jumpIfTrue, 0, check)
        r.emit(.move, d, try expression(right, r, scope))
        r.mark([end])
    }

    // The value of a scalar literal operand of `default`, including a negated numeric literal such as `-2.5`; nil otherwise.
    func defaultLiteral(_ e: GesExpression) -> GesConstant? {
        if let value = scalarConstant(e), [.nothing, .boolean, .integer, .float, .percentage, .text, .tag].contains(value.kind) { return value }
        if case .unary(.negate, let operand) = e.kind, let value = scalarConstant(operand), [.integer, .float, .percentage].contains(value.kind) { return value }
        return nil
    }

    // The jump that skips the right operand of `or`, `and` and `implies`; nil for every other operator.
    func shortCircuit(_ op: GesBinaryOperator, _ a: Int, _ d: Int, _ r: GesRoutinePlan) -> Int? {
        let shortOpcode: GesBytecodeOpCode? = op == .or ? .or : op == .and ? .and : op == .implies ? .implies : nil
        guard let shortOpcode else { return nil }
        r.emit(shortOpcode, d, a, a)
        return r.emit(op == .or ? .jumpIfTrue : .jumpIfFalse, 0, a)
    }

    // A product of operands that may be lists: two lists form their cartesian product.
    func listOrNumberProduct(_ a: Int, _ b: Int, _ d: Int, _ r: GesRoutinePlan) {
        let check = r.temporary()
        r.emit(.checkType, check, a, Int(GesBytecodeTypeKind.list.rawValue))
        let first = r.emit(.jumpIfNotTrue, 0, check)
        r.emit(.checkType, check, b, Int(GesBytecodeTypeKind.list.rawValue))
        let second = r.emit(.jumpIfNotTrue, 0, check)
        r.emit(.cartesian, d, a, b)
        let done = r.emit(.jump)
        r.mark([first])
        r.mark([second])
        r.emit(.multiply, d, a, b)
        r.mark([done])
    }

    func betweenExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .between(let input, let minimum, let maximum) = e.kind else { preconditionFailure() }
        let value = try expression(input, r, scope)
        let low = try expression(minimum, r, scope)
        let lower = r.temporary()
        r.emit(.greaterOrEqual, lower, value, low)
        r.emit(.and, d, lower, lower)
        let end = r.emit(.jumpIfFalse, 0, lower)
        let high = try expression(maximum, r, scope)
        let upper = r.temporary()
        r.emit(.lessOrEqual, upper, value, high)
        r.emit(.and, d, lower, upper)
        r.mark([end])
    }

    func castExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        switch e.kind {
        case .cast(let value, let type):
            let source = try expression(value, r, scope)
            try cast(d, source, type, r, stateReads: noteHandleStateCast(value, type, scope))
        case .check(let value, let type): try cast(d, expression(value, r, scope), type, r, check: true)
        case .signatureCheck(let value, let message, let labels):
            let source = try expression(value, r, scope)
            r.emit(.checkSignature, d, source, builder.textList([message] + labels))
        default: preconditionFailure()
        }
    }

    func callExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .call(let name, let arguments) = e.kind else { preconditionFailure() }
        // Calls resolve in the callable namespace first, as in C#; only other names bind a local Handler.
        if !callableNames.has(name), let handler = scope.get(name) {
            let regs = try arguments.map { try expression($0.value, r, scope) }
            // As in C#, an unlabeled argument fits its position; a labeled one must name the parameter there.
            if let labels = scope.handler(name), labels.count != arguments.count || zip(arguments, labels).contains(where: { $0.label != "_" && $0.label != $1 }) {
                r.emit(.loadNothing, d)
            } else {
                r.emit(.bindHandler, d, handler, builder.list(regs))
            }
            return
        }
        let key = callableSignature(name, arguments.map(\.label))
        guard definitions[key] != nil else { throw invariantViolation("The compiler could not resolve the callable '\(name)'.", e.location, symbol: name) }
        try stageExpressions(arguments.map(\.value), r, scope)
        r.emit(.call, d, 0, r.call(key), flags: definitions[key]?.kind == "predicate" ? 0x20 : 0)
        r.dependencies.insert(key)
    }

    func predicateExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .predicate(let value, let name) = e.kind else { preconditionFailure() }
        guard let signature = callableNames.resolvePredicate(name, count: value == nil ? 0 : 1)?.signature else {
            throw invariantViolation("The compiler could not resolve the predicate '\(name)'.", e.location, symbol: name)
        }
        if let value { try stageExpressions([value], r, scope) }
        r.emit(.call, d, 0, r.call(signature), flags: 0x20)
        r.dependencies.insert(signature)
    }

    func extensionCallExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .extensionCall(let ns, let function, let arguments) = e.kind else { preconditionFailure() }
        let regs = try arguments.map { try expression($0.value, r, scope) }
        let bind = builder.importBinding(.extensionCall, ns + "." + function, arguments.map(\.label))
        r.emit(.callExternal, d, bind, builder.list(regs))
    }

    func sendExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .send(let publish, let message, let tags, let delay, let timerName, let repeats) = e.kind else { preconditionFailure() }
        let time = try delay.map { try expression($0, r, scope) }
        let key = try timerName.map { try expression($0, r, scope) }
        let tagRegisters = try tags.map { try expression($0, r, scope) }
        var flags: UInt8 = tags.isEmpty ? 0 : 0x40
        let x: Int
        var y = 0
        if case .message(let name, let arguments) = message.kind {
            let values = try arguments.map { try expression($0.value, r, scope) }
            x = builder.importBinding(.outboundMessage, name, arguments.map(\.label))
            y = builder.list(values)
        } else {
            flags |= 0x80
            x = try expression(message, r, scope)
        }
        let op: GesBytecodeOpCode
        if key != nil { op = publish ? .publishNamed : .emitNamed } else { op = publish ? (time == nil ? .publishInstant : .publishAfter) : (time == nil ? .emitInstant : .emitAfter) }
        if repeats { flags |= 0x20 }
        let payload = GesBinaryBuilder.PlanPayload(tags.isEmpty ? 0 : builder.list(tagRegisters), time ?? 0, key ?? 0)
        r.emit(op, d, x, y, payload: payload, flags: flags)
    }

    // A deferred send: the watched handle (or a whole store's type name) in b, the condition word in d.
    func watchExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .watch(let watch) = e.kind else { preconditionFailure() }
        var word = Self.condition(watch.condition).rawValue
        let watched: Int
        if case .store(let typeName, nil, _) = watch.watched.kind {
            watched = r.temporary()
            r.emit(.loadText, watched, builder.text(String(typeName.dropFirst())))
            word |= GesWatchWord.store
        } else {
            watched = try expression(watch.watched, r, scope)
        }
        let key = try watch.name.map { try expression($0, r, scope) }
        if key != nil { word |= GesWatchWord.named }
        if watch.boundIndex >= 0 {
            // The watch word has eight bits for the argument that takes the entry (specs/Bytecode.md#deferred-send-instructions).
            if watch.boundIndex >= Int(UInt8.max) {
                throw invariantViolation("The argument that takes the entry of a deferred send must be among the first 255 arguments.", e.location, symbol: "bound argument")
            }
            word |= UInt16(watch.boundIndex + 1) << GesWatchWord.boundShift
        }
        let tagRegisters = try watch.tags.map { try expression($0, r, scope) }
        var flags: UInt8 = watch.tags.isEmpty ? 0 : 0x40
        let x: Int
        var y = 0
        if case .message(let name, let arguments) = watch.message.kind {
            let values = try arguments.map { try expression($0.value, r, scope) }
            x = builder.importBinding(.outboundMessage, name, arguments.map(\.label))
            y = builder.list(values)
        } else {
            flags |= 0x80
            x = try expression(watch.message, r, scope)
        }
        if watch.every { flags |= 0x20 }
        let payload = GesBinaryBuilder.PlanPayload(watch.tags.isEmpty ? 0 : builder.list(tagRegisters), watched, key ?? 0, Int(word))
        r.emit(watch.publish ? .publishOn : .emitOn, d, x, y, payload: payload, flags: flags)
    }

    func cancelExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .cancel(let mode, let timerName) = e.kind else { preconditionFailure() }
        let key = try timerName.map { try expression($0, r, scope) }
        r.emit(.cancelTimers, d, key ?? 0, payload: .init(Int(mode)))
    }

    // A subscription: the handle in x with mode 0, a whole store's type name with mode 1, or the type name and the root's
    // handle in y with mode 2.
    func subscribeExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .subscribe(let unsubscribe, let target) = e.kind else { preconditionFailure() }
        let x: Int
        var y = 0
        var mode = 0
        if case .store(let typeName, let root, nil) = target.kind, root == nil || GesAstValidator.isRootSubscription(target, handleTypes) {
            x = r.temporary()
            // The name keeps a projection, which names the subscribed view: `X(:P)`.
            let name = GesHandleTypeNames.split(typeName).name
            let projection = GesHandleTypeNames.projection(typeName)
            r.emit(.loadText, x, builder.text(projection.isEmpty ? name : "\(name)(:\(projection))"))
            mode = 1
            if let root {
                y = try expression(root, r, scope)
                mode = 2
            }
        } else {
            x = try expression(target, r, scope)
        }
        r.emit(unsubscribe ? .unsubscribe : .subscribe, d, x, y, payload: .init(mode))
    }

    func messageExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .message(let name, let arguments) = e.kind else { preconditionFailure() }
        let regs = try arguments.map { try expression($0.value, r, scope) }
        r.emit(.loadMessage, d, builder.textList([name] + arguments.map(\.label)), builder.list(regs))
    }

    func constructorExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .constructor(let type, let arguments) = e.kind else { preconditionFailure() }
        try constructor(type, arguments, d, r, scope)
    }

    func collectionLiteral(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        switch e.kind {
        case .list(let items):
            let location = r.location
            if items.allSatisfy({ scalarConstant($0) != nil }) { r.location = .init(sourceName: "UnknownSource") }
            try stageExpressions(items, r, scope)
            r.location = location
            r.emit(.createList, d)
        case .map(let entries):
            try stageExpressions(entries.map(\.1), r, scope)
            r.emit(.createMap, d, builder.textList(entries.map(\.0)))
        default: preconditionFailure()
        }
    }

    func memberExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .member(let value, let name) = e.kind else { preconditionFailure() }
        let a = try expression(value, r, scope)
        try handleMemberAccess(value, name, d, a, r, scope)
    }

    func combinedExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .combined(let operation, let sources) = e.kind else { preconditionFailure() }
        try combinedCollection(operation, sources, d, r, scope)
    }

    func selectorExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .selector(let value, let selection) = e.kind else { preconditionFailure() }
        try selector(value, selection, d, r, scope)
    }

    func intrinsicExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .intrinsic(let name, let args) = e.kind else { preconditionFailure() }
        try intrinsic(name, args, d, r, scope)
    }

    func rangeExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .range(let from, let to, let step) = e.kind else { preconditionFailure() }
        let a = try expression(from, r, scope)
        let b = try expression(to, r, scope)
        if let step {
            let c = try expression(step, r, scope)
            r.emit(.createRangeWithStep, d, a, b, payload: .init(c))
        } else {
            r.emit(.createRange, d, a, b)
        }
    }

    func randomExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .random(let from, let to) = e.kind else { preconditionFailure() }
        let a = try expression(from, r, scope)
        let b = try expression(to, r, scope)
        r.emit(from.decimalLiteral || to.decimalLiteral ? .randomTakeFloat : .randomTake, d, a, b)
    }

    func seededExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .seeded(let seed, let value) = e.kind else { preconditionFailure() }
        try randomPush(seed, r, scope)
        randomScopes += 1
        _ = try expression(value, r, scope, destination: d)
        randomScopes -= 1
        r.emit(.randomPop)
    }

    func choiceExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .choice(let branches, let fallback) = e.kind else { preconditionFailure() }
        var ends: [Int] = []
        for (value, condition) in branches {
            let c = try expression(condition, r, scope)
            let branch = r.emit(.jumpIfNotTrue, 0, c)
            // As C# EmitGuardedChoiceInto: read each value, then move it into the result.
            let result = try expression(value, r, scope)
            if result != d { r.emit(.move, d, result) }
            ends.append(r.emit(.jump))
            r.mark([branch])
        }
        let otherwise = try expression(fallback, r, scope)
        if otherwise != d { r.emit(.move, d, otherwise) }
        r.mark(ends)
    }

    func generatedExpression(_ e: GesExpression, _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        guard case .generated(_, let name, let source, let range, let condition, let projection) = e.kind else { preconditionFailure() }
        let collector = r.temporary()
        r.emit(.listBuilderCreate, collector)
        let child = GesScope(scope)
        let item = r.local()
        // In front of the symbols of its source, as in C#.
        r.symbols.append((name, item, false))
        let iterator = try iterator(source, range, r, scope)
        child.values[name] = item
        let begin = r.mark()
        let next = r.emit(.iteratorNext, item, iterator)
        let skip = try condition.map { r.emit(.jumpIfNotTrue, 0, try expression($0, r, child)) }
        let value = try expression(projection, r, child)
        r.emit(.listBuilderAdd, 0, collector, value)
        if let skip { r.mark([skip]) }
        r.emit(.jump, 0, 0, begin)
        r.mark([next])
        r.emit(.iteratorClose, 0, iterator)
        r.emit(.listBuilderFinish, d, collector)
    }

    static let splitTypes: Set<String> = ["__split", "__splitWhitespace"]

    // Built-in types whose constructor builds data from labeled or several arguments instead of casting one value.
    static let dataTypes: Set<String> = ["number", "range", "message", "nothing", "percentage", "boolean", "text", "tag", "list", "map", "dice", "bytes", "handler", "instant", "dateTime", "date", "time", "yearWeek", "yearMonth", "duration"]

    func constructor(_ type: String, _ arguments: [GesArgument], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        if Self.splitTypes.contains(type) { return try splitText(arguments, d, r, scope) }
        if type == "failure" { return try failureConstructor(arguments, d, r, scope) }
        if type == "record" || type == "series" || type == "handlerSet" || Self.dataTypes.contains(type) && (arguments.count != 1 || arguments[0].label != "_") { return try constructData(type, arguments, d, r, scope) }
        if type == "vector" || type == "point" { return try spatial(type, arguments, d, r, scope) }
        if let record = records[type] { return try recordConstructor(type, record, arguments, d, r, scope) }
        if type.first?.isUppercase == true, externalTypeNames.contains(type) { return try externalConstructor(type, arguments, d, r, scope) }
        guard arguments.count == 1 else { throw invariantViolation("The constructor ':\(type)' takes one argument.", r.location, symbol: type) }
        try cast(d, expression(arguments[0].value, r, scope), type, r)
    }

    // The arguments evaluate in source order; the validator has checked their positions.
    func failureConstructor(_ arguments: [GesArgument], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        let inputs = try arguments.map { try expression($0.value, r, scope) }
        let detailsFirst = arguments[0].label == "details"
        createFailure(d, inputs[detailsFirst ? 1 : 0], inputs.count == 1 ? nil : inputs[detailsFirst ? 0 : 1], r)
    }

    func splitText(_ arguments: [GesArgument], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        let regs = try arguments.map { try expression($0.value, r, scope) }
        r.emit(.splitText, d, regs[0], regs.count > 1 ? regs[1] : 0, payload: regs.count == 1 ? 1 : 0)
    }

    func constructData(_ type: String, _ arguments: [GesArgument], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        let regs = try arguments.map { try expression($0.value, r, scope) }
        r.emit(.constructData, d, builder.text(type), builder.list(regs), payload: .init(builder.textList(arguments.map(\.label))))
    }

    func spatial(_ type: String, _ arguments: [GesArgument], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        if arguments.count == 1 && arguments[0].label == "_" { return try cast(d, expression(arguments[0].value, r, scope), type, r) }
        let first = arguments.first?.label ?? "_"
        // Start 0 may lift a spatial first component, which a labeled `x` must not do.
        let start = first == "x" ? 3 : ["x", "y", "z"].firstIndex(of: first) ?? 0
        try stageExpressions(arguments.map(\.value), r, scope)
        r.emit(type == "vector" ? .createVector : .createPoint, d, start)
    }

    func recordConstructor(_ type: String, _ record: GesRecord, _ arguments: [GesArgument], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        var unnamed = 0
        let args = record.fields.filter { $0.label != nil }.map { field -> GesExpression in
            let value: GesExpression?
            if field.label == "_" {
                let values = arguments.filter { $0.label == "_" }
                value = unnamed < values.count ? values[unnamed].value : nil
                unnamed += 1
            } else {
                value = arguments.first { $0.label == field.label }?.value
            }
            return value ?? .init(.literal(.nothing), r.location)
        }
        try stageExpressions(args, r, scope)
        r.emit(.createRecord, d, builder.recordIDs[type] ?? records.keys.sorted(by: GesText.scalarLess).firstIndex(of: type)!)
        r.dependencies.insert(callableSignature(type, record.fields.compactMap(\.label)))
    }

    // The arguments evaluate in source order; the validator has checked that the type has this constructor.
    func externalConstructor(_ type: String, _ arguments: [GesArgument], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        let labels = arguments.map(\.label)
        try stageExpressions(arguments.map(\.value), r, scope)
        r.emit(.createExternalType, d, builder.importBinding(.externalType, type, labels), builder.textList(labels))
    }

    func intrinsic(_ name: String, _ args: [GesExpression], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        if name == "min" || name == "max" {
            // As C# EmitVariadic: each further operand is evaluated right before it is combined.
            guard let first = args.first else {
                r.emit(.loadNothing, d)
                return
            }
            let value = try expression(first, r, scope)
            if value != d { r.emit(.move, d, value) }
            for argument in args.dropFirst() { r.emit(name == "min" ? .min : .max, d, d, try expression(argument, r, scope)) }
            return
        }
        let regs = try args.map { try expression($0, r, scope) }
        let signatures: [String: [Int: GesBytecodeOpCode]] = [
            "clamp": [3: .clamp], "atan2": [2: .atan2], "hypot": [2: .hypot2D, 3: .hypot3D], "distance": [2: .distance, 4: .distance2D, 6: .distance3D], "distanceSquared": [2: .distanceSquared, 4: .distanceSquared2D, 6: .distanceSquared3D],
            "lengthSquared": [1: .lengthSquared, 2: .lengthSquared2D, 3: .lengthSquared3D], "normalize": [1: .normalize, 2: .normalize2D, 3: .normalize3D], "dot": [2: .dot, 4: .dot2D, 6: .dot3D], "cross": [2: .cross, 4: .cross2D, 6: .cross3D],
            "angleBetween": [2: .angleBetween, 4: .angleBetween2D, 6: .angleBetween3D],
        ]
        guard let opcode = signatures[name]?[regs.count] else { throw invariantViolation("Intrinsic '\(name)' takes another number of arguments than \(regs.count).", r.location, symbol: name) }
        let more = Array(regs.dropFirst(2)) + [0, 0, 0, 0]
        r.emit(opcode, d, regs[0], regs.count > 1 ? regs[1] : 0, payload: .init(more[0], more[1], more[2], more[3]))
    }
}

extension GesUnaryOperator {
    // Opcode of every operator lowered as one instruction; `predicate` lowers to a comparison instead.
    var opcode: GesBytecodeOpCode {
        switch self {
        case .negate: .negate
        case .not: .not
        case .parse, .parseStrict: .parseLiteral
        case .empty: .isEmpty
        case .hasValue: .hasValue
        case .abs: .abs
        case .naturalLog: .logN
        case .exp: .exp
        case .chance: .chance
        case .floor: .floor
        case .ceil: .ceil
        case .truncate: .truncate
        case .degreeToRadians: .degreeToRadians
        case .degreeFromRadians: .degreeFromRadians
        case .wrapDegree: .wrapDegree
        case .roundHalfEven: .roundHalfEven
        case .roundHalfUp: .roundHalfUp
        case .roundHalfDown: .roundHalfDown
        case .sin: .sin
        case .cos: .cos
        case .tan: .tan
        case .asin: .asin
        case .acos: .acos
        case .atan: .atan
        case .typeOf: .typeOf
        case .isFailure, .failureOf, .failureDetailsOf: .failure
        case .predicate: .equal
        }
    }

    // What a `failure` instruction of the operator reads.
    var failureMode: GesFailureMode? {
        switch self {
        case .isFailure: .test
        case .failureOf: .tag
        case .failureDetailsOf: .details
        default: nil
        }
    }
}

extension GesBinaryOperator {
    var opcode: GesBytecodeOpCode {
        switch self {
        case .add: .add
        case .subtract: .subtract
        case .multiply: .multiply
        case .divide: .divide
        case .power: .power
        case .integerDivide: .integerDivide
        case .modulo: .modulo
        case .remainder: .remainder
        case .equal: .equal
        case .notEqual: .notEqual
        case .less: .less
        case .greater: .greater
        case .lessOrEqual: .lessOrEqual
        case .greaterOrEqual: .greaterOrEqual
        case .default: .default
        case .or: .or
        case .and: .and
        case .xor: .xor
        case .implies: .implies
        case .contains: .contains
        case .containsValue: .containsValue
        case .startsWith: .startsWith
        case .endsWith: .endsWith
        case .union: .union
        case .intersect: .intersect
        case .zip: .zip
        }
    }
}
