// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptNetwork
import GameEventScriptRuntime

// Runs scripted steps over a client and a server connection and records their events and packets as trace lines.
enum NetworkApiObservations {
    private static let steps: Set<String> = [
        "advance", "accept", "refuse", "close", "send", "publish", "subscribe", "unsubscribe", "receive", "transmit", "transportClosed", "budget", "deliver", "cookie", "cancel", "beginTick", "include", "endTick", "own", "fetch", "resolve", "read",
        "list", "change", "answer", "compensate", "compensationAnswer", "storeSubscribe",
        "storeUnsubscribe", "storeChanged", "unpublish", "setParty", "leases", "lease", "leaseView", "dropTransport",
    ]
    private static let reconnectFields = ["firstDelayMicroseconds", "factorPercent", "maxDelayMicroseconds", "maxAttempts", "jitterPercent", "resume"]
    private static let verbs: [GesChangeVerb] = [.set, .add, .subtract, .scale, .raise, .lower, .append, .removeFirst, .remove, .removeAll]

    static func validate(_ input: Input) throws {
        try Validation.fields(input, ["sources", "clientSources", "network", "options", "clientOptions", "token", "link", "steps"], optional: ["serverEnd", "clientEnd"])
        if let serverEnd = input["serverEnd"] {
            try Validation.fields(serverEnd, ["subscribeAll"], optional: ["maxSuspended", "resume", "values"])
            _ = try boolean(serverEnd.required("subscribeAll"))
            if let maxSuspended = serverEnd["maxSuspended"] { _ = try integer(maxSuspended) }
            if let resume = serverEnd["resume"] { _ = try boolean(resume) }
            if let values = serverEnd["values"] { _ = try boolean(values) }
        }
        if let clientEnd = input["clientEnd"] {
            try Validation.fields(clientEnd, [], optional: ["reconnect"])
            if let reconnect = clientEnd["reconnect"] { try Validation.fields(reconnect, [], optional: reconnectFields) }
        }
        _ = try options(input.required("options"))
        _ = try options(input.required("clientOptions"))
        _ = try bytes(input.text("token"))
        for step in input.values("steps") {
            guard steps.contains(try step.text("action")) else { throw ConformanceExecutionError.invalidInput("Unknown network step") }
        }
    }

    // The reconnect policy of a client end: the given fields, the others at their defaults.
    private static func reconnect(_ raw: Input) throws -> GesNetworkReconnect {
        let defaults = try GesNetworkReconnect()

        func value(_ name: String, _ fallback: Int64) throws -> Int64 { try raw[name].map(integer) ?? fallback }

        func small(_ name: String, _ fallback: Int) throws -> Int {
            let value = try value(name, Int64(fallback))
            guard let small = Int32(exactly: value) else { throw GesApiError.invalidArgument("\(name) is out of range.") }
            return Int(small)
        }

        return try GesNetworkReconnect(
            firstDelayMicroseconds: value("firstDelayMicroseconds", defaults.firstDelayMicroseconds),
            factorPercent: small("factorPercent", defaults.factorPercent),
            maxDelayMicroseconds: value("maxDelayMicroseconds", defaults.maxDelayMicroseconds),
            maxAttempts: small("maxAttempts", defaults.maxAttempts),
            jitterPercent: small("jitterPercent", defaults.jitterPercent),
            resume: raw["resume"].map(boolean) ?? true
        )
    }

