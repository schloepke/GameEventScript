// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The party values of a network as one struct and its visibility rules as static functions, in C#
// (specs/Schemas.md#generated-visibility-rules).
extension GesCSharpEmitter {
    /// The rules of a network that the generation tests, each with what its expression reads.
    static func rules(_ layout: GesSchemaLayout, _ network: GesLayoutNetwork, _ types: [GesPlanType], _ global: String) -> [(plan: GesRulePlan, rule: GesComputedRule)] {
        let parties = GesPartyPlan.of(network)
        return GesRulePlan.of(layout, network, types).map { plan in
            (plan, plan.computed(parties, global + plan.state.name, GesSchemaPlanner.pascal, camel: false, typescript: false, network.name))
        }
    }

    /// The type of a party value's property.
    private static func partyType(_ party: GesPartyPlan, _ handles: String) -> String {
        switch party.kind {
        case .handle: handles + GesModelPlanner.handleName(party.handle) + "?"
        case .boolean: "bool?"
        case .tag: GesSchemaPlanner.pascal(party.name) + "Tag?"
        default: party.integer ? "long?" : "double?"
        }
    }

    /// The GES value of a present party value.
    private static func partyValue(_ party: GesPartyPlan, _ value: String) -> String {
        let values = "global::GameEventScript.Runtime.Values.GesValue"
        let unit = GesSchemaLayoutBuilder.unitName(party.kind, party.unit)
        let suffix = unit == "none" ? "" : ", GesQuantityUnit.Unit" + GesSchemaPlanner.pascal(unit)
        switch party.kind {
        case .handle:
            return "\(values).GesHandle(\(value).ToHandle())"
        case .boolean:
            return "\(values).GesBoolean(\(value))"
        case .tag:
            var arms = party.tags.map { "\(GesSchemaPlanner.pascal(party.name))Tag.\(GesSchemaPlanner.pascal($0)) => \(GesSchemaPlanner.literal($0, swift: false))" }
            arms.append("_ => throw new global::System.InvalidOperationException(\"The tag is outside its set.\")")
            return "\(values).GesTag(\(value) switch { \(arms.joined(separator: ", ")) })"
        case .percentage:
            return "\(values).GesPercentage(\(value))"
        default:
            return party.integer ? "\(values).GesInteger(\(value)\(suffix))" : "\(values).GesFloat(\(value)\(suffix))"
        }
    }

    /// What a party value is, for its documentation.
    static func partyDescription(_ party: GesPartyPlan) -> String {
        switch party.kind {
        case .handle: "the identity of a handle @" + party.handle
        case .boolean: "a Boolean"
        case .tag: "a tag of its closed set"
        case .percentage: "a Percentage as its ratio"
        case .quantity: (party.integer ? "a whole quantity" : "a quantity") + " in " + GesSchemaLayoutBuilder.unitName(party.kind, party.unit)
        default: party.integer ? "a whole number" : "a number"
        }
    }

    /// The struct of a network's party values: one nullable property per value, a nested enum per Tag value and the Map that
    /// SetParty takes.
    static func partyStruct(_ code: inout Code, _ network: GesLayoutNetwork, _ handles: String) throws(GesGeneratorError) {
        let parties = GesPartyPlan.of(network)
        var names: [(name: String, origin: String)] = [("Party", "the type itself"), ("ToGesValue", "the generated member ToGesValue")]
        for party in parties {
            names.append((GesSchemaPlanner.pascal(party.name), "the party value " + party.name))
            if party.kind == .tag { names.append((GesSchemaPlanner.pascal(party.name) + "Tag", "the tags of the party value " + party.name)) }
        }
        try GesSchemaPlanner.unique(network.name + ".Party", names)
        code.blank()
        code.line("/// <summary>")
        code.line("/// The party values of <c>:\(network.name)</c>, which the visibility rules of the stores read (specs/Network.md#party-values): each")
        code.line("/// value is absent, null, until the embedding sets it, and values never travel.")
        code.line("/// </summary>")
        code.line("public readonly struct Party")
        code.open("{")
        code.line("/// <summary>Creates party values; a value left out is absent.</summary>")
        var parameters: [String] = []
        for party in parties {
            code.line("/// <param name=\"\(GesSchemaPlanner.camel(party.name))\">The party value <c>\(party.name)</c>, or null while absent.</param>")
            parameters.append("\(partyType(party, handles)) \(parameter(party.name)) = null")
        }
        code.line("public Party(\(parameters.joined(separator: ", ")))")
        code.open("{")
        for party in parties { code.line("\(GesSchemaPlanner.pascal(party.name)) = \(parameter(party.name));") }
        code.close()
        for party in parties {
            code.blank()
            code.line("/// <summary>Gets the party value <c>\(party.name)</c>, \(partyDescription(party)); null while absent.</summary>")
            code.line("public \(partyType(party, handles)) \(GesSchemaPlanner.pascal(party.name)) { get; }")
        }
        for party in parties where party.kind == .tag {
            code.blank()
            code.line("/// <summary>The tags of the party value <c>\(party.name)</c>, in declared order.</summary>")
            code.line("public enum \(GesSchemaPlanner.pascal(party.name))Tag : \(underlying(party.tags.count))")
            code.open("{")
            for tag in party.tags {
                code.line("/// <summary>The tag <c>#\(tag)</c>.</summary>")
                code.line(GesSchemaPlanner.pascal(tag) + ",")
            }
            code.close()
        }
        code.blank()
        code.line("/// <summary>Converts the values to the Map that <c>SetParty</c> takes: each present value by its name.</summary>")
        code.line("/// <returns>The Map, empty when no value is present.</returns>")
        code.line("public global::GameEventScript.Runtime.Values.GesValue ToGesValue()")
        code.open("{")
        code.line("var keys = new List<string>();")
        code.line("var values = new List<global::GameEventScript.Runtime.Values.GesValue>();")
        for party in parties {
            let local = "__" + GesSchemaPlanner.camel(party.name)
            code.line("if (\(GesSchemaPlanner.pascal(party.name)) is { } \(local))")
            code.open("{")
            code.line("keys.Add(\(GesSchemaPlanner.literal(party.name, swift: false)));")
            code.line("values.Add(\(partyValue(party, local)));")
            code.close()
        }
        code.blank()
        code.line("return global::GameEventScript.Runtime.Values.GesValue.GesMap(keys.ToArray(), values.ToArray());")
        code.close()
        code.close()
    }

