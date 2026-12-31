// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// How the host delivers an imported message, or that it takes one with any arguments, as its import writes it.
struct GesImportForm: Equatable {
    var isPartial = false
    var leading: [String] = []
    var isByName = false

    var isWritten: Bool { isPartial || !leading.isEmpty || isByName }

    // Whether both can hold for one message. One import `by name` and one without do: the message is taken by name then.
    func matches(_ other: GesImportForm) -> Bool { isPartial == other.isPartial && leading == other.leading }
}

// What a list of imports brings, or what is open to scripts. Everything stands under its declaration, so the names of an import
// play no part here. A type keeps the place of the first import that brought it.
struct GesImportReach {
    var schemas: [ObjectIdentifier: GesSourceLocation] = [:]
    var externals: [ObjectIdentifier: GesSourceLocation] = [:]
    var handles: Set<ObjectIdentifier> = []
    var extensions: Set<ObjectIdentifier> = []
    var inbound: [ObjectIdentifier: GesImportForm] = [:]
    var outbound: [ObjectIdentifier: GesImportForm] = [:]

    func messages(_ inbound: Bool) -> [ObjectIdentifier: GesImportForm] { inbound ? self.inbound : outbound }
}

// Resolves the imports of a compilation against its one schema set and, for a name the set does not have, the modules of GES
// (specs/Language.md#imports): first what the host opens, then its standard imports, then those of the sources. The result are tables
// for the validator; only handle types, the fields of schema types and the names of external types reach lowering.
final class GesImportResolver {
    // A text of a host list with its position in the list, from one.
    struct HostImport {
        let syntax: GesImportSyntax
        let line: Int
    }

    // The readable imports of a source; the module is empty when it has none.
    struct SourceImports {
        let source: GesSource
        let module: String
        let imports: [GesImportSyntax]
    }

    // How often a compilation looks for the closest name, in report order: each time compares a name with all others, so without a limit the
    // work would grow with the square of a source full of unknown names.
    private static let maximumSearches = 100

    static let importsSource = "imports"
    static let openSource = "open"

    private enum Side {
        case open
        case standard
        case script
    }

    private let set: GesSchemaSet?
    // A second set, whose messages a tool exchanges with every script, or nil.
    private let hostSet: GesSchemaSet?
    private let findings: GesFindings
    // Whether the host gives a list of what is open, which replaces what the sets of imports say, and whether any list decides: a set
    // among the standard imports closes whatever it does not open.
    private let isOpenFinal: Bool
    private var hasOpenList: Bool
    private let unread: (open: Bool, standard: Bool)
    private var searches = 0

    private(set) var imported = GesImportReach()
    // What the host or a set of imports opens; meaningless without either, when everything is open.
    private(set) var opened = GesImportReach()

    // The side and place of the import being resolved.
    private var side = Side.open
    private var sourceName = ""
    private var moduleName = ""
    private var sourceID: UInt32?
    private var line = 0
    // The position of the host's text in both lists; an import of a source has none.
    private var rank = GesFindings.noRank
    private let openCount: Int

    // The import being resolved and the item of it, or nil for a word that belongs to the whole import.
    private var `import`: GesImportSyntax?
    private var item: GesImportItem?

    // The rank of the host's text behind the place of an imported type.
    private var ranks: [GesSourceLocation: Int] = [:]

    private struct TakenSet: Hashable {
        let set: ObjectIdentifier
        let isOpen: Bool
    }

    private struct ReportedError: Hashable {
        let code: String
        let place: GesSourceLocation
    }

    // The named sets of imports taken so far, by what they were taken for, and the errors reported in them, since a set may be reached
    // several times.
    private var taken: Set<TakenSet> = []
    private var reported: Set<ReportedError> = []

    // Whether everything the set and GES declare is open to scripts.
    var opensEverything: Bool { !hasOpenList }

