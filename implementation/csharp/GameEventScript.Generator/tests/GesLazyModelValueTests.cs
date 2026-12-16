// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using ComputedModel = GameEventScript.Tests.Generator.Computed.Model;
using ScannerModel = GameEventScript.Tests.Generator.Scanner.Model;
using SensedModel = GameEventScript.Tests.Generator.Sensed.Model;

namespace GameEventScript.Tests.Generator;

// The generated ToGesValue() of a model record gives a lazy Record over a snapshot of the record (specs/Schemas.md#lazy-model-values)
// that equals the eager Record the generated values class builds: equal, with the same hash, text, JSON and map, read back as an
// equal record without a map, and unchanged by later changes of the model. A record whose computed field or kept field gives
// nothing gives the eager Record. Mirrors the Swift tests (GeneratedLazyModelValueTests).
[TestClass]
public sealed class GesLazyModelValueTests
{
    [TestMethod]
    public void ScannerModelsGiveTheirEagerRecordsLazily()
    {
        var resolver = new GesHandleStateBenchmarkTests.Resolver();
        for (var tick = 0; tick < 3; tick++)
        {
            resolver.Advance();
            AssertLazy(resolver.ScannerState.ToGesValue(), ScannerModel.__GesModelValues28d100524ec1ac72.Value(resolver.ScannerState, false), "ScannerState");
            AssertLazy(resolver.HeatState.ToGesValue(), ScannerModel.__GesModelValues28d100524ec1ac72.Value(resolver.HeatState, false), "HeatState");
            AssertLazy(resolver.PartDefinition.ToGesValue(), ScannerModel.__GesModelValues28d100524ec1ac72.Value(resolver.PartDefinition, false), "PartDefinition");
            AssertLazy(resolver.PartView.ToGesValue(), ScannerModel.__GesModelValues28d100524ec1ac72.Value(resolver.PartView, false), "PartView");
            var sweep = new ScannerModel.ScannerSweep(tick * 10, 30, new GesPoint(tick, 2));
            AssertLazy(sweep.ToGesValue(), ScannerModel.__GesModelValues28d100524ec1ac72.Value(sweep, false), "ScannerSweep");
            Assert.AreEqual(resolver.ScannerState, ScannerModel.ScannerState.FromGesValue(resolver.ScannerState.ToGesValue()));
            Assert.AreNotSame(resolver.ScannerState, ScannerModel.ScannerState.FromGesValue(resolver.ScannerState.ToGesValue()));
            Assert.AreEqual(resolver.PartView, ScannerModel.PartView.FromGesValue(resolver.PartView.ToGesValue()));
            Assert.AreEqual(resolver.HeatState, ScannerModel.HeatState.FromGesValue(resolver.HeatState.ToGesValue()));
        }
    }

    // The value is a snapshot taken by ToGesValue(): changing the model afterwards changes neither the value nor the record read
    // back from it.
    [TestMethod]
    public void TheValueIsASnapshotOfTheModel()
    {
        var resolver = new GesHandleStateBenchmarkTests.Resolver();
        resolver.Advance();
        var expected = ScannerModel.__GesModelValues28d100524ec1ac72.Value(resolver.ScannerState, false);
        var heat = ScannerModel.__GesModelValues28d100524ec1ac72.Value(resolver.HeatState, false);
        var value = resolver.ScannerState.ToGesValue();
        var heatValue = resolver.HeatState.ToGesValue();
        var before = ScannerModel.ScannerState.FromGesValue(value);
        resolver.Advance();
        resolver.PartView.Groups.Add("rear");
        Assert.AreEqual(expected, value);
        Assert.AreEqual(heat, heatValue);
        Assert.AreEqual(heat["margin"], heatValue["margin"]);
        Assert.AreEqual(before, ScannerModel.ScannerState.FromGesValue(value));
        Assert.AreNotEqual(resolver.ScannerState, ScannerModel.ScannerState.FromGesValue(value));
    }

