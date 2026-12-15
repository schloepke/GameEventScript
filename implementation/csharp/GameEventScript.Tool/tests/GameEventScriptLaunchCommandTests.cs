// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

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
        StringAssert.EndsWith(result.StandardOutput, "Launch build.gesd, pair: 2 processes.\n"
            + "process server: sh -c 'trap \"echo stopping; exit 0\" INT; echo listening; touch ready; while true; do sleep 0.05; done'\n"
            + "process client: sh -c 'while [ ! -f ready ]; do sleep 0.02; done; echo done >&2; exit 4'\n"
            + "server | listening\nserver | stopping\nprocess server: stopped.\n");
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
        Assert.AreEqual("error cli.usage: Specify a value after --config. Run 'dotnet ges launch --help' for usage.\n", file.StandardError);
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
