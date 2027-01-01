// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Vm;

// The entry's field a verb's path starts at, the default records on the path, from the outside in, which the constructors of the
// Program build without arguments, and the most elements the List at its end may hold; long.MaxValue without a bound.
internal sealed record GesStoredPlace(int Field, GesValue[] Records, long Bound);

// The host's storage of one internal handle type (specs/Language.md#stores, specs/HostRuntime.md#internal-stores): the
// keys in key order with one column per field in canonical field order, the revision and the logical bytes of each
// entry. It answers state reads as the type's resolver, so reads take the same path as every other handle type.
internal sealed class GesInternalStore : IGesHandleResolver
{
    private const int InitialCapacity = 8;

    // What reads built of one entry since its last change.
    private sealed class EntryView
    {
        // The Record of the entry; Nothing until it is read.
        internal GesValue Record;

        // The state as a script reads it, computed fields included, and the key with its revision where the type is versioned:
        // built at the first native read or resolve after a change (specs/HostRuntime.md#reading-the-storage).
        internal GesValue State;
        internal GesHandle? Handle;

        // A Record and state from before the last change, whose unchanged parts the next state takes over.
        internal GesValue EarlierRecord;
        internal GesValue EarlierState;
    }

    private GesHandle[] _keys = [];
    private long[] _revisions = [];
    // The type's revision counter: every change takes its next value (specs/HostRuntime.md#internal-stores).
    private long _revision;
    private long[] _bytes = [];
    private GesValue[][] _columns = [];
    // What reads built of each entry, made at its first read.
    private EntryView?[] _views = [];
    // The entries as the last commit print wrote them, by slot, all in one format, at one level and in one form; null until a commit prints the
    // store (specs/HostRuntime.md#commit-writer). An entry without a text has none in its place.
    private GesEntryText[]? _texts;
    private GesDocumentFormat? _textFormat;
    private int _textLevel;
    private bool _textUtf8;
    private string[] _fieldNames = [];
    private GesValue[] _defaults = [];
    // The element bound of each list field of an external store's schema; 0 for none.
    private long[] _listBounds = [];
    private bool[] _keepsNothing = [];
    // The computed fields of the schemas an external store's state reaches, by name, which a resolved state carries and the
    // stored fields leave out; null when none has any.
    private Dictionary<string, GesResolvedComputed[]>? _computed;

    // The indexes of the declared fields of an external state in canonical order; null without added fields, where every field is one.
    private readonly int[]? _declared;

    // What the store knows of the places its Programs' verbs write inside a field, by the path's text; null before the first.
    private Dictionary<string, GesStoredPlace>? _places;

    internal GesInternalStore(GesHandleType type, ulong hash, long entryBytes)
    {
        Type = type;
        Hash = hash;
        MaxEntryBytes = entryBytes;
    }

    // The fields of `@Conflict` in canonical order (specs/Language.md#parked-conflicts).
    internal static readonly string[] ConflictFields = ["author", "base", "current", "entry", "path", "proposed", "transaction"];

    // The host's built-in `@Conflict` store, whose fields are fixed and default to nothing.
    internal static GesInternalStore Conflicts()
    {
        var store = new GesInternalStore(GesHandleType.Conflict, 0, 0);
        store._fieldNames = ConflictFields;
        store._defaults = new GesValue[ConflictFields.Length];
        store._listBounds = new long[ConflictFields.Length];
        store._columns = new GesValue[ConflictFields.Length][];
        for (var field = 0; field < store._columns.Length; field++) store._columns[field] = [];
        store.HasDefaults = true;
        return store;
    }

