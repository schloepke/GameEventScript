// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

// One published state of a topic: an immutable full record that the kept states of an end and the slots, stages and rings
// of its connections hold, with the deltas made to it. The holds are counted by hand, so that the state returns to the
// pool. The plain values here check no exclusivity at run time, as in GesNetworkConnection: each access is a single read or
// write.
final class GesNetworkTopicState {
    @exclusivity(unchecked) fileprivate var bytes = UnsafeMutableRawBufferPointer(start: nil, count: 0)
    @exclusivity(unchecked) fileprivate(set) var length = 0
    // Never used again, so that a delta names its base without holding it.
    @exclusivity(unchecked) fileprivate(set) var serial: Int64 = 0
    @exclusivity(unchecked) fileprivate var holds = 0
    // The kept states of the route while they hold this one: only then its deltas are kept, the newest first.
    @exclusivity(unchecked) fileprivate unowned(unsafe) var kept: GesNetworkKeptStates?
    @exclusivity(unchecked) fileprivate var deltas: GesNetworkStateDelta?
    @exclusivity(unchecked) fileprivate var deltaCount = 0

    var record: UnsafeRawBufferPointer {
        assert(holds > 0, "The state is in the pool.")
        return UnsafeRawBufferPointer(start: bytes.baseAddress, count: length)
    }

    deinit { bytes.deallocate() }
}

// The delta of a state to one base; its length is -1 when the full record travels instead.
final class GesNetworkStateDelta {
    @exclusivity(unchecked) fileprivate var storage = UnsafeMutableRawBufferPointer(start: nil, count: 0)
    @exclusivity(unchecked) fileprivate(set) var length = 0
    @exclusivity(unchecked) fileprivate var base: Int64 = 0
    @exclusivity(unchecked) fileprivate var holds = 0
    // The next older delta of the same state.
    @exclusivity(unchecked) fileprivate var next: GesNetworkStateDelta?

    var bytes: UnsafeRawBufferPointer {
        assert(holds > 0, "The delta is in the pool.")
        return UnsafeRawBufferPointer(start: storage.baseAddress, count: length)
    }

    deinit { storage.deallocate() }
}

// The message of one state for one connection: its mode byte and, behind it, a delta or the full record, which it holds.
struct GesNetworkStateMessage {
    var mode: UInt8 = 0
    var delta: GesNetworkStateDelta?
    var state: GesNetworkTopicState?

    // Valid while the message is held.
    var body: UnsafeRawBufferPointer { delta?.bytes ?? state!.record }

    var length: Int { 1 + (delta?.length ?? state!.length) }
}

// The newest states of one route, the newest last, with a key per state that tells most different records apart.
final class GesNetworkKeptStates {
    @exclusivity(unchecked) fileprivate var keys = ContiguousArray<UInt64>()
    @exclusivity(unchecked) fileprivate(set) var states = ContiguousArray<GesNetworkTopicState>()
    // The bytes of the records and their deltas.
    @exclusivity(unchecked) fileprivate(set) var bytes = 0

    var count: Int { states.count }
}

// The published states of the connections of one server end and the deltas between them, each encoded once: schema, state and
// base decide the bytes, so they are the same for every client (specs/Network.md#topics). A state is found again by its
// bytes. A connection without a server end has a share that keeps nothing: every publish makes a state.
final class GesNetworkStateShare {
    // The bounds per route: the newest state stays whatever its size. Fewer clients publish fewer different states, so that
    // an end keeps a few states and bytes per client, but as many states as it has clients within the whole bounds, and only
    // the newest for a single client, which shares with nobody.
    static let maximumStates = 128
    private static let statesPerClient = 8
    static let maximumBytes = 1 << 20
    private static let bytesPerClient = 128 << 10
    // As many deltas per state as a ring holds bases.
    static let maximumDeltas = GesNetworkTopic.maximumStates
    // The whole comparisons of one publish; those of records below the length do not count, because their key covers them.
    private static let maximumComparisons = 4
    private static let shortRecord = 64
    private static let maximumFree = 1024

    let keeps: Bool
    @exclusivity(unchecked) private var routes: [GesNetworkKeptStates?] = []
    @exclusivity(unchecked) private var freeStates = ContiguousArray<GesNetworkTopicState>()
    @exclusivity(unchecked) private var freeDeltas = ContiguousArray<GesNetworkStateDelta>()
    private let buffers = GesNetworkStateBuffers()
    @exclusivity(unchecked) private var scratch = UnsafeMutableRawBufferPointer(start: nil, count: 0)
    @exclusivity(unchecked) private var serial: Int64 = 0
    @exclusivity(unchecked) private var bound = maximumStates
    @exclusivity(unchecked) private var clients = maximumStates

