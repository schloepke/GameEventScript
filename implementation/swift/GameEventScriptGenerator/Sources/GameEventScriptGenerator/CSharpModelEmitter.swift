// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime

// Writes C# 9 models for Unity: a sealed class per schema with value equality, settable properties in declared order, a
// constructor that sets every field and one that leaves every field at its zero value, an enum per closed Tag, an abstract
// class with one sealed subclass per alternative for a union, and the runtime's GesPoint and GesVector for spatial fields.
// Classes avoid struct copies that would share a list; no `record`, `init` accessor or Reflection is used.
enum GesCSharpModelEmitter {
    typealias Code = GesSchemaPlanner.Code
    typealias Names = [(name: String, origin: String)]

    // Members every model type declares or inherits.
    static let reserved = ["Equals", "GetHashCode", "ToString", "GetType"]
    // The members that wire code adds to a packed root it declares itself.
    private static let packedWireMembers = [
        "BindingHash", "MaxByteCount", "Write", "ByteCount", "ToBytes", "Read", "WireEquals", "CopyFrom", "Quantize", "WriteDelta", "DeltaByteCount",
        "ToDeltaBytes", "ReadDelta", "ToValue", "ReadValue",
    ]

    static func emit(_ layout: GesModelLayout, _ options: GesSchemaGenerateOptions) throws(GesGeneratorError) -> GesCodeDocument {
        let schemaSet = try GesSchemaSetReference.from(options)
        var topLevel = GesModelPlanner.topLevel(layout, swift: false)
        try schemaSet?.reserve(&topLevel)
        try GesSchemaPlanner.checkTopLevel(topLevel, swift: false)
        let access = options.access == .public ? "public" : "internal"
        let space = try GesSchemaPlanner.namespace(options.namespace, GesCSharpEmitter.keywords)
        var prologue = Code()
        prologue.blank()
        prologue.line("#nullable enable")
        prologue.blank()
        prologue.line("using System;")
        prologue.line("using System.Collections.Generic;")
        prologue.line("using GameEventScript.Api;")
        // Model messages and sets convert to and from messages through the values class, which they need without --values.
        let messages = layout.types.contains { $0.kind != .schema }
        // Projections convert from their sources through it too.
        let valued = options.values || messages || layout.types.contains { !$0.conversions.isEmpty }
        // Free data, handler sets and values whose type another field decides are types of that namespace.
        if options.bindings || valued || layout.types.contains(where: \.open) || GesModelPlanner.usesData(layout) || GesModelPlanner.usesTypeValues(layout) { prologue.line("using GameEventScript.Runtime.Values;") }
        prologue.blank()
        let header = GesModelPlanner.header(layout)
        let suffix = GesSchemaPlanner.suffix(header, options)
        let support = "__GesModels" + suffix
        let values = "__GesModelValues" + suffix
        let qualifier = "global::" + space.map { $0 + "." }.joined()
        try GesModelPlanner.checkProtocols(layout, swift: false)
        if options.bindings || valued { try GesModelPlanner.checkDecoders(layout) }
        var document = GesCodeDocument(header: header, prologue: prologue.text, space: space)
        let computed = GesModelPlanner.computed(layout, GesComputedEmitter.helper(options.namespace, suffix), swift: false)
        // The callee that reads a document and the schema set that prints one: the schema set's, or those of the helper holding
        // the sources of this file.
        let holder = "__GesModelDocuments" + suffix
        // The helper that checks a schema set given to the readers of models that reach an open schema.
        let given = "__GesModelSets" + suffix
        let documents: GesModelPlanner.Documents?
        if !options.documents {
            documents = nil
        } else if let schemaSet {
            documents = (schemaSet.qualified + ".ReadDocument", schemaSet.qualified + ".Set", given)
        } else {
            documents = (holder + ".Read", holder + ".Set", given)
        }
        let documentType = options.documents ? try GesModelPlanner.documentType(layout, space) : ""
        // The document type holds a class per root with a property Value beside its static FromDocument, which a C# class of
        // either name cannot hold.
        for root in options.documents ? layout.roots : [] where root == "Value" || root == "FromDocument" {
            throw GesGeneratorError(
                GesGeneratorError.nameCollision,
                "The document type '\(documentType)' declares the class '\(root)' for that root, which C# cannot hold beside its member \(root)."
            )
        }
        let schemas = "__GesModelSchemas" + suffix
        // Bindings and documents concern the schemas only.
        let plain = schemasOnly(layout)
        // What another generation declares for this one, it references in that generation's namespace instead.
        for type in layout.types where !type.shared {
            let reads = plain.roots.contains(type.name) ? documents : nil
            document.units.append(
                GesCodeUnit(owner: type.name) { code in
                    if type.kind == .messages {
                        try messageSet(&code, layout, type, access, support, qualifier, values, schemas)
                    } else if type.kind == .message {
                        try record(
                            &code,
                            layout,
                            type,
                            access,
                            support,
                            qualifier,
                            bindings: false,
                            values: nil,
                            computed: computed,
                            documents: nil,
                            messageValues: values,
                            schemas: schemas
                        )
                    } else {
                        try record(&code, layout, type, access, support, qualifier, bindings: options.bindings, values: valued ? values : nil, computed: computed, documents: reads)
                    }
                }
            )
        }
        for protocolType in layout.protocols where !protocolType.shared {
            document.units.append(GesCodeUnit(owner: protocolType.name) { code in interfaceDeclaration(&code, layout, protocolType, access) })
        }
        // Ids of several values convert through the handle types of the schema set, or of the embedded sources.
        let idTypeSet = schemaSet.map { $0.qualified + ".Set" } ?? idTypesHolder(suffix) + ".Set"
        let declaredHandles = layout.handles.filter { !$0.shared }
        for handleType in declaredHandles {
            document.units.append(GesCodeUnit(owner: GesModelPlanner.handleName(handleType.name), write: { code in handle(&code, layout.handles, handleType, access, idTypeSet) }, handle: handleType.name))
        }
        if schemaSet == nil && holdsIdValues(declaredHandles) {
            let shared = options.split != .none
            document.units.append(GesCodeUnit(owner: "") { code in GesCSharpModelEmitter.idTypes(&code, idTypesHolder(suffix), layout.sources, layout.isBuiltin, shared) })
        }
        for set in GesModelPlanner.tagSets(layout) where !layout.sharedTagSets.contains(set.name) {
            document.units.append(
                GesCodeUnit(owner: set.name) { code in
                    try tagEnum(&code, set.name, set.tags, access, "/// <summary>The tag set <c>:\(set.name)</c>, in declared order.</summary>")
                }
            )
        }
        for union in GesModelPlanner.unions(layout) where !layout.sharedUnions.contains(union.union) {
            let unionTopLevel = topLevel
            document.units.append(
                GesCodeUnit(owner: union.union) { code in
                    // The nested types of the alternatives lie within the union's class, beside its alternatives.
                    var names: Names = reserved.map { ($0, "the inherited member " + $0) }
                    for alternative in union.alternatives { names.append((alternative.label, "the alternative " + alternative.label)) }
                    names.append(contentsOf: GesModelPlanner.unionTypes(union))
                    try GesSchemaPlanner.unique(union.union, names, unionTopLevel)
                    try declarations(&code, union, support, qualifier, union: union.union, access: access)
                }
            )
        }
        let stores = options.stores ? try GesModelPlanner.stores(layout, topLevel) : []
        let storeSet = schemaSet.map { $0.qualified + ".Set" } ?? "__GesModelDocuments" + suffix + ".Set"
        for store in stores { document.units.append(GesCodeUnit(owner: store.name, write: { code in self.store(&code, store, access, qualifier, storeSet, given) }, handle: store.handle.name)) }
        if options.bindings { document.units.append(GesCodeUnit(owner: "") { code in bindings(&code, plain, access, qualifier, support, computed) }) }
        if valued { document.units.append(GesCodeUnit(owner: "") { code in valueConversions(&code, layout, values, qualifier, support, computed) }) }
        if messages { document.units.append(GesCodeUnit(owner: "") { code in schemasHolder(&code, layout, schemas, schemaSet) }) }
        if let documents, !plain.roots.isEmpty {
            document.units.append(GesCodeUnit(owner: "") { code in documentTypeDeclaration(&code, plain, documentType, documents, access, qualifier) })
            if schemaSet == nil { document.units.append(GesCodeUnit(owner: "") { code in documentsHolder(&code, layout, "__GesModelDocuments" + suffix) }) }
        }
        // A store's state is a model root, so the stores add no reason of their own.
        if documents != nil && plain.roots.contains(where: { GesModelPlanner.reachesOpen(layout, $0) }) {
            document.units.append(GesCodeUnit(owner: "") { code in givenSets(&code, given, stores: stores.contains(where: \.open)) })
        }
        if let setName = schemaSet?.declared {
            document.units.append(GesCodeUnit(owner: "") { code in GesSchemaSetReference.writeCSharp(&code, setName, access, layout.sources, builtin: layout.isBuiltin, [], networks: false) })
        }
        let conversions = options.bindings || valued
        let geometry = GesModelPlanner.usesGeometry(layout)
        let data = GesModelPlanner.usesData(layout)
        let handleMaps = GesModelPlanner.usesHandleMaps(layout)
        let typeValues = GesModelPlanner.usesTypeValues(layout)
        document.units.append(
            GesCodeUnit(owner: "") { code in
                let open = layout.types.contains(where: \.open)
                let closedTags = GesModelPlanner.closedTags(layout)
                supportType(
                    &code,
                    support,
                    conversions: conversions,
                    geometry: geometry,
                    data: data,
                    open: open,
                    handleMaps: handleMaps,
                    typeValues: typeValues,
                    failures: GesModelPlanner.usesFailures(layout),
                    closedTags: closedTags,
                    qualifier: qualifier
                )
            }
        )
        if layout.types.contains(where: { !$0.derived.isEmpty }) {
            let values = options.bindings || valued || computed.needsValues(layout.types.map { ($0.name, $0.derived) })
            let math = GesComputedEmitter.usesMath(layout.types.map(\.derived))
            let spatial = GesComputedEmitter.usesSpatial(layout.types.map(\.derived))
            let integers = GesComputedEmitter.usesIntegers(layout.types.map(\.derived))
            let temporal = GesComputedEmitter.usesTemporal(layout.types.map(\.derived))
            document.units.append(GesCodeUnit(owner: "") { code in GesComputedLibrary.write(&code, computed.helper, swift: false, values: values, math: math, spatial: spatial, integers: integers, temporal: temporal) })
        }
        return document
    }

    // Reads a document of any root by its header, so that a host reading files of several kinds needs no switch on names.
    private static func documentTypeDeclaration(_ code: inout Code, _ layout: GesModelLayout, _ name: String, _ documents: GesModelPlanner.Documents, _ access: String, _ qualifier: String) {
        let open = layout.roots.contains { GesModelPlanner.reachesOpen(layout, $0) }
        code.line("/// <summary>A GES document of one of the model roots of this file, chosen by its header <c>:Schema(:Name)</c>.</summary>")
        code.line("\(access) abstract class \(name)")
        code.open("{")
        code.line("private \(name)()")
        code.open("{")
        code.close()
        for root in layout.roots {
            code.blank()
            code.line("/// <summary>A document of <c>:\(root)</c>.</summary>")
            code.line("public sealed class \(root) : \(name)")
            code.open("{")
            code.line("/// <summary>Holds a record.</summary>")
            code.line("/// <param name=\"value\">The record.</param>")
            code.line("public \(root)(\(qualifier)\(root) value)")
            code.open("{")
            code.line("Value = value;")
            code.close()
            code.blank()
            code.line("/// <summary>Gets the record.</summary>")
            code.line("public \(qualifier)\(root) Value { get; }")
            code.close()
        }
        code.blank()
        code.line("/// <summary>Reads GES document text whose header names a model root of this file, as that root's <c>FromDocument</c> does.</summary>")
        code.line("/// <param name=\"text\">The document text.</param>")
        if open { code.line(schemasParameter) }
        code.line("/// <returns>The document of the root its header names.</returns>")
        code.line("/// <exception cref=\"GesDocumentException\">The text is no document, names no root of this file (<c>document.schemaMismatch</c>), or")
        code.line("/// breaks its schema, with the <c>document.*</c> or <c>wire.*</c> code, the line, the column and the field path.</exception>")
        if open { code.line("/// <exception cref=\"ArgumentException\"><paramref name=\"schemas\"/> declares a root of this file differently than this file.</exception>") }
        code.line("public static \(name) FromDocument(string text\(open ? ", GesSchemaSet? schemas = null" : ""))")
        code.open("{")
        let expected = layout.roots.map { ", " + GesSchemaPlanner.literal($0, swift: false) }.joined()
        if open {
            code.line("if (schemas is not null)")
            code.open("{")
            for root in layout.roots { code.line("\(documents.given).Check(schemas, \(GesSchemaPlanner.literal(layout.type(root).lookup, swift: false)), \(qualifier)\(root).SchemaHash);") }
            code.close()
            code.blank()
            code.line("var document = schemas is null ? \(documents.read)(text\(expected)) : GesSchemaDocument.Read(schemas, text\(expected));")
        } else {
            code.line("var document = \(documents.read)(text\(expected));")
        }
        code.line("try")
        code.open("{")
        code.line("switch (document.Schema)")
        code.open("{")
        for (index, root) in layout.roots.enumerated() {
            code.line(index + 1 < layout.roots.count ? "case \(GesSchemaPlanner.literal(root, swift: false)):" : "default:")
            code.line("    return new \(root)(\(qualifier)\(root).FromGesValue(document.Value));")
        }
        code.close()
        code.close()
        code.line("catch (GesWireException error)")
        code.open("{")
        code.line("throw document.Locate(error);")
        code.close()
        code.close()
        code.close()
    }

    // The documentation of the parameter that takes another schema set than the embedded one.
    static let schemasParameter =
        "/// <param name=\"schemas\">The schema set to check against, such as one that <see cref=\"GesSchemaSet.Extend\"/> builds to add fields; the schema sources of this file when null.</param>"

    // The checks of a schema set that a caller gives to a reader or writer: it must declare the model's schema, or the store's
    // handle type, as this file does, apart from the fields it adds, which no hash holds.
    private static func givenSets(_ code: inout Code, _ name: String, stores: Bool) {
        code.line("/// <summary>Checks a schema set given in place of the schema sources of this file: only the fields it adds to open schemas may differ.</summary>")
        code.line("internal static class \(name)")
        code.open("{")
        code.line("internal static GesSchemaSet Check(GesSchemaSet schemas, string name, ulong hash)")
        code.open("{")
        code.line("try")
        code.open("{")
        code.line("if (schemas.Schema(name).Hash == hash) return schemas;")
        code.close()
        code.line("catch (GesSchemaException)")
        code.open("{")
        code.line("// The set declares no schema of that name.")
        code.close()
        code.blank()
        code.line("throw new global::System.ArgumentException(\"The schema set does not declare :\" + name + \" as this generated code does; build it on the set of the generated code.\", nameof(schemas));")
        code.close()
        if stores {
            code.blank()
            code.line("internal static GesHandleType HandleType(GesSchemaSet schemas, string name, GesHandleType own)")
            code.open("{")
            code.line("try")
            code.open("{")
            code.line("var type = schemas.HandleType(name);")
            code.line("if (type.LinkHash == own.LinkHash) return type;")
            code.close()
            code.line("catch (GesSchemaException)")
            code.open("{")
            code.line("// The set declares no handle type of that name.")
            code.close()
            code.blank()
            code.line("throw new global::System.ArgumentException(\"The schema set does not declare @\" + name + \" as this generated code does; build it on the set of the generated code.\", nameof(schemas));")
            code.close()
        }
        code.close()
    }

