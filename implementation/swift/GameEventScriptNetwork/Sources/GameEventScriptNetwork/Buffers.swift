// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// A FIFO of reliable or bulk messages to send. The bytes and entries are reused. Every transport keeps a message until
// the peer acknowledged it (specs/Network.md#retention). A stream or message transport sends the first message not yet
// written in fragments, then keeps it with the packet that carried its last fragment until the peer acknowledges that
// packet; a datagram transport keeps each message until all its bytes are acknowledged, sends new fragments at a cursor
// and resends lost ranges first. A bulk queue numbers its transfers when
// they are queued and keeps a cancelled transfer as a placeholder until its cancel is sent in queue order. Its fields
// check no exclusivity at run time, a measurable part of a store push: no access spans another one of the same field,
// because the bodies that receive the bytes never use the queue.
final class GesNetworkSendQueue {
    // The most messages a datagram transport has started and still holds.
    static let maximumStarted = 8192

    // The most reliable messages that wait to be sent, so that empty messages cannot grow the queue without bound.
    static let maximumReliable = 65536

    @exclusivity(unchecked) private var bytes: [UInt8] = []
    @exclusivity(unchecked) private var head = 0
    @exclusivity(unchecked) private var tail = 0
    @exclusivity(unchecked) private var routes = [Int](repeating: 0, count: 8)
    @exclusivity(unchecked) private var starts = [Int](repeating: 0, count: 8)
    @exclusivity(unchecked) private var lengths = [Int](repeating: 0, count: 8)
    @exclusivity(unchecked) private var numbers = [Int](repeating: 0, count: 8)
    @exclusivity(unchecked) private var ids = [UInt16](repeating: 0, count: 8)
    @exclusivity(unchecked) private var acknowledged = [Int](repeating: 0, count: 8)
    @exclusivity(unchecked) private var done = [Bool](repeating: false, count: 8)
    @exclusivity(unchecked) private var cancelled = [Bool](repeating: false, count: 8)
    @exclusivity(unchecked) private var codes = [String](repeating: "", count: 8)
    @exclusivity(unchecked) private var packets = [Int64](repeating: 0, count: 8)
    @exclusivity(unchecked) private var first = 0
    @exclusivity(unchecked) private(set) var count = 0
    @exclusivity(unchecked) private var firstSerial: Int64 = 0

    // On a stream or message transport: the messages, counted from the head, that are completely written and wait for
    // the acknowledgement of their last packet, and the send state of the message after them.
    @exclusivity(unchecked) var written = 0
    @exclusivity(unchecked) var started = false
    @exclusivity(unchecked) var offset = 0
    @exclusivity(unchecked) var id: UInt16 = 0

    // On a datagram transport: the message, counted from the head, whose new fragments are sent next, whether it is
    // started, its offset, and the ranges of lost fragments to resend first.
    @exclusivity(unchecked) var cursor = 0
    @exclusivity(unchecked) var cursorStarted = false
    @exclusivity(unchecked) var cursorOffset = 0
    let lost = GesNetworkRanges()

    // Whether the ids were assigned when the messages were queued.
    let preassigned: Bool

    init(preassigned: Bool = false) {
        self.preassigned = preassigned
    }

    // Bytes of the messages the queue holds: not yet completely sent, or not yet acknowledged.
    var byteCount: Int64 { Int64(tail - head) }

    // Whether a stream or message transport has a message not yet completely written.
    var hasUnwritten: Bool { count > written }

    // The serial of the first message not yet written on a stream or message transport; on a datagram transport, which
    // writes none, of the first one not yet acknowledged.
    var writtenSerial: Int64 { firstSerial + Int64(written) }

    var currentRoute: Int { routes[slot(written)] }

    var currentLength: Int { lengths[slot(written)] }

    // Whether a datagram transport has new fragments to send.
    var hasNew: Bool { cursor < count && (cursorStarted || cursor < Self.maximumStarted) }

    private func slot(_ index: Int) -> Int { (first + index) & (routes.count - 1) }

