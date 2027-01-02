// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Editing;
using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// A place that an answer names: a file, or a source that GES ships, whose text `ges/source` gives.
internal readonly record struct LspPlace(string Uri, int Line, int Character, int EndLine, int EndCharacter);

// The sources that GES ships, with the URIs that their places have.
internal static class LspShipped
{
    internal const string Scheme = "ges:";

    private static readonly GesSchemaText[] Modules = [.. ToolBuiltinSchemas.Providers.Where(provider => provider.Name != "GesBuild").SelectMany(Texts)];

    private static readonly GesSchemaText[] Build = [.. ToolBuiltinSchemas.Providers.Where(provider => provider.Name == "GesBuild").SelectMany(Texts)];

    private static readonly GesSchemaIndex Alone = new(Modules);

    // The names of the schemas that documents find without a set.
    internal static GesSchemaIndex Documents { get; } = new(Build);

    // The text of a shipped source by its URI, or null.
    internal static string? Find(string uri) => Modules.Concat(Build).FirstOrDefault(text => text.Name == uri)?.Text;

    // The names of a set; those of the modules of GES count behind them.
    internal static GesSchemaIndex Index(GesSchemaSource[] sources) => sources.Length == 0 ? Alone : new GesSchemaIndex([.. sources.Select(source => new GesSchemaText(source.Name, source.Text)), .. Modules]);

    private static IEnumerable<GesSchemaText> Texts(ToolBuiltinSchemas.Provider provider) => provider.Set.Sources.Select(source => new GesSchemaText($"{Scheme}/{provider.Name}.gess", source.Text));
}

// The help at a place of an open document: completion, hover, definition and uses (specs/LanguageServer.md#help-while-writing).
internal sealed partial class LspWorkspace
{
    // The texts that one check reads, and the name that it gives the document.
    private sealed record Help(GesEditor Editor, string Name, LspProject? Project);

    private (string Text, GesEditor Editor)? _aloneHelp;

    // What every check of the document offers at a place, so that no step gets a name that it does not have.
    internal GesCompletionList Completion(LspDocument document, int offset)
    {
        GesCompletionList? result = null;
        foreach (var help in Helps(document))
        {
            var list = help.Editor.Completion(help.Name, offset);
            if (result is null) result = list;
            else
            {
                var labels = list.Items.Select(item => item.Label).ToHashSet(StringComparer.Ordinal);
                result = result with { Items = result.Items.Where(item => labels.Contains(item.Label)).ToList() };
            }
        }
        return result ?? GesCompletionList.Empty(offset);
    }

    internal GesHover? Hover(LspDocument document, int offset)
    {
        foreach (var help in Helps(document))
            if (help.Editor.Hover(help.Name, offset) is { } hover) return hover;
        return null;
    }

    internal List<LspPlace> Definition(LspDocument document, int offset)
        => [.. Helps(document).SelectMany(help => help.Editor.Definition(help.Name, offset).Select(place => Place(help.Project, place))).Distinct()];

