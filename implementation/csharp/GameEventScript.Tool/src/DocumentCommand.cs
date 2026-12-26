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
  check   Read GES documents and report the first error of each with its line and column.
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
                if (schemas is not null)
                {
                    var bound = schemas.BindParameters(parameterArguments);
                    if (bound != 0) return bound;
                }
                var host = programArguments.Count == 0 ? null : ProgramHost(programArguments, schemaArguments, ref activePath);
                var failed = 0;
                var documents = 0;
                var stores = new List<(string Path, string[] Types)>();
                // The states of the types the stores of the check hold: a document of one is read after the stores.
                var states = schemas is null ? [] : StoreStates(paths, storeTypes, schemas, host);
                var deferred = new List<(string Path, string Source, string State)>();
                // An unreadable file fails like an invalid one; the remaining files are still checked.
                foreach (var path in paths)
                {
                    try
                    {
                        var source = StrictUtf8.GetString(File.ReadAllBytes(path));
                        if (ToolStores.IsStore(source, out var types))
                        {
                            if (schemas is null && host is null) return UsageError($"The store file '{path}' needs --schema or --program.");
                            if (stores.Exists(store => store.Path == path)) return UsageError($"The store file '{path}' is given twice.");
                            stores.Add((path, types));
                            continue;
                        }
                        documents++;
                        // A document that names its schema may write bare names, which only the schema check reads
                        // (specs/Documents.md#type-directed-names); it reports reading errors as well.
                        // A built-in schema needs no --schema (specs/Build.md#built-in-schemas).
                        var documentSchemas = schemas ?? ToolDocumentSchemas.Builtin;
                        var header = ToolDocumentSchemas.Header(source);
                        // A state document may be as large as a store file, with or without its store in this check. Every other
                        // document has the limits of GesDocument.Parse, so that a valid one reads in the application as well.
                        var isState = header.Kind == GesDocumentSchemaSyntax.Type && (schemas?.IsState(header.Name) == true || host?.IsInternalState(header.Name) == true);
                        var limits = isState ? GesDocumentLimits.Stores : GesDocumentLimits.Default;
                        if (header.Kind == GesDocumentSchemaSyntax.Type && states.Contains(header.Name)) deferred.Add((path, source, header.Name));
                        else if (documentSchemas.Checks(header))
                        {
                            if (!documentSchemas.Check(path, source, header, limits)) failed++;
                        }
                        else if (Read(path, source, limits) is null) failed++;
                    }
                    catch (DecoderFallbackException exception)
                    {
                        Console.Error.WriteLine($"{path}: error cli.invalidEncoding: {exception.Message}");
                        failed++;
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        Console.Error.WriteLine($"error cli.io: {exception.Message}");
                        failed++;
                    }
                }
                if (storeTypes.Count > 0 && stores.Count == 0) return UsageError("--store needs a store file.");
                if (programArguments.Count > 0 && stores.Count == 0) return UsageError("--program needs a store file.");
                IReadOnlyList<GesStore>? read = null;
                if (stores.Count > 0) failed += ToolStores.Check(stores, storeTypes, schemas, host, quiet, out read);
                foreach (var (path, source, state) in deferred)
                    if (read is not null && !ToolStores.CheckState(path, source, read.First(store => !store.Type.IsInternal && store.Type.StateName == state), read)) failed++;
                if (!quiet && failed == 0 && documents > 0) Console.WriteLine(documents == 1 ? $"Checked {paths.Find(path => !stores.Exists(store => store.Path == path))}." : $"Checked {documents} documents.");
                return failed == 0 ? 0 : 1;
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
        var handleTypes = ToolSchemas.Load(schemaArguments, ref activePath);
        var paths = CompileSources.Expand(arguments);
        var binaryCount = paths.Count(path => string.Equals(Path.GetExtension(path), ".gesb", StringComparison.OrdinalIgnoreCase));
        if (binaryCount > 0 && binaryCount != paths.Count) throw new ArgumentException("--program accepts either source files compiled together or binary files; inputs cannot be mixed.");
        var programs = new List<GameEventScriptProgram>();
        if (binaryCount == 0) programs.Add(RunProgramFiles.Compile(paths, handleTypes, ref activePath));
        else
            foreach (var path in paths)
            {
                activePath = path;
                programs.Add(RunProgramFiles.ReadBinary(path, handleTypes));
            }
        return ToolSchemas.ProgramHost(programs, handleTypes);
    }

    // The state names of the handle types with a schema that the store files among the paths hold: the types of --store,
    // otherwise every type their headers name. Unreadable files are skipped here; the check reports them.
    private static HashSet<string> StoreStates(List<string> paths, List<string> selected, ToolDocumentSchemas schemas, GameEventScriptHost? host)
    {
        var states = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            string text;
            try
            {
                text = StrictUtf8.GetString(File.ReadAllBytes(path));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                continue;
            }
            if (!ToolStores.IsStore(text, out var types)) continue;
            foreach (var name in selected.Count > 0 ? selected.ToArray() : types)
                if (host?.InternalHandleType(name) is null && schemas.HandleType(name) is { HasState: true } type) states.Add(type.StateName);
        }
        return states;
    }

    // Reads one document and reports its error as `path(line,column): error code: message`.
    private static GesDocument? Read(string path, string text, GesDocumentLimits limits)
    {
        var document = ToolDocuments.Read(text, limits, out var error);
        if (error is { } found) Console.Error.WriteLine(ToolDocuments.Format(path, found));
        return document;
    }

    private static int UsageError(string message)
    {
        Console.Error.WriteLine($"error cli.usage: {message} Run 'dotnet ges document --help' for usage.");
        return 2;
    }
}
