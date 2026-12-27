// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// What both model emitters generate: per field its value in language-neutral terms with the names of the nested types it
// declares. A union with a :Nothing alternative becomes a nullable value without it, and a union that then holds one
// alternative becomes that alternative, so that absence reads as null or nil like an optional field.
struct GesModelPlanField {
    let field: GesModelField
    let base: String
    let value: GesModelPlanValue

    // Whether the field is the Boolean of a message's tag, which its message carries as the tag rather than an argument.
    var tag = false
}

final class GesModelPlanValue {
    var kind = GesModelKind.boolean
    var model = GesModelValue()
    // The value may be absent: an optional field or a union with a :Nothing alternative.
    var nullable = false
    // The nested type of a closed Tag (its enum), of Flags or of a union; empty for other kinds.
    var nested = ""
    // The named tag set of a closed Tag, whose enum is declared once beside the records, or empty.
    var tagSet = ""
    // The named union of a union, whose type is declared once beside the records, or empty.
    var union = ""
    // Whether the value is a named union or part of one: the union's type is declared beside the records, in the namespace
    // space of another generation that declares it or this one's (nil), and the nested types of its alternatives within it,
    // which holder then names with a dot.
    var inUnion = false
    var space: String?
    var holder = ""
    // The label of a union alternative, its case or subclass.
    var label = ""
    var element: GesModelPlanValue?

    // The key of a Map with handle keys: a handle without its version.
    var key: GesModelPlanValue?
    var alternatives: [GesModelPlanValue] = []

    // The owner of a nested type of a record that another generation declares, as a reference prefix that ends with the
    // owner's name and a dot, such as `Model.Unit.`; nil for a record of this generation.
    var ownerSpace: String?

    var closedTag: Bool { kind == .tag && !model.tags.isEmpty }

    // Whether the nested type is declared once beside the records, for a named tag set or as part of a named union, rather
    // than in its record.
    var beside: Bool { !tagSet.isEmpty || inUnion }

    // Whether a failure has details, and whether the value itself may be a failure, which a plain nothing never is.
    var hasDetails: Bool { kind == .failure && alternatives.count > 1 }
    var takesFailure: Bool { kind == .failure || (kind == .union && alternatives.contains { $0.kind == .failure }) }

    // Whether the value holds a schema record, also as a List or Map element or a union alternative: its stored value
    // (toStoredValue) then differs in how it gives that record.
    var holdsSchema: Bool { kind == .schema || element?.holdsSchema == true || alternatives.contains { $0.holdsSchema } }
}

enum GesModelPlanner {
    // What the emitted code calls for documents: the callee that reads one, the schema set that prints one, and the helper that
    // checks a schema set given to the readers of models that reach an open schema.
    typealias Documents = (read: String, set: String, given: String)

    // Whether an integer may lie beyond Int32: a bound is missing, names a parameter or lies outside Int32. Generated Swift
    // holds such an integer in an Int64 and every other one in an Int (specs/Schemas.md#integer-types).
    static func wideInteger(_ value: GesModelPlanValue) -> Bool {
        guard let lower = literalBound(value.model.lower), let upper = literalBound(value.model.upper) else { return true }
        return !(lower >= Double(Int32.min) && upper <= Double(Int32.max))
    }

    // Whether a let's integer value lies beyond Int32, by the same rule.
    static func wideInteger(_ value: String) -> Bool { Int32(value) == nil }

    // A bound that is a canonical decimal, not a parameter's name.
    static func literalBound(_ bound: String?) -> Double? {
        guard let bound, let first = bound.unicodeScalars.first, first == "-" || ("0"..."9").contains(first) else { return nil }
        return Double(bound)
    }

    // The named tag sets the types use, in order of first use, with their members.
    static func tagSets(_ layout: GesModelLayout) -> [(name: String, tags: [String])] {
        var sets: [(name: String, tags: [String])] = []
        var seen: Set<String> = []

        func visit(_ value: GesModelPlanValue) {
            if !value.tagSet.isEmpty && seen.insert(value.tagSet).inserted { sets.append((value.tagSet, value.model.tags)) }
            if let element = value.element { visit(element) }
            for alternative in value.alternatives { visit(alternative) }
        }

        for type in layout.types {
            for field in fields(type) { visit(field.value) }
        }
        return sets
    }

    // The named unions the types use, in order of first use, each as the value of its first use.
    static func unions(_ layout: GesModelLayout) -> [GesModelPlanValue] {
        var unions: [GesModelPlanValue] = []
        var seen: Set<String> = []

        func visit(_ value: GesModelPlanValue) {
            if !value.union.isEmpty && seen.insert(value.union).inserted { unions.append(value) }
            if let element = value.element { visit(element) }
            for alternative in value.alternatives { visit(alternative) }
        }

        for type in layout.types {
            for field in fields(type) { visit(field.value) }
        }
        return unions
    }

    // The nested types that the alternatives of a named union declare within its type, but no named tag set or other named
    // union, each with the alternative that declares it.
    static func unionTypes(_ union: GesModelPlanValue) -> [(name: String, origin: String)] {
        var names: [(name: String, origin: String)] = []

        func visit(_ value: GesModelPlanValue, _ alternative: String) {
            if !value.union.isEmpty { return }
            if !value.nested.isEmpty && value.tagSet.isEmpty { names.append((value.nested, GesSchemaPlanner.nestedTypeOrigin + "of the alternative " + alternative)) }
            if let element = value.element { visit(element, alternative) }
            for inner in value.alternatives { visit(inner, alternative) }
        }

        for alternative in union.alternatives { visit(alternative, alternative.label) }
        return names
    }

