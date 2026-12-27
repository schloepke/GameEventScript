// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Vm;

// Checks a value against a schema directly, without printing it as a document and reading it back: a resolver's state answer
// and a committed state (specs/HostRuntime.md#handles). It accepts exactly the values whose printed document
// GesSchemaDocumentCheck accepts: both share the rules of GesSchemaRules, this check sees a value as the document reading of its
// printed text would see it (a Nothing-valued number as Nothing, a geometry value as the Map or List of its parts), and a value
// the document printer cannot print fails. It records the alternative each union of several chose under the same exact paths,
// so that GesSchemaValues.DocumentShapes shapes the checked value as it shapes a checked document.
internal sealed class GesSchemaValueCheck
{
    private sealed class Failure(string code) : Exception(code)
    {
        internal string Code { get; } = code;
    }

    // One step from the checked root to the value being checked: a field name, a list index or a handle Map entry and its key
    // or value, or the details of a failure. Paths and exact positions are built from these only when a union chooses or a check
    // fails.
    private readonly record struct Step(string? Name, int Index, GesHandle? Key, bool IsDetails = false);

    private readonly List<Step> _steps = new();

    // What each alternative of a union answered for a container value, and the unions it chose directly, so nested unions stay
    // linear. A value may occur at several places, so the positions of the unions follow the container's own.
    private readonly Dictionary<Attempt, Made[]?> _held = new();
    private readonly List<Made> _direct = new();

    private readonly Dictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType> _chosen = new();
    private readonly List<((string Position, GesResolvedType[] Alternatives) Union, GesResolvedType? Replaced)> _choices = new();

    private readonly HashSet<GesResolvedType> _filled = new();
    private readonly Dictionary<GesResolvedDeclaration, int> _levels = new();

    // The schemas whose recursive Lists the check has met, and how many Records of each enclose the value being checked; null
    // when that has changed.
    private readonly List<GesResolvedDeclaration> _recursions = new();
    private string? _depths = "";

    // The names of the schema set, which a type value must name.
    private readonly GesFileScope _scope;

    private GesSchemaValueCheck(GesFileScope scope) => _scope = scope;

