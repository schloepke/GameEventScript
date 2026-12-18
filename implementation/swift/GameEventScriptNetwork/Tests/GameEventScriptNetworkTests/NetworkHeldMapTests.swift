// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptNetwork

// The open-addressing map of what a connection holds by slot number: inserts, replacements and removals with backward shift
// agree with a Dictionary over seeded random operations on dense and sparse numbers.
final class NetworkHeldMapTests: XCTestCase {
    func testTheHeldMapAgreesWithADictionary() throws {
        let identity = try GesHandle(typeName: "Bot", id: .integer(0))
        let encoding = GesNetworkEncoding(try XCTUnwrap(GesHash32(bytes: [UInt8](repeating: 0, count: 32))), [])
        var generator = Seeded(seed: 7)
        for range in [64, 4096] {
            var map = GesNetworkStoreLink.HeldMap()
            var expected: [Int: GesNetworkHeld] = [:]
            for step in 0..<20_000 {
                let key = Int(generator.next() % UInt64(range))
                if generator.next() % 3 == 0 {
                    XCTAssertTrue(map.removeValue(forKey: key) === expected.removeValue(forKey: key), "remove \(key) at \(step)")
                } else {
                    let held = GesNetworkHeld(GesNetworkOwnerSlot(.init(String(key)), identity, key), encoding, .nothing)
                    map[key] = held
                    expected[key] = held
                }
                XCTAssertEqual(map.count, expected.count)
                if step % 97 == 0 {
                    for probe in 0..<range { XCTAssertTrue(map[probe] === expected[probe], "probe \(probe) at \(step)") }
                }
            }
            XCTAssertEqual(Set(map.values.map(ObjectIdentifier.init)), Set(expected.values.map(ObjectIdentifier.init)))
            map.removeAll()
            XCTAssertTrue(map.isEmpty)
            XCTAssertNil(map[0])
        }
    }

    // A seeded SplitMix64 generator, so that a failing sequence repeats.
    private struct Seeded {
        private var state: UInt64

        init(seed: UInt64) { state = seed }

        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var value = state
            value = (value ^ (value >> 30)) &* 0xBF58_476D_1CE4_E5B9
            value = (value ^ (value >> 27)) &* 0x94D0_49BB_1331_11EB
            return value ^ (value >> 31)
        }
    }
}
