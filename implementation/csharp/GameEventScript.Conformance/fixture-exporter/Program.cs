// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Tests.Conformance;

if (args.Length == 3 && args[0] == "--message-json")
{
    var input = System.Text.Json.JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[1]))!;
    var normalized = input.Select(json => GameEventScriptMessage.FromJson(json).ToJson()).ToArray();
    File.WriteAllText(args[2], System.Text.Json.JsonSerializer.Serialize(normalized));
    return 0;
}

if (args.Length == 3 && args[0] == "--binary-fuzz") return BinaryFuzzProbe.Run(args[1], args[2]);

if (args.Length == 3 && args[0] == "--number-text") return NumberTextProbe.Run(args[1], args[2]);

if (args.Length == 3 && args[0] == "--temporal-text") return TemporalTextProbe.Run(args[1], args[2]);

if (args.Length == 3 && args[0] == "--network") return NetworkExport.Run(args[1], args[2]);

if (args.Length == 3 && args[0] == "--schema") return SchemaLayoutExport.Run(args[1], args[2]);

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: runtime-fixture-exporter <source-requests.json> <artifacts-output-directory>\n       runtime-fixture-exporter --network <network-requests.json> <artifacts-output-directory>\n       runtime-fixture-exporter --schema <schema-requests.json> <artifacts-output-directory>");
    return 2;
}
using var requests = JsonDocument.Parse(File.ReadAllBytes(args[0]));
var output = Path.GetFullPath(args[1]);
if (!output.Split(Path.DirectorySeparatorChar).Contains("artifacts", StringComparer.Ordinal))
    throw new ArgumentException("Generated runtime fixtures must be written below artifacts.");
Directory.CreateDirectory(output);
var rows = new List<string> { "GES-RUNTIME-FIXTURES-V1" };
var count = 0;
foreach (var testCase in requests.RootElement.EnumerateArray())
{
    var identity = testCase.GetProperty("id").GetString()!;
    var documentHash = testCase.GetProperty("documentSha256").GetString()!;
    var groups = testCase.GetProperty("sources").EnumerateArray().GroupBy(source => source.GetProperty("program").GetString()!, StringComparer.Ordinal).ToArray();
    if (groups.Length == 0) rows.Add(string.Join('\t', identity, "", "", "", documentHash));
    foreach (var group in groups)
    {
        var builder = new GesProgramBuilder();
        foreach (var source in group) builder.AddScript(source.GetProperty("text").GetString()!, source.GetProperty("name").GetString()!);
        var handleSchemas = testCase.GetProperty("handleSchemas").EnumerateArray().Select((text, index) => new GesSchemaSource($"handles-{index + 1}.gess", text.GetString()!)).ToArray();
        if (handleSchemas.Length > 0) GameEventScriptConformanceEnvironment.Configure(builder, GesSchemaSet.Parse(handleSchemas));
        else if (testCase.GetProperty("importSetup") is { ValueKind: JsonValueKind.Object } imports)
        {
            if (Texts(imports.GetProperty("schemas")) is { } schemas) builder.WithSchemas(GesSchemaSet.Parse(schemas.Select((text, index) => new GesSchemaSource($"schemas-{index + 1}.gess", text)).ToArray()), Texts(imports.GetProperty("open")));
            builder.WithImports(Texts(imports.GetProperty("imports"))!);
        }
        else GameEventScriptConformanceEnvironment.Configure(builder);

        builder.WithMessageStrictness(GameEventScriptConformanceEnvironment.Strictness(testCase));

        var debug = GesDebugInfoOptions.None;
        foreach (var option in testCase.GetProperty("debugInfo").EnumerateArray())
            debug |= option.GetString() switch
            {
                "debugSymbols" => GesDebugInfoOptions.DebugSymbols,
                "sourceMap" => GesDebugInfoOptions.SourceMap,
                "sourceArchive" => GesDebugInfoOptions.SourceArchive,
                _ => throw new InvalidDataException("Unknown debug option.")
            };
        var program = builder.Compile(new GesCompileOptions { DebugInfo = debug, ProgramVersion = testCase.GetProperty("programVersion").GetUInt64() });
        var binary = program.Encode();
        var hash = Convert.ToHexString(SHA256.HashData(binary));
        var name = hash + ".gesb";
        File.WriteAllBytes(Path.Combine(output, name), binary);
        rows.Add(string.Join('\t', identity, group.Key, name, hash, documentHash));
        count++;
    }
}
File.WriteAllText(Path.Combine(output, "manifest.tsv"), string.Join('\n', rows) + "\n", new UTF8Encoding(false));
Console.WriteLine($"Exported {count} Programs from shared Markdown; execution expectations remain in the corpus.");
return 0;

static string[]? Texts(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.EnumerateArray().Select(text => text.GetString()!).ToArray();
