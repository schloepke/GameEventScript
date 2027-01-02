// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using BindEntry = GameEventScript.Api.GesBindingSegment.Entry;
using BindKind = GameEventScript.Api.GesBinaryBindKind;

namespace GameEventScript.Tool;

internal static class CompileReport
{
    // Prints findings of the compiler to stderr in the given order, also under --quiet; warnings never change the exit code.
    // `showsNote` tells how to turn the message checks off, when one of them is among the findings.
    internal static void Write(IReadOnlyList<GesDiagnostic> findings, bool ranges = false, bool showsNote = false)
    {
        foreach (var finding in findings) Console.Error.WriteLine($"{Place(finding, ranges)}: {Severity(finding)} {finding.Code}: {finding.Message}");
        if (showsNote) WriteNote(findings);
    }

    internal static void WriteNote(IReadOnlyList<GesDiagnostic> findings)
    {
        if (findings.Any(finding => finding.Code is GesDiagnosticCodes.ValidateUnreachableHandler or GesDiagnosticCodes.ValidateUndeliverableSend))
            Console.Error.WriteLine("note: Messages are checked against what schemas declare and imports bring. '--messages off' turns that off.");
    }

    internal static string Severity(GesDiagnostic finding) => finding.Severity == GesDiagnosticSeverity.Warning ? "warning" : "error";

    // Compiles the sources of a builder. With `printsWarnings` a failed validation throws all its findings, so that the caller prints one
    // list, and the warnings of a successful one are printed.
    internal static GameEventScriptProgram Compile(GesProgramBuilder builder, bool printsWarnings, bool ranges = false, bool showsNote = false)
    {
        var validation = builder.Validate();
        if (validation.HasErrors) throw new GesCompileException(printsWarnings ? validation.Diagnostics : validation.Diagnostics.Where(finding => finding.Severity == GesDiagnosticSeverity.Error).ToArray());
        if (printsWarnings) Write(validation.Diagnostics, ranges, showsNote);
        return builder.Compile(validation);
    }

    // What `check` reports of the sources of a builder: every finding of their validation, or its warnings and the errors of compiling them.
    internal static IReadOnlyList<GesDiagnostic> Check(GesProgramBuilder builder) => Check(builder, builder.Validate());

    internal static IReadOnlyList<GesDiagnostic> Check(GesProgramBuilder builder, GesScriptValidation validation)
    {
        if (validation.HasErrors) return validation.Diagnostics;
        try
        {
            builder.Compile(validation);
            return validation.Diagnostics;
        }
        catch (GesCompileException exception)
        {
            return [.. validation.Diagnostics, .. exception.Diagnostics];
        }
    }

    // Adds the script sources of these files, in which `activePath` names the one being read.
    internal static void AddScripts(GesProgramBuilder builder, ToolFiles files, IReadOnlyList<string> paths, ref string? activePath)
    {
        foreach (var path in paths)
        {
            activePath = path;
            builder.AddScript(files.Read(path), path);
        }
    }

    // Where a finding points: path(line,column), with `ranges` path(line,column,endLine,endColumn).
    private static string Place(GesDiagnostic finding, bool ranges)
    {
        var location = finding.SourceLocation;
        var place = location?.SourceName ?? "compile";
        if (location?.Line is not { } line) return place;
        return ranges ? $"{place}({line},{location.Column},{location.EndLine},{location.EndColumn})" : $"{place}({line},{location.Column ?? 1})";
    }

    internal static void Write(TextWriter writer, GameEventScriptProgram program, IReadOnlyList<string> sources, string outputPath, int fileSize, TimeSpan elapsed, bool verbose)
    {
        writer.WriteLine("Compiled successfully.");
        writer.WriteLine($"Sources ({sources.Count}):");
        foreach (var source in sources) writer.WriteLine($"  {source}");
        writer.WriteLine($"Output: {outputPath}");
        writer.WriteLine($"Module: {program.ModuleName}");
        var handlerCount = program.Bindings.Entries.Count(binding => binding.Kind is BindKind.MessageHandler or BindKind.MessageNameHandler or BindKind.ChangeRequestHandler);
        writer.WriteLine($"Handlers: {handlerCount}");
        writer.WriteLine($"File size: {fileSize} bytes");
        var debugSections = new List<string>();
        if (program.DebugSymbols is not null) debugSections.Add("symbols");
        if (program.SourceMap is not null) debugSections.Add("source map");
        if (program.SourceArchive is not null) debugSections.Add("source archive");
        writer.WriteLine($"Debug info: {(debugSections.Count == 0 ? "none" : string.Join(", ", debugSections))}");
        writer.WriteLine(FormattableString.Invariant($"Duration: {elapsed.TotalMilliseconds:F1} ms"));
        if (verbose) WriteDetails(writer, program);
    }

