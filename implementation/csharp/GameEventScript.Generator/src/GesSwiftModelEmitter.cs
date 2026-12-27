// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// Writes Swift models: a Hashable, Sendable and Codable struct per schema with stored properties in declared order and a
// memberwise initializer, an enum per closed Tag and per union, and the runtime's GesPoint and GesVector for spatial fields.
internal static partial class GesSwiftModelEmitter
{
    internal static GesCodeDocument Emit(GesModelLayout layout, GesSchemaGenerateOptions options, int extended)
    {
        var schemaSet = GesSchemaSetReference.From(options);
        var topLevel = GesModelPlanner.TopLevel(layout, swift: true);
        schemaSet?.Reserve(topLevel);
        GesSchemaPlanner.CheckTopLevel(topLevel, swift: true);
        var access = options.Access == GesSchemaAccess.Public ? "public " : "";
        var header = GesModelPlanner.Header(layout);
        var suffix = GesSchemaPlanner.Suffix(header, options);
        var values = "__GesModelValues" + suffix;
        var support = "__GesModels" + suffix;
        var prologue = new GesSchemaPlanner.Code();
        prologue.Line("// swift-format-ignore-file");
        prologue.Blank();
        prologue.Line(GesSchemaPlanner.RuntimeImport(layout.Builtin));
        foreach (var module in options.Imports) prologue.Line("import " + module);
        if (GesComputedEmitter.UsesMath(layout.Types.ConvertAll(type => type.Derived))) GesComputedLibrary.MathImport(prologue);
        prologue.Blank();
        GesModelPlanner.CheckProtocols(layout, swift: true);
        var document = new GesCodeDocument
        {
            Header = header,
            Prologue = prologue.ToString(),
            Space = GesSchemaPlanner.Namespace(options.Namespace, GesSwiftEmitter.Keywords),
            Swift = true,
            Access = access,
            Holds = "model"
        };
        document.Extended = extended;
        var computed = GesModelPlanner.Computed(layout, GesComputedEmitter.Helper(options.Namespace, suffix), swift: true);
        // The call that reads a document up to its roots and the throwing expression of the schema set that prints one: the schema
        // set's, or those of the helper holding the sources of this file.
        // The helper that checks a schema set given to the readers of models that reach an open schema.
        var given = "__GesModelSets" + suffix;
        (string Read, string Set, string Given)? documents = !options.Documents ? null
            : schemaSet is not null ? (schemaSet.Qualified + ".readDocument(text, roots: [", schemaSet.Qualified + ".set", given)
            : ("__GesModelDocuments" + suffix + ".read(text, [", "__GesModelDocuments" + suffix + ".set.get()", given);
        var documentType = options.Documents ? GesModelPlanner.DocumentType(layout, document.Space) : "";
        // Model messages and sets convert to and from messages through the values enum, which they need without --values.
        var messages = layout.Types.Exists(type => type.Kind != GesSchemaKind.Schema);
        // Projections convert from their sources through it too.
        var valued = options.Values || messages || layout.Types.Exists(type => type.Conversions.Count > 0);
        if (options.Bindings || valued) GesModelPlanner.CheckDecoders(layout);
        var schemas = "__GesModelSchemas" + suffix;
        // Ids of several values convert through the handle types of the schema set, or of the embedded sources.
        var idTypes = schemaSet is not null ? schemaSet.Qualified + ".set" : IdTypesHolder(suffix) + ".set";
        // Bindings and documents concern the schemas only.
        var plain = GesCSharpModelEmitter.Schemas(layout);
        // What another generation declares for this one, it references in that generation's namespace instead.
        foreach (var type in layout.Types.FindAll(type => !type.Shared))
            document.Units.Add(new GesCodeUnit(type.Name, code =>
            {
                if (type.Kind == GesSchemaKind.Messages) MessageSet(code, layout, type, access, values, schemas);
                else if (type.Kind == GesSchemaKind.Message) Record(code, layout, type, access, false, null, computed, null, values, schemas);
                else Record(code, layout, type, access, options.Bindings, valued ? values : null, computed, plain.Roots.Contains(type.Name) ? documents : null);
            }));
        foreach (var protocol in layout.Protocols.FindAll(protocol => !protocol.Shared)) document.Units.Add(new GesCodeUnit(protocol.Name, code => Protocol(code, layout, protocol, access)));
        foreach (var handle in layout.Handles.FindAll(handle => !handle.Shared))
            document.Units.Add(new GesCodeUnit(GesModelPlanner.HandleName(handle.Name), code => Handle(code, layout.Handles, handle, access, idTypes), handle: handle.Name));
        if (schemaSet is null && HoldsIdValues(layout.Handles.FindAll(handle => !handle.Shared)))
            document.Units.Add(new GesCodeUnit("", code => IdTypes(code, IdTypesHolder(suffix), layout.Sources, layout.Builtin, options.Split != GesSchemaSplit.None), outside: true));
        foreach (var (name, tags) in GesModelPlanner.TagSets(layout).FindAll(set => !layout.SharedTagSets.Contains(set.Name)))
            document.Units.Add(new GesCodeUnit(name, code => TagEnum(code, name, tags, access, $"/// The tag set `:{name}`, in declared order; the raw value is the tag's name.")));
        foreach (var union in GesModelPlanner.Unions(layout).FindAll(union => !layout.SharedUnions.Contains(union.Union)))
            document.Units.Add(new GesCodeUnit(union.Union, code =>
            {
                // The nested types of the alternatives lie within the union's type, beside its cases.
                var names = union.Alternatives.ConvertAll(alternative => (GesSchemaPlanner.Camel(alternative.Label), "the alternative " + alternative.Label));
                names.AddRange(GesModelPlanner.UnionTypes(union));
                GesSchemaPlanner.Unique(union.Union, names, topLevel);
                Declarations(code, union, access, union.Union);
            }));
        var stores = options.Stores ? GesModelPlanner.Stores(layout, topLevel) : [];
        var storeSet = schemaSet is not null ? schemaSet.Qualified + ".set" : "__GesModelDocuments" + suffix + ".set.get()";
        foreach (var store in stores) document.Units.Add(new GesCodeUnit(store.Name, code => Store(code, store, access, storeSet, given), handle: store.Handle.Name));
        if (options.Bindings) document.Units.Add(new GesCodeUnit("", code => Bindings(code, plain, access, support, computed)));
        if (valued) document.Units.Add(new GesCodeUnit("", code => Values(code, layout, values, support, computed)));
        if (messages) document.Units.Add(new GesCodeUnit("", code => SchemasHolder(code, layout, schemas, schemaSet)));
        if (documents is not null && plain.Roots.Count > 0)
        {
            document.Units.Add(new GesCodeUnit("", code => DocumentType(code, plain, documentType, documents.Value, access)));
            if (schemaSet is null) document.Units.Add(new GesCodeUnit("", code => DocumentsHolder(code, layout, "__GesModelDocuments" + suffix)));
        }

        // A store's state is a model root, so the stores add no reason of their own.
        if (documents is not null && plain.Roots.Exists(root => GesModelPlanner.ReachesOpen(layout, root)))
            document.Units.Add(new GesCodeUnit("", code => GivenSets(code, given, stores.Exists(store => store.Open))));

        if (schemaSet?.Declared is { } setName)
            document.Units.Add(new GesCodeUnit("", code => GesSchemaSetReference.WriteSwift(code, setName, access, layout.Sources, layout.Builtin, [], networks: false)));
        var handleMaps = GesModelPlanner.UsesHandleMaps(layout);
        if (options.Bindings || valued) document.Units.Add(new GesCodeUnit("", code => Support(code, support, layout.Types.Exists(type => type.Open), handleMaps, GesModelPlanner.UsesFailures(layout), GesModelPlanner.ClosedTags(layout))));
        if (layout.Types.Exists(type => type.Derived.Length > 0))
            document.Units.Add(new GesCodeUnit("", code => GesComputedLibrary.Write(
                code,
                computed.HelperName,
                swift: true,
                options.Bindings || valued || computed.NeedsValues(layout.Types.ConvertAll(type => (type.Name, type.Derived))),
                GesComputedEmitter.UsesMath(layout.Types.ConvertAll(type => type.Derived)),
                GesComputedEmitter.UsesSpatial(layout.Types.ConvertAll(type => type.Derived)),
                GesComputedEmitter.UsesIntegers(layout.Types.ConvertAll(type => type.Derived)),
                GesComputedEmitter.UsesTemporal(layout.Types.ConvertAll(type => type.Derived)))));
        return document;
    }

    private static string Name(string name) => GesSwiftEmitter.Keywords.Contains(name) ? "`" + name + "`" : name;

    // Reads a document of any root by its header, so that a host reading files of several kinds needs no switch on names.
    private static void DocumentType(GesSchemaPlanner.Code code, GesModelLayout layout, string name, (string Read, string Set, string Given) documents, string access)
    {
        var open = layout.Roots.Exists(root => GesModelPlanner.ReachesOpen(layout, root));
        code.Line("/// A GES document of one of the model roots of this file, chosen by its header `:Schema(:Name)`.");
        code.Open($"{access}enum {name}: Hashable, Sendable {{");
        foreach (var root in layout.Roots)
        {
            code.Line($"/// A document of `:{root}`.");
            code.Line($"case {Member(root)}({root})");
        }

        code.Blank();
        code.Line("/// Reads GES document text whose header names a model root of this file, as that root's `init(document:)` does.");
        code.Line("/// - Throws: `GesDocumentError` when the text is no document, names no root of this file (`document.schemaMismatch`), or");
        code.Line("///   breaks its schema, with the `document.*` or `wire.*` code, the line, the column and the field path.");
        if (open) SchemasDocumentation(code, "a root");
        code.Open($"{access}init(document text: String{(open ? ", schemas: GesSchemaSet? = nil" : "")}) throws(GesDocumentError) {{");
        var own = $"{documents.Read}{string.Join(", ", layout.Roots.ConvertAll(root => GesSchemaPlanner.Literal(root, true)))}])";
        if (open) ReadGiven(code, own, documents.Given, layout.Roots.ConvertAll(root => Expected(layout.Type(root), root)));
        else code.Line($"let document = try {own}");
        code.Open("do {");
        code.Line("switch document.schema {");
        for (var index = 0; index < layout.Roots.Count; index++)
        {
            var root = layout.Roots[index];
            code.Line(index + 1 < layout.Roots.Count ? $"case {GesSchemaPlanner.Literal(root, true)}: self = .{Member(root)}(try {root}(gesValue: document.value))" : $"default: self = .{Member(root)}(try {root}(gesValue: document.value))");
        }

        code.Line("}");
        code.Close("} catch {");
        code.Line("    throw document.error(for: error)");
        code.Line("}");
        code.Close();
        code.Close();
    }

    // Documents the parameter of an initializer that takes another schema set than the embedded one.
    private static void SchemasDocumentation(GesSchemaPlanner.Code code, string what)
    {
        code.Line("///");
        code.Line("/// `schemas` is the schema set to check against, such as one that `GesSchemaSet(extending:sources:)` builds to add fields; the");
        code.Line($"/// schema sources of this file without it. A set that declares {what} differently than this file is `document.schemaMismatch`.");
    }

    // Reads a document with the set a caller gives, or else with the sources of the file, into the local `document`.
    private static void ReadGiven(GesSchemaPlanner.Code code, string own, string given, List<string> roots)
    {
        code.Line("let document: GesSchemaDocument");
        code.Open("if let schemas {");
        code.Line($"document = try {given}.read(text, schemas, [{string.Join(", ", roots)}])");
        code.Close("} else {");
        code.Line($"    document = try {own}");
        code.Line("}");
    }

    // A root as the check of a given set takes it: its declared name, the name a set looks it up by and its hash.
    private static string Expected(GesModelType type, string holder)
        => $"({GesSchemaPlanner.Literal(type.Declared, true)}, {GesSchemaPlanner.Literal(type.Lookup, true)}, {holder}.schemaHash)";

    // The checks of a schema set that a caller gives to a reader or writer: it must declare the model's schema, or the store's
    // handle type, as this file does, apart from the fields it adds, which no hash holds.
    private static void GivenSets(GesSchemaPlanner.Code code, string name, bool stores)
    {
        code.Line("/// Checks a schema set given in place of the schema sources of this file: only the fields it adds to open schemas may differ.");
        code.Open($"enum {name} {{");
        code.Open("static func read(_ text: String, _ schemas: GesSchemaSet, _ roots: [(name: String, lookup: String, hash: UInt64)]) throws(GesDocumentError) -> GesSchemaDocument {");
        code.Open("for root in roots where (try? schemas.schema(root.lookup))?.hash != root.hash {");
        code.Line("throw GesDocumentError(code: GesSchemaDocument.schemaMismatch, line: 1, column: 1, message: message(\":\" + root.name))");
        code.Close();
        code.Line("return try GesSchemaDocument(text, schemas: schemas, expected: roots.map { $0.name })");
        code.Close();
        code.Blank();
        code.Open("static func check(_ schemas: GesSchemaSet, _ name: String, _ hash: UInt64) throws -> GesSchemaSet {");
        code.Line("guard (try? schemas.schema(name))?.hash == hash else { throw GesApiError.invalidArgument(message(\":\" + name)) }");
        code.Line("return schemas");
        code.Close();
        code.Blank();
        if (stores)
        {
            code.Open("static func handleType(_ schemas: GesSchemaSet, _ name: String, _ own: GesHandleType) throws -> GesHandleType {");
            code.Line("guard let type = try? schemas.handleType(name), type.linkHash == own.linkHash else { throw GesApiError.invalidArgument(message(\"@\" + name)) }");
            code.Line("return type");
            code.Close();
            code.Blank();
        }

        code.Open("static func message(_ name: String) -> String {");
        code.Line("\"The schema set does not declare \\(name) as this generated code does; build it on the set of the generated code.\"");
        code.Close();
        code.Close();
    }

