// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptNetwork
import GameEventScriptRuntime

// The lease views of a case's client with the lines of their requests and changes (specs/Conformance/MarkdownFormat.md, the
// leaseView step).
final class LeaseViewObservations {
    private var views: [String: GesLeaseView] = [:]
    private var changes: [String] = []

    func step(_ connection: GesNetworkConnection, _ set: GesSchemaSet, _ step: Input) throws -> String {
        let name = try step.text("view")
        if let typeName = step["type"]?.stringValue {
            guard let type = set.handleTypes.first(where: { $0.name == typeName }) else { throw GesApiError.invalidArgument("No such handle type.") }
            let view = try GesLeaseView(connection: connection, leaseType: type, entry: GesHandle(parsing: step.text("entry")))
            views[name] = view
            view.onChange = { [unowned self, unowned view] in changes.append(Self.line(name, view)) }
            return Self.line(name, view)
        }
        let view = views[name]!
        let idle = step["idle"]?.integerValue.map(Int64.init)
        let call = try step.text("call")
        let sent: Bool
        switch call {
        case "acquire": sent = try view.acquire(idleMicroseconds: idle)
        case "takeOver": sent = try view.takeOver(idleMicroseconds: idle)
        case "acted": sent = view.acted()
        case "release": sent = view.release()
        case "detach":
            view.detach()
            return "client view \(name) detach"
        default: throw ConformanceExecutionError.invalidInput("Unknown call of a lease view.")
        }
        return "client view \(name) \(call) \(sent)"
    }

    // The changes the views reported since the last call.
    func takeChanges() -> [String] {
        defer { changes.removeAll() }
        return changes
    }

    private static func line(_ name: String, _ view: GesLeaseView) -> String {
        var line = "client view \(name) \(view.state)"
        if !view.holder.isNothing { line += " " + ((try? view.holder.json()) ?? "?") }
        if let lost = view.lostReason { line += " lost \(lost)" }
        if view.refusal != .none { line += " refused " + "\(view.refusal)" + (view.refusalDetail.map { " " + $0 } ?? "") }
        return line
    }
}
