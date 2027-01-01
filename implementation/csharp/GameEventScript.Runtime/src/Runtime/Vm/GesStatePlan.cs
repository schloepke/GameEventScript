// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Vm;

// The state schema of a handle type, compiled into flat tables, against which one walk both checks a state and normalizes it
// (specs/HostRuntime.md#handles). The walk gives exactly what GesSchemaValueCheck, GesSchemaValues.DocumentShapes and
// GesSchemaValues.NormalizeState give together, or leaves the state to them: they stay the authority that reports why a state
// does not fit. A part that already is in
// normal form is kept as it is. Built once per type and immutable, so hosts on other threads share it.
internal sealed class GesStatePlan
{
    // The most fields of one record: which were left out is kept in this many bits.
    private const int MaxFields = 256;

    // What the walk found out about a state.
    internal enum Outcome
    {
        // It fits and already is in normal form.
        Same,

        // It fits; its normal form is another value.
        Changed,

        // It does not fit.
        Fails,

        // Only the full check decides.
        Unknown,
    }

    private enum NodeKind : byte
    {
        Boolean,
        Number,
        Text,
        Tag,
        Bytes,
        Temporal,
        Spatial,
        Nothing,

        // A failure, whose one element is the type of its details.
        Failure,
        Handle,
        Flags,
        Record,
        List,

        // A Map keyed by handles.
        Map,

        // A Box, Disc or Poly, which GesSchemaValueCheck checks and GesSchemaValues shapes.
        Geometry,

        // Any other type, whose value GesSchemaValueCheck checks and which stays as it is.
        Other,

        // A schema the walk does not know.
        Unknown,
    }

    // The constraints of a number, computed once: a bound without a value excludes nothing.
    private struct Number
    {
        internal bool Integer;
        internal bool Wrapping;
        internal long LowerInteger;
        internal long UpperInteger;
        internal double Lower;
        internal double Upper;

        internal static Number Of(GesResolvedConstraints constraints)
        {
            var number = new Number
            {
                Integer = constraints.Integer,
                Wrapping = constraints.Wrapping,
                LowerInteger = long.MinValue,
                UpperInteger = long.MaxValue,
                Lower = double.NegativeInfinity,
                Upper = double.PositiveInfinity,
            };
            // A state has no parameters, so a bound that names one is not checked.
            if (constraints.Lower is { IsParameter: false } lower)
            {
                number.Lower = double.Parse(lower.Value.Canonical, CultureInfo.InvariantCulture);
                number.LowerInteger = Whole(lower.Value, true, out var beyond);
                if (beyond > 0) number.UpperInteger = long.MinValue;
            }

            if (constraints.Upper is { IsParameter: false } upper)
            {
                number.Upper = double.Parse(upper.Value.Canonical, CultureInfo.InvariantCulture);
                number.UpperInteger = Math.Min(number.UpperInteger, Whole(upper.Value, false, out var beyond));
                if (beyond < 0) number.LowerInteger = long.MaxValue;
            }

            return number;
        }

        // The number of an axis that a block leaves out: zero alone.
        internal static Number Zero => new() { Integer = true };

        // A decimal rounded up or down to an Int64, and the side on which it lies beyond every Int64: 1 above, -1 below, 0 within.
        private static long Whole(GesSchemaDecimal value, bool up, out int beyond)
        {
            beyond = 0;
            var result = value.Significand;
            if (value.Exponent >= 0)
            {
                for (var step = 0; step < value.Exponent; step++)
                {
                    if (result > long.MaxValue / 10 || result < long.MinValue / 10)
                    {
                        beyond = result > 0 ? 1 : -1;
                        return result > 0 ? long.MaxValue : long.MinValue;
                    }

                    result *= 10;
                }

                return result;
            }

            var rest = false;
            for (var step = 0; step < Math.Min(-value.Exponent, 19); step++)
            {
                rest |= result % 10 != 0;
                result /= 10;
            }

            if (rest) result += value.Significand > 0 ? up ? 1 : 0 : up ? 0 : -1;
            return result;
        }

        // GesSchemaRules.Numeric.
        internal readonly bool Holds(bool isInteger, long whole, double number)
        {
            if (Integer && !isInteger)
            {
                if (number != Math.Floor(number) || number >= 9223372036854775808d || number < -9223372036854775808d) return false;
                whole = (long)number;
                isInteger = true;
            }

            if (Wrapping) return isInteger || !double.IsNaN(number) && !double.IsInfinity(number);
            return isInteger ? whole >= LowerInteger && whole <= UpperInteger : !(number < Lower) && !(number > Upper);
        }
    }

    // One alternative of a field, List element or Map value.
    private struct Node
    {
        internal NodeKind Kind;

        // The exact kind of a scalar value; a Number may also be a binary64.
        internal GesBytecodeTypeKind ValueKind;
        internal GesQuantityUnit Unit;
        internal bool IsPercentage;
        internal bool IsExact;

        // Whether the normal form of a value of the alternatives, or of the elements, is in normal form itself, so that a part
        // which a committed state already holds needs no second look.
        internal bool IsStable;

        // Whether a Record in the elements computes fields.
        internal bool HasComputed;
        internal long Max;
        internal Number Number;

        // The alternatives of the elements, the axes of a spatial value, or the record.
        internal int First;
        internal int Count;

        // The record a List with depth holds itself through, or -1, and that depth.
        internal int Recursion;
        internal int Depth;
        internal GesResolvedType Type;
    }

    // A field in the canonical order of its record.
    private struct Field
    {
        internal string Name;
        internal int First;
        internal int Count;
        internal bool IsOptional;

        // Without a value and default the record does not fit.
        internal bool IsRequired;

        // Whether an alternative takes a failure, which is a nothing elsewhere.
        internal bool TakesFailure;

