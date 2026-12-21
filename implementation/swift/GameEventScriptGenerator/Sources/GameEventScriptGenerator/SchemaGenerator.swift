// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime

/// Generates code and layouts from schemas at build time. Every type reached from the roots is bound once with the given
/// parameters, so a type that several roots share appears once. The generator belongs to build tools and is never part of
/// a game.
public enum GesSchemaGenerator {
    /// Writes the language-neutral layout of the roots as canonical JSON, the input of every code emitter. Every port writes
    /// identical text for identical schemas and parameters.
    /// - Parameters:
    ///   - set: The schemas.
    ///   - roots: The schemas, messages or message sets to generate, in the order the output names them.
    ///   - parameters: A value for every parameter the roots reach.
    /// - Returns: The JSON text, ending with a line break.
    /// - Throws: `GesGeneratorError` with `generate.usage` when no root is given, and `GesSchemaError` when a root is not
    ///   declared or cannot be bound, for example because a parameter has no value.
    public static func layout(_ set: GesSchemaSet, roots: [String], parameters: GesSchemaParameters) throws -> String {
        GesSchemaLayoutJson.write(try GesSchemaLayoutBuilder.build(set, roots: roots, parameters: parameters))
    }

    /// Generates code for the roots and every type they reach: a type per schema that writes and reads its records with the
    /// bytes, error codes and paths of `GesSchemaWriter` and `GesSchemaReader`. Every port writes identical text for
    /// identical schemas, parameters and options.
    /// - Parameters:
    ///   - set: The schemas.
    ///   - roots: The schemas to generate, in the order the header names them.
    ///   - parameters: A value for every parameter the roots reach; they become constants of the code.
    ///   - options: The language, namespace and visibility.
    /// - Returns: The source text, ending with a line break.
    /// - Throws: `GesSchemaError` when a root is not declared or cannot be bound, and `GesGeneratorError` when no root is
    ///   given, the namespace is invalid, two generated names collide, or a reached type cannot be generated yet.
    public static func generate(_ set: GesSchemaSet, roots: [String], parameters: GesSchemaParameters, options: GesSchemaGenerateOptions) throws -> String {
        if options.split != .none { throw GesGeneratorError(GesGeneratorError.usage, "Split code consists of several files; generateFiles returns them.") }
        return try GesCodeFiles.single(try wire(set, roots, parameters, options).document)
    }

    /// Generates the code of `generate` as several files: one per declaration or per schema source as `options.split`
    /// chooses, a shared file whose name begins with `_` for the namespace and the embedded schema sources, and last the
    /// manifest `.ges-generated.json`, which names the options, roots, parameters, hashes and files. Nested types stay in
    /// the file of their record. Every port writes identical files.
    /// - Parameters:
    ///   - set: The schemas.
    ///   - roots: The schemas to generate, in the order the manifest names them.
    ///   - parameters: A value for every parameter the roots reach; they become constants of the code.
    ///   - options: The language, namespace, visibility and split.
    /// - Returns: The files ordered by name, and the manifest last.
    /// - Throws: `GesSchemaError` when a root is not declared or cannot be bound, and `GesGeneratorError` when no root or no
    ///   split is given, the namespace is invalid, two generated names or two file names that differ only in ASCII case
    ///   collide, or a reached type cannot be generated yet.
    public static func generateFiles(_ set: GesSchemaSet, roots: [String], parameters: GesSchemaParameters, options: GesSchemaGenerateOptions) throws -> [GesGeneratedFile] {
        let (document, layout) = try wire(set, roots, parameters, options)
        // A message type carries the message suffix, so the layout knows its source; tag sets and networks keep their names.
        let sourceOf = { (owner: String) in layout.types.first { $0.name == owner }?.source ?? set.sourceName(of: owner) }
        return try GesCodeFiles.split(document, options.split, sourceOf: sourceOf, handleSourceOf: set.handleSourceName(of:)) { files in
            manifest(options, model: false, layout.rootNames, { name in layout.rootHashes(layout.roots[layout.rootNames.firstIndex(of: name)!]) }, layout.parameters, files)
        }
    }

