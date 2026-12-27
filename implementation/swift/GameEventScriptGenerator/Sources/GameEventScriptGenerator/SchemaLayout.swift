// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The language-neutral generation layout: every type reached from the roots, bound once with the given parameters. Emitters
// read only this model, and its JSON form is compared between the ports.
struct GesSchemaLayout {
    static let version = 1
    // The roots in order as generated type names: the given ones, each network followed by the roots of its routes that are
    // no root yet.
    var roots: [String]
    // The roots as a schema set looks them up, in the order of roots: the declared name, written `:Name` or `Name()` where
    // the set declares it in both namespaces. Generated code binds them, and the JSON, headers and manifests name them.
    var rootNames: [String]
    var parameters: [GesLayoutParameter]
    var types: [GesLayoutType]
    // The handle types the roots reach, the roots of types with a root and network owners included, ordered by name.
    var handles: [GesLayoutHandle] = []
    // The networks among the roots, in root order.
    var networks: [GesLayoutNetwork] = []
    // The sources the schemas come from, under their file names, which code that converts GES values embeds. Not part of the JSON.
    var sources: [GesSchemaSource]
    // Whether the sources are GES's own schemas, whose embedded copies generated code parses as such.
    var isBuiltin = false

    func handle(_ name: String) -> GesLayoutHandle {
        guard let handle = handles.first(where: { $0.name == name }) else { preconditionFailure("Handle '@\(name)' is not in the layout.") }
        return handle
    }
}

// A network root: its hash bound with the layout's parameters and its routes in declared order.
struct GesLayoutNetwork {
    var name: String
    var hash: UInt64
    var routes: [GesLayoutRoute]
    // The views of the `owns` routes by handle type and view, one per route without a block.
    var owners: [GesLayoutOwner] = []
    // The `attached` lines of the blocks by handle type; each shows the full state of its type.
    var attached: [GesLayoutOwner] = []
    // The `subscribes` routes by handle type and view.
    var subscriptions: [GesLayoutSubscription] = []
    // The stores in store order, only when the owners alone do not tell them (specs/Schemas.md#generation-layout); else empty.
    var stores: [GesLayoutStore] = []
    // The party values in declared order, each with its type in the canonical form.
    var parties: [(name: String, type: String)] = []
    // Whether the network says `trim text from client`.
    var trimsText = false
    // The party values in declared order as generated code holds them.
    var partyPlans: [GesPartyPlan] = []

    // The views and then the attached lines: what generated code names a rule function or a cache for.
    var lines: [GesLayoutOwner] { owners + attached }
}

// One `subscribes` route: the subscribing side, `client` or `server`, the handle type's name without `@`, and the projection of
// the view when the network lists several views of the type, else empty.
struct GesLayoutSubscription {
    var side: String
    var handle: String
    var view: String
}

// One store: the handle type's name without `@`, the owning side, `client` or `server`, the schema the other side reads, whether
// the owner sends state along and accepts changes, whether the other side subscribes to it, and whether its entries carry no
// version although the type has one.
struct GesLayoutStore {
    var handle: String
    var side: String
    var view: String
    // With several views of the type, the further projections whose handles read this view
    // (specs/Network.md#reading-handles), by name.
    var readBy: [String]
    var sendingState: Bool
    var acceptingChanges: Bool
    var subscribed: Bool
    var withoutVersion: Bool
}

// One view of an `owns` route: the side, `client` or `server`, the handle type's name without `@`, the projection the other side
// reads, empty without one, whether the owner sends state along, whether it accepts changes from the other side, and its
// visibility rule, nil without one. `view` is the projection when the network lists several views of the type, whose
// generated members then name it, and empty otherwise.
struct GesLayoutOwner {
    var side: String
    var handle: String
    var projection: String
    var view: String
    var sendingState: Bool
    var acceptingChanges: Bool
    var visibility: GesSchemaComputedFieldInfo?
}

// A handle type: its name without `@`, its handle hash, its state schema's type name (empty without state) and the encodings of
// its identity, an `integer` or `text` id and its version, or for a type with a part the root's name, the part and, keyed, its own
// version. A revision has its integer encoding.
// A class, as the plan values of handles share it.
final class GesLayoutHandle {
    var name = ""
    var hash: UInt64 = 0
    var state = ""
    var id: GesLayoutEncoding?
    var version = GesHandleVersionKind.none
    var revision: GesLayoutEncoding?
    var root = ""
    var part: GesLayoutEncoding?

    // The root of a type without a part, which encodes like a type without a root with its root's id.
    var partlessRoot = ""

    // Whether the type is keyed by its root rather than attached to it.
    var keyed = false

    // The form that the handle type `<Name>Handle` checks, shared with models.
    var model = GesModelHandle()

    var hasPart: Bool { !root.isEmpty }

    var versioned: Bool { version != .none }

    static func versionName(_ kind: GesHandleVersionKind) -> String {
        switch kind {
        case .revision: "revision"
        case .sha1: "sha1"
        case .sha256: "sha256"
        case .gesHash: "ges"
        default: "none"
        }
    }
}

