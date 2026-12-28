// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime

final class VirtualClock: GesClock {
    var elapsedMicroseconds: Int64 = 0

    func advance(_ amount: String) -> Bool {
        let delta = Int64(amount)!
        guard delta <= Int64.max - elapsedMicroseconds else { return false }
        elapsedMicroseconds += delta
        return true
    }
}

final class HostScenario {
    let clock = VirtualClock()
    let test: Input
    let programs: [(id: String, program: GameEventScriptProgram)]
    let host: GameEventScriptHost
    let collector: RuntimeObservations
    let handles: AdapterHandles?
    let changes: AdapterChanges
    var actionResults: [[String: Any]] = []
    var instances: [String: GesProgramInstance] = [:]
    private var functions: [String: GesPreparedFunction] = [:]
    var subscriptions: [String: GesSubscription] = [:]
    var path = "initialization"
    var printed = ""
    // The HandlerRevision of the previous handlerRevisionChanged action, or of the host when it was built.
    var revision: Int64 = 0

    init(_ test: Input, programs: [(id: String, program: GameEventScriptProgram)], handles: AdapterHandles? = nil) throws {
        self.test = test
        self.programs = programs
        self.handles = handles
        changes = AdapterChanges(handles)
        collector = RuntimeObservations(sink: test["publishSink"]?.stringValue ?? "accept")
        collector.changes = changes
        host = try Self.makeHost(test, observer: collector, publishSink: collector.sink == "absent" ? nil : collector, clock: clock, handles: handles, changes: changes)
        changes.host = host
        revision = host.handlerRevision
    }

    // The runtime limits a case sets beside the defaults.
    static func limits(_ test: Input) -> GesRuntimeLimits {
        var limits = GesRuntimeLimits()
        let setters: [String: WritableKeyPath<GesRuntimeLimits, Int>] = [
            "maxProcessedMessagesPerRun": \.maxProcessedMessagesPerRun, "maxQueuedMessages": \.maxQueuedMessages, "maxExecutionSteps": \.maxExecutionSteps, "maxRegisterValues": \.maxRegisterValues, "maxLoopIterations": \.maxLoopIterations,
            "maxCallDepth": \.maxCallDepth, "maxRandomScopeDepth": \.maxRandomScopeDepth, "maxRangeItems": \.maxRangeItems, "maxGeneratedCollectionItems": \.maxGeneratedCollectionItems, "maxValueDepth": \.maxValueDepth,
            "maxDiceCount": \.maxDiceCount, "maxDiceSides": \.maxDiceSides, "maxNamedTimers": \.maxNamedTimers,
            "maxPendingTransactions": \.maxPendingTransactions, "maxTransactionLog": \.maxTransactionLog, "maxIdempotencyKeys": \.maxIdempotencyKeys,
            "maxIdempotencyKeysPerParty": \.maxIdempotencyKeysPerParty, "maxCompensationImages": \.maxCompensationImages,
        ]
        for entry in test["limits"]?.objectValue ?? [] { if let key = setters[entry.key], let number = entry.value.integerValue { limits[keyPath: key] = number } }
        return limits
    }

