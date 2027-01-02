// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The document side of dependent fields (specs/Schemas.md#dependent-fields): a value checks against what its anchor holds in
// the document. An anchor is the nearest record, from the value's own outward, whose schema declares the named field.
extension GesSchemaDocumentCheck {
    static let missingAnchor = "document.missingAnchor"
    static let unnamedParameter = "document.unnamedParameter"
    static let missingArgument = "document.missingArgument"
    static let duplicateArgument = "document.duplicateArgument"
    static let duplicateName = "document.duplicateName"
    static let ambiguousName = "document.ambiguousName"
    static let ambiguousUnion = "document.ambiguousUnion"
    static let invalidEntry = "document.invalidEntry"

    // A record being checked, inside the records that enclose it, as many steps from the checked root as `depth`: the values of its fields checked so far
    // with where they start, and what each of its path, name and argument fields selects.
    final class Frame {
        let schema: GesResolvedDeclaration
        let outer: Frame?
        // Both in one word, because every record checked has a frame.
        let depth: Int32
        // Where the value being checked starts.
        var currentStart: Int32 = -1
        // The record as written: its labels, their values, where each starts and where the record does.
        let written: Written
        var values: [String: (node: GesDocumentNode, start: Int)] = [:]
        var selected: [String: Selection] = [:]
        // The field being checked and its value.
        var current = ""
        var currentValue: GesDocumentNode?
        // Whether the value is checked against types an anchor selects, so that a `when` of theirs does not read this record.
        var foreign = false

        init(_ written: Written, _ schema: GesResolvedDeclaration, _ outer: Frame?, _ depth: Int) {
            self.written = written
            self.schema = schema
            self.outer = outer
            self.depth = Int32(depth)
        }
    }

    // What a path, name or argument selects: the union a `type at` value checks against, the record type a path continues
    // in, nil when it ends there, and the Vector, Point, Box or Disc type whose parts a path continues in.
    struct Selection {
        let types: [GesResolvedType]
        let schema: GesResolvedDeclaration?
        var spatial: GesResolvedType? = nil
        // A name that failed its check selects nothing until the failure is reported: a `type at` value takes anything there.
        var failed = false

        static var failure: Selection { Selection(types: [], schema: nil, failed: true) }
    }

    // An entry of a root list: a name, a type value and where its name stands.
    private struct RootEntry {
        let name: String
        // Nil where nobody knows it.
        let type: String?
        let start: Int
    }

    // The record a path starts in, or none; nobody knows it where it is `open`.
    private enum PathStart {
        case open
        case record(GesResolvedDeclaration?)
    }

    func attemptOf(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int, _ place: GesUnionChoices) -> Attempt {
        Attempt(type: ObjectIdentifier(type), value: value, start: start, place: place, context: facts.isContextual(type) ? attempts.frame : nil)
    }

    // The entries of a record in the order they are checked: a field after the fields of the record its anchors name.
    func ordered(_ keys: [String], _ schema: GesResolvedDeclaration) -> [Int] {
        guard let ranks = facts.ranks(of: schema) else { return Array(keys.indices) }
        let rankOf = keys.map { ranks[$0] ?? 0 }
        // A stable order: equal ranks keep the document order.
        return keys.indices.sorted { rankOf[$0] != rankOf[$1] ? rankOf[$0] < rankOf[$1] : $0 < $1 }
    }

    // What follows from the schemas alone, so that the checks of a store's entries share it. It holds the schemas and types, so that
    // their identities stay unique.
    final class SchemaFacts {
        private var ranks: [ObjectIdentifier: (schema: GesResolvedDeclaration, ranks: [String: Int]?)] = [:]

        private var contextual: [ObjectIdentifier: (type: GesResolvedType, isContextual: Bool)] = [:]

        // The rank of each field of a schema, nil where all are checked in the order of the document.
        func ranks(of schema: GesResolvedDeclaration) -> [String: Int]? {
            if let known = ranks[ObjectIdentifier(schema)] { return known.ranks }
            var built: [String: Int] = [:]
            for field in schema.fields { _ = GesSchemaDocumentCheck.rank(schema, field, &built) }
            let moved = built.values.contains { $0 > 0 } ? built : nil
            ranks[ObjectIdentifier(schema)] = (schema, moved)
            return moved
        }

        // Whether a type reaches a dependent value, whose answer depends on its record.
        func isContextual(_ type: GesResolvedType) -> Bool {
            if let known = contextual[ObjectIdentifier(type)] { return known.isContextual }
            var visited: [ObjectIdentifier: GesResolvedType] = [:]
            let isContextual = reaches(type, &visited)
            contextual[ObjectIdentifier(type)] = (type, isContextual)
            // Where nothing the type reaches is dependent, neither is what those types reach.
            if !isContextual { for (identity, other) in visited { contextual[identity] = (other, false) } }
            return isContextual
        }

