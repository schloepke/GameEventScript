// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime

// Writes Swift models: a Hashable, Sendable and Codable struct per schema with stored properties in declared order and a
// memberwise initializer, an enum per closed Tag and per union, and the runtime's GesPoint and GesVector for spatial fields.
enum GesSwiftModelEmitter {
    typealias Code = GesSchemaPlanner.Code
    typealias Names = [(name: String, origin: String)]

    static func emit(_ layout: GesModelLayout, _ options: GesSchemaGenerateOptions, extended: Int) throws(GesGeneratorError) -> GesCodeDocument {
        let schemaSet = try GesSchemaSetReference.from(options)
        var topLevel = GesModelPlanner.topLevel(layout, swift: true)
        try schemaSet?.reserve(&topLevel)
        try GesSchemaPlanner.checkTopLevel(topLevel, swift: true)
        let access = options.access == .public ? "public " : ""
        let header = GesModelPlanner.header(layout)
        let suffix = GesSchemaPlanner.suffix(header, options)
        let values = "__GesModelValues" + suffix
        let support = "__GesModels" + suffix
        var prologue = Code()
        prologue.line("// swift-format-ignore-file")
        prologue.blank()
        prologue.line(GesSchemaPlanner.runtimeImport(layout.isBuiltin))
        for module in options.imports { prologue.line("import " + module) }
        if GesComputedEmitter.usesMath(layout.types.map(\.derived)) { GesComputedLibrary.mathImport(&prologue) }
        prologue.blank()
        try GesModelPlanner.checkProtocols(layout, swift: true)
        var document = GesCodeDocument(
            header: header,
            prologue: prologue.text,
            space: try GesSchemaPlanner.namespace(options.namespace, GesSwiftEmitter.keywords),
            swift: true,
            access: access,
            holds: "model"
        )
        document.extended = extended
        let computed = GesModelPlanner.computed(layout, GesComputedEmitter.helper(options.namespace, suffix), swift: true)
        // The call that reads a document up to its roots and the throwing expression of the schema set that prints one: the schema
        // set's, or those of the helper holding the sources of this file.
        let holder = "__GesModelDocuments" + suffix
        // The helper that checks a schema set given to the readers of models that reach an open schema.
        let given = "__GesModelSets" + suffix
        let documents: GesModelPlanner.Documents?
        if !options.documents {
            documents = nil
        } else if let schemaSet {
            documents = (schemaSet.qualified + ".readDocument(text, roots: [", schemaSet.qualified + ".set", given)
        } else {
            documents = (holder + ".read(text, [", holder + ".set.get()", given)
        }
        let documentType = options.documents ? try GesModelPlanner.documentType(layout, document.space) : ""
        // Model messages and sets convert to and from messages through the values enum, which they need without --values.
        let messages = layout.types.contains { $0.kind != .schema }
        // Projections convert from their sources through it too.
        let valued = options.values || messages || layout.types.contains { !$0.conversions.isEmpty }
        if options.bindings || valued { try GesModelPlanner.checkDecoders(layout) }
        let schemas = "__GesModelSchemas" + suffix
        // Bindings and documents concern the schemas only.
        let plain = GesCSharpModelEmitter.schemasOnly(layout)
        // What another generation declares for this one, it references in that generation's namespace instead.
        for type in layout.types where !type.shared {
            let reads = plain.roots.contains(type.name) ? documents : nil
            document.units.append(
                GesCodeUnit(owner: type.name) { code in
                    if type.kind == .messages {
                        try messageSet(&code, layout, type, access, values, schemas)
                    } else if type.kind == .message {
                        try record(&code, layout, type, access, bindings: false, values: nil, computed: computed, documents: nil, messageValues: values, schemas: schemas)
                    } else {
                        try record(&code, layout, type, access, bindings: options.bindings, values: valued ? values : nil, computed: computed, documents: reads)
                    }
                }
            )
        }
        for protocolType in layout.protocols where !protocolType.shared {
            document.units.append(GesCodeUnit(owner: protocolType.name) { code in protocolDeclaration(&code, layout, protocolType, access) })
        }
        // Ids of several values convert through the handle types of the schema set, or of the embedded sources.
        let idTypeSet = schemaSet.map { $0.qualified + ".set" } ?? idTypesHolder(suffix) + ".set"
        for handle in layout.handles where !handle.shared {
            document.units.append(GesCodeUnit(owner: GesModelPlanner.handleName(handle.name), write: { code in self.handle(&code, layout.handles, handle, access, idTypeSet) }, handle: handle.name))
        }
        if schemaSet == nil && holdsIdValues(layout.handles.filter { !$0.shared }) {
            let shared = options.split != .none
            document.units.append(GesCodeUnit(owner: "", write: { code in idTypes(&code, idTypesHolder(suffix), layout.sources, layout.isBuiltin, shared) }, outside: true))
        }
        for set in GesModelPlanner.tagSets(layout) where !layout.sharedTagSets.contains(set.name) {
            document.units.append(
                GesCodeUnit(owner: set.name) { code in
                    tagEnum(&code, set.name, set.tags, access, "/// The tag set `:\(set.name)`, in declared order; the raw value is the tag's name.")
                }
            )
        }
        for union in GesModelPlanner.unions(layout) where !layout.sharedUnions.contains(union.union) {
            let unionTopLevel = topLevel
            document.units.append(
                GesCodeUnit(owner: union.union) { code in
                    // The nested types of the alternatives lie within the union's type, beside its cases.
                    var names = union.alternatives.map { (name: GesSchemaPlanner.camel($0.label), origin: "the alternative " + $0.label) }
                    names.append(contentsOf: GesModelPlanner.unionTypes(union))
                    try GesSchemaPlanner.unique(union.union, names, unionTopLevel)
                    try declarations(&code, union, access, union: union.union)
                }
            )
        }
        let stores = options.stores ? try GesModelPlanner.stores(layout, topLevel) : []
        let storeSet = schemaSet.map { $0.qualified + ".set" } ?? "__GesModelDocuments" + suffix + ".set.get()"
        for store in stores { document.units.append(GesCodeUnit(owner: store.name, write: { code in self.store(&code, store, access, storeSet, given) }, handle: store.handle.name)) }
        if options.bindings { document.units.append(GesCodeUnit(owner: "") { code in bindings(&code, plain, access, support, computed) }) }
        if valued { document.units.append(GesCodeUnit(owner: "") { code in valueConversions(&code, layout, values, support, computed) }) }
        if messages { document.units.append(GesCodeUnit(owner: "") { code in schemasHolder(&code, layout, schemas, schemaSet) }) }
        if let documents, !plain.roots.isEmpty {
            document.units.append(GesCodeUnit(owner: "") { code in documentTypeDeclaration(&code, plain, documentType, documents, access) })
            if schemaSet == nil { document.units.append(GesCodeUnit(owner: "") { code in documentsHolder(&code, layout, "__GesModelDocuments" + suffix) }) }
        }
        // A store's state is a model root, so the stores add no reason of their own.
        if documents != nil && plain.roots.contains(where: { GesModelPlanner.reachesOpen(layout, $0) }) {
            document.units.append(GesCodeUnit(owner: "") { code in givenSets(&code, given, stores: stores.contains(where: \.open)) })
        }
        if let setName = schemaSet?.declared {
            document.units.append(GesCodeUnit(owner: "") { code in GesSchemaSetReference.writeSwift(&code, setName, access, layout.sources, builtin: layout.isBuiltin, [], networks: false) })
        }
        let handleMaps = GesModelPlanner.usesHandleMaps(layout)
        if options.bindings || valued {
            document.units.append(GesCodeUnit(owner: "") { code in supportType(&code, support, open: layout.types.contains(where: \.open), handleMaps, failures: GesModelPlanner.usesFailures(layout), GesModelPlanner.closedTags(layout)) })
        }
        if layout.types.contains(where: { !$0.derived.isEmpty }) {
            let values = options.bindings || valued || computed.needsValues(layout.types.map { ($0.name, $0.derived) })
            let math = GesComputedEmitter.usesMath(layout.types.map(\.derived))
            let spatial = GesComputedEmitter.usesSpatial(layout.types.map(\.derived))
            let integers = GesComputedEmitter.usesIntegers(layout.types.map(\.derived))
            let temporal = GesComputedEmitter.usesTemporal(layout.types.map(\.derived))
            document.units.append(GesCodeUnit(owner: "") { code in GesComputedLibrary.write(&code, computed.helper, swift: true, values: values, math: math, spatial: spatial, integers: integers, temporal: temporal) })
        }
        return document
    }

    private static func name(_ name: String) -> String { GesSwiftEmitter.name(name) }

    // Reads a document of any root by its header, so that a host reading files of several kinds needs no switch on names.
    private static func documentTypeDeclaration(_ code: inout Code, _ layout: GesModelLayout, _ name: String, _ documents: GesModelPlanner.Documents, _ access: String) {
        let open = layout.roots.contains { GesModelPlanner.reachesOpen(layout, $0) }
        code.line("/// A GES document of one of the model roots of this file, chosen by its header `:Schema(:Name)`.")
        code.open("\(access)enum \(name): Hashable, Sendable {")
        for root in layout.roots {
            code.line("/// A document of `:\(root)`.")
            code.line("case \(member(root))(\(root))")
        }
        code.blank()
        code.line("/// Reads GES document text whose header names a model root of this file, as that root's `init(document:)` does.")
        code.line("/// - Throws: `GesDocumentError` when the text is no document, names no root of this file (`document.schemaMismatch`), or")
        code.line("///   breaks its schema, with the `document.*` or `wire.*` code, the line, the column and the field path.")
        if open { schemasDocumentation(&code, "a root") }
        code.open("\(access)init(document text: String\(open ? ", schemas: GesSchemaSet? = nil" : "")) throws(GesDocumentError) {")
        let own = "\(documents.read)\(layout.roots.map { GesSchemaPlanner.literal($0, swift: true) }.joined(separator: ", "))])"
        if open {
            readGiven(&code, own, documents.given, layout.roots.map { expected(layout.type($0), $0) })
        } else {
            code.line("let document = try \(own)")
        }
        code.open("do {")
        code.line("switch document.schema {")
        for (index, root) in layout.roots.enumerated() {
            code.line(
                index + 1 < layout.roots.count
                    ? "case \(GesSchemaPlanner.literal(root, swift: true)): self = .\(member(root))(try \(root)(gesValue: document.value))"
                    : "default: self = .\(member(root))(try \(root)(gesValue: document.value))"
            )
        }
        code.line("}")
        code.close("} catch {")
        code.line("    throw document.error(for: error)")
        code.line("}")
        code.close()
        code.close()
    }

    // Documents the parameter of an initializer that takes another schema set than the embedded one.
    private static func schemasDocumentation(_ code: inout Code, _ what: String) {
        code.line("///")
        code.line("/// `schemas` is the schema set to check against, such as one that `GesSchemaSet(extending:sources:)` builds to add fields; the")
        code.line("/// schema sources of this file without it. A set that declares \(what) differently than this file is `document.schemaMismatch`.")
    }

    // Reads a document with the set a caller gives, or else with the sources of the file, into the local `document`.
    private static func readGiven(_ code: inout Code, _ own: String, _ given: String, _ roots: [String]) {
        code.line("let document: GesSchemaDocument")
        code.open("if let schemas {")
        code.line("document = try \(given).read(text, schemas, [\(roots.joined(separator: ", "))])")
        code.close("} else {")
        code.line("    document = try \(own)")
        code.line("}")
    }

    // A root as the check of a given set takes it: its declared name, the name a set looks it up by and its hash.
    private static func expected(_ type: GesModelType, _ holder: String) -> String { "(\(literal(type.declared)), \(literal(type.lookup)), \(holder).schemaHash)" }

