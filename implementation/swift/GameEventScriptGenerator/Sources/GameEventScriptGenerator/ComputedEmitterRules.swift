// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

/// A visibility rule as generated code tests it (specs/Schemas.md#generated-visibility-rules): a static function of the
/// network that reads the state record, the entry's handle `self` and the party values, with the same static analysis as
/// computed fields.
final class GesComputedRule {
    /// The state's record type as the layout names it, and as the parameter of static helpers spells it.
    var owner = ""
    var stateType = ""
    let rule: GesSchemaComputedFieldInfo
    var function = ""
    /// The parameter names of the state, the handle and the party values.
    var state = "state"
    var handle = "handle"
    /// The type that holds the function and its helpers, which TypeScript names to call a static helper.
    var holder = ""
    /// How the rule reads each party value, by name.
    var parties: [String: GesComputedReach] = [:]

    init(rule: GesSchemaComputedFieldInfo) { self.rule = rule }

    /// Whether the rule reads a node of the operation anywhere, such as `self` or a party value.
    func reads(_ op: GesComputedOp) -> Bool { Self.reads(rule.tree, op) }

    private static func reads(_ node: GesComputedNode, _ op: GesComputedOp) -> Bool { node.op == op || node.children.contains { reads($0, op) } }
}

extension GesComputedEmitter {
    /// Whether a rule keeps the dynamic form, which the helper's exact values serve.
    func isDynamic(_ rule: GesComputedRule) -> Bool {
        self.rule = rule
        defer { self.rule = nil }
        return ruleIsDynamic(rule)
    }

    /// The Boolean expression a rule function returns, true only where the rule is true, and in `helpers` the static methods
    /// its sums and polygons need.
    func rule(_ rule: GesComputedRule, _ helpers: inout [String]) -> String {
        self.rule = rule
        defer { self.rule = nil }
        owner = rule.owner
        field = rule.function
        element = ""
        sums = []
        let text: String
        if !ruleIsDynamic(rule) {
            text = staticRule(rule.rule.tree, rule.state)
        } else {
            value = true
            defer { value = false }
            text = call("IsTrue", expression(rule.rule.tree, rule.state))
        }
        helpers.append(contentsOf: sums)
        sums = []
        return text
    }

    /// A rule takes the dynamic form where binding cannot prove binary64 to give the bits of the virtual machine.
    private func ruleIsDynamic(_ rule: GesComputedRule) -> Bool {
        if Self.spatial(rule.rule.tree) { return true }
        return ruleIsRisky(rule.rule.tree, rule.owner)
    }

    /// What a read reaches: a path of the record or of a list element, or in a rule the entry's handle or a party value.
    func reachOf(_ node: GesComputedNode, _ root: String) -> GesComputedReach {
        switch node.op {
        case .`self`: GesComputedReach(text: rule!.handle)
        case .party: rule!.parties[node.path[0]]!
        case .meta: metaReach(node, root)
        case .item where node.path.isEmpty && element.isEmpty: access.element("item", elements.owner, elements.path)
        default: access.reach(self.root(node, root), owner(node), node.path)
        }
    }

    /// The whole number a meta member gives, with the range its key declares, and the text that reads it.
    func metaRange(_ node: GesComputedNode, _ text: String) -> GesComputedReach {
        let range = node.children[0].handleKey
        let reach = GesComputedReach(text: text)
        reach.integer = true
        reach.big = ts
        reach.lower = range.lower
        reach.upper = range.upper
        return reach
    }

    /// A Number meta member of a handle: a member of the generated handle type, optional where the handle is.
    func metaReach(_ node: GesComputedNode, _ root: String) -> GesComputedReach {
        let handle = reachOf(node.identified, root)
        let key = metaKey(node)
        var text = handle.text
        if handle.nullable {
            text = (text.contains("?") ? "(" + text + ")" : text) + "?." + key
            if swift { text = "(" + text + ")" }
        } else {
            text += "." + key
        }
        let reach = metaRange(node, text)
        reach.conditions = handle.conditions
        reach.nullable = handle.nullable
        return reach
    }

    /// The member of a generated handle type that holds the key a meta member reads: the part, or the id, which a type with a
    /// root and a part holds in its root and one without a part as its own. For `@root` it is the root's id, which names the
    /// root.
    func metaKey(_ node: GesComputedNode) -> String {
        if node.path[0] == "part" { return swift || ts ? "part" : "Part" }
        let rooted = node.identified.handleKey.hasPart
        return (rooted ? swift || ts ? "root." : "Root." : "") + idMember(node.identified)
    }

    /// The member of a generated handle type that holds its id: the canonical text of an id of several values, else the id.
    func idMember(_ node: GesComputedNode) -> String {
        node.handleHoldsIdValues ? swift || ts ? "idText" : "IdText" : swift || ts ? "id" : "Id"
    }

    /// The record that the sums and polygons of a property read, and in a rule the state parameter.
    var recordRoot: String { rule?.state ?? (swift ? "self" : "this") }

    /// The first line of a helper method that returns the type: an instance method of the record, or in a rule a static
    /// method that takes the state.
    func helperHead(_ name: String, _ type: String) -> String {
        guard let rule else { return ts ? "private \(name)(): \(type) {" : swift ? "private func \(name)() -> \(type) {" : "private \(type) \(name)()" }
        if ts { return "private static \(name)(\(rule.state): \(rule.stateType)): \(type) {" }
        return swift ? "private static func \(name)(_ \(rule.state): \(rule.stateType)) -> \(type) {" : "private static \(type) \(name)(in \(rule.stateType) \(rule.state))"
    }

    func helperCall(_ name: String) -> String {
        if let rule { return (ts ? rule.holder + "." : "") + name + "(" + rule.state + ")" }
        return (ts ? "this." : "") + name + "()"
    }
}
