// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Builtin) @_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

/// Checks sets built on another set, which the corpus, whose cases read all sources at once, does not reach.
final class SchemaExtendTests: XCTestCase {
    private static let contract = """
        constant $slots be 4
        shared constant $top be 100
        parameter width: :Quantity(m)

        schema :Heat as { limit: :Number integer between 0 and $top }
        schema :Unit as { name: :Text max 16, heat: :Heat optional, x: :Quantity(m) between 0m and width step 1cm, slot: :Number integer between 0 and $slots }
        handle @Unit of :Unit with id :Text max 16 versioned by revision
        wire message Move(unit: @Unit)
        network :Game as {
          server owns @Unit
          client sends Move reliable
        }
        """

    /// Refers to the contract and adds what a set lists beside a handle type: an attached type, a keyed type and a lease type.
    private static let repair = """
        schema :RepairKit as { charges: :Number integer between 0 and 9, heat: :Heat, wear: :Number integer between 0 and $top }
        handle @RepairKit of :RepairKit attached to @Unit
        handle @RepairLog of :RepairKit keyed by @Unit on remove cascade
        handle @RepairLease of :RepairKit leases @Unit idle 60s
        """

    private func base() throws -> GesSchemaSet { try GesSchemaSet(sources: [GesSchemaSource(name: "contract.gess", text: Self.contract)]) }

    private func extend(_ set: GesSchemaSet, _ sources: KeyValuePairs<String, String>) throws -> GesSchemaSet {
        try GesSchemaSet(extending: set, sources: sources.map { GesSchemaSource(name: $0.key, text: $0.value) })
    }

    private func names(_ set: GesSchemaSet) -> [String] { set.schemas.map(\.name) + set.handleTypes.map { "@" + $0.name } }

    private func failure(_ action: @autoclosure () throws -> Any) throws -> GesSchemaError {
        do {
            _ = try action()
        } catch let error as GesSchemaError {
            return error
        }

        struct NoFailure: Error {}

        throw NoFailure()
    }

    private func place(_ error: GesSchemaError) -> String { "\(error.sourceName)(\(error.line),\(error.column)) \(error.code)" }

    func testTheResultIsTheSetOfAllSources() throws {
        let set = try base()
        let before = names(set)
        let extended = try extend(set, ["repair.gess": Self.repair])
        let whole = try GesSchemaSet(sources: [GesSchemaSource(name: "contract.gess", text: Self.contract), GesSchemaSource(name: "repair.gess", text: Self.repair)])
        XCTAssertEqual(names(extended), names(whole))
        for schema in whole.schemas { XCTAssertEqual(try extended.schema(schema.name).hash, schema.hash, schema.name) }
        for type in whole.handleTypes { XCTAssertEqual(try extended.handleType(type.name).linkHash, type.linkHash, type.name) }
        try extended.checkDocument(":Schema(:RepairKit)\ncharges: 2\nheat: [limit: 5]\nwear: 3")

        XCTAssertEqual(names(set), before)
        XCTAssertEqual(try failure(try set.schema("RepairKit")).code, "schema.unknownName")
        XCTAssertFalse(try set.schema("Unit") === extended.schema("Unit"))
    }

    func testEachDeclarationKeepsTheModuleOfItsSource() throws {
        let set = try GesSchemaSet(sources: [
            GesSchemaSource(name: "contract.gess", text: "module engine.world\ntags :Side as (#red, #blue)\ntype :Range_Limit as :Quantity(m)\n" + Self.contract),
            GesSchemaSource(name: "free.gess", text: "tags :Mood as (#calm, #angry)\nprojection :UnitName of :Unit as { name }"),
        ])
        let extended = try extend(
            set,
            [
                "repair.gess": "module mods.repair\ntype :Kit_Name as :Text max 8\nextension :kit { function find() -> :Kit_Name }\n" + Self.repair,
                "more.gess": "module engine.world\nschema :More as { x: :Boolean }",
            ]
        )
        XCTAssertEqual(set.modules, ["engine.world"])
        XCTAssertEqual(extended.modules, ["engine.world", "mods.repair"])
        // Tag sets and named types have no public description; the compiler asks for the module of every name of the data namespace.
        for (name, module) in ["Unit": "engine.world", "Side": "engine.world", "Range_Limit": "engine.world", "Game": "engine.world", "Mood": "", "UnitName": ""] {
            XCTAssertEqual(set.typeModule(of: name), module, name)
            XCTAssertEqual(extended.typeModule(of: name), module, name)
        }
        XCTAssertNil(set.typeModule(of: "Kit_Name"))
        XCTAssertEqual(extended.typeModule(of: "Kit_Name"), "mods.repair")
        XCTAssertEqual(extended.typeModule(of: "More"), "engine.world")
        XCTAssertEqual(try extended.schema("Move()").module, "engine.world")
        XCTAssertEqual(try extended.handleType("Unit").module, "engine.world")
        XCTAssertEqual(try extended.handleType("RepairLease").module, "mods.repair")
        XCTAssertEqual(extended.networks.map(\.module), ["engine.world"])
        XCTAssertEqual(extended.extensions.map(\.module), ["mods.repair"])
    }

