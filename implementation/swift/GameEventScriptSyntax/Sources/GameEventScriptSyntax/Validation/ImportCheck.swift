// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// What the binder notes of one source for the check of what it exchanges with its host: every message and handler literal, every send and every
// extension call, wherever it stands. Noting while binding misses no form of the language, which a walk over the semantic tree could.
final class GesExchangeNotes {
    // A message the source sends, as a literal or as a signature that a test proves.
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
    // The sends whose message nobody can tell from the source, each with the name it sends, if it is one.
    private(set) var unfollowed: [(name: String?, location: GesSourceLocation)] = []
    private(set) var calls: [Call] = []

    // Whether a message may arise whose signature stands nowhere in the source, so that no handler can be called unreachable.
    private(set) var hidesMessages = false

    // The names a declaration binds once to a message that stands elsewhere, each with its literal if there is one, and those it sends with
    // the places of the sends.
    private var known: [String: Send?] = [:]
    private var sentNames: [String: [GesSourceLocation]] = [:]

    // The sends of the current declaration whose message no name and no literal tells.
    private var unknownSends: [GesSourceLocation] = []

    // For each `if` around the current statement in whose first body it stands, the signatures its condition proves for a name, one of which
    // that name has there. The tests of a name go when it is sent, because each is noted once.
    private var guards: [[String: [Send]]] = []

    // The whole range of each test of a signature in the current declaration, whose expression ranges over its value alone.
    private var tests: [ObjectIdentifier: GesSourceLocation] = [:]

    // The functions, predicates, records and change request handlers of the source with their calls.
    private(set) var routines: [GesRoutine] = []

    // What the current declaration calls and where it first draws a random value.
    private var called: [String] = []
    private var firstDraw: GesSourceLocation?

    // A call of a declaration of the program, named as GesRoutine says.
    func call(_ target: String) { called.append(target) }

    // A construction of the type or a cast to it, which calls the constructor of a record.
    func type(_ name: String) { called.append(GesRoutine.typeTarget(name)) }

    func draw(_ place: GesSourceLocation) {
        if let first = firstDraw, let line = first.line, let column = first.column, let other = place.line, let position = place.column, (line, column) <= (other, position) { return }
        firstDraw = place
    }

    // What a routine with a syntax error calls and draws may belong to another one.
    func endRoutine(_ isBroken: Bool, _ kind: GesRoutineKind, _ name: String, _ target: String, _ place: GesSourceLocation) {
        routines.append(.init(kind, name, target: target, place, calls: isBroken ? [] : called, draw: isBroken ? nil : firstDraw))
    }

    func test(_ expression: GesExpression, _ place: GesSourceLocation) { tests[ObjectIdentifier(expression)] = place }

    func hideMessages() { hidesMessages = true }

    func literal(_ name: String, _ labels: [String]) {
        literals.insert(callableSignature(name, labels))
        literalNames.insert(name)
    }

    func call(_ expression: GesExpression) {
        guard case .extensionCall(let namespace, let function, let arguments) = expression.kind else { return }
        calls.append(.init(namespace: namespace, function: function, labels: arguments.map(\.label), location: expression.location))
    }

    // A send of a name is judged by the tests around it or else with its declaration; any other expression may give a message that stands
    // nowhere.
    func send(_ operand: GesExpression, _ location: GesSourceLocation) {
        switch operand.kind {
        case .message(let name, let arguments): sends.append(.init(name: name, labels: arguments.map(\.label), location: location))
        case .name(let name): if !isGuarded(name) { sentNames[name, default: []].append(location) }
        default: sendUnknown(location)
        }
    }

    private func sendUnknown(_ location: GesSourceLocation) {
        hidesMessages = true
        unknownSends.append(location)
    }

    // Whether a condition around the send proves signatures for the name. They are what is sent then, those of the innermost one, and count
    // like literals.
    private func isGuarded(_ name: String) -> Bool {
        for index in guards.indices.reversed() {
            guard let tests = guards[index][name] else { continue }
            for test in tests {
                sends.append(test)
                literal(test.name, test.labels)
            }
            if !tests.isEmpty { guards[index][name] = [] }
            return true
        }
        return false
    }

