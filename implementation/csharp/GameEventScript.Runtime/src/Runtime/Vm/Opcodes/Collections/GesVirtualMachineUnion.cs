// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteUnion(ushort dst, in GesValue a, in GesValue b)
    {
        if (a.Kind is Nothing || b.Kind is Nothing)
        {
            SetNothing(dst);
            return;
        }

        switch (a.Kind)
        {
            case Map when a.ObjectValue is GesValueMap aMap:
            {
                switch (b.Kind)
                {
                    case Map when b.ObjectValue is GesValueMap bMap:
                    {
                        if (!aMap.HasHandleKeys && !bMap.HasHandleKeys)
                        {
                            SetChangedMap(dst, in a, in b, aMap.Merged(bMap, ref ActiveProgram!.KeyPlace(InstructionPointer - 1), out var kept), kept);
                            return;
                        }

                        var map = new GesVmMapBuilder(aMap.Length + bMap.Length);
                        for (var i = 0; i < aMap.Length; i++) map.Set(aMap.KeyAt(i), aMap.ValueAt(i));
                        for (var i = 0; i < bMap.Length; i++) map.Set(bMap.KeyAt(i), bMap.ValueAt(i));
                        SetMap(dst, map.ToMap());
                        return;
                    }
                    case List when b.ObjectValue is GesValue[] keys:
                    {
                        if (!aMap.HasHandleKeys)
                        {
                            if (MissingFlags(aMap, keys) is not { } flags) SetNothing(dst);
                            else SetChangedMap(dst, in a, in a, aMap.Merged(flags, ref ActiveProgram!.KeyPlace(InstructionPointer - 1), out _), kept: true);
                            return;
                        }

                        var map = new GesVmMapBuilder(aMap.Length + keys.Length);
                        for (var i = 0; i < aMap.Length; i++) map.Set(aMap.KeyAt(i), aMap.ValueAt(i));
                        for (var i = 0; i < keys.Length; i++)
                        {
                            var keyValue = keys[i];
                            if (keyValue.Kind is not (Text or Tag))
                            {
                                SetNothing(dst);
                                return;
                            }

                            var key = keyValue.TextValue;
                            if (map.ContainsKey(key)) continue;
                            var flag = new GesValue();
                            flag.SetBoolean(true);
                            map.Set(key, flag);
                        }

                        SetMap(dst, map.ToMap());
                        return;
                    }
                }

                break;
            }
            case List when a.ObjectValue is GesValue[] aList:
            {
                switch (b.Kind)
                {
                    case List when b.ObjectValue is GesValue[] bList:
                    {
                        var list = new GesValue[aList.Length + bList.Length];
                        for (var i = 0; i < aList.Length; i++) list[i] = aList[i];
                        for (var i = 0; i < bList.Length; i++) list[aList.Length + i] = bList[i];
                        SetList(dst, list);
                        return;
                    }
                    case Dice when b.ObjectValue is int[] bDice:
                    {
                        var list = new GesValue[aList.Length + bDice.Length];
                        for (var i = 0; i < aList.Length; i++) list[i] = aList[i];
                        for (var i = 0; i < bDice.Length; i++) list[aList.Length + i].SetInteger(bDice[i]);
                        SetList(dst, list);
                        return;
                    }
                }

                break;
            }
            case Dice when a.ObjectValue is int[] aDice:
            {
                switch (b.Kind)
                {
                    case Dice when b.ObjectValue is int[] bDice:
                    {
                        var dice = new int[aDice.Length + bDice.Length];
                        Array.Copy(aDice, dice, aDice.Length);
                        Array.Copy(bDice, 0, dice, aDice.Length, bDice.Length);
                        SetDice(dst, dice);
                        return;
                    }
                    case List when b.ObjectValue is GesValue[] bList:
                    {
                        var list = new GesValue[aDice.Length + bList.Length];
                        for (var i = 0; i < aDice.Length; i++) list[i].SetInteger(aDice[i]);
                        for (var i = 0; i < bList.Length; i++) list[aDice.Length + i] = bList[i];
                        SetList(dst, list);
                        return;
                    }
                }

                break;
            }
        }

        SetNothing(dst);
    }

    // The keys of a List a map lacks, each with the value true; null when an item is neither a Text nor a Tag.
    private static GesValueMap? MissingFlags(GesValueMap map, GesValue[] items)
    {
        string[]? missing = null;
        var count = 0;
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i].Kind is not (Text or Tag)) return null;
            if (map.ContainsKey(in items[i])) continue;
            missing ??= new string[items.Length - i];
            missing[count++] = items[i].TextValue;
        }

        if (missing is null) return GesValueMap.Empty;
        if (count > 1)
        {
            Array.Sort(missing, 0, count, GesText.ScalarComparer);
            var unique = 1;
            for (var i = 1; i < count; i++)
                if (!string.Equals(missing[unique - 1], missing[i], StringComparison.Ordinal)) missing[unique++] = missing[i];
            count = unique;
        }

        if (count < missing.Length) Array.Resize(ref missing, count);
        var values = new GesValue[count];
        for (var i = 0; i < count; i++) values[i].SetBoolean(true);
        return new GesValueMap(missing, values);
    }

    // Stores the map a change of `a` with values of `b` gave. An operand itself is copied. With `kept` the words of the operands
    // give its depth and handle bit without walking the values.
    private void SetChangedMap(ushort dst, in GesValue a, in GesValue b, GesValueMap map, bool kept)
    {
        if (ReferenceEquals(map, a.ObjectValue))
        {
            SetValue(dst, in a);
        }
        else if (ReferenceEquals(map, b.ObjectValue))
        {
            SetValue(dst, in b);
        }
        else if (kept)
        {
            var word = Math.Max(a.NestingDepth, b.NestingDepth) | (a.IntegerValue | b.IntegerValue) & GesValue.HoldsHandleBit;
            RegisterValues[dst + RegisterFrameStart].SetMap(map, word);
        }
        else
        {
            SetMap(dst, map);
        }
    }
}