    /// Lists the warnings of a wire generation that `generate` or `generateFiles` carries out with the same arguments, in
    /// root order: `generate.clientOwnedStore` once for each network whose client owns stores when TypeScript is generated,
    /// since the TypeScript client holds no objects and answers those stores as an owner without objects. Every port lists
    /// identical warnings.
    /// - Parameters:
    ///   - set: The schemas.
    ///   - roots: The schemas, messages, message sets or networks to generate.
    ///   - parameters: A value for every parameter the roots reach.
    ///   - options: The options of the generation; only the language and the message suffix matter.
    /// - Returns: The warnings, empty when there are none.
    /// - Throws: `GesGeneratorError` with `generate.usage` when no root is given, and `GesSchemaError` when a root is not
    ///   declared or cannot be bound, for example because a parameter has no value.
    public static func warnings(_ set: GesSchemaSet, roots: [String], parameters: GesSchemaParameters, options: GesSchemaGenerateOptions) throws -> [GesGeneratorWarning] {
        guard options.language == .typescript else { return [] }
        var warnings: [GesGeneratorWarning] = []
        for network in try GesSchemaLayoutBuilder.build(set, roots: roots, parameters: parameters, messageSuffix: options.messageSuffix).networks {
            // The views of one type are one group of objects.
            var owned: [String] = []
            for owner in network.lines where owner.side == "client" && !owned.contains("@" + owner.handle) { owned.append("@" + owner.handle) }
            if owned.isEmpty { continue }
            warnings.append(
                GesGeneratorWarning(
                    GesGeneratorWarning.clientOwnedStore,
                    "The TypeScript client of the network '\(network.name)' holds no objects of \(owned.joined(separator: ", ")), which the client owns; it answers their stores as an owner without objects: an empty index, missing entries on resolve and refused change requests."
                )
            )
        }
        return warnings
    }

