// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.RegularExpressions;
using GameEventScript.Api;
using GameEventScript.Tool;

namespace GameEventScript.Tests.Native.Tool;

/// <summary>Verifies CLI checking, scenario loading, console output, and process exit codes using the existing compiler and host.</summary>
[TestClass]
public sealed class GameEventScriptCheckRunCommandTests
{
    private string _directory = null!;
    /// <summary>Ensures REPL diagnostics explain unknown types instead of repeating a diagnostic code.</summary>
    [TestMethod]
    public void InteractiveUnknownTypeHasReadableDiagnostic()
    {
        var result = ToolProcess.ExecuteWithInput(_directory, "let x be [1, 2, 3]; let y be :Data(input: x)\n:quit\n", "run", "--interactive", "--quiet");
        Assert.AreEqual(1, result.ExitCode);
        StringAssert.Contains(result.StandardError, "validate.invalidTypeConstructor");
        StringAssert.Contains(result.StandardError, "Unknown type constructor ':Data'");
        Assert.IsFalse(result.StandardError.Contains("validate.invalidTypeConstructor: validate.invalidTypeConstructor", StringComparison.Ordinal));
    }

    private const string ProgramSource = "module game\non Start(value) { emit ConsoleOut(value: value + 1) }\n";
    private const string ScenarioSource = "module scenario\non initialization { emit Start(value: 41) }\n";

    /// <summary>Checks that batch execution waits for chained delayed outputs and their final exit code.</summary>
    [TestMethod]
    public void RunWaitsForAllDelayedMessages()
    {
        Write("delayed.ges", "on Main(args) { emit after 0.01s Tick() }\non Tick { emit ConsoleOut('delayed'); emit after 0.01s ErrorCode(7) }");
        var result = Run("run", "delayed.ges", "--quiet");
        Assert.AreEqual(7, result.ExitCode, result.StandardError);
        Assert.AreEqual(Lines("delayed"), result.StandardOutput);
    }

    /// <summary>Creates an isolated CLI workspace under artifacts.</summary>
    [TestInitialize]
    public void CreateWorkspace()
    {
        _directory = Path.Combine(TestRepositoryPaths.Root, "artifacts", "csharp", "tests", "tool", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Removes the isolated CLI workspace.</summary>
    [TestCleanup]
    public void DeleteWorkspace() => Directory.Delete(_directory, true);

    /// <summary>Verifies source aggregation, wildcard deduplication, reporting, and absence of execution or artifact writes.</summary>
    /// <param name="option">The output verbosity option.</param>
    [TestMethod]
    [DataRow("--quiet")]
    [DataRow("--verbose")]
    public void CheckCompilesSourcesWithoutWritingOrExecuting(string option)
    {
        Write("a.ges", "module check\non initialization { publish MustNotRun(value: $answer) }\n");
        Write("b.ges", "module check\nconstant $answer be 42\n");
        var previous = new byte[] { 1, 2, 3 };
        File.WriteAllBytes(Path.Combine(_directory, "a.gesb"), previous);
        var result = Run("check", "*.ges", "a.ges", option, "--messages", "off");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        Assert.AreEqual(string.Empty, result.StandardError);
        CollectionAssert.AreEqual(previous, File.ReadAllBytes(Path.Combine(_directory, "a.gesb")));
        Assert.HasCount(3, Directory.GetFiles(_directory));
        Assert.IsFalse(result.StandardOutput.Contains("publish MustNotRun", StringComparison.Ordinal));
        if (option == "--quiet") Assert.AreEqual(string.Empty, result.StandardOutput);
        else
        {
            StringAssert.Contains(result.StandardOutput, "Checked successfully.");
            StringAssert.Contains(result.StandardOutput, "Sources (2):");
            StringAssert.Contains(result.StandardOutput, "Required registers:");
        }
    }

    /// <summary>Verifies that check, compile and run print the compiler's warnings to stderr, also with --quiet, and keep the exit code; the console and scenarios print none.</summary>
    [TestMethod]
    public void CompilerWarningsGoToStandardError()
    {
        Write("target.gess", "schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 9\n");
        Write("a.ges", "module m\non changeRequest(request) for @Target {\n  accept\n  reject\n}\non Main(args) { emit ConsoleOut('must not run') }\n");
        Write("b.ges", "module m\non Other {\n  emit ConsoleOut('b')\n}\n");
        Write("scenario.ges", "module scenario\non initialization { emit ConsoleOut('scenario') }\n");
        var warning = "a.ges(4,3): warning validate.unreachableStatement: No path reaches this statement after 'accept'." + Environment.NewLine;
        foreach (var command in new[] { new[] { "check", "b.ges", "a.ges" }, ["compile", "b.ges", "a.ges", "-o", "m.gesb"] })
        {
            var quiet = Run([.. command, "--schema", "target.gess", "--quiet", "--messages", "off"]);
            Assert.AreEqual((0, string.Empty, warning), (quiet.ExitCode, quiet.StandardOutput, quiet.StandardError));
            var report = Run([.. command, "--schema", "target.gess", "--messages", "off"]);
            Assert.AreEqual((0, warning), (report.ExitCode, report.StandardError));
            Assert.IsFalse(report.StandardOutput.Contains("warning", StringComparison.Ordinal), report.StandardOutput);
        }

        // The CLI registers no source for @Target, so the program compiles with its warning and does not link.
        const string link = "link: error link.invalidChangeRequestHandler: ";
        var run = Run("run", "a.ges", "--schema", "target.gess", "--quiet", "--messages", "off");
        Assert.AreEqual((1, string.Empty), (run.ExitCode, run.StandardOutput));
        Assert.IsTrue(run.StandardError.StartsWith(warning + link, StringComparison.Ordinal), run.StandardError);
        foreach (var mode in new[] { new[] { "--interactive" }, ["--scenario", "scenario.ges"] })
        {
            var other = Run(["run", "a.ges", "--schema", "target.gess", "--quiet", .. mode]);
            Assert.AreEqual(1, other.ExitCode);
            Assert.IsTrue(other.StandardError.StartsWith(link, StringComparison.Ordinal), other.StandardError);
        }

        // Errors and warnings stand in one list by position; the script fails for its error.
        Write("a.ges", "module m\non changeRequest(request) for @Target {\n  accept\n  reject\n}\non Main(args) { emit ConsoleOut(missing) }\n");
        var failed = Run("check", "a.ges", "--schema", "target.gess", "--quiet");
        Assert.AreEqual(1, failed.ExitCode);
        Assert.IsTrue(failed.StandardError.StartsWith(warning + "a.ges(6,33): error validate.unresolvedVariable: ", StringComparison.Ordinal), failed.StandardError);
        var ranges = Run("check", "a.ges", "--schema", "target.gess", "--quiet", "--ranges");
        Assert.IsTrue(ranges.StandardError.StartsWith("a.ges(4,3,4,9): warning ", StringComparison.Ordinal), ranges.StandardError);
        Assert.IsTrue(ranges.StandardError.Contains("a.ges(6,33,6,40): error ", StringComparison.Ordinal), ranges.StandardError);
    }

    /// <summary>Verifies what the CLI imports by itself, the levels of --messages, the note about them, and that the console and scenarios judge no message.</summary>
    [TestMethod]
    public void MessagesAreJudgedAgainstWhatTheCliImports()
    {
        Write("contract.gess", "module contract\nmessage Hit(part: :Text)\n");
        Write("a.ges", "module m\nimport inbound Hit from contract\nimport outbound Hit from contract\non Main(args) { emit ConsoleOut('a')\n  emit ErrorCode(0)\n  emit Lost() }\non Main { emit ConsoleErr('b') }\n");
        Write("scenario.ges", "module scenario\non initialization { emit Main(args: []) }\n");
        string[] options = ["a.ges", "--schema", "contract.gess"];
        static string Report(string severity) => string.Concat(new[]
        {
            $"a.ges(6,8): {severity} validate.undeliverableSend: Nothing takes the message Lost(). This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it.",
            $"a.ges(7,1): {severity} validate.unreachableHandler: No message reaches the handler Main(). The closest is Main(args)."
        }.Select(line => line + Environment.NewLine));
        var note = "note: Messages are checked against what schemas declare and imports bring. '--messages off' turns that off." + Environment.NewLine;
        (int, string, string) Observe(params string[] arguments) => Run(arguments) is var result ? (result.ExitCode, result.StandardOutput, result.StandardError) : default;
        foreach (var command in new[] { "check", "compile", "run" })
        {
            var output = command == "run" ? "a" + Environment.NewLine : string.Empty;
            Assert.AreEqual((0, output, Report("warning")), Observe([command, .. options, "--quiet"]), command);
            Assert.AreEqual((0, output, Report("warning")), Observe([command, .. options, "--quiet", "--messages", "warn"]), command);
            Assert.AreEqual((0, output, string.Empty), Observe([command, .. options, "--quiet", "--messages", "off"]), command);
            // An error of run names its program and symbol behind the text.
            var (code, printed, errors) = Observe([command, .. options, "--quiet", "--messages", "error"]);
            Assert.AreEqual((1, string.Empty, Report("error")), (code, printed, string.Concat(errors.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(" [")[0] + Environment.NewLine))), command);
            StringAssert.Contains(Observe([command, .. options]).Item3, Report("warning") + note, command);
            Assert.IsFalse(Observe([command, .. options, "--messages", "warn"]).Item3.Contains("note:", StringComparison.Ordinal), command);
        }

        // A list of imports is the whole list for check and compile; run knows its own messages always.
        var listed = Observe(["check", .. options, "--quiet", "--import", ""]).Item3;
        CollectionAssert.AreEqual(new[] { "4,1", "4,22", "5,8", "6,8", "7,1", "7,16" }, listed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(line => line[6..line.IndexOf(')')]).ToArray());
        Assert.AreEqual(Report("warning"), Observe(["check", .. options, "--quiet", "--import", "inbound Main from ges.cli", "--import", "outbound Console by name from ges.cli"]).Item3);
        Assert.AreEqual(Report("warning"), Observe(["run", .. options, "--quiet", "--import", ""]).Item3);

        // Scenarios and the console send what they like, so nothing is judged, and a level is no option there. A binary is not judged again.
        foreach (var mode in new[] { new[] { "--interactive" }, ["--scenario", "scenario.ges"] })
        {
            Assert.AreEqual(string.Empty, ToolProcess.ExecuteWithInput(_directory, ":quit\n", ["run", .. options, "--quiet", .. mode]).StandardError);
            var refused = Observe(["run", .. options, .. mode, "--messages", "warn"]);
            Assert.AreEqual(2, refused.Item1);
            StringAssert.Contains(refused.Item3, "error cli.usage: --messages is available only when running Main; a scenario or the console exchanges further messages.");
        }

        Assert.AreEqual((0, "a" + Environment.NewLine, string.Empty), Observe("run", "a.gesb", "--messages", "error", "--quiet"));
        foreach (var (level, message) in new[] { (new[] { "--messages", "strict" }, "Specify off, warn or error after --messages."), (["--messages", "off", "--messages", "off"], "Specify --messages only once.") })
        {
            var refused = Observe(["check", .. options, .. level]);
            Assert.AreEqual(2, refused.Item1);
            StringAssert.Contains(refused.Item3, "error cli.usage: " + message);
        }
    }

    /// <summary>Verifies source and precompiled execution through a separately compiled scenario.</summary>
    /// <param name="binary">Whether the main program is precompiled.</param>
    /// <param name="debug">Whether a precompiled input includes debug metadata.</param>
    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(true, false)]
    public void RunScenarioProducesConsolePublications(bool binary, bool debug)
    {
        Write("game.ges", ProgramSource);
        Write("scenario.ges", ScenarioSource);
        var input = "game.ges";
        if (binary)
        {
            input = "game.gesb";
            var program = new GesProgramBuilder().WithDebugInfo(debug ? GesDebugInfoOptions.All : GesDebugInfoOptions.None).AddScript(ProgramSource).Compile();
            File.WriteAllBytes(Path.Combine(_directory, input), program.Encode());
        }
        var original = File.ReadAllBytes(Path.Combine(_directory, input));
        var result = Run("run", input, "--scenario", "scenario.ges", "--seed", "42");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        Assert.AreEqual(Lines("42"), result.StandardOutput);
        StringAssert.Contains(result.StandardError, "Run completed:");
        CollectionAssert.AreEqual(original, File.ReadAllBytes(Path.Combine(_directory, input)));
        Assert.HasCount(binary ? 3 : 2, Directory.GetFiles(_directory));
    }

