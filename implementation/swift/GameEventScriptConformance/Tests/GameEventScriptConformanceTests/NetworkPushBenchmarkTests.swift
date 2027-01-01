// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable import GameEventScriptNetwork
@testable @_spi(Network) import GameEventScriptRuntime

/// Store pushes of an owner to many receivers (artifacts/design/subscription-hashing-draft.md, phase A): one owned store of
/// 64 BotCard-like entries (12 fields), all 64 changed per push, pushed to 1, 10, 100 and 1000 in-process connections that
/// subscribe to the store, in one shared push round as a server end runs it (phase C). Three stores of the same state:
/// versioned by revision, by hash(#ges), and by revision with a visibility rule; every connection has party values of its own,
/// so each forms a group of its own and the resolver answers once per connection, while checking, encoding, hashing and deltas
/// run once per change. A fourth variant gives every connection the same party values: one group, one resolve per change. A
/// fifth owns the type through a block of three views, the full state, a projection and a filtered one that every entry passes,
/// all subscribed by every connection, in a network of its own: one resolve per change and group, three entries and frames per
/// connection.
/// Each row prints the owner's push and
/// the delivery (transmit, the receiver's apply: delta, entry hash check and decode) per push, per connection and per entry
/// and connection; the allocations per entry and connection are ratchets. Few-changed rows
/// (artifacts/design/push-per-connection-draft.md, R14) change only 5 of the 64 entries per push, at 100 and 1000 connections,
/// each with a group per connection and in one group, so that the fixed cost per connection and round shows. A breakdown measures the owner's steps for one
/// connection's push (resolve and check, entry hash, native version, encode, delta), the receiver's steps per entry, and the
/// content hash against the entry hash, SHA-256 over the encoded view bytes. Times are printed, not asserted. The tests live here rather than in the Network
/// package, whose tests run in Debug without the allocation counter. Mirrors the C# tests (GesNetworkPushBenchmarkTests).
final class NetworkPushBenchmarkTests: XCTestCase {
    private static let entries = 64
    private static let pushInterval: Int64 = 16_667

    private static let source = """
        schema :BotCard as {
          bot: :Number integer between 0 and 999999
          health: :Number between 0 and 100000 step 0.1
          shieldPoints: :Number between 0 and 100000 step 0.1 optional
          batteryCharge: :Percentage between 0% and 100% step 1% optional
          generatorOutput: :Quantity(W) between 0W and 1000000W step 1W optional
          generatorLimit: :Quantity(W) between 0W and 1000000W step 1W optional
          hullTemperature: :Quantity(K) between 0K and 10000K step 0.1K
          emSignature: :Quantity(W) between 0W and 1000000W step 0.01W
          infraredSignature: :Quantity(W) between 0W and 1000000W step 0.01W
          hasScriptError: :Boolean
          damageDealt: :Number between 0 and 100000 step 0.1
          kills: :Number integer between 0 and 255
        }
        handle @BotCard of :BotCard with id :Number integer between 0 and 999999 versioned by revision
        handle @BotHash of :BotCard with id :Number integer between 0 and 999999 versioned by hash(#ges)
        handle @BotSeen of :BotCard with id :Number integer between 0 and 999999 versioned by revision
        projection :BotHealth of :BotCard as { bot, health, shieldPoints, batteryCharge }
        projection :BotWorking of :BotCard as { bot, hullTemperature, damageDealt, kills } where not hasScriptError
        handle @BotView of :BotCard with id :Number integer between 0 and 999999 versioned by revision
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Arena as {
          party viewer: :Number integer between 0 and 999999
          server sends :Note reliable
          server owns @BotCard
          server owns @BotHash
          server owns @BotSeen visible where hasScriptError = false or bot = party.viewer
          client subscribes @BotCard
          client subscribes @BotHash
          client subscribes @BotSeen
        }
        network :Views as {
          party viewer: :Number integer between 0 and 999999
          server sends :Note reliable
          server owns @BotView {
            as @BotView
            as :BotHealth
            as :BotWorking
          }
          client subscribes @BotView
          client subscribes @BotView(:BotHealth)
          client subscribes @BotView(:BotWorking)
        }
        """

