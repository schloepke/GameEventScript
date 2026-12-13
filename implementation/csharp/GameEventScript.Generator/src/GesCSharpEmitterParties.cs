// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// The party values of a network as one struct and its visibility rules as static functions, in C#
// (specs/Schemas.md#generated-visibility-rules).
internal static partial class GesCSharpEmitter
{
    // The rules of a network that the generation tests, each with what its expression reads.
    private static List<(GesRulePlan Plan, GesComputedRule Rule)> Rules(GesSchemaLayout layout, GesLayoutNetwork network, List<GesPlanType> types, string global)
    {
        var parties = GesPartyPlan.Of(network);
        var rules = new List<(GesRulePlan, GesComputedRule)>();
        foreach (var plan in GesRulePlan.Of(layout, network, types))
            rules.Add((plan, plan.Computed(parties, global + plan.State.Name, GesSchemaPlanner.Pascal, camel: false, typescript: false, network.Name)));
        return rules;
    }

    // The type of a party value's property.
    private static string PartyType(GesPartyPlan party, string handles) => party.Kind switch
    {
        GesSchemaTypeKind.Handle => handles + GesModelPlanner.HandleName(party.Handle) + "?",
        GesSchemaTypeKind.Boolean => "bool?",
        GesSchemaTypeKind.Tag => GesSchemaPlanner.Pascal(party.Name) + "Tag?",
        _ => party.Integer ? "long?" : "double?"
    };

    // The GES value of a present party value.
    private static string PartyValue(GesPartyPlan party, string value)
    {
        const string values = "global::GameEventScript.Runtime.Values.GesValue";
        var unit = GesSchemaLayoutBuilder.UnitName(party.Kind, party.Unit);
        var suffix = unit == "none" ? "" : ", GesQuantityUnit.Unit" + GesSchemaPlanner.Pascal(unit);
        switch (party.Kind)
        {
            case GesSchemaTypeKind.Handle:
                return $"{values}.GesHandle({value}.ToHandle())";
            case GesSchemaTypeKind.Boolean:
                return $"{values}.GesBoolean({value})";
            case GesSchemaTypeKind.Tag:
            {
                var arms = new List<string>();
                foreach (var tag in party.Tags) arms.Add($"{GesSchemaPlanner.Pascal(party.Name)}Tag.{GesSchemaPlanner.Pascal(tag)} => {GesSchemaPlanner.Literal(tag, false)}");
                arms.Add("_ => throw new global::System.InvalidOperationException(\"The tag is outside its set.\")");
                return $"{values}.GesTag({value} switch {{ {string.Join(", ", arms)} }})";
            }
            case GesSchemaTypeKind.Percentage:
                return $"{values}.GesPercentage({value})";
            default:
                return party.Integer ? $"{values}.GesInteger({value}{suffix})" : $"{values}.GesFloat({value}{suffix})";
        }
    }

    // What a party value is, for its documentation.
    internal static string PartyDescription(GesPartyPlan party) => party.Kind switch
    {
        GesSchemaTypeKind.Handle => "the identity of a handle @" + party.Handle,
        GesSchemaTypeKind.Boolean => "a Boolean",
        GesSchemaTypeKind.Tag => "a tag of its closed set",
        GesSchemaTypeKind.Percentage => "a Percentage as its ratio",
        GesSchemaTypeKind.Quantity => (party.Integer ? "a whole quantity" : "a quantity") + " in " + GesSchemaLayoutBuilder.UnitName(party.Kind, party.Unit),
        _ => party.Integer ? "a whole number" : "a number"
    };

