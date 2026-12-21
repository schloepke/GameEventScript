// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime

// Drives the leases of one lease type with a scripted policy and traces every answer and callback as one line
// (specs/Conformance/MarkdownFormat.md#schemaapi).
final class LeaseObservations: GesLeasePolicy, GesStoreListener {
    private var answers: [Input]
    private var trace: [String] = []

    private init(_ policy: [Input]) { answers = policy }

    static func validate(_ input: Input) throws {
        try Validation.fields(input, ["maxPerSession", "policy", "steps"])
        for step in input.values("steps") { try Validation.fields(step, ["action", "target"]) }
    }

    static func run(_ type: GesHandleType, _ input: Input) throws -> [String] {
        let clock = GesVirtualClock()
        let (observed, leases) = try make(type, clock, input)
        for step in input.values("steps") { try observed.step(leases, clock, step) }
        return observed.trace
    }

    // Creates the leases of a case with its policy, which traces from then on.
    static func make(_ type: GesHandleType, _ clock: any GesClock, _ input: Input) throws -> (observed: LeaseObservations, leases: GesLeases) {
        let observed = LeaseObservations(input.values("policy"))
        let leases: GesLeases
        if let limit = input["maxPerSession"]?.integerValue {
            leases = try GesLeases(type: type, clock: clock, policy: observed, maxPerSession: limit)
        } else {
            leases = try GesLeases(type: type, clock: clock, policy: observed)
        }
        leases.attach(observed)
        return (observed, leases)
    }

    // The lines traced since the last call.
    func takeTrace() -> [String] {
        defer { trace.removeAll() }
        return trace
    }

    // The same as a network case shows them.
    func takeLines() -> [String] { takeTrace().map { "lease " + $0 } }

    func decide(_ request: GesLeaseRequest) throws -> GesLeaseDecision {
        let held = request.holder.map { " held by \($0.session)" } ?? ""
        trace.append("asked \(request.entry) session \(request.session) party \(request.party) idle \(request.idleMicroseconds)\(request.takeOver ? " overwrite" : "")\(held)")
        let answer = answers.removeFirst()
        if let grant = answer["grant"]?.stringValue {
            guard let state = try GesValue(strictLiteral: grant) else { throw ConformanceExecutionError.invalidInput("The granted record is no data literal.") }
            return .grant(state, idleMicroseconds: answer["idle"]?.integerValue.map(Int64.init) ?? .max, graceMicroseconds: answer["grace"]?.integerValue.map(Int64.init) ?? .max)
        }
        if answer["leased"] != nil { return .leased }
        if let detail = answer["refuse"] { return try .refuse(detail: detail.stringValue) }
        throw ConformanceExecutionError.invalidInput("The scripted policy fails.")
    }

    func failed(_ error: any Error) {
        if let error = error as? any GesFatalRuntimeError { trace.append("failed " + error.diagnostic.code) } else { trace.append("failed") }
    }

    func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) {
        if !created.isEmpty { trace.append("created " + Self.list(created)) }
        if !changed.isEmpty { trace.append("changed " + Self.list(changed)) }
        if !removed.isEmpty { trace.append("removed " + Self.list(removed)) }
    }

    // Runs a step; a network or script case has no clock here, since only its advance steps move time.
    func step(_ leases: GesLeases, _ clock: GesVirtualClock?, _ step: Input) throws {
        let target = try step.required("target")
        switch try step.text("action") {
        case "open": trace.append("session \(leases.openSession())")
        case "suspend": leases.suspend(try Self.number(target))
        case "resume": leases.resume(try Self.number(target))
        case "close": leases.close(try Self.number(target))
        case "releaseSession": trace.append("released \(leases.releaseSession(try Self.number(target)))")
        case "clock": try clock!.advance(by: Self.number(target))
        case "advance":
            try clock?.advance(by: Self.number(target))
            leases.advance()
        case "release": trace.append(leases.release(try Self.handle(target)) ? "released 1" : "released 0")
        case "removed": leases.removed(try (target.arrayValue ?? []).map(Self.handle))
        case "holder":
            let holder = leases.holder(of: try Self.handle(target))
            trace.append(holder.map { "holder \($0.entry) session \($0.session)\($0.suspended ? " suspended" : "") \($0.state)" } ?? "holder none")
        case "mayChange":
            let entry = try Self.handle(target.required("entry"))
            trace.append(leases.mayChange(entry, session: try Self.number(target.required("session"))) ? "may change" : "may not change")
        case "entries":
            let handles = try leases.resolver.handles(root: nil) ?? []
            trace.append("entries " + (handles.isEmpty ? "none" : Self.list(handles)))
        case "next": trace.append("next " + (leases.nextDeadline == .max ? "none" : String(leases.nextDeadline)))
        case "check":
            let issues = leases.check(try AdapterChanges.request(target.required("request")), session: try Self.number(target.required("session")))
            trace.append(issues.isEmpty ? "passes" : "fails" + Self.issues(issues))
        case "request":
            let decision = try leases.request(try AdapterChanges.request(target.required("request")), session: try Self.number(target.required("session")))
            trace.append(decision.accepted ? "accepted" : "rejected \(decision.reason)\(decision.detail.map { " " + $0 } ?? "")\(Self.issues(decision.issues))")
        default: throw ConformanceExecutionError.invalidInput("Invalid lease step.")
        }
    }

    private static func number(_ input: Input) throws -> Int64 {
        guard let number = input.integerValue else { throw ConformanceExecutionError.invalidInput("Invalid lease step.") }
        return Int64(number)
    }

    private static func handle(_ input: Input) throws -> GesHandle { try GesHandle(parsing: input.stringValue ?? "") }

    private static func list(_ handles: [GesHandle]) -> String { handles.map(\.description).joined(separator: " ") }

    private static func issues(_ issues: [GesChangeIssue]) -> String { issues.map { ", \($0.operation) \($0.detail ?? "")" }.joined() }
}