    static func run(_ input: Input) throws -> [String: Any] {
        let client: GesNetworkConnection
        var server: GesNetworkConnection
        var clientEnd: GesNetworkClientEnd?
        // With clientEnd the client connection belongs to a client end, which serves the client's session steps and reports
        // its events; each later attempt of its connector opens a new server connection.
        let clock = StepClock()
        let connector = StepConnector()
        // The sets stay alive for the whole run: a bound network and its handle types refer to them weakly.
        let serverSet: GesSchemaSet
        let clientSet: GesSchemaSet
        let serverNetwork: GesBoundNetwork
        do {
            let name = try input.text("network")
            serverSet = try schemaSet(input.values("sources"))
            clientSet = try schemaSet(input.values("clientSources"))
            serverNetwork = try serverSet.network(name).bind()
            let clientNetwork = try clientSet.network(name).bind()
            let token = try bytes(input.text("token"))
            let clientOptions = try options(input.required("clientOptions"))
            if let clientEndInput = input["clientEnd"] {
                let policy = try clientEndInput["reconnect"].map(reconnect)
                connector.transport = clientOptions.transport
                let made = try GesNetworkClientEnd(network: clientNetwork, connector: connector, options: clientOptions, token: token, clock: clock, reconnect: policy)
                clientEnd = made
                client = made.connection
            } else {
                client = try GesNetworkConnection.makeClient(network: clientNetwork, token: token, now: 0, options: clientOptions)
            }
            server = try GesNetworkConnection.makeServer(network: serverNetwork, now: 0, options: options(input.required("options")))
        } catch let error as GesSchemaError {
            return ["status": "ok", "network": ["error": ["code": error.code]]]
        } catch GesApiError.invalidArgument {
            return ["status": "ok", "network": ["error": ["code": "invalidArgument"]]]
        }

        let link = try input.required("link")
        var simulator: GesNetworkSimulator?
        if link.objectValue != nil {
            do {
                simulator = try makeSimulator(client, server, link)
            } catch GesApiError.invalidArgument {
                return ["status": "ok", "network": ["error": ["code": "invalidArgument"]]]
            }
        } else if link.stringValue == "loopback" {
            simulator = try GesNetworkSimulator(client: client, server: server, seed: 0, latencyMicroseconds: 0, jitterMicroseconds: 0)
        } else {
            simulator = nil
        }

        var trace: [String] = []
        var clientSent: [[UInt8]] = []
        var serverSent: [[UInt8]] = []
        var now: Int64 = 0
        var requests: [String: GesChangeRequest] = [:]
        var compensations: [String: GesCompensationRequest] = [:]
        var owners: [String: Objects] = [:]
        // The owner hosts without a Program that decide a side's change requests (own steps with decide: host).
        var deciders: [String: ChangeOwner] = [:]
        // The leases of a leases step with their policy, whose lines follow the step's and those of the polls.
        var serverLeases: (observed: LeaseObservations, leases: GesLeases)?
        let leaseViews = LeaseViewObservations()
        // The unchanged answers of owners that answer unchanged, traced after their step.
        let unchanged = Log()
        // With serverEnd the server connection belongs to a server end, which takes its events and serves the server's
        // topic steps; the packets still move only by the transmit and receive steps.
        let acceptor = StepAcceptor(server)
        let end: GesNetworkServerEnd?
        do {
            end = try input["serverEnd"].map {
                try GesNetworkServerEnd(
                    network: serverNetwork,
                    acceptor: acceptor,
                    clock: clock,
                    subscribeAll: boolean($0.required("subscribeAll")),
                    maxSuspended: Int(try $0["maxSuspended"].map(integer) ?? 256)
                )
            }
        } catch GesApiError.invalidArgument {
            return ["status": "ok", "network": ["error": ["code": "invalidArgument"]]]
        }
        defer { end?.release() }
        let resumes = try input["serverEnd"]?["resume"].map(boolean) ?? false
        let decodes = try input["serverEnd"]?["values"].map(boolean) ?? false
        // The server connection of the session's API steps: the case's or a later attempt's, or after a resumption the
        // resumed one, whose transport the later attempt's connection carries (specs/Network.md#resuming).
        var serverSession = server
        defer { clientEnd?.release() }
        // The first attempt of the client end gets the case's server connection; each later one a new server connection at the
        // time of the attempt, with a new simulator over it, and the packets of the last transmit steps are gone.
        var attempts = 0
        connector.connect = { connection in
            attempts += 1
            if attempts == 1 { return StepLink(connection) }
            server = try GesNetworkConnection.makeServer(network: serverNetwork, now: clock.elapsedMicroseconds, options: options(input.required("options")))
            serverSession = server
            clientSent.removeAll()
            serverSent.removeAll()
            if simulator != nil {
                simulator =
                    try link.objectValue != nil
                    ? makeSimulator(client, server, link) : GesNetworkSimulator(client: client, server: server, seed: 0, latencyMicroseconds: 0, jitterMicroseconds: 0)
            }
            acceptor.add(server)
            return StepLink(connection)
        }
        defer { connector.connect = nil }
        for step in input.values("steps") {
            let action = try step.text("action")
            let onClient = step["side"]?.stringValue == "client"
            // The transport steps act on the connection the packets travel through, the others on the session's.
            let transport = onClient ? client : server
            let connection = onClient ? client : serverSession
            let name = action == "cookie" ? "cookie" : onClient ? "client" : "server"
            let set = onClient ? clientSet : serverSet
            do {
                var served = false
                if let clientEnd, onClient { served = try clientEndStep(clientEnd, action, step, &trace) }
                if !served, let end, !onClient { served = try endStep(end, action, step, &trace) }
                if !served {
                    switch action {
                    case "advance":
                        now = try integer(step.required("now"))
                        clock.elapsedMicroseconds = now
                        if let simulator {
                            try simulator.advance(now)
                        } else {
                            try client.advance(now)
                            try server.advance(now)
                        }
                    case "accept": try server.accept()
                    case "refuse": try server.refuse(step.text("detail"))
                    case "close": try connection.close(step.text("detail"), reconnect: step["reconnect"].map(boolean) ?? false)
                    case "dropTransport":
                        if let simulator {
                            simulator.dropTransport()
                        } else {
                            client.transportClosed()
                            server.transportClosed()
                        }
                        clientSent.removeAll()
                        serverSent.removeAll()
                    case "send", "publish":
                        try send(&trace, name, action, step) { route, bytes in action == "send" ? connection.send(route: route, payload: bytes) : connection.publish(route: route, payload: bytes) }
                    case "cancel":
                        let cancelled = try connection.cancel(route: Int(try integer(step.required("route"))), transferId: Int(try integer(step.required("id"))), code: step["code"]?.stringValue)
                        trace.append("\(name) cancel \(cancelled)")
                    case "subscribe": try connection.subscribe(route: Int(try integer(step.required("route"))))
                    case "unsubscribe": try connection.unsubscribe(route: Int(try integer(step.required("route"))))
                    case "beginTick": try connection.beginTick()
                    case "include": try connection.include(route: Int(try integer(step.required("route"))))
                    case "endTick": trace.append("\(name) endTick \(try connection.endTick())")
                    case "receive": try transport.receive(bytes(step.text("bytes")), now: now)
                    case "transmit":
                        var buffer = [UInt8](repeating: 0, count: transport.maxPacketBytes + 5)
                        if onClient { clientSent.removeAll() } else { serverSent.removeAll() }
                        while true {
                            let length = try transport.transmit(into: &buffer)
                            if length == 0 { break }
                            let sent = Array(buffer[0..<length])
                            if onClient { clientSent.append(sent) } else { serverSent.append(sent) }
                            trace.append("\(name) packet \(packet(sent))")
                        }
                    case "deliver":
                        let from = onClient ? serverSent : clientSent
                        for index in step.values("packets") {
                            let position = Int(try integer(index))
                            guard position < from.count else { throw GesApiError.invalidArgument("No such packet.") }
                            try transport.receive(from[position], now: now)
                        }
                    case "cookie": trace.append("cookie \(try cookie(step, clientSent))")
                    case "transportClosed": transport.transportClosed()
                    case "own":
                        let owned = try handleType(set, step.text("type"))
                        let answersUnchanged = try step["unchanged"].map(boolean) ?? false
                        let traceParty = try step["traceParty"].map(boolean) ?? false
                        let traceResolve = try step["traceResolve"].map(boolean) ?? false
                        let objects = try Objects(
                            owned,
                            step.values("objects"),
                            enumerable: try step["enumerable"].map(boolean) ?? true,
                            log: answersUnchanged ? (unchanged, name) : nil,
                            partyLog: traceParty ? (unchanged, name) : nil,
                            callLog: traceResolve ? (unchanged, name) : nil
                        )
                        owners[name + " " + owned.name] = objects
                        let decider = step["decide"]?.stringValue == "host" ? try ChangeOwner(owned, objects) : nil
                        if let decider { deciders[name] = decider }
                        try connection.own(owned, resolver: objects, party: Int(try step["party"].map(integer) ?? 0), host: decider?.host)
                    case "setParty":
                        try connection.setParty(step["values"] == nil ? .nothing : try GesDocument(parsing: step.text("values")).value)
                        trace.append("\(name) setParty")
                    case "leases":
                        if serverLeases != nil { throw GesApiError.invalidOperation("A case has one leases step.") }
                        let made = try LeaseObservations.make(handleType(serverSet, step.text("type")), clock, step)
                        serverLeases = made
                        if let end { try end.addLeases(made.leases) } else { try serverSession.useLeases(made.leases, session: made.leases.openSession()) }
                        trace.append("\(name) leases")
                    case "leaseView": trace.append(try leaseViews.step(client, clientSet, step))
                    case "lease": try serverLeases!.observed.step(serverLeases!.leases, nil, step.required("step"))
                    case "storeSubscribe": trace.append("\(name) storeSubscribe \(try connection.changeRoute.subscribe(target(set, step)))")
                    case "storeUnsubscribe":
                        try connection.changeRoute.unsubscribe(target(set, step))
                        trace.append("\(name) storeUnsubscribe")
                    case "storeChanged":
                        let changedType = try handleType(set, step.text("type"))
                        guard let changedObjects = owners[name + " " + changedType.name] else { throw GesApiError.invalidArgument("The side owns no objects of the type.") }
                        var created: [GesHandle] = []
                        var changed: [GesHandle] = []
                        var removed: [GesHandle] = []
                        for raw in step.values("set") {
                            let handle = try handle(changedType, raw)
                            if try changedObjects.set(changedType, raw) { created.append(handle) } else { changed.append(handle) }
                        }
                        for raw in step.values("remove") {
                            let handle = try handle(changedType, raw)
                            changedObjects.remove(handle)
                            removed.append(handle)
                        }
                        try connection.storeListener.storeChanged(changedType.name, created: created, changed: changed, removed: removed)
                        trace.append("\(name) storeChanged")
                    case "fetch": trace.append("\(name) fetch \(try connection.fetch(handleType(set, step.text("type")), module: step.text("module"), projection: view(step)))")
                    case "resolve":
                        let handles = try step.values("handles").map { try handle(handleType(set, $0.text("type")), $0) }
                        trace.append("\(name) resolve \(try connection.resolve(handles, projection: view(step)))")
                    case "read":
                        let cache = try connection.store(handleType(set, step.text("type")), projection: view(step))
                        trace.append("\(name) cache \(cache.type.name)\(viewText(view(step))) \(cache.entries.count)")
                        for entry in cache.entries {
                            let part = entry.handle.hasPart ? " " + key(entry.handle.part) : ""
                            trace.append("\(name) entry \(key(entry.handle.id))\(part) \(version(entry.handle.version)) \(try entry.value.json())")
                        }
                    case "list":
                        let root = try step["root"].map { try handle(handleType(set, $0.text("type")), $0) }
                        let listed = try connection.store(handleType(set, step.text("type"))).handles(root: root) ?? []
                        trace.append("\(name) list \(listed.count)")
                        for handle in listed {
                            let part = handle.hasPart ? " " + key(handle.part) : ""
                            trace.append("\(name) listed \(key(handle.id))\(part)")
                        }
                    case "change":
                        let operations = try step.values("operations").map { try operation(set, $0) }
                        var changeKey: GesValue?
                        if step["key"] != nil {
                            guard let parsed = try GesValue(strictLiteral: step.text("key")) else { throw GesApiError.invalidArgument("The change key is no data literal.") }
                            changeKey = parsed
                        }
                        try connection.changeRoute.send(try integer(step.required("transaction")), key: changeKey, operations: operations, overwrite: step["overwrite"]?.boolValue == true)
                        trace.append("\(name) change sent")
                    case "answer":
                        guard let kept = requests[name] else { throw GesApiError.invalidArgument("No change request arrived.") }
                        let answer = try step.text("reason")
                        let reason: GesTransactionReason
                        if answer == "applied" {
                            reason = .none
                        } else if let found = GesTransactionReason.allCases.first(where: { "\($0)".lowercased() == answer.lowercased() }) {
                            reason = found
                        } else {
                            throw GesApiError.invalidArgument("No such reason.")
                        }
                        trace.append("\(name) answer \(try connection.answerChange(kept, reason: reason, detail: step["detail"]?.stringValue, conflicts: step["conflicts"]?.integerValue.map { Int($0) } ?? 0, issues: ChangeOwner.stepIssues(step)))")
                    case "compensate":
                        try connection.changeRoute.compensate(try integer(step.required("transaction")), typeName: step.text("type"))
                        trace.append("\(name) compensation sent")
                    case "compensationAnswer":
                        guard let compensation = compensations[name] else { throw GesApiError.invalidArgument("No compensation arrived.") }
                        let answer = try step.text("reason")
                        let reason: GesTransactionReason
                        if answer == "compensated" {
                            reason = .none
                        } else if let found = GesTransactionReason.allCases.first(where: { "\($0)".lowercased() == answer.lowercased() }) {
                            reason = found
                        } else {
                            throw GesApiError.invalidArgument("No such reason.")
                        }
                        connection.compensationAnswers.compensationAnswered(compensation, reason: reason)
                        trace.append("\(name) compensation answered")
                    default: try connection.setSendBudgetBytesPerSecond(integer(step.required("bytesPerSecond")))
                    }
                }
            } catch GesApiError.invalidOperation {
                trace.append("\(name) error invalidOperation")
            } catch GesApiError.invalidArgument {
                trace.append("\(name) error invalidArgument")
            }
            trace.append(contentsOf: unchanged.lines)
            unchanged.lines.removeAll()
            if let serverLeases { trace.append(contentsOf: serverLeases.observed.takeLines()) }
            if let clientEnd {
                try clientEnd.poll { try clientEndLines($0, &trace, &requests, &compensations, deciders, client) }
            } else {
                try drain(client, "client", &trace, &requests, &compensations, deciders)
            }
            trace.append(contentsOf: leaseViews.takeChanges())
            if let end {
                var resumed: GesNetworkConnection?
                // A connecting client whose hello presented a resume key names the previous client, which the end resumes when
                // the case asks for it.
                let handle: (GesNetworkEndEvent, GesValue) throws -> Void = { next, value in
                    // A case with values traces the decoded value of a message in place of its bytes.
                    if decodes && next.kind == .message {
                        trace.append("server message \(next.route) \(try value.json())")
                        return
                    }
                    let lines = endLines(next)
                    trace.append(contentsOf: lines)
                    if next.kind == .connecting && resumes && next.previous >= 0 {
                        try end.resume(client: next.client, previous: next.previous)
                        resumed = try end.connection(client: next.previous)
                    } else if lines.isEmpty && next.kind != .received {
                        try sessionLines("server", next, &trace, &requests, &compensations, deciders, try end.connection(client: next.client))
                    }
                }
                if decodes { try end.pollValues(handle) } else { try end.poll { try handle($0, .nothing) } }
                if let resumed { serverSession = resumed }
                if let serverLeases { trace.append(contentsOf: serverLeases.observed.takeLines()) }
            } else {
                try drain(server, "server", &trace, &requests, &compensations, deciders)
            }
        }

        return ["status": "ok", "network": ["trace": trace, "client": describe(client), "server": describe(serverSession)]]
    }

