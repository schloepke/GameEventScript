// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private typealias Code = GesSchemaDiagnostic

/// A field written `computed by`: its type, its checked expression, and where it was written, which a schema that takes it
/// keeps for its constants and positions.
@_spi(Syntax) public final class GesResolvedComputed {
    @_spi(Syntax) public let name: String
    /// For the rule test a generated model holds, `matches<Projection>`: the filtered projection whose rule it is; empty otherwise.
    @_spi(Syntax) public let projection: String
    @_spi(Syntax) public let kind: GesSchemaTypeKind
    @_spi(Syntax) public let unit: GesQuantityUnit
    /// Whether the type is written `integer`, whose expression binding proves whole and within Int64.
    @_spi(Syntax) public let isInteger: Bool
    let isOptional: Bool
    /// Whether its expression is wrong or reads a computed field that is.
    var isBroken = false
    /// The proven range of an integer field.
    var range = GesWholeRange.int64
    @exclusivity(unchecked) @usableFromInline var _expression: GesComputedNode!
    @_spi(Syntax) public internal(set) var expression: GesComputedNode! {
        @inlinable get { _expression }
        _modify { yield &_expression }
    }
    let offset: Int
    let scope: GesFileScope
    let syntax: GesSchemaFieldSyntax
    /// The lets of the schema that wrote it, which its expression may name.
    let lets: [GesResolvedLet]

    init(
        name: String,
        projection: String = "",
        kind: GesSchemaTypeKind,
        unit: GesQuantityUnit,
        isInteger: Bool = false,
        isOptional: Bool,
        offset: Int,
        scope: GesFileScope,
        syntax: GesSchemaFieldSyntax,
        lets: [GesResolvedLet]
    ) {
        self.name = name
        self.projection = projection
        self.kind = kind
        self.unit = unit
        self.isInteger = isInteger
        self.isOptional = isOptional
        self.offset = offset
        self.scope = scope
        self.syntax = syntax
        self.lets = lets
    }

    @_spi(Syntax) public var type: GesComputedType { kind == .boolean ? .boolean : kind == .percentage ? .percentage : Self.spatial(kind) ?? .number }

    /// The computed type of a spatial schema type, or nil for another one.
    @_spi(Syntax) public static func spatial(_ kind: GesSchemaTypeKind) -> GesComputedType? {
        switch kind {
        case .vector: .vector
        case .point: .point
        case .box: .box
        case .disc: .disc
        case .poly: .poly
        default: nil
        }
    }

    @_spi(Syntax) public var isSpatial: Bool { Self.spatial(kind) != nil }
}

extension GesFileScope {
    /// A checked subexpression and, for a path, what it reaches: the schema of a record, or the alternatives of a list's
    /// elements.
    private struct Checked {
        let node: GesComputedNode
        @_spi(Syntax) public var record: GesResolvedDeclaration?
        @_spi(Syntax) public var element: [GesResolvedType]?
        /// Whether a field on the path is optional.
        var optional = false
    }

    /// What a name inside an expression can mean: the schema's fields and earlier computed fields, the lets of the schema
    /// that wrote the expression, the constants of its file, and the variable of the projection being checked.
    private final class Context {
        @_spi(Syntax) public let declaration: GesResolvedDeclaration
        /// How many of the schema's computed fields stand before the current one.
        let earlier: Int
        let current: GesResolvedComputed
        var variable = ""
        @exclusivity(unchecked) @usableFromInline var _element: Checked?
        @_spi(Syntax) public internal(set) var element: Checked? {
            @inlinable get { _element }
            _modify { yield &_element }
        }
        /// The computed fields the expression reads, with the place of each read.
        var reads: [(field: GesResolvedComputed, offset: Int)] = []
        /// The entry and the network of a visibility rule, which alone reads `self` and `party.name`; nil elsewhere.
        let visibility: VisibilityContext?

        init(_ declaration: GesResolvedDeclaration, _ earlier: Int, _ current: GesResolvedComputed, visibility: VisibilityContext? = nil) {
            self.declaration = declaration
            self.earlier = earlier
            self.current = current
            self.visibility = visibility
        }
    }

    /// What `self` and `party.name` mean in the visibility rule of an owned type: the type's handle and the network's party
    /// values.
    private struct VisibilityContext {
        @_spi(Syntax) public let handle: GesResolvedHandle
        /// The network's name and the party values that a broken part of it may declare.
        let network: GesResolvedDeclaration
        @_spi(Syntax) public let parties: [GesResolvedParty]
    }

    /// Checks a rule of an `owns` route, `visible where rule` (specs/Network.md#visibility-rules) or `accepting changes from side
    /// where rule`, whose clause starts at `offset` and which `name` names in an error, like a computed Boolean
    /// of the type's full state: it reads the state's fields, computed ones included, the constants of the network's file,
    /// `self`, the entry's handle, and `party.name`, a party value of the network. A party value is absent until the
    /// embedding sets it, which hides an entry whose rule then gives nothing, so only the state's optional fields need a guard.
    func resolveVisibility(
        _ handle: GesResolvedHandle,
        _ syntax: GesSchemaExpressionSyntax,
        _ offset: Int,
        _ name: String,
        _ network: GesResolvedDeclaration,
        _ parties: [GesResolvedParty]
    ) throws -> GesResolvedComputed {
        let state = handle.state!
        let rule = GesResolvedComputed(
            name: "",
            kind: .boolean,
            unit: .none,
            isOptional: false,
            offset: offset,
            scope: self,
            syntax: GesSchemaFieldSyntax(offset: offset, computed: syntax),
            lets: []
        )
        let context = Context(state, state.computed.count, rule, visibility: VisibilityContext(handle: handle, network: network, parties: parties))
        let result = try ruleExpression(syntax, context)
        if result.type != .boolean {
            throw error(Code.invalidExpression, syntax.offset, "The \(name) rule of '@\(handle.name)' gives a \(Self.describe(result)); a rule is a Boolean.")
        }
        try checkAlone(syntax, result, true)
        Self.guardReads(result, [])
        if result.mayBeAbsent {
            throw error(
                Code.computedMayBeAbsent,
                syntax.offset,
                "The \(name) rule of '@\(handle.name)' reads an optional field that may be absent; guard it with has value or give a fallback with default."
            )
        }
        rule.expression = result
        return rule
    }

    /// Checks the names and types of the computed fields of a schema that is being composed, own ones where they stand and
    /// taken ones where their `with` stands; their expressions follow once every schema is composed.
    static func declareComputed(_ declaration: GesResolvedDeclaration, _ entries: [GesResolvedComputed], _ names: inout Set<String>) -> [GesResolvedComputed] {
        entries.filter { entry in
            do {
                try declareComputed(declaration, entry, &names)
                return true
            } catch {
                entry.scope.report(error)
                declaration.addPossible(entry.name)
                return false
            }
        }
    }

