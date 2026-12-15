// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace GameEventScript.Tool;

// `launch`: builds a launch's target and starts its processes together (specs/Build.md#launches), with the launch's
// parameters and flags from the command line, their output prefixed with their names, and stops them all when one ends or on
// Ctrl-C or SIGTERM. Without a name it lists the launches of the build file.
internal static class LaunchCommand
{
    // The grace periods of stopping: SIGINT, then SIGTERM after the first, then SIGKILL after the second.
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(5);

    // How long the output of ended processes may take to end, for processes they started that keep it open.
    private static readonly TimeSpan Drain = TimeSpan.FromSeconds(1);

    private const string HelpText = """
Usage:
  dotnet ges launch [<name>] [<build.gesd>] [--no-build] [--force] [--plan] [--set <name>=<value> ...]
                    [--<parameter> <value> | --<parameter>=<value> | --<flag> ...] [-- <argument> ...]

Options:
  --no-build          Start the processes without building the launch's target first.
  --force             Run every step of the build, also those that are up to date.
  --plan              Print the commands of the build and the processes' command lines without
                      running them.
  --set <n>=<v>       Give the variable n the text v, over its environment variable, build.local.gesd
                      and its defaults. Repeatable.
  --<parameter> <v>   Give the launch's parameter the text v instead of its default.
  --<flag>            Give the launch's flag, which inserts its value.
  -h, --help          Show this help.

Without a name, the launches of the build file are listed with their parameters. The build
file is the argument ending in .gesd, otherwise build.gesd in the current directory; the
launch's parameters follow its name. A .gesd argument right after --name is the value of
the launch's parameter name when another argument or build.gesd here gives the build file,
otherwise, or after a flag, the build file; --name=value always works.
A launch builds its target as ges build does, skipping the steps that are up to date, then
starts every process that runs on this system, each without a shell and with standard input
from the null device, and prefixes each line of their output with the process's name. Texts name variables and the launch's parameters as {name}; an
argument that is only a parameter with an empty value is left out. The arguments after -- go
to the process marked rest, otherwise to the first. When one process ends, or on Ctrl-C, all
processes stop: they get SIGINT, after 5 s SIGTERM, after another 5 s SIGKILL; a second Ctrl-C
kills them at once. The launch exits with the code of the process that ended (1 if a signal
ended it), with 130 after Ctrl-C and 143 after SIGTERM.
""";

    // What a running launch waits for: a process that ended (its index), or a signal to the CLI.
    private const int InterruptEvent = -2;
    private const int TerminateEvent = -15;

    // A process ready to start, with its texts expanded.
    private sealed record Prepared(BuildFile.Process Process, string Path, string Program, List<string> Arguments, string? Directory, List<string> Environment);

    internal static int Run(string[] arguments)
    {
        if (arguments is ["--help"] or ["-h"])
        {
            Console.WriteLine(HelpText);
            return 0;
        }

        string? path = null;
        string? name = null;
        var noBuild = false;
        var force = false;
        var plan = false;
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        var options = new List<string>();
        var rest = new List<string>();
        // The arguments ending in .gesd that directly follow an option `--name`: the value of the launch's parameter name, or
        // else the build file.
        var valued = new List<(int Option, string Name, string Argument)>();
        var lastOption = -1;
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (argument == "--")
            {
                rest.AddRange(arguments[(index + 1)..]);
                break;
            }
            if (argument is "--help" or "-h")
            {
                Console.WriteLine(HelpText);
                return 0;
            }
            if (argument == "--no-build") noBuild = true;
            else if (argument == "--force") force = true;
            else if (argument == "--plan") plan = true;
            else if (argument == "--watch") return UsageError("--watch is not available yet; launch without it.");
            else if (argument == "--set")
            {
                if (index + 1 == arguments.Length) return UsageError("Specify name=value after --set.");
                var variable = arguments[++index];
                var separator = variable.IndexOf('=');
                if (separator <= 0) return UsageError("A variable is written name=value.");
                variables[variable[..separator]] = variable[(separator + 1)..];
            }
            else if (argument.EndsWith(".gesd", StringComparison.Ordinal) && !argument.StartsWith('-') && lastOption >= 0 && lastOption == index - 1)
            {
                valued.Add((options.Count, options[^1][2..], argument));
                options.Add(argument);
            }
            else if (argument.EndsWith(".gesd", StringComparison.Ordinal) && !argument.StartsWith('-'))
            {
                if (path is not null) return UsageError("Specify one build file.");
                path = argument;
            }
            else if (argument.StartsWith('-'))
            {
                if (name is null) return UsageError($"Give the launch's name before its option '{argument}'.");
                if (argument.StartsWith("--", StringComparison.Ordinal) && argument.Length > 2 && argument.IndexOf('=') < 0) lastOption = index;
                options.Add(argument);
            }
            else if (name is null)
            {
                if (string.IsNullOrWhiteSpace(argument)) return UsageError("The launch's name must not be empty.");
                name = argument;
            }
            else options.Add(argument);
        }

