// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GameEventScript.Api;
using GameEventScript.Compiler;

namespace GameEventScript.Tests.Native;

/// <summary>Verifies the schema modules that the compiler ships, <c>ges.geometry</c> and <c>ges.host</c>, and that they equal the libraries.</summary>
[TestClass]
public sealed class GesSchemaLibraryTests
{
    private const string Shapes = "on Go(p, q) { let box be :Box(upper: q, lower: p)\n emit Out(size: :geometry.size(box), disc: q is :Disc, low: box.lower) }\n";

    // The constants are written from the `.gess` files with GES_UPDATE_BUILTIN_SCHEMAS=1.
    [TestMethod]
    public void TheShippedModulesAreCurrent()
    {
        var update = Environment.GetEnvironmentVariable("GES_UPDATE_BUILTIN_SCHEMAS") == "1";
        var library = Path.Combine(TestRepositoryPaths.Root, "implementation", "schemas", "library");
        var texts = new[] { "Geometry.gess", "Host.gess" }.Select(name => File.ReadAllText(Path.Combine(library, name)).Replace("\r\n", "\n")).ToArray();
        foreach (var (text, module) in texts.Zip(["ges.geometry", "ges.host"]))
        {
            var set = GesSchemaSet.ParseBuiltin(new GesSchemaSource(module, text));
            CollectionAssert.AreEqual(new[] { module }, set.Modules.ToArray());
            Assert.IsEmpty(set.Schemas);
            Assert.IsEmpty(set.HandleTypes);
        }

        (string Path, string Text)[] outputs =
        [
            (Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Compiler", "src", "Compiler", "GesSchemaLibraryText.cs"), CSharp(texts[0], texts[1])),
            (Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptCompiler", "Sources", "GameEventScriptCompiler", "SchemaLibraryText.swift"), Swift(texts[0], texts[1]))
        ];
        foreach (var (path, text) in outputs)
        {
            if (update) File.WriteAllText(path, text);
            else Assert.AreEqual(text, File.ReadAllText(path).Replace("\r\n", "\n"), $"{path} is not current; run this test with GES_UPDATE_BUILTIN_SCHEMAS=1.");
        }
    }

    private static string CSharp(string geometry, string host)
        => $$"""
            // Copyright 2026 Stephan Schlöpke
            // SPDX-License-Identifier: Apache-2.0

            namespace GameEventScript.Compiler;

            // Written from implementation/schemas/library by GesSchemaLibraryTests with GES_UPDATE_BUILTIN_SCHEMAS=1. Do not edit.
            internal static partial class GesSchemaLibrary
            {
                private const string GeometryText =
            {{Literal(geometry, "        ")}};

                private const string HostText =
            {{Literal(host, "        ")}};
            }

            """;

    private static string Swift(string geometry, string host)
        => $$"""
            // Copyright 2026 Stephan Schlöpke
            // SPDX-License-Identifier: Apache-2.0

            // Written from implementation/schemas/library by the C# test GesSchemaLibraryTests with GES_UPDATE_BUILTIN_SCHEMAS=1. Do not edit.
            extension GesSchemaLibrary {
                static let geometryText = {{Literal(geometry, "        ").TrimStart()}}

                static let hostText = {{Literal(host, "        ").TrimStart()}}
            }

            """;

    // A literal over several lines, which both languages write alike; the last line break of the text needs an empty line.
    private static string Literal(string text, string indentation)
    {
        Assert.DoesNotContain("\\", text);
        var result = new StringBuilder(indentation).Append("\"\"\"\n");
        foreach (var line in text.Split('\n')) result.Append(line.Length == 0 ? "" : indentation + line).Append('\n');
        return result.Append(indentation).Append("\"\"\"").ToString();
    }

    // The declarations say exactly what the libraries implement: names, fields, constructors, labels, kinds and units.
    [TestMethod]
    public void TheShippedModulesEqualTheLibraries()
    {
        var set = GesSchemaLibrary.Set;
        var geometry = GesSchemaSet.ParseBuiltin(GesSchemaLibrary.Modules[0].Source);
        var host = GesSchemaSet.ParseBuiltin(GesSchemaLibrary.Modules[1].Source);
        CollectionAssert.AreEqual(new[] { "ges.geometry", "ges.host" }, set.Modules.ToArray());

        Assert.IsEmpty(geometry.CheckExternalTypes(new Listed(GesGeometryLibrary.Types, GesGeometryLibrary.ExternalTypes())).Select(Text));
        Assert.IsEmpty(geometry.CheckExtensions(GesGeometryLibrary.Extensions()));
        CollectionAssert.AreEquivalent(GesGeometryLibrary.Functions.Select(function => function.SignatureId).ToArray(), geometry.Extensions.Select(function => function.Reference.SignatureId).ToArray());

        Assert.IsEmpty(host.CheckExternalTypes(new Listed(GesHostLibrary.Types, null)).Select(Text));
        Assert.IsEmpty(host.CheckExtensions(GesHostLibrary.Extensions()));
        foreach (var function in host.Extensions) Assert.IsTrue(GesHostLibrary.HasFunction(function.Namespace, function.Name, function.Arguments.Count), function.Name);
        CollectionAssert.AreEqual(new[] { "host.storage()", "host.now()" }, host.Extensions.Select(function => function.Reference.SignatureId).ToArray());

        static string Text(GesExternalTypeIssue issue) => $"{issue.Kind} {issue.TypeName}.{issue.FieldName} {issue.Constructor?.SignatureId}";
    }

    // The catalogs, a standard import and the library's own namespace and types give one Program; an `import` line changes only the debug sections.
    [TestMethod]
    public void CatalogAndImportsGiveTheSameBytes()
    {
        const string script = Shapes + "on Look { emit Out(storage: :host.storage().free, now: :host.now()) }\n";
        var catalog = new GesProgramBuilder().WithExternalTypeCatalog(GesHostLibrary.Catalog(GesGeometryLibrary.Catalog())).AddScript(script, "main.ges").Compile().Encode();
        CollectionAssert.AreEqual(catalog, new GesProgramBuilder().WithImports("ges.geometry", "ges.host").AddScript(script, "main.ges").Compile().Encode());
        CollectionAssert.AreEqual(catalog, new GesProgramBuilder().WithImports(":host", ":geometry, :Box, :Disc from ges.geometry").AddScript(script, "main.ges").Compile().Encode());

        var plain = new GesProgramBuilder().WithExternalTypeCatalog(GesHostLibrary.Catalog(GesGeometryLibrary.Catalog())).WithDebugInfo(GesDebugInfoOptions.None).AddScript(script, "main.ges").Compile().Encode();
        CollectionAssert.AreEqual(plain, new GesProgramBuilder().WithDebugInfo(GesDebugInfoOptions.None).AddScript("import ges.geometry\nimport ges.host\n" + script, "main.ges").Compile().Encode());
    }

    // What the imports bring, and the constructors an error names.
    [TestMethod]
    public void ImportedListsTheShippedDeclarations()
    {
        var builder = new GesProgramBuilder().WithImports("ges.host", ":Box").AddScript("on Go(p) { emit Out(a: :Box(size: p, lower: p), b: :HostStorage()) }\n", "main.ges");
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile());
        CollectionAssert.AreEqual(new[] { "External type ':Box' has no constructor (size, lower). It has (lower, upper), (center, size).", "External type ':HostStorage' has no constructor." },
            error.Diagnostics.Select(item => item.Message).ToArray());
        CollectionAssert.AreEqual(new[] { "Box", "HostStorage" }, builder.Imported.ExternalTypes.Select(type => type.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "storage", "now" }, builder.Imported.Extensions.Select(function => function.Name).ToArray());
    }

    // The corpus compares codes and places. The texts name the way out, and never what is not open.
    [TestMethod]
    public void HintsNameWhatOnlyAnImportLacks()
    {
        var schemas = GesSchemaSet.Parse("module game.navigation\nexternal :Route as { length: :Number, constructor (length) }\nschema :Mark as { name: :Text max 8 }\nextension :nav { predicate far(_ route: :Route) }\n");
        const string script = "record :Trip as { route: :Route, mark: :Mark, shape: :Box }\non Go(p) { emit Out(a: :Route(length: 1), b: :Disc(radius: 1), c: :Mark(name: #a), d: :host.now()) }\n";
        CollectionAssert.AreEqual(new[]
        {
            "Field 'route' uses unknown type ':Route'. game.navigation declares :Route, but it is not imported.",
            "Field 'mark' uses unknown type ':Mark'. game.navigation declares :Mark, but it is not imported.",
            "Field 'shape' uses unknown type ':Box'. ges.geometry declares :Box, but it is not imported.",
            "Unknown type constructor ':Route'. game.navigation declares :Route, but it is not imported.",
            "Unknown type constructor ':Disc'. ges.geometry declares :Disc, but it is not imported.",
            "Unknown type constructor ':Mark'",
            "':host.now' is not a function of the standard host library this compilation offers. ges.host declares :host.now, but it is not imported."
        }, Messages(new GesProgramBuilder().WithSchemas(schemas).AddScript(script)));
        foreach (var message in Messages(new GesProgramBuilder().WithSchemas(schemas, []).AddScript(script))) Assert.DoesNotContain("declares", message);

        CollectionAssert.AreEqual(new[] { "No schemas are given that ':Discs' could be imported from. The closest is :Disc.", "ges.host has no type :Box; ges.geometry has it.",
                "No schemas are given that ':Route' could be imported from." },
            Messages(new GesProgramBuilder().AddScript("import :Discs\nimport :Box from ges.host\nimport :Route from game.navigation\non Go { }\n")));
        CollectionAssert.AreEqual(new[] { "The schemas have no type :Discs.", "ges.host has no type :Box.", "The schemas have no module ges.geometri." },
            Messages(new GesProgramBuilder().WithSchemas(schemas, []).AddScript("import :Discs\nimport :Box from ges.host\nimport :Disc from ges.geometri\non Go { }\n")));

        var builder = new GesProgramBuilder().WithSchemas(schemas).WithImports(":nav").AddScript("on Go(p) { emit Out(a: :geometry.size(p), b: p is :nav.far) }\n");
        builder.Compile();
        CollectionAssert.AreEqual(new[] { "No declaration has the extension :geometry.size(_). ges.geometry declares :geometry.size, but it is not imported." }, builder.Warnings.Select(warning => warning.Message).ToArray());
    }

    private static string[] Messages(GesProgramBuilder builder) => Assert.ThrowsExactly<GesCompileException>(() => builder.Compile()).Diagnostics.Select(item => item.Message).ToArray();

    // Many compilations at once read the modules once.
    [TestMethod]
    [Timeout(60_000, CooperativeCancellation = true)]
    public void CompilationsOnSeveralThreadsShareTheModules()
    {
        var programs = new byte[32][];
        Parallel.For(0, programs.Length, index => programs[index] = new GesProgramBuilder().WithImports("ges.geometry").AddScript(Shapes, "main.ges").Compile().Encode());
        foreach (var program in programs) CollectionAssert.AreEqual(programs[0], program);
    }

    // Prints the time of reading both modules, which a process pays once.
    [TestMethod]
    public void ReadingTheModulesIsCheap()
    {
        var times = new List<double>();
        for (var run = 0; run < 50; run++)
        {
            var start = Stopwatch.GetTimestamp();
            _ = GesSchemaSet.ParseBuiltin(GesSchemaLibrary.Modules[0].Source, GesSchemaLibrary.Modules[1].Source);
            times.Add((Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency);
        }

        Console.WriteLine($"Shipped modules read in {times[0]:F0} µs at first, {times.Order().ElementAt(25):F0} µs in the median.");
        Assert.IsLessThan(1_000_000, times[0]);
    }

    // The registry of a library that also lists its types.
    private sealed class Listed(IReadOnlyList<GesExternalTypeDefinition> types, IGesExternalTypeRegistry? constructors) : IGesExternalTypeRegistry
    {
        public IReadOnlyList<GesExternalTypeDefinition> Types => types;

        public IGesExternalTypeConstructor? Resolve(GesExternalTypeConstructorReference reference) => constructors?.Resolve(reference);
    }
}