    // Records a send or publish step; count repeats the call, and each run of equal results is traced once as "status xN".
    private static func send(_ trace: inout [String], _ name: String, _ action: String, _ step: Input, _ call: (Int, [UInt8]) -> GesNetworkSendStatus) throws {
        let route = Int(try integer(step.required("route")))
        let bytes = try payload(step.required("payload"))
        guard let count = step["count"] else {
            trace.append("\(name) \(action) \(call(route, bytes))")
            return
        }
        var last = GesNetworkSendStatus.queued
        var run = 0
        for _ in 0..<Int(try integer(count)) {
            let status = call(route, bytes)
            if run > 0 && status != last {
                trace.append("\(name) \(action) \(last) x\(run)")
                run = 0
            }
            last = status
            run += 1
        }
        trace.append("\(name) \(action) \(last) x\(run)")
    }

    // Serves a server step of a case with serverEnd through the end; false for the steps the connection serves.
    private static func endStep(_ end: GesNetworkServerEnd, _ action: String, _ step: Input, _ trace: inout [String]) throws -> Bool {
        switch action {
        case "send", "publish":
            try send(&trace, "server", action, step) { route, bytes in action == "send" ? end.send(route: route, payload: bytes) : end.publish(route: route, payload: bytes) }
        case "subscribe": try end.subscribe(client: 0, route: Int(try integer(step.required("route"))))
        case "unsubscribe": try end.unsubscribe(client: 0, route: Int(try integer(step.required("route"))))
        case "unpublish": try end.unpublish(route: Int(try integer(step.required("route"))))
        case "beginTick": try end.beginTick()
        case "include": try end.include(route: Int(try integer(step.required("route"))))
        case "endTick": trace.append("server endTick \(try end.endTick())")
        case "close": end.close(try step.text("detail"), reconnect: try step["reconnect"].map(boolean) ?? false)
        default: return false
        }
        return true
    }

