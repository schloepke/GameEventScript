// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Prints schema source in the recommended layout. Literals keep their spelling; comments and layout are dropped.
@_spi(Syntax) public enum GesSchemaFormatter {
    @_spi(Syntax) public static func print(_ source: GesSchemaSourceSyntax) -> String {
        var output = ""
        var previous: GesSchemaDeclarationKind?
        for declaration in source.declarations {
            let simple = declaration.kind == .constant || declaration.kind == .parameter || declaration.kind == .tagSet || declaration.kind == .union
            if let last = previous, !(simple && last == declaration.kind) { output += "\n" }
            previous = declaration.kind
            role("wire", declaration.wireGroup, &output)
            role("model", declaration.modelGroup, &output)
            switch declaration.kind {
            case .constant: output += (declaration.isShared ? "shared " : "") + "constant $\(declaration.name) be \(declaration.value!.text)\n"
            case .parameter:
                output += "parameter \(declaration.name): "
                type(declaration.type!, &output, "")
                output += "\n"
            case .schema:
                if declaration.isAbstract { output += "abstract " }
                if declaration.isPacked { output += declaration.packedWidth > 0 ? "packed(\(declaration.packedWidth)) " : "packed " }
                output += "schema :\(declaration.name) as {\n"
                for declared in declaration.lets { output += "  let \(declared.name) be \(value(declared.value))\n" }
                // Fields, computed fields and withs in their written order.
                var withIndex = 0
                var fieldIndex = 0
                var computedIndex = 0
                while true {
                    let with = withIndex < declaration.withs.count ? declaration.withs[withIndex].sequence : Int.max
                    let stored = fieldIndex < declaration.fields.count ? declaration.fields[fieldIndex].sequence : Int.max
                    let computed = computedIndex < declaration.computed.count ? declaration.computed[computedIndex].sequence : Int.max
                    if with == Int.max && stored == Int.max && computed == Int.max { break }
                    if with < stored && with < computed {
                        let entry = declaration.withs[withIndex]
                        withIndex += 1
                        output += "  with :\(entry.name)"
                        if entry.allOptional { output += " all optional" }
                        if !entry.without.isEmpty { output += " without (\(entry.without.joined(separator: ", ")))" }
                        output += "\n"
                        continue
                    }
                    output += "  "
                    if stored < computed {
                        field(declaration.fields[fieldIndex], &output, "  ")
                        fieldIndex += 1
                    } else {
                        field(declaration.computed[computedIndex], &output, "  ")
                        computedIndex += 1
                    }
                    output += "\n"
                }
                output += "}\n"
            case .message:
                output += "message \(declaration.name)("
                for (index, item) in declaration.fields.enumerated() {
                    if index > 0 { output += ", " }
                    field(item, &output, "")
                }
                output += ")"
                if !declaration.tags.isEmpty {
                    output += " tags "
                    tags(declaration.tags, &output)
                }
                output += "\n"
            case .messages:
                output += "messages \(declaration.name)"
                if !declaration.fields.isEmpty {
                    output += "("
                    for (index, item) in declaration.fields.enumerated() {
                        if index > 0 { output += ", " }
                        field(item, &output, "")
                    }
                    output += ")"
                }
                output += " as (\(declaration.members.joined(separator: ", ")))\n"
            case .tagSet:
                output += "tags :\(declaration.name) as "
                tags(declaration.tags, &output)
                output += "\n"
            case .union:
                // Like a schema field's union: on one line while it fits, else each further alternative on a line of its own.
                let head = "type :\(declaration.name) as "
                var inline = head
                union(declaration.union, &inline, "")
                if !inline.unicodeScalars.contains("\n") && inline.unicodeScalars.count <= lineWidth {
                    output += inline
                } else {
                    output += head
                    union(declaration.union, &output, "", broken: true)
                }
                output += "\n"
            case .network:
                output += "network :\(declaration.name) as {\n"
                for party in declaration.parties {
                    output += "  party \(party.name): "
                    type(party.type, &output, "  ")
                    output += "\n"
                }
                for route in declaration.routes {
                    if route.subscribes {
                        output += "  \(route.server ? "server" : "client") subscribes @\(route.root)"
                        if !route.projection.isEmpty { output += "(:\(route.projection))" }
                        output += "\n"
                        continue
                    }
                    if route.owns {
                        output += "  \(route.server ? "server" : "client") owns @\(route.root)"
                        if route.block {
                            output += " {\n"
                            for line in route.lines {
                                output += "   "
                                ownsLine(line, &output)
                                output += "\n"
                            }
                            output += "  }"
                        } else {
                            ownsLine(route.lines[0], &output)
                        }
                        output += "\n"
                        continue
                    }
                    output += "  \(route.server ? "server" : "client") \(route.publishes ? "publishes" : "sends") \(route.isMessage ? "" : ":")\(route.root) "
                    switch route.routeClass {
                    case .reliable: output += "reliable"
                    case .latest: output += "latest"
                    case .bulk: output += "bulk"
                    }
                    if let rate = route.rate { output += " at most every \(value(rate))" }
                    output += "\n"
                }
                output += "}\n"
            case .projection:
                output += "projection :\(declaration.name) of :\(declaration.state)"
                if !declaration.takesAll {
                    output += " as {\n"
                    for taken in declaration.taken {
                        output += "  " + taken.name
                        if taken.path.count != 1 || taken.path[0] != taken.name { output += ": " + taken.path.joined(separator: ".") }
                        output += "\n"
                    }
                    output += "}"
                }
                if let filter = declaration.filter {
                    output += " where "
                    expression(filter, 0, &output)
                }
                output += "\n"
            case .handle:
                output += "handle @\(declaration.name)"
                if !declaration.state.isEmpty { output += " of :\(declaration.state)" }
                switch declaration.form {
                case .attached: output += " attached to @\(declaration.root)"
                case .keyed: output += " keyed by @\(declaration.root)"
                case .plain: break
                }
                if let key = declaration.id {
                    output += declaration.form == .plain ? " with id " : " with part "
                    type(key, &output, "")
                }
                switch declaration.version {
                case .gesHash: output += " versioned by hash(#ges)"
                case .sha1: output += " versioned by hash(#sha1)"
                case .sha256: output += " versioned by hash(#sha256)"
                case .revision:
                    output += " versioned by revision"
                    if let upper = declaration.revision!.constraints.upper { output += " max " + value(upper) }
                case .none: break
                }
                if declaration.conflicts == .keep {
                    output += " conflicts keep"
                    if declaration.maxConflicts > 0 { output += " max \(declaration.maxConflicts)" }
                } else if declaration.conflictsOffset > 0 {
                    output += " conflicts reject"
                }
                if declaration.withoutOverwrite { output += " without overwrite" }
                if declaration.onRemoveOffset > 0 {
                    switch declaration.onRemove {
                    case .keep: output += " on remove keep"
                    case .cascade: output += " on remove cascade"
                    case .restrict: output += " on remove restrict"
                    }
                }
                output += "\n"
            }
        }
        return output
    }

