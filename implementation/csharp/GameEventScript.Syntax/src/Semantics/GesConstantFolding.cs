// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime;

namespace GameEventScript.Syntax;

// The values of constant expressions. The Compiler folds with them, and the validator judges constant dates and offsets by them, so both read
// one set of rules, those of the runtime (specs/Semantics/Numbers.md).
internal static class GesConstantFolding
{
    // Null for an expression that is no constant or whose value only the runtime gives.
    internal static GesConstant? Evaluate(GesExpressionNode expression)
    {
        switch (expression)
        {
            case GesBooleanLiteralExpressionNode booleanLiteral: return GesConstant.OfBoolean(booleanLiteral.Value);
            case GesNothingLiteralExpressionNode: return GesConstant.Nothing;
            case GesIntegerLiteralExpressionNode integerLiteral: return GesConstant.OfInteger(integerLiteral.Value);
            case GesUnitIntegerLiteralExpressionNode unitIntegerLiteral:
                return GesQuantityUnits.ParseTypeName(unitIntegerLiteral.UnitName) is { } integerUnit
                    ? GesConstant.OfInteger(unitIntegerLiteral.Value, integerUnit)
                    : GesConstant.Nothing;
            case GesFloatLiteralExpressionNode floatLiteral: return GesConstant.OfFloat(floatLiteral.Value);
            case GesUnitFloatLiteralExpressionNode unitFloatLiteral:
                return GesQuantityUnits.ParseTypeName(unitFloatLiteral.UnitName) is { } unit
                    ? GesConstant.OfFloat(unitFloatLiteral.Value, unit)
                    : GesConstant.Nothing;
            case GesPercentageLiteralExpressionNode percentageLiteral: return GesConstant.OfPercentage(percentageLiteral.RatioValue);
            case GesTextLiteralExpressionNode textLiteral: return GesConstant.OfText(textLiteral.Value);
            case GesTagLiteralExpressionNode tagLiteral: return GesConstant.OfTag(tagLiteral.Name);
            case GesListLiteralExpressionNode listLiteral:
            {
                var items = new GesConstant[listLiteral.Items.Count];
                for (var index = 0; index < listLiteral.Items.Count; index++)
                {
                    if (Evaluate(listLiteral.Items[index]) is not { } item) return null;

                    items[index] = item;
                }

                return GesConstant.OfList(items);
            }
            case GesMapLiteralExpressionNode mapLiteral:
            {
                var keys = new string[mapLiteral.Entries.Count];
                var values = new GesConstant[mapLiteral.Entries.Count];
                for (var index = 0; index < mapLiteral.Entries.Count; index++)
                {
                    var entry = mapLiteral.Entries[index];
                    if (Evaluate(entry.Value) is not { } entryValue) return null;

                    keys[index] = entry.Key;
                    values[index] = entryValue;
                }

                return GesConstant.OfMap(keys, values);
            }
            case GesTypeCastExpressionNode typeCastExpression: return EvaluateCast(typeCastExpression);
            case GesUnaryExpressionNode unaryExpression: return EvaluateUnary(unaryExpression);
            case GesBinaryExpressionNode binaryExpression: return EvaluateBinary(binaryExpression);
            default: return null;
        }
    }

    // An operation without a result although its operands are present has a reason the runtime gives, so it never folds to
    // `nothing` (specs/Language.md#reasons-of-ges). Logic over values without a truth and `default` give no reason.
    private static GesConstant? EvaluateUnary(GesUnaryExpressionNode unary)
    {
        if (Evaluate(unary.Operand) is not { } operand) return null;
        var value = Unary(unary.Operator, operand);
        return value is { IsNothing: true } && !operand.IsNothing && unary.Operator is not GesUnaryOperator.Not ? null : value;
    }

