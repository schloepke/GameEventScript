// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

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
        XCTAssertEqual(try GesChangeBase(of: type, state: Self.motion(0), field: "speed"), try GesChangeBase(of: type, state: Self.motion(-0.0), field: "speed"))
        XCTAssertEqual(try GesChangeBase(of: type, state: Self.motion(0)), try GesChangeBase(of: type, state: Self.motion(-0.0)))
        XCTAssertEqual(try GesChangeBase(of: type, state: Self.motion(-0.0))?.kind, .hash)
        XCTAssertEqual(try GesChangeBase(of: type, state: Self.motion(-0.0), field: "speed")?.bytes, [UInt8](repeating: 0, count: 8))
    }

    func testArgumentsAreChecked() throws {
        let type = try Self.mover()
        XCTAssertThrowsError(try GesChangeBase(of: type, state: Self.motion(0.5), field: "speed", index: -1))
        XCTAssertThrowsError(try GesChangeBase(of: type, state: Self.motion(0.5), index: 1))
        XCTAssertThrowsError(try GesChangeBase(of: type, state: .record(typeName: "Other", [(key: "speed", value: .float(0.5))])))
        XCTAssertThrowsError(try GesChangeBase(of: type, state: .record(typeName: "Motion", [(key: "speed", value: .float(0.5))])))
        XCTAssertNotNil(try GesChangeBase(of: type, state: .record(typeName: "Motion", [(key: "speed", value: .float(0.5))]), field: "speed"))
        XCTAssertEqual(try GesChangeBase(of: type, state: .nothing, field: "speed"), .absent)
    }
}