    private static func wire(_ set: GesSchemaSet, _ roots: [String], _ parameters: GesSchemaParameters, _ options: GesSchemaGenerateOptions) throws -> (document: GesCodeDocument, layout: GesSchemaLayout) {
        if options.bindings { throw GesGeneratorError(GesGeneratorError.usage, "Bindings concern model code; wire code converts through Values.") }
        if options.documents { throw GesGeneratorError(GesGeneratorError.usage, "Documents concern model code; wire code converts through Values.") }
        if options.stores { throw GesGeneratorError(GesGeneratorError.usage, "Stores concern model code; wire code converts through Values.") }
        if !options.useModels.isEmpty {
            throw GesGeneratorError(GesGeneratorError.usage, "Using another generation's models concerns model code; wire code shares models through Models.")
        }
        if options.language == .typescript { try GesTypeScriptEmitter.checkWireOptions(options) }
        // Both namespaces are checked first, so that an invalid one reports itself rather than a collision.
        let keywords = keywords(options.language)
        let wireSpace = try GesSchemaPlanner.namespace(options.namespace, keywords)
        var modelSpace: [String]?
        if let models = options.models { modelSpace = try GesSchemaPlanner.namespace(models, keywords) }
        let extended = try checkExtendNamespace(options)
        if options.language == .swift {
            try GesSchemaPlanner.checkSwiftNamespace(wireSpace, options.namespace, role: modelSpace == nil ? nil : "wire code")
            if let modelSpace { try GesSchemaPlanner.checkSwiftNamespace(modelSpace, options.models ?? "", role: "models") }
        }
        // Wire records and models of one schema share its name, so they need different namespaces.
        if let models = options.models, let modelSpace, modelSpace == wireSpace {
            throw GesGeneratorError(
                GesGeneratorError.nameCollision,
                "The models live in the namespace of the wire code ('\(models)'), where a wire record and the model of its schema would share a name; generate them into different namespaces."
            )
        }
        try checkMessageSuffix(options.messageSuffix)
        var layout = try GesSchemaLayoutBuilder.build(set, roots: roots, parameters: parameters, messageSuffix: options.messageSuffix)
        for type in layout.types { try refuseTemporal(type.fields) }
        // TypeScript code binds a network from its layout, which holds the store views as further roots; the code declares them too.
        var networkLayout: String?
        if options.language == .typescript && !layout.networks.isEmpty {
            var withViews = roots
            while true {
                var added = false
                for view in GesTypeScriptEmitter.storeViews(layout) where !withViews.contains(view) {
                    withViews.append(view)
                    added = true
                }
                if !added { break }
                layout = try GesSchemaLayoutBuilder.build(set, roots: withViews, parameters: parameters, messageSuffix: options.messageSuffix)
            }
            networkLayout = GesSchemaLayoutJson.write(layout)
        }
        let types = try GesSchemaPlanner.plan(layout)
        try checkMessageNames(layout, types)
        // Packed records are model types over one word, which wire code declares itself unless it shares those of models.
        let packed = layout.types.filter { $0.packedWidth > 0 }.map(\.name)
        let shared = !packed.isEmpty && options.models == nil ? try GesModelLayoutBuilder.build(set, roots: layout.types.filter { $0.packedWidth > 0 }.map(\.lookup)) : nil
        // With models, wire records that a model root reaches convert to their model directly.
        let models = options.models == nil ? nil : try GesModelLayoutBuilder.converted(set, wire: layout, messageSuffix: options.messageSuffix)
        // Where one namespace continues the other, its next component must not take the name of a type in the shorter one. The
        // models' namespace holds every type of the model groups whose models the wire code converts to;
        // the wire namespace holds the wire types without the packed ones, which the models declare, and instead the
        // `<Name>Wire` members of packed roots and the helper of computed fields.
        var wireNames: Set<String>?
        if let modelSpace {
            var names = GesSchemaPlanner.topLevel(types, GesSchemaPlanner.tagSets(types, ""), layout.networks)
            for name in packed {
                names.remove(name)
                if layout.roots.contains(name) { names.insert(name + "Wire") }
            }
            if !wireSpace.isEmpty && (layout.types.contains(where: { !$0.computed.isEmpty }) || !GesRulePlan.all(layout, types).isEmpty) { names.insert(GesComputedEmitter.helper(options.namespace, "")) }
            wireNames = names
            var modelNames = models.map { GesModelPlanner.topLevel($0, swift: options.language == .swift) } ?? []
            for name in packed { modelNames.insert(name) }
            var common = 0
            while common < wireSpace.count && common < modelSpace.count && wireSpace[common] == modelSpace[common] { common += 1 }
            if common == modelSpace.count && common < wireSpace.count && modelNames.contains(wireSpace[common]) {
                throw GesGeneratorError(
                    GesGeneratorError.nameCollision,
                    "The namespace '\(options.namespace)' of the wire code continues the models' namespace with '\(wireSpace[common])', the name of a model type there."
                )
            }
            if common == wireSpace.count && common < modelSpace.count && names.contains(modelSpace[common]) {
                throw GesGeneratorError(
                    GesGeneratorError.nameCollision,
                    "The namespace '\(options.models ?? "")' of the models continues the wire code's namespace with '\(modelSpace[common])', the name of a wire type there."
                )
            }
        }
        let document: GesCodeDocument
        switch options.language {
        case .csharp: document = try GesCSharpEmitter.emit(layout, types, options, shared, models)
        case .typescript: document = try GesTypeScriptEmitter.emit(layout, types, options, networkLayout)
        case .swift: document = try GesSwiftEmitter.emit(layout, types, options, shared, models, extended: extended, declared: wireNames)
        }
        return (document, layout)
    }