    static func makeHost(_ test: Input, observer: (any GesRuntimeObserver)?, publishSink: (any GesPublishSink)?, clock: (any GesClock)? = nil, handles: AdapterHandles? = nil, changes: AdapterChanges? = nil) throws -> GameEventScriptHost {
        let limits = Self.limits(test)
        let random = test["random"]
        var seed = random?["seed"].flatMap { Int64($0.numberValue ?? $0.stringValue ?? "") }
        if let entropy = random?["entropy"]?.stringValue {
            let scalars = Array(entropy.utf8)
            var bytes: [UInt8] = []
            for index in stride(from: 0, to: scalars.count, by: 2) {
                guard index + 1 < scalars.count, let byte = UInt8(String(decoding: scalars[index...index + 1], as: UTF8.self), radix: 16) else { throw ConformanceExecutionError.invalidInput("Invalid entropy bytes") }
                bytes.append(byte)
            }
            seed = try GesRandomGenerator.seedFromEntropy(bytes)
        }
        let sequence = try (random?["sequence"]?.arrayValue ?? []).map { try RuntimeValues.parseNumber($0.numberValue ?? $0.stringValue!) }
        let builder = GameEventScriptHost.makeBuilder()
            .withRandomSequence(sequence, fallbackSeed: seed ?? 0)
            .withRuntimeLimits(limits)
            .withExtensionRegistry(GesHostLibrary.extensions(next: GesGeometryLibrary.extensions(next: RuntimeFixtures())))
            .withWallClock(SteppingWallClock())
        if let observer { builder.withRuntimeObserver(observer) }
        switch test["externalTypeRegistry"]?.stringValue {
        case "absent": break
        case "mismatch": builder.withExternalTypeRegistry(RuntimeFixtures(mismatch: true))
        default: builder.withExternalTypeRegistry(GesGeometryLibrary.externalTypes(next: RuntimeFixtures()))
        }
        if let publishSink { builder.withPublishSink(publishSink) }
        if let clock { builder.withClock(clock) }
        if let window = test["limits"]?["idempotencyWindowMicroseconds"]?.integerValue { builder.withIdempotencyWindow(Int64(window)) }
        try handles?.register(builder, clock ?? GesVirtualClock())
        if let changes { try handles?.registerChanges(builder, changes) }
        return try builder.build()
    }

    func configure() throws {
        let deferred = test.values("deferredPrograms").compactMap(\.stringValue)
        for program in programs where !deferred.contains(program.id) { _ = try load(program.id) }
        for (index, definition) in test.values("nativeHandlers").enumerated() where definition["initiallySubscribed"]?.boolValue != false { _ = try subscribe(id(definition, index)) }
    }

    func run() throws -> [String: Any] {
        try configure()
        _ = try host.start()
        if host.isReady && test["initializationPump"]?.stringValue == "completion" { _ = try host.runToCompletion() }
        let initialization = try capture()
        let resolvedRefs = try handles?.resolveRefs(host) ?? []
        var steps: [String: Any] = [:]
        for step in test.values("steps") {
            collector.clear()
            changes.clear()
            actionResults.removeAll()
            let id = try step.text("id")
            path = "step/" + id
            try actions(test["stepActions"]?[id]?.arrayValue ?? [], path: path)
            let accepted: Bool
            var rejection: Any = NSNull()
            do {
                handles?.arrive()
                let input = try RuntimeValues.decodeMessage(step.required("input"))
                let route = try step.required("route")
                if route == .null {
                    accepted = try host.receive(input)
                } else {
                    guard let source = route["source"]?.integerValue, let number = route["route"]?.integerValue, let latest = route["latest"]?.boolValue else { throw ConformanceExecutionError.invalidInput("Invalid step route") }
                    accepted = try host.receive(input, source: Int64(source), route: Int(number), latestReplaces: latest)
                }
            } catch let error as GesWireError {
                // Receive rejects an input it cannot enqueue, such as a handle with an unresolved ref.
                accepted = false
                rejection = ["phase": "wire", "code": error.code, "path": error.path]
            }
            var paused = false
            var waiting = false
            var frameOpcodes: [Int] = []
            switch host.isReady ? step["pump"]?.stringValue : "enqueue" {
            case "completion":
                let result = try host.runToCompletion()
                paused = result.state == .paused
                waiting = result.state == .waiting
            case "frame", "frames":
                var frames = 0
                while true {
                    frames += 1
                    if frames > 1_000_000 { throw ConformanceExecutionError.invalidInput("Frame limit exceeded") }
                    let result = try host.executeFrame(opcodeBudget: step["budget"]!.integerValue!)
                    frameOpcodes.append(result.executedOpcodes)
                    waiting = result.state == .waiting
                    paused = paused || result.state == .paused
                    if result.state != .paused || step["pump"]?.stringValue == "frame" { break }
                }
            default: break
            }
            var result = try capture()
            result["accepted"] = accepted
            result["rejection"] = rejection
            result["paused"] = paused
            result["waiting"] = waiting
            result["frameOpcodes"] = frameOpcodes
            steps[id] = result
        }
        return ["initialization": initialization, "steps": steps, "resolvedRefs": resolvedRefs]
    }