    /// <summary>Verifies that all programs are loaded before pumping and initialization follows load order.</summary>
    [TestMethod]
    public void RunLoadsScenarioHandlersBeforeMainInitialization()
    {
        Write("game.ges", "module game\non initialization { emit Ready }\n");
        Write("scenario.ges", "module scenario\non initialization { emit ConsoleOut(value: 'scenario ready') }\non Ready { emit ConsoleOut(value: 'observed') }\n");
        var result = Run("run", "game.ges", "--scenario", "scenario.ges", "--quiet");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        Assert.AreEqual(string.Empty, result.StandardError);
        Assert.AreEqual(Lines("scenario ready", "observed"), result.StandardOutput);
    }

    /// <summary>Verifies wildcard source aggregation independently for the main program and scenario, including BOM input.</summary>
    [TestMethod]
    public void RunCompilesMainAndScenarioSourceGroupsInOrder()
    {
        Write("main-a.ges", "module game\non Start(value) { emit ConsoleOut(value: value + $offset) }\n");
        Write("main-b.ges", "module game\nconstant $offset be 1\n");
        Write("scenario-a.ges", "module scenario\non initialization { emit Start(value: $answer) }\n");
        File.WriteAllText(Path.Combine(_directory, "scenario-b.ges"), "module scenario\nconstant $answer be 41\n", new UTF8Encoding(true, true));
        var result = Run("run", "main-*.ges", "main-a.ges", "--scenario", "scenario-a.ges", "--scenario", "scenario-b.ges", "--verbose");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        Assert.AreEqual(Lines("42"), result.StandardOutput);
        StringAssert.Matches(result.StandardError, new Regex(@"dispatch #\d+ Start\(value\)"));
        Assert.HasCount(4, Directory.GetFiles(_directory));
    }

    /// <summary>Verifies that omitting a scenario requires a matching Main entry point.</summary>
    [TestMethod]
    public void RunWithoutScenarioRequiresMain()
    {
        Write("game.ges", ProgramSource);
        var result = Run("run", "game.ges");
        Assert.AreEqual(1, result.ExitCode, result.StandardError);
        Assert.AreEqual(string.Empty, result.StandardOutput);
        StringAssert.Contains(result.StandardError, "cli.missingMain");
    }

    /// <summary>Verifies seed parsing and repeatable output from independent CLI processes.</summary>
    [TestMethod]
    public void RunSeedReproducesRandomOutput()
    {
        Write("game.ges", "on Main(args) { emit ConsoleOut(value: random from 1 to 1000000) }\n");
        var first = Run("run", "game.ges", "--seed", "-9223372036854775808", "--quiet");
        var second = Run("run", "game.ges", "--seed", "-9223372036854775808", "--quiet");
        Assert.AreEqual(0, first.ExitCode, first.StandardError);
        Assert.AreEqual(0, second.ExitCode, second.StandardError);
        Assert.IsTrue(long.TryParse(first.StandardOutput.Trim(), out var rolled) && rolled is >= 1 and <= 1000000, first.StandardOutput);
        Assert.AreEqual(first.StandardOutput, second.StandardOutput);
        Assert.AreEqual(string.Empty, first.StandardError);
    }

    /// <summary>Verifies text escaping and visibility of unmatched emit attempts in the verbose trace only.</summary>
    [TestMethod]
    public void RunPrintsUnmatchedEmitsAndEscapesText()
    {
        Write("game.ges", "on Main(args) { emit Unhandled(text: \"hello\nworld\") }\n");
        var result = Run("run", "game.ges", "--verbose");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        Assert.AreEqual(string.Empty, result.StandardOutput);
        StringAssert.Contains(result.StandardError, "emit Unhandled(text: \"hello\\nworld\") [not queued]");
    }

    /// <summary>Verifies that a failed initial group reports its scheduled message as discarded in the verbose trace.</summary>
    [TestMethod]
    public void RunTracesDiscardedScheduledMessages()
    {
        Write("game.ges", "on initialization {\n  emit after 1s Tick()\n  for item in [1, 2, 3, 4, 5, 6, 7, 8, 9, 10] { let doubled be item * 2 }\n}\non Tick {}\non Main(args) {}\n");
        var result = Run("run", "game.ges", "--verbose", "--max-steps", "10");
        Assert.AreEqual(1, result.ExitCode, result.StandardError);
        StringAssert.Matches(result.StandardError, new Regex(@"emit #2 Tick\r?\nerror cli\.runtimeLimit: MaxExecutionSteps=10: [^\r\n]*\r?\ndiscard #2\r?\n"));
    }

    /// <summary>Verifies that the verbose trace reports delayed sends with their send ID and local deadline.</summary>
    [TestMethod]
    public void RunTracesScheduledMessages()
    {
        Write("game.ges", "on Main(args) { emit after 0.001s Later(); publish after 0.002s Out() }\non Later {}\n");
        var result = Run("run", "game.ges", "--verbose");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        StringAssert.Matches(
            result.StandardError,
            new Regex(@"dispatch #1 Main\(args\) <- Main\(args: \[\]\)\r?\nschedule #2 emit Later at (\d{4}-\d{2}-\d{2} )?\d{2}:\d{2}:\d{2}\.\d{3}\r?\nemit #2 Later\r?\n"
                + @"schedule #3 publish Out at (\d{4}-\d{2}-\d{2} )?\d{2}:\d{2}:\d{2}\.\d{3}"));
    }

    /// <summary>Verifies that trace deadlines are shown as local wall-clock times, with the date when not today.</summary>
    [TestMethod]
    public void RunClockShowsDeadlinesAsLocalTimes()
    {
        var clock = new RunClock();
        StringAssert.Matches(clock.FormatDeadline(172_800_000_000), new Regex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}$"));
        StringAssert.StartsWith(clock.FormatDeadline(long.MaxValue), "in ");
    }

    /// <summary>Verifies bounded termination of an event cycle and per-handler execution limits.</summary>
    /// <param name="option">The runtime limit option.</param>
    /// <param name="value">The configured limit.</param>
    /// <param name="limitName">The expected runtime limit identity.</param>
    [TestMethod]
    [DataRow("--max-messages", "3", "MaxProcessedMessagesPerRun")]
    [DataRow("--max-steps", "1", "MaxExecutionSteps")]
    public void RunConsoleOutsFailureAtRuntimeLimits(string option, string value, string limitName)
    {
        Write("game.ges", "on Main(args) { emit Tick }\non Tick { emit Tick }\n");
        var result = Run("run", "game.ges", option, value, "--quiet");
        Assert.AreEqual(1, result.ExitCode, result.StandardError);
        StringAssert.Contains(result.StandardError, "cli.runtimeLimit");
        StringAssert.Contains(result.StandardError, limitName);
        Assert.IsFalse(result.StandardError.Contains("Run completed", StringComparison.Ordinal));
    }

