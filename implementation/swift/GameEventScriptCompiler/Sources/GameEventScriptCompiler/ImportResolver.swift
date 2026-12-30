// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// How the host delivers an imported message, as its import writes it.
struct GesImportForm: Equatable {
    var isPartial = false
    var leading: [String] = []

    var isWritten: Bool { isPartial || !leading.isEmpty }
}

// What a list of imports brings, or what is open to scripts. Everything stands under its declaration, so the names of an import
// play no part here. A schema keeps the place of the first import that brought it.
struct GesImportReach {
    var schemas: [ObjectIdentifier: GesSourceLocation] = [:]
    var handles: Set<ObjectIdentifier> = []
    var extensions: Set<ObjectIdentifier> = []
    var inbound: [ObjectIdentifier: GesImportForm] = [:]
    var outbound: [ObjectIdentifier: GesImportForm] = [:]

    func messages(_ inbound: Bool) -> [ObjectIdentifier: GesImportForm] { inbound ? self.inbound : outbound }
}

// Resolves the imports of a compilation against its one schema set (specs/Language.md#imports): first what the host opens, then its
// standard imports, then those of the sources. The result are tables for the validator; only handle types and the fields of
// schema types reach lowering.
final class GesImportResolver {
    // A text of a host list with its position in the list, from one.
    struct HostImport {
        let syntax: GesImportSyntax
        let line: Int
    }

    // The readable imports of a source; the module is empty when the source has a syntax error.
    struct SourceImports {
        let source: GesSource
        let module: String
        let imports: [GesImportSyntax]
    }

    static let importsSource = "imports"
    static let openSource = "open"

    private enum Side {
        case open
        case standard
        case script
    }

    private let set: GesSchemaSet?
    private let given: [String: GesHandleType]
    private let givenOrder: [String]
    private let hasOpenList: Bool

    private(set) var imported = GesImportReach()
    // What the host opens; meaningless without its list, when everything is open.
    private(set) var opened = GesImportReach()
    private(set) var diagnostics: [GesDiagnostic] = []

    // The side and place of the import being resolved.
    private var side = Side.open
    private var sourceName = ""
    private var moduleName = ""
    private var sourceID: UInt32?
    private var line = 0

    // Whether everything the set declares is open to scripts.
    var opensEverything: Bool { !hasOpenList }

    var hasInbound: Bool { !imported.inbound.isEmpty }

    var hasOutbound: Bool { !imported.outbound.isEmpty }

    var hasExtensions: Bool { !imported.extensions.isEmpty }

    // Whether an import had an error, so that what is imported is incomplete.
    var hasErrors: Bool { !diagnostics.isEmpty }

    // `given` are the handle types of withHandleTypes, which count as standard imports.
    init(_ set: GesSchemaSet?, given: [String: GesHandleType], givenOrder: [String], open: [HostImport]?, standard: [HostImport], sources: [SourceImports]) {
        self.set = set
        self.given = given
        self.givenOrder = givenOrder
        hasOpenList = open != nil
        for item in open ?? [] { resolve(item, .open, Self.openSource) }
        for item in standard { resolve(item, .standard, Self.importsSource) }
        side = .script
        line = 0
        for source in sources {
            sourceName = source.source.name
            moduleName = source.module
            sourceID = source.source.id
            for syntax in source.imports { resolve(syntax) }
        }
    }