    // Calls an exported function of a loaded program, prepared once for the same instance, signature, step limit and seed.
    private func callFunction(_ target: Input) throws -> String {
        guard let instance = instances[try target.text("program")] else { throw ConformanceExecutionError.invalidInput("The program of a called function is not loaded") }
        let (name, labels) = try (target.text("name"), Validation.strings(target.required("labels")))
        let limit = target["stepLimit"]?.integerValue
        let seed = target["seed"]?.stringValue.flatMap { Int64($0) }
        let key = "\(instance.registrationID) \(name)(\(labels.joined(separator: ","))) \(limit.map(String.init) ?? "") \(seed.map(String.init) ?? "")"
        let function = try functions[key] ?? instance.prepareFunction(name, labels: labels, stepLimit: limit, seed: seed)
        functions[key] = function
        for (index, argument) in target.values("args").enumerated() { function.arguments[index] = try FunctionApiObservations.value(argument) }
        let result = try function.callWithArguments(stepLimit: target["callLimit"]?.integerValue)
        return FunctionApiObservations.describe(result, steps: target["steps"]?.boolValue == true)
    }

    func actions(_ actions: [Input], path: String) throws {
        if actions.isEmpty { return }
        // Reserve the group before invoking actions: callbacks may append other groups.
        let group = actionResults.count
        actionResults.append(["origin": path, "results": []])
        var results: [[String: Any]] = []
        for action in actions {
            let operation = try action.text("operation")
            do {
                if operation == "reportChanges" {
                    results.append(["result": try handles?.report(host, action.required("target")) ?? false, "errors": [Any]()])
                    continue
                }
                if operation == "acceptSubscription" {
                    results.append(["result": try handles?.accept(host, action.required("target")) ?? false, "errors": [Any]()])
                    continue
                }
                if operation == "setStoreDocumentLimits" {
                    host.storeDocumentLimits = try SchemaApiObservations.documentLimits(action.required("target"))!
                    results.append(["result": true, "errors": [Any]()])
                    continue
                }
                if operation == "loadStores" {
                    results.append(["result": try loadStores(action.required("target")), "errors": [Any]()])
                    continue
                }
                if operation == "printStores" {
                    results.append(["result": try printStores(action.required("target")), "errors": [Any]()])
                    continue
                }
                if operation == "measureDocument" {
                    let usage = try host.storeDocumentLimits.measure(document(action.required("target")))
                    results.append(["result": ["scalars": usage.inputScalars, "items": usage.items, "percent": usage.percent], "errors": [Any]()])
                    continue
                }
                if operation == "submitChangeRequest" {
                    results.append(["result": try changes.submit(host, action.required("target")), "errors": [Any]()])
                    continue
                }
                if operation == "checkChangeRequest" {
                    results.append(["result": try changes.check(action.required("target")), "errors": [Any]()])
                    continue
                }
                if operation == "lease" {
                    results.append(["result": try handles?.stepLeases(action.required("target")) ?? false, "errors": [Any]()])
                    continue
                }
                if operation == "answerChangeRequest" {
                    results.append(["result": try changes.answer(host, action.required("target")), "errors": [Any]()])
                    continue
                }
                if operation == "receiveChangeAnswer" {
                    results.append(["result": try AdapterChanges.receive(host, action.required("target")), "errors": [Any]()])
                    continue
                }
                if operation == "compensateChangeRequest" {
                    results.append(["result": try changes.compensate(host, action.required("target")), "errors": [Any]()])
                    continue
                }
                if operation == "receiveCompensationAnswer" {
                    results.append(["result": try AdapterChanges.receiveCompensation(host, action.required("target")), "errors": [Any]()])
                    continue
                }
                if operation == "wantsMessage" {
                    // Asks wants with the tags as given, with or without `#`.
                    let target = try action.required("target")
                    results.append(["result": try host.wants(target.text("name"), tags: Validation.strings(target.required("tags"))), "errors": [Any]()])
                    continue
                }
                if operation == "callFunction" {
                    results.append(["result": try callFunction(action.required("target")), "errors": [Any]()])
                    continue
                }
                let target = try action.text("target")
                let result: Bool
                switch operation {
                case "advanceMicroseconds": result = clock.advance(target)
                case "loadProgram": result = try load(target)
                case "detachProgram": result = instances[target]?.detach() ?? false
                case "subscribeHandler": result = try subscribe(target)
                case "unsubscribeHandler": result = subscriptions[target]?.unsubscribe() ?? false
                case "resetHost": result = resetHost()
                case "startHost": result = startHost()
                case "handlerRevisionChanged": result = handlerRevisionChanged()
                case "setStorageLimit": result = setStorageLimit(target)
                default: throw ConformanceExecutionError.invalidInput("Unknown action")
                }
                results.append(["result": result, "errors": [Any]()])
            } catch let error as GesDynamicLinkError {
                results.append(["result": NSNull(), "errors": error.diagnostics.map(CompilerObservations.diagnostic)])
            } catch let error as GesStoreError {
                results.append(["result": NSNull(), "errors": error.diagnostics.map(HostScenario.storeDiagnostic)])
            } catch let error as GesDocumentError {
                // A print that the host could not load, or a measured text that is no document.
                results.append(["result": NSNull(), "errors": [["phase": "store", "code": error.code, "line": error.line, "column": error.column] as [String: Any]]])
            }
        }
        actionResults[group]["results"] = results
    }