    // Whether one more finding may look for the closest name.
    func maySearch() -> Bool {
        if searches == Self.maximumSearches { return false }
        searches += 1
        return true
    }

    // `openCount` is the number of texts in the list of what is open, nil without that list. `unread` says which lists of the host have a
    // text with a syntax error, which is not among their imports.
    init(_ set: GesSchemaSet?, _ hostSet: GesSchemaSet?, openCount: Int?, open: [HostImport], standard: [HostImport], sources: [SourceImports], findings: GesFindings, unread: (open: Bool, standard: Bool)) {
        self.set = set
        self.hostSet = hostSet
        self.findings = findings
        self.unread = unread
        self.openCount = openCount ?? 0
        isOpenFinal = openCount != nil
        hasOpenList = isOpenFinal
        for item in open { resolve(item, .open, Self.openSource) }
        for item in standard { resolve(item, .standard, Self.importsSource) }
        side = .script
        line = 0
        rank = GesFindings.noRank
        for source in sources {
            sourceName = source.source.name
            moduleName = source.module
            sourceID = source.source.id
            for syntax in source.imports { resolve(syntax) }
        }
    }

    // The imported handle types and their order, that of the set with each type followed by its roots, whatever the order of the imports,
    // so that the same types give the same bytes.
    func handleTypes() -> (types: [String: GesHandleType], order: [String]) {
        var types: [String: GesHandleType] = [:]
        var order: [String] = []
        guard !imported.handles.isEmpty, let set else { return (types, order) }
        for type in set.handleTypes {
            var current: GesHandleType? = type
            while let handle = current {
                if imported.handles.contains(ObjectIdentifier(handle)) && types[handle.name] == nil {
                    types[handle.name] = handle
                    order.append(handle.name)
                }
                current = handle.root
            }
        }
        return (types, order)
    }

    // The imported schemas in the order of the set.
    var schemas: [GesSchema] { imported.schemas.isEmpty ? [] : set?.schemas.filter { imported.schemas[ObjectIdentifier($0)] != nil } ?? [] }

    // The place of the first import that brought a schema of this name, or nil.
    func place(of typeName: String) -> GesSourceLocation? { set?.importableType(typeName).schema.flatMap { imported.schemas[ObjectIdentifier($0)] } }

    // The sets an import looks in, the project's before the modules of GES. Those are read only when a caller goes on to them.
    private var sets: some Sequence<GesSchemaSet> {
        sequence(state: 0) { [messageSets] (state: inout Int) -> GesSchemaSet? in
            defer { state += 1 }
            return state < messageSets.count ? messageSets[state] : state == messageSets.count ? GesSchemaLibrary.set : nil
        }
    }

    // The sets that declare messages. The modules of the compiler have none.
    private var messageSets: [GesSchemaSet] { [set, hostSet].compactMap { $0 } }

    // The first message of this name, from a module if one is given.
    private func findMessage(_ name: String, from: String? = nil) -> GesSchema? {
        messageSets.lazy.compactMap { $0.findMessage(name) }.first { from == nil || $0.module == from }
    }

    // The imported external types in the order of the set, then those of GES, each with the place of the import that brought it.
    var externals: [(type: GesExternalDeclaration, set: GesSchemaSet, isShipped: Bool, place: GesSourceLocation)] {
        var result: [(type: GesExternalDeclaration, set: GesSchemaSet, isShipped: Bool, place: GesSourceLocation)] = []
        if imported.externals.isEmpty { return result }
        for candidates in sets {
            for external in candidates.externalTypes {
                if let place = imported.externals[ObjectIdentifier(external)] { result.append((external, candidates, candidates !== set, place)) }
            }
            if result.count == imported.externals.count { break }
        }
        return result
    }

    // What is imported of a kind, in the order of the set.
    func messages(_ inbound: Bool) -> [GesImportedMessage] {
        let messages = imported.messages(inbound)
        if messages.isEmpty { return [] }
        return messageSets.flatMap(\.schemas).compactMap { schema in messages[ObjectIdentifier(schema)].map { .init(schema, isPartial: $0.isPartial, leading: $0.leading, isByName: $0.isByName) } }
    }