    private static func declareComputed(_ declaration: GesResolvedDeclaration, _ entry: GesResolvedComputed, _ names: inout Set<String>) throws {
        let scope = entry.scope
        let syntax = entry.syntax
        if !names.insert(entry.name).inserted { throw scope.error(Code.duplicateName, entry.offset, "'\(entry.name)' is declared twice in '\(declaration.name)'.") }
        let type = syntax.alternatives
        let constraints = type[0].constraints
        if type.count != 1 || ![.number, .quantity, .percentage, .boolean, .vector, .point, .box, .disc, .poly].contains(type[0].kind)
            || constraints.lower != nil || constraints.step != nil || constraints.delta != nil
            || type[0].axes != nil || type[0].max != nil || !type[0].maxName.isEmpty
        {
            throw scope.error(
                Code.invalidExpression,
                entry.offset,
                "A computed field is a Number, Quantity, Percentage, Boolean, Vector, Point, Box, Disc or Poly without axes, max or constraints other than integer."
            )
        }
        if entry.isInteger && entry.kind != .number && entry.kind != .quantity {
            throw scope.error(Code.invalidExpression, entry.offset, "Only a computed Number or Quantity is an integer.")
        }
        if syntax.marker == .key { throw scope.error(Code.invalidExpression, entry.offset, "A computed field is no key.") }
        if entry.isOptional && entry.kind == .boolean {
            throw scope.error(Code.invalidExpression, entry.offset, "A computed Boolean is never absent, as a record reads nothing as false; it is not optional.")
        }
    }

    /// Checks the expressions of a schema's computed fields in order, each against this schema's fields, with the lets and
    /// constants of where it was written. `reads` takes the computed fields each one reads, of this and of other schemas,
    /// with the place of each read, and `errors` what is wrong with one.
    static func checkComputed(
        _ declaration: GesResolvedDeclaration,
        _ reads: inout [ObjectIdentifier: [(field: GesResolvedComputed, offset: Int)]],
        _ errors: inout [ObjectIdentifier: any Error]
    ) {
        declaration.indexNames()
        for (index, entry) in declaration.computed.enumerated() {
            let context = Context(declaration, index, entry)
            do { try entry.scope.checkComputed(entry, context) } catch { errors[ObjectIdentifier(entry)] = error }
            reads[ObjectIdentifier(entry)] = context.reads
        }
    }

    private func checkComputed(_ entry: GesResolvedComputed, _ context: Context) throws {
        let expression = entry.syntax.computed!
        let result = try check(expression, context).node
        if result.type != entry.type {
            throw error(Code.invalidExpression, expression.offset, "The expression gives a \(Self.describe(result)), but '\(entry.name)' is a \(entry.kind.rawValue).")
        }
        if entry.type == .number && result.unit != entry.unit {
            let declared = entry.unit == .none ? "Number" : "Quantity(\(entry.unit.suffix))"
            throw error(Code.unitMismatch, expression.offset, "The expression gives a \(Self.describe(result)), but '\(entry.name)' is a \(declared).")
        }
        if entry.isSpatial && result.unit != entry.unit {
            throw error(
                Code.unitMismatch,
                expression.offset,
                "The expression gives a \(Self.describe(result)), but '\(entry.name)' is a \(Self.describeSpatial(entry.type, entry.unit))."
            )
        }
        try checkAlone(expression, result, true)
        Self.guardReads(result, [])
        if result.mayBeAbsent && !entry.isOptional {
            throw error(
                Code.computedMayBeAbsent,
                expression.offset,
                entry.kind == .boolean
                    ? "'\(entry.name)' reads an optional field that may be absent; guard it with has value or give a fallback with default."
                    : "'\(entry.name)' reads an optional field that may be absent; mark it optional, guard the field with has value or give a fallback with default."
            )
        }
        entry.expression = result
    }

    /// Checks the rule of a filtered projection like a computed Boolean of its source (specs/Schemas.md#filtered-projections):
    /// it reads the source's fields, computed ones included, and the constants of the projection's file; a projection as
    /// source offers its own fields. Lets are not taken by a projection, so the rule names none.
    func resolveFilter(_ projection: GesResolvedDeclaration) {
        do { projection.filter = try filter(projection) } catch { report(error) }
    }

    private func filter(_ projection: GesResolvedDeclaration) throws -> GesResolvedComputed {
        let source = projection.source!
        let syntax = projection.syntax
        let filter = syntax.filter!
        let rule = GesResolvedComputed(
            name: "",
            kind: .boolean,
            unit: .none,
            isOptional: false,
            offset: syntax.filterOffset,
            scope: self,
            syntax: GesSchemaFieldSyntax(offset: syntax.filterOffset, computed: filter),
            lets: []
        )
        let context = Context(source, source.computed.count, rule)
        let result = try ruleExpression(filter, context)
        if result.type != .boolean {
            throw error(Code.invalidExpression, filter.offset, "The rule of '\(projection.name)' gives a \(Self.describe(result)); a rule is a Boolean.")
        }
        try checkAlone(filter, result, true)
        Self.guardReads(result, [])
        if result.mayBeAbsent {
            throw error(
                Code.computedMayBeAbsent,
                filter.offset,
                "The rule of '\(projection.name)' reads an optional field that may be absent; guard it with has value or give a fallback with default."
            )
        }
        rule.expression = result
        return rule
    }

    /// The expression of a rule, which is silent when it reads a broken computed field.
    private func ruleExpression(_ syntax: GesSchemaExpressionSyntax, _ context: Context) throws -> GesComputedNode {
        let result = Result { try check(syntax, context).node }
        if context.reads.contains(where: \.field.isBroken) { throw GesSchemaHidden() }
        return try result.get()
    }

    /// Which reads `has value` proves present, and which nodes may give nothing for an absent optional field. A `has value`
    /// of a path proves it and every leading part of it present on the right of `and` and in the value its `when` condition
    /// selects.
    private static func guardReads(_ node: GesComputedNode, _ present: [(op: GesComputedOp, path: [String])]) {
        let children = node.children
        switch node.op {
        case .field, .item:
            for (op, path) in present where op == node.op && path.count > node.present && node.path.starts(with: path) { node.present = path.count }
            if node.present < node.optionalSteps.count { node.mayBeAbsent = node.optionalSteps[node.present...].contains(true) }
        case .hasValue:
            guardReads(children[0], present)
        case .meta:
            guardReads(children[0], present)
            node.present = children[0].present
            node.mayBeAbsent = children[0].mayBeAbsent
        case .and:
            guardReads(children[0], present)
            guardReads(children[1], present + proven(children[0]))
            node.mayBeAbsent = children[0].mayBeAbsent || children[1].mayBeAbsent
        case .choice:
            var index = 0
            while index + 1 < children.count {
                guardReads(children[index + 1], present)
                guardReads(children[index], present + proven(children[index + 1]))
                node.mayBeAbsent = node.mayBeAbsent || children[index].mayBeAbsent
                index += 2
            }
            guardReads(children[children.count - 1], present)
            node.mayBeAbsent = node.mayBeAbsent || children[children.count - 1].mayBeAbsent
        case .default:
            guardReads(children[0], present)
            guardReads(children[1], present)
            node.mayBeAbsent = children[1].mayBeAbsent
        case .sum, .polyOf:
            // A projection reads the element afresh, so no proof about an element carries into it.
            guardReads(children[0], present)
            if children.count > 1 {
                guardReads(children[1], present.filter { $0.op == .field })
                node.mayBeAbsent = children[1].mayBeAbsent
            }
        case .count, .any, .all:
            // A condition that gives nothing does not pass, so it makes neither a count nor a Boolean absent.
            guardReads(children[0], present)
            if children.count > 1 { guardReads(children[1], present.filter { $0.op == .field }) }
        default:
            for child in children {
                guardReads(child, present)
                node.mayBeAbsent = node.mayBeAbsent || child.mayBeAbsent
            }
        }
    }

