// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

/// What a path reaches: the member text, the presence flags of the optional fields on it (wire records), whether the text
/// gives an optional value (models), a computed field it ends at, and what the field holds as declared.
final class GesComputedReach {
    var text = ""
    /// A presence flag per optional field on the path, with the index of that field.
    var conditions: [(step: Int, condition: String)] = []
    /// Whether the text gives an optional value: an optional field, or a field behind an optional one.
    var nullable = false
    /// Whether that optional value is a required field behind an optional one, whose Swift chain must end before a call on it.
    var chained = false
    /// The schema and name of a computed field at the end of the path, where `text` names the record that holds it.
    var computedOwner = ""
    var computedName = ""
    /// Whether the field holds an Int64, and the closed range it declares, unbounded without one.
    var integer = false
    /// Whether TypeScript holds the integer as a bigint, which binary64 code converts with Number.
    var big = false
    var lower = -Double.infinity
    var upper = Double.infinity
    /// The largest element count of a list, unbounded without a max.
    var maxCount = Double.infinity

    init(text: String) { self.text = text }
}

/// How generated code reaches the fields that computed expressions read. Paths start at the record (an empty root, `self`
/// or `this`) or at a list element (`item`, whose owner is its schema, or empty for a number).
protocol GesComputedAccess {
    /// What a path from a record of the owner reaches.
    func reach(_ root: String, _ owner: String, _ path: [String]) -> GesComputedReach

    /// A list element that is no record, named `root`, of the list at the path, whose empty segment names the elements of a
    /// list.
    func element(_ root: String, _ owner: String, _ path: [String]) -> GesComputedReach

    /// The schema of a list's elements, or empty for others.
    func elementOwner(_ owner: String, _ path: [String]) -> String

    /// The computed fields of a schema.
    func computed(_ owner: String) -> [GesSchemaComputedFieldInfo]

    /// Whether Swift holds an integer within Int32 as an Int, as in models, rather than every integer as an Int64.
    var narrowIntegers: Bool { get }

    /// Whether a closed Tag is held as its name, as in Swift models and TypeScript, rather than as its index in the set.
    var tagNames: Bool { get }
}

/// Translates the checked expressions of computed fields into C#, Swift or TypeScript. A field whose operands binding proves to give the
/// bits of the GES virtual machine in plain binary64 becomes one property in the language's own operators (static code); any
/// other field keeps the dynamic form, a property over a method that returns the exact GES value with the rules of the
/// virtual machine. The helpers of both forms live in one type per generation, `GesComputed`.
final class GesComputedEmitter {
    typealias Code = GesSchemaPlanner.Code

    let swift: Bool
    let ts: Bool
    let helper: String
    let access: any GesComputedAccess
    var sums: [String] = []
    /// The rule being written, or nil while a record's computed fields are.
    var rule: GesComputedRule?
    var owner = ""
    var field = ""
    var element = ""
    var elements = ElementList()
    /// The local functions of the aggregates over a list of the element that the selector being written holds.
    var locals: [String] = []
    var facts: [ObjectIdentifier: GesComputedFacts] = [:]
    var fields: [String: GesComputedFacts] = [:]
    var analyzed: Set<String> = []
    var heldDepth = 0
    /// Whether the code being written is the dynamic form, whose TypeScript helpers take other names than the binary64 ones
    /// where both exist, since TypeScript has no overloads.
    var value = false

    init(swift: Bool, helper: String, access: any GesComputedAccess, typescript: Bool = false) {
        self.swift = swift
        self.ts = typescript
        self.helper = helper
        self.access = access
    }

    /// Whether member and helper names are camelCase, as in Swift and TypeScript.
    var camelCase: Bool { swift || ts }

    /// The type of the exact values of the dynamic form.
    var valueType: String { ts ? helper + "Value" : helper + ".Value" }

    /// The helper type: `GesComputed` in a namespace, otherwise with the suffix of the generation, so that two generations
    /// without namespaces can share a module.
    static func helper(_ space: String, _ suffix: String) -> String { space.isEmpty ? "GesComputed" + suffix : "GesComputed" }

