// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

/// The dynamic form of a computed field: the exact GES value through the helpers that repeat the virtual machine, for the
/// few fields whose operands binding cannot prove to give the same bits in plain binary64, such as a chain of whole numbers
/// beyond 2^53, which the virtual machine adds as exact Int64 values.
extension GesComputedEmitter {
    func dynamicMembers(_ code: inout Code, _ owner: String, _ field: GesSchemaComputedFieldInfo, _ access: String) {
        value = true
        defer { value = false }
        if field.isSpatial {
            spatialField(&code, owner, field, access)
        } else {
            numberField(&code, owner, field, access)
        }
    }

    private func numberField(_ code: inout Code, _ owner: String, _ field: GesSchemaComputedFieldInfo, _ access: String) {
        let root = swift ? "self" : "this"
        let expression = cast(self.expression(field.tree, root), field)
        let property = Self.property(field.name, owner, swift: camelCase)
        let method = Self.method(field.name, owner, swift: camelCase)
        let exact = (ts ? "this." : "") + method + "()"
        let result =
            field.isInteger && (!ts || big(field))
            ? wholeNumber(field, exact)
            : call(field.kind == .boolean ? "IsTrue" : field.isOptional ? "OptionalNumber" : "Number", exact)
        summary(&code, field)
        if ts {
            code.line("get \(property)(): \(propertyType(field)) { return \(result); }")
            code.blank()
            code.line("/** The exact GES value of `\(field.name)`, which other computed fields read. */")
            code.line("\(method)(): \(valueType) { return \(expression); }")
        } else if swift {
            code.line("\(access.isEmpty ? "" : access + " ")var \(member(property)): \(propertyType(field)) { \(result) }")
            code.blank()
            code.line("/// The exact GES value of `\(field.name)`, which other computed fields read.")
            code.line("func \(method)() -> \(helper).Value { \(expression) }")
        } else {
            code.line("\(access) \(propertyType(field)) \(property) => \(result);")
            code.blank()
            code.line("/// <summary>The exact GES value of <c>\(Self.escape(field.name))</c>, which other computed fields read.</summary>")
            code.line("internal \(helper).Value \(method)() => \(expression);")
        }
    }

    /// A spatial field: a property of the runtime's type over a method that gives it, absent where the expression gives nothing.
    private func spatialField(_ code: inout Code, _ owner: String, _ field: GesSchemaComputedFieldInfo, _ access: String) {
        let expression = self.expression(field.tree, swift ? "self" : "this")
        let property = Self.property(field.name, owner, swift: camelCase)
        let method = Self.method(field.name, owner, swift: camelCase)
        let type = Self.spatialType(field.kind)!
        let this = ts ? "this." : ""
        let getter = field.isOptional ? "\(this)\(method)()" : call("Required" + field.kind.rawValue, "\(this)\(method)()")
        summary(&code, field)
        if ts {
            code.line("get \(property)(): \(propertyType(field)) { return \(getter); }")
            code.blank()
            code.line("/** The GES value of `\(field.name)`, which other computed fields read. */")
            code.line("\(method)(): \(type) | undefined { return \(expression); }")
        } else if swift {
            code.line("\(access.isEmpty ? "" : access + " ")var \(member(property)): \(propertyType(field)) { \(getter) }")
            code.blank()
            code.line("/// The GES value of `\(field.name)`, which other computed fields read.")
            code.line("func \(method)() -> \(type)? { \(expression) }")
        } else {
            code.line("\(access) \(propertyType(field)) \(property) => \(getter);")
            code.blank()
            code.line("/// <summary>The GES value of <c>\(Self.escape(field.name))</c>, which other computed fields read.</summary>")
            code.line("internal \(type)? \(method)() => \(expression);")
        }
    }

    private static func spatialTypeOf(_ type: GesComputedType) -> String { "Ges" + type.rawValue }

    func flag(_ value: Bool) -> String { value ? "true" : "false" }

    /// A script record converts the value to the field's type: a Percentage takes a finite number, a Boolean only true.
    func cast(_ expression: String, _ field: GesSchemaComputedFieldInfo) -> String {
        switch field.kind {
        case .percentage: call("CastPercentage", expression)
        case .boolean: call("CastBoolean", expression)
        default: expression
        }
    }