    internal static void WriteCheck(TextWriter writer, GameEventScriptProgram program, IReadOnlyList<string> sources, TimeSpan elapsed, bool verbose)
    {
        writer.WriteLine("Checked successfully.");
        writer.WriteLine($"Sources ({sources.Count}):");
        foreach (var source in sources) writer.WriteLine($"  {source}");
        writer.WriteLine($"Module: {program.ModuleName}");
        writer.WriteLine(FormattableString.Invariant($"Duration: {elapsed.TotalMilliseconds:F1} ms"));
        if (verbose) WriteDetails(writer, program);
    }

    private static void WriteDetails(TextWriter writer, GameEventScriptProgram program)
    {
        writer.WriteLine();
        writer.WriteLine($"Binary format: .gesb V{program.FormatVersion}");
        // V1 serializes each instruction as exactly 16 bytes, independent of CLR layout.
        writer.WriteLine($"Bytecode: {program.Code.Count} instructions, {16L * program.Code.Count} bytes (instruction data)");
        writer.WriteLine($"Required registers: {program.RequiredRegisterCount}");
        writer.WriteLine($"Required call stack depth: {program.RequiredCallStackDepth}");
        WriteBindings(writer, program, "Message bindings", BindKind.MessageHandler, BindKind.MessageNameHandler, BindKind.ChangeRequestHandler, BindKind.OutboundMessage);
        WriteExportedFunctions(writer, program);
        WriteBindings(writer, program, "Required extensions", BindKind.ExtensionCall);
        WriteBindings(writer, program, "Required external types", BindKind.ExternalType);
    }

    // The functions an application can call and what each call needs.
    private static void WriteExportedFunctions(TextWriter writer, GameEventScriptProgram program)
    {
        if (program.ExportedFunctions.Count == 0) return;
        writer.WriteLine($"Exported functions ({program.ExportedFunctions.Count}):");
        foreach (var function in program.ExportedFunctions)
        {
            var needs = function.Needs switch
            {
                GesFunctionNeeds.Nothing => "needs nothing",
                GesFunctionNeeds.Context => $"needs a context for {function.NeedsReason}",
                _ => $"needs a host for {function.NeedsReason}"
            };
            writer.WriteLine($"  {function.Name}({string.Join(", ", function.Labels)}) {needs}");
        }
    }

    private static void WriteBindings(TextWriter writer, GameEventScriptProgram program, string title, params BindKind[] kinds)
    {
        var entries = program.Bindings.Entries.Where(binding => kinds.Contains(binding.Kind)).ToArray();
        writer.WriteLine($"{title} ({entries.Length}):");
        foreach (var binding in entries)
        {
            var signature = FormatSignature(program, binding);
            var prefix = binding.Kind switch
            {
                BindKind.MessageHandler => "handler ",
                BindKind.MessageNameHandler => "handler ",
                BindKind.ChangeRequestHandler => "handler ",
                BindKind.OutboundMessage => "outbound ",
                _ => string.Empty
            };
            writer.WriteLine($"  {prefix}{signature}");
        }
    }

    private static string FormatSignature(GameEventScriptProgram program, BindEntry binding)
    {
        var name = program.StringConstants.Resolve(binding.Name);
        if (binding.Kind == BindKind.MessageNameHandler) return $"{name} as message";
        if (binding.Kind == BindKind.ChangeRequestHandler) return $"changeRequest(request) for @{name}";
        return $"{name}({string.Join(", ", binding.ArgumentNames.Select(program.StringConstants.Resolve))})";
    }
}
