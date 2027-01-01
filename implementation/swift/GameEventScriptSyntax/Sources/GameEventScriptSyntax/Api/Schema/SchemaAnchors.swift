// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private typealias Code = GesSchemaDiagnostic

/// What a dependent field needs of the field its constraint names (specs/Schemas.md#dependent-fields).
enum GesAnchorNeedKind {
    case path
    case root
    case name
    case argument
    case handler
    case typeAt
    case covering
    /// `relative` or `relative to enclosing g`: a field of the same name, or g, in an enclosing record, which may be absent.
    case relative
    /// `or t (...)` after `relative to enclosing g`: a Tag field t in the enclosing records, which may be absent; some record
    /// that can enclose a field of the clause holds each listed tag.
    case enclosingTag
    /// `name in h.l` and `covering h.l by ...`: a field with one handle alternative, whose type's state declares the keyed List l.
    case entry

    /// Whether a record around the field may lack the anchor: an enclosing path or Tag that only gives a start where present.
    var isOptional: Bool { self == .relative || self == .enclosingTag }
}

/// A field with a clause of anchors, by its source and place.
struct GesAnchorClause: Hashable {
    private let source: Int
    private let offset: Int

    init(_ field: GesResolvedField) {
        source = field.scope.index
        offset = field.offset
    }
}

/// One anchor a dependent field looks up, where its name stands. Needs compare by identity.
final class GesAnchorNeed {
    let kind: GesAnchorNeedKind
    let name: String
    /// The anchor of a relative path, which the enclosing path must share.
    let pathAnchor: String
    @_spi(Syntax) public let declaration: String
    let offset: Int
    let scope: GesFileScope
    /// The field whose clause it is, by its source and place, so that the clause gives one error.
    let clause: GesAnchorClause
    /// The pairs of an enclosing tag clause and the written clause they come from, whose tags the Tag t of some enclosing
    /// record must be able to hold.
    let tagStarts: [GesResolvedTagStart]
    let tagClause: GesTagClause?
    /// The type with the clause of a name in another entry.
    let entryType: GesResolvedType?

    init(
        kind: GesAnchorNeedKind,
        name: String,
        pathAnchor: String,
        declaration: String,
        offset: Int,
        field: GesResolvedField,
        tagStarts: [GesResolvedTagStart] = [],
        tagClause: GesTagClause? = nil,
        entryType: GesResolvedType? = nil
    ) {
        self.kind = kind
        self.name = name
        self.pathAnchor = pathAnchor
        self.declaration = declaration
        self.offset = offset
        scope = field.scope
        clause = GesAnchorClause(field)
        self.tagStarts = tagStarts
        self.tagClause = tagClause
        self.entryType = entryType
    }
}

/// Checks the anchors of dependent fields. An anchor is looked up in the field's own record and then in the records that
/// enclose it, so each declaration keeps the anchors none of its fields holds, for the records that reach it. A
/// declaration no other one reaches is checked as a root when the set is read, any other when it is bound or checks a
/// document. Each port keeps this order, which decides the first error.
@_spi(Syntax) public enum GesSchemaAnchors {
    private struct Pair: Hashable {
        @_spi(Syntax) public let declaration: ObjectIdentifier
        let need: ObjectIdentifier
    }