    func testOnlyBuiltinSourcesNameTheModuleOfGes() throws {
        let builtin = try GesSchemaSet(builtinSources: [GesSchemaSource(name: "GesThing.gess", text: "module ges.build\nschema :GesThing as { active: :Boolean }")])
        XCTAssertEqual(try builtin.schema("GesThing").module, "ges.build")
        XCTAssertEqual(place(try failure(try extend(builtin, ["own.gess": "module ges.build\nschema :Own as { thing: :GesThing }"]))), "own.gess(1,1) schema.reservedName")
    }

    func testTheHashesOfTheBaseStay() throws {
        let set = try base()
        let extended = try extend(set, ["repair.gess": Self.repair])
        for schema in set.schemas {
            XCTAssertEqual(try extended.schema(schema.name).hash, schema.hash, schema.name)
            XCTAssertEqual(try extended.schema(schema.name).canonicalForm, schema.canonicalForm, schema.name)
        }
        XCTAssertEqual(try extended.handleType("Unit").hash, try set.handleType("Unit").hash)
        XCTAssertEqual(try extended.handleType("Unit").linkHash, try set.handleType("Unit").linkHash)
        let parameters = GesSchemaParameters()
        try parameters.with("width", literal: "50m")
        let network = try set.network("Game").bind(parameters: parameters).hash
        XCTAssertEqual(try extended.network("Game").bind(parameters: parameters).hash, network)
        XCTAssertEqual(try extended.schema("Unit").bind(parameters: parameters).bindingHash, try set.schema("Unit").bind(parameters: parameters).bindingHash)

        // A projection is part of what a Program can read of the type, so it alone changes the link hash.
        let projected = try extend(set, ["card.gess": "projection :UnitCard of :Unit as { name }"])
        XCTAssertEqual(try projected.handleType("Unit").hash, try set.handleType("Unit").hash)
        XCTAssertEqual(try projected.network("Game").bind(parameters: parameters).hash, network)
        XCTAssertNotEqual(try projected.handleType("Unit").linkHash, try set.handleType("Unit").linkHash)
    }

    func testAResultOutlivesItsBaseAndExtendsAgain() throws {
        weak var dropped: GesSchemaSet?
        let once = try {
            let set = try base()
            dropped = set
            XCTAssertEqual(names(try extend(set, [:])), names(set))
            return try extend(set, ["repair.gess": Self.repair])
        }()
        XCTAssertNil(dropped)
        let twice = try extend(once, ["depot.gess": "schema :Depot as { kit: :RepairKit, unit: :Unit }"])
        XCTAssertEqual(names(twice), ["Heat", "Unit", "Move", "RepairKit", "Depot", "@Unit", "@RepairKit", "@RepairLog", "@RepairLease"])
    }

    func testErrorsStandWhereReadingAllSourcesPutsThem() throws {
        let set = try base()
        let good = "schema :Good as { active: :Boolean }"
        XCTAssertEqual(place(try failure(try extend(set, ["good.gess": good, "bad.gess": "\nschema :Unit as { active: :Boolean }"]))), "bad.gess(2,1) schema.duplicateName")
        XCTAssertEqual(place(try failure(try extend(set, ["good.gess": good, "bad.gess": "schema :Bad as { kit: :Missing }"]))), "bad.gess(1,23) schema.unknownName")
        // The error is that of the first source, also where a later one cannot be read.
        let both = try failure(try extend(set, ["twice.gess": "schema :Unit as { active: :Boolean }", "bad.gess": "schema"]))
        XCTAssertEqual(place(both), "twice.gess(1,1) schema.duplicateName")
        XCTAssertEqual(both.diagnostics.map(\.code), ["schema.duplicateName", "schema.syntax"])

        // A file constant of the base meets a further shared one: the error stands at the file constant.
        let constant = try failure(try extend(set, ["shared.gess": "\nshared constant $slots be 8"]))
        XCTAssertEqual(place(constant), "contract.gess(1,1) schema.duplicateName")
        XCTAssertEqual(constant.other?.sourceName, "shared.gess")
        XCTAssertEqual(constant.other?.line, 2)
        // A private constant of the base stays private and its name free.
        XCTAssertEqual(try failure(try extend(set, ["slots.gess": "schema :Slots as { last: :Number integer between 0 and $slots }"])).code, "schema.unknownName")
        _ = try extend(set, ["slots.gess": "constant $slots be 9\nschema :Slots as { last: :Number integer between 0 and $slots }"])
    }

