// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Generator;

// Translates the checked expressions of computed fields into C#, Swift or TypeScript. A field whose operands binding proves to give the
// bits of the GES virtual machine in plain binary64 becomes one property in the language's own operators (static code); any
// other field keeps the dynamic form, a property over a method that returns the exact GES value with the rules of the
// virtual machine. The helpers of both forms live in one type per generation, `GesComputed`.
internal sealed partial class GesComputedEmitter
{
    private readonly bool _swift;
    private readonly bool _ts;
    private readonly string _helper;
    private readonly IGesComputedAccess _access;
    private readonly List<string> _sums = [];
    private string _owner = "";
    private string _field = "";
    private string _element = "";
    private ElementList _elements;
    private int _held;

    // The local functions of the aggregates over a list of the element that the selector being written holds.
    private List<string> _locals = [];

    // Whether the code being written is the dynamic form, whose TypeScript helpers take other names than the binary64 ones
    // where both exist, since TypeScript has no overloads.
    private bool _value;

    internal GesComputedEmitter(bool swift, string helper, IGesComputedAccess access, bool typescript = false)
    {
        _swift = swift;
        _ts = typescript;
        _helper = helper;
        _access = access;
    }

    // Whether member and helper names are camelCase, as in Swift and TypeScript.
    private bool CamelCase => _swift || _ts;

    // The type of the exact values of the dynamic form.
    private string ValueType => _ts ? _helper + "Value" : _helper + ".Value";

    // The helper type: `GesComputed` in a namespace, otherwise with the suffix of the generation, so that two generations
    // without namespaces can share a module.
    internal static string Helper(string space, string suffix) => space.Length > 0 ? "GesComputed" : "GesComputed" + suffix;

    internal string HelperName => _helper;

    // The member names of a computed field: the property and, in the dynamic form, the method with the exact value.
    internal static string Property(string name, string type, bool swift)
    {
        var pascal = GesSchemaPlanner.Pascal(name);
        if (pascal == type) pascal += "Value";
        return swift ? GesSchemaPlanner.Camel(pascal) : pascal;
    }

    internal static string Method(string name, string type, bool swift) => GesSchemaPlanner.Private(Property(name, type, swift));

    // The properties a type's computed fields add, for the collision check of its members; the names of their methods and helpers
    // can meet no other name.
    internal static void Names(GesResolvedComputed[] computed, string type, bool swift, List<(string, string)> names)
    {
        foreach (var field in computed)
            names.Add((Property(field.Name, type, swift), field.Projection.Length > 0 ? "the rule test of :" + field.Projection : "the computed field " + field.Name));
    }

    // The type of a computed field's property: binary64 for numbers and percentage ratios, the type of an integer by its proven
    // range (specs/Schemas.md#integer-types), the runtime's type for a spatial value, optional when the field is.
    private string PropertyType(GesResolvedComputed field)
    {
        if (field.Kind == GesSchemaTypeKind.Boolean) return _ts ? "boolean" : _swift ? "Bool" : "bool";
        var type = SpatialType(field.Kind)
            ?? (_ts ? Big(field) ? "bigint" : "number" : !field.Integer ? _swift ? "Double" : "double" : !_swift ? "long" : Narrow(field) ? "Int" : "Int64");
        return type + (!field.Optional ? "" : _ts ? " | undefined" : "?");
    }

    // Whether TypeScript holds the integer as a bigint; only a range within ±(2^53 − 1) is a number.
    private bool Big(GesResolvedComputed field) => _ts && field.Integer && !Safe(field.Range);

    private static bool Safe(GesWholeRange range) => range.Lower > -(long)Limit && range.Upper < (long)Limit;

    // Whether Swift holds the integer as an Int, which a model does where the range lies within Int32.
    private bool Narrow(GesResolvedComputed field) => _swift && _access.NarrowIntegers && field.Range.Lower >= int.MinValue && field.Range.Upper <= int.MaxValue;

    // The integer of an exact value as the type of the property; an Int holds its bounds where a model holds values outside
    // their ranges, rather than trapping on a 32-bit platform.
    private string WholeNumber(GesResolvedComputed field, string value)
    {
        var integer = Call(field.Optional ? "OptionalWholeNumber" : "WholeNumber", value);
        return !_swift || !Narrow(field) ? integer : field.Optional ? integer + ".map { Int(clamping: $0) }" : $"Int(clamping: {integer})";
    }