    // The given handle types and the imported ones with their order. These follow in the order in which withHandleTypes would have taken
    // the whole set, whatever the order of the imports, so that both routes give the same bytes.
    func declaredHandleTypes() -> (types: [String: GesHandleType], order: [String]) {
        guard !imported.handles.isEmpty, let set else { return (given, givenOrder) }
        var types = given
        var order = givenOrder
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

    // What is imported of a kind, in the order of the set.
    func messages(_ inbound: Bool) -> [GesImportedMessage] {
        let messages = imported.messages(inbound)
        if messages.isEmpty { return [] }
        return set?.schemas.compactMap { schema in messages[ObjectIdentifier(schema)].map { .init(schema, isPartial: $0.isPartial, leading: $0.leading) } } ?? []
    }

    var extensions: [GesExtensionReference] { hasExtensions ? set?.extensions.filter { imported.extensions.contains(ObjectIdentifier($0)) }.map(\.reference) ?? [] : [] }

    // The module of a message of exactly this name that a script may import in a direction, empty for one of a source without a
    // module, or nil. A set that stands for its messages is none.
    func openMessage(_ name: String, inbound: Bool) -> String? {
        guard let message = set?.findMessage(name), message.kind != .messages || !message.fields.isEmpty, isVisible(message, inbound ? .inbound : .outbound) else { return nil }
        return message.module
    }

    // The same for the extension functions of a namespace.
    func openExtension(_ namespace: String, _ name: String) -> String? { set?.extensions.first { $0.name == name && $0.namespace == namespace && isVisible($0) }?.module }

    func describe() -> GesImports {
        var known: [ObjectIdentifier: GesSchema] = [:]
        for type in given.values {
            for schema in type.importedTypes.flatMap({ $0.reachedSchemas() }) { known[ObjectIdentifier(schema)] = schema }
        }
        var handles = Dictionary(given.values.map { (ObjectIdentifier($0), $0) }, uniquingKeysWith: { first, _ in first })
        var schemas: [GesSchema] = []
        var handleTypes: [GesHandleType] = []
        for schema in set?.schemas ?? [] {
            let id = ObjectIdentifier(schema)
            if known.removeValue(forKey: id) != nil || imported.schemas[id] != nil { schemas.append(schema) }
        }
        for type in set?.handleTypes ?? [] where handles.removeValue(forKey: ObjectIdentifier(type)) != nil || imported.handles.contains(ObjectIdentifier(type)) { handleTypes.append(type) }
        schemas += known.values.sorted { GesText.scalarLess($0.name, $1.name) }
        handleTypes += handles.values.sorted { GesText.scalarLess($0.name, $1.name) }
        let extensions = set?.extensions.filter { imported.extensions.contains(ObjectIdentifier($0)) } ?? []
        return GesImports(schemas: schemas, handleTypes: handleTypes, extensions: extensions, inbound: messages(true), outbound: messages(false))
    }

    // What one item brings.
    private struct Brought {
        var schemas: [GesSchema] = []
        var handles: [GesHandleType] = []
        var extensions: [GesExtensionDeclaration] = []
        var messages: [GesSchema] = []

        var isEmpty: Bool { schemas.isEmpty && handles.isEmpty && extensions.isEmpty && messages.isEmpty }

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
        resolve(item.syntax)
    }

    private func resolve(_ syntax: GesImportSyntax) {
        if syntax.direction != .inbound, let word = syntax.partial ?? syntax.leadingWord {
            fail(GesDiagnosticCodes.validateInvalidImport, word, .globalDefinition, "'\(word.text)' says how the host delivers a message and stands only in an inbound import.")
            return
        }
        var form = GesImportForm(isPartial: syntax.partial != nil)
        for label in syntax.leading ?? [] {
            if form.leading.contains(label.text) {
                fail(GesDiagnosticCodes.validateInvalidImport, label, .variable, "The argument '\(label.text)' leads the message twice.")
                return
            }
            form.leading.append(label.text)
        }
        if let set, let origin = syntax.origin, !set.modules.contains(origin.text) {
            fail(GesDiagnosticCodes.validateUnknownImport, origin, .globalDefinition, "The schemas have no module \(origin.text)." + closest(origin.text, .module, syntax.direction, nil))
            return
        }
        for item in syntax.items { resolve(syntax, item, form) }
    }

    private func resolve(_ syntax: GesImportSyntax, _ item: GesImportItem, _ form: GesImportForm) {
        if item.kind == .message && syntax.direction == .none {
            fail(GesDiagnosticCodes.validateInvalidImport, item, "A message is imported with its direction: 'inbound \(item.name)' or 'outbound \(item.name)'.")
            return
        }
        if item.kind != .message && syntax.direction != .none {
            fail(GesDiagnosticCodes.validateInvalidImport, item, "A direction stands only before message names, not before '\(item.place.text)'.")
            return
        }
        let from = syntax.origin?.text
        let handle = item.kind == .handle ? set?.findHandleType(item.name) : nil
        // A handle type given to the builder is imported already.
        if item.kind == .handle, side != .open, let given = given[item.name], from == nil || given.module == from, handle == nil || handle?.linkHash == given.linkHash { return }
        guard let set else {
            fail(GesDiagnosticCodes.validateUnknownImport, item, "No schemas are given that '\(item.place.text)' could be imported from.")
            return
        }

        func isFrom(_ module: String?) -> Bool { module != nil && (from == nil || module == from) }

        var brought = Brought()
        var otherKind: String?
        switch item.kind {
        case .module:
            guard set.modules.contains(item.name) else { break }
            for schema in set.schemas where schema.module == item.name && schema.kind == .schema && !schema.isAbstract { brought.schemas += schema.reachedSchemas() }
            for type in set.handleTypes where type.module == item.name { brought.add(type) }
            brought.extensions = set.extensions.filter { $0.module == item.name }
            if !brought.isEmpty { break }
            if isClosed(visibleNames(.module, syntax.direction, nil).contains(item.name)) {
                failNotOpen(syntax, item)
                return
            }
            let hasMessages = set.schemas.contains { $0.kind != .schema && $0.module == item.name }
            fail(
                GesDiagnosticCodes.validateInvalidImport,
                item,
                hasMessages
                    ? "The module \(item.name) has only messages, which an import names with their direction: 'inbound ...' or 'outbound ...'."
                    : "The module \(item.name) declares nothing that an import brings."
            )
            return
        case .message:
            if let message = set.findMessage(item.name), isFrom(message.module) { brought.addMessage(message) }
        case .type:
            guard isFrom(set.typeModule(of: item.name)) else { break }
            let found = set.importableType(item.name)
            otherKind = found.otherKind
            brought.schemas = found.schema?.reachedSchemas() ?? []
        case .handle:
            if let handle, isFrom(handle.module) { brought.add(handle) }
        case .extension:
            brought.extensions = set.extensions.filter { $0.namespace == item.name && isFrom($0.module) }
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
        if side != .open, let type = brought.handles.first(where: { given[$0.name].map(\.linkHash) ?? $0.linkHash != $0.linkHash }) {
            fail(GesDiagnosticCodes.validateConflictingImport, item, "The handle type '@\(type.name)' is given to the compiler with another declaration.")
            return
        }
        guard let messages = forms(brought.messages, item, form, inbound) else { return }
        add(brought, messages, inbound, location(item.place))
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
                if form.isWritten && form != opened {
                    let text = GesImportedMessage.text(inbound, message.name, opened.isPartial, opened.leading)
                    fail(GesDiagnosticCodes.validateConflictingImport, item, "The host opens the message \(message.name) as '\(text)'.")
                    return nil
                }
                effective = opened
            }
            if let known = (side == .open ? opened : imported).messages(inbound)[id], known != effective {
                let text = GesImportedMessage.text(inbound, message.name, known.isPartial, known.leading)
                fail(GesDiagnosticCodes.validateConflictingImport, item, "The message \(message.name) is imported as '\(text)' already.")
                return nil
            }
            result.append((id, effective))
        }
        return result
    }

