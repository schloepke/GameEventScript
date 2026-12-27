// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace GameEventScript.Generator;

// The Swift type of a model store (specs/Schemas.md#model-stores): a final class that reads a GesStore of its handle type,
// converts every entry's state to the model once and keeps the untyped store's order, so that lookups search the typed
// entries by UTF-16 id like GesStore does. It is the resolver of its type by delegating to the untyped store. Like
// GesStore, whose values are not Sendable, it is not Sendable.
internal static partial class GesSwiftModelEmitter
{
    // `set` is the throwing expression of the schema set that declares the handle type.
    internal static void Store(GesSchemaPlanner.Code code, GesModelStore store, string access, string set, string given)
    {
        var handle = store.Handle;
        var name = store.Name;
        var state = handle.State;
        var handleType = handle.Space + GesModelPlanner.HandleName(handle.Name);
        var dependencies = store.Dependencies.ConvertAll(dependency => (Name: dependency, Label: Label(dependency), Use: Member(dependency), Type: dependency + "Store"));
        // The stores of a state that reaches an open schema read with a set that a caller gives, whose handle type they take.
        var schemas = store.Open ? ", schemas: GesSchemaSet? = nil" : "";
        var declared = $"{set}.handleType({GesSchemaPlanner.Literal(handle.Name, true)})";
        var type = store.Open ? "__handleType(schemas)" : declared;
        var used = store.Open ? ", schemas" : "";
        var parameters = string.Concat(dependencies.ConvertAll(dependency => $", {dependency.Label}: {dependency.Type}? = nil")) + schemas;
        var passed = dependencies.Count == 0 ? "" : ", dependencies: dependencies(" + string.Join(", ", dependencies.ConvertAll(dependency => $"{dependency.Label}: {dependency.Use}")) + ")";
        code.Line($"/// The store of `@{handle.Name}`: the entries of `:{state}` read from GES store documents, sorted by id in Unicode");
        code.Line("/// scalar order. It is the handle resolver of its type: register it with a host for `store.type`.");
        code.Open($"{access}final class {name}: GesHandleResolver {{");
        code.Line("/// One entry of the store: its id, its handle, its state and where it is declared.");
        code.Open($"{access}struct Entry {{");
        code.Line("/// The id, such as `drone.scout`.");
        code.Line($"{access}let id: String");
        code.Line("/// The handle of the entry, without a version.");
        code.Line($"{access}let handle: {handleType}");
        code.Line("/// The state.");
        code.Line($"{access}let value: {state}");
        code.Line("/// Where the entry is declared.");
        code.Line($"{access}let origin: GesSourceLocation");
        code.Close();
        code.Blank();
        code.Line("/// The untyped store, whose type is the handle type a host registers this store for.");
        code.Line($"{access}let store: GesStore");
        code.Line("/// Every entry, sorted by id.");
        code.Line($"{access}let entries: [Entry]");
        code.Line("/// The handle of every entry, sorted by id.");
        code.Line($"{access}let index: [{handleType}]");
        foreach (var projection in store.Projections) code.Line($"private let {GesSchemaPlanner.Camel(projection.Name)}Index: [{handleType}]");
        code.Blank();
        code.Line("/// The roots a store read from handles was read from, each with the version it was read at; empty for named roots.");
        code.Line($"{access}var sources: [GesHandle] {{ store.sources }}");
        code.Blank();
        code.Open($"private init(_ store: GesStore{(store.Open ? ", _ schemas: GesSchemaSet?" : "")}) throws {{");
        code.Line("var entries: [Entry] = []");
        code.Line("entries.reserveCapacity(store.entries.count)");
        code.Open("for entry in store.entries {");
        code.Line($"guard let handle = {handleType}(matching: entry.handle) else {{ throw GesApiError.invalidArgument(\"The entry \\(entry.id) has no @{handle.Name} handle.\") }}");
        code.Line($"entries.append(Entry(id: entry.id, handle: handle, value: try {state}(gesValue: entry.value), origin: entry.origin))");
        code.Close();
        code.Line("self.store = store");
        code.Line("self.entries = entries");
        code.Line("self.index = entries.map(\\.handle)");
        // The handle of every entry with the version of each projection, in the order of the entries.
        foreach (var projection in store.Projections)
        {
            var field = GesSchemaPlanner.Camel(projection.Name) + "Index";
            code.Line($"var {field}: [{handleType}] = []");
            code.Open($"for handle in try store.index({(store.Open ? $"(schemas ?? {set})" : set)}.schema({GesSchemaPlanner.Literal(projection.Lookup, true)})) {{");
            code.Line($"guard let typed = {handleType}(matching: handle) else {{ throw GesApiError.invalidArgument(\"The handle \\(handle) is no @{handle.Name} handle.\") }}");
            code.Line($"{field}.append(typed)");
            code.Close();
            code.Line($"self.{field} = {field}");
        }

        code.Close();
        code.Blank();
        code.Line("/// The entry with an id, or nil when the store has none with that id.");
        code.Open($"{access}subscript(_ id: String) -> Entry? {{");
        code.Line("let index = lowerBound(id)");
        code.Line("return index < entries.count && entries[index].id.utf8.elementsEqual(id.utf8) ? entries[index] : nil");
        code.Close();
        code.Blank();
        code.Line("/// Returns the entries of a module: those whose id starts with the module name and `.`, sorted by id.");
        code.Line("/// - Parameter name: The module name, such as `drone`.");
        code.Line("/// - Returns: The module's entries; empty when it has none.");
        code.Open($"{access}func module(_ name: String) -> [Entry] {{");
        code.Line("let prefix = name + \".\"");
        code.Line("let start = lowerBound(prefix)");
        code.Line("var end = start");
        code.Line("while end < entries.count && entries[end].id.utf8.starts(with: prefix.utf8) { end += 1 }");
        code.Line("return Array(entries[start..<end])");
        code.Close();
        foreach (var projection in store.Projections)
        {
            var field = GesSchemaPlanner.Camel(projection.Name) + "Index";
            code.Blank();
            code.Line($"/// The handle of every entry with the version of the projection `:{projection.Name}`, sorted by id: the content hash of the");
            code.Line("/// projected state for a type with content hashes, the entry's version otherwise.");
            code.Open($"{access}func index(_ projection: {projection.Name}.Type) -> [{handleType}] {{");
            code.Line(field);
            code.Close();
            code.Blank();
            code.Line($"/// Returns the handles of a module's entries with the version of the projection `:{projection.Name}`, sorted by id.");
            code.Line("/// - Parameters:");
            code.Line("///   - name: The module name, such as `drone`.");
            code.Line($"///   - projection: `{projection.Name}.self`.");
            code.Line("/// - Returns: The module's projected handles; empty when it has none.");
            code.Open($"{access}func module(_ name: String, _ projection: {projection.Name}.Type) -> [{handleType}] {{");
            code.Line("let prefix = name + \".\"");
            code.Line("let start = lowerBound(prefix)");
            code.Line("var end = start");
            code.Line("while end < entries.count && entries[end].id.utf8.starts(with: prefix.utf8) { end += 1 }");
            code.Line($"return Array({field}[start..<end])");
            code.Close();
        }
        code.Blank();
        ReadDocumentation(code, dependencies.ConvertAll(dependency => (dependency.Name, dependency.Label)), files: true, store.Open);
        code.Open($"{access}static func read(roots: [GesStoreRoot], files: some GesStoreFiles{parameters}) throws -> {name} {{");
        code.Line($"try {name}(GesStore.read(try {type}, roots: roots, files: files{passed}){used})");
        code.Close();
        code.Blank();
        ReadDocumentation(code, dependencies.ConvertAll(dependency => (dependency.Name, dependency.Label)), files: false, store.Open);
        code.Open($"{access}static func read(roots: [GesStoreSourceRoot], source: some GesStoreSource{parameters}) throws -> {name} {{");
        code.Line($"try {name}(GesStore.read(try {type}, roots: roots, source: source{passed}){used})");
        code.Close();
        code.Blank();
        code.Line("/// Creates the store from typed entries, as `GesStore(_:entries:)` does: each entry's handle and the stored value of its state,");
        code.Line("/// checked against the state schema like a resolver's answer. The store holds the entries as reading would and prints them with");
        code.Line("/// ``text(format:)``: sorted by id, their handles without version or with the content hash of the state for a type that declares");
        code.Line("/// one, and an origin without root, path or position.");
        code.Line("///");
        if (!store.Open) code.Line("/// - Parameter entries: The entries in any order: each handle without projection, whose version is not kept, and its state.");
        else
        {
            code.Line("/// - Parameters:");
            code.Line("///   - entries: The entries in any order: each handle without projection, whose version is not kept, and its state.");
            foreach (var line in SchemasParameter) code.Line(line);
        }

        code.Line("/// - Throws: `GesApiError.invalidArgument` when a handle carries a projection, two handles have the same id, or a state does not");
        code.Line(store.Open
            ? "///   fit the state schema, or `schemas` declares the handle type differently than this file; `GesSchemaError` when the embedded schema sources no longer parse."
            : "///   fit the state schema; `GesSchemaError` when the embedded schema sources no longer parse.");
        code.Open($"{access}convenience init(entries: [(handle: {handleType}, state: {state})]{schemas}) throws {{");
        code.Line($"let type = try {(store.Open ? "Self." : "")}{type}");
        code.Line($"try self.init(GesStore(type, entries: entries.map {{ (handle: $0.handle.toHandle(), state: $0.state.toStoredValue()) }}){used})");
        code.Close();
        if (store.Open)
        {
            code.Blank();
            code.Open("private static func __handleType(_ schemas: GesSchemaSet?) throws -> GesHandleType {");
            code.Line($"let own = try {declared}");
            code.Line($"return try schemas.map {{ try {given}.handleType($0, {GesSchemaPlanner.Literal(handle.Name, true)}, own) }} ?? own");
            code.Close();
        }

        code.Blank();
        code.Line("/// Prints the store as a store document of its type, as `GesStore.text(format:)` does: entries in key order, without fields");
        code.Line("/// equal to their default or computed fields, which `read` reads back to the same entries. Stores of several types print as one");
        code.Line("/// document with `GesStore.text(_:format:)` of their `store`.");
        code.Line("///");
        code.Line("/// - Parameter format: The layout options.");
        code.Line("/// - Returns: The store document.");
        code.Line("/// - Throws: `GesApiError.invalidOperation` only for a network cache, which this store never wraps.");
        code.Open($"{access}func text(format: GesDocumentFormat = .init()) throws -> String {{");
        code.Line("try store.text(format: format)");
        code.Close();
        code.Blank();
        code.Line("/// Answers a read of an entry's state: its state, with its content hash for a type that declares one, or missing.");
        code.Line("/// - Parameter call: The call holding the handle and receiving the answer.");
        code.Open($"{access}func resolve(_ call: GesHandleResolveCall) throws {{");
        code.Line("try store.resolve(call)");
        code.Close();
        code.Blank();
        code.Line("/// Answers a read of a ref's handle through the untyped store.");
        code.Line("/// - Parameter handle: The handle with a ref.");
        code.Line("/// - Returns: The version the ref names, or Nothing.");
        code.Open($"{access}func resolveRef(_ handle: GesHandle) throws -> GesValue {{");
        code.Line("try store.resolveRef(handle)");
        code.Close();
        code.Blank();
        code.Line("/// Answers a batch of reads through the untyped store.");
        code.Line("/// - Parameter batch: The calls of one type, projection and part shape.");
        code.Open($"{access}func resolveMany(_ batch: GesHandleResolveBatch) throws {{");
        code.Line("try store.resolveMany(batch)");
        code.Close();
        code.Blank();
        code.Line("/// Lists the handle of every entry, sorted by id, without versions, or those keyed by a root.");
        code.Line("/// - Parameter root: Nil for every entry, else the root whose keyed entries are listed.");
        code.Line("/// - Returns: The entry handles.");
        code.Open($"{access}func handles(root: GesHandle?) -> [GesHandle]? {{");
        code.Line("store.handles(root: root)");
        code.Close();
        code.Blank();
        code.Line("/// Enumerates every entry, or those keyed by a root, in key order with its state.");
        code.Line("/// - Parameter root: Nil for every entry, else the root whose keyed entries are enumerated.");
        code.Line("/// - Returns: The entries, or nil for a view of a network cache.");
        code.Open($"{access}func enumerate(root: GesHandle?) -> GesHandleEnumeration? {{");
        code.Line("store.enumerate(root: root)");
        code.Close();
        if (dependencies.Count > 0)
        {
            code.Blank();
            code.Open($"private static func dependencies({string.Join(", ", dependencies.ConvertAll(dependency => $"{dependency.Label}: {dependency.Type}?"))}) -> [GesStore] {{");
            code.Line("var dependencies: [GesStore] = []");
            foreach (var dependency in dependencies) code.Line($"if let {dependency.Use} {{ dependencies.append({dependency.Use}.store) }}");
            code.Line("return dependencies");
            code.Close();
        }

        code.Blank();
        code.Open("private func lowerBound(_ id: String) -> Int {");
        code.Line("var low = 0");
        code.Line("var high = entries.count");
        code.Open("while low < high {");
        code.Line("let middle = (low + high) / 2");
        code.Open("if entries[middle].id.utf8.lexicographicallyPrecedes(id.utf8) {");
        code.Line("low = middle + 1");
        code.Close("} else {");
        code.Line("    high = middle");
        code.Line("}");
        code.Close();
        code.Line("return low");
        code.Close();
        code.Close();
    }