    /// The exact value at a path, nothing where an optional field on the way is absent.
    func read(_ root: String, _ owner: String, _ path: [String], percentage: Bool, spatial: GesComputedType? = nil) -> String {
        let reach = access.reach(root, owner, path)
        let read: String
        if !reach.computedName.isEmpty {
            let target = target(reach)
            read =
                analyze(reach.computedOwner, target) == nil
                ? Self.join(reach.text, Self.method(target.name, reach.computedOwner, swift: camelCase)) + "()"
                : call(target.kind == .percentage ? "ReadPercentage" : "Read", Self.join(reach.text, member(Self.property(target.name, reach.computedOwner, swift: camelCase))))
        } else if let spatial, spatial.isTemporal {
            read = reach.conditions.isEmpty ? temporalRead(reach.text, spatial, reach) : reach.text
        } else if spatial == .poly {
            read = call("ReadPoly", reach.text)
        } else if spatial != nil {
            read = reach.text
        } else {
            read = call(percentage ? "ReadPercentage" : "Read", reach.text)
        }
        if reach.conditions.isEmpty { return read }
        if let spatial {
            let optional = swift || ts ? read : "(\(Self.spatialTypeOf(spatial))?)\(read)"
            return "(\(reach.conditions.map(\.condition).joined(separator: " && ")) ? \(optional) : \(swift ? "nil" : ts ? "undefined" : "null"))"
        }
        return "(\(reach.conditions.map(\.condition).joined(separator: " && ")) ? \(read) : \(helper).\(camel("Nothing")))"
    }

    /// A read of a date and time value without conditions: the runtime's optional type, absent where a field on the way is.
    private func temporalRead(_ read: String, _ type: GesComputedType, _ reach: GesComputedReach) -> String {
        if reach.nullable || ts { return read }
        return swift ? "(\(read) as Ges\(type.rawValue)?)" : "(Ges\(type.rawValue)?)\(read)"
    }

    /// Whether the record at a path is present.
    func present(_ root: String, _ owner: String, _ path: [String]) -> String {
        let reach = access.reach(root, owner, path)
        if reach.nullable { return reach.text + notNull }
        if reach.conditions.isEmpty { return "true" }
        return reach.conditions.map(\.condition).joined(separator: " && ")
    }

    private static func opName(_ op: GesComputedOp) -> String { GesSchemaPlanner.pascal(op.name) }

