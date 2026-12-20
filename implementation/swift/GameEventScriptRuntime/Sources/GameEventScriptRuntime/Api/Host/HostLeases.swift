// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Leases at a host (specs/HostRuntime.md#leases-in-a-host): their store is a read-only source, the host ends due leases between
// messages, checks the change requests it decides once more, and ends the leases on entries that leave the leased type.
extension GameEventScriptHost {
    // Connects the new host with leases whose source it has; the leased types then record their removals.
    func attachLeases(_ leases: [GesLeases]) {
        self.leases = leases
        for item in leases {
            item.attach(GesLeaseReports(self, item))
            storage.store(item.type.root!.name)?.leased = true
        }
    }

    // Ends the leases that are due. It runs at the start of each frame and between messages only: what a handler reads never ends one.
    func advanceLeases() { for item in leases { item.advance() } }

    // Rejects a request that changes an entry another session leases, with the issues of all leases in operation order.
    func checkLeases(_ request: GesChangeRequest) {
        var leased: [GesChangeIssue] = []
        for item in leases { leased += item.issues(request, session: request.leaseSession(for: item.type)) }
        if leased.isEmpty { return }
        leased.sort { $0.operation < $1.operation }
        storage.reject(.leased)
        for issue in leased { storage.addIssue(request.operations, issue) }
    }

    // Whether a session holds the lease of an entry.
    func isLeased(_ entry: GesHandle) -> Bool { leases.contains { $0.isLeased(entry) } }

    // Ends the leases on the entries a commit or reported batch removed from a leased type, after the store listeners heard it.
    func endLeases() {
        let events = storage.events
        for item in leases {
            let root = item.type.root!.name
            let removed = events.compactMap { $0.kind == .remove && $0.store.type.name == root ? $0.key : nil }
            if removed.isEmpty { continue }
            callbackDepth += 1
            defer { callbackDepth -= 1 }
            item.removed(removed)
        }
    }

    // A reset that clears the host's storage ends the leases on the types it stores.
    func releaseStoredLeases() {
        for item in leases {
            if let store = storage.store(item.type.root!.name), store.source == nil { item.release { _ in true } }
        }
    }
}

// Hears the leases that begin and end, and queues each change as a report for the host's next message boundary. Leases outlive the
// hosts that read them, so it keeps none alive.
private final class GesLeaseReports: GesStoreListener {
    private weak var host: GameEventScriptHost?
    private unowned let leases: GesLeases

    init(_ host: GameEventScriptHost, _ leases: GesLeases) {
        self.host = host
        self.leases = leases
    }

    func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) {
        guard let host else {
            leases.detach(self)
            return
        }
        let batch = removed.map { GesHandleChange(kind: .removed, handle: $0) } + created.map { GesHandleChange(kind: .created, handle: $0) }
        host.reports.append((batch, nil))
    }
}
