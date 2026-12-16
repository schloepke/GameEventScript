// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Tool;

namespace GameEventScript.Tests.Native.Tool;

/// <summary>Verifies `ges launch` through the CLI process; scripts/test-cli-build.py holds the expectations both CLIs share,
/// including the interrupt.</summary>
[TestClass]
public sealed class GameEventScriptLaunchCommandTests
{
    private const string Header = ":Schema(:GesBuild)\n";
    private string _directory = null!;

    /// <summary>Creates an isolated project directory.</summary>
    [TestInitialize]
    public void CreateWorkspace()
    {
        _directory = Path.Combine(TestRepositoryPaths.Root, "artifacts", "csharp", "tests", "tool-launch", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Deletes the test's files.</summary>
    [TestCleanup]
    public void DeleteWorkspace() => Directory.Delete(_directory, true);

    /// <summary>Verifies that an ended process finishes once its group is empty and is never signalled or seen running
    /// after that, since its id may then belong to another process group.</summary>
    [TestMethod]
    public void EndedProcessesFinishWithTheirGroup()
    {
        if (OperatingSystem.IsWindows()) return;
        using var ended = new ManualResetEventSlim();
        var process = LaunchProcess.Start("child", "/bin/sh", "sh", ["-c", "(sleep 1) & exit 0"], _directory, [], _ => ended.Set());
        Assert.IsTrue(ended.Wait(TimeSpan.FromSeconds(10)));
        Assert.IsFalse(process.Finished, "A process of the group still runs.");
        Assert.IsTrue(process.Running);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!process.Finished && DateTime.UtcNow < deadline) Thread.Sleep(20);
        Assert.IsTrue(process.Finished);
        Assert.IsFalse(process.Running);
        process.Send(LaunchProcess.Kill);
        Assert.IsTrue(process.WaitForOutput(DateTime.UtcNow + TimeSpan.FromSeconds(10)));
    }

    /// <summary>Verifies that the launch's target is built first, that a process that ends stops the others with SIGINT,
    /// and that the launch exits with its exit code.</summary>
    [TestMethod]
    public void OneProcessEndingStopsTheOthers()
    {
        if (OperatingSystem.IsWindows()) return;
        Write("build.gesd", Header + """
            steps: [run #prepare, program: 'sh', arguments: ['-c', 'echo prepared']]
            targets: [target #play { prepare }]
            launches: [
              launch #pair, build: play {
                process #server, program: 'sh', arguments: ['-c', 'trap "echo stopping; exit 0" INT; echo listening; touch ready; while true; do sleep 0.05; done']
                process #client, program: 'sh', arguments: ['-c', 'while [ ! -f ready ]; do sleep 0.02; done; echo done >&2; exit 4']
              }
            ]
            """);
        var result = ToolProcess.Execute(_directory, "launch", "pair");
        Assert.AreEqual(4, result.ExitCode, result.StandardError);
        StringAssert.StartsWith(result.StandardOutput, "Build build.gesd, target play: 1 step.\nrun prepare: sh -c 'echo prepared'\nprepare | prepared\nrun prepare: done.\n");
        // The processes' lines interleave with the CLI's own in the order they arrive, so each is compared on its own.
        var lines = result.StandardOutput.Split('\n');
        StringAssert.EndsWith(string.Join('\n', lines.Where(line => !line.StartsWith("server | ", StringComparison.Ordinal))),
            "Launch build.gesd, pair: 2 processes.\n"
            + "process server: sh -c 'trap \"echo stopping; exit 0\" INT; echo listening; touch ready; while true; do sleep 0.05; done'\n"
            + "process client: sh -c 'while [ ! -f ready ]; do sleep 0.02; done; echo done >&2; exit 4'\n"
            + "process server: stopped.\n");
        StringAssert.EndsWith(string.Join('\n', lines.Where(line => line.StartsWith("server | ", StringComparison.Ordinal) || line.StartsWith("process server: stopped", StringComparison.Ordinal))),
            "server | listening\nserver | stopping\nprocess server: stopped.");
        Assert.AreEqual("client | done\nprocess client: ended with exit code 4.\n"
            + "build.gesd: error build.processEnded: Launch pair stopped: process client ended with exit code 4.\n", result.StandardError);
    }

    /// <summary>Verifies the arguments a launch's parameters, flags, variables and the rest of the command line give, the
    /// list of launches, and that --no-build leaves out the build.</summary>
    [TestMethod]
    public void ParametersFlagsAndTheRestFillTheArguments()
    {
        Write("build.gesd", Header + """
            variables: [variable #tool, default: 'sh']
            steps: [run #prepare, program: 'sh', arguments: ['-c', 'echo prepared']]
            targets: [target #play { prepare }]
            launches: [
              launch #play, build: play, parameters: [[name: #port, default: '4000'], [name: #mode], [name: #verbose, kind: #flag, value: '-v']] {
                process #server, program: '{tool}', arguments: ['server.sh', '{verbose}', '--port={port}', '{mode}'], directory: 'srv', environment: ['PORT={port}']
                process #client, program: 'client', arguments: ['{verbose}'], rest: true
                process #win, program: 'win.exe', systems: [#windows]
              }
            ]
            """);
        var plan = ToolProcess.Execute(_directory, "launch", "play", "--plan", "--mode", "", "--port=5", "--", "a b", "c");
        Assert.AreEqual(0, plan.ExitCode, plan.StandardError);
        var skip = OperatingSystem.IsWindows() ? "process win: win.exe\n" : "skip process win: only on windows.\n";
        Assert.AreEqual("sh -c 'echo prepared'\nprocess server: (cd srv && PORT=5 sh server.sh --port=5)\nprocess client: client 'a b' c\n" + skip, plan.StandardOutput);
        var flagged = ToolProcess.Execute(_directory, "launch", "play", "--plan", "--no-build", "--verbose", "--mode", "fast", "--set", "tool=bash");
        Assert.AreEqual("process server: (cd srv && PORT=4000 bash server.sh -v --port=4000 fast)\nprocess client: client -v\n" + skip, flagged.StandardOutput);
        var list = ToolProcess.Execute(_directory, "launch");
        Assert.AreEqual("Launches in build.gesd:\n  play [--port <value>] --mode <value> [--verbose]: builds play, starts server, client, win (only on windows).\n", list.StandardOutput);
        var missing = ToolProcess.Execute(_directory, "launch", "play");
        Assert.AreEqual(2, missing.ExitCode);
        Assert.AreEqual("error cli.usage: The launch play needs --mode <value>. Run 'dotnet ges launch --help' for usage.\n", missing.StandardError);
    }

    /// <summary>Verifies that parameters may not take the names of the launch's options or of variables.</summary>
    [TestMethod]
    public void ParametersKeepNamesOfTheirOwn()
    {
        Write("build.gesd", Header + """
            variables: [variable #tool, default: 'sh']
            steps: []
            launches: [
              launch #a, parameters: [[name: #plan], [name: #root], [name: #tool]] {
                process #p, program: 'sh'
              }
            ]
            """);
        var result = ToolProcess.Execute(_directory, "launch", "a");
        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual("build.gesd(5,34): error build.duplicateName: 'plan' is an option of ges launch.\n"
            + "build.gesd(5,49): error build.duplicateName: 'root' names a variable; a parameter of the launch a takes a name of its own.\n"
            + "build.gesd(5,64): error build.duplicateName: 'tool' names a variable; a parameter of the launch a takes a name of its own.\n", result.StandardError);
    }

    /// <summary>Verifies that a .gesd argument after a parameter is its value when build.gesd here or another argument gives
    /// the build file, that after a flag it is the build file, and that without either it stays the build file.</summary>
    [TestMethod]
    public void GesdArgumentsAfterParametersAreTheirValues()
    {
        Write("build.gesd", Header + """
            steps: []
            launches: [
              launch #play, parameters: [[name: #config], [name: #verbose, kind: #flag, value: '-v']] {
                process #server, program: 'sh', arguments: ['{config}', '{verbose}']
              }
            ]
            """);
        Write(Path.Combine("sub", "build.gesd"), File.ReadAllText(Path.Combine(_directory, "build.gesd")));
        var value = ToolProcess.Execute(_directory, "launch", "play", "--plan", "--config", "game.gesd");
        Assert.AreEqual(0, value.ExitCode, value.StandardError);
        Assert.AreEqual("process server: sh game.gesd\n", value.StandardOutput);
        var named = ToolProcess.Execute(_directory, "launch", "sub/build.gesd", "play", "--plan", "--config", "game.gesd");
        Assert.AreEqual("process server: (cd sub && sh game.gesd)\n", named.StandardOutput);
        var flag = ToolProcess.Execute(_directory, "launch", "play", "--plan", "--config", "a.gesd", "--verbose", "sub/build.gesd");
        Assert.AreEqual("process server: (cd sub && sh a.gesd -v)\n", flag.StandardOutput);
        var twice = ToolProcess.Execute(_directory, "launch", "build.gesd", "play", "--verbose", "sub/build.gesd");
        Assert.AreEqual(2, twice.ExitCode);
        Assert.AreEqual("error cli.usage: Specify one build file. Run 'dotnet ges launch --help' for usage.\n", twice.StandardError);
        var alone = ToolProcess.Execute(Path.Combine(_directory, "sub"), "launch", "play", "--plan", "--config", "../build.gesd");
        Assert.AreEqual("process server: sh ../build.gesd\n", alone.StandardOutput);
        File.Delete(Path.Combine(_directory, "sub", "build.gesd"));
        var file = ToolProcess.Execute(Path.Combine(_directory, "sub"), "launch", "play", "--plan", "--config", "../build.gesd");
        Assert.AreEqual(2, file.ExitCode);
        Assert.AreEqual("error cli.usage: ../build.gesd was taken as the build file, so --config has no value; write --config=../build.gesd if it is the value. Run 'dotnet ges launch --help' for usage.\n", file.StandardError);
    }

    /// <summary>Verifies that --watch restarts only the process whose restart step changed its output, that a failed build
    /// restarts nothing and keeps the processes running, and that SIGINT stops every process with exit code 130; and that it does
    /// not go with --plan or --no-build.</summary>
    [TestMethod]
    public void WatchRestartsTheProcessesOfChangedSteps()
    {
        if (OperatingSystem.IsWindows()) return;
        Write("build.gesd", Header + """
            steps: [run #config, program: 'sh', arguments: ['-c', 'mkdir -p out && cp config.txt out/config.txt && ! grep -q bad out/config.txt'], inputs: ['config.txt'], outputs: ['out/config.txt']]
            targets: [target #all { config }]
            launches: [
              launch #dev, build: all {
                process #server, program: 'sh', arguments: ['-c', 'trap "echo stopping; exit 0" INT; echo $$ > server.pid; echo "serving $(cat out/config.txt)"; while true; do sleep 0.05; done'], restart: [config]
                process #viewer, program: 'sh', arguments: ['-c', 'trap "echo stopping; exit 0" INT; echo $$ > viewer.pid; echo viewing; while true; do sleep 0.05; done']
              }
            ]
            """);
        Write("config.txt", "a\n");
        foreach (var option in new[] { "--plan", "--no-build" })
        {
            var usage = ToolProcess.Execute(_directory, "launch", "dev", "--watch", option);
            Assert.AreEqual(2, usage.ExitCode);
            StringAssert.StartsWith(usage.StandardError, "error cli.usage: --watch ");
        }

        using var watch = new ToolWatch(_directory, "launch", "dev", "--watch");
        watch.WaitFor("server | serving a");
        watch.WaitFor("viewer | viewing");
        watch.WaitFor("watch: waiting for changes.");
        Write("config.txt", "b\n");
        watch.WaitFor("server | serving b");
        watch.WaitFor("watch: waiting for changes.", 2);
        StringAssert.Contains(watch.Output, "watch: config.txt changed, rebuilding.\n");
        StringAssert.Contains(watch.Output, "Built target all: 1 step done (");
        Assert.AreEqual(1, watch.Count("process server: restarting."));
        Assert.AreEqual(1, watch.Count("viewer | viewing"), "A process without a changed restart step keeps running.");
        Write("config.txt", "bad\n");
        watch.WaitFor("watch: waiting for changes.", 3);
        // Standard error is read apart from standard output, so its lines are awaited on their own.
        watch.WaitFor("run config: failed with exit code 1.");
        Assert.AreEqual(1, watch.Count("process server: restarting."), "A failed build restarts nothing.");
        Assert.AreEqual(130, watch.Interrupt());
        StringAssert.Contains(watch.Output, "process server: stopped.\nprocess viewer: stopped.\n");
        Assert.IsFalse(ToolWatch.Runs(Path.Combine(_directory, "server.pid")));
        Assert.IsFalse(ToolWatch.Runs(Path.Combine(_directory, "viewer.pid")));
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