    private static GesConstant? EvaluateBinary(GesBinaryExpressionNode binary)
    {
        if (Evaluate(binary.Left) is not { } left ||
            Evaluate(binary.Right) is not { } right)
        {
            return null;
        }

        var value = Binary(binary.Operator, left, right);
        return value is { IsNothing: true } && !left.IsNothing && !right.IsNothing
            && binary.Operator is not (GesBinaryOperator.Default or GesBinaryOperator.Or or GesBinaryOperator.And or GesBinaryOperator.Xor or GesBinaryOperator.Implies)
            ? null
            : value;
    }

    private static GesConstant? EvaluateCast(GesTypeCastExpressionNode typeCast)
    {
        if (Evaluate(typeCast.Value) is not { } source) return null;

        switch (typeCast.TypeName)
        {
            case "number":
            case "numeric": return Cast(source) is { IsNothing: false } number ? number : source.IsNothing ? source : null;
            default: return null;
        }
    }

    private static GesConstant? Unary(GesUnaryOperator unaryOperator, GesConstant operand)
    {
        switch (unaryOperator)
        {
            case GesUnaryOperator.Not:
                return IsTruthIndeterminate(operand)
                    ? GesConstant.Nothing
                    : GesConstant.OfBoolean(!operand.IsTrue);
            case GesUnaryOperator.HasValue: return GesConstant.OfBoolean(operand.HasValue);
            case GesUnaryOperator.Empty: return GesConstant.OfBoolean(!operand.HasValue);
            case GesUnaryOperator.Negate
                when operand.Kind == GesConstantKind.Integer &&
                     operand.Integer != long.MinValue:
                return GesConstant.OfInteger(-operand.Integer, operand.Unit);
            case GesUnaryOperator.Abs when operand.Kind is GesConstantKind.Integer:
                return operand.Integer == long.MinValue
                    ? GesConstant.OfFloat(-(double)operand.Integer, operand.Unit)
                    : GesConstant.OfInteger(Math.Abs(operand.Integer), operand.Unit);
            case GesUnaryOperator.Abs when operand.Kind is GesConstantKind.Float or GesConstantKind.Percentage:
                return operand.Kind == GesConstantKind.Percentage
                    ? GesConstant.OfPercentage(Math.Abs(operand.Number))
                    : GesConstant.OfFloat(Math.Abs(operand.Number), operand.Unit);
            // Approximation functions run on the target platform's math library, never at compile time, so a folded value
            // can never differ from the same computation at run time (specs/Semantics/Numbers.md).
            case GesUnaryOperator.NaturalLog or GesUnaryOperator.Exp: return null;
            case GesUnaryOperator.Floor:
            case GesUnaryOperator.Ceil:
            case GesUnaryOperator.Truncate:
            case GesUnaryOperator.RoundHalfEven:
            case GesUnaryOperator.RoundHalfUp:
            case GesUnaryOperator.RoundHalfDown:
                if (operand.Kind is not (GesConstantKind.Integer or GesConstantKind.Float or GesConstantKind.Percentage or GesConstantKind.Boolean)) return GesConstant.Nothing;

                var rounded = unaryOperator switch
                {
                    GesUnaryOperator.Floor => Math.Floor(operand.Number),
                    GesUnaryOperator.Ceil => Math.Ceiling(operand.Number),
                    GesUnaryOperator.Truncate => Math.Truncate(operand.Number),
                    GesUnaryOperator.RoundHalfEven => Math.Round(operand.Number, 0, MidpointRounding.ToEven),
                    GesUnaryOperator.RoundHalfUp => Math.Round(operand.Number, 0, MidpointRounding.AwayFromZero),
                    GesUnaryOperator.RoundHalfDown => GesNumber.RoundHalfTowardZero(operand.Number),
                    _ => 0d
                };
                // Rounding keeps the quantity unit, as in the VM.
                return GesConstant.OfInteger(GesNumber.ToIntegerSaturated(rounded), operand.Unit);
            case GesUnaryOperator.DegreeToRadians:
                if ((operand.Unit.IsNumericUnit() && operand.Unit != GesQuantityUnit.UnitDegree) ||
                    operand.Kind is not (GesConstantKind.Integer or GesConstantKind.Float or GesConstantKind.Percentage or GesConstantKind.Boolean) ||
                    !double.IsFinite(operand.Number))
                {
                    return GesConstant.Nothing;
                }

                return GesConstant.OfFloat(operand.Number / 180d * GesMathConstants.Pi);
            case GesUnaryOperator.DegreeFromRadians:
                if (operand.Unit.IsNumericUnit() ||
                    operand.Kind is not (GesConstantKind.Integer or GesConstantKind.Float or GesConstantKind.Percentage or GesConstantKind.Boolean) ||
                    !double.IsFinite(operand.Number))
                {
                    return GesConstant.Nothing;
                }

                return GesConstant.OfFloat(operand.Number / GesMathConstants.Pi * 180d, GesQuantityUnit.UnitDegree);
            case GesUnaryOperator.WrapDegree:
                if ((operand.Unit.IsNumericUnit() && operand.Unit != GesQuantityUnit.UnitDegree) ||
                    operand.Kind is not (GesConstantKind.Integer or GesConstantKind.Float or GesConstantKind.Percentage or GesConstantKind.Boolean) ||
                    !double.IsFinite(operand.Number))
                {
                    return GesConstant.Nothing;
                }

                var wrapped = operand.Number % 360d;
                if (wrapped < 0d) wrapped += 360d;
                return GesConstant.OfFloat(wrapped == 360d ? 0d : wrapped, GesQuantityUnit.UnitDegree);
            default: return null;
        }
    }

