// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Values;

// The validator judges constant dates, times and numbers without the runtime, so its values have to be those of the runtime.
[TestClass]
public sealed class GesConstantAgreementTests
{
    private static readonly string[] Types = ["instant", "dateTime", "date", "time", "yearWeek", "yearMonth", "duration"];
    private static readonly string[] Labels = ["_", "_", "_", "year", "month", "day", "hour", "minute", "second", "millisecond", "offset", "epochMilliseconds", "weekYear", "week", "years", "months", "weeks", "days", "hours", "minutes", "seconds", "milliseconds"];

    private static readonly string[] Texts =
    [
        "2026-12-16", "2024-02-29", "2026-02-29", "0001-01-01", "9999-12-31", "13:45", "13:45:10.250", "24:00", "2026-12-16T13:45", "2026-12-16T13:45:10Z", "2026-12-16T13:45+02:00", "2026-W53", "2025-W53", "2026-12",
        "P1M", "P1Y2M3DT4H", "-PT30M", "PT0.5S", "+02:00", "-23:59", "+24:00", "Z", "", "12", "3.5m", "1,000", "5%", "-7", "1e400", "x"
    ];

    private static readonly long[] Integers = [0, 1, -1, 2, 5, 12, 13, 23, 24, 29, 31, 52, 53, 59, 60, 366, 999, 1000, 2024, 2026, 9999, 10000, 86400, -86400, 1_700_000_000_000, long.MaxValue, -long.MaxValue];
    private static readonly double[] Floats = [0.5, -0.5, 12.0, 2026.0, 59.9995, 0.0004, 1e18, 1e300, double.PositiveInfinity, 3600.25];
    private static readonly GesQuantityUnit[] Units = [GesQuantityUnit.UnitNone, GesQuantityUnit.UnitNone, GesQuantityUnit.UnitSecond, GesQuantityUnit.UnitSecond, GesQuantityUnit.UnitMeter];

    [TestMethod]
    public void ConstantsHaveTheValuesOfTheRuntime()
    {
        var random = new Random(4711);
        var values = new Dictionary<GesConstantKind, int>();
        for (var index = 0; index < 300_000; index++)
        {
            var (expression, expected) = Draw(random, 2);
            var found = GesTemporalConstants.Evaluate(expression) ?? GesConstantFolding.Evaluate(expression);
            Assert.IsNotNull(found, expression.ToString());
            AssertEqual(expected, found.Value, expression);
            values[found.Value.Kind] = values.GetValueOrDefault(found.Value.Kind) + 1;
            Assert.AreEqual(GesTemporalOperations.Offset(in expected), GesTemporalConstants.Offset(found.Value), expression.ToString());
            var number = new GesTypeCastExpressionNode(expression, "number");
            if (GesConstantFolding.Evaluate(number) is { } cast) AssertEqual(GesNumberOperations.Cast(in expected), cast, number);
            var (exponent, power) = Literal(random);
            var raised = new GesBinaryExpressionNode(expression, GesBinaryOperator.Power, exponent);
            if (expected.Kind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float && power.Kind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float && GesConstantFolding.Evaluate(raised) is { } folded)
                AssertEqual(GesNumberOperations.Power(in expected, in power), folded, raised);
        }

        foreach (var kind in Enum.GetValues<GesConstantKind>())
            if (kind is not (GesConstantKind.Boolean or GesConstantKind.Tag or GesConstantKind.List or GesConstantKind.Map)) Assert.IsGreaterThan(200, values.GetValueOrDefault(kind), kind.ToString());
    }

