// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Tool;

namespace GameEventScript.Tests.Native.Tool;

/// <summary>Verifies the paths and patterns of build files and `ges build` through the CLI process; scripts/test-cli-build.py
/// holds the expectations both CLIs share.</summary>
[TestClass]
public sealed class GameEventScriptBuildCommandTests
{
    private const string Header = ":Schema(:GesBuild)\n";
    private const string Bot = "module bots.{0}\non Main(args) {{\n    emit ConsoleOut(\"{0}\")\n}}\n";
    private string _directory = null!;

    /// <summary>Creates an isolated project directory.</summary>
    [TestInitialize]
    public void CreateWorkspace()
    {
        _directory = Path.Combine(TestRepositoryPaths.Root, "artifacts", "csharp", "tests", "tool-build", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Deletes the test's files.</summary>
    [TestCleanup]
    public void DeleteWorkspace() => Directory.Delete(_directory, true);

    /// <summary>Verifies the lexical normal form of paths, which keeps a leading `..`.</summary>
    [TestMethod]
    public void PathsNormalizeLexically()
    {
        Assert.AreEqual("a/c", BuildGlob.Normalize("./a//b/../c/"));
        Assert.AreEqual("../shared/x.gess", BuildGlob.Normalize("../shared/./x.gess"));
        Assert.AreEqual(".", BuildGlob.Normalize("a/.."));
        Assert.AreEqual("schemas", BuildGlob.LiteralBase("schemas/**/*.gess"));
        Assert.AreEqual("data", BuildGlob.LiteralBase("data/crew.gesd"));
        Assert.AreEqual(".", BuildGlob.LiteralBase("*.ges"));
    }

    /// <summary>Verifies `*`, `?` and `**` against single names and directory runs, case-sensitively.</summary>
    [TestMethod]
    public void PatternsMatchNamesAndDirectoryRuns()
    {
        Assert.IsTrue(BuildGlob.Matches("scripts/**/*.ges", "scripts/a.ges"));
        Assert.IsTrue(BuildGlob.Matches("scripts/**/*.ges", "scripts/bots/deep/b.ges"));
        Assert.IsFalse(BuildGlob.Matches("scripts/*.ges", "scripts/bots/b.ges"));
        Assert.IsTrue(BuildGlob.Matches("data/?.gesd", "data/a.gesd"));
        Assert.IsFalse(BuildGlob.Matches("data/?.gesd", "data/ab.gesd"));
        Assert.IsTrue(BuildGlob.Matches("data/?.gesd", "data/\U0001F600.gesd"), "? takes one character, not one UTF-16 unit.");
        Assert.IsFalse(BuildGlob.Matches("data/?.gesd", "data/e\u0301.gesd"), "? takes one Unicode scalar, as the Swift CLI does.");
        Assert.IsFalse(BuildGlob.Matches("Data/*.gesd", "data/a.gesd"));
        Assert.IsTrue(BuildGlob.MatchesBelow("out/**/*.cs", "out/Wire"));
        Assert.IsTrue(BuildGlob.MatchesBelow("out/Wire/*.cs", "out/Wire"));
        Assert.IsFalse(BuildGlob.MatchesBelow("out/Wire", "out/Wire"), "A folder output is no file the literal pattern names.");
        Assert.IsTrue(BuildGlob.IsWithin("out/Wire/a.cs", "out/Wire"));
        Assert.IsFalse(BuildGlob.IsWithin("out/Wired/a.cs", "out/Wire"));
    }

    /// <summary>Verifies that expansion walks below the literal directory, sorts ordinally and needs a literal file to exist.</summary>
    [TestMethod]
    public void ExpansionSortsOrdinally()
    {
        foreach (var path in new[] { "s/b.ges", "s/C.ges", "s/x/a.ges", "s/x/y/z.ges", "s/note.txt" }) Write(path, "");
        CollectionAssert.AreEqual(new[] { "s/C.ges", "s/b.ges", "s/x/a.ges", "s/x/y/z.ges" }, BuildGlob.Expand(_directory, "s/**/*.ges"));
        CollectionAssert.AreEqual(new[] { "s/x/a.ges" }, BuildGlob.Expand(_directory, "s/*/*.ges"));
        CollectionAssert.AreEqual(new[] { "s/note.txt" }, BuildGlob.Expand(_directory, "s/note.txt"));
        Assert.IsEmpty(BuildGlob.Expand(_directory, "s/missing.txt"));
        Assert.IsEmpty(BuildGlob.Expand(_directory, "t/*.ges"));
    }

    /// <summary>Verifies relative display paths in both directions.</summary>
    [TestMethod]
    public void RelativePathsUseSlashes()
    {
        var root = Path.GetFullPath(_directory);
        Assert.AreEqual("game/out/a.cs", BuildGlob.Relative(root, Path.Combine(root, "game", "out", "a.cs")));
        Assert.AreEqual("../x", BuildGlob.Relative(Path.Combine(root, "game"), Path.Combine(root, "x")));
        Assert.AreEqual(".", BuildGlob.Relative(root, root));
    }

    /// <summary>Verifies that compile writes one Program per file below the folder, keeping the path below the pattern's literal
    /// directory, and that together compiles one Program from all files.</summary>
    [TestMethod]
    public void CompileKeepsPathsBelowThePattern()
    {
        Write("scripts/bots/scout.ges", string.Format(Bot, "scout"));
        Write("scripts/bots/air/guard.ges", string.Format(Bot, "guard"));
        Write("build.gesd", Header + """
            steps: [
              compile #each, files: ['scripts/**/*.ges'], folder: 'out/each'
              compile #one, files: ['scripts/bots/scout.ges'], together: true, output: 'out/all.gesb'
            ]
            """);
        var result = ToolProcess.Execute(_directory, "build");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        StringAssert.Contains(result.StandardOutput, "compile each: 2 files written to out/each.");
        StringAssert.Contains(result.StandardOutput, "compile one: out/all.gesb written.");
        Assert.IsTrue(File.Exists(Path.Combine(_directory, "out", "each", "bots", "scout.gesb")));
        Assert.IsTrue(File.Exists(Path.Combine(_directory, "out", "each", "bots", "air", "guard.gesb")));

        var again = ToolProcess.Execute(_directory, "build", "--check");
        Assert.AreEqual(0, again.ExitCode, again.StandardError);
        StringAssert.Contains(again.StandardOutput, "compile each: out/each unchanged (2 files).");
    }

    /// <summary>Verifies that a step that reads another step's output runs after it without `after`, and that a step limited
    /// to another system is skipped.</summary>
    [TestMethod]
    public void OutputsOrderTheirReaders()
    {
        Write("schemas/Pose.gess", "schema :Pose as { x: :Number between 0 and 10 step 1 }\n");
        var other = OperatingSystem.IsWindows() ? "linux" : "windows";
        Write("build.gesd", Header + $$"""
            sets: [set #base, files: ['schemas/Pose.gess'], set #generated, files: ['gen/Pose.gess']]
            steps: [
              hash #pin, set: generated, root: 'Pose', output: 'out/pose.hash'
              layout #seed, set: base, allRoots: true, output: 'gen/Pose.gess', systems: [#{{other}}]
            ]
            """);
        var plan = ToolProcess.Execute(_directory, "build", "--plan", "pin");
        Assert.AreEqual(0, plan.ExitCode, plan.StandardError);
        Assert.AreEqual($"skip layout seed: only on {other}.\nges schema hash gen/Pose.gess --root Pose > out/pose.hash\n", plan.StandardOutput.ReplaceLineEndings("\n"));
    }

    /// <summary>Verifies that every build error of the file is reported before any step runs.</summary>
    [TestMethod]
    public void ValidationStopsBeforeTheSteps()
    {
        Write("bot.ges", string.Format(Bot, "scout"));
        Write("build.gesd", Header + """
            steps: [
              compile #a, files: ['bot.ges'], output: 'out/a.gesb', together: true
              compile #b, files: ['bot.ges'], folder: 'out'
            ]
            """);
        var result = ToolProcess.Execute(_directory, "build");
        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual(string.Empty, result.StandardOutput);
        StringAssert.Contains(result.StandardError, "build.gesd(4,43): error build.outputConflict: The folder 'out' of compile b holds 'out/a.gesb', which compile a writes.");
        Assert.IsFalse(Directory.Exists(Path.Combine(_directory, "out")));
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
