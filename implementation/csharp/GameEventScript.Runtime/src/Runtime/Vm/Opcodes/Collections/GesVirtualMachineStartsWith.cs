// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteStartsWith(ushort dst, in GesValue a, in GesValue b)
    {
        switch (a.Kind)
        {
            case Text or Tag when b.Kind is Text or Tag:
                SetBoolean(dst, a.TextValue.StartsWith(b.TextValue, StringComparison.Ordinal));
                return;
            case Nothing:
                SetNothing(dst, in a, in b);
                return;
            case not (List or Dice or GesBytecodeTypeKind.Range):
                SetBoolean(dst, false);
                return;
        }

        if (b.Kind is not (List or Dice or GesBytecodeTypeKind.Range))
        {
            SetBoolean(dst, false);
            return;
        }

        GesValue[]? leftList = null;
        GesValue[]? rightList = null;
        int[]? leftDice = null;
        int[]? rightDice = null;
        GesIntegerRange? leftRange = null;
        GesIntegerRange? rightRange = null;
        GesFloatRange? leftFloatRange = null;
        GesFloatRange? rightFloatRange = null;

        switch (a.Kind)
        {
            case List when a.ObjectValue is GesValue[] value:
                leftList = value;
                break;
            case Dice when a.ObjectValue is int[] value:
                leftDice = value;
                break;
            case GesBytecodeTypeKind.Range when a.ObjectValue is GesIntegerRange value:
                leftRange = value;
                break;
            case GesBytecodeTypeKind.Range when a.ObjectValue is GesFloatRange value:
                leftFloatRange = value;
                break;
            default:
                SetBoolean(dst, false);
                return;
        }

        switch (b.Kind)
        {
            case List when b.ObjectValue is GesValue[] value:
                rightList = value;
                break;
            case Dice when b.ObjectValue is int[] value:
                rightDice = value;
                break;
            case GesBytecodeTypeKind.Range when b.ObjectValue is GesIntegerRange value:
                rightRange = value;
                break;
            case GesBytecodeTypeKind.Range when b.ObjectValue is GesFloatRange value:
                rightFloatRange = value;
                break;
            default:
                SetBoolean(dst, false);
                return;
        }

        if (b.CollectionCount > a.CollectionCount)
        {
            SetBoolean(dst, false);
            return;
        }

        if (leftRange is not null && rightRange is not null)
        {
            SetBoolean(dst, IntegerRangeAffix(leftRange, a.CollectionCount, rightRange, b.CollectionCount, suffix: false));
            return;
        }

        // Between two Ranges every compared pair charges the loop budget (specs/HostRuntime.md#iterator-and-generated-collection-limits).
        var chargeItems = (leftRange is not null || leftFloatRange is not null) && (rightRange is not null || rightFloatRange is not null);

        var leftInteger = leftRange?.From ?? 0;
        var rightInteger = rightRange?.From ?? 0;

        for (var i = 0L; i < b.CollectionCount; i++)
        {
            if (chargeItems && !ChargeRangeItem())
            {
                SetNothing(dst, in a, in b);
                return;
            }

            var left = new GesValue();
            if (leftList is not null) left = leftList[i];
            else if (leftDice is not null) left.SetInteger(leftDice[i]);
            else if (leftRange is not null)
            {
                left.SetInteger(leftInteger);
                leftInteger += leftRange.Step;
            }
            else if (leftFloatRange is not null)
            {
                left.SetFloat(GesRangeMath.GetFloatTerm(leftFloatRange.From, leftFloatRange.To, leftFloatRange.Step, i));
            }

            var right = new GesValue();
            if (rightList is not null) right = rightList[i];
            else if (rightDice is not null) right.SetInteger(rightDice[i]);
            else if (rightRange is not null)
            {
                right.SetInteger(rightInteger);
                rightInteger += rightRange.Step;
            }
            else if (rightFloatRange is not null)
            {
                right.SetFloat(GesRangeMath.GetFloatTerm(rightFloatRange.From, rightFloatRange.To, rightFloatRange.Step, i));
            }

            if (left.EqualsValue(right)) continue;
            SetBoolean(dst, false);
            return;
        }

        SetBoolean(dst, true);
    }

    // Two integer Ranges compare without visiting items: the first (or last) terms and, beyond one item, the steps decide.
    private static bool IntegerRangeAffix(GesIntegerRange left, long leftCount, GesIntegerRange right, long rightCount, bool suffix)
    {
        if (rightCount == 0) return true;
        var leftTerm = suffix ? GesRangeMath.GetTerm(left.From, left.To, left.Step, leftCount) : left.From;
        var rightTerm = suffix ? GesRangeMath.GetTerm(right.From, right.To, right.Step, rightCount) : right.From;
        return leftTerm == rightTerm && (rightCount == 1 || left.Step == right.Step);
    }
}