    // The states and deltas outside the pool and the deltas encoded so far, for tests.
    @exclusivity(unchecked) private(set) var heldStates = 0
    @exclusivity(unchecked) private(set) var heldDeltas = 0
    @exclusivity(unchecked) private(set) var encodedDeltas: Int64 = 0

    init(keeps: Bool) { self.keeps = keeps }

    deinit { scratch.deallocate() }

    func kept(_ route: Int) -> GesNetworkKeptStates? { route < routes.count ? routes[route] : nil }

    // The state with the record, held for the caller: a kept one of the route when its bytes are equal, which then counts as
    // the newest, else a new one.
    func take(_ route: Int, _ record: UnsafeRawBufferPointer) -> GesNetworkTopicState {
        if !keeps { return make(record) }
        while routes.count <= route { routes.append(nil) }
        let kept: GesNetworkKeptStates
        if let known = routes[route] {
            kept = known
        } else {
            kept = GesNetworkKeptStates()
            routes[route] = kept
        }
        let key = Self.key(record)
        if let state = Self.find(kept, key, record) {
            state.holds += 1
            return state
        }
        while kept.count >= bound { dropOldest(kept) }
        let state = make(record)
        state.holds += 1
        state.kept = kept
        kept.keys.append(key)
        kept.states.append(state)
        kept.bytes += record.count
        trim(kept)
        return state
    }

    private static func find(_ kept: GesNetworkKeptStates, _ key: UInt64, _ record: UnsafeRawBufferPointer) -> GesNetworkTopicState? {
        var comparisons = 0
        var index = kept.count
        while let found = previous(kept, key, before: index) {
            index = found
            let state = kept.states[index]
            if state.length != record.count { continue }
            if record.count >= shortRecord {
                comparisons += 1
                if comparisons > maximumComparisons { return nil }
            }
            if !equal(state.record, record) { continue }
            if index < kept.count - 1 {
                kept.keys.remove(at: index)
                kept.states.remove(at: index)
                kept.keys.append(key)
                kept.states.append(state)
            }
            return state
        }
        return nil
    }

    // The newest place of a key before an index; nil without one.
    private static func previous(_ kept: GesNetworkKeptStates, _ key: UInt64, before end: Int) -> Int? {
        kept.keys.withUnsafeBufferPointer { keys in
            var index = end - 1
            while index >= 0 {
                if keys[index] == key { return index }
                index -= 1
            }
            return nil
        }
    }

    // Compares two records of equal length, 64 bytes at a time.
    static func equal(_ left: UnsafeRawBufferPointer, _ right: UnsafeRawBufferPointer) -> Bool {
        let count = left.count
        guard count > 0, let left = left.baseAddress, let right = right.baseAddress else { return true }
        var at = 0
        while count - at >= 64 {
            let difference = left.loadUnaligned(fromByteOffset: at, as: SIMD8<UInt64>.self) ^ right.loadUnaligned(fromByteOffset: at, as: SIMD8<UInt64>.self)
            if difference != .zero { return false }
            at += 64
        }
        while count - at >= 8 {
            if left.loadUnaligned(fromByteOffset: at, as: UInt64.self) != right.loadUnaligned(fromByteOffset: at, as: UInt64.self) { return false }
            at += 8
        }
        while at < count {
            if left.load(fromByteOffset: at, as: UInt8.self) != right.load(fromByteOffset: at, as: UInt8.self) { return false }
            at += 1
        }
        return true
    }

    // Eight words spread over the record from its first to its last byte; up to 64 bytes they cover all of it.
    private static func key(_ record: UnsafeRawBufferPointer) -> UInt64 {
        var hash = UInt64(record.count)
        if record.count < 8 {
            for value in record { hash = mix(hash, UInt64(value)) }
            return hash
        }
        let last = record.count - 8
        for index in 0..<8 { hash = mix(hash, record.loadUnaligned(fromByteOffset: index * last / 7, as: UInt64.self)) }
        return hash
    }