        // Whether every alternative is a schema, so that a sibling's value may only be a Record.
        internal bool IsRecord;

        // Whether the normal form of its value is in normal form itself, and whether a Record inside computes fields.
        internal bool IsStable;
        internal bool HasComputed;

        // Whether a literal default fills a shorter fixed List, and with which element.
        internal bool IsFilled;
        internal GesValue? Fill;
        internal GesValue? DerivedFill;

        // The siblings a default names, one after another, as positions in the record; null without any.
        internal int[]? Siblings;

        // What the literal at the end of the default gives, and what it gives a state a script reads; null when only the full
        // normalization says.
        internal GesValue? Fallback;
        internal GesValue? DerivedFallback;

        // Whether a record that holds this nothing leaves the field out.
        internal readonly bool IsLeftOut(in GesValue value) => IsOptional && value.Kind == GesBytecodeTypeKind.Nothing && !(TakesFailure && value.IsFailure);
    }

    // A schema a state holds.
    private struct Record
    {
        internal string Name;
        internal int First;
        internal int Count;
        internal bool IsRecursive;

        // As for a field; HasDepth is whether a List with depth may stand inside.
        internal bool IsStable;
        internal bool HasDepth;
        internal bool HasComputed;

        // The names of the stored fields, and of the computed ones among them, in canonical order.
        internal string[] StoredKeys;
        internal string[] Keys;

        // The place of each stored and each computed field among all keys.
        internal int[] StoredPlaces;
        internal int[] ComputedPlaces;
        internal GesResolvedComputed[] Computed;
    }

    // The part an earlier state does not have.
    private static readonly GesValue Absent;

    private readonly Node[] _nodes;
    private readonly Field[] _fields;
    private readonly Record[] _records;
    private readonly Number[] _axes;

    // Whether a computed field holds a geometry value, which equals only itself, so that states never share one.
    private readonly bool _computesShapes;

    // The names of the schema set, which a type value must name.
    private readonly GesFileScope _scope;

    private GesStatePlan(Builder builder, GesFileScope scope)
    {
        _nodes = builder.Nodes.ToArray();
        _fields = builder.Fields.ToArray();
        _records = builder.Records.ToArray();
        _axes = builder.Axes.ToArray();
        _scope = scope;
        HasFreeData = Array.Exists(_nodes, node => node.Kind is NodeKind.Other or NodeKind.Unknown);
        _computesShapes = Array.Exists(_records, record => Array.Exists(record.Computed, field => field.Kind is GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc or GesSchemaTypeKind.Poly));
        Settle();
    }

    // Whether a state may hold data of no declared schema, which may hold Records with computed fields.
    internal bool HasFreeData { get; }

    private static readonly object None = new();

    // The plan of a handle type's state, made once and published as one reference, because hosts on other threads may share the
    // type; null without a state or with more fields than a plan holds.
    internal static GesStatePlan? Of(GesHandleType type)
    {
        var plan = System.Threading.Volatile.Read(ref type.StatePlanSlot);
        if (plan is null)
        {
            plan = type.Resolved.State is { } state && Create(state, type.Declarations) is { } made ? made : None;
            System.Threading.Volatile.Write(ref type.StatePlanSlot, plan);
        }

        return plan as GesStatePlan;
    }

    // Compiles a state schema of a set with the given declarations; null for one with too many fields.
    private static GesStatePlan? Create(GesResolvedDeclaration declaration, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        if (declaration.Fields.Length > MaxFields) return null;
        var builder = new Builder(declarations);
        builder.AddRecord(declaration);
        return new GesStatePlan(builder, declaration.Scope);
    }

    // Checks a Record of the state schema and gives its normal form, with the computed fields of every Record when a script reads
    // it. `earlier` is a state in normal form of which the state may hold parts, which need no second look, and `read` what a
    // script reads of it; Nothing without one.
    internal Outcome Normalize(in GesValue state, bool derive, in GesValue earlier, in GesValue read, out GesValue normal)
    {
        var walk = new Walk(this, derive);
        var outcome = walk.Reference(in state, 0, in earlier, in _computesShapes ? ref Absent : ref read);
        normal = outcome == Outcome.Changed ? walk.Value : state;
        return outcome;
    }

    // Checks the fields of a state in canonical order, Nothing for one left out, and puts those whose normal form differs into
    // `changed` by their positions. `committed` holds the entry of the state before in normal form at `slot`; -1 without one.
    internal Outcome Normalize(ReadOnlySpan<GesValue> state, GesInternalStore? committed, int slot, ref List<(int Field, GesValue Value)>? changed)
        => new Walk(this, false).Root(state, committed, slot, ref changed);

    // Marks what is stable and what computes fields: a record depends on those it holds, so until nothing changes any more.
    private void Settle()
    {
        var isSettled = false;
        while (!isSettled)
        {
            isSettled = true;
            for (var index = 0; index < _records.Length; index++)
            {
                ref var record = ref _records[index];
                var isStable = true;
                var hasDepth = false;
                var hasComputed = record.Computed.Length > 0;
                for (var place = record.First; place < record.First + record.Count; place++)
                {
                    ref var field = ref _fields[place];
                    field.IsStable = IsStable(field.First, field.Count, field.IsFilled) && HasStableDefault(in field);
                    field.HasComputed = Computes(field.First, field.Count);
                    isStable &= field.IsStable;
                    hasComputed |= field.HasComputed;
                    hasDepth |= Nests(field.First, field.Count);
                }

                if (isStable != record.IsStable || hasComputed != record.HasComputed || hasDepth != record.HasDepth) isSettled = false;
                record.IsStable = isStable;
                record.HasComputed = hasComputed;
                record.HasDepth = hasDepth;
            }
        }
    }

