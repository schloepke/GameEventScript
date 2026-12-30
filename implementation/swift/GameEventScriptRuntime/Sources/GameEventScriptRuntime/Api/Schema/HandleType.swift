// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The form of a handle type's id or part: an integer with a closed range or a Text with a maximum. An id of several values is
/// a Text too, of at most its longest canonical text (specs/Schemas.md#ids-of-several-values).
public struct GesHandleKey: Sendable, Equatable {
    /// Whether the key is a Text; otherwise it is an integer Number.
    public let isText: Bool
    /// The smallest integer key; 0 for a Text.
    public let minimum: Int64
    /// The largest integer key; 0 for a Text.
    public let maximum: Int64
    /// The maximum of a Text key in UTF-8 bytes; 0 for an integer.
    public let maxLength: Int64
    // The form of an id of several values, whose Text is their canonical text; nil for any other key.
    let form: GesIdForm?

    init(isText: Bool, minimum: Int64, maximum: Int64, maxLength: Int64, form: GesIdForm? = nil) {
        self.isText = isText
        self.minimum = minimum
        self.maximum = maximum
        self.maxLength = maxLength
        self.form = form
    }

    /// Whether two keys take the same values.
    public static func == (left: GesHandleKey, right: GesHandleKey) -> Bool {
        left.isText == right.isText && left.minimum == right.minimum && left.maximum == right.maximum && left.maxLength == right.maxLength
            && left.form?.canonical == right.form?.canonical
    }
}

/// The declarative description of one `handle` declaration of a schema set: a reference type to objects that live outside
/// the host, the schema of their state and the form of their identity and version.
public final class GesHandleType: @unchecked Sendable {
    /// The resolved declaration; nil only for an internal type, which has none.
    let resolved: GesResolvedHandle!
    /// Whether the type is internal: declared by a script's `handle`, owned and stored by the host and never sent to
    /// another party (specs/Language.md#internal-stores).
    @_spi(Compiler) public let isInternal: Bool
    /// The declarations of the schema set, by name, so that a nested record of the state finds its schema.
    let declarations: [String: GesResolvedDeclaration]
    /// The names of the schema set, which checking a state document looks up; empty for an internal type.
    let names: GesSchemaSet.Names
    /// The name, without the leading `@`.
    public let name: String
    /// The module of the source that declares the type; empty when that source names none and for a type a script declares. It is
    /// not part of the canonical form or any hash (specs/Schemas.md#schema-modules).
    public let module: String
    /// The name of the state schema, without the leading `:`; empty for a type without state.
    public let stateName: String
    /// Whether the type has a state schema; a type without one only names objects and their versions.
    public var hasState: Bool { !stateName.isEmpty }
    /// The form of the id; for a type with a root and without a part its root's, since its identity is the root's id; nil
    /// for a type with a part, whose identity is its root's id and its part.
    public let id: GesHandleKey?
    /// The form of the part of a type attached to or keyed by a root; nil when it has none.
    public let part: GesHandleKey?
    /// The kind of version: a type attached to a root has its root's, a keyed type its own.
    public let version: GesHandleVersionKind
    /// What the owner does with a change request whose base no longer matches: `.reject` unless the declaration says
    /// `conflicts keep`. Owner policy only, outside the canonical form and the hashes.
    public let conflicts: GesConflictPolicy
    /// The most `@Conflict` entries the owner keeps for the type: `n` of `conflicts keep max n`, 64 for `conflicts keep`
    /// without a maximum, 0 for a type that rejects conflicts.
    public let maxConflicts: Int
    /// Whether the declaration says `without overwrite`: the owner rejects a request that overwrites without a base, written
    /// `transaction overwrite` or `remove all`, with `#overwriteForbidden`.
    public let forbidsOverwrite: Bool
    /// What happens to the entries when a transaction removes their root from the host's own storage, which keeps both: the
    /// policy of a keyed type's `on remove` clause, `.keep` without one and for a type without a root, and `.cascade` for a
    /// type attached to a root. Owner policy only, outside the canonical form and the hashes.
    public let onRemove: GesRemovePolicy
    /// The declared times of a lease type in microseconds, rounded up: how long a lease outlives its holder's last action, and
    /// how long the holder's suspended session; 0 for any other type. Owner policy only, outside the canonical form and the hashes.
    @_spi(Network) public let idleMicroseconds: Int64
    @_spi(Network) public let graceMicroseconds: Int64
    /// The most `@Conflict` entries of a `conflicts keep` type without `max n`.
    static let defaultMaxConflicts = 64
    /// The root a type is attached to or keyed by; nil for a type without a root.
    public internal(set) var root: GesHandleType?
    /// Whether the type is keyed by its root (`keyed by @Root`, or `leases @Root`): its objects have their own version,
    /// lifetime and source; otherwise a type with a root is attached to it (specs/Schemas.md#handles).
    public let isKeyed: Bool
    /// The projections of the state schema in the schema set, the projections a handle of this type can read through, in
    /// ascending name order; empty for a type without state (specs/Schemas.md#projections).
    public internal(set) var projections: [GesSchema] = []
    /// The handle hash: FNV-1a 64 over the canonical form.
    public let hash: UInt64
    /// The canonical form, which the hash runs over: the declaration and, for a type with a root, its root's.
    public let canonicalForm: String
    /// The link hash a Program records for the type: FNV-1a 64 over the canonical form followed by the line `state` and
    /// the state schema's hash, so a changed state schema fails to link as well (specs/Schemas.md#canonical-form).
    public internal(set) var linkHash: UInt64 = 0
    /// The ``GesSchema/extensionHash`` of the state schema, or 0 for a type without state: the hash of the fields that `extend schema`
    /// blocks add to the state and everything it reaches. ``hash`` and ``linkHash`` leave them out, so a Program and a host link
    /// whether or not both know them (specs/Schemas.md#extension-hash).
    public var extensionHash: UInt64 { isInternal ? 0 : resolved.state?.extensionHash ?? 0 }
    // The form of the id of several values the type or its root has; nil for a Number or Text id.
    let idForm: GesIdForm?