    // The schema sources of this file, parsed when a document is first read or printed, and the parsed set, which stores look
    // their handle types up in.
    private static func documentsHolder(_ code: inout Code, _ layout: GesModelLayout, _ holder: String) {
        code.line("/// <summary>The schema sources of this file, against which documents are read and printed.</summary>")
        code.line("internal static class \(holder)")
        code.open("{")
        code.line("private static GesSchemaSet? __set;")
        code.blank()
        code.line("internal static GesSchemaDocument Read(string text, params string[] roots) => GesSchemaDocument.Read(Set, text, roots);")
        code.blank()
        code.line("internal static GesSchemaSet Set => __set ??= " + GesSchemaPlanner.parseCall(layout.isBuiltin, swift: false))
        code.indent()
        for (index, source) in layout.sources.enumerated() {
            code.line("new GesSchemaSource(\(GesSchemaPlanner.literal(source.name, swift: false)), string.Join(\"\\n\", new[]")
            code.open("{")
            for line in GesSchemaPlanner.lines(source.text) { code.line(GesSchemaPlanner.literal(line, swift: false) + ",") }
            code.close(index + 1 < layout.sources.count ? "}))," : "})));")
        }
        code.dedent()
        code.close()
    }

    static func parameter(_ pascal: String) -> String {
        let name = GesSchemaPlanner.camel(pascal)
        return GesCSharpEmitter.keywords.contains(name) ? "@" + name : name
    }

    /// The read-only properties of the fields a schema lends with `with`.
    private static func interfaceDeclaration(_ code: inout Code, _ layout: GesModelLayout, _ protocolType: GesModelProtocol, _ access: String) {
        let refines = protocolType.takes.map { GesModelPlanner.protocolReference(layout, $0, swift: false) }
        code.line("/// <summary>The fields of the schema <c>:\(protocolType.name)</c>, which every model type that takes them unchanged with <c>with</c> has.</summary>")
        code.line("\(access) interface \(GesModelPlanner.protocolName(layout, protocolType.name, swift: false))\(refines.isEmpty ? "" : " : " + refines.joined(separator: ", "))")
        code.open("{")
        for (index, field) in GesModelPlanner.fields(GesModelType(name: protocolType.name, fields: protocolType.fields)).enumerated() {
            if index > 0 { code.blank() }
            code.line("/// <summary><c>\(escape(field.field.name + ": " + GesModelPlanner.describe(layout, field.field)))</c></summary>")
            code.line("\(self.type(field.value)) \(field.base) { get; }")
        }
        code.close()
    }

