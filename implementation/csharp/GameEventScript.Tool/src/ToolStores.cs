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

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    // True when the text has a `:Store(...)` header; its handle type names follow in written order.
    internal static bool IsStore(string text, out string[] types)
    {
        var names = GesDocumentReader.ReadStoreTypes(text);
        types = names ?? [];
        return names is not null;
    }

    // Reads the stores of the given root files and reports each error as `path(line,column): error code: message`;
    // returns the number of failures.
    internal static int Check(IReadOnlyList<(string Path, string[] Types)> files, IReadOnlyList<string> selected, ToolDocumentSchemas? schemas, GameEventScriptHost? host, bool quiet, out IReadOnlyList<GesStore>? stores)
    {
        var failed = Read(files, selected, schemas, host, out stores);
        if (!quiet && stores is not null)
            foreach (var store in stores) Console.WriteLine($"Checked store @{store.Type.Name}: {Count(store.Entries.Count)}.");
        return failed;
    }

    // Reads the stores of the given root files: without selected types every type their headers name, in the order they
    // first appear. Reports each error as `path(line,column): error code: message` and returns the number of failures;
    // the stores are null when the read failed or no type was known.
    internal static int Read(IReadOnlyList<(string Path, string[] Types)> files, IReadOnlyList<string> selected, ToolDocumentSchemas? schemas, GameEventScriptHost? host, out IReadOnlyList<GesStore>? stores)
    {
        stores = null;
        var names = new List<string>(selected);
        if (names.Count == 0)
            foreach (var (_, header) in files)
                foreach (var name in header)
                    if (!names.Contains(name)) names.Add(name);

        var failed = 0;
        var types = new List<GesHandleType>();
        foreach (var name in names)
        {
            if ((host?.InternalHandleType(name) ?? schemas?.HandleType(name)) is { } type) types.Add(type);
            else
            {
                Console.Error.WriteLine($"{files[0].Path}: error schema.unknownName: {(host is null ? "The schemas of --schema declare no" : "Neither --schema nor --program declares a")} handle type @{name}.");
                failed++;
            }
        }
        if (types.Count == 0) return failed;

        var roots = new List<GesStoreRoot>();
        foreach (var (path, _) in files) roots.Add(new GesStoreRoot(path, Path.GetFileName(path)));
        try
        {
            stores = host is null ? GesStore.Read(types, roots, new Files(), limits: GesDocumentLimits.Stores) : host.ReadStores(types, roots, new Files());
        }
        catch (GesStoreException exception)
        {
            foreach (var diagnostic in exception.Diagnostics)
            {
                Console.Error.WriteLine($"{Place(diagnostic.Location)}: error {diagnostic.Code}: {diagnostic.Message}");
                Note(diagnostic);
            }
            failed++;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine($"{files[0].Path}: error cli.usage: {exception.Message}");
            failed++;
        }
        return failed;
    }

    // Reads a document of the state of a store's type against the stores read (specs/Documents.md#state-documents) and reports
    // each error as `path(line,column): error code: message`; returns whether it reads.
    internal static bool CheckState(string path, string text, GesStore owner, IReadOnlyList<GesStore> stores)
    {
        try
        {
            GesStore.ReadState(owner.Type, text, stores, GesDocumentLimits.Stores);
            return true;
        }
        catch (GesStoreException exception)
        {
            foreach (var diagnostic in exception.Diagnostics)
            {
                var location = diagnostic.Location;
                var place = location.Line > 0 ? $"{path}({location.Line},{location.Column})" : path;
                Console.Error.WriteLine($"{place}: error {diagnostic.Code}: {diagnostic.Message}");
                Note(diagnostic);
            }
            return false;
        }
    }

    // The second position of an error, on a line of its own: the entry that a name or handle does not fit. The message of a repeated id
    // names its first position itself.
    private static void Note(GesStoreDiagnostic diagnostic)
    {
        if (diagnostic.Other is { } other && diagnostic.Code != GesStoreException.DuplicateId) Console.Error.WriteLine($"{Place(other)}: note: The entry is declared here.");
    }

    private static string Count(int entries) => entries == 1 ? "1 entry" : $"{entries} entries";

    // A location as a file path: the root's directory joined with the root-relative path.
    private static string Place(GesSourceLocation location)
    {
        var path = Join(location.ModuleName, location.SourceName);
        return location.Line > 0 ? $"{path}({location.Line},{location.Column})" : path;
    }

    private static string Join(string root, string path)
    {
        var directory = Path.GetDirectoryName(root);
        return string.IsNullOrEmpty(directory) ? path : Path.Combine(directory, path);
    }

    // Reads a root-relative path below the directory of the root file; a missing or unreadable file is absent.
    private sealed class Files : IGesStoreFiles
    {
        public string? Read(string root, string path)
        {
            try
            {
                return StrictUtf8.GetString(File.ReadAllBytes(Join(root, path)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return null;
            }
        }
    }
}
