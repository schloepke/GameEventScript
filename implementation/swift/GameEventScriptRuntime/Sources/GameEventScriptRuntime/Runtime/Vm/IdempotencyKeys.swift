// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The host's idempotency keys (specs/HostRuntime.md#idempotency-keys): the first result of each keyed transaction per author
// and key, kept from that result until the window ends. A pending transaction keeps its key without an expiry until it
// settles; a transient result frees the key for a retry. Never printed or loaded; a reset clears them.
final class GesIdempotencyKeys {
    static let defaultWindow: Int64 = 60_000_000
    static let defaultMaxKeys = 1024
    static let defaultMaxKeysPerParty = 256
    static let maxKeyBytes = 128

    private final class Entry {
        let key: GesIdempotencyKey
        let id: Int64
        var pending = false
        var removed = false
        var expires: Int64 = 0
        var reason = GesTransactionReason.none
        var detail: String?
        var conflicts = 0
        var issues: GesLoggedIssues?

        init(_ key: GesIdempotencyKey, _ id: Int64) {
            self.key = key
            self.id = id
        }
    }

    private let clock: GesCallClock
    private var entries: [GesIdempotencyKey: Entry] = [:]
    private var byId: [Int64: Entry] = [:]
    // Settled entries in expiry order: the window is the same for every entry and the clock does not go back.
    private var expiry: [Entry] = []
    private var expiryHead = 0
    private var perParty: [Int64: Int] = [:]

    init(clock: GesCallClock) { self.clock = clock }

    // How long a settled key lives, in microseconds of the host clock; 0 or less turns keys off.
    var window = defaultWindow

    // The host-wide bound; 0 or less is none.
    var maxKeys = defaultMaxKeys

    // The bound per party; local blocks, author 0, count against the host-wide bound only. 0 or less is none.
    var maxKeysPerParty = defaultMaxKeysPerParty

    var enabled: Bool { window > 0 }

    private var now: Int64 { clock.now }

    // The key of a value: a Text of 1 to maxKeyBytes UTF-8 bytes or an integral unitless Number in Int64; nil otherwise.
    static func keyOf(_ author: Int64, _ value: GesValue) -> GesIdempotencyKey? {
        if value.kind == .text {
            let text = value.textValue!
            let bytes = text.utf8.count
            return bytes >= 1 && bytes <= maxKeyBytes ? GesIdempotencyKey(author: author, text: text, number: 0) : nil
        }
        if value.unit != .none { return nil }
        if value.kind == .integer { return GesIdempotencyKey(author: author, text: nil, number: value.integerValue!) }
        if value.kind == .float, let float = value.floatValue, float.rounded(.down) == float, float >= -9.2233720368547758E18, float < 9.2233720368547758E18 {
            return GesIdempotencyKey(author: author, text: nil, number: Int64(float))
        }
        return nil
    }

    // The transaction id the key's first result has, or 0 when the key is free.
    func find(_ key: GesIdempotencyKey) -> Int64 {
        sweep()
        return entries[key]?.id ?? 0
    }

    // Whether a new key of the author fits the bounds beside `held` keys a function call records when it completes.
    func hasRoom(_ author: Int64, held: Int = 0) -> Bool {
        sweep()
        if maxKeys > 0 && entries.count + held >= maxKeys { return false }
        return author == 0 || maxKeysPerParty <= 0 || (perParty[author] ?? 0) < maxKeysPerParty
    }

    // Records the first result of a keyed transaction; a pending one waits for settle, a transient one records nothing.
    func record(_ key: GesIdempotencyKey, _ id: Int64, _ reason: GesTransactionReason, _ detail: String?, _ conflicts: Int, pending: Bool, issues: GesLoggedIssues? = nil) {
        if !enabled || !pending && Self.transient(reason) || entries[key] != nil { return }
        let entry = Entry(key, id)
        entry.pending = pending
        entries[key] = entry
        byId[id] = entry
        if key.author != 0 { perParty[key.author, default: 0] += 1 }
        if !pending { settled(entry, reason, detail, conflicts, issues) }
    }

