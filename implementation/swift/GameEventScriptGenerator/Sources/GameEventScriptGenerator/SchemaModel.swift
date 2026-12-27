// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The language-neutral model layout: every schema reached from the model roots, described without binding, since a model
// type is a plain value that is never encoded. Model emitters read only this, and its JSON form is compared between ports.
struct GesModelLayout {
    static let version = 1

    var roots: [String]
    var types: [GesModelType]
    /// The schemas whose fields reached types take unchanged with `with`, directly or through each other, by name.
    var protocols: [GesModelProtocol] = []
    /// The schema sources, with their file names only, which generated code that reads documents embeds.
    var sources: [GesSchemaSource] = []
    /// Whether the sources are GES's own schemas, whose embedded copies generated code parses as such.
    var isBuiltin = false
    // The handle types the types reach, ordered by name, each with the root of a type with a part.
    var handles: [GesModelHandle] = []

    func type(_ name: String) -> GesModelType { types.first { $0.name == name }! }

    // The suffix of the generated message type names, which a set's members, named as declared, take for their types.
    var messageSuffix = ""

    func memberType(_ member: String) -> String { member + messageSuffix }

    // The named tag sets that another generation's namespace declares for this one, which it references there, and the index
    // of that generation among the used ones by name.
    var sharedTagSets: Set<String> = []
    var tagSetGroups: [String: Int] = [:]

    // The named unions that fields, List elements and Map values hold by name, each as a field of that name, by name.
    var unions: [String: GesModelField] = [:]

    // The named unions that another generation's namespace declares for this one, which it references there, and the index of
    // that generation among the used ones by name.
    var sharedUnions: Set<String> = []
    var unionGroups: [String: Int] = [:]

    // The namespaces of the models this generation uses (`--use-models`) in their order, or nil.
    var usedModels: [String]?

    // The named types of one alternative that the layout names (`named` of a value, a handle's id or part, or another named
    // type's definition), each with the type it stands for as its declaration writes it, by name.
    var namedTypes: [String: GesModelField] = [:]
}

struct GesModelType {
    // The generated type name, which a message takes with the message suffix, and the declared name, which GES messages,
    // records, documents and the layout keep.
    var name = ""
    var declared = ""
    var hash: UInt64 = 0

    // A schema, a message reached by a model set or a model set; the name a schema set looks it up by.
    var kind = GesSchemaKind.schema
    var lookup = ""

    // The tags of a message and the members of a set, in declared order.
    var tags: [String] = []
    var members: [String] = []
    var fields: [GesModelField] = []
    var constants: [GesLayoutConstant] = []
    /// The schemas it takes unchanged with `with`, whose protocols or interfaces it adopts, in declared order.
    var takes: [String] = []
    /// The fields written `computed by`, which models derive from their other fields.
    var computed: [GesSchemaComputedFieldInfo] = []
    /// The rule tests of the filtered projections that select from this type, one Boolean per projection in declared order,
    /// which models derive like computed fields (specs/Schemas.md#filtered-projections).
    var matches: [GesSchemaComputedFieldInfo] = []
    /// The computed fields and rule tests together, which the helper library serves.
    var derived: [GesSchemaComputedFieldInfo] { matches.isEmpty ? computed : computed + matches }

    // Whether the schema is `open`, so that its model keeps the fields that other sources add (specs/Schemas.md#added-fields).
    var open = false

    // The wire layout of a packed schema, whose fields' encodings place them in its word; nil for other types.
    var packed: GesSchemaLayout?

    // The conversions of a projection from the schemas it narrows that the layout holds, nearest first.
    var conversions: [GesModelConversion] = []

    // Whether another generation's namespace declares the type for this one, the index of that generation among the used
    // ones, and that namespace as the emitter writes a reference to it, such as `global::Model.` or `Model.`; nil for a type
    // this generation declares.
    var shared = false
    var group = 0
    var space: String?
}

// A projection's conversion from one schema it narrows: per taken field, the field names of its path within that schema.
struct GesModelConversion {
    var source = ""
    var paths: [[String]] = []
}

// A handle type: its identity's form, which a model type `<Name>Handle` checks, and the state schema, a type of the layout.
struct GesModelHandle {
    var name = ""
    var hash: UInt64 = 0
    var state = ""
    var version = GesHandleVersionKind.none

    // The id of a type without a part, or the part and the root's name of a type with one. A type with a root and without a
    // part has its root's id as its own and builds like a type without a root; partlessRoot names its root. A keyed type with a
    // part holds its root without a version and its own version; an attached one carries its root's.
    var id: GesHandleKey?
    var root: String?
    var part: GesHandleKey?
    var partlessRoot: String?
    var keyed = false

    // The named type the id or part is written as (a part-less type's is its root's id), as a field's `named`; empty for one
    // written in place.
    var named = ""

    // The projections of the state that the layout holds, by name.
    var projections: [String] = []

    // Whether another generation's namespace declares the handle's model type, the index of that generation among the used
    // ones, and that namespace as a reference prefix.
    var shared = false
    var group = 0
    var space: String?

    // The form of an id of several values that a type without a part holds as its canonical text; nil for any other type.
    var idValues: GesModelIdValues?

    var hasPart: Bool { root != nil }

    // Whether the type is keyed by its root and has a part, so that it holds its own version beside its root.
    var isKeyed: Bool { keyed && hasPart }

    // The key that equality compares after the root's id of a type with a part: its part; the id for any other.
    var key: GesHandleKey { (hasPart ? part : id)! }

    static func of(_ handle: GesHandleType) throws -> GesModelHandle {
        GesModelHandle(
            name: handle.name,
            hash: handle.hash,
            state: handle.stateName,
            version: handle.version,
            id: handle.id,
            root: handle.part == nil ? nil : handle.root?.name,
            part: handle.part,
            partlessRoot: handle.part == nil ? handle.root?.name : nil,
            keyed: handle.isKeyed,
            named: handle.keyNamed,
            idValues: handle.part == nil && handle.holdsIdValues ? try GesModelIdValues.of(handle) : nil
        )
    }
}