    private static GesConstant? Binary(GesBinaryOperator binaryOperator, GesConstant left, GesConstant right)
    {
        switch (binaryOperator)
        {
            case GesBinaryOperator.Default: return left.HasValue ? left : right;
            case GesBinaryOperator.Or: return Or(left, right);
            case GesBinaryOperator.And: return And(left, right);
            case GesBinaryOperator.Xor:
                if (IsTruthIndeterminate(left) || IsTruthIndeterminate(right)) return GesConstant.Nothing;

                return GesConstant.OfBoolean(left.IsTrue ^ right.IsTrue);
            case GesBinaryOperator.Implies: return Implies(left, right);
            // Membership and text boundaries compare a `nothing` like any other value (specs/Language.md#lookup-and-membership).
            case GesBinaryOperator.Contains or GesBinaryOperator.ContainsValue or GesBinaryOperator.StartsWith or GesBinaryOperator.EndsWith: return null;
            case GesBinaryOperator.Power: return IsExactIntegerPower(left, right) ? Power(left, right) : null;
        }

        if (left.IsNothing || right.IsNothing)
        {
            // List subtraction treats Nothing as an element to remove, not scalar propagation.
            if (binaryOperator == GesBinaryOperator.Subtract && left.Kind == GesConstantKind.List) return null;
            return GesConstant.Nothing;
        }

        var sameUnit = left.Unit == right.Unit;
        var bothIntegers = left.Kind == GesConstantKind.Integer &&
                           right.Kind == GesConstantKind.Integer;
        if (bothIntegers && sameUnit)
        {
            switch (binaryOperator)
            {
                case GesBinaryOperator.IntegerDivide:
                    return GesNumber.FloorDivideExact(left.Integer, right.Integer) is { } quotient
                        ? GesConstant.OfInteger(quotient, DivideResultUnit(left.Unit))
                        : GesConstant.OfFloat(Math.Floor((double)left.Integer / right.Integer), DivideResultUnit(left.Unit));
                case GesBinaryOperator.Modulo: return right.Integer == 0 ? GesConstant.Nothing : GesConstant.OfInteger(GesNumber.Modulo(left.Integer, right.Integer), left.Unit);
                case GesBinaryOperator.Remainder: return right.Integer == 0 ? GesConstant.Nothing : GesConstant.OfInteger(GesNumber.Remainder(left.Integer, right.Integer), left.Unit);
            }
        }

        if (ReadFiniteNumber(left) is not { } leftNumber ||
            ReadFiniteNumber(right) is not { } rightNumber)
        {
            return null;
        }

        switch (binaryOperator)
        {
            case GesBinaryOperator.Equal:
                if (!bothIntegers || !sameUnit) goto default;
                return GesConstant.OfBoolean(left.Integer == right.Integer);
            case GesBinaryOperator.NotEqual:
                if (!bothIntegers || !sameUnit) goto default;
                return GesConstant.OfBoolean(left.Integer != right.Integer);
            case GesBinaryOperator.Less:
                if (!bothIntegers || !sameUnit) goto default;
                return GesConstant.OfBoolean(left.Integer < right.Integer);
            case GesBinaryOperator.Greater:
                if (!bothIntegers || !sameUnit) goto default;
                return GesConstant.OfBoolean(left.Integer > right.Integer);
            case GesBinaryOperator.LessOrEqual:
                if (!bothIntegers || !sameUnit) goto default;
                return GesConstant.OfBoolean(left.Integer <= right.Integer);
            case GesBinaryOperator.GreaterOrEqual:
                if (!bothIntegers || !sameUnit) goto default;
                return GesConstant.OfBoolean(left.Integer >= right.Integer);
            case GesBinaryOperator.Add: return FoldAdd(left, right, leftNumber, rightNumber);
            case GesBinaryOperator.Subtract: return FoldSubtract(left, right, leftNumber, rightNumber);
            case GesBinaryOperator.Multiply: return FoldMultiply(left, right, leftNumber, rightNumber);
            // Quotients of differing units follow the derivation table, as in the VM; percentages keep their own rules.
            case GesBinaryOperator.Divide when rightNumber != 0d &&
                                               (sameUnit || left.Kind != GesConstantKind.Percentage && right.Kind != GesConstantKind.Percentage) &&
                                               GesQuantityUnits.Quotient(left.Unit, right.Unit) is { } quotientUnit:
                // As the VM, a percentage divided by a number or a Boolean stays a percentage.
                if (left.Kind == GesConstantKind.Percentage && right.Kind is GesConstantKind.Integer or GesConstantKind.Float or GesConstantKind.Boolean) return GesConstant.OfPercentage(leftNumber / rightNumber);

                return CreateNumber(leftNumber / rightNumber, quotientUnit, false);
            case GesBinaryOperator.IntegerDivide when rightNumber != 0d && sameUnit: return CreateNumber(Math.Floor(leftNumber / rightNumber), DivideResultUnit(left.Unit), true);
            case GesBinaryOperator.Modulo when rightNumber != 0d && sameUnit:
            {
                var remainder = leftNumber % rightNumber;
                if (remainder != 0d &&
                    (remainder < 0d && rightNumber > 0d || remainder > 0d && rightNumber < 0d))
                {
                    remainder += rightNumber;
                }

                return CreateNumber(remainder, left.Unit, bothIntegers);
            }
            case GesBinaryOperator.Remainder when rightNumber != 0d && sameUnit:
            {
                return CreateNumber(leftNumber % rightNumber, left.Unit, bothIntegers);
            }
            default: return null;
        }
    }