    internal List<LspPlace> Uses(LspDocument document, int offset, bool withDeclaration)
    {
        var found = new List<LspPlace>();
        foreach (var help in Helps(document))
        {
            if (help.Editor.KeyAt(help.Name, offset) is not { } key || help.Editor.Places(key) is not [var declared, ..]) continue;
            Collect(help, key, null);
            // What a text declares for itself is used nowhere else.
            if (key.StartsWith("d-", StringComparison.Ordinal) || key.StartsWith("s-local:", StringComparison.Ordinal)) continue;
            var word = Word(help.Editor.Symbol(key)!.Name);
            var isShipped = declared.Source.Name.StartsWith(LspShipped.Scheme, StringComparison.Ordinal);
            var file = isShipped ? declared.Source.Name : Full(help.Project, declared.Source.Name);
            var projects = new List<LspProject>();
            if (help.Project is not null) projects.Add(help.Project);
            if (!isShipped)
                foreach (var path in Known.Order(StringComparer.Ordinal))
                    if (Project(path) is { } project && !projects.Contains(project)) projects.Add(project);
            foreach (var project in projects)
                foreach (var other in Checks(project, word))
                    if (Same(other, file, declared, key) is { } same) Collect(other, same, word);
        }
        return [.. found.Distinct()];

        void Collect(Help help, string key, string? word)
        {
            foreach (var text in help.Editor.Documents.Concat<GesEditText>(help.Editor.Scripts?.Scripts ?? []).Concat(help.Editor.Schemas.Sources))
            {
                if (text.Name.StartsWith(LspShipped.Scheme, StringComparison.Ordinal) || word is not null && !text.Text.Contains(word, StringComparison.Ordinal)) continue;
                foreach (var (place, isDeclaration) in help.Editor.Uses(text, key))
                    if (withDeclaration || !isDeclaration) found.Add(Place(help.Project, place));
            }
        }
    }

    // The key that another check gives the same declaration, or null when it does not have it.
    private string? Same(Help help, string file, GesEditPlace declared, string key)
    {
        if (help.Editor.Places(key) is [var place, ..] && place.Start == declared.Start && IsFile(place.Source.Name)) return key;
        var name = help.Editor.Schemas.Sources.Select(source => source.Name).Concat(help.Editor.Scripts?.Scripts.Select(script => script.Name) ?? []).FirstOrDefault(IsFile);
        return name is null ? null : help.Editor.KeyOf(name, declared.Start, key);

        bool IsFile(string name) => name.StartsWith(LspShipped.Scheme, StringComparison.Ordinal) ? name == file : LspPaths.Comparer.Equals(texts.Paths.Id(Full(help.Project, name)), texts.Paths.Id(file));
    }

    // The plain word that every use of a name holds.
    private static string Word(string name)
    {
        name = name.TrimStart(':', '@', '#', '$');
        return name[(name.LastIndexOf('.') + 1)..];
    }

    // The help of every check of a build file that has a text with a word.
    private IEnumerable<Help> Checks(LspProject project, string word)
    {
        foreach (var check in project.Checks)
        {
            if (check.Step is null)
            {
                project.CheckSet(check);
                yield return new Help(new GesEditor(check.Set!.Index, null, []), "", project);
            }
            else if (!check.IsDocuments)
            {
                if (!check.Files.Exists(Has)) continue;
                Prepare(check);
                yield return new Help(Editor(check), "", project);
            }
            else
            {
                Prepare(check);
                if (LspProject.LacksSchemas(check)) continue;
                project.Judge(check);
                var index = check.Set?.Index ?? LspShipped.Index([]);
                var documents = check.Memo!.Files.Where(file => file.EndsWith(".gesd", StringComparison.OrdinalIgnoreCase)).Distinct().Where(Has).Select(file => new GesDocumentText(file, (string)texts.Find(file)!)).ToList();
                if (documents.Count > 0) yield return new Help(new GesEditor(index, null, documents), "", project);
            }
        }

        bool Has(string file) => texts.Find(file) is string text && text.Contains(word, StringComparison.Ordinal);
    }

    // Loads the schemas of a check and binds the parameters that it takes.
    private static void Prepare(LspCheck check)
    {
        if (check.Set is { } set && check.Project.Checks.FirstOrDefault(other => other.Step is null && other.Set == set) is { } schemas) check.Project.CheckSet(schemas);
        check.Project.BuildFindings();
    }