    /// The member names of a computed field: the property and, in the dynamic form, the method with the exact value.
    static func property(_ name: String, _ type: String, swift: Bool) -> String {
        var pascal = GesSchemaPlanner.pascal(name)
        if pascal == type { pascal += "Value" }
        return swift ? GesSchemaPlanner.camel(pascal) : pascal
    }

    static func method(_ name: String, _ type: String, swift: Bool) -> String { GesSchemaPlanner.privateName(property(name, type, swift: swift)) }

    /// The properties a type's computed fields add, for the collision check of its members; the names of their methods and
    /// helpers can meet no other name.
    static func names(_ computed: [GesSchemaComputedFieldInfo], _ type: String, swift: Bool, _ names: inout [(name: String, origin: String)]) {
        for field in computed {
            let what = field.projection.isEmpty ? "the computed field " + field.name : "the rule test of :" + field.projection
            names.append((property(field.name, type, swift: swift), what))
        }
    }

    /// The type of a computed field's property: binary64 for numbers and percentage ratios, the type of an integer by its proven
    /// range (specs/Schemas.md#integer-types), the runtime's type for a spatial value, optional when the field is.
    func propertyType(_ field: GesSchemaComputedFieldInfo) -> String {
        if field.kind == .boolean { return ts ? "boolean" : swift ? "Bool" : "bool" }
        let type = Self.spatialType(field.kind) ?? numberType(field)
        return type + (!field.isOptional ? "" : ts ? " | undefined" : "?")
    }

    private func numberType(_ field: GesSchemaComputedFieldInfo) -> String {
        if ts { return big(field) ? "bigint" : "number" }
        if !field.isInteger { return swift ? "Double" : "double" }
        return !swift ? "long" : narrow(field) ? "Int" : "Int64"
    }

    /// Whether TypeScript holds the integer as a bigint; only a range within ±(2^53 − 1) is a number.
    func big(_ field: GesSchemaComputedFieldInfo) -> Bool { ts && field.isInteger && !Self.isSafe(field) }

    static func isSafe(_ field: GesSchemaComputedFieldInfo) -> Bool { field.lower > -9_007_199_254_740_992 && field.upper < 9_007_199_254_740_992 }

    /// Whether Swift holds the integer as an Int, which a model does where the range lies within Int32.
    func narrow(_ field: GesSchemaComputedFieldInfo) -> Bool {
        swift && access.narrowIntegers && field.lower >= Int64(Int32.min) && field.upper <= Int64(Int32.max)
    }

    /// The integer of an exact value as the type of the property; an Int holds its bounds where a model holds values outside
    /// their ranges, rather than trapping on a 32-bit platform.
    func wholeNumber(_ field: GesSchemaComputedFieldInfo, _ value: String) -> String {
        let integer = call(field.isOptional ? "OptionalWholeNumber" : "WholeNumber", value)
        if !narrow(field) { return integer }
        return field.isOptional ? integer + ".map { Int(clamping: $0) }" : "Int(clamping: \(integer))"
    }

    /// The runtime type of a spatial schema type, or nil for another one.
    static func spatialType(_ kind: GesSchemaTypeKind) -> String? {
        switch kind {
        case .vector: "GesVector"
        case .point: "GesPoint"
        case .box: "GesBox"
        case .disc: "GesDisc"
        case .poly: "GesPoly"
        default: nil
        }
    }

    /// Whether any computed field of the types reads a date and time value, which the temporal helpers serve.
    static func usesTemporal(_ types: [[GesSchemaComputedFieldInfo]]) -> Bool { types.contains { $0.contains { temporal($0.tree) } } }

    private static func temporal(_ node: GesComputedNode) -> Bool { node.type.isTemporal || node.children.contains { temporal($0) } }

    /// Whether any computed field of the types holds or reads a spatial value, which the spatial helpers serve.
    static func usesSpatial(_ types: [[GesSchemaComputedFieldInfo]]) -> Bool {
        types.contains { $0.contains { $0.isSpatial || spatial($0.tree) } }
    }

    /// Whether any computed field of the types is an integer, which the conversions to one serve.
    static func usesIntegers(_ types: [[GesSchemaComputedFieldInfo]]) -> Bool { types.contains { $0.contains { $0.isInteger } } }

