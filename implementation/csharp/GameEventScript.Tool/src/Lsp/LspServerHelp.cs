// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Editing;

namespace GameEventScript.Tool;

// The requests for help at a place of an open document.
internal sealed partial class LspServer
{
    private bool _hasSnippets;
    private bool _hasMarkdown;

    // Whether the client opens the sources that GES ships.
    private bool _opensSources;

    private void InitializeHelp(JsonElement? capabilities)
    {
        var text = Member(capabilities, "textDocument");
        _hasSnippets = IsTrue(Member(Member(Member(text, "completion"), "completionItem"), "snippetSupport"));
        _hasMarkdown = Member(Member(text, "hover"), "contentFormat") is { ValueKind: JsonValueKind.Array } formats && formats.EnumerateArray().Any(format => format.ValueKind == JsonValueKind.String && format.ValueEquals("markdown"u8));
        _hasActions = Member(Member(text, "codeAction"), "codeActionLiteralSupport") is not null;
        _opensSources = IsTrue(Member(Member(capabilities, "experimental"), "gesSource"));
    }

    // Answers a request for help, or returns false for another method.
    private bool Help(string id, string method, JsonElement? parameters)
    {
        switch (method)
        {
            case "textDocument/completion":
                var (document, lines, offset) = Place(parameters);
                Answer(id, writer => WriteCompletion(writer, lines, document is null ? null : _workspace.Completion(document, offset)));
                return true;
            case "textDocument/hover":
                (document, lines, offset) = Place(parameters);
                Answer(id, writer => WriteHover(writer, lines, document is null ? null : _workspace.Hover(document, offset)));
                return true;
            case "textDocument/definition":
                (document, lines, offset) = Place(parameters);
                Answer(id, writer => WritePlaces(writer, document is null ? [] : _workspace.Definition(document, offset)));
                return true;
            case "textDocument/references":
                (document, lines, offset) = Place(parameters);
                var withDeclaration = IsTrue(Member(Member(parameters, "context"), "includeDeclaration"));
                Answer(id, writer => WritePlaces(writer, document is null ? [] : _workspace.Uses(document, offset, withDeclaration)));
                return true;
            case "ges/source":
                var uri = RequiredText(parameters, "uri");
                if (LspShipped.Find(uri) is not { } source) Fail(id, InvalidParams, $"GES ships no source '{uri}'.");
                else
                    Answer(id, writer =>
                    {
                        writer.WriteStartObject("result"u8);
                        writer.WriteString("text"u8, source);
                        writer.WriteEndObject();
                    });
                return true;
            default: return false;
        }
    }

    private (LspDocument? Document, GesTextLines Lines, int Offset) Place(JsonElement? parameters)
    {
        var document = _texts.Document(RequiredText(Required(parameters, "textDocument"), "uri"));
        var position = Required(parameters, "position");
        return document is null ? (null, new GesTextLines(""), 0) : (document, document.Lines, Offset(document.Lines, position));
    }

    private static void WriteRange(Utf8JsonWriter writer, GesTextLines lines, int start, int end)
    {
        var (from, to) = (lines.Place(start), lines.Place(end));
        WriteRange(writer, from.Line, from.Character, to.Line, to.Character);
    }

    private void WriteCompletion(Utf8JsonWriter writer, GesTextLines lines, GesCompletionList? list)
    {
        writer.WriteStartObject("result"u8);
        writer.WriteBoolean("isIncomplete"u8, false);
        writer.WriteStartArray("items"u8);
        var index = 0;
        foreach (var item in list?.Items ?? [])
        {
            writer.WriteStartObject();
            writer.WriteString("label"u8, item.Label);
            writer.WriteNumber("kind"u8, Kind(item.Kind));
            if (item.Detail is { } detail) writer.WriteString("detail"u8, detail);
            // The list keeps its order, while the editor filters by what the user types.
            writer.WriteString("sortText"u8, (index++).ToString("D5", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteString("filterText"u8, item.Insert.TrimEnd());
            if (_hasSnippets && item.Snippet is not null) writer.WriteNumber("insertTextFormat"u8, 2);
            writer.WriteStartObject("textEdit"u8);
            WriteRange(writer, lines, list!.Start, list.End);
            writer.WriteString("newText"u8, _hasSnippets ? item.Snippet ?? item.Insert : item.Insert);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    // The protocol's numbers of what a name is.
    private static int Kind(GesCompletionKind kind)
        => kind switch
        {
            GesCompletionKind.Keyword => 14,
            GesCompletionKind.Variable => 6,
            GesCompletionKind.Constant => 21,
            GesCompletionKind.Function or GesCompletionKind.Predicate => 3,
            GesCompletionKind.Message => 23,
            GesCompletionKind.Label => 10,
            GesCompletionKind.Field => 5,
            GesCompletionKind.Type => 7,
            GesCompletionKind.Handle => 18,
            GesCompletionKind.Tag => 20,
            _ => 9
        };

    private void WriteHover(Utf8JsonWriter writer, GesTextLines lines, GesHover? hover)
    {
        if (hover is null)
        {
            writer.WriteNull("result"u8);
            return;
        }
        var parts = new List<string> { _hasMarkdown ? $"```{hover.Language}\n{hover.Text}\n```" : hover.Text };
        var facts = new List<string>();
        if (hover.Type is { } type) facts.Add("Type: " + Code(type));
        if (hover.Owner is { } owner) facts.Add("In: " + Code(owner));
        if (facts.Count > 0) parts.Add(string.Join(_hasMarkdown ? "  \n" : "\n", facts));
        if (hover.Comment is { } comment) parts.Add(_hasMarkdown ? Plain(comment) : comment);
        writer.WriteStartObject("result"u8);
        writer.WriteStartObject("contents"u8);
        writer.WriteString("kind"u8, _hasMarkdown ? "markdown"u8 : "plaintext"u8);
        writer.WriteString("value"u8, string.Join("\n\n", parts));
        writer.WriteEndObject();
        WriteRange(writer, lines, hover.Start, hover.End);
        writer.WriteEndObject();

        string Code(string text) => _hasMarkdown ? $"`{text}`" : text;
    }

    // A comment is plain text: what Markdown would read as its own signs, links or HTML is shown as it is written, except for `code`.
    private static string Plain(string comment)
    {
        var builder = new System.Text.StringBuilder(comment.Length + 16);
        for (var index = 0; index < comment.Length; index++)
        {
            var sign = comment[index];
            if (sign == '`' && comment.IndexOfAny(['`', '\n'], index + 1) is var end && end > index + 1 && comment[end] == '`')
            {
                builder.Append(comment, index, end + 1 - index);
                index = end;
                continue;
            }
            if (sign == '\n') builder.Append("  ");
            else if (sign is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '#' or '|' or '!' or '&' or '~') builder.Append('\\');
            builder.Append(sign);
        }
        return builder.ToString();
    }

    // Places as the protocol names them. A client that cannot open the sources of GES gets none of them.
    private void WritePlaces(Utf8JsonWriter writer, List<LspPlace> places)
    {
        writer.WriteStartArray("result"u8);
        foreach (var place in places)
        {
            if (!_opensSources && place.Uri.StartsWith(LspShipped.Scheme, StringComparison.Ordinal)) continue;
            writer.WriteStartObject();
            writer.WriteString("uri"u8, place.Uri);
            WriteRange(writer, place.Line, place.Character, place.EndLine, place.EndCharacter);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