    init(_ handle: GesResolvedHandle, _ declarations: [String: GesResolvedDeclaration], _ names: GesSchemaSet.Names) {
        resolved = handle
        self.declarations = declarations
        self.names = names
        name = handle.name
        module = handle.scope.module
        stateName = handle.state?.name ?? ""
        isKeyed = handle.isKeyed
        let key = Self.key(handle.id)
        idForm = (handle.root ?? handle).id.idForm
        id = handle.hasPart ? nil : key
        part = handle.hasPart ? key : nil
        version = handle.versionKind
        conflicts = handle.syntax.conflicts
        maxConflicts = conflicts == .keep ? handle.syntax.maxConflicts > 0 ? handle.syntax.maxConflicts : Self.defaultMaxConflicts : 0
        forbidsOverwrite = handle.syntax.withoutOverwrite
        onRemove = handle.syntax.form == .attached ? .cascade : handle.syntax.onRemove
        idleMicroseconds = handle.idleMicroseconds
        graceMicroseconds = handle.graceMicroseconds
        canonicalForm = GesSchemaCanonical.handleForm(handle)
        hash = GesSchemaCanonical.hash(canonicalForm)
        isInternal = false
    }

    // An internal type, declared by a script's `handle` and stored by the host (specs/Language.md#internal-stores): it
    // has no schema declaration, its state is a record of the Program, and its canonical form names its identity only.
    private init(internal name: String, stateName: String, key: GesHandleKey, root: GesHandleType?, hasPart: Bool) {
        resolved = nil
        declarations = [:]
        names = GesSchemaSet.Names()
        isInternal = true
        idForm = nil
        self.name = name
        module = ""
        self.stateName = stateName
        self.root = root
        isKeyed = root != nil
        part = hasPart ? key : nil
        id = hasPart ? nil : root == nil ? key : root!.id
        version = .revision
        conflicts = .reject
        maxConflicts = 0
        forbidsOverwrite = false
        onRemove = .keep
        idleMicroseconds = 0
        graceMicroseconds = 0
        var form = "internal @" + name + " of :" + stateName
        if let root { form += " keyed by @" + root.name }
        if root == nil || hasPart {
            form += root == nil ? " with id " : " with part "
            form += key.isText ? ":Text max \(key.maxLength)" : ":Number integer between \(key.minimum) and \(key.maximum)"
        }
        form += "\n"
        if let root { form += root.canonicalForm }
        canonicalForm = form
        hash = GesSchemaCanonical.hash(form)
        linkHash = hash
    }

