// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

extension GesAstValidator {
    // The type of a value that depends on something that does not exist or does not parse. It counts as any value, because the
    // error that is reported there explains everything else.
    static let openType = "?"

    // The result types of callables inferred during one top-level inference, as CallableResults of the C# validator.
    // A chain of calls is inferred with an explicit stack instead of native recursion: while a callable body is
    // inferred, a call of a callable without a result records it as missing, and the body is inferred again once the
    // missing callable has its result. A call of a callable still on the stack is a cycle, which is reported, and stays open.
    final class CallableResults {
        var results: [String: String] = [:]
        var pending: [String] = []
        var pendingKeys: Set<String> = []
        var missing: String?
        // Whether a call met a callable still on the stack, whose unknown result depends on where the chain started.
        var cyclic = false
    }

    func infer(_ expression: GesExpression, _ types: [String: String], _ callables: CallableResults = .init()) -> String {
        func child(_ e: GesExpression) -> String { infer(e, types, callables) }

        func predicate(_ type: String) -> Bool { type == "boolean" || type == "nothing" || type == Self.openType }

        switch expression.kind {
        case .assembly(let block): return block.predicate ? "boolean" : "other"
        case .literal(let value):
            // Every inferred quantity is named by its canonical symbol, such as `quantity:s`, whatever spelling produced it.
            if value.hasUnit { return "quantity:" + value.unit.suffix }
            return String(describing: value.valueKind)
        case .name(let name): return unboundName(expression).isUnbound ? Self.openType : types[name] ?? "unknown"
        case .constant(let name): return constants[name].map(child) ?? Self.openType
        case .constructor("number", let args) where args.count == 2: return numberWithUnit(args)
        // A failure is nothing with a reason, and `fail` gives no value at all.
        case .constructor("failure", _), .fail: return "nothing"
        case .cast(_, let type): return isUnknownHandleType(type) || Self.isUnknownUnit(type) ? Self.openType : type
        case .constructor(let type, _): return type == "__split" || type == "__splitWhitespace" ? type : declaredType(type)
        case .check, .signatureCheck, .predicate, .between: return "boolean"
        case .typeValue: return "type"
        case .member(let value, let name):
            let target = child(value)
            // `h.@root` of attached or keyed types with one root type is a handle of that root type.
            if name == "@root" && GesHandleTypeNames.isHandleType(target) { return GesHandleTypeNames.commonRoot(target, handleTypes).map { "@" + $0.name } ?? "unknown" }
            if target == Self.openType { return target }
            if let record = records[target] { return record.fields.first { $0.name == name }.map { declaredType($0.type) } ?? "unknown" }
            return (schemaTypes[target] ?? externalTypes[target]?.record)?.fields.first { $0.name == name }?.type ?? "unknown"
        case .selector(let source, let selection):
            if ["any", "all", "contains"].contains(selection.operation) { return "boolean" }
            return child(source) == Self.openType ? Self.openType : "unknown"
        case .call(let name, let args):
            let key = callableSignature(name, args.map(\.label))
            // A name that is a binding calls the handler it holds.
            guard let d = definitions[key] else { return names.has(name) || unboundName(expression).isUnbound ? Self.openType : "unknown" }
            if d.kind == "predicate" { return "boolean" }
            return callResult(key, callables)
        case .send, .watch, .cancel, .subscribe: return "boolean"
        // `@X(key)` of an internal type constructs a handle of that type.
        case .store(let typeName, let root, let part):
            if root != nil, let type = handleTypes[String(typeName.dropFirst())], type.isInternal, (type.part == nil) == (part == nil) { return typeName }
            return isUnknownHandleType(typeName) ? Self.openType : "other"
        case .unary(let op, let value):
            if [.predicate, .empty, .hasValue, .chance, .isFailure].contains(op) { return "boolean" }
            if op == .parse || op == .parseStrict || op == .typeOf || op == .failureOf || op == .failureDetailsOf { return "unknown" }
            if op == .negate { return child(value) }
            // abs and rounding keep a scalar Quantity's unit, so a statically unknown operand leaves the result unknown too.
            // Only abs accepts a vector, whose magnitude keeps a unit the nominal type does not expose; rounding a vector
            // is nothing, so it infers as a unitless number.
            if [.abs, .floor, .ceil, .truncate, .roundHalfEven, .roundHalfUp, .roundHalfDown].contains(op) {
                let input = child(value)
                if input.hasPrefix("quantity:") || input == Self.openType { return input }
                return input == "unknown" || input == "other" || op == .abs && input == "vector" ? "other" : "number"
            }
            if op == .not { return predicate(child(value)) ? "boolean" : "unknown" }
            return "number"
        case .binary(let op, let a, let b):
            if [.equal, .notEqual, .less, .greater, .lessOrEqual, .greaterOrEqual, .contains, .containsValue, .startsWith, .endsWith].contains(op) { return "boolean" }
            if [.and, .or, .xor, .implies, .default].contains(op) {
                let left = child(a)
                let right = child(b)
                if !predicate(left) || !predicate(right) { return "unknown" }
                if op != .default { return "boolean" }
                return left == Self.openType || right == Self.openType ? Self.openType : left == "nothing" && right == "nothing" ? "nothing" : "boolean"
            }
            return "other"
        case .choice(let branches, let fallback):
            let results = branches.map { child($0.0) } + [child(fallback)]
            if !results.allSatisfy(predicate) { return "unknown" }
            return results.contains(Self.openType) ? Self.openType : results.contains("boolean") ? "boolean" : "nothing"
        case .seeded(_, let value): return child(value)
        case .intrinsic(let name, let args):
            if ["hypot", "distance", "clamp", "min", "max"].contains(name) { return "other" }
            return name == "normalize" || name == "cross" && [2, 6].contains(args.count) ? "vector" : "number"
        default: return "other"
        }
    }