    var extensions: [GesExtensionReference] { extensionDeclarations.map(\.reference) }

    private var extensionDeclarations: [GesExtensionDeclaration] {
        var result: [GesExtensionDeclaration] = []
        if imported.extensions.isEmpty { return result }
        for candidates in sets {
            result += candidates.extensions.filter { imported.extensions.contains(ObjectIdentifier($0)) }
            if result.count == imported.extensions.count { break }
        }
        return result
    }

    // The module of a message of exactly this name that a script may import in a direction, empty for one of a source without a
    // module, or nil. A set that stands for its messages is none.
    func openMessage(_ name: String, inbound: Bool) -> String? {
        messageSets.lazy.compactMap { $0.findMessage(name) }.first { ($0.kind != .messages || !$0.fields.isEmpty) && self.isVisible($0, inbound ? .inbound : .outbound) }?.module
    }

    // The same for the extension functions of a namespace.
    func openExtension(_ namespace: String, _ name: String) -> String? {
        for candidates in sets {
            if let found = candidates.extensions.first(where: { $0.name == name && $0.namespace == namespace && isVisible($0) }) { return found.module }
        }
        return nil
    }

    // The same for a type of this name, for a constructor call only an external type.
    func openType(_ name: String, isConstructor: Bool) -> String? {
        for candidates in sets {
            let isOpen = if let external = candidates.findExternal(name) { isVisible(external) } else { !isConstructor && candidates.importableType(name).schema.map { isVisible($0) } ?? false }
            if isOpen { return candidates.typeModule(of: name) }
        }
        return nil
    }

    func describe() -> GesImports {
        GesImports(
            schemas: schemas,
            externalTypes: externals.map(\.type),
            handleTypes: imported.handles.isEmpty ? [] : set?.handleTypes.filter { imported.handles.contains(ObjectIdentifier($0)) } ?? [],
            extensions: extensionDeclarations,
            inbound: messages(true),
            outbound: messages(false)
        )
    }

    // What one item brings.
    private struct Brought {
        var schemas: [GesSchema] = []
        var externals: [GesExternalDeclaration] = []
        var handles: [GesHandleType] = []
        var extensions: [GesExtensionDeclaration] = []
        var messages: [GesSchema] = []

        var isEmpty: Bool { schemas.isEmpty && externals.isEmpty && handles.isEmpty && extensions.isEmpty && messages.isEmpty }

        mutating func add(_ type: GesHandleType) {
            var current: GesHandleType? = type
            while let handle = current {
                if !handles.contains(where: { $0 === handle }) {
                    handles.append(handle)
                    for schema in handle.importedTypes { schemas += schema.reachedSchemas() }
                }
                current = handle.root
            }
        }

        // Adds an external type with every external type and schema that its fields and constructors reach.
        mutating func add(_ type: GesExternalDeclaration, of set: GesSchemaSet) {
            let reached = set.reachedTypes(from: type)
            externals += reached.externals
            schemas += reached.schemas
        }

        // A message set stands for its members, and one with parameters for the envelope message that carries them.
        mutating func addMessage(_ schema: GesSchema) {
            if schema.kind == .messages && schema.fields.isEmpty {
                for member in schema.members { addMessage(member) }
            } else if !messages.contains(where: { $0 === schema }) {
                messages.append(schema)
            }
        }
    }

    private func resolve(_ item: HostImport, _ side: Side, _ sourceName: String) {
        self.side = side
        self.sourceName = sourceName
        moduleName = ""
        sourceID = nil
        line = item.line
        rank = Self.rank(isOpen: side == .open, line: item.line, openCount: openCount)
        resolve(item.syntax)
    }

