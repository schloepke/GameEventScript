// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private typealias Code = GesSchemaDiagnostic

/// The side a network route starts from.
public enum GesNetworkSide: Sendable, Equatable {
    /// The route goes from the client to the server.
    case client
    /// The route goes from the server to the client.
    case server
}

/// How a network route carries its root.
public enum GesNetworkVerb: Sendable, Equatable {
    /// The route sends single values of a schema, a message or a message set.
    case sends
    /// The route publishes the states of a schema, a topic.
    case publishes
}

/// The delivery class of a network route.
public enum GesNetworkClass: Sendable, Equatable {
    /// Every message arrives once, in order.
    case reliable
    /// Only the newest message counts; an older one may be dropped.
    case latest
    /// Reliable, in order, and sent only when no other message waits.
    case bulk
}

/// One route of a network. Immutable.
public final class GesNetworkRoute: @unchecked Sendable {
    /// The route's position in its network, counting from 0.
    public let index: Int
    /// The side the route starts from.
    public let side: GesNetworkSide
    /// Whether the route sends or publishes.
    public let verb: GesNetworkVerb
    /// The schema, message or message set the route carries.
    public let root: GesSchema
    /// The delivery class.
    public let deliveryClass: GesNetworkClass
    /// The shortest interval between two updates of a topic in microseconds, rounded up; 0 without a rate.
    public let rateMicroseconds: Int64

    init(index: Int, side: GesNetworkSide, verb: GesNetworkVerb, root: GesSchema, deliveryClass: GesNetworkClass, rateMicroseconds: Int64) {
        self.index = index
        self.side = side
        self.verb = verb
        self.root = root
        self.deliveryClass = deliveryClass
        self.rateMicroseconds = rateMicroseconds
    }

    /// The route's channel on the wire, its index plus 1.
    public var channel: Int { index + 1 }
}

/// One view of an `owns` route of a network: the side that owns the objects of a handle type and what the other side reads of
/// them. A route without a block has one view, a block one per `as` line. Immutable.
public final class GesNetworkOwner: @unchecked Sendable {
    /// The side that owns the objects and can resolve their handles.
    public let side: GesNetworkSide
    /// The owned handle type, which is never attached to a root.
    public let handle: GesHandleType
    /// The projection of `owns @Unit as :UnitPublic` or of the line `as :UnitPublic`, the view of the state the other side
    /// reads; nil when it reads the full state.
    public let projection: GesSchema?
    /// Whether the route is written `sending state`: the owner sends the state the other side reads with each handle
    /// instead of leaving it to a resolve.
    public let sendsState: Bool
    /// Whether the route is written `accepting changes from` the other side: the owner takes change requests to the type
    /// from it (specs/HostRuntime.md#change-requests); without it, it rejects them with `noRight`.
    public let acceptsChanges: Bool
    // The checked rule of `accepting changes from side where rule`; nil without one.
    @_spi(Syntax) public let changeRule: GesResolvedComputed?
    // The checked rule of `visible where rule` (specs/Network.md#visibility-rules); nil without one.
    @_spi(Syntax) public let rule: GesResolvedComputed?

    /// The visibility rule of `owns @X visible where rule` as a generated layout describes it; nil without one.
    @_spi(Syntax) public var visibility: GesSchemaComputedFieldInfo? { rule.map { GesSchemaComputedFieldInfo($0, handle.names, name: "", projection: "") } }

    init(
        side: GesNetworkSide,
        handle: GesHandleType,
        projection: GesSchema?,
        sendsState: Bool,
        acceptsChanges: Bool,
        changeRule: GesResolvedComputed?,
        rule: GesResolvedComputed?
    ) {
        self.side = side
        self.handle = handle
        self.projection = projection
        self.sendsState = sendsState
        self.acceptsChanges = acceptsChanges
        self.changeRule = changeRule
        self.rule = rule
    }
}

// An `attached @Part` line of an `owns` block: the store of a type attached to the owned root, with clauses of its own.
@_spi(Syntax) public final class GesNetworkAttached {
    /// The side that owns the entries, which is that of the block.
    public let side: GesNetworkSide
    /// The attached handle type.
    public let handle: GesHandleType
    // The state schema, held strongly like the owners' states.
    @_spi(Syntax) public let state: GesSchema
    /// Whether the line is written `sending state`.
    public let sendsState: Bool
    /// Whether the line is written `accepting changes from` the other side.
    public let acceptsChanges: Bool
    @_spi(Syntax) public let changeRule: GesResolvedComputed?
    @_spi(Syntax) public let rule: GesResolvedComputed?

    /// The visibility rule of the line as a generated layout describes it; nil without one.
    public var visibility: GesSchemaComputedFieldInfo? { rule.map { GesSchemaComputedFieldInfo($0, handle.names, name: "", projection: "") } }

    init(side: GesNetworkSide, handle: GesHandleType, state: GesSchema, sendsState: Bool, acceptsChanges: Bool, changeRule: GesResolvedComputed?, rule: GesResolvedComputed?) {
        self.side = side
        self.handle = handle
        self.state = state
        self.sendsState = sendsState
        self.acceptsChanges = acceptsChanges
        self.changeRule = changeRule
        self.rule = rule
    }
}

/// A `subscribes` route of a network: the view of a store the side that does not own it subscribes to as a whole on every
/// connection (specs/Network.md#static-subscriptions). Immutable.
public final class GesNetworkSubscription: @unchecked Sendable {
    /// The subscribing side, which does not own the store.
    public let side: GesNetworkSide
    /// The handle type.
    public let handle: GesHandleType
    /// The projection of the subscribed view, also when the route names none and the rule for an unnamed view selects it; nil
    /// for the full state.
    public let projection: GesSchema?

    init(side: GesNetworkSide, handle: GesHandleType, projection: GesSchema?) {
        self.side = side
        self.handle = handle
        self.projection = projection
    }
}

// A party value of a network (specs/Network.md#party-values): its name and type, a handle type, a Boolean, a closed Tag or a
// number.
@_spi(Syntax) public final class GesResolvedParty {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let type: GesResolvedType
    let offset: Int

    init(name: String, type: GesResolvedType, offset: Int) {
        self.name = name
        self.type = type
        self.offset = offset
    }

    // The type as the network hash and the generation layout write it.
    var canonicalType: String {
        var text = ""
        GesSchemaCanonical.writePartyType(type, &text)
        return text
    }
}

// A network while its set loads, when the public descriptions of schemas and handle types do not exist yet.
final class GesResolvedNetwork {
    struct Route {
        let side: GesNetworkSide
        let verb: GesNetworkVerb
        let root: GesResolvedDeclaration
        let deliveryClass: GesNetworkClass
        let rateMicroseconds: Int64
    }

    // One view of an `owns` route.
    struct Owner {
        let side: GesNetworkSide
        let type: GesResolvedHandle
        let projection: GesResolvedDeclaration?
        let sendsState: Bool
        let acceptsChanges: Bool
        let inBlock: Bool
        let changeRule: GesResolvedComputed?
        let rule: GesResolvedComputed?

