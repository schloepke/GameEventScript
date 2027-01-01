// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private typealias Code = GesSchemaDiagnostic

/// A named schema source text.
public struct GesSchemaSource: Sendable {
    /// The name that errors report, such as a file name.
    public let name: String
    /// The source text.
    public let text: String

    /// Creates a source.
    public init(name: String, text: String) {
        self.name = name
        self.text = text
    }
}

/// Validated schema sources. A set is immutable and can be bound any number of times, also with different parameter
/// values within one session.
public final class GesSchemaSet: @unchecked Sendable {
    private static let maximumNesting = 32
    // A Flags field holds its members in one 64-bit mask.
    static let maximumFlagCount = 64
    /// The name under which the value of a message set holds the carried message.
    @_spi(Syntax) @inlinable public static var messageLabel: String { "message" }

    // Schemas and message sets share one namespace; messages have their own.
    private var declarations: [String: GesResolvedDeclaration] = [:]
    private var messages: [String: GesResolvedDeclaration] = [:]
    private var ordered: [GesResolvedDeclaration] = []
    // The sources, with their modules, that declare the tag sets and named types, which have no public description, and the networks.
    private var tagSetSources: [String: (name: String, module: String)] = [:]
    private var unionNames: Set<String> = []
    private var networkSources: [String: (name: String, module: String)] = [:]
    private var networksByName: [String: GesNetwork] = [:]
    // The external types, whose resolved fields a compiler reads.
    private(set) var externals = GesExternalNames()
    // Sets of imports share the namespace of messages.
    private var importNames = GesImportSet.Names()
    // Handle types, always written with `@`, have a namespace of their own.
    private var handles: [String: GesResolvedHandle] = [:]
    // The names the set declares, which document checking looks up.
    @exclusivity(unchecked) private var _names: GesSchemaSet.Names = GesSchemaSet.Names()
    @_spi(Syntax) public private(set) var names: GesSchemaSet.Names {
        get { _names }
        _modify { yield &_names }
    }

    /// The sources as given, which generated code embeds to convert to and from GES values.
    @_spi(Syntax) public let sources: [GesSchemaSource]

    /// Whether the sources are GES's own schemas, which alone may declare names that begin with `Ges` and an uppercase
    /// letter (specs/Schemas.md#reserved-names), or extend such a set; generated code of such a set parses its embedded
    /// sources alike.
    @_spi(Syntax) public let isBuiltin: Bool

    // How many of the first sources may declare reserved names; what extends a built-in set may not.
    private let builtinCount: Int

    // Whether `extend schema` blocks add nothing here, as in the set the generators read.
    private let isPlain: Bool

    /// The same sources without the fields that `extend schema` blocks add, which generated code follows; this set when none adds
    /// any. Each call reads the sources again.
    @_spi(Syntax) public func withoutAddedFields() throws -> GesSchemaSet {
        if isPlain || ordered.allSatisfy({ $0.added.isEmpty }) { return self }
        return try GesSchemaSet(plain: self)
    }

    /// The set wire code for the roots is generated from; a root that reaches added fields fails as it does when it binds, which the
    /// generated code would otherwise only do when it runs.
    @_spi(Syntax) public func forWireCode(_ roots: [String]) throws -> GesSchemaSet {
        for root in roots {
            if let declaration = ordered.first(where: { $0.name == root }) { try GesSchemaBinder.refuseAddedFields(declaration) }
        }
        return try withoutAddedFields()
    }

    private init(plain set: GesSchemaSet) throws {
        sources = set.sources
        isBuiltin = set.isBuiltin
        builtinCount = set.builtinCount
        isPlain = true
        try load()
    }

    /// Reads and validates one or several sources. References resolve across all of them.
    /// - Throws: `GesSchemaError` with the errors of the sources, which are those of `validate(sources:)`.
    public init(sources: [GesSchemaSource]) throws {
        self.sources = sources
        isBuiltin = false
        builtinCount = 0
        isPlain = false
        try load()
    }

    /// Reads and validates further sources together with those of a set: the result is what `init(sources:)` gives for the
    /// sources of `base` followed by `sources`, so the new declarations may refer to those of `base`.
    ///
    /// `base` stays as it is and is not kept, and the result can be extended again. Every call reads all sources, so pass all
    /// further sources at once. Without any, the result declares what `base` does.
    /// - Throws: `GesSchemaError` with the errors of the further sources, alone or together with `base`.
    public init(extending base: GesSchemaSet, sources: [GesSchemaSource]) throws {
        self.sources = base.sources + sources
        isBuiltin = base.isBuiltin
        builtinCount = base.builtinCount
        isPlain = false
        try load()
    }

    /// Reads and validates GES's own schema sources, such as the built-in schemas of the CLIs, whose names may begin with
    /// `Ges` and an uppercase letter; generated code of such a set calls it.
    /// - Throws: `GesSchemaError` with the errors of the sources.
    @_spi(Builtin) public init(builtinSources sources: [GesSchemaSource]) throws {
        self.sources = sources
        isBuiltin = true
        builtinCount = sources.count
        isPlain = false
        try load()
    }

    /// Reads and validates one or several sources as `init(sources:)` does and returns what is wrong with them instead of throwing it: every
    /// syntax error of every source, or, where all sources can be read, the first rule they break.
    public static func validate(sources: [GesSchemaSource]) -> GesSchemaValidation { GesSchemaValidation { try GesSchemaSet(sources: sources) } }

    /// Reads and validates further sources together with those of a set as `init(extending:sources:)` does and returns what is wrong with
    /// them instead of throwing it.
    public static func validate(extending base: GesSchemaSet, sources: [GesSchemaSource]) -> GesSchemaValidation {
        GesSchemaValidation { try GesSchemaSet(extending: base, sources: sources) }
    }

    private func load() throws {
        var files: [GesFileScope] = []
        var orderedHandles: [GesResolvedHandle] = []
        var loaded = false
        // A file's scope and what the file declares hold each other. What a load refuses may also take itself through `with` or
        // select from itself, a circle that no loaded set has.
        defer {
            for file in files { file.releaseDeclarations() }
            if !loaded {
                for declaration in ordered { declaration.release() }
                for handle in orderedHandles { handle.root = nil }
            }
        }
        var errors: [GesSchemaError.Finding] = []
        for source in sources {
            let syntax = GesSchemaSourceReader.read(source.text)
            for error in syntax.errors {
                let location = GesSourceLocation(sourceName: source.name, line: error.line, column: error.column, endLine: error.endLine, endColumn: error.endColumn, moduleName: "")
                errors.append(.init(code: error.code, message: error.message, location: location))
            }
            files.append(GesFileScope(source, syntax, isBuiltin: files.count < builtinCount))
        }
        // Nothing is linked while a source could not be read.
        if !errors.isEmpty { throw GesSchemaError(errors) }
        for file in files where !file.module.isEmpty && !modules.contains(file.module) { modules.append(file.module) }
        var tagSets: [String: GesSchemaDeclarationSyntax] = [:]
        var networkNames: Set<String> = []
        var shared: [String: (scope: GesFileScope, declaration: GesSchemaDeclarationSyntax)] = [:]
        let unions = GesNamedUnions()
        var extensions = GesExtensionNames()
        let externals = GesExternalNames()
        var importNames = GesImportSet.Names()
        for (index, file) in files.enumerated() {
            if index >= builtinCount { try file.checkReservedNames() }
            try file.declareNames(&declarations, &messages, &ordered, &tagSets, &networkNames, &handles, &orderedHandles, &shared, unions, &extensions, externals, &importNames)
            for name in tagSets.keys where tagSetSources[name] == nil { tagSetSources[name] = (file.sourceName, file.module) }
        }
        self.importNames = importNames
        try importNames.check()
        for (name, declaration) in tagSets where declaration.kind == .union { unionNames.insert(name) }
        for file in files { file.shareNames(tagSets, unions) }
        for file in files { try file.shareConstants(shared) }
        for file in files { try file.resolveHandles(declarations, handles) }
        let names = GesSchemaSet.Names(
            schemas: declarations,
            messages: messages,
            handles: handles,
            unionNames: unionNames,
            unions: unions,
            tagSets: tagSets.compactMapValues { $0.kind == .union ? nil : $0.tags }
        )
        self.names = names
        try unions.resolveAll(declarations)
        for file in files { try file.resolve(declarations, messages) }
        var additions: [GesFieldAddition] = []
        if !isPlain {
            for file in files { try file.resolveExtends(declarations, &additions) }
        }
        self.externals = externals
        for file in files {
            try file.resolveExternals(declarations)
            try file.resolveExtensions(declarations)
        }
        var composed: Set<ObjectIdentifier> = []
        for declaration in ordered where declaration.kind == .schema {
            var path: [GesResolvedDeclaration] = []
            try compose(declaration, &path, &composed)
        }
        // An id that is a schema has the fields `with` copies too, so the types are complete only now.
        for handle in orderedHandles where handle.root == nil { try handle.scope.resolveIdForm(handle) }
        let handleTypes = orderedHandles.map { handle in
            let type = GesHandleType(handle, declarations, names)
            handle.publicType = type
            return type
        }
        for type in handleTypes {
            type.root = type.resolved.root?.publicType
        }
        self.handleTypes = handleTypes
        // Only now, so that neither `with`, a projection nor an id takes an added field.
        for addition in additions { try addition.scope.addFields(addition) }
        if ordered.contains(where: \.syntax.isOpen) { Self.markOpen(ordered) }
        Self.markFailures(ordered)
        for declaration in ordered {
            for field in declaration.fields { try field.scope.checkBlockUnion(field.alternatives) }
        }
        for declared in extensions.ordered {
            for argument in declared.arguments { try declared.scope.checkBlockUnion(argument.alternatives) }
            try declared.scope.checkBlockUnion(declared.result)
        }
        for external in externals.ordered {
            for field in external.fields + external.constructors.joined() { try external.scope.checkBlockUnion(field.alternatives) }
        }
        var visited: [ObjectIdentifier: Int] = [:]
        for declaration in ordered {
            var path: [GesResolvedDeclaration] = []
            var added: [GesResolvedField?] = []
            try Self.checkNesting(declaration, &path, &added, &visited)
        }
        try checkComputed()
        for declaration in ordered where declaration.isProjection && declaration.syntax.filter != nil {
            declaration.filter = try declaration.scope.resolveFilter(declaration)
        }
        for file in files { try file.resolveRecordDefaults() }
        try GesSchemaAnchors.check(ordered)
        for declaration in ordered where declaration.isPacked { try GesSchemaBinder.checkPacked(declaration) }
        for declaration in ordered where declaration.syntax.wireGroup != nil { try GesSchemaBinder.checkEncodable(declaration) }
        schemas = ordered.map { declaration in
            let schema = GesSchema(declaration, names)
            declaration.schema = schema
            return schema
        }
        self.extensions = try extensions.ordered.map(GesExtensionDeclaration.init)
        externalTypes = try externals.ordered.map { external in
            let declaration = try GesExternalDeclaration(external)
            external.declaration = declaration
            return declaration
        }
        let cycles = Self.cycleLinks(ordered, orderedHandles)
        for schema in schemas { try schema.complete(cycles[ObjectIdentifier(schema.declaration)] ?? []) }
        for type in handleTypes {
            type.completeLinkHash()
            if type.isKeyed && type.livesWithRoot { type.root!.ruledTypes.append(type.name) }
            if type.isAttached { type.root!.attachedTypes.append(type.name) }
            if type.isLease { type.root!.leaseTypeName = type.name }
        }
        var networks: [GesNetwork] = []
        for file in files {
            let start = networks.count
            try file.resolveNetworks(declarations, messages, names, &networks)
            for network in networks[start...] { networkSources[network.name] = (file.sourceName, file.module) }
        }
        for network in networks { networksByName[network.name] = network }
        self.networks = networks
        loaded = true
    }

    // The links of field types that would close a cycle of strong references between the public objects of the set, by the
    // declaration whose fields hold them, as the declarations and handles they name (`GesSchemaType.Link`). The objects are
    // the nodes: a handle type holds its root, its state and its projections, a schema the schemas it takes and its members,
    // all strongly; these links form no cycle. A field type links the schemas, projections and handle types it names; such a
    // link is weak when it lies in a cycle and points back in an order in which every type comes before its state, its
    // projections and its root, each earlier handle type before a later one: the strong links then form no cycle either.
    private static func cycleLinks(_ declarations: [GesResolvedDeclaration], _ handles: [GesResolvedHandle]) -> [ObjectIdentifier: Set<ObjectIdentifier>] {
        var nodes: [ObjectIdentifier: Int] = [:]
        var objects: [AnyObject] = []
        for handle in handles {
            nodes[ObjectIdentifier(handle)] = objects.count
            objects.append(handle)
        }
        for declaration in declarations {
            nodes[ObjectIdentifier(declaration)] = objects.count
            objects.append(declaration)
        }
        let count = objects.count
        var held = [[Int]](repeating: [], count: count)
        var links = [[Int]](repeating: [], count: count)

        func add(_ target: AnyObject?, _ list: inout [Int]) {
            if let target, let node = nodes[ObjectIdentifier(target)], !list.contains(node) { list.append(node) }
        }

        func linkTypes(_ types: [GesResolvedType], _ list: inout [Int]) {
            for type in types {
                add(type.reference?.schema != nil ? type.reference : type.boundSchema, &list)
                add(type.handle?.publicType != nil ? type.handle : type.boundHandle, &list)
                add(type.projection, &list)
                add(type.within, &list)
                if let element = type.element { linkTypes(element, &list) }
            }
        }

        for (index, handle) in handles.enumerated() {
            add(handle.root, &held[index])
            if let state = handle.state {
                add(state, &held[index])
                for declaration in declarations where declaration.narrows(state) { add(declaration, &held[index]) }
            }
        }
        for (offset, declaration) in declarations.enumerated() {
            let index = handles.count + offset
            for take in declaration.takes { add(take.schema, &held[index]) }
            for member in declaration.members { add(member, &held[index]) }
            for field in declaration.fields { linkTypes(field.alternatives, &links[index]) }
        }
        let component = components(count) { held[$0] + links[$0] }
        // Positions in an order of the held links, from a walk that starts at the handle types in reverse source order and
        // numbers each node down from the end once its held targets are numbered.
        var position = [Int](repeating: -1, count: count)
        var next = count
        for start in Array((0..<handles.count).reversed()) + Array(handles.count..<count) where position[start] < 0 {
            var walk = [(node: start, edge: 0)]
            position[start] = Int.max
            while let (node, edge) = walk.last {
                if edge < held[node].count {
                    walk[walk.count - 1].edge += 1
                    let target = held[node][edge]
                    if position[target] < 0 {
                        position[target] = Int.max
                        walk.append((target, 0))
                    }
                } else {
                    walk.removeLast()
                    next -= 1
                    position[node] = next
                }
            }
        }
        var result: [ObjectIdentifier: Set<ObjectIdentifier>] = [:]
        for node in 0..<count {
            for target in links[node] where component[target] == component[node] && position[target] <= position[node] {
                result[ObjectIdentifier(objects[node]), default: []].insert(ObjectIdentifier(objects[target]))
            }
        }
        return result
    }

    // The strongly connected component of each of `count` nodes (Tarjan's algorithm, without recursion).
    private static func components(_ count: Int, _ targets: (Int) -> [Int]) -> [Int] {
        var order = [Int](repeating: -1, count: count)
        var low = [Int](repeating: 0, count: count)
        var component = [Int](repeating: -1, count: count)
        var stack: [Int] = []
        var counter = 0
        var components = 0
        for start in 0..<count where order[start] < 0 {
            var walk: [(node: Int, edges: [Int], edge: Int)] = []

            func enter(_ node: Int) {
                order[node] = counter
                low[node] = counter
                counter += 1
                stack.append(node)
                walk.append((node, targets(node), 0))
            }

            enter(start)
            while let (node, edges, edge) = walk.last {
                if edge < edges.count {
                    walk[walk.count - 1].edge += 1
                    let target = edges[edge]
                    if order[target] < 0 {
                        enter(target)
                    } else if component[target] < 0 {
                        low[node] = min(low[node], order[target])
                    }
                } else {
                    walk.removeLast()
                    if let parent = walk.last?.node { low[parent] = min(low[parent], low[node]) }
                    if low[node] == order[node] {
                        while let member = stack.popLast() {
                            component[member] = components
                            if member == node { break }
                        }
                        components += 1
                    }
                }
            }
        }
        return component
    }

    /// Composes the schemas a schema takes before it, so that it copies their complete fields; `with` must not form a cycle.
    private func compose(_ declaration: GesResolvedDeclaration, _ path: inout [GesResolvedDeclaration], _ composed: inout Set<ObjectIdentifier>) throws {
        if composed.contains(ObjectIdentifier(declaration)) { return }
        path.append(declaration)
        if declaration.isProjection {
            let syntax = declaration.syntax
            try declaration.scope.refuseExternal(syntax.state, syntax.stateOffset)
            guard let source = declarations[syntax.state], source.kind == .schema else {
                throw declaration.scope.error(Code.invalidProjection, syntax.stateOffset, "The source of '\(declaration.name)', ':\(syntax.state)', is no declared schema or projection.")
            }
            if source.isAbstract { throw declaration.scope.error(Code.invalidProjection, syntax.stateOffset, "The source of '\(declaration.name)', ':\(syntax.state)', is abstract.") }
            if source.isPacked { throw declaration.scope.error(Code.invalidProjection, syntax.stateOffset, "The source of '\(declaration.name)', ':\(syntax.state)', is packed.") }
            if path.contains(where: { $0 === source }) {
                throw declaration.scope.error(Code.invalidProjection, syntax.stateOffset, "'\(declaration.name)' projects ':\(syntax.state)', which projects it in turn.")
            }
            try compose(source, &path, &composed)
            path.removeLast()
            declaration.source = source
            try declaration.scope.composeProjection(declaration)
            composed.insert(ObjectIdentifier(declaration))
            return
        }
        for with in declaration.syntax.withs {
            try declaration.scope.refuseExternal(with.name, with.offset)
            guard let source = declarations[with.name], source.kind == .schema else {
                throw declaration.scope.error(Code.unknownName, with.offset, "Schema '\(with.name)' is not declared.")
            }
            if path.contains(where: { $0 === source }) {
                throw declaration.scope.error(Code.cycle, with.offset, "'\(declaration.name)' takes the fields of '\(with.name)', which takes its own.")
            }
            try compose(source, &path, &composed)
        }
        path.removeLast()
        try declaration.scope.compose(declaration, declarations)
        composed.insert(ObjectIdentifier(declaration))
    }

    /// Reads and validates one source named `schema.gess`.
    /// - Throws: `GesSchemaError` for the first rule the source breaks.
    public convenience init(parsing text: String) throws { try self.init(sources: [GesSchemaSource(name: "schema.gess", text: text)]) }

    /// The names of the modules the sources name with `module`, each once, in order of appearance; empty when none does. A module
    /// says where a declaration comes from and changes nothing else (specs/Schemas.md#schema-modules).
    public private(set) var modules: [String] = []

    /// The schemas, messages and message sets, in source order.
    public private(set) var schemas: [GesSchema] = []

    /// A declaration by its exact name, compared by Unicode scalars. Messages and message sets have their own namespace:
    /// `:Name` selects a schema, `Name()` a message or message set, and a plain `Name` whichever of the two declares it.
    /// - Parameter name: The name of a schema, message or message set, written `Name`, `:Name` or `Name()`.
    /// - Throws: `GesSchemaError` with `schema.unknownName` when the name is not declared, or with `schema.ambiguousName`
    ///   when a plain name declares both a schema or network and a message or message set.
    public func schema(_ name: String) throws -> GesSchema { try declaration(name).schema! }

    /// The networks, in source order.
    public private(set) var networks: [GesNetwork] = []