    // The documentation of the parameter that takes another schema set than the embedded one.
    private static readonly string[] SchemasParameter =
    [
        "///   - schemas: The schema set to check against, such as one that `GesSchemaSet(extending:sources:)` builds to add fields; the schema",
        "///     sources of this file when nil.",
    ];

    private static void ReadDocumentation(GesSchemaPlanner.Code code, List<(string Name, string Label)> dependencies, bool files, bool open)
    {
        code.Line(files ? "/// Reads the store from named roots, whose files a source supplies." : "/// Reads the store from versioned sources: root handles and the paths of their root files, whose files a source answers.");
        code.Line("///");
        code.Line("/// - Parameters:");
        code.Line("///   - roots: The roots, read in this order.");
        code.Line(files ? "///   - files: The source of every file's text." : "///   - source: The source that answers every file by root handle and path.");
        foreach (var dependency in dependencies)
            code.Line($"///   - {dependency.Label.Trim('`')}: The store of `@{dependency.Name}`, whose entries this store's entries may name or pin; none when nil.");
        if (open)
            foreach (var line in SchemasParameter) code.Line(line);
        code.Line("/// - Returns: The store.");
        var differs = open ? " or `schemas` declares the handle type differently than this file" : "";
        code.Line(files
            ? $"/// - Throws: `GesApiError.invalidArgument` when two roots share a name{differs}; `GesStoreError`"
            : $"/// - Throws: `GesApiError.invalidArgument` when a root handle carries a part{(open ? "," : " or")} two roots have equal handles{differs}; `GesStoreError`");
        if (files)
        {
            code.Line("///   listing every error when the store has errors; `GesSchemaError` when the embedded schema sources no longer parse.");
            return;
        }

        code.Line("///   listing every error when the store has errors; `GesHandleError` when the source answers an invalid or another version of a root;");
        code.Line("///   `GesSchemaError` when the embedded schema sources no longer parse.");
    }
}