    /// `isWhole` tells whether every declaration is known completely; otherwise nobody knows what encloses a record.
    static func check(_ ordered: [GesResolvedDeclaration], isWhole: Bool) {
        // The clauses with an error, none of whose needs is judged any more.
        var broken: Set<GesAnchorClause> = []
        for declaration in ordered { declaration.indexNames() }
        // An abstract schema's fields are checked in the schemas that take them.
        for declaration in ordered { declaration.openAnchors = declaration.isAbstract ? [] : local(declaration, &broken) }
        var tagNeeds: [GesAnchorNeed] = []
        for declaration in ordered {
            for need in declaration.openAnchors where need.kind == .enclosingTag { tagNeeds.append(need) }
        }
        var held: [ObjectIdentifier: Set<String>] = [:]
        var verified: Set<Pair> = []
        var children: [ObjectIdentifier: [GesResolvedDeclaration]] = [:]
        for declaration in ordered { children[ObjectIdentifier(declaration)] = Self.children(declaration) }
        var changed = true
        while changed {
            changed = false
            for declaration in ordered {
                for child in children[ObjectIdentifier(declaration)]! {
                    var index = 0
                    while index < child.openAnchors.count {
                        let need = child.openAnchors[index]
                        index += 1
                        if broken.contains(need.clause) { continue }
                        if !verified.insert(Pair(declaration: ObjectIdentifier(declaration), need: ObjectIdentifier(need))).inserted { continue }
                        if need.kind == .enclosingTag {
                            // Every record that can enclose the field counts, so the Tag t passes on outward.
                            if let tag = find(declaration, need.name) { hold(need, tag, &held) }
                        } else if let field = find(declaration, need.name) {
                            verify(need, field, declaration, &broken)
                            continue
                        } else if declaration.mayHave(need.name) {
                            continue
                        }
                        if !declaration.openAnchors.contains(where: { $0 === need }) {
                            declaration.openAnchors.append(need)
                            changed = true
                        }
                    }
                }
            }
        }
        if !isWhole { return }
        checkHeld(tagNeeds, held, &broken)
        var reached: Set<ObjectIdentifier> = []
        for declaration in ordered {
            for child in children[ObjectIdentifier(declaration)]! where child !== declaration { reached.insert(ObjectIdentifier(child)) }
        }
        for declaration in ordered where !declaration.isAbstract && !reached.contains(ObjectIdentifier(declaration)) {
            for need in declaration.openAnchors where !need.kind.isOptional && broken.insert(need.clause).inserted { need.scope.report(missingAnchor(need, declaration)) }
        }
    }

    /// Whether a declaration's fields still look for an anchor or root list that no field of it holds; a relative path may
    /// start at its anchor instead.
    static func needsEnclosingRecord(_ declaration: GesResolvedDeclaration) -> Bool {
        declaration.openAnchors.contains { !$0.kind.isOptional }
    }

    /// A root has no record around it, so every anchor its fields still look for is missing; a relative path then starts at
    /// its anchor.
    @_spi(Syntax) public static func checkRoot(_ root: GesResolvedDeclaration) throws {
        for need in root.openAnchors where !need.kind.isOptional { throw missingAnchor(need, root) }
    }

    private static func missingAnchor(_ need: GesAnchorNeed, _ root: GesResolvedDeclaration) -> GesSchemaError {
        let what = need.kind == .root ? "root list" : "anchor"
        return need.scope.error(
            Code.unknownName,
            need.offset,
            "The \(what) '\(need.name)' of a field of '\(need.declaration)' is no field of it or of a record that encloses it from the root '\(root.name)'."
        )
    }

    /// The anchors of a declaration's own fields that none of its fields holds; those it holds are verified here.
    private static func local(_ declaration: GesResolvedDeclaration, _ broken: inout Set<GesAnchorClause>) -> [GesAnchorNeed] {
        var needs: [GesAnchorNeed] = []
        for field in declaration.fields {
            do {
                for type in field.alternatives { try collect(declaration, field, type, &needs) }
            } catch {
                broken.insert(GesAnchorClause(field))
                field.scope.report(error)
            }
        }
        var open: [GesAnchorNeed] = []
        for need in needs where !broken.contains(need.clause) {
            // The own record is not enclosing, so a relative path and its Tag look only outward.
            if need.kind.isOptional {
                open.append(need)
            } else if let field = find(declaration, need.name) {
                verify(need, field, declaration, &broken)
            } else if !declaration.mayHave(need.name) {
                open.append(need)
            }
        }
        var cyclic: Set<String> = []
        for field in declaration.fields where !broken.contains(GesAnchorClause(field)) {
            do { try checkRelativeTo(declaration, field, &cyclic) } catch {
                broken.insert(GesAnchorClause(field))
                field.scope.report(error)
            }
        }
        return open
    }