    // The name of the conversion functions of a closed Tag, Flags or union: per owner, or once for a named tag set and for a
    // named union and the types within it.
    static func conversionName(_ owner: String, _ value: GesModelPlanValue) -> String {
        if !value.tagSet.isEmpty { return value.tagSet }
        return value.inUnion ? String(value.holder.filter { $0 != "." }) + value.nested : owner + value.nested
    }

    // The closed Tags of the types, once per enum by their conversion name, each with the type that holds it: generated values
    // take their tags from one table of checked values per enum instead of checking a name per conversion.
    static func closedTags(_ layout: GesModelLayout) -> [(owner: String, value: GesModelPlanValue)] {
        var tags: [(owner: String, value: GesModelPlanValue)] = []
        var seen = Set<String>()

        func visit(_ owner: String, _ value: GesModelPlanValue) {
            if value.closedTag && seen.insert(conversionName(owner, value)).inserted { tags.append((owner, value)) }
            if let element = value.element { visit(owner, element) }
            for alternative in value.alternatives { visit(owner, alternative) }
        }

        for type in layout.types {
            for field in fields(type) { visit(type.name, field.value) }
        }
        return tags
    }

    // The schemas whose records the generated values give as lazy Records (specs/Schemas.md#lazy-model-values): every record
    // schema that this generation declares, whose toGesValue gives one, and each schema of another generation that an argument or
    // parameter holds directly and that has no computed fields, which this generation could not evaluate.
    static func lazyRecords(_ layout: GesModelLayout) -> Set<String> {
        var lazy = Set<String>()
        for type in layout.types {
            if type.kind == .schema {
                if !type.shared { lazy.insert(type.name) }
                continue
            }
            for field in fields(type) where !field.tag && field.value.kind == .schema {
                let record = layout.type(field.value.model.schema)
                if record.kind == .schema && record.shared && record.computed.isEmpty { lazy.insert(record.name) }
            }
        }
        return lazy
    }

    // How a lazy Record's source gives a field: a Boolean, Number or closed Tag converts on each read from the snapshot's
    // native value (scalar); every other value converts once with the snapshot and is held, as a plain value, a handle, or a
    // value that may hold others (nested).
    enum SourceField {
        case scalar, plain, handle, nested
    }

    static func sourceKind(_ value: GesModelPlanValue) -> SourceField {
        switch value.kind {
        case .boolean, .number: .scalar
        case .tag where value.closedTag: .scalar
        case .tag, .text, .bytes, .dice, .point, .vector, .temporal: .plain
        case .handle: .handle
        default: .nested
        }
    }

    // The runtime's field kind of a source field.
    static func sourceKindName(_ value: GesModelPlanValue) -> String {
        switch sourceKind(value) {
        case .handle: "Handle"
        case .nested: "Nested"
        default: "Plain"
        }
    }

    // The runtime's field kind of a computed field that a lazy Record's source evaluates and holds with its snapshot: a Box,
    // Disc or Poly may hold others, every other result is plain.
    static func computedKindName(_ field: GesSchemaComputedFieldInfo) -> String {
        switch field.kind {
        case .box, .disc, .poly: "Nested"
        default: "Plain"
        }
    }

    static func fields(_ type: GesModelType) -> [GesModelPlanField] {
        var fields = type.fields.map { field in
            let pascal = GesSchemaPlanner.pascal(field.name)
            let member = pascal == type.name || field.renamed ? pascal + "Value" : pascal
            let value = self.value(field.value, member, "", type.space.map { $0 + type.name + "." })
            if field.optional { value.nullable = true }
            return GesModelPlanField(field: field, base: member, value: value)
        }
        // A message holds a Boolean per tag after its arguments, false unless given.
        for tag in type.tags {
            let field = GesModelField()
            field.name = tag
            field.path = "#" + tag
            field.defaultValue = GesLayoutDefault(kind: .boolean)
            field.value.kind = .boolean
            let value = GesModelPlanValue()
            value.kind = .boolean
            value.model = field.value
            fields.append(GesModelPlanField(field: field, base: GesSchemaPlanner.pascal(tag), value: value, tag: true))
        }
        return fields
    }

    // The member of an open schema's model that keeps the fields other sources add, in the form of a free Map that is empty by
    // default (specs/Schemas.md#added-fields); the last of the model's members and initializer parameters.
    static let addedName = "addedFields"

    private static func added() -> GesModelPlanField {
        let model = GesModelValue()
        model.kind = .map
        let field = GesModelField()
        field.name = addedName
        field.path = addedName
        field.defaultValue = GesLayoutDefault(kind: .empty)
        field.value = model
        let value = GesModelPlanValue()
        value.kind = .map
        value.model = model
        return GesModelPlanField(field: field, base: "AddedFields", value: value)
    }

    // The members that hold a model's data: its fields and, of an open schema, the added ones.
    static func members(_ type: GesModelType, _ fields: [GesModelPlanField]) -> [GesModelPlanField] { type.open ? fields + [added()] : fields }

