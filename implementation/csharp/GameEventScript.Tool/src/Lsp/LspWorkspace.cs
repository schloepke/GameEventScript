// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Editing;
using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// A finding as the editor shows it, with places in lines and UTF-16 units from 0.
internal sealed record LspDiagnostic(int Line, int Character, int EndLine, int EndCharacter, int Severity, string Code, string Message)
{
    internal const int Error = 1;
    internal const int Warning = 2;
    internal const int Information = 3;

    // A second place: the file, the place and what stands there.
    public (string Path, int Line, int Character, int EndLine, int EndCharacter, string Message)? Related { get; init; }
}

// How an open document is checked, for the status bar: the state, the build files and checks, and a sentence.
internal sealed record LspStatus(string State, string Message)
{
    internal List<string> BuildFiles { get; init; } = [];

    internal List<string> Checks { get; init; } = [];
}

// The result of one pass: the findings of each file by its path, those of documents without a file by URI, and the state of each
// open document.
internal sealed class LspResult
{
    internal Dictionary<string, (string Path, List<LspDiagnostic> Findings)> Files { get; } = new(LspPaths.Comparer);

    internal Dictionary<string, List<LspDiagnostic>> Untitled { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, LspStatus> Status { get; } = new(StringComparer.Ordinal);
}

// Finds the build files of the open documents and checks them as their steps do (specs/LanguageServer.md).
internal sealed partial class LspWorkspace(LspTexts texts)
{
    // How far up a file's build file is searched outside every folder of the workspace.
    private const int MaxLevels = 32;

    private const string BuildFileName = "build.gesd";

    private readonly Dictionary<string, LspProject> _projects = new(LspPaths.Comparer);

    // The findings of files that no step names, which are judged alone.
    private readonly Dictionary<string, (string Text, List<LspFinding> Findings)> _alone = new(LspPaths.Comparer);

    // The folders of the workspace and the build files found in them.
    internal List<string> Folders { get; } = [];

    internal HashSet<string> Known { get; } = new(LspPaths.Comparer);

    // Whether the folders are still being searched for build files.
    internal bool IsSearching { get; set; }

    // Starts again without anything kept, after an error of the server itself.
    internal void Forget()
    {
        _projects.Clear();
        _alone.Clear();
        _aloneHelp = null;
    }

    private LspProject? Project(string path)
    {
        var id = texts.Paths.Id(path);
        if (!_projects.TryGetValue(id, out var project)) _projects[id] = project = new LspProject(path, texts);
        if (!project.Exists)
        {
            _projects.Remove(id);
            return null;
        }
        project.Update();
        return project;
    }

    // Checks everything that the open documents need, or throws OperationCanceledException as soon as `isOutdated` says that the
    // result would be: what was checked until then is kept.
    internal LspResult Check(Func<bool> isOutdated)
    {
        var pass = new Pass(texts);
        var members = new List<(LspDocument Document, List<LspCheck> Checks)>();
        var active = new List<LspProject>();
        foreach (var document in texts.Documents)
        {
            Step();
            if (document.Path is null) continue;
            var checks = new List<LspCheck>();
            if (IsBuildFile(document.Path, out var build))
            {
                if (Project(build) is { } own) Activate(own);
            }
            else checks = Find(document.Path, Activate);
            foreach (var check in checks) Activate(check.Project);
            members.Add((document, checks));
        }

        foreach (var project in active)
        {
            Step();
            pass.AddBuild(project.BuildFindings());
            foreach (var check in project.Checks)
            {
                if (check.Step is not null) continue;
                Step();
                pass.Add(check, project.CheckSet(check));
            }
        }

        foreach (var (document, checks) in members)
        {
            foreach (var check in checks)
            {
                if (check.Step is null || LspProject.LacksSchemas(check)) continue;
                Step();
                pass.Add(check, check.Project.Check(check));
            }
            if (document.Language is "ges" or "gess" or "gesd" && !IsBuildFile(document.Path!, out _) && !checks.Exists(check => check.Step is null || !LspProject.LacksSchemas(check)))
            {
                Step();
                pass.AddAlone(document.Path!, Alone(document));
                if (checks.Count == 0 && !IsSearching) pass.AddAlone(document.Path!, [new LspFinding(document.Path!, new ToolFinding(null, "", NoStep(document.Path!)))], isInformation: true);
            }
            foreach (var project in Headers(document.Path!, checks)) pass.AddAlone(document.Path!, project.CheckHeaders(document.Path!, document.Text));
        }

        var result = pass.Finish();
        foreach (var document in texts.Documents)
        {
            if (document.Path is not null) continue;
            Step();
            result.Untitled[document.Uri] = Alone(document).ConvertAll(finding => Pass.Convert(finding, document.Lines, texts));
            result.Status[document.Uri] = new LspStatus("noFile", "A text without a file is checked alone");
        }
        foreach (var (document, checks) in members) result.Status[document.Uri] = Status(document, checks);
        return result;

        void Activate(LspProject project)
        {
            if (!active.Contains(project)) active.Add(project);
        }

        void Step()
        {
            if (isOutdated()) throw new OperationCanceledException();
        }
    }