    private List<Help> Helps(LspDocument document)
    {
        var result = new List<Help>();
        if (!LspFiles.IsUnicode(document.Text)) return result;
        var path = document.Path ?? document.Uri;
        var checks = document.Path is null || IsBuildFile(document.Path, out _) ? [] : Find(document.Path, _ => { });
        foreach (var check in checks)
        {
            var name = check.Names.Zip(check.Files).FirstOrDefault(file => LspPaths.Comparer.Equals(texts.Paths.Id(file.Second), texts.Paths.Id(path))).First;
            if (check.Step is null)
            {
                check.Project.CheckSet(check);
                if (name is not null) result.Add(new Help(new GesEditor(check.Set!.Index, null, []), name, check.Project));
                continue;
            }

            Prepare(check);
            if (check.IsDocuments) result.Add(Document(document, path, check.Set?.Index ?? LspShipped.Index([]), check.Project));
            else if (name is not null) result.Add(new Help(Editor(check), name, check.Project));
        }

        if (result.Count > 0) return result;
        switch (document.Language)
        {
            case "gesd": result.Add(Document(document, path, LspShipped.Index([]), null)); break;
            case "gess": result.Add(new Help(new GesEditor(LspShipped.Index([new GesSchemaSource(path, document.Text)]), null, []), path, null)); break;
            case "ges": result.Add(new Help(Alone(path, document.Text), path, null)); break;
        }
        return result;
    }

    // A document reads the schema of its header from its set, and those of GES behind it.
    private static Help Document(LspDocument document, string path, GesSchemaIndex index, LspProject? project)
    {
        var header = ToolDocumentSchemas.Header(document.Text);
        if (header.Kind == GesDocumentSchemaSyntax.Type && index.Type(header.Name) is null && LspShipped.Documents.Type(header.Name) is not null) index = LspShipped.Documents;
        return new Help(new GesEditor(index, null, [new GesDocumentText(path, document.Text)]), path, project);
    }

    // The help for the scripts of a check, kept while neither they nor their schemas change.
    private GesEditor Editor(LspCheck check)
    {
        var analysis = check.Project.Judge(check).Analysis;
        var schemas = check.Set?.Index ?? LspShipped.Index([]);
        if (analysis is null) return new GesEditor(schemas, null, []);
        if (check.Help is { } kept && kept.Analysis == analysis && kept.Schemas == schemas) return kept.Editor;
        var editor = Editor(analysis, schemas, name => texts.Find(check.Project.Full(name)) as string);
        check.Help = (analysis, schemas, editor);
        return editor;
    }

    private static GesEditor Editor(GesScriptAnalysis analysis, GesSchemaIndex schemas, Func<string, string?> text)
        => new(schemas, new GesScriptModel(analysis.Trees.Select((tree, index) => new GesScriptText(analysis.Modules[index].SourceName, text(analysis.Modules[index].SourceName) ?? tree.Text, tree)).ToArray(), schemas, analysis.Imports), []);

    // A script that no step names is judged with its own imports only.
    private GesEditor Alone(string path, string text)
    {
        if (_aloneHelp is { } kept && ReferenceEquals(kept.Text, text) && kept.Editor.Text(path) is not null) return kept.Editor;
        var builder = ToolSchemas.Builder(null, GesMessageStrictness.Off, isRun: false).AddScript(text, path);
        builder.KeepAnalysis = true;
        var editor = Editor(builder.Validate().Analysis!, LspShipped.Index([]), _ => text);
        _aloneHelp = (text, editor);
        return editor;
    }

    private static string Full(LspProject? project, string name) => project?.Full(name) ?? name;

    private LspPlace Place(LspProject? project, GesEditPlace place)
    {
        var text = place.Source;
        var uri = text.Name;
        if (!uri.StartsWith(LspShipped.Scheme, StringComparison.Ordinal) && texts.Document(uri) is null)
        {
            var path = Full(project, text.Name);
            uri = texts.Opened(texts.Paths.Id(path))?.Uri ?? LspPaths.ToUri(path);
        }
        var (from, to) = (Of(place.Start), Of(place.End));
        return new LspPlace(uri, from.Line, from.Character, to.Line, to.Character);

        (int Line, int Character) Of(int offset)
        {
            var (line, character) = text.Lines.Place(offset - text.Shift);
            return (line, line == 0 ? character + text.Shift : character);
        }
    }
}