    // Whether a type is an open schema or holds one at any depth, so that a schema set given to its readers can matter.
    static func reachesOpen(_ layout: GesModelLayout, _ name: String) -> Bool {
        var seen: Set<String> = []
        return reachesOpen(layout, layout.type(name), &seen)
    }

    private static func reachesOpen(_ layout: GesModelLayout, _ type: GesModelType, _ seen: inout Set<String>) -> Bool {
        if type.open { return true }
        if !seen.insert(type.name).inserted { return false }
        for field in type.fields where reachesOpen(layout, field.value, &seen) { return true }
        for member in type.members where reachesOpen(layout, layout.type(layout.memberType(member)), &seen) { return true }
        return false
    }

    private static func reachesOpen(_ layout: GesModelLayout, _ value: GesModelValue, _ seen: inout Set<String>) -> Bool {
        if value.kind == .schema && !value.schema.isEmpty && reachesOpen(layout, layout.type(value.schema), &seen) { return true }
        if let element = value.element, reachesOpen(layout, element.value, &seen) { return true }
        for alternative in value.alternatives where reachesOpen(layout, alternative.value, &seen) { return true }
        return false
    }

    // The indexes of a schema's optional fields, which its GES value leaves out while they are absent, as the host keeps a
    // state; empty for sets and messages, whose arguments stay in place.
    static func absentable(_ type: GesModelType, _ fields: [GesModelPlanField]) -> [Int] {
        guard type.kind == .schema else { return [] }
        return fields.indices.filter { fields[$0].field.optional && !fields[$0].tag }
    }

    // The canonical order of the eager Record of a schema (Doctrine-2 R5), computed once at generation so that the runtime
    // takes the keys without sorting: for each position the index of its name in names, by Unicode scalars.
    static func canonicalOrder(_ names: [String]) -> [Int] { names.indices.sorted { GesText.scalarLess(names[$0], names[$1]) } }

    // Whether the canonical order keeps the declared order.
    static func declared(_ order: [Int]) -> Bool { order.indices.allSatisfy { order[$0] == $0 } }

    // For each index of a name its canonical position.
    static func positions(_ order: [Int]) -> [Int] {
        var positions = [Int](repeating: 0, count: order.count)
        for position in order.indices { positions[order[position]] = position }
        return positions
    }

    // The canonical positions of the given indexes in ascending order, as present walks them.
    static func positioned(_ indexes: [Int], _ positions: [Int]) -> [Int] { indexes.map { positions[$0] }.sorted() }

    // The indexes of a schema's fields that may give nothing although the schema keeps them in its GES value as a Nothing entry,
    // which a lazy Record cannot hold: a record whose such field gives nothing converts to the eager Record.
    static func nothingEntries(_ type: GesModelType, _ fields: [GesModelPlanField]) -> [Int] {
        let absentable = absentable(type, fields)
        return fields.indices.filter { fields[$0].value.nullable && !absentable.contains($0) }
    }

    // Whether a schema's toGesValue checks its lazy Record's snapshot before it gives it: a computed field or a field that may
    // keep a Nothing entry may need the eager Record.
    static func checksLazy(_ type: GesModelType) -> Bool { !type.computed.isEmpty || !nothingEntries(type, fields(type)).isEmpty }

    private static func within(_ value: GesModelPlanValue, _ within: (space: String?, holder: String)?) {
        guard let within else { return }
        value.inUnion = true
        value.space = within.space
        value.holder = within.holder
        value.ownerSpace = nil
    }

    private static func value(_ model: GesModelValue, _ name: String, _ label: String, _ owner: String?, _ within: (space: String?, holder: String)? = nil) -> GesModelPlanValue {
        if model.kind == .union {
            let present = model.alternatives.filter { $0.value.kind != .nothing }
            if present.count == 1 {
                let single = self.value(present[0].value, name, label, owner, within)
                single.nullable = true
                return single
            }
            // A named union is its own type, the same in every field, and holds the types of its alternatives.
            let named = !model.union.isEmpty
            let union = GesModelPlanValue()
            union.kind = .union
            union.model = model
            union.nullable = present.count < model.alternatives.count
            union.nested = named ? model.union : name + "Alternative"
            union.union = model.union
            union.label = label
            union.ownerSpace = owner
            self.within(union, named ? (model.space, "") : within)
            let prefix = named ? "" : name
            let inner = named ? (space: model.space, holder: model.union + ".") : within
            union.alternatives = present.map { self.value($0.value, prefix + GesSchemaPlanner.pascal($0.name), GesSchemaPlanner.pascal($0.name), owner, inner) }
            return union
        }
        let value = GesModelPlanValue()
        value.kind = model.kind
        value.model = model
        value.label = label
        value.ownerSpace = owner
        self.within(value, within)
        if value.closedTag {
            value.tagSet = model.tagSet
            value.nested = model.tagSet.isEmpty ? name + "Tag" : model.tagSet
        }
        if model.kind == .failure {
            value.alternatives.append(self.value(model.alternatives[0].value, name, "", owner, within))
            if model.alternatives.count > 1 {
                let details = self.value(model.alternatives[1].value, name + "Details", "", owner, within)
                details.nullable = true
                value.alternatives.append(details)
            }
        }
        if model.kind == .flags { value.nested = name + "Flags" }
        if model.kind == .list { value.element = self.value(model.element!.value, name + "Item", "", owner, within) }
        if model.kind == .handleMap {
            value.element = self.value(model.element!.value, name + "Item", "", owner, within)
            let key = GesModelValue()
            key.kind = .handle
            key.handle = model.handle
            key.space = model.space
            let keyValue = GesModelPlanValue()
            keyValue.kind = .handle
            keyValue.model = key
            value.key = keyValue
        }
        return value
    }