// One route: its side `client` or `server`, its verb `sends` or `publishes`, its root, its class `reliable`, `latest` or
// `bulk` and its rate in microseconds, 0 without one.
struct GesLayoutRoute {
    var index: Int
    var side: String
    var verb: String
    // The declared name of the root, which names the route's constants.
    var root: String
    // The generated type of the root, the root's name with the message suffix for a message.
    var type: String
    // The root as a schema set looks it up, see GesSchemaLayout.rootNames.
    var rootName: String
    // Whether the root is a schema, which the source names with `:`; a message or message set goes by its bare name.
    var isSchema: Bool
    var deliveryClass: String
    var rateMicroseconds: Int64

    // The root as the route spells it in source: a schema with `:`, a message or message set by its name.
    var written: String { isSchema ? ":" + root : root }

    // The route as its network declares it, with its rate in seconds or milliseconds, for generated documentation.
    var spelling: String { "\(side) \(verb) \(written) \(deliveryClass)" + (rateMicroseconds > 0 ? " at most every " + Self.rate(rateMicroseconds) : "") }

    // A rate in the largest of `s` and `ms` that writes it exactly, as many digits as it needs.
    static func rate(_ microseconds: Int64) -> String {
        if microseconds % 1_000_000 == 0 { return "\(microseconds / 1_000_000)s" }
        let fraction = microseconds % 1000
        if fraction == 0 { return "\(microseconds / 1000)ms" }
        var digits = String(fraction)
        while digits.count < 3 { digits = "0" + digits }
        while digits.hasSuffix("0") { digits.removeLast() }
        return "\(microseconds / 1000).\(digits)ms"
    }

    // The name of the route's constants: side, verb and root, which identify a route within its network.
    var name: String { (side == "client" ? "Client" : "Server") + (verb == "sends" ? "Sends" : "Publishes") + root }
}

struct GesLayoutParameter {
    var name: String
    var type: String
    var unit: String
    // The exact decimal in base units, as the binding hash spells it.
    var value: String
    // The value as a literal that binds to the same hash, which generated code passes when it binds its schemas.
    var literal: String
}

/// The default of a field: its kind, `number`, `boolean`, `tag`, `field` or `record`, and its value, a canonical decimal in
/// base units, a Boolean, a tag without `#` or a sibling field's name; a record lists the fields it names with their defaults.
struct GesLayoutDefault {
    var kind = GesSchemaDefaultKind.number
    var value = ""
    var boolean = false
    var entries: [GesLayoutDefaultEntry] = []

    static func of(_ field: GesSchemaFieldInfo) -> GesLayoutDefault? { field.defaultValue.map(of) }

    private static func of(_ fallback: GesSchemaDefaultInfo) -> GesLayoutDefault {
        GesLayoutDefault(
            kind: fallback.kind,
            value: fallback.number.map { "\($0.significand)e\($0.exponent)" } ?? fallback.name,
            boolean: fallback.boolean,
            entries: fallback.entries.map { GesLayoutDefaultEntry(name: $0.name, value: of($0.value)) }
        )
    }

    func write(_ json: inout GesSchemaLayoutJson.Writer) {
        json.key("default")
        json.beginValueObject()
        let kind =
            switch self.kind {
            case .number: "number"
            case .boolean: "boolean"
            case .tag: "tag"
            case .text: "text"
            case .field: "field"
            case .record: "record"
            case .empty: "empty"
            }
        json.string("kind", kind)
        if self.kind == .record {
            json.beginArray("entries")
            for entry in entries {
                json.beginObject()
                json.string("name", entry.name)
                entry.value.write(&json)
                json.endObject()
            }
            json.endArray()
        } else if self.kind == .boolean {
            json.boolean("value", boolean)
        } else if self.kind != .empty {
            json.string("value", value)
        }
        json.endObject()
    }
}

/// A field a record default names, with its value.
struct GesLayoutDefaultEntry {
    var name: String
    var value: GesLayoutDefault
}

/// A `let` of a schema: its kind, unit, exact value in base units and whether it is a whole Number within Int64.
struct GesLayoutConstant {
    var name = ""
    var type = ""
    var unit = ""
    var significand: Int64 = 0
    var exponent = 0
    var integer = false
    /// The unit symbol or `%` that a literal of it ends with, for generated documentation; not part of the JSON.
    var suffix = ""

    var value: String { "\(significand)e\(exponent)" }

    static func of(_ schema: GesSchema) -> [GesLayoutConstant] {
        schema.constants.map { constant in
            GesLayoutConstant(
                name: constant.name,
                type: constant.kind.rawValue,
                unit: GesSchemaLayoutBuilder.unitName(constant.kind, constant.unit),
                significand: constant.value.significand,
                exponent: constant.value.exponent,
                integer: constant.isInteger,
                suffix: constant.kind == .percentage ? "%" : constant.kind == .quantity ? constant.unit.suffix : ""
            )
        }
    }
}

