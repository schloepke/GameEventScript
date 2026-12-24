// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

// Change requests to the host as owner (specs/Conformance/MarkdownFormat.md#ordered-steps): the scripted native decisions
// of the handle setup, the submit and answer actions and the proposals and answers of one phase.
final class AdapterChanges: GesChangeAnswerSink, GesCompensationSink {
    // The compensations of one phase: sends on a route, answers to the owner's sink and failures of the observer.
    fileprivate var compensations: [[String: Any]] = []
    fileprivate var subscriptions: [[String: Any]] = []
    // The inactive root rules the observer heard and the entries of one phase's rejected loads without their root.
    private var rootRules: [[String: Any]] = []
    private var loadOrphans: [[String: Any]] = []
    private var answers: [[String: Any]] = []
    fileprivate var sends: [[String: Any]] = []
    fileprivate var proposals: [[String: Any]] = []
    private var checks: [[String: Any]] = []
    // The proposals the participants left pending, by transaction id, which a later accepting answer writes.
    fileprivate var pending: [Int64: GesChangeProposal] = [:]
    fileprivate let handles: AdapterHandles?

    // The host the participants report accepted changes to; set once it is built.
    var host: GameEventScriptHost?

    init(_ handles: AdapterHandles?) { self.handles = handles }

    static func validate(_ store: Input) throws {
        for name in ["validators", "participants"] {
            guard let decisions = try store.required(name).objectValue else { throw ConformanceExecutionError.invalidInput("Invalid change decisions.") }
            for item in decisions { _ = try decision(item.value, name == "validators" ? "undecided" : "later") }
        }
        try Validation.require(Int64(try store.text("changeTimeoutMicroseconds")).map { $0 >= 0 } == true)
        if store["compensationWindowMicroseconds"] != nil {
            guard Int64(try store.text("compensationWindowMicroseconds")).map({ $0 >= 0 }) == true else {
                throw ConformanceExecutionError.invalidInput("Invalid compensation window.")
            }
        }
        guard let routes = try store.required("routes").objectValue, routes.allSatisfy({ $0.value.stringValue != nil }) else {
            throw ConformanceExecutionError.invalidInput("Invalid change routes.")
        }
    }

    func register(_ builder: GesHostBuilder, _ store: Input, _ types: [GesHandleType]) throws {
        var routes: [String: ScriptedRoute] = [:]
        for item in try store.required("routes").objectValue ?? [] {
            let name = item.value.stringValue!
            let route = routes[name] ?? ScriptedRoute(self, name)
            routes[name] = route
            guard let type = types.first(where: { $0.name == item.key }) else { throw ConformanceExecutionError.invalidInput("Unknown routed type.") }
            try builder.withChangeRoute(route, for: type)
        }
        for item in try store.required("validators").objectValue ?? [] { try builder.withChangeValidator(ScriptedValidator(item.value), for: item.key) }
        for item in try store.required("participants").objectValue ?? [] { try builder.withChangeParticipant(ScriptedParticipant(self, item.value), for: item.key) }
        builder.withChangeRequestTimeout(Int64(try store.text("changeTimeoutMicroseconds"))!)
        if store["compensationWindowMicroseconds"] != nil { builder.withCompensationWindow(Int64(try store.text("compensationWindowMicroseconds"))!) }
    }

    func clear() {
        answers.removeAll()
        proposals.removeAll()
        checks.removeAll()
        sends.removeAll()
        compensations.removeAll()
        subscriptions.removeAll()
        rootRules.removeAll()
        loadOrphans.removeAll()
        handles?.clear()
    }

    func capture(_ observation: inout [String: Any]) {
        observation["changeAnswers"] = answers
        observation["changeProposals"] = proposals
        observation["changeChecks"] = checks
        observation["changeSends"] = sends
        observation["compensations"] = compensations
        observation["subscriptions"] = subscriptions
        observation["rootRules"] = rootRules
        observation["loadOrphans"] = loadOrphans
        if let handles {
            handles.capture(&observation)
        } else {
            observation["storeChanges"] = [[String: Any]]()
            observation["sourceWatches"] = [[String: Any]]()
            observation["leases"] = [String]()
            observation["commits"] = [[String: Any]]()
        }
    }