    /// A view or attached type of an `owns` route with its clauses, each part after a space.
    private static func ownsLine(_ line: GesSchemaOwnsLineSyntax, _ output: inout String) {
        if line.attached { output += " attached" } else if !line.handle.isEmpty || !line.projection.isEmpty { output += " as" }
        if !line.handle.isEmpty { output += " @\(line.handle)" }
        if !line.projection.isEmpty { output += " :\(line.projection)" }
        if line.sendingState { output += " sending state" }
        if !line.changesFrom.isEmpty { output += " accepting changes from \(line.changesFrom)" }
        if let rule = line.changeRule {
            output += " where "
            expression(rule, 0, &output)
        }
        if let rule = line.visibility {
            output += " visible where "
            expression(rule, 0, &output)
        }
    }

    /// The source spelling of an expression on one line.
    @_spi(Syntax) public static func expression(_ expression: GesSchemaExpressionSyntax) -> String {
        var output = ""
        self.expression(expression, 0, &output)
        return output
    }

    // The operand of a unary function or abs: one that needs no parentheses of its own but starts with `(` would read as the
    // function's parenthesized operand and leave the rest outside it, so it takes parentheses.
    private static func operand(_ node: GesSchemaExpressionSyntax, _ output: inout String) {
        var text = ""
        expression(node, 8, &text)
        output += level(node) >= 8 && text.hasPrefix("(") ? "(" + text + ")" : text
    }