    /// Whether an expression holds a spatial value anywhere.
    static func spatial(_ node: GesComputedNode) -> Bool {
        node.type.isSpatial || node.op == .part && !node.children[0].type.isTemporal || node.op == .pointCount || node.children.contains { spatial($0) }
    }

    /// Whether any computed field of the types needs the exact values of the dynamic form.
    func needsValues(_ types: [(owner: String, computed: [GesSchemaComputedFieldInfo])]) -> Bool {
        for (owner, computed) in types {
            for field in computed where analyze(owner, field) == nil { return true }
        }
        return false
    }

    /// The exact GES value of a computed field of a record, which conversions to GES values read.
    func valueOf(_ record: String, _ owner: String, _ field: GesSchemaComputedFieldInfo) -> String {
        if analyze(owner, field) == nil { return "\(record).\(Self.method(field.name, owner, swift: camelCase))()" }
        let property = "\(record).\(member(Self.property(field.name, owner, swift: camelCase)))"
        return call(field.kind == .percentage ? "ReadPercentage" : "Read", property)
    }

    /// Writes the properties and helper methods of a type's computed fields.
    func members(_ code: inout Code, _ owner: String, _ computed: [GesSchemaComputedFieldInfo], _ access: String) {
        for field in computed {
            self.owner = owner
            self.field = Self.property(field.name, owner, swift: camelCase)
            element = ""
            sums = []
            code.blank()
            if let known = analyze(owner, field) {
                staticMembers(&code, field, known, access)
            } else {
                dynamicMembers(&code, owner, field, access)
            }
            for body in sums {
                code.blank()
                for line in body.split(separator: "\n", omittingEmptySubsequences: false) { code.line(String(line)) }
            }
        }
    }

    static func absent(_ field: GesSchemaComputedFieldInfo) -> String {
        if field.kind == .boolean { return "false where the expression gives nothing, as a script record reads it" }
        if field.isOptional { return "absent where the expression gives nothing" }
        if field.isInteger { return "a whole number, never absent" }
        if field.kind == .poly { return "without points where the expression gives nothing" }
        return field.isSpatial ? "with NaN parts where the expression gives nothing" : "NaN where the expression gives nothing"
    }

    static func escape(_ text: String) -> String {
        replace(replace(replace(text, "&", "&amp;"), "<", "&lt;"), ">", "&gt;")
    }

    /// Replaces every occurrence of a text, without the newer standard library or Foundation.
    static func replace(_ text: String, _ target: String, _ replacement: String) -> String {
        let source = Array(text.unicodeScalars)
        let pattern = Array(target.unicodeScalars)
        var result = String.UnicodeScalarView()
        var index = 0
        while index < source.count {
            if index + pattern.count <= source.count && source[index..<(index + pattern.count)].elementsEqual(pattern) {
                result.append(contentsOf: replacement.unicodeScalars)
                index += pattern.count
            } else {
                result.append(source[index])
                index += 1
            }
        }
        return String(result)
    }

    func summary(_ code: inout Code, _ field: GesSchemaComputedFieldInfo) {
        if ts {
            // A comment ends at the first `*/`, which a division by a product could spell.
            let spelling = Self.replace(field.spelling, "*/", "*\\/")
            code.line(
                !field.projection.isEmpty
                    ? "/** Whether this entry passes the rule of `:\(field.projection)`, `\(spelling)`; false where the rule gives nothing. */"
                    : "/** `\(field.name)` computed by `\(spelling)`; \(Self.absent(field)). */"
            )
            return
        }
        if !field.projection.isEmpty {
            code.line(
                swift
                    ? "/// Whether this entry passes the rule of `:\(field.projection)`, `\(field.spelling)`; false where the rule gives nothing."
                    : "/// <summary>Whether this entry passes the rule of <c>:\(Self.escape(field.projection))</c>, <c>\(Self.escape(field.spelling))</c>; false where the rule gives nothing.</summary>"
            )
            return
        }
        code.line(
            swift
                ? "/// `\(field.name)` computed by `\(field.spelling)`; \(Self.absent(field))."
                : "/// <summary><c>\(Self.escape(field.name))</c> computed by <c>\(Self.escape(field.spelling))</c>; \(Self.absent(field)).</summary>"
        )
    }