        var current = Directory.GetCurrentDirectory();
        // Without another build file and without build.gesd here, the one .gesd argument after an option is the build file.
        var determined = path is not null;
        if (path is null && valued.Count > 0 && !File.Exists(Path.Combine(current, "build.gesd")))
        {
            if (valued.Count > 1) return UsageError("Specify one build file.");
            path = valued[0].Argument;
            options.RemoveAt(valued[0].Option);
            valued.Clear();
            determined = true;
        }
        var file = BuildCommand.Open(path, variables, current, out var display, out var code);
        if (file is null) return code;
        if (name is null) return List(file, display);
        var launch = file.FindLaunch(name);
        // A .gesd argument after an option that is no parameter of the launch, a flag or an unknown name, is the build file.
        var files = valued.FindAll(item => !IsParameter(launch, item.Name));
        if (files.Count > 0)
        {
            if (determined || files.Count > 1) return UsageError("Specify one build file.");
            path = files[0].Argument;
            options.RemoveAt(files[0].Option);
            file = BuildCommand.Open(path, variables, current, out display, out code);
            if (file is null) return code;
            launch = file.FindLaunch(name);
            if (valued.Exists(item => item != files[0] && !IsParameter(launch, item.Name))) return UsageError("Specify one build file.");
        }
        if (launch is null)
        {
            Console.Error.WriteLine($"error build.unknownLaunch: {display} declares no launch '{name}'.");
            return 2;
        }
        var values = Values(file, launch, options, out var usage, out var missing);
        if (values is null) return UsageError(usage!);

        var context = new BuildCommand.Context(file, display, file.Directory, current, false, false, force);
        var running = launch.Processes.FindAll(process => process.RunsHere);
        var restProcess = launch.Processes.Find(process => process.Model.Rest) ?? running.FirstOrDefault();
        var prepared = new List<Prepared>();
        foreach (var process in running)
        {
            var program = file.ExpandLaunch(process.Program, values, missing);
            var expanded = new List<string>();
            foreach (var argument in process.Arguments)
                if (!IsEmptyParameter(argument.Value, values)) expanded.Add(file.ExpandLaunch(argument, values, missing));
            if (process == restProcess) expanded.AddRange(rest);
            var directory = process.Directory is { } written ? BuildGlob.Normalize(file.ExpandLaunch(written, values, missing)) : null;
            var environment = process.Environment.ConvertAll(entry => file.ExpandLaunch(entry, values, missing));
            prepared.Add(new Prepared(process, "", program, expanded, directory, environment));
        }
        var diagnostics = new List<BuildFile.Diagnostic>();
        List<int>? selection = null;
        var title = "";
        if (!noBuild && launch.Model.Build is { } target)
        {
            selection = BuildCommand.Select(file, [target], out title, out _);
            diagnostics.AddRange(BuildCommand.MissingVariables(file, selection, check: false));
        }
        BuildCommand.AddMissing(file, missing, diagnostics);
        if (context.Report(diagnostics)) return 1;
        if (selection is not null)
        {
            var bound = context.BindParameters(selection, []);
            if (bound != 0) return bound;
        }

        if (plan)
        {
            if (selection is not null) context.Plan(selection);
            foreach (var process in launch.Processes)
            {
                if (prepared.Find(item => item.Process == process) is not { } item) Console.WriteLine(SkipLine(process));
                else Console.WriteLine($"{process.Title}: {context.ShellLine(item.Environment, item.Program, item.Arguments, item.Directory)}");
            }
            return 0;
        }
        if (selection is not null && context.Build(selection, title) != 0) return 1;

