// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Values;

/// <summary>
/// The immutable entries of a Map or the fields of a Record, with unique keys in canonical order: Text keys sorted by
/// Unicode scalar values, then the handle keys of a Map in handle order. Indexing and enumeration follow that order;
/// the enumerated key of a handle key is its text form.
/// </summary>
public sealed class GesValueMap : IEnumerable<KeyValuePair<string, GesValue>>
{
    private static readonly string[] EntryKeys = ["key", "value"];

    // The map without entries, which every caller shares.
    internal static GesValueMap Empty { get; } = new([], []);

    private readonly string[] _keys;
    private readonly GesValue[] _values;
    // The handle keys, which follow the Text keys; _keys holds their text forms. Null without handle keys.
    private readonly GesHandle[]? _handles;
    // What maps of the same key array share, or null: given by the layout of a map literal, else made when it is asked for.
    private GesMapKeys? _shared;
    private GesValue[]? _entries;

    internal GesValueMap(string[] keys, GesValue[] values, int count)
    {
        _keys = new string[count];
        _values = new GesValue[count];

        Array.Copy(keys, _keys, count);
        Array.Copy(values, _values, count);
        for (var index = 0; index < _keys.Length; index++)
            GesText.RequireValidUnicode(_keys[index], nameof(keys));
        Array.Sort(_keys, _values, GesText.ScalarComparer);
    }

    // The entries of unique Text keys in any order. The map keeps `values`, which it may reorder, and copies the keys.
    internal static GesValueMap OfUnique(string[] keys, GesValue[] values)
    {
        if (keys.Length == 0) return Empty;
        var sorted = keys.AsSpan().ToArray();
        var ordered = true;
        for (var index = 0; index < sorted.Length; index++)
        {
            GesText.RequireValidUnicode(sorted[index], nameof(keys));
            ordered = ordered && (index == 0 || GesText.ScalarComparer.Compare(sorted[index - 1], sorted[index]) < 0);
        }

        if (!ordered) Array.Sort(sorted, values, GesText.ScalarComparer);
        return new GesValueMap(sorted, values);
    }

    // Trusted canonical keys with handle keys: unique Text keys in scalar order, then unique handles in handle order,
    // whose values follow those of the Text keys.
    internal GesValueMap(string[] canonicalKeys, GesHandle[] canonicalHandles, GesValue[] values)
    {
        if (canonicalHandles.Length == 0)
        {
            _keys = canonicalKeys;
        }
        else
        {
            _keys = new string[canonicalKeys.Length + canonicalHandles.Length];
            Array.Copy(canonicalKeys, _keys, canonicalKeys.Length);
            for (var index = 0; index < canonicalHandles.Length; index++) _keys[canonicalKeys.Length + index] = canonicalHandles[index].ToString();
            _handles = canonicalHandles;
        }

        _values = values;
    }

    // Trusted canonical keys: validated, scalar-sorted and unique, and never written to afterwards. A GesMapLayout and
    // an external type definition share one key array between all their maps; the value factories own theirs.
    internal GesValueMap(string[] canonicalKeys, GesValue[] values, GesMapKeys? shared = null)
    {
        _keys = canonicalKeys;
        _values = values;
        _shared = shared;
    }

    // Trusted canonical keys, among them the text forms of the handle keys.
    private GesValueMap(string[] canonicalKeys, GesValue[] values, GesHandle[]? handles)
    {
        _keys = canonicalKeys;
        _values = values;
        _handles = handles;
    }

    // The Texts, Tags and handles of a List as keys with the value true, of which the last equal one wins; null when an item is no
    // key.
    internal static GesValueMap? OfKeys(ReadOnlySpan<GesValue> items)
    {
        foreach (ref readonly var item in items)
            if (item.Kind is not (GesBytecodeTypeKind.Text or GesBytecodeTypeKind.Tag or GesBytecodeTypeKind.Handle)) return null;
        var keys = items.ToArray();
        var flags = new GesValue[keys.Length];
        for (var index = 0; index < keys.Length; index++)
        {
            if (keys[index].Kind == GesBytecodeTypeKind.Tag) keys[index].SetText(keys[index].TextValue);
            flags[index].SetBoolean(true);
        }

        return FromKeyValues(keys, flags);
    }