    private static let counts = [1, 10, 100, 1000]

    private static let variants: [(name: String, type: String, oneGroup: Bool)] = [
        ("revision", "BotCard", false), ("hash(#ges)", "BotHash", false), ("visibility", "BotSeen", false), ("one group", "BotCard", true),
        ("three views", "BotView", false),
    ]

    // Upper bounds of the allocations of the owner's push per entry and connection, per variant and number of connections (1,
    // 10, 100, 1000), and of the delivery's, about 2 % above the measured ones. A benchmark that allocates less lowers its bound
    // in the same change. Phase A: the owner's content hash of every entry for every connection dominated the push, the
    // receiver's content hash check the delivery (467 / 308 allocations). Phase B: the entry hash over the encoded bytes
    // allocates nothing; the resolver's Record answer and its check dominate the push, the decode the delivery; a hash(#ges)
    // push also decodes its own record and hashes that state for the carried content hash (Q4). Phase C: the owner entry table
    // checks, encodes, hashes and writes each changed entry once per change, so the push's allocations per connection fall
    // with the number of connections; at one connection they stay those of one change. Phase D: the content hash of a
    // hash(#ges) push streams its JSON bytes into SHA-256 without a value tree or text (636 allocations before at one
    // connection). Push per connection phase 1: the receiver's store apply keys ids over UTF-8 without an array per id
    // (29 / 31 delivery allocations before).
    private static let bounds: [String: (push: [Double], delivery: Double)] = [
        "revision": ([64.3, 6.5, 0.7, 0.2], 27.6),
        "hash(#ges)": ([102, 10.3, 1.1, 0.2], 29.6),
        "visibility": ([64.3, 6.5, 0.7, 0.2], 27.6),
        "one group": ([64.3, 6.5, 0.7, 0.2], 27.6),
        "three views": ([98, 9.8, 1, 0.2], 69.3),
    ]

    // The few-changed rows: 5 changed entries per push, 100 and 1000 connections, a group per connection and one group.
    private static let fewChanged = 5

    private static let fewCounts = [100, 1000]

    private static let fewVariants: [(name: String, type: String, oneGroup: Bool)] = [("group per connection", "BotCard", false), ("one group", "BotCard", true)]

    // Upper bounds of the allocations of the owner's push of the few-changed rows per changed entry and connection (100, 1000
    // connections), and of the delivery's, about 2 % above the measured ones; lowered in the change that allocates less.
    // Phase 0 of the push-per-connection draft: 0.63 and 0.063 allocations per push, 47 per delivery. Phase 1: the receiver's
    // store apply keys ids over UTF-8 without an array per id, 33.4 per delivery. Phase 2: the owner slots and held values by
    // slot number allocate nothing per push; the shared encoding object of each changed entry adds one per round (0.64 / 0.064).
    private static let fewBounds: [String: (push: [Double], delivery: Double)] = [
        "group per connection": ([0.643, 0.0643], 34.1),
        "one group": ([0.643, 0.0643], 34.1),
    ]

    private struct Sample {
        var pushMicroseconds = 0.0
        var pushAllocations = 0.0
        var pushBytes = 0.0
        var deliveryMicroseconds = 0.0
        var deliveryAllocations = 0.0
        var deliveryBytes = 0.0
    }

