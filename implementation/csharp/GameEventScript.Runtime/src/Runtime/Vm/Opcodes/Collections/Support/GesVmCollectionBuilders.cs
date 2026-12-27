// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime.Vm;

internal sealed class GesVmListBuilder
{
    private GesValue[] _items;

    internal GesVmListBuilder(int capacity = 0)
    {
        _items = new GesValue[capacity <= 0 ? 4 : capacity];
    }

    internal int Count { get; private set; }

    internal GesValue this[int index] => _items[index];
    internal GesValue[] Items => _items;

    internal void Add(in GesValue value)
    {
        if (Count == _items.Length)
        {
            var resized = new GesValue[_items.Length << 1];
            Array.Copy(_items, resized, _items.Length);
            _items = resized;
        }

        _items[Count++] = value;
    }

    internal GesValue[] ToList()
    {
        if (Count == 0) return [];

        var list = new GesValue[Count];
        Array.Copy(_items, list, Count);
        return list;
    }

    internal GesValue[] ToList(int start, int length)
    {
        if (length <= 0) return [];

        var list = new GesValue[length];
        Array.Copy(_items, start, list, 0, length);
        return list;
    }
}

internal sealed class GesVmMapBuilder
{
    // Builders search their keys linearly while they are small, which allocates nothing, and through a hash index once they
    // hold IndexThreshold keys, so building a large Map, group or distinct List stays linear instead of quadratic.
    internal const int IndexThreshold = 16;

    internal static Dictionary<string, int> CreateIndex(string[] keys, int count)
    {
        var index = new Dictionary<string, int>(count * 2, StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
            if (keys[i] is { } key) index[key] = i;
        return index;
    }

    // A Map of the Text keys and the handle keys of a builder; a slot whose handle is set holds no Text key.
    internal static GesValueMap MapWithHandles(string[] keys, GesHandle?[] handles, GesValue[] values, int count)
    {
        var keyValues = new GesValue[count];
        for (var i = 0; i < count; i++)
        {
            if (handles[i] is { } handle) keyValues[i].SetHandle(handle);
            else keyValues[i].SetText(keys[i]);
        }

        return GesValueMap.FromKeyValues(keyValues, values.AsSpan(0, count))!;
    }

    private string[] _keys;
    private GesValue[] _values;
    private int _count;
    private Dictionary<string, int>? _index;
    // Handle keys, which are rare: a slot with a handle holds no Text key.
    private GesHandle?[]? _handles;
    private Dictionary<GesHandle, int>? _handleIndex;

    internal GesVmMapBuilder(int capacity = 0)
    {
        var size = capacity <= 0 ? 4 : capacity;
        _keys = new string[size];
        _values = new GesValue[size];
    }

    internal int Count => _count;

    private int IndexOf(string key)
    {
        if (_index is not null) return _index.TryGetValue(key, out var found) ? found : -1;
        for (var i = 0; i < _count; i++)
        {
            if (string.Equals(_keys[i], key, StringComparison.Ordinal)) return i;
        }

        return -1;
    }

    internal void Set(string key, GesValue value, GesRuntimeBudget? budget = null)
    {
        var existing = IndexOf(key);
        if (existing >= 0)
        {
            _values[existing] = value;
            return;
        }

        if (!Append(value, budget)) return;
        _keys[_count - 1] = key;
        if (_index is not null) _index[key] = _count - 1;
        else if (_count == GesVmMapBuilder.IndexThreshold) _index = GesVmMapBuilder.CreateIndex(_keys, _count);
    }

    // The last value and key of an equal handle win, as in GesValueMap.FromKeyValues.
    internal void Set(GesHandle key, GesValue value, GesRuntimeBudget? budget = null)
    {
        _handleIndex ??= new Dictionary<GesHandle, int>();
        if (_handleIndex.TryGetValue(key, out var existing))
        {
            _handles![existing] = key;
            _values[existing] = value;
            return;
        }

        if (!Append(value, budget)) return;
        if (_handles is null || _handles.Length < _keys.Length) Array.Resize(ref _handles, _keys.Length);
        _handles[_count - 1] = key;
        _handleIndex[key] = _count - 1;
    }

    private bool Append(GesValue value, GesRuntimeBudget? budget)
    {
        if (budget is not null && !budget.CheckGeneratedCollectionItemCountWithinLimit((long)_count + 1)) return false;

        if (_count == _keys.Length)
        {
            var nextKeys = new string[_keys.Length << 1];
            var nextValues = new GesValue[_values.Length << 1];
            Array.Copy(_keys, nextKeys, _keys.Length);
            Array.Copy(_values, nextValues, _values.Length);
            _keys = nextKeys;
            _values = nextValues;
            if (_handles is not null) Array.Resize(ref _handles, _keys.Length);
        }

        _values[_count] = value;
        _count++;
        return true;
    }

    internal GesValueMap ToMap() => _handles is null ? new(_keys, _values, _count) : GesVmMapBuilder.MapWithHandles(_keys, _handles, _values, _count);
}

internal sealed class GesVmGroupBuilder
{
    private readonly GesVirtualMachine _state;
    private string[] _keys;
    private GesValue[][] _buckets;
    private int[] _counts;
    private int _count;
    private Dictionary<string, int>? _index;
    private GesHandle?[]? _handles;
    private Dictionary<GesHandle, int>? _handleIndex;