    /// Whether a handle of the type names an entry there can be: the id of several values is spelled canonically. Nothing else
    /// is checked, so a type with a Number or Text id takes every handle (specs/Schemas.md#ids-of-several-values).
    @_spi(Network) public func takesId(_ handle: GesHandle) -> Bool {
        guard let idForm else { return true }
        return handle.id.valueKind == .text && idForm.accepts(handle.id.asText)
    }

    /// Whether the id, or that of the type's root, is the canonical text of several values.
    @_spi(Generator) @_spi(Compiler) public var holdsIdValues: Bool { idForm != nil }

    /// The schema whose record the id of several values is, or nil for a set and every other id.
    @_spi(Generator) public var idRecord: GesSchema? {
        guard let idForm, !idForm.isSet else { return nil }
        return declarations[idForm.recordName]?.schema
    }

    /// The nodes of an id that is a set, the List and its element, with their infos; nil for a record and every other id.
    @_spi(Generator) public var idSetNodes: (nodes: [GesSchemaNode], infos: [GesSchemaNodeInfo])? {
        guard let idForm, idForm.isSet else { return nil }
        return (idForm.nodes, idForm.infos)
    }

    // Whether an entry needs its root in the host's own storage: an attached type, or a keyed one declared `on remove cascade`
    // or `on remove restrict` (specs/HostRuntime.md#entries-and-their-root).
    var livesWithRoot: Bool { onRemove != .keep }

    // Whether the type is attached to a root, whose owner's removal ends its entries on every client (specs/Network.md#attached-types).
    var isAttached: Bool { !isInternal && !isKeyed && root != nil }

    /// Whether the type holds the leases on its root's entries (`leases @Root`), a keyed type without part, version and
    /// policies (specs/Schemas.md#handles).
    @_spi(Network) public var isLease: Bool { idleMicroseconds > 0 }

    // The names of the keyed types of the schema set with `on remove cascade` or `on remove restrict` whose root this type is;
    // names, since the types hold their root. Complete before the set is published.
    var ruledTypes: [String] = []

    // The names of the types of the schema set that are attached to this one; complete before the set is published.
    var attachedTypes: [String] = []

    /// The name of the type of the schema set that holds the leases on this one's entries; nil without one.
    @_spi(Network) public internal(set) var leaseTypeName: String?

    /// Creates an internal type; `key` is the id of a type without a root, else the part (ignored when `hasPart` is false).
    @_spi(Compiler) public static func createInternal(_ name: String, _ stateName: String, _ key: GesHandleKey, _ root: GesHandleType?, _ hasPart: Bool) -> GesHandleType {
        GesHandleType(internal: name, stateName: stateName, key: key, root: root, hasPart: hasPart)
    }

    /// The name of the built-in internal type of the transaction log (specs/Language.md#transactions).
    @_spi(Compiler) public static let transactionTypeName = "Transaction"

    /// The built-in `@Transaction`: its id is the host's transaction id, its state the log entry.
    @_spi(Compiler) public static let transaction = GesHandleType(
        internal: transactionTypeName,
        stateName: transactionTypeName,
        key: GesHandleKey(isText: false, minimum: 1, maximum: .max, maxLength: 0),
        root: nil,
        hasPart: false
    )

