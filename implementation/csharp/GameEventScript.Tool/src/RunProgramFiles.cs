// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Tool;

internal static class RunProgramFiles
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    // Messages are judged only for a run of Main: programs that a scenario, the console or another program meets exchange further ones.
    internal static GesProgramBuilder Builder(ToolSchemaSet? schemas, GesMessageStrictness messages = GesMessageStrictness.Off) => ToolSchemas.Builder(schemas, messages, isRun: true);

    internal static GameEventScriptProgram Compile(IReadOnlyList<string> paths, ToolSchemaSet? schemas, ref string? activePath, GesMessageStrictness messages = GesMessageStrictness.Off, bool printsWarnings = false, bool showsNote = false)
    {
        var builder = Builder(schemas, messages);
        foreach (var path in paths)
        {
            activePath = path;
            builder.AddScript(StrictUtf8.GetString(File.ReadAllBytes(path)), path);
        }
        return CompileReport.Compile(builder, printsWarnings, showsNote: showsNote);
    }

    internal static GameEventScriptProgram ReadOne(string path, ToolSchemaSet? schemas)
    {
        if (string.Equals(Path.GetExtension(path), ".gesb", StringComparison.OrdinalIgnoreCase)) return ReadBinary(path, schemas);
        string? activePath = path;
        return Compile([path], schemas, ref activePath);
    }

    // A binary Program carries the handle types it was compiled with; they must match the schemas of `--schema`.
    internal static GameEventScriptProgram ReadBinary(string path, ToolSchemaSet? schemas)
    {
        var program = GameEventScriptProgram.Read(File.ReadAllBytes(path));
        ToolSchemas.CheckImports(program, schemas);
        return program;
    }
}
