// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Editing;
using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// A finding in a file, which its check names by an absolute path, and the file of its second place.
internal readonly record struct LspFinding(string Path, ToolFinding Finding, string? OtherPath = null);

// What a check gives: its findings and, of scripts, what editor help reads.
internal sealed record LspJudgement(List<LspFinding> Findings, GesScriptAnalysis? Analysis = null);

// Keeps the result of a check while neither what it is asked nor a text that it read changes.
internal sealed class LspMemo<T>(LspTexts texts) where T : class
{
    private object? _key;
    private LspReads? _reads;
    private T? _value;

    internal T Get(object key, Func<T> check)
    {
        if (_value is not null && key.Equals(_key) && _reads!.AreCurrent(texts)) return _value;
        _value = null;
        var reads = new LspReads();
        texts.Reads = reads;
        try
        {
            _value = check();
        }
        finally
        {
            texts.Reads = null;
        }
        (_key, _reads) = (key, reads);
        return _value;
    }

    internal bool Read(string id) => _reads?.Contains(texts, id) == true;

    // The files that the last check read.
    internal IEnumerable<string> Files => _reads?.Files ?? [];
}

// A set of a build file and the last schemas without errors that it gave.
internal sealed class LspSet(string name, LspTexts texts)
{
    // `Set` is null with errors and for a set of optional files of which none exists.
    internal sealed record Loaded(GesSchemaSet? Set, GesSchemaSource[] Sources, List<ToolFinding> Findings, bool HasErrors);

    internal string Name { get; } = name;

    internal LspMemo<Loaded> Memo { get; } = new(texts);

    // The findings of its sets of imports, which only a `schemas` step asks for.
    internal List<ToolFinding>? ImportSets { get; set; }

    internal GesSchemaSet? Set { get; set; }

    internal GesSchemaSource[] Sources { get; set; } = [];

    // Whether the sources have errors, so that `Set` is an older one or, without one, null.
    internal bool HasErrors { get; set; }

    // The names of its sources as they are written now, also with errors.
    internal GesSchemaIndex Index
    {
        get
        {
            if (!ReferenceEquals(_indexed, Written) || _index is null) (_indexed, _index) = (Written, LspShipped.Index(Written));
            return _index;
        }
    }

    internal GesSchemaSource[] Written { get; set; } = [];

    private GesSchemaSource[]? _indexed;
    private GesSchemaIndex? _index;
}

// One check of a step or a set: what `ges build` would do for it in one command, except that a step whose files are programs of their
// own has one check of each.
internal sealed class LspCheck(LspProject project, string label, BuildFile.Step? step, CheckPlan? plan, LspSet? set, List<string> names)
{
    internal LspProject Project { get; } = project;

    // `scripts drones` or `set crew`, as a finding names a check that others do not agree with.
    internal string Label { get; } = label;

    internal BuildFile.Step? Step { get; } = step;

    internal CheckPlan? Plan { get; } = plan;

    internal LspSet? Set { get; } = set;

    // Its files as the commands name them and as absolute paths; a check of stores may read more.
    internal List<string> Names { get; } = names;

    internal List<string> Files { get; } = names.ConvertAll(project.Full);

    internal bool IsDocuments => Step?.Model is GesBuild_Step.GesBuild_Documents;

    internal LspMemo<LspJudgement>? Memo { get; set; }

    // The help for the scripts of the last check, for as long as it and its schemas stand.
    internal (GesScriptAnalysis Analysis, GesSchemaIndex Schemas, GesEditor Editor)? Help { get; set; }
}

// A build file with everything the server knows about it (specs/LanguageServer.md#finding-the-build).
internal sealed class LspProject(string path, LspTexts texts)
{
    private static readonly Dictionary<string, string> NoVariables = [];

    private readonly LspFiles _files = new(System.IO.Path.GetDirectoryName(path)!, texts);
    private readonly LspMemo<BuildReading> _reading = new(texts);
    private readonly LspMemo<List<BuildFile.Diagnostic>> _parameters = new(texts);
    private readonly Dictionary<string, LspSet> _sets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LspMemo<LspJudgement>> _memos = new(StringComparer.Ordinal);
    private BuildFile? _planned;
    private int _generation = -1;
    private BuildInputs? _inputs;
    private List<LspCheck> _checks = [];
    private List<BuildFile.Diagnostic> _errors = [];

    internal string Path { get; } = path;

    internal string Directory { get; } = System.IO.Path.GetDirectoryName(path)!;

    internal string Local => System.IO.Path.Combine(Directory, BuildLocal.FileName);

