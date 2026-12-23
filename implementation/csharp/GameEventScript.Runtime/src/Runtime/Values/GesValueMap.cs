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
        var index = FindKeyIndex(key);
        if (index >= 0 && !value.IsNothing)
        {
            var replaced = (GesValue[])_values.Clone();
            replaced[index] = value;
            return new GesValueMap(_keys, replaced, _shared);
        }

        if (index < 0 && value.IsNothing) return this;
        var at = index;
        if (at < 0)
            for (at = 0; at < _keys.Length && GesText.CompareScalarOrdinal(_keys[at], key) < 0;) at++;
        var keys = new string[index < 0 ? _keys.Length + 1 : _keys.Length - 1];
        var values = new GesValue[keys.Length];
        Array.Copy(_keys, keys, at);
        Array.Copy(_values, values, at);
        if (index < 0)
        {
            keys[at] = key;
            values[at] = value;
            Array.Copy(_keys, at, keys, at + 1, _keys.Length - at);
            Array.Copy(_values, at, values, at + 1, _keys.Length - at);
        }
        else
        {
            Array.Copy(_keys, at + 1, keys, at, keys.Length - at);
            Array.Copy(_values, at + 1, values, at, keys.Length - at);
        }

        return new GesValueMap(keys, values);
    }

    // A copy of a Record's fields with one of them set, where a field keeps its place when it holds Nothing.
    internal GesValueMap WithField(string key, in GesValue value)
    {
        var index = FindKeyIndex(key);
        if (index < 0) return With(key, value);
        var replaced = (GesValue[])_values.Clone();
        replaced[index] = value;
        return new GesValueMap(_keys, replaced, _shared);
    }

    // A map of the same keys with other values, in the order of the keys.
    internal GesValueMap WithValues(GesValue[] values) => _handles is null ? new GesValueMap(_keys, values, _shared) : new GesValueMap(_keys[..TextKeyCount], _handles, values);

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
