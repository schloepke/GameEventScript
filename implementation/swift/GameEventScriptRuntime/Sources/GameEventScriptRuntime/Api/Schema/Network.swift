// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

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

/// An `owns` route of a network: the side that owns the objects of a handle type. Immutable.
public final class GesNetworkOwner: @unchecked Sendable {
    /// The side that owns the objects and can resolve their handles.
    public let side: GesNetworkSide
    /// The owned handle type, which is never attached to a root.
    public let handle: GesHandleType
    /// The projection of `owns @Unit as :UnitPublic`, the only view of the state the other side reads; nil when it reads
    /// the full state.
    public let projection: GesSchema?
    /// Whether the route is written `sending state`: the owner sends the state the other side reads with each handle
    /// instead of leaving it to a resolve.
    public let sendsState: Bool
    /// Whether the route is written `accepting changes from` the other side: the owner takes change requests to the type
    /// from it (specs/HostRuntime.md#change-requests); without it, it rejects them with `noRight`.
    public let acceptsChanges: Bool
    // The checked rule of `visible where rule` (specs/Network.md#visibility-rules) and where `visible` starts; nil without one.
    let rule: GesResolvedComputed?
    let visibilityOffset: Int

    /// The visibility rule of `owns @X visible where rule` as a generated layout describes it; nil without one.
    @_spi(Generator) public var visibility: GesSchemaComputedFieldInfo? { rule.map { GesSchemaComputedFieldInfo($0, name: "", projection: "") } }

    init(side: GesNetworkSide, handle: GesHandleType, projection: GesSchema?, sendsState: Bool, acceptsChanges: Bool, rule: GesResolvedComputed? = nil, visibilityOffset: Int = 0) {
        self.rule = rule
        self.visibilityOffset = visibilityOffset
        self.side = side
        self.handle = handle
        self.projection = projection
        self.sendsState = sendsState
        self.acceptsChanges = acceptsChanges
    }
}

// A party value of a network (specs/Network.md#party-values): its name and type, a handle type, a Boolean, a closed Tag or a
// number.
final class GesResolvedParty {
    let name: String
    let type: GesResolvedType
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

/// A network declaration: the routes of one client–server pair. Immutable; it can be bound any number of times.
public final class GesNetwork: @unchecked Sendable {
    /// The declared name without the leading `:`.
    public let name: String
    /// The routes in declared order; a route's position is its index.
    public let routes: [GesNetworkRoute]
    /// The `owns` routes in ascending scalar order of the handle type's name; they have no route index.
    public let owners: [GesNetworkOwner]
    /// The handle types of the `subscribes` routes in ascending scalar order of their names: the stores the side that does
    /// not own them subscribes to as a whole on every connection (specs/Network.md#static-subscriptions). They have no route
    /// index.
    public let subscriptions: [GesHandleType]
    // The state of each owner and the stores, taken while the schema set exists. The resolved declarations hold their
    // public descriptions only weakly, so these strong references keep a network bindable without its set.
    let ownerStates: [GesSchema?]
    let storePlans: [GesNetworkStore.Plan]
    // The party values in declared order (specs/Network.md#party-values).
    let parties: [GesResolvedParty]

    /// The party values in declared order, each with its name and its type in the canonical form.
    @_spi(Generator) public var partyTypes: [(name: String, type: String)] { parties.map { ($0.name, $0.canonicalType) } }