        // The schema the other side reads, the projection or else the state; nil for a type without state.
        var view: GesResolvedDeclaration? { projection ?? type.state }
    }

    // An `attached` line of an `owns` block.
    struct Attached {
        let side: GesNetworkSide
        let type: GesResolvedHandle
        let sendsState: Bool
        let acceptsChanges: Bool
        let changeRule: GesResolvedComputed?
        let rule: GesResolvedComputed?
    }

    struct Subscription {
        let side: GesNetworkSide
        let type: GesResolvedHandle
        let projection: GesResolvedDeclaration?
    }

    let syntax: GesSchemaDeclarationSyntax
    let scope: GesFileScope
    // The network's name and the party values that a broken part of it may declare.
    let declaration: GesResolvedDeclaration
    var parties: [GesResolvedParty] = []
    var routes: [Route] = []
    var owners: [Owner] = []
    var attached: [Attached] = []
    var subscriptions: [Subscription] = []
    // The attached types with a store.
    var attachedStores: [GesResolvedHandle] = []
    // Whether it may own a type that its text does not tell.
    var mayOwnAny: Bool
    // The types of the owns routes, and those of them that are not known completely.
    var owned: Set<ObjectIdentifier> = []
    var broken: Set<ObjectIdentifier> = []

    init(_ syntax: GesSchemaDeclarationSyntax, _ scope: GesFileScope) {
        self.syntax = syntax
        self.scope = scope
        declaration = GesResolvedDeclaration(kind: .schema, name: syntax.name, offset: syntax.offset, scope: scope, syntax: syntax, tags: [])
        mayOwnAny = syntax.isIncomplete
    }

    // Whether the owners of a type are not known, so that nothing that needs them is judged.
    func isUnknown(_ root: GesResolvedHandle) -> Bool { mayOwnAny || broken.contains(ObjectIdentifier(root)) }
}

/// A network declaration: the routes of one client–server pair. Immutable; it can be bound any number of times.
public final class GesNetwork: @unchecked Sendable {
    /// The declared name without the leading `:`.
    public let name: String
    /// The module of the source that declares the network; empty when that source names none. It is not part of the canonical form
    /// or the hash (specs/Schemas.md#schema-modules).
    public let module: String
    /// Whether the network says `trim text from client`: the Texts its client sends are input, whose white space at both ends
    /// does not count unless their type is untrimmed (specs/Network.md#trimmed-text).
    public let trimsText: Bool
    /// The routes in declared order; a route's position is its index.
    public let routes: [GesNetworkRoute]
    /// The views of the `owns` routes in ascending scalar order of the handle type's name, those of one type with the full state
    /// first and then in ascending scalar order of the projection's name; they have no route index.
    public let owners: [GesNetworkOwner]
    /// The `subscribes` routes in the order of the stores they name, by handle type and view: the stores the side that does not own
    /// them subscribes to as a whole on every connection (specs/Network.md#static-subscriptions). They have no route index.
    public let subscriptions: [GesNetworkSubscription]
    /// The `attached` lines of the blocks in ascending scalar order of the handle type's name.
    @_spi(Syntax) public let attached: [GesNetworkAttached]
    // The state of each owner and the stores, taken while the schema set exists. The resolved declarations hold their
    // public descriptions only weakly, so these strong references keep a network bindable without its set.
    let ownerStates: [GesSchema?]
    let storePlans: [GesNetworkStore.Plan]
    // The names of the schema set, which own the handles the party values and rules name.
    private let names: GesSchemaSet.Names
    // The party values in declared order (specs/Network.md#party-values).
    @_spi(Syntax) public let parties: [GesResolvedParty]

    /// The party values in declared order, each with its name and its type in the canonical form.
    @_spi(Syntax) public var partyTypes: [(name: String, type: String)] { parties.map { ($0.name, $0.canonicalType) } }

    /// The party values in declared order as generated code holds them: name, type (`.handle`, `.boolean`, `.tag`, `.number`,
    /// `.quantity` or `.percentage`), the handle type's name without `@` (empty otherwise), the closed set of a Tag in
    /// declared order (empty otherwise), whether a number is whole, its unit and its declared bounds, infinite without one.
    @_spi(Syntax) public var partyDescriptions: [(name: String, kind: GesSchemaTypeKind, handle: String, tags: [String], isInteger: Bool, unit: GesQuantityUnit, lower: Double, upper: Double)] {
        parties.map { party in
            let type = party.type
            return (
                name: party.name,
                kind: type.kind,
                handle: type.handle?.name ?? "",
                tags: type.tags ?? [],
                isInteger: type.constraints.integer,
                unit: type.unit,
                lower: type.constraints.lower.map { Double($0.value.canonical)! } ?? -Double.infinity,
                upper: type.constraints.upper.map { Double($0.value.canonical)! } ?? Double.infinity
            )
        }
    }

    /// Whether the owners alone do not tell the stores: a type has several views, or an attached type that a route without a
    /// block would give a store has a line or none. Every other network equals one without a block.
    @_spi(Syntax) public let hasBlockStores: Bool

    // The attached types with state that the network reaches and whose root's block has no line for them, by name; they have no
    // store (specs/Network.md#attached-types).
    let unshared: [GesResolvedHandle]

    // The views of an owned type; none for another type.
    @_spi(Syntax) public func views(_ handle: GesResolvedHandle) -> [GesNetworkOwner] { owners.filter { $0.handle.resolved === handle } }

    init(_ resolved: GesResolvedNetwork, _ names: GesSchemaSet.Names) {
        self.names = names
        trimsText = resolved.syntax.trimIndex != nil
        parties = resolved.parties
        name = resolved.syntax.name
        module = resolved.scope.module
        routes = resolved.routes.enumerated().map { index, route in
            GesNetworkRoute(index: index, side: route.side, verb: route.verb, root: route.root.schema!, deliveryClass: route.deliveryClass, rateMicroseconds: route.rateMicroseconds)
        }
        owners = resolved.owners.map { owner in
            GesNetworkOwner(
                side: owner.side,
                handle: owner.type.publicType!,
                projection: owner.projection?.schema,
                sendsState: owner.sendsState,
                acceptsChanges: owner.acceptsChanges,
                changeRule: owner.changeRule,
                rule: owner.rule
            )
        }
        attached = resolved.attached.map { line in
            GesNetworkAttached(
                side: line.side,
                handle: line.type.publicType!,
                state: line.type.state!.schema!,
                sendsState: line.sendsState,
                acceptsChanges: line.acceptsChanges,
                changeRule: line.changeRule,
                rule: line.rule
            )
        }
        subscriptions = resolved.subscriptions.map { GesNetworkSubscription(side: $0.side, handle: $0.type.publicType!, projection: $0.projection?.schema) }
        ownerStates = owners.map { $0.handle.resolved.state?.schema }
        storePlans = GesNetworkStore.plan(resolved)
        let several = zip(owners, owners.dropFirst()).contains { $0.handle.resolved === $1.handle.resolved }
        unshared = GesNetworkStore.attached(resolved, blocks: true).filter { handle in !resolved.attachedStores.contains { $0 === handle } }
        hasBlockStores = several || !attached.isEmpty || !unshared.isEmpty
    }