        private func reaches(_ type: GesResolvedType, _ visited: inout [ObjectIdentifier: GesResolvedType]) -> Bool {
            if let known = contextual[ObjectIdentifier(type)] { return known.isContextual }
            if type.anchor != .none || type.kind == .dependent { return true }
            if visited.updateValue(type, forKey: ObjectIdentifier(type)) != nil { return false }
            for element in type.element ?? [] where reaches(element, &visited) { return true }
            guard let fields = type.reference?.fields else { return false }
            for index in fields.indices {
                for alternative in fields[index].alternatives where reaches(alternative, &visited) { return true }
            }
            return false
        }
    }

    private static func rank(_ schema: GesResolvedDeclaration, _ field: GesResolvedField, _ ranks: inout [String: Int]) -> Int {
        if let known = ranks[field.name] { return known }
        ranks[field.name] = 0
        var rank = 0
        var names: [String] = []
        for alternative in field.alternatives { anchors(alternative, &names) }
        for name in names where name != field.name {
            if let anchor = schema.declared.first(where: { $0.name == name }) { rank = max(rank, Self.rank(schema, anchor, &ranks) + 1) }
        }
        ranks[field.name] = rank
        return rank
    }

    // The names a value of the type looks up as anchors in its record: its own, its elements', and those that the dependent
    // fields of a nested record look up outside that record, so an enclosing field comes before a record that depends on it.
    // A relative path continues an enclosing field, which is always outside its own record.
    private static func anchors(_ type: GesResolvedType, _ names: inout [String]) {
        var visited = Set<ObjectIdentifier>()
        anchors(type, &names, &visited)
    }

    private static func anchors(_ type: GesResolvedType, _ names: inout [String], _ visited: inout Set<ObjectIdentifier>) {
        // The handle of a List in another entry is read only once the document is checked.
        if type.anchor != .none && type.entryList == nil { names.append(type.anchorName) }
        if !type.when.isEmpty { names.append(type.when) }
        names.append(contentsOf: type.roots)
        if !type.relativeTo.isEmpty { names.append(type.relativeTo) }
        for element in type.element ?? [] { anchors(element, &names, &visited) }
        guard let reference = type.reference, visited.insert(ObjectIdentifier(reference)).inserted else { return }
        var inner: [String] = []
        for field in reference.fields {
            for alternative in field.alternatives {
                anchors(alternative, &inner, &visited)
                enclosing(alternative, field.name, &names)
            }
        }
        for name in inner where !reference.declared.contains(where: { $0.name == name }) { names.append(name) }
    }

    // The enclosing field a relative path of a field continues: `g` of `relative to enclosing g`, else the field's own name;
    // and the Tag t of `or t (...)`, whose tag may start it.
    private static func enclosing(_ type: GesResolvedType, _ field: String, _ names: inout [String]) {
        if type.relative && type.relativeTo.isEmpty { names.append(type.enclosing.isEmpty ? field : type.enclosing) }
        if !type.enclosingTag.isEmpty { names.append(type.enclosingTag) }
        for element in type.element ?? [] { enclosing(element, field, &names) }
    }

    // The value of the nearest field of that name from the current record outward, with where it starts, its record and
    // the field's types; the value is nil when the document leaves the field out or holds nothing there. For `name in`, a root list is
    // also the anchor of the values inside its own entries while they are checked, so an entry may name any entry of its
    // List, itself included; a path with roots does not see the List it stands in. `isOpen` is for a field of which nobody knows
    // what it holds.
    private func nearest(_ name: String, checking: Bool = false, from: Frame? = nil) -> (value: (node: GesDocumentNode, start: Int)?, frame: Frame?, types: [GesResolvedType], isOpen: Bool) {
        let from = from ?? attempts.frame
        var frame = from
        while let current = frame {
            frame = current.outer
            let declared = current.schema.declared
            guard let index = GesSchemaRules.index(of: name, in: declared) else { continue }
            let types = declared[index].alternatives
            var found = current.values[name]
            if checking, found == nil, current !== from, current.current == name, current.schema.rootLists.contains(name), let checking = current.currentValue {
                found = (checking, Int(current.currentStart))
            }
            guard let written = found else { return (nil, current, types, isOpen(current.written, current.schema, name)) }
            if isUnknown(written.node, written.start) { return (written, current, types, true) }
            let value = given(written.node, written.start)
            return (value == .nothing ? nil : (value, written.start), current, types, false)
        }
        return (nil, nil, [], false)
    }

    // A value as checked: a bare name's given value, a block's record, a form's constructed one.
    func given(_ value: GesDocumentNode, _ start: Int) -> GesDocumentNode {
        if case .name(_, _, _, _, let offset) = value { return attempts.names[offset] ?? value }
        if case .block(let block) = value { return attempts.names[block.offset] ?? value }
        return resolved(value, start)
    }

    // The name or text a node holds: a Text's, a type value's, a handler's or a bare name's; empty for other nodes.
    private static func text(_ node: GesDocumentNode) -> String {
        switch node {
        case .text(let text), .tag(let text), .typeValue(let text): text
        case .handler(let name, _): name
        case .name(_, let name, _, _, _): name
        default: ""
        }
    }

