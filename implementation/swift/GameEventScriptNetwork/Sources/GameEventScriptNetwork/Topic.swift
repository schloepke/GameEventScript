// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

// The states of one topic in one direction: their numbers and the ring of recent full records. Both sides apply the
// same ring rule, so the receiver's ring holds every state from a base on that the sender's ring holds. The receiver's ring
// copies the records; the sender's refers to the published states, which the connections of a server end share.
final class GesNetworkTopic {
    static let maximumStates = 32

    let schema: GesBoundSchema
    private let maxRecord: Int
    private var offsets = [Int](repeating: 0, count: GesNetworkTopic.maximumStates)
    private var lengths = [Int](repeating: 0, count: GesNetworkTopic.maximumStates)
    private var numbers = [UInt16](repeating: 0, count: GesNetworkTopic.maximumStates)
    // The index of the packet that carried the state's last fragment; -1 while it is not completely sent. Stream and
    // message transports confirm a state through it.
    private var packets = [Int64](repeating: 0, count: GesNetworkTopic.maximumStates)
    // Whether the receiver confirmed the state; datagram transports confirm through it.
    private var confirmed = [Bool](repeating: false, count: GesNetworkTopic.maximumStates)
    private var states: [GesNetworkTopicState?]
    private var bytes = UnsafeMutableRawBufferPointer(start: nil, count: 0)
    private var end = 0
    private var first = 0
    private var count = 0
    private var held: Int64 = 0

    // The states of a topic this side publishes; nil for a topic it receives.
    var share: GesNetworkStateShare?
    // Whether the server's host subscribed the client to this topic; a client's own topics always are.
    var subscribed: Bool
    // The number of the next reliable state.
    var next: UInt16 = 0
    // The count of states added and of states whose last fragment is sent.
    private var added: Int64 = 0
    private var completed: Int64 = 0
    // The record being decoded from a received delta.
    let scratch: UnsafeMutableRawBufferPointer
    // The message of the latest state being sent; on a datagram transport it stays for the fragments to resend.
    var message = GesNetworkStateMessage()

    init(_ schema: GesBoundSchema, subscribed: Bool, share: GesNetworkStateShare?) {
        self.schema = schema
        self.subscribed = subscribed
        self.share = share
        maxRecord = schema.maxByteCount
        states = share == nil ? [] : [GesNetworkTopicState?](repeating: nil, count: Self.maximumStates)
        scratch = share == nil ? .allocate(byteCount: maxRecord, alignment: 8) : UnsafeMutableRawBufferPointer(start: nil, count: 0)
    }

    deinit {
        scratch.deallocate()
        bytes.deallocate()
    }

    // The message of a new state with its number: the delta to the newest confirmed state when it is shorter than the full
    // record, else the full record. The caller releases it.
    func encode(_ state: GesNetworkTopicState, _ acknowledged: Int64, _ number: UInt16, _ flag: UInt8) -> GesNetworkStateMessage {
        let slot = newest(acknowledged)
        let distance = slot < 0 ? 0 : Int(number &- numbers[slot])
        return share!.encode(schema, state, base: distance == 0 ? nil : states[slot], distance: distance, flag: flag)
    }

    // Adds a received state with its number and full record.
    func add(_ record: UnsafeRawBufferPointer, _ limit: Int64, _ number: UInt16) {
        evict(record.count, limit)
        if count == 0 { end = 0 }
        if bytes.count - end < record.count { makeRoom(record.count, limit) }
        if record.count > 0 { (bytes.baseAddress! + end).copyMemory(from: record.baseAddress!, byteCount: record.count) }
        offsets[append(record.count, number)] = end
        end += record.count
    }

    // Adds a published state with its number; the ring holds it.
    func add(_ state: GesNetworkTopicState, _ limit: Int64, _ number: UInt16) {
        evict(state.length, limit)
        GesNetworkStateShare.hold(state)
        states[append(state.length, number)] = state
    }

    // Older states leave while the ring would exceed its limits with one of the length.
    private func evict(_ length: Int, _ limit: Int64) {
        while count > 0 && (count + 1 > Self.maximumStates || held + Int64(length) > limit) {
            held -= Int64(lengths[first])
            share?.drop(&states[first])
            first = (first + 1) % Self.maximumStates
            count -= 1
        }
    }

