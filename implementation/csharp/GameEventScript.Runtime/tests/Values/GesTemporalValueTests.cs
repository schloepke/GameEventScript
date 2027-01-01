// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Values;

// The C# value types of the date and time values: their .NET interop, exceptions and the GesValue factories, which the
// value-based corpus cannot observe.
[TestClass]
public sealed class GesTemporalValueTests
{
    [TestMethod]
    public void DayNumbersMatchDateOnlyAcrossTheRange()
    {
        foreach (var text in new[] { "0001-01-01", "1969-12-31", "1970-01-01", "2024-02-29", "2026-12-16", "9999-12-31" })
        {
            var date = GesDate.Parse(text)!.Value;
            Assert.AreEqual(DateOnly.Parse(text, System.Globalization.CultureInfo.InvariantCulture).DayNumber, date.DayNumber);
            Assert.AreEqual(date, GesDate.FromDayNumber(date.DayNumber));
            Assert.AreEqual(text, date.ToString());
        }
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GesDate.FromDayNumber(-1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesDate(2026, 2, 29));
    }

    [TestMethod]
    public void TimeSpansConvertOnlyExactWholeMilliseconds()
    {
        Assert.AreEqual(TimeSpan.FromMinutes(90), GesDuration.Parse("PT1H30M")!.Value.ToTimeSpan());
        Assert.AreEqual(new GesDuration(0, 0, 1500), GesDuration.FromTimeSpan(TimeSpan.FromSeconds(1.5)));
        Assert.AreEqual(TimeSpan.FromHours(17.5), new GesTime(17, 30).ToTimeSpan());
        Assert.ThrowsExactly<InvalidOperationException>(() => GesDuration.Parse("P1D")!.Value.ToTimeSpan());
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GesDuration.FromTimeSpan(TimeSpan.FromTicks(1)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesDuration(1, -1, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesDuration(long.MinValue, 0, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesDuration(0, long.MinValue, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesDuration(0, 0, long.MinValue));
    }

    [TestMethod]
    public void DurationsCompareOnlyWithOneNonzeroPart()
    {
        var month = GesDuration.Parse("P1M")!.Value;
        Assert.AreEqual(-1, month.Compare(GesDuration.Parse("P2M")!.Value));
        Assert.IsNull(month.Compare(GesDuration.Parse("P30D")!.Value));
        Assert.AreEqual(1, month.Compare(default));
        Assert.AreNotEqual(GesDuration.Parse("P1D"), GesDuration.Parse("PT24H"));
        Assert.AreEqual(GesDuration.Parse("P1Y"), GesDuration.Parse("P12M"));
    }

    [TestMethod]
    public void ValuesRoundTripTheirTypes()
    {
        var instant = GesInstant.Parse("2026-12-16T10:30+01:00")!.Value;
        var values = new[]
        {
            GesValue.GesInstant(instant),
            GesValue.GesDateTime(GesDateTime.Parse("2026-12-16T10:30")!.Value),
            GesValue.GesDate(new GesDate(2026, 12, 16)),
            GesValue.GesTime(new GesTime(9, 0)),
            GesValue.GesYearWeek(new GesYearWeek(2026, 53)),
            GesValue.GesYearMonth(new GesYearMonth(2026, 5)),
            GesValue.GesDuration(GesDuration.Parse("-P1Y2M3DT4H")!.Value),
        };
        Assert.AreEqual(instant, values[0].AsInstant());
        Assert.AreEqual(":Instant(\"2026-12-16T09:30Z\")", values[0].ToString());
        Assert.AreEqual(GesDuration.Parse("-P14M3DT4H"), values[6].AsDuration());
        Assert.IsNull(values[2].AsTime());
        foreach (var value in values)
        {
            Assert.AreEqual(value, GesValue.ParseLiteralStrict(value.ToString()));
            Assert.AreEqual(value.GetHashCode(), GesValue.ParseLiteralStrict(value.ToString()).GetHashCode());
        }
    }

    [TestMethod]
    public void ArithmeticGivesNullForNothing()
    {
        var january = new GesDate(2026, 1, 31);
        Assert.AreEqual(new GesDate(2026, 2, 28), january.Add(GesDuration.Parse("P1M")!.Value));
        Assert.IsNull(january.Add(GesDuration.Parse("PT1H")!.Value));
        Assert.IsNull(GesInstant.FromEpochMilliseconds(0).Add(GesDuration.Parse("P1D")!.Value));
        Assert.AreEqual(GesDuration.Parse("P349D"), new GesDate(2026, 12, 16).Subtract(new GesDate(2026, 1, 1)));
        Assert.AreEqual(GesInstant.Parse("2026-12-16T09:00Z"), GesDateTime.Parse("2026-12-16T10:00")!.Value.AtOffset(60));
        Assert.IsNull(GesDateTime.Parse("0001-01-01T00:30")!.Value.AtOffset(60));
    }
}