    /// <summary>Verifies parser, validation, encoding, and file errors through both new commands.</summary>
    /// <param name="command">The CLI command.</param>
    /// <param name="failure">The input failure.</param>
    /// <param name="code">The expected stable diagnostic code.</param>
    [TestMethod]
    [DataRow("check", "parse", "parse.syntax")]
    [DataRow("run", "parse", "parse.syntax")]
    [DataRow("check", "validate", "validate.duplicateVariable")]
    [DataRow("run", "validate", "validate.duplicateVariable")]
    [DataRow("check", "encoding", "cli.invalidEncoding")]
    [DataRow("run", "encoding", "cli.invalidEncoding")]
    [DataRow("check", "missing", "cli.io")]
    [DataRow("run", "missing", "cli.io")]
    public void InputFailuresConsoleOutDiagnostics(string command, string failure, string code)
    {
        if (failure == "parse") Write("game.ges", "on Start { emit Done(value: ) }");
        if (failure == "validate") Write("game.ges", "on Start { let value be 1\n let value be 2 }");
        if (failure == "encoding") File.WriteAllBytes(Path.Combine(_directory, "game.ges"), [0xC3, 0x28]);
        var result = Run(command, "game.ges");
        Assert.AreEqual(1, result.ExitCode, result.StandardError);
        Assert.AreEqual(string.Empty, result.StandardOutput);
        StringAssert.Contains(result.StandardError, code);
        if (failure is "parse" or "validate") StringAssert.Contains(result.StandardError, "game.ges(");
        Assert.IsFalse(File.Exists(Path.Combine(_directory, "game.gesb")));
    }

    /// <summary>Verifies that failed scenario compilation prevents main-program execution.</summary>
    [TestMethod]
    public void InvalidScenarioPreventsAllExecution()
    {
        Write("game.ges", "on initialization { publish MustNotRun }\n");
        Write("scenario.ges", "on initialization { emit Broken(value: ) }\n");
        var result = Run("run", "game.ges", "--scenario", "scenario.ges");
        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual(string.Empty, result.StandardOutput);
        StringAssert.Contains(result.StandardError, "scenario.ges(");
        StringAssert.Contains(result.StandardError, "parse.syntax");
    }

    /// <summary>Verifies missing extension diagnostics at runtime linking, while check remains independent of a host.</summary>
    [TestMethod]
    public void CheckDoesNotLinkButRunReportsMissingExtensions()
    {
        Write("game.ges", "on initialization { publish Done(value: :probe.missing()) }\n");
        Write("probe.gess", "extension :probe { function missing() → :Number }\n");
        var check = Run("check", "game.ges", "--quiet", "--schema", "probe.gess");
        Assert.AreEqual(0, check.ExitCode, check.StandardError);
        var run = Run("run", "game.ges", "--schema", "probe.gess");
        Assert.AreEqual(1, run.ExitCode);
        StringAssert.Contains(run.StandardError, "link.");
        Assert.AreEqual(string.Empty, run.StandardOutput);
    }

    /// <summary>Verifies run reports a missing extension once per call site, naming the extension at each location.</summary>
    [TestMethod]
    public void RunReportsEveryMissingExtensionCallSite()
    {
        Write("game.ges", "on initialization {\n    publish First(value: :probe.missing(1))\n    publish Second(value: :probe.missing(2))\n}\n");
        Write("probe.gess", "extension :probe { function missing(_ value: :Number) → :Number }\n");
        var run = Run("run", "game.ges", "--schema", "probe.gess");
        Assert.AreEqual(1, run.ExitCode);
        StringAssert.Contains(run.StandardError, "game.ges(2,26): error link.missingExtension: Unknown extension :probe.missing(_)");
        StringAssert.Contains(run.StandardError, "game.ges(3,27): error link.missingExtension: Unknown extension :probe.missing(_)");
        Assert.AreEqual(string.Empty, run.StandardOutput);
    }

    /// <summary>Verifies that schema formatting keeps a union on one line while it fits and otherwise breaks it before each
    /// further alternative.</summary>
    [TestMethod]
    public void SchemaFormatBreaksLongUnions()
    {
        Write("union.gess", "schema :Unit as {\n  shape: point: :Point(m) { x between 0m and 2000m step 0.1m, y between 0m and 2000m step 0.1m }\n    | box: :Box(m) { x between 0m and 2000m step 0.1m }\n"
            + "    // a comment\n    | id: :Text max 64 optional\n  name: :Text max 8 |\n    :Number\n}\n");
        var format = Run("schema", "format", "union.gess");
        Assert.AreEqual(0, format.ExitCode, format.StandardError);
        Assert.AreEqual(
            "schema :Unit as {\n  shape: point: :Point(m) {\n      x between 0m and 2000m step 0.1m\n      y between 0m and 2000m step 0.1m\n    }\n    | box: :Box(m) {\n      x between 0m and 2000m step 0.1m\n    }\n"
                + "    | id: :Text max 64 optional\n  name: :Text max 8 | :Number\n}\n",
            format.StandardOutput.Replace("\r\n", "\n"));
    }

    /// <summary>Verifies that a schema field or named type wider than 100 characters is formatted with its clauses on lines of
    /// their own, and that the result formats to itself.</summary>
    [TestMethod]
    public void SchemaFormatBreaksLongFieldsBeforeTheirClauses()
    {
        const string formatted = "schema :N as {\n"
            + "  kind: :Tag(#row) block word\n"
            + "  children: :List(view: :Text max 64 | node: :N)\n"
            + "    max 64 depth 24\n"
            + "    covering send\n"
            + "    optional\n"
            + "    block body\n"
            + "    default []\n"
            + "  path: :Text\n"
            + "    max 128\n"
            + "    path in source with roots state, parameters relative to other\n"
            + "    optional\n"
            + "    block value\n"
            + "  slot: :Tag max 32 name in slots or first when kind (#row) optional\n"
            + "  longSlot: :Tag\n"
            + "    max 32\n"
            + "    name in slotsOfTheEnclosingView or first when kind (#row, #column, #stack)\n"
            + "    optional\n"
            + "  fills: :List(:N)\n"
            + "    max 64 depth 24\n"
            + "    covering view.slots by kind (#fill: slot, #row: longSlot) or first unless optional when kind (#row)\n"
            + "    optional\n"
            + "  use: :Tag name in view.slots or first optional\n"
            + "  page: @View in :Page optional\n"
            + "  open: view: @View~ in :Page when kind (#row, #slot) | path: :Text max 32 optional\n"
            + "  targets: :List(view: @View in :Page | back: :Tag(#back, #home, #overview, #previous))\n"
            + "    max 4\n"
            + "    optional\n"
            + "  amount: :Quantity(m)\n"
            + "    wrapping between -1000000m and 1000000m step 1cm delta within 1000m\n"
            + "    optional\n"
            + "    default 1m\n"
            + "  roll: :Dice\n"
            + "    max 30 integer between 1000000000 and 2000000000\n"
            + "    optional\n"
            + "    default [firstName: 1, secondName: 2]\n"
            + "  shape: :Text max 64\n"
            + "    | area: :Poly(m) max 16 {\n"
            + "      x between 0m and 9m\n"
            + "    }\n"
            + "    | pathOfTheOther: :Text\n"
            + "      max 128\n"
            + "      path in source with roots state, parameters relative to other\n"
            + "    optional\n"
            + "  sum: :Number\n"
            + "    computed by firstNumberOfTheList + secondNumberOfTheList + thirdNumberOfTheListOfNumbe\n"
            + "  fits: :Number computed by firstNumberOfTheList + secondNumberOfTheList + thirdNumberOfTheListOfNum\n"
            + "  area: :Poly(m) max 16 {\n"
            + "    x between 0m and 9m\n"
            + "  }\n"
            + "    optional\n"
            + "    default [firstName: 100000000, secondName: 2000000000, third: 3, fourthName: 4000000000]\n"
            + "}\n"
            + "\n"
            + "type :LongPath as :Text\n"
            + "  max 128\n"
            + "  path in source with roots state, parameters, questions relative to others\n"
            + "\n"
            + "message Hit(path: :Text max 128 path in source with roots state, parameters relative to other optional, _ key: :Number)\n";
        Write("long.gess", "schema :N as {\n"
            + "  kind: :Tag(#row)\n"
            + "    // one word\n"
            + "    block word\n"
            + "  children: :List(view: :Text max 64 | node: :N) max 64 depth 24 covering send optional block body default []\n"
            + "  path: :Text max 128 path in source with roots state, parameters relative to other optional block value\n"
            + "  slot: :Tag max 32 name in slots or first when kind (#row) optional\n"
            + "  longSlot: :Tag max 32 name in slotsOfTheEnclosingView or first when kind (\n    #row, #column, // three\n    #stack) optional\n"
            + "  fills: :List(:N) max 64 depth 24 covering view.slots by kind ( // two\n"
            + "    #fill:slot,#row : longSlot) or first unless  optional when kind (#row) optional\n"
            + "  use: :Tag name in view.slots  or  first optional\n"
            + "  page: @View  in :Page optional\n"
            + "  open: view:@View~ in  :Page\n"
            + "    when kind ( #row,#slot)|path: :Text max 32 optional\n"
            + "  targets: :List( view: @View in :Page|back: :Tag(#back, #home, #overview, #previous) ) max 4 optional\n"
            + "  amount: :Quantity(m) wrapping between -1000000m and 1000000m step 1cm delta within 1000m optional default 1m\n"
            + "  roll: :Dice max 30 integer between 1000000000 and 2000000000 optional default [firstName: 1, secondName: 2]\n"
            + "  shape: :Text max 64 | area: :Poly(m) max 16 { x between 0m and 9m } | pathOfTheOther: :Text max 128 path in source with roots state, parameters relative to other optional\n"
            + "  sum: :Number computed by firstNumberOfTheList + secondNumberOfTheList + thirdNumberOfTheListOfNumbe\n"
            + "  fits: :Number computed by firstNumberOfTheList + secondNumberOfTheList + thirdNumberOfTheListOfNum\n"
            + "  area: :Poly(m) max 16 { x between 0m and 9m } optional default [firstName: 100000000, secondName: 2000000000, third: 3, fourthName: 4000000000]\n"
            + "}\n"
            + "type :LongPath as :Text max 128 path in source with roots state, parameters, questions relative to others\n"
            + "message Hit(path: :Text max 128 path in source with roots state, parameters relative to other optional, _ key: :Number)\n");
        Write("formatted.gess", formatted);
        var format = Run("schema", "format", "long.gess");
        Assert.AreEqual(0, format.ExitCode, format.StandardError);
        Assert.AreEqual(formatted, format.StandardOutput.ReplaceLineEndings("\n"));
        Assert.AreEqual(formatted, Run("schema", "format", "formatted.gess").StandardOutput.ReplaceLineEndings("\n"));
    }