/// An id of several values (specs/Schemas.md#ids-of-several-values): the type that declares it, a part-less type's root, whose
/// runtime type generated code converts with, and the element of a set or the name of a record.
struct GesModelIdValues {
    var declarer = ""
    var record = ""
    // The smallest generation layout of the declaring type, from which generated TypeScript binds it.
    var layout = ""
    var element = GesSchemaNodeKind.text
    var elementType = GesSchemaTypeKind.nothing
    var unit = GesQuantityUnit.none

    var isSet: Bool { record.isEmpty }

    // A quoted canonical text for the documentation, such as `'["north"]'`.
    var example: String {
        if !isSet { return "'{...}'" }
        switch element {
        case .text, .tag: return "'[\"north\"]'"
        case .integer: return "'[7]'"
        default: return "'[1.5]'"
        }
    }

    static func of(_ handle: GesHandleType) throws -> GesModelIdValues {
        var declarer = handle
        while let root = declarer.root { declarer = root }
        var values = GesModelIdValues(declarer: declarer.name, record: handle.idRecord?.name ?? "", layout: try GesSchemaLayoutBuilder.idLayout(handle))
        if let (nodes, infos) = handle.idSetNodes {
            values.element = nodes[1].kind
            values.elementType = infos[1].valueKind
            values.unit = infos[1].unit
        }
        return values
    }
}

/// A schema that types take with `with`: generated as a protocol (Swift) or interface (C#) with read-only properties. It
/// refines the protocols of the schemas it takes unchanged and requires its other fields whose type is shared by name, as
/// every field's type is except a union, Flags and a closed Tag written in place, which generated code declares per field.
struct GesModelProtocol {
    var name = ""
    var isAbstract = false
    var takes: [String] = []
    var fields: [GesModelField] = []

    // Whether another generation's namespace declares the protocol, the index of that generation among the used ones, and that
    // namespace as a reference prefix.
    var shared = false
    var group = 0
    var space: String?
}

final class GesModelField {
    var name = ""
    var path = ""
    var optional = false
    var key = false
    var defaultValue: GesLayoutDefault?
    var value = GesModelValue()

    // Whether a message argument is written without a label, so that its message carries the label `_`.
    var unlabeled = false

    // Whether the member takes the suffix Value because a schema lends the field with `with` and the field is named like that
    // schema or one that takes it, so that the interface or protocol and every type taking it name it alike.
    var renamed = false
}

enum GesModelKind {
    case boolean, number, tag, text, bytes, list, dice, point, vector, schema, union, nothing, flags, box, poly, disc
    // Free data: a Map of any values, and a List without an element type, whose elements are any values.
    case map, values
    // A handle, and a Map from handles of one type to values, whose value is its element.
    case handle, handleMap
    // Values only documents describe (specs/Schemas.md#dependent-fields): a type value, a handler, a handler set, and a value
    // whose type another field decides, held as data.
    case typeValue, handler, handlerSet, dependent
    // A date and time value (specs/Schemas.md#date-and-time), whose type is in temporal.
    case temporal
    // A failure (specs/Schemas.md#failures), whose alternatives are its tag and, where the type names them, its details.
    case failure
}

final class GesModelValue {
    var kind = GesModelKind.boolean
    // A date and time value: its type, the counts of its range and the form of a Duration.
    var temporal = GesSchemaTypeKind.nothing
    var temporalLower: Int64?
    var temporalUpper: Int64?
    var durationForm = GesSchemaDurationForm.full
    // What a dependent field depends on, as a reader writes it after the type: ` path in source`, ` in actions`, ` of @Drone`;
    // the whole type of a dependent value: `type at path`.
    var constraint = ""
    // Numbers: Number, Quantity or Percentage, the unit and the documented limits as canonical decimals or parameter names.
    var type = ""
    var unit = "none"
    var integer = false
    var wrapping = false
    var lower: String?
    var upper: String?
    var step: String?
    // A closed tag set, empty for any tag, or the members of Flags; the documented maximum of a Tag, Text, List or Dice.
    var tags: [String] = []
    var tagSet = ""

    // The named union a union is, written by name; empty for one written in place.
    var union = ""

    // The named type of one alternative the value was written as, or empty.
    var named = ""
    var max: Int64?
    // A Text written `untrimmed` (specs/Schemas.md#untrimmed-text).
    var untrimmed = false
    // A List of exactly max elements.
    var fixed = false
    var element: GesModelField?
    // The depth of a recursive List, 0 for every other List.
    var depth = 0
    // The axes a Point or Vector declares, empty without an axis block; union alternatives; a schema reference.
    var axes: [String] = []
    var alternatives: [GesModelField] = []
    var schema = ""

    // Whether the schema is packed, so that its type is a value type over one word.
    var packed = false

    // Whether a schema value's schema is `open`.
    var open = false

    // The handle type of a handle or a handle Map's key, and whether a handle carries its version.
    var handle = ""
    var versioned = false

    // The namespace, as a reference prefix, of the schema, handle type, named tag set or named union this value names where
    // another generation declares it; nil where this generation does.
    var space: String?
}

