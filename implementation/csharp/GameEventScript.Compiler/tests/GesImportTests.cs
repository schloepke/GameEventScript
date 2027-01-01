// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Tests.Native.Compiler;

// The Conformance suite compile.imports covers what imports bring and refuse; these tests cover what only the API shows: the imports of a validation,
// also after a failure, equal bytes with debug sections, replaced sets, and a clash with a type of GES.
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
        builder.AddScript("""
            module main
            import @Unit from engine.world
            import outbound Orders, Miss
            import outbound Fire by name
            on Hit(drone, part) { emit Miss() }
            on Go(unit as @Unit, report as :UnitDisplay) { emit Out(name: unit.name, near: :engine.math.near(a: 1, b: 2), other: report.name) }
            """, "main.ges");
        var imported = builder.Validate().Imports;
        CollectionAssert.AreEqual(new[] { "Team", "UnitState", "UnitDisplay" }, imported.Schemas.Select(schema => schema.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "Unit" }, imported.HandleTypes.Select(type => type.Name).ToArray());
        CollectionAssert.AreEqual(new[] { ":engine.math.near(a,b)" }, imported.Extensions.Select(extension => $":{extension.Namespace}.{extension.Name}({string.Join(",", extension.Reference.ArgumentLabels)})").ToArray());
        CollectionAssert.AreEqual(new[] { "Hit partial leading (drone)", "Miss partial leading (drone)" }, imported.Inbound.Select(message => message.ToString()).ToArray());
        CollectionAssert.AreEqual(new[] { "drone", "part", "_" }, imported.Inbound[0].Signature.Parameters.ToArray());
        Assert.IsTrue(imported.Inbound[0].IsPartial);
        CollectionAssert.AreEqual(new[] { "drone" }, imported.Inbound[0].Leading.ToArray());
        CollectionAssert.AreEquivalent(new[] { "Miss", "Orders", "Fire by name" }, imported.Outbound.Select(message => message.ToString()).ToArray());
        CollectionAssert.AreEqual(new[] { "Fire" }, imported.Outbound.Where(message => message.IsByName).Select(message => message.Schema.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "unit", "message" }, imported.Outbound.Single(message => message.Schema.Name == "Orders").Signature.Parameters.ToArray());
        Assert.IsFalse(imported.Outbound[0].IsPartial);
    }

    private const string Sets = """
        module engine.scripts
        imports Common { @Unit from engine.world }
        imports Drones {
          Common
          :engine.math
          inbound DamageEvents partial leading (drone)
          open outbound Orders
        }
        imports Hidden { engine.world }
        """;

    // A set of imports gives the same Program, debug sections included, and the same description as its entries written out, also from a
    // source that builds on another set.
    [TestMethod]
    public void ASetOfImportsGivesTheBytesOfItsEntries()
    {
        const string source = """
            module main
            import outbound Orders
            on Hit(drone, part) { emit Orders(unit: 1, message: Fire(charge: #high)) }
            on Go(unit as @Unit) { emit Out(name: (unit as :UnitDisplay).name, near: :engine.math.near(a: 1, b: 2)) }
            """;
        var extended = GesSchemaSet.Extend(Set, new GesSchemaSource("scripts.gess", Sets));
        CollectionAssert.AreEqual(new[] { "Common", "Drones", "Hidden" }, extended.ImportSets.Select(set => set.Name).ToArray());
        Assert.IsEmpty(Set.ImportSets);
        CollectionAssert.AreEqual(Set.Schemas.Select(schema => schema.Hash).ToArray(), extended.Schemas.Select(schema => schema.Hash).ToArray());
        var written = Compiled(new GesProgramBuilder().WithSchemas(Set, ["outbound Orders"]).WithImports("@Unit from engine.world", ":engine.math", "inbound DamageEvents partial leading (drone)"));
        foreach (var name in new[] { "Drones", "Drones from engine.scripts" })
        {
            var named = Compiled(new GesProgramBuilder().WithSchemas(extended).WithImports(name));
            CollectionAssert.AreEqual(written.Bytes, named.Bytes);
            Assert.AreEqual(written.Imported, named.Imported);
        }

        static (byte[] Bytes, string Imported) Compiled(GesProgramBuilder builder)
        {
            var bytes = builder.AddScript(source, "main.ges").Compile().Encode();
            var imported = builder.Validate().Imports;
            return (bytes, string.Join(";", imported.Schemas.Select(schema => schema.Name).Concat(imported.HandleTypes.Select(type => type.Name))
                .Concat(imported.Extensions.Select(extension => extension.Name)).Concat(imported.Inbound.Select(message => message.ToString())).Concat(imported.Outbound.Select(message => message.ToString()))));
        }
    }

    // At most 32 sets include one another in a row, whichever stands first in the source.
    [TestMethod]
    public void SetsOfImportsNestUpTo32Levels()
    {
        foreach (var reversed in new[] { false, true })
        {
            Assert.HasCount(32, Chain(32, reversed).ImportSets);
            foreach (var count in new[] { 33, 34, 5_000 })
                Assert.AreEqual("schema.cycle", Assert.ThrowsExactly<GesSchemaException>(() => Chain(count, reversed)).Code);
        }

        static GesSchemaSet Chain(int count, bool reversed)
        {
            var blocks = Enumerable.Range(0, count).Select(index => $"imports S{index} {{ {(index + 1 < count ? $"S{index + 1}" : "")} }}\n");
            return GesSchemaSet.Parse(string.Concat(reversed ? blocks.Reverse() : blocks));
        }
    }

    // What a script learns about sets: that they are for the host where one is in use, and otherwise no more than for a name nobody declares.
    [TestMethod]
    public void TextsAboutSetsRevealNoOther()
    {
        var set = GesSchemaSet.Extend(Set, new GesSchemaSource("scripts.gess", Sets));
        Assert.AreEqual("A set of imports is for the host.", Text(["Drones"], null, "import Common\n"));
        Assert.AreEqual("A set of imports is for the host.", Text([], null, "import Hidden\n"));
        foreach (var (imports, open) in new (string[], string[]?)[] { (["Drones"], null), ([], []), (["engine.world"], ["engine.world"]) })
        {
            foreach (var form in new[] { "import {0}\n", "import inbound {0}\n", "import {0} from engine.scripts\n", "import inbound {0} from engine.scripts\n" })
                Assert.AreEqual(Text(imports, open, form.Replace("{0}", "Nobody")), Text(imports, open, form.Replace("{0}", "Hidden")).Replace("Hidden", "Nobody"));
        }

        Assert.AreEqual("A message is imported with its direction: 'inbound Drone' or 'outbound Drone'. The closest set of imports is Drones.", Text(["Drone"], null, ""));
        Assert.AreEqual("'Drones' is a set of imports, which has no direction.", Text(["inbound Drones"], null, ""));
        Assert.AreEqual("engine.world has no set of imports Drones; engine.scripts has it.", Text(["Drones from engine.world"], null, ""));

        string Text(string[] imports, string[]? open, string source)
            => string.Join("\n", Diagnostics(new GesProgramBuilder().WithSchemas(set, open).WithImports(imports), source).Select(item => item.Message));
    }

    // An editor still learns what the valid imports bring, those of a source that fails to parse included.
    [TestMethod]
    public void ImportedRemainsAfterAFailure()
    {
        var builder = new GesProgramBuilder().WithSchemas(Set).WithImports("inbound Hit").AddScript("import :Report, :Nowhere\non Go { emit }\n", "broken.ges");
        var validation = builder.Validate();
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.ValidateUnknownImport, GesDiagnosticCodes.ParseSyntax }, validation.Diagnostics.Select(item => item.Code).ToArray());
        CollectionAssert.AreEqual(new[] { "Report" }, validation.Imports.Schemas.Select(schema => schema.Name).ToArray());
        Assert.HasCount(1, validation.Imports.Inbound);
    }

    // Import errors beside syntax errors name the module of their source, also of one with a syntax error.
    [TestMethod]
    public void ImportErrorsBesideSyntaxErrorsNameTheirModule()
    {
        var builder = new GesProgramBuilder().WithSchemas(Set)
            .AddScript("module game.first\nimport :Report, :Nowhere\non Go { emit }\n", "first.ges")
            .AddScript("module game.second\nimport :Team, :Never\n", "second.ges");
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile());
        CollectionAssert.AreEqual(new[] { "first.ges game.first :Nowhere", "first.ges game.first null", "second.ges game.second game.second", "second.ges game.second :Never" },
            error.Diagnostics.Select(item => $"{item.SourceLocation?.SourceName} {item.ProgramName} {item.Symbol ?? "null"}").ToArray());
        CollectionAssert.AreEqual(new[] { "Team", "Report" }, builder.Validate().Imports.Schemas.Select(schema => schema.Name).ToArray());
    }

    // The corpus compares codes and places; the text names the constructors the type has.
    [TestMethod]
    public void AMissingExternalConstructorNamesThoseOfTheType()
    {
        var builder = new GesProgramBuilder().WithImports("ges.geometry", "ges.host")
            .AddScript("on Go(p) { emit Out(a: :Box(size: p, lower: p), b: :Disc(), c: :HostStorage()) }\n", "main.ges");
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile());
        CollectionAssert.AreEqual(new[]
        {
            "External type ':Box' has no constructor (size, lower). It has (lower, upper), (center, size).",
            "External type ':Disc' has no constructor (). It has (center, radius), (radius).",
            "External type ':HostStorage' has no constructor."
        }, error.Diagnostics.Select(item => item.Message).ToArray());
    }

    // A handle type imported by the host, alone or among others, or by the source compiles to the same bytes, debug sections included
    // between the first two.
    [TestMethod]
    public void EveryRouteGivesTheSameBytes()
    {
        const string body = "on Go(unit as @Unit) { emit Out(name: unit.name, title: unit.team.title, view: unit as :UnitDisplay) }\n";
        var alone = new GesProgramBuilder().WithSchemas(Set).WithImports("@Unit").AddScript(body, "main.ges").Compile();
        var standard = new GesProgramBuilder().WithSchemas(Set).WithImports("engine.damage", "@Unit", "inbound Hit", ":Report").AddScript(body, "main.ges").Compile();
        CollectionAssert.AreEqual(alone.Encode(), standard.Encode());
        var plain = new GesProgramBuilder().WithSchemas(Set).WithImports("@Unit").WithDebugInfo(GesDebugInfoOptions.None).AddScript(body, "main.ges").Compile();
        var written = new GesProgramBuilder().WithSchemas(Set).WithDebugInfo(GesDebugInfoOptions.None).AddScript("import engine.world\nimport outbound Miss\n" + body, "main.ges").Compile();
        CollectionAssert.AreEqual(plain.Encode(), written.Encode());
    }

    // Conformance compares codes and places only. Each step that finds the closest declaration, with its text.
    [TestMethod]
    public void WarningsNameTheClosestDeclaration()
    {
        var warnings = Warnings(["inbound Hit partial leading (drone)", "outbound Fire, Orders"], """
            module main
            on Hit(part, damage) { emit Hit(part: #a) }
            on Hot() { emit Fire() }
            on Miss(x) { emit Orders(unit: 1, message: Fire(charge: #a)) }
            on Go(value) { emit Orders(units: 1) }
            on Hit as message { emit Miss() }
            on Far as message { emit Go(value: 1) }
            """);
        CollectionAssert.AreEqual(new[]
        {
            "(2,1) No message reaches the handler Hit(part, damage). The closest is Hit(drone, part, _).",
            "(3,1) No message reaches the handler Hot(). The closest is Hit(drone, part, _).",
            "(3,17) Nothing takes the message Fire(). The closest is Fire(charge).",
            "(4,1) No message reaches the handler Miss(x). engine.damage declares Miss, but it is not imported inbound.",
            "(5,21) Nothing takes the message Orders(units). The closest is Orders(unit, message).",
            "(6,26) Nothing takes the message Miss(). The closest is Miss(x).",
            "(7,1) No message reaches the handler Far. This program does not send it; if the host does, a schema declares it and an inbound import brings it.",
        }, warnings);
        warnings = Warnings(["inbound Hit", "outbound Fire by name"], """
            module main
            on Hit(message) { if message is Fier(a) or message is Xylophone() { emit message } }
            on Somewhere() { }
            """);
        CollectionAssert.AreEqual(new[]
        {
            "(2,1) No message reaches the handler Hit(message). The closest is Hit(part, _).",
            "(2,22) Nothing takes the message Fier(a). The closest is Fire.",
            "(2,44) Nothing takes the message Xylophone(). This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it.",
            "(3,1) No message reaches the handler Somewhere(). This program does not send it; if the host does, a schema declares it and an inbound import brings it."
        }, warnings);
    }

    // Each search compares a name with all declarations, so only the first 100 of a compilation look, in the order of the diagnostics.
    // What needs no search is still said.
    [TestMethod]
    public void OnlyTheFirstFindingsLookForTheClosestDeclaration()
    {
        var handlers = string.Concat(Enumerable.Range(0, 60).Select(index => $"on Hit(a{index}) {{ emit Fire(b{index}: 1) }}\n"));
        var warnings = Warnings(["inbound Hit", "outbound Fire"], handlers + "on Miss(x) { }\n");
        Assert.HasCount(121, warnings);
        for (var index = 0; index < 100; index++) StringAssert.EndsWith(warnings[index], index % 2 == 0 ? " The closest is Hit(part, _)." : " The closest is Fire(charge).");
        for (var index = 100; index < 120; index++) StringAssert.EndsWith(warnings[index], index % 2 == 0 ? " This program does not send it; if the host does, a schema declares it and an inbound import brings it." : " This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it.");
        StringAssert.EndsWith(warnings[120], " engine.damage declares Miss, but it is not imported inbound.");
        var calls = Errors([":engine.math"], $"on Go(a) {{ emit Out(all: [{string.Join(", ", Enumerable.Range(0, 101).Select(index => $":engine.math.near(a{index}: 1)"))}, :host.now()]) }}\n");
        Assert.HasCount(102, calls);
        for (var index = 0; index < 100; index++) StringAssert.EndsWith(calls[index], " The closest is :engine.math.near(a, b).");
        StringAssert.EndsWith(calls[100], " A schema declares it, and an import brings it.");
        StringAssert.EndsWith(calls[101], " ges.host declares :host.now, but it is not imported.");
        var imports = Diagnostics(new GesProgramBuilder().WithSchemas(Set), string.Concat(Enumerable.Repeat("import :Reprot\n", 101)));
        Assert.HasCount(101, imports);
        for (var index = 0; index < 101; index++) Assert.AreEqual(index < 100, imports[index].Message.EndsWith(" The closest is :Report.", StringComparison.Ordinal), imports[index].Message);
    }

    // The error of a call no declaration has: the step that finds the closest one, and the way out where none is close. A closed
    // declaration reads like one that does not exist.
    [TestMethod]
    public void UndeclaredCallsNameTheClosestDeclarationOrTheWayOut()
    {
        const string source = """
            module main
            on Far as message { emit Go(value: :engine.math.near(a: 1)) }
            on initialization { emit Go(value: [:engine.maths.near(a: 1, b: 2), :other.near(a: 1), :other.nope(), :host.now()]) }
            """;
        const string wayOut = " A schema declares it, and an import brings it.";
        CollectionAssert.AreEqual(new[]
        {
            "(2,36) No declaration has the extension :engine.math.near(a). The closest is :engine.math.near(a, b).",
            "(3,37) No declaration has the extension :engine.maths.near(a, b). The closest is :engine.math.near(a, b).",
            "(3,69) No declaration has the extension :other.near(a). The closest is :engine.math.near(a, b).",
            "(3,88) No declaration has the extension :other.nope()." + wayOut,
            "(3,103) No declaration has the extension :host.now(). ges.host declares :host.now, but it is not imported."
        }, Errors([":engine.math"], source));
        string[] closed =
        [
            "(2,36) No declaration has the extension :engine.math.near(a)." + wayOut, "(3,37) No declaration has the extension :engine.maths.near(a, b)." + wayOut,
            "(3,69) No declaration has the extension :other.near(a)." + wayOut, "(3,88) No declaration has the extension :other.nope()." + wayOut,
            "(3,103) No declaration has the extension :host.now()." + wayOut
        ];
        CollectionAssert.AreEqual(closed, Errors([], source, open: []));
        Assert.AreEqual("(2,36) No declaration has the extension :engine.math.near(a). engine.damage declares :engine.math.near, but it is not imported.", Errors([], source)[0]);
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
        string[] texts = ["(5,1) No message reaches the handler Hit(part).", "(6,1) No message reaches the handler Hot(part). This program does not send it; if the host does, a schema declares it and an inbound import brings it.", "(6,21) Nothing takes the message Fire(charge)."];
        Assert.AreEqual(string.Join("\n", texts[0] + " This program does not send it; if the host does, a schema declares it and an inbound import brings it.", texts[1], texts[2] + " This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it."), string.Join("\n", Warnings([], source, open: ["inbound Miss", "outbound Miss", ":engine.math"])));
        Assert.AreEqual(string.Join("\n", new[]
        {
            texts[0] + " engine.damage declares Hit, but it is not imported inbound.", texts[1], texts[2] + " engine.damage declares Fire, but it is not imported outbound."
        }), string.Join("\n", Warnings([], source, open: ["inbound DamageEvents", "outbound DamageEvents, Fire", ":engine.math"])));
    }

    // The modules of GES are declared like every other one, and an error keeps the warnings.
    [TestMethod]
    public void UndeclaredCallsKnowTheShippedModules()
    {
        const string source = "on Go(a) { emit Out(all: [:host.now(), :geometry.area(a), :geometry.area(a, by: 1)]) }\n";
        CollectionAssert.AreEqual(new[] { "(1,59) No declaration has the extension :geometry.area(_, by). The closest is :geometry.area(_)." }, Errors(["ges.geometry", "ges.host"], source));
        const string hint = " ges.geometry declares :geometry.area, but it is not imported.";
        CollectionAssert.AreEqual(new[] { "(1,40) No declaration has the extension :geometry.area(_)." + hint, "(1,59) No declaration has the extension :geometry.area(_, by)." + hint }, Errors(["ges.host"], source));
        var failed = new GesProgramBuilder().WithSchemas(Set).WithImports("inbound Hit").AddScript("on Never { emit Out(value: missing) }\n", "main.ges");
        Assert.ThrowsExactly<GesCompileException>(() => failed.Compile());
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.ValidateUnreachableHandler, GesDiagnosticCodes.ValidateUndeliverableSend }, failed.Warnings.Select(item => item.Code).ToArray());
    }

    private static string[] Errors(string[] imports, string source, string[]? open = null)
    {
        var builder = new GesProgramBuilder().WithSchemas(Set, open).WithImports(imports).WithMessageStrictness(GesMessageStrictness.Off).AddScript(source, "main.ges");
        var diagnostics = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile()).Diagnostics;
        Assert.HasCount(0, builder.Warnings);
        foreach (var error in diagnostics) Assert.AreEqual((GesDiagnosticPhase.Validate, GesDiagnosticCodes.ValidateUndeclaredExtension, GesDiagnosticSymbolKind.Function), (error.Phase, error.Code, error.SymbolKind));
        return diagnostics.Select(error => $"({error.SourceLocation?.Line},{error.SourceLocation?.Column}) {error.Message}").ToArray();
    }

    private static string[] Warnings(string[] imports, string source, string[]? open = null)
    {
        var builder = new GesProgramBuilder().WithSchemas(Set, open).WithImports(imports).AddScript(source, "main.ges");
        builder.Compile();
        return builder.Warnings.Select(warning => $"({warning.SourceLocation?.Line},{warning.SourceLocation?.Column}) {warning.Message}").ToArray();
    }

    // A program has the same bytes at every level; a level that does not exist is refused.
    [TestMethod]
    public void TheLevelOfMessagesChangesNoByte()
    {
        const string source = "module main\nimport inbound Hit\non Hit as hit { emit Fire(charge: #a) }\non Relay(message) { emit message }\n";
        GesProgramBuilder Builder(GesMessageStrictness level) => new GesProgramBuilder().WithSchemas(Set).WithMessageStrictness(level).AddScript(source, "main.ges");
        var off = Builder(GesMessageStrictness.Off);
        var expected = off.Compile().Encode();
        Assert.IsEmpty(off.Warnings);
        var warn = Builder(GesMessageStrictness.Warn);
        CollectionAssert.AreEqual(expected, warn.Compile().Encode());
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.ValidateUndeliverableSend }, warn.Warnings.Select(item => item.Code).ToArray());
        CollectionAssert.AreEqual(expected, new GesProgramBuilder().WithSchemas(Set).AddScript(source, "main.ges").Compile().Encode());
        var strict = Builder(GesMessageStrictness.Error).WithImports("outbound Fire").AddScript("module main\non initialization { emit Relay(message: 1) }\n", "start.ges");
        Assert.IsNotNull(strict.Compile());
        Assert.AreEqual("The compiler cannot tell which message this sends, so nothing checks that it is taken. Send a message literal, a name bound once to one, or a name inside an 'if' that tests it, such as 'if message is Ping()'.",
            strict.Warnings.Single().Message);
        Assert.HasCount(2, Assert.ThrowsExactly<GesCompileException>(() => Builder(GesMessageStrictness.Error).Compile()).Diagnostics);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesProgramBuilder().WithMessageStrictness((GesMessageStrictness)3));
    }

    // A tool's set stands beside that of the application: `from` tells them apart, a name both declare is the one of the application, and neither replaces the other.
    [TestMethod]
    public void AToolAddsASetOfItsOwn()
    {
        var tool = GesSchemaSet.Parse("module tool.cli\nmessage Hit(code: :Number)\nmessage Stop()\n");
        string[] Codes(string source, params string[] imports)
        {
            var builder = new GesProgramBuilder().WithSchemas(Set).WithHostSchemas(tool).WithImports(imports).AddScript(source, "main.ges");
            return builder.Validate().Diagnostics.Select(item => item.Code).ToArray();
        }

        Assert.IsEmpty(Codes("on Hit(code) { }\non Stop() { }\n", "inbound Hit from tool.cli", "inbound Stop"));
        Assert.IsEmpty(Codes("on Hit as hit { }\n", "inbound Hit"));
        Assert.IsEmpty(Codes("on Hit as hit { }\n", "inbound Hit from engine.damage"));
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.ValidateUnreachableHandler }, Codes("on Stop() { }\n"));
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
        Assert.IsEmpty(builder.Validate().Imports.Schemas);
    }

    // The import that brings a second type of a name is what clashes, a standard import at its place in the list. Only a module of GES
    // can meet a type of the set.
    [TestMethod]
    public void AShippedTypeClashesAtTheImport()
    {
        var set = GesSchemaSet.Parse("schema :HostStorage as { a: :Number }\nschema :Team as { a: :Number }");
        var written = Assert.ThrowsExactly<GesCompileException>(() => new GesProgramBuilder().WithSchemas(set).WithImports(":HostStorage")
            .AddScript("module main\nimport :Team\nimport ges.host\n", "main.ges").Compile()).Diagnostics.Single();
        Assert.AreEqual(GesDiagnosticCodes.ValidateDuplicateType, written.Code);
        Assert.AreEqual("main.ges(3,8)", $"{written.SourceLocation?.SourceName}({written.SourceLocation?.Line},{written.SourceLocation?.Column})");
        var standard = Assert.ThrowsExactly<GesCompileException>(() => new GesProgramBuilder().WithSchemas(set).WithImports(":HostStorage", "ges.host")
            .AddScript("module main\n", "main.ges").Compile()).Diagnostics.Single();
        Assert.AreEqual("imports(2,1)", $"{standard.SourceLocation?.SourceName}({standard.SourceLocation?.Line},{standard.SourceLocation?.Column})");
    }

    private const string Fleet = """
        schema :TeamState as { title: :Text }
        schema :ShipState as { name: :Text, owner: @Team }
        schema :LogState as { text: :Text }
        handle @Team of :TeamState with id :Number integer between 0 and 9
        handle @Ship of :ShipState with id :Number integer between 0 and 9
        handle @Log of :LogState keyed by @Ship
        """;

    private const string Rename = "module main\nimport @Ship\non Go(ship as @Ship) { transaction { set ship.name to 'x' } }\n";

    // A mark holds whether the host or only the source imports the type, before or after the set is given; a later call replaces the
    // marks of the names it gives and no others.
    [TestMethod]
    public void AccessMarksHoldForWhatSourcesImport()
    {
        var set = GesSchemaSet.Parse(Fleet);
        string[] refused = [GesDiagnosticCodes.ValidateInvalidVerb];
        CollectionAssert.AreEqual(refused, Codes(new GesProgramBuilder().WithSchemas(set).WithHandleAccess(GesHandleAccess.ReadOnly, "Ship"), Rename));
        CollectionAssert.AreEqual(refused, Codes(new GesProgramBuilder().WithHandleAccess(GesHandleAccess.Cached, "Team", "Ship").WithSchemas(set), Rename));
        CollectionAssert.AreEqual(refused, Codes(new GesProgramBuilder().WithSchemas(set).WithImports("@Ship").WithHandleAccess(GesHandleAccess.ReadOnly, "Ship"), Rename.Replace("import @Ship\n", "")));
        Assert.HasCount(0, Codes(new GesProgramBuilder().WithSchemas(set), Rename));
        var marked = new GesProgramBuilder().WithSchemas(set).WithHandleAccess(GesHandleAccess.ReadOnly, "Ship", "Log").WithHandleAccess(GesHandleAccess.Writable, "Ship");
        CollectionAssert.AreEqual(refused, Codes(marked, Rename + "on Write(log as @Log) { transaction { set log.text to 'x' } }\n", "@Log"));
        Assert.HasCount(0, Codes(new GesProgramBuilder().WithSchemas(set).WithHandleAccess(GesHandleAccess.ReadOnly, "Ship").WithHandleAccess(GesHandleAccess.Unknown, "Ship"), Rename));
    }

    // The mark of a type is not one of its root.
    [TestMethod]
    public void AnAccessMarkLeavesTheRootAlone()
    {
        var builder = new GesProgramBuilder().WithSchemas(GesSchemaSet.Parse(Fleet)).WithHandleAccess(GesHandleAccess.ReadOnly, "Log");
        Assert.HasCount(0, Codes(builder, Rename, "@Log"));
    }

    // A mark of a type that the compilation does not import, or that no set declares, is neither an error nor a warning, and nothing a
    // script is told depends on it: not even that a type the host does not open exists.
    [TestMethod]
    public void AMarkOfATypeThatIsNotImportedHasNoEffect()
    {
        var set = GesSchemaSet.Parse(Fleet);
        var quiet = new GesProgramBuilder().WithHandleAccess(GesHandleAccess.ReadOnly, "Ship", "Nowhere", "").WithMessageStrictness(GesMessageStrictness.Off).AddScript("on Go { emit Out() }\n");
        Assert.IsNotNull(quiet.Compile());
        Assert.HasCount(0, quiet.Warnings);
        Assert.IsNotNull(quiet.WithSchemas(set).WithImports("@Team").Compile());
        Assert.HasCount(0, quiet.Warnings);
        CollectionAssert.AreEqual(new[] { "Team" }, quiet.Validate().Imports.HandleTypes.Select(type => type.Name).ToArray());
        foreach (var source in new[]
        {
            "import @Ship\non Go(ship as @Ship) { transaction { set ship.owner.title to 'x' } }\n",
            "import @Ship\non Go(ship as @Ship) { emit Out(title: ship.owner.title, id: ship.owner.@id) }\n",
            "import @Ship\non Go(team as @Team) { transaction { set team.title to 'x' } }\n",
            "import @Ship\non changeRequest(request) for @Team { accept }\n",
            "import @Tea\n",
            "import @Team\n"
        })
        {
            var plain = Texts(new GesProgramBuilder().WithSchemas(set, open: ["@Ship"]), source);
            var marked = Texts(new GesProgramBuilder().WithSchemas(set, open: ["@Ship"]).WithHandleAccess(GesHandleAccess.ReadOnly, "Team"), source);
            Assert.AreEqual(plain, marked, source);
            if (!source.Contains("@Team", StringComparison.Ordinal)) Assert.IsFalse(marked.Contains("Team", StringComparison.Ordinal), marked);
        }
    }

    [TestMethod]
    public void AccessMarksRejectInvalidArguments()
    {
        var builder = new GesProgramBuilder().WithSchemas(GesSchemaSet.Parse(Fleet));
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.WithHandleAccess(GesHandleAccess.ReadOnly, null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.WithHandleAccess(GesHandleAccess.ReadOnly, "Ship", null!));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => builder.WithHandleAccess((GesHandleAccess)5, "Ship"));
        Assert.HasCount(0, Codes(builder, Rename));
    }

    private static string[] Codes(GesProgramBuilder builder, string source, params string[] imports) => Diagnostics(builder.WithImports(imports), source).Select(item => item.Code).ToArray();

    private static string Texts(GesProgramBuilder builder, string source) => string.Join("\n", Diagnostics(builder, source).Concat(builder.Warnings).Select(item => item.ToString()));

    private static IReadOnlyList<GesDiagnostic> Diagnostics(GesProgramBuilder builder, string source)
    {
        try
        {
            builder.AddScript(source, "main.ges").Compile();
            return [];
        }
        catch (GesCompileException exception)
        {
            return exception.Diagnostics;
        }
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
