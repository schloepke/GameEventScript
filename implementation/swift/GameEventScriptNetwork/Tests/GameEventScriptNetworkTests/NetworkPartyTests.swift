// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptNetwork
import GameEventScriptRuntime
import XCTest

// Party values and visibility rules at the owner (specs/Network.md#party-values, #visibility-rules): the connection's
// values, their lifetime, the usage error from inside a resolver and the server end. The observable session behavior is
// covered by the network.stores and network.subscriptions conformance suites.
final class NetworkPartyTests: XCTestCase {
    private static let source = """
        schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }
        schema :Profile as { name: :Text max 16, level: :Number integer between 0 and 9, card: :ProfileCard, rank: :Number computed by level * 2 }
        handle @Profile of :Profile with id :Text max 32
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Account as {
          party viewer: @Profile
          party level: :Number integer between 0 and 99
          server sends :Note reliable
          server owns @Profile visible where card.isPublic or self = party.viewer or rank > 16
        }
        """

    private func network() throws -> GesBoundNetwork { try GesSchemaSet(parsing: Self.source).network("Account").bind() }

    private static func state(_ name: String, _ isPublic: Bool) -> GesValue {
        .record(
            typeName: "Profile",
            [
                ("name", .text(name)), ("level", .integer(Int64(name.count - 1))),
                ("card", .record(typeName: "ProfileCard", [("isPublic", .boolean(isPublic)), ("team", try! .tag("red"))])),
            ]
        )
    }

    private static func profile(_ id: String) -> GesHandle { try! GesHandle(typeName: "Profile", id: .text(id)) }

    private static func viewer(_ id: String) -> GesValue { .map([(key: "viewer", value: GesValue.handle(profile(id)))]) }

    // A resolver that runs an action inside its call and answers every handle with a private profile.
    private final class Calling: GesHandleResolver {
        let action: () -> Void

        init(_ action: @escaping () -> Void) { self.action = action }

        func resolve(_ call: GesHandleResolveCall) throws {
            action()
            try call.setState(NetworkPartyTests.state(call.handle.id.textValue!, false))
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { nil }
    }

    // A resolver that runs an action inside its listing call and lists one profile.
    private final class Listing: GesHandleResolver {
        let action: () -> Void

        init(_ action: @escaping () -> Void) { self.action = action }

        func resolve(_ call: GesHandleResolveCall) throws {
            try call.setState(NetworkPartyTests.state(call.handle.id.textValue!, true))
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? {
            action()
            return [NetworkPartyTests.profile("ann")]
        }
    }

    func testPartyValuesAreCheckedKeptWithoutVersionAndForgottenOnClose() throws {
        let connection = try GesNetworkConnection.makeServer(network: network(), now: 0, options: .plain)
        XCTAssertEqual(connection.party.asMap?.length, 0)
        let versioned = try GesHandle(typeName: "Profile", id: .text("ann"), version: .integer(4))
        try connection.setParty(.map([(key: "viewer", value: GesValue.handle(versioned)), (key: "level", value: GesValue.integer(3))]))
        XCTAssertEqual(connection.party.asMap?.length, 2)
        XCTAssertEqual(connection.party.asMap?.get("viewer")?.handleValue?.hasVersion, false, "A handle is kept as its identity.")
        XCTAssertThrowsError(try connection.setParty(.map([(key: "level", value: GesValue.integer(100))])))
        XCTAssertThrowsError(try connection.setParty(.text("viewer")))
        XCTAssertEqual(connection.party.asMap?.length, 2, "A rejected call changes nothing.")
        try connection.setParty(.map([(key: "level", value: GesValue.nothing)]))
        XCTAssertEqual(connection.party.asMap?.length, 0, "A nothing value leaves the value absent.")
        try connection.setParty(Self.viewer("ann"))
        connection.close("bye")
        XCTAssertEqual(connection.party.asMap?.length, 0, "A closed connection forgets its values.")
        try connection.setParty(Self.viewer("bob"))
        XCTAssertEqual(connection.party.asMap?.length, 0, "After close the call has no effect.")
    }