    // The model type of a handle type: `@Drone` becomes `DroneHandle`.
    static func handleName(_ handle: String) -> String { handle + "Handle" }

    // The protocol (Swift) or interface (C#) of a schema that types take with `with`: an abstract schema's own name in Swift,
    // since no type takes it, `<Name>Fields` beside a type of that name, and `I<Name>` in C#.
    static func protocolName(_ layout: GesModelLayout, _ name: String, swift: Bool) -> String {
        if !swift { return "I" + name }
        return layout.protocols.first { $0.name == name }!.isAbstract ? name : name + "Fields"
    }

    // A protocol's name as a reference: in the namespace of another generation that declares it.
    static func protocolReference(_ layout: GesModelLayout, _ name: String, swift: Bool) -> String {
        (layout.protocols.first { $0.name == name }!.space ?? "") + protocolName(layout, name, swift: swift)
    }

    // The protocols a type adopts: those of the schemas it takes unchanged and, for a plain schema that others take, its own.
    static func adopted(_ layout: GesModelLayout, _ type: GesModelType, swift: Bool) -> [String] {
        var adopted = type.takes.map { protocolReference(layout, $0, swift: swift) }
        if layout.protocols.contains(where: { $0.name == type.name }) { adopted.append(protocolReference(layout, type.name, swift: swift)) }
        return adopted
    }

    // The names declared beside the records, which a record's nested type must not hide.
    static func topLevel(_ layout: GesModelLayout, swift: Bool) -> Set<String> {
        var names = Set(layout.types.map(\.name))
        for set in tagSets(layout) { names.insert(set.name) }
        for union in unions(layout) { names.insert(union.union) }
        for protocolType in layout.protocols { names.insert(protocolName(layout, protocolType.name, swift: swift)) }
        for handle in layout.handles { names.insert(handleName(handle.name)) }
        return names
    }

    // Protocol names must not meet a type or tag set of the file.
    static func checkProtocols(_ layout: GesModelLayout, swift: Bool) throws(GesGeneratorError) {
        var names: [(name: String, origin: String)] = layout.types.map { ($0.name, "the type " + $0.name) }
        for set in tagSets(layout) { names.append((set.name, "the tag set " + set.name)) }
        for union in unions(layout) { names.append((union.union, "the union " + union.union)) }
        for protocolType in layout.protocols { names.append((protocolName(layout, protocolType.name, swift: swift), "the protocol of " + protocolType.name)) }
        for handle in layout.handles { names.append((handleName(handle.name), "the handle type @" + handle.name)) }
        try GesSchemaPlanner.unique("the generated file", names)
    }

    // The values class holds a decoder per schema record, named after it, and per closed Tag, Flags and union, named by
    // conversionName; two of one name, such as a record `ReachList` with a union field `item` beside the union in the List
    // alternative of a named union :Reach, would meet there. A named tag set or union and the types within it are one decoder
    // however many fields use them, so they count once per origin, and two of them with one name collide too. The rule is
    // the same for both languages and follows the C# decoders: generated Swift reads a closed Tag without one, yet a
    // collision of it is rejected there as well, so that one schema set generates in both or in neither.
    static func checkDecoders(_ layout: GesModelLayout) throws(GesGeneratorError) {
        var names: [(name: String, origin: String)] = []
        var beside: Set<String> = []

        func visit(_ owner: String, _ value: GesModelPlanValue) {
            if value.kind == .union || value.kind == .flags || value.closedTag {
                let name = conversionName(owner, value)
                let origin = !value.tagSet.isEmpty ? "the tag set " + value.tagSet : value.inUnion ? value.holder + value.nested : owner + "." + value.nested
                if !value.beside || beside.insert(origin).inserted { names.append((name, "the decoder of " + origin)) }
            }
            if let element = value.element { visit(owner, element) }
            for alternative in value.alternatives { visit(owner, alternative) }
        }

        for type in layout.types where type.kind == .schema { names.append((type.name, "the decoder of the record " + type.name)) }
        for type in layout.types {
            for field in fields(type) { visit(type.name, field.value) }
        }
        try GesSchemaPlanner.unique("the value conversions", names)
    }

    // The order in which a record's fields are read: declared order, except that a field defaulting to a sibling follows it.
    static func readOrder(_ fields: [GesModelPlanField]) -> [Int] {
        var order: [Int] = []
        for index in fields.indices { place(fields, index, &order) }
        return order
    }

    private static func place(_ fields: [GesModelPlanField], _ index: Int, _ order: inout [Int]) {
        if order.contains(index) { return }
        if let named = sibling(fields, fields[index]) { place(fields, named, &order) }
        order.append(index)
    }

    // The optional fields that default to a sibling: an initializer takes nil or null for the sibling's value, so reading sets
    // them afterwards, and a value that leaves them out or gives nothing keeps what it says.
    static func kept(_ fields: [GesModelPlanField]) -> [Int] {
        fields.indices.filter { fields[$0].value.nullable && sibling(fields, fields[$0]) != nil }
    }

