// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The spelling of schema expressions on one line, for error texts and generated code. Literals keep their spelling.
@_spi(Syntax) public enum GesSchemaExpressionText {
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
        case .count, .any, .all:
            expression(children[0], 10, &output)
            output += node.kind == .count ? "[:count" : node.kind == .any ? "[:any" : "[:all"
            if children.count > 1 {
                output += " \(node.name) where "
                expression(children[1], 0, &output)
            }
            output += "]"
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
}