    /// Binds every route root with the same parameter values.
    /// - Parameter parameters: The values of the parameters the roots reach, if they reach any.
    /// - Returns: The immutable bound network.
    /// - Throws: `GesSchemaError` when a root cannot be bound, as for `GesSchema.bind(parameters:)`.
    public func bind(parameters: GesSchemaParameters = GesSchemaParameters()) throws -> GesBoundNetwork {
        GesBoundNetwork(network: self, roots: try routes.map { try $0.root.bind(parameters: parameters) }, stores: try storePlans.enumerated().map { try $1.bind($0, routes.count, parameters) })
    }
}

/// A store a network synchronizes (specs/Network.md#stores): one view of an owned type with state, or a type attached to an
/// owned root. Its owner answers the other side's index and resolve requests on the store's channel. Immutable.
public final class GesNetworkStore: @unchecked Sendable {
    /// The store's position among the network's stores, counting from 0.
    public let index: Int
    /// The store's channel on the wire: the route count plus its index plus 1.
    public let channel: Int
    /// The handle type whose objects the store holds.
    public let type: GesHandleType
    /// The side that owns the objects and answers requests.
    public let side: GesNetworkSide
    /// The projection of the state the other side reads; nil when it reads the full state.
    public let projection: GesSchema?
    /// The view the other side reads: the projection, or else the type's state.
    public let view: GesSchema
    /// The view bound to the network's parameter values, the encoding of each entry.
    public let boundView: GesBoundSchema
    /// Whether the owner sends the view state with each handle its routes carry (`sending state`).
    public let sendsState: Bool
    /// Whether the owner takes change requests to the store's entries from the other side (`accepting changes from` on the
    /// route of the type or of its root).
    public let acceptsChanges: Bool
    /// Whether the side that does not own the store subscribes to it as a whole on every connection (`subscribes`,
    /// specs/Network.md#static-subscriptions).
    public let subscribed: Bool
    /// Whether the entries of a type with versions carry none, since the version would tell of changes the view does not show
    /// (specs/Network.md#stores).
    @_spi(Syntax) public let hidesVersion: Bool
    // The rule of `accepting changes from side where rule`; nil without one.
    @_spi(Syntax) public let changeRule: GesResolvedComputed?
    // The store's visibility rule and the network's party values it reads; nil without a rule.
    @_spi(Syntax) public let rule: GesResolvedComputed?
    @_spi(Syntax) public let parties: [GesResolvedParty]

    /// Whether the store's owner tests a visibility rule (specs/Network.md#visibility-rules) before it shows an entry.
    @_spi(Syntax) public var hasVisibilityRule: Bool { rule != nil }
    /// Whether the store has a rule for the changes the other side may request.
    @_spi(Syntax) public var hasChangeRule: Bool { changeRule != nil }

    init(_ plan: Plan, index: Int, channel: Int, boundView: GesBoundSchema) {
        self.index = index
        self.channel = channel
        self.boundView = boundView
        type = plan.type
        side = plan.side
        projection = plan.projection
        view = plan.view
        sendsState = plan.sendsState
        acceptsChanges = plan.acceptsChanges
        subscribed = plan.subscribed
        hidesVersion = plan.hidesVersion
        changeRule = plan.changeRule
        rule = plan.rule
        parties = plan.parties
    }

    // What a store needs besides the parameter values; it holds the type and view strongly.
    struct Plan {
        @_spi(Syntax) public let type: GesHandleType
        let side: GesNetworkSide
        @_spi(Syntax) public let projection: GesSchema?
        let view: GesSchema
        let sendsState: Bool
        let acceptsChanges: Bool
        let subscribed: Bool
        @_spi(Syntax) public let hidesVersion: Bool
        @_spi(Syntax) public let changeRule: GesResolvedComputed?
        @_spi(Syntax) public let rule: GesResolvedComputed?
        @_spi(Syntax) public let parties: [GesResolvedParty]

        func bind(_ index: Int, _ routeCount: Int, _ parameters: GesSchemaParameters) throws -> GesNetworkStore {
            GesNetworkStore(self, index: index, channel: routeCount + index + 1, boundView: try view.bind(parameters: parameters))
        }
    }

    // Whether the view of an owned type with the given number of views hides its version, which counts changes of the whole
    // object: a projection among several views, and every view where the lines of attached types hide it. The content hash covers
    // only what the view itself shows and stays.
    static func hides(_ type: GesResolvedHandle, _ projected: Bool, _ views: Int, _ lines: Bool) -> Bool {
        type.versionKind != .none && type.versionKind != .gesHash && (lines || views > 1 && projected)
    }

    // Whether the attached lines of a root's block hide its version, which may count changes of the attached state: with several
    // views or a rule in the block. Otherwise the block equals a route without one, whose stores carry the version.
    static func linesHide(_ root: GesResolvedHandle, _ network: GesResolvedNetwork) -> Bool {
        let lines = network.attached.filter { $0.type.root === root }
        let views = network.owners.filter { $0.type === root }
        return !lines.isEmpty
            && (views.count > 1 || lines.contains { $0.changeRule != nil || $0.rule != nil } || views.contains { $0.changeRule != nil || $0.rule != nil })
    }

    // The stores of a network: every view of an owned type with state in the order of the owners, then by name the attached types
    // with a store. Runs while the schema set exists.
    static func plan(_ network: GesResolvedNetwork) -> [Plan] {
        func subscribed(_ type: GesResolvedHandle, _ projection: GesResolvedDeclaration?) -> Bool {
            network.subscriptions.contains { $0.type === type && $0.projection === projection }
        }

        var plans: [Plan] = []
        for owner in network.owners {
            guard let view = owner.view, owner.type.state != nil else { continue }
            let views = network.owners.count { $0.type === owner.type }
            plans.append(
                Plan(
                    type: owner.type.publicType!,
                    side: owner.side,
                    projection: owner.projection?.schema,
                    view: view.schema!,
                    sendsState: owner.sendsState,
                    acceptsChanges: owner.acceptsChanges,
                    subscribed: subscribed(owner.type, owner.projection),
                    hidesVersion: hides(owner.type, owner.projection != nil, views, linesHide(owner.type, network)),
                    changeRule: owner.changeRule,
                    rule: owner.rule,
                    parties: network.parties
                )
            )
        }
        for handle in network.attachedStores {
            let line = network.attached.first { $0.type === handle }
            let root = network.owners.first { $0.type === handle.root }!
            plans.append(
                Plan(
                    type: handle.publicType!,
                    side: root.side,
                    projection: nil,
                    view: handle.state!.schema!,
                    sendsState: line?.sendsState ?? root.sendsState,
                    acceptsChanges: line?.acceptsChanges ?? root.acceptsChanges,
                    subscribed: subscribed(handle, nil),
                    hidesVersion: line != nil && handle.versioned && linesHide(handle.root!, network),
                    changeRule: line?.changeRule,
                    rule: line?.rule,
                    parties: network.parties
                )
            )
        }
        return plans
    }