    private func add(_ brought: Brought, _ messages: [(id: ObjectIdentifier, form: GesImportForm)], _ inbound: Bool, _ place: GesSourceLocation) {
        func add(to target: inout GesImportReach) {
            for schema in brought.schemas where target.schemas[ObjectIdentifier(schema)] == nil { target.schemas[ObjectIdentifier(schema)] = place }
            for type in brought.handles { target.handles.insert(ObjectIdentifier(type)) }
            for declaration in brought.extensions { target.extensions.insert(ObjectIdentifier(declaration)) }
            for (id, form) in messages {
                if inbound { target.inbound[id] = form } else { target.outbound[id] = form }
            }
        }

        if side == .open { add(to: &opened) } else { add(to: &imported) }
    }

    // Whether an import of a script names something the host does not open; its own lists are not bound by that.
    private func isClosed(_ isVisible: Bool) -> Bool { side == .script && hasOpenList && !isVisible }

    // Whether a declaration is open to scripts or imported by the host. Only these may appear in the diagnostic of a script's import.
    private var seesEverything: Bool { side != .script || !hasOpenList }

    private func isVisible(_ schema: GesSchema) -> Bool { seesEverything || opened.schemas[ObjectIdentifier(schema)] != nil || imported.schemas[ObjectIdentifier(schema)] != nil }

