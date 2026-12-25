// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// The public change check (specs/HostRuntime.md#change-checks). Markdown Conformance (runtime.change-checks) owns its
/// outcomes; these tests keep the direct call of the recipe, that host and check decide alike, and the native argument
/// checks.
final class ChangeCheckTests: XCTestCase {
    private static let schemas =
        "schema :Motion as { speed: :Number between -1 and 1, turn: :Number between -1 and 1 }\n"
        + "handle @Mover of :Motion with id :Number integer between 0 and 255\n"
        + "handle @Drone of :Motion with id :Number integer between 0 and 255\n"

    private static func mover() throws -> GesHandleType {
        try XCTUnwrap(GesSchemaSet(sources: [GesSchemaSource(name: "motion.gess", text: schemas)]).handleTypes.first { $0.name == "Mover" })
    }

    private static func motion(_ speed: Double) -> GesValue {
        .record(typeName: "Motion", [(key: "speed", value: .float(speed)), (key: "turn", value: .float(0.5))])
    }

    private static func entry(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Mover", id: .integer(id)) }

    private static func set(_ transaction: Int64, _ speed: Double, _ base: GesChangeBase?, type: String = "Mover") throws -> GesChangeRequest {
        try GesChangeRequest(
            author: 2,
            transaction: transaction,
            operations: [
                GesChangeOperation(verb: .set, typeName: type, entry: GesHandle(typeName: type, id: .integer(1)), path: "speed", operand: .float(speed), base: base)
            ]
        )
    }

    func testCheckProposesWithoutChangingTheOwnersState() throws {
        let type = try Self.mover()
        let movers = Movers()
        movers.states[try Self.entry(1)] = Self.motion(0.5)
        let reader = Reader(type, movers)
        let read = try GesChangeBase(of: type, state: Self.motion(0.5), path: "speed")

        let result = try GesChangeCheck.check(Self.set(1, 0.25, read), reader: reader)

        XCTAssertTrue(result.accepted)
        XCTAssertEqual(result.changes.count, 1)
        XCTAssertEqual(result.changes[0].entry, try Self.entry(1))
        XCTAssertEqual(result.changes[0].current, Self.motion(0.5))
        XCTAssertEqual(result.changes[0].proposed, Self.motion(0.25))
        XCTAssertEqual(result.changes[0].fields, ["speed"])
        XCTAssertEqual(movers.states[try Self.entry(1)], Self.motion(0.5))

        // The embedding applies the accepted proposal itself; the base the writer read is stale from then on.
        movers.states[try Self.entry(1)] = result.changes[0].proposed
        XCTAssertEqual(try GesChangeCheck.check(Self.set(2, 0.75, read), reader: reader).reason, .conflict)
    }

    func testHostAndCheckDecideAlike() throws {
        let type = try Self.mover()
        let movers = Movers()
        movers.states[try Self.entry(1)] = Self.motion(0.5)
        let reader = Reader(type, movers)
        let participant = RefusingParticipant()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(movers, for: type).withChangeParticipant(participant, for: "Mover").build()
        _ = try host.start()
        let sink = Answers()
        let requests = [
            try Self.set(1, 0.25, GesChangeBase(of: type, state: Self.motion(0.5), path: "speed")),
            try Self.set(2, 0.25, GesChangeBase(of: type, state: Self.motion(0.75), path: "speed")),
            try Self.set(3, 0.5, GesChangeBase(of: type, state: Self.motion(0.75), path: "speed")),
            try Self.set(4, 2, nil),
            try Self.set(5, 0.25, nil, type: "Drone"),
        ]
        for request in requests {
            let check = try GesChangeCheck.check(request, reader: reader)
            host.submitChangeRequest(request, sink: sink)
            _ = try host.executeFrame(opcodeBudget: 1000)
            let answer = try XCTUnwrap(sink.reasons.last)
            if check.accepted && !check.changes.isEmpty {
                // The host proposes what the check accepts; the participant refuses it.
                XCTAssertEqual(answer, .refused)
                let proposed = try XCTUnwrap(participant.last).changes
                XCTAssertEqual(proposed.count, check.changes.count)
                for (offered, checked) in zip(proposed, check.changes) {
                    XCTAssertEqual(offered.entry, checked.entry)
                    XCTAssertEqual(offered.current, checked.current)
                    XCTAssertEqual(offered.proposed, checked.proposed)
                    XCTAssertEqual(offered.fields, checked.fields)
                }
            } else {
                XCTAssertEqual(answer, check.reason, "transaction \(request.transaction)")
            }
        }
        XCTAssertEqual(sink.reasons, [.refused, .conflict, .none, .fieldRule, .notOwned])
    }

    func testReaderAndResolversAreChecked() throws {
        let type = try Self.mover()
        let movers = Movers()
        movers.states[try Self.entry(1)] = Self.motion(0.5)
        XCTAssertThrowsError(try GesChangeCheck.check(Self.set(1, 0.25, nil, type: "Drone"), reader: Reader(type, Movers(), answerAnyName: true))) { error in
            guard case .invalidOperation = error as? GesApiError else { return XCTFail("Expected invalidOperation, got \(error)") }
        }
        XCTAssertEqual(try GesChangeCheck.check(Self.set(1, 0.25, nil), reader: Reader(type, Movers(authority: .cache))).reason, .notOwned)
        // A resolver that fails or answers with an invalid state rejects the request as in a host, and a fatal error reaches the caller.
        let failing = Movers()
        failing.failure = GesApiError.invalidOperation("The source fails.")
        XCTAssertEqual(try GesChangeCheck.check(Self.set(1, 0.25, nil), reader: Reader(type, failing)).reason, .sourceFailed)
        let invalid = Movers()
        invalid.states[try Self.entry(1)] = .integer(1)
        XCTAssertEqual(try GesChangeCheck.check(Self.set(1, 0.25, nil), reader: Reader(type, invalid)).reason, .sourceFailed)
        failing.failure = try GesExtensionFaultError(code: "disk.unknown", message: "The files are in an unknown state.")
        XCTAssertThrowsError(try GesChangeCheck.check(Self.set(1, 0.25, nil), reader: Reader(type, failing))) { error in
            XCTAssertEqual((error as? any GesFatalRuntimeError)?.diagnostic.code, "disk.unknown")
        }
        let hidden = Movers()
        hidden.hidden = true
        XCTAssertEqual(try GesChangeCheck.check(Self.set(1, 0.25, nil), reader: Reader(type, hidden)).reason, .sourceFailed)
    }

    func testIssuesNameOperationsInAscendingOrder() throws {
        XCTAssertThrowsError(try GesChangeIssue(operation: -1))
        XCTAssertThrowsError(try GesChangeIssue(operation: 0, detail: "Bad"))
        XCTAssertEqual(try GesChangeIssue(operation: 2, detail: "nameEmpty").detail, "nameEmpty")
        let issues = [try GesChangeIssue(operation: 0, detail: "nameEmpty"), try GesChangeIssue(operation: 2)]
        XCTAssertEqual(try GesChangeDecision.reject(.refused, issues: issues).issues, issues)
        XCTAssertThrowsError(try GesChangeDecision.reject(.refused, issues: issues.reversed()))
        XCTAssertThrowsError(try GesChangeDecision.reject(.refused, issues: [issues[0], issues[0]]))
        XCTAssertEqual(GesChangeDecision.accept.issues, [])
    }

    func testCheckNamesConflictingOperations() throws {
        let type = try Self.mover()
        let movers = Movers()
        movers.states[try Self.entry(1)] = Self.motion(0.5)
        let stale = try GesChangeBase(of: type, state: Self.motion(0.75), path: "speed")
        let result = try GesChangeCheck.check(Self.set(1, 0.25, stale), reader: Reader(type, movers))
        XCTAssertEqual(result.reason, .conflict)
        XCTAssertEqual(result.issues, [try GesChangeIssue(operation: 0, detail: "conflict")])
        XCTAssertEqual(try GesChangeCheck.check(Self.set(2, 2, nil), reader: Reader(type, movers)).issues, [try GesChangeIssue(operation: 0, detail: "fieldRule")])
        XCTAssertEqual(try GesChangeCheck.check(Self.set(3, 0.25, nil), reader: Reader(type, movers)).issues, [])
    }

    func testAnswersMustFitThePendingRequest() throws {
        let type = try Self.mover()
        let movers = Movers()
        movers.states[try Self.entry(1)] = Self.motion(0.5)
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(movers, for: type).withChangeParticipant(LaterParticipant(), for: "Mover").build()
        _ = try host.start()
        let sink = Answers()
        host.submitChangeRequest(try Self.set(1, 0.25, nil), sink: sink)
        _ = try host.executeFrame(opcodeBudget: 1000)
        XCTAssertThrowsError(try host.answerChangeRequest(1, decision: GesChangeDecision.reject(.refused, issues: [GesChangeIssue(operation: 1)])))
        XCTAssertTrue(try host.answerChangeRequest(1, decision: GesChangeDecision.reject(.refused, detail: "busy", issues: [GesChangeIssue(operation: 0, detail: "tooFast")])))
        XCTAssertEqual(sink.issues, [[try GesChangeIssue(operation: 0, detail: "tooFast")]])
        XCTAssertThrowsError(try host.receiveChangeAnswer(9, reason: .none, issues: [GesChangeIssue(operation: 0)]))
        XCTAssertThrowsError(try host.receiveChangeAnswer(9, reason: .refused, issues: [GesChangeIssue(operation: 1), GesChangeIssue(operation: 0)]))
    }

    /// The embedding's own state of one type, read as an authoritative resolver.
    private final class Movers: GesHandleResolver {
        var states: [GesHandle: GesValue] = [:]
        var failure: (any Error)?
        var hidden = false
        let authority: GesHandleAuthority

        init(authority: GesHandleAuthority = .authoritative) { self.authority = authority }

        func resolve(_ call: GesHandleResolveCall) throws {
            if let failure { throw failure }
            if hidden { return try call.setNotVisible() }
            if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() }
        }
    }

    private struct Reader: GesChangeReader {
        let type: GesHandleType
        let movers: Movers
        let answerAnyName: Bool

        init(_ type: GesHandleType, _ movers: Movers, answerAnyName: Bool = false) {
            self.type = type
            self.movers = movers
            self.answerAnyName = answerAnyName
        }

        func handleType(_ typeName: String) -> GesHandleType? { answerAnyName || typeName == type.name ? type : nil }

        func resolver(for type: GesHandleType) -> any GesHandleResolver { movers }
    }

    private final class RefusingParticipant: GesChangeParticipant {
        var last: GesChangeProposal?

        func decide(_ proposal: GesChangeProposal) throws -> GesChangeDecision? {
            last = proposal
            return try .reject(.refused)
        }
    }

    private final class LaterParticipant: GesChangeParticipant {
        func decide(_ proposal: GesChangeProposal) throws -> GesChangeDecision? { nil }
    }

    private final class Answers: GesChangeAnswerSink {
        var reasons: [GesTransactionReason] = []
        var issues: [[GesChangeIssue]] = []

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) {
            reasons.append(answer.reason)
            issues.append(answer.issues)
        }
    }
}
