// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The recommended document layout of specs/Documents.md. Only its round trip through GesLiteralParser is normative.
enum GesDocumentFormatter {
    // Prints a document; with the syntax root of the text it was read from, every Map keeps the entry order of that text.
    static func print(_ document: GesDocument, _ format: GesDocumentFormat, root: GesDocumentNode? = nil) -> String {
        var output = Output()
        if let schema = document.schema { header(&output, schema.kind == .type, schema.name) }
        let entries = document.entries
        for (index, node) in order(entries, root) {
            let start = output.count
            writeKey(&output, entries, index)
            write(&output, entries.value(at: index), level: 0, column: output.scalars(from: start), format, commas: false, nil, nil, node, .none)
            output.literal("\n")
        }
        return output.text
    }

    // A document checked against its schema (specs/Documents.md#recommended-layout): its header, then the fields of its
    // record, whose values its fields read by name are written bare and whose nested records are Maps; `names` are the names
    // of its schema set. Every Map keeps the entry order of the text whose syntax root is `root`.
    static func printChecked(
        typeHeader: Bool,
        _ schemaName: String,
        _ record: GesValue,
        _ schema: GesResolvedDeclaration,
        _ names: GesSchemaSet.Names,
        _ root: GesDocumentNode?,
        _ format: GesDocumentFormat
    ) -> String {
        var output = Output()
        header(&output, typeHeader, schemaName)
        let entries = record.asMap!
        var next = 0
        for (index, node) in order(entries, root, schema) {
            let start = output.count
            writeKey(&output, entries, index)
            write(&output, entries.value(at: index), level: 0, column: output.scalars(from: start), format, commas: false, names, entryTypes(entries, index, schema, nil, &next), node, places(format, names))
            output.literal("\n")
        }
        return output.text
    }

    private static func header(_ output: inout Output, _ isType: Bool, _ schemaName: String) {
        output.literal(":Schema(")
        if isType {
            output.literal(":")
            output += schemaName
        } else {
            output.appendQuoted(schemaName)
        }
        output.literal(")\n")
    }

    // Writes one value's literal text; handles print only where a document reads them back.
    static func format(_ value: GesValue, _ format: GesDocumentFormat, handles: Bool = false) throws -> String {
        guard isPrintable(value, handles: handles) else { throw GesApiError.invalidArgument("The value has no readable literal text.") }
        var output = Output()
        write(&output, value, level: 0, column: 0, format, commas: true, nil, nil, nil, .none)
        return output.text
    }

    // Values whose literal text reads back: no External values or Handlers of a system endpoint, positive Dice rolls
    // and Record type names that follow the TypeName grammar, at every level. Only documents read handles back; with
    // `geometry`, the geometry library's values print as the Maps and Lists a checked document reads back as them.
    static func isPrintable(_ value: GesValue, handles: Bool = false, geometry: Bool = false) -> Bool {
        switch value.kind {
        case .list: return value.listValue!.allSatisfy { isPrintable($0, handles: handles, geometry: geometry) }
        case .map: return isPrintable(value.asMap!, handles: handles, geometry: geometry)
        case .record: return GesNames.type(value.customTypeName!) && isPrintable(value.asMap!, handles: handles, geometry: geometry)
        case .dice: return value.diceRolls!.allSatisfy { $0 > 0 }
        case .message:
            let message = value.messageValue!
            return (0..<message.arguments.count).allSatisfy { isPrintable(message.arguments[$0], handles: handles, geometry: geometry) }
        case .handler: return !GesNames.systemEndpoint(value.signatureValue!.name)
        case .handle: return handles
        case .nothing: return !value.isFailure || isPrintable(value.failureDetails, handles: handles, geometry: geometry)
        case .external: return geometry && Self.geometry(value) != nil
        default: return true
        }
    }

    // Only documents read handles back, as values and as Map keys.
    private static func isPrintable(_ map: GesValueMap, handles: Bool, geometry: Bool) -> Bool {
        (handles || !map.hasHandleKeys) && map.values.allSatisfy { isPrintable($0, handles: handles, geometry: geometry) }
    }