    private static func keywords(_ language: GesSchemaLanguage) -> Set<String> {
        switch language {
        case .csharp: GesCSharpEmitter.keywords
        case .typescript: GesTypeScriptEmitter.keywords
        case .swift: GesSwiftEmitter.keywords
        }
    }

    /// Lists the wire roots of a group: the declarations marked `wire(group)`, or `wire` for the group `default`, in
    /// declaration order; empty when the group has no root.
    public static func wireRoots(_ set: GesSchemaSet, group: String) -> [String] {
        set.schemas.filter { $0.wireGroup == group }.map(set.rootName(of:))
    }

    /// Lists the model roots of a group: the schemas marked `model(group)`, or `model` for the group `default`, in
    /// declaration order; empty when the group has no root.
    public static func modelRoots(_ set: GesSchemaSet, group: String) -> [String] {
        set.schemas.filter { $0.modelGroup == group }.map(set.rootName(of:))
    }

    /// Writes the language-neutral model layout of the roots as canonical JSON: every schema they reach, described without
    /// binding, since models are never encoded. Every port writes identical text.
    /// - Parameters:
    ///   - set: The schemas.
    ///   - roots: The schemas to generate as models, in the order the output names them.
    /// - Returns: The JSON text, ending with a line break.
    /// - Throws: `GesSchemaError` when a root is not declared, and `GesGeneratorError` when no root is given, a root is no
    ///   schema, or a reached type has no model type.
    public static func modelLayout(_ set: GesSchemaSet, roots: [String]) throws -> String {
        GesModelLayoutJson.write(try GesModelLayoutBuilder.build(set, roots: roots, checkNames: false))
    }

    /// Generates model types for the roots and every schema they reach: plain values with value equality that are never
    /// encoded, so they need no ranges, steps or parameter values and may use document-only types. Every port writes
    /// identical text for identical schemas and options.
    /// - Parameters:
    ///   - set: The schemas.
    ///   - roots: The schemas to generate as models, in the order the header names them.
    ///   - options: The language, namespace and visibility; `values` adds plain GES values, and `checkedExclusivity` concerns
    ///     wire code and must stay off.
    /// - Returns: The source text, ending with a line break.
    /// - Throws: `GesSchemaError` when a root is not declared, and `GesGeneratorError` when no root is given, a root is no
    ///   schema, an option concerns wire code, the namespace is invalid, two generated names collide, or a reached type has
    ///   no model type.
    public static func generateModels(_ set: GesSchemaSet, roots: [String], options: GesSchemaGenerateOptions) throws -> String {
        if options.split != .none { throw GesGeneratorError(GesGeneratorError.usage, "Split code consists of several files; generateModelFiles returns them.") }
        return try GesCodeFiles.single(try models(set, roots, options).document)
    }

    /// Generates the model types of `generateModels` as several files: one per declaration or per schema source as
    /// `options.split` chooses, with the protocol of a schema in its file, a shared file whose name begins with `_` for the
    /// namespace, the conversions and the helpers, and last the manifest `.ges-generated.json`. Every port writes identical
    /// files.
    /// - Parameters:
    ///   - set: The schemas.
    ///   - roots: The schemas to generate as models, in the order the manifest names them.
    ///   - options: The language, namespace, visibility, conversions and split.
    /// - Returns: The files ordered by name, and the manifest last.
    /// - Throws: `GesSchemaError` when a root is not declared, and `GesGeneratorError` when no root or no split is given, a
    ///   root is no schema, an option concerns wire code, the namespace is invalid, two generated names or two file names
    ///   that differ only in ASCII case collide, or a reached type has no model type.
    public static func generateModelFiles(_ set: GesSchemaSet, roots: [String], options: GesSchemaGenerateOptions) throws -> [GesGeneratedFile] {
        let (document, layout) = try models(set, roots, options)

        // A message type may carry the message suffix, so its source is found by its declared name.
        func source(_ owner: String) -> String {
            guard let type = layout.types.first(where: { $0.name == owner }) else { return set.sourceName(of: owner) }
            return type.kind == .schema ? set.sourceName(of: type.declared) : set.messageSourceName(of: type.declared)
        }

        return try GesCodeFiles.split(document, options.split, sourceOf: source, handleSourceOf: set.handleSourceName(of:)) { files in
            manifest(options, model: true, layout.roots, { root in (layout.type(root).hash, nil) }, [], files)
        }
    }

