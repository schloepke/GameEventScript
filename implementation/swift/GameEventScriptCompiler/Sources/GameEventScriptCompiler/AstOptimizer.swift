// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Replaces constant references and folds constant subexpressions after validation, before lowering.
// Mirrors GesAstOptimizer of the C# reference compiler rule for rule, so both ports lower the same tree.
struct GesAstOptimizer {
    let constants: [String: GesExpression]

    // Every rewrite returns nil for an unchanged node, so unchanged definitions, statements and lists keep their storage.
    func definition(_ d: GesDefinition) -> GesDefinition? {
        guard let body = statements(d.statements) else { return nil }
        return .init(
            kind: d.kind,
            name: d.name,
            parameters: d.parameters,
            statements: body,
            required: d.required,
            excluded: d.excluded,
            alternatives: d.alternatives,
            location: d.location
        )
    }

    func record(_ r: GesRecord) -> GesRecord? {
        let fields = Self.changedMap(r.fields) { field -> GesField? in
            let minimum = field.minimum.flatMap(changed)
            let maximum = field.maximum.flatMap(changed)
            let computed = field.computed.flatMap(changed)
            let fallback = field.fallback.flatMap(changed)
            guard minimum != nil || maximum != nil || computed != nil || fallback != nil else { return nil }
            return .init(
                name: field.name,
                type: field.type,
                label: field.label,
                minimum: minimum ?? field.minimum,
                maximum: maximum ?? field.maximum,
                computed: computed ?? field.computed,
                fallback: fallback ?? field.fallback,
                elementType: field.elementType,
                listBound: field.listBound,
                listExact: field.listExact,
                location: field.location
            )
        }
        guard let fields else { return nil }
        return .init(name: r.name, fields: fields, location: r.location)
    }

    func module(_ m: GesModule) -> GesModule? {
        let definitions = Self.changedMap(m.definitions, definition)
        let records = Self.changedMap(m.records, record)
        guard definitions != nil || records != nil else { return nil }
        return .init(name: m.name, definitions: definitions ?? m.definitions, constants: m.constants, records: records ?? m.records, location: m.location)
    }

    func statements(_ list: [GesStatement]) -> [GesStatement]? { Self.changedMap(list, statement) }

    // The forms with statements inside build in functions of their own, because every nested block repeats these frames.
    func statement(_ s: GesStatement) -> GesStatement? {
        guard let kind = statementKind(s.kind) else { return nil }
        return .init(kind: kind, location: s.location)
    }

    private func statementKind(_ kind: GesStatement.Kind) -> GesStatement.Kind? {
        switch kind {
        case .condition: conditionKind(kind)
        case .loop: loopKind(kind)
        case .seeded: seededKind(kind)
        case .transaction: transactionKind(kind)
        default: plainKind(kind)
        }
    }

    private func conditionKind(_ kind: GesStatement.Kind) -> GesStatement.Kind? {
        guard case .condition(let conditions, let then, let otherwise) = kind else { return nil }
        let optimizedConditions = Self.changedMap(conditions) { condition in changed(condition.value).map { (condition.binding, $0, condition.location) } }
        let optimizedThen = statements(then)
        let optimizedOtherwise = statements(otherwise)
        guard optimizedConditions != nil || optimizedThen != nil || optimizedOtherwise != nil else { return nil }
        return .condition(optimizedConditions ?? conditions, optimizedThen ?? then, optimizedOtherwise ?? otherwise)
    }

    private func loopKind(_ kind: GesStatement.Kind) -> GesStatement.Kind? {
        guard case .loop(let names, let source, let flag, let body) = kind else { return nil }
        let value = changed(source)
        let optimizedBody = statements(body)
        guard value != nil || optimizedBody != nil else { return nil }
        return .loop(names, value ?? source, flag, optimizedBody ?? body)
    }

    private func seededKind(_ kind: GesStatement.Kind) -> GesStatement.Kind? {
        guard case .seeded(let seed, let body) = kind else { return nil }
        let value = changed(seed)
        let optimizedBody = statements(body)
        guard value != nil || optimizedBody != nil else { return nil }
        return .seeded(value ?? seed, optimizedBody ?? body)
    }

    private func transactionKind(_ kind: GesStatement.Kind) -> GesStatement.Kind? {
        guard case .transaction(let overwrite, let key, let body, let binding) = kind else { return nil }
        let optimizedKey = key.flatMap(changed)
        let optimizedBody = statements(body)
        guard optimizedKey != nil || optimizedBody != nil else { return nil }
        return .transaction(overwrite, optimizedKey ?? key, optimizedBody ?? body, binding)
    }