    private static func mix(_ hash: UInt64, _ word: UInt64) -> UInt64 {
        let mixed = (hash ^ word) &* 0x9E37_79B9_7F4A_7C15
        return mixed ^ (mixed >> 29)
    }

    private func trim(_ kept: GesNetworkKeptStates) {
        while kept.count > 1 && (kept.bytes > Self.maximumBytes || (kept.bytes > clients * Self.bytesPerClient && kept.count > clients)) { dropOldest(kept) }
    }

    private func dropOldest(_ kept: GesNetworkKeptStates) {
        kept.keys.removeFirst()
        forget(kept, kept.states.removeFirst())
    }

    // Lets a kept state go with its deltas; whoever still sends it encodes for itself.
    private func forget(_ kept: GesNetworkKeptStates, _ state: GesNetworkTopicState) {
        kept.bytes -= state.length
        var next = state.deltas
        state.deltas = nil
        while let delta = next {
            next = delta.next
            delta.next = nil
            kept.bytes -= max(0, delta.length)
            release(delta)
        }
        state.deltaCount = 0
        state.kept = nil
        release(state)
    }

    // Fits the bounds to the clients of the end. When some left, the states beyond the bounds and the free buffers go, which
    // the clients that stay would not fill again; without a client everything goes.
    func fit(clients: Int, left: Bool) {
        self.clients = clients
        bound = clients <= 1 ? 1 : min(Self.maximumStates, clients * Self.statesPerClient)
        if !left { return }
        if clients == 0 { return clear() }
        for case let kept? in routes {
            while kept.count > bound { dropOldest(kept) }
            trim(kept)
        }
        buffers.clear()
    }

    // Lets every kept state and the pool go.
    func clear() {
        for case let kept? in routes {
            for state in kept.states { forget(kept, state) }
            kept.states.removeAll(keepingCapacity: true)
            kept.keys.removeAll(keepingCapacity: true)
        }
        freeStates.removeAll()
        freeDeltas.removeAll()
        buffers.clear()
    }

    private func make(_ record: UnsafeRawBufferPointer) -> GesNetworkTopicState {
        let state = freeStates.popLast() ?? GesNetworkTopicState()
        state.bytes = buffers.take(record.count)
        if record.count > 0 { state.bytes.baseAddress!.copyMemory(from: record.baseAddress!, byteCount: record.count) }
        serial += 1
        state.length = record.count
        state.serial = serial
        state.holds = 1
        heldStates += 1
        return state
    }

    // Holds the state in the field instead of the one it held.
    func put(_ target: inout GesNetworkTopicState?, _ state: GesNetworkTopicState) {
        let old = target
        Self.hold(state)
        target = state
        if let old { release(old) }
    }

    // Empties a field.
    func drop(_ target: inout GesNetworkTopicState?) {
        guard let old = target else { return }
        target = nil
        release(old)
    }

    static func hold(_ state: GesNetworkTopicState) {
        assert(state.holds > 0, "The state is in the pool.")
        state.holds += 1
    }

    func release(_ state: GesNetworkTopicState) {
        assert(state.holds > 0, "The state is in the pool.")
        state.holds -= 1
        if state.holds > 0 { return }
        heldStates -= 1
        buffers.giveBack(state.bytes)
        state.bytes = UnsafeMutableRawBufferPointer(start: nil, count: 0)
        if freeStates.count < Self.maximumFree { freeStates.append(state) }
    }

    private func release(_ delta: GesNetworkStateDelta) {
        assert(delta.holds > 0, "The delta is in the pool.")
        delta.holds -= 1
        if delta.holds > 0 { return }
        heldDeltas -= 1
        buffers.giveBack(delta.storage)
        delta.storage = UnsafeMutableRawBufferPointer(start: nil, count: 0)
        if freeDeltas.count < Self.maximumFree { freeDeltas.append(delta) }
    }

    // Lets the delta or state of a message go and empties it.
    func release(_ message: inout GesNetworkStateMessage) {
        let old = message
        message = GesNetworkStateMessage()
        if let delta = old.delta { release(delta) }
        if let state = old.state { release(state) }
    }

    // The message of a state: the delta to the base when it is shorter than the full record, else the full record.
    func encode(_ schema: GesBoundSchema, _ state: GesNetworkTopicState, base: GesNetworkTopicState?, distance: Int, flag: UInt8) -> GesNetworkStateMessage {
        if let base {
            let delta = delta(schema, state, base)
            if delta.length >= 0 { return GesNetworkStateMessage(mode: UInt8(distance) | flag, delta: delta) }
            release(delta)
        }
        Self.hold(state)
        return GesNetworkStateMessage(mode: flag, state: state)
    }