    // The sibling a field defaults to, or nil.
    static func sibling(_ fields: [GesModelPlanField], _ field: GesModelPlanField) -> Int? {
        guard let fallback = field.field.defaultValue, fallback.kind == .field else { return nil }
        return fields.firstIndex { $0.field.name == fallback.value }
    }

    // Whether a literal default fills a fixed List: it is the default of each of its elements.
    static func fill(_ value: GesModelPlanValue, _ fallback: GesLayoutDefault?) -> Bool {
        guard value.kind == .list, value.model.fixed, let fallback else { return false }
        return fallback.kind != .field && fallback.kind != .empty
    }

    // The number of a numeric default as a literal: whole digits for an integer field, otherwise a floating literal.
    static func number(_ value: GesModelPlanValue, _ fallback: GesLayoutDefault) -> String {
        let parts = fallback.value.split(separator: "e")
        var significand = Int64(parts[0])!
        let exponent = Int(parts[1])!
        if !value.model.integer { return GesSchemaPlanner.decimal(significand, exponent) }
        for _ in 0..<max(exponent, 0) { significand *= 10 }
        return String(significand)
    }

    // The types in an order where each comes after the types it holds, for registration: by name, depth first.
    static func dependencyOrder(_ layout: GesModelLayout) -> [GesModelType] {
        var ordered: [GesModelType] = []
        var seen: Set<String> = []
        for type in layout.types { visit(layout, type, &seen, &ordered) }
        return ordered
    }

    private static func visit(_ layout: GesModelLayout, _ type: GesModelType, _ seen: inout Set<String>, _ ordered: inout [GesModelType]) {
        guard seen.insert(type.name).inserted else { return }
        for field in type.fields { references(layout, field.value, &seen, &ordered) }
        ordered.append(type)
    }

    private static func references(_ layout: GesModelLayout, _ value: GesModelValue, _ seen: inout Set<String>, _ ordered: inout [GesModelType]) {
        if value.kind == .schema { visit(layout, layout.type(value.schema), &seen, &ordered) }
        if let element = value.element { references(layout, element.value, &seen, &ordered) }
        for alternative in value.alternatives { references(layout, alternative.value, &seen, &ordered) }
    }

    // The type that reads a document of any root of a generation: Document within a namespace, which qualifies it, and
    // ModelDocument without one, where Document would collide too easily. It must not take the name of a generated type.
    static func documentType(_ layout: GesModelLayout, _ space: [String]) throws(GesGeneratorError) -> String {
        let name = space.isEmpty ? "ModelDocument" : "Document"
        if layout.types.contains(where: { $0.name == name }) || layout.protocols.contains(where: { $0.name == name }) || tagSets(layout).contains(where: { $0.name == name })
            || unions(layout).contains(where: { $0.union == name }) || layout.handles.contains(where: { handleName($0.name) == name })
        {
            throw GesGeneratorError(GesGeneratorError.nameCollision, "The document type '\(name)' takes the name of a generated type; choose another namespace.")
        }
        return name
    }

    // Whether a field holds free data, a Map or an untyped List, whose comparisons and conversions the support type then holds.
    static func usesData(_ layout: GesModelLayout) -> Bool { layout.types.contains { $0.fields.contains { usesData($0.value) } } }

    private static func usesData(_ value: GesModelValue) -> Bool {
        value.kind == .map || value.kind == .values || (value.element.map { usesData($0.value) } ?? false) || value.alternatives.contains { usesData($0.value) }
    }

    // Whether a model holds a type value, a handler, a handler set or a dependent value, whose conversions the support type
    // then holds.
    static func usesTypeValues(_ layout: GesModelLayout) -> Bool { layout.types.contains { $0.fields.contains { usesTypeValues($0.value) } } }

    private static func usesTypeValues(_ value: GesModelValue) -> Bool {
        value.kind == .typeValue || value.kind == .handler || value.kind == .handlerSet || value.kind == .dependent || (value.element.map { usesTypeValues($0.value) } ?? false)
            || value.alternatives.contains { usesTypeValues($0.value) }
    }

    // Whether a model holds a failure, whose conversions the support type then holds.
    static func usesFailures(_ layout: GesModelLayout) -> Bool { layout.types.contains { $0.fields.contains { usesFailures($0.value) } } }

    private static func usesFailures(_ value: GesModelValue) -> Bool {
        value.kind == .failure || (value.element.map { usesFailures($0.value) } ?? false) || value.alternatives.contains { usesFailures($0.value) }
    }

    // Whether a model holds a Map with handle keys, whose comparisons and conversions the support type then holds.
    static func usesHandleMaps(_ layout: GesModelLayout) -> Bool { layout.types.contains { $0.fields.contains { usesHandleMaps($0.value) } } }

    private static func usesHandleMaps(_ value: GesModelValue) -> Bool {
        value.kind == .handleMap || (value.element.map { usesHandleMaps($0.value) } ?? false) || value.alternatives.contains { usesHandleMaps($0.value) }
    }

    // Whether a model holds a Box, a Poly or a Disc, whose conversions the support type then offers.
    static func usesGeometry(_ layout: GesModelLayout) -> Bool { layout.types.contains { $0.fields.contains { usesGeometry($0.value) } } }

