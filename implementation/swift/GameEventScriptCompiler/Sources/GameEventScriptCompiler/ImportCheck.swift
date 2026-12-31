// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// What the binder notes of one source for the warnings of imports: every message and handler literal, every send and every
// extension call, wherever it stands. Noting while binding misses no form of the language, which a walk over the semantic tree could.
final class GesExchangeNotes {
    struct Send {
        let name: String
        let labels: [String]
        let location: GesSourceLocation
    }

    struct Call {
        let namespace: String
        let function: String
        let labels: [String]
        let location: GesSourceLocation
    }

    private(set) var literals: Set<String> = []
    private(set) var literalNames: Set<String> = []
    private(set) var sends: [Send] = []
    private(set) var calls: [Call] = []

    // Whether a message may arise whose signature stands nowhere in the source, so that no handler can be called unreachable.
    private(set) var hidesMessages = false

    // The names a declaration binds once to a message that stands elsewhere, and those it sends.
    private var knownNames: Set<String> = []
    private var sentNames: Set<String> = []

    func hideMessages() { hidesMessages = true }

    func literal(_ name: String, _ labels: [String]) {
        literals.insert(callableSignature(name, labels))
        literalNames.insert(name)
    }

    func call(_ expression: GesExpression) {
        guard case .extensionCall(let namespace, let function, let arguments) = expression.kind else { return }
        calls.append(.init(namespace: namespace, function: function, labels: arguments.map(\.label), location: expression.location))
    }

    // A send of a name is judged with its declaration; any other expression may give a message that stands nowhere.
    func send(_ operand: GesExpression, _ location: GesSourceLocation) {
        switch operand.kind {
        case .message(let name, let arguments): sends.append(.init(name: name, labels: arguments.map(\.label), location: location))
        case .name(let name): sentNames.insert(name)
        default: hidesMessages = true
        }
    }

    func assemblyLine(_ opcode: String, _ operands: [GesExpression]) {
        if opcode == "ParseLiteral" { hidesMessages = true }
        guard opcode.hasPrefix("Emit") || opcode.hasPrefix("Publish") else { return }
        for operand in operands {
            guard case .message = operand.kind else { continue }
            send(operand, operand.location)
            return
        }
        hidesMessages = true
    }

    // A name bound by `let` to a message literal or by `on Name as name`, whose messages are known otherwise.
    func known(_ name: String) { knownNames.insert(name) }

    // A sent name gives a known message when that is the only binding of the name in the whole declaration.
    func endDeclaration(_ tree: GesSyntaxTree, _ declaration: GesSyntaxNode) {
        if !sentNames.isEmpty && !hidesMessages { hidesMessages = !sentNames.isSubset(of: knownNames) || bindsOneTwice(tree, declaration) }
        sentNames.removeAll()
        knownNames.removeAll()
    }

    private func bindsOneTwice(_ tree: GesSyntaxTree, _ declaration: GesSyntaxNode) -> Bool {
        var bound: Set<String> = []
        for index in declaration.firstToken..<declaration.endToken where Self.binds(tree.roles[index]) {
            let name = tree.tokens[index].text
            if sentNames.contains(name) && !bound.insert(name).inserted { return true }
        }
        return false
    }

    private static func binds(_ role: GesSyntaxRole) -> Bool {
        switch role {
        case .letBinding, .conditionBinding, .loopBinding, .selectorBinding, .weightBinding, .foldAccumulator, .generatedBinding, .watchBinding, .failureBinding, .assemblyDeclaration, .parameter,
            .unlabeledParameter:
            true
        default: false
        }
    }
}

// The three warnings of imports (specs/Language.md#import-warnings): handlers no message reaches, sends nothing takes and extension
// calls no declaration has. Each is judged only when something of its kind is imported, in a program without validation errors.
struct GesImportCheck {
    // Something a warning may suggest. Without labels it takes a message of its name with any.
    private struct Candidate {
        let name: String
        let labels: [String]?
        let text: String

        init(_ name: String, _ labels: [String]?, prefix: String = "") {
            self.name = name
            self.labels = labels
            text = prefix + GesImportCheck.text(name, labels)
        }
    }

    private let imports: GesImportResolver