    private func plainKind(_ kind: GesStatement.Kind) -> GesStatement.Kind? {
        switch kind {
        case .assembly: return nil
        case .expression(let e):
            guard let value = changed(e) else { return nil }
            return .expression(value)
        case .letBinding(let name, let e):
            guard let value = changed(e) else { return nil }
            return .letBinding(name, value)
        case .publish(let publish, let message, let tags):
            let value = changed(message)
            let optimizedTags = Self.changedMap(tags, changed)
            guard value != nil || optimizedTags != nil else { return nil }
            return .publish(publish, value ?? message, optimizedTags ?? tags)
        case .verb(let verb, let path, let value):
            let optimizedPath = changed(path)
            let optimizedValue = value.flatMap(changed)
            guard optimizedPath != nil || optimizedValue != nil else { return nil }
            return .verb(verb, optimizedPath ?? path, optimizedValue ?? value)
        case .decision, .error, .condition, .loop, .seeded, .transaction: return nil
        case .result(let e):
            guard let value = e.flatMap(changed) else { return nil }
            return .result(value)
        case .refusal(let entry, let place, let detail):
            let optimizedEntry = changed(entry)
            let optimizedPlace = place.flatMap { steps in Self.changedMap(steps) { step in step.index.flatMap(changed).map { GesRefusalStep(name: step.name, index: $0) } } }
            guard optimizedEntry != nil || optimizedPlace != nil else { return nil }
            return .refusal(optimizedEntry ?? entry, optimizedPlace ?? place, detail)
        }
    }

    // Copies `list` on the first changed element only; nil when `transform` changed nothing.
    static func changedMap<T>(_ list: [T], _ transform: (T) -> T?) -> [T]? {
        var result: [T]?
        for index in list.indices {
            guard let value = transform(list[index]) else { continue }
            if result == nil { result = list }
            result![index] = value
        }
        return result
    }

    func changed(_ e: GesExpression) -> GesExpression? {
        let optimized = expression(e)
        return optimized === e ? nil : optimized
    }

    func changed(_ a: GesExpression, _ b: GesExpression) -> (GesExpression, GesExpression)? {
        let x = expression(a)
        let y = expression(b)
        return x === a && y === b ? nil : (x, y)
    }

    func changedList(_ list: [GesExpression]) -> [GesExpression]? { Self.changedMap(list, changed) }

    func changedArguments(_ list: [GesArgument]) -> [GesArgument]? { Self.changedMap(list) { argument in changed(argument.value).map { GesArgument(label: argument.label, value: $0) } } }

    // Children are optimized first; an unchanged node is reused instead of rebuilt, so only folded subtrees allocate.
    // Nested expressions recurse through this function and optimizedChildren, which build each form in a function of
    // its own, so that an unoptimized build does not reserve stack for every form on each level.
    func expression(_ e: GesExpression) -> GesExpression {
        switch e.kind {
        case .assembly, .literal, .name, .handler, .typeValue, .dice, .series: return e
        case .constant(let name): return constant(name, e)
        default: break
        }
        guard let kind = optimizedChildren(e.kind) else { return fold(e) }
        let optimized = GesExpression(kind, e.location)
        optimized.decimalLiteral = e.decimalLiteral
        return fold(optimized)
    }

    func constant(_ name: String, _ e: GesExpression) -> GesExpression {
        guard let value = constants[name] else { return e }
        let substituted = GesExpression(value.kind, e.location)
        substituted.decimalLiteral = value.decimalLiteral
        return fold(substituted)
    }

    // The kind with its optimized children; nil when no child changed. The dispatcher binds no payloads: an
    // unoptimized build reserves stack for the bindings of every case on each call, so each group reads its own.
    // The groups are never inlined: optimized builds would otherwise merge all of them into the recursive frame
    // (nested lists at the nesting limit: 233 instead of 125 KB of stack, arm64).
    func optimizedChildren(_ kind: GesExpression.Kind) -> GesExpression.Kind? {
        switch kind {
        case .assembly, .literal, .name, .constant, .handler, .typeValue, .dice, .series: return nil
        case .unary, .member, .cast, .check, .signatureCheck, .predicate, .store, .storeRead: return optimizedOperand(kind)
        case .binary, .random, .seeded: return optimizedPair(kind)
        case .call, .extensionCall, .constructor, .message: return optimizedArguments(kind)
        case .between, .list, .combined, .intrinsic, .map: return optimizedItems(kind)
        case .send, .watch, .cancel, .subscribe, .fail, .range, .choice, .generated: return optimizedClauses(kind)
        case .selector: return optimizedSelector(kind)
        }
    }