    func compensationAnswered(_ request: GesCompensationRequest, reason: GesTransactionReason) {
        var item: [String: Any] = ["event": "answered", "author": request.author, "transaction": request.transaction]
        if reason != .none { item["reason"] = String(describing: reason) }
        compensations.append(item)
    }

    // The observer's report of a removal rule without effect.
    func ruleInactive(_ type: String, _ root: String) { rootRules.append(["type": type, "root": root]) }

    // The entries a load would have left without their root; those the document holds have a position.
    func orphaned(_ result: GesStoreLoadResult) {
        for orphan in result.orphans {
            var item: [String: Any] = ["entry": orphan.handle.description]
            if let origin = orphan.origin {
                item["line"] = origin.line
                item["column"] = origin.column
            }
            loadOrphans.append(item)
        }
    }

    // The observer's report of a compensation that failed.
    func failed(_ id: Int64, _ reason: GesTransactionReason) { compensations.append(["event": "failed", "id": id, "reason": String(describing: reason)]) }

    // Asks the host as owner to compensate a request; it answers the sink at its next pump, or at once with a full queue.
    func compensate(_ host: GameEventScriptHost, _ target: Input) throws -> Bool {
        try host.compensateChangeRequest(Self.compensationRequest(target), sink: self)
        return true
    }

    static func validateCompensate(_ target: Input) throws { _ = try compensationRequest(target) }

    private static func compensationRequest(_ target: Input) throws -> GesCompensationRequest {
        try Validation.fields(target, ["author", "transaction", "type"])
        guard let author = target["author"]?.integerValue, let transaction = target["transaction"]?.integerValue else {
            throw ConformanceExecutionError.invalidInput("Invalid compensation request.")
        }
        return try GesCompensationRequest(author: author, transaction: Int64(transaction), typeName: target.text("type"))
    }

    // Gives the host the owner's answer to a sent compensation and reports whether the host still waited for it.
    static func receiveCompensation(_ host: GameEventScriptHost, _ target: Input) throws -> Bool {
        let (id, reason) = try compensationAnswer(target)
        return host.receiveCompensationAnswer(id, reason: reason)
    }

    static func validateReceiveCompensation(_ target: Input) throws { _ = try compensationAnswer(target) }

    private static func compensationAnswer(_ target: Input) throws -> (Int64, GesTransactionReason) {
        try Validation.fields(target, ["id"], optional: ["reason"])
        guard let id = target["id"]?.integerValue, id >= 0 else { throw ConformanceExecutionError.invalidInput("Invalid received compensation answer.") }
        guard target["reason"] != nil else { return (Int64(id), .none) }
        let name = try target.text("reason").lowercased()
        guard let reason = GesTransactionReason.allCases.first(where: { String(describing: $0).lowercased() == name }), reason != .none else {
            throw ConformanceExecutionError.invalidInput("A failed compensation has a reason.")
        }
        return (Int64(id), reason)
    }