    private static func usesGeometry(_ value: GesModelValue) -> Bool {
        value.kind == .box || value.kind == .poly || value.kind == .disc || (value.element.map { usesGeometry($0.value) } ?? false) || value.alternatives.contains { usesGeometry($0.value) }
    }

    // The type a script sees for a field: a built-in kind with its unit, or a type name; a union keeps its value as `Value`.
    static func declared(_ value: GesModelPlanValue) -> (kind: String?, unit: String, typeName: String?) {
        switch value.kind {
        case .boolean: ("Boolean", "none", nil)
        case .number where value.model.type == "Percentage": ("Percentage", "none", nil)
        case .number: ("Float", value.model.unit, nil)
        case .text: ("Text", "none", nil)
        case .bytes: ("Bytes", "none", nil)
        case .tag: ("Tag", "none", nil)
        case .flags: ("Map", "none", nil)
        case .list, .values: ("List", "none", nil)
        case .map, .handleMap: ("Map", "none", nil)
        case .dice: ("Dice", "none", nil)
        case .typeValue: ("Type", "none", nil)
        case .handler: ("Handler", "none", nil)
        case .handlerSet: ("HandlerSet", "none", nil)
        case .point: ("Point", value.model.unit, nil)
        case .vector: ("Vector", value.model.unit, nil)
        case .box: (nil, "none", "Box")
        case .poly: (nil, "none", "Poly")
        case .disc: (nil, "none", "Disc")
        case .schema: (nil, "none", value.model.schema)
        case .temporal: (value.model.temporal.rawValue, "none", nil)
        case .union, .nothing, .failure, .handle, .dependent: (nil, "none", "Value")
        }
    }

    // The declaration as a reader would write it, for documentation: `:Quantity(meter) between 0 and worldWidth step 0.01`.
    static func describe(_ layout: GesModelLayout, _ field: GesModelField) -> String {
        var text = ""
        describe(field.value, &text)
        if field.optional { text += " optional" }
        if field.key { text += " key" }
        if let fallback = field.defaultValue { text += " default " + describeDefault(layout, field.value, fallback) }
        return text
    }

    // A default as a reader would write it, numbers in base units: `0.9`, `90%`, `#rear`, `[efficiency: 90%]`.
    private static func describeDefault(_ layout: GesModelLayout, _ value: GesModelValue, _ fallback: GesLayoutDefault) -> String {
        switch fallback.kind {
        case .number: return decimal(fallback.value, value.type == "Percentage" ? 2 : 0)
        case .boolean: return fallback.boolean ? "true" : "false"
        case .tag: return "#" + fallback.value
        case .text: return value.kind == .temporal ? "'" + fallback.value + "'" : describeText(fallback.value)
        case .record:
            if fallback.entries.isEmpty { return "[:]" }
            let fields = layout.type(value.schema).fields
            let entries = fallback.entries.map { entry in entry.name + ": " + describeDefault(layout, fields.first { $0.name == entry.name }!.value, entry.value) }
            return "[" + entries.joined(separator: ", ") + "]"
        case .field: return fallback.value
        case .empty: return value.kind == .map ? "[:]" : "[]"
        }
    }

    // A text default as GES writes it, in double quotes with `"` doubled; a control character or a line or paragraph separator,
    // which would end a generated comment line, is written `\u{XXXX}` instead.
    private static func describeText(_ text: String) -> String {
        var output = "\""
        for scalar in text.unicodeScalars {
            let value = scalar.value
            if value == 0x22 {
                output += "\"\""
            } else if value < 0x20 || (value >= 0x7F && value <= 0x9F) || value == 0x2028 || value == 0x2029 {
                let hex = String(value, radix: 16, uppercase: true)
                output += "\\u{" + String(repeating: "0", count: 4 - hex.count) + hex + "}"
            } else {
                output.unicodeScalars.append(scalar)
            }
        }
        return output + "\""
    }

    // The fields of the record's schema that a record default names, with their values, in field order.
    static func entries(_ layout: GesModelLayout, _ value: GesModelPlanValue, _ fallback: GesLayoutDefault) -> [(field: GesModelPlanField, value: GesLayoutDefault)] {
        let members = fields(layout.type(value.model.schema))
        return fallback.entries.map { entry in (members.first { $0.field.name == entry.name }!, entry.value) }
    }