        var errors = new List<BuildFile.Diagnostic>();
        for (var index = 0; index < prepared.Count; index++)
        {
            var item = prepared[index];
            var process = item.Process;
            var working = item.Directory is null ? file.Directory : BuildGlob.Join(file.Directory, item.Directory);
            if (!Directory.Exists(working))
            {
                errors.Add(new BuildFile.Diagnostic(process.Directory!.Value.Offset, "build.noMatch", $"{process.Title}: the directory '{item.Directory}' does not exist."));
                continue;
            }
            var resolved = BuildCommand.Context.ResolveProgram(item.Program, working, out var problem);
            if (resolved is null)
            {
                errors.Add(new BuildFile.Diagnostic(process.Program.Offset, "build.programNotFound", $"{process.Title}: {problem}"));
                continue;
            }
            if (OperatingSystem.IsWindows() && Path.GetExtension(resolved).ToLowerInvariant() is ".cmd" or ".bat")
                foreach (var argument in item.Arguments)
                    if (argument.IndexOfAny(['"', '&', '|', '<', '>', '^', '%']) >= 0)
                        errors.Add(new BuildFile.Diagnostic(process.Program.Offset, "build.unsafeArgument",
                            $"{process.Title}: cmd.exe reads the characters \"&|<>^% of '{argument}', which a .cmd or .bat program cannot take safely."));
            prepared[index] = item with { Path = resolved };
        }
        if (context.Report(errors)) return 1;