    // A container by its storage, which an immutable value shares between its copies, checked at the depth of its recursive Lists.
    private readonly struct Attempt(GesResolvedType type, object value, string depths) : IEquatable<Attempt>
    {
        private readonly GesResolvedType _type = type;
        private readonly object _value = value;
        private readonly string _depths = depths;

        public bool Equals(Attempt other) => ReferenceEquals(_type, other._type) && ReferenceEquals(_value, other._value) && _depths == other._depths;

        public override bool Equals(object? other) => other is Attempt attempt && Equals(attempt);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(_type), RuntimeHelpers.GetHashCode(_value), _depths);
    }

    // A union that chose an alternative for a value at its exact position, or in _held at that behind the container's.
    private readonly record struct Made(string Position, GesResolvedType[] Alternatives, GesResolvedType Alternative, Attempt? Attempt);

    // The first error of the fields of a Record or Map against the schema, as a wire error with the code of the document check
    // and the value path of the field that fails, or null with the alternative each union of several chose.
    internal static GesWireException? Failing(
        GesValueMap fields,
        GesResolvedDeclaration schema,
        out IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType> chosen)
    {
        var check = new GesSchemaValueCheck(schema.Scope);
        chosen = check._chosen;
        try
        {
            check.Fields(fields, schema);
            return null;
        }
        catch (Failure failure)
        {
            return new GesWireException(failure.Code, check.Path());
        }
    }

    // Whether a value fits one type whose check depends on nothing around it.
    internal static bool Holds(GesResolvedType type, GesValue value, GesFileScope scope)
    {
        try
        {
            new GesSchemaValueCheck(scope).Type(type, value);
            return true;
        }
        catch (Failure)
        {
            return false;
        }
    }

    // The place of the first error Failing reports, as far as a change path reaches (specs/HostRuntime.md#change-paths): it
    // ends at a List inside a List, at a Map and at a failure.
    internal static IReadOnlyList<GesChangePathStep> FailingPlace(GesValueMap fields, GesResolvedDeclaration schema)
    {
        var check = new GesSchemaValueCheck(schema.Scope);
        try
        {
            check.Fields(fields, schema);
            return [];
        }
        catch (Failure)
        {
            var place = new List<GesChangePathStep>();
            foreach (var step in check._steps)
            {
                if (step.IsDetails) break;
                if (step.Name is { } name) place.Add(new GesChangePathStep(name, 0));
                else if (step.Key is null && place.Count > 0 && place[^1].Index == 0) place[^1] = new GesChangePathStep(place[^1].Name, step.Index + 1);
                else break;
            }

            return place;
        }
    }

    private Failure Fail(string code) => new(code);

    private void Fields(GesValueMap map, GesResolvedDeclaration schema)
    {
        _levels.TryGetValue(schema, out var level);
        _levels[schema] = level + 1;
        _depths = null;
        try
        {
            CheckFields(map, schema);
        }
        finally
        {
            if (level == 0) _levels.Remove(schema);
            else _levels[schema] = level;
            _depths = null;
        }
    }

    private void CheckFields(GesValueMap map, GesResolvedDeclaration schema)
    {
        var seen = 0;
        for (var index = 0; index < map.Length; index++)
        {
            var key = map.KeyValueAt(index);
            var field = key.ValueKind == GesBytecodeTypeKind.Text ? Find(schema, key.AsText()) : null;
            if (field is null)
            {
                _steps.Add(new Step(key.ValueKind == GesBytecodeTypeKind.Text ? key.AsText() : key.ToString(), 0, null));
                throw Fail(GesSchemaRules.UnknownField);
            }

            seen++;
            _steps.Add(new Step(field.Name, 0, null));
            Union(field, map.ValueAt(index));
            _steps.RemoveAt(_steps.Count - 1);
        }

        if (seen == schema.Fields.Length) return;
        foreach (var field in schema.Fields)
        {
            if (map.Get(field.Name) is null && GesSchemaRules.Required(field))
            {
                _steps.Add(new Step(field.Name, 0, null));
                throw Fail(GesSchemaRules.MissingField);
            }
        }
    }

    private static GesResolvedField? Find(GesResolvedDeclaration schema, string name)
    {
        foreach (var field in schema.Fields)
            if (string.Equals(field.Name, name, StringComparison.Ordinal)) return field;
        return null;
    }

    private void Union(GesResolvedField field, GesValue value)
    {
        if (field.Marker == GesSchemaFieldMarker.Optional && value.IsNothing && !GesSchemaValues.KeepsFailure(field.Alternatives, in value)) return;
        if (GesSchemaRules.Filled(field) is { } fixedList) _filled.Add(fixedList);
        Union(field.Alternatives, value);
    }

    // The first alternative that holds decides; a single type reports its own error.
    private void Union(GesResolvedType[] alternatives, GesValue value)
    {
        if (alternatives.Length == 1)
        {
            Type(alternatives[0], value);
            return;
        }

        // A failure takes its own alternative, which reports why it does not fit; without one it is a nothing.
        if (value.IsFailure && GesSchemaRules.FailureType(alternatives) is { } reasons)
        {
            Type(reasons, value);
            return;
        }

        var isContainer = value.Kind is GesBytecodeTypeKind.List or GesBytecodeTypeKind.Map or GesBytecodeTypeKind.Custom;
        foreach (var alternative in alternatives)
        {
            bool holds;
            Attempt? attempt = isContainer ? new Attempt(alternative, value.ObjectValue!, Depths()) : null;
            if (attempt is { } known && _held.TryGetValue(known, out var cached))
            {
                holds = cached is not null;
                if (cached is { Length: > 0 }) Repeat(cached, Position());
            }
            else
            {
                var mark = _choices.Count;
                var direct = _direct.Count;
                var depth = _steps.Count;
                Made[]? made = null;
                try
                {
                    Type(alternative, value);
                    made = Within(direct);
                }
                catch (Failure)
                {
                    // The next alternative may hold; the unions inside this one chose nothing.
                    Revert(mark);
                    _steps.RemoveRange(depth, _steps.Count - depth);
                }

                _direct.RemoveRange(direct, _direct.Count - direct);
                holds = made is not null;
                if (isContainer)
                {
                    // The check may have met the recursive List that decided only now.
                    attempt = new Attempt(alternative, value.ObjectValue!, Depths());
                    _held[attempt.Value] = made;
                }
            }

            if (holds)
            {
                var position = Position();
                Choose((position, alternatives), alternative);
                _direct.Add(new Made(position, alternatives, alternative, attempt));
                return;
            }
        }

        throw Fail(GesSchemaRules.FieldType);
    }

    // The unions chosen directly inside the value being checked, by their positions behind its own.
    private Made[] Within(int first)
    {
        if (_direct.Count == first) return [];
        var length = Position().Length;
        var made = new Made[_direct.Count - first];
        for (var index = 0; index < made.Length; index++)
        {
            var union = _direct[first + index];
            made[index] = union with { Position = union.Position.Substring(length) };
        }

        return made;
    }

    // Chooses for the unions inside a value at `position` what they chose where the value was checked.
    private void Repeat(Made[] made, string position)
    {
        foreach (var union in made)
        {
            var place = position + union.Position;
            Choose((place, union.Alternatives), union.Alternative);
            if (union.Attempt is { } attempt && _held.TryGetValue(attempt, out var inner) && inner is not null) Repeat(inner, place);
        }
    }

    private string Depths()
    {
        if (_depths is not null) return _depths;
        if (_recursions.Count == 0) return _depths = "";
        var builder = new StringBuilder();
        foreach (var recursion in _recursions) builder.Append(_levels.TryGetValue(recursion, out var level) ? level : 0).Append(',');
        return _depths = builder.ToString();
    }

    private void Choose((string Position, GesResolvedType[] Alternatives) union, GesResolvedType alternative)
    {
        _choices.Add((union, _chosen.TryGetValue(union, out var replaced) ? replaced : null));
        _chosen[union] = alternative;
    }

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

    // The kind a value has in the document its printed text reads back as: a Nothing-valued number reads as Nothing.
    private static GesBytecodeTypeKind KindOf(in GesValue value) => value.IsNothing ? GesBytecodeTypeKind.Nothing : value.ValueKind;

    private void Type(GesResolvedType type, GesValue value)
    {
        var kind = KindOf(value);
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean: Require(kind == GesBytecodeTypeKind.Boolean); break;
            case GesSchemaTypeKind.Number:
            case GesSchemaTypeKind.Percentage:
            case GesSchemaTypeKind.Quantity:
                Require(kind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float or GesBytecodeTypeKind.Percentage);
                Rule(GesSchemaRules.Number(type, null, kind == GesBytecodeTypeKind.Percentage, value.ValueUnit, kind == GesBytecodeTypeKind.Integer, Integer(value), value.AsNumber()));
                break;
            case GesSchemaTypeKind.Point: Spatial(type, value, GesBytecodeTypeKind.Point); break;
            case GesSchemaTypeKind.Vector: Spatial(type, value, GesBytecodeTypeKind.Vector); break;
            case GesSchemaTypeKind.Box: Box(type, value); break;
            case GesSchemaTypeKind.Disc: Disc(type, value); break;
            case GesSchemaTypeKind.Poly: Poly(type, value); break;
            case GesSchemaTypeKind.Tag:
                Require(kind == GesBytecodeTypeKind.Tag);
                Rule(GesSchemaRules.Tag(type, value.AsText()));
                break;
            case GesSchemaTypeKind.Text:
                Require(kind == GesBytecodeTypeKind.Text);
                Rule(GesSchemaRules.Utf8(type, value.AsText()));
                break;
            case GesSchemaTypeKind.Bytes:
                Require(kind == GesBytecodeTypeKind.Bytes);
                Rule(GesSchemaRules.Count(type, value.AsBytes().Length));
                break;
            case GesSchemaTypeKind.Duration:
                Require(kind == GesBytecodeTypeKind.Duration);
                Rule(GesSchemaRules.Duration(type, value.DurationMonths, value.DurationDays, value.IntegerValue));
                break;
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal):
                Require(kind == GesSchemaValues.BytecodeKind(temporal));
                Rule(GesSchemaRules.Temporal(type, value.IntegerValue));
                break;
            case GesSchemaTypeKind.List:
            {
                Require(kind == GesBytecodeTypeKind.List);
                var items = value.AsList();
                var reached = 0;
                if (type.Recursion is { } recursion)
                {
                    _levels.TryGetValue(recursion, out reached);
                    if (!_recursions.Contains(recursion))
                    {
                        _recursions.Add(recursion);
                        _depths = null;
                    }
                }

                Rule(GesSchemaRules.List(type, items.Length, reached, _filled.Contains(type)));
                if (type.Element is { } element)
                {
                    for (var index = 0; index < items.Length; index++)
                    {
                        _steps.Add(new Step(null, index, null));
                        Union(element, items[index]);
                        _steps.RemoveAt(_steps.Count - 1);
                    }
                }

                break;
            }
            case GesSchemaTypeKind.Reference:
            {
                // A Record of the referenced schema or a Map of its fields; a Record of another schema does not fit.
                Require(value.AsMap() is not null && value.ExternalValue is null && (value.CustomTypeName is null || value.CustomTypeName == type.ReferenceName));
                Fields(value.AsMap()!, type.Reference!);
                break;
            }
            case GesSchemaTypeKind.Failure:
                Require(value.IsFailure);
                var details = value.FailureDetails;
                Rule(GesSchemaRules.Failure(type, value.FailureTag!, !details.IsNothing));
                if (details.IsNothing) break;
                _steps.Add(new Step("details", 0, null, true));
                Type(type.Details![0], details);
                _steps.RemoveAt(_steps.Count - 1);
                break;
            case GesSchemaTypeKind.Handle:
                Require(kind == GesBytecodeTypeKind.Handle);
                Rule(GesSchemaRules.Handle(type.Handle!, null, type.Versioned, value.Handle!));
                break;
            case GesSchemaTypeKind.Map when type.Handle is { } key:
                HandleMap(type, key, value);
                break;
            case GesSchemaTypeKind.Map:
                Require(kind == GesBytecodeTypeKind.Map && IsPrintable(in value));
                break;
            case GesSchemaTypeKind.Flags:
            {
                // Each key names a member and each value is a Boolean.
                Require(kind == GesBytecodeTypeKind.Map);
                var map = value.AsMap()!;
                for (var index = 0; index < map.Length; index++)
                {
                    var member = map.KeyValueAt(index);
                    Require(member.ValueKind == GesBytecodeTypeKind.Text && Array.IndexOf(type.Tags!, member.AsText()) >= 0);
                    Require(KindOf(map.ValueAt(index)) == GesBytecodeTypeKind.Boolean);
                }

                break;
            }
            case GesSchemaTypeKind.Range: Require(kind == GesBytecodeTypeKind.Range); break;
            case GesSchemaTypeKind.Series: Require(kind == GesBytecodeTypeKind.Series); break;
            case GesSchemaTypeKind.Dice:
            {
                Require(kind == GesBytecodeTypeKind.Dice && GesDocumentFormatter.IsPrintable(in value));
                var rolls = value.ObjectValue as int[] ?? [];
                Rule(GesSchemaRules.Count(type, rolls.Length));
                foreach (var roll in rolls) Rule(GesSchemaRules.Numeric(type.Constraints, null, true, roll, roll));
                break;
            }
            case GesSchemaTypeKind.Message: Require(kind == GesBytecodeTypeKind.Message && IsPrintable(in value)); break;
            case GesSchemaTypeKind.Handler: Require(kind == GesBytecodeTypeKind.Handler && GesDocumentFormatter.IsPrintable(in value)); break;
            case GesSchemaTypeKind.Type:
                Require(kind == GesBytecodeTypeKind.Type);
                Rule(GesSchemaDocumentCheck.TypeValueFailure(type, _scope, value.TypeReference!.Text, out _));
                break;
            case GesSchemaTypeKind.HandlerSet: Require(kind == GesBytecodeTypeKind.HandlerSet); break;
            // A script-written value has no document whose anchors it could follow (specs/Schemas.md#dependent-fields): a
            // dependent value only needs printable data, an anchored Text, Handler or List only their own rules.
            case GesSchemaTypeKind.Dependent: Require(kind != GesBytecodeTypeKind.Nothing && IsPrintable(in value)); break;
            default: Require(kind == GesBytecodeTypeKind.Nothing); break;
        }
    }

    // Free data takes no failure: a nothing stands in its place.
    private static bool IsPrintable(in GesValue value) => GesDocumentFormatter.IsPrintable(value.WithoutFailures(), handles: true);

    private static long Integer(in GesValue value) => value.ValueKind == GesBytecodeTypeKind.Integer ? value.AsInteger() : 0;

    // A handle Map: handle keys of the key type, within the maximum count, and values of the element union.
    private void HandleMap(GesResolvedType type, GesResolvedHandle key, GesValue value)
    {
        Require(KindOf(value) == GesBytecodeTypeKind.Map);
        var map = value.AsMap()!;
        Rule(GesSchemaRules.Count(type, map.Length));
        for (var index = 0; index < map.Length; index++)
        {
            Require(map.HandleKey(index) is not null);
            var handle = map.HandleKey(index)!;
            _steps.Add(new Step(null, index, handle));
            _steps.Add(new Step("key", 0, null));
            Rule(GesSchemaRules.Handle(key, null, false, handle));
            _steps[^1] = new Step("value", 0, null);
            Union(type.Element!, map.ValueAt(index));
            _steps.RemoveRange(_steps.Count - 2, 2);
        }
    }

    private void Spatial(GesResolvedType type, GesValue value, GesBytecodeTypeKind kind)
    {
        Require(KindOf(value) == kind && value.ValueUnit == type.Unit);
        Rule(GesSchemaRules.Spatial(type, null, value.X, value.Y, value.Z));
    }

    private void Point(GesResolvedType type, GesPoint point, GesQuantityUnit unit)
    {
        Require(unit == type.Unit);
        Rule(GesSchemaRules.Spatial(type, null, point.X, point.Y, point.Z));
    }

    // A Box is the geometry library's value, the Map of its corners as Points, or a Record "Box" of them.
    private void Box(GesResolvedType type, GesValue value)
    {
        if (value.ExternalValue is GesGeometryLibrary.BoxValue box)
        {
            Under("lower", () => Point(type, box.Box.Min, box.Unit));
            Under("upper", () => Point(type, box.Box.Max, box.Unit));
            return;
        }

        var fields = Parts(value, "Box");
        var seen = 0;
        for (var index = 0; index < fields.Length; index++)
        {
            var name = fields.KeyValueAt(index);
            var corner = name.ValueKind != GesBytecodeTypeKind.Text ? 0 : name.AsText() switch { "lower" => 1, "upper" => 2, _ => 0 };
            if (corner == 0)
            {
                _steps.Add(new Step(name.ToString(), 0, null));
                throw Fail(GesSchemaRules.UnknownField);
            }

            seen |= corner;
            var child = fields.ValueAt(index);
            Under(name.AsText(), () => Spatial(type, child, GesBytecodeTypeKind.Point));
        }

        if (seen != 3) throw Fail(GesSchemaRules.MissingField);
    }

    // A Disc is the geometry library's value, the Map of its centre, a Point, and its radius, or a Record "Disc" of them.
    private void Disc(GesResolvedType type, GesValue value)
    {
        if (value.ExternalValue is GesGeometryLibrary.DiscValue disc)
        {
            Under("center", () => Point(type, disc.Disc.Center, disc.Unit));
            Under("radius", () => Rule(GesSchemaRules.Radius(type, null, false, disc.Unit, false, 0, disc.Disc.Radius)));
            return;
        }

        var fields = Parts(value, "Disc");
        var seen = 0;
        for (var index = 0; index < fields.Length; index++)
        {
            var name = fields.KeyValueAt(index);
            var part = name.ValueKind != GesBytecodeTypeKind.Text ? 0 : name.AsText() switch { "center" => 1, "radius" => 2, _ => 0 };
            if (part == 0)
            {
                _steps.Add(new Step(name.ToString(), 0, null));
                throw Fail(GesSchemaRules.UnknownField);
            }

            seen |= part;
            var child = fields.ValueAt(index);
            if (part == 1) Under("center", () => Spatial(type, child, GesBytecodeTypeKind.Point));
            else
            {
                Under("radius", () =>
                {
                    var kind = KindOf(child);
                    Require(kind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float or GesBytecodeTypeKind.Percentage);
                    Rule(GesSchemaRules.Radius(type, null, kind == GesBytecodeTypeKind.Percentage, child.ValueUnit, kind == GesBytecodeTypeKind.Integer, Integer(child), child.AsNumber()));
                });
            }
        }

        if (seen != 3) throw Fail(GesSchemaRules.MissingField);
    }

    // A Poly is the geometry library's value or the List of its points.
    private void Poly(GesResolvedType type, GesValue value)
    {
        if (value.ExternalValue is GesGeometryLibrary.PolyValue poly)
        {
            Rule(GesSchemaRules.Count(type, poly.Poly.Points.Count));
            for (var index = 0; index < poly.Poly.Points.Count; index++)
            {
                _steps.Add(new Step(null, index, null));
                Point(type, poly.Poly.Points[index], poly.Unit);
                _steps.RemoveAt(_steps.Count - 1);
            }

            return;
        }

        Require(KindOf(value) == GesBytecodeTypeKind.List);
        var items = value.AsList();
        Rule(GesSchemaRules.Count(type, items.Length));
        for (var index = 0; index < items.Length; index++)
        {
            _steps.Add(new Step(null, index, null));
            Spatial(type, items[index], GesBytecodeTypeKind.Point);
            _steps.RemoveAt(_steps.Count - 1);
        }
    }

    // The parts of a Box or Disc written as a Map, or as a Record of the shape's name.
    private GesValueMap Parts(GesValue value, string name)
    {
        Require(value.ExternalValue is null && value.AsMap() is not null && (value.CustomTypeName is null || value.CustomTypeName == name));
        return value.AsMap()!;
    }

    private void Under(string name, Action check)
    {
        _steps.Add(new Step(name, 0, null));
        check();
        _steps.RemoveAt(_steps.Count - 1);
    }

    private void Rule(string? failure)
    {
        if (failure is not null) throw Fail(failure);
    }

    private void Require(bool holds)
    {
        if (!holds) throw Fail(GesSchemaRules.FieldType);
    }

    // The exact path of the value being checked, as GesSchemaDocumentCheck builds it: fields joined by dots, list elements by
    // their index and handle Map entries by the canonical text of their key.
    private string Position()
    {
        var builder = new StringBuilder();
        foreach (var step in _steps)
        {
            if (step.Key is { } key) builder.Append('[').Append(key.ToString()).Append(']');
            else if (step.Name is null) builder.Append('[').Append(step.Index).Append(']');
            else
            {
                if (builder.Length > 0) builder.Append('.');
                builder.Append(step.Name);
            }
        }

        return builder.ToString();
    }

    // The value path of the value that fails, as the value path and generated code name it, such as `units[].name`.
    private string Path()
    {
        var builder = new StringBuilder();
        foreach (var step in _steps)
        {
            if (step.Name is null) builder.Append("[]");
            else
            {
                if (builder.Length > 0) builder.Append('.');
                builder.Append(step.Name);
            }
        }

        return builder.ToString();
    }
}