enum GesModelLayoutBuilder {
    // The suffix names the message types; generation checks that no two types share a generated name, while the
    // language-neutral layout lists a message beside a schema of its name.
    static func build(_ set: GesSchemaSet, roots: [String], messageSuffix: String = "", checkNames: Bool = true) throws -> GesModelLayout {
        guard !roots.isEmpty else { throw GesGeneratorError(GesGeneratorError.usage, "Specify at least one root.") }
        var reached: [String: GesSchema] = [:]
        var handles: [String: GesHandleType] = [:]
        var rootNames: [String] = []
        for root in roots {
            let schema = try set.schema(root)
            if rootNames.contains(schema.name) { continue }
            if schema.kind == .message {
                throw GesGeneratorError(GesGeneratorError.usage, "The model root '\(root)' is a message; a model root is a schema or message set.")
            }
            if schema.isAbstract {
                throw GesGeneratorError(GesGeneratorError.usage, "The model root '\(root)' is abstract; only its protocol is generated, where a model takes it.")
            }
            rootNames.append(schema.name)
            reach(schema, &reached, &handles, messageSuffix)
        }
        if checkNames { try self.checkNames(reached, messageSuffix) }
        // A model root that is the state of a handle type with a Text id of its own reaches that type, whose store holds it.
        // A handle's state is a schema, which a message of the same name does not stand for.
        for handle in set.handleTypes
        where handle.root == nil && handle.hasState && handle.id?.isText == true && rootNames.contains(handle.stateName)
            && reached[handle.stateName]?.kind == .schema
        {
            reach(handle, &handles)
        }
        var types: [GesModelType] = []
        var unions: [String: GesModelField] = [:]
        for name in reached.keys.sorted(by: GesText.scalarLess) {
            let schema = reached[name]!
            var type = GesModelType(
                name: GesSchemaLayoutBuilder.typeName(schema, messageSuffix),
                declared: schema.name,
                hash: schema.hash,
                kind: schema.kind,
                lookup: set.rootName(of: schema),
                constants: GesLayoutConstant.of(schema)
            )
            type.open = schema.isOpen
            type.computed = schema.computedFields
            type.matches = set.schemas.compactMap { $0.source === schema ? $0.match : nil }
            if schema.packedWidth > 0 { type.packed = try GesSchemaLayoutBuilder.build(set, roots: [set.rootName(of: schema)], parameters: GesSchemaParameters()) }
            for info in schema.fields {
                let field = try self.field(info.name, info.name, info.alternatives)
                try self.unions(info.alternatives, &unions)
                field.optional = info.isOptional
                field.key = info.isKey
                field.unlabeled = schema.kind != .schema && info.isUnlabeled
                field.defaultValue = GesLayoutDefault.of(info)
                type.fields.append(field)
            }
            type.takes = schema.takes.filter(\.isUnchanged).map(\.schema.name)
            if schema.kind == .message { type.tags.append(contentsOf: schema.tags) }
            type.members = schema.members.map(\.name)
            // A projection converts from its source and every schema below it that the layout holds.
            for case (let source?, let paths) in schema.projectionSources where reached[source.name] === source {
                type.conversions.append(GesModelConversion(source: source.name, paths: paths))
            }
            types.append(type)
        }
        var layout = GesModelLayout(roots: rootNames, types: types)
        layout.messageSuffix = messageSuffix
        layout.unions = unions
        for name in handles.keys.sorted(by: GesText.scalarLess) {
            let handle = handles[name]!
            var model = try GesModelHandle.of(handle)
            model.projections = handle.projections.filter { reached[$0.name] === $0 }.map(\.name)
            layout.handles.append(model)
        }
        layout.sources = set.sources.map { source in
            let scalars = source.name.unicodeScalars
            let start = scalars.lastIndex { $0 == "/" || $0 == "\\" }.map { scalars.index(after: $0) } ?? scalars.startIndex
            return GesSchemaSource(name: String(scalars[start...]), text: source.text)
        }
        layout.isBuiltin = set.isBuiltin
        var protocols: [String: GesSchema] = [:]
        for schema in reached.values { collectProtocols(schema, &protocols) }
        for name in protocols.keys.sorted(by: GesText.scalarLess) {
            let schema = protocols[name]!
            var protocolType = GesModelProtocol(name: schema.name, isAbstract: schema.isAbstract)
            var inherited: Set<String> = []
            for take in schema.takes where take.isUnchanged {
                protocolType.takes.append(take.schema.name)
                for field in take.schema.fields { inherited.insert(field.name) }
            }
            for info in schema.fields where !inherited.contains(info.name) {
                let field = try self.field(info.name, info.name, info.alternatives)
                field.optional = info.isOptional
                field.key = info.isKey
                if shared(field.value) { protocolType.fields.append(field) }
            }
            layout.protocols.append(protocolType)
        }
        renameLent(layout)
        try namedTypes(set, &layout)
        return layout
    }

    // Collects the named types the layout names, through the definitions of those it finds, so that every name of a value
    // resolves in the layout, also one that only a handle's id names.
    private static func namedTypes(_ set: GesSchemaSet, _ layout: inout GesModelLayout) throws {
        var pending: [String] = []
        for type in layout.types {
            for field in type.fields { names(field.value, &pending) }
        }
        for protocolType in layout.protocols {
            for field in protocolType.fields { names(field.value, &pending) }
        }
        for handle in layout.handles where !handle.named.isEmpty { pending.append(handle.named) }
        while let name = pending.popLast() {
            guard layout.namedTypes[name] == nil, let definition = set.namedType(name) else { continue }
            let field = try self.field(name, "", [definition])
            layout.namedTypes[name] = field
            names(field.value, &pending)
        }
    }

    private static func names(_ value: GesModelValue, _ names: inout [String]) {
        if !value.named.isEmpty { names.append(value.named) }
        if let element = value.element { self.names(element.value, &names) }
        for alternative in value.alternatives { self.names(alternative.value, &names) }
    }

    // A field that a schema lends with `with` takes one member name in its interface or protocol and in every type that takes
    // it: like a field named after its own type, it is renamed where it is named like the lending schema or one taking it.
    private static func renameLent(_ layout: GesModelLayout) {
        for protocolType in layout.protocols {
            var owners: Set<String> = [protocolType.name]
            var grew = true
            while grew {
                grew = false
                for other in layout.protocols where !owners.contains(other.name) && other.takes.contains(where: owners.contains) {
                    grew = owners.insert(other.name).inserted || grew
                }
                for type in layout.types where !owners.contains(type.name) && type.takes.contains(where: owners.contains) {
                    grew = owners.insert(type.name).inserted || grew
                }
            }
            for field in protocolType.fields where owners.contains(GesSchemaPlanner.pascal(field.name)) {
                field.renamed = true
                for type in layout.types where owners.contains(type.name) {
                    for taken in type.fields where taken.name == field.name { taken.renamed = true }
                }
            }
        }
    }

    private static func collectProtocols(_ schema: GesSchema, _ protocols: inout [String: GesSchema]) {
        for take in schema.takes where take.isUnchanged && protocols[take.schema.name] == nil {
            protocols[take.schema.name] = take.schema
            collectProtocols(take.schema, &protocols)
        }
    }