    // The labels of a handler or bare signature; none for other nodes.
    private static func labels(_ node: GesDocumentNode) -> [String] {
        switch node {
        case .handler(_, let labels): labels
        case .name(_, _, let labels, _, _): labels
        default: []
        }
    }

    private func missing(_ anchor: String, _ start: Int, path: String? = nil) -> Failure {
        fail(Self.missingAnchor, start, path: path, detail: "the document gives '\(anchor)' no value")
    }

    // Reports a failure that chooses no alternative: at once outside a union, else when the outermost union has chosen.
    private func later(_ failure: Failure) throws {
        if attempts.trying == 0 { throw failure }
        attempts.later.append(failure)
    }

    // What the nearest field of that name selects: its value's selection, or for a value left out under `or first` the first
    // name's. Nil for none, with whether the document gives the field a value.
    private func selecting(_ name: String) -> (selection: Selection?, given: Bool) {
        let (value, frame, types, isOpen) = nearest(name)
        guard let frame else { return (nil, false) }
        if isOpen { return (.failure, value != nil) }
        if value != nil { return (frame.selected[name], true) }
        for type in types where type.orFirst {
            if isWhenOpen(type, frame) { return (.failure, false) }
            if applies(type, frame) { return (declared(type.anchorName, frame, 0, nil, "").selection ?? .failure, false) }
        }
        return (nil, false)
    }

    // Whether `when t (#a, ...)` holds in a record: its Tag t, written or by default, is a listed tag. Always without the clause.
    func applies(_ type: GesResolvedType, _ frame: Frame) -> Bool {
        if type.when.isEmpty { return true }
        guard let held = text(of: held(frame.written, frame.schema, type.when)) else { return false }
        return type.whenTags.contains { GesText.scalarEqual($0.tag, held) }
    }

    // `type at f` takes the type f selects; `value of t` the type t holds.
    func dependent(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int) throws {
        if type.anchor == .typeAt {
            let (selection, given) = selecting(type.anchorName)
            guard let selection else {
                throw given ? fail(Self.missingAnchor, start, detail: "'\(type.anchorName)' names nothing here") : missing(type.anchorName, start)
            }
            return selection.failed ? unsure() : try foreign(selection.types, value, start)
        }
        let (found, _, _, isOpen) = nearest(type.anchorName)
        if isOpen { return unsure() }
        guard let held = found else { throw missing(type.anchorName, start) }
        try foreign(typesFor(Self.text(held.node)), value, start)
    }

    // Checks a value against the types an anchor selects, which belong to a field of another record.
    private func foreign(_ types: [GesResolvedType], _ value: GesDocumentNode, _ start: Int) throws {
        let frame = attempts.frame!
        let outer = frame.foreign
        frame.foreign = true
        defer { frame.foreign = outer }
        try union(types, value, start)
    }

    // A union with a dependent alternative whose selected types repeat a type name of another alternative, by the rule the schema
    // check applies to fixed alternatives, cannot tell its values apart, whatever value the document writes. A dependent
    // alternative whose anchor gives no type takes no part.
    func ambiguous(_ alternatives: [GesResolvedType], _ start: Int) throws {
        if !alternatives.contains(where: { $0.kind == .dependent }) { return }
        var seen: Set<String> = []
        for alternative in alternatives {
            let types = alternative.kind == .dependent ? selected(alternative) ?? [] : [alternative]
            for type in types where type.kind != .dependent {
                let key = GesFileScope.alternativeKey(type)
                if !seen.insert(key).inserted {
                    let name = key.hasPrefix(":") ? String(key.dropFirst()) : key
                    throw fail(Self.ambiguousUnion, start, detail: "two alternatives of the union are \(name) here, so a value cannot tell them apart")
                }
            }
        }
    }

    // The types a dependent type selects in the document: those `type at f` takes or `value of t` holds; nil without them.
    func selected(_ type: GesResolvedType) -> [GesResolvedType]? {
        if type.anchor == .typeAt { return selecting(type.anchorName).selection?.types }
        let (found, _, _, isOpen) = nearest(type.anchorName)
        guard !isOpen, let held = found, case .typeValue = held.node else { return nil }
        return typesFor(Self.text(held.node))
    }

    // A Text with an anchor: a path, a declared name or an argument label, whose selection a `type at` field takes; a Tag
    // with an anchor: a declared name. `pending` is the error plain reading reports for a bare name.
    func anchored(_ type: GesResolvedType, _ start: Int, _ text: String, pending: GesDocumentDiagnostic? = nil) throws {
        let frame = attempts.frame!
        if type.entryList != nil {
            // Another entry declares the name, which selects no type here.
            frame.selected[frame.current] = nil
            collect(type, start, text: text)
            return
        }
        if type.checksLater && isWhenOpen(type, frame) {
            frame.selected[frame.current] = .failure
            return unsure()
        }
        if type.checksLater && !applies(type, frame) {
            // The value is one of the plain type, which takes no bare name and selects nothing.
            frame.selected[frame.current] = nil
            if let pending { try later(fail(pending.code, pending.start)) }
            return
        }
        let selection: Selection
        switch type.anchor {
        case .path: selection = try path(type, start, text)
        case .name: selection = try declared(type, start, text)
        default: selection = try argument(type, start, text)
        }
        // No clause names an added field, so none continues what one selects.
        if frame.schema.added.contains(where: { $0.name == frame.current }) { return }
        frame.selected[frame.current] = selection
    }