    internal GesVmGroupBuilder(GesVirtualMachine state, int capacity = 0)
    {
        _state = state;
        var size = capacity <= 0 ? 4 : capacity;
        _keys = new string[size];
        _buckets = new GesValue[size][];
        _counts = new int[size];
    }

    internal void Add(GesHandle key, GesValue value, GesRuntimeBudget budget)
    {
        _handleIndex ??= new Dictionary<GesHandle, int>();
        if (!_handleIndex.TryGetValue(key, out var groupIndex))
        {
            if (!AddGroup(budget, out groupIndex)) return;
            if (_handles is null || _handles.Length < _keys.Length) Array.Resize(ref _handles, _keys.Length);
            _handles[groupIndex] = key;
            _handleIndex[key] = groupIndex;
        }

        AddItem(groupIndex, value, budget);
    }

    internal void Add(string key, GesValue value, GesRuntimeBudget budget)
    {
        var groupIndex = -1;
        if (_index is not null)
        {
            if (_index.TryGetValue(key, out var found)) groupIndex = found;
        }
        else
        {
            for (var i = 0; i < _count; i++)
            {
                if (!string.Equals(_keys[i], key, StringComparison.Ordinal)) continue;
                groupIndex = i;
                break;
            }
        }

        if (groupIndex < 0)
        {
            if (!AddGroup(budget, out groupIndex)) return;
            _keys[groupIndex] = key;
            if (_index is not null) _index[key] = groupIndex;
            else if (_count == GesVmMapBuilder.IndexThreshold) _index = GesVmMapBuilder.CreateIndex(_keys, _count);
        }

        AddItem(groupIndex, value, budget);
    }

    private bool AddGroup(GesRuntimeBudget budget, out int groupIndex)
    {
        groupIndex = -1;
        if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)_count + 1)) return false;
        if (_count == _keys.Length)
        {
            var nextSize = _keys.Length << 1;
            var nextKeys = new string[nextSize];
            var nextBuckets = new GesValue[nextSize][];
            var nextCounts = new int[nextSize];
            Array.Copy(_keys, nextKeys, _keys.Length);
            Array.Copy(_buckets, nextBuckets, _buckets.Length);
            Array.Copy(_counts, nextCounts, _counts.Length);
            _keys = nextKeys;
            _buckets = nextBuckets;
            _counts = nextCounts;
            if (_handles is not null) Array.Resize(ref _handles, nextSize);
        }

        groupIndex = _count++;
        _buckets[groupIndex] = new GesValue[4];
        return true;
    }

    private void AddItem(int groupIndex, GesValue value, GesRuntimeBudget budget)
    {
        var bucket = _buckets[groupIndex];
        var itemCount = _counts[groupIndex];
        if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)itemCount + 1)) return;
        if (itemCount == bucket.Length)
        {
            var resized = new GesValue[bucket.Length << 1];
            Array.Copy(bucket, resized, bucket.Length);
            bucket = resized;
            _buckets[groupIndex] = bucket;
        }

        bucket[itemCount] = value;
        _counts[groupIndex] = itemCount + 1;
    }

    internal GesValue ToMapValue()
    {
        var map = new GesVmMapBuilder(_count);
        for (var groupIndex = 0; groupIndex < _count; groupIndex++)
        {
            var itemCount = _counts[groupIndex];
            var groupedList = new GesValue[itemCount];
            for (var i = 0; i < itemCount; i++) groupedList[i] = _buckets[groupIndex][i];
            var groupedValue = new GesValue();
            groupedValue.SetList(groupedList);
            if (_handles?[groupIndex] is { } handle) map.Set(handle, groupedValue);
            else map.Set(_keys[groupIndex], groupedValue);
        }

        var result = new GesValue();
        result.SetMap(map.ToMap());
        return result;
    }
}

