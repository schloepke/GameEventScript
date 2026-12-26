// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptRuntime
import XCTest

/// The public base computation (specs/HostRuntime.md#change-bases). Markdown Conformance (api.change-bases) owns its
/// vectors; these tests keep what its transport cannot spell, −0, and the native argument checks.
final class ChangeBaseTests: XCTestCase {
    private static let schemas =
        "schema :Motion as { speed: :Number between -1 and 1, turn: :Number between -1 and 1 }\n"
        + "handle @Mover of :Motion with id :Number integer between 0 and 255\n"

    private static func mover() throws -> GesHandleType {
        try XCTUnwrap(GesSchemaSet(sources: [GesSchemaSource(name: "motion.gess", text: schemas)]).handleTypes.first { $0.name == "Mover" })
    }

    private static func motion(_ speed: Double) -> GesValue {
        .record(typeName: "Motion", [(key: "speed", value: .float(speed)), (key: "turn", value: .float(0.5))])
    }

    func testNegativeZeroHasTheBaseOfZero() throws {
        let type = try Self.mover()
        XCTAssertEqual(try GesChangeBase(of: type, state: Self.motion(0), path: "speed"), try GesChangeBase(of: type, state: Self.motion(-0.0), path: "speed"))
        XCTAssertEqual(try GesChangeBase(of: type, state: Self.motion(0)), try GesChangeBase(of: type, state: Self.motion(-0.0)))
        XCTAssertEqual(try GesChangeBase(of: type, state: Self.motion(-0.0))?.kind, .hash)
        XCTAssertEqual(try GesChangeBase(of: type, state: Self.motion(-0.0), path: "speed")?.bytes, [UInt8](repeating: 0, count: 8))
    }

    func testArgumentsAreChecked() throws {
        let type = try Self.mover()
        XCTAssertThrowsError(try GesChangeBase(of: type, state: Self.motion(0.5), path: "speed[0]"))
        XCTAssertThrowsError(try GesChangeBase(of: type, state: Self.motion(0.5), path: ""))
        XCTAssertThrowsError(try GesChangeBase(of: type, state: .record(typeName: "Other", [(key: "speed", value: .float(0.5))])))
        XCTAssertThrowsError(try GesChangeBase(of: type, state: .record(typeName: "Motion", [(key: "speed", value: .float(0.5))])))
        XCTAssertNotNil(try GesChangeBase(of: type, state: .record(typeName: "Motion", [(key: "speed", value: .float(0.5))]), path: "speed"))
        XCTAssertEqual(try GesChangeBase(of: type, state: .nothing, path: "speed"), .absent)
    }

    /// The buffer that takes an encoding has 512 bytes for a place and 8 KB for an entry and grows sixteenfold: around each
    /// size, and for every small one, the base is that of an encoding into a buffer that fits at once.
    func testEverySizeHasTheBaseOfItsEncoding() throws {
        let set = try GesSchemaSet(sources: [
            GesSchemaSource(name: "note.gess", text: "schema :Note as { parts: :List(:Text max 4096) max 40 }\nhandle @Note of :Note with id :Number integer between 0 and 255\n")
        ])
        let type = try XCTUnwrap(set.handleTypes.first)
        let schema = try set.schema("Note").bind()
        var sizes = Set<Int>()
        for length in Array(0..<700) + Array(8152..<8212) + Array(130_982..<131_102) {
            let parts = stride(from: length, to: 0, by: -4096).map { rest in
                GesValue.text(String(repeating: String(UnicodeScalar(UInt8(97 + rest % 26))), count: min(rest, 4096)))
            }
            let state = GesValue.record(typeName: "Note", [(key: "parts", value: .list(parts))])
            let encoding = try GesSchemaValues.encode(schema, state)
            sizes.insert(encoding.count)
            let expected = try Self.base(encoding)
            XCTAssertEqual(try GesChangeBase(of: type, state: state), expected, "The entry of \(encoding.count) bytes.")
            // The only field alone has the bytes of the entry.
            XCTAssertEqual(try GesChangeBase(of: type, state: state, path: "parts"), expected, "The place of \(encoding.count) bytes.")
        }
        for size in [8, 9, 64, 65, 512, 513, 8192, 8193, 131_072, 131_073] { XCTAssertTrue(sizes.contains(size), "\(size)") }
    }

    /// The largest encoding of a schema ends the growth: a value that fills it has a base, and one that is too long has none.
    func testTheLargestValueHasABaseAndALongerOneNone() throws {
        for max in Array(500..<520) + Array(8180..<8200) {
            let set = try GesSchemaSet(sources: [
                GesSchemaSource(name: "full.gess", text: "schema :Full as { text: :Text max \(max) }\nhandle @Full of :Full with id :Number integer between 0 and 255\n")
            ])
            let type = try XCTUnwrap(set.handleTypes.first)
            let full = GesValue.record(typeName: "Full", [(key: "text", value: .text(String(repeating: "x", count: max)))])
            let expected = try Self.base(GesSchemaValues.encode(set.schema("Full").bind(), full))
            XCTAssertEqual(try GesChangeBase(of: type, state: full), expected)
            XCTAssertEqual(try GesChangeBase(of: type, state: full, path: "text"), expected)
            let longer = GesValue.record(typeName: "Full", [(key: "text", value: .text(String(repeating: "x", count: max + 1)))])
            XCTAssertNil(try GesChangeBase(of: type, state: longer))
            XCTAssertNil(try GesChangeBase(of: type, state: longer, path: "text"))
        }
    }

    /// The buffer of a place up to 512 bytes is on the stack, and that of an entry up to 8 KB is the only allocation.
    func testABaseAllocatesAtMostOneBuffer() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #elseif DEBUG
            throw XCTSkip("Unoptimized code allocates temporaries for each base.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let set = try GesSchemaSet(sources: [
                GesSchemaSource(name: "note.gess", text: "schema :Note as { text: :Text max 400, more: :Text max 20000 }\nhandle @Note of :Note with id :Number integer between 0 and 255\n")
            ])
            let type = try XCTUnwrap(set.handleTypes.first)
            let state = GesValue.record(typeName: "Note", [(key: "text", value: .text(String(repeating: "x", count: 400))), (key: "more", value: .text(String(repeating: "y", count: 6000)))])
            for (path, buffers) in [("text", 0), (nil, 1)] as [(String?, UInt64)] {
                _ = try GesChangeBase(of: type, state: state, path: path)
                XCTAssertTrue(ges_allocation_begin())
                for _ in 0..<100 { _ = try GesChangeBase(of: type, state: state, path: path) }
                let sample = ges_allocation_end()
                XCTAssertTrue(sample.valid)
                XCTAssertLessThanOrEqual(UInt64(sample.allocations), 100 * buffers)
                XCTAssertLessThanOrEqual(UInt64(sample.bytes), 100 * buffers * 8192)
            }
        #endif
    }

    private static func base(_ encoding: [UInt8]) throws -> GesChangeBase {
        if encoding.count <= GesChangeBase.maxBytes { return try GesChangeBase(bytes: encoding) }
        return GesChangeBase(hash: encoding.reduce(14_695_981_039_346_656_037) { ($0 ^ UInt64($1)) &* 1_099_511_628_211 })
    }
}