    /// The paths that a true condition proves present: its `has value` conjuncts.
    private static func proven(_ node: GesComputedNode) -> [(op: GesComputedOp, path: [String])] {
        if node.op == .and { return proven(node.children[0]) + proven(node.children[1]) }
        if node.op == .hasValue {
            let read = node.children[0].identified
            if read.op == .field || read.op == .item { return [(read.op, read.path)] }
        }
        return []
    }

    private static func describe(_ node: GesComputedNode) -> String {
        switch node.type {
        case .number: node.unit == .none ? "Number" : "Quantity(\(node.unit.suffix))"
        case .list: "List"
        case .record: "record"
        case .vector, .point, .box, .disc, .poly: describeSpatial(node.type, node.unit)
        case .handle: "@" + node.handle!.name
        default: node.type.rawValue
        }
    }

    private static func describeSpatial(_ type: GesComputedType, _ unit: GesQuantityUnit) -> String {
        type.rawValue + (unit == .none ? "" : "(\(unit.suffix))")
    }

    /// A sum of quantities or percentages is the unitless 0 for an empty list, which only the final conversion of the field
    /// turns into a value of the field's type. So such a sum stands alone: as the expression, a value of a choice, or a side
    /// of `default`.
    private func checkAlone(_ syntax: GesSchemaExpressionSyntax, _ node: GesComputedNode, _ alone: Bool) throws {
        if node.op == .sum && !alone && (node.type == .percentage || node.unit != .none) {
            throw error(
                Code.invalidExpression,
                syntax.offset,
                "A sum of quantities or percentages is 0 without a unit for an empty list, so it stands alone: as the expression, a value of a choice or a side of default."
            )
        }
        for index in 0..<Swift.min(node.children.count, syntax.children.count) {
            let passes: Bool
            switch node.op {
            case .choice: passes = index % 2 == 0 || index == node.children.count - 1
            case .default: passes = true
            default: passes = false
            }
            try checkAlone(syntax.children[index], node.children[index], alone && passes)
        }
    }

    private func check(_ syntax: GesSchemaExpressionSyntax, _ context: Context) throws -> Checked {
        let children = syntax.children
        switch syntax.kind {
        case .literal:
            return Checked(node: Self.literal(syntax.literal!.value, syntax.literal!.unit, syntax.literal!.isPercent))
        case .boolean:
            return Checked(node: GesComputedNode(.literal, .boolean, literal: .of(boolean: syntax.boolean)))
        case .tag:
            return Checked(node: GesComputedNode(.literal, .tag, literal: .of(tag: syntax.name)))
        case .constant:
            guard let constant = constants[syntax.name] else { throw missing(.name, syntax.name, Code.unknownName, syntax.offset, "Constant '$\(syntax.name)' is neither declared in this file nor shared.") }
            return Checked(node: Self.literal(constant.value, constant.unit, constant.isPercent))
        case .name:
            return try name(syntax, context)
        case .`self`:
            guard let entry = context.visibility else {
                throw error(Code.invalidExpression, syntax.offset, "self reads the entry only in a visibility rule; a field named self is written `self`.")
            }
            let node = GesComputedNode(.`self`, .handle)
            node.handle = entry.handle
            return Checked(node: node)
        case .party:
            guard let visibility = context.visibility else {
                throw error(Code.invalidExpression, syntax.offset, "party reads a party value only in a visibility rule; a field named party is written `party`.")
            }
            guard let found = visibility.parties.first(where: { $0.name == syntax.name }) else {
                throw missingField(visibility.network, syntax.name, Code.unknownName, syntax.offset, "'\(syntax.name)' is no party value of '\(visibility.network.name)'.")
            }
            // A party value may be absent, but its read never asks for a guard: a rule that gives nothing hides the entry.
            return Checked(node: Self.typeNode(found.type, .party, [found.name]).0)
        case .meta:
            return try meta(syntax, check(children[0], context).node, context)
        case .member:
            let target = try check(children[0], context)
            if target.node.type.isSpatial { return try part(syntax, target.node) }
            if target.node.type.isTemporal { return try temporalPart(syntax, target.node) }
            guard target.node.op == .field || target.node.op == .item, let record = target.record else {
                throw error(Code.invalidExpression, syntax.offset, "'.\(syntax.name)' reads a field of a schema, which this is not.")
            }
            let path = target.node.path + [syntax.name]
            var reached: Checked
            if let field = record.declared.first(where: { $0.name == syntax.name }) {
                reached = try reach(field, target.node.op, path, syntax.offset)
            } else if let computed = record.computed.first(where: { $0.name == syntax.name }) {
                context.reads.append((field: computed, offset: syntax.offset))
                reached = Self.reach(computed, target.node.op, path)
            } else {
                throw missingField(record, syntax.name, Code.unknownName, syntax.offset, "'\(syntax.name)' is no field of '\(record.name)'.")
            }
            reached.node.optionalSteps = target.node.optionalSteps + [reached.optional]
            reached.optional = reached.optional || target.optional
            return reached
        case .negate, .abs:
            let operand = try value(children[0], context)
            if operand.type == .vector {
                return syntax.kind == .negate ? Self.node(.negate, .vector, operand.unit, [operand]) : Self.node(.abs, .number, operand.unit, [operand])
            }
            if operand.type != .number && operand.type != .percentage { throw mismatch(syntax, "a number, percentage or vector", operand) }
            return Self.node(syntax.kind == .negate ? .negate : .abs, operand.type, operand.unit, [operand])
        case .not:
            let operand = try value(children[0], context)
            if operand.type != .boolean { throw mismatch(syntax, "a Boolean", operand) }
            return Self.node(.not, .boolean, .none, [operand])
        case .binary:
            return try binary(syntax, try value(children[0], context), try value(children[1], context))
        case .choice:
            var parts: [GesComputedNode] = []
            for child in children { parts.append(try value(child, context)) }
            for index in stride(from: 0, to: parts.count, by: 2) { try compared(children[index], parts[index]) }
            for index in stride(from: 1, to: parts.count, by: 2) where parts[index].type != .boolean {
                throw mismatch(children[index], "a Boolean condition", parts[index])
            }
            let first = parts[0]
            var form = first.form
            for index in stride(from: 2, to: parts.count, by: 2) {
                if !Self.sameType(first, parts[index]) { throw different(children[index], first, parts[index]) }
                if parts[index].form != form { form = .full }
            }
            let choice = GesComputedNode(.choice, first.type, unit: first.unit, children: parts)
            choice.form = form
            return Checked(node: choice)
        case .min, .max, .clamp:
            var parts: [GesComputedNode] = []
            for child in children {
                let part = try value(child, context)
                if part.type != .number { throw mismatch(child, "a number", part) }
                if let first = parts.first, part.unit != first.unit { throw different(child, first, part) }
                parts.append(part)
            }
            let op: GesComputedOp = syntax.kind == .min ? .min : syntax.kind == .max ? .max : .clamp
            return Checked(node: GesComputedNode(op, .number, unit: parts[0].unit, children: parts, first: true))
        case .default:
            let fallen = try value(children[0], context)
            let fallback = try value(children[1], context)
            try compared(children[0], fallen)
            try compared(children[1], fallback)
            if !Self.sameType(fallen, fallback) { throw different(children[1], fallen, fallback) }
            let fallbackNode = GesComputedNode(.default, fallen.type, unit: fallen.unit, children: [fallen, fallback])
            fallbackNode.form = fallen.form == fallback.form ? fallen.form : .full
            return Checked(node: fallbackNode)
        case .hasValue:
            let operand = try check(children[0], context)
            if operand.node.type == .list || (operand.node.type == .record && operand.record == nil) {
                throw error(Code.invalidExpression, children[0].offset, "has value takes a number, percentage, Boolean or schema field; a list or text is never read by a computed field.")
            }
            return Self.node(.hasValue, .boolean, .none, [operand.node])
        case .sum, .count, .any, .all:
            return try aggregate(syntax, context)
        case .function:
            return try function(syntax, context)
        case .construct:
            return try construct(syntax, context)
        case .list:
            throw error(Code.invalidExpression, syntax.offset, "A list in a computed expression holds the points of a :Poly.")
        case .select:
            throw error(Code.invalidExpression, syntax.offset, "A projection with :select gives the points of a :Poly.")
        }
    }