    /// A network by its exact name, compared by Unicode scalars.
    /// - Parameter name: The network's name, without the leading `:`.
    /// - Throws: `GesSchemaError` with `schema.unknownName` when no network has that name.
    public func network(_ name: String) throws -> GesNetwork {
        guard let network = networksByName[name] else {
            throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "Network '\(name)' is not declared.")
        }
        return network
    }

    /// The handle types, in source order.
    public private(set) var handleTypes: [GesHandleType] = []

    /// The functions and predicates that the `extension` blocks of all sources declare, in source order. They are no schemas:
    /// `schemas` does not list them, and no hash or generated code contains them.
    public private(set) var extensions: [GesExtensionDeclaration] = []

    /// The external types that the `external` blocks of all sources declare, in source order. They are no schemas: ``schemas`` does
    /// not list them, and no hash or generated code contains them.
    public private(set) var externalTypes: [GesExternalDeclaration] = []

    /// The named sets of imports that the `imports` blocks of all sources declare, in source order. They are no schemas: ``schemas`` does
    /// not list them, and no hash or generated code contains them.
    public var importSets: [GesImportSet] { importNames.ordered }

    /// A set of imports by its name, or nil.
    @_spi(Syntax) public func findImportSet(_ name: String) -> GesImportSet? { importNames.byName[name] }

    /// A handle type by its exact name, compared by Unicode scalars.
    /// - Parameter name: The handle type's name, with or without the leading `@`.
    /// - Throws: `GesSchemaError` with `schema.unknownName` when no handle type has that name.
    public func handleType(_ name: String) throws -> GesHandleType {
        let plain = name.hasPrefix("@") ? String(name.unicodeScalars.dropFirst()) : name
        guard let handle = handles[plain], let type = handle.publicType else {
            throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "Handle type '@\(plain)' is not declared.")
        }
        return type
    }

    /// The name of the source that declares a handle type, which places its generated type `<Name>Handle` in split output.
    /// The handle type, named without `@`, must be declared.
    @_spi(Syntax) public func handleSourceName(of name: String) -> String { handles[name]!.scope.sourceName }

    /// The type a named type of one alternative stands for, as its declaration writes it: its `named` is the named type that
    /// declaration names in turn, if any. Nil for a named union of several alternatives and for any other name.
    @_spi(Syntax) public func namedType(_ name: String) -> GesSchemaType? {
        guard let types = names.namedType(name), types.count == 1 else { return nil }
        return GesSchemaType(types[0])
    }

    // The one schema of a source that no other schema of it refers to; a recursive schema's reference to itself does not count, nor
    // does an added field, which would make the root depend on other sources.
    @_spi(Syntax) public func rootSchema(_ source: String) throws -> GesResolvedDeclaration {
        var referenced: Set<ObjectIdentifier> = []
        for declaration in ordered where declaration.scope.sourceName == source && declaration.kind == .schema {
            for field in declaration.declared {
                for type in field.alternatives { Self.collectReferences(type, declaration, &referenced) }
            }
        }
        var root: GesResolvedDeclaration?
        for declaration in ordered
        where declaration.scope.sourceName == source && declaration.kind == .schema && !declaration.isAbstract && !referenced.contains(ObjectIdentifier(declaration)) {
            if root != nil { throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "The schema source '\(source)' has more than one root schema.") }
            root = declaration
        }
        guard let root else { throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "The schema source '\(source)' has no root schema.") }
        return root
    }

    private static func collectReferences(_ type: GesResolvedType, _ owner: GesResolvedDeclaration, _ referenced: inout Set<ObjectIdentifier>) {
        if let reference = type.reference, reference !== owner { referenced.insert(ObjectIdentifier(reference)) }
        for alternative in type.element ?? [] { collectReferences(alternative, owner, &referenced) }
    }

    /// The name of the source that declares a schema, tag set, network or message set, which places its generated code in
    /// split output. The name must be declared.
    @_spi(Syntax) public func sourceName(of name: String) -> String {
        declarations[name]?.scope.sourceName ?? networkSources[name]?.name ?? tagSetSources[name]?.name ?? messageSourceName(of: name)
    }

    /// The module of whatever declares a name of the data namespace, a schema, projection, tag set, named type, network or external
    /// type, without `:`; empty when its source names none and nil when nothing declares it.
    @_spi(Syntax) public func typeModule(of name: String) -> String? {
        declarations[name]?.scope.module ?? networkSources[name]?.module ?? tagSetSources[name]?.module ?? externals.byName[name]?.scope.module
    }

    /// What an import finds under a name of the data namespace: a concrete schema or projection, or the kind of another declaration,
    /// which no import brings (specs/Language.md#imports). Both are nil when nothing declares it or it is an external type.
    @_spi(Syntax) public func importableType(_ name: String) -> (schema: GesSchema?, otherKind: String?) {
        if let declaration = declarations[name] { return declaration.isAbstract ? (nil, "an abstract schema") : (declaration.schema, nil) }
        return (nil, networkSources[name] != nil ? "a network" : unionNames.contains(name) ? "a named type" : tagSetSources[name] != nil ? "a tag set" : nil)
    }

    /// A message or message set by its name without parentheses, or nil.
    @_spi(Syntax) public func findMessage(_ name: String) -> GesSchema? { messages[name]?.schema }

    /// A handle type by its name without `@`, or nil.
    @_spi(Syntax) public func findHandleType(_ name: String) -> GesHandleType? { handleTypes.first { $0.name == name } }

    /// The name of the source that declares a message or message set. The name must be declared.
    @_spi(Syntax) public func messageSourceName(of name: String) -> String { messages[name]!.scope.sourceName }

    /// Whether a plain name declares both a message or message set and a schema or network, so that a root needs `:` or
    /// `()`.
    @_spi(Syntax) public func namesBoth(_ name: String) -> Bool {
        messages[name] != nil && (declarations[name] != nil || networksByName[name] != nil)
    }

    /// A declaration as a root names it: plainly, unless the name is also declared in the other namespace.
    @_spi(Syntax) public func rootName(of schema: GesSchema) -> String {
        !namesBoth(schema.name) ? schema.name : schema.kind == .schema ? ":" + schema.name : schema.name + "()"
    }

    // A root as an API or tool names it: `:Name` is a schema, `Name()` a message or message set and a plain name either,
    // when only one of the two namespaces declares it.
    @_spi(Syntax) public func declaration(_ root: String) throws -> GesResolvedDeclaration {
        if root.hasPrefix(":") { return try typeDeclaration(String(root.dropFirst())) }
        if root.hasSuffix("()") {
            let name = String(root.dropLast(2))
            guard let message = messages[name] else { throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "Message or message set '\(name)' is not declared.") }
            return message
        }
        let found = declarations[root]
        if let other = messages[root] {
            // A network shares the namespace of schemas, so it makes the plain name ambiguous too.
            let what = found != nil ? "schema" : networksByName[root] != nil ? "network" : nil
            guard let what else { return other }
            let sent = other.kind == .message ? "message" : "message set"
            throw GesSchemaError(
                code: Code.ambiguousName,
                sourceName: "",
                line: 0,
                column: 0,
                message: "'\(root)' names a \(what) and a \(sent); write ':\(root)' or '\(root)()'."
            )
        }
        guard let found else { throw noSchema(root, root) }
        return found
    }

    // A schema, as a document header or a `:Name` names it.
    @_spi(Syntax) public func typeDeclaration(_ name: String) throws -> GesResolvedDeclaration {
        guard let found = declarations[name] else { throw noSchema(":" + name, name) }
        return found
    }

    // The error of a root, written as `written`, that names no schema: a named union, tag set or network gets the kind it is,
    // which shares the namespace of schemas, and otherwise a message or message set named `:Name` a hint at its spelling.
    private func noSchema(_ written: String, _ name: String) -> GesSchemaError {
        if externals.byName[name] != nil {
            return GesSchemaError(code: Code.invalidExternal, sourceName: "", line: 0, column: 0, message: "'\(written)' is an external type, not a schema.")
        }
        let message: String
        if unionNames.contains(name) {
            message = "'\(written)' is a named type, not a schema."
        } else if tagSetSources[name] != nil {
            message = "'\(written)' is a tag set, not a schema."
        } else if networkSources[name] != nil {
            message = "'\(written)' is a network, not a schema."
        } else if importNames.byName[name] != nil {
            message = "'\(written)' is a set of imports, not a schema."
        } else if written.hasPrefix(":"), let sent = messages[name] {
            message = "'\(written)' is not declared; a \(sent.kind == .message ? "message" : "message set") is named without ':', as '\(name)' or '\(name)()'."
        } else {
            message = "'\(written)' is not declared."
        }
        return GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: message)
    }

    /// Checks the expressions of all computed fields once every schema is composed, so that they read the computed fields of
    /// another schema whatever the order of declarations and files. Within a schema a computed field reads only those before
    /// it, so one needs itself only through a recursive List, whose elements hold the same field. An integer field is proven
    /// once those it reads are.
    private func checkComputed() throws {
        var reads: [ObjectIdentifier: [(field: GesResolvedComputed, offset: Int)]] = [:]
        for declaration in ordered { try GesFileScope.checkComputed(declaration, &reads) }
        var finished: [ObjectIdentifier: Bool] = [:]
        var open: [(field: GesResolvedComputed, next: Int)] = []
        for declaration in ordered {
            for field in declaration.computed where finished[ObjectIdentifier(field)] == nil {
                finished[ObjectIdentifier(field)] = false
                open.append((field, 0))
                while let (current, next) = open.popLast() {
                    let needed = reads[ObjectIdentifier(current)]!
                    if next == needed.count {
                        finished[ObjectIdentifier(current)] = true
                        if current.isInteger { try current.scope.checkWhole(current) }
                        continue
                    }
                    open.append((current, next + 1))
                    let read = needed[next]
                    switch finished[ObjectIdentifier(read.field)] {
                    case nil:
                        finished[ObjectIdentifier(read.field)] = false
                        open.append((read.field, 0))
                    case false?:
                        throw current.scope.error(Code.cycle, read.offset, "'\(read.field.name)' needs itself through the elements of a recursive List.")
                    case true?:
                        break
                    }
                }
            }
        }
    }

    // Reference cycles and too deep nesting. A declaration already finished at this depth or deeper holds no error, so
    // the check stays polynomial however often schemas refer to each other. `added` holds, for each schema of the path, the added
    // field the path leaves it through, or nil; an error such a field takes part in stands there, not in the schema.
    private static func checkNesting(
        _ declaration: GesResolvedDeclaration,
        _ path: inout [GesResolvedDeclaration],
        _ added: inout [GesResolvedField?],
        _ visited: inout [ObjectIdentifier: Int]
    ) throws {
        if declaration.kind != .schema { return }
        if let start = path.firstIndex(where: { $0 === declaration }) {
            if let back = firstAdded(added[start...]) { throw back.scope.error(Code.cycle, back.offset, "The added field '\(back.name)' leads back to ':\(back.addedTo)'.") }
            throw declaration.scope.error(Code.cycle, declaration.offset, "Schema '\(declaration.name)' refers to itself.")
        }
        if path.count >= maximumNesting {
            if let deep = firstAdded(added[...]) {
                throw deep.scope.error(Code.cycle, deep.offset, "With the added field '\(deep.name)', ':\(path[0].name)' nests schemas more than \(maximumNesting) levels deep.")
            }
            throw declaration.scope.error(Code.cycle, declaration.offset, "Schema '\(declaration.name)' is nested more than \(maximumNesting) levels deep.")
        }
        if let depth = visited[ObjectIdentifier(declaration)], depth >= path.count { return }
        visited[ObjectIdentifier(declaration)] = path.count
        path.append(declaration)
        added.append(nil)
        for field in declaration.fields {
            added[path.count - 1] = field.addedBy == nil ? nil : field
            for type in field.alternatives { try checkNesting(type, declaration, &path, &added, &visited) }
        }
        path.removeLast()
        added.removeLast()
    }

    private static func firstAdded(_ added: ArraySlice<GesResolvedField?>) -> GesResolvedField? { added.lazy.compactMap { $0 }.first }

    private static func checkNesting(
        _ type: GesResolvedType,
        _ holder: GesResolvedDeclaration,
        _ path: inout [GesResolvedDeclaration],
        _ added: inout [GesResolvedField?],
        _ visited: inout [ObjectIdentifier: Int]
    ) throws {
        if let reference = type.reference { try checkNesting(reference, &path, &added, &visited) }
        // A List with depth in the schema it holds is a limited recursion; where `with` copies it into another schema, it is
        // an ordinary List of the declaring schema.
        if let recursion = type.recursion, recursion === holder { return }
        for alternative in type.element ?? [] { try checkNesting(alternative, holder, &path, &added, &visited) }
    }
}

/// A bound, step or delta range after constants are replaced: a number or a parameter.
@_spi(Syntax) public struct GesResolvedValue: Sendable {
    @_spi(Syntax) public var value = GesSchemaDecimal(0, 0)
    @_spi(Syntax) public var parameter = ""
    var offset = 0

    @_spi(Syntax) public var isParameter: Bool { !parameter.isEmpty }
}

/// A constant of a schema: its kind, Number, Percentage or Quantity, its unit and its exact value.
struct GesResolvedLet {
    var name = ""
    var kind = GesSchemaTypeKind.number
    var unit = GesQuantityUnit.none
    var value = GesSchemaDecimal(0, 0)
    /// A whole unitless value within Int64; any other is a binary64 in base units.
    var integer = false
    var offset = 0
}

@_spi(Syntax) public struct GesResolvedConstraints: Sendable {
    @_spi(Syntax) public var integer = false
    @_spi(Syntax) public var wrapping = false
    @_spi(Syntax) public var lower: GesResolvedValue?
    @_spi(Syntax) public var upper: GesResolvedValue?
    @_spi(Syntax) public var step: GesResolvedValue?
    var delta: GesResolvedValue?

    @_spi(Syntax) public init(integer: Bool = false) { self.integer = integer }
}

@_spi(Syntax) public struct GesResolvedAxis {
    // x, y, z, or the radius of a Disc.
    @_spi(Syntax) public let axis: String
    @_spi(Syntax) public let constraints: GesResolvedConstraints

    // The order of the axes in a block: x, y, z, then the radius.
    @_spi(Syntax) public static func order(_ axis: String) -> Int {
        switch axis {
        case "x": 0
        case "y": 1
        case "z": 2
        default: 3
        }
    }
}

// The identity of one written enclosing tag clause: the schema check collects, over every record that can enclose a field
// of it, which listed tags their Tag t can hold (specs/Schemas.md#dependent-fields).
final class GesTagClause {}

// One `#tag: :Type` pair of an enclosing tag clause: the tag, where it stands, the type as resolved and the record a path
// starts in, the type's schema or the element schema of its List.
@_spi(Syntax) public struct GesResolvedTagStart {
    @_spi(Syntax) public let tag: String
    let offset: Int
    @_spi(Syntax) public let type: GesResolvedType
    @_spi(Syntax) public unowned let start: GesResolvedDeclaration
}

// A resolved type, which the declaration, named type, network or extension it is written in holds. Types name declarations and
// handles that may name them back, a recursive List its own schema or a state a handle of its own type, and Swift frees no circle
// of strong references. So a type names them unowned, and `GesSchemaSet.Names` holds every declaration and handle of its set:
// whatever keeps a declaration, a handle or a type beyond a call also holds these names. Each use of such a link is checked.
//
// The properties linking sets later, here and in the other classes of the resolved layout, are stored apart from the property the
// other modules read. Only linking writes them, before any other module sees the object, so they check no exclusivity; Swift
// honors that attribute only where it compiles the storage, so the inlined getter carries it into Runtime. Without it every
// read there calls the exclusivity check, 5 % of a message check.
@_spi(Syntax) public final class GesResolvedType {
    @_spi(Syntax) public let kind: GesSchemaTypeKind
    @_spi(Syntax) public let unit: GesQuantityUnit
    // Whether the word `unit` stands in place of the unit, in an extension or external declaration.
    var freeUnit = false
    @_spi(Syntax) public let tags: [String]?
    @_spi(Syntax) public let max: Int64?
    @_spi(Syntax) public let element: [GesResolvedType]?
    @_spi(Syntax) public let constraints: GesResolvedConstraints
    @_spi(Syntax) public let axes: [GesResolvedAxis]?
    @_spi(Syntax) public unowned let reference: GesResolvedDeclaration?
    @_spi(Syntax) public let referenceName: String
    // The named tag set a Tag takes its members from, or empty.
    let tagSet: String
    let offset: Int
    // The handle type of a handle, or the key type of a handle Map.
    @exclusivity(unchecked) @usableFromInline unowned var _handle: GesResolvedHandle?
    @_spi(Syntax) public var handle: GesResolvedHandle? {
        @inlinable get { _handle }
        _modify { yield &_handle }
    }
    // A handle written `@Name~`, which carries its version.
    @exclusivity(unchecked) @usableFromInline var _versioned: Bool = false
    @_spi(Syntax) public internal(set) var versioned: Bool {
        @inlinable get { _versioned }
        _modify { yield &_versioned }
    }
    // The projection of a handle written `@Name(:P)`, which it reads; nil without one.
    @exclusivity(unchecked) @usableFromInline unowned var _projection: GesResolvedDeclaration?
    @_spi(Syntax) public var projection: GesResolvedDeclaration? {
        @inlinable get { _projection }
        _modify { yield &_projection }
    }
    // The filtered projection of a handle written `@Name in :P`, whose rule the entry it names passes and which only reading a
    // store checks (SchemaDocumentEntries.swift); nil without one. `when` may restrict it to some records.
    @exclusivity(unchecked) @usableFromInline unowned var _within: GesResolvedDeclaration?
    @_spi(Syntax) public internal(set) var within: GesResolvedDeclaration? {
        @inlinable get { _within }
        _modify { yield &_within }
    }
    // The label of a union alternative, or empty.
    var label = ""
    // The named union of a field, List element or Map value that is that union written by name, on each of its alternatives;
    // empty for a union written in place or one a named union is flattened into.
    var union = ""
    // The named type of one alternative this type was written as, the outermost name where one names another; empty for a
    // type written in place.
    var named = ""
    // The `depth` of a List whose element is the schema that declares it: how many records of it nest; 0 without one.
    @exclusivity(unchecked) @usableFromInline var _depth: Int = 0
    @_spi(Syntax) public internal(set) var depth: Int {
        @inlinable get { _depth }
        _modify { yield &_depth }
    }
    // Whether a List was written `exactly n`: it always holds max elements (specs/Schemas.md#fixed-lists).
    @exclusivity(unchecked) @usableFromInline var _exact: Bool = false
    @_spi(Syntax) public var exact: Bool {
        @inlinable get { _exact }
        _modify { yield &_exact }
    }
    // The form of an id of several values, which this Text holds the canonical text of; nil for any other type.
    @exclusivity(unchecked) @usableFromInline var _idForm: GesIdForm?
    @_spi(Syntax) public internal(set) var idForm: GesIdForm? {
        @inlinable get { _idForm }
        _modify { yield &_idForm }
    }
    // The parts a `:Duration` holds; a date and time type's bounds are counts (specs/Schemas.md#date-and-time).
    @exclusivity(unchecked) @usableFromInline var _durationForm: GesSchemaDurationForm = GesSchemaDurationForm.full
    @_spi(Syntax) public internal(set) var durationForm: GesSchemaDurationForm {
        @inlinable get { _durationForm }
        _modify { yield &_durationForm }
    }

    // Whether a Text was written `untrimmed` (specs/Schemas.md#untrimmed-text).
    @exclusivity(unchecked) @usableFromInline var _untrimmed: Bool = false
    @_spi(Syntax) public internal(set) var untrimmed: Bool {
        @inlinable get { _untrimmed }
        _modify { yield &_untrimmed }
    }