    private static func collect(_ declaration: GesResolvedDeclaration, _ field: GesResolvedField, _ type: GesResolvedType, _ needs: inout [GesAnchorNeed]) throws {
        func need(_ kind: GesAnchorNeedKind, _ name: String, _ offset: Int, _ pathAnchor: String = "") -> GesAnchorNeed {
            GesAnchorNeed(kind: kind, name: name, pathAnchor: pathAnchor, declaration: declaration.name, offset: offset, field: field)
        }

        if !type.when.isEmpty { try checkWhen(declaration, field, type) }
        if type.entryList != nil {
            needs.append(
                GesAnchorNeed(kind: .entry, name: type.anchorName, pathAnchor: "", declaration: declaration.name, offset: type.anchorOffset, field: field, entryType: type)
            )
            for element in type.element ?? [] { try collect(declaration, field, element, &needs) }
            return
        }
        switch type.anchor {
        case .path:
            needs.append(need(.path, type.anchorName, type.anchorOffset))
            for index in type.roots.indices { needs.append(need(.root, type.roots[index], type.rootOffsets[index])) }
            if type.relative && type.relativeTo.isEmpty {
                needs.append(
                    type.enclosing.isEmpty
                        ? need(.relative, field.name, type.anchorOffset, type.anchorName) : need(.relative, type.enclosing, type.enclosingOffset, type.anchorName)
                )
            }
            if !type.enclosingTag.isEmpty {
                needs.append(
                    GesAnchorNeed(
                        kind: .enclosingTag,
                        name: type.enclosingTag,
                        pathAnchor: "",
                        declaration: declaration.name,
                        offset: type.enclosingTagOffset,
                        field: field,
                        tagStarts: type.tagStarts,
                        tagClause: type.tagClause
                    )
                )
            }
        case .name: needs.append(need(.name, type.anchorName, type.anchorOffset))
        case .argument: needs.append(need(.argument, type.anchorName, type.anchorOffset))
        case .handler: needs.append(need(.handler, type.anchorName, type.anchorOffset))
        case .typeAt: needs.append(need(.typeAt, type.anchorName, type.anchorOffset))
        case .valueOf:
            // `value of` reads a sibling's type, never one of an enclosing record.
            guard let sibling = find(declaration, type.anchorName) else {
                throw field.scope.missingField(declaration, type.anchorName, Code.unknownName, type.anchorOffset, "'\(type.anchorName)' is no field of '\(declaration.name)', whose :Type 'value of' reads.")
            }
            if !sibling.alternatives.allSatisfy({ $0.kind == .type }) {
                throw field.scope.error(Code.invalidAnchor, type.anchorOffset, "'\(type.anchorName)' holds no :Type, which 'value of' reads.")
            }
        case .covering:
            needs.append(need(.covering, type.anchorName, type.anchorOffset))
            for element in type.element ?? [] {
                let argument = element.reference?.declared.contains { candidate in
                    candidate.alternatives.contains { $0.anchor == .argument && $0.anchorName == type.anchorName }
                }
                if argument != true {
                    if element.reference?.isIncomplete == true { throw GesSchemaHidden() }
                    throw field.scope.error(
                        Code.invalidAnchor,
                        type.anchorOffset,
                        "Each element of a List covering '\(type.anchorName)' is a schema with an 'argument of \(type.anchorName)' field."
                    )
                }
            }
        case .none: break
        }
        for element in type.element ?? [] { try collect(declaration, field, element, &needs) }
    }

    /// `when t (#a, ...)` reads a closed Tag field of the own record, never one of an enclosing record, which holds each listed
    /// tag.
    private static func checkWhen(_ declaration: GesResolvedDeclaration, _ field: GesResolvedField, _ type: GesResolvedType) throws {
        guard let tag = find(declaration, type.when) else {
            throw field.scope.missingField(declaration, type.when, Code.unknownName, type.whenOffset, "'\(type.when)' is no field of '\(declaration.name)', whose tag 'when' reads.")
        }
        guard tag.alternatives.count == 1, tag.alternatives[0].kind == .tag, let members = tag.alternatives[0].tags else {
            throw field.scope.error(Code.invalidAnchor, type.whenOffset, "'\(type.when)' is not a closed :Tag field, whose tag 'when' reads.")
        }
        for listed in type.whenTags where !members.contains(listed.tag) {
            throw field.scope.error(Code.invalidAnchor, listed.offset, "'\(type.when)' holds no '#\(listed.tag)'.")
        }
    }

    /// `relative to g` reads in the type its sibling path selects, which must share its anchor; such siblings form no cycle. What is wrong
    /// with a sibling is its own error, and a cycle that of its first field; `cyclic` holds the fields of the cycles found.
    private static func checkRelativeTo(_ declaration: GesResolvedDeclaration, _ field: GesResolvedField, _ cyclic: inout Set<String>) throws {
        var current = field
        var seen: Set<String> = [field.name]
        while let path = pathOf(current), !path.relativeTo.isEmpty {
            let isOwn = current.name == field.name
            guard let sibling = find(declaration, path.relativeTo) else {
                if !isOwn { throw GesSchemaHidden() }
                let message = "'\(path.relativeTo)' is no field of '\(declaration.name)', which 'relative to' names."
                throw current.scope.missingField(declaration, path.relativeTo, Code.unknownName, path.relativeToOffset, message)
            }
            guard let other = pathOf(sibling), other.anchorName == path.anchorName else {
                if !isOwn { throw GesSchemaHidden() }
                throw current.scope.error(Code.invalidAnchor, path.relativeToOffset, "'\(path.relativeTo)' is no path in '\(path.anchorName)', which 'relative to' reads in.")
            }
            if !seen.insert(sibling.name).inserted {
                if sibling.name != field.name || cyclic.contains(field.name) { return }
                cyclic.formUnion(seen)
                throw field.scope.error(Code.cycle, pathOf(field)!.relativeToOffset, "The relative paths of '\(field.name)' form a cycle.")
            }
            current = sibling
        }
    }