    // The runtime type of a spatial schema type, or null for another one.
    internal static string? SpatialType(GesSchemaTypeKind kind) => kind switch
    {
        GesSchemaTypeKind.Vector => "GesVector",
        GesSchemaTypeKind.Point => "GesPoint",
        GesSchemaTypeKind.Box => "GesBox",
        GesSchemaTypeKind.Disc => "GesDisc",
        GesSchemaTypeKind.Poly => "GesPoly",
        _ => null
    };

    // Whether any computed field of the types holds or reads a spatial value, which the spatial helpers serve.
    internal static bool UsesSpatial(IEnumerable<GesResolvedComputed[]> types)
    {
        foreach (var computed in types)
            foreach (var field in computed)
                if (field.IsSpatial || Spatial(field.Expression)) return true;
        return false;
    }

    // Whether any computed field of the types is an integer, which the conversions to one serve.
    internal static bool UsesIntegers(IEnumerable<GesResolvedComputed[]> types)
    {
        foreach (var computed in types)
            foreach (var field in computed)
                if (field.Integer) return true;
        return false;
    }

    // Whether an expression holds a spatial value anywhere.
    internal static bool Spatial(GesComputedNode node)
    {
        if (node.Type is GesComputedType.Vector or GesComputedType.Point or GesComputedType.Box or GesComputedType.Disc or GesComputedType.Poly
            || node.Op == GesComputedOp.Part && !IsTemporal(node.Children[0].Type) || node.Op == GesComputedOp.PointCount) return true;
        foreach (var child in node.Children)
            if (Spatial(child)) return true;
        return false;
    }

    // Whether any computed field of the types needs the exact values of the dynamic form.
    internal bool NeedsValues(IEnumerable<(string Owner, GesResolvedComputed[] Computed)> types)
    {
        foreach (var (owner, computed) in types)
            foreach (var field in computed)
                if (Analyze(owner, field) is null) return true;
        return false;
    }

    // The exact GES value of a computed field of a record, which conversions to GES values read.
    internal string ValueOf(string record, string owner, GesResolvedComputed field)
    {
        if (Analyze(owner, field) is null) return $"{record}.{Method(field.Name, owner, CamelCase)}()";
        var property = $"{record}.{Member(Property(field.Name, owner, CamelCase))}";
        return Call(field.Kind == GesSchemaTypeKind.Percentage ? "ReadPercentage" : "Read", property);
    }

    // Writes the properties and helper methods of a type's computed fields.
    internal void Members(GesSchemaPlanner.Code code, string owner, GesResolvedComputed[] computed, string access)
    {
        foreach (var field in computed)
        {
            _owner = owner;
            _field = Property(field.Name, owner, CamelCase);
            _element = "";
            _sums.Clear();
            code.Blank();
            if (Analyze(owner, field) is { } facts) Static(code, field, facts, access);
            else Dynamic(code, owner, field, access);
            foreach (var body in _sums)
            {
                code.Blank();
                foreach (var line in body.Split('\n')) code.Line(line);
            }
        }
    }

    private static string Absent(GesResolvedComputed field) => field.Kind == GesSchemaTypeKind.Boolean
        ? "false where the expression gives nothing, as a script record reads it"
        : field.Optional ? "absent where the expression gives nothing"
        : field.Integer ? "a whole number, never absent"
        : field.Kind == GesSchemaTypeKind.Poly ? "without points where the expression gives nothing"
        : field.IsSpatial ? "with NaN parts where the expression gives nothing" : "NaN where the expression gives nothing";

    // The source spelling of the expression, as the formatter prints it.
    internal static string Spelling(GesResolvedComputed field) => GesSchemaFormatter.Expression(field.Syntax.Computed!);