    // Calls the body with the bytes of the message being written on a stream or message transport.
    func withCurrent<Result>(_ body: (UnsafeRawBufferPointer) -> Result) -> Result {
        withEntry(written, body)
    }

    // Calls the body with the bytes of the message the index counts from the head.
    func withEntry<Result>(_ index: Int, _ body: (UnsafeRawBufferPointer) -> Result) -> Result {
        let slot = slot(index)
        let start = starts[slot]
        let length = lengths[slot]
        return bytes.withUnsafeBytes { body(UnsafeRawBufferPointer(rebasing: $0[start..<start + length])) }
    }

    func entryLength(_ index: Int) -> Int { lengths[slot(index)] }

    func route(_ index: Int) -> Int { routes[slot(index)] }

    func entryId(_ index: Int) -> UInt16 { ids[slot(index)] }

    func setEntryId(_ index: Int, _ id: UInt16) { ids[slot(index)] = id }

    func serial(_ index: Int) -> Int64 { firstSerial + Int64(index) }

    // The serial the next queued message gets.
    var nextSerial: Int64 { firstSerial + Int64(count) }

    func isCancelled(_ index: Int) -> Bool { cancelled[slot(index)] }

    func code(_ index: Int) -> String { codes[slot(index)] }

    // The acknowledged bytes of a held message on a datagram transport.
    func acknowledgedBytes(_ index: Int) -> Int { acknowledged[slot(index)] }

    // Turns a message into a cancelled placeholder; a datagram transport no longer sends or resends its fragments.
    func cancel(_ index: Int, _ code: String) {
        let slot = slot(index)
        cancelled[slot] = true
        done[slot] = true
        codes[slot] = code
    }

    // Finds the held, not cancelled transfer with the route and id.
    func findTransfer(_ route: Int, _ id: UInt16, _ index: inout Int) -> Bool {
        for candidate in 0..<count {
            let slot = slot(candidate)
            if routes[slot] == route && ids[slot] == id && !cancelled[slot] {
                index = candidate
                return true
            }
        }
        return false
    }

    // Adds a message; number is the topic state's number, or -1.
    func enqueue(_ route: Int, _ payload: UnsafeRawBufferPointer, _ number: Int = -1) {
        reserve(route, payload.count, number)
        if payload.count > 0 {
            let start = tail - payload.count
            bytes.withUnsafeMutableBytes { $0.baseAddress!.advanced(by: start).copyMemory(from: payload.baseAddress!, byteCount: payload.count) }
        }
    }

    // Calls the body with the bytes of the newest message to fill; shrink may shorten it before the next change.
    func withNewest<Result>(_ body: (UnsafeMutableRawBufferPointer) -> Result) -> Result {
        let slot = slot(count - 1)
        let start = starts[slot]
        let length = lengths[slot]
        return bytes.withUnsafeMutableBytes { body(UnsafeMutableRawBufferPointer(rebasing: $0[start..<start + length])) }
    }

    // Adds a message of the length whose bytes withNewest fills.
    func reserve(_ route: Int, _ length: Int, _ number: Int = -1, _ id: UInt16 = 0) {
        if count == routes.count { grow() }
        if bytes.count - tail < length {
            let used = tail - head
            let start = head
            if bytes.count - used >= length && head > 0 {
                // The ranges may overlap when the storage is kept.
                bytes.withUnsafeMutableBytes { $0.baseAddress!.copyMemory(from: $0.baseAddress! + start, byteCount: used) }
            } else {
                var grown = [UInt8](repeating: 0, count: max(bytes.count * 2, 256, used + length))
                if used > 0 {
                    bytes.withUnsafeBytes { source in
                        grown.withUnsafeMutableBytes { $0.baseAddress!.copyMemory(from: source.baseAddress! + start, byteCount: used) }
                    }
                }
                bytes = grown
            }
            for index in 0..<count { starts[slot(index)] -= start }
            head = 0
            tail = used
        }
        let slot = slot(count)
        routes[slot] = route
        starts[slot] = tail
        lengths[slot] = length
        numbers[slot] = number
        ids[slot] = id
        acknowledged[slot] = 0
        done[slot] = false
        cancelled[slot] = false
        codes[slot] = ""
        tail += length
        count += 1
    }

