// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace GameEventScript.Tests.Native.Tool;

/// <summary>Verifies the store export command through the CLI process.</summary>
[TestClass]
public sealed class GameEventScriptStoreCommandTests
{
    private const string Schema = "schema :Unit as { name: :Text max 8, rank: :Number integer between 0 and 9 default 1 }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n";
    private string _directory = null!;

    /// <summary>Creates an isolated directory for store files.</summary>
    [TestInitialize]
    public void CreateWorkspace()
    {
        _directory = Path.Combine(TestRepositoryPaths.Root, "artifacts", "csharp", "tests", "tool-store", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Deletes the test's files.</summary>
    [TestCleanup]
    public void DeleteWorkspace() => Directory.Delete(_directory, true);

    /// <summary>Verifies that the export of the fixture stores equals the checked-in export, which the TypeScript client reads.</summary>
    [TestMethod]
    public void ExportOfTheFixtureIsCurrent()
    {
        var fixture = Path.Combine(TestRepositoryPaths.Root, "conformance", "fixtures", "StoreExport");
        var result = ToolProcess.Execute(fixture, ["store", "export", "fleet.gesd", "crew.gesd", "--schema", Path.Combine("..", "SchemaGeneration", "stores.gess"), "--schema", "extra.gess"]);
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        Assert.AreEqual(File.ReadAllText(Path.Combine(fixture, "export.json")), result.StandardOutput, "Export the fixture again with ges store export (scripts/compare-store-export.py).");
    }

    /// <summary>Verifies the export of one store with defaults applied, the content hash as the handle's version, -o and --store.</summary>
    [TestMethod]
    public void ExportWritesEntriesInIdOrder()
    {
        Write("units.gess", Schema);
        Write("units.gesd", ":Store(@Unit)\nscout: [name: 'Scout']\nace: [name: 'Ace', rank: 7]\n");
        var printed = Run("store", "export", "units.gesd", "--schema", "units.gess", "--format", "json");
        Assert.AreEqual(0, printed.ExitCode, printed.StandardError);
        StringAssert.StartsWith(printed.StandardOutput, "{\"stores\":[{\"entries\":[{\"contentHash\":\"");
        StringAssert.EndsWith(printed.StandardOutput, "],\"type\":\"Unit\"}],\"version\":1}\n");
        Assert.IsLessThan(printed.StandardOutput.IndexOf("\"Scout\"", StringComparison.Ordinal), printed.StandardOutput.IndexOf("\"Ace\"", StringComparison.Ordinal));
        StringAssert.Contains(printed.StandardOutput, "{\"key\":\"rank\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}");

        var written = Run("store", "export", "units.gesd", "--schema", "units.gess", "--store", "@Unit", "-o", "out/units.json");
        Assert.AreEqual(0, written.ExitCode, written.StandardError);
        StringAssert.Contains(written.StandardOutput, "Exported 1 store with 2 entries -> ");
        Assert.AreEqual(printed.StandardOutput, File.ReadAllText(Path.Combine(_directory, "out", "units.json")));
    }

    /// <summary>Verifies that a failed read reports every store error, exits with 1 and keeps an existing output file.</summary>
    [TestMethod]
    public void ReadErrorsKeepTheOutput()
    {
        Write("units.gess", Schema);
        Write("units.gesd", ":Store(@Unit)\nscout: [name: 'Scout']\nscout: [name: 'Again']\nace: [name: 'Ace', rank: 12]\n");
        Write("previous.json", "previous");
        var result = Run("store", "export", "units.gesd", "--schema", "units.gess", "-o", "previous.json");
        Assert.AreEqual(1, result.ExitCode);
        StringAssert.Contains(result.StandardError, "units.gesd(3,1): error store.duplicateId: ");
        StringAssert.Contains(result.StandardError, "units.gesd(4,26): error document.outOfRange: ");
        Assert.AreEqual("previous", File.ReadAllText(Path.Combine(_directory, "previous.json")));
    }

    /// <summary>
    /// Verifies that export reads store files with the limits of a host's stores, while each state keeps the limits of value JSON:
    /// the first entry over them is named and the output kept.
    /// </summary>
    [TestMethod]
    public void ExportReadsLongStoresAndNamesAnEntryThatIsTooLarge()
    {
        Write("lists.gess", "schema :Unit as { tags: :List(:Number) max 100000 }\nhandle @Unit of :Unit with id :Text max 8\n");
        string Entry(string id, int count) => $"{id}: [tags: [{string.Join(", ", Enumerable.Repeat("1", count))}]]\n";
        Write("lists.gesd", ":Store(@Unit)\n" + Entry("a", 40_000) + Entry("b", 40_000) + new string(' ', 1_048_576));
        var written = Run("store", "export", "lists.gesd", "--schema", "lists.gess", "-o", "lists.json");
        Assert.AreEqual(0, written.ExitCode, written.StandardError);
        StringAssert.Contains(written.StandardOutput, "Exported 1 store with 2 entries -> ");

        Write("lists.gesd", ":Store(@Unit)\n" + Entry("a", 1) + Entry("b", 70_000));
        Write("previous.json", "previous");
        var refused = Run("store", "export", "lists.gesd", "--schema", "lists.gess", "-o", "previous.json");
        Assert.AreEqual((1, "error message.resourceLimit: The entry @Unit:b cannot be written as value JSON V1." + Environment.NewLine), (refused.ExitCode, refused.StandardError));
        Assert.AreEqual("previous", File.ReadAllText(Path.Combine(_directory, "previous.json")));
    }

    /// <summary>Verifies usage errors.</summary>
    [TestMethod]
    [DataRow("store")]
    [DataRow("store", "import", "s.gesd")]
    [DataRow("store", "export")]
    [DataRow("store", "export", "s.gesd")]
    [DataRow("store", "export", "s.gesd", "--schema")]
    [DataRow("store", "export", "s.gesd", "--schema", "a.gess", "--format", "binary")]
    [DataRow("store", "export", "s.gesd", "--schema", "a.gess", "--format")]
    [DataRow("store", "export", "s.gesd", "--schema", "a.gess", "--store", "Unit")]
    [DataRow("store", "export", "s.gesd", "--schema", "a.gess", "--store", "@Unit", "--store", "@Unit")]
    [DataRow("store", "export", "s.gesd", "s.gesd", "--schema", "a.gess")]
    [DataRow("store", "export", "s.gesd", "--schema", "a.gess", "-o", "s.gesd")]
    [DataRow("store", "export", "a.gesd", "--schema", "a.gess")]
    [DataRow("store", "export", "s.gesd", "--schema", "a.gess", "--program", "a.ges")]
    [DataRow("store", "export", "", "--schema", "a.gess")]
    public void UsageErrorsExitWithTwo(params string[] arguments)
    {
        Write("a.gess", Schema);
        Write("a.gesd", "name: 'Scout'\n");
        Write("s.gesd", ":Store(@Unit)\nscout: [name: 'Scout']\n");
        var result = Run(arguments);
        Assert.AreEqual(2, result.ExitCode, result.StandardError + result.StandardOutput);
        if (arguments.Length > 1) StringAssert.Contains(result.StandardError, "cli.usage");
    }

    private void Write(string file, string text) => File.WriteAllText(Path.Combine(_directory, file), text, new UTF8Encoding(false, true));

    private DotNetProcessResult Run(params string[] arguments) => ToolProcess.Execute(_directory, arguments);
}
