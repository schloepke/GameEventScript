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
    private static void Sort(GesVirtualMachine vm, ushort destinationRegister, in GesValue source, bool descending)
    {
        switch (source.Kind)
        {
            case List when source.ObjectValue is GesValue[] list:
            {
                if (list.Length == 0)
                {
                    vm.SetList(destinationRegister, vm.EmptyList);
                    return;
                }

                var result = new GesValue[list.Length];
                for (var i = 0; i < list.Length; i++) result[i] = list[i];
                if (!SortValues(result, list.Length, descending))
                {
                    vm.SetValue(destinationRegister, FirstFailure(list, list.Length));
                    return;
                }

                vm.SetList(destinationRegister, result);
                return;
            }
            case Dice when source.ObjectValue is int[] dice:
            {
                var result = new GesValue[dice.Length];
                if (descending)
                {
                    for (var i = 0; i < dice.Length; i++) result[i].SetInteger(dice[i]);
                }
                else
                {
                    for (var i = 0; i < dice.Length; i++) result[i].SetInteger(dice[dice.Length - i - 1]);
                }

                vm.SetList(destinationRegister, result);
                return;
            }
            case GesBytecodeTypeKind.Range when source.ObjectValue is GesIntegerRange range:
            {
                var length = GesRangeMath.GetLength(range.From, range.To, range.Step);
                if (length == 0)
                {
                    vm.SetIntegerRange(destinationRegister, 0, 0, 0);
                    return;
                }

                var sourceDescending = range.Step < 0;
                if (sourceDescending == descending)
                {
                    vm.SetIntegerRange(destinationRegister, range.From, range.To, range.Step);
                    return;
                }

                if (GesRangeMath.GetTerm(range.From, range.To, range.Step, length) is { } last)
                {
                    vm.SetIntegerRange(destinationRegister, last, range.From, -range.Step);
                    return;
                }

                vm.SetNothing(destinationRegister, in source);
                return;
            }
            case GesBytecodeTypeKind.Range when source.ObjectValue is GesFloatRange range:
            {
                var length = GesRangeMath.GetLength(range.From, range.To, range.Step);
                if (length == 0)
                {
                    vm.SetIntegerRange(destinationRegister, 0, 0, 0);
                    return;
                }

                var sourceDescending = range.Step < 0d;
                if (sourceDescending == descending)
                {
                    vm.SetFloatRange(destinationRegister, range.From, range.To, range.Step);
                    return;
                }

                var reversed = FloatRangeSlice(vm, range, length, 0, length, reversed: true);
                vm.SetValue(destinationRegister, in reversed);
                return;
            }
            case Iterator when source.ObjectValue is IGesIterator iterator:
            {
                var values = new GesValue[16];
                var count = 0;
                try
                {
                    GesIteratorResult item;
                    while ((item = iterator.Next()).HasValue)
                    {
                        if (count == values.Length)
                        {
                            var resized = new GesValue[values.Length << 1];
                            Array.Copy(values, resized, values.Length);
                            values = resized;
                        }

                        values[count++] = item.Value;
                    }
                }
                finally
                {
                    if (iterator is IDisposable disposable) disposable.Dispose();
                }

                if (!SortValues(values, count, descending))
                {
                    vm.SetValue(destinationRegister, FirstFailure(values, count));
                    return;
                }

                var result = new GesValue[count];
                for (var i = 0; i < count; i++) result[i] = values[i];
                vm.SetList(destinationRegister, result);
                return;
            }
            default:
                vm.SetNothing(destinationRegister, in source);
                return;
        }
    }

    private static bool SortValues(GesValue[] values, int count, bool descending)
    {
        if (SortNumeric(values, null, count, descending)) return true;

        for (var i = 1; i < count; i++)
        {
            var value = values[i];
            var j = i - 1;
            while (j >= 0)
            {
                if (CompareAscending(in values[j], in value) is not { } comparison) return false;
                if ((descending ? -comparison : comparison) <= 0) break;
                values[j + 1] = values[j];
                j--;
            }

            values[j + 1] = value;
        }

        return true;
    }

    internal static bool SortValuesByKeys(GesValue[] values, GesValue[] keys, int count, bool descending)
    {
        if (SortNumeric(values, keys, count, descending)) return true;

        for (var i = 1; i < count; i++)
        {
            var value = values[i];
            var key = keys[i];
            var j = i - 1;
            while (j >= 0)
            {
                if (CompareAscending(in keys[j], in key) is not { } comparison) return false;
                if ((descending ? -comparison : comparison) <= 0) break;
                values[j + 1] = values[j];
                keys[j + 1] = keys[j];
                j--;
            }

            values[j + 1] = value;
            keys[j + 1] = key;
        }

        return true;
    }

    // When all keys are numeric with one unit and none is NaN, every pair is comparable and CompareAscending reduces to
    // comparing Int64 keys exactly when all are integers, and otherwise to binary64 comparison, which is exact while every
    // integer key stays within ±2^53. SortNumeric then yields exactly the stable insertion-sort order in O(n log n),
    // without heap allocation for small inputs; mixed keys with a larger integer use the insertion sort.
    private static bool SortNumeric(GesValue[] values, GesValue[]? keys, int count, bool descending)
    {
        var sortKeys = keys ?? values;
        if (count < 2) return false;
        var unit = sortKeys[0].Unit;
        var allIntegers = true;
        var largeInteger = false;
        for (var i = 0; i < count; i++)
        {
            ref readonly var key = ref sortKeys[i];
            if (!key.IsNumeric || key.Unit != unit) return false;
            if (key.Kind == Integer)
            {
                largeInteger |= key.IntegerValue is > ExactBinary64Integer or < -ExactBinary64Integer;
                continue;
            }

            allIntegers = false;
            if (double.IsNaN(key.AsNumeric)) return false;
        }

        if (!largeInteger)
        {
            Span<(double Key, int Index)> order = count <= 128 ? stackalloc (double, int)[count] : new (double, int)[count];
            for (var i = 0; i < count; i++)
            {
                var number = sortKeys[i].AsNumeric;
                order[i] = (descending ? -number : number, i);
            }

            SortAndPermute(order, values, keys, count);
            return true;
        }

        if (!allIntegers) return false;
        Span<(long Key, int Index)> integerOrder = count <= 128 ? stackalloc (long, int)[count] : new (long, int)[count];
        for (var i = 0; i < count; i++)
        {
            var number = sortKeys[i].IntegerValue;
            // The complement reverses the order of every Int64 without overflow.
            integerOrder[i] = (descending ? ~number : number, i);
        }

        SortAndPermute(integerOrder, values, keys, count);
        return true;
    }

    private const long ExactBinary64Integer = 1L << 53;

    private static void SortAndPermute<TKey>(Span<(TKey Key, int Index)> order, GesValue[] values, GesValue[]? keys, int count)
        where TKey : struct, IComparable<TKey>
    {
        // (key, index) pairs are distinct, so this unstable heapsort has exactly one result.
        for (var root = count / 2 - 1; root >= 0; root--) SiftDown(order, root, count);
        for (var end = count - 1; end > 0; end--)
        {
            (order[0], order[end]) = (order[end], order[0]);
            SiftDown(order, 0, end);
        }

        // Apply result[i] = original[order[i].Index] in place by walking each permutation cycle once.
        for (var start = 0; start < count; start++)
        {
            if (order[start].Index < 0) continue;
            var savedValue = values[start];
            var savedKey = keys is null ? default : keys[start];
            var current = start;
            while (true)
            {
                var next = order[current].Index;
                order[current].Index = ~next;
                if (next == start)
                {
                    values[current] = savedValue;
                    if (keys is not null) keys[current] = savedKey;
                    break;
                }

                values[current] = values[next];
                if (keys is not null) keys[current] = keys[next];
                current = next;
            }
        }
    }

    private static void SiftDown<TKey>(Span<(TKey Key, int Index)> heap, int root, int end)
        where TKey : struct, IComparable<TKey>
    {
        while (true)
        {
            var child = 2 * root + 1;
            if (child >= end) return;
            if (child + 1 < end && Precedes(heap[child], heap[child + 1])) child++;
            if (!Precedes(heap[root], heap[child])) return;
            (heap[root], heap[child]) = (heap[child], heap[root]);
            root = child;
        }
    }

    private static bool Precedes<TKey>((TKey Key, int Index) left, (TKey Key, int Index) right)
        where TKey : struct, IComparable<TKey>
    {
        var comparison = left.Key.CompareTo(right.Key);
        return comparison < 0 || comparison == 0 && left.Index < right.Index;
    }

    private static int? CompareAscending(in GesValue a, in GesValue b)
    {
        if (a.Kind is Nothing || b.Kind is Nothing)
        {
            return null;
        }

        if (a.IsNumeric && b.IsNumeric)
        {
            if (a.Unit != b.Unit)
            {
                return null;
            }

            // Two integers compare exactly, as the comparison operators do.
            if (a.Kind == Integer && b.Kind == Integer)
            {
                return a.IntegerValue.CompareTo(b.IntegerValue);
            }

            var left = a.AsNumeric;
            var right = b.AsNumeric;
            if (double.IsNaN(left) || double.IsNaN(right))
            {
                return null;
            }

            return left.CompareTo(right);
        }

        var leftRank = GetStableRank(in a);
        var rightRank = GetStableRank(in b);
        if (leftRank != rightRank)
        {
            return leftRank.CompareTo(rightRank);
        }

        switch (a.Kind)
        {
            case Text when b.Kind is Text:
            case Tag when b.Kind is Tag:
                return a.CompareText(in b);
            case Vector when b.Kind is Vector:
            case Point when b.Kind is Point:
                if (a.Unit != b.Unit ||
                    a.ObjectValue is not GesSpatialValue leftTriplet ||
                    b.ObjectValue is not GesSpatialValue rightTriplet)
                {
                    return null;
                }

                var comparison = leftTriplet.X.CompareTo(rightTriplet.X);
                if (comparison == 0) comparison = leftTriplet.Y.CompareTo(rightTriplet.Y);
                if (comparison == 0) comparison = leftTriplet.Z.CompareTo(rightTriplet.Z);
                return comparison;
            case GesBytecodeTypeKind.Boolean when b.Kind is GesBytecodeTypeKind.Boolean:
                return a.IsTrue.CompareTo(b.IsTrue);
            case Bytes when b.Kind is Bytes && a.ObjectValue is byte[] leftBytes && b.ObjectValue is byte[] rightBytes:
                return Math.Sign(leftBytes.AsSpan().SequenceCompareTo(rightBytes));
            case GesBytecodeTypeKind.Type when a.ObjectValue is GesTypeReference leftType && b.ObjectValue is GesTypeReference rightType:
                return Math.Sign(GesText.CompareScalarOrdinal(leftType.Text, rightType.Text));
            case GesBytecodeTypeKind.HandlerSet when a.ObjectValue is GesHandlerSetValue leftSet && b.ObjectValue is GesHandlerSetValue rightSet:
                return Math.Sign(GesHandlerSetValue.Compare(leftSet, rightSet));
            case GesBytecodeTypeKind.Handle when a.ObjectValue is GesHandle leftHandle && b.ObjectValue is GesHandle rightHandle:
                return Math.Sign(leftHandle.CompareTo(rightHandle));
            // Date and time values by kind, then count; Durations by months, days, milliseconds (specs/Semantics/Determinism.md#date-and-time-values).
            case >= Instant and <= Duration:
                return Math.Sign(GesTemporalOperations.SortCompare(in a, in b));
            default:
                return 0;
        }
    }

    private static int GetStableRank(in GesValue value)
    {
        switch (value.Kind)
        {
            case Integer:
            case Float:
            case Percentage:
                return 1;
            case Tag:
                return 3;
            case Text:
                return 2;
            case Vector:
                return 4;
            case Point:
                return 5;
            case GesBytecodeTypeKind.Boolean:
                return 6;
            case GesBytecodeTypeKind.Range:
                return 8;
            case Message:
                return 9;
            case Handler:
                return 10;
            case List:
                return 11;
            case Map:
                return 12;
            case Dice:
                return 13;
            case Bytes:
                return 14;
            case >= Instant and <= Duration:
                return 15;
            default:
                return 8;
        }
    }
}