    internal static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private void Summary(GesSchemaPlanner.Code code, GesResolvedComputed field)
    {
        var spelling = Spelling(field);
        if (_ts)
        {
            // A comment ends at the first `*/`, which a division by a product could spell.
            spelling = spelling.Replace("*/", "*\\/");
            code.Line(field.Projection.Length > 0
                ? $"/** Whether this entry passes the rule of `:{field.Projection}`, `{spelling}`; false where the rule gives nothing. */"
                : $"/** `{field.Name}` computed by `{spelling}`; {Absent(field)}. */");
            return;
        }

        if (field.Projection.Length > 0)
        {
            code.Line(_swift
                ? $"/// Whether this entry passes the rule of `:{field.Projection}`, `{spelling}`; false where the rule gives nothing."
                : $"/// <summary>Whether this entry passes the rule of <c>:{Escape(field.Projection)}</c>, <c>{Escape(spelling)}</c>; false where the rule gives nothing.</summary>");
            return;
        }

        code.Line(_swift
            ? $"/// `{field.Name}` computed by `{spelling}`; {Absent(field)}."
            : $"/// <summary><c>{Escape(field.Name)}</c> computed by <c>{Escape(spelling)}</c>; {Absent(field)}.</summary>");
    }

    private string Camel(string name)
    {
        if (!_ts) return _swift ? GesSchemaPlanner.Camel(name) : name;

        // A static `length` would clash with that of every class, and a value helper takes its own name beside a binary64 one.
        if (name == "Length") return "vectorLength";
        return GesSchemaPlanner.Camel(name) + (_value && ValueNames.Contains(name) ? "Value" : "");
    }

    // The helpers of the dynamic form that share their name with a binary64 helper in C# and Swift.
    private static readonly HashSet<string> ValueNames = new(StringComparer.Ordinal)
    {
        "Equal", "And", "Or", "Not", "Abs", "Clamp", "Power", "SquareRoot", "CubeRoot", "Sine", "Cosine", "Tangent", "Arcsine", "Arccosine",
        "Arctangent", "Hypotenuse", "Exponential", "Logarithm", "Floor", "Ceiling", "Truncate", "RoundHalfEven", "RoundHalfUp", "RoundHalfDown",
        "Radians", "Degrees"
    };

    // An operand that the helper evaluates only when it chooses it: a TypeScript function, a Swift autoclosure or C# text.
    private string Lazy(string operand) => _ts ? "() => " + operand : operand;

    private string Call(string name, params string[] arguments) => $"{_helper}.{Camel(name)}({string.Join(", ", arguments)})";

    // Whether generated code evaluates an operand only when it is chosen. Swift helpers take it as an autoclosure; C# has no lazy
    // parameter, so its code holds the deciding value in a switch and evaluates the operand only in the arm that chooses it. A
    // literal costs no more than the test that would skip it and keeps the helper call.
    private bool Held(GesComputedNode operand) => !_swift && !_ts && operand.Op != GesComputedOp.Literal;

    // The name of the value a C# switch holds and the text of the operand it chooses, emitted one level deeper so that nested
    // switches name their own values.
    private (string Name, string Operand) Hold(Func<string> operand)
    {
        var name = "_held" + _held.ToString(CultureInfo.InvariantCulture);
        _held++;
        try
        {
            return (name, operand());
        }
        finally
        {
            _held--;
        }
    }

    // A member name as the language spells it, with Swift keywords escaped.
    private string Member(string name) => _swift && GesSwiftEmitter.Keywords.Contains(name) ? "`" + name + "`" : name;

    // A read of a path from a record (empty root for the record itself in a property) or from a list element.
    private string Root(GesComputedNode node, string root) => node.Op == GesComputedOp.Item ? "item" : root;

    // A list whose elements a selector reads, by the schema its path starts at.
    private readonly struct ElementList(string owner, string[] path)
    {
        internal string Owner { get; } = owner;

        internal string[] Path { get; } = path;
    }

    // The list an aggregate reads: a list of the record, or within a selector one of its element or the element itself, which
    // an empty last segment of the path names.
    private (GesComputedReach Reach, ElementList List) Source(GesComputedNode source, string root, string owner, string element, ElementList elements)
    {
        if (source.Op != GesComputedOp.Item) return (_access.Reach(root, owner, source.Path), new ElementList(owner, source.Path));
        if (source.Path.Length > 0) return (_access.Reach("item", element, source.Path), new ElementList(element, source.Path));
        return (_access.Element("item", elements.Owner, elements.Path), new ElementList(elements.Owner, [.. elements.Path, ""]));
    }