    /// A List in another entry: the handle field names one handle type with a state schema, which declares the keyed List, and a
    /// covering List names the keys of that List by fields of its elements.
    private static func verifyEntry(_ need: GesAnchorNeed, _ field: GesResolvedField) throws {
        let type = need.entryType!
        let clause = type.entryList!
        let handles = field.alternatives.filter { $0.kind == .handle }
        guard handles.count == 1, let handle = handles[0].handle else {
            throw need.scope.error(Code.invalidAnchor, need.offset, "'\(need.name)' holds no handle of exactly one type, whose entry declares '\(clause.list)'.")
        }
        if handle.isStateBroken { throw GesSchemaHidden() }
        guard let state = handle.state else {
            throw need.scope.error(Code.invalidAnchor, need.offset, "'@\(handle.name)' has no state schema, whose List '\(clause.list)' would declare names.")
        }
        guard let list = find(state, clause.list) else {
            throw need.scope.missingField(state, clause.list, Code.unknownName, clause.listOffset, "'\(clause.list)' is no field of ':\(state.name)', the state of '@\(handle.name)'.")
        }
        if let problem = keyedListProblem(list, typed: false) {
            if holdsIncomplete(list) { throw GesSchemaHidden() }
            throw need.scope.error(Code.invalidRoot, clause.listOffset, "'\(clause.list)' is not a keyed List, whose entries declare names: \(problem).")
        }
        if type.anchor != .covering { return }

        let entries = list.alternatives[0].element!
        let key = entries[0].reference!.fields.first { $0.marker == .key }!.alternatives[0].kind
        let elements = type.element!.compactMap { $0.reference }
        if elements.isEmpty {
            throw need.scope.error(Code.invalidAnchor, clause.byOffset, "No element of a List covering '\(need.name).\(clause.list)' is a schema, whose '\(clause.by)' 'by' reads.")
        }
        if elements.contains(where: { find($0, clause.by) == nil && $0.mayHave(clause.by) }) { throw GesSchemaHidden() }
        if !elements.contains(where: { find($0, clause.by) != nil }) {
            throw need.scope.error(Code.unknownName, clause.byOffset, "'\(clause.by)' is no field of an element, which 'by' reads.")
        }
        if clause.byTags.isEmpty {
            if !type.orFirst && (elements.count < type.element!.count || elements.contains { find($0, clause.by) == nil }) {
                throw need.scope.error(
                    Code.invalidAnchor,
                    clause.byOffset,
                    "Each element of the List is a schema with a field '\(clause.by)'; with 'or first' another one stands for the first name."
                )
            }
            for element in elements {
                if let named = find(element, clause.by) { try checkKey(need, type, named, clause.byOffset, key) }
            }
        } else {
            for element in elements {
                if let tag = find(element, clause.by), tag.alternatives.count != 1 || tag.alternatives[0].kind != .tag || tag.alternatives[0].tags == nil {
                    throw need.scope.error(Code.invalidAnchor, clause.byOffset, "'\(clause.by)' is not a closed :Tag field, whose tag 'by' reads.")
                }
            }
            for (index, pair) in clause.byTags.enumerated() {
                if clause.byTags[..<index].contains(where: { $0.tag == pair.tag }) {
                    throw need.scope.error(Code.invalidAnchor, pair.offset, "Tag '#\(pair.tag)' is listed twice.")
                }
                let held = elements.filter { find($0, clause.by)?.alternatives[0].tags!.contains(pair.tag) == true }
                if held.isEmpty { throw need.scope.error(Code.invalidAnchor, pair.offset, "'\(clause.by)' holds no '#\(pair.tag)'.") }
                for element in held {
                    guard let named = find(element, pair.field) else {
                        throw need.scope.missingField(element, pair.field, Code.unknownName, pair.fieldOffset, "'\(pair.field)' is no field of '\(element.name)', which 'by' reads.")
                    }
                    try checkKey(need, type, named, pair.fieldOffset, key)
                }
            }
        }

        if clause.unless.isEmpty { return }
        for entry in entries {
            let schema = entry.reference!
            guard let optional = find(schema, clause.unless) else {
                throw need.scope.missingField(schema, clause.unless, Code.unknownName, clause.unlessOffset, "'\(clause.unless)' is no field of '\(schema.name)', which 'unless' reads.")
            }
            if optional.alternatives.count != 1 || optional.alternatives[0].kind != .boolean {
                throw need.scope.error(Code.invalidAnchor, clause.unlessOffset, "'\(clause.unless)' is no :Boolean, which 'unless' reads.")
            }
        }
    }