    /// The name of the built-in internal type of parked conflicts (specs/Language.md#parked-conflicts).
    @_spi(Compiler) public static let conflictTypeName = "Conflict"

    /// The most UTF-8 bytes of a `@Conflict` part: the handle text without `@`, `/` and the path.
    static let conflictPartLength = 65535

    /// The built-in `@Conflict`: keyed by the owner's transaction id, with the conflicting entry and path as its Text part.
    @_spi(Compiler) public static let conflict = GesHandleType(
        internal: conflictTypeName,
        stateName: conflictTypeName,
        key: GesHandleKey(isText: true, minimum: 0, maximum: 0, maxLength: Int64(conflictPartLength)),
        root: transaction,
        hasPart: true
    )

    /// Creates a key of an internal type.
    @_spi(Compiler) public static func internalKey(_ isText: Bool, _ minimum: Int64, _ maximum: Int64, _ maxLength: Int64) -> GesHandleKey {
        GesHandleKey(isText: isText, minimum: minimum, maximum: maximum, maxLength: maxLength)
    }

    // Called once the state schema has its hash, after every schema of the set is complete. A type without state has its
    // handle hash as its link hash.
    // Each projection of the state adds its name and schema hash, so a Program and a host agree on what it reads.
    private(set) var baseSchema: GesBoundSchema?
    // The state schema compiled for checking and normalizing; nil without a state. Built with the set for the same reason.
    private(set) var statePlan: GesStatePlan?

    func completeLinkHash() {
        if isInternal { return }
        if let state = resolved.state {
            // The state schema bound without parameters encodes change bases (specs/HostRuntime.md#change-bases); without
            // one, because it needs parameters, the bases hash the state's JSON instead. Bound here, before the set is
            // published, so that hosts on other threads share it without synchronization.
            baseSchema = try? GesSchemaBinder.bind(state, GesSchemaParameters())
            statePlan = GesStatePlan(state, declarations, names)
            projections = Self.projections(of: state, declarations)
            var text = canonicalForm + "state " + GesSchemaCanonical.hex(state.schema!.hash) + "\n"
            for projection in projections { text += "projection " + projection.name + " " + GesSchemaCanonical.hex(projection.hash) + "\n" }
            linkHash = GesSchemaCanonical.hash(text)
        } else {
            linkHash = hash
        }
    }

    // The projections that narrow a state, in ascending name order; type names are ASCII, so bytes order them like C#.
    private static func projections(of state: GesResolvedDeclaration, _ declarations: [String: GesResolvedDeclaration]) -> [GesSchema] {
        declarations.values.filter { $0.narrows(state) }.compactMap(\.schema).sorted { GesText.scalarLess($0.name, $1.name) }
    }

    /// The names of the fields an external type's state declares, in canonical order: the positions the field operands of transaction
    /// verbs count (specs/Bytecode.md#transactions). Nil for a type without a state.
    @_spi(Compiler) public var declaredStateFields: [String]? { isInternal ? nil : resolved.state?.declaredNames }

    /// The fields of an external type's state in declaration order, as a transaction block writes them: each field's
    /// compiler type name (`number`, `quantity:m`, `list`, `union`, ...), the element type name, bound and exactness of a
    /// List with one element type. Nil for an internal type or a type without a state.
    @_spi(Compiler) public var stateFieldTypes: [(name: String, type: String, element: String?, bound: Int64, exact: Bool)]? { stateRecord(at: [])?.fields }