    /// <summary>Verifies that the line <c>trim text from client</c> keeps its place among the routes and that <c>untrimmed</c>
    /// stays beside <c>max</c>.</summary>
    [TestMethod]
    public void SchemaFormatKeepsTrimmingInPlace()
    {
        const string formatted = "network :Game as {\n  party viewer: @U\n  client sends Say reliable\n  trim text from client\n  server owns @U\n}\n\nschema :S as {\n"
            + "  a: :Text max 8 untrimmed name in names optional\n"
            + "  commentOfTheWorkflow: :Text\n    max 1024 untrimmed\n    path in source with roots state, parameters, questions\n    optional\n}\n";
        Write("trim.gess", "network :Game as {\n  party viewer: @U\n  client sends  Say reliable\n  trim   text from client // all\n  server owns @U\n}\nschema :S as {\n"
            + "  a: :Text max 8  untrimmed name in names optional\n"
            + "  commentOfTheWorkflow: :Text max 1024\n untrimmed path in source with roots state, parameters, questions optional\n}\n");
        Write("formatted.gess", formatted);
        foreach (var file in new[] { "trim.gess", "formatted.gess" })
        {
            var format = Run("schema", "format", file);
            Assert.AreEqual(0, format.ExitCode, format.StandardError);
            Assert.AreEqual(formatted, format.StandardOutput.ReplaceLineEndings("\n"));
        }
    }

    /// <summary>Verifies that a shared constant is formatted with its marker, bounds a schema of another file and reports a
    /// repeated name with both places.</summary>
    [TestMethod]
    public void SchemaSharedConstantsSpanFiles()
    {
        Write("limits.gess", "shared   constant $cap be 7\nconstant $local be 1\n");
        Write("box.gess", "schema :Crate as { n: :Number integer between 0 and $cap }\n");
        Write("clash.gess", "constant $cap be 3\n");
        var format = Run("schema", "format", "limits.gess");
        Assert.AreEqual(0, format.ExitCode, format.StandardError);
        Assert.AreEqual("shared constant $cap be 7\nconstant $local be 1\n", format.StandardOutput.Replace("\r\n", "\n"));
        var hash = Run("schema", "hash", "limits.gess", "box.gess", "--root", "Crate");
        Assert.AreEqual(0, hash.ExitCode, hash.StandardError);
        var clash = Run("schema", "hash", "limits.gess", "box.gess", "clash.gess", "--root", "Crate");
        Assert.AreEqual(1, clash.ExitCode);
        StringAssert.Contains(clash.StandardError, "clash.gess(1,1): error schema.duplicateName: Constant 'cap' shadows the shared constant at ");
        StringAssert.Contains(clash.StandardError, "limits.gess(1,1).");
    }

    /// <summary>Verifies that a handle declaration keeps its written removal policy and writes its clauses on one line.</summary>
    [TestMethod]
    public void SchemaFormatWritesRemovalPolicies()
    {
        Write("roots.gess", "handle @A of :S with id :Number integer between 0 and 9\nhandle @B of :S keyed by @A conflicts keep\n  without   overwrite\n  on  remove   cascade\nhandle @C of :S keyed by @A on remove restrict\nhandle @D of :S keyed by @A on remove keep\nhandle @E of :S keyed by @A\n");
        Assert.AreEqual(
            "handle @A of :S with id :Number integer between 0 and 9\n\nhandle @B of :S keyed by @A conflicts keep without overwrite on remove cascade\n\nhandle @C of :S keyed by @A on remove restrict\n\nhandle @D of :S keyed by @A on remove keep\n\nhandle @E of :S keyed by @A\n",
            Run("schema", "format", "roots.gess").StandardOutput.ReplaceLineEndings("\n"));
    }

    /// <summary>Verifies that a lease type keeps its written times and writes its clauses on one line, and that its format is stable.</summary>
    [TestMethod]
    public void SchemaFormatWritesLeaseTypes()
    {
        const string formatted = "constant $grace be 60s\n\nhandle @A of :S with id :Number integer between 0 and 9\n\nhandle @B of :S leases @A idle 900s grace $grace\n\nhandle @C of :S leases @D idle 1500000ms\n\nhandle @E of :S leases @F idle 10s grace 0s\n";
        Write("leases.gess", "constant $grace be 60s\nhandle @A of :S with id :Number integer between 0 and 9\nhandle @B of :S\n  leases   @A\n  idle  900s\n  grace   $grace\nhandle @C of :S leases @D idle 1500000ms\nhandle @E of :S leases @F idle 10s grace 0s\n");
        Write("formatted.gess", formatted);
        Assert.AreEqual(formatted, Run("schema", "format", "leases.gess").StandardOutput.ReplaceLineEndings("\n"));
        Assert.AreEqual(formatted, Run("schema", "format", "formatted.gess").StandardOutput.ReplaceLineEndings("\n"));
    }

    /// <summary>Verifies that the block of an owns route is formatted with one line per view and attached type, and that its
    /// format is stable.</summary>
    [TestMethod]
    public void SchemaFormatWritesOwnsBlocks()
    {
        const string formatted = "network :Game as {\n  party admin: :Boolean\n  server publishes :World latest\n  client subscribes @A(:P)\n  server owns @A {\n    as :P visible where party.admin or open\n    as @A sending state accepting changes from client where open visible where party.admin\n    attached @B accepting changes from client\n  }\n  server owns @C {\n    as @C\n  }\n  server owns @D as :P accepting changes from client where open\n}\n";
        Write("network.gess", "network   :Game as { party admin: :Boolean, server publishes :World latest, client subscribes @A( :P ), server owns @A { as  :P visible where party.admin or\n open, as @A sending state accepting   changes from client where open visible where party.admin // all\n\n attached @B accepting changes from client }, server owns @C { as @C }, server owns @D as :P accepting changes from client where open }\n");
        Write("formatted.gess", formatted);
        Assert.AreEqual(formatted, Run("schema", "format", "network.gess").StandardOutput.ReplaceLineEndings("\n"));
        Assert.AreEqual(formatted, Run("schema", "format", "formatted.gess").StandardOutput.ReplaceLineEndings("\n"));
    }

    /// <summary>Verifies the schema layout command: several roots, all roots, parameters, output files and usage errors.</summary>
    [TestMethod]
    public void SchemaLayoutCoversSeveralRoots()
    {
        Write("nested.gess", "parameter width: :Quantity(m)\nschema :Inner as {\n  x: :Quantity(m) between 0m and width step 1m\n}\nschema :Outer as {\n  inner: :Inner\n}\nschema :Other as {\n  inner: :Inner\n}\n");
        var layout = Run("schema", "layout", "nested.gess", "--root", "Outer", "--root", "Other", "--param", "width=8m");
        Assert.AreEqual(0, layout.ExitCode, layout.StandardError);
        StringAssert.StartsWith(layout.StandardOutput, "{\n  \"layout\": 1,\n  \"roots\": [\n    \"Outer\",\n    \"Other\"\n  ],");
        Assert.HasCount(2, layout.StandardOutput.Split("\"name\": \"Inner\",\n      \"kind\""));
        Assert.AreEqual(layout.StandardOutput.Replace("\"Outer\",\n    \"Other\"", "\"Inner\",\n    \"Outer\",\n    \"Other\"", StringComparison.Ordinal),
            Run("schema", "layout", "nested.gess", "--all-roots", "--param", "width=8m").StandardOutput);
        Assert.AreEqual(0, Run("schema", "layout", "nested.gess", "--root", "Outer", "--param", "width=8m", "-o", "layout.json").ExitCode);
        Assert.IsTrue(File.Exists(Path.Combine(_directory, "layout.json")));
        Assert.AreEqual(2, Run("schema", "layout", "nested.gess", "--param", "width=8m").ExitCode);
        Assert.AreEqual(2, Run("schema", "layout", "nested.gess", "--root", "Outer", "--all-roots", "--param", "width=8m").ExitCode);
        Assert.AreEqual(2, Run("schema", "layout", "nested.gess", "--root", "Outer", "--root", "Outer", "--param", "width=8m").ExitCode);
        Assert.AreEqual(2, Run("schema", "hash", "nested.gess", "--all-roots").ExitCode);
        var unknown = Run("schema", "layout", "nested.gess", "--root", "Outer", "--param", "width=8m", "--param", "height=1m");
        Assert.AreEqual(1, unknown.ExitCode);
        StringAssert.Contains(unknown.StandardError, "error schema.unknownName: No root reaches the parameter 'height'.");
        var missing = Run("schema", "layout", "nested.gess", "--root", "Outer");
        Assert.AreEqual(1, missing.ExitCode);
        StringAssert.Contains(missing.StandardError, "error schema.unknownName");
    }