    // The attached types with a store, by name, which follow the views of the owned types: those of `attached` lines and those
    // with state attached to a root owned without a block that a route root, a store view or a subscribes route reaches; with
    // `blocks` also those a block leaves without a store.
    static func attached(_ network: GesResolvedNetwork, blocks: Bool = false) -> [GesResolvedHandle] {
        var owned: Set<ObjectIdentifier> = []
        for owner in network.owners where blocks || !owner.inBlock { owned.insert(ObjectIdentifier(owner.type)) }
        var declarations = network.routes.map(\.root) + network.owners.compactMap(\.view)
        var attached: [GesResolvedHandle] = []
        var attachedNames = Set<String>()
        for handle in network.attached.map(\.type) + network.subscriptions.map(\.type) {
            if handle.attached, let state = handle.state, attachedNames.insert(handle.name).inserted {
                attached.append(handle)
                declarations.append(state)
            }
        }
        var visited = Set<ObjectIdentifier>()
        var next = 0
        while next < declarations.count {
            for (handle, _) in GesNetworkReach.handles(declarations[next], &visited) {
                guard handle.attached, let state = handle.state, let root = handle.root, owned.contains(ObjectIdentifier(root)), attachedNames.insert(handle.name).inserted else { continue }
                attached.append(handle)
                declarations.append(state)
            }
            next += 1
        }
        attached.sort { GesText.scalarLess($0.name, $1.name) }
        return attached
    }

    // The listed view that a handle with this projection, nil for the full state, reads (specs/Network.md#reading-handles): the
    // only one; or among several the nearest the projection selects from without dropping a `where`; nil when there is none.
    @_spi(Syntax) public static func read(_ state: GesResolvedDeclaration, _ projection: GesResolvedDeclaration?, _ views: [GesResolvedDeclaration]) -> Int? {
        if views.count == 1 { return 0 }
        var view: GesResolvedDeclaration? = projection ?? state
        while let current = view {
            if let index = views.firstIndex(where: { $0 === current }) { return index }
            if current === state || current.filter != nil { return nil }
            view = current.source
        }
        return nil
    }
}

// The handle types a declaration reaches at any depth, each with the projections it is read through, nil for the full state:
// through fields, union members, List and Map elements and references.
enum GesNetworkReach {
    static func handles(_ declaration: GesResolvedDeclaration, _ visited: inout Set<ObjectIdentifier>) -> [(handle: GesResolvedHandle, projection: GesResolvedDeclaration?)] {
        var result: [(handle: GesResolvedHandle, projection: GesResolvedDeclaration?)] = []
        var pending: [GesResolvedDeclaration] = []
        if visited.insert(ObjectIdentifier(declaration)).inserted { pending.append(declaration) }
        var types: [GesResolvedType] = []
        while let current = pending.popLast() {
            for member in current.members where visited.insert(ObjectIdentifier(member)).inserted { pending.append(member) }
            for field in current.fields { types.append(contentsOf: field.alternatives) }
            while let type = types.popLast() {
                if let handle = type.handle, !result.contains(where: { $0.handle === handle && $0.projection === type.projection }) { result.append((handle, type.projection)) }
                if let element = type.element { types.append(contentsOf: element) }
                if let reference = type.reference, visited.insert(ObjectIdentifier(reference)).inserted { pending.append(reference) }
            }
        }
        return result
    }
}

/// A network bound to parameter values. Immutable; it can be shared between threads and connections.
public final class GesBoundNetwork: @unchecked Sendable {
    /// The declaration this binding comes from.
    public let network: GesNetwork
    /// The bound root of each route, by route index.
    public let roots: [GesBoundSchema]
    /// The canonical form the network hash runs over.
    public let canonicalForm: String
    /// The network hash: FNV-1a 64 over the canonical form, which the handshake compares.
    public let hash: UInt64
    /// The stores the network synchronizes, by store index (specs/Network.md#stores).
    public let stores: [GesNetworkStore]
    // The stores of a handle type in store order, the declarations of their views, and the store that a lookup without a view
    // gives.
    private typealias TypeStores = (views: [GesNetworkStore], declarations: [GesResolvedDeclaration], unnamed: GesNetworkStore?)
    private let storesByType: [String: TypeStores]
    private let carries: [Bool]
    private let trims: [Bool]

    // The stores of the attached types by the name of their root, and the sides that own the attached types a block names no
    // line for.
    private let attachedByRoot: [String: [GesNetworkStore]]
    private let unshared: [String: GesNetworkSide]

    init(network: GesNetwork, roots: [GesBoundSchema], stores: [GesNetworkStore]) {
        self.network = network
        self.roots = roots
        self.stores = stores
        var byType: [String: TypeStores] = [:]
        for store in stores where byType[store.type.name] == nil {
            // The full state comes first; without it, only a single view needs no name.
            let views = stores.filter { $0.type.name == store.type.name }
            byType[store.type.name] = (views, views.map { $0.view.declaration }, store.projection == nil || views.count == 1 ? store : nil)
        }
        storesByType = byType
        severalViews = byType.values.contains { $0.views.count > 1 }
        hasLeaseStores = stores.contains { $0.type.isLease }
        attachedByRoot = Dictionary(grouping: stores.filter { $0.type.isAttached }) { $0.type.root!.name }
        unshared = Dictionary(uniqueKeysWithValues: network.unshared.map { ($0.name, network.views($0.root!)[0].side) })
        var carries = [Bool](repeating: false, count: roots.count)
        for index in 0..<roots.count {
            let route = network.routes[index]
            if route.deliveryClass == .bulk { continue }
            var visited = Set<ObjectIdentifier>()
            for (handle, projection) in GesNetworkReach.handles(route.root.declaration, &visited) {
                if let store = Self.readStore(byType, handle, projection), store.sendsState, store.side == route.side { carries[index] = true }
            }
        }
        self.carries = carries
        trims = roots.indices.map { network.trimsText && network.routes[$0].side == .client && roots[$0].holdsTrimmed }
        var text = "gesn1\nnetwork \(network.name)\n"
        for (index, route) in network.routes.enumerated() {
            text += "route \(route.side == .client ? "client" : "server") \(route.verb == .sends ? "sends" : "publishes") \(route.root.name) "
            text += "\(Self.className(route.deliveryClass)) \(route.rateMicroseconds) \(GesSchemaCanonical.hex(roots[index].bindingHash))\n"
        }
        // One line per party value in declared order (specs/Network.md#network-hash).
        for party in network.parties { text += "party \(party.name) \(party.canonicalType)\n" }
        if network.trimsText { text += "trim client\n" }
        for (index, owner) in network.owners.enumerated() {
            text += "owns \(owner.side == .client ? "client" : "server") \(owner.handle.name) \(GesSchemaCanonical.hex(owner.handle.hash)) "
            text += network.ownerStates[index].map { GesSchemaCanonical.hex($0.hash) } ?? "none"
            if let projection = owner.projection { text += " as \(projection.name) \(GesSchemaCanonical.hex(projection.hash))" }
            if owner.sendsState { text += " sending" }
            Self.rights(owner.acceptsChanges, owner.changeRule, owner.rule, &text)
            text += "\n"
            if index + 1 < network.owners.count && network.owners[index + 1].handle.resolved === owner.handle.resolved { continue }
            // An attached line with a rule follows the views of its root; one without is told by its store line alone.
            for line in network.attached where line.handle.resolved.root === owner.handle.resolved && (line.changeRule != nil || line.rule != nil) {
                text += "attached \(line.side == .client ? "client" : "server") \(line.handle.name) \(GesSchemaCanonical.hex(line.handle.hash)) \(GesSchemaCanonical.hex(line.state.hash))"
                Self.rights(line.acceptsChanges, line.changeRule, line.rule, &text)
                text += "\n"
            }
        }
        for store in stores {
            text += "store \(store.type.name) \(store.side == .client ? "client" : "server") \(store.view.name) \(GesSchemaCanonical.hex(store.boundView.bindingHash))"
            if store.sendsState { text += " sending" }
            if store.acceptsChanges { text += " accepting" }
            if store.subscribed { text += " subscribed" }
            text += "\n"
        }
        canonicalForm = text
        hash = GesSchemaCanonical.hash(text)
    }