    // Whether a file is a build file or the file of variables beside one.
    private static bool IsBuildFile(string path, out string build)
    {
        var name = Path.GetFileName(path);
        build = Path.Join(Path.GetDirectoryName(path), BuildFileName);
        return LspPaths.Comparer.Equals(name, BuildFileName) || LspPaths.Comparer.Equals(name, BuildLocal.FileName);
    }

    // The build files in the folders above a file, the nearest first: up to the folder of the workspace that holds it, or without one
    // up to the root.
    private List<LspProject> Above(string path)
    {
        var found = new List<LspProject>();
        AddAbove(path);
        if (found.Count == 0 && texts.Paths.Id(path) is var resolved && resolved != path) AddAbove(resolved);
        return found;

        void AddAbove(string file)
        {
            var folder = Path.GetDirectoryName(file);
            var limit = Folders.Where(candidate => LspPaths.IsBelow(file, candidate)).MaxBy(candidate => candidate.Length);
            for (var level = 0; folder is not null && (limit is not null || level < MaxLevels); level++)
            {
                if (Project(Path.Join(folder, BuildFileName)) is { } project) found.Add(project);
                if (limit is not null && LspPaths.Comparer.Equals(folder, limit)) break;
                folder = Path.GetDirectoryName(folder);
            }
        }
    }

    // The checks that name a file: those of the nearest build file above it that has one, else those of every known build file. A
    // document that none names may be one that the stores of a step import. `broken` gets each build file above it that
    // could not be read yet, so that its findings are shown.
    private List<LspCheck> Find(string path, Action<LspProject> broken)
    {
        var id = texts.Paths.Id(path);
        var above = Above(path);
        foreach (var project in above)
        {
            if (project.File is null) broken(project);
            if (Naming(project) is { Count: > 0 } checks) return checks;
        }
        var others = Known.Order(StringComparer.Ordinal).Select(Project).OfType<LspProject>().Where(project => !above.Contains(project)).ToList();
        var found = others.SelectMany(Naming).ToList();
        if (found.Count > 0 || !path.EndsWith(".gesd", StringComparison.OrdinalIgnoreCase)) return found;
        foreach (var project in above)
            if (Importing(project) is { Count: > 0 } checks) return checks;
        return others.SelectMany(Importing).ToList();

        List<LspCheck> Naming(LspProject project) => project.Checks.Where(check => check.Files.Exists(file => LspPaths.Comparer.Equals(texts.Paths.Id(file), id))).ToList();

        List<LspCheck> Importing(LspProject project)
        {
            var importing = new List<LspCheck>();
            foreach (var check in project.Checks)
            {
                if (!check.IsDocuments) continue;
                if (check.Set is { } set && project.Checks.FirstOrDefault(other => other.Step is null && other.Set == set) is { } schemas) project.CheckSet(schemas);
                project.BuildFindings();
                if (LspProject.LacksSchemas(check)) continue;
                project.Check(check);
                if (check.Memo!.Read(id)) importing.Add(check);
            }
            return importing;
        }
    }

    // The build files whose headers steps judge a file: those that check it, and the nearest one above it that has such a step.
    private IEnumerable<LspProject> Headers(string path, List<LspCheck> checks)
    {
        var projects = checks.Select(check => check.Project).ToList();
        if (Above(path).Find(project => project.File?.Steps.Exists(step => step.Model is GesBuild_Step.GesBuild_Headers) == true) is { } nearest) projects.Add(nearest);
        return projects.Distinct();
    }

    private string NoStep(string path)
    {
        var above = Above(path);
        return above.Count == 0 && Known.Count == 0 ? "No build.gesd checks this file" : $"No step of {(above.Count > 0 ? Shown(above[0].Path) : BuildFileName)} checks this file";
    }

    // A build file as its name, or with its folder where that is not the top of the workspace.
    private string Shown(string path)
    {
        var folder = Folders.Where(candidate => LspPaths.IsBelow(path, candidate)).MaxBy(candidate => candidate.Length);
        return folder is null ? Path.GetFileName(path) : BuildGlob.Relative(folder, path);
    }