    // Creates a map of Text and handle keys in any order; the last value of an equal key wins. Null when a key is
    // neither a Text nor a handle.
    internal static GesValueMap? FromKeyValues(ReadOnlySpan<GesValue> keys, ReadOnlySpan<GesValue> values)
    {
        var texts = new Dictionary<string, GesValue>(StringComparer.Ordinal);
        var handles = new Dictionary<GesHandle, (GesHandle Key, GesValue Value)>();
        for (var index = 0; index < keys.Length; index++)
        {
            var key = keys[index];
            if (key.ValueKind == GesBytecodeTypeKind.Text)
            {
                GesText.RequireValidUnicode(key.AsText(), nameof(keys));
                texts[key.AsText()] = values[index];
            }
            else if (key.Handle is { } handle)
            {
                handles[handle] = (handle, values[index]);
            }
            else
            {
                return null;
            }
        }

        var textKeys = new string[texts.Count];
        var allValues = new GesValue[texts.Count + handles.Count];
        texts.Keys.CopyTo(textKeys, 0);
        Array.Sort(textKeys, GesText.ScalarComparer);
        for (var index = 0; index < textKeys.Length; index++) allValues[index] = texts[textKeys[index]];
        var handleKeys = new GesHandle[handles.Count];
        handles.Keys.CopyTo(handleKeys, 0);
        Array.Sort(handleKeys);
        for (var index = 0; index < handleKeys.Length; index++)
        {
            var entry = handles[handleKeys[index]];
            handleKeys[index] = entry.Key;
            allValues[textKeys.Length + index] = entry.Value;
        }

        return new GesValueMap(textKeys, handleKeys, allValues);
    }

    /// <summary>
    /// Gets the number of entries.
    /// </summary>
    public int Length => _keys.Length;

    // The number of Text keys, which come first.
    // Derived rather than stored: handle keys must not grow every Map and Record object.
    internal int TextKeyCount => _handles is null ? _keys.Length : _keys.Length - _handles.Length;

    internal bool HasHandleKeys => _handles is not null;

    internal GesValue[] KeyList => (_shared ??= new GesMapKeys(null)).List ??= CreateListOfKeys();
    // Values are never mutated after construction, so value lists and iterators share the storage array.
    internal GesValue[] ValueList => _values;
    internal GesValue[] EntryList => _entries ??= CreateListOfEntries();

    /// <summary>
    /// Looks up the value of a key by binary search, matching Unicode scalars exactly.
    /// </summary>
    /// <param name="key">The key to look up.</param>
    /// <returns>The stored value, or <see langword="null"/> when the key is absent.</returns>
    public GesValue? Get(string key)
    {
        var index = FindKeyIndex(key);
        if (index >= 0)
        {
            return _values[index];
        }

        return null;
    }

    // A copy of a map without handle keys with one entry set, or left out for Nothing; it shares the keys when they stay.
    internal GesValueMap With(string key, in GesValue value)
    {
        var place = FindPlace(key, 0, Step(0, 1));
        if (place < 0) return value.Clears ? this : Inserting(~place, key, in value);
        return value.Clears ? Without(place) : Replacing(place, in value);
    }

    // A copy of a Record's fields with one of them set, where a field keeps its place when it holds Nothing.
    internal GesValueMap WithField(string key, in GesValue value)
    {
        var index = FindKeyIndex(key);
        return index < 0 ? With(key, value) : Replacing(index, in value);
    }

    // A map of the same keys with other values, in the order of the keys.
    internal GesValueMap WithValues(GesValue[] values) => new(this, values);

    // A map of the same keys, which it shares because no map ever writes to its keys.
    private GesValueMap(GesValueMap keys, GesValue[] values)
    {
        _keys = keys._keys;
        _handles = keys._handles;
        _shared = keys._shared;
        _values = values;
    }

    // Whether both maps have the very same key array.
    internal bool SharesKeys(GesValueMap other) => ReferenceEquals(_keys, other._keys);

    private GesValueMap Replacing(int index, in GesValue value)
    {
        var values = _values.AsSpan().ToArray();
        values[index] = value;
        return new GesValueMap(this, values);
    }

    private GesValueMap Inserting(int index, string key, in GesValue value)
    {
        var keys = new string[_keys.Length + 1];
        var values = new GesValue[keys.Length];
        CopyEntries(0, keys, values, 0, index);
        keys[index] = key;
        values[index] = value;
        CopyEntries(index, keys, values, index + 1, _keys.Length - index);
        return new GesValueMap(keys, values);
    }

