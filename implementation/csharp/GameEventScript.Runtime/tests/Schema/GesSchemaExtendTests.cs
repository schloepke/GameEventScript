// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using GameEventScript.Api;

namespace GameEventScript.Tests.Native.Schema;

/// <summary>Checks sets built on another set, which the corpus, whose cases read all sources at once, does not reach.</summary>
[TestClass]
public sealed class GesSchemaExtendTests
{
    private const string Contract = """
        constant $slots be 4
        shared constant $top be 100
        parameter width: :Quantity(m)

        schema :Heat as { limit: :Number integer between 0 and $top }
        schema :Unit as { name: :Text max 16, heat: :Heat optional, x: :Quantity(m) between 0m and width step 1cm, slot: :Number integer between 0 and $slots }
        handle @Unit of :Unit with id :Text max 16 versioned by revision
        wire message Move(unit: @Unit)
        network :Game as {
          server owns @Unit
          client sends Move reliable
        }
        """;

    // Refers to the contract and adds what a set lists beside a handle type: an attached type, a keyed type and a lease type.
    private const string Repair = """
        schema :RepairKit as { charges: :Number integer between 0 and 9, heat: :Heat, wear: :Number integer between 0 and $top }
        handle @RepairKit of :RepairKit attached to @Unit
        handle @RepairLog of :RepairKit keyed by @Unit on remove cascade
        handle @RepairLease of :RepairKit leases @Unit idle 60s
        """;

    private static GesSchemaSet Base() => GesSchemaSet.Parse(new GesSchemaSource("contract.gess", Contract));

    private static string[] Names(GesSchemaSet set) => set.Schemas.Select(schema => schema.Name).Concat(set.HandleTypes.Select(type => "@" + type.Name)).ToArray();