    /// <summary>
    /// Verifies that a reached schema whose anchor lies in the root that reaches it is a type of the root's layout, and that
    /// --all-roots leaves out the declarations that cannot be a root: such a schema and an abstract one.
    /// </summary>
    [TestMethod]
    public void SchemaLayoutBindsReachedTypesWithoutTheRootAnchorCheck()
    {
        Write("doc.gess", "abstract schema :Named as { title: :Text max 8 }\nschema :Doc as { with :Named, vars: :List(:Var) max 4, item: :Item }\n" +
            "schema :Var as { name: :Text max 8 key }\nschema :Item as { ref: :Text max 8 name in vars }\n");
        var layout = Run("schema", "layout", "doc.gess", "--root", "Doc");
        Assert.AreEqual(0, layout.ExitCode, layout.StandardError);
        StringAssert.Contains(layout.StandardOutput, "\"name\": \"Item\",\n      \"kind\"");
        var all = Run("schema", "layout", "doc.gess", "--all-roots");
        Assert.AreEqual(0, all.ExitCode, all.StandardError);
        Assert.AreEqual(layout.StandardOutput.Replace("\"Doc\"\n  ]", "\"Doc\",\n    \"Var\"\n  ]", StringComparison.Ordinal), all.StandardOutput);
        Assert.AreEqual(0, Run("schema", "generate", "doc.gess", "--root", "Doc", "--language", "csharp").ExitCode);
        // Rooted itself, the schema lacks its anchor.
        var item = Run("schema", "layout", "doc.gess", "--root", "Item");
        Assert.AreEqual(1, item.ExitCode);
        StringAssert.Contains(item.StandardError, "doc.gess(4,44): error schema.unknownName: The anchor 'vars' of a field of 'Item' is no field of it or of a record that encloses it from the root 'Item'.");
    }