    // Settles the key of a pending transaction with its answer.
    func settle(_ id: Int64, _ reason: GesTransactionReason, _ detail: String?, _ conflicts: Int, _ issues: GesLoggedIssues? = nil) {
        guard let entry = byId[id], entry.pending else { return }
        if Self.transient(reason) { remove(entry) } else { settled(entry, reason, detail, conflicts, issues) }
    }

    // The kept result of a settled keyed transaction while its key lives, for `@Transaction` reads the log has dropped.
    func kept(_ id: Int64) -> (reason: GesTransactionReason, detail: String?, conflicts: Int, issues: GesLoggedIssues?)? {
        sweep()
        guard let entry = byId[id], !entry.pending else { return nil }
        return (entry.reason, entry.detail, entry.conflicts, entry.issues)
    }

    // The ids of the settled keyed transactions.
    var keptIds: [Int64] {
        sweep()
        return byId.values.filter { !$0.pending }.map(\.id)
    }

    // Drops the expired keys; reads and the log fallback see only live ones after a sweep.
    private func sweep() {
        if expiryHead == expiry.count { return }
        let now = self.now
        while expiryHead < expiry.count && (expiry[expiryHead].removed || expiry[expiryHead].expires <= now) {
            let entry = expiry[expiryHead]
            expiryHead += 1
            if !entry.removed { remove(entry) }
        }
        if expiryHead == expiry.count {
            expiry.removeAll(keepingCapacity: true)
            expiryHead = 0
        } else if expiryHead >= 64 && expiryHead * 2 >= expiry.count {
            expiry.removeFirst(expiryHead)
            expiryHead = 0
        }
    }

    func clear() {
        entries.removeAll()
        byId.removeAll()
        expiry.removeAll()
        expiryHead = 0
        perParty.removeAll()
    }

    // The reasons that leave a key free for a retry: the owner decided nothing, or the obstacle, a missing root, a lease or a
    // failure of a source or commit writer that kept nothing, may go
    // (specs/HostRuntime.md#idempotency-keys).
    static func transient(_ reason: GesTransactionReason) -> Bool {
        switch reason {
        case .unreachable, .pendingLimit, .ownerLimit, .missingRoot, .leased, .sourceFailed, .documentLimit: true
        default: false
        }
    }

    private func settled(_ entry: Entry, _ reason: GesTransactionReason, _ detail: String?, _ conflicts: Int, _ issues: GesLoggedIssues?) {
        let now = self.now
        entry.pending = false
        entry.reason = reason
        entry.detail = detail
        entry.issues = reason == .none ? nil : issues
        entry.conflicts = reason == .conflict ? conflicts : 0
        entry.expires = now > Int64.max - window ? Int64.max : now + window
        expiry.append(entry)
    }

    private func remove(_ entry: Entry) {
        entry.removed = true
        entries[entry.key] = nil
        byId[entry.id] = nil
        let author = entry.key.author
        if author != 0, let count = perParty[author] { perParty[author] = count <= 1 ? nil : count - 1 }
    }
}

// One idempotency key of an author: the party number, 0 for the host's own blocks, and a Text or an Int64. Texts compare
// by Unicode scalars, as GES Text does.
struct GesIdempotencyKey: Hashable {
    let author: Int64
    let text: String?
    let number: Int64

    // The key as a GES value: the Text or an Int64 Number.
    var value: GesValue { text.map { .text($0) } ?? .integer(number) }

    static func == (left: Self, right: Self) -> Bool {
        guard left.author == right.author, left.number == right.number else { return false }
        switch (left.text, right.text) {
        case (nil, nil): return true
        case (let a?, let b?): return a.unicodeScalars.elementsEqual(b.unicodeScalars)
        default: return false
        }
    }

    func hash(into hasher: inout Hasher) {
        hasher.combine(author)
        hasher.combine(number)
        if let text {
            hasher.combine(true)
            for byte in text.utf8 { hasher.combine(byte) }
        } else {
            hasher.combine(false)
        }
    }
}
