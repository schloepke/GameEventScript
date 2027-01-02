// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>A named root of a store and the root-relative path of its root file (specs/Documents.md#reading-a-store).</summary>
/// <param name="Name">The root's name, which the host's file source and every origin carry.</param>
/// <param name="Path">The path of the root file, relative to the root.</param>
public sealed record GesStoreRoot(string Name, string Path);

/// <summary>
/// The files of a store's roots. GES reads no files itself: it asks for the text of each file a store reaches.
/// </summary>
public interface IGesStoreFiles
{
    /// <summary>Returns the text of a file of a root.</summary>
    /// <param name="root">The root's name.</param>
    /// <param name="path">The root-relative path, segments joined by <c>/</c>, without <c>.</c> or <c>..</c> segments.</param>
    /// <returns>The file's text, or <see langword="null"/> when the root has no such file (<c>store.importMissing</c>).</returns>
    string? Read(string root, string path);
}

/// <summary>
/// A root of a store read from versioned sources (specs/Documents.md#reading-from-handles): a root handle, whose id names the
/// source logically, and the path of the root file within it.
/// </summary>
/// <param name="Handle">The root handle, which carries no part, optionally with a version or a ref.</param>
/// <param name="Path">The path of the root file, relative to the root.</param>
public sealed record GesStoreSourceRoot(GesHandle Handle, string Path);

/// <summary>A file a <see cref="IGesStoreSource"/> answers: its text, or missing, and optionally the version of its root it comes from.</summary>
public readonly struct GesStoreFile
{
    /// <summary>Creates an answer.</summary>
    /// <param name="text">The file's text, or <see langword="null"/> when the root has no such file.</param>
    /// <param name="version">The version of the root the file comes from, an integer Number or 20 or 32 Bytes; Nothing for none.</param>
    public GesStoreFile(string? text, GesValue version = default)
    {
        Text = text;
        Version = version;
    }

    /// <summary>Gets the answer of a file the root does not have, without a version.</summary>
    public static GesStoreFile Missing => default;

    /// <summary>Gets the file's text, or <see langword="null"/> when the root has no such file (<c>store.importMissing</c>).</summary>
    public string? Text { get; }

    /// <summary>Gets the version of the root the file comes from, or Nothing.</summary>
    public GesValue Version { get; }
}

/// <summary>
/// The versioned sources of a store's roots, such as repositories at a commit. GES reads no files itself: it asks for the file of
/// each root handle and root-relative path a store reaches.
/// </summary>
public interface IGesStoreSource
{
    /// <summary>Returns a file of a root.</summary>
    /// <param name="root">
    /// The root handle: as given while the root has no known version, a ref included, afterwards with the version of the root's first
    /// answer.
    /// </param>
    /// <param name="path">The root-relative path, segments joined by <c>/</c>, without <c>.</c> or <c>..</c> segments, at most 256 UTF-8 bytes.</param>
    /// <returns>The file, or <see cref="GesStoreFile.Missing"/>; an unknown ref answers missing.</returns>
    GesStoreFile Read(GesHandle root, string path);
}

/// <summary>One object of a store: its id, its handle, its checked state and where it is declared.</summary>
public sealed class GesStoreEntry
{
    internal GesStoreEntry(string id, GesHandle handle, GesValue value, GesSourceLocation origin)
    {
        Id = id;
        Handle = handle;
        Value = value;
        Origin = origin;
    }

    // An entry of a network cache: the entry hash of its encoded view state, its native version and its encoding, which the
    // next sync compares and deltas start from.
    internal GesStoreEntry(string id, GesHandle handle, GesValue value, GesSourceLocation origin, GesHash32 entryHash, GesValue native, byte[] encoded)
        : this(id, handle, value, origin)
    {
        EntryHash = entryHash;
        Native = native;
        Encoded = encoded;
    }

    internal GesHash32 EntryHash { get; }

    internal GesValue Native { get; }

    internal byte[]? Encoded { get; }

    /// <summary>Gets the entry's id: its module name, a <c>.</c> and its key, or only its key at the root.</summary>
    public string Id { get; }

    /// <summary>Gets the entry's handle, which carries the content hash of <see cref="Value"/> for a type <c>versioned by hash(#ges)</c>.</summary>
    public GesHandle Handle { get; }

    /// <summary>Gets the state: a Record of the state type with the schema's defaults applied, as a resolver's state.</summary>
    public GesValue Value { get; }

    /// <summary>
    /// Gets the position of the entry's key: <see cref="GesSourceLocation.ModuleName"/> is the root, <see cref="GesSourceLocation.SourceName"/> the
    /// root-relative path of the file, with line and column.
    /// </summary>
    public GesSourceLocation Origin { get; }
}

/// <summary>One error of reading a store (specs/Documents.md#reading-a-store).</summary>
public sealed class GesStoreDiagnostic
{
    internal GesStoreDiagnostic(string code, string message, GesSourceLocation location, string fieldPath, GesSourceLocation? other, string? suggestion)
    {
        Code = code;
        Message = message;
        Location = location;
        FieldPath = fieldPath;
        Other = other;
        Suggestion = suggestion;
    }

    /// <summary>Gets the stable code, a <c>store.*</c> or <c>document.*</c> code.</summary>
    public string Code { get; }

    /// <summary>Gets a message for people, which is not part of the contract.</summary>
    public string Message { get; }

    /// <summary>
    /// Gets the position: <see cref="GesSourceLocation.ModuleName"/> is the root, <see cref="GesSourceLocation.SourceName"/> the root-relative path,
    /// and line and column, which a missing root file has none of.
    /// </summary>
    public GesSourceLocation Location { get; }

    /// <summary>Gets the field path of a schema error, such as <c>weapons[].range</c>; otherwise empty.</summary>
    public string FieldPath { get; }

    /// <summary>Gets the second position of an error: the first key of a <c>store.duplicateId</c>, or the key of the entry that a
    /// name does not fit (specs/Schemas.md#names-in-another-entry) or that fails the rule of a restricted handle
    /// (specs/Schemas.md#restricted-handles); otherwise <see langword="null"/>.</summary>
    public GesSourceLocation? Other { get; }

    /// <summary>
    /// Gets the suggested id of a <c>store.unknownReference</c>, or <see langword="null"/> when no id is close or the error stands
    /// behind the first 100 unknown references of the read (specs/Documents.md#references).
    /// </summary>
    public string? Suggestion { get; }

    /// <summary>Returns the position, the code and the message.</summary>
    /// <returns>The diagnostic as text.</returns>
    public override string ToString() => $"{Location}: {Code}: {Message}";
}

/// <summary>A store could not be read; <see cref="Diagnostics"/> holds every error found.</summary>
public sealed class GesStoreException : Exception
{
    /// <summary>The code of a file the host does not have.</summary>
    public const string ImportMissing = "store.importMissing";

    /// <summary>The code of an import path that steps above its root.</summary>
    public const string ImportOutsideRoot = "store.importOutsideRoot";

    /// <summary>The code of an import of a file on its own import chain.</summary>
    public const string ImportCycle = "store.importCycle";

    /// <summary>The code of an imported file of the wrong kind.</summary>
    public const string ImportKind = "store.importKind";

    /// <summary>The code of an imported file of another handle or state type.</summary>
    public const string ImportType = "store.importType";

    /// <summary>
    /// The code of a key that does not fit the type's id form: a Text id longer than its <c>max</c>, an integer id that is no
    /// integer or outside its range, or a part that is missing or not allowed.
    /// </summary>
    public const string InvalidId = "store.invalidId";

    /// <summary>The code of a repeated id.</summary>
    public const string DuplicateId = "store.duplicateId";

    /// <summary>The code of a reference or handle that names no entry of a known store.</summary>
    public const string UnknownReference = "store.unknownReference";

    /// <summary>The code of a one-segment reference that names both a module entry and a root entry.</summary>
    public const string AmbiguousReference = "store.ambiguousReference";

    /// <summary>The code of a pin to a type without content hashes or without a known store.</summary>
    public const string InvalidPin = "store.invalidPin";

    /// <summary>The code of pinned references that form a cycle.</summary>
    public const string DependencyCycle = "store.dependencyCycle";

    /// <summary>The code of a section whose type the file's header does not name.</summary>
    public const string SectionType = "store.sectionType";

    /// <summary>The code of a requested type that no root file's header names.</summary>
    public const string TypeNotInHeader = "store.typeNotInHeader";

    /// <summary>The code of a module block in the section of a type whose id is no Text or which has a root.</summary>
    public const string UnexpectedModule = "store.unexpectedModule";

    internal GesStoreException(IReadOnlyList<GesStoreDiagnostic> diagnostics)
        : base(diagnostics.Count == 1 ? diagnostics[0].ToString() : $"{diagnostics[0]} (and {diagnostics.Count - 1} more errors)")
        => Diagnostics = diagnostics;

    /// <summary>Gets every error, ordered by file in reading order and by position within a file.</summary>
    public IReadOnlyList<GesStoreDiagnostic> Diagnostics { get; }
}

/// <summary>
/// The entries of one handle type read from store documents (specs/Documents.md#stores): every object under a stable
/// Text id, with references between entries replaced by handles and every state checked against the state schema. A store
/// is the handle resolver of its type (specs/Documents.md#stores-as-resolvers).
/// </summary>
public sealed partial class GesStore : IGesHandleResolver
{
    private readonly GesStoreEntry[] _entries;
    private readonly GesHandle[] _sources;

    private GesStore(GesHandleType type, GesStoreEntry[] entries, GesHandle[] sources, GesResolvedDeclaration? view = null)
    {
        Type = type;
        _entries = entries;
        _sources = sources;
        View = view;
    }

    // The view a network cache holds, the owner's projection or the full state; null for a store read from documents.
    internal GesResolvedDeclaration? View { get; }

    // An empty network cache of an owned type (specs/Network.md#stores).
    internal static GesStore Cache(GesHandleType type, GesResolvedDeclaration view) => new(type, [], [], view);

    // A copy of a network cache with entries put by id and ids removed; the receiver replaces its cache by it.
    internal GesStore Apply(IReadOnlyList<GesStoreEntry> puts, IReadOnlyCollection<string> removes)
    {
        var entries = new List<GesStoreEntry>(_entries.Length + puts.Count);
        var replaced = new Dictionary<string, GesStoreEntry>(StringComparer.Ordinal);
        foreach (var put in puts) replaced[put.Id] = put;
        var removed = new HashSet<string>(removes, StringComparer.Ordinal);
        foreach (var entry in _entries)
            if (!removed.Contains(entry.Id) && !replaced.ContainsKey(entry.Id)) entries.Add(entry);
        foreach (var put in replaced.Values) entries.Add(put);
        entries.Sort((left, right) => CompareIds(left.Id, right.Id));
        return new GesStore(Type, entries.ToArray(), _sources, View);
    }

    // Orders entry ids by Unicode scalar value, the order of a store's entries (specs/Semantics/Determinism.md#text-order).
    internal static int CompareIds(string left, string right) => GesText.CompareScalarOrdinal(left, right);

    // The id of an entry for a handle: the handle's text after `@Name:`, without version or projection.
    internal static string EntryId(GesHandle handle)
    {
        var text = handle.WithView(default, "").ToString();
        return text.Substring(handle.TypeName.Length + 2);
    }

    /// <summary>Gets the handle type of every entry.</summary>
    public GesHandleType Type { get; }