    /// The party values in declared order as generated code holds them: name, type (`.handle`, `.boolean`, `.tag`, `.number`,
    /// `.quantity` or `.percentage`), the handle type's name without `@` (empty otherwise), the closed set of a Tag in
    /// declared order (empty otherwise), whether a number is whole, its unit and its declared bounds, infinite without one.
    @_spi(Generator) public var partyDescriptions: [(name: String, kind: GesSchemaTypeKind, handle: String, tags: [String], isInteger: Bool, unit: GesQuantityUnit, lower: Double, upper: Double)] {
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

    init(name: String, routes: [GesNetworkRoute], owners: [GesNetworkOwner], subscriptions: [GesHandleType], parties: [GesResolvedParty]) {
        self.parties = parties
        self.name = name
        self.routes = routes
        self.owners = owners
        self.subscriptions = subscriptions
        ownerStates = owners.map { $0.handle.resolved.state?.schema }
        storePlans = GesNetworkStore.plan(routes, owners, subscriptions, parties)
    }

    /// Binds every route root with the same parameter values.
    /// - Parameter parameters: The values of the parameters the roots reach, if they reach any.
    /// - Returns: The immutable bound network.
    /// - Throws: `GesSchemaError` when a root cannot be bound, as for `GesSchema.bind(parameters:)`.
    public func bind(parameters: GesSchemaParameters = GesSchemaParameters()) throws -> GesBoundNetwork {
        GesBoundNetwork(network: self, roots: try routes.map { try $0.root.bind(parameters: parameters) }, stores: try storePlans.enumerated().map { try $1.bind($0, routes.count, parameters) })
    }
}

/// The store of one handle type a network synchronizes (specs/Network.md#stores): an owned type with state, or a type
/// attached to an owned root. Its owner answers the other side's index and resolve requests on the store's channel. Immutable.
public final class GesNetworkStore: @unchecked Sendable {
    /// The store's position among the network's stores, counting from 0.
    public let index: Int
    /// The store's channel on the wire: the route count plus its index plus 1.
    public let channel: Int
    /// The handle type whose objects the store holds.
    public let type: GesHandleType
    /// The side that owns the objects and answers requests.
    public let side: GesNetworkSide
    /// The view the other side reads: the owner's projection, or else the type's state.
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
    // The owner's visibility rule of the store's type and the network's party values it reads; nil without a rule.
    let rule: GesResolvedComputed?
    let parties: [GesResolvedParty]

    /// The names of the party values the store's visibility rule reads, each once; empty without a rule.
    @_spi(Network) public let ruleParties: [String]

    /// Whether the store's owner tests a visibility rule (specs/Network.md#visibility-rules) before it shows an entry.
    @_spi(Network) public var hasVisibilityRule: Bool { rule != nil }

    init(
        index: Int,
        channel: Int,
        type: GesHandleType,
        side: GesNetworkSide,
        view: GesSchema,
        boundView: GesBoundSchema,
        sendsState: Bool,
        acceptsChanges: Bool,
        subscribed: Bool,
        rule: GesResolvedComputed? = nil,
        parties: [GesResolvedParty] = []
    ) {
        self.rule = rule
        self.parties = parties
        ruleParties = rule.map { Self.partiesRead($0.expression) } ?? []
        self.acceptsChanges = acceptsChanges
        self.subscribed = subscribed
        self.index = index
        self.channel = channel
        self.type = type
        self.side = side
        self.view = view
        self.boundView = boundView
        self.sendsState = sendsState
    }

    // The names of the party values a rule reads, each once.
    private static func partiesRead(_ node: GesComputedNode) -> [String] {
        var names: [String] = []
        var pending = [node]
        while let current = pending.popLast() {
            if current.op == .party, !names.contains(current.path[0]) { names.append(current.path[0]) }
            pending.append(contentsOf: current.children)
        }
        return names
    }

    // What a store needs besides the parameter values; it holds the type and view strongly.
    struct Plan {
        let type: GesHandleType
        let side: GesNetworkSide
        let view: GesSchema
        let sendsState: Bool
        let acceptsChanges: Bool
        let subscribed: Bool
        var rule: GesResolvedComputed?
        var parties: [GesResolvedParty] = []

        func bind(_ index: Int, _ routeCount: Int, _ parameters: GesSchemaParameters) throws -> GesNetworkStore {
            GesNetworkStore(
                index: index,
                channel: routeCount + index + 1,
                type: type,
                side: side,
                view: view,
                boundView: try view.bind(parameters: parameters),
                sendsState: sendsState,
                acceptsChanges: acceptsChanges,
                subscribed: subscribed,
                rule: rule,
                parties: parties
            )
        }
    }

