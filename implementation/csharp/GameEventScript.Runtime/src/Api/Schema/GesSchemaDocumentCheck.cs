// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// Checks a read document against a schema on the document's nodes, so errors keep their positions. It needs no VM.
internal sealed class GesSchemaDocumentCheck
{
    internal const string MissingField = "document.missingField";
    internal const string UnknownField = "document.unknownField";
    internal const string FieldType = "document.fieldType";
    internal const string OutOfRange = "document.outOfRange";
    internal const string TooDeep = "document.tooDeep";
    internal const string UnexpectedVersion = "document.unexpectedVersion";

    private sealed class Failure(string code, int offset, string path) : Exception(code)
    {
        internal string Code { get; } = code;

        internal int Offset { get; } = offset;

        // The value path of the field that fails, as the value path and generated code name it, such as `units[].name`.
        internal string Path { get; } = path;
    }

    private readonly GesSchemaParameters? _parameters;

    // What each alternative of a union answered and what each form constructed, so nested unions stay linear.
    private readonly Dictionary<(GesResolvedType Type, GesDocumentNode Value), bool> _holds = new();
    private readonly Dictionary<GesDocumentNode, GesDocumentNode> _resolved = new();

    // The alternative that held for each union of several, by the exact path of its value and the union's alternatives, so
    // that converting the checked document takes the alternative the check chose. The exact path names each list element by
    // its index, as `items[2].value`, since the values of an explicit form share the form's position.
    private readonly Dictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType> _chosen = new();

    // Every choice in the order it was made, with the alternative it replaced, so that an alternative that fails takes back
    // the choices of the unions inside it.
    private readonly List<((string Position, GesResolvedType[] Alternatives) Union, GesResolvedType? Replaced)> _choices = new();

    // The unions directly inside each alternative that held, which a cached answer repeats. Each records only its direct
    // unions, whose own cached answers hold the deeper ones, so nesting stores every choice once. A value's exact path
    // follows from the document alone, so a repeated choice keeps its recorded position. `_direct` collects the direct
    // unions of the alternatives being checked until their alternative answers.
    private readonly Dictionary<(GesResolvedType Type, GesDocumentNode Value), Made[]> _made = new();
    private readonly List<Made> _direct = new();

    // The fixed List types of fields whose default fills them, which may be shorter.
    private readonly HashSet<GesResolvedType> _filled = new();

    // How many records of each schema enclose the value being checked, which a recursive List counts against its depth.
    private readonly Dictionary<GesResolvedDeclaration, int> _levels = new();

    // The path of the value being checked, and its exact path with list indices.
    private string _path = "";
    private string _position = "";

    private GesSchemaDocumentCheck(GesSchemaParameters? parameters) => _parameters = parameters;

    internal static void Check(string text, GesDocumentNode root, GesResolvedDeclaration schema, GesSchemaParameters? parameters)
    {
        if (Failing(text, root, schema, parameters) is { } failure)
            throw new GesSchemaException(failure.Code, "", failure.Line, failure.Column, $"The document breaks its schema ({failure.Code}) at line {failure.Line}, column {failure.Column}.");
    }

    // The first error of a document against its schema, with its position and field path, or null.
    internal static GesDocumentException? Failing(string text, GesDocumentNode root, GesResolvedDeclaration schema, GesSchemaParameters? parameters)
        => Failing(text, root, schema, parameters, out _);

    // The first error, or null with the alternative that held for each union of several. A missing field of the root is
    // reported at rootStart: the start of the text for a document, the entry's value for a store entry.
    internal static GesDocumentException? Failing(
        string text,
        GesDocumentNode root,
        GesResolvedDeclaration schema,
        GesSchemaParameters? parameters,
        out IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType> chosen,
        int rootStart = 0)
    {
        if (parameters is not null) GesSchemaBinder.CheckParameters(schema, parameters);
        var check = new GesSchemaDocumentCheck(parameters);
        chosen = check._chosen;
        try
        {
            check.Fields(root, schema, rootStart);
            return null;
        }
        catch (Failure failure)
        {
            var (line, column) = GesDocumentSyntax.Location(text, failure.Offset);
            return new GesDocumentException(failure.Code, line, column, path: failure.Path);
        }
    }

    private Failure Fail(string code, int offset, string? path = null) => new(code, offset, path ?? _path);

