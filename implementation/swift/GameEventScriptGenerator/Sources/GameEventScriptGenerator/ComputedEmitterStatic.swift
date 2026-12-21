// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

#if canImport(Darwin)
    import Darwin
#elseif canImport(Glibc)
    import Glibc
#elseif canImport(Musl)
    import Musl
#elseif canImport(Android)
    import Android
#elseif canImport(WASILibc)
    import WASILibc
#endif

/// What binding knows about a node: its range, whether it may give nothing (NaN or an absent field), a negative zero, or
/// an exact Int64 that binary64 cannot hold.
final class GesComputedFacts {
    var lower = -Double.infinity
    var upper = Double.infinity
    var mayBeNothing = false
    var negativeZero = false
    var unrepresentable = false

    var infinite: Bool { lower.isInfinite || upper.isInfinite }

    var hasZero: Bool { lower <= 0 && upper >= 0 }

    var mayBeNegative: Bool { lower < 0 || negativeZero }

    var magnitude: Double { Swift.max(Swift.abs(lower), Swift.abs(upper)) }

    init() {}

    init(_ lower: Double, _ upper: Double) {
        if !lower.isNaN { self.lower = lower }
        if !upper.isNaN { self.upper = upper }
    }
}

/// The static form of a computed field: plain binary64 and Boolean code from the bound expression. The virtual machine holds
/// a number as an exact Int64 while it is whole, as binary64 otherwise, nothing for NaN and never a negative zero; binary64
/// arithmetic gives the same bits whenever no exact Int64 beyond 2^53 meets another operand. Binding proves that from the
/// declared ranges of the fields; NaN stands for nothing, and only the few places where IEEE and the virtual machine part,
/// such as `not` of nothing or a negative zero, get a helper.
extension GesComputedEmitter {
    typealias Facts = GesComputedFacts

    private static let limit = 9_007_199_254_740_992.0

    private final class Analysis {
        var owner: String
        var element = ""
        var elements = ElementList()
        var risky = false

        init(_ owner: String) { self.owner = owner }
    }

    /// The facts of a computed field's value after its conversion to the field's type, or nil for the dynamic form.
    func analyze(_ owner: String, _ field: GesSchemaComputedFieldInfo) -> Facts? {
        let key = owner + "\u{0}" + field.name
        if analyzed.contains(key) { return fields[key] }
        if field.isSpatial || Self.spatial(field.tree) {
            // Spatial values keep the dynamic form, whose helpers repeat the virtual machine on the runtime's types.
            analyzed.insert(key)
            fields[key] = nil
            return nil
        }
        let analysis = Analysis(owner)
        let facts = analyze(field.tree, analysis)
        var result: Facts?
        // An integer beyond the whole numbers of binary64 needs the exact value.
        if !analysis.risky && field.isInteger && Self.isSafe(field) {
            result = Self.proven(field)
        } else if !analysis.risky && !field.isInteger {
            let known = Facts(facts.lower, facts.upper)
            known.unrepresentable = facts.unrepresentable
            switch field.kind {
            case .boolean:
                break
            case .percentage:
                // A ratio that becomes infinite is no percentage, which the field's type turns into nothing.
                known.mayBeNothing = facts.mayBeNothing || facts.infinite || field.isOptional
            default:
                known.mayBeNothing = facts.mayBeNothing || field.isOptional
            }
            result = known
        }
        analyzed.insert(key)
        fields[key] = result
        return result
    }

    /// The facts of an integer field, which binding has proven.
    private static func proven(_ field: GesSchemaComputedFieldInfo) -> Facts {
        let facts = Facts(Double(field.lower), Double(field.upper))
        facts.mayBeNothing = field.isOptional
        facts.unrepresentable = facts.magnitude > limit
        return facts
    }

    private static func unbounded(_ nothing: Bool) -> Facts {
        let facts = Facts()
        facts.mayBeNothing = nothing
        facts.unrepresentable = true
        return facts
    }

    private static func minimum(_ values: [Double]) -> Double {
        var result = Double.infinity
        for value in values { result = value.isNaN ? -Double.infinity : Swift.min(result, value) }
        return result
    }

    private static func maximum(_ values: [Double]) -> Double {
        var result = -Double.infinity
        for value in values { result = value.isNaN ? Double.infinity : Swift.max(result, value) }
        return result
    }

    private static func product(_ a: Facts, _ b: Facts) -> Facts {
        let corners = [a.lower * b.lower, a.lower * b.upper, a.upper * b.lower, a.upper * b.upper]
        let facts = Facts(minimum(corners), maximum(corners))
        facts.mayBeNothing = a.mayBeNothing || b.mayBeNothing || a.hasZero && b.infinite || b.hasZero && a.infinite
        facts.negativeZero = facts.hasZero && (a.mayBeNegative || b.mayBeNegative)
        return facts
    }

    private static func quotient(_ a: Facts, _ b: Facts) -> Facts {
        var facts: Facts
        if b.hasZero {
            facts = Facts()
        } else {
            let corners = [a.lower / b.lower, a.lower / b.upper, a.upper / b.lower, a.upper / b.upper]
            facts = Facts(minimum(corners), maximum(corners))
            if a.hasZero { facts = Facts(Swift.min(facts.lower, 0), Swift.max(facts.upper, 0)) }
        }
        facts.mayBeNothing = a.mayBeNothing || b.mayBeNothing || a.hasZero && b.hasZero || a.infinite && b.infinite
        facts.negativeZero = facts.hasZero && (a.mayBeNegative || b.mayBeNegative)
        return facts
    }

    private static func sum(_ a: Facts, _ b: Facts, subtract: Bool) -> Facts {
        let facts = subtract ? Facts(a.lower - b.upper, a.upper - b.lower) : Facts(a.lower + b.lower, a.upper + b.upper)
        facts.mayBeNothing = a.mayBeNothing || b.mayBeNothing || a.infinite && b.infinite
        facts.negativeZero = subtract ? a.negativeZero && b.hasZero : a.negativeZero && b.negativeZero
        return facts
    }