    func capture() throws -> [String: Any] {
        var result = try collector.capture()
        changes.capture(&result)
        result["actions"] = actionResults
        result["hostReady"] = host.isReady
        result["idleDurationMicroseconds"] = host.idleDurationMicroseconds.map(String.init) ?? "none"
        result["programStarts"] = instances.mapValues { $0.startResult.map { String(describing: $0.state) } ?? "pending" }
        result["pendingTimers"] = host.pendingTimers.map { timer -> [String: Any] in
            [
                "name": RuntimeObservations.timerName(timer.name), "deadline": String(timer.deadline), "period": String(timer.period), "message": timer.messageName,
                "program": instances.first(where: { $0.value === timer.instance })!.key, "publish": timer.publish,
            ]
        }
        return result
    }

    // The document text of a target, or the last printed one.
    func document(_ target: Input) throws -> String {
        target["document"] == nil ? printed : try target.text("document")
    }

    // Loads a store document or the last printed text; a rejected transaction or a refused call reports false.
    func loadStores(_ target: Input) throws -> Bool {
        let types = try target["types"].map { try Validation.strings($0) }
        let document = try document(target)
        do {
            let result = try host.loadStores(document, types: types)
            changes.orphaned(result)
            return result.isCommitted
        } catch GesApiError.invalidOperation {
            return false
        }
    }

    // Prints the owned stores and keeps the text for a later load; a type the host does not own or a refused call
    // reports false.
    func printStores(_ target: Input) throws -> Bool {
        if target["committed"] != nil { return try handles?.printsLastCommit(host) ?? false }
        let types = try target["types"].map { try Validation.strings($0) }
        do {
            printed = try host.printStores(types, format: GesDocumentFormat(blocks: target["blocks"]?.boolValue == true))
            return true
        } catch GesApiError.invalidOperation, GesApiError.invalidArgument {
            return false
        }
    }