    func camel(_ name: String) -> String {
        if !ts { return swift ? GesSchemaPlanner.camel(name) : name }
        // A static `length` would clash with that of every class, and a value helper takes its own name beside a binary64 one.
        if name == "Length" { return "vectorLength" }
        return GesSchemaPlanner.camel(name) + (value && Self.valueNames.contains(name) ? "Value" : "")
    }

    /// The helpers of the dynamic form that share their name with a binary64 helper in C# and Swift.
    static let valueNames: Set<String> = [
        "Equal", "And", "Or", "Not", "Abs", "Clamp", "Power", "SquareRoot", "CubeRoot", "Sine", "Cosine", "Tangent", "Arcsine", "Arccosine",
        "Arctangent", "Hypotenuse", "Exponential", "Logarithm", "Floor", "Ceiling", "Truncate", "RoundHalfEven", "RoundHalfUp", "RoundHalfDown",
        "Radians", "Degrees",
    ]

    /// An operand that the helper evaluates only when it chooses it: a TypeScript function, a Swift autoclosure or C# text.
    func lazy(_ operand: String) -> String { ts ? "() => " + operand : operand }

    func call(_ name: String, _ arguments: String...) -> String { "\(helper).\(camel(name))(\(arguments.joined(separator: ", ")))" }

    func call(_ name: String, arguments: [String]) -> String { "\(helper).\(camel(name))(\(arguments.joined(separator: ", ")))" }

    /// Whether generated code evaluates an operand only when it is chosen. Swift helpers take it as an autoclosure; C# has no lazy
    /// parameter, so its code holds the deciding value in a switch and evaluates the operand only in the arm that chooses it. A
    /// literal costs no more than the test that would skip it and keeps the helper call.
    func held(_ operand: GesComputedNode) -> Bool { !swift && !ts && operand.op != .literal }

    /// The name of the value a C# switch holds and the text of the operand it chooses, emitted one level deeper so that nested
    /// switches name their own values.
    func hold(_ operand: () -> String) -> (name: String, operand: String) {
        let name = "_held\(heldDepth)"
        heldDepth += 1
        defer { heldDepth -= 1 }
        return (name, operand())
    }

    /// A member name as the language spells it, with Swift keywords escaped.
    func member(_ name: String) -> String { swift && GesSwiftEmitter.keywords.contains(name) ? "`" + name + "`" : name }

    /// A read of a path from a record (empty root for the record itself in a property) or from a list element.
    func root(_ node: GesComputedNode, _ root: String) -> String { node.op == .item ? "item" : root }

    func owner(_ node: GesComputedNode) -> String { node.op == .item ? element : owner }

    /// A list whose elements a selector reads, by the schema its path starts at.
    struct ElementList {
        var owner = ""
        var path: [String] = []
    }

    /// The list an aggregate reads: a list of the record, or within a selector one of its element or the element itself, which
    /// an empty last segment of the path names.
    func source(_ source: GesComputedNode, _ root: String, _ owner: String, _ element: String, _ elements: ElementList) -> (reach: GesComputedReach, list: ElementList) {
        if source.op != .item { return (access.reach(root, owner, source.path), ElementList(owner: owner, path: source.path)) }
        if !source.path.isEmpty { return (access.reach("item", element, source.path), ElementList(owner: element, path: source.path)) }
        return (access.element("item", elements.owner, elements.path), ElementList(owner: elements.owner, path: elements.path + [""]))
    }

    func source(_ node: GesComputedNode, _ root: String) -> (reach: GesComputedReach, list: ElementList) { source(node, root, owner, element, elements) }

    /// Writes the selector of an aggregate over a list, whose own aggregates over a list of the element become local functions
    /// beside it, since only they see the element.
    func selector(_ list: ElementList, _ write: () -> String) -> (value: String, locals: [String]) {
        let previous = (element, elements, locals)
        defer { (element, elements, locals) = previous }
        (element, elements, locals) = (access.elementOwner(list.owner, list.path), list, [])
        let value = write()
        return (value, locals)
    }