    func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) {
        var item: [String: Any] = ["id": answer.transactionId, "author": request.author, "transaction": request.transaction, "status": answer.status == .applied ? "applied" : "rejected"]
        if answer.status == .rejected { item["reason"] = String(describing: answer.reason) }
        if let detail = answer.detail { item["detail"] = detail }
        if answer.conflicts > 0 { item["conflicts"] = answer.conflicts }
        if !answer.issues.isEmpty { item["issues"] = Self.issues(answer.issues) }
        answers.append(item)
    }

    // Submits the request; the host answers the sink at its next pump, or at once with a full queue.
    func submit(_ host: GameEventScriptHost, _ target: Input) throws -> Bool {
        try host.submitChangeRequest(Self.request(target, leaseType: handles?.leaseType), sink: self)
        return true
    }

    // Checks the request with the public change check against the types the host owns (specs/HostRuntime.md#change-checks);
    // it changes nothing, so the host's own state stays as it was.
    func check(_ target: Input) throws -> Bool {
        let result = try GesChangeCheck.check(Self.request(target), reader: handles?.reader ?? OwnedReader())
        var item: [String: Any] = ["status": result.accepted ? "accepted" : "rejected"]
        if !result.accepted { item["reason"] = String(describing: result.reason) }
        if !result.issues.isEmpty { item["issues"] = Self.issues(result.issues) }
        item["entries"] = try Self.entries(result.changes)
        checks.append(item)
        return true
    }

    // Answers a pending request; the participant writes an accepted one and reports it, as it does when it decides at once.
    func answer(_ host: GameEventScriptHost, _ target: Input) throws -> Bool {
        guard let id = try target.required("id").integerValue.map(Int64.init), let decision = try Self.decision(target.required("decision"), nil) else {
            throw ConformanceExecutionError.invalidInput("Invalid change answer.")
        }
        if !(try host.answerChangeRequest(id, decision: decision)) { return false }
        if decision.accepted, let proposal = pending[id] { try handles!.apply(host, proposal.changes) }
        pending[id] = nil
        return true
    }

    // Gives the host the owner's answer to a sent request and reports whether the host still waited for it.
    static func receive(_ host: GameEventScriptHost, _ target: Input) throws -> Bool {
        let (id, reason, detail, conflicts, issues) = try received(target)
        return try host.receiveChangeAnswer(id, reason: reason, detail: detail, conflicts: conflicts, issues: issues)
    }

    static func validateReceive(_ target: Input) throws { _ = try received(target) }

    private static func received(_ target: Input) throws -> (Int64, GesTransactionReason, String?, Int, [GesChangeIssue]) {
        try Validation.fields(target, ["id", "decision"])
        guard let id = target["id"]?.integerValue, id >= 0 else { throw ConformanceExecutionError.invalidInput("Invalid received change answer.") }
        let raw = try target.required("decision")
        if let word = raw.stringValue {
            guard word == "accept" else { throw ConformanceExecutionError.invalidInput("Invalid received change answer.") }
            return (Int64(id), .none, nil, 0, [])
        }
        try Validation.fields(raw, ["reject"], optional: ["detail", "conflicts", "issues"])
        let name = try raw.text("reject").lowercased()
        guard let reason = GesTransactionReason.allCases.first(where: { String(describing: $0).lowercased() == name }), reason != .none else {
            throw ConformanceExecutionError.invalidInput("A rejection has a reason.")
        }
        if let detail = raw["detail"], detail.stringValue == nil { throw ConformanceExecutionError.invalidInput("Invalid rejection detail.") }
        var conflicts = 0
        if let count = raw["conflicts"] {
            guard let value = count.integerValue, let fits = Int32(exactly: value) else { throw ConformanceExecutionError.invalidInput("Invalid conflict count.") }
            conflicts = Int(fits)
        }
        return (Int64(id), reason, raw["detail"]?.stringValue, conflicts, try parseIssues(raw))
    }

    // The issues of a scripted decision or answer, `[{ operation, detail }]`; empty without.
    static func parseIssues(_ raw: Input) throws -> [GesChangeIssue] {
        guard let list = raw["issues"] else { return [] }
        return try Validation.array(list).map { item in
            try Validation.fields(item, ["operation"], optional: ["detail"])
            guard let operation = item["operation"]?.integerValue else { throw ConformanceExecutionError.invalidInput("Invalid change issue.") }
            if let detail = item["detail"], detail.stringValue == nil { throw ConformanceExecutionError.invalidInput("Invalid change issue.") }
            return try GesChangeIssue(operation: operation, detail: item["detail"]?.stringValue)
        }
    }

    // The issues of an answer or a check as observed: `[{ operation, detail }]`, the detail only when present.
    static func issues(_ issues: [GesChangeIssue]) -> [[String: Any]] {
        issues.map { issue in
            var item: [String: Any] = ["operation": issue.operation]
            if let detail = issue.detail { item["detail"] = detail }
            return item
        }
    }

    static func validateSubmit(_ target: Input) throws { _ = try request(target) }

    static func validateAnswer(_ target: Input) throws {
        try Validation.fields(target, ["id", "decision"])
        try Validation.require((target["id"]?.integerValue ?? -1) >= 0 && (try decision(target.required("decision"), nil)) != nil)
    }

    // `leaseType` names the leases the request's `session` belongs to, for a request a host with leases decides.
    static func request(_ target: Input, leaseType: GesHandleType? = nil) throws -> GesChangeRequest {
        try Validation.fields(target, ["author", "transaction", "operations"], optional: ["key", "overwrite", "session"])
        let operations = try Validation.array(target.required("operations")).map(operation)
        guard let author = target["author"]?.integerValue, let transaction = target["transaction"]?.integerValue else { throw ConformanceExecutionError.invalidInput("Invalid change request.") }
        var key: GesValue?
        if target["key"] != nil {
            guard let parsed = try GesValue(strictLiteral: target.text("key")) else { throw ConformanceExecutionError.invalidInput("The change key is no data literal.") }
            key = parsed
        }
        let request = try GesChangeRequest(author: author, transaction: Int64(transaction), operations: operations, overwrite: target["overwrite"]?.boolValue == true, key: key)
        guard let leaseType, let session = target["session"]?.integerValue else { return request }
        return try request.withLeaseSession(Int64(session), for: leaseType)
    }

    private static func operation(_ item: Input) throws -> GesChangeOperation {
        try Validation.fields(item, ["verb", "type"], optional: ["entry", "path", "value", "base"])
        let verb: GesChangeVerb
        switch try item.text("verb").lowercased() {
        case "set": verb = .set
        case "add": verb = .add
        case "subtract": verb = .subtract
        case "scale": verb = .scale
        case "raise": verb = .raise
        case "lower": verb = .lower
        case "append": verb = .append
        case "removefirst": verb = .removeFirst
        case "remove": verb = .remove
        case "removeall": verb = .removeAll
        default: throw ConformanceExecutionError.invalidInput("Invalid change verb.")
        }
        let entry = try item["entry"].map { try GesHandle(parsing: $0.stringValue ?? "") }
        let path = try item["path"].map { value -> String in
            guard let text = value.stringValue else { throw ConformanceExecutionError.invalidInput("Invalid change path.") }
            return text
        }
        var operand = GesValue.nothing
        if item["value"] != nil {
            guard let value = try GesValue(strictLiteral: item.text("value")) else { throw ConformanceExecutionError.invalidInput("The change operand is no data literal.") }
            operand = value
        }
        let base = try item["base"].map { try parseBase($0.stringValue ?? "") }
        return try GesChangeOperation(verb: verb, typeName: item.text("type"), entry: entry, path: path, operand: operand, base: base)
    }

    // A base in its text form: `absent`, `bytes:` with lowercase hex or `hash:` with 16 lowercase hex digits.
    static func parseBase(_ text: String) throws -> GesChangeBase {
        if text == "absent" { return .absent }
        if text.hasPrefix("bytes:") {
            let hex = Array(text.dropFirst(6))
            guard hex.count % 2 == 0 else { throw ConformanceExecutionError.invalidInput("Invalid change base.") }
            let bytes = try stride(from: 0, to: hex.count, by: 2).map { offset -> UInt8 in
                guard let byte = UInt8(String(hex[offset..<offset + 2]), radix: 16) else { throw ConformanceExecutionError.invalidInput("Invalid change base.") }
                return byte
            }
            return try GesChangeBase(bytes: bytes)
        }
        if text.hasPrefix("hash:"), text.count == 21, let hash = UInt64(text.dropFirst(5), radix: 16) { return GesChangeBase(hash: hash) }
        throw ConformanceExecutionError.invalidInput("Invalid change base.")
    }

    static func baseText(_ base: GesChangeBase) -> String {
        switch base.kind {
        case .absent: return "absent"
        case .bytes: return "bytes:" + base.bytes.map { ($0 < 16 ? "0" : "") + String($0, radix: 16) }.joined()
        case .hash:
            let digits = String(base.hash, radix: 16)
            return "hash:" + String(repeating: "0", count: 16 - digits.count) + digits
        }
    }

    // A scripted decision: `accept`, the word for no decision, or `{ reject, detail, issues }`; a validator or participant that
    // fails throws. Issues at places, `[{ entry, path, detail }]`, map through the request's issues(at:); without a request they
    // are only checked.
    fileprivate static func decision(_ raw: Input, _ none: String?, _ request: GesChangeRequest? = nil) throws -> GesChangeDecision? {
        if let word = raw.stringValue {
            if word == "accept" { return .accept }
            if let none, word == none || word == "fail" { return nil }
            throw ConformanceExecutionError.invalidInput("Invalid change decision.")
        }
        try Validation.fields(raw, ["reject"], optional: ["detail", "issues"])
        let name = try raw.text("reject").lowercased()
        guard let reason = GesTransactionReason.allCases.first(where: { String(describing: $0).lowercased() == name }), reason != GesTransactionReason.none else {
            throw ConformanceExecutionError.invalidInput("A rejection has a reason.")
        }
        if let detail = raw["detail"], detail.stringValue == nil { throw ConformanceExecutionError.invalidInput("Invalid rejection detail.") }
        let issues: [GesChangeIssue]
        if let places = try placeIssues(raw) {
            issues = try request?.issues(at: places) ?? []
        } else {
            issues = try parseIssues(raw)
        }
        return try GesChangeDecision.reject(reason, detail: raw["detail"]?.stringValue, issues: issues)
    }

    // The issues of a scripted decision at places, `[{ entry, path, detail }]`; nil when they name operations.
    private static func placeIssues(_ decision: Input) throws -> [GesChangePlaceIssue]? {
        guard let list = decision["issues"]?.arrayValue, list.allSatisfy({ $0["entry"] != nil }) else { return nil }
        return try list.map { item in
            try Validation.fields(item, ["entry"], optional: ["path", "detail"])
            guard let entry = item["entry"]?.stringValue else { throw ConformanceExecutionError.invalidInput("Invalid change issue at a place.") }
            if let path = item["path"], path.stringValue == nil { throw ConformanceExecutionError.invalidInput("Invalid change issue at a place.") }
            if let detail = item["detail"], detail.stringValue == nil { throw ConformanceExecutionError.invalidInput("Invalid change issue at a place.") }
            return try GesChangePlaceIssue(entry: GesHandle(parsing: entry), path: item["path"]?.stringValue, detail: item["detail"]?.stringValue)
        }
    }

    fileprivate static func encode(_ proposal: GesChangeProposal) throws -> [String: Any] {
        [
            "id": proposal.transactionId, "author": proposal.author, "transaction": proposal.transaction,
            "entries": try entries(proposal.changes),
        ]
    }

    private static func entries(_ changes: [GesChangeEntry]) throws -> [[String: Any]] {
        try changes.map { change -> [String: Any] in
            ["entry": change.entry.description, "current": try RuntimeValues.encode(change.current), "proposed": try RuntimeValues.encode(change.proposed), "fields": change.fields]
        }
    }
}