    private static func hull(_ parts: [Facts]) -> Facts {
        let facts = Facts()
        facts.lower = Double.infinity
        facts.upper = -Double.infinity
        for part in parts {
            facts.lower = Swift.min(facts.lower, part.lower)
            facts.upper = Swift.max(facts.upper, part.upper)
            facts.mayBeNothing = facts.mayBeNothing || part.mayBeNothing
            facts.negativeZero = facts.negativeZero || part.negativeZero
            facts.unrepresentable = facts.unrepresentable || part.unrepresentable
        }
        return facts
    }

    private func analyze(_ node: GesComputedNode, _ analysis: Analysis) -> Facts {
        let result = nodeFacts(node, analysis)
        facts[ObjectIdentifier(node)] = result
        return result
    }

    /// An operand that the virtual machine treats as an exact Int64 where binary64 rounds parts the two.
    private static func exact(_ analysis: Analysis, _ operands: [Facts]) {
        for operand in operands where operand.unrepresentable { analysis.risky = true }
    }

    private func nodeFacts(_ node: GesComputedNode, _ analysis: Analysis) -> Facts {
        let children = node.children
        switch node.op {
        case .literal:
            if node.type == .boolean || node.type == .tag { return Facts() }
            let value = node.literal.kind == .integer ? Double(node.literal.integer) : node.literal.number
            let facts = Facts(value, value)
            facts.unrepresentable = node.literal.kind == .integer && Swift.abs(value) > Self.limit
            return facts
        case .field, .item, .`self`, .party:
            return read(node, analysis)
        case .meta:
            let handle = analyze(children[0], analysis)
            let facts = Self.isIdentity(node.type) ? Facts() : Self.declared(metaRange(node, ""))
            facts.mayBeNothing = handle.mayBeNothing
            return facts
        case .negate:
            let a = analyze(children[0], analysis)
            let facts = Facts(-a.upper, -a.lower)
            facts.mayBeNothing = a.mayBeNothing
            facts.negativeZero = a.hasZero
            facts.unrepresentable = a.unrepresentable
            return facts
        case .abs:
            let a = analyze(children[0], analysis)
            let facts = Facts(a.hasZero ? 0 : Swift.min(Swift.abs(a.lower), Swift.abs(a.upper)), a.magnitude)
            facts.mayBeNothing = a.mayBeNothing
            facts.unrepresentable = a.unrepresentable
            return facts
        case .add, .subtract:
            let a = analyze(children[0], analysis)
            let b = analyze(children[1], analysis)
            let subtract = node.op == .subtract
            if children[0].type == .number && children[1].type == .percentage {
                // x ± x · p in binary64 from the rounded x, as the virtual machine computes it; an infinite p is a plain
                // number there.
                if b.infinite { analysis.risky = true }
                return Self.sum(a, Self.product(a, b), subtract: subtract)
            }
            if children[0].type == .percentage {
                if a.infinite || b.infinite { analysis.risky = true }
                return Self.sum(a, b, subtract: subtract)
            }
            Self.exact(analysis, [a, b])
            let result = Self.sum(a, b, subtract: subtract)
            result.unrepresentable = result.magnitude > Self.limit
            return result
        case .multiply:
            let a = analyze(children[0], analysis)
            let b = analyze(children[1], analysis)
            let result = Self.product(a, b)
            if children[0].type == .number && children[1].type == .number {
                Self.exact(analysis, [a, b])
                result.unrepresentable = result.magnitude > Self.limit
            }
            return result
        case .divide:
            return Self.quotient(analyze(children[0], analysis), analyze(children[1], analysis))
        case .less, .lessOrEqual, .greater, .greaterOrEqual, .equal, .notEqual:
            let a = analyze(children[0], analysis)
            let b = analyze(children[1], analysis)
            Self.exact(analysis, [a, b])
            let facts = Facts()
            facts.mayBeNothing = a.mayBeNothing || b.mayBeNothing
            return facts
        case .not:
            let facts = Facts()
            facts.mayBeNothing = analyze(children[0], analysis).mayBeNothing
            return facts
        case .and, .or:
            let a = analyze(children[0], analysis)
            let b = analyze(children[1], analysis)
            let facts = Facts()
            facts.mayBeNothing = a.mayBeNothing || b.mayBeNothing
            return facts
        case .part where children[0].type.isTemporal:
            // A numeric part has the fixed range of its type, nothing where the value is absent.
            let operand = analyze(children[0], analysis)
            let range = children[0].type.partRange(node.path[0])!
            let facts = Facts(Double(range.lower), Double(range.upper))
            facts.mayBeNothing = operand.mayBeNothing
            return facts
        case .choice:
            // A choice of date and time values keeps the dynamic form, which holds them as the runtime's types.
            if node.type.isTemporal { analysis.risky = true }
            var values: [Facts] = []
            for (index, child) in children.enumerated() {
                let facts = analyze(child, analysis)
                if index % 2 == 0 || index == children.count - 1 { values.append(facts) }
            }
            return Self.hull(values)
        case .min, .max, .clamp:
            let parts = children.map { analyze($0, analysis) }
            Self.exact(analysis, parts)
            return Self.hull(parts)
        case .default:
            if node.type.isTemporal { analysis.risky = true }
            let a = analyze(children[0], analysis)
            let b = analyze(children[1], analysis)
            let facts = Self.hull([a, b])
            facts.mayBeNothing = b.mayBeNothing
            return facts
        case .hasValue:
            _ = analyze(children[0], analysis)
            return Facts()
        case .count:
            let (list, source) = source(children[0], "", analysis.owner, analysis.element, analysis.elements)
            if children.count > 1 { _ = selectorFacts(children[1], source, analysis) }
            return Facts(0, Swift.min(list.maxCount, Self.limit))
        case .any, .all:
            _ = selectorFacts(children[1], source(children[0], "", analysis.owner, analysis.element, analysis.elements).list, analysis)
            return Facts()
        case .sum:
            return sumFacts(node, analysis)
        default:
            return functionFacts(node, analysis)
        }
    }