    private static GesConstant Or(GesConstant left, GesConstant right)
    {
        if (!IsTruthIndeterminate(left) && left.IsTrue || !IsTruthIndeterminate(right) && right.IsTrue) return GesConstant.OfBoolean(true);

        return IsTruthIndeterminate(left) || IsTruthIndeterminate(right)
            ? GesConstant.Nothing
            : GesConstant.OfBoolean(false);
    }

    private static GesConstant And(GesConstant left, GesConstant right)
    {
        if (!IsTruthIndeterminate(left) && !left.IsTrue || !IsTruthIndeterminate(right) && !right.IsTrue) return GesConstant.OfBoolean(false);

        return IsTruthIndeterminate(left) || IsTruthIndeterminate(right)
            ? GesConstant.Nothing
            : GesConstant.OfBoolean(true);
    }

    private static GesConstant Implies(GesConstant left, GesConstant right)
    {
        if (!IsTruthIndeterminate(left) && !left.IsTrue || !IsTruthIndeterminate(right) && right.IsTrue) return GesConstant.OfBoolean(true);

        return IsTruthIndeterminate(left) || IsTruthIndeterminate(right)
            ? GesConstant.Nothing
            : GesConstant.OfBoolean(false);
    }

    private static bool IsTruthIndeterminate(GesConstant value)
        => value.Kind is GesConstantKind.Nothing or
            GesConstantKind.List or
            GesConstantKind.Map;