    // A field left out, or holding nothing, under `or first`: the first name its List declares, which must exist. One whose List
    // covers names of another entry covers none.
    func first(_ name: String, _ alternatives: [GesResolvedType], _ start: Int) throws {
        let frame = attempts.frame!
        for type in alternatives where type.readsAbsence {
            if type.entryList != nil {
                collectAbsent(type, name, start)
                continue
            }
            if isWhenOpen(type, frame) || !applies(type, frame) { continue }
            if let failure = declared(type.anchorName, frame, start, nil, Self.join(attempts.path, name)).failure { try later(failure) }
        }
    }

    // The entries of a root list, each a name, a type value and where its name stands. Every alternative of a List of a union
    // keys its entries by a field of the same name, so an entry declares its name whichever alternative it is; its type comes
    // from the `:Type` field of that alternative. `isOpen` is for a List that may declare more names than can be read.
    private func entries(_ list: (node: GesDocumentNode, start: Int), _ field: String, _ types: [GesResolvedType], _ frame: Frame) -> (entries: [RootEntry], isOpen: Bool) {
        var entries: [RootEntry] = []
        var isOpen = isBroken(list.start)
        let element = types[0].element!
        let key = element[0].reference!.fields.first { $0.marker == .key }!.name
        let place = element.count == 1 ? nil : attempts.place(Int(frame.depth)).findField(field)
        guard case .list(let items, let offsets) = resolved(list.node, list.start) else { return (entries, isOpen) }
        for (index, item) in items.enumerated() {
            let schema = entrySchema(item, offsets[index], element, place?.findElement(index))
            let record = schema.map { entryRecord(item, offsets[index], $0) } ?? given(item, offsets[index])
            guard let fields = GesSchemaDocument.entries(record), case .map(let keys, let values, _, let valueOffsets, _) = fields,
                let keyIndex = keys.firstIndex(of: key), !isUnknown(values[keyIndex], valueOffsets[keyIndex])
            else {
                isOpen = isOpen || findings != nil
                continue
            }
            let name = given(values[keyIndex], valueOffsets[keyIndex])
            var type = ""
            var isTypeOpen = false
            // A keyed List that declares only names has no `:Type` field.
            if let schema, let typedField = schema.declared.first(where: { $0.alternatives.count == 1 && $0.alternatives[0].kind == .type }) {
                isTypeOpen = self.isOpen((keys, values, valueOffsets, GesSchemaDocument.entriesStart(record, offsets[index])), schema, typedField.name)
                if let typeIndex = keys.firstIndex(of: typedField.name) {
                    if !isTypeOpen { type = typeText(given(values[typeIndex], valueOffsets[typeIndex]), typedField.alternatives[0]) }
                    // A value that names no type of the field is an error there, which an entry not checked yet has not shown.
                    if findings != nil && (type.isEmpty || Self.typeValueFailure(typedField.alternatives[0], names, type) != nil) { isTypeOpen = true }
                }
            }
            // An entry that could not be read whole may be another alternative.
            if element.count > 1 && isBroken(GesSchemaDocument.entriesStart(record, offsets[index])) { isTypeOpen = true }
            entries.append(RootEntry(name: Self.text(name), type: isTypeOpen ? nil : type, start: valueOffsets[keyIndex]))
        }
        return (entries, isOpen)
    }

    // The schema an entry of a keyed List is: the only one, else the alternative the check chose for the entry at its
    // place; an entry not checked yet is the alternative its head word names when it is a block or lone word, else the first
    // that declares each of its labels and whose required fields it gives. Nil for none.
    func entrySchema(_ item: GesDocumentNode, _ start: Int, _ element: [GesResolvedType], _ place: GesUnionChoices?) -> GesResolvedDeclaration? {
        if element.count == 1 { return element[0].reference }
        if let chosen = place?.chosen(element) { return chosen.reference }
        let given = given(item, start)
        switch given {
        case .block(let block): return GesSchemaBlocks.alternative(element, block.head).alternative?.reference
        case .name(let form, let name, _, _, _) where form == .word: return GesSchemaBlocks.alternative(element, name).alternative?.reference
        default: break
        }
        guard let fields = GesSchemaDocument.entries(given), case .map(let keys, _, _, _, _) = fields else { return nil }
        for alternative in element {
            let schema = alternative.reference!
            if keys.allSatisfy({ key in schema.fields.contains { $0.name == key } }) && schema.fields.allSatisfy({ !GesSchemaRules.required($0) || keys.contains($0.name) }) {
                return schema
            }
        }
        return nil
    }

