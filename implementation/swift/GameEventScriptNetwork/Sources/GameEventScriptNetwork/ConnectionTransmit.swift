// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

private typealias Wire = GesNetworkWire

extension GesNetworkConnection {
    /// Writes the next packet to transmit into the buffer: on a stream transport with its length prefix. Call it
    /// until it returns 0.
    /// - Parameter buffer: The target, at least 1200 bytes.
    /// - Returns: The number of bytes written; 0 when nothing is due.
    /// - Throws: `GesApiError.invalidArgument` when the buffer holds fewer than 1200 bytes.
    public func transmit(into buffer: UnsafeMutableRawBufferPointer) throws -> Int {
        if buffer.count < Wire.minimumPacketBytes { throw GesApiError.invalidArgument("The buffer holds at least 1200 bytes.") }
        if forward != nil { return try resumeTarget?.transmit(into: buffer) ?? 0 }
        // A stream packet is written behind room for the longest prefix of a 65535-byte packet and then moved.
        let prefix = transport == .stream ? 3 : 0
        let packet = UnsafeMutableRawBufferPointer(rebasing: buffer[prefix...])
        let length: Int
        if closePending {
            length = sealing ? writeSealedClose(packet) : writeClose(packet)
            closePending = false
        } else if state == .closed || detached {
            return 0
        } else if isClient && !helloSent {
            let hello = writeHello(packet)
            if hello < 0 {
                // The server key gives a shared secret of zeros: no hello can be sealed with it.
                closeLocal(GesNetworkCodes.authenticationFailed, "", true)
                length = writeClose(packet)
                closePending = false
            } else {
                length = hello
                helloSent = true
                if datagram { noteHelloSent() }
            }
        } else if retryPending {
            length = writeRetry(packet)
            retryPending = false
        } else if welcomePending {
            length = writeWelcome(packet)
            welcomePending = false
        } else if state == .connected {
            serveDeferred()
            if state != .connected { return 0 }
            let limit = Int(min(sendPacketLimit, Int64(packet.count)))
            length = encrypted ? writeSealedData(packet, limit) : datagram ? writeDatagramData(packet, limit) : writeData(packet, limit)
            if length == 0 { return 0 }
        } else {
            return 0
        }

        lastSend = now
        if prefix == 0 { return length }
        let size = Wire.varintSize(UInt32(length))
        (buffer.baseAddress! + size).copyMemory(from: buffer.baseAddress! + prefix, byteCount: length)
        _ = Wire.writeVarint(buffer, 0, UInt32(length))
        return size + length
    }

    /// Writes the next packet to transmit into the buffer: on a stream transport with its length prefix. Call it
    /// until it returns 0.
    /// - Parameter buffer: The target, at least 1200 bytes.
    /// - Returns: The number of bytes written; 0 when nothing is due.
    /// - Throws: `GesApiError.invalidArgument` when the buffer holds fewer than 1200 bytes.
    public func transmit(into buffer: inout [UInt8]) throws -> Int {
        try buffer.withUnsafeMutableBytes { try transmit(into: $0) }
    }

    private func writeHello(_ packet: UnsafeMutableRawBufferPointer) -> Int {
        packet[0] = Wire.hello
        Wire.writeUInt32(packet, 1, Wire.magic)
        var position = Wire.writeVarint(packet, 5, Wire.version)
        Wire.writeUInt64(packet, position, network.hash)
        position = Wire.writeVarint(packet, position + 8, UInt32(routeCount))
        for index in 0..<routeCount {
            Wire.writeUInt64(packet, position, network.roots[index].bindingHash)
            position += 8
        }
        position = Wire.writeVarint(packet, position, UInt32(maxPacketBytes))
        position = Wire.writeVarint(packet, position, UInt32(maxBaseline))
        position = writeTransferLimits(packet, position)
        position = Wire.writeVarint(packet, position, UInt32(cookie.count))
        for byte in cookie {
            packet[position] = byte
            position += 1
        }
        position = writeHelloSecurity(packet, position)
        if position < 0 || !datagram || position >= Wire.minimumPacketBytes { return position }
        (packet.baseAddress! + position).initializeMemory(as: UInt8.self, repeating: 0, count: Wire.minimumPacketBytes - position)
        return Wire.minimumPacketBytes
    }

