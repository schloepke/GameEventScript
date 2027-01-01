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

    // A set of imports by its name, or null.
    internal GesImportSet? FindImportSet(string name) => _importSets.TryGetValue(name, out var set) ? set : null;

    // The set that an item of an import names, which has no direction, or null.
    internal GesImportSet? FindImportSet(GesImportSyntax import, GesImportItem item)
        => import.Direction == GesImportDirection.None && item.Kind == GesImportItemKind.Message && FindImportSet(item.Name) is { } set
            && (import.Origin is not { } origin || origin.Text == set.Module) ? set : null;

    // A set may include others, but none that leads back to it, and at most 32 in a row (specs/Schemas.md#sets-of-imports).
    private void CheckImportSets()
    {
        const int maximumLevels = 32;
        // The levels of each set: 1 when it includes none, 0 while it is being checked.
        var levels = new Dictionary<GesImportSet, int>();
        foreach (var set in ImportSets) Visit(set, 1);

        int Visit(GesImportSet set, int depth)
        {
            if (levels.TryGetValue(set, out var known)) return known;
            levels[set] = 0;
            var own = 1;
            foreach (var entry in set.Entries)
                foreach (var item in entry.Import.Items)
                {
                    if (FindImportSet(entry.Import, item) is not { } included) continue;
                    var below = depth < maximumLevels ? Visit(included, depth + 1) : maximumLevels;
                    if (below is 0 or maximumLevels)
                        throw new GesSchemaException(Code.Cycle, set.SourceName, item.Place.Line, item.Place.Column,
                            below == 0 ? $"The set of imports '{included.Name}' includes itself." : $"Sets of imports nest more than {maximumLevels} levels.", end: (item.Place.EndLine, item.Place.EndColumn));
                    own = Math.Max(own, below + 1);
                }

            levels[set] = own;
            return own;
        }
    }
}
