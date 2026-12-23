// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

@testable import GameEventScriptNetwork

// A server end that publishes topic states to many clients over simulated transports with delay, jitter, loss, a stalled
// direction and drops, all from one seed. Every packet the server and a client write for each other enters that client's
// digest. Mirrors the C# tests (TopicSimulation).
final class TopicSimulation: GesNetworkAcceptor {
    static let world = 0
    static let sensors = 1
    static let match = 2
    static let aim = 3
    static let track = 4
    static let log = 5
    static let seed: UInt64 = 0xCBF2_9CE4_8422_2325

    static let source = """
        schema :Item as {
          id: :Number integer between 0 and 65535 key
          x: :Quantity(m) between 0m and 655.35m step 1cm delta within 1.27m
          y: :Quantity(m) between 0m and 655.35m step 1cm delta within 1.27m
          altitude: :Quantity(m) between 0m and 655.35m step 1cm delta within 1.27m
          heading: :Quantity(°) wrapping between 0° and 360° step 0.1° delta within 8°
          speed: :Number integer between 0 and 65535
          alive: :Boolean
          health: :Number integer between 0 and 1023
          target: :Number integer between 0 and 65535 optional
          sounds: :List(:Number integer between 0 and 65535) max 16
        }
        wire schema :World as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Sensors as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Match as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Aim as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Track as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Log as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        network :Game as {
          server publishes :World latest
          server publishes :Sensors latest
          server publishes :Match reliable
          client publishes :Aim latest
          client publishes :Track latest
          client publishes :Log reliable
        }
        """

    private let network: GesBoundNetwork
    private var serverOptions: GesNetworkOptions
    private var clientOptions: GesNetworkOptions
    private let clock = GesVirtualClock()
    private var accepting: [Link] = []
    private var published: Set<[UInt8]> = []
    private var random = TopicRandom(state: 7)
    private var ended: GesNetworkServerEnd!

    private(set) var clients: [Client] = []
    // The ids of the connected clients in the order they connected.
    private(set) var ids: [Int] = []
    private(set) var resumed = 0
    // The received states that nobody published.
    private(set) var foreign = 0
    // The states the server received.
    private(set) var serverStates = 0

    var end: GesNetworkServerEnd { ended }

    init(
        _ transport: GesNetworkTransport = .stream,
        encrypted: Bool = false,
        baseline: Int64? = nil,
        budget: Int64 = 0,
        packet: Int = 0,
        shares: Bool = true
    ) throws {
        network = try GesSchemaSet(parsing: Self.source).network("Game").bind()
        var options = GesNetworkOptions()
        options.transport = transport
        options.maxBaselineBytes = baseline
        options.maxPacketBytes = packet
        options.timeoutMicroseconds = 3_000_000
        options.insecureTestKeySeed = 77
        clientOptions = options
        clientOptions.clientSecurity = encrypted ? .development : .unencrypted
        serverOptions = options
        serverOptions.serverSecurity = encrypted ? .key(try GesNetworkKey(privateKey: [UInt8](repeating: 9, count: 32))) : .unencrypted
        serverOptions.resumeWindowMicroseconds = 2_000_000
        serverOptions.sendBudgetBytesPerSecond = budget
        ended = try GesNetworkServerEnd(network: network, acceptor: self, clock: clock)
        ended.sharesStates = shares
    }

    // The end holds its acceptor.
    func dispose() { ended = nil }

    func digest() -> String {
        var total = Self.seed
        for client in clients { withUnsafeBytes(of: client.digest.littleEndian) { Self.fnv(&total, $0) } }
        return String(total, radix: 16)
    }

    static func fnv(_ hash: inout UInt64, _ bytes: UnsafeRawBufferPointer) {
        for value in bytes { hash = (hash ^ UInt64(value)) &* 0x100_0000_01B3 }
    }

    @discardableResult
    func add(_ delay: Int64 = 0, _ jitter: Int64 = 0, _ lossPerMille: Int = 0, resume: Bool = true) throws -> Client {
        let client = Client(self, delay, jitter, lossPerMille)
        var options = clientOptions
        options.insecureTestKeySeed = UInt64(1000 + clients.count)
        client.end = try GesNetworkClientEnd(
            network: network,
            connector: client,
            options: options,
            clock: clock,
            reconnect: GesNetworkReconnect(firstDelayMicroseconds: 30_000, jitterPercent: 0, resume: resume)
        )
        clients.append(client)
        return client
    }