    // A Box as the Map of its corners, a Poly as the List of its points and a Disc as the Map of its centre and radius, in
    // the unit of the value, as a checked document writes them (specs/Schemas.md#geometry); nil for any other value.
    private static func geometry(_ value: GesValue) -> GesValue? {
        guard value.kind == .external else { return nil }
        return switch value.externalValue {
        case let box as GesGeometryLibrary.BoxValue: .map(keys: ["lower", "upper"], values: [box.box.min.value(unit: box.unit), box.box.max.value(unit: box.unit)])
        case let poly as GesGeometryLibrary.PolyValue: .list(poly.poly.points.map { $0.value(unit: poly.unit) })
        case let disc as GesGeometryLibrary.DiscValue: .map(keys: ["center", "radius"], values: [disc.disc.center.value(unit: disc.unit), .float(disc.disc.radius, unit: disc.unit)])
        default: nil
        }
    }

    // Writes a value inline when it fits from the current column, otherwise a non-empty container in block form.
    // Documents separate block entries by line breaks; single values add commas so that `parse` reads them back.
    // `names` and `types` are the names of the schema set and the schema types of the value in a store of a type with a state
    // schema. `node` is the syntax of the value in the text it was read from, whose Map entry order printing keeps, or nil.
    // `place` says whether the value may be written as a block.
    static func write(
        _ output: inout Output,
        _ value: GesValue,
        level: Int,
        column: Int,
        _ format: GesDocumentFormat,
        commas: Bool,
        _ names: GesSchemaSet.Names?,
        _ types: [GesResolvedType]?,
        _ node: GesDocumentNode?,
        _ place: BlockPlace
    ) {
        if let shape = geometry(value) {
            write(&output, shape, level: level, column: column, format, commas: commas, names, types, node, place)
            return
        }
        guard isBlockContainer(value) else {
            _ = inline(&output, value, format, names, types, node, place)
            return
        }
        if let names, let (schema, leaf) = blockOf(value, names, types, place), !leaf {
            writeBlock(&output, value, schema, level: level, format, names, node)
            return
        }
        // Measuring stops once the inline text cannot fit, so each nesting level renders at most about one line.
        // A lone word may be shorter than the entries of its record tell, so where blocks may stand every value is measured.
        let children = inner(place, format, names)
        let room = max(format.lineWidth, 1) - column
        var left = room
        if children != .none || takesLeast(&left, value, types), output.startMeasuring(room) {
            let fits = inline(&output, value, format, names, types, node, place)
            output.endMeasuring(keep: fits)
            if fits { return }
        }
        switch value.kind {
        case .list:
            let items = value.listValue!
            output.literal("[\n")
            for (index, item) in items.enumerated() {
                output.indent(level + 1, format)
                write(&output, item, level: level + 1, column: (level + 1) * format.spaces, format, commas: commas, names, elements(types), element(node, index, items.count), children)
                output.literal(commas && index < items.count - 1 ? ",\n" : "\n")
            }
            output.indent(level, format)
            output.literal("]")
        case .map:
            let record = mapOf(value, names, types)
            writeMapBlock(&output, value.asMap!, level: level, format, commas: commas, names, record, types, record == nil ? node : recordNode(node, record), children)
        default:
            if let declaration = mapOf(value, names, types) {
                writeMapBlock(&output, value.asMap!, level: level, format, commas: commas, names, declaration, nil, recordNode(node, declaration), children)
                return
            }
            output.literal(":Record(")
            output.appendQuoted(value.customTypeName!)
            output.literal(", ")
            writeMapBlock(&output, value.asMap!, level: level, format, commas: commas, nil, nil, nil, recordNode(node, nil), .none)
            output.literal(")")
        }
    }

    // Takes the fewest scalars a value can be written in from the room left, and returns false once they do not fit: one for a
    // scalar, and for a container its brackets and separators, of two scalars per entry, with three more for a key and its
    // colon. It tells from their number of entries alone that most containers which need several lines do, without writing a
    // line of them only to take it back, once per level that holds them.
    private static func takesLeast(_ left: inout Int, _ value: GesValue, _ types: [GesResolvedType]?) -> Bool {
        switch value.kind {
        case .list:
            let elements = elements(types)
            for item in value.listValue! {
                left -= 2
                if !takesLeast(&left, item, elements) { return false }
            }
        case .map, .record:
            let map = value.asMap!
            let record = recordOf(types, value.customTypeName)
            let computes = record?.computed.isEmpty == false
            var next = 0
            for index in 0..<map.length where !computes || !isComputed(record, map.key(at: index)) {
                left -= 5
                let entry = map.value(at: index)
                let entryTypes = types != nil && isBlockContainer(entry) ? entryTypes(map, index, record, value.kind == .map ? types : nil, &next) : nil
                if !takesLeast(&left, entry, entryTypes) { return false }
            }
        default: left -= 1
        }
        return left >= 0
    }