    // The store of an external type (specs/HostRuntime.md#sources): the host's own storage when the source is null, else
    // the shadow of a native source, which holds only the entries a running block touches. Its fields are the state
    // schema's fields in canonical order, with their literal defaults.
    internal GesInternalStore(GesHandleType type, IGesHandleResolver? source, bool writable)
    {
        Type = type;
        Source = source;
        Writable = source is null || writable;
        var schema = type.Resolved.State!;
        var names = new string[schema.Fields.Length];
        for (var index = 0; index < names.Length; index++) names[index] = schema.Fields[index].Name;
        Array.Sort(names, GesText.ScalarComparer);
        var defaults = new GesValue[names.Length];
        for (var index = 0; index < names.Length; index++)
            defaults[index] = GesSchemaValues.LiteralDefault(Array.Find(schema.Fields, field => field.Name == names[index])!);
        var bounds = new long[names.Length];
        for (var index = 0; index < names.Length; index++)
            if (Array.Find(schema.Fields, field => field.Name == names[index])!.Alternatives is [{ Kind: GesSchemaTypeKind.List, Max: { } max }])
                bounds[index] = max;
        _fieldNames = names;
        _defaults = defaults;
        _listBounds = bounds;
        _keepsNothing = Array.ConvertAll(names, name => GesSchemaRules.KeepsNothing(Array.Find(schema.Fields, field => field.Name == name)!));
        _computed = ReachedComputed(schema);
        if (schema.Added.Length > 0) _declared = Array.ConvertAll(schema.DeclaredNames(), FieldIndex);
        _columns = new GesValue[names.Length][];
        for (var field = 0; field < _columns.Length; field++) _columns[field] = [];
        HasDefaults = true;
    }

    internal GesHandleType Type { get; }

    // Whether a schema the state reaches computes fields, which a script's read of a state adds.
    internal bool HasComputed => _computed is not null;

    // Whether the store holds an external type, whose entries the commit checks against the state schema.
    internal bool External => !Type.IsInternal;

    // The native source of an external type, or null when the host stores the entries itself.
    internal IGesHandleResolver? Source { get; }

    // Whether the host's blocks may change the store: its own storage or a writable native source.
    internal bool Writable { get; } = true;

    // Whether the store is the read-only shadow of an authoritative source, which scripts read but cannot change.
    internal bool ReadOnly => !Writable;

    // The store of the type's root when the host's own storage keeps both and an entry needs its root: an attached type or a
    // keyed one with `on remove cascade` or `on remove restrict`
    // (specs/HostRuntime.md#entries-and-their-root). Null for every other store, whose entries the root does not concern.
    internal GesInternalStore? RootStore { get; set; }

    // The stores whose RootStore this is, by type name; null without any.
    internal List<GesInternalStore>? Dependents { get; set; }

    // The canonical hash of the declaration the store was created for; a Program that declares the type again must match it.
    internal ulong Hash { get; }

    // The bytes of one entry with full lists that the declaration's StoreType binding carries; 0 for an external type.
    internal long MaxEntryBytes { get; }

    internal int Count { get; private set; }

    // Whether the host applied a reported batch of the store's native source; printing a read-only source waits for one.
    internal bool Reported { get; set; }

    // The deferred sends that watch the store.
    internal int Watchers { get; set; }

    // The distinct targets of the store that subscriptions hold (specs/HostRuntime.md#subscriptions).
    internal int Subscriptions { get; set; }

    // The native listeners of the store's changes in registration order, or null (specs/HostRuntime.md#store-listeners).
    internal IGesStoreListener[]? Listeners { get; set; }

    // Counts the changes of the entries, so that a native enumeration notices one (specs/HostRuntime.md#reading-the-storage).
    internal int Stamp { get; private set; }

    // The first entry that waits for Compact to take it out; int.MaxValue without one.
    private int _released = int.MaxValue;

    // Counts what moves entries to other slots, so that a pending row knows whether the slot it found still holds.
    internal int Layout { get; private set; }

    // Whether the host enforces leases on the type's entries, which end with them.
    internal bool Leased { get; set; }

    // Whether a commit records the store's events: while a send watches it, a listener hears it or leases end with its entries.
    internal bool RecordsEvents => Watchers > 0 || Listeners is not null || Leased;

    // The logical bytes of all entries.
    internal long Bytes { get; private set; }

    // Whether the store knows its fields and defaults, which the first block that writes it passes once.
    internal bool HasDefaults { get; private set; }

    internal int FieldCount => _fieldNames.Length;

    internal string FieldName(int field) => _fieldNames[field];

    // The field a verb's field operand names, or -1: its position among the declared fields of the state in canonical order, so that
    // it says the same for a Program and a host of which only one knows fields an `extend schema` block adds
    // (specs/Bytecode.md#transactions). Those a verb names by a path.
    internal int OperandField(int operand)
    {
        if (_declared is null) return operand < _fieldNames.Length ? operand : -1;
        return operand < _declared.Length ? _declared[operand] : -1;
    }