    // Shortens the newest message to the length.
    func shrink(_ length: Int) {
        let slot = slot(count - 1)
        tail -= lengths[slot] - length
        lengths[slot] = length
    }

    // Removes the newest messages down to the count; none of them may be started.
    func truncate(_ count: Int) {
        while self.count > count {
            tail = starts[slot(self.count - 1)]
            self.count -= 1
        }
    }

    private func grow() {
        let size = routes.count * 2
        var grownRoutes = [Int](repeating: 0, count: size)
        var grownStarts = [Int](repeating: 0, count: size)
        var grownLengths = [Int](repeating: 0, count: size)
        var grownNumbers = [Int](repeating: 0, count: size)
        var grownIds = [UInt16](repeating: 0, count: size)
        var grownAcknowledged = [Int](repeating: 0, count: size)
        var grownDone = [Bool](repeating: false, count: size)
        var grownCancelled = [Bool](repeating: false, count: size)
        var grownCodes = [String](repeating: "", count: size)
        var grownPackets = [Int64](repeating: 0, count: size)
        for index in 0..<count {
            let slot = slot(index)
            grownRoutes[index] = routes[slot]
            grownStarts[index] = starts[slot]
            grownLengths[index] = lengths[slot]
            grownNumbers[index] = numbers[slot]
            grownIds[index] = ids[slot]
            grownAcknowledged[index] = acknowledged[slot]
            grownDone[index] = done[slot]
            grownCancelled[index] = cancelled[slot]
            grownCodes[index] = codes[slot]
            grownPackets[index] = packets[slot]
        }
        routes = grownRoutes
        starts = grownStarts
        lengths = grownLengths
        numbers = grownNumbers
        ids = grownIds
        acknowledged = grownAcknowledged
        done = grownDone
        cancelled = grownCancelled
        codes = grownCodes
        packets = grownPackets
        first = 0
    }

    // Removes the head message of a datagram transport.
    func pop() {
        removeHead()
        if cursor > 0 { cursor -= 1 }
    }

    private func removeHead() {
        head += lengths[first]
        first = slot(1)
        count -= 1
        firstSerial += 1
        if count == 0 {
            head = 0
            tail = 0
        }
    }

    // Keeps the message being written on a stream or message transport, completely written in the packet, until the
    // peer acknowledges that packet.
    func markWritten(_ packet: Int64) {
        packets[slot(written)] = packet
        written += 1
        started = false
        offset = 0
    }

    // Removes the written messages whose last packet the peer acknowledged with the packet at the index.
    func release(_ acknowledged: Int64) {
        while written > 0 && packets[first] <= acknowledged {
            removeHead()
            written -= 1
        }
    }

    // Moves the datagram cursor past a message whose last new fragment is sent.
    func advance() {
        cursor += 1
        cursorStarted = false
        cursorOffset = 0
    }

    // Acknowledges a fragment of the message with the serial. Returns true when that completes the message, with its
    // route and topic state number.
    func acknowledge(_ serial: Int64, _ length: Int, _ route: inout Int, _ number: inout Int) -> Bool {
        route = -1
        number = -1
        let index = serial - firstSerial
        if index < 0 || index >= Int64(count) { return false }
        let slot = slot(Int(index))
        if done[slot] { return false }
        acknowledged[slot] += length
        if acknowledged[slot] != lengths[slot] { return false }
        done[slot] = true
        route = routes[slot]
        number = numbers[slot]
        return true
    }

    // Removes the acknowledged messages at the head.
    func popDone() {
        while count > 0 && done[first] { pop() }
    }

    // Queues a lost fragment of a held message to be resent.
    func lose(_ serial: Int64, _ offset: Int, _ length: Int) {
        let index = serial - firstSerial
        if index >= 0 && index < Int64(count) { lost.add(serial, offset, length) }
    }