    /// Whether generated code names the field's type alike in every type: not a union, Flags or a closed Tag written in place.
    private static func shared(_ value: GesModelValue) -> Bool {
        switch value.kind {
        case .union:
            let present = value.alternatives.filter { $0.value.kind != .nothing }
            return present.count == 1 ? shared(present[0].value) : !value.union.isEmpty
        case .flags: return false
        case .tag: return value.tags.isEmpty || !value.tagSet.isEmpty
        case .list: return value.element.map { shared($0.value) } ?? true
        case .failure: return shared(value.alternatives[0].value)
        default: return true
        }
    }

    // The named unions that alternatives hold by name, also as a List element or Map value, each laid out once.
    private static func unions(_ alternatives: [GesSchemaType], _ unions: inout [String: GesModelField]) throws {
        // A union that leaves one alternative besides Nothing is a nullable value of it, with no type of its own.
        let present = alternatives.reduce(0) { $0 + ($1.kind == .nothing ? 0 : 1) }
        if present > 1 && !alternatives[0].union.isEmpty && unions[alternatives[0].union] == nil {
            let name = alternatives[0].union
            unions[name] = try field(name, name, alternatives)
        }
        for alternative in alternatives { try self.unions(alternative.element, &unions) }
    }

    // Schemas, messages and sets have separate namespaces, so each kind has its own key, which sorts as the generated name.
    private static func key(_ schema: GesSchema, _ messageSuffix: String) -> String {
        switch schema.kind {
        case .message: schema.name + messageSuffix + "\u{1}"
        case .messages: schema.name + "\u{2}"
        default: schema.name
        }
    }

    private static func reach(_ schema: GesSchema, _ reached: inout [String: GesSchema], _ handles: inout [String: GesHandleType], _ messageSuffix: String) {
        let key = key(schema, messageSuffix)
        if reached[key] != nil { return }
        reached[key] = schema
        for field in schema.fields {
            for type in field.alternatives { reach(type, &reached, &handles, messageSuffix) }
        }
        for member in schema.members { reach(member, &reached, &handles, messageSuffix) }
    }

    // Model types share one namespace: a message beside a schema or set of its generated name has no second type name.
    private static func checkNames(_ reached: [String: GesSchema], _ messageSuffix: String) throws {
        var names: [String: GesSchema] = [:]
        for key in reached.keys.sorted(by: GesText.scalarLess) {
            let schema = reached[key]!
            let name = GesSchemaLayoutBuilder.typeName(schema, messageSuffix)
            guard let known = names[name] else {
                names[name] = schema
                continue
            }
            let message = known.kind == .message || schema.kind == .message
            throw GesGeneratorError(
                GesGeneratorError.nameCollision,
                "The model types of \(describe(known)) and \(describe(schema)) are both named '\(name)'; "
                    + (message
                        ? "give the message types a suffix with --message-suffix, or put the roots that reach them into different model groups, generated into different namespaces."
                        : "put the roots that reach them into different model groups, generated into different namespaces.")
            )
        }
    }

    // The models that wire code generated with `--models` converts to. Each model group is generated with `--model` like any
    // other, and those groups whose roots reach a wire type lie in the models' namespace: their types, laid out as the group's
    // generation lays them out, may not share a name there. A group that reaches no wire type is not part of that namespace,
    // so its types count for nothing, even where they share a name with a model the wire code converts to.
    static func converted(_ set: GesSchemaSet, wire: GesSchemaLayout, messageSuffix: String) throws -> GesModelLayout? {
        let wanted = Set(wire.types.map(\.lookup))
        var groups: [String] = []
        for schema in set.schemas {
            if let group = schema.modelGroup, !groups.contains(group) { groups.append(group) }
        }
        var types: [String: GesModelType] = [:]
        var protocols: [String: GesModelProtocol] = [:]
        var handles: [String: GesModelHandle] = [:]
        var owners: [String: String] = [:]
        var unions: [String: GesModelField] = [:]
        for group in groups {
            let roots = GesSchemaGenerator.modelRoots(set, group: group)
            var seen: [ObjectIdentifier: GesSchema] = [:]
            for root in roots { collect(try set.schema(root), &seen) }
            guard seen.values.contains(where: { wanted.contains(set.rootName(of: $0)) }) else { continue }
            let layout = try build(set, roots: roots, messageSuffix: messageSuffix)
            for type in layout.types {
                if let known = types[type.name] {
                    // One schema in several groups is one model type; two schemas of one name are two.
                    if known.lookup == type.lookup { continue }
                    throw GesGeneratorError(
                        GesGeneratorError.nameCollision,
                        "The wire code converts to the models of the groups '\(owners[known.name]!)' and '\(group)', whose model types of \(describe(try set.schema(known.lookup))) and \(describe(try set.schema(type.lookup))) are both named '\(type.name)' in the models' namespace; generate the wire roots that reach each group separately, each with the namespace of that group's models in --models"
                            + (known.kind == .message || type.kind == .message ? ", or give the message types a suffix with --message-suffix." : ".")
                    )
                }
                types[type.name] = type
                owners[type.name] = group
            }
            for protocolType in layout.protocols where protocols[protocolType.name] == nil { protocols[protocolType.name] = protocolType }
            for handle in layout.handles where handles[handle.name] == nil { handles[handle.name] = handle }
            for (name, union) in layout.unions where unions[name] == nil { unions[name] = union }
        }
        if types.isEmpty { return nil }
        var converted = GesModelLayout(roots: [], types: types.keys.sorted(by: GesText.scalarLess).map { types[$0]! })
        converted.messageSuffix = messageSuffix
        converted.protocols = protocols.keys.sorted(by: GesText.scalarLess).map { protocols[$0]! }
        converted.handles = handles.keys.sorted(by: GesText.scalarLess).map { handles[$0]! }
        converted.unions = unions
        return converted
    }