    private static func describe(_ value: GesModelValue, _ text: inout String) {
        switch value.kind {
        case .boolean:
            text += ":Boolean"
        case .number:
            text += ":" + value.type
            if value.type == "Quantity" { text += "(\(value.unit))" }
            if value.integer { text += " integer" }
            let shift = value.type == "Percentage" ? 2 : 0
            if let lower = value.lower, let upper = value.upper {
                text += (value.wrapping ? " wrapping" : "") + " between " + decimal(lower, shift) + " and " + decimal(upper, shift)
            }
            if let step = value.step { text += " step " + decimal(step, shift) }
        case .tag:
            text += ":Tag"
            if !value.tags.isEmpty {
                text += "(#" + value.tags.joined(separator: ", #") + ")"
            } else if let max = value.max {
                text += " max \(max)"
            }
            text += value.constraint
        case .flags:
            text += ":Flags(#" + value.tags.joined(separator: ", #") + ")"
        case .text:
            text += ":Text"
            if let max = value.max { text += " max \(max)" }
            text += value.constraint
        case .typeValue:
            text += ":Type" + value.constraint
        case .handler:
            text += ":Handler" + value.constraint
        case .handlerSet:
            text += ":HandlerSet"
        case .dependent:
            text += value.constraint
        case .bytes:
            text += ":Bytes"
            if let max = value.max { text += " max \(max)" }
        case .list:
            text += ":List("
            describe(value.element!.value, &text)
            text += ")"
            if let max = value.max { text += (value.fixed ? " exactly " : " max ") + "\(max)" }
            if value.depth > 0 { text += " depth \(value.depth)" }
            text += value.constraint
        case .values:
            text += ":List"
        case .map:
            text += ":Map"
        case .handle:
            text += "@" + value.handle
            if value.versioned { text += "~" }
        case .handleMap:
            text += ":Map(@" + value.handle + " → "
            describe(value.element!.value, &text)
            text += ")"
            if let max = value.max { text += " max \(max)" }
        case .dice:
            text += ":Dice"
            if let max = value.max { text += " max \(max)" }
            if let lower = value.lower, let upper = value.upper { text += " between " + decimal(lower) + " and " + decimal(upper) }
        case .point, .vector, .box, .poly, .disc:
            text += value.kind == .point ? ":Point" : value.kind == .vector ? ":Vector" : value.kind == .box ? ":Box" : value.kind == .disc ? ":Disc" : ":Poly"
            if value.unit != "none" { text += "(\(value.unit))" }
            if value.kind == .poly, let max = value.max { text += " max \(max)" }
            if !value.axes.isEmpty { text += " { " + value.axes.joined(separator: ", ") + " }" }
        case .schema:
            text += ":" + value.schema
        case .failure:
            text += ":Failure"
            let reasons = value.alternatives[0].value.tags
            if !reasons.isEmpty { text += "(#" + reasons.joined(separator: ", #") + ")" }
            if value.alternatives.count > 1 { text += " with :" + value.alternatives[1].value.schema }
        case .union:
            for (index, alternative) in value.alternatives.enumerated() {
                if index > 0 { text += " | " }
                describe(alternative.value, &text)
            }
        case .nothing:
            text += ":Nothing"
        case .temporal:
            text += ":" + value.temporal.rawValue
            if value.temporal == .duration && value.durationForm != .full { text += " " + GesSchemaLayoutJson.durationFormName(value.durationForm) }
            if let lower = value.temporalLower, let upper = value.temporalUpper {
                text += " between '" + temporalText(value.temporal, lower) + "' and '" + temporalText(value.temporal, upper) + "'"
            }
        }
    }

    // The canonical text of a count, as the runtime's schema rules write it; a Duration's count is an exact Duration's milliseconds.
    private static func temporalText(_ kind: GesSchemaTypeKind, _ count: Int64) -> String {
        switch kind {
        case .instant: GesTemporalText.writeInstant(count)
        case .dateTime: GesTemporalText.writeDateTime(count)
        case .date: GesTemporalText.writeDate(count)
        case .time: GesTemporalText.writeTime(count)
        case .yearWeek: GesTemporalText.writeYearWeek(count)
        case .yearMonth: GesTemporalText.writeYearMonth(count)
        default: GesTemporalText.writeDuration(0, 0, count)
        }
    }

    // A canonical decimal `<significand>e<exponent>` as plain digits; a parameter name stays as it is. A Percentage's limits
    // are fractions, written with a shift of two and a percent sign.
    static func decimal(_ canonical: String, _ shift: Int = 0) -> String {
        // Only a canonical decimal starts with a digit or a minus sign; a parameter's name, such as worldHeight, may hold an e.
        guard let first = canonical.unicodeScalars.first, first == "-" || ("0"..."9").contains(first), let e = canonical.firstIndex(of: "e") else {
            return canonical
        }
        var digits = String(canonical[..<e])
        let exponent = Int(canonical[canonical.index(after: e)...])! + shift
        let negative = digits.hasPrefix("-")
        if negative { digits.removeFirst() }
        if exponent >= 0 {
            if digits != "0" { digits += String(repeating: "0", count: exponent) }
        } else {
            let point = digits.count + exponent
            digits = point > 0 ? String(digits.prefix(point)) + "." + String(digits.dropFirst(point)) : "0." + String(repeating: "0", count: -point) + digits
        }
        return (negative ? "-" + digits : digits) + (shift == 2 ? "%" : "")
    }

