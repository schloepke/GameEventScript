// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// A visibility rule as generated code tests it (specs/Schemas.md#generated-visibility-rules): a static function of the
// network that reads the state record, the entry's handle `self` and the party values, with the same static analysis as
// computed fields.
internal sealed class GesComputedRule
{
    // The state's record type as the layout names it, and as the parameter of static helpers spells it.
    internal string Owner = "";
    internal string StateType = "";
    internal GesResolvedComputed Rule = null!;
    internal string Function = "";

    // The parameter names of the state, the handle and the party values.
    internal string State = "state";
    internal string Handle = "handle";

    // The type that holds the function and its helpers, which TypeScript names to call a static helper.
    internal string Class = "";

    // How the rule reads each party value, by name.
    internal Dictionary<string, GesComputedReach> Parties = [];

    // Whether the rule reads a node of the operation anywhere, such as `self` or a party value.
    internal bool Reads(GesComputedOp op) => Reads(Rule.Expression, op);

    private static bool Reads(GesComputedNode node, GesComputedOp op)
    {
        if (node.Op == op) return true;
        foreach (var child in node.Children)
            if (Reads(child, op)) return true;
        return false;
    }
}

internal sealed partial class GesComputedEmitter
{
    // The rule being written, or null while a record's computed fields are.
    private GesComputedRule? _rule;

    // Whether a rule keeps the dynamic form, which the helper's exact values serve.
    internal bool IsDynamic(GesComputedRule rule)
    {
        _rule = rule;
        try
        {
            return RuleIsDynamic(rule);
        }
        finally
        {
            _rule = null;
        }
    }

    // The Boolean expression a rule function returns, true only where the rule is true, and in `helpers` the static methods
    // its sums and polygons need.
    internal string Rule(GesComputedRule rule, List<string> helpers)
    {
        _rule = rule;
        _owner = rule.Owner;
        _field = rule.Function;
        _element = "";
        _sums.Clear();
        try
        {
            string text;
            if (!RuleIsDynamic(rule)) text = Emit(rule.Rule.Expression, Want.Plain, rule.State).Value;
            else
            {
                _value = true;
                try
                {
                    text = Call("IsTrue", Expression(rule.Rule.Expression, rule.State));
                }
                finally
                {
                    _value = false;
                }
            }

            helpers.AddRange(_sums);
            _sums.Clear();
            return text;
        }
        finally
        {
            _rule = null;
        }
    }

    // A rule takes the dynamic form where binding cannot prove binary64 to give the bits of the virtual machine.
    private bool RuleIsDynamic(GesComputedRule rule)
    {
        if (Spatial(rule.Rule.Expression)) return true;
        var analysis = new Analysis(rule.Owner);
        Analyze(rule.Rule.Expression, analysis);
        return analysis.Risky;
    }

    // What a read reaches: a path of the record or of a list element, or in a rule the entry's handle or a party value.
    private GesComputedReach ReachOf(GesComputedNode node, string root) => node.Op switch
    {
        GesComputedOp.Self => new GesComputedReach { Text = _rule!.Handle },
        GesComputedOp.Party => _rule!.Parties[node.Path[0]],
        GesComputedOp.Meta => MetaReach(node, root),
        GesComputedOp.Item when node.Path.Length == 0 && _element.Length == 0 => _access.Element("item", _elements.Owner, _elements.Path),
        _ => _access.Reach(Root(node, root), Owner(node), node.Path)
    };

    // The whole number a meta member gives, with the range its key declares.
    private GesComputedReach MetaRange(GesComputedNode node)
    {
        var constraints = node.Children[0].Handle!.Id.Constraints;
        return new GesComputedReach
        {
            Integer = true,
            Big = _ts,
            Lower = constraints.Lower is { } lower ? double.Parse(lower.Value.Canonical, CultureInfo.InvariantCulture) : double.NegativeInfinity,
            Upper = constraints.Upper is { } upper ? double.Parse(upper.Value.Canonical, CultureInfo.InvariantCulture) : double.PositiveInfinity
        };
    }

    // A Number meta member of a handle: a member of the generated handle type, optional where the handle is.
    private GesComputedReach MetaReach(GesComputedNode node, string root)
    {
        var handle = node.Identified;
        var reach = ReachOf(handle, root);
        var key = MetaKey(node);
        var text = reach.Text;
        if (reach.Nullable)
        {
            text = (text.Contains('?') ? "(" + text + ")" : text) + "?." + key;
            if (_swift) text = "(" + text + ")";
        }
        else text += "." + key;
        var range = MetaRange(node);
        return new GesComputedReach { Text = text, Conditions = reach.Conditions, Nullable = reach.Nullable, Integer = true, Big = range.Big, Lower = range.Lower, Upper = range.Upper };
    }

    // The member of a generated handle type that holds the key a meta member reads: the part, or the id, which a type with a root
    // and a part holds in its root and one without a part as its own. For `@root` it is the root's id, which names the root.
    private string MetaKey(GesComputedNode node)
    {
        if (node.Path[0] == "part") return CamelCase ? "part" : "Part";
        var rooted = node.Identified.Handle!.HasPart;
        return (rooted ? CamelCase ? "root." : "Root." : "") + IdMember(node.Identified.Handle!);
    }

    // The member of a generated handle type that holds its id: the canonical text of an id of several values, else the id.
    private string IdMember(GesResolvedHandle handle)
    {
        while (handle.Root is { } root) handle = root;
        return handle.Id.IdForm is not null ? CamelCase ? "idText" : "IdText" : CamelCase ? "id" : "Id";
    }

    // The record that the sums and polygons of a property read, and in a rule the state parameter.
    private string RecordRoot => _rule is { } rule ? rule.State : _swift ? "self" : "this";

    // The first line of a helper method that returns the type: an instance method of the record, or in a rule a static
    // method that takes the state.
    private string HelperHead(string name, string type)
    {
        if (_rule is not { } rule) return _ts ? $"private {name}(): {type} {{" : _swift ? $"private func {name}() -> {type} {{" : $"private {type} {name}()";
        if (_ts) return $"private static {name}({rule.State}: {rule.StateType}): {type} {{";
        return _swift ? $"private static func {name}(_ {rule.State}: {rule.StateType}) -> {type} {{" : $"private static {type} {name}(in {rule.StateType} {rule.State})";
    }

    private string HelperCall(string name)
    {
        if (_rule is { } rule) return (_ts ? rule.Class + "." : "") + name + "(" + rule.State + ")";
        return (_ts ? "this." : "") + name + "()";
    }
}