    func testSourcesOfOneNameCountAsOneFileForHeaders() throws {
        let document = ":Schema('one.gess')\nactive: true"
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "one.gess", text: "schema :One as { active: :Boolean }")])
        try extend(set, ["two.gess": "schema :Two as { one: :One }"]).checkDocument(document)
        let both = try extend(set, ["one.gess": "schema :Two as { off: :Boolean }"])
        XCTAssertEqual(try failure(try both.checkDocument(document)).code, "schema.unknownName")
        try both.checkDocument(":Schema(:One)\nactive: true")
    }

    func testOnlyTheBuiltinSourcesMayTakeReservedNames() throws {
        let builtin = try GesSchemaSet(builtinSources: [GesSchemaSource(name: "GesThing.gess", text: "schema :GesThing as { active: :Boolean }")])
        let extended = try extend(builtin, ["own.gess": "schema :Own as { thing: :GesThing }"])
        XCTAssertEqual(names(extended), ["GesThing", "Own"])
        XCTAssertTrue(extended.isBuiltin)
        for set in [builtin, extended, try extend(builtin, [:]), try base()] {
            XCTAssertEqual(place(try failure(try extend(set, ["other.gess": "schema :GesOther as { active: :Boolean }"]))), "other.gess(1,1) schema.reservedName")
        }
    }

    private static let open = """
        open schema :Heat as { limit: :Number integer between 0 and 100 }
        schema :Unit as { name: :Text max 16, heat: :Heat }
        projection :Card of :Unit as { name }
        handle @Unit of :Unit with id :Text max 16 versioned by hash(#ges)
        """

    private static let added = "schema :Kit as { charges: :Number integer between 0 and 9 }\nextend schema :Heat with { kit: :Kit optional }"

    func testAFurtherSourceAddsFieldsWithoutChangingAHash() throws {
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "contract.gess", text: Self.open)])
        let extended = try extend(set, ["kit.gess": Self.added])
        for schema in set.schemas {
            XCTAssertEqual(try extended.schema(schema.name).hash, schema.hash, schema.name)
            XCTAssertEqual(try extended.schema(schema.name).canonicalForm, schema.canonicalForm, schema.name)
            XCTAssertEqual(schema.extensionHash, 0)
        }

        let (plain, grown) = (try set.handleType("Unit"), try extended.handleType("Unit"))
        XCTAssertEqual(plain.hash, grown.hash)
        XCTAssertEqual(plain.linkHash, grown.linkHash)
        XCTAssertEqual(plain.extensionHash, 0)
        XCTAssertNotEqual(grown.extensionHash, 0)
        XCTAssertEqual(try extended.schema("Unit").extensionHash, grown.extensionHash)
        XCTAssertEqual(try extended.schema("Card").extensionHash, 0)
        XCTAssertEqual(try set.schema("Heat").fields.map(\.name), ["limit"])
        XCTAssertEqual(try extended.schema("Heat").fields.map(\.name), ["limit", "kit"])
        XCTAssertTrue(try set.schema("Heat").isOpen)
        XCTAssertFalse(try extended.schema("Unit").isOpen)
        XCTAssertNil(try extended.schema("Heat").fields[0].addedBy)
        let block = try XCTUnwrap(try extended.schema("Heat").fields[1].addedBy)
        XCTAssertEqual("\(block.sourceName)(\(block.line ?? 0),\(block.column ?? 0))", "kit.gess(2,1)")

        // The same block in the same set, or a second one with the same field, is an error at the field.
        XCTAssertEqual(place(try failure(try extend(extended, ["again.gess": "extend schema :Heat with { kit: :Boolean optional }"]))), "again.gess(1,28) schema.duplicateName")
    }

    func testOnlyAnOpenBuiltinSchemaTakesFields() throws {
        let builtin = try GesSchemaSet(builtinSources: [
            GesSchemaSource(name: "GesThing.gess", text: "open schema :GesThing as { active: :Boolean }\nschema :GesOther as { active: :Boolean }")
        ])
        let extended = try extend(builtin, ["own.gess": "extend schema :GesThing with { off: :Boolean optional }"])
        XCTAssertEqual(try extended.schema("GesThing").fields.count, 2)
        XCTAssertEqual(place(try failure(try extend(builtin, ["own.gess": "extend schema :GesOther with { off: :Boolean optional }"]))), "own.gess(1,15) schema.invalidExtend")
    }

    // Without added fields in a state both sides hash it alike, so a version one gives the other knows; a base of an entry is made of
    // the wire bytes only where the state has an encoding, so two sides that send bases need the same set (specs/HostRuntime.md#change-bases).
    func testAStateHasTheVersionOfTheFieldsItHolds() throws {
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "contract.gess", text: Self.open)])
        let (plain, grown) = (try set.handleType("Unit"), try extend(set, ["kit.gess": Self.added]).handleType("Unit"))
        let state = try GesStore.readState(plain, text: ":Schema(:Unit)\nname: 'a'\nheat: [limit: 5]")
        let more = try GesStore.readState(grown, text: ":Schema(:Unit)\nname: 'a'\nheat: [limit: 5, kit: [charges: 1]]")
        XCTAssertEqual(try GesSchemaValues.contentHash(plain, state: state), try GesSchemaValues.contentHash(grown, state: state))
        XCTAssertNotEqual(try GesSchemaValues.contentHash(grown, state: state), try GesSchemaValues.contentHash(grown, state: more))
        XCTAssertEqual(try GesChangeBase(of: plain, state: state)?.kind, .bytes)
        XCTAssertEqual(try GesChangeBase(of: grown, state: state)?.kind, .hash)
        XCTAssertNotEqual(try GesChangeBase(of: grown, state: state), try GesChangeBase(of: grown, state: more))
    }
}
