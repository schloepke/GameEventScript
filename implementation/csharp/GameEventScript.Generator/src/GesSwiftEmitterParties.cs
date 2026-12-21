// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// The party values of a network as one struct and its visibility rules as static functions, in Swift
// (specs/Schemas.md#generated-visibility-rules).
internal static partial class GesSwiftEmitter
{
    // The rules of a network that the generation tests, each with what its expression reads.
    private static List<(GesRulePlan Plan, GesComputedRule Rule)> Rules(GesSchemaLayout layout, GesLayoutNetwork network, List<GesPlanType> types)
    {
        var parties = GesPartyPlan.Of(network);
        var rules = new List<(GesRulePlan, GesComputedRule)>();
        foreach (var plan in GesRulePlan.Of(layout, network, types))
            rules.Add((plan, plan.Computed(parties, plan.State.Name, PartyMember, camel: true, typescript: false, network.Name)));
        return rules;
    }

    // A party value's property, with a Swift keyword escaped.
    private static string PartyMember(string name) => Name(GesSchemaPlanner.Camel(name));

    private static string PartyType(GesPartyPlan party, string handles) => party.Kind switch
    {
        GesSchemaTypeKind.Handle => handles + GesModelPlanner.HandleName(party.Handle) + "?",
        GesSchemaTypeKind.Boolean => "Bool?",
        GesSchemaTypeKind.Tag => GesSchemaPlanner.Pascal(party.Name) + "Tag?",
        _ => party.Integer ? "Int64?" : "Double?"
    };

    // The GES value of a present party value.
    private static string PartyValue(GesPartyPlan party, string value)
    {
        var unit = GesSchemaLayoutBuilder.UnitName(party.Kind, party.Unit);
        var suffix = unit == "none" ? "" : ", unit: ." + unit;
        switch (party.Kind)
        {
            case GesSchemaTypeKind.Handle:
                return $".handle({value}.toHandle())";
            case GesSchemaTypeKind.Boolean:
                return $".boolean({value})";
            case GesSchemaTypeKind.Tag:
            {
                var arms = new List<string>();
                foreach (var tag in party.Tags) arms.Add($"case .{Name(tag)}: {GesSchemaPlanner.Literal(tag, true)}");
                return $"try! .tag({{ switch {value} {{ {string.Join("; ", arms)} }} }}())";
            }
            case GesSchemaTypeKind.Percentage:
                return $".percentage({value})";
            default:
                return party.Integer ? $".integer({value}{suffix})" : $".float({value}{suffix})";
        }
    }

    // The struct of a network's party values: one optional property per value, a nested enum per Tag value and the Map that
    // setParty takes.
    private static void PartyStruct(GesSchemaPlanner.Code code, GesLayoutNetwork network, string access, string handles)
    {
        var parties = GesPartyPlan.Of(network);
        var names = new List<(string, string)> { ("toGesValue", "the generated member toGesValue") };
        foreach (var party in parties)
        {
            names.Add((GesSchemaPlanner.Camel(party.Name), "the party value " + party.Name));
            if (party.Kind == GesSchemaTypeKind.Tag) names.Add((GesSchemaPlanner.Pascal(party.Name) + "Tag", "the tags of the party value " + party.Name));
        }

        GesSchemaPlanner.Unique(network.Name + ".Party", names);
        code.Blank();
        code.Line($"/// The party values of `:{network.Name}`, which the visibility rules of the stores read (specs/Network.md#party-values): each");
        code.Line("/// value is absent, nil, until the embedding sets it, and values never travel.");
        code.Open($"{access}struct Party: Hashable, Sendable {{");
        foreach (var party in parties)
        {
            code.Line($"/// The party value `{party.Name}`, {GesCSharpEmitter.PartyDescription(party)}; nil while absent.");
            code.Line($"{access}var {PartyMember(party.Name)}: {PartyType(party, handles)}");
            code.Blank();
        }

        code.Line("/// Creates party values; a value left out is absent.");
        var parameters = new List<string>();
        foreach (var party in parties) parameters.Add($"{Parameter(GesSchemaPlanner.Pascal(party.Name))}: {PartyType(party, handles)} = nil");
        code.Open($"{access}init({string.Join(", ", parameters)}) {{");
        foreach (var party in parties) code.Line($"self.{PartyMember(party.Name)} = {Given(GesSchemaPlanner.Pascal(party.Name))}");
        code.Close();
        foreach (var party in parties)
        {
            if (party.Kind != GesSchemaTypeKind.Tag) continue;
            code.Blank();
            code.Line($"/// The tags of the party value `{party.Name}`, in declared order.");
            code.Open($"{access}enum {GesSchemaPlanner.Pascal(party.Name)}Tag: {Underlying(party.Tags.Length)}, Sendable {{");
            foreach (var tag in party.Tags)
            {
                code.Line($"/// The tag `#{tag}`.");
                code.Line($"case {Name(tag)}");
            }

            code.Close();
        }

        code.Blank();
        code.Line("/// The values as the Map that `setParty` takes: each present value by its name, empty when none is present.");
        code.Open($"{access}func toGesValue() -> GesValue {{");
        code.Line("var keys: [String] = []");
        code.Line("var values: [GesValue] = []");
        foreach (var party in parties)
        {
            code.Open($"if let value = self.{PartyMember(party.Name)} {{");
            code.Line($"keys.append({GesSchemaPlanner.Literal(party.Name, true)})");
            code.Line($"values.append({PartyValue(party, "value")})");
            code.Close();
        }

        code.Line("return .map(keys: keys, values: values)");
        code.Close();
        code.Close();
    }