    static func warnings(
        _ imports: GesImportResolver,
        catalog: (any GesExternalTypeCatalog)?,
        received: [GesMessageSignature],
        taken: [String],
        modules: [GesModule],
        notes: [GesExchangeNotes]
    ) -> [GesDiagnostic] {
        let check = GesImportCheck(imports: imports)
        let handlers = imports.hasInbound && !notes.contains(where: \.hidesMessages) ? check.handlerJudge(received, notes) : nil
        let sends = imports.hasOutbound ? check.sendJudge(taken, modules) : nil
        let calls = imports.hasExtensions ? check.callJudge(catalog) : nil
        var warnings: [GesDiagnostic] = []
        for (module, note) in zip(modules, notes) {
            var found: [GesDiagnostic] = []
            if let handlers { found += module.definitions.compactMap(handlers) }
            if let sends { found += note.sends.compactMap(sends) }
            if let calls { found += note.calls.compactMap(calls) }
            // By start, then by end, then as found.
            warnings += found.enumerated().sorted { position($0.element, $0.offset).lexicographicallyPrecedes(position($1.element, $1.offset)) }.map(\.element)
        }
        return warnings
    }

    private static func position(_ warning: GesDiagnostic, _ order: Int) -> [Int] {
        let location = warning.sourceLocation
        return [location?.line ?? 0, location?.column ?? 0, location?.endLine ?? 0, location?.endColumn ?? 0, order]
    }

    private func handlerJudge(_ received: [GesMessageSignature], _ notes: [GesExchangeNotes]) -> (GesDefinition) -> GesDiagnostic? {
        let inbound = imports.messages(true)
        let candidates = inbound.map { Candidate($0.signature.name, $0.signature.parameters) } + received.map { Candidate($0.name, $0.parameters) }
        return { handler in
            guard let labels = Self.receives(handler) else { return nil }
            let signature = labels.map { callableSignature(handler.name, $0) } ?? handler.name
            if notes.contains(where: { labels == nil ? $0.literalNames.contains(handler.name) : $0.literals.contains(signature) }) { return nil }
            if received.contains(where: { $0.name == handler.name && (labels == nil || Array($0.parameters) == labels) }) { return nil }
            for message in inbound where message.signature.name == handler.name {
                guard let labels else { return nil }
                let given = Array(message.signature.parameters)
                if message.isPartial ? labels.allSatisfy(given.contains) : given == labels { return nil }
            }
            let text = "No message reaches the handler \(Self.text(handler.name, labels))."
            let suggestion = Self.suggestion(handler.name, labels, candidates, open: imports.openMessage(handler.name, inbound: true), handler.name, missing: "imported inbound")
            return Self.warning(GesDiagnosticCodes.validateUnreachableHandler, handler.location, signature, .handler, text + suggestion)
        }
    }

    private func sendJudge(_ taken: [String], _ modules: [GesModule]) -> (GesExchangeNotes.Send) -> GesDiagnostic? {
        let outbound = imports.messages(false)
        var candidates = outbound.map { Candidate($0.signature.name, $0.signature.parameters) } + taken.map { Candidate($0, nil) }
        var receivers = Set(taken)
        for module in modules {
            for handler in module.definitions {
                guard let labels = Self.receives(handler) else { continue }
                if receivers.insert(labels.map { callableSignature(handler.name, $0) } ?? handler.name).inserted { candidates.append(.init(handler.name, labels)) }
            }
        }
        return { send in
            let signature = callableSignature(send.name, send.labels)
            if receivers.contains(send.name) || receivers.contains(signature) { return nil }
            if outbound.contains(where: { $0.signature.name == send.name && GesSchemaValues.completesLabels($0.schema, send.labels) }) { return nil }
            let text = "Nothing takes the message \(Self.text(send.name, send.labels))."
            let suggestion = Self.suggestion(send.name, send.labels, candidates, open: imports.openMessage(send.name, inbound: false), send.name, missing: "imported outbound")
            return Self.warning(GesDiagnosticCodes.validateUndeliverableSend, send.location, signature, .message, text + suggestion)
        }
    }

