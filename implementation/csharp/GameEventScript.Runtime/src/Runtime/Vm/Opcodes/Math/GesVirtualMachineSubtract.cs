// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics.CodeAnalysis;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Api.GesQuantityUnit;
using static GameEventScript.Runtime.Vm.GesVmUnitCalculation;

namespace GameEventScript.Runtime.Vm;

[SuppressMessage("ReSharper", "CompareOfFloatsByEqualityOperator")]
internal partial class GesVirtualMachine
{
    private void ExecuteSubtract(ushort dst, in GesValue a, in GesValue b)
    {

        switch (a.Kind)
        {
            case Integer when b.Kind is Integer:
                if (SameUnit(in a, in b) is { } unit)
                {
                    if (GesNumber.SubtractExact(a.IntegerValue, b.IntegerValue) is { } integerResult) SetInteger(dst, integerResult, unit);
                    else SetMathFloat(dst, (double)a.IntegerValue - b.IntegerValue, unit);
                }
                else SetInvalidMath(dst, in a, in b);
                return;
            case Float when b.Kind is Float:
                if (SameUnit(in a, in b) is { } floatUnit) SetMathFloat(dst, a.FloatValue - b.FloatValue, floatUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Float or Integer when b.Kind is Float or Integer:
                if (SameUnit(in a, in b) is { } mixedUnit) SetMathFloat(dst, a.AsNumeric - b.AsNumeric, mixedUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Integer when b.Kind is Percentage:
                if (PercentageUnit(in a) is { } integerPercentUnit) SetMathFloat(dst, a.IntegerValue - a.IntegerValue * b.FloatValue, integerPercentUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Float when b.Kind is Percentage:
                if (PercentageUnit(in a) is { } floatPercentUnit) SetMathFloat(dst, a.FloatValue - a.FloatValue * b.FloatValue, floatPercentUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Percentage when b.Kind is Percentage:
                SetMathPercentage(dst, a.FloatValue - b.FloatValue);
                return;
            case Vector when b.Kind is Vector:
            {
                if (a.ObjectValue is GesSpatialValue av && b.ObjectValue is GesSpatialValue bv && SameUnit(in a, in b) is { } vectorUnit) SetMathVector(dst, av.X - bv.X, av.Y - bv.Y, av.Z - bv.Z, vectorUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            }
            case Vector:
                if (b.Kind is not Nothing) SetInvalidMath(dst, in a, in b);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Point when b.Kind is Vector:
            {
                if (a.ObjectValue is GesSpatialValue ap && b.ObjectValue is GesSpatialValue bv && SameUnit(in a, in b) is { } pointUnit) SetMathPoint(dst, ap.X - bv.X, ap.Y - bv.Y, ap.Z - bv.Z, pointUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            }
            case Point when b.Kind is Point:
            {
                if (a.ObjectValue is GesSpatialValue ap && b.ObjectValue is GesSpatialValue bp && SameUnit(in a, in b) is { } pointUnit) SetMathVector(dst, ap.X - bp.X, ap.Y - bp.Y, ap.Z - bp.Z, pointUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            }
            case Point:
                if (b.Kind is not Nothing) SetInvalidMath(dst, in a, in b);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Integer or Float or Percentage when b.Kind is Vector or Point:
                SetInvalidMath(dst, in a, in b);
                return;
            // Date and time values (specs/Semantics/Time.md#arithmetic); a seconds Quantity counts as an exact Duration.
            case >= Instant and <= Duration:
            case Integer or Float when b.Kind is >= Instant and <= Duration:
            {
                var result = GesTemporalOperations.Subtract(in a, in b);
                SetMathResult(dst, in result, in a, in b);
                return;
            }
            case List when b.Kind is List or Dice and not Nothing or not Map && a.ObjectValue is GesValue[] aList:
            {
                var removeList = b.Kind is List && b.ObjectValue is GesValue[] bList ? bList : null;
                var removeDice = b.Kind is Dice && b.ObjectValue is int[] bDice ? bDice : null;
                var removeCount = removeList?.Length ?? removeDice?.Length ?? 1;
                var removed = new bool[removeCount];
                var resultLength = 0;
                for (var i = 0; i < aList.Length; i++)
                {
                    var shouldRemove = false;
                    for (var j = 0; j < removeCount; j++)
                    {
                        if (removed[j]) continue;
                        var candidate = removeList is not null ? removeList[j] : b;
                        if (removeList is null && removeDice is not null)
                        {
                            candidate = new GesValue();
                            candidate.SetInteger(removeDice[j]);
                        }
                        if (!candidate.EqualsValue(in aList[i])) continue;
                        removed[j] = true;
                        shouldRemove = true;
                        break;
                    }

                    if (!shouldRemove) resultLength++;
                }

                var list = new GesValue[resultLength];
                var index = 0;
                Array.Clear(removed, 0, removed.Length);
                for (var i = 0; i < aList.Length; i++)
                {
                    var shouldRemove = false;
                    for (var j = 0; j < removeCount; j++)
                    {
                        if (removed[j]) continue;
                        var candidate = removeList is not null ? removeList[j] : b;
                        if (removeList is null && removeDice is not null)
                        {
                            candidate = new GesValue();
                            candidate.SetInteger(removeDice[j]);
                        }
                        if (!candidate.EqualsValue(in aList[i])) continue;
                        removed[j] = true;
                        shouldRemove = true;
                        break;
                    }

                    if (!shouldRemove) list[index++] = aList[i];
                }

                SetList(dst, list);
                return;
            }
            case Dice when b.Kind is Dice && a.ObjectValue is int[] aDice && b.ObjectValue is int[] bDice:
            {
                var removed = new bool[bDice.Length];
                var resultLength = 0;
                for (var i = 0; i < aDice.Length; i++)
                {
                    var shouldRemove = false;
                    for (var j = 0; j < bDice.Length; j++)
                    {
                        if (removed[j] || aDice[i] != bDice[j]) continue;
                        removed[j] = true;
                        shouldRemove = true;
                        break;
                    }

                    if (!shouldRemove) resultLength++;
                }

                var dice = new int[resultLength];
                var index = 0;
                Array.Clear(removed, 0, removed.Length);
                for (var i = 0; i < aDice.Length; i++)
                {
                    var shouldRemove = false;
                    for (var j = 0; j < bDice.Length; j++)
                    {
                        if (removed[j] || aDice[i] != bDice[j]) continue;
                        removed[j] = true;
                        shouldRemove = true;
                        break;
                    }

                    if (!shouldRemove) dice[index++] = aDice[i];
                }

                SetDice(dst, dice);
                return;
            }
            case Dice when b.Kind is List && a.ObjectValue is int[] aDice && b.ObjectValue is GesValue[] removeList:
            {
                var removed = new bool[removeList.Length];
                var resultLength = 0;
                for (var i = 0; i < aDice.Length; i++)
                {
                    var item = new GesValue();
                    item.SetInteger(aDice[i]);
                    var shouldRemove = false;
                    for (var j = 0; j < removeList.Length; j++)
                    {
                        if (removed[j] || !item.EqualsValue(in removeList[j])) continue;
                        removed[j] = true;
                        shouldRemove = true;
                        break;
                    }

                    if (!shouldRemove) resultLength++;
                }

                var list = new GesValue[resultLength];
                var index = 0;
                Array.Clear(removed, 0, removed.Length);
                for (var i = 0; i < aDice.Length; i++)
                {
                    var item = new GesValue();
                    item.SetInteger(aDice[i]);
                    var shouldRemove = false;
                    for (var j = 0; j < removeList.Length; j++)
                    {
                        if (removed[j] || !item.EqualsValue(in removeList[j])) continue;
                        removed[j] = true;
                        shouldRemove = true;
                        break;
                    }

                    if (!shouldRemove) list[index++].SetInteger(aDice[i]);
                }

                SetList(dst, list);
                return;
            }
            case Dice when b.Kind is Integer && b.Unit is UnitNone && a.ObjectValue is int[] aDice && b.IntegerValue is > 0 and <= int.MaxValue:
            {
                var roll = (int)b.IntegerValue;
                var removed = false;
                var resultLength = 0;
                for (var i = 0; i < aDice.Length; i++)
                {
                    if (!removed && aDice[i] == roll)
                    {
                        removed = true;
                        continue;
                    }

                    resultLength++;
                }

                var dice = new int[resultLength];
                var index = 0;
                removed = false;
                for (var i = 0; i < aDice.Length; i++)
                {
                    if (!removed && aDice[i] == roll)
                    {
                        removed = true;
                        continue;
                    }

                    dice[index++] = aDice[i];
                }

                SetDice(dst, dice);
                return;
            }
            case Map when b.Kind is not Nothing && a.ObjectValue is GesValueMap aMap:
            {
                if ((b.Kind is Text or Tag && !aMap.HasHandleKeys ? aMap.Without(b.TextValue) : SelectedEntries(aMap, in b, keep: false)) is { } left)
                    SetChangedMap(dst, in a, in a, left, a.IntegerValue == GesValue.FlatContainer);
                else SetInvalidMath(dst, in a, in b);
                return;
            }
            case not List and not Map and not Nothing when b.Kind is List or Map:
                SetInvalidMath(dst, in a, in b);
                return;
            case Percentage:
                if (b.Kind is not Nothing) SetInvalidMath(dst, in a, in b);
                else SetInvalidMath(dst, in a, in b);
                break;
            case Dice:
                SetInvalidMath(dst, in a, in b);
                break;
            case Nothing:
                SetNothing(dst, in a, in b);
                return;
            default:
                if (b.Kind is Nothing)
                {
                    SetNothing(dst, in a, in b);
                }
                else
                {
                    var aNum = a.AsNumeric;
                    if (double.IsNaN(aNum))
                    {
                        SetInvalidMath(dst, in a, in b);
                    }
                    else
                    {
                        var bNum = b.AsNumeric;
                        if (double.IsNaN(bNum)) SetInvalidMath(dst, in a, in b);
                        else if (b.Kind is Percentage) SetMathFloat(dst, aNum - aNum * bNum, a.Unit);
                        else if (SameUnit(in a, in b) is { } fallbackUnit) SetMathFloat(dst, aNum - bNum, fallbackUnit);
                        else SetInvalidMath(dst, in a, in b);
                    }
                }

                break;
        }
    }

    private void ExecuteSubtractNumeric(ushort dst, ushort aRegister, ushort bRegister)
    {
        ref readonly var a = ref Register(aRegister);
        ref readonly var b = ref Register(bRegister);
        if (!a.IsNumeric || !b.IsNumeric)
        {
            SetNothing(dst, in a, in b);
            return;
        }
        if (a.Kind is GesBytecodeTypeKind.Boolean or Dice || b.Kind is GesBytecodeTypeKind.Boolean or Dice)
        {
            var numeric0 = NumericOperand(in a);
            var numeric1 = NumericOperand(in b);
            ExecuteSubtract(dst, in numeric0, in numeric1);
            return;
        }

        ExecuteSubtract(dst, in a, in b);
    }
}