    internal static string Join(string path, string name) => path.Length == 0 ? name : path + "." + name;

    // Checks a nested value under its path segment: a field name, or `[]` for the element at an index or, in a handle Map,
    // for the entry of a key.
    private void Under(string segment, Action check, int index = 0, string? key = null)
    {
        var outer = _path;
        var outerPosition = _position;
        _path = segment == "[]" ? outer + segment : Join(outer, segment);
        _position = segment != "[]" ? Join(outerPosition, segment) : key is null ? Element(outerPosition, index) : Entry(outerPosition, key);
        try
        {
            check();
        }
        finally
        {
            _path = outer;
            _position = outerPosition;
        }
    }

    // The exact path of a list element, which converting the checked document follows to the alternatives the check chose.
    internal static string Element(string position, int index) => position + "[" + index.ToString(CultureInfo.InvariantCulture) + "]";

    // The exact path of a handle Map entry, by the canonical text of its key, since a Map orders its keys canonically.
    internal static string Entry(string position, GesHandle key) => Entry(position, key.ToString());

    private static string Entry(string position, string key) => position + "[" + key + "]";

    // A missing field is reported where the value that lacks it starts.
    private void Fields(GesDocumentNode map, GesResolvedDeclaration schema, int start)
    {
        _levels.TryGetValue(schema, out var level);
        _levels[schema] = level + 1;
        try
        {
            CheckFields(map, schema, start);
        }
        finally
        {
            if (level == 0) _levels.Remove(schema);
            else _levels[schema] = level;
        }
    }