    // ` accepting [where <rule>]` and ` visible <rule>`, each only when declared.
    private static func rights(_ accepts: Bool, _ changes: GesResolvedComputed?, _ visible: GesResolvedComputed?, _ text: inout String) {
        if accepts { text += " accepting" }
        if let changes {
            text += " where "
            GesComputedCanonical.write(changes.expression, &text)
        }
        if let visible {
            text += " visible "
            GesComputedCanonical.write(visible.expression, &text)
        }
    }

    /// Returns the store of a handle type when no view is named: that of the full state, or else of the only view
    /// (specs/Network.md#choosing-a-view).
    /// - Parameter typeName: The handle type's name without `@`.
    /// - Returns: The store, or nil when the network has none for the type or several views without the full state.
    public func findStore(_ typeName: String) -> GesNetworkStore? { storesByType[typeName]?.unnamed }

    /// Returns the store of exactly one view of a handle type.
    /// - Parameters:
    ///   - typeName: The handle type's name without `@`.
    ///   - viewName: The name of the store's `view` without `:`, a projection or the state schema.
    /// - Returns: The store, or nil when the network has none for the view.
    public func findStore(_ typeName: String, _ viewName: String) -> GesNetworkStore? { storesByType[typeName]?.views.first { $0.view.name == viewName } }

    /// Whether the network lists several views of any handle type.
    @_spi(Syntax) public let severalViews: Bool

    // Whether the network lists a lease type, whose entries are seen only with the entry they stand for (specs/Network.md#who-sees-a-lease).
    @_spi(Syntax) public let hasLeaseStores: Bool

    /// The stores of a handle type, one per listed view in store order; empty without one.
    /// - Parameter typeName: The handle type's name without `@`.
    @_spi(Syntax) public func views(_ typeName: String) -> [GesNetworkStore] { storesByType[typeName]?.views ?? [] }

    /// The stores of the types attached to a root type, whose entries live with those of the root (specs/Network.md#attached-types).
    /// - Parameter rootName: The root type's name without `@`.
    @_spi(Syntax) public func attachedStores(_ rootName: String) -> [GesNetworkStore] { attachedByRoot[rootName] ?? [] }

    /// The side that owns an attached type the network reaches whose root's block has no line for it, so that it has no store;
    /// nil for every other type.
    /// - Parameter typeName: The handle type's name without `@`.
    @_spi(Syntax) public func unsharedSide(_ typeName: String) -> GesNetworkSide? { unshared[typeName] }

    // The store a handle with this projection, nil for the full state, reads (specs/Network.md#reading-handles); nil without one.
    func readStore(_ handle: GesResolvedHandle, _ projection: GesResolvedDeclaration?) -> GesNetworkStore? { Self.readStore(storesByType, handle, projection) }

    /// The store a handle of a type reads through a projection; nil without one.
    /// - Parameters:
    ///   - type: The handle type.
    ///   - projection: The projection, or nil for the full state.
    @_spi(Syntax) public func readStore(_ type: GesHandleType, _ projection: GesSchema?) -> GesNetworkStore? { readStore(type.resolved, projection?.declaration) }

    /// The store a handle of a type reads by the name of its projection; nil without one, also for a projection its type does not have.
    /// - Parameters:
    ///   - typeName: The handle type's name without `@`.
    ///   - projectionName: The projection's name without `:`, empty for the full state.
    @_spi(Syntax) public func readStore(_ typeName: String, _ projectionName: String) -> GesNetworkStore? {
        guard let stores = storesByType[typeName] else { return nil }
        if stores.views.count == 1 { return stores.views[0] }
        let type = stores.views[0].type
        if projectionName.isEmpty { return readStore(type.resolved, nil) }
        guard let projection = type.findProjection(projectionName) else { return nil }
        return readStore(type.resolved, projection.declaration)
    }

    private static func readStore(
        _ stores: [String: TypeStores],
        _ handle: GesResolvedHandle,
        _ projection: GesResolvedDeclaration?
    ) -> GesNetworkStore? {
        guard let state = handle.state, let found = stores[handle.name] else { return nil }
        return GesNetworkStore.read(state, projection, found.declarations).map { found.views[$0] }
    }

    /// Whether a reliable or latest route's root reaches a handle of a store its side owns and sends the state of: the walker
    /// plan of `sending state` (specs/Network.md#sending-state). A bulk route never carries state.
    /// - Parameter route: The route index.
    @_spi(Syntax) public func carriesState(_ route: Int) -> Bool { carries[route] }

    /// Whether the server trims the Texts of the messages a route brings it: a client's route of a network with
    /// `trim text from client` whose root can hold such a Text (specs/Network.md#trimmed-text).
    /// - Parameter route: The route index.
    @_spi(Syntax) public func trims(_ route: Int) -> Bool { trims[route] }

    /// The source spelling of a delivery class: `reliable`, `latest` or `bulk`.
    @_spi(Syntax) public static func className(_ deliveryClass: GesNetworkClass) -> String {
        switch deliveryClass {
        case .reliable: "reliable"
        case .latest: "latest"
        case .bulk: "bulk"
        }
    }
}

extension GesFileScope {
    // The largest rate, 3600 seconds, in microseconds.
    private static let maximumRateMicroseconds: Int64 = 3_600_000_000

