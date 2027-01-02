// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Editing;

// Formats the texts of a case with the settings it names; null leaves the default of the language.
internal static class FormattingObservations
{
    internal static void Validate(JsonElement input)
    {
        RuntimeValues.Fields(input, "language", "options", "texts");
        _ = Kind(input);
        _ = Options(input);
        foreach (var text in input.GetProperty("texts").EnumerateArray()) _ = text.GetString() ?? throw new ArgumentException("A text is text.");
    }

    internal static object Run(JsonElement input)
    {
        var kind = Kind(input);
        var options = Options(input);
        return new { status = "ok", results = input.GetProperty("texts").EnumerateArray().Select(text => Result(text.GetString()!, kind, options)).ToArray() };
    }

    private static object Result(string text, GesSourceKind kind, GesLayoutOptions options)
    {
        var result = GesSourceFormatter.Format(text, kind, options);
        if (result.Text is { } formatted) return new { text = formatted };
        var lines = new GesTextLines(text);
        return new
        {
            errors = result.Errors.Select(error =>
            {
                var (line, column) = lines.PlaceOf(error.Start);
                return new { code = error.Code, line, column };
            }).ToArray()
        };
    }

    private static GesSourceKind Kind(JsonElement input) => input.GetProperty("language").GetString() switch
    {
        "ges" => GesSourceKind.Script,
        "gess" => GesSourceKind.Schema,
        "gesd" => GesSourceKind.Document,
        _ => throw new ArgumentException("Unknown language.")
    };

    private static GesLayoutOptions Options(JsonElement input)
    {
        var defaults = GesLayoutOptions.Of(Kind(input));
        var options = input.GetProperty("options");
        RuntimeValues.Fields(options, "indentStyle", "indentSize", "maxLineLength", "endOfLine", "insertFinalNewline", "tabWidth");
        return new GesLayoutOptions
        {
            UsesTabs = options.GetProperty("indentStyle").GetString() == "tab",
            IndentSize = Number("indentSize") ?? defaults.IndentSize,
            TabWidth = Number("tabWidth") ?? Number("indentSize") ?? defaults.TabWidth,
            MaximumLineLength = Number("maxLineLength"),
            LineEnd = options.GetProperty("endOfLine").GetString() switch { "crlf" => "\r\n", "cr" => "\r", _ => "\n" },
            EndsWithLineBreak = options.GetProperty("insertFinalNewline").ValueKind != JsonValueKind.False
        };

        int? Number(string name) => options.GetProperty(name) is { ValueKind: JsonValueKind.Number } value ? value.GetInt32() : null;
    }
}