    private GesValueMap Without(int index)
    {
        if (_keys.Length == 1) return Empty;
        var keys = new string[_keys.Length - 1];
        var values = new GesValue[keys.Length];
        CopyEntries(0, keys, values, 0, index);
        CopyEntries(index + 1, keys, values, index, keys.Length - index);
        return new GesValueMap(keys, values);
    }

    // Copies a run of entries. The runs between the changed entries are often short, and then a loop is faster than the call.
    private void CopyEntries(int from, string[] keys, GesValue[] values, int to, int count)
    {
        if (count > 8)
        {
            Array.Copy(_keys, from, keys, to, count);
            Array.Copy(_values, from, values, to, count);
            return;
        }

        for (var index = 0; index < count; index++)
        {
            keys[to + index] = _keys[from + index];
            values[to + index] = _values[from + index];
        }
    }

    // The most places a change of several entries keeps on the stack.
    private const int StackPlaces = 128;

    // The entries of this map and of `right`, whose value a key in both takes. The result is one of the two maps when it has
    // the same entries, and shares the keys of this map when `right` adds none. `kept` is whether the
    // depth and handle bit of the result follow from those of the two maps (GesValue.NestsWithin). Neither map has handle keys. `remembered` is the place
    // the instruction found its last key, as for IndexOfKey.
    internal GesValueMap Merged(GesValueMap right, ref ushort remembered, out bool kept)
    {
        kept = true;
        var count = right._keys.Length;
        if (count == 0) return this;
        if (SharesKeys(right) || _keys.Length == 0) return right;
        if (count == 1)
        {
            var place = FindOnlyPlace(right, ref remembered);
            if (place < 0) return Inserting(~place, right._keys[0], in right._values[0]);
            if (_keys.Length == 1) return right;
            kept = _values[place].NestsWithin(in right._values[0]);
            return Replacing(place, in right._values[0]);
        }

        var places = count <= StackPlaces ? stackalloc int[count] : new int[count];
        var added = 0;
        var from = 0;
        for (var index = 0; index < count; index++)
        {
            var place = FindPlace(right, index, from, count - index);
            places[index] = place;
            if (place < 0) added++;
            else if (!_values[place].NestsWithin(in right._values[index])) kept = false;
            from = place < 0 ? ~place : place + 1;
        }

        // Every key of this map is one of `right`.
        if (count - added == _keys.Length) return right;
        GesValue[] values;
        if (added == 0)
        {
            values = _values.AsSpan().ToArray();
            for (var index = 0; index < places.Length; index++) values[places[index]] = right._values[index];
            return new GesValueMap(this, values);
        }

        var keys = new string[_keys.Length + added];
        values = new GesValue[keys.Length];
        from = 0;
        var to = 0;
        for (var index = 0; index < places.Length; index++)
        {
            var place = places[index];
            var until = place < 0 ? ~place : place;
            CopyEntries(from, keys, values, to, until - from);
            to += until - from;
            from = place < 0 ? until : until + 1;
            keys[to] = right._keys[index];
            values[to++] = right._values[index];
        }

        CopyEntries(from, keys, values, to, _keys.Length - from);
        return new GesValueMap(keys, values);
    }

    // The entries whose key is (`keep`) or is not among scalar-sorted keys, which may repeat; this map when that is all of
    // them. Neither this map nor the other one has handle keys.
    internal GesValueMap Selecting(ReadOnlySpan<string> sortedKeys, bool keep)
    {
        var places = sortedKeys.Length <= StackPlaces ? stackalloc int[sortedKeys.Length] : new int[sortedKeys.Length];
        var found = 0;
        var from = 0;
        for (var index = 0; index < sortedKeys.Length && from < _keys.Length; index++)
        {
            var place = FindPlace(sortedKeys[index], from, Step(from, sortedKeys.Length - index));
            from = place < 0 ? ~place : place + 1;
            // A repeated key is not found again, because the search goes on behind its entry.
            if (place >= 0) places[found++] = place;
        }

        var count = keep ? found : _keys.Length - found;
        if (count == _keys.Length) return this;
        if (count == 0) return Empty;
        var keys = new string[count];
        var values = new GesValue[count];
        if (keep)
        {
            for (var index = 0; index < count; index++)
            {
                keys[index] = _keys[places[index]];
                values[index] = _values[places[index]];
            }

            return new GesValueMap(keys, values);
        }

        from = 0;
        var to = 0;
        foreach (var place in places[..found])
        {
            CopyEntries(from, keys, values, to, place - from);
            to += place - from;
            from = place + 1;
        }

        CopyEntries(from, keys, values, to, count - to);
        return new GesValueMap(keys, values);
    }