    // The field's index in canonical order, or -1.
    internal int FieldIndex(string name)
    {
        for (var field = 0; field < _fieldNames.Length; field++)
            if (string.Equals(_fieldNames[field], name, StringComparison.Ordinal)) return field;
        return -1;
    }

    // The state schema's field at a canonical index of an external store; null for an internal one, whose Program casts.
    internal GesResolvedField? StateField(int field)
    {
        if (!External) return null;
        foreach (var candidate in Type.Resolved.State!.Fields)
            if (string.Equals(candidate.Name, _fieldNames[field], StringComparison.Ordinal)) return candidate;
        return null;
    }

    // The most elements an append may leave in a list field; long.MaxValue without a bound.
    internal long ListBound(int field) => field < _listBounds.Length && _listBounds[field] > 0 ? _listBounds[field] : long.MaxValue;

    internal ReadOnlySpan<GesValue> Defaults => _defaults;

    internal GesHandle Key(int slot) => _keys[slot];

    internal long Revision(int slot) => _revisions[slot];

    // The latest value of the type's revision counter.
    internal long LastRevision => _revision;

    // The revision counter as the running function call will leave it, 0 while it changed no entry.
    internal long StagedRevision { get; set; }

    // What the reads of a function call ask instead of the type's source once the call changed an entry; made once.
    internal GesHandleBinding? StagedBinding { get; set; }

    internal long EntryBytes(int slot) => _bytes[slot];

    internal ref readonly GesValue Field(int slot, int field) => ref _columns[field][slot];

    // Checks the fields of an entry against the state schema and normalizes them in place; `slot` is that of the committed entry or
    // negative. False when they do not fit, which leaves them as they were.
    internal bool Normalize(Span<GesValue> fields, int slot)
    {
        if (GesStatePlan.Of(Type) is { } plan)
        {
            List<(int Field, GesValue Value)>? changed = null;
            // Only the host's own entries are known to be in normal form; a source's model answer is not checked.
            var outcome = plan.Normalize(fields, slot >= 0 && Source is null ? this : null, slot, ref changed);
            if (outcome == GesStatePlan.Outcome.Fails) return false;
            if (outcome != GesStatePlan.Outcome.Unknown)
            {
                if (changed is not null)
                    foreach (var (field, value) in changed) fields[field] = value;
                if (!plan.HasFreeData || _computed is null) return true;
                // Data of no declared schema may hold Records of the schemas with their computed fields, which stay out.
                for (var field = 0; field < fields.Length; field++) fields[field] = GesSchemaValues.WithoutComputed(_computed, fields[field]);
                return true;
            }
        }

        if (GesHandleStates.Normalized(Type, StateRecord(fields)) is not { } state) return false;
        ReadState(state, fields);
        return true;
    }

    // Learns the fields and their defaults from the Record the type's constructor builds without arguments.
    internal void SetDefaults(in GesValue record)
    {
        if (HasDefaults || record.ObjectValue is not GesCustomObject custom) return;
        var map = custom.Map;
        var names = new string[map.Length];
        var defaults = new GesValue[map.Length];
        for (var index = 0; index < names.Length; index++)
        {
            names[index] = map.KeyAt(index);
            defaults[index] = map.ValueAt(index).WithoutFailures();
        }

        _fieldNames = names;
        _defaults = defaults;
        var columns = new GesValue[names.Length][];
        for (var field = 0; field < columns.Length; field++) columns[field] = new GesValue[_keys.Length];
        _columns = columns;
        HasDefaults = true;
    }

    // The place of a verb inside a field, or null before the Program recorded its default records.
    internal GesStoredPlace? Place(string path) => _places is not null && _places.TryGetValue(path, out var place) ? place : null;

    internal void SetPlace(string path, GesStoredPlace place) => (_places ??= new(StringComparer.Ordinal))[path] = place;