    @inline(never) func optimizedOperand(_ kind: GesExpression.Kind) -> GesExpression.Kind? {
        switch kind {
        case .unary(let op, let a): return changed(a).map { .unary(op, $0) }
        case .member(let target, let name): return changed(target).map { .member($0, name) }
        case .cast(let value, let type): return changed(value).map { .cast($0, type) }
        case .check(let value, let type): return changed(value).map { .check($0, type) }
        case .signatureCheck(let value, let message, let labels): return changed(value).map { .signatureCheck($0, message, labels) }
        case .predicate(let value, let name): return value.flatMap(changed).map { .predicate($0, name) }
        case .store(let type, let root, let part):
            let optimizedRoot = root.flatMap(changed)
            let optimizedPart = part.flatMap(changed)
            guard optimizedRoot != nil || optimizedPart != nil else { return nil }
            return .store(type, optimizedRoot ?? root, optimizedPart ?? part)
        case .storeRead(let type, let root, let read): return root.flatMap(changed).map { .storeRead(type, $0, read) }
        default: preconditionFailure()
        }
    }

    @inline(never) func optimizedPair(_ kind: GesExpression.Kind) -> GesExpression.Kind? {
        switch kind {
        case .binary(let op, let a, let b): return changed(a, b).map { .binary(op, $0.0, $0.1) }
        case .random(let from, let to): return changed(from, to).map { .random($0.0, $0.1) }
        case .seeded(let seed, let body): return changed(seed, body).map { .seeded($0.0, $0.1) }
        default: preconditionFailure()
        }
    }

    @inline(never) func optimizedArguments(_ kind: GesExpression.Kind) -> GesExpression.Kind? {
        switch kind {
        case .call(let name, let args): return changedArguments(args).map { .call(name, $0) }
        case .extensionCall(let ns, let name, let args): return changedArguments(args).map { .extensionCall(ns, name, $0) }
        case .constructor(let type, let args): return changedArguments(args).map { .constructor(type, $0) }
        case .message(let name, let args): return changedArguments(args).map { .message(name, $0) }
        default: preconditionFailure()
        }
    }

    @inline(never) func optimizedItems(_ kind: GesExpression.Kind) -> GesExpression.Kind? {
        switch kind {
        case .between(let a, let b, let c): return changedList([a, b, c]).map { .between($0[0], $0[1], $0[2]) }
        case .list(let items): return changedList(items).map { .list($0) }
        case .combined(let mode, let sources): return changedList(sources).map { .combined(mode, $0) }
        case .intrinsic(let name, let args): return changedList(args).map { .intrinsic(name, $0) }
        case .map(let entries): return Self.changedMap(entries) { entry in changed(entry.1).map { (entry.0, $0) } }.map { .map($0) }
        default: preconditionFailure()
        }
    }