    // Serves a client step of a case with clientEnd through the end; false for the steps the connection serves.
    private static func clientEndStep(_ end: GesNetworkClientEnd, _ action: String, _ step: Input, _ trace: inout [String]) throws -> Bool {
        switch action {
        case "send", "publish":
            try send(&trace, "client", action, step) { route, bytes in action == "send" ? end.send(route: route, payload: bytes) : end.publish(route: route, payload: bytes) }
        case "beginTick": try end.beginTick()
        case "include": try end.include(route: Int(try integer(step.required("route"))))
        case "endTick": trace.append("client endTick \(try end.endTick())")
        case "close": end.close(try step.text("detail"))
        default: return false
        }
        return true
    }

    // Traces the events of a client end as the client connection's events, the reconnect events as their own lines;
    // received adds no line.
    private static func clientEndLines(
        _ next: GesNetworkEndEvent,
        _ trace: inout [String],
        _ requests: inout [String: GesChangeRequest],
        _ compensations: inout [String: GesCompensationRequest],
        _ deciders: [String: ChangeOwner],
        _ connection: GesNetworkConnection
    ) throws {
        let name = "client"
        switch next.kind {
        case .connected: trace.append("\(name) connected")
        case .reconnecting: trace.append("\(name) reconnecting \(next.attempt) \(next.delayMicroseconds) \(next.code) \(next.byPeer ? "peer" : "local") \"\(next.detail)\"")
        case .reconnected: trace.append("\(name) reconnected \(next.resumed ? "resumed" : "new") \(next.security)")
        case .disconnected: trace.append("\(name) closed \(next.code) \(next.byPeer ? "peer" : "local") \"\(next.detail)\"\(next.cause.isEmpty ? "" : " cause")")
        default: try sessionLines(name, next, &trace, &requests, &compensations, deciders, connection)
        }
    }