    /// The range of a function in binary64. The virtual machine reads its operands as binary64, as static code does, and
    /// makes a whole result within Int64 an integer, which may meet another operand as an exact Int64 beyond 2^53.
    private func functionFacts(_ node: GesComputedNode, _ analysis: Analysis) -> Facts {
        let parts = node.children.map { analyze($0, analysis) }
        let a = parts[0]
        var nothing = parts.contains { $0.mayBeNothing }
        let facts: Facts
        switch node.op {
        case .power:
            facts = Self.powerFacts(a, node.children[1], parts[1])
        case .sqrt, .cbrt:
            // A negative number has no root, and -infinity gives +infinity as pow does.
            let root = node.op == .sqrt ? 0.5 : 1.0 / 3.0
            facts = a.lower == -.infinity ? Facts(0, .infinity) : Facts(pow(Swift.max(a.lower, 0), root), pow(Swift.max(a.upper, 0), root))
            nothing = nothing || a.lower < 0
        case .sin, .cos:
            facts = Facts(-1, 1)
            nothing = nothing || a.infinite
        case .tan:
            facts = Facts()
            nothing = nothing || a.infinite
        case .asin, .atan:
            facts = Facts(-Double.pi / 2, Double.pi / 2)
            nothing = nothing || node.op == .asin && (a.lower < -1 || a.upper > 1)
        case .acos:
            facts = Facts(0, Double.pi)
            nothing = nothing || a.lower < -1 || a.upper > 1
        case .atan2:
            facts = Facts(-Double.pi, Double.pi)
        case .hypot:
            var sum = 0.0
            for part in parts { sum += part.magnitude * part.magnitude }
            facts = Facts(0, sum.squareRoot())
        case .exp:
            facts = Facts(exp(a.lower), exp(a.upper))
        case .ln:
            facts = Facts(a.lower <= 0 ? -.infinity : log(a.lower), log(Swift.max(a.upper, 0)))
            nothing = nothing || a.lower < 0
        case .rad, .deg:
            // A conversion of an infinite angle is invalid.
            let radians = node.op == .rad
            facts = Facts(radians ? a.lower / 180 * Double.pi : a.lower / Double.pi * 180, radians ? a.upper / 180 * Double.pi : a.upper / Double.pi * 180)
            nothing = nothing || a.infinite
        default:
            // Rounding gives an Int64, saturated beyond its range; binary64 keeps the bits only within it.
            facts = Facts(a.lower.rounded(.down), a.upper.rounded(.up))
            if a.infinite || a.magnitude >= 9_223_372_036_854_775_808.0 { analysis.risky = true }
        }
        // Only a negative operand, or a negative zero, gives a negative zero.
        let negative = parts.contains { $0.mayBeNegative }
        facts.mayBeNothing = facts.mayBeNothing || nothing
        facts.negativeZero = node.op != .cos && node.op != .exp && node.op != .hypot && node.op != .acos && facts.hasZero && negative
        facts.unrepresentable = facts.magnitude > Self.limit
        return facts
    }

    /// The power that the virtual machine computes, with the correctly rounded square root for the exponent 0.5.
    private static func power(_ x: Double, _ e: Double) -> Double {
        x.isNaN || e.isNaN ? .nan : e == 0.5 ? (x == -.infinity ? .infinity : x.squareRoot()) : pow(x, e)
    }

    /// A power is monotonic in its base on each side of zero for one exponent, and monotonic in its exponent for one base
    /// that is not negative, so its range lies between the powers of the bounds and of both zeros. A negative base gives
    /// nothing for an exponent that is no integer, and has no such bounds for more than one exponent.
    private static func powerFacts(_ a: Facts, _ exponent: GesComputedNode, _ b: Facts) -> Facts {
        let literal = exponent.op == .literal
        if !literal && a.lower < 0 {
            let open = Facts()
            open.mayBeNothing = true
            return open
        }
        let value = exponent.literal.kind == .integer ? Double(exponent.literal.integer) : exponent.literal.number
        let exponents = literal ? [value] : [b.lower, b.upper]
        var bases = [a.lower, a.upper]
        if a.hasZero { bases += [0.0, -0.0] }
        var corners: [Double] = []
        for x in bases { for e in exponents { corners.append(power(x, e)) } }
        let facts = Facts(minimum(corners), maximum(corners))
        facts.mayBeNothing = literal ? a.lower < 0 && exponents[0] != exponents[0].rounded(.down) : a.infinite || b.infinite
        return facts
    }

    /// Whether any computed field of the types uses a function or a power, whose helpers and, in Swift, math library the
    /// generated code then holds.
    static func usesMath(_ types: [[GesSchemaComputedFieldInfo]]) -> Bool {
        types.contains { $0.contains { usesMath($0.tree) } }
    }

    private static func usesMath(_ node: GesComputedNode) -> Bool { node.op.isFunction || node.children.contains { usesMath($0) } }

    /// The helper of a function in both forms: a binary64 one in static code, a GES value one in the dynamic form.
    static func functionHelper(_ op: GesComputedOp) -> String {
        switch op {
        case .power: "Power"
        case .sqrt: "SquareRoot"
        case .cbrt: "CubeRoot"
        case .sin: "Sine"
        case .cos: "Cosine"
        case .tan: "Tangent"
        case .asin: "Arcsine"
        case .acos: "Arccosine"
        case .atan, .atan2: "Arctangent"
        case .hypot: "Hypotenuse"
        case .exp: "Exponential"
        case .ln: "Logarithm"
        case .floor: "Floor"
        case .ceil: "Ceiling"
        case .truncate: "Truncate"
        case .roundHalfEven: "RoundHalfEven"
        case .roundHalfUp: "RoundHalfUp"
        case .roundHalfDown: "RoundHalfDown"
        case .rad: "Radians"
        default: "Degrees"
        }
    }

    /// The facts of a selector, whose variable is an element of the list.
    private func selectorFacts(_ selector: GesComputedNode, _ list: ElementList, _ analysis: Analysis) -> Facts {
        let previous = (analysis.element, analysis.elements)
        defer { (analysis.element, analysis.elements) = previous }
        (analysis.element, analysis.elements) = (access.elementOwner(list.owner, list.path), list)
        return analyze(selector, analysis)
    }