    // The header of a model file: the roots and their schema hashes, without parameters, which models never use.
    static func header(_ layout: GesModelLayout) -> String {
        var text = "// <auto-generated>\n"
        text += "//     Generated by `ges schema generate` as models of \(layout.roots.count == 1 ? "the root " : "the roots ")\(layout.roots.joined(separator: ", ")).\n"
        text += "//     Do not edit it; generate it again when a schema changes.\n"
        for root in layout.roots { text += "//     \(root): schema hash \(GesSchemaLayoutJson.hex(layout.type(root).hash)).\n" }
        // The declarations that the models of other namespaces give this generation, by their declared names, one line per used
        // generation.
        for (group, used) in (layout.usedModels ?? []).enumerated() {
            var shared: Set<String> = []
            for type in layout.types where type.shared && type.group == group { shared.insert(":" + type.declared) }
            for protocolType in layout.protocols where protocolType.shared && protocolType.group == group { shared.insert(":" + protocolType.name) }
            for name in layout.sharedTagSets where layout.tagSetGroups[name] == group { shared.insert(":" + name) }
            for name in layout.sharedUnions where layout.unionGroups[name] == group { shared.insert(":" + name) }
            for handle in layout.handles where handle.shared && handle.group == group { shared.insert("@" + handle.name) }
            let names = shared.sorted(by: GesText.scalarLess)
            text += (used.isEmpty ? "//     Uses the top-level models for " : "//     Uses the models in '\(used)' for ") + "\(names.isEmpty ? "none of its parts" : names.joined(separator: ", ")).\n"
        }
        text += "// </auto-generated>\n"
        return text
    }
}

extension GesModelPlanner {
    /// The translator of a model layout's computed fields: paths read the fields of model types, with optional chaining through
    /// optional fields, and a computed field through its exact value.
    static func computed(_ layout: GesModelLayout, _ helper: String, swift: Bool) -> GesComputedEmitter {
        GesComputedEmitter(swift: swift, helper: helper, access: GesModelAccess(layout: layout, swift: swift, big: nil))
    }

    /// TypeScript models hold an absent optional field as undefined: a path tests it and then asserts it, as TypeScript wire
    /// records do, and members start at `this`. An integer is a bigint where `big` says so.
    static func computedTypeScript(_ layout: GesModelLayout, _ helper: String, _ big: @escaping (GesModelPlanValue) -> Bool) -> GesComputedEmitter {
        GesComputedEmitter(swift: false, helper: helper, access: GesModelAccess(layout: layout, swift: true, big: big), typescript: true)
    }
}

private struct GesModelAccess: GesComputedAccess {
    let layout: GesModelLayout
    let swift: Bool
    let big: ((GesModelPlanValue) -> Bool)?

    func reach(_ root: String, _ owner: String, _ path: [String]) -> GesComputedReach {
        let reach = GesComputedReach(text: big != nil && root.isEmpty ? "this" : root)
        var type: GesModelType? = owner.isEmpty ? nil : layout.type(owner)
        var value: GesModelPlanValue?
        for (step, name) in path.enumerated() {
            let separator = reach.text.isEmpty ? "" : reach.nullable ? "?." : "."
            guard let field = GesModelPlanner.fields(type!).first(where: { $0.field.name == name }) else {
                reach.computedOwner = type!.name
                reach.computedName = name
                if reach.nullable { reach.text += "?" }
                return reach
            }
            if big != nil {
                let read = (reach.text.isEmpty ? "" : reach.text + ".") + member(field.base)
                if field.value.nullable { reach.conditions.append((step, read + " !== undefined")) }
                reach.text = field.value.nullable ? read + "!" : read
            } else {
                reach.text += separator + member(field.base)
                if field.value.nullable { reach.nullable = true }
                reach.chained = reach.nullable && !field.value.nullable
            }
            value = field.value
            type = field.value.kind == .schema ? layout.type(field.value.model.schema) : nil
        }
        if let value { declare(value, reach) }
        return reach
    }

    func element(_ root: String, _ owner: String, _ path: [String]) -> GesComputedReach {
        let reach = GesComputedReach(text: root)
        declare(value(owner, path).element!, reach)
        return reach
    }

    private func declare(_ value: GesModelPlanValue, _ reach: GesComputedReach) {
        Self.declareRange(value, reach)
        reach.big = big != nil && value.model.integer && big!(value)
    }

    func elementOwner(_ owner: String, _ path: [String]) -> String {
        let element = value(owner, path).element!
        return element.kind == .schema ? element.model.schema : ""
    }

    func computed(_ owner: String) -> [GesSchemaComputedFieldInfo] { layout.type(owner).computed }

    var narrowIntegers: Bool { true }

    /// Swift models hold a closed Tag in a String enum and TypeScript as its name; C# in an enum of its index.
    var tagNames: Bool { swift }

    /// The declared range of a number, where its bounds are literals, and the largest count of a list.
    private static func declareRange(_ value: GesModelPlanValue, _ reach: GesComputedReach) {
        let model = value.model
        reach.integer = model.integer
        if model.integer {
            reach.lower = Double(Int64.min)
            reach.upper = Double(Int64.max)
        }
        if let lower = GesModelPlanner.literalBound(model.lower) { reach.lower = lower }
        if let upper = GesModelPlanner.literalBound(model.upper) { reach.upper = upper }
        if value.kind == .list, let max = model.max { reach.maxCount = Double(max) }
    }

    private func value(_ owner: String, _ path: [String]) -> GesModelPlanValue {
        var type = layout.type(owner)
        var value: GesModelPlanValue?
        for name in path {
            value = name.isEmpty ? value!.element! : GesModelPlanner.fields(type).first { $0.field.name == name }!.value
            if value!.kind == .schema { type = layout.type(value!.model.schema) }
        }
        return value!
    }

    private func member(_ pascal: String) -> String {
        if !swift { return pascal }
        let camel = GesSchemaPlanner.camel(pascal)
        return big == nil && GesSwiftEmitter.keywords.contains(camel) ? "`" + camel + "`" : camel
    }
}