private struct ScriptedChangeError: Error, CustomStringConvertible {
    let description: String
}

// Records each sent request with its operations, copied during the call; a route named `fail` throws, and a route named
// `subscribed` keeps the whole store of each of its types current, like a static network subscription.
private final class ScriptedRoute: GesChangeRoute {
    private unowned let owner: AdapterChanges
    private let name: String

    init(_ owner: AdapterChanges, _ name: String) {
        self.owner = owner
        self.name = name
    }

    func send(_ transactionId: Int64, key: GesValue?, operations: [GesChangeOperation], overwrite: Bool) throws {
        var sent: [String: Any] = ["id": transactionId, "route": name, "operations": try operations.map(Self.sent)]
        if overwrite { sent["overwrite"] = true }
        if let key { sent["key"] = try RuntimeValues.encode(key) }
        owner.sends.append(sent)
        if name == "fail" { throw ScriptedChangeError(description: "The scripted route fails.") }
    }

    func compensate(_ transactionId: Int64, typeName: String) throws {
        owner.compensations.append(["event": "compensate", "id": transactionId, "route": name, "type": typeName])
        if name == "fail" { throw ScriptedChangeError(description: "The scripted route fails.") }
    }

    func subscribe(_ target: GesSubscriptionTarget) throws -> Bool {
        // A connection refuses a view its network does not list itself (specs/Network.md#choosing-a-view).
        if let views = owner.handles!.views(target.typeName), !views.lists(target.projection) {
            record("refuse", target)
            return false
        }
        record("subscribe", target)
        if name == "fail" { throw ScriptedChangeError(description: "The scripted route fails.") }
        return true
    }