    // The position of a text of the host among those of both lists, the one of what is open first.
    static func rank(isOpen: Bool, line: Int, openCount: Int) -> Int { isOpen ? line : openCount + line }

    // The rank of the text of the host that brought the type at this place, or none for an import of a source.
    func rank(of place: GesSourceLocation) -> Int { ranks[place] ?? GesFindings.noRank }

    private func resolve(_ syntax: GesImportSyntax) {
        self.import = syntax
        item = nil
        if syntax.direction != .inbound, let word = syntax.partial ?? syntax.leadingWord {
            fail(GesDiagnosticCodes.validateInvalidImport, word, .globalDefinition, "'\(word.text)' says how the host delivers a message and stands only in an inbound import.")
            return
        }
        if syntax.direction != .outbound, let byName = syntax.byName {
            fail(GesDiagnosticCodes.validateInvalidImport, byName, .globalDefinition, "'by name' says that the host takes a message with any arguments and stands only in an outbound import.")
            return
        }
        var form = GesImportForm(isPartial: syntax.partial != nil, isByName: syntax.byName != nil)
        for label in syntax.leading ?? [] {
            if form.leading.contains(label.text) {
                fail(GesDiagnosticCodes.validateInvalidImport, label, .variable, "The argument '\(label.text)' leads the message twice.")
                return
            }
            form.leading.append(label.text)
        }
        if set != nil, let origin = syntax.origin, setOf(origin.text) == nil {
            fail(GesDiagnosticCodes.validateUnknownImport, origin, .globalDefinition, "The schemas have no module \(origin.text).") { self.closest(origin.text, .module, syntax.direction, nil) }
            return
        }
        for item in syntax.items {
            (self.import, self.item) = (syntax, item)
            resolve(syntax, item, form)
        }
    }

    private func resolve(_ syntax: GesImportSyntax, _ item: GesImportItem, _ form: GesImportForm) {
        if item.kind == .message, let importSet = importSet(item.name) {
            resolveSet(syntax, item, importSet)
            return
        }
        if item.kind == .message && syntax.direction == .none {
            fail(GesDiagnosticCodes.validateInvalidImport, item, "A message is imported with its direction: 'inbound \(item.name)' or 'outbound \(item.name)'.") { self.closestSet(item.name) }
            return
        }
        if item.kind != .message && syntax.direction != .none {
            fail(GesDiagnosticCodes.validateInvalidImport, item, "A direction stands only before message names, not before '\(item.place.text)'.")
            return
        }
        let from = syntax.origin?.text

        func isFrom(_ module: String?) -> Bool { module != nil && (from == nil || module == from) }

        var brought = Brought()
        var otherKind: String?
        switch item.kind {
        case .module:
            guard let owner = setOf(item.name) else { break }
            for schema in owner.schemas where schema.module == item.name && schema.kind == .schema && !schema.isAbstract { brought.schemas += schema.reachedSchemas() }
            for external in owner.externalTypes where external.module == item.name { brought.add(external, of: owner) }
            for type in owner.handleTypes where type.module == item.name { brought.add(type) }
            brought.extensions = owner.extensions.filter { $0.module == item.name }
            if !brought.isEmpty { break }
            if isClosed(visibleNames(.module, syntax.direction, nil).contains(item.name)) {
                failNotOpen(syntax, item)
                return
            }
            let hasMessages = owner.schemas.contains { $0.kind != .schema && $0.module == item.name }
            fail(
                GesDiagnosticCodes.validateInvalidImport,
                item,
                hasMessages
                    ? "The module \(item.name) has only messages, which an import names with their direction: 'inbound ...' or 'outbound ...'."
                    : "The module \(item.name) declares nothing that an import brings."
            )
            return
        case .message:
            if let message = findMessage(item.name, from: from) { brought.addMessage(message) }
        case .type:
            for candidates in sets where isFrom(candidates.typeModule(of: item.name)) {
                if let external = candidates.findExternal(item.name) {
                    brought.add(external, of: candidates)
                } else {
                    let found = candidates.importableType(item.name)
                    otherKind = found.otherKind
                    brought.schemas = found.schema?.reachedSchemas() ?? []
                }
                break
            }
        case .handle:
            if let handle = set?.findHandleType(item.name), isFrom(handle.module) { brought.add(handle) }
        case .extension:
            for candidates in sets where brought.extensions.isEmpty {
                brought.extensions = candidates.extensions.filter { $0.namespace == item.name && isFrom($0.module) }
            }
        }

        if brought.isEmpty && otherKind == nil {
            failUnknown(syntax, item)
            return
        }
        if isClosed(otherKind == nil && isVisible(brought, syntax.direction)) {
            failNotOpen(syntax, item)
            return
        }
        if let otherKind {
            fail(GesDiagnosticCodes.validateInvalidImport, item, "'\(item.place.text)' is \(otherKind), which no import brings.")
            return
        }

        let inbound = syntax.direction == .inbound
        guard let messages = forms(brought.messages, item, form, inbound) else { return }
        add(brought, messages, inbound, location(item.place))
    }

