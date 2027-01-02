// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// What a document asks of other store entries: names of entries of a List there (specs/Schemas.md#names-in-another-entry),
// `name in h.l` and `covering h.l by ...`, and the rule an entry passes (specs/Schemas.md#restricted-handles), `@X in :P`. The
// check of a document only collects where they stand, without choosing an alternative by them; reading a store compares them once
// every entry is checked, because entries may name each other in a circle.
extension GesSchemaDocumentCheck {
    typealias Written = (keys: [String], values: [GesDocumentNode], offsets: [Int], start: Int)

    // The entry a handle names, or nil for one that is missing, failed its own check or has no known store, which is not compared.
    typealias EntryLookup = (_ handle: String) -> GesSchemaNamedEntry?

    // What an entry declares in a List: the key of each List entry in order with whether `unless b` lets it be left out, and
    // whether the keys are Tags.
    struct EntryNames {
        let handle: String
        let keys: [(name: String, optional: Bool)]
        let tags: Bool
        let origin: GesSourceLocation?

        func shown(_ name: String) -> String { tags ? "#" + name : name }

        // The place of the first List entry with that key.
        func index(of name: String) -> Int? { keys.firstIndex { GesText.scalarEqual($0.name, name) } }
    }

    // A clause on a value the document holds, the text of a name or the elements of a List, or on a field it leaves out, with
    // neither, where `start` is the record or the `nothing`, with the place of the value and that of its field in the
    // schema.
    struct EntryClause {
        let type: GesResolvedType
        let frame: Frame
        let text: String?
        let list: (items: [GesDocumentNode], offsets: [Int])?
        let start: Int
        let path: String
        let place: GesUnionChoices
        let order: Int
    }

    // What an element of a covering List names: the key it gives, or none, and where that stands.
    struct EntryKey {
        let text: String?
        let start: Int
        let path: String
        var tag = false

        var shown: String { (tag ? "#" : "") + (text ?? "") }
    }

    func collect(_ type: GesResolvedType, _ start: Int, text: String? = nil, list: (items: [GesDocumentNode], offsets: [Int])? = nil) {
        let frame = attempts.frame!
        attempts.entryClauses.append(
            EntryClause(
                type: type,
                frame: frame,
                text: text,
                list: list,
                start: start,
                path: attempts.path,
                place: attempts.place(),
                order: GesSchemaRules.index(of: frame.current, in: frame.schema.fields)!
            )
        )
    }

    // A field left out: a covering List without elements, or the first name under `or first`.
    func collectAbsent(_ type: GesResolvedType, _ field: String, _ start: Int) {
        let frame = attempts.frame!
        attempts.entryClauses.append(
            EntryClause(
                type: type,
                frame: frame,
                text: nil,
                list: nil,
                start: start,
                path: Self.join(attempts.path, field),
                place: attempts.place().field(field),
                order: GesSchemaRules.index(of: field, in: frame.schema.fields)!
            )
        )
    }

    // Every name that does not fit the entry it is meant for, with the location of that entry.
    func checkEntries(_ syntax: GesDocumentSyntax, _ entry: EntryLookup) -> [(error: GesDocumentError, entry: GesSourceLocation?)] {
        // Errors at one position follow the fields of their record.
        let clauses = attempts.entryClauses
        let order = clauses.indices.sorted { clauses[$0].order != clauses[$1].order ? clauses[$0].order < clauses[$1].order : $0 < $1 }
        var errors: [(error: GesDocumentError, entry: GesSourceLocation?)] = []
        for index in order {
            let clause = clauses[index]
            let found = clause.type.within != nil ? entryWithin(clause, entry) : clause.type.anchor == .covering ? coveringEntry(clause, entry) : nameInEntry(clause, entry)
            for (failure, origin) in found { errors.append((Self.error(syntax, failure), origin)) }
        }
        return errors
    }

    // `@X in :P`: the entry the handle names passes the rule of the filtered projection P.
    private func entryWithin(_ clause: EntryClause, _ entry: EntryLookup) -> [(Failure, GesSourceLocation?)] {
        let projection = clause.type.within!
        guard !isWhenOpen(clause.type, clause.frame), applies(clause.type, clause.frame), let named = entry(clause.text!), !named.isWithin(projection) else { return [] }
        return [(fail(Self.invalidEntry, clause.start, path: clause.path, detail: "\(named.handle) is no :\(projection.name)"), named.origin)]
    }