    // The schema sources of this file, parsed when a document is first read.
    private static void DocumentsHolder(GesSchemaPlanner.Code code, GesModelLayout layout, string holder)
    {
        code.Line("/// The schema sources of this file, against which documents are read and printed.");
        code.Open($"enum {holder} {{");
        code.Open("static let set = Result<GesSchemaSet, any Error> {");
        code.Open(GesSchemaPlanner.ParseCall(layout.Builtin, true));
        foreach (var source in layout.Sources)
        {
            code.Open($"GesSchemaSource(name: {GesSchemaPlanner.Literal(source.Name, true)}, text: [");
            foreach (var line in source.Text.Split('\n')) code.Line(GesSchemaPlanner.Literal(line, true) + ",");
            code.Close("].joined(separator: \"\\n\")),");
        }

        code.Close("])");
        code.Close();
        code.Blank();
        code.Open("static func read(_ text: String, _ roots: [String]) throws(GesDocumentError) -> GesSchemaDocument {");
        code.Open("guard let set = try? Self.set.get() else {");
        code.Line("throw GesDocumentError(code: GesSchemaDocument.schemaMismatch, line: 1, column: 1, message: \"The embedded schema sources no longer parse.\")");
        code.Close();
        code.Line("return try GesSchemaDocument(text, schemas: set, expected: roots)");
        code.Close();
        code.Close();
    }

    private static string Member(string pascal) => Name(GesSchemaPlanner.Camel(pascal));

    private static string Label(string pascal) => GesSwiftEmitter.Label(pascal);

    private static string Argument(string pascal) => GesSwiftEmitter.Argument(pascal);

    private static string Parameter(string pascal) => GesSwiftEmitter.Parameter(pascal);

    private static string Given(string pascal) => GesSwiftEmitter.Given(pascal);

    // The read-only properties of the fields a schema lends with `with`.
    private static void Protocol(GesSchemaPlanner.Code code, GesModelLayout layout, GesModelProtocol protocol, string access)
    {
        var refines = protocol.Takes.ConvertAll(name => GesModelPlanner.ProtocolReference(layout, name, swift: true));
        code.Line($"/// The fields of the schema `:{protocol.Name}`, which every model type that takes them unchanged with `with` has.");
        code.Open($"{access}protocol {GesModelPlanner.ProtocolName(layout, protocol.Name, swift: true)}{(refines.Count > 0 ? ": " + string.Join(", ", refines) : "")} {{");
        var first = true;
        foreach (var field in GesModelPlanner.Fields(new GesModelType { Name = protocol.Name, Fields = protocol.Fields }))
        {
            if (!first) code.Blank();
            first = false;
            code.Line($"/// `{field.Field.Name}: {GesModelPlanner.Describe(layout, field.Field)}`.");
            code.Line($"var {Member(field.Base)}: {Type(field.Value)} {{ get }}");
        }

        code.Close();
    }

    private static void Record(GesSchemaPlanner.Code code, GesModelLayout layout, GesModelType type, string access, bool bindings, string? values, GesComputedEmitter computed, (string Read, string Set, string Given)? documents, string? messageValues = null, string? schemas = null)
    {
        if (type.Packed is not null)
        {
            PackedRecord(code, layout, type, access, bindings, values, documents);
            return;
        }

        var fields = GesModelPlanner.Fields(type);
        var key = fields.Find(field => field.Field.Key);
        var names = new List<(string, string)>();
        foreach (var field in fields)
        {
            names.Add((GesSchemaPlanner.Camel(field.Base), "the field " + field.Field.Name));
            Nested(field.Value, names, field.Field.Name);
        }

        if (type.Open) names.Add((GesModelPlanner.AddedName, "the generated member addedFields"));
        if (key is not null && GesSchemaPlanner.Camel(key.Base) != "id") names.Add(("id", "the identity of the key " + key.Field.Name));
        names.Add(("schemaHash", "the generated member schemaHash"));
        // Hashable's requirements: a stored hashValue would satisfy the deprecated requirement in place of the synthesized one.
        names.Add(("hashValue", "the Hashable member hashValue"));
        names.Add(("hash", "the Hashable member hash(into:)"));
        foreach (var constant in type.Constants) names.Add((constant.Name, "the let " + constant.Name));
        GesComputedEmitter.Names(type.Derived, type.Name, swift: true, names);
        if (bindings) names.Add(("externalValue", "the generated member externalValue"));
        if (values is not null)
            foreach (var reserved in new[] { "toGesValue", "toStoredValue", "schemaName" }) names.Add((reserved, "the generated member " + reserved));
        if (documents is not null) names.Add(("document", "the generated member document"));
        if (messageValues is not null)
            foreach (var reserved in new[] { "toMessage", "messageName" }) names.Add((reserved, "the generated member " + reserved));
        if (bindings && fields.Exists(field => field.Field.Name == "fields"))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{type.Name}', the field fields and the generated field fields of its bindings share a name.");
        // The values of the record defaults are held by a class named after the type.
        if ((bindings || values is not null) && fields.Exists(field => field.Field.Default is { Kind: GesSchemaDefaultKind.Record }) && GesModelPlanner.TopLevel(layout, swift: true).Contains(type.Name + "Defaults"))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The record defaults of '{type.Name}' are generated as '{type.Name}Defaults', which hides the top-level type of that name.");
        GesSchemaPlanner.Unique(type.Name, names, GesModelPlanner.TopLevel(layout, swift: true));

        code.Line(type.Kind == GesSchemaKind.Message
            ? $"/// The model of the message `{type.Declared}`: its arguments and a Boolean per tag, a plain value that is never encoded."
            : $"/// The model of the schema `:{type.Name}`: a plain value that is never encoded.");
        var adopted = string.Concat(GesModelPlanner.Adopted(layout, type, swift: true).ConvertAll(name => ", " + name)) + (type.Kind == GesSchemaKind.Message ? ", GesMessageModel" : values is not null ? ", GesModel" : "");
        code.Open($"{access}struct {type.Name}: Hashable, Sendable, Codable{(key is null ? "" : ", Identifiable")}{adopted} {{");
        code.Line(type.Kind == GesSchemaKind.Message
            ? $"/// The hash of the message `{type.Declared}`, which wire code of it carries too; a test that compares it notices stale generated code."
            : $"/// The hash of the schema `:{type.Name}`, which wire records of it carry too; a test that compares it notices stale generated code.");
        code.Line($"{access}static let schemaHash: UInt64 = 0x{GesSchemaLayoutJson.Hex(type.Hash)}");
        if (type.Kind == GesSchemaKind.Message) MessageIdentity(code, type, access);
        else if (values is not null)
        {
            code.Line($"/// The name of the schema `:{type.Name}`, which a resolver that answers this model names.");
            code.Line($"{access}static let schemaName = {GesSchemaPlanner.Literal(type.Declared, true)}");
        }
        GesSwiftEmitter.Lets(code, type.Constants, access, null);
        if (fields.Count > 0 || type.Open) code.Blank();
        var first = true;
        foreach (var field in fields)
        {
            if (!first) code.Blank();
            first = false;
            code.Line($"/// `{field.Field.Name}: {GesModelPlanner.Describe(layout, field.Field)}`.");
            code.Line($"{access}var {Member(field.Base)}: {Type(field.Value)}");
        }

        // An open schema's added fields are one more member, a free Map after the declared fields.
        var members = GesModelPlanner.Members(type, fields);
        if (type.Open)
        {
            if (!first) code.Blank();
            code.Line("/// The fields that the schema of this file does not declare, by name: those that `extend schema` adds in the schema set a value was read");
            code.Line("/// with. A record is a normalized Record of its schema. Writing puts them back; the name of a declared field traps there.");
            code.Line($"{access}var addedFields: GesDataMap");
        }

        if (key is not null && GesSchemaPlanner.Camel(key.Base) != "id")
        {
            code.Blank();
            code.Line($"/// The key `{key.Field.Name}`, which identifies the record in a keyed list.");
            code.Line($"{access}var id: {Type(key.Value)} {{ self.{Member(key.Base)} }}");
        }

        computed.Members(code, type.Name, type.Derived, access.TrimEnd());

        code.Blank();
        var siblings = fields.Exists(field => GesModelPlanner.Sibling(fields, field) is not null);
        code.Line($"/// Creates a record from its fields; an absent value defaults to nil, a list to empty and a field with a default to it{(siblings ? ", where nil takes the field it names" : "")}.");
        var parameters = new List<string>();
        foreach (var field in members)
            parameters.Add(GesModelPlanner.Sibling(members, field) is null
                ? $"{Parameter(field.Base)}: {Type(field.Value)}{(field.Field.Default is { } fallback ? " = " + Native(layout, field.Value, fallback) : Default(field.Value))}"
                : $"{Parameter(field.Base)}: {Plain(field.Value)}? = nil");
        code.Open($"{access}init({string.Join(", ", parameters)}) {{");
        foreach (var index in GesModelPlanner.ReadOrder(members))
        {
            var field = members[index];
            var sibling = GesModelPlanner.Sibling(members, field);
            code.Line($"self.{Member(field.Base)} = {Given(field.Base)}{(sibling is { } named ? " ?? self." + Member(members[named].Base) : "")}");
        }

        code.Close();
        if (type.Open) OpenCodable(code, type, fields, access);
        if (bindings)
        {
            code.Blank();
            code.Line($"/// The record as the external value `:{type.Name}` of ``GesTypes``; scripts read its fields as this copy holds them.");
            code.Line($"{access}func externalValue() -> GesValue {{ .external(GesTypes.{type.Name}__Value(self)) }}");
            code.Blank();
            code.Line($"/// Reads a `:{type.Name}` that a script holds, or fails for another value.");
            code.Open($"{access}init?(externalValue value: GesValue) {{");
            code.Line($"guard let held = value.externalValue as? GesTypes.{type.Name}__Value else {{ return nil }}");
            code.Line("self = held.record");
            code.Close();
        }

        if (values is not null)
        {
            code.Blank();
            code.Line("/// The record as a plain GES Record of its fields, as `GesSchemaValues` decodes the bytes of the record, with the");
            code.Line("/// computed fields at every depth: a lazy Record over a copy of the record taken now.");
            code.Line($"{access}func toGesValue() -> GesValue {{ {values}.lazyValue(self) }}");
            code.Blank();
            StoredValue(code, values, access);
            code.Blank();
            code.Line("/// Reads a Record of this schema, or a Map of only its fields, as `GesSchemaValues` encodes it.");
            code.Line("/// - Throws: `GesWireError` with `wire.typeMismatch` at the path of a field that does not convert.");
            code.Line($"{access}init(gesValue value: GesValue) throws(GesWireError) {{ self = try {values}.read{type.Name}(value, \"\") }}");
            foreach (var conversion in type.Conversions)
            {
                code.Blank();
                code.Line($"/// Narrows a `:{conversion.Source}` to this projection: every taken field along its path, absent where an optional Record");
                code.Line("/// on the path is absent. It never fails, since the source holds valid values.");
                code.Line($"{access}init(_ source: {layout.Type(conversion.Source).Space}{conversion.Source}) {{ self = {values}.{type.Name}__From__{conversion.Source}(source) }}");
            }
        }

        if (documents is not null)
        {
            code.Blank();
            code.Line($"/// Reads a record from GES document text with the header `:Schema(:{type.Name})`: the document is checked against the schema");
            code.Line("/// sources of this file, and fields it leaves out take their defaults. Reading allocates and does no file I/O.");
            code.Line("/// - Throws: `GesDocumentError` when the text is no document, names another schema (`document.schemaMismatch`), or breaks the");
            code.Line("///   schema, with the `document.*` or `wire.*` code, the line, the column and the field path.");
            var open = GesModelPlanner.ReachesOpen(layout, type.Name);
            var own = $"{documents.Value.Read}{GesSchemaPlanner.Literal(type.Declared, true)}])";
            if (open) SchemasDocumentation(code, $"`:{type.Name}`");
            code.Open($"{access}init(document text: String{(open ? ", schemas: GesSchemaSet? = nil" : "")}) throws(GesDocumentError) {{");
            if (open) ReadGiven(code, own, documents.Value.Given, [Expected(type, "Self")]);
            else code.Line($"let document = try {own}");
            code.Open("do {");
            code.Line("self = try Self(gesValue: document.value)");
            code.Close("} catch {");
            code.Line("    throw document.error(for: error)");
            code.Line("}");
            code.Close();
            Document(code, type, access, documents.Value.Set, open ? documents.Value.Given : null);
        }

        if (messageValues is not null) MessageConversions(code, type, access, messageValues, schemas!);
        foreach (var field in fields) Declarations(code, field.Value, access);
        code.Close();
    }

