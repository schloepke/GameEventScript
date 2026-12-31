// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Tests.Conformance;

internal static class AdapterCompiler
{
    internal static GameEventScriptProgram Compile(JsonElement test, ulong programVersion = 0, string? programId = null) => Compile(test, null, programVersion, programId);

    // Also gives the findings of the validation, in report order.
    internal static GameEventScriptProgram Compile(JsonElement test, List<GesDiagnostic>? findings, ulong programVersion = 0, string? programId = null)
    {
        var builder = new GesProgramBuilder();
        if (AdapterHandles.From(test) is { } handles) handles.Configure(builder);
        else if (test.TryGetProperty("schemas", out var schemas))
        {
            if (Texts(schemas) is { } texts) builder.WithSchemas(GesSchemaSet.Parse(texts.Select((text, index) => new GesSchemaSource($"schemas-{index + 1}.gess", text)).ToArray()), Texts(test.GetProperty("open")));
            builder.WithImports(Texts(test.GetProperty("imports"))!);
        }
        else GameEventScriptConformanceEnvironment.Configure(builder);
        foreach (var source in test.GetProperty("sources").EnumerateArray())
            if (programId is null || source.GetProperty("program").GetString() == programId) builder.AddScript(source.GetProperty("text").GetString()!, source.GetProperty("name").GetString()!);
        var options = test.GetProperty("compile");
        builder.WithMessageStrictness(GameEventScriptConformanceEnvironment.Strictness(options));
        var debug = GesDebugInfoOptions.None;
        foreach (var item in options.GetProperty("debugInfo").EnumerateArray())
            debug |= item.GetString() switch
            {
                "debugSymbols" => GesDebugInfoOptions.DebugSymbols,
                "sourceMap" => GesDebugInfoOptions.SourceMap,
                "sourceArchive" => GesDebugInfoOptions.SourceArchive,
                _ => throw new ArgumentException("Invalid debug option.")
            };
        var validation = builder.Validate();
        findings?.AddRange(validation.Diagnostics);
        var program = builder.Compile(validation, new GesCompileOptions { DebugInfo = debug, ProgramVersion = programVersion });
        if (options.GetProperty("binaryRoundTrip").GetBoolean()) program = GameEventScriptProgram.Read(program.Encode());
        return program;
    }

    internal static void ValidateImports(JsonElement test)
    {
        _ = Texts(test.GetProperty("schemas"));
        _ = Texts(test.GetProperty("open"));
        if (Texts(test.GetProperty("imports")) is null) throw new ArgumentException("Imports are a list.");
    }

    private static string[]? Texts(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.EnumerateArray().Select(text => text.GetString()!).ToArray();
}