struct GesLayoutType {
    // The generated type name: the declared name, with the message suffix for a message.
    var name = ""
    // The declared name, which values, documents, diagnostics and the JSON use.
    var declared = ""
    // The name a schema set looks the type up by: the declared name, `:Name` or `Name()` when a schema or set and a message
    // share it.
    var lookup = ""
    // The name of the source that declares it, which places it in split output.
    var source = ""
    var kind = GesSchemaKind.schema
    var hash: UInt64 = 0
    var bindingHash: UInt64 = 0
    var bindingHashDepends: [String] = []
    var maxByteCount = 0
    var maxByteCountDepends: [String] = []
    var fields: [GesLayoutField] = []
    var constants: [GesLayoutConstant] = []
    /// The fields written `computed by`, which are never encoded, with their checked expressions.
    var computed: [GesSchemaComputedFieldInfo] = []
    var tags: [String] = []
    // A message set's members as generated type names and as declared names, which name its cases.
    var members: [String] = []
    var memberNames: [String] = []
    var memberWidth = 0

    // A packed schema's word: its width of 8, 16, 32 or 64 bits and the bits its fields take; 0 for other types.
    var packedWidth = 0
    var packedBits = 0
    // Whether `extend schema` blocks may add fields, which have no encoding, so an encoder refuses a value that holds one.
    var open = false
}

struct GesLayoutField {
    var name = ""
    var path = ""
    var optional = false
    var key = false
    var unlabeled = false
    var defaultValue: GesLayoutDefault?
    var encoding = GesLayoutEncoding()
}

enum GesLayoutKind {
    case boolean
    case integer
    case quantized
    case float
    case tag
    case text
    case bytes
    case list
    case point
    case vector
    case box
    case schema
    case union
    case nothing
    case flags
    case disc
    case handle
    case handleMap
    // A date and time value (specs/Schemas.md#date-and-time): a scalar count with its range, or the parts of a Duration in corners.
    case temporal
    // A failure (specs/Schemas.md#failures): the tags of its closed set, or with details its tag and the optional details in corners.
    case failure
}

// A class, because a list's element and a union's alternatives nest encodings.
final class GesLayoutEncoding {
    var kind = GesLayoutKind.boolean

    // Numbers: what a value is, Number, Quantity or Percentage, and its unit.
    var type = ""
    var unit = ""
    var range = false
    var wrapping = false
    var lower: Int64 = 0
    var maxIndex: UInt64 = 0
    var width = 0

    // The bits a field of fixed width takes on the wire: a Boolean has no layout width but takes one bit.
    var bits: Int { kind == .boolean ? 1 : width }
    var numerator: Int64 = 0
    var tenPower: Int64 = 0
    var lowerValue = 0.0
    var upperValue = 0.0
    var deltaRange: UInt64 = 0
    var deltaWidth = 0
    var depends: [String] = []

    // The named type of one alternative that the value was written as, or empty (specs/Schemas.md#generation-layout).
    var named = ""

    // Tag sets, Texts and lists. A Tag of a named tag set carries its name.
    var tags: [String] = []
    var tagSet = ""
    var tagName = false
    // A Text written `untrimmed` (specs/Schemas.md#untrimmed-text).
    var untrimmed = false
    // The id of several values a handle's Text holds (specs/Schemas.md#ids-of-several-values): the List of a set, or the
    // name and fields of a record.
    var idSet: GesLayoutEncoding?
    var idRecord = ""
    var idFields: [GesLayoutField] = []
    var maxCount: Int64 = 0
    // A List of exactly maxCount elements, whose count the wire leaves out.
    var fixed = false
    var dice = false
    var poly = false
    var keyed = false
    var positionWidth = 0
    // A keyed List whose elements have a Text key or a Tag key without a set, which compares by its UTF-8 bytes.
    var textKey = false
    var element: GesLayoutField?

    // A recursive List: how many records of its schema nest at most, and 0 for every other List.
    var depth = 0

    // Point and Vector axes, the corners lower and upper of a Box or the centre and the radius of a Disc, union alternatives
    // and schema references. A Disc whose block leaves out the radius has the centre alone. A failure with details has
    // its tag and them.
    var axes: [GesLayoutField] = []
    var corners: [GesLayoutField] = []
    var alternatives: [GesLayoutField] = []
    var schema = ""

    // A handle or a handle Map's key: the handle type's name without `@`, and whether a handle carries its version.
    var handle = ""
    var versioned = false

    // The projection a handle reads through, empty for the full state; the JSON names it where a network lists its stores.
    var projection = ""

    // A date and time value: its type, the lower and upper count of a scalar type, and the form of a Duration.
    var temporalKind = GesSchemaTypeKind.nothing
    var upper: Int64 = 0
    var durationForm = GesSchemaDurationForm.full
}