    // Where a value may be written as a block (specs/Documents.md#recommended-layout): nowhere, only as a lone word, such as
    // a block's positional or labelled value, or also with parts and a body.
    enum BlockPlace {
        case none
        case leaf
        case full
    }

    // The place of a container's entries: blocks only when the options ask for them and a schema directs printing.
    static func places(_ format: GesDocumentFormat, _ names: GesSchemaSet.Names?) -> BlockPlace { format.blocks && names != nil ? .full : .none }

    // The place of the entries of a container at a place: inside a block's part, at any depth, only lone words.
    private static func inner(_ place: BlockPlace, _ format: GesDocumentFormat, _ names: GesSchemaSet.Names?) -> BlockPlace { place == .leaf ? .leaf : places(format, names) }

    // The schema a record is written as a block of at its place, or nil: a schema with a block form whose head word the record
    // holds, written where reading the block back gives that record (specs/Schemas.md#block-documents). A block with parts or a
    // body needs the alternative its head chooses; a lone word (`leaf`, the record holds only its word) needs no earlier
    // alternative that could read the word as another bare name, since a lone word takes the first.
    private static func blockOf(_ value: GesValue, _ names: GesSchemaSet.Names, _ types: [GesResolvedType]?, _ place: BlockPlace) -> (schema: GesResolvedDeclaration, leaf: Bool)? {
        guard place != .none, let types, value.kind == .map || value.kind == .record, let map = value.asMap else { return nil }
        let target: GesResolvedType?
        if let name = value.customTypeName {
            target = types.first { $0.kind == .reference && $0.reference.map { GesText.scalarEqual($0.name, name) } == true }
        } else {
            guard let only = mapOf(value, names, types) else { return nil }
            target = types.first { $0.kind == .reference && $0.reference === only }
        }
        guard let target, let schema = target.reference, let words = schema.headWords, let word = GesSchemaBlocks.field(schema, .word), let tag = map.get(word.name), tag.kind == .tag,
            let head = tag.textValue, !head.unicodeScalars.contains("."), words.contains(head)
        else { return nil }
        // Computed fields are never written, so they take no part of the block.
        var stored = 0
        for index in 0..<map.length where !isComputed(schema, map.key(at: index)) {
            guard schema.fields.contains(where: { GesText.scalarEqual($0.name, map.key(at: index)) }) else { return nil }
            stored += 1
        }
        let leaf = stored == 1
        if !leaf {
            guard place == .full, let chosen = GesSchemaBlocks.alternative(types, head).alternative, chosen.kind == .reference, chosen.reference === schema else { return nil }
            return (schema, false)
        }
        for type in types {
            if type.kind == .reference && type.reference === schema { return (schema, true) }
            let takes: Bool
            switch type.kind {
            case .text, .tag: takes = type.takesName
            case .handlerSet: takes = names.messageNamed(head) != nil
            case .reference: takes = type.reference?.headWords?.contains(head) == true
            case .dependent: takes = true
            default: takes = false
            }
            if takes { return nil }
        }
        return nil
    }

