// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime

/// Runs the scripted calls of a functionApi case and records them as trace lines.
struct FunctionApiObservations {
    private let program: GameEventScriptProgram
    private let limits: GesRuntimeLimits
    private let caller: GesFunctionCaller
    private var functions: [String: GesPreparedFunction] = [:]
    private let trace = Trace()

    private init(_ test: Input, _ input: Input) throws {
        program = try CompilerObservations.compile(test)
        limits = HostScenario.limits(input)
        let seed = input["seed"]?.stringValue.flatMap { Int64($0) }
        caller = try GesFunctionCaller(program: program, extensionRegistry: RuntimeFixtures(), externalTypeRegistry: RuntimeFixtures(), limits: limits, seed: seed)
    }

    static func validate(_ input: Input) throws {
        try Validation.fields(input, ["seed", "limits", "steps"])
        try Validation.limits(input.required("limits"))
        try Validation.require(input["seed"] == .null || Int64(input["seed"]?.stringValue ?? "") != nil)
        for step in try Validation.array(input.required("steps")) {
            try Validation.fields(step, ["action", "target"])
            let target = try step.required("target")
            switch try step.text("action") {
            case "exports": break
            case "prepare": try Validation.fields(target, ["id", "name", "labels", "stepLimit"])
            case "call": try Validation.fields(target, ["function", "args", "set", "clear", "receiver", "stepLimit", "steps"])
            case "host": try Validation.fields(target, ["function", "message", "value", "queue", "publishSink"])
            default: throw ConformanceExecutionError.invalidInput("Unknown function step")
            }
        }
    }

    static func run(_ test: Input) throws -> [String: Any] {
        let input = try test.required("api")
        var run = try FunctionApiObservations(test, input)
        for step in input.values("steps") {
            let target = try step.required("target")
            switch try step.text("action") {
            case "exports": run.exports()
            case "prepare": try run.prepare(target)
            case "call": try run.call(target)
            default: try run.host(target)
            }
        }
        return ["status": "ok", "functions": run.trace.lines]
    }

    private func exports() {
        for function in program.exportedFunctions {
            var line = "\(function.signatureID) needs \(name(function.needs))"
            if let reason = function.needsReason {
                line += " for \(name(reason.cause))"
                if let symbol = reason.symbol { line += " " + symbol }
                line += place(reason.sourceLocation)
            }
            if !function.extensionCalls.isEmpty { line += " calls " + function.extensionCalls.map(\.signatureID).joined(separator: " ") }
            trace.lines.append(line)
        }
        if program.exportedFunctions.isEmpty { trace.lines.append("no exports") }
    }

    // The language-neutral spelling of an enum case.
    private func name(_ value: some Any) -> String {
        let text = String(describing: value)
        return text.prefix(1).uppercased() + text.dropFirst()
    }

    private func place(_ location: GesSourceLocation?) -> String { location.map { " at \($0.sourceName):\($0.line ?? 0):\($0.column ?? 0)" } ?? "" }

    private mutating func prepare(_ target: Input) throws {
        do {
            let function = try caller.prepare(target.text("name"), labels: target.values("labels").map { $0.stringValue ?? "" }, stepLimit: target["stepLimit"]?.integerValue)
            functions[try target.text("id")] = function
            trace.lines.append("prepared " + function.function.signatureID)
        } catch let error as GesDynamicLinkError {
            for diagnostic in error.diagnostics { trace.lines.append("error \(diagnostic.code) \(diagnostic.symbol ?? "")\(place(diagnostic.sourceLocation))") }
        } catch GesApiError.invalidArgument { trace.lines.append("error stepLimit") }
    }

    private func call(_ target: Input) throws {
        let function = functions[try target.text("function")]!
        let receiver = target["receiver"]?.boolValue == true ? Receiver(trace) : nil
        let limit = target["stepLimit"]?.integerValue
        // The messages of a call follow its result, as an application sees them only with it.
        let place = trace.lines.count
        var line: String
        do {
            let result: GesFunctionResult
            if let arguments = target["args"]?.arrayValue {
                let a = try arguments.map(Self.value)
                switch a.count {
                case 0: result = try function.call(stepLimit: limit, context: receiver)
                case 1: result = try function.call(a[0], stepLimit: limit, context: receiver)
                case 2: result = try function.call(a[0], a[1], stepLimit: limit, context: receiver)
                case 3: result = try function.call(a[0], a[1], a[2], stepLimit: limit, context: receiver)
                case 4: result = try function.call(a[0], a[1], a[2], a[3], stepLimit: limit, context: receiver)
                case 5: result = try function.call(a[0], a[1], a[2], a[3], a[4], stepLimit: limit, context: receiver)
                case 6: result = try function.call(a[0], a[1], a[2], a[3], a[4], a[5], stepLimit: limit, context: receiver)
                default: throw ConformanceExecutionError.invalidInput("Too many arguments")
                }
            } else {
                if target["clear"]?.boolValue == true { function.arguments.clear() }
                for change in target.values("set") { function.arguments[change["index"]!.integerValue!] = try Self.value(change.required("value")) }
                result = try function.callWithArguments(stepLimit: limit, context: receiver)
            }
            line = Self.describe(result, steps: target["steps"]?.boolValue == true)
        } catch GesApiError.invalidArgument { line = limit.map { $0 <= 0 } == true ? "error stepLimit" : "error argumentCount" }
        trace.lines.insert(line, at: place)
    }

