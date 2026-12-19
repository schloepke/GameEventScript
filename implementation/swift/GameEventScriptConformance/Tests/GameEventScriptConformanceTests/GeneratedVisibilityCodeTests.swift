// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/visibility.gess: the party values of a network and the generated
/// rule functions, which agree with the runtime's `GesSchemaValues.isVisible` for every state and party value.
final class GeneratedVisibilityCodeTests: XCTestCase {
    private typealias Account = VisibilityWire.Account

    // A small deterministic generator, so that every run checks the same values.
    private struct Seeded: RandomNumberGenerator {
        var state: UInt64

        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var z = state
            z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
            z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
            return z ^ (z >> 31)
        }
    }

    private func network() throws -> GesBoundNetwork {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let source = try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/visibility.gess"), encoding: .utf8)
        return try GesSchemaSet(parsing: source).network("Account").bind()
    }

    // A record as the runtime reads it: written and read again, so that both sides see the quantized values.
    private func read(_ profile: VisibilityWire.Profile) throws -> VisibilityWire.Profile {
        let read = VisibilityWire.Profile()
        _ = try read.read(from: try profile.encoded())
        return read
    }

    private func profile(isPublic: Bool) throws -> VisibilityWire.Profile {
        let profile = VisibilityWire.Profile()
        profile.name = "ann"
        profile.card.isPublic = isPublic
        profile.level = 10
        return try read(profile)
    }

    private func runtime(_ network: GesBoundNetwork, _ store: String, _ state: GesValue, _ handle: GesHandle, _ party: Account.Party) throws -> Bool {
        try GesSchemaValues.isVisible(network.findStore(store)!, state: state, handle: handle, partyValues: party.toGesValue())
    }

    func testConstantsMatchTheBoundNetwork() throws {
        XCTAssertEqual(try network().hash, Account.hash)
    }

    func testPublicProfilesAreVisibleAndPrivateOnesOnlyToTheirOwner() throws {
        let network = try network()
        let ann = try VisibilityWire.ProfileHandle(id: "ann", version: 3)
        let open = try profile(isPublic: true)
        let closed = try profile(isPublic: false)
        let parties: [(party: Account.Party, visible: Bool, privateVisible: Bool, what: String)] = [
            (Account.Party(), true, false, "without a viewer: true or nothing is true, false or nothing hides"),
            (Account.Party(viewer: try VisibilityWire.ProfileHandle(id: "bob")), true, false, "another viewer"),
            (Account.Party(viewer: try VisibilityWire.ProfileHandle(id: "ann")), true, true, "the owner"),
            (Account.Party(viewer: try VisibilityWire.ProfileHandle(id: "ann", version: 9)), true, true, "the owner with another version"),
            (Account.Party(admin: true), true, false, "a value the rule does not read"),
        ]
        for (party, visible, privateVisible, what) in parties {
            XCTAssertEqual(visible, Account.isProfileVisible(open, handle: ann, party: party), what)
            XCTAssertEqual(privateVisible, Account.isProfileVisible(closed, handle: ann, party: party), what)
            XCTAssertEqual(visible, try runtime(network, "Profile", try open.toGesValue(), ann.toHandle(), party), what)
            XCTAssertEqual(privateVisible, try runtime(network, "Profile", try closed.toGesValue(), ann.toHandle(), party), what)
        }
    }

    func testPartyValuesConvertToTheCheckedMap() throws {
        XCTAssertEqual(Account.Party().toGesValue(), .map(keys: [], values: []))
        let party = Account.Party(
            viewer: try VisibilityWire.ProfileHandle(id: "ann", version: 4),
            admin: false,
            team: .green,
            rank: .admin,
            level: 42,
            reach: 12.5,
            share: 0.25
        )
        let expected = GesValue.map(
            keys: ["viewer", "admin", "team", "rank", "level", "reach", "share"],
            values: [
                .handle(try VisibilityWire.ProfileHandle(id: "ann", version: 4).toHandle()), .boolean(false), try .tag("green"), try .tag("admin"), .integer(42),
                .float(12.5, unit: .meter), .percentage(0.25),
            ]
        )
        XCTAssertEqual(party.toGesValue(), expected)
        // The runtime accepts every value: isVisible checks them against their declared types.
        XCTAssertTrue(try runtime(try network(), "Profile", try profile(isPublic: true).toGesValue(), try VisibilityWire.ProfileHandle(id: "ann").toHandle(), party))
    }

    func testRuleFunctionsAgreeWithTheRuntime() throws {
        let network = try network()
        var random = Seeded(state: 17)
        var tested = [0, 0]
        var rooted = [0, 0]
        for round in 0..<3000 {
            let party = try randomParty(&random)
            var profile = VisibilityWire.Profile()
            profile.name = "p\(round)"
            profile.card.isPublic = Int.random(in: 0..<3, using: &random) == 0
            profile.card.team = Bool.random(using: &random) ? .red : .blue
            profile.level = Int64.random(in: 0..<100, using: &random)
            profile.reach = Double(Int.random(in: 0...200, using: &random)) * 0.5
            profile.share = Double(Int.random(in: 0...100, using: &random)) / 100
            if Bool.random(using: &random) { profile.rankOptional = VisibilityWire.Rank(rawValue: UInt8.random(in: 0..<3, using: &random))! }
            for _ in 0..<Int.random(in: 0..<5, using: &random) { profile.scores.append(Int64.random(in: 0...100, using: &random)) }
            profile = try read(profile)
            let state = try profile.toGesValue()
            let owner = try VisibilityWire.ProfileHandle(id: Bool.random(using: &random) ? "ann" : "bob", version: Bool.random(using: &random) ? nil : Int64.random(in: 0..<10, using: &random))
            var visible = Account.isProfileVisible(profile, handle: owner, party: party)
            XCTAssertEqual(try runtime(network, "Profile", state, owner.toHandle(), party), visible, "@Profile in round \(round)")
            let member = try VisibilityWire.MemberHandle(id: Int64.random(in: 0..<1000, using: &random))
            visible = Account.isMemberVisible(profile, handle: member, party: party)
            XCTAssertEqual(try runtime(network, "Member", state, member.toHandle(), party), visible, "@Member in round \(round)")
            tested[visible ? 1 : 0] += 1

            let guild = VisibilityWire.Guild()
            switch Int.random(in: 0..<4, using: &random) {
            case 0: guild.ticks = Int64.max - Int64.random(in: 0..<3, using: &random)
            case 1: guild.ticks = Int64.min + Int64.random(in: 0..<3, using: &random)
            default: guild.ticks = Int64.random(in: -5..<120, using: &random)
            }
            for _ in 0..<Int.random(in: 0..<5, using: &random) {
                guild.bonus.append(Bool.random(using: &random) ? Int64.random(in: -10..<10, using: &random) : Int64.max - Int64.random(in: 0..<3, using: &random))
            }
            let handle = try VisibilityWire.GuildHandle(id: Int64.random(in: 0..<1000, using: &random))
            visible = Account.isGuildVisible(guild, handle: handle, party: party)
            XCTAssertEqual(try runtime(network, "Guild", try guild.toGesValue(), handle.toHandle(), party), visible, "@Guild in round \(round)")

            let quest = VisibilityWire.Quest()
            quest.seat = try VisibilityWire.SeatHandle(root: randomProfile(&random), part: Int64.random(in: 0..<6, using: &random))
            if Bool.random(using: &random) {
                quest.rivalOptional = try VisibilityWire.QuestHandle(root: VisibilityWire.GuildHandle(id: Int64.random(in: 0..<100, using: &random)), part: Int64.random(in: 0..<10, using: &random))
            }
            if Bool.random(using: &random) { quest.helperOptional = try VisibilityWire.HandHandle(id: Bool.random(using: &random) ? "ann" : "bob") }
            for _ in 0..<Int.random(in: 0..<5, using: &random) { quest.bonus.append(Int64.random(in: -4..<5, using: &random)) }
            let questState = try quest.toGesValue()
            let entry = try VisibilityWire.QuestHandle(root: VisibilityWire.GuildHandle(id: Int64.random(in: 0..<3, using: &random)), part: Int64.random(in: 0..<10, using: &random))
            visible = Account.isQuestVisible(quest, handle: entry, party: party)
            XCTAssertEqual(try runtime(network, "Quest", questState, entry.toHandle(), party), visible, "@Quest in round \(round)")
            rooted[visible ? 1 : 0] += 1
            let large = Int.random(in: 0..<4, using: &random) == 0
            let seat = try VisibilityWire.SeatHandle(root: randomProfile(&random), part: large ? 999_999_999_999_999_999 - Int64.random(in: 0..<3, using: &random) : Int64.random(in: 0..<10, using: &random))
            visible = Account.isSeatVisible(quest, handle: seat, party: party)
            XCTAssertEqual(try runtime(network, "Seat", questState, seat.toHandle(), party), visible, "@Seat in round \(round)")
            rooted[visible ? 1 : 0] += 1
            var hand = VisibilityWire.Hand()
            hand.shared = Int.random(in: 0..<4, using: &random) == 0
            let handHandle = try VisibilityWire.HandHandle(id: Bool.random(using: &random) ? "ann" : "bob", version: Int64.random(in: 0..<10, using: &random))
            visible = Account.isHandVisible(hand, handle: handHandle, party: party)
            XCTAssertEqual(try runtime(network, "Hand", try hand.toGesValue(), handHandle.toHandle(), party), visible, "@Hand in round \(round)")
            XCTAssertEqual(hand.shared || party.viewer?.id == handHandle.id, visible, "The owner of the root sees its entry.")
        }
        XCTAssertTrue(rooted[0] > 100 && rooted[1] > 100, "The rooted entries are visible and hidden often enough to compare both.")
        XCTAssertTrue(tested[0] > 100 && tested[1] > 100, "The members are visible and hidden often enough to compare both.")
    }

    private func randomProfile(_ random: inout Seeded) throws -> VisibilityWire.ProfileHandle { try VisibilityWire.ProfileHandle(id: Bool.random(using: &random) ? "ann" : "bob") }

    // Party values with each value absent or present.
    private func randomParty(_ random: inout Seeded) throws -> Account.Party {
        func present() -> Bool { Int.random(in: 0..<3, using: &random) != 0 }

        var party = Account.Party()
        if present() { party.viewer = try VisibilityWire.ProfileHandle(id: Bool.random(using: &random) ? "ann" : "bob", version: Bool.random(using: &random) ? nil : Int64.random(in: 0..<10, using: &random)) }
        if present() { party.admin = Int.random(in: 0..<4, using: &random) == 0 }
        if present() { party.team = Account.Party.TeamTag(rawValue: UInt8.random(in: 0..<3, using: &random))! }
        if present() { party.rank = Account.Party.RankTag(rawValue: UInt8.random(in: 0..<3, using: &random))! }
        if present() { party.level = Int64.random(in: 0..<100, using: &random) }
        if present() { party.reach = Double(Int.random(in: 0...200, using: &random)) * 0.5 }
        if present() { party.share = Double(Int.random(in: 0...100, using: &random)) / 100 }
        if present() { party.guild = try VisibilityWire.GuildHandle(id: Int64.random(in: 0..<3, using: &random)) }
        if present() { party.quest = try VisibilityWire.QuestHandle(root: VisibilityWire.GuildHandle(id: Int64.random(in: 0..<3, using: &random)), part: Int64.random(in: 0..<10, using: &random)) }
        return party
    }
}