    /// A field that names a key of a covered List: a Text or Tag as that key is, and never absent unless `or first` says what that
    /// means.
    private static func checkKey(_ need: GesAnchorNeed, _ type: GesResolvedType, _ field: GesResolvedField, _ offset: Int, _ key: GesSchemaTypeKind) throws {
        if field.alternatives.count != 1 || field.alternatives[0].kind != key {
            throw need.scope.error(Code.invalidAnchor, offset, "'\(field.name)' is no \(key == .tag ? ":Tag" : ":Text"), as the key of '\(type.entryList!.list)' is.")
        }
        if !type.orFirst && field.marker == .optional {
            throw need.scope.error(Code.invalidAnchor, offset, "'\(field.name)' may be absent; 'or first' lets it stand for the first name.")
        }
    }

    private static func verify(_ need: GesAnchorNeed, _ field: GesResolvedField, _ declaration: GesResolvedDeclaration, _ broken: inout Set<GesAnchorClause>) {
        do { try verify(need, field, declaration) } catch {
            broken.insert(need.clause)
            need.scope.report(error)
        }
    }

    /// Whether the entries of a List are not known completely, so that what is wrong with them as a keyed List may be missing only.
    private static func holdsIncomplete(_ field: GesResolvedField) -> Bool {
        field.alternatives.contains { ($0.element ?? []).contains { $0.reference?.isIncomplete == true } }
    }

    private static func verify(_ need: GesAnchorNeed, _ field: GesResolvedField, _ declaration: GesResolvedDeclaration) throws {
        if need.kind == .entry { return try verifyEntry(need, field) }
        let alternatives = field.alternatives
        let valid: Bool
        switch need.kind {
        case .path: valid = alternatives.allSatisfy { $0.kind == .type || $0.kind == .handler && $0.anchor == .handler }
        case .root: valid = keyedListProblem(field, typed: true) == nil
        case .name: valid = keyedListProblem(field, typed: false) == nil
        case .argument, .covering: valid = alternatives.allSatisfy { $0.kind == .handler && $0.anchor == .handler }
        case .handler: valid = alternatives.allSatisfy { $0.kind == .handlerSet }
        case .typeAt:
            valid = alternatives.allSatisfy {
                $0.entryList == nil && ($0.kind == .text && ($0.anchor == .path || $0.anchor == .name || $0.anchor == .argument) || $0.kind == .tag && $0.anchor == .name)
            }
        case .relative, .enclosingTag, .entry: valid = pathOf(field)?.anchorName == need.pathAnchor
        }
        if valid {
            // A document gives each entry of a root list a distinct name.
            if need.kind == .root || need.kind == .name { declaration.rootLists.insert(field.name) }
            return
        }
        if (need.kind == .root || need.kind == .name) && holdsIncomplete(field) { throw GesSchemaHidden() }
        if need.kind == .root {
            throw need.scope.error(
                Code.invalidRoot,
                need.offset,
                "'\(need.name)' is not a root list, whose entries start paths: \(keyedListProblem(field, typed: true) ?? "")."
            )
        }
        if need.kind == .name {
            throw need.scope.error(
                Code.invalidRoot,
                need.offset,
                "'\(need.name)' is not a keyed List, whose entries declare names: \(keyedListProblem(field, typed: false) ?? "")."
            )
        }
        let expected =
            switch need.kind {
            case .path: "a :Type or :Handler in field, whose type a path reads"
            case .argument, .covering: "a :Handler in field, whose labels it names"
            case .handler: "a :HandlerSet field, whose signatures it names"
            case .typeAt: "a path in, name in or argument of field, whose type it takes"
            default: "a path in '\(need.pathAnchor)', which a relative path continues"
            }
        throw need.scope.error(Code.invalidAnchor, need.offset, "'\(need.name)' is not \(expected).")
    }