    // The delta of a state to a base, held for the caller.
    private func delta(_ schema: GesBoundSchema, _ state: GesNetworkTopicState, _ base: GesNetworkTopicState) -> GesNetworkStateDelta {
        var known = state.deltas
        while let delta = known {
            if delta.base == base.serial {
                delta.holds += 1
                return delta
            }
            known = delta.next
        }
        let maximum = schema.maxByteCount
        if scratch.count < maximum {
            scratch.deallocate()
            scratch = .allocate(byteCount: maximum, alignment: 8)
        }
        let delta = freeDeltas.popLast() ?? GesNetworkStateDelta()
        delta.base = base.serial
        delta.length = -1
        delta.holds = 1
        heldDeltas += 1
        encodedDeltas += 1
        // A record without a delta, such as one with another key or an invalid one, travels in full.
        if let length = try? GesSchemaDelta.encode(schema, record: state.record, baseline: base.record, into: UnsafeMutableRawBufferPointer(rebasing: scratch[0..<maximum])),
            length < state.length
        {
            delta.storage = buffers.take(length)
            if length > 0 { delta.storage.baseAddress!.copyMemory(from: scratch.baseAddress!, byteCount: length) }
            delta.length = length
        }
        guard let kept = state.kept else { return delta }
        if state.deltaCount == Self.maximumDeltas { dropOldestDelta(kept, state) }
        delta.holds += 1
        delta.next = state.deltas
        state.deltas = delta
        state.deltaCount += 1
        kept.bytes += max(0, delta.length)
        trim(kept)
        return delta
    }

    private func dropOldestDelta(_ kept: GesNetworkKeptStates, _ state: GesNetworkTopicState) {
        var before = state.deltas!
        while let next = before.next, next.next != nil { before = next }
        let oldest = before.next!
        before.next = nil
        state.deltaCount -= 1
        kept.bytes -= max(0, oldest.length)
        release(oldest)
    }
}

// The free buffers of records and deltas in size classes, four per power of two from 256 bytes on, so that a returned buffer
// fits the next record of about its length and no small record keeps a large buffer.
final class GesNetworkStateBuffers {
    // Beyond it a returned buffer is freed.
    private static let maximumBytes = 4 << 20
    private static let smallest = 256

    @exclusivity(unchecked) private var classes: [ContiguousArray<UnsafeMutableRawBufferPointer>] = []
    @exclusivity(unchecked) private var bytes = 0

    deinit { clear() }

    // A buffer of at least the length, less than twice as long above the smallest size.
    func take(_ length: Int) -> UnsafeMutableRawBufferPointer {
        if length == 0 { return UnsafeMutableRawBufferPointer(start: nil, count: 0) }
        let wanted = Self.sizeClass(length)
        var index = wanted
        while index < wanted + 3 && index < classes.count {
            if let buffer = classes[index].popLast() {
                bytes -= buffer.count
                return buffer
            }
            index += 1
        }
        return .allocate(byteCount: Self.size(wanted), alignment: 8)
    }

    // Takes a buffer back. A Debug build overwrites it, so that a use after its return shows in the bytes.
    func giveBack(_ buffer: UnsafeMutableRawBufferPointer) {
        if buffer.count == 0 { return }
        if bytes + buffer.count > Self.maximumBytes {
            buffer.deallocate()
            return
        }
        #if DEBUG
            buffer.initializeMemory(as: UInt8.self, repeating: 0xDD)
        #endif
        let index = Self.sizeClass(buffer.count)
        while classes.count <= index { classes.append([]) }
        classes[index].append(buffer)
        bytes += buffer.count
    }

    func clear() {
        for free in classes { for buffer in free { buffer.deallocate() } }
        classes.removeAll()
        bytes = 0
    }

    private static func sizeClass(_ length: Int) -> Int {
        if length <= smallest { return 0 }
        let shift = Int.bitWidth - (length - 1).leadingZeroBitCount - 3
        return (shift - 6) * 4 + ((length - 1) >> shift) - 3
    }

    private static func size(_ index: Int) -> Int { index == 0 ? smallest : ((index - 1) % 4 + 5) << ((index - 1) / 4 + 6) }
}