    // Traces the session events an end reports as the connection's events.
    private static func sessionLines(
        _ name: String,
        _ next: GesNetworkEndEvent,
        _ trace: inout [String],
        _ requests: inout [String: GesChangeRequest],
        _ compensations: inout [String: GesCompensationRequest],
        _ deciders: [String: ChangeOwner],
        _ connection: GesNetworkConnection
    ) throws {
        switch next.kind {
        case .message: trace.append("\(name) message \(next.route) \(text(next.payload))")
        case .transferProgress: trace.append("\(name) progress \(next.route) \(next.transferId) \(next.bytes)/\(next.total)")
        case .transferCancelled: trace.append("\(name) cancelled \(next.route) \(next.transferId) \(next.code) \(next.byPeer ? "peer" : "local")")
        case .tick: trace.append("\(name) tick \(next.tickNumber)")
        case .storeUpdated:
            trace.append("\(name) store \(next.route)")
            storeLines(name, next.changes, next.added, next.changed, next.removed, next.evicted, &trace)
        case .subscriptionRefused:
            guard let subscription = next.subscription else { break }
            trace.append("\(name) subscriptionRefused \(next.route) \(targetText(subscription)) \(next.refusal)")
        case .changeRequested:
            guard let request = next.changeRequest else { break }
            requests[name] = request
            requestLines(name, next.route, request, &trace)
            if let decider = deciders[name] { trace.append(contentsOf: try decider.decide(name, request, connection.changeAnswers)) }
        case .changeAnswered:
            trace.append(
                "\(name) changeAnswered \(next.route) \(next.transaction) \(next.reason == .none ? "applied" : "\(next.reason)") \(next.detail.isEmpty ? "-" : next.detail)\(next.conflicts > 0 ? " \(next.conflicts)" : "")\(ChangeOwner.issuesText(next.issues))"
            )
        case .compensationRequested:
            guard let compensation = next.compensationRequest else { break }
            compensations[name] = compensation
            trace.append("\(name) compensationRequested \(next.route) \(compensation.author) \(compensation.transaction) \(compensation.typeName)")
        case .compensationAnswered:
            trace.append("\(name) compensationAnswered \(next.route) \(next.transaction) \(next.reason == .none ? "compensated" : "\(next.reason)")")
        default: break
        }
    }

    // The trace lines of a store update's watcher changes and cache view.
    private static func storeLines(
        _ name: String,
        _ changes: [GesHandleChange],
        _ added: [GesHandle],
        _ changed: [GesHandle],
        _ removed: [GesStoreRemoval],
        _ evicted: [GesStoreRemoval],
        _ trace: inout [String]
    ) {
        for change in changes { trace.append("\(name) storeChange \(change.kind) \(key(change.handle.id))\(change.handle.hasPart ? " " + key(change.handle.part) : "")") }
        for (label, handles) in [("cacheAdded", added), ("cacheChanged", changed)] {
            for handle in handles { trace.append("\(name) \(label) \(key(handle.id))\(handle.hasPart ? " " + key(handle.part) : "")") }
        }
        for removal in removed {
            trace.append("\(name) cacheRemoved \(key(removal.handle.id))\(removal.handle.hasPart ? " " + key(removal.handle.part) : "") \(removal.reason)")
        }
        for removal in evicted {
            trace.append("\(name) cacheEvicted \(key(removal.handle.id))\(removal.handle.hasPart ? " " + key(removal.handle.part) : "")")
        }
    }

    // The trace lines of a received change request and its operations.
    private static func requestLines(_ name: String, _ route: Int, _ request: GesChangeRequest, _ trace: inout [String]) {
        trace.append("\(name) changeRequested \(route) \(request.author) \(request.transaction) \(request.operations.count)\(request.overwrite ? " overwrite" : "")\(request.key.map { " key " + key($0) } ?? "")")
        for operation in request.operations {
            let entry = operation.entry.map { key($0.id) + ($0.hasPart ? " " + key($0.part) : "") } ?? "-"
            let operand = (try? operation.operand.json()) ?? "?"
            trace.append("\(name) operation \(operation.verb) \(operation.typeName)\(viewText(operation.projection)) \(entry) \(operation.path ?? "-") \(operand)\(operation.base.map { " " + AdapterChanges.baseText($0) } ?? "")")
        }
    }

    // Opens the client end's transport: the step links of the case.
    private final class StepConnector: GesNetworkConnector {
        var transport: GesNetworkTransport = .message
        var connect: ((GesNetworkConnection) throws -> any GesNetworkLink)?

        func connect(_ connection: GesNetworkConnection) throws -> any GesNetworkLink {
            guard let connect else { throw GesApiError.invalidOperation("The case has ended.") }
            return try connect(connection)
        }
    }

    // The trace lines of a server end's own events, as the server connection's events; session events and received add none.
    private static func endLines(_ next: GesNetworkEndEvent) -> [String] {
        switch next.kind {
        case .connecting: ["server connecting \(text(next.payload))\(next.previous >= 0 ? " previous \(next.previous)" : "")"]
        case .clientSuspended: ["server suspended \(next.code) \(next.byPeer ? "peer" : "local") \"\(next.detail)\""]
        case .clientResumed: ["server resumed \(next.security)"]
        case .clientConnected: ["server connected"]
        case .clientDisconnected: ["server closed \(next.code) \(next.byPeer ? "peer" : "local") \"\(next.detail)\"\(next.cause.isEmpty ? "" : " cause")"]
        default: []
        }
    }

    // The clock of a server end: the time of the last advance step.
    private final class StepClock: GesClock {
        var elapsedMicroseconds: Int64 = 0
    }

    // Hands the case's server connections to a server end once each; their links move no packets, which the steps move.
    private final class StepAcceptor: GesNetworkAcceptor {
        private var waiting: [GesNetworkConnection]

        init(_ server: GesNetworkConnection) { waiting = [server] }

        func add(_ connection: GesNetworkConnection) { waiting.append(connection) }

        func accept(now: Int64) throws -> StepLink? { waiting.isEmpty ? nil : StepLink(waiting.removeFirst()) }

        func close() {}
    }

    private final class StepLink: GesNetworkLink {
        let connection: GesNetworkConnection

        init(_ connection: GesNetworkConnection) { self.connection = connection }

        func receive(now: Int64) throws {}

        func transmit() throws {}

        func close() {}
    }

