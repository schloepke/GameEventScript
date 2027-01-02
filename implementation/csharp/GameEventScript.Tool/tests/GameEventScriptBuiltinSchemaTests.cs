// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Tool;

namespace GameEventScript.Tests.Native.Tool;

/// <summary>Verifies the built-in schemas: their embedded generated code, the registry and the reservation of their names.</summary>
[TestClass]
public sealed class GameEventScriptBuiltinSchemaTests
{
    private static readonly string BuildDirectory = Path.Combine(TestRepositoryPaths.Root, "implementation", "schemas", "build");
    private static readonly string CliSource = Path.Combine(TestRepositoryPaths.Root, "implementation", "schemas", "cli", "Cli.gess");
    private string _directory = null!;

    /// <summary>Creates an isolated directory for document files.</summary>
    [TestInitialize]
    public void CreateWorkspace()
    {
        _directory = Path.Combine(TestRepositoryPaths.Root, "artifacts", "csharp", "tests", "tool-builtin", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Deletes the test's files.</summary>
    [TestCleanup]
    public void DeleteWorkspace() => Directory.Delete(_directory, true);

    /// <summary>
    /// Verifies that the generated models that both CLIs embed match the build schema. With GES_UPDATE_BUILTIN_SCHEMAS=1
    /// the test writes them instead, which a change of the schema needs: the CLIs no longer recognize the changed source
    /// as GES's own, so `schema generate` rejects its names.
    /// </summary>
    [TestMethod]
    public void TheEmbeddedBuildModelsAreCurrent()
    {
        var set = ToolBuiltinSchemas.ParseOwn([new GesSchemaSource("GesBuild.gess", File.ReadAllText(Path.Combine(BuildDirectory, "GesBuild.gess")))]);
        var roots = GesSchemaGenerator.ModelRoots(set, "build");
        var update = Environment.GetEnvironmentVariable("GES_UPDATE_BUILTIN_SCHEMAS") == "1";
        (GesSchemaLanguage Language, string Namespace, string Directory)[] targets =
        [
            (GesSchemaLanguage.CSharp, "GameEventScript.Tool.Build", Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Tool", "src", "Generated", "Build")),
            (GesSchemaLanguage.Swift, "Build", Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptTool", "Sources", "GameEventScriptTool", "Generated", "Build"))
        ];
        foreach (var (language, space, directory) in targets)
        {
            var options = new GesSchemaGenerateOptions
            {
                Language = language,
                Namespace = space,
                Access = GesSchemaAccess.Internal,
                Documents = true,
                SchemaSet = "GesBuildSchemas",
                Split = GesSchemaSplit.File
            };
            var files = GesSchemaGenerator.GenerateModelFiles(set, roots, options);
            StringAssert.Contains(files[0].Text + files[1].Text, language == GesSchemaLanguage.CSharp ? "GesSchemaSet.ParseBuiltin(" : "GesSchemaSet(builtinSources: [");
            if (update)
            {
                Assert.AreEqual(0, ToolGeneratedDirectory.Write(directory, files));
                continue;
            }

            Assert.AreEqual(0, ToolGeneratedDirectory.Check(directory, files), $"{directory} is outdated; run the test with GES_UPDATE_BUILTIN_SCHEMAS=1.");
        }
    }

    /// <summary>Verifies that the module <c>ges.cli</c> in both CLIs is that of its file. With GES_UPDATE_BUILTIN_SCHEMAS=1 the test writes it instead.</summary>
    [TestMethod]
    public void TheEmbeddedCliModuleIsCurrent()
    {
        var text = File.ReadAllText(CliSource).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.DoesNotContain("\\", text);
        CollectionAssert.AreEqual(new[] { "ges.cli" }, ToolBuiltinSchemas.ParseOwn([new GesSchemaSource("ges.cli", text)]).Modules.ToArray());
        // Both languages write such a literal alike; the last line break of the text needs an empty line.
        var literal = "\"\"\"\n" + string.Concat(text.Split('\n').Select(line => (line.Length == 0 ? "" : "        " + line) + "\n")) + "        \"\"\"";
        const string header = "// Copyright 2026 Stephan Schlöpke\n// SPDX-License-Identifier: Apache-2.0\n\n";
        const string origin = "// Written from implementation/schemas/cli/Cli.gess by the C# test GameEventScriptBuiltinSchemaTests with GES_UPDATE_BUILTIN_SCHEMAS=1.\n// Do not edit.\n";
        (string Path, string Text)[] outputs =
        [
            (Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Tool", "src", "ToolCliSchema.cs"),
                header + "namespace GameEventScript.Tool;\n\n" + origin + "internal static class ToolCliSchema\n{\n    internal const string Text =\n        " + literal + ";\n}\n"),
            (Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptTool", "Sources", "GameEventScriptTool", "ToolCliSchema.swift"),
                header + origin + "enum ToolCliSchema {\n    static let text = " + literal + "\n}\n")
        ];
        foreach (var (path, expected) in outputs)
        {
            if (Environment.GetEnvironmentVariable("GES_UPDATE_BUILTIN_SCHEMAS") == "1") File.WriteAllText(path, expected);
            else Assert.AreEqual(expected, File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal), $"{path} is not current; run this test with GES_UPDATE_BUILTIN_SCHEMAS=1.");
        }
    }

    /// <summary>Verifies that the build files of the specification's examples check cleanly without --schema.</summary>
    [TestMethod]
    public void BuildFilesCheckWithoutSchemaFiles()
    {
        var fixtures = Directory.GetFiles(Path.Combine(BuildDirectory, "fixtures"), "*.gesd").Order(StringComparer.Ordinal).ToArray();
        Assert.HasCount(2, fixtures);
        var checkedFiles = Run(["document", "check", .. fixtures]);
        Assert.AreEqual(0, checkedFiles.ExitCode, checkedFiles.StandardError);
        Assert.AreEqual(string.Empty, checkedFiles.StandardError);

        // Formatting with blocks reads back to a valid document. It refuses one whose comments it would lose.
        foreach (var fixture in fixtures)
        {
            var refused = Run("document", "format", fixture, "--blocks");
            Assert.AreEqual(1, refused.ExitCode);
            StringAssert.Contains(refused.StandardError, ": error format.comment: ");
            File.WriteAllText(Path.Combine(_directory, "plain.gesd"), System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(fixture), "(?m)(^| )//.*$", ""));
            var formatted = Run("document", "format", "plain.gesd", "--blocks");
            Assert.AreEqual(0, formatted.ExitCode, formatted.StandardError);
            File.WriteAllText(Path.Combine(_directory, "formatted.gesd"), formatted.StandardOutput);
            var again = Run("document", "check", "formatted.gesd");
            Assert.AreEqual(0, again.ExitCode, again.StandardError);
        }

        // A build file breaks its schema at the place of the error.
        File.WriteAllText(Path.Combine(_directory, "build.gesd"), ":Schema(:GesBuild)\nsteps: [\n  compile #all, files: ['*.ges'], after: [missing]\n]\n");
        var broken = Run("document", "check", "build.gesd");
        Assert.AreEqual(1, broken.ExitCode);
        StringAssert.StartsWith(broken.StandardError, "build.gesd(3,43): error document.unknownName:");

        // The imports of scripts are lists of texts, whose spelling the build checks.
        const string imports = ":Schema(:GesBuild)\nsets: [set #all, files: ['*.gess']]\nsteps: [\n  scripts #a, set: all, files: ['*.ges'], imports: ['@Unit', 'inbound Hit'], open: []\n"
            + "  compile #b, set: all, files: ['*.ges'], folder: 'out', imports: [], open: ['engine.damage']\n]\n";
        File.WriteAllText(Path.Combine(_directory, "build.gesd"), imports);
        var lists = Run("document", "check", "build.gesd");
        Assert.AreEqual(0, lists.ExitCode, lists.StandardError);
        File.WriteAllText(Path.Combine(_directory, "build.gesd"), imports.Replace("imports: []", "imports: '@Unit'", StringComparison.Ordinal));
        var text = Run("document", "check", "build.gesd");
        Assert.AreEqual(1, text.ExitCode);
        StringAssert.StartsWith(text.StandardError, "build.gesd(5,67): error document.fieldType:");

        // A schema of --schema of the same name comes first.
        File.WriteAllText(Path.Combine(_directory, "own.gess"), "schema :Build as { steps: :List(:Text max 8) max 4 }\n");
        File.WriteAllText(Path.Combine(_directory, "own.gesd"), ":Schema(:Build)\nsteps: ['a']\n");
        Assert.AreEqual(0, Run("document", "check", "own.gesd", "--schema", "own.gess").ExitCode);
        // Without --schema a header that names no built-in schema leaves the document only read, as before.
        Assert.AreEqual(0, Run("document", "check", "own.gesd").ExitCode);
    }

    /// <summary>Verifies that `schema builtin` lists the built-in schemas and prints the source of one.</summary>
    [TestMethod]
    public void SchemaBuiltinListsAndPrintsTheSchemas()
    {
        var list = Run("schema", "builtin");
        Assert.AreEqual(0, list.ExitCode, list.StandardError);
        Assert.AreEqual(string.Join(Environment.NewLine, "GesBuild", "ges.cli", "ges.geometry", "ges.host", ""), list.StandardOutput);
        var source = File.ReadAllText(Path.Combine(BuildDirectory, "GesBuild.gess")).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.AreEqual(source, Run("schema", "builtin", "GesBuild").StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.AreEqual(source, Run("schema", "builtin", ":GesBuild_Run").StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal));
        foreach (var (module, file) in new[] { ("ges.geometry", "Geometry.gess"), ("ges.host", "Host.gess"), ("ges.cli", "../cli/Cli.gess") })
        {
            var path = Path.Combine(BuildDirectory, "..", "library", file);
            Assert.AreEqual(File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal), Run("schema", "builtin", module).StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal));
            Assert.AreEqual(0, Run("schema", "check", path).ExitCode);
        }

        var unknown = Run("schema", "builtin", "Nothing");
        Assert.AreEqual(1, unknown.ExitCode);
        Assert.AreEqual("schema: error schema.unknownName: No built-in schema is named 'Nothing'." + Environment.NewLine, unknown.StandardError);
    }

    /// <summary>Verifies that the shipped schema source is GES's own, while other sources may not take its prefix.</summary>
    [TestMethod]
    public void OnlyTheShippedSourcesTakeTheReservedPrefix()
    {
        var shipped = Run("schema", "check", Path.Combine(BuildDirectory, "GesBuild.gess"));
        Assert.AreEqual(0, shipped.ExitCode, shipped.StandardError);
        File.WriteAllText(Path.Combine(_directory, "copy.gess"), File.ReadAllText(Path.Combine(BuildDirectory, "GesBuild.gess")) + "// changed\n");
        var copy = Run("schema", "check", "copy.gess");
        Assert.AreEqual(1, copy.ExitCode);
        StringAssert.Contains(copy.StandardError, "error schema.reservedName: ':GesBuild_Name' begins with 'Ges' and an uppercase letter");
        File.WriteAllText(Path.Combine(_directory, "mine.gess"), "schema :Gesture as { on: :Boolean }\n");
        Assert.AreEqual(0, Run("schema", "check", "mine.gess").ExitCode);
    }

    private DotNetProcessResult Run(params string[] arguments) => ToolProcess.Execute(_directory, arguments);
}