    /// Resolves the networks of this source once every declaration is checked.
    func resolveNetworks(_ all: [String: GesResolvedDeclaration], _ messages: [String: GesResolvedDeclaration], _ networks: inout [GesResolvedNetwork]) {
        defer { releaseNames() }
        for syntax in networkSyntaxes {
            let network = GesResolvedNetwork(syntax, self)
            resolve(network, all, messages)
            networks.append(network)
        }
    }

    private func resolve(_ network: GesResolvedNetwork, _ all: [String: GesResolvedDeclaration], _ messages: [String: GesResolvedDeclaration]) {
        let syntax = network.syntax
        addPossible(syntax, network.declaration)
        resolveParties(network, all)
        var carried: [(syntax: GesSchemaRouteSyntax, root: GesResolvedDeclaration)] = []
        for route in syntax.routes where !route.subscribes {
            do {
                if route.owns {
                    try resolveOwns(route, all, network)
                    continue
                }
                let resolved = try resolveRoute(route, all, messages)
                if network.routes.contains(where: { $0.side == resolved.side && $0.verb == resolved.verb && $0.root === resolved.root }) {
                    throw error(Code.duplicateRoute, route.offset, "The \(route.server ? "server" : "client") \(route.publishes ? "publishes" : "sends") '\(route.root)' twice.")
                }
                network.routes.append(resolved)
                carried.append((route, resolved.root))
            } catch { report(error) }
        }
        network.owners.sort { Self.isBefore($0.type, $0.projection, $1.type, $1.projection) }
        network.attached.sort { GesText.scalarLess($0.type.name, $1.type.name) }
        checkLeases(network)
        for (route, root) in carried {
            var visited: Set<ObjectIdentifier> = []
            do { try checkHandles(root, route, network, &visited) } catch { report(error) }
        }
        for route in syntax.routes where route.subscribes {
            do { network.subscriptions.append(try subscription(route, all, network)) } catch { report(error) }
        }
        network.subscriptions.sort { Self.isBefore($0.type, $0.projection, $1.type, $1.projection) }
        network.attachedStores = GesNetworkStore.attached(network)
        // Without a block an attached store follows its root's route, whose rules cannot read the attached state.
        for handle in network.attachedStores {
            for route in syntax.routes where route.owns && !route.block && route.root == handle.root!.name && route.lines.count == 1 {
                let line = route.lines[0]
                if line.visibility == nil && line.changeRule == nil { continue }
                report(
                    error(
                        Code.invalidRoute,
                        line.visibility == nil ? line.changeRuleOffset : line.visibilityOffset,
                        "'@\(handle.name)' is attached to '@\(route.root)' and has a store in the network, which a rule of its root cannot cover; write a block with a line for each, as in 'owns @\(route.root) { as @\(route.root) ... attached @\(handle.name) ... }'."
                    )
                )
            }
        }
        // The schemas the stores encode their entries with.
        for view in network.owners.compactMap(\.view) + network.attachedStores.compactMap(\.state) { GesSchemaBinder.reportAddedFields(view) }
    }

    // The order of views: by the type's name, then the full state and the projections by name.
    private static func isBefore(_ left: GesResolvedHandle, _ view: GesResolvedDeclaration?, _ right: GesResolvedHandle, _ other: GesResolvedDeclaration?) -> Bool {
        left === right ? GesText.scalarLess(view?.name ?? "", other?.name ?? "") : GesText.scalarLess(left.name, right.name)
    }

    /// A route that sends or publishes: its root, its class and its rate.
    private func resolveRoute(
        _ route: GesSchemaRouteSyntax,
        _ all: [String: GesResolvedDeclaration],
        _ messages: [String: GesResolvedDeclaration]
    ) throws -> GesResolvedNetwork.Route {
        // A route names a message or message set without a colon and a schema with one.
        if !route.isMessage { try refuseExternal(route.root, route.rootOffset) }
        guard let root = (route.isMessage ? messages : all)[route.root] else {
            let message =
                route.isMessage
                ? "Message or message set '\(route.root)' is not declared."
                : messages[route.root]?.kind == .messages
                    ? "':\(route.root)' is no declared schema; a message set is named without ':', as '\(route.root)'." : "':\(route.root)' is no declared schema."
            throw missing(route.isMessage ? .message : .type, route.root, Code.unknownName, route.rootOffset, message)
        }
        if root.syntax.wireGroup == nil { throw error(Code.invalidRoute, route.rootOffset, "'\(route.root)' has no wire role.") }
        if root.isAbstract { throw error(Code.invalidRoute, route.rootOffset, "'\(route.root)' is abstract.") }
        if route.publishes && root.kind != .schema {
            throw error(Code.invalidRoute, route.rootOffset, "'\(route.root)' is no schema; only a schema is published.")
        }
        let deliveryClass: GesNetworkClass
        switch route.routeClass {
        case .reliable: deliveryClass = .reliable
        case .latest: deliveryClass = .latest
        case .bulk: deliveryClass = .bulk
        }
        if route.publishes ? deliveryClass == .bulk : deliveryClass == .latest {
            throw error(Code.invalidRoute, route.classOffset, route.publishes ? "A topic is published latest or reliable." : "A route sends reliable or bulk.")
        }
        var rate: Int64 = 0
        if let value = route.rate {
            if !route.publishes { throw error(Code.invalidRoute, value.offset, "Only a published topic has a rate.") }
            rate = try rateMicroseconds(value)
        }
        return GesResolvedNetwork.Route(
            side: route.server ? .server : .client,
            verb: route.publishes ? .publishes : .sends,
            root: root,
            deliveryClass: deliveryClass,
            rateMicroseconds: rate
        )
    }

    /// An `owns` route: one owner per view of its type, the one of a route without a block or the `as` lines of its block, and
    /// the `attached` lines of the block. Each line is judged on its own, and so is each of its rules.
    private func resolveOwns(_ route: GesSchemaRouteSyntax, _ all: [String: GesResolvedDeclaration], _ network: GesResolvedNetwork) throws {
        guard let handle = handles[route.root] else {
            network.mayOwnAny = true
            throw missing(.handleType, route.root, Code.unknownName, route.rootOffset, "Handle type '@\(route.root)' is not declared.")
        }
        if handle.attached {
            throw error(Code.invalidHandle, route.rootOffset, "'@\(route.root)' is attached to '@\(handle.syntax.root)'; its root's owner owns it.")
        }
        let isFirst = network.owned.insert(ObjectIdentifier(handle)).inserted
        // The first route counts, and another one is only judged.
        if !isFirst { report(error(Code.duplicateRoute, route.offset, "The network names '@\(route.root)' in two owns routes.")) }
        var owners: [GesResolvedNetwork.Owner] = []
        var attached: [GesResolvedNetwork.Attached] = []
        for line in route.lines {
            var isSound = false
            do { isSound = try resolveOwnsLine(route, line, handle, all, network, &owners, &attached) } catch { report(error) }
            if !isSound { network.broken.insert(ObjectIdentifier(handle)) }
        }
        if !isFirst { return }
        network.owners += owners
        network.attached += attached
    }

