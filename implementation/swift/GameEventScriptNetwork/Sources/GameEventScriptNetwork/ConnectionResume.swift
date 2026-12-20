// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

private typealias Wire = GesNetworkWire

// Resuming (specs/Network.md#resuming): a server with a resume window gives its client a resume key in welcome and keeps the
// session of a client whose transport ended. A client end that reconnects presents the key with the counts of what it
// received; when the server's host resumes, both sides keep the session and send again what the other side lacks, byte for
// byte, so every reliable message and transfer arrives exactly once.
extension GesNetworkConnection {
    // The connection whose state a forwarding connection reports, or nil when the target moved to another transport.
    var resumeTarget: GesNetworkConnection? {
        if let target = forward, target.carrier === self { return target }
        return nil
    }

    // Whether the client's next hello presents its key: a reconnect attempt of a client end that resumes.
    var helloPresentsKey: Bool { isClient && resumeAttempts && resumeKey != nil && state == .suspended }

    // Server: whether a key opens this session in constant time; the valid key and the pending one are compared both.
    func matchesKey(_ key: [UInt8]) -> Bool {
        let current = Self.same(resumeKey, key)
        let pending = Self.same(pendingKey, key)
        return current || pending
    }

    private static func same(_ held: [UInt8]?, _ key: [UInt8]) -> Bool {
        guard let held, held.count == key.count else { return false }
        var difference: UInt8 = 0
        for index in 0..<held.count { difference |= held[index] ^ key[index] }
        return difference == 0
    }

    // Whether the peer's received counts lie within what this side holds: at least what it released, at most what it sent.
    // Cancelled transfers of a datagram transport leave before the peer counts them, and their cancel frames are resent.
    func acceptsCounts(_ reliable: Int64, _ transfer: Int64) -> Bool {
        let reliableLow = sendReliable.firstHeldSerial - reliableBase
        let reliableHigh = sendReliable.sentSerial(datagram: datagram) - reliableBase
        let transferLow = datagram ? 0 : sendBulk.firstHeldSerial - transferBase
        let transferHigh = (datagram ? sendBulk.nextSerial : sendBulk.sentSerial(datagram: false)) - transferBase
        return reliable >= reliableLow && reliable <= reliableHigh && transfer >= transferLow && transfer <= transferHigh
    }

    // Draws a resume key: from the system's random generator, or from the insecure test seed.
    private func drawResumeKey() -> [UInt8] {
        var key = [UInt8](repeating: 0, count: Wire.resumeKeyBytes)
        if !testKeys {
            var generator = SystemRandomNumberGenerator()
            for word in 0..<Wire.resumeKeyBytes / 8 {
                let value: UInt64 = generator.next()
                for index in 0..<8 { key[8 * word + index] = UInt8(truncatingIfNeeded: value >> UInt64(8 * index)) }
            }
            return key
        }

        let draw: UInt64
        if let source = keySource {
            draw = source.draws
            source.draws &+= 1
        } else {
            draw = keyDraws
            keyDraws &+= 1
        }
        var input: [UInt8] = [0x47, 0x45, 0x53, 0x53]
        for index in 0..<8 { input.append(UInt8(truncatingIfNeeded: testKeySeed >> UInt64(8 * index))) }
        for index in 0..<8 { input.append(UInt8(truncatingIfNeeded: draw >> UInt64(8 * index))) }
        var digest = [UInt8](repeating: 0, count: 32)
        let sha = GesSha256()
        input.withUnsafeBytes { sha.update($0) }
        digest.withUnsafeMutableBytes { sha.finish(into: $0) }
        for index in 0..<key.count { key[index] = digest[index] }
        return key
    }

    // Server: a new session with a window gives its client a key.
    func issueResumeKey() {
        if resumeWindow == 0 { return }
        let key = drawResumeKey()
        resumeKey = key
        welcomeKey = key
        welcomeResume = 1
    }

    // Writes the resume field of a welcome from the position on and returns the end.
    func writeWelcomeResume(_ packet: UnsafeMutableRawBufferPointer, _ start: Int) -> Int {
        if welcomeResume == 0 { return start }
        var position = start
        packet[position] = welcomeResume
        position += 1
        for (index, byte) in welcomeKey.enumerated() { packet[position + index] = byte }
        position += Wire.resumeKeyBytes
        if welcomeResume != 2 { return position }
        Wire.writeUInt64(packet, position, UInt64(welcomeReliable))
        Wire.writeUInt64(packet, position + 8, UInt64(welcomeTransfer))
        return position + 16
    }

    // Writes the key and the received counts a resume hello presents.
    func writeResumeBlock(_ block: UnsafeMutableRawBufferPointer) {
        for (index, byte) in resumeKey!.enumerated() { block[index] = byte }
        Wire.writeUInt64(block, Wire.resumeKeyBytes, UInt64(receivedReliableCount))
        Wire.writeUInt64(block, Wire.resumeKeyBytes + 8, UInt64(receivedTransferCount))
    }

    // Reads the key and the counts of a resume hello; false when a count is out of range.
    func readResumeBlock(_ block: UnsafeRawBufferPointer) -> Bool {
        let reliable = Wire.readUInt64(block, Wire.resumeKeyBytes)
        let transfer = Wire.readUInt64(block, Wire.resumeKeyBytes + 8)
        if reliable > UInt64(Int64.max) || transfer > UInt64(Int64.max) { return false }
        presentedKey = [UInt8](block[0..<Wire.resumeKeyBytes])
        presentedReliable = Int64(reliable)
        presentedTransfer = Int64(transfer)
        return true
    }