    private static GesConstant? FoldAdd(GesConstant left, GesConstant right, double leftNumber, double rightNumber)
    {
        if (left.Kind == GesConstantKind.Integer &&
            right.Kind == GesConstantKind.Integer &&
            left.Unit == right.Unit)
        {
            return GesNumber.AddExact(left.Integer, right.Integer) is { } integerResult
                ? GesConstant.OfInteger(integerResult, left.Unit)
                : GesConstant.OfFloat((double)left.Integer + right.Integer, left.Unit);
        }

        if (left.Unit == right.Unit &&
            left.Kind != GesConstantKind.Percentage &&
            right.Kind != GesConstantKind.Percentage)
        {
            return CreateNumber(leftNumber + rightNumber, left.Unit, false);
        }

        if (left.Kind == GesConstantKind.Percentage && right.Kind == GesConstantKind.Percentage) return GesConstant.OfPercentage(leftNumber + rightNumber);

        // A decibel level takes no percentage; the VM produces the invalid result.
        if (right.Kind == GesConstantKind.Percentage && left.Unit.IsNumericUnit() && left.Unit.AcceptsPercentage()) return CreateNumber(leftNumber + leftNumber * rightNumber, left.Unit, false);

        return null;
    }

    private static GesConstant? FoldSubtract(GesConstant left, GesConstant right, double leftNumber, double rightNumber)
    {
        if (left.Kind == GesConstantKind.Integer &&
            right.Kind == GesConstantKind.Integer &&
            left.Unit == right.Unit)
        {
            return GesNumber.SubtractExact(left.Integer, right.Integer) is { } integerResult
                ? GesConstant.OfInteger(integerResult, left.Unit)
                : GesConstant.OfFloat((double)left.Integer - right.Integer, left.Unit);
        }

        if (left.Unit == right.Unit &&
            left.Kind != GesConstantKind.Percentage &&
            right.Kind != GesConstantKind.Percentage)
        {
            return CreateNumber(leftNumber - rightNumber, left.Unit, false);
        }

        if (left.Kind == GesConstantKind.Percentage && right.Kind == GesConstantKind.Percentage) return GesConstant.OfPercentage(leftNumber - rightNumber);

        if (right.Kind == GesConstantKind.Percentage && left.Unit.IsNumericUnit() && left.Unit.AcceptsPercentage()) return CreateNumber(leftNumber - leftNumber * rightNumber, left.Unit, false);

        return null;
    }

    private static GesConstant? FoldMultiply(GesConstant left, GesConstant right, double leftNumber, double rightNumber)
    {
        if (left.Kind == GesConstantKind.Integer && right.Kind == GesConstantKind.Integer)
        {
            // As the VM computes it: an exact product stays int64 with the product unit; only an overflow becomes binary64.
            if (ProductUnit(left.Unit, right.Unit) is not { } productUnit) return null;
            return GesNumber.MultiplyExact(left.Integer, right.Integer) is { } integerResult
                ? GesConstant.OfInteger(integerResult, productUnit)
                : GesConstant.OfFloat((double)left.Integer * right.Integer, productUnit);
        }

        if (left.Kind == GesConstantKind.Percentage && right.Kind == GesConstantKind.Percentage) return GesConstant.OfPercentage(leftNumber * rightNumber);

        if (left.Kind == GesConstantKind.Percentage) return right.Unit.AcceptsPercentage() ? CreateNumber(leftNumber * rightNumber, right.Unit, false) : null;

        if (right.Kind == GesConstantKind.Percentage) return left.Unit.AcceptsPercentage() ? CreateNumber(leftNumber * rightNumber, left.Unit, false) : null;

        if (ProductUnit(left.Unit, right.Unit) is { } unit) return CreateNumber(leftNumber * rightNumber, unit, false);

        return null;
    }