    // Whether what a field takes for its default is in normal form.
    private bool HasStableDefault(in Field field)
    {
        if (field.Siblings is not null) return false;
        if (field.IsRequired && !field.IsFilled) return true;
        if (field.IsFilled)
        {
            ref readonly var list = ref _nodes[field.First];
            if (field.Fill is not { } fill || !new Walk(this, false).Keeps(in fill, list.First, list.Count)) return false;
        }

        return field.Fallback is { } fallback && new Walk(this, false).Keeps(in fallback, field.First, field.Count);
    }

    // What the walk leaves to the full check may give a state that does not fit when checked again: a fixed List that is shorter
    // than declared and a List with depth inside a union.
    private bool IsStable(int first, int count, bool isFilled = false)
    {
        if (count > 1 && Nests(first, count)) return false;
        for (var index = first; index < first + count; index++)
        {
            ref var node = ref _nodes[index];
            if (node.IsExact && !isFilled) return false;
            switch (node.Kind)
            {
                case NodeKind.Record when !_records[node.First].IsStable: return false;
                case NodeKind.List or NodeKind.Map:
                    node.IsStable = IsStable(node.First, node.Count);
                    if (!node.IsStable) return false;
                    break;
                case NodeKind.Failure when !IsStable(node.First, node.Count): return false;
                case NodeKind.Other when count > 1: return false;
                case NodeKind.Unknown: return false;
            }
        }

        return true;
    }

    private bool Nests(int first, int count)
    {
        for (var index = first; index < first + count; index++)
        {
            ref readonly var node = ref _nodes[index];
            if (node.Kind == NodeKind.Record && _records[node.First].HasDepth) return true;
            if (node.Kind is NodeKind.List or NodeKind.Map or NodeKind.Failure && (node.Recursion >= 0 || Nests(node.First, node.Count))) return true;
        }

        return false;
    }

    private bool Computes(int first, int count)
    {
        var found = false;
        for (var index = first; index < first + count; index++)
        {
            ref var node = ref _nodes[index];
            if (node.Kind == NodeKind.Record) found |= _records[node.First].HasComputed;
            if (node.Kind is not (NodeKind.List or NodeKind.Map or NodeKind.Failure)) continue;
            node.HasComputed = Computes(node.First, node.Count);
            found |= node.HasComputed;
        }

        return found;
    }

    // The places of an earlier Record, walked beside the fields of a schema: its keys are among them, in the same order.
    private struct TwinCursor
    {
        private readonly GesValueMap? _stored;
        private readonly GesValueMap? _read;
        private int _position;
        private int _readPosition;

        internal TwinCursor(in GesValue stored, in GesValue read)
        {
            _stored = Eager(in stored);
            _read = _stored is null ? null : Eager(in read);
            _position = 0;
            _readPosition = 0;
        }

        private static GesValueMap? Eager(in GesValue value) => value.ObjectValue is GesCustomObject { Fields: GesValueMap map } ? map : null;

        // The values of the next field in the two Records.
        internal ref readonly GesValue Next(string name, out int read)
        {
            read = -1;
            if (_stored is null || _position >= _stored.Length || !Same(_stored.KeyAt(_position), name)) return ref Absent;
            if (_read is not null)
            {
                while (_readPosition < _read.Length && !Same(_read.KeyAt(_readPosition), name)) _readPosition++;
                if (_readPosition < _read.Length) read = _readPosition;
            }

            return ref _stored.ValueList[_position++];
        }

        internal readonly ref readonly GesValue Read(int position) => ref position < 0 ? ref Absent : ref _read!.ValueList[position];
    }

    private static bool Same(string left, string right) => ReferenceEquals(left, right) || string.Equals(left, right, StringComparison.Ordinal);