    // Whether a value of the type can hold a Record of an open schema.
    @_spi(Syntax) public var reachesOpen: Bool { reference?.reachesOpen == true || element?.contains(where: \.reachesOpen) == true }
    // The type of a failure's details, one reference, which checks and conversions go through as through the element of a List;
    // nil for any other type and for a failure without details.
    @exclusivity(unchecked) @usableFromInline var _details: [GesResolvedType]?
    @_spi(Syntax) public internal(set) var details: [GesResolvedType]? {
        @inlinable get { _details }
        _modify { yield &_details }
    }
    // Whether a value of the type can hold a failure, itself or at any depth.
    @_spi(Syntax) public var reachesFailure: Bool { kind == .failure || reference?.reachesFailure == true || element?.contains(where: \.reachesFailure) == true }
    // The kind of type a `:Type` holds, and the handle type, schema or named type of `:Type of @Name` or `:Type of :Name`.
    @exclusivity(unchecked) @usableFromInline var _bound: GesSchemaTypeBound = GesSchemaTypeBound.any
    @_spi(Syntax) public internal(set) var bound: GesSchemaTypeBound {
        @inlinable get { _bound }
        _modify { yield &_bound }
    }
    @exclusivity(unchecked) @usableFromInline unowned var _boundHandle: GesResolvedHandle?
    @_spi(Syntax) public internal(set) var boundHandle: GesResolvedHandle? {
        @inlinable get { _boundHandle }
        _modify { yield &_boundHandle }
    }
    @exclusivity(unchecked) @usableFromInline unowned var _boundSchema: GesResolvedDeclaration?
    @_spi(Syntax) public internal(set) var boundSchema: GesResolvedDeclaration? {
        @inlinable get { _boundSchema }
        _modify { yield &_boundSchema }
    }
    @exclusivity(unchecked) @usableFromInline var _boundNamed: String = ""
    @_spi(Syntax) public internal(set) var boundNamed: String {
        @inlinable get { _boundNamed }
        _modify { yield &_boundNamed }
    }
    // The anchor of a dependent field (specs/Schemas.md#dependent-fields) and where its name stands.
    @exclusivity(unchecked) @usableFromInline var _anchor: GesSchemaAnchorKind = GesSchemaAnchorKind.none
    @_spi(Syntax) public internal(set) var anchor: GesSchemaAnchorKind {
        @inlinable get { _anchor }
        _modify { yield &_anchor }
    }
    @exclusivity(unchecked) @usableFromInline var _anchorName: String = ""
    @_spi(Syntax) public internal(set) var anchorName: String {
        @inlinable get { _anchorName }
        _modify { yield &_anchorName }
    }
    var anchorOffset = 0
    @exclusivity(unchecked) @usableFromInline var _roots: [String] = []
    @_spi(Syntax) public internal(set) var roots: [String] {
        @inlinable get { _roots }
        _modify { yield &_roots }
    }
    var rootOffsets: [Int] = []
    @exclusivity(unchecked) @usableFromInline var _relative: Bool = false
    @_spi(Syntax) public internal(set) var relative: Bool {
        @inlinable get { _relative }
        _modify { yield &_relative }
    }
    @exclusivity(unchecked) @usableFromInline var _relativeTo: String = ""
    @_spi(Syntax) public internal(set) var relativeTo: String {
        @inlinable get { _relativeTo }
        _modify { yield &_relativeTo }
    }
    var relativeToOffset = 0
    // The enclosing field of `relative to enclosing g`; empty for plain `relative`, which continues the field's own name.
    @exclusivity(unchecked) @usableFromInline var _enclosing: String = ""
    @_spi(Syntax) public internal(set) var enclosing: String {
        @inlinable get { _enclosing }
        _modify { yield &_enclosing }
    }
    var enclosingOffset = 0
    // The Tag field of `relative to enclosing g or t (...)` and where it stands, with the type each listed tag starts a path
    // at; empty without the clause.
    @exclusivity(unchecked) @usableFromInline var _enclosingTag: String = ""
    @_spi(Syntax) public internal(set) var enclosingTag: String {
        @inlinable get { _enclosingTag }
        _modify { yield &_enclosingTag }
    }
    var enclosingTagOffset = 0
    @exclusivity(unchecked) @usableFromInline var _tagStarts: [GesResolvedTagStart] = []
    @_spi(Syntax) public internal(set) var tagStarts: [GesResolvedTagStart] {
        @inlinable get { _tagStarts }
        _modify { yield &_tagStarts }
    }
    // The written clause these pairs come from, shared by every use of a named type, or nil without the clause.
    var tagClause: GesTagClause?
    // Whether `or first` follows the anchor, so that a value left out stands for the first name, and the closed Tag field t of
    // the own record that `when t (#a, ...)` reads with the tags that make the anchor apply; empty without the clause.
    @exclusivity(unchecked) @usableFromInline var _orFirst: Bool = false
    @_spi(Syntax) public internal(set) var orFirst: Bool {
        @inlinable get { _orFirst }
        _modify { yield &_orFirst }
    }
    @exclusivity(unchecked) @usableFromInline var _when: String = ""
    @_spi(Syntax) public internal(set) var when: String {
        @inlinable get { _when }
        _modify { yield &_when }
    }
    var whenOffset = 0
    @exclusivity(unchecked) @usableFromInline var _whenTags: [GesSchemaWhenTagSyntax] = []
    @_spi(Syntax) public internal(set) var whenTags: [GesSchemaWhenTagSyntax] {
        @inlinable get { _whenTags }
        _modify { yield &_whenTags }
    }
    // The List in the entry that the anchor's handle names, of `name in h.l` and `covering h.l by ...`, which only reading a
    // store checks (SchemaDocumentEntries.swift); nil for an anchor of the own entry.
    @exclusivity(unchecked) @usableFromInline var _entryList: GesSchemaEntryListSyntax?
    @_spi(Syntax) public internal(set) var entryList: GesSchemaEntryListSyntax? {
        @inlinable get { _entryList }
        _modify { yield &_entryList }
    }
    // Whether a field left out still has something to check: `or first`, and a List that covers names of another entry.
    @_spi(Syntax) @inlinable public var readsAbsence: Bool { orFirst || anchor == .covering && entryList != nil }
    // Whether a bare word may stand for a Text or Tag: it names something in the own entry.
    @_spi(Syntax) @inlinable public var takesName: Bool { anchor != .none && entryList == nil }
    // Whether the anchor is checked only after the unions around the value have chosen: `or first` and `when` never choose.
    @_spi(Syntax) @inlinable public var checksLater: Bool { orFirst || !when.isEmpty }
    // The schema a List with depth holds itself through: its element, alone or as the one schema alternative of a union.
    @_spi(Syntax) public var recursion: GesResolvedDeclaration? { depth > 0 ? element?.first { $0.kind == .reference }?.reference : nil }

    @_spi(Syntax) public init(
        kind: GesSchemaTypeKind,
        unit: GesQuantityUnit,
        tags: [String]?,
        max: Int64?,
        element: [GesResolvedType]?,
        constraints: GesResolvedConstraints,
        axes: [GesResolvedAxis]?,
        reference: GesResolvedDeclaration?,
        referenceName: String,
        tagSet: String = "",
        offset: Int
    ) {
        self.kind = kind
        self.unit = unit
        self.tags = tags
        self.max = max
        self.element = element
        self.constraints = constraints
        self.axes = axes
        self.reference = reference
        self.referenceName = referenceName
        self.tagSet = tagSet
        self.offset = offset
    }
}

@_spi(Syntax) public struct GesResolvedField {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let unlabeled: Bool
    @_spi(Syntax) public let alternatives: [GesResolvedType]
    @_spi(Syntax) public let marker: GesSchemaFieldMarker
    let offset: Int
    @_spi(Syntax) public var defaultValue: GesResolvedDefault?
    /// The file that declares the field, whose constants, parameters and positions it uses, also where `with` takes it.
    let scope: GesFileScope
    /// The part of a block the field fills and where its marker stands (specs/Schemas.md#block-forms); a projection takes none.
    @_spi(Syntax) public var block = GesSchemaBlockPart.none
    var blockOffset = 0
    /// The place of the `extend schema` block that adds the field, and the name of the schema it adds it to; nil and empty for a
    /// field its schema declares or takes (specs/Schemas.md#added-fields).
    var addedBy: GesSourceLocation?
    var addedTo = ""
}

/// The fields of one `extend schema :Name with { ... }` block, resolved in its file, and the schema they are added to once every
/// schema has its own fields.
struct GesFieldAddition {
    let target: GesResolvedDeclaration
    let fields: [GesResolvedField]
    let scope: GesFileScope
}

/// The default of a field: an exact number in base units, a Boolean, a tag, the name of a sibling field, or a record literal.
@_spi(Syntax) public struct GesResolvedDefault: Sendable {
    @_spi(Syntax) public var kind = GesSchemaDefaultKind.number
    @_spi(Syntax) public var value = GesSchemaDecimal(0, 0)
    @_spi(Syntax) public var boolean = false
    /// The tag without `#`, the sibling field, or the text of a text literal; for a date and time field its canonical text.
    @_spi(Syntax) public var name = ""
    /// The fields a record literal names, which every copy of the field taken with `with` shares.
    @_spi(Syntax) public var record: GesResolvedRecord?
    var offset = 0
    /// The date and time type a text default of such a field holds, whose value it is; nil for every other default.
    @_spi(Syntax) public var temporal: GesSchemaTypeKind?
}

/// The named fields of a record literal in the field order of its schema, filled once every schema is composed and immutable
/// after loading. Runtime keeps the Map that a left-out field takes in the slot, so that reading and encoding share it; encoding
/// gives every field the Map leaves out its own default.
@_spi(Syntax) public final class GesResolvedRecord: @unchecked Sendable {
    @exclusivity(unchecked) @usableFromInline var _entries: [GesResolvedRecordEntry] = []
    @_spi(Syntax) public internal(set) var entries: [GesResolvedRecordEntry] {
        @inlinable get { _entries }
        _modify { yield &_entries }
    }
    @_spi(Syntax) public let value = GesCacheSlot()
}

/// A field a record literal names, with its default-like value: a number, a Boolean, a tag, a text, or again a record literal.
@_spi(Syntax) public struct GesResolvedRecordEntry {
    @_spi(Syntax) public let field: GesResolvedField
    @_spi(Syntax) public let value: GesResolvedDefault
}

@_spi(Syntax) public final class GesResolvedDeclaration {
    @_spi(Syntax) public let kind: GesSchemaKind
    @_spi(Syntax) public let name: String
    let offset: Int
    let scope: GesFileScope
    let syntax: GesSchemaDeclarationSyntax
    @_spi(Syntax) public let tags: [String]
    /// The fields a value or document may hold: the declared ones, then those that `extend schema` blocks add, in source order.
    @_spi(Syntax) public var fields: [GesResolvedField] = [] {
        didSet { canonicalFieldOrder = fields.indices.sorted { GesText.scalarLess(fields[$0].name, fields[$1].name) } }
    }
    /// The indexes of the fields in the canonical order of a Record's keys, by Unicode scalars; the content hash writes them so.
    @exclusivity(unchecked) @usableFromInline var _canonicalFieldOrder: [Int] = []
    @_spi(Syntax) public private(set) var canonicalFieldOrder: [Int] {
        @inlinable get { _canonicalFieldOrder }
        _modify { yield &_canonicalFieldOrder }
    }
    /// The fields the schema itself declares or takes, without the added ones. A name written in a schema source means one of these,
    /// and the canonical form and hash cover only them, so an added field changes neither (specs/Schemas.md#added-fields).
    @_spi(Syntax) public var declared: [GesResolvedField] { ownFields ?? fields }
    /// The added fields, in source order.
    @_spi(Syntax) public var added: ArraySlice<GesResolvedField> { fields[(ownFields?.count ?? fields.count)...] }
    /// The names an open schema declares, its computed fields included; nil for any other. Every other field of its values is an added one.
    @exclusivity(unchecked) @usableFromInline var _openNames: Set<String>?
    @_spi(Syntax) public internal(set) var openNames: Set<String>? {
        @inlinable get { _openNames }
        _modify { yield &_openNames }
    }
    /// Whether the schema is open or holds an open one at any depth.
    @exclusivity(unchecked) @usableFromInline var _reachesOpen: Bool = false
    @_spi(Syntax) public internal(set) var reachesOpen: Bool {
        @inlinable get { _reachesOpen }
        _modify { yield &_reachesOpen }
    }
    /// Whether a value of the schema can hold a failure at any depth.
    @exclusivity(unchecked) @usableFromInline var _reachesFailure: Bool = false
    @_spi(Syntax) public internal(set) var reachesFailure: Bool {
        @inlinable get { _reachesFailure }
        _modify { yield &_reachesFailure }
    }
    // The declared fields once a block added others; nil while there are none.
    private var ownFields: [GesResolvedField]?
    /// The names of the declared fields in canonical order, whose positions the field operands of transaction verbs are.
    @_spi(Syntax) public var declaredNames: [String] { declared.map(\.name).sorted(by: GesText.scalarLess) }
    var lets: [GesResolvedLet] = []
    /// The schemas it takes with `with`, in declared order, each with its `with`.
    var takes: [(schema: GesResolvedDeclaration, with: GesSchemaWithSyntax)] = []
    @exclusivity(unchecked) @usableFromInline var _members: [GesResolvedDeclaration] = []
    @_spi(Syntax) public internal(set) var members: [GesResolvedDeclaration] {
        @inlinable get { _members }
        _modify { yield &_members }
    }
    /// The head words of a schema with a block form, the tags of its `block word` field; nil without one.
    @exclusivity(unchecked) @usableFromInline var _headWords: [String]?
    @_spi(Syntax) public internal(set) var headWords: [String]? {
        @inlinable get { _headWords }
        _modify { yield &_headWords }
    }
    /// The anchors of dependent fields that neither it nor the records it reaches hold, for an enclosing record or the root
    /// check (specs/Schemas.md#dependent-fields).
    var openAnchors: [GesAnchorNeed] = []
    /// The fields a dependent field names as its roots, so a document gives each of their entries a distinct name.
    @exclusivity(unchecked) @usableFromInline var _rootLists: Set<String> = []
    @_spi(Syntax) public internal(set) var rootLists: Set<String> {
        @inlinable get { _rootLists }
        _modify { yield &_rootLists }
    }
    /// The fields written `computed by`, own and taken, in the order their expressions may read each other.
    @exclusivity(unchecked) @usableFromInline var _computed: [GesResolvedComputed] = []
    @_spi(Syntax) public internal(set) var computed: [GesResolvedComputed] {
        @inlinable get { _computed }
        _modify { yield &_computed }
    }
    @_spi(Syntax) public var isAbstract: Bool { syntax.isAbstract }
    // A packed schema's machine word: the declared width or the smallest of 8, 16, 32 and 64 that holds its bits.
    var isPacked: Bool { syntax.isPacked }
    var packedBits = 0
    var packedWidth = 0
    // A projection's source and, per taken field, the source fields along its path, from the source's root.
    @_spi(Syntax) public var isProjection: Bool { syntax.kind == .projection }
    @exclusivity(unchecked) @usableFromInline var _source: GesResolvedDeclaration?
    @_spi(Syntax) public internal(set) var source: GesResolvedDeclaration? {
        @inlinable get { _source }
        _modify { yield &_source }
    }
    @exclusivity(unchecked) @usableFromInline var _paths: [[GesResolvedField]] = []
    @_spi(Syntax) public internal(set) var paths: [[GesResolvedField]] {
        @inlinable get { _paths }
        _modify { yield &_paths }
    }
    // The checked rule of a filtered projection over its source's fields, a Boolean; nil without `where`.
    @exclusivity(unchecked) @usableFromInline var _filter: GesResolvedComputed?
    @_spi(Syntax) public internal(set) var filter: GesResolvedComputed? {
        @inlinable get { _filter }
        _modify { yield &_filter }
    }
    // Whether this projection or a projection it selects from has a rule.
    @_spi(Syntax) public var isFiltered: Bool { filter != nil || source?.isFiltered == true }
    // The public description, which exists once all declarations are resolved. It holds this declaration, so this side is weak.
    @exclusivity(unchecked) @usableFromInline weak var _schema: GesSchema?
    @_spi(Syntax) public internal(set) var schema: GesSchema? {
        @inlinable get { _schema }
        _modify { yield &_schema }
    }
    // The schema hash of the public description, kept here because the description lives only as long as its set or a
    // schema that refers to it: a host checks model answers by it after the caller dropped the set.
    @exclusivity(unchecked) @usableFromInline var _schemaHash: UInt64 = 0
    @_spi(Syntax) public internal(set) var schemaHash: UInt64 {
        @inlinable get { _schemaHash }
        _modify { yield &_schemaHash }
    }
    var extensionHash: UInt64 = 0

    init(kind: GesSchemaKind, name: String, offset: Int, scope: GesFileScope, syntax: GesSchemaDeclarationSyntax, tags: [String]) {
        self.kind = kind
        self.name = name
        self.offset = offset
        self.scope = scope
        self.syntax = syntax
        self.tags = tags
    }

    func add(_ additions: [GesResolvedField]) {
        ownFields = declared
        fields += additions
    }

    /// Lets go of the declarations it takes or selects from, once its set failed to load: only there they can form a circle.
    func release() {
        takes = []
        source = nil
    }

    // Whether this schema is a projection that narrows the other: the other is its source or a schema its source narrows.
    @_spi(Syntax) public func narrows(_ other: GesResolvedDeclaration) -> Bool {
        var source = self.source
        while let current = source {
            if current === other { return true }
            source = current.source
        }
        return false
    }
}

/// The named unions of a set in declared order, each resolved once in the file that declares it: on its first use, or after
/// the handle types for one that nothing uses. A union that holds itself through others is a cycle.
final class GesNamedUnions {
    private var declared: [(syntax: GesSchemaDeclarationSyntax, scope: GesFileScope)] = []
    // nil while a union is being resolved.
    private var resolved: [String: [GesResolvedType]?] = [:]

    func declare(_ syntax: GesSchemaDeclarationSyntax, _ scope: GesFileScope) { declared.append((syntax, scope)) }

    func resolve(_ name: String, _ all: [String: GesResolvedDeclaration], _ user: GesFileScope, _ offset: Int) throws -> [GesResolvedType] {
        if let known = resolved[name] {
            guard let known else { throw user.error(Code.cycle, offset, "The named type ':\(name)' holds itself.") }
            return known
        }
        let (syntax, scope) = declared.first { $0.syntax.name == name }!
        resolved[name] = .some(nil)
        let types = try scope.resolveNamedUnion(syntax, all)
        resolved[name] = types
        return types
    }

    /// The alternatives of a union already resolved.
    func resolvedTypes(_ name: String) -> [GesResolvedType] { resolved[name]!! }

    func resolveAll(_ all: [String: GesResolvedDeclaration]) throws {
        for (syntax, scope) in declared { _ = try resolve(syntax.name, all, scope, syntax.offset) }
    }
}

/// One source: its constants and parameters, which only its own declarations see.
@_spi(Syntax) public final class GesFileScope {
    private let source: GesSchemaSource
    private let syntax: GesSchemaSourceSyntax
    /// The constants this source sees: its own and, once the set is declared, the shared constants of the other sources.
    private(set) var constants: [String: GesSchemaValueSyntax] = [:]
    /// The constants this source declares, for the first location of a repeated name.
    private var ownConstants: [String: GesSchemaDeclarationSyntax] = [:]
    private var own: [GesResolvedDeclaration] = []
    /// The named tag sets and unions of the set, by name.
    private var tagSets: [String: GesSchemaDeclarationSyntax] = [:]
    private var unions = GesNamedUnions()
    private var ownHandles: [GesResolvedHandle] = []
    private var handles: [String: GesResolvedHandle] = [:]
    var ownExtensions: [GesResolvedExtension] = []
    var ownExternals: [GesResolvedExternal] = []
    /// The external types of the set, which name this scope until it lets go of them.
    var externals = GesExternalNames()
    /// Whether an `extension` or `external` block is being resolved, whose types may name external types and hold one type with
    /// several units.
    var inInterface = false
    /// Whether the source is one of GES's own, which may declare the types of the geometry library under their built-in names.
    let isBuiltin: Bool
    /// The network declarations of this source, resolved once every declaration has its public description.
    private(set) var networkSyntaxes: [GesSchemaDeclarationSyntax] = []
    /// The lets of the schema being resolved, which its fields can name; none while a named union is resolved.
    private var lets: [String: GesResolvedLet] = [:]

    // Whether a named union is being resolved, whose values name no let or parameter.
    private var inNamedUnion = false
    /// Record literals of fields, resolved once every schema is composed, since they name the fields of another schema.
    private var records: [(record: GesResolvedRecord, schema: GesResolvedDeclaration, syntax: GesSchemaDefaultSyntax)] = []
    private(set) var parameters: [String: GesSchemaTypeSyntax] = [:]
    var sourceName: String { source.name }
    /// The module the source names, or empty.
    var module: String { syntax.module }

    init(_ source: GesSchemaSource, _ syntax: GesSchemaSourceSyntax, isBuiltin: Bool) {
        self.source = source
        self.syntax = syntax
        self.isBuiltin = isBuiltin
    }

