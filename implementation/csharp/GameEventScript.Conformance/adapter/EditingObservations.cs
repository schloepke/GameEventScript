// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Editing;
using GameEventScript.Syntax;
using GameEventScript.Tests.Conformance;

// Asks GameEventScript.Editing about places in the texts of a case. The texts may have errors, schemas included.
internal static class EditingObservations
{
    internal static void Validate(JsonElement test)
    {
        var input = test.GetProperty("api");
        RuntimeValues.Fields(input, "documents", "questions");
        foreach (var document in input.GetProperty("documents").EnumerateArray()) RuntimeValues.Fields(document, "name", "text");
        foreach (var question in input.GetProperty("questions").EnumerateArray())
        {
            RuntimeValues.Fields(question, "ask", "source", "offset");
            if (question.GetProperty("ask").GetString() is not ("completion" or "hover" or "definition" or "uses")) throw new ArgumentException("Unknown question.");
            _ = question.GetProperty("source").GetString();
            if (question.GetProperty("offset").GetInt32() < 0) throw new ArgumentException("A place is no negative offset.");
        }
    }

    internal static object Run(JsonElement test)
    {
        var editor = Editor(test, Texts(test));
        var input = test.GetProperty("api");
        return new { status = "ok", answers = input.GetProperty("questions").EnumerateArray().Select(question => Answer(editor, question.GetProperty("ask").GetString()!, question.GetProperty("source").GetString()!, question.GetProperty("offset").GetInt32())).ToArray() };
    }

    private static object? Answer(GesEditor editor, string ask, string name, int offset)
    {
        switch (ask)
        {
            case "completion":
                var list = editor.Completion(name, offset);
                var text = Original(editor.Text(name)!);
                return new { replaces = text[list.Start..list.End], items = list.Items.Select(item => new { label = item.Label, insert = item.Insert, snippet = item.Snippet, detail = item.Detail, kind = item.Kind.ToString().ToLowerInvariant() }).ToArray() };
            case "hover":
                return editor.Hover(name, offset) is { } hover ? new { text = hover.Text, type = hover.Type, owner = hover.Owner, comment = hover.Comment } : null;
            case "definition":
                return editor.Definition(name, offset).Select(Place).ToArray();
            default:
                if (editor.KeyAt(name, offset) is not { } key) return Array.Empty<string>();
                return editor.Documents.Concat<GesEditText>(editor.Scripts?.Scripts ?? []).Concat(editor.Schemas.Sources).SelectMany(source => editor.Uses(source, key)).Select(use => Place(use.Place) + (use.IsDeclaration ? " declaration" : "")).ToArray();
        }
    }

    private static string Place(GesEditPlace place)
    {
        var (line, character) = place.Source.Lines.Place(place.Start - place.Source.Shift);
        return $"{place.Source.Name}:{line + 1}:{character + 1}";
    }

    internal static string Original(GesEditText text) => text.Shift == 0 ? text.Text : "\uFEFF" + text.Text;

    // The texts of a case: its scripts, schemas and documents, by their names.
    internal static (List<GesSchemaSource> Scripts, List<GesSchemaSource>? Schemas, List<GesSchemaSource> Documents) Texts(JsonElement test)
    {
        var scripts = test.GetProperty("sources").EnumerateArray().Select(source => new GesSchemaSource(source.GetProperty("name").GetString()!, source.GetProperty("text").GetString()!)).ToList();
        var documents = test.GetProperty("kind").GetString() == "editing"
            ? test.GetProperty("api").GetProperty("documents").EnumerateArray().Select(document => new GesSchemaSource(document.GetProperty("name").GetString()!, document.GetProperty("text").GetString()!)).ToList()
            : [];
        List<GesSchemaSource>? schemas;
        if (test.TryGetProperty("schemas", out var own)) schemas = own.ValueKind == JsonValueKind.Null ? [] : own.EnumerateArray().Select((text, index) => new GesSchemaSource($"schemas-{index + 1}.gess", text.GetString()!)).ToList();
        else schemas = null;
        return (scripts, schemas, documents);
    }

    // The help for texts as a tool has them while somebody writes: the names of schemas come from their texts, the imports of the scripts
    // from the set where it has no errors. Without `schemas` the environment of the corpus counts.
    internal static GesEditor Editor(JsonElement test, (List<GesSchemaSource> Scripts, List<GesSchemaSource>? Schemas, List<GesSchemaSource> Documents) texts)
    {
        var sources = texts.Schemas ?? GameEventScriptConformanceEnvironment.Set.Sources.ToList();
        var index = new GesSchemaIndex([.. sources.Concat(GesSchemaLibrary.Set.Sources.Select(source => new GesSchemaSource("ges:" + source.Name, source.Text))).Select(source => new GesSchemaText(source.Name, source.Text))]);
        var documents = texts.Documents.Select(document => new GesDocumentText(document.Name, document.Text)).ToArray();
        if (texts.Scripts.Count == 0) return new GesEditor(index, null, documents);
        var validator = new GesScriptValidator { KeepAnalysis = true };
        if (texts.Schemas is null) GameEventScriptConformanceEnvironment.Configure(validator);
        else
        {
            if (sources.Count > 0 && !GesSchemaSet.Validate([.. sources]).HasErrors) validator.WithSchemas(GesSchemaSet.Parse([.. sources]), Strings(test, "open"));
            validator.WithImports(Strings(test, "imports") ?? []);
        }

        foreach (var script in texts.Scripts) validator.AddScript(script.Text, script.Name);
        var analysis = validator.Validate().Analysis!;
        return new GesEditor(index, new GesScriptModel(analysis.Trees.Select((tree, place) => new GesScriptText(texts.Scripts[place].Name, texts.Scripts[place].Text, tree)).ToArray(), index, analysis.Imports), documents);
    }

    private static string[]? Strings(JsonElement test, string name) => test.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(text => text.GetString()!).ToArray() : null;
}