    /// <summary>
    /// Gets the root handles a store read from handles was read from, each with the version it was read at, in the given order;
    /// empty for a store read from named roots.
    /// </summary>
    public IReadOnlyList<GesHandle> Sources => _sources;

    /// <summary>Gets every entry, sorted by id in scalar order.</summary>
    public IReadOnlyList<GesStoreEntry> Entries => _entries;

    /// <summary>Gets the entry with an id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The entry, or <see langword="null"/> when the store has none with that id.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="id"/> is <see langword="null"/>.</exception>
    public GesStoreEntry? this[string id]
    {
        get
        {
            if (id is null) throw new ArgumentNullException(nameof(id));
            var index = LowerBound(id);
            return index < _entries.Length && string.Equals(_entries[index].Id, id, StringComparison.Ordinal) ? _entries[index] : null;
        }
    }

    /// <summary>Returns the entries of a module: those whose id starts with the module name and <c>.</c>, sorted by id.</summary>
    /// <param name="name">The module name, such as <c>drone</c>.</param>
    /// <returns>The module's entries; empty when it has none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    public IReadOnlyList<GesStoreEntry> Module(string name)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        var prefix = name + ".";
        var start = LowerBound(prefix);
        var end = start;
        while (end < _entries.Length && _entries[end].Id.StartsWith(prefix, StringComparison.Ordinal)) end++;
        var result = new GesStoreEntry[end - start];
        Array.Copy(_entries, start, result, 0, result.Length);
        return result;
    }

    /// <summary>
    /// Returns the handles of every entry through a projection (specs/Schemas.md#projections), sorted by id, each carrying the
    /// projection and its version: the content hash of the projected state for a type <c>versioned by hash(#ges)</c>, the entry's version
    /// otherwise. A filtered projection lists only the entries that pass its rules. The list is computed on each call.
    /// </summary>
    /// <param name="projection">A projection of the store's state, one of <see cref="GesHandleType.Projections"/>.</param>
    /// <returns>The projected handles, as a script receives them as <c>@Name(:P)~</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="projection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="projection"/> is no projection of the store's state.</exception>
    public IReadOnlyList<GesHandle> Index(GesSchema projection)
    {
        if (projection is null) throw new ArgumentNullException(nameof(projection));
        if (!projection.Declaration.Narrows(Type.Resolved.State!))
            throw new ArgumentException($"':{projection.Name}' is no projection of '@{Type.Name}'.", nameof(projection));
        var result = new List<GesHandle>(_entries.Length);
        var hashed = Hashed(Type);
        var filtered = projection.Declaration.IsFiltered;
        Span<byte> bytes = stackalloc byte[GesHash32.Length];
        foreach (var entry in _entries)
        {
            var version = entry.Handle.Version;
            if (hashed || filtered)
            {
                var projected = GesSchemaValues.Project(projection.Declaration, entry.Value);
                if (projected.IsNothing) continue;
                if (hashed)
                {
                    GesSchemaValues.ProjectedHash(Type, projection.Declaration, projected).CopyTo(bytes);
                    version = GesValue.GesBytes(bytes);
                }
            }

            result.Add(entry.Handle.WithView(version, projection.Name));
        }

        return new GesReadOnlyArray<GesHandle>(result.ToArray());
    }

    /// <summary>Reads a store of a handle type from its roots.</summary>
    /// <param name="type">The handle type, which has a state.</param>
    /// <param name="roots">The roots, read in this order.</param>
    /// <param name="files">The source of every file's text.</param>
    /// <param name="dependencies">The stores of other types whose handles entries may name or pin; none when <see langword="null"/>.</param>
    /// <param name="limits">The limits of each file; <see cref="GesDocumentLimits.Default"/> when <see langword="null"/>.</param>
    /// <returns>The store.</returns>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="dependencies"/> and <paramref name="limits"/>, a root or a dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The type has no state, two roots share a name, or two stores share a type.</exception>
    /// <exception cref="GesStoreException">The store has errors; the exception lists every one.</exception>
    public static GesStore Read(GesHandleType type, IReadOnlyList<GesStoreRoot> roots, IGesStoreFiles files, IReadOnlyList<GesStore>? dependencies = null, GesDocumentLimits? limits = null)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        return Read([type], roots, files, dependencies, limits)[0];
    }

    /// <summary>
    /// Reads the stores of several handle types from the same roots (specs/Documents.md#reading-a-store): each file holds the entries of
    /// the types its header names, and only the requested types are checked.
    /// </summary>
    /// <param name="types">The handle types, each with a state, with distinct names.</param>
    /// <param name="roots">The roots, read in this order.</param>
    /// <param name="files">The source of every file's text.</param>
    /// <param name="dependencies">The stores of other types whose handles entries may name or pin; none when <see langword="null"/>.</param>
    /// <param name="limits">The limits of each file; <see cref="GesDocumentLimits.Default"/> when <see langword="null"/>.</param>
    /// <returns>The stores, one per type in the order of <paramref name="types"/>.</returns>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="dependencies"/> and <paramref name="limits"/>, a type, a root or a dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// No type is given, a type has no state, two types share a name, two roots share a name, or two stores share a type.
    /// </exception>
    /// <exception cref="GesStoreException">The stores have errors; the exception lists every one.</exception>
    public static IReadOnlyList<GesStore> Read(IReadOnlyList<GesHandleType> types, IReadOnlyList<GesStoreRoot> roots, IGesStoreFiles files, IReadOnlyList<GesStore>? dependencies = null, GesDocumentLimits? limits = null)
        => Read(types, roots, files, dependencies, limits, null);

    // Reads named roots; internal types are allowed only with the host's builder of their states.
    internal static IReadOnlyList<GesStore> Read(IReadOnlyList<GesHandleType> types, IReadOnlyList<GesStoreRoot> roots, IGesStoreFiles files, IReadOnlyList<GesStore>? dependencies, GesDocumentLimits? limits, GesInternalStates? states)
    {
        if (roots is null) throw new ArgumentNullException(nameof(roots));
        if (files is null) throw new ArgumentNullException(nameof(files));
        var read = Types(types, states is not null);
        var others = Dependencies(read, dependencies);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            if (root is null) throw new ArgumentNullException(nameof(roots));
            if (root.Name is null || root.Path is null) throw new ArgumentNullException(nameof(roots));
            if (!names.Add(root.Name)) throw new ArgumentException($"Two roots are named '{root.Name}'.", nameof(roots));
        }

        return new Reading(read, files.Read, others, limits, states).Stores(roots, null);
    }

    /// <summary>
    /// Reads a store of a handle type from versioned sources (specs/Documents.md#reading-from-handles): each root is a root handle and
    /// the path of its root file, and every file is requested from the source by the root handle and the file's root-relative path.
    /// </summary>
    /// <param name="type">The handle type, which has a state.</param>
    /// <param name="roots">The roots, read in this order; a root without a version is pinned by the version of its first answer.</param>
    /// <param name="source">The source of every file.</param>
    /// <param name="dependencies">The stores of other types whose handles entries may name or pin; none when <see langword="null"/>.</param>
    /// <param name="limits">The limits of each file; <see cref="GesDocumentLimits.Default"/> when <see langword="null"/>.</param>
    /// <returns>The store, whose <see cref="Sources"/> are the root handles with the versions they were read at.</returns>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="dependencies"/> and <paramref name="limits"/>, a root or a dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The type has no state, a root handle carries a part, two roots have equal handles, or two stores share a type.
    /// </exception>
    /// <exception cref="GesHandleException">
    /// The source passed an invalid version (<c>runtime.handleResolveFailed</c>) or another version than the root's
    /// (<c>runtime.handleVersionMismatch</c>).
    /// </exception>
    /// <exception cref="GesStoreException">The store has errors; the exception lists every one.</exception>
    public static GesStore Read(GesHandleType type, IReadOnlyList<GesStoreSourceRoot> roots, IGesStoreSource source, IReadOnlyList<GesStore>? dependencies = null, GesDocumentLimits? limits = null)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        return Read([type], roots, source, dependencies, limits)[0];
    }

    /// <summary>
    /// Reads the stores of several handle types from versioned sources (specs/Documents.md#reading-from-handles), as
    /// <see cref="Read(IReadOnlyList{GesHandleType}, IReadOnlyList{GesStoreRoot}, IGesStoreFiles, IReadOnlyList{GesStore}, GesDocumentLimits)"/> reads them from
    /// named roots.
    /// </summary>
    /// <param name="types">The handle types, each with a state, with distinct names.</param>
    /// <param name="roots">The roots, read in this order; a root without a version is pinned by the version of its first answer.</param>
    /// <param name="source">The source of every file.</param>
    /// <param name="dependencies">The stores of other types whose handles entries may name or pin; none when <see langword="null"/>.</param>
    /// <param name="limits">The limits of each file; <see cref="GesDocumentLimits.Default"/> when <see langword="null"/>.</param>
    /// <returns>The stores, one per type in the order of <paramref name="types"/>, whose <see cref="Sources"/> are the root handles with the versions they were read at.</returns>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="dependencies"/> and <paramref name="limits"/>, a type, a root or a dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// No type is given, a type has no state, two types share a name, a root handle carries a part, two roots have equal handles, or
    /// two stores share a type.
    /// </exception>
    /// <exception cref="GesHandleException">
    /// The source passed an invalid version (<c>runtime.handleResolveFailed</c>) or another version than the root's
    /// (<c>runtime.handleVersionMismatch</c>).
    /// </exception>
    /// <exception cref="GesStoreException">The stores have errors; the exception lists every one.</exception>
    public static IReadOnlyList<GesStore> Read(IReadOnlyList<GesHandleType> types, IReadOnlyList<GesStoreSourceRoot> roots, IGesStoreSource source, IReadOnlyList<GesStore>? dependencies = null, GesDocumentLimits? limits = null)
    {
        if (roots is null) throw new ArgumentNullException(nameof(roots));
        if (source is null) throw new ArgumentNullException(nameof(source));
        var read = Types(types);
        var others = Dependencies(read, dependencies);
        var sources = new HandleSources(source, roots.Count);
        var names = new GesStoreRoot[roots.Count];
        for (var index = 0; index < names.Length; index++)
        {
            var root = roots[index];
            if (root?.Handle is null || root.Path is null) throw new ArgumentNullException(nameof(roots));
            if (root.Handle.HasPart) throw new ArgumentException($"The root {root.Handle} carries a part.", nameof(roots));
            if (!sources.Add(root.Handle)) throw new ArgumentException($"The root {root.Handle} is given twice.", nameof(roots));
            names[index] = new GesStoreRoot(root.Handle.ToString(), root.Path);
        }

        return new Reading(read, sources.Read, others, limits).Stores(names, sources);
    }

    /// <summary>
    /// Reads a state document of a handle type alone, outside a store (specs/Documents.md#state-documents): its header names
    /// the type's state, and its references and handles name entries of the given stores as those of a root entry of the type
    /// do, the type's own store included.
    /// </summary>
    /// <param name="type">The handle type, which has a state and is not internal.</param>
    /// <param name="text">The document text.</param>
    /// <param name="stores">The stores whose entries the document may name or pin, of distinct types; none when <see langword="null"/>.</param>
    /// <param name="limits">The limits of the document; <see cref="GesDocumentLimits.Default"/> when <see langword="null"/>.</param>
    /// <returns>The state, its references read as handles of the named entries.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/>, <paramref name="text"/> or a store is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The type has no state or is internal, or two stores share a type.</exception>
    /// <exception cref="GesStoreException">The document has errors; the exception lists every one, without root or path.</exception>
    public static GesValue ReadState(GesHandleType type, string text, IReadOnlyList<GesStore>? stores = null, GesDocumentLimits? limits = null)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        if (text is null) throw new ArgumentNullException(nameof(text));
        Types([type]);
        return new Reading([], static (_, _) => null, Dependencies([], stores), limits).State(type, text);
    }

    /// <summary>Returns whether the store holds an entry for a handle's identity, its id and part; its version is not compared.</summary>
    /// <param name="handle">The handle.</param>
    /// <returns><see langword="true"/> when the store has an entry of the handle's type with its identity.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is <see langword="null"/>.</exception>
    public bool Contains(GesHandle handle)
    {
        if (handle is null) throw new ArgumentNullException(nameof(handle));
        if (handle.TypeName != Type.Name) return false;
        if (View is not null) return this[EntryId(handle)] is not null;
        return IdOf(Type, handle) is { } id && this[id] is not null;
    }

    /// <summary>
    /// Answers a handle of a known id with its entry's state and, for a type <c>versioned by hash(#ges)</c>, its content hash; any
    /// other as missing. A network cache (specs/Network.md#stores) answers its entries with their versions, unchanged when the call's
    /// held version is the one it would answer, and a view it does not hold, wider than the owner's projection, as not visible.
    /// </summary>
    /// <param name="call">The call holding the handle.</param>
    public void Resolve(GesHandleResolveCall call)
    {
        if (call is null) throw new ArgumentNullException(nameof(call));
        var handle = call.Handle;
        if (View is { } view)
        {
            if (this[EntryId(handle)] is not { } cached)
            {
                call.SetMissing();
                return;
            }

            var requested = call.Projection?.Declaration ?? Type.Resolved.State!;
            if (requested != view && !requested.Narrows(view))
            {
                call.SetNotVisible();
                return;
            }

            // The asker holds the answer of this entry's version: the entry is unchanged since.
            if (Holds(call.HeldVersion, cached))
            {
                call.SetUnchanged();
                return;
            }

            // An entry of a versioned type without one comes from a store that hides its versions (specs/Network.md#stores).
            if (cached.Native.IsNothing) call.SetUnversioned(cached.Value);
            else call.SetState(cached.Value, cached.Native);
            return;
        }

        if (IdOf(Type, handle) is not { } id || this[id] is not { } entry)
        {
            call.SetMissing();
            return;
        }

        if (Hashed(Type)) call.SetState(entry.Value, entry.Handle.Version);
        else call.SetState(entry.Value);
    }

    // Whether a held version is the one the cache answers for the entry: its native version, the content hash for a hash
    // type; compared without allocating.
    private static bool Holds(GesValue held, GesStoreEntry cached)
        => !held.IsNothing && !cached.Native.IsNothing && GesHandleStates.VersionEquals(held, cached.Native);

    // Whether the type's entries carry a content hash: a type `versioned by hash(#ges)` of its own or keyed; an attached
    // type has its root's version.
    private static bool Hashed(GesHandleType type) => type.Version == GesHandleVersionKind.GesHash && (type.Root is null || type.IsKeyed);

    // Whether the type's entries have plain Text ids, which module blocks group and which `Module` lists; the id of several
    // values has no name a module could prefix.
    private static bool PlainText(GesHandleType type) => type.Root is null && type.Id is { IsText: true, Form: null };

    // The entry id of a handle of a type: its Text id for a type with a Text id and no root, its text without type and
    // version otherwise; null for a handle whose form does not fit the type.
    private static string? IdOf(GesHandleType type, GesHandle handle)
    {
        if (handle.TypeName != type.Name) return null;
        if (PlainText(type)) return !handle.HasPart && handle.Id.ValueKind == GesBytecodeTypeKind.Text ? handle.Id.AsText() : null;
        return EntryId(handle);
    }

    /// <summary>
    /// Lists the handle of every entry, sorted by id, without versions; for a root, a type with that root lists the entries with the
    /// root's id, any other type none.
    /// </summary>
    /// <param name="root">Null for every entry, else the root whose keyed entries are listed.</param>
    /// <returns>The entry handles.</returns>
    public IReadOnlyList<GesHandle>? Handles(GesHandle? root)
    {
        var result = new List<GesHandle>(root is null ? _entries.Length : 0);
        foreach (var entry in _entries)
        {
            // Only a network cache of a keyed type has entries keyed by a root: those with the root's id.
            if (root is not null && (Type.Root?.Name != root.TypeName || !GesHandle.KeyEquals(entry.Handle.Id, root.Id))) continue;
            result.Add(entry.Handle.WithView(default, ""));
        }

        return new GesReadOnlyArray<GesHandle>(result.ToArray());
    }

    /// <summary>
    /// Enumerates the entries <see cref="Handles(GesHandle?)"/> lists, in key order, each with its state and, for a type
    /// versioned by <c>#ges</c>, its version; a view of a network cache returns <see langword="null"/>, so that the host
    /// resolves each state through <see cref="Resolve(GesHandleResolveCall)"/> and its narrowing check.
    /// </summary>
    /// <param name="root">Null for every entry, else the root whose keyed entries are enumerated.</param>
    /// <returns>The entries in key order, or <see langword="null"/> for a view.</returns>
    public IEnumerable<(GesHandle Handle, GesValue State)>? Enumerate(GesHandle? root)
    {
        if (View is not null) return null;
        var result = new List<(GesHandle Handle, GesValue State)>(root is null ? _entries.Length : 0);
        var hashed = Hashed(Type);
        foreach (var entry in _entries)
        {
            if (root is not null && (Type.Root?.Name != root.TypeName || !GesHandle.KeyEquals(entry.Handle.Id, root.Id))) continue;
            result.Add((entry.Handle.WithView(hashed ? entry.Handle.Version : default, ""), entry.Value));
        }

        // Entries are sorted by id text, which orders Number ids differently from their keys.
        result.Sort((left, right) => left.Handle.CompareTo(right.Handle));
        return result;
    }

    private static GesHandleType[] Types(IReadOnlyList<GesHandleType> types, bool internals = false)
    {
        if (types is null) throw new ArgumentNullException(nameof(types));
        if (types.Count == 0) throw new ArgumentException("A read needs at least one type.", nameof(types));
        var result = new GesHandleType[types.Count];
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < result.Length; index++)
        {
            var type = types[index] ?? throw new ArgumentNullException(nameof(types));
            if (!type.HasState) throw new ArgumentException($"@{type.Name} has no state; a store needs a type with one.", nameof(types));
            if (type.IsInternal && !internals) throw new ArgumentException($"@{type.Name} is internal; only its host reads its stores.", nameof(types));
            if (!names.Add(type.Name)) throw new ArgumentException($"@{type.Name} is requested twice.", nameof(types));
            result[index] = type;
        }

        return result;
    }

    private static Dictionary<string, GesStore> Dependencies(GesHandleType[] types, IReadOnlyList<GesStore>? dependencies)
    {
        var others = new Dictionary<string, GesStore>(StringComparer.Ordinal);
        foreach (var dependency in dependencies ?? [])
        {
            if (dependency is null) throw new ArgumentNullException(nameof(dependencies));
            if (Array.Exists(types, type => type.Name == dependency.Type.Name) || !others.TryAdd(dependency.Type.Name, dependency))
                throw new ArgumentException($"More than one store of @{dependency.Type.Name}.", nameof(dependencies));
        }

        return others;
    }

    private int LowerBound(string id)
    {
        int low = 0, high = _entries.Length;
        while (low < high)
        {
            var middle = (low + high) >>> 1;
            if (GesText.CompareScalarOrdinal(_entries[middle].Id, id) < 0) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    // A file a store reached, numbered in reading order; a missing root file has no text.
    private sealed class SourceFile(int index, string root, string path, string? text)
    {
        internal int Index { get; } = index;

        internal string Root { get; } = root;

        internal string Path { get; } = path;

        // The containers of the file in which an entry failed to read; null without one.
        internal HashSet<GesDocumentNode>? Broken { get; init; }

        // The errors of the file behind those its entries report one by one.
        internal int Uncounted { get; set; }

        // The locations of the file's offsets; null without a text.
        internal GesDocumentLines? Lines { get; } = text is null ? null : new GesDocumentLines(text);

        internal GesSourceLocation At(int offset)
        {
            if (Lines is null || offset < 0) return new GesSourceLocation(Path, ModuleName: Root);
            var (line, column) = Lines.Location(offset);
            return new GesSourceLocation(Path, line, column, ModuleName: Root);
        }
    }

    // An entry before its check: the key in its store file and the value, written there or in an imported state document.
    private sealed class Pending(TypeReading owner, SourceFile keyFile, GesStoreItem item, SourceFile valueFile, GesDocumentNode value)
    {
        // The read type the entry belongs to.
        internal TypeReading Owner { get; } = owner;

        internal SourceFile KeyFile { get; } = keyFile;

        internal GesStoreItem Item { get; } = item;

        internal SourceFile ValueFile { get; } = valueFile;

        internal GesDocumentNode Value { get; } = value;

        // The entry id and the handle without version, once the key is checked against the type's id form.
        internal string Id { get; set; } = item.Module.Length == 0 ? item.Key : item.Module + "." + item.Key;

        internal GesHandle? Identity { get; set; }

        // The root handle without version and the part of a type with a root.
        internal GesHandle? Root { get; set; }

        internal GesValue Part { get; set; }

        // The resolved references and handles of the value, in reading order.
        internal List<Link> Links { get; } = [];

        // The references that stand where only a `:Type` value fits, which name a type instead (specs/Documents.md#references).
        internal List<GesDocumentNode> TypeNames { get; } = [];

        internal bool Broken { get; set; }

        // The references of the value and its Map keys that name nothing, where all errors are asked for.
        internal HashSet<(GesDocumentNode Node, int KeyIndex)>? Unknown { get; set; }

        // Whether the entry is a state document read alone (ReadState), which has no id and whose own references name
        // entries of its type's given store.
        internal bool Alone { get; init; }

        // The state of a document read alone, once it is checked.
        internal GesValue AloneState { get; set; }

        // Whether the id check kept the entry: its key fits its type's id form and its id is the first of its store.
        internal bool Kept { get; set; }

        // 0 unvisited, 1 on the current pin chain, 2 checked, 3 failed or skipped.
        internal int State { get; set; }

        // The link the walk along the pin chain looks at next.
        internal int NextLink { get; set; }

        internal GesStoreEntry? Entry { get; set; }

        // The check of an entry whose values name entries of a List in another entry, compared after every entry.
        internal GesSchemaDocumentCheck? Names { get; set; }
    }

    // A reference or complete handle with its target: an own entry or one of a dependency. A key replaces the label at
    // `KeyIndex` of `Node`; otherwise `Node` itself is replaced.
    private sealed class Link(GesDocumentNode node, int keyIndex, int offset, bool pinned, Pending? own, GesStoreEntry? other)
    {
        internal GesDocumentNode Node { get; } = node;

        internal int KeyIndex { get; } = keyIndex;

        internal int Offset { get; } = offset;

        internal bool Pinned { get; } = pinned;

        internal Pending? Own { get; } = own;

        internal GesStoreEntry? Other { get; } = other;
    }

    // A reference that names no entry of a known store, one that is read or a dependency: as written, its id, which is empty for a
    // handle that does not fit the type, and the module a short one stands in.
    private sealed record UnknownReference(string Written, string Id, string Module, TypeReading? Reading, GesStore? Store);

    // A store file on the import chain with the types read from it and the item that is read next.
    private sealed class OpenFile(string key, SourceFile file, GesStoreSyntax syntax, HashSet<string> wanted)
    {
        internal string Key { get; } = key;

        internal SourceFile File { get; } = file;

        internal GesStoreSyntax Syntax { get; } = syntax;

        internal HashSet<string> Wanted { get; } = wanted;

        internal int NextItem { get; set; }
    }

    // The entries of one read type: in reading order, by id and, once the ids are checked, the sorted ids.
    private sealed class TypeReading(GesHandleType type)
    {
        internal GesHandleType Type { get; } = type;

        internal List<Pending> Pending { get; } = [];

        internal Dictionary<string, Pending> Ids { get; } = new(StringComparer.Ordinal);

        internal string[] SortedIds { get; set; } = [];

        // Whether the store may hold more ids than were read, because an error hides them, so that an unknown one is no error.
        internal bool IsIncomplete { get; set; }

        // The Text ids of entries that were left out because their id is too long.
        internal HashSet<string>? Rejected { get; set; }

        internal bool MayHold(string id) => IsIncomplete || Rejected?.Contains(id) == true;

        // The state declaration as the one schema type of an entry's value.
        internal List<GesResolvedType> StateTypes { get; } = !type.IsInternal && type.Resolved.State is { } state ? [new GesResolvedType { Kind = GesSchemaTypeKind.Reference, Reference = state }] : [];
    }

    // The text of a root's file, or null when the root has none.
    internal delegate string? Fetch(string root, string path);

    // The roots of a store read from handles, by the text form of each root handle, with the version each is read at.
    internal sealed class HandleSources(IGesStoreSource source, int capacity)
    {
        private const int MaxPathLength = 256;
        private readonly List<Source> _ordered = new(capacity);
        private readonly Dictionary<string, Source> _byName = new(StringComparer.Ordinal);

        internal bool Add(GesHandle root)
        {
            var entry = new Source(root);
            if (!_byName.TryAdd(root.ToString(), entry)) return false;
            _ordered.Add(entry);
            return true;
        }

        // The roots with the versions they were read at, in the given order.
        internal GesHandle[] Read()
        {
            var result = new GesHandle[_ordered.Count];
            for (var index = 0; index < result.Length; index++)
            {
                var entry = _ordered[index];
                result[index] = entry.Version.IsNothing ? entry.Handle : entry.Handle.WithVersion(entry.Version);
            }

            return result;
        }

        internal string? Read(string root, string path)
        {
            var entry = _byName[root];
            if (Encoding.UTF8.GetByteCount(path) > MaxPathLength) return null;
            var handle = entry.Version.IsNothing ? entry.Handle : entry.Handle.WithVersion(entry.Version);
            var file = source.Read(handle, path);
            var passed = file.Version;
            if (!passed.IsNothing)
            {
                var symbol = root + "/" + path;
                if (!IsVersion(passed))
                    throw new GesHandleException(GesDiagnosticCodes.RuntimeHandleResolveFailed, symbol, $"The source of {root} passed no valid version.");
                if (entry.Version.IsNothing) entry.Version = passed;
                else if (!GesHandleStates.VersionEquals(entry.Version, passed))
                    throw new GesHandleException(GesDiagnosticCodes.RuntimeHandleVersionMismatch, symbol, $"The source of {root} delivered another version.");
            }

            return file.Text;
        }

        private static bool IsVersion(GesValue version)
            => version.ValueKind == GesBytecodeTypeKind.Integer && version.Unit == GesQuantityUnit.UnitNone
                || version.ValueKind == GesBytecodeTypeKind.Bytes && version.AsBytes().Length is GesHash20.Length or GesHash32.Length;

        private sealed class Source(GesHandle handle)
        {
            internal GesHandle Handle { get; } = handle;

            internal GesValue Version { get; set; } = handle.Version;
        }
    }

    internal sealed class Reading
    {
        // The unknown references of one read that search all ids of a store for a suggestion (specs/Documents.md#references). Both
        // the wrong references and the ids come from the documents, so searching for each would take their product.
        private const int MaximumSuggestionSearches = 100;

        private readonly GesHandleType[] _types;
        private readonly Fetch _fetch;
        private readonly Dictionary<string, GesStore> _dependencies;
        private readonly Dictionary<string, TypeReading> _reading = new(StringComparer.Ordinal);
        private readonly string[] _names;
        private readonly List<(SourceFile File, int Offset, GesStoreDiagnostic Diagnostic)> _diagnostics = [];

        // The unknown references among the errors, by index in `_diagnostics`.
        private readonly Dictionary<int, UnknownReference> _unknown = [];
        private readonly List<SourceFile> _files = [];

        // Every store file read so far by root and path, null when it failed; each is read and reports its errors once.
        private readonly Dictionary<string, (SourceFile File, GesStoreSyntax Syntax)?> _parsed = new(StringComparer.Ordinal);

        // The root, path and type of every part of a file read so far.
        private readonly HashSet<string> _visited = new(StringComparer.Ordinal);
        private readonly HashSet<string> _chain = new(StringComparer.Ordinal);

        // The files of the import chain being read, the root file first.
        private readonly List<OpenFile> _open = [];
        private readonly List<Pending> _pending = [];
        private readonly GesSchemaDocumentCheck.SchemaFacts _facts = new();

        // Builds the states of internal types; only the host reads them (GameEventScriptHost.LoadStores).
        private readonly GesInternalStates? _states;

        // The limits of each store file and state document.
        private readonly GesDocumentLimits _limits;

        // A host snapshot may hold parts whose root a transaction removed (GameEventScriptHost.LoadStores).
        private readonly bool _missingRoots;

        // Whether reading goes on behind errors. The first reading ends at them and a second one finds them all, from the texts the
        // first one was given.
        private readonly bool _all;
        private readonly Dictionary<(string Root, string Path), string?> _texts;

        // The reading that finds all errors.
        private Reading(Reading first)
            : this(first._types, first._fetch, first._dependencies, first._limits, first._states, first._missingRoots)
        {
            _all = true;
            _texts = first._texts;
        }

        internal Reading(GesHandleType[] types, Fetch files, Dictionary<string, GesStore> dependencies, GesDocumentLimits? limits, GesInternalStates? states = null, bool missingRoots = false)
        {
            _limits = limits ?? GesDocumentLimits.Default;
            _states = states;
            _missingRoots = missingRoots;
            _types = types;
            _fetch = files;
            _dependencies = dependencies;
            _texts = [];
            _names = new string[types.Length];
            for (var index = 0; index < types.Length; index++)
            {
                _names[index] = types[index].Name;
                _reading.Add(types[index].Name, new TypeReading(types[index]));
            }
        }

        internal GesStore[] Stores(IReadOnlyList<GesStoreRoot> roots, HandleSources? sources)
        {
            if (Run(roots, sources) is { } stores) return stores;
            var all = new Reading(this);
            all.Run(roots, sources);
            throw new GesStoreException((all._diagnostics.Count > 0 ? all : this).Sorted());
        }

        internal GesValue State(GesHandleType type, string text)
        {
            if (RunState(type, text) is { } state) return state;
            var all = new Reading(this);
            all.RunState(type, text);
            throw new GesStoreException((all._diagnostics.Count > 0 ? all : this).Sorted());
        }

        private string? Text(string root, string path)
        {
            if (_texts.TryGetValue((root, path), out var known)) return known;
            return _texts[(root, path)] = _fetch(root, path);
        }

        // The stores, or null with an error.
        private GesStore[]? Run(IReadOnlyList<GesStoreRoot> roots, HandleSources? sources)
        {
            var named = new HashSet<string>(StringComparer.Ordinal);
            var complete = true;
            foreach (var root in roots)
            {
                var path = Combine("", root.Path);
                if (path is null)
                {
                    var file = AddFile(root.Name, root.Path, null);
                    Report(file, -1, GesStoreException.ImportOutsideRoot, $"The root file path '{root.Path}' steps above the root.");
                    complete = false;
                    continue;
                }

                if (ReadStoreFile(root.Name, path) is { } header) named.UnionWith(header);
                else complete = false;
            }

            if (!complete) Incomplete(_names);

            // A requested type that no root file names, once every root file was read: at the header of the first.
            if (complete && roots.Count > 0)
            {
                var (first, firstSyntax) = _parsed[roots[0].Name + "\n" + Combine("", roots[0].Path)]!.Value;
                foreach (var name in _names)
                    if (!named.Contains(name))
                        Report(first, firstSyntax.HeaderOffset, GesStoreException.TypeNotInHeader, $"No root file's header names @{name}.");
            }

            // Ids and entries are checked in one pass: an entry whose key the id check rejects is skipped by the entry check,
            // so a duplicate id and an unknown reference elsewhere are reported together.
            if (_diagnostics.Count == 0 || _all)
            {
                CheckIds();
                CheckEntries();
            }
            if (_diagnostics.Count > 0) return null;
            var read = sources?.Read() ?? [];
            var result = new GesStore[_types.Length];
            for (var index = 0; index < result.Length; index++)
            {
                var reading = _reading[_names[index]];
                var entries = new GesStoreEntry[reading.Pending.Count];
                for (var entry = 0; entry < entries.Length; entry++) entries[entry] = reading.Pending[entry].Entry!;
                Array.Sort(entries, (left, right) => GesText.CompareScalarOrdinal(left.Id, right.Id));
                result[index] = new GesStore(_types[index], entries, read);
            }

            return result;
        }

        // Reads a state document of `type` alone: its references resolve against the dependencies, the type's own store included.
        private GesValue? RunState(GesHandleType type, string text)
        {
            var owner = new TypeReading(type);
            var syntax = ReadDocument(text);
            var file = AddFile("", "", text, syntax.Broken);
            Pending? pending = null;
            if (GesDocumentReader.ReadStore(text, _limits.Scalars, _limits.Items).IsStore) Report(file, -1, GesStoreException.ImportKind, "The document is a store file, not a state document.");
            else if (ReportDocument(file, syntax) && !Goes(syntax))
            {
            }
            else if (syntax.Schema != GesDocumentSchemaSyntax.Type) Report(file, -1, GesStoreException.ImportKind, "The document names no state type in a :Schema header.");
            else if (syntax.SchemaName != type.StateName)
                Report(file, -1, GesStoreException.ImportType, $"The document is a :{syntax.SchemaName} document, not a :{type.StateName} state.");
            else
            {
                var item = new GesStoreItem(GesStoreItemKind.EntryImport, type.Name, "", "", -1, null, "", -1);
                pending = new Pending(owner, file, item, file, syntax.Root!) { Alone = true, Kept = true };
                Collect(pending, pending.Value, owner.StateTypes);
                if (Holds(pending) || _all) CheckNames(pending);
            }

            return _diagnostics.Count > 0 ? null : pending!.AloneState;
        }

        private GesDocumentSyntax ReadDocument(string text)
            => _all ? GesDocumentReader.ReadAll(text, references: true, names: true, _limits.Scalars, _limits.Items)
                : GesDocumentReader.Read(text, references: true, names: true, _limits.Scalars, _limits.Items);

        // Whether the entries of a document with reading errors are checked as far as they were read.
        private bool Goes(GesDocumentSyntax syntax) => _all && syntax.HasReadableHeader && syntax.Root is not null;

        // Step 1: the parts of a root file of the read types and, at each import, the imported file. Returns the header's types, or
        // null when the root file failed or holds none of the read types. An import chain can be as long as the store has files, so
        // its files stand in `_open`, not on the native stack.
        private string[]? ReadStoreFile(string root, string path)
        {
            var header = OpenStoreFile(root, path, null, -1, new HashSet<string>(_names, StringComparer.Ordinal), null, null);
            while (_open.Count > 0)
            {
                var depth = _open.Count;
                var open = _open[depth - 1];
                var file = open.File;
                var items = open.Syntax.Items;
                while (open.NextItem < items.Length && _open.Count == depth)
                {
                    var item = items[open.NextItem++];
                    switch (item.Kind)
                    {
                        case GesStoreItemKind.Section:
                            break;
                        case GesStoreItemKind.Import when item.Section.Length == 0:
                            if (Imported(file, item) is not { } rooted || OpenStoreFile(root, rooted, file, item.PathOffset, open.Wanted, null, open.Syntax.TypeNames) is null) Incomplete(open.Wanted);
                            break;
                        case GesStoreItemKind.Import:
                            if (open.Wanted.Contains(item.Section)
                                && (Imported(file, item) is not { } imported || OpenStoreFile(root, imported, file, item.PathOffset, [item.Section], item.Section, null) is null))
                                Incomplete([item.Section]);
                            break;
                        case GesStoreItemKind.Entry:
                            if (open.Wanted.Contains(item.Section)) Add(new Pending(_reading[item.Section], file, item, file, item.Value!));
                            break;
                        default:
                            if (open.Wanted.Contains(item.Section) && !ReadStateDocument(file, item, _reading[item.Section]) && _all)
                                Add(new Pending(_reading[item.Section], file, item, file, GesDocumentNode.Error(item.PathOffset)));
                            break;
                    }
                }

                // An import opened a file, which is read before the rest of this one.
                if (_open.Count > depth) continue;
                _chain.Remove(open.Key);
                _open.RemoveAt(depth - 1);
            }

            return header;
        }

        // Puts a store file on the import chain when it holds parts of the wanted types that are not read yet. An import in the body of
        // `section` needs that type in the imported header; a root import of a file of several types needs the imported types
        // `within` the importer's. Returns the header's types, or null when the file failed or holds none of the wanted types.
        private string[]? OpenStoreFile(string root, string path, SourceFile? importer, int importOffset, HashSet<string> want, string? section, string[]? within)
        {
            var key = root + "\n" + path;
            if (_chain.Contains(key))
            {
                Report(importer!, importOffset, GesStoreException.ImportCycle, $"'{path}' imports itself through its import chain.");
                return null;
            }

            if (!_parsed.TryGetValue(key, out var parsed))
            {
                parsed = Parse(root, path, importer, importOffset);
                _parsed.Add(key, parsed);
            }

            if (parsed is not var (file, syntax)) return null;
            string? mismatch = null;
            if (section is not null && Array.IndexOf(syntax.TypeNames, section) < 0)
            {
                mismatch = $"'{path}' is a store of {Names(syntax.TypeNames)}, which holds no @{section}.";
            }
            else if (within is not null)
            {
                foreach (var name in syntax.TypeNames)
                {
                    if (Array.IndexOf(within, name) >= 0) continue;
                    mismatch = $"'{path}' holds @{name}, which the header of the importing file does not name.";
                    break;
                }
            }
            else if (importer is null && !Array.Exists(syntax.TypeNames, want.Contains))
            {
                mismatch = $"'{path}' is a store of {Names(syntax.TypeNames)}, not of {Names(want)}.";
            }

            if (mismatch is not null)
            {
                if (importer is null) Report(file, syntax.HeaderOffset, GesStoreException.ImportType, mismatch);
                else Report(importer, importOffset, GesStoreException.ImportType, mismatch);
                return null;
            }

            var wanted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in syntax.TypeNames)
                if (want.Contains(name) && _visited.Add(key + "\n" + name)) wanted.Add(name);
            if (wanted.Count == 0) return syntax.TypeNames;
            _chain.Add(key);
            _open.Add(new OpenFile(key, file, syntax, wanted));
            return syntax.TypeNames;
        }

        // Reads a store file the first time it is reached and reports its kind, its reading errors and its sections of
        // types its header does not name.
        private (SourceFile File, GesStoreSyntax Syntax)? Parse(string root, string path, SourceFile? importer, int importOffset)
        {
            var text = Text(root, path);
            if (text is null)
            {
                if (importer is null) Report(AddFile(root, path, null), -1, GesStoreException.ImportMissing, $"The root '{root}' has no file '{path}'.");
                else Report(importer, importOffset, GesStoreException.ImportMissing, $"The root '{root}' has no file '{path}'.");
                return null;
            }

            var syntax = _all ? GesDocumentReader.ReadStoreAll(text, _limits.Scalars, _limits.Items) : GesDocumentReader.ReadStore(text, _limits.Scalars, _limits.Items);
            var file = AddFile(root, path, text, syntax.Broken);
            if (!syntax.IsStore)
            {
                if (importer is null) Report(file, syntax.HeaderOffset, GesStoreException.ImportKind, $"'{path}' is no store file.");
                else Report(importer, importOffset, GesStoreException.ImportKind, $"'{path}' is no store file.");
                return null;
            }

            if (syntax.Diagnostic is { } diagnostic)
            {
                if (_all) foreach (var error in syntax.Diagnostics) ReportDocument(file, error);
                else ReportDocument(file, diagnostic);
                if (!_all || !syntax.HasReadableHeader || syntax.Diagnostics[^1].LimitName is not null) return null;
                Incomplete(syntax.TypeNames);
            }

            foreach (var item in syntax.Items)
                if (item.Kind == GesStoreItemKind.Section && Array.IndexOf(syntax.TypeNames, item.Key) < 0)
                    Report(file, item.KeyOffset, GesStoreException.SectionType, $"The header of '{path}' does not name @{item.Key}.");
            return (file, syntax);
        }

        private static string Names(IEnumerable<string> names)
        {
            var builder = new StringBuilder();
            foreach (var name in names)
            {
                if (builder.Length > 0) builder.Append(", ");
                builder.Append('@').Append(name);
            }

            return builder.ToString();
        }

        // Notes that stores may hold ids nobody knows.
        private void Incomplete(IEnumerable<string> types)
        {
            foreach (var type in types)
                if (_reading.TryGetValue(type, out var reading)) reading.IsIncomplete = true;
        }

        private void Add(Pending pending)
        {
            _pending.Add(pending);
            pending.Owner.Pending.Add(pending);
        }

        // The state document of `key: import 'path'`; false when it gives no value to check.
        private bool ReadStateDocument(SourceFile file, GesStoreItem item, TypeReading owner)
        {
            if (Imported(file, item) is not { } path) return false;
            var text = Text(file.Root, path);

            if (text is null) return Refuse(GesStoreException.ImportMissing, $"The root '{file.Root}' has no file '{path}'.");
            var syntax = ReadDocument(text);
            if (GesDocumentReader.ReadStore(text, _limits.Scalars, _limits.Items).IsStore) return Refuse(GesStoreException.ImportKind, $"'{path}' is a store file, not a state document.");
            var document = AddFile(file.Root, path, text, syntax.Broken);
            if (ReportDocument(document, syntax) && !Goes(syntax)) return false;
            if (syntax.Schema != GesDocumentSchemaSyntax.Type) return Refuse(GesStoreException.ImportKind, $"'{path}' names no state type in a :Schema header.");
            if (syntax.SchemaName != owner.Type.StateName)
                return Refuse(GesStoreException.ImportType, $"'{path}' is a :{syntax.SchemaName} document, not a :{owner.Type.StateName} state.");
            Add(new Pending(owner, file, item, document, syntax.Root!));
            return true;

            bool Refuse(string code, string message)
            {
                Report(file, item.PathOffset, code, message);
                return false;
            }
        }

        private string? Imported(SourceFile file, GesStoreItem item)
        {
            if (Combine(file.Path, item.Path) is { } path) return path;
            Report(file, item.PathOffset, GesStoreException.ImportOutsideRoot, $"The import path '{item.Path}' steps above the root.");
            return null;
        }

        // Step 2: every key fits its type's id form and every id occurs once within its type.
        private void CheckIds()
        {
            var modules = new HashSet<(SourceFile, int)>();
            foreach (var pending in _pending)
            {
                var type = pending.Owner.Type;
                var name = pending.Item.Name!;
                if (pending.Item.Module.Length > 0 && !PlainText(type))
                {
                    if (modules.Add((pending.KeyFile, name.ModuleOffset)))
                        Report(pending.KeyFile, name.ModuleOffset, GesStoreException.UnexpectedModule, $"@{type.Name} has no Text ids of its own; its entries are not grouped in modules.");
                    pending.Owner.IsIncomplete = true;
                    continue;
                }

                if (Identity(pending, type, name) is { } problem)
                {
                    // The key of an entry that could not be read may go on behind its colon.
                    if (pending.Value.Kind != GesDocumentNodeKind.Error) Report(pending.KeyFile, pending.Item.KeyOffset, GesStoreException.InvalidId, problem);
                    if (PlainText(type) && pending.Item.Name!.Part is null) (pending.Owner.Rejected ??= new HashSet<string>(StringComparer.Ordinal)).Add(pending.Id);
                    else pending.Owner.IsIncomplete = true;
                    continue;
                }

                if (pending.Owner.Ids.TryGetValue(pending.Id, out var first))
                {
                    var location = pending.KeyFile.At(pending.Item.KeyOffset);
                    _diagnostics.Add((pending.KeyFile, pending.Item.KeyOffset, new GesStoreDiagnostic(GesStoreException.DuplicateId,
                        $"The id '{pending.Id}' is already declared at {first.KeyFile.At(first.Item.KeyOffset)}.", location, "", first.KeyFile.At(first.Item.KeyOffset), null)));
                    continue;
                }

                pending.Owner.Ids.Add(pending.Id, pending);
                pending.Kept = true;
            }
        }

        // Reads an entry's key by its type's id form and sets the entry's id and identity; returns the problem of a key that does
        // not fit it.
        private static string? Identity(Pending pending, GesHandleType type, GesStoreKey name)
        {
            if (type.Root is not { } root)
            {
                if (name.Part is not null) return $"@{type.Name} has no part; '{name.Id}/{name.Part}' is no id of it.";
                if (PlainText(type))
                {
                    var length = Encoding.UTF8.GetByteCount(pending.Id);
                    if (length > type.Id!.Value.MaxLength) return $"The id '{pending.Id}' is longer than {type.Id.Value.MaxLength} bytes.";
                    pending.Identity = GesHandle.Create(type.Name, GesValue.GesText(pending.Id));
                    return null;
                }

                var (id, idProblem) = Key(name.Id, name.IdQuoted, type.Id!.Value, "id");
                if (idProblem is not null) return idProblem;
                pending.Identity = GesHandle.Create(type.Name, id);
                pending.Id = EntryId(pending.Identity);
                return null;
            }

            var (rootId, rootProblem) = Key(name.Id, name.IdQuoted, root.Id!.Value, "root id");
            if (rootProblem is not null) return rootProblem;
            if (type.Part.HasValue != (name.Part is not null))
                return type.Part is null ? $"@{type.Name} has no part; '{name.Id}/{name.Part}' is no id of it." : $"@{type.Name} needs a part after '{name.Id}/'.";
            var part = default(GesValue);
            if (type.Part is { } form)
            {
                var (partValue, partProblem) = Key(name.Part!, name.PartQuoted, form, "part");
                if (partProblem is not null) return partProblem;
                part = partValue;
            }

            pending.Root = GesHandle.Create(root.Name, rootId);
            pending.Part = part;
            pending.Identity = type.IsKeyed ? GesHandle.CreateKeyed(type.Name, pending.Root, part) : GesHandle.CreateAttached(type.Name, pending.Root, part);
            pending.Id = EntryId(pending.Identity);
            return null;
        }

        // One segment of a key in an id form: a Text no longer than its max, or an unquoted integer in its range.
        private static (GesValue Value, string? Problem) Key(string text, bool quoted, GesHandleKey form, string what)
        {
            if (form.Form is { } values)
            {
                if (values.Accepts(text)) return (GesValue.GesText(text), null);
                return (default, values.Spelling(text) is { } spelling ? $"The {what} '{text}' is written '{spelling}'." : $"The {what} '{text}' is no value of the id.");
            }

            if (form.IsText)
            {
                return Encoding.UTF8.GetByteCount(text) > form.MaxLength
                    ? (default, $"The {what} '{text}' is longer than {form.MaxLength} bytes.")
                    : (GesValue.GesText(text), null);
            }

            if (quoted || !GesHandleLiteral.ReadsAsInteger(text.AsSpan())
                || !long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
                return (default, $"The {what} '{text}' is no integer.");
            if (integer < form.Minimum || integer > form.Maximum)
                return (default, $"The {what} {text} lies outside {form.Minimum}...{form.Maximum}.");
            return (GesValue.GesInteger(integer), null);
        }

        // Step 3: references resolve, pinned entries are checked before the entries that pin them, every state is checked.
        private void CheckEntries()
        {
            foreach (var reading in _reading.Values)
            {
                var sorted = new string[reading.Ids.Count];
                reading.Ids.Keys.CopyTo(sorted, 0);
                Array.Sort(sorted, GesText.ScalarComparer);
                reading.SortedIds = sorted;
            }

            foreach (var pending in _pending)
            {
                if (!pending.Kept) continue;
                CheckRoot(pending);
                Collect(pending, pending.Value, pending.Owner.StateTypes);
            }

            var chain = new List<Pending>();
            foreach (var pending in _pending)
                if (pending.Kept) Visit(pending, chain);
            // A host snapshot may hold names that a later change of the other entry left without meaning.
            if (_missingRoots) return;
            foreach (var pending in _pending) CheckNames(pending);
        }

        // Step 4: what an entry names in the states of other entries fits them (specs/Schemas.md#names-in-another-entry,
        // #restricted-handles). It runs after every entry, so entries may name each other in a circle, and every misfit is an error.
        private void CheckNames(Pending pending)
        {
            if (pending.Names is null) return;
            foreach (var (error, entry) in pending.Names.CheckEntries(pending.ValueFile.Lines!, Named)) ReportException(pending.ValueFile, error, entry);
        }

        // The entry a handle names; null when the entry is missing, failed its check or has no store here, and
        // for a network cache that holds only a part of it.
        private GesSchemaNamedEntry? Named(string text)
        {
            if (!GesHandle.TryRead(text, out var handle)) return null;
            GesStoreEntry? entry = null;
            if (_reading.TryGetValue(handle!.TypeName, out var reading))
            {
                if (IdOf(reading.Type, handle) is { } id && reading.Ids.TryGetValue(id, out var pending)) entry = pending.Entry;
            }
            else if (_dependencies.TryGetValue(handle.TypeName, out var store) && (store.View is null || store.View == store.Type.Resolved.State))
                entry = IdOf(store.Type, handle) is { } id ? store[id] : null;
            return entry is null ? null : new GesSchemaNamedEntry(entry.Handle.WithView(default, "").ToString(), entry.Value, entry.Origin.Line is null ? null : entry.Origin);
        }

        // The root of an entry of a type with a root is an entry of the root type's store when that store is read here or known as
        // a dependency, unless a host snapshot is loaded.
        private void CheckRoot(Pending pending)
        {
            if (_missingRoots || pending.Root is not { } root) return;
            var rootType = pending.Owner.Type.Root!;
            bool found;
            if (_reading.TryGetValue(rootType.Name, out var reading)) found = IdOf(rootType, root) is { } id && (reading.Ids.ContainsKey(id) || _all && reading.MayHold(id)) || _all && reading.IsIncomplete;
            else if (_dependencies.TryGetValue(rootType.Name, out var store)) found = store.Contains(root);
            else return;
            if (found) return;
            pending.Broken = true;
            Report(pending.KeyFile, pending.Item.KeyOffset, GesStoreException.UnknownReference, $"The root {root} of '{pending.Id}' names no entry.");
        }

        // Records the links of a value and reports the references that name nothing. `types` are the schema types the value
        // may have; their handle types name the store of a short reference (specs/Documents.md#references).
        private void Collect(Pending pending, GesDocumentNode node, List<GesResolvedType> types)
        {
            if (node.Kind == GesDocumentNodeKind.Block)
            {
                // A block's parts have the types of the fields they fill in the block-form schemas its head names.
                if (node.Positional is { } positional) Collect(pending, positional, GesSchemaBlocks.PartTypes(types, node.Name, GesSchemaBlockPart.Value, ""));
                for (var index = 0; index < node.Children.Length; index++)
                    if (MayRefer(node.Children[index])) Collect(pending, node.Children[index], GesSchemaBlocks.PartTypes(types, node.Name, GesSchemaBlockPart.None, node.Labels[index]));
                if (node.Body is { } body) Collect(pending, body, GesSchemaBlocks.PartTypes(types, node.Name, GesSchemaBlockPart.Body, ""));
                return;
            }

            if (node.Kind == GesDocumentNodeKind.Reference && !node.Pinned && TakesTypeName(types)) pending.TypeNames.Add(node);
            else if (node.Kind == GesDocumentNodeKind.Reference) Resolve(pending, node, -1, node.Name, node.Start, node.Pinned, HandleTypes(types, false));
            else if (node.Kind == GesDocumentNodeKind.Handle) ResolveHandle(pending, node, -1, node.Name, node.Start, node.Pinned);
            var record = types.Count > 0 && node.Kind == GesDocumentNodeKind.Form && node.Name == "record" ? GesLiteralForms.Positions("record", node.Labels) : null;
            for (var index = 0; index < node.Children.Length; index++)
            {
                if (node.Kind == GesDocumentNodeKind.Map && node.IsHandleKey(index))
                {
                    var label = node.Labels[index];
                    var offset = node.KeyOffsets.Length > index ? node.KeyOffsets[index] : node.Start;
                    if (node.IsReferenceKey(index)) Resolve(pending, node, index, label.Substring(1), offset, false, HandleTypes(types, true));
                    else ResolveHandle(pending, node, index, label, offset, false);
                }

                if (MayRefer(node.Children[index])) Collect(pending, node.Children[index], ChildTypes(node, index, types, record));
            }
        }

        // Whether a value is a reference or handle or has parts that may be one, so that its types are worth finding.
        private static bool MayRefer(GesDocumentNode node)
            => node.Children.Length > 0 || node.Kind is GesDocumentNodeKind.Reference or GesDocumentNodeKind.Handle or GesDocumentNodeKind.Block;

        // The schema types a child of a value may have: a field of a record, the value of a handle Map, a List element, the
        // fields of a record form. A form that builds another value and a Map without declared values give none.
        private static List<GesResolvedType> ChildTypes(GesDocumentNode node, int index, List<GesResolvedType> types, int[]? record)
        {
            var result = new List<GesResolvedType>();
            foreach (var type in types)
            {
                switch (node.Kind)
                {
                    case GesDocumentNodeKind.Map when type.Kind == GesSchemaTypeKind.Reference:
                        var label = node.Labels[index];
                        if (GesSchemaRules.Field(type.Reference!.Fields, label) is { } field) result.AddRange(field.Alternatives);
                        break;
                    case GesDocumentNodeKind.Map when type is { Kind: GesSchemaTypeKind.Map, Handle: not null, Element: { } values } && node.IsHandleKey(index):
                        result.AddRange(values);
                        break;
                    case GesDocumentNodeKind.List when type is { Kind: GesSchemaTypeKind.List, Element: { } elements }:
                        result.AddRange(elements);
                        break;
                    // The details of a failure have the schema its alternative names.
                    case GesDocumentNodeKind.Form when node.Name == "failure" && type is { Kind: GesSchemaTypeKind.Failure, Details: { } details }:
                        result.AddRange(details);
                        break;
                    case GesDocumentNodeKind.Form when record is not null && record[index] == 1 && type.Kind == GesSchemaTypeKind.Reference:
                        result.Add(type);
                        break;
                }
            }

            return result;
        }

        // Whether `@Name` names a type there: a `:Type` value fits and no handle does.
        private static bool TakesTypeName(List<GesResolvedType> types)
        {
            var type = false;
            foreach (var candidate in types)
            {
                if (candidate.Kind == GesSchemaTypeKind.Handle) return false;
                type |= candidate.Kind == GesSchemaTypeKind.Type;
            }

            return type;
        }

        // The distinct handle types of a value's or, for `key`, a Map key's schema types.
        private static List<string> HandleTypes(List<GesResolvedType> types, bool key)
        {
            var names = new List<string>();
            foreach (var type in types)
            {
                var handle = key ? type.Kind == GesSchemaTypeKind.Map ? type.Handle : null : type.Kind == GesSchemaTypeKind.Handle ? type.Handle : null;
                if (handle is not null && !names.Contains(handle.Name)) names.Add(handle.Name);
            }

            return names;
        }

        // A short reference names an entry of the handle type its schema type declares, or of the referring entry's own type
        // when none is declared. Within the own type a name without `.` names the entry of the referring module first.
        private void Resolve(Pending pending, GesDocumentNode node, int keyIndex, string name, int offset, bool pinned, List<string> types)
        {
            if (types.Count > 1)
            {
                types.Sort(GesText.ScalarComparer);
                Fail(pending, node, keyIndex, offset, GesStoreException.AmbiguousReference, $"@{name} may name an entry of @{string.Join(", @", types)}; write the complete handle.");
                return;
            }

            var owner = pending.Owner;
            var typeName = types.Count == 1 ? types[0] : owner.Type.Name;
            // A document read alone names entries of its own type's store like those of any other type.
            if (typeName != owner.Type.Name || pending.Alone)
            {
                ResolveOther(pending, node, keyIndex, name, offset, pinned, typeName);
                return;
            }

            Pending? target;
            if (name.IndexOf('.') >= 0 || pending.Item.Module.Length == 0)
            {
                owner.Ids.TryGetValue(name, out target);
            }
            else
            {
                owner.Ids.TryGetValue(pending.Item.Module + "." + name, out var inModule);
                owner.Ids.TryGetValue(name, out var atRoot);
                if (inModule is not null && atRoot is not null)
                {
                    Fail(pending, node, keyIndex, offset, GesStoreException.AmbiguousReference, $"@{name} names both {inModule.Id} and the root entry {atRoot.Id}.");
                    return;
                }

                target = inModule ?? atRoot;
            }

            if (target is null)
            {
                FailUnknown(pending, node, keyIndex, offset, "@" + name, name, pending.Item.Module, owner, null);
                return;
            }

            if (pinned && !Hashed(owner.Type))
            {
                Fail(pending, node, keyIndex, offset, GesStoreException.InvalidPin, $"@{owner.Type.Name} has no content hash to pin @{name} to.");
                return;
            }

            pending.Links.Add(new Link(node, keyIndex, offset, pinned, target, null));
        }

        // A short reference to another type names its complete id in that type's store, read here or known as a dependency.
        private void ResolveOther(Pending pending, GesDocumentNode node, int keyIndex, string name, int offset, bool pinned, string typeName)
        {
            GesHandleType type;
            Pending? own = null;
            GesStoreEntry? other = null;
            if (_reading.TryGetValue(typeName, out var reading))
            {
                type = reading.Type;
                if (!reading.Ids.TryGetValue(name, out own))
                {
                    FailUnknown(pending, node, keyIndex, offset, "@" + name, name, "", reading, null);
                    return;
                }
            }
            else if (_dependencies.TryGetValue(typeName, out var store))
            {
                type = store.Type;
                other = store[name];
                if (other is null)
                {
                    FailUnknown(pending, node, keyIndex, offset, "@" + name, name, "", null, store);
                    return;
                }
            }
            else
            {
                Fail(pending, node, keyIndex, offset, GesStoreException.UnknownReference, $"No store of @{typeName} is known to resolve @{name}.");
                return;
            }

            if (pinned && !Hashed(type))
            {
                Fail(pending, node, keyIndex, offset, GesStoreException.InvalidPin, $"@{typeName} has no content hash to pin @{name} to.");
                return;
            }

            pending.Links.Add(new Link(node, keyIndex, offset, pinned, own, other));
        }

        // A complete handle names an entry of its type's store when the store is read here or known as a dependency. An
        // unpinned handle may name a missing entry, as a handle whose entry a transaction removed does; a pinned one may not.
        private void ResolveHandle(Pending pending, GesDocumentNode node, int keyIndex, string text, int offset, bool pinned)
        {
            if (!GesHandle.TryRead(text, out var handle))
            {
                if (pinned) Fail(pending, node, keyIndex, offset, GesStoreException.InvalidPin, $"{text} names no store entry to pin to.");
                return;
            }

            if (_reading.TryGetValue(handle!.TypeName, out var reading))
            {
                var id = IdOf(reading.Type, handle);
                if (id is null || !reading.Ids.TryGetValue(id, out var target))
                {
                    if (pinned || id is null) FailUnknown(pending, node, keyIndex, offset, text, id ?? "", "", reading, null);
                    return;
                }

                if (pinned && !Hashed(reading.Type))
                {
                    Fail(pending, node, keyIndex, offset, GesStoreException.InvalidPin, $"@{reading.Type.Name} has no content hash to pin {text} to.");
                    return;
                }

                if (pinned) pending.Links.Add(new Link(node, keyIndex, offset, true, target, null));
                return;
            }

            if (!_dependencies.TryGetValue(handle.TypeName, out var store))
            {
                if (pinned) Fail(pending, node, keyIndex, offset, GesStoreException.InvalidPin, $"No store of @{handle.TypeName} is known to pin {text} to.");
                return;
            }

            var known = IdOf(store.Type, handle);
            if ((known is null ? null : store[known]) is not { } entry)
            {
                if (!pinned && known is not null) return;
                FailUnknown(pending, node, keyIndex, offset, text, known ?? "", "", null, store);
                return;
            }

            if (pinned && !Hashed(store.Type))
            {
                Fail(pending, node, keyIndex, offset, GesStoreException.InvalidPin, $"@{handle.TypeName} has no content hash to pin {text} to.");
                return;
            }

            if (pinned) pending.Links.Add(new Link(node, keyIndex, offset, true, null, entry));
        }

        // Checks an entry after the entries it pins. A chain of pins can be as long as the store, so the entries on it stand in
        // `chain`, not on the native stack; an entry goes on with the link it stopped at once that link's target is checked.
        private void Visit(Pending first, List<Pending> chain)
        {
            if (first.State != 0) return;
            if (first.Links.Count == 0)
            {
                first.State = Holds(first) ? 2 : 3;
                return;
            }

            first.State = 1;
            chain.Add(first);
            while (chain.Count > 0)
            {
                var pending = chain[chain.Count - 1];
                if (Unchecked(pending) is { } next)
                {
                    next.State = 1;
                    chain.Add(next);
                    continue;
                }

                chain.RemoveAt(chain.Count - 1);
                pending.State = Holds(pending) ? 2 : 3;
            }
        }

        // Checks an entry; one with an error is checked as far as it was read where all errors are asked for.
        private bool Holds(Pending pending)
        {
            if (!_all) return !pending.Broken && Check(pending);
            if (pending.Value.Kind == GesDocumentNodeKind.Error) return false;
            var found = _diagnostics.Count;
            CheckAll(pending);
            return _diagnostics.Count == found && !pending.Broken && !pending.Value.HoldsErrors(pending.ValueFile.Broken) && Check(pending);
        }

        // The next entry on a pin chain: the first pinned one that is not checked yet. An entry that pins itself through the chain or
        // pins a failed entry is broken, and its other links are not looked at.
        private Pending? Unchecked(Pending pending)
        {
            var links = pending.Links;
            for (; pending.NextLink < links.Count; pending.NextLink++)
            {
                var link = links[pending.NextLink];
                if (!link.Pinned || link.Own is not { } target || target.State == 2) continue;
                if (target.State == 0) return target;
                if (target.State == 1)
                    Report(pending.ValueFile, link.Offset, GesStoreException.DependencyCycle, $"Pinning @{target.Owner.Type.Name}:{target.Id} closes a cycle of pinned references.");
                pending.Broken = true;
                return null;
            }

            return null;
        }

        // The value with handles in place of its links, and error nodes in place of those that name nothing. `broken` takes the copies of
        // the containers it holds.
        private GesDocumentNode Linked(Pending pending, HashSet<GesDocumentNode>? broken)
        {
            var links = new Replacements { Unknown = pending.Unknown, Broken = broken };
            foreach (var link in pending.Links)
            {
                if (link is { Pinned: true, Own: { Entry: null } })
                {
                    (links.Unknown ??= []).Add((link.Node, link.KeyIndex));
                    continue;
                }

                var handle = link.Other is { } other
                    ? link.Pinned ? other.Handle : other.Handle.WithoutVersion()
                    : link.Pinned ? link.Own!.Entry!.Handle : link.Own!.Identity!;
                if (link.KeyIndex < 0) links.Values[link.Node] = handle.ToString();
                else links.Keys[(link.Node, link.KeyIndex)] = handle.ToString();
            }

            foreach (var reference in pending.TypeNames)
            {
                var name = GesDocumentNode.BareName(GesDocumentNameForm.Type, "@" + reference.Name, [],
                    new GesDocumentDiagnostic(GesSchemaDocumentCheck.FieldType, reference.Start, reference.Start + 1));
                name.Start = reference.Start;
                links.Names[reference] = name;
            }

            return links.Values.Count + links.Keys.Count + links.Names.Count == 0 && links.Unknown is null ? pending.Value : Replace(pending.Value, links);
        }

        // What takes the place of the links in a value: the handles of references and of Map keys, and the names of types.
        private sealed class Replacements
        {
            internal Dictionary<GesDocumentNode, string> Values { get; } = new();

            internal Dictionary<(GesDocumentNode, int), string> Keys { get; } = new();

            internal Dictionary<GesDocumentNode, GesDocumentNode> Names { get; } = new();

            internal HashSet<(GesDocumentNode Node, int KeyIndex)>? Unknown { get; set; }

            internal HashSet<GesDocumentNode>? Broken { get; init; }
        }

        // Reports all errors of an entry's value, as far as it was read and its references name entries.
        private void CheckAll(Pending pending)
        {
            var file = pending.ValueFile;
            var lines = file.Lines!;
            var broken = new HashSet<GesDocumentNode>(file.Broken ?? []);
            var root = Linked(pending, broken);
            var unknown = new HashSet<GesDocumentNode>();
            if (pending.Owner.Type.IsInternal) ReportNames(root);
            var forms = GesDocumentReading.Errors(lines, root, unknown);
            foreach (var error in forms) ReportDocument(file, error);
            if (pending.Owner.Type.IsInternal || forms is [.., { LimitName: not null }]) return;
            var errors = GesSchemaDocumentCheck.Errors(lines, root, pending.Owner.Type.Resolved.State!, null, unknown, broken, out var names, pending.Value.Start, _facts);
            for (var index = 0; index < errors.Length && index <= GesDocumentValidation.MaximumDiagnostics; index++)
                ReportException(file, GesSchemaDocumentCheck.Error(lines, errors[index].Code, errors[index].Offset, errors[index].Path, errors[index].Detail));
            file.Uncounted += Math.Max(0, errors.Length - GesDocumentValidation.MaximumDiagnostics - 1);
            pending.Names = names;

            void ReportNames(GesDocumentNode node)
            {
                if (node is { Kind: GesDocumentNodeKind.Name or GesDocumentNodeKind.Block, Pending: { } error }) ReportDocument(file, error);
                else foreach (var child in node.Children) ReportNames(child);
            }
        }

        // Replaces the links by handles, builds the state and checks it against the state schema.
        private bool Check(Pending pending)
        {
            var type = pending.Owner.Type;
            var root = Linked(pending, null);
            var lines = pending.ValueFile.Lines!;
            if (type.IsInternal) return CheckInternal(pending, lines, root);
            var declaration = type.Resolved.State!;
            try
            {
                // Bare names have their values once the check gave them (specs/Documents.md#type-directed-names).
                var hasNames = GesDocumentNode.FirstName(root) is not null;
                GesValue value = default;
                if (hasNames) GesDocumentReading.Validate(lines, root);
                else value = GesDocumentReading.Entries(lines, root, type.StateName);
                if (GesSchemaDocumentCheck.Failing(lines, root, declaration, null, out var chosen, out var names, pending.Value.Start, _facts) is { } failure)
                {
                    ReportException(pending.ValueFile, failure);
                    return false;
                }

                if (hasNames) value = GesDocumentReading.Entries(lines, root, type.StateName);
                var state = GesSchemaValues.NormalizeState(declaration, GesSchemaValues.DocumentShapes(declaration, value, chosen), type.Declarations, chosen);
                pending.Names = names;
                if (pending.Alone)
                {
                    pending.AloneState = state;
                    return true;
                }

                var handle = pending.Identity!;
                if (Hashed(type))
                {
                    var bytes = new byte[GesHash32.Length];
                    GesSchemaValues.ContentHash(type, state).CopyTo(bytes);
                    handle = handle.WithVersion(GesValue.GesBytes(bytes));
                }

                pending.Entry = new GesStoreEntry(pending.Id, handle, state, pending.KeyFile.At(pending.Item.KeyOffset));
                return true;
            }
            catch (GesDocumentException exception)
            {
                ReportException(pending.ValueFile, exception);
                return false;
            }
            catch (GesWireException exception)
            {
                var location = pending.ValueFile.At(pending.Value.Start);
                _diagnostics.Add((pending.ValueFile, pending.Value.Start, new GesStoreDiagnostic(exception.Code, exception.Message, location, exception.Path, null, null)));
                return false;
            }
        }

        // An internal entry: its record constructor builds the state from the written fields.
        private bool CheckInternal(Pending pending, GesDocumentLines lines, GesDocumentNode root)
        {
            // An internal type has no schema, which alone gives bare names a meaning; each keeps its plain reading error.
            if (GesDocumentNode.FirstName(root) is { Pending: { } error })
            {
                ReportDocument(pending.ValueFile, error);
                return false;
            }

            GesValue written;
            try
            {
                written = GesDocumentReading.Entries(lines, root, null);
            }
            catch (GesDocumentException exception)
            {
                ReportException(pending.ValueFile, exception);
                return false;
            }

            // Only the host reads internal types, and it always passes its builder.
            if (!_states!.Build(pending.Owner.Type, written, out var state, out var field, out var code, out var message))
            {
                var offset = pending.Value.Start;
                var index = field is null ? -1 : Array.IndexOf(pending.Value.Labels, field);
                if (index >= 0 && index < pending.Value.KeyOffsets.Length) offset = pending.Value.KeyOffsets[index];
                _diagnostics.Add((pending.ValueFile, offset, new GesStoreDiagnostic(code, message, pending.ValueFile.At(offset), field ?? "", null, null)));
                return false;
            }

            pending.Entry = new GesStoreEntry(pending.Id, pending.Identity!, state.WithoutFailures(), pending.KeyFile.At(pending.Item.KeyOffset));
            return true;
        }

        private static GesDocumentNode Replace(GesDocumentNode node, Replacements links)
        {
            if (links.Names.TryGetValue(node, out var name)) return name;
            if (links.Unknown?.Contains((node, -1)) == true) return GesDocumentNode.Error(node.Start);
            if (links.Values.TryGetValue(node, out var text))
            {
                var handle = GesDocumentNode.Handle(text);
                handle.Start = node.Start;
                return handle;
            }

            if (node.Kind == GesDocumentNodeKind.Block)
            {
                var positional = node.Positional is { } written ? Replace(written, links) : null;
                var parts = Array.ConvertAll(node.Children, child => Replace(child, links));
                var body = node.Body is { } list ? Replace(list, links) : null;
                var same = positional == node.Positional && body == node.Body;
                for (var index = 0; same && index < parts.Length; index++) same = ReferenceEquals(parts[index], node.Children[index]);
                return same ? node : Copied(node, node.WithParts(positional, parts, body), links);
            }

            if (node.Children.Length == 0) return node;
            string[]? labels = null;
            GesDocumentNode[]? children = null;
            HashSet<int>? unknown = null;
            for (var index = 0; index < node.Children.Length; index++)
            {
                if (links.Keys.TryGetValue((node, index), out var key))
                {
                    labels ??= (string[])node.Labels.Clone();
                    labels[index] = key;
                }
                else if (links.Unknown?.Contains((node, index)) == true)
                {
                    (unknown ??= []).Add(index);
                }

                var child = Replace(node.Children[index], links);
                if (ReferenceEquals(child, node.Children[index])) continue;
                children ??= (GesDocumentNode[])node.Children.Clone();
                children[index] = child;
            }

            if (labels is null && children is null && unknown is null) return node;
            var copy = Copied(node, node.With(labels ?? node.Labels, children ?? node.Children), links);
            if (unknown is null) return copy;
            // Nobody knows the entry of a key that names nothing.
            copy = copy.Without(unknown);
            links.Broken?.Add(copy);
            return copy;
        }

        private static GesDocumentNode Copied(GesDocumentNode node, GesDocumentNode copy, Replacements links)
        {
            if (links.Broken?.Contains(node) == true) links.Broken.Add(copy);
            return copy;
        }

        // An unknown reference; `Sorted` searches its suggestion once the errors stand in their order.
        private void FailUnknown(Pending pending, GesDocumentNode node, int keyIndex, int offset, string written, string id, string module, TypeReading? reading, GesStore? store)
        {
            if (_all && reading is not null && (reading.MayHold(id) || module.Length > 0 && reading.MayHold(module + "." + id)))
            {
                // An error may hide the entry it names.
                pending.Broken = true;
                (pending.Unknown ??= []).Add((node, keyIndex));
                return;
            }

            _unknown.Add(_diagnostics.Count, new UnknownReference(written, id, module, reading, store));
            Fail(pending, node, keyIndex, offset, GesStoreException.UnknownReference, $"{written} names no entry.");
        }

        // The error of an unknown reference with the suggestion of specs/Documents.md#references, or as it is without a close id.
        private static GesStoreDiagnostic Suggested(GesStoreDiagnostic diagnostic, UnknownReference unknown)
        {
            var id = unknown.Id;
            var ids = unknown.Reading?.SortedIds ?? Array.ConvertAll(unknown.Store!._entries, entry => entry.Id);
            if (Suggest(id, id.IndexOf('.') < 0 && unknown.Module.Length > 0 ? unknown.Module + "." + id : null, ids) is not { } suggestion) return diagnostic;
            var message = $"{diagnostic.Message} Did you mean {Written(unknown.Written, suggestion)}?";
            return new GesStoreDiagnostic(diagnostic.Code, message, diagnostic.Location, diagnostic.FieldPath, diagnostic.Other, suggestion);
        }

        // A suggested id in the form of the written reference: with the type when it named one.
        private static string Written(string written, string id)
        {
            var colon = written.IndexOf(':');
            return colon < 0 ? "@" + id : written.Substring(0, colon + 1) + id;
        }

        // A search passes all ids, so neither loop allocates and a distance stops where it cannot win any more.
        private static string? Suggest(string id, string? qualified, string[] ids)
        {
            var last = id.AsSpan(id.LastIndexOf('.') + 1);
            foreach (var candidate in ids)
                if (last.SequenceEqual(candidate.AsSpan(candidate.LastIndexOf('.') + 1))) return candidate;
            string? best = null;
            var bestDistance = GesNameDistance.Limit;
            foreach (var candidate in ids)
            {
                var distance = GesNameDistance.Distance(id, candidate, bestDistance);
                if (qualified is not null) distance = Math.Min(distance, GesNameDistance.Distance(qualified, candidate, bestDistance));
                if (distance >= bestDistance) continue;
                best = candidate;
                bestDistance = distance;
            }

            return best;
        }

        private void Fail(Pending pending, GesDocumentNode node, int keyIndex, int offset, string code, string message)
        {
            pending.Broken = true;
            if (_all) (pending.Unknown ??= []).Add((node, keyIndex));
            Report(pending.ValueFile, offset, code, message);
        }

        private SourceFile AddFile(string root, string path, string? text, HashSet<GesDocumentNode>? broken = null)
        {
            var file = new SourceFile(_files.Count, root, path, text) { Broken = broken };
            _files.Add(file);
            return file;
        }

        private void Report(SourceFile file, int offset, string code, string message)
            => _diagnostics.Add((file, offset, new GesStoreDiagnostic(code, message, file.At(offset), "", null, null)));

        // Reports the reading errors of a document: the first, or all where they are asked for. False without one.
        private bool ReportDocument(SourceFile file, GesDocumentSyntax syntax)
        {
            if (syntax.Diagnostic is not { } diagnostic) return false;
            if (_all) foreach (var error in syntax.Diagnostics) ReportDocument(file, error);
            else ReportDocument(file, diagnostic);
            return true;
        }

        private void ReportDocument(SourceFile file, GesDocumentDiagnostic diagnostic)
        {
            var (line, column) = file.Lines!.Location(diagnostic.Start);
            int? limit = diagnostic.LimitName is null ? null : diagnostic.LimitValue;
            var exception = new GesDocumentException(diagnostic.Code, line, column, diagnostic.LimitName, limit);
            _diagnostics.Add((file, diagnostic.Start, new GesStoreDiagnostic(diagnostic.Code, exception.Message, file.At(diagnostic.Start), "", null, null)));
        }

        // A document error, which carries its line and column; it sorts by them within its file.
        private void ReportException(SourceFile file, GesDocumentException exception, GesSourceLocation? other = null)
        {
            var location = new GesSourceLocation(file.Path, exception.Line, exception.Column, ModuleName: file.Root);
            _diagnostics.Add((file, -1, new GesStoreDiagnostic(exception.Code, exception.Message, location, exception.Path, other, null)));
        }

        // The errors in the order they are reported, by file and position whatever order they were found in; the first unknown
        // references of that order get their suggestions.
        private GesStoreDiagnostic[] Sorted()
        {
            var sorted = _diagnostics.ToArray();
            var order = new int[sorted.Length];
            for (var index = 0; index < order.Length; index++) order[index] = index;
            Array.Sort(order, (left, right) =>
            {
                var a = sorted[left];
                var b = sorted[right];
                var compared = a.File.Index.CompareTo(b.File.Index);
                if (compared != 0) return compared;
                compared = (a.Diagnostic.Location.Line ?? 0).CompareTo(b.Diagnostic.Location.Line ?? 0);
                if (compared != 0) return compared;
                compared = (a.Diagnostic.Location.Column ?? 0).CompareTo(b.Diagnostic.Location.Column ?? 0);
                return compared != 0 ? compared : left.CompareTo(right);
            });
            var result = new List<GesStoreDiagnostic>(Math.Min(sorted.Length, 256));
            var searches = 0;
            for (var index = 0; index < order.Length;)
            {
                // The errors of one file, of which the first ones are reported one by one.
                var file = sorted[order[index]].File;
                var end = index;
                while (end < order.Length && sorted[order[end]].File == file) end++;
                var shown = Math.Min(end, index + GesDocumentValidation.MaximumDiagnostics);
                for (; index < shown; index++)
                {
                    var diagnostic = sorted[order[index]].Diagnostic;
                    if (searches < MaximumSuggestionSearches && _unknown.TryGetValue(order[index], out var unknown))
                    {
                        diagnostic = Suggested(diagnostic, unknown);
                        searches++;
                    }

                    result.Add(diagnostic);
                }

                if (end == shown) continue;
                result.Add(new GesStoreDiagnostic(GesDocumentValidation.MoreErrors, GesDocumentValidation.More(end - shown + file.Uncounted), sorted[order[shown]].Diagnostic.Location, "", null, null));
                index = end;
            }

            return result.ToArray();
        }
    }

    // A root-relative import path (specs/Documents.md#import-paths), or null when it steps above the root.
    internal static string? Combine(string from, string path)
    {
        var segments = new List<string>();
        if (!path.StartsWith("/", StringComparison.Ordinal))
        {
            var directory = from.LastIndexOf('/');
            if (directory > 0) segments.AddRange(from.Substring(0, directory).Split('/'));
        }

        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment == ".") continue;
            if (segment != "..")
            {
                segments.Add(segment);
                continue;
            }

            if (segments.Count == 0) return null;
            segments.RemoveAt(segments.Count - 1);
        }

        return string.Join("/", segments);
    }
}

// Builds the state Record of an internal entry from its written fields with the record constructor of a loaded Program, which
// fills omitted fields with their defaults and recomputes computed ones (specs/Documents.md#reading-a-store).
internal abstract class GesInternalStates
{
    // Returns false with the failing field (null for the entry as a whole), a stable code and a message.
    internal abstract bool Build(GesHandleType type, GesValue written, out GesValue state, out string? field, out string code, out string message);
}