    // The static function per rule that tests it as the owner does.
    private static void RuleFunctions(GesSchemaPlanner.Code code, List<(GesRulePlan Plan, GesComputedRule Rule)> rules, GesComputedEmitter computed, string access, string handles)
    {
        foreach (var (plan, rule) in rules)
        {
            var helpers = new List<string>();
            var text = computed.Rule(rule, helpers);
            code.Blank();
            code.Line($"/// Tests the visibility rule of `@{plan.Handle}`, `{GesComputedEmitter.Spelling(plan.Rule)}`, as the owner does for the other side");
            code.Line("/// (specs/Network.md#visibility-rules): true where the rule is true, false where it is false or gives nothing.");
            code.Line("/// - Parameters:");
            code.Line("///   - state: The entry's full state.");
            code.Line("///   - handle: The entry's handle, `self`; its version does not count.");
            // A network without party values has no Party type, and its rules read none.
            var party = rule.Parties.Count > 0;
            if (party) code.Line("///   - party: The party values of the other side.");
            code.Line("/// - Returns: Whether the other side sees the entry.");
            code.Open($"{access}static func {rule.Function}(_ state: {rule.StateType}, handle: {handles}{GesModelPlanner.HandleName(plan.Handle)}{(party ? ", party: Party" : "")}) -> Bool {{");
            code.Line(text);
            code.Close();
            foreach (var helper in helpers)
            {
                code.Blank();
                foreach (var line in helper.Split('\n')) code.Line(line);
            }
        }
    }

    // The typed setParty of an end of a network with party values.
    private static void SetParty(GesSchemaPlanner.Code code, bool client, string access)
    {
        code.Blank();
        code.Line($"/// Sets all party values of the {(client ? "server" : "client")} at once, as `GesNetworkConnection.setParty(_:)`: a value that is absent");
        code.Line("/// becomes absent, and the stores this side owns re-test what the other side holds. Clear them at logout with `Party()`.");
        if (client) code.Line("/// - Parameter party: The party values.");
        else
        {
            code.Line("/// - Parameters:");
            code.Line("///   - party: The party values.");
            code.Line("///   - client: The client.");
        }

        code.Line($"/// - Throws: `GesApiError.invalidArgument` when {(client ? "" : "the client is not connected to the end or ")}a value does not fit its type;");
        code.Line("///   `GesApiError.invalidOperation` when the call comes from inside a resolver of the connection.");
        code.Line(client
            ? $"{access}func setParty(_ party: Party) throws {{ try end.connection.setParty(party.toGesValue()) }}"
            : $"{access}func setParty(_ party: Party, client: Int) throws {{ try end.setParty(party.toGesValue(), client: client) }}");
    }
}