    private static func makeSimulator(_ client: GesNetworkConnection, _ server: GesNetworkConnection, _ link: Input) throws -> GesNetworkSimulator {
        try GesNetworkSimulator(
            client: client,
            server: server,
            seed: integer(link.required("seed")),
            latencyMicroseconds: integer(link.required("latencyMicroseconds")),
            jitterMicroseconds: integer(link.required("jitterMicroseconds")),
            lossPerMille: Int(try link["lossPerMille"].map(integer) ?? 0),
            duplicatePerMille: Int(try link["duplicatePerMille"].map(integer) ?? 0),
            reorder: link["reorder"]?.boolValue ?? false
        )
    }

    // Checks a datagram at a fresh gate and names the result, with the retry's bytes.
    private static func cookie(_ step: Input, _ sent: [[UInt8]]) throws -> String {
        let packet: [UInt8]
        if let hex = step["bytes"]?.stringValue {
            packet = try bytes(hex)
        } else {
            let position = Int(try integer(step.required("packet")))
            guard position < sent.count else { throw GesApiError.invalidArgument("No such packet.") }
            packet = sent[position]
        }
        let cookies = try GesNetworkCookies(key: bytes(step.text("key")), windowMicroseconds: integer(step.required("windowMicroseconds")))
        var retry = [UInt8](repeating: 0, count: GesNetworkCookies.retryBytes)
        switch try cookies.check(packet: packet, address: bytes(step.text("address")), now: integer(step.required("now")), retry: &retry) {
        case .accept: return "accept"
        case .retry: return "retry \(hexadecimal(retry))"
        case .drop: return "drop"
        }
    }

    // A packet up to 512 bytes as hexadecimal, a longer one as its length and FNV-1a 64 hash.
    private static func packet(_ bytes: [UInt8]) -> String {
        bytes.count <= 512 ? hexadecimal(bytes) : bytes.withUnsafeBytes { text($0) }
    }

    private static func schemaSet(_ sources: [Input]) throws -> GesSchemaSet {
        try GesSchemaSet(sources: sources.enumerated().map { GesSchemaSource(name: "schema\($0.offset).gess", text: $0.element.stringValue ?? "") })
    }

    private static func handleType(_ set: GesSchemaSet, _ name: String) throws -> GesHandleType {
        do {
            return try set.handleType(name)
        } catch {
            throw GesApiError.invalidArgument("No such handle type.")
        }
    }

    // A handle of {"id", "part"}: the id belongs to the root of an attached or keyed type. One given as a value is made by
    // the type.
    fileprivate static func handle(_ type: GesHandleType, _ raw: Input) throws -> GesHandle {
        let id = try self.id(type.root ?? type, raw.required("id"))
        let part = try raw["part"].map(keyValue) ?? .nothing
        guard let root = type.root else { return try GesHandle(typeName: type.name, id: id) }
        let rootHandle = try GesHandle(typeName: root.name, id: id)
        return type.isKeyed ? try GesHandle(typeName: type.name, keyedBy: rootHandle, part: part) : try GesHandle(typeName: type.name, attachedTo: rootHandle, part: part)
    }

    private static func id(_ type: GesHandleType, _ raw: Input) throws -> GesValue {
        raw.objectValue == nil ? try keyValue(raw) : try type.handle(RuntimeValues.decode(raw)).id
    }

    private static func keyValue(_ raw: Input) throws -> GesValue {
        if raw.numberValue != nil { return .integer(try integer(raw)) }
        guard let text = raw.stringValue else { throw ConformanceExecutionError.invalidInput("Expected a number or a string") }
        return .text(text)
    }

    private static func key(_ value: GesValue) -> String { value.integerValue.map { String($0) } ?? value.textValue ?? "" }

    private static func version(_ value: GesValue) -> String {
        if value.isNothing { return "-" }
        if let integer = value.integerValue { return String(integer) }
        return hexadecimal(value.bytesValue ?? [])
    }

    private static func boolean(_ raw: Input) throws -> Bool {
        guard let value = raw.boolValue else { throw ConformanceExecutionError.invalidInput("Expected a Boolean") }
        return value
    }

    // The view a step names, empty for none, and its text behind a type's name in a trace line.
    private static func view(_ step: Input) -> String { step["projection"]?.stringValue ?? "" }

    private static func viewText(_ view: String) -> String { view.isEmpty ? "" : "(:\(view))" }

    // The target of a store subscription step: {"type"} for the store, with "root" for a root's parts or "handle" for one entry,
    // and with the "projection" it reads through.
    private static func target(_ set: GesSchemaSet, _ step: Input) throws -> GesSubscriptionTarget {
        let type = try handleType(set, step.text("type"))
        if let raw = step["handle"] { return try GesSubscriptionTarget.forHandle(handle(type, raw), root: false, projection: view(step)) }
        if let raw = step["root"], let rootType = type.root {
            let rootHandle = try GesHandle(typeName: rootType.name, id: id(rootType, raw))
            let handle = type.isKeyed ? try GesHandle(typeName: type.name, keyedBy: rootHandle) : try GesHandle(typeName: type.name, attachedTo: rootHandle)
            return try GesSubscriptionTarget.forHandle(handle, root: true, projection: view(step))
        }
        return try GesSubscriptionTarget.forStore(type.name, projection: view(step))
    }

    // Lines a step's resolvers log, traced after the step.
    private final class Log {
        var lines: [String] = []
    }

    // The objects of an owner: states parsed from GES literals, an optional revision, and objects the receiver may not read.
    // An owner that is not enumerable cannot list them. One with a log answers unchanged while the held version is the
    // object's revision and logs "side unchanged id".
    private final class Objects: GesHandleResolver {
        private var order: [GesHandle] = []
        private var objects: [GesHandle: (state: GesValue, revision: Int64?, visible: Bool, visibleIf: String?)] = [:]
        private let enumerable: Bool
        private let log: (lines: Log, side: String)?
        // Traces the party values each resolve call passes: "side partyValues id json".
        private let partyLog: (lines: Log, side: String)?
        // Traces each resolve call with the projection it asks for: "side resolves id full|projection[ held]".
        private let callLog: (lines: Log, side: String)?