    /// Adds the body of an aggregate over a list as a helper method of the record, or over a list of an element as a local
    /// function of the selector's loop, and gives the call. `body` holds the lines between the braces.
    func helper(_ kind: String, _ type: String, local: Bool, _ body: [String]) -> String {
        let name = local ? "\(camelCase ? "item" : "Item")\(kind)\(locals.count)" : GesSchemaPlanner.privateName(field, "\(kind)\(sums.count)")
        var text: String
        if !local {
            text = helperHead(name, type)
        } else if ts {
            text = "const \(name) = (): \(type) => {"
        } else {
            text = swift ? "func \(name)() -> \(type) {" : "\(type) \(name)()"
        }
        text += "\n"
        if !camelCase { text += "{\n" }
        for line in body { text += line.isEmpty ? "\n" : "    " + line + "\n" }
        text += local && ts ? "};" : "}"
        if local { locals.append(text) } else { sums.append(text) }
        return local ? name + "()" : helperCall(name)
    }

    /// A count, `any` or `all` with a condition as a helper that stops where the result is known: an `int` count, Swift's `Int`
    /// and a TypeScript number, or a Boolean, in the static and the dynamic form. The condition is plain Boolean code.
    func selected(_ node: GesComputedNode, _ list: String, _ passes: String, _ precedence: Int, _ locals: [String]) -> String {
        var condition = passes
        if node.op == .all { condition = precedence < 10 ? "!(" + condition + ")" : "!" + condition }
        // A trailing closure may not stand bare in a Swift loop's condition.
        if swift && condition.contains("{") { condition = "(" + condition + ")" }
        let item = variable("item", condition, locals)
        let end = swift ? "" : ";"
        let boolean = ts ? "boolean" : swift ? "Bool" : "bool"
        let kind: String
        let type: String
        let found: String
        let result: String
        switch node.op {
        case .count:
            (kind, type) = ("Count", ts ? "number" : swift ? "Int" : "int")
            (found, result) = (camelCase ? "count += 1" : "count++", "count")
        case .any: (kind, type, found, result) = ("Any", boolean, "return true", "false")
        default: (kind, type, found, result) = ("All", boolean, "return false", "true")
        }
        var body: [String] = []
        if node.op == .count { body.append((ts ? "let" : "var") + " count = 0" + end) }
        let head = ts ? "for (const \(item) of \(list))" : swift ? "for \(item) in \(list)" : "foreach (var \(item) in \(list))"
        if locals.isEmpty {
            if swift {
                body.append("\(head) where \(condition) { \(found) }")
            } else if ts {
                body.append("\(head) if (\(condition)) \(found);")
            } else {
                body += [head, "    if (\(condition)) \(found);", ""]
            }
        } else {
            body += camelCase ? [head + " {"] : [head, "{"]
            body += loop(locals, [swift ? "if \(condition) { \(found) }" : "if (\(condition)) \(found);"])
            body.append("}")
            if !camelCase { body.append("") }
        }
        body.append("return " + result + end)
        return helper(kind, type, local: false, body)
    }

    /// The name of a loop variable, `_` where the loop's code does not read it.
    func variable(_ item: String, _ code: String, _ locals: [String]) -> String {
        !camelCase || Self.names(code, item) || locals.contains { Self.names($0, item) } ? item : "_"
    }

    /// Whether code reads the loop variable, rather than a member or a tag of its name, which Swift and TypeScript otherwise
    /// report as unused.
    private static func names(_ code: String, _ item: String) -> Bool {
        let bytes = Array(code.utf8)
        let name = Array(item.utf8)
        if bytes.count < name.count { return false }
        for start in 0...(bytes.count - name.count) where bytes[start..<(start + name.count)].elementsEqual(name) {
            let end = start + name.count
            let before = start == 0 ? 32 : bytes[start - 1]
            if isNamePart(before) || before == 46 || before == 34 { continue }
            if end == bytes.count || !isNamePart(bytes[end]) { return true }
        }
        return false
    }

    private static func isNamePart(_ byte: UInt8) -> Bool { (48...57).contains(byte) || (65...90).contains(byte) || (97...122).contains(byte) || byte == 95 || byte >= 128 }

    /// The lines of a loop's body: the local functions of its selector, then the statements.
    func loop(_ locals: [String], _ statements: [String]) -> [String] {
        var lines: [String] = []
        for local in locals {
            for line in local.split(separator: "\n", omittingEmptySubsequences: false) { lines.append(line.isEmpty ? "" : "    " + line) }
            if !ts { lines.append("") }
        }
        return lines + statements.map { "    " + $0 }
    }