    // The same for the keys of another map or a single one.
    internal GesValueMap Selecting(GesValueMap other, bool keep)
        => SharesKeys(other) ? keep ? this : Empty : Selecting(other._keys, keep);

    internal GesValueMap Without(string key)
    {
        var place = FindPlace(key, 0, Step(0, 1));
        return place < 0 ? this : Without(place);
    }

    // Merged for maps of which at least one has handle keys: Text keys and handle keys each in their own part. An equal handle of
    // `right` replaces the one here, and its version with it.
    internal GesValueMap MergedByKeys(GesValueMap right)
    {
        if (right.Length == 0) return this;
        if (Length == 0) return right;
        // The complement of a place is one in `right`.
        var places = new int[Length + right.Length];
        var count = 0;
        var from = 0;
        var other = 0;
        while (from < Length || other < right.Length)
        {
            var order = other == right.Length ? -1 : from == Length ? 1 : CompareKeys(from, right, other);
            if (order <= 0) from++;
            places[count++] = order < 0 ? from - 1 : ~other++;
        }

        // Every key of this map is one of `right`.
        if (count == right.Length) return right;
        var merged = Taking(places.AsSpan(0, count), right);
        // No new key and no other handle, so the keys are those of this map.
        return count == Length && !right.HasHandleKeys ? WithValues(merged._values) : merged;
    }

    // Selecting for maps of which at least one has handle keys, where a handle and its text form are different keys.
    internal GesValueMap SelectingByKeys(GesValueMap other, bool keep)
    {
        var places = new int[Length];
        var count = 0;
        var at = 0;
        for (var index = 0; index < places.Length; index++)
        {
            while (at < other.Length && other.CompareKeys(at, this, index) < 0) at++;
            if ((at < other.Length && KeyEquals(index, other, at)) == keep) places[count++] = index;
        }

        return count == Length ? this : count == 0 ? Empty : Taking(places.AsSpan(0, count), this);
    }

    // The entries at ascending places of this map, or of `other` for the complement of a place.
    private GesValueMap Taking(ReadOnlySpan<int> places, GesValueMap other)
    {
        var keys = new string[places.Length];
        var values = new GesValue[places.Length];
        GesHandle[]? handles = null;
        for (var index = 0; index < places.Length; index++)
        {
            var map = places[index] < 0 ? other : this;
            var place = places[index] < 0 ? ~places[index] : places[index];
            keys[index] = map._keys[place];
            values[index] = map._values[place];
            if (map.HandleKey(place) is not { } handle) continue;
            // The handles are all that follow the first one.
            handles ??= new GesHandle[places.Length - index];
            handles[index - (places.Length - handles.Length)] = handle;
        }

        return new GesValueMap(keys, values, handles);
    }

    // How far a search for the next of `remaining` ascending keys looks first: as far as the keys lie apart when they are
    // spread evenly, so few keys are found by halving and many by stepping along.
    private int Step(int from, int remaining) => Math.Max(1, (_keys.Length - from) / (remaining + 1));

    // The place of a Text key at or after `from`, all keys before which are smaller, or the complement of the place where it
    // belongs. The search looks `step` ahead, doubles that while the key lies behind, and then halves the last stretch.
    private int FindPlace(string key, int from, int step)
    {
        var low = from;
        var high = _keys.Length;
        while (low < high)
        {
            var probe = low + step - 1;
            if (probe >= high) break;
            var comparison = GesText.CompareScalarOrdinal(_keys[probe], key);
            if (comparison == 0) return probe;
            if (comparison > 0)
            {
                high = probe;
                break;
            }

            low = probe + 1;
            step <<= 1;
        }

        while (low < high)
        {
            var middle = low + ((high - low) >> 1);
            var comparison = GesText.CompareScalarOrdinal(_keys[middle], key);
            if (comparison == 0) return middle;
            if (comparison < 0) low = middle + 1;
            else high = middle;
        }

        return ~low;
    }