    // Finds the held message with the serial; false when it is no longer held.
    func find(_ serial: Int64, _ index: inout Int) -> Bool {
        let relative = serial - firstSerial
        if relative < 0 || relative >= Int64(count) { return false }
        index = Int(relative)
        return true
    }

    // The serial of the first message held.
    var firstHeldSerial: Int64 { firstSerial }

    // The serial after the last message the peer can have received completely: on a stream or message transport the
    // first one not completely written, on a datagram transport the first one whose fragments were not all sent once.
    func sentSerial(datagram: Bool) -> Int64 { firstSerial + Int64(datagram ? cursor : written) }

    // A resumed session sends again from the message with the serial: the earlier ones, which the peer received, leave, and
    // every later one is sent anew from offset 0, unwritten and unacknowledged (specs/Network.md#resuming).
    func rewind(_ serial: Int64) {
        while count > 0 && firstSerial < serial { removeHead() }
        written = 0
        started = false
        offset = 0
        cursor = 0
        cursorStarted = false
        cursorOffset = 0
        lost.clear()
        for index in 0..<count {
            let slot = slot(index)
            acknowledged[slot] = 0
            done[slot] = cancelled[slot]
        }
    }

    // Drops every message; the serials continue, so a barrier below them stays open.
    func clear() {
        firstSerial += Int64(count)
        head = 0
        tail = 0
        first = 0
        count = 0
        written = 0
        started = false
        offset = 0
        cursor = 0
        cursorStarted = false
        cursorOffset = 0
        lost.clear()
    }
}

// A FIFO of byte ranges of messages to resend: the message key, the offset and the length.
final class GesNetworkRanges {
    private var messages = [Int64](repeating: 0, count: 8)
    private var offsets = [Int](repeating: 0, count: 8)
    private var lengths = [Int](repeating: 0, count: 8)
    private var first = 0
    private(set) var count = 0

    var message: Int64 { messages[first] }

    var offset: Int { offsets[first] }

    var length: Int { lengths[first] }

    func add(_ message: Int64, _ offset: Int, _ length: Int) {
        if count == messages.count {
            let size = messages.count * 2
            var grownMessages = [Int64](repeating: 0, count: size)
            var grownOffsets = [Int](repeating: 0, count: size)
            var grownLengths = [Int](repeating: 0, count: size)
            for index in 0..<count {
                let slot = (first + index) & (messages.count - 1)
                grownMessages[index] = messages[slot]
                grownOffsets[index] = offsets[slot]
                grownLengths[index] = lengths[slot]
            }
            messages = grownMessages
            offsets = grownOffsets
            lengths = grownLengths
            first = 0
        }
        let target = (first + count) & (messages.count - 1)
        messages[target] = message
        offsets[target] = offset
        lengths[target] = length
        count += 1
    }

    // Removes the first bytes of the head range, and the range once none remain; a range of length 0 is removed.
    func consume(_ length: Int) {
        offsets[first] += length
        lengths[first] -= length
        if lengths[first] > 0 { return }
        first = (first + 1) & (messages.count - 1)
        count -= 1
    }

    func clear() {
        first = 0
        count = 0
    }
}

// The message of a latest route being sent and the newer one waiting in its place. On a datagram transport the
// current message stays after it is sent once, so its lost ranges can be resent until a newer message replaces it. A send
// route's slot copies the payloads, a topic's refers to the published states.
final class GesNetworkLatestSlot {
    private let datagram: Bool
    private var current: [UInt8] = []
    private var waiting: [UInt8] = []
    private(set) var currentState: GesNetworkTopicState?
    private var waitingState: GesNetworkTopicState?

    // The states of a topic; nil for a send route.
    var share: GesNetworkStateShare?

    var currentLength = 0
    var hasCurrent = false
    var started = false
    var offset = 0
    var id: UInt16 = 0
    var waitingLength = 0
    var hasWaiting = false
    var nextId: UInt16 = 0

    // On a datagram transport: whether every fragment of the current message is sent once, and its lost ranges.
    var sent = false
    let lost = GesNetworkRanges()

    init(datagram: Bool, share: GesNetworkStateShare?) {
        self.datagram = datagram
        self.share = share
    }