    /// The record that the names of a verb path lead to in an external type's state, each through a field that holds one record
    /// or a List of one record: its schema name, its fields as `stateFieldTypes` gives them and the names of its computed
    /// fields. Nil when a name leads to none, and for a type without a state.
    @_spi(Compiler) public func stateRecord(at path: [String]) -> (name: String, fields: [(name: String, type: String, element: String?, bound: Int64, exact: Bool)], computed: [String])? {
        guard !isInternal, hasState, var record = resolved.state else { return nil }
        for name in path {
            guard let field = record.fields.first(where: { $0.name == name }), field.alternatives.count == 1 else { return nil }
            var type = field.alternatives[0]
            if type.kind == .list {
                guard let element = type.element, element.count == 1 else { return nil }
                type = element[0]
            }
            guard type.kind == .reference, let next = type.reference, next.kind == .schema else { return nil }
            record = next
        }
        let fields = record.fields.map { field -> (name: String, type: String, element: String?, bound: Int64, exact: Bool) in
            let single = field.alternatives.count == 1 ? field.alternatives[0] : nil
            if let single, single.kind == .list, let element = single.element, element.count == 1 {
                return (field.name, "list", Self.compilerTypeName(element[0]), single.max ?? 0, single.exact)
            }
            return (field.name, single.map(Self.compilerTypeName) ?? "union", nil, 0, false)
        }
        return (record.name, fields, record.computed.map(\.name))
    }

    private static func compilerTypeName(_ type: GesResolvedType) -> String {
        switch type.kind {
        case .number: "number"
        case .quantity: "quantity:" + type.unit.suffix
        case .dateTime: "dateTime"
        case .yearWeek: "yearWeek"
        case .yearMonth: "yearMonth"
        default: type.kind.rawValue.lowercased()
        }
    }

    /// The state schema and the projections of an external type with a state; empty for any other.
    @_spi(Compiler) public var importedTypes: [GesSchema] {
        guard !isInternal, let state = resolved.state?.schema else { return [] }
        return [state] + projections
    }

    /// The schema types the given external types and imported schemas make known to a script (specs/Schemas.md#schema-types-in-scripts):
    /// their state schemas and projections, the imported schemas and, transitively, every schema a field names, also as a List element or Map value,
    /// each with its stored and computed fields as compiler type names. A field type without a script type name, such as a
    /// union or a shape, is empty, which the validator treats as unknown; a handle reads as its handle type as source
    /// writes it, such as `@Player(:PlayerView)~`, when the given types declare it. Internal types and types without state
    /// add none. Two declarations of one name, from types of different schema sets, conflict when their fields differ in
    /// name, order or script type (their rules, a List's bound included, do not count, and a List keeps its largest bound): the name keeps the fields of the
    /// declaration visited first and is listed in
    /// `conflicts` with the handle types (`@Name`) or imported schemas (`:Name`) that reached both declarations, in name order. The compiler's
    /// `GesSchemaTypeDefinitions` builds its records from this; the traversal stays here because the resolved schema model
    /// it reads is internal to Runtime.
    @_spi(Compiler) public static func schemaTypes(
        _ types: [String: GesHandleType],
        imported: [GesSchema] = []
    ) -> (types: [String: [(name: String, type: String, element: String?, bound: Int64, exact: Bool)]], conflicts: [(name: String, first: String, second: String)]) {
        var result: [String: [(name: String, type: String, element: String?, bound: Int64, exact: Bool)]] = [:]
        var origins: [String: String] = [:]
        var pending: [(declaration: GesResolvedDeclaration, origin: String)] = []
        for schema in imported { pending.append((schema.declaration, ":" + schema.name)) }
        for name in types.keys.sorted(by: GesText.scalarLess) {
            guard let type = types[name], !type.isInternal, let state = type.resolved.state else { continue }
            pending.append((state, "@" + name))
            for projection in type.projections { pending.append((projection.declaration, "@" + name)) }
        }

        func reach(_ type: GesResolvedType, _ origin: String) {
            if type.kind == .reference || type.kind == .failure, let reference = type.reference { pending.append((reference, origin)) }
            for alternative in type.element ?? [] { reach(alternative, origin) }
        }

        var visited = Set<ObjectIdentifier>()
        var conflicts: [String: (name: String, first: String, second: String)] = [:]
        while let (declaration, origin) = pending.popLast() {
            guard declaration.kind == .schema, !declaration.isAbstract, visited.insert(ObjectIdentifier(declaration)).inserted else { continue }
            var fields: [(name: String, type: String, element: String?, bound: Int64, exact: Bool)] = []
            for field in declaration.fields {
                for alternative in field.alternatives { reach(alternative, origin) }
                let single = field.alternatives.count == 1 ? field.alternatives[0] : nil
                if let single, single.kind == .list, let element = single.element, element.count == 1, !scriptTypeName(element[0], types).isEmpty {
                    fields.append((field.name, "list", scriptTypeName(element[0], types), single.max ?? 0, single.exact))
                } else {
                    fields.append((field.name, single.map { scriptTypeName($0, types) } ?? "", nil, 0, false))
                }
            }
            for computed in declaration.computed where !fields.contains(where: { $0.name == computed.name }) {
                fields.append((computed.name, computedTypeName(computed), nil, 0, false))
            }
            if let known = result[declaration.name] {
                if !sameFields(known, fields) {
                    if conflicts[declaration.name] == nil { conflicts[declaration.name] = (declaration.name, origins[declaration.name]!, origin) }
                } else {
                    // Declarations with the same fields may bound a List differently; the type keeps the largest bound, which
                    // the entry bound of an internal store (`[:entryBytes]`) counts, and is exact only where every
                    // declaration is exact with it.
                    result[declaration.name] = zip(known, fields).map { a, b in
                        a.bound == b.bound && a.exact == b.exact ? a : (a.name, a.type, a.element, max(a.bound, b.bound), false)
                    }
                }
            } else {
                result[declaration.name] = fields
                origins[declaration.name] = origin
            }
        }
        return (result, conflicts.values.sorted { GesText.scalarLess($0.name, $1.name) })
    }

