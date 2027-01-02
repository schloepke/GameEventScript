// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Editing;
using GameEventScript.Syntax;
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
        RequireEqualFindings(test, programId, validation);
        findings?.AddRange(validation.Diagnostics);
        var program = builder.Compile(validation, new GesCompileOptions { DebugInfo = debug, ProgramVersion = programVersion });
        if (options.GetProperty("binaryRoundTrip").GetBoolean()) program = GameEventScriptProgram.Read(program.Encode());
        return program;
    }

    // A validation without the compiler finds the same in every case of the corpus.
    private static void RequireEqualFindings(JsonElement test, string? programId, GesScriptValidation expected)
    {
        var validator = Validator(test, programId);
        var found = validator.WithMessageStrictness(GameEventScriptConformanceEnvironment.Strictness(test.GetProperty("compile"))).Validate();
        if (found.HasErrors != expected.HasErrors || !found.Diagnostics.SequenceEqual(expected.Diagnostics)) throw new InvalidOperationException("GesScriptValidator and GesProgramBuilder find different errors or warnings.");
    }

    private static GesScriptValidator Validator(JsonElement test, string? programId)
    {
        var validator = new GesScriptValidator();
        if (AdapterHandles.From(test) is { } handles) handles.Configure(validator);
        else if (test.TryGetProperty("schemas", out var schemas))
        {
            if (Texts(schemas) is { } texts) validator.WithSchemas(GesSchemaSet.Parse(texts.Select((text, index) => new GesSchemaSource($"schemas-{index + 1}.gess", text)).ToArray()), Texts(test.GetProperty("open")));
            validator.WithImports(Texts(test.GetProperty("imports"))!);
        }
        else GameEventScriptConformanceEnvironment.Configure(validator);
        foreach (var source in test.GetProperty("sources").EnumerateArray())
            if (programId is null || source.GetProperty("program").GetString() == programId) validator.AddScript(source.GetProperty("text").GetString()!, source.GetProperty("name").GetString()!);
        return validator;
    }

    // The validation of a case with everything that GameEventScript.Editing reads.
    internal static GesScriptValidation Analyze(JsonElement test, string programId)
    {
        var validator = Validator(test, programId);
        validator.KeepAnalysis = true;
        return validator.WithMessageStrictness(GesMessageStrictness.Off).Validate();
    }

    // The schema set that the scripts of a case import from, null without one.
    internal static GesSchemaSet? Schemas(JsonElement test)
    {
        if (AdapterHandles.From(test) is { } handles) return handles.Schemas;
        if (!test.TryGetProperty("schemas", out var schemas)) return GameEventScriptConformanceEnvironment.Set;
        return Texts(schemas) is { } texts ? GesSchemaSet.Parse(texts.Select((text, index) => new GesSchemaSource($"schemas-{index + 1}.gess", text)).ToArray()) : null;
    }

    internal static GesScriptModel Model(GesScriptValidation validation, GesSchemaSet? set)
    {
        var analysis = validation.Analysis!;
        var schemas = new List<GesSchemaText>();
        foreach (var source in set?.Sources ?? []) schemas.Add(new GesSchemaText(source.Name, source.Text));
        foreach (var source in GesSchemaLibrary.Set.Sources) schemas.Add(new GesSchemaText("ges:" + source.Name, source.Text));
        return new GesScriptModel(analysis.Trees.Select((tree, index) => new GesScriptText(analysis.Modules[index].SourceName, tree.Text, tree)).ToArray(), new GesSchemaIndex(schemas), analysis.Imports);
    }

    internal static void ValidateImports(JsonElement test)
    {
        _ = Texts(test.GetProperty("schemas"));
        _ = Texts(test.GetProperty("open"));
        if (Texts(test.GetProperty("imports")) is null) throw new ArgumentException("Imports are a list.");
    }

    private static string[]? Texts(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.EnumerateArray().Select(text => text.GetString()!).ToArray();
}