    internal bool Exists => texts.Find(Path) is not null;

    // The last build file without errors.
    internal BuildFile? File { get; private set; }

    // Whether the build file has errors now, so that `File` is an older one.
    internal bool IsBroken { get; private set; }

    internal List<LspFinding> ReadingFindings { get; private set; } = [];

    // The checks of its steps and sets by the files they name.
    internal IReadOnlyList<LspCheck> Checks => _checks;

    internal string Full(string path) => _files.Full(path);

    // Reads the build file again if it, build.local.gesd or the files it can name have changed.
    internal void Update()
    {
        var reading = _reading.Get("", () => BuildReading.Read(_files, Path, System.IO.Path.GetFileName(Path), Directory, NoVariables));
        IsBroken = reading.File is null;
        ReadingFindings = reading.Findings.ConvertAll(Located);
        if (reading.File is not null) File = reading.File;
        if (File is null || ReferenceEquals(File, _planned) && _generation == texts.Generation) return;
        (_planned, _generation) = (File, texts.Generation);
        Plan(File);
    }

    // Finds the checks. Steps of other systems count as well, those and sets with a variable without a value do not.
    private void Plan(BuildFile file)
    {
        _inputs = new BuildInputs(file, Directory, _files);
        _errors = BuildInputs.MissingVariables(file, file.Steps.ConvertAll(step => step.Index), check: true);
        _checks = [];
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in file.Steps)
            if (step.Set is not null) used.Add(step.Set);
        var below = file.Sets.SelectMany(set => set.With).Select(with => with.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var set in file.Sets)
        {
            if (!used.Contains(set.Name) && below.Contains(set.Name) || IsMissing(file, set.Name)) continue;
            var (sources, errors) = _inputs.Expand(file.SetInputs(set.Name), []);
            // The build reports a pattern without files for the steps that it runs here.
            if (!used.Contains(set.Name) || file.Steps.Exists(step => step.Set == set.Name && step.RunsHere)) _errors.AddRange(errors);
            _checks.Add(new LspCheck(this, "set " + set.Name, null, null, SetNamed(set.Name), sources.ConvertAll(source => _inputs.Show(source.Path))));
        }
        foreach (var step in file.Steps)
        {
            if (step.Missing.Count > 0 || step.Set is not null && IsMissing(file, step.Set)) continue;
            // What a program of a run step reads may not exist yet, and a headers step may need git for its files.
            if (step.Model is GesBuild_Step.GesBuild_Run or GesBuild_Step.GesBuild_Copy or GesBuild_Step.GesBuild_Headers) continue;
            var plan = _inputs.Plan(step);
            // A file that another step writes may not exist yet.
            if (step.RunsHere) _errors.AddRange(plan.Errors.Where(error => !step.Dependencies.Exists(edge => edge.Offset == error.Offset)));
            if (step.Model is not (GesBuild_Step.GesBuild_Scripts or GesBuild_Step.GesBuild_Compile or GesBuild_Step.GesBuild_Documents)) continue;
            var set = step.Set is null ? null : SetNamed(step.Set);
            if (plan.Together || step.Model is GesBuild_Step.GesBuild_Documents) Add(plan.Files);
            else
                foreach (var name in plan.Files) Add([name]);

            void Add(List<string> names)
            {
                if (names.Count == 0) return;
                var key = $"{step.Title}\n{(names.Count == 1 ? names[0] : "")}";
                if (!_memos.TryGetValue(key, out var memo)) _memos[key] = memo = new LspMemo<LspJudgement>(texts);
                _checks.Add(new LspCheck(this, step.Title, step, plan, set, names) { Memo = memo });
            }
        }
    }

    private LspSet SetNamed(string name)
    {
        if (!_sets.TryGetValue(name, out var set)) _sets[name] = set = new LspSet(name, texts);
        return set;
    }

    private static bool IsMissing(BuildFile file, string set) => file.SetChain(set).Any(part => part.Missing.Count > 0);

    // Every finding in the build file apart from reading it: variables without a value, files that match nothing and parameters.
    // It also binds the parameters that the checks of documents take.
    internal List<LspFinding> BuildFindings()
    {
        if (File is not { } file) return ReadingFindings;
        var used = new List<string>();
        foreach (var step in file.Steps)
            if (step.Set is { } set && !used.Contains(set) && !IsMissing(file, set)) used.Add(set);
        var parameters = _parameters.Get((file, _generation), () => _inputs!.BindParameters(used, out _));
        if (IsBroken) return ReadingFindings;
        return [.. _errors.Concat(parameters).DistinctBy(error => (error.Offset, error.Code)).Select(At)];
    }

    private LspFinding At(BuildFile.Diagnostic diagnostic) => new(Path, ToolFinding.Of(diagnostic, System.IO.Path.GetFileName(Path), File!.Source));

    private LspFinding Located(ToolFinding finding)
        => new(finding.Path is { } name ? Full(name) : finding.File is { } file ? Full(file) : Path, finding, (finding.Other?.Path ?? finding.Related?.SourceName) is { Length: > 0 } other ? Full(other) : null);

    // Loads the schemas of a set and gives their findings. Schemas with errors leave the last ones without errors in use.
    internal List<LspFinding> CheckSet(LspCheck check)
    {
        var set = check.Set!;
        var loaded = set.Memo.Get(string.Join('\n', check.Names), () => Load(check));
        set.HasErrors = loaded.HasErrors;
        if (loaded.Sources.Length > 0 || check.Names.Count == 0) set.Written = loaded.Sources;
        if (!loaded.HasErrors && !ReferenceEquals(loaded.Set, set.Set)) (set.Set, set.Sources, set.ImportSets) = (loaded.Set, loaded.Sources, null);
        if (loaded.Set is null || !File!.Steps.Exists(step => step.Set == set.Name && step.Model is GesBuild_Step.GesBuild_Schemas)) return loaded.Findings.ConvertAll(Located);
        set.ImportSets ??= loaded.Set.CheckImportSets(ToolBuiltinSchemas.Cli).Select(finding => ToolFinding.Of(finding, finding.SourceLocation?.SourceName)).ToList();
        return set.ImportSets.ConvertAll(Located);
    }

    private LspSet.Loaded Load(LspCheck check)
    {
        // A file that is missing leaves the set incomplete, which the build file's findings say.
        var incomplete = _inputs!.Expand(File!.SetInputs(check.Set!.Name), []).Errors.Count > 0;
        if (check.Names.Count == 0) return new LspSet.Loaded(null, [], [], incomplete);
        string? active = null;
        try
        {
            var sources = ToolSchemas.Read(_files, check.Names, ref active);
            if (incomplete) return new LspSet.Loaded(null, sources, [], true);
            try
            {
                return new LspSet.Loaded(ToolBuiltinSchemas.Parse(sources), sources, [], false);
            }
            catch (GesSchemaException exception)
            {
                return new LspSet.Loaded(null, sources, [.. ToolSchemas.Findings(exception).Select(finding => finding.Path == "schema" && finding.Line == 0 ? finding with { Path = null, File = sources[0].Name } : finding)], true);
            }
        }
        catch (DecoderFallbackException exception)
        {
            return new LspSet.Loaded(null, [], [ToolFinding.Of(exception, active!)], true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new LspSet.Loaded(null, [], [ToolFinding.Of(exception, active!)], true);
        }
    }

    // Whether the check of a step waits for schemas that never were without errors, so that its files are judged alone.
    internal static bool LacksSchemas(LspCheck check) => check.Set is { HasErrors: true, Set: null };

    // The findings of a check of scripts or documents.
    internal List<LspFinding> Check(LspCheck check) => Judge(check).Findings;

    internal LspJudgement Judge(LspCheck check)
    {
        var set = check.Set is { Set: not null } ? check.Set : null;
        // The parameters are bound by now.
        var parameters = set is { Name: var name } && _inputs!.Parameters.TryGetValue(name, out var values) ? values.Select(value => value.Key + "=" + value.Value).ToList() : [];
        return check.Memo!.Get((File, set?.Set, string.Join('\n', check.Names), string.Join('\n', parameters)),
            () => check.IsDocuments ? new LspJudgement(CheckDocuments(check, set, parameters)) : CheckScripts(check, set));
    }

    private List<LspFinding> CheckDocuments(LspCheck check, LspSet? set, List<string> parameters)
    {
        var findings = new List<LspFinding>();
        var schemas = set is null ? null : new ToolDocumentSchemas(_files, set.Sources, set.Set);
        if (schemas?.BindParameters(parameters) is { } unbound) findings.Add(AtStep(check, unbound));
        var result = ToolDocumentChecks.Check(_files, check.Names, schemas, null, check.Plan!.Stores.ConvertAll(store => store[1..]));
        findings.AddRange(result.Findings.Select(Located));
        if (result.Usage is { } usage) findings.Add(AtStep(check, new ToolFinding(null, "cli.usage", usage)));
        return findings;
    }

    private LspJudgement CheckScripts(LspCheck check, LspSet? set)
    {
        var plan = check.Plan!;
        // An empty text in a list says only that the list is there.
        var imports = plan.Imports?.FindAll(entry => !string.IsNullOrWhiteSpace(entry));
        var open = plan.Open?.FindAll(entry => !string.IsNullOrWhiteSpace(entry));
        var level = plan.Messages switch { GesBuild_Messages.Off => GesMessageStrictness.Off, GesBuild_Messages.Error => GesMessageStrictness.Error, _ => GesMessageStrictness.Warn };
        var debug = check.Step!.Model is GesBuild_Step.GesBuild_Compile { Value.Debug: false } ? GesDebugInfoOptions.None : GesDebugInfoOptions.All;
        string? active = null;
        try
        {
            var builder = ToolSchemas.Builder(set is null && imports is null ? null : new ToolSchemaSet(set?.Set, imports, open), level, isRun: false).WithDebugInfo(debug);
            CompileReport.AddScripts(builder, _files, check.Names, ref active);
            builder.KeepAnalysis = true;
            var validation = builder.Validate();
            return new LspJudgement([.. CompileReport.Check(builder, validation).Select(finding => Located(check, finding))], validation.Analysis);
        }
        catch (DecoderFallbackException exception)
        {
            return new LspJudgement([Located(ToolFinding.Of(exception, active!))]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new LspJudgement([Located(ToolFinding.Of(exception, active!))]);
        }
        catch (ArgumentException exception)
        {
            return new LspJudgement([AtStep(check, new ToolFinding(null, "cli.usage", exception.Message))]);
        }
    }

    // A finding of a compilation: in a source, in a schema, or at the entry of `imports` or `open` that it is about.
    private LspFinding Located(LspCheck check, GesDiagnostic finding)
    {
        var place = finding.SourceLocation;
        var entries = place is { SourceId: null, SourceName: "imports" } ? check.Step!.Imports : place is { SourceId: null, SourceName: "open" } ? check.Step!.Open : null;
        if (entries is null)
            return place is not null && (check.Names.Contains(place.SourceName) || check.Set is { } set && Array.Exists(set.Sources, source => source.Name == place.SourceName)) ? Located(ToolFinding.Of(finding, place.SourceName))
                : AtStep(check, ToolFinding.Of(finding, null));
        entries = entries.FindAll(entry => !string.IsNullOrWhiteSpace(entry.Value));
        var index = (place!.Line ?? 0) - 1;
        return index < 0 || index >= entries.Count ? AtStep(check, ToolFinding.Of(finding, null)) : AtOffset(entries[index].Offset, ToolFinding.Of(finding, null));
    }

    private LspFinding AtStep(LspCheck check, ToolFinding finding) => AtOffset(check.Step!.Offset, finding);

    private LspFinding AtOffset(int offset, ToolFinding finding)
    {
        var place = At(new BuildFile.Diagnostic(offset, finding.Code, finding.Message)).Finding;
        return new LspFinding(Path, place with { IsWarning = finding.IsWarning });
    }

    // The findings of a file without the header that a step asks for. What git tracks is left to the build.
    internal IEnumerable<LspFinding> CheckHeaders(string path, string text)
    {
        foreach (var step in HeaderSteps(path, withTracked: false))
            if (MissingHeader(step, text) is { } missing)
                yield return new LspFinding(path, new ToolFinding(BuildGlob.Relative(Directory, path), missing.Code, missing.Message));
    }

    internal static bool LacksHeader(BuildFile.Step step, string text) => MissingHeader(step, text) is not null;

    private static (string Code, string Message)? MissingHeader(BuildFile.Step step, string text)
        => BuildInputs.HeaderFinding(Encoding.UTF8.GetBytes(text), BuildInputs.HeaderLines(step), ((GesBuild_Step.GesBuild_Headers)step.Model).Value.Within);

    // The headers steps whose files a path matches, those with `tracked` only if asked for.
    internal IEnumerable<BuildFile.Step> HeaderSteps(string path, bool withTracked)
    {
        if (File is not { } file) return [];
        var relative = BuildGlob.Relative(Directory, path);
        var absolute = path.Replace('\\', '/');
        return file.Steps.Where(step => step.Model is GesBuild_Step.GesBuild_Headers { Value: var headers } && (withTracked || !headers.Tracked) && step.Missing.Count == 0
                                        && step.Files.Exists(input => Matches(input.Pattern)) && !step.Exclude.Exists(Matches));

        bool Matches(string pattern) => BuildGlob.Matches(pattern, System.IO.Path.IsPathRooted(pattern) ? absolute : relative);
    }
}