    // Compiles the declarations a state reaches, the state's first.
    private sealed class Builder(IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        private readonly Dictionary<GesResolvedDeclaration, int> _known = new();

        internal List<Node> Nodes { get; } = [];

        internal List<Field> Fields { get; } = [];

        internal List<Record> Records { get; } = [];

        internal List<Number> Axes { get; } = [];

        internal int AddRecord(GesResolvedDeclaration declaration)
        {
            if (_known.TryGetValue(declaration, out var known)) return known;
            var index = Records.Count;
            _known[declaration] = index;
            Records.Add(default);
            var order = declaration.CanonicalFieldOrder;
            var first = Fields.Count;
            var stored = new string[order.Length];
            for (var place = 0; place < order.Length; place++)
            {
                stored[place] = declaration.Fields[order[place]].Name;
                Fields.Add(default);
            }

            for (var place = 0; place < order.Length; place++)
            {
                var field = declaration.Fields[order[place]];
                var made = new Field
                {
                    Name = field.Name,
                    First = AddAlternatives(field.Alternatives),
                    Count = field.Alternatives.Length,
                    IsOptional = field.Marker == GesSchemaFieldMarker.Optional,
                    TakesFailure = GesSchemaRules.FailureType(field.Alternatives) is not null,
                    IsRecord = Array.TrueForAll(field.Alternatives, type => type.Kind == GesSchemaTypeKind.Reference),
                    IsStable = true,
                };
                AddDefaults(declaration, field, order, ref made);
                Fields[first + place] = made;
            }

            var keys = new List<string>(stored);
            foreach (var computed in declaration.Computed) keys.Add(computed.Name);
            keys.Sort(GesText.ScalarComparer);
            // A recursive List inside may have marked the record already.
            var record = Records[index];
            record.Name = declaration.Name;
            record.First = first;
            record.Count = order.Length;
            record.IsStable = true;
            record.StoredKeys = stored;
            record.Keys = keys.ToArray();
            record.StoredPlaces = Array.ConvertAll(stored, name => keys.IndexOf(name));
            record.Computed = declaration.Computed;
            record.ComputedPlaces = Array.ConvertAll(declaration.Computed, field => keys.IndexOf(field.Name));
            Records[index] = record;
            return index;
        }

        private void AddDefaults(GesResolvedDeclaration declaration, GesResolvedField field, int[] order, ref Field result)
        {
            if (GesSchemaRules.Filled(field) is { } list)
            {
                result.IsFilled = true;
                result.Fill = Kept(GesSchemaValues.FillElement(list, field, declarations, false));
                result.DerivedFill = Kept(GesSchemaValues.FillElement(list, field, declarations, true));
            }

            if (GesSchemaRules.KeepsNothing(field))
            {
                result.Fallback = result.DerivedFallback = GesValue.GesNothing();
                return;
            }

            var siblings = new List<int>();
            var current = field;
            for (var depth = 0; depth <= declaration.Fields.Length && current.Default is { } fallback; depth++)
            {
                if (fallback.Kind != GesSchemaDefaultKind.Field)
                {
                    var literal = GesSchemaValues.StateLiteral(current, fallback);
                    result.Fallback = Kept(GesSchemaValues.DefaultState(field, literal, declarations, false));
                    result.DerivedFallback = Kept(GesSchemaValues.DefaultState(field, literal, declarations, true));
                    result.Siblings = siblings.Count == 0 ? null : siblings.ToArray();
                    return;
                }

                var place = Array.FindIndex(order, position => declaration.Fields[position].Name == fallback.Name);
                if (place < 0) break;
                siblings.Add(place);
                current = declaration.Fields[order[place]];
            }

            result.IsRequired = true;
            result.Siblings = siblings.Count == 0 ? null : siblings.ToArray();
        }

        // A value every state may share; an external value is equal only to itself, so each state gets its own.
        private static GesValue? Kept(GesValue? value) => value is { } held && !HoldsExternal(in held) ? value : null;

        private static bool HoldsExternal(in GesValue value)
        {
            if (value.ExternalValue is not null) return true;
            var items = value.ObjectValue as GesValue[] ?? value.AsMap()?.ValueList;
            if (items is null) return false;
            foreach (ref readonly var item in items.AsSpan())
                if (HoldsExternal(in item)) return true;
            return false;
        }

        private int AddAlternatives(GesResolvedType[] types)
        {
            var first = Nodes.Count;
            foreach (var type in types) Nodes.Add(new Node { Kind = NodeKind.Other, Type = type });
            for (var index = 0; index < types.Length; index++) Nodes[first + index] = NodeOf(types[index], types);
            return first;
        }

        private Node NodeOf(GesResolvedType type, GesResolvedType[] types)
        {
            var node = new Node { Kind = NodeKind.Other, Type = type, Unit = type.Unit, Max = type.Max ?? long.MaxValue, Recursion = -1, IsStable = true };
            switch (type.Kind)
            {
                case GesSchemaTypeKind.Boolean:
                    node.Kind = NodeKind.Boolean;
                    break;
                case GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity:
                    node.Kind = NodeKind.Number;
                    node.IsPercentage = type.Kind == GesSchemaTypeKind.Percentage;
                    node.Number = Number.Of(type.Constraints);
                    break;
                case GesSchemaTypeKind.Text:
                    node.Kind = NodeKind.Text;
                    break;
                case GesSchemaTypeKind.Tag:
                    node.Kind = NodeKind.Tag;
                    break;
                case GesSchemaTypeKind.Bytes:
                    node.Kind = NodeKind.Bytes;
                    break;
                case GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector:
                    node.Kind = NodeKind.Spatial;
                    node.ValueKind = type.Kind == GesSchemaTypeKind.Point ? GesBytecodeTypeKind.Point : GesBytecodeTypeKind.Vector;
                    if (type.Axes is { } declared)
                    {
                        node.First = Axes.Count;
                        node.Count = 3;
                        AddAxis(declared, "x");
                        AddAxis(declared, "y");
                        AddAxis(declared, "z");
                    }

                    break;
                case GesSchemaTypeKind.Nothing:
                    node.Kind = NodeKind.Nothing;
                    break;
                case GesSchemaTypeKind.Failure:
                    node.Kind = NodeKind.Failure;
                    if (type.Details is not { } details) break;
                    node.First = AddAlternatives(details);
                    node.Count = details.Length;
                    break;
                case GesSchemaTypeKind.Handle:
                    node.Kind = NodeKind.Handle;
                    break;
                case GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc or GesSchemaTypeKind.Poly:
                    node.Kind = NodeKind.Geometry;
                    break;
                case GesSchemaTypeKind.Flags:
                    node.Kind = NodeKind.Flags;
                    break;
                case GesSchemaTypeKind.Reference:
                    var reference = type.Reference!;
                    var taken = Array.Find(types, other => other.Kind == GesSchemaTypeKind.Reference)!.Reference!;
                    var resolved = type.ReferenceName != taken.Name && declarations.TryGetValue(type.ReferenceName, out var named) ? named : taken;
                    node.Kind = NodeKind.Unknown;
                    if (reference.Kind != GesSchemaKind.Schema || reference.Abstract || type.ReferenceName != reference.Name || !ReferenceEquals(resolved, reference) || reference.Fields.Length > MaxFields) break;
                    node.Kind = NodeKind.Record;
                    node.First = AddRecord(reference);
                    break;
                case GesSchemaTypeKind.List when type.Element is { } element:
                    node.Kind = NodeKind.List;
                    node.IsExact = type.Exact;
                    if (type.Recursion is { } recursion)
                    {
                        node.Recursion = AddRecord(recursion);
                        node.Depth = type.Depth;
                        var record = Records[node.Recursion];
                        record.IsRecursive = true;
                        Records[node.Recursion] = record;
                    }

                    node.First = AddAlternatives(element);
                    node.Count = element.Length;
                    break;
                case GesSchemaTypeKind.Map when type.Handle is not null:
                    node.Kind = NodeKind.Map;
                    node.First = AddAlternatives(type.Element!);
                    node.Count = type.Element!.Length;
                    break;
                case var temporal when temporal != GesSchemaTypeKind.Duration && GesSchemaTypeNames.IsTemporal(temporal):
                    node.Kind = NodeKind.Temporal;
                    node.ValueKind = GesSchemaValues.BytecodeKind(temporal);
                    node.Number.LowerInteger = type.Constraints.Lower is { } lower ? GesSchemaTemporal.Count(lower.Value) : long.MinValue;
                    node.Number.UpperInteger = type.Constraints.Upper is { } upper ? GesSchemaTemporal.Count(upper.Value) : long.MaxValue;
                    break;
            }

            return node;
        }

        private void AddAxis(GesResolvedAxis[] declared, string name)
            => Axes.Add(Array.Find(declared, candidate => candidate.Axis == name) is { } axis ? Number.Of(axis.Constraints) : Number.Zero);
    }