    // Writes a record as a block: the head word, the positional value, the labelled values and the body, whose elements stand
    // on their own lines (specs/Documents.md#recommended-layout). Parts are written as values, never as blocks with parts or a
    // body; labels follow the text's order, or the declared field order when no text gives one.
    private static func writeBlock(
        _ output: inout Output,
        _ value: GesValue,
        _ schema: GesResolvedDeclaration,
        level: Int,
        _ format: GesDocumentFormat,
        _ names: GesSchemaSet.Names,
        _ node: GesDocumentNode?
    ) {
        let map = value.asMap!
        let word = GesSchemaBlocks.field(schema, .word)!
        let positional = GesSchemaBlocks.field(schema, .value)
        let body = GesSchemaBlocks.field(schema, .body)
        let fields = recordNode(node, schema)
        var order = order(map, fields, schema)
        if fields == nil {
            let rank: (Int) -> Int = { index in schema.fields.firstIndex { GesText.scalarEqual($0.name, map.key(at: index)) } ?? -1 }
            order.entries = order.sorted { rank($0.index) < rank($1.index) }
        }
        let entry: (Int) -> GesDocumentNode? = { index in order.first { $0.index == index }?.node }
        output += map.get(word.name)!.textValue!
        var parts = 0
        var next = 0
        if let positional, let at = map.indexOfKey(positional.name) {
            output.literal(" ")
            write(&output, map.value(at: at), level: level, column: output.lineColumn, format, commas: false, names, positional.alternatives, entry(at), .leaf)
            parts += 1
        }
        for (index, node) in order {
            let key = map.key(at: index)
            if GesText.scalarEqual(key, word.name) || positional.map({ GesText.scalarEqual(key, $0.name) }) == true || body.map({ GesText.scalarEqual(key, $0.name) }) == true { continue }
            output.literal(parts == 0 ? " " : ", ")
            parts += 1
            writeKey(&output, map, index)
            write(&output, map.value(at: index), level: level, column: output.lineColumn, format, commas: false, names, entryTypes(map, index, schema, nil, &next), node, .leaf)
        }
        guard let body, let open = map.indexOfKey(body.name) else { return }
        let elements = map.value(at: open).listValue ?? []
        if elements.isEmpty {
            output.literal(" {}")
            return
        }
        output.literal(" {\n")
        let bodyNode = entry(open)
        let types = Self.elements(body.alternatives)
        for (index, element) in elements.enumerated() {
            output.indent(level + 1, format)
            write(&output, element, level: level + 1, column: (level + 1) * format.spaces, format, commas: false, names, types, Self.element(bodyNode, index, elements.count), .full)
            output.literal("\n")
        }
        output.indent(level, format)
        output.literal("}")
    }

    // `record` is the schema whose fields the Map holds; otherwise `types` may make it a handle Map with typed values. `place`
    // says whether the entries may be written as blocks.
    private static func writeMapBlock(
        _ output: inout Output,
        _ map: GesValueMap,
        level: Int,
        _ format: GesDocumentFormat,
        commas: Bool,
        _ names: GesSchemaSet.Names?,
        _ record: GesResolvedDeclaration?,
        _ types: [GesResolvedType]?,
        _ node: GesDocumentNode?,
        _ place: BlockPlace
    ) {
        let order = order(map, node, record)
        if order.isEmpty {
            output.literal("[:]")
            return
        }
        output.literal("[\n")
        var written = 0
        var next = 0
        for (index, entry) in order {
            output.indent(level + 1, format)
            let start = output.count
            writeKey(&output, map, index)
            let entryTypes = Self.entryTypes(map, index, record, types, &next)
            write(&output, map.value(at: index), level: level + 1, column: (level + 1) * format.spaces + output.scalars(from: start), format, commas: commas, names, entryTypes, entry, place)
            written += 1
            output.literal(commas && written < order.count ? ",\n" : "\n")
        }
        output.indent(level, format)
        output.literal("]")
    }

    private static func isBlockContainer(_ value: GesValue) -> Bool {
        switch value.kind {
        case .list: !value.listValue!.isEmpty
        case .map, .record: value.asMap!.length > 0
        default: false
        }
    }