// Builds the layout from bound schemas. Each reached schema is bound on its own, and a nested schema appears in its parent
// as a reference, since parameters belong to files and a schema binds the same wherever it is reached.
enum GesSchemaLayoutBuilder {
    // Messages have their own namespace, so a message is keyed `Name()`; `(` sorts below every name character, which keeps
    // the order of names that differ.
    static func build(_ set: GesSchemaSet, roots: [String], parameters: GesSchemaParameters, messageSuffix: String = "") throws -> GesSchemaLayout {
        guard !roots.isEmpty else { throw GesGeneratorError(GesGeneratorError.usage, "Specify at least one root.") }
        var reached: [String: GesSchema] = [:]
        var rootKeys: [String] = []
        var rootTypes: [String] = []
        var rootNames: [String] = []
        var parameterInfos: [String: GesSchemaParameterInfo] = [:]
        var networks: [GesNetwork] = []
        var handles: [String: GesHandleType] = [:]
        for root in roots {
            if let network = try findNetwork(set, root) {
                if rootKeys.contains(":" + network.name) { continue }
                rootKeys.append(":" + network.name)
                rootTypes.append(network.name)
                rootNames.append(set.namesBoth(network.name) ? ":" + network.name : network.name)
                // A network makes the roots of its routes roots of the generation.
                networks.append(network)
                for route in network.routes {
                    addRoot(set, route.root, &rootKeys, &rootTypes, &rootNames, messageSuffix)
                    self.root(route.root, &reached, &handles, &parameterInfos)
                }
                for owner in network.owners { reach(owner.handle, &reached, &handles) }
                for subscription in network.subscriptions { reach(subscription.handle, &reached, &handles) }
                for line in network.attached { reach(line.handle, &reached, &handles) }
                // A handle party value is held as its handle type's identity.
                for party in network.partyDescriptions where party.kind == .handle { reach(try set.handleType(party.handle), &reached, &handles) }
                continue
            }
            let schema = try set.schema(root)
            addRoot(set, schema, &rootKeys, &rootTypes, &rootNames, messageSuffix)
            self.root(schema, &reached, &handles, &parameterInfos)
        }
        var layoutParameters: [GesLayoutParameter] = []
        for name in parameterInfos.keys.sorted(by: GesText.scalarLess) {
            let parameter = parameterInfos[name]!
            let value = parameters.value(name)?.number.canonical ?? ""
            layoutParameters.append(
                GesLayoutParameter(name: name, type: parameter.kind.rawValue, unit: unitName(parameter.kind, parameter.unit), value: value, literal: literal(parameter.kind, parameter.unit, value))
            )
        }
        var types: [GesLayoutType] = []
        for name in reached.keys.sorted(by: GesText.scalarLess) { types.append(try type(set, reached[name]!, parameters, messageSuffix, root: rootKeys.contains(name))) }
        var layoutHandles: [GesLayoutHandle] = []
        for name in handles.keys.sorted(by: GesText.scalarLess) { layoutHandles.append(try handle(handles[name]!)) }
        let layoutNetworks = try networks.map { try network(set, $0, parameters, messageSuffix) }
        let sources = set.sources.map { source in
            let scalars = source.name.unicodeScalars
            let start = scalars.lastIndex { $0 == "/" || $0 == "\\" }.map { scalars.index(after: $0) } ?? scalars.startIndex
            return GesSchemaSource(name: String(scalars[start...]), text: source.text)
        }
        var layout = GesSchemaLayout(roots: rootTypes, rootNames: rootNames, parameters: layoutParameters, types: types, handles: layoutHandles, networks: layoutNetworks, sources: sources)
        layout.isBuiltin = set.isBuiltin
        return layout
    }

    // A network named plainly or `:Name`; a plain name that a message shares is ambiguous.
    private static func findNetwork(_ set: GesSchemaSet, _ name: String) throws -> GesNetwork? {
        let qualified = name.hasPrefix(":")
        let plain = qualified ? String(name.dropFirst()) : name
        guard let network = set.networks.first(where: { $0.name == plain }) else { return nil }
        if !qualified && set.namesBoth(plain) { _ = try set.schema(plain) }
        return network
    }

    private static func addRoot(_ set: GesSchemaSet, _ schema: GesSchema, _ keys: inout [String], _ types: inout [String], _ names: inout [String], _ messageSuffix: String) {
        let key = key(schema)
        if keys.contains(key) { return }
        keys.append(key)
        types.append(typeName(schema, messageSuffix))
        names.append(set.rootName(of: schema))
    }

    private static func key(_ schema: GesSchema) -> String { schema.kind == .message ? schema.name + "()" : schema.name }

    // The generated type name: a message's name ends with the suffix.
    static func typeName(_ schema: GesSchema, _ messageSuffix: String) -> String { schema.kind == .message ? schema.name + messageSuffix : schema.name }

    private static func root(_ schema: GesSchema, _ reached: inout [String: GesSchema], _ handles: inout [String: GesHandleType], _ parameterInfos: inout [String: GesSchemaParameterInfo]) {
        reach(schema, &reached, &handles)
        for parameter in schema.parameters { parameterInfos[parameter.name] = parameter }
    }