    // One walk over a state, which reads values in place.
    private struct Walk
    {
        // More visits in alternatives that failed are left to the full check, which remembers what each container answered.
        private const int MostWasted = 8192;

        private readonly GesStatePlan _plan;
        private readonly bool _derive;

        // The normal form of the part visited last, when it is another value.
        private GesValue _value;
        private int _visits;
        private int _wasted;
        private int _unions;

        // How many Records of each recursive schema enclose the value; null until the first.
        private int[]? _levels;

        internal Walk(GesStatePlan plan, bool derive)
        {
            _plan = plan;
            _derive = derive;
            _value = default;
            _visits = 0;
            _wasted = 0;
            _unions = 0;
            _levels = null;
        }

        internal readonly GesValue Value => _value;

        // Whether a value of the alternatives already is in normal form.
        internal bool Keeps(in GesValue state, int first, int count) => Union(in state, first, count, in Absent, in Absent) == Outcome.Same;

        // A Record of a schema, or a Map of its fields.
        internal Outcome Reference(in GesValue state, int index, in GesValue earlier, in GesValue read)
        {
            ref readonly var record = ref _plan._records[index];
            GesValueMap map;
            var isMade = true;
            if (state.ObjectValue is GesCustomObject custom)
            {
                // Reading the Map of a lazy Record charges for it, as the full check does also for a Record of another schema.
                map = custom.Map;
                if (!Same(custom.TypeName, record.Name)) return Outcome.Fails;
                isMade = custom.Lazy is not null;
            }
            else if (state.ObjectValue is GesValueMap entries) map = entries;
            else return Outcome.Fails;

            var outcome = Body(map, in record, index, in earlier, in read);
            if (outcome != Outcome.Same || !isMade) return outcome;
            _value.SetRecord(record.Name, map);
            return Outcome.Changed;
        }

        private Outcome Body(GesValueMap map, in Record record, int index, in GesValue earlier, in GesValue read)
        {
            _visits++;
            if (!record.IsRecursive) return Content(map, in record, in earlier, in read);
            _levels ??= new int[_plan._records.Length];
            _levels[index]++;
            var outcome = Content(map, in record, in earlier, in read);
            _levels[index]--;
            return outcome;
        }

        private Outcome Content(GesValueMap map, in Record record, in GesValue earlier, in GesValue read)
            => _derive && record.Computed.Length > 0 ? Derived(map, in record, in earlier, in read) : Stored(map, in record, in earlier, in read);

        // The value of a field a record leaves out: Same for one that stays out, Changed with the value.
        private Outcome Missing(GesValueMap map, in Field field, in Record record)
        {
            if (field.Siblings is { } siblings)
                foreach (var sibling in siblings)
                    if (map.Get(_plan._fields[record.First + sibling].Name) is { } given)
                        return Take(in given, in field);
            return Fallback(in field);
        }

        // The value of the sibling a field takes its default from.
        private Outcome Take(in GesValue given, in Field field)
        {
            if (given.Kind == GesBytecodeTypeKind.Nothing)
            {
                if (field.IsOptional) return Outcome.Same;
            }
            else if (given.Kind is GesBytecodeTypeKind.List or GesBytecodeTypeKind.Map or GesBytecodeTypeKind.Custom) return Outcome.Unknown;
            else if (field.IsRecord) return Outcome.Fails;
            // Only a field of one type takes a sibling's value, so a failure is a nothing here.
            _value = given.Kind == GesBytecodeTypeKind.Nothing ? default : given;
            return Outcome.Changed;
        }

        private Outcome Fallback(in Field field)
        {
            if (field.IsRequired) return field.IsOptional ? Outcome.Same : Outcome.Fails;
            if ((_derive ? field.DerivedFallback : field.Fallback) is not { } fallback) return Outcome.Unknown;
            if (fallback.IsNothing && field.IsOptional) return Outcome.Same;
            _value = fallback;
            return Outcome.Changed;
        }