    private void CheckFields(GesDocumentNode map, GesResolvedDeclaration schema, int start)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < map.Labels.Length; index++)
        {
            var field = Array.Find(schema.Fields, candidate => candidate.Name == map.Labels[index]);
            if (field is null) throw Fail(UnknownField, map.KeyOffsets[index], Join(_path, map.Labels[index]));
            seen.Add(field.Name);
            Under(field.Name, () => Union(field, map.Children[index]));
        }

        foreach (var field in schema.Fields)
            if (!seen.Contains(field.Name) && field.Default is null && field.Marker != GesSchemaFieldMarker.Optional
                && !Array.Exists(field.Alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Nothing))
                throw Fail(MissingField, start, Join(_path, field.Name));
    }

    private void Union(GesResolvedField field, GesDocumentNode value)
    {
        value = Resolved(value);
        if (field.Marker == GesSchemaFieldMarker.Optional && value.Kind == GesDocumentNodeKind.Nothing) return;
        // A fixed List with a literal default fills a shorter List of its field (specs/Schemas.md#fixed-lists).
        if (field.Alternatives is [{ Exact: true } fixedList] && field.Default is { Kind: not GesSchemaDefaultKind.Field }) _filled.Add(fixedList);
        Union(field.Alternatives, value);
    }

    // The first alternative that holds decides; a single type reports its own error.
    private void Union(GesResolvedType[] alternatives, GesDocumentNode value)
    {
        value = Resolved(value);
        if (alternatives.Length == 1)
        {
            Type(alternatives[0], value);
            return;
        }

        foreach (var alternative in alternatives)
        {
            if (!_holds.TryGetValue((alternative, value), out var holds))
            {
                var mark = _choices.Count;
                var direct = _direct.Count;
                try
                {
                    Type(alternative, value);
                    holds = true;
                    var made = new Made[_direct.Count - direct];
                    _direct.CopyTo(direct, made, 0, made.Length);
                    _made[(alternative, value)] = made;
                }
                catch (Failure)
                {
                    // The next alternative may hold; the unions inside this one chose nothing.
                    Revert(mark);
                }

                _direct.RemoveRange(direct, _direct.Count - direct);
                _holds[(alternative, value)] = holds;
            }
            else if (holds)
            {
                Repeat(_made[(alternative, value)]);
            }

            if (holds)
            {
                Choose((_position, alternatives), alternative);
                _direct.Add(new Made(_position, alternatives, alternative, value));
                return;
            }
        }

        throw Fail(FieldType, value.Start);
    }

    // A union that chose an alternative for a value at its exact path.
    private readonly record struct Made(string Position, GesResolvedType[] Alternatives, GesResolvedType Alternative, GesDocumentNode Value);

    // Repeats the choices of a cached alternative and of the unions inside it.
    private void Repeat(Made[] made)
    {
        foreach (var union in made)
        {
            Choose((union.Position, union.Alternatives), union.Alternative);
            if (_made.TryGetValue((union.Alternative, union.Value), out var inner)) Repeat(inner);
        }
    }

    private void Choose((string Position, GesResolvedType[] Alternatives) union, GesResolvedType alternative)
    {
        _choices.Add((union, _chosen.TryGetValue(union, out var replaced) ? replaced : null));
        _chosen[union] = alternative;
    }

    // Takes back the choices made since the mark, latest first.
    private void Revert(int mark)
    {
        for (var index = _choices.Count - 1; index >= mark; index--)
        {
            var (union, replaced) = _choices[index];
            if (replaced is null) _chosen.Remove(union);
            else _chosen[union] = replaced;
        }

        _choices.RemoveRange(mark, _choices.Count - mark);
    }

    private void Type(GesResolvedType type, GesDocumentNode value)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean: Require(value, value.Kind == GesDocumentNodeKind.Boolean); break;
            case GesSchemaTypeKind.Number:
            case GesSchemaTypeKind.Percentage:
            case GesSchemaTypeKind.Quantity: Number(type, value); break;
            case GesSchemaTypeKind.Point: Spatial(type, value, GesDocumentNodeKind.Point); break;
            case GesSchemaTypeKind.Vector: Spatial(type, value, GesDocumentNodeKind.Vector); break;
            case GesSchemaTypeKind.Box: Box(type, value); break;
            case GesSchemaTypeKind.Disc: Disc(type, value); break;
            case GesSchemaTypeKind.Poly:
                // A document has no geometry literal: a Poly is the List of its points.
                Require(value, value.Kind == GesDocumentNodeKind.List);
                if (type.Max is { } polyMax && value.Children.Length > polyMax) throw Fail(OutOfRange, value.Start);
                for (var index = 0; index < value.Children.Length; index++)
                {
                    var point = value.Children[index];
                    Under("[]", () => Spatial(type, Resolved(point), GesDocumentNodeKind.Point), index);
                }
                break;
            case GesSchemaTypeKind.Tag:
                Require(value, value.Kind == GesDocumentNodeKind.Tag && (type.Tags is null || Array.IndexOf(type.Tags, value.Name) >= 0));
                if (type.Max is { } tagMax && Encoding.UTF8.GetByteCount(value.Name) > tagMax) throw Fail(OutOfRange, value.Start);
                break;
            case GesSchemaTypeKind.Text:
                Require(value, value.Kind == GesDocumentNodeKind.Text);
                if (type.Max is { } textMax && Encoding.UTF8.GetByteCount(value.Name) > textMax) throw Fail(OutOfRange, value.Start);
                break;
            case GesSchemaTypeKind.Bytes:
                Require(value, value.Kind == GesDocumentNodeKind.Bytes);
                if (type.Max is { } bytesMax && value.Bytes.Length > bytesMax) throw Fail(OutOfRange, value.Start);
                break;
            case GesSchemaTypeKind.List:
                Require(value, value.Kind == GesDocumentNodeKind.List);
                if (type.Recursion is { } recursion && value.Children.Length > 0 && _levels.TryGetValue(recursion, out var reached) && reached >= type.Depth) throw Fail(TooDeep, value.Start);
                if (type.Max is { } listMax && value.Children.Length > listMax) throw Fail(OutOfRange, value.Start);
                if (type.Exact && value.Children.Length < type.Max!.Value && !_filled.Contains(type)) throw Fail(OutOfRange, value.Start);
                if (type.Element is { } element)
                {
                    for (var index = 0; index < value.Children.Length; index++)
                    {
                        var item = value.Children[index];
                        Under("[]", () => Union(element, item), index);
                    }
                }
                break;
            case GesSchemaTypeKind.Reference:
                Reference(type, value);
                break;
            case GesSchemaTypeKind.Handle:
                Require(value, value.Kind == GesDocumentNodeKind.Handle);
                Handle(type.Handle!, type.Versioned, value.Name, value.Start);
                break;
            case GesSchemaTypeKind.Map when type.Handle is { } key:
                HandleMap(type, key, value);
                break;
            case GesSchemaTypeKind.Map: Require(value, value.Kind == GesDocumentNodeKind.Map); break;
            case GesSchemaTypeKind.Flags:
                // Each key names a member and each value is a Boolean.
                Require(value, value.Kind == GesDocumentNodeKind.Map);
                for (var index = 0; index < value.Labels.Length; index++)
                {
                    if (Array.IndexOf(type.Tags!, value.Labels[index]) < 0) throw Fail(FieldType, value.KeyOffsets[index]);
                    Require(value.Children[index], Resolved(value.Children[index]).Kind == GesDocumentNodeKind.Boolean);
                }

                break;
            case GesSchemaTypeKind.Range: Require(value, IsForm(value, "range")); break;
            case GesSchemaTypeKind.Series: Require(value, IsForm(value, "series")); break;
            case GesSchemaTypeKind.Dice:
                Require(value, value.Kind == GesDocumentNodeKind.Dice);
                if (type.Max is { } diceMax && value.Rolls.Length > diceMax) throw Fail(OutOfRange, value.Start);
                foreach (var roll in value.Rolls) Numeric(type.Constraints, true, roll, roll, value.Start);
                break;
            case GesSchemaTypeKind.Message: Require(value, value.Kind == GesDocumentNodeKind.Message || IsForm(value, "message")); break;
            case GesSchemaTypeKind.Handler: Require(value, value.Kind == GesDocumentNodeKind.Handler || IsForm(value, "handler")); break;
            default: Require(value, value.Kind == GesDocumentNodeKind.Nothing); break;
        }
    }

    private void Reference(GesResolvedType type, GesDocumentNode value)
    {
        var fields = value;
        if (IsForm(value, "record"))
        {
            // Labels may come in any order.
            var positions = GesLiteralForms.Positions("record", value.Labels);
            Require(value, positions is not null);
            var name = Resolved(value.Children[Array.IndexOf(positions!, 0)]);
            Require(value, name.Kind == GesDocumentNodeKind.Text && name.Name == type.ReferenceName);
            fields = value.Children[Array.IndexOf(positions!, 1)];
        }

        fields = Resolved(fields);
        Require(value, fields.Kind == GesDocumentNodeKind.Map);
        Fields(fields, type.Reference!, value.Start);
    }

    // A handle of the field's type whose id, part and version have the declared forms. An `@Name~` field requires a version
    // or a ref; an `@Name` field takes neither.
    private void Handle(GesResolvedHandle type, bool versioned, string text, int start)
    {
        var handle = GesHandle.Parse(text);
        if (handle.TypeName != type.Name || handle.HasPart != type.HasPart) throw Fail(FieldType, start);

        // A keyed handle writes its version after the part, an attached handle its root's before it.
        if (handle.HasPart && (handle.HasVersion || !handle.Ref.IsNothing) && handle.IsKeyed != type.IsKeyed) throw Fail(FieldType, start);
        HandleKey((type.Root ?? type).Id, handle, false, start);
        if (handle.HasPart) HandleKey(type.Id, handle, true, start);
        var identity = type.VersionOwner;
        if (handle.HasVersion || !handle.Ref.IsNothing)
        {
            // Only an `@Name~` field holds a version or a ref; a type without versions takes neither.
            if (identity.VersionKind == GesHandleVersionKind.None) throw Fail(FieldType, start);
            if (!versioned) throw Fail(UnexpectedVersion, start);
            if (!handle.HasVersion) return;
            if (identity.Revision is { } revision)
            {
                if (handle.Version.ValueKind != GesBytecodeTypeKind.Integer) throw Fail(FieldType, start);
                var number = handle.Version.AsInteger();
                Numeric(revision.Constraints, true, number, number, start);
            }
            else if (handle.Version.ValueKind != GesBytecodeTypeKind.Bytes || handle.Version.AsBytes().Length != (identity.VersionKind == GesHandleVersionKind.Sha1 ? 20 : 32))
                throw Fail(FieldType, start);
        }
        else if (versioned) throw Fail(FieldType, start);
    }

    // The id of a handle, or its part, against the declared key type.
    private void HandleKey(GesResolvedType type, GesHandle handle, bool part, int start)
    {
        var key = part ? handle.Part : handle.Id;
        if (type.Kind == GesSchemaTypeKind.Text)
        {
            if (key.ValueKind != GesBytecodeTypeKind.Text) throw Fail(FieldType, start);
            if (type.Max is { } max && Encoding.UTF8.GetByteCount(key.AsText()) > max) throw Fail(OutOfRange, start);
            return;
        }

        if (key.ValueKind != GesBytecodeTypeKind.Integer) throw Fail(FieldType, start);
        Numeric(type.Constraints, true, key.AsInteger(), key.AsInteger(), start);
    }

    // A handle Map: handle keys of the key type, within the maximum count, and values of the element union.
    private void HandleMap(GesResolvedType type, GesResolvedHandle key, GesDocumentNode value)
    {
        Require(value, value.Kind == GesDocumentNodeKind.Map);
        if (type.Max is { } max && value.Labels.Length > max) throw Fail(OutOfRange, value.Start);
        for (var index = 0; index < value.Labels.Length; index++)
        {
            var offset = value.KeyOffsets.Length > index ? value.KeyOffsets[index] : value.Start;
            if (!value.IsHandleKey(index)) throw Fail(FieldType, offset);
            var label = value.Labels[index];
            var child = value.Children[index];
            Under("[]", () =>
            {
                Under("key", () => Handle(key, false, label, offset));
                Under("value", () => Union(type.Element!, child));
            }, index, GesHandle.Parse(label).ToString());
        }
    }

    private void Number(GesResolvedType type, GesDocumentNode value)
    {
        Require(value, value.Kind == GesDocumentNodeKind.Number);
        var number = value.Number;
        var percent = number.Kind == GesNumberLiteralKind.Percentage;
        Require(value, percent == (type.Kind == GesSchemaTypeKind.Percentage) && number.Unit == type.Unit);
        Numeric(type.Constraints, number.Kind == GesNumberLiteralKind.Integer, number.IntegerValue, number.FloatValue, value.Start);
    }

    // A document has no geometry literal: a Box is the Map of its corners, as Points, or a Record "Box" of them.
    private void Box(GesResolvedType type, GesDocumentNode value)
    {
        var fields = value;
        if (IsForm(value, "record"))
        {
            var positions = GesLiteralForms.Positions("record", value.Labels);
            Require(value, positions is not null);
            var name = Resolved(value.Children[Array.IndexOf(positions!, 0)]);
            Require(value, name.Kind == GesDocumentNodeKind.Text && name.Name == "Box");
            fields = value.Children[Array.IndexOf(positions!, 1)];
        }

        fields = Resolved(fields);
        Require(value, fields.Kind == GesDocumentNodeKind.Map);
        var seen = 0;
        for (var index = 0; index < fields.Labels.Length; index++)
        {
            var corner = fields.Labels[index] switch { "lower" => 1, "upper" => 2, _ => 0 };
            if (corner == 0) throw Fail(UnknownField, fields.KeyOffsets[index], Join(_path, fields.Labels[index]));
            seen |= corner;
            Under(fields.Labels[index], () => Spatial(type, Resolved(fields.Children[index]), GesDocumentNodeKind.Point));
        }

        if (seen != 3) throw Fail(MissingField, value.Start);
    }

    // A Disc is the Map of its centre, a Point, and its radius, a number of the unit, or a Record "Disc" of them.
    private void Disc(GesResolvedType type, GesDocumentNode value)
    {
        var fields = value;
        if (IsForm(value, "record"))
        {
            var positions = GesLiteralForms.Positions("record", value.Labels);
            Require(value, positions is not null);
            var name = Resolved(value.Children[Array.IndexOf(positions!, 0)]);
            Require(value, name.Kind == GesDocumentNodeKind.Text && name.Name == "Disc");
            fields = value.Children[Array.IndexOf(positions!, 1)];
        }

        fields = Resolved(fields);
        Require(value, fields.Kind == GesDocumentNodeKind.Map);
        var seen = 0;
        for (var index = 0; index < fields.Labels.Length; index++)
        {
            var part = fields.Labels[index] switch { "center" => 1, "radius" => 2, _ => 0 };
            if (part == 0) throw Fail(UnknownField, fields.KeyOffsets[index], Join(_path, fields.Labels[index]));
            seen |= part;
            var child = Resolved(fields.Children[index]);
            if (part == 1) Under("center", () => Spatial(type, child, GesDocumentNodeKind.Point));
            else Under("radius", () => Radius(type, child));
        }

        if (seen != 3) throw Fail(MissingField, value.Start);
    }

    // A radius of the Disc's unit, whose magnitude lies within the block's radius, as a disc takes the magnitude, or zero when
    // the block leaves it out.
    private void Radius(GesResolvedType type, GesDocumentNode value)
    {
        Require(value, value.Kind == GesDocumentNodeKind.Number && value.Number.Kind != GesNumberLiteralKind.Percentage && value.Number.Unit == type.Unit);
        var number = value.Number;
        if (type.Axes is not { } axes) return;
        var declared = Array.Find(axes, candidate => candidate.Axis == "radius");
        // long.MinValue has no Int64 magnitude, so it is checked as its binary64 magnitude.
        var integer = number.Kind == GesNumberLiteralKind.Integer && number.IntegerValue != long.MinValue;
        var whole = integer ? Math.Abs(number.IntegerValue) : 0;
        var fraction = Math.Abs(integer ? number.IntegerValue : number.Kind == GesNumberLiteralKind.Integer ? (double)number.IntegerValue : number.FloatValue);
        if (declared is null) Require(value, integer ? whole == 0 : fraction == 0);
        else Numeric(declared.Constraints, integer, whole, fraction, value.Start);
    }

    private void Spatial(GesResolvedType type, GesDocumentNode value, GesDocumentNodeKind kind)
    {
        Require(value, value.Kind == kind && value.Unit == type.Unit);
        if (type.Axes is not { } axes)
        {
            // Without a block the points of a Poly and the centre of a Disc lie in the plane z = 0, as with a block that
            // declares no z.
            if (type.Kind is GesSchemaTypeKind.Poly or GesSchemaTypeKind.Disc) Require(value, value.Z == 0);
            return;
        }

        foreach (var axis in new[] { "x", "y", "z" })
        {
            var component = axis == "x" ? value.X : axis == "y" ? value.Y : value.Z;
            var declared = Array.Find(axes, candidate => candidate.Axis == axis);
            if (declared is null) Require(value, component == 0);
            else Numeric(declared.Constraints, false, 0, component, value.Start);
        }
    }

    private void Numeric(GesResolvedConstraints constraints, bool isInteger, long integer, double number, int start)
    {
        if (constraints.Integer)
        {
            if (!isInteger && (number != Math.Floor(number) || number >= 9223372036854775808d || number < -9223372036854775808d)) throw Fail(FieldType, start);
            if (!isInteger) integer = (long)number;
            isInteger = true;
        }

        if (constraints.Wrapping)
        {
            if (!isInteger && (double.IsNaN(number) || double.IsInfinity(number))) throw Fail(OutOfRange, start);
            return;
        }

        if (Bound(constraints.Lower) is { } lower && Below(isInteger, integer, number, lower)) throw Fail(OutOfRange, start);
        if (Bound(constraints.Upper) is { } upper && Above(isInteger, integer, number, upper)) throw Fail(OutOfRange, start);
    }

    private static bool Below(bool isInteger, long integer, double number, GesSchemaDecimal bound)
        => isInteger ? GesSchemaBinder.Compare(new GesSchemaDecimal(integer, 0), bound) < 0 : number < Binary(bound);

    private static bool Above(bool isInteger, long integer, double number, GesSchemaDecimal bound)
        => isInteger ? GesSchemaBinder.Compare(new GesSchemaDecimal(integer, 0), bound) > 0 : number > Binary(bound);

    private static double Binary(GesSchemaDecimal value) => double.Parse(value.Canonical, CultureInfo.InvariantCulture);

    // A bound whose parameter has no value is not checked.
    private GesSchemaDecimal? Bound(GesResolvedValue? value)
    {
        if (value is null) return null;
        if (!value.IsParameter) return value.Value;
        return _parameters is not null && _parameters.TryGet(value.Parameter, out var bound) ? bound.Number : null;
    }

    // A form counts as the value it constructs; these five the check accepts by their type.
    private GesDocumentNode Resolved(GesDocumentNode value)
    {
        if (value.Kind != GesDocumentNodeKind.Form || value.Name is "record" or "range" or "series" or "message" or "handler") return value;
        if (!_resolved.TryGetValue(value, out var resolved)) _resolved[value] = resolved = GesDocumentReading.Resolve(value);
        return resolved;
    }

    private static bool IsForm(GesDocumentNode value, string name) => value.Kind == GesDocumentNodeKind.Form && value.Name == name;

    private void Require(GesDocumentNode value, bool holds)
    {
        if (!holds) throw Fail(FieldType, value.Start);
    }
}