    /// <summary>Verifies the schema generate command: both languages, output files, the check mode and errors.</summary>
    [TestMethod]
    public void SchemaGenerateWritesAndChecksCode()
    {
        Write("drone.gess", "schema :Drone as {\n  id: :Number integer between 0 and 255 key\n  on: :Boolean\n}\n");
        var csharp = Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "csharp", "--namespace", "Game.Net");
        Assert.AreEqual(0, csharp.ExitCode, csharp.StandardError);
        StringAssert.Contains(csharp.StandardOutput, "public partial struct Drone");
        var swift = Run("schema", "generate", "drone.gess", "--all-roots", "--language", "swift", "--access", "internal");
        StringAssert.Contains(swift.StandardOutput, "struct Drone: Sendable {");
        Assert.IsFalse(swift.StandardOutput.Contains("public ", StringComparison.Ordinal));
        Assert.AreEqual(1, Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "csharp", "-o", "Drone.g.cs", "--check").ExitCode);
        Assert.AreEqual(0, Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "csharp", "-o", "Drone.g.cs").ExitCode);
        Assert.AreEqual(0, Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "csharp", "-o", "Drone.g.cs", "--check").ExitCode);
        File.AppendAllText(Path.Combine(_directory, "Drone.g.cs"), "// edited\n");
        var outdated = Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "csharp", "-o", "Drone.g.cs", "--check");
        Assert.AreEqual(1, outdated.ExitCode);
        StringAssert.Contains(outdated.StandardError, "error cli.outdated: Drone.g.cs differs from the generated code.");
        Assert.AreEqual(2, Run("schema", "generate", "drone.gess", "--root", "Drone").ExitCode);
        Assert.AreEqual(2, Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "java").ExitCode);
        Assert.AreEqual(2, Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "swift", "--check").ExitCode);
        Assert.AreEqual(2, Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "swift", "--access", "private").ExitCode);
        Assert.AreEqual(2, Run("schema", "layout", "drone.gess", "--root", "Drone", "--language", "swift").ExitCode);
        StringAssert.Contains(Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "csharp", "--values").StandardOutput, "ToGesValue()");
        Assert.AreEqual(2, Run("schema", "layout", "drone.gess", "--root", "Drone", "--values").ExitCode);
        Assert.AreEqual(0, Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "swift", "--checked-exclusivity").ExitCode);
        Assert.AreEqual(2, Run("schema", "layout", "drone.gess", "--root", "Drone", "--checked-exclusivity").ExitCode);
        Write("extra.gess", "schema :Extra as {\n  on: :Boolean\n}\n");
        Assert.AreEqual(2, Run("schema", "generate", "drone.gess", "extra.gess", "--all-roots", "--language", "csharp", "-o", "extra.gess").ExitCode);
        Assert.AreEqual("schema :Extra as {\n  on: :Boolean\n}\n", File.ReadAllText(Path.Combine(_directory, "extra.gess")));
        var invalid = Run("schema", "generate", "drone.gess", "--root", "Drone", "--language", "swift", "--namespace", "1x");
        Assert.AreEqual(1, invalid.ExitCode);
        StringAssert.Contains(invalid.StandardError, "error generate.invalidNamespace");
    }

    /// <summary>Verifies the warnings of TypeScript generation: --access has no effect, and stores the client owns.</summary>
    [TestMethod]
    public void SchemaGenerateTypeScriptWarns()
    {
        Write("game.gess", "wire schema :World as { tick: :Number integer between 0 and 9 }\nschema :Contact as { label: :Text max 8 }\n" +
            "handle @Target of :Contact with id :Number integer between 0 and 9\nnetwork :Game as {\n  server publishes :World latest\n  client owns @Target\n}\n");
        const string owned = "schema: warning generate.clientOwnedStore: The TypeScript client of the network 'Game' holds no objects of @Target, which the client owns; it answers their stores as an owner without objects: an empty index, missing entries on resolve and refused change requests.";
        const string access = "warning cli.ignoredAccess: --access has no effect for TypeScript, whose generated modules export every type.";
        var typescript = Run("schema", "generate", "game.gess", "--root", "Game", "--language", "typescript", "--access", "internal");
        Assert.AreEqual(0, typescript.ExitCode, typescript.StandardError);
        Assert.AreEqual($"{access}\n{owned}\n", typescript.StandardError.ReplaceLineEndings("\n"));
        StringAssert.Contains(typescript.StandardOutput, "export class Game");
        // Written and checked, the code warns alike and the check still decides the exit code.
        Assert.AreEqual(0, Run("schema", "generate", "game.gess", "--root", "Game", "--language", "typescript", "-o", "game.ts").ExitCode);
        var check = Run("schema", "generate", "game.gess", "--root", "Game", "--language", "typescript", "-o", "game.ts", "--check");
        Assert.AreEqual(0, check.ExitCode, check.StandardError);
        Assert.AreEqual($"{owned}\n", check.StandardError.ReplaceLineEndings("\n"));
        File.AppendAllText(Path.Combine(_directory, "game.ts"), "// edited\n");
        Assert.AreEqual(1, Run("schema", "generate", "game.gess", "--root", "Game", "--language", "typescript", "-o", "game.ts", "--check").ExitCode);
        var split = Run("schema", "generate", "game.gess", "--root", "Game", "--language", "typescript", "-d", "split");
        Assert.AreEqual(0, split.ExitCode, split.StandardError);
        StringAssert.Contains(split.StandardError, owned);
        // Other languages and models give neither warning.
        var csharp = Run("schema", "generate", "game.gess", "--root", "Game", "--language", "csharp", "--access", "internal");
        Assert.AreEqual(0, csharp.ExitCode, csharp.StandardError);
        Assert.AreEqual("", csharp.StandardError);
        Write("model.gess", "model schema :Drone as { on: :Boolean }\n");
        var model = Run("schema", "generate", "model.gess", "--model", "default", "--language", "typescript", "--access", "public");
        Assert.AreEqual(0, model.ExitCode, model.StandardError);
        Assert.AreEqual($"{access}\n", model.StandardError.ReplaceLineEndings("\n"));
        Assert.AreEqual("", Run("schema", "generate", "model.gess", "--model", "default", "--language", "typescript").StandardError);
    }

    /// <summary>Verifies that a namespace renamed only in case keeps the generated files, also where the file system ignores case.</summary>
    [TestMethod]
    public void SchemaGenerateKeepsFilesRenamedOnlyInCase()
    {
        Write("s.gess", "model schema :Alpha as { a: :Number }\n");
        Assert.AreEqual(0, Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "game.net", "-d", "out").ExitCode);
        var renamed = Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "Game.Net", "-d", "out");
        Assert.AreEqual(0, renamed.ExitCode, renamed.StandardError);
        Assert.AreEqual(0, Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "Game.Net", "-d", "out", "--check").ExitCode);
    }

    /// <summary>Verifies that Godot's .uid and Unity's .meta files beside generated code are neither reported nor removed, even when a manifest names them.</summary>
    [TestMethod]
    public void SchemaGenerateLeavesEngineMetadataAlone()
    {
        Write("s.gess", "model schema :Alpha as { a: :Number }\n");
        var write = Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", "out", "--split", "file");
        Assert.AreEqual(0, write.ExitCode, write.StandardError);
        var output = Path.Combine(_directory, "out");
        File.WriteAllText(Path.Combine(output, "X.cs.uid"), "uid://b0qk2b3v8x1y\n");
        File.WriteAllText(Path.Combine(output, "X.cs.meta"), "unity\n");
        var manifestPath = Path.Combine(output, ".ges-generated.json");
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manifestPath))!.AsObject();
        manifest["files"]!.AsArray().Add("X.cs.uid");
        manifest["files"]!.AsArray().Add("X.cs.meta");
        File.WriteAllText(manifestPath, manifest.ToJsonString());
        var rewrite = Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", "out", "--split", "file");
        Assert.AreEqual(0, rewrite.ExitCode, rewrite.StandardError);
        Assert.IsFalse(rewrite.StandardError.Contains("warning", StringComparison.Ordinal), rewrite.StandardError);
        Assert.IsTrue(File.Exists(Path.Combine(output, "X.cs.uid")));
        Assert.IsTrue(File.Exists(Path.Combine(output, "X.cs.meta")));
        var check = Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", "out", "--split", "file", "--check");
        Assert.AreEqual(0, check.ExitCode, check.StandardError);
        Assert.AreEqual(string.Empty, check.StandardError);
    }

    /// <summary>Verifies schema generate into a directory: the split, the manifest, removed and foreign files, and the check.</summary>
    [TestMethod]
    public void SchemaGenerateOwnsItsOutputDirectory()
    {
        Write("s.gess", "model schema :Alpha as { a: :Number }\nmodel schema :Beta as { b: :Text }\n");
        var write = Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", "out");
        Assert.AreEqual(0, write.ExitCode, write.StandardError);
        var output = Path.Combine(_directory, "out");
        CollectionAssert.AreEqual(new[] { ".ges-generated.json", "Game.Alpha.g.cs", "Game.Beta.g.cs", "_Game.g.cs" }, Directory.GetFiles(output).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
        StringAssert.Contains(File.ReadAllText(Path.Combine(output, ".ges-generated.json")), "\"code\": \"model\"");
        Assert.AreEqual(0, Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", "out", "--check").ExitCode);
        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(output, "Game.Alpha.g.cs"), stamp);
        File.WriteAllText(Path.Combine(output, "Mine.cs"), "// mine\n");
        File.WriteAllText(Path.Combine(output, "Game.Alpha.g.cs.meta"), "unity\n");
        Write("s.gess", "model schema :Alpha as { a: :Number }\n");
        var rewrite = Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "Game", "--out-dir", "out", "--split", "schema");
        Assert.AreEqual(0, rewrite.ExitCode, rewrite.StandardError);
        StringAssert.Contains(rewrite.StandardError, "warning cli.unowned: " + Path.Combine("out", "Mine.cs") + " is not generated and was left alone.");
        Assert.IsFalse(rewrite.StandardError.Contains(".meta", StringComparison.Ordinal));
        Assert.IsFalse(File.Exists(Path.Combine(output, "Game.Beta.g.cs")));
        Assert.AreEqual(stamp, File.GetLastWriteTimeUtc(Path.Combine(output, "Game.Alpha.g.cs")));
        File.AppendAllText(Path.Combine(output, "Game.Alpha.g.cs"), "// edited\n");
        File.Delete(Path.Combine(output, "_Game.g.cs"));
        var check = Run("schema", "generate", "s.gess", "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", "out", "--check");
        Assert.AreEqual(1, check.ExitCode);
        StringAssert.Contains(check.StandardError, "error cli.outdated: " + Path.Combine("out", "Game.Alpha.g.cs") + " differs from the generated code.");
        StringAssert.Contains(check.StandardError, "error cli.outdated: " + Path.Combine("out", "_Game.g.cs") + " does not exist.");
        StringAssert.Contains(check.StandardError, "error cli.outdated: " + Path.Combine("out", "Mine.cs") + " is not generated.");
        var file = Run("schema", "generate", "s.gess", "--model", "default", "--language", "swift", "-d", "files", "--split", "file");
        Assert.AreEqual(0, file.ExitCode, file.StandardError);
        CollectionAssert.AreEqual(new[] { ".ges-generated.json", "s.swift" }, Directory.GetFiles(Path.Combine(_directory, "files")).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
        var both = Run("schema", "generate", "s.gess", "--model", "default", "--language", "swift", "-o", "x.swift", "-d", "out");
        Assert.AreEqual(1, both.ExitCode);
        StringAssert.Contains(both.StandardError, "error generate.usage");
        var lone = Run("schema", "generate", "s.gess", "--model", "default", "--language", "swift", "--split", "file");
        Assert.AreEqual(1, lone.ExitCode);
        StringAssert.Contains(lone.StandardError, "error generate.usage");
        Assert.AreEqual(2, Run("schema", "generate", "s.gess", "--model", "default", "--language", "swift", "-d", "out", "--split", "type").ExitCode);
        Assert.AreEqual(2, Run("schema", "layout", "s.gess", "--model", "default", "-d", "out").ExitCode);
    }

    /// <summary>Verifies the wire and model groups of schema layout and generate, and their usage errors.</summary>
    [TestMethod]
    public void SchemaRolesSelectTheRootsOfAGroup()
    {
        Write("world.gess", "parameter w: :Quantity(m)\nwire(world) schema :World as {\n  at: :Point(m) { x between 0m and w step 1m }\n  badge: :Badge optional\n}\n");
        Write("panels.gess", "wire(panels) schema :Badge as { on: :Boolean }\nwire(panels) schema :Panel as { badge: :Badge }\n");
        Write("view.gess", "model(view) schema :View as {\n  name: :Text\n  at: :Point(m)\n}\n");
        var wire = Run("schema", "layout", "world.gess", "panels.gess", "view.gess", "--wire", "world", "--param", "w=10m");
        Assert.AreEqual(0, wire.ExitCode, wire.StandardError);
        StringAssert.StartsWith(wire.StandardOutput, "{\n  \"layout\": 1,\n  \"roots\": [\n    \"World\"\n  ],");
        StringAssert.Contains(wire.StandardOutput, "\"name\": \"Badge\"");
        Assert.IsFalse(wire.StandardOutput.Contains("\"Panel\"", StringComparison.Ordinal));
        var model = Run("schema", "layout", "world.gess", "panels.gess", "view.gess", "--model", "view");
        Assert.AreEqual(0, model.ExitCode, model.StandardError);
        StringAssert.StartsWith(model.StandardOutput, "{\n  \"model\": 1,\n  \"roots\": [\n    \"View\"\n  ],");
        var swift = Run("schema", "generate", "world.gess", "panels.gess", "view.gess", "--model", "view", "--language", "swift");
        StringAssert.Contains(swift.StandardOutput, "public struct View: Hashable, Sendable, Codable {");
        StringAssert.Contains(swift.StandardOutput, "public var at: GesPoint");
        var csharp = Run("schema", "generate", "world.gess", "panels.gess", "view.gess", "--wire", "world", "--param", "w=10m", "--language", "csharp");
        StringAssert.Contains(csharp.StandardOutput, "public GesPoint At;");
        var empty = Run("schema", "generate", "world.gess", "panels.gess", "--wire", "nothing", "--param", "w=10m", "--language", "csharp");
        Assert.AreEqual(1, empty.ExitCode);
        StringAssert.Contains(empty.StandardError, "error generate.usage: The files have no wire root in the group 'nothing'.");
        Assert.AreEqual(1, Run("schema", "layout", "view.gess", "--model", "view", "--param", "w=10m").ExitCode);
        Assert.AreEqual(2, Run("schema", "layout", "view.gess", "--model", "view", "--wire", "world").ExitCode);
        Assert.AreEqual(2, Run("schema", "layout", "view.gess", "--model", "view", "--root", "View").ExitCode);
        Assert.AreEqual(2, Run("schema", "generate", "view.gess", "--model", "view", "--language", "swift", "--checked-exclusivity").ExitCode);
        Assert.AreEqual(2, Run("schema", "generate", "view.gess", "--model", "view", "--language", "swift", "--models", "Model").ExitCode);
        Assert.AreEqual(2, Run("schema", "layout", "view.gess", "--model", "view", "--models", "Model").ExitCode);
        // Extending a leading part of the namespace concerns Swift alone and is named in the manifest.
        Assert.AreEqual(2, Run("schema", "generate", "view.gess", "--model", "view", "--language", "csharp", "--namespace", "Game.View", "--extend-namespace", "Game").ExitCode);
        Assert.AreEqual(2, Run("schema", "layout", "view.gess", "--model", "view", "--extend-namespace", "Game").ExitCode);
        var extended = Run("schema", "generate", "view.gess", "--model", "view", "--language", "swift", "--namespace", "Game.View", "--extend-namespace", "Game");
        Assert.AreEqual(0, extended.ExitCode);
        StringAssert.Contains(extended.StandardOutput, "extension Game {");
        Assert.AreEqual(1, Run("schema", "generate", "view.gess", "--model", "view", "--language", "swift", "--namespace", "Game.View", "--extend-namespace", "View").ExitCode);
        Assert.AreEqual(0, Run("schema", "generate", "view.gess", "--model", "view", "--language", "swift", "--namespace", "Game.View", "--extend-namespace", "Game", "-d", "ExtendedView").ExitCode);
        StringAssert.Contains(File.ReadAllText(Path.Combine(_directory, "ExtendedView", ".ges-generated.json")), "\"extendNamespace\": \"Game\"");
        // Schema sets: declaring and using one exclude each other, imports concern Swift alone, and the manifest names them.
        Assert.AreEqual(2, Run("schema", "layout", "view.gess", "--model", "view", "--schemas", "ViewSchemas").ExitCode);
        Assert.AreEqual(2, Run("schema", "generate", "view.gess", "--model", "view", "--language", "swift", "--schemas", "ViewSchemas", "--use-schemas", "Game.ViewSchemas").ExitCode);
        Assert.AreEqual(2, Run("schema", "generate", "view.gess", "--model", "view", "--language", "csharp", "--import", "Shared").ExitCode);
        Assert.AreEqual(1, Run("schema", "generate", "view.gess", "--model", "view", "--language", "swift", "--schemas", "View").ExitCode);
        var schemas = Run("schema", "generate", "view.gess", "--model", "view", "--language", "csharp", "--namespace", "Game", "--documents", "--schemas", "ViewSchemas");
        Assert.AreEqual(0, schemas.ExitCode, schemas.StandardError);
        StringAssert.Contains(schemas.StandardOutput, "public static class ViewSchemas");
        Assert.AreEqual(0, Run("schema", "generate", "view.gess", "--model", "view", "--language", "swift", "--use-schemas", "Shared.ViewSchemas", "--import", "Shared", "-d", "UsedSchemas").ExitCode);
        var used = File.ReadAllText(Path.Combine(_directory, "UsedSchemas", ".ges-generated.json"));
        StringAssert.Contains(used, "\"useSchemaSet\": \"Shared.ViewSchemas\"");
        StringAssert.Contains(used, "\"imports\": [");
        // A missing language is reported as such, not as an option that concerns Swift.
        var noLanguage = Run("schema", "generate", "view.gess", "--model", "view", "--extend-namespace", "Game");
        Assert.AreEqual(2, noLanguage.ExitCode);
        StringAssert.Contains(noLanguage.StandardError, "requires --language");
        Assert.AreEqual(2, Run("schema", "hash", "view.gess", "--model", "view").ExitCode);
        Write("bad.gess", "wire schema :Bad as { name: :Text }\n");
        var check = Run("schema", "check", "bad.gess");
        Assert.AreEqual(1, check.ExitCode);
        StringAssert.Contains(check.StandardError, "bad.gess(1,29): error schema.notEncodable");
    }

    /// <summary>Verifies that --use-models takes the shared parts from another generation's namespace, and its usage errors.</summary>
    [TestMethod]
    public void SchemaGenerateUsesTheModelsOfAnotherGeneration()
    {
        Write("s.gess", "schema :Shape as { name: :Text }\nmodel(view) schema :View as { shape: :Shape }\nmodel(data) schema :Data as { shape: :Shape }\n");
        var csharp = Run("schema", "generate", "s.gess", "--model", "data", "--use-models", "view=Game.View", "--namespace", "Game.Data", "--language", "csharp");
        Assert.AreEqual(0, csharp.ExitCode, csharp.StandardError);
        StringAssert.Contains(csharp.StandardOutput, "//     Uses the models in 'Game.View' for :Shape.");
        StringAssert.Contains(csharp.StandardOutput, "public global::Game.View.Shape Shape { get; set; }");
        var swift = Run("schema", "generate", "s.gess", "--model", "data", "--use-models", "view=View", "--namespace", "Data", "--language", "swift");
        Assert.AreEqual(0, swift.ExitCode, swift.StandardError);
        StringAssert.Contains(swift.StandardOutput, "public var shape: View.Shape");
        Assert.AreEqual(0, Run("schema", "generate", "s.gess", "--model", "data", "--use-models", "view=Game.View", "--namespace", "Game.Data", "--language", "csharp", "-d", "Data").ExitCode);
        StringAssert.Contains(File.ReadAllText(Path.Combine(_directory, "Data", ".ges-generated.json")), "\"namespace\": \"Game.View\",\n      \"roots\": [\n        \"View\"");
        // Models at the top level are named unqualified in Swift and in the global namespace in C#.
        var top = Run("schema", "generate", "s.gess", "--model", "data", "--use-models", "view=", "--namespace", "Data", "--language", "swift");
        Assert.AreEqual(0, top.ExitCode, top.StandardError);
        StringAssert.Contains(top.StandardOutput, "//     Uses the top-level models for :Shape.");
        StringAssert.Contains(top.StandardOutput, "public var shape: Shape");
        var global = Run("schema", "generate", "s.gess", "--model", "data", "--use-models", "view=", "--namespace", "Data", "--language", "csharp");
        Assert.AreEqual(0, global.ExitCode, global.StandardError);
        StringAssert.Contains(global.StandardOutput, "public global::Shape Shape { get; set; }");
        var hidden = Run("schema", "generate", "s.gess", "--model", "data", "--use-models", "view=", "--namespace", "View.Data", "--language", "swift");
        Assert.AreEqual(1, hidden.ExitCode);
        StringAssert.Contains(hidden.StandardError, "error generate.nameCollision");
        Assert.AreEqual(1, Run("schema", "generate", "s.gess", "--model", "data", "--use-models", "view=", "--language", "swift").ExitCode);
        foreach (var malformed in new[] { "view", "=Game.View" })
        {
            Assert.AreEqual(2, Run("schema", "generate", "s.gess", "--model", "data", "--use-models", malformed, "--language", "csharp").ExitCode);
        }
        Assert.AreEqual(2, Run("schema", "generate", "s.gess", "--root", "Data", "--use-models", "view=Game.View", "--language", "csharp").ExitCode);
        var none = Run("schema", "generate", "s.gess", "--model", "data", "--use-models", "none=Game.View", "--language", "csharp");
        Assert.AreEqual(1, none.ExitCode);
        StringAssert.Contains(none.StandardError, "error generate.usage: The files have no model root in the group 'none' of --use-models.");
        var same = Run("schema", "generate", "s.gess", "--model", "data", "--use-models", "view=Game.Data", "--namespace", "Game.Data", "--language", "csharp");
        Assert.AreEqual(1, same.ExitCode);
        StringAssert.Contains(same.StandardError, "error generate.nameCollision");

        // Several generations: each part comes from the first one that declares it, here the cargo from the data generation,
        // which itself takes the shape from the view generation.
        Write("m.gess", "schema :Shape as { name: :Text }\nschema :Cargo as { shape: :Shape }\nmodel(view) schema :View as { shape: :Shape }\n"
            + "model(data) schema :Data as { cargo: :Cargo }\nmodel(events) schema :Moved as { view: :View, cargo: :Cargo, shape: :Shape }\n");
        var events = Run("schema", "generate", "m.gess", "--model", "events", "--use-models", "view=Game.View", "--use-models", "data=Game.Data", "--namespace", "Game.Events",
            "--language", "csharp");
        Assert.AreEqual(0, events.ExitCode, events.StandardError);
        StringAssert.Contains(events.StandardOutput, "//     Uses the models in 'Game.View' for :Shape, :View.\n//     Uses the models in 'Game.Data' for :Cargo.\n");
        StringAssert.Contains(events.StandardOutput, "public global::Game.Data.Cargo Cargo { get; set; }");
        StringAssert.Contains(events.StandardOutput, "public global::Game.View.Shape Shape { get; set; }");
        var twice = Run("schema", "generate", "m.gess", "--model", "events", "--use-models", "view=Game.View", "--use-models", "view=Game.Other", "--language", "csharp");
        Assert.AreEqual(2, twice.ExitCode);
        StringAssert.Contains(twice.StandardError, "error cli.usage: The model group 'view' is given twice to --use-models.");
        var shared = Run("schema", "generate", "m.gess", "--model", "events", "--use-models", "view=Game.View", "--use-models", "data=Game.View", "--language", "csharp");
        Assert.AreEqual(1, shared.ExitCode);
        StringAssert.Contains(shared.StandardError, "error generate.usage: Two used generations live in the namespace 'Game.View'");
    }

    /// <summary>Verifies that schema check resolves every set of imports and reports each error in one once, at its entry.</summary>
    [TestMethod]
    public void SchemaCheckResolvesSetsOfImports()
    {
        Write("world.gess", "module engine.world\nschema :Size as { width: :Boolean }\nmessage Ping()\nimports Good {\n  :Size, inbound Ping\n  open engine.world\n}\n");
        Write("scripts.gess", "module engine.scripts\n// both\nimports Broken {\n  Good, :Siz\n  open inbound Ping leading (a), engine.worlds\n}\nimports Second {\n  Broken\n  Ping\n}\n");
        var good = Run("schema", "check", "world.gess");
        Assert.AreEqual(0, good.ExitCode, good.StandardError);
        Assert.AreEqual("Checked world.gess." + Environment.NewLine, good.StandardOutput);
        var bad = Run("schema", "check", "world.gess", "scripts.gess");
        Assert.AreEqual(1, bad.ExitCode);
        Assert.AreEqual(string.Empty, bad.StandardOutput);
        Assert.AreEqual(string.Join(Environment.NewLine,
            "scripts.gess(4,9): error validate.unknownImport: The schemas have no type :Siz. The closest is :Size.",
            "scripts.gess(5,34): error validate.unknownImport: The schemas have no module engine.worlds. The closest is engine.world.",
            "scripts.gess(9,3): error validate.invalidImport: A message is imported with its direction: 'inbound Ping' or 'outbound Ping'.",
            ""), bad.StandardError);
    }

    /// <summary>Verifies the schema commands: check, canonical form, hash, formatting, dump and error reports.</summary>
    [TestMethod]
    public void SchemaCommandsCheckHashFormatAndDump()
    {
        Write("drone.gess", "// note\nschema :Drone as {\n  id: :Number integer between 0 and 255 key\n  x: :Quantity(m) between 0m and 2km step 1cm\n}\n");
        Assert.AreEqual(0, Run("schema", "check", "drone.gess", "--quiet").ExitCode);
        var canonical = Run("schema", "canonical", "drone.gess", "--root", "Drone");
        StringAssert.Contains(canonical.StandardOutput, "field x Quantity(meter) between 0e0 2e3 step 1e-2");
        Assert.AreEqual(16, Run("schema", "hash", "drone.gess", "--root", "Drone").StandardOutput.Trim().Length);
        Write("dice.gess", "schema :S as { d: :Dice max 2 between 1 and 6, e: :Dice, t: :Tag max 3, u: :Text max 1 | :Nothing }\n");
        Assert.AreEqual("schema :S as {\n  d: :Dice max 2 between 1 and 6\n  e: :Dice\n  t: :Tag max 3\n  u: :Text max 1 | :Nothing\n}\n", Run("schema", "format", "dice.gess").StandardOutput);
        Write("blocks.gess", "schema :N as { kind: :Tag(#row) block word, path: :Text max 8 optional block value, children: :List(:N) max 4 depth 2 optional   block   body }\n");
        Assert.AreEqual("schema :N as {\n  kind: :Tag(#row) block word\n  path: :Text max 8 optional block value\n  children: :List(:N) max 4 depth 2 optional block body\n}\n", Run("schema", "format", "blocks.gess").StandardOutput);
        var format = Run("schema", "format", "drone.gess");
        StringAssert.Contains(format.StandardOutput, "x: :Quantity(m) between 0m and 2km step 1cm");
        Assert.IsFalse(format.StandardOutput.Contains("// note", StringComparison.Ordinal));
        File.WriteAllBytes(Path.Combine(_directory, "data.bin"), [7, 0xE8, 3, 0]);
        var dump = Run("schema", "dump", "drone.gess", "--root", "Drone", "--data", "data.bin");
        StringAssert.Contains(dump.StandardOutput, "id bit=0 width=8 value=7");
        File.WriteAllBytes(Path.Combine(_directory, "delta.bin"), [7, 0]);
        var delta = Run("schema", "dump", "drone.gess", "--root", "Drone", "--data", "delta.bin", "--baseline", "data.bin");
        StringAssert.StartsWith(delta.StandardOutput, "delta bytes 2\nid bit=0 width=8 value=7");
        Assert.AreEqual(2, Run("schema", "hash", "drone.gess", "--root", "Drone", "--baseline", "data.bin").ExitCode);
        var same = Run("schema", "format", "drone.gess", "-o", "drone.gess");
        Assert.AreEqual(2, same.ExitCode);
        Assert.AreEqual(2, Run("schema", "format", "drone.gess", "-o", "").ExitCode);
        Assert.AreEqual(2, Run("schema", "format", "", "-o", "out.gess").ExitCode);
        Assert.AreEqual(2, Run("schema", "check", "").ExitCode);
        StringAssert.Contains(File.ReadAllText(Path.Combine(_directory, "drone.gess")), "// note");
        Assert.AreEqual(2, Run("schema", "check", "drone.gess", "--root", "Drone").ExitCode);
        Assert.AreEqual(2, Run("schema", "canonical", "drone.gess", "--root", "Drone", "--param", "a=1").ExitCode);
        Assert.AreEqual(2, Run("schema", "hash", "drone.gess", "--root", "Drone", "--data", "data.bin").ExitCode);
        Assert.AreEqual(2, Run("schema", "format", "drone.gess", "--root", "Drone").ExitCode);
        var unknown = Run("schema", "hash", "drone.gess", "--root", "Drone", "--param", "wrong=1");
        Assert.AreEqual(1, unknown.ExitCode);
        StringAssert.Contains(unknown.StandardError, "error schema.unknownName: The root 'Drone' has no parameter 'wrong'.");
        Write("nested.gess", "parameter width: :Quantity(m)\nschema :Inner as {\n  x: :Quantity(m) between 0m and width step 1m\n}\nschema :Outer as {\n  inner: :Inner\n}\n");
        Assert.AreEqual(0, Run("schema", "hash", "nested.gess", "--root", "Outer", "--param", "width=8m").ExitCode);
        var twice = Run("schema", "hash", "nested.gess", "--root", "Outer", "--param", "width=8m", "--param", "width=9m");
        Assert.AreEqual(2, twice.ExitCode);
        StringAssert.Contains(twice.StandardError, "The parameter 'width' is given twice.");
        Assert.AreEqual(1, Run("schema", "dump", "nested.gess", "--root", "Outer", "--param", "width=8m", "--param", "widht=9m", "--data", "data.bin").ExitCode);
        Write("broken.gess", "schema :A as {\n  a: :Quantity(kN)\n}\n");
        var broken = Run("schema", "check", "broken.gess");
        Assert.AreEqual(1, broken.ExitCode);
        StringAssert.Contains(broken.StandardError, "broken.gess(2,16): error schema.syntax");

        // Every error of every file has a line of its own, whichever command reads the schemas.
        Write("first.gess", "schema :A as {\n  a b\n  b: 3\n}\n");
        Write("second.gess", "schema :B as { b }\n");
        Write("main.ges", "on Main(args) { ConsoleOut(args) }\n");
        Write("empty.gesd", "a: 1\n");
        var first = $"first.gess(2,5): error schema.syntax: Expected ':'.{Environment.NewLine}first.gess(3,6): error schema.syntax: Expected ':'.{Environment.NewLine}";
        var both = first + $"second.gess(1,18): error schema.syntax: Expected ':'.{Environment.NewLine}";
        foreach (var arguments in new[] { new[] { "schema", "check", "first.gess", "second.gess" }, ["schema", "canonical", "first.gess", "second.gess", "--root", "A"], ["check", "main.ges", "--schema", "first.gess", "--schema", "second.gess"], ["document", "check", "empty.gesd", "--schema", "first.gess", "--schema", "second.gess"] })
        {
            var all = Run(arguments);
            Assert.AreEqual(1, all.ExitCode, all.StandardError);
            Assert.AreEqual(both, all.StandardError);
        }

        Assert.AreEqual(first, Run("schema", "format", "first.gess").StandardError);
    }

    /// <summary>Verifies existing malformed-binary fixtures are rejected before execution.</summary>
    [TestMethod]
    public void RunReportsBinaryDecodeFailure()
    {
        var fixture = Path.Combine(TestRepositoryPaths.Root, "conformance", "fixtures", "GesbV1", "invalid-magic.gesb");
        File.Copy(fixture, Path.Combine(_directory, "game.gesb"));
        var result = Run("run", "game.gesb");
        Assert.AreEqual(1, result.ExitCode);
        StringAssert.Contains(result.StandardError, "decode.");
        StringAssert.Contains(result.StandardError, "game.gesb");
        Assert.AreEqual(string.Empty, result.StandardOutput);
    }

    /// <summary>Verifies command help and program paths starting with a dash.</summary>
    /// <param name="command">The CLI command.</param>
    [TestMethod]
    [DataRow("check")]
    [DataRow("run")]
    public void CommandsSupportHelpAndDashPaths(string command)
    {
        var help = Run(command, "--help");
        Assert.AreEqual(0, help.ExitCode, help.StandardError);
        StringAssert.Contains(help.StandardOutput, "dotnet ges " + command);
        Write("-game.ges", "on Main(args) { emit ConsoleOut(value: 42) }\n");
        var result = command == "run" ? Run(command, "./-game.ges") : Run(command, "--", "-game.ges");
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
    }

    /// <summary>Verifies malformed CLI options and ambiguous program inputs fail before execution.</summary>
    [TestMethod]
    public void InvalidArgumentsConsoleOutUsageWithoutExecution()
    {
        Write("game.ges", "on initialization { publish MustNotRun }\n");
        string[][] invalid =
        [
            ["check"], ["check", "game.ges", "-o", "out.gesb"], ["check", "game.ges", "--no-debug"], ["check", "game.ges", "-q", "-v"],
            ["run"], ["run", "game.ges", "other.gesb"], ["run", "game.ges", "--unknown"],
            ["run", "game.ges", "--seed"], ["run", "game.ges", "--seed", "9223372036854775808"], ["run", "game.ges", "--seed", "1", "--seed", "2"],
            ["run", "game.ges", "--seed", "1.2"], ["run", "game.ges", "--max-messages", "0"], ["run", "game.ges", "--max-steps", "-1"],
            ["run", "game.ges", "--max-steps", "2147483648"], ["run", "game.ges", "--scenario"], ["run", "game.ges", "--scenario", ""],
            ["run", "game.ges", "--scenario", "--seed"], ["run", "game.ges", "--quiet", "--verbose"], ["run", "game.ges", "--arg"],
            ["run", "game.ges", "--interactive", "--scenario", "scenario.ges"], ["run", "game.ges", "--interactive", "--arg", "text"],
            ["run", "game.ges", "--scenario", "scenario.ges", "--arg", "text"],
            ["run", "game.ges", "--args"], ["run", "game.ges", "--args", "--color"], ["run", "game.ges", "--args", "text", "--colro"],
            ["run", "game.ges", "--interactive", "--args", "text"], ["run", "game.ges", "--scenario", "scenario.ges", "--args", "text"],
            ["run", "game.ges", "--interactive", "--", "text"], ["run", "game.ges", "--scenario", "scenario.ges", "--", "text"]
        ];
        foreach (var arguments in invalid)
        {
            var result = Run(arguments);
            Assert.AreEqual(2, result.ExitCode, string.Join(' ', arguments) + Environment.NewLine + result.StandardError);
            StringAssert.Contains(result.StandardError, "cli.usage");
            Assert.AreEqual(string.Empty, result.StandardOutput);
        }
        Assert.HasCount(1, Directory.GetFiles(_directory));
    }

    private void Write(string name, string source) => File.WriteAllText(Path.Combine(_directory, name), source, new UTF8Encoding(false, true));
    private DotNetProcessResult Run(params string[] arguments) => ToolProcess.Execute(_directory, arguments);
    private static string Lines(params string[] lines) => string.Join(Environment.NewLine, lines) + Environment.NewLine;
}