    // Publishes to every client at once, or to one.
    func publish(_ route: Int, _ record: [UInt8], _ client: Int = -1) throws {
        published.insert(record)
        if client < 0 { _ = end.publish(route: route, payload: record) } else { _ = try end.connection(client: client).publish(route: route, payload: record) }
    }

    // Publishes a state of a client's own topic.
    func publish(from client: Client, _ route: Int, _ record: [UInt8]) {
        published.insert(record)
        _ = client.end.publish(route: route, payload: record)
    }

    // Runs steps of about a millisecond.
    func run(_ steps: Int = 16) throws {
        for _ in 0..<steps {
            try clock.advance(by: 1041)
            try end.poll(handle)
            for client in clients { try client.end.poll(client.handle) }
        }
    }

    func accept(now: Int64) -> Link? { accepting.isEmpty ? nil : accepting.removeFirst() }

    func close() {}

    private func handle(_ event: GesNetworkEndEvent) throws {
        switch event.kind {
        case .connecting:
            if event.previous >= 0 && event.previous % 4 != 1 { try end.resume(client: event.client, previous: event.previous) }
        case .clientConnected: ids.append(event.client)
        case .message:
            serverStates += 1
            check(event.payload)
        case .clientResumed: resumed += 1
        case .clientDisconnected: ids.removeAll { $0 == event.client }
        default: break
        }
    }

    private func check(_ payload: UnsafeRawBufferPointer) { if !published.contains([UInt8](payload)) { foreign += 1 } }

    final class Client: GesNetworkConnector {
        unowned let simulation: TopicSimulation
        let delay: Int64
        let jitter: Int64
        let lossPerMille: Int
        var end: GesNetworkClientEnd!
        var digest = TopicSimulation.seed
        var states = 0
        // The server's packets stay in the connection while the client is stalled.
        var stalled = false
        private var link: Link!

        init(_ simulation: TopicSimulation, _ delay: Int64, _ jitter: Int64, _ lossPerMille: Int) {
            self.simulation = simulation
            self.delay = delay
            self.jitter = jitter
            self.lossPerMille = lossPerMille
        }

        var transport: GesNetworkTransport { simulation.serverOptions.transport }

        func connect(_ connection: GesNetworkConnection) throws -> any GesNetworkLink {
            let server = Link(
                self,
                try GesNetworkConnection.makeServer(network: simulation.network, now: simulation.clock.elapsedMicroseconds, options: simulation.serverOptions),
                true
            )
            link = Link(self, connection, false)
            link.peer = server
            server.peer = link
            simulation.accepting.append(server)
            return link
        }

        func drop() {
            link.end()
            link.peer!.end()
        }

        func handle(_ event: GesNetworkEndEvent) {
            if event.kind != .message { return }
            states += 1
            simulation.check(event.payload)
        }
    }

    final class Link: GesNetworkLink {
        let connection: GesNetworkConnection
        weak var peer: Link?
        private let client: Client
        private let server: Bool
        private var flights: [(due: Int64, bytes: [UInt8])] = []
        private var packet: [UInt8]
        private var last: Int64 = 0
        private var ended = false
        private var closed = false

        init(_ client: Client, _ connection: GesNetworkConnection, _ server: Bool) {
            self.client = client
            self.connection = connection
            self.server = server
            packet = [UInt8](repeating: 0, count: connection.maxPacketBytes + 3)
        }

        func end() {
            if ended { return }
            ended = true
            flights.removeAll()
            connection.transportClosed()
        }

        func receive(now: Int64) throws {
            if ended { return }
            let now = max(now, connection.now)
            while let flight = flights.first, flight.due <= now, connection.canReceive {
                flights.removeFirst()
                try flight.bytes.withUnsafeBytes { try connection.receive($0, now: now) }
            }
            try connection.advance(now)
        }