    private func sumFacts(_ node: GesComputedNode, _ analysis: Analysis) -> Facts {
        let (list, source) = source(node.children[0], "", analysis.owner, analysis.element, analysis.elements)
        let element: Facts
        if node.children.count > 1 {
            element = selectorFacts(node.children[1], source, analysis)
        } else {
            element = Self.declared(access.element("item", source.owner, source.path))
        }
        let count = list.maxCount
        let facts = Facts(Swift.min(0, count * element.lower), Swift.max(0, count * element.upper))
        facts.mayBeNothing = element.mayBeNothing || element.infinite
        Self.exact(analysis, [element])
        // Each partial sum is added to the next element: as exact Int64 values in the virtual machine while they are whole,
        // and as a percentage only while it stays finite.
        if node.type == .percentage ? facts.infinite : facts.magnitude > Self.limit { analysis.risky = true }
        return facts
    }

    private static func declared(_ reach: GesComputedReach) -> Facts {
        let facts = Facts(reach.lower, reach.upper)
        facts.unrepresentable = reach.integer && facts.magnitude > limit
        return facts
    }

    private func read(_ node: GesComputedNode, _ analysis: Analysis) -> Facts {
        let owner = node.op == .item ? analysis.element : analysis.owner
        if node.type == .record { return Facts() }
        // A party value is absent until the embedding sets it.
        let absent = node.mayBeAbsent || node.op == .party
        if Self.isIdentity(node.type) || node.type.isTemporal {
            let facts = Facts()
            facts.mayBeNothing = absent
            return facts
        }
        let reach: GesComputedReach
        if node.op == .party {
            reach = reachOf(node, "")
        } else if node.op == .item && node.path.isEmpty && owner.isEmpty {
            reach = access.element("", analysis.elements.owner, analysis.elements.path)
        } else {
            reach = access.reach("", owner, node.path)
        }
        let facts: Facts
        if !reach.computedName.isEmpty {
            let target = target(reach)
            if target.isInteger {
                facts = Self.proven(target)
            } else if let known = analyze(reach.computedOwner, target) {
                facts = Facts(known.lower, known.upper)
                facts.mayBeNothing = known.mayBeNothing
                facts.unrepresentable = known.unrepresentable
            } else {
                facts = Self.unbounded(true)
            }
        } else {
            facts = node.type == .boolean ? Facts() : Self.declared(reach)
        }
        facts.mayBeNothing = facts.mayBeNothing || absent
        return facts
    }

    // ---- Code ----

    /// A number, or a Boolean where nothing counts as false (plain), or a Boolean that keeps nothing as an optional Bool.
    private enum Want {
        case plain, tri
    }

    /// Generated text with its precedence: 10 primary, 9 unary, 8 multiplicative, 7 additive, 6 relational, 5 equality,
    /// 4 and, 3 or, 2 conditional.
    private struct Text {
        let value: String
        let precedence: Int

        init(_ value: String, _ precedence: Int) {
            self.value = value
            self.precedence = precedence
        }
    }

    private static func wrap(_ text: Text, _ precedence: Int) -> String { text.precedence < precedence ? "(" + text.value + ")" : text.value }

    private var nan: String { swift ? "Double.nan" : ts ? "NaN" : "double.NaN" }

    private func isNan(_ value: Text) -> String { swift ? Self.wrap(value, 10) + ".isNaN" : ts ? "Number.isNaN(\(value.value))" : "double.IsNaN(\(value.value))" }

    private var null: String { swift ? "nil" : ts ? "undefined" : "(bool?)null" }

    /// A read integer as binary64: TypeScript holds it as a number or a bigint, which Number converts.
    private func double(_ reach: GesComputedReach, _ member: String) -> Text {
        if !reach.integer { return Text(member, 10) }
        if ts { return Text(reach.big ? "Number(\(member))" : member, 10) }
        return swift ? Text("Double(\(member))", 10) : Text("(double)\(member)", 9)
    }

    /// An optional read integer as binary64, NaN where it is absent.
    private func optionalDouble(_ reach: GesComputedReach, _ member: String, _ fallback: String) -> String {
        if ts && reach.integer && reach.big { return "(\(member) === undefined ? \(fallback) : Number(\(member)))" }
        let number = reach.integer && swift ? "\(reach.chained ? "(" + member + ")" : member).map { Double($0) }" : member
        return "(\(number) ?? \(fallback))"
    }

    /// Whether a C++ compiler may contract a product and an addition, as IL2CPP may for C#; Swift and JavaScript do not.
    private var contracts: Bool { !swift && !ts }

    func staticMembers(_ code: inout Code, _ field: GesSchemaComputedFieldInfo, _ known: Facts, _ access: String) {
        let root = facts[ObjectIdentifier(field.tree)]!
        let count = field.isInteger && field.tree.op == .count
        let value = count ? staticCount(field.tree, "", whole: true) : emit(field.tree, .plain, "")
        let text: String
        if field.kind == .boolean {
            text = value.value
        } else if field.kind == .percentage {
            text = field.isOptional ? call("OptionalRatio", value.value) : root.infinite || root.negativeZero ? call("Ratio", value.value) : value.value
        } else if count {
            text = swift && !narrow(field) ? "Int64(\(value.value))" : value.value
        } else if field.isInteger && !ts {
            text = call((field.isOptional ? "ToOptionalInt" : "ToInt") + (narrow(field) ? "" : "eger"), value.value)
        } else {
            text = field.isOptional ? call("Optional", value.value) : root.negativeZero ? call("PositiveZero", value.value) : value.value
        }
        summary(&code, field)
        let property = Self.property(field.name, owner, swift: camelCase)
        if ts {
            let head = "get \(property)(): \(propertyType(field))"
            if head.count + text.count + 14 <= 120 {
                code.line("\(head) { return \(text); }")
            } else {
                code.open(head + " {")
                let lines = Self.lines(text)
                for (index, line) in lines.enumerated() { code.line((index == 0 ? "return " : "    ") + line + (index == lines.count - 1 ? ";" : "")) }
                code.close()
            }
            return
        }
        let type = propertyType(field)
        if swift {
            let head = "\(access.isEmpty ? "" : access + " ")var \(member(property)): \(type)"
            if head.count + text.count + 6 <= 120 {
                code.line("\(head) { \(text) }")
            } else {
                code.open(head + " {")
                for line in Self.lines(text) { code.line(line) }
                code.close()
            }
        } else {
            let head = "\(access) \(type) \(property) =>"
            if head.count + text.count + 2 <= 120 {
                code.line("\(head) \(text);")
            } else {
                code.line(head)
                code.indent()
                let lines = Self.lines(text)
                for (index, line) in lines.enumerated() { code.line(line + (index == lines.count - 1 ? ";" : "")) }
                code.dedent()
            }
        }
    }