    // The type value of an entry's `:Type` field; one written bare in an entry not checked yet counts when the field takes it.
    private func typeText(_ type: GesDocumentNode, _ field: GesResolvedType) -> String {
        switch type {
        case .typeValue(let text): text
        case .name(let form, let name, _, _, _) where form == .type && Self.typeValueFailure(field, names, name) == nil: name
        default: ""
        }
    }

    // An entry as checked; one that a block or a lone word spells and that is not checked yet, because a value inside the List
    // looks it up, is read as the record it spells.
    func entryRecord(_ item: GesDocumentNode, _ start: Int, _ schema: GesResolvedDeclaration) -> GesDocumentNode {
        let given = given(item, start)
        guard schema.headWords != nil else { return given }
        let head: String
        let block: GesDocumentNode.Block?
        let offset: Int
        switch given {
        case .block(let spelled):
            (head, block, offset) = (spelled.head, spelled, spelled.offset)
        case .name(let form, let name, _, _, let at) where form == .word:
            (head, block, offset) = (name, nil, at)
        default:
            return given
        }
        let key = SpelledKey(offset: offset, schema: ObjectIdentifier(schema))
        if let known = attempts.spelled[key] { return known }
        if attempts.unspelled.contains(key) { return given }
        // The spelling depends only on the entry and the schema, so the check of the entry later takes the same record; one that
        // spells none is kept apart, and that check reports its error itself.
        guard let record = try? GesSchemaBlocks.record(head, block, offset: offset, schema) else {
            attempts.unspelled.insert(key)
            return given
        }
        attempts.spelled[key] = record
        return record
    }

    // Each entry of a root list declares a name of its own.
    func declaresNames(_ field: String, _ types: [GesResolvedType], _ list: GesDocumentNode, _ start: Int) throws {
        var seen: Set<String> = []
        for entry in entries((list, start), field, types, attempts.frame!).entries where !seen.insert(entry.name).inserted {
            try part { throw fail(Self.duplicateName, entry.start, detail: "'\(entry.name)' is declared twice") }
        }
    }

    // `name in r`: a name an entry of the root list r declares. With `or first` or `when` a failure chooses no alternative.
    private func declared(_ type: GesResolvedType, _ start: Int, _ text: String) throws -> Selection {
        let (selection, failure) = declared(type.anchorName, attempts.frame!, start, text, attempts.path)
        guard let failure else {
            if selection!.failed { unsure() }
            return selection!
        }
        if !type.checksLater { throw failure }
        try later(failure)
        return .failure
    }

    // What the entry of that name, or the first entry without one, selects in the List an anchor names, seen from a record; nil
    // with the failure at the start and path when the document has no such entry.
    private func declared(_ anchor: String, _ from: Frame, _ start: Int, _ text: String?, _ path: String) -> (selection: Selection?, failure: Failure?) {
        let (list, frame, types, isOpen) = nearest(anchor, checking: true, from: from)
        if isOpen { return (.failure, nil) }
        guard let list else { return (nil, missing(anchor, start, path: path)) }
        let (entries, hides) = entries(list, anchor, types, frame!)
        let found = text == nil ? entries.first : entries.first { $0.name == text! }
        // The first name may be that of an entry that cannot be read.
        if hides && (found == nil || text == nil) { return (.failure, nil) }
        if let found { return (found.type.map(typed) ?? .failure, nil) }
        return (nil, fail(Self.unknownName, start, path: path, detail: text == nil ? "'\(anchor)' declares no first name" : "'\(anchor)' declares no '\(text!)'"))
    }

    // `argument of f`: a label of the handler f, which selects that parameter of its message.
    private func argument(_ type: GesResolvedType, _ start: Int, _ text: String) throws -> Selection {
        let (found, _, _, isOpen) = nearest(type.anchorName)
        if isOpen {
            unsure()
            return .failure
        }
        guard let handler = found else { throw missing(type.anchorName, start) }
        let name = Self.text(handler.node)
        if !Self.labels(handler.node).contains(text) { throw fail(Self.unknownName, start, detail: "\(name) has no parameter '\(text)'") }
        if let index = attempts.arguments.lastIndex(where: { $0.anchor == type.anchorName }) { attempts.arguments[index].found.append((text, start)) }
        let parameter = parameter(name, text)
        return Selection(types: parameter?.alternatives ?? [], schema: parameter.flatMap(Self.recordOf))
    }

    // The parameter of a handler's message with that label, when the set declares the message.
    private func parameter(_ message: String, _ label: String) -> GesResolvedField? {
        guard let declaration = names.messageNamed(message), declaration.kind == .message else { return nil }
        return declaration.fields.first { $0.name == label }
    }