    func expression(_ node: GesComputedNode, _ root: String) -> String {
        let children = node.children
        switch node.op {
        case .literal:
            switch node.literal.kind {
            case .true, .false: return call("Boolean", flag(node.literal.kind == .true))
            case .integer where ts: return call("Integer", String(node.literal.integer) + "n")
            case .integer: return call("Integer", node.literal.integer == Int64.min ? (swift ? "Int64.min" : "long.MinValue") : String(node.literal.integer))
            case .percentage: return call("Percentage", node.decimal.canonical)
            case .float where node.type == .percentage: return call("Percentage", node.decimal.canonical)
            default: return call("Float", node.decimal.canonical)
            }
        case .field, .item:
            return read(
                self.root(node, root),
                owner(node),
                node.path,
                percentage: node.type == .percentage,
                spatial: node.type.isSpatial || node.type.isTemporal ? node.type : nil
            )
        case .party:
            return call(node.type == .percentage ? "ReadPercentage" : "Read", reachOf(node, root).text)
        case .meta:
            let reach = metaReach(node, root)
            let read = call("Read", reach.text)
            if reach.conditions.isEmpty { return read }
            return "(\(reach.conditions.map(\.condition).joined(separator: " && ")) ? \(read) : \(helper).\(camel("Nothing")))"
        case .vector, .point:
            return call(Self.opName(node.op), expression(children[0], root), expression(children[1], root), expression(children[2], root))
        case .add where node.type.isSpatial, .subtract where node.type.isSpatial:
            let name: String
            switch (node.op, children[0].type, children[1].type) {
            case (.add, .vector, _): name = "AddVectors"
            case (.subtract, .vector, _): name = "SubtractVectors"
            case (.add, _, _): name = "MovePoint"
            case (_, _, .vector): name = "MovePointBack"
            default: name = "PointDifference"
            }
            return call(name, expression(children[0], root), expression(children[1], root))
        case .multiply where node.type == .vector:
            return children[0].type == .vector
                ? call("Scale", expression(children[0], root), expression(children[1], root))
                : call("Scale", expression(children[1], root), expression(children[0], root))
        case .divide where node.type == .vector:
            return call("ScaleDown", expression(children[0], root), expression(children[1], root))
        case .negate where node.type == .vector:
            return call("NegateVector", expression(children[0], root))
        case .abs where children[0].type == .vector:
            return call("Length", expression(children[0], root))
        case .box, .boxAround, .disc:
            return call(Self.opName(node.op), expression(children[0], root), expression(children[1], root))
        case .discAround:
            return call("DiscAround", expression(children[0], root))
        case .poly:
            return call("Poly", arguments: children.map { expression($0, root) })
        case .polyOf:
            return points(node, root)
        case .part where children[0].type.isTemporal:
            // A numeric part: an integer, nothing where the value is absent.
            let value = expression(children[0], root)
            let (text, function, operand) = temporalPart(children[0].type, node.path[0], "(" + value + ")", optional: true)
            return function != nil ? call("ReadPart", operand, function!) : call("Read", text)
        case .less where children[0].type.isTemporal, .lessOrEqual where children[0].type.isTemporal,
            .greater where children[0].type.isTemporal, .greaterOrEqual where children[0].type.isTemporal:
            let relation = node.op == .less ? 0 : node.op == .lessOrEqual ? 1 : node.op == .greater ? 2 : 3
            return call("CompareTemporal", expression(children[0], root), expression(children[1], root), String(relation))
        case .equal where children[0].type.isTemporal, .notEqual where children[0].type.isTemporal:
            return call("EqualTemporal", expression(children[0], root), expression(children[1], root), flag(node.op == .notEqual))
        case .part:
            let target = expression(children[0], root)
            switch (children[0].type, node.path[0]) {
            case (.vector, let axis), (.point, let axis): return call("Axis", target, axis == "x" ? "0" : axis == "y" ? "1" : "2")
            case (.box, "lower"): return call("BoxLower", target)
            case (.box, "upper"): return call("BoxUpper", target)
            case (.box, "center"): return call("BoxCenter", target)
            case (.box, _): return call("BoxSize", target)
            case (_, "center"): return call("DiscCenter", target)
            default: return call("Radius", target)
            }
        case .pointCount:
            return call("PointCount", expression(children[0], root))
        case .choice where node.type.isSpatial || node.type.isTemporal || !swift:
            var result = expression(children[children.count - 1], root)
            var index = children.count - 3
            while index >= 0 {
                result = "(\(call("IsTrue", expression(children[index + 1], root))) ? \(expression(children[index], root)) : \(result))"
                index -= 2
            }
            return result
        case .default where node.type.isSpatial || node.type.isTemporal:
            return "(\(expression(children[0], root)) ?? \(expression(children[1], root)))"
        case .hasValue where children[0].type.isSpatial || children[0].type.isTemporal:
            return call("Boolean", expression(children[0], root) + notNull)
        case .negate: return call("Negate", expression(children[0], root))
        case .not: return call("Not", expression(children[0], root))
        case .abs: return call("Abs", expression(children[0], root))
        case .add, .subtract:
            return call(Self.opName(node.op), expression(children[0], root), expression(children[1], root), flag(node.first), flag(node.second))
        case .multiply, .divide:
            return call(Self.opName(node.op), expression(children[0], root), expression(children[1], root), flag(node.first), flag(node.second), flag(node.third))
        case .less, .lessOrEqual, .greater, .greaterOrEqual:
            let relation = node.op == .less ? 0 : node.op == .lessOrEqual ? 1 : node.op == .greater ? 2 : 3
            return call("Compare", expression(children[0], root), expression(children[1], root), flag(node.first), String(relation))
        case .equal where Self.isIdentity(children[0].type), .notEqual where Self.isIdentity(children[0].type):
            let (present, compared, _) = identity(node, root, guarded: false)
            let value = call("Boolean", compared)
            return present.isEmpty ? value : "(\(present.joined(separator: " && ")) ? \(value) : \(helper).\(camel("Nothing")))"
        case .equal, .notEqual:
            return call("Equal", expression(children[0], root), expression(children[1], root), flag(node.first), flag(node.op == .notEqual))
        case .and, .or:
            let left = expression(children[0], root)
            if !held(children[1]) { return call(Self.opName(node.op), left, lazy(expression(children[1], root))) }
            let (name, operand) = hold { expression(children[1], root) }
            let decides = node.op == .and ? "4" : "5"
            return "(\(left) switch { { Kind: \(decides) } \(name) => \(name), var \(name) => \(call(Self.opName(node.op), name, operand)) })"
        case .choice:
            var result = expression(children[children.count - 1], root)
            var index = children.count - 3
            while index >= 0 {
                result = call("When", expression(children[index + 1], root), expression(children[index], root), result)
                index -= 2
            }
            return result
        case .min, .max:
            var result = expression(children[0], root)
            for child in children.dropFirst() { result = call("Extreme", result, expression(child, root), flag(node.first), flag(node.op == .max)) }
            return result
        case .clamp:
            return call("Clamp", expression(children[0], root), expression(children[1], root), expression(children[2], root), flag(node.first))
        case .default:
            let value = expression(children[0], root)
            if !held(children[1]) { return call("Fallback", value, lazy(expression(children[1], root))) }
            let (name, operand) = hold { expression(children[1], root) }
            return "(\(value) switch { { Kind: not 0 } \(name) => \(name), _ => \(operand) })"
        case .hasValue:
            let child = children[0].identified
            if Self.isIdentity(child.type) && (child.op == .literal || child.op == .`self`) { return call("Boolean", "true") }
            if child.op == .party { return call("Boolean", reachOf(child, root).text + notNull) }
            if child.type != .record && !Self.isIdentity(child.type) { return call("Has", expression(child, root)) }
            return call("Boolean", present(self.root(child, root), owner(child), child.path))
        case .count where children.count > 1:
            let count = selected(node, root)
            return call("Integer", swift ? "Int64(\(count))" : ts ? "BigInt(\(count))" : count)
        case .any, .all:
            return call("Boolean", selected(node, root))
        case .count:
            let list = source(children[0], root).reach.text
            return swift ? call("Integer", "Int64(\(list).count)") : ts ? call("Integer", "BigInt(\(list).length)") : call("Integer", "\(list).Count")
        case .sum:
            return sum(node, root)
        default:
            var arguments = children.map { expression($0, root) }
            if node.op == .sin || node.op == .cos || node.op == .tan { arguments.append(flag(node.first)) }
            return call(Self.functionHelper(node.op), arguments: arguments)
        }
    }