    /// A long chain of choices, one choice per line.
    private static func lines(_ text: String) -> [String] {
        let characters = Array(text)
        var lines: [String] = []
        var depth = 0
        var start = 0
        var index = 0

        func part(_ from: Int, _ to: Int) -> String {
            var piece = String(characters[from..<to])
            while let first = piece.first, first == ":" || first == " " { piece.removeFirst() }
            return piece
        }

        while index + 2 < characters.count {
            let character = characters[index]
            if character == "(" {
                depth += 1
            } else if character == ")" {
                depth -= 1
            } else if depth == 0 && character == " " && characters[index + 1] == ":" && characters[index + 2] == " " {
                lines.append((lines.isEmpty ? "" : ": ") + part(start, index))
                start = index + 1
            }
            index += 1
        }
        lines.append((lines.isEmpty ? "" : ": ") + part(start, characters.count))
        for index in lines.indices.dropFirst() { lines[index] = "    " + lines[index] }
        return lines
    }

    private func literal(_ node: GesComputedNode) -> String {
        let text = GesSchemaPlanner.decimal(node.decimal.significand, node.decimal.exponent)
        return text.contains(".") || text.contains("e") ? text : text + ".0"
    }

    // An operand of an addition or subtraction. A C++ compiler, such as the one behind IL2CPP, may contract a product that
    // an addition takes in the same expression into one fused operation with other rounding; a product computed by a helper
    // call stays a separate operation, as in the VM. Swift does not contract without an explicit option.
    private func operand(_ node: GesComputedNode, _ root: String) -> Text {
        if contracts && node.op == .multiply { return Text(product(node, root), 10) }
        if contracts && node.op == .negate && node.children[0].op == .multiply { return Text("-" + product(node.children[0], root), 9) }
        return emit(node, .plain, root)
    }

    private func product(_ node: GesComputedNode, _ root: String) -> String {
        call("Product", emit(node.children[0], .plain, root).value, emit(node.children[1], .plain, root).value)
    }

    private func emit(_ node: GesComputedNode, _ want: Want, _ root: String) -> Text {
        let children = node.children
        let facts = self.facts[ObjectIdentifier(node)]!
        switch node.op {
        case .literal:
            if node.type == .boolean { return Text(node.literal.kind == .true ? "true" : "false", 10) }
            // A negative literal is a negation, which a following member access would otherwise bind first.
            let text = literal(node)
            return Text(text, text.hasPrefix("-") ? 9 : 10)
        case .field, .item, .`self`, .party, .meta:
            return fieldText(node, want, root)
        case .negate:
            let operand = emit(children[0], .plain, root)
            return Text("-" + Self.wrap(operand, operand.value.hasPrefix("-") ? 11 : 9), 9)
        case .abs:
            if ts { return Text(call("Abs", emit(children[0], .plain, root).value), 10) }
            return Text((swift ? "abs(" : "global::System.Math.Abs(") + emit(children[0], .plain, root).value + ")", 10)
        case .add, .subtract:
            let symbol = node.op == .add ? " + " : " - "
            let a = operand(children[0], root)
            let b = operand(children[1], root)
            if children[0].type == .number && children[1].type == .percentage {
                if !contracts && a.precedence == 10 && children[0].op != .literal && !a.value.contains("(") {
                    return Text(a.value + symbol + a.value + " * " + Self.wrap(b, 9), 7)
                }
                return Text(call(node.op == .add ? "AddPercentage" : "SubtractPercentage", a.value, b.value), 10)
            }
            return Text(Self.wrap(a, 7) + symbol + Self.wrap(b, 8), 7)
        case .multiply:
            return Text(Self.wrap(emit(children[0], .plain, root), 8) + " * " + Self.wrap(emit(children[1], .plain, root), 9), 8)
        case .divide:
            let a = emit(children[0], .plain, root)
            let b = emit(children[1], .plain, root)
            let divisor = self.facts[ObjectIdentifier(children[1])]!.negativeZero ? call("PositiveZero", b.value) : Self.wrap(b, 9)
            return Text(Self.wrap(a, 8) + " / " + divisor, 8)
        case .less where children[0].type.isTemporal, .lessOrEqual where children[0].type.isTemporal,
            .greater where children[0].type.isTemporal, .greaterOrEqual where children[0].type.isTemporal,
            .equal where children[0].type.isTemporal, .notEqual where children[0].type.isTemporal:
            // Nothing where an operand is absent: false as asked for in plain form, kept as an optional Bool otherwise.
            let (present, compared, precedence) = temporalComparison(node, root)
            let value = Text(compared, precedence)
            if present.isEmpty { return value }
            let when = present.joined(separator: " && ")
            if want == .plain { return Text(when + " && " + Self.wrap(value, 5), 4) }
            return Text("\(when) ? \(Self.wrap(value, 3)) : \(null)", 2)
        case .part where children[0].type.isTemporal:
            // A numeric part as binary64, NaN where the value is absent.
            let (present, text, function, operand) = staticTemporalPart(node, root)
            let part =
                function != nil ? Text("\(function!)(\(operand))", 10) : ts ? Text(text, 10) : swift ? Text("Double(\(text))", 10) : Text("(double)" + text, 9)
            if present.isEmpty { return part }
            return Text("\(present.joined(separator: " && ")) ? \(part.value) : \(nan)", 2)
        case .less, .lessOrEqual, .greater, .greaterOrEqual:
            let a = emit(children[0], .plain, root)
            let b = emit(children[1], .plain, root)
            let name =
                node.op == .less ? "Less" : node.op == .lessOrEqual ? "LessOrEqual" : node.op == .greater ? "Greater" : "GreaterOrEqual"
            if want == .tri && facts.mayBeNothing { return Text(call(name + "OrNothing", a.value, b.value), 10) }
            let symbol = node.op == .less ? " < " : node.op == .lessOrEqual ? " <= " : node.op == .greater ? " > " : " >= "
            return Text(Self.wrap(a, 7) + symbol + Self.wrap(b, 7), 6)
        case .equal, .notEqual:
            return equality(node, want, root)
        case .not:
            let child = self.facts[ObjectIdentifier(children[0])]!
            if !child.mayBeNothing { return negated(emit(children[0], .plain, root)) }
            let operand = emit(children[0], .tri, root)
            if want == .plain { return Text(Self.wrap(operand, 6) + " == false", 5) }
            if ts { return Text(call("Not", operand.value), 10) }
            return swift ? Text(Self.wrap(operand, 10) + ".map { !$0 }", 10) : Text("!" + Self.wrap(operand, 9), 9)
        case .and, .or:
            let and = node.op == .and
            if want == .tri && facts.mayBeNothing {
                let left = emit(children[0], .tri, root)
                if !held(children[1]) { return Text(call(and ? "And" : "Or", left.value, lazy(emit(children[1], .tri, root).value)), 10) }
                let (name, operand) = hold { emit(children[1], .tri, root).value }
                let decides = and ? "false" : "true"
                // A switch binds tighter than every binary operator, so its operand stays whole.
                return Text("(\(Self.wrap(left, 10)) switch { \(decides) => \(decides), var \(name) => \(call(and ? "And" : "Or", name, operand)) })", 10)
            }

            let precedence = and ? 4 : 3
            return Text(Self.wrap(emit(children[0], .plain, root), precedence) + (and ? " && " : " || ") + Self.wrap(emit(children[1], .plain, root), precedence), precedence)
        case .choice:
            var result = emit(children[children.count - 1], want, root)
            var index = children.count - 3
            while index >= 0 {
                let condition = emit(children[index + 1], .plain, root)
                let value = emit(children[index], want, root)
                // A condition that binding proves, such as `has value` of a field that is never absent, needs no choice.
                if condition.value == "true" {
                    result = value
                } else if condition.value != "false" {
                    result = Text(Self.wrap(condition, 3) + " ? " + Self.wrap(value, 3) + " : " + Self.wrap(result, 2), 2)
                }
                index -= 2
            }
            return result
        case .min, .max:
            var result = emit(children[0], .plain, root)
            for child in children.dropFirst() { result = Text(call(node.op == .min ? "Min" : "Max", result.value, emit(child, .plain, root).value), 10) }
            return result
        case .clamp:
            return Text(call("Clamp", emit(children[0], .plain, root).value, emit(children[1], .plain, root).value, emit(children[2], .plain, root).value), 10)
        case .default:
            return fallback(node, want, root)
        case .hasValue:
            return hasValue(node, root)
        case .any, .all:
            return staticSelected(node, root)
        case .count:
            return staticCount(node, root)
        case .sum:
            return staticSum(node, root)
        default:
            return staticFunction(node, root)
        }
    }