    private func writeWelcome(_ packet: UnsafeMutableRawBufferPointer) -> Int {
        if encrypted { return writeSealedWelcome(packet) }
        packet[0] = Wire.welcome
        return writeWelcomeFields(packet, 1)
    }

    // Writes the welcome fields from the position on and returns the end.
    func writeWelcomeFields(_ packet: UnsafeMutableRawBufferPointer, _ start: Int) -> Int {
        var position = Wire.writeVarint(packet, start, Wire.version)
        position = Wire.writeVarint(packet, position, UInt32(maxPacketBytes))
        position = Wire.writeVarint(packet, position, UInt32(maxBaseline))
        return writeWelcomeResume(packet, writeTransferLimits(packet, position))
    }

    // Writes the transfer limit and the mask of the compressions this side accepts.
    private func writeTransferLimits(_ packet: UnsafeMutableRawBufferPointer, _ position: Int) -> Int {
        let position = Wire.writeVarint(packet, position, UInt32(maxTransfer))
        return Wire.writeVarint(packet, position, deflate ? Wire.compressionMaskDeflate : 0)
    }

    func writeClose(_ packet: UnsafeMutableRawBufferPointer) -> Int {
        packet[0] = Wire.close
        var position = Wire.writeVarint(packet, 1, UInt32(closeCode.utf8.count))
        for character in closeCode.utf8 {
            packet[position] = character
            position += 1
        }
        position = Wire.writeVarint(packet, position, UInt32(closeDetail.count))
        for byte in closeDetail {
            packet[position] = byte
            position += 1
        }
        return position
    }

    // Writes a data packet when frames, an acknowledgement or the keepalive are due; 0 otherwise.
    func writeData(_ packet: UnsafeMutableRawBufferPointer, _ limit: Int) -> Int {
        let frames = hasPendingFrames() && (budget == 0 || budgetUnits >= 0)
        let keepaliveDue = keepalive != 0 && now - lastSend >= keepalive
        if !frames && !(ackDue && now >= ackDeadline) && !keepaliveDue { return 0 }
        packet[0] = Wire.data
        packet[1] = 0
        Wire.writeUInt16(packet, 2, UInt16(truncatingIfNeeded: sentCount))
        var position = 4
        if receivedCount > 0 {
            packet[1] = 1
            Wire.writeUInt16(packet, position, UInt16(truncatingIfNeeded: receivedCount - 1))
            let earlier = Int(min(32, receivedCount - 1))
            Wire.writeUInt32(packet, position + 2, earlier == 32 ? UInt32.max : (UInt32(1) << UInt32(earlier)) - 1)
            position += 6
        }

        let start = position
        if frames {
            position = writeCancels(packet, position, limit)
            position = writeQueue(sendReliable, &nextReliableId, packet, position, limit)
            for route in 0..<routeCount {
                if let slot = sendLatest[route] { position = writeLatest(route, slot, packet, position, limit) }
            }
            position = writeTickFrame(packet, position, limit)
            position = writeQueue(sendBulk, &nextBulkId, packet, position, limit)
        }

        // Frames and keepalives ask for acknowledgement; a packet that only acknowledges does not.
        let asks = position > start || keepaliveDue
        if asks { packet[1] |= 2 }
        sendTimes[Int(sentCount % Int64(Self.sendTimeWindow))] = now
        sendAsks[Int(sentCount % Int64(Self.sendTimeWindow))] = asks
        bulkMarks[Int(sentCount % Int64(Self.sendTimeWindow))] = bulkWritten
        sentCount += 1
        ackDue = false
        // A sealed packet also spends its type byte and tag.
        if position > start && budget > 0 { budgetUnits -= Int64(position + (encrypted ? Self.sealedOverhead : 0)) * Self.microsecondsPerSecond }
        return position
    }