        // The stored fields alone; the values are copied only from the first one that changes.
        private Outcome Stored(GesValueMap map, in Record record, in GesValue earlier, in GesValue read)
        {
            Span<ulong> left = stackalloc ulong[MaxFields / 64];
            left.Clear();
            var values = map.ValueList;
            GesValue[]? output = null;
            var written = 0;
            var leftOut = 0;
            var hasOtherKeys = false;
            var position = 0;
            var twins = new TwinCursor(in earlier, in read);
            for (var index = 0; index < record.Count; index++)
            {
                ref readonly var field = ref _plan._fields[record.First + index];
                ref readonly var twin = ref twins.Next(field.Name, out var twinRead);
                Outcome outcome;
                var given = position;
                if (position < values.Length && Same(map.KeyAt(position), field.Name))
                {
                    position++;
                    outcome = FieldValue(in values[given], in field, in twin, in twins.Read(twinRead));
                    if (outcome == Outcome.Same && !field.IsLeftOut(in values[given]))
                    {
                        if (output is not null) Append(ref output, ref written, in values[given]);
                        continue;
                    }
                }
                else
                {
                    outcome = Missing(map, in field, in record);
                    if (outcome == Outcome.Same)
                    {
                        left[index >> 6] |= 1UL << (index & 63);
                        leftOut++;
                        continue;
                    }
                }

                if (outcome is Outcome.Fails or Outcome.Unknown) return outcome;
                if (output is null)
                {
                    output = new GesValue[values.Length];
                    Array.Copy(values, output, given);
                    written = given;
                }

                if (outcome == Outcome.Same)
                {
                    // An optional field that holds nothing is left out.
                    left[index >> 6] |= 1UL << (index & 63);
                    leftOut++;
                    hasOtherKeys = true;
                    continue;
                }

                if (given == position) hasOtherKeys = true;
                Append(ref output, ref written, in _value);
            }

            if (position < values.Length) return Outcome.Fails;
            if (output is null) return Outcome.Same;
            if (written != output.Length) Array.Resize(ref output, written);
            _value.SetRecord(record.Name, !hasOtherKeys ? map.WithValues(output) : new GesValueMap(leftOut == 0 ? record.StoredKeys : Names(record.StoredKeys, left, leftOut), output));
            return Outcome.Changed;
        }

        private static void Append(ref GesValue[] output, ref int written, in GesValue value)
        {
            if (written == output.Length) Array.Resize(ref output, Math.Max(4, written * 2));
            output[written++] = value;
        }

        private static string[] Names(string[] keys, ReadOnlySpan<ulong> left, int leftOut)
        {
            var names = new string[keys.Length - leftOut];
            var count = 0;
            for (var index = 0; index < keys.Length; index++)
                if (((left[index >> 6] >> (index & 63)) & 1) == 0) names[count++] = keys[index];
            return names;
        }

        // The fields of the state itself.
        internal Outcome Root(ReadOnlySpan<GesValue> state, GesInternalStore? committed, int slot, ref List<(int Field, GesValue Value)>? changed)
        {
            ref readonly var record = ref _plan._records[0];
            if (record.IsRecursive)
            {
                _levels = new int[_plan._records.Length];
                _levels[0] = 1;
            }

            for (var index = 0; index < record.Count; index++)
            {
                ref readonly var field = ref _plan._fields[index];
                ref readonly var given = ref state[index];
                // A failure without its alternative is a nothing, which takes its place.
                var isLost = given.IsNothing && given.IsFailure && !field.TakesFailure;
                var outcome = given.IsNothing && (isLost || !given.IsFailure) ? Missing(state, in field) : FieldValue(in given, in field, in committed is null ? ref Absent : ref committed.Field(slot, index), in Absent);
                if (outcome == Outcome.Same)
                {
                    if (isLost) (changed ??= []).Add((index, default));
                    continue;
                }

                if (outcome != Outcome.Changed) return outcome;
                // A required field that may hold nothing keeps it.
                if (given.IsNothing && !given.IsFailure && _value.IsNothing) continue;
                (changed ??= []).Add((index, _value));
            }

            return changed is null ? Outcome.Same : Outcome.Changed;
        }

        private Outcome Missing(ReadOnlySpan<GesValue> state, in Field field)
        {
            if (field.Siblings is { } siblings)
                foreach (var sibling in siblings)
                    if (!state[sibling].IsNothing)
                        return Take(in state[sibling], in field);
            return Fallback(in field);
        }

        // The stored fields and then the computed ones, each reading the fields and the computed fields before it.
        private Outcome Derived(GesValueMap map, in Record record, in GesValue earlier, in GesValue read)
        {
            var values = map.ValueList;
            var twins = new TwinCursor(in earlier, in read);
            var scope = new GesStatePlanScope(record.Keys);
            var position = 0;
            for (var index = 0; index < record.Count; index++)
            {
                ref readonly var field = ref _plan._fields[record.First + index];
                ref readonly var twin = ref twins.Next(field.Name, out var twinRead);
                ref var place = ref scope.Values[record.StoredPlaces[index]];
                Outcome outcome;
                if (position < values.Length && Same(map.KeyAt(position), field.Name))
                {
                    ref readonly var given = ref values[position++];
                    outcome = FieldValue(in given, in field, in twin, in twins.Read(twinRead));
                    if (outcome == Outcome.Same && !field.IsLeftOut(in given))
                    {
                        place = given;
                        continue;
                    }
                }
                else outcome = Missing(map, in field, in record);

                if (outcome is Outcome.Fails or Outcome.Unknown) return outcome;
                if (outcome == Outcome.Same) scope.Leave(record.StoredPlaces[index]);
                else place = _value;
            }

            if (position < values.Length) return Outcome.Fails;
            for (var index = 0; index < record.Computed.Length; index++)
                scope.Values[record.ComputedPlaces[index]] = GesSchemaValues.ComputedValue(record.Computed[index], scope);
            _value.SetRecord(record.Name, scope.Present());
            return Outcome.Changed;
        }

        private Outcome FieldValue(in GesValue state, in Field field, in GesValue earlier, in GesValue read)
        {
            if (field.IsOptional && state.IsNothing) return field.TakesFailure && state.IsFailure ? Failure(in state, field.First, field.Count) : Outcome.Same;
            if (IsKnown(in state, in earlier, in read, field.IsStable, field.HasComputed, out var known)) return known;
            return field.IsFilled ? List(in state, in _plan._nodes[field.First], _derive ? field.DerivedFill : field.Fill, in earlier, in read) : Union(in state, field.First, field.Count, in earlier, in read);
        }