    // The coded form of an open schema's model: the one the compiler synthesizes for its fields, with `addedFields` only where it holds
    // any, so that the form without them is that of a schema that is not open; an added name of a declared field does not decode.
    private static void OpenCodable(GesSchemaPlanner.Code code, GesModelType type, List<GesModelPlanField> fields, string access)
    {
        code.Blank();
        code.Open("private enum __CodingKeys: String, Swift.CodingKey {");
        foreach (var field in fields) code.Line($"case {Member(field.Base)}");
        code.Line("case addedFields");
        code.Close();
        code.Blank();
        code.Line("/// Decodes the fields by name; `addedFields` may be left out.");
        code.Open($"{access}init(from decoder: any Swift.Decoder) throws {{");
        code.Line("let container = try decoder.container(keyedBy: __CodingKeys.self)");
        foreach (var field in fields)
            code.Line($"self.{Member(field.Base)} = try container.{(field.Value.Nullable ? "decodeIfPresent" : "decode")}({Plain(field.Value)}.self, forKey: .{Member(field.Base)})");
        code.Line("let added = try container.decodeIfPresent(GesDataMap.self, forKey: .addedFields) ?? .empty");
        var declared = fields.ConvertAll(field => GesSchemaPlanner.Literal(field.Field.Name, true));
        foreach (var field in type.Computed) declared.Add(GesSchemaPlanner.Literal(field.Name, true));
        if (declared.Count > 0)
        {
            code.Open($"if let name = [{string.Join(", ", declared)}].first(where: {{ added.containsKey($0) }}) {{");
            code.Line("throw Swift.DecodingError.dataCorruptedError(forKey: .addedFields, in: container, debugDescription: \"The added field \\(name) takes the name of a field that the schema declares.\")");
            code.Close();
        }

        code.Line("self.addedFields = added");
        code.Close();
        code.Blank();
        code.Line("/// Encodes the fields by name, and `addedFields` where it holds any.");
        code.Open($"{access}func encode(to encoder: any Swift.Encoder) throws {{");
        code.Line("var container = encoder.container(keyedBy: __CodingKeys.self)");
        foreach (var field in fields)
            code.Line($"try container.{(field.Value.Nullable ? "encodeIfPresent" : "encode")}(self.{Member(field.Base)}, forKey: .{Member(field.Base)})");
        code.Line("if self.addedFields.length > 0 { try container.encode(self.addedFields, forKey: .addedFields) }");
        code.Close();
    }

    // A packed type that wire code declares itself, without conversions, as the model code of the same schema declares it. A
    // wire root's members extend it, so its fields must not take their names, nor `toValue` with `--values`.
    internal static void PackedType(GesSchemaPlanner.Code code, GesModelLayout layout, string name, string access, bool root, bool values)
    {
        string[] members = !root ? [] : values ? [.. PackedWireMembers, "toValue"] : PackedWireMembers;
        PackedRecord(code, layout, layout.Types.Find(candidate => candidate.Name == name)!, access, false, null, null, members);
    }

    // The members that the wire code of a packed root adds to its type; `schemaHash` and `init` are the model's own.
    private static readonly string[] PackedWireMembers =
        ["bindingHash", "maxByteCount", "write", "encodedByteCount", "encoded", "read", "wireEquals", "copy", "quantize", "writeDelta", "deltaEncodedByteCount", "deltaEncoded", "readDelta"];

    // A packed schema's model: a struct whose one stored property is its word, with a property per field at its bits, so that
    // `MemoryLayout<T>.stride` is the word's size and a list of them is a dense array; wire code of the schema holds the same
    // word. Hashable and equality compare the word; Codable writes the fields by name.
    private static void PackedRecord(GesSchemaPlanner.Code code, GesModelLayout layout, GesModelType type, string access, bool bindings, string? values, (string Read, string Set, string Given)? documents, string[]? wireMembers = null)
    {
        var fields = GesModelPlanner.Fields(type);
        var wire = type.Packed!.Type(type.Name);
        var raw = GesSwiftEmitter.PackedRaw(wire.PackedWidth);
        var names = new List<(string, string)>();
        foreach (var field in fields)
        {
            names.Add((GesSchemaPlanner.Camel(field.Base), "the field " + field.Field.Name));
            names.Add(("fits" + field.Base, "the generated member fits" + field.Base));
            Nested(field.Value, names, field.Field.Name);
        }

        foreach (var reserved in new[] { "schemaHash", "bits", "rawValue", "isValid", "hashValue", "hash" }) names.Add((reserved, "the generated member " + reserved));
        foreach (var reserved in wireMembers ?? []) names.Add((reserved, "the wire member " + reserved));
        foreach (var constant in type.Constants) names.Add((constant.Name, "the let " + constant.Name));
        if (bindings) names.Add(("externalValue", "the generated member externalValue"));
        if (values is not null)
            foreach (var reserved in new[] { "toGesValue", "toStoredValue", "schemaName" }) names.Add((reserved, "the generated member " + reserved));
        if (documents is not null) names.Add(("document", "the generated member document"));
        if (bindings && fields.Exists(field => field.Field.Name == "fields"))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{type.Name}', the field fields and the generated field fields of its bindings share a name.");
        if ((bindings || values is not null) && fields.Exists(field => field.Field.Default is { Kind: GesSchemaDefaultKind.Record }) && GesModelPlanner.TopLevel(layout, swift: true).Contains(type.Name + "Defaults"))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The record defaults of '{type.Name}' are generated as '{type.Name}Defaults', which hides the top-level type of that name.");
        GesSchemaPlanner.Unique(type.Name, names, GesModelPlanner.TopLevel(layout, swift: true));

        var bits = GesCSharpEmitter.PackedLayout(type.Packed, wire);
        var packed = new List<GesCSharpEmitter.PackedField>();
        for (var index = 0; index < fields.Count; index++)
        {
            var value = fields[index].Value;
            var nestedRaw = value.Kind == GesModelKind.Schema ? GesSwiftEmitter.PackedRaw(type.Packed.Type(value.Model.Schema).PackedWidth) : null;
            packed.Add(new GesCSharpEmitter.PackedField(bits[index].Field, bits[index].Shift, bits[index].Width, fields[index].Base, Plain(value), nestedRaw));
        }

        var width = wire.PackedWidth.ToString(System.Globalization.CultureInfo.InvariantCulture);
        code.Line($"/// The model of the packed schema `:{type.Name}`: one {width}-bit word, whose fields lie at their bits from the least significant");
        code.Line("/// bit in declared order, as the record's wire bytes hold them.");
        var adopted = string.Concat(GesModelPlanner.Adopted(layout, type, swift: true).ConvertAll(name => ", " + name)) + (values is not null && type.Kind != GesSchemaKind.Message ? ", GesModel" : "");
        code.Open($"{access}struct {type.Name}: Hashable, Sendable, Codable{adopted} {{");
        code.Line($"/// The hash of the schema `:{type.Name}`, which wire records of it carry too; a test that compares it notices stale generated code.");
        code.Line($"{access}static let schemaHash: UInt64 = 0x{GesSchemaLayoutJson.Hex(type.Hash)}");
        if (values is not null && type.Kind != GesSchemaKind.Message)
        {
            code.Line($"/// The name of the schema `:{type.Name}`, which a resolver that answers this model names.");
            code.Line($"{access}static let schemaName = {GesSchemaPlanner.Literal(type.Declared, true)}");
        }
        code.Blank();
        code.Line("/// The bits that the fields take, those of the record on the wire; the word's other bits are zero.");
        code.Line($"{access}static let bits = {wire.PackedBits.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        GesSwiftEmitter.Lets(code, type.Constants, access, null);
        code.Blank();
        code.Line("/// The word, whose first `bits` bits, written little-endian, are the record's wire bytes.");
        code.Line($"{access}private(set) var rawValue: {raw}");
        code.Blank();
        code.Line("/// Takes a word whose validity is known, without checking it; an invalid word gives values outside their fields.");
        code.Line($"{access}init(uncheckedRawValue rawValue: {raw}) {{ self.rawValue = rawValue }}");
        code.Blank();
        code.Line("/// Reads a word from foreign data, checked as decoding checks it, or fails when the word is not valid.");
        code.Open($"{access}init?(rawValue: {raw}) {{");
        code.Line("guard Self.isValid(rawValue) else { return nil }");
        code.Line("self.rawValue = rawValue");
        code.Close();
        code.Blank();
        code.Line("/// Whether a word holds a valid value in every field: an index within its range or tag set and zero bits above `bits`.");
        var checks = GesSwiftEmitter.PackedChecks(packed);
        if (wire.PackedBits < wire.PackedWidth) checks.Insert(0, $"UInt64(rawValue) >> {wire.PackedBits.ToString(System.Globalization.CultureInfo.InvariantCulture)} == 0");
        code.Line($"{access}static func isValid(_ rawValue: {raw}) -> Bool {{ {(checks.Count == 0 ? "true" : string.Join(" && ", checks))} }}");
        if (fields.Count > 0)
        {
            code.Blank();
            var siblings = fields.Exists(field => GesModelPlanner.Sibling(fields, field) is not null);
            code.Line($"/// Creates a record from its fields; a field with a default defaults to it{(siblings ? ", where nil takes the field it names" : "")}. A value outside its field traps.");
            var parameters = new List<string>();
            foreach (var field in fields)
                parameters.Add(GesModelPlanner.Sibling(fields, field) is null
                    ? $"{Parameter(field.Base)}: {Type(field.Value)}{(field.Field.Default is { } fallback ? " = " + Native(layout, field.Value, fallback) : "")}"
                    : $"{Parameter(field.Base)}: {Plain(field.Value)}? = nil");
            code.Open($"{access}init({string.Join(", ", parameters)}) {{");
            code.Line("rawValue = 0");
            foreach (var index in GesModelPlanner.ReadOrder(fields))
            {
                var field = fields[index];
                var sibling = GesModelPlanner.Sibling(fields, field);
                code.Line($"self.{Member(field.Base)} = {Given(field.Base)}{(sibling is { } named ? " ?? self." + Member(fields[named].Base) : "")}");
            }

            code.Close();
        }

        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var tags = field.Value.Model.Tags.ConvertAll(Name);
            code.Blank();
            code.Line($"/// `{field.Field.Name}: {GesModelPlanner.Describe(layout, field.Field)}`. A value set outside the field traps.");
            code.Open($"{access}var {Member(field.Base)}: {Type(field.Value)} {{");
            GesSwiftEmitter.PackedAccessors(code, packed[index], raw, field.Base, tags);
            code.Close();
            if (GesSwiftEmitter.PackedFits(packed[index]) is { } fits)
            {
                code.Blank();
                code.Line($"/// Whether a value fits `{field.Field.Name}`, so that setting it does not trap.");
                code.Line($"{access}static func fits{field.Base}(_ value: {Type(field.Value)}) -> Bool {{ {fits} }}");
            }
        }

        code.Blank();
        // An enum without cases cannot have a raw type.
        code.Open(fields.Count == 0 ? "private enum __CodingKeys: Swift.CodingKey {" : "private enum __CodingKeys: String, Swift.CodingKey {");
        foreach (var field in fields) code.Line($"case {Member(field.Base)} = {GesSchemaPlanner.Literal(field.Field.Name, true)}");
        code.Close();
        code.Blank();
        code.Line("/// Decodes the fields by name and checks each as its setter does.");
        code.Open($"{access}init(from decoder: any Swift.Decoder) throws {{");
        code.Line(fields.Count == 0 ? "_ = try decoder.container(keyedBy: __CodingKeys.self)" : "let container = try decoder.container(keyedBy: __CodingKeys.self)");
        code.Line("rawValue = 0");
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var local = Field(index);
            code.Line($"let {local} = try container.decode({Type(field.Value)}.self, forKey: .{Member(field.Base)})");
            if (GesSwiftEmitter.PackedFits(packed[index]) is not null)
                code.Line($"guard Self.fits{field.Base}({local}) else {{ throw Swift.DecodingError.dataCorruptedError(forKey: .{Member(field.Base)}, in: container, debugDescription: \"Outside the range of {field.Field.Name}.\") }}");
            code.Line($"self.{Member(field.Base)} = {local}");
        }

        code.Close();
        code.Blank();
        code.Line("/// Encodes the fields by name.");
        code.Open($"{access}func encode(to encoder: any Swift.Encoder) throws {{");
        code.Line(fields.Count == 0 ? "_ = encoder.container(keyedBy: __CodingKeys.self)" : "var container = encoder.container(keyedBy: __CodingKeys.self)");
        foreach (var field in fields) code.Line($"try container.encode(self.{Member(field.Base)}, forKey: .{Member(field.Base)})");
        code.Close();
        if (bindings)
        {
            code.Blank();
            code.Line($"/// The record as the external value `:{type.Name}` of ``GesTypes``; scripts read its fields as this copy holds them.");
            code.Line($"{access}func externalValue() -> GesValue {{ .external(GesTypes.{type.Name}__Value(self)) }}");
            code.Blank();
            code.Line($"/// Reads a `:{type.Name}` that a script holds, or fails for another value.");
            code.Open($"{access}init?(externalValue value: GesValue) {{");
            code.Line($"guard let held = value.externalValue as? GesTypes.{type.Name}__Value else {{ return nil }}");
            code.Line("self = held.record");
            code.Close();
        }