    /// A parameter named after a party value, with a C# keyword escaped.
    private static func parameter(_ name: String) -> String {
        let camel = GesSchemaPlanner.camel(name)
        return keywords.contains(camel) ? "@" + camel : camel
    }

    /// The static function per rule that tests it as the owner does.
    static func ruleFunctions(_ code: inout Code, _ rules: [(plan: GesRulePlan, rule: GesComputedRule)], _ computed: GesComputedEmitter, _ handles: String) {
        for (plan, rule) in rules {
            var helpers: [String] = []
            let text = computed.rule(rule, &helpers)
            code.blank()
            code.line("/// <summary>")
            code.line("/// Tests the visibility rule of <c>@\(plan.handle)</c>, <c>\(GesComputedEmitter.escape(plan.rule.spelling))</c>, as the owner does for the")
            code.line("/// other side (specs/Network.md#visibility-rules): true where the rule is true, false where it is false or gives nothing.")
            code.line("/// </summary>")
            code.line("/// <param name=\"state\">The entry's full state.</param>")
            code.line("/// <param name=\"handle\">The entry's handle, <c>self</c>; its version does not count.</param>")
            // A network without party values has no Party type, and its rules read none.
            let party = !rule.parties.isEmpty
            if party { code.line("/// <param name=\"party\">The party values of the other side.</param>") }
            code.line("/// <returns>Whether the other side sees the entry.</returns>")
            code.line("public static bool \(rule.function)(in \(rule.stateType) state, \(handles)\(GesModelPlanner.handleName(plan.handle)) handle\(party ? ", in Party party" : ""))")
            code.line("    => \(text);")
            for helper in helpers {
                code.blank()
                for line in helper.split(separator: "\n", omittingEmptySubsequences: false) { code.line(String(line)) }
            }
        }
    }

    /// The typed SetParty of an end of a network with party values.
    static func setParty(_ code: inout Code, client: Bool) {
        code.blank()
        code.line("/// <summary>")
        code.line("/// Sets all party values of the \(client ? "server" : "client") at once, as <see cref=\"GesNetworkConnection.SetParty\"/>: a value that is absent becomes absent,")
        code.line("/// and the stores this side owns re-test what the other side holds. Clear them at logout with <c>default</c>.")
        code.line("/// </summary>")
        if !client { code.line("/// <param name=\"client\">The client.</param>") }
        code.line("/// <param name=\"party\">The party values.</param>")
        if !client {
            code.line("/// <exception cref=\"global::System.ArgumentException\">The client is not connected to the end, or a value does not fit its type.</exception>")
        } else {
            code.line("/// <exception cref=\"global::System.ArgumentException\">A value does not fit its type.</exception>")
        }
        code.line("/// <exception cref=\"global::System.InvalidOperationException\">The call comes from inside a resolver of the connection.</exception>")
        code.line(client ? "public void SetParty(in Party party) => End.Connection.SetParty(party.ToGesValue());" : "public void SetParty(int client, in Party party) => End.SetParty(client, party.ToGesValue());")
    }
}