        init(
            _ type: GesHandleType,
            _ raw: [Input],
            enumerable: Bool,
            log: (lines: Log, side: String)? = nil,
            partyLog: (lines: Log, side: String)? = nil,
            callLog: (lines: Log, side: String)? = nil
        ) throws {
            self.callLog = callLog
            self.enumerable = enumerable
            self.log = log
            self.partyLog = partyLog
            for item in raw { _ = try set(type, item) }
        }

        // Sets an object; true when it is new.
        func set(_ type: GesHandleType, _ item: Input) throws -> Bool {
            let handle = try NetworkApiObservations.handle(type, item)
            let created = objects[handle] == nil
            if created { order.append(handle) }
            let visible = try item["visible"].map(NetworkApiObservations.boolean) ?? true
            let visibleIf = item["visibleIf"]?.stringValue
            objects[handle] = (try GesValue(literal: item.text("state")), try item["revision"].map(NetworkApiObservations.integer), visible, visibleIf)
            return created
        }

        func remove(_ handle: GesHandle) {
            if objects.removeValue(forKey: handle) != nil { order.removeAll { $0 == handle } }
        }

        func resolve(_ call: GesHandleResolveCall) throws {
            if let partyLog { partyLog.lines.lines.append("\(partyLog.side) partyValues \(NetworkApiObservations.key(call.handle.id)) \(try call.partyValues.json())") }
            if let callLog {
                let held = call.heldVersion.isNothing ? "" : " held"
                callLog.lines.lines.append("\(callLog.side) resolves \(NetworkApiObservations.key(call.handle.id)) \(call.projection?.name ?? "full")\(held)")
            }
            guard let entry = objects[call.handle] else { return try call.setMissing() }
            // An object visible only to a party whose Boolean party value of the name is true.
            if !entry.visible || entry.visibleIf.map({ call.partyValues.asMap?.get($0) != .boolean(true) }) == true { return try call.setNotVisible() }
            if let log, let revision = entry.revision, call.heldVersion.integerValue == revision {
                log.lines.lines.append("\(log.side) unchanged \(NetworkApiObservations.key(call.handle.id))")
                return try call.setUnchanged()
            }
            if let revision = entry.revision { return try call.setState(entry.state, version: .integer(revision)) }
            try call.setState(entry.state)
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { enumerable ? order : nil }
    }

    private static func options(_ raw: Input) throws -> GesNetworkOptions {
        var options = GesNetworkOptions()
        for entry in raw.objectValue ?? [] {
            switch entry.key {
            case "transport":
                switch entry.value.stringValue {
                case "stream": options.transport = .stream
                case "datagram": options.transport = .datagram
                default: options.transport = .message
                }
            case "maxPacketBytes": options.maxPacketBytes = Int(try integer(entry.value))
            case "maxBaselineBytes": options.maxBaselineBytes = try integer(entry.value)
            case "maxPendingReceiveBytes": options.maxPendingReceiveBytes = try integer(entry.value)
            case "maxFramesPerSecond": options.maxFramesPerSecond = Int(try integer(entry.value))
            case "maxSendQueueBytes": options.maxSendQueueBytes = try integer(entry.value)
            case "timeoutMicroseconds": options.timeoutMicroseconds = try integer(entry.value)
            case "keepaliveMicroseconds": options.keepaliveMicroseconds = try integer(entry.value)
            case "ackDelayMicroseconds": options.ackDelayMicroseconds = try integer(entry.value)
            case "sendBudgetBytesPerSecond": options.sendBudgetBytesPerSecond = try integer(entry.value)
            case "maxTransferBytes": options.maxTransferBytes = try integer(entry.value)
            case "maxStoreBytes": options.maxStoreBytes = try integer(entry.value)
            case "maxSubscriptions": options.maxSubscriptions = Int(try integer(entry.value))
            case "maxSubscribedBytes": options.maxSubscribedBytes = try integer(entry.value)
            case "resumeWindowMicroseconds": options.resumeWindowMicroseconds = try integer(entry.value)
            case "deflateTransfers":
                guard let value = entry.value.boolValue else { throw ConformanceExecutionError.invalidInput("Expected a Boolean") }
                options.deflateTransfers = value
            case "clientSecurity":
                switch entry.value.stringValue {
                case "development": options.clientSecurity = .development
                case "pinned": options.clientSecurity = try .pinned(try bytes(raw["serverPublicKey"]?.stringValue ?? ""))
                default: options.clientSecurity = .unencrypted
                }
            case "serverSecurity":
                switch entry.value.stringValue {
                case "key": options.serverSecurity = .key(try GesNetworkKey(privateKey: try bytes(raw["key"]?.stringValue ?? "")))
                default: options.serverSecurity = .unencrypted
                }
            case "key", "serverPublicKey": break
            case "testKeySeed":
                guard let text = entry.value.numberValue, let value = UInt64(text) else { throw ConformanceExecutionError.invalidInput("Expected an unsigned integer") }
                options.insecureTestKeySeed = value
            default: throw ConformanceExecutionError.invalidInput("Unknown network option")
            }
        }
        return options
    }

    fileprivate static func integer(_ raw: Input) throws -> Int64 {
        guard let text = raw.numberValue, let value = Int64(text) else { throw ConformanceExecutionError.invalidInput("Expected an integer") }
        return value
    }

    private static func payload(_ raw: Input) throws -> [UInt8] {
        if let hex = raw["hex"]?.stringValue { return try bytes(hex) }
        let length = Int(try integer(raw.required("length")))
        let seed = Int(try integer(raw.required("seed")))
        return (0..<length).map { UInt8(($0 + seed) % 251) }
    }