    // The struct of a network's party values: one nullable property per value, a nested enum per Tag value and the Map that
    // SetParty takes.
    private static void PartyStruct(GesSchemaPlanner.Code code, GesLayoutNetwork network, string handles)
    {
        var parties = GesPartyPlan.Of(network);
        var names = new List<(string, string)> { ("Party", "the type itself"), ("ToGesValue", "the generated member ToGesValue") };
        foreach (var party in parties)
        {
            names.Add((GesSchemaPlanner.Pascal(party.Name), "the party value " + party.Name));
            if (party.Kind == GesSchemaTypeKind.Tag) names.Add((GesSchemaPlanner.Pascal(party.Name) + "Tag", "the tags of the party value " + party.Name));
        }

        GesSchemaPlanner.Unique(network.Name + ".Party", names);
        code.Blank();
        code.Line("/// <summary>");
        code.Line($"/// The party values of <c>:{network.Name}</c>, which the visibility rules of the stores read (specs/Network.md#party-values): each");
        code.Line("/// value is absent, null, until the embedding sets it, and values never travel.");
        code.Line("/// </summary>");
        code.Line("public readonly struct Party");
        code.Open("{");
        code.Line("/// <summary>Creates party values; a value left out is absent.</summary>");
        var parameters = new List<string>();
        foreach (var party in parties)
        {
            code.Line($"/// <param name=\"{GesSchemaPlanner.Camel(party.Name)}\">The party value <c>{party.Name}</c>, or null while absent.</param>");
            parameters.Add($"{PartyType(party, handles)} {Parameter(party.Name)} = null");
        }

        code.Line($"public Party({string.Join(", ", parameters)})");
        code.Open("{");
        foreach (var party in parties) code.Line($"{GesSchemaPlanner.Pascal(party.Name)} = {Parameter(party.Name)};");
        code.Close();
        foreach (var party in parties)
        {
            code.Blank();
            code.Line($"/// <summary>Gets the party value <c>{party.Name}</c>, {PartyDescription(party)}; null while absent.</summary>");
            code.Line($"public {PartyType(party, handles)} {GesSchemaPlanner.Pascal(party.Name)} {{ get; }}");
        }

        foreach (var party in parties)
        {
            if (party.Kind != GesSchemaTypeKind.Tag) continue;
            code.Blank();
            code.Line($"/// <summary>The tags of the party value <c>{party.Name}</c>, in declared order.</summary>");
            code.Line($"public enum {GesSchemaPlanner.Pascal(party.Name)}Tag : {Underlying(party.Tags.Length)}");
            code.Open("{");
            foreach (var tag in party.Tags)
            {
                code.Line($"/// <summary>The tag <c>#{tag}</c>.</summary>");
                code.Line(GesSchemaPlanner.Pascal(tag) + ",");
            }

            code.Close();
        }

        code.Blank();
        code.Line("/// <summary>Converts the values to the Map that <c>SetParty</c> takes: each present value by its name.</summary>");
        code.Line("/// <returns>The Map, empty when no value is present.</returns>");
        code.Line("public global::GameEventScript.Runtime.Values.GesValue ToGesValue()");
        code.Open("{");
        code.Line("var keys = new List<string>();");
        code.Line("var values = new List<global::GameEventScript.Runtime.Values.GesValue>();");
        foreach (var party in parties)
        {
            var local = "__" + GesSchemaPlanner.Camel(party.Name);
            code.Line($"if ({GesSchemaPlanner.Pascal(party.Name)} is {{ }} {local})");
            code.Open("{");
            code.Line($"keys.Add({GesSchemaPlanner.Literal(party.Name, false)});");
            code.Line($"values.Add({PartyValue(party, local)});");
            code.Close();
        }

        code.Blank();
        code.Line("return global::GameEventScript.Runtime.Values.GesValue.GesMap(keys.ToArray(), values.ToArray());");
        code.Close();
        code.Close();
    }

    // A parameter named after a party value, with a C# keyword escaped.
    private static string Parameter(string name)
    {
        var camel = GesSchemaPlanner.Camel(name);
        return Keywords.Contains(camel) ? "@" + camel : camel;
    }

    // The static function per rule that tests it as the owner does.
    private static void RuleFunctions(GesSchemaPlanner.Code code, List<(GesRulePlan Plan, GesComputedRule Rule)> rules, GesComputedEmitter computed, string handles)
    {
        foreach (var (plan, rule) in rules)
        {
            var helpers = new List<string>();
            var text = computed.Rule(rule, helpers);
            code.Blank();
            code.Line("/// <summary>");
            code.Line($"/// Tests the visibility rule of <c>@{plan.Handle}</c>, <c>{GesComputedEmitter.Escape(GesComputedEmitter.Spelling(plan.Rule))}</c>, as the owner does for the");
            code.Line("/// other side (specs/Network.md#visibility-rules): true where the rule is true, false where it is false or gives nothing.");
            code.Line("/// </summary>");
            code.Line("/// <param name=\"state\">The entry's full state.</param>");
            code.Line("/// <param name=\"handle\">The entry's handle, <c>self</c>; its version does not count.</param>");
            // A network without party values has no Party type, and its rules read none.
            var party = rule.Parties.Count > 0;
            if (party) code.Line("/// <param name=\"party\">The party values of the other side.</param>");
            code.Line("/// <returns>Whether the other side sees the entry.</returns>");
            code.Line($"public static bool {rule.Function}(in {rule.StateType} state, {handles}{GesModelPlanner.HandleName(plan.Handle)} handle{(party ? ", in Party party" : "")})");
            code.Line($"    => {text};");
            foreach (var helper in helpers)
            {
                code.Blank();
                foreach (var line in helper.Split('\n')) code.Line(line);
            }
        }
    }

    // The typed SetParty of an end of a network with party values.
    private static void SetParty(GesSchemaPlanner.Code code, bool client)
    {
        code.Blank();
        code.Line("/// <summary>");
        code.Line($"/// Sets all party values of the {(client ? "server" : "client")} at once, as <see cref=\"GesNetworkConnection.SetParty\"/>: a value that is absent becomes absent,");
        code.Line("/// and the stores this side owns re-test what the other side holds. Clear them at logout with <c>default</c>.");
        code.Line("/// </summary>");
        if (!client) code.Line("/// <param name=\"client\">The client.</param>");
        code.Line("/// <param name=\"party\">The party values.</param>");
        if (!client) code.Line("/// <exception cref=\"global::System.ArgumentException\">The client is not connected to the end, or a value does not fit its type.</exception>");
        else code.Line("/// <exception cref=\"global::System.ArgumentException\">A value does not fit its type.</exception>");
        code.Line("/// <exception cref=\"global::System.InvalidOperationException\">The call comes from inside a resolver of the connection.</exception>");
        code.Line(client ? "public void SetParty(in Party party) => End.Connection.SetParty(party.ToGesValue());" : "public void SetParty(int client, in Party party) => End.SetParty(client, party.ToGesValue());");
    }
}