    // Appends the single-line form. While the output measures, it ends early and returns false once the text exceeds the
    // measured limit or contains a line break, because it then cannot be printed inline. A block with parts or a body is
    // never inline, so a container that holds one is written in block form.
    static func inline(
        _ output: inout Output,
        _ value: GesValue,
        _ format: GesDocumentFormat,
        _ names: GesSchemaSet.Names?,
        _ types: [GesResolvedType]?,
        _ node: GesDocumentNode?,
        _ place: BlockPlace
    ) -> Bool {
        if let shape = geometry(value) { return inline(&output, shape, format, names, types, node, place) }
        if let names, let bare = bare(value, names, types) {
            output += bare
            return output.fits()
        }
        if value.isTemporalValue && temporalField(types, value.kind) {
            // A date and time field reads its quoted ISO text (specs/Documents.md#type-directed-values).
            output.appendQuoted(value.temporalIso)
            return output.fits()
        }
        if let names, let (_, leaf) = blockOf(value, names, types, place) {
            guard leaf else { return false }
            // A lone word: the record holds only its word field.
            output += value.asMap!.value(at: 0).textValue!
            return output.fits()
        }
        let children = inner(place, format, names)
        switch value.kind {
        case .text:
            if !output.appendQuoted(value.textValue!) { return false }
        case .integer where value.unit == .none: output.append(value.asInteger)
        case .integer where value.unit != .none, .float where value.unit != .none: output += format.prefixedUnits ? quantity(value) : value.toText
        case .list:
            output.literal("[")
            let items = value.listValue!
            for (index, item) in items.enumerated() {
                if index > 0 { output.literal(", ") }
                if !inline(&output, item, format, names, elements(types), element(node, index, items.count), children) { return false }
            }
            output.literal("]")
        // Where a schema directs printing, a failure without its alternative is a plain nothing.
        case .nothing where value.isFailure && (types.map { GesSchemaRules.failureType($0) != nil } ?? (names == nil)):
            output.literal(":Failure(#")
            output += value.failureTag!
            if !value.failureDetails.isNothing {
                output.literal(", ")
                if !inline(&output, value.failureDetails, format, names, types.flatMap { GesSchemaRules.failureType($0)!.details }, nil, .none) { return false }
            }
            output.literal(")")
        case .map:
            let record = mapOf(value, names, types)
            if !inlineMap(&output, value.asMap!, format, names, record, types, record == nil ? node : recordNode(node, record), children) { return false }
        case .record:
            if let declaration = mapOf(value, names, types) {
                if !inlineMap(&output, value.asMap!, format, names, declaration, nil, recordNode(node, declaration), children) { return false }
                break
            }
            output.literal(":Record(")
            output.appendQuoted(value.customTypeName!)
            output.literal(", ")
            if !inlineMap(&output, value.asMap!, format, nil, nil, nil, recordNode(node, nil), .none) { return false }
            output.literal(")")
        case .message:
            let message = value.messageValue!
            output.literal(":Message(")
            output += message.name
            output.literal("(")
            for index in 0..<message.arguments.count {
                if index > 0 { output.literal(", ") }
                let label = message.arguments.nameAt(index)
                if label != "_" {
                    output += label
                    output.literal(": ")
                }
                if !inline(&output, message.arguments[index], format, nil, nil, nil, .none) { return false }
            }
            output += ")" + (message.tags.isEmpty ? "" : " with " + message.tags.map { "#" + $0 }.joined(separator: ", ")) + ")"
        default: output += value.toText
        }
        return output.fits()
    }

    private static func inlineMap(
        _ output: inout Output,
        _ map: GesValueMap,
        _ format: GesDocumentFormat,
        _ names: GesSchemaSet.Names?,
        _ record: GesResolvedDeclaration?,
        _ types: [GesResolvedType]?,
        _ node: GesDocumentNode?,
        _ place: BlockPlace
    ) -> Bool {
        let order = order(map, node, record)
        if order.isEmpty {
            output.literal("[:]")
            return output.fits()
        }
        output.literal("[")
        var first = true
        var next = 0
        for (index, entry) in order {
            if !first { output.literal(", ") }
            first = false
            writeKey(&output, map, index)
            if !inline(&output, map.value(at: index), format, names, entryTypes(map, index, record, types, &next), entry, place) { return false }
        }
        output.literal("]")
        return output.fits()
    }

    // The bare text of a value its schema types read by name (specs/Documents.md#type-directed-names) when reading it back
    // as a store value gives that name: a type, a handler, a declared message set, an anchored Text or Tag. Nil otherwise.
    private static func bare(_ value: GesValue, _ names: GesSchemaSet.Names, _ types: [GesResolvedType]?) -> String? {
        guard let types else { return nil }
        let text: String?
        let form: GesDocumentNameForm
        switch value.kind {
        case .type where has(types, .type) && !has(types, .handle):
            text = value.typeReference?.text
            form = .type
        case .handler where has(types, .handler):
            text = value.signatureValue.map { $0.signatureId.split(separator: ",", omittingEmptySubsequences: false).joined(separator: ", ") }
            form = .signature
        case .handlerSet where has(types, .handlerSet) && !anchored(types, .text) && !anchored(types, .tag):
            text = value.handlerSetValue.flatMap { names.messageSetOf($0) }
            form = .word
        case .text where anchored(types, .text) && !has(types, .handlerSet) && !anchored(types, .tag):
            text = value.textValue
            form = .word
        case .tag where anchored(types, .tag) && !has(types, .handlerSet) && !anchored(types, .text):
            text = value.textValue
            form = .word
        default:
            return nil
        }
        guard let text, GesDocumentReader.readsAsStoreName(text, form) else { return nil }
        // A word an earlier block-form or dependent alternative could take would read back as another value.
        guard form != .word || !takenAsLeaf(types, text, value.kind == .handlerSet ? .handlerSet : value.kind == .tag ? .tag : .text) else { return nil }
        return text
    }

