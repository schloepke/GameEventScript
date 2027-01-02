// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// What a check of a build file's step takes: `ges build` turns it into the arguments of a command, the language server into the
// same check of the texts in its editor. Paths are as the commands see them, and errors are file entries that match nothing.
internal sealed class CheckPlan(BuildFile.Step step)
{
    internal BuildFile.Step Step { get; } = step;

    // The schema sources of the step's set and the parameter values, `name=literal`, that its documents are checked with.
    internal List<string> Schemas { get; set; } = [];

    internal List<string> Parameters { get; set; } = [];

    // The files with what their entries matched, and how the commands name them.
    internal List<BuildGlob.Match> Inputs { get; set; } = [];

    internal List<string> Files { get; set; } = [];

    // The handle types of `--store`, each with its `@`.
    internal List<string> Stores { get; set; } = [];

    // What the sources import and may import, null without the field, and the level, null where the file leaves it to the commands.
    internal List<string>? Imports { get; set; }

    internal List<string>? Open { get; set; }

    internal GesBuild_Messages? Messages { get; set; }

    // Whether the files are one program.
    internal bool Together { get; set; }

    internal List<BuildFile.Diagnostic> Errors { get; } = [];
}

// What the steps of a build file read, without running one: the paths, the sets with their parameters, and the plan of each check.
// `current` is the directory that shown paths are relative to.
internal sealed class BuildInputs(BuildFile file, string current, ToolFiles files)
{
    // The values of each set's parameters by name, as literals: the set's own over those of the sets it builds on, under
    // the values of --param.
    internal Dictionary<string, SortedDictionary<string, string>> Parameters { get; } = new(StringComparer.Ordinal);

    // The directory that shown paths are relative to: the current one, and the build file's while a key is computed, so
    // that a key does not depend on where the build runs.
    internal string From { get; set; } = current;

    // A path relative to the build file as the commands and reports see it: relative to the current directory, with
    // `./` before a name that starts with `-`.
    internal string Show(string relative)
    {
        var shown = BuildGlob.Relative(From, BuildGlob.Join(file.Directory, relative));
        return shown.StartsWith('-') ? "./" + shown : shown;
    }

    // The files of entries below the build file's directory, less the excluded ones, each once in entry order with the
    // literal directory of the pattern that matched it; an entry that matches nothing is build.noMatch unless optional.
    // A plan keeps an entry that matches nothing yet as written, since an earlier step may write the file.
    internal (List<BuildGlob.Match> Files, List<BuildFile.Diagnostic> Errors) Expand(List<BuildFile.Input> inputs, List<string> exclude, bool plan = false)
    {
        var found = new List<BuildGlob.Match>();
        var errors = new List<BuildFile.Diagnostic>();
        foreach (var input in inputs)
        {
            var matches = files.Expand(file.Directory, input.Pattern);
            if (matches.Count == 0 && !input.Optional && plan) matches.Add(BuildGlob.Normalize(input.Pattern));
            else if (matches.Count == 0 && !input.Optional)
                errors.Add(new BuildFile.Diagnostic(input.Offset, "build.noMatch", $"'{input.Pattern}' matches no file; write [optional: '{input.Pattern}'] if it may be missing."));
            var literalBase = BuildGlob.LiteralBase(input.Pattern);
            foreach (var match in matches)
                if (!found.Exists(other => other.Path == match) && !exclude.Exists(pattern => BuildGlob.Matches(pattern, match))) found.Add(new BuildGlob.Match(match, literalBase));
        }
        return (found, errors);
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

    // Types the parameters that these sets give (specs/Build.md#parameters): each must be declared by a source of the set with the
    // kind and unit of its literal. The errors, one per position, are those of the values in the file; `declared` has the
    // declarations of each set.
    internal List<BuildFile.Diagnostic> BindParameters(List<string> sets, out Dictionary<string, Dictionary<string, (GesSchemaTypeSyntax Type, string Source)>?> declared)
    {
        declared = new(StringComparer.Ordinal);
        var diagnostics = new List<BuildFile.Diagnostic>();
        foreach (var name in sets)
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
            Parameters[name] = values;
        }
        return diagnostics.DistinctBy(diagnostic => diagnostic.Offset).ToList();
    }

