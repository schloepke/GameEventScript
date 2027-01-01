// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The party values of a network as one struct and its visibility rules as static functions, in Swift
// (specs/Schemas.md#generated-visibility-rules).
extension GesSwiftEmitter {
    /// The rules of a network that the generation tests, each with what its expression reads.
    static func rules(_ layout: GesSchemaLayout, _ network: GesLayoutNetwork, _ types: [GesPlanType]) -> [(plan: GesRulePlan, rule: GesComputedRule)] {
        let parties = GesPartyPlan.of(network)
        return GesRulePlan.of(layout, network, types).map { plan in
            (plan, plan.computed(parties, plan.state.name, partyMember, camel: true, typescript: false, network.name))
        }
    }

    /// A party value's property, with a Swift keyword escaped.
    private static func partyMember(_ name: String) -> String { self.name(GesSchemaPlanner.camel(name)) }

    private static func partyType(_ party: GesPartyPlan, _ handles: String) -> String {
        switch party.kind {
        case .handle: handles + GesModelPlanner.handleName(party.handle) + "?"
        case .boolean: "Bool?"
        case .tag: GesSchemaPlanner.pascal(party.name) + "Tag?"
        default: party.integer ? "Int64?" : "Double?"
        }
    }

    /// The GES value of a present party value.
    private static func partyValue(_ party: GesPartyPlan, _ value: String) -> String {
        let unit = GesSchemaLayoutBuilder.unitName(party.kind, party.unit)
        let suffix = unit == "none" ? "" : ", unit: ." + unit
        switch party.kind {
        case .handle:
            return ".handle(\(value).toHandle())"
        case .boolean:
            return ".boolean(\(value))"
        case .tag:
            let arms = party.tags.map { "case .\(name($0)): \(GesSchemaPlanner.literal($0, swift: true))" }
            return "try! .tag({ switch \(value) { \(arms.joined(separator: "; ")) } }())"
        case .percentage:
            return ".percentage(\(value))"
        default:
            return party.integer ? ".integer(\(value)\(suffix))" : ".float(\(value)\(suffix))"
        }
    }

    /// The struct of a network's party values: one optional property per value, a nested enum per Tag value and the Map that
    /// setParty takes.
    static func partyStruct(_ code: inout Code, _ network: GesLayoutNetwork, _ access: String, _ handles: String) throws(GesGeneratorError) {
        let parties = GesPartyPlan.of(network)
        var names: [(name: String, origin: String)] = [("toGesValue", "the generated member toGesValue")]
        for party in parties {
            names.append((GesSchemaPlanner.camel(party.name), "the party value " + party.name))
            if party.kind == .tag { names.append((GesSchemaPlanner.pascal(party.name) + "Tag", "the tags of the party value " + party.name)) }
        }
        try GesSchemaPlanner.unique(network.name + ".Party", names)
        code.blank()
        code.line("/// The party values of `:\(network.name)`, which the visibility rules of the stores read (specs/Network.md#party-values): each")
        code.line("/// value is absent, nil, until the embedding sets it, and values never travel.")
        code.open("\(access)struct Party: Hashable, Sendable {")
        for party in parties {
            code.line("/// The party value `\(party.name)`, \(GesCSharpEmitter.partyDescription(party)); nil while absent.")
            code.line("\(access)var \(partyMember(party.name)): \(partyType(party, handles))")
            code.blank()
        }
        code.line("/// Creates party values; a value left out is absent.")
        let parameters = parties.map { "\(parameter(GesSchemaPlanner.pascal($0.name))): \(partyType($0, handles)) = nil" }
        code.open("\(access)init(\(parameters.joined(separator: ", "))) {")
        for party in parties { code.line("self.\(partyMember(party.name)) = \(given(GesSchemaPlanner.pascal(party.name)))") }
        code.close()
        for party in parties where party.kind == .tag {
            code.blank()
            code.line("/// The tags of the party value `\(party.name)`, in declared order.")
            code.open("\(access)enum \(GesSchemaPlanner.pascal(party.name))Tag: \(underlying(party.tags.count)), Sendable {")
            for tag in party.tags {
                code.line("/// The tag `#\(tag)`.")
                code.line("case \(name(tag))")
            }
            code.close()
        }
        code.blank()
        code.line("/// The values as the Map that `setParty` takes: each present value by its name, empty when none is present.")
        code.open("\(access)func toGesValue() -> GesValue {")
        code.line("var keys: [String] = []")
        code.line("var values: [GesValue] = []")
        for party in parties {
            code.open("if let value = self.\(partyMember(party.name)) {")
            code.line("keys.append(\(GesSchemaPlanner.literal(party.name, swift: true)))")
            code.line("values.append(\(partyValue(party, "value")))")
            code.close()
        }
        code.line("return .map(keys: keys, values: values)")
        code.close()
        code.close()
    }

    /// The static function per rule that tests it as the owner does.
    static func ruleFunctions(_ code: inout Code, _ rules: [(plan: GesRulePlan, rule: GesComputedRule)], _ computed: GesComputedEmitter, _ access: String, _ handles: String) {
        for (plan, rule) in rules {
            var helpers: [String] = []
            let text = computed.rule(rule, &helpers)
            code.blank()
            code.line("/// Tests the visibility rule of `@\(plan.handle)`, `\(plan.rule.spelling)`, as the owner does for the other side")
            code.line("/// (specs/Network.md#visibility-rules): true where the rule is true, false where it is false or gives nothing.")
            code.line("/// - Parameters:")
            code.line("///   - state: The entry's full state.")
            code.line("///   - handle: The entry's handle, `self`; its version does not count.")
            // A network without party values has no Party type, and its rules read none.
            let party = !rule.parties.isEmpty
            if party { code.line("///   - party: The party values of the other side.") }
            code.line("/// - Returns: Whether the other side sees the entry.")
            code.open("\(access)static func \(rule.function)(_ state: \(rule.stateType), handle: \(handles)\(GesModelPlanner.handleName(plan.handle))\(party ? ", party: Party" : "")) -> Bool {")
            code.line(text)
            code.close()
            for helper in helpers {
                code.blank()
                for line in helper.split(separator: "\n", omittingEmptySubsequences: false) { code.line(String(line)) }
            }
        }
    }

    /// The typed setParty of an end of a network with party values.
    static func setParty(_ code: inout Code, client: Bool, _ access: String) {
        code.blank()
        code.line("/// Sets all party values of the \(client ? "server" : "client") at once, as `GesNetworkConnection.setParty(_:)`: a value that is absent")
        code.line("/// becomes absent, and the stores this side owns re-test what the other side holds. Clear them at logout with `Party()`.")
        if client {
            code.line("/// - Parameter party: The party values.")
        } else {
            code.line("/// - Parameters:")
            code.line("///   - party: The party values.")
            code.line("///   - client: The client.")
        }
        code.line("/// - Throws: `GesApiError.invalidArgument` when \(client ? "" : "the client is not connected to the end or ")a value does not fit its type;")
        code.line("///   `GesApiError.invalidOperation` when the call comes from inside a resolver of the connection.")
        code.line(
            client
                ? "\(access)func setParty(_ party: Party) throws { try end.connection.setParty(party.toGesValue()) }"
                : "\(access)func setParty(_ party: Party, client: Int) throws { try end.setParty(party.toGesValue(), client: client) }"
        )
    }
}