    // Marks what other model generations of the module declare for this one (`--use-models`): the schemas, protocols, handle
    // types and named tag sets that a used generation's layout holds exactly alike, apart from this generation's roots, as long
    // as everything they name is shared too. A part comes from the first generation that holds it. Messages and sets stay with
    // their generation.
    static func share(_ layout: inout GesModelLayout, _ others: [GesModelLayout]) {
        for (group, other) in others.enumerated() {
            var types: [String: GesModelType] = [:]
            for type in other.types where type.kind == .schema { types[type.name] = type }
            for index in layout.types.indices where !layout.types[index].shared {
                let type = layout.types[index]
                if type.kind == .schema && !layout.roots.contains(type.declared)
                    && types[type.name].map({ $0.lookup == type.lookup && GesModelLayoutJson.signature($0) == GesModelLayoutJson.signature(type) }) == true
                {
                    layout.types[index].shared = true
                    layout.types[index].group = group
                }
            }
            for index in layout.protocols.indices where !layout.protocols[index].shared {
                let protocolType = layout.protocols[index]
                if other.protocols.first(where: { $0.name == protocolType.name }).map({ GesModelLayoutJson.signature($0) == GesModelLayoutJson.signature(protocolType) }) == true {
                    layout.protocols[index].shared = true
                    layout.protocols[index].group = group
                }
            }
            for index in layout.handles.indices where !layout.handles[index].shared {
                let handle = layout.handles[index]
                if other.handles.first(where: { $0.name == handle.name }).map({ GesModelLayoutJson.signature($0) == GesModelLayoutJson.signature(handle) }) == true {
                    layout.handles[index].shared = true
                    layout.handles[index].group = group
                }
            }
            let otherSets = GesModelPlanner.tagSets(other)
            for (name, tags) in GesModelPlanner.tagSets(layout) where !layout.sharedTagSets.contains(name) && otherSets.contains(where: { $0.name == name && $0.tags == tags }) {
                layout.sharedTagSets.insert(name)
                layout.tagSetGroups[name] = group
            }
            for (name, union) in layout.unions where !layout.sharedUnions.contains(name) {
                if let held = other.unions[name], GesModelLayoutJson.signature(held) == GesModelLayoutJson.signature(union) {
                    layout.sharedUnions.insert(name)
                    layout.unionGroups[name] = group
                }
            }
        }

        // What a shared declaration names must be shared too, so that it is the type the other generation's declaration names.
        var changed = true
        while changed {
            changed = false
            for index in layout.types.indices where layout.types[index].shared {
                let type = layout.types[index]
                let shared =
                    type.fields.allSatisfy { isShared(layout, $0.value) }
                    && type.takes.allSatisfy { name in layout.protocols.first { $0.name == name }?.shared != false }
                    && layout.protocols.first { $0.name == type.name }?.shared != false
                    && type.conversions.allSatisfy { layout.type($0.source).shared }
                if shared { continue }
                layout.types[index].shared = false
                changed = true
            }
            for index in layout.protocols.indices where layout.protocols[index].shared {
                let protocolType = layout.protocols[index]
                let shared =
                    protocolType.fields.allSatisfy { isShared(layout, $0.value) }
                    && protocolType.takes.allSatisfy { name in layout.protocols.first { $0.name == name }?.shared != false }
                if shared { continue }
                layout.protocols[index].shared = false
                changed = true
            }
            for index in layout.handles.indices where layout.handles[index].shared {
                guard let root = layout.handles[index].root, layout.handles.first(where: { $0.name == root })?.shared == false else { continue }
                layout.handles[index].shared = false
                changed = true
            }
            for (name, union) in layout.unions {
                if !layout.sharedUnions.contains(name) || union.value.alternatives.allSatisfy({ isShared(layout, $0.value) }) { continue }
                layout.sharedUnions.remove(name)
                changed = true
            }
        }
    }

    private static func isShared(_ layout: GesModelLayout, _ value: GesModelValue) -> Bool {
        switch value.kind {
        case .schema: layout.type(value.schema).shared
        case .handle: layout.handles.first { $0.name == value.handle }?.shared != false
        case .handleMap: layout.handles.first { $0.name == value.handle }?.shared != false && isShared(layout, value.element!.value)
        case .tag: value.tagSet.isEmpty || layout.sharedTagSets.contains(value.tagSet)
        case .list: isShared(layout, value.element!.value)
        case .failure: value.alternatives.allSatisfy { isShared(layout, $0.value) }
        case .union: (value.union.isEmpty || layout.sharedUnions.contains(value.union)) && value.alternatives.allSatisfy { isShared(layout, $0.value) }
        default: true
        }
    }

    // Writes where a reference names a shared declaration: `spaces` are the used generations' namespaces as the emitter
    // prefixes a type name with them.
    static func qualify(_ layout: inout GesModelLayout, _ spaces: [String]) {
        for index in layout.types.indices {
            if layout.types[index].shared { layout.types[index].space = spaces[layout.types[index].group] }
            for field in layout.types[index].fields { qualify(layout, field.value, spaces) }
        }
        for index in layout.protocols.indices {
            if layout.protocols[index].shared { layout.protocols[index].space = spaces[layout.protocols[index].group] }
            for field in layout.protocols[index].fields { qualify(layout, field.value, spaces) }
        }
        for index in layout.handles.indices where layout.handles[index].shared { layout.handles[index].space = spaces[layout.handles[index].group] }
    }

    private static func qualify(_ layout: GesModelLayout, _ value: GesModelValue, _ spaces: [String]) {
        var group: Int?
        switch value.kind {
        case .schema:
            let type = layout.type(value.schema)
            if type.shared { group = type.group }
        case .handle, .handleMap:
            if let handle = layout.handles.first(where: { $0.name == value.handle }), handle.shared { group = handle.group }
        case .tag:
            if layout.sharedTagSets.contains(value.tagSet) { group = layout.tagSetGroups[value.tagSet] }
        case .union:
            if layout.sharedUnions.contains(value.union) { group = layout.unionGroups[value.union] }
        default:
            break
        }
        if let group { value.space = spaces[group] }
        if let element = value.element { qualify(layout, element.value, spaces) }
        for alternative in value.alternatives { qualify(layout, alternative.value, spaces) }
    }

    // Every schema that a model of the schema names, as reach finds them, without the check of their names.
    private static func collect(_ schema: GesSchema, _ seen: inout [ObjectIdentifier: GesSchema]) {
        if seen.updateValue(schema, forKey: ObjectIdentifier(schema)) != nil { return }
        for field in schema.fields {
            for type in field.alternatives { collect(type, &seen) }
        }
        for member in schema.members { collect(member, &seen) }
    }