    /// A number or percentage, which functions and powers read through its numeric view: a percentage as its ratio.
    private func numeric(_ syntax: GesSchemaExpressionSyntax, _ node: GesComputedNode) throws {
        if node.type != .number && node.type != .percentage { throw mismatch(syntax, "a number or percentage", node) }
    }

    /// The unit of a number, none for a percentage, which functions read as its ratio.
    private static func numericUnit(_ node: GesComputedNode) -> GesQuantityUnit { node.type == .number ? node.unit : .none }

    /// The functions of GES with the unit rules of the virtual machine, each giving a number: roots take the unit of the root
    /// in the derivation table, trigonometry takes radians as a plain number or degrees, the inverse functions and `atan2`
    /// give radians, rounding keeps the unit, and the others read plain numbers.
    private func function(_ syntax: GesSchemaExpressionSyntax, _ context: Context) throws -> Checked {
        let children = syntax.children
        var arguments: [GesComputedNode] = []
        for child in children {
            let argument = try value(child, context)
            try numeric(child, argument)
            arguments.append(argument)
        }
        let unit = Self.numericUnit(arguments[0])
        switch syntax.name {
        case "sqrt", "cbrt":
            let square = syntax.name == "sqrt"
            guard let root = GesQuantityUnit.power(unit, square ? 0.5 : 1.0 / 3.0) else {
                throw error(Code.unitMismatch, syntax.offset, "A \(Self.describe(arguments[0])) has no \(square ? "square" : "cube") root in the closed unit set.")
            }
            return Self.node(square ? .sqrt : .cbrt, .number, root, arguments)
        case "sin", "cos", "tan":
            if unit != .none && unit != .degree { throw angle(syntax, arguments[0]) }
            let op: GesComputedOp = syntax.name == "sin" ? .sin : syntax.name == "cos" ? .cos : .tan
            return Checked(node: GesComputedNode(op, .number, children: arguments, first: unit == .degree))
        case "rad":
            if unit != .none && unit != .degree { throw angle(syntax, arguments[0]) }
            return Self.node(.rad, .number, .none, arguments)
        case "atan2", "hypot":
            for index in 1..<arguments.count where Self.numericUnit(arguments[index]) != unit {
                throw error(
                    Code.unitMismatch,
                    children[index].offset,
                    "The arguments of \(syntax.name) have one unit, but a \(Self.describe(arguments[index])) meets a \(Self.describe(arguments[0]))."
                )
            }
            return syntax.name == "atan2" ? Self.node(.atan2, .number, .none, arguments) : Self.node(.hypot, .number, unit, arguments)
        case "floor", "ceil", "truncate", "round half even", "round half up", "round half down":
            let op: GesComputedOp
            switch syntax.name {
            case "floor": op = .floor
            case "ceil": op = .ceil
            case "truncate": op = .truncate
            case "round half even": op = .roundHalfEven
            case "round half up": op = .roundHalfUp
            default: op = .roundHalfDown
            }
            return Self.node(op, .number, unit, arguments)
        default:
            if unit != .none { throw error(Code.unitMismatch, syntax.offset, "\(syntax.name) reads a plain number, but this is a \(Self.describe(arguments[0])).") }
            let op: GesComputedOp
            switch syntax.name {
            case "asin": op = .asin
            case "acos": op = .acos
            case "atan": op = .atan
            case "exp": op = .exp
            case "ln": op = .ln
            default: op = .deg
            }
            return Self.node(op, .number, op == .deg ? .degree : .none, arguments)
        }
    }

    private func angle(_ syntax: GesSchemaExpressionSyntax, _ argument: GesComputedNode) -> GesSchemaError {
        error(Code.unitMismatch, syntax.offset, "\(syntax.name) reads an angle in radians as a plain number or in degrees, but this is a \(Self.describe(argument)).")
    }

    /// A value that arithmetic, comparisons and choices read: a number, percentage or Boolean.
    private func value(_ syntax: GesSchemaExpressionSyntax, _ context: Context) throws -> GesComputedNode {
        let node = try check(syntax, context).node
        if node.type == .record || node.type == .list {
            throw error(Code.invalidExpression, syntax.offset, "A \(Self.describe(node)) is read only through its fields, an aggregate or has value.")
        }
        return node
    }

    private func aggregate(_ syntax: GesSchemaExpressionSyntax, _ context: Context) throws -> Checked {
        let children = syntax.children
        let source = try check(children[0], context)
        if source.node.op == .part {
            if syntax.kind != .count || children.count > 1 { throw error(Code.invalidExpression, syntax.offset, "The points of a Poly take only [:count].") }
            return Self.node(.pointCount, .number, .none, [source.node.children[0]])
        }
        if source.node.type != .list { throw error(Code.invalidExpression, children[0].offset, "An aggregate reads a list field.") }
        if source.optional { throw error(Code.invalidExpression, children[0].offset, "An aggregate reads a list that is no optional field and lies in none.") }
        if syntax.kind == .count && children.count == 1 { return Self.node(.count, .number, .none, [source.node]) }
        let element = source.element!
        if element.count != 1 { throw error(Code.invalidExpression, children[0].offset, "A sum and a selector read a list without a union.") }
        let item = try self.element(element[0], children[0].offset)
        if children.count == 1 {
            if item.node.type != .number && item.node.type != .percentage {
                throw error(Code.invalidExpression, children[0].offset, "A sum without a projection reads a list of numbers or percentages.")
            }
            return Self.node(.sum, item.node.type, item.node.unit, [source.node])
        }
        if !context.variable.isEmpty { throw error(Code.invalidExpression, syntax.offset, "A projection does not contain another one.") }
        if Self.isTaken(context, syntax.name) { throw error(Code.duplicateName, syntax.offset, "'\(syntax.name)' already names a field or let; the variable needs another name.") }
        context.variable = syntax.name
        context.element = item
        defer {
            context.variable = ""
            context.element = nil
        }
        let projection = try value(children[1], context)
        if syntax.kind != .sum {
            if projection.type != .boolean { throw mismatch(children[1], "a Boolean condition", projection) }
            if syntax.kind == .count { return Self.node(.count, .number, .none, [source.node, projection]) }
            return Self.node(syntax.kind == .any ? .any : .all, .boolean, .none, [source.node, projection])
        }
        if projection.type != .number && projection.type != .percentage { throw mismatch(children[1], "a number or percentage", projection) }
        return Self.node(.sum, projection.type, projection.unit, [source.node, projection])
    }

