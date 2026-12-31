// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Tool;

internal static class CompileCommand
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private const string CheckHelpText = """
Usage:
  dotnet ges check <source.ges> [more.ges ...] [--schema <file.gess> ...] [--import '<import>' ...] [--open '<import>' ...]
                   [--messages off|warn|error] [--ranges] [-v | -q]

Options:
  --schema <file.gess> Load a schema set and import its handle types, external types and
                      extension namespaces. Repeatable.
  --import '<import>' Import what the text names instead, as 'import' does in a source, such as
                      '@Target' or 'inbound DamageEvents leading (drone)'. '' imports
                      nothing. It also replaces the messages of 'run', which are imported
                      otherwise: 'inbound Main' and 'outbound Console by name'. Without
                      --schema it names the modules of GES and the CLI, 'ges.geometry',
                      'ges.host' and 'ges.cli'. Repeatable.
  --open '<import>'   Let sources import only what the given texts name; '' opens nothing.
                      Without it everything is open. Repeatable; needs --schema.
  --messages <level>  Report handlers that no message reaches and sends that nothing takes:
                      'off' not at all, 'warn' as warnings (default), 'error' as errors.
  --ranges            Print where each error and warning ends too: path(line,column,endLine,endColumn).
  -v, --verbose       Include bindings, dependencies, bytecode size, and resource requirements.
  -q, --quiet         Suppress success output. Errors and warnings are still reported.
  -h, --help          Show this help.
  --                  Treat remaining arguments as file names.

Sources are compiled and validated together without writing a binary or executing
handlers. Source order, UTF-8 decoding, and file-name patterns match 'dotnet ges compile'.
Checking does not resolve host extensions, external types or handle resolvers against a runtime registry.
""";

    private const string HelpText = """
Usage:
  dotnet ges compile <source.ges> [more.ges ...] [-o <output.gesb>] [--schema <file.gess> ...]
                     [--import '<import>' ...] [--open '<import>' ...] [--messages off|warn|error]
                     [--no-debug] [--ranges] [-v | -q]

Options:
  -o, --output <path>  Output file. Required for multiple sources; otherwise defaults to source.gesb.
  --schema <file.gess> Load a schema set and import its handle types, external types and
                      extension namespaces. Repeatable.
  --import '<import>' Import what the text names instead, as 'import' does in a source, such as
                      '@Target' or 'inbound DamageEvents leading (drone)'. '' imports
                      nothing. It also replaces the messages of 'run', which are imported
                      otherwise: 'inbound Main' and 'outbound Console by name'. Without
                      --schema it names the modules of GES and the CLI, 'ges.geometry',
                      'ges.host' and 'ges.cli'. Repeatable.
  --open '<import>'   Let sources import only what the given texts name; '' opens nothing.
                      Without it everything is open. Repeatable; needs --schema.
  --messages <level>  Report handlers that no message reaches and sends that nothing takes:
                      'off' not at all, 'warn' as warnings (default), 'error' as errors.
  --no-debug          Omit debug symbols, source map, and source archive.
  --ranges            Print where each error and warning ends too: path(line,column,endLine,endColumn).
  -v, --verbose       Include bindings, dependencies, bytecode size, and resource requirements.
  -q, --quiet         Suppress successful compilation output. Errors and warnings are still reported.
  -h, --help          Show this help.
  --                  Treat remaining arguments as file names.

Sources are compiled together in argument order. File-name patterns such as
"scripts/*.ges" expand in scalar order; directory wildcards and recursion are not supported.
Repeated paths are included once, keeping their first position.
Output directories are created as needed. Existing output is replaced after
successful compilation. Source files must be UTF-8, with an optional UTF-8 BOM.
The schema files of --schema are read as one set; file-name patterns expand as for sources.
""";

    internal static int Run(string[] arguments, bool checkOnly = false)
    {
        if (arguments is ["--help"] or ["-h"])
        {
            Console.WriteLine(checkOnly ? CheckHelpText : HelpText);
            return 0;
        }

        var sourceArguments = new List<string>();
        var schemaOptions = new ToolSchemaOptions();
        string? outputPath = null;
        var debugInfo = GesDebugInfoOptions.All;
        var ranges = false;
        var verbose = false;
        var quiet = false;
        var parseOptions = true;
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (parseOptions && argument == "--")
            {
                parseOptions = false;
            }
            else if (!checkOnly && parseOptions && argument is "-o" or "--output")
            {
                if (outputPath is not null || index + 1 == arguments.Length || arguments[index + 1].StartsWith('-'))
                    return UsageError("Specify one output path after -o or --output. Prefix a path starting with '-' with './'.");
                outputPath = arguments[++index];
            }
            else if (parseOptions && schemaOptions.Read(arguments, ref index, out var schemaError))
            {
                if (schemaError is not null) return UsageError(schemaError);
            }
            else if (!checkOnly && parseOptions && argument == "--no-debug")
            {
                debugInfo = GesDebugInfoOptions.None;
            }
            else if (parseOptions && argument == "--ranges")
            {
                ranges = true;
            }
            else if (parseOptions && argument is "-v" or "--verbose")
            {
                verbose = true;
            }
            else if (parseOptions && argument is "-q" or "--quiet")
            {
                quiet = true;
            }
            else if (parseOptions && argument.StartsWith('-'))
            {
                return UsageError($"Unknown {(checkOnly ? "check" : "compile")} option '{argument}'.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(argument)) return UsageError("Source paths must not be empty.");
                sourceArguments.Add(argument);
            }
        }

        if (sourceArguments.Count == 0) return UsageError("Specify at least one source file to compile.");
        if (outputPath is not null && string.IsNullOrWhiteSpace(outputPath)) return UsageError("The output path must not be empty.");
        if (verbose && quiet) return UsageError("--verbose and --quiet cannot be combined.");
        if (schemaOptions.Error is { } missingSchema) return UsageError(missingSchema);

        var showsNote = !quiet && schemaOptions.Messages is null;
        string? activeSourcePath = null;
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var sourcePaths = CompileSources.Expand(sourceArguments);
            if (!checkOnly)
            {
                if (sourcePaths.Count > 1 && outputPath is null) return UsageError("Specify -o or --output when compiling multiple source files.");
                outputPath = Path.GetFullPath(outputPath ?? Path.ChangeExtension(sourcePaths[0], ".gesb"));
                var outputPathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                foreach (var sourcePath in sourcePaths)
                    if (string.Equals(Path.GetFullPath(sourcePath), outputPath, outputPathComparison)) return UsageError("Source and output must be different files.");
            }

            var builder = ToolSchemas.Builder(schemaOptions.Load(ref activeSourcePath), schemaOptions.Messages ?? GesMessageStrictness.Warn, isRun: false).WithDebugInfo(debugInfo);
            foreach (var sourcePath in sourcePaths)
            {
                activeSourcePath = sourcePath;
                builder.AddScript(StrictUtf8.GetString(File.ReadAllBytes(sourcePath)), sourcePath);
            }
            var program = CompileReport.Compile(builder, printsWarnings: true, ranges, showsNote);
            if (checkOnly)
            {
                stopwatch.Stop();
                if (!quiet) CompileReport.WriteCheck(Console.Out, program, sourcePaths, stopwatch.Elapsed, verbose);
                return 0;
            }
            var bytes = program.Encode();
            ToolFileOutput.Write(outputPath!, bytes);
            stopwatch.Stop();
            if (!quiet) CompileReport.Write(Console.Out, program, sourcePaths, outputPath!, bytes.Length, stopwatch.Elapsed, verbose);
            return 0;
        }
        catch (GesCompileException exception)
        {
            CompileReport.Write(exception.Diagnostics, ranges, showsNote);
            return 1;
        }
        catch (GesSchemaException exception)
        {
            ToolSchemas.Report(exception);
            return 1;
        }
        catch (DecoderFallbackException exception)
        {
            Console.Error.WriteLine($"{activeSourcePath}: error cli.invalidEncoding: {exception.Message}");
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
        int UsageError(string message)
        {
            Console.Error.WriteLine($"error cli.usage: {message} Run 'dotnet ges {(checkOnly ? "check" : "compile")} --help' for usage.");
            return 2;
        }
    }

}
