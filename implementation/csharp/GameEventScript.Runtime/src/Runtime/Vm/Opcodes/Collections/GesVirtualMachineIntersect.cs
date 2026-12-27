// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteIntersect(ushort dst, in GesValue a, in GesValue b)
    {
        if (a.Kind is Nothing || b.Kind is Nothing)
        {
            SetNothing(dst, in a, in b);
            return;
        }

        switch (a.Kind)
        {
            case Map when a.ObjectValue is GesValueMap aMap:
            {
                if (SelectedEntries(aMap, in b, keep: true) is { } selected) SetChangedMap(dst, in a, in a, selected, a.IntegerValue == GesValue.FlatContainer);
                else SetNothing(dst, in a, in b);
                return;
            }
            case List when a.ObjectValue is GesValue[] leftList:
            {
                switch (b.Kind)
                {
                    case List when b.ObjectValue is GesValue[] rightList:
                    {
                        var removed = new bool[rightList.Length];
                        var resultLength = 0;
                        for (var i = 0; i < leftList.Length; i++)
                        {
                            for (var j = 0; j < rightList.Length; j++)
                            {
                                if (removed[j] || !leftList[i].EqualsValue(rightList[j])) continue;
                                removed[j] = true;
                                resultLength++;
                                break;
                            }
                        }

                        var list = new GesValue[resultLength];
                        var index = 0;
                        Array.Clear(removed, 0, removed.Length);
                        for (var i = 0; i < leftList.Length; i++)
                        {
                            for (var j = 0; j < rightList.Length; j++)
                            {
                                if (removed[j] || !leftList[i].EqualsValue(rightList[j])) continue;
                                removed[j] = true;
                                list[index++] = leftList[i];
                                break;
                            }
                        }

                        SetList(dst, list);
                        return;
                    }
                    case Dice when b.ObjectValue is int[] rightDice:
                    {
                        var removed = new bool[rightDice.Length];
                        var resultLength = 0;
                        for (var i = 0; i < leftList.Length; i++)
                        {
                            ref var item = ref leftList[i];
                            if (item.Kind is not Integer || item.Unit is not GesQuantityUnit.UnitNone) continue;
                            for (var j = 0; j < rightDice.Length; j++)
                            {
                                if (removed[j] || item.IntegerValue != rightDice[j]) continue;
                                removed[j] = true;
                                resultLength++;
                                break;
                            }
                        }

                        var list = new GesValue[resultLength];
                        var index = 0;
                        Array.Clear(removed, 0, removed.Length);
                        for (var i = 0; i < leftList.Length; i++)
                        {
                            ref var item = ref leftList[i];
                            if (item.Kind is not Integer || item.Unit is not GesQuantityUnit.UnitNone) continue;
                            for (var j = 0; j < rightDice.Length; j++)
                            {
                                if (removed[j] || item.IntegerValue != rightDice[j]) continue;
                                removed[j] = true;
                                list[index++] = item;
                                break;
                            }
                        }

                        SetList(dst, list);
                        return;
                    }
                }

                break;
            }
            case Dice when a.ObjectValue is int[] leftDice:
            {
                switch (b.Kind)
                {
                    case Dice when b.ObjectValue is int[] rightDice:
                        var removed = new bool[rightDice.Length];
                        var resultLength = 0;
                        for (var i = 0; i < leftDice.Length; i++)
                        {
                            for (var j = 0; j < rightDice.Length; j++)
                            {
                                if (removed[j] || leftDice[i] != rightDice[j]) continue;
                                removed[j] = true;
                                resultLength++;
                                break;
                            }
                        }

                        var dice = new int[resultLength];
                        var index = 0;
                        Array.Clear(removed, 0, removed.Length);
                        for (var i = 0; i < leftDice.Length; i++)
                        {
                            for (var j = 0; j < rightDice.Length; j++)
                            {
                                if (removed[j] || leftDice[i] != rightDice[j]) continue;
                                removed[j] = true;
                                dice[index++] = leftDice[i];
                                break;
                            }
                        }

                        SetDice(dst, dice);
                        return;
                    case List when b.ObjectValue is GesValue[] rightList:
                        var removed1 = new bool[rightList.Length];
                        var resultLength1 = 0;
                        for (var i = 0; i < leftDice.Length; i++)
                        {
                            for (var j = 0; j < rightList.Length; j++)
                            {
                                ref var item = ref rightList[j];
                                if (removed1[j] || item.Kind is not Integer || item.Unit is not GesQuantityUnit.UnitNone || item.IntegerValue != leftDice[i]) continue;
                                removed1[j] = true;
                                resultLength1++;
                                break;
                            }
                        }

                        var list = new GesValue[resultLength1];
                        var index1 = 0;
                        Array.Clear(removed1, 0, removed1.Length);
                        for (var i = 0; i < leftDice.Length; i++)
                        {
                            for (var j = 0; j < rightList.Length; j++)
                            {
                                ref var item = ref rightList[j];
                                if (removed1[j] || item.Kind is not Integer || item.Unit is not GesQuantityUnit.UnitNone || item.IntegerValue != leftDice[i]) continue;
                                removed1[j] = true;
                                list[index1++].SetInteger(leftDice[i]);
                                break;
                            }
                        }

                        SetList(dst, list);
                        return;
                }

                break;
            }
        }

        SetNothing(dst, in a, in b);
    }

    // The entries of a map whose key is (`keep`) or is not among the keys of a Map or a List, or is not a single key; null for
    // another operand.
    private static GesValueMap? SelectedEntries(GesValueMap map, in GesValue operand, bool keep)
    {
        if (operand.Kind is Map && operand.ObjectValue is GesValueMap other)
            return map.HasHandleKeys || other.HasHandleKeys ? map.SelectingByKeys(other, keep) : map.Selecting(other, keep);
        if (operand.Kind is not List || operand.ObjectValue is not GesValue[] items)
            return !keep && operand.Kind is Text or Tag or GesBytecodeTypeKind.Handle ? map.SelectingByKeys(GesValueMap.OfKeys([operand])!, keep) : null;
        if (map.HasHandleKeys || !AreNames(items)) return GesValueMap.OfKeys(items) is { } named ? map.SelectingByKeys(named, keep) : null;
        if (items.Length == 1 && !keep) return map.Without(items[0].TextValue);
        var keys = new string[items.Length];
        for (var i = 0; i < keys.Length; i++) keys[i] = items[i].TextValue;
        Array.Sort(keys, GesText.ScalarComparer);
        return map.Selecting(keys, keep);
    }

    private static bool AreNames(GesValue[] items)
    {
        for (var i = 0; i < items.Length; i++)
            if (items[i].Kind is not (Text or Tag)) return false;
        return true;
    }
}