    // Whether the schema types read a quoted text as a date and time value of the kind: the first alternative that takes a
    // text is that type; a Text, a dependent type or another date and time type before it keeps the explicit form.
    private static func temporalField(_ types: [GesResolvedType]?, _ kind: GesValueKind) -> Bool {
        for type in types ?? [] {
            if type.kind == .text || type.kind == .dependent { return false }
            if type.kind.isTemporal { return GesSchemaValues.valueKind(type.kind) == kind }
        }
        return false
    }

    // Whether an alternative before the first one of `kind` that reads a bare word (an anchored Text or Tag, a message set)
    // could take the word first, since a bare word takes the first alternative in source order that reads it
    // (specs/Schemas.md#block-documents): a schema with a block form whose head words contain the word, which reading the
    // lone word back would give its record, or a dependent type, whose types the document selects (conservative, as for
    // lone words in blockOf). An anchor under `when` takes a bare word only where the clause applies, so the value keeps its
    // explicit form everywhere.
    private static func takenAsLeaf(_ types: [GesResolvedType], _ word: String, _ kind: GesSchemaTypeKind) -> Bool {
        for type in types {
            if type.kind == kind && (kind == .handlerSet || type.takesName) { return !type.when.isEmpty }
            if type.kind == .reference, let words = type.reference?.headWords, words.contains(word) { return true }
            if type.kind == .dependent { return true }
        }
        return false
    }

    private static func has(_ types: [GesResolvedType], _ kind: GesSchemaTypeKind) -> Bool { types.contains { $0.kind == kind } }

    // Whether an alternative of that kind depends on an anchor, so that it reads a bare word.
    private static func anchored(_ types: [GesResolvedType], _ kind: GesSchemaTypeKind) -> Bool { types.contains { $0.kind == kind && $0.takesName } }

    // The schema of a record value, when its types hold exactly one record and it has that name (any name for a Map).
    private static func recordOf(_ types: [GesResolvedType]?, _ typeName: String?) -> GesResolvedDeclaration? {
        guard let types else { return nil }
        var found: GesResolvedDeclaration?
        for type in types where type.kind == .reference {
            if found != nil { return nil }
            found = type.reference
        }
        guard let found, typeName.map({ GesText.scalarEqual(found.name, $0) }) ?? true else { return nil }
        return found
    }

    // The schema a record value is written as a Map of (specs/Documents.md#recommended-layout), or nil. Beside another
    // alternative that takes a Map, such as `:Map` or `:Flags`, a Map is one of the schema only where the schema is the first
    // that holds it, and a Record is written as a Map only where no alternative before its schema holds that Map.
    private static func mapOf(_ value: GesValue, _ names: GesSchemaSet.Names?, _ types: [GesResolvedType]?) -> GesResolvedDeclaration? {
        let name = value.customTypeName
        guard let schema = recordOf(types, name), let names, let types, types.count > 1, GesSchemaValues.takesMapInSeveral(types) else { return recordOf(types, name) }
        let map = name == nil ? value : GesValue.map(stored(value.asMap!, schema))
        for type in types {
            if type.kind == .reference && type.reference === schema {
                if name != nil || GesSchemaValueCheck.holds(type, map, names) { return schema }
            } else if GesSchemaValues.takesMap(type) && GesSchemaValueCheck.holds(type, map, names) {
                return nil
            }
        }
        return schema
    }

    // The fields a document writes of a record: all but the computed ones.
    private static func stored(_ map: GesValueMap, _ schema: GesResolvedDeclaration) -> GesValueMap {
        if schema.computed.isEmpty { return map }
        let kept = (0..<map.length).filter { !isComputed(schema, map.key(at: $0)) }
        return GesValueMap(keys: kept.map(map.key(at:)), values: kept.map(map.value(at:)))
    }