    // The checks of a schema set that a caller gives to a reader or writer: it must declare the model's schema, or the store's
    // handle type, as this file does, apart from the fields it adds, which no hash holds.
    private static func givenSets(_ code: inout Code, _ name: String, stores: Bool) {
        code.line("/// Checks a schema set given in place of the schema sources of this file: only the fields it adds to open schemas may differ.")
        code.open("enum \(name) {")
        code.open("static func read(_ text: String, _ schemas: GesSchemaSet, _ roots: [(name: String, lookup: String, hash: UInt64)]) throws(GesDocumentError) -> GesSchemaDocument {")
        code.open("for root in roots where (try? schemas.schema(root.lookup))?.hash != root.hash {")
        code.line("throw GesDocumentError(code: GesSchemaDocument.schemaMismatch, line: 1, column: 1, message: message(\":\" + root.name))")
        code.close()
        code.line("return try GesSchemaDocument(text, schemas: schemas, expected: roots.map { $0.name })")
        code.close()
        code.blank()
        code.open("static func check(_ schemas: GesSchemaSet, _ name: String, _ hash: UInt64) throws -> GesSchemaSet {")
        code.line("guard (try? schemas.schema(name))?.hash == hash else { throw GesApiError.invalidArgument(message(\":\" + name)) }")
        code.line("return schemas")
        code.close()
        code.blank()
        if stores {
            code.open("static func handleType(_ schemas: GesSchemaSet, _ name: String, _ own: GesHandleType) throws -> GesHandleType {")
            code.line("guard let type = try? schemas.handleType(name), type.linkHash == own.linkHash else { throw GesApiError.invalidArgument(message(\"@\" + name)) }")
            code.line("return type")
            code.close()
            code.blank()
        }
        code.open("static func message(_ name: String) -> String {")
        code.line("\"The schema set does not declare \\(name) as this generated code does; build it on the set of the generated code.\"")
        code.close()
        code.close()
    }

    // The schema sources of this file, parsed when a document is first read.
    private static func documentsHolder(_ code: inout Code, _ layout: GesModelLayout, _ holder: String) {
        code.line("/// The schema sources of this file, against which documents are read and printed.")
        code.open("enum \(holder) {")
        code.open("static let set = Result<GesSchemaSet, any Error> {")
        code.open(GesSchemaPlanner.parseCall(layout.isBuiltin, swift: true))
        for source in layout.sources {
            code.open("GesSchemaSource(name: \(GesSchemaPlanner.literal(source.name, swift: true)), text: [")
            for line in GesSchemaPlanner.lines(source.text) { code.line(GesSchemaPlanner.literal(line, swift: true) + ",") }
            code.close("].joined(separator: \"\\n\")),")
        }
        code.close("])")
        code.close()
        code.blank()
        code.open("static func read(_ text: String, _ roots: [String]) throws(GesDocumentError) -> GesSchemaDocument {")
        code.open("guard let set = try? Self.set.get() else {")
        code.line("throw GesDocumentError(code: GesSchemaDocument.schemaMismatch, line: 1, column: 1, message: \"The embedded schema sources no longer parse.\")")
        code.close()
        code.line("return try GesSchemaDocument(text, schemas: set, expected: roots)")
        code.close()
        code.close()
    }

    static func member(_ pascal: String) -> String { GesSwiftEmitter.member(pascal) }

    static func label(_ pascal: String) -> String { GesSwiftEmitter.label(pascal) }

    static func argument(_ pascal: String) -> String { GesSwiftEmitter.argument(pascal) }

    static func parameter(_ pascal: String) -> String { GesSwiftEmitter.parameter(pascal) }

    static func given(_ pascal: String) -> String { GesSwiftEmitter.given(pascal) }

    /// The read-only properties of the fields a schema lends with `with`.
    private static func protocolDeclaration(_ code: inout Code, _ layout: GesModelLayout, _ protocolType: GesModelProtocol, _ access: String) {
        let refines = protocolType.takes.map { GesModelPlanner.protocolReference(layout, $0, swift: true) }
        code.line("/// The fields of the schema `:\(protocolType.name)`, which every model type that takes them unchanged with `with` has.")
        code.open("\(access)protocol \(GesModelPlanner.protocolName(layout, protocolType.name, swift: true))\(refines.isEmpty ? "" : ": " + refines.joined(separator: ", ")) {")
        for (index, field) in GesModelPlanner.fields(GesModelType(name: protocolType.name, fields: protocolType.fields)).enumerated() {
            if index > 0 { code.blank() }
            code.line("/// `\(field.field.name): \(GesModelPlanner.describe(layout, field.field))`.")
            code.line("var \(member(field.base)): \(self.type(field.value)) { get }")
        }
        code.close()
    }

