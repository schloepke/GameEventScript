// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// A build file as `ges build`, `ges launch` and the language server read it (specs/Build.md#running-a-build): the document check,
// build.local.gesd with the variables, and the build validation.
internal sealed class BuildReading
{
    // The build file, null when it cannot be used, which the findings then explain.
    internal BuildFile? File { get; private set; }

    internal List<ToolFinding> Findings { get; } = [];

    // Reads the file at an absolute path, which findings name `display`, and its build.local.gesd, named relative to `current`.
    internal static BuildReading Read(ToolFiles files, string fullPath, string display, string current, IReadOnlyDictionary<string, string> variables)
    {
        var reading = new BuildReading();
        var findings = reading.Findings;
        if (!files.Exists(fullPath))
        {
            findings.Add(new ToolFinding(display, "build.notFound", "The build file does not exist."));
            return reading;
        }
        if (Text(files, fullPath, display, findings) is not { } text) return reading;
        findings.AddRange(CheckDocument(display, text, "GesBuild", static source => GesBuild.FromDocument(source)));
        if (findings.Count > 0) return reading;
        var directory = Path.GetDirectoryName(fullPath)!;
        var local = BuildLocal.Read(files, directory, current, findings);
        if (local is null) return reading;
        var file = BuildFile.Read(text, directory, new BuildFile.VariableSources(variables, local.Values, Environment.GetEnvironmentVariable));
        findings.AddRange(file.Diagnostics.OrderBy(diagnostic => diagnostic.Offset).Select(diagnostic => ToolFinding.Of(diagnostic, display, text)));
        findings.AddRange(local.Findings(file));
        if (findings.Count == 0) reading.File = file;
        return reading;
    }

    // The text of a file, or null with the reason among the findings.
    internal static string? Text(ToolFiles files, string path, string display, List<ToolFinding> findings)
    {
        try
        {
            return files.Read(path);
        }
        catch (DecoderFallbackException exception)
        {
            findings.Add(ToolFinding.Of(exception, display));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            findings.Add(ToolFinding.Of(exception, display));
        }
        return null;
    }

    // Checks a document against a built-in schema as `document check` does; `read` is the generated model's reading, which reports the
    // first error of one whose header does not name the schema.
    internal static IReadOnlyList<ToolFinding> CheckDocument(string display, string text, string schema, Action<string> read)
    {
        var header = ToolDocumentSchemas.Header(text);
        if (header.Kind == GesDocumentSchemaSyntax.Type && header.Name == schema) return ToolDocumentSchemas.Builtin.Check(display, text, header, GesDocumentLimits.Default);
        try
        {
            read(text);
            return [];
        }
        catch (GesDocumentException exception)
        {
            return [new ToolFinding(display, exception.Code, exception.Message, exception.Line, exception.Column)];
        }
    }
}