    // The types of a List's elements, when its types hold exactly one List.
    private static func elements(_ types: [GesResolvedType]?) -> [GesResolvedType]? {
        guard let types else { return nil }
        var found: [GesResolvedType]?
        var seen = false
        for type in types where type.kind == .list {
            if seen { return nil }
            seen = true
            found = type.element
        }
        return found
    }

    // The entries of a Map in the order of its syntax node, each with the node of its value: first the keys the text
    // wrote, in their order, then any other entry (a schema default) in Map order. Without a Map node, Map order. The
    // computed fields of `record`, the schema whose fields the Map holds, are left out: a document never writes them
    // (specs/Schemas.md#computed-fields), and reading rejects one.
    private static func order(_ map: GesValueMap, _ node: GesDocumentNode?, _ record: GesResolvedDeclaration? = nil) -> EntryOrder {
        let computes = record?.computed.isEmpty == false
        var fields: (keys: [String], values: [GesDocumentNode], handleKeys: [Bool])?
        if case .map(let keys, let values, _, _, let handleKeys) = node { fields = (keys, values, handleKeys) }
        if !computes && fields == nil { return EntryOrder(count: map.length, entries: nil) }
        var order: [(index: Int, node: GesDocumentNode?)] = []
        order.reserveCapacity(map.length)
        var used = [Bool](repeating: false, count: map.length)
        if computes {
            for index in 0..<map.length { used[index] = isComputed(record, map.key(at: index)) }
        }
        if let fields {
            for (position, key) in fields.keys.enumerated() {
                let index = position < fields.handleKeys.count && fields.handleKeys[position] ? (try? GesHandle(parsing: key)).flatMap { map.indexOfHandle($0) } : map.indexOfKey(key)
                guard let index, !used[index] else { continue }
                used[index] = true
                order.append((index, fields.values[position]))
            }
        }
        for index in 0..<map.length where !used[index] { order.append((index, nil)) }
        return EntryOrder(count: order.count, entries: order)
    }

    // The entries of a Map to write, in order; without a list all of them in Map order, which needs no storage.
    private struct EntryOrder: Sequence, IteratorProtocol {
        let count: Int
        var entries: [(index: Int, node: GesDocumentNode?)]?
        private var position = 0

        init(count: Int, entries: [(index: Int, node: GesDocumentNode?)]?) {
            self.count = count
            self.entries = entries
        }

        var isEmpty: Bool { count == 0 }

        mutating func next() -> (index: Int, node: GesDocumentNode?)? {
            if position == count { return nil }
            defer { position += 1 }
            return entries?[position] ?? (position, nil)
        }
    }

    // Whether a key names a computed field of the schema.
    static func isComputed(_ record: GesResolvedDeclaration?, _ key: String) -> Bool {
        record?.computed.contains { GesText.scalarEqual($0.name, key) } == true
    }

    // The node of a List element, when the node is a List of the same length.
    private static func element(_ node: GesDocumentNode?, _ index: Int, _ length: Int) -> GesDocumentNode? {
        guard case .list(let items, _) = node, items.count == length else { return nil }
        return items[index]
    }

    // The field Map node of a record: a Map read as the record, the Map of an explicit `:Record(...)` form, or the Map a block
    // or lone word spells for the record's schema, whose entries follow the block's parts.
    private static func recordNode(_ node: GesDocumentNode?, _ schema: GesResolvedDeclaration?) -> GesDocumentNode? {
        switch node {
        case .map: return node
        case .form("record", _, let arguments, _, _) where arguments.count == 2:
            if case .map = arguments[1] { return arguments[1] }
            return nil
        case .block(let block) where schema?.headWords != nil: return try? GesSchemaBlocks.record(block.head, block, offset: block.offset, schema!)
        case .name(_, let name, _, _, let offset) where schema?.headWords != nil: return try? GesSchemaBlocks.record(name, nil, offset: offset, schema!)
        default: return nil
        }
    }

    // The types of a schema's field; nil for a name it does not declare. The search goes on behind the last field found in the
    // canonical order, in which Maps hold their keys, so that the entries of a record mostly find theirs at once.
    static func fieldTypes(_ record: GesResolvedDeclaration, _ name: String, _ next: inout Int) -> [GesResolvedType]? {
        let count = record.fields.count
        for step in 0..<count {
            var position = next + step
            if position >= count { position -= count }
            let index = record.canonicalFieldOrder[position]
            if !GesText.scalarEqual(record.fields[index].name, name) { continue }
            next = position + 1 == count ? 0 : position + 1
            return record.fields[index].alternatives
        }
        return nil
    }