    /// One line of an `owns` route; false when one of its rules is wrong.
    private func resolveOwnsLine(
        _ route: GesSchemaRouteSyntax,
        _ line: GesSchemaOwnsLineSyntax,
        _ handle: GesResolvedHandle,
        _ all: [String: GesResolvedDeclaration],
        _ network: GesResolvedNetwork,
        _ owners: inout [GesResolvedNetwork.Owner],
        _ attached: inout [GesResolvedNetwork.Attached]
    ) throws -> Bool {
        var type = handle
        if line.attached {
            type = try self.handle(line.handle, line.nameOffset)
            if type.isRootBroken || type.isStateBroken { throw GesSchemaHidden() }
            if !type.attached || type.root !== handle || type.state == nil {
                throw error(Code.invalidRoute, line.nameOffset, "'@\(line.handle)' is no type with state attached to '@\(route.root)'.")
            }
            if attached.contains(where: { $0.type === type }) {
                throw error(Code.duplicateRoute, line.offset, "The block of '@\(route.root)' names '@\(line.handle)' twice.")
            }
        } else if !line.handle.isEmpty && line.handle != route.root {
            throw error(Code.invalidRoute, line.nameOffset, "The block of '@\(route.root)' lists its full state as '@\(route.root)', not as '@\(line.handle)'.")
        }
        let hasState = type.state != nil || type.isStateBroken
        if line.sendingState && !hasState { throw error(Code.invalidHandle, route.rootOffset, "'@\(route.root)' has no state to send.") }
        if !line.changesFrom.isEmpty && line.changesFrom == (route.server ? "server" : "client") {
            throw error(Code.invalidRoute, line.changesOffset, "The owner of '@\(type.name)' changes it itself; it accepts changes only from the other side.")
        }
        if !line.changesFrom.isEmpty && !hasState { throw error(Code.invalidHandle, route.rootOffset, "'@\(route.root)' has no state to change.") }
        var projection: GesResolvedDeclaration?
        if !line.projection.isEmpty {
            try refuseExternal(line.projection, line.nameOffset)
            projection = all[line.projection]
            guard let projection else { throw missing(.type, line.projection, Code.unknownName, line.nameOffset, "':\(line.projection)' is no declared schema.") }
            if handle.isStateBroken { throw GesSchemaHidden() }
            guard let state = handle.state, try projection.knownToNarrow(state) else {
                throw error(Code.invalidProjection, line.nameOffset, "':\(line.projection)' is no projection of the state of '@\(route.root)'.")
            }
        }
        if !line.attached && owners.contains(where: { $0.projection === projection }) {
            throw error(Code.duplicateRoute, line.offset, "The block of '@\(route.root)' lists '\(projection.map { ":" + $0.name } ?? "@" + route.root)' twice.")
        }
        if line.visibility != nil && !hasState { throw error(Code.invalidRoute, line.visibilityOffset, "'@\(route.root)' has no state for a visibility rule to read.") }
        if type.isStateBroken { return false }
        var isSound = true

        func rule(_ syntax: GesSchemaExpressionSyntax?, _ offset: Int, _ name: String) -> GesResolvedComputed? {
            guard let syntax else { return nil }
            do { return try resolveVisibility(type, syntax, offset, name, network.declaration, network.parties) } catch {
                report(error)
                isSound = false
                return nil
            }
        }

        let changes = rule(line.changeRule, line.changeRuleOffset, "change")
        let visibility = rule(line.visibility, line.visibilityOffset, "visibility")
        let side: GesNetworkSide = route.server ? .server : .client
        let accepts = !line.changesFrom.isEmpty
        if line.attached {
            attached.append(.init(side: side, type: type, sendsState: line.sendingState, acceptsChanges: accepts, changeRule: changes, rule: visibility))
        } else {
            owners.append(
                .init(
                    side: side,
                    type: handle,
                    projection: projection,
                    sendsState: line.sendingState,
                    acceptsChanges: accepts,
                    inBlock: route.block,
                    changeRule: changes,
                    rule: visibility
                )
            )
        }
        return isSound
    }

    /// The party values of a network in declared order: each named once, a handle type without `~` and projection, a Boolean,
    /// a closed Tag, or a Number, Quantity or Percentage with at most `integer` and a range of literals or constants.
    private func resolveParties(_ network: GesResolvedNetwork, _ all: [String: GesResolvedDeclaration]) {
        for party in network.syntax.parties {
            do {
                if network.parties.contains(where: { $0.name == party.name }) {
                    throw error(Code.duplicateName, party.offset, "The network declares the party value '\(party.name)' twice.")
                }
                let type = try resolvePartyType(party.type, all)
                let constraints = type.constraints
                let valid: Bool
                switch type.kind {
                case .boolean: valid = true
                case .handle: valid = type.projection == nil && type.within == nil && !type.versioned
                case .tag: valid = type.tags != nil && type.anchor == .none
                case .number, .quantity, .percentage:
                    valid = !constraints.wrapping && constraints.step == nil && constraints.delta == nil && !(constraints.lower?.isParameter ?? false) && !(constraints.upper?.isParameter ?? false)
                default: valid = false
                }
                if !valid {
                    throw error(
                        Code.invalidRoute,
                        party.type.offset,
                        "A party value is a handle without '~', projection and 'in', a Boolean, a closed Tag, or a Number, Quantity or Percentage with at most integer and a range of literals or constants."
                    )
                }
                network.parties.append(GesResolvedParty(name: party.name, type: type, offset: party.offset))
            } catch {
                network.declaration.addPossible(party.name)
                report(error)
            }
        }
    }

