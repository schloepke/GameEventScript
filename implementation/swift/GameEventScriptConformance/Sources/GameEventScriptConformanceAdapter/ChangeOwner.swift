// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

// The owner host without a Program of one side of a networkApi case (specs/Conformance/MarkdownFormat.md#networkapi): it
// owns the types an `own` step with `decide: host` names, behind the same resolvers as the side's connection, and decides
// each change request the connection reports with the host's checks (specs/HostRuntime.md#change-checks). Its participant
// traces each proposal as `<side> proposal <id>[ <part>] <proposed JSON> <fields>|-` and accepts it; the host answers through
// the connection's answer sink.
final class ChangeOwner {
    private let builder = GameEventScriptHost.makeBuilder()
    private let participant = Participant()
    private var host: GameEventScriptHost?

    // Adds a type before the first request; the host is built when the first request arrives.
    func own(_ type: GesHandleType, _ resolver: any GesHandleResolver) throws {
        if host != nil { throw GesApiError.invalidArgument("The owner host decided a request already.") }
        try builder.withHandleResolver(resolver, for: type)
        try builder.withChangeParticipant(participant, for: type.name)
    }

    // Submits the request with the connection's answer sink, pumps the host once and returns the participant's lines.
    func decide(_ side: String, _ request: GesChangeRequest, _ answers: any GesChangeAnswerSink) throws -> [String] {
        let host: GameEventScriptHost
        if let built = self.host {
            host = built
        } else {
            host = try builder.build()
            _ = try host.start()
            self.host = host
        }
        participant.side = side
        host.submitChangeRequest(request, sink: answers)
        _ = try host.executeFrame(opcodeBudget: 10_000)
        defer { participant.lines.removeAll() }
        return participant.lines
    }

    // The issues of an answer step, `[{ operation, detail }]`; empty without (specs/Conformance/MarkdownFormat.md#networkapi).
    static func stepIssues(_ step: Input) throws -> [GesChangeIssue] {
        try (step["issues"]?.arrayValue ?? []).map { try GesChangeIssue(operation: $0["operation"]?.integerValue ?? -1, detail: $0["detail"]?.stringValue) }
    }

    // The issues of a received answer in its trace line: ` issues <operation>:<detail>|-,...`, empty without issues.
    static func issuesText(_ issues: [GesChangeIssue]) -> String {
        issues.isEmpty ? "" : " issues " + issues.map { "\($0.operation):\($0.detail ?? "-")" }.joined(separator: ",")
    }

    private final class Participant: GesChangeParticipant {
        var side = "server"
        var lines: [String] = []

        func decide(_ proposal: GesChangeProposal) throws -> GesChangeDecision? {
            for change in proposal.changes {
                let entry = change.entry
                let identity = Self.key(entry.id) + (entry.hasPart ? " " + Self.key(entry.part) : "")
                lines.append("\(side) proposal \(identity) \(try change.proposed.json()) \(change.fields.isEmpty ? "-" : change.fields.joined(separator: ","))")
            }
            return .accept
        }

        private static func key(_ value: GesValue) -> String { value.integerValue.map { String($0) } ?? value.textValue ?? "" }
    }
}