        if (values is not null)
        {
            code.Blank();
            code.Line("/// The record as a plain GES Record of its fields, as `GesSchemaValues` decodes the bytes of the record; a List of many");
            code.Line("/// packed records is faster through their words. It holds the computed fields at every depth: a lazy Record over a");
            code.Line("/// copy of the record taken now.");
            code.Line($"{access}func toGesValue() -> GesValue {{ {values}.lazyValue(self) }}");
            code.Blank();
            StoredValue(code, values, access);
            code.Blank();
            code.Line("/// Reads a Record of this schema, or a Map of only its fields, as `GesSchemaValues` encodes it.");
            code.Line("/// - Throws: `GesWireError` with `wire.typeMismatch` at the path of a field that does not convert.");
            code.Line($"{access}init(gesValue value: GesValue) throws(GesWireError) {{ self = try {values}.read{type.Name}(value, \"\") }}");
            foreach (var conversion in type.Conversions)
            {
                code.Blank();
                code.Line($"/// Narrows a `:{conversion.Source}` to this projection: every taken field along its path, absent where an optional Record");
                code.Line("/// on the path is absent. It never fails, since the source holds valid values.");
                code.Line($"{access}init(_ source: {layout.Type(conversion.Source).Space}{conversion.Source}) {{ self = {values}.{type.Name}__From__{conversion.Source}(source) }}");
            }
        }

        if (documents is not null)
        {
            code.Blank();
            code.Line($"/// Reads a record from GES document text with the header `:Schema(:{type.Name})`, as the records of this file do.");
            code.Line("/// - Throws: `GesDocumentError` when the text is no document, names another schema or breaks the schema.");
            code.Open($"{access}init(document text: String) throws(GesDocumentError) {{");
            code.Line($"let document = try {documents.Value.Read}{GesSchemaPlanner.Literal(type.Declared, true)}])");
            code.Open("do {");
            code.Line("self = try Self(gesValue: document.value)");
            code.Close("} catch {");
            code.Line("    throw document.error(for: error)");
            code.Line("}");
            code.Close();
            Document(code, type, access, documents.Value.Set);
        }