    private (GesComputedReach Reach, ElementList List) Source(GesComputedNode source, string root) => Source(source, root, _owner, _element, _elements);

    // Writes the selector of an aggregate over a list, whose own aggregates over a list of the element become local functions
    // beside it, since only they see the element.
    private (string Value, List<string> Locals) Selector(ElementList list, Func<string> selector)
    {
        var (element, elements, locals) = (_element, _elements, _locals);
        (_element, _elements, _locals) = (_access.ElementOwner(list.Owner, list.Path), list, []);
        try
        {
            return (selector(), _locals);
        }
        finally
        {
            (_element, _elements, _locals) = (element, elements, locals);
        }
    }

    // Adds the body of an aggregate over a list as a helper method of the record, or over a list of an element as a local
    // function of the selector's loop, and gives the call. `body` holds the lines between the braces.
    private string Helper(string kind, string type, bool local, List<string> body)
    {
        var name = local ? (CamelCase ? "item" : "Item") + kind + _locals.Count.ToString(CultureInfo.InvariantCulture) : GesSchemaPlanner.Private(_field, kind + _sums.Count.ToString(CultureInfo.InvariantCulture));
        var head = !local ? HelperHead(name, type) : _ts ? $"const {name} = (): {type} => {{" : _swift ? $"func {name}() -> {type} {{" : $"{type} {name}()";
        var text = new StringBuilder(head + "\n");
        if (!CamelCase) text.Append("{\n");
        foreach (var line in body) text.Append(line.Length == 0 ? "\n" : "    " + line + "\n");
        text.Append(local && _ts ? "};" : "}");
        (local ? _locals : _sums).Add(text.ToString());
        return local ? name + "()" : HelperCall(name);
    }

    // A count, `any` or `all` with a condition as a helper that stops where the result is known: an `int` count, Swift's `Int`
    // and a TypeScript number, or a Boolean, in the static and the dynamic form. The condition is plain Boolean code.
    private string Selected(GesComputedNode node, string list, string condition, int precedence, List<string> locals)
    {
        if (node.Op == GesComputedOp.All) condition = precedence < 10 ? "!(" + condition + ")" : "!" + condition;

        // A trailing closure may not stand bare in a Swift loop's condition.
        if (_swift && condition.Contains('{')) condition = "(" + condition + ")";
        var item = Variable("item", condition, locals);
        var end = _swift ? "" : ";";
        var (kind, type) = node.Op switch
        {
            GesComputedOp.Count => ("Count", _ts ? "number" : _swift ? "Int" : "int"),
            GesComputedOp.Any => ("Any", _ts ? "boolean" : _swift ? "Bool" : "bool"),
            _ => ("All", _ts ? "boolean" : _swift ? "Bool" : "bool")
        };
        var found = node.Op switch
        {
            GesComputedOp.Count => _ts || _swift ? "count += 1" + end : "count++;",
            GesComputedOp.Any => "return true" + end,
            _ => "return false" + end
        };
        var body = new List<string>();
        if (node.Op == GesComputedOp.Count) body.Add((_ts ? "let" : "var") + " count = 0" + end);
        var loop = _ts ? $"for (const {item} of {list})" : _swift ? $"for {item} in {list}" : $"foreach (var {item} in {list})";
        if (locals.Count == 0 && _swift) body.Add($"{loop} where {condition} {{ {found} }}");
        else if (locals.Count == 0) body.AddRange(_ts ? [$"{loop} if ({condition}) {found}"] : [loop, $"    if ({condition}) {found}", ""]);
        else
        {
            if (CamelCase) body.Add(loop + " {");
            else body.AddRange([loop, "{"]);
            body.AddRange(Loop(locals, _swift ? $"if {condition} {{ {found} }}" : $"if ({condition}) {found}"));
            body.Add("}");
            if (!CamelCase) body.Add("");
        }

        body.Add("return " + (node.Op switch { GesComputedOp.Count => "count", GesComputedOp.Any => "false", _ => "true" }) + end);
        return Helper(kind, type, false, body);
    }