    // Forms with optional or repeated parts, each rebuilt only when one of them changed.
    @inline(never) func optimizedClauses(_ kind: GesExpression.Kind) -> GesExpression.Kind? {
        switch kind {
        case .send(let publish, let message, let tags, let delay, let name, let repeats):
            let value = changed(message)
            let optimizedTags = changedList(tags)
            let optimizedDelay = delay.flatMap(changed)
            let optimizedName = name.flatMap(changed)
            guard value != nil || optimizedTags != nil || optimizedDelay != nil || optimizedName != nil else { return nil }
            return .send(publish, value ?? message, optimizedTags ?? tags, optimizedDelay ?? delay, optimizedName ?? name, repeats)
        case .watch(var watch):
            let value = changed(watch.message)
            let optimizedTags = changedList(watch.tags)
            let optimizedName = watch.name.flatMap(changed)
            let optimizedWatched = changed(watch.watched)
            guard value != nil || optimizedTags != nil || optimizedName != nil || optimizedWatched != nil else { return nil }
            watch.message = value ?? watch.message
            watch.tags = optimizedTags ?? watch.tags
            watch.name = optimizedName ?? watch.name
            watch.watched = optimizedWatched ?? watch.watched
            return .watch(watch)
        case .cancel(let mode, let name): return name.flatMap(changed).map { .cancel(mode, $0) }
        case .subscribe(let unsubscribe, let target): return changed(target).map { .subscribe(unsubscribe, $0) }
        case .fail(let tag, let details):
            let a = changed(tag)
            let b = details.flatMap(changed)
            return a == nil && b == nil ? nil : .fail(a ?? tag, b ?? details)
        case .range(let from, let to, let step):
            let a = changed(from)
            let b = changed(to)
            let c = step.flatMap(changed)
            guard a != nil || b != nil || c != nil else { return nil }
            return .range(a ?? from, b ?? to, c ?? step)
        case .choice(let branches, let otherwise):
            let optimized = Self.changedMap(branches) { branch -> (GesExpression, GesExpression)? in
                let condition = changed(branch.0)
                let value = changed(branch.1)
                guard condition != nil || value != nil else { return nil }
                return (condition ?? branch.0, value ?? branch.1)
            }
            let fallback = changed(otherwise)
            guard optimized != nil || fallback != nil else { return nil }
            return .choice(optimized ?? branches, fallback ?? otherwise)
        case .generated(let a, let b, let source, let flag, let predicate, let projection):
            let optimizedSource = changed(source)
            let optimizedPredicate = predicate.flatMap(changed)
            let optimizedProjection = changed(projection)
            guard optimizedSource != nil || optimizedPredicate != nil || optimizedProjection != nil else { return nil }
            return .generated(a, b, optimizedSource ?? source, flag, optimizedPredicate ?? predicate, optimizedProjection ?? projection)
        default: preconditionFailure()
        }
    }

    @inline(never) func optimizedSelector(_ kind: GesExpression.Kind) -> GesExpression.Kind? {
        guard case .selector(let target, let selector) = kind else { preconditionFailure() }
        let expressions =
            selector.operation == "objectMatch"
            ? Self.changedMap(selector.expressions) { child in
                let value = pattern(child)
                return value === child ? nil : value
            } : changedList(selector.expressions)
        let optimizedTarget = changed(target)
        let keys = selector.keys.flatMap(changed)
        guard expressions != nil || optimizedTarget != nil || keys != nil else { return nil }
        var optimized = selector
        if let expressions { optimized.expressions = expressions }
        if let keys { optimized.keys = keys }
        return .selector(optimizedTarget ?? target, optimized)
    }

    // An object pattern is not a map literal: as in C#, only its entry values are optimized and nested patterns recurse.
    func pattern(_ e: GesExpression) -> GesExpression {
        guard case .map(let entries) = e.kind else { return expression(e) }
        guard
            let optimized = Self.changedMap(
                entries,
                { entry -> (String, GesExpression)? in
                    let value = pattern(entry.1)
                    return value === entry.1 ? nil : (entry.0, value)
                }
            )
        else { return e }
        let result = GesExpression(.map(optimized), e.location)
        result.decimalLiteral = e.decimalLiteral
        return result
    }

    // Literals keep their source spelling metadata, such as the decimal form that selects continuous random bounds.
    // Never inlined, like the child groups: optimized builds would otherwise merge the folding rules into the
    // recursive frames (nested pipelines at the nesting limit: 176 instead of 144 KB of stack, arm64).
    @inline(never) func fold(_ e: GesExpression) -> GesExpression {
        if case .literal = e.kind { return e }
        guard let value = GesConstantFolding.evaluate(e), let literal = Self.literal(value, e.location) else { return e }
        // A negated decimal literal such as `-10.0` keeps its decimal spelling (specs/Language.md#randomness-dice-and-series).
        if case .unary(.negate, let operand) = e.kind { literal.decimalLiteral = operand.decimalLiteral }
        return literal
    }

    // The literal form of a folded value; nil keeps the original expression. Nested nodes have no source range, so their instructions carry
    // no source mapping.
    static func literal(_ value: GesConstant, _ location: GesSourceLocation) -> GesExpression? {
        switch value.kind {
        case .nothing, .boolean, .integer, .percentage, .text, .tag: return .init(.literal(value), location)
        case .float: return value.number.isFinite ? .init(.literal(value), location) : nil
        case .list:
            var items: [GesExpression] = []
            for item in value.items! {
                guard let literal = literal(item, location.withoutRange) else { return nil }
                items.append(literal)
            }
            return .init(.list(items), location)
        case .map:
            var entries: [(String, GesExpression)] = []
            for entry in value.entries! {
                guard let literal = literal(entry.value, location.withoutRange) else { return nil }
                entries.append((entry.key, literal))
            }
            return .init(.map(entries), location)
        default: return nil
        }
    }
}