    // The set of imports of this name, or nil; for a script's import only one that the host has named, or any when nothing is closed.
    private func importSet(_ name: String) -> GesImportSet? {
        guard let found = sets.lazy.compactMap({ $0.findImportSet(name) }).first(where: { _ in true }) else { return nil }
        let id = ObjectIdentifier(found)
        return seesEverything || taken.contains(.init(set: id, isOpen: false)) || taken.contains(.init(set: id, isOpen: true)) ? found : nil
    }

    // For a name of the host that is no message, the closest set of imports.
    private func closestSet(_ name: String) -> String {
        if side == .script || findMessage(name) != nil || !maySearch() { return "" }
        return GesNameDistance.closest(name, sets.flatMap { $0.importSets.map(\.name) }).map { " The closest set of imports is \($0)." } ?? ""
    }

    // Takes the entries of a named set in place of its name (specs/Language.md#sets-of-imports). Their errors are located in the schema. What
    // it opens counts only among the standard imports and without a list of the host; in an open list a set stands for what it imports.
    private func resolveSet(_ syntax: GesImportSyntax, _ item: GesImportItem, _ importSet: GesImportSet) {
        if side == .script {
            fail(GesDiagnosticCodes.validateInvalidImport, item, "A set of imports is for the host.")
            return
        }
        if syntax.direction != .none {
            fail(GesDiagnosticCodes.validateInvalidImport, item, "'\(item.name)' is a set of imports, which has no direction.")
            return
        }
        if let from = syntax.origin?.text, from != importSet.module {
            let owner = importSet.module.isEmpty ? "a source without a module" : importSet.module
            fail(GesDiagnosticCodes.validateUnknownImport, item, "\(from) has no set of imports \(item.name); \(owner) has it.")
            return
        }
        let isOpen = side == .open
        if !isOpen { hasOpenList = true }
        if !taken.insert(.init(set: ObjectIdentifier(importSet), isOpen: isOpen)).inserted { return }
        let place = (side, sourceName, moduleName, sourceID, line)
        (sourceName, moduleName, sourceID, line) = (importSet.sourceName, importSet.module, nil, 0)
        for entry in importSet.entries {
            if !entry.isOpen {
                resolve(entry.syntax)
            } else if !isOpen && !isOpenFinal {
                side = .open
                resolve(entry.syntax)
                side = .standard
            }
        }
        (side, sourceName, moduleName, sourceID, line) = place
    }