    func error(_ code: String, _ offset: Int, _ message: String, other: GesSourceLocation? = nil) -> GesSchemaError {
        let (line, column) = GesDocumentSyntax.location(syntax.bytes, offset)
        // An error about a whole declaration reaches through its name, any other over the token it stands at.
        let end =
            offset == syntax.moduleOffset && !module.isEmpty
            ? syntax.moduleEnd : syntax.declarations.first { $0.offset == offset }?.nameEnd ?? GesSchemaPlaces.tokenEnd(syntax.bytes, offset)
        return GesSchemaError(code: code, sourceName: source.name, line: line, column: column, message: message, other: other, end: GesDocumentSyntax.location(syntax.bytes, end))
    }

    /// Where a declaration of this source starts, as the other location of a conflict.
    func location(_ offset: Int) -> GesSourceLocation {
        let (line, column) = GesDocumentSyntax.location(syntax.bytes, offset)
        return GesSourceLocation(sourceName: source.name, line: line, column: column, moduleName: "")
    }

    static func place(_ location: GesSourceLocation) -> String { "\(location.sourceName)(\(location.line ?? 0),\(location.column ?? 0))" }

    /// Makes the shared constants of the other sources visible here; a constant of this source must not shadow one.
    func shareConstants(_ shared: [String: (scope: GesFileScope, declaration: GesSchemaDeclarationSyntax)]) throws {
        for declaration in syntax.declarations where declaration.kind == .constant {
            if let other = shared[declaration.name], other.scope !== self {
                let location = other.scope.location(other.declaration.offset)
                throw error(Code.duplicateName, declaration.offset, "Constant '\(declaration.name)' shadows the shared constant at \(Self.place(location)).", other: location)
            }
        }
        for (name, other) in shared where other.scope !== self { constants[name] = other.declaration.value }
    }

    /// Only GES's own schemas may declare a name that begins with `Ges` and an uppercase letter, so that no project schema
    /// takes the name of a built-in schema or of a runtime type that generated code uses.
    func checkReservedNames() throws {
        if module == "ges" || module.hasPrefix("ges.") { throw error(Code.reservedName, syntax.moduleOffset, "The module '\(module)' belongs to GES.") }
        for declaration in syntax.declarations {
            if declaration.kind == .extension {
                if GesReferenceNames.belongsToGes(declaration.name) { throw error(Code.reservedName, declaration.offset, "The namespace ':\(declaration.name)' belongs to GES.") }
                continue
            }
            if declaration.kind == .constant || declaration.kind == .parameter || declaration.kind == .extend || !Self.isReservedName(declaration.name) { continue }
            let isPlain = declaration.kind == .message || declaration.kind == .messages || declaration.kind == .imports
            let written = declaration.kind == .handle ? "@" + declaration.name : isPlain ? declaration.name : ":" + declaration.name
            throw error(Code.reservedName, declaration.offset, "'\(written)' begins with 'Ges' and an uppercase letter, which only GES's own schemas may use.")
        }
    }

    static func isReservedName(_ name: String) -> Bool {
        let scalars = Array(name.unicodeScalars.prefix(4))
        return scalars.count == 4 && scalars[0] == "G" && scalars[1] == "e" && scalars[2] == "s" && ("A"..."Z").contains(scalars[3])
    }