    private func append(_ length: Int, _ number: UInt16) -> Int {
        let slot = (first + count) % Self.maximumStates
        lengths[slot] = length
        numbers[slot] = number
        packets[slot] = -1
        confirmed[slot] = false
        held += Int64(length)
        count += 1
        added += 1
        return slot
    }

    // Moves the held records to the start and grows the storage up to the most the ring can hold.
    private func makeRoom(_ length: Int, _ limit: Int64) {
        let start = count == 0 ? 0 : offsets[first]
        let used = end - start
        var target = bytes
        if bytes.count - used < length {
            let bound = max(min(limit, Int64(Self.maximumStates) * Int64(maxRecord)), Int64(maxRecord))
            target = .allocate(byteCount: Int(min(bound, max(Int64(bytes.count) * 2, Int64(used + length)))), alignment: 8)
        }
        if used > 0 {
            // The ranges may overlap when the storage is kept.
            target.baseAddress!.copyMemory(from: bytes.baseAddress! + start, byteCount: used)
        }
        if target.baseAddress != bytes.baseAddress {
            bytes.deallocate()
            bytes = target
        }
        for index in 0..<count { offsets[(first + index) % Self.maximumStates] -= start }
        end = used
    }

    // Records the packet that carried the last fragment of the next state; a state no longer held is skipped.
    func markSent(_ packet: Int64) {
        let index = completed
        completed += 1
        let oldest = added - Int64(count)
        if index >= oldest && index < added { packets[(first + Int(index - oldest)) % Self.maximumStates] = packet }
    }

    // Whether the held state with the number is confirmed; false when the ring does not hold it.
    func isConfirmed(_ number: UInt16) -> Bool {
        var index = count - 1
        while index >= 0 {
            let slot = (first + index) % Self.maximumStates
            if numbers[slot] == number { return confirmed[slot] }
            index -= 1
        }
        return false
    }

    // Confirms the held state with the number; a state no longer held is skipped.
    func confirm(_ number: UInt16) {
        var index = count - 1
        while index >= 0 {
            let slot = (first + index) % Self.maximumStates
            if numbers[slot] == number {
                confirmed[slot] = true
                return
            }
            index -= 1
        }
    }

    // The slot of the newest confirmed state, confirmed directly or carried completely by a packet up to the acknowledged one;
    // -1 when none is confirmed.
    private func newest(_ acknowledged: Int64) -> Int {
        var index = count - 1
        while index >= 0 {
            let slot = (first + index) % Self.maximumStates
            let packet = packets[slot]
            if confirmed[slot] || (packet >= 0 && packet <= acknowledged) { return slot }
            index -= 1
        }
        return -1
    }

    // Finds the held received state with the number; false when the ring does not hold it.
    func find(_ number: UInt16, _ record: inout UnsafeRawBufferPointer) -> Bool {
        var index = count - 1
        while index >= 0 {
            let slot = (first + index) % Self.maximumStates
            if numbers[slot] == number {
                record = UnsafeRawBufferPointer(rebasing: bytes[offsets[slot]..<offsets[slot] + lengths[slot]])
                return true
            }
            index -= 1
        }
        return false
    }

    // Empties the ring; the numbering continues.
    func clear() {
        if let share {
            for index in 0..<count { share.drop(&states[(first + index) % Self.maximumStates]) }
        }
        first = 0
        count = 0
        end = 0
        held = 0
    }

    // A resumed session (specs/Network.md#resuming): the peer holds every state but the newest unsent ones, which are sent
    // again and confirmed anew; the packets of the previous transport no longer count.
    func resume(unsent: Int) {
        for index in 0..<count {
            let slot = (first + index) % Self.maximumStates
            packets[slot] = -1
            confirmed[slot] = count - index > unsent
        }
        completed = added - min(Int64(unsent), added)
    }

    // Lets every published state go.
    func releaseStates() {
        guard let share else { return }
        clear()
        share.release(&message)
    }

    // Empties the ring and restarts the numbering, as for a new session.
    func reset() {
        clear()
        share?.release(&message)
        next = 0
        added = 0
        completed = 0
    }
}