    private static func collect(_ type: GesSchemaType, _ seen: inout [ObjectIdentifier: GesSchema]) {
        if let schema = type.schema { collect(schema, &seen) }
        for element in type.element { collect(element, &seen) }
    }

    private static func describe(_ schema: GesSchema) -> String {
        switch schema.kind {
        case .message: "the message " + schema.name
        case .messages: "the message set " + schema.name
        default: "the schema :" + schema.name
        }
    }

    private static func reach(_ type: GesSchemaType, _ reached: inout [String: GesSchema], _ handles: inout [String: GesHandleType], _ messageSuffix: String) {
        if let schema = type.schema { reach(schema, &reached, &handles, messageSuffix) }
        if let handle = type.handleType { reach(handle, &handles) }
        for element in type.element { reach(element, &reached, &handles, messageSuffix) }
    }

    // A handle type brings its `<Name>Handle` and the root handle type of a type with a part, whose `<Name>Handle` it holds. It never brings
    // its state schema: the generated handle names the state in documentation only, so the state is a model type only where
    // a root reaches it otherwise, as in the wire layout.
    private static func reach(_ handle: GesHandleType, _ handles: inout [String: GesHandleType]) {
        if handles[handle.name] != nil { return }
        handles[handle.name] = handle
        if let root = handle.root { reach(root, &handles) }
    }

    private static func field(_ name: String, _ path: String, _ alternatives: [GesSchemaType]) throws -> GesModelField {
        let field = GesModelField()
        field.name = name
        field.path = path
        if alternatives.count == 1 {
            field.value = try value(alternatives[0], path)
            field.value.named = alternatives[0].named
            return field
        }
        field.value.kind = .union
        field.value.union = alternatives[0].union
        let byUnit = alternatives.count(where: { $0.kind == .quantity }) > 1
        for alternative in alternatives {
            let type = GesSchemaType.alternativeTypeName(
                alternative.kind,
                alternative.kind == .handle ? alternative.handleType!.name : alternative.schema?.name ?? "",
                alternative.unit,
                byUnit: byUnit
            )
            let given = GesSchemaType.alternativeLabel(alternative.label, alternative.kind, alternative.unit, byUnit: byUnit)
            let item = GesModelField()
            item.name = given.isEmpty ? String(type.drop { $0 == "@" }) : given
            item.path = path + ":" + type
            item.value = try value(alternative, item.path)
            item.value.named = alternative.named
            field.value.alternatives.append(item)
        }
        return field
    }

    private static func value(_ type: GesSchemaType, _ path: String) throws -> GesModelValue {
        let value = GesModelValue()
        switch type.kind {
        case .boolean:
            value.kind = .boolean
        case .number, .percentage, .quantity:
            value.kind = .number
            value.type = type.kind.rawValue
            value.unit = GesSchemaLayoutBuilder.unitName(type.kind, type.unit)
            value.integer = type.isInteger
            value.wrapping = type.isWrapping
            value.lower = bound(type.lower)
            value.upper = bound(type.upper)
            value.step = bound(type.step)
        case .tag:
            value.kind = .tag
            value.tags = type.tags
            value.tagSet = type.tagSet
            value.max = type.max
            value.constraint = constraint(type)
        case .flags:
            value.kind = .flags
            value.tags = type.tags
        case .text:
            value.kind = .text
            value.max = type.max
            value.untrimmed = type.isUntrimmed
            value.constraint = constraint(type)
        case .type:
            value.kind = .typeValue
            value.constraint =
                if let bound = type.handleType {
                    " of @" + bound.name
                } else if let schema = type.schema {
                    " of :" + schema.name
                } else if !type.boundType.isEmpty {
                    " of :" + type.boundType
                } else {
                    type.bound == .handle ? " handle" : type.bound == .schema ? " schema" : type.bound == .named ? " named" : ""
                }
        case .handler:
            value.kind = .handler
            value.constraint = constraint(type)
        case .handlerSet:
            value.kind = .handlerSet
        case .dependent:
            value.kind = .dependent
            value.constraint = (type.anchorKind == .typeAt ? "type at " : "value of ") + type.anchor
        case .bytes:
            value.kind = .bytes
            value.max = type.max
        case .list where !type.element.isEmpty:
            value.kind = .list
            value.max = type.max
            value.fixed = type.isExact
            value.depth = type.depth
            value.element = try field("[]", path + "[]", type.element)
            value.constraint = constraint(type)
        case .list:
            value.kind = .values
        case .map where type.handleType != nil:
            value.kind = .handleMap
            value.handle = type.handleType!.name
            value.max = type.max
            value.element = try field("[]", path + "[].value", type.element)
        case .map:
            value.kind = .map
        case .handle:
            value.kind = .handle
            value.handle = type.handleType!.name
            value.versioned = type.isVersioned
        case .dice:
            value.kind = .dice
            value.max = type.max
            value.lower = bound(type.lower)
            value.upper = bound(type.upper)
        case .point, .vector, .box, .poly, .disc:
            value.kind = type.kind == .point ? .point : type.kind == .vector ? .vector : type.kind == .box ? .box : type.kind == .disc ? .disc : .poly
            value.unit = GesSchemaLayoutBuilder.unitName(type.kind, type.unit)
            value.max = type.max
            value.axes = type.axes.map(\.name)
        case .reference:
            value.kind = .schema
            value.schema = type.schema!.name
            value.packed = type.schema!.packedWidth > 0
            value.open = type.schema!.isOpen
        case .nothing:
            value.kind = .nothing
        case .failure:
            value.kind = .failure
            let tag = GesModelField()
            tag.name = "tag"
            tag.path = path + ".tag"
            tag.value.kind = .tag
            tag.value.tags = type.tags
            value.alternatives.append(tag)
            if let schema = type.schema {
                let details = GesModelField()
                details.name = "details"
                details.path = path + ".details"
                details.optional = true
                details.value.kind = .schema
                details.value.schema = schema.name
                details.value.packed = schema.packedWidth > 0
                details.value.open = schema.isOpen
                value.alternatives.append(details)
            }
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration:
            value.kind = .temporal
            value.temporal = type.kind
            value.temporalLower = type.lower.map(temporalCount)
            value.temporalUpper = type.upper.map(temporalCount)
            value.durationForm = type.durationForm
        default:
            throw GesGeneratorError(GesGeneratorError.unsupported, "A \(type.kind.rawValue) at '\(path)' has no model type.")
        }
        return value
    }