    private LspStatus Status(LspDocument document, List<LspCheck> checks)
    {
        if (IsBuildFile(document.Path!, out var build))
        {
            var own = Project(build);
            return own is null ? new LspStatus("noBuildFile", "There is no build.gesd here")
                : new LspStatus(own.IsBroken ? "buildErrors" : "checked", own.IsBroken ? $"{Shown(own.Path)} has errors" + (own.File is null ? "" : "; its last version without errors is in use") : Shown(own.Path)) { BuildFiles = [own.Path] };
        }
        var projects = checks.Select(check => check.Project).Distinct().ToList();
        if (projects.Count == 0)
        {
            if (Above(document.Path!).Find(project => project.File is null) is { } unread) return new LspStatus("buildErrors", $"{Shown(unread.Path)} has errors, so this file is checked alone") { BuildFiles = [unread.Path] };
            return IsSearching ? new LspStatus("searching", "Searching for build files") : new LspStatus("noStep", NoStep(document.Path!));
        }
        var labels = checks.ConvertAll(check => projects.Count == 1 ? check.Label : $"{check.Label} in {Shown(check.Project.Path)}").Distinct().ToList();
        var where = projects.Count == 1 ? $"{Shown(projects[0].Path)}: {string.Join(", ", labels)}" : string.Join(", ", labels);
        var (state, message) = ("checked", where);
        if (projects.Find(project => project.IsBroken) is { } broken) (state, message) = ("buildErrors", $"{Shown(broken.Path)} has errors; its last version without errors is in use ({where})");
        else if (checks.Exists(check => check.Step is not null && check.Set is { HasErrors: true }))
            (state, message) = ("schemaErrors", checks.Exists(LspProject.LacksSchemas) ? $"The schemas have errors, so this file is checked alone ({where})" : $"The schemas have errors; their last version without errors is in use ({where})");
        return new LspStatus(state, message) { BuildFiles = projects.ConvertAll(project => project.Path), Checks = labels };
    }

    // The findings of a file alone: what its text says without imports, schemas and other files.
    private List<LspFinding> Alone(LspDocument document)
    {
        var key = document.Path ?? document.Uri;
        if (_alone.TryGetValue(key, out var kept) && ReferenceEquals(kept.Text, document.Text)) return kept.Findings;
        var findings = Find();
        _alone[key] = (document.Text, findings);
        return findings;

        List<LspFinding> Find()
        {
            var name = document.Path ?? document.Uri;
            var text = document.Text;
            if (!LspFiles.IsUnicode(text)) return [new LspFinding(name, ToolFinding.Of(new System.Text.DecoderFallbackException("Expected valid UTF-8."), name))];
            var language = document.Language switch { "gess" => GesSyntaxLanguage.Gess, "gesd" => GesSyntaxLanguage.Gesd, _ => GesSyntaxLanguage.Ges };
            if (language == GesSyntaxLanguage.Gesd && ToolDocumentSchemas.Header(text) is var header && header.Kind == GesDocumentSchemaSyntax.Type && ToolDocumentSchemas.Builtin.Checks(header) && ToolBuiltinSchemas.Find(header.Name) is not null)
                return [.. ToolDocumentSchemas.Builtin.Check(name, text, header, GesDocumentLimits.Default).Select(finding => new LspFinding(name, finding))];
            if (language == GesSyntaxLanguage.Gess)
                return [.. GesSchemaSet.FindAlone(new GesSchemaSource(name, text)).Select(finding => new LspFinding(name, ToolFinding.Of(finding, name), finding.Other is null ? null : name))];
            return [.. new GesSyntaxHighlighter(language, Math.Max(text.Length, 1)) { MaxDocumentScalars = GesDocumentLimits.Stores.MaxInputScalars, MaxDocumentItems = GesDocumentLimits.Stores.MaxItems }
                .Highlight(text).Diagnostics.Select(finding => new LspFinding(name, Placed(text, finding)))];
        }
    }

    private static ToolFinding Placed(string text, GesHighlightDiagnostic finding)
    {
        var (line, column) = GesDocumentSyntax.Location(text, finding.Start);
        var (endLine, endColumn) = GesDocumentSyntax.Location(text, finding.Start + finding.Length);
        return new ToolFinding(null, finding.Code, finding.Message, line, column, endLine, endColumn, finding.Severity == GesDiagnosticSeverity.Warning);
    }

    // Collects findings by file and merges what several checks give.
    private sealed class Pass(LspTexts texts)
    {
        private sealed class Entry(string path)
        {
            internal string Path { get; } = path;

            // The checks that judged the file: of its schemas and of its scripts or documents.
            internal List<LspCheck> Checks { get; } = [];

            internal List<(LspFinding Finding, List<LspCheck> Checks)> Findings { get; } = [];

            internal List<LspDiagnostic> Informations { get; } = [];
        }

        private readonly Dictionary<string, Entry> _entries = new(LspPaths.Comparer);
        private readonly HashSet<LspCheck> _added = [];