    func declareNames(
        _ all: inout [String: GesResolvedDeclaration],
        _ messages: inout [String: GesResolvedDeclaration],
        _ ordered: inout [GesResolvedDeclaration],
        _ tagSets: inout [String: GesSchemaDeclarationSyntax],
        _ networks: inout Set<String>,
        _ handles: inout [String: GesResolvedHandle],
        _ orderedHandles: inout [GesResolvedHandle],
        _ shared: inout [String: (scope: GesFileScope, declaration: GesSchemaDeclarationSyntax)],
        _ unions: GesNamedUnions,
        _ extensions: inout GesExtensionNames,
        _ externals: GesExternalNames,
        _ importSets: inout GesImportSet.Names
    ) throws {
        self.externals = externals
        for declaration in syntax.declarations {
            switch declaration.kind {
            case .tagSet:
                if GesSchemaTypeNames.isBuiltIn(declaration.name) {
                    throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is a built-in type.")
                }
                if externals.byName[declaration.name] != nil || all[declaration.name] != nil || networks.contains(declaration.name) || tagSets[declaration.name] != nil {
                    throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is declared twice.")
                }
                tagSets[declaration.name] = declaration
                var members: Set<String> = []
                for tag in declaration.tags where !members.insert(tag).inserted {
                    throw error(Code.duplicateName, declaration.offset, "Tag '#\(tag)' is listed twice.")
                }
            // A named union shares the data namespace with schemas, tag sets and networks.
            case .union:
                if GesSchemaTypeNames.isBuiltIn(declaration.name) {
                    throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is a built-in type.")
                }
                if externals.byName[declaration.name] != nil || all[declaration.name] != nil || networks.contains(declaration.name) || tagSets[declaration.name] != nil {
                    throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is declared twice.")
                }
                tagSets[declaration.name] = declaration
                unions.declare(declaration, self)
            case .network:
                if GesSchemaTypeNames.isBuiltIn(declaration.name) {
                    throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is a built-in type.")
                }
                if externals.byName[declaration.name] != nil || all[declaration.name] != nil || tagSets[declaration.name] != nil || !networks.insert(declaration.name).inserted {
                    throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is declared twice.")
                }
                networkSyntaxes.append(declaration)
            case .handle:
                let handle = GesResolvedHandle(name: declaration.name, offset: declaration.offset, scope: self, syntax: declaration)
                if handles[declaration.name] != nil { throw error(Code.duplicateName, declaration.offset, "Handle type '@\(declaration.name)' is declared twice.") }
                handles[declaration.name] = handle
                orderedHandles.append(handle)
                ownHandles.append(handle)
            case .extension: try declareExtension(declaration, &extensions)
            case .external:
                try declareExternal(declaration, all[declaration.name] != nil || tagSets[declaration.name] != nil || networks.contains(declaration.name))
            case .imports:
                if GesSchemaTypeNames.isBuiltIn(declaration.name) { throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is a built-in type.") }
                if messages[declaration.name] != nil || importSets.byName[declaration.name] != nil {
                    throw error(Code.duplicateName, declaration.offset, "Message, message set or set of imports '\(declaration.name)' is declared twice.")
                }
                importSets.add(GesImportSet(declaration, module: module, sourceName: sourceName))
            // Declares no name; its fields join their schema once all of them are known.
            case .extend: break
            case .constant:
                if let first = ownConstants[declaration.name] {
                    let firstLocation = location(first.offset)
                    throw error(Code.duplicateName, declaration.offset, "Constant '\(declaration.name)' is declared twice, first at \(Self.place(firstLocation)).", other: firstLocation)
                }
                if declaration.isShared, let other = shared[declaration.name] {
                    let location = other.scope.location(other.declaration.offset)
                    throw error(Code.duplicateName, declaration.offset, "Shared constant '\(declaration.name)' is declared twice, first at \(Self.place(location)).", other: location)
                }
                ownConstants[declaration.name] = declaration
                constants[declaration.name] = declaration.value
                if declaration.isShared { shared[declaration.name] = (self, declaration) }
            case .parameter:
                if parameters[declaration.name] != nil { throw error(Code.duplicateName, declaration.offset, "Parameter '\(declaration.name)' is declared twice.") }
                parameters[declaration.name] = declaration.type
            default:
                let kind: GesSchemaKind = declaration.kind == .schema || declaration.kind == .projection ? .schema : declaration.kind == .message ? .message : .messages
                let resolved = GesResolvedDeclaration(kind: kind, name: declaration.name, offset: declaration.offset, scope: self, syntax: declaration, tags: declaration.tags)
                if GesSchemaTypeNames.isBuiltIn(declaration.name) {
                    throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is a built-in type.")
                }
                // Messages, message sets and sets of imports share one namespace; schemas, tag sets and networks the other.
                if kind != .schema {
                    if messages[declaration.name] != nil || importSets.byName[declaration.name] != nil {
                        throw error(Code.duplicateName, declaration.offset, "Message or message set '\(declaration.name)' is declared twice.")
                    }
                    messages[declaration.name] = resolved
                } else {
                    if externals.byName[declaration.name] != nil || all[declaration.name] != nil || tagSets[declaration.name] != nil || networks.contains(declaration.name) {
                        throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is declared twice.")
                    }
                    all[declaration.name] = resolved
                }
                ordered.append(resolved)
                own.append(resolved)
            }
        }
    }

    /// Makes the named tag sets and unions of every source of the set visible here.
    func shareNames(_ tagSets: [String: GesSchemaDeclarationSyntax], _ unions: GesNamedUnions) {
        self.tagSets = tagSets
        self.unions = unions
    }

    // A handle type's state, when it has one, is a declared, non-abstract schema; the root of a type attached to or keyed by one
    // is a handle type without a root itself; its id, part and revision are resolved like field types, without lets.
    func resolveHandles(_ all: [String: GesResolvedDeclaration], _ handles: [String: GesResolvedHandle]) throws {
        self.handles = handles
        lets.removeAll()
        for handle in ownHandles {
            let syntax = handle.syntax
            try refuseExternal(syntax.state, syntax.stateOffset)
            if syntax.state.isEmpty {
                handle.state = nil
            } else {
                guard let state = all[syntax.state], state.kind == .schema else {
                    throw error(Code.invalidHandle, syntax.stateOffset, "The state of '@\(handle.name)', ':\(syntax.state)', is no declared schema.")
                }
                if state.isAbstract { throw error(Code.invalidHandle, syntax.stateOffset, "The state of '@\(handle.name)', ':\(syntax.state)', is abstract.") }
                handle.state = state
            }
            if syntax.version == .gesHash && handle.state == nil {
                throw error(Code.invalidHandle, syntax.versionOffset, "'@\(handle.name)' has no state, whose content hash 'hash(#ges)' would be its version.")
            }
            if !syntax.root.isEmpty {
                let root = try self.handle(syntax.root, syntax.rootOffset)
                if !root.syntax.root.isEmpty {
                    throw error(Code.invalidHandle, syntax.rootOffset, "'@\(syntax.root)' has a root itself; a root has none.")
                }
                handle.root = root
            }
            if handle.isLease { try resolveLease(handle) }
            if syntax.onRemoveOffset > 0 {
                if syntax.form != .keyed {
                    let problem = syntax.form == .attached ? "is attached to its root and always removed with it" : "has no root"
                    throw error(Code.invalidHandle, syntax.onRemoveOffset, "Only a type keyed by a root has 'on remove'; '@\(handle.name)' \(problem).")
                }
                if syntax.onRemove != .keep && (handle.state == nil || handle.root!.syntax.state.isEmpty) {
                    let stateless = handle.state == nil ? handle.name : handle.root!.name
                    throw error(Code.invalidHandle, syntax.onRemoveOffset, "'@\(stateless)' has no state, so its entries are not stored and 'on remove' can only keep.")
                }
            }
            if let revision = syntax.revision { handle.revision = try resolveRevision(revision, all) }
            guard let idSyntax = syntax.id else { continue }
            let id = try resolveHandleKey(idSyntax, all, syntax.root.isEmpty ? "id" : "part")
            handle.id = id
            if id.kind == .number {
                for bound in [id.constraints.lower!, id.constraints.upper!] {
                    if bound.isParameter { throw error(Code.invalidHandle, bound.offset, "A handle type's bounds are literals or constants, never parameters.") }
                    if bound.value.exponent + String(bound.value.significand.magnitude).count > 18 {
                        throw error(Code.invalidHandle, bound.offset, "An integer id or part lies within 18 digits.")
                    }
                }
            }
        }
    }

    // The shortest and longest `idle` time and the longest `grace` time of a lease type, in microseconds: 10s, 24h and 1h.
    private static let minimumIdleMicroseconds: Int64 = 10_000_000
    private static let maximumIdleMicroseconds: Int64 = 86_400_000_000
    private static let maximumGraceMicroseconds: Int64 = 3_600_000_000

    // A lease type and the type it leases both have a state, a type has at most one lease type, and the times lie in their bounds.
    private func resolveLease(_ handle: GesResolvedHandle) throws {
        let syntax = handle.syntax
        let root = handle.root!
        if handle.state == nil {
            throw error(Code.invalidHandle, syntax.rootOffset, "'@\(handle.name)' has no state; that of a lease type is the record its owner gives the holder.")
        }
        if root.syntax.state.isEmpty { throw error(Code.invalidHandle, syntax.rootOffset, "'@\(root.name)' has no state, so it has no entries to lease.") }
        if root.leased { throw error(Code.invalidHandle, syntax.rootOffset, "'@\(root.name)' has two lease types; a type has at most one.") }
        root.leased = true
        let idle = try microseconds(syntax.idle!, "The idle time of a lease", Code.invalidHandle, Self.maximumIdleMicroseconds)
        if idle.down < Self.minimumIdleMicroseconds || idle.up > Self.maximumIdleMicroseconds {
            throw error(Code.invalidHandle, syntax.idle!.offset, "The idle time of a lease lies between 10s and 86400s.")
        }
        handle.idleMicroseconds = idle.up
        guard let written = syntax.grace else { return }
        let grace = try microseconds(written, "The grace time of a lease", Code.invalidHandle, Self.maximumGraceMicroseconds)
        if grace.down < 0 || grace.up > Self.maximumGraceMicroseconds {
            throw error(Code.invalidHandle, written.offset, "The grace time of a lease lies between 0s and 3600s.")
        }
        handle.graceMicroseconds = grace.up
    }

    // An id or part as written, or a named type whose single alternative is one, through other named types too; it resolves to
    // that alternative, so the canonical form, hash and wire are those of the type written in place. An id may be a List or a
    // schema as well, whose form waits for the fields of every schema.
    private func resolveHandleKey(_ syntax: GesSchemaTypeSyntax, _ all: [String: GesResolvedDeclaration], _ role: String) throws -> GesResolvedType {
        if syntax.kind != .reference { return try resolveType(syntax, all) }
        try refuseExternal(syntax.name, syntax.offset)
        if !isNamedType(syntax.name), role == "id", let schema = all[syntax.name], schema.kind == .schema {
            return GesResolvedType(
                kind: .reference,
                unit: .none,
                tags: nil,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: schema,
                referenceName: syntax.name,
                offset: syntax.offset
            )
        }
        guard isNamedType(syntax.name) else { throw error(Code.invalidHandle, syntax.offset, GesSchemaSourceReader.handleKeyRule(role)) }
        let alternatives = try unions.resolve(syntax.name, all, self, syntax.offset)
        guard alternatives.count == 1, Self.isHandleKey(alternatives[0]) || role == "id" && Self.holdsValues(alternatives[0]) else {
            throw error(Code.invalidHandle, syntax.offset, GesSchemaSourceReader.handleKeyRule(role))
        }
        return try resolveType(syntax, all)
    }

    private static func holdsValues(_ type: GesResolvedType) -> Bool { type.kind == .list || type.kind == .reference }

    // Replaces an id of several values by the Text it is, of the longest canonical text, with its form.
    func resolveIdForm(_ handle: GesResolvedHandle) throws {
        let type = handle.id!
        if !Self.holdsValues(type) { return }
        if let record = type.reference, record.syntax.isOpen {
            throw error(Code.invalidExtend, type.offset, "The id of '@\(handle.name)' cannot be ':\(record.name)', which is open; an added field would change the text of every id.")
        }
        if let reason = GesIdForm.refusal(type) { throw error(Code.invalidHandle, type.offset, "The id of '@\(handle.name)' cannot be this type: \(reason).") }
        let (nodes, infos) = try GesSchemaBinder.bindId(self, type)
        let form = GesIdForm(type.reference?.name ?? "", nodes, infos, GesSchemaCanonical.idForm(type))
        if form.maxLength > GesIdForm.largestLength {
            throw error(Code.invalidHandle, type.offset, "The longest text of an id of '@\(handle.name)' has \(form.maxLength) bytes, more than \(GesIdForm.largestLength).")
        }
        let text = GesResolvedType(
            kind: .text,
            unit: .none,
            tags: nil,
            max: form.maxLength,
            element: nil,
            constraints: GesResolvedConstraints(),
            axes: nil,
            reference: nil,
            referenceName: "",
            offset: type.offset
        )
        text.idForm = form
        text.named = type.named
        handle.id = text
    }

    private static func isHandleKey(_ type: GesResolvedType) -> Bool {
        switch type.kind {
        case .number:
            let constraints = type.constraints
            return constraints.integer && !constraints.wrapping && constraints.lower != nil && constraints.upper != nil && constraints.step == nil && constraints.delta == nil
        case .text: return type.max != nil
        default: return false
        }
    }

    // The type name that tells union alternatives apart (specs/Schemas.md#rules): for a Quantity with its unit, and a named tag
    // set is a Tag. `@Name` and `@Name~` share their name, so one union never holds both. A document checks the types its
    // dependent alternatives select by the same name.
    @_spi(Syntax) public static func alternativeKey(_ type: GesResolvedType) -> String {
        switch type.kind {
        case .reference, .external: ":" + type.referenceName
        case .handle: "@" + type.referenceName
        default: GesSchemaType.alternativeTypeName(type.kind, "", type.unit, byUnit: true)
        }
    }

    // The key of an alternative in an extension or external declaration, which nothing encodes: every type with a unit is told
    // apart by it, and the word `unit` is one of its own.
    private static func interfaceKey(_ type: GesResolvedType) -> String {
        switch type.kind {
        case .quantity, .point, .vector, .box, .poly, .disc:
            type.freeUnit ? type.kind.rawValue + "(unit)" : type.unit == .none ? type.kind.rawValue : type.kind.rawValue + "(\(type.unit.rawValue))"
        default: alternativeKey(type)
        }
    }

    // Whether a name is a named type, `type :Name as ...`, rather than a tag set or another declaration.
    private func isNamedType(_ name: String) -> Bool { !name.isEmpty && tagSets[name]?.kind == .union }

    // `revision` is an integer Number without a range, `revision max n` one between 0 and n, whose maximum lies within 18 digits.
    private func resolveRevision(_ revision: GesSchemaTypeSyntax, _ all: [String: GesResolvedDeclaration]) throws -> GesResolvedType {
        let type = try resolveType(revision, all)
        if let upper = type.constraints.upper {
            if upper.isParameter { throw error(Code.invalidHandle, upper.offset, "A revision's maximum is a literal or a constant, never a parameter.") }
            if upper.value.significand <= 0 || upper.value.exponent < 0 || upper.value.exponent + String(upper.value.significand.magnitude).count > 18 {
                throw error(Code.invalidHandle, upper.offset, "A revision's maximum is a positive integer within 18 digits.")
            }
        }
        return type
    }

    @_spi(Syntax) public func handle(_ name: String, _ offset: Int) throws -> GesResolvedHandle {
        guard let handle = handles[name] else { throw error(Code.unknownName, offset, "Handle type '@\(name)' is not declared.") }
        return handle
    }

    func resolve(_ all: [String: GesResolvedDeclaration], _ messages: [String: GesResolvedDeclaration]) throws {
        for declaration in own {
            let syntax = declaration.syntax
            if declaration.kind == .messages {
                var seen: Set<String> = []
                for (index, name) in syntax.members.enumerated() {
                    if !seen.insert(name).inserted { throw error(Code.duplicateName, syntax.memberOffsets[index], "Message '\(name)' is listed twice.") }
                    guard let member = messages[name], member.kind == .message else {
                        let message = messages[name] == nil ? "Message '\(name)' is not declared." : "'\(name)' is a message set; a set lists messages."
                        throw error(Code.unknownName, syntax.memberOffsets[index], message)
                    }
                    declaration.members.append(member)
                }
            }
            var tags: Set<String> = []
            for tag in syntax.tags where !tags.insert(tag).inserted { throw error(Code.duplicateName, syntax.offset, "Tag '#\(tag)' is listed twice.") }
            var names: Set<String> = []
            // A set's parameter cannot be named `message`, which the set's value names the carried message by.
            if declaration.kind == .messages { names.insert(GesSchemaSet.messageLabel) }
            declaration.lets = try resolveLets(syntax, &names)
            var recursive = false
            for (index, field) in syntax.fields.enumerated() {
                if !names.insert(field.name).inserted {
                    let message =
                        declaration.kind == .messages && field.name == GesSchemaSet.messageLabel
                        ? "A parameter of '\(declaration.name)' cannot be named '\(GesSchemaSet.messageLabel)', which names the carried message."
                        : "'\(field.name)' is declared twice in '\(declaration.name)'."
                    throw error(Code.duplicateName, field.offset, message)
                }
                let resolved = try resolveField(field, index, declaration.kind, all)
                declaration.fields.append(resolved)
                try checkDepth(field.alternatives, resolved.alternatives, declaration, top: true)
                if resolved.alternatives[0].depth == 0 { continue }
                if syntax.isOpen { throw error(Code.invalidExtend, field.alternatives[0].depthOffset, "A schema with a List with depth is not open.") }
                if recursive { throw error(Code.invalidConstraint, field.alternatives[0].depthOffset, "A schema holds at most one List with depth.") }
                recursive = true
            }
            if declaration.kind != .schema { try resolveArgumentDefaults(declaration) }
        }
        // A declaration holds its scope, so the scope lets go of them once they are resolved; the party values of a network
        // still name tag sets and named types, so a file that declares some keeps the names until its networks are
        // resolved, and its external types and extensions, which are resolved next, need them too.
        own = []
        if !resolvesParties && !declaresInterface && !extendsSchemas { releaseNames() }
        lets = [:]
    }

    // Whether the file declares extensions or external types, whose types still name tag sets and named types.
    var declaresInterface: Bool { !ownExtensions.isEmpty || !ownExternals.isEmpty }

    // Whether an `extend schema` block of the file adds fields, whose types still name tag sets and named types.
    private var extendsSchemas: Bool { syntax.declarations.contains { $0.kind == .extend } }

    /// Resolves the fields of the `extend schema` blocks in their own file, whose constants they use, and finds the schemas they
    /// extend.
    func resolveExtends(_ all: [String: GesResolvedDeclaration], _ additions: inout [GesFieldAddition]) throws {
        for syntax in syntax.declarations where syntax.kind == .extend {
            try refuseExternal(syntax.name, syntax.targetOffset)
            guard let target = all[syntax.name] else { throw error(Code.unknownName, syntax.targetOffset, "Schema '\(syntax.name)' is not declared.") }
            if !target.syntax.isOpen {
                let declared = target.scope.location(target.offset)
                let message =
                    target.isProjection
                    ? "':\(syntax.name)' is a projection, which is never extended; extend its source."
                    : "':\(syntax.name)' is not open; only an 'open schema' takes added fields, and it is declared at \(Self.place(declared))."
                throw error(Code.invalidExtend, syntax.targetOffset, message, other: declared)
            }
            let location = location(syntax.offset)
            var fields: [GesResolvedField] = []
            for (index, written) in syntax.fields.enumerated() {
                var field = try resolveField(written, index, .schema, all)
                try checkDepth(written.alternatives, field.alternatives, target, top: true)
                if field.alternatives[0].depth > 0 { throw error(Code.invalidExtend, written.alternatives[0].depthOffset, "An added field makes no schema recursive.") }
                field.addedBy = location
                field.addedTo = target.name
                fields.append(field)
            }
            additions.append(GesFieldAddition(target: target, fields: fields, scope: self))
        }
        if extendsSchemas && !resolvesParties && !declaresInterface { releaseNames() }
    }

    /// Adds the fields of a block to its complete schema: each name is new there, and the later of two blocks is wrong.
    func addFields(_ addition: GesFieldAddition) throws {
        let target = addition.target
        for (index, field) in addition.fields.enumerated() {
            let first = target.fields.first { $0.name == field.name } ?? addition.fields[..<index].first { $0.name == field.name }
            var other = first.map { $0.scope.location($0.offset) }
            if other == nil { other = target.computed.first { $0.name == field.name }.map { $0.scope.location($0.offset) } }
            if other == nil { other = target.lets.first { $0.name == field.name }.map { target.scope.location($0.offset) } }
            guard let other else { continue }
            let kind = first?.addedBy == nil ? "declared" : "added"
            throw error(Code.duplicateName, field.offset, "':\(target.name)' already has '\(field.name)', \(kind) at \(Self.place(other)).", other: other)
        }
        target.add(addition.fields)
    }

    // Whether a network of the file declares party values, which still name tag sets and named types.
    var resolvesParties: Bool { networkSyntaxes.contains { !$0.parties.isEmpty } }

    /// Lets go of the tag sets and named types the file's declarations resolve against.
    func releaseNames() {
        tagSets = [:]
        unions = GesNamedUnions()
    }

    /// Lets go of everything that holds this scope itself, once the set is loaded or its load failed.
    func releaseDeclarations() {
        own = []
        ownHandles = []
        handles = [:]
        ownExtensions = []
        ownExternals = []
        externals = GesExternalNames()
        records = []
        lets = [:]
        releaseNames()
    }

    /// A let is a literal or a file constant. Its name differs from the fields and other lets of its schema and from the
    /// parameters of its file, since a bound names either.
    private func resolveLets(_ syntax: GesSchemaDeclarationSyntax, _ names: inout Set<String>) throws -> [GesResolvedLet] {
        lets = [:]
        var result: [GesResolvedLet] = []
        for declared in syntax.lets {
            if !names.insert(declared.name).inserted { throw error(Code.duplicateName, declared.offset, "'\(declared.name)' is declared twice in '\(syntax.name)'.") }
            if parameters[declared.name] != nil { throw error(Code.duplicateName, declared.offset, "'\(declared.name)' is a parameter of this file.") }
            var literal = declared.value
            if !literal.constant.isEmpty {
                guard let constant = constants[literal.constant] else {
                    throw error(Code.unknownName, declared.value.offset, "Constant '$\(declared.value.constant)' is neither declared in this file nor shared.")
                }
                literal = constant
            }
            let kind: GesSchemaTypeKind = literal.isPercent ? .percentage : literal.unit != .none ? .quantity : .number
            var resolved = GesResolvedLet(name: declared.name, kind: kind, unit: literal.unit, value: literal.value, offset: declared.offset)
            resolved.integer = try GesSchemaBinder.checkLet(self, resolved)
            result.append(resolved)
            lets[declared.name] = resolved
        }
        return result
    }

    /// Copies the fields that `with` takes in place, after every schema it takes is composed, then resolves the defaults,
    /// which may name a taken field. The taken fields keep their file and their defaults, unless `all optional` drops them.
    func compose(_ declaration: GesResolvedDeclaration, _ all: [String: GesResolvedDeclaration]) throws {
        let own = declaration.fields
        var merged: [GesResolvedField] = []
        var origins: [Int] = []
        var takes: [(schema: GesResolvedDeclaration, with: GesSchemaWithSyntax)] = []
        for index in 0...own.count {
            for with in declaration.syntax.withs where with.position == index {
                let source = all[with.name]!
                takes.append((source, with))
                for (excluded, name) in with.without.enumerated()
                where !source.fields.contains(where: { $0.name == name }) && !source.computed.contains(where: { $0.name == name }) {
                    throw error(Code.unknownName, with.withoutOffsets[excluded], "'\(name)' is no field of '\(source.name)'.")
                }
                for field in source.fields where !with.without.contains(field.name) {
                    var marker = field.marker
                    if with.allOptional {
                        marker = field.alternatives.count > 1 && field.alternatives.contains(where: { $0.kind == .nothing }) ? .none : .optional
                    }
                    merged.append(
                        GesResolvedField(
                            name: field.name,
                            unlabeled: field.unlabeled,
                            alternatives: field.alternatives,
                            marker: marker,
                            offset: field.offset,
                            defaultValue: with.allOptional ? nil : field.defaultValue,
                            scope: field.scope,
                            block: field.block,
                            blockOffset: field.blockOffset
                        )
                    )
                    origins.append(with.offset)
                }
            }
            if index == own.count { break }
            merged.append(own[index])
            origins.append(-1)
        }
        var names = Set(declaration.lets.map(\.name))
        for (index, field) in merged.enumerated() {
            let offset = origins[index] >= 0 ? origins[index] : field.offset
            if !names.insert(field.name).inserted { throw error(Code.duplicateName, offset, "'\(field.name)' is declared twice in '\(declaration.name)'.") }
            if field.marker == .key && index != 0 {
                throw error(Code.invalidKey, offset, "A key is the first field of a schema, an integer, a Tag or a Text, without delta within or a union.")
            }
        }
        for (index, field) in merged.enumerated() where origins[index] >= 0 {
            if let fallback = field.defaultValue, fallback.kind == .field, !merged.contains(where: { $0.name == fallback.name }) {
                throw error(Code.invalidDefault, origins[index], "'\(field.name)' defaults to '\(fallback.name)', which 'without' leaves out.")
            }
        }
        try composeBlock(declaration, merged, origins)
        declaration.fields = merged
        declaration.takes = takes
        declaration.computed = try Self.declareComputed(declaration, computedEntries(declaration, all), &names)
        lets = Dictionary(uniqueKeysWithValues: declaration.lets.map { ($0.name, $0) })
        defer { lets = [:] }
        try resolveDefaults(declaration)
    }

    // Copies the fields a projection takes from its composed source along their paths (specs/Schemas.md#projections). A
    // field keeps its type, file and marker; a path through an optional Record makes it optional without default, a key
    // stays one only when taken bare, and a sibling default only when the sibling is taken bare too.
    func composeProjection(_ declaration: GesResolvedDeclaration) throws {
        let source = declaration.source!
        let syntax = declaration.syntax
        let taken =
            syntax.takesAll
            ? source.fields.map { GesSchemaTakenSyntax(name: $0.name, path: [$0.name], offset: syntax.stateOffset, pathOffsets: [syntax.stateOffset]) }
            : syntax.taken
        var fields: [GesResolvedField] = []
        var paths: [[GesResolvedField]] = []
        var names: Set<String> = []
        for (index, entry) in taken.enumerated() {
            if !names.insert(entry.name).inserted { throw error(Code.invalidProjection, entry.offset, "'\(entry.name)' is taken twice by '\(declaration.name)'.") }
            var holder = source
            var path: [GesResolvedField] = []
            var throughOptional = false
            for (segment, name) in entry.path.enumerated() {
                let offset = entry.pathOffsets[segment]
                guard let field = holder.fields.first(where: { $0.name == name }) else {
                    throw error(
                        Code.invalidProjection,
                        offset,
                        holder.computed.contains { $0.name == name } ? "'\(name)' of '\(holder.name)' is computed; a projection takes stored fields." : "'\(name)' is no field of '\(holder.name)'."
                    )
                }
                path.append(field)
                if segment == entry.path.count - 1 { break }
                guard field.alternatives.count == 1, field.alternatives[0].kind == .reference, let record = field.alternatives[0].reference else {
                    throw error(Code.invalidProjection, entry.pathOffsets[segment + 1], "'\(name)' of '\(holder.name)' is no Record, so a path cannot continue through it.")
                }
                throughOptional = throughOptional || field.marker == .optional
                holder = record
            }
            let last = path[path.count - 1]
            if last.alternatives.contains(where: { $0.depth > 0 }) {
                throw error(Code.invalidProjection, entry.pathOffsets[path.count - 1], "'\(last.name)' is a recursive List, which a projection does not take.")
            }
            let bare = path.count == 1 && entry.path[0] == entry.name
            var marker = last.marker
            if marker == .key {
                if !bare {
                    marker = .none
                } else if index != 0 {
                    throw error(Code.invalidKey, entry.offset, "A key is the first field of a schema, an integer, a Tag or a Text, without delta within or a union.")
                }
            }
            if throughOptional {
                marker = last.alternatives.count > 1 && last.alternatives.contains(where: { $0.kind == .nothing }) ? .none : .optional
            }
            fields.append(
                GesResolvedField(
                    name: entry.name,
                    unlabeled: last.unlabeled,
                    alternatives: last.alternatives,
                    marker: marker,
                    offset: last.offset,
                    defaultValue: throughOptional ? nil : last.defaultValue,
                    scope: last.scope
                )
            )
            paths.append(path)
        }
        for (index, field) in fields.enumerated() {
            if let fallback = field.defaultValue, fallback.kind == .field,
                paths[index].count != 1 || !taken.contains(where: { $0.name == fallback.name && $0.path == [fallback.name] })
            {
                throw error(Code.invalidDefault, taken[index].offset, "'\(field.name)' defaults to '\(fallback.name)', which '\(declaration.name)' does not take under its name.")
            }
        }
        declaration.fields = fields
        declaration.paths = paths
    }

    /// The computed fields in written order: own ones, and those of a schema taken by `with` where the `with` stands, without
    /// the names it leaves out; `all optional` makes taken numbers optional.
    private func computedEntries(_ declaration: GesResolvedDeclaration, _ all: [String: GesResolvedDeclaration]) -> [GesResolvedComputed] {
        var entries: [GesResolvedComputed] = []
        let syntax = declaration.syntax
        var withIndex = 0
        var ownIndex = 0
        while withIndex < syntax.withs.count || ownIndex < syntax.computed.count {
            if ownIndex == syntax.computed.count || (withIndex < syntax.withs.count && syntax.withs[withIndex].sequence < syntax.computed[ownIndex].sequence) {
                let with = syntax.withs[withIndex]
                withIndex += 1
                for taken in all[with.name]!.computed where !with.without.contains(taken.name) {
                    entries.append(
                        GesResolvedComputed(
                            name: taken.name,
                            kind: taken.kind,
                            unit: taken.unit,
                            isInteger: taken.isInteger,
                            isOptional: taken.isOptional || (with.allOptional && taken.kind != .boolean),
                            offset: taken.offset,
                            scope: taken.scope,
                            syntax: taken.syntax,
                            lets: taken.lets
                        )
                    )
                }
                continue
            }
            let field = syntax.computed[ownIndex]
            ownIndex += 1
            entries.append(
                GesResolvedComputed(
                    name: field.name,
                    kind: field.alternatives[0].kind,
                    unit: field.alternatives[0].unit,
                    isInteger: field.alternatives[0].constraints.integer,
                    isOptional: field.marker == .optional,
                    offset: field.offset,
                    scope: self,
                    syntax: field,
                    lets: declaration.lets
                )
            )
        }
        return entries
    }

    /// A default is a number, a Boolean or a tag of the field's single type, or a sibling field of the same type whose value it
    /// takes; chains resolve in dependency order and must not form a cycle.
    /// An argument default is a literal number or constant, a Boolean, a tag of the argument's single type or the empty List
    /// or Map; it fills a missing argument in a lenient read, so a defaulted argument is required on the wire. A set's
    /// parameters follow the same rules.
    private func resolveArgumentDefaults(_ declaration: GesResolvedDeclaration) throws {
        for (index, field) in declaration.syntax.fields.enumerated() {
            guard let written = field.defaultValue else { continue }
            let resolved = declaration.fields[index]
            // `[:]` is the empty Map here, never a record literal.
            let emptyMap = written.record?.isEmpty == true && resolved.alternatives[0].kind == .map
            if !(written.value?.name ?? "").isEmpty || (written.record != nil && !emptyMap) {
                throw error(Code.invalidDefault, written.offset, "An argument default is a literal or a constant.")
            }
            if resolved.marker == .optional { throw error(Code.invalidDefault, written.offset, "An argument is optional or has a default, not both.") }
            if resolved.alternatives.count != 1 { throw error(Code.invalidDefault, written.offset, "A union argument takes no default.") }
            declaration.fields[index].defaultValue = try resolveDefault(resolved.alternatives[0], written)
        }
    }

    private func resolveDefaults(_ declaration: GesResolvedDeclaration) throws {
        for field in declaration.syntax.fields {
            guard let written = field.defaultValue else { continue }
            let index = declaration.fields.firstIndex { $0.name == field.name && $0.scope === self && $0.offset == field.offset }!
            let resolved = declaration.fields[index]
            if resolved.marker == .key { throw error(Code.invalidDefault, written.offset, "A key takes no default.") }
            if resolved.alternatives.contains(where: { $0.anchor != .none }) {
                throw error(Code.invalidDefault, written.offset, "A dependent field takes no default; its anchor decides its values.")
            }
            let name = written.value?.name ?? ""
            if !name.isEmpty && declaration.computed.contains(where: { $0.name == name }) {
                throw error(Code.invalidDefault, written.offset, "'\(name)' is computed; a default names a stored field.")
            }
            if !name.isEmpty, let sibling = declaration.fields.first(where: { $0.name == name }) {
                guard let type = GesSchemaCanonical.defaultType(resolved.alternatives) else {
                    throw error(Code.invalidDefault, written.offset, "The type of '\(resolved.name)' belongs to it alone, as a union, Flags or a closed Tag written in place does; a tag set can be shared.")
                }
                if type != GesSchemaCanonical.defaultType(sibling.alternatives) { throw error(Code.invalidDefault, written.offset, "'\(name)' has another type than '\(resolved.name)'.") }
                if (sibling.marker == .optional) != (resolved.marker == .optional) {
                    throw error(Code.invalidDefault, written.offset, "A field and the field it defaults to are both optional or both not.")
                }
                declaration.fields[index].defaultValue = GesResolvedDefault(kind: .field, name: name, offset: written.offset)
                continue
            }
            if !name.isEmpty && lets[name] == nil { throw error(Code.unknownName, written.value!.offset, "'\(name)' is neither a field nor a let of '\(declaration.name)'.") }
            if resolved.marker == .optional { throw error(Code.invalidDefault, written.offset, "An optional field takes its default only from another optional field.") }
            if resolved.alternatives.count != 1 { throw error(Code.invalidDefault, written.offset, "A union takes its default only from another field.") }
            declaration.fields[index].defaultValue = try resolveDefault(resolved.alternatives[0], written)
        }
        for field in declaration.fields {
            var seen: Set<String> = []
            var current = field
            while let fallback = current.defaultValue, fallback.kind == .field {
                if !seen.insert(current.name).inserted { throw error(Code.cycle, field.defaultValue!.offset, "The defaults of '\(field.name)' form a cycle.") }
                current = declaration.fields.first { $0.name == fallback.name }!
            }
        }
    }

    private func resolveDefault(_ type: GesResolvedType, _ written: GesSchemaDefaultSyntax) throws -> GesResolvedDefault {
        switch type.kind {
        // A fixed List fills its missing elements with the default of its single element type.
        case .list where type.exact:
            guard let element = type.element, element.count == 1 else { throw error(Code.invalidDefault, written.offset, "A fixed List takes its default for its single element type.") }
            return try resolveDefault(element[0], written)
        case .boolean where written.boolean != nil:
            return GesResolvedDefault(kind: .boolean, boolean: written.boolean!, offset: written.offset)
        case .tag where written.tag != nil:
            let tag = written.tag!
            if let tags = type.tags, !tags.contains(tag) { throw error(Code.invalidDefault, written.offset, "'#\(tag)' is no tag of the field.") }
            if let max = type.max, tag.utf8.count > max { throw error(Code.invalidDefault, written.offset, "'#\(tag)' is longer than \(max) bytes.") }
            return GesResolvedDefault(kind: .tag, name: tag, offset: written.offset)
        // A text literal fits the field's maximum in UTF-8 bytes; a dependent Text takes none, since its anchor decides it.
        case .text where written.text != nil && type.anchor == .none:
            let text = written.text!
            if let longest = type.max, text.utf8.count > longest { throw error(Code.invalidDefault, written.offset, "The text default is longer than \(longest) bytes.") }
            return GesResolvedDefault(kind: .text, name: text, offset: written.offset)
        case let temporal where temporal.isTemporal && written.text != nil:
            return try temporalDefault(type, written.text!, written.offset)
        case .number, .percentage, .quantity:
            guard let value = written.value else { break }
            let resolved = try resolveValue(value, type.unit, type.kind == .percentage, bound: false)!
            try GesSchemaBinder.checkDefault(self, type.constraints, resolved.value, written.offset, nil)
            return GesResolvedDefault(kind: .number, value: resolved.value, offset: written.offset)
        case .reference where written.record != nil:
            let record = GesResolvedRecord()
            records.append((record, type.reference!, written))
            return GesResolvedDefault(kind: .record, record: record, offset: written.offset)
        case .map where written.record?.isEmpty == true, .list where written.emptyList:
            return GesResolvedDefault(kind: .empty, offset: written.offset)
        default:
            break
        }
        throw error(Code.invalidDefault, written.offset, "A \(type.kind.rawValue) field takes no such default; a sibling field of its type can be one.")
    }

    /// A date and time default: a text in a form of the type within the field, kept as its canonical text.
    private func temporalDefault(_ type: GesResolvedType, _ text: String, _ offset: Int) throws -> GesResolvedDefault {
        guard let canonical = GesSchemaTemporal.canonical(type.kind, text) else { throw error(Code.invalidDefault, offset, "'\(text)' is no text of a \(type.kind.rawValue).") }
        let lower = type.constraints.lower.map { GesSchemaTemporal.count($0.value) }
        let upper = type.constraints.upper.map { GesSchemaTemporal.count($0.value) }
        if type.kind == .duration {
            let parts = GesTemporalText.readDuration(canonical)!
            if GesSchemaTemporal.breaks(type.durationForm, lower, upper, parts.months, parts.days, parts.milliseconds) {
                throw error(Code.invalidDefault, offset, "The default '\(text)' lies outside the field's Duration.")
            }
        } else if let count = GesSchemaTemporal.read(type.kind, canonical), lower.map({ count < $0 }) == true || upper.map({ count > $0 }) == true {
            throw error(Code.invalidDefault, offset, "A default lies within the field's range.")
        }
        return GesResolvedDefault(kind: .text, name: canonical, offset: offset, temporal: type.kind)
    }

    func resolveRecordDefaults() throws {
        for (record, schema, written) in records { record.entries = try resolveRecord(schema, written) }
    }

    /// The fields a record literal names, in the field order of its schema. Each name is a stored field, at most once, whose
    /// value is checked as its own default would be; a required field it leaves out has a default or accepts nothing.
    private func resolveRecord(_ schema: GesResolvedDeclaration, _ written: GesSchemaDefaultSyntax) throws -> [GesResolvedRecordEntry] {
        var resolved = [GesResolvedDefault?](repeating: nil, count: schema.declared.count)
        for entry in written.record! {
            guard let index = schema.declared.firstIndex(where: { $0.name == entry.name }) else {
                throw error(Code.invalidDefault, entry.offset, "'\(entry.name)' is no stored field of '\(schema.name)'.")
            }
            if resolved[index] != nil { throw error(Code.invalidDefault, entry.offset, "The record literal names '\(entry.name)' twice.") }
            let field = schema.declared[index]
            let value = entry.value
            if let name = value.value?.name, !name.isEmpty { throw error(Code.invalidDefault, entry.offset, "A record literal names no let, parameter or field.") }
            if field.alternatives.count != 1 { throw error(Code.invalidDefault, entry.offset, "'\(entry.name)' is a union, which a record literal leaves out.") }
            let type = field.alternatives[0]
            if type.kind == .reference && value.record != nil {
                let record = GesResolvedRecord()
                record.entries = try resolveRecord(type.reference!, value)
                resolved[index] = GesResolvedDefault(kind: .record, record: record, offset: entry.offset)
                continue
            }
            let takes: Bool
            switch type.kind {
            case .boolean: takes = value.boolean != nil
            case .tag: takes = value.tag != nil
            case .text: takes = value.text != nil
            case .number, .percentage, .quantity: takes = value.value != nil
            case let temporal where temporal.isTemporal: takes = value.text != nil
            default: takes = false
            }
            if !takes {
                throw error(Code.invalidDefault, entry.offset, "'\(entry.name)' is a \(type.kind.rawValue) field, which takes no such value in a record literal.")
            }
            var scalar = value
            scalar.offset = entry.offset
            resolved[index] = try resolveDefault(type, scalar)
        }
        var result: [GesResolvedRecordEntry] = []
        for (index, field) in schema.declared.enumerated() {
            if let value = resolved[index] {
                result.append(GesResolvedRecordEntry(field: field, value: value))
            } else if field.defaultValue == nil && field.marker != .optional && !field.alternatives.contains(where: { $0.kind == .nothing }) {
                throw error(Code.invalidDefault, written.offset, "The record literal leaves out '\(field.name)' of '\(schema.name)', which has no default.")
            }
        }
        return result
    }

    func resolveField(_ field: GesSchemaFieldSyntax, _ index: Int, _ owner: GesSchemaKind, _ all: [String: GesResolvedDeclaration]) throws -> GesResolvedField {
        let alternatives = try resolveUnion(field.alternatives, all)
        if field.marker == .key {
            let first = alternatives[0]
            let keyable = (first.constraints.integer || first.kind == .tag || first.kind == .text) && first.anchor == .none
            if owner != .schema || alternatives.count != 1 || !keyable || first.constraints.delta != nil {
                throw error(Code.invalidKey, field.offset, "A key is the first field of a schema, an integer, a Tag or a Text, without delta within or a union.")
            }
        }
        if field.marker == .optional && alternatives.count > 1 && alternatives.contains(where: { $0.kind == .nothing }) {
            throw error(Code.invalidUnion, field.offset, "A union with Nothing already holds an absent value; it is not optional as well.")
        }
        try checkBlock(field, alternatives)
        return GesResolvedField(
            name: field.name,
            unlabeled: field.unlabeled,
            alternatives: alternatives,
            marker: field.marker,
            offset: field.offset,
            scope: self,
            block: field.block,
            blockOffset: field.blockOffset
        )
    }

    /// The type a block marker needs: `block word` a closed Tag without the literal words, `block body` a single List.
    private func checkBlock(_ field: GesSchemaFieldSyntax, _ alternatives: [GesResolvedType]) throws {
        if field.block == .word {
            guard alternatives.count == 1, alternatives[0].kind == .tag, let tags = alternatives[0].tags else {
                throw error(Code.invalidBlock, field.blockOffset, "A block word is a closed Tag: :Tag(#a, ...), a tag set or a named type of one of these.")
            }
            for tag in tags where tag == "true" || tag == "false" || tag == "nothing" {
                throw error(Code.invalidBlock, field.blockOffset, "'#\(tag)' cannot be a head word, since '\(tag)' keeps its literal meaning in a document.")
            }
        } else if field.block == .body && !(alternatives.count == 1 && alternatives[0].kind == .list) {
            throw error(Code.invalidBlock, field.blockOffset, "A block body is a single :List(...).")
        }
    }

    /// A schema has a block form when its composed fields carry exactly one `block word`; `block value` and `block body` stand
    /// at most once each and only beside it. Its head words are the word field's tags. An error from composition alone stands
    /// at the `with`.
    private func composeBlock(_ declaration: GesResolvedDeclaration, _ fields: [GesResolvedField], _ origins: [Int]) throws {
        var seen: Set<String> = []
        var word: GesResolvedField?
        var lone = -1
        for (index, field) in fields.enumerated() where field.block != .none {
            let offset = origins[index] >= 0 ? origins[index] : field.blockOffset
            let part = Self.partName(field.block)
            if !seen.insert(part).inserted {
                throw error(Code.invalidBlock, offset, "'\(declaration.name)' already has a field marked 'block \(part)'.")
            }
            if field.block == .word {
                word = field
            } else if lone < 0 {
                lone = index
            }
        }
        if word == nil && lone >= 0 {
            throw error(
                Code.invalidBlock,
                origins[lone] >= 0 ? origins[lone] : fields[lone].blockOffset,
                "'\(declaration.name)' has no field marked 'block word', so it has no block form for 'block \(Self.partName(fields[lone].block))'."
            )
        }
        declaration.headWords = word?.alternatives[0].tags
    }

    static func partName(_ part: GesSchemaBlockPart) -> String {
        switch part {
        case .word: "word"
        case .value: "value"
        case .body: "body"
        case .none: ""
        }
    }

    /// Two block-form alternatives of one union share no head word, so a block's head chooses among them; checked for every
    /// union of the set's fields, List elements and Map values once every schema is composed, in the file that declares the
    /// field.
    func checkBlockUnion(_ alternatives: [GesResolvedType]) throws {
        if alternatives.count > 1 {
            var words: Set<String> = []
            for alternative in alternatives {
                guard alternative.kind == .reference, let heads = alternative.reference?.headWords else { continue }
                for head in heads where words.contains(head) {
                    throw error(Code.invalidUnion, alternative.offset, "Two block forms of a union share the head word '\(head)'; a block's head chooses among them.")
                }
                words.formUnion(heads)
            }
        }
        for alternative in alternatives {
            if let element = alternative.element { try checkBlockUnion(element) }
        }
    }

    /// The declaration of a named union that a written alternative names, or nil.
    private func namedUnion(_ type: GesSchemaTypeSyntax) -> GesSchemaDeclarationSyntax? {
        guard type.kind == .reference, let named = tagSets[type.name], named.kind == .union else { return nil }
        return named
    }

    // A named union stands for its alternatives written in place, which keep its name when it stands alone. Each alternative
    // is checked against those before it as soon as it is resolved.
    func resolveUnion(_ alternatives: [GesSchemaTypeSyntax], _ all: [String: GesResolvedDeclaration]) throws -> [GesResolvedType] {
        var result: [GesResolvedType] = []
        var labelOffsets: [Int] = []
        // A named type of one alternative is that type written in place, not a union.
        var union = alternatives.count > 1
        if !union, let only = namedUnion(alternatives[0]) { union = try unions.resolve(only.name, all, self, alternatives[0].offset).count > 1 }
        var seen: Set<String> = []
        var labels: Set<String> = []
        for alternative in alternatives {
            let start = result.count
            if let named = namedUnion(alternative) {
                let namedTypes = try unions.resolve(named.name, all, self, alternative.offset)
                // A named type of one alternative stands where its type does and takes a label like it.
                if !alternative.label.isEmpty && namedTypes.count > 1 {
                    throw error(Code.invalidUnion, alternative.labelOffset, "':\(named.name)' is a named union; its alternatives keep their own labels.")
                }
                for type in namedTypes {
                    let copy = Self.relocate(type, alternative.offset)
                    copy.union = alternatives.count == 1 && namedTypes.count > 1 ? named.name : ""
                    if namedTypes.count == 1 { copy.named = named.name }
                    result.append(copy)
                    labelOffsets.append(alternative.label.isEmpty ? alternative.offset : alternative.labelOffset)
                    if !alternative.label.isEmpty {
                        if !union { throw error(Code.invalidUnion, alternative.labelOffset, "A label names an alternative of a union.") }
                        if copy.kind == .nothing || copy.kind == .failure { throw error(Code.invalidUnion, alternative.labelOffset, "A :\(copy.kind.rawValue) alternative holds no value to label.") }
                        copy.label = alternative.label
                    }
                }
            } else {
                let type = try resolveType(alternative, all)
                result.append(type)
                labelOffsets.append(alternative.labelOffset)
                if !alternative.label.isEmpty {
                    if !union { throw error(Code.invalidUnion, alternative.labelOffset, "A label names an alternative of a union.") }
                    if type.kind == .nothing || type.kind == .failure { throw error(Code.invalidUnion, alternative.labelOffset, "A :\(type.kind.rawValue) alternative holds no value to label.") }
                    type.label = alternative.label
                }
            }
            if !union { continue }
            for index in start..<result.count {
                let type = result[index]
                if !seen.insert(inInterface ? Self.interfaceKey(type) : Self.alternativeKey(type)).inserted {
                    let projected =
                        type.kind == .handle
                        && result.contains { $0 !== type && $0.kind == .handle && $0.handle === type.handle && $0.projection !== type.projection }
                    let dependent = !projected && result.contains { $0.anchor != .none && $0.kind == type.kind }
                    throw projected
                        ? error(Code.invalidProjection, type.offset, "A union holds '@\(type.referenceName)' with two projections or with and without one.")
                        : dependent
                            ? error(
                                Code.invalidUnion,
                                type.offset,
                                "A union repeats the type name \(type.kind.rawValue); to tell its values apart, give each its own schema with one field, such as [text: \"Pressure\"] and [path: fault.text]."
                            )
                            : type.kind == .quantity
                                ? error(Code.invalidUnion, type.offset, "A union repeats a Quantity of the same unit; only a unit distinguishes Quantity alternatives.")
                                : inInterface
                                    ? error(Code.invalidUnion, type.offset, "A union repeats a type name with the same unit.")
                                    : error(Code.invalidUnion, type.offset, "A union repeats a type name; only a Quantity's unit distinguishes alternatives of one type.")
                }
                if type.constraints.delta != nil { throw error(Code.invalidUnion, type.offset, "A union alternative has no delta within.") }
            }
        }
        if !union {
            if !inNamedUnion { try checkFailureAlternative(result[0]) }
            return result
        }
        // Generated code names an alternative after its label or its type, a Quantity beside another after its unit, so all
        // must stay apart; in an extension or external declaration every unit does.
        let byUnit = result.count(where: { $0.kind == .quantity }) > 1
        for (index, type) in result.enumerated() {
            let given = inInterface ? type.label : GesSchemaType.alternativeLabel(type.label, type.kind, type.unit, byUnit: byUnit)
            var label =
                type.kind == .reference || type.kind == .handle || type.kind == .external
                ? type.referenceName : inInterface ? Self.interfaceKey(type) : type.kind.rawValue
            if !given.isEmpty { label = given.prefix(1).uppercased() + given.dropFirst() }
            if !labels.insert(label).inserted {
                throw error(Code.duplicateName, type.label.isEmpty ? type.offset : labelOffsets[index], "Two alternatives are both named '\(label)'.")
            }
        }
        return result
    }

    // Resolves a named type in the file that declares it, without the lets of a schema. Its alternatives are one or more,
    // hold no List with depth and name no let or parameter, since they belong to no schema and no file of their own.
    func resolveNamedUnion(_ syntax: GesSchemaDeclarationSyntax, _ all: [String: GesResolvedDeclaration]) throws -> [GesResolvedType] {
        let saved = lets
        let savedInNamedUnion = inNamedUnion
        lets = [:]
        inNamedUnion = true
        defer {
            lets = saved
            inNamedUnion = savedInNamedUnion
        }
        let types = try resolveUnion(syntax.union, all)
        for type in types {
            try checkNamed(type)
            type.union = ""
        }
        return types
    }

    private func checkNamed(_ type: GesResolvedType) throws {
        if type.depth > 0 {
            throw error(Code.invalidConstraint, type.offset, "A named type holds no List with depth; depth stands on a field's List of the schema that declares it.")
        }
        if let element = type.element, element.count == 1 { try checkFailureAlternative(element[0]) }
        for element in type.element ?? [] { try checkNamed(element) }
    }

    // A failure is an outcome beside others, so it stands only in a union; a named type may hold one alone for use in a union.
    private func checkFailureAlternative(_ type: GesResolvedType) throws {
        if type.kind == .failure { throw error(Code.invalidUnion, type.offset, "A :Failure stands only as an alternative of a union, such as :Path | :Failure(#noPath).") }
    }

    // A copy of a named union's alternative where a field uses it, at whose position the errors of binding the field stand.
    private static func relocate(_ type: GesResolvedType, _ offset: Int) -> GesResolvedType {
        let copy = GesResolvedType(
            kind: type.kind,
            unit: type.unit,
            tags: type.tags,
            max: type.max,
            element: type.element.map { element in element.map { relocate($0, offset) } },
            constraints: relocate(type.constraints, offset),
            axes: type.axes.map { axes in axes.map { GesResolvedAxis(axis: $0.axis, constraints: relocate($0.constraints, offset)) } },
            reference: type.reference,
            referenceName: type.referenceName,
            tagSet: type.tagSet,
            offset: offset
        )
        copy.details = type.details.map { details in details.map { relocate($0, offset) } }
        copy.exact = type.exact
        copy.idForm = type.idForm
        copy.durationForm = type.durationForm
        copy.untrimmed = type.untrimmed
        copy.depth = type.depth
        copy.handle = type.handle
        copy.versioned = type.versioned
        copy.projection = type.projection
        copy.within = type.within
        copy.label = type.label
        copy.union = type.union
        copy.named = type.named
        copy.bound = type.bound
        copy.boundHandle = type.boundHandle
        copy.boundSchema = type.boundSchema
        copy.boundNamed = type.boundNamed
        copy.anchor = type.anchor
        copy.anchorName = type.anchorName
        copy.anchorOffset = offset
        copy.roots = type.roots
        copy.rootOffsets = type.rootOffsets.map { _ in offset }
        copy.relative = type.relative
        copy.relativeTo = type.relativeTo
        copy.relativeToOffset = offset
        copy.enclosing = type.enclosing
        copy.enclosingOffset = offset
        copy.enclosingTag = type.enclosingTag
        copy.enclosingTagOffset = offset
        copy.tagStarts = type.tagStarts.map { GesResolvedTagStart(tag: $0.tag, offset: offset, type: $0.type, start: $0.start) }
        copy.tagClause = type.tagClause
        copy.orFirst = type.orFirst
        copy.when = type.when
        copy.whenOffset = offset
        copy.whenTags = type.whenTags
        for index in copy.whenTags.indices { copy.whenTags[index].offset = offset }
        copy.entryList = type.entryList?.at(offset)
        return copy
    }

    private static func relocate(_ constraints: GesResolvedConstraints, _ offset: Int) -> GesResolvedConstraints {
        var copy = GesResolvedConstraints()
        copy.integer = constraints.integer
        copy.wrapping = constraints.wrapping
        copy.lower = relocate(constraints.lower, offset)
        copy.upper = relocate(constraints.upper, offset)
        copy.step = relocate(constraints.step, offset)
        copy.delta = relocate(constraints.delta, offset)
        return copy
    }

    private static func relocate(_ value: GesResolvedValue?, _ offset: Int) -> GesResolvedValue? {
        value.map { GesResolvedValue(value: $0.value, parameter: $0.parameter, offset: offset) }
    }

    // `@Name(:P)` names a projection that narrows the state of a handle type without a root. Narrowing follows the declared
    // sources by name, since projections are composed only later.
    private func handleProjection(_ handle: GesResolvedHandle, _ type: GesSchemaTypeSyntax, _ all: [String: GesResolvedDeclaration]) throws -> GesResolvedDeclaration {
        if handle.root != nil {
            throw error(Code.invalidProjection, type.projectionOffset, "'@\(type.name)' has a root; a projection reads a handle type without one.")
        }
        guard let state = handle.state else {
            throw error(Code.invalidProjection, type.projectionOffset, "'@\(type.name)' has no state, which a projection could read.")
        }
        try refuseExternal(type.projection, type.projectionOffset)
        guard let projection = all[type.projection], projection.isProjection else {
            throw error(Code.invalidProjection, type.projectionOffset, "':\(type.projection)' is no declared projection.")
        }
        var source = projection
        var steps = 0
        while source.isProjection && steps <= all.count {
            guard let next = all[source.syntax.state] else { break }
            source = next
            if source === state { return projection }
            steps += 1
        }
        throw error(Code.invalidProjection, type.projectionOffset, "':\(type.projection)' is no projection of '@\(type.name)', whose state is ':\(state.name)'.")
    }

    // `@Name in :P` names a projection of the handle type that has a rule, its own or that of a projection it selects from. Like
    // the sources, the rules are read as written, since projections are composed only later.
    private func handleWithin(_ handle: GesResolvedHandle, _ type: GesSchemaTypeSyntax, _ all: [String: GesResolvedDeclaration]) throws -> GesResolvedDeclaration {
        try refuseExternal(type.within, type.withinOffset)
        if let projection = all[type.within], projection.kind == .schema {
            var filtered = false
            var source = projection
            var steps = 0
            while let state = handle.state, source.isProjection && steps <= all.count {
                if source.syntax.filter != nil { filtered = true }
                guard let next = all[source.syntax.state] else { break }
                source = next
                steps += 1
                if source === state {
                    if filtered { return projection }
                    break
                }
            }
        } else if tagSets[type.within] == nil {
            throw error(Code.unknownName, type.withinOffset, "Projection ':\(type.within)' is not declared.")
        }
        throw error(Code.invalidProjection, type.withinOffset, "':\(type.within)' is no filtered projection of '@\(type.name)', whose rule an entry could pass.")
    }

    /// The type of a network's party value, resolved like a field type without lets.
    func resolvePartyType(_ type: GesSchemaTypeSyntax, _ all: [String: GesResolvedDeclaration]) throws -> GesResolvedType {
        lets.removeAll()
        return try resolveType(type, all)
    }

    /// A date and time type with its ISO text bounds as counts: each in a form of the type, within its range, the lower below
    /// the upper; only an exact Duration takes a range, of its milliseconds (specs/Schemas.md#date-and-time).
    private func resolveTemporal(_ type: GesSchemaTypeSyntax) throws -> GesResolvedType {
        var constraints = GesResolvedConstraints()
        if let from = type.constraints.lower {
            if type.kind == .duration && type.durationForm != .exact {
                throw error(Code.invalidRange, from.offset, "Only an exact Duration has a range: :Duration exact between 'from' and 'to'.")
            }
            let lower = try temporalBound(type.kind, from)
            let upper = try temporalBound(type.kind, type.constraints.upper!)
            if GesSchemaTemporal.count(lower.value) >= GesSchemaTemporal.count(upper.value) { throw error(Code.invalidRange, from.offset, "A lower bound is below its upper bound.") }
            constraints.lower = lower
            constraints.upper = upper
        }
        let resolved = GesResolvedType(
            kind: type.kind,
            unit: .none,
            tags: nil,
            max: nil,
            element: nil,
            constraints: constraints,
            axes: nil,
            reference: nil,
            referenceName: "",
            offset: type.offset
        )
        resolved.durationForm = type.durationForm
        return resolved
    }

    private func temporalBound(_ kind: GesSchemaTypeKind, _ bound: GesSchemaValueSyntax) throws -> GesResolvedValue {
        let name = kind == .duration ? "an exact Duration" : "a " + kind.rawValue
        guard let text = bound.quoted else {
            let example = GesSchemaTemporal.write(kind, kind == .duration ? 0 : GesSchemaTemporal.lower(kind))
            throw error(Code.invalidBound, bound.offset, "A bound of \(name) is its ISO text in quotes, such as '\(example)'.")
        }
        guard let count = GesSchemaTemporal.read(kind, text) else { throw error(Code.invalidBound, bound.offset, "'\(text)' is no text of \(name).") }
        return GesResolvedValue(value: GesSchemaDecimal(count, 0), offset: bound.offset)
    }

    private func resolveType(_ type: GesSchemaTypeSyntax, _ all: [String: GesResolvedDeclaration]) throws -> GesResolvedType {
        if type.kind == .handle {
            let handle = try self.handle(type.name, type.offset)
            if type.versioned && !handle.versioned {
                throw error(Code.invalidHandle, type.offset, "'@\(type.name)' has no version, so '@\(type.name)~' does not exist.")
            }
            let resolved = GesResolvedType(
                kind: .handle,
                unit: .none,
                tags: nil,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: nil,
                referenceName: type.name,
                offset: type.offset
            )
            resolved.handle = handle
            resolved.versioned = type.versioned
            resolved.projection = type.projection.isEmpty ? nil : try handleProjection(handle, type, all)
            resolved.within = type.within.isEmpty ? nil : try handleWithin(handle, type, all)
            resolved.when = type.when
            resolved.whenOffset = type.whenOffset
            resolved.whenTags = try whenTags(type.whenTags)
            return resolved
        }
        if type.kind.isTemporal { return try resolveTemporal(type) }
        // A named tag set stands for a Tag with its members; only its name differs, which belongs to no hash.
        if type.kind == .reference, let tagSet = tagSets[type.name] {
            if tagSet.kind == .union {
                // A named type of one alternative stands wherever that type does, one of several only where a union does.
                let single = try unions.resolve(type.name, all, self, type.offset)
                if single.count == 1 {
                    let copy = Self.relocate(single[0], type.offset)
                    copy.named = type.name
                    return copy
                }
                throw error(Code.invalidUnion, type.offset, "':\(type.name)' is a named type of several alternatives, which stands only where a union does.")
            }
            return GesResolvedType(
                kind: .tag,
                unit: .none,
                tags: tagSet.tags,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: nil,
                referenceName: "",
                tagSet: tagSet.name,
                offset: type.offset
            )
        }
        if type.kind == .reference && externals.byName[type.name] != nil {
            if !inInterface { try refuseExternal(type.name, type.offset) }
            return GesResolvedType(
                kind: .external,
                unit: .none,
                tags: nil,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: nil,
                referenceName: type.name,
                offset: type.offset
            )
        }
        var reference: GesResolvedDeclaration?
        if type.kind == .reference {
            guard let found = all[type.name], found.kind == .schema else { throw error(Code.unknownName, type.offset, "Schema '\(type.name)' is not declared.") }
            if found.isAbstract { throw error(Code.invalidAbstract, type.offset, "'\(type.name)' is abstract; only 'with' takes its fields.") }
            reference = found
        }
        if !type.details.isEmpty {
            try refuseExternal(type.details, type.detailsOffset)
            guard let found = all[type.details], found.kind == .schema else {
                throw error(Code.unknownName, type.detailsOffset, "Schema '\(type.details)' is not declared; the details of a :Failure are a schema.")
            }
            if found.isAbstract { throw error(Code.invalidAbstract, type.detailsOffset, "'\(type.details)' is abstract; only 'with' takes its fields.") }
            reference = found
        }
        if let tags = type.tags {
            var seen: Set<String> = []
            for tag in tags where !seen.insert(tag).inserted { throw error(Code.duplicateName, type.offset, "Tag '#\(tag)' is listed twice.") }
            if type.kind == .flags && tags.count > GesSchemaSet.maximumFlagCount { throw error(Code.tooWide, type.offset, "Flags have at most \(GesSchemaSet.maximumFlagCount) members.") }
        }
        let max = type.maxName.isEmpty ? type.max : try letMax(type)
        if let max, max <= 0 { throw error(Code.invalidConstraint, type.offset, "A maximum is positive.") }
        if type.exact && type.depth > 0 { throw error(Code.invalidConstraint, type.depthOffset, "A fixed List takes no depth.") }
        if type.kind == .dice && (type.constraints.integer || type.constraints.wrapping || type.constraints.step != nil || type.constraints.delta != nil) {
            throw error(Code.invalidConstraint, type.offset, "A Dice has only a range.")
        }
        var axes: [GesResolvedAxis]?
        if let written = type.axes {
            var seen: Set<String> = []
            var list: [GesResolvedAxis] = []
            for axis in written {
                if !seen.insert(axis.axis).inserted { throw error(Code.duplicateName, axis.offset, "Axis '\(axis.axis)' is declared twice.") }
                list.append(GesResolvedAxis(axis: axis.axis, constraints: try resolveConstraints(axis.constraints, type.unit, false, axis.offset)))
            }
            axes = list.sorted { GesResolvedAxis.order($0.axis) < GesResolvedAxis.order($1.axis) }
        }
        var element: [GesResolvedType]?
        if let written = type.element { element = try resolveUnion(written, all) }
        let constraints = try resolveConstraints(type.constraints, type.unit, type.kind == .percentage, type.offset)
        if type.kind == .dice { try GesSchemaBinder.checkDice(self, constraints, type.offset, nil) }
        let resolved = GesResolvedType(
            kind: type.kind,
            unit: type.unit,
            tags: type.tags,
            max: max,
            element: element,
            constraints: constraints,
            axes: axes,
            reference: reference,
            referenceName: type.details.isEmpty ? type.name : type.details,
            offset: type.offset
        )
        if let reference, !type.details.isEmpty {
            let details = GesResolvedType(
                kind: .reference,
                unit: .none,
                tags: nil,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: reference,
                referenceName: type.details,
                offset: type.detailsOffset
            )
            resolved.details = [details]
        }
        resolved.freeUnit = type.freeUnit
        resolved.depth = type.depth
        resolved.exact = type.exact
        resolved.untrimmed = type.untrimmed
        if !type.key.isEmpty { resolved.handle = try handle(type.key, type.keyOffset) }
        resolved.bound = type.bound
        if type.kind == .type && !type.boundName.isEmpty {
            if type.bound == .handle { resolved.boundHandle = try handle(type.boundName, type.boundOffset) }
            // `:Type of :Name` names a schema or, in the same data namespace, a named type or a tag set.
            if type.bound == .schema && tagSets[type.boundName] != nil {
                resolved.bound = .named
                resolved.boundNamed = type.boundName
            } else if type.bound == .schema {
                resolved.boundSchema = try boundSchema(type, all)
            }
        }
        resolved.anchor = type.anchor
        resolved.anchorName = type.anchorName
        resolved.anchorOffset = type.anchorOffset
        resolved.roots = type.roots
        resolved.rootOffsets = type.rootOffsets
        resolved.relative = type.relative
        resolved.relativeTo = type.relativeTo
        resolved.relativeToOffset = type.relativeToOffset
        resolved.enclosing = type.enclosing
        resolved.enclosingOffset = type.enclosingOffset
        resolved.enclosingTag = type.enclosingTag
        resolved.enclosingTagOffset = type.enclosingTagOffset
        if !type.tagStarts.isEmpty {
            resolved.tagStarts = try tagStarts(type.tagStarts, all)
            resolved.tagClause = GesTagClause()
        }
        resolved.orFirst = type.orFirst
        resolved.when = type.when
        resolved.whenOffset = type.whenOffset
        resolved.whenTags = try whenTags(type.whenTags)
        resolved.entryList = type.entryList
        return resolved
    }

    // The tags of a `when` clause in written order, each once.
    private func whenTags(_ written: [GesSchemaWhenTagSyntax]) throws -> [GesSchemaWhenTagSyntax] {
        for (index, listed) in written.enumerated() where written[..<index].contains(where: { $0.tag == listed.tag }) {
            throw error(Code.invalidAnchor, listed.offset, "Tag '#\(listed.tag)' is listed twice.")
        }
        return written
    }

    // The pairs of an enclosing tag clause in written order: each tag once, each type a schema or a List of one schema, whose
    // element the path then starts in (specs/Schemas.md#dependent-fields).
    private func tagStarts(_ written: [GesSchemaTagStartSyntax], _ all: [String: GesResolvedDeclaration]) throws -> [GesResolvedTagStart] {
        var starts: [GesResolvedTagStart] = []
        for pair in written {
            let type = try resolveType(pair.type, all)
            if starts.contains(where: { $0.tag == pair.tag }) { throw error(Code.invalidAnchor, pair.offset, "Tag '#\(pair.tag)' is listed twice.") }
            let start: GesResolvedDeclaration
            if type.kind == .reference, let schema = type.reference {
                start = schema
            } else if type.kind == .list, type.depth == 0, type.anchor == .none, let element = type.element, element.count == 1, element[0].kind == .reference, let schema = element[0].reference {
                start = schema
            } else {
                throw error(Code.invalidAnchor, pair.type.offset, "'#\(pair.tag)' starts no record: its type is no schema and no List of one schema.")
            }
            starts.append(GesResolvedTagStart(tag: pair.tag, offset: pair.offset, type: type, start: start))
        }
        return starts
    }

    // The schema `:Type of :Name` names where it names no named type or tag set; a message or network is neither.
    private func boundSchema(_ type: GesSchemaTypeSyntax, _ all: [String: GesResolvedDeclaration]) throws -> GesResolvedDeclaration {
        try refuseExternal(type.boundName, type.boundOffset)
        guard let schema = all[type.boundName], schema.kind == .schema else {
            throw error(Code.unknownName, type.boundOffset, "Schema or named type '\(type.boundName)' is not declared.")
        }
        return schema
    }

    // The element of a recursive List: the declaring schema alone, or a union of it and scalars, which hold no schema and no
    // elements, so that the recursion has one path and every alternative but one keeps its size at every level.
    private static func selfElement(_ element: [GesResolvedType], _ owner: GesResolvedDeclaration) -> Bool {
        var count = 0
        for alternative in element {
            if alternative.kind == .reference && alternative.reference === owner {
                count += 1
            } else if [.reference, .list, .dice, .poly].contains(alternative.kind) || alternative.reference != nil {
                return false
            }
        }
        return count == 1
    }

    // `depth` stands only on a field's List of the schema that declares the field, which may then hold itself that many
    // levels deep; every other cycle stays an error.
    private func checkDepth(_ written: [GesSchemaTypeSyntax], _ resolved: [GesResolvedType], _ owner: GesResolvedDeclaration, top: Bool) throws {
        // The alternatives of a named union, which hold no depth, stand where its name is written.
        var at = 0
        for index in written.indices {
            defer { at += 1 }
            if let named = namedUnion(written[index]) {
                at += unions.resolvedTypes(named.name).count - 1
                continue
            }
            let type = resolved[at]
            if type.depth > 0 && !(top && written.count == 1 && Self.selfElement(type.element ?? [], owner)) {
                throw error(
                    Code.invalidConstraint,
                    written[index].depthOffset,
                    "depth stands on a field's List whose element is the schema that declares it, alone or as the one schema of a union of scalars."
                )
            }
            if type.depth == 1 {
                throw error(Code.invalidConstraint, written[index].depthOffset, "A depth of 1 leaves the List always empty; it counts the records that nest, at least 2.")
            }
            if let elements = written[index].element { try checkDepth(elements, type.element!, owner, top: false) }
        }
    }

    /// A named union belongs to no schema and is the same for every file that uses it, so it names no let and no parameter.
    private func namedUnionValue(_ name: String, _ offset: Int) -> GesSchemaError {
        error(Code.invalidUnion, offset, "A named type's values are literals or constants, never a name such as '\(name)'.")
    }

    /// A maximum that names a let takes its whole unitless value, which has at most 12 digits like a written one.
    private func letMax(_ type: GesSchemaTypeSyntax) throws -> Int64 {
        if inNamedUnion { throw namedUnionValue(type.maxName, type.maxOffset) }
        guard let declared = lets[type.maxName] else { throw error(Code.unknownName, type.maxOffset, "'\(type.maxName)' is no let of this schema.") }
        if declared.kind != .number { throw error(Code.unitMismatch, type.maxOffset, "Let '\(type.maxName)' has a unit; a maximum is a whole number.") }
        let significand = declared.value.significand
        if !declared.integer || significand <= 0 || declared.value.exponent + String(significand).count > 12 {
            throw error(Code.invalidConstraint, type.maxOffset, "Let '\(type.maxName)' is no positive whole number of at most 12 digits.")
        }
        var value = significand
        for _ in 0..<declared.value.exponent { value *= 10 }
        return value
    }

    private func resolveConstraints(_ constraints: GesSchemaConstraintsSyntax, _ unit: GesQuantityUnit, _ percentage: Bool, _ offset: Int) throws -> GesResolvedConstraints {
        if constraints.integer && percentage { throw error(Code.invalidConstraint, offset, "A Percentage is not an integer.") }
        if constraints.integer && constraints.step != nil { throw error(Code.invalidConstraint, offset, "An integer field has no step.") }
        if constraints.step != nil && constraints.lower == nil { throw error(Code.invalidConstraint, offset, "A step requires a range.") }
        if constraints.delta != nil && constraints.lower == nil { throw error(Code.invalidConstraint, offset, "A delta range requires a range.") }
        if constraints.delta != nil && !constraints.integer && constraints.step == nil { throw error(Code.invalidConstraint, offset, "A delta range requires a step or integer.") }
        var resolved = GesResolvedConstraints()
        resolved.integer = constraints.integer
        resolved.wrapping = constraints.wrapping
        resolved.lower = try resolveValue(constraints.lower, unit, percentage, bound: true)
        resolved.upper = try resolveValue(constraints.upper, unit, percentage, bound: true)
        resolved.step = try resolveValue(constraints.step, unit, percentage, bound: false)
        resolved.delta = try resolveValue(constraints.delta, unit, percentage, bound: false)
        try GesSchemaBinder.checkLiterals(self, resolved)
        return resolved
    }

    /// A name is a let of the schema and, only in a bound, a parameter of the file; a let is replaced by its value.
    private func resolveValue(_ value: GesSchemaValueSyntax?, _ unit: GesQuantityUnit, _ percentage: Bool, bound: Bool) throws -> GesResolvedValue? {
        guard let value else { return nil }
        if !value.name.isEmpty {
            if inNamedUnion { throw namedUnionValue(value.name, value.offset) }
            if let declared = lets[value.name] {
                if declared.unit != unit || (declared.kind == .percentage) != percentage {
                    throw error(Code.unitMismatch, value.offset, "Let '\(value.name)' has another kind or unit than its field.")
                }
                return GesResolvedValue(value: declared.value, offset: value.offset)
            }
            if !bound { throw error(Code.unknownName, value.offset, "'\(value.name)' is no let of this schema; a step and a delta range never name a parameter.") }
            guard let parameter = parameters[value.name] else { throw error(Code.unknownName, value.offset, "'\(value.name)' is neither a let of this schema nor a parameter of this file.") }
            if parameter.unit != unit || (parameter.kind == .percentage) != percentage { throw error(Code.unitMismatch, value.offset, "Parameter '\(value.name)' has another kind or unit than its field.") }
            return GesResolvedValue(parameter: value.name, offset: value.offset)
        }
        var literal = value
        if !value.constant.isEmpty {
            guard let constant = constants[value.constant] else { throw error(Code.unknownName, value.offset, "Constant '$\(value.constant)' is neither declared in this file nor shared.") }
            literal = constant
        }
        if literal.unit != unit || literal.isPercent != percentage { throw error(Code.unitMismatch, value.offset, "A value has another unit than its field.") }
        return GesResolvedValue(value: literal.value, offset: value.offset)
    }
}

/// The canonical form of a declaration and its hash.
@_spi(Syntax) public enum GesSchemaCanonical {
    static func hash(_ text: String) -> UInt64 {
        var hash: UInt64 = 14_695_981_039_346_656_037
        for byte in text.utf8 { hash = (hash ^ UInt64(byte)) &* 1_099_511_628_211 }
        return hash
    }