    private static func sameFields(
        _ left: [(name: String, type: String, element: String?, bound: Int64, exact: Bool)],
        _ right: [(name: String, type: String, element: String?, bound: Int64, exact: Bool)]
    ) -> Bool {
        left.count == right.count
            && zip(left, right).allSatisfy {
                $0.name == $1.name && $0.type == $1.type && $0.element == $1.element
            }
    }

    // The script type of a schema type; empty where no script type name says the same.
    private static func scriptTypeName(_ type: GesResolvedType, _ types: [String: GesHandleType]) -> String {
        switch type.kind {
        case .boolean: "boolean"
        case .number: "number"
        case .percentage: "percentage"
        case .quantity: "quantity:" + type.unit.suffix
        case .point: "point"
        case .vector: "vector"
        case .tag: "tag"
        case .text: "text"
        case .list: "list"
        case .map: "map"
        case .range: "range"
        case .series: "series"
        case .dice: "dice"
        case .bytes: "bytes"
        case .reference:
            if let reference = type.reference, reference.kind == .schema, !reference.isAbstract { reference.name } else { "" }
        case .handle:
            if let handle = type.handle, let declared = types[handle.name], !declared.isInternal {
                "@" + handle.name + (type.projection.map { "(:" + $0.name + ")" } ?? "") + (type.versioned ? "~" : "")
            } else {
                ""
            }
        default: ""
        }
    }

    private static func computedTypeName(_ computed: GesResolvedComputed) -> String {
        switch computed.kind {
        case .boolean: "boolean"
        case .number: "number"
        case .percentage: "percentage"
        case .quantity: "quantity:" + computed.unit.suffix
        case .point: "point"
        case .vector: "vector"
        default: ""
        }
    }

    /// The projection of this type's state with a name, or nil when none of that name narrows it.
    @_spi(Compiler) public func findProjection(_ name: String) -> GesSchema? { projections.first { $0.name == name } }

    /// The nodes of the type on its own, with its version when it has one, which schema code generation lays out.
    /// The named type the id or part is written as, without `:`, as a field's `named`; a part-less type's is its root's id.
    /// Empty for one written in place.
    @_spi(Generator) public var keyNamed: String { resolved?.id.named ?? "" }