    // The form of each message, or nil after an error.
    private func forms(_ messages: [GesSchema], _ item: GesImportItem, _ form: GesImportForm, _ inbound: Bool) -> [(id: ObjectIdentifier, form: GesImportForm)]? {
        var result: [(id: ObjectIdentifier, form: GesImportForm)] = []
        for message in messages {
            let labels = GesImportedMessage.labels(message)
            if let label = form.leading.first(where: labels.contains) {
                fail(GesDiagnosticCodes.validateInvalidImport, item, "The message \(message.name) declares the argument '\(label)' itself, so it cannot lead it.")
                return nil
            }
            var effective = form
            let id = ObjectIdentifier(message)
            if side == .script && hasOpenList, let opened = opened.messages(inbound)[id], opened.isWritten {
                if form.isWritten && !form.matches(opened) {
                    let text = GesImportedMessage.text(inbound, message.name, opened.isPartial, opened.leading, opened.isByName)
                    fail(GesDiagnosticCodes.validateConflictingImport, item, "The host opens the message \(message.name) as '\(text)'.")
                    return nil
                }
                effective = opened
            }
            if let known = (side == .open ? opened : imported).messages(inbound)[id], !known.matches(effective) {
                let text = GesImportedMessage.text(inbound, message.name, known.isPartial, known.leading, known.isByName)
                fail(GesDiagnosticCodes.validateConflictingImport, item, "The message \(message.name) is imported as '\(text)' already.")
                return nil
            }
            result.append((id, effective))
        }
        return result
    }

    private func add(_ brought: Brought, _ messages: [(id: ObjectIdentifier, form: GesImportForm)], _ inbound: Bool, _ place: GesSourceLocation) {
        if rank != GesFindings.noRank && !(brought.schemas.isEmpty && brought.externals.isEmpty) && ranks[place] == nil { ranks[place] = rank }

        func add(to target: inout GesImportReach) {
            for schema in brought.schemas where target.schemas[ObjectIdentifier(schema)] == nil { target.schemas[ObjectIdentifier(schema)] = place }
            for external in brought.externals where target.externals[ObjectIdentifier(external)] == nil { target.externals[ObjectIdentifier(external)] = place }
            for type in brought.handles { target.handles.insert(ObjectIdentifier(type)) }
            for declaration in brought.extensions { target.extensions.insert(ObjectIdentifier(declaration)) }
            for (id, form) in messages {
                if inbound { target.inbound[id] = form } else if form.isByName || target.outbound[id] == nil { target.outbound[id] = form }
            }
        }

        if side == .open { add(to: &opened) } else { add(to: &imported) }
    }

    // The first set with a module of this name, or nil.
    private func setOf(_ module: String) -> GesSchemaSet? { sets.first { $0.modules.contains(module) } }

    // Whether an import of a script names something the host does not open; its own lists are not bound by that.
    private func isClosed(_ isVisible: Bool) -> Bool { side == .script && hasOpenList && !isVisible }

    // Whether a declaration is open to scripts or imported by the host. Only these may appear in the diagnostic of a script's import.
    private var seesEverything: Bool { side != .script || !hasOpenList }

    private func isVisible(_ schema: GesSchema) -> Bool { seesEverything || opened.schemas[ObjectIdentifier(schema)] != nil || imported.schemas[ObjectIdentifier(schema)] != nil }

    private func isVisible(_ external: GesExternalDeclaration) -> Bool {
        seesEverything || opened.externals[ObjectIdentifier(external)] != nil || imported.externals[ObjectIdentifier(external)] != nil
    }

    private func isVisible(_ type: GesHandleType) -> Bool {
        seesEverything || opened.handles.contains(ObjectIdentifier(type)) || imported.handles.contains(ObjectIdentifier(type))
    }

    private func isVisible(_ declaration: GesExtensionDeclaration) -> Bool {
        seesEverything || opened.extensions.contains(ObjectIdentifier(declaration)) || imported.extensions.contains(ObjectIdentifier(declaration))
    }