    private static func network(_ set: GesSchemaSet, _ network: GesNetwork, _ parameters: GesSchemaParameters, _ messageSuffix: String) throws -> GesLayoutNetwork {
        func side(_ side: GesNetworkSide) -> String { side == .client ? "client" : "server" }

        func named(_ handle: GesHandleType, _ projection: String) -> String {
            network.owners.reduce(0) { $1.handle.name == handle.name ? $0 + 1 : $0 } > 1 ? projection : ""
        }

        let routes = network.routes.map { route in
            GesLayoutRoute(
                index: route.index,
                side: side(route.side),
                verb: route.verb == .sends ? "sends" : "publishes",
                root: route.root.name,
                type: typeName(route.root, messageSuffix),
                rootName: set.rootName(of: route.root),
                isSchema: route.root.kind == .schema,
                deliveryClass: GesBoundNetwork.className(route.deliveryClass),
                rateMicroseconds: route.rateMicroseconds
            )
        }
        let owners = network.owners.map { owner in
            GesLayoutOwner(
                side: side(owner.side),
                handle: owner.handle.name,
                projection: owner.projection?.name ?? "",
                view: named(owner.handle, owner.projection?.name ?? ""),
                sendingState: owner.sendsState,
                acceptingChanges: owner.acceptsChanges,
                visibility: owner.visibility
            )
        }
        let attached = network.attached.map { line in
            GesLayoutOwner(side: side(line.side), handle: line.handle.name, projection: "", view: "", sendingState: line.sendsState, acceptingChanges: line.acceptsChanges, visibility: line.visibility)
        }
        let subscriptions = network.subscriptions.map { GesLayoutSubscription(side: side($0.side), handle: $0.handle.name, view: named($0.handle, $0.projection?.name ?? "")) }
        let bound = try network.bind(parameters: parameters)
        var stores: [GesLayoutStore] = []
        if network.hasBlockStores {
            // The projections, beside the store's own, whose handles read the store among several views of its type.
            func readBy(_ store: GesNetworkStore) -> [String] {
                if bound.views(store.type.name).count == 1 { return [] }
                return store.type.projections.filter { $0 !== store.projection && bound.readStore(store.type, $0)?.index == store.index }.map(\.name)
            }

            stores = bound.stores.map { store in
                GesLayoutStore(
                    handle: store.type.name,
                    side: side(store.side),
                    view: store.view.name,
                    readBy: readBy(store),
                    sendingState: store.sendsState,
                    acceptingChanges: store.acceptsChanges,
                    subscribed: store.subscribed,
                    withoutVersion: store.hidesVersion
                )
            }
        }
        return GesLayoutNetwork(
            name: network.name,
            hash: bound.hash,
            routes: routes,
            owners: owners,
            attached: attached,
            subscriptions: subscriptions,
            stores: stores,
            parties: network.partyTypes,
            trimsText: network.trimsText,
            partyPlans: network.partyDescriptions.map(GesPartyPlan.init)
        )
    }

    private static func reach(_ schema: GesSchema, _ reached: inout [String: GesSchema], _ handles: inout [String: GesHandleType]) {
        let key = key(schema)
        if reached[key] != nil { return }
        reached[key] = schema
        for member in schema.members { reach(member, &reached, &handles) }
        for field in schema.fields {
            for type in field.alternatives { reach(type, &reached, &handles) }
        }
    }

    private static func reach(_ type: GesSchemaType, _ reached: inout [String: GesSchema], _ handles: inout [String: GesHandleType]) {
        if let schema = type.schema { reach(schema, &reached, &handles) }
        if let handle = type.handleType { reach(handle, &reached, &handles) }
        for element in type.element { reach(element, &reached, &handles) }
    }

    // A handle type brings its root. Its state stays outside the layout: the wire carries only the identity, and a
    // state, often a document, need not be encodable.
    private static func reach(_ handle: GesHandleType, _ reached: inout [String: GesSchema], _ handles: inout [String: GesHandleType]) {
        if handles[handle.name] != nil { return }
        handles[handle.name] = handle
        if let root = handle.root { reach(root, &reached, &handles) }
    }

    // The encodings of a handle type's identity, from the nodes of the type on its own: the group, then the id, the version
    // and the part of a type with one. An attached type with a part carries its root's version, whose encoding its root has.
    private static func handle(_ type: GesHandleType) throws -> GesLayoutHandle {
        let nodes = try type.bindNodes().nodes
        let handle = GesLayoutHandle()
        handle.name = type.name
        handle.hash = type.hash
        handle.state = type.stateName
        handle.version = type.version
        handle.keyed = type.isKeyed
        handle.model = try GesModelHandle.of(type)
        if let root = type.root {
            if type.part == nil { handle.partlessRoot = root.name } else { handle.root = root.name }
        }
        var index = 1
        if !handle.hasPart { handle.id = key(nodes[index]) }
        index = nodes[index].next
        if type.version == .revision && (!handle.hasPart || type.isKeyed) {
            let revision = GesLayoutEncoding()
            number(nodes[index], .number, .none, nil, nil, revision)
            handle.revision = revision
        }
        if type.version != .none { index = nodes[index].next }
        if handle.hasPart { handle.part = key(nodes[index]) }
        // An id or part written as a named type keeps its name, as a field's encoding does; a part-less type's is its root's.
        (handle.part ?? handle.id)!.named = type.keyNamed
        if !handle.hasPart && type.holdsIdValues { try idValues(type, handle.id!) }
        return handle
    }

    // The generation layout of the handle type that declares an id of several values, a part-less type's root, with that id
    // alone; generated TypeScript binds the type from it.
    static func idLayout(_ type: GesHandleType) throws -> String {
        var declarer = type
        while let root = declarer.root { declarer = root }
        let nodes = try declarer.bindNodes().nodes
        let id = key(nodes[1])
        id.named = declarer.keyNamed
        try idValues(declarer, id)
        return GesSchemaLayoutJson.idLayout(declarer.name, id)
    }