    private static func isTaken(_ context: Context, _ name: String) -> Bool {
        context.declaration.findDeclared(name) != nil || context.declaration.indexOfComputed(name).map { $0 < context.earlier } == true || context.current.name == name
            || context.current.lets.contains { $0.name == name }
    }

    /// An element of a list as the projection variable: a record of a schema or a number.
    private func element(_ type: GesResolvedType, _ offset: Int) throws -> Checked {
        let (node, record, element) = Self.typeNode(type, .item, [])
        return Checked(node: node, record: record, element: element)
    }

    private func name(_ syntax: GesSchemaExpressionSyntax, _ context: Context) throws -> Checked {
        let name = syntax.name
        if !context.variable.isEmpty && name == context.variable { return context.element! }
        if let stored = context.declaration.findDeclared(name) { return try reach(stored, .field, [name], syntax.offset) }
        let index = context.declaration.indexOfComputed(name)
        if let index, index < context.earlier {
            let earlier = context.declaration.computed[index]
            context.reads.append((field: earlier, offset: syntax.offset))
            return Self.reach(earlier, .field, [name])
        }
        if index != nil {
            throw error(Code.invalidExpression, syntax.offset, "'\(name)' is computed after '\(context.current.name)'; a computed field reads only fields and the computed fields before it.")
        }
        if let declared = context.current.lets.first(where: { $0.name == name }) {
            return Checked(node: Self.literal(declared.value, declared.unit, declared.kind == .percentage))
        }
        throw missingField(context.declaration, name, Code.unknownName, syntax.offset, "'\(name)' is neither a field nor a let of '\(context.declaration.name)'.")
    }

    private func reach(_ field: GesResolvedField, _ op: GesComputedOp, _ path: [String], _ offset: Int) throws -> Checked {
        if field.alternatives.count != 1 { throw error(Code.invalidExpression, offset, "'\(field.name)' is a union, which a computed field does not read.") }
        let (node, record, element) = Self.typeNode(field.alternatives[0], op, path)
        node.optionalSteps = [field.marker == .optional]
        return Checked(node: node, record: record, element: element, optional: field.marker == .optional)
    }

    private static func reach(_ field: GesResolvedComputed, _ op: GesComputedOp, _ path: [String]) -> Checked {
        let node = GesComputedNode(op, field.type, unit: field.kind == .quantity || field.isSpatial ? field.unit : .none, path: path)
        node.optionalSteps = [field.isOptional]
        node.computed = field
        return Checked(node: node, optional: field.isOptional)
    }

    private static func typeNode(_ type: GesResolvedType, _ op: GesComputedOp, _ path: [String]) -> (GesComputedNode, GesResolvedDeclaration?, [GesResolvedType]?) {
        let result = typeNodeOnly(type, op, path)
        result.0.stored = type
        return result
    }

    private static func typeNodeOnly(_ type: GesResolvedType, _ op: GesComputedOp, _ path: [String]) -> (GesComputedNode, GesResolvedDeclaration?, [GesResolvedType]?) {
        switch type.kind {
        case .number: return (GesComputedNode(op, .number, path: path), nil, nil)
        case .quantity: return (GesComputedNode(op, .number, unit: type.unit, path: path), nil, nil)
        case .percentage: return (GesComputedNode(op, .percentage, path: path), nil, nil)
        case .boolean: return (GesComputedNode(op, .boolean, path: path), nil, nil)
        case .vector, .point, .box, .disc, .poly: return (GesComputedNode(op, GesResolvedComputed.spatial(type.kind)!, unit: type.unit, path: path), nil, nil)
        case .list where type.element != nil: return (GesComputedNode(op, .list, path: path), nil, type.element)
        case .reference where type.reference?.kind == .schema: return (GesComputedNode(op, .record, path: path), type.reference, nil)
        case .tag where type.tags != nil:
            let node = GesComputedNode(op, .tag, path: path)
            node.tags = type.tags
            return (node, nil, nil)
        case .handle where type.handle != nil:
            let node = GesComputedNode(op, .handle, path: path)
            node.handle = type.handle
            return (node, nil, nil)
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration:
            let node = GesComputedNode(op, temporal(type.kind), path: path)
            node.form = type.durationForm
            return (node, nil, nil)
        // Text, open tags and other types are not read; only has value may name them, and it rejects them.
        default: return (GesComputedNode(op, .record, path: path), nil, nil)
        }
    }

    private static func literal(_ value: GesSchemaDecimal, _ unit: GesQuantityUnit, _ percent: Bool) -> GesComputedNode {
        let number = Double("\(value.significand)e\(value.exponent)")!
        let literal: GesComputedLiteral
        if percent {
            literal = .of(percentage: number)
        } else if let integer = exact(value) {
            literal = .of(integer: integer)
        } else {
            literal = .of(float: number)
        }
        return GesComputedNode(.literal, percent ? .percentage : .number, unit: percent ? .none : unit, literal: literal, decimal: value)
    }

    /// A whole decimal within Int64, which a literal keeps exactly.
    @_spi(Syntax) public static func exact(_ value: GesSchemaDecimal) -> Int64? {
        if value.exponent < 0 { return nil }
        var result = value.significand
        for _ in 0..<value.exponent {
            let (next, overflow) = result.multipliedReportingOverflow(by: 10)
            if overflow { return nil }
            result = next
        }
        return result
    }