    static func storeDiagnostic(_ diagnostic: GesStoreDiagnostic) -> [String: Any] {
        var result: [String: Any] = ["phase": "store", "code": diagnostic.code]
        result["line"] = diagnostic.location.line ?? NSNull()
        result["column"] = diagnostic.location.column ?? NSNull()
        return result
    }

    // Sets the host's storage limit in logical bytes; 0 removes it.
    func setStorageLimit(_ target: String) -> Bool {
        host.storageLimit = Int64(target)!
        return true
    }

    // A rejected reset or start (while the host pumps, or a start on a ready host) reports false.
    func resetHost() -> Bool {
        do {
            try host.reset()
            return true
        } catch GesApiError.invalidOperation {
            return false
        } catch {
            fatalError("Unexpected reset error: \(error)")
        }
    }

    // Reports whether HandlerRevision changed since the previous check, or since the host was built.
    func handlerRevisionChanged() -> Bool {
        let changed = host.handlerRevision != revision
        revision = host.handlerRevision
        return changed
    }

    func startHost() -> Bool {
        do {
            return try host.start().state == .ready
        } catch GesApiError.invalidOperation {
            return false
        } catch {
            fatalError("Unexpected start error: \(error)")
        }
    }

    func load(_ id: String) throws -> Bool {
        if instances[id]?.isAttached == true { return true }
        guard let program = programs.first(where: { $0.id == id }) else { return false }
        instances[id] = try host.load(program.program)
        return true
    }

    func subscribe(_ identifier: String) throws -> Bool {
        if subscriptions[identifier]?.isSubscribed == true { return true }
        for (index, definition) in test.values("nativeHandlers").enumerated() where id(definition, index) == identifier {
            let handler = RuntimeNativeHandler(definition: definition, scenario: self, id: identifier)
            let priority = definition["priority"]?.integerValue ?? 0
            let matching = definition.values("matchingTags").compactMap(\.stringValue)
            let without = definition.values("withoutTags").compactMap(\.stringValue)
            if definition["messageName"]?.boolValue == true {
                subscriptions[identifier] = try host.subscribeMessageName(definition.text("message"), handler: handler, matchingTags: matching, withoutTags: without, priority: priority)
            } else {
                let signature = try GesMessageSignature(name: definition.text("message"), parameters: definition.values("parameters").compactMap(\.stringValue))
                subscriptions[identifier] = try host.subscribe(signature, handler: handler, matchingTags: matching, withoutTags: without, priority: priority)
            }
            return true
        }
        return false
    }

    func id(_ definition: Input, _ index: Int) -> String { definition["id"]?.stringValue ?? "native-" + String(repeating: "0", count: max(0, 4 - String(index + 1).count)) + String(index + 1) }

}

private final class RuntimeNativeHandler: GesNativeMessageHandler {
    let definition: Input
    unowned let scenario: HostScenario
    let id: String

    init(definition: Input, scenario: HostScenario, id: String) {
        self.definition = definition
        self.scenario = scenario
        self.id = id
    }

    func handle(_ message: GameEventScriptMessage, context: GesContext) throws {
        if definition["throw"]?.boolValue == true { throw ConformanceExecutionError.invalidInput("Configured native failure") }
        if let code = definition["faultCode"]?.stringValue {
            throw try GesExtensionFaultError(code: code, message: "Configured native fault", programName: definition["faultContext"]?["programName"]?.stringValue, handlerName: definition["faultContext"]?["handlerName"]?.stringValue)
        }
        if definition["leakRandomScope"]?.boolValue == true { context.random.push() }
        try scenario.actions(definition.values("actions"), path: "native/" + id)
        for emit in definition.values("emit") {
            if emit["forwardArguments"]?.boolValue == true {
                let arguments = try (0..<message.arguments.count).map { try GesMessageArgument(name: message.arguments.nameAt($0), value: message.arguments[$0]) }
                _ = try context.emit(.init(name: emit.required("message").text("name"), arguments: arguments))
            } else {
                _ = try context.emit(RuntimeValues.decodeMessage(emit.required("message")))
            }
        }
    }
}