    private static (GesExpressionNode Expression, GesValue Value) Draw(Random random, int depth)
    {
        if (depth == 0 || random.Next(4) == 0) return Literal(random);
        var type = Types[random.Next(Types.Length)];
        if (random.Next(3) == 0)
        {
            var (source, value) = Draw(random, depth - 1);
            return (new GesTypeCastExpressionNode(source, type), GesTemporalOperations.Cast(in value, GesDataConstruction.TemporalKind(type)!.Value));
        }

        // Most random label lists fit no form, so every second one is a usual one.
        var labels = random.Next(2) == 0 ? Enumerable.Range(0, random.Next(5)).Select(_ => Labels[random.Next(Labels.Length)]).ToArray() : Usual(type, random);
        var arguments = new GesArgumentNode[labels.Length];
        var values = new GesValue[labels.Length];
        for (var index = 0; index < labels.Length; index++)
        {
            var (argument, value) = labels[index] is "_" or "offset" ? Draw(random, depth - 1) : Literal(random);
            if (labels.Length > 1 && labels[index] is not "offset" && random.Next(8) != 0 && type is not ("instant" or "dateTime") | labels.Length > 2)
            {
                var part = labels[index] is "year" or "weekYear" || index == 0 && type is not ("time" or "duration") ? random.Next(1, 9999) : random.Next(0, 32);
                (argument, value) = (new GesIntegerLiteralExpressionNode(part), GesValue.GesInteger(part));
            }

            arguments[index] = new GesArgumentNode(labels[index] == "_" ? null : labels[index], argument);
            values[index] = value;
        }

        return (new GesTypeConstructorExpressionNode(type, new GesArgumentListNode(arguments)), GesDataConstruction.Create(type, labels, values, null, null));
    }

    private static string[] Usual(string type, Random random)
    {
        string[][] forms = type switch
        {
            "instant" => [["_", "offset"], ["_", "_", "offset"], ["epochMilliseconds"]],
            "dateTime" => [["_", "_"], ["_", "offset"], ["_", "_", "_", "_", "_"], ["year", "month", "day", "hour", "minute", "second", "millisecond"]],
            "date" => [["_", "_", "_"], ["year", "month", "day"], ["_", "offset"]],
            "time" => [["_", "_"], ["hour", "minute", "second"], ["_", "_", "_", "_"], ["_", "offset"]],
            "yearWeek" => [["_", "_"], ["weekYear", "week"]],
            "yearMonth" => [["_", "_"], ["year", "month"]],
            _ => [["months", "days"], ["hours", "minutes", "seconds"], ["years"], ["weeks", "milliseconds"], []]
        };
        return forms[random.Next(forms.Length)];
    }

    private static (GesExpressionNode Expression, GesValue Value) Literal(Random random)
    {
        var unit = Units[random.Next(Units.Length)];
        switch (random.Next(7))
        {
            case 0: return (new GesNothingLiteralExpressionNode(), default);
            case 1:
            {
                var ratio = Floats[random.Next(Floats.Length - 2)];
                return (new GesPercentageLiteralExpressionNode(ratio), GesValue.GesPercentage(ratio));
            }
            case 2 or 3:
            {
                var text = Texts[random.Next(Texts.Length)];
                return (new GesTextLiteralExpressionNode(text), GesValue.GesText(text));
            }
            case 4:
            {
                var number = Floats[random.Next(Floats.Length)];
                return (unit == GesQuantityUnit.UnitNone ? new GesFloatLiteralExpressionNode(number) : new GesUnitFloatLiteralExpressionNode(number, unit.ToTypeName()), GesValue.GesFloat(number, unit));
            }
            default:
            {
                var number = Integers[random.Next(Integers.Length)];
                return (unit == GesQuantityUnit.UnitNone ? new GesIntegerLiteralExpressionNode(number) : new GesUnitIntegerLiteralExpressionNode(number, unit.ToTypeName()), GesValue.GesInteger(number, unit));
            }
        }
    }

    private static void AssertEqual(GesValue expected, GesConstant found, GesExpressionNode expression)
    {
        Assert.AreEqual(expected.Kind.ToString(), found.Kind.ToString(), expression.ToString());
        Assert.AreEqual(expected.Unit, found.Unit, expression.ToString());
        if (expected.Kind is GesBytecodeTypeKind.Float or GesBytecodeTypeKind.Percentage) Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.AsNumber()), BitConverter.DoubleToInt64Bits(found.Number), expression.ToString());
        else if (expected.Kind == GesBytecodeTypeKind.Text) Assert.AreEqual(expected.TextValue, found.Text);
        else if (expected.Kind != GesBytecodeTypeKind.Nothing) Assert.AreEqual(expected.IntegerValue, found.Integer, expression.ToString());
        if (expected.Kind == GesBytecodeTypeKind.Duration) Assert.AreEqual((expected.DurationMonths, expected.DurationDays), found.Calendar, expression.ToString());
    }
}