    // `:Handler in s`: a signature of the handler set s, whose labels name every parameter.
    func handlerIn(_ type: GesResolvedType, _ name: String, _ labels: [String], _ start: Int) throws {
        let (found, _, _, isOpen) = nearest(type.anchorName)
        if isOpen { return unsure() }
        guard let set = found else { throw missing(type.anchorName, start) }
        var member = false
        if case .handlerSet(let handlers) = set.node {
            member = handlers.contains { Self.text($0) == name && Self.labels($0) == labels }
        }
        if !member { throw fail(Self.unknownName, start, detail: "'\(type.anchorName)' holds no \(name)(\(labels.joined(separator: ", ")))") }
        if labels.contains("_") { throw fail(Self.unnamedParameter, start, detail: "\(name) has a parameter without a name; name it in its message") }
    }

    // A List covering a handler: each of the handler's labels is named by exactly one element.
    func covering(_ type: GesResolvedType, _ items: [GesDocumentNode], _ offsets: [Int], _ start: Int, _ element: [GesResolvedType]) throws {
        let (handler, _, _, isOpen) = nearest(type.anchorName)
        if handler == nil && !isOpen { throw missing(type.anchorName, start) }
        var named: [(label: String, start: Int)] = []
        // Whether an element may name an argument that an error hides.
        var hides = isOpen || isBroken(start)
        var isUnsure = findings?.isUnsure == true
        for (index, item) in items.enumerated() {
            attempts.arguments.append((type.anchorName, []))
            let errors = findings?.errors.count
            findings?.isUnsure = false
            do {
                try part(item, offsets[index]) { try under("[]", index: index) { try union(element, item, offsets[index]) } }
            } catch {
                attempts.arguments.removeLast()
                throw error
            }
            // The alternative that held named its argument last.
            if let last = attempts.arguments.removeLast().found.last {
                named.append(last)
            } else if let findings {
                hides = hides || findings.isUnsure || findings.errors.count > errors!
            }
            isUnsure = isUnsure || findings?.isUnsure == true
        }
        if isUnsure { unsure() }
        if isOpen { return unsure() }
        var seen: Set<String> = []
        for (label, start) in named where !seen.insert(label).inserted { try part { throw fail(Self.duplicateArgument, start, detail: "'\(label)' has an argument already") } }
        for label in Self.labels(handler!.node) where !seen.contains(label) {
            if hides { return unsure() }
            try part { throw fail(Self.missingArgument, start, detail: "'\(label)' has no argument") }
        }
    }

    // A path: field names joined by `.`, from a root's entry, the enclosing path's selection or the anchor's type.
    private func path(_ type: GesResolvedType, _ start: Int, _ text: String) throws -> Selection {
        let segments = text.split(separator: ".", omittingEmptySubsequences: false).map(String.init)
        for segment in segments where !GesText.isLowerName(segment) { throw fail(Self.unknownName, start, detail: "'\(text)' is no path") }
        var root: (type: String, root: String)?
        // Whether nobody knows if a root declares the name, or what it declares it as.
        var isOpen = false
        for name in type.roots {
            let (list, frame, types, isUnknown) = nearest(name)
            isOpen = isOpen || isUnknown
            guard let list, !isUnknown else { continue }
            let (entries, hides) = entries(list, name, types, frame!)
            guard let entry = entries.first(where: { $0.name == segments[0] }) else {
                isOpen = isOpen || hides
                continue
            }
            if let root { throw fail(Self.ambiguousName, start, detail: "'\(segments[0])' is declared by '\(root.root)' and '\(name)'") }
            root = (entry.type ?? "", name)
            isOpen = isOpen || entry.type == nil
        }
        guard !isOpen, case .record(let first) = try self.start(type, start, required: root == nil) else {
            unsure()
            return .failure
        }
        if let found = root {
            if let first, first.fields.contains(where: { $0.name == segments[0] }) || first.computed.contains(where: { $0.name == segments[0] }) {
                throw fail(Self.ambiguousName, start, detail: "'\(segments[0])' is declared by '\(found.root)' and is a field of :\(first.name)")
            }
            var selection = typed(found.type)
            // A path that ends at the root selects its type as a path that ends at a field does: a List of one schema is
            // entered, so `relative to` and `relative to enclosing` continue in its element.
            if segments.count == 1 && selection.schema == nil { selection = Selection(types: selection.types, schema: Self.recordOf(selection.types)) }
            return try walk(selection, segments, 1, start, text)
        }
        guard let first else { throw fail(Self.unknownName, start, detail: "'\(type.anchorName)' has no field '\(segments[0])'") }
        return try walk(Selection(types: [], schema: first), segments, 0, start, text)
    }