    // The parameters that the sources of a set declare, with their kind and source; null when a source is missing or
    // unreadable, so that its step reports that when it runs.
    private Dictionary<string, (GesSchemaTypeSyntax Type, string Source)>? Declarations(string set)
    {
        var declarations = new Dictionary<string, (GesSchemaTypeSyntax, string)>(StringComparer.Ordinal);
        var (sources, errors) = Expand(file.SetInputs(set), []);
        if (errors.Count > 0) return null;
        try
        {
            foreach (var source in sources)
            {
                var syntax = GesSchemaSourceReader.Read(files.Read(BuildGlob.Join(file.Directory, source.Path)));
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

    // What the check of a step takes. Every kind of step has its set and files, scripts and compile steps also imports and a level,
    // documents and export steps also stores.
    internal CheckPlan Plan(BuildFile.Step step, bool plan = false)
    {
        var check = new CheckPlan(step);
        if (step.Set is not null)
        {
            var (sources, errors) = Expand(file.SetInputs(step.Set), [], plan);
            check.Errors.AddRange(errors);
            check.Schemas = sources.ConvertAll(source => Show(source.Path));
            // Without schemas nothing takes a parameter.
            if (sources.Count > 0 && Parameters.TryGetValue(step.Set, out var values))
                foreach (var (name, literal) in values) check.Parameters.Add(name + "=" + literal);
        }
        if (step.Files.Count > 0)
        {
            var (found, errors) = Expand(step.Files, step.Exclude, plan);
            check.Errors.AddRange(errors);
            check.Inputs = found;
            if (errors.Count == 0 && found.Count == 0)
                check.Errors.Add(NoFiles(step));
            check.Files = found.ConvertAll(input => Show(input.Path));
        }
        check.Imports = step.Imports?.ConvertAll(entry => entry.Value);
        check.Open = step.Open?.ConvertAll(entry => entry.Value);
        check.Messages = step.Messages ?? file.Model.Defaults?.Messages;
        check.Together = step.Model is GesBuild_Step.GesBuild_Scripts { Value.Together: true } or GesBuild_Step.GesBuild_Compile { Value.Together: true };
        var stores = step.Model switch
        {
            GesBuild_Step.GesBuild_Documents { Value: var documents } => documents.Stores,
            GesBuild_Step.GesBuild_Export { Value: var export } => export.Stores,
            _ => null
        };
        foreach (var store in stores ?? []) check.Stores.Add(store.StartsWith('@') ? store : "@" + store);
        return check;
    }

    internal static BuildFile.Diagnostic NoFiles(BuildFile.Step step) => new(step.FilesOffset, "build.noMatch", $"The files of {step.Title} match no file that exclude leaves.");

    // Why a file does not hold the header of a headers step, or null: of its first lines, those that hold any header line must be as
    // many as the header has and hold one each, in order. Lines end at `\n`, `\r\n` or `\r`; the texts compare byte by byte.
    internal static (string Code, string Message)? HeaderFinding(ReadOnlySpan<byte> bytes, List<byte[]> lines, long within)
    {
        if (!System.Text.Unicode.Utf8.IsValid(bytes)) return ("cli.invalidEncoding", "Expected valid UTF-8.");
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
        if (missing >= 0) return ("build.missingHeader", $"'{Encoding.UTF8.GetString(lines[missing])}' is missing in {FirstLines(within)}.");
        return ordered && count == lines.Count ? null : ("build.missingHeader", $"The header lines do not stand once each and in order in {FirstLines(within)}.");
    }

    internal static List<byte[]> HeaderLines(BuildFile.Step step) => step.Lines.ConvertAll(line => Encoding.UTF8.GetBytes(line.Value));

    internal static string FirstLines(long within) => within == 1 ? "the first line" : $"the first {within} lines";
}