        func transmit() throws {
            if ended || closed || (server && client.stalled) { return }
            let simulation = client.simulation
            while true {
                let length = try packet.withUnsafeMutableBytes { try connection.transmit(into: $0) }
                if length <= 0 { break }
                packet.withUnsafeBytes { TopicSimulation.fnv(&client.digest, UnsafeRawBufferPointer(rebasing: $0[0..<length])) }
                if client.lossPerMille > 0 && simulation.random.below(1000) < client.lossPerMille { continue }
                var due = simulation.clock.elapsedMicroseconds + client.delay + (client.jitter > 0 ? Int64(simulation.random.below(Int(client.jitter))) : 0)
                guard let peer, !peer.ended else { continue }
                if connection.transport != .datagram { due = max(due, peer.last) }
                peer.last = due
                peer.flights.insert((due, Array(packet[0..<length])), at: peer.flights.firstIndex { $0.due > due } ?? peer.flights.count)
            }
        }

        func close() { closed = true }
    }
}

// The numbers of the simulation and its records, the same in both ports.
struct TopicRandom {
    var state: UInt64

    mutating func next() -> UInt64 {
        state &+= 0x9E37_79B9_7F4A_7C15
        var value = state
        value = (value ^ (value >> 30)) &* 0xBF58_476D_1CE4_E5B9
        value = (value ^ (value >> 27)) &* 0x94D0_49BB_1331_11EB
        return value ^ (value >> 31)
    }

    mutating func below(_ bound: Int) -> Int { Int(next() % UInt64(bound)) }
}

// Records of about a number of bytes; a percentage of their items changes from one state to the next.
final class TopicRecords {
    private var states: [[UInt8]] = []
    // The bit of the last value of the last item, and that of an item at 95 % of the record, which no spread sample sees.
    private var tail = 0
    private var hidden = 0

    init(_ bytes: Int, _ percent: Int, _ count: Int, _ seed: UInt64) throws {
        var random = TopicRandom(state: seed)
        var items: [[Int]] = []
        for _ in 0..<max(1, (bytes * 8 - 28) / 189) {
            let x = 20000 + random.below(20000)
            let y = 20000 + random.below(20000)
            let altitude = 10000 + random.below(9999)
            items.append([x, y, altitude, random.below(3600), random.below(5000), random.below(1000), random.below(60000)])
        }
        for state in 0..<count {
            for index in items.indices {
                if state == 0 || random.below(100) >= percent { continue }
                items[index][0] += random.below(41) - 20
                items[index][1] += random.below(41) - 20
                items[index][3] = (items[index][3] + random.below(21) + 3590) % 3600
                items[index][4] = random.below(5000)
                items[index][6] = random.below(60000)
            }
            states.append(try encode(items, state))
        }
    }

    // The record of a state number; the numbers run to the end and back, so that neighbours differ by one step.
    subscript(state: Int) -> [UInt8] {
        let period = max(1, 2 * (states.count - 1))
        let at = state % period
        return states[at < states.count ? at : period - at]
    }

    // A copy with a value of its own at the end, or where samples miss it: equal lengths, one difference.
    func own(_ state: Int, _ value: Int, hidden: Bool = false) -> [UInt8] {
        var record = self[state]
        for bit in 0..<16 {
            let at = (hidden ? self.hidden : tail) + bit
            let mask = UInt8(1) << UInt8(at & 7)
            if value >> bit & 1 == 1 { record[at >> 3] |= mask } else { record[at >> 3] &= ~mask }
        }
        return record
    }

    private func encode(_ items: [[Int]], _ state: Int) throws -> [UInt8] {
        var buffer = [UInt8](repeating: 0, count: items.count * 24 + 64)
        let length = try buffer.withUnsafeMutableBytes { bytes in
            var writer = GesBitWriter(into: bytes)
            try writer.write(UInt64(state), width: 16)
            try writer.write(UInt64(items.count), width: 12)
            for (index, item) in items.enumerated() {
                let values: [(Int, Int)] = [
                    (index * 7, 16), (item[0], 16), (item[1], 16), (item[2], 16), (item[3], 12), (item[4], 16), (1, 1), (item[5], 10), (1, 1), (index, 16), (4, 5),
                    (item[6], 16), (item[6] / 2, 16), (77, 16),
                ]
                for (value, width) in values { try writer.write(UInt64(value), width: width) }
                tail = writer.bitPosition
                if index == items.count * 95 / 100 { hidden = tail }
                try writer.write(88, width: 16)
            }
            return try writer.finish()
        }
        return Array(buffer[0..<length])
    }
}