    private func isVisible(_ message: GesSchema, _ direction: GesImportDirection) -> Bool {
        if seesEverything { return true }
        if message.kind == .messages && message.fields.isEmpty { return message.members.allSatisfy { isVisible($0, direction) } }
        let id = ObjectIdentifier(message)
        return direction != .outbound && (opened.inbound[id] != nil || imported.inbound[id] != nil) || direction != .inbound && (opened.outbound[id] != nil || imported.outbound[id] != nil)
    }

    private func isVisible(_ brought: Brought, _ direction: GesImportDirection) -> Bool {
        brought.schemas.allSatisfy { isVisible($0) } && brought.externals.allSatisfy { isVisible($0) } && brought.handles.allSatisfy { isVisible($0) }
            && brought.extensions.allSatisfy { isVisible($0) } && brought.messages.allSatisfy { isVisible($0, direction) }
    }

    // The visible names of a kind in the order of the set, then of GES's modules, those of one module when it is given.
    private func visibleNames(_ kind: GesImportItemKind, _ direction: GesImportDirection, _ from: String?) -> [String] {
        var names: [String] = []

        func note(_ name: String, _ module: String, _ isVisible: Bool) {
            if !isVisible || from != nil && module != from { return }
            let noted = kind == .module ? module : name
            if !noted.isEmpty && !names.contains(noted) { names.append(noted) }
        }

        for candidates in sets {
            if kind == .module && seesEverything {
                names += candidates.modules
                continue
            }
            for schema in candidates.schemas {
                let isMessage = schema.kind != .schema
                if kind == .module || kind == (isMessage ? .message : .type) {
                    note(schema.name, schema.module, !schema.isAbstract && (isMessage ? isVisible(schema, direction) : isVisible(schema)))
                }
            }
            if kind == .module || kind == .type {
                for external in candidates.externalTypes { note(external.name, external.module, isVisible(external)) }
            }
            if kind == .module || kind == .handle {
                for type in candidates.handleTypes { note(type.name, type.module, isVisible(type)) }
            }
            if kind == .module || kind == .extension {
                for declaration in candidates.extensions { note(declaration.namespace, declaration.module, isVisible(declaration)) }
            }
        }
        return names
    }

    private func closest(_ name: String, _ kind: GesImportItemKind, _ direction: GesImportDirection, _ from: String?) -> String {
        guard maySearch() else { return "" }
        return GesNameDistance.closest(name, visibleNames(kind, direction, from)).map { " The closest is \(Self.written(kind, $0))." } ?? ""
    }

    private static func written(_ kind: GesImportItemKind, _ name: String) -> String {
        switch kind {
        case .type, .extension: ":" + name
        case .handle: "@" + name
        case .module, .message: name
        }
    }

    private static func noun(_ kind: GesImportItemKind) -> String {
        switch kind {
        case .module: "module"
        case .message: "message"
        case .type: "type"
        case .handle: "handle type"
        case .extension: "extension namespace"
        }
    }

    private func failUnknown(_ syntax: GesImportSyntax, _ item: GesImportItem) {
        let missing = "no \(Self.noun(item.kind)) \(item.place.text)"
        guard let origin = syntax.origin?.text, set != nil || setOf(origin) != nil else {
            let start = set == nil ? "No schemas are given that '\(item.place.text)' could be imported from." : "The schemas have \(missing)."
            fail(GesDiagnosticCodes.validateUnknownImport, item, start, ending: syntax.origin == nil ? { self.closest(item.name, item.kind, syntax.direction, nil) } : nil)
            return
        }
        switch visibleModule(item, syntax.direction) {
        case nil: fail(GesDiagnosticCodes.validateUnknownImport, item, "\(origin) has \(missing).") { self.closest(item.name, item.kind, syntax.direction, origin) }
        case "": fail(GesDiagnosticCodes.validateUnknownImport, item, "\(origin) has \(missing); a source without a module has it.")
        case let elsewhere?: fail(GesDiagnosticCodes.validateUnknownImport, item, "\(origin) has \(missing); \(elsewhere) has it.")
        }
    }