    /// A function: the platform's own call where binary64 gives the bits of the virtual machine, and a helper of
    /// `GesComputed` where the virtual machine adds a rule, as for the root of -infinity, `atan2(0, 0)` or the angle of an
    /// infinity. Swift reaches the math library through the helpers, so that no member of a record hides it. A base or angle
    /// that may be a negative zero, which GES does not have, becomes a positive one first.
    private func staticFunction(_ node: GesComputedNode, _ root: String) -> Text {
        let children = node.children
        var operands: [Text] = []
        for child in children {
            // Only a power and an angle tell a negative zero from a positive one in more than the sign of a zero.
            let operand = emit(child, .plain, root)
            let sign = node.op == .atan2 || node.op == .power && operands.isEmpty
            operands.append(sign && facts[ObjectIdentifier(child)]!.negativeZero ? Text(call("PositiveZero", operand.value), 10) : operand)
        }
        let x = operands[0]
        let math = swift ? "" : "global::System.Math."
        switch node.op {
        case .power:
            let exponent = children[1]
            let base = facts[ObjectIdentifier(children[0])]!
            let half = exponent.literal.kind != .integer && exponent.literal.number == 0.5
            if exponent.op == .literal && half { return squareRootText(x, base) }
            if exponent.op == .literal && !base.mayBeNothing {
                return Text(swift || ts ? call("Power", x.value, operands[1].value) : "\(math)Pow(\(x.value), \(operands[1].value))", 10)
            }
            return Text(call("Power", x.value, operands[1].value), 10)
        case .sqrt:
            return squareRootText(x, facts[ObjectIdentifier(children[0])]!)
        case .sin, .cos, .tan:
            let name = node.op == .sin ? "Sine" : node.op == .cos ? "Cosine" : "Tangent"
            return Text(call(name, node.first ? call("Radians", x.value) : x.value), 10)
        case .floor where !ts, .ceil where !ts, .truncate where !ts, .roundHalfEven where !ts, .roundHalfUp where !ts:
            if swift {
                let rule: String
                switch node.op {
                case .floor: rule = ".down"
                case .ceil: rule = ".up"
                case .truncate: rule = ".towardZero"
                case .roundHalfEven: rule = ".toNearestOrEven"
                default: rule = ".toNearestOrAwayFromZero"
                }
                return Text("\(Self.wrap(x, 10)).rounded(\(rule))", 10)
            }
            switch node.op {
            case .floor: return Text("\(math)Floor(\(x.value))", 10)
            case .ceil: return Text("\(math)Ceiling(\(x.value))", 10)
            case .truncate: return Text("\(math)Truncate(\(x.value))", 10)
            case .roundHalfEven: return Text("\(math)Round(\(x.value), global::System.MidpointRounding.ToEven)", 10)
            default: return Text("\(math)Round(\(x.value), global::System.MidpointRounding.AwayFromZero)", 10)
            }
        default:
            return Text(call(Self.functionHelper(node.op), arguments: operands.map(\.value)), 10)
        }
    }

