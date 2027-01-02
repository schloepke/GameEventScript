// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using GameEventScript.Editing;

namespace GameEventScript.Tool;

// The layout that the `.editorconfig` files above a file ask for (specs/Layout.md#settings). Of the standard keys it knows those that
// concern a layout; every other key and every value it cannot use is ignored, as the standard says.
internal static class EditorConfig
{
    internal const string FileName = ".editorconfig";

    internal static readonly string[] Keys = ["indent_style", "indent_size", "tab_width", "max_line_length", "end_of_line", "insert_final_newline"];

    private const int MaximumIndent = 100;

    // The settings of a file, its absolute path given: those of a command come before the files, and the files before the defaults.
    internal static GesLayoutOptions Of(string path, GesSourceKind kind, IReadOnlyDictionary<string, string>? chosen = null)
    {
        var settings = new Dictionary<string, string>();
        var sections = new List<(string Folder, List<(string Pattern, string Key, string Value)> Entries)>();
        for (var folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            var file = Path.Combine(folder, FileName);
            if (!File.Exists(file)) continue;
            sections.Add((folder, Read(File.ReadAllText(file), out var isRoot)));
            if (isRoot) break;
        }

        // The nearest file and the last of its sections decide.
        sections.Reverse();
        foreach (var (folder, entries) in sections)
        {
            var relative = Path.GetRelativePath(folder, path).Replace('\\', '/');
            foreach (var (pattern, key, value) in entries)
                if (Matches(pattern, relative)) settings[key] = value;
        }

        foreach (var (key, value) in chosen ?? new Dictionary<string, string>()) settings[key] = value;
        return Options(settings, GesLayoutOptions.Of(kind));
    }

    // Whether a value means something for a key.
    internal static bool IsValid(string key, string value) => key switch
    {
        "indent_style" => value is "space" or "tab",
        "indent_size" => value == "tab" || Number(value, MaximumIndent) is not null,
        "tab_width" => Number(value, MaximumIndent) is not null,
        "max_line_length" => value == "off" || Number(value, int.MaxValue) is not null,
        "end_of_line" => value is "lf" or "crlf" or "cr",
        _ => value is "true" or "false"
    };

    private static GesLayoutOptions Options(Dictionary<string, string> settings, GesLayoutOptions defaults)
    {
        foreach (var key in Keys)
            if (settings.TryGetValue(key, out var value) && !IsValid(key, value)) settings.Remove(key);
        var usesTabs = settings.GetValueOrDefault("indent_style") == "tab";
        var tab = Number(settings.GetValueOrDefault("tab_width"), MaximumIndent);
        // Without a size of their own, tabs are one level wide each.
        var size = settings.GetValueOrDefault("indent_size") is { } given ? Number(given, MaximumIndent) ?? tab : usesTabs ? tab : null;
        return new GesLayoutOptions
        {
            UsesTabs = usesTabs,
            IndentSize = size ?? defaults.IndentSize,
            TabWidth = tab ?? size ?? defaults.TabWidth,
            MaximumLineLength = Number(settings.GetValueOrDefault("max_line_length"), int.MaxValue),
            LineEnd = settings.GetValueOrDefault("end_of_line") switch { "crlf" => "\r\n", "cr" => "\r", _ => "\n" },
            EndsWithLineBreak = settings.GetValueOrDefault("insert_final_newline") != "false"
        };
    }

    private static int? Number(string? value, int maximum)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 && number <= maximum ? number : null;

    // The entries of a file in their order, each with the pattern of its section.
    private static List<(string Pattern, string Key, string Value)> Read(string text, out bool isRoot)
    {
        isRoot = false;
        var entries = new List<(string, string, string)>();
        string? pattern = null;
        foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            var line = raw.Trim(' ', '\t', '\r');
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                pattern = line[1..^1];
                continue;
            }