    func testSetPartyFromInsideAResolverIsAUsageError() throws {
        let network = try network()
        let pair = try GesNetworkPair.synchronous(network: network, token: Array("t".utf8))
        defer { pair.release() }
        let server = try pair.server.connection(client: 0)
        var failure: (any Error)?
        try server.own(
            network.stores[0].type,
            resolver: Calling {
                do {
                    try server.setParty(Self.viewer("ann"))
                } catch {
                    failure = error
                }
            }
        )
        _ = try pair.client.connection.resolve([Self.profile("ann")])
        for _ in 0..<4 { try pair.advance(by: 1000) }
        guard case .invalidOperation = failure as? GesApiError else { return XCTFail("Expected invalidOperation, got \(String(describing: failure)).") }
        XCTAssertEqual(server.party.asMap?.length, 0)
    }

    func testSetPartyFromInsideAListingIsAUsageError() throws {
        let network = try network()
        let pair = try GesNetworkPair.synchronous(network: network, token: Array("t".utf8))
        defer { pair.release() }
        let server = try pair.server.connection(client: 0)
        var failure: (any Error)?
        try server.own(
            network.stores[0].type,
            resolver: Listing {
                do {
                    try server.setParty(Self.viewer("ann"))
                } catch {
                    failure = error
                }
            }
        )
        XCTAssertEqual(try pair.client.connection.fetch(network.stores[0].type, module: ""), .queued)
        for _ in 0..<4 { try pair.advance(by: 1000) }
        guard case .invalidOperation = failure as? GesApiError else { return XCTFail("Expected invalidOperation, got \(String(describing: failure)).") }
        XCTAssertEqual(server.party.asMap?.length, 0)
    }

    func testServerEndSetsThePartyOfOneClient() throws {
        let pair = try GesNetworkPair.synchronous(network: network(), token: Array("t".utf8))
        defer { pair.release() }
        try pair.server.setParty(Self.viewer("ann"), client: 0)
        XCTAssertEqual(try pair.server.connection(client: 0).party.asMap?.length, 1)
        try pair.server.setParty(.nothing, client: 0)
        XCTAssertEqual(try pair.server.connection(client: 0).party.asMap?.length, 0)
        XCTAssertThrowsError(try pair.server.setParty(.nothing, client: 5))
    }

    func testResolverReadsThePartyValuesOfTheCall() throws {
        let store = try network().stores[0]
        var call = GesHandleResolveCall(handle: Self.profile("ann"), handleType: store.type, partyValues: Self.viewer("ann"))
        XCTAssertEqual(call.partyValues.asMap?.length, 1)
        call = GesHandleResolveCall(handle: Self.profile("ann"), handleType: store.type)
        XCTAssertEqual(call.partyValues.asMap?.length, 0, "Without party values the call passes an empty Map.")
        XCTAssertTrue(try GesSchemaValues.isVisible(store, state: Self.state("bob", true), handle: Self.profile("bob")))
        XCTAssertFalse(try GesSchemaValues.isVisible(store, state: Self.state("ann", false), handle: Self.profile("ann")))
        XCTAssertTrue(try GesSchemaValues.isVisible(store, state: Self.state("ann", false), handle: Self.profile("ann"), partyValues: Self.viewer("ann")))
        XCTAssertTrue(try GesSchemaValues.isVisible(store, state: Self.state("abcdefghij", false), handle: Self.profile("x")), "The rule reads a computed field: level 9 gives rank 18.")
        XCTAssertThrowsError(try GesSchemaValues.isVisible(store, state: Self.state("ann", false), handle: Self.profile("ann"), partyValues: .map([(key: "guest", value: GesValue.boolean(true))])))
    }
}
