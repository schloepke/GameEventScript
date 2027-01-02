// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// The stores of `document check file.gesd [--store @Type]...`. Every given store file is a root of one read: without
// --store the read covers every handle type its headers name, in the order they first appear; with --store exactly the
// named types, each of which every root must hold (specs/Documents.md#reading-a-store). A root is named by its path as
// given and its imports are read relative to its directory. Pins between the read types resolve within the read. An
// internal type of a Program of --program is read against that Program, as the host loads it; the other types come from
// the schemas of --schema. Every file is read with the store document limits a host has by default
// (specs/HostRuntime.md#store-document-limits), so what a host loads the tools read.
internal static class ToolStores
{
    internal const string Option = "--store";

    // True when the text has a `:Store(...)` header; its handle type names follow in written order.
    internal static bool IsStore(string text, out string[] types)
    {
        var names = GesDocumentReader.ReadStoreTypes(text);
        types = names ?? [];
        return names is not null;
    }

    // Reads the stores of the given root files: without selected types every type their headers name, in the order they
    // first appear. Adds each error to the findings and returns the number of failures; the stores are null when the read failed or no
    // type was known.
    internal static int Read(ToolFiles files, IReadOnlyList<(string Path, string[] Types)> roots, IReadOnlyList<string> selected, ToolDocumentSchemas? schemas, GameEventScriptHost? host, List<ToolFinding> findings,
        out IReadOnlyList<GesStore>? stores)
    {
        stores = null;
        var names = new List<string>(selected);
        if (names.Count == 0)
            foreach (var (_, header) in roots)
                foreach (var name in header)
                    if (!names.Contains(name)) names.Add(name);

        var failed = 0;
        var types = new List<GesHandleType>();
        foreach (var name in names)
        {
            if ((host?.InternalHandleType(name) ?? schemas?.HandleType(name)) is { } type) types.Add(type);
            else
            {
                findings.Add(new ToolFinding(roots[0].Path, "schema.unknownName", $"{(host is null ? "The schemas of --schema declare no" : "Neither --schema nor --program declares a")} handle type @{name}."));
                failed++;
            }
        }
        if (types.Count == 0) return failed;

        var storeRoots = new List<GesStoreRoot>();
        foreach (var (path, _) in roots) storeRoots.Add(new GesStoreRoot(path, Path.GetFileName(path)));
        try
        {
            var reader = new StoreFiles(files);
            stores = host is null ? GesStore.Read(types, storeRoots, reader, limits: GesDocumentLimits.Stores) : host.ReadStores(types, storeRoots, reader);
        }
        catch (GesStoreException exception)
        {
            foreach (var diagnostic in exception.Diagnostics) findings.Add(Finding(diagnostic, PathOf(diagnostic.Location)));
            failed++;
        }
        catch (ArgumentException exception)
        {
            findings.Add(new ToolFinding(roots[0].Path, "cli.usage", exception.Message));
            failed++;
        }
        return failed;
    }

    // Prints what a check read of each store.
    internal static void Report(IReadOnlyList<GesStore> stores)
    {
        foreach (var store in stores) Console.WriteLine($"Checked store @{store.Type.Name}: {Count(store.Entries.Count)}.");
    }

    // The errors of a document of the state of a store's type against the stores read (specs/Documents.md#state-documents).
    internal static IReadOnlyList<ToolFinding> CheckState(string path, string text, GesStore owner, IReadOnlyList<GesStore> stores)
    {
        try
        {
            GesStore.ReadState(owner.Type, text, stores, GesDocumentLimits.Stores);
            return [];
        }
        catch (GesStoreException exception)
        {
            return [.. exception.Diagnostics.Select(diagnostic => Finding(diagnostic, path))];
        }
    }

    // A store error with its second position: the entry that a name or handle does not fit. The message of a repeated id names its
    // first position itself.
    private static ToolFinding Finding(GesStoreDiagnostic diagnostic, string path)
    {
        var finding = At(diagnostic.Location, path, diagnostic.Code, diagnostic.Message);
        return diagnostic.Other is not { } other ? finding
            : diagnostic.Code == GesStoreException.DuplicateId ? finding with { Related = other with { SourceName = PathOf(other) } }
            : finding with { Other = At(other, PathOf(other), diagnostic.Code, "The entry is declared here.") };
    }

    private static ToolFinding At(GesSourceLocation location, string path, string code, string message)
        => new(path, code, message, location.Line ?? 0, location.Column ?? 0, location.EndLine ?? 0, location.EndColumn ?? 0);

    private static string Count(int entries) => entries == 1 ? "1 entry" : $"{entries} entries";

    // The file of a location: the root's directory joined with the root-relative path.
    private static string PathOf(GesSourceLocation location) => Join(location.ModuleName, location.SourceName);

    private static string Join(string root, string path)
    {
        var directory = Path.GetDirectoryName(root);
        return string.IsNullOrEmpty(directory) ? path : Path.Combine(directory, path);
    }

    // Reads a root-relative path below the directory of the root file; a missing or unreadable file is absent.
    private sealed class StoreFiles(ToolFiles files) : IGesStoreFiles
    {
        public string? Read(string root, string path)
        {
            try
            {
                return files.Read(Join(root, path));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return null;
            }
        }
    }
}