    // The inferred result type of a function; see CallableResults.
    private func callResult(_ key: String, _ callables: CallableResults) -> String {
        if let known = callables.results[key] ?? callResults[key] { return known }
        if definitions[key] == nil { return "unknown" }
        if callables.pendingKeys.contains(key) {
            callables.cyclic = true
            return Self.openType
        }
        if !callables.pending.isEmpty {
            if callables.missing == nil { callables.missing = key }
            return "unknown"
        }
        callables.pending.append(key)
        callables.pendingKeys.insert(key)
        while let current = callables.pending.last {
            let d = definitions[current]!
            callables.missing = nil
            let result = bodyResult(d, callables)
            if let missing = callables.missing {
                callables.missing = nil
                callables.pending.append(missing)
                callables.pendingKeys.insert(missing)
                continue
            }
            callables.results[current] = result
            callables.pending.removeLast()
            callables.pendingKeys.remove(current)
        }
        if !callables.cyclic { callResults.merge(callables.results) { _, new in new } }
        return callables.results[key] ?? "unknown"
    }

    // The result type of a function: that of its one returned value, or what all of its returned values agree on, with nothing
    // for a `return` without a value and for a body whose end is reached (specs/Language.md#return).
    private func bodyResult(_ d: GesDefinition, _ callables: CallableResults) -> String {
        if d.statements.count == 1, case .result(let value?) = d.statements[0].kind { return infer(value, parameterScope(d).types, callables) }
        var result = Self.reachesEnd(d.statements) ? "nothing" : nil
        returnedTypes(d.statements, parameterScope(d), callables, &result)
        return result ?? "nothing"
    }

    private func returnedTypes(_ list: [GesStatement], _ scope: Scope, _ callables: CallableResults, _ result: inout String?) {
        var scope = scope

        func bind(_ name: String, _ value: GesExpression, _ scope: inout Scope) {
            if scope.names.insert(name).inserted { scope.types[name] = infer(value, scope.types, callables) }
        }

        for statement in list {
            switch statement.kind {
            case .result(let value):
                let type = value.map { infer($0, scope.types, callables) } ?? "nothing"
                result = result.map { Self.merged($0, type) } ?? type
            // What does not parse may return anything.
            case .error: result = Self.openType
            case .letBinding(let name, let value): bind(name, value, &scope)
            case .condition(let conditions, let then, let otherwise):
                var conditionScope = scope.child()
                for (binding, value, _) in conditions { if let binding { bind(binding, value, &conditionScope) } }
                returnedTypes(then, conditionScope, callables, &result)
                returnedTypes(otherwise, scope.child(), callables, &result)
            case .loop(_, _, _, let body), .seeded(_, let body): returnedTypes(body, scope.child(), callables, &result)
            default: break
            }
        }
    }