    // Follows the segments from a selection through record fields, computed ones read-only, and the parts of a Vector, Point,
    // Box or Disc; only the last may select a List, union, handle or Map. A computed field holds no record to continue in.
    private func walk(_ from: Selection, _ segments: [String], _ first: Int, _ start: Int, _ text: String) throws -> Selection {
        var selection = from
        for index in first..<segments.count {
            let name = segments[index]
            if let spatial = selection.spatial {
                guard let part = Self.part(spatial, name) else { throw fail(Self.unknownName, start, detail: "'\(text)' names no part '\(name)'") }
                selection = Selection(types: [part], schema: nil, spatial: Self.spatialOf(part))
            } else if let schema = selection.schema, let field = schema.fields.first(where: { $0.name == name }) {
                // A path continues only in a record; the field it selects may hold a List of records, which a relative path enters.
                let only = field.alternatives.count == 1 && field.alternatives[0].kind == .reference ? field.alternatives[0].reference : nil
                selection = Selection(
                    types: field.alternatives,
                    schema: index == segments.count - 1 ? Self.recordOf(field) : only,
                    spatial: field.alternatives.count == 1 ? Self.spatialOf(field.alternatives[0]) : nil
                )
            } else if let schema = selection.schema, let computed = schema.computed.first(where: { $0.name == name }) {
                let type = Self.resolvedType(computed.kind, computed.unit, integer: computed.isInteger)
                selection = Selection(types: [type], schema: nil, spatial: Self.spatialOf(type))
            } else {
                throw fail(Self.unknownName, start, detail: "'\(text)' names no field '\(name)'")
            }
        }
        return selection
    }

    // The type itself when a path may continue in its parts: a Vector, Point, Box or Disc.
    private static func spatialOf(_ type: GesResolvedType) -> GesResolvedType? {
        switch type.kind {
        case .vector, .point, .box, .disc: type
        default: nil
        }
    }

    // A part of a spatial type as computed fields read it: x, y and z of a Vector or Point in its unit, lower, upper and center
    // Points and the size Vector of a Box, the center Point and radius of a Disc; nil for no part.
    private static func part(_ spatial: GesResolvedType, _ name: String) -> GesResolvedType? {
        let number: GesSchemaTypeKind = spatial.unit == .none ? .number : .quantity
        let kind: GesSchemaTypeKind? =
            switch (spatial.kind, name) {
            case (.vector, "x"), (.vector, "y"), (.vector, "z"), (.point, "x"), (.point, "y"), (.point, "z"): number
            case (.box, "lower"), (.box, "upper"), (.box, "center"): .point
            case (.box, "size"): .vector
            case (.disc, "center"): .point
            case (.disc, "radius"): number
            default: nil
            }
        return kind.map { resolvedType($0, spatial.unit) }
    }

    // A plain type of a kind and unit, as a computed field or a part of a spatial value has.
    private static func resolvedType(_ kind: GesSchemaTypeKind, _ unit: GesQuantityUnit, integer: Bool = false) -> GesResolvedType {
        GesResolvedType(
            kind: kind,
            unit: unit,
            tags: nil,
            max: nil,
            element: nil,
            constraints: GesResolvedConstraints(integer: integer),
            axes: nil,
            reference: nil,
            referenceName: "",
            offset: 0
        )
    }

    // The record type a path starts in: the selection of the nearest enclosing path of the same field, or of g for `relative to
    // enclosing g`, for a relative path, a sibling's for `relative to` (an optional sibling the document leaves out keeps the
    // anchor's), else the anchor's type; nil when it has no fields. A path that a root starts needs no anchor.
    private func start(_ type: GesResolvedType, _ start: Int, required: Bool) throws -> PathStart {
        let frame = attempts.frame!
        if !type.relativeTo.isEmpty {
            if let sibling = frame.selected[type.relativeTo] {
                if isOpen(sibling) { return .open }
                // A sibling that selects no record gives the path nothing to continue in.
                guard let schema = sibling.schema else { throw fail(Self.unknownName, start, detail: "'\(type.relativeTo)' selects no record that the path could continue in") }
                return .record(schema)
            }
            // An optional sibling that the document leaves out or holds nothing in leaves the path at the anchor, as a plain path
            // starts; a required one that is absent is a missing anchor, and a value that is no path gives none to continue.
            if isOpen(frame.written, frame.schema, type.relativeTo) { return .open }
            let field = frame.schema.declared.first { $0.name == type.relativeTo }!
            let held = frame.values[type.relativeTo].map { given($0.node, $0.start) }
            if let held, held != .nothing {
                throw fail(Self.unknownName, start, detail: "'\(type.relativeTo)' holds no path that the path could continue in")
            }
            if held == nil, GesSchemaRules.required(field) { throw missing(type.relativeTo, start) }
        } else if type.relative {
            let continued = type.enclosing.isEmpty ? frame.current : type.enclosing
            var outer = frame.outer
            while let current = outer {
                // A scalar keeps the start outside it.
                if let enclosing = current.selected[continued] {
                    if isOpen(enclosing) { return .open }
                    if let schema = enclosing.schema { return .record(schema) }
                } else if isBroken(current.written.start), declares(current, continued), !current.written.keys.contains(continued) {
                    return .open
                }
                // A record whose path gives no start may give one by its tag.
                if !type.enclosingTag.isEmpty {
                    if declares(current, type.enclosingTag) && isOpen(current.written, current.schema, type.enclosingTag) { return .open }
                    if let tagged = tagStart(type, current) { return .record(tagged) }
                }
                outer = current.outer
            }
        }
        let (found, _, _, isOpen) = nearest(type.anchorName)
        if isOpen { return .open }
        guard let anchor = found else {
            if required { throw missing(type.anchorName, start) }
            return .record(nil)
        }
        if case .handler(let name, let labels) = anchor.node {
            // An event source reads the parameters of its message.
            if labels.contains("_") { throw fail(Self.unnamedParameter, anchor.start, detail: "\(name) has a parameter without a name") }
            guard let message = names.messageNamed(name), message.kind == .message else { return .record(nil) }
            return .record(message)
        }
        return .record(typed(Self.text(anchor.node)).schema)
    }