    // The form of an id of several values on its Text: the List of a set from the form's nodes, or the record's name and its
    // fields as a type writes them.
    private static func idValues(_ type: GesHandleType, _ id: GesLayoutEncoding) throws {
        if let schema = type.idRecord {
            id.idRecord = schema.name
            id.idFields = fields(schema, try schema.bind(parameters: GesSchemaParameters()))
            return
        }
        guard let (nodes, infos) = type.idSetNodes else { return }
        let set = GesLayoutEncoding()
        list(nodes[0], set)
        let element = nodes[1]
        let item = GesLayoutEncoding()
        if element.kind == .text {
            item.kind = .text
            item.maxCount = element.maxCount
            item.width = element.width
        } else if element.kind == .tag {
            item.kind = .tag
            item.tags = infos[1].tags
            item.tagSet = infos[1].tagSet
            item.width = element.width
        } else {
            number(element, infos[1].valueKind, infos[1].unit, nil, nil, item)
        }
        set.element = GesLayoutField(name: "[]", path: infos[1].path, encoding: item)
        id.idSet = set
    }

    private static func key(_ node: GesSchemaNode) -> GesLayoutEncoding {
        let encoding = GesLayoutEncoding()
        if node.kind == .text {
            encoding.kind = .text
            encoding.maxCount = node.maxCount
            encoding.width = node.width
        } else {
            number(node, .number, .none, nil, nil, encoding)
        }
        return encoding
    }

    // A root is bound as a root; a type a root reaches is bound on its own without the root's anchor check, since the anchors
    // its dependent fields look up in enclosing records were checked with the root that reaches it.
    private static func type(_ set: GesSchemaSet, _ schema: GesSchema, _ parameters: GesSchemaParameters, _ messageSuffix: String, root: Bool) throws -> GesLayoutType {
        let bound = root ? try schema.bind(parameters: parameters) : try schema.bindReached(parameters: parameters)
        var type = GesLayoutType()
        type.name = typeName(schema, messageSuffix)
        type.declared = schema.name
        type.lookup = set.rootName(of: schema)
        type.source = schema.kind == .schema ? set.sourceName(of: schema.name) : set.messageSourceName(of: schema.name)
        type.kind = schema.kind
        type.hash = bound.hash
        type.bindingHash = bound.bindingHash
        type.maxByteCount = bound.maxByteCount
        type.packedWidth = schema.packedWidth
        type.packedBits = schema.packedBits
        type.open = schema.isOpen
        type.bindingHashDepends = schema.parameters.map(\.name)
        var depends = Set<String>()
        if schema.kind == .messages {
            type.members = schema.members.map { typeName($0, messageSuffix) }
            type.memberNames = schema.members.map(\.name)
            type.memberWidth = bound.memberWidth
            type.fields = fields(schema, bound)
            for field in type.fields { collect(field, &depends) }
            for member in bound.members {
                for field in fields(member.schema, member) { collect(field, &depends) }
            }
        } else {
            type.fields = fields(schema, bound)
            type.constants = GesLayoutConstant.of(schema)
            type.computed = schema.computedFields
            for field in type.fields { collect(field, &depends) }
            type.tags = schema.tags
        }
        type.maxByteCountDepends = depends.sorted(by: GesText.scalarLess)
        return type
    }

    private static func fields(_ schema: GesSchema, _ bound: GesBoundSchema) -> [GesLayoutField] {
        var fields: [GesLayoutField] = []
        var index = 0
        for info in schema.fields {
            var field = field(bound, &index, info.name, info.alternatives)
            field.unlabeled = info.isUnlabeled
            field.defaultValue = GesLayoutDefault.of(info)
            fields.append(field)
        }
        return fields
    }

    // The parameters that a width of a binding depends on: those its fields and nested schemas name in their bounds.
    private static func collect(_ field: GesLayoutField, _ depends: inout Set<String>) {
        let encoding = field.encoding
        depends.formUnion(encoding.depends)
        if let element = encoding.element { collect(element, &depends) }
        for axis in encoding.axes { collect(axis, &depends) }
        if encoding.kind == .failure { for part in encoding.corners { collect(part, &depends) } }
        for alternative in encoding.alternatives { collect(alternative, &depends) }
    }

    // One field from its description and its nodes, which start at `index`; `index` moves past them.
    private static func field(_ bound: GesBoundSchema, _ index: inout Int, _ name: String, _ alternatives: [GesSchemaType]) -> GesLayoutField {
        let node = bound.nodes[index]
        var field = GesLayoutField(name: name, path: bound.infos[index].path, optional: node.optional, key: node.key)
        if alternatives.count == 1 {
            field.encoding = encoding(bound, &index, alternatives[0])
            field.encoding.named = alternatives[0].named
            return field
        }
        let union = GesLayoutEncoding()
        union.kind = .union
        union.width = node.width
        index += 1
        let byUnit = alternatives.count(where: { $0.kind == .quantity }) > 1
        for alternative in alternatives {
            let path = bound.infos[index].path
            let given = GesSchemaType.alternativeLabel(alternative.label, alternative.kind, alternative.unit, byUnit: byUnit)
            let label = given.isEmpty ? String(path[path.index(after: path.lastIndex(of: ":")!)...].drop { $0 == "@" }) : given
            let encoding: GesLayoutEncoding
            if alternative.kind == .nothing {
                index += 1
                encoding = GesLayoutEncoding()
                encoding.kind = .nothing
            } else {
                encoding = self.encoding(bound, &index, alternative)
            }
            encoding.named = alternative.named
            union.alternatives.append(GesLayoutField(name: label, path: path, encoding: encoding))
        }
        field.encoding = union
        return field
    }

