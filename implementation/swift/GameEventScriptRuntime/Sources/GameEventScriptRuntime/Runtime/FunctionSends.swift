// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The messages of a running function call, held in their order until it returns (specs/HostRuntime.md#sends-of-a-call). Its
/// answers are those the receiver would give at once, counting the places the call holds already.
final class GesFunctionSends {
    private struct Entry {
        let message: GameEventScriptMessage
        let publish: Bool
    }

    private var entries: [Entry] = []
    // Places in the receiving host's queue the held messages will take.
    private var reserved = 0
    private var receiver: (any GesMessageReceiver)?
    // The receiver when it is a context, the only one that can say no.
    private var context: GesContext?
    // What a publication of an extension was refused for; it ends the call once the extension returns.
    var pendingFault: GesRuntimeError?

    var count: Int { entries.count }

    func begin(_ receiver: (any GesMessageReceiver)?) {
        guard let receiver else { return }
        self.receiver = receiver
        context = receiver as? GesContext
    }

    // Every message is kept, also one nobody will take: the host reports it at the release as it would at once.
    func emit(_ message: GameEventScriptMessage) -> Bool {
        if receiver == nil { return false }
        let accepted = reserve(message)
        entries.append(.init(message: message, publish: false))
        return accepted
    }

    func publish(_ message: GameEventScriptMessage) throws(GesRuntimeError) -> GesPublishResult {
        if receiver == nil { return .init(localAccepted: false, outboundAttempted: false, outboundAccepted: false) }
        try rejectInternal(message)
        let accepted = reserve(message)
        entries.append(.init(message: message, publish: true))
        return .init(localAccepted: accepted, outboundAttempted: false, outboundAccepted: false, outboundDeferred: hasPublishSink)
    }

    func isFull(for message: GameEventScriptMessage) -> Bool {
        guard let context else { return false }
        return !context.hasRoom(reserved) && context.hasRecipient(message)
    }

    func hasRecipient(_ message: GameEventScriptMessage) -> Bool { receiver != nil && context?.hasRecipient(message) ?? true }

    func hasRoom(_ places: Int) -> Bool { context?.hasRoom(places + reserved) ?? true }

    var hasPublishSink: Bool { context?.hasPublishSink ?? false }

    var queueLimit: Int { context?.queueLimit ?? 0 }

    func rejectInternal(_ message: GameEventScriptMessage) throws(GesRuntimeError) { try context?.rejectInternal(message) }

    // Hands the messages to the receiver in their order.
    func release() throws {
        for index in 0..<entries.count {
            let entry = entries[index]
            if let context {
                if entry.publish { _ = try context.publishUnchecked(entry.message) } else { _ = context.emitUnchecked(entry.message) }
            } else if entry.publish {
                try receiver!.publish(entry.message)
            } else {
                try receiver!.emit(entry.message)
            }
        }
    }

    func end() {
        if !entries.isEmpty { entries.removeAll(keepingCapacity: true) }
        reserved = 0
        if pendingFault != nil { pendingFault = nil }
        if receiver == nil { return }
        receiver = nil
        context = nil
    }

    private func reserve(_ message: GameEventScriptMessage) -> Bool {
        guard let context else { return true }
        if !context.hasRecipient(message) || !context.hasRoom(reserved) { return false }
        reserved += 1
        return true
    }
}