    private func isOpen(_ selection: Selection) -> Bool { findings != nil && selection.failed }

    private func declares(_ frame: Frame, _ name: String) -> Bool { GesSchemaRules.index(of: name, in: frame.schema.declared) != nil }

    // The record a listed tag starts a path in when the record of a frame holds it in the Tag of `or t (...)`.
    private func tagStart(_ type: GesResolvedType, _ frame: Frame) -> GesResolvedDeclaration? {
        guard frame.schema.declared.contains(where: { $0.name == type.enclosingTag }), let written = frame.values[type.enclosingTag], case .tag(let held) = given(written.node, written.start) else { return nil }
        return type.tagStarts.first { GesText.scalarEqual($0.tag, held) }?.start
    }

    // The record a field leads into: its schema, or the element schema of its List.
    private static func recordOf(_ field: GesResolvedField) -> GesResolvedDeclaration? {
        recordOf(field.alternatives)
    }

    // The record a type leads into: its schema, or the element schema of its List; a union leads into none.
    private static func recordOf(_ alternatives: [GesResolvedType]) -> GesResolvedDeclaration? {
        guard alternatives.count == 1 else { return nil }
        let only = alternatives[0]
        if only.kind == .reference { return only.reference }
        if only.kind == .list, let element = only.element, element.count == 1, element[0].kind == .reference { return element[0].reference }
        return nil
    }

    // The selection of a type value: the type itself, and the record a path continues in.
    private func typed(_ text: String) -> Selection {
        if text.isEmpty { return Selection(types: [], schema: nil) }
        let types = typesFor(text)
        var schema: GesResolvedDeclaration?
        if types.count == 1 {
            switch types[0].kind {
            case .reference: schema = types[0].reference
            case .handle: schema = types[0].projection ?? types[0].handle?.state
            default: schema = nil
            }
        }
        return Selection(types: types, schema: schema)
    }

    // The schema types a type value names, built once per text: one, or the alternatives of a named type with their
    // constraints.
    private func typesFor(_ text: String) -> [GesResolvedType] {
        if let known = attempts.typeValues[text] { return known }
        let types = typesFor(GesTypeReferenceText.parse(text)!)
        attempts.typeValues[text] = types
        return types
    }

    // A tag set stands for its Tag, a List type for a List of its element's types with its bound.
    private func typesFor(_ reference: GesTypeReferenceParts) -> [GesResolvedType] {
        if reference.category == .custom, let named = names.namedType(reference.name) { return named }
        if reference.category == .custom, let tagSet = names.tagSetNamed(reference.name) { return [tagSet] }
        let type: GesResolvedType
        switch reference.category {
        case .list:
            type = GesResolvedType(
                kind: .list,
                unit: .none,
                tags: nil,
                max: reference.max,
                element: typesFor(reference.element!),
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: nil,
                referenceName: "",
                offset: 0
            )
            type.exact = reference.exact
        case .handle:
            type = GesResolvedType(
                kind: .handle,
                unit: .none,
                tags: nil,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: nil,
                referenceName: reference.name,
                offset: 0
            )
            type.handle = names.handleNamed(reference.name)
            type.projection = reference.projection.flatMap { names.schemaNamed($0) }
        case .custom:
            type = GesResolvedType(
                kind: .reference,
                unit: .none,
                tags: nil,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: names.schemaNamed(reference.name),
                referenceName: reference.name,
                offset: 0
            )
        case .builtIn:
            type = GesResolvedType(
                kind: Self.builtIn(reference.name),
                unit: reference.unit,
                tags: nil,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: nil,
                referenceName: "",
                offset: 0
            )
        }
        return [type]
    }

    private static func builtIn(_ name: String) -> GesSchemaTypeKind {
        switch name {
        case "Boolean": .boolean
        case "Number": .number
        case "Percentage": .percentage
        case "Quantity": .quantity
        case "Vector": .vector
        case "Point": .point
        case "Series": .series
        case "Range": .range
        case "Message": .message
        case "Handler": .handler
        case "HandlerSet": .handlerSet
        case "Tag": .tag
        case "Text": .text
        case "List": .list
        case "Map": .map
        case "Dice": .dice
        case "Bytes": .bytes
        default: GesSchemaTypeNames.kind(name).flatMap { $0.isTemporal ? $0 : nil } ?? .type
        }
    }
}