    // The types of a Map entry's value: a field of the record the Map holds, or the value of a handle Map.
    private static func entryTypes(_ map: GesValueMap, _ index: Int, _ record: GesResolvedDeclaration?, _ types: [GesResolvedType]?, _ next: inout Int) -> [GesResolvedType]? {
        if let record { return fieldTypes(record, map.key(at: index), &next) }
        guard let types, map.handleKey(at: index) != nil else { return nil }
        var found: [GesResolvedType]?
        var seen = false
        for type in types where type.kind == .map && type.handle != nil {
            if seen { return nil }
            seen = true
            found = type.element
        }
        return found
    }

    // The key of a Map entry and its colon; a handle key is written in its text form.
    private static func writeKey(_ output: inout Output, _ map: GesValueMap, _ index: Int) {
        let key = map.key(at: index)
        if index >= map.textCount || GesText.isLowerName(key) { output += key } else { output.appendQuoted(key) }
        output.literal(": ")
    }

    // Writes a scalar quantity with the exact prefixed spelling whose magnitude is closest to [1, 1000).
    private static func quantity(_ value: GesValue) -> String {
        let base = value.toText
        let number = value.kind == .integer ? String(value.integerValue!) : GesNumber.format(value.floatValue!)
        guard let (negative, digits, exponent) = decompose(number) else { return base }
        let lead = digits.count - 1 + exponent
        var best: (text: String, exponent: Int)?
        var distance = Self.distance(lead)
        for suffix in GesQuantityUnit.suffixes where suffix.unit == value.unit && suffix.factor == 1 && suffix.exponent != 0 {
            let candidate = Self.distance(lead - suffix.exponent)
            if candidate < distance {
                distance = candidate
                best = (suffix.text, suffix.exponent)
            }
        }
        guard let best else { return base }
        let text = decimal(negative, digits, exponent - best.exponent) + best.text
        guard let read = GesTextNumberCast.read(text, allowGrouping: false), read.kind == value.kind, read.unit == value.unit,
            value.kind == .integer ? read.integerValue == value.integerValue : read.floatValue!.bitPattern == value.floatValue!.bitPattern
        else { return base }
        return text
    }

    // Distance of a decimal leading-digit exponent from the magnitude interval [1, 1000).
    private static func distance(_ lead: Int) -> Int { lead < 0 ? -lead : lead > 2 ? lead - 2 : 0 }

    // Splits finite numeric text into sign, significant digits without leading or trailing zeros, and the exponent
    // of the last digit. Zero and infinities have no digits.
    private static func decompose(_ text: String) -> (Bool, [Character], Int)? {
        var body = Substring(text)
        let negative = body.hasPrefix("-")
        if negative { body = body.dropFirst() }
        var exponent = 0
        if let mark = body.firstIndex(where: { $0 == "e" || $0 == "E" }) {
            guard let value = Int(body[body.index(after: mark)...]) else { return nil }
            exponent = value
            body = body[..<mark]
        }
        var characters = Array(body)
        if let point = characters.firstIndex(of: ".") {
            exponent -= characters.count - point - 1
            characters.remove(at: point)
        }
        let start = characters.firstIndex(where: { $0 != "0" }) ?? characters.count
        var digits = Array(characters[start...])
        while digits.last == "0" {
            digits.removeLast()
            exponent += 1
        }
        guard !digits.isEmpty, digits.allSatisfy({ $0.isASCII && $0.isNumber }) else { return nil }
        return (negative, digits, exponent)
    }

    private static func decimal(_ negative: Bool, _ digits: [Character], _ exponent: Int) -> String {
        var output = negative ? "-" : ""
        let lead = digits.count - 1 + exponent
        if lead < -6 || lead >= 21 {
            output.append(digits[0])
            if digits.count > 1 { output += "." + String(digits[1...]) }
            return output + "e" + String(lead)
        }
        if exponent >= 0 { return output + String(digits) + String(repeating: "0", count: exponent) }
        let point = digits.count + exponent
        if point > 0 { return output + String(digits[..<point]) + "." + String(digits[point...]) }
        return output + "0." + String(repeating: "0", count: -point) + String(digits)
    }
}