    private func isVisible(_ type: GesHandleType) -> Bool {
        seesEverything || opened.handles.contains(ObjectIdentifier(type)) || imported.handles.contains(ObjectIdentifier(type)) || given[type.name] != nil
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
        brought.schemas.allSatisfy { isVisible($0) } && brought.handles.allSatisfy { isVisible($0) } && brought.extensions.allSatisfy { isVisible($0) } && brought.messages.allSatisfy { isVisible($0, direction) }
    }

    // The visible names of a kind in the order of the set, those of one module when it is given.
    private func visibleNames(_ kind: GesImportItemKind, _ direction: GesImportDirection, _ from: String?) -> [String] {
        guard let set else { return [] }
        if kind == .module && seesEverything { return set.modules }
        var names: [String] = []

        func note(_ name: String, _ module: String, _ isVisible: Bool) {
            if !isVisible || from != nil && module != from { return }
            let noted = kind == .module ? module : name
            if !noted.isEmpty && !names.contains(noted) { names.append(noted) }
        }

        for schema in set.schemas {
            let isMessage = schema.kind != .schema
            if kind == .module || kind == (isMessage ? .message : .type) {
                note(schema.name, schema.module, !schema.isAbstract && (isMessage ? isVisible(schema, direction) : isVisible(schema)))
            }
        }
        if kind == .module || kind == .handle {
            for type in set.handleTypes { note(type.name, type.module, isVisible(type)) }
        }
        if kind == .module || kind == .extension {
            for declaration in set.extensions { note(declaration.namespace, declaration.module, isVisible(declaration)) }
        }
        return names
    }

    private func closest(_ name: String, _ kind: GesImportItemKind, _ direction: GesImportDirection, _ from: String?) -> String {
        GesNameDistance.closest(name, visibleNames(kind, direction, from)).map { " The closest is \(Self.written(kind, $0))." } ?? ""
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
        guard let origin = syntax.origin?.text else {
            fail(GesDiagnosticCodes.validateUnknownImport, item, "The schemas have \(missing)." + closest(item.name, item.kind, syntax.direction, nil))
            return
        }
        let message: String
        switch visibleModule(item, syntax.direction) {
        case nil: message = "\(origin) has \(missing)." + closest(item.name, item.kind, syntax.direction, origin)
        case "": message = "\(origin) has \(missing); a source without a module has it."
        case let elsewhere?: message = "\(origin) has \(missing); \(elsewhere) has it."
        }
        fail(GesDiagnosticCodes.validateUnknownImport, item, message)
    }

    // The module of a visible declaration with this name, empty for one of a source without a module, or nil.
    private func visibleModule(_ item: GesImportItem, _ direction: GesImportDirection) -> String? {
        switch item.kind {
        case .message: set?.findMessage(item.name).flatMap { isVisible($0, direction) ? $0.module : nil }
        case .type: set?.importableType(item.name).schema.flatMap { isVisible($0) ? $0.module : nil }
        case .handle: set?.findHandleType(item.name).flatMap { isVisible($0) ? $0.module : nil }
        case .extension, .module: set?.extensions.first { $0.namespace == item.name && isVisible($0) }?.module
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

    private func fail(_ code: String, _ item: GesImportItem, _ message: String) {
        let kind: GesDiagnosticSymbolKind =
            switch item.kind {
            case .message: .message
            case .type, .handle: .type
            case .module, .extension: .globalDefinition
            }
        fail(code, item.place, kind, message)
    }

    private func fail(_ code: String, _ place: GesImportName, _ kind: GesDiagnosticSymbolKind, _ message: String) {
        let location = location(place)
        diagnostics.append(.init(phase: .validate, code: code, message: message, symbol: place.text, symbolKind: kind, sourceLocation: location, programName: location.moduleName))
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