    // The place of the only key of `other`, looked for first where the instruction found its last one.
    private int FindOnlyPlace(GesValueMap other, ref ushort remembered)
    {
        var last = remembered;
        var at = (last & ~DoubtfulPlace) - 1;
        if ((uint)at < (uint)_keys.Length)
        {
            var key = other._keys[0];
            var found = _keys[at];
            if (ReferenceEquals(found, key) || last < DoubtfulPlace && string.Equals(found, key)) return at;
        }

        var place = FindPlace(other, 0, 0, 1);
        if ((uint)place < DoubtfulPlace - 1) remembered = (ushort)(place == at ? place + 1 : place + 1 | DoubtfulPlace);
        return place;
    }

    // The place of the key of `other` at a position, by their words when both maps have them.
    private int FindPlace(GesValueMap other, int index, int from, int remaining)
    {
        var step = Step(from, remaining);
        if (_shared?.Words is not { } words || other._shared?.Words is not { } others) return FindPlace(other._keys[index], from, step);
        var word = others[index];
        var low = from;
        var high = words.Length;
        while (low < high)
        {
            var probe = low + step - 1;
            if (probe >= high) break;
            var found = words[probe];
            if (found == word) return probe;
            if (found > word)
            {
                high = probe;
                break;
            }

            low = probe + 1;
            step <<= 1;
        }

        while (low < high)
        {
            var middle = low + ((high - low) >> 1);
            var found = words[middle];
            if (found == word) return middle;
            if (found < word) low = middle + 1;
            else high = middle;
        }

        return ~low;
    }

    /// <summary>
    /// Determines whether the map has an entry for a key, matching Unicode scalars exactly.
    /// </summary>
    /// <param name="key">The key to look up.</param>
    /// <returns><see langword="true"/> when the key is present.</returns>
    public bool ContainsKey(string key) => FindKeyIndex(key) >= 0;

    /// <summary>
    /// Looks up the value of a handle key by type and identity.
    /// </summary>
    /// <param name="key">The handle to look up.</param>
    /// <returns>The stored value, or <see langword="null"/> when the key is absent.</returns>
    public GesValue? Get(GesHandle key)
    {
        var index = FindHandleIndex(key);
        return index >= 0 ? _values[index] : null;
    }

    /// <summary>
    /// Determines whether the map has an entry for a handle key, by type and identity.
    /// </summary>
    /// <param name="key">The handle to look up.</param>
    /// <returns><see langword="true"/> when the key is present.</returns>
    public bool ContainsKey(GesHandle key) => FindHandleIndex(key) >= 0;

    /// <summary>
    /// Gets the handle key at a position in canonical key order.
    /// </summary>
    /// <param name="index">The zero-based position, less than <see cref="Length"/>.</param>
    /// <returns>The handle, or <see langword="null"/> for a Text key.</returns>
    /// <exception cref="IndexOutOfRangeException">Thrown when <paramref name="index"/> is out of range.</exception>
    public GesHandle? HandleKey(int index)
    {
        if ((uint)index >= (uint)_keys.Length) throw new IndexOutOfRangeException();
        return index < TextKeyCount ? null : _handles![index - TextKeyCount];
    }

    // The key at a position as a value: a Text or a handle.
    internal GesValue KeyValueAt(int index)
    {
        var key = new GesValue();
        if (index < TextKeyCount) key.SetText(_keys[index]);
        else key.SetHandle(_handles![index - TextKeyCount]);
        return key;
    }

    // Whether the keys at two positions are equal: Texts by scalars, handles by type and identity.
    internal bool KeyEquals(int index, GesValueMap other, int otherIndex)
    {
        var handle = index < TextKeyCount ? null : _handles![index - TextKeyCount];
        var otherHandle = otherIndex < other.TextKeyCount ? null : other._handles![otherIndex - other.TextKeyCount];
        if (handle is null || otherHandle is null) return handle is null && otherHandle is null && string.Equals(_keys[index], other._keys[otherIndex], StringComparison.Ordinal);
        return handle.Equals(otherHandle);
    }

    // The order of the keys at two positions: Texts by scalars, then handles by type and identity.
    private int CompareKeys(int index, GesValueMap other, int otherIndex)
    {
        var isText = index < TextKeyCount;
        if (isText != otherIndex < other.TextKeyCount) return isText ? -1 : 1;
        return isText
            ? GesText.CompareScalarOrdinal(_keys[index], other._keys[otherIndex])
            : _handles![index - TextKeyCount].CompareTo(other._handles![otherIndex - other.TextKeyCount]);
    }