        // What is known of a part that the earlier state holds as well: it is in normal form, and what a script reads of it.
        private bool IsKnown(in GesValue state, in GesValue earlier, in GesValue read, bool isStable, bool hasComputed, out Outcome known)
        {
            known = Outcome.Same;
            if (!isStable || earlier.Kind == GesBytecodeTypeKind.Nothing || !state.IsIdentical(in earlier)) return false;
            if (!_derive || !hasComputed) return true;
            if (read.Kind == GesBytecodeTypeKind.Nothing) return false;
            _value = read;
            known = Outcome.Changed;
            return true;
        }

        // The first alternative that holds decides. An earlier part may have taken another one, so its own parts say nothing then.
        private Outcome Union(in GesValue state, int first, int count, in GesValue earlier, in GesValue read)
        {
            if (count == 1) return Alternative(in state, in _plan._nodes[first], in earlier, in read);
            _unions++;
            var outcome = Several(in state, first, count);
            _unions--;
            return outcome;
        }

        private Outcome Several(in GesValue state, int first, int count)
        {
            if (state.IsFailure) return Failure(in state, first, count);
            for (var index = first; index < first + count; index++)
            {
                var before = _visits;
                var outcome = Alternative(in state, in _plan._nodes[index], in Absent, in Absent);
                if (outcome != Outcome.Fails) return outcome;
                _wasted += _visits - before;
                if (_wasted > MostWasted && _wasted > _visits - _visits / 8) return Outcome.Unknown;
            }

            return Outcome.Fails;
        }

        // A failure takes its own alternative; without one it is a nothing.
        private Outcome Failure(in GesValue state, int first, int count)
        {
            var takesNothing = false;
            for (var index = first; index < first + count; index++)
            {
                ref readonly var node = ref _plan._nodes[index];
                takesNothing |= node.Kind == NodeKind.Nothing;
                if (node.Kind != NodeKind.Failure) continue;
                var details = state.FailureDetails;
                if (GesSchemaRules.Failure(node.Type, state.FailureTag!, !details.IsNothing) is not null) return Outcome.Fails;
                if (details.IsNothing) return Outcome.Same;
                var outcome = Alternative(in details, in _plan._nodes[node.First], in Absent, in Absent);
                if (outcome == Outcome.Changed) _value = GesValue.Failure(state.FailureTag!, _value);
                return outcome;
            }

            _value = default;
            return takesNothing ? Outcome.Changed : Outcome.Fails;
        }

        private Outcome Alternative(in GesValue state, in Node node, in GesValue earlier, in GesValue read)
        {
            switch (node.Kind)
            {
                case NodeKind.Record: return Reference(in state, node.First, in earlier, in read);
                case NodeKind.List: return List(in state, in node, null, in earlier, in read);
                case NodeKind.Map: return HandleMap(in state, in node);
                case NodeKind.Geometry: return Geometry(in state, in node);
                case NodeKind.Unknown: return Outcome.Unknown;
                case NodeKind.Other when state.HoldsFailure:
                    // Free data takes no failure.
                    if (!Holds(in state, in node)) return Outcome.Fails;
                    _value = state.WithoutFailures();
                    return Outcome.Changed;
                default: return Holds(in state, in node) ? Outcome.Same : Outcome.Fails;
            }
        }

        private readonly bool Holds(in GesValue state, in Node node)
        {
            var kind = state.Kind;
            switch (node.Kind)
            {
                case NodeKind.Boolean: return kind == GesBytecodeTypeKind.Boolean;
                case NodeKind.Number:
                    // A number without a value is Nothing, which no Number is.
                    return kind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float or GesBytecodeTypeKind.Percentage && kind == GesBytecodeTypeKind.Percentage == node.IsPercentage && state.Unit == node.Unit
                        && (kind == GesBytecodeTypeKind.Integer ? node.Number.Holds(true, state.IntegerValue, 0) : !double.IsNaN(state.FloatValue) && node.Number.Holds(false, 0, state.FloatValue));
                case NodeKind.Text: return kind == GesBytecodeTypeKind.Text && Fits(state.TextValue, node.Max);
                case NodeKind.Tag:
                    if (kind != GesBytecodeTypeKind.Tag) return false;
                    var name = state.TextValue;
                    return (node.Type.Tags is not { } tags || Array.IndexOf(tags, name) >= 0) && Fits(name, node.Max);
                case NodeKind.Bytes: return kind == GesBytecodeTypeKind.Bytes && state.AsBytes().Length <= node.Max;
                case NodeKind.Temporal: return kind == node.ValueKind && state.IntegerValue >= node.Number.LowerInteger && state.IntegerValue <= node.Number.UpperInteger;
                case NodeKind.Spatial:
                    if (kind != node.ValueKind || state.Unit != node.Unit) return false;
                    var axes = _plan._axes.AsSpan(node.First, node.Count);
                    return axes.Length == 0 || axes[0].Holds(false, 0, state.X) && axes[1].Holds(false, 0, state.Y) && axes[2].Holds(false, 0, state.Z);
                case NodeKind.Nothing: return state.IsNothing;
                case NodeKind.Handle: return kind == GesBytecodeTypeKind.Handle && GesSchemaRules.Handle(node.Type.Handle!, null, node.Type.Versioned, state.Handle!) is null;
                case NodeKind.Flags: return kind == GesBytecodeTypeKind.Map && Flags((GesValueMap)state.ObjectValue!, node.Type.Tags!);
                default: return GesSchemaValueCheck.Holds(node.Type, state, _plan._scope);
            }
        }

        private static bool Fits(string text, long max) => max >= 3L * text.Length || max >= text.Length && Encoding.UTF8.GetByteCount(text) <= max;

        // Each key names a member and each value is a Boolean.
        private static bool Flags(GesValueMap map, string[] members)
        {
            for (var index = 0; index < map.Length; index++)
                if (map.HandleKey(index) is not null || map.ValueList[index].Kind != GesBytecodeTypeKind.Boolean || Array.IndexOf(members, map.KeyAt(index)) < 0) return false;
            return true;
        }