    // The name of a loop variable, `_` where the loop's code does not read it.
    private string Variable(string item, string code, List<string> locals) => CamelCase && !Names(code, item) && !locals.Exists(local => Names(local, item)) ? "_" : item;

    // Whether code reads the loop variable, rather than a member or a tag of its name, which Swift and TypeScript otherwise report as unused.
    private static bool Names(string code, string item)
    {
        for (var index = code.IndexOf(item, StringComparison.Ordinal); index >= 0; index = code.IndexOf(item, index + 1, StringComparison.Ordinal))
        {
            var next = index + item.Length;
            if ((index == 0 || !IsNamePart(code[index - 1]) && code[index - 1] is not ('.' or '"')) && (next == code.Length || !IsNamePart(code[next]))) return true;
        }

        return false;
    }

    private static bool IsNamePart(char character) => char.IsLetterOrDigit(character) || character == '_';

    // The lines of a loop's body: the local functions of its selector, then the statements.
    private List<string> Loop(List<string> locals, params string[] statements)
    {
        var lines = new List<string>();
        foreach (var local in locals)
        {
            foreach (var line in local.Split('\n')) lines.Add(line.Length == 0 ? "" : "    " + line);
            if (!_ts) lines.Add("");
        }

        foreach (var statement in statements) lines.Add("    " + statement);
        return lines;
    }

    private string Owner(GesComputedNode node) => node.Op == GesComputedOp.Item ? _element : _owner;

    private static string Join(string root, string member) => root.Length == 0 ? member : root + "." + member;

    private static bool IsIdentity(GesComputedType type) => type is GesComputedType.Tag or GesComputedType.Handle;

    // `=` or `<>` of two tags or two handles: the conditions under which both operands are present, and the comparison of the
    // present values. A closed Tag is held as its index in C# and Swift wire records, and as its name in Swift models and
    // TypeScript; tags of two sets compare through the members they share. Handles compare their identity, as their
    // generated types do. `guarded` leaves out the conditions that `has value` around the comparison proves.
    private (List<string> Present, string Compared, int Precedence) Identity(GesComputedNode node, string root, bool guarded)
    {
        var equal = node.Op == GesComputedOp.Equal;
        var present = new List<string>();
        var roots = node.Children[0].Op == GesComputedOp.Meta || node.Children[1].Op == GesComputedOp.Meta;
        var a = IdentityOperand(node.Children[0], root, guarded, present) + (roots ? "." + RootKey(node.Children[0]) : "");
        var b = IdentityOperand(node.Children[1], root, guarded, present) + (roots ? "." + RootKey(node.Children[1]) : "");
        if (node.Children[0].Type == GesComputedType.Handle)
        {
            if (roots)
            {
                // The root of a handle: the ids of both sides, since a root has no part.
                var text = node.Children[0].Handle!.Id.Kind == GesSchemaTypeKind.Text;
                if (_swift && text) return (present, (equal ? "" : "!") + a + ".utf8.elementsEqual(" + b + ".utf8)", equal ? 10 : 9);
                return (present, a + (_ts ? equal ? " === " : " !== " : equal ? " == " : " != ") + b, 5);
            }

            if (_ts) return (present, (equal ? "" : "!") + a + ".equals(" + b + ")", equal ? 10 : 9);
            return (present, a + (equal ? " == " : " != ") + b, 5);
        }

        var left = node.Children[0];
        var right = node.Children[1];
        if (left.Tags is null && right.Tags is null)
            return (present, string.Equals((string)left.Literal.Shape!, (string)right.Literal.Shape!, StringComparison.Ordinal) == equal ? "true" : "false", 10);
        var symbol = _ts ? equal ? " === " : " !== " : equal ? " == " : " != ";
        if (left.Tags is null || right.Tags is null)
        {
            var field = left.Tags is null ? right : left;
            var value = left.Tags is null ? b : a;
            var name = (string)(left.Tags is null ? left : right).Literal.Shape!;
            return (present, TagValue(value) + symbol + TagConstant(field.Tags!, name), 5);
        }

        if (_access.TagNames || SameTags(left.Tags, right.Tags)) return (present, TagValue(a) + symbol + TagValue(b), 5);

        // Different sets in index form: equal where both hold one of the shared tags.
        var shared = new List<string>();
        foreach (var tag in left.Tags)
            if (Array.IndexOf(right.Tags, tag) >= 0) shared.Add($"{TagValue(a)} == {TagConstant(left.Tags, tag)} && {TagValue(b)} == {TagConstant(right.Tags, tag)}");
        var any = string.Join(" || ", shared);
        return equal ? (present, any, shared.Count > 1 ? 3 : 4) : (present, "!(" + any + ")", 9);
    }

