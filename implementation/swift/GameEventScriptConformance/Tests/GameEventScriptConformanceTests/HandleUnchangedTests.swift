// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// A native caller passes the version it holds and reads whether the resolver answered unchanged
/// (specs/HostRuntime.md#unchanged-answers). Markdown Conformance covers the host's reads; these tests keep the native call.
final class HandleUnchangedTests: XCTestCase {
    private static let schemas =
        "schema :DroneState as { altitude: :Number integer between 0 and 1000 }\n"
        + "handle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\n"
        + "handle @Plain of :DroneState with id :Number integer between 0 and 255\n"

    private static func type(_ name: String) throws -> GesHandleType {
        try XCTUnwrap(GesSchemaSet(sources: [GesSchemaSource(name: "drones.gess", text: schemas)]).handleTypes.first { $0.name == name })
    }

    func testAResolverAnswersUnchangedForTheHeldVersion() throws {
        let resolver = Revisions(revision: 4)
        let drone = try GesHandle(typeName: "Drone", id: .integer(7))
        let held = GesHandleResolveCall(handle: drone, handleType: try Self.type("Drone"), heldVersion: .integer(4))
        XCTAssertEqual(held.heldVersion, .integer(4))
        try resolver.resolve(held)
        XCTAssertTrue(held.isUnchanged)

        let stale = GesHandleResolveCall(handle: drone, handleType: try Self.type("Drone"), heldVersion: .integer(3))
        try resolver.resolve(stale)
        XCTAssertFalse(stale.isUnchanged)

        let first = GesHandleResolveCall(handle: drone, handleType: try Self.type("Drone"))
        XCTAssertTrue(first.heldVersion.isNothing)
        try resolver.resolve(first)
        XCTAssertFalse(first.isUnchanged)
    }

    func testATypeWithoutVersionsHoldsNoVersion() throws {
        let call = GesHandleResolveCall(handle: try GesHandle(typeName: "Plain", id: .integer(7)), handleType: try Self.type("Plain"), heldVersion: .integer(4))
        XCTAssertTrue(call.heldVersion.isNothing)
    }

    func testATypeWithoutVersionsRejectsAVersionAtTheCall() throws {
        let call = GesHandleResolveCall(handle: try GesHandle(typeName: "Plain", id: .integer(7)), handleType: try Self.type("Plain"))
        let state = GesValue.record(typeName: "DroneState", [("altitude", .integer(120))])
        XCTAssertThrowsError(try call.setState(state, version: .integer(4))) { error in
            guard case GesApiError.invalidArgument(let message) = error else { return XCTFail("\(error)") }
            XCTAssertEqual(message, "@Plain has no version.")
        }
        XCTAssertThrowsError(try call.setDocument(":Schema(:DroneState)\naltitude: 120\n", version: .integer(4)))
        try call.setState(state, version: .nothing)
        XCTAssertFalse(call.isUnchanged)
    }

    /// Answers unchanged while the held version is the current revision, else the state with that revision.
    private final class Revisions: GesHandleResolver {
        let revision: Int64

        init(revision: Int64) { self.revision = revision }

        func resolve(_ call: GesHandleResolveCall) throws {
            if call.heldVersion == .integer(revision) {
                try call.setUnchanged()
            } else {
                try call.setState(.record(typeName: "DroneState", [("altitude", .integer(120))]), version: .integer(revision))
            }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { nil }
    }
}