    // Whether the current message has fragments to send, new or lost.
    var hasPending: Bool { (hasCurrent && !sent) || lost.count > 0 }

    // Whether the current or the waiting message is a tick member. A later message that replaces an unstarted member
    // takes its membership, so the tick names the newest state.
    var currentMember = false
    var waitingMember = false

    // Whether a message was ever completely sent: id then names the newest one.
    var hasSent = false

    // The reliable serial below which every message must be written, on a datagram transport acknowledged, before the current
    // or the waiting message starts: the store frames queued before it (specs/Network.md#store-frames).
    var barrier: Int64 = 0
    var waitingBarrier: Int64 = 0

    // On a stream or message transport: whether the current buffer still holds the last completely written message, which a
    // resumed session sends again.
    private var resendable = false

    // Calls the body with the current message's bytes; a topic's message is its current state.
    func withCurrent<Result>(_ body: (UnsafeRawBufferPointer) -> Result) -> Result {
        let length = currentLength
        return current.withUnsafeBytes { body(UnsafeRawBufferPointer(rebasing: $0[0..<length])) }
    }

    func set(_ payload: UnsafeRawBufferPointer, member: Bool = false, barrier: Int64 = 0) {
        if queue(payload.count, member, barrier) { Self.copy(payload, into: &waiting) } else { Self.copy(payload, into: &current) }
    }

    func set(_ state: GesNetworkTopicState, member: Bool = false, barrier: Int64 = 0) {
        if queue(state.length, member, barrier) { share!.put(&waitingState, state) } else { share!.put(&currentState, state) }
    }

    // Makes room for a new message: true when it waits behind the one being sent, false when it is the current one.
    private func queue(_ length: Int, _ member: Bool, _ barrier: Int64) -> Bool {
        lost.clear()
        if hasCurrent && started && !sent {
            waitingBarrier = barrier
            waitingLength = length
            waitingMember = member || (hasWaiting && waitingMember)
            hasWaiting = true
            return true
        }
        resendable = false
        currentMember = member || (hasCurrent && !started && currentMember)
        self.barrier = barrier
        currentLength = length
        hasCurrent = true
        started = false
        sent = false
        offset = 0
        return false
    }

    // Moves the waiting message into the place of the current one.
    private func takeWaiting() {
        swap(&current, &waiting)
        share?.drop(&currentState)
        swap(&currentState, &waitingState)
        currentLength = waitingLength
        barrier = waitingBarrier
        hasWaiting = false
    }

    // Ends the current message once every fragment is sent and moves the waiting one in its place. On a datagram
    // transport a message without a waiting successor stays current for resends.
    func complete() {
        started = false
        offset = 0
        hasSent = true
        if hasWaiting {
            takeWaiting()
            currentMember = waitingMember
            lost.clear()
            return
        }
        currentMember = false
        if datagram {
            started = true
            sent = true
            return
        }
        hasCurrent = false
        resendable = true
    }

    // Queues a lost fragment for resending while its message is still current and no newer one waits.
    func lose(_ id: UInt16, _ offset: Int, _ length: Int) {
        if hasCurrent && started && self.id == id && !hasWaiting { lost.add(Int64(id), offset, length) }
    }

    func clear() {
        hasCurrent = false
        hasWaiting = false
        started = false
        sent = false
        currentMember = false
        waitingMember = false
        hasSent = false
        resendable = false
        offset = 0
        lost.clear()
        share?.drop(&currentState)
        share?.drop(&waitingState)
    }

    // A resumed session (specs/Network.md#resuming): the newest state, sent or not, is sent again in full under a restarted
    // numbering, since the drop may have lost it; no state is a tick member any longer.
    func resume() {
        if hasWaiting {
            takeWaiting()
            hasCurrent = true
        } else if resendable {
            hasCurrent = true
        }
        started = false
        sent = false
        hasSent = false
        currentMember = false
        waitingMember = false
        resendable = false
        offset = 0
        nextId = 0
        id = 0
        lost.clear()
    }

