// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Vm;

// Checks a message as it was sent against its declaration (specs/Schemas.md#message-check). It walks the resolved types, not a bound
// layout, so messages without a wire form are checked too, and follows GesSchemaValues.Encode in the order, codes and paths of its
// errors: the first issue of a value is the error with which encoding refuses it.
//
// The first pass only answers whether the message fits, allocates nothing for ordinary fields and stops at the first misfit. Only
// then a second pass walks again and collects the issues. Every walk method answers whether to go on: in the first pass
// whether the value fits, in the second whether there is room for more issues.
internal struct GesSchemaMessageCheck
{
    internal const int MaxIssues = 100;

    // From this many containers on, those that fit are remembered, so that a value whose parts share their storage many times over
    // takes no more time than its storage allows. An ordinary message stays below and allocates nothing for it.
    private const int RememberedFrom = 4096;

    private static readonly GesResolvedConstraints Unlimited = new();

    // One step from the message to the value being checked: a field, an element by its index, or the alternative of a union.
    private readonly record struct Step(string? Name, int Index, bool IsAlternative);

    // A container by its storage, which an immutable value shares between its copies, checked against a type at the depth of the
    // recursive schema around it.
    private readonly struct Visit(GesResolvedType type, object value, GesResolvedDeclaration? current, int level, bool strict, bool filled) : IEquatable<Visit>
    {
        private readonly GesResolvedType _type = type;
        private readonly object _value = value;
        private readonly GesResolvedDeclaration? _current = current;
        private readonly int _level = level;
        private readonly bool _strict = strict;
        private readonly bool _filled = filled;

        public bool Equals(Visit other)
            => ReferenceEquals(_type, other._type) && ReferenceEquals(_value, other._value) && ReferenceEquals(_current, other._current) && _level == other._level && _strict == other._strict && _filled == other._filled;

        public override bool Equals(object? other) => other is Visit visit && Equals(visit);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(_type), RuntimeHelpers.GetHashCode(_value), _level, _strict);
    }

    private GesFileScope _scope;
    private GesSchemaParameters? _parameters;

    // The second pass: the issues, how many of them end the walk, and the steps to the value being checked. Null in the first pass.
    private List<GesSchemaIssue>? _issues;
    private List<Step>? _steps;
    private int _limit;

    // The innermost record and how many records of its schema enclose the value directly, which a recursive List counts against its
    // depth: only the List of a recursive schema leads to another record of it, so they follow each other without one between them.
    private GesResolvedDeclaration? _current;
    private int _level;

    private int _containers;
    private Dictionary<Visit, bool>? _visited;

    internal static IReadOnlyList<GesSchemaIssue> Check(GesResolvedDeclaration schema, GameEventScriptMessage message, GesSchemaParameters? parameters)
    {
        var fits = new GesSchemaMessageCheck { _scope = schema.Scope, _parameters = parameters };
        if (fits.Message(schema, message)) return Array.Empty<GesSchemaIssue>();
        var all = new GesSchemaMessageCheck { _scope = schema.Scope, _parameters = parameters, _issues = [], _steps = [], _limit = MaxIssues };
        all.Message(schema, message);
        return all._issues.ToArray();
    }

    private bool Message(GesResolvedDeclaration schema, GameEventScriptMessage message)
    {
        if (schema.Kind != GesSchemaKind.Messages || schema.Fields.Length == 0) return Member(schema, message);

        // The envelope of a set with parameters: the parameters, then the carried message, which alone carries tags.
        if (message.Name != schema.Name) return Undeclared(schema);
        if (message.Tags.Count > 0 && !(_issues is not null && Report(GesWireException.UnknownTag, "no tags"))) return false;
        return Arguments(schema, message.Arguments, true);
    }

    // A message, or the member of a set that it names.
    private bool Member(GesResolvedDeclaration schema, GameEventScriptMessage message)
    {
        var declared = schema;
        if (schema.Kind == GesSchemaKind.Messages)
        {
            var member = 0;
            while (member < schema.Members.Length && schema.Members[member].Name != message.Name) member++;
            if (member == schema.Members.Length) return Undeclared(schema);
            declared = schema.Members[member];
        }
        else if (message.Name != schema.Name) return Undeclared(schema);

        for (var index = 0; index < message.Tags.Count; index++)
        {
            if (Array.IndexOf(declared.Tags, message.Tags[index]) >= 0) continue;
            if (_issues is null || !Report(GesWireException.UnknownTag, declared.Tags.Length == 0 ? "no tags" : OneOf(declared.Tags, "#"))) return false;
            break;
        }

        return Arguments(declared, message.Arguments, false);
    }

    private readonly bool Undeclared(GesResolvedDeclaration schema)
        => _issues is not null && Report(GesWireException.TypeMismatch, schema.Kind == GesSchemaKind.Messages && schema.Fields.Length == 0 || _steps!.Count > 0
            ? OneOf(Array.ConvertAll(schema.Members, member => member.Name), "") : schema.Name);

    // The label of a declared argument; the carried message of an envelope follows the parameters of the set.
    private static string Label(GesResolvedDeclaration schema, int argument) => argument == schema.Fields.Length ? GesSchemaValues.MessageLabel : GesSchemaValues.Label(schema.Fields[argument]);

    // Whether the lenient read finds a value for a left-out argument.
    private static bool MayBeLeftOut(GesResolvedDeclaration schema, int argument)
        => argument < schema.Fields.Length && (schema.Fields[argument].Default is not null || schema.Fields[argument].Marker == GesSchemaFieldMarker.Optional);

    // The first declared argument from `next` on with the label, or -1.
    private static int Find(GesResolvedDeclaration schema, int next, int count, string label)
    {
        for (var argument = next; argument < count; argument++)
            if (Label(schema, argument) == label) return argument;
        return -1;
    }

    // The given arguments are a subsequence of the declared ones: each takes the next declared argument of its label.
    private bool Arguments(GesResolvedDeclaration schema, GesMessageArguments given, bool isEnvelope)
    {
        var count = schema.Fields.Length + (isEnvelope ? 1 : 0);
        if (_issues is not null) return CollectArguments(schema, given, count);
        var next = 0;
        for (var position = 0; position < given.Count; position++)
        {
            var argument = Find(schema, next, count, given.NameAt(position));
            if (argument < 0) return false;
            for (; next < argument; next++)
                if (!MayBeLeftOut(schema, next)) return false;
            if (!Argument(schema, argument, given.ValueAt(position))) return false;
            next = argument + 1;
        }

        for (; next < count; next++)
            if (!MayBeLeftOut(schema, next)) return false;
        return true;
    }

    // The declared arguments in declared order, then the labels that fit nowhere in message order.
    private bool CollectArguments(GesResolvedDeclaration schema, GesMessageArguments given, int count)
    {
        var positions = new int[count];
        Array.Fill(positions, -1);
        var isTaken = new bool[given.Count];
        var next = 0;
        for (var position = 0; position < given.Count; position++)
        {
            var argument = Find(schema, next, count, given.NameAt(position));
            if (argument < 0) continue;
            positions[argument] = position;
            isTaken[position] = true;
            next = argument + 1;
        }

        for (var argument = 0; argument < count; argument++)
        {
            if (positions[argument] >= 0)
            {
                if (!Argument(schema, argument, given.ValueAt(positions[argument]))) return false;
            }
            else if (!MayBeLeftOut(schema, argument))
            {
                var isMessage = argument == schema.Fields.Length;
                if (!Missing(isMessage ? GesSchemaValues.MessageLabel : schema.Fields[argument].Name, isMessage ? ":Message" : Types(schema.Fields[argument].Alternatives))) return false;
            }
        }

        for (var position = 0; position < given.Count; position++)
        {
            if (isTaken[position]) continue;
            // An unknown label, or one that is repeated or out of order, whose value is checked all the same.
            var label = given.NameAt(position);
            var argument = Find(schema, 0, count, label);
            _steps!.Add(new Step(label, 0, false));
            var goesOn = Report(GesWireException.TypeMismatch, Order(schema, count));
            _steps.RemoveAt(_steps.Count - 1);
            if (!goesOn) return false;
            if (argument >= 0 && (argument == schema.Fields.Length || !schema.Fields[argument].Unlabeled) && !Argument(schema, argument, given.ValueAt(position))) return false;
        }

        return true;
    }

    private bool Argument(GesResolvedDeclaration schema, int argument, in GesValue value)
    {
        if (argument < schema.Fields.Length) return Field(schema.Fields[argument], in value, false);
        Enter(GesSchemaValues.MessageLabel);
        var goesOn = value.Message is { } message ? Member(schema, message) : _issues is not null && Report(GesWireException.TypeMismatch, "expected :Message");
        Leave();
        return goesOn;
    }

    private bool Field(GesResolvedField field, in GesValue value, bool strict)
    {
        Enter(field.Name);
        var goesOn = Union(field.Alternatives, field.Marker == GesSchemaFieldMarker.Optional, GesSchemaRules.Filled(field) is not null, in value, strict);
        Leave();
        return goesOn;
    }

    // A field of a record that may leave it out, for its default or the value of the sibling that it names.
    private bool Held(GesResolvedDeclaration schema, GesValueMap fields, GesResolvedField field, bool strict)
    {
        var holder = field;
        while (true)
        {
            var index = fields.IndexOfKey(holder.Name);
            if (index >= 0) return Field(field, fields.ValueAt(index), strict);
            if (holder.Default is not { Kind: GesSchemaDefaultKind.Field } sibling) break;
            var next = 0;
            while (next < schema.Fields.Length && schema.Fields[next].Name != sibling.Name) next++;
            if (next == schema.Fields.Length) break;
            holder = schema.Fields[next];
        }

        if (holder.Default is { Kind: not GesSchemaDefaultKind.Field } fallback) return ReferenceEquals(holder, field) || Field(field, GesSchemaValues.Literal(holder, fallback), strict);
        if (GesSchemaRules.Required(holder)) return _issues is not null && Missing(holder.Name, Types(holder.Alternatives));
        return ReferenceEquals(holder, field) || Field(field, default, strict);
    }

    private bool Union(GesResolvedType[] alternatives, bool isOptional, bool isFilled, in GesValue value, bool strict)
    {
        if (value.IsNothing)
        {
            if (value.IsFailure && GesSchemaRules.FailureType(alternatives) is { } reasons)
            {
                EnterAlternative(alternatives, reasons);
                var goesOn = Failure(reasons, in value, strict);
                Leave();
                return goesOn;
            }

            if (isOptional) return true;
            foreach (var alternative in alternatives)
                if (alternative.Kind == GesSchemaTypeKind.Nothing) return true;
            return _issues is not null && Report(GesWireException.NothingValue, "expected " + Types(alternatives));
        }

        if (alternatives.Length == 1) return Type(alternatives[0], isFilled, in value, strict);

        // Only a Map has no name of its own: it is tried against each schema, and the first that holds it decides.
        var isMap = value.ValueKind == GesBytecodeTypeKind.Map && value.CustomTypeName is null;
        var takers = 0;
        if (isMap)
            foreach (var alternative in alternatives)
                if (alternative.Kind is GesSchemaTypeKind.Reference or GesSchemaTypeKind.Map or GesSchemaTypeKind.Flags or GesSchemaTypeKind.Dependent) takers++;

        GesResolvedType? last = null;
        foreach (var alternative in alternatives)
        {
            if (alternative.Kind == GesSchemaTypeKind.Reference && isMap)
            {
                last = alternative;
                if (takers > 1 && Holds(alternative, in value)) return true;
                continue;
            }

            if (!Selects(alternative, isMap, in value)) continue;
            EnterAlternative(alternatives, alternative);
            var goesOn = Type(alternative, false, in value, strict);
            Leave();
            return goesOn;
        }

        // The value of a dependent alternative has any kind; its check only needs free data.
        foreach (var alternative in alternatives)
            if (alternative.Kind == GesSchemaTypeKind.Dependent && IsFreeData(in value)) return true;

        if (last is null) return _issues is not null && Report(GesWireException.TypeMismatch, "expected " + Types(alternatives));
        if (takers > 1 && _issues is null) return false;

        // The only schema for a Map lists all its issues; of several the last one reports why it does not hold, as encoding does.
        var limit = _limit;
        var steps = _steps?.Count ?? 0;
        var (current, level) = (_current, _level);
        if (takers > 1) _limit = _issues!.Count + 1;
        EnterAlternative(alternatives, last);
        var isWithin = Type(last, false, in value, true);
        if (takers == 1)
        {
            Leave();
            return isWithin;
        }

        _steps!.RemoveRange(steps, _steps.Count - steps);
        _limit = limit;
        (_current, _level) = (current, level);
        return _issues!.Count < limit;
    }

    // Whether a value that no schema is tried for selects the alternative, as in encoding; the types without a wire form go by kind.
    private static bool Selects(GesResolvedType type, bool isMap, in GesValue value) => type.Kind switch
    {
        GesSchemaTypeKind.Map when type.Handle is null => isMap && IsFreeData(in value),
        GesSchemaTypeKind.Range => value.ValueKind == GesBytecodeTypeKind.Range,
        GesSchemaTypeKind.Series => value.ValueKind == GesBytecodeTypeKind.Series,
        GesSchemaTypeKind.Message => value.ValueKind == GesBytecodeTypeKind.Message,
        GesSchemaTypeKind.Handler => value.ValueKind == GesBytecodeTypeKind.Handler,
        GesSchemaTypeKind.Type => value.ValueKind == GesBytecodeTypeKind.Type,
        GesSchemaTypeKind.HandlerSet => value.ValueKind == GesBytecodeTypeKind.HandlerSet,
        GesSchemaTypeKind.Dependent => false,
        _ => GesSchemaValues.Selects(type.Kind, type.Unit, type.ReferenceName, type.Tags, in value)
    };

    // Whether a schema holds a Map, remembered per Map so that unions inside unions stay linear.
    private bool Holds(GesResolvedType type, in GesValue value)
    {
        var visit = new Visit(type, value.ObjectValue!, _current, _level, true, false);
        if (_visited is not null && _visited.TryGetValue(visit, out var known)) return known;
        var issues = _issues;
        var (current, level) = (_current, _level);
        _issues = null;
        var holds = Type(type, false, in value, true);
        _issues = issues;
        (_current, _level) = (current, level);
        (_visited ??= new Dictionary<Visit, bool>())[visit] = holds;
        return holds;
    }

    private bool Type(GesResolvedType type, bool isFilled, in GesValue value, bool strict)
    {
        if (type.Kind is not (GesSchemaTypeKind.List or GesSchemaTypeKind.Reference or GesSchemaTypeKind.Map) || value.ObjectValue is not { } storage || ++_containers < RememberedFrom)
            return Plain(type, isFilled, in value, strict);
        var visit = new Visit(type, storage, _current, _level, strict, isFilled);
        if (_visited is not null && _visited.TryGetValue(visit, out var known) && known) return true;
        var before = _issues?.Count ?? 0;
        if (!Plain(type, isFilled, in value, strict)) return false;
        if ((_issues?.Count ?? 0) == before) (_visited ??= new Dictionary<Visit, bool>())[visit] = true;
        return true;
    }

    private bool Plain(GesResolvedType type, bool isFilled, in GesValue value, bool strict)
    {
        var kind = value.ValueKind;
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean: return kind == GesBytecodeTypeKind.Boolean || Mismatch(type);
            case GesSchemaTypeKind.Number:
            case GesSchemaTypeKind.Percentage:
            case GesSchemaTypeKind.Quantity:
                // Boolean and Dice are numeric in the language, but a field takes them only after an explicit conversion.
                var isPercentage = kind == GesBytecodeTypeKind.Percentage;
                if (!(kind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float || isPercentage) || isPercentage != (type.Kind == GesSchemaTypeKind.Percentage) || value.ValueUnit != type.Unit) return Mismatch(type);
                var isInteger = kind == GesBytecodeTypeKind.Integer;
                return Number(type, type.Constraints, isInteger, isInteger ? value.AsInteger() : 0, value.AsNumeric);
            case GesSchemaTypeKind.Tag: return kind == GesBytecodeTypeKind.Tag ? Tag(type, value.TextValue) : Mismatch(type);
            case GesSchemaTypeKind.Text: return kind == GesBytecodeTypeKind.Text ? Text(type, value.TextValue) : Mismatch(type);
            case GesSchemaTypeKind.Bytes: return kind == GesBytecodeTypeKind.Bytes ? Count(type.Max, value.AsBytes().Length, "byte") : Mismatch(type);
            case GesSchemaTypeKind.Flags: return GesSchemaValues.FlagMask(type.Tags!, value, out _) is not { } flags || _issues is not null && Report(flags, "a Map of " + Members(type.Tags!, "") + " to Booleans");
            case GesSchemaTypeKind.Point:
            case GesSchemaTypeKind.Vector:
                if (kind != (type.Kind == GesSchemaTypeKind.Point ? GesBytecodeTypeKind.Point : GesBytecodeTypeKind.Vector) || value.ValueUnit != type.Unit) return Mismatch(type);
                return Axes(type, 3, value.X, value.Y, value.Z);
            case GesSchemaTypeKind.Box: return GesBox.FromValue(in value, type.Unit) is { } box ? Corner(type, "lower", 3, box.Min) && Corner(type, "upper", 3, box.Max) : Mismatch(type);
            case GesSchemaTypeKind.Disc: return GesDisc.FromValue(in value, type.Unit) is { } disc ? Corner(type, "center", 2, disc.Center) && Radius(type, disc.Radius) : Mismatch(type);
            case GesSchemaTypeKind.Poly: return Poly(type, in value);
            case GesSchemaTypeKind.Dice: return kind == GesBytecodeTypeKind.Dice ? Dice(type, value.ObjectValue as int[] ?? []) : Mismatch(type);
            case GesSchemaTypeKind.Duration: return kind == GesBytecodeTypeKind.Duration ? Duration(type, value.DurationMonths, value.DurationDays, value.IntegerValue) : Mismatch(type);
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal):
                if (kind != GesSchemaValues.BytecodeKind(temporal)) return Mismatch(type);
                if (GesSchemaRules.Temporal(type, value.IntegerValue) is null && value.IntegerValue >= GesSchemaTemporal.Lower(temporal) && value.IntegerValue <= GesSchemaTemporal.Upper(temporal)) return true;
                return _issues is not null && Report(GesWireException.OutOfRange, Between(type, type.Constraints));
            case GesSchemaTypeKind.List: return kind == GesBytecodeTypeKind.List ? List(type, isFilled, in value, strict) : Mismatch(type);
            case GesSchemaTypeKind.Reference: return Record(type, in value, strict);
            case GesSchemaTypeKind.Handle: return value.Handle is { } handle ? Handle(type.Handle!, type.Versioned, handle, type) : Mismatch(type);
            case GesSchemaTypeKind.Map when type.Handle is not null: return HandleMap(type, in value, strict);
            case GesSchemaTypeKind.Map: return kind == GesBytecodeTypeKind.Map && IsFreeData(in value) || Mismatch(type);
            case GesSchemaTypeKind.Message: return kind == GesBytecodeTypeKind.Message && IsFreeData(in value) || Mismatch(type);
            case GesSchemaTypeKind.Handler: return kind == GesBytecodeTypeKind.Handler && IsFreeData(in value) || Mismatch(type);
            case GesSchemaTypeKind.Range: return kind == GesBytecodeTypeKind.Range || Mismatch(type);
            case GesSchemaTypeKind.Series: return kind == GesBytecodeTypeKind.Series || Mismatch(type);
            case GesSchemaTypeKind.HandlerSet: return kind == GesBytecodeTypeKind.HandlerSet || Mismatch(type);
            case GesSchemaTypeKind.Type:
                return kind == GesBytecodeTypeKind.Type && GesSchemaDocumentCheck.TypeValueFailure(type, _scope, value.TypeReference!.Text, out _) is null || Mismatch(type);
            // The names a dependent field reads belong to a record and its document; here it only needs a value.
            case GesSchemaTypeKind.Dependent: return IsFreeData(in value) || Mismatch(type);
            // A lone `:Nothing`.
            default: return Mismatch(type);
        }
    }

    private bool Number(GesResolvedType type, GesResolvedConstraints constraints, bool isInteger, long integer, double number)
        => GesSchemaRules.WireNumber(constraints, _parameters, isInteger, integer, number) is not { } code
            || _issues is not null && Report(code, code == GesWireException.OutOfRange ? Between(type, constraints) : constraints.Integer ? "a whole number" : "a number that binary64 holds exactly");

    private bool Tag(GesResolvedType type, string name)
    {
        if (type.Tags is { } tags) return Array.IndexOf(tags, name) >= 0 || _issues is not null && Report(GesWireException.UnknownTag, OneOf(tags, "#"));
        if (type.Max is null) return true;
        if (GesSchemaRules.Utf8(type, name) is not null) return _issues is not null && Report(GesWireException.TooLong, AtMost(type.Max.Value, "byte"));
        return GesText.IsTagName(name) || _issues is not null && Report(GesWireException.InvalidTag, "a tag name");
    }

    private bool Text(GesResolvedType type, string text)
    {
        if (GesSchemaRules.Utf8(type, text) is not null) return _issues is not null && Report(GesWireException.TooLong, AtMost(type.Max!.Value, "byte"));
        return type.IdForm is not { } form || form.Accepts(text) || _issues is not null && Report(GesWireException.InvalidText, "the canonical text of the id");
    }

    private bool Count(long? max, long count, string unit) => max is not { } most || count <= most || _issues is not null && Report(GesWireException.TooLong, AtMost(most, unit));

    // The parts of a Point, Vector, Box corner, Poly point or centre in axis order; one that the block leaves out is zero. The points of a
    // Poly and the centre of a Disc lie in the plane z = 0.
    private bool Axes(GesResolvedType type, int letters, double x, double y, double z)
    {
        var seen = 0;
        if (type.Axes is { } axes)
        {
            foreach (var axis in axes)
            {
                var letter = GesResolvedAxis.Order(axis.Axis);
                if (letter >= letters) continue;
                seen |= 1 << letter;
                if (!Axis(type, axis.Axis, axis.Constraints, letter == 0 ? x : letter == 1 ? y : z)) return false;
            }
        }
        else
        {
            seen = (1 << letters) - 1;
            if (!Axis(type, "x", Unlimited, x) || !Axis(type, "y", Unlimited, y) || letters > 2 && !Axis(type, "z", Unlimited, z)) return false;
        }

        if (((seen & 1) != 0 || x == 0) && ((seen & 2) != 0 || y == 0) && ((seen & 4) != 0 || z == 0)) return true;
        return _issues is not null && Report(GesWireException.TypeMismatch, "zero on " + ((seen & 1) == 0 && x != 0 ? "x" : (seen & 2) == 0 && y != 0 ? "y" : "z"));
    }

    private bool Axis(GesResolvedType type, string name, GesResolvedConstraints constraints, double value)
    {
        if (GesSchemaRules.WireNumber(constraints, _parameters, false, 0, value) is null) return true;
        if (_issues is null) return false;
        Enter(name);
        var goesOn = Number(type, constraints, false, 0, value);
        Leave();
        return goesOn;
    }

    private bool Corner(GesResolvedType type, string name, int letters, GesPoint point)
    {
        Enter(name);
        var goesOn = Axes(type, letters, point.X, point.Y, point.Z);
        Leave();
        return goesOn;
    }

    private bool Radius(GesResolvedType type, double radius)
    {
        if (type.Axes is not { } axes) return Axis(type, "radius", Unlimited, radius);
        foreach (var axis in axes)
            if (axis.Axis == "radius") return Axis(type, axis.Axis, axis.Constraints, radius);
        return radius == 0 || _issues is not null && Report(GesWireException.TypeMismatch, "zero for the radius");
    }

    private bool Poly(GesResolvedType type, in GesValue value)
    {
        if (GesPoly.FromValue(in value, type.Unit) is not { } poly) return Mismatch(type);
        if (!Count(type.Max, poly.Points.Count, "point")) return false;
        for (var index = 0; index < poly.Points.Count; index++)
        {
            Enter(index);
            var goesOn = Axes(type, 2, poly.Points[index].X, poly.Points[index].Y, poly.Points[index].Z);
            Leave();
            if (!goesOn) return false;
        }

        return true;
    }

    private bool Dice(GesResolvedType type, int[] rolls)
    {
        if (!Count(type.Max, rolls.Length, "roll")) return false;
        for (var index = 0; index < rolls.Length; index++)
        {
            if (rolls[index] > 0 && GesSchemaRules.Numeric(type.Constraints, _parameters, true, rolls[index], rolls[index]) is null) continue;
            if (_issues is null) return false;
            Enter(index);
            var goesOn = Report(GesWireException.OutOfRange, type.Constraints.Lower is null ? "at least 1" : Between(type, type.Constraints));
            Leave();
            if (!goesOn) return false;
        }

        return true;
    }

    private bool Duration(GesResolvedType type, long months, long days, long milliseconds)
    {
        if (!GesSchemaTemporal.Holds(type.DurationForm, 0) && months != 0 || !GesSchemaTemporal.Holds(type.DurationForm, 1) && days != 0 || !GesSchemaTemporal.Holds(type.DurationForm, 2) && milliseconds != 0)
        {
            if (_issues is null || !Report(GesWireException.OutOfRange, type.DurationForm == GesSchemaDurationForm.Exact ? "no months and days" : "only months and days")) return false;
        }

        for (var part = 0; part < 3; part++)
        {
            if (!GesSchemaTemporal.Holds(type.DurationForm, part)) continue;
            var count = part == 0 ? months : part == 1 ? days : milliseconds;
            var bound = GesSchemaTemporal.PartBounds[part];
            var isRange = part == 2 && type.Constraints.Lower is not null;
            if (isRange ? GesSchemaRules.Temporal(type, count) is null : count >= -bound && count <= bound) continue;
            if (_issues is null) return false;
            Enter(GesSchemaTemporal.PartNames[part]);
            var goesOn = Report(GesWireException.OutOfRange, isRange ? Between(type, type.Constraints) : $"between {(-bound).ToString(CultureInfo.InvariantCulture)} and {bound.ToString(CultureInfo.InvariantCulture)}");
            Leave();
            if (!goesOn) return false;
        }

        return true;
    }

    private bool List(GesResolvedType type, bool isFilled, in GesValue value, bool strict)
    {
        var items = value.AsList();
        if (type.Recursion is { } recursion && items.Length > 0 && (ReferenceEquals(_current, recursion) ? _level : 0) >= type.Depth)
            return _issues is not null && Report(GesWireException.TooDeep, "deeper than depth " + type.Depth.ToString(CultureInfo.InvariantCulture));
        if (type.Max is { } max)
        {
            if (items.Length > max)
            {
                if (_issues is null || !Report(GesWireException.TooLong, type.Exact ? Exactly(max) : AtMost(max, "element"))) return false;
            }
            else if (type.Exact && items.Length < max && !isFilled && (_issues is null || !Report(GesWireException.TooShort, Exactly(max)))) return false;
        }

        for (var index = 0; index < items.Length; index++)
        {
            Enter(index);
            var goesOn = type.Element is { } element ? Union(element, false, false, in items[index], strict) : IsFreeData(in items[index]) || _issues is not null && Report(GesWireException.TypeMismatch, "expected data");
            Leave();
            if (!goesOn) return false;
        }

        return true;
    }

    private bool Record(GesResolvedType type, in GesValue value, bool strict)
    {
        var schema = type.Reference!;
        var name = value.CustomTypeName;
        if (name is not null && name != type.ReferenceName || value.MaterializedMap() is not { } fields) return Mismatch(type);
        if (strict && name is null)
        {
            for (var key = 0; key < fields.Length; key++)
                if (!IsField(schema, fields.KeyAt(key))) return _issues is not null && Report(GesWireException.TypeMismatch, "only fields of :" + type.ReferenceName);
        }

        // A value of an open schema with a field that no block of the set adds has no encoding.
        if (schema.OpenNames is { } names)
        {
            for (var key = 0; key < fields.Length; key++)
            {
                if (names.Contains(fields.KeyAt(key)) || fields.ValueAt(key) is { IsNothing: true, IsFailure: false } || IsField(schema, fields.KeyAt(key))) continue;
                if (_issues is null) return false;
                Enter(fields.KeyAt(key));
                var isWithin = Report(GesWireException.TypeMismatch, "an added field has no encoding");
                Leave();
                if (!isWithin) return false;
            }
        }

        var (current, level) = (_current, _level);
        (_current, _level) = (schema, ReferenceEquals(current, schema) ? level + 1 : 1);
        var goesOn = true;
        for (var index = 0; index < schema.Fields.Length && goesOn; index++) goesOn = Held(schema, fields, schema.Fields[index], strict);
        (_current, _level) = (current, level);
        return goesOn;
    }

    private static bool IsField(GesResolvedDeclaration schema, string name)
    {
        foreach (var field in schema.Fields)
            if (field.Name == name) return true;
        return false;
    }

    // The tag of the closed set, then the details, which only a type that names them takes; `:Failure` alone takes any.
    private bool Failure(GesResolvedType type, in GesValue value, bool strict)
    {
        var details = value.FailureDetails;
        if (type.Tags is { } tags && Array.IndexOf(tags, value.FailureTag!) < 0)
        {
            if (_issues is null) return false;
            if (type.Details is not null) Enter("tag");
            var isWithin = Report(GesWireException.UnknownTag, OneOf(tags, "#"));
            if (type.Details is not null) Leave();
            if (!isWithin) return false;
        }

        if (details.IsNothing) return true;
        if (type.Details is null) return type.Tags is null ? IsFreeData(in details) || Mismatch(type) : _issues is not null && Report(GesWireException.TypeMismatch, "no details");
        Enter("details");
        var goesOn = Type(type.Details[0], false, in details, strict);
        Leave();
        return goesOn;
    }

    // The identity of a handle; a version in an `@Name` field and a part of a type without one are dropped, as in encoding.
    private bool Handle(GesResolvedHandle type, bool isVersioned, GesHandle handle, GesResolvedType? field)
    {
        if (handle.TypeName != type.Name) return _issues is not null && Report(GesWireException.TypeMismatch, "expected @" + type.Name + (field is { Versioned: true } ? "~" : ""));
        if (!handle.Ref.IsNothing) return _issues is not null && Report(GesWireException.UnresolvedRef, "a handle without a ref");
        if (!Part("id", (type.Root ?? type).Id, handle.Id)) return false;
        if (isVersioned)
        {
            var owner = type.VersionOwner;
            if (handle.HasVersion && owner.Revision is { } revision)
            {
                if (!Part("version", revision, handle.Version)) return false;
            }
            else if (!handle.HasVersion || Hash(owner, handle.Version) is not null)
            {
                if (_issues is null) return false;
                Enter("version");
                var goesOn = Report(handle.HasVersion ? Hash(owner, handle.Version)! : GesWireException.MissingVersion, owner.Revision is not null ? "a revision" : $"a hash of {HashLength(owner)} bytes");
                Leave();
                if (!goesOn) return false;
            }
        }

        return !type.HasPart || Part("part", type.Id, handle.Part);
    }

    private static int HashLength(GesResolvedHandle owner) => owner.VersionKind == GesHandleVersionKind.Sha1 ? 20 : 32;

    // A hash of another algorithm is another type; a longer one is refused as too long before that.
    private static string? Hash(GesResolvedHandle owner, in GesValue version)
    {
        if (version.ValueKind != GesBytecodeTypeKind.Bytes) return GesWireException.TypeMismatch;
        var length = version.AsBytes().Length;
        return length > HashLength(owner) ? GesWireException.TooLong : length < HashLength(owner) ? GesWireException.TypeMismatch : null;
    }

    private bool Part(string name, GesResolvedType type, in GesValue value)
    {
        Enter(name);
        var goesOn = value.IsNothing ? _issues is not null && Report(GesWireException.NothingValue, "expected " + Name(type)) : Type(type, false, in value, false);
        Leave();
        return goesOn;
    }

    private bool HandleMap(GesResolvedType type, in GesValue value, bool strict)
    {
        if (value.CustomTypeName is not null || value.AsMap() is not { } map || map.TextKeyCount != 0) return Mismatch(type);
        if (!Count(type.Max, map.Length, "entr")) return false;
        for (var index = 0; index < map.Length; index++)
        {
            Enter(index);
            Enter("key");
            var goesOn = Handle(type.Handle!, false, map.HandleKey(index)!, null);
            Leave();
            if (goesOn)
            {
                Enter("value");
                goesOn = Union(type.Element!, false, false, map.ValueAt(index), strict);
                Leave();
            }

            Leave();
            if (!goesOn) return false;
        }

        return true;
    }

    // Whether a value is data that a document can hold, where a failure stands for a nothing (GesDocumentFormatter.IsPrintable). The walk
    // keeps its own stack and meets a shared part once, so neither the depth nor the sharing of a value exhausts it; it creates both
    // only for the first nested container.
    private static bool IsFreeData(in GesValue value)
    {
        if (!IsContainer(in value)) return IsPlainData(in value);
        Stack<GesValue>? pending = null;
        HashSet<Storage>? seen = null;
        var next = value;
        while (true)
        {
            if (next.ObjectValue is GesValue[] items)
            {
                for (var index = 0; index < items.Length; index++)
                    if (!Meet(in items[index], ref pending, ref seen)) return false;
            }
            else if (next.Message is { } message)
            {
                for (var index = 0; index < message.Arguments.Count; index++)
                    if (!Meet(message.Arguments.ValueAt(index), ref pending, ref seen)) return false;
            }
            else
            {
                if (next.CustomTypeName is { } name && !GesText.IsTypeName(name)) return false;
                var map = next.AsMap()!;
                for (var index = 0; index < map.Length; index++)
                    if (!Meet(map.ValueAt(index), ref pending, ref seen)) return false;
            }

            if (pending is null || pending.Count == 0) return true;
            next = pending.Pop();
        }
    }

    // Storage by its identity, not by what it equals.
    private readonly struct Storage(object value) : IEquatable<Storage>
    {
        private readonly object _value = value;

        public bool Equals(Storage other) => ReferenceEquals(_value, other._value);

        public override bool Equals(object? other) => other is Storage storage && Equals(storage);

        public override int GetHashCode() => RuntimeHelpers.GetHashCode(_value);
    }

    private static bool Meet(in GesValue child, ref Stack<GesValue>? pending, ref HashSet<Storage>? seen)
    {
        if (!IsContainer(in child)) return IsPlainData(in child);
        if ((seen ??= new HashSet<Storage>()).Add(new Storage(child.ObjectValue!))) (pending ??= new Stack<GesValue>()).Push(child);
        return true;
    }

    private static bool IsContainer(in GesValue value) => value.ObjectValue is GesValue[] or GesValueMap or GesCustomObject or GameEventScriptMessage;

    private static bool IsPlainData(in GesValue value) => value.IsFailure || GesDocumentFormatter.IsPrintable(in value, handles: true);

    private readonly void Enter(string name)
    {
        if (_issues is not null) _steps!.Add(new Step(name, 0, false));
    }

    private readonly void Enter(int index)
    {
        if (_issues is not null) _steps!.Add(new Step(null, index, false));
    }

    private readonly void EnterAlternative(GesResolvedType[] alternatives, GesResolvedType type)
    {
        if (_issues is null) return;
        var quantities = 0;
        foreach (var alternative in alternatives)
            if (alternative.Kind == GesSchemaTypeKind.Quantity) quantities++;
        _steps!.Add(new Step(GesSchemaType.AlternativeTypeName(type.Kind, type.ReferenceName, type.Unit, quantities > 1), 0, true));
    }

    private readonly void Leave()
    {
        if (_issues is not null) _steps!.RemoveAt(_steps.Count - 1);
    }

    private readonly bool Mismatch(GesResolvedType type) => _issues is not null && Report(GesWireException.TypeMismatch, "expected " + Name(type));

    // A field without a value. One that is the default of an earlier sibling was reported there already.
    private readonly bool Missing(string name, string expected)
    {
        Enter(name);
        var place = Where(true);
        var goesOn = _issues!.Exists(issue => issue.Place == place && issue.Code == GesWireException.MissingField) || Report(GesWireException.MissingField, "expected " + expected);
        Leave();
        return goesOn;
    }

    private readonly bool Report(string code, string detail)
    {
        _issues!.Add(new GesSchemaIssue(code, Where(true), Where(false), detail));
        return _issues.Count < _limit;
    }

    // The place with the index of each element, or the wire path without them.
    private readonly string Where(bool isPlace)
    {
        var builder = new StringBuilder();
        foreach (var step in _steps!)
        {
            if (step.Name is null)
            {
                builder.Append('[');
                if (isPlace) builder.Append((step.Index + 1).ToString(CultureInfo.InvariantCulture));
                builder.Append(']');
                continue;
            }

            if (step.IsAlternative) builder.Append(':');
            else if (builder.Length > 0) builder.Append('.');
            builder.Append(step.Name);
        }

        return builder.ToString();
    }

    private static string AtMost(long max, string unit) => $"at most {max.ToString(CultureInfo.InvariantCulture)} {(unit == "entr" ? max == 1 ? "entry" : "entries" : max == 1 ? unit : unit + "s")}";

    private static string Exactly(long max) => $"exactly {max.ToString(CultureInfo.InvariantCulture)} {(max == 1 ? "element" : "elements")}";

    private static string OneOf(string[] names, string prefix) => names.Length == 1 ? "only " + prefix + names[0] : "one of " + Members(names, prefix);

    private static string Members(string[] names, string prefix)
    {
        const int Listed = 12;
        var builder = new StringBuilder();
        for (var index = 0; index < names.Length && index < Listed; index++) builder.Append(index == 0 ? "" : ", ").Append(prefix).Append(names[index]);
        if (names.Length > Listed) builder.Append(" and ").Append((names.Length - Listed).ToString(CultureInfo.InvariantCulture)).Append(" more");
        return builder.ToString();
    }

    private static string Order(GesResolvedDeclaration schema, int count)
    {
        if (count == 0) return "no arguments";
        var labels = new string[count];
        for (var argument = 0; argument < count; argument++) labels[argument] = Label(schema, argument);
        return "the arguments " + Members(labels, "") + " once and in this order";
    }

    private static string Types(GesResolvedType[] alternatives) => string.Join(" | ", Array.ConvertAll(alternatives, Name));

    private static string Name(GesResolvedType type) => type.Kind switch
    {
        GesSchemaTypeKind.Reference => ":" + type.ReferenceName,
        GesSchemaTypeKind.Handle => "@" + type.ReferenceName + (type.Versioned ? "~" : ""),
        GesSchemaTypeKind.Map when type.Handle is { } key => ":Map(@" + key.Name + ")",
        GesSchemaTypeKind.Dependent => "data",
        _ => ":" + type.Kind + (type.Unit == GesQuantityUnit.UnitNone ? "" : "(" + type.Unit.ToSuffix() + ")")
    };

    // The range of a number or a date and time value with the bounds that have a value.
    private readonly string Between(GesResolvedType type, GesResolvedConstraints constraints)
    {
        var lower = GesSchemaRules.Bound(constraints.Lower, _parameters);
        var upper = GesSchemaRules.Bound(constraints.Upper, _parameters);
        if (constraints.Wrapping || lower is null && upper is null) return constraints.Step is null ? "a finite number" : "at most 2^50 steps from zero";
        if (lower is null) return "at most " + Bound(type, upper!.Value);
        if (upper is null) return "at least " + Bound(type, lower.Value);
        return "between " + Bound(type, lower.Value) + " and " + Bound(type, upper.Value);
    }

    // A bound as the language writes it.
    private static string Bound(GesResolvedType type, GesSchemaDecimal bound)
    {
        if (type.Kind == GesSchemaTypeKind.Duration || GesSchemaTypeNames.IsTemporal(type.Kind)) return "'" + GesSchemaTemporal.Write(type.Kind, GesSchemaTemporal.Count(bound)) + "'";
        if (type.Kind == GesSchemaTypeKind.Percentage) return GesValue.GesPercentage(GesSchemaRules.Binary(bound)).ToString();
        var whole = bound.Significand;
        var power = bound.Exponent;
        for (; power > 0 && whole is > -(long.MaxValue / 10) and < long.MaxValue / 10; power--) whole *= 10;
        return (power == 0 ? GesValue.GesInteger(whole, type.Unit) : GesValue.GesFloat(GesSchemaRules.Binary(bound), type.Unit)).ToString();
    }
}