    /// A square root: the platform's correctly rounded one, through the helper where the operand may be -infinity, whose
    /// root is +infinity as with pow.
    private func squareRootText(_ x: Text, _ operand: Facts) -> Text {
        if ts || operand.lower == -.infinity { return Text(call("SquareRoot", x.value), 10) }
        return swift ? Text("\(Self.wrap(x, 10)).squareRoot()", 10) : Text("global::System.Math.Sqrt(\(x.value))", 10)
    }

    /// A read: a member converted to binary64, NaN where an optional field on the way is absent; Booleans stay Booleans.
    private func fieldText(_ node: GesComputedNode, _ want: Want, _ root: String) -> Text {
        let reach = reachOf(node, root)
        let conditions = reach.conditions.filter { $0.step >= node.present }.map(\.condition)
        let when = conditions.joined(separator: " && ")
        if !reach.computedName.isEmpty {
            let target = target(reach)
            var text = Self.join(reach.text, member(Self.property(target.name, reach.computedOwner, swift: camelCase)))
            if target.kind == .boolean {
                if reach.nullable { return want == .tri ? Text(text, 10) : Text(text + " == true", 5) }
                if conditions.isEmpty { return Text(text, 10) }
                return want == .tri ? Text("\(when) ? \(text) : \(null)", 2) : Text("\(when) && \(Self.wrap(Text(text, 10), 4))", 4)
            }
            if target.isInteger {
                let integer = GesComputedReach(text: "")
                integer.integer = true
                integer.big = big(target)
                integer.chained = reach.nullable && !target.isOptional
                if !target.isOptional && !reach.nullable {
                    let value = double(integer, text)
                    return conditions.isEmpty ? value : Text("\(when) ? \(value.value) : \(nan)", 2)
                }
                text = optionalDouble(integer, text, nan)
            } else if target.isOptional || reach.nullable {
                text = "(\(text) ?? \(nan))"
            }
            return conditions.isEmpty ? Text(text, 10) : Text("\(when) ? \(text) : \(nan)", 2)
        }
        let member = reach.text
        if node.type == .boolean {
            if reach.nullable { return want == .tri ? Text(member, 10) : Text(member + " == true", 5) }
            if conditions.isEmpty { return Text(member, 10) }
            return want == .tri ? Text("\(when) ? \(member) : \(null)", 2) : Text("\(when) && \(member)", 4)
        }
        if reach.nullable { return Text(optionalDouble(reach, member, nan), 10) }
        let value = double(reach, member)
        if conditions.isEmpty { return value }
        return Text("\(when) ? \(value.value) : \(nan)", 2)
    }

    private func equality(_ node: GesComputedNode, _ want: Want, _ root: String) -> Text {
        let children = node.children
        let equal = node.op == .equal
        let facts = self.facts[ObjectIdentifier(node)]!
        if Self.isIdentity(children[0].type) {
            // Nothing where an operand is absent: false as asked for in plain form, kept as an optional Bool otherwise.
            let (present, compared, precedence) = identity(node, root, guarded: true)
            let value = Text(compared, precedence)
            if present.isEmpty { return value }
            let when = present.joined(separator: " && ")
            if want == .plain { return Text(when + " && " + Self.wrap(value, 5), 4) }
            return Text("\(when) ? \(Self.wrap(value, 3)) : \(null)", 2)
        }
        if children[0].type == .boolean {
            if !facts.mayBeNothing {
                return Text(Self.wrap(emit(children[0], .plain, root), 6) + (equal ? " == " : " != ") + Self.wrap(emit(children[1], .plain, root), 6), 5)
            }
            let same = Text(call("Same", emit(children[0], .tri, root).value, emit(children[1], .tri, root).value), 10)
            return truth(same, equal, want)
        }
        let name = children[0].type == .percentage ? "EqualRatios" : "Equal"
        let a = emit(children[0], .plain, root).value
        let b = emit(children[1], .plain, root).value
        if !facts.mayBeNothing {
            let call = Text(self.call(name, a, b), 10)
            return equal ? call : Text("!" + call.value, 9)
        }
        if want == .plain && equal { return Text(call(name, a, b), 10) }
        return truth(Text(call(name + "OrNothing", a, b), 10), equal, want)
    }

    /// An optional Boolean as asked for: kept, or true only for true (or for false when negated).
    private func truth(_ value: Text, _ positive: Bool, _ want: Want) -> Text {
        if want == .plain { return Text(value.value + (positive ? " == true" : " == false"), 5) }
        if positive { return value }
        if ts { return Text(call("Not", value.value), 10) }
        return swift ? Text(value.value + ".map { !$0 }", 10) : Text("!" + value.value, 9)
    }

    private func fallback(_ node: GesComputedNode, _ want: Want, _ root: String) -> Text {
        let children = node.children
        let left = facts[ObjectIdentifier(children[0])]!
        if !left.mayBeNothing { return emit(children[0], want, root) }
        if node.type == .boolean {
            let value = emit(children[0], .tri, root)
            let fallback = emit(children[1], want, root)
            // `??` binds tighter than comparisons and conditionals in C# and Swift, so each side stays whole.
            return Text("(\(Self.wrap(value, 10)) ?? \(Self.wrap(fallback, 10)))", 10)
        }
        // The fallback is emitted only in the form that uses it.
        let right = { self.emit(children[1], .plain, root) }
        // An optional field that is only ever absent reads its fallback directly.
        if (children[0].op == .field || children[0].op == .item || children[0].op == .party || children[0].op == .meta) && children[0].type != .record {
            let reach = reachOf(children[0], root)
            if reach.computedName.isEmpty && reach.conditions.count + (reach.nullable ? 1 : 0) > 0 && (reach.conditions.isEmpty || !reach.nullable) {
                let conditions = reach.conditions.filter { $0.step >= children[0].present }.map(\.condition)
                let member = double(reach, reach.text).value
                if reach.nullable { return Text(optionalDouble(reach, reach.text, Self.wrap(right(), 10)), 10) }
                if !conditions.isEmpty { return Text("\(conditions.joined(separator: " && ")) ? \(member) : \(Self.wrap(right(), 3))", 2) }
            }
        }
        let known = emit(children[0], .plain, root)
        if !held(children[1]) { return Text(call("Otherwise", known.value, lazy(right().value)), 10) }
        let (name, operand) = hold { emit(children[1], .plain, root).value }
        return Text("(\(Self.wrap(known, 10)) switch { var \(name) when !double.IsNaN(\(name)) => \(name), _ => \(operand) })", 10)
    }