    // The module of a visible declaration with this name, empty for one of a source without a module, or nil.
    private func visibleModule(_ item: GesImportItem, _ direction: GesImportDirection) -> String? {
        switch item.kind {
        case .message: messageSets.lazy.compactMap { $0.findMessage(item.name) }.first { self.isVisible($0, direction) }?.module
        case .type: openType(item.name, isConstructor: false)
        case .handle: set?.findHandleType(item.name).flatMap { isVisible($0) ? $0.module : nil }
        case .extension, .module: sets.lazy.compactMap { $0.extensions.first { $0.namespace == item.name && self.isVisible($0) }?.module }.first { _ in true }
        }
    }

    private func failNotOpen(_ syntax: GesImportSyntax, _ item: GesImportItem) {
        let direction =
            switch syntax.direction {
            case .inbound: "inbound "
            case .outbound: "outbound "
            case .none: ""
            }
        fail(GesDiagnosticCodes.validateImportNotOpen, item, "The host does not open '\(direction)\(item.place.text)' to scripts.")
    }

    private func fail(_ code: String, _ item: GesImportItem, _ message: String, ending: (() -> String)? = nil) {
        let kind: GesDiagnosticSymbolKind =
            switch item.kind {
            case .message: .message
            case .type, .handle: .type
            case .module, .extension: .globalDefinition
            }
        fail(code, item.place, kind, message, ending: ending)
    }

    // The ending of a text looks for the closest name when all findings are in order. What is visible is the same then, seen from its side.
    private func fail(_ code: String, _ place: GesImportName, _ kind: GesDiagnosticSymbolKind, _ message: String, ending: (() -> String)? = nil) {
        hide(code)
        // A text of the host that could not be read may open this import, and one of its open list may give it its form.
        if side == .script && (code == GesDiagnosticCodes.validateImportNotOpen && (unread.open || unread.standard) || code == GesDiagnosticCodes.validateConflictingImport && unread.open) { return }
        let location = location(place)
        // Only the entry of a set has a line of its own among the imports of the host.
        if side != .script && line == 0 && !reported.insert(.init(code: code, place: location)).inserted { return }
        let side = side
        let diagnostic = GesDiagnostic(phase: .validate, code: code, message: message, symbol: place.text, symbolKind: kind, sourceLocation: location, programName: location.moduleName)
        findings.add(
            diagnostic,
            rank: rank,
            ending: ending.map { ending in
                {
                    let current = self.side
                    self.side = side
                    defer { self.side = current }
                    return ending()
                }
            }
        )
    }

    // What the failed import would have brought is missing for a reason that is reported here.
    private func hide(_ code: String) {
        guard let syntax = self.import else { return }
        for item in item.map({ [$0] }) ?? syntax.items { hide(code, item, syntax.direction) }
    }

    private func hide(_ code: String, _ item: GesImportItem, _ direction: GesImportDirection) {
        let hidden = findings.hidden
        switch item.kind {
        // A name without a direction in a list of the host may also be a set of imports, which brings anything.
        case .message: if direction == .none && side != .script { hidden.hideImports() } else { hidden.hideMessages(direction) }
        case .module:
            hidden.hideTypes()
            hidden.hideExtensions()
        // A type brings every type that its fields reach.
        case .type, .handle: hidden.hideTypes()
        // The name may be a misspelling of any other.
        case .extension: if code == GesDiagnosticCodes.validateUnknownImport { hidden.hideExtensions() } else { hidden.hideNamespace(item.name) }
        }
    }

    // In a list of the host the line is the place of the text in the list.
    private func location(_ place: GesImportName) -> GesSourceLocation {
        .init(
            sourceName: sourceName,
            line: line == 0 ? place.line : line,
            column: place.column,
            endLine: line == 0 ? place.endLine : line,
            endColumn: place.endColumn,
            moduleName: moduleName.isEmpty ? "UnknownModule" : moduleName,
            sourceID: sourceID
        )
    }
}