    private static func models(_ set: GesSchemaSet, _ roots: [String], _ options: GesSchemaGenerateOptions) throws -> (document: GesCodeDocument, layout: GesModelLayout) {
        if options.checkedExclusivity { throw GesGeneratorError(GesGeneratorError.usage, "Checked exclusivity concerns wire code, not models.") }
        try checkMessageSuffix(options.messageSuffix)
        let extended = try checkExtendNamespace(options)
        if options.language == .swift { try GesSchemaPlanner.checkSwiftNamespace(try GesSchemaPlanner.namespace(options.namespace, GesSwiftEmitter.keywords), options.namespace, role: nil) }
        if options.models != nil {
            throw GesGeneratorError(GesGeneratorError.usage, "Models concern wire code, which shares their types; models do not name another namespace.")
        }
        if options.language == .typescript { try GesTypeScriptModelEmitter.checkModelOptions(options) }
        var layout = try GesModelLayoutBuilder.build(set, roots: roots, messageSuffix: options.messageSuffix)
        for type in layout.types { try refuseTemporal(type.fields) }
        if !options.useModels.isEmpty { try useModels(set, &layout, options) }
        // Reading documents converts through the plain values, and stores read documents.
        var effective = options
        if options.documents || options.stores {
            effective.values = true
            effective.documents = true
        }
        let document: GesCodeDocument
        switch effective.language {
        case .csharp: document = try GesCSharpModelEmitter.emit(layout, effective)
        case .typescript: document = try GesTypeScriptModelEmitter.emit(layout, effective)
        case .swift: document = try GesSwiftModelEmitter.emit(layout, effective, extended: extended)
        }
        return (document, layout)
    }

    // References what the generations that useModels name declare alike instead of generating it again, each part from the
    // first of them that declares it (specs/Schemas.md#shared-models).
    private static func useModels(_ set: GesSchemaSet, _ layout: inout GesModelLayout, _ options: GesSchemaGenerateOptions) throws {
        let swift = options.language == .swift
        if options.bindings {
            throw GesGeneratorError(GesGeneratorError.usage, "Bindings register the external types of this generation's models; a generation that uses another one's models has none.")
        }
        let keywords = swift ? GesSwiftEmitter.keywords : GesCSharpEmitter.keywords
        let space = try GesSchemaPlanner.namespace(options.namespace, keywords)
        var others: [[String]] = []
        var layouts: [GesModelLayout] = []
        for used in options.useModels {
            if used.roots.isEmpty {
                throw GesGeneratorError(GesGeneratorError.usage, "Name the model roots of the generation in '\(used.namespace)' whose models this generation uses.")
            }
            let other = try GesSchemaPlanner.namespace(used.namespace, keywords)
            if swift { try GesSchemaPlanner.checkSwiftNamespace(other, used.namespace, role: "used models") }
            if other == space {
                throw GesGeneratorError(
                    GesGeneratorError.nameCollision,
                    "The used models live in the namespace of this generation ('\(options.namespace)'); each generation of a module needs a namespace of its own."
                )
            }
            if others.contains(other) {
                throw GesGeneratorError(GesGeneratorError.usage, "Two used generations live in the namespace '\(used.namespace)'; each generation of a module needs a namespace of its own.")
            }
            others.append(other)
            layouts.append(try GesModelLayoutBuilder.build(set, roots: used.roots, messageSuffix: options.messageSuffix))
        }
        layout.usedModels = options.useModels.map(\.namespace)
        GesModelLayoutBuilder.share(&layout, layouts)
        for (index, other) in others.enumerated() {
            // Where this namespace continues the other one, at the top level too, its next component must not take the name of
            // a type there, which the other generation declares beside it.
            var common = 0
            while common < other.count && common < space.count && other[common] == space[common] { common += 1 }
            if common == other.count && common < space.count && GesModelPlanner.topLevel(layouts[index], swift: swift).contains(space[common]) {
                throw GesGeneratorError(
                    GesGeneratorError.nameCollision,
                    "The namespace '\(options.namespace)' of this generation continues the namespace of the used models with '\(space[common])', the name of a type there."
                )
            }
            // Swift names a type of the other namespace from within this one by the namespace's first component, which a type
            // of this generation must not hide; C# writes `global::`.
            if swift, let first = other.first {
                var declared = GesModelPlanner.topLevel(layout, swift: true)
                for type in layout.types where type.shared { declared.remove(type.name) }
                if declared.contains(first) {
                    throw GesGeneratorError(
                        GesGeneratorError.nameCollision,
                        "The type '\(first)' of this generation hides the namespace '\(options.useModels[index].namespace)' of the used models, which its code names."
                    )
                }
            }
        }
        GesModelLayoutBuilder.qualify(&layout, others.map { other in (swift ? "" : "global::") + other.map { $0 + "." }.joined() })
    }