    // The anchor of a Text, Tag, Handler or List as a reader writes it after the type.
    private static func constraint(_ type: GesSchemaType) -> String {
        switch type.anchorKind {
        case .path:
            path(type)
        case .name: " name in " + type.anchor + type.conditionClause
        case .argument: " argument of " + type.anchor
        case .handler: " in " + type.anchor
        case .covering: " covering " + type.anchor + type.conditionClause
        default: ""
        }
    }

    // `path in f [with roots r, s] [relative [to g | to enclosing g]]`, built in typed steps for the type checker.
    private static func path(_ type: GesSchemaType) -> String {
        var text: String = " path in " + type.anchor
        if !type.roots.isEmpty { text += " with roots " + type.roots.joined(separator: ", ") }
        if type.isRelative { text += " relative" }
        if !type.relativeTo.isEmpty { text += " to " + type.relativeTo }
        if !type.relativeToEnclosing.isEmpty { text += " to enclosing " + type.relativeToEnclosing }
        text += type.enclosingTagClause
        return text
    }

    private static func bound(_ bound: GesSchemaBound?) -> String? {
        guard let bound else { return nil }
        return bound.isParameter ? bound.parameter : "\(bound.significand)e\(bound.exponent)"
    }
}

// The canonical JSON form of a model layout, in the manner of the generation layout.
enum GesModelLayoutJson {
    static func write(_ layout: GesModelLayout) -> String {
        var json = GesSchemaLayoutJson.Writer()
        json.beginObject()
        json.number("model", Int64(GesModelLayout.version))
        json.strings("roots", layout.roots)
        json.beginArray("types")
        // Only a generation with a model set tells its kinds of types apart, so that other layouts stay unchanged.
        let kinds = layout.types.contains { $0.kind == .messages }
        for type in layout.types { self.type(&json, type, kinds: kinds) }
        json.endArray()
        if !layout.protocols.isEmpty {
            json.beginArray("protocols")
            for protocolType in layout.protocols { self.protocolType(&json, protocolType) }
            json.endArray()
        }
        // Only a model that reaches handle types names them, so that other layouts stay unchanged.
        if !layout.handles.isEmpty {
            json.beginArray("handles")
            for handle in layout.handles { self.handle(&json, handle) }
            json.endArray()
        }
        // Likewise only a model that names a named type of one alternative lists it.
        if !layout.namedTypes.isEmpty {
            json.beginArray("namedTypes")
            for name in layout.namedTypes.keys.sorted(by: GesText.scalarLess) {
                let named = layout.namedTypes[name]!
                json.beginObject()
                json.string("name", named.name)
                json.key("type")
                value(&json, named.value)
                json.endObject()
            }
            json.endArray()
        }
        json.endObject()
        return json.text + "\n"
    }

    // A type as the layout lists it; `kinds` tells schemas, messages and sets apart.
    private static func type(_ json: inout GesSchemaLayoutJson.Writer, _ type: GesModelType, kinds: Bool) {
        json.beginObject()
        json.string("name", type.declared)
        if kinds { json.string("kind", type.kind == .message ? "message" : type.kind == .messages ? "messages" : "schema") }
        json.string("hash", GesSchemaLayoutJson.hex(type.hash))
        if let packed = type.packed?.type(type.name) {
            json.number("packedWidth", Int64(packed.packedWidth))
            json.number("packedBits", Int64(packed.packedBits))
        }
        // Only an open schema says so, so that other layouts stay unchanged.
        if type.open { json.boolean("open", true) }
        if type.kind != .messages || !type.fields.isEmpty {
            json.beginArray("fields")
            for field in type.fields { self.field(&json, field, member: true) }
            json.endArray()
        }
        if type.kind == .message { json.strings("tags", type.tags) }
        if type.kind == .messages { json.strings("members", type.members) }
        GesSchemaLayoutJson.constants(&json, type.constants)
        GesSchemaLayoutJson.computed(&json, type.computed)
        GesSchemaLayoutJson.matches(&json, type.matches)
        if !type.takes.isEmpty { json.strings("takes", type.takes) }
        if !type.conversions.isEmpty {
            json.beginArray("conversions")
            for conversion in type.conversions {
                json.beginObject()
                json.string("source", conversion.source)
                json.strings("paths", conversion.paths.map { $0.joined(separator: ".") })
                json.endObject()
            }
            json.endArray()
        }
        json.endObject()
    }

    private static func protocolType(_ json: inout GesSchemaLayoutJson.Writer, _ protocolType: GesModelProtocol) {
        json.beginObject()
        json.string("name", protocolType.name)
        json.boolean("abstract", protocolType.isAbstract)
        json.strings("takes", protocolType.takes)
        json.beginArray("fields")
        for field in protocolType.fields { self.field(&json, field, member: true) }
        json.endArray()
        json.endObject()
    }

    private static func handle(_ json: inout GesSchemaLayoutJson.Writer, _ handle: GesModelHandle) {
        json.beginObject()
        json.string("name", handle.name)
        json.string("hash", GesSchemaLayoutJson.hex(handle.hash))
        if !handle.state.isEmpty { json.string("state", handle.state) }
        json.string("version", GesLayoutHandle.versionName(handle.version))
        if (handle.root ?? handle.partlessRoot) != nil { json.string("form", handle.keyed ? "keyed" : "attached") }
        if let root = handle.root {
            json.string("root", root)
            json.key("part")
            key(&json, handle.part!, named: handle.named)
        } else {
            if let partless = handle.partlessRoot { json.string("root", partless) }
            json.key("id")
            key(&json, handle.id!, named: handle.named)
        }
        if !handle.projections.isEmpty { json.strings("projections", handle.projections) }
        json.endObject()
    }