    /// Prints an expression with the parentheses its precedence needs: 0 choice, 1 default, 2 or, 3 and, 4 equality,
    /// 5 relation, 6 addition, 7 multiplication, 8 unary, 9 power, 10 postfix and primary. A name that GES reserves is written in
    /// backticks.
    private static func expression(_ node: GesSchemaExpressionSyntax, _ minimum: Int, _ output: inout String) {
        let level = level(node)
        if level < minimum { output += "(" }
        let children = node.children
        switch node.kind {
        case .literal: output += node.literal!.text
        case .boolean: output += node.boolean ? "true" : "false"
        case .constant: output += "$" + node.name
        case .tag: output += "#" + node.name
        // A field named self or party is quoted where the bare word reads the entry or the party.
        case .name: output += node.name == "self" || node.name == "party" ? "`" + node.name + "`" : quoted(node.name)
        case .`self`: output += "self"
        case .party: output += "party." + quoted(node.name)
        case .member:
            expression(children[0], 10, &output)
            output += "." + quoted(node.name)
        case .meta:
            expression(children[0], 10, &output)
            output += ".@" + node.name
        case .function where node.name == "atan2" || node.name == "hypot":
            output += node.name + "("
            for (index, child) in children.enumerated() {
                if index > 0 { output += ", " }
                expression(child, 0, &output)
            }
            output += ")"
        case .function:
            output += node.name + " "
            operand(children[0], &output)
        case .binary where node.binary == .power:
            // The base takes no power of its own and the exponent is unary, so powers associate to the right.
            expression(children[0], 10, &output)
            output += " ^ "
            expression(children[1], 8, &output)
        case .negate:
            output += "-"
            expression(children[0], 8, &output)
        case .not:
            output += "not "
            expression(children[0], 8, &output)
        case .abs:
            output += "abs "
            operand(children[0], &output)
        case .binary:
            expression(children[0], level, &output)
            output += " \(symbol(node.binary)) "
            expression(children[1], level + 1, &output)
        case .choice:
            for index in stride(from: 0, to: children.count - 1, by: 2) {
                expression(children[index], 1, &output)
                output += " when "
                expression(children[index + 1], 1, &output)
                output += ", "
            }
            output += "otherwise "
            expression(children[children.count - 1], 1, &output)
        case .min, .max:
            output += node.kind == .min ? "min of " : "max of "
            for (index, child) in children.enumerated() {
                if index > 0 { output += " and " }
                expression(child, 6, &output)
            }
        case .clamp:
            output += "clamp "
            expression(children[0], 6, &output)
            output += " between "
            expression(children[1], 6, &output)
            output += " and "
            expression(children[2], 6, &output)
        case .default:
            expression(children[0], 1, &output)
            output += " default "
            expression(children[1], 2, &output)
        case .hasValue:
            expression(children[0], 6, &output)
            output += " has value"
        case .count:
            expression(children[0], 10, &output)
            output += "[:count]"
        case .construct:
            output += ":" + node.name + "("
            for (index, child) in children.enumerated() {
                if index > 0 { output += ", " }
                if !node.labels[index].isEmpty { output += node.labels[index] + ": " }
                expression(child, 0, &output)
            }
            output += ")"
        case .list:
            output += "["
            for (index, child) in children.enumerated() {
                if index > 0 { output += ", " }
                expression(child, 0, &output)
            }
            output += "]"
        case .sum, .select:
            expression(children[0], 10, &output)
            output += node.kind == .select ? "[:select" : "[:sum"
            if children.count > 1 {
                output += " \(node.name) => "
                expression(children[1], 0, &output)
            }
            output += "]"
        }
        if level < minimum { output += ")" }
    }

    private static func level(_ node: GesSchemaExpressionSyntax) -> Int {
        switch node.kind {
        case .choice: return 0
        case .default: return 1
        case .hasValue: return 5
        case .negate, .not, .abs: return 8
        case .function: return node.name == "atan2" || node.name == "hypot" ? 10 : 8
        case .binary:
            switch node.binary {
            case .or: return 2
            case .and: return 3
            case .equal, .notEqual: return 4
            case .add, .subtract: return 6
            case .multiply, .divide: return 7
            case .power: return 9
            default: return 5
            }
        default: return 10
        }
    }

    private static func quoted(_ name: String) -> String { GesSchemaSourceReader.isPlainName(name) ? name : "`" + name + "`" }

