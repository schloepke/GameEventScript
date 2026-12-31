// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tool;

internal static class RunCommand
{
    private const string HelpText = """
Run Game Event Script programs

Usage:
  dotnet ges run [options] <source.ges> [more.ges ...] [-- <text> ...]
  dotnet ges run [options] <program.gesb> [more.gesb ...] [-- <text> ...]
  dotnet ges run --interactive [--color] [program files ...]

Execution mode:
  (default)              Finish initialization, then send Main(args) once.
  --scenario <file.ges>  Run a separate scenario instead of Main. Repeat for combined sources.
  --interactive         Open the event console instead of Main. Initial files are optional.

Compilation:
  --schema <file.gess>  Load a schema set whose handle types, external types and extension
                        namespaces every compilation imports, including scenarios, :load,
                        :reload, :edit and console input. Repeatable; patterns expand as for
                        sources. Binary programs must import matching handle types.
                        :reload reads the schema files again.
  --import '<import>'   Import what the text names instead, as 'import' does in a source,
                        for all compilations; '' imports nothing. Without --schema it names
                        the modules that GES ships, 'ges.geometry' and 'ges.host'. Repeatable.
  --open '<import>'     Let sources import only what the given texts name; '' opens nothing.
                        Without it everything is open. Repeatable; needs --schema.
  --messages <level>    Report handlers of the sources that no message reaches and sends that
                        nothing takes: 'off' not at all, 'warn' as warnings (default),
                        'error' as errors. The messages of 'run' itself are always known.
                        Only when running Main.

Main arguments (always Text, in command-line order):
  --arg <text>          Append exactly one value, even if it looks like an option.
  --args <text> ...     Append values until the next option. Negative numbers are values.
  -- <text> ...         Append everything remaining, including option-looking values.
                        No implicit parsing. Use 'parse arg' in the script if needed.

Output and execution:
  --color               Enable ANSI colors and live input highlighting (unless NO_COLOR is set).
  -v, --verbose         Trace emit, publish, and dispatch on stderr; yellow in colored interactive mode.
  -q, --quiet           Hide completion/load/unload/reload reports; console output, errors and warnings remain visible.
  --profile <report.md> Write an opcode/source-line Markdown profile (batch/scenario only).
  --seed <integer>      Signed 64-bit random seed. Omit for a fresh host seed.
  --max-messages <n>    Maximum processed messages per pump/input (default: 64).
  --max-steps <n>       Maximum execution steps per handler (default: 100000).
  -h, --help            Show this help.

Examples:
  dotnet ges run --color example.ges --args 12 'Hello' 34
  dotnet ges run first.gesb second.gesb -- 12 Hello --color
  dotnet ges run example.ges --arg hello --arg world
  dotnet ges run --interactive --color
  dotnet ges run game.ges --scenario scenario.ges --seed 42

Event console:
  :help                 Show commands, examples, and session behavior.
  :help load            Explain loading a program into the current session.
  :load "extra.gesb"    Add one source or binary file and run its initialization.
  :unload <module|ID>   Detach one loaded program.
  :unloadAll            Detach all programs; keep native console handlers.
  :reload               Re-read active programs on a fresh host. Use :help reload for details.
  :list                 List loaded programs/modules and their IDs.
  :handler              List registered script and native handlers.
  :dump <module|ID>     Show a loaded program as GESA. Use :help dump for details.
  :source <module|ID>   Show current draft or embedded sources. --color highlights source and dumps.
  :show <file>          Show a .ges, .gesa, .gesd or .gess file and mark its errors, without loading it.
  :edit [ID]            Edit scratch 0 or a loaded source program. Use :help edit for details.
  :save [ID]            Save modified drafts; :save 0 "file.ges" saves scratch.
  :quit                 End the session unless there are unsaved changes (or use EOF).
  :quit!                Discard unsaved changes and end the session.

ConsoleOut(...) writes to stdout; ConsoleErr(...) writes to stderr.
ErrorCode(code: 0..255) sets the script exit code; nothing resets it to 0.
All initial Programs load before execution. Sources compile together; binaries
load independently in input order. Sources and binaries cannot be mixed in one run.
--scenario and --interactive are mutually exclusive and accept no Main arguments.
Use './-file.ges' for a program path starting with '-'. No custom extensions,
external types or handle resolvers are registered; a program that reads handle
state fails to load. Runtime errors/limits exit with 1; usage errors with 2.
""";