    // What decides how a schema's model type is generated: its layout entry and the fields renamed after a lending schema.
    static func signature(_ type: GesModelType) -> String {
        var json = GesSchemaLayoutJson.Writer()
        self.type(&json, type, kinds: true)
        return json.text + type.fields.map { $0.renamed ? "1" : "0" }.joined()
    }

    static func signature(_ protocolType: GesModelProtocol) -> String {
        var json = GesSchemaLayoutJson.Writer()
        self.protocolType(&json, protocolType)
        return json.text + protocolType.fields.map { $0.renamed ? "1" : "0" }.joined()
    }

    static func signature(_ union: GesModelField) -> String {
        var json = GesSchemaLayoutJson.Writer()
        field(&json, union, member: false)
        return json.text
    }

    static func signature(_ handle: GesModelHandle) -> String {
        var json = GesSchemaLayoutJson.Writer()
        self.handle(&json, handle)
        return json.text
    }

    // An id or part, with `named` after `kind` like a field's type when it is written as a named type.
    private static func key(_ json: inout GesSchemaLayoutJson.Writer, _ key: GesHandleKey, named: String) {
        json.beginValueObject()
        if key.isText {
            json.string("kind", "text")
            if !named.isEmpty { json.string("named", named) }
            json.number("max", key.maxLength)
        } else {
            json.string("kind", "integer")
            if !named.isEmpty { json.string("named", named) }
            json.number("lower", key.minimum)
            json.number("upper", key.maximum)
        }
        json.endObject()
    }

    private static func field(_ json: inout GesSchemaLayoutJson.Writer, _ field: GesModelField, member: Bool, value: Bool = false) {
        if value { json.beginValueObject() } else { json.beginObject() }
        json.string("name", field.name)
        json.string("path", field.path)
        if member {
            json.boolean("optional", field.optional)
            json.boolean("key", field.key)
            if field.unlabeled { json.boolean("unlabeled", true) }
            field.defaultValue?.write(&json)
        }
        json.key("type")
        self.value(&json, field.value)
        json.endObject()
    }

    private static func value(_ json: inout GesSchemaLayoutJson.Writer, _ value: GesModelValue) {
        json.beginValueObject()
        json.string("kind", value.kind == .temporal ? GesSchemaLayoutJson.temporalName(value.temporal) : kind(value.kind))
        if !value.named.isEmpty { json.string("named", value.named) }
        switch value.kind {
        case .temporal:
            if value.temporal == .duration { json.string("form", GesSchemaLayoutJson.durationFormName(value.durationForm)) }
            optional(&json, "lower", value.temporalLower)
            optional(&json, "upper", value.temporalUpper)
        case .number:
            json.string("type", value.type)
            json.string("unit", value.unit)
            json.boolean("integer", value.integer)
            json.boolean("wrapping", value.wrapping)
            optional(&json, "lower", value.lower)
            optional(&json, "upper", value.upper)
            optional(&json, "step", value.step)
        case .tag:
            json.strings("tags", value.tags)
            if !value.tagSet.isEmpty { json.string("tagSet", value.tagSet) }
            optional(&json, "max", value.max)
        case .flags:
            json.strings("tags", value.tags)
        case .text, .bytes:
            optional(&json, "max", value.max)
            if value.untrimmed { json.boolean("untrimmed", true) }
        case .list:
            optional(&json, "max", value.max)
            if value.fixed { json.boolean("fixed", true) }
            if value.depth > 0 { json.number("depth", Int64(value.depth)) }
            json.key("element")
            field(&json, value.element!, member: false, value: true)
        case .dice:
            optional(&json, "max", value.max)
            optional(&json, "lower", value.lower)
            optional(&json, "upper", value.upper)
        case .point, .vector, .box, .disc:
            json.string("unit", value.unit)
            json.strings("axes", value.axes)
        case .poly:
            json.string("unit", value.unit)
            json.strings("axes", value.axes)
            optional(&json, "max", value.max)
        case .schema:
            json.string("name", value.schema)
        case .union:
            if !value.union.isEmpty { json.string("union", value.union) }
            json.beginArray("alternatives")
            for alternative in value.alternatives { field(&json, alternative, member: false) }
            json.endArray()
        case .failure:
            json.beginArray("fields")
            for part in value.alternatives { field(&json, part, member: true) }
            json.endArray()
        case .handle:
            json.string("name", value.handle)
            json.boolean("versioned", value.versioned)
        case .handleMap:
            json.string("key", value.handle)
            optional(&json, "max", value.max)
            json.key("value")
            field(&json, value.element!, member: false, value: true)
        case .boolean, .nothing, .map, .values, .typeValue, .handler, .handlerSet, .dependent:
            break
        }
        json.endObject()
    }

    private static func optional(_ json: inout GesSchemaLayoutJson.Writer, _ key: String, _ value: String?) {
        if let value { json.string(key, value) } else { json.null(key) }
    }

    private static func optional(_ json: inout GesSchemaLayoutJson.Writer, _ key: String, _ value: Int64?) {
        if let value { json.number(key, value) } else { json.null(key) }
    }

    static func kind(_ kind: GesModelKind) -> String {
        switch kind {
        case .boolean: "boolean"
        case .number: "number"
        case .tag: "tag"
        case .flags: "flags"
        case .text: "text"
        case .bytes: "bytes"
        case .list: "list"
        case .dice: "dice"
        case .point: "point"
        case .vector: "vector"
        case .box: "box"
        case .poly: "poly"
        case .disc: "disc"
        case .schema: "schema"
        case .union: "union"
        case .map: "map"
        case .values: "values"
        case .handle: "handle"
        case .handleMap: "handleMap"
        case .typeValue: "type"
        case .handler: "handler"
        case .handlerSet: "handlerSet"
        case .dependent: "dependent"
        case .nothing: "nothing"
        case .temporal: "temporal"
        case .failure: "failure"
        }
    }
}

// The count a date and time bound holds; a decimal keeps trailing zeros in its exponent.
private func temporalCount(_ bound: GesSchemaBound) -> Int64 {
    var result = bound.significand
    for _ in 0..<max(bound.exponent, 0) { result *= 10 }
    return result
}