    // Server: takes over the transport of the connecting connection whose hello presented this session's key, as the host's
    // resume asks. The suspended session sends a welcome that resumes, with a new key and its received counts, and again
    // what the client lacks; the connecting connection forwards every call of its link to this one from now on.
    func adopt(_ shell: GesNetworkConnection, _ now: Int64) {
        if state == .connected { suspend(GesNetworkCodes.transportClosed, "", false) }
        self.now = max(self.now, max(now, shell.now))
        keys = shell.keys
        shell.keys = nil
        encrypted = shell.encrypted
        security = encrypted ? .encrypted : .none
        peerPacketLimit = shell.peerPacketLimit
        baselineLimit = shell.baselineLimit
        peerTransferLimit = shell.peerTransferLimit
        peerDeflate = shell.peerDeflate
        stream?.deallocate()
        stream = shell.stream
        shell.stream = nil
        streamLength = shell.streamLength
        frameUnits = min(frameUnits, shell.frameUnits)
        lastReceive = self.now
        lastSend = self.now
        detached = false
        carrier = shell
        shell.forward = self
        ownState = .connected
        let key = drawResumeKey()
        pendingKey = key
        resumePending = true
        welcomeKey = key
        welcomeResume = 2
        welcomeReliable = receivedReliableCount
        welcomeTransfer = receivedTransferCount
        welcomePending = true
        _ = resumeSession(shell.presentedReliable, shell.presentedTransfer)
    }

    // Server: the client's first data packet after a resuming welcome makes the resumption final: the new key replaces the
    // old one, and the connected event tells the end. Until then a replayed hello, which never authenticates a packet, takes
    // nothing over, and a transport that ends returns the session to suspended with both keys valid.
    func commitResume() {
        resumePending = false
        resumeKey = pendingKey
        pendingKey = nil
        resumeLeases(renewed: false)
        _ = addEvent(.connected, -1, UnsafeRawBufferPointer(start: nil, count: 0), .none, "", "", false)
    }

    // Ends a suspended connection without a packet, with the code the end gives: network.notResumed.
    func expire(_ code: String) {
        if state != .suspended { return }
        dropCode = code
        dropDetail = ""
        dropByPeer = false
        giveUp()
    }

    // Continues the session over a new transport from the peer's received counts: what the peer received leaves the queues,
    // the rest is sent again from offset 0 with its first ids; partly received messages are dropped and sent again by the
    // peer; latest numbering, latest topic rings and ticks start anew. False when a count is out of range, which closes the
    // connection.
    func resumeSession(_ peerReliable: Int64, _ peerTransfer: Int64) -> Bool {
        if !acceptsCounts(peerReliable, peerTransfer) { return fail(GesNetworkCodes.malformed) }
        sendReliable.rewind(reliableBase + peerReliable)
        sendBulk.rewind(transferBase + peerTransfer)
        nextReliableId = UInt16(truncatingIfNeeded: peerReliable)
        var unsent = [Int](repeating: 0, count: routeCount)
        for index in 0..<sendReliable.count {
            let route = sendReliable.route(index)
            if route < routeCount { unsent[route] += 1 }
        }

        for route in 0..<routeCount {
            guard let topic = topics[route] else { continue }
            if classes[route] == .latest {
                topic.reset()
            } else if localSends[route] {
                topic.resume(unsent: unsent[route])
            }
        }

        // A latest route sends its newest state again; a topic only to a subscribed client.
        for route in 0..<routeCount {
            guard let slot = sendLatest[route] else { continue }
            if let topic = topics[route], !topic.subscribed {
                slot.reset()
            } else {
                slot.resume()
            }
        }
        resumeTicks()
        cancels.loseAll()
        written.clear()
        bulkWritten = 0
        receiveReliable.reset(numbering: false)
        receiveReliable.nextId = UInt16(truncatingIfNeeded: receivedReliableCount)
        receiveBulk.reset(numbering: false)
        receiveBulk.nextId = UInt16(truncatingIfNeeded: receivedTransferCount)
        for case let assembly? in receiveLatest { assembly.reset(numbering: true) }
        if datagram {
            orderedReliable!.reset(numbering: false)
            orderedBulk!.reset(numbering: false)
            for case let partial? in partialLatest {
                partial.active = false
                partial.hasReported = false
            }
        }

        recountPending()
        return true
    }

    // A resumed session: no tick is in transmission or held and the numbering restarts; a closed tick that waited starts.
    private func resumeTicks() {
        tickSending = false
        tickCurrent = false
        tickFrameDue = false
        tickNumber = 0
        nextTick = 0
        tickPending = 0
        for route in 0..<routeCount {
            tickMembers[route] = false
            tickUnsent[route] = false
            held[route] = false
            reported[route] = false
        }
        hasHeldTick = false
        hasReportedTick = false
        heldTickCount = 0
        if tickWaiting { startTick() }
    }
}

// The draws of the test resume keys of a server end's connections.
final class GesNetworkResumeKeys {
    var draws: UInt64 = 0
}
