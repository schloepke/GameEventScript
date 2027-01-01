// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

/// <summary>
/// A named set of imports that an <c>imports</c> block of a schema source declares: what a host imports for every script and what it lets
/// scripts import themselves. A host names it in place of an import, as in <c>WithImports("DroneScripts")</c>; a script cannot
/// (specs/Schemas.md#sets-of-imports).
/// </summary>
public sealed class GesImportSet
{
    internal GesImportSet(GesFileScope scope, GesSchemaDeclarationSyntax syntax)
    {
        Scope = scope;
        Module = scope.Module;
        Name = syntax.Name;
        Entries = syntax.ImportEntries;
        var imports = new List<string>();
        var open = new List<string>();
        foreach (var entry in Entries) (entry.IsOpen ? open : imports).Add(entry.Import.ToString());
        Imports = new GesReadOnlyArray<string>(imports);
        Open = new GesReadOnlyArray<string>(open);
    }

    /// <summary>Gets the module of the source whose block declares it; empty when that source names none.</summary>
    public string Module { get; }

    /// <summary>Gets the name, unique among the messages, message sets and sets of imports of the schema set.</summary>
    public string Name { get; }

    /// <summary>Gets what the host imports, each entry the text of a standard import in one spelling, in source order. An entry may name
    /// another set.</summary>
    public GesReadOnlyArray<string> Imports { get; }

    /// <summary>Gets what scripts may import themselves, the entries after <c>open</c> without that word, in the same form.</summary>
    public GesReadOnlyArray<string> Open { get; }

    internal GesFileScope Scope { get; }

    // All entries in source order.
    internal GesSchemaImportEntrySyntax[] Entries { get; }

    internal string SourceName => Scope.SourceName;
}

public sealed partial class GesSchemaSet
{
    // Sets of imports share the namespace of messages.
    private readonly Dictionary<string, GesImportSet> _importSets = new(StringComparer.Ordinal);

    /// <summary>Gets the named sets of imports that the <c>imports</c> blocks of all sources declare, in source order. They are no schemas:
    /// <see cref="Schemas"/> does not list them, and no hash or generated code contains them.</summary>
    public GesReadOnlyArray<GesImportSet> ImportSets { get; private set; }

    /// <summary>
    /// Checks what the sets of imports name: each is resolved as a host resolves it that names it alone with <c>WithImports</c> and lists nothing
    /// as open (specs/Schemas.md#check-of-sets-of-imports). Loading the set does not do it, because an entry may name what only a further source
    /// declares; so check the set that the host uses, such as in a test.
    /// </summary>
    /// <returns>Every error, each once and located at its entry, with its <c>validate.*</c> code: source by source, each by place, then code; empty
    /// when a host can use every set.</returns>
    public IReadOnlyList<GesDiagnostic> CheckImportSets() => CheckImportSets(null);

    // The same for a tool whose own messages, such as those of `ges.cli`, every script may import.
    internal IReadOnlyList<GesDiagnostic> CheckImportSets(GesSchemaSet? hostSchemas)
    {
        var findings = new GesSchemaFindings();
        foreach (var set in ImportSets)
        {
            var validator = new GesScriptValidator().WithSchemas(this).WithImports(set.Name);
            if (hostSchemas is not null) validator.WithHostSchemas(hostSchemas);
            foreach (var finding in validator.Validate().Diagnostics)
                findings.Add(_sources.FindIndex(source => source.Name == finding.SourceLocation!.SourceName), finding);
        }

        return findings.Ordered().ConvertAll(static entry => entry.Diagnostic).AsReadOnly();
    }

    // A set of imports by its name, or null.
    internal GesImportSet? FindImportSet(string name) => _importSets.TryGetValue(name, out var set) ? set : null;

    // The set that an item of an import names, which has no direction, or null.
    internal GesImportSet? FindImportSet(GesImportSyntax import, GesImportItem item)
        => import.Direction == GesImportDirection.None && item.Kind == GesImportItemKind.Message && FindImportSet(item.Name) is { } set
            && (import.Origin is not { } origin || origin.Text == set.Module) ? set : null;

    // A set may include others, but none that leads back to it, and at most 32 in a row (specs/Schemas.md#sets-of-imports). One error for
    // each group of sets that include each other, at the first of them, and one for each chain that is too long, where it passes the limit.
    private void CheckIncludedSets()
    {
        const int maximumLevels = 32;
        if (ImportSets.Count == 0) return;
        var groups = GesSchemaCycles.Groups(ImportSets, set => Included(set).ConvertAll(included => included.Set));
        foreach (var set in ImportSets)
        {
            if (!groups.TryGetValue(set, out var group) || group[0] != set) continue;
            var (included, item) = Included(set).Find(included => group.Contains(included.Set));
            Report(set, item, $"The set of imports '{included.Name}' includes itself.");
        }

        // The greatest depth at which each set was visited, and the sets of the chains already reported.
        var depths = new Dictionary<GesImportSet, int>();
        var reported = new HashSet<GesImportSet>();
        var path = new List<GesImportSet>();
        foreach (var set in ImportSets) Visit(set);

        void Visit(GesImportSet set)
        {
            if (groups.ContainsKey(set) || depths.TryGetValue(set, out var depth) && depth >= path.Count) return;
            depths[set] = path.Count;
            path.Add(set);
            foreach (var (included, item) in Included(set))
            {
                if (path.Count < maximumLevels)
                {
                    Visit(included);
                    continue;
                }

                if (!reported.Contains(included) && !path.Exists(reported.Contains)) Report(set, item, $"Sets of imports nest more than {maximumLevels} levels.");
                reported.UnionWith(path);
                reported.Add(included);
            }

            path.RemoveAt(path.Count - 1);
        }

        List<(GesImportSet Set, GesImportItem Item)> Included(GesImportSet set)
        {
            var included = new List<(GesImportSet, GesImportItem)>();
            foreach (var entry in set.Entries)
                foreach (var item in entry.Import.Items)
                    if (FindImportSet(entry.Import, item) is { } other) included.Add((other, item));
            return included;
        }

        static void Report(GesImportSet set, GesImportItem item, string message)
            => set.Scope.Report(new GesSchemaException(Code.Cycle, set.SourceName, item.Place.Line, item.Place.Column, message, end: (item.Place.EndLine, item.Place.EndColumn)) { SourceIndex = set.Scope.Index });
    }
}