    /// The spelling of a binary operator.
    @_spi(Syntax) public static func symbol(_ binary: GesSchemaBinaryOperator) -> String {
        switch binary {
        case .add: return "+"
        case .subtract: return "-"
        case .multiply: return "*"
        case .divide: return "/"
        case .less: return "<"
        case .lessOrEqual: return "<="
        case .greater: return ">"
        case .greaterOrEqual: return ">="
        case .equal: return "="
        case .notEqual: return "<>"
        case .and: return "and"
        case .or: return "or"
        case .power: return "^"
        }
    }

    /// The group `default` is the one a role without a group names.
    private static func role(_ role: String, _ group: String?, _ output: inout String) {
        guard let group else { return }
        output += group == "default" ? "\(role) " : "\(role)(\(group)) "
    }

    // The width up to which a schema field's union stays on one line, as documents print their containers.
    private static let lineWidth = 100

    // A schema field's union stays on one line while it fits; past that, or with an axis block, each further alternative
    // takes a line of its own with a leading `|`, one level deeper than the field. Message arguments stay on their line.
    private static func field(_ field: GesSchemaFieldSyntax, _ output: inout String, _ indent: String) {
        if indent.isEmpty || field.alternatives.count < 2 { return fieldText(field, &output, indent, broken: false) }
        var inline = ""
        fieldText(field, &inline, indent, broken: false)
        if !inline.unicodeScalars.contains("\n") && indent.unicodeScalars.count + inline.unicodeScalars.count <= lineWidth {
            output += inline
        } else {
            fieldText(field, &output, indent, broken: true)
        }
    }

    private static func fieldText(_ field: GesSchemaFieldSyntax, _ output: inout String, _ indent: String, broken: Bool) {
        if field.unlabeled { output += "_ " }
        output += "\(field.name): "
        union(field.alternatives, &output, indent, broken: broken)
        if field.marker == .optional { output += " optional" } else if field.marker == .key { output += " key" }
        switch field.block {
        case .none: break
        case .word: output += " block word"
        case .value: output += " block value"
        case .body: output += " block body"
        }
        if let computed = field.computed {
            output += " computed by "
            expression(computed, 0, &output)
            return
        }
        if let fallback = field.defaultValue {
            output += " default "
            defaultText(fallback, &output)
        }
    }

    /// A record literal prints on one line, `[:]` when it names no field; the empty List prints `[]`.
    private static func defaultText(_ fallback: GesSchemaDefaultSyntax, _ output: inout String) {
        if let record = fallback.record {
            if record.isEmpty {
                output += "[:]"
                return
            }
            output += "["
            for (index, entry) in record.enumerated() {
                if index > 0 { output += ", " }
                output += entry.name + ": "
                defaultText(entry.value, &output)
            }
            output += "]"
        } else if fallback.emptyList {
            output += "[]"
        } else if let tag = fallback.tag {
            output += "#" + tag
        } else if let text = fallback.text {
            output += GesText.quoted(text)
        } else if let boolean = fallback.boolean {
            output += boolean ? "true" : "false"
        } else {
            output += value(fallback.value!)
        }
    }

    private static func union(_ alternatives: [GesSchemaTypeSyntax], _ output: inout String, _ indent: String, broken: Bool = false) {
        let inner = broken ? indent + "  " : indent
        for (index, alternative) in alternatives.enumerated() {
            if index > 0 { output += broken ? "\n" + inner + "| " : " | " }
            if !alternative.label.isEmpty { output += alternative.label + ": " }
            type(alternative, &output, inner)
        }
    }

