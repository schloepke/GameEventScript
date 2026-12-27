// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Runtime.Vm.GesVmUnitCalculation;

namespace GameEventScript.Runtime.Vm;

[SuppressMessage("ReSharper", "CompareOfFloatsByEqualityOperator")]
internal partial class GesVirtualMachine
{
    private void ExecuteMultiply(ushort destinationRegister, ushort x, ushort y)
    {
        ref readonly var a = ref Register(x);
        ref readonly var b = ref Register(y);
        if (a.Kind is Integer && b.Kind is Integer && ProductUnit(in a, in b) is { } unit && GesNumber.MultiplyExact(a.IntegerValue, b.IntegerValue) is { } result)
            SetInteger(destinationRegister, result, unit);
        else
            ExecuteMultiplyGeneral(destinationRegister, in a, in b);
    }

    private void ExecuteMultiplyGeneral(ushort dst, in GesValue a, in GesValue b)
    {

        switch (a.Kind)
        {
            case Integer when b.Kind is Integer:
                if (ProductUnit(in a, in b) is { } unit)
                {
                    if (GesNumber.MultiplyExact(a.IntegerValue, b.IntegerValue) is { } integerResult) SetInteger(dst, integerResult, unit);
                    else SetMathFloat(dst, (double)a.IntegerValue * b.IntegerValue, unit);
                }
                else SetInvalidMath(dst, in a, in b);
                return;
            case Float when b.Kind is Float:
                if (ProductUnit(in a, in b) is { } floatUnit) SetMathFloat(dst, a.FloatValue * b.FloatValue, floatUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Float or Integer when b.Kind is Float or Integer:
                if (ProductUnit(in a, in b) is { } mixedUnit) SetMathFloat(dst, a.AsNumeric * b.AsNumeric, mixedUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Integer when b.Kind is Percentage:
                if (PercentageUnit(in a) is { } integerPercentUnit) SetMathFloat(dst, a.IntegerValue * b.FloatValue, integerPercentUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Float when b.Kind is Percentage:
                if (PercentageUnit(in a) is { } floatPercentUnit) SetMathFloat(dst, a.FloatValue * b.FloatValue, floatPercentUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Percentage when b.Kind is Percentage:
                SetMathPercentage(dst, a.FloatValue * b.FloatValue);
                return;
            case Percentage when b.Kind is Integer:
                if (PercentageUnit(in b) is { } percentIntegerUnit) SetMathFloat(dst, a.FloatValue * b.IntegerValue, percentIntegerUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Percentage when b.Kind is Float:
                if (PercentageUnit(in b) is { } percentFloatUnit) SetMathFloat(dst, a.FloatValue * b.FloatValue, percentFloatUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Percentage when b.Kind is Vector:
                if (b.ObjectValue is GesSpatialValue percentageVector && PercentageUnit(in b) is { } percentVectorUnit)
                    SetMathVector(dst, a.FloatValue * percentageVector.X, a.FloatValue * percentageVector.Y, a.FloatValue * percentageVector.Z, percentVectorUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Percentage when b.Kind is Point:
                SetInvalidMath(dst, in a, in b);
                return;
            case Vector when b.Kind is Integer:
                if (a.ObjectValue is GesSpatialValue vectorInt && ProductUnit(in a, in b) is { } vectorIntegerUnit)
                    SetMathVector(dst, vectorInt.X * b.IntegerValue, vectorInt.Y * b.IntegerValue, vectorInt.Z * b.IntegerValue, vectorIntegerUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Vector when b.Kind is Float:
                if (a.ObjectValue is GesSpatialValue vectorFloat && double.IsFinite(b.FloatValue) && ProductUnit(in a, in b) is { } vectorFloatUnit)
                    SetMathVector(dst, vectorFloat.X * b.FloatValue, vectorFloat.Y * b.FloatValue, vectorFloat.Z * b.FloatValue, vectorFloatUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Vector when b.Kind is Percentage:
                if (a.ObjectValue is GesSpatialValue vectorPercent && PercentageUnit(in a) is { } vectorPercentUnit)
                    SetMathVector(dst, vectorPercent.X * b.FloatValue, vectorPercent.Y * b.FloatValue, vectorPercent.Z * b.FloatValue, vectorPercentUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Vector when b.Kind is Nothing:
                SetNothing(dst, in a, in b);
                return;
            case Vector:
                var vectorScalar = b.AsNumeric;
                if (a.ObjectValue is GesSpatialValue vector && !double.IsNaN(vectorScalar) && double.IsFinite(vectorScalar) && ProductUnit(in a, in b) is { } vectorScalarUnit)
                    SetMathVector(dst, vector.X * vectorScalar, vector.Y * vectorScalar, vector.Z * vectorScalar, vectorScalarUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Point when b.Kind is Nothing:
                SetNothing(dst, in a, in b);
                return;
            case Point:
                SetInvalidMath(dst, in a, in b);
                return;
            // `Duration × n` and `n × Duration` (specs/Semantics/Time.md#arithmetic).
            case Duration:
            case Integer or Float when b.Kind is Duration:
            {
                var result = GesTemporalOperations.Multiply(in a, in b);
                SetMathResult(dst, in result, in a, in b);
                return;
            }
            case Integer or Float when b.Kind is Vector:
                var scalar = a.AsNumeric;
                if (b.ObjectValue is GesSpatialValue rightVector && double.IsFinite(scalar) && ProductUnit(in a, in b) is { } rightVectorUnit)
                    SetMathVector(dst, scalar * rightVector.X, scalar * rightVector.Y, scalar * rightVector.Z, rightVectorUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            case Integer or Float when b.Kind is Point:
                SetInvalidMath(dst, in a, in b);
                return;
            case Percentage:
                if (b.Kind is Nothing)
                {
                    SetNothing(dst, in a, in b);
                    return;
                }

                var percentageScalar = b.AsNumeric;
                if (double.IsNaN(percentageScalar))
                {
                    SetInvalidMath(dst, in a, in b);
                    return;
                }

                var percentageResult = a.FloatValue * percentageScalar;
                if (b.HasUnit) SetMathFloat(dst, percentageResult, b.Unit);
                else SetMathFloat(dst, percentageResult);
                return;
            case Nothing:
                SetNothing(dst, in a, in b);
                return;
        }

        if (b.Kind is Nothing)
        {
            SetNothing(dst, in a, in b);
            return;
        }

        var fallbackLeft = a.AsNumeric;
        if (double.IsNaN(fallbackLeft))
        {
            SetInvalidMath(dst, in a, in b);
            return;
        }

        switch (b.Kind)
        {
            case Vector:
            {
                if (b.ObjectValue is GesSpatialValue vector && double.IsFinite(fallbackLeft) && ProductUnit(in a, in b) is { } vectorUnit)
                    SetMathVector(dst, fallbackLeft * vector.X, fallbackLeft * vector.Y, fallbackLeft * vector.Z, vectorUnit);
                else SetInvalidMath(dst, in a, in b);
                return;
            }
            case Point:
            {
                SetInvalidMath(dst, in a, in b);
                return;
            }
        }

        var bNum = b.AsNumeric;
        if (double.IsNaN(bNum) || ProductUnit(in a, in b) is not { } fallbackUnit)
        {
            SetInvalidMath(dst, in a, in b);
            return;
        }

        SetMathFloat(dst, fallbackLeft * bNum, b.Kind is Percentage ? a.Unit : fallbackUnit);
    }

    private void ExecuteMultiplyNumeric(ushort dst, ushort aRegister, ushort bRegister)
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
            ExecuteMultiplyGeneral(dst, in numeric0, in numeric1);
            return;
        }

        ExecuteMultiplyGeneral(dst, in a, in b);
    }
}