    // The slot of the key, or the bitwise complement of the slot it would take.
    internal int Find(GesHandle key)
    {
        // The keys are all of the store's type, so their ids and parts decide.
        if (Count == 0) return ~0;
        if (!string.Equals(key.TypeName, Type.Name, StringComparison.Ordinal)) return GesText.CompareScalarOrdinal(key.TypeName, Type.Name) < 0 ? ~0 : ~Count;
        int low = 0, high = Count - 1;
        while (low <= high)
        {
            var middle = (int)((uint)(low + high) >> 1);
            var comparison = GesHandle.CompareKeys(_keys[middle], key);
            if (comparison == 0) return middle;
            if (comparison < 0) low = middle + 1;
            else high = middle - 1;
        }

        return ~low;
    }

    // The first slot whose key has an id that is not before the given one: the start of the entries of a root with that id.
    internal int FindId(in GesValue id)
    {
        int low = 0, high = Count;
        while (low < high)
        {
            var middle = (int)((uint)(low + high) >> 1);
            if (GesHandle.CompareKey(_keys[middle].Id, id) < 0) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    // Whether the slot holds an entry with the id.
    internal bool HasId(int slot, in GesValue id) => slot < Count && GesHandle.KeyEquals(_keys[slot].Id, id);

    // Inserts a key at the slot Find gave for it, with the default fields.
    internal int Insert(int slot, GesHandle key)
    {
        if (Count == _keys.Length) Grow(Count + 1);
        var move = Count - slot;
        if (move > 0) Move(slot, slot + 1, move);
        Stamp++;
        Layout++;
        Place(slot, key);
        Count++;
        return slot;
    }

    // Inserts many keys at once, in ascending order and none of them present, with the default fields; returns their slots.
    internal int[] InsertAll(GesHandle[] keys)
    {
        if (_keys.Length < Count + keys.Length) Grow(Count + keys.Length);
        var slots = new int[keys.Length];
        for (var index = 0; index < keys.Length; index++) slots[index] = ~Find(keys[index]) + index;
        // From the last key on, the entries behind each key move once to where they stay.
        var end = Count;
        for (var index = keys.Length - 1; index >= 0; index--)
        {
            var at = slots[index] - index;
            if (end > at) Move(at, at + index + 1, end - at);
            end = at;
        }

        for (var index = 0; index < keys.Length; index++) Place(slots[index], keys[index]);
        Stamp++;
        Layout++;
        Count += keys.Length;
        return slots;
    }

    // Removes an entry as Remove does, but leaves its gap to Compact, which closes all of them at once; until then the entries
    // keep their slots.
    internal void Release(int slot)
    {
        Stamp++;
        _revision++;
        Bytes -= _bytes[slot];
        _bytes[slot] = -1;
        _released = Math.Min(_released, slot);
    }

    internal void Compact()
    {
        if (_released == int.MaxValue) return;
        var count = _released;
        _released = int.MaxValue;
        Layout++;
        for (var slot = count; slot < Count;)
        {
            var start = slot;
            while (slot < Count && _bytes[slot] >= 0) slot++;
            Move(start, count, slot - start);
            count += slot - start;
            while (slot < Count && _bytes[slot] < 0) slot++;
        }

        Array.Clear(_keys, count, Count - count);
        Array.Clear(_views, count, Count - count);
        if (_texts is not null) Array.Clear(_texts, count, Count - count);
        for (var field = 0; field < _columns.Length; field++) Array.Clear(_columns[field], count, Count - count);
        Count = count;
    }

    private void Move(int from, int to, int length)
    {
        Array.Copy(_keys, from, _keys, to, length);
        Array.Copy(_revisions, from, _revisions, to, length);
        Array.Copy(_bytes, from, _bytes, to, length);
        Array.Copy(_views, from, _views, to, length);
        if (_texts is not null) Array.Copy(_texts, from, _texts, to, length);
        for (var field = 0; field < _columns.Length; field++) Array.Copy(_columns[field], from, _columns[field], to, length);
    }

    private void Place(int slot, GesHandle key)
    {
        _keys[slot] = key;
        _revisions[slot] = 0;
        _bytes[slot] = 0;
        _views[slot] = null;
        if (_texts is not null) _texts[slot] = default;
        for (var field = 0; field < _columns.Length; field++) _columns[field][slot] = _defaults[field];
    }

    // Removes an entry; the removal takes the type's next revision.
    internal void Remove(int slot)
    {
        Stamp++;
        Layout++;
        _revision++;
        Bytes -= _bytes[slot];
        var move = Count - slot - 1;
        if (move > 0) Move(slot + 1, slot, move);
        Count--;
        _keys[Count] = null!;
        _views[Count] = null;
        if (_texts is not null) _texts[Count] = default;
        for (var field = 0; field < _columns.Length; field++) _columns[field][Count] = default;
    }

    // Writes the fields of a committed entry and moves its revision and bytes. `record` and `state` are what the block already
    // built of them, or Nothing; `text` is what its commit writer printed of them, if it did. No other member changes the fields
    // of an entry, so here its kept text goes.
    internal void Write(int slot, ReadOnlySpan<GesValue> fields, long bytes, bool changed, in GesValue record = default, in GesValue state = default, in GesEntryText text = default)
    {
        if (_texts is not null) RenewText(slot, fields, changed, in text);
        for (var field = 0; field < _columns.Length; field++) _columns[field][slot] = fields[field];
        Bytes += bytes - _bytes[slot];
        _bytes[slot] = bytes;
        if (!changed) return;
        Stamp++;
        _revisions[slot] = ++_revision;
        var view = _views[slot];
        if (view is null)
        {
            if (record.Kind == GesBytecodeTypeKind.Nothing) return;
            view = View(slot);
        }
        else if (state.Kind != GesBytecodeTypeKind.Nothing)
        {
            view.EarlierRecord = default;
            view.EarlierState = default;
        }
        else if (_computed is not null && view.State.Kind != GesBytecodeTypeKind.Nothing)
        {
            view.EarlierRecord = view.Record;
            view.EarlierState = view.State;
        }

        view.Handle = null;
        view.Record = record;
        view.State = state;
    }

    // Called before the fields change. Nothing promises that equal values print alike, so a write that changes nothing
    // leaves the text only with the very values, which costs no comparison of their contents.
    private void RenewText(int slot, ReadOnlySpan<GesValue> fields, bool changed, in GesEntryText text)
    {
        ref var kept = ref _texts![slot];
        if (text.IsKept) kept = text;
        else if (kept.IsKept && (changed || !HoldsIdentical(slot, fields))) kept = default;
    }

    private bool HoldsIdentical(int slot, ReadOnlySpan<GesValue> fields)
    {
        for (var field = 0; field < _columns.Length; field++)
            if (!fields[field].IsIdentical(in _columns[field][slot])) return false;
        return true;
    }

    // Whether the store keeps texts in this format, at this level and as UTF-8 bytes or Strings.
    internal bool KeepsTexts(GesDocumentFormat format, int level, bool utf8) => _texts is not null && _textLevel == level && _textUtf8 == utf8 && _textFormat == format;

    // Keeps such texts from now on, and none of another format, level or form.
    internal void KeepTexts(GesDocumentFormat format, int level, bool utf8)
    {
        _texts = new GesEntryText[_keys.Length];
        _textFormat = format;
        _textLevel = level;
        _textUtf8 = utf8;
    }

    // The kept text of an entry, in a store that keeps texts.
    internal ref GesEntryText Text(int slot) => ref _texts![slot];

    private EntryView View(int slot) => _views[slot] ??= new EntryView();

    internal void Clear()
    {
        _texts = null;
        Stamp++;
        Layout++;
        Array.Clear(_keys, 0, Count);
        Array.Clear(_views, 0, Count);
        for (var field = 0; field < _columns.Length; field++) Array.Clear(_columns[field], 0, Count);
        Count = 0;
        Bytes = 0;
    }

    // The Record of an entry; built once per change.
    internal GesValue Record(int slot)
    {
        return _views[slot] is { } view && view.Record.Kind != GesBytecodeTypeKind.Nothing ? view.Record : BuildRecord(slot);
    }

    private GesValue BuildRecord(int slot)
    {
        ref var record = ref View(slot).Record;
        var count = _fieldNames.Length;
        if (External)
            for (var field = 0; field < _fieldNames.Length; field++)
                if (_columns[field][slot].Clears && !KeepsNothing(field)) count--;
        var keys = count == _fieldNames.Length ? _fieldNames : new string[count];
        var values = new GesValue[count];
        for (int field = 0, place = 0; place < count; field++)
        {
            ref readonly var value = ref _columns[field][slot];
            if (count < _fieldNames.Length)
            {
                if (value.Clears && !KeepsNothing(field)) continue;
                keys[place] = _fieldNames[field];
            }

            values[place++] = value;
        }

        record.SetRecord(Type.StateName, new GesValueMap(keys, values));
        return record;
    }

    // Whether the state Record of an external entry holds a field without a value as nothing: a required one of a type with
    // `:Nothing`.
    private bool KeepsNothing(int field) => field < _keepsNothing.Length && _keepsNothing[field];

    // The state Record of an external entry from fields in canonical order; a schema state leaves absent optional fields out.
    internal GesValue StateRecord(ReadOnlySpan<GesValue> fields)
    {
        var count = 0;
        for (var field = 0; field < fields.Length; field++)
            if (!fields[field].Clears || KeepsNothing(field)) count++;
        var record = new GesValue();
        if (count == _fieldNames.Length)
        {
            record.SetRecord(Type.StateName, new GesValueMap(_fieldNames, fields.ToArray()));
            return record;
        }

        var keys = new string[count];
        var values = new GesValue[count];
        count = 0;
        for (var field = 0; field < fields.Length; field++)
        {
            if (fields[field].Clears && !KeepsNothing(field)) continue;
            keys[count] = _fieldNames[field];
            values[count++] = fields[field];
        }

        record.SetRecord(Type.StateName, new GesValueMap(keys, values));
        return record;
    }

    // Reads the fields of a state Record by name into canonical order; an absent field is nothing. The computed fields of a
    // resolved state stay out, at every depth, so that the stored fields print and check like an answer again.
    internal void ReadState(in GesValue state, Span<GesValue> fields)
    {
        var map = state.AsMap();
        for (var field = 0; field < fields.Length; field++)
        {
            var value = map?.Get(_fieldNames[field]) ?? default;
            fields[field] = _computed is null ? value : GesSchemaValues.WithoutComputed(_computed, value);
        }
    }

    // The computed fields of the declarations a state schema reaches, by name; null when none has any.
    private static Dictionary<string, GesResolvedComputed[]>? ReachedComputed(GesResolvedDeclaration schema)
    {
        var declarations = new List<GesResolvedDeclaration>();
        GesSchemaCanonical.Reach(schema, declarations, new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer));
        Dictionary<string, GesResolvedComputed[]>? computed = null;
        foreach (var declaration in declarations)
            if (declaration.Computed.Length > 0) (computed ??= new(StringComparer.Ordinal))[declaration.Name] = declaration.Computed;
        return computed;
    }

    // A Record of the state type from fields in canonical order, for the normalization of a pending entry.
    internal GesValue RecordOf(ReadOnlySpan<GesValue> fields)
    {
        var record = new GesValue();
        record.SetRecord(Type.StateName, new GesValueMap(_fieldNames, fields.ToArray()));
        return record;
    }

    // The fields of a Record of the state type in canonical order; false when it is no such Record.
    internal bool ReadRecord(in GesValue record, Span<GesValue> fields)
    {
        // The records of an internal store take no failure; a state schema decides itself when the block ends.
        if (!External && record.HoldsFailure) return ReadRecord(record.WithoutFailures(), fields);
        if (record.ObjectValue is not GesCustomObject custom || !string.Equals(custom.TypeName, Type.StateName, StringComparison.Ordinal)) return false;
        if (External)
        {
            // A schema state may leave optional fields out; it names no field the schema does not declare.
            for (var index = 0; index < custom.Map.Length; index++)
                if (Array.IndexOf(_fieldNames, custom.Map.KeyAt(index)) < 0) return false;
            ReadState(record, fields);
            return true;
        }

        if (custom.Map.Length != _fieldNames.Length) return false;
        for (var field = 0; field < fields.Length; field++)
        {
            if (!string.Equals(custom.Map.KeyAt(field), _fieldNames[field], StringComparison.Ordinal)) return false;
            fields[field] = custom.Map.ValueAt(field);
        }

        return true;
    }

    // Whether the store is the host's own storage of an external type, whose committed states a read takes unchecked.
    internal bool OwnStorage => Source is null && External;

    // The state of an entry as a script reads it (specs/HostRuntime.md#reading-the-storage): the stored Record, with the
    // computed fields of the schemas it reaches added; built once per change. A committed state was checked and normalized.
    internal GesValue State(int slot)
    {
        return _views[slot] is { } view && view.State.Kind != GesBytecodeTypeKind.Nothing ? view.State : BuildState(slot);
    }

    // Whether a Record is the committed state of an entry as Record or State built it, by identity. State only adds the computed
    // fields to Record, which no base encodes, so both have the bases of the entry.
    internal bool HoldsState(int slot, GesCustomObject state) =>
        _views[slot] is { } view && (ReferenceEquals(view.State.ObjectValue, state) || ReferenceEquals(view.Record.ObjectValue, state));

    private GesValue BuildState(int slot)
    {
        var record = Record(slot);
        var view = View(slot);
        // A source's model answer is not checked, so nothing of it is known to be in normal form.
        view.State = _computed is null ? record : Source is null ? GesHandleStates.Derived(Type, record, in view.EarlierRecord, in view.EarlierState) : GesHandleStates.Derived(Type, record);
        view.EarlierRecord = default;
        view.EarlierState = default;
        return view.State;
    }

    // The state a script reads of a Record a block leaves in the entry at the slot, or in a new one.
    internal GesValue State(in GesValue record, int slot)
    {
        if (_computed is null) return record;
        if (slot < 0 || Source is not null || _views[slot] is not { } view) return GesHandleStates.Derived(Type, record);
        return view.State.Kind != GesBytecodeTypeKind.Nothing
            ? GesHandleStates.Derived(Type, record, in view.Record, in view.State)
            : GesHandleStates.Derived(Type, record, in view.EarlierRecord, in view.EarlierState);
    }

    // The key of an entry with its revision where the type is versioned, and its state; both built once per change.
    internal GesStoredEntry StoredEntry(int slot)
    {
        ref var stored = ref View(slot).Handle;
        stored ??= Type.Version == GesHandleVersionKind.Revision ? _keys[slot].WithVersion(GesValue.GesInteger(_revisions[slot])) : _keys[slot];
        return new GesStoredEntry(stored, State(slot));
    }

    public void Resolve(GesHandleResolveCall call)
    {
        var slot = Find(call.Handle);
        if (slot < 0) call.SetMissing();
        else if (OwnStorage) call.SetCommitted(State(slot), Type.Version == GesHandleVersionKind.Revision ? GesValue.GesInteger(_revisions[slot]) : default);
        else if (Type.IsInternal || Type.Version == GesHandleVersionKind.Revision) call.SetState(Record(slot), GesValue.GesInteger(_revisions[slot]));
        else call.SetState(Record(slot));
    }

    // The keys in key order, of the store or of the parts of one root, which follow each other.
    public IReadOnlyList<GesHandle> Handles(GesHandle? root)
    {
        if (root is null)
        {
            var all = new GesHandle[Count];
            Array.Copy(_keys, all, Count);
            return all;
        }

        var start = FindId(root.Id);
        var end = start;
        while (HasId(end, root.Id)) end++;
        var parts = new GesHandle[end - start];
        Array.Copy(_keys, start, parts, 0, parts.Length);
        return parts;
    }

    // The host's own storage enumerates natively: its keys are already in key order, and each entry's Record is built as
    // the read reaches it (specs/HostRuntime.md#stores).
    public IEnumerable<(GesHandle Handle, GesValue State)> Enumerate(GesHandle? root)
    {
        var versioned = Type.IsInternal || Type.Version == GesHandleVersionKind.Revision;
        for (var slot = root is null ? 0 : FindId(root.Id); slot < Count; slot++)
        {
            var key = _keys[slot];
            if (root is not null && !GesHandle.KeyEquals(key.Id, root.Id)) yield break;
            yield return (versioned ? key.WithVersion(GesValue.GesInteger(_revisions[slot])) : key, Record(slot));
        }
    }

    public bool? Contains(GesHandle handle) => Find(handle) >= 0;

    private void Grow(int needed)
    {
        var capacity = Math.Max(needed, Math.Max(InitialCapacity, _keys.Length * 2));
        Array.Resize(ref _keys, capacity);
        Array.Resize(ref _revisions, capacity);
        Array.Resize(ref _bytes, capacity);
        Array.Resize(ref _views, capacity);
        if (_texts is not null) Array.Resize(ref _texts, capacity);
        for (var field = 0; field < _columns.Length; field++) Array.Resize(ref _columns[field], capacity);
    }

    // The logical bytes of a value (specs/HostRuntime.md#logical-bytes): what a document holds, not what a runtime uses.
    internal static long ValueBytes(in GesValue value)
    {
        switch (value.ValueKind)
        {
            case GesBytecodeTypeKind.Nothing: return value.IsFailure ? 4 + ValueBytes(value.FailureDetails) : 0;
            case GesBytecodeTypeKind.Boolean: return 1;
            case GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float or GesBytecodeTypeKind.Percentage: return 8;
            case GesBytecodeTypeKind.Tag: return 4;
            case GesBytecodeTypeKind.Text: return 2 + Encoding.UTF8.GetByteCount(value.AsText());
            case GesBytecodeTypeKind.Vector or GesBytecodeTypeKind.Point: return 24;
            case GesBytecodeTypeKind.Range: return 16;
            case GesBytecodeTypeKind.Bytes: return 4 + value.AsBytes().Length;
            case GesBytecodeTypeKind.Dice: return 4 + (4L * (value.ObjectValue is int[] rolls ? rolls.Length : 0));
            case GesBytecodeTypeKind.Handle: return value.ObjectValue is GesHandle handle ? KeyBytes(handle) : 0;
            case GesBytecodeTypeKind.List:
            {
                long bytes = 4;
                var list = value.AsList();
                for (var index = 0; index < list.Length; index++) bytes += ValueBytes(list[index]);
                return bytes;
            }
            default:
                if (value.ObjectValue is GesCustomObject custom)
                {
                    long bytes = 0;
                    for (var index = 0; index < custom.Map.Length; index++) bytes += ValueBytes(custom.Map.ValueAt(index));
                    return bytes;
                }

                return 0;
        }
    }

    // How many bytes more a value has than another one, whose parts it may share.
    internal static long MoreBytes(in GesValue value, in GesValue other)
    {
        if (value.IsIdentical(in other)) return 0;
        var items = value.ObjectValue as GesValue[];
        var others = other.ObjectValue as GesValue[];
        if (value.ObjectValue is GesCustomObject { Fields: GesValueMap fields } && other.ObjectValue is GesCustomObject { Fields: GesValueMap otherFields })
        {
            items = fields.ValueList;
            others = otherFields.ValueList;
        }
        else if (value.Kind != GesBytecodeTypeKind.List || other.Kind != GesBytecodeTypeKind.List || items is null || others is null) return ValueBytes(in value) - ValueBytes(in other);

        var shared = Math.Min(items.Length, others.Length);
        long more = 0;
        for (var index = 0; index < shared; index++) more += MoreBytes(in items[index], in others[index]);
        for (var index = shared; index < items.Length; index++) more += ValueBytes(in items[index]);
        for (var index = shared; index < others.Length; index++) more -= ValueBytes(in others[index]);
        return more;
    }

    // The bytes of a handle as a key or a field: an integer id 8, a Text id as Text, a part adds its own.
    internal static long KeyBytes(GesHandle handle) => KeyPartBytes(handle.Id) + (handle.HasPart ? KeyPartBytes(handle.Part) : 0);

    private static long KeyPartBytes(in GesValue key) => key.ValueKind == GesBytecodeTypeKind.Text ? 2 + Encoding.UTF8.GetByteCount(key.AsText()) : 8;

    // The bytes of an entry: 8, its key and its fields.
    internal static long EntryBytesOf(GesHandle key, ReadOnlySpan<GesValue> fields)
    {
        var bytes = 8 + KeyBytes(key);
        for (var field = 0; field < fields.Length; field++) bytes += ValueBytes(fields[field]);
        return bytes;
    }
}