internal sealed class GesVmDistinctBuilder
{
    private GesValue[] _keys;
    private GesValue[] _values;
    private int _count;
    private HashSet<GesValue>? _index;

    internal GesVmDistinctBuilder(int capacity = 0)
    {
        var size = capacity <= 0 ? 4 : capacity;
        _keys = new GesValue[size];
        _values = new GesValue[size];
    }

    internal void Add(in GesValue key, in GesValue value, GesRuntimeBudget budget)
    {
        if (_index is not null)
        {
            if (_index.Contains(key)) return;
        }
        else
        {
            for (var i = 0; i < _count; i++)
            {
                if (_keys[i].EqualsValue(in key)) return;
            }
        }

        if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)_count + 1)) return;

        if (_count == _keys.Length)
        {
            var nextSize = _keys.Length << 1;
            var nextKeys = new GesValue[nextSize];
            var nextValues = new GesValue[nextSize];
            Array.Copy(_keys, nextKeys, _keys.Length);
            Array.Copy(_values, nextValues, _values.Length);
            _keys = nextKeys;
            _values = nextValues;
        }

        _keys[_count] = key;
        _values[_count] = value;
        _count++;
        if (_index is not null) _index.Add(key);
        else if (_count == GesVmMapBuilder.IndexThreshold)
        {
            _index = new HashSet<GesValue>(_count * 2);
            for (var i = 0; i < _count; i++) _index.Add(_keys[i]);
        }
    }

    internal GesValue[] ToList()
    {
        if (_count == 0) return [];
        var result = new GesValue[_count];
        for (var i = 0; i < _count; i++) result[i] = _values[i];
        return result;
    }
}

internal sealed class GesVmOrderBuilder
{
    private GesValue[] _keys;
    private GesValue[] _values;
    private int _count;

    internal GesVmOrderBuilder(int capacity = 0)
    {
        var size = capacity <= 0 ? 4 : capacity;
        _keys = new GesValue[size];
        _values = new GesValue[size];
    }

    internal void Add(in GesValue key, in GesValue value, GesRuntimeBudget budget)
    {
        if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)_count + 1)) return;
        if (_count == _keys.Length)
        {
            var nextSize = _keys.Length << 1;
            var nextKeys = new GesValue[nextSize];
            var nextValues = new GesValue[nextSize];
            Array.Copy(_keys, nextKeys, _keys.Length);
            Array.Copy(_values, nextValues, _values.Length);
            _keys = nextKeys;
            _values = nextValues;
        }

        _keys[_count] = key;
        _values[_count] = value;
        _count++;
    }

    // The first failure of the keys, which keeps the values from being ordered.
    internal GesValue FirstFailure()
    {
        return GesVirtualMachine.FirstFailure(_keys, _count);
    }

    internal GesValue[]? ToList(bool descending)
    {
        if (_count == 0)
        {
            return [];
        }

        var keys = new GesValue[_count];
        var values = new GesValue[_count];
        for (var i = 0; i < _count; i++)
        {
            keys[i] = _keys[i];
            values[i] = _values[i];
        }

        if (!GesVirtualMachine.SortValuesByKeys(values, keys, _count, descending))
        {
            return null;
        }

        return values;
    }
}