    /// The listed tags the field t of a record that encloses a field of the clause can hold: every one for an open Tag, its
    /// members for a closed one; an alternative that is no Tag holds none, so such a record never starts the path.
    private static func hold(_ need: GesAnchorNeed, _ field: GesResolvedField, _ held: inout [ObjectIdentifier: Set<String>]) {
        let clause = ObjectIdentifier(need.tagClause!)
        var tags = held[clause] ?? []
        for type in field.alternatives where type.kind == .tag {
            for start in need.tagStarts where type.tags?.contains(start.tag) ?? true { tags.insert(start.tag) }
        }
        held[clause] = tags
    }

    /// A listed tag that no record able to enclose a field of the clause can hold in its t never starts a path: the first such
    /// tag of a clause, in written order, is its error.
    private static func checkHeld(_ tagNeeds: [GesAnchorNeed], _ held: [ObjectIdentifier: Set<String>], _ broken: inout Set<GesAnchorClause>) {
        for need in tagNeeds {
            let tags = held[ObjectIdentifier(need.tagClause!)] ?? []
            for start in need.tagStarts where !tags.contains(start.tag) && broken.insert(need.clause).inserted {
                need.scope.report(need.scope.error(Code.invalidAnchor, start.offset, "No record that encloses the path holds '#\(start.tag)' in a :Tag field '\(need.name)'."))
            }
        }
    }

    /// Why a field is no keyed List, or nil when it is one: a List of one schema, or of a union of schemas, whose
    /// alternatives each have one `:Text` or open `:Tag` key, all of the same name and kind, so an entry declares its name
    /// before it is known which alternative it is. A root list is a List of one schema that also has one `:Type` field.
    private static func keyedListProblem(_ field: GesResolvedField, typed: Bool) -> String? {
        let noList = "it is no List of one schema or of a union of schemas"
        guard field.alternatives.count == 1, field.alternatives[0].kind == .list, let element = field.alternatives[0].element, !element.isEmpty else { return noList }
        if typed && element.count != 1 { return "a root list is a List of one schema" }
        var first: (key: GesResolvedField, entry: GesResolvedDeclaration)?
        for alternative in element {
            guard alternative.kind == .reference, let entry = alternative.reference else { return noList }
            var keys = 0
            var types = 0
            var key: GesResolvedField?
            for candidate in entry.declared where candidate.alternatives.count == 1 {
                let only = candidate.alternatives[0]
                if candidate.marker == .key && (only.kind == .text || only.kind == .tag) && only.anchor == .none {
                    keys += 1
                    key = candidate
                }
                if only.kind == .type { types += 1 }
            }
            guard keys == 1, let key else { return ":\(entry.name) needs exactly one :Text or open :Tag key" }
            if typed && types != 1 { return ":\(entry.name) needs exactly one :Type field" }
            guard let known = first else {
                first = (key, entry)
                continue
            }
            if key.name != known.key.name { return "the key '\(key.name)' of :\(entry.name) differs in name from the key '\(known.key.name)' of :\(known.entry.name)" }
            if key.alternatives[0].kind != known.key.alternatives[0].kind { return "the key '\(key.name)' of :\(entry.name) differs in kind from the key of :\(known.entry.name)" }
        }
        return nil
    }

    private static func pathOf(_ field: GesResolvedField) -> GesResolvedType? { field.alternatives.first { $0.anchor == .path } }

    // The field a clause names; an added field is none, or another source would change what a clause means.
    private static func find(_ declaration: GesResolvedDeclaration, _ name: String) -> GesResolvedField? { declaration.findDeclared(name) }

    /// The declarations a declaration's fields reach directly, in field order, each once.
    private static func children(_ declaration: GesResolvedDeclaration) -> [GesResolvedDeclaration] {
        var children: [GesResolvedDeclaration] = []
        for field in declaration.fields {
            for type in field.alternatives { reach(type, &children) }
        }
        return children
    }

    private static func reach(_ type: GesResolvedType, _ children: inout [GesResolvedDeclaration]) {
        if let reference = type.reference, !children.contains(where: { $0 === reference }) { children.append(reference) }
        for element in type.element ?? [] { reach(element, &children) }
    }
}