    static func join(_ root: String, _ member: String) -> String { root.isEmpty ? member : root + "." + member }

    /// The test that an optional value is present.
    var notNull: String { swift ? " != nil" : ts ? " !== undefined" : " != null" }

    func target(_ reach: GesComputedReach) -> GesSchemaComputedFieldInfo {
        access.computed(reach.computedOwner).first { $0.name == reach.computedName }!
    }

    static func isIdentity(_ type: GesComputedType) -> Bool { type == .tag || type == .handle }

    /// `=` or `<>` of two tags or two handles: the conditions under which both operands are present, and the comparison of the
    /// present values. A closed Tag is held as its index in C# and Swift wire records, and as its name in Swift models and
    /// TypeScript; tags of two sets compare through the members they share. Handles compare their identity, as their
    /// generated types do. `guarded` leaves out the conditions that `has value` around the comparison proves.
    func identity(_ node: GesComputedNode, _ root: String, guarded: Bool) -> (present: [String], compared: String, precedence: Int) {
        let equal = node.op == .equal
        var present: [String] = []
        let roots = node.children[0].op == .meta || node.children[1].op == .meta
        let a = identityOperand(node.children[0], root, guarded, &present) + (roots ? "." + rootKey(node.children[0]) : "")
        let b = identityOperand(node.children[1], root, guarded, &present) + (roots ? "." + rootKey(node.children[1]) : "")
        if node.children[0].type == .handle {
            if roots {
                // The root of a handle: the ids of both sides, since a root has no part.
                if swift && node.children[0].handleKey.isText { return (present, (equal ? "" : "!") + a + ".utf8.elementsEqual(" + b + ".utf8)", equal ? 10 : 9) }
                return (present, a + (ts ? equal ? " === " : " !== " : equal ? " == " : " != ") + b, 5)
            }
            if ts { return (present, (equal ? "" : "!") + a + ".equals(" + b + ")", equal ? 10 : 9) }
            return (present, a + (equal ? " == " : " != ") + b, 5)
        }
        let left = node.children[0]
        let right = node.children[1]
        if left.tags == nil && right.tags == nil {
            return (present, left.literal.tagName.unicodeScalars.elementsEqual(right.literal.tagName.unicodeScalars) == equal ? "true" : "false", 10)
        }
        let symbol = ts ? equal ? " === " : " !== " : equal ? " == " : " != "
        if left.tags == nil || right.tags == nil {
            let field = left.tags == nil ? right : left
            let value = left.tags == nil ? b : a
            let name = (left.tags == nil ? left : right).literal.tagName
            return (present, tagValue(value) + symbol + tagConstant(field.tags!, name), 5)
        }
        let leftTags = left.tags!
        let rightTags = right.tags!
        if access.tagNames || leftTags == rightTags { return (present, tagValue(a) + symbol + tagValue(b), 5) }
        // Different sets in index form: equal where both hold one of the shared tags.
        var shared: [String] = []
        for tag in leftTags where rightTags.contains(tag) {
            shared.append("\(tagValue(a)) == \(tagConstant(leftTags, tag)) && \(tagValue(b)) == \(tagConstant(rightTags, tag))")
        }
        let any = shared.joined(separator: " || ")
        return equal ? (present, any, shared.count > 1 ? 3 : 4) : (present, "!(" + any + ")", 9)
    }

    /// The id of an operand where one of the two is the root of a handle: the root's id, or a root handle's own.
    private func rootKey(_ operand: GesComputedNode) -> String { operand.op == .meta ? metaKey(operand) : idMember(operand.identified) }

    /// The value of an operand of a tag or handle comparison, for a root the handle it belongs to; the conditions of its
    /// presence are added to `present`.
    private func identityOperand(_ read: GesComputedNode, _ root: String, _ guarded: Bool, _ present: inout [String]) -> String {
        if read.op == .literal { return "" }
        let operand = read.identified
        let reach = reachOf(operand, root)
        for (step, condition) in reach.conditions where !guarded || step >= operand.present { present.append(condition) }
        if !reach.nullable { return reach.text }
        // An optional model member is unwrapped where `has value` has not proven the whole path present already.
        if !guarded || operand.present < operand.path.count { present.append(reach.text + notNull) }
        let whole = reach.text.contains("?") ? "(" + reach.text + ")" : reach.text
        return swift || ts ? whole + "!" : whole + ".Value"
    }