    // The suffix continues a type name in C# and Swift: ASCII letters, digits and underscores.
    // Code for date and time fields is not generated yet; their layouts describe them (specs/Schemas.md#date-and-time).
    private static func refuseTemporal(_ fields: [GesLayoutField]) throws(GesGeneratorError) {
        for field in fields {
            let encoding = field.encoding
            if encoding.kind == .temporal { throw temporal(encoding.temporalKind, field.path) }
            if let element = encoding.element { try refuseTemporal([element]) }
            try refuseTemporal(encoding.alternatives)
            try refuseTemporal(encoding.idFields)
        }
    }

    private static func refuseTemporal(_ fields: [GesModelField]) throws(GesGeneratorError) {
        for field in fields {
            let value = field.value
            if value.kind == .temporal { throw temporal(value.temporal, field.path) }
            if let element = value.element { try refuseTemporal([element]) }
            try refuseTemporal(value.alternatives)
        }
    }

    private static func temporal(_ kind: GesSchemaTypeKind, _ path: String) -> GesGeneratorError {
        GesGeneratorError(GesGeneratorError.unsupported, "Generated code does not support the \(kind.rawValue) at '\(path)' yet; `ges schema layout` describes date and time fields.")
    }

    private static func checkMessageSuffix(_ suffix: String) throws(GesGeneratorError) {
        for character in suffix.unicodeScalars where !(("A"..."Z").contains(character) || ("a"..."z").contains(character) || ("0"..."9").contains(character) || character == "_") {
            throw GesGeneratorError(GesGeneratorError.usage, "The message suffix '\(suffix)' is no identifier part; use ASCII letters, digits and underscores.")
        }
    }

    // A message type is named with the message suffix; it must not take the name of another type of the same generation.
    private static func checkMessageNames(_ layout: GesSchemaLayout, _ types: [GesPlanType]) throws(GesGeneratorError) {
        var others: [String: String] = [:]
        for type in layout.types where type.kind != .message { others[type.name] = (type.kind == .schema ? "the schema :" : "the message set :") + type.name }
        for (name, _) in GesSchemaPlanner.tagSets(types, "") where others[name] == nil { others[name] = "the tag set :" + name }
        for network in layout.networks where others[network.name] == nil { others[network.name] = "the network :" + network.name }
        for type in layout.types where type.kind == .message {
            if let other = others[type.name] {
                throw GesGeneratorError(
                    GesGeneratorError.nameCollision,
                    "The message \(type.declared) is generated as the type '\(type.name)', which \(other) is generated as too; give the message types a suffix with --message-suffix."
                )
            }
        }
    }