    internal void AddKeyHash(ref HashCode hash, int index)
    {
        if (index < TextKeyCount) hash.Add(_keys[index], StringComparer.Ordinal);
        else hash.Add(_handles![index - TextKeyCount]);
    }
    /// <summary>
    /// Gets the key at a position in canonical key order.
    /// </summary>
    /// <param name="index">The zero-based position, less than <see cref="Length"/>.</param>
    /// <returns>The key.</returns>
    /// <exception cref="IndexOutOfRangeException">Thrown when <paramref name="index"/> is out of range.</exception>
    public string KeyAt(int index) => _keys[index];
    /// <summary>
    /// Gets the value at a position in canonical key order.
    /// </summary>
    /// <param name="index">The zero-based position, less than <see cref="Length"/>.</param>
    /// <returns>The value.</returns>
    /// <exception cref="IndexOutOfRangeException">Thrown when <paramref name="index"/> is out of range.</exception>
    public GesValue ValueAt(int index) => _values[index];

    /// <summary>
    /// Returns an allocation-free enumerator over the entries in canonical key order.
    /// </summary>
    /// <returns>The enumerator.</returns>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<KeyValuePair<string, GesValue>> IEnumerable<KeyValuePair<string, GesValue>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Enumerates the entries of a <see cref="GesValueMap"/> in canonical key order.
    /// </summary>
    public struct Enumerator : IEnumerator<KeyValuePair<string, GesValue>>
    {
        private readonly GesValueMap _map;
        private int _index;

        internal Enumerator(GesValueMap map)
        {
            _map = map;
            _index = -1;
        }

        /// <summary>
        /// Gets the entry at the current position.
        /// </summary>
        public readonly KeyValuePair<string, GesValue> Current => new(_map._keys[_index], _map._values[_index]);

        readonly object IEnumerator.Current => Current;

        /// <summary>
        /// Advances to the next entry.
        /// </summary>
        /// <returns><see langword="true"/> when another entry exists.</returns>
        public bool MoveNext() => ++_index < _map._keys.Length;

        /// <summary>
        /// Returns to the position before the first entry.
        /// </summary>
        public void Reset() => _index = -1;

        /// <summary>
        /// Releases nothing; the enumerator owns no resources.
        /// </summary>
        public readonly void Dispose()
        {
        }
    }

    // The position of a Text key, or -1.
    internal int IndexOfKey(string key) => FindKeyIndex(key);

    // The position of a handle key, or -1.
    internal int IndexOfHandle(GesHandle key) => FindHandleIndex(key);

    // The position of a Text key, or -1, for an instruction that reads Maps again and again. `place` is what the instruction
    // remembers: one more than the position where it found its last key, 0 for none, with DoubtfulPlace unless it found two
    // keys in a row there. Only this map's own key at that position decides, so a place found in another map is no more than
    // a guess: it refers to no map, keeps none alive and is never wrong. Maps of one literal and Records of one type hold the
    // very Text of a constant key; another Text there is compared only without doubt, so keys that change with every read
    // cost no comparison more than a plain search.
    internal int IndexOfKey(string key, ref ushort place)
    {
        var last = place;
        var at = (last & ~DoubtfulPlace) - 1;
        if ((uint)at < (uint)TextKeyCount)
        {
            var found = _keys[at];
            if (ReferenceEquals(found, key) || last < DoubtfulPlace && string.Equals(found, key)) return at;
        }

        var index = FindKeyIndex(key);
        if ((uint)index < DoubtfulPlace - 1) place = (ushort)(index == at ? index + 1 : index + 1 | DoubtfulPlace);
        return index;
    }

    // The same for the one constant key of an instruction, whose place holds for no other key. A key with `@` names a meta
    // member, which only handles have, and never gets a place; so a position with a handle key, whose stored text starts
    // with `@`, needs no check of its own. `tag` is the key as a Tag, whose word the words of a map literal's keys find
    // without comparing texts.
    internal int IndexOfConstantKey(string key, in GesValue tag, ref ushort place)
    {
        var last = place;
        var at = (last & ~DoubtfulPlace) - 1;
        if ((uint)at < (uint)_keys.Length)
        {
            var found = _keys[at];
            if (ReferenceEquals(found, key) || last < DoubtfulPlace && string.Equals(found, key)) return at;
        }

        return SearchConstantKey(key, (ulong)tag.IntegerValue, at, ref place);
    }