    // Drops every message and restarts the numbering, as for a new session.
    func reset() {
        clear()
        nextId = 0
        id = 0
    }

    // Drops the messages not yet started; a started one is completed. Returns whether a dropped one was a tick member.
    func dropUnstarted() -> Bool {
        var member = hasWaiting && waitingMember
        hasWaiting = false
        waitingMember = false
        share?.drop(&waitingState)
        if started { return member }
        member = member || (hasCurrent && currentMember)
        if hasCurrent {
            resendable = false
            share?.drop(&currentState)
        }
        hasCurrent = false
        currentMember = false
        return member
    }

    private static func copy(_ payload: UnsafeRawBufferPointer, into target: inout [UInt8]) {
        if target.count < payload.count { target = [UInt8](repeating: 0, count: max(payload.count, target.count * 2)) }
        if payload.count > 0 {
            target.withUnsafeMutableBytes { $0.baseAddress!.copyMemory(from: payload.baseAddress!, byteCount: payload.count) }
        }
    }
}

// A message being received in fragments.
final class GesNetworkReassembly {
    private var buffer: [UInt8] = []

    var active = false
    var channel: UInt32 = 0
    var id: UInt16 = 0
    var total: UInt32 = 0
    var received = 0
    var nextId: UInt16 = 0

    // Calls the body with the received bytes.
    func withMessage<Result>(_ body: (UnsafeRawBufferPointer) -> Result) -> Result {
        let length = received
        return buffer.withUnsafeBytes { body(UnsafeRawBufferPointer(rebasing: $0[0..<length])) }
    }

    // Drops a partly received message; a new session also restarts the numbering.
    func reset(numbering: Bool) {
        active = false
        received = 0
        if numbering { nextId = 0 }
    }

    func start(_ channel: UInt32, _ id: UInt16, _ total: UInt32) {
        active = true
        self.channel = channel
        self.id = id
        self.total = total
        received = 0
    }

    func append(_ chunk: UnsafeRawBufferPointer) {
        let needed = received + chunk.count
        if buffer.count < needed {
            var grown = [UInt8](repeating: 0, count: min(Int(total), max(needed, buffer.count * 2)))
            let length = received
            buffer.withUnsafeBytes { source in
                grown.withUnsafeMutableBytes { target in
                    if length > 0 { target.baseAddress!.copyMemory(from: source.baseAddress!, byteCount: length) }
                }
            }
            buffer = grown
        }
        let start = received
        if chunk.count > 0 {
            buffer.withUnsafeMutableBytes { $0.baseAddress!.advanced(by: start).copyMemory(from: chunk.baseAddress!, byteCount: chunk.count) }
        }
        received = needed
    }
}

// A message received in fragments in any order on a datagram transport: its bytes and which of them arrived. A latest
// route also keeps the id of the message it reported last.
final class GesNetworkPartial {
    private var buffer: [UInt8] = []
    private var arrived: [UInt8] = []

    var active = false
    var channel: UInt32 = 0
    var id: UInt16 = 0
    var total: UInt32 = 0
    var received: Int64 = 0
    var reported: UInt16 = 0
    var hasReported = false

    // Whether the sender cancelled the bulk message before it was reported.
    var cancelled = false

    // Calls the body with the message's bytes.
    func withMessage<Result>(_ body: (UnsafeRawBufferPointer) -> Result) -> Result {
        let length = Int(total)
        return buffer.withUnsafeBytes { body(UnsafeRawBufferPointer(rebasing: $0[0..<length])) }
    }

    // The bytes the message's storage holds.
    var capacity: Int64 { Int64(buffer.count + arrived.count) }

    // Starts a message; its storage grows to exactly the total, which the caller counted as pending before.
    func start(_ channel: UInt32, _ id: UInt16, _ total: UInt32) {
        if buffer.count < Int(total) { buffer = [UInt8](repeating: 0, count: Int(total)) }
        let bits = Int((total + 7) / 8)
        if arrived.count < bits {
            arrived = [UInt8](repeating: 0, count: bits)
        } else if bits > 0 {
            arrived.withUnsafeMutableBytes { _ = $0.baseAddress!.initializeMemory(as: UInt8.self, repeating: 0, count: bits) }
        }
        active = true
        cancelled = false
        self.channel = channel
        self.id = id
        self.total = total
        received = 0
    }