    static func hex(_ hash: UInt64) -> String {
        let digits = String(hash, radix: 16)
        return String(repeating: "0", count: 16 - digits.count) + digits
    }

    @_spi(Syntax) public static func form(_ root: GesResolvedDeclaration) throws -> String {
        var reached = Reached(order: [])
        try reach(root, &reached)
        var output = "gess1\n"
        let parameters = reached.parameters
        for name in parameters.keys.sorted(by: GesText.scalarLess) { writeParameter(name, parameters[name]!, &output) }
        for declaration in reached.order! {
            switch declaration {
            case .schema(let schema): write(schema, &output)
            case .handle(let handle): handle.writeCanonical(&output)
            }
        }
        return output
    }

    private static func writeParameter(_ name: String, _ type: GesSchemaTypeSyntax, _ output: inout String) { output += "parameter \(name) \(parameterKind(type))\n" }

    // The hash of what added fields bring to a declaration and everything it reaches, 0 without any. Its form is the header, then
    // each part in name order: the parameters, the added fields of each schema, and the schemas and handle types that only added
    // fields reach (specs/Schemas.md#extension-hash). `declarations` holds the schemas the declaration reaches with them.
    static func extensionHash(_ root: GesResolvedDeclaration, _ declarations: [GesResolvedDeclaration]) throws -> UInt64 {
        let extended = declarations.filter { !$0.added.isEmpty }
        if extended.isEmpty { return 0 }
        var plain = Reached(order: [])
        try reach(root, &plain)
        var full = Reached(order: [], added: true)
        try reach(root, &full)
        var output = "gess1 extend\n"
        for name in full.parameters.keys.sorted(by: GesText.scalarLess) where plain.parameters[name] == nil { writeParameter(name, full.parameters[name]!, &output) }
        for declaration in extended.sorted(by: { GesText.scalarLess($0.name, $1.name) }) {
            output += "extend \(declaration.name)\n"
            for field in declaration.added.sorted(by: { GesText.scalarLess($0.name, $1.name) }) { writeLine("field ", field, &output) }
        }
        var schemas: [GesResolvedDeclaration] = []
        var handles: [GesResolvedHandle] = []
        for declaration in full.order! {
            switch declaration {
            case .schema(let schema): if !plain.seen.contains(ObjectIdentifier(schema)) { schemas.append(schema) }
            case .handle(let handle): if !plain.seen.contains(ObjectIdentifier(handle)) { handles.append(handle) }
            }
        }
        for schema in schemas.sorted(by: { GesText.scalarLess($0.name, $1.name) }) { write(schema, &output) }
        for handle in handles.sorted(by: { GesText.scalarLess($0.name, $1.name) }) { handle.writeCanonical(&output) }
        return hash(output)
    }