    private func binary(_ syntax: GesSchemaExpressionSyntax, _ left: GesComputedNode, _ right: GesComputedNode) throws -> Checked {
        let a = left.unit
        let b = right.unit
        let numeric = { (node: GesComputedNode) in node.type == .number || node.type == .percentage }
        if left.type.isSpatial || right.type.isSpatial { return try spatialBinary(syntax, left, right) }
        switch syntax.binary {
        case .add, .subtract:
            if left.type == .number && right.type == .number && a != b { throw units(syntax, left, right) }
            if left.type == .number && right.type == .percentage && !a.acceptsPercentage { throw error(Code.unitMismatch, syntax.offset, "A percentage does not scale a decibel level.") }
            if !((left.type == .number && numeric(right)) || (left.type == .percentage && right.type == .percentage)) {
                throw error(
                    Code.invalidExpression,
                    syntax.offset,
                    "\(Self.describe(left)) \(GesSchemaExpressionText.symbol(syntax.binary)) \(Self.describe(right)) has no value; a percentage stands right of a number or beside another percentage."
                )
            }
            return Self.flags(syntax.binary == .add ? .add : .subtract, left.type, a, left, right, a == b, a.acceptsPercentage, false)
        case .multiply:
            let product = Self.productUnit(a, b)
            if left.type == .number && right.type == .number && product == nil { throw units(syntax, left, right) }
            if (left.type == .number && right.type == .percentage && !a.acceptsPercentage) || (left.type == .percentage && right.type == .number && !b.acceptsPercentage) {
                throw error(Code.unitMismatch, syntax.offset, "A percentage does not scale a decibel level.")
            }
            if !numeric(left) || !numeric(right) { throw error(Code.invalidExpression, syntax.offset, "\(Self.describe(left)) * \(Self.describe(right)) has no value.") }
            let type: GesComputedType = left.type == .percentage && right.type == .percentage ? .percentage : .number
            let unit = left.type == .percentage ? b : right.type == .percentage ? a : product!
            return Self.flags(.multiply, type, unit, left, right, product != nil, a.acceptsPercentage, b.acceptsPercentage)
        case .divide:
            let quotient = Self.quotientUnit(a, b)
            if left.type == .number && right.type == .number && quotient == nil { throw units(syntax, left, right) }
            if left.type == .percentage && right.type == .number && b != .none { throw units(syntax, left, right) }
            if left.type == .number && right.type == .percentage && !a.acceptsPercentage { throw error(Code.unitMismatch, syntax.offset, "A percentage does not scale a decibel level.") }
            if !numeric(left) || !numeric(right) { throw error(Code.invalidExpression, syntax.offset, "\(Self.describe(left)) / \(Self.describe(right)) has no value.") }
            let type: GesComputedType = left.type == .percentage && right.type == .number ? .percentage : .number
            let unit = left.type == .percentage ? GesQuantityUnit.none : right.type == .percentage ? a : quotient!
            return Self.flags(.divide, type, unit, left, right, quotient != nil, a.acceptsPercentage, b == .none)
        case .power:
            // A quantity takes the unit of its power from the derivation table, which needs the exponent at binding.
            try self.numeric(syntax.children[0], left)
            try self.numeric(syntax.children[1], right)
            if right.type == .number && b != .none {
                throw error(Code.unitMismatch, syntax.children[1].offset, "An exponent has no unit, but this one is a \(Self.describe(right)).")
            }
            var unit = GesQuantityUnit.none
            if left.type == .number && a != .none {
                if right.op != .literal {
                    throw error(Code.unitMismatch, syntax.children[1].offset, "The power of a \(Self.describe(left)) takes a literal exponent, which gives the unit of the result.")
                }
                guard let powered = GesQuantityUnit.power(a, right.literal.numeric) else {
                    throw error(Code.unitMismatch, syntax.offset, "A \(Self.describe(left)) to the power \(right.decimal.canonical) has no unit of the closed unit set.")
                }
                unit = powered
            }
            return Self.node(.power, .number, unit, [left, right])
        case .and, .or:
            if left.type != .boolean { throw mismatch(syntax.children[0], "a Boolean", left) }
            if right.type != .boolean { throw mismatch(syntax.children[1], "a Boolean", right) }
            return Self.node(syntax.binary == .and ? .and : .or, .boolean, .none, [left, right])
        default:
            let equality = syntax.binary == .equal || syntax.binary == .notEqual
            if Self.isCompared(left.type) || Self.isCompared(right.type) { return try identity(syntax, left, right, equality) }
            if left.type.isTemporal || right.type.isTemporal { return try temporalComparison(syntax, left, right, equality) }
            if left.type == .boolean && !equality { throw mismatch(syntax.children[0], "a number or percentage", left) }
            if left.type == .number && right.type == .number && a != b { throw units(syntax, left, right) }
            if !Self.sameType(left, right) { throw different(syntax.children[1], left, right) }
            let op: GesComputedOp
            switch syntax.binary {
            case .less: op = .less
            case .lessOrEqual: op = .lessOrEqual
            case .greater: op = .greater
            case .greaterOrEqual: op = .greaterOrEqual
            case .equal: op = .equal
            default: op = .notEqual
            }
            return Self.flags(op, .boolean, .none, left, right, true, false, false)
        }
    }

    /// A meta member of a handle (specs/Network.md#visibility-rules): `@root` of a type with a root, a handle of the root type,
    /// and `@id` of a type with an id of its own and `@part` of a type with a part where they are Numbers, since no expression
    /// reads a Text. It reads the identity alone, so it gives nothing only where the handle is absent.
    private func meta(_ syntax: GesSchemaExpressionSyntax, _ target: GesComputedNode, _ context: Context) throws -> Checked {
        if context.visibility == nil { throw error(Code.invalidExpression, syntax.offset, "A visibility rule alone reads the meta member @\(syntax.name) of a handle.") }
        if target.type != .handle { throw error(Code.invalidExpression, syntax.offset, "@\(syntax.name) reads a handle, but this is a \(Self.describe(target)).") }
        let handle = target.handle!
        if handle.isRootBroken || handle.isIdBroken && (syntax.name == "id" || syntax.name == "part") { throw GesSchemaHidden() }
        switch syntax.name {
        case "root":
            guard let root = handle.root else { throw error(Code.invalidExpression, syntax.offset, "'@\(handle.name)' has no root.") }
            let node = GesComputedNode(.meta, .handle, children: [target], path: ["root"])
            node.handle = root
            return Checked(node: node)
        case "id", "part":
            if syntax.name == "id" ? handle.root != nil : !handle.hasPart {
                throw error(
                    Code.invalidExpression,
                    syntax.offset,
                    syntax.name == "id" ? "'@\(handle.name)' has no id of its own; read that of its root, as @root.@id." : "'@\(handle.name)' has no part."
                )
            }
            if handle.id.kind != .number {
                throw error(Code.invalidExpression, syntax.offset, "The \(syntax.name) of '@\(handle.name)' is a Text, which a rule does not read; compare handles instead.")
            }
            return Checked(node: GesComputedNode(.meta, .number, children: [target], path: [syntax.name]))
        default:
            throw error(Code.invalidExpression, syntax.offset, "A visibility rule reads the meta members @root, @id and @part, not @\(syntax.name).")
        }
    }

    /// `=` and `<>` of tags or handles (specs/Schemas.md#computed-fields): tags of closed sets that share a member, a literal of
    /// the other side's set or two literals, and handles of one type, whose identity they compare. A comparison that can never
    /// be true, another operator and a mix of kinds have no use and are rejected, although a script would give a value.
    private func identity(_ syntax: GesSchemaExpressionSyntax, _ left: GesComputedNode, _ right: GesComputedNode, _ equality: Bool) throws -> Checked {
        if !equality {
            throw error(
                Code.invalidExpression,
                syntax.offset,
                "\(Self.describe(left)) \(GesSchemaExpressionText.symbol(syntax.binary)) \(Self.describe(right)) has no value; tags and handles take only = and <>."
            )
        }
        if left.type != right.type || (left.type == .handle && left.handle!.name != right.handle!.name) { throw different(syntax.children[1], left, right) }
        if left.type == .tag {
            let never: Bool
            if let a = left.tags, let b = right.tags {
                never = !a.contains { b.contains($0) }
            } else if let set = left.tags {
                never = !set.contains(right.literal.tagName)
            } else if let other = right.tags {
                never = !other.contains(left.literal.tagName)
            } else {
                never = false
            }
            if never {
                throw error(
                    Code.invalidExpression,
                    syntax.offset,
                    left.tags != nil && right.tags != nil
                        ? "The tag sets share no tag, so the comparison is never true."
                        : "#\((left.tags == nil ? left : right).literal.tagName) is no tag of the other side's set, so the comparison is never true."
                )
            }
        }
        return Self.flags(syntax.binary == .equal ? .equal : .notEqual, .boolean, .none, left, right, true, false, false)
    }

    private static func isCompared(_ type: GesComputedType) -> Bool { type == .tag || type == .handle }

    /// The computed type of a date and time schema type.
    private static func temporal(_ kind: GesSchemaTypeKind) -> GesComputedType {
        switch kind {
        case .instant: .instant
        case .dateTime: .dateTime
        case .date: .date
        case .time: .time
        case .yearWeek: .yearWeek
        case .yearMonth: .yearMonth
        default: .duration
        }
    }

