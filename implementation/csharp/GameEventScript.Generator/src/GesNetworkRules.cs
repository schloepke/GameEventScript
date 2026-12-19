// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// A party value of a network as generated code holds it (specs/Schemas.md#generated-party-values): absent until set, so
// every member is optional. A handle holds its identity, a closed Tag its tag, a number its value in the declared unit and
// a Percentage its ratio.
internal sealed class GesPartyPlan
{
    internal string Name = "";
    internal GesSchemaTypeKind Kind;

    // The handle type of a handle value, without `@`.
    internal string Handle = "";

    // The closed set of a Tag value, in declared order.
    internal string[] Tags = [];

    // A number: whether it is whole, its unit and its declared range, unbounded without one.
    internal bool Integer;
    internal GesQuantityUnit Unit;
    internal double Lower = double.NegativeInfinity;
    internal double Upper = double.PositiveInfinity;

    // Whether TypeScript holds a whole number as a bigint: without a range or beyond ±(2^53 − 1), as wire records do.
    internal bool Big => Integer && (double.IsInfinity(Lower) || double.IsInfinity(Upper) || Math.Abs(Lower) > 9007199254740991d || Math.Abs(Upper) > 9007199254740991d);

    internal bool IsNumber => Kind is GesSchemaTypeKind.Number or GesSchemaTypeKind.Quantity or GesSchemaTypeKind.Percentage;

    // The party values of a network in declared order.
    internal static List<GesPartyPlan> Of(GesLayoutNetwork network)
    {
        var plans = new List<GesPartyPlan>();
        foreach (var party in network.Parties)
        {
            var type = party.Type;
            var plan = new GesPartyPlan { Name = party.Name, Kind = type.Kind, Unit = type.Unit, Integer = type.Constraints.Integer };
            if (type.Handle is { } handle) plan.Handle = handle.Name;
            if (type.Tags is { } tags) plan.Tags = tags;
            if (type.Constraints.Lower is { } lower) plan.Lower = double.Parse(lower.Value.Canonical, CultureInfo.InvariantCulture);
            if (type.Constraints.Upper is { } upper) plan.Upper = double.Parse(upper.Value.Canonical, CultureInfo.InvariantCulture);
            plans.Add(plan);
        }

        return plans;
    }

    // How a rule reads the value: an optional member of the party values, with the declared range of a number.
    internal GesComputedReach Reach(string text, bool typescript)
    {
        var reach = new GesComputedReach { Text = text, Nullable = true, Integer = Integer, Big = typescript && Big };
        if (IsNumber)
        {
            reach.Lower = Lower;
            reach.Upper = Upper;
        }

        return reach;
    }
}

// A visibility rule that generated code tests (specs/Schemas.md#generated-visibility-rules): the owned handle type, the
// state record the generation holds, and the function's name.
internal sealed class GesRulePlan
{
    internal GesLayoutOwner Owner = null!;
    internal GesResolvedComputed Rule = null!;
    internal string Handle = "";
    internal GesPlanType State = null!;

    // `Is<Type>Visible` in C#, camelCase in Swift and TypeScript; a projection among several views adds `As<Projection>`.
    internal static string Function(GesLayoutOwner owner, bool camel) => (camel ? "is" : "Is") + owner.Handle + (owner.View.Length > 0 ? "As" + owner.View : "") + "Visible";

    // What the rule's expression reads: the state record, `self` and each party value as a member of the party values that the
    // language spells with `member`.
    internal GesComputedRule Computed(List<GesPartyPlan> parties, string stateType, Func<string, string> member, bool camel, bool typescript, string type)
    {
        var rule = new GesComputedRule { Owner = State.Name, StateType = stateType, Rule = Rule, Function = Function(Owner, camel), Class = type };
        foreach (var party in parties) rule.Parties[party.Name] = party.Reach("party." + member(party.Name), typescript);
        return rule;
    }

    // The rules of a network whose state the generation holds as a record: a state that is no root and that no root reaches
    // has no record, and a packed state is a model type, so neither gets a function.
    internal static List<GesRulePlan> Of(GesSchemaLayout layout, GesLayoutNetwork network, List<GesPlanType> types)
    {
        var plans = new List<GesRulePlan>();
        foreach (var owner in network.Owners)
        {
            if (owner.Visibility is not { } rule) continue;
            var handle = layout.Handles.Find(candidate => candidate.Name == owner.Handle);
            if (handle is null || handle.State.Length == 0) continue;
            var state = types.Find(type => !type.IsItem && type.Kind == GesSchemaKind.Schema && type.Name == handle.State && type.Layout.PackedWidth == 0);
            if (state is null) continue;
            plans.Add(new GesRulePlan { Owner = owner, Rule = rule, Handle = owner.Handle, State = state });
        }

        return plans;
    }

    // The rules of every network of the layout.
    internal static List<GesRulePlan> All(GesSchemaLayout layout, List<GesPlanType> types)
    {
        var plans = new List<GesRulePlan>();
        foreach (var network in layout.Networks) plans.AddRange(Of(layout, network, types));
        return plans;
    }

    // Whether the typed ends of a network set the party values: every end of a network with party values does, since the
    // rules and resolvers of any store its side owns read them.
    internal static bool SetsParty(GesLayoutNetwork network) => network.Parties.Length > 0;
}