    private static func record(
        _ code: inout Code,
        _ layout: GesModelLayout,
        _ type: GesModelType,
        _ access: String,
        _ support: String,
        _ qualifier: String,
        bindings: Bool,
        values: String?,
        computed: GesComputedEmitter,
        documents: GesModelPlanner.Documents?,
        messageValues: String? = nil,
        schemas: String? = nil
    ) throws(GesGeneratorError) {
        if type.packed != nil {
            try packedRecord(&code, layout, type, access, support, qualifier, bindings: bindings, values: values, computed: computed, documents: documents)
            return
        }
        let fields = GesModelPlanner.fields(type)
        // A C# member cannot take the name of its type.
        var names: Names = [(type.name, "the type itself")] + reserved.map { ($0, "the inherited member " + $0) }
        names.append(("SchemaHash", "the generated member SchemaHash"))
        if bindings { names += ["ToExternalValue", "FromExternalValue"].map { ($0, "the generated member " + $0) } }
        if values != nil { names += ["ToGesValue", "ToStoredValue", "FromGesValue", "SchemaName", "ModelReader"].map { ($0, "the generated member " + $0) } }
        if documents != nil { for reserved in ["FromDocument", "ToDocument"] { names.append((reserved, "the generated member " + reserved)) } }
        if values != nil && !type.conversions.isEmpty { names.append(("From", "the generated member From")) }
        if messageValues != nil { names += (messageMembers + messageIdentityMembers).map { ($0, "the generated member " + $0) } }
        if bindings && fields.contains(where: { $0.field.name == "fields" }) {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "In '\(type.name)', the field fields and the generated field fields of its bindings share a name.")
        }
        // The values of the record defaults are held by a type named after the type.
        if bindings || values != nil, fields.contains(where: { $0.field.defaultValue?.kind == .record }), GesModelPlanner.topLevel(layout, swift: false).contains(type.name + "Defaults") {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "The record defaults of '\(type.name)' are generated as '\(type.name)Defaults', which hides the top-level type of that name.")
        }
        for field in fields {
            names.append((field.base, "the field " + field.field.name))
            nested(field.value, &names, field.field.name)
        }
        if type.open { names.append(("AddedFields", "the generated member AddedFields")) }
        for constant in type.constants { names.append((GesSchemaPlanner.pascal(constant.name), "the let " + constant.name)) }
        GesComputedEmitter.names(type.derived, type.name, swift: false, &names)
        try GesSchemaPlanner.unique(type.name, names, GesModelPlanner.topLevel(layout, swift: false))

        code.line(
            type.kind == .message
                ? "/// <summary>The model of the message <c>\(type.declared)</c>: its arguments and a Boolean per tag, a plain value that is never encoded and compares by value.</summary>"
                : "/// <summary>The model of the schema <c>:\(type.name)</c>: a plain value that is never encoded and compares by value.</summary>"
        )
        code.line("\(access) sealed class \(type.name) : IEquatable<\(type.name)>\(GesModelPlanner.adopted(layout, type, swift: false).map { ", " + $0 }.joined())\(type.kind == .message ? ", IGesMessageModel" : values != nil ? ", IGesModel" : "")")
        code.open("{")
        code.line(
            type.kind == .message
                ? "/// <summary>The hash of the message <c>\(type.declared)</c>, which wire code of it carries too; a test that compares it notices stale generated code.</summary>"
                : "/// <summary>The hash of the schema <c>:\(type.name)</c>, which wire records of it carry too; a test that compares it notices stale generated code.</summary>"
        )
        code.line("public const ulong SchemaHash = 0x\(GesSchemaLayoutJson.hex(type.hash))UL;")
        if type.kind == .message { messageIdentity(&code, type) } else if values != nil { modelIdentity(&code, type.name) }
        GesCSharpEmitter.lets(&code, type.constants)
        code.blank()
        // An open schema's added fields are one more member, a free Map after the declared fields.
        let members = GesModelPlanner.members(type, fields)
        let order = GesModelPlanner.readOrder(members)
        code.line("/// <summary>Creates a record with every field at its default or zero value: absent, empty or the first alternative.</summary>")
        code.line("public \(type.name)()")
        code.open("{")
        for index in order {
            if let named = GesModelPlanner.sibling(members, members[index]) {
                code.line("\(members[index].base) = \(members[named].base);")
            } else if let created = allocating(layout, members[index]) {
                code.line("\(members[index].base) = \(created);")
            }
        }
        code.close()
        if !members.isEmpty {
            code.blank()
            code.line("/// <summary>Creates a record from its fields.</summary>")
            var (documentation, parameters, assignments) = constructor(layout, members, order, absent: type.kind != .schema)
            if type.open { documentation[documentation.count - 1] = "/// <param name=\"addedFields\">The fields that the schema of this file does not declare; none by default.</param>" }
            for line in documentation { code.line(line) }
            code.line("public \(type.name)(\(parameters.joined(separator: ", ")))")
            code.open("{")
            for line in assignments { code.line(line) }
            code.close()
        }
        for field in fields {
            code.blank()
            code.line("/// <summary><c>\(escape(field.field.name + ": " + GesModelPlanner.describe(layout, field.field)))</c></summary>")
            // Both constructors assign a sibling default and a created object, so neither needs an initializer.
            let initial: String
            // Free data starts as its empty default value.
            if allocating(layout, field) != nil || GesModelPlanner.sibling(fields, field) != nil || isData(field.value) {
                initial = ""
            } else if let fallback = field.field.defaultValue, fallback.kind != .field {
                initial = native(layout, field.value, fallback)
            } else {
                initial = self.initial(field.value)
            }
            code.line("public \(self.type(field.value)) \(field.base) { get; set; }\(initial.isEmpty ? "" : " = " + initial + ";")")
        }
        if type.open {
            code.blank()
            code.line("/// <summary>Gets or sets the fields that the schema of this file does not declare, by name: those that <c>extend schema</c> adds in the schema set a")
            code.line("/// value was read with. A record is a normalized Record of its schema. Writing puts them back; the name of a declared field throws there.</summary>")
            code.line("public GesDataMap AddedFields { get; set; }")
        }
        computed.members(&code, type.name, type.derived, "public")
        code.blank()
        code.line("/// <summary>Compares every field by value.</summary>")
        code.line("/// <param name=\"other\">The other record.</param>")
        code.line("/// <returns>Whether both hold equal values.</returns>")
        code.line("public bool Equals(\(type.name)? other)")
        code.open("{")
        code.line("if (other is null) return false;")
        code.line("if (ReferenceEquals(this, other)) return true;")
        if members.isEmpty { code.line("return true;") }
        for (index, field) in members.enumerated() {
            let test = equal(field.value, field.base, "other." + field.base, support)
            let end = index == members.count - 1 ? ";" : ""
            code.line(index == 0 ? "return " + test + end : "    && " + test + end)
        }
        code.close()
        code.blank()
        code.line("/// <inheritdoc />")
        code.line("public override bool Equals(object? obj) => obj is \(type.name) other && Equals(other);")
        code.blank()
        code.line("/// <inheritdoc />")
        code.line("public override int GetHashCode()")
        code.open("{")
        code.line("unchecked")
        code.open("{")
        code.line("var hash = 17;")
        for field in members { code.line("hash = (hash * 31) + \(hash(field.value, field.base, support));") }
        code.line("return hash;")
        code.close()
        code.close()
        code.blank()
        operators(&code, type.name, "record")
        if bindings {
            code.blank()
            code.line("/// <summary>Wraps the record as the external value <c>:\(type.name)</c> of <see cref=\"GesTypes\"/>; scripts read its fields when they read them.</summary>")
            code.line("/// <returns>The GES value.</returns>")
            code.line("public GesValue ToExternalValue() => GesValue.GesExternal(new GesTypes.\(type.name)__Value(this));")
            code.blank()
            code.line("/// <summary>Reads a <c>:\(type.name)</c> that a script holds.</summary>")
            code.line("/// <param name=\"value\">The value.</param>")
            code.line("/// <returns>The record, or null for another value.</returns>")
            code.line("public static \(type.name)? FromExternalValue(in GesValue value) => value.ExternalValue is GesTypes.\(type.name)__Value held ? held.Record : null;")
        }
        if let values {
            code.blank()
            code.line("/// <summary>Converts the record into a plain GES Record of its fields, as <see cref=\"GesSchemaValues\"/> decodes the bytes of the record:")
            code.line("/// a lazy Record over a snapshot of the record taken now, which later changes of the record do not change.</summary>")
            code.line("/// <returns>The Record, with the computed fields at every depth.</returns>")
            code.line("public GesValue ToGesValue() => \(values).LazyValue(this);")
            code.blank()
            storedValue(&code, values)
            code.blank()
            code.line("/// <summary>Reads a Record of this schema, or a Map of only its fields, as <see cref=\"GesSchemaValues\"/> encodes it.</summary>")
            code.line("/// <param name=\"value\">The value.</param>")
            code.line("/// <returns>The record.</returns>")
            code.line("/// <exception cref=\"GesWireException\">A field does not convert: <c>wire.typeMismatch</c> at its path.</exception>")
            code.line("public static \(type.name) FromGesValue(GesValue value) => \(values).Read\(type.name)(value, \"\");")
            for conversion in type.conversions {
                let packed = layout.type(conversion.source).packed != nil
                code.blank()
                code.line("/// <summary>Narrows a <c>:\(conversion.source)</c> to this projection: every taken field along its path, absent where an optional Record")
                code.line("/// on the path is absent. It never fails, since the source holds valid values.</summary>")
                code.line("/// <param name=\"source\">The value to narrow.</param>")
                code.line("/// <returns>The projected value.</returns>")
                if !packed { code.line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"source\"/> is null.</exception>") }
                let argument = packed ? "source" : "source ?? throw new global::System.ArgumentNullException(nameof(source))"
                code.line("public static \(type.name) From(\(layout.type(conversion.source).space ?? qualifier)\(conversion.source) source) => \(values).\(type.name)__From__\(conversion.source)(\(argument));")
            }
        }
        if let documents {
            code.blank()
            code.line("/// <summary>Reads a record from GES document text with the header <c>:Schema(:\(type.name))</c>: the document is checked against")
            code.line("/// the schema sources of this file, and fields it leaves out take their defaults. Reading allocates and does no file I/O.</summary>")
            code.line("/// <param name=\"text\">The document text.</param>")
            let open = GesModelPlanner.reachesOpen(layout, type.name)
            let root = GesSchemaPlanner.literal(type.declared, swift: false)
            if open { code.line(schemasParameter) }
            code.line("/// <returns>The record.</returns>")
            code.line("/// <exception cref=\"GesDocumentException\">The text is no document, names another schema (<c>document.schemaMismatch</c>), or breaks")
            code.line("/// the schema, with the <c>document.*</c> or <c>wire.*</c> code, the line, the column and the field path.</exception>")
            if open { code.line("/// <exception cref=\"ArgumentException\"><paramref name=\"schemas\"/> declares <c>:\(type.name)</c> differently than this file.</exception>") }
            code.line("public static \(type.name) FromDocument(string text\(open ? ", GesSchemaSet? schemas = null" : ""))")
            code.open("{")
            code.line(
                open
                    ? "var document = schemas is null ? \(documents.read)(text, \(root)) : GesSchemaDocument.Read(\(givenCheck(type, documents.given)), text, \(root));"
                    : "var document = \(documents.read)(text, \(root));"
            )
            code.line("try")
            code.open("{")
            code.line("return FromGesValue(document.Value);")
            code.close()
            code.line("catch (GesWireException error)")
            code.open("{")
            code.line("throw document.Locate(error);")
            code.close()
            code.close()
            toDocument(&code, type, open ? "schemas is null ? \(documents.set) : \(givenCheck(type, documents.given))" : documents.set, open: open)
        }
        if let messageValues { messageConversions(&code, type, messageValues, schemas!) }
        for field in fields { try declarations(&code, field.value, support, qualifier) }
        code.close()
    }

    // A packed type that wire code declares itself, without conversions, as the model code of the same schema declares it.
    static func packedType(_ code: inout Code, _ layout: GesModelLayout, _ name: String, _ access: String, _ qualifier: String, _ wire: ((inout Code) -> Void)?) throws(GesGeneratorError) {
        let type = layout.types.first { $0.name == name }!
        try packedRecord(&code, layout, type, access, "", qualifier, bindings: false, values: nil, computed: GesModelPlanner.computed(layout, "", swift: false), documents: nil, members: wire)
    }

    // A packed schema's model: a struct over one word whose fields are properties at their bits, so that a list of them is a
    // dense array of words; wire code of the same schema holds the same word. Equality and hashing compare the word.
    private static func packedRecord(
        _ code: inout Code,
        _ layout: GesModelLayout,
        _ type: GesModelType,
        _ access: String,
        _ support: String,
        _ qualifier: String,
        bindings: Bool,
        values: String?,
        computed: GesComputedEmitter,
        documents: GesModelPlanner.Documents?,
        members: ((inout Code) -> Void)? = nil
    ) throws(GesGeneratorError) {
        let fields = GesModelPlanner.fields(type)
        let packedLayout = type.packed!
        let wire = packedLayout.type(type.name)
        let raw = GesCSharpEmitter.packedRaw(wire.packedWidth)
        var names: Names = [(type.name, "the type itself")] + reserved.map { ($0, "the inherited member " + $0) }
        names += ["SchemaHash", "Bits", "RawValue", "IsValid", "FromRaw", "FromRawUnchecked"].map { ($0, "the generated member " + $0) }
        // A packed wire root that the wire code declares itself also holds the wire members.
        if members != nil { names += packedWireMembers.map { ($0, "the wire member " + $0) } }
        if bindings { names += ["ToExternalValue", "FromExternalValue"].map { ($0, "the generated member " + $0) } }
        if values != nil { names += ["ToGesValue", "ToStoredValue", "FromGesValue", "SchemaName", "ModelReader"].map { ($0, "the generated member " + $0) } }
        if documents != nil { for reserved in ["FromDocument", "ToDocument"] { names.append((reserved, "the generated member " + reserved)) } }
        if bindings && fields.contains(where: { $0.field.name == "fields" }) {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "In '\(type.name)', the field fields and the generated field fields of its bindings share a name.")
        }
        if bindings || values != nil, fields.contains(where: { $0.field.defaultValue?.kind == .record }), GesModelPlanner.topLevel(layout, swift: false).contains(type.name + "Defaults") {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "The record defaults of '\(type.name)' are generated as '\(type.name)Defaults', which hides the top-level type of that name.")
        }
        for field in fields {
            names.append((field.base, "the field " + field.field.name))
            names.append(("With" + field.base, "the generated member With" + field.base))
            nested(field.value, &names, field.field.name)
        }
        for constant in type.constants { names.append((GesSchemaPlanner.pascal(constant.name), "the let " + constant.name)) }
        GesComputedEmitter.names(type.computed, type.name, swift: false, &names)
        try GesSchemaPlanner.unique(type.name, names, GesModelPlanner.topLevel(layout, swift: false))

        var packed: [GesCSharpEmitter.PackedField] = []
        let bits = GesCSharpEmitter.packedLayout(packedLayout, wire)
        for index in fields.indices {
            let value = fields[index].value
            let nestedRaw = value.kind == .schema ? GesCSharpEmitter.packedRaw(packedLayout.type(value.model.schema).packedWidth) : nil
            packed.append(
                GesCSharpEmitter.PackedField(field: bits[index].field, shift: bits[index].shift, width: bits[index].width, member: fields[index].base, type: plain(value, qualifier), nestedRaw: nestedRaw)
            )
        }

        code.line("/// <summary>The model of the packed schema <c>:\(type.name)</c>: one \(wire.packedWidth)-bit word, whose fields lie at their bits from the least")
        code.line("/// significant bit in declared order, as the record's wire bytes hold them. <c>default</c> is the word 0, not the defaults.</summary>")
        code.line("\(access) struct \(type.name) : IEquatable<\(type.name)>\(GesModelPlanner.adopted(layout, type, swift: false).map { ", " + $0 }.joined())\(values != nil && type.kind != .message ? ", IGesModel" : "")")
        code.open("{")
        code.line("/// <summary>The hash of the schema <c>:\(type.name)</c>, which wire records of it carry too; a test that compares it notices stale generated code.</summary>")
        code.line("public const ulong SchemaHash = 0x\(GesSchemaLayoutJson.hex(type.hash))UL;")
        if values != nil, type.kind != .message { modelIdentity(&code, type.name) }
        code.blank()
        code.line("/// <summary>The bits that the fields take, those of the record on the wire; the word's other bits are zero.</summary>")
        code.line("public const int Bits = \(wire.packedBits);")
        GesCSharpEmitter.lets(&code, type.constants)
        code.blank()
        code.line("private \(raw) _raw;")
        code.blank()
        code.line("private \(type.name)(\(raw) raw) => _raw = raw;")
        if !fields.isEmpty {
            var trailing = fields.count
            while trailing > 0 && fields[trailing - 1].field.defaultValue != nil { trailing -= 1 }
            code.blank()
            code.line("/// <summary>Creates a record from its fields.</summary>")
            for field in fields {
                let note = GesModelPlanner.sibling(fields, field).map { "; null takes <c>\(fields[$0].field.name)</c>" } ?? ""
                code.line("/// <param name=\"\(GesSchemaPlanner.camel(field.base))\">The field <c>\(field.field.name)</c>\(note).</param>")
            }
            code.line("/// <exception cref=\"ArgumentOutOfRangeException\">A value lies outside its field.</exception>")
            let parameters = fields.enumerated().map { index, field in
                let optional = index >= trailing
                return GesModelPlanner.sibling(fields, field) == nil
                    ? "\(self.type(field.value)) \(parameter(field.base))\(optional ? " = " + native(layout, field.value, field.field.defaultValue!) : "")"
                    : "\(plain(field.value))? \(parameter(field.base))\(optional ? " = null" : "")"
            }
            code.line("public \(type.name)(\(parameters.joined(separator: ", ")))")
            code.open("{")
            code.line("_raw = 0;")
            for index in GesModelPlanner.readOrder(fields) {
                let field = fields[index]
                let fallback = GesModelPlanner.sibling(fields, field).map { " ?? " + fields[$0].base } ?? ""
                code.line("\(field.base) = \(parameter(field.base))\(fallback);")
            }
            code.close()
        }
        code.blank()
        code.line("/// <summary>Gets the word, whose first <see cref=\"Bits\"/> bits, written little-endian, are the record's wire bytes.</summary>")
        code.line("public readonly \(raw) RawValue => _raw;")
        code.blank()
        code.line("/// <summary>Tests whether a word holds a valid value in every field: an index within its range or tag set and zero bits")
        code.line("/// above <see cref=\"Bits\"/>.</summary>")
        code.line("/// <param name=\"raw\">The word.</param>")
        code.line("/// <returns>Whether the word is a record of this schema.</returns>")
        var checks = GesCSharpEmitter.packedChecks(packed)
        if wire.packedBits < wire.packedWidth { checks.insert("((ulong)raw >> \(wire.packedBits)) == 0", at: 0) }
        code.line("public static bool IsValid(\(raw) raw) => \(checks.isEmpty ? "true" : checks.joined(separator: " && "));")
        code.blank()
        code.line("/// <summary>Reads a word from foreign data, checked as decoding checks it.</summary>")
        code.line("/// <param name=\"raw\">The word.</param>")
        code.line("/// <returns>The record, or null when the word is not valid.</returns>")
        code.line("public static \(type.name)? FromRaw(\(raw) raw) => IsValid(raw) ? new \(type.name)(raw) : null;")
        code.blank()
        code.line("/// <summary>Takes a word whose validity is known, without checking it; an invalid word gives values outside their fields.</summary>")
        code.line("/// <param name=\"raw\">The word.</param>")
        code.line("/// <returns>The record.</returns>")
        code.line("public static \(type.name) FromRawUnchecked(\(raw) raw) => new \(type.name)(raw);")
        for (index, field) in fields.enumerated() {
            code.blank()
            code.line("/// <summary><c>\(escape(field.field.name + ": " + GesModelPlanner.describe(layout, field.field)))</c></summary>")
            code.line("/// <exception cref=\"ArgumentOutOfRangeException\">A value set lies outside the field.</exception>")
            code.line("public \(self.type(field.value)) \(field.base)")
            code.open("{")
            GesCSharpEmitter.packedAccessors(&code, packed[index], raw)
            code.close()
            code.blank()
            code.line("/// <summary>Copies the record with another <c>\(field.field.name)</c>.</summary>")
            code.line("/// <param name=\"value\">The value.</param>")
            code.line("/// <returns>The copy.</returns>")
            code.line("/// <exception cref=\"ArgumentOutOfRangeException\">The value lies outside the field.</exception>")
            code.line("public \(type.name) With\(field.base)(\(self.type(field.value)) value)")
            code.open("{")
            code.line("var copy = this;")
            code.line("copy.\(field.base) = value;")
            code.line("return copy;")
            code.close()
        }
        computed.members(&code, type.name, type.computed, "public")
        code.blank()
        code.line("/// <summary>Compares the words.</summary>")
        code.line("/// <param name=\"other\">The other record.</param>")
        code.line("/// <returns>Whether both hold equal values.</returns>")
        code.line("public bool Equals(\(type.name) other) => _raw == other._raw;")
        code.blank()
        code.line("/// <inheritdoc />")
        code.line("public override bool Equals(object? obj) => obj is \(type.name) other && Equals(other);")
        code.blank()
        code.line("/// <inheritdoc />")
        code.line("public override int GetHashCode() => _raw.GetHashCode();")
        code.blank()
        code.line("/// <summary>Compares two records by their words.</summary>")
        code.line("/// <param name=\"left\">The first value.</param>")
        code.line("/// <param name=\"right\">The second value.</param>")
        code.line("/// <returns>Whether both are equal.</returns>")
        code.line("public static bool operator ==(\(type.name) left, \(type.name) right) => left._raw == right._raw;")
        code.blank()
        code.line("/// <summary>Compares two records by their words.</summary>")
        code.line("/// <param name=\"left\">The first value.</param>")
        code.line("/// <param name=\"right\">The second value.</param>")
        code.line("/// <returns>Whether they differ.</returns>")
        code.line("public static bool operator !=(\(type.name) left, \(type.name) right) => left._raw != right._raw;")
        if bindings {
            code.blank()
            code.line("/// <summary>Wraps the record as the external value <c>:\(type.name)</c> of <see cref=\"GesTypes\"/>; scripts read its fields when they read them.</summary>")
            code.line("/// <returns>The GES value.</returns>")
            code.line("public GesValue ToExternalValue() => GesValue.GesExternal(new GesTypes.\(type.name)__Value(this));")
            code.blank()
            code.line("/// <summary>Reads a <c>:\(type.name)</c> that a script holds.</summary>")
            code.line("/// <param name=\"value\">The value.</param>")
            code.line("/// <returns>The record, or null for another value.</returns>")
            code.line("public static \(type.name)? FromExternalValue(in GesValue value) => value.ExternalValue is GesTypes.\(type.name)__Value held ? held.Record : null;")
        }
        if let values {
            code.blank()
            code.line("/// <summary>Converts the record into a plain GES Record of its fields, as <see cref=\"GesSchemaValues\"/> decodes the bytes of the record:")
            code.line("/// a lazy Record over a copy of the record; a List of many packed records is faster through their words.</summary>")
            code.line("/// <returns>The Record, with the computed fields at every depth.</returns>")
            code.line("public GesValue ToGesValue() => \(values).LazyValue(this);")
            code.blank()
            storedValue(&code, values)
            code.blank()
            code.line("/// <summary>Reads a Record of this schema, or a Map of only its fields, as <see cref=\"GesSchemaValues\"/> encodes it.</summary>")
            code.line("/// <param name=\"value\">The value.</param>")
            code.line("/// <returns>The record.</returns>")
            code.line("/// <exception cref=\"GesWireException\">A field does not convert: <c>wire.typeMismatch</c> at its path.</exception>")
            code.line("public static \(type.name) FromGesValue(GesValue value) => \(values).Read\(type.name)(value, \"\");")
        }
        if let documents {
            code.blank()
            code.line("/// <summary>Reads a record from GES document text with the header <c>:Schema(:\(type.name))</c>, as the records of this file do.</summary>")
            code.line("/// <param name=\"text\">The document text.</param>")
            code.line("/// <returns>The record.</returns>")
            code.line("/// <exception cref=\"GesDocumentException\">The text is no document, names another schema or breaks the schema.</exception>")
            code.line("public static \(type.name) FromDocument(string text)")
            code.open("{")
            code.line("var document = \(documents.read)(text, \(GesSchemaPlanner.literal(type.declared, swift: false)));")
            code.line("try")
            code.open("{")
            code.line("return FromGesValue(document.Value);")
            code.close()
            code.line("catch (GesWireException error)")
            code.open("{")
            code.line("throw document.Locate(error);")
            code.close()
            code.close()
            toDocument(&code, type, documents.set)
        }
        members?(&code)
        for field in fields { try declarations(&code, field.value, support, qualifier) }
        code.close()
    }

    static func operators(_ code: inout Code, _ name: String, _ what: String) {
        code.line("/// <summary>Compares two \(what)s by value.</summary>")
        code.line("/// <param name=\"left\">The first value.</param>")
        code.line("/// <param name=\"right\">The second value.</param>")
        code.line("/// <returns>Whether both are null or equal.</returns>")
        code.line("public static bool operator ==(\(name)? left, \(name)? right) => left is null ? right is null : left.Equals(right);")
        code.blank()
        code.line("/// <summary>Compares two \(what)s by value.</summary>")
        code.line("/// <param name=\"left\">The first value.</param>")
        code.line("/// <param name=\"right\">The second value.</param>")
        code.line("/// <returns>Whether they differ.</returns>")
        code.line("public static bool operator !=(\(name)? left, \(name)? right) => !(left == right);")
    }

    static func nested(_ value: GesModelPlanValue, _ names: inout Names, _ field: String) {
        if !value.nested.isEmpty && !value.beside { names.append((value.nested, GesSchemaPlanner.nestedTypeOrigin + "of the field " + field)) }
        if let element = value.element { nested(element, &names, field) }
        for alternative in value.alternatives { nested(alternative, &names, field) }
    }

    static func escape(_ text: String) -> String {
        var result = ""
        for character in text {
            switch character {
            case "&": result += "&amp;"
            case "<": result += "&lt;"
            case ">": result += "&gt;"
            default: result.append(character)
            }
        }
        return result
    }

    // A union subclass named after a schema hides that schema's type, so its members name schema types with `global::`.
    // Outside its owner, as in the generated type set, a nested type also names the owner.
    static func type(_ value: GesModelPlanValue, _ qualifier: String = "", _ owner: String? = nil) -> String { plain(value, qualifier, owner) + (value.nullable ? "?" : "") }

    static func nested(_ value: GesModelPlanValue, _ qualifier: String, _ owner: String?) -> String {
        if !value.tagSet.isEmpty { return (value.model.space ?? qualifier) + value.tagSet }
        if value.inUnion { return (value.space ?? qualifier) + value.holder + value.nested }
        if let space = value.ownerSpace { return space + value.nested }
        return owner.map { qualifier + $0 + "." + value.nested } ?? value.nested
    }

    static func plain(_ value: GesModelPlanValue, _ qualifier: String = "", _ owner: String? = nil) -> String {
        switch value.kind {
        case .boolean: "bool"
        case .number: value.model.integer ? "long" : "double"
        case .tag: value.closedTag ? nested(value, qualifier, owner) : "string"
        case .text: "string"
        case .bytes: "byte[]"
        case .list: "List<\(type(value.element!, qualifier, owner))>"
        case .dice: "List<int>"
        case .point: "GesPoint"
        case .vector: "GesVector"
        case .box: "GesBox"
        case .poly: "GesPoly"
        case .disc: "GesDisc"
        case .map: "GesDataMap"
        case .values: "GesDataList"
        case .typeValue: "GesTypeReference"
        case .handler: "GesMessageSignature"
        case .handlerSet: "GesHandlerSet"
        case .dependent: "GesDataValue"
        case .handle: (value.model.space ?? qualifier) + GesModelPlanner.handleName(value.model.handle)
        case .handleMap: "Dictionary<\(type(value.key!, qualifier, owner)), \(type(value.element!, qualifier, owner))>"
        case .schema: (value.model.space ?? qualifier) + value.model.schema
        case .union, .nothing, .flags: nested(value, qualifier, owner)
        case .temporal: GesTemporalPlan.typeName(value.model.temporal)
        case .failure:
            value.hasDetails
                ? "GesModelFailure<\(type(value.alternatives[0], qualifier, owner)), \(type(value.alternatives[1], qualifier, owner))>"
                : type(value.alternatives[0], qualifier, owner)
        }
    }

    private static func isReference(_ value: GesModelPlanValue) -> Bool {
        switch value.kind {
        case .text, .bytes, .typeValue, .handler, .list, .dice, .union, .poly, .handleMap: true
        case .schema: !value.model.packed
        case .tag: !value.closedTag
        case .failure: !value.hasDetails && isReference(value.alternatives[0])
        default: false
        }
    }

    // A literal default as a native constant; a record calls the constructor of its model.
    static func native(_ layout: GesModelLayout, _ value: GesModelPlanValue, _ fallback: GesLayoutDefault, _ qualifier: String = "", _ owner: String? = nil) -> String {
        if GesModelPlanner.fill(value, fallback) {
            return
                "new \(plain(value, qualifier, owner))(global::System.Linq.Enumerable.Select<int, \(type(value.element!, qualifier, owner))>(global::System.Linq.Enumerable.Range(0, \(value.model.max!)), _ => \(native(layout, value.element!, fallback, qualifier, owner))))"
        }
        return switch fallback.kind {
        case .boolean: fallback.boolean ? "true" : "false"
        case .tag where value.closedTag: plain(value, qualifier, owner) + "." + GesSchemaPlanner.pascal(fallback.value)
        // A date and time default is its canonical text, which the type reads.
        case .text where value.kind == .temporal: "\(plain(value)).Parse(\(literal(fallback.value)))!.Value"
        case .tag, .text: literal(fallback.value)
        case .record: recordNative(layout, value, fallback, qualifier)
        case .empty: isData(value) ? "default" : "new \(plain(value, qualifier, owner))()"
        default: GesModelPlanner.number(value, fallback)
        }
    }

    // A record literal as a call of the model's constructor, which resolves sibling defaults as for any caller: the fields the
    // literal names, and every other parameter without a C# default, before the last field without a schema default, as the
    // field's own literal default, or null for a sibling default or an absent field. A field without a default that the
    // literal leaves out is optional or accepts nothing, so its parameter is nullable.
    private static func recordNative(_ layout: GesModelLayout, _ value: GesModelPlanValue, _ fallback: GesLayoutDefault, _ qualifier: String) -> String {
        let fields = GesModelPlanner.fields(layout.type(value.model.schema))
        let named = GesModelPlanner.entries(layout, value, fallback)
        var trailing = fields.count
        while trailing > 0 && fields[trailing - 1].field.defaultValue != nil { trailing -= 1 }
        var arguments: [String] = []
        for (index, field) in fields.enumerated() {
            let argument: String
            if let entry = named.first(where: { $0.field.field.name == field.field.name }) {
                argument = native(layout, field.value, entry.value, qualifier, value.model.schema)
            } else if index >= trailing {
                continue
            } else if let own = field.field.defaultValue, own.kind != .field {
                argument = native(layout, field.value, own, qualifier, value.model.schema)
            } else {
                argument = "null"
            }
            arguments.append("\(parameter(field.base)): \(argument)")
        }
        return "new \(plain(value, qualifier))(\(arguments.joined(separator: ", ")))"
    }

    // The GES value that a field left out of a Record or Map takes: its literal default, the value of the sibling it names,
    // or else `missing`.
    // A record default reads the value that `defaults` built once for the field.
    private static func held(_ layout: GesModelLayout, _ fields: [GesModelPlanField], _ index: Int, _ owner: String, _ qualifier: String, _ support: String, _ defaults: String, _ sibling: (Int) -> String, _ missing: String) -> String {
        let field = fields[index]
        let key = "fields.Get(\(literal(field.field.name)))"
        guard let fallback = field.field.defaultValue else { return missing }
        switch fallback.kind {
        case .field: return "\(key) ?? \(sibling(GesModelPlanner.sibling(fields, field)!))"
        case .tag where !GesModelPlanner.fill(field.value, fallback): return "\(key) ?? GesValue.GesTag(\(literal(fallback.value)))"
        case .record: return "\(key) ?? \(defaults).\(field.base)"
        case .empty: return "\(key) ?? \(isData(field.value) ? plain(field.value) + ".Empty.ToValue()" : "GesValue.GesList(global::System.Array.Empty<GesValue>())")"
        default: return "\(key) ?? \(encode(field.value, owner, native(layout, field.value, fallback, qualifier, owner), qualifier, support, nullable: false, plain: true))"
        }
    }

    // A field's GES value inline, following defaults to siblings; nothing when no value or default is left.
    private static func inline(_ layout: GesModelLayout, _ fields: [GesModelPlanField], _ index: Int, _ owner: String, _ qualifier: String, _ support: String, _ defaults: String) -> String {
        held(layout, fields, index, owner, qualifier, support, defaults, { inline(layout, fields, $0, owner, qualifier, support, defaults) }, "\(support).Field(fields, \(literal(fields[index].field.name)))")
    }

    // The GES values of a type's record defaults in a class of their own, built once on first use, so that a left-out record
    // field neither creates a model nor encodes one on every read.
    private static func defaults(_ code: inout GesSchemaPlanner.Code, _ layout: GesModelLayout, _ fields: [GesModelPlanField], _ name: String, _ owner: String, _ qualifier: String, _ support: String) {
        let records = fields.filter { $0.field.defaultValue?.kind == .record }
        if records.isEmpty { return }
        code.line("// The values of the record defaults of :\(owner), built once.")
        code.line("private static class \(name)")
        code.open("{")
        for field in records {
            code.line("internal static readonly GesValue \(field.base) = \(encode(field.value, owner, native(layout, field.value, field.field.defaultValue!, qualifier), qualifier, support, nullable: false, plain: true));")
        }
        code.close()
        code.blank()
    }

    // The initial value of a field that creates an object, which the parameterless constructor assigns, so that the other
    // constructor, which assigns every field, creates none in vain; nil for a constant or no initial value.
    private static func allocating(_ layout: GesModelLayout, _ field: GesModelPlanField) -> String? {
        if isData(field.value) { return nil }
        if let fallback = field.field.defaultValue, fallback.kind == .record || fallback.kind == .empty { return native(layout, field.value, fallback) }
        if GesModelPlanner.fill(field.value, field.field.defaultValue) { return native(layout, field.value, field.field.defaultValue!) }
        if field.field.defaultValue != nil || field.value.nullable { return nil }
        if field.value.kind == .schema && field.value.model.packed { return nil }
        switch field.value.kind {
        case .list, .dice, .schema, .union, .poly, .handleMap: return initial(field.value)
        default: return nil
        }
    }

    // The zero value of a property that the type's default would not give: empty texts and lists, new records, the first
    // alternative of a union.
    private static func initial(_ value: GesModelPlanValue) -> String {
        if value.nullable { return "" }
        switch value.kind {
        case .text: return "\"\""
        case .bytes: return "global::System.Array.Empty<byte>()"
        case .tag where !value.closedTag: return "\"\""
        case .typeValue: return "GesTypeReference.Parse(\":Type\")"
        case .handler: return "GesMessageSignature.Empty"
        case .list, .dice, .handleMap: return "new \(plain(value))()"
        case .schema where value.model.packed: return ""
        case .schema: return "new \(value.model.space ?? "")\(value.model.schema)()"
        case .union: return "new \(value.inUnion ? (value.space ?? "") + value.holder : value.ownerSpace ?? "")\(value.nested).\(value.alternatives[0].label)(\(zero(value.alternatives[0])))"
        case .poly: return "new GesPoly(global::System.Array.Empty<GesPoint>())"
        default: return ""
        }
    }

    private static func zero(_ value: GesModelPlanValue) -> String {
        if value.nullable { return "null" }
        switch value.kind {
        case .failure: return value.hasDetails ? "new \(plain(value))(\(zero(value.alternatives[0])))" : zero(value.alternatives[0])
        case .boolean: return "false"
        case .number: return value.model.integer ? "0L" : "0d"
        case .tag where value.closedTag: return "default(\(value.inUnion ? plain(value) : value.nested))"
        case .flags: return "default(\(value.inUnion ? plain(value) : value.nested))"
        case .point, .vector, .box, .disc, .map, .values, .handlerSet, .dependent, .handle, .temporal: return "default(\(plain(value)))"
        default: return initial(value)
        }
    }

    // Nested lists compare and hash through lambdas whose parameters are numbered by depth: x0 and y0, then x1 and y1.
    static func equal(_ value: GesModelPlanValue, _ left: String, _ right: String, _ support: String, _ depth: Int = 0, _ qualifier: String = "") -> String {
        if value.kind == .list || value.kind == .dice { return "\(support).ListEquals(\(left), \(right), \(comparer(value, support, depth, qualifier)))" }
        if value.kind == .handleMap { return "\(support).MapEquals(\(left), \(right), \(comparer(value, support, depth, qualifier)))" }
        if value.kind == .bytes { return "\(support).BytesEquals(\(left), \(right))" }
        return "EqualityComparer<\(type(value, qualifier))>.Default.Equals(\(left), \(right))"
    }

    private static func comparer(_ list: GesModelPlanValue, _ support: String, _ depth: Int, _ qualifier: String) -> String {
        let (x, y) = ("x\(depth)", "y\(depth)")
        if list.kind == .dice { return "(\(x), \(y)) => \(x) == \(y)" }
        return "(\(x), \(y)) => \(equal(list.element!, x, y, support, depth + 1, qualifier))"
    }

    static func hash(_ value: GesModelPlanValue, _ expression: String, _ support: String, _ depth: Int = 0) -> String {
        if value.kind == .list || value.kind == .dice { return "\(support).ListHash(\(expression), \(elementHash(value, support, depth)))" }
        if value.kind == .handleMap { return "\(support).MapHash(\(expression), \(elementHash(value, support, depth)))" }
        if value.kind == .bytes { return "\(support).BytesHash(\(expression))" }
        if value.kind == .number && !value.model.integer { return "\(support).Hash(\(expression))" }
        if isReference(value) || value.nullable { return "(\(expression)?.GetHashCode() ?? 0)" }
        return "\(expression).GetHashCode()"
    }

    private static func elementHash(_ list: GesModelPlanValue, _ support: String, _ depth: Int) -> String {
        let x = "x\(depth)"
        return list.kind == .dice ? "\(x) => \(x)" : "\(x) => " + hash(list.element!, x, support, depth + 1)
    }

    // A closed Tag's enum, nested in its record or, for a named tag set, declared once beside the records.
    static func tagEnum(_ code: inout Code, _ name: String, _ tags: [String], _ access: String, _ summary: String) throws(GesGeneratorError) {
        try GesSchemaPlanner.unique(name, tags.map { (GesSchemaPlanner.pascal($0), "the tag #" + $0) })
        code.line(summary)
        code.line("\(access) enum \(name)")
        code.open("{")
        for tag in tags {
            code.line("/// <summary>The tag <c>#\(tag)</c>.</summary>")
            code.line(GesSchemaPlanner.pascal(tag) + ",")
        }
        code.close()
    }

    // The nested types of a value, in its record; those of a named union, beside the records in the unit of that union.
    static func declarations(
        _ code: inout Code,
        _ value: GesModelPlanValue,
        _ support: String,
        _ qualifier: String,
        union: String? = nil,
        access: String = "public"
    ) throws(GesGeneratorError) {
        if value.inUnion && (union == nil || (!value.union.isEmpty && value.union != union)) { return }
        let top = !value.union.isEmpty && value.union == union
        if value.closedTag {
            if !value.tagSet.isEmpty { return }
            code.blank()
            try tagEnum(&code, value.nested, value.model.tags, access, "/// <summary>The tags, in declared order.</summary>")
        } else if value.kind == .flags {
            try GesSchemaPlanner.unique(value.nested, value.model.tags.map { (GesSchemaPlanner.pascal($0), "the member #" + $0) })
            GesCSharpEmitter.flagsDeclaration(&code, value.nested, value.model.tags, access)
        } else if value.kind == .union {
            try self.union(&code, value, support, qualifier, union, access, top)
        } else if value.kind == .failure {
            try declarations(&code, value.alternatives[0], support, qualifier, union: union, access: access)
        } else if let element = value.element {
            try declarations(&code, element, support, qualifier, union: union, access: access)
        }
    }

    private static func union(
        _ code: inout Code,
        _ value: GesModelPlanValue,
        _ support: String,
        _ qualifier: String,
        _ union: String?,
        _ access: String,
        _ top: Bool
    ) throws(GesGeneratorError) {
        var names: Names = reserved.map { ($0, "the inherited member " + $0) }
        for alternative in value.alternatives { names.append((alternative.label, "the alternative " + alternative.label)) }
        try GesSchemaPlanner.unique(value.nested, names)
        if !top { code.blank() }
        code.line(
            top
                ? "/// <summary>The union <c>:\(value.union)</c>: its alternatives, one sealed subclass each, in declared order.</summary>"
                : "/// <summary>The alternatives, one sealed subclass each, in declared order.</summary>"
        )
        code.line("\(access) abstract class \(value.nested) : IEquatable<\(value.nested)>")
        code.open("{")
        code.line("private \(value.nested)()")
        code.open("{")
        code.close()
        code.blank()
        code.line("/// <summary>Compares the alternative and its value.</summary>")
        code.line("/// <param name=\"other\">The other value.</param>")
        code.line("/// <returns>Whether both are the same alternative with equal values.</returns>")
        code.line("public abstract bool Equals(\(value.nested)? other);")
        code.blank()
        code.line("/// <inheritdoc />")
        code.line("public override bool Equals(object? obj) => obj is \(value.nested) other && Equals(other);")
        code.blank()
        code.line("/// <inheritdoc />")
        code.line("public abstract override int GetHashCode();")
        code.blank()
        operators(&code, value.nested, "value")
        for (index, alternative) in value.alternatives.enumerated() {
            let type = self.type(alternative, qualifier)
            code.blank()
            code.line("/// <summary>The alternative <c>:\(alternative.label)</c>.</summary>")
            code.line("public sealed class \(alternative.label) : \(value.nested)")
            code.open("{")
            if alternative.hasDetails {
                let (tag, details) = (Self.type(alternative.alternatives[0], qualifier), Self.type(alternative.alternatives[1], qualifier))
                code.line("/// <summary>Creates the alternative from a reason.</summary>")
                code.line("/// <param name=\"tag\">The reason.</param>")
                code.line("/// <param name=\"details\">What the failure says about it, or null.</param>")
                code.line("public \(alternative.label)(\(tag) tag, \(details) details = null)")
                code.open("{")
                code.line("Value = new \(type)(tag, details);")
                code.close()
                code.blank()
            }
            code.line("/// <summary>Creates the alternative.</summary>")
            code.line("/// <param name=\"value\">Its value.</param>")
            code.line("public \(alternative.label)(\(type) value)")
            code.open("{")
            code.line("Value = value;")
            code.close()
            code.blank()
            code.line("/// <summary>Gets or sets the value.</summary>")
            code.line("public \(type) Value { get; set; }")
            code.blank()
            code.line("/// <inheritdoc />")
            code.line("public override bool Equals(\(value.nested)? other) => other is \(alternative.label) alternative && \(equal(alternative, "Value", "alternative.Value", support, 0, qualifier));")
            code.blank()
            code.line("/// <inheritdoc />")
            code.line("public override int GetHashCode() => unchecked((\(index) * 397) ^ \(hash(alternative, "Value", support)));")
            code.close()
        }
        if top {
            for alternative in value.alternatives { try declarations(&code, alternative, support, qualifier, union: union, access: "public") }
        }
        code.close()
        if !top {
            for alternative in value.alternatives { try declarations(&code, alternative, support, qualifier, union: union, access: access) }
        }
    }

    // Equality and hashing helpers of the file, named after its header so that two generated files can share a namespace, and
    // the conversions that the script bindings and the plain values share.
    private static func supportType(
        _ code: inout Code,
        _ name: String,
        conversions: Bool,
        geometry: Bool,
        data: Bool,
        open: Bool,
        handleMaps: Bool,
        typeValues: Bool,
        failures: Bool,
        closedTags: [(owner: String, value: GesModelPlanValue)],
        qualifier: String
    ) {
        code.line("/// <summary>Value equality of lists and numbers\(conversions ? " and GES value conversions" : "") for the models of this file.</summary>")
        code.line("internal static class \(name)")
        code.open("{")
        code.line("/// <summary>Hashes a number so that 0 and -0, which compare equal, hash alike.</summary>")
        code.line("internal static int Hash(double value) => value == 0 ? 0 : value.GetHashCode();")
        code.blank()
        code.line("/// <summary>Hashes an optional number.</summary>")
        code.line("internal static int Hash(double? value) => value is { } present ? Hash(present) : 0;")
        code.blank()
        code.line("/// <summary>Compares two lists element by element.</summary>")
        code.line("internal static bool ListEquals<T>(List<T>? left, List<T>? right, Func<T, T, bool> equals)")
        code.open("{")
        code.line("if (ReferenceEquals(left, right)) return true;")
        code.line("if (left is null || right is null || left.Count != right.Count) return false;")
        code.line("for (var index = 0; index < left.Count; index++)")
        code.line("    if (!equals(left[index], right[index])) return false;")
        code.line("return true;")
        code.close()
        code.blank()
        code.line("/// <summary>Hashes a list from its elements.</summary>")
        code.line("internal static int ListHash<T>(List<T>? list, Func<T, int> hash)")
        code.open("{")
        code.line("if (list is null) return 0;")
        code.line("unchecked")
        code.open("{")
        code.line("var result = 19;")
        code.line("foreach (var item in list) result = (result * 31) + hash(item);")
        code.line("return result;")
        code.close()
        code.close()
        code.blank()
        code.line("/// <summary>Compares two byte arrays by their bytes.</summary>")
        code.line("internal static bool BytesEquals(byte[]? left, byte[]? right)")
        code.line("    => ReferenceEquals(left, right) || left is not null && right is not null && new ReadOnlySpan<byte>(left).SequenceEqual(right);")
        code.blank()
        code.line("/// <summary>Hashes a byte array from its bytes.</summary>")
        code.line("internal static int BytesHash(byte[]? bytes)")
        code.open("{")
        code.line("if (bytes is null) return 0;")
        code.line("unchecked")
        code.open("{")
        code.line("var result = 19;")
        code.line("foreach (var item in bytes) result = (result * 31) + item;")
        code.line("return result;")
        code.close()
        code.close()
        if conversions { helpers(&code) }
        if conversions && failures { failureHelpers(&code) }
        if conversions && data {
            code.blank()
            code.line("internal static bool Map(in GesValue value, out GesDataMap result) => Read(GesDataMap.FromValue(value), out result);")
            code.blank()
            code.line("internal static bool Values(in GesValue value, out GesDataList result) => Read(GesDataList.FromValue(value), out result);")
        }
        if conversions && open {
            code.blank()
            code.line("/// <summary>Takes the fields that an open schema does not declare, without those that hold nothing, and gives the name of the first")
            code.line("/// that holds no data, or null.</summary>")
            code.line("internal static string? Added(GesValueMap fields, string[] declared, out GesDataMap added)")
            code.open("{")
            code.line("added = default;")
            code.line("List<string>? keys = null;")
            code.line("var values = new List<GesValue>();")
            code.line("for (var index = 0; index < fields.Length; index++)")
            code.open("{")
            code.line("var key = fields.KeyAt(index);")
            code.line("if (global::System.Array.IndexOf(declared, key) >= 0) continue;")
            code.line("var value = fields.ValueAt(index);")
            code.line("if (value.IsNothing) continue;")
            code.line("if (GesDataValue.FromValue(value) is null) return key;")
            code.line("(keys ??= new List<string>()).Add(key);")
            code.line("values.Add(value);")
            code.close()
            code.blank()
            code.line("if (keys is not null) added = GesDataMap.FromValue(GesValue.GesMap(keys.ToArray(), values.ToArray())).GetValueOrDefault();")
            code.line("return null;")
            code.close()
            code.blank()
            code.line("/// <summary>A Record or Map with the fields that the schema of this file does not declare.</summary>")
            code.line("internal static GesValue WithAdded(in GesValue value, string[] declared, GesDataMap added)")
            code.open("{")
            code.line("if (added.Length == 0) return value;")
            code.line("var fields = value.AsMap()!;")
            code.line("var keys = new string[fields.Length + added.Length];")
            code.line("var values = new GesValue[keys.Length];")
            code.line("for (var index = 0; index < fields.Length; index++)")
            code.open("{")
            code.line("keys[index] = fields.KeyAt(index);")
            code.line("values[index] = fields.ValueAt(index);")
            code.close()
            code.blank()
            code.line("for (var index = 0; index < added.Length; index++)")
            code.open("{")
            code.line("var key = added.KeyAt(index);")
            code.line("if (global::System.Array.IndexOf(declared, key) >= 0) throw new global::System.InvalidOperationException(\"The added field '\" + key + \"' takes the name of a field that the schema declares.\");")
            code.line("keys[fields.Length + index] = key;")
            code.line("values[fields.Length + index] = added.ValueAt(index);")
            code.close()
            code.blank()
            code.line("return value.CustomTypeName is { } name ? GesValue.GesRecord(name, keys, values) : GesValue.GesMap(keys, values);")
            code.close()
        }
        if conversions && typeValues {
            code.blank()
            code.line("internal static bool Type(in GesValue value, out GesTypeReference result)")
            code.open("{")
            code.line("result = value.TypeReference!;")
            code.line("return result is not null;")
            code.close()
            code.blank()
            code.line("internal static bool Handler(in GesValue value, out GesMessageSignature result)")
            code.open("{")
            code.line("result = value.Handler!;")
            code.line("return result is not null;")
            code.close()
            code.blank()
            code.line("internal static bool HandlerSet(in GesValue value, out GesHandlerSet result) => Read(GesHandlerSet.FromValue(value), out result);")
            code.blank()
            code.line("internal static bool Data(in GesValue value, out GesDataValue result) => Read(GesDataValue.FromValue(value), out result);")
        }
        if conversions && geometry {
            code.blank()
            code.line("internal static bool Box(in GesValue value, GesQuantityUnit unit, out GesBox result) => Read(GesBox.FromValue(value, unit), out result);")
            code.blank()
            code.line("internal static bool Disc(in GesValue value, GesQuantityUnit unit, out GesDisc result) => Read(GesDisc.FromValue(value, unit), out result);")
            code.blank()
            code.line("internal static bool Poly(in GesValue value, GesQuantityUnit unit, out GesPoly result)")
            code.open("{")
            code.line("result = GesPoly.FromValue(value, unit)!;")
            code.line("return result is not null;")
            code.close()
        }

        if handleMaps { handleHelpers(&code, conversions) }
        if conversions { tagTables(&code, closedTags, qualifier) }
        code.close()
    }

    // One checked Tag value per case of each closed Tag, made once, so that converting a case checks no name and allocates
    // nothing; a value outside the enum converts to nothing.
    private static func tagTables(_ code: inout Code, _ closedTags: [(owner: String, value: GesModelPlanValue)], _ qualifier: String) {
        for (owner, value) in closedTags {
            let name = nested(value, qualifier, owner)
            let table = GesModelPlanner.conversionName(owner, value) + "Tags"
            let tags = value.model.tags
            code.blank()
            code.line("private static readonly GesValue[] \(table) = { \(tags.map { "GesValue.GesTag(\(literal($0)))" }.joined(separator: ", ")) };")
            code.blank()
            code.line("internal static GesValue Tag(\(name) value) => (uint)value < \(tags.count)u ? \(table)[(int)value] : GesValue.GesNothing();")
        }
    }

    static func unitName(_ unit: String) -> String { "GesQuantityUnit.Unit" + GesSchemaPlanner.pascal(unit) }

    /// A computed field reads like a field of its type; scripts cannot set it.
    private static func computedDefinition(_ field: GesSchemaComputedFieldInfo) -> String {
        let name = literal(field.name)
        switch field.kind {
        case .boolean: return "new GesExternalTypeFieldDefinition(\(name), GesBytecodeTypeKind.Boolean)"
        case .percentage: return "new GesExternalTypeFieldDefinition(\(name), GesBytecodeTypeKind.Percentage)"
        case .quantity: return "new GesExternalTypeFieldDefinition(\(name), GesBytecodeTypeKind.Float, \(unitName(field.unit.rawValue)))"
        case .vector, .point:
            return field.unit == .none
                ? "new GesExternalTypeFieldDefinition(\(name), GesBytecodeTypeKind.\(field.kind.rawValue))"
                : "new GesExternalTypeFieldDefinition(\(name), GesBytecodeTypeKind.\(field.kind.rawValue), \(unitName(field.unit.rawValue)))"
        case .box, .disc, .poly: return "new GesExternalTypeFieldDefinition(\(name), \(literal(field.kind.rawValue)))"
        default: return "new GesExternalTypeFieldDefinition(\(name), GesBytecodeTypeKind.Float)"
        }
    }

    private static func isValueType(_ value: GesModelPlanValue) -> Bool {
        switch value.kind {
        case .boolean, .number, .handle, .handlerSet, .dependent, .point, .vector, .box, .disc, .flags, .map, .values, .temporal: true
        case .failure: value.hasDetails || isValueType(value.alternatives[0])
        default: value.closedTag || (value.kind == .schema && value.model.packed)
        }
    }

    // Free data: a Map or an untyped List of GES values, held by the struct GesDataMap or GesDataList.
    static func isData(_ value: GesModelPlanValue) -> Bool { value.kind == .map || value.kind == .values }

    static func literal(_ text: String) -> String { GesSchemaPlanner.literal(text, swift: false) }

    // Converts a native value to a GES value; nullable values pattern-match a numbered variable.
    // A plain value holds nested records as Records rather than as the external values of the bindings. Pattern variables
    // start with `pattern`, so that statements in one scope keep them apart. `stored` names the Boolean that chooses a nested
    // record's stored value, without computed fields, in a plain value; nil gives the full value.
    static func encode(
        _ value: GesModelPlanValue,
        _ owner: String,
        _ expression: String,
        _ qualifier: String,
        _ support: String,
        _ depth: Int = 0,
        nullable: Bool = true,
        plain: Bool = false,
        pattern: String = "v",
        stored: String? = nil
    ) -> String {
        if nullable && value.nullable {
            return "\(expression) is { } \(pattern)\(depth) ? \(encode(value, owner, "\(pattern)\(depth)", qualifier, support, depth + 1, nullable: false, plain: plain, pattern: pattern, stored: stored)) : GesValue.GesNothing()"
        }
        switch value.kind {
        case .boolean: return "GesValue.GesBoolean(\(expression))"
        case .number where value.model.type == "Percentage": return "GesValue.GesPercentage(\(expression))"
        case .number where value.model.integer: return "GesValue.GesInteger(\(expression), \(unitName(value.model.unit)))"
        case .number: return "GesValue.GesFloat(\(expression), \(unitName(value.model.unit)))"
        case .text: return "GesValue.GesText(\(expression))"
        case .bytes: return "GesValue.GesBytes(\(expression))"
        case .tag where value.closedTag: return "\(support).Tag(\(expression))"
        case .tag: return "\(support).Tag(\(expression))"
        case .list: return "\(support).List(\(expression), x\(depth) => \(encode(value.element!, owner, "x\(depth)", qualifier, support, depth + 1, plain: plain, pattern: pattern, stored: stored)))"
        case .dice: return "\(support).Dice(\(expression))"
        case .handle: return "\(expression).ToValue(\(value.model.versioned ? "true" : "false"))"
        case .handleMap:
            return "\(support).HandleMap(\(expression), k\(depth) => k\(depth).ToValue(false), x\(depth) => \(encode(value.element!, owner, "x\(depth)", qualifier, support, depth + 1, plain: plain, pattern: pattern, stored: stored)))"
        case .map, .values, .handlerSet, .dependent: return "\(expression).ToValue()"
        case .typeValue: return "GesValue.GesType(\(expression))"
        case .handler: return "GesValue.GesHandler(\(expression))"
        case .point, .vector, .box, .poly, .disc: return "\(expression).ToValue(\(unitName(value.model.unit)))"
        // The values class gives a nested record as its eager Record, not as a lazy one.
        case .schema where plain && stored != nil: return "Value(\(expression), \(stored!))"
        case .schema: return plain ? "\(expression).ToGesValue()" : "\(expression).ToExternalValue()"
        case .union, .nothing, .flags: return plain && stored != nil && value.holdsSchema ? "Value(\(expression), \(stored!))" : "Value(\(expression))"
        case .temporal: return "GesValue.\(GesTemporalPlan.typeName(value.model.temporal))(\(expression))"
        case .failure where value.hasDetails:
            let details = encode(value.alternatives[1], owner, expression + ".Details", qualifier, support, depth, plain: plain, pattern: pattern, stored: stored)
            return "\(support).Failure(\(encode(value.alternatives[0], owner, expression + ".Tag", qualifier, support)), \(details))"
        case .failure: return "\(support).Failure(\(encode(value.alternatives[0], owner, expression, qualifier, support)))"
        }
    }

    // A condition that converts a GES value into the `out` target, false when it does not convert.
    static func decode(
        _ value: GesModelPlanValue,
        _ owner: String,
        _ expression: String,
        _ target: String,
        _ qualifier: String,
        _ support: String,
        _ depth: Int = 0,
        nullable: Bool = true
    ) -> String {
        if nullable && value.nullable {
            let inner = "(in GesValue x\(depth), out \(plain(value, qualifier, owner)) y\(depth)) => \(decode(value, owner, "x\(depth)", "out y\(depth)", qualifier, support, depth + 1, nullable: false))"
            return "\(support).\(isValueType(value) ? "OptionalValue" : "OptionalObject")\(value.takesFailure ? "OrFailure" : "")(\(expression), \(inner), \(target))"
        }
        switch value.kind {
        case .boolean: return "\(support).Boolean(\(expression), \(target))"
        case .number where value.model.type == "Percentage": return "\(support).Percentage(\(expression), \(target))"
        case .number where value.model.integer: return "\(support).Integer(\(expression), \(unitName(value.model.unit)), \(target))"
        case .number: return "\(support).Number(\(expression), \(unitName(value.model.unit)), \(target))"
        case .text: return "\(support).Text(\(expression), \(target))"
        case .bytes: return "\(support).Bytes(\(expression), \(target))"
        case .tag where value.closedTag: return "Decode\(GesModelPlanner.conversionName(owner, value))(\(expression), \(target))"
        case .tag: return "\(support).Tag(\(expression), \(target))"
        case .list:
            let element = value.element!
            return "\(support).List(\(expression), (in GesValue x\(depth), out \(type(element, qualifier, owner)) y\(depth)) => \(decode(element, owner, "x\(depth)", "out y\(depth)", qualifier, support, depth + 1)), \(target))"
        case .dice: return "\(support).Dice(\(expression), \(target))"
        case .handle: return "\(plain(value, qualifier, owner)).Read(\(expression), \(value.model.versioned ? "true" : "false"), \(target))"
        case .handleMap:
            let key = value.key!
            let element = value.element!
            let keys = "(in GesValue k\(depth), out \(type(key, qualifier, owner)) h\(depth)) => \(decode(key, owner, "k\(depth)", "out h\(depth)", qualifier, support, depth + 1))"
            let elements = "(in GesValue x\(depth), out \(type(element, qualifier, owner)) y\(depth)) => \(decode(element, owner, "x\(depth)", "out y\(depth)", qualifier, support, depth + 1))"
            return "\(support).HandleMap(\(expression), \(keys), \(elements), \(target))"
        case .map: return "\(support).Map(\(expression), \(target))"
        case .values: return "\(support).Values(\(expression), \(target))"
        case .typeValue: return "\(support).Type(\(expression), \(target))"
        case .handler: return "\(support).Handler(\(expression), \(target))"
        case .handlerSet: return "\(support).HandlerSet(\(expression), \(target))"
        case .dependent: return "\(support).Data(\(expression), \(target))"
        case .point: return "\(support).Point(\(expression), \(unitName(value.model.unit)), \(target))"
        case .vector: return "\(support).Vector(\(expression), \(unitName(value.model.unit)), \(target))"
        case .box: return "\(support).Box(\(expression), \(unitName(value.model.unit)), \(target))"
        case .disc: return "\(support).Disc(\(expression), \(unitName(value.model.unit)), \(target))"
        case .poly: return "\(support).Poly(\(expression), \(unitName(value.model.unit)), \(target))"
        case .schema: return "Decode\(value.model.schema)(\(expression), \(target))"
        case .union, .nothing, .flags: return "Decode\(GesModelPlanner.conversionName(owner, value))(\(expression), \(target))"
        case .temporal: return "\(support).Read(\(expression.contains(" ") ? "(" + expression + ")" : expression).As\(value.model.temporal.rawValue)(), \(target))"
        case .failure:
            let parts = value.alternatives.map { part in
                "(in GesValue x\(depth), out \(type(part, qualifier, owner)) y\(depth)) => \(decode(part, owner, "x\(depth)", "out y\(depth)", qualifier, support, depth + 1))"
            }
            return "\(support).Failure(\(expression), \(parts.joined(separator: ", ")), \(target))"
        }
    }

    // Whether reading a value descends into it, so that a failure inside reports its own path: a nested record or a list.
    private static func descends(_ value: GesModelPlanValue) -> Bool { value.kind == .schema || value.kind == .list }

    // An expression that reads a value that descends, or throws wire.typeMismatch at the path of the part that does not convert:
    // a nested record's field, or a list element with `[]`, as the value path names them.
    private static func read(
        _ value: GesModelPlanValue,
        _ owner: String,
        _ expression: String,
        _ path: String,
        _ qualifier: String,
        _ support: String,
        _ depth: Int = 0,
        nullable: Bool = true
    ) -> String {
        let x = "x\(depth)"
        let p = "p\(depth)"
        if nullable && value.nullable {
            // A packed model is a struct, which the reference-type ReadOptional cannot return as absent.
            let helper = value.kind == .schema && value.model.packed ? "ReadOptionalValue" : "ReadOptional"
            return "\(helper)(\(expression), \(path), (in GesValue \(x), string \(p)) => \(read(value, owner, x, p, qualifier, support, depth + 1, nullable: false)))"
        }
        if value.kind == .schema { return "Read\(value.model.schema)(\(expression), \(path))" }
        let element =
            descends(value.element!)
            ? read(value.element!, owner, x, p, qualifier, support, depth + 1)
            : "\(decode(value.element!, owner, x, "out var y\(depth)", qualifier, support, depth + 1)) ? y\(depth) : throw Failure(\(x), \(p))"
        return "ReadList(\(expression), \(path), (in GesValue \(x), string \(p)) => \(element))"
    }

    private static func definition(_ name: String, _ value: GesModelPlanValue, _ kind: String) -> String {
        let declared = GesModelPlanner.declared(value)
        guard let declaredKind = declared.kind else { return "new GesExternalType\(kind)Definition(\(literal(name)), \(literal(declared.typeName!)))" }
        let kindName = "GesBytecodeTypeKind." + declaredKind
        return declared.unit == "none"
            ? "new GesExternalType\(kind)Definition(\(literal(name)), \(kindName))" : "new GesExternalType\(kind)Definition(\(literal(name)), \(kindName), \(unitName(declared.unit)))"
    }

    // The test for a value that is absent: a plain nothing, since a failure says why there is none (specs/Schemas.md#failures).
    static func absent(_ value: String, _ failures: Bool) -> String { value + (failures ? " is { IsNothing: true, IsFailure: false }" : ".IsNothing") }

    private static func conversions(_ value: GesModelPlanValue, _ found: inout [GesModelPlanValue]) {
        if value.kind == .union || value.kind == .flags || value.closedTag { found.append(value) }
        if let element = value.element { conversions(element, &found) }
        for alternative in value.alternatives { conversions(alternative, &found) }
    }

    // The plain values of the models: a Record of each schema with its fields, as the value path decodes the bytes of a record,
    // so that wire records read them and give them back. An eager Record lists its fields in canonical order.
    private static func valueConversions(_ code: inout Code, _ layout: GesModelLayout, _ name: String, _ qualifier: String, _ support: String, _ computed: GesComputedEmitter) {
        code.line("/// <summary>The plain GES values of the models of this file, as <see cref=\"GesSchemaValues\"/> reads and writes them.</summary>")
        code.line("internal static class \(name)")
        code.open("{")
        var emitted: Set<String> = []
        let lazy = GesModelPlanner.lazyRecords(layout)
        let failures = GesModelPlanner.usesFailures(layout)
        for (typeIndex, type) in layout.types.enumerated() {
            let fields = GesModelPlanner.fields(type)
            let record = (type.space ?? qualifier) + type.name
            let names = type.name + "Fields"
            let source: String? = lazy.contains(type.name) ? type.name + "__Source" : nil
            let typeLiteral = literal(type.declared)
            if typeIndex > 0 { code.blank() }
            code.line("private static readonly string[] \(names) = { \(fields.map { literal($0.field.name) }.joined(separator: ", ")) };")
            code.blank()
            // A value also carries the computed fields, as decoding the record's bytes gives them; reading ignores them.
            // An open schema also tells its declared names from the added ones by them, its computed names included.
            var keys = names
            if !type.computed.isEmpty && (!type.shared || type.open) {
                keys = type.name + "Keys"
                let keyNames = fields.map { literal($0.field.name) } + type.computed.map { literal($0.name) }
                code.line("private static readonly string[] \(keys) = { \(keyNames.joined(separator: ", ")) };")
                code.blank()
            }
            defaults(&code, layout, fields, type.name + "Defaults", type.name, qualifier, support)
            let schema = type.kind == .schema
            // A set reads its parameters with the message it carries, which its constructor takes first.
            let carried = type.kind != .messages ? "" : !fields.isEmpty ? "message, " : "message"
            if schema && type.shared {
                // A used part writes itself, with the other generation's helpers for its computed fields.
                code.line("internal static GesValue Value(\(record) record, bool stored) => stored ? record.ToStoredValue() : record.ToGesValue();")
                code.blank()
            } else if schema {
                // One statement per field, so that the pattern variables of optional fields stay apart. The values stand in canonical
                // order, so that the runtime takes the keys without sorting them.
                // A stored value leaves out the computed fields at every depth, as a store keeps the record.
                let absentable = GesModelPlanner.absentable(type, fields)
                let plainNames = fields.map { $0.field.name }
                let plain = GesModelPlanner.canonicalOrder(plainNames)
                let plainAt = GesModelPlanner.positions(plain)
                let fullNames = plainNames + type.computed.map { $0.name }
                let full = GesModelPlanner.canonicalOrder(fullNames)
                let fullAt = GesModelPlanner.positions(full)
                var plainKeys = names
                if !GesModelPlanner.declared(plain) {
                    plainKeys = type.name + "__Canonical"
                    code.line("private static readonly string[] \(plainKeys) = { \(plain.map { literal(plainNames[$0]) }.joined(separator: ", ")) };")
                    code.blank()
                }
                var fullKeys = plainKeys
                if !type.computed.isEmpty && GesModelPlanner.declared(full) {
                    fullKeys = keys
                } else if !type.computed.isEmpty {
                    fullKeys = type.name + "__CanonicalKeys"
                    code.line("private static readonly string[] \(fullKeys) = { \(full.map { literal(fullNames[$0]) }.joined(separator: ", ")) };")
                    code.blank()
                }
                let plainAbsent = GesModelPlanner.positioned(absentable, plainAt)
                let fullAbsent = GesModelPlanner.positioned(absentable, fullAt)
                var fullAbsentName = type.name + "Absentable"
                if !absentable.isEmpty {
                    code.line("private static readonly int[] \(type.name)Absentable = { \(plainAbsent.map(String.init).joined(separator: ", ")) };")
                    code.blank()
                    if !type.computed.isEmpty && fullAbsent != plainAbsent {
                        fullAbsentName = type.name + "__KeyAbsentable"
                        code.line("private static readonly int[] \(fullAbsentName) = { \(fullAbsent.map(String.init).joined(separator: ", ")) };")
                        code.blank()
                    }
                }

                let allKeys = keys

                func recordValue(_ keys: String, _ absent: String) -> String {
                    let declared = absentable.isEmpty ? "GesValue.GesRecord(\(typeLiteral), \(keys), values)" : "Present(\(typeLiteral), \(keys), values, \(absent))"
                    return type.open ? "\(support).WithAdded(\(declared), \(allKeys), record.AddedFields)" : declared
                }

                code.line("internal static GesValue Value(\(record) record, bool stored)")
                code.open("{")
                code.line(type.computed.isEmpty ? "var values = new GesValue[\(fields.count)];" : "var values = new GesValue[stored ? \(fields.count) : \(fields.count + type.computed.count)];")
                for (position, index) in plain.enumerated() {
                    let target = type.computed.isEmpty || fullAt[index] == position ? "\(position)" : "stored ? \(position) : \(fullAt[index])"
                    code.line("values[\(target)] = \(encode(fields[index].value, type.name, "record." + fields[index].base, qualifier, support, plain: true, pattern: "value\(index)_", stored: "stored"));")
                }

                if type.computed.isEmpty {
                    code.line("return \(recordValue(plainKeys, type.name + "Absentable"));")
                } else {
                    code.line("if (stored) return \(recordValue(plainKeys, type.name + "Absentable"));")
                    for (index, field) in type.computed.enumerated() {
                        let unit = unitName(field.kind == .quantity || field.isSpatial ? field.unit.rawValue : "none")
                        code.line("values[\(fullAt[fields.count + index])] = \(computed.helper).ToGesValue(\(computed.valueOf("record", type.name, field)), \(unit));")
                    }
                    code.line("return \(recordValue(fullKeys, fullAbsentName));")
                }
                code.close()
                code.blank()
                if let source { lazyValue(&code, type, record, source) }
            }
            if let source { sourceType(&code, layout, type, fields, record, source, keys, qualifier, support, computed, lazy) }
            code.line("internal static \(record) Read\(type.name)(in GesValue value, string path\(carried.isEmpty ? "" : ", \(record).Case message"))")
            code.open("{")
            if let source { code.line("if (value.RecordSource is \(source) source && Decode\(type.name)(source, out var held)) return held;") }
            code.line("var fields = \(recordFields(type, names)) ?? throw Failure(value, path);")
            let fits = packedFits(type, fields)
            for index in GesModelPlanner.readOrder(fields) {
                let field = fields[index]
                let fieldLiteral = literal(field.field.name)
                let held = "value\(index)"
                let missing = field.value.nullable ? "\(support).Field(fields, \(fieldLiteral))" : "Required(fields, \(fieldLiteral), path)"
                code.line("var \(held) = \(self.held(layout, fields, index, type.name, qualifier, support, type.name + "Defaults", { "value\($0)" }, missing));")
                if descends(field.value) {
                    code.line("var field\(index) = \(read(field.value, type.name, held, "Path(path, \(fieldLiteral))", qualifier, support));")
                } else {
                    code.line("if (!\(decode(field.value, type.name, held, "out var field\(index)", qualifier, support))) throw Failure(\(held), Path(path, \(fieldLiteral)));")
                }
                // A value of a packed field's type outside its range is the value path's error, where the setter would throw.
                if let check = fits[index] {
                    code.line("if (!(\(check("field\(index)")))) throw new GesWireException(GesWireException.OutOfRange, Path(path, \(fieldLiteral)));")
                }
            }
            var arguments = fields.indices.map { "field\($0)" }
            if type.open {
                code.line("if (\(support).Added(fields, \(keys), out var added) is { } refused) throw new GesWireException(GesWireException.TypeMismatch, Path(path, refused));")
                arguments.append("added")
            }
            let kept = GesModelPlanner.kept(fields)
            if kept.isEmpty {
                code.line("return new \(record)(\(carried)\(arguments.joined(separator: ", ")));")
            } else {
                // An optional field read as absent stays absent, though the constructor would take its sibling for null.
                code.line("var record = new \(record)(\(carried)\(arguments.joined(separator: ", ")));")
                for index in kept { code.line("record.\(fields[index].base) = field\(index);") }
                code.line("return record;")
            }
            code.close()
            if type.kind == .message { messageValues(&code, layout, type, fields, record, qualifier, support, lazy) }
            if type.kind == .messages { setValues(&code, layout, type, fields, record, qualifier, support, lazy) }
            if schema {
                code.blank()
                code.line("private static bool Decode\(type.name)(in GesValue value, out \(record) result)")
                code.open("{")
                if let source { code.line("if (value.RecordSource is \(source) source && Decode\(type.name)(source, out result)) return true;") }
                code.line(type.packed == nil ? "result = null!;" : "result = default;")
                code.line("var fields = \(recordFields(type, names));")
                var conditions = ["fields is null"]
                for (index, field) in fields.enumerated() {
                    conditions.append("!" + decode(field.value, type.name, inline(layout, fields, index, type.name, qualifier, support, type.name + "Defaults"), "out var field\(index)", qualifier, support))
                    if let check = fits[index] { conditions.append("!(\(check("field\(index)")))") }
                }
                if type.open { conditions.append("\(support).Added(fields, \(keys), out var added) is not null") }
                for (index, condition) in conditions.enumerated() {
                    code.line((index == 0 ? "if (" : "    || ") + condition + (index == conditions.count - 1 ? ") return false;" : ""))
                }
                code.line("result = new \(record)(\(arguments.joined(separator: ", ")));")
                for index in GesModelPlanner.kept(fields) { code.line("result.\(fields[index].base) = field\(index);") }
                code.line("return true;")
                code.close()
                if let source { sourceDecoder(&code, type, fields, record, source, qualifier, support) }
            }
            for conversion in type.conversions {
                let paths = conversion.paths.map { path in "new[] { " + path.map { literal($0) }.joined(separator: ", ") + " }" }
                code.blank()
                code.line("private static readonly string[][] \(type.name)__From__\(conversion.source)__Paths = { \(paths.joined(separator: ", ")) };")
                code.blank()
                code.line("internal static \(record) \(type.name)__From__\(conversion.source)(\(layout.type(conversion.source).space ?? qualifier)\(conversion.source) source)")
                code.line("    => Read\(type.name)(Select(Value(source, false), \(typeLiteral), \(names), \(type.name)__From__\(conversion.source)__Paths), \"\");")
            }
            var found: [GesModelPlanValue] = []
            for field in fields { conversions(field.value, &found) }
            for conversion in found where !conversion.beside || emitted.insert(GesModelPlanner.conversionName(type.name, conversion)).inserted {
                self.conversion(&code, type.name, qualifier, support, conversion, plain: true)
            }
        }
        if layout.types.contains(where: { !$0.conversions.isEmpty }) {
            code.blank()
            code.line("// The taken fields of a projection's source along their paths; a path through an absent Record gives nothing.")
            code.line("private static GesValue Select(in GesValue source, string name, string[] names, string[][] paths)")
            code.open("{")
            code.line("var values = new GesValue[paths.Length];")
            code.line("for (var index = 0; index < paths.Length; index++)")
            code.open("{")
            code.line("var current = source;")
            code.line("foreach (var segment in paths[index]) current = current.AsMap() is { } map && map.Get(segment) is { } next ? next : GesValue.GesNothing();")
            code.line("values[index] = current;")
            code.close()
            code.line("return GesValue.GesRecord(name, names, values);")
            code.close()
        }
        if layout.types.contains(where: { !GesModelPlanner.absentable($0, GesModelPlanner.fields($0)).isEmpty }) {
            code.blank()
            code.line("// A Record without its absent optional fields, as the host keeps a state; the values themselves when none is absent.")
            code.line("private static GesValue Present(string name, string[] names, GesValue[] values, int[] absentable)")
            code.open("{")
            code.line("var absent = 0;")
            code.line("foreach (var index in absentable)")
            code.line("    if (\(absent("values[index]", failures))) absent++;")
            code.line("if (absent == 0) return GesValue.GesRecord(name, names, values);")
            code.line("var keys = new string[values.Length - absent];")
            code.line("var kept = new GesValue[keys.Length];")
            code.line("for (int index = 0, target = 0, next = 0; index < values.Length; index++)")
            code.open("{")
            code.line("if (next < absentable.Length && absentable[next] == index && \(absent("values[absentable[next++]]", failures))) continue;")
            code.line("keys[target] = names[index];")
            code.line("kept[target++] = values[index];")
            code.close()
            code.line("return GesValue.GesRecord(name, keys, kept);")
            code.close()
        }
        code.blank()
        code.line("// The fields of a Record of the schema, or of a Map whose keys are all fields of it.")
        code.line("private static GesValueMap? RecordFields(in GesValue value, string name, string[] names)")
        code.open("{")
        code.line("var fields = value.AsMap();")
        code.line("if (fields is null) return null;")
        code.line("if (value.CustomTypeName is { } type) return type == name ? fields : null;")
        code.line("return \(support).Known(fields, names) ? fields : null;")
        code.close()
        code.blank()
        if layout.types.contains(where: \.open) {
            code.line("// The fields of a Record of an open schema, or of any Map: a field that the schema does not declare is an added one.")
            code.line("private static GesValueMap? OpenFields(in GesValue value, string name) => value.CustomTypeName is { } type && type != name ? null : value.AsMap();")
            code.blank()
            code.line("// Whether a value names its schema or is a Map whose keys are all declared, which a union tries before added fields.")
            code.line("private static bool Declares(in GesValue value, string[] names) => value.CustomTypeName is not null || value.AsMap() is { } fields && \(support).Known(fields, names);")
            code.blank()
        }
        code.line("private static string Path(string path, string field) => path.Length == 0 ? field : path + \".\" + field;")
        code.blank()
        code.line("// A value that does not convert: nothing where a value is required, or a value of another type.")
        code.line(
            "private static GesWireException Failure(in GesValue value, string path)"
                + " => new GesWireException(\(absent("value", failures)) ? GesWireException.NothingValue : GesWireException.TypeMismatch, path);"
        )
        code.blank()
        code.line(
            "private static GesValue Required(GesValueMap fields, string name, string path)"
                + " => fields.Get(name) ?? throw new GesWireException(GesWireException.MissingField, Path(path, name));"
        )
        code.blank()
        code.line("private delegate T Reader<T>(in GesValue value, string path);")
        code.blank()
        code.line("// The elements of a List, each read at the list's path with `[]`.")
        code.line("private static List<T> ReadList<T>(in GesValue value, string path, Reader<T> element)")
        code.open("{")
        code.line("if (value.ValueKind != GesBytecodeTypeKind.List) throw Failure(value, path);")
        code.line("var items = value.AsList();")
        code.line("var list = new List<T>(items.Length);")
        code.line("var item = path + \"[]\";")
        code.line("for (var index = 0; index < items.Length; index++) list.Add(element(items[index], item));")
        code.line("return list;")
        code.close()
        code.blank()
        code.line("private static T? ReadOptional<T>(in GesValue value, string path, Reader<T> read) where T : class => value.IsNothing ? null : read(value, path);")
        if layout.types.contains(where: { $0.kind != .schema }) { messageHelpers(&code, layout.types.contains { !$0.tags.isEmpty }) }
        if layout.types.contains(where: { $0.packed != nil }) {
            code.line("private static T? ReadOptionalValue<T>(in GesValue value, string path, Reader<T> read) where T : struct => value.IsNothing ? null : read(value, path);")
        }
        code.close()
    }

    // The call that gives the fields of a Record of the schema or of a Map of its fields, for an open schema of any fields.
    private static func recordFields(_ type: GesModelType, _ names: String) -> String {
        type.open ? "OpenFields(value, \(literal(type.declared)))" : "RecordFields(value, \(literal(type.declared)), \(names))"
    }

    // The catalog and constructor registry of the models, with an external value and a constructor per type.
    private static func bindings(_ code: inout Code, _ layout: GesModelLayout, _ access: String, _ qualifier: String, _ support: String, _ computed: GesComputedEmitter) {
        let ordered = GesModelPlanner.dependencyOrder(layout)
        code.line("/// <summary>")
        code.line("/// The model types for scripts as external types: pass one instance to the compiler as its catalog and to the host as its")
        code.line("/// external-type registry. Each type has its fields and one constructor that takes every field by name; a value that does not")
        code.line("/// convert, such as another unit or kind, constructs <c>nothing</c>. Types and constructors that this set does not declare")
        code.line("/// resolve through the next catalog and registry.")
        code.line("/// </summary>")
        code.line("\(access) sealed class GesTypes : IGesExternalTypeCatalog, IGesExternalTypeRegistry")
        code.open("{")
        var emitted: Set<String> = []
        code.line("private static readonly GesExternalTypeDefinition[] Own = { \(ordered.map { $0.name + "__Value.Declaration" }.joined(separator: ", ")) };")
        code.line("private readonly IGesExternalTypeCatalog? _nextCatalog;")
        code.line("private readonly IGesExternalTypeRegistry? _nextRegistry;")
        code.line("private readonly List<GesExternalTypeDefinition> _types;")
        code.blank()
        code.line("/// <summary>Creates the set in front of another catalog and registry.</summary>")
        code.line("/// <param name=\"nextCatalog\">The catalog that declares every other type, or null.</param>")
        code.line("/// <param name=\"nextRegistry\">The registry that resolves every other constructor, or null.</param>")
        code.line("/// <exception cref=\"ArgumentException\">The next catalog already declares a type of this set.</exception>")
        code.line("public GesTypes(IGesExternalTypeCatalog? nextCatalog = null, IGesExternalTypeRegistry? nextRegistry = null)")
        code.open("{")
        code.line("_types = new List<GesExternalTypeDefinition>(Own);")
        code.line("if (nextCatalog is not null)")
        code.open("{")
        code.line("foreach (var type in nextCatalog.Types)")
        code.open("{")
        code.line("foreach (var own in Own)")
        code.line("    if (own.Name == type.Name) throw new global::System.ArgumentException(\"The type :\" + type.Name + \" is already declared.\", nameof(nextCatalog));")
        code.line("_types.Add(type);")
        code.close()
        code.close()
        code.blank()
        code.line("_nextCatalog = nextCatalog;")
        code.line("_nextRegistry = nextRegistry;")
        code.close()
        code.blank()
        code.line("/// <summary>Gets the declarations of the generated types, each after the types it holds, then those of the next catalog.</summary>")
        code.line("public IReadOnlyList<GesExternalTypeDefinition> Types => _types;")
        code.blank()
        code.line("/// <summary>Resolves a generated type, or asks the next catalog.</summary>")
        code.line("/// <param name=\"typeName\">The type name.</param>")
        code.line("/// <returns>The declaration, or null.</returns>")
        code.line("public GesExternalTypeDefinition? Resolve(string typeName)")
        code.open("{")
        code.line("foreach (var own in Own)")
        code.line("    if (own.Name == typeName) return own;")
        code.line("return _nextCatalog?.Resolve(typeName);")
        code.close()
        code.blank()
        code.line("/// <summary>Resolves the constructor of a generated type, or asks the next registry.</summary>")
        code.line("/// <param name=\"reference\">The constructor reference.</param>")
        code.line("/// <returns>The constructor, or null.</returns>")
        code.line("public IGesExternalTypeConstructor? Resolve(GesExternalTypeConstructorReference reference)")
        code.open("{")
        code.line("if (reference is null) throw new global::System.ArgumentNullException(nameof(reference));")
        for type in ordered { code.line("if (reference.SignatureId == \(type.name)__Value.Declaration.Constructors[0].SignatureId) return new \(type.name)__Constructor();") }
        code.line("return _nextRegistry?.Resolve(reference);")
        code.close()
        for type in ordered {
            let fields = GesModelPlanner.fields(type)
            let name = (type.space ?? qualifier) + type.name
            code.blank()
            code.line("/// <summary>A <c>:\(type.name)</c> held by a script.</summary>")
            code.line("internal sealed class \(type.name)__Value : IGesExternalValue")
            code.open("{")
            code.line("/// <summary>The declaration that every value of the type shares.</summary>")
            code.line("internal static readonly GesExternalTypeDefinition Declaration = new GesExternalTypeDefinition(")
            code.line("    \(literal(type.declared)),")
            var definitions = fields.map { definition($0.field.name, $0.value, "Field") }
            for field in type.computed { definitions.append(computedDefinition(field)) }
            code.line("    new[] { \(definitions.joined(separator: ", "))\(definitions.isEmpty ? "" : ", ")new GesExternalTypeFieldDefinition(\"fields\", GesBytecodeTypeKind.Map) },")
            code.line("    new[] { new GesExternalTypeConstructorDefinition(\(literal(type.declared)), new[] { new GesExternalTypeParameterDefinition(\"fields\", GesBytecodeTypeKind.Map) }) });")
            code.blank()
            code.line("internal static readonly string[] Names = { \(fields.map { literal($0.field.name) }.joined(separator: ", ")) };")
            if type.open {
                let declared = fields.map { literal($0.field.name) } + type.computed.map { literal($0.name) }
                code.line("internal static readonly string[] Declared = { \(declared.joined(separator: ", ")) };")
            }
            code.blank()
            code.line("internal \(type.name)__Value(\(name) record) => Record = record;")
            code.blank()
            code.line("internal \(name) Record { get; }")
            code.blank()
            code.line("/// <inheritdoc />")
            code.line("public GesExternalTypeDefinition Definition => Declaration;")
            code.blank()
            code.line("/// <inheritdoc />")
            code.line("public GesValue? GetField(string fieldName) => fieldName switch")
            code.open("{")
            for field in fields { code.line("\(literal(field.field.name)) => \(encode(field.value, type.name, "Record." + field.base, qualifier, support)),") }
            for field in type.computed {
                let unit = unitName(field.kind == .quantity || field.isSpatial ? field.unit.rawValue : "none")
                code.line("\(literal(field.name)) => \(computed.helper).ToGesValue(\(computed.valueOf("Record", type.name, field)), \(unit)),")
            }
            code.line(type.open ? "\"fields\" => \(support).WithAdded(\(support).Fields(Names, this), Declared, Record.AddedFields)," : "\"fields\" => \(support).Fields(Names, this),")
            code.line("_ => null")
            code.close("};")
            code.close()
            code.blank()
            code.line("/// <summary>Constructs a <c>:\(type.name)</c> from a Map or Record of its fields; an absent optional field may be left out.</summary>")
            code.line("private sealed class \(type.name)__Constructor : IGesExternalTypeConstructor")
            code.open("{")
            defaults(&code, layout, fields, type.name + "Defaults", type.name, qualifier, support)
            code.line("/// <inheritdoc />")
            code.line("public GesExternalTypeConstructorDefinition Definition => \(type.name)__Value.Declaration.Constructors[0];")
            code.blank()
            code.line("/// <inheritdoc />")
            code.line("public void Invoke(GesExternalTypeConstructorCall call)")
            code.open("{")
            code.line("var fields = call.Arguments[0].AsMap();")
            // An open schema takes fields that it does not declare as added ones.
            var conditions = [
                "fields is null", type.open ? "\(support).Added(fields, \(type.name)__Value.Declared, out var added) is not null" : "!\(support).Known(fields, \(type.name)__Value.Names)",
            ]
            for (index, field) in fields.enumerated() {
                conditions.append("!" + decode(field.value, type.name, inline(layout, fields, index, type.name, qualifier, support, type.name + "Defaults"), "out var field\(index)", qualifier, support))
            }
            for (index, condition) in conditions.enumerated() { code.line((index == 0 ? "if (" : "    || ") + condition + (index == conditions.count - 1 ? ")" : "")) }
            code.open("{")
            code.line("call.SetNothing();")
            code.line("return;")
            code.close()
            code.blank()
            let created = "new \(name)(\((fields.indices.map { "field\($0)" } + (type.open ? ["added"] : [])).joined(separator: ", ")))"
            let kept = GesModelPlanner.kept(fields)
            if kept.isEmpty {
                code.line("call.SetExternalValue(new \(type.name)__Value(\(created)));")
            } else {
                code.line("var record = \(created);")
                for index in kept { code.line("record.\(fields[index].base) = field\(index);") }
                code.line("call.SetExternalValue(new \(type.name)__Value(record));")
            }
            code.close()
            code.close()
            code.blank()
            code.line("private static bool Decode\(type.name)(in GesValue value, out \(name) result)")
            code.open("{")
            if type.packed != nil {
                // A packed record is a struct, whose FromExternalValue gives a nullable value.
                code.line("var decoded = \(name).FromExternalValue(value);")
                code.line("result = decoded.GetValueOrDefault();")
                code.line("return decoded.HasValue;")
            } else {
                code.line("result = \(name).FromExternalValue(value)!;")
                code.line("return result is not null;")
            }
            code.close()
            var found: [GesModelPlanValue] = []
            for field in fields { conversions(field.value, &found) }
            for conversion in found where !conversion.beside || emitted.insert(GesModelPlanner.conversionName(type.name, conversion)).inserted {
                self.conversion(&code, type.name, qualifier, support, conversion)
            }
        }
        code.close()
    }

    // The tests that a converted value fits each field of a packed model, as its setter checks it, by index; nil where every
    // value fits or the model is not packed.
    private static func packedFits(_ type: GesModelType, _ fields: [GesModelPlanField]) -> [((String) -> String)?] {
        guard let packed = type.packed else { return Array(repeating: nil, count: fields.count) }
        let bits = GesCSharpEmitter.packedLayout(packed, packed.type(type.name))
        return fields.indices.map { index in
            let encoding = bits[index].field.encoding
            return GesCSharpEmitter.packedFits(encoding, "") == nil ? nil : { value in GesCSharpEmitter.packedFits(encoding, value)! }
        }
    }

    // The schema a model with values names as an IGesModel, which a resolver may answer (specs/HostRuntime.md#model-answers),
    // and the reader by which generic code reads the model back.
    private static func modelIdentity(_ code: inout Code, _ name: String) {
        code.blank()
        code.line("/// <summary>The name of the schema <c>:\(name)</c>, which a resolver that answers this model names.</summary>")
        code.line("public const string SchemaName = \(GesSchemaPlanner.literal(name, swift: false));")
        code.blank()
        code.line("/// <inheritdoc />")
        code.line("string IGesModel.SchemaName => SchemaName;")
        code.blank()
        code.line("/// <inheritdoc />")
        code.line("ulong IGesModel.SchemaHash => SchemaHash;")
        modelReader(&code, name, "GesModelReader", "GesValue value", "FromGesValue(value)", "values of the schema")
    }

    // The one object by which generic code reads the model, since a C# 9 interface cannot require a static member. The
    // constants come as arguments, as the reader's inherited members would hide them in its own scope.
    static func modelReader(_ code: inout Code, _ name: String, _ reader: String, _ parameter: String, _ call: String, _ what: String) {
        let constant = reader == "GesModelReader" ? "SchemaName" : "MessageName"
        code.blank()
        code.line("/// <summary>Reads this model from \(what) in generic code, which takes the reader as an argument.</summary>")
        code.line("public static readonly \(reader)<\(name)> ModelReader = new __ModelReader(\(constant), SchemaHash);")
        code.blank()
        code.line("private sealed class __ModelReader : \(reader)<\(name)>")
        code.open("{")
        code.line("internal __ModelReader(string name, ulong hash) : base(name, hash)")
        code.open("{")
        code.close()
        code.blank()
        code.line("public override \(name) Read(\(parameter)) => \(call);")
        code.close()
    }

    // Prints a model root as the document that its FromDocument reads back (specs/Schemas.md#model-documents).
    private static func toDocument(_ code: inout Code, _ type: GesModelType, _ set: String, open: Bool = false) {
        code.blank()
        code.line("/// <summary>Prints the record as GES document text with the header <c>:Schema(:\(type.declared))</c>, which <see cref=\"FromDocument\"/> reads back to an")
        code.line("/// equal record: its stored fields in declared order, in the recommended layout of a checked document. Printing does no file I/O.</summary>")
        code.line("/// <param name=\"format\">The layout options; the defaults when null.</param>")
        if open { code.line(schemasParameter) }
        code.line("/// <returns>LF-terminated document text with the schema header first.</returns>")
        if open {
            code.line("/// <exception cref=\"ArgumentException\"><paramref name=\"schemas\"/> declares the schema differently than this file, or the set it prints with does not")
            code.line("/// declare a field of <c>AddedFields</c>.</exception>")
        }
        code.line("public string ToDocument(GesDocumentFormat? format = null\(open ? ", GesSchemaSet? schemas = null" : "")) => GesSchemaDocument.Print(\(set), ToStoredValue(), format);")
    }

    // The call that checks a schema set given to a reader or writer of a root.
    private static func givenCheck(_ type: GesModelType, _ given: String) -> String { "\(given).Check(schemas, \(GesSchemaPlanner.literal(type.lookup, swift: false)), SchemaHash)" }

    // The record as an internal store keeps it and a resolver answers it (specs/HostRuntime.md#handles).
    private static func storedValue(_ code: inout Code, _ values: String) {
        code.line("/// <summary>Converts the record into a plain GES Record of only its stored fields, at every depth, as an internal store keeps it:")
        code.line("/// the value a resolver answers, a writable source commits or a store puts. The host computes the computed fields.</summary>")
        code.line("/// <returns>The Record, without computed fields.</returns>")
        code.line("public GesValue ToStoredValue() => \(values).Value(this, true);")
    }

    private static func conversion(_ code: inout Code, _ owner: String, _ qualifier: String, _ support: String, _ value: GesModelPlanValue, plain: Bool = false) {
        let name = nested(value, qualifier, owner)
        let decoder = "Decode" + GesModelPlanner.conversionName(owner, value)
        code.blank()
        if value.closedTag {
            code.line("private static bool \(decoder)(in GesValue value, out \(name) result)")
            code.open("{")
            code.line("result = default;")
            code.line("if (!\(support).Tag(value, out var text)) return false;")
            code.line("switch (text)")
            code.open("{")
            for tag in value.model.tags { code.line("case \(literal(tag)): result = \(name).\(GesSchemaPlanner.pascal(tag)); return true;") }
            code.line("default: return false;")
            code.close()
            code.close()
            return
        }
        if value.kind == .flags {
            let names = "\(GesModelPlanner.conversionName(owner, value))Names"
            code.line("private static readonly string[] \(names) = { \(value.model.tags.map(literal).joined(separator: ", ")) };")
            code.blank()
            code.line("private static GesValue Value(\(name) value) => \(support).Flags(\(names), (ulong)value);")
            code.blank()
            code.line("private static bool \(decoder)(in GesValue value, out \(name) result)")
            code.open("{")
            code.line("var valid = \(support).Flags(value, \(names), out var mask);")
            code.line("result = (\(name))mask;")
            code.line("return valid;")
            code.close()
            return
        }
        // A plain union that holds a record gives its stored value when `stored` is true.
        let stored = plain && value.holdsSchema
        code.line("private static GesValue Value(\(name) value\(stored ? ", bool stored = false" : "")) => value switch")
        code.open("{")
        for alternative in value.alternatives {
            code.line("\(name).\(alternative.label) alternative => \(encode(alternative, owner, "alternative.Value", qualifier, support, plain: plain, stored: stored ? "stored" : nil)),")
        }
        code.line("_ => GesValue.GesNothing()")
        code.close("};")
        code.blank()
        code.line("private static bool \(decoder)(in GesValue value, out \(name) result)")
        code.open("{")
        // A Map that names no schema fits an open one with any fields, so another alternative that holds exactly its fields comes
        // before an open one that would take some of them as added fields.
        let several = plain && value.alternatives.count > 1

        func opens(_ alternative: GesModelPlanValue) -> Bool { several && alternative.kind == .schema && alternative.model.open }

        for pass in 0..<(value.alternatives.contains(where: opens) ? 2 : 1) {
            for (index, alternative) in value.alternatives.enumerated() where pass == 0 || opens(alternative) {
                let target = (pass > 0 ? "open" : "alternative") + "\(index)"
                let guarded = pass == 0 && opens(alternative) ? "Declares(value, \(alternative.model.schema)Fields) && " : ""
                code.line("if (\(guarded)\(decode(alternative, owner, "value", "out var \(target)", qualifier, support)))")
                code.open("{")
                code.line("result = new \(name).\(alternative.label)(\(target));")
                code.line("return true;")
                code.close()
                code.blank()
            }
        }
        code.line("result = null!;")
        code.line("return false;")
        code.close()
    }

    // The conversions of a failure from its tag and its details, and of an optional value that may be one: only a plain nothing
    // is an absent value there.
    private static func failureHelpers(_ code: inout Code) {
        code.blank()
        code.line("internal static GesValue Failure(GesValue tag, GesValue details = default) => tag.IsNothing ? tag : GesValue.Failure(tag.AsText(), details);")
        code.blank()
        code.line("internal static bool Failure<TTag>(in GesValue value, Decoder<TTag> tag, out TTag result)")
        code.open("{")
        code.line("result = default!;")
        code.line("return value.FailureTag is { } reason && value.FailureDetails.IsNothing && tag(GesValue.GesTag(reason), out result);")
        code.close()
        code.blank()
        code.line("internal static bool Failure<TTag, TDetails>(in GesValue value, Decoder<TTag> tag, Decoder<TDetails> details, out GesModelFailure<TTag, TDetails> result)")
        code.open("{")
        code.line("result = default;")
        code.line("if (value.FailureTag is not { } reason || !tag(GesValue.GesTag(reason), out var name) || !details(value.FailureDetails, out var described)) return false;")
        code.line("result = new GesModelFailure<TTag, TDetails>(name, described);")
        code.line("return true;")
        code.close()
        for (name, constraint) in [("OptionalValue", "struct"), ("OptionalObject", "class")] {
            code.blank()
            code.line("internal static bool \(name)OrFailure<T>(in GesValue value, Decoder<T> decode, out T? result) where T : \(constraint)")
            code.open("{")
            code.line("result = null;")
            code.line("if (\(absent("value", true))) return true;")
            code.line("if (!decode(value, out var decoded)) return false;")
            code.line("result = decoded;")
            code.line("return true;")
            code.close()
        }
    }

    private static func helpers(_ code: inout Code) {
        code.blank()
        code.line("internal delegate bool Decoder<T>(in GesValue value, out T result);")
        code.blank()
        code.line("internal static GesValue Field(GesValueMap fields, string name) => fields.Get(name) ?? GesValue.GesNothing();")
        code.blank()
        code.line("internal static bool Known(GesValueMap fields, string[] names)")
        code.open("{")
        code.line("for (var index = 0; index < fields.Length; index++)")
        code.line("    if (global::System.Array.IndexOf(names, fields.KeyAt(index)) < 0) return false;")
        code.line("return true;")
        code.close()
        code.blank()
        code.line("internal static GesValue Fields(string[] names, IGesExternalValue value)")
        code.open("{")
        code.line("var values = new GesValue[names.Length];")
        code.line("for (var index = 0; index < names.Length; index++) values[index] = value.GetField(names[index]) ?? GesValue.GesNothing();")
        code.line("return GesValue.GesMap(names, values);")
        code.close()
        code.blank()
        code.line("internal static GesValue Flags(string[] names, ulong mask)")
        code.open("{")
        code.line("var keys = new List<string>();")
        code.line("for (var index = 0; index < names.Length; index++)")
        code.line("    if ((mask >> index & 1) != 0) keys.Add(names[index]);")
        code.line("var values = new GesValue[keys.Count];")
        code.line("for (var index = 0; index < values.Length; index++) values[index] = GesValue.GesBoolean(true);")
        code.line("return GesValue.GesMap(keys.ToArray(), values);")
        code.close()
        code.blank()
        code.line("internal static bool Flags(in GesValue value, string[] names, out ulong result)")
        code.open("{")
        code.line("result = 0;")
        code.line("if (value.ValueKind != GesBytecodeTypeKind.Map || value.CustomTypeName is not null || value.MaterializedMap() is not { } map) return false;")
        code.line("for (var index = 0; index < map.Length; index++)")
        code.open("{")
        code.line("var member = global::System.Array.IndexOf(names, map.KeyAt(index));")
        code.line("var set = map.ValueAt(index);")
        code.line("if (member < 0 || set.ValueKind != GesBytecodeTypeKind.Boolean) return false;")
        code.line("if (set.AsBoolean()) result |= 1UL << member;")
        code.close()
        code.line("return true;")
        code.close()
        code.blank()
        code.line("internal static GesValue Tag(string name)")
        code.open("{")
        code.line("try")
        code.open("{")
        code.line("return GesValue.GesTag(name);")
        code.close()
        code.line("catch (global::System.ArgumentException)")
        code.open("{")
        code.line("return GesValue.GesNothing();")
        code.close()
        code.close()
        code.blank()
        code.line("internal static bool Tag(in GesValue value, out string result) => Read(value.ValueKind is GesBytecodeTypeKind.Tag or GesBytecodeTypeKind.Text, value.AsText(), out result);")
        code.blank()
        code.line("internal static bool Text(in GesValue value, out string result) => Read(value.ValueKind == GesBytecodeTypeKind.Text, value.AsText(), out result);")
        code.blank()
        code.line("internal static bool Bytes(in GesValue value, out byte[] result) => Read(value.ValueKind == GesBytecodeTypeKind.Bytes, value.AsBytes().ToArray(), out result);")
        code.blank()
        code.line("internal static bool Boolean(in GesValue value, out bool result) => Read(value.ValueKind == GesBytecodeTypeKind.Boolean, value.AsBoolean(), out result);")
        code.blank()
        code.line("internal static bool Percentage(in GesValue value, out double result) => Read(value.ValueKind == GesBytecodeTypeKind.Percentage, value.AsNumber(), out result);")
        code.blank()
        code.line(
            "internal static bool Number(in GesValue value, GesQuantityUnit unit, out double result)"
                + " => Read(value.ValueKind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float && value.ValueUnit == unit, value.AsNumber(), out result);"
        )
        code.blank()
        code.line("internal static bool Point(in GesValue value, GesQuantityUnit unit, out GesPoint result) => Read(GesPoint.FromValue(value, unit), out result);")
        code.blank()
        code.line("internal static bool Vector(in GesValue value, GesQuantityUnit unit, out GesVector result) => Read(GesVector.FromValue(value, unit), out result);")
        code.blank()
        code.line("internal static bool Integer(in GesValue value, GesQuantityUnit unit, out long result)")
        code.open("{")
        code.line("result = 0;")
        code.line("if (value.ValueUnit != unit) return false;")
        code.line("if (value.ValueKind == GesBytecodeTypeKind.Integer) result = value.AsInteger();")
        code.line("else if (value.ValueKind == GesBytecodeTypeKind.Float && value.AsNumber() is var number && number >= -9.2233720368547758E18 && number < 9.2233720368547758E18 && global::System.Math.Floor(number) == number) result = (long)number;")
        code.line("else return false;")
        code.line("return true;")
        code.close()
        code.blank()
        code.line("internal static bool Read<T>(bool valid, T value, out T result)")
        code.open("{")
        code.line("result = valid ? value : default!;")
        code.line("return valid;")
        code.close()
        code.blank()
        code.line("internal static bool Read<T>(T? value, out T result) where T : struct")
        code.open("{")
        code.line("result = value.GetValueOrDefault();")
        code.line("return value.HasValue;")
        code.close()
        code.blank()
        code.line("internal static bool OptionalValue<T>(in GesValue value, Decoder<T> decode, out T? result) where T : struct")
        code.open("{")
        code.line("result = null;")
        code.line("if (value.IsNothing) return true;")
        code.line("if (!decode(value, out var decoded)) return false;")
        code.line("result = decoded;")
        code.line("return true;")
        code.close()
        code.blank()
        code.line("internal static bool OptionalObject<T>(in GesValue value, Decoder<T> decode, out T? result) where T : class")
        code.open("{")
        code.line("result = null;")
        code.line("if (value.IsNothing) return true;")
        code.line("if (!decode(value, out var decoded)) return false;")
        code.line("result = decoded;")
        code.line("return true;")
        code.close()
        code.blank()
        code.line("internal static bool List<T>(in GesValue value, Decoder<T> element, out List<T> result)")
        code.open("{")
        code.line("result = null!;")
        code.line("if (value.ValueKind != GesBytecodeTypeKind.List) return false;")
        code.line("var items = value.AsList();")
        code.line("var list = new List<T>(items.Length);")
        code.line("for (var index = 0; index < items.Length; index++)")
        code.open("{")
        code.line("if (!element(items[index], out var item)) return false;")
        code.line("list.Add(item);")
        code.close()
        code.blank()
        code.line("result = list;")
        code.line("return true;")
        code.close()
        code.blank()
        code.line("internal static GesValue List<T>(List<T> list, Func<T, GesValue> element)")
        code.open("{")
        code.line("var items = new GesValue[list.Count];")
        code.line("for (var index = 0; index < items.Length; index++) items[index] = element(list[index]);")
        code.line("return GesValue.GesList(items);")
        code.close()
        code.blank()
        code.line("internal static bool Dice(in GesValue value, out List<int> result)")
        code.open("{")
        code.line("result = null!;")
        code.line("if (value.ValueKind != GesBytecodeTypeKind.Dice) return false;")
        code.line("result = new List<int>(value.AsDice());")
        code.line("return true;")
        code.close()
        code.blank()
        code.line("internal static GesValue Dice(List<int> rolls)")
        code.open("{")
        code.line("foreach (var roll in rolls)")
        code.line("    if (roll <= 0) return GesValue.GesNothing();")
        code.line("return GesValue.GesDice(rolls.ToArray());")
        code.close()
    }
}