    // The id of an operand where one of the two is the root of a handle: the root's id, or a root handle's own.
    private string RootKey(GesComputedNode operand) => operand.Op == GesComputedOp.Meta ? MetaKey(operand) : IdMember(operand.Identified.Handle!);

    // The value of an operand of a tag or handle comparison, for a root the handle it belongs to; the conditions of its presence
    // are added to `present`.
    private string IdentityOperand(GesComputedNode operand, string root, bool guarded, List<string> present)
    {
        if (operand.Op == GesComputedOp.Literal) return "";
        operand = operand.Identified;
        var reach = ReachOf(operand, root);
        foreach (var (step, condition) in reach.Conditions)
            if (!guarded || step >= operand.Present) present.Add(condition);
        if (!reach.Nullable) return reach.Text;

        // An optional model member is unwrapped where `has value` has not proven the whole path present already.
        if (!guarded || operand.Present < operand.Path.Length) present.Add(reach.Text + NotNull);
        var whole = reach.Text.Contains('?') ? "(" + reach.Text + ")" : reach.Text;
        return _swift || _ts ? whole + "!" : whole + ".Value";
    }

    // A closed Tag as its index or its name.
    private string TagValue(string member) => _ts ? member : _swift ? member + ".rawValue" : "(int)" + member;

    private string TagConstant(string[] tags, string name)
        => _access.TagNames ? "\"" + name + "\"" : Array.IndexOf(tags, name).ToString(CultureInfo.InvariantCulture);

    private static bool SameTags(string[] a, string[] b)
    {
        if (a.Length != b.Length) return false;
        for (var index = 0; index < a.Length; index++)
            if (!string.Equals(a[index], b[index], StringComparison.Ordinal)) return false;
        return true;
    }
}

// What a path reaches: the member text, the presence flags of the optional fields on it (wire records), whether the text gives
// an optional value (models), a computed field it ends at, and what the field holds as declared.
internal sealed class GesComputedReach
{
    internal string Text = "";

    // A presence flag per optional field on the path, with the index of that field.
    internal List<(int Step, string Condition)> Conditions = [];

    // Whether the text gives an optional value: an optional field, or a field behind an optional one.
    internal bool Nullable;

    // Whether that optional value is a required field behind an optional one, whose Swift chain must end before a call on it.
    internal bool Chained;

    // The schema and name of a computed field at the end of the path, where Text names the record that holds it.
    internal string ComputedOwner = "";
    internal string ComputedName = "";

    // Whether the field holds an Int64, and the closed range it declares, unbounded without one.
    internal bool Integer;

    // Whether TypeScript holds the integer as a bigint, which binary64 code converts with Number.
    internal bool Big;
    internal double Lower = double.NegativeInfinity;
    internal double Upper = double.PositiveInfinity;

    // The largest element count of a list, unbounded without a max.
    internal double MaxCount = double.PositiveInfinity;
}

// How generated code reaches the fields that computed expressions read. Paths start at the record (an empty root, `self` or
// `this`) or at a list element (`item`, whose owner is its schema, or empty for a number).
internal interface IGesComputedAccess
{
    // What a path from a record of the owner reaches.
    GesComputedReach Reach(string root, string owner, string[] path);

    // A list element that is no record, named `root`, of the list at the path, whose empty segment names the elements of a list.
    GesComputedReach Element(string root, string owner, string[] path);

    // The schema of a list's elements, or empty for others.
    string ElementOwner(string owner, string[] path);

    // The computed fields of a schema.
    GesResolvedComputed[] Computed(string owner);

    // Whether Swift holds an integer within Int32 as an Int, as in models, rather than every integer as an Int64.
    bool NarrowIntegers { get; }

    // Whether a closed Tag is held as its name, as in Swift models and TypeScript, rather than as its index in the set.
    bool TagNames { get; }
}