    [TestMethod]
    public void SensedContactsGiveTheirEagerRecordsLazily()
    {
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            AssertLazy(contact.ToGesValue(), SensedModel.__GesModelValuesea1004d0a4a4b37b.Value(contact, false), "SensorContact");
            Assert.AreEqual(contact, SensedModel.SensorContact.FromGesValue(contact.ToGesValue()));
        }
    }

    // Computed fields are evaluated with the snapshot; a record with a computed field that gives nothing (an absent trim) gives
    // the eager Record, which keeps that field as a Nothing entry.
    [TestMethod]
    public void ComputedModelsGiveTheirEagerRecordsLazilyOrEagerly()
    {
        var random = new Random(23);
        var lazy = 0;
        var eager = 0;
        for (var index = 0; index < 40; index++)
        {
            var cells = new List<ComputedModel.Cell>();
            for (var cell = random.Next(0, 4); cell > 0; cell--) cells.Add(new ComputedModel.Cell(random.Next(0, 5000)));
            var trim = index % 3 == 0 ? (double?)null : random.Next(-20, 21) / 2.0;
            var reactor = new ComputedModel.Reactor(random.Next(0, 1_000_000), random.Next(0, 60_000) / 1000.0, random.Next(0, 51) / 100.0, trim, cells,
                random.Next(-1000, 1000), random.Next(0, 10_000) / 100.0, random.Next(0, 721) / 2.0, random.Next(0, 21) / 2.0);
            var value = reactor.ToGesValue();
            var expected = ComputedModel.__GesModelValues523e80aa57589bd3.Value(reactor, false);
            if (value.RecordSource is null)
            {
                Assert.AreEqual(expected, value);
                Assert.AreEqual(expected.ToString(), value.ToString());
                Assert.IsTrue(HoldsNothing(value), "an eager reactor keeps a computed Nothing entry");
                eager++;
            }
            else
            {
                AssertLazy(value, expected, "Reactor");
                lazy++;
            }

            Assert.AreEqual(reactor, ComputedModel.Reactor.FromGesValue(value));
            foreach (var cell in cells) AssertLazy(cell.ToGesValue(), ComputedModel.__GesModelValues523e80aa57589bd3.Value(cell, false), "Cell");
        }

        Assert.IsGreaterThan(0, lazy);
        Assert.IsGreaterThan(0, eager);
        ComputedModel.ProfileHandle?[] viewers = [null, new ComputedModel.ProfileHandle(1, 7), new ComputedModel.ProfileHandle(2, 3)];
        foreach (var viewer in viewers)
        {
            foreach (var team in new ComputedModel.Card.TeamTag?[] { null, ComputedModel.Card.TeamTag.Red, ComputedModel.Card.TeamTag.Boss })
            {
                var card = new ComputedModel.Card(ComputedModel.Card.KindTag.Boss, ComputedModel.Rank.Public, team, new ComputedModel.ProfileHandle(1), viewer, viewer is null);
                AssertLazy(card.ToGesValue(), ComputedModel.__GesModelValues523e80aa57589bd3.Value(card, false), "Card");
                Assert.AreEqual(card, ComputedModel.Card.FromGesValue(card.ToGesValue()));
                var tally = new ComputedModel.Tally(3, ComputedModel.Tally.KindTag.Boss, new ComputedModel.ProfileHandle(1), viewer);
                AssertLazy(tally.ToGesValue(), ComputedModel.__GesModelValues523e80aa57589bd3.Value(tally, false), "Tally");
            }
        }
    }

    private static bool HoldsNothing(GesValue value)
    {
        var map = value.AsMap()!;
        for (var index = 0; index < map.Length; index++)
            if (map.ValueAt(index).IsNothing) return true;
        return false;
    }

    // A lazy Record and the eager Record of the same record: one value in every whole-record use.
    internal static void AssertLazy(GesValue lazy, GesValue eager, string what)
    {
        Assert.IsNotNull(lazy.RecordSource, what);
        Assert.IsNull(eager.RecordSource, what);
        Assert.AreEqual(eager.Length, lazy.Length, what);
        Assert.AreEqual(eager.GetHashCode(), lazy.GetHashCode(), what);
        Assert.IsTrue(eager.Equals(lazy), what);
        Assert.AreEqual(eager.ToString(), lazy.ToString(), what);
        Assert.AreEqual(eager.ToJson(), lazy.ToJson(), what);
        Assert.AreEqual(eager.CustomTypeName, lazy.CustomTypeName, what);
        var eagerMap = eager.AsMap()!;
        var lazyMap = lazy.AsMap()!;
        Assert.AreEqual(eagerMap.Length, lazyMap.Length, what);
        for (var index = 0; index < eagerMap.Length; index++)
        {
            Assert.AreEqual(eagerMap.KeyAt(index), lazyMap.KeyAt(index), what);
            Assert.AreEqual(eagerMap.ValueAt(index), lazyMap.ValueAt(index), $"{what}.{eagerMap.KeyAt(index)}");
        }
    }
}
