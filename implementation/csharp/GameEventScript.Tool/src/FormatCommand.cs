// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Editing;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

internal static class FormatCommand
{
    private const string HelpText = """
Usage:
  dotnet ges format <file|directory> [more ...] [--check] [-q]
                    [--indent-style space|tab] [--indent-size <n>] [--tab-width <n>]
                    [--max-line-length <n>|off] [--end-of-line lf|crlf|cr]
                    [--insert-final-newline true|false]

Lay out scripts (.ges), schemas (.gess) and documents (.gesd) in place. Only white
space and line breaks change; words, comments, their order and the line breaks of
the author stay. Of a directory all files of these kinds are formatted, those of its
folders included; names that start with a dot and symbolic links are skipped. A file
with syntax errors stays as it is, its errors are reported and the exit code is 1.

Options:
  --check              Change nothing; name each file that is not formatted and end
                       with exit code 1 if there is one.
  --indent-style <s>   Indent with 'space' or 'tab'.
  --indent-size <n>    Columns of one level: 4 in scripts, 2 in schemas and documents.
  --tab-width <n>      Columns of a tab; the indent size without it.
  --max-line-length <n> Break lines that are longer, 'off' breaks none (the default).
  --end-of-line <e>    End lines with 'lf' (the default), 'crlf' or 'cr'.
  --insert-final-newline <b> End the last line too: 'true' (the default) or 'false'.
  -q, --quiet          Hide the report of what was formatted.
  -h, --help           Show this help.
  --                   Treat remaining arguments as file names.

Without an option the '.editorconfig' files above a file decide, by its standard keys
of the same names (indent_style, indent_size, tab_width, max_line_length, end_of_line,
insert_final_newline), and without them the defaults. Every other key is ignored.
""";

    internal static int Run(string[] arguments)
    {
        if (arguments is [] or ["--help"] or ["-h"])
        {
            Console.WriteLine(HelpText);
            return arguments.Length == 0 ? 2 : 0;
        }

        var paths = new List<string>();
        var chosen = new Dictionary<string, string>();
        var (check, quiet, parseOptions) = (false, false, true);
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (parseOptions && argument == "--") parseOptions = false;
            else if (parseOptions && argument is "--help" or "-h")
            {
                Console.WriteLine(HelpText);
                return 0;
            }
            else if (parseOptions && argument == "--check") check = true;
            else if (parseOptions && argument is "-q" or "--quiet") quiet = true;
            else if (parseOptions && argument.StartsWith("--", StringComparison.Ordinal) && argument[2..].Replace('-', '_') is var key && Array.IndexOf(EditorConfig.Keys, key) >= 0 && !argument.Contains('_'))
            {
                if (index + 1 == arguments.Length) return UsageError($"Specify a value after {argument}.");
                var value = arguments[++index];
                if (!EditorConfig.IsValid(key, value)) return UsageError($"'{value}' is no value of {argument}.");
                if (!chosen.TryAdd(key, value)) return UsageError($"{argument} is given twice.");
            }
            else if (parseOptions && argument.StartsWith('-')) return UsageError($"Unknown format option '{argument}'.");
            else if (string.IsNullOrWhiteSpace(argument)) return UsageError("Paths must not be empty.");
            else paths.Add(argument);
        }

        if (paths.Count == 0) return UsageError("Specify a file or directory.");
        var files = new List<string>();
        foreach (var path in paths)
            if (Directory.Exists(path)) Collect(path, files);
            else if (!File.Exists(path))
            {
                Console.Error.WriteLine($"{path}: error cli.io: There is no such file or directory.");
                return 1;
            }
            else if (KindOf(path) is null) return UsageError($"'{path}' is no .ges, .gess or .gesd file.");
            else files.Add(path);

        var (count, changed, failed) = (0, 0, 0);
        var seen = new HashSet<string>();
        foreach (var file in files)
        {
            var full = Path.GetFullPath(file);
            if (!seen.Add(full)) continue;
            count++;
            try
            {
                var text = ToolFiles.Disk.Read(file);
                var (formatted, findings) = Format(file, text, KindOf(file)!.Value, EditorConfig.Of(full, KindOf(file)!.Value, chosen));
                ToolFinding.Print(findings);
                if (formatted is null) failed++;
                else if (formatted != text)
                {
                    changed++;
                    if (!check) ToolFileOutput.Replace(full, new UTF8Encoding(false).GetBytes(formatted));
                    if (check) Console.WriteLine($"Not formatted: {file}");
                    else if (!quiet) Console.WriteLine($"Formatted {file}.");
                }
            }
            catch (DecoderFallbackException)
            {
                Console.Error.WriteLine($"{file}: error cli.invalidEncoding: Expected valid UTF-8.");
                failed++;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"{file}: error cli.io: {exception.Message}");
                failed++;
            }
        }

        if (!quiet) Console.WriteLine($"{count} {(count == 1 ? "file" : "files")}, {changed} {(check ? "not formatted" : "changed")}{(failed > 0 ? $", {failed} with errors" : "")}.");
        return failed > 0 || check && changed > 0 ? 1 : 0;
    }

    // The formatted text of a file, or null with the errors for which it stays as it is.
    internal static (string? Text, IReadOnlyList<ToolFinding> Findings) Format(string path, string text, GesSourceKind kind, GesLayoutOptions options)
    {
        var result = GesSourceFormatter.Format(text, kind, options);
        if (result.Errors.Count == 0) return (result.Text, []);
        var lines = new GesTextLines(text);
        return (null, [.. result.Errors.Select(error =>
        {
            var (line, column) = lines.PlaceOf(error.Start);
            var (endLine, endColumn) = lines.PlaceOf(error.End);
            return new ToolFinding(path, error.Code, error.Message, line, column, endLine, endColumn);
        })]);
    }

    internal static GesSourceKind? KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".ges" => GesSourceKind.Script,
        ".gess" => GesSourceKind.Schema,
        ".gesd" => GesSourceKind.Document,
        _ => null
    };

    // The files of a directory in the order of their names, each folder behind the files beside it.
    private static void Collect(string directory, List<string> files)
    {
        var entries = Directory.EnumerateFileSystemEntries(directory).Where(static entry => !Path.GetFileName(entry).StartsWith('.') && !BuildGlob.IsLink(entry)).ToList();
        entries.Sort(static (left, right) => GesText.ScalarComparer.Compare(Path.GetFileName(left), Path.GetFileName(right)));
        foreach (var entry in entries)
            if (KindOf(entry) is not null && !Directory.Exists(entry)) files.Add(directory.EndsWith('/') ? directory + Path.GetFileName(entry) : directory + "/" + Path.GetFileName(entry));
        foreach (var entry in entries)
            if (Directory.Exists(entry)) Collect(directory.EndsWith('/') ? directory + Path.GetFileName(entry) : directory + "/" + Path.GetFileName(entry), files);
    }

    private static int UsageError(string message)
    {
        Console.Error.WriteLine($"error cli.usage: {message} Run 'dotnet ges format --help' for usage.");
        return 2;
    }
}