    private func callJudge(_ catalog: (any GesExternalTypeCatalog)?) -> (GesExchangeNotes.Call) -> GesDiagnostic? {
        var declared: Set<String> = []
        var candidates: [Candidate] = []
        let builtin = catalog.map(GesGeometryLibrary.isOffered) ?? false ? GesGeometryLibrary.functions : []
        for reference in imports.extensions + builtin where declared.insert(reference.signatureID).inserted {
            candidates.append(.init(reference.extensionName + "." + reference.functionName, reference.argumentLabels, prefix: ":"))
        }
        return { call in
            // `:host` belongs to GES and has an error of its own.
            if GesHostLibrary.owns(call.namespace) { return nil }
            let path = call.namespace + "." + call.function
            let signature = callableSignature(path, call.labels)
            if declared.contains(signature) { return nil }
            let text = "No declaration has the extension :\(Self.text(path, call.labels))."
            let open = imports.openExtension(call.namespace, call.function)
            let suggestion = Self.suggestion(path, call.labels, candidates, open: open, ":" + path, missing: "imported", ending: "." + call.function)
            return Self.warning(GesDiagnosticCodes.validateUndeclaredExtension, call.location, signature, .function, text + suggestion)
        }
    }

    // The labels of a handler that takes messages, an inner nil for one that takes its name with any; nil for every other
    // definition, change request handlers and system endpoints included.
    private static func receives(_ definition: GesDefinition) -> [String]?? {
        if GesNames.systemEndpoint(definition.name) { return nil }
        switch definition.kind {
        case "handler": return .some(definition.parameters.map(\.label))
        case "messageNameHandler": return .some(nil)
        default: return nil
        }
    }

    private static func warning(_ code: String, _ location: GesSourceLocation, _ symbol: String, _ kind: GesDiagnosticSymbolKind, _ message: String) -> GesDiagnostic {
        .init(phase: .validate, code: code, message: message, symbol: symbol, symbolKind: kind, sourceLocation: location, programName: location.moduleName)
    }

    private static func text(_ name: String, _ labels: [String]?) -> String { labels.map { "\(name)(\($0.joined(separator: ", ")))" } ?? name }

    // The second sentence of a warning, or none. A known declaration of the name comes first; then one that only its import lacks,
    // whose module is `open`; then one whose path ends alike, for extensions; then the closest name.
    private static func suggestion(_ name: String, _ labels: [String]?, _ candidates: [Candidate], open: String?, _ openText: String, missing: String, ending: String? = nil) -> String {
        var closest = best(labels, candidates) { $0.name == name }
        if closest == nil, let open { return notImported(open, openText, missing) }
        if closest == nil, let ending { closest = best(labels, candidates) { $0.name.hasSuffix(ending) } }
        if closest == nil, let other = GesNameDistance.closest(name, candidates.map(\.name)) { closest = best(labels, candidates) { $0.name == other } }
        return closest.map { " The closest is \($0)." } ?? ""
    }

    // The sentence for what only its import lacks, whose module is `open`.
    static func notImported(_ open: String, _ openText: String, _ missing: String) -> String {
        " \(open.isEmpty ? "The schemas declare" : open + " declares") \(openText), but it is not \(missing)."
    }

    // The first of the candidates whose labels need the fewest changes.
    private static func best(_ labels: [String]?, _ candidates: [Candidate], _ isMeant: (Candidate) -> Bool) -> String? {
        var best: String?
        var fewest = Int.max
        for candidate in candidates where isMeant(candidate) {
            let changes = if let labels, let other = candidate.labels { self.changes(labels, other) } else { 0 }
            if changes >= fewest { continue }
            fewest = changes
            best = candidate.text
        }
        return best
    }

    // The fewest single insertions, removals and replacements that turn one list of labels into the other.
    private static func changes(_ left: [String], _ right: [String]) -> Int {
        var row = Array(0...right.count)
        for (i, label) in left.enumerated() {
            var diagonal = row[0]
            row[0] = i + 1
            for (j, other) in right.enumerated() {
                let replaced = diagonal + (label == other ? 0 : 1)
                diagonal = row[j + 1]
                row[j + 1] = min(replaced, row[j] + 1, row[j + 1] + 1)
            }
        }
        return row[right.count]
    }
}