    func unsubscribe(_ target: GesSubscriptionTarget) throws {
        record("unsubscribe", target)
        if name == "fail" { throw ScriptedChangeError(description: "The scripted route fails.") }
    }

    func subscribesStore(_ typeName: String, projection: String) throws -> Bool { name == "subscribed" }

    func hasViews(_ typeName: String) throws -> Bool { owner.handles!.views(typeName) != nil }

    func readView(_ typeName: String, projection: String) throws -> String? { owner.handles!.views(typeName)!.read(projection) }

    private func record(_ kind: String, _ target: GesSubscriptionTarget) {
        owner.subscriptions.append(["event": kind, "route": name, "type": target.typeName, "target": target.description])
    }

    private static func sent(_ operation: GesChangeOperation) throws -> [String: Any] {
        var item: [String: Any] = ["verb": String(describing: operation.verb), "type": operation.typeName]
        if !operation.projection.isEmpty { item["projection"] = operation.projection }
        if let entry = operation.entry { item["entry"] = entry.description }
        if let path = operation.path { item["path"] = path }
        switch operation.verb {
        case .removeFirst, .remove, .removeAll: break
        default: item["value"] = try RuntimeValues.encode(operation.operand)
        }
        if let base = operation.base { item["base"] = AdapterChanges.baseText(base) }
        return item
    }
}

private final class ScriptedValidator: GesChangeValidator {
    private let decision: Input

    init(_ decision: Input) { self.decision = decision }

    func validate(_ typeName: String, request: GesChangeRequest) throws -> GesChangeDecision? {
        if decision.stringValue == "fail" { throw ScriptedChangeError(description: "The scripted validator fails.") }
        return try AdapterChanges.decision(decision, "undecided", request)
    }
}

// Records each proposal; an accepting participant writes the proposed states itself and reports them to the host.
private final class ScriptedParticipant: GesChangeParticipant {
    private unowned let owner: AdapterChanges
    private let decision: Input

    init(_ owner: AdapterChanges, _ decision: Input) {
        self.owner = owner
        self.decision = decision
    }

    func decide(_ proposal: GesChangeProposal) throws -> GesChangeDecision? {
        owner.proposals.append(try AdapterChanges.encode(proposal))
        if decision.stringValue == "fail" { throw ScriptedChangeError(description: "The scripted participant fails.") }
        let result = try AdapterChanges.decision(decision, "later", proposal.request)
        if let result, result.accepted {
            try owner.handles!.apply(owner.host!, proposal.changes)
        } else if result == nil {
            owner.pending[proposal.transactionId] = proposal
        }
        return result
    }
}
