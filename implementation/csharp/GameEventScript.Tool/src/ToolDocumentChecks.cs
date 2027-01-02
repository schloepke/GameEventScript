// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// The check of `document check`, which the command prints and the language server sends to its editor.
internal sealed class ToolDocumentChecks
{
    // Every error in the order of the command: those of each document, then those of the stores, then those of the state documents.
    internal List<ToolFinding> Findings { get; } = [];

    // Why the arguments do not fit what the files are, which ends the check; null without such an error.
    internal string? Usage { get; private set; }

    // How many files failed, and how many of them are no stores.
    internal int Failed { get; private set; }

    internal int Documents { get; private set; }

    // The store files among the files, and the stores read from them, null without any or with an error.
    internal List<(string Path, string[] Types)> StoreFiles { get; } = [];

    internal IReadOnlyList<GesStore>? Stores { get; private set; }

    private ToolDocumentChecks()
    {
    }

    // Checks the files against the schemas of --schema and the Programs on a host, the stores as one read of the selected types or of
    // every type their headers name. An unreadable file fails like an invalid one; the remaining files are still checked.
    internal static ToolDocumentChecks Check(ToolFiles files, IReadOnlyList<string> paths, ToolDocumentSchemas? schemas, GameEventScriptHost? host, IReadOnlyList<string> storeTypes)
    {
        var check = new ToolDocumentChecks();
        check.Usage = check.Run(files, paths, schemas, host, storeTypes);
        return check;
    }

    private string? Run(ToolFiles files, IReadOnlyList<string> paths, ToolDocumentSchemas? schemas, GameEventScriptHost? host, IReadOnlyList<string> storeTypes)
    {
        // The states of the types the stores of the check hold: a document of one is read after the stores.
        var states = schemas is null ? [] : StoreStates(files, paths, storeTypes, schemas, host);
        var deferred = new List<(string Path, string Source, string State)>();
        foreach (var path in paths)
        {
            try
            {
                var source = files.Read(path);
                if (ToolStores.IsStore(source, out var types))
                {
                    if (schemas is null && host is null) return $"The store file '{path}' needs --schema or --program.";
                    if (StoreFiles.Exists(store => store.Path == path)) return $"The store file '{path}' is given twice.";
                    StoreFiles.Add((path, types));
                    continue;
                }
                Documents++;
                // A document that names its schema may write bare names, which only the schema check reads
                // (specs/Documents.md#type-directed-names); it reports reading errors as well.
                // A built-in schema needs no --schema (specs/Build.md#built-in-schemas).
                var documentSchemas = schemas ?? ToolDocumentSchemas.Builtin;
                var header = ToolDocumentSchemas.Header(source);
                // A state document may be as large as a store file, with or without its store in this check. Every other
                // document has the limits of GesDocument.Parse, so that a valid one reads in the application as well.
                var isState = header.Kind == GesDocumentSchemaSyntax.Type && (schemas?.IsState(header.Name) == true || host?.IsInternalState(header.Name) == true);
                var limits = isState ? GesDocumentLimits.Stores : GesDocumentLimits.Default;
                if (header.Kind == GesDocumentSchemaSyntax.Type && states.Contains(header.Name)) deferred.Add((path, source, header.Name));
                else if (documentSchemas.Checks(header)) Add(documentSchemas.Check(path, source, header, limits));
                else Add([.. ToolDocuments.Findings(path, GesDocument.Validate(source, limits).Diagnostics)]);
            }
            catch (DecoderFallbackException exception)
            {
                Add([ToolFinding.Of(exception, path)]);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Add([ToolFinding.Of(exception, path)]);
            }
        }
        if (storeTypes.Count > 0 && StoreFiles.Count == 0) return "--store needs a store file.";
        if (host is not null && StoreFiles.Count == 0) return "--program needs a store file.";
        if (StoreFiles.Count > 0)
        {
            Failed += ToolStores.Read(files, StoreFiles, storeTypes, schemas, host, Findings, out var stores);
            Stores = stores;
        }
        foreach (var (path, source, state) in deferred)
            if (Stores is not null) Add(ToolStores.CheckState(path, source, Stores.First(store => !store.Type.IsInternal && store.Type.StateName == state), Stores));
        return null;
    }

    private void Add(IReadOnlyList<ToolFinding> findings)
    {
        Findings.AddRange(findings);
        if (findings.Count > 0) Failed++;
    }

    // The state names of the handle types with a schema that the store files among the paths hold: the types of --store,
    // otherwise every type their headers name. Unreadable files are skipped here; the check reports them.
    private static HashSet<string> StoreStates(ToolFiles files, IReadOnlyList<string> paths, IReadOnlyList<string> selected, ToolDocumentSchemas schemas, GameEventScriptHost? host)
    {
        var states = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            string text;
            try
            {
                text = files.Read(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                continue;
            }
            if (!ToolStores.IsStore(text, out var types)) continue;
            foreach (var name in selected.Count > 0 ? selected : types)
                if (host?.InternalHandleType(name) is null && schemas.HandleType(name) is { HasState: true } type) states.Add(type.StateName);
        }
        return states;
    }
}