        // A geometry value stays; the Map or List of its parts becomes one.
        private Outcome Geometry(in GesValue state, in Node node)
        {
            if (!GesSchemaValueCheck.Holds(node.Type, state, _plan._scope)) return Outcome.Fails;
            if (state.ExternalValue is not null) return Outcome.Same;
            _value = GesSchemaValues.DocumentShape([node.Type], state, "", null);
            return _value.ExternalValue is null ? Outcome.Unknown : Outcome.Changed;
        }

        // `fill` is the element with which the default of a field fills its shorter fixed List.
        private Outcome List(in GesValue state, in Node node, in GesValue? fill, in GesValue earlier, in GesValue read)
        {
            if (state.Kind != GesBytecodeTypeKind.List || state.ObjectValue is not GesValue[] items) return Outcome.Fails;
            _visits++;
            var count = items.Length;
            if (node.Recursion >= 0 && count > 0 && (_levels is null ? 0 : _levels[node.Recursion]) >= node.Depth) return _unions > 0 ? Outcome.Unknown : Outcome.Fails;
            if (count > node.Max) return Outcome.Fails;
            var missing = node.IsExact ? (int)(node.Max - count) : 0;
            if (missing > 0 && fill is null) return Outcome.Unknown;
            var stored = earlier.Kind == GesBytecodeTypeKind.List ? earlier.ObjectValue as GesValue[] : null;
            var storedRead = stored is not null && read.Kind == GesBytecodeTypeKind.List && read.ObjectValue is GesValue[] list && list.Length == stored.Length ? list : null;
            GesValue[]? output = null;
            for (var index = 0; index < count; index++)
            {
                ref readonly var item = ref items[index];
                ref readonly var twin = ref stored is null || index >= stored.Length ? ref Absent : ref stored[index];
                ref readonly var twinRead = ref storedRead is null || index >= storedRead.Length ? ref Absent : ref storedRead[index];
                if (!IsKnown(in item, in twin, in twinRead, node.IsStable, node.HasComputed, out var outcome)) outcome = Union(in item, node.First, node.Count, in twin, in twinRead);
                if (outcome is Outcome.Fails or Outcome.Unknown) return outcome;
                if (outcome == Outcome.Changed && output is null)
                {
                    output = new GesValue[count + missing];
                    Array.Copy(items, output, index);
                }

                if (output is not null) output[index] = outcome == Outcome.Changed ? _value : item;
            }

            if (missing > 0)
            {
                if (output is null)
                {
                    output = new GesValue[count + missing];
                    Array.Copy(items, output, count);
                }

                Array.Fill(output, fill!.Value, count, missing);
            }

            if (output is null) return Outcome.Same;
            _value.SetList(output);
            return Outcome.Changed;
        }

        private Outcome HandleMap(in GesValue state, in Node node)
        {
            if (state.Kind != GesBytecodeTypeKind.Map) return Outcome.Fails;
            _visits++;
            var map = (GesValueMap)state.ObjectValue!;
            var values = map.ValueList;
            if (values.Length > node.Max) return Outcome.Fails;
            GesValue[]? output = null;
            for (var index = 0; index < values.Length; index++)
            {
                if (map.HandleKey(index) is not { } handle || GesSchemaRules.Handle(node.Type.Handle!, null, false, handle) is not null) return Outcome.Fails;
                var outcome = Union(in values[index], node.First, node.Count, in Absent, in Absent);
                if (outcome is Outcome.Fails or Outcome.Unknown) return outcome;
                if (outcome == Outcome.Changed && output is null)
                {
                    output = new GesValue[values.Length];
                    Array.Copy(values, output, index);
                }

                if (output is not null) output[index] = outcome == Outcome.Changed ? _value : values[index];
            }

            if (output is null) return Outcome.Same;
            _value.SetMap(map.WithValues(output));
            return Outcome.Changed;
        }
    }
}

// The fields of one Record as its computed fields read them, at the places of all its keys; nothing for one left out.
internal sealed class GesStatePlanScope : GesComputedScope
{
    private readonly string[] _keys;
    private List<int>? _left;

    internal GesStatePlanScope(string[] keys)
    {
        _keys = keys;
        Values = new GesValue[keys.Length];
    }

    internal GesValue[] Values { get; }

    internal void Leave(int place) => (_left ??= []).Add(place);

    // The fields without those left out.
    internal GesValueMap Present()
    {
        if (_left is null) return new GesValueMap(_keys, Values);
        var names = new string[_keys.Length - _left.Count];
        var present = new GesValue[names.Length];
        var count = 0;
        for (var index = 0; index < _keys.Length; index++)
        {
            if (_left.Contains(index)) continue;
            names[count] = _keys[index];
            present[count++] = Values[index];
        }

        return new GesValueMap(names, present);
    }

    internal override GesComputedValue Read(string[] path, bool percentage) => GesSchemaValues.ComputedOperand(Walk(path));

    internal override bool Has(string[] path) => Walk(path).Kind != GesBytecodeTypeKind.Nothing;

    internal override int Count(string[] path) => Walk(path).ObjectValue is GesValue[] items ? items.Length : 0;

    internal override GesComputedScope Element(string[] path, int index) => GesSchemaValues.ElementScope(((GesValue[])Walk(path).ObjectValue!)[index]);

    private GesValue Walk(string[] path)
    {
        var place = Place(path[0]);
        if (place < 0) return default;
        var current = Values[place];
        for (var segment = 1; segment < path.Length; segment++)
        {
            if (current.MaterializedMap()?.Get(path[segment]) is not { } found) return default;
            current = found;
        }

        return current;
    }

    private int Place(string name)
    {
        for (var index = 0; index < _keys.Length; index++)
            if (ReferenceEquals(_keys[index], name)) return index;
        return Array.IndexOf(_keys, name);
    }
}