final class RuntimeObservations: GesRuntimeObserver, GesPublishSink {
    // Receives the compensations that failed.
    weak var changes: AdapterChanges?

    struct Limit {
        let name: String
        let detail: String
        let limit: Int
    }

    struct Event {
        let kind: String
        var message: GameEventScriptMessage?
        var signature: String?
        var accepted: Bool?
        var result: GesPublishResult?
        var limit: Limit?
        var diagnostic: GesDiagnostic?
        var id: Int64?
        var deadline: Int64?
        var publish: Bool?
        var name: String?
        var period: Int64?
        var argument: Int?
        var function: String?
        var status: GesFunctionStatus?
        var steps: Int?
        var delta: Int64?
        var reason: GesTransactionReason?
    }

    let sink: String
    var local: [GameEventScriptMessage] = [], outbound: [GameEventScriptMessage] = []
    var limits: [Limit] = [], diagnostics: [GesDiagnostic] = [], trace: [Event] = []

    // Whether a function call runs, whose transactions the trace shows.
    private var calls = false

    init(sink: String) { self.sink = sink }

    func clear() {
        local.removeAll(keepingCapacity: true)
        outbound.removeAll(keepingCapacity: true)
        limits.removeAll(keepingCapacity: true)
        diagnostics.removeAll(keepingCapacity: true)
        trace.removeAll(keepingCapacity: true)
    }

    func publish(_ message: GameEventScriptMessage) throws -> Bool {
        outbound.append(message)
        if sink == "throw" { throw ConformanceExecutionError.invalidInput("Configured sink failure") }
        return sink == "accept"
    }

    func messageEmitted(_ message: GameEventScriptMessage, id: Int64, accepted: Bool) {
        local.append(message)
        trace.append(.init(kind: "emit", message: message, accepted: accepted, id: id))
    }

    func messagePublished(_ message: GameEventScriptMessage, id: Int64, result: GesPublishResult) {
        local.append(message)
        trace.append(.init(kind: "publish", message: message, result: result, id: id))
    }

    // Records a compensation that failed in the changes observation.
    func rootRuleInactive(_ typeName: String, rootName: String) { changes?.ruleInactive(typeName, rootName) }

    func compensationFailed(id: Int64, part: Int, reason: GesTransactionReason) { changes?.failed(id, reason) }

    func dispatchStarted(_ message: GameEventScriptMessage, id: Int64, signatureID: String) { trace.append(.init(kind: "dispatchStarted", message: message, signature: signatureID, id: id)) }

    func dispatchCompleted(_ message: GameEventScriptMessage, id: Int64, signatureID: String) { trace.append(.init(kind: "dispatchCompleted", message: message, signature: signatureID, id: id)) }

    // Records a dispatch the host skipped because a `resolved` argument is missing.
    func dispatchSkipped(_ message: GameEventScriptMessage, id: Int64, signatureID: String, argument: Int) { trace.append(.init(kind: "dispatchSkipped", message: message, signature: signatureID, id: id, argument: argument)) }

    func runtimeLimitReached(_ limitName: String, detail: String, limit: Int) {
        let value = Limit(name: limitName, detail: detail, limit: limit)
        limits.append(value)
        trace.append(.init(kind: "runtimeLimit", limit: value))
    }

    func runtimeError(_ diagnostic: GesDiagnostic) {
        diagnostics.append(diagnostic)
        trace.append(.init(kind: "diagnostic", diagnostic: diagnostic))
    }

    // Only named sends report their name and period, so unnamed traces stay unchanged.
    func messageScheduled(_ message: GameEventScriptMessage, id: Int64, deadline: Int64, publish: Bool, name: GesValue, period: Int64) {
        trace.append(.init(kind: "scheduled", message: message, id: id, deadline: deadline, publish: publish, name: name.isNothing ? nil : Self.timerName(name), period: name.isNothing ? nil : period))
    }