    private func hasValue(_ node: GesComputedNode, _ root: String) -> Text {
        let child = node.children[0].identified
        if child.type == .record { return Text(present(self.root(child, root), owner(child), child.path), 4) }
        let facts = self.facts[ObjectIdentifier(child)]!
        if !facts.mayBeNothing { return Text("true", 10) }
        // A stored field is nothing only where it is absent, which its presence flags or its optional value tell.
        if child.op == .field || child.op == .item || child.op == .party {
            let reach = reachOf(child, root)
            if reach.computedName.isEmpty {
                if reach.nullable { return Text(reach.text + notNull, 5) }
                let conditions = reach.conditions.filter { $0.step >= child.present }.map(\.condition)
                if conditions.isEmpty { return Text("true", 10) }
                return Text(conditions.joined(separator: " && "), conditions.count > 1 ? 4 : ts ? 5 : 10)
            }
        }
        if child.type == .boolean { return Text(Self.wrap(emit(child, .tri, root), 6) + notNull, 5) }
        return Text("!" + isNan(emit(child, .plain, root)), 9)
    }

    /// A negation; Swift allows no `!` before another one.
    private func negated(_ value: Text) -> Text { Text("!" + Self.wrap(value, swift && value.value.utf8.first == 33 ? 10 : 9), 9) }

    /// A count as binary64, or as the language's own integer where `whole` asks for it.
    private func staticCount(_ node: GesComputedNode, _ root: String, whole: Bool = false) -> Text {
        node.children.count > 1 ? staticSelected(node, root, whole: whole) : count(source(node.children[0], root).reach.text, whole: whole)
    }

    /// A count, `any` or `all` with a condition.
    private func staticSelected(_ node: GesComputedNode, _ root: String, whole: Bool = false) -> Text {
        let record = recordRoot
        let (reach, source) = source(node.children[0], record)
        var precedence = 0
        let (condition, locals) = selector(source) {
            let condition = emit(node.children[1], .plain, record)
            precedence = condition.precedence
            return condition.value
        }
        // A condition that binding decides, such as `has value` of a field that is never absent, needs no loop.
        let value = condition == "!true" ? "false" : condition == "!false" ? "true" : condition
        if value == "true" || value == "false" {
            let list = self.source(node.children[0], root).reach.text
            if node.op == .count { return value == "false" ? Text(ts || whole ? "0" : "0.0", 10) : count(list, whole: whole) }
            if (node.op == .all) == (value == "true") { return Text(node.op == .all ? "true" : "false", 10) }
            let some = node.op == .any
            // Swift allows no `!` before another one, so a negated list is parenthesized below it.
            if swift { return Text((some ? "!" : "") + list + ".isEmpty", some ? 8 : 10) }
            return Text(list + (ts ? ".length" : ".Count") + (some ? " > 0" : ts ? " === 0" : " == 0"), some ? 6 : 5)
        }
        let call = selected(node, reach.text, value, precedence, locals)
        if node.op != .count || ts || whole { return Text(call, 10) }
        return swift ? Text("Double(\(call))", 10) : Text("(double)\(call)", 9)
    }

    private func count(_ list: String, whole: Bool) -> Text {
        if whole && !ts { return Text(list + (swift ? ".count" : ".Count"), 10) }
        return swift ? Text("Double(\(list).count)", 10) : ts ? Text("\(list).length", 10) : Text("(double)\(list).Count", 9)
    }

    /// A sum adds the projected elements from left to right; binary64 from 0 gives the bits of the virtual machine, which
    /// starts with the first element and has no negative zero.
    private func staticSum(_ node: GesComputedNode, _ root: String) -> Text {
        let selfName = recordRoot
        let local = node.children[0].op == .item
        let (reach, source) = source(node.children[0], selfName)
        var item = local ? "part" : "item"
        let (value, locals) =
            node.children.count > 1
            ? selector(source) { emit(node.children[1], .plain, selfName).value } : (double(access.element(item, source.owner, source.path), item).value, [])
        item = variable(item, value, locals)
        let sum = local ? "total" : "sum"
        let end = swift ? "" : ";"
        let loop = ts ? "for (const \(item) of \(reach.text))" : swift ? "for \(item) in \(reach.text)" : "foreach (var \(item) in \(reach.text))"
        let add = "\(sum) += \(value)\(end)"
        var body = [(ts ? "let " : "var ") + "\(sum) = \(ts ? "0" : "0.0")\(end)"]
        if locals.isEmpty {
            body.append(swift ? "\(loop) { \(add) }" : "\(loop) \(add)")
        } else {
            body += camelCase ? [loop + " {"] : [loop, "{"]
            body += self.loop(locals, [add])
            body += camelCase ? ["}"] : ["}", ""]
        }
        body.append("return \(sum)\(end)")
        return Text(helper("Sum", ts ? "number" : swift ? "Double" : "double", local: local, body), 10)
    }

    /// Whether binding cannot prove binary64 to give the bits of the virtual machine for a rule, which then keeps the dynamic
    /// form; the facts of its nodes serve `staticRule`.
    func ruleIsRisky(_ node: GesComputedNode, _ owner: String) -> Bool {
        let analysis = Analysis(owner)
        _ = analyze(node, analysis)
        return analysis.risky
    }

    /// The plain Boolean of a rule in the static form, after `ruleIsRisky`.
    func staticRule(_ node: GesComputedNode, _ root: String) -> String { emit(node, .plain, root).value }
}
