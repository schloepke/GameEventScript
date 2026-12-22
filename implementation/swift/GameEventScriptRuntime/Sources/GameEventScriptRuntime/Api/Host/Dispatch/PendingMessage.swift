// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

struct GesPendingMessage {
    let message: GameEventScriptMessage
    let exact: ContiguousArray<GesSubscriptionEntry>, names: ContiguousArray<GesSubscriptionEntry>
    /// Host-local send ID that observer callbacks report for this message.
    let id: Int64
    var initialization: GesProgramInstance? = nil
    var initializationOutputID: Int64 = 0
    /// The named timer whose firing this message is, or nil.
    var timer: GesNamedTimer? = nil
    /// The deferred send whose firing this message is, or nil (specs/HostRuntime.md#deferred-sends).
    var watcher: GesWatcher? = nil
    var exactIndex = 0, nameIndex = 0
    /// The answers for the message's `resolved` arguments that released it, or nil (specs/HostRuntime.md#resolved-arguments).
    var snapshot: GesHeldSnapshot? = nil

    func canReceive(_ entry: GesSubscriptionEntry) -> Bool { !(entry.instance?.initializationFailed ?? false) && entry.matches(message) }

    /// Adds the captured handlers that mark an argument `resolved` to the list; false when there are none.
    func collectResolving(into entries: inout ContiguousArray<GesSubscriptionEntry>) -> Bool {
        let start = entries.count
        for entry in exact where entry.resolvedArguments != nil && canReceive(entry) { entries.append(entry) }
        for entry in names where entry.resolvedArguments != nil && canReceive(entry) { entries.append(entry) }
        return entries.count > start
    }

    /// Whether any captured handler marks an argument `resolved`.
    var hasResolving: Bool { exact.contains { $0.resolvedArguments != nil } || names.contains { $0.resolvedArguments != nil } }

    var hasRecipients: Bool { exact.contains(where: canReceive) || names.contains(where: canReceive) }

    mutating func nextMatching() -> GesSubscriptionEntry? {
        while exactIndex < exact.count || nameIndex < names.count {
            let next: GesSubscriptionEntry
            if exactIndex >= exact.count {
                next = names[nameIndex]
                nameIndex += 1
            } else if nameIndex >= names.count || GesSubscriptionEntry.precedes(exact[exactIndex], names[nameIndex]) {
                next = exact[exactIndex]
                exactIndex += 1
            } else {
                next = names[nameIndex]
                nameIndex += 1
            }
            if canReceive(next) { return next }
        }
        return nil
    }
}