    private static func record(
        _ code: inout Code,
        _ layout: GesModelLayout,
        _ type: GesModelType,
        _ access: String,
        bindings: Bool,
        values: String?,
        computed: GesComputedEmitter,
        documents: GesModelPlanner.Documents?,
        messageValues: String? = nil,
        schemas: String? = nil
    ) throws(GesGeneratorError) {
        if type.packed != nil {
            try packedRecord(&code, layout, type, access, bindings: bindings, values: values, documents: documents)
            return
        }
        let fields = GesModelPlanner.fields(type)
        let key = fields.first { $0.field.key }
        let identity = key.map { GesSchemaPlanner.camel($0.base) != "id" } ?? false
        var names: Names = []
        for field in fields {
            names.append((GesSchemaPlanner.camel(field.base), "the field " + field.field.name))
            nested(field.value, &names, field.field.name)
        }
        if type.open { names.append((GesModelPlanner.addedName, "the generated member addedFields")) }
        if let key, identity { names.append(("id", "the identity of the key " + key.field.name)) }
        names.append(("schemaHash", "the generated member schemaHash"))
        // Hashable's requirements: a stored hashValue would satisfy the deprecated requirement in place of the synthesized one.
        names.append(("hashValue", "the Hashable member hashValue"))
        names.append(("hash", "the Hashable member hash(into:)"))
        for constant in type.constants { names.append((constant.name, "the let " + constant.name)) }
        GesComputedEmitter.names(type.derived, type.name, swift: true, &names)
        if bindings { names.append(("externalValue", "the generated member externalValue")) }
        if values != nil { names += ["toGesValue", "toStoredValue", "schemaName"].map { ($0, "the generated member " + $0) } }
        if documents != nil { names.append(("document", "the generated member document")) }
        if messageValues != nil { names += ["toMessage", "messageName"].map { ($0, "the generated member " + $0) } }
        if bindings && fields.contains(where: { $0.field.name == "fields" }) {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "In '\(type.name)', the field fields and the generated field fields of its bindings share a name.")
        }
        // The values of the record defaults are held by a type named after the type.
        if bindings || values != nil, fields.contains(where: { $0.field.defaultValue?.kind == .record }), GesModelPlanner.topLevel(layout, swift: true).contains(type.name + "Defaults") {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "The record defaults of '\(type.name)' are generated as '\(type.name)Defaults', which hides the top-level type of that name.")
        }
        try GesSchemaPlanner.unique(type.name, names, GesModelPlanner.topLevel(layout, swift: true))

        code.line(
            type.kind == .message
                ? "/// The model of the message `\(type.declared)`: its arguments and a Boolean per tag, a plain value that is never encoded."
                : "/// The model of the schema `:\(type.name)`: a plain value that is never encoded."
        )
        let adopted = GesModelPlanner.adopted(layout, type, swift: true).map { ", " + $0 }.joined() + (type.kind == .message ? ", GesMessageModel" : values != nil ? ", GesModel" : "")
        code.open("\(access)struct \(type.name): Hashable, Sendable, Codable\(key == nil ? "" : ", Identifiable")\(adopted) {")
        code.line(
            type.kind == .message
                ? "/// The hash of the message `\(type.declared)`, which wire code of it carries too; a test that compares it notices stale generated code."
                : "/// The hash of the schema `:\(type.name)`, which wire records of it carry too; a test that compares it notices stale generated code."
        )
        code.line("\(access)static let schemaHash: UInt64 = 0x\(GesSchemaLayoutJson.hex(type.hash))")
        if type.kind == .message {
            messageIdentity(&code, type, access)
        } else if values != nil {
            code.line("/// The name of the schema `:\(type.name)`, which a resolver that answers this model names.")
            code.line("\(access)static let schemaName = \(GesSchemaPlanner.literal(type.declared, swift: true))")
        }
        GesSwiftEmitter.lets(&code, type.constants, access, nil)
        // An open schema's added fields are one more member, a free Map after the declared fields.
        let members = GesModelPlanner.members(type, fields)
        if !members.isEmpty { code.blank() }
        for (index, field) in fields.enumerated() {
            if index > 0 { code.blank() }
            code.line("/// `\(field.field.name): \(GesModelPlanner.describe(layout, field.field))`.")
            code.line("\(access)var \(member(field.base)): \(self.type(field.value))")
        }
        if type.open {
            if !fields.isEmpty { code.blank() }
            code.line("/// The fields that the schema of this file does not declare, by name: those that `extend schema` adds in the schema set a value was read")
            code.line("/// with. A record is a normalized Record of its schema. Writing puts them back; the name of a declared field traps there.")
            code.line("\(access)var addedFields: GesDataMap")
        }
        if let key, identity {
            code.blank()
            code.line("/// The key `\(key.field.name)`, which identifies the record in a keyed list.")
            code.line("\(access)var id: \(self.type(key.value)) { self.\(member(key.base)) }")
        }
        computed.members(&code, type.name, type.derived, String(access.dropLast(access.hasSuffix(" ") ? 1 : 0)))
        code.blank()
        let siblings = fields.contains { GesModelPlanner.sibling(fields, $0) != nil }
        code.line("/// Creates a record from its fields; an absent value defaults to nil, a list to empty and a field with a default to it\(siblings ? ", where nil takes the field it names" : "").")
        let parameters = members.map { field in
            if GesModelPlanner.sibling(members, field) != nil { return "\(parameter(field.base)): \(plain(field.value))? = nil" }
            if let fallback = field.field.defaultValue { return "\(parameter(field.base)): \(self.type(field.value)) = \(native(layout, field.value, fallback))" }
            return "\(parameter(field.base)): \(self.type(field.value))\(defaultValue(field.value))"
        }
        code.open("\(access)init(\(parameters.joined(separator: ", "))) {")
        for index in GesModelPlanner.readOrder(members) {
            let field = members[index]
            let fallback = GesModelPlanner.sibling(members, field).map { " ?? self." + member(members[$0].base) } ?? ""
            code.line("self.\(member(field.base)) = \(given(field.base))\(fallback)")
        }
        code.close()
        if type.open { openCodable(&code, type, fields, access) }
        if bindings {
            code.blank()
            code.line("/// The record as the external value `:\(type.name)` of ``GesTypes``; scripts read its fields as this copy holds them.")
            code.line("\(access)func externalValue() -> GesValue { .external(GesTypes.\(type.name)__Value(self)) }")
            code.blank()
            code.line("/// Reads a `:\(type.name)` that a script holds, or fails for another value.")
            code.open("\(access)init?(externalValue value: GesValue) {")
            code.line("guard let held = value.externalValue as? GesTypes.\(type.name)__Value else { return nil }")
            code.line("self = held.record")
            code.close()
        }
        if let values {
            code.blank()
            code.line("/// The record as a plain GES Record of its fields, as `GesSchemaValues` decodes the bytes of the record, with the")
            code.line("/// computed fields at every depth: a lazy Record over a copy of the record taken now.")
            code.line("\(access)func toGesValue() -> GesValue { \(values).lazyValue(self) }")
            code.blank()
            storedValue(&code, values, access)
            code.blank()
            code.line("/// Reads a Record of this schema, or a Map of only its fields, as `GesSchemaValues` encodes it.")
            code.line("/// - Throws: `GesWireError` with `wire.typeMismatch` at the path of a field that does not convert.")
            code.line("\(access)init(gesValue value: GesValue) throws(GesWireError) { self = try \(values).read\(type.name)(value, \"\") }")
            for conversion in type.conversions {
                code.blank()
                code.line("/// Narrows a `:\(conversion.source)` to this projection: every taken field along its path, absent where an optional Record")
                code.line("/// on the path is absent. It never fails, since the source holds valid values.")
                code.line("\(access)init(_ source: \(layout.type(conversion.source).space ?? "")\(conversion.source)) { self = \(values).\(type.name)__From__\(conversion.source)(source) }")
            }
        }
        if let documents {
            code.blank()
            code.line("/// Reads a record from GES document text with the header `:Schema(:\(type.name))`: the document is checked against the schema")
            code.line("/// sources of this file, and fields it leaves out take their defaults. Reading allocates and does no file I/O.")
            code.line("/// - Throws: `GesDocumentError` when the text is no document, names another schema (`document.schemaMismatch`), or breaks the")
            code.line("///   schema, with the `document.*` or `wire.*` code, the line, the column and the field path.")
            let open = GesModelPlanner.reachesOpen(layout, type.name)
            let own = "\(documents.read)\(GesSchemaPlanner.literal(type.declared, swift: true))])"
            if open { schemasDocumentation(&code, "`:\(type.name)`") }
            code.open("\(access)init(document text: String\(open ? ", schemas: GesSchemaSet? = nil" : "")) throws(GesDocumentError) {")
            if open {
                readGiven(&code, own, documents.given, [expected(type, "Self")])
            } else {
                code.line("let document = try \(own)")
            }
            code.open("do {")
            code.line("self = try Self(gesValue: document.value)")
            code.close("} catch {")
            code.line("    throw document.error(for: error)")
            code.line("}")
            code.close()
            documentText(&code, type, access, documents.set, given: open ? documents.given : nil)
        }
        if let messageValues, let schemas { messageConversions(&code, type, access, messageValues, schemas) }
        for field in fields { try declarations(&code, field.value, access) }
        code.close()
    }

    // The coded form of an open schema's model: the one the compiler synthesizes for its fields, with `addedFields` only where it holds
    // any, so that the form without them is that of a schema that is not open; an added name of a declared field does not decode.
    private static func openCodable(_ code: inout Code, _ type: GesModelType, _ fields: [GesModelPlanField], _ access: String) {
        code.blank()
        code.open("private enum __CodingKeys: String, Swift.CodingKey {")
        for field in fields { code.line("case \(member(field.base))") }
        code.line("case addedFields")
        code.close()
        code.blank()
        code.line("/// Decodes the fields by name; `addedFields` may be left out.")
        code.open("\(access)init(from decoder: any Swift.Decoder) throws {")
        code.line("let container = try decoder.container(keyedBy: __CodingKeys.self)")
        for field in fields {
            code.line("self.\(member(field.base)) = try container.\(field.value.nullable ? "decodeIfPresent" : "decode")(\(plain(field.value)).self, forKey: .\(member(field.base)))")
        }
        code.line("let added = try container.decodeIfPresent(GesDataMap.self, forKey: .addedFields) ?? .empty")
        let declared = fields.map { literal($0.field.name) } + type.computed.map { literal($0.name) }
        if !declared.isEmpty {
            code.open("if let name = [\(declared.joined(separator: ", "))].first(where: { added.containsKey($0) }) {")
            code.line("throw Swift.DecodingError.dataCorruptedError(forKey: .addedFields, in: container, debugDescription: \"The added field \\(name) takes the name of a field that the schema declares.\")")
            code.close()
        }
        code.line("self.addedFields = added")
        code.close()
        code.blank()
        code.line("/// Encodes the fields by name, and `addedFields` where it holds any.")
        code.open("\(access)func encode(to encoder: any Swift.Encoder) throws {")
        code.line("var container = encoder.container(keyedBy: __CodingKeys.self)")
        for field in fields {
            code.line("try container.\(field.value.nullable ? "encodeIfPresent" : "encode")(self.\(member(field.base)), forKey: .\(member(field.base)))")
        }
        code.line("if self.addedFields.length > 0 { try container.encode(self.addedFields, forKey: .addedFields) }")
        code.close()
    }

    // A packed type that wire code declares itself, without conversions, as the model code of the same schema declares it. A
    // wire root's members extend it, so its fields must not take their names, nor `toValue` with `--values`.
    static func packedType(_ code: inout Code, _ layout: GesModelLayout, _ name: String, _ access: String, root: Bool, values: Bool) throws(GesGeneratorError) {
        let members = !root ? [] : values ? packedWireMembers + ["toValue"] : packedWireMembers
        try packedRecord(&code, layout, layout.types.first { $0.name == name }!, access, bindings: false, values: nil, documents: nil, wireMembers: members)
    }

    // The members that the wire code of a packed root adds to its type; `schemaHash` and `init` are the model's own.
    private static let packedWireMembers = [
        "bindingHash", "maxByteCount", "write", "encodedByteCount", "encoded", "read", "wireEquals", "copy", "quantize", "writeDelta", "deltaEncodedByteCount", "deltaEncoded", "readDelta",
    ]

    // A packed schema's model: a struct whose one stored property is its word, with a property per field at its bits, so that
    // `MemoryLayout<T>.stride` is the word's size and a list of them is a dense array; wire code of the schema holds the same
    // word. Hashable and equality compare the word; Codable writes the fields by name.
    private static func packedRecord(
        _ code: inout Code,
        _ layout: GesModelLayout,
        _ type: GesModelType,
        _ access: String,
        bindings: Bool,
        values: String?,
        documents: GesModelPlanner.Documents?,
        wireMembers: [String] = []
    ) throws(GesGeneratorError) {
        let fields = GesModelPlanner.fields(type)
        let packedLayout = type.packed!
        let wire = packedLayout.type(type.name)
        let raw = GesSwiftEmitter.packedRaw(wire.packedWidth)
        var names: Names = []
        for field in fields {
            names.append((GesSchemaPlanner.camel(field.base), "the field " + field.field.name))
            names.append(("fits" + field.base, "the generated member fits" + field.base))
            nested(field.value, &names, field.field.name)
        }
        for reserved in ["schemaHash", "bits", "rawValue", "isValid", "hashValue", "hash"] { names.append((reserved, "the generated member " + reserved)) }
        for reserved in wireMembers { names.append((reserved, "the wire member " + reserved)) }
        for constant in type.constants { names.append((constant.name, "the let " + constant.name)) }
        if bindings { names.append(("externalValue", "the generated member externalValue")) }
        if values != nil { names += ["toGesValue", "toStoredValue", "schemaName"].map { ($0, "the generated member " + $0) } }
        if documents != nil { names.append(("document", "the generated member document")) }
        if bindings && fields.contains(where: { $0.field.name == "fields" }) {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "In '\(type.name)', the field fields and the generated field fields of its bindings share a name.")
        }
        if bindings || values != nil, fields.contains(where: { $0.field.defaultValue?.kind == .record }), GesModelPlanner.topLevel(layout, swift: true).contains(type.name + "Defaults") {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "The record defaults of '\(type.name)' are generated as '\(type.name)Defaults', which hides the top-level type of that name.")
        }
        try GesSchemaPlanner.unique(type.name, names, GesModelPlanner.topLevel(layout, swift: true))

        let bits = GesCSharpEmitter.packedLayout(packedLayout, wire)
        var packed: [GesCSharpEmitter.PackedField] = []
        for index in fields.indices {
            let value = fields[index].value
            let nestedRaw = value.kind == .schema ? GesSwiftEmitter.packedRaw(packedLayout.type(value.model.schema).packedWidth) : nil
            packed.append(
                GesCSharpEmitter.PackedField(field: bits[index].field, shift: bits[index].shift, width: bits[index].width, member: fields[index].base, type: plain(value), nestedRaw: nestedRaw)
            )
        }

        code.line("/// The model of the packed schema `:\(type.name)`: one \(wire.packedWidth)-bit word, whose fields lie at their bits from the least significant")
        code.line("/// bit in declared order, as the record's wire bytes hold them.")
        let adopted = GesModelPlanner.adopted(layout, type, swift: true).map { ", " + $0 }.joined() + (values != nil && type.kind != .message ? ", GesModel" : "")
        code.open("\(access)struct \(type.name): Hashable, Sendable, Codable\(adopted) {")
        code.line("/// The hash of the schema `:\(type.name)`, which wire records of it carry too; a test that compares it notices stale generated code.")
        code.line("\(access)static let schemaHash: UInt64 = 0x\(GesSchemaLayoutJson.hex(type.hash))")
        if values != nil, type.kind != .message {
            code.line("/// The name of the schema `:\(type.name)`, which a resolver that answers this model names.")
            code.line("\(access)static let schemaName = \(GesSchemaPlanner.literal(type.declared, swift: true))")
        }
        code.blank()
        code.line("/// The bits that the fields take, those of the record on the wire; the word's other bits are zero.")
        code.line("\(access)static let bits = \(wire.packedBits)")
        GesSwiftEmitter.lets(&code, type.constants, access, nil)
        code.blank()
        code.line("/// The word, whose first `bits` bits, written little-endian, are the record's wire bytes.")
        code.line("\(access)private(set) var rawValue: \(raw)")
        code.blank()
        code.line("/// Takes a word whose validity is known, without checking it; an invalid word gives values outside their fields.")
        code.line("\(access)init(uncheckedRawValue rawValue: \(raw)) { self.rawValue = rawValue }")
        code.blank()
        code.line("/// Reads a word from foreign data, checked as decoding checks it, or fails when the word is not valid.")
        code.open("\(access)init?(rawValue: \(raw)) {")
        code.line("guard Self.isValid(rawValue) else { return nil }")
        code.line("self.rawValue = rawValue")
        code.close()
        code.blank()
        code.line("/// Whether a word holds a valid value in every field: an index within its range or tag set and zero bits above `bits`.")
        var checks = GesSwiftEmitter.packedChecks(packed)
        if wire.packedBits < wire.packedWidth { checks.insert("UInt64(rawValue) >> \(wire.packedBits) == 0", at: 0) }
        code.line("\(access)static func isValid(_ rawValue: \(raw)) -> Bool { \(checks.isEmpty ? "true" : checks.joined(separator: " && ")) }")
        if !fields.isEmpty {
            code.blank()
            let siblings = fields.contains { GesModelPlanner.sibling(fields, $0) != nil }
            code.line("/// Creates a record from its fields; a field with a default defaults to it\(siblings ? ", where nil takes the field it names" : ""). A value outside its field traps.")
            let parameters = fields.map { field in
                GesModelPlanner.sibling(fields, field) == nil
                    ? "\(parameter(field.base)): \(self.type(field.value))\(field.field.defaultValue.map { " = " + native(layout, field.value, $0) } ?? "")"
                    : "\(parameter(field.base)): \(plain(field.value))? = nil"
            }
            code.open("\(access)init(\(parameters.joined(separator: ", "))) {")
            code.line("rawValue = 0")
            for index in GesModelPlanner.readOrder(fields) {
                let field = fields[index]
                let sibling = GesModelPlanner.sibling(fields, field)
                code.line("self.\(member(field.base)) = \(given(field.base))\(sibling.map { " ?? self." + member(fields[$0].base) } ?? "")")
            }
            code.close()
        }
        for (index, field) in fields.enumerated() {
            let tags = field.value.model.tags.map(name)
            code.blank()
            code.line("/// `\(field.field.name): \(GesModelPlanner.describe(layout, field.field))`. A value set outside the field traps.")
            code.open("\(access)var \(member(field.base)): \(self.type(field.value)) {")
            GesSwiftEmitter.packedAccessors(&code, packed[index], raw, field.base, tags)
            code.close()
            if let fits = GesSwiftEmitter.packedFits(packed[index]) {
                code.blank()
                code.line("/// Whether a value fits `\(field.field.name)`, so that setting it does not trap.")
                code.line("\(access)static func fits\(field.base)(_ value: \(self.type(field.value))) -> Bool { \(fits) }")
            }
        }
        code.blank()
        // An enum without cases cannot have a raw type.
        code.open(fields.isEmpty ? "private enum __CodingKeys: Swift.CodingKey {" : "private enum __CodingKeys: String, Swift.CodingKey {")
        for field in fields { code.line("case \(member(field.base)) = \(GesSchemaPlanner.literal(field.field.name, swift: true))") }
        code.close()
        code.blank()
        code.line("/// Decodes the fields by name and checks each as its setter does.")
        code.open("\(access)init(from decoder: any Swift.Decoder) throws {")
        code.line(fields.isEmpty ? "_ = try decoder.container(keyedBy: __CodingKeys.self)" : "let container = try decoder.container(keyedBy: __CodingKeys.self)")
        code.line("rawValue = 0")
        for (index, field) in fields.enumerated() {
            code.line("let field\(index) = try container.decode(\(self.type(field.value)).self, forKey: .\(member(field.base)))")
            if GesSwiftEmitter.packedFits(packed[index]) != nil {
                code.line(
                    "guard Self.fits\(field.base)(field\(index)) else { throw Swift.DecodingError.dataCorruptedError(forKey: .\(member(field.base)), in: container, debugDescription: \"Outside the range of \(field.field.name).\") }"
                )
            }
            code.line("self.\(member(field.base)) = field\(index)")
        }
        code.close()
        code.blank()
        code.line("/// Encodes the fields by name.")
        code.open("\(access)func encode(to encoder: any Swift.Encoder) throws {")
        code.line(fields.isEmpty ? "_ = encoder.container(keyedBy: __CodingKeys.self)" : "var container = encoder.container(keyedBy: __CodingKeys.self)")
        for field in fields { code.line("try container.encode(self.\(member(field.base)), forKey: .\(member(field.base)))") }
        code.close()
        if bindings {
            code.blank()
            code.line("/// The record as the external value `:\(type.name)` of ``GesTypes``; scripts read its fields as this copy holds them.")
            code.line("\(access)func externalValue() -> GesValue { .external(GesTypes.\(type.name)__Value(self)) }")
            code.blank()
            code.line("/// Reads a `:\(type.name)` that a script holds, or fails for another value.")
            code.open("\(access)init?(externalValue value: GesValue) {")
            code.line("guard let held = value.externalValue as? GesTypes.\(type.name)__Value else { return nil }")
            code.line("self = held.record")
            code.close()
        }
        if let values {
            code.blank()
            code.line("/// The record as a plain GES Record of its fields, as `GesSchemaValues` decodes the bytes of the record; a List of many")
            code.line("/// packed records is faster through their words. It holds the computed fields at every depth: a lazy Record over a")
            code.line("/// copy of the record taken now.")
            code.line("\(access)func toGesValue() -> GesValue { \(values).lazyValue(self) }")
            code.blank()
            storedValue(&code, values, access)
            code.blank()
            code.line("/// Reads a Record of this schema, or a Map of only its fields, as `GesSchemaValues` encodes it.")
            code.line("/// - Throws: `GesWireError` with `wire.typeMismatch` at the path of a field that does not convert.")
            code.line("\(access)init(gesValue value: GesValue) throws(GesWireError) { self = try \(values).read\(type.name)(value, \"\") }")
            for conversion in type.conversions {
                code.blank()
                code.line("/// Narrows a `:\(conversion.source)` to this projection: every taken field along its path, absent where an optional Record")
                code.line("/// on the path is absent. It never fails, since the source holds valid values.")
                code.line("\(access)init(_ source: \(layout.type(conversion.source).space ?? "")\(conversion.source)) { self = \(values).\(type.name)__From__\(conversion.source)(source) }")
            }
        }
        if let documents {
            code.blank()
            code.line("/// Reads a record from GES document text with the header `:Schema(:\(type.name))`, as the records of this file do.")
            code.line("/// - Throws: `GesDocumentError` when the text is no document, names another schema or breaks the schema.")
            code.open("\(access)init(document text: String) throws(GesDocumentError) {")
            code.line("let document = try \(documents.read)\(GesSchemaPlanner.literal(type.declared, swift: true))])")
            code.open("do {")
            code.line("self = try Self(gesValue: document.value)")
            code.close("} catch {")
            code.line("    throw document.error(for: error)")
            code.line("}")
            code.close()
            documentText(&code, type, access, documents.set)
        }
        for field in fields { try declarations(&code, field.value, access) }
        code.close()
    }

    // The nested types that a model value declares, which the wire code's conversion checks against the wire namespace too.
    static func nested(_ value: GesModelPlanValue, _ names: inout Names, _ field: String) {
        if !value.nested.isEmpty && !value.beside { names.append((value.nested, GesSchemaPlanner.nestedTypeOrigin + "of the field " + field)) }
        if let element = value.element { nested(element, &names, field) }
        for alternative in value.alternatives { nested(alternative, &names, field) }
    }

    /// Returns the record read from `field<n>`, setting afterwards the optional fields whose initializer would take a sibling.
    // The tests `fits<Field>` of a packed model's fields by index, nil where every value fits or the model is not packed, so
    // that converting a value fails as a GesWireError where the field's setter would trap.
    private static func packedChecks(_ type: GesModelType, _ fields: [GesModelPlanField]) -> [String?] {
        guard let packedLayout = type.packed else { return Array(repeating: nil, count: fields.count) }
        let bits = GesCSharpEmitter.packedLayout(packedLayout, packedLayout.type(type.name))
        return fields.indices.map { index in
            let field = GesCSharpEmitter.PackedField(field: bits[index].field, shift: bits[index].shift, width: bits[index].width, member: fields[index].base, type: "", nestedRaw: nil)
            return GesSwiftEmitter.packedFits(field) == nil ? nil : "\(type.space ?? "")\(type.name).fits\(fields[index].base)"
        }
    }

    // The condition that a converted packed field fits, appended to its `let` in a condition list.
    private static func fits(_ checks: [String?], _ index: Int, _ value: String) -> String { checks[index].map { ", \($0)(\(value))" } ?? "" }

    private static func construct(_ code: inout GesSchemaPlanner.Code, _ type: String, _ arguments: String, _ fields: [GesModelPlanField]) {
        let kept = GesModelPlanner.kept(fields)
        if kept.isEmpty {
            code.line("return \(type)(\(arguments))")
            return
        }
        code.line("var record = \(type)(\(arguments))")
        for index in kept { code.line("record.\(member(fields[index].base)) = field\(index)") }
        code.line("return record")
    }

    /// A literal default as a native value; a record calls the memberwise initializer of its model with the fields the literal
    /// names. Outside its record, `owner` names a closed Tag that fills a List through the record.
    static func native(_ layout: GesModelLayout, _ value: GesModelPlanValue, _ fallback: GesLayoutDefault, _ owner: String? = nil) -> String {
        if GesModelPlanner.fill(value, fallback) {
            let element = value.element!
            let annotation = if let owner, element.kind == .tag, element.closedTag { nestedReference(element, owner) } else { type(element) }
            return "(0..<\(value.model.max!)).map { _ -> \(annotation) in \(native(layout, element, fallback)) }"
        }
        return switch fallback.kind {
        case .boolean: fallback.boolean ? "true" : "false"
        case .tag where value.closedTag: "." + name(fallback.value)
        // A date and time default is its canonical text, which the type reads.
        case .text where value.kind == .temporal: "\(plain(value))(\(literal(fallback.value)))!"
        case .tag, .text: literal(fallback.value)
        case .record:
            "\(plain(value))(\(GesModelPlanner.entries(layout, value, fallback).map { "\(argument($0.field.base)): \(native(layout, $0.field.value, $0.value))" }.joined(separator: ", ")))"
        case .empty: value.kind == .map || value.kind == .values ? ".empty" : "[]"
        default: GesModelPlanner.number(value, fallback)
        }
    }

    /// The GES value that a field left out of a Record or Map takes: its literal default, the value read for the sibling it
    /// names, or else `missing`.
    /// A record default reads the value that `defaults` built once for the field.
    private static func held(_ layout: GesModelLayout, _ fields: [GesModelPlanField], _ index: Int, _ owner: String, _ support: String, _ defaults: String, _ sibling: (Int) -> String, _ missing: String) -> String {
        let field = fields[index]
        let key = "fields.get(\(literal(field.field.name)))"
        guard let fallback = field.field.defaultValue else { return missing }
        switch fallback.kind {
        case .field: return "\(key) ?? \(sibling(GesModelPlanner.sibling(fields, field)!))"
        case .tag where !GesModelPlanner.fill(field.value, fallback): return "\(key) ?? \(support).tag(\(literal(fallback.value)))"
        case .record: return "\(key) ?? \(defaults).\(member(field.base))"
        case .empty: return "\(key) ?? \(field.value.kind == .map ? "GesDataMap.empty.toValue()" : ".list([])")"
        default: return "\(key) ?? \(encode(field.value, owner, native(layout, field.value, fallback, owner), "", support, nullable: false, plain: true))"
        }
    }

    /// A field's GES value inline, following defaults to siblings; `.nothing` when no value or default is left.
    private static func inline(_ layout: GesModelLayout, _ fields: [GesModelPlanField], _ index: Int, _ owner: String, _ support: String, _ defaults: String) -> String {
        held(layout, fields, index, owner, support, defaults, { inline(layout, fields, $0, owner, support, defaults) }, "fields.get(\(literal(fields[index].field.name))) ?? .nothing")
    }

    /// The GES values of a type's record defaults in an enum of their own, built once on first use, so that a left-out record
    /// field neither creates a model nor encodes one on every read.
    private static func defaults(_ code: inout GesSchemaPlanner.Code, _ layout: GesModelLayout, _ fields: [GesModelPlanField], _ name: String, _ owner: String, _ support: String) {
        let records = fields.filter { $0.field.defaultValue?.kind == .record }
        if records.isEmpty { return }
        code.line("/// The values of the record defaults of `:\(owner)`, built once; immutable, so sharing them across threads is safe.")
        code.open("private enum \(name) {")
        for field in records {
            code.line("nonisolated(unsafe) static let \(member(field.base)): GesValue = \(encode(field.value, owner, native(layout, field.value, field.field.defaultValue!), "", support, nullable: false, plain: true))")
        }
        code.close()
        code.blank()
    }

    static func defaultValue(_ value: GesModelPlanValue) -> String {
        value.nullable
            ? " = nil"
            : value.kind == .list || value.kind == .dice || value.kind == .bytes || value.kind == .flags
                ? " = []" : value.kind == .handleMap ? " = [:]" : value.kind == .values || value.kind == .handlerSet ? " = .empty" : value.kind == .dependent ? " = .nothing" : ""
    }

    static func type(_ value: GesModelPlanValue) -> String { plain(value) + (value.nullable ? "?" : "") }

    // The type of an integer: an Int where both bounds are literals within Int32, so that it holds every value on a 32-bit
    // platform too, and an Int64 otherwise (specs/Schemas.md#integer-types).
    static func integer(_ value: GesModelPlanValue) -> String { GesModelPlanner.wideInteger(value) ? "Int64" : "Int" }

    static func plain(_ value: GesModelPlanValue) -> String {
        switch value.kind {
        case .boolean: "Bool"
        case .number: value.model.integer ? integer(value) : "Double"
        case .tag: value.closedTag ? nested(value) : "String"
        case .text: "String"
        case .bytes: "[UInt8]"
        case .list: "[\(type(value.element!))]"
        case .values: "GesDataList"
        case .map: "GesDataMap"
        case .typeValue: "GesTypeReference"
        case .handler: "GesMessageSignature"
        case .handlerSet: "GesHandlerSet"
        case .dependent: "GesDataValue"
        case .dice: "[Int]"
        case .point: "GesPoint"
        case .vector: "GesVector"
        case .box: "GesBox"
        case .poly: "GesPoly"
        case .disc: "GesDisc"
        case .schema: (value.model.space ?? "") + value.model.schema
        case .union, .nothing, .flags: nested(value)
        case .handle: (value.model.space ?? "") + GesModelPlanner.handleName(value.model.handle)
        case .handleMap: "[\(plain(value.key!)): \(type(value.element!))]"
        case .temporal: GesTemporalPlan.typeName(value.model.temporal)
        case .failure: value.hasDetails ? "GesModelFailure<\(type(value.alternatives[0])), \(plain(value.alternatives[1]))>" : type(value.alternatives[0])
        }
    }

    // A nested type, or a named tag set or union, in the namespace of another generation that declares it.
    private static func nested(_ value: GesModelPlanValue) -> String {
        (!value.tagSet.isEmpty ? value.model.space ?? "" : value.inUnion ? (value.space ?? "") + value.holder : value.ownerSpace ?? "") + value.nested
    }

    // A nested type as code outside its record names it: through its record, or beside the records.
    private static func nestedReference(_ value: GesModelPlanValue, _ owner: String) -> String {
        if !value.tagSet.isEmpty { return (value.model.space ?? "") + value.tagSet }
        return value.inUnion ? (value.space ?? "") + value.holder + value.nested : (value.ownerSpace ?? owner + ".") + value.nested
    }

    // A closed Tag's enum, nested in its record or, for a named tag set, declared once beside the records.
    private static func tagEnum(_ code: inout Code, _ name: String, _ tags: [String], _ access: String, _ summary: String) {
        code.line(summary)
        code.open("\(access)enum \(name): String, Hashable, Sendable, Codable, CaseIterable\(tagProtocol(tags.count)) {")
        for tag in tags {
            code.line("/// The tag `#\(tag)`.")
            code.line("case \(self.name(tag))")
        }
        ordinal(&code, tags.map { self.name($0) }, access, "tag")
        code.close()
    }

    // The protocol of the enums whose sets fit one word, as GesTagSet holds them.
    static func tagProtocol(_ count: Int) -> String { count <= 64 ? ", GesTag" : "" }

    // The place of a text-backed enum's case in declared order and the hash by it: the synthesized hash would take the text.
    // A switch over the cases compiles to their discriminator, and the narrowest integer is the cheapest to hash.
    static func ordinal(_ code: inout Code, _ cases: [String], _ access: String, _ noun: String) {
        code.blank()
        code.line("/// The \(noun)'s place in declared order, from 0. It changes when the schema's declaration is reordered, so never store it.")
        code.open("\(access)var ordinal: \(GesSwiftEmitter.underlying(cases.count)) {")
        code.line("switch self {")
        for (index, name) in cases.enumerated() { code.line("case .\(name): return \(index)") }
        code.line("}")
        code.close()
        code.blank()
        code.line("/// Hashes the place in declared order instead of the text.")
        code.open("\(access)func hash(into hasher: inout Hasher) {")
        code.line("hasher.combine(ordinal)")
        code.close()
    }

    // The nested types of a value, in its record; those of a named union, beside the records in the unit of that union.
    static func declarations(_ code: inout Code, _ value: GesModelPlanValue, _ access: String, union: String? = nil) throws(GesGeneratorError) {
        if value.inUnion && (union == nil || (!value.union.isEmpty && value.union != union)) { return }
        let top = !value.union.isEmpty && value.union == union
        if value.closedTag {
            if !value.tagSet.isEmpty { return }
            code.blank()
            tagEnum(&code, value.nested, value.model.tags, access, "/// The tags, in declared order; the raw value is the tag's name.")
        } else if value.kind == .flags {
            try GesSwiftEmitter.flagsDeclaration(&code, value.nested, value.model.tags, access)
        } else if value.kind == .union {
            try GesSchemaPlanner.unique(value.nested, value.alternatives.map { (GesSchemaPlanner.camel($0.label), "the alternative " + $0.label) })
            if !top { code.blank() }
            code.line(top ? "/// The union `:\(value.union)`: its alternatives in declared order." : "/// The alternatives, in declared order.")
            code.open("\(access)enum \(value.nested): Hashable, Sendable, Codable {")
            for alternative in value.alternatives {
                code.line("/// The alternative `:\(alternative.label)`.")
                code.line("case \(member(alternative.label))(\(type(alternative)))")
            }
            if top {
                for alternative in value.alternatives { try declarations(&code, alternative, access, union: union) }
            }
            code.close()
            if !top {
                for alternative in value.alternatives { try declarations(&code, alternative, access, union: union) }
            }
        } else if value.kind == .failure {
            try declarations(&code, value.alternatives[0], access, union: union)
        } else if let element = value.element {
            try declarations(&code, element, access, union: union)
        }
    }

    private static func unit(_ unit: String) -> String { "." + unit }

    static func literal(_ text: String) -> String { GesSchemaPlanner.literal(text, swift: true) }

    // Converts a native value to a GES value; a plain value holds nested records as Records rather than as external values.
    // `helper` declares the conversions of the file's unions and Flags, `support` the conversions that both share. `stored` names
    // the Boolean that chooses a nested record's stored value, without computed fields, in a plain value; nil gives the full value.
    static func encode(
        _ value: GesModelPlanValue,
        _ owner: String,
        _ expression: String,
        _ helper: String,
        _ support: String,
        nullable: Bool = true,
        plain: Bool = false,
        stored: String? = nil
    ) -> String {
        if nullable && value.nullable { return "\(support).present(\(expression), { \(encode(value, owner, "$0", helper, support, nullable: false, plain: plain, stored: stored)) })" }
        switch value.kind {
        case .boolean: return ".boolean(\(expression))"
        case .number where value.model.type == "Percentage": return ".percentage(\(expression))"
        case .number where value.model.integer && GesModelPlanner.wideInteger(value): return ".integer(\(expression), unit: \(unit(value.model.unit)))"
        case .number where value.model.integer: return ".integer(Int64(\(expression)), unit: \(unit(value.model.unit)))"
        case .number: return ".float(\(expression), unit: \(unit(value.model.unit)))"
        case .text: return ".text(\(expression))"
        case .bytes: return ".bytes(\(expression))"
        case .tag where value.closedTag: return "\(support).tag(\(expression))"
        case .tag: return "\(support).tag(\(expression))"
        case .list: return ".list(\(expression).map { \(encode(value.element!, owner, "$0", helper, support, plain: plain, stored: stored)) })"
        case .dice: return "\(support).dice(\(expression))"
        case .values, .map, .dependent: return "\(expression).toValue()"
        case .typeValue: return ".type(\(expression))"
        case .handler: return ".handler(\(expression))"
        case .handlerSet: return "\(expression).toValue()"
        case .point, .vector, .box, .poly, .disc: return "\(expression).value(unit: \(unit(value.model.unit)))"
        // The values enum gives a nested record as its eager Record, not as a lazy one.
        case .schema where plain && stored != nil: return "\(helper).value(\(expression), stored: \(stored!))"
        case .schema: return plain ? "\(expression).toGesValue()" : "\(expression).externalValue()"
        case .union, .nothing, .flags: return plain && stored != nil && value.holdsSchema ? "\(helper).value(\(expression), stored: \(stored!))" : "\(helper).value(\(expression))"
        case .handle: return "\(expression).toValue(versioned: \(value.model.versioned ? "true" : "false"))"
        case .handleMap: return "\(support).handleMap(\(expression), { $0.toValue(versioned: false) }, { \(encode(value.element!, owner, "$0", helper, support, plain: plain, stored: stored)) })"
        case .temporal: return ".\(GesTemporalPlan.camel(value.model.temporal))(\(expression))"
        case .failure where value.hasDetails:
            let details = encode(value.alternatives[1], owner, expression + ".details", helper, support, plain: plain, stored: stored)
            return "\(support).failure(\(encode(value.alternatives[0], owner, expression + ".tag", helper, support)), \(details))"
        case .failure: return "\(support).failure(\(encode(value.alternatives[0], owner, expression, helper, support)))"
        }
    }

    // Converts a GES value to a native value, or nil when it does not convert.
    private static func decode(_ value: GesModelPlanValue, _ owner: String, _ expression: String, _ helper: String, _ support: String, nullable: Bool = true, plain: Bool = false) -> String {
        if nullable && value.nullable { return "\(support).optional\(value.takesFailure ? "OrFailure" : "")(\(expression), { \(decode(value, owner, "$0", helper, support, nullable: false, plain: plain)) })" }
        switch value.kind {
        case .boolean: return "\(support).boolean(\(expression))"
        case .number where value.model.type == "Percentage": return "\(support).percentage(\(expression))"
        case .number where value.model.integer: return "\(support).\(GesModelPlanner.wideInteger(value) ? "integer64" : "integer")(\(expression), \(unit(value.model.unit)))"
        case .number: return "\(support).number(\(expression), \(unit(value.model.unit)))"
        case .text: return "\(support).text(\(expression))"
        case .bytes: return "\(support).bytes(\(expression))"
        case .tag where value.closedTag:
            return "\(support).tag(\(expression)).flatMap(\(nestedReference(value, owner)).init(rawValue:))"
        case .tag: return "\(support).tag(\(expression))"
        case .list: return "\(support).list(\(expression), { \(decode(value.element!, owner, "$0", helper, support, plain: plain)) })"
        case .dice: return "\(support).dice(\(expression))"
        case .values: return "GesDataList(value: \(expression))"
        case .map: return "GesDataMap(value: \(expression))"
        case .typeValue: return "(\(expression)).typeReference"
        case .handler: return "(\(expression)).signatureValue"
        case .handlerSet: return "GesHandlerSet(value: \(expression))"
        case .dependent: return "GesDataValue(value: \(expression))"
        case .point: return "GesPoint(\(expression), unit: \(unit(value.model.unit)))"
        case .vector: return "GesVector(\(expression), unit: \(unit(value.model.unit)))"
        case .box: return "GesBox(\(expression), unit: \(unit(value.model.unit)))"
        case .poly: return "GesPoly(\(expression), unit: \(unit(value.model.unit)))"
        case .disc: return "GesDisc(\(expression), unit: \(unit(value.model.unit)))"
        case .schema: return plain ? "\(helper).decode\(value.model.schema)(\(expression))" : "\(value.model.space ?? "")\(value.model.schema)(externalValue: \(expression))"
        case .union, .nothing, .flags: return "\(helper).decode\(GesModelPlanner.conversionName(owner, value))(\(expression))"
        case .handle: return "\(Self.plain(value)).read(\(expression), versioned: \(value.model.versioned ? "true" : "false"))"
        case .handleMap:
            return "\(support).handleMap(\(expression), { \(decode(value.key!, owner, "$0", helper, support, plain: plain)) }, { \(decode(value.element!, owner, "$0", helper, support, plain: plain)) })"
        case .temporal: return "(\(expression)).\(GesTemporalPlan.camel(value.model.temporal))Value"
        case .failure:
            let parts = value.alternatives.map { "{ \(decode($0, owner, "$0", helper, support, plain: plain)) }" }
            return "\(support).failure(\(expression), \(parts.joined(separator: ", ")))"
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
        _ helper: String,
        _ support: String,
        _ depth: Int = 0,
        nullable: Bool = true
    ) -> String {
        let x = "x\(depth)"
        let p = "p\(depth)"
        if nullable && value.nullable {
            return "try readOptional(\(expression), \(path)) { (\(x): GesValue, \(p): String) throws(GesWireError) in \(read(value, owner, x, p, helper, support, depth + 1, nullable: false)) }"
        }
        if value.kind == .schema { return "try read\(value.model.schema)(\(expression), \(path))" }
        let element =
            descends(value.element!)
            ? read(value.element!, owner, x, p, helper, support, depth + 1)
            : "try require(\(decode(value.element!, owner, x, helper, support, plain: true)), \(x), \(p))"
        return "try readList(\(expression), \(path)) { (\(x): GesValue, \(p): String) throws(GesWireError) in \(element) }"
    }

    private static func definition(_ name: String, _ value: GesModelPlanValue) -> String {
        let declared = GesModelPlanner.declared(value)
        guard let kind = declared.kind else { return "try! .init(name: \(literal(name)), typeName: \(literal(declared.typeName!)))" }
        let kindName = GesSchemaPlanner.camel(kind)
        return declared.unit == "none"
            ? "try! .init(name: \(literal(name)), kind: .\(kindName))" : "try! .init(name: \(literal(name)), kind: .\(kindName), unit: \(unit(declared.unit)))"
    }

    // The test for a value that is absent: a plain nothing, since a failure says why there is none (specs/Schemas.md#failures).
    static func absent(_ value: String, _ failures: Bool) -> String { value + ".isNothing" + (failures ? " && !\(value).isFailure" : "") }

    // The unions of a type, including those in lists and alternatives, for their conversion functions.
    private static func unions(_ value: GesModelPlanValue, _ found: inout [GesModelPlanValue]) {
        if value.kind == .union || value.kind == .flags { found.append(value) }
        if let element = value.element { unions(element, &found) }
        for alternative in value.alternatives { unions(alternative, &found) }
    }

    // The catalog and constructor registry of the models, with an external value and a constructor per type.
    private static func bindings(_ code: inout Code, _ layout: GesModelLayout, _ access: String, _ support: String, _ computed: GesComputedEmitter) {
        let ordered = GesModelPlanner.dependencyOrder(layout)
        code.blank()
        code.line("/// The model types for scripts as external types: pass one instance to the compiler as its catalog and to the host as")
        code.line("/// its external-type registry. Each type has its fields and one constructor that takes every field by name; a value that")
        code.line("/// does not convert, such as another unit or kind, constructs `nothing`. Types and constructors that this set does not")
        code.line("/// declare resolve through the next catalog and registry.")
        code.open("\(access)final class GesTypes: GesExternalTypeCatalog, GesExternalTypeRegistry {")
        code.line("/// The declarations of the generated types, each after the types it holds, then those of the next catalog.")
        code.line("\(access)let types: [GesExternalTypeDefinition]")
        code.line("private let nextCatalog: (any GesExternalTypeCatalog)?")
        code.line("private let nextRegistry: (any GesExternalTypeRegistry)?")
        code.line("nonisolated(unsafe) private static let own: [GesExternalTypeDefinition] = [\(ordered.map { $0.name + "__Value.definition" }.joined(separator: ", "))]")
        code.blank()
        code.line("/// Creates the set in front of another catalog and registry.")
        code.line("/// - Throws: `GesApiError.invalidArgument` when the next catalog already declares a type of this set.")
        code.open("\(access)init(nextCatalog: (any GesExternalTypeCatalog)? = nil, nextRegistry: (any GesExternalTypeRegistry)? = nil) throws {")
        code.line("let others = nextCatalog?.types ?? []")
        code.open("if let clash = others.first(where: { other in Self.own.contains { $0.name == other.name } }) {")
        code.line("throw GesApiError.invalidArgument(\"The type :\\(clash.name) is already declared.\")")
        code.close()
        code.line("types = Self.own + others")
        code.line("self.nextCatalog = nextCatalog")
        code.line("self.nextRegistry = nextRegistry")
        code.close()
        code.blank()
        code.line("/// Resolves a generated type, or asks the next catalog.")
        code.open("\(access)func resolve(_ typeName: String) throws -> GesExternalTypeDefinition? {")
        code.line("if let own = Self.own.first(where: { $0.name == typeName }) { return own }")
        code.line("return try nextCatalog?.resolve(typeName)")
        code.close()
        code.blank()
        code.line("/// Resolves the constructor of a generated type, or asks the next registry.")
        code.open("\(access)func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)? {")
        code.line("switch reference.signatureID {")
        for type in ordered { code.line("case \(type.name)__Value.definition.constructors[0].signatureID: return \(type.name)__Constructor()") }
        code.line("default: return try nextRegistry?.resolve(reference)")
        code.line("}")
        code.close()
        var emitted: Set<String> = []
        for type in ordered {
            let fields = GesModelPlanner.fields(type)
            let names = fields.map { literal($0.field.name) }.joined(separator: ", ")
            code.blank()
            code.line("/// A `:\(type.name)` held by a script.")
            code.open("final class \(type.name)__Value: GesExternalValue {")
            code.line("nonisolated(unsafe) static let definition = try! GesExternalTypeDefinition(")
            code.line("    name: \(literal(type.declared)),")
            var definitions = fields.map { definition($0.field.name, $0.value) }
            for field in type.computed {
                let name = literal(field.name)
                switch field.kind {
                case .boolean: definitions.append("try! .init(name: \(name), kind: .boolean)")
                case .percentage: definitions.append("try! .init(name: \(name), kind: .percentage)")
                case .quantity: definitions.append("try! .init(name: \(name), kind: .float, unit: .\(field.unit.rawValue))")
                case .vector, .point:
                    let kind = GesSchemaPlanner.camel(field.kind.rawValue)
                    definitions.append(
                        field.unit == .none ? "try! .init(name: \(name), kind: .\(kind))" : "try! .init(name: \(name), kind: .\(kind), unit: .\(field.unit.rawValue))"
                    )
                case .box, .disc, .poly: definitions.append("try! .init(name: \(name), typeName: \(literal(field.kind.rawValue)))")
                default: definitions.append("try! .init(name: \(name), kind: .float)")
                }
            }
            code.line("    fields: [\(definitions.joined(separator: ", "))\(definitions.isEmpty ? "" : ", ")try! .init(name: \"fields\", kind: .map)],")
            code.line("    constructors: [try! .init(typeName: \(literal(type.declared)), parameters: [try! .init(name: \"fields\", kind: .map)])]")
            code.line(")")
            code.line("static let names\(fields.isEmpty ? ": [String]" : "") = [\(names)]")
            if type.open {
                let declared = fields.map { literal($0.field.name) } + type.computed.map { literal($0.name) }
                code.line("static let declared: [String] = [\(declared.joined(separator: ", "))]")
            }
            code.line("let record: \(type.name)")
            code.blank()
            code.line("init(_ record: \(type.name)) { self.record = record }")
            code.blank()
            code.line("var definition: GesExternalTypeDefinition { Self.definition }")
            code.blank()
            code.open("func field(_ name: String) throws -> GesValue? {")
            code.line("switch name {")
            for field in fields { code.line("case \(literal(field.field.name)): \(encode(field.value, type.name, "record." + member(field.base), "GesTypes", support))") }
            for field in type.computed {
                let unit = field.kind == .quantity || field.isSpatial ? field.unit.rawValue : "none"
                code.line("case \(literal(field.name)): \(computed.helper).gesValue(\(computed.valueOf("record", type.name, field)), .\(unit))")
            }
            let heldFields = ".map(keys: Self.names, values: [\(fields.map { "try field(\(literal($0.field.name)))!" }.joined(separator: ", "))])"
            code.line("case \"fields\": \(type.open ? "\(support).withAdded(\(heldFields), Self.declared, record.addedFields)" : heldFields)")
            code.line("default: nil")
            code.line("}")
            code.close()
            code.close()
            code.blank()
            code.line("/// Constructs a `:\(type.name)` from a Map or Record of its fields; an absent optional field may be left out.")
            code.open("private struct \(type.name)__Constructor: GesExternalTypeConstructor {")
            defaults(&code, layout, fields, type.name + "Defaults", type.name, support)
            code.line("var definition: GesExternalTypeConstructorDefinition { \(type.name)__Value.definition.constructors[0] }")
            code.blank()
            code.open("func invoke(_ call: GesExternalTypeConstructorCall) throws {")
            code.open("guard")
            // An open schema takes fields that it does not declare as added ones.
            let known = type.open ? "let added = \(support).added(fields, \(type.name)__Value.declared)" : "\(support).known(fields, \(type.name)__Value.names)"
            code.line("let fields = call.arguments[0].asMap, \(known)\(fields.isEmpty ? "" : ",")")
            let checks = packedChecks(type, fields)
            for (index, field) in fields.enumerated() {
                code.line(
                    "let field\(index) = \(decode(field.value, type.name, inline(layout, fields, index, type.name, support, type.name + "Defaults"), "GesTypes", support))\(fits(checks, index, "field\(index)"))\(index == fields.count - 1 ? "" : ",")"
                )
            }
            code.dedent()
            code.open("else {")
            code.line("call.setNothing()")
            code.line("return")
            code.close()
            let given = fields.enumerated().map { "\(argument($0.element.base)): field\($0.offset)" } + (type.open ? ["addedFields: added"] : [])
            let created = "\(type.name)(\(given.joined(separator: ", ")))"
            let kept = GesModelPlanner.kept(fields)
            if kept.isEmpty {
                code.line("try call.setExternalValue(\(type.name)__Value(\(created)))")
            } else {
                code.line("var record = \(created)")
                for index in kept { code.line("record.\(member(fields[index].base)) = field\(index)") }
                code.line("try call.setExternalValue(\(type.name)__Value(record))")
            }
            code.close()
            code.close()
            conversions(&code, type.name, fields, helper: "GesTypes", support: support, plain: false, emitted: &emitted)
        }
        code.close()
    }

    // Prints a model root as the document that its init(document:) reads back (specs/Schemas.md#model-documents).
    private static func documentText(_ code: inout Code, _ type: GesModelType, _ access: String, _ set: String, given: String? = nil) {
        code.blank()
        code.line("/// Prints the record as GES document text with the header `:Schema(:\(type.declared))`, which `init(document:)` reads back to an")
        code.line("/// equal record: its stored fields in declared order, in the recommended layout of a checked document. Printing does no file I/O.")
        if given == nil {
            code.line("/// - Parameter format: The layout options.")
        } else {
            code.line("/// - Parameters:")
            code.line("///   - format: The layout options.")
            code.line("///   - schemas: The schema set to print with, such as one that `GesSchemaSet(extending:sources:)` builds to add fields; the schema")
            code.line("///     sources of this file when nil.")
        }
        code.line("/// - Returns: LF-terminated document text with the schema header first.")
        code.line("/// - Throws: `GesSchemaError` when the embedded schema sources no longer parse.")
        if given != nil {
            code.line("///   `GesApiError.invalidArgument` when `schemas` declares the schema differently than this file, or the set it prints with does")
            code.line("///   not declare a field of `addedFields`.")
        }
        code.open("\(access)func document(format: GesDocumentFormat = .init()\(given == nil ? "" : ", schemas: GesSchemaSet? = nil")) throws -> String {")
        let used = given.map { "schemas.map { try \($0).check($0, \(literal(type.lookup)), Self.schemaHash) } ?? \(set)" } ?? set
        code.line("try GesSchemaDocument.text(toStoredValue(), schemas: \(used), format: format)")
        code.close()
    }

    // The record as an internal store keeps it and a resolver answers it (specs/HostRuntime.md#handles).
    private static func storedValue(_ code: inout Code, _ values: String, _ access: String) {
        code.line("/// The record as a plain GES Record of only its stored fields, at every depth, as an internal store keeps it: the value")
        code.line("/// a resolver answers, a writable source commits or a store puts. The host computes the computed fields.")
        code.line("\(access)func toStoredValue() -> GesValue { \(values).value(self, stored: true) }")
    }

    // The conversions of the unions and Flags of a type, including those in lists and alternatives; those of a named union
    // once for all types.
    private static func conversions(
        _ code: inout Code,
        _ owner: String,
        _ fields: [GesModelPlanField],
        helper: String,
        support: String,
        plain: Bool,
        emitted: inout Set<String>
    ) {
        var found: [GesModelPlanValue] = []
        for field in fields { unions(field.value, &found) }
        for union in found {
            let conversion = GesModelPlanner.conversionName(owner, union)
            if union.inUnion && !emitted.insert(conversion).inserted { continue }
            let name = nestedReference(union, owner)
            code.blank()
            if union.kind == .flags {
                let names = "\(conversion)__Names"
                code.line("static let \(names) = [\(union.model.tags.map(literal).joined(separator: ", "))]")
                code.blank()
                code.line("static func value(_ value: \(name)) -> GesValue { \(support).flags(\(names), value.rawValue) }")
                code.blank()
                code.line("static func decode\(conversion)(_ value: GesValue) -> \(name)? { \(support).flags(value, \(names)).map(\(name).init(rawValue:)) }")
                continue
            }
            // A plain union that holds a record gives its stored value when `stored` is true.
            let stored = plain && union.holdsSchema
            code.line("static func value(_ value: \(name)\(stored ? ", stored: Bool = false" : "")) -> GesValue {")
            code.line("    switch value {")
            for alternative in union.alternatives {
                code.line("    case .\(member(alternative.label))(let alternative): \(encode(alternative, owner, "alternative", helper, support, plain: plain, stored: stored ? "stored" : nil))")
            }
            code.line("    }")
            code.line("}")
            code.blank()
            code.open("static func decode\(conversion)(_ value: GesValue) -> \(name)? {")
            // A Map that names no schema fits an open one with any fields, so another alternative that holds exactly its fields comes
            // before an open one that would take some of them as added fields.
            let several = plain && union.alternatives.count > 1

            func opens(_ alternative: GesModelPlanValue) -> Bool { several && alternative.kind == .schema && alternative.model.open }

            for alternative in union.alternatives {
                let guarded = opens(alternative) ? "declares(value, \(alternative.model.schema)__Fields), " : ""
                code.line("if \(guarded)let alternative = \(decode(alternative, owner, "value", helper, support, plain: plain)) { return .\(member(alternative.label))(alternative) }")
            }
            for alternative in union.alternatives where opens(alternative) {
                code.line("if let alternative = \(decode(alternative, owner, "value", helper, support, plain: plain)) { return .\(member(alternative.label))(alternative) }")
            }
            code.line("return nil")
            code.close()
        }
    }

    // The call that gives the fields of a Record of the schema or of a Map of its fields, for an open schema of any fields.
    private static func recordFields(_ type: GesModelType, _ names: String) -> String {
        type.open ? "openFields(value, \(literal(type.declared)))" : "recordFields(value, \(literal(type.declared)), \(names))"
    }

    // The plain values of the models: a Record of each schema with its fields in declared order, as the value path decodes the
    // bytes of a record, so that wire records read them and give them back.
    private static func valueConversions(_ code: inout Code, _ layout: GesModelLayout, _ name: String, _ support: String, _ computed: GesComputedEmitter) {
        code.blank()
        code.line("/// The plain GES values of the models of this file, as `GesSchemaValues` reads and writes them.")
        code.open("enum \(name) {")
        var emitted: Set<String> = []
        let lazy = GesModelPlanner.lazyRecords(layout)
        let failures = GesModelPlanner.usesFailures(layout)
        for (typeIndex, type) in layout.types.enumerated() {
            let fields = GesModelPlanner.fields(type)
            let names = type.name + "__Fields"
            let source: String? = lazy.contains(type.name) ? type.name + "__Source" : nil
            let typeLiteral = literal(type.declared)
            // The type in the namespace of another generation that declares it.
            let reference = (type.space ?? "") + type.name
            var argumentList = fields.enumerated().map { "\(argument($0.element.base)): field\($0.offset)" }
            if typeIndex > 0 { code.blank() }
            // A set without parameters reads no Record; a message without arguments needs the element type of its empty list.
            if type.kind != .messages || !fields.isEmpty {
                code.line("static let \(names)\(fields.isEmpty ? ": [String]" : "") = [\(fields.map { literal($0.field.name) }.joined(separator: ", "))]")
                code.blank()
            }
            defaults(&code, layout, fields, type.name + "Defaults", type.name, support)
            // A value also carries the computed fields, as decoding the record's bytes gives them; reading ignores them.
            var keys = names
            if !type.computed.isEmpty {
                keys = type.name + "__Keys"
                code.line("static let \(keys) = \(names) + [\(type.computed.map { literal($0.name) }.joined(separator: ", "))]")
                code.blank()
            }
            let checks = packedChecks(type, fields)
            let schema = type.kind == .schema
            // A set reads its parameters with the message it carries, which its initializer takes last; a set without
            // parameters needs no Record of them.
            let set = type.kind == .messages
            if set { argumentList.append("message") }
            if type.open { argumentList.append("addedFields: added") }
            let arguments = argumentList.joined(separator: ", ")
            if schema && type.shared {
                // A used part writes itself, with the other generation's helpers for its computed fields.
                code.open("static func value(_ record: \(reference), stored: Bool) -> GesValue {")
                code.line("stored ? record.toStoredValue() : record.toGesValue()")
                code.close()
                code.blank()
            } else if schema {
                // A stored value leaves out the computed fields at every depth, as a store keeps the record. The values stand in
                // canonical order, so that the runtime takes the keys without sorting them.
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
                    code.line("static let \(plainKeys) = [\(plain.map { literal(plainNames[$0]) }.joined(separator: ", "))]")
                    code.blank()
                }
                var fullKeys = plainKeys
                if !type.computed.isEmpty && GesModelPlanner.declared(full) {
                    fullKeys = keys
                } else if !type.computed.isEmpty {
                    fullKeys = type.name + "__CanonicalKeys"
                    code.line("static let \(fullKeys) = [\(full.map { literal(fullNames[$0]) }.joined(separator: ", "))]")
                    code.blank()
                }
                let plainAbsent = GesModelPlanner.positioned(absentable, plainAt)
                let fullAbsent = GesModelPlanner.positioned(absentable, fullAt)
                var fullAbsentName = type.name + "__Absentable"
                if !absentable.isEmpty {
                    code.line("static let \(type.name)__Absentable = [\(plainAbsent.map(String.init).joined(separator: ", "))]")
                    code.blank()
                    if !type.computed.isEmpty && fullAbsent != plainAbsent {
                        fullAbsentName = type.name + "__KeyAbsentable"
                        code.line("static let \(fullAbsentName) = [\(fullAbsent.map(String.init).joined(separator: ", "))]")
                        code.blank()
                    }
                }

                // An open schema's value also holds the added fields.
                let (opening, closing) = type.open ? ("\(support).withAdded(", ", \(keys), record.addedFields)") : ("", "")

                func record(_ keyList: String, _ absent: String) -> String {
                    opening + (absentable.isEmpty ? ".record(typeName: \(typeLiteral), keys: \(keyList), values: values)" : "present(\(typeLiteral), \(keyList), values, \(absent))") + closing
                }

                code.open("static func value(_ record: \(reference), stored: Bool) -> GesValue {")
                if type.computed.isEmpty {
                    code.line(opening + (absentable.isEmpty ? ".record(typeName: \(typeLiteral), keys: \(plainKeys), values: [" : "present(\(typeLiteral), \(plainKeys), ["))
                    for index in plain { code.line("    " + encode(fields[index].value, type.name, "record." + member(fields[index].base), name, support, plain: true, stored: "stored") + ",") }
                    code.line((absentable.isEmpty ? "])" : "], \(type.name)__Absentable)") + closing)
                } else {
                    // One array of the exact size, without a second one for the computed fields, each value at its canonical place.
                    code.line("var values = [GesValue](repeating: .nothing, count: stored ? \(fields.count) : \(fields.count + type.computed.count))")
                    for (position, index) in plain.enumerated() {
                        let target = fullAt[index] == position ? "\(position)" : "stored ? \(position) : \(fullAt[index])"
                        code.line("values[\(target)] = " + encode(fields[index].value, type.name, "record." + member(fields[index].base), name, support, plain: true, stored: "stored"))
                    }
                    code.line("if stored { return \(record(plainKeys, type.name + "__Absentable")) }")
                    for (index, field) in type.computed.enumerated() {
                        code.line("values[\(fullAt[fields.count + index])] = \(computed.helper).gesValue(\(computed.valueOf("record", type.name, field)), .\(field.kind == .quantity || field.isSpatial ? field.unit.rawValue : "none"))")
                    }
                    code.line("return \(record(fullKeys, fullAbsentName))")
                }
                code.close()
                code.blank()
                if let source { lazyValue(&code, type, reference, source) }
            }
            if let source { sourceType(&code, layout, type, fields, reference, source, keys, name, support, computed, lazy) }
            if !set || !fields.isEmpty {
                code.open("static func read\(type.name)(_ value: GesValue, _ path: String\(set ? ", _ message: \(type.name).Case" : "")) throws(GesWireError) -> \(reference) {")
                if let source { code.line("if let source = value.recordSource as? \(source) { return source.record }") }
                if fields.isEmpty && !type.open {
                    code.line("guard recordFields(value, \(typeLiteral), \(names)) != nil else { throw failure(value, path) }")
                    code.line("return \(reference)()")
                } else {
                    code.line("guard let fields = \(recordFields(type, names)) else { throw failure(value, path) }")
                    for index in GesModelPlanner.readOrder(fields) {
                        let field = fields[index]
                        let fieldLiteral = literal(field.field.name)
                        let held = "value\(index)"
                        let missing = field.value.nullable ? "fields.get(\(fieldLiteral)) ?? .nothing" : "try required(fields, \(fieldLiteral), path)"
                        code.line("let \(held) = \(self.held(layout, fields, index, type.name, support, type.name + "Defaults", { "value\($0)" }, missing))")
                        if descends(field.value) {
                            code.line("let field\(index) = \(read(field.value, type.name, held, "fieldPath(path, \(fieldLiteral))", name, support))")
                        } else {
                            code.line("guard let field\(index) = \(decode(field.value, type.name, held, name, support, plain: true)) else { throw failure(\(held), fieldPath(path, \(fieldLiteral))) }")
                            // A value of the field's type outside its range is the value path's error, not a value of another type.
                            if let check = checks[index] {
                                code.line("guard \(check)(field\(index)) else { throw GesWireError(code: GesWireError.outOfRange, path: fieldPath(path, \(fieldLiteral))) }")
                            }
                        }
                    }
                    if type.open {
                        code.line(
                            "guard let added = \(support).added(fields, \(keys)) else { throw GesWireError(code: GesWireError.typeMismatch, path: fieldPath(path, \(support).refused(fields, \(keys)))) }"
                        )
                    }
                    construct(&code, reference, arguments, fields)
                }
                code.close()
            }
            if type.kind == .message { messageValues(&code, layout, type, fields, name, support, lazy) }
            if set { setValues(&code, layout, type, fields, name, support, lazy) }
            if schema {
                code.blank()
                code.open("static func decode\(type.name)(_ value: GesValue) -> \(reference)? {")
                if let source { code.line("if let source = value.recordSource as? \(source) { return source.record }") }
                if fields.isEmpty && !type.open {
                    code.line("guard recordFields(value, \(typeLiteral), \(names)) != nil else { return nil }")
                } else {
                    code.open("guard")
                    code.line("let fields = \(recordFields(type, names)),")
                    for (index, field) in fields.enumerated() {
                        code.line(
                            "let field\(index) = \(decode(field.value, type.name, inline(layout, fields, index, type.name, support, type.name + "Defaults"), name, support, plain: true))\(fits(checks, index, "field\(index)"))\(index == fields.count - 1 && !type.open ? "" : ",")"
                        )
                    }
                    if type.open { code.line("let added = \(support).added(fields, \(keys))") }
                    code.dedent()
                    code.line("else { return nil }")
                }
                construct(&code, reference, arguments, fields)
                code.close()
            }
            for conversion in type.conversions {
                let paths = conversion.paths.map { path in "[" + path.map { literal($0) }.joined(separator: ", ") + "]" }
                code.blank()
                code.line("static let \(type.name)__From__\(conversion.source)__Paths = [\(paths.joined(separator: ", "))]")
                code.blank()
                code.open("static func \(type.name)__From__\(conversion.source)(_ source: \(layout.type(conversion.source).space ?? "")\(conversion.source)) -> \(reference) {")
                code.line("// The source holds valid values, so its fields read back.")
                code.line("try! read\(type.name)(select(value(source, stored: false), \(typeLiteral), \(names), \(type.name)__From__\(conversion.source)__Paths), \"\")")
                code.close()
            }
            conversions(&code, type.name, fields, helper: name, support: support, plain: true, emitted: &emitted)
        }
        if layout.types.contains(where: { !$0.conversions.isEmpty }) {
            code.blank()
            code.line("// The taken fields of a projection's source along their paths; a path through an absent Record gives nothing.")
            code.open("static func select(_ source: GesValue, _ name: String, _ names: [String], _ paths: [[String]]) -> GesValue {")
            code.open("let values = paths.map { path -> GesValue in")
            code.line("var current = source")
            code.line("for segment in path { current = current.asMap?.get(segment) ?? .nothing }")
            code.line("return current")
            code.close()
            code.line("return .record(typeName: name, keys: names, values: values)")
            code.close()
        }
        if layout.types.contains(where: { $0.kind != .schema }) { messageHelpers(&code, layout.types.contains { !$0.tags.isEmpty }) }
        if layout.types.contains(where: { !GesModelPlanner.absentable($0, GesModelPlanner.fields($0)).isEmpty }) {
            code.blank()
            code.line("// A Record without its absent optional fields, as the host keeps a state; the values themselves when none is absent.")
            code.open("static func present(_ name: String, _ names: [String], _ values: [GesValue], _ absentable: [Int]) -> GesValue {")
            code.line("var absent = 0")
            code.line("for index in absentable where \(absent("values[index]", failures)) { absent += 1 }")
            code.line("if absent == 0 { return .record(typeName: name, keys: names, values: values) }")
            code.line("var keys: [String] = []")
            code.line("var kept: [GesValue] = []")
            code.line("keys.reserveCapacity(values.count - absent)")
            code.line("kept.reserveCapacity(values.count - absent)")
            code.line("var next = 0")
            code.open("for index in values.indices {")
            code.open("if next < absentable.count, absentable[next] == index {")
            code.line("next += 1")
            code.line("if \(absent("values[index]", failures)) { continue }")
            code.close()
            code.line("keys.append(names[index])")
            code.line("kept.append(values[index])")
            code.close()
            code.line("return .record(typeName: name, keys: keys, values: kept)")
            code.close()
        }
        code.blank()
        code.line("// The fields of a Record of the schema, or of a Map whose keys are all fields of it.")
        code.open("static func recordFields(_ value: GesValue, _ name: String, _ names: [String]) -> GesValueMap? {")
        code.line("guard let fields = value.asMap else { return nil }")
        code.line("if let type = value.customTypeName { return type == name ? fields : nil }")
        code.line("return \(support).known(fields, names) ? fields : nil")
        code.close()
        code.blank()
        if layout.types.contains(where: \.open) {
            code.line("// The fields of a Record of an open schema, or of any Map: a field that the schema does not declare is an added one.")
            code.open("static func openFields(_ value: GesValue, _ name: String) -> GesValueMap? {")
            code.line("if let type = value.customTypeName, type != name { return nil }")
            code.line("return value.asMap")
            code.close()
            code.blank()
            code.line("// Whether a value names its schema or is a Map whose keys are all declared, which a union tries before added fields.")
            code.open("static func declares(_ value: GesValue, _ names: [String]) -> Bool {")
            code.line("value.customTypeName != nil || value.asMap.map { \(support).known($0, names) } == true")
            code.close()
            code.blank()
        }
        code.line("static func fieldPath(_ path: String, _ field: String) -> String { path.isEmpty ? field : path + \".\" + field }")
        code.blank()
        code.line("// A value that does not convert: nothing where a value is required, or a value of another type.")
        code.open("static func failure(_ value: GesValue, _ path: String) -> GesWireError {")
        code.line("GesWireError(code: \(absent("value", failures)) ? GesWireError.nothingValue : GesWireError.typeMismatch, path: path)")
        code.close()
        code.blank()
        code.open("static func required(_ fields: GesValueMap, _ name: String, _ path: String) throws(GesWireError) -> GesValue {")
        code.line("guard let value = fields.get(name) else { throw GesWireError(code: GesWireError.missingField, path: fieldPath(path, name)) }")
        code.line("return value")
        code.close()
        code.blank()
        code.open("static func require<T>(_ converted: T?, _ value: GesValue, _ path: String) throws(GesWireError) -> T {")
        code.line("guard let converted else { throw failure(value, path) }")
        code.line("return converted")
        code.close()
        code.blank()
        code.line("// The elements of a List, each read at the list's path with `[]`.")
        code.open("static func readList<T>(_ value: GesValue, _ path: String, _ element: (GesValue, String) throws(GesWireError) -> T) throws(GesWireError) -> [T] {")
        code.line("guard let items = value.listValue else { throw failure(value, path) }")
        code.line("let item = path + \"[]\"")
        code.line("var result: [T] = []")
        code.line("result.reserveCapacity(items.count)")
        code.line("for value in items { result.append(try element(value, item)) }")
        code.line("return result")
        code.close()
        code.blank()
        code.open("static func readOptional<T>(_ value: GesValue, _ path: String, _ read: (GesValue, String) throws(GesWireError) -> T) throws(GesWireError) -> T? {")
        code.line("value.isNothing ? nil : try read(value, path)")
        code.close()
        code.close()
    }

    // The conversions that the script bindings and the plain values share, named after the header so that two generated
    // files can share a module.
    private static func supportType(_ code: inout Code, _ name: String, open: Bool, _ handleMaps: Bool, failures: Bool, _ closedTags: [(owner: String, value: GesModelPlanValue)]) {
        code.blank()
        code.line("/// The GES value conversions of the models of this file.")
        code.open("enum \(name) {")
        helpers(&code)
        if open { openHelpers(&code) }
        if handleMaps { handleHelpers(&code) }
        if failures { failureHelpers(&code) }
        tagTables(&code, closedTags)
        code.close()
    }

    // The added fields of open schemas: taking them from a value, and putting them back after the declared ones.
    private static func openHelpers(_ code: inout Code) {
        code.blank()
        code.line("// The fields that an open schema does not declare, without those that hold nothing; nil when one holds no data.")
        code.open("static func added(_ fields: GesValueMap, _ declared: [String]) -> GesDataMap? {")
        code.line("var keys: [String] = []")
        code.line("var values: [GesValue] = []")
        code.open("for index in 0..<fields.length where !declared.contains(fields.key(at: index)) && !fields.value(at: index).isNothing {")
        code.line("keys.append(fields.key(at: index))")
        code.line("values.append(fields.value(at: index))")
        code.close()
        code.line("return keys.isEmpty ? .empty : GesDataMap(value: .map(keys: keys, values: values))")
        code.close()
        code.blank()
        code.line("// The first field that `added` refuses, for the path of its error.")
        code.open("static func refused(_ fields: GesValueMap, _ declared: [String]) -> String {")
        code.open("for index in 0..<fields.length where !declared.contains(fields.key(at: index)) && !fields.value(at: index).isNothing && GesDataValue(value: fields.value(at: index)) == nil {")
        code.line("return fields.key(at: index)")
        code.close()
        code.line("return \"\"")
        code.close()
        code.blank()
        code.line("// A Record or Map with the fields that the schema of this file does not declare.")
        code.open("static func withAdded(_ value: GesValue, _ declared: [String], _ added: GesDataMap) -> GesValue {")
        code.line("guard added.length > 0, let fields = value.asMap else { return value }")
        code.line("var keys = (0..<fields.length).map { fields.key(at: $0) }")
        code.line("var values = (0..<fields.length).map { fields.value(at: $0) }")
        code.open("for index in 0..<added.length {")
        code.line("let key = added.key(at: index)")
        code.line("Swift.precondition(!declared.contains(key), \"The added field \\(key) takes the name of a field that the schema declares.\")")
        code.line("keys.append(key)")
        code.line("values.append(added.value(at: index))")
        code.close()
        code.line("return value.customTypeName.map { .record(typeName: $0, keys: keys, values: values) } ?? .map(keys: keys, values: values)")
        code.close()
    }

    // The conversions of a failure from its tag and its details, and of an optional value that may be one: only a plain nothing
    // is an absent value there.
    private static func failureHelpers(_ code: inout Code) {
        code.blank()
        code.open("static func failure(_ tag: GesValue, _ details: GesValue = .nothing) -> GesValue {")
        code.line("tag.isNothing ? .nothing : (try? .failure(tag.asText, details: details)) ?? .nothing")
        code.close()
        code.blank()
        code.open("static func failure<Tag>(_ value: GesValue, _ tag: (GesValue) -> Tag?) -> Tag? {")
        code.line("guard value.failureDetails.isNothing else { return nil }")
        code.line("return value.failureTag.flatMap { try? GesValue.tag($0) }.flatMap(tag)")
        code.close()
        code.blank()
        code.open("static func failure<Tag, Details>(_ value: GesValue, _ tag: (GesValue) -> Tag?, _ details: (GesValue) -> Details??) -> GesModelFailure<Tag, Details>? {")
        code.line("guard let reason = value.failureTag.flatMap({ try? GesValue.tag($0) }).flatMap(tag), let described = details(value.failureDetails) else { return nil }")
        code.line("return GesModelFailure(reason, details: described)")
        code.close()
        code.blank()
        code.open("static func optionalOrFailure<T>(_ value: GesValue, _ decode: (GesValue) -> T?) -> T?? {")
        code.line("value.isNothing && !value.isFailure ? .some(nil) : decode(value).map { .some($0) }")
        code.close()
    }

    // One checked Tag value per case of each closed Tag, made once, so that converting a case checks no name.
    private static func tagTables(_ code: inout Code, _ closedTags: [(owner: String, value: GesModelPlanValue)]) {
        for (owner, value) in closedTags {
            let table = GesModelPlanner.conversionName(owner, value) + "Tags"
            let tags = value.model.tags
            code.blank()
            code.line("nonisolated(unsafe) static let \(table): [GesValue] = [\(tags.map { "try! GesValue.tag(\(literal($0)))" }.joined(separator: ", "))]")
            code.blank()
            code.open("static func tag(_ value: \(nestedReference(value, owner))) -> GesValue {")
            code.line("switch value {")
            for (index, tag) in tags.enumerated() { code.line("case .\(name(tag)): \(table)[\(index)]") }
            code.line("}")
            code.close()
        }
    }

    private static func helpers(_ code: inout Code) {
        code.line("static func known(_ fields: GesValueMap, _ names: [String]) -> Bool { (0..<fields.length).allSatisfy { names.contains(fields.key(at: $0)) } }")
        code.blank()
        code.line("static func present<T>(_ value: T?, _ encode: (T) -> GesValue) -> GesValue { value.map(encode) ?? .nothing }")
        code.blank()
        code.line("static func optional<T>(_ value: GesValue, _ decode: (GesValue) -> T?) -> T?? { value.isNothing ? .some(nil) : decode(value).map { .some($0) } }")
        code.blank()
        code.open("static func flags(_ names: [String], _ mask: UInt64) -> GesValue {")
        code.line("let keys = names.indices.filter { mask >> UInt64($0) & 1 != 0 }.map { names[$0] }")
        code.line("return .map(keys: keys, values: keys.map { _ in .boolean(true) })")
        code.close()
        code.blank()
        code.open("static func flags(_ value: GesValue, _ names: [String]) -> UInt64? {")
        code.line("guard value.valueKind == .map, let fields = value.asMap else { return nil }")
        code.line("var mask: UInt64 = 0")
        code.open("for index in 0..<fields.length {")
        code.line("let set = fields.value(at: index)")
        code.line("guard let member = names.firstIndex(of: fields.key(at: index)), set.valueKind == .boolean else { return nil }")
        code.line("if set.asBoolean { mask |= 1 << UInt64(member) }")
        code.close()
        code.line("return mask")
        code.close()
        code.blank()
        code.line("static func tag(_ name: String) -> GesValue { (try? GesValue.tag(name)) ?? .nothing }")
        code.blank()
        code.line("static func tag(_ value: GesValue) -> String? { value.valueKind == .tag || value.valueKind == .text ? value.textValue : nil }")
        code.blank()
        code.line("static func text(_ value: GesValue) -> String? { value.valueKind == .text ? value.textValue : nil }")
        code.blank()
        code.line("static func bytes(_ value: GesValue) -> [UInt8]? { value.bytesValue }")
        code.blank()
        code.line("static func boolean(_ value: GesValue) -> Bool? { value.valueKind == .boolean ? value.asBoolean : nil }")
        code.blank()
        code.line("static func percentage(_ value: GesValue) -> Double? { value.valueKind == .percentage ? value.floatValue : nil }")
        code.blank()
        code.open("static func number(_ value: GesValue, _ unit: GesQuantityUnit) -> Double? {")
        code.line("guard value.unit == unit else { return nil }")
        code.line("if let integer = value.integerValue { return Double(exactly: integer) }")
        code.line("return value.valueKind == .float ? value.floatValue : nil")
        code.close()
        code.blank()
        code.open("static func integer(_ value: GesValue, _ unit: GesQuantityUnit) -> Int? {")
        code.line("guard value.unit == unit else { return nil }")
        code.line("if let integer = value.integerValue { return Int(exactly: integer) }")
        code.line("return value.valueKind == .float ? value.floatValue.flatMap { Int(exactly: $0) } : nil")
        code.close()
        code.blank()
        code.open("static func integer64(_ value: GesValue, _ unit: GesQuantityUnit) -> Int64? {")
        code.line("guard value.unit == unit else { return nil }")
        code.line("if let integer = value.integerValue { return integer }")
        code.line("return value.valueKind == .float ? value.floatValue.flatMap { Int64(exactly: $0) } : nil")
        code.close()
        code.blank()
        code.open("static func list<T>(_ value: GesValue, _ element: (GesValue) -> T?) -> [T]? {")
        code.line("guard let items = value.listValue else { return nil }")
        code.line("var result: [T] = []")
        code.line("result.reserveCapacity(items.count)")
        code.open("for item in items {")
        code.line("guard let decoded = element(item) else { return nil }")
        code.line("result.append(decoded)")
        code.close()
        code.line("return result")
        code.close()
        code.blank()
        code.line("static func dice(_ value: GesValue) -> [Int]? { value.diceRolls?.map { Int($0) } }")
        code.blank()
        code.line("static func dice(_ rolls: [Int]) -> GesValue { rolls.allSatisfy { $0 > 0 && $0 <= Int(Int32.max) } ? .dice(rolls.map { Int32($0) }) : .nothing }")
    }
}