    private func names(_ handle: String, _ type: GesResolvedHandle, _ list: GesSchemaEntryListSyntax, _ entry: EntryLookup) -> EntryNames? {
        guard let named = entry(handle) else { return nil }
        let (names, tags) = named.declaredNames(type, list)
        return EntryNames(handle: named.handle, keys: names, tags: tags, origin: named.origin)
    }

    // `name in h.l`: a key of the List l in the entry h names; one left out under `or first` is the first, which must exist.
    private func nameInEntry(_ clause: EntryClause, _ entry: EntryLookup) -> [(Failure, GesSourceLocation?)] {
        if isWhenOpen(clause.type, clause.frame) || !applies(clause.type, clause.frame) { return [] }
        let (handle, isHeld, type) = handleOf(clause.type.anchorName, clause.frame)
        if !isHeld {
            guard let text = clause.text else { return [] }
            return [(nameless(clause.type, EntryKey(text: text, start: clause.start, path: clause.path, tag: clause.type.kind == .tag), true), nil)]
        }
        guard let handle, let names = names(handle.text, type!, clause.type.entryList!, entry) else { return [] }
        let declared = clause.text.map { names.index(of: $0) != nil } ?? !names.keys.isEmpty
        return declared ? [] : [(undeclared(clause.type, names, clause.text, clause.start, clause.path), names.origin)]
    }

    // `covering h.l by ...`: each element names a key of the List l in the entry h names, each key once, and each that is not
    // left to the entry by `unless b` is named.
    private func coveringEntry(_ clause: EntryClause, _ entry: EntryLookup) -> [(Failure, GesSourceLocation?)] {
        if isWhenOpen(clause.type, clause.frame) { return [] }
        let (given, hides) = keys(clause)
        let applies = applies(clause.type, clause.frame)
        let (handle, isHeld, type) = handleOf(clause.type.anchorName, clause.frame)
        if !applies || !isHeld {
            // An element without a key is fine where there is nothing to name.
            return given.filter { $0.text != nil }.map { (nameless(clause.type, $0, applies), nil) }
        }
        // A value other than a handle names its entry only when the program runs.
        guard let handle, let names = names(handle.text, type!, clause.type.entryList!, entry) else { return [] }
        var errors: [(Failure, GesSourceLocation?)] = []
        var seen: Set<Int> = []
        var first = false
        for key in given {
            var text = key.text
            if text == nil {
                // All elements without a key stand for the first one, once.
                if first || !clause.type.orFirst { continue }
                first = true
                text = names.keys.first?.name
            }
            if let text, let index = names.index(of: text) {
                if !seen.insert(index).inserted {
                    errors.append((fail(Self.duplicateArgument, key.start, path: key.path, detail: "'\(names.shown(text))' of \(names.handle) is given already"), names.origin))
                }
            } else {
                errors.append((undeclared(clause.type, names, text, key.start, key.path), names.origin))
            }
        }
        if hides { return errors }
        for (name, optional) in names.keys where !optional && seen.insert(names.index(of: name)!).inserted {
            let detail = "\(names.handle) needs '\(names.shown(name))' of '\(clause.type.entryList!.list)'"
            errors.append((fail(Self.missingArgument, handle.start, path: clause.path, detail: detail), names.origin))
        }
        return errors
    }

    // A name where the clause does not apply or its handle is absent, so that it names nothing.
    private func nameless(_ type: GesResolvedType, _ key: EntryKey, _ applies: Bool) -> Failure {
        let tags = type.whenTags.map { "#" + $0.tag }.joined(separator: " or ")
        let why = applies ? ", but the document gives '\(type.anchorName)' no value" : ", which only a record whose '\(type.when)' is \(tags) does"
        return fail(Self.missingAnchor, key.start, path: key.path, detail: "'\(key.shown)' names an entry of '\(type.entryList!.list)'" + why)
    }

