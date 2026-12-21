// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameEventScript.Api;
using GameEventScript.Generator;

// Writes the generation layout of the schemaApi cases whose values a layout-bound client encodes and decodes (the
// TypeScript client, which has no schema compiler), of the cases that compute a change base and of the cases of handle
// ids. Each fixture holds the unchanged case input and the layout of the case's root, after its network for a change base
// and of a root with a field of the handle type for ids, bound with the case's parameters; the client binds the layout and runs its own value codec or change base function. Nothing the client is
// expected to observe is exported: expectations stay in the corpus.
internal static class SchemaLayoutExport
{
    internal static int Run(string requestsPath, string outputPath)
    {
        using var requests = JsonDocument.Parse(File.ReadAllBytes(requestsPath));
        var output = Path.GetFullPath(outputPath);
        if (!output.Split(Path.DirectorySeparatorChar).Contains("artifacts", StringComparer.Ordinal))
            throw new ArgumentException("Generated schema fixtures must be written below artifacts.");
        if (Directory.Exists(output)) Directory.Delete(output, true);
        Directory.CreateDirectory(output);
        var rows = new List<string> { "GES-SCHEMA-FIXTURES-V1" };
        var index = 0;
        foreach (var request in requests.RootElement.EnumerateArray())
        {
            var id = request.GetProperty("id").GetString()!;
            var input = request.GetProperty("api");
            var name = $"case-{++index:D4}.json";
            var fixture = new JsonObject
            {
                ["id"] = id,
                ["documentSha256"] = request.GetProperty("documentSha256").GetString(),
                ["input"] = JsonNode.Parse(input.GetRawText()),
                ["layout"] = Layout(input, request.GetProperty("parameters")),
            };
            File.WriteAllText(Path.Combine(output, name), fixture.ToJsonString(), new UTF8Encoding(false));
            rows.Add(string.Join('\t', id, name, request.GetProperty("documentSha256").GetString()));
        }

        File.WriteAllText(Path.Combine(output, "manifest.tsv"), string.Join('\n', rows) + "\n", new UTF8Encoding(false));
        Console.WriteLine($"Exported {index} schema layouts from shared Markdown; expectations remain in the corpus.");
        return 0;
    }

    // The layout of the root with the case's parameters, given as literals by the preparing script; null when the sources
    // do not bind, which the client reports as an error.
    private static string? Layout(JsonElement input, JsonElement literals)
    {
        try
        {
            var sources = input.GetProperty("sources").EnumerateArray().Select((text, index) => new GesSchemaSource($"schema{index}.gess", text.GetString()!)).ToList();
            // Ids need the handle type, which a root of one field of it reaches.
            var ids = input.TryGetProperty("ids", out var idInput) && idInput.ValueKind != JsonValueKind.Null;
            if (ids) sources.Add(new GesSchemaSource("ids.gess", $"schema :IdsCaseRoot as {{ h: @{input.GetProperty("handle").GetString()} }}\n"));
            var parameters = new GesSchemaParameters();
            foreach (var parameter in literals.EnumerateArray())
                parameters.With(parameter.GetProperty("name").GetString()!, parameter.GetProperty("literal").GetString()!);
            // A change base needs the handle type, which a network reaches, beside the state schema.
            string[] roots = ids ? ["IdsCaseRoot"]
                : input.TryGetProperty("changeBase", out var changeBase) && changeBase.ValueKind != JsonValueKind.Null
                ? [input.GetProperty("network").GetString()!, input.GetProperty("root").GetString()!]
                : [input.GetProperty("root").GetString()!];
            return GesSchemaGenerator.Layout(GesSchemaSet.Parse(sources.ToArray()), roots, parameters);
        }
        catch (GesSchemaException)
        {
            return null;
        }
    }
}