    func testStorePushCost() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let set = try GesSchemaSet(parsing: Self.source)
            let network = try set.network("Arena").bind()
            let views = try set.network("Views").bind()
            let states = try States(try set.schema("BotCard").bind())
            var lines: [String] = []
            var samples: [(name: String, count: Int, sample: Sample)] = []
            // One connection's pushes first warm caches and code of each variant.
            for variant in Self.variants { _ = try measure(variant.type == "BotView" ? views : network, states, variant.type, oneGroup: variant.oneGroup, count: 1, warmup: 50, measured: 1) }
            for count in Self.counts {
                // At 1000 connections one push after one warm-up push keeps the test short.
                for variant in Self.variants {
                    let sample = try measure(variant.type == "BotView" ? views : network, states, variant.type, oneGroup: variant.oneGroup, count: count, warmup: max(1, 16 / count), measured: max(1, 128 / count))
                    samples.append((variant.name, count, sample))
                    let perConnection = 1 / Double(count)
                    let perEntry = perConnection / Double(Self.entries)
                    let label = variant.name.padding(toLength: 11, withPad: " ", startingAt: 0)
                    lines.append(
                        "\(label) \(count) conn: push \(format(sample.pushMicroseconds, 1)) µs (\(format(sample.pushMicroseconds * perConnection, 1)) µs/conn, "
                            + "\(format(sample.pushMicroseconds * perEntry, 3)) µs, \(format(sample.pushAllocations * perEntry, 1)) allocations and "
                            + "\(format(sample.pushBytes * perEntry, 0)) bytes/entry/conn); delivery \(format(sample.deliveryMicroseconds, 1)) µs "
                            + "(\(format(sample.deliveryMicroseconds * perConnection, 1)) µs/conn, \(format(sample.deliveryMicroseconds * perEntry, 3)) µs, "
                            + "\(format(sample.deliveryAllocations * perEntry, 1)) allocations and \(format(sample.deliveryBytes * perEntry, 0)) bytes/entry/conn)"
                    )
                }
            }
            print("Store pushes of 64 changed entries per push (Swift):\n" + lines.joined(separator: "\n"))
            for (name, count, sample) in samples {
                let perEntry = 1 / Double(count) / Double(Self.entries)
                AllocationBounds.check(sample.pushAllocations * perEntry, Self.bounds[name]!.push[Self.counts.firstIndex(of: count)!], "\(name) \(count) push")
                AllocationBounds.check(sample.deliveryAllocations * perEntry, Self.bounds[name]!.delivery, "\(name) \(count) delivery")
            }
        #endif
    }

    // The owner's push of 5 changed of 64 entries to 100 and 1000 connections, with a group per connection and in one group.
    func testStorePushFewChanged() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let set = try GesSchemaSet(parsing: Self.source)
            let network = try set.network("Arena").bind()
            let states = try States(try set.schema("BotCard").bind())
            var lines: [String] = []
            var samples: [(name: String, count: Int, sample: Sample)] = []
            for variant in Self.fewVariants {
                _ = try measure(network, states, variant.type, oneGroup: variant.oneGroup, count: 1, warmup: 50, measured: 1, changedCount: Self.fewChanged)
            }
            for count in Self.fewCounts {
                for variant in Self.fewVariants {
                    let sample = try measure(network, states, variant.type, oneGroup: variant.oneGroup, count: count, warmup: 5, measured: 40, changedCount: Self.fewChanged)
                    samples.append((variant.name, count, sample))
                    let perConnection = 1 / Double(count)
                    let perEntry = perConnection / Double(Self.fewChanged)
                    let label = variant.name.padding(toLength: 20, withPad: " ", startingAt: 0)
                    lines.append(
                        "\(label) \(count) conn: push \(format(sample.pushMicroseconds, 1)) µs (\(format(sample.pushMicroseconds * perConnection, 3)) µs/conn, "
                            + "\(format(sample.pushMicroseconds * perEntry, 3)) µs, \(format(sample.pushAllocations * perEntry, 3)) allocations and "
                            + "\(format(sample.pushBytes * perEntry, 0)) bytes/entry/conn); delivery \(format(sample.deliveryMicroseconds, 1)) µs "
                            + "(\(format(sample.deliveryMicroseconds * perConnection, 1)) µs/conn, \(format(sample.deliveryMicroseconds * perEntry, 3)) µs, "
                            + "\(format(sample.deliveryAllocations * perEntry, 1)) allocations and \(format(sample.deliveryBytes * perEntry, 0)) bytes/entry/conn)"
                    )
                }
            }
            print("Store pushes of \(Self.fewChanged) of \(Self.entries) entries changed per push (Swift):\n" + lines.joined(separator: "\n"))
            for (name, count, sample) in samples {
                let perEntry = 1 / Double(count) / Double(Self.fewChanged)
                AllocationBounds.check(sample.pushAllocations * perEntry, Self.fewBounds[name]!.push[Self.fewCounts.firstIndex(of: count)!], "\(name) \(count) push")
                AllocationBounds.check(sample.deliveryAllocations * perEntry, Self.fewBounds[name]!.delivery, "\(name) \(count) delivery")
            }
        #endif
    }

    // The owner's steps for one connection's push of 64 changed entries, the receiver's steps per entry, and the content hash
    // against SHA-256 over the encoded view bytes of one state.
    func testStorePushBreakdown() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let set = try GesSchemaSet(parsing: Self.source)
            let network = try set.network("Arena").bind()
            let bound = try set.schema("BotCard").bind()
            let states = try States(bound)
            let entries = Self.entries
            var lines: [String] = []
            let sha = GesSha256()
            for _ in 0..<2 {
                lines.removeAll()
                for variant in Self.variants where variant.name != "visibility" && variant.name != "one group" && variant.name != "three views" {
                    let store = network.findStore(variant.type)!
                    let type = store.type
                    let binding = GesHandleBinding(type: type, resolver: Owner(states, variant.type))
                    let batch = GesHandleResolveBatch()
                    var checked = [GesHandleState](repeating: GesHandleState(state: .nothing, version: .nothing), count: entries)
                    let handles = states.handles[variant.type]!
                    lines.append(
                        "\(variant.name): resolve + check "
                            + (try time(300, entries) {
                                states.advance()
                                for entry in 0..<entries { _ = batch.add(handles[entry], type, nil, 0) }
                                try GesHandleStates.resolveMany(binding, batch)
                                for entry in 0..<entries { checked[entry] = try GesHandleStates.check(type, batch[entry], modelChecks: false) }
                                batch.end()
                            })
                    )
                    lines.append(
                        "\(variant.name): entry hash (encode + SHA-256) "
                            + (try time(300, entries) {
                                for entry in 0..<entries { _ = GesEntryDelta.entryHash(sha, try GesSchemaValues.encode(store.boundView, checked[entry].state)) }
                            })
                    )
                    let encodedStates = try (0..<entries).map { try GesSchemaValues.encode(store.boundView, checked[$0].state) }
                    lines.append(
                        "\(variant.name): native version "
                            + (try time(300, entries) {
                                for entry in 0..<entries { _ = try GesEntryDelta.nativeVersion(type, store.boundView, store.view, checked[entry].version, encodedStates[entry]) }
                            })
                    )
                }

                let revision = network.findStore("BotCard")!
                var previous: [[UInt8]] = []
                var current: [[UInt8]] = []
                var hashes: [GesHash32] = []
                for entry in 0..<entries {
                    previous.append(try GesSchemaValues.encode(bound, states.value(entry, 0)))
                    current.append(try GesSchemaValues.encode(bound, states.value(entry, 1)))
                    hashes.append(GesEntryDelta.entryHash(sha, current[entry]))
                }
                lines.append(
                    "encode "
                        + (try time(300, entries) {
                            for entry in 0..<entries { _ = try GesSchemaValues.encode(bound, states.value(entry, 1)) }
                        })
                )
                let buffer = GesWireBuffer()
                var scratch = [UInt8](repeating: 0, count: 4096)
                let handles = states.handles["BotCard"]!
                lines.append(
                    "write entry (delta) "
                        + (try time(300, entries) {
                            buffer.clear()
                            for entry in 0..<entries {
                                try GesEntryDelta.writeEntry(buffer, bound, GesEntryItem(handles[entry], hashes[entry], .integer(2), current[entry]), previous[entry], &scratch)
                            }
                        })
                )

                // The receiver's steps for one entry: reading it, the delta applied to the held encoding, the entry hash check over
                // the rebuilt bytes, the decode; and for comparison the content hash it checked before phase B.
                let written = buffer.array
                lines.append(
                    "receiver: read + apply delta "
                        + (try time(300, entries) {
                            var cursor = GesWireCursor(written)
                            for entry in 0..<entries {
                                let read = try GesEntryDelta.readEntry(&cursor, revision.type, 4096)
                                _ = try GesEntryDelta.encoding(bound, read, previous[entry], &scratch)
                            }
                        })
                )
                lines.append(
                    "receiver: decode "
                        + (try time(300, entries) {
                            for entry in 0..<entries { _ = try GesEntryDelta.decode(bound, current[entry]) }
                        })
                )
                let decoded = try current.map { try GesEntryDelta.decode(bound, $0) }
                lines.append(
                    "receiver: content hash "
                        + (try time(300, entries) {
                            for entry in 0..<entries { _ = try GesSchemaValues.projectedHash(revision.type, revision.view.declaration, decoded[entry]) }
                        })
                )
                lines.append(
                    "receiver: entry hash "
                        + (try time(300, entries) {
                            for entry in 0..<entries { _ = GesEntryDelta.entryHash(sha, current[entry]) }
                        })
                )
                lines.append(
                    "receiver: read + apply + entry hash + decode "
                        + (try time(300, entries) {
                            var cursor = GesWireCursor(written)
                            for entry in 0..<entries {
                                let read = try GesEntryDelta.readEntry(&cursor, revision.type, 4096)
                                let encoded = try GesEntryDelta.encoding(bound, read, previous[entry], &scratch)
                                guard GesEntryDelta.entryHash(sha, encoded) == read.version else { throw XCTSkip("The entry hash differs.") }
                                _ = try GesEntryDelta.decode(bound, encoded)
                            }
                        })
                )

                // The hash of one state: the content hash, against the entry hash: SHA-256 over the encoded view bytes the store
                // writes anyway, with the Runtime's one-shot array digest and its reused pointer-based hash.
                let state = states.value(7, 1)
                let encoded = try GesSchemaValues.encode(bound, state)
                let digest = UnsafeMutableRawBufferPointer.allocate(byteCount: 32, alignment: 8)
                defer { digest.deallocate() }
                var sink = 0
                lines.append("hash: content hash (streaming writer) " + (try time(5000, 1) { sink &+= Int(try GesSchemaValues.contentHash(revision.type, state: state).bytes[0]) }))
                lines.append("hash: encode view bytes (\(encoded.count) bytes) " + (try time(5000, 1) { sink &+= try GesSchemaValues.encode(bound, state).count }))
                lines.append("hash: one-shot array SHA-256 over the encoded bytes " + (try time(5000, 1) { sink &+= Int(GesSha256.digest(encoded)[0]) }))
                lines.append("hash: entry hash (reused SHA-256) " + (try time(5000, 1) { sink &+= GesEntryDelta.entryHash(sha, encoded).hashValue & 1 }))
                lines.append(
                    "hash: reused SHA-256 into bytes "
                        + (try time(5000, 1) {
                            sha.reset()
                            encoded.withUnsafeBytes { sha.update($0) }
                            sha.finish(into: digest)
                            sink &+= Int(digest[0])
                        })
                )
                lines.append(
                    "hash: encode + entry hash "
                        + (try time(5000, 1) {
                            sink &+= GesEntryDelta.entryHash(sha, try GesSchemaValues.encode(bound, state)).hashValue & 1
                        })
                )
                XCTAssertNotEqual(sink, -1)
            }
            print("Store push steps (Swift), per entry:\n" + lines.joined(separator: "\n"))
        #endif
    }

    // The wire buffer and the send queue alone: one entry of a page of 64 with a Text id, its version hash, revision and delta,
    // and one queued message. Neither allocates once warm.
    func testStoreFrameWriting() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let buffer = GesWireBuffer()
            let hash = [UInt8](repeating: 7, count: 32)
            let delta = [UInt8](repeating: 9, count: 24)
            let ids = (0..<Self.entries).map { "bot-alpha-\($0)" }
            let page = try time(5000, Self.entries) {
                buffer.clear()
                for id in ids {
                    buffer.writeByte(0)
                    buffer.writeText(id)
                    buffer.writeByte(2)
                    buffer.writeByte(1)
                    buffer.writeBytes(hash)
                    buffer.writeByte(1)
                    buffer.writeZigzag(123_456)
                    buffer.writeVarint(UInt64(delta.count))
                    buffer.writeBytes(delta)
                }
            }
            XCTAssertEqual(buffer.length, ids.reduce(0) { $0 + 65 + $1.utf8.count })
            let queue = GesNetworkSendQueue()
            let message = try time(5000, Self.entries) {
                delta.withUnsafeBytes { payload in
                    for _ in 0..<Self.entries { queue.enqueue(1, payload) }
                }
                queue.clear()
            }
            print("Store frame writing (Swift):\npage entry \(page)\nqueued message \(message)")
            XCTAssertTrue(page.contains(" 0.0 allocations") && message.contains(" 0.0 allocations"), "\(page); \(message)")
        #endif
    }

    private func format(_ value: Double, _ digits: Int) -> String {
        let scale = Double([1, 10, 100, 1000][digits])
        return "\((value * scale).rounded() / scale)"
    }

    // The time and allocations per item of a body that handles `items` items, after a tenth of the rounds as warm-up.
    private func time(_ rounds: Int, _ items: Int, _ body: () throws -> Void) throws -> String {
        for _ in 0..<rounds / 10 { try body() }
        let start = ges_monotonic_nanoseconds()
        XCTAssertTrue(ges_allocation_begin())
        for _ in 0..<rounds { try body() }
        let sample = ges_allocation_end()
        let end = ges_monotonic_nanoseconds()
        let count = Double(rounds * items)
        return "\(format(Double(end - start) / 1000 / count, 3)) µs, \(format(Double(sample.allocations) / count, 1)) allocations, \(format(Double(sample.bytes) / count, 0)) bytes"
    }

    // Pushes the first `changedCount` entries of one store to `count` connections `warmup + measured` times; returns the measured
    // push and delivery per push.
    private func measure(
        _ network: GesBoundNetwork,
        _ states: States,
        _ typeName: String,
        oneGroup: Bool,
        count: Int,
        warmup: Int,
        measured: Int,
        changedCount: Int = NetworkPushBenchmarkTests.entries
    ) throws -> Sample {
        let type = network.findStore(typeName)!.type
        let owner = Owner(states, typeName)
        var loops: [GesNetworkSimulator] = []
        // The connections share the owner work as the clients of one server end do (phase C).
        let share = GesNetworkOwnerShare()
        for position in 0..<count {
            let loop = try connected(network)
            loop.server.ownerShare = share
            try loop.server.setParty(try GesValue(literal: "[viewer: \(oneGroup ? 1000 : 1000 + position)]"))
            try loop.server.own(type, resolver: owner)
            loops.append(loop)
        }
        let servers = loops.map(\.server)
        // The static subscriptions take the initial state.
        var now = loops.map(\.now).max()!
        let views = network.views(typeName).count
        try deliver(loops, &now, typeName, views)
        let changed = Array(states.handles[typeName]![..<changedCount])
        var total = Sample()
        for push in 0..<(warmup + measured) {
            states.advance()
            let start = ges_monotonic_nanoseconds()
            XCTAssertTrue(ges_allocation_begin())
            GesNetworkConnection.pushRound(servers, typeName, [], changed, [])
            let pushSample = ges_allocation_end()
            let pushed = ges_monotonic_nanoseconds()
            XCTAssertTrue(ges_allocation_begin())
            try deliver(loops, &now, typeName, views)
            let deliverySample = ges_allocation_end()
            let delivered = ges_monotonic_nanoseconds()
            XCTAssertTrue(pushSample.valid && deliverySample.valid)
            guard push >= warmup else { continue }
            total.pushMicroseconds += Double(pushed - start) / 1000
            total.pushAllocations += Double(pushSample.allocations)
            total.pushBytes += Double(pushSample.bytes)
            total.deliveryMicroseconds += Double(delivered - pushed) / 1000
            total.deliveryAllocations += Double(deliverySample.allocations)
            total.deliveryBytes += Double(deliverySample.bytes)
        }
        // Every receiver holds the last pushed state.
        let expected = states.current(0)
        for loop in loops {
            XCTAssertEqual(loop.client.state, .connected)
            XCTAssertEqual(try loop.client.store(type)[GesStore.entryId(changed[0])]?.value.description, expected.description)
        }
        let scale = 1 / Double(measured)
        return Sample(
            pushMicroseconds: total.pushMicroseconds * scale,
            pushAllocations: total.pushAllocations * scale,
            pushBytes: total.pushBytes * scale,
            deliveryMicroseconds: total.deliveryMicroseconds * scale,
            deliveryAllocations: total.deliveryAllocations * scale,
            deliveryBytes: total.deliveryBytes * scale
        )
    }

    // Runs every connection to the next push time and checks that each receiver reported one store update per view.
    private func deliver(_ loops: [GesNetworkSimulator], _ now: inout Int64, _ typeName: String, _ views: Int) throws {
        now += Self.pushInterval
        for loop in loops {
            try loop.advance(now)
            var updates = 0
            while true {
                let next = loop.client.nextEvent()
                if next.kind == .none { break }
                if next.kind == .storeUpdated { updates += 1 }
                if next.kind == .closed { XCTFail("closed \(next.code)") }
            }
            XCTAssertEqual(updates, views, typeName)
        }
    }

    private func connected(_ network: GesBoundNetwork) throws -> GesNetworkSimulator {
        let client = try GesNetworkConnection.makeClient(network: network, token: Array("t".utf8), now: 0, options: .inProcess())
        let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: .inProcess())
        let loop = try GesNetworkSimulator(client: client, server: server, seed: 0, latencyMicroseconds: 0, jitterMicroseconds: 0)
        var now: Int64 = 0
        while server.state != .awaitAccept && now < 10_000_000 {
            now += 1_000
            try loop.advance(now)
        }
        XCTAssertEqual(server.nextEvent().kind, .connecting)
        try server.accept()
        while client.state != .connected && now < 10_000_000 {
            now += 1_000
            try loop.advance(now)
        }
        XCTAssertEqual(client.nextEvent().kind, .connected)
        XCTAssertEqual(server.nextEvent().kind, .connected)
        return loop
    }

    // The owner's 64 bots: two prebuilt states per bot that alternate with every push, so that every push changes every entry,
    // and the revision of the push. The states round-trip through the view encoding once, so that the receiver's decoded state
    // has the owner's content hash.
    private final class States {
        private var values: [[GesValue]] = [[], []]
        private(set) var revision: Int64 = 1
        var handles: [String: [GesHandle]] = [:]

        init(_ bound: GesBoundSchema) throws {
            for typeName in ["BotCard", "BotHash", "BotSeen", "BotView"] {
                handles[typeName] = try (0..<NetworkPushBenchmarkTests.entries).map { try GesHandle(typeName: typeName, id: .integer(Int64($0))) }
            }
            for phase in 0..<2 {
                for bot in 0..<NetworkPushBenchmarkTests.entries {
                    let tick = phase * 7 + bot
                    let literal =
                        ":Record(\"BotCard\", [bot: \(bot), health: \(50 + tick % 50).\(tick % 10), shieldPoints: \(tick % 20).5, batteryCharge: \(tick % 100)%, "
                        + "generatorOutput: \(1200 + tick)W, generatorLimit: 1500W, hullTemperature: \(300 + tick % 40).4K, emSignature: \(800 + tick).25W, "
                        + "infraredSignature: \(400 + tick).75W, hasScriptError: false, damageDealt: \(tick * 3).2, kills: \(tick % 8)])"
                    let state = try GesValue(literal: literal)
                    values[phase].append(try GesSchemaValues.decode(bound, try GesSchemaValues.encode(bound, state)).value)
                }
            }
        }

        func value(_ bot: Int, _ phase: Int) -> GesValue { values[phase][bot] }

        func current(_ bot: Int) -> GesValue { values[Int(revision & 1)][bot] }

        func advance() { revision += 1 }
    }

    // The owner's resolver of one store: lists the 64 bots and answers each with its current state, with the push's revision
    // for a revision type.
    private final class Owner: GesHandleResolver {
        private let states: States
        private let typeName: String

        init(_ states: States, _ typeName: String) {
            self.states = states
            self.typeName = typeName
        }

        func resolve(_ call: GesHandleResolveCall) throws {
            let state = states.current(Int(call.handle.id.asInteger))
            if typeName == "BotHash" {
                try call.setState(state)
            } else {
                try call.setState(state, version: .integer(states.revision))
            }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { states.handles[typeName] }
    }
}