        return Start(context, display, launch, prepared, file.Directory);
    }

    // The values of the launch's parameters by name: a parameter's text from the command line as written, else its default; a
    // flag's value when it is given, else empty. Null with the usage error when an option is unknown, repeated, lacks its value
    // or a parameter without default is not given. Variables without a value that the used texts name go to missing.
    private static Dictionary<string, string?>? Values(BuildFile file, BuildFile.Launch launch, List<string> options, out string? usage, out List<BuildFile.Missing> missing)
    {
        usage = null;
        missing = [];
        var given = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var index = 0; index < options.Count; index++)
        {
            var option = options[index];
            if (!option.StartsWith("--", StringComparison.Ordinal) || option.Length == 2)
            {
                usage = $"Unexpected argument '{option}'; arguments for the processes follow --.";
                return null;
            }
            var name = option[2..];
            string? value = null;
            var separator = name.IndexOf('=');
            if (separator >= 0)
            {
                value = name[(separator + 1)..];
                name = name[..separator];
            }
            var parameter = launch.Parameters.Find(candidate => candidate.Name == name);
            if (parameter is null)
            {
                usage = $"The launch {launch.Name} has no parameter '{name}'.";
                return null;
            }
            if (given.ContainsKey(name))
            {
                usage = $"--{name} is given twice.";
                return null;
            }
            if (parameter.Flag && value is not null)
            {
                usage = $"The flag --{name} takes no value.";
                return null;
            }
            if (!parameter.Flag && value is null)
            {
                if (index + 1 == options.Count)
                {
                    usage = $"Specify a value after --{name}.";
                    return null;
                }
                value = options[++index];
            }
            given[name] = value;
        }
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var parameter in launch.Parameters)
        {
            if (parameter.Flag) values[parameter.Name] = given.ContainsKey(parameter.Name) ? file.ExpandLaunch(parameter.Value!.Value, null, missing) : "";
            else if (given.TryGetValue(parameter.Name, out var value)) values[parameter.Name] = value;
            else if (parameter.Default is { } written) values[parameter.Name] = file.ExpandLaunch(written, null, missing);
            else
            {
                usage = $"The launch {launch.Name} needs --{parameter.Name} <value>.";
                return null;
            }
        }
        return values;
    }

    // Whether the launch has a parameter, not a flag, of this name.
    private static bool IsParameter(BuildFile.Launch? launch, string name) => launch?.Parameters.Find(parameter => parameter.Name == name) is { Flag: false };

    // Whether an argument is only `{name}` of a parameter whose value is empty, which leaves it out.
    private static bool IsEmptyParameter(string argument, Dictionary<string, string?> values)
        => argument.Length > 2 && argument[0] == '{' && argument[^1] == '}' && values.TryGetValue(argument[1..^1], out var value) && value == "";

    private static string SkipLine(BuildFile.Process process) => $"skip {process.Title}: only on {BuildFile.Join(process.Systems!)}.";

    // Lists the launches with their options, the target they build and the processes they start.
    private static int List(BuildFile file, string display)
    {
        if (file.Launches.Count == 0)
        {
            Console.WriteLine($"{display} declares no launches.");
            return 0;
        }
        Console.WriteLine($"Launches in {display}:");
        foreach (var launch in file.Launches)
        {
            var line = "  " + launch.Name;
            foreach (var parameter in launch.Parameters)
                line += parameter.Flag ? $" [--{parameter.Name}]" : parameter.Default is null ? $" --{parameter.Name} <value>" : $" [--{parameter.Name} <value>]";
            var processes = launch.Processes.ConvertAll(process => process.Systems is null ? process.Name : $"{process.Name} (only on {BuildFile.Join(process.Systems)})");
            line += ": " + (launch.Model.Build is { } target ? $"builds {target}, " : "") + "starts " + string.Join(", ", processes) + ".";
            Console.WriteLine(line);
        }
        return 0;
    }

    // Starts the processes and waits until one ends or a signal arrives, then stops them all.
    private static int Start(BuildCommand.Context context, string display, BuildFile.Launch launch, List<Prepared> prepared, string directory)
    {
        var events = new BlockingCollection<int>();
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal =>
        {
            signal.Cancel = true;
            events.Add(InterruptEvent);
        });
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal =>
        {
            signal.Cancel = true;
            events.Add(TerminateEvent);
        });
        BuildCommand.Context.Write(Console.Out, $"Launch {display}, {launch.Name}: {Processes(prepared.Count)}.");
        var started = new List<LaunchProcess>();
        foreach (var process in launch.Processes)
        {
            if (prepared.Find(item => item.Process == process) is not { } item)
            {
                BuildCommand.Context.Write(Console.Out, SkipLine(process));
                continue;
            }
            BuildCommand.Context.Write(Console.Out, $"{process.Title}: {BuildCommand.Context.CommandLine(item.Program, item.Arguments)}");
            var environment = item.Environment.ConvertAll(entry => (entry[..entry.IndexOf('=')], entry[(entry.IndexOf('=') + 1)..]));
            var index = started.Count;
            try
            {
                started.Add(LaunchProcess.Start(process.Name, item.Path, item.Program, item.Arguments,
                    item.Directory is null ? directory : BuildGlob.Join(directory, item.Directory), environment, _ => events.Add(index)));
            }
            catch (Win32Exception exception)
            {
                context.Report([new BuildFile.Diagnostic(process.Program.Offset, "build.programNotFound", $"{process.Title}: '{item.Program}' does not start: {exception.Message}")]);
                Stop(started, events, console: false);
                foreach (var other in started) BuildCommand.Context.Write(Console.Out, $"process {other.Name}: stopped.");
                return 1;
            }
        }
        if (started.Count == 0) return 0;

        var first = events.Take();
        LaunchProcess? ended = first >= 0 ? started[first] : null;
        if (ended is not null)
        {
            ended.WaitForOutput(DateTime.UtcNow + Drain);
            BuildCommand.Context.Write(ended.ExitCode == 0 && ended.Signal == 0 ? Console.Out : Console.Error, $"process {ended.Name}: {Ending(ended)}.");
        }
        Stop(started, events, console: first == InterruptEvent);
        foreach (var process in started)
            if (process != ended) BuildCommand.Context.Write(Console.Out, $"process {process.Name}: stopped.");
        if (ended is null) return first == InterruptEvent ? 130 : 143;
        if (ended.ExitCode == 0 && ended.Signal == 0) return 0;
        BuildCommand.Context.Write(Console.Error, $"{display}: error build.processEnded: Launch {launch.Name} stopped: process {ended.Name} {Ending(ended)}.");
        return ended.Signal != 0 ? 1 : ended.ExitCode;
    }

    private static string Ending(LaunchProcess process) => process.Signal != 0 ? $"ended by signal {process.Signal}" : $"ended with exit code {process.ExitCode}";

    // Stops every process with everything it started: SIGINT, after the grace period SIGTERM, after another SIGKILL, at once on
    // a second Ctrl-C. Windows has no signals: a Ctrl-C of the console reached the processes already, otherwise they are killed.
    private static void Stop(List<LaunchProcess> processes, BlockingCollection<int> events, bool console)
    {
        var start = DateTime.UtcNow;
        var stage = 0;
        foreach (var process in processes) process.Send(LaunchProcess.Interrupt);
        if (OperatingSystem.IsWindows() && !console) Escalate(LaunchProcess.Kill, 2);
        while (!processes.TrueForAll(process => process.Ended && (stage == 2 || !process.Running)))
        {
            if (events.TryTake(out var signal, 50))
            {
                if (signal == InterruptEvent) Escalate(LaunchProcess.Kill, 2);
                continue;
            }
            var elapsed = DateTime.UtcNow - start;
            if (stage == 0 && elapsed >= Grace) Escalate(LaunchProcess.Terminate, 1);
            else if (stage == 1 && elapsed >= Grace * 2) Escalate(LaunchProcess.Kill, 2);
        }
        var deadline = DateTime.UtcNow + Drain;
        foreach (var process in processes) process.WaitForOutput(deadline);

        void Escalate(int signal, int next)
        {
            foreach (var process in processes) process.Send(signal);
            stage = Math.Max(stage, next);
        }
    }

    private static string Processes(int count) => count == 1 ? "1 process" : $"{count} processes";

    private static int UsageError(string message)
    {
        Console.Error.WriteLine($"error cli.usage: {message} Run 'dotnet ges launch --help' for usage.");
        return 2;
    }
}