    // Writes fragments of reliable or bulk messages until the packet is full or every message is written. A written
    // message stays in the queue until the peer acknowledges this packet (specs/Network.md#retention).
    private func writeQueue(_ queue: GesNetworkSendQueue, _ nextId: inout UInt16, _ packet: UnsafeMutableRawBufferPointer, _ position: Int, _ limit: Int) -> Int {
        var position = position
        while queue.hasUnwritten {
            let index = queue.written
            if queue.preassigned && queue.isCancelled(index) {
                // A cancelled transfer tells the peer in queue order and waits for the acknowledgement; one the peer
                // refused needs no cancel and leaves once the messages before it have left.
                let code = queue.code(index)
                if code.isEmpty {
                    queue.markWritten(-1)
                    queue.release(ackedIndex)
                    continue
                }
                if limit - position < Self.cancelFrameSize(queue.currentRoute, code) { break }
                position = Self.writeCancelFrame(packet, position, queue.currentRoute, queue.entryId(index), code)
                queue.markWritten(sentCount)
                continue
            }

            let id = queue.preassigned ? queue.entryId(index) : queue.started ? queue.id : nextId
            let offset = queue.offset
            let route = queue.currentRoute
            var chunk = 0
            let next = queue.withCurrent { Self.writeFrame(packet, position, limit, UInt32(route) + 1, id, offset, $0, &chunk) }
            if next < 0 { break }
            position = next
            if !queue.started {
                queue.started = true
                if queue.preassigned {
                    queue.id = id
                    noteTransferStarted(route, id, queue.currentLength)
                } else {
                    queue.id = nextId
                    nextId &+= 1
                }
            }
            if queue.preassigned { bulkWritten += Int64(chunk) }
            queue.offset += chunk
            if queue.offset < queue.currentLength { break }
            topics[route]?.markSent(sentCount)
            queue.markWritten(sentCount)
        }
        return position
    }

    // Writes fragments of a latest route's current message and of the newer one that then takes its place. A topic
    // state is encoded when its first fragment is written, unless not even its first byte fits, and numbered only when that
    // fragment fits.
    private func writeLatest(_ route: Int, _ slot: GesNetworkLatestSlot, _ packet: UnsafeMutableRawBufferPointer, _ position: Int, _ limit: Int) -> Int {
        let topic = topics[route]
        var position = position
        while slot.hasCurrent && !barred(slot) {
            let id = slot.started ? slot.id : slot.nextId
            let offset = slot.offset
            var chunk = 0
            let next: Int
            let length: Int
            if let topic {
                if !slot.started && !encodeState(topic, slot, route, limit - position) { break }
                length = topic.message.length
                next = Self.writeFrame(packet, position, limit, UInt32(route) + 1, id, offset, length, topic.message, &chunk)
            } else {
                length = slot.currentLength
                next = slot.withCurrent { Self.writeFrame(packet, position, limit, UInt32(route) + 1, id, offset, $0, &chunk) }
            }
            if next < 0 { break }
            position = next
            if !slot.started { startLatest(topic, slot) }
            slot.offset += chunk
            if slot.offset < length { break }
            if let topic {
                topic.markSent(sentCount)
                topic.share!.release(&topic.message)
            }
            if slot.currentMember { completeMember(route, slot.id) }
            slot.complete()
        }
        return position
    }

    // Makes the message of a topic's unstarted current state; false, without encoding, when no byte of it fits the room.
    func encodeState(_ topic: GesNetworkTopic, _ slot: GesNetworkLatestSlot, _ route: Int, _ room: Int) -> Bool {
        // The channel, the number, one byte each for the offset, total and length, and the first byte.
        if room < Wire.varintSize(UInt32(route) + 1) + 6 { return false }
        topic.share!.release(&topic.message)
        topic.message = topic.encode(slot.currentState!, acknowledged, slot.nextId, slot.currentMember ? Wire.tickMember : 0)
        return true
    }