    // ---- Date and time values (specs/Schemas.md#computed-date-and-time) ----

    /// The count a value of the type orders by; an exact Duration, the only one binding lets compare in order, orders by its
    /// milliseconds.
    private func orderCount(_ type: GesComputedType) -> String {
        let pascal: String
        switch type {
        case .instant: pascal = "EpochMilliseconds"
        case .dateTime: pascal = "MillisecondCount"
        case .date: pascal = "DayCount"
        case .time: pascal = "MillisecondOfDay"
        case .yearWeek: pascal = "WeekCount"
        case .yearMonth: pascal = "MonthCount"
        default: pascal = "Milliseconds"
        }
        return memberName(pascal)
    }

    private func memberName(_ pascal: String) -> String { camelCase ? GesSchemaPlanner.camel(pascal) : pascal }

    /// A numeric part of a value: a member of the runtime's type, of a DateTime's date or time, and in TypeScript a function of
    /// the entry point `time` where the class holds no getter. `value` is the value's text, null-propagated with `?.` where
    /// `optional` says so. TypeScript functions are returned by name, with the value they take.
    func temporalPart(_ type: GesComputedType, _ part: String, _ value: String, optional: Bool) -> (text: String, function: String?, operand: String) {
        var type = type
        var value = value
        var access = optional ? "?." : "."
        if type == .dateTime {
            let time = part == "hour" || part == "minute" || part == "second" || part == "millisecond"
            value += access + memberName(time ? "Time" : "Date")
            type = time ? .time : .date
            access = "."
        }
        let getter: Bool
        switch type {
        case .date: getter = part == "year" || part == "month" || part == "day"
        case .yearWeek: getter = false
        case .yearMonth: getter = part != "days"
        default: getter = true
        }
        if ts && !getter { return ("", "__ges" + GesSchemaPlanner.pascal(part), value) }
        return (value + access + memberName(GesSchemaPlanner.pascal(part)), nil, value)
    }

    /// A numeric part in static code before its conversion to binary64: the conditions under which the value is present and the
    /// part of the present value.
    func staticTemporalPart(_ node: GesComputedNode, _ root: String) -> (present: [String], text: String, function: String?, operand: String) {
        var present: [String] = []
        let value = identityOperand(node.children[0], root, true, &present)
        let (text, function, operand) = temporalPart(node.children[0].type, node.path[0], value, optional: false)
        return (present, text, function, operand)
    }

    /// A comparison of two date and time values in static code: the conditions under which both are present, and the
    /// comparison of the present values, by their counts or as the runtime's types compare equal.
    func temporalComparison(_ node: GesComputedNode, _ root: String) -> (present: [String], compared: String, precedence: Int) {
        var present: [String] = []
        let a = identityOperand(node.children[0], root, true, &present)
        let b = identityOperand(node.children[1], root, true, &present)
        if node.op == .equal || node.op == .notEqual {
            let equal = node.op == .equal
            // C# calls Equals, which a comparison of a field with itself does not warn of as == does.
            if !swift { return (present, (equal ? "" : "!") + a + (ts ? ".equals(" : ".Equals(") + b + ")", equal ? 10 : 9) }
            return (present, a + (equal ? " == " : " != ") + b, 5)
        }
        let symbol = node.op == .less ? " < " : node.op == .lessOrEqual ? " <= " : node.op == .greater ? " > " : " >= "
        let count = orderCount(node.children[0].type)
        return (present, a + "." + count + symbol + b + "." + count, 6)
    }

    /// A closed Tag as its index or its name.
    private func tagValue(_ member: String) -> String { ts ? member : swift ? member + ".rawValue" : "(int)" + member }

    private func tagConstant(_ tags: [String], _ name: String) -> String { access.tagNames ? "\"" + name + "\"" : String(tags.firstIndex(of: name)!) }
}