    /// The manifest of split output: the options, the roots with their hashes, the parameters and the files, so that a tool
    /// knows which files of the directory it owns.
    private static func manifest(
        _ options: GesSchemaGenerateOptions,
        model: Bool,
        _ roots: [String],
        _ hashes: (String) -> (UInt64, UInt64?),
        _ parameters: [GesLayoutParameter],
        _ files: [String]
    ) -> String {
        var json = GesSchemaLayoutJson.Writer()
        json.beginObject()
        json.number("manifest", 1)
        json.string("code", model ? "model" : "wire")
        json.string("language", options.language == .csharp ? "csharp" : options.language == .typescript ? "typescript" : "swift")
        json.string("split", options.split == .schema ? "schema" : "file")
        json.string("namespace", options.namespace)
        json.string("access", options.access == .public ? "public" : "internal")
        // Document reading includes the value conversions, so the manifest names what the files contain.
        json.boolean("values", options.values || options.documents || options.stores)
        json.boolean("bindings", options.bindings)
        if options.documents || options.stores { json.boolean("documents", true) }
        if options.stores { json.boolean("stores", true) }
        json.boolean("checkedExclusivity", options.checkedExclusivity)
        if let extended = options.extendNamespace { json.string("extendNamespace", extended) }
        if let schemaSet = options.schemaSet { json.string("schemaSet", schemaSet) }
        if let useSchemaSet = options.useSchemaSet { json.string("useSchemaSet", useSchemaSet) }
        if !options.imports.isEmpty { json.strings("imports", options.imports) }
        if !options.useModels.isEmpty {
            json.beginArray("useModels")
            for used in options.useModels {
                json.beginObject()
                json.string("namespace", used.namespace)
                json.strings("roots", used.roots)
                json.endObject()
            }
            json.endArray()
        }
        json.beginArray("roots")
        for root in roots {
            let (hash, bindingHash) = hashes(root)
            json.beginObject()
            json.string("name", root)
            json.string("hash", GesSchemaLayoutJson.hex(hash))
            if let bindingHash { json.string("bindingHash", GesSchemaLayoutJson.hex(bindingHash)) }
            json.endObject()
        }
        json.endArray()
        json.beginArray("parameters")
        for parameter in parameters {
            json.beginObject()
            json.string("name", parameter.name)
            json.string("type", parameter.type)
            json.string("unit", parameter.unit)
            json.string("value", parameter.value)
            json.endObject()
        }
        json.endArray()
        json.strings("files", files)
        json.endObject()
        return json.text + "\n"
    }

    // How many leading components of the namespace another generation declares: those of extendNamespace, which is Swift's
    // alone, whose namespaces are enums, and must lead the namespace.
    private static func checkExtendNamespace(_ options: GesSchemaGenerateOptions) throws(GesGeneratorError) -> Int {
        guard let extend = options.extendNamespace else { return 0 }
        if options.language == .csharp {
            throw GesGeneratorError(GesGeneratorError.usage, "Extending namespace components concerns Swift, whose namespaces are enums; C# merges namespaces.")
        }
        if options.language == .typescript {
            throw GesGeneratorError(GesGeneratorError.usage, "Extending namespace components concerns Swift, whose namespaces are enums; TypeScript modules have none.")
        }
        let space = try GesSchemaPlanner.namespace(options.namespace, GesSwiftEmitter.keywords)
        let extended = try GesSchemaPlanner.namespace(extend, GesSwiftEmitter.keywords)
        if extended.isEmpty || extended.count > space.count || Array(space[0..<extended.count]) != extended {
            throw GesGeneratorError(GesGeneratorError.usage, "'\(extend)' is no leading part of the namespace '\(options.namespace)', which the generation would extend.")
        }
        return extended.count
    }
}
