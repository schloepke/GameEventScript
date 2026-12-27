// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace GameEventScript.Generator;

// The C# type of a model store (specs/Schemas.md#model-stores): a sealed class that reads a GesStore of its handle type,
// converts every entry's state to the model once and keeps the untyped store's order, so that lookups search the typed
// entries by ordinal id like GesStore does. It is the resolver of its type by delegating to the untyped store.
internal static partial class GesCSharpModelEmitter
{
    // `set` is the expression of the schema set that declares the handle type; `qualifier` qualifies model types.
    internal static void Store(GesSchemaPlanner.Code code, GesModelStore store, string access, string qualifier, string set, string given)
    {
        var handle = store.Handle;
        var name = store.Name;
        var state = qualifier + handle.State;
        var handleType = (handle.Space ?? qualifier) + GesModelPlanner.HandleName(handle.Name);
        var dependencies = store.Dependencies.ConvertAll(dependency => (Name: dependency, Parameter: Parameter(dependency), Type: qualifier + dependency + "Store"));
        // The stores of a state that reaches an open schema read with a set that a caller gives, whose handle type they take.
        var schemas = store.Open ? ", GesSchemaSet? schemas = null" : "";
        var type = store.Open ? "__HandleType(schemas)" : "__HandleType";
        var used = store.Open ? ", schemas" : "";
        var parameters = string.Concat(dependencies.ConvertAll(dependency => $", {dependency.Type}? {dependency.Parameter} = null")) + schemas;
        var passed = dependencies.Count == 0 ? "null" : "__Dependencies(" + string.Join(", ", dependencies.ConvertAll(dependency => dependency.Parameter)) + ")";
        code.Line($"/// <summary>The store of <c>@{handle.Name}</c>: the entries of <c>:{handle.State}</c> read from GES store documents, sorted by id in");
        code.Line("/// Unicode scalar order. It is the handle resolver of its type: register it with a host for the type of <see cref=\"Store\"/>.</summary>");
        code.Line($"{access} sealed class {name} : IGesHandleResolver");
        code.Open("{");
        code.Line("private readonly Entry[] _entries;");
        code.Line($"private readonly {handleType}[] _index;");
        foreach (var projection in store.Projections) code.Line($"private readonly {handleType}[] _{GesSchemaPlanner.Camel(projection.Name)}Index;");
        code.Blank();
        code.Line($"private {name}(GesStore store{(store.Open ? ", GesSchemaSet? schemas" : "")})");
        code.Open("{");
        code.Line("Store = store;");
        code.Line("var entries = store.Entries;");
        code.Line("_entries = new Entry[entries.Count];");
        code.Line($"_index = new {handleType}[entries.Count];");
        code.Line("for (var index = 0; index < _entries.Length; index++)");
        code.Open("{");
        code.Line("var entry = entries[index];");
        code.Line($"var handle = {handleType}.FromHandle(entry.Handle);");
        code.Line($"_entries[index] = new Entry(entry.Id, handle, {state}.FromGesValue(entry.Value), entry.Origin);");
        code.Line("_index[index] = handle;");
        code.Close();
        foreach (var projection in store.Projections)
        {
            var field = "_" + GesSchemaPlanner.Camel(projection.Name) + "Index";
            var local = GesSchemaPlanner.Camel(projection.Name) + "Index";
            code.Blank();
            code.Line($"var {local} = store.Index({(store.Open ? $"(schemas ?? {set})" : set)}.Schema({GesSchemaPlanner.Literal(projection.Lookup, false)}));");
            code.Line($"{field} = new {handleType}[{local}.Count];");
            code.Line($"for (var index = 0; index < {field}.Length; index++) {field}[index] = {handleType}.FromHandle({local}[index]);");
        }

        code.Close();
        code.Blank();
        code.Line("/// <summary>Gets the untyped store, whose type is the handle type a host registers this store for.</summary>");
        code.Line("public GesStore Store { get; }");
        code.Blank();
        code.Line("/// <summary>Gets the roots a store read from handles was read from, each with the version it was read at; empty for named roots.</summary>");
        code.Line("public IReadOnlyList<GesHandle> Sources => Store.Sources;");
        code.Blank();
        code.Line("/// <summary>Gets every entry, sorted by id.</summary>");
        code.Line("public IReadOnlyList<Entry> Entries => _entries;");
        code.Blank();
        code.Line("/// <summary>Gets the handle of every entry, sorted by id.</summary>");
        code.Line($"public IReadOnlyList<{handleType}> Index => _index;");
        code.Blank();
        code.Line("/// <summary>Gets the entry with an id.</summary>");
        code.Line("/// <param name=\"id\">The id, such as <c>drone.scout</c>.</param>");
        code.Line("/// <returns>The entry, or null when the store has none with that id.</returns>");
        code.Line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"id\"/> is null.</exception>");
        code.Line("public Entry? this[string id]");
        code.Open("{");
        code.Line("get");
        code.Open("{");
        code.Line("if (id is null) throw new global::System.ArgumentNullException(nameof(id));");
        code.Line("var index = LowerBound(id);");
        code.Line("return index < _entries.Length && string.Equals(_entries[index].Id, id, global::System.StringComparison.Ordinal) ? _entries[index] : null;");
        code.Close();
        code.Close();
        code.Blank();
        code.Line("/// <summary>Returns the entries of a module: those whose id starts with the module name and <c>.</c>, sorted by id.</summary>");
        code.Line("/// <param name=\"name\">The module name, such as <c>drone</c>.</param>");
        code.Line("/// <returns>The module's entries; empty when it has none.</returns>");
        code.Line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"name\"/> is null.</exception>");
        code.Line("public IReadOnlyList<Entry> Module(string name)");
        code.Open("{");
        code.Line("if (name is null) throw new global::System.ArgumentNullException(nameof(name));");
        code.Line("var prefix = name + \".\";");
        code.Line("var start = LowerBound(prefix);");
        code.Line("var end = start;");
        code.Line("while (end < _entries.Length && _entries[end].Id.StartsWith(prefix, global::System.StringComparison.Ordinal)) end++;");
        code.Line("var result = new Entry[end - start];");
        code.Line("global::System.Array.Copy(_entries, start, result, 0, result.Length);");
        code.Line("return result;");
        code.Close();
        code.Blank();
        foreach (var projection in store.Projections)
        {
            var field = "_" + GesSchemaPlanner.Camel(projection.Name) + "Index";
            code.Line($"/// <summary>Gets the handle of every entry with the version of the projection <c>:{projection.Name}</c>, sorted by id: the content hash of");
            code.Line("/// the projected state for a type with content hashes, the entry's version otherwise.</summary>");
            code.Line($"public IReadOnlyList<{handleType}> {projection.Name}Index => {field};");
            code.Blank();
            code.Line($"/// <summary>Returns the handles of a module's entries with the version of the projection <c>:{projection.Name}</c>, sorted by id.</summary>");
            code.Line("/// <param name=\"name\">The module name, such as <c>drone</c>.</param>");
            code.Line("/// <returns>The module's projected handles; empty when it has none.</returns>");
            code.Line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"name\"/> is null.</exception>");
            code.Line($"public IReadOnlyList<{handleType}> {projection.Name}Module(string name)");
            code.Open("{");
            code.Line("if (name is null) throw new global::System.ArgumentNullException(nameof(name));");
            code.Line("var prefix = name + \".\";");
            code.Line("var start = LowerBound(prefix);");
            code.Line("var end = start;");
            code.Line("while (end < _entries.Length && _entries[end].Id.StartsWith(prefix, global::System.StringComparison.Ordinal)) end++;");
            code.Line($"var result = new {handleType}[end - start];");
            code.Line($"global::System.Array.Copy({field}, start, result, 0, result.Length);");
            code.Line("return result;");
            code.Close();
            code.Blank();
        }

        ReadDocumentation(code, dependencies.ConvertAll(dependency => (dependency.Name, dependency.Parameter)), files: true, store.Open);
        code.Line($"public static {name} Read(IReadOnlyList<GesStoreRoot> roots, IGesStoreFiles files{parameters})");
        code.Line($"    => new {name}(GesStore.Read({type}, roots, files, {passed}){used});");
        code.Blank();
        ReadDocumentation(code, dependencies.ConvertAll(dependency => (dependency.Name, dependency.Parameter)), files: false, store.Open);
        code.Line($"public static {name} Read(IReadOnlyList<GesStoreSourceRoot> roots, IGesStoreSource source{parameters})");
        code.Line($"    => new {name}(GesStore.Read({type}, roots, source, {passed}){used});");
        code.Blank();
        code.Line($"/// <summary>Creates the store from typed entries, as <see cref=\"GesStore.Create\"/> does: each entry's handle and the stored value of its");
        code.Line("/// state, checked against the state schema like a resolver's answer. The store holds the entries as reading would and prints them");
        code.Line("/// with <see cref=\"Print\"/>: sorted by id, their handles without version or with the content hash of the state for a type");
        code.Line("/// that declares one, and an origin without root, path or position.</summary>");
        code.Line("/// <param name=\"entries\">The entries in any order: each handle without projection, whose version is not kept, and its state.</param>");
        if (store.Open) code.Line(SchemasParameter);
        code.Line("/// <returns>The store.</returns>");
        code.Line(store.Packed
            ? "/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"entries\"/> is null.</exception>"
            : "/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"entries\"/> or a state is null.</exception>");
        code.Line("/// <exception cref=\"ArgumentException\">Thrown when a handle carries a projection, two handles have the same id, or a state does not fit");
        code.Line(store.Open ? $"/// the state schema, or <paramref name=\"schemas\"/> declares <c>@{handle.Name}</c> differently than this file.</exception>" : "/// the state schema.</exception>");
        code.Line($"public static {name} Create(IEnumerable<({handleType} Handle, {state} State)> entries{schemas})");
        code.Open("{");
        code.Line("if (entries is null) throw new global::System.ArgumentNullException(nameof(entries));");
        code.Line("var untyped = new List<(GesHandle, GesValue)>();");
        code.Line("foreach (var (handle, state) in entries)");
        if (store.Packed) code.Line("    untyped.Add((handle.ToHandle(), state.ToStoredValue()));");
        else
        {
            code.Open("{");
            code.Line("if (state is null) throw new global::System.ArgumentNullException(nameof(entries));");
            code.Line("untyped.Add((handle.ToHandle(), state.ToStoredValue()));");
            code.Close();
        }

        code.Line($"return new {name}(GesStore.Create({type}, untyped){used});");
        code.Close();
        code.Blank();
        code.Line("/// <summary>Prints the store as a store document of its type, as <see cref=\"GesStore.Print(GesDocumentFormat)\"/> does: entries in key order,");
        code.Line("/// without fields equal to their default or computed fields, which <c>Read</c> reads back to the same entries. Stores of several");
        code.Line("/// types print as one document with <see cref=\"GesStore.Print(IReadOnlyList{GesStore}, GesDocumentFormat)\"/> of their <see cref=\"Store\"/>.</summary>");
        code.Line("/// <param name=\"format\">The layout options; the defaults when null.</param>");
        code.Line("/// <returns>The store document.</returns>");
        code.Line("public string Print(GesDocumentFormat? format = null) => Store.Print(format);");
        code.Blank();
        code.Line("/// <summary>Answers a read of an entry's state: its state, with its content hash for a type that declares one, or missing.</summary>");
        code.Line("/// <param name=\"call\">The call holding the handle and receiving the answer.</param>");
        code.Line("public void Resolve(GesHandleResolveCall call) => Store.Resolve(call);");
        code.Blank();
        code.Line("/// <summary>Answers a read of a ref's handle through the untyped store.</summary>");
        code.Line("/// <param name=\"handle\">The handle with a ref.</param>");
        code.Line("/// <returns>The version the ref names, or Nothing.</returns>");
        code.Line("public GesValue ResolveRef(GesHandle handle) => ((IGesHandleResolver)Store).ResolveRef(handle);");
        code.Blank();
        code.Line("/// <summary>Lists the handle of every entry, sorted by id, without versions, or those keyed by a root.</summary>");
        code.Line("/// <param name=\"root\">Null for every entry, else the root whose keyed entries are listed.</param>");
        code.Line("/// <returns>The entry handles.</returns>");
        code.Line("public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => Store.Handles(root);");
        code.Blank();
        code.Line("/// <summary>Enumerates every entry, or those keyed by a root, in key order with its state.</summary>");
        code.Line("/// <param name=\"root\">Null for every entry, else the root whose keyed entries are enumerated.</param>");
        code.Line("/// <returns>The entries, or null for a view of a network cache.</returns>");
        code.Line("public IEnumerable<(GesHandle Handle, GesValue State)>? Enumerate(GesHandle? root) => Store.Enumerate(root);");
        code.Blank();
        code.Line("/// <summary>Answers a batch of reads through the untyped store.</summary>");
        code.Line("/// <param name=\"batch\">The calls of one type, projection and part shape.</param>");
        code.Line("public void ResolveMany(GesHandleResolveBatch batch) => ((IGesHandleResolver)Store).ResolveMany(batch);");
        code.Blank();
        code.Line("/// <summary>Gets whether the untyped store reads the entries themselves or a copy of another side's entries.</summary>");
        code.Line("public GesHandleAuthority Authority => ((IGesHandleResolver)Store).Authority;");
        code.Blank();
        code.Line("/// <summary>Answers whether the untyped store holds an entry, without reading its state.</summary>");
        code.Line("/// <param name=\"handle\">The handle, with the version it carries, if any.</param>");
        code.Line("/// <returns>Whether the store holds the entry, or null to let the host find out.</returns>");
        code.Line("public bool? Contains(GesHandle handle) => ((IGesHandleResolver)Store).Contains(handle);");
        code.Blank();
        code.Line("/// <summary>Answers the reads of a message's resolved arguments through the untyped store, without blocking.</summary>");
        code.Line("/// <param name=\"batch\">The calls of one type, projection and part shape.</param>");
        code.Line("/// <param name=\"waiter\">The waiter to notify when a pending answer has arrived.</param>");
        code.Line("public void ResolveCurrent(GesHandleResolveBatch batch, IGesHandleWaiter waiter) => ((IGesHandleResolver)Store).ResolveCurrent(batch, waiter);");
        code.Blank();
        code.Line("/// <summary>Tells the untyped store that the entries a host watches changed.</summary>");
        code.Line("/// <param name=\"host\">The host whose watches changed.</param>");
        code.Line("public void WatchesChanged(GameEventScriptHost host) => ((IGesHandleResolver)Store).WatchesChanged(host);");
        code.Blank();
        var declared = $"{set}.HandleType({GesSchemaPlanner.Literal(handle.Name, false)})";
        code.Line(store.Open
            ? $"private static GesHandleType __HandleType(GesSchemaSet? schemas) => schemas is null ? {declared} : {given}.HandleType(schemas, {GesSchemaPlanner.Literal(handle.Name, false)}, {declared});"
            : $"private static GesHandleType __HandleType => {declared};");
        if (dependencies.Count > 0)
        {
            code.Blank();
            code.Line($"private static IReadOnlyList<GesStore> __Dependencies({string.Join(", ", dependencies.ConvertAll(dependency => $"{dependency.Type}? {dependency.Parameter}"))})");
            code.Open("{");
            code.Line("var dependencies = new List<GesStore>();");
            foreach (var dependency in dependencies) code.Line($"if ({dependency.Parameter} is not null) dependencies.Add({dependency.Parameter}.Store);");
            code.Line("return dependencies;");
            code.Close();
        }

        code.Blank();
        code.Line("private int LowerBound(string id)");
        code.Open("{");
        code.Line("int low = 0, high = _entries.Length;");
        code.Line("while (low < high)");
        code.Open("{");
        code.Line("var middle = (low + high) >> 1;");
        code.Line("if (CompareScalars(_entries[middle].Id, id) < 0) low = middle + 1;");
        code.Line("else high = middle;");
        code.Close();
        code.Line("return low;");
        code.Close();
        CompareScalars(code);
        code.Blank();
        code.Line($"/// <summary>One entry of the store: its id, its handle, its state and where it is declared.</summary>");
        code.Line("public sealed class Entry");
        code.Open("{");
        code.Line($"internal Entry(string id, {handleType} handle, {state} value, GesSourceLocation origin)");
        code.Open("{");
        code.Line("Id = id;");
        code.Line("Handle = handle;");
        code.Line("Value = value;");
        code.Line("Origin = origin;");
        code.Close();
        code.Blank();
        code.Line("/// <summary>Gets the id, such as <c>drone.scout</c>.</summary>");
        code.Line("public string Id { get; }");
        code.Blank();
        code.Line("/// <summary>Gets the handle of the entry, without a version.</summary>");
        code.Line($"public {handleType} Handle {{ get; }}");
        code.Blank();
        code.Line("/// <summary>Gets the state.</summary>");
        code.Line($"public {state} Value {{ get; }}");
        code.Blank();
        code.Line("/// <summary>Gets where the entry is declared.</summary>");
        code.Line("public GesSourceLocation Origin { get; }");
        code.Close();
        code.Close();
    }

    private static void ReadDocumentation(GesSchemaPlanner.Code code, List<(string Name, string Parameter)> dependencies, bool files, bool open)
    {
        code.Line(files
            ? "/// <summary>Reads the store from named roots, whose files a source supplies.</summary>"
            : "/// <summary>Reads the store from versioned sources: root handles and the paths of their root files, whose files a source answers.</summary>");
        code.Line("/// <param name=\"roots\">The roots, read in this order.</param>");
        code.Line(files ? "/// <param name=\"files\">The source of every file's text.</param>" : "/// <param name=\"source\">The source that answers every file by root handle and path.</param>");
        foreach (var dependency in dependencies)
            code.Line($"/// <param name=\"{dependency.Parameter.TrimStart('@')}\">The store of <c>@{dependency.Name}</c>, whose entries this store's entries may name or pin; none when null.</param>");
        if (open) code.Line(SchemasParameter);
        code.Line("/// <returns>The store.</returns>");
        code.Line("/// <exception cref=\"ArgumentNullException\">Thrown when the roots, a root or the " + (files ? "files" : "source") + " are null.</exception>");
        code.Line(files
            ? "/// <exception cref=\"ArgumentException\">Thrown when two roots share a name.</exception>"
            : "/// <exception cref=\"ArgumentException\">Thrown when a root handle carries a part or two roots have equal handles.</exception>");
        if (open) code.Line("/// <exception cref=\"ArgumentException\">Thrown when <paramref name=\"schemas\"/> declares the handle type differently than this file.</exception>");
        code.Line("/// <exception cref=\"GesStoreException\">Thrown when the store has errors; the exception lists every one.</exception>");
        if (!files) code.Line("/// <exception cref=\"GesHandleException\">Thrown when the source answers an invalid or another version of a root.</exception>");
    }
}