    // The stores of a network: every owned type with state in the order of the owns routes, then every type with state attached
    // to an owned root that a route root, a store view or a subscribes route reaches, by name. Runs while the schema set exists.
    static func plan(_ routes: [GesNetworkRoute], _ owners: [GesNetworkOwner], _ subscriptions: [GesHandleType], _ parties: [GesResolvedParty]) -> [Plan] {
        var owned: [ObjectIdentifier: GesNetworkOwner] = [:]
        for owner in owners { owned[ObjectIdentifier(owner.handle.resolved)] = owner }
        let subscribed = Set(subscriptions.map { $0.name })
        var plans: [Plan] = []
        for owner in owners {
            guard let state = owner.handle.resolved.state else { continue }
            plans.append(
                Plan(
                    type: owner.handle,
                    side: owner.side,
                    view: owner.projection ?? state.schema!,
                    sendsState: owner.sendsState,
                    acceptsChanges: owner.acceptsChanges,
                    subscribed: subscribed.contains(owner.handle.name),
                    rule: owner.rule,
                    parties: parties
                )
            )
        }
        for handle in attached(routes, owners, subscriptions) {
            let root = owned[ObjectIdentifier(handle.root!)]!
            plans.append(
                Plan(
                    type: handle.publicType!,
                    side: root.side,
                    view: handle.state!.schema!,
                    sendsState: root.sendsState,
                    acceptsChanges: root.acceptsChanges,
                    subscribed: subscribed.contains(handle.name)
                )
            )
        }
        return plans
    }