    // The form a handle hash runs over: the handle type's declaration and, for a type with a root, its root's. A handle type has
    // no parameters and never reaches its state.
    static func handleForm(_ handle: GesResolvedHandle) -> String {
        var output = "gess1\n"
        handle.writeCanonical(&output)
        handle.root?.writeCanonical(&output)
        return output
    }

    // An id, part or revision type: `Number` with its constraints, `Text max n` or the form of an id of several values.
    static func writeHandleType(_ type: GesResolvedType, _ output: inout String) {
        if let form = type.idForm { output += form.canonical } else { writeType(type, &output) }
    }

    // `set n type` for a List and `record { field ; field }` for a schema, without its name and without `untrimmed`, since an
    // id is never trimmed.
    @_spi(Syntax) public static func idForm(_ type: GesResolvedType) -> String {
        guard let record = type.reference else {
            var output = "set \(type.max!) "
            writeType(type.element![0], &output, untrimmed: false)
            return output
        }
        var output = "record {"
        for (index, field) in record.fields.enumerated() { writeField(index > 0 ? " ; " : " ", field, &output, untrimmed: false) }
        return output + " }"
    }

    // The type of a network's party value, as a field writes it.
    static func writePartyType(_ type: GesResolvedType, _ output: inout String) { writeType(type, &output) }

