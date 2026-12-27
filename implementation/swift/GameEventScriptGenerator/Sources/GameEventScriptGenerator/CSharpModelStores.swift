// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The C# type of a model store (specs/Schemas.md#model-stores): a sealed class that reads a GesStore of its handle type,
// converts every entry's state to the model once and keeps the untyped store's order, so that lookups search the typed
// entries by id in scalar order like GesStore does. It is the resolver of its type by delegating to the untyped store.
extension GesCSharpModelEmitter {
    // `set` is the expression of the schema set that declares the handle type; `qualifier` qualifies model types.
    static func store(_ code: inout Code, _ store: GesModelStore, _ access: String, _ qualifier: String, _ set: String, _ given: String) {
        let handle = store.handle
        let name = store.name
        let state = qualifier + handle.state
        let handleType = (handle.space ?? qualifier) + GesModelPlanner.handleName(handle.name)
        let dependencies = store.dependencies.map { (name: $0, parameter: parameter($0), type: qualifier + $0 + "Store") }
        // The stores of a state that reaches an open schema read with a set that a caller gives, whose handle type they take.
        let schemas = store.open ? ", GesSchemaSet? schemas = null" : ""
        let type = store.open ? "__HandleType(schemas)" : "__HandleType"
        let used = store.open ? ", schemas" : ""
        let parameters = dependencies.map { ", \($0.type)? \($0.parameter) = null" }.joined() + schemas
        let passed = dependencies.isEmpty ? "null" : "__Dependencies(" + dependencies.map(\.parameter).joined(separator: ", ") + ")"
        code.line("/// <summary>The store of <c>@\(handle.name)</c>: the entries of <c>:\(handle.state)</c> read from GES store documents, sorted by id in")
        code.line("/// Unicode scalar order. It is the handle resolver of its type: register it with a host for the type of <see cref=\"Store\"/>.</summary>")
        code.line("\(access) sealed class \(name) : IGesHandleResolver")
        code.open("{")
        code.line("private readonly Entry[] _entries;")
        code.line("private readonly \(handleType)[] _index;")
        for projection in store.projections { code.line("private readonly \(handleType)[] _\(GesSchemaPlanner.camel(projection.name))Index;") }
        code.blank()
        code.line("private \(name)(GesStore store\(store.open ? ", GesSchemaSet? schemas" : ""))")
        code.open("{")
        code.line("Store = store;")
        code.line("var entries = store.Entries;")
        code.line("_entries = new Entry[entries.Count];")
        code.line("_index = new \(handleType)[entries.Count];")
        code.line("for (var index = 0; index < _entries.Length; index++)")
        code.open("{")
        code.line("var entry = entries[index];")
        code.line("var handle = \(handleType).FromHandle(entry.Handle);")
        code.line("_entries[index] = new Entry(entry.Id, handle, \(state).FromGesValue(entry.Value), entry.Origin);")
        code.line("_index[index] = handle;")
        code.close()
        for projection in store.projections {
            let field = "_" + GesSchemaPlanner.camel(projection.name) + "Index"
            let local = GesSchemaPlanner.camel(projection.name) + "Index"
            code.blank()
            code.line("var \(local) = store.Index(\(store.open ? "(schemas ?? \(set))" : set).Schema(\(GesSchemaPlanner.literal(projection.lookup, swift: false))));")
            code.line("\(field) = new \(handleType)[\(local).Count];")
            code.line("for (var index = 0; index < \(field).Length; index++) \(field)[index] = \(handleType).FromHandle(\(local)[index]);")
        }
        code.close()
        code.blank()
        code.line("/// <summary>Gets the untyped store, whose type is the handle type a host registers this store for.</summary>")
        code.line("public GesStore Store { get; }")
        code.blank()
        code.line("/// <summary>Gets the roots a store read from handles was read from, each with the version it was read at; empty for named roots.</summary>")
        code.line("public IReadOnlyList<GesHandle> Sources => Store.Sources;")
        code.blank()
        code.line("/// <summary>Gets every entry, sorted by id.</summary>")
        code.line("public IReadOnlyList<Entry> Entries => _entries;")
        code.blank()
        code.line("/// <summary>Gets the handle of every entry, sorted by id.</summary>")
        code.line("public IReadOnlyList<\(handleType)> Index => _index;")
        code.blank()
        code.line("/// <summary>Gets the entry with an id.</summary>")
        code.line("/// <param name=\"id\">The id, such as <c>drone.scout</c>.</param>")
        code.line("/// <returns>The entry, or null when the store has none with that id.</returns>")
        code.line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"id\"/> is null.</exception>")
        code.line("public Entry? this[string id]")
        code.open("{")
        code.line("get")
        code.open("{")
        code.line("if (id is null) throw new global::System.ArgumentNullException(nameof(id));")
        code.line("var index = LowerBound(id);")
        code.line("return index < _entries.Length && string.Equals(_entries[index].Id, id, global::System.StringComparison.Ordinal) ? _entries[index] : null;")
        code.close()
        code.close()
        code.blank()
        code.line("/// <summary>Returns the entries of a module: those whose id starts with the module name and <c>.</c>, sorted by id.</summary>")
        code.line("/// <param name=\"name\">The module name, such as <c>drone</c>.</param>")
        code.line("/// <returns>The module's entries; empty when it has none.</returns>")
        code.line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"name\"/> is null.</exception>")
        code.line("public IReadOnlyList<Entry> Module(string name)")
        code.open("{")
        code.line("if (name is null) throw new global::System.ArgumentNullException(nameof(name));")
        code.line("var prefix = name + \".\";")
        code.line("var start = LowerBound(prefix);")
        code.line("var end = start;")
        code.line("while (end < _entries.Length && _entries[end].Id.StartsWith(prefix, global::System.StringComparison.Ordinal)) end++;")
        code.line("var result = new Entry[end - start];")
        code.line("global::System.Array.Copy(_entries, start, result, 0, result.Length);")
        code.line("return result;")
        code.close()
        code.blank()
        for projection in store.projections {
            let field = "_" + GesSchemaPlanner.camel(projection.name) + "Index"
            code.line("/// <summary>Gets the handle of every entry with the version of the projection <c>:\(projection.name)</c>, sorted by id: the content hash of")
            code.line("/// the projected state for a type with content hashes, the entry's version otherwise.</summary>")
            code.line("public IReadOnlyList<\(handleType)> \(projection.name)Index => \(field);")
            code.blank()
            code.line("/// <summary>Returns the handles of a module's entries with the version of the projection <c>:\(projection.name)</c>, sorted by id.</summary>")
            code.line("/// <param name=\"name\">The module name, such as <c>drone</c>.</param>")
            code.line("/// <returns>The module's projected handles; empty when it has none.</returns>")
            code.line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"name\"/> is null.</exception>")
            code.line("public IReadOnlyList<\(handleType)> \(projection.name)Module(string name)")
            code.open("{")
            code.line("if (name is null) throw new global::System.ArgumentNullException(nameof(name));")
            code.line("var prefix = name + \".\";")
            code.line("var start = LowerBound(prefix);")
            code.line("var end = start;")
            code.line("while (end < _entries.Length && _entries[end].Id.StartsWith(prefix, global::System.StringComparison.Ordinal)) end++;")
            code.line("var result = new \(handleType)[end - start];")
            code.line("global::System.Array.Copy(\(field), start, result, 0, result.Length);")
            code.line("return result;")
            code.close()
            code.blank()
        }
        storeReadDocumentation(&code, dependencies.map { ($0.name, $0.parameter) }, files: true, store.open)
        code.line("public static \(name) Read(IReadOnlyList<GesStoreRoot> roots, IGesStoreFiles files\(parameters))")
        code.line("    => new \(name)(GesStore.Read(\(type), roots, files, \(passed))\(used));")
        code.blank()
        storeReadDocumentation(&code, dependencies.map { ($0.name, $0.parameter) }, files: false, store.open)
        code.line("public static \(name) Read(IReadOnlyList<GesStoreSourceRoot> roots, IGesStoreSource source\(parameters))")
        code.line("    => new \(name)(GesStore.Read(\(type), roots, source, \(passed))\(used));")
        code.blank()
        code.line("/// <summary>Creates the store from typed entries, as <see cref=\"GesStore.Create\"/> does: each entry's handle and the stored value of its")
        code.line("/// state, checked against the state schema like a resolver's answer. The store holds the entries as reading would and prints them")
        code.line("/// with <see cref=\"Print\"/>: sorted by id, their handles without version or with the content hash of the state for a type")
        code.line("/// that declares one, and an origin without root, path or position.</summary>")
        code.line("/// <param name=\"entries\">The entries in any order: each handle without projection, whose version is not kept, and its state.</param>")
        if store.open { code.line(schemasParameter) }
        code.line("/// <returns>The store.</returns>")
        code.line(
            store.packed
                ? "/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"entries\"/> is null.</exception>"
                : "/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"entries\"/> or a state is null.</exception>"
        )
        code.line("/// <exception cref=\"ArgumentException\">Thrown when a handle carries a projection, two handles have the same id, or a state does not fit")
        code.line(store.open ? "/// the state schema, or <paramref name=\"schemas\"/> declares <c>@\(handle.name)</c> differently than this file.</exception>" : "/// the state schema.</exception>")
        code.line("public static \(name) Create(IEnumerable<(\(handleType) Handle, \(state) State)> entries\(schemas))")
        code.open("{")
        code.line("if (entries is null) throw new global::System.ArgumentNullException(nameof(entries));")
        code.line("var untyped = new List<(GesHandle, GesValue)>();")
        code.line("foreach (var (handle, state) in entries)")
        if store.packed {
            code.line("    untyped.Add((handle.ToHandle(), state.ToStoredValue()));")
        } else {
            code.open("{")
            code.line("if (state is null) throw new global::System.ArgumentNullException(nameof(entries));")
            code.line("untyped.Add((handle.ToHandle(), state.ToStoredValue()));")
            code.close()
        }
        code.line("return new \(name)(GesStore.Create(\(type), untyped)\(used));")
        code.close()
        code.blank()
        code.line("/// <summary>Prints the store as a store document of its type, as <see cref=\"GesStore.Print(GesDocumentFormat)\"/> does: entries in key order,")
        code.line("/// without fields equal to their default or computed fields, which <c>Read</c> reads back to the same entries. Stores of several")
        code.line("/// types print as one document with <see cref=\"GesStore.Print(IReadOnlyList{GesStore}, GesDocumentFormat)\"/> of their <see cref=\"Store\"/>.</summary>")
        code.line("/// <param name=\"format\">The layout options; the defaults when null.</param>")
        code.line("/// <returns>The store document.</returns>")
        code.line("public string Print(GesDocumentFormat? format = null) => Store.Print(format);")
        code.blank()
        code.line("/// <summary>Answers a read of an entry's state: its state, with its content hash for a type that declares one, or missing.</summary>")
        code.line("/// <param name=\"call\">The call holding the handle and receiving the answer.</param>")
        code.line("public void Resolve(GesHandleResolveCall call) => Store.Resolve(call);")
        code.blank()
        code.line("/// <summary>Answers a read of a ref's handle through the untyped store.</summary>")
        code.line("/// <param name=\"handle\">The handle with a ref.</param>")
        code.line("/// <returns>The version the ref names, or Nothing.</returns>")
        code.line("public GesValue ResolveRef(GesHandle handle) => ((IGesHandleResolver)Store).ResolveRef(handle);")
        code.blank()
        code.line("/// <summary>Lists the handle of every entry, sorted by id, without versions, or those keyed by a root.</summary>")
        code.line("/// <param name=\"root\">Null for every entry, else the root whose keyed entries are listed.</param>")
        code.line("/// <returns>The entry handles.</returns>")
        code.line("public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => Store.Handles(root);")
        code.blank()
        code.line("/// <summary>Enumerates every entry, or those keyed by a root, in key order with its state.</summary>")
        code.line("/// <param name=\"root\">Null for every entry, else the root whose keyed entries are enumerated.</param>")
        code.line("/// <returns>The entries, or null for a view of a network cache.</returns>")
        code.line("public IEnumerable<(GesHandle Handle, GesValue State)>? Enumerate(GesHandle? root) => Store.Enumerate(root);")
        code.blank()
        code.line("/// <summary>Answers a batch of reads through the untyped store.</summary>")
        code.line("/// <param name=\"batch\">The calls of one type, projection and part shape.</param>")
        code.line("public void ResolveMany(GesHandleResolveBatch batch) => ((IGesHandleResolver)Store).ResolveMany(batch);")
        code.blank()
        code.line("/// <summary>Gets whether the untyped store reads the entries themselves or a copy of another side's entries.</summary>")
        code.line("public GesHandleAuthority Authority => ((IGesHandleResolver)Store).Authority;")
        code.blank()
        code.line("/// <summary>Answers whether the untyped store holds an entry, without reading its state.</summary>")
        code.line("/// <param name=\"handle\">The handle, with the version it carries, if any.</param>")
        code.line("/// <returns>Whether the store holds the entry, or null to let the host find out.</returns>")
        code.line("public bool? Contains(GesHandle handle) => ((IGesHandleResolver)Store).Contains(handle);")
        code.blank()
        code.line("/// <summary>Answers the reads of a message's resolved arguments through the untyped store, without blocking.</summary>")
        code.line("/// <param name=\"batch\">The calls of one type, projection and part shape.</param>")
        code.line("/// <param name=\"waiter\">The waiter to notify when a pending answer has arrived.</param>")
        code.line("public void ResolveCurrent(GesHandleResolveBatch batch, IGesHandleWaiter waiter) => ((IGesHandleResolver)Store).ResolveCurrent(batch, waiter);")
        code.blank()
        code.line("/// <summary>Tells the untyped store that the entries a host watches changed.</summary>")
        code.line("/// <param name=\"host\">The host whose watches changed.</param>")
        code.line("public void WatchesChanged(GameEventScriptHost host) => ((IGesHandleResolver)Store).WatchesChanged(host);")
        code.blank()
        let declared = "\(set).HandleType(\(GesSchemaPlanner.literal(handle.name, swift: false)))"
        code.line(
            store.open
                ? "private static GesHandleType __HandleType(GesSchemaSet? schemas) => schemas is null ? \(declared) : \(given).HandleType(schemas, \(GesSchemaPlanner.literal(handle.name, swift: false)), \(declared));"
                : "private static GesHandleType __HandleType => \(declared);"
        )
        if !dependencies.isEmpty {
            code.blank()
            code.line("private static IReadOnlyList<GesStore> __Dependencies(\(dependencies.map { "\($0.type)? \($0.parameter)" }.joined(separator: ", ")))")
            code.open("{")
            code.line("var dependencies = new List<GesStore>();")
            for dependency in dependencies { code.line("if (\(dependency.parameter) is not null) dependencies.Add(\(dependency.parameter).Store);") }
            code.line("return dependencies;")
            code.close()
        }
        code.blank()
        code.line("private int LowerBound(string id)")
        code.open("{")
        code.line("int low = 0, high = _entries.Length;")
        code.line("while (low < high)")
        code.open("{")
        code.line("var middle = (low + high) >> 1;")
        code.line("if (CompareScalars(_entries[middle].Id, id) < 0) low = middle + 1;")
        code.line("else high = middle;")
        code.close()
        code.line("return low;")
        code.close()
        compareScalars(&code)
        code.blank()
        code.line("/// <summary>One entry of the store: its id, its handle, its state and where it is declared.</summary>")
        code.line("public sealed class Entry")
        code.open("{")
        code.line("internal Entry(string id, \(handleType) handle, \(state) value, GesSourceLocation origin)")
        code.open("{")
        code.line("Id = id;")
        code.line("Handle = handle;")
        code.line("Value = value;")
        code.line("Origin = origin;")
        code.close()
        code.blank()
        code.line("/// <summary>Gets the id, such as <c>drone.scout</c>.</summary>")
        code.line("public string Id { get; }")
        code.blank()
        code.line("/// <summary>Gets the handle of the entry, without a version.</summary>")
        code.line("public \(handleType) Handle { get; }")
        code.blank()
        code.line("/// <summary>Gets the state.</summary>")
        code.line("public \(state) Value { get; }")
        code.blank()
        code.line("/// <summary>Gets where the entry is declared.</summary>")
        code.line("public GesSourceLocation Origin { get; }")
        code.close()
        code.close()
    }

    private static func storeReadDocumentation(_ code: inout Code, _ dependencies: [(name: String, parameter: String)], files: Bool, _ open: Bool) {
        code.line(
            files
                ? "/// <summary>Reads the store from named roots, whose files a source supplies.</summary>"
                : "/// <summary>Reads the store from versioned sources: root handles and the paths of their root files, whose files a source answers.</summary>"
        )
        code.line("/// <param name=\"roots\">The roots, read in this order.</param>")
        code.line(files ? "/// <param name=\"files\">The source of every file's text.</param>" : "/// <param name=\"source\">The source that answers every file by root handle and path.</param>")
        for dependency in dependencies {
            let parameter = dependency.parameter.hasPrefix("@") ? String(dependency.parameter.dropFirst()) : dependency.parameter
            code.line("/// <param name=\"\(parameter)\">The store of <c>@\(dependency.name)</c>, whose entries this store's entries may name or pin; none when null.</param>")
        }
        if open { code.line(schemasParameter) }
        code.line("/// <returns>The store.</returns>")
        code.line("/// <exception cref=\"ArgumentNullException\">Thrown when the roots, a root or the " + (files ? "files" : "source") + " are null.</exception>")
        code.line(files ? "/// <exception cref=\"ArgumentException\">Thrown when two roots share a name.</exception>" : "/// <exception cref=\"ArgumentException\">Thrown when a root handle carries a part or two roots have equal handles.</exception>")
        if open { code.line("/// <exception cref=\"ArgumentException\">Thrown when <paramref name=\"schemas\"/> declares the handle type differently than this file.</exception>") }
        code.line("/// <exception cref=\"GesStoreException\">Thrown when the store has errors; the exception lists every one.</exception>")
        if !files { code.line("/// <exception cref=\"GesHandleException\">Thrown when the source answers an invalid or another version of a root.</exception>") }
    }
}