    // The types with state attached to an owned root that a route root, a store view or a subscribes route reaches, by name: the
    // network's attached stores, which follow the owned stores.
    static func attached(_ routes: [GesNetworkRoute], _ owners: [GesNetworkOwner], _ subscriptions: [GesHandleType]) -> [GesResolvedHandle] {
        var owned: [ObjectIdentifier: GesNetworkOwner] = [:]
        for owner in owners { owned[ObjectIdentifier(owner.handle.resolved)] = owner }
        var declarations = routes.map { $0.root.declaration }
        for owner in owners {
            if let state = owner.handle.resolved.state { declarations.append(owner.projection?.declaration ?? state) }
        }
        var attached: [GesResolvedHandle] = []
        var attachedNames = Set<[UInt16]>()
        for type in subscriptions {
            let handle: GesResolvedHandle = type.resolved
            if handle.attached, let state = handle.state, attachedNames.insert(Array(handle.name.utf16)).inserted {
                attached.append(handle)
                declarations.append(state)
            }
        }
        var visited = Set<ObjectIdentifier>()
        var next = 0
        while next < declarations.count {
            for handle in GesNetworkReach.handles(declarations[next], &visited) {
                guard handle.attached, let state = handle.state, owned[ObjectIdentifier(handle.root!)] != nil, attachedNames.insert(Array(handle.name.utf16)).inserted else { continue }
                attached.append(handle)
                declarations.append(state)
            }
            next += 1
        }
        attached.sort { $0.name.utf16.lexicographicallyPrecedes($1.name.utf16) }
        return attached
    }
}

// The handle types a declaration reaches at any depth: through fields, union members, List and Map elements and references.
enum GesNetworkReach {
    static func handles(_ declaration: GesResolvedDeclaration, _ visited: inout Set<ObjectIdentifier>) -> [GesResolvedHandle] {
        var result: [GesResolvedHandle] = []
        var pending: [GesResolvedDeclaration] = []
        if visited.insert(ObjectIdentifier(declaration)).inserted { pending.append(declaration) }
        var types: [GesResolvedType] = []
        while let current = pending.popLast() {
            for member in current.members where visited.insert(ObjectIdentifier(member)).inserted { pending.append(member) }
            for field in current.fields { types.append(contentsOf: field.alternatives) }
            while let type = types.popLast() {
                if let handle = type.handle, !result.contains(where: { $0 === handle }) { result.append(handle) }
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
    private let storesByName: [String: GesNetworkStore]
    private let carries: [Bool]

    init(network: GesNetwork, roots: [GesBoundSchema], stores: [GesNetworkStore]) {
        self.network = network
        self.roots = roots
        self.stores = stores
        var byName: [String: GesNetworkStore] = [:]
        for store in stores { byName[store.type.name] = store }
        storesByName = byName
        var carries = [Bool](repeating: false, count: roots.count)
        for index in 0..<roots.count {
            let route = network.routes[index]
            if route.deliveryClass == .bulk { continue }
            var visited = Set<ObjectIdentifier>()
            for handle in GesNetworkReach.handles(route.root.declaration, &visited) {
                if let store = byName[handle.name], store.sendsState, store.side == route.side { carries[index] = true }
            }
        }
        self.carries = carries
        var text = "gesn1\nnetwork \(network.name)\n"
        for (index, route) in network.routes.enumerated() {
            text += "route \(route.side == .client ? "client" : "server") \(route.verb == .sends ? "sends" : "publishes") \(route.root.name) "
            text += "\(Self.className(route.deliveryClass)) \(route.rateMicroseconds) \(GesSchemaCanonical.hex(roots[index].bindingHash))\n"
        }
        // One line per party value in declared order (specs/Network.md#network-hash).
        for party in network.parties { text += "party \(party.name) \(party.canonicalType)\n" }
        for (index, owner) in network.owners.enumerated() {
            text += "owns \(owner.side == .client ? "client" : "server") \(owner.handle.name) \(GesSchemaCanonical.hex(owner.handle.hash)) "
            text += network.ownerStates[index].map { GesSchemaCanonical.hex($0.hash) } ?? "none"
            if let projection = owner.projection { text += " as \(projection.name) \(GesSchemaCanonical.hex(projection.hash))" }
            if owner.sendsState { text += " sending" }
            if owner.acceptsChanges { text += " accepting" }
            if let rule = owner.rule {
                text += " visible "
                GesComputedCanonical.write(rule.expression, &text)
            }
            text += "\n"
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

    /// Returns the store of a handle type.
    /// - Parameter typeName: The handle type's name without `@`.
    /// - Returns: The store, or nil when the network has none for the type.
    public func findStore(_ typeName: String) -> GesNetworkStore? { storesByName[typeName] }

    /// Whether a reliable or latest route's root reaches a handle of a store its side owns and sends the state of: the walker
    /// plan of `sending state` (specs/Network.md#sending-state). A bulk route never carries state.
    /// - Parameter route: The route index.
    @_spi(Network) public func carriesState(_ route: Int) -> Bool { carries[route] }

    /// The source spelling of a delivery class: `reliable`, `latest` or `bulk`.
    @_spi(Generator) public static func className(_ deliveryClass: GesNetworkClass) -> String {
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

    /// Resolves the networks of this source once every declaration has its public description.
    func resolveNetworks(_ all: [String: GesResolvedDeclaration], _ messages: [String: GesResolvedDeclaration], _ networks: inout [GesNetwork]) throws {
        defer { releaseNames() }
        for syntax in networkSyntaxes {
            let parties = try resolveParties(syntax, all)
            var routes: [GesNetworkRoute] = []
            var owners: [GesNetworkOwner] = []
            var carried: [(syntax: GesSchemaRouteSyntax, root: GesResolvedDeclaration)] = []
            var seen: Set<String> = []
            for route in syntax.routes {
                if route.subscribes { continue }
                if route.owns {
                    let handle = try handle(route.root, route.rootOffset)
                    if handle.attached {
                        throw error(Code.invalidHandle, route.rootOffset, "'@\(route.root)' is attached to '@\(handle.root!.name)'; its root's owner owns it.")
                    }
                    if route.sendingState && handle.state == nil { throw error(Code.invalidHandle, route.rootOffset, "'@\(route.root)' has no state to send.") }
                    if !route.changesFrom.isEmpty && route.changesFrom == (route.server ? "server" : "client") {
                        throw error(Code.invalidRoute, route.changesOffset, "The owner of '@\(route.root)' changes it itself; it accepts changes only from the other side.")
                    }
                    if !route.changesFrom.isEmpty && handle.state == nil { throw error(Code.invalidHandle, route.rootOffset, "'@\(route.root)' has no state to change.") }
                    if owners.contains(where: { $0.handle.name == route.root }) {
                        throw error(Code.duplicateRoute, route.offset, "The network names '@\(route.root)' in two owns routes.")
                    }
                    var projection: GesResolvedDeclaration?
                    if !route.projection.isEmpty {
                        projection = all[route.projection]
                        guard let projection else { throw error(Code.unknownName, route.projectionOffset, "':\(route.projection)' is no declared schema.") }
                        guard let state = handle.state, projection.narrows(state) else {
                            throw error(Code.invalidProjection, route.projectionOffset, "':\(route.projection)' is no projection of the state of '@\(route.root)'.")
                        }
                    }
                    var rule: GesResolvedComputed?
                    if route.visibility != nil {
                        if handle.state == nil { throw error(Code.invalidRoute, route.visibilityOffset, "'@\(route.root)' has no state for a visibility rule to read.") }
                        rule = try resolveVisibility(handle, route, syntax.name, parties)
                    }
                    owners.append(
                        GesNetworkOwner(
                            side: route.server ? .server : .client,
                            handle: handle.publicType!,
                            projection: projection?.schema,
                            sendsState: route.sendingState,
                            acceptsChanges: !route.changesFrom.isEmpty,
                            rule: rule,
                            visibilityOffset: route.visibilityOffset
                        )
                    )
                    continue
                }
                let index = routes.count
                // A route names a message or message set without a colon and a schema with one.
                guard let root = (route.isMessage ? messages : all)[route.root] else {
                    let message =
                        route.isMessage
                        ? "Message or message set '\(route.root)' is not declared."
                        : messages[route.root]?.kind == .messages
                            ? "':\(route.root)' is no declared schema; a message set is named without ':', as '\(route.root)'." : "':\(route.root)' is no declared schema."
                    throw error(Code.unknownName, route.rootOffset, message)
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
                let side = route.server ? "server" : "client"
                let verb = route.publishes ? "publishes" : "sends"
                if !seen.insert("\(side) \(verb) \(route.isMessage ? "" : ":")\(route.root)").inserted {
                    throw error(Code.duplicateRoute, route.offset, "The \(side) \(verb) '\(route.root)' twice.")
                }
                routes.append(
                    GesNetworkRoute(
                        index: index,
                        side: route.server ? .server : .client,
                        verb: route.publishes ? .publishes : .sends,
                        root: root.schema!,
                        deliveryClass: deliveryClass,
                        rateMicroseconds: rate
                    )
                )
                carried.append((route, root))
            }
            // A route from the owner of a projected type carries its handles only in the view of the other side.
            for owner in owners {
                guard let projection = owner.projection else { continue }
                for (route, root) in carried where route.server == (owner.side == .server) {
                    var visited: Set<ObjectIdentifier> = []
                    try checkView(root, owner.handle.resolved, projection.declaration, route, &visited)
                }
            }
            owners.sort { Array($0.handle.name.utf8).lexicographicallyPrecedes(Array($1.handle.name.utf8)) }
            let subscriptions = try subscriptions(syntax, owners)
            // An attached store would have to follow its root's visibility, which needs the root's state per entry.
            for attached in GesNetworkStore.attached(routes, owners, subscriptions) {
                if let ruled = owners.first(where: { $0.handle.resolved === attached.root && $0.rule != nil }) {
                    throw error(
                        Code.invalidRoute,
                        ruled.visibilityOffset,
                        "'@\(attached.name)' is attached to '@\(ruled.handle.name)' and has a store in the network, which a visibility rule cannot cover."
                    )
                }
            }
            networks.append(GesNetwork(name: syntax.name, routes: routes, owners: owners, subscriptions: subscriptions, parties: parties))
        }
    }

    /// The party values of a network in declared order: each named once, a handle type without `~` and projection, a Boolean,
    /// a closed Tag, or a Number, Quantity or Percentage with at most `integer` and a range of literals or constants.
    private func resolveParties(_ syntax: GesSchemaDeclarationSyntax, _ all: [String: GesResolvedDeclaration]) throws -> [GesResolvedParty] {
        var parties: [GesResolvedParty] = []
        for party in syntax.parties {
            if parties.contains(where: { $0.name == party.name }) { throw error(Code.duplicateName, party.offset, "The network declares the party value '\(party.name)' twice.") }
            let type = try resolvePartyType(party.type, all)
            let constraints = type.constraints
            let valid: Bool
            switch type.kind {
            case .boolean: valid = true
            case .handle: valid = type.projection == nil && !type.versioned
            case .tag: valid = type.tags != nil && type.anchor == .none
            case .number, .quantity, .percentage:
                valid = !constraints.wrapping && constraints.step == nil && constraints.delta == nil && !(constraints.lower?.isParameter ?? false) && !(constraints.upper?.isParameter ?? false)
            default: valid = false
            }
            if !valid {
                throw error(
                    Code.invalidRoute,
                    party.type.offset,
                    "A party value is a handle without '~' and projection, a Boolean, a closed Tag, or a Number, Quantity or Percentage with at most integer and a range of literals or constants."
                )
            }
            parties.append(GesResolvedParty(name: party.name, type: type, offset: party.offset))
        }
        return parties
    }

    /// The handle types of the subscribes routes by name: each has state and the other side owns it, directly or through its root.
    private func subscriptions(_ syntax: GesSchemaDeclarationSyntax, _ owners: [GesNetworkOwner]) throws -> [GesHandleType] {
        var subscriptions: [GesHandleType] = []
        for route in syntax.routes where route.subscribes {
            let handle = try handle(route.root, route.rootOffset)
            let side = route.server ? "server" : "client"
            let owned = handle.attached ? handle.root! : handle
            guard let owner = owners.first(where: { $0.handle.resolved === owned }) else {
                throw error(Code.invalidRoute, route.rootOffset, "No side owns '@\(route.root)'; a side subscribes only to a store the other side owns.")
            }
            if owner.side == (route.server ? .server : .client) {
                throw error(Code.invalidRoute, route.rootOffset, "The \(side) owns '@\(route.root)'; it subscribes only to a store the other side owns.")
            }
            if handle.state == nil { throw error(Code.invalidHandle, route.rootOffset, "'@\(route.root)' has no state to subscribe to.") }
            if subscriptions.contains(where: { $0.name == route.root }) {
                throw error(Code.duplicateRoute, route.offset, "The network names '@\(route.root)' in two subscribes routes.")
            }
            subscriptions.append(handle.publicType!)
        }
        subscriptions.sort { Array($0.name.utf8).lexicographicallyPrecedes(Array($1.name.utf8)) }
        return subscriptions
    }

    /// Every handle of the owned type the declaration reaches, at any depth, reads the party's projection or one that
    /// narrows it; a pinned revision handle is an error, since the version of a projected party's handle is no revision.
    private func checkView(
        _ declaration: GesResolvedDeclaration,
        _ handle: GesResolvedHandle,
        _ projection: GesResolvedDeclaration,
        _ route: GesSchemaRouteSyntax,
        _ visited: inout Set<ObjectIdentifier>
    ) throws {
        if !visited.insert(ObjectIdentifier(declaration)).inserted { return }
        for field in declaration.fields {
            for type in field.alternatives { try checkView(type, handle, projection, route, &visited) }
        }
        for member in declaration.members { try checkView(member, handle, projection, route, &visited) }
    }

    private func checkView(
        _ type: GesResolvedType,
        _ handle: GesResolvedHandle,
        _ projection: GesResolvedDeclaration,
        _ route: GesSchemaRouteSyntax,
        _ visited: inout Set<ObjectIdentifier>
    ) throws {
        if type.kind == .handle && type.handle === handle {
            if type.projection.map({ $0 !== projection && !$0.narrows(projection) }) ?? true {
                let written = type.projection.map { "(:\($0.name))" } ?? ""
                throw error(Code.invalidProjection, route.rootOffset, "'\(route.root)' carries '@\(handle.name)\(written)' to a side that reads it only as ':\(projection.name)'.")
            }
            if type.versioned && handle.versionKind == .revision {
                throw error(
                    Code.invalidHandle,
                    route.rootOffset,
                    "'\(route.root)' pins a revision of '@\(handle.name)' to a side that reads it as ':\(projection.name)', which has no revision; leave out '~'."
                )
            }
        }
        if let element = type.element {
            for alternative in element { try checkView(alternative, handle, projection, route, &visited) }
        }
        if let reference = type.reference { try checkView(reference, handle, projection, route, &visited) }
    }

    /// A rate in microseconds, rounded up: a time quantity greater than zero and at most 3600 seconds.
    private func rateMicroseconds(_ value: GesSchemaValueSyntax) throws -> Int64 {
        var literal = value
        if !value.constant.isEmpty {
            guard let constant = constants[value.constant] else { throw error(Code.unknownName, value.offset, "Constant '$\(value.constant)' is neither declared in this file nor shared.") }
            literal = constant
        }
        if literal.unit != .second || literal.isPercent { throw error(Code.invalidRoute, value.offset, "A rate is a time quantity.") }
        let significand = literal.value.significand
        if significand <= 0 { throw error(Code.invalidRoute, value.offset, "A rate is greater than zero.") }
        // The literal is significand × 10^exponent seconds, so significand × 10^(exponent + 6) microseconds.
        let shift = literal.value.exponent + 6
        var micros = significand
        if shift >= 0 {
            var step = 0
            while step < shift && micros <= Self.maximumRateMicroseconds {
                micros *= 10
                step += 1
            }
        } else {
            var remainder = false
            var step = 0
            while step < -shift && micros != 0 {
                remainder = remainder || micros % 10 != 0
                micros /= 10
                step += 1
            }
            if remainder { micros += 1 }
        }
        if micros > Self.maximumRateMicroseconds { throw error(Code.invalidRoute, value.offset, "A rate is at most 3600s.") }
        return micros
    }
}