            var equals = line.IndexOf('=');
            if (equals <= 0) continue;
            var key = line[..equals].TrimEnd(' ', '\t').ToLowerInvariant();
            var value = line[(equals + 1)..].TrimStart(' ', '\t').ToLowerInvariant();
            if (pattern is null) isRoot |= key == "root" && value == "true";
            else if (Array.IndexOf(Keys, key) >= 0) entries.Add((pattern, key, value));
        }

        return entries;
    }

    // Whether a pattern of a section matches a path relative to the folder of its file. One without `/` matches a name in every folder.
    internal static bool Matches(string pattern, string path)
    {
        var slash = pattern.IndexOf('/');
        return Matches(slash == 0 ? pattern[1..] : slash < 0 ? "**/" + pattern : pattern, 0, path, 0) || slash < 0 && Matches(pattern, 0, path, 0);
    }

    private static bool Matches(string pattern, int index, string path, int place)
    {
        for (; index < pattern.Length; index++)
        {
            var c = pattern[index];
            switch (c)
            {
                case '*':
                    var isDeep = index + 1 < pattern.Length && pattern[index + 1] == '*';
                    while (index < pattern.Length && pattern[index] == '*') index++;
                    for (var next = place; ; next++)
                    {
                        if (Matches(pattern, index, path, next)) return true;
                        if (next == path.Length || !isDeep && path[next] == '/') return false;
                    }

                case '?':
                    if (place == path.Length || path[place] == '/') return false;
                    place += char.IsHighSurrogate(path[place]) && place + 1 < path.Length ? 2 : 1;
                    continue;
                case '[' when SetEnd(pattern, index) is var end && end > 0:
                    if (place == path.Length || !IsInSet(pattern[(index + 1)..end], path[place])) return false;
                    place++;
                    index = end;
                    continue;
                case '{' when BraceEnd(pattern, index) is var end && end > 0:
                    return MatchesBraces(pattern, index, end, path, place);
                case '\\' when index + 1 < pattern.Length:
                    c = pattern[++index];
                    break;
            }

            if (place == path.Length || path[place] != c) return false;
            place++;
        }

        return place == path.Length;
    }

    // One of `{a,b}` or a number of `{1..9}`; braces around anything else stand for themselves.
    private static bool MatchesBraces(string pattern, int start, int end, string path, int place)
    {
        var inner = pattern[(start + 1)..end];
        var rest = pattern[(end + 1)..];
        var parts = Parts(inner);
        if (parts.Count > 1)
        {
            foreach (var part in parts)
                if (Matches(part + rest, 0, path, place)) return true;
            return false;
        }

        var dots = inner.IndexOf("..", StringComparison.Ordinal);
        if (dots > 0 && Integer(inner[..dots]) is { } first && Integer(inner[(dots + 2)..]) is { } last)
        {
            var next = place < path.Length && path[place] == '-' ? place + 1 : place;
            while (next < path.Length && char.IsAsciiDigit(path[next])) next++;
            for (; next > place; next--)
                if (Integer(path[place..next]) is { } number && number >= Math.Min(first, last) && number <= Math.Max(first, last) && Matches(rest, 0, path, next)) return true;
            return false;
        }

        return place < path.Length && path[place] == '{' && Matches(inner + "\\}" + rest, 0, path, place + 1);
    }

    private static int? Integer(string text) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && text[0] != '+' ? number : null;

    private static int SetEnd(string pattern, int start)
    {
        for (var index = start + 1; index < pattern.Length && pattern[index] != '/'; index++)
            if (pattern[index] == '\\') index++;
            else if (pattern[index] == ']' && index > start + 1) return index;
        return -1;
    }

    private static bool IsInSet(string set, char c)
    {
        var isNegated = set[0] == '!' && set.Length > 1;
        for (var index = isNegated ? 1 : 0; index < set.Length; index++)
        {
            if (set[index] == '\\' && index + 1 < set.Length) index++;
            if (index + 2 < set.Length && set[index + 1] == '-' ? c >= set[index] && c <= set[index + 2] : c == set[index]) return !isNegated;
            if (index + 2 < set.Length && set[index + 1] == '-') index += 2;
        }

        return isNegated && c != '/';
    }

    private static int BraceEnd(string pattern, int start)
    {
        var depth = 0;
        for (var index = start; index < pattern.Length; index++)
            if (pattern[index] == '\\') index++;
            else if (pattern[index] == '{') depth++;
            else if (pattern[index] == '}' && --depth == 0) return index;
        return -1;
    }

    private static List<string> Parts(string inner)
    {
        var parts = new List<string>();
        var (start, depth) = (0, 0);
        for (var index = 0; index < inner.Length; index++)
            if (inner[index] == '\\') index++;
            else if (inner[index] == '{') depth++;
            else if (inner[index] == '}') depth--;
            else if (inner[index] == ',' && depth == 0)
            {
                parts.Add(inner[start..index]);
                start = index + 1;
            }

        parts.Add(inner[start..]);
        return parts;
    }
}