    // A script in a host calls the function through the extension `lent.call(_)`, which lends it its context.
    private func host(_ target: Input) throws {
        let function = functions[try target.text("function")]!
        var limits = self.limits
        if let queue = target["queue"]?.integerValue, queue > 0 {
            limits = GesRuntimeLimits()
            limits.maxQueuedMessages = queue
        }
        let trace = self.trace
        let builder = GameEventScriptHost.makeBuilder().withRuntimeLimits(limits).withRuntimeObserver(Observer(trace: trace)).withExtensionRegistry(
            Lent { call in
                let result = try function.call(call.arguments[0], context: call.context)
                trace.lines.append(Self.describe(result, steps: false))
                call.setValue(result.value)
            }
        )
        if target["publishSink"]?.boolValue == true { builder.withPublishSink(Sink()) }
        let host = try builder.build()
        _ = try host.load(program)
        _ = try host.start()
        _ = try host.receive(GameEventScriptMessage(name: target.text("message"), arguments: [.init(name: "value", value: Self.value(target.required("value")))]))
        _ = try host.runToCompletion()
    }

    static func value(_ input: Input) throws -> GesValue {
        guard let text = input.stringValue else { throw ConformanceExecutionError.invalidInput("Expected text") }
        if text == "nothing" { return .nothing }
        if text.hasPrefix("@") { return .handle(try GesHandle(parsing: text)) }
        guard let value = try GesValue(strictLiteral: text) else { throw ConformanceExecutionError.invalidInput("An argument is no data literal") }
        return value
    }

    static func describe(_ result: GesFunctionResult, steps: Bool) -> String {
        let line =
            switch result.status {
            case .completed: "completed " + text(result.value)
            case .failed: "failed #\(result.failure.failureTag!)" + (result.failure.failureDetails.isNothing ? "" : " " + result.failure.failureDetails.description)
            case .limitReached: "limitReached \(result.diagnostic!.code) \(result.diagnostic!.symbol ?? "")"
            case .faulted: "faulted \(result.diagnostic!.code)"
            case .rejected: "rejected #\(result.reason)"
            default: "refused \(result.diagnostic!.code)"
            }
        return steps ? line + " after \(result.steps) steps" : line
    }

    private static func text(_ value: GesValue) -> String { value.isNothing ? "nothing" : value.description }

    fileprivate static func text(_ message: GameEventScriptMessage) -> String { message.name + "(" + message.arguments.map { ($0.name.isEmpty ? "_" : $0.name) + ": " + text($0.value) }.joined(separator: ", ") + ")" }
}

private final class Trace { var lines: [String] = [] }

private final class Receiver: GesMessageReceiver {
    private let trace: Trace

    init(_ trace: Trace) { self.trace = trace }

    // The answers of a receiver have no effect.
    func emit(_ message: GameEventScriptMessage) -> Bool {
        trace.lines.append("emit " + FunctionApiObservations.text(message))
        return false
    }

    func publish(_ message: GameEventScriptMessage) -> GesPublishResult {
        trace.lines.append("publish " + FunctionApiObservations.text(message))
        return .init(localAccepted: false, outboundAttempted: false, outboundAccepted: false)
    }
}

private struct Observer: GesRuntimeObserver {
    let trace: Trace

    func messageEmitted(_ message: GameEventScriptMessage, id: Int64, accepted: Bool) { trace.lines.append("emitted \(FunctionApiObservations.text(message)) \(accepted ? "queued" : "dropped")") }

    func messagePublished(_ message: GameEventScriptMessage, id: Int64, result: GesPublishResult) {
        trace.lines.append("published \(FunctionApiObservations.text(message)) \(result.localAccepted ? "queued" : "dropped")\(result.outboundAccepted ? " outbound" : "")")
    }
}

private struct Sink: GesPublishSink {
    func publish(_ message: GameEventScriptMessage) -> Bool { true }
}

private struct Lent: GesExtensionRegistry, GesExtensionFunction {
    let call: (GesExtensionCall) throws -> Void

    func resolve(_ reference: GesExtensionReference) -> (any GesExtensionFunction)? { reference.signatureID == "lent.call(_)" ? self : RuntimeFixtures().resolve(reference) }

    func invoke(_ extensionCall: GesExtensionCall) throws { try call(extensionCall) }
}
