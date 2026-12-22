// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

struct GesMessageQueue {
    private var items: [GesPendingMessage?]

    init(capacity: Int = 16) { items = .init(repeating: nil, count: capacity) }

    private var head = 0
    private(set) var count = 0

    // Moves the entry into the queue: an entry holds several references, and a copy would retain each of them.
    mutating func enqueue(_ value: consuming GesPendingMessage) {
        if count == items.count {
            var expanded = [GesPendingMessage?](repeating: nil, count: max(1, items.count * 2))
            for index in 0..<count { expanded[index] = items[(head + index) % items.count].take() }
            items = expanded
            head = 0
        }
        var slot = head + count
        if slot >= items.count { slot -= items.count }
        items[slot] = consume value
        count += 1
    }

    // Reports every entry as discarded, in queue order. The host calls it on a copy of its queue before it clears the
    // queue, so an observer that reenters the host never meets the queue in the middle of a change.
    func reportDiscarded(to observer: (any GesRuntimeObserver)?) {
        guard let observer else { return }
        for index in 0..<count { if let item = items[(head + index) % items.count] { observer.messageDiscarded(id: item.id) } }
    }

    // Discards every entry without reporting it; the caller reports them first with reportDiscarded.
    mutating func clear() { while dequeue() != nil {} }

    // Reports, in queue order, the entries removeFailedRecipients removes; called on a copy like reportDiscarded.
    func reportFailedRecipients(discardingOutputsFrom id: Int64, to observer: (any GesRuntimeObserver)?) {
        guard let observer else { return }
        for index in 0..<count {
            if let item = items[(head + index) % items.count], !Self.keeps(item, discardingOutputsFrom: id) { observer.messageDiscarded(id: item.id) }
        }
    }

    // Removes the failed initialization's outputs and entries it left without recipients.
    mutating func removeFailedRecipients(discardingOutputsFrom id: Int64) {
        let length = count
        for _ in 0..<length { if let item = dequeue(), Self.keeps(item, discardingOutputsFrom: id) { enqueue(item) } }
    }

    // Removes the entry with the send ID, if present, keeping the order of the others.
    mutating func remove(id: Int64) -> Bool {
        var found = false
        let length = count
        for _ in 0..<length {
            guard let item = dequeue() else { break }
            if !found && item.id == id { found = true } else { enqueue(item) }
        }
        return found
    }

    // Discards every entry without reporting it.
    mutating func reset() {
        for index in items.indices { items[index] = nil }
        head = 0
        count = 0
    }

    private static func keeps(_ item: GesPendingMessage, discardingOutputsFrom id: Int64) -> Bool { item.initializationOutputID != id && item.hasRecipients }

    // Moves the oldest entry out; its slot keeps no reference.
    mutating func dequeue() -> GesPendingMessage? {
        if count == 0 { return nil }
        let item = items[head].take()
        head += 1
        if head == items.count { head = 0 }
        count -= 1
        return item
    }
}