    internal static int Run(string[] arguments)
    {
        if (arguments is ["--help"] or ["-h"])
        {
            Console.WriteLine(HelpText);
            return 0;
        }

        using var errorColors = new RunErrorColors();
        var inputs = new List<string>();
        var scenarios = new List<string>();
        var schemaOptions = new ToolSchemaOptions();
        var mainArguments = new List<GesValue>();
        var suppliedOptions = new HashSet<string>(StringComparer.Ordinal);
        string? profilePath = null;
        RunProfiler? profiler = null;
        long? seed = null;
        var maxMessages = GesRuntimeLimits.Default.MaxProcessedMessagesPerRun;
        var maxSteps = GesRuntimeLimits.Default.MaxExecutionSteps;
        var verbose = false;
        var quiet = false;
        var interactive = false;
        var color = false;
        var parseOptions = true;
        var argumentGroup = false;
        var mainArgumentsSpecified = false;
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (!parseOptions)
            {
                mainArguments.Add(GesValue.GesText(argument));
                continue;
            }
            if (argument == "--")
            {
                parseOptions = false;
                mainArgumentsSpecified = true;
                continue;
            }
            if (argument == "--args")
            {
                if (index + 1 == arguments.Length || IsOption(arguments[index + 1])) return UsageError("Specify at least one value after --args.");
                argumentGroup = true;
                mainArgumentsSpecified = true;
                continue;
            }
            if (argumentGroup && !IsOption(argument))
            {
                mainArguments.Add(GesValue.GesText(argument));
                continue;
            }
            argumentGroup = false;
            if (argument is "--help" or "-h")
            {
                Console.WriteLine(HelpText);
                return 0;
            }
            else if (schemaOptions.Read(arguments, ref index, out var schemaError))
            {
                if (schemaError is not null) return UsageError(schemaError);
            }
            else if (argument is "--scenario" or "--arg" or "--seed" or "--max-messages" or "--max-steps" or "--profile")
            {
                if (index + 1 == arguments.Length) return UsageError($"Specify a value after {argument}.");
                if (argument is not ("--scenario" or "--arg") && !suppliedOptions.Add(argument)) return UsageError($"Specify {argument} only once.");
                var value = arguments[++index];
                if (argument == "--profile")
                {
                    if (string.IsNullOrWhiteSpace(value) || value.StartsWith('-') || !value.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                        return UsageError("--profile requires a Markdown path ending in .md.");
                    profilePath = value;
                }
                else if (argument == "--scenario")
                {
                    if (string.IsNullOrWhiteSpace(value) || value.StartsWith('-')) return UsageError("Specify a scenario path; prefix a path starting with '-' with './'.");
                    scenarios.Add(value);
                }
                else if (argument == "--arg")
                {
                    mainArgumentsSpecified = true;
                    mainArguments.Add(GesValue.GesText(value));
                }
                else if (argument == "--seed")
                {
                    if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)) return UsageError("The seed must be a signed 64-bit integer.");
                    seed = parsed;
                }
                else
                {
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0) return UsageError($"{argument} requires a positive 32-bit integer.");
                    if (argument == "--max-messages") maxMessages = parsed;
                    else maxSteps = parsed;
                }
            }
            else if (argument == "--color") { color = true; errorColors.Enabled = Environment.GetEnvironmentVariable("NO_COLOR") is null; }
            else if (argument == "--interactive") interactive = true;
            else if (argument is "-v" or "--verbose") verbose = true;
            else if (argument is "-q" or "--quiet") quiet = true;
            else if (argument.StartsWith('-')) return UsageError($"Unknown run option '{argument}'.");
            else
            {
                if (string.IsNullOrWhiteSpace(argument)) return UsageError("Program paths must not be empty.");
                inputs.Add(argument);
            }
        }

        if (inputs.Count == 0 && !interactive) return UsageError("Specify source files or .gesb files to run.");
        if (interactive && profilePath is not null) return UsageError("--profile is available only for batch/scenario runs.");
        if (verbose && quiet) return UsageError("--verbose and --quiet cannot be combined.");
        if (interactive && scenarios.Count > 0) return UsageError("--interactive and --scenario cannot be combined.");
        if (mainArgumentsSpecified && (interactive || scenarios.Count > 0)) return UsageError("--arg, --args, and -- are available only when running Main.");

        if (schemaOptions.Error is { } missingSchema) return UsageError(missingSchema);

        if (schemaOptions.Messages is not null && (interactive || scenarios.Count > 0)) return UsageError("--messages is available only when running Main; a scenario or the console exchanges further messages.");

        var showsNote = !quiet && schemaOptions.Messages is null;
        string? activePath = null;
        try
        {
            var schemas = schemaOptions.Load(ref activePath);
            var paths = CompileSources.Expand(inputs);
            var binaryCount = paths.Count(path => string.Equals(Path.GetExtension(path), ".gesb", StringComparison.OrdinalIgnoreCase));
            if (binaryCount > 0 && binaryCount != paths.Count) return UsageError("Run accepts either source files compiled together or binary files loaded separately; inputs cannot be mixed.");
            var programs = new List<GameEventScriptProgram>();
            if (binaryCount > 0)
            {
                foreach (var path in paths)
                {
                    activePath = path;
                    programs.Add(RunProgramFiles.ReadBinary(path, schemas));
                }
            }
            else if (paths.Count > 0)
            {
                var judges = !interactive && scenarios.Count == 0;
                programs.Add(RunProgramFiles.Compile(paths, schemas, ref activePath, judges ? schemaOptions.Messages ?? GesMessageStrictness.Warn : GesMessageStrictness.Off, printsWarnings: judges, showsNote));
            }

            IReadOnlyList<string> scenarioPaths = scenarios.Count == 0 ? [] : CompileSources.Expand(scenarios);
            var scenario = scenarioPaths.Count == 0 ? null : RunProgramFiles.Compile(scenarioPaths, schemas, ref activePath);
            if (profilePath is not null)
            {
                profilePath = Path.GetFullPath(profilePath);
                if (paths.Concat(scenarioPaths).Any(path => string.Equals(Path.GetFullPath(path), profilePath, StringComparison.OrdinalIgnoreCase)))
                    return UsageError("The profile output must not replace an input file.");
                profiler = new RunProfiler();
            }
            try
            {
                color = color && !PrettyPrompt.PromptConfiguration.HasUserOptedOutFromColor;
                var session = new RunSession(
                    seed,
                    new GesRuntimeLimits { MaxProcessedMessagesPerRun = maxMessages, MaxExecutionSteps = maxSteps },
                    verbose,
                    color,
                    interactive,
                    workspace: new RunWorkspace { SchemaOptions = schemaOptions, Schemas = schemas },
                    profiler: profiler);
                for (var index = 0; index < programs.Count; index++) session.Inventory.Load(programs[index], binaryCount > 0 ? [paths[index]] : paths);
                if (scenario is not null) session.Inventory.Load(scenario, scenarioPaths);
                var runMain = scenario is null && !interactive;
                if (runMain && !programs.Any(HasMainHandler))
                {
                    Console.Error.WriteLine("error cli.missingMain: No handler matches Main(args). Add 'on Main(args)', use --scenario, or use --interactive.");
                    return 1;
                }
                if (!session.Pump()) return 1;
                if (runMain)
                {
                    var message = GameEventScriptMessage.Create("Main", [new GesMessageArgument("args", GesValue.GesList(mainArguments.ToArray()))]);
                    if (!session.Host.Receive(message))
                    {
                        Console.Error.WriteLine("error cli.mainRejected: The host rejected Main(args).");
                        return 1;
                    }
                    if (!session.Pump()) return 1;
                }
                else if (interactive)
                {
                    activePath = "<stdin>";
                    if (!RunConsole.Run(session, color, quiet)) return 1;
                }
                if (!quiet) session.WriteSummary();
                if (profiler is not null) profiler.Outcome = $"Completed (script exit code {session.Observer.ScriptExitCode})";
                return session.Observer.ScriptExitCode;
            }
            finally
            {
                if (profiler is not null) profiler.Write(profilePath!);
            }
        }
        catch (GesCompileException exception)
        {
            foreach (var diagnostic in exception.Diagnostics) RunObserver.WriteDiagnostic(diagnostic, "compile");
            if (showsNote) CompileReport.WriteNote(exception.Diagnostics);
            return 1;
        }
        catch (GesProgramFormatException exception)
        {
            RunObserver.WriteDiagnostic(exception.Diagnostic, activePath ?? "decode");
            if (exception.ByteOffset is { } offset) Console.Error.WriteLine($"  byteOffset={offset}");
            if (exception.SectionType is { } section) Console.Error.WriteLine($"  sectionType=0x{section:X4}");
            if (exception.EntryIndex is { } entry) Console.Error.WriteLine($"  entryIndex={entry}");
            return 1;
        }
        catch (GesDynamicLinkException exception)
        {
            foreach (var diagnostic in exception.Diagnostics) RunObserver.WriteDiagnostic(diagnostic, "link");
            return 1;
        }
        catch (GesSchemaException exception)
        {
            ToolSchemas.Report(exception);
            return 1;
        }
        catch (DecoderFallbackException exception)
        {
            Console.Error.WriteLine($"{activePath}: error cli.invalidEncoding: {exception.Message}");
            return 1;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error cli.io: {exception.Message}");
            return 1;
        }
        catch (ArgumentException exception)
        {
            return UsageError(exception.Message);
        }
    }

    // Treat a leading minus followed by a digit (or .digit) as a value in --args,
    // without converting it. Unknown option spellings must still produce usage errors.
    private static bool IsOption(string text)
        => text.Length > 1 && text[0] == '-' && !char.IsAsciiDigit(text[1]) && !(text.Length > 2 && text[1] == '.' && char.IsAsciiDigit(text[2]));

    private static bool HasMainHandler(GameEventScriptProgram program)
    {
        foreach (var binding in program.Bindings.Entries)
        {
            if (binding.RequiredTags.Count > 0 || binding.RequiredTagAlternatives.Count > 0 || program.StringConstants.Resolve(binding.Name) != "Main") continue;
            if (binding.Kind == GesBinaryBindKind.MessageNameHandler) return true;
            if (binding.Kind == GesBinaryBindKind.MessageHandler && binding.ArgumentNames.Count == 1 && program.StringConstants.Resolve(binding.ArgumentNames[0]) == "args") return true;
        }
        return false;
    }

    private static int UsageError(string message)
    {
        Console.Error.WriteLine($"error cli.usage: {message} Run 'dotnet ges run --help' for usage.");
        return 2;
    }
}