    private static func type(_ type: GesSchemaTypeSyntax, _ output: inout String, _ indent: String) {
        switch type.kind {
        case .quantity: output += ":Quantity(\(type.unit.suffix))"
        case .point, .vector, .box, .poly, .disc:
            output += ":" + type.kind.rawValue
            if type.unit != .none { output += "(\(type.unit.suffix))" }
            if type.kind == .poly {
                if let max = type.max { output += " max \(max)" } else if !type.maxName.isEmpty { output += " max \(type.maxName)" }
            }
            if let axes = type.axes {
                output += " {\n"
                for axis in axes {
                    output += "\(indent)  \(axis.axis)"
                    constraints(axis.constraints, &output)
                    output += "\n"
                }
                output += "\(indent)}"
            }
            return
        case .tag:
            output += ":Tag"
            if let set = type.tags { tags(set, &output) }
            if let max = type.max { output += " max \(max)" } else if !type.maxName.isEmpty { output += " max \(type.maxName)" }
            anchor(type, &output)
            return
        case .flags:
            output += ":Flags"
            tags(type.tags ?? [], &output)
            return
        case .text, .bytes:
            output += type.kind == .text ? ":Text" : ":Bytes"
            if let max = type.max { output += " max \(max)" } else if !type.maxName.isEmpty { output += " max \(type.maxName)" }
            anchor(type, &output)
            return
        case .list:
            output += ":List"
            if let element = type.element {
                output += "("
                union(element, &output, indent)
                output += ")"
            }
            let word = type.exact ? " exactly " : " max "
            if let max = type.max { output += word + "\(max)" } else if !type.maxName.isEmpty { output += word + type.maxName }
            if type.depth > 0 { output += " depth \(type.depth)" }
            anchor(type, &output)
            return
        case .handler:
            output += ":Handler"
            anchor(type, &output)
            return
        case .type:
            output += ":Type"
            if !type.boundName.isEmpty {
                output += " of " + (type.bound == .handle ? "@" : ":") + type.boundName
            } else if type.bound != .any {
                output += type.bound == .handle ? " handle" : type.bound == .schema ? " schema" : " named"
            }
            return
        case .dependent:
            output += (type.anchor == .typeAt ? "type at " : "value of ") + type.anchorName
            return
        case .dice:
            output += ":Dice"
            if let max = type.max { output += " max \(max)" } else if !type.maxName.isEmpty { output += " max \(type.maxName)" }
        case .reference:
            output += ":\(type.name)"
            return
        case .handle:
            output += "@" + type.name
            if !type.projection.isEmpty { output += "(:\(type.projection))" }
            if type.versioned { output += "~" }
            return
        case .map where !type.key.isEmpty:
            output += ":Map(@\(type.key) → "
            union(type.element!, &output, indent)
            output += ")"
            if let max = type.max { output += " max \(max)" } else if !type.maxName.isEmpty { output += " max \(type.maxName)" }
            return
        default: output += ":\(type.kind.rawValue)"
        }
        constraints(type.constraints, &output)
    }

    // The anchor after a `:Text`, `:Tag`, `:Handler` or `:List`, as written.
    private static func anchor(_ type: GesSchemaTypeSyntax, _ output: inout String) {
        switch type.anchor {
        case .path:
            output += " path in " + type.anchorName
            if !type.roots.isEmpty { output += " with roots " + type.roots.joined(separator: ", ") }
            if type.relative { output += " relative" }
            if !type.relativeTo.isEmpty { output += " to " + type.relativeTo }
            if !type.enclosing.isEmpty { output += " to enclosing " + type.enclosing }
            if !type.enclosingTag.isEmpty {
                output += " or " + type.enclosingTag + " ("
                for (index, start) in type.tagStarts.enumerated() {
                    if index > 0 { output += ", " }
                    output += "#" + start.tag + ": "
                    Self.type(start.type, &output, "")
                }
                output += ")"
            }
        case .name: output += " name in " + type.anchorName
        case .argument: output += " argument of " + type.anchorName
        case .handler: output += " in " + type.anchorName
        case .covering: output += " covering " + type.anchorName
        case .none, .typeAt, .valueOf: break
        }
    }

    private static func constraints(_ constraints: GesSchemaConstraintsSyntax, _ output: inout String) {
        if constraints.integer { output += " integer" }
        if let lower = constraints.lower {
            output += constraints.wrapping ? " wrapping between " : " between "
            output += "\(value(lower)) and \(value(constraints.upper!))"
        }
        if let step = constraints.step { output += " step \(value(step))" }
        if let delta = constraints.delta { output += " delta within \(value(delta))" }
    }

    private static func value(_ value: GesSchemaValueSyntax) -> String {
        !value.name.isEmpty ? value.name : !value.constant.isEmpty ? "$" + value.constant : value.text
    }

    private static func tags(_ tags: [String], _ output: inout String) {
        output += "(" + tags.map { "#" + $0 }.joined(separator: ", ") + ")"
    }
}