    /// A comparison of two date and time values of one type (specs/Schemas.md#computed-date-and-time): `=` and `<>` of any, and
    /// the order of all but Durations, which compare only where both are exact, since the virtual machine orders two Durations
    /// only where at most one part of both is not zero. Arithmetic on them waits for a later step.
    private func temporalComparison(_ syntax: GesSchemaExpressionSyntax, _ left: GesComputedNode, _ right: GesComputedNode, _ equality: Bool) throws -> Checked {
        if left.type != right.type { throw different(syntax.children[1], left, right) }
        if !equality && left.type == .duration && (left.form != .exact || right.form != .exact) {
            throw error(Code.invalidExpression, syntax.offset, "Two Durations compare in order only where both are exact; months and days have no fixed length.")
        }
        let op: GesComputedOp
        switch syntax.binary {
        case .less: op = .less
        case .lessOrEqual: op = .lessOrEqual
        case .greater: op = .greater
        case .greaterOrEqual: op = .greaterOrEqual
        case .equal: op = .equal
        default: op = .notEqual
        }
        return Self.flags(op, .boolean, .none, left, right, true, false, false)
    }

    /// A numeric part of a date and time value, a whole number without a unit; the parts that give a date, a time or a text are
    /// not read.
    private func temporalPart(_ syntax: GesSchemaExpressionSyntax, _ target: GesComputedNode) throws -> Checked {
        let name = syntax.name
        if GesSchemaTemporal.partRange(target.type, name) == nil {
            let parts = GesSchemaTemporal.parts(target.type).map(\.name).joined(separator: ", ")
            if name == "iso" || (name == "date" || name == "time") && target.type == .dateTime
                || (name == "start" || name == "end") && (target.type == .yearWeek || target.type == .yearMonth)
            {
                throw error(Code.invalidExpression, syntax.offset, "'\(name)' of a \(Self.describe(target)) is no number, which a computed field reads; it reads \(parts).")
            }
            throw error(Code.unknownName, syntax.offset, "'\(name)' is no part of a \(Self.describe(target)); it has \(parts).")
        }
        return Checked(node: GesComputedNode(.part, .number, children: [target], path: [name]))
    }

    /// Tags and handles are read only by `=`, `<>` and `has value`, not by a choice or a fallback.
    private func compared(_ syntax: GesSchemaExpressionSyntax, _ node: GesComputedNode) throws {
        if Self.isCompared(node.type) { throw error(Code.invalidExpression, syntax.offset, "A \(Self.describe(node)) is read only by =, <> and has value.") }
    }

    /// The arithmetic of vectors and points as the virtual machine has it: vectors add and subtract, a point moves by a vector,
    /// two points subtract to a vector, and a vector scales by a number, with the product or quotient unit, or a percentage.
    private func spatialBinary(_ syntax: GesSchemaExpressionSyntax, _ left: GesComputedNode, _ right: GesComputedNode) throws -> Checked {
        let spelled = "\(Self.describe(left)) \(GesSchemaExpressionText.symbol(syntax.binary)) \(Self.describe(right)) has no value"
        switch syntax.binary {
        case .add, .subtract:
            let subtract = syntax.binary == .subtract
            let result: GesComputedType?
            switch (left.type, right.type) {
            case (.vector, .vector): result = .vector
            case (.point, .vector): result = .point
            case (.point, .point) where subtract: result = .vector
            default: result = nil
            }
            guard let result else {
                throw error(
                    Code.invalidExpression,
                    syntax.offset,
                    "\(spelled); vectors add and subtract, a point moves by a vector and two points subtract to a vector."
                )
            }
            if left.unit != right.unit { throw units(syntax, left, right) }
            return Self.node(subtract ? .subtract : .add, result, left.unit, [left, right])
        case .multiply, .divide:
            let divide = syntax.binary == .divide
            let scaled = left.type == .vector ? left : right
            let scalar = left.type == .vector ? right : left
            if scaled.type != .vector || (scalar.type != .number && scalar.type != .percentage) || (divide && left.type != .vector) {
                throw error(Code.invalidExpression, syntax.offset, "\(spelled); a vector scales by a number or percentage, and a point does not scale.")
            }
            let unit: GesQuantityUnit
            if scalar.type == .percentage {
                if !scaled.unit.acceptsPercentage { throw error(Code.unitMismatch, syntax.offset, "A percentage does not scale a decibel level.") }
                unit = scaled.unit
            } else {
                let derived =
                    divide
                    ? Self.quotientUnit(scaled.unit, scalar.unit) : left.type == .vector ? Self.productUnit(scaled.unit, scalar.unit) : Self.productUnit(scalar.unit, scaled.unit)
                guard let derived else { throw units(syntax, left, right) }
                unit = derived
            }
            return Self.node(divide ? .divide : .multiply, .vector, unit, [left, right])
        default:
            throw error(Code.invalidExpression, syntax.offset, "\(spelled); spatial values are not compared.")
        }
    }

    /// A part of a spatial value: an axis of a vector or point, the corners, centre and size of a box, the centre and radius
    /// of a disc, or the points of a polygon, which only [:count] reads.
    private func part(_ syntax: GesSchemaExpressionSyntax, _ target: GesComputedNode) throws -> Checked {
        let name = syntax.name
        let type: GesComputedType
        switch (target.type, name) {
        case (.vector, "x"), (.vector, "y"), (.vector, "z"), (.point, "x"), (.point, "y"), (.point, "z"): type = .number
        case (.box, "lower"), (.box, "upper"), (.box, "center"): type = .point
        case (.box, "size"): type = .vector
        case (.disc, "center"): type = .point
        case (.disc, "radius"): type = .number
        case (.poly, "points"): type = .list
        default:
            let parts: String
            switch target.type {
            case .box: parts = "a Box has lower, upper, center and size."
            case .disc: parts = "a Disc has center and radius."
            case .poly: parts = "a Poly has points."
            default: parts = "it has x, y and z."
            }
            throw error(Code.unknownName, syntax.offset, "'\(name)' is no part of a \(Self.describe(target)); " + parts)
        }
        return Checked(node: GesComputedNode(.part, type, unit: target.unit, children: [target], path: [name]))
    }

