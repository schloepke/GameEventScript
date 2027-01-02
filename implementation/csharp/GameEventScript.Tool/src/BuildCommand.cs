// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// `build`: reads and checks a build file (specs/Build.md#running-a-build), selects its targets or steps with everything
// they depend on, orders them, and runs each CLI step in process through the command it names, each run step's program
// each copy and each check of headers; `--plan` prints those commands instead, `--check` compares what the steps would write with the files.
internal static class BuildCommand
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private const string HelpText = """
Usage:
  dotnet ges build [<build.gesd>] [<target|step> ...] [--check | --plan | --watch] [--keep-going] [--force]
                   [--param [<set>.]<name>=<literal> ...] [--set <name>=<value> ...]

Options:
  --check             Write nothing: compare what each step would write with its files and run the
                      checks; outdated files fail the build. Implies --keep-going.
  --plan              Print the commands that the steps run, one 'ges' line each, without running them.
  --keep-going        After a failed step, go on with the steps that do not depend on it.
  --force             Run every selected step, also those that are up to date.
  --watch             After the build, watch the steps' input files and the build file, and build
                      the steps whose inputs change, with the steps that depend on them, again.
  --param <n>=<v>     Bind the parameter n of every selected set whose sources declare it to the literal v;
                      <set>.<n>=<v> binds it in that set only. Repeatable.
  --set <n>=<v>       Give the variable n the text v, over its environment variable, build.local.gesd
                      and its defaults. Repeatable.
  -h, --help          Show this help.

The build file is the argument ending in .gesd, otherwise build.gesd in the current directory.
Its document check runs first, then the build validation; every error of either stops the
build before a step runs. Without a target or step, the target default is built, or every
step if there is none. A name is looked up as a target first, then as a step; the build
selects its steps and everything they depend on, and runs them in dependency order, ties in
file order. Paths in the file are relative to it; the CLI prints them relative to the current
directory. A run step starts its program without a shell and prefixes each line of its output
with the step's name; under --check it is skipped unless it says checks: true. A copy step
writes the files whose bytes or permissions differ. A headers step checks that files hold the
lines of a header; with tracked: true it asks git which files it tracks. Texts name variables as
{name}; a variable without a value fails only the steps that run and use it. A step whose arguments, input files
and outputs are unchanged since its last successful run prints 'up to date' instead of running;
.ges-build/state.json beside the build file keeps its key, and a run step without inputs always
runs. Ctrl-C stops the running program and exits with 130. With --watch the CLI checks the
inputs every 250 ms and rebuilds 200 ms after the last change; a failed build keeps watching,
and a changed build file is read again, an invalid one leaving the previous in use.
""";

    private enum Outcome
    {
        Done,
        Outdated,
        Failed
    }

    // One command a step runs: its arguments without `ges`, and for a step that writes one file, that file (relative to the
    // build file) and whether the command prints it (`-o` or `>` in the plan) or writes it to a path it is given with `-o`.
    private sealed class Invocation(List<string> arguments, string? output = null, bool printed = false, bool redirect = false)
    {
        internal List<string> Arguments { get; } = arguments;

        internal string? Output { get; } = output;

        internal bool Printed { get; } = printed;

        // Whether the plan writes the printed output with `>` because the command has no `-o`.
        internal bool Redirect { get; } = redirect;
    }

    internal static int Run(string[] arguments)
    {
        if (arguments is ["--help"] or ["-h"])
        {
            Console.WriteLine(HelpText);
            return 0;
        }

        string? path = null;
        var names = new List<string>();
        var check = false;
        var plan = false;
        var keepGoing = false;
        var force = false;
        var watch = false;
        var parameters = new List<string>();
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (argument is "--help" or "-h")
            {
                Console.WriteLine(HelpText);
                return 0;
            }
            if (argument == "--check") check = true;
            else if (argument == "--plan") plan = true;
            else if (argument == "--keep-going") keepGoing = true;
            else if (argument == "--force") force = true;
            else if (argument == "--watch") watch = true;
            else if (argument == "--param")
            {
                if (index + 1 == arguments.Length) return UsageError("Specify name=literal after --param.");
                var parameter = arguments[++index];
                if (parameter.IndexOf('=') <= 0) return UsageError("A parameter is written [set.]name=literal.");
                parameters.Add(parameter);
            }
            else if (argument == "--set")
            {
                if (index + 1 == arguments.Length) return UsageError("Specify name=value after --set.");
                var variable = arguments[++index];
                var separator = variable.IndexOf('=');
                if (separator <= 0) return UsageError("A variable is written name=value.");
                variables[variable[..separator]] = variable[(separator + 1)..];
            }
            else if (argument.StartsWith('-')) return UsageError($"Unknown build option '{argument}'.");
            else if (argument.EndsWith(".gesd", StringComparison.Ordinal))
            {
                if (path is not null) return UsageError("Specify one build file.");
                path = argument;
            }
            else if (string.IsNullOrWhiteSpace(argument)) return UsageError("Target and step names must not be empty.");
            else if (!names.Contains(argument)) names.Add(argument);
        }
        if (check && plan) return UsageError("--check runs the steps and --plan prints them; give one of them.");
        if (watch && (check || plan)) return UsageError("--watch builds again when files change; it does not go with --check or --plan.");

        var current = Directory.GetCurrentDirectory();
        var loaded = Load(path, names, parameters, variables, current, check, plan, keepGoing, force, out var code);
        if (loaded is null) return code;
        if (watch) return BuildWatch.Build(loaded, path ?? "build.gesd", () => Load(path, names, parameters, variables, current, false, false, keepGoing, force, out _));
        return plan ? loaded.Context.Plan(loaded.Selection) : loaded.Context.Build(loaded.Selection, loaded.Title);
    }

    // A build file ready to run: its context, the selected steps in build order and the title of the header.
    internal sealed record Loaded(BuildFile File, string Display, Context Context, List<int> Selection, string Title);

    // Reads the build file, selects the named targets and steps and binds the parameters of their sets; null with the exit
    // code after printing the errors.
    private static Loaded? Load(string? path, List<string> names, List<string> parameters, Dictionary<string, string> variables, string current,
        bool check, bool plan, bool keepGoing, bool force, out int code)
    {
        var file = Open(path, variables, current, out var display, out code);
        if (file is null) return null;
        var context = new Context(file, display, file.Directory, current, check, keepGoing || check, force);
        var selection = Select(file, names, out var title, out var unknown);
        if (unknown is not null)
        {
            Console.Error.WriteLine($"error build.unknownTarget: {display} declares no target or step '{unknown}'.");
            code = 2;
            return null;
        }
        code = 1;
        if (context.Report(MissingVariables(file, selection, check && !plan))) return null;
        code = context.BindParameters(selection, parameters);
        return code == 0 ? new Loaded(file, display, context, selection, title) : null;
    }

    // Reads and checks a build file as `ges build` and `ges launch` do (specs/Build.md#running-a-build): the document check,
    // build.local.gesd with the variables, and the build validation, whose errors it reports; a --set for no declared variable
    // exits with 2. Null with the exit code when the file cannot run.
    internal static BuildFile? Open(string? path, Dictionary<string, string> variables, string current, out string display, out int code)
    {
        code = 1;
        var fullPath = Path.GetFullPath(path ?? "build.gesd");
        display = BuildGlob.Relative(current, fullPath);
        string text;
        try
        {
            if (!File.Exists(fullPath))
            {
                Console.Error.WriteLine($"{display}: error build.notFound: The build file does not exist.");
                return null;
            }
            text = StrictUtf8.GetString(File.ReadAllBytes(fullPath));
        }
        catch (DecoderFallbackException exception)
        {
            Console.Error.WriteLine($"{display}: error cli.invalidEncoding: {exception.Message}");
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error cli.io: {exception.Message}");
            return null;
        }

        if (!CheckDocument(display, text)) return null;
        var directory = Path.GetDirectoryName(fullPath)!;
        var local = BuildLocal.Read(directory, current);
        if (local is null) return null;
        var file = BuildFile.Read(text, directory, new BuildFile.VariableSources(variables, local.Values, Environment.GetEnvironmentVariable));
        var invalid = new Context(file, display, directory, current, false, false).Report(file.Diagnostics);
        if (local.Report(file) || invalid) return null;
        foreach (var name in variables.Keys)
            if (file.FindVariable(name) is null || BuildFile.BuiltinVariables.Contains(name))
            {
                Console.Error.WriteLine($"error build.unknownVariable: {display} declares no variable '{name}'.");
                code = 2;
                return null;
            }
        return file;
    }

    // The variables without a value that the steps to run use (specs/Build.md#variables): a step skipped on this system or, under
    // --check, a run step without checks runs nothing.
    internal static List<BuildFile.Diagnostic> MissingVariables(BuildFile file, List<int> selection, bool check)
    {
        var diagnostics = new List<BuildFile.Diagnostic>();
        foreach (var index in selection)
        {
            var step = file.Steps[index];
            if (!step.RunsHere || (check && step.Model is GesBuild_Step.GesBuild_Run { Value.Checks: false })) continue;
            var missing = new List<BuildFile.Missing>(step.Missing);
            if (step.Set is not null)
                foreach (var set in file.SetChain(step.Set)) missing.AddRange(set.Missing);
            AddMissing(file, missing, diagnostics);
        }
        return diagnostics;
    }

    // Adds build.missingVariable for each variable without a value, once per position.
    internal static void AddMissing(BuildFile file, List<BuildFile.Missing> missing, List<BuildFile.Diagnostic> diagnostics)
    {
        foreach (var (name, offset) in missing)
        {
            if (diagnostics.Exists(diagnostic => diagnostic.Offset == offset)) continue;
            var environment = file.FindVariable(name)?.Environment is { } variable ? $"set {variable}, " : "";
            diagnostics.Add(new BuildFile.Diagnostic(offset, "build.missingVariable", $"'{name}' has no value on {BuildFile.System}; {environment}add it to build.local.gesd or pass --set {name}=…."));
        }
    }

    // Checks the build file against the built-in schema and reports the first error as `document check` does.
    private static bool CheckDocument(string display, string text)
    {
        var header = ToolDocumentSchemas.Header(text);
        if (header.Kind == GesDocumentSchemaSyntax.Type && header.Name == "GesBuild") return ToolDocumentSchemas.Builtin.Check(display, text, header, GesDocumentLimits.Default);
        try
        {
            GesBuild.FromDocument(text);
            return true;
        }
        catch (GesDocumentException exception)
        {
            Console.Error.WriteLine($"{display}({exception.Line},{exception.Column}): error {exception.Code}: {exception.Message}");
            return false;
        }
    }

    // The selected steps in build order: the named targets and steps, or the target default, or every step, with all they
    // depend on. Unknown is the first name that is neither a target nor a step.
    internal static List<int> Select(BuildFile file, List<string> names, out string title, out string? unknown)
    {
        unknown = null;
        var chosen = new SortedSet<int>();
        var parts = new List<string>();
        if (names.Count == 0)
        {
            if (file.FindTarget("default") is { } target)
            {
                AddTarget(target, []);
                parts.Add("target default");
            }
            else
            {
                foreach (var step in file.Steps) chosen.Add(step.Index);
                parts.Add("all steps");
            }
        }
        foreach (var name in names)
        {
            if (file.FindTarget(name) is { } target)
            {
                AddTarget(target, []);
                parts.Add("target " + name);
            }
            else if (file.FindStep(name) is { } step)
            {
                chosen.Add(step.Index);
                parts.Add("step " + name);
            }
            else
            {
                unknown = name;
                break;
            }
        }
        title = string.Join(", ", parts);

        var pending = new Stack<int>(chosen);
        while (pending.Count > 0)
            foreach (var edge in file.Steps[pending.Pop()].Dependencies)
                if (chosen.Add(edge.Step)) pending.Push(edge.Step);

        // Kahn's algorithm, always taking the earliest ready step in file order.
        var order = new List<int>();
        var done = new HashSet<int>();
        while (order.Count < chosen.Count)
        {
            var next = chosen.First(index => !done.Contains(index) && file.Steps[index].Dependencies.TrueForAll(edge => done.Contains(edge.Step)));
            order.Add(next);
            done.Add(next);
        }
        return order;

        void AddTarget(BuildFile.Target target, HashSet<string> visited)
        {
            if (!visited.Add(target.Name)) return;
            foreach (var (include, _) in target.Includes)
                if (file.FindTarget(include) is { } included) AddTarget(included, visited);
            foreach (var (member, _) in target.Members)
                if (file.FindStep(member) is { } step) chosen.Add(step.Index);
        }
    }

    private static int UsageError(string message)
    {
        Console.Error.WriteLine($"error cli.usage: {message} Run 'dotnet ges build --help' for usage.");
        return 2;
    }

    // One run of `ges build`: the file, where it lives and prints, the options and the parameter values of the sets.
    internal sealed class Context(BuildFile file, string display, string directory, string current, bool check, bool keepGoing, bool force = false)
    {
        // The directory that shown paths are relative to: the current one, and the build file's while a key is computed, so
        // that a key does not depend on where the build runs.
        private readonly string _current = current;
        private string _from = current;

        // The values of each set's parameters by name, as literals: the set's own over those of the sets it builds on, under
        // the values of --param.
        private readonly Dictionary<string, SortedDictionary<string, string>> _parameters = new(StringComparer.Ordinal);

        // Guards the running program and the temporary folder against the interrupt handler, and keeps output lines whole.
        private readonly object _gate = new();

        // Keeps the lines of programs and the CLI whole when threads write them.
        private static readonly object ConsoleGate = new();
        private string? _temporary;

        // Whether a command of the running step succeeded with diagnostics on stderr: its warnings.
        private bool _printedWarnings;

        // Whether a step whose level nobody chose had a finding about its messages.
        private bool _judgedMessages;

        // The files that git tracks below the build file's directory for the step being built, null when git gives none, and
        // whether git was asked.
        private List<string>? _tracked;
        private bool _askedGit;

        // Whether a headers step checked every matching file because git gave no list.
        private bool _missedGit;

        // The lines about schema sources that the build has printed, which a later step with the same schemas does not repeat.
        private readonly HashSet<string> _schemaErrors = new(StringComparer.Ordinal);
        private Process? _program;
        private volatile bool _cancelled;

        // Under --watch the watch handles the signals and cancels the build instead of the build exiting with 130.
        internal bool Watching { get; set; }

        // Whether Cancel stopped the build.
        internal bool Cancelled => _cancelled;

        // When set, each build adds the names of the steps that ran and changed their output files (specs/Build.md#watching).
        internal HashSet<string>? Changed { get; set; }

        // Stops the build from a signal handler of the watch: the running program ends with everything it started, and no
        // further step runs.
        internal void Cancel()
        {
            lock (_gate)
            {
                _cancelled = true;
                try
                {
                    _program?.Kill(entireProcessTree: true);
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    // The program has ended already.
                }
            }
        }

        // Ctrl-C: stops the running program with everything it started, removes the temporary folder and exits with 130. It waits
        // for the killed program, so that it has ended when the CLI exits.
        private void Interrupt(PosixSignalContext context)
        {
            context.Cancel = true;
            lock (_gate)
            {
                try
                {
                    _program?.Kill(entireProcessTree: true);
                    _program?.WaitForExit(5000);
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    // The program has ended already.
                }
                RemoveTemporary();
                Console.Out.Flush();
                Environment.Exit(130);
            }
        }

        private void RemoveTemporary()
        {
            try
            {
                if (_temporary is not null && Directory.Exists(_temporary)) Directory.Delete(_temporary, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A folder that cannot be removed stays in the temporary directory.
            }
        }

        // Prints diagnostics in file order as `path(line,column): error code: message`; whether there were any.
        internal bool Report(List<BuildFile.Diagnostic> diagnostics)
        {
            foreach (var diagnostic in diagnostics.OrderBy(diagnostic => diagnostic.Offset)) Console.Error.WriteLine(Format(diagnostic));
            return diagnostics.Count > 0;
        }

        internal string Format(BuildFile.Diagnostic diagnostic)
        {
            var (line, column) = file.Location(diagnostic.Offset);
            return $"{display}({line},{column}): error {diagnostic.Code}: {diagnostic.Message}";
        }

        // A path relative to the build file as the commands and reports see it: relative to the current directory, with
        // `./` before a name that starts with `-`.
        internal string Show(string relative)
        {
            var shown = BuildGlob.Relative(_from, BuildGlob.Join(directory, relative));
            return shown.StartsWith('-') ? "./" + shown : shown;
        }

        // Types the parameters of the sets that the steps to run use (specs/Build.md#parameters): each must be declared by a
        // source of the set with the kind and unit of its literal. File values are reported at their position with exit code
        // 1, --param values with exit code 2.
        internal int BindParameters(List<int> selection, List<string> parameters)
        {
            var used = new List<string>();
            foreach (var index in selection)
                if (file.Steps[index] is { RunsHere: true, Set: { } set } && !used.Contains(set)) used.Add(set);
            var declared = new Dictionary<string, Dictionary<string, (GesSchemaTypeSyntax Type, string Source)>?>(StringComparer.Ordinal);
            var diagnostics = new List<BuildFile.Diagnostic>();
            foreach (var name in used)
            {
                declared[name] = Declarations(name);
                var values = new SortedDictionary<string, string>(GesText.ScalarComparer);
                foreach (var set in file.SetChain(name))
                    foreach (var (parameter, literal, kind, offset) in set.Parameters)
                    {
                        if (declared[name] is { } declarations)
                        {
                            if (!declarations.TryGetValue(parameter, out var declaration))
                            {
                                diagnostics.Add(new BuildFile.Diagnostic(offset, "build.unknownParameter", $"No source of the set {name} declares the parameter '{parameter}'."));
                                continue;
                            }
                            if (TypeError(parameter, literal, kind, declaration) is { } message)
                            {
                                diagnostics.Add(new BuildFile.Diagnostic(offset, "build.parameterType", message));
                                continue;
                            }
                        }
                        if (literal is not null) values[parameter] = literal;
                    }
                _parameters[name] = values;
            }
            if (Report(diagnostics.DistinctBy(diagnostic => diagnostic.Offset).ToList())) return 1;

            foreach (var parameter in parameters)
            {
                var separator = parameter.IndexOf('=');
                var name = parameter[..separator];
                var literal = parameter[(separator + 1)..];
                string? only = null;
                var dot = name.IndexOf('.');
                if (dot >= 0)
                {
                    only = name[..dot];
                    name = name[(dot + 1)..];
                    if (file.FindSet(only) is null)
                    {
                        Console.Error.WriteLine($"error build.unknownParameter: {display} declares no set '{only}'.");
                        return 2;
                    }
                }
                var bound = false;
                foreach (var set in used)
                {
                    if (only is not null && set != only) continue;
                    if (declared[set] is { } declarations)
                    {
                        if (!declarations.TryGetValue(name, out var declaration)) continue;
                        if (TypeError(name, literal, "no literal", declaration) is { } message)
                        {
                            Console.Error.WriteLine($"error build.parameterType: {message}");
                            return 2;
                        }
                    }
                    _parameters[set][name] = literal;
                    bound = true;
                }
                if (!bound)
                {
                    Console.Error.WriteLine(only is null
                        ? $"error build.unknownParameter: No set of the selected steps declares the parameter '{name}'."
                        : $"error build.unknownParameter: The set {only} is not used by the selected steps or declares no parameter '{name}'.");
                    return 2;
                }
            }
            return 0;
        }

        // The parameters that the sources of a set declare, with their kind and source; null when a source is missing or
        // unreadable, so that its step reports that when it runs.
        private Dictionary<string, (GesSchemaTypeSyntax Type, string Source)>? Declarations(string set)
        {
            var declarations = new Dictionary<string, (GesSchemaTypeSyntax, string)>(StringComparer.Ordinal);
            var (files, errors) = Expand(file.SetInputs(set), []);
            if (errors.Count > 0) return null;
            try
            {
                foreach (var source in files)
                {
                    var syntax = GesSchemaSourceReader.Read(StrictUtf8.GetString(File.ReadAllBytes(BuildGlob.Join(directory, source.Path))));
                    if (syntax.Errors.Length > 0) return null;
                    foreach (var declaration in syntax.Declarations)
                        if (declaration.Kind == GesSchemaDeclarationKind.Parameter && declaration.Type is { } type) declarations.TryAdd(declaration.Name, (type, Show(source.Path)));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return null;
            }
            return declarations;
        }

        // Why a value does not fit a declared parameter, or null: it must be a literal of the declared kind and unit.
        internal static string? TypeError(string name, string? literal, string kind, (GesSchemaTypeSyntax Type, string Source) declaration)
        {
            var declared = declaration.Type.Kind switch
            {
                GesSchemaTypeKind.Percentage => ":Percentage",
                GesSchemaTypeKind.Quantity => $":Quantity({declaration.Type.Unit.ToSuffix()})",
                _ => ":Number"
            };
            var read = literal is null ? null : GesSchemaLiterals.Read(literal, 0, literal.Length);
            if (read is not { } value) return $"'{name}' is declared {declared} in {declaration.Source}; this is {(literal is null ? kind : "no literal")}.";
            var percentage = declaration.Type.Kind == GesSchemaTypeKind.Percentage;
            if (value.Unit == declaration.Type.Unit && value.IsPercent == percentage) return null;
            var actual = value.IsPercent ? "a Percentage" : value.Unit == GesQuantityUnit.UnitNone ? "a Number" : $"a :Quantity({value.Unit.ToSuffix()})";
            return $"'{name}' is declared {declared} in {declaration.Source}; this is {actual}.";
        }

        // The files of entries below the build file's directory, less the excluded ones, each once in entry order with the
        // literal directory of the pattern that matched it; an entry that matches nothing is build.noMatch unless optional.
        // A plan keeps an entry that matches nothing yet as written, since an earlier step may write the file.
        private (List<BuildGlob.Match> Files, List<BuildFile.Diagnostic> Errors) Expand(List<BuildFile.Input> inputs, List<string> exclude, bool plan = false)
        {
            var files = new List<BuildGlob.Match>();
            var errors = new List<BuildFile.Diagnostic>();
            foreach (var input in inputs)
            {
                var matches = BuildGlob.Expand(directory, input.Pattern);
                if (matches.Count == 0 && !input.Optional && plan) matches.Add(BuildGlob.Normalize(input.Pattern));
                else if (matches.Count == 0 && !input.Optional)
                    errors.Add(new BuildFile.Diagnostic(input.Offset, "build.noMatch", $"'{input.Pattern}' matches no file; write [optional: '{input.Pattern}'] if it may be missing."));
                var literalBase = BuildGlob.LiteralBase(input.Pattern);
                foreach (var match in matches)
                    if (!files.Exists(file => file.Path == match) && !exclude.Exists(pattern => BuildGlob.Matches(pattern, match))) files.Add(new BuildGlob.Match(match, literalBase));
            }
            return (files, errors);
        }

        // Prints each step as the `ges` commands it runs.
        internal int Plan(List<int> selection)
        {
            foreach (var index in selection)
            {
                var step = file.Steps[index];
                if (!step.RunsHere)
                {
                    Console.WriteLine(SkipLine(step));
                    continue;
                }
                if (step.Model is GesBuild_Step.GesBuild_Run)
                {
                    Console.WriteLine(PlanRun(step));
                    continue;
                }
                if (step.Model is GesBuild_Step.GesBuild_Copy { Value: var copy })
                {
                    Console.WriteLine(PlanCopy(step, copy));
                    continue;
                }
                if (step.Model is GesBuild_Step.GesBuild_Headers { Value: var headers })
                {
                    Console.WriteLine(PlanHeaders(step, headers));
                    continue;
                }
                var invocations = Invocations(step, plan: true, out _, out _, out _);
                foreach (var invocation in invocations)
                {
                    var line = "ges " + string.Join(' ', invocation.Arguments.Select(Quote));
                    if (invocation.Output is not null) line += (invocation.Redirect ? " > " : " -o ") + Quote(Show(invocation.Output));
                    Console.WriteLine(line);
                }
            }
            return 0;
        }

        internal static string SkipLine(BuildFile.Step step) => $"skip {step.Title}: only on {BuildFile.Join(step.Systems!)}.";

        // A run step as a shell runs it: its environment entries before the program, in a subshell that changes into its
        // directory when that is not the current one.
        private string PlanRun(BuildFile.Step step)
            => ShellLine(step.Environment.ConvertAll(entry => entry.Value), step.Program.Value, step.Arguments.ConvertAll(argument => argument.Value), step.WorkingDirectory);

        // A program as a shell runs it: environment entries before the program and its arguments, in a subshell that changes
        // into its working directory (relative to the build file) when that is not the current one.
        internal string ShellLine(List<string> environment, string program, List<string> arguments, string? workingDirectory)
        {
            var words = new List<string>();
            foreach (var entry in environment)
            {
                var separator = entry.IndexOf('=');
                words.Add(entry[..separator] + "=" + Quote(entry[(separator + 1)..]));
            }
            words.Add(CommandLine(program, arguments));
            var line = string.Join(' ', words);
            var shown = Show(workingDirectory ?? ".");
            return shown == "." ? line : $"(cd {Quote(shown)} && {line})";
        }

        // The program and its arguments as a POSIX shell reads them.
        internal static string CommandLine(string program, List<string> arguments)
            => string.Join(' ', arguments.Select(Quote).Prepend(Quote(program)));

        private static string CommandLine(BuildFile.Step step) => CommandLine(step.Program.Value, step.Arguments.ConvertAll(argument => argument.Value));

        // A copy step: its files, less the excluded ones, below their base into its folder, which it cleans.
        private string PlanCopy(BuildFile.Step step, GesBuild_Copy copy)
        {
            var line = new StringBuilder($"{step.Title}: ");
            line.Append(string.Join(' ', step.Files.Select(input => Quote(Show(BuildGlob.Normalize(input.Pattern))))));
            if (step.Exclude.Count > 0) line.Append(" except ").Append(string.Join(' ', step.Exclude.Select(pattern => Quote(Show(BuildGlob.Normalize(pattern))))));
            if (step.Base is not null) line.Append(" below ").Append(Quote(Show(step.Base)));
            line.Append(" into ").Append(Quote(Show(step.FolderPath!)));
            if (copy.Clean) line.Append(", cleaning it");
            return line.Append('.').ToString();
        }

        // A headers step: the lines it looks for, in how many lines of which files.
        private string PlanHeaders(BuildFile.Step step, GesBuild_Headers headers)
        {
            var line = new StringBuilder($"{step.Title}: ");
            line.Append(string.Join(' ', step.Lines.Select(text => Quote(text.Value)))).Append(" in ").Append(FirstLines(headers.Within)).Append(" of ");
            line.Append(string.Join(' ', step.Files.Select(input => Quote(Show(BuildGlob.Normalize(input.Pattern))))));
            if (step.Exclude.Count > 0) line.Append(" except ").Append(string.Join(' ', step.Exclude.Select(pattern => Quote(Show(BuildGlob.Normalize(pattern))))));
            if (headers.Tracked) line.Append(", tracked by git");
            return line.Append('.').ToString();
        }

        // An argument as a POSIX shell reads it: bare when it holds only safe characters, else in single quotes.
        internal static string Quote(string argument)
        {
            if (argument.Length > 0 && argument.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or '.' or '/' or ':' or '=' or '@' or '%' or '+' or ','))
                return argument;
            return "'" + argument.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
        }

        // Runs the selected steps in order and prints a line per step and the summary. Outside --check, a step whose key the
        // state records is up to date unless --force is given; each step that runs records its key or, when it fails, printed
        // warnings or has none, forgets it, so that warnings return with every build until they are repaired.
        internal int Build(List<int> selection, string title)
        {
            var stopwatch = Stopwatch.StartNew();
            Console.WriteLine($"{(check ? "Check" : "Build")} {display}, {title}: {Count(selection.Count, "step")}.");
            var state = check ? null : BuildState.Read(directory, _current, file.Steps.Select(step => step.Name));
            var outcomes = new Dictionary<int, Outcome>();
            var failed = new List<string>();
            var outdated = new List<string>();
            var skipped = 0;
            var done = 0;
            var upToDate = 0;
            var stopped = false;
            _schemaErrors.Clear();
            _missedGit = false;
            using var interrupt = Watching ? null : PosixSignalRegistration.Create(PosixSignal.SIGINT, Interrupt);
            try
            {
                foreach (var index in selection)
                {
                    if (_cancelled) break;
                    var step = file.Steps[index];
                    if (stopped || step.Dependencies.Exists(edge => outcomes.TryGetValue(edge.Step, out var outcome) && outcome == Outcome.Failed))
                    {
                        outcomes[index] = Outcome.Failed;
                        continue;
                    }
                    if (!step.RunsHere || (check && step.Model is GesBuild_Step.GesBuild_Run { Value.Checks: false }))
                    {
                        Console.WriteLine(step.RunsHere ? $"skip {step.Title}: not run with --check." : SkipLine(step));
                        outcomes[index] = Outcome.Done;
                        skipped++;
                        continue;
                    }
                    _askedGit = false;
                    // The key's inputs as they are before the step runs, so that an input changed while it runs runs it again.
                    var start = state is null ? null : KeyStart(step);
                    if (state is not null && !force && state.IsCurrent(step.Name, KeyEnd(start)))
                    {
                        Console.WriteLine($"{step.Title}: up to date.");
                        outcomes[index] = Outcome.Done;
                        upToDate++;
                        continue;
                    }
                    var before = Changed is null ? null : OutputPrint(step);
                    _printedWarnings = false;
                    var outcome = step.Model switch
                    {
                        GesBuild_Step.GesBuild_Run => RunProgram(step),
                        GesBuild_Step.GesBuild_Copy { Value: var copy } => Copy(step, copy),
                        GesBuild_Step.GesBuild_Headers { Value: var headers } => CheckHeaders(step, headers),
                        _ => RunStep(step)
                    };
                    outcomes[index] = outcome;
                    if (Changed is not null && outcome == Outcome.Done && WroteChanges(step, before)) Changed.Add(step.Name);
                    state?.Record(step.Name, outcome == Outcome.Done && !_printedWarnings ? KeyEnd(start) : null);
                    if (outcome == Outcome.Done) done++;
                    else if (outcome == Outcome.Outdated) outdated.Add(step.Title);
                    else
                    {
                        failed.Add(step.Title);
                        if (!keepGoing) stopped = true;
                    }
                }
            }
            finally
            {
                lock (_gate) RemoveTemporary();
            }
            if (_cancelled) return 130;
            if (_judgedMessages) Console.Error.WriteLine("note: Messages are checked against what schemas declare and imports bring. 'messages: #off' in a step or in defaults turns that off.");
            if (_missedGit) Console.Error.WriteLine("note: 'tracked: true' needs git and a repository; without them every matching file is checked.");
            var notRun = selection.Count - done - upToDate - skipped - failed.Count - outdated.Count;
            if (failed.Count == 0 && outdated.Count == 0)
            {
                var seconds = stopwatch.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                Console.WriteLine($"{(check ? "Checked" : "Built")} {title}: {Count(done, "step")} done{(upToDate > 0 ? $", {upToDate} up to date" : "")}{(skipped > 0 ? $", {skipped} skipped" : "")} ({seconds} s).");
                return 0;
            }
            var parts = new List<string>();
            if (outdated.Count > 0) parts.Add($"{Count(outdated.Count, "step")} outdated ({string.Join(", ", outdated)})");
            if (failed.Count > 0) parts.Add($"{Count(failed.Count, "step")} failed ({string.Join(", ", failed)})");
            if (notRun > 0) parts.Add($"{Count(notRun, "step")} not run");
            Console.Error.WriteLine($"{display}: error build.stepFailed: {(check ? "Check" : "Build")} failed: {string.Join(", ", parts)}.");
            return 1;
        }

        internal static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

        // Whether a step that ran changed its output files: a run step without outputs always counts as changed, a step that
        // writes nothing never.
        private bool WroteChanges(BuildFile.Step step, string? before)
        {
            if (step.Model is GesBuild_Step.GesBuild_Run && step.OutputPatterns.Count == 0) return true;
            var after = OutputPrint(step);
            return before is null || after is null || before != after;
        }

        // A digest of the files a step writes: its output, every file below its folder and the entries of a run step's outputs;
        // null when a file cannot be read.
        private string? OutputPrint(BuildFile.Step step)
        {
            var paths = new SortedSet<string>(GesText.ScalarComparer);
            if (step.OutputPath is { } output) paths.Add(output);
            if (step.FolderPath is { } folder) paths.Add(folder);
            foreach (var pattern in step.OutputPatterns)
            {
                if (!BuildGlob.HasWildcard(pattern)) paths.Add(pattern);
                else
                    foreach (var match in BuildGlob.Expand(directory, pattern)) paths.Add(match);
            }
            if (paths.Count == 0) return "";
            var parts = new List<string>();
            try
            {
                foreach (var path in paths) BuildState.AddFile(parts, "output", path, BuildGlob.Join(directory, path));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
            return BuildState.Digest(parts);
        }

        // The files each step that runs here reads, relative to the build file (specs/Build.md#watching): the sources of its set
        // (and for a generate step of the steps whose schemas or models it uses), its files less exclude and a run step's
        // inputs; without the files that a selected step writes and the state's folder. Entries that match nothing add nothing.
        internal Dictionary<int, SortedSet<string>> WatchedInputs(List<int> selection)
        {
            var watched = new Dictionary<int, SortedSet<string>>();
            _askedGit = false;
            foreach (var index in selection)
            {
                var step = file.Steps[index];
                if (!step.RunsHere) continue;
                var inputs = new SortedSet<string>(GesText.ScalarComparer);
                try
                {
                    switch (step.Model)
                    {
                        case GesBuild_Step.GesBuild_Run:
                            foreach (var match in Expand(step.Files, []).Files) inputs.Add(match.Path);
                            break;
                        case GesBuild_Step.GesBuild_Copy:
                            foreach (var match in Expand(step.Files, step.Exclude).Files)
                                if (!BuildGlob.IsWithin(match.Path, step.FolderPath!)) inputs.Add(match.Path);
                            break;
                        case GesBuild_Step.GesBuild_Headers { Value: var headers }:
                            inputs.UnionWith(HeaderFiles(step, headers).Files);
                            break;
                        default:
                            AddSources(step, inputs, []);
                            if (step.Files.Count > 0)
                                foreach (var match in Expand(step.Files, step.Exclude).Files) inputs.Add(match.Path);
                            break;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // A directory that cannot be read adds nothing; the build reports it.
                }
                inputs.RemoveWhere(path => IsWritten(path, selection) || path.Split('/').Contains(BuildState.FolderName));
                watched[index] = inputs;
            }
            return watched;
        }

        // Whether a selected step that runs here writes the file.
        private bool IsWritten(string path, List<int> selection)
        {
            foreach (var index in selection)
            {
                var step = file.Steps[index];
                if (!step.RunsHere) continue;
                if (step.OutputPath == path || (step.FolderPath is { } folder && folder != "." && BuildGlob.IsWithin(path, folder))) return true;
                foreach (var pattern in step.OutputPatterns)
                    if (BuildGlob.HasWildcard(pattern) ? BuildGlob.Matches(pattern, path) : pattern != "." && BuildGlob.IsWithin(path, pattern)) return true;
            }
            return false;
        }

        // The part of a step's key that the step's run does not change: the parts up to its input files with their content
        // hashes, and what names its output files.
        private sealed class KeyParts(BuildFile.Step step)
        {
            internal BuildFile.Step Step { get; } = step;

            internal List<string> Parts { get; } = [];

            // The output files known before the run.
            internal SortedSet<string> Outputs { get; } = new(StringComparer.Ordinal);

            // The entries with wildcards of a run step's outputs, expanded after the run.
            internal List<string> Patterns { get; } = [];

            // A generate step's folder, whose files count as they are after the run.
            internal string? Generated { get; set; }

            // The files of a copy step with clean, whose surplus counts as it is after the run.
            internal List<(string Source, string Target)>? Cleaned { get; set; }
        }

        // A step's key (specs/Build.md#incremental-builds): SHA-256 over the CLI, the step's kind and name, its arguments with
        // the paths relative to the build file, and each of its input and output files with its content hash. KeyStart takes the
        // arguments and inputs before the step runs, KeyEnd adds the outputs as they are then, so that the key a run records
        // holds the inputs it read. Null, so that the step runs, for a run step without inputs, an entry that matches nothing,
        // a file that cannot be read and a CLI whose own files cannot be read.
        private KeyParts? KeyStart(BuildFile.Step step)
        {
            if (BuildState.Tool is not { } tool) return null;
            var key = new KeyParts(step);
            var parts = key.Parts;
            parts.AddRange(["ges build key 1", tool, step.Kind, step.Name]);
            var inputs = new SortedSet<string>(GesText.ScalarComparer);
            try
            {
                switch (step.Model)
                {
                    case GesBuild_Step.GesBuild_Run:
                    {
                        if (step.Files.Count == 0) return null;
                        var (files, errors) = Expand(step.Files, []);
                        if (errors.Count > 0) return null;
                        parts.AddRange(["program", step.Program.Value, "directory", step.WorkingDirectory ?? "."]);
                        foreach (var argument in step.Arguments) parts.AddRange(["argument", argument.Value]);
                        foreach (var entry in step.Environment) parts.AddRange(["environment", entry.Value]);
                        foreach (var match in files) inputs.Add(match.Path);
                        foreach (var pattern in step.OutputPatterns)
                        {
                            parts.AddRange(["declares", pattern]);
                            if (!BuildGlob.HasWildcard(pattern)) key.Outputs.Add(pattern);
                            else key.Patterns.Add(pattern);
                        }
                        break;
                    }
                    case GesBuild_Step.GesBuild_Copy { Value: var copy }:
                    {
                        var (files, errors) = CopyFiles(step);
                        if (errors.Count > 0) return null;
                        parts.AddRange(["folder", step.FolderPath!, "clean", copy.Clean ? "true" : "false"]);
                        foreach (var (source, target) in files)
                        {
                            parts.AddRange(["copy", source, target]);
                            inputs.Add(source);
                            key.Outputs.Add(target);
                        }
                        if (copy.Clean) key.Cleaned = files;
                        break;
                    }
                    case GesBuild_Step.GesBuild_Headers { Value: var headers }:
                    {
                        var (files, errors) = HeaderFiles(step, headers);
                        if (errors.Count > 0) return null;
                        parts.AddRange(["within", headers.Within.ToString(System.Globalization.CultureInfo.InvariantCulture), "tracked", headers.Tracked ? "true" : "false"]);
                        foreach (var line in step.Lines) parts.AddRange(["line", line.Value]);
                        inputs.UnionWith(files);
                        break;
                    }
                    default:
                    {
                        List<Invocation> invocations;
                        List<BuildFile.Diagnostic> errors;
                        _from = directory;
                        try
                        {
                            invocations = Invocations(step, plan: false, out errors, out _, out _);
                        }
                        finally
                        {
                            _from = _current;
                        }
                        if (errors.Count > 0) return null;
                        foreach (var invocation in invocations)
                        {
                            parts.AddRange(["command", invocation.Arguments.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), .. invocation.Arguments]);
                            if (invocation.Output is not { } output) continue;
                            parts.AddRange(["output", output]);
                            key.Outputs.Add(output);
                        }
                        AddSources(step, inputs, []);
                        if (step.Files.Count > 0)
                            foreach (var match in Expand(step.Files, step.Exclude).Files) inputs.Add(match.Path);
                        if (step.Model is GesBuild_Step.GesBuild_Generate && step.FolderPath is { } folder) key.Generated = folder;
                        break;
                    }
                }
                foreach (var input in inputs) BuildState.AddFile(parts, "input", input, BuildGlob.Join(directory, input), follow: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
            return key;
        }

        private string? KeyEnd(KeyParts? key)
        {
            if (key is null) return null;
            var parts = new List<string>(key.Parts);
            var outputs = new SortedSet<string>(key.Outputs, GesText.ScalarComparer);
            try
            {
                foreach (var pattern in key.Patterns)
                    foreach (var match in BuildGlob.Expand(directory, pattern)) outputs.Add(match);
                if (key.Generated is { } folder)
                {
                    outputs.Add(folder + "/.ges-generated.json");
                    foreach (var name in Snapshot(BuildGlob.Join(directory, folder)).Keys) outputs.Add(BuildGlob.Normalize(folder + "/" + name));
                }
                foreach (var output in outputs) BuildState.AddFile(parts, "output", output, BuildGlob.Join(directory, output));
                if (key.Cleaned is { } files)
                {
                    var step = key.Step;
                    foreach (var path in Surplus(BuildGlob.Join(directory, step.FolderPath!), step.FolderPath!, Kept(step, files))) parts.AddRange(["surplus", path]);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
            return BuildState.Digest(parts);
        }

        // The sources of a step's set and, for a generate step, those of the steps whose schemas or models it uses.
        private void AddSources(BuildFile.Step step, SortedSet<string> inputs, HashSet<string> visited)
        {
            if (!visited.Add(step.Name)) return;
            if (step.Set is not null)
                foreach (var source in Expand(file.SetInputs(step.Set), []).Files) inputs.Add(source.Path);
            if (step.Model is not GesBuild_Step.GesBuild_Generate { Value: var generate }) return;
            foreach (var used in (generate.UseModels ?? []).Append(generate.UseSchemas))
                if (used is not null && file.FindStep(used) is { } other) AddSources(other, inputs, visited);
        }

        // The commands of a step with the number of files and schema sources they read; errors when a file entry matches nothing.
        private List<Invocation> Invocations(BuildFile.Step step, bool plan, out List<BuildFile.Diagnostic> errors, out int fileCount, out int schemaCount)
        {
            errors = [];
            var setFiles = new List<string>();
            if (step.Set is not null)
            {
                var (sources, setErrors) = Expand(file.SetInputs(step.Set), [], plan);
                errors.AddRange(setErrors);
                setFiles = sources.ConvertAll(source => Show(source.Path));
            }
            var inputs = new List<BuildGlob.Match>();
            if (step.Files.Count > 0)
            {
                var (found, fileErrors) = Expand(step.Files, step.Exclude, plan);
                errors.AddRange(fileErrors);
                inputs = found;
                if (fileErrors.Count == 0 && found.Count == 0)
                    errors.Add(new BuildFile.Diagnostic(step.FilesOffset, "build.noMatch", $"The files of {step.Title} match no file that exclude leaves."));
            }
            fileCount = inputs.Count;
            schemaCount = setFiles.Count;
            var files = inputs.ConvertAll(input => Show(input.Path));
            var schemas = new List<string>();
            foreach (var source in setFiles) schemas.AddRange(["--schema", source]);
            // The declarations of the set that a check or compilation gives its sources; an empty text says that a list is empty.
            var declarations = new List<string>(schemas);
            AddImports(declarations, "--import", step.Imports);
            AddImports(declarations, "--open", step.Open);
            if (LevelOf(step) is { } level) declarations.AddRange(["--messages", level.ToString().ToLowerInvariant()]);
            var invocations = new List<Invocation>();
            switch (step.Model)
            {
                case GesBuild_Step.GesBuild_Generate { Value: var generate }:
                    invocations.Add(Generate(step, generate, setFiles));
                    break;
                case GesBuild_Step.GesBuild_Layout { Value: var layout }:
                {
                    var arguments = new List<string> { "schema", "layout" };
                    arguments.AddRange(setFiles);
                    AddSelection(arguments, layout);
                    AddParameters(arguments, step, setFiles, layout.Model is not null ? null : layout, null);
                    invocations.Add(new Invocation(arguments, step.OutputPath, printed: true));
                    break;
                }
                case GesBuild_Step.GesBuild_Hash { Value: var hash }:
                {
                    var arguments = new List<string> { "schema", "hash" };
                    arguments.AddRange(setFiles);
                    arguments.AddRange(["--root", hash.Root]);
                    AddParameters(arguments, step, setFiles, null, hash.Root);
                    invocations.Add(new Invocation(arguments, step.OutputPath, printed: true, redirect: true));
                    break;
                }
                case GesBuild_Step.GesBuild_Schemas:
                    invocations.Add(new Invocation(["schema", "check", .. setFiles, "-q"]));
                    break;
                case GesBuild_Step.GesBuild_Documents { Value: var documents }:
                    invocations.Add(new Invocation(["document", "check", .. files, .. schemas, .. SetParameters(step, schemas), .. Stores(documents.Stores), "-q"]));
                    break;
                case GesBuild_Step.GesBuild_Scripts { Value: var scripts }:
                    if (scripts.Together) invocations.Add(new Invocation(["check", .. files, .. declarations, "-q"]));
                    else foreach (var source in files) invocations.Add(new Invocation(["check", source, .. declarations, "-q"]));
                    break;
                case GesBuild_Step.GesBuild_Compile { Value: var compile }:
                {
                    var options = new List<string>(declarations);
                    if (!compile.Debug) options.Add("--no-debug");
                    options.Add("-q");
                    if (compile.Together) invocations.Add(new Invocation(["compile", .. files, .. options], step.OutputPath));
                    else
                        foreach (var input in inputs)
                        {
                            var below = input.Base == "." ? input.Path : input.Path[(input.Base.Length + 1)..];
                            var stem = below.LastIndexOf('.') > below.LastIndexOf('/') ? below[..below.LastIndexOf('.')] : below;
                            invocations.Add(new Invocation(["compile", Show(input.Path), .. options], BuildGlob.Normalize(step.FolderPath! + "/" + stem + ".gesb")));
                        }
                    break;
                }
                case GesBuild_Step.GesBuild_Export { Value: var export }:
                    invocations.Add(new Invocation(["store", "export", .. files, .. schemas, .. Stores(export.Stores)], step.OutputPath));
                    break;
            }
            return invocations;
        }

        private static readonly string[] MessageFindings = [$" warning {GesDiagnosticCodes.ValidateUnreachableHandler}: ", $" warning {GesDiagnosticCodes.ValidateUndeliverableSend}: "];

        // How a scripts or compile step judges messages, or null where the file leaves it to the commands.
        private GesBuild_Messages? LevelOf(BuildFile.Step step) => step.Messages ?? file.Model.Defaults?.Messages;

        private static void AddImports(List<string> arguments, string option, List<BuildFile.Text>? entries)
        {
            if (entries is null) return;
            if (entries.Count == 0) arguments.AddRange([option, ""]);
            foreach (var entry in entries) arguments.AddRange([option, entry.Value]);
        }

        // Every parameter value of the step's set, which its documents are checked with; none without schemas.
        private List<string> SetParameters(BuildFile.Step step, List<string> schemas)
        {
            var arguments = new List<string>();
            if (schemas.Count == 0 || step.Set is null || !_parameters.TryGetValue(step.Set, out var values)) return arguments;
            foreach (var (name, literal) in values) arguments.AddRange(["--param", name + "=" + literal]);
            return arguments;
        }

        private static List<string> Stores(List<string>? stores)
        {
            var arguments = new List<string>();
            foreach (var store in stores ?? []) arguments.AddRange(["--store", store.StartsWith('@') ? store : "@" + store]);
            return arguments;
        }

        private static void AddSelection(List<string> arguments, IGesBuild_RootSelection selection)
        {
            foreach (var root in selection.Roots ?? []) arguments.AddRange(["--root", root]);
            if (selection.AllRoots == true) arguments.Add("--all-roots");
            if (selection.Wire is { } wire) arguments.AddRange(["--wire", wire]);
            if (selection.Model is { } model) arguments.AddRange(["--model", model]);
        }

        // The parameter values of the step's set that its roots, a selection or one root, reach, in name order; model code,
        // without either, takes none. Without a set that reads, every value is passed, and the command reports the schema error.
        private void AddParameters(List<string> arguments, BuildFile.Step step, List<string> setFiles, IGesBuild_RootSelection? selection, string? root)
        {
            if ((selection is null && root is null) || step.Set is null || !_parameters.TryGetValue(step.Set, out var values) || values.Count == 0) return;
            GesSchemaSet? set = null;
            List<string>? roots = null;
            try
            {
                set = ToolBuiltinSchemas.Parse(setFiles.ConvertAll(source => new GesSchemaSource(source, StrictUtf8.GetString(File.ReadAllBytes(Path.Combine(_from, source))))).ToArray());
                roots = root is not null ? [root]
                    : selection!.AllRoots == true ? SchemaCommand.AllRoots(set)
                    : selection.Wire is { } wire ? [.. GesSchemaGenerator.WireRoots(set, wire)]
                    : selection.Roots ?? [];
            }
            catch (Exception exception) when (exception is GesSchemaException or IOException or UnauthorizedAccessException or DecoderFallbackException or ArgumentException)
            {
                set = null;
            }
            foreach (var (name, literal) in values)
            {
                if (set is not null && !roots!.Exists(candidate => Reaches(set, candidate, name))) continue;
                arguments.AddRange(["--param", name + "=" + literal]);
            }
        }

        private static bool Reaches(GesSchemaSet set, string root, string name)
        {
            try
            {
                return SchemaCommand.Reaches(set, root, name);
            }
            catch (GesSchemaException)
            {
                return false;
            }
        }

        private Invocation Generate(BuildFile.Step step, GesBuild_Generate generate, List<string> setFiles)
        {
            var defaults = file.Model.Defaults?.Generate;
            var model = generate.Model is not null;
            var arguments = new List<string> { "schema", "generate" };
            arguments.AddRange(setFiles);
            AddSelection(arguments, generate);
            AddParameters(arguments, step, setFiles, model ? null : generate, null);
            arguments.AddRange(["--language", BuildFile.Language(generate.Language)]);
            if (generate.Namespace is { } space) arguments.AddRange(["--namespace", space]);
            var access = generate.Access ?? (generate.Language == GesBuild_Language.Typescript ? null : defaults?.Access);
            if (access == GesBuild_Access.Internal) arguments.AddRange(["--access", "internal"]);
            if (generate.Values ?? defaults?.Values ?? false) arguments.Add("--values");
            if (!model && (generate.CheckedExclusivity ?? defaults?.CheckedExclusivity ?? false)) arguments.Add("--checked-exclusivity");
            if ((generate.MessageSuffix ?? defaults?.MessageSuffix ?? "") is { Length: > 0 } suffix) arguments.AddRange(["--message-suffix", suffix]);
            if (model && (generate.Documents ?? defaults?.Documents ?? false)) arguments.Add("--documents");
            if (model && (generate.Stores ?? defaults?.Stores ?? false)) arguments.Add("--stores");
            if (generate.Models is { } models) arguments.AddRange(["--models", models]);
            foreach (var used in generate.UseModels ?? [])
                if (file.FindStep(used)?.Model is GesBuild_Step.GesBuild_Generate { Value: var other })
                    arguments.AddRange(["--use-models", other.Model + "=" + (other.Namespace ?? "")]);
            if (generate.ExtendNamespace is { } extend) arguments.AddRange(["--extend-namespace", extend]);
            if (generate.SchemaSet is { } schemaSet) arguments.AddRange(["--schemas", schemaSet]);
            if (generate.UseSchemas is { } useSchemas && file.FindStep(useSchemas)?.Model is GesBuild_Step.GesBuild_Generate { Value: var owner })
                arguments.AddRange(["--use-schemas", string.IsNullOrEmpty(owner.Namespace) ? owner.SchemaSet! : owner.Namespace + "." + owner.SchemaSet]);
            foreach (var module in generate.Imports ?? []) arguments.AddRange(["--import", module]);
            if (step.OutputPath is { } output) return new Invocation(arguments, output, printed: true);
            arguments.AddRange(["-d", Show(step.FolderPath!)]);
            if ((generate.Split ?? defaults?.Split) == GesBuild_Split.File) arguments.AddRange(["--split", "file"]);
            if (check) arguments.Add("--check");
            return new Invocation(arguments);
        }

        // Runs one step and prints its line: what it wrote or checked, outdated with the files that differ, or failed after
        // the diagnostics of its commands.
        private Outcome RunStep(BuildFile.Step step)
        {
            var invocations = Invocations(step, plan: false, out var errors, out var fileCount, out var schemaCount);
            if (errors.Count > 0)
            {
                foreach (var error in errors) Console.Error.WriteLine(Format(error));
                Console.Error.WriteLine($"{step.Title}: failed.");
                return Outcome.Failed;
            }
            var findings = new StringBuilder();
            var outdated = new List<string>();
            var written = 0;
            var removed = 0;
            var failed = false;
            Dictionary<string, byte[]>? before = null;
            string? folder = null;
            if (step.Model is GesBuild_Step.GesBuild_Generate && step.FolderPath is { } generated)
            {
                folder = BuildGlob.Join(directory, generated);
                before = Snapshot(folder);
            }
            var outputs = new HashSet<string>(StringComparer.Ordinal);
            var listErrors = new HashSet<string>(StringComparer.Ordinal);
            foreach (var invocation in invocations)
            {
                if (invocation.Output is { } duplicate && !outputs.Add(duplicate))
                {
                    findings.Append(Format(new BuildFile.Diagnostic(step.FilesOffset, "build.outputConflict", $"{step.Title} writes '{duplicate}' for two of its files."))).Append('\n');
                    failed = true;
                    continue;
                }
                var arguments = invocation.Arguments;
                string? temporary = null;
                if (invocation.Output is not null && !invocation.Printed)
                {
                    lock (_gate) _temporary ??= Path.Combine(Path.GetTempPath(), "ges-build-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(_temporary);
                    temporary = Path.Combine(_temporary, "output");
                    arguments = [.. arguments, "-o", temporary];
                }
                var (code, output, error) = Invoke(arguments);
                if (code != 0)
                {
                    if (folder is not null && check && error.Length > 0 && error.Split('\n', StringSplitOptions.RemoveEmptyEntries).All(line => line.StartsWith("error cli.outdated: ", StringComparison.Ordinal)))
                        outdated.AddRange(error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
                    else
                    {
                        // Every file the step checks reports an error in imports or open again, and every step with the schemas one in them.
                        var schemas = (arguments[0] == "schema" ? arguments.Skip(2).TakeWhile(argument => !argument.StartsWith('-')) : arguments.Where((_, index) => index > 0 && arguments[index - 1] == "--schema"))
                            .Select(source => source + "(").ToArray();
                        foreach (var line in error.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                            if (schemas.Any(source => line.StartsWith(source, StringComparison.Ordinal)) ? _schemaErrors.Add(line)
                                : !(line.StartsWith("imports(", StringComparison.Ordinal) || line.StartsWith("open(", StringComparison.Ordinal)) || listErrors.Add(line))
                                findings.Append(line).Append('\n');
                        failed = true;
                    }
                    continue;
                }
                findings.Append(error);
                if (error.Length > 0) _printedWarnings = true;
                if (invocation.Output is not { } relative) continue;
                var bytes = temporary is null ? StrictUtf8.GetBytes(output) : File.ReadAllBytes(temporary);
                var target = BuildGlob.Join(directory, relative);
                var exists = File.Exists(target);
                if (exists && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes)) continue;
                if (check) outdated.Add($"error cli.outdated: {Show(relative)} {(exists ? $"differs from the output of {step.Title}" : "does not exist")}.");
                else
                {
                    ToolFileOutput.Write(target, bytes);
                    written++;
                }
            }
            Console.Error.Write(findings.ToString());
            if (LevelOf(step) is null && MessageFindings.Any(finding => findings.ToString().Contains(finding, StringComparison.Ordinal))) _judgedMessages = true;
            if (failed)
            {
                Console.Error.WriteLine($"{step.Title}: failed.");
                return Outcome.Failed;
            }
            if (outdated.Count > 0)
            {
                Console.Error.WriteLine($"{step.Title}: outdated ({Count(outdated.Count, "file")}).");
                foreach (var line in outdated) Console.Error.WriteLine(line);
                return Outcome.Outdated;
            }
            string report;
            if (folder is not null)
            {
                var after = check ? before! : Snapshot(folder);
                written = after.Count(entry => !before!.TryGetValue(entry.Key, out var old) || !old.AsSpan().SequenceEqual(entry.Value));
                removed = before!.Keys.Count(name => !after.ContainsKey(name));
                var shown = Show(step.FolderPath!);
                report = written == 0 && removed == 0 ? $"{shown} unchanged ({Count(after.Count, "file")})"
                    : $"{Count(written, "file")} written to {shown}{(removed > 0 ? $", {removed} removed" : "")}";
            }
            else report = step.Model switch
            {
                GesBuild_Step.GesBuild_Schemas => $"{Count(schemaCount, "schema")} checked",
                GesBuild_Step.GesBuild_Documents => $"{Count(fileCount, "document")} checked",
                GesBuild_Step.GesBuild_Scripts { Value.Together: true } => $"{Count(fileCount, "file")} checked as one program",
                GesBuild_Step.GesBuild_Scripts => $"{Count(invocations.Count, "program")} checked",
                GesBuild_Step.GesBuild_Compile { Value.Together: false } => written == 0
                    ? $"{Show(step.FolderPath!)} unchanged ({Count(invocations.Count, "file")})"
                    : $"{Count(written, "file")} written to {Show(step.FolderPath!)}",
                _ => $"{Show(invocations[0].Output!)} {(written == 0 ? "unchanged" : "written")}"
            };
            Console.WriteLine($"{step.Title}: {report}.");
            return Outcome.Done;
        }

        // Prints diagnostics of a step and its failed line.
        private Outcome Fail(BuildFile.Step step, List<BuildFile.Diagnostic> errors)
        {
            foreach (var error in errors) Console.Error.WriteLine(Format(error));
            Console.Error.WriteLine($"{step.Title}: failed.");
            return Outcome.Failed;
        }

        // Runs a run step's program (specs/Build.md#run-steps): without a shell, in its directory with its environment entries
        // over the inherited ones and standard input from the null device, each line of its output prefixed with the step's name
        // on the stream it was written to. A non-zero exit code fails the step.
        private Outcome RunProgram(BuildFile.Step step)
        {
            var (_, errors) = Expand(step.Files, []);
            if (errors.Count > 0) return Fail(step, errors);
            var working = step.WorkingDirectory is null ? directory : BuildGlob.Join(directory, step.WorkingDirectory);
            var node = step.Node;
            if (!Directory.Exists(working))
                return Fail(step, [new BuildFile.Diagnostic(BuildFile.Start(BuildFile.Field(node, "directory"), node), "build.noMatch", $"{step.Title}: the directory '{step.WorkingDirectory}' does not exist.")]);
            var program = ResolveProgram(step.Program.Value, working, out var problem);
            if (program is null) return Fail(step, [new BuildFile.Diagnostic(step.Program.Offset, "build.programNotFound", $"{step.Title}: {problem}")]);
            if (OperatingSystem.IsWindows() && Path.GetExtension(program).ToLowerInvariant() is ".cmd" or ".bat")
            {
                // cmd.exe reads these characters in the arguments of batch files whatever their quoting (BatBadBut).
                var unsafeArguments = step.Arguments.FindAll(argument => argument.Value.IndexOfAny(['"', '&', '|', '<', '>', '^', '%']) >= 0);
                if (unsafeArguments.Count > 0)
                    return Fail(step, unsafeArguments.ConvertAll(argument => new BuildFile.Diagnostic(argument.Offset, "build.unsafeArgument",
                        $"{step.Title}: cmd.exe reads the characters \"&|<>^% of '{argument.Value}', which a .cmd or .bat program cannot take safely.")));
            }

            var info = new ProcessStartInfo(program)
            {
                WorkingDirectory = working,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in step.Arguments) info.ArgumentList.Add(argument.Value);
            foreach (var entry in step.Environment)
            {
                var separator = entry.Value.IndexOf('=');
                info.Environment[entry.Value[..separator]] = entry.Value[(separator + 1)..];
            }
            Console.WriteLine($"{step.Title}: {CommandLine(step)}");
            using var process = new Process { StartInfo = info };
            try
            {
                lock (_gate)
                {
                    process.Start();
                    _program = process;
                }
            }
            catch (Win32Exception exception)
            {
                return Fail(step, [new BuildFile.Diagnostic(step.Program.Offset, "build.programNotFound", $"{step.Title}: '{step.Program.Value}' does not start: {exception.Message}")]);
            }
            process.StandardInput.Close();
            var prefix = step.Name + " | ";
            var output = new Thread(() => Pump(process.StandardOutput.BaseStream, Console.Out, prefix));
            var error = new Thread(() => Pump(process.StandardError.BaseStream, Console.Error, prefix));
            output.Start();
            error.Start();
            output.Join();
            error.Join();
            process.WaitForExit();
            int code;
            lock (_gate)
            {
                _program = null;
                code = process.ExitCode;
            }
            if (_cancelled) return Outcome.Failed;
            if (code != 0)
            {
                Console.Error.WriteLine($"{step.Title}: failed with exit code {code}.");
                return Outcome.Failed;
            }
            Console.WriteLine($"{step.Title}: done.");
            return Outcome.Done;
        }

        // Writes the lines of a program's stream with a prefix: split at `\n`, one `\r` before it removed, decoded as UTF-8 with
        // replacement characters; a last line without `\n` too.
        internal static void Pump(Stream stream, TextWriter writer, string prefix)
        {
            var buffer = new byte[8192];
            var line = new List<byte>();
            int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                for (var index = 0; index < count; index++)
                {
                    if (buffer[index] != (byte)'\n')
                    {
                        line.Add(buffer[index]);
                        continue;
                    }
                    WriteLine(writer, prefix, line);
                    line.Clear();
                }
            if (line.Count > 0) WriteLine(writer, prefix, line);
        }

        private static void WriteLine(TextWriter writer, string prefix, List<byte> line)
        {
            if (line.Count > 0 && line[^1] == (byte)'\r') line.RemoveAt(line.Count - 1);
            Write(writer, prefix + Encoding.UTF8.GetString(line.ToArray()));
        }

        // Writes one whole line while programs may write theirs.
        internal static void Write(TextWriter writer, string line)
        {
            lock (ConsoleGate)
            {
                writer.Write(line + "\n");
                writer.Flush();
            }
        }

        // The file a program runs from: a name with a directory separator relative to the working directory, a bare name the
        // first match in PATH (with the extensions of PATHEXT on Windows); null with the reason when there is none.
        internal static string? ResolveProgram(string program, string working, out string? problem)
        {
            problem = null;
            var windows = OperatingSystem.IsWindows();
            var extensions = windows ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries) : [];
            var named = windows && extensions.Any(extension => program.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
            IEnumerable<string> Candidates(string path) => !windows || named ? [path] : extensions.Select(extension => path + extension);
            if (program.Contains('/') || (windows && program.Contains('\\')))
            {
                var path = Path.GetFullPath(Path.Combine(working, program));
                foreach (var candidate in Candidates(path))
                    if (IsProgram(candidate)) return candidate;
                problem = File.Exists(path) ? $"'{program}' is not executable." : $"'{program}' does not exist.";
                return null;
            }
            foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                foreach (var candidate in Candidates(Path.Combine(entry, program)))
                    if (IsProgram(candidate)) return Path.GetFullPath(candidate);
            problem = $"'{program}' is no program on PATH.";
            return null;
        }

        private static bool IsProgram(string path)
        {
            if (!File.Exists(path)) return false;
            if (OperatingSystem.IsWindows()) return true;
            return (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }

        // The files a copy step copies and where: each match of its files, less the excluded ones and those inside its folder,
        // below its base or its pattern's literal directory. Errors when an entry matches nothing, a file lies outside the base
        // or two files land on one path.
        private (List<(string Source, string Target)> Files, List<BuildFile.Diagnostic> Errors) CopyFiles(BuildFile.Step step)
        {
            var (matches, errors) = Expand(step.Files, step.Exclude);
            var files = new List<(string Source, string Target)>();
            var folder = step.FolderPath!;
            matches.RemoveAll(match => BuildGlob.IsWithin(match.Path, folder));
            if (errors.Count == 0 && matches.Count == 0)
                errors.Add(new BuildFile.Diagnostic(step.FilesOffset, "build.noMatch", $"The files of {step.Title} match no file that exclude leaves."));
            foreach (var match in matches)
            {
                var below = step.Base ?? match.Base;
                if (!BuildGlob.IsWithin(match.Path, below) || match.Path == below)
                {
                    errors.Add(new BuildFile.Diagnostic(BuildFile.Start(BuildFile.Field(step.Node, "base"), step.Node), "build.invalidStep", $"{step.Title}: '{match.Path}' is not inside its base '{below}'."));
                    continue;
                }
                var target = BuildGlob.Normalize(folder + "/" + (below == "." ? match.Path : match.Path[(below.Length + 1)..]));
                if (files.Exists(file => file.Target == target))
                {
                    errors.Add(new BuildFile.Diagnostic(step.FilesOffset, "build.outputConflict", $"{step.Title} copies two files to '{target}'."));
                    continue;
                }
                files.Add((match.Path, target));
            }
            return (files, errors);
        }

        // Copies the files whose bytes or permissions differ, and with clean removes what no copy step into the folder copies;
        // under --check compares instead.
        private Outcome Copy(BuildFile.Step step, GesBuild_Copy copy)
        {
            var (files, errors) = CopyFiles(step);
            if (errors.Count > 0) return Fail(step, errors);
            var folder = step.FolderPath!;
            var outdated = new List<string>();
            var copied = 0;
            var removed = 0;
            try
            {
                foreach (var (source, target) in files)
                {
                    var sourcePath = BuildGlob.Join(directory, source);
                    var targetPath = BuildGlob.Join(directory, target);
                    var bytes = File.ReadAllBytes(sourcePath);
                    var exists = File.Exists(targetPath);
                    var same = exists && File.ReadAllBytes(targetPath).AsSpan().SequenceEqual(bytes) && SameMode(sourcePath, targetPath);
                    if (same) continue;
                    if (check)
                    {
                        outdated.Add($"error cli.outdated: {Show(target)} {(exists ? $"differs from {Show(source)}" : "does not exist")}.");
                        continue;
                    }
                    ToolFileOutput.Write(targetPath, bytes);
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(targetPath, File.GetUnixFileMode(sourcePath));
                    copied++;
                }
                if (copy.Clean)
                {
                    var root = BuildGlob.Join(directory, folder);
                    foreach (var path in Surplus(root, folder, Kept(step, files)))
                    {
                        if (check) outdated.Add($"error cli.outdated: {Show(path)} is not copied.");
                        else
                        {
                            RemoveEntry(BuildGlob.Join(directory, path));
                            removed++;
                        }
                    }
                    if (!check && Directory.Exists(root)) RemoveEmptyDirectories(root);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"error cli.io: {exception.Message}");
                Console.Error.WriteLine($"{step.Title}: failed.");
                return Outcome.Failed;
            }
            if (outdated.Count > 0)
            {
                Console.Error.WriteLine($"{step.Title}: outdated ({Count(outdated.Count, "file")}).");
                foreach (var line in outdated) Console.Error.WriteLine(line);
                return Outcome.Outdated;
            }
            var shown = Show(folder);
            Console.WriteLine(copied == 0 && removed == 0
                ? $"{step.Title}: {shown} unchanged ({Count(files.Count, "file")})."
                : $"{step.Title}: {Count(copied, "file")} copied to {shown}{(removed > 0 ? $", {removed} removed" : "")}.");
            return Outcome.Done;
        }

        // The files a headers step checks, in scalar order: each match of its files, less the excluded ones, with tracked only of
        // the files that git tracks and that exist, when git gives their list. Errors when an entry matches nothing.
        private (List<string> Files, List<BuildFile.Diagnostic> Errors) HeaderFiles(BuildFile.Step step, GesBuild_Headers headers)
        {
            List<string> files;
            List<BuildFile.Diagnostic> errors;
            if (headers.Tracked && TrackedFiles() is { } tracked)
            {
                files = [];
                errors = [];
                var inputs = step.Files.ConvertAll(input => (Input: input, Segments: BuildGlob.Segments(input.Pattern), Wildcard: BuildGlob.HasWildcard(input.Pattern), Rooted: Path.IsPathRooted(input.Pattern)));
                var exclude = step.Exclude.ConvertAll(BuildGlob.Segments);
                var matched = new bool[inputs.Count];
                // As {root} is written; a backslash in a name that git lists is no separator.
                var root = directory.Replace('\\', '/');
                foreach (var name in tracked)
                {
                    string? found = null;
                    var relative = BuildGlob.Segments(name);
                    for (var index = 0; index < inputs.Count; index++)
                    {
                        var path = inputs[index].Rooted ? $"{root}/{name}" : name;
                        var segments = inputs[index].Rooted ? BuildGlob.Segments(path) : relative;
                        if (!BuildGlob.Matches(inputs[index].Segments, segments)) continue;
                        // A deleted file matches nothing. A name that is no UTF-8 names no file here and stays, so that it is reported.
                        var full = BuildGlob.Join(directory, name);
                        if (!name.Contains('\uFFFD') && (!BuildGlob.IsFile(full) || (inputs[index].Wildcard && BuildGlob.IsLink(full)))) continue;
                        matched[index] = true;
                        if (found is null && !exclude.Exists(pattern => BuildGlob.Matches(pattern, segments))) found = path;
                    }
                    if (found is not null) files.Add(found);
                }
                for (var index = 0; index < inputs.Count; index++)
                    if (!matched[index] && !inputs[index].Input.Optional)
                        errors.Add(new BuildFile.Diagnostic(inputs[index].Input.Offset, "build.noMatch", $"'{inputs[index].Input.Pattern}' matches no file that git tracks; write [optional: '{inputs[index].Input.Pattern}'] if it may be missing."));
            }
            else
            {
                var (matches, missing) = Expand(step.Files, step.Exclude);
                files = matches.ConvertAll(match => match.Path);
                errors = missing;
            }
            if (errors.Count == 0 && files.Count == 0)
                errors.Add(new BuildFile.Diagnostic(step.FilesOffset, "build.noMatch", $"The files of {step.Title} match no file that exclude leaves."));
            files.Sort(GesText.ScalarComparer);
            return (files, errors);
        }

        // The files that git tracks below the build file's directory, or null without git or a repository that it reads; asked
        // once per step. The repository may be a foreign one, so nothing that its configuration names may start: a file system
        // monitor is switched off, and the objects of a partial clone that a sparse index lacks are not fetched, since a fetch
        // starts the programs of the remote (GIT_NO_LAZY_FETCH, and GIT_ALLOW_PROTOCOL for git before 2.45).
        private List<string>? TrackedFiles()
        {
            if (_askedGit) return _tracked;
            _askedGit = true;
            _tracked = null;
            if (ResolveProgram("git", directory, out _) is not { } git) return null;
            var info = new ProcessStartInfo(git)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in (string[])["-c", "core.fsmonitor=false", "ls-files", "-z"]) info.ArgumentList.Add(argument);
            info.Environment["GIT_NO_LAZY_FETCH"] = "1";
            info.Environment["GIT_ALLOW_PROTOCOL"] = "none";
            using var process = new Process { StartInfo = info };
            try
            {
                lock (_gate)
                {
                    if (_cancelled) return null;
                    process.Start();
                    _program = process;
                }
            }
            catch (Win32Exception)
            {
                return null;
            }
            process.StandardInput.Close();
            var error = new Thread(() => process.StandardError.BaseStream.CopyTo(Stream.Null));
            error.Start();
            using var output = new MemoryStream();
            process.StandardOutput.BaseStream.CopyTo(output);
            error.Join();
            process.WaitForExit();
            int code;
            lock (_gate)
            {
                _program = null;
                code = process.ExitCode;
            }
            if (code != 0) return null;
            // A file in conflict is listed once per version.
            _tracked = Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length).Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
            return _tracked;
        }

        private static string FirstLines(long within) => within == 1 ? "the first line" : $"the first {within} lines";

        // Checks the files of a headers step and prints one finding for each that does not hold the header.
        private Outcome CheckHeaders(BuildFile.Step step, GesBuild_Headers headers)
        {
            var (files, errors) = HeaderFiles(step, headers);
            if (_cancelled) return Outcome.Failed;
            if (errors.Count > 0) return Fail(step, errors);
            if (headers.Tracked && _tracked is null) _missedGit = true;
            var lines = step.Lines.ConvertAll(line => Encoding.UTF8.GetBytes(line.Value));
            var failed = false;
            foreach (var path in files)
            {
                if (_cancelled) return Outcome.Failed;
                string? finding;
                try
                {
                    finding = HeaderFinding(File.ReadAllBytes(BuildGlob.Join(directory, path)), lines, headers.Within);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    finding = "cli.io: The file cannot be read.";
                }
                if (finding is null) continue;
                Console.Error.WriteLine($"{Show(path)}: error {finding}");
                failed = true;
            }
            if (failed)
            {
                Console.Error.WriteLine($"{step.Title}: failed.");
                return Outcome.Failed;
            }
            Console.WriteLine($"{step.Title}: {Count(files.Count, "file")} checked.");
            return Outcome.Done;
        }

        // Why a file does not hold a header, or null: of its first lines, those that hold any header line must be as many as the
        // header has and hold one each, in order. Lines end at `\n`, `\r\n` or `\r`; the texts compare byte by byte.
        internal static string? HeaderFinding(ReadOnlySpan<byte> bytes, List<byte[]> lines, long within)
        {
            if (!System.Text.Unicode.Utf8.IsValid(bytes)) return "cli.invalidEncoding: Expected valid UTF-8.";
            var held = new bool[lines.Count];
            var count = 0;
            var ordered = true;
            for (var number = 0; number < within && bytes.Length > 0; number++)
            {
                var end = bytes.IndexOfAny((byte)'\n', (byte)'\r');
                var line = end < 0 ? bytes : bytes[..end];
                bytes = end < 0 ? default : bytes[(end + (bytes[end..].StartsWith("\r\n"u8) ? 2 : 1))..];
                var any = false;
                for (var index = 0; index < lines.Count; index++)
                {
                    if (line.IndexOf(lines[index]) < 0) continue;
                    any = held[index] = true;
                }
                if (!any) continue;
                if (count >= lines.Count || line.IndexOf(lines[count]) < 0) ordered = false;
                count++;
            }
            var missing = Array.IndexOf(held, false);
            if (missing >= 0) return $"build.missingHeader: '{Encoding.UTF8.GetString(lines[missing])}' is missing in {FirstLines(within)}.";
            return ordered && count == lines.Count ? null : $"build.missingHeader: The header lines do not stand once each and in order in {FirstLines(within)}.";
        }

        // The files in a copy step's folder that it or another copy step into that folder that runs here copies.
        private HashSet<string> Kept(BuildFile.Step step, List<(string Source, string Target)> files)
        {
            var kept = new HashSet<string>(files.Select(file => file.Target), StringComparer.Ordinal);
            foreach (var other in file.Steps)
                if (other != step && other.RunsHere && other.Kind == "copy" && other.FolderPath == step.FolderPath)
                    foreach (var (_, target) in CopyFiles(other).Files) kept.Add(target);
            return kept;
        }

        // Whether two files have the same permissions; Windows keeps none.
        private static bool SameMode(string source, string target)
            => OperatingSystem.IsWindows() || File.GetUnixFileMode(source) == File.GetUnixFileMode(target);

        // The files and symbolic links below a folder that are not kept, as paths relative to the build file in scalar order;
        // links are never followed.
        private static List<string> Surplus(string root, string folder, HashSet<string> kept)
        {
            var surplus = new List<string>();
            if (!Directory.Exists(root) || new FileInfo(root).LinkTarget is not null) return surplus;
            Walk(root, folder);
            surplus.Sort(GesText.ScalarComparer);
            return surplus;

            void Walk(string path, string relative)
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(path))
                {
                    var name = relative + "/" + Path.GetFileName(entry);
                    if (new FileInfo(entry).LinkTarget is null && Directory.Exists(entry)) Walk(entry, name);
                    else if (!kept.Contains(name)) surplus.Add(name);
                }
            }
        }

        // Removes a file or a symbolic link, never what a link points to.
        private static void RemoveEntry(string path)
        {
            if (new FileInfo(path).LinkTarget is not null && Directory.Exists(path)) Directory.Delete(path);
            else File.Delete(path);
        }

        // Removes the directories below a folder that hold nothing, deepest first; the folder itself stays.
        private static void RemoveEmptyDirectories(string folder)
        {
            foreach (var entry in Directory.EnumerateDirectories(folder))
            {
                if (new FileInfo(entry).LinkTarget is not null) continue;
                RemoveEmptyDirectories(entry);
                if (!Directory.EnumerateFileSystemEntries(entry).Any()) Directory.Delete(entry);
            }
        }

        // The generated files of a folder with their contents, as its manifest .ges-generated.json lists them.
        private static Dictionary<string, byte[]> Snapshot(string folder)
        {
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var manifest = Path.Combine(folder, ".ges-generated.json");
            if (!File.Exists(manifest)) return files;
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(manifest));
                if (!document.RootElement.TryGetProperty("files", out var list) || list.ValueKind != System.Text.Json.JsonValueKind.Array) return files;
                foreach (var item in list.EnumerateArray())
                {
                    var name = item.GetString();
                    var path = name is null ? null : Path.Combine(folder, name);
                    if (path is not null && File.Exists(path)) files[name!] = File.ReadAllBytes(path);
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // A damaged manifest lists no files; the generate command reports it.
            }

            return files;
        }

        // Runs a command of this CLI in process with its output captured.
        private static (int Code, string Output, string Error) Invoke(List<string> arguments)
        {
            var (outWriter, errorWriter) = (Console.Out, Console.Error);
            var output = new StringWriter { NewLine = "\n" };
            var error = new StringWriter { NewLine = "\n" };
            Console.SetOut(output);
            Console.SetError(error);
            try
            {
                var rest = arguments.Skip(1).ToArray();
                var code = arguments[0] switch
                {
                    "schema" => SchemaCommand.Run(rest),
                    "document" => DocumentCommand.Run(rest),
                    "store" => StoreCommand.Run(rest),
                    "check" => CompileCommand.Run(rest, checkOnly: true),
                    _ => CompileCommand.Run(rest)
                };
                return (code, output.ToString(), error.ToString());
            }
            finally
            {
                Console.SetOut(outWriter);
                Console.SetError(errorWriter);
            }
        }
    }
}
