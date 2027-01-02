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

    /// <summary>Verifies that absolute paths, which variables such as {root} give, keep their root.</summary>
    [TestMethod]
    public void AbsolutePathsKeepTheirRoot()
    {
        Assert.AreEqual("/b", BuildGlob.Normalize("/a/../b"));
        Assert.AreEqual("/", BuildGlob.Normalize("/.."));
        Assert.AreEqual("/x", BuildGlob.LiteralBase("/x/*.ges"));
        Assert.IsTrue(BuildGlob.Matches("/x/**/*.ges", "/x/y/a.ges"));
    }

    /// <summary>Verifies that variables, built-in and declared, replace their names in paths and texts, that braces escape, and
    /// that an unknown name stops the build before any step.</summary>
    [TestMethod]
    public void VariablesReplaceTheirNames()
    {
        Write("a.txt", "a\n");
        Write("build.gesd", Header + """
            variables: [variable #tool, default: 'sh']
            steps: [
              copy #c, files: ['a.txt'], folder: '{root}/out/{system}-{architecture}'
              run #r, program: '{tool}', arguments: ['{{tool}}', '{exe}x']
            ]
            """);
        var system = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        var folder = $"out/{system}-{BuildFile.Architecture}";
        var plan = ToolProcess.Execute(_directory, "build", "--plan");
        Assert.AreEqual(0, plan.ExitCode, plan.StandardError);
        Assert.AreEqual($"copy c: a.txt into {folder}.\nsh '{{tool}}' {(OperatingSystem.IsWindows() ? ".exex" : "x")}\n", plan.StandardOutput.ReplaceLineEndings("\n"));
        var copy = ToolProcess.Execute(_directory, "build", "c");
        Assert.AreEqual(0, copy.ExitCode, copy.StandardError);
        StringAssert.Contains(copy.StandardOutput, $"copy c: 1 file copied to {folder}.");
        Assert.IsTrue(File.Exists(Path.Combine(_directory, folder, "a.txt")));

        Write("build.gesd", Header + "steps: [copy #c, files: ['a.txt'], folder: 'out/{target}']\n");
        var unknown = ToolProcess.Execute(_directory, "build", "--plan");
        Assert.AreEqual(1, unknown.ExitCode);
        Assert.AreEqual("build.gesd(2,44): error build.unknownVariable: 'target' names no variable; declare it under variables.\n", unknown.StandardError.ReplaceLineEndings("\n"));
    }

    /// <summary>Verifies that copy steps share a folder, that clean removes only what none of them copies, and that copies keep
    /// the executable permission.</summary>
    [TestMethod]
    public void CopiesShareFoldersAndKeepPermissions()
    {
        Write("bin/tool", "#!/bin/sh\n");
        Write("data/a.txt", "a\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Path.Combine(_directory, "bin", "tool"), (UnixFileMode)0b111_101_101);
        Write("build.gesd", Header + """
            steps: [
              copy #binary, files: ['bin/tool'], folder: 'dist', clean: true
              copy #data, files: ['data/**'], base: '.', folder: 'dist', after: [binary]
            ]
            """);
        Write("dist/stale.txt", "old\n");
        var result = ToolProcess.Execute(_directory, "build");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        StringAssert.Contains(result.StandardOutput, "copy binary: 1 file copied to dist, 1 removed.\ncopy data: 1 file copied to dist.");
        Assert.IsFalse(File.Exists(Path.Combine(_directory, "dist", "stale.txt")));
        if (!OperatingSystem.IsWindows())
            Assert.AreEqual((UnixFileMode)0b111_101_101, File.GetUnixFileMode(Path.Combine(_directory, "dist", "tool")));
        var again = ToolProcess.Execute(_directory, "build", "--check");
        Assert.AreEqual(0, again.ExitCode, again.StandardError);
        StringAssert.Contains(again.StandardOutput, "copy binary: dist unchanged (1 file).\ncopy data: dist unchanged (1 file).");
    }

    /// <summary>Verifies when a file holds a header: each line once and in order within the first lines, with every line end, and
    /// only as the same bytes.</summary>
    [TestMethod]
    public void HeadersStandOnceAndInOrder()
    {
        const string missing = "build.missingHeader: 'B' is missing in the first 3 lines.";
        const string order = "build.missingHeader: The header lines do not stand once each and in order in the first 3 lines.";
        foreach (var (text, expected) in new (string, string?)[]
        {
            ("A\nB", null), ("\ufeff// A\r\n\r\n// B\r\n", null), ("#!\r# A\r# B\r", null), ("A\nB\nx\nA\n", null),
            ("\n\nA\nB\n", missing), ("A\nb\n", missing), ("B\nA\n", order), ("A B\n", order), ("A\nB\nB\n", order), ("A\nA B\nB", order),
            ("", "build.missingHeader: 'A' is missing in the first 3 lines.")
        })
            Assert.AreEqual(expected, BuildCommand.Context.HeaderFinding(System.Text.Encoding.UTF8.GetBytes(text), ["A"u8.ToArray(), "B"u8.ToArray()], 3), text);
        Assert.AreEqual("build.missingHeader: '\u00e9' is missing in the first line.", BuildCommand.Context.HeaderFinding("e\u0301"u8, ["\u00e9"u8.ToArray()], 1));
        Assert.AreEqual("cli.invalidEncoding: Expected valid UTF-8.", BuildCommand.Context.HeaderFinding([0x41, 0x0A, 0xED, 0xA0, 0x80], ["A"u8.ToArray()], 1));
    }

    /// <summary>Verifies that a headers step reports every file, leaves the files alone and is up to date until one changes.</summary>
    [TestMethod]
    public void HeadersStepReportsEveryFile()
    {
        Write("a.ts", "// A\n");
        Write("b.ts", "\n");
        Write("c.ts", "\n");
        Write("build.gesd", Header + "steps: [headers #license, lines: ['A'], files: ['*.ts'], within: 1]\n");
        var broken = ToolProcess.Execute(_directory, "build");
        Assert.AreEqual(1, broken.ExitCode);
        Assert.AreEqual("b.ts: error build.missingHeader: 'A' is missing in the first line.\nc.ts: error build.missingHeader: 'A' is missing in the first line.\nheaders license: failed.\n"
            + "build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license).\n", broken.StandardError.ReplaceLineEndings("\n"));
        Assert.AreEqual("\n", File.ReadAllText(Path.Combine(_directory, "b.ts")));
        Write("b.ts", "// A\n");
        Write("c.ts", "// A\n");
        var fixedFiles = ToolProcess.Execute(_directory, "build");
        Assert.AreEqual(0, fixedFiles.ExitCode, fixedFiles.StandardError);
        StringAssert.Contains(fixedFiles.StandardOutput, "headers license: 3 files checked.");
        StringAssert.Contains(ToolProcess.Execute(_directory, "build").StandardOutput, "headers license: up to date.");
    }

    /// <summary>Verifies that a run step's output lines carry the step's name on their own stream, also after the program
    /// closed its other stream, and that a failing program fails the step.</summary>
    [TestMethod]
    public void RunStepsPrefixTheirOutput()
    {
        if (OperatingSystem.IsWindows()) return;
        Write("build.gesd", Header + """
            steps: [
              run #say, program: 'sh', arguments: ['-c', 'echo out; echo err >&2; printf last']
              run #late, program: 'sh', arguments: ['-c', 'exec >&-; sleep 0.2; echo late >&2'], after: [say]
              run #stop, program: '/bin/sh', arguments: ['-c', 'exit 4'], after: [late]
            ]
            """);
        var result = ToolProcess.Execute(_directory, "build");
        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual("Build build.gesd, all steps: 3 steps.\nrun say: sh -c 'echo out; echo err >&2; printf last'\nsay | out\nsay | last\nrun say: done.\nrun late: sh -c 'exec >&-; sleep 0.2; echo late >&2'\nrun late: done.\nrun stop: /bin/sh -c 'exit 4'\n", result.StandardOutput);
        Assert.AreEqual("say | err\nlate | late\nrun stop: failed with exit code 4.\nbuild.gesd: error build.stepFailed: Build failed: 1 step failed (run stop).\n", result.StandardError);
    }

    /// <summary>Verifies that a second build finds every step up to date, and the state's canonical form beside the build file
    /// with its own .gitignore.</summary>
    [TestMethod]
    public void SecondBuildIsUpToDate()
    {
        Write("World.gess", "schema :Pose as { x: :Number between 0 and 10 step 1 }\n");
        Write("bots/scout.ges", string.Format(Bot, "scout"));
        Write("build.gesd", Header + """
            sets: [set #world, files: ['World.gess']]
            steps: [
              layout #types, set: world, allRoots: true, output: 'out/types.json'
              compile #programs, files: ['bots/*.ges'], folder: 'out/programs'
              scripts #bots, files: ['bots/*.ges']
            ]
            """);
        var first = ToolProcess.Execute(_directory, "build");
        Assert.AreEqual(0, first.ExitCode, first.StandardError);
        StringAssert.Contains(first.StandardOutput, "Built all steps: 3 steps done (");
        var second = ToolProcess.Execute(_directory, "build");
        Assert.AreEqual(0, second.ExitCode, second.StandardError);
        StringAssert.Contains(second.StandardOutput, "layout types: up to date.\ncompile programs: up to date.\nscripts bots: up to date.\nBuilt all steps: 0 steps done, 3 up to date (");
        var state = File.ReadAllText(Path.Combine(_directory, ".ges-build", "state.json"));
        StringAssert.Matches(state, new System.Text.RegularExpressions.Regex("""^\{"steps":\{"bots":"[0-9a-f]{64}","programs":"[0-9a-f]{64}","types":"[0-9a-f]{64}"\},"version":1\}\n$"""));
        Assert.AreEqual("*\n", File.ReadAllText(Path.Combine(_directory, ".ges-build", ".gitignore")));

        // Keys name paths relative to the build file, so another current directory finds the steps up to date too.
        var elsewhere = ToolProcess.Execute(Path.Combine(_directory, "bots"), "build", "../build.gesd");
        Assert.AreEqual(0, elsewhere.ExitCode, elsewhere.StandardError);
        StringAssert.Contains(elsewhere.StandardOutput, "Built all steps: 0 steps done, 3 up to date (");

        // --check and --plan neither read nor write the state.
        var check = ToolProcess.Execute(_directory, "build", "--check");
        Assert.AreEqual(0, check.ExitCode, check.StandardError);
        StringAssert.Contains(check.StandardOutput, "layout types: out/types.json unchanged.");
        Assert.AreEqual(state, File.ReadAllText(Path.Combine(_directory, ".ges-build", "state.json")));
    }

    /// <summary>Verifies that another CLI, also one with the same version, runs every step again, and that a CLI whose identity
    /// is unknown runs every step and forgets its key. The build runs in process, with the identity injected.</summary>
    [TestMethod]
    [DoNotParallelize]
    public void AnotherCliRunsEveryStepAgain()
    {
        Write("World.gess", "schema :Pose as { x: :Number between 0 and 10 step 1 }\n");
        Write("build.gesd", Header + """
            sets: [set #world, files: ['World.gess']]
            steps: [layout #types, set: world, allRoots: true, output: 'out/types.json']
            """);
        var path = Path.Combine(_directory, "build.gesd");
        var state = Path.Combine(_directory, ".ges-build", "state.json");
        var output = Console.Out;
        var error = Console.Error;
        try
        {
            string Build(string? tool, bool computed = false)
            {
                if (computed) BuildState.ResetTool();
                else BuildState.UseTool(tool);
                var captured = new StringWriter();
                Console.SetOut(captured);
                Console.SetError(captured);
                Assert.AreEqual(0, BuildCommand.Run([path]), captured.ToString());
                return captured.ToString();
            }

            Assert.IsFalse(Build("dotnet ges test 1").Contains("up to date", StringComparison.Ordinal));
            StringAssert.Contains(Build("dotnet ges test 1"), "layout types: up to date.");
            var recorded = File.ReadAllText(state);
            Assert.IsFalse(Build("dotnet ges test 2").Contains("up to date", StringComparison.Ordinal));
            Assert.AreNotEqual(recorded, File.ReadAllText(state));
            StringAssert.Contains(Build("dotnet ges test 2"), "layout types: up to date.");

            // Without an identity every step runs and the state forgets it.
            Assert.IsFalse(Build(null).Contains("up to date", StringComparison.Ordinal));
            Assert.IsFalse(Build(null).Contains("up to date", StringComparison.Ordinal));
            Assert.AreEqual("{\"steps\":{},\"version\":1}\n", File.ReadAllText(state));

            // The identity the CLI computes from its own files stays the same within a process.
            Assert.IsFalse(Build(null, computed: true).Contains("up to date", StringComparison.Ordinal));
            StringAssert.Contains(Build(null, computed: true), "layout types: up to date.");
        }
        finally
        {
            BuildState.ResetTool();
            Console.SetOut(output);
            Console.SetError(error);
        }
    }

    /// <summary>Verifies that a changed input, a hand-edited or deleted output and changed parameters or variables run the steps
    /// they concern again, and only those.</summary>
    [TestMethod]
    public void ChangesRunTheirStepsAgain()
    {
        if (OperatingSystem.IsWindows()) return;
        Write("World.gess", "parameter width: :Quantity(m)\nschema :Pose as { x: :Quantity(m) between 0m and width step 1m }\n");
        Write("bots/scout.ges", string.Format(Bot, "scout"));
        Write("build.gesd", Header + """
            variables: [variable #mode, default: 'debug']
            sets: [set #world, files: ['World.gess'], parameters: [width: 40m]]
            steps: [
              layout #types, set: world, allRoots: true, output: 'out/types.json'
              compile #programs, files: ['bots/*.ges'], folder: 'out/programs'
              run #stamp, program: 'sh', arguments: ['-c', 'echo "$0" > out/stamp.txt', '{mode}'], inputs: ['out/types.json'], outputs: ['out/stamp.*']
            ]
            """);
        Assert.AreEqual(0, ToolProcess.Execute(_directory, "build").ExitCode);
        AssertRuns(["programs"], () => Write("bots/scout.ges", string.Format(Bot, "scout2")));
        AssertRuns(["types"], () => Write("out/types.json", "{}\n"));
        AssertRuns(["programs"], () => File.Delete(Path.Combine(_directory, "out", "programs", "scout.gesb")));
        AssertRuns(["stamp"], () => Write("out/stamp.txt", "edited\n"));
        AssertRuns([], () => Write("out/note.md", "not an output\n"));
        AssertRuns(["stamp"], () => Write("out/stamp.old", "an output\n"));
        AssertRuns(["stamp"], () => { }, "--set", "mode=release");
        Assert.AreEqual("release\n", File.ReadAllText(Path.Combine(_directory, "out", "stamp.txt")));
        AssertRuns(["types", "stamp"], () => { }, "--param", "width=50m");
        AssertRuns(["types", "stamp"], () => { });
        AssertRuns([], () => { });
    }

    /// <summary>Verifies that a run step without inputs always runs, that --force runs every step, that a damaged state builds
    /// every step without failing, and that a failed step forgets its key.</summary>
    [TestMethod]
    public void ForceDamageAndFailuresRunStepsAgain()
    {
        if (OperatingSystem.IsWindows()) return;
        Write("World.gess", "schema :Pose as { x: :Number between 0 and 10 step 1 }\n");
        Write("build.gesd", Header + """
            sets: [set #world, files: ['World.gess']]
            steps: [
              layout #types, set: world, allRoots: true, output: 'out/types.json'
              run #always, program: 'sh', arguments: ['-c', 'echo ran']
            ]
            """);
        Assert.AreEqual(0, ToolProcess.Execute(_directory, "build").ExitCode);
        AssertRuns(["always"], () => { });
        AssertRuns(["types", "always"], () => { }, "--force");
        AssertRuns(["types", "always"], () => Write(".ges-build/state.json", "{\"steps\":{\"types\":\"x\"},\"version\":1}\n"));
        AssertRuns(["types", "always"], () => Write(".ges-build/state.json", "{\"steps\":{},\"version\":2}\n"));
        AssertRuns(["always"], () => { });
        // A damaged entry empties the whole state, also the valid entries before it.
        var valid = File.ReadAllText(Path.Combine(_directory, ".ges-build", "state.json"));
        AssertRuns(["types", "always"], () => Write(".ges-build/state.json", valid.Replace("},\"version\"", ",\"zz\":\"x\"},\"version\"", StringComparison.Ordinal)));
        AssertRuns(["always"], () => { });

        Write("World.gess", "schema :Pose as { x: :Nmber }\n");
        var failed = ToolProcess.Execute(_directory, "build", "types");
        Assert.AreEqual(1, failed.ExitCode);
        StringAssert.DoesNotMatch(File.ReadAllText(Path.Combine(_directory, ".ges-build", "state.json")), new System.Text.RegularExpressions.Regex("types"));
        Write("World.gess", "schema :Pose as { x: :Number between 0 and 10 step 1 }\n");
        var again = ToolProcess.Execute(_directory, "build", "types");
        Assert.AreEqual(0, again.ExitCode, again.StandardError);
        StringAssert.Contains(again.StandardOutput, "layout types: out/types.json unchanged.");
    }

    /// <summary>Verifies that a step records the inputs it read: an input changed while the step runs runs it again.</summary>
    [TestMethod]
    public void InputsChangedWhileRunningRunTheStepAgain()
    {
        if (OperatingSystem.IsWindows()) return;
        Write("in.txt", "1\n");
        Write("build.gesd", Header + """
            steps: [run #grow, program: 'sh', arguments: ['-c', 'echo 2 >> in.txt'], inputs: ['in.txt']]
            """);
        Assert.AreEqual(0, ToolProcess.Execute(_directory, "build").ExitCode);
        AssertRuns(["grow"], () => { });
        AssertRuns(["grow"], () => { });
    }

    /// <summary>Verifies that a step's record keeps the entries another build of the same build file wrote meanwhile.</summary>
    [TestMethod]
    public void RecordsKeepTheStepsOfOtherBuilds()
    {
        if (OperatingSystem.IsWindows()) return;
        var other = new string('0', 64);
        Write("in.txt", "1\n");
        // The step writes the state as another build recording the step theirs would while this one runs.
        Write("theirs.json", "{\"steps\":{\"theirs\":\"" + other + "\"},\"version\":1}\n");
        Write("build.gesd", Header + """
            steps: [
              run #mine, program: 'sh', arguments: ['-c', 'mkdir -p .ges-build && cp theirs.json .ges-build/state.json'], inputs: ['in.txt']
              run #theirs, program: 'sh', arguments: ['-c', 'echo theirs'], inputs: ['in.txt']
            ]
            """);
        var result = ToolProcess.Execute(_directory, "build", "mine");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        StringAssert.Matches(File.ReadAllText(Path.Combine(_directory, ".ges-build", "state.json")),
            new System.Text.RegularExpressions.Regex("^\\{\"steps\":\\{\"mine\":\"[0-9a-f]{64}\",\"theirs\":\"" + other + "\"\\},\"version\":1\\}\n$"));
    }

    /// <summary>Verifies that builds recording at the same time keep every step: each record merges its entry into the latest
    /// state under the lock of state.lock, which also keeps the lock file out of the keys.</summary>
    [TestMethod]
    public void ConcurrentRecordsKeepEveryStep()
    {
        const int Count = 24;
        var steps = Enumerable.Range(0, Count).Select(index => "step" + index.ToString("00", System.Globalization.CultureInfo.InvariantCulture)).ToList();
        for (var round = 0; round < 3; round++)
        {
            var key = round.ToString("x", System.Globalization.CultureInfo.InvariantCulture).PadLeft(64, 'a');
            using var start = new Barrier(Count);
            var threads = steps.Select(step => new Thread(() =>
            {
                var state = BuildState.Read(_directory, _directory, steps);
                start.SignalAndWait();
                state.Record(step, key);
            })).ToList();
            foreach (var thread in threads) thread.Start();
            foreach (var thread in threads) thread.Join();
            var expected = "{\"steps\":{" + string.Join(',', steps.Select(step => $"\"{step}\":\"{key}\"")) + "},\"version\":1}\n";
            Assert.AreEqual(expected, File.ReadAllText(Path.Combine(_directory, ".ges-build", "state.json")), $"Round {round} lost entries.");
        }
        CollectionAssert.AreEquivalent(new[] { ".gitignore", "state.json", "state.lock" }, Directory.GetFiles(Path.Combine(_directory, ".ges-build")).Select(Path.GetFileName).ToArray());
    }

    /// <summary>Verifies that an input named as a symbolic link counts with the content of the file it points to, for a copy
    /// step and a run step, and that a link that points to nothing matches nothing.</summary>
    [TestMethod]
    public void LinkedInputsCountWithTheirTarget()
    {
        if (OperatingSystem.IsWindows()) return;
        Write("real.txt", "one\n");
        File.CreateSymbolicLink(Path.Combine(_directory, "linked.txt"), "real.txt");
        Write("build.gesd", Header + """
            steps: [
              copy #dist, files: ['linked.txt'], folder: 'dist'
              run #show, program: 'sh', arguments: ['-c', 'cat linked.txt'], inputs: ['linked.txt']
            ]
            """);
        Assert.AreEqual(0, ToolProcess.Execute(_directory, "build").ExitCode);
        AssertRuns([], () => { });
        AssertRuns(["dist", "show"], () => Write("real.txt", "two\n"));
        Assert.AreEqual("two\n", File.ReadAllText(Path.Combine(_directory, "dist", "linked.txt")));
        AssertRuns(["dist", "show"], () =>
        {
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Path.Combine(_directory, "real.txt"), (UnixFileMode)0b111_101_101);
        });
        AssertRuns([], () => { });

        File.Delete(Path.Combine(_directory, "real.txt"));
        var dangling = ToolProcess.Execute(_directory, "build");
        Assert.AreEqual(1, dangling.ExitCode, dangling.StandardOutput);
        StringAssert.Contains(dangling.StandardError, "build.noMatch");
    }

    // Changes the project, builds it and checks which steps ran; every other step is up to date.
    private void AssertRuns(string[] steps, Action change, params string[] options)
    {
        change();
        var result = ToolProcess.Execute(_directory, ["build", .. options]);
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        var lines = result.StandardOutput.ReplaceLineEndings("\n").Split('\n');
        var ran = lines.Where(line => line.Contains(": ", StringComparison.Ordinal) && !line.Contains(" | ", StringComparison.Ordinal) && !line.StartsWith("Buil", StringComparison.Ordinal)
                && !line.EndsWith(": up to date.", StringComparison.Ordinal) && !line.EndsWith(": done.", StringComparison.Ordinal))
            .Select(line => line[(line.IndexOf(' ') + 1)..line.IndexOf(':')]).ToArray();
        CollectionAssert.AreEqual(steps, ran, result.StandardOutput);
    }

    /// <summary>Verifies that --watch builds the steps a change concerns and those that depend on them again, keeps watching
    /// after a failed build, keeps the previous build file while a changed one has errors, reads a valid one again, and ends
    /// with 130 on SIGINT; and that it does not go with --check or --plan.</summary>
    [TestMethod]
    public void WatchBuildsTheChangedStepsAgain()
    {
        if (OperatingSystem.IsWindows()) return;
        var build = Header + """
            steps: [
              run #join, program: 'sh', arguments: ['-c', 'mkdir -p out && cat src/*.txt > out/all.txt && ! grep -q fail out/all.txt && echo joined'], inputs: ['src/*.txt'], outputs: ['out/all.txt']
              run #count, program: 'sh', arguments: ['-c', 'wc -l < out/all.txt | tr -d " "'], inputs: ['out/all.txt']
              run #other, program: 'sh', arguments: ['-c', 'echo other'], inputs: ['other.txt']
            ]
            """;
        Write("build.gesd", build);
        Write("src/a.txt", "a\n");
        Write("other.txt", "o\n");
        foreach (var option in new[] { "--check", "--plan" })
        {
            var usage = ToolProcess.Execute(_directory, "build", "--watch", option);
            Assert.AreEqual(2, usage.ExitCode);
            Assert.AreEqual("error cli.usage: --watch builds again when files change; it does not go with --check or --plan. Run 'dotnet ges build --help' for usage.\n", usage.StandardError);
        }

        using var watch = new ToolWatch(_directory, "build", "--watch");
        watch.WaitFor("watch: waiting for changes.");
        Write("src/b.txt", "b\n");
        watch.WaitFor("watch: waiting for changes.", 2);
        StringAssert.Contains(watch.Output, "watch: waiting for changes.\nwatch: src/b.txt changed, rebuilding.\nBuild build.gesd, all steps: 2 steps.\n"
            + "run join: sh -c 'mkdir -p out && cat src/*.txt > out/all.txt && ! grep -q fail out/all.txt && echo joined'\njoin | joined\nrun join: done.\n"
            + "run count: sh -c 'wc -l < out/all.txt | tr -d \" \"'\ncount | 2\nrun count: done.\nBuilt all steps: 2 steps done (");
        Assert.AreEqual(1, watch.Count("other | other"), "A step whose inputs did not change does not run again.");
        Write("src/a.txt", "fail\n");
        watch.WaitFor("watch: waiting for changes.", 3);
        // Standard error is read apart from standard output, so its lines are awaited on their own.
        watch.WaitFor("build.gesd: error build.stepFailed: Build failed: 1 step failed (run join), 1 step not run.");
        StringAssert.Contains(watch.Error, "run join: failed with exit code 1.\nbuild.gesd: error build.stepFailed: Build failed: 1 step failed (run join), 1 step not run.\n");
        Write("build.gesd", Header + "steps: [x]\n");
        watch.WaitFor("watch: waiting for changes.", 4);
        watch.WaitFor("watch: build.gesd has errors; the previous version stays in use.");
        StringAssert.EndsWith(watch.Error, "watch: build.gesd has errors; the previous version stays in use.\n");
        Write("src/a.txt", "a\n");
        Write("build.gesd", build.Replace("echo other", "echo again", StringComparison.Ordinal));
        watch.WaitFor("watch: waiting for changes.", 5);
        StringAssert.Contains(watch.Output, "watch: build.gesd changed, reloading.\nBuild build.gesd, all steps: 3 steps.\n");
        Assert.AreEqual(1, watch.Count("other | again"));
        Assert.AreEqual(130, watch.Interrupt());
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