    // Numbers a latest message whose first fragment is written; a topic's state enters its ring.
    func startLatest(_ topic: GesNetworkTopic?, _ slot: GesNetworkLatestSlot) {
        slot.started = true
        slot.id = slot.nextId
        slot.nextId &+= 1
        topic?.add(slot.currentState!, baselineLimit, slot.id)
    }

    // Writes the largest fragment of a message at its offset that fits; -1 when none fits.
    private static func writeFrame(
        _ packet: UnsafeMutableRawBufferPointer,
        _ position: Int,
        _ limit: Int,
        _ channel: UInt32,
        _ id: UInt16,
        _ offset: Int,
        _ message: UnsafeRawBufferPointer,
        _ chunk: inout Int
    ) -> Int {
        writeFrame(packet, position, limit, channel, id, offset, message.count, message, &chunk)
    }

    // Writes the largest fragment of the message's bytes from the offset before the end that fits; -1 when none fits.
    static func writeFrame(
        _ packet: UnsafeMutableRawBufferPointer,
        _ position: Int,
        _ limit: Int,
        _ channel: UInt32,
        _ id: UInt16,
        _ offset: Int,
        _ end: Int,
        _ message: UnsafeRawBufferPointer,
        _ chunk: inout Int
    ) -> Int {
        let position = writeFrameHead(packet, position, limit, channel, id, offset, end, message.count, &chunk)
        if position < 0 { return -1 }
        if chunk > 0 { (packet.baseAddress! + position).copyMemory(from: message.baseAddress! + offset, byteCount: chunk) }
        return position + chunk
    }

    // Writes the largest fragment of a topic message, its mode byte and the body behind it; -1 when none fits.
    static func writeFrame(
        _ packet: UnsafeMutableRawBufferPointer,
        _ position: Int,
        _ limit: Int,
        _ channel: UInt32,
        _ id: UInt16,
        _ offset: Int,
        _ end: Int,
        _ message: GesNetworkStateMessage,
        _ chunk: inout Int
    ) -> Int {
        let position = writeFrameHead(packet, position, limit, channel, id, offset, end, message.length, &chunk)
        if position < 0 { return -1 }
        if chunk == 0 { return position }
        let target = packet.baseAddress! + position
        let body = message.body
        if offset > 0 {
            target.copyMemory(from: body.baseAddress! + offset - 1, byteCount: chunk)
            return position + chunk
        }
        packet[position] = message.mode
        if chunk > 1 { (target + 1).copyMemory(from: body.baseAddress!, byteCount: chunk - 1) }
        return position + chunk
    }

    // Writes the head of the largest fragment that fits, whose bytes the caller writes behind it; -1 when none fits.
    private static func writeFrameHead(
        _ packet: UnsafeMutableRawBufferPointer,
        _ position: Int,
        _ limit: Int,
        _ channel: UInt32,
        _ id: UInt16,
        _ offset: Int,
        _ end: Int,
        _ total: Int,
        _ chunk: inout Int
    ) -> Int {
        chunk = 0
        let space = limit - position - Wire.varintSize(channel) - 2 - Wire.varintSize(UInt32(offset)) - Wire.varintSize(UInt32(total))
        if space < 1 { return -1 }
        let remaining = end - offset
        var length = min(remaining, space - 1)
        while Wire.varintSize(UInt32(length)) + length > space { length -= 1 }
        if length == 0 && remaining > 0 { return -1 }
        var position = Wire.writeVarint(packet, position, channel)
        Wire.writeUInt16(packet, position, id)
        position = Wire.writeVarint(packet, position + 2, UInt32(offset))
        position = Wire.writeVarint(packet, position, UInt32(total))
        chunk = length
        return Wire.writeVarint(packet, position, UInt32(length))
    }
}