    // Opens the first body of an `if`, whose conditions all hold there.
    func enterGuard(_ conditions: [(binding: String?, value: GesExpression, location: GesSourceLocation)]) {
        var proved: [String: [Send]] = [:]
        for condition in conditions where condition.binding == nil { Self.both(&proved, self.proved(condition.value)) }
        guards.append(proved)
    }

    func leaveGuard() { guards.removeLast() }

    // The signatures of which a name has one when the condition holds, empty when it proves nothing.
    private func proved(_ condition: GesExpression) -> [String: [Send]] {
        switch condition.kind {
        case .signatureCheck(let value, let message, let labels):
            guard case .name(let name) = value.kind else { return [:] }
            return [name: [.init(name: message, labels: labels, location: tests[ObjectIdentifier(condition)] ?? condition.location)]]
        case .binary(.and, let left, let right):
            var result = proved(left)
            Self.both(&result, proved(right))
            return result
        case .binary(.or, let left, let right): return Self.either(proved(left), proved(right))
        default: return [:]
        }
    }

    // Where both sides hold, each proves what it names, the first one where both name the same. The smaller side moves, so that a long
    // condition stays cheap.
    private static func both(_ left: inout [String: [Send]], _ right: [String: [Send]]) {
        if left.count < right.count {
            let first = left
            left = right
            for (name, tests) in first { left[name] = tests }
        } else {
            for (name, tests) in right where left[name] == nil { left[name] = tests }
        }
    }

    // Where one side holds, only a name that both name has one of the signatures of either.
    private static func either(_ left: [String: [Send]], _ right: [String: [Send]]) -> [String: [Send]] {
        var (smaller, larger) = left.count < right.count ? (left, right) : (right, left)
        var result: [String: [Send]] = [:]
        for name in Array(smaller.keys) {
            // Taken out, so that the longer list grows in place.
            guard var many = larger.removeValue(forKey: name), var few = smaller.removeValue(forKey: name) else { continue }
            if many.count < few.count { swap(&many, &few) }
            many += few
            result[name] = many
        }
        return result
    }

    func assemblyLine(_ opcode: String, _ operands: [GesExpression], _ location: GesSourceLocation) {
        if opcode == "ParseLiteral" { hidesMessages = true }
        if opcode == "CastCustom" { for case .literal(let value) in operands.map(\.kind) { if value.kind == .text, let name = value.textValue { type(name) } } }
        guard opcode.hasPrefix("Emit") || opcode.hasPrefix("Publish") else { return }
        for operand in operands {
            guard case .message = operand.kind else { continue }
            send(operand, operand.location)
            return
        }
        sendUnknown(location)
    }

    // A name bound by `let` to a value, noted when that is a message literal.
    func known(_ name: String, _ value: GesExpression) {
        guard case .message(let message, let arguments) = value.kind else { return }
        known[name] = .some(.init(name: message, labels: arguments.map(\.label), location: value.location))
    }

    // A name bound by `on Name as name`, whose messages are known otherwise.
    func received(_ name: String) { known[name] = .some(nil) }