    private static func encoding(_ bound: GesBoundSchema, _ index: inout Int, _ type: GesSchemaType) -> GesLayoutEncoding {
        let start = index
        let node = bound.nodes[index]
        let encoding = GesLayoutEncoding()
        switch type.kind {
        case .boolean:
            encoding.kind = .boolean
        case .number, .percentage, .quantity:
            number(node, type.kind, type.unit, type.lower, type.upper, encoding)
        case .tag where node.kind == .tag:
            encoding.kind = .tag
            encoding.tags = bound.infos[index].tags
            encoding.tagSet = bound.infos[index].tagSet
            encoding.width = node.width
        case .flags:
            encoding.kind = .flags
            encoding.tags = bound.infos[index].tags
            encoding.width = node.width
        case .bytes:
            encoding.kind = .bytes
            encoding.maxCount = node.maxCount
            encoding.width = node.width
        case .tag, .text:
            encoding.kind = .text
            encoding.tagName = node.isTagText
            encoding.untrimmed = type.isUntrimmed
            encoding.maxCount = node.maxCount
            encoding.width = node.width
        case .list:
            list(node, encoding)
            encoding.textKey = node.keyedElements && bound.nodes[start + 2].kind == .text
            encoding.depth = type.depth
            index += 1
            encoding.element = field(bound, &index, "[]", type.element)
            return encoding
        case .dice:
            list(node, encoding)
            encoding.dice = true
            index += 1
            let roll = GesLayoutEncoding()
            number(bound.nodes[index], .number, .none, type.lower, type.upper, roll)
            encoding.element = GesLayoutField(name: "[]", path: bound.infos[index].path, encoding: roll)
            index += 1
            return encoding
        case .point, .vector:
            encoding.kind = type.kind == .point ? .point : .vector
            encoding.unit = unitName(type.kind, type.unit)
            index += 1
            axes(bound, &index, start, type, encoding)
            return encoding
        case .box:
            // Two corners, each a Point of the block's axes.
            encoding.kind = .box
            encoding.unit = unitName(type.kind, type.unit)
            index += 1
            encoding.corners.append(corner(bound, &index, type))
            encoding.corners.append(corner(bound, &index, type))
            return encoding
        case .disc:
            // The centre, a Point of the block's axes x and y, then the radius, unless the block leaves it out.
            encoding.kind = .disc
            encoding.unit = unitName(type.kind, type.unit)
            let disc = index
            index += 1
            encoding.corners.append(corner(bound, &index, type))
            if index < bound.nodes[disc].next {
                let radius = GesLayoutEncoding()
                let bounds = type.axes.last { $0.name == "radius" }
                number(bound.nodes[index], .number, .none, bounds?.lower, bounds?.upper, radius)
                encoding.corners.append(GesLayoutField(name: bound.infos[index].name, path: bound.infos[index].path, encoding: radius))
                index += 1
            }
            return encoding
        case .poly:
            // A List of Points with the axes x and y.
            list(node, encoding)
            encoding.poly = true
            encoding.unit = unitName(type.kind, type.unit)
            index += 1
            encoding.element = corner(bound, &index, type)
            return encoding
        case .handle:
            encoding.kind = .handle
            encoding.handle = type.handleType!.name
            encoding.versioned = type.isVersioned
            encoding.projection = type.projection?.name ?? ""
            index = node.next
            return encoding
        case .map where type.handleType != nil:
            // The List node, then each entry's group of the key, a handle, and the value.
            encoding.kind = .handleMap
            encoding.handle = type.handleType!.name
            encoding.maxCount = node.maxCount
            encoding.width = node.width
            index += 2
            index = bound.nodes[index].next
            encoding.element = field(bound, &index, "[]", type.element)
            return encoding
        case .duration:
            // The parts the form holds, each an integer with its range.
            encoding.kind = .temporal
            encoding.temporalKind = type.kind
            encoding.durationForm = type.durationForm
            index += 1
            while index < node.next {
                let part = GesLayoutEncoding()
                number(bound.nodes[index], .number, .none, nil, nil, part)
                encoding.corners.append(GesLayoutField(name: bound.infos[index].name, path: bound.infos[index].path, encoding: part))
                index += 1
            }
            return encoding
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth:
            // The count in `width` bits as the index above `lower`.
            encoding.kind = .temporal
            encoding.temporalKind = type.kind
            encoding.lower = node.lower
            encoding.upper = node.lower + Int64(node.maxIndex)
            encoding.range = true
            encoding.maxIndex = node.maxIndex
            encoding.width = node.width
        case .reference:
            index = node.next
            return reference(bound, start, type.schema!)
        case .failure:
            // The tag of the closed set, or a record of it and the details of the schema that `with` names.
            encoding.kind = .failure
            index = node.next
            guard let schema = type.schema else {
                encoding.tags = bound.infos[start].tags
                encoding.width = node.width
                return encoding
            }
            let reason = GesLayoutEncoding()
            reason.kind = .tag
            reason.width = bound.nodes[start + 1].width
            reason.tags = bound.infos[start + 1].tags
            encoding.corners.append(GesLayoutField(name: bound.infos[start + 1].name, path: bound.infos[start + 1].path, encoding: reason))
            encoding.corners.append(GesLayoutField(name: bound.infos[start + 2].name, path: bound.infos[start + 2].path, optional: true, encoding: reference(bound, start + 2, schema)))
            return encoding
        default:
            preconditionFailure("A \(type.kind.rawValue) has no encoding.")
        }
        index += 1
        return encoding
    }

