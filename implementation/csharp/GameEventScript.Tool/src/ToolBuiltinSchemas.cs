// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Compiler;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// GES's own schemas that the CLI embeds (specs/Build.md#built-in-schemas): an ordered list of providers, each a name and
// the schema set that its generated code embeds. A document header `:Schema(:Name)` resolves from the set of --schema
// first, if it declares the name, and then from the providers in order. A later schema library plugs in as one more
// provider. A source the CLI reads is GES's own when its text is a provider's embedded source, so that `schema check`,
// `schema generate` and --schema accept the shipped `.gess` files; every other source may not declare names that begin
// with Ges and an uppercase letter (schema.reservedName). The modules that the compiler ships, `ges.geometry` and `ges.host`, are
// providers without schemas, like the CLI's own messages (`ges.cli`): they are listed, printed and recognized, but no document
// header finds anything in them.
internal static class ToolBuiltinSchemas
{
    internal sealed class Provider(string name, Func<GesSchemaSet> set)
    {
        private GesSchemaSet? _set;

        // The name that `schema builtin` lists, which is also the name of its document root or of its module.
        internal string Name { get; } = name;

        // The embedded schema set, parsed on first use.
        internal GesSchemaSet Set => _set ??= set();

        // Whether the set declares a schema of this exact name.
        internal bool Declares(string schema)
        {
            foreach (var candidate in Set.Schemas)
                if (candidate.Kind == GesSchemaKind.Schema && candidate.Name == schema) return true;
            return false;
        }
    }

    private static readonly Provider[] Schemas = [new Provider("GesBuild", () => Build.GesBuildSchemas.Set)];

    private static readonly Provider CliProvider = new("ges.cli", () => GesSchemaSet.ParseBuiltin(new GesSchemaSource("ges.cli", ToolCliSchema.Text)));

    // The messages that `run` exchanges with every program.
    internal static GesSchemaSet Cli => CliProvider.Set;

    internal static IReadOnlyList<Provider> Providers { get; } =
        [.. Schemas, CliProvider, .. GesSchemaLibrary.Modules.Select(module => new Provider(module.Module, () => GesSchemaSet.ParseBuiltin(module.Source)))];

    // The provider whose set declares the schema, or null; two providers that both declare it are ambiguous.
    internal static Provider? Find(string schema)
    {
        Provider? found = null;
        foreach (var provider in Schemas)
        {
            if (!provider.Declares(schema)) continue;
            if (found is not null)
                throw new GesSchemaException("schema.ambiguousName", "", 0, 0, $"The built-in schemas {found.Name} and {provider.Name} both declare ':{schema}'.");
            found = provider;
        }
        return found;
    }

    // The provider of a name that `schema builtin` accepts: a provider's name or a schema that it declares.
    internal static Provider? Named(string name)
    {
        var plain = name.StartsWith(':') ? name[1..] : name;
        foreach (var provider in Providers)
            if (provider.Name == plain) return provider;
        return Find(plain);
    }

    // Reads sources as one schema set: as GES's own when every text is the embedded source of a provider, otherwise with
    // the rules of every other schema.
    internal static GesSchemaSet Parse(GesSchemaSource[] sources)
    {
        if (sources.Length > 0 && Array.TrueForAll(sources, source => IsBuiltin(source.Text))) return GesSchemaSet.ParseBuiltin(sources);
        return GesSchemaSet.Parse(sources);
    }

    // Reads GES's own sources whatever their text, for the test that generates the embedded code again after a change of a
    // built-in schema, which the content match no longer recognizes.
    internal static GesSchemaSet ParseOwn(GesSchemaSource[] sources) => GesSchemaSet.ParseBuiltin(sources);

    private static bool IsBuiltin(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        foreach (var module in GesSchemaLibrary.Modules)
            if (module.Source.Text == normalized) return true;
        if (ToolCliSchema.Text == normalized) return true;
        foreach (var provider in Schemas)
            foreach (var source in provider.Set.Sources)
                if (source.Text == normalized) return true;
        return false;
    }
}