    @_spi(Syntax) public static func reach(_ declaration: GesResolvedDeclaration, _ declarations: inout [GesResolvedDeclaration], _ parameters: inout [String: GesSchemaTypeSyntax]) throws {
        var reached = Reached(declarations: declarations, parameters: parameters, order: nil, added: true)
        try reach(declaration, &reached)
        declarations = reached.declarations
        parameters = reached.parameters
    }

    // A declaration of a canonical form: a schema, message or message set, or a handle type.
    private enum Reachable {
        case schema(GesResolvedDeclaration)
        case handle(GesResolvedHandle)
    }

    // The schemas, parameters and, for a canonical form, the declarations of schemas and handle types in reach order. A canonical
    // form reaches nothing through added fields; what a value may hold needs them.
    private struct Reached {
        var seen: Set<ObjectIdentifier> = []
        @_spi(Syntax) public var declarations: [GesResolvedDeclaration] = []
        var parameters: [String: GesSchemaTypeSyntax] = [:]
        @_spi(Syntax) public var order: [Reachable]?
        @_spi(Syntax) public var added = false
    }

    private static func reach(_ declaration: GesResolvedDeclaration, _ reached: inout Reached) throws {
        if !reached.seen.insert(ObjectIdentifier(declaration)).inserted { return }
        reached.declarations.append(declaration)
        reached.order?.append(.schema(declaration))
        for field in reached.added ? declaration.fields : declaration.declared {
            for type in field.alternatives { try reach(type, field.scope, &reached) }
        }
        for member in declaration.members { try reach(member, &reached) }
    }

    // A handle type is written where it is first reached, followed by its root; its state is not reached.
    private static func reach(_ handle: GesResolvedHandle, _ reached: inout Reached) {
        if reached.order == nil || !reached.seen.insert(ObjectIdentifier(handle)).inserted { return }
        reached.order!.append(.handle(handle))
        if let root = handle.root { reach(root, &reached) }
    }

    private static func reach(_ type: GesResolvedType, _ scope: GesFileScope, _ reached: inout Reached) throws {
        try reachValues(type.constraints, scope, &reached.parameters)
        for axis in type.axes ?? [] { try reachValues(axis.constraints, scope, &reached.parameters) }
        if let handle = type.handle { reach(handle, &reached) }
        for alternative in type.element ?? [] { try reach(alternative, scope, &reached) }
        if let reference = type.reference { try reach(reference, &reached) }
    }

    private static func reachValues(_ constraints: GesResolvedConstraints, _ scope: GesFileScope, _ parameters: inout [String: GesSchemaTypeSyntax]) throws {
        for value in [constraints.lower, constraints.upper] {
            guard let value, value.isParameter, let declared = scope.parameters[value.parameter] else { continue }
            if let other = parameters[value.parameter], other.kind != declared.kind || other.unit != declared.unit {
                throw scope.error(Code.duplicateName, value.offset, "Parameter '\(value.parameter)' has another kind or unit in another file.")
            }
            parameters[value.parameter] = declared
        }
    }

    static func parameterKind(_ type: GesSchemaTypeSyntax) -> String {
        switch type.kind {
        case .percentage: "Percentage"
        case .quantity: "Quantity(\(type.unit.rawValue))"
        default: "Number"
        }
    }

    static func letKind(_ declared: GesResolvedLet) -> String {
        switch declared.kind {
        case .percentage: "Percentage"
        case .quantity: "Quantity(\(declared.unit.rawValue))"
        default: "Number"
        }
    }

    private static func write(_ declaration: GesResolvedDeclaration, _ output: inout String) {
        switch declaration.kind {
        case .schema:
            output += "schema \(declaration.name)"
            if declaration.isPacked { output += " packed \(declaration.packedWidth)" }
            output += "\n"
            for declared in declaration.lets { output += "let \(declared.name) \(letKind(declared)) \(declared.value.canonical)\n" }
            for field in declaration.declared { writeLine("field ", field, &output) }
            for computed in declaration.computed { writeComputed(computed, &output) }
            writeFilters(declaration, &output)
        case .message:
            output += "message \(declaration.name)"
            if !declaration.tags.isEmpty { output += " tags " + declaration.tags.map { "#" + $0 }.joined(separator: " ") }
            output += "\n"
            for field in declaration.fields { writeLine("argument ", field, &output) }
        case .messages:
            output += "messages \(declaration.name)\n"
            for field in declaration.fields { writeLine("argument ", field, &output) }
            for member in declaration.members { output += "member \(member.name)\n" }
        }
    }

    /// The rules a filtered projection's entries pass, innermost first. Each `where` line is followed by the fields of its
    /// source that the rule reads, directly or through computed fields, in the source's order, so the hash covers them too.
    private static func writeFilters(_ declaration: GesResolvedDeclaration, _ output: inout String) {
        guard let source = declaration.source else { return }
        writeFilters(source, &output)
        guard let filter = declaration.filter else { return }
        output += "where "
        GesComputedCanonical.write(filter.expression, &output)
        output += "\n"
        var read: Set<String> = []
        collectReads(filter.expression, source, &read)
        for field in source.declared where read.contains(field.name) { writeLine("reads field ", field, &output) }
        for computed in source.computed where read.contains(computed.name) {
            output += "reads "
            writeComputed(computed, &output)
        }
    }

    /// The source fields a rule names, and those the computed fields it names read in turn.
    private static func collectReads(_ node: GesComputedNode, _ source: GesResolvedDeclaration, _ read: inout Set<String>) {
        if node.op == .field && read.insert(node.path[0]).inserted {
            for computed in source.computed where computed.name == node.path[0] { collectReads(computed.expression, source, &read) }
        }
        for child in node.children { collectReads(child, source, &read) }
    }

    private static func writeComputed(_ computed: GesResolvedComputed, _ output: inout String) {
        let spelled =
            computed.kind == .quantity || (computed.isSpatial && computed.unit != .none)
            ? "\(computed.kind.rawValue)(\(computed.unit.rawValue))" : computed.kind.rawValue
        output += "computed \(computed.name) " + spelled
        if computed.isInteger { output += " integer" }
        if computed.isOptional { output += " optional" }
        output += " "
        GesComputedCanonical.write(computed.expression, &output)
        output += "\n"
    }

    private static func writeLine(_ prefix: String, _ field: GesResolvedField, _ output: inout String) {
        writeField(prefix, field, &output)
        output += "\n"
    }

    private static func writeField(_ prefix: String, _ field: GesResolvedField, _ output: inout String, untrimmed: Bool = true) {
        output += prefix
        if field.unlabeled { output += "_ " }
        output += field.name + " "
        writeUnion(field.alternatives, &output, untrimmed: untrimmed)
        if field.marker == .optional { output += " optional" } else if field.marker == .key { output += " key" }
        if let fallback = field.defaultValue {
            output += " default "
            switch fallback.kind {
            case .number: output += fallback.value.canonical
            case .boolean: output += fallback.boolean ? "true" : "false"
            case .tag: output += "#" + fallback.name
            case .text: output += GesText.quoted(fallback.name)
            case .field: output += "field " + fallback.name
            case .record: output += recordText(fallback)
            case .empty: output += field.alternatives[0].kind == .map ? "[:]" : "[]"
            }
        }
    }

    /// `[:]`, or `[name: value, ...]` in the field order of the record's schema.
    private static func recordText(_ fallback: GesResolvedDefault) -> String {
        let entries = fallback.record?.entries ?? []
        if entries.isEmpty { return "[:]" }
        var output = "["
        for (index, entry) in entries.enumerated() {
            if index > 0 { output += ", " }
            output += entry.field.name + ": "
            switch entry.value.kind {
            case .number: output += entry.value.value.canonical
            case .boolean: output += entry.value.boolean ? "true" : "false"
            case .tag: output += "#" + entry.value.name
            case .text: output += GesText.quoted(entry.value.name)
            default: output += recordText(entry.value)
            }
        }
        return output + "]"
    }

    /// The canonical type of a field that a sibling may default to, without delta ranges, which constrain no value, and with
    /// the tag set a Tag takes its members from, since generated code names the type after it. Nil for a union, Flags, a
    /// closed Tag written in place and a List of one of them: generated code gives each such field a type of its own.
    static func defaultType(_ alternatives: [GesResolvedType]) -> String? {
        var output = ""
        return defaultType(alternatives, &output) ? output : nil
    }

    private static func defaultType(_ alternatives: [GesResolvedType], _ output: inout String) -> Bool {
        guard alternatives.count == 1 else { return false }
        let type = alternatives[0]
        switch type.kind {
        case .flags: return false
        case .tag where type.tags != nil:
            if type.tagSet.isEmpty { return false }
            output += ":" + type.tagSet
            return true
        case .list where type.element != nil:
            output += "List("
            if !defaultType(type.element!, &output) { return false }
            output += ")"
            if let max = type.max { output += (type.exact ? " exactly " : " max ") + "\(max)" }
            if type.depth > 0 { output += " depth \(type.depth)" }
            return true
        case .number, .percentage, .quantity, .dice, .point, .vector, .box, .poly, .disc:
            var constraints = type.constraints
            constraints.delta = nil
            let axes = type.axes?.map { axis in
                var constraints = axis.constraints
                constraints.delta = nil
                return GesResolvedAxis(axis: axis.axis, constraints: constraints)
            }
            let plain = GesResolvedType(
                kind: type.kind,
                unit: type.unit,
                tags: nil,
                max: type.max,
                element: nil,
                constraints: constraints,
                axes: axes,
                reference: nil,
                referenceName: "",
                offset: type.offset
            )
            writeType(plain, &output)
            return true
        default:
            writeType(type, &output, untrimmed: false)
            return true
        }
    }

    // The anchor after a Text, Tag, Handler or List, as written (specs/Schemas.md#canonical-form).
    private static func writeAnchor(_ type: GesResolvedType, _ output: inout String) {
        switch type.anchor {
        case .path:
            output += " path in " + type.anchorName
            if !type.roots.isEmpty { output += " with roots " + type.roots.joined(separator: " ") }
            if type.relative { output += " relative" }
            if !type.relativeTo.isEmpty { output += " to " + type.relativeTo }
            if !type.enclosing.isEmpty { output += " to enclosing " + type.enclosing }
            if !type.enclosingTag.isEmpty {
                output += " or " + type.enclosingTag + " ("
                for (index, start) in type.tagStarts.enumerated() {
                    if index > 0 { output += " " }
                    output += "#" + start.tag + " "
                    writeType(start.type, &output)
                }
                output += ")"
            }
        case .name: output += " name in " + type.anchorName
        case .argument: output += " argument of " + type.anchorName
        case .handler: output += " in " + type.anchorName
        case .covering: output += " covering " + type.anchorName
        case .none, .typeAt, .valueOf: break
        }
        if let list = type.entryList {
            output += "." + list.list
            list.writeBy(&output, orFirst: type.orFirst, fieldMark: " ", pairMark: " ")
        } else if type.orFirst {
            output += " or first"
        }
        writeWhen(type, &output)
    }

    private static func writeWhen(_ type: GesResolvedType, _ output: inout String) {
        if !type.when.isEmpty { output += " when " + type.when + " (" + type.whenTags.map { "#" + $0.tag }.joined(separator: " ") + ")" }
    }

    private static func writeUnion(_ alternatives: [GesResolvedType], _ output: inout String, untrimmed: Bool = true) {
        for (index, alternative) in alternatives.enumerated() {
            if index > 0 { output += " | " }
            writeType(alternative, &output, untrimmed: untrimmed)
        }
    }

    // The type with its clauses; `untrimmed` is left out only where two types are compared as defaults.
    private static func writeType(_ type: GesResolvedType, _ output: inout String, untrimmed: Bool = true) {
        switch type.kind {
        case .quantity:
            output += "Quantity(\(type.unit.rawValue))"
            writeConstraints(type.constraints, &output)
        case .number, .percentage:
            output += type.kind.rawValue
            writeConstraints(type.constraints, &output)
        case .point, .vector, .box, .poly, .disc:
            output += "\(type.kind.rawValue)(\(type.unit == .none ? "none" : type.unit.rawValue))"
            if let max = type.max { output += " max \(max)" }
            if let axes = type.axes {
                output += " {"
                for (index, axis) in axes.enumerated() {
                    if index > 0 { output += " ;" }
                    output += " " + axis.axis
                    writeConstraints(axis.constraints, &output)
                }
                output += " }"
            }
        case .tag:
            output += "Tag"
            if let tags = type.tags { output += "(" + tags.map { "#" + $0 }.joined(separator: " ") + ")" }
            if let max = type.max { output += " max \(max)" }
            writeAnchor(type, &output)
        case .flags:
            output += "Flags(" + (type.tags ?? []).map { "#" + $0 }.joined(separator: " ") + ")"
        case .failure:
            output += "Failure"
            if let reasons = type.tags { output += "(" + reasons.map { "#" + $0 }.joined(separator: " ") + ")" }
            if let details = type.reference { output += " with " + details.name }
        case .text, .bytes:
            output += type.kind.rawValue
            if let max = type.max { output += " max \(max)" }
            if type.untrimmed, untrimmed { output += " untrimmed" }
            writeAnchor(type, &output)
        case .dice:
            output += "Dice"
            if let max = type.max { output += " max \(max)" }
            writeConstraints(type.constraints, &output)
        case .list:
            output += "List"
            if let element = type.element {
                output += "("
                writeUnion(element, &output, untrimmed: untrimmed)
                output += ")"
            }
            if let max = type.max { output += (type.exact ? " exactly " : " max ") + "\(max)" }
            if type.depth > 0 { output += " depth \(type.depth)" }
            writeAnchor(type, &output)
        case .handler:
            output += "Handler"
            writeAnchor(type, &output)
        case .type:
            output += "Type"
            if let boundHandle = type.boundHandle {
                output += " of @" + boundHandle.name
            } else if let boundSchema = type.boundSchema {
                output += " of " + boundSchema.name
            } else if !type.boundNamed.isEmpty {
                output += " of " + type.boundNamed
            } else if type.bound != .any {
                output += type.bound == .handle ? " handle" : type.bound == .schema ? " schema" : " named"
            }
        case .dependent: output += (type.anchor == .typeAt ? "type at " : "value of ") + type.anchorName
        case .reference: output += type.referenceName
        case .handle:
            output += "@" + type.handle!.name
            if let projected = type.projection { output += "(\(projected.name))" }
            if type.versioned { output += "~" }
            if let within = type.within { output += " in " + within.name }
            writeWhen(type, &output)
        case .map:
            guard let key = type.handle else {
                output += type.kind.rawValue
                break
            }
            output += "Map(@\(key.name) -> "
            writeUnion(type.element!, &output, untrimmed: untrimmed)
            output += ")"
            if let max = type.max { output += " max \(max)" }
        case let temporal where temporal.isTemporal:
            output += type.kind.rawValue
            if type.durationForm != .full { output += type.durationForm == .exact ? " exact" : " calendar" }
            if let lower = type.constraints.lower, let upper = type.constraints.upper {
                output += " between " + GesText.quoted(GesSchemaTemporal.write(type.kind, GesSchemaTemporal.count(lower.value)))
                output += " " + GesText.quoted(GesSchemaTemporal.write(type.kind, GesSchemaTemporal.count(upper.value)))
            }
        default: output += type.kind.rawValue
        }
    }

    private static func writeConstraints(_ constraints: GesResolvedConstraints, _ output: inout String) {
        if constraints.integer { output += " integer" }
        if let lower = constraints.lower, let upper = constraints.upper {
            output += constraints.wrapping ? " wrapping between " : " between "
            output += "\(value(lower)) \(value(upper))"
        }
        if let step = constraints.step { output += " step \(value(step))" }
        if let delta = constraints.delta { output += " delta \(value(delta))" }
    }

    private static func value(_ value: GesResolvedValue) -> String { value.isParameter ? value.parameter : value.value.canonical }
}

extension GesSchemaSet {
    // Marks which schemas are open or hold an open one at any depth, so that only values of these can hold a field their schema
    // does not declare (specs/Schemas.md#added-fields).
    static func markOpen(_ ordered: [GesResolvedDeclaration]) {
        for declaration in ordered where declaration.syntax.isOpen {
            declaration.reachesOpen = true
            declaration.openNames = Set(declaration.declared.map(\.name) + declaration.computed.map(\.name))
        }
        var changed = true
        while changed {
            changed = false
            for declaration in ordered where !declaration.reachesOpen && declaration.fields.contains(where: { $0.alternatives.contains(where: \.reachesOpen) }) {
                declaration.reachesOpen = true
                changed = true
            }
        }
    }

    // Which schemas hold a type with a `:Failure` alternative at any depth, so that only values of these can keep a failure
    // (specs/Schemas.md#failures).
    static func markFailures(_ ordered: [GesResolvedDeclaration]) {
        var changed = true
        while changed {
            changed = false
            for declaration in ordered where !declaration.reachesFailure && declaration.fields.contains(where: { $0.alternatives.contains(where: \.reachesFailure) }) {
                declaration.reachesFailure = true
                changed = true
            }
        }
    }

    /// The names a schema set declares, which document checking looks up: schemas and projections, messages and message sets,
    /// and handle types. It also owns every declaration and handle of the set, which types name unowned (`GesResolvedType`): the
    /// set, its public schemas, handle types and networks, computed field descriptions and state plans hold it, so each of them
    /// works after the set is gone, on any thread. No declaration, handle or type holds it, so it is in no circle.
    @_spi(Syntax) public final class Names: @unchecked Sendable {
        @_spi(Syntax) public let schemas: [String: GesResolvedDeclaration]
        @_spi(Syntax) public let messages: [String: GesResolvedDeclaration]
        private let handles: [String: GesResolvedHandle]
        private let unionNames: Set<String>
        private let unions: GesNamedUnions?
        private let tagSets: [String: [String]]

        /// Names that declare nothing, for an internal type and a plan without a set.
        @_spi(Syntax) public convenience init() { self.init(schemas: [:]) }

        init(
            schemas: [String: GesResolvedDeclaration],
            messages: [String: GesResolvedDeclaration] = [:],
            handles: [String: GesResolvedHandle] = [:],
            unionNames: Set<String> = [],
            unions: GesNamedUnions? = nil,
            tagSets: [String: [String]] = [:]
        ) {
            self.schemas = schemas
            self.messages = messages
            self.handles = handles
            self.unionNames = unionNames
            self.unions = unions
            self.tagSets = tagSets
        }

        /// The alternatives of a named type of the set, as a type value names it; nil for any other name. Every named type is
        /// resolved once the set is read.
        @_spi(Syntax) public func namedType(_ name: String) -> [GesResolvedType]? {
            guard unionNames.contains(name), let unions else { return nil }
            return unions.resolvedTypes(name)
        }

        /// The Tag a tag set of the set stands for, as a type value names it; nil for any other name.
        @_spi(Syntax) public func tagSetNamed(_ name: String) -> GesResolvedType? {
            guard let tags = tagSets[name] else { return nil }
            return GesResolvedType(
                kind: .tag,
                unit: .none,
                tags: tags,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: nil,
                referenceName: "",
                tagSet: name,
                offset: 0
            )
        }

        /// A schema or projection of the set by name, as a type value names it.
        @_spi(Syntax) public func schemaNamed(_ name: String) -> GesResolvedDeclaration? {
            guard let declaration = schemas[name], declaration.kind == .schema else { return nil }
            return declaration
        }

        /// A message or message set of the set by name.
        @_spi(Syntax) public func messageNamed(_ name: String) -> GesResolvedDeclaration? { messages[name] }

        /// A handle type of the set by name.
        @_spi(Syntax) public func handleNamed(_ name: String) -> GesResolvedHandle? { handles[name] }
    }
}
