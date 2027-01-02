// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Editing;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// The requests whose answers change a text. The editor makes every change; the server writes no file.
internal sealed partial class LspServer
{
    private const string MissingHeader = "build.missingHeader";

    // Whether the client takes actions that hold their edit.
    private bool _hasActions;

    private bool Edit(string id, string method, JsonElement? parameters)
    {
        switch (method)
        {
            case "textDocument/formatting":
            {
                var document = Document(parameters);
                Answer(id, writer => WriteEdits(writer, document, document is null ? null : LspWorkspace.Format(document)));
                return true;
            }
            case "textDocument/rangeFormatting":
            {
                var document = Document(parameters);
                var range = Required(parameters, "range");
                var (from, to) = (Required(range, "start"), Required(range, "end"));
                Answer(id, writer => WriteEdits(writer, document, document is null ? null : LspWorkspace.Format(document, Offset(document.Lines, from), Offset(document.Lines, to))));
                return true;
            }
            case "textDocument/codeAction":
            {
                var document = Document(parameters);
                var findings = HeaderFindings(Required(parameters, "context"));
                var header = _hasActions && findings.Count > 0 && document?.Path is { } path ? _workspace.Header(path, document.Text, isNew: false) : null;
                Answer(id, writer => WriteActions(writer, document, findings, header));
                return true;
            }
            case "ges/header":
            {
                var uri = RequiredText(parameters, "uri");
                string? header = null;
                if (LspPaths.FromUri(uri) is { } path && FormatCommand.KindOf(path) is not null && (_texts.Document(uri)?.Text ?? _texts.Find(path)) is null or "") header = _workspace.Header(path, "", isNew: true);
                Answer(id, writer =>
                {
                    writer.WriteStartObject("result"u8);
                    writer.WriteString("text"u8, header ?? "");
                    writer.WriteEndObject();
                });
                return true;
            }
            default: return false;
        }
    }

    private LspDocument? Document(JsonElement? parameters) => _texts.Document(RequiredText(Required(parameters, "textDocument"), "uri"));

    // The findings about a missing header among those for which the client asks for actions, if it wants a quick fix.
    private static List<JsonElement> HeaderFindings(JsonElement context)
    {
        if (Member(context, "only") is { ValueKind: JsonValueKind.Array } only && !only.EnumerateArray().Any(static kind => kind.ValueKind == JsonValueKind.String && (kind.ValueEquals("quickfix"u8) || kind.ValueEquals(""u8)))) return [];
        return Member(context, "diagnostics") is not { ValueKind: JsonValueKind.Array } findings ? []
            : findings.EnumerateArray().Where(static finding => Member(finding, "code") is { ValueKind: JsonValueKind.String } code && code.ValueEquals(MissingHeader)).ToList();
    }

    private static void WriteEdits(Utf8JsonWriter writer, LspDocument? document, List<LspEdit>? edits)
    {
        if (edits is null)
        {
            writer.WriteNull("result"u8);
            return;
        }
        writer.WriteStartArray("result"u8);
        foreach (var edit in edits) WriteEdit(writer, document!.Lines, edit);
        writer.WriteEndArray();
    }

    private static void WriteEdit(Utf8JsonWriter writer, GesTextLines lines, LspEdit edit)
    {
        writer.WriteStartObject();
        WriteRange(writer, lines, edit.Start, edit.End);
        writer.WriteString("newText"u8, edit.Text);
        writer.WriteEndObject();
    }

    private static void WriteActions(Utf8JsonWriter writer, LspDocument? document, List<JsonElement> findings, string? header)
    {
        writer.WriteStartArray("result"u8);
        if (header is not null)
        {
            writer.WriteStartObject();
            writer.WriteString("title"u8, "Insert header"u8);
            writer.WriteString("kind"u8, "quickfix"u8);
            writer.WriteStartArray("diagnostics"u8);
            foreach (var finding in findings) finding.WriteTo(writer);
            writer.WriteEndArray();
            writer.WriteBoolean("isPreferred"u8, true);
            writer.WriteStartObject("edit"u8);
            writer.WriteStartObject("changes"u8);
            writer.WriteStartArray(document!.Uri);
            var start = GesDocumentLines.Start(document.Text);
            WriteEdit(writer, document.Lines, new LspEdit(start, start, header));
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
