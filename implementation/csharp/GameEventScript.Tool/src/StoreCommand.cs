// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// `store export`: reads store files as one read, as `document check` does, and writes their entries as a store export
// (specs/Documents.md#store-exports).
internal static class StoreCommand
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private const string HelpText = """
Usage:
  dotnet ges store export <store.gesd> [more.gesd ...] --schema <file.gess> ... [--store @<Type> ...] [--format json] [-o <output.json>]

Commands:
  export  Read store files and write their entries as one store export.

Options:
  --schema <file.gess> The schemas that declare the handle types of the stores; repeatable, required.
  --store @<Type>      Export only this handle type; repeatable. Without it, every type the headers name.
  --format json        The export format; json, the default, is the only one.
  -o, --output <path>  Write the export to a UTF-8 file instead of stdout.
  -h, --help           Show this help.
  --                   Treat remaining arguments as file names.

The given files are the roots of one read, as document check reads them, and every
error is reported. The export holds one store per handle type in code-point order of
the type names, each with its entries in id order: the handle with its version, the
state as a value object of value JSON V1 and the content hash of the state. It is
compact JSON followed by a line break, the same bytes in every port. Internal types
of a Program never leave their host and cannot be exported. An existing output file
is replaced only after a successful read.
""";

    internal static int Run(string[] arguments)
    {
        if (arguments is [] or ["--help"] or ["-h"])
        {
            Console.WriteLine(HelpText);
            return arguments.Length == 0 ? 2 : 0;
        }
        if (arguments[0] != "export") return UsageError($"Unknown store command '{arguments[0]}'.");
        var paths = new List<string>();
        var schemaArguments = new List<string>();
        var storeTypes = new List<string>();
        string? outputPath = null;
        string? format = null;
        var parseOptions = true;
        for (var index = 1; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (parseOptions && argument == "--") parseOptions = false;
            else if (parseOptions && argument is "--help" or "-h")
            {
                Console.WriteLine(HelpText);
                return 0;
            }
            else if (parseOptions && argument is "-o" or "--output")
            {
                if (outputPath is not null || index + 1 == arguments.Length || arguments[index + 1].StartsWith('-'))
                    return UsageError("Specify one output path after -o or --output. Prefix a path starting with '-' with './'.");
                outputPath = arguments[++index];
            }
            else if (parseOptions && argument == "--format")
            {
                if (format is not null || index + 1 == arguments.Length) return UsageError("Specify one format after --format: json.");
                format = arguments[++index];
                if (format != "json") return UsageError($"Unknown store export format '{format}'; the format is json.");
            }
            else if (parseOptions && argument == ToolSchemas.Option)
            {
                if (index + 1 == arguments.Length || arguments[index + 1].StartsWith('-') || string.IsNullOrWhiteSpace(arguments[index + 1]))
                    return UsageError("Specify a schema path after --schema; prefix a path starting with '-' with './'.");
                schemaArguments.Add(arguments[++index]);
            }
            else if (parseOptions && argument == ToolStores.Option)
            {
                if (index + 1 == arguments.Length || !arguments[index + 1].StartsWith('@') || arguments[index + 1].Length == 1)
                    return UsageError("Specify a handle type after --store, for example '--store @Unit'.");
                var type = arguments[++index][1..];
                if (storeTypes.Contains(type)) return UsageError($"The handle type @{type} is given twice with --store.");
                storeTypes.Add(type);
            }
            else if (parseOptions && argument.StartsWith('-')) return UsageError($"Unknown store export option '{argument}'.");
            else if (string.IsNullOrWhiteSpace(argument)) return UsageError("Store paths must not be empty.");
            else paths.Add(argument);
        }

        if (paths.Count == 0) return UsageError("Specify a store file.");
        if (schemaArguments.Count == 0) return UsageError("Store export needs --schema.");
        if (outputPath is not null && string.IsNullOrWhiteSpace(outputPath)) return UsageError("The output path must not be empty.");
        string? activePath = null;
        try
        {
            if (outputPath is not null)
            {
                outputPath = Path.GetFullPath(outputPath);
                var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (paths.Exists(path => string.Equals(Path.GetFullPath(path), outputPath, comparison))) return UsageError("Input and output must be different files.");
            }
            var schemas = ToolDocumentSchemas.Load(schemaArguments, ref activePath)!;
            var files = new List<(string Path, string[] Types)>();
            foreach (var path in paths)
            {
                activePath = path;
                var source = StrictUtf8.GetString(File.ReadAllBytes(path));
                if (!ToolStores.IsStore(source, out var types)) return UsageError($"'{path}' is no store file; a store file starts with a :Store(@Type, ...) header.");
                if (files.Exists(file => file.Path == path)) return UsageError($"The store file '{path}' is given twice.");
                files.Add((path, types));
            }
            var findings = new List<ToolFinding>();
            var failed = ToolStores.Read(ToolFiles.Disk, files, storeTypes, schemas, null, findings, out var stores);
            ToolFinding.Print(findings);
            if (failed > 0 || stores is null) return 1;
            var bytes = StrictUtf8.GetBytes(Export(stores, ref activePath));
            if (outputPath is null)
            {
                using var stdout = Console.OpenStandardOutput();
                stdout.Write(bytes);
                return 0;
            }
            ToolFileOutput.Write(outputPath, bytes);
            var entries = stores.Sum(store => store.Entries.Count);
            Console.WriteLine($"Exported {(stores.Count == 1 ? "1 store" : $"{stores.Count} stores")} with {(entries == 1 ? "1 entry" : $"{entries} entries")} -> {outputPath}.");
            return 0;
        }
        catch (GesSchemaException exception)
        {
            ToolSchemas.Report(exception);
            return 1;
        }
        catch (GesMessageFormatException exception)
        {
            Console.Error.WriteLine($"error {exception.Code}: The entry {activePath} cannot be written as value JSON V1.");
            return 1;
        }
        catch (DecoderFallbackException exception)
        {
            Console.Error.WriteLine($"{activePath}: error cli.invalidEncoding: {exception.Message}");
            return 1;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error cli.io: {exception.Message}");
            return 1;
        }
    }

    // The store export of the stores (specs/Documents.md#store-exports): compact JSON with properties in code-point order,
    // the stores in code-point order of their type names and the entries in id order, followed by a line feed.
    // `activePath` names the entry being written, which an entry without value JSON reports.
    private static string Export(IReadOnlyList<GesStore> stores, ref string? activePath)
    {
        var ordered = stores.OrderBy(store => store.Type.Name, GesText.ScalarComparer).ToList();
        var builder = new StringBuilder("{\"stores\":[");
        for (var storeIndex = 0; storeIndex < ordered.Count; storeIndex++)
        {
            var store = ordered[storeIndex];
            if (storeIndex > 0) builder.Append(',');
            builder.Append("{\"entries\":[");
            for (var index = 0; index < store.Entries.Count; index++)
            {
                var entry = store.Entries[index];
                activePath = entry.Handle.ToString();
                if (index > 0) builder.Append(',');
                builder.Append("{\"contentHash\":\"").Append(GesSchemaValues.ContentHash(store.Type, entry.Value).ToString());
                builder.Append("\",\"handle\":").Append(ValueObject(GesValue.GesHandle(entry.Handle)));
                builder.Append(",\"state\":").Append(ValueObject(entry.Value)).Append('}');
            }
            // Type names are ASCII names, which JSON writes unescaped.
            builder.Append(']');
            if (store.Type.Root is { } root) builder.Append(",\"root\":\"").Append(root.Name).Append('"');
            builder.Append(",\"type\":\"").Append(store.Type.Name).Append("\"}");
        }
        builder.Append("],\"version\":1}\n");
        return builder.ToString();
    }

    // One value object of value JSON V1, without the envelope, under the limits of value JSON.
    private static string ValueObject(GesValue value) => GesJson.Write(new GesMessageJsonCodec().Encode(value, 0));

    private static int UsageError(string message)
    {
        Console.Error.WriteLine($"error cli.usage: {message} Run 'dotnet ges store --help' for usage.");
        return 2;
    }
}