    private func undeclared(_ type: GesResolvedType, _ entry: EntryNames, _ text: String?, _ start: Int, _ path: String) -> Failure {
        let listed = 8
        var names = entry.keys.prefix(listed).map { entry.shown($0.name) }
        if entry.keys.count > listed { names.append("...") }
        let declared = names.isEmpty ? "" : " (\(names.joined(separator: ", ")))"
        let missing = text.map { "'\(entry.shown($0))'" } ?? "first name"
        return fail(Self.unknownName, start, path: path, detail: "\(entry.handle) declares no \(missing) in '\(type.entryList!.list)'\(declared)")
    }

    // The handle that the nearest field h holds with where it starts, whether the document gives h a value, and h's handle type.
    // The handle is nil for a value of another alternative, whose entry is known only when the program runs.
    private func handleOf(_ name: String, _ frame: Frame) -> (handle: (text: String, start: Int)?, isHeld: Bool, type: GesResolvedHandle?) {
        var next: Frame? = frame
        while let frame = next {
            next = frame.outer
            guard let field = frame.schema.declared.first(where: { $0.name == name }) else { continue }
            if isOpen(frame.written, frame.schema, name) { return (nil, true, nil) }
            guard let (value, start) = held(frame.written, frame.schema, name).value else { return (nil, false, nil) }
            guard case .handle(let text, _, _) = value else { return (nil, true, nil) }
            return ((text, start), true, field.alternatives.first { $0.kind == .handle }!.handle)
        }
        return (nil, false, nil)
    }

    // The value a field holds with where it starts: the one written, one its default takes from a sibling, or its literal default;
    // none when it is left out or holds nothing.
    func held(_ written: Written, _ schema: GesResolvedDeclaration, _ name: String) -> (value: (node: GesDocumentNode, start: Int)?, standing: GesResolvedDefault?) {
        var name = name
        while true {
            if let index = written.keys.firstIndex(of: name) {
                let start = written.offsets[index]
                let value = given(written.values[index], start)
                return (value == .nothing ? nil : (value, start), nil)
            }
            guard let standing = schema.fields.first(where: { $0.name == name })?.defaultValue else { return (nil, nil) }
            if standing.kind != .field { return (nil, standing) }
            name = standing.name
        }
    }

    // The text of a Text or Tag a field holds, written or by default.
    func text(of held: (value: (node: GesDocumentNode, start: Int)?, standing: GesResolvedDefault?)) -> String? {
        if let value = held.value {
            switch value.node {
            case .text(let text), .tag(let text): return text
            default: return nil
            }
        }
        guard let standing = held.standing, standing.kind == .text || standing.kind == .tag else { return nil }
        return standing.name
    }

    // What each element of a covering List names. `hides` is for a List in which an error may hide a name.
    private func keys(_ clause: EntryClause) -> (keys: [EntryKey], hides: Bool) {
        guard let (items, offsets) = clause.list else { return ([], false) }
        let element = clause.type.element!
        let by = clause.type.entryList!
        let path = clause.path + "[]"
        var hides = isBroken(clause.start)
        var found: [EntryKey] = []
        for index in items.indices {
            let start = offsets[index]
            let none = EntryKey(text: nil, start: start, path: path)
            guard let schema = entrySchema(items[index], start, element, clause.place.findElement(index)),
                case let record = entryRecord(items[index], start, schema),
                case .map(let keys, let values, _, let valueOffsets, _)? = GesSchemaDocument.entries(record)
            else {
                if findings == nil { found.append(none) } else { hides = true }
                continue
            }
            let fields: Written = (keys, values, valueOffsets, GesSchemaDocument.entriesStart(record, start))
            if isOpen(fields, schema, by.by) {
                hides = true
                continue
            }
            var name = by.by
            if !by.byTags.isEmpty {
                guard let tag = text(of: held(fields, schema, by.by)), let pair = by.byTags.first(where: { $0.tag == tag }) else {
                    found.append(none)
                    continue
                }
                name = pair.field
                if isOpen(fields, schema, name) {
                    hides = true
                    continue
                }
            }
            let held = held(fields, schema, name)
            guard let text = text(of: held) else {
                found.append(none)
                continue
            }
            var tag = held.standing?.kind == .tag
            if case .tag? = held.value?.node { tag = true }
            found.append(EntryKey(text: text, start: held.value?.start ?? start, path: Self.join(path, name), tag: tag))
        }
        return (found, hides)
    }
}