    private static func reference(_ bound: GesBoundSchema, _ index: Int, _ schema: GesSchema) -> GesLayoutEncoding {
        let encoding = GesLayoutEncoding()
        encoding.kind = .schema
        encoding.schema = bound.infos[index].schemaName
        encoding.depends = schema.parameters.map(\.name).sorted(by: GesText.scalarLess)
        return encoding
    }

    // The axes of a Point, a Box corner or a Poly point, whose group node ends at `group`'s next.
    private static func axes(_ bound: GesBoundSchema, _ index: inout Int, _ group: Int, _ type: GesSchemaType, _ encoding: GesLayoutEncoding) {
        var axis = 0
        while axis < 3 && index < bound.nodes[group].next {
            let bounds = type.axes.isEmpty ? nil : type.axes[axis]
            let axisEncoding = GesLayoutEncoding()
            number(bound.nodes[index], .number, .none, bounds?.lower, bounds?.upper, axisEncoding)
            encoding.axes.append(GesLayoutField(name: bound.infos[index].name, path: bound.infos[index].path, encoding: axisEncoding))
            index += 1
            axis += 1
        }
    }

    private static func corner(_ bound: GesBoundSchema, _ index: inout Int, _ type: GesSchemaType) -> GesLayoutField {
        let group = index
        let corner = GesLayoutEncoding()
        corner.kind = .point
        corner.unit = unitName(type.kind, type.unit)
        index += 1
        axes(bound, &index, group, type, corner)
        return GesLayoutField(name: bound.infos[group].name, path: bound.infos[group].path, encoding: corner)
    }

    private static func list(_ node: GesSchemaNode, _ encoding: GesLayoutEncoding) {
        encoding.kind = .list
        encoding.maxCount = node.maxCount
        encoding.fixed = node.fixed
        encoding.width = node.width
        encoding.keyed = node.keyedElements
        encoding.positionWidth = node.keyedElements ? node.positionWidth : 0
    }

    private static func number(_ node: GesSchemaNode, _ kind: GesSchemaTypeKind, _ unit: GesQuantityUnit, _ lower: GesSchemaBound?, _ upper: GesSchemaBound?, _ encoding: GesLayoutEncoding) {
        switch node.kind {
        case .integer: encoding.kind = .integer
        case .quantized: encoding.kind = .quantized
        default: encoding.kind = .float
        }
        encoding.type = kind.rawValue
        encoding.unit = unitName(kind, unit)
        encoding.range = node.hasRange
        encoding.wrapping = node.wrapping
        encoding.width = node.width
        encoding.deltaRange = node.deltaRange
        encoding.deltaWidth = node.deltaWidth
        if node.kind == .integer || node.kind == .quantized {
            encoding.lower = node.lower
            encoding.maxIndex = node.maxIndex
        }
        if node.kind == .quantized {
            encoding.numerator = node.p
            encoding.tenPower = Int64(node.sBinary)
        }
        if node.kind == .quantized || (node.kind == .float && node.hasRange) {
            encoding.lowerValue = node.lowerValue
            encoding.upperValue = node.upperValue
        }
        var depends = Set<String>()
        if let lower, lower.isParameter { depends.insert(lower.parameter) }
        if let upper, upper.isParameter { depends.insert(upper.parameter) }
        encoding.depends = depends.sorted(by: GesText.scalarLess)
    }

    // A Percentage holds a fraction, so its literal moves the exponent by two; a Quantity takes the symbol of its unit.
    private static func literal(_ kind: GesSchemaTypeKind, _ unit: GesQuantityUnit, _ value: String) -> String {
        if value.isEmpty { return "" }
        if kind == .percentage {
            let exponent = value.firstIndex(of: "e")!
            return String(value[...exponent]) + String(Int64(value[value.index(after: exponent)...])! + 2) + "%"
        }
        return kind == .quantity && unit != .none ? value + unit.suffix : value
    }

    static func unitName(_ kind: GesSchemaTypeKind, _ unit: GesQuantityUnit) -> String {
        (kind == .quantity || kind == .point || kind == .vector || kind == .box || kind == .poly || kind == .disc) && unit != .none ? unit.rawValue : "none"
    }
}
