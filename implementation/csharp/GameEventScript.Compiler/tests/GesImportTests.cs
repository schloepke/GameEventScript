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

    // Conformance compares codes and places only. Each step that finds the closest declaration, with its text.
    [TestMethod]
    public void WarningsNameTheClosestDeclaration()
    {
        var warnings = Warnings(["inbound Hit partial leading (drone)", "outbound Fire, Orders", ":engine.math"], """
            module main
            on Hit(part, damage) { emit Hit(part: #a) }
            on Hot() { emit Fire() }
            on Miss(x) { emit Orders(unit: 1, message: Fire(charge: #a)) }
            on Go(value) { emit Orders(units: 1) }
            on Hit as message { emit Miss() }
            on Far as message { emit Go(value: :engine.math.near(a: 1)) }
            on initialization { emit Go(value: [:engine.maths.near(a: 1, b: 2), :other.near(a: 1), :other.nope()]) }
            """);
        CollectionAssert.AreEqual(new[]
        {
            "(2,1) No message reaches the handler Hit(part, damage). The closest is Hit(drone, part, _).",
            "(3,1) No message reaches the handler Hot(). The closest is Hit(drone, part, _).",
            "(3,17) Nothing takes the message Fire(). The closest is Fire(charge).",
            "(4,1) No message reaches the handler Miss(x). engine.damage declares Miss, but it is not imported inbound.",
            "(5,21) Nothing takes the message Orders(units). The closest is Orders(unit, message).",
            "(6,26) Nothing takes the message Miss(). The closest is Miss(x).",
            "(7,1) No message reaches the handler Far. The closest is Hit(drone, part, _).",
            "(7,36) No declaration has the extension :engine.math.near(a). The closest is :engine.math.near(a, b).",
            "(8,37) No declaration has the extension :engine.maths.near(a, b). The closest is :engine.math.near(a, b).",
            "(8,69) No declaration has the extension :other.near(a). The closest is :engine.math.near(a, b).",
            "(8,88) No declaration has the extension :other.nope()."
        }, warnings);
    }

    // What the host does not open is never named, not even as the closest one; what is open but not imported is.
    [TestMethod]
    public void WarningsNameNothingClosed()
    {
        const string source = """
            module main
            import inbound Miss
            import outbound Miss
            import :engine.math
            on Hit(part) { }
            on Hot(part) { emit Fire(charge: #a) }
            """;
        string[] texts = ["(5,1) No message reaches the handler Hit(part).", "(6,1) No message reaches the handler Hot(part).", "(6,21) Nothing takes the message Fire(charge)."];
        Assert.AreEqual(string.Join("\n", texts[0] + " The closest is Miss().", texts[1], texts[2] + " The closest is Miss()."), string.Join("\n", Warnings([], source, open: ["inbound Miss", "outbound Miss", ":engine.math"])));
        Assert.AreEqual(string.Join("\n", new[]
        {
            texts[0] + " engine.damage declares Hit, but it is not imported inbound.", texts[1], texts[2] + " engine.damage declares Fire, but it is not imported outbound."
        }), string.Join("\n", Warnings([], source, open: ["inbound DamageEvents", "outbound DamageEvents, Fire", ":engine.math"])));
    }

    // The standard libraries need no declaration, and an error leaves no warning of an import.
    [TestMethod]
    public void WarningsKnowTheStandardLibraries()
    {
        var catalog = GesHostLibrary.Catalog(GesGeometryLibrary.Catalog());
        const string source = "on Go(a) { emit Out(all: [:host.now(), :geometry.area(a), :geometry.area(a, by: 1)]) }\n";
        CollectionAssert.AreEqual(new[] { "(1,59) No declaration has the extension :geometry.area(_, by). The closest is :geometry.area(_)." }, Warnings([":engine.math"], source, catalog));
        Assert.HasCount(0, Warnings([], source, catalog));
        var plain = Warnings([":engine.math"], source.Replace(":host.now(), ", ""));
        CollectionAssert.AreEqual(new[] { "(1,27) No declaration has the extension :geometry.area(_).", "(1,46) No declaration has the extension :geometry.area(_, by)." }, plain);
        var failed = new GesProgramBuilder().WithSchemas(Set).WithImports("inbound Hit").AddScript("on Never { emit Out(value: missing) }\n", "main.ges");
        Assert.ThrowsExactly<GesCompileException>(() => failed.Compile());
        Assert.HasCount(0, failed.Warnings);
    }

    private static string[] Warnings(string[] imports, string source, IGesExternalTypeCatalog? catalog = null, string[]? open = null)
    {
        var builder = new GesProgramBuilder().WithSchemas(Set, open).WithImports(imports).AddScript(source, "main.ges");
        if (catalog is not null) builder.WithExternalTypeCatalog(catalog);
        builder.Compile();
        return builder.Warnings.Select(warning => $"({warning.SourceLocation?.Line},{warning.SourceLocation?.Column}) {warning.Message}").ToArray();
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