    // A Text timer name as its text, a handle name as its text form, which starts with @.
    // A handle name as its text form, a Text name as a single-quoted text literal, so the two stay distinct.
    static func timerName(_ name: GesValue) -> String {
        if let handle = name.handleValue { return handle.description }
        var text = "'"
        for scalar in name.asText.unicodeScalars {
            if scalar == "'" { text += "''" } else { text.unicodeScalars.append(scalar) }
        }
        return text + "'"
    }

    func hostReset() { trace.append(.init(kind: "reset")) }

    func messageDiscarded(id: Int64) { trace.append(.init(kind: "discarded", id: id)) }

    func functionCallStarted(_ function: GesExportedFunction) {
        calls = true
        trace.append(.init(kind: "functionStarted", function: function.signatureID))
    }

    func functionCallCompleted(_ function: GesExportedFunction, status: GesFunctionStatus, steps: Int) {
        calls = false
        trace.append(.init(kind: "functionCompleted", function: function.signatureID, status: status, steps: steps))
    }

    func transactionCommitted(id: Int64, delta: Int64) {
        if calls { trace.append(.init(kind: "transactionCommitted", id: id, delta: delta)) }
    }

    func transactionRejected(id: Int64, reason: GesTransactionReason) {
        if calls { trace.append(.init(kind: "transactionRejected", id: id, reason: reason)) }
    }
}

extension RuntimeObservations {
    func capture() throws -> [String: Any] {
        [
            "local": try local.map(RuntimeValues.encodeMessage), "outbound": try outbound.map(RuntimeValues.encodeMessage),
            "runtimeLimits": limits.map { ["name": $0.name, "limit": $0.limit] }, "diagnostics": diagnostics.map(CompilerObservations.diagnostic),
            "trace": try trace.map { event -> [String: Any] in
                var item: [String: Any] = ["event": event.kind]
                if let message = event.message { item["message"] = try RuntimeValues.encodeMessage(message) }
                if let signature = event.signature { item["signatureId"] = signature }
                if let accepted = event.accepted { item["accepted"] = accepted }
                if let id = event.id { item["id"] = String(id) }
                if let deadline = event.deadline { item["deadline"] = String(deadline) }
                if let publish = event.publish { item["publish"] = publish }
                if let name = event.name { item["name"] = name }
                if let period = event.period { item["period"] = String(period) }
                if let argument = event.argument { item["argument"] = argument }
                if let function = event.function { item["function"] = function }
                if let status = event.status { item["status"] = String(describing: status) }
                if let steps = event.steps { item["steps"] = steps }
                if let delta = event.delta { item["delta"] = delta }
                if let reason = event.reason { item["reason"] = String(describing: reason) }
                if let result = event.result { item["result"] = ["localAccepted": result.localAccepted, "outboundAttempted": result.outboundAttempted, "outboundAccepted": result.outboundAccepted, "anyAccepted": result.anyAccepted] }
                if let diagnostic = event.diagnostic { item["diagnostic"] = CompilerObservations.diagnostic(diagnostic) }
                if let limit = event.limit { item["runtimeLimit"] = ["name": limit.name, "limit": limit.limit] }
                return item
            },
        ]
    }
}

func runtime(_ programs: [(id: String, program: GameEventScriptProgram)], _ input: Input, handles: AdapterHandles? = nil) throws -> [String: Any] {
    try ["hosts": (0..<(input["hostCount"]?.integerValue ?? 1)).map { _ in try HostScenario(input, programs: programs, handles: handles).run() }]
}

// The wall clock of every script host of the corpus: it starts at 2026-12-16T09:00Z and goes one second on at each reading, so
// that a case sees how often the host reads it (specs/HostRuntime.md#wall-clock).
final class SteppingWallClock: GesWallClock {
    static let start: Int64 = 1_797_411_600_000
    private var next = SteppingWallClock.start

    var unixMilliseconds: Int64 {
        let reading = next
        next += 1_000
        return reading
    }
}
