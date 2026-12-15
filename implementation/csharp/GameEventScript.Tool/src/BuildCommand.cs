// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// `build`: reads and checks a build file (specs/Build.md#running-a-build), selects its targets or steps with everything
// they depend on, orders them, and runs each CLI step in process through the command it names; `--plan` prints those
// commands instead, `--check` compares what the steps would write with the files.
internal static class BuildCommand
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private const string HelpText = """
Usage:
  dotnet ges build [<build.gesd>] [<target|step> ...] [--check | --plan] [--keep-going] [--param [<set>.]<name>=<literal> ...]

Options:
  --check             Write nothing: compare what each step would write with its files and run the
                      checks; outdated files fail the build. Implies --keep-going.
  --plan              Print the commands that the steps run, one 'ges' line each, without running them.
  --keep-going        After a failed step, go on with the steps that do not depend on it.
  --param <n>=<v>     Bind the parameter n of every selected set whose sources declare it to the literal v;
                      <set>.<n>=<v> binds it in that set only. Repeatable.
  -h, --help          Show this help.

The build file is the argument ending in .gesd, otherwise build.gesd in the current directory.
Its document check runs first, then the build validation; every error of either stops the
build before a step runs. Without a target or step, the target default is built, or every
step if there is none. A name is looked up as a target first, then as a step; the build
selects its steps and everything they depend on, and runs them in dependency order, ties in
file order. Paths in the file are relative to it; the CLI prints them relative to the current
directory. run and copy steps and variables are not supported yet (build.unsupported).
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
        var parameters = new List<string>();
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
            else if (argument == "--param")
            {
                if (index + 1 == arguments.Length) return UsageError("Specify name=literal after --param.");
                var parameter = arguments[++index];
                if (parameter.IndexOf('=') <= 0) return UsageError("A parameter is written [set.]name=literal.");
                parameters.Add(parameter);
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

        var current = Directory.GetCurrentDirectory();
        var fullPath = Path.GetFullPath(path ?? "build.gesd");
        var display = BuildGlob.Relative(current, fullPath);
        string text;
        try
        {
            if (!File.Exists(fullPath))
            {
                Console.Error.WriteLine($"{display}: error build.notFound: The build file does not exist.");
                return 1;
            }
            text = StrictUtf8.GetString(File.ReadAllBytes(fullPath));
        }
        catch (DecoderFallbackException exception)
        {
            Console.Error.WriteLine($"{display}: error cli.invalidEncoding: {exception.Message}");
            return 1;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error cli.io: {exception.Message}");
            return 1;
        }

        if (!CheckDocument(display, text)) return 1;
        var file = BuildFile.Read(text);
        var context = new Context(file, display, Path.GetDirectoryName(fullPath)!, current, check, keepGoing || check);
        if (context.Report(file.Diagnostics)) return 1;

        var selection = Select(file, names, out var title, out var unknown);
        if (unknown is not null)
        {
            Console.Error.WriteLine($"error build.unknownTarget: {display} declares no target or step '{unknown}'.");
            return 2;
        }
        var diagnostics = new List<BuildFile.Diagnostic>();
        foreach (var index in selection)
        {
            var step = file.Steps[index];
            if (step.RunsHere && !step.IsCliStep)
                diagnostics.Add(new BuildFile.Diagnostic(step.Offset, "build.unsupported", $"{step.Title}: {step.Kind} steps are not supported yet; this version runs the CLI's own steps only."));
        }
        if (context.Report(diagnostics)) return 1;
        var parameterResult = context.BindParameters(selection, parameters);
        if (parameterResult != 0) return parameterResult;

        return plan ? context.Plan(selection) : context.Build(selection, title);
    }

    // Checks the build file against the built-in schema and reports the first error as `document check` does.
    private static bool CheckDocument(string display, string text)
    {
        var header = ToolDocumentSchemas.Header(text);
        if (header.Kind == GesDocumentSchemaSyntax.Type && header.Name == "GesBuild") return ToolDocumentSchemas.Builtin.Check(display, text, header);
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
    private static List<int> Select(BuildFile file, List<string> names, out string title, out string? unknown)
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
    private sealed class Context(BuildFile file, string display, string directory, string current, bool check, bool keepGoing)
    {
        // The values of each set's parameters by name, as literals: the set's own over those of the sets it builds on, under
        // the values of --param.
        private readonly Dictionary<string, SortedDictionary<string, string>> _parameters = new(StringComparer.Ordinal);
        private string? _temporary;

        // Prints diagnostics in file order as `path(line,column): error code: message`; whether there were any.
        internal bool Report(List<BuildFile.Diagnostic> diagnostics)
        {
            foreach (var diagnostic in diagnostics.OrderBy(diagnostic => diagnostic.Offset)) Console.Error.WriteLine(Format(diagnostic));
            return diagnostics.Count > 0;
        }

        private string Format(BuildFile.Diagnostic diagnostic)
        {
            var (line, column) = file.Location(diagnostic.Offset);
            return $"{display}({line},{column}): error {diagnostic.Code}: {diagnostic.Message}";
        }

        // A path relative to the build file as the commands and reports see it: relative to the current directory, with
        // `./` before a name that starts with `-`.
        private string Show(string relative)
        {
            var shown = BuildGlob.Relative(current, BuildGlob.Join(directory, relative));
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
                var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (var set in Chain(name))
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

        // The set and the sets it builds on, those first.
        private List<BuildFile.Set> Chain(string name)
        {
            var chain = new List<BuildFile.Set>();
            Visit(name);
            return chain;

            void Visit(string current)
            {
                if (file.FindSet(current) is not { } set || chain.Contains(set)) return;
                foreach (var (with, _) in set.With) Visit(with);
                chain.Add(set);
            }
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
                    if (syntax.Error is not null) return null;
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
        private static string? TypeError(string name, string? literal, string kind, (GesSchemaTypeSyntax Type, string Source) declaration)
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

        private static string SkipLine(BuildFile.Step step) => $"skip {step.Title}: only on {BuildFile.Join(step.Systems!)}.";

        // An argument as a POSIX shell reads it: bare when it holds only safe characters, else in single quotes.
        private static string Quote(string argument)
        {
            if (argument.Length > 0 && argument.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or '.' or '/' or ':' or '=' or '@' or '%' or '+' or ','))
                return argument;
            return "'" + argument.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
        }

        // Runs the selected steps in order and prints a line per step and the summary.
        internal int Build(List<int> selection, string title)
        {
            var stopwatch = Stopwatch.StartNew();
            Console.WriteLine($"{(check ? "Check" : "Build")} {display}, {title}: {Count(selection.Count, "step")}.");
            var outcomes = new Dictionary<int, Outcome>();
            var failed = new List<string>();
            var outdated = new List<string>();
            var skipped = 0;
            var done = 0;
            var stopped = false;
            try
            {
                foreach (var index in selection)
                {
                    var step = file.Steps[index];
                    if (stopped || step.Dependencies.Exists(edge => outcomes.TryGetValue(edge.Step, out var outcome) && outcome == Outcome.Failed))
                    {
                        outcomes[index] = Outcome.Failed;
                        continue;
                    }
                    if (!step.RunsHere)
                    {
                        Console.WriteLine(SkipLine(step));
                        outcomes[index] = Outcome.Done;
                        skipped++;
                        continue;
                    }
                    var outcome = RunStep(step);
                    outcomes[index] = outcome;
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
                if (_temporary is not null && Directory.Exists(_temporary)) Directory.Delete(_temporary, recursive: true);
            }
            var notRun = selection.Count - done - skipped - failed.Count - outdated.Count;
            if (failed.Count == 0 && outdated.Count == 0)
            {
                var seconds = stopwatch.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                Console.WriteLine($"{(check ? "Checked" : "Built")} {title}: {Count(done, "step")} done{(skipped > 0 ? $", {skipped} skipped" : "")} ({seconds} s).");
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
                    invocations.Add(new Invocation(arguments, BuildGlob.Normalize(layout.Output), printed: true));
                    break;
                }
                case GesBuild_Step.GesBuild_Hash { Value: var hash }:
                {
                    var arguments = new List<string> { "schema", "hash" };
                    arguments.AddRange(setFiles);
                    arguments.AddRange(["--root", hash.Root]);
                    AddParameters(arguments, step, setFiles, null, hash.Root);
                    invocations.Add(new Invocation(arguments, BuildGlob.Normalize(hash.Output), printed: true, redirect: true));
                    break;
                }
                case GesBuild_Step.GesBuild_Schemas:
                    invocations.Add(new Invocation(["schema", "check", .. setFiles, "-q"]));
                    break;
                case GesBuild_Step.GesBuild_Documents { Value: var documents }:
                    invocations.Add(new Invocation(["document", "check", .. files, .. schemas, .. Stores(documents.Stores), "-q"]));
                    break;
                case GesBuild_Step.GesBuild_Scripts { Value: var scripts }:
                    if (scripts.Together) invocations.Add(new Invocation(["check", .. files, .. schemas, "-q"]));
                    else foreach (var source in files) invocations.Add(new Invocation(["check", source, .. schemas, "-q"]));
                    break;
                case GesBuild_Step.GesBuild_Compile { Value: var compile }:
                {
                    var options = new List<string>(schemas);
                    if (!compile.Debug) options.Add("--no-debug");
                    options.Add("-q");
                    if (compile.Together) invocations.Add(new Invocation(["compile", .. files, .. options], BuildGlob.Normalize(compile.Output!)));
                    else
                        foreach (var input in inputs)
                        {
                            var below = input.Base == "." ? input.Path : input.Path[(input.Base.Length + 1)..];
                            var stem = below.LastIndexOf('.') > below.LastIndexOf('/') ? below[..below.LastIndexOf('.')] : below;
                            invocations.Add(new Invocation(["compile", Show(input.Path), .. options], BuildGlob.Normalize(compile.Folder! + "/" + stem + ".gesb")));
                        }
                    break;
                }
                case GesBuild_Step.GesBuild_Export { Value: var export }:
                    invocations.Add(new Invocation(["store", "export", .. files, .. schemas, .. Stores(export.Stores)], BuildGlob.Normalize(export.Output)));
                    break;
            }
            return invocations;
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
                set = ToolBuiltinSchemas.Parse(setFiles.ConvertAll(source => new GesSchemaSource(source, StrictUtf8.GetString(File.ReadAllBytes(source)))).ToArray());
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
            if (model && (generate.Bindings ?? defaults?.Bindings ?? false)) arguments.Add("--bindings");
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
            if (generate.Output is { } output) return new Invocation(arguments, BuildGlob.Normalize(output), printed: true);
            arguments.AddRange(["-d", Show(BuildGlob.Normalize(generate.Folder!))]);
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
            var warnings = new StringBuilder();
            var failures = new StringBuilder();
            var outdated = new List<string>();
            var written = 0;
            var removed = 0;
            var failed = false;
            Dictionary<string, byte[]>? before = null;
            string? folder = null;
            if (step.Model is GesBuild_Step.GesBuild_Generate { Value.Folder: { } generated })
            {
                folder = BuildGlob.Join(directory, BuildGlob.Normalize(generated));
                before = Snapshot(folder);
            }
            var outputs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var invocation in invocations)
            {
                if (invocation.Output is { } duplicate && !outputs.Add(duplicate))
                {
                    failures.Append(Format(new BuildFile.Diagnostic(step.FilesOffset, "build.outputConflict", $"{step.Title} writes '{duplicate}' for two of its files."))).Append('\n');
                    failed = true;
                    continue;
                }
                var arguments = invocation.Arguments;
                string? temporary = null;
                if (invocation.Output is not null && !invocation.Printed)
                {
                    _temporary ??= Path.Combine(Path.GetTempPath(), "ges-build-" + Guid.NewGuid().ToString("N"));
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
                        failures.Append(error);
                        failed = true;
                    }
                    continue;
                }
                warnings.Append(error);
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
            if (failed)
            {
                Console.Error.Write(warnings.ToString());
                Console.Error.Write(failures.ToString());
                Console.Error.WriteLine($"{step.Title}: failed.");
                return Outcome.Failed;
            }
            Console.Error.Write(warnings.ToString());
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
                var shown = Show(BuildGlob.Normalize(((GesBuild_Step.GesBuild_Generate)step.Model).Value.Folder!));
                report = written == 0 && removed == 0 ? $"{shown} unchanged ({Count(after.Count, "file")})"
                    : $"{Count(written, "file")} written to {shown}{(removed > 0 ? $", {removed} removed" : "")}";
            }
            else report = step.Model switch
            {
                GesBuild_Step.GesBuild_Schemas => $"{Count(schemaCount, "schema")} checked",
                GesBuild_Step.GesBuild_Documents => $"{Count(fileCount, "document")} checked",
                GesBuild_Step.GesBuild_Scripts { Value.Together: true } => $"{Count(fileCount, "file")} checked as one program",
                GesBuild_Step.GesBuild_Scripts => $"{Count(invocations.Count, "program")} checked",
                GesBuild_Step.GesBuild_Compile { Value: { Together: false, Folder: { } target } } => written == 0
                    ? $"{Show(BuildGlob.Normalize(target))} unchanged ({Count(invocations.Count, "file")})"
                    : $"{Count(written, "file")} written to {Show(BuildGlob.Normalize(target))}",
                _ => $"{Show(invocations[0].Output!)} {(written == 0 ? "unchanged" : "written")}"
            };
            Console.WriteLine($"{step.Title}: {report}.");
            return Outcome.Done;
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