    /// A `subscribes` route: it names a type with state that the other side owns, directly or through its root, and a listed view
    /// of it; without a projection the full state or else the only view.
    private func subscription(_ route: GesSchemaRouteSyntax, _ all: [String: GesResolvedDeclaration], _ network: GesResolvedNetwork) throws -> GesResolvedNetwork.Subscription {
        let handle = try handle(route.root, route.rootOffset)
        let side: GesNetworkSide = route.server ? .server : .client
        guard !handle.isStateBroken, let owned = handle.attached ? handle.root : handle, !network.isUnknown(owned) else { throw GesSchemaHidden() }
        let views = network.owners.filter { $0.type === owned }
        if views.isEmpty { throw error(Code.invalidRoute, route.rootOffset, "No side owns '@\(route.root)'; a side subscribes only to a store the other side owns.") }
        if views[0].side == side {
            throw error(
                Code.invalidRoute,
                route.rootOffset,
                "The \(route.server ? "server" : "client") owns '@\(route.root)'; it subscribes only to a store the other side owns."
            )
        }
        if handle.state == nil { throw error(Code.invalidHandle, route.rootOffset, "'@\(route.root)' has no state to subscribe to.") }
        if handle.attached && views[0].inBlock && !network.attached.contains(where: { $0.type === handle }) {
            throw error(Code.invalidRoute, route.rootOffset, "The block of '@\(owned.name)' has no line for '@\(route.root)', so it has no store.")
        }
        var projection: GesResolvedDeclaration?
        if !route.projection.isEmpty {
            try refuseExternal(route.projection, route.projectionOffset)
            guard let named = all[route.projection] else {
                throw missing(.type, route.projection, Code.unknownName, route.projectionOffset, "':\(route.projection)' is no declared schema.")
            }
            if handle.attached || !views.contains(where: { $0.projection === named }) {
                throw error(Code.invalidRoute, route.projectionOffset, "The network lists no view ':\(route.projection)' of '@\(route.root)'.")
            }
            projection = named
        } else if !handle.attached, let first = views[0].projection {
            if views.count > 1 {
                throw error(
                    Code.invalidRoute,
                    route.rootOffset,
                    "The network lists several views of '@\(route.root)' without its full state; name one, as in '@\(route.root)(:\(first.name))'."
                )
            }
            projection = first
        }
        if network.subscriptions.contains(where: { $0.type === handle && $0.projection === projection }) {
            throw error(Code.duplicateRoute, route.offset, "The network names '@\(route.root)'\(projection.map { " as ':\($0.name)'" } ?? "") in two subscribes routes.")
        }
        return GesResolvedNetwork.Subscription(side: side, type: handle, projection: projection)
    }

    /// A lease type's store stands beside the store of the leased type at the same owner, whose rights a request for a lease needs
    /// (specs/Network.md#lease-stores).
    private func checkLeases(_ network: GesResolvedNetwork) {
        for route in network.syntax.routes where route.owns {
            guard let lease = handles[route.root], lease.isLease, let root = lease.root, !network.isUnknown(root) else { continue }
            let side: GesNetworkSide = route.server ? .server : .client
            if network.owners.contains(where: { $0.type === root && $0.side == side }) { continue }
            report(
                error(
                    Code.invalidRoute,
                    route.rootOffset,
                    "'@\(route.root)' leases '@\(root.name)', which the \(route.server ? "server" : "client") does not own; both have the same owner."
                )
            )
        }
    }

    /// Every handle of a type that the route's side owns, at any depth of the route's root, reads a view that the other side has,
    /// and pins a version only where the entries of that view carry it (specs/Network.md#reading-handles).
    private func checkHandles(
        _ declaration: GesResolvedDeclaration,
        _ route: GesSchemaRouteSyntax,
        _ network: GesResolvedNetwork,
        _ visited: inout Set<ObjectIdentifier>
    ) throws {
        if !visited.insert(ObjectIdentifier(declaration)).inserted { return }
        for field in declaration.fields {
            for type in field.alternatives { try checkHandles(type, route, network, &visited) }
        }
        for member in declaration.members { try checkHandles(member, route, network, &visited) }
    }

    private func checkHandles(_ type: GesResolvedType, _ route: GesSchemaRouteSyntax, _ network: GesResolvedNetwork, _ visited: inout Set<ObjectIdentifier>) throws {
        if type.kind == .handle, let handle = type.handle { try checkHandle(type, handle, route, network) }
        if let element = type.element {
            for alternative in element { try checkHandles(alternative, route, network, &visited) }
        }
        if let reference = type.reference { try checkHandles(reference, route, network, &visited) }
    }

    private func checkHandle(_ type: GesResolvedType, _ handle: GesResolvedHandle, _ route: GesSchemaRouteSyntax, _ network: GesResolvedNetwork) throws {
        guard let root = handle.attached ? handle.root : handle, !handle.isStateBroken, !network.isUnknown(root) else { return }
        let views = network.owners.filter { $0.type === root }
        if views.isEmpty || (views[0].side == .server) != route.server { return }
        let lines = GesNetworkStore.linesHide(root, network)
        let written = "'@\(handle.name)\(type.projection.map { "(:\($0.name))" } ?? "")'"
        let hides: Bool
        if handle.attached {
            // A handle of an attached type pins its root's version, which needs a view that carries it.
            hides = lines || views.count > 1 && views.allSatisfy { $0.projection != nil }
        } else if views.count == 1 {
            // The only view: the reading side applies what the handle's projection selects from it.
            let projection = views[0].projection
            if let projection, type.projection !== projection, try type.projection?.knownToNarrow(projection) != true {
                throw error(Code.invalidProjection, route.rootOffset, "'\(route.root)' carries \(written) to a side that reads it only as ':\(projection.name)'.")
            }
            hides = projection != nil && handle.versionKind == .revision || GesNetworkStore.hides(handle, projection != nil, 1, lines)
        } else {
            guard let read = GesNetworkStore.read(handle.state!, type.projection, views.map { $0.view! }) else {
                throw error(
                    Code.invalidProjection,
                    route.rootOffset,
                    "'\(route.root)' carries \(written), which no view that the network lists of '@\(handle.name)' covers without dropping a rule."
                )
            }
            hides = GesNetworkStore.hides(handle, views[read].projection != nil, views.count, lines)
        }
        if type.versioned && hides {
            throw error(Code.invalidHandle, route.rootOffset, "'\(route.root)' pins a version of \(written) to a side whose view of it carries no version; leave out '~'.")
        }
    }

    /// A rate in microseconds, rounded up: a time quantity greater than zero and at most 3600 seconds.
    private func rateMicroseconds(_ value: GesSchemaValueSyntax) throws -> Int64 {
        let micros = try microseconds(value, "A rate", Code.invalidRoute, Self.maximumRateMicroseconds).up
        if micros <= 0 { throw error(Code.invalidRoute, value.offset, "A rate is greater than zero.") }
        if micros > Self.maximumRateMicroseconds { throw error(Code.invalidRoute, value.offset, "A rate is at most 3600s.") }
        return micros
    }

    /// A time quantity, a literal or a constant, in microseconds rounded down and up: -1 for a negative one and some number
    /// above the maximum for one beyond it.
    func microseconds(_ value: GesSchemaValueSyntax, _ what: String, _ code: String, _ maximum: Int64) throws -> (down: Int64, up: Int64) {
        let literal = try constant(value)
        if literal.unit != .second || literal.isPercent { throw error(code, value.offset, "\(what) is a time quantity.") }
        var micros = literal.value.significand
        if micros < 0 { return (-1, -1) }
        // The literal is significand × 10^exponent seconds, so significand × 10^(exponent + 6) microseconds.
        let shift = literal.value.exponent + 6
        var remainder = false
        var step = 0
        while step < shift && micros <= maximum {
            micros *= 10
            step += 1
        }
        step = 0
        while step < -shift && micros != 0 {
            remainder = remainder || micros % 10 != 0
            micros /= 10
            step += 1
        }
        return (micros, remainder ? micros + 1 : micros)
    }
}