    // A sent name gives a known message when that is the only binding of the name in the whole declaration. Its literal is what is sent then,
    // once. In a declaration with a syntax error a name may be bound, or a send may stand, elsewhere than it seems.
    func endDeclaration(_ tree: GesSyntaxTree, _ declaration: GesSyntaxNode, isBroken: Bool) {
        if !sentNames.isEmpty {
            var bound: Set<String> = []
            var rebound: Set<String> = []
            for index in declaration.firstToken..<declaration.endToken where Self.binds(tree.roles[index]) {
                let name = tree.tokens[index].text
                if sentNames[name] != nil && !bound.insert(name).inserted { rebound.insert(name) }
            }
            for (name, places) in sentNames {
                if let literal = known[name], !rebound.contains(name) {
                    if let literal { sends.append(literal) }
                    continue
                }
                hidesMessages = true
                // A name without a binding is an error of its own.
                if !isBroken && bound.contains(name) { unfollowed += places.map { (name, $0) } }
            }
        }
        if !isBroken { unfollowed += unknownSends.map { (nil, $0) } }
        unknownSends.removeAll()
        sentNames.removeAll()
        known.removeAll()
        tests.removeAll()
        called.removeAll()
        firstDraw = nil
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

// The message checks (specs/Language.md#message-checks), handlers no message reaches, sends nothing takes and sends nobody can follow, and
// the error of an extension call no imported declaration has (specs/Language.md#undeclared-extensions).
struct GesImportCheck {
    // Something a finding may suggest. Without labels it takes a message of its name with any.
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

    // What the findings of one kind may suggest, with the words for what only its import lacks and the sentence for the way out.
    private struct Candidates {
        private let imports: GesImportResolver
        private let missing: String
        private let wayOut: String
        private var all: [Candidate] = []
        private var known: Set<String> = []
        private var names: [String] = []

        init(_ imports: GesImportResolver, missing: String, wayOut: String) {
            self.imports = imports
            self.missing = missing
            self.wayOut = wayOut
        }

        mutating func add(_ name: String, _ labels: [String]?, prefix: String = "") {
            all.append(.init(name, labels, prefix: prefix))
            if known.insert(name).inserted { names.append(name) }
        }

        // The second sentence of a finding. A known declaration of the name comes first; then one that only its import lacks, whose
        // module is `open`; then one whose path ends alike, for extensions; then the closest name; and then the way out.
        func suggestion(_ name: String, _ labels: [String]?, open: String?, _ openText: String, ending: String? = nil) -> String {
            let isKnown = known.contains(name)
            if !isKnown, let open { return notImported(open, openText, missing) }
            var closest: String?
            if !all.isEmpty && imports.maySearch() {
                if isKnown { closest = best(labels, all) { $0.name == name } } else if let ending { closest = best(labels, all) { $0.name.hasSuffix(ending) } }
                if closest == nil, let other = GesNameDistance.closest(name, names) { closest = best(labels, all) { $0.name == other } }
            }
            return closest.map { " The closest is \($0)." } ?? wayOut
        }
    }

    private static let unfollowedText =
        "The compiler cannot tell which message this sends, so nothing checks that it is taken. Send a message literal, a name bound once to one, or a name inside an 'if' that tests it, such as 'if message is Ping()'."

    static func judge(_ imports: GesImportResolver, _ strictness: GesMessageStrictness, modules: [GesModule], notes: [GesExchangeNotes], _ findings: GesFindings) {
        if strictness == .off { return }
        let isStrict = strictness == .error
        let severity: GesDiagnosticSeverity = isStrict ? .error : .warning
        var reaching = Candidates(imports, missing: "imported inbound", wayOut: " This program does not send it; if the host does, a schema declares it and an inbound import brings it.")
        var takers = Candidates(imports, missing: "imported outbound", wayOut: " This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it.")
        let handlers = isStrict || !notes.contains(where: \.hidesMessages) ? handlerJudge(imports.messages(true), notes, &reaching) : nil
        let sends = sendJudge(imports.messages(false), modules, &takers)
        for (module, note) in zip(modules, notes) {
            if let handlers {
                for handler in module.definitions {
                    guard let (labels, signature) = handlers(handler) else { continue }
                    let name = handler.name
                    let text = "No message reaches the handler \(text(name, labels))."
                    findings.add(
                        diagnostic(GesDiagnosticCodes.validateUnreachableHandler, handler.location, signature, .handler, text, severity),
                        missing: .sender,
                        name: name,
                        ending: { [reaching] in reaching.suggestion(name, labels, open: imports.openMessage(name, inbound: true), name) }
                    )
                }
            }
            for send in note.sends {
                guard let signature = sends(send) else { continue }
                findings.add(
                    diagnostic(GesDiagnosticCodes.validateUndeliverableSend, send.location, signature, .message, "Nothing takes the message \(text(send.name, send.labels)).", severity),
                    missing: .receiver,
                    name: send.name,
                    ending: { [takers] in takers.suggestion(send.name, send.labels, open: imports.openMessage(send.name, inbound: false), send.name) }
                )
            }
            if !isStrict { continue }
            for (name, location) in note.unfollowed {
                findings.add(diagnostic(GesDiagnosticCodes.validateUnfollowedSend, location, name, name == nil ? .message : .variable, unfollowedText, .warning))
            }
        }
    }

    // Finds the labels, if they count, and the signature of a handler that nothing reaches.
    private static func handlerJudge(_ inbound: [GesImportedMessage], _ notes: [GesExchangeNotes], _ candidates: inout Candidates) -> (GesDefinition) -> (labels: [String]?, signature: String)? {
        for message in inbound { candidates.add(message.signature.name, Array(message.signature.parameters)) }
        let inboundByName = Dictionary(grouping: inbound, by: \.signature.name)
        let literals = all(notes, \.literals)
        let literalNames = all(notes, \.literalNames)
        return { handler in
            guard let labels = receives(handler) else { return nil }
            let signature = labels.map { callableSignature(handler.name, $0) } ?? handler.name
            if labels == nil ? literalNames.contains(handler.name) : literals.contains(signature) { return nil }
            for message in inboundByName[handler.name] ?? [] {
                guard let labels else { return nil }
                let given = Array(message.signature.parameters)
                if message.isPartial ? labels.allSatisfy(given.contains) : given == labels { return nil }
            }
            return (labels, signature)
        }
    }

    // The texts of all sources, so that a program of many is not searched source by source.
    private static func all(_ notes: [GesExchangeNotes], _ texts: (GesExchangeNotes) -> Set<String>) -> Set<String> {
        if notes.count == 1 { return texts(notes[0]) }
        var all: Set<String> = []
        for note in notes { all.formUnion(texts(note)) }
        return all
    }

    // Finds the signature of a send that nothing takes.
    private static func sendJudge(_ outbound: [GesImportedMessage], _ modules: [GesModule], _ candidates: inout Candidates) -> (GesExchangeNotes.Send) -> String? {
        var receivers: Set<String> = []
        for message in outbound {
            candidates.add(message.signature.name, message.isByName ? nil : Array(message.signature.parameters))
            if message.isByName { receivers.insert(message.signature.name) }
        }
        for module in modules {
            for handler in module.definitions {
                guard let labels = receives(handler) else { continue }
                if receivers.insert(labels.map { callableSignature(handler.name, $0) } ?? handler.name).inserted { candidates.add(handler.name, labels) }
            }
        }
        let outboundByName = Dictionary(grouping: outbound, by: \.signature.name)
        return { send in
            let signature = callableSignature(send.name, send.labels)
            if receivers.contains(send.name) || receivers.contains(signature) { return nil }
            if outboundByName[send.name]?.contains(where: { GesSchemaLabels.completes($0.schema, send.labels) }) == true { return nil }
            return signature
        }
    }

    // Reports the extension calls of the sources that no imported declaration has.
    struct CallJudge {
        private let imports: GesImportResolver
        private var declared: Set<String> = []
        private var candidates: Candidates

        init(_ imports: GesImportResolver) {
            self.imports = imports
            candidates = Candidates(imports, missing: "imported", wayOut: " A schema declares it, and an import brings it.")
            for reference in imports.extensions where declared.insert(reference.signatureID).inserted {
                candidates.add(reference.extensionName + "." + reference.functionName, reference.argumentLabels, prefix: ":")
            }
        }

        func report(_ notes: GesExchangeNotes, _ findings: GesFindings) {
            for call in notes.calls {
                let path = call.namespace + "." + call.function
                let signature = callableSignature(path, call.labels)
                if declared.contains(signature) || !Self.canBeDeclared(path, call.labels) { continue }
                let text = "No declaration has the extension :\(GesImportCheck.text(path, call.labels))."
                findings.add(
                    GesImportCheck.diagnostic(GesDiagnosticCodes.validateUndeclaredExtension, call.location, signature, .function, text),
                    missing: .extension,
                    name: path,
                    ending: { candidates.suggestion(path, call.labels, open: imports.openExtension(call.namespace, call.function), ":" + path, ending: "." + call.function) }
                )
            }
        }

        // A name or label no declaration can have, or a repeated label, is an error of its own.
        private static func canBeDeclared(_ path: String, _ labels: [String]) -> Bool {
            let named = labels.filter { $0 != "_" }
            return path.split(separator: ".", omittingEmptySubsequences: false).allSatisfy { GesNames.plain(String($0)) } && named.allSatisfy(GesNames.plain) && Set(named).count == named.count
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

    private static func diagnostic(_ code: String, _ location: GesSourceLocation, _ symbol: String?, _ kind: GesDiagnosticSymbolKind, _ message: String, _ severity: GesDiagnosticSeverity = .error)
        -> GesDiagnostic
    {
        .init(phase: .validate, code: code, message: message, symbol: symbol, symbolKind: kind, sourceLocation: location, programName: location.moduleName, severity: severity)
    }

    private static func text(_ name: String, _ labels: [String]?) -> String { labels.map { "\(name)(\($0.joined(separator: ", ")))" } ?? name }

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