    // Whether control may reach the end of the statements: not behind a `return` or a `fail`, nor behind an `if` whose branches all return.
    private static func reachesEnd(_ list: [GesStatement]) -> Bool {
        switch list.last?.kind {
        case .result: return false
        case .expression(let value):
            if case .fail = value.kind { return false }
            return true
        case .condition(_, let then, let otherwise): return reachesEnd(then) || reachesEnd(otherwise)
        case .seeded(_, let body): return reachesEnd(body)
        default: return true
        }
    }

    private static func merged(_ left: String, _ right: String) -> String {
        if left == openType || right == openType { return openType }
        let predicate = ["boolean", "nothing"]
        if predicate.contains(left) && predicate.contains(right) { return left == "boolean" ? left : right }
        return left == right && left != "other" ? left : "unknown"
    }

    // `:Number(value, unit)` has the quantity type of a literal unit text; an unknown unit name or a literal value with
    // a conflicting unit yields nothing, and a computed unit leaves the type unknown, as in C#.
    private func numberWithUnit(_ args: [GesArgument]) -> String {
        guard let positions = GesLiteralForms.positions("number", args.map(\.label)) else { return "unknown" }
        let valueIndex = positions[0] == 0 ? 0 : 1
        guard case .literal(let text) = args[1 - valueIndex].value.kind, text.valueKind == .text, let name = text.textValue else { return "unknown" }
        guard let unit = name.isEmpty ? GesQuantityUnit.none : GesQuantityUnit(quantityName: name) else { return "nothing" }
        if case .literal(let value) = args[valueIndex].value.kind, value.hasUnit, value.unit != unit { return "nothing" }
        return unit == .none ? "number" : "quantity:" + unit.suffix
    }

    // A key is a Text or an integral unitless Number; another statically known type can never be one
    // (specs/Language.md#transaction-keys). The length and integrality of a computed value are checked at run time.
    func validateTransactionKey(_ key: GesExpression, _ types: [String: String]) {
        let valid: Bool
        if case .literal(let value) = key.kind, !value.hasUnit, value.valueKind == .text {
            valid = (1...128).contains(value.textValue!.utf8.count)
        } else if case .literal(let value) = key.kind, !value.hasUnit, value.valueKind == .float {
            let number = value.asNumber
            valid = number.isFinite && number.rounded(.towardZero) == number && number >= -9_223_372_036_854_775_808 && number < 9_223_372_036_854_775_808
        } else {
            valid = ["unknown", "other", "text", "integer", "number", "float", Self.openType].contains(infer(key, types))
        }
        if !valid {
            report("validate.invalidTransactionKey", key.location, symbol: "Text", kind: .type, message: "A transaction key must be a Text of 1 to 128 UTF-8 bytes or an integral unitless Number.")
        }
    }

    func validateSeed(_ expression: GesExpression, _ types: [String: String]) {
        if ["integer", Self.openType].contains(infer(expression, types)) { return }

        func explicit(_ e: GesExpression) -> Bool {
            switch e.kind {
            case .cast(_, "number"), .constructor("number", _): return true
            case .name(let name): return types[name] == "number"
            case .unary(.negate, let value): return explicit(value)
            case .literal(let value):
                return !value.hasUnit && value.valueKind == .float && value.asNumber.isFinite && value.asNumber.rounded(.towardZero) == value.asNumber && value.asNumber >= -9_223_372_036_854_775_808 && value.asNumber < 9_223_372_036_854_775_808
            default: return false
            }
        }

        if !explicit(expression) { report("validate.invalidTypeConstructor", expression.location, symbol: "Number", kind: .type, message: "A dynamically typed random seed requires an explicit as :Number conversion.") }
    }
}