    // `as :Number`.
    private static GesConstant Cast(GesConstant value) => value.Kind switch
    {
        GesConstantKind.Integer => value,
        GesConstantKind.Text => Number(GesNumberLiteral.Read(value.Text, 0, value.Text.Length, false, true, false)),
        _ => GesConstant.OfFloat(value.Number, value.Kind == GesConstantKind.Float ? value.Unit : GesQuantityUnit.UnitNone)
    };

    // Nothing for a text that is no number.
    internal static GesConstant Number(in GesNumberLiteral number) => number.Kind switch
    {
        GesNumberLiteralKind.Integer => GesConstant.OfInteger(number.IntegerValue, number.Unit),
        GesNumberLiteralKind.Float => GesConstant.OfFloat(number.FloatValue, number.Unit),
        GesNumberLiteralKind.Percentage => GesConstant.OfPercentage(number.FloatValue),
        _ => GesConstant.Nothing
    };

    private static GesConstant Power(GesConstant value, GesConstant exponent)
    {
        if (exponent.Unit.IsNumericUnit()) return GesConstant.Nothing;
        var unit = GesQuantityUnit.UnitNone;
        if (value.Unit.IsNumericUnit())
        {
            // Quantity powers follow the unit derivations, for example `m` squared is `m²`; others are invalid.
            if (GesQuantityUnits.Power(value.Unit, exponent.Number) is not { } powered) return GesConstant.Nothing;
            unit = powered;
        }

        return GesConstant.OfFloat(GesNumber.Power(value.Number, exponent.Number), unit);
    }

    // Only a power of integers with an exactly representable result folds: the platform math library returns exactly
    // that value, so folding cannot differ from run-time evaluation. Every other power is an approximation.
    private static bool IsExactIntegerPower(GesConstant value, GesConstant exponent)
    {
        if (value.Kind != GesConstantKind.Integer || exponent.Kind != GesConstantKind.Integer || exponent.Integer < 0) return false;
        if (value.Integer is 0 or 1 or -1) return true;
        long result = 1;
        for (var step = 0L; step < exponent.Integer; step++)
        {
            if (GesNumber.MultiplyExact(result, value.Integer) is not { } product || product is > 1L << 53 or < -(1L << 53)) return false;
            result = product;
        }

        return true;
    }

    private static double? ReadFiniteNumber(GesConstant value)
    {
        switch (value.Kind)
        {
            case GesConstantKind.Integer:
            case GesConstantKind.Float:
            case GesConstantKind.Percentage: return double.IsFinite(value.Number) ? value.Number : null;
            case GesConstantKind.Boolean: return value.IsTrue ? 1d : 0d;
            default: return null;
        }
    }

    private static GesConstant CreateNumber(double number, GesQuantityUnit unit, bool preferInteger)
    {
        if (!double.IsFinite(number)) return GesConstant.Nothing;

        if (preferInteger &&
            GesNumber.CanRepresentAsInteger(number))
        {
            return GesConstant.OfInteger((long)number, unit);
        }

        return GesConstant.OfFloat(number, unit);
    }

    private static GesQuantityUnit? ProductUnit(GesQuantityUnit left, GesQuantityUnit right) => GesQuantityUnits.Product(left, right);

    private static GesQuantityUnit DivideResultUnit(GesQuantityUnit unit) => unit.IsNumericUnit() ? GesQuantityUnit.UnitNone : unit;
}
