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

    func statement(_ s: GesStatement) -> GesStatement? {
        let kind: GesStatement.Kind
        switch s.kind {
        case .assembly: return nil
        case .expression(let e):
            guard let value = changed(e) else { return nil }
            kind = .expression(value)
        case .letBinding(let name, let e):
            guard let value = changed(e) else { return nil }
            kind = .letBinding(name, value)
        case .publish(let publish, let message, let tags):
            let value = changed(message)
            let optimizedTags = Self.changedMap(tags, changed)
            guard value != nil || optimizedTags != nil else { return nil }
            kind = .publish(publish, value ?? message, optimizedTags ?? tags)
        case .condition(let conditions, let then, let otherwise):
            let optimizedConditions = Self.changedMap(conditions) { condition in changed(condition.value).map { (condition.binding, $0, condition.location) } }
            let optimizedThen = statements(then)
            let optimizedOtherwise = statements(otherwise)
            guard optimizedConditions != nil || optimizedThen != nil || optimizedOtherwise != nil else { return nil }
            kind = .condition(optimizedConditions ?? conditions, optimizedThen ?? then, optimizedOtherwise ?? otherwise)
        case .loop(let names, let source, let flag, let body):
            let value = changed(source)
            let optimizedBody = statements(body)
            guard value != nil || optimizedBody != nil else { return nil }
            kind = .loop(names, value ?? source, flag, optimizedBody ?? body)
        case .seeded(let seed, let body):
            let value = changed(seed)
            let optimizedBody = statements(body)
            guard value != nil || optimizedBody != nil else { return nil }
            kind = .seeded(value ?? seed, optimizedBody ?? body)
        case .transaction(let overwrite, let key, let body, let binding):
            let optimizedKey = key.flatMap(changed)
            let optimizedBody = statements(body)
            guard optimizedKey != nil || optimizedBody != nil else { return nil }
            kind = .transaction(overwrite, optimizedKey ?? key, optimizedBody ?? body, binding)
        case .verb(let verb, let path, let value):
            let optimizedPath = changed(path)
            let optimizedValue = value.flatMap(changed)
            guard optimizedPath != nil || optimizedValue != nil else { return nil }
            kind = .verb(verb, optimizedPath ?? path, optimizedValue ?? value)
        case .decision, .error: return nil
        case .result(let e):
            guard let value = e.flatMap(changed) else { return nil }
            kind = .result(value)
        case .refusal(let entry, let place, let detail):
            let optimizedEntry = changed(entry)
            let optimizedPlace = place.flatMap { steps in Self.changedMap(steps) { step in step.index.flatMap(changed).map { GesRefusalStep(name: step.name, index: $0) } } }
            guard optimizedEntry != nil || optimizedPlace != nil else { return nil }
            kind = .refusal(optimizedEntry ?? entry, optimizedPlace ?? place, detail)
        }
        return .init(kind: kind, location: s.location)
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
        guard let value = Self.evaluate(e), let literal = Self.literal(value, e.location) else { return e }
        // A negated decimal literal such as `-10.0` keeps its decimal spelling (specs/Language.md#randomness-dice-and-series).
        if case .unary(.negate, let operand) = e.kind { literal.decimalLiteral = operand.decimalLiteral }
        return literal
    }

    static func evaluate(_ e: GesExpression) -> GesValue? {
        switch e.kind {
        case .literal(let value): return value
        case .list(let items):
            var values: [GesValue] = []
            for item in items {
                guard let value = evaluate(item) else { return nil }
                values.append(value)
            }
            return .list(values)
        case .map(let entries):
            var values: [GesValue] = []
            for entry in entries {
                guard let value = evaluate(entry.1) else { return nil }
                values.append(value)
            }
            return .map(keys: entries.map(\.0), values: values)
        case .cast(let source, let type):
            guard type == "number" || type == "numeric", let value = evaluate(source) else { return nil }
            return withResult(GesCompilerSupport.castNumber(value), value.isNothing)
        case .unary(let op, let operand):
            guard let value = evaluate(operand) else { return nil }
            return op == .not ? unary(op, value) : withResult(unary(op, value), value.isNothing)
        case .binary(let op, let left, let right):
            guard let a = evaluate(left), let b = evaluate(right) else { return nil }
            switch op {
            case .default, .or, .and, .xor, .implies: return binary(op, a, b)
            default: return withResult(binary(op, a, b), a.isNothing || b.isNothing)
            }
        default: return nil
        }
    }

    // An operation without a result although its operands are present has a reason the runtime gives, so it never folds to
    // `nothing` (specs/Language.md#reasons-of-ges). Logic over values without a truth and `default` give no reason.
    static func withResult(_ value: GesValue?, _ isOperandNothing: Bool) -> GesValue? { value?.isNothing == true && !isOperandNothing ? nil : value }

    static func indeterminate(_ value: GesValue) -> Bool { [.nothing, .list, .map, .dice, .bytes].contains(value.valueKind) }

    // Only a power of integers with an exactly representable result folds: the platform math library returns exactly
    // that value, so folding cannot differ from run-time evaluation. Every other power is an approximation.
    static func exactIntegerPower(_ value: GesValue, _ exponent: GesValue) -> Bool {
        guard value.valueKind == .integer, exponent.valueKind == .integer, let base = value.integerValue, let count = exponent.integerValue, count >= 0 else { return false }
        if base == 0 || base == 1 || base == -1 { return true }
        var result: Int64 = 1
        for _ in 0..<count {
            let (product, overflow) = result.multipliedReportingOverflow(by: base)
            if overflow || product.magnitude > 1 << 53 { return false }
            result = product
        }
        return true
    }

    static func roundable(_ value: GesValue) -> Bool { [.integer, .float, .percentage, .boolean].contains(value.valueKind) }

    static func unary(_ op: GesUnaryOperator, _ operand: GesValue) -> GesValue? {
        let kind = operand.valueKind
        switch op {
        case .not: return indeterminate(operand) ? .nothing : .boolean(!operand.asBoolean)
        case .hasValue: return .boolean(operand.hasValue)
        case .empty: return .boolean(!operand.hasValue)
        case .negate:
            guard kind == .integer, let integer = operand.integerValue, integer != .min else { return nil }
            return .integer(-integer, unit: operand.unit)
        case .abs:
            if kind == .integer, let integer = operand.integerValue {
                return integer == .min ? .float(-Double(integer), unit: operand.unit) : .integer(Swift.abs(integer), unit: operand.unit)
            }
            if kind == .percentage { return .percentage(Swift.abs(operand.asNumber)) }
            if kind == .float { return .float(Swift.abs(operand.asNumber), unit: operand.unit) }
            return nil
        // Approximation functions run on the target platform's math library, never at compile time, so a folded value
        // can never differ from the same computation at run time (specs/Semantics/Numbers.md).
        case .naturalLog, .exp: return nil
        case .floor, .ceil, .truncate, .roundHalfEven, .roundHalfUp, .roundHalfDown:
            guard roundable(operand) else { return .nothing }
            let number = operand.asNumber
            let rounded: Double
            switch op {
            case .floor: rounded = number.rounded(.down)
            case .ceil: rounded = number.rounded(.up)
            case .truncate: rounded = number.rounded(.towardZero)
            case .roundHalfEven: rounded = number.rounded(.toNearestOrEven)
            case .roundHalfUp: rounded = number.rounded(.toNearestOrAwayFromZero)
            default: rounded = roundHalfTowardZero(number)
            }
            // Rounding keeps the quantity unit, as in the VM.
            return .integer(saturated(rounded), unit: operand.unit)
        case .degreeToRadians:
            guard !(operand.hasUnit && operand.unit != .degree), roundable(operand), operand.asNumber.isFinite else { return .nothing }
            return .float(operand.asNumber / 180 * Double.pi)
        case .degreeFromRadians:
            guard !operand.hasUnit, roundable(operand), operand.asNumber.isFinite else { return .nothing }
            return .float(operand.asNumber / Double.pi * 180, unit: .degree)
        case .wrapDegree:
            guard !(operand.hasUnit && operand.unit != .degree), roundable(operand), operand.asNumber.isFinite else { return .nothing }
            var wrapped = operand.asNumber.truncatingRemainder(dividingBy: 360)
            if wrapped < 0 { wrapped += 360 }
            return .float(wrapped == 360 ? 0 : wrapped, unit: .degree)
        default: return nil
        }
    }

    static func binary(_ op: GesBinaryOperator, _ left: GesValue, _ right: GesValue) -> GesValue? {
        switch op {
        case .default: return left.hasValue ? left : right
        case .or:
            if !indeterminate(left) && left.asBoolean || !indeterminate(right) && right.asBoolean { return .boolean(true) }
            return indeterminate(left) || indeterminate(right) ? .nothing : .boolean(false)
        case .and:
            if !indeterminate(left) && !left.asBoolean || !indeterminate(right) && !right.asBoolean { return .boolean(false) }
            return indeterminate(left) || indeterminate(right) ? .nothing : .boolean(true)
        case .xor:
            if indeterminate(left) || indeterminate(right) { return .nothing }
            return .boolean(left.asBoolean != right.asBoolean)
        case .implies:
            if !indeterminate(left) && !left.asBoolean || !indeterminate(right) && right.asBoolean { return .boolean(true) }
            return indeterminate(left) || indeterminate(right) ? .nothing : .boolean(false)
        // Membership and text boundaries compare a `nothing` like any other value (specs/Language.md#lookup-and-membership).
        case .contains, .containsValue, .startsWith, .endsWith: return nil
        case .power: return exactIntegerPower(left, right) ? GesCompilerSupport.arithmetic(.power, left, right) : nil
        default: break
        }
        if left.isNothing || right.isNothing {
            // List subtraction treats Nothing as an element to remove, not scalar propagation.
            if op == .subtract && left.valueKind == .list { return nil }
            return .nothing
        }
        let sameUnit = left.unit == right.unit
        let bothIntegers = left.valueKind == .integer && right.valueKind == .integer
        if bothIntegers && sameUnit, let a = left.integerValue, let b = right.integerValue {
            switch op {
            case .integerDivide:
                if let quotient = floorDivideExact(a, b) { return .integer(quotient, unit: divideUnit(left.unit)) }
                return .float((Double(a) / Double(b)).rounded(.down), unit: divideUnit(left.unit))
            case .modulo: return b == 0 ? .nothing : .integer(modulo(a, b), unit: left.unit)
            case .remainder: return b == 0 ? .nothing : .integer(remainder(a, b), unit: left.unit)
            default: break
            }
        }
        guard let l = finite(left), let r = finite(right) else { return nil }
        switch op {
        case .equal, .notEqual, .less, .greater, .lessOrEqual, .greaterOrEqual:
            guard bothIntegers && sameUnit, let a = left.integerValue, let b = right.integerValue else { return nil }
            switch op {
            case .equal: return .boolean(a == b)
            case .notEqual: return .boolean(a != b)
            case .less: return .boolean(a < b)
            case .greater: return .boolean(a > b)
            case .lessOrEqual: return .boolean(a <= b)
            default: return .boolean(a >= b)
            }
        case .add: return add(left, right, l, r, subtract: false)
        case .subtract: return add(left, right, l, r, subtract: true)
        case .multiply: return multiply(left, right, l, r)
        // Quotients of differing units follow the derivation table, as in the VM; percentages keep their own rules.
        case .divide where r != 0 && (sameUnit || left.valueKind != .percentage && right.valueKind != .percentage):
            guard let quotientUnit = GesCompilerSupport.quotientUnit(left.unit, right.unit) else { return nil }
            // As the VM, a percentage divided by a number or a Boolean stays a percentage.
            if left.valueKind == .percentage && [.integer, .float, .boolean].contains(right.valueKind) { return .percentage(l / r) }
            return number(l / r, quotientUnit, preferInteger: false)
        case .integerDivide where r != 0 && sameUnit:
            return number((l / r).rounded(.down), divideUnit(left.unit), preferInteger: true)
        case .modulo where r != 0 && sameUnit:
            var rest = l.truncatingRemainder(dividingBy: r)
            if rest != 0 && (rest < 0 && r > 0 || rest > 0 && r < 0) { rest += r }
            return number(rest, left.unit, preferInteger: bothIntegers)
        case .remainder where r != 0 && sameUnit:
            return number(l.truncatingRemainder(dividingBy: r), left.unit, preferInteger: bothIntegers)
        default: return nil
        }
    }

    static func add(_ left: GesValue, _ right: GesValue, _ l: Double, _ r: Double, subtract: Bool) -> GesValue? {
        if left.valueKind == .integer && right.valueKind == .integer && left.unit == right.unit, let a = left.integerValue, let b = right.integerValue {
            let (result, overflow) = subtract ? a.subtractingReportingOverflow(b) : a.addingReportingOverflow(b)
            return overflow ? .float(subtract ? Double(a) - Double(b) : Double(a) + Double(b), unit: left.unit) : .integer(result, unit: left.unit)
        }
        if left.unit == right.unit && left.valueKind != .percentage && right.valueKind != .percentage {
            return number(subtract ? l - r : l + r, left.unit, preferInteger: false)
        }
        if left.valueKind == .percentage && right.valueKind == .percentage { return .percentage(subtract ? l - r : l + r) }
        // A decibel level takes no percentage; the VM produces the invalid result.
        if right.valueKind == .percentage && left.hasUnit && left.unit.acceptsPercentage { return number(subtract ? l - l * r : l + l * r, left.unit, preferInteger: false) }
        return nil
    }

    static func multiply(_ left: GesValue, _ right: GesValue, _ l: Double, _ r: Double) -> GesValue? {
        if left.valueKind == .integer && right.valueKind == .integer, let a = left.integerValue, let b = right.integerValue {
            // As the VM computes it: an exact product stays int64 with the product unit; only an overflow becomes binary64.
            guard let unit = productUnit(left.unit, right.unit) else { return nil }
            let (result, overflow) = a.multipliedReportingOverflow(by: b)
            return overflow ? .float(Double(a) * Double(b), unit: unit) : .integer(result, unit: unit)
        }
        if left.valueKind == .percentage && right.valueKind == .percentage { return .percentage(l * r) }
        if left.valueKind == .percentage { return right.unit.acceptsPercentage ? number(l * r, right.unit, preferInteger: false) : nil }
        if right.valueKind == .percentage { return left.unit.acceptsPercentage ? number(l * r, left.unit, preferInteger: false) : nil }
        guard let unit = productUnit(left.unit, right.unit) else { return nil }
        return number(l * r, unit, preferInteger: false)
    }

    static func finite(_ value: GesValue) -> Double? {
        switch value.valueKind {
        case .integer, .float, .percentage: return value.asNumber.isFinite ? value.asNumber : nil
        case .boolean: return value.asBoolean ? 1 : 0
        default: return nil
        }
    }

    static func number(_ value: Double, _ unit: GesQuantityUnit, preferInteger: Bool) -> GesValue {
        guard value.isFinite else { return .nothing }
        if preferInteger, value >= -9_223_372_036_854_775_808.0, value < 9_223_372_036_854_775_808.0, value == value.rounded(.towardZero) {
            return .integer(Int64(value), unit: unit)
        }
        return .float(value, unit: unit)
    }

    static func productUnit(_ left: GesQuantityUnit, _ right: GesQuantityUnit) -> GesQuantityUnit? { GesCompilerSupport.productUnit(left, right) }

    static func divideUnit(_ unit: GesQuantityUnit) -> GesQuantityUnit { unit != .none ? .none : unit }

    static func floorDivideExact(_ a: Int64, _ b: Int64) -> Int64? {
        if b == 0 || a == .min && b == -1 { return nil }
        let quotient = a / b
        return a % b != 0 && (a < 0) != (b < 0) ? quotient - 1 : quotient
    }

    static func remainder(_ a: Int64, _ b: Int64) -> Int64 { a == .min && b == -1 ? 0 : a % b }

    static func modulo(_ a: Int64, _ b: Int64) -> Int64 {
        let rest = remainder(a, b)
        return rest != 0 && (rest < 0) != (b < 0) ? rest + b : rest
    }

    static func roundHalfTowardZero(_ value: Double) -> Double {
        let absolute = Swift.abs(value)
        let floor = absolute.rounded(.down)
        let rounded = absolute - floor > 0.5 ? floor + 1 : floor
        return value < 0 ? -rounded : rounded
    }

    static func saturated(_ value: Double) -> Int64 {
        if value.isNaN { return 0 }
        if value >= 9_223_372_036_854_775_808.0 { return .max }
        if value < -9_223_372_036_854_775_808.0 { return .min }
        return Int64(value.rounded(.towardZero))
    }

    // Nested nodes of a folded literal have no source range in C#, so their instructions carry no source mapping.
    static func noRange(_ location: GesSourceLocation) -> GesSourceLocation { .init(sourceName: location.sourceName, moduleName: location.moduleName) }

    // The literal form of a folded value; nil keeps the original expression.
    static func literal(_ value: GesValue, _ location: GesSourceLocation) -> GesExpression? {
        switch value.valueKind {
        case .nothing, .boolean, .integer, .percentage, .text, .tag: return .init(.literal(value), location)
        case .float:
            guard value.asNumber.isFinite else { return nil }
            return .init(.literal(value), location)
        case .vector, .point:
            let components = [value.x, value.y, value.z].map { GesArgument(label: "_", value: .init(.literal(.float($0, unit: value.unit)), Self.noRange(location))) }
            return .init(.constructor(value.valueKind == .vector ? "vector" : "point", components), location)
        case .list:
            var items: [GesExpression] = []
            for item in value.asList {
                guard let literal = literal(item, Self.noRange(location)) else { return nil }
                items.append(literal)
            }
            return .init(.list(items), location)
        case .map:
            guard let map = value.asMap else { return nil }
            var entries: [(String, GesExpression)] = []
            for index in 0..<map.length {
                guard let literal = literal(map.value(at: index), Self.noRange(location)) else { return nil }
                entries.append((map.key(at: index), literal))
            }
            return .init(.map(entries), location)
        default: return nil
        }
    }
}
