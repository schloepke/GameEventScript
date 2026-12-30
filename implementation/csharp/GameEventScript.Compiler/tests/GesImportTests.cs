// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Tests.Native.Compiler;

// The Conformance suite compile.imports covers what imports bring and refuse; these tests cover what only the API shows: `Imported`,
// also after a failure, equal bytes with debug sections, replaced sets, and a clash with the external type catalog.
[TestClass]
public sealed class GesImportTests
{
    private const string World = """
        module engine.world
        schema :Team as { title: :Text }
        schema :UnitState as { name: :Text, team: :Team }
        projection :UnitDisplay of :UnitState as { name }
        handle @Unit of :UnitState with id :Number integer between 0 and 9
        schema :Report as { amount: :Number }
        """;

    private const string Damage = """
        module engine.damage
        message Hit(part: :Tag, _ damage: :Number)
        message Miss()
        message Fire(charge: :Tag)
        messages DamageEvents as (Hit, Miss)
        messages Orders(unit: :Number integer between 0 and 9) as (Fire)
        extension :engine.math { function near(a: :Number, b: :Number) → :Number }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("world.gess", World), new GesSchemaSource("damage.gess", Damage)]);

    // Scripts and schemas are enough: types, handle types, extensions and messages compile without a host or a registry.
    [TestMethod]
    public void ImportedDescribesWhatAllImportsBring()
    {
        var builder = new GesProgramBuilder().WithSchemas(Set).WithImports("inbound DamageEvents partial leading (drone)", ":engine.math");
        Assert.IsEmpty(builder.Imported.Schemas);
        builder.AddScript("""
            module main
            import @Unit from engine.world
            import outbound Orders, Miss
            on Hit(drone, part) { emit Miss() }
            on Go(unit as @Unit, report as :UnitDisplay) { emit Out(name: unit.name, near: :engine.math.near(a: 1, b: 2), other: report.name) }
            """, "main.ges");
        Assert.IsNotNull(builder.Compile());
        var imported = builder.Imported;
        CollectionAssert.AreEqual(new[] { "Team", "UnitState", "UnitDisplay" }, imported.Schemas.Select(schema => schema.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "Unit" }, imported.HandleTypes.Select(type => type.Name).ToArray());
        CollectionAssert.AreEqual(new[] { ":engine.math.near(a,b)" }, imported.Extensions.Select(extension => $":{extension.Namespace}.{extension.Name}({string.Join(",", extension.Reference.ArgumentLabels)})").ToArray());
        CollectionAssert.AreEqual(new[] { "Hit partial leading (drone)", "Miss partial leading (drone)" }, imported.Inbound.Select(message => message.ToString()).ToArray());
        CollectionAssert.AreEqual(new[] { "drone", "part", "_" }, imported.Inbound[0].Signature.Parameters.ToArray());
        Assert.IsTrue(imported.Inbound[0].IsPartial);
        CollectionAssert.AreEqual(new[] { "drone" }, imported.Inbound[0].Leading.ToArray());
        CollectionAssert.AreEquivalent(new[] { "Miss", "Orders" }, imported.Outbound.Select(message => message.Schema.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "unit", "message" }, imported.Outbound.Single(message => message.Schema.Name == "Orders").Signature.Parameters.ToArray());
        Assert.IsFalse(imported.Outbound[0].IsPartial);
    }

    // An editor still learns what the valid imports bring, those of a source that fails to parse included.
    [TestMethod]
    public void ImportedRemainsAfterAFailure()
    {
        var builder = new GesProgramBuilder().WithSchemas(Set).WithImports("inbound Hit").AddScript("import :Report, :Nowhere\non Go { emit }\n", "broken.ges");
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile());
        Assert.AreEqual(GesDiagnosticPhase.Parse, error.Diagnostics[0].Phase);
        CollectionAssert.AreEqual(new[] { "Report" }, builder.Imported.Schemas.Select(schema => schema.Name).ToArray());
        Assert.HasCount(1, builder.Imported.Inbound);
    }

    // A handle type given directly, imported by the host or by the source compiles to the same bytes, debug sections included
    // between the first two.
    [TestMethod]
    public void EveryRouteGivesTheSameBytes()
    {
        const string body = "on Go(unit as @Unit) { emit Out(name: unit.name, title: unit.team.title, view: unit as :UnitDisplay) }\n";
        var given = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes).AddScript(body, "main.ges").Compile();
        var standard = new GesProgramBuilder().WithSchemas(Set).WithImports("engine.damage", "@Unit", "inbound Hit", ":Report").AddScript(body, "main.ges").Compile();
        CollectionAssert.AreEqual(given.Encode(), standard.Encode());
        var plain = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes).WithDebugInfo(GesDebugInfoOptions.None).AddScript(body, "main.ges").Compile();
        var written = new GesProgramBuilder().WithSchemas(Set).WithDebugInfo(GesDebugInfoOptions.None).AddScript("import engine.world\nimport outbound Miss\n" + body, "main.ges").Compile();
        CollectionAssert.AreEqual(plain.Encode(), written.Encode());
    }

    // The builder has one set; a later one replaces it together with what is open.
    [TestMethod]
    public void ALaterSetReplacesTheFirst()
    {
        var builder = new GesProgramBuilder().WithSchemas(Set, open: []).AddScript("import :Report\n", "main.ges");
        Assert.AreEqual(GesDiagnosticCodes.ValidateImportNotOpen, Assert.ThrowsExactly<GesCompileException>(() => builder.Compile()).Diagnostics.Single().Code);
        Assert.IsNotNull(builder.WithSchemas(Set).Compile());
        builder.WithSchemas(GesSchemaSet.Parse("schema :Other as { a: :Number }"));
        Assert.AreEqual(GesDiagnosticCodes.ValidateUnknownImport, Assert.ThrowsExactly<GesCompileException>(() => builder.Compile()).Diagnostics.Single().Code);
        Assert.IsEmpty(builder.Imported.Schemas);
    }

    // The import that brings a type is what clashes with the catalog, a standard import at its place in the list.
    [TestMethod]
    public void ACatalogTypeClashesAtTheImport()
    {
        var catalog = new GesDeclaredExternalTypeCatalog([new GesExternalTypeDefinition("Report", [new GesExternalTypeFieldDefinition("x", "Number")], [])]);
        var written = Assert.ThrowsExactly<GesCompileException>(() => new GesProgramBuilder().WithSchemas(Set).WithExternalTypeCatalog(catalog)
            .AddScript("module main\nimport :Team, :Report\n", "main.ges").Compile()).Diagnostics.Single();
        Assert.AreEqual(GesDiagnosticCodes.ValidateDuplicateType, written.Code);
        Assert.AreEqual("main.ges(2,15)", $"{written.SourceLocation?.SourceName}({written.SourceLocation?.Line},{written.SourceLocation?.Column})");
        var standard = Assert.ThrowsExactly<GesCompileException>(() => new GesProgramBuilder().WithSchemas(Set).WithImports(":Team", ":Report").WithExternalTypeCatalog(catalog)
            .AddScript("module main\n", "main.ges").Compile()).Diagnostics.Single();
        Assert.AreEqual("imports(2,1)", $"{standard.SourceLocation?.SourceName}({standard.SourceLocation?.Line},{standard.SourceLocation?.Column})");
    }

    // An imported handle type takes its access mark from the same type given directly.
    [TestMethod]
    public void AGivenHandleTypeKeepsItsMarkBesideAnImport()
    {
        var builder = new GesProgramBuilder().WithSchemas(Set).WithHandleTypes(Set.HandleTypes, GesHandleAccess.ReadOnly)
            .AddScript("import @Unit\non Go(unit as @Unit) { transaction { set unit.name to 'x' } }\n", "main.ges");
        var marked = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile()).Diagnostics;
        var direct = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes, GesHandleAccess.ReadOnly).AddScript("\non Go(unit as @Unit) { transaction { set unit.name to 'x' } }\n", "main.ges");
        CollectionAssert.AreEqual(Assert.ThrowsExactly<GesCompileException>(() => direct.Compile()).Diagnostics.Select(item => item.Code).ToArray(), marked.Select(item => item.Code).ToArray());
        Assert.HasCount(1, builder.Imported.HandleTypes);
    }

    [TestMethod]
    public void TheListsRejectMissingTexts()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => new GesProgramBuilder().WithSchemas(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => new GesProgramBuilder().WithImports(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => new GesProgramBuilder().WithImports(":A", null!));
        Assert.ThrowsExactly<ArgumentException>(() => new GesProgramBuilder().WithSchemas(Set, open: ["\ud800"]));
    }
}
