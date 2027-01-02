// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using GameEventScript.Api;

namespace GameEventScript.Tests.Conformance;

/// <summary>
/// What a case's compiler knows without schemas of its own: the declarations of <c>conformance/fixtures/Environment/environment.gess</c>
/// and the modules that GES ships, all as standard imports.
/// </summary>
internal static class GameEventScriptConformanceEnvironment
{
    /// <summary>The standard imports of the modules that GES ships, which a case with handle types also gets.</summary>
    internal static readonly string[] Modules = ["ges.geometry", "ges.host"];

    private static readonly string[] Imports = ["conformance.environment", .. Modules];
    private static readonly Lazy<GesSchemaSet> Schemas = new(Read);

    internal static GesProgramBuilder Configure(GesProgramBuilder builder) => builder.WithSchemas(Schemas.Value).WithImports(Imports);

    /// <summary>The setup of a case with handle types: all of them and the modules that GES ships.</summary>
    internal static GesProgramBuilder Configure(GesProgramBuilder builder, GesSchemaSet handles) => builder.WithSchemas(handles).WithImports([.. handles.HandleTypes.Select(type => "@" + type.Name), .. Modules]);

    /// <summary>The same for a validation without the compiler.</summary>
    internal static GesScriptValidator Configure(GesScriptValidator validator) => validator.WithSchemas(Schemas.Value).WithImports(Imports);

    /// <summary>The same for a validation without the compiler.</summary>
    internal static GesScriptValidator Configure(GesScriptValidator validator, GesSchemaSet handles) => validator.WithSchemas(handles).WithImports([.. handles.HandleTypes.Select(type => "@" + type.Name), .. Modules]);

    /// <summary>How a case judges its messages: `messages` of its options, or the default of the compiler.</summary>
    internal static GesMessageStrictness Strictness(System.Text.Json.JsonElement options)
        => !options.TryGetProperty("messages", out var level) ? GesMessageStrictness.Warn : level.GetString() switch
        {
            "off" => GesMessageStrictness.Off,
            "warn" => GesMessageStrictness.Warn,
            "error" => GesMessageStrictness.Error,
            _ => throw new ArgumentException("Unknown message strictness.")
        };

    internal static GesSchemaSet Set => Schemas.Value;

    private static GesSchemaSet Read()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("environment.gess")!;
        using var reader = new StreamReader(stream);
        return GesSchemaSet.Parse(new GesSchemaSource("environment.gess", reader.ReadToEnd()));
    }
}