        private Entry For(string path)
        {
            var id = texts.Paths.Id(path);
            if (!_entries.TryGetValue(id, out var entry)) _entries[id] = entry = new Entry(path);
            return entry;
        }

        internal void AddBuild(List<LspFinding> findings)
        {
            foreach (var finding in findings) AddTo(For(finding.Path), finding, null);
        }

        internal void Add(LspCheck check, List<LspFinding> findings)
        {
            if (!_added.Add(check)) return;
            foreach (var file in check.Files) For(file).Checks.Add(check);
            foreach (var finding in findings) AddTo(For(finding.Path), finding, check);
        }

        internal void AddAlone(string path, IEnumerable<LspFinding> findings, bool isInformation = false)
        {
            foreach (var finding in findings)
                if (isInformation) For(path).Informations.Add(new LspDiagnostic(0, 0, 0, 0, LspDiagnostic.Information, finding.Finding.Code, finding.Finding.Message));
                else AddTo(For(path), finding, null);
        }

        private static void AddTo(Entry entry, LspFinding finding, LspCheck? check)
        {
            var key = Key(finding.Finding);
            var index = entry.Findings.FindIndex(other => Key(other.Finding.Finding) == key);
            if (index < 0) entry.Findings.Add((finding, check is null ? [] : [check]));
            else if (check is not null) entry.Findings[index].Checks.Add(check);
        }

        // What makes two findings of a file equal; the texts of two build files may name their second places differently.
        private static (int, int, int, int, bool, string, string) Key(ToolFinding finding) => (finding.Line, finding.Column, finding.EndLine, finding.EndColumn, finding.IsWarning, finding.Code, finding.Message);

        internal LspResult Finish()
        {
            var result = new LspResult();
            foreach (var (id, entry) in _entries)
            {
                // The lines are made once for all findings of a file.
                GesTextLines? lines = null;
                var diagnostics = new List<LspDiagnostic>(entry.Informations);
                foreach (var (finding, checks) in entry.Findings)
                {
                    lines ??= texts.Opened(id)?.Lines ?? new GesTextLines(texts.Find(entry.Path) as string ?? "");
                    diagnostics.Add(Convert(finding, lines, texts) with { Message = finding.Finding.Message + Ending(entry, checks) });
                }
                result.Files[id] = (entry.Path, diagnostics);
            }
            return result;
        }

        // Names the checks that give a finding where others of the same file do not.
        private static string Ending(Entry entry, List<LspCheck> checks)
        {
            if (checks.Count == 0) return "";
            var judges = entry.Checks.FindAll(check => check.Step is null == (checks[0].Step is null));
            if (judges.TrueForAll(checks.Contains)) return "";
            var isOneBuild = judges.TrueForAll(check => check.Project == judges[0].Project);
            return $" ({string.Join(", ", checks.Select(check => isOneBuild ? check.Label : $"{check.Label} in {BuildGlob.Relative(Path.GetDirectoryName(entry.Path)!, check.Project.Path)}").Distinct())})";
        }

        internal static LspDiagnostic Convert(LspFinding located, GesTextLines lines, LspTexts texts)
        {
            var finding = located.Finding;
            var (line, character, endLine, endCharacter) = Range(lines, finding.Line, finding.Column, finding.EndLine, finding.EndColumn);
            var diagnostic = new LspDiagnostic(line, character, endLine, endCharacter, finding.IsWarning ? LspDiagnostic.Warning : LspDiagnostic.Error, finding.Code, finding.Message);
            if (located.OtherPath is not { } path) return diagnostic;
            var other = finding.Other ?? new ToolFinding(path, "", "The first one stands here.", finding.Related!.Line ?? 0, finding.Related.Column ?? 0, finding.Related.EndLine ?? 0, finding.Related.EndColumn ?? 0);
            var place = Range(texts.Opened(texts.Paths.Id(path))?.Lines ?? new GesTextLines(texts.Find(path) as string ?? ""), other.Line, other.Column, other.EndLine, other.EndColumn);
            return diagnostic with { Related = (path, place.Line, place.Character, place.EndLine, place.EndCharacter, other.Message) };
        }

        private static (int Line, int Character, int EndLine, int EndCharacter) Range(GesTextLines lines, int line, int column, int endLine, int endColumn)
        {
            if (line < 1) return (0, 0, 0, 0);
            var start = lines.OffsetOf(line, column);
            var end = endLine > 0 ? lines.OffsetOf(endLine, endColumn) : GesDocumentLines.TokenEnd(lines.Text, start);
            var from = lines.Place(start);
            var to = lines.Place(Math.Max(start, end));
            return (from.Line, from.Character, to.Line, to.Character);
        }
    }
}