    // Marks the message with the id cancelled and frees its storage; its fragments are ignored and it is skipped in
    // order.
    func cancel(_ channel: UInt32, _ id: UInt16) {
        freeStorage()
        active = true
        cancelled = true
        self.channel = channel
        self.id = id
        total = 0
        received = 0
    }

    func freeStorage() {
        buffer = []
        arrived = []
    }

    // Writes the bytes of a chunk that did not arrive before; bytes that did keep their first value. Runs of eight
    // bytes that share a bitmap byte are copied or skipped together.
    func write(_ offset: Int, _ chunk: UnsafeRawBufferPointer) {
        var added: Int64 = 0
        buffer.withUnsafeMutableBytes { buffer in
            arrived.withUnsafeMutableBytes { arrived in
                let end = offset + chunk.count
                var position = offset
                while position < end {
                    if position & 7 == 0 && end - position >= 8 {
                        var run = position
                        while end - run >= 8 && arrived[run >> 3] == 0 {
                            arrived[run >> 3] = 0xff
                            run += 8
                        }
                        if run != position {
                            UnsafeMutableRawBufferPointer(rebasing: buffer[position..<run]).copyMemory(
                                from: UnsafeRawBufferPointer(rebasing: chunk[position - offset..<run - offset])
                            )
                            added += Int64(run - position)
                            position = run
                            continue
                        }
                        if arrived[position >> 3] == 0xff {
                            position += 8
                            continue
                        }
                    }
                    let mask = UInt8(1) << UInt8(position & 7)
                    let bits = arrived[position >> 3]
                    if bits & mask == 0 {
                        arrived[position >> 3] = bits | mask
                        buffer[position] = chunk[position - offset]
                        added += 1
                    }
                    position += 1
                }
            }
        }
        received += added
    }
}

// The reliable or bulk messages being received on a datagram transport: the window of ids from the next to report.
final class GesNetworkOrderedReceive {
    static let window = 8192

    private var messages = [GesNetworkPartial?](repeating: nil, count: GesNetworkOrderedReceive.window)

    // Delivered messages wait here for reuse, so a warmed session receives without allocating. The storage they keep
    // stays within the retention limit: a message whose storage would exceed it is kept without.
    private var free: [GesNetworkPartial] = []
    private let retention: Int64
    // The storage the messages kept for reuse hold.
    private(set) var retained: Int64 = 0

    var nextId: UInt16 = 0

    init(retention: Int64) {
        self.retention = retention
    }

    func message(_ id: UInt16) -> GesNetworkPartial {
        let slot = Int(id) % Self.window
        if let message = messages[slot] { return message }
        let message: GesNetworkPartial
        if let reused = free.popLast() {
            retained -= reused.capacity
            message = reused
        } else {
            message = GesNetworkPartial()
        }
        messages[slot] = message
        return message
    }

    // Whether a message with the id is being received or was cancelled.
    func holds(_ id: UInt16) -> Bool { messages[Int(id) % Self.window]?.active ?? false }

    // Frees the slot of a delivered message and keeps the message for reuse.
    func release(_ message: GesNetworkPartial) {
        message.active = false
        messages[Int(message.id) % Self.window] = nil
        if retained + message.capacity > retention { message.freeStorage() }
        retained += message.capacity
        free.append(message)
    }

    // Drops the messages being received; a new session also restarts the numbering.
    func reset(numbering: Bool) {
        for slot in 0..<Self.window {
            if let message = messages[slot] { release(message) }
        }
        if numbering { nextId = 0 }
    }

    // The next message to report when it is complete or cancelled; nil otherwise.
    var ready: GesNetworkPartial? {
        guard let message = messages[Int(nextId) % Self.window], message.active, message.cancelled || message.received == Int64(message.total) else {
            return nil
        }
        return message
    }
}
