// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The owner's before-image log (specs/HostRuntime.md#compensation): per change request of a party, the entries its commit
// wrote with their state before and after it, kept for the compensation window and bounded by a number of images. Expiry
// is lazy; the oldest records drop first. Never printed or loaded; a reset clears it.
final class GesCompensationImages {
    // A request of one writer: its party and its own transaction id.
    private struct WriterKey: Hashable {
        let author: Int
        let transaction: Int64
    }

    private var byWriter: [WriterKey: Record] = [:]
    private var byOwner: [Int64: Record] = [:]
    // The records in insertion order from orderHead on; the window is the same for each and the clock does not go back.
    private var order: [Record] = []
    private var orderHead = 0
    private var images = 0

    var window: Int64 = 0

    var maxImages = 4096

    // A nonpositive bound disables it.
    var enabled: Bool { window > 0 }

    // Keeps a record of the request (author, transaction), which the owner logged as ownerId.
    @discardableResult
    func add(_ author: Int, _ transaction: Int64, _ ownerId: Int64, _ kind: GesTransactionReason, _ images: [Image], _ now: Int64) -> Record {
        prune(now)
        // A request with more images than the bound keeps none of them, and its compensation answers expired.
        let oversized = maxImages > 0 && images.count > maxImages
        let kind = oversized ? GesTransactionReason.expired : kind
        let images = oversized ? [] : images
        let weight = images.isEmpty ? 1 : images.count
        while maxImages > 0 && orderHead < order.count && self.images + weight > maxImages { drop(dequeue()) }
        let record = Record(author, transaction, ownerId, kind, images, now > Int64.max - window ? Int64.max : now + window)
        record.weight = weight
        let key = WriterKey(author: author, transaction: transaction)
        if let old = byWriter[key] { drop(old) }
        byWriter[key] = record
        if ownerId != 0 { byOwner[ownerId] = record }
        order.append(record)
        self.images += weight
        return record
    }

    // Lets a repeated keyed request of the same author find the record of the first one. Each alias counts as one image
    // against the bound and evicts older records first; a repeat without room shares nothing, so its compensation answers
    // expired.
    func alias(_ author: Int, _ transaction: Int64, _ ownerId: Int64, _ now: Int64) {
        prune(now)
        guard let record = byOwner[ownerId], !record.dropped else { return }
        let key = WriterKey(author: author, transaction: transaction)
        if let held = byWriter[key], !held.dropped { return }
        while maxImages > 0 && orderHead < order.count && images + 1 > maxImages && order[orderHead] !== record { drop(dequeue()) }
        if maxImages > 0 && images + 1 > maxImages { return }
        record.aliases.append(transaction)
        record.weight += 1
        images += 1
        byWriter[key] = record
    }

    func find(_ author: Int, _ transaction: Int64, _ now: Int64) -> Record? {
        prune(now)
        guard let record = byWriter[WriterKey(author: author, transaction: transaction)], !record.dropped else { return nil }
        return record
    }

    func clear() {
        byWriter.removeAll()
        byOwner.removeAll()
        order.removeAll()
        orderHead = 0
        images = 0
    }

    private func dequeue() -> Record {
        let record = order[orderHead]
        orderHead += 1
        // Compacts the consumed front once it is at least half of the array.
        if orderHead >= 64 && orderHead * 2 >= order.count {
            order.removeFirst(orderHead)
            orderHead = 0
        }
        return record
    }

    private func prune(_ now: Int64) {
        while orderHead < order.count && order[orderHead].deadline <= now { drop(dequeue()) }
    }

    private func drop(_ record: Record) {
        if record.dropped { return }
        record.dropped = true
        images -= record.weight
        let key = WriterKey(author: record.author, transaction: record.transaction)
        if let held = byWriter[key], held === record { byWriter.removeValue(forKey: key) }
        for alias in record.aliases {
            let aliased = WriterKey(author: record.author, transaction: alias)
            if let held = byWriter[aliased], held === record { byWriter.removeValue(forKey: aliased) }
        }
        if let owned = byOwner[record.ownerId], owned === record { byOwner.removeValue(forKey: record.ownerId) }
    }

    // One request: kind none for a compensable commit, notFound for a rejected or parked one, notCompensable for one a
    // participant applies itself. result holds the first compensation's answer, which a repeat reports.
    final class Record {
        let author: Int
        let transaction: Int64
        let ownerId: Int64
        var kind: GesTransactionReason
        let images: [Image]
        let deadline: Int64
        var result: GesTransactionReason?
        var dropped = false
        var aliases: [Int64] = []
        // The images it counts against the bound: its own (at least one) plus one per alias.
        var weight = 1

        init(_ author: Int, _ transaction: Int64, _ ownerId: Int64, _ kind: GesTransactionReason, _ images: [Image], _ deadline: Int64) {
            self.author = author
            self.transaction = transaction
            self.ownerId = ownerId
            self.kind = kind
            self.images = images
            self.deadline = deadline
        }
    }

    // One written entry: its state before and after the commit (Nothing when absent), the store revision after it (-1 when
    // absent; unused for a native source, which compares the state) and the request's operations on it.
    struct Image {
        let entry: GesHandle
        let before: GesValue
        let after: GesValue
        let revision: Int64
        let operations: [GesChangeOperation]
    }
}
