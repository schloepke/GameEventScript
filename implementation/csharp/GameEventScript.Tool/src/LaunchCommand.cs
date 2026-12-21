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
  dotnet ges launch [<name>] [<build.gesd>] [--no-build | --watch] [--force] [--plan] [--set <name>=<value> ...]
                    [--<parameter> <value> | --<parameter>=<value> | --<flag> ...] [-- <argument> ...]

Options:
  --no-build          Start the processes without building the launch's target first.
  --force             Run every step of the build, also those that are up to date.
  --watch             Keep running: build the steps whose inputs change again and restart the
                      processes whose restart steps changed their output.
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
ended it), with 130 after Ctrl-C and 143 after SIGTERM. With --watch a process that ends is
reported and the others keep running; a failed build restarts nothing, a changed build file is
read again, and the launch runs until Ctrl-C or SIGTERM.
""";

    // What a running launch waits for: a process that ended (its index), or a signal to the CLI.
    private const int InterruptEvent = BuildWatch.InterruptEvent;
    private const int TerminateEvent = BuildWatch.TerminateEvent;

    // A process ready to start, with its texts expanded.
    private sealed record Prepared(BuildFile.Process Process, string Path, string Program, List<string> Arguments, string? Directory, List<string> Environment)
    {
        // Whether another preparation runs the same command in the same way.
        internal bool SameCommand(Prepared other) => Path == other.Path && Program == other.Program && Arguments.SequenceEqual(other.Arguments)
            && Directory == other.Directory && Environment.SequenceEqual(other.Environment);
    }

    // A launch ready to build and start: its file, the context of its build, the processes that run here and the steps of its
    // target (null without a build).
    private sealed record Setup(BuildFile File, string Display, BuildFile.Launch Launch, BuildCommand.Context Context, List<Prepared> Prepared, List<int>? Selection, string Title);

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
        var watch = false;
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
            else if (argument == "--watch") watch = true;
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
        if (watch && plan) return UsageError("--watch keeps the launch running; it does not go with --plan.");
        if (watch && noBuild) return UsageError("--watch builds the launch's target again; it does not go with --no-build.");

        var current = Directory.GetCurrentDirectory();
        // Without another build file and without build.gesd here, the one .gesd argument after an option is the build file.
        var determined = path is not null;
        // The option whose following .gesd argument became the build file.
        (int Option, string Name, string Argument)? taken = null;
        if (path is null && valued.Count > 0 && !File.Exists(Path.Combine(current, "build.gesd")))
        {
            if (valued.Count > 1) return UsageError("Specify one build file.");
            taken = valued[0];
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
        if (taken is { } option && IsParameter(launch, option.Name))
            return UsageError($"{option.Argument} was taken as the build file, so --{option.Name} has no value; write --{option.Name}={option.Argument} if it is the value.");
        var setup = Prepare(file, display, launch, options, rest, noBuild, force, current, out code);
        if (setup is null) return code;
        var context = setup.Context;

        if (plan)
        {
            if (setup.Selection is not null) context.Plan(setup.Selection);
            foreach (var process in launch.Processes)
            {
                if (setup.Prepared.Find(item => item.Process == process) is not { } item) Console.WriteLine(SkipLine(process));
                else Console.WriteLine($"{process.Title}: {context.ShellLine(item.Environment, item.Program, item.Arguments, item.Directory)}");
            }
            return 0;
        }
        if (watch)
        {
            var buildFile = path ?? "build.gesd";
            return Watch(setup, buildFile, () =>
            {
                var reloaded = BuildCommand.Open(buildFile, variables, current, out var shown, out _);
                if (reloaded is null) return null;
                if (reloaded.FindLaunch(name) is not { } next)
                {
                    Console.Error.WriteLine($"error build.unknownLaunch: {shown} declares no launch '{name}'.");
                    return null;
                }
                return Prepare(reloaded, shown, next, options, rest, false, force, current, out _);
            });
        }
        if (setup.Selection is not null && context.Build(setup.Selection, setup.Title) != 0) return 1;
        var resolved = Resolve(setup);
        if (resolved is null) return 1;
        return Start(context, display, launch, resolved, file.Directory);
    }

    // Expands the texts of the launch's processes with its parameters from the command line and selects the steps of its
    // target; null with the exit code after printing the errors.
    private static Setup? Prepare(BuildFile file, string display, BuildFile.Launch launch, List<string> options, List<string> rest, bool noBuild, bool force,
        string current, out int code)
    {
        var values = Values(file, launch, options, out var usage, out var missing);
        if (values is null)
        {
            code = UsageError(usage!);
            return null;
        }

        code = 1;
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
        if (context.Report(diagnostics)) return null;
        if (selection is not null)
        {
            code = context.BindParameters(selection, []);
            if (code != 0) return null;
        }
        code = 0;
        return new Setup(file, display, launch, context, prepared, selection, title);
    }

    // The prepared processes with their programs resolved, which happens after the build; null after printing the errors of
    // a missing directory or program or an unsafe argument.
    private static List<Prepared>? Resolve(Setup setup)
    {
        var file = setup.File;
        var resolved = new List<Prepared>();
        var errors = new List<BuildFile.Diagnostic>();
        foreach (var item in setup.Prepared)
        {
            var process = item.Process;
            var working = item.Directory is null ? file.Directory : BuildGlob.Join(file.Directory, item.Directory);
            if (!Directory.Exists(working))
            {
                errors.Add(new BuildFile.Diagnostic(process.Directory!.Value.Offset, "build.noMatch", $"{process.Title}: the directory '{item.Directory}' does not exist."));
                continue;
            }
            var path = BuildCommand.Context.ResolveProgram(item.Program, working, out var problem);
            if (path is null)
            {
                errors.Add(new BuildFile.Diagnostic(process.Program.Offset, "build.programNotFound", $"{process.Title}: {problem}"));
                continue;
            }
            if (OperatingSystem.IsWindows() && System.IO.Path.GetExtension(path).ToLowerInvariant() is ".cmd" or ".bat")
                foreach (var argument in item.Arguments)
                    if (argument.IndexOfAny(['"', '&', '|', '<', '>', '^', '%']) >= 0)
                        errors.Add(new BuildFile.Diagnostic(process.Program.Offset, "build.unsafeArgument",
                            $"{process.Title}: cmd.exe reads the characters \"&|<>^% of '{argument}', which a .cmd or .bat program cannot take safely."));
            resolved.Add(item with { Path = path });
        }
        return setup.Context.Report(errors) ? null : resolved;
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
    // The events that arrive meanwhile go to deferred when it is given, else they are dropped.
    private static void Stop(List<LaunchProcess> processes, BlockingCollection<int> events, bool console, List<int>? deferred = null)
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
                deferred?.Add(signal);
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

    // A process of a watched launch: what it runs, its current run and the event that run's end posts (-1 without a run).
    private sealed class Slot(Prepared item)
    {
        internal Prepared Item { get; set; } = item;

        internal LaunchProcess? Process { get; set; }

        internal int Id { get; set; } = -1;

        // Whether the run ended by itself and was reported.
        internal bool Ended { get; set; }

        internal string Name => Item.Process.Name;
    }

    // `ges launch --watch` (specs/Build.md#watching): builds and starts the processes, then builds the steps whose inputs
    // change again and restarts the processes whose restart steps changed their output, or whose command a changed build file
    // changed. A failed build restarts nothing; a process that ends is reported and the others keep running. SIGINT and
    // SIGTERM stop every process and end the launch with 130 or 143.
    private static int Watch(Setup setup, string buildFile, Func<Setup?> reload)
    {
        var events = new BlockingCollection<int>();
        var current = setup;
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal =>
        {
            signal.Cancel = true;
            Volatile.Read(ref current).Context.Cancel();
            events.Add(InterruptEvent);
        });
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal =>
        {
            signal.Cancel = true;
            Volatile.Read(ref current).Context.Cancel();
            events.Add(TerminateEvent);
        });
        var slots = new List<Slot>();
        var runs = new List<LaunchProcess>();
        // The steps that changed their output since the last successful build, which restarts the processes they concern.
        var changed = new HashSet<string>(StringComparer.Ordinal);
        var started = false;
        // The steps of a failed build, which build again with the next change.
        var retry = new HashSet<int>();
        var watch = Begin(current);
        Round(current.Selection);
        while (!current.Context.Cancelled)
        {
            BuildCommand.Context.Write(Console.Out, BuildWatch.Waiting);
            BuildWatch.Change? change;
            while ((change = watch.Wait(events, out var @event)) is null)
            {
                if (@event is InterruptEvent or TerminateEvent) return Finish(@event);
                if (slots.Find(slot => slot.Id == @event) is not { } slot) continue;
                var ended = slot.Process!;
                slot.Ended = true;
                slot.Id = -1;
                ended.WaitForOutput(DateTime.UtcNow + Drain);
                BuildCommand.Context.Write(ended.ExitCode == 0 && ended.Signal == 0 ? Console.Out : Console.Error, $"process {ended.Name}: {Ending(ended)}.");
            }
            if (change.BuildFile)
            {
                BuildCommand.Context.Write(Console.Out, BuildWatch.Reloading(current.Display));
                var next = reload();
                if (next is null)
                {
                    BuildCommand.Context.Write(Console.Error, BuildWatch.Invalid(current.Display));
                    continue;
                }
                Volatile.Write(ref current, next);
                watch = Begin(next);
                Round(next.Selection, reloaded: true);
                continue;
            }
            BuildCommand.Context.Write(Console.Out, BuildWatch.Rebuilding(current.Context, change.Files));
            Round(current.Selection is null ? null : BuildWatch.Affected(current.File, current.Selection, [.. change.Steps, .. retry]));
        }
        var signal = InterruptEvent;
        while (events.TryTake(out var pending))
            if (pending is InterruptEvent or TerminateEvent)
            {
                signal = pending;
                break;
            }
        return Finish(signal);

        BuildWatch Begin(Setup next)
        {
            next.Context.Watching = true;
            next.Context.Changed = changed;
            return BuildWatch.For(next.Context, next.File, buildFile, next.Selection ?? []);
        }

        // Builds the steps, then starts or restarts the processes that a successful build concerns.
        void Round(List<int>? steps, bool reloaded = false)
        {
            if (steps is not null && (retry = BuildWatch.Run(current.Context, steps, current.Title)).Count > 0) return;
            if (current.Context.Cancelled) return;
            if (started && !reloaded && !slots.Exists(slot => Restarts(slot.Item))) return;
            var resolved = Resolve(current);
            if (resolved is null) return;
            Apply(resolved);
            changed.Clear();
        }

        bool Restarts(Prepared item) => item.Process.Model.Restart?.Exists(changed.Contains) == true;

        // Starts every process the first time; later restarts those whose restart steps changed or whose command changed, stops
        // those the build file no longer declares and starts those it newly declares.
        void Apply(List<Prepared> resolved)
        {
            if (!started)
            {
                started = true;
                BuildCommand.Context.Write(Console.Out, $"Launch {current.Display}, {current.Launch.Name}: {Processes(resolved.Count)}.");
                foreach (var process in current.Launch.Processes)
                {
                    if (resolved.Find(item => item.Process == process) is not { } item)
                    {
                        BuildCommand.Context.Write(Console.Out, SkipLine(process));
                        continue;
                    }
                    var slot = new Slot(item);
                    slots.Add(slot);
                    Run(slot);
                }
                return;
            }
            var next = new List<Slot>();
            var restart = new List<Slot>();
            foreach (var item in resolved)
            {
                var slot = slots.Find(candidate => candidate.Name == item.Process.Name);
                if (slot is null)
                {
                    slot = new Slot(item);
                    restart.Add(slot);
                }
                else if (!slot.Item.SameCommand(item) || Restarts(item) || slot.Process is null) restart.Add(slot);
                slot.Item = item;
                next.Add(slot);
            }
            var removed = slots.FindAll(slot => !next.Contains(slot));
            foreach (var slot in restart)
                if (slot.Process is not null) BuildCommand.Context.Write(Console.Out, $"process {slot.Name}: restarting.");
            var stopping = restart.Concat(removed).Where(slot => slot.Process is { Finished: false }).ToList();
            var deferred = new List<int>();
            if (stopping.Count > 0)
            {
                foreach (var slot in stopping) slot.Id = -1;
                Stop(stopping.ConvertAll(slot => slot.Process!), events, console: false, deferred);
            }
            foreach (var slot in removed)
                if (slot.Process is not null && !slot.Ended) BuildCommand.Context.Write(Console.Out, $"process {slot.Name}: stopped.");
            slots = next;
            foreach (var @event in deferred) events.Add(@event);
            if (deferred.Exists(@event => @event is InterruptEvent or TerminateEvent)) return;
            foreach (var slot in next)
                if (restart.Contains(slot)) Run(slot);
        }

        // Starts a slot's process after its line; a program that does not start is reported and starts again with the next
        // successful build.
        void Run(Slot slot)
        {
            var item = slot.Item;
            BuildCommand.Context.Write(Console.Out, $"{item.Process.Title}: {BuildCommand.Context.CommandLine(item.Program, item.Arguments)}");
            var environment = item.Environment.ConvertAll(entry => (entry[..entry.IndexOf('=')], entry[(entry.IndexOf('=') + 1)..]));
            var id = runs.Count;
            var directory = current.File.Directory;
            try
            {
                var process = LaunchProcess.Start(item.Process.Name, item.Path, item.Program, item.Arguments,
                    item.Directory is null ? directory : BuildGlob.Join(directory, item.Directory), environment, _ => events.Add(id));
                runs.Add(process);
                slot.Process = process;
                slot.Id = id;
                slot.Ended = false;
            }
            catch (Win32Exception exception)
            {
                current.Context.Report([new BuildFile.Diagnostic(item.Process.Program.Offset, "build.programNotFound",
                    $"{item.Process.Title}: '{item.Program}' does not start: {exception.Message}")]);
                slot.Process = null;
                slot.Id = -1;
            }
        }

        // Stops every process and ends the launch.
        int Finish(int signal)
        {
            Stop(slots.Where(slot => slot.Process is { Finished: false }).Select(slot => slot.Process!).ToList(), events, console: signal == InterruptEvent);
            foreach (var slot in slots)
                if (slot.Process is not null && !slot.Ended) BuildCommand.Context.Write(Console.Out, $"process {slot.Name}: stopped.");
            return signal == InterruptEvent ? 130 : 143;
        }
    }

    private static string Processes(int count) => count == 1 ? "1 process" : $"{count} processes";

    private static int UsageError(string message)
    {
        Console.Error.WriteLine($"error cli.usage: {message} Run 'dotnet ges launch --help' for usage.");
        return 2;
    }
}