    private int SearchConstantKey(string key, ulong word, int last, ref ushort place)
    {
        if (key is ['@', ..]) return -1;
        var index = GesNameWord.IsPacked(word) && _shared?.Words is { } words ? FindWordIndex(words, word) : FindKeyIndex(key);
        if ((uint)index < DoubtfulPlace - 1) place = (ushort)(index == last ? index + 1 : index + 1 | DoubtfulPlace);
        return index;
    }

    // The position of the key a Text or Tag names, or -1, as above. The words of a map literal's keys find a packed tag
    // without comparing texts.
    internal int IndexOfKey(in GesValue key, ref ushort place)
    {
        var word = (ulong)key.IntegerValue;
        if (key.Kind != GesBytecodeTypeKind.Tag || !GesNameWord.IsPacked(word) || _shared?.Words is not { } words) return IndexOfKey(key.TextValue, ref place);
        var at = (place & ~DoubtfulPlace) - 1;
        if ((uint)at < (uint)words.Length && words[at] == word) return at;
        at = FindWordIndex(words, word);
        if ((uint)at < DoubtfulPlace - 1) place = (ushort)(at + 1);
        return at;
    }

    // Whether the map has the key a Text or Tag names.
    internal bool ContainsKey(in GesValue key)
    {
        var word = (ulong)key.IntegerValue;
        return (key.Kind == GesBytecodeTypeKind.Tag && GesNameWord.IsPacked(word) && _shared?.Words is { } words ? FindWordIndex(words, word) : FindKeyIndex(key.TextValue)) >= 0;
    }

    private static int FindWordIndex(ulong[] words, ulong word)
    {
        var min = 0;
        var max = words.Length - 1;
        while (min <= max)
        {
            var mid = min + ((max - min) >> 1);
            var other = words[mid];
            if (other == word) return mid;
            if (other < word) min = mid + 1;
            else max = mid - 1;
        }

        return -1;
    }

    private const int DoubtfulPlace = 0x8000;

    private int FindKeyIndex(string key)
    {
        var min = 0;
        var max = TextKeyCount - 1;
        while (min <= max)
        {
            var mid = min + ((max - min) >> 1);
            var comparison = GesText.CompareScalarOrdinal(_keys[mid], key);
            if (comparison == 0) return mid;
            if (comparison < 0) min = mid + 1;
            else max = mid - 1;
        }

        return -1;
    }

    private int FindHandleIndex(GesHandle key)
    {
        if (_handles is null) return -1;
        var index = Array.BinarySearch(_handles, key);
        return index >= 0 ? TextKeyCount + index : -1;
    }

    private GesValue[] CreateListOfKeys()
    {
        var list = new GesValue[_keys.Length];
        for (var index = 0; index < _keys.Length; index++)
        {
            list[index] = KeyValueAt(index);
        }
        return list;
    }

    private GesValue[] CreateListOfEntries()
    {
        var list = new GesValue[_keys.Length];
        for (var index = 0; index < _keys.Length; index++)
        {
            var entryValues = new GesValue[2];
            entryValues[0] = KeyValueAt(index);
            entryValues[1] = _values[index];
            list[index].SetMap(new GesValueMap(EntryKeys, entryValues, 2));
        }

        return list;
    }
}

/// <summary>
/// What the maps of one key array share: the words of the keys, for a layout whose keys are all packed names, and the keys as a
/// List, made when it is first asked for. Equal for every host, so hosts on several threads may share it.
/// </summary>
internal sealed class GesMapKeys(ulong[]? words)
{
    // Ascending like the keys, because packed names order as their words do (GesNameWord).
    internal ulong[]? Words { get; } = words;

    internal GesValue[]? List { get; set; }

    internal static GesMapKeys Create(string[] canonicalKeys)
    {
        var words = new ulong[canonicalKeys.Length];
        for (var index = 0; index < words.Length; index++)
        {
            words[index] = GesNameWord.Pack(canonicalKeys[index]);
            if (words[index] == GesNameWord.None) return new GesMapKeys(null);
        }

        return new GesMapKeys(words);
    }
}
