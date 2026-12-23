// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal static class GesCompoundSources
{
    internal static IGesIterator? Create(GesValue[] sources, int mode, GesRuntimeBudget budget)
    {
        if (mode is 4 or 5)
        {
            var iterators = new IGesIterator[sources.Length];
            for (var index = 0; index < sources.Length; index++)
            {
                if (sources[index].CreateIterator() is { } iterator) { iterators[index] = iterator; continue; }
                for (var previous = 0; previous < index; previous++)
                    if (iterators[previous] is IDisposable disposable) disposable.Dispose();
                return null;
            }
            return new GesProductIterator(sources, iterators, mode == 5, budget);
        }
        var value = sources[0];
        if (value.Kind == Map)
        {
            for (var index = 1; index < sources.Length; index++)
            {
                value = CombineMap(value, sources[index], mode, budget);
                if (value.Kind != Map || budget.IsExhausted) return null;
            }
            return value.CreateIterator();
        }
        if (value.Kind is not (List or Dice)) return null;
        IGesIterator current = value.CreateIterator()!;
        var kind = value.Kind;
        for (var index = 1; index < sources.Length; index++)
        {
            var right = sources[index];
            var valid = right.Kind is List or Dice || mode == 3 && (kind == List && right.Kind != Map || kind == Dice && right.Kind == Integer && right.Unit == 0 && right.IntegerValue is > 0 and <= int.MaxValue);
            if (!valid) { Close(current); return null; }
            if (mode == 1)
            {
                if (kind == Dice && right.Kind == Dice)
                {
                    // Dice union sorts globally. Materialize only this typed operator
                    // boundary, never each Cartesian row or Map entry.
                    var collected = new List<GesValue>();
                    while (current.Next() is { HasValue: true } item)
                    {
                        if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)collected.Count + 1)) { Close(current); return null; }
                        collected.Add(item.Value);
                    }
                    Close(current);
                    var rightDice = (int[])right.ObjectValue!;
                    if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)collected.Count + rightDice.Length)) return null;
                    var dice = new int[collected.Count + rightDice.Length];
                    for (var item = 0; item < collected.Count; item++) dice[item] = (int)collected[item].IntegerValue;
                    Array.Copy(rightDice, 0, dice, collected.Count, rightDice.Length);
                    Array.Sort(dice);
                    Array.Reverse(dice);
                    current = new GesIntIterator(dice);
                }
                else if (current is GesUnionIterator union) union.Append(right.CreateIterator()!);
                else current = new GesUnionIterator(current, right.CreateIterator()!);
            }
            else
            {
                var count = right.Kind == List ? ((GesValue[])right.ObjectValue!).Length : right.Kind == Dice ? ((int[])right.ObjectValue!).Length : 1;
                if (!budget.CheckGeneratedCollectionItemCountWithinLimit(count)) { Close(current); return null; }
                GesValue[] values;
                if (right.Kind == List) values = (GesValue[])right.ObjectValue!;
                else if (right.Kind == Dice)
                {
                    var dice = (int[])right.ObjectValue!;
                    values = new GesValue[dice.Length];
                    for (var item = 0; item < dice.Length; item++) values[item].SetInteger(dice[item]);
                }
                else values = [right];
                if (current is GesMultisetIterator multiset) multiset.Append(values);
                else current = new GesMultisetIterator(current, values, mode == 2, budget);
            }
            if (right.Kind == List) kind = List;
        }
        return current;
    }

    internal static GesValue CombineMap(GesValue left, GesValue right, int mode, GesRuntimeBudget budget)
    {
        var map = (GesValueMap)left.ObjectValue!;
        var other = right.ObjectValue as GesValueMap;
        var list = right.Kind == List ? right.ObjectValue as GesValue[] : null;
        if (other is null && list is null && !(mode == 3 && right.Kind is Text or Tag or GesBytecodeTypeKind.Handle)) return default;
        var handleKeys = map.HasHandleKeys || other is { HasHandleKeys: true } || right.Kind == GesBytecodeTypeKind.Handle;
        if (list is not null)
            foreach (var key in list)
            {
                if (!budget.ConsumeLoopIterationIfAvailable("Map iterator key validation exceeds the configured limit.")) return default;
                if (key.Kind is Text or Tag) continue;
                if (key.Kind != GesBytecodeTypeKind.Handle) return default;
                handleKeys = true;
            }
        if (handleKeys) return CombineKeys(map, other, other?.KeyList ?? list ?? [right], mode, budget);
        var keys = new List<string>();
        var values = new List<GesValue>();
        for (var index = 0; index < map.Length; index++)
        {
            if (!budget.ConsumeLoopIterationIfAvailable("Map iterator candidate exceeds the configured limit.")) return default;
            var key = map.KeyAt(index);
            var found = Find(key);
            if (budget.IsExhausted) return default;
            if (mode == 2 && found < 0 || mode == 3 && found >= 0) continue;
            if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)keys.Count + 1)) return default;
            keys.Add(key);
            values.Add(mode == 1 && other is not null && found >= 0 ? other.ValueAt(found) : map.ValueAt(index));
        }
        if (mode == 1)
        {
            var count = other?.Length ?? list!.Length;
            for (var index = 0; index < count; index++)
            {
                var key = other is not null ? other.KeyAt(index) : list![index].TextValue;
                var found = false;
                foreach (var existing in keys)
                {
                    if (!budget.ConsumeLoopIterationIfAvailable("Map iterator search exceeds the configured limit.")) return default;
                    if (string.Equals(key, existing, StringComparison.Ordinal)) { found = true; break; }
                }
                if (found) continue;
                if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)keys.Count + 1)) return default;
                keys.Add(key);
                var flag = default(GesValue);
                flag.SetBoolean(true);
                values.Add(other is not null ? other.ValueAt(index) : flag);
            }
        }
        var result = default(GesValue);
        result.SetMap(new GesValueMap(keys.ToArray(), values.ToArray(), keys.Count));
        return result;

        int Find(string key)
        {
            var count = other?.Length ?? list?.Length ?? 1;
            for (var index = 0; index < count; index++)
            {
                if (!budget.ConsumeLoopIterationIfAvailable("Map iterator search exceeds the configured limit.")) return -1;
                var candidate = other is not null ? other.KeyAt(index) : list is not null ? list[index].TextValue : right.TextValue;
                if (string.Equals(key, candidate, StringComparison.Ordinal)) return index;
            }
            return -1;
        }
    }

    // CombineMap where an operand has a handle key: the same steps with the keys as values. `rightKeys` are those of `other`, or a
    // List or single key.
    private static GesValue CombineKeys(GesValueMap map, GesValueMap? other, GesValue[] rightKeys, int mode, GesRuntimeBudget budget)
    {
        rightKeys = Array.ConvertAll(rightKeys, static key => key.Kind == Tag ? GesValue.GesText(key.TextValue) : key);
        var keys = new List<GesValue>();
        var values = new List<GesValue>();
        for (var index = 0; index < map.Length; index++)
        {
            if (!budget.ConsumeLoopIterationIfAvailable("Map iterator candidate exceeds the configured limit.")) return default;
            var key = map.KeyValueAt(index);
            var found = Find(in key, rightKeys, rightKeys.Length);
            if (budget.IsExhausted) return default;
            if (mode == 2 && found < 0 || mode == 3 && found >= 0) continue;
            if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)keys.Count + 1)) return default;
            // The handle on the right replaces an equal one, and its version with it.
            var replaced = mode == 1 && other is not null && found >= 0;
            keys.Add(replaced ? rightKeys[found] : key);
            values.Add(replaced ? other!.ValueAt(found) : map.ValueAt(index));
        }
        if (mode == 1)
        {
            var kept = keys.Count;
            for (var index = 0; index < rightKeys.Length; index++)
            {
                var key = rightKeys[index];
                var found = Find(in key, keys, keys.Count);
                if (budget.IsExhausted) return default;
                if (found >= 0)
                {
                    // The last of equal handles in a List is the key of the added flag.
                    if (found >= kept) keys[found] = key;
                    continue;
                }
                if (!budget.CheckGeneratedCollectionItemCountWithinLimit((long)keys.Count + 1)) return default;
                keys.Add(key);
                var flag = default(GesValue);
                flag.SetBoolean(true);
                values.Add(other is not null ? other.ValueAt(index) : flag);
            }
        }
        var result = default(GesValue);
        result.SetMap(GesValueMap.FromKeyValues(keys.ToArray(), values.ToArray())!);
        return result;

        int Find(in GesValue key, IReadOnlyList<GesValue> candidates, int count)
        {
            for (var index = 0; index < count; index++)
            {
                if (!budget.ConsumeLoopIterationIfAvailable("Map iterator search exceeds the configured limit.")) return -1;
                var candidate = candidates[index];
                if (key.EqualsValue(in candidate)) return index;
            }
            return -1;
        }
    }

    internal static void Close(IGesIterator iterator)
    {
        if (iterator is IDisposable disposable) disposable.Dispose();
    }

    internal static GesValue Decompose(GesValue item, int index)
        => item.Kind switch
        {
            List when item.ObjectValue is GesValue[] values => index < values.Length ? values[index] : default,
            Map when item.ObjectValue is GesValueMap map => index < map.Length ? map.ValueAt(index) : default,
            _ => index == 0 ? item : default
        };
}