    private static GesSchemaException Failure(GesSchemaSet set, params GesSchemaSource[] sources)
        => Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaSet.Extend(set, sources));

    private static string Place(GesSchemaException error) => $"{error.SourceName}({error.Line},{error.Column}) {error.Code}";

    [TestMethod]
    public void TheResultIsTheSetOfAllSources()
    {
        var set = Base();
        var before = Names(set);
        var extended = GesSchemaSet.Extend(set, new GesSchemaSource("repair.gess", Repair));
        var whole = GesSchemaSet.Parse(new GesSchemaSource("contract.gess", Contract), new GesSchemaSource("repair.gess", Repair));
        CollectionAssert.AreEqual(Names(whole), Names(extended));
        foreach (var schema in whole.Schemas) Assert.AreEqual(schema.Hash, extended.Schema(schema.Name).Hash, schema.Name);
        foreach (var type in whole.HandleTypes) Assert.AreEqual(type.LinkHash, extended.HandleType(type.Name).LinkHash, type.Name);
        extended.CheckDocument(":Schema(:RepairKit)\ncharges: 2\nheat: [limit: 5]\nwear: 3");

        CollectionAssert.AreEqual(before, Names(set));
        Assert.AreEqual("schema.unknownName", Assert.ThrowsExactly<GesSchemaException>(() => set.Schema("RepairKit")).Code);
        Assert.AreNotSame(set.Schema("Unit"), extended.Schema("Unit"));
    }

    [TestMethod]
    public void TheHashesOfTheBaseStay()
    {
        var set = Base();
        var extended = GesSchemaSet.Extend(set, new GesSchemaSource("repair.gess", Repair));
        foreach (var schema in set.Schemas)
        {
            Assert.AreEqual(schema.Hash, extended.Schema(schema.Name).Hash, schema.Name);
            Assert.AreEqual(schema.CanonicalForm, extended.Schema(schema.Name).CanonicalForm, schema.Name);
        }

        Assert.AreEqual(set.HandleType("Unit").Hash, extended.HandleType("Unit").Hash);
        Assert.AreEqual(set.HandleType("Unit").LinkHash, extended.HandleType("Unit").LinkHash);
        var parameters = new GesSchemaParameters().With("width", "50m");
        Assert.AreEqual(set.Network("Game").Bind(parameters).Hash, extended.Network("Game").Bind(parameters).Hash);
        Assert.AreEqual(set.Schema("Unit").Bind(parameters).BindingHash, extended.Schema("Unit").Bind(parameters).BindingHash);

        // A projection is part of what a Program can read of the type, so it alone changes the link hash.
        var projected = GesSchemaSet.Extend(set, new GesSchemaSource("card.gess", "projection :UnitCard of :Unit as { name }"));
        Assert.AreEqual(set.HandleType("Unit").Hash, projected.HandleType("Unit").Hash);
        Assert.AreEqual(set.Network("Game").Bind(parameters).Hash, projected.Network("Game").Bind(parameters).Hash);
        Assert.AreNotEqual(set.HandleType("Unit").LinkHash, projected.HandleType("Unit").LinkHash);
    }

    [TestMethod]
    public void AResultExtendsAgainAndNothingMoreGivesTheSameDeclarations()
    {
        var set = Base();
        CollectionAssert.AreEqual(Names(set), Names(GesSchemaSet.Extend(set)));
        var twice = GesSchemaSet.Extend(GesSchemaSet.Extend(set, new GesSchemaSource("repair.gess", Repair)), new GesSchemaSource("depot.gess", "schema :Depot as { kit: :RepairKit, unit: :Unit }"));
        CollectionAssert.AreEqual(new[] { "Heat", "Unit", "Move", "RepairKit", "Depot", "@Unit", "@RepairKit", "@RepairLog", "@RepairLease" }, Names(twice));
        Assert.ThrowsExactly<ArgumentNullException>(() => GesSchemaSet.Extend(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => GesSchemaSet.Extend(set, null!));
    }

    [TestMethod]
    public void ErrorsStandWhereReadingAllSourcesPutsThem()
    {
        var set = Base();
        var good = new GesSchemaSource("good.gess", "schema :Good as { active: :Boolean }");
        Assert.AreEqual("bad.gess(2,1) schema.duplicateName", Place(Failure(set, good, new GesSchemaSource("bad.gess", "\nschema :Unit as { active: :Boolean }"))));
        Assert.AreEqual("bad.gess(1,23) schema.unknownName", Place(Failure(set, good, new GesSchemaSource("bad.gess", "schema :Bad as { kit: :Missing }"))));
        // Every source is read before names are compared.
        Assert.AreEqual("schema.syntax", Failure(set, new GesSchemaSource("twice.gess", "schema :Unit as { active: :Boolean }"), new GesSchemaSource("bad.gess", "schema")).Code);

        // A file constant of the base meets a further shared one: the error stands at the file constant.
        var constant = Failure(set, new GesSchemaSource("shared.gess", "\nshared constant $slots be 8"));
        Assert.AreEqual("contract.gess(1,1) schema.duplicateName", Place(constant));
        Assert.AreEqual("shared.gess", constant.Other!.SourceName);
        Assert.AreEqual(2, constant.Other.Line);
        // A private constant of the base stays private and its name free.
        Assert.AreEqual("schema.unknownName", Failure(set, new GesSchemaSource("slots.gess", "schema :Slots as { last: :Number integer between 0 and $slots }")).Code);
        GesSchemaSet.Extend(set, new GesSchemaSource("slots.gess", "constant $slots be 9\nschema :Slots as { last: :Number integer between 0 and $slots }"));
    }

    [TestMethod]
    public void SourcesOfOneNameCountAsOneFileForHeaders()
    {
        const string document = ":Schema('one.gess')\nactive: true";
        var set = GesSchemaSet.Parse(new GesSchemaSource("one.gess", "schema :One as { active: :Boolean }"));
        GesSchemaSet.Extend(set, new GesSchemaSource("two.gess", "schema :Two as { one: :One }")).CheckDocument(document);
        var both = GesSchemaSet.Extend(set, new GesSchemaSource("one.gess", "schema :Two as { off: :Boolean }"));
        Assert.AreEqual("schema.unknownName", Assert.ThrowsExactly<GesSchemaException>(() => both.CheckDocument(document)).Code);
        both.CheckDocument(":Schema(:One)\nactive: true");
    }

    [TestMethod]
    public void OnlyTheBuiltinSourcesMayTakeReservedNames()
    {
        var builtin = GesSchemaSet.ParseBuiltin(new GesSchemaSource("GesThing.gess", "schema :GesThing as { active: :Boolean }"));
        var extended = GesSchemaSet.Extend(builtin, new GesSchemaSource("own.gess", "schema :Own as { thing: :GesThing }"));
        CollectionAssert.AreEqual(new[] { "GesThing", "Own" }, Names(extended));
        Assert.IsTrue(extended.Builtin);
        var reserved = new GesSchemaSource("other.gess", "schema :GesOther as { active: :Boolean }");
        foreach (var set in new[] { builtin, extended, GesSchemaSet.Extend(builtin), Base() })
            Assert.AreEqual("other.gess(1,1) schema.reservedName", Place(Failure(set, reserved)));
    }
}
