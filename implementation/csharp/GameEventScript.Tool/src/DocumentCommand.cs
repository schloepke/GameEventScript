// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

internal static class DocumentCommand
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private const string HelpText = """
Usage:
  dotnet ges document check <data.gesd> [more.gesd ...] [--schema <file.gess> ...] [--param <name>=<literal> ...] [-q]
  dotnet ges document check <store.gesd> ... [--schema <file.gess> ...] [--program <file.ges|.gesb> ...] [--store @<Type> ...] [-q]
  dotnet ges document format <data.gesd> [--schema <file.gess> ...] [--blocks] [-o <output.gesd>] [--color]

Commands:
  check   Read GES documents and report every error with its line and column.
  format  Print a GES document in the recommended layout.

Options:
  --schema <file.gess> Check each document against the schema its header names, or
                       format it as that check reads it; repeatable.
  --param <n>=<v>      Check against the schemas of --schema with the parameter n bound to
                       the literal v, such as worldWidth=2000m; repeatable.
  --blocks             With a schema, format records of schemas with a block form
                       as blocks where they read back as the same records.
  --program <file>     Read the internal stores of this Program: sources are compiled
                       together, .gesb files are read; repeatable.
  --store @<Type>      Read only this handle type from the store files; repeatable.
  -o, --output <path>  Write the formatted document to a UTF-8 file instead of stdout.
  --color              Color terminal output (unless NO_COLOR is set).
  -q, --quiet          Hide the success report of check.
  -h, --help           Show this help.
  --                   Treat remaining arguments as file names.

Reading follows the strict document rules: unquoted Text, duplicate keys and
invalid literals are errors. Formatting drops comments and layout but keeps the
entry order of every Map; the output reads back to an equal document. An existing
output file is replaced only after successful reading. The schema reference is
kept; without --schema, schema files are not read and bare names are errors. With --schema, format checks a document
with a header against its schema first and writes the values its fields read by
name bare and nested records as Maps; with --blocks, records of schemas with a
block form as blocks wherever reading the block back gives the same record.

With --schema, check reads the given files as one schema set and checks every
document with a header against its schema: :Schema(:Name) names a schema of the
set, :Schema('file.gess') a file relative to the document that must be one of the
given files. A schema that the set does not hold is schema.unknownName. Documents
without a header are only read. A parameter of --param must be declared by a source
of --schema with a literal of its kind and unit (build.unknownParameter,
build.parameterType, exit code 2); a bound whose parameter has no value is not checked.

The CLI also knows GES's own schemas, such as :GesBuild of build files (list them
with 'dotnet ges schema builtin'). A document whose header names one is checked and
formatted against it without --schema; a schema of --schema of that name comes first.

A document with a :Store(@Type, ...) header is a store file and needs --schema
or --program. Check reads all given store files together as the roots of one read
and reports every error: without --store every handle type their headers name,
with --store only the named types, which every store file must hold. Imports are
read relative to the directory of their root file and cannot leave it. Entries
may pin entries of every type of the read. A document whose header names the state
of a type the check reads as a store is read as that state, after the stores: its
references and handles name entries of the stores read, its own type's included, as
those of a root entry do; when the stores have errors, it is not read. An internal
type that a Program of --program declares is read against that Program as its host
loads it: its record constructor fills defaults and checks the field rules. Other
types come from the schemas of --schema.
""";

    internal static int Run(string[] arguments)
    {
        if (arguments is [] or ["--help"] or ["-h"])
        {
            Console.WriteLine(HelpText);
            return arguments.Length == 0 ? 2 : 0;
        }
        if (arguments[0] is not ("check" or "format")) return UsageError($"Unknown document command '{arguments[0]}'.");
        var check = arguments[0] == "check";
        var paths = new List<string>();
        var schemaArguments = new List<string>();
        var storeTypes = new List<string>();
        var programArguments = new List<string>();
        var parameterArguments = new List<string>();
        string? outputPath = null;
        var quiet = false;
        var color = false;
        var blocks = false;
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
            else if (parseOptions && !check && argument is "-o" or "--output")
            {
                if (outputPath is not null || index + 1 == arguments.Length || arguments[index + 1].StartsWith('-'))
                    return UsageError("Specify one output path after -o or --output. Prefix a path starting with '-' with './'.");
                outputPath = arguments[++index];
            }
            else if (parseOptions && check && argument is "-q" or "--quiet") quiet = true;
            else if (parseOptions && argument == ToolSchemas.Option)
            {
                if (index + 1 == arguments.Length || arguments[index + 1].StartsWith('-') || string.IsNullOrWhiteSpace(arguments[index + 1]))
                    return UsageError("Specify a schema path after --schema; prefix a path starting with '-' with './'.");
                schemaArguments.Add(arguments[++index]);
            }
            else if (parseOptions && check && argument == "--param")
            {
                if (index + 1 == arguments.Length) return UsageError("Specify name=literal after --param.");
                var parameter = arguments[++index];
                if (parameter.IndexOf('=') <= 0) return UsageError("A parameter is written name=literal.");
                parameterArguments.Add(parameter);
            }
            else if (parseOptions && check && argument == "--program")
            {
                if (index + 1 == arguments.Length || arguments[index + 1].StartsWith('-') || string.IsNullOrWhiteSpace(arguments[index + 1]))
                    return UsageError("Specify a program path after --program; prefix a path starting with '-' with './'.");
                programArguments.Add(arguments[++index]);
            }
            else if (parseOptions && check && argument == ToolStores.Option)
            {
                if (index + 1 == arguments.Length || !arguments[index + 1].StartsWith('@') || arguments[index + 1].Length == 1)
                    return UsageError("Specify a handle type after --store, for example '--store @Unit'.");
                var type = arguments[++index][1..];
                if (storeTypes.Contains(type)) return UsageError($"The handle type @{type} is given twice with --store.");
                storeTypes.Add(type);
            }
            else if (parseOptions && !check && argument == "--blocks") blocks = true;
            else if (parseOptions && !check && argument == "--color") color = Environment.GetEnvironmentVariable("NO_COLOR") is null;
            else if (parseOptions && argument.StartsWith('-')) return UsageError($"Unknown document {arguments[0]} option '{argument}'.");
            else if (string.IsNullOrWhiteSpace(argument)) return UsageError("Document paths must not be empty.");
            else paths.Add(argument);
        }

        if (paths.Count == 0) return UsageError("Specify a document file.");
        if (storeTypes.Count > 0 && schemaArguments.Count == 0 && programArguments.Count == 0) return UsageError("--store needs --schema or --program.");
        if (parameterArguments.Count > 0 && schemaArguments.Count == 0) return UsageError("--param needs --schema.");
        if (!check && paths.Count > 1) return UsageError("Format accepts exactly one document file.");
        if (outputPath is not null && string.IsNullOrWhiteSpace(outputPath)) return UsageError("The output path must not be empty.");
        string? activePath = null;
        try
        {
            if (check)
            {
                var schemas = ToolDocumentSchemas.Load(schemaArguments, ref activePath);
                if (schemas?.BindParameters(parameterArguments) is { } unbound)
                {
                    ToolFinding.Print([unbound]);
                    return 2;
                }
                var host = programArguments.Count == 0 ? null : ProgramHost(programArguments, schemaArguments, ref activePath);
                var result = ToolDocumentChecks.Check(ToolFiles.Disk, paths, schemas, host, storeTypes);
                ToolFinding.Print(result.Findings);
                if (result.Usage is { } usage) return UsageError(usage);
                if (!quiet && result.Stores is not null) ToolStores.Report(result.Stores);
                if (!quiet && result.Failed == 0 && result.Documents > 0)
                    Console.WriteLine(result.Documents == 1 ? $"Checked {paths.Find(path => !result.StoreFiles.Exists(store => store.Path == path))}." : $"Checked {result.Documents} documents.");
                return result.Failed == 0 ? 0 : 1;
            }

            activePath = paths[0];
            if (outputPath is not null)
            {
                outputPath = Path.GetFullPath(outputPath);
                var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (string.Equals(Path.GetFullPath(paths[0]), outputPath, comparison)) return UsageError("Input and output must be different files.");
            }
            var input = StrictUtf8.GetString(File.ReadAllBytes(paths[0]));
            string text;
            // With --schema or a built-in schema, a document with a schema header is formatted as its check reads it, bare
            // names included.
            var formatSchemas = ToolDocumentSchemas.Load(schemaArguments, ref activePath) ?? ToolDocumentSchemas.Builtin;
            var formatHeader = ToolDocumentSchemas.Header(input);
            if (formatSchemas.Checks(formatHeader))
            {
                activePath = paths[0];
                if (formatSchemas.Format(paths[0], input, formatHeader, new GesDocumentFormat { Blocks = blocks }) is not { } formatted) return 1;
                text = formatted;
            }
            else if (blocks && schemaArguments.Count == 0) return UsageError("--blocks needs --schema or a document whose header names a built-in schema.");
            else if (ToolDocuments.FormatText(input, out var error) is { } formatted) text = formatted;
            else
            {
                Console.Error.WriteLine(ToolDocuments.Format(paths[0], error!.Value));
                return 1;
            }
            if (outputPath is not null)
            {
                ToolFileOutput.Write(outputPath, StrictUtf8.GetBytes(text));
                Console.WriteLine($"Formatted {paths[0]} -> {outputPath}.");
                return 0;
            }
            if (!Console.IsOutputRedirected) text = ToolTextDisplay.ExpandTabs(text);
            Console.Write(color && !Console.IsOutputRedirected ? RunHighlighting.RenderDocument(text) : text);
            return 0;
        }
        catch (GesSchemaException exception)
        {
            ToolSchemas.Report(exception);
            return 1;
        }
        catch (GesCompileException exception)
        {
            foreach (var diagnostic in exception.Diagnostics) RunObserver.WriteDiagnostic(diagnostic, "compile");
            return 1;
        }
        catch (GesProgramFormatException exception)
        {
            RunObserver.WriteDiagnostic(exception.Diagnostic, activePath ?? "decode");
            return 1;
        }
        catch (GesDynamicLinkException exception)
        {
            foreach (var diagnostic in exception.Diagnostics) RunObserver.WriteDiagnostic(diagnostic, "link");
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
        catch (ArgumentException exception)
        {
            return UsageError(exception.Message);
        }
    }

    // The Programs of --program on a loading host: source files are compiled together with the handle types of --schema,
    // .gesb files are read and loaded in order; both kinds cannot be mixed, as for run.
    private static GameEventScriptHost ProgramHost(IReadOnlyList<string> arguments, IReadOnlyList<string> schemaArguments, ref string? activePath)
    {
        var schemas = ToolSchemas.Load(schemaArguments, ref activePath);
        var paths = CompileSources.Expand(arguments);
        var binaryCount = paths.Count(path => string.Equals(Path.GetExtension(path), ".gesb", StringComparison.OrdinalIgnoreCase));
        if (binaryCount > 0 && binaryCount != paths.Count) throw new ArgumentException("--program accepts either source files compiled together or binary files; inputs cannot be mixed.");
        var programs = new List<GameEventScriptProgram>();
        if (binaryCount == 0) programs.Add(RunProgramFiles.Compile(paths, schemas, ref activePath));
        else
            foreach (var path in paths)
            {
                activePath = path;
                programs.Add(RunProgramFiles.ReadBinary(path, schemas));
            }
        return ToolSchemas.ProgramHost(programs, schemas);
    }

    private static int UsageError(string message)
    {
        Console.Error.WriteLine($"error cli.usage: {message} Run 'dotnet ges document --help' for usage.");
        return 2;
    }
}