    /// The points of a polygon from a list field: its Points, or each element projected to a Point; nothing where one is.
    private func points(_ node: GesComputedNode, _ root: String) -> String {
        let local = node.children[0].op == .item
        let (reach, source) = source(node.children[0], root)
        let list = reach.text
        var item = local ? "part" : "item"
        let (value, locals) = node.children.count > 1 ? selector(source) { expression(node.children[1], root) } : (item, [])
        item = variable(item, value, locals)
        let (points, point) = local ? ("corners", "corner") : ("points", "point")
        var body: [String]
        if ts {
            body = ["const \(points): GesPoint[] = [];", "for (const \(item) of \(list)) {"]
            body += loop(locals, ["const \(point) = \(value);", "if (\(point) === undefined) return undefined;", "\(points).push(\(point));"])
            body += ["}", "return new GesPoly(\(points));"]
            return helper("Points", "GesPoly | undefined", local: local, body)
        }
        if swift {
            body = ["var \(points): [GesPoint] = []", "for \(item) in \(list) {"]
            body += loop(locals, ["guard let \(point) = \(value) as GesPoint? else { return nil }", "\(points).append(\(point))"])
            body += ["}", "return GesPoly(\(points))"]
        } else {
            body = ["var \(points) = new List<GesPoint>();", "foreach (var \(item) in \(list))", "{"]
            body += loop(locals, ["if ((GesPoint?)\(value) is not { } \(point)) return null;", "\(points).Add(\(point));"])
            body += ["}", "", "return new GesPoly(\(points));"]
        }
        return helper("Points", "GesPoly?", local: local, body)
    }

    private func selected(_ node: GesComputedNode, _ root: String) -> String {
        let (reach, source) = source(node.children[0], root)
        let (condition, locals) = selector(source) { call("IsTrue", expression(node.children[1], root)) }
        return selected(node, reach.text, condition, 10, locals)
    }

    /// A sum adds the projected elements from left to right, starting with the first one, and is the integer 0 for none.
    private func sum(_ node: GesComputedNode, _ root: String) -> String {
        let local = node.children[0].op == .item
        let (reach, source) = source(node.children[0], root)
        let list = reach.text
        var item = local ? "part" : "item"
        let (value, locals) =
            node.children.count > 1 ? selector(source) { expression(node.children[1], root) } : (call(node.type == .percentage ? "ReadPercentage" : "Read", item), [])
        item = variable(item, value, locals)
        let (sum, first, next) = local ? ("total", "start", "added") : ("sum", "first", "value")
        var body: [String]
        if ts {
            body = ["let \(sum) = \(helper).integer(0n);", "let \(first) = true;", "for (const \(item) of \(list)) {"]
            body += loop(locals, ["const \(next) = \(value);", "\(sum) = \(first) ? \(next) : \(helper).add(\(sum), \(next), true, true);", "\(first) = false;"])
            body += ["}", "return \(sum);"]
        } else if swift {
            body = ["var \(sum) = \(helper).integer(0)", "var \(first) = true", "for \(item) in \(list) {"]
            body += loop(locals, ["let \(next) = \(value)", "\(sum) = \(first) ? \(next) : \(helper).add(\(sum), \(next), true, true)", "\(first) = false"])
            body += ["}", "return \(sum)"]
        } else {
            body = ["var \(sum) = \(helper).Integer(0);", "var \(first) = true;", "foreach (var \(item) in \(list))", "{"]
            body += loop(locals, ["var \(next) = \(value);", "\(sum) = \(first) ? \(next) : \(helper).Add(\(sum), \(next), true, true);", "\(first) = false;"])
            body += ["}", "", "return \(sum);"]
        }
        return helper("Sum", valueType, local: local, body)
    }
}