    /// A spatial value built with the constructor of its type, as a script record builds it.
    private func construct(_ syntax: GesSchemaExpressionSyntax, _ context: Context) throws -> Checked {
        let children = syntax.children
        let labels = syntax.labels.joined(separator: ",")
        switch syntax.name {
        case "Vector", "Point":
            let axes = ["x", "y", "z"]
            var start = 0
            if !children.isEmpty && !syntax.labels[0].isEmpty {
                start = axes.firstIndex(of: syntax.labels[0]) ?? -1
                for index in 0..<children.count where start < 0 || start + index >= 3 || syntax.labels[index] != axes[start + index] {
                    throw error(
                        Code.invalidExpression,
                        children[index].offset,
                        "The components of :\(syntax.name) are labeled as a run of x, y and z without gaps, or all positional."
                    )
                }
            } else {
                for index in 0..<children.count where !syntax.labels[index].isEmpty {
                    throw error(Code.invalidExpression, children[index].offset, "The components of :\(syntax.name) are all labeled or all positional.")
                }
                if children.count == 1 || children.count > 3 {
                    throw error(Code.invalidExpression, syntax.offset, ":\(syntax.name) takes two or three positional components.")
                }
            }
            var components: [GesComputedNode?] = [nil, nil, nil]
            var unit: GesQuantityUnit?
            for index in 0..<children.count {
                let component = try value(children[index], context)
                if component.type != .number { throw mismatch(children[index], "a number", component) }
                if let first = unit, component.unit != first {
                    throw error(
                        Code.unitMismatch,
                        children[index].offset,
                        "The components of :\(syntax.name) have one unit, but a \(Self.describe(component)) meets a \(Self.describe(components[start]!))."
                    )
                }
                unit = component.unit
                components[start + index] = component
            }
            let resolved = unit ?? GesQuantityUnit.none
            let parts = components.map { $0 ?? Self.zero(resolved) }
            let point = syntax.name == "Point"
            return Self.node(point ? .point : .vector, point ? .point : .vector, resolved, parts)
        case "Box" where labels == "lower,upper" || labels == "center,size":
            let around = labels == "center,size"
            let first = try value(children[0], context)
            let second = try value(children[1], context)
            if first.type != .point { throw mismatch(children[0], "a Point", first) }
            if second.type != (around ? .vector : .point) { throw mismatch(children[1], around ? "a Vector" : "a Point", second) }
            if first.unit != second.unit {
                throw error(Code.unitMismatch, children[1].offset, "The parts of a :Box have one unit, but a \(Self.describe(second)) meets a \(Self.describe(first)).")
            }
            return Self.node(around ? .boxAround : .box, .box, first.unit, [first, second])
        case "Disc" where labels == "center,radius" || labels == "radius":
            let radius = try value(children[children.count - 1], context)
            if radius.type != .number { throw mismatch(children[children.count - 1], "a number", radius) }
            if children.count == 1 { return Self.node(.discAround, .disc, radius.unit, [radius]) }
            let center = try value(children[0], context)
            if center.type != .point { throw mismatch(children[0], "a Point", center) }
            if center.unit != radius.unit {
                throw error(
                    Code.unitMismatch,
                    children[1].offset,
                    "The centre and radius of a :Disc have one unit, but a \(Self.describe(radius)) meets a \(Self.describe(center))."
                )
            }
            return Self.node(.disc, .disc, center.unit, [center, radius])
        case "Poly" where labels == "points":
            return try poly(children[0], context)
        default:
            let message: String
            switch syntax.name {
            case "Box": message = ":Box takes lower: and upper:, or center: and size:."
            case "Disc": message = ":Disc takes center: and radius:, or radius:."
            default: message = ":Poly takes points:."
            }
            throw error(Code.invalidExpression, syntax.offset, message)
        }
    }

    /// The points of a :Poly: a list of point expressions, a list field of Points, or a projection of a list field to Points.
    private func poly(_ syntax: GesSchemaExpressionSyntax, _ context: Context) throws -> Checked {
        if syntax.kind == .list {
            var points: [GesComputedNode] = []
            for child in syntax.children {
                let point = try value(child, context)
                if point.type != .point { throw mismatch(child, "a Point", point) }
                if let first = points.first, point.unit != first.unit {
                    throw error(Code.unitMismatch, child.offset, "The points of a :Poly have one unit, but a \(Self.describe(point)) meets a \(Self.describe(first)).")
                }
                points.append(point)
            }
            return Self.node(.poly, .poly, points[0].unit, points)
        }
        let select = syntax.kind == .select
        let sourceSyntax = select ? syntax.children[0] : syntax
        let source = try check(sourceSyntax, context)
        guard source.node.type == .list, let elements = source.element else {
            throw error(
                Code.invalidExpression,
                sourceSyntax.offset,
                "The points of a :Poly are a list of points, a list field of Points or a projection of a list field with :select."
            )
        }
        if source.optional { throw error(Code.invalidExpression, sourceSyntax.offset, "The points of a :Poly read a list that is no optional field and lies in none.") }
        if elements.count != 1 { throw error(Code.invalidExpression, sourceSyntax.offset, "The points of a :Poly read a list without a union.") }
        let item = try element(elements[0], sourceSyntax.offset)
        if !select {
            if item.node.type != .point {
                throw error(
                    Code.invalidExpression,
                    sourceSyntax.offset,
                    "A list field gives the points of a :Poly when it holds Points; project other elements with :select."
                )
            }
            return Self.node(.polyOf, .poly, item.node.unit, [source.node])
        }
        if !context.variable.isEmpty { throw error(Code.invalidExpression, syntax.offset, "A projection does not contain another one.") }
        if Self.isTaken(context, syntax.name) { throw error(Code.duplicateName, syntax.offset, "'\(syntax.name)' already names a field or let; the variable needs another name.") }
        context.variable = syntax.name
        context.element = item
        defer {
            context.variable = ""
            context.element = nil
        }
        let projection = try value(syntax.children[1], context)
        if projection.type != .point { throw mismatch(syntax.children[1], "a Point", projection) }
        return Self.node(.polyOf, .poly, projection.unit, [source.node, projection])
    }

    /// The zero of an omitted component, in the unit of the others.
    private static func zero(_ unit: GesQuantityUnit) -> GesComputedNode {
        GesComputedNode(.literal, .number, unit: unit, literal: .of(integer: 0), decimal: GesSchemaDecimal(0, 0))
    }

    private static func productUnit(_ a: GesQuantityUnit, _ b: GesQuantityUnit) -> GesQuantityUnit? {
        a == .none ? b : b == .none ? a : GesQuantityUnit.product(a, b)
    }

    private static func quotientUnit(_ a: GesQuantityUnit, _ b: GesQuantityUnit) -> GesQuantityUnit? {
        b == .none ? a : a == b ? GesQuantityUnit.none : GesQuantityUnit.quotient(a, b)
    }

    private static func sameType(_ a: GesComputedNode, _ b: GesComputedNode) -> Bool { a.type == b.type && a.unit == b.unit }

    private static func node(_ op: GesComputedOp, _ type: GesComputedType, _ unit: GesQuantityUnit, _ children: [GesComputedNode]) -> Checked {
        Checked(node: GesComputedNode(op, type, unit: unit, children: children))
    }

    private static func flags(
        _ op: GesComputedOp,
        _ type: GesComputedType,
        _ unit: GesQuantityUnit,
        _ left: GesComputedNode,
        _ right: GesComputedNode,
        _ first: Bool,
        _ second: Bool,
        _ third: Bool
    ) -> Checked {
        Checked(node: GesComputedNode(op, type, unit: unit, children: [left, right], first: first, second: second, third: third))
    }

    private func mismatch(_ syntax: GesSchemaExpressionSyntax, _ expected: String, _ found: GesComputedNode) -> GesSchemaError {
        error(Code.invalidExpression, syntax.offset, "Expected \(expected), found a \(Self.describe(found)).")
    }

    private func different(_ syntax: GesSchemaExpressionSyntax, _ first: GesComputedNode, _ other: GesComputedNode) -> GesSchemaError {
        let code = first.type == .number && other.type == .number ? Code.unitMismatch : Code.invalidExpression
        return error(code, syntax.offset, "A \(Self.describe(other)) meets a \(Self.describe(first)).")
    }

    private func units(_ syntax: GesSchemaExpressionSyntax, _ left: GesComputedNode, _ right: GesComputedNode) -> GesSchemaError {
        error(Code.unitMismatch, syntax.offset, "\(Self.describe(left)) \(GesSchemaExpressionText.symbol(syntax.binary)) \(Self.describe(right)) has no unit of the closed unit set.")
    }
}