        foreach (var field in fields) Declarations(code, field.Value, access);
        code.Close();
    }

    // The nested types that a model value declares, which the wire code's conversion checks against the wire namespace too.
    internal static void Nested(GesModelPlanValue value, List<(string, string)> names, string field)
    {
        if (value.Nested.Length > 0 && !value.Beside) names.Add((value.Nested, GesSchemaPlanner.NestedTypeOrigin + "of the field " + field));
        if (value.Element is not null) Nested(value.Element, names, field);
        foreach (var alternative in value.Alternatives) Nested(alternative, names, field);
    }

    // A literal default as a native value.
    // A record calls the memberwise initializer of its model with the fields the literal names.
    // Outside its record, `owner` names a closed Tag that fills a List through the record.
    private static string Native(GesModelLayout layout, GesModelPlanValue value, GesLayoutDefault fallback, string? owner = null) => fallback.Kind switch
    {
        _ when GesModelPlanner.Fill(value, fallback)
            => $"(0..<{value.Model.Max!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}).map {{ _ -> {(owner is not null && value.Element!.Kind == GesModelKind.Tag && value.Element.ClosedTag ? NestedReference(value.Element, owner) : Type(value.Element!))} in {Native(layout, value.Element!, fallback)} }}",
        GesSchemaDefaultKind.Boolean => fallback.Boolean ? "true" : "false",
        GesSchemaDefaultKind.Tag when value.ClosedTag => "." + Name(fallback.Value),
        // A date and time default is its canonical text, which the type reads.
        GesSchemaDefaultKind.Text when value.Kind == GesModelKind.Temporal => $"{Plain(value)}({GesSchemaPlanner.Literal(fallback.Value, true)})!",
        GesSchemaDefaultKind.Tag or GesSchemaDefaultKind.Text => GesSchemaPlanner.Literal(fallback.Value, true),
        GesSchemaDefaultKind.Record => $"{Plain(value)}({string.Join(", ", GesModelPlanner.Entries(layout, value, fallback).ConvertAll(entry => $"{Argument(entry.Field.Base)}: {Native(layout, entry.Field.Value, entry.Value)}"))})",
        GesSchemaDefaultKind.Empty => value.Kind is GesModelKind.Map or GesModelKind.Values ? ".empty" : "[]",
        _ => GesModelPlanner.Number(value, fallback)
    };

    // The GES value that a field left out of a Record or Map takes: its literal default, the value read for the sibling it
    // names, or else `missing`.
    // A record default reads the value that `defaults` built once for the field.
    private static string Held(GesModelLayout layout, List<GesModelPlanField> fields, int index, string owner, string support, string defaults, Func<int, string> sibling, string missing)
    {
        var field = fields[index];
        var key = $"fields.get({GesSchemaPlanner.Literal(field.Field.Name, true)})";
        return field.Field.Default switch
        {
            null => missing,
            { Kind: GesSchemaDefaultKind.Field } => $"{key} ?? {sibling(GesModelPlanner.Sibling(fields, field)!.Value)}",
            { Kind: GesSchemaDefaultKind.Tag } fallback when !GesModelPlanner.Fill(field.Value, fallback) => $"{key} ?? {support}.tag({GesSchemaPlanner.Literal(fallback.Value, true)})",
            { Kind: GesSchemaDefaultKind.Record } => $"{key} ?? {defaults}.{Member(field.Base)}",
            { Kind: GesSchemaDefaultKind.Empty } => $"{key} ?? {(field.Value.Kind == GesModelKind.Map ? "GesDataMap.empty.toValue()" : ".list([])")}",
            { } fallback => $"{key} ?? {Encode(field.Value, owner, Native(layout, field.Value, fallback, owner), "", support, false, true)}"
        };
    }

    // A field's GES value inline, following defaults to siblings; `.nothing` when no value or default is left.
    private static string Inline(GesModelLayout layout, List<GesModelPlanField> fields, int index, string owner, string support, string defaults)
        => Held(layout, fields, index, owner, support, defaults, sibling => Inline(layout, fields, sibling, owner, support, defaults), $"fields.get({GesSchemaPlanner.Literal(fields[index].Field.Name, true)}) ?? .nothing");

    // The GES values of a type's record defaults in an enum of their own, built once on first use, so that a left-out record
    // field neither creates a model nor encodes one on every read.
    private static void Defaults(GesSchemaPlanner.Code code, GesModelLayout layout, List<GesModelPlanField> fields, string name, string owner, string support)
    {
        var records = fields.FindAll(field => field.Field.Default is { Kind: GesSchemaDefaultKind.Record });
        if (records.Count == 0) return;
        code.Line($"/// The values of the record defaults of `:{owner}`, built once; immutable, so sharing them across threads is safe.");
        code.Open($"private enum {name} {{");
        foreach (var field in records)
            code.Line($"nonisolated(unsafe) static let {Member(field.Base)}: GesValue = {Encode(field.Value, owner, Native(layout, field.Value, field.Field.Default!), "", support, false, true)}");
        code.Close();
        code.Blank();
    }

    private static string Default(GesModelPlanValue value) => value.Nullable ? " = nil"
        : value.Kind is GesModelKind.List or GesModelKind.Dice or GesModelKind.Bytes or GesModelKind.Flags ? " = []"
        : value.Kind == GesModelKind.HandleMap ? " = [:]"
        : value.Kind == GesModelKind.Values ? " = .empty"
        : value.Kind == GesModelKind.HandlerSet ? " = .empty"
        : value.Kind == GesModelKind.Dependent ? " = .nothing"
        : "";

    internal static string Type(GesModelPlanValue value) => Plain(value) + (value.Nullable ? "?" : "");

    // The type of an integer: an Int where both bounds are literals within Int32, so that it holds every value on a 32-bit
    // platform too, and an Int64 otherwise (specs/Schemas.md#integer-types).
    internal static string Integer(GesModelPlanValue value) => GesModelPlanner.WideInteger(value) ? "Int64" : "Int";

    private static string Plain(GesModelPlanValue value) => value.Kind switch
    {
        GesModelKind.Boolean => "Bool",
        GesModelKind.Number => value.Model.Integer ? Integer(value) : "Double",
        GesModelKind.Tag => value.ClosedTag ? Nested(value) : "String",
        GesModelKind.Text => "String",
        GesModelKind.Bytes => "[UInt8]",
        GesModelKind.List => $"[{Type(value.Element!)}]",
        GesModelKind.Values => "GesDataList",
        GesModelKind.Map => "GesDataMap",
        GesModelKind.TypeValue => "GesTypeReference",
        GesModelKind.Handler => "GesMessageSignature",
        GesModelKind.HandlerSet => "GesHandlerSet",
        GesModelKind.Dependent => "GesDataValue",
        GesModelKind.Dice => "[Int]",
        GesModelKind.Point => "GesPoint",
        GesModelKind.Vector => "GesVector",
        GesModelKind.Box => "GesBox",
        GesModelKind.Poly => "GesPoly",
        GesModelKind.Disc => "GesDisc",
        GesModelKind.Temporal => GesTemporalPlan.TypeName(value.Model.Temporal),
        GesModelKind.Schema => value.Model.Space + value.Model.Schema,
        GesModelKind.Handle => value.Model.Space + GesModelPlanner.HandleName(value.Model.Handle),
        GesModelKind.HandleMap => $"[{Plain(value.Key!)}: {Type(value.Element!)}]",
        GesModelKind.Failure => value.HasDetails ? $"GesModelFailure<{Type(value.Alternatives[0])}, {Plain(value.Alternatives[1])}>" : Type(value.Alternatives[0]),
        _ => Nested(value)
    };

    // A nested type, or a named tag set or union, in the namespace of another generation that declares it.
    private static string Nested(GesModelPlanValue value) => (value.TagSet.Length > 0 ? value.Model.Space : value.InUnion ? value.Space + value.Holder : value.OwnerSpace) + value.Nested;

    // A nested type as code outside its record names it: through its record, or beside the records.
    private static string NestedReference(GesModelPlanValue value, string owner)
        => value.TagSet.Length > 0 ? value.Model.Space + value.TagSet : value.InUnion ? value.Space + value.Holder + value.Nested : (value.OwnerSpace ?? owner + ".") + value.Nested;

    // A closed Tag's enum, nested in its record or, for a named tag set, declared once beside the records.
    private static void TagEnum(GesSchemaPlanner.Code code, string name, List<string> tags, string access, string summary)
    {
        code.Line(summary);
        code.Open($"{access}enum {name}: String, Hashable, Sendable, Codable, CaseIterable{TagProtocol(tags.Count)} {{");
        foreach (var tag in tags)
        {
            code.Line($"/// The tag `#{tag}`.");
            code.Line($"case {Name(tag)}");
        }

        Ordinal(code, tags.ConvertAll(Name), access, "tag");
        code.Close();
    }

    // The protocol of the enums whose sets fit one word, as GesTagSet holds them.
    private static string TagProtocol(int count) => count <= 64 ? ", GesTag" : "";

    // The place of a text-backed enum's case in declared order and the hash by it: the synthesized hash would take the text.
    // A switch over the cases compiles to their discriminator, and the narrowest integer is the cheapest to hash.
    private static void Ordinal(GesSchemaPlanner.Code code, List<string> cases, string access, string noun)
    {
        code.Blank();
        code.Line($"/// The {noun}'s place in declared order, from 0. It changes when the schema's declaration is reordered, so never store it.");
        code.Open($"{access}var ordinal: {GesSwiftEmitter.Underlying(cases.Count)} {{");
        code.Line("switch self {");
        for (var index = 0; index < cases.Count; index++) code.Line($"case .{cases[index]}: return {index}");
        code.Line("}");
        code.Close();
        code.Blank();
        code.Line("/// Hashes the place in declared order instead of the text.");
        code.Open($"{access}func hash(into hasher: inout Hasher) {{");
        code.Line("hasher.combine(ordinal)");
        code.Close();
    }

    // The nested types of a value, in its record; those of a named union, beside the records in the unit of that union.
    private static void Declarations(GesSchemaPlanner.Code code, GesModelPlanValue value, string access, string? union = null)
    {
        if (value.InUnion && (union is null || (value.Union.Length > 0 && value.Union != union))) return;
        var top = value.Union.Length > 0 && value.Union == union;
        if (value.ClosedTag)
        {
            if (value.TagSet.Length > 0) return;
            code.Blank();
            TagEnum(code, value.Nested, value.Model.Tags, access, "/// The tags, in declared order; the raw value is the tag's name.");
        }
        else if (value.Kind == GesModelKind.Flags)
        {
            GesSwiftEmitter.FlagsDeclaration(code, value.Nested, value.Model.Tags, access);
        }
        else if (value.Kind == GesModelKind.Union)
        {
            var cases = new List<(string, string)>();
            foreach (var alternative in value.Alternatives) cases.Add((GesSchemaPlanner.Camel(alternative.Label), "the alternative " + alternative.Label));
            GesSchemaPlanner.Unique(value.Nested, cases);
            if (!top) code.Blank();
            code.Line(top ? $"/// The union `:{value.Union}`: its alternatives in declared order." : "/// The alternatives, in declared order.");
            code.Open($"{access}enum {value.Nested}: Hashable, Sendable, Codable {{");
            foreach (var alternative in value.Alternatives)
            {
                code.Line($"/// The alternative `:{alternative.Label}`.");
                code.Line($"case {Member(alternative.Label)}({Type(alternative)})");
            }

            if (top) foreach (var alternative in value.Alternatives) Declarations(code, alternative, access, union);
            code.Close();
            if (!top) foreach (var alternative in value.Alternatives) Declarations(code, alternative, access, union);
        }
        else if (value.Kind == GesModelKind.Failure) Declarations(code, value.Alternatives[0], access, union);
        else if (value.Element is not null) Declarations(code, value.Element, access, union);
    }

    private static string Unit(string unit) => "." + unit;

    // Converts a native value to a GES value; a plain value holds nested records as Records rather than as external values.
    // `helper` declares the conversions of the file's unions and Flags, `support` the conversions that both share. `stored` names
    // the Boolean that chooses a nested record's stored value, without computed fields, in a plain value; null gives the full value.
    private static string Encode(GesModelPlanValue value, string owner, string expression, string helper, string support, bool nullable = true, bool plain = false, string? stored = null)
    {
        if (nullable && value.Nullable) return $"{support}.present({expression}, {{ {Encode(value, owner, "$0", helper, support, false, plain, stored)} }})";
        return value.Kind switch
        {
            GesModelKind.Boolean => $".boolean({expression})",
            GesModelKind.Number when value.Model.Type == "Percentage" => $".percentage({expression})",
            GesModelKind.Number when value.Model.Integer && GesModelPlanner.WideInteger(value) => $".integer({expression}, unit: {Unit(value.Model.Unit)})",
            GesModelKind.Number when value.Model.Integer => $".integer(Int64({expression}), unit: {Unit(value.Model.Unit)})",
            GesModelKind.Number => $".float({expression}, unit: {Unit(value.Model.Unit)})",
            GesModelKind.Text => $".text({expression})",
            GesModelKind.Bytes => $".bytes({expression})",
            GesModelKind.Tag when value.ClosedTag => $"{support}.tag({expression})",
            GesModelKind.Tag => $"{support}.tag({expression})",
            GesModelKind.List => $".list({expression}.map {{ {Encode(value.Element!, owner, "$0", helper, support, plain: plain, stored: stored)} }})",
            GesModelKind.Dice => $"{support}.dice({expression})",
            GesModelKind.Values or GesModelKind.Map or GesModelKind.HandlerSet or GesModelKind.Dependent => $"{expression}.toValue()",
            GesModelKind.TypeValue => $".type({expression})",
            GesModelKind.Handler => $".handler({expression})",
            GesModelKind.Point or GesModelKind.Vector or GesModelKind.Box or GesModelKind.Poly or GesModelKind.Disc => $"{expression}.value(unit: {Unit(value.Model.Unit)})",
            GesModelKind.Temporal => $".{GesTemporalPlan.Camel(value.Model.Temporal)}({expression})",
            // The values enum gives a nested record as its eager Record, not as a lazy one.
            GesModelKind.Schema when plain && stored is not null => $"{helper}.value({expression}, stored: {stored})",
            GesModelKind.Schema => plain ? $"{expression}.toGesValue()" : $"{expression}.externalValue()",
            GesModelKind.Handle => $"{expression}.toValue(versioned: {(value.Model.Versioned ? "true" : "false")})",
            GesModelKind.HandleMap => $"{support}.handleMap({expression}, {{ $0.toValue(versioned: false) }}, {{ {Encode(value.Element!, owner, "$0", helper, support, plain: plain, stored: stored)} }})",
            GesModelKind.Failure when value.HasDetails => $"{support}.failure({Encode(value.Alternatives[0], owner, expression + ".tag", helper, support)}, "
                + $"{Encode(value.Alternatives[1], owner, expression + ".details", helper, support, plain: plain, stored: stored)})",
            GesModelKind.Failure => $"{support}.failure({Encode(value.Alternatives[0], owner, expression, helper, support)})",
            _ when plain && stored is not null && value.HoldsSchema => $"{helper}.value({expression}, stored: {stored})",
            _ => $"{helper}.value({expression})"
        };
    }

    // Converts a GES value to a native value, or nil when it does not convert.
    private static string Decode(GesModelPlanValue value, string owner, string expression, string helper, string support, bool nullable = true, bool plain = false)
    {
        if (nullable && value.Nullable) return $"{support}.optional{(value.TakesFailure ? "OrFailure" : "")}({expression}, {{ {Decode(value, owner, "$0", helper, support, false, plain)} }})";
        return value.Kind switch
        {
            GesModelKind.Boolean => $"{support}.boolean({expression})",
            GesModelKind.Number when value.Model.Type == "Percentage" => $"{support}.percentage({expression})",
            GesModelKind.Number when value.Model.Integer => $"{support}.{(GesModelPlanner.WideInteger(value) ? "integer64" : "integer")}({expression}, {Unit(value.Model.Unit)})",
            GesModelKind.Number => $"{support}.number({expression}, {Unit(value.Model.Unit)})",
            GesModelKind.Text => $"{support}.text({expression})",
            GesModelKind.Bytes => $"{support}.bytes({expression})",
            GesModelKind.Tag when value.ClosedTag => $"{support}.tag({expression}).flatMap({NestedReference(value, owner)}.init(rawValue:))",
            GesModelKind.Tag => $"{support}.tag({expression})",
            GesModelKind.List => $"{support}.list({expression}, {{ {Decode(value.Element!, owner, "$0", helper, support, plain: plain)} }})",
            GesModelKind.Dice => $"{support}.dice({expression})",
            GesModelKind.Values => $"GesDataList(value: {expression})",
            GesModelKind.Map => $"GesDataMap(value: {expression})",
            GesModelKind.TypeValue => $"({expression}).typeReference",
            GesModelKind.Handler => $"({expression}).signatureValue",
            GesModelKind.HandlerSet => $"GesHandlerSet(value: {expression})",
            GesModelKind.Dependent => $"GesDataValue(value: {expression})",
            GesModelKind.Point => $"GesPoint({expression}, unit: {Unit(value.Model.Unit)})",
            GesModelKind.Vector => $"GesVector({expression}, unit: {Unit(value.Model.Unit)})",
            GesModelKind.Box => $"GesBox({expression}, unit: {Unit(value.Model.Unit)})",
            GesModelKind.Poly => $"GesPoly({expression}, unit: {Unit(value.Model.Unit)})",
            GesModelKind.Disc => $"GesDisc({expression}, unit: {Unit(value.Model.Unit)})",
            GesModelKind.Temporal => $"({expression}).{GesTemporalPlan.Camel(value.Model.Temporal)}Value",
            GesModelKind.Schema => plain ? $"{helper}.decode{value.Model.Schema}({expression})" : $"{value.Model.Space}{value.Model.Schema}(externalValue: {expression})",
            GesModelKind.Failure => $"{support}.failure({expression}, {string.Join(", ", value.Alternatives.ConvertAll(part => $"{{ {Decode(part, owner, "$0", helper, support, plain: plain)} }}"))})",
            GesModelKind.Handle => $"{Plain(value)}.read({expression}, versioned: {(value.Model.Versioned ? "true" : "false")})",
            GesModelKind.HandleMap => $"{support}.handleMap({expression}, {{ {Decode(value.Key!, owner, "$0", helper, support, plain: plain)} }}, {{ {Decode(value.Element!, owner, "$0", helper, support, plain: plain)} }})",
            _ => $"{helper}.decode{GesModelPlanner.ConversionName(owner, value)}({expression})"
        };
    }

    // Whether reading a value descends into it, so that a failure inside reports its own path: a nested record or a list.
    private static bool Descends(GesModelPlanValue value) => value.Kind is GesModelKind.Schema or GesModelKind.List;

    // An expression that reads a value that descends, or throws wire.typeMismatch at the path of the part that does not convert:
    // a nested record's field, or a list element with `[]`, as the value path names them.
    private static string Read(GesModelPlanValue value, string owner, string expression, string path, string helper, string support, int depth = 0, bool nullable = true)
    {
        var x = "x" + depth.ToString(CultureInfo.InvariantCulture);
        var p = "p" + depth.ToString(CultureInfo.InvariantCulture);
        if (nullable && value.Nullable) return $"try readOptional({expression}, {path}) {{ ({x}: GesValue, {p}: String) throws(GesWireError) in {Read(value, owner, x, p, helper, support, depth + 1, false)} }}";
        if (value.Kind == GesModelKind.Schema) return $"try read{value.Model.Schema}({expression}, {path})";
        var element = Descends(value.Element!)
            ? Read(value.Element!, owner, x, p, helper, support, depth + 1)
            : $"try require({Decode(value.Element!, owner, x, helper, support, plain: true)}, {x}, {p})";
        return $"try readList({expression}, {path}) {{ ({x}: GesValue, {p}: String) throws(GesWireError) in {element} }}";
    }

    private static string Definition(string name, GesModelPlanValue value)
    {
        var (kind, unit, typeName) = GesModelPlanner.Declared(value);
        if (kind is null) return $"try! .init(name: {GesSchemaPlanner.Literal(name, true)}, typeName: {GesSchemaPlanner.Literal(typeName!, true)})";
        var kindName = GesSchemaPlanner.Camel(kind);
        return unit == "none" ? $"try! .init(name: {GesSchemaPlanner.Literal(name, true)}, kind: .{kindName})" : $"try! .init(name: {GesSchemaPlanner.Literal(name, true)}, kind: .{kindName}, unit: {Unit(unit)})";
    }

    // The test for a value that is absent: a plain nothing, since a failure says why there is none (specs/Schemas.md#failures).
    private static string Absent(string value, bool failures) => value + ".isNothing" + (failures ? $" && !{value}.isFailure" : "");

    // The unions of a type, including those in lists and alternatives, for their conversion functions.
    private static void Unions(GesModelPlanValue value, List<GesModelPlanValue> unions)
    {
        if (value.Kind is GesModelKind.Union or GesModelKind.Flags) unions.Add(value);
        if (value.Element is not null) Unions(value.Element, unions);
        foreach (var alternative in value.Alternatives) Unions(alternative, unions);
    }

    // The catalog and constructor registry of the models, with an external value and a constructor per type.
    private static void Bindings(GesSchemaPlanner.Code code, GesModelLayout layout, string access, string support, GesComputedEmitter computed)
    {
        var ordered = GesModelPlanner.DependencyOrder(layout);
        code.Blank();
        code.Line("/// The model types for scripts as external types: pass one instance to the compiler as its catalog and to the host as");
        code.Line("/// its external-type registry. Each type has its fields and one constructor that takes every field by name; a value that");
        code.Line("/// does not convert, such as another unit or kind, constructs `nothing`. Types and constructors that this set does not");
        code.Line("/// declare resolve through the next catalog and registry.");
        code.Open($"{access}final class GesTypes: GesExternalTypeCatalog, GesExternalTypeRegistry {{");
        code.Line("/// The declarations of the generated types, each after the types it holds, then those of the next catalog.");
        code.Line($"{access}let types: [GesExternalTypeDefinition]");
        code.Line("private let nextCatalog: (any GesExternalTypeCatalog)?");
        code.Line("private let nextRegistry: (any GesExternalTypeRegistry)?");
        code.Line($"nonisolated(unsafe) private static let own: [GesExternalTypeDefinition] = [{string.Join(", ", ordered.ConvertAll(type => type.Name + "__Value.definition"))}]");
        code.Blank();
        code.Line("/// Creates the set in front of another catalog and registry.");
        code.Line("/// - Throws: `GesApiError.invalidArgument` when the next catalog already declares a type of this set.");
        code.Open($"{access}init(nextCatalog: (any GesExternalTypeCatalog)? = nil, nextRegistry: (any GesExternalTypeRegistry)? = nil) throws {{");
        code.Line("let others = nextCatalog?.types ?? []");
        code.Open("if let clash = others.first(where: { other in Self.own.contains { $0.name == other.name } }) {");
        code.Line("throw GesApiError.invalidArgument(\"The type :\\(clash.name) is already declared.\")");
        code.Close();
        code.Line("types = Self.own + others");
        code.Line("self.nextCatalog = nextCatalog");
        code.Line("self.nextRegistry = nextRegistry");
        code.Close();
        code.Blank();
        code.Line("/// Resolves a generated type, or asks the next catalog.");
        code.Open($"{access}func resolve(_ typeName: String) throws -> GesExternalTypeDefinition? {{");
        code.Line("if let own = Self.own.first(where: { $0.name == typeName }) { return own }");
        code.Line("return try nextCatalog?.resolve(typeName)");
        code.Close();
        code.Blank();
        code.Line("/// Resolves the constructor of a generated type, or asks the next registry.");
        code.Open($"{access}func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)? {{");
        code.Line("switch reference.signatureID {");
        foreach (var type in ordered) code.Line($"case {type.Name}__Value.definition.constructors[0].signatureID: return {type.Name}__Constructor()");
        code.Line("default: return try nextRegistry?.resolve(reference)");
        code.Line("}");
        code.Close();
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in ordered)
        {
            var fields = GesModelPlanner.Fields(type);
            code.Blank();
            code.Line($"/// A `:{type.Name}` held by a script.");
            code.Open($"final class {type.Name}__Value: GesExternalValue {{");
            code.Line("nonisolated(unsafe) static let definition = try! GesExternalTypeDefinition(");
            code.Line($"    name: {GesSchemaPlanner.Literal(type.Declared, true)},");
            var definitions = fields.ConvertAll(field => Definition(field.Field.Name, field.Value));
            foreach (var field in type.Computed)
            {
                var name = GesSchemaPlanner.Literal(field.Name, true);
                definitions.Add(field.Kind switch
                {
                    GesSchemaTypeKind.Boolean => $"try! .init(name: {name}, kind: .boolean)",
                    GesSchemaTypeKind.Percentage => $"try! .init(name: {name}, kind: .percentage)",
                    GesSchemaTypeKind.Quantity => $"try! .init(name: {name}, kind: .float, unit: .{field.Unit.ToTypeName()})",
                    GesSchemaTypeKind.Vector or GesSchemaTypeKind.Point => field.Unit == GesQuantityUnit.UnitNone
                        ? $"try! .init(name: {name}, kind: .{GesSchemaPlanner.Camel(field.Kind.ToString())})"
                        : $"try! .init(name: {name}, kind: .{GesSchemaPlanner.Camel(field.Kind.ToString())}, unit: .{field.Unit.ToTypeName()})",
                    GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc or GesSchemaTypeKind.Poly => $"try! .init(name: {name}, typeName: {GesSchemaPlanner.Literal(field.Kind.ToString(), true)})",
                    _ => $"try! .init(name: {name}, kind: .float)"
                });
            }

            code.Line($"    fields: [{string.Join(", ", definitions)}{(definitions.Count > 0 ? ", " : "")}try! .init(name: \"fields\", kind: .map)],");
            code.Line($"    constructors: [try! .init(typeName: {GesSchemaPlanner.Literal(type.Declared, true)}, parameters: [try! .init(name: \"fields\", kind: .map)])]");
            code.Line(")");
            code.Line($"static let names{(fields.Count == 0 ? ": [String]" : "")} = [{string.Join(", ", fields.ConvertAll(field => GesSchemaPlanner.Literal(field.Field.Name, true)))}]");
            if (type.Open)
            {
                var declared = fields.ConvertAll(field => GesSchemaPlanner.Literal(field.Field.Name, true));
                foreach (var field in type.Computed) declared.Add(GesSchemaPlanner.Literal(field.Name, true));
                code.Line($"static let declared: [String] = [{string.Join(", ", declared)}]");
            }

            code.Line($"let record: {type.Name}");
            code.Blank();
            code.Line($"init(_ record: {type.Name}) {{ self.record = record }}");
            code.Blank();
            code.Line("var definition: GesExternalTypeDefinition { Self.definition }");
            code.Blank();
            code.Open("func field(_ name: String) throws -> GesValue? {");
            code.Line("switch name {");
            foreach (var field in fields) code.Line($"case {GesSchemaPlanner.Literal(field.Field.Name, true)}: {Encode(field.Value, type.Name, "record." + Member(field.Base), "GesTypes", support)}");
            foreach (var field in type.Computed)
                code.Line($"case {GesSchemaPlanner.Literal(field.Name, true)}: {computed.HelperName}.gesValue({computed.ValueOf("record", type.Name, field)}, "
                    + $".{(field.Kind == GesSchemaTypeKind.Quantity || field.IsSpatial ? field.Unit.ToTypeName() : "none")})");
            var held = $".map(keys: Self.names, values: [{string.Join(", ", fields.ConvertAll(field => $"try field({GesSchemaPlanner.Literal(field.Field.Name, true)})!"))}])";
            code.Line($"case \"fields\": {(type.Open ? $"{support}.withAdded({held}, Self.declared, record.addedFields)" : held)}");
            code.Line("default: nil");
            code.Line("}");
            code.Close();
            code.Close();
            code.Blank();
            code.Line($"/// Constructs a `:{type.Name}` from a Map or Record of its fields; an absent optional field may be left out.");
            code.Open($"private struct {type.Name}__Constructor: GesExternalTypeConstructor {{");
            Defaults(code, layout, fields, type.Name + "Defaults", type.Name, support);
            code.Line($"var definition: GesExternalTypeConstructorDefinition {{ {type.Name}__Value.definition.constructors[0] }}");
            code.Blank();
            code.Open("func invoke(_ call: GesExternalTypeConstructorCall) throws {");
            code.Open("guard");
            // An open schema takes fields that it does not declare as added ones.
            var known = type.Open ? $"let added = {support}.added(fields, {type.Name}__Value.declared)" : $"{support}.known(fields, {type.Name}__Value.names)";
            code.Line($"let fields = call.arguments[0].asMap, {known}{(fields.Count > 0 ? "," : "")}");
            var checks = PackedChecks(type, fields);
            for (var index = 0; index < fields.Count; index++)
                code.Line($"let {Field(index)} = {Decode(fields[index].Value, type.Name, Inline(layout, fields, index, type.Name, support, type.Name + "Defaults"), "GesTypes", support)}"
                    + $"{Fits(checks, index, Field(index))}{(index == fields.Count - 1 ? "" : ",")}");
            code.Dedent();
            {
                code.Open("else {");
                code.Line("call.setNothing()");
                code.Line("return");
                code.Close();
            }

            var given = fields.ConvertAll(field => $"{Argument(field.Base)}: {Field(fields.IndexOf(field))}");
            if (type.Open) given.Add("addedFields: added");
            var created = $"{type.Name}({string.Join(", ", given)})";
            var kept = GesModelPlanner.Kept(fields);
            if (kept.Count == 0) code.Line($"try call.setExternalValue({type.Name}__Value({created}))");
            else
            {
                code.Line($"var record = {created}");
                foreach (var index in kept) code.Line($"record.{Member(fields[index].Base)} = {Field(index)}");
                code.Line($"try call.setExternalValue({type.Name}__Value(record))");
            }
            code.Close();
            code.Close();
            Conversions(code, type.Name, fields, "GesTypes", support, false, emitted);
        }

        code.Close();
    }

    // The local that holds a field's converted value, by its index, so that no field's name meets another local.
    private static string Field(int index) => "field" + index.ToString(CultureInfo.InvariantCulture);

    // Returns the record read from `field<n>`, setting afterwards the optional fields whose initializer would take a sibling.
    // The tests `fits<Field>` of a packed model's fields by index, null where every value fits or the model is not packed, so
    // that converting a value fails as a GesWireError where the field's setter would trap.
    private static string?[] PackedChecks(GesModelType type, List<GesModelPlanField> fields)
    {
        var checks = new string?[fields.Count];
        if (type.Packed is null) return checks;
        var bits = GesCSharpEmitter.PackedLayout(type.Packed, type.Packed.Type(type.Name));
        for (var index = 0; index < fields.Count; index++)
            if (GesSwiftEmitter.PackedFits(new GesCSharpEmitter.PackedField(bits[index].Field, bits[index].Shift, bits[index].Width, fields[index].Base, "", null)) is not null)
                checks[index] = $"{type.Space}{type.Name}.fits{fields[index].Base}";
        return checks;
    }

    // The condition that a converted packed field fits, appended to its `let` in a condition list.
    private static string Fits(string?[] checks, int index, string value) => checks[index] is { } check ? $", {check}({value})" : "";

    private static void Construct(GesSchemaPlanner.Code code, string type, List<string> arguments, List<GesModelPlanField> fields)
    {
        var kept = GesModelPlanner.Kept(fields);
        if (kept.Count == 0)
        {
            code.Line($"return {type}({string.Join(", ", arguments)})");
            return;
        }

        code.Line($"var record = {type}({string.Join(", ", arguments)})");
        foreach (var index in kept) code.Line($"record.{Member(fields[index].Base)} = {Field(index)}");
        code.Line("return record");
    }

    // Prints a model root as the document that its init(document:) reads back (specs/Schemas.md#model-documents).
    private static void Document(GesSchemaPlanner.Code code, GesModelType type, string access, string set, string? given = null)
    {
        code.Blank();
        code.Line($"/// Prints the record as GES document text with the header `:Schema(:{type.Declared})`, which `init(document:)` reads back to an");
        code.Line("/// equal record: its stored fields in declared order, in the recommended layout of a checked document. Printing does no file I/O.");
        if (given is null) code.Line("/// - Parameter format: The layout options.");
        else
        {
            code.Line("/// - Parameters:");
            code.Line("///   - format: The layout options.");
            code.Line("///   - schemas: The schema set to print with, such as one that `GesSchemaSet(extending:sources:)` builds to add fields; the schema");
            code.Line("///     sources of this file when nil.");
        }

        code.Line("/// - Returns: LF-terminated document text with the schema header first.");
        code.Line("/// - Throws: `GesSchemaError` when the embedded schema sources no longer parse.");
        if (given is not null)
        {
            code.Line("///   `GesApiError.invalidArgument` when `schemas` declares the schema differently than this file, or the set it prints with does");
            code.Line("///   not declare a field of `addedFields`.");
        }

        code.Open($"{access}func document(format: GesDocumentFormat = .init(){(given is null ? "" : ", schemas: GesSchemaSet? = nil")}) throws -> String {{");
        var used = given is null ? set : $"schemas.map {{ try {given}.check($0, {GesSchemaPlanner.Literal(type.Lookup, true)}, Self.schemaHash) }} ?? {set}";
        code.Line($"try GesSchemaDocument.text(toStoredValue(), schemas: {used}, format: format)");
        code.Close();
    }

    // The record as an internal store keeps it and a resolver answers it (specs/HostRuntime.md#handles).
    private static void StoredValue(GesSchemaPlanner.Code code, string values, string access)
    {
        code.Line("/// The record as a plain GES Record of only its stored fields, at every depth, as an internal store keeps it: the value");
        code.Line("/// a resolver answers, a writable source commits or a store puts. The host computes the computed fields.");
        code.Line($"{access}func toStoredValue() -> GesValue {{ {values}.value(self, stored: true) }}");
    }

    // The conversions of the unions and Flags of a type, including those in lists and alternatives; those of a named union
    // once for all types.
    private static void Conversions(GesSchemaPlanner.Code code, string owner, List<GesModelPlanField> fields, string helper, string support, bool plain, HashSet<string> emitted)
    {
        var unions = new List<GesModelPlanValue>();
        foreach (var field in fields) Unions(field.Value, unions);
        foreach (var union in unions)
        {
            var conversion = GesModelPlanner.ConversionName(owner, union);
            if (union.InUnion && !emitted.Add(conversion)) continue;
            var name = NestedReference(union, owner);
            code.Blank();
            if (union.Kind == GesModelKind.Flags)
            {
                var names = $"{conversion}__Names";
                code.Line($"static let {names} = [{string.Join(", ", union.Model.Tags.ConvertAll(member => GesSchemaPlanner.Literal(member, true)))}]");
                code.Blank();
                code.Line($"static func value(_ value: {name}) -> GesValue {{ {support}.flags({names}, value.rawValue) }}");
                code.Blank();
                code.Line($"static func decode{conversion}(_ value: GesValue) -> {name}? {{ {support}.flags(value, {names}).map({name}.init(rawValue:)) }}");
                continue;
            }

            // A plain union that holds a record gives its stored value when `stored` is true.
            var stored = plain && union.HoldsSchema;
            code.Line($"static func value(_ value: {name}{(stored ? ", stored: Bool = false" : "")}) -> GesValue {{");
            code.Line("    switch value {");
            foreach (var alternative in union.Alternatives)
                code.Line($"    case .{Member(alternative.Label)}(let alternative): {Encode(alternative, owner, "alternative", helper, support, plain: plain, stored: stored ? "stored" : null)}");
            code.Line("    }");
            code.Line("}");
            code.Blank();
            code.Open($"static func decode{conversion}(_ value: GesValue) -> {name}? {{");
            // A Map that names no schema fits an open one with any fields, so another alternative that holds exactly its fields comes
            // before an open one that would take some of them as added fields.
            var opens = plain && union.Alternatives.Count > 1 ? union.Alternatives.FindAll(alternative => alternative.Kind == GesModelKind.Schema && alternative.Model.Open) : [];
            foreach (var alternative in union.Alternatives)
                code.Line($"if {(opens.Contains(alternative) ? $"declares(value, {alternative.Model.Schema}__Fields), " : "")}let alternative = {Decode(alternative, owner, "value", helper, support, plain: plain)} "
                    + $"{{ return .{Member(alternative.Label)}(alternative) }}");
            foreach (var alternative in opens) code.Line($"if let alternative = {Decode(alternative, owner, "value", helper, support, plain: plain)} {{ return .{Member(alternative.Label)}(alternative) }}");
            code.Line("return nil");
            code.Close();
        }
    }

    // The call that gives the fields of a Record of the schema or of a Map of its fields, for an open schema of any fields.
    private static string RecordFields(GesModelType type, string typeLiteral, string names) => type.Open ? $"openFields(value, {typeLiteral})" : $"recordFields(value, {typeLiteral}, {names})";

    // The plain values of the models: a Record of each schema with its fields in declared order, as the value path decodes the
    // bytes of a record, so that wire records read them and give them back.
    private static void Values(GesSchemaPlanner.Code code, GesModelLayout layout, string name, string support, GesComputedEmitter computed)
    {
        code.Blank();
        code.Line("/// The plain GES values of the models of this file, as `GesSchemaValues` reads and writes them.");
        code.Open($"enum {name} {{");
        var first = true;
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        var lazy = GesModelPlanner.LazyRecords(layout);
        var failures = GesModelPlanner.UsesFailures(layout);
        foreach (var type in layout.Types)
        {
            var fields = GesModelPlanner.Fields(type);
            var names = type.Name + "__Fields";
            var source = lazy.Contains(type.Name) ? type.Name + "__Source" : null;
            var typeLiteral = GesSchemaPlanner.Literal(type.Declared, true);
            // The type in the namespace of another generation that declares it.
            var reference = type.Space + type.Name;
            var arguments = new List<string>();
            for (var index = 0; index < fields.Count; index++) arguments.Add($"{Argument(fields[index].Base)}: field{index}");
            if (!first) code.Blank();
            first = false;
            // A set without parameters reads no Record; a message without arguments needs the element type of its empty list.
            if (type.Kind != GesSchemaKind.Messages || fields.Count > 0)
            {
                code.Line($"static let {names}{(fields.Count == 0 ? ": [String]" : "")} = [{string.Join(", ", fields.ConvertAll(field => GesSchemaPlanner.Literal(field.Field.Name, true)))}]");
                code.Blank();
            }
            Defaults(code, layout, fields, type.Name + "Defaults", type.Name, support);
            // A value also carries the computed fields, as decoding the record's bytes gives them; reading ignores them.
            var keys = names;
            if (type.Computed.Length > 0)
            {
                keys = type.Name + "__Keys";
                code.Line($"static let {keys} = {names} + [{string.Join(", ", Array.ConvertAll(type.Computed, field => GesSchemaPlanner.Literal(field.Name, true)))}]");
                code.Blank();
            }

            var checks = PackedChecks(type, fields);
            var schema = type.Kind == GesSchemaKind.Schema;
            // A set reads its parameters with the message it carries, which its initializer takes last; a set without
            // parameters needs no Record of them.
            var set = type.Kind == GesSchemaKind.Messages;
            if (set) arguments.Add("message");
            if (type.Open) arguments.Add("addedFields: added");
            if (schema && type.Shared)
            {
                // A used part writes itself, with the other generation's helpers for its computed fields.
                code.Open($"static func value(_ record: {reference}, stored: Bool) -> GesValue {{");
                code.Line("stored ? record.toStoredValue() : record.toGesValue()");
                code.Close();
                code.Blank();
            }
            else if (schema)
            {
                // A stored value leaves out the computed fields at every depth, as a store keeps the record. The values stand in
                // canonical order, so that the runtime takes the keys without sorting them.
                var absentable = GesModelPlanner.Absentable(type, fields);
                var plainNames = fields.ConvertAll(field => field.Field.Name);
                var plain = GesModelPlanner.CanonicalOrder(plainNames);
                var plainAt = GesModelPlanner.Positions(plain);
                var fullNames = new List<string>(plainNames);
                foreach (var field in type.Computed) fullNames.Add(field.Name);
                var full = GesModelPlanner.CanonicalOrder(fullNames);
                var fullAt = GesModelPlanner.Positions(full);
                var plainKeys = names;
                if (!GesModelPlanner.Declared(plain))
                {
                    plainKeys = type.Name + "__Canonical";
                    code.Line($"static let {plainKeys} = [{string.Join(", ", Array.ConvertAll(plain, index => GesSchemaPlanner.Literal(plainNames[index], true)))}]");
                    code.Blank();
                }

                var fullKeys = plainKeys;
                if (type.Computed.Length > 0 && GesModelPlanner.Declared(full)) fullKeys = keys;
                else if (type.Computed.Length > 0)
                {
                    fullKeys = type.Name + "__CanonicalKeys";
                    code.Line($"static let {fullKeys} = [{string.Join(", ", Array.ConvertAll(full, index => GesSchemaPlanner.Literal(fullNames[index], true)))}]");
                    code.Blank();
                }

                var plainAbsent = GesModelPlanner.Positioned(absentable, plainAt);
                var fullAbsent = GesModelPlanner.Positioned(absentable, fullAt);
                var fullAbsentName = type.Name + "__Absentable";
                if (absentable.Count > 0)
                {
                    code.Line($"static let {type.Name}__Absentable = [{string.Join(", ", plainAbsent.ConvertAll(index => index.ToString(CultureInfo.InvariantCulture)))}]");
                    code.Blank();
                    if (type.Computed.Length > 0 && string.Join(",", fullAbsent) != string.Join(",", plainAbsent))
                    {
                        fullAbsentName = type.Name + "__KeyAbsentable";
                        code.Line($"static let {fullAbsentName} = [{string.Join(", ", fullAbsent.ConvertAll(index => index.ToString(CultureInfo.InvariantCulture)))}]");
                        code.Blank();
                    }
                }

                // An open schema's value also holds the added fields.
                var (opening, closing) = type.Open ? ($"{support}.withAdded(", $", {keys}, record.addedFields)") : ("", "");
                string Record(string keyList, string values, string absent) => opening + (absentable.Count == 0
                    ? $".record(typeName: {typeLiteral}, keys: {keyList}, values: {values})"
                    : $"present({typeLiteral}, {keyList}, {values}, {absent})") + closing;

                code.Open($"static func value(_ record: {reference}, stored: Bool) -> GesValue {{");
                if (type.Computed.Length == 0)
                {
                    code.Line(opening + (absentable.Count == 0 ? $".record(typeName: {typeLiteral}, keys: {plainKeys}, values: [" : $"present({typeLiteral}, {plainKeys}, ["));
                    foreach (var index in plain) code.Line("    " + Encode(fields[index].Value, type.Name, "record." + Member(fields[index].Base), name, support, plain: true, stored: "stored") + ",");
                    code.Line((absentable.Count == 0 ? "])" : $"], {type.Name}__Absentable)") + closing);
                }
                else
                {
                    // One array of the exact size, without a second one for the computed fields, each value at its canonical place.
                    var count = fields.Count.ToString(CultureInfo.InvariantCulture);
                    code.Line($"var values = [GesValue](repeating: .nothing, count: stored ? {count} : {(fields.Count + type.Computed.Length).ToString(CultureInfo.InvariantCulture)})");
                    for (var position = 0; position < fields.Count; position++)
                    {
                        var index = plain[position];
                        var target = fullAt[index] == position ? position.ToString(CultureInfo.InvariantCulture) : $"stored ? {position.ToString(CultureInfo.InvariantCulture)} : {fullAt[index].ToString(CultureInfo.InvariantCulture)}";
                        code.Line($"values[{target}] = " + Encode(fields[index].Value, type.Name, "record." + Member(fields[index].Base), name, support, plain: true, stored: "stored"));
                    }

                    code.Line($"if stored {{ return {Record(plainKeys, "values", type.Name + "__Absentable")} }}");
                    for (var index = 0; index < type.Computed.Length; index++)
                    {
                        var field = type.Computed[index];
                        code.Line($"values[{fullAt[fields.Count + index].ToString(CultureInfo.InvariantCulture)}] = {computed.HelperName}.gesValue({computed.ValueOf("record", type.Name, field)}, .{(field.Kind == GesSchemaTypeKind.Quantity || field.IsSpatial ? field.Unit.ToTypeName() : "none")})");
                    }

                    code.Line($"return {Record(fullKeys, "values", fullAbsentName)}");
                }

                code.Close();
                code.Blank();
                if (source is not null) Lazy(code, type, reference, source);
            }

            if (source is not null) Source(code, layout, type, fields, reference, source, keys, name, support, computed, lazy);
            if (!set || fields.Count > 0)
            {
                code.Open($"static func read{type.Name}(_ value: GesValue, _ path: String{(set ? $", _ message: {type.Name}.Case" : "")}) throws(GesWireError) -> {reference} {{");
                if (source is not null) code.Line($"if let source = value.recordSource as? {source} {{ return source.record }}");
                if (fields.Count == 0 && !type.Open)
                {
                    code.Line($"guard recordFields(value, {typeLiteral}, {names}) != nil else {{ throw failure(value, path) }}");
                    code.Line($"return {reference}()");
                }
                else
                {
                    code.Line($"guard let fields = {RecordFields(type, typeLiteral, names)} else {{ throw failure(value, path) }}");
                    foreach (var index in GesModelPlanner.ReadOrder(fields))
                    {
                        var fieldLiteral = GesSchemaPlanner.Literal(fields[index].Field.Name, true);
                        var held = "value" + index.ToString(CultureInfo.InvariantCulture);
                        var missing = fields[index].Value.Nullable ? $"fields.get({fieldLiteral}) ?? .nothing" : $"try required(fields, {fieldLiteral}, path)";
                        code.Line($"let {held} = {Held(layout, fields, index, type.Name, support, type.Name + "Defaults", sibling => "value" + sibling.ToString(CultureInfo.InvariantCulture), missing)}");
                        if (Descends(fields[index].Value)) code.Line($"let field{index} = {Read(fields[index].Value, type.Name, held, $"fieldPath(path, {fieldLiteral})", name, support)}");
                        else
                        {
                            code.Line($"guard let field{index} = {Decode(fields[index].Value, type.Name, held, name, support, plain: true)} else {{ throw failure({held}, fieldPath(path, {fieldLiteral})) }}");
                            // A value of the field's type outside its range is the value path's error, not a value of another type.
                            if (checks[index] is { } check)
                                code.Line($"guard {check}(field{index}) else {{ throw GesWireError(code: GesWireError.outOfRange, path: fieldPath(path, {fieldLiteral})) }}");
                        }
                    }

                    if (type.Open)
                        code.Line($"guard let added = {support}.added(fields, {keys}) else {{ throw GesWireError(code: GesWireError.typeMismatch, path: fieldPath(path, {support}.refused(fields, {keys}))) }}");
                    Construct(code, reference, arguments, fields);
                }

                code.Close();
            }

            if (type.Kind == GesSchemaKind.Message) MessageValues(code, layout, type, fields, name, support, lazy);
            if (set) SetValues(code, layout, type, fields, name, support, lazy);
            if (schema)
            {
                code.Blank();
                code.Open($"static func decode{type.Name}(_ value: GesValue) -> {reference}? {{");
                if (source is not null) code.Line($"if let source = value.recordSource as? {source} {{ return source.record }}");
                if (fields.Count == 0 && !type.Open) code.Line($"guard recordFields(value, {typeLiteral}, {names}) != nil else {{ return nil }}");
                else
                {
                    code.Open("guard");
                    code.Line($"let fields = {RecordFields(type, typeLiteral, names)},");
                    for (var index = 0; index < fields.Count; index++)
                    {
                        var decoded = Decode(fields[index].Value, type.Name, Inline(layout, fields, index, type.Name, support, type.Name + "Defaults"), name, support, plain: true);
                        code.Line($"let field{index} = {decoded}{Fits(checks, index, "field" + index.ToString(CultureInfo.InvariantCulture))}{(index == fields.Count - 1 && !type.Open ? "" : ",")}");
                    }

                    if (type.Open) code.Line($"let added = {support}.added(fields, {keys})");
                    code.Dedent();
                    code.Line("else { return nil }");
                }

                Construct(code, reference, arguments, fields);
                code.Close();
            }

            foreach (var conversion in type.Conversions)
            {
                code.Blank();
                code.Line($"static let {type.Name}__From__{conversion.Source}__Paths = [{string.Join(", ", conversion.Paths.ConvertAll(path => "[" + string.Join(", ", path.ConvertAll(segment => GesSchemaPlanner.Literal(segment, true))) + "]"))}]");
                code.Blank();
                code.Open($"static func {type.Name}__From__{conversion.Source}(_ source: {layout.Type(conversion.Source).Space}{conversion.Source}) -> {reference} {{");
                code.Line("// The source holds valid values, so its fields read back.");
                code.Line($"try! read{type.Name}(select(value(source, stored: false), {typeLiteral}, {names}, {type.Name}__From__{conversion.Source}__Paths), \"\")");
                code.Close();
            }

            Conversions(code, type.Name, fields, name, support, true, emitted);
        }

        if (layout.Types.Exists(type => type.Conversions.Count > 0))
        {
            code.Blank();
            code.Line("// The taken fields of a projection's source along their paths; a path through an absent Record gives nothing.");
            code.Open("static func select(_ source: GesValue, _ name: String, _ names: [String], _ paths: [[String]]) -> GesValue {");
            code.Open("let values = paths.map { path -> GesValue in");
            code.Line("var current = source");
            code.Line("for segment in path { current = current.asMap?.get(segment) ?? .nothing }");
            code.Line("return current");
            code.Close();
            code.Line("return .record(typeName: name, keys: names, values: values)");
            code.Close();
        }

        if (layout.Types.Exists(type => type.Kind != GesSchemaKind.Schema)) MessageHelpers(code, layout.Types.Exists(type => type.Tags.Count > 0));

        if (layout.Types.Exists(type => GesModelPlanner.Absentable(type, GesModelPlanner.Fields(type)).Count > 0))
        {
            code.Blank();
            code.Line("// A Record without its absent optional fields, as the host keeps a state; the values themselves when none is absent.");
            code.Open("static func present(_ name: String, _ names: [String], _ values: [GesValue], _ absentable: [Int]) -> GesValue {");
            code.Line("var absent = 0");
            code.Line($"for index in absentable where {Absent("values[index]", failures)} {{ absent += 1 }}");
            code.Line("if absent == 0 { return .record(typeName: name, keys: names, values: values) }");
            code.Line("var keys: [String] = []");
            code.Line("var kept: [GesValue] = []");
            code.Line("keys.reserveCapacity(values.count - absent)");
            code.Line("kept.reserveCapacity(values.count - absent)");
            code.Line("var next = 0");
            code.Open("for index in values.indices {");
            code.Open("if next < absentable.count, absentable[next] == index {");
            code.Line("next += 1");
            code.Line($"if {Absent("values[index]", failures)} {{ continue }}");
            code.Close();
            code.Line("keys.append(names[index])");
            code.Line("kept.append(values[index])");
            code.Close();
            code.Line("return .record(typeName: name, keys: keys, values: kept)");
            code.Close();
        }

        code.Blank();
        code.Line("// The fields of a Record of the schema, or of a Map whose keys are all fields of it.");
        code.Open("static func recordFields(_ value: GesValue, _ name: String, _ names: [String]) -> GesValueMap? {");
        code.Line("guard let fields = value.asMap else { return nil }");
        code.Line("if let type = value.customTypeName { return type == name ? fields : nil }");
        code.Line($"return {support}.known(fields, names) ? fields : nil");
        code.Close();
        code.Blank();
        if (layout.Types.Exists(type => type.Open))
        {
            code.Line("// The fields of a Record of an open schema, or of any Map: a field that the schema does not declare is an added one.");
            code.Open("static func openFields(_ value: GesValue, _ name: String) -> GesValueMap? {");
            code.Line("if let type = value.customTypeName, type != name { return nil }");
            code.Line("return value.asMap");
            code.Close();
            code.Blank();
            code.Line("// Whether a value names its schema or is a Map whose keys are all declared, which a union tries before added fields.");
            code.Open("static func declares(_ value: GesValue, _ names: [String]) -> Bool {");
            code.Line($"value.customTypeName != nil || value.asMap.map {{ {support}.known($0, names) }} == true");
            code.Close();
            code.Blank();
        }

        code.Line("static func fieldPath(_ path: String, _ field: String) -> String { path.isEmpty ? field : path + \".\" + field }");
        code.Blank();
        code.Line("// A value that does not convert: nothing where a value is required, or a value of another type.");
        code.Open("static func failure(_ value: GesValue, _ path: String) -> GesWireError {");
        code.Line($"GesWireError(code: {Absent("value", failures)} ? GesWireError.nothingValue : GesWireError.typeMismatch, path: path)");
        code.Close();
        code.Blank();
        code.Open("static func required(_ fields: GesValueMap, _ name: String, _ path: String) throws(GesWireError) -> GesValue {");
        code.Line("guard let value = fields.get(name) else { throw GesWireError(code: GesWireError.missingField, path: fieldPath(path, name)) }");
        code.Line("return value");
        code.Close();
        code.Blank();
        code.Open("static func require<T>(_ converted: T?, _ value: GesValue, _ path: String) throws(GesWireError) -> T {");
        code.Line("guard let converted else { throw failure(value, path) }");
        code.Line("return converted");
        code.Close();
        code.Blank();
        code.Line("// The elements of a List, each read at the list's path with `[]`.");
        code.Open("static func readList<T>(_ value: GesValue, _ path: String, _ element: (GesValue, String) throws(GesWireError) -> T) throws(GesWireError) -> [T] {");
        code.Line("guard let items = value.listValue else { throw failure(value, path) }");
        code.Line("let item = path + \"[]\"");
        code.Line("var result: [T] = []");
        code.Line("result.reserveCapacity(items.count)");
        code.Line("for value in items { result.append(try element(value, item)) }");
        code.Line("return result");
        code.Close();
        code.Blank();
        code.Open("static func readOptional<T>(_ value: GesValue, _ path: String, _ read: (GesValue, String) throws(GesWireError) -> T) throws(GesWireError) -> T? {");
        code.Line("value.isNothing ? nil : try read(value, path)");
        code.Close();
        code.Close();
    }

    // The conversions that the script bindings and the plain values share, named after the header so that two generated
    // files can share a module.
    private static void Support(GesSchemaPlanner.Code code, string name, bool open, bool handleMaps, bool failures, List<(string Owner, GesModelPlanValue Value)> closedTags)
    {
        code.Blank();
        code.Line("/// The GES value conversions of the models of this file.");
        code.Open($"enum {name} {{");
        Helpers(code);
        if (open) OpenHelpers(code);
        if (handleMaps) HandleHelpers(code);
        if (failures) FailureHelpers(code);
        TagTables(code, closedTags);
        code.Close();
    }

    // The added fields of open schemas: taking them from a value, and putting them back after the declared ones.
    private static void OpenHelpers(GesSchemaPlanner.Code code)
    {
        code.Blank();
        code.Line("// The fields that an open schema does not declare, without those that hold nothing; nil when one holds no data.");
        code.Open("static func added(_ fields: GesValueMap, _ declared: [String]) -> GesDataMap? {");
        code.Line("var keys: [String] = []");
        code.Line("var values: [GesValue] = []");
        code.Open("for index in 0..<fields.length where !declared.contains(fields.key(at: index)) && !fields.value(at: index).isNothing {");
        code.Line("keys.append(fields.key(at: index))");
        code.Line("values.append(fields.value(at: index))");
        code.Close();
        code.Line("return keys.isEmpty ? .empty : GesDataMap(value: .map(keys: keys, values: values))");
        code.Close();
        code.Blank();
        code.Line("// The first field that `added` refuses, for the path of its error.");
        code.Open("static func refused(_ fields: GesValueMap, _ declared: [String]) -> String {");
        code.Open("for index in 0..<fields.length where !declared.contains(fields.key(at: index)) && !fields.value(at: index).isNothing && GesDataValue(value: fields.value(at: index)) == nil {");
        code.Line("return fields.key(at: index)");
        code.Close();
        code.Line("return \"\"");
        code.Close();
        code.Blank();
        code.Line("// A Record or Map with the fields that the schema of this file does not declare.");
        code.Open("static func withAdded(_ value: GesValue, _ declared: [String], _ added: GesDataMap) -> GesValue {");
        code.Line("guard added.length > 0, let fields = value.asMap else { return value }");
        code.Line("var keys = (0..<fields.length).map { fields.key(at: $0) }");
        code.Line("var values = (0..<fields.length).map { fields.value(at: $0) }");
        code.Open("for index in 0..<added.length {");
        code.Line("let key = added.key(at: index)");
        code.Line("Swift.precondition(!declared.contains(key), \"The added field \\(key) takes the name of a field that the schema declares.\")");
        code.Line("keys.append(key)");
        code.Line("values.append(added.value(at: index))");
        code.Close();
        code.Line("return value.customTypeName.map { .record(typeName: $0, keys: keys, values: values) } ?? .map(keys: keys, values: values)");
        code.Close();
    }

    // The conversions of a failure from its tag and its details, and of an optional value that may be one: only a plain nothing
    // is an absent value there.
    private static void FailureHelpers(GesSchemaPlanner.Code code)
    {
        code.Blank();
        code.Open("static func failure(_ tag: GesValue, _ details: GesValue = .nothing) -> GesValue {");
        code.Line("tag.isNothing ? .nothing : (try? .failure(tag.asText, details: details)) ?? .nothing");
        code.Close();
        code.Blank();
        code.Open("static func failure<Tag>(_ value: GesValue, _ tag: (GesValue) -> Tag?) -> Tag? {");
        code.Line("guard value.failureDetails.isNothing else { return nil }");
        code.Line("return value.failureTag.flatMap { try? GesValue.tag($0) }.flatMap(tag)");
        code.Close();
        code.Blank();
        code.Open("static func failure<Tag, Details>(_ value: GesValue, _ tag: (GesValue) -> Tag?, _ details: (GesValue) -> Details??) -> GesModelFailure<Tag, Details>? {");
        code.Line("guard let reason = value.failureTag.flatMap({ try? GesValue.tag($0) }).flatMap(tag), let described = details(value.failureDetails) else { return nil }");
        code.Line("return GesModelFailure(reason, details: described)");
        code.Close();
        code.Blank();
        code.Open("static func optionalOrFailure<T>(_ value: GesValue, _ decode: (GesValue) -> T?) -> T?? {");
        code.Line("value.isNothing && !value.isFailure ? .some(nil) : decode(value).map { .some($0) }");
        code.Close();
    }

    // One checked Tag value per case of each closed Tag, made once, so that converting a case checks no name.
    private static void TagTables(GesSchemaPlanner.Code code, List<(string Owner, GesModelPlanValue Value)> closedTags)
    {
        foreach (var (owner, value) in closedTags)
        {
            var table = GesModelPlanner.ConversionName(owner, value) + "Tags";
            var tags = value.Model.Tags;
            code.Blank();
            code.Line($"nonisolated(unsafe) static let {table}: [GesValue] = [{string.Join(", ", tags.ConvertAll(tag => $"try! GesValue.tag({GesSchemaPlanner.Literal(tag, true)})"))}]");
            code.Blank();
            code.Open($"static func tag(_ value: {NestedReference(value, owner)}) -> GesValue {{");
            code.Line("switch value {");
            for (var index = 0; index < tags.Count; index++) code.Line($"case .{Name(tags[index])}: {table}[{index.ToString(CultureInfo.InvariantCulture)}]");
            code.Line("}");
            code.Close();
        }
    }

    private static void Helpers(GesSchemaPlanner.Code code)
    {
        code.Line("static func known(_ fields: GesValueMap, _ names: [String]) -> Bool { (0..<fields.length).allSatisfy { names.contains(fields.key(at: $0)) } }");
        code.Blank();
        code.Line("static func present<T>(_ value: T?, _ encode: (T) -> GesValue) -> GesValue { value.map(encode) ?? .nothing }");
        code.Blank();
        code.Line("static func optional<T>(_ value: GesValue, _ decode: (GesValue) -> T?) -> T?? { value.isNothing ? .some(nil) : decode(value).map { .some($0) } }");
        code.Blank();
        code.Open("static func flags(_ names: [String], _ mask: UInt64) -> GesValue {");
        code.Line("let keys = names.indices.filter { mask >> UInt64($0) & 1 != 0 }.map { names[$0] }");
        code.Line("return .map(keys: keys, values: keys.map { _ in .boolean(true) })");
        code.Close();
        code.Blank();
        code.Open("static func flags(_ value: GesValue, _ names: [String]) -> UInt64? {");
        code.Line("guard value.valueKind == .map, let fields = value.asMap else { return nil }");
        code.Line("var mask: UInt64 = 0");
        code.Open("for index in 0..<fields.length {");
        code.Line("let set = fields.value(at: index)");
        code.Line("guard let member = names.firstIndex(of: fields.key(at: index)), set.valueKind == .boolean else { return nil }");
        code.Line("if set.asBoolean { mask |= 1 << UInt64(member) }");
        code.Close();
        code.Line("return mask");
        code.Close();
        code.Blank();
        code.Line("static func tag(_ name: String) -> GesValue { (try? GesValue.tag(name)) ?? .nothing }");
        code.Blank();
        code.Line("static func tag(_ value: GesValue) -> String? { value.valueKind == .tag || value.valueKind == .text ? value.textValue : nil }");
        code.Blank();
        code.Line("static func text(_ value: GesValue) -> String? { value.valueKind == .text ? value.textValue : nil }");
        code.Blank();
        code.Line("static func bytes(_ value: GesValue) -> [UInt8]? { value.bytesValue }");
        code.Blank();
        code.Line("static func boolean(_ value: GesValue) -> Bool? { value.valueKind == .boolean ? value.asBoolean : nil }");
        code.Blank();
        code.Line("static func percentage(_ value: GesValue) -> Double? { value.valueKind == .percentage ? value.floatValue : nil }");
        code.Blank();
        code.Open("static func number(_ value: GesValue, _ unit: GesQuantityUnit) -> Double? {");
        code.Line("guard value.unit == unit else { return nil }");
        code.Line("if let integer = value.integerValue { return Double(exactly: integer) }");
        code.Line("return value.valueKind == .float ? value.floatValue : nil");
        code.Close();
        code.Blank();
        code.Open("static func integer(_ value: GesValue, _ unit: GesQuantityUnit) -> Int? {");
        code.Line("guard value.unit == unit else { return nil }");
        code.Line("if let integer = value.integerValue { return Int(exactly: integer) }");
        code.Line("return value.valueKind == .float ? value.floatValue.flatMap { Int(exactly: $0) } : nil");
        code.Close();
        code.Blank();
        code.Open("static func integer64(_ value: GesValue, _ unit: GesQuantityUnit) -> Int64? {");
        code.Line("guard value.unit == unit else { return nil }");
        code.Line("if let integer = value.integerValue { return integer }");
        code.Line("return value.valueKind == .float ? value.floatValue.flatMap { Int64(exactly: $0) } : nil");
        code.Close();
        code.Blank();
        code.Open("static func list<T>(_ value: GesValue, _ element: (GesValue) -> T?) -> [T]? {");
        code.Line("guard let items = value.listValue else { return nil }");
        code.Line("var result: [T] = []");
        code.Line("result.reserveCapacity(items.count)");
        code.Open("for item in items {");
        code.Line("guard let decoded = element(item) else { return nil }");
        code.Line("result.append(decoded)");
        code.Close();
        code.Line("return result");
        code.Close();
        code.Blank();
        code.Line("static func dice(_ value: GesValue) -> [Int]? { value.diceRolls?.map { Int($0) } }");
        code.Blank();
        code.Line("static func dice(_ rolls: [Int]) -> GesValue { rolls.allSatisfy { $0 > 0 && $0 <= Int(Int32.max) } ? .dice(rolls.map { Int32($0) }) : .nothing }");
    }
}
