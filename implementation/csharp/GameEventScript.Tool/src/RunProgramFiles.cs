// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Tool;

internal static class RunProgramFiles
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    // The messages `run` itself delivers and takes, which programs handle and send without any import.
    private static readonly GesMessageSignature[] Received = [GesMessageSignature.Create("Main", ["args"])];
    private static readonly string[] Taken = ["ConsoleOut", "ConsoleErr", "ErrorCode"];

    internal static GesProgramBuilder Builder(ToolSchemaSet? schemas) => ToolSchemas.Builder(schemas).WithHostMessages(Received, Taken);

    internal static GameEventScriptProgram Compile(IReadOnlyList<string> paths, ToolSchemaSet? schemas, ref string? activePath, bool printWarnings = false)
    {
        var builder = Builder(schemas);
        foreach (var path in paths)
        {
            activePath = path;
            builder.AddScript(StrictUtf8.GetString(File.ReadAllBytes(path)), path);
        }
        var program = builder.Compile();
        if (printWarnings) CompileReport.WriteWarnings(builder.Warnings);
        return program;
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