    // An operation of {"verb", "type", "entry", "path", "operand"}: the operand is a GES literal.
    private static func operation(_ set: GesSchemaSet, _ raw: Input) throws -> GesChangeOperation {
        let name = try raw.text("verb")
        guard let verb = verbs.first(where: { "\($0)".lowercased() == name.lowercased() }) else { throw GesApiError.invalidArgument("No such verb.") }
        let entry = try raw["entry"].map { try handle(handleType(set, $0.text("type")), $0) }
        return try GesChangeOperation(
            verb: verb,
            typeName: raw.text("type"),
            entry: entry,
            path: raw["path"]?.stringValue,
            operand: raw["operand"] == nil ? .nothing : try GesValue(literal: raw.text("operand")),
            base: try raw["base"].map { try AdapterChanges.parseBase($0.stringValue ?? "") },
            projection: raw["projection"]?.stringValue ?? ""
        )
    }

    private static func drain(
        _ connection: GesNetworkConnection,
        _ name: String,
        _ trace: inout [String],
        _ requests: inout [String: GesChangeRequest],
        _ compensations: inout [String: GesCompensationRequest],
        _ deciders: [String: ChangeOwner]
    ) throws {
        while true {
            let next = connection.nextEvent()
            switch next.kind {
            case .none: return
            case .connecting: trace.append("\(name) connecting \(text(next.payload))")
            case .connected: trace.append("\(name) connected")
            case .message: trace.append("\(name) message \(next.route) \(text(next.payload))")
            case .closed: trace.append("\(name) closed \(next.code) \(next.byPeer ? "peer" : "local") \"\(next.detail)\"\(next.cause.isEmpty ? "" : " cause")")
            case .transferProgress: trace.append("\(name) progress \(next.route) \(next.transferId) \(next.bytes)/\(next.total)")
            case .transferCancelled: trace.append("\(name) cancelled \(next.route) \(next.transferId) \(next.code) \(next.byPeer ? "peer" : "local")")
            case .tick: trace.append("\(name) tick \(next.tickNumber)")
            case .storeUpdated:
                trace.append("\(name) store \(next.route)")
                storeLines(name, next.changes, next.added, next.changed, next.removed, next.evicted, &trace)
            case .subscriptionRefused:
                guard let subscription = next.subscription else { break }
                trace.append("\(name) subscriptionRefused \(next.route) \(targetText(subscription)) \(next.refusal)")
            case .changeRequested:
                guard let request = next.changeRequest else { break }
                requests[name] = request
                requestLines(name, next.route, request, &trace)
                if let decider = deciders[name] { trace.append(contentsOf: try decider.decide(name, request, connection.changeAnswers)) }
            case .changeAnswered:
                trace.append(
                    "\(name) changeAnswered \(next.route) \(next.transaction) \(next.reason == .none ? "applied" : "\(next.reason)") \(next.detail.isEmpty ? "-" : next.detail)\(next.conflicts > 0 ? " \(next.conflicts)" : "")\(ChangeOwner.issuesText(next.issues))"
                )
            case .compensationRequested:
                guard let compensation = next.compensationRequest else { break }
                compensations[name] = compensation
                trace.append("\(name) compensationRequested \(next.route) \(compensation.author) \(compensation.transaction) \(compensation.typeName)")
            case .compensationAnswered:
                trace.append("\(name) compensationAnswered \(next.route) \(next.transaction) \(next.reason == .none ? "compensated" : "\(next.reason)")")
            }
        }
    }

    // A subscription target in a trace line: `store <type>`, `root <type> <id>` or `entry <type> <id>[ <part>]`, the type
    // followed by `(:<view>)` when the target names one.
    private static func targetText(_ target: GesSubscriptionTarget) -> String {
        let type = target.typeName + viewText(target.projection)
        return switch target.kind {
        case .store: "store \(type)"
        case .root: "root \(type) \(key(target.handle!.id))"
        case .entry: "entry \(type) \(key(target.handle!.id))\(target.handle!.hasPart ? " " + key(target.handle!.part) : "")"
        }
    }

    // Up to 32 bytes as hexadecimal, longer payloads as their length and FNV-1a 64 hash.
    private static func text(_ bytes: UnsafeRawBufferPointer) -> String {
        if bytes.isEmpty { return "-" }
        if bytes.count <= 32 { return hexadecimal(bytes) }
        var hash: UInt64 = 0xcbf2_9ce4_8422_2325
        for value in bytes { hash = (hash ^ UInt64(value)) &* 0x100_0000_01b3 }
        let digits = String(hash, radix: 16)
        return "\(bytes.count):\(String(repeating: "0", count: 16 - digits.count))\(digits)"
    }

    private static func hexadecimal<Bytes: Sequence>(_ bytes: Bytes) -> String where Bytes.Element == UInt8 {
        bytes.map { $0 < 16 ? "0" + String($0, radix: 16) : String($0, radix: 16) }.joined()
    }

    private static func bytes(_ hex: String) throws -> [UInt8] {
        let digits = Array(hex.utf8)
        guard digits.count % 2 == 0 else { throw ConformanceExecutionError.invalidInput("Odd hexadecimal length") }
        return try stride(from: 0, to: digits.count, by: 2).map {
            guard let value = UInt8(String(decoding: digits[$0..<($0 + 2)], as: UTF8.self), radix: 16) else { throw ConformanceExecutionError.invalidInput("Invalid hexadecimal") }
            return value
        }
    }

    private static func describe(_ connection: GesNetworkConnection) -> [String: Any] {
        let state: String
        switch connection.state {
        case .hello: state = "hello"
        case .awaitHello: state = "awaitHello"
        case .awaitAccept: state = "awaitAccept"
        case .connected: state = "connected"
        case .suspended: state = "suspended"
        case .closed: state = "closed"
        }
        let security: String
        switch connection.security {
        case .verified: security = "verified"
        case .encrypted: security = "encrypted"
        case .none: security = "none"
        }
        return [
            "state": state, "security": security, "roundTripMicroseconds": connection.roundTripMicroseconds, "queuedSendBytes": connection.queuedSendBytes,
            "pendingReceiveBytes": connection.pendingReceiveBytes,
        ]
    }
}