    @_spi(Generator) public func bindNodes() throws -> (nodes: [GesSchemaNode], infos: [GesSchemaNodeInfo]) { try GesSchemaBinder.bindHandle(resolved) }

    private static func key(_ type: GesResolvedType) -> GesHandleKey {
        if type.kind == .text { return GesHandleKey(isText: true, minimum: 0, maximum: 0, maxLength: type.max ?? 0, form: type.idForm) }
        return GesHandleKey(isText: false, minimum: integer(type.constraints.lower!), maximum: integer(type.constraints.upper!), maxLength: 0)
    }

    private static func integer(_ value: GesResolvedValue) -> Int64 {
        var result = value.value.significand
        for _ in 0..<max(value.value.exponent, 0) { result *= 10 }
        return result
    }
}

/// A resolved `handle` declaration.
final class GesResolvedHandle {
    let name: String
    let offset: Int
    let scope: GesFileScope
    let syntax: GesSchemaDeclarationSyntax
    /// The state schema; nil for a type without state.
    var state: GesResolvedDeclaration?
    /// The root a type is attached to or keyed by, which has no root itself.
    var root: GesResolvedHandle?
    /// The id, or the part of a type with a root; a type with a root and without a part has its root's id.
    var id: GesResolvedType! {
        get { ownId ?? root!.id }
        set { ownId = newValue }
    }
    private var ownId: GesResolvedType?
    /// The type of a revision, an integer Number with an optional range.
    var revision: GesResolvedType?
    /// The public description, which the schema set holds. It holds this handle, so this side is weak.
    weak var publicType: GesHandleType?

    init(name: String, offset: Int, scope: GesFileScope, syntax: GesSchemaDeclarationSyntax) {
        self.name = name
        self.offset = offset
        self.scope = scope
        self.syntax = syntax
    }

    /// Whether a type with a root names a part of it; one without a part is one per root and keyed by the root's id.
    var hasPart: Bool { root != nil && syntax.id != nil }

    /// A type keyed by its root; a lease type is one.
    var isKeyed: Bool { syntax.form == .keyed || syntax.form == .lease }

    var isLease: Bool { syntax.form == .lease }

    /// Whether a lease type names this type as its root; a root has at most one.
    var leased = false

    var idleMicroseconds: Int64 = 0
    var graceMicroseconds: Int64 = 0

    var attached: Bool { syntax.form == .attached }

    /// The declared version, or for a type attached to a root its root's.
    var versionKind: GesHandleVersionKind { syntax.form == .attached ? root!.versionKind : syntax.version }

    /// The type whose version a handle carries: an attached type's root, otherwise the type itself.
    var versionOwner: GesResolvedHandle { syntax.form == .attached ? root! : self }

    var versioned: Bool { versionKind != .none }

    /// `handle X` with its form and root, the id or part, the version of a type that is not attached and `stateless` for a
    /// type without state; the state's own hash joins only the link hash. A lease type writes the keyed type it is, without its
    /// times.
    func writeCanonical(_ output: inout String) {
        output += "handle " + name
        switch syntax.form {
        case .attached: output += " attached " + root!.name
        case .keyed, .lease: output += " keyed " + root!.name
        case .plain: break
        }
        output += "\n"
        if state == nil { output += "stateless\n" }
        if root == nil || hasPart {
            output += root == nil ? "id " : "part "
            GesSchemaCanonical.writeHandleType(id, &output)
            output += "\n"
        }
        if syntax.form == .attached { return }
        output += "version "
        switch syntax.version {
        case .none: output += "none"
        case .gesHash: output += "hash(#ges)"
        case .sha1: output += "hash(#sha1)"
        case .sha256: output += "hash(#sha256)"
        case .revision:
            output += "revision "
            GesSchemaCanonical.writeHandleType(revision!, &output)
        }
        output += "\n"
    }
}
