// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// A resolver answers a state with the geometry library's Box, Poly and Disc values, which the host checks as the schema's
/// spatial fields, and the host adds the state's computed fields while the content hash stays over the stored ones
/// (specs/HostRuntime.md#resolvers); the Markdown transport answers documents, which have no external values. Mirrors the
/// C# tests.
final class HostStateShapesTests: XCTestCase {
    private static let schemas = """
        schema :Zone as {
          width: :Quantity(m) between 0m and 100m step 1cm
          area: :Box(m) {
            x between 0m and 100m step 1cm
            y between 0m and 100m step 1cm
          }
          outline: :Poly(m) max 8 {
            x between 0m and 100m step 1cm
            y between 0m and 100m step 1cm
          }
          reach: :Disc(m) {
            x between 0m and 100m step 1cm
            y between 0m and 100m step 1cm
            radius between 0m and 50m step 1cm
          }
          span: :Quantity(m) computed by width * 2
          square: :Box(m) computed by :Box(lower: :Point(x: 0m, y: 0m, z: 0m), upper: :Point(x: width, y: width, z: 0m))
        }
        schema :Plain as { width: :Quantity(m) between 0m and 100m step 1cm }
        handle @Field of :Zone with id :Number integer between 0 and 65535 versioned by hash(#ges)
        handle @Flat of :Plain with id :Number integer between 0 and 65535
        """

    private static let script = """
        module main
        on Read(field as @Field) {
          emit Out(value: field.area.upper.x as :Text)
          emit Out(value: :geometry.contains(field.area, :Point(2m, 3m)) as :Text)
          emit Out(value: :geometry.contains(field.outline, :Point(1m, 1m)) as :Text)
          emit Out(value: field.reach.radius as :Text)
          emit Out(value: field.span as :Text)
          emit Out(value: field.square.upper.y as :Text)
          let state be field as :Zone
          emit Out(value: state.span as :Text)
          emit Out(value: state.square.upper.x as :Text)
        }
        on Flat(flat as @Flat) { emit Out(value: flat.width as :Text) }
        """

    func testAStateWithShapesAndComputedFieldsReads() throws {
        let (seen, codes) = try run(zone: zone())
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen, ["4m", "true", "true", "1.5m", "5m", "2.5m", "5m", "2.5m"])
    }

    func testAShapeOfAnotherUnitOrOutsideItsAxesFails() throws {
        XCTAssertEqual(try failure(zone(area: GesBox(GesPoint(x: 0, y: 0), GesPoint(x: 4, y: 5)).value(unit: .second))), GesDiagnosticCodes.runtimeInvalidHandleState)
        XCTAssertEqual(try failure(zone(area: GesBox(GesPoint(x: 0, y: 0), GesPoint(x: 4, y: 500)).value(unit: .meter))), GesDiagnosticCodes.runtimeInvalidHandleState)
        XCTAssertEqual(try failure(zone(area: GesBox(GesPoint(x: 0, y: 0), GesPoint(x: 4, y: 5, z: 1)).value(unit: .meter))), GesDiagnosticCodes.runtimeInvalidHandleState)
        XCTAssertEqual(try failure(zone(reach: GesDisc(center: GesPoint(x: 1, y: 1), radius: 80).value(unit: .meter))), GesDiagnosticCodes.runtimeInvalidHandleState)
    }

    func testAShapeWhereTheSchemaDeclaresNoneFails() throws {
        let plain = GesValue.record(typeName: "Plain", [("width", GesBox(GesPoint(x: 0, y: 0), GesPoint(x: 1, y: 1)).value(unit: .meter))])
        let (seen, codes) = try run(flat: plain)
        XCTAssertEqual(seen, [])
        XCTAssertEqual(codes, [GesDiagnosticCodes.runtimeInvalidHandleState])
    }

    func testAnAnswerThatSetsAComputedFieldFails() throws {
        XCTAssertEqual(try failure(zone(span: .float(5, unit: .meter))), GesDiagnosticCodes.runtimeInvalidHandleState)
    }

    func testTheContentHashLeavesTheComputedFieldsOut() throws {
        let hash = try GesSchemaValues.contentHash(try Self.type("Field"), state: zone())
        XCTAssertEqual(hash, try GesSchemaValues.contentHash(try Self.type("Field"), state: zone(span: .float(5, unit: .meter))))

        // The resolver passes the hash of the stored fields, which the host's own hash of the answer must equal.
        let (seen, codes) = try run(zone: zone(), version: .bytes(hash.bytes))
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen.count, 8)
    }

    private static let squadSchemas = """
        schema :Member as {
          power: :Number integer between 0 and 100
          doubled: :Number computed by power * 2
        }
        schema :Squad as {
          rank: :Number integer between 0 and 9
          lead: :Member
          members: :List(:Member) max 4
          total: :Number computed by members[:sum member => member.doubled]
        }
        handle @Squad of :Squad with id :Number integer between 0 and 65535
        """

    private static let squadScript = """
        module main
        on Read(squad as @Squad) {
          emit Out(value: squad.lead.doubled as :Text)
          emit Out(value: squad.members[:sum member => member.doubled] as :Text)
          emit Out(value: squad.total as :Text)
        }
        on Raise(squad as @Squad, rank as :Number) { transaction { set squad.rank to rank } }
        """

    // A nested Record in a field and in a List gets its computed fields when a script reads it, while a writable source
    // takes only the stored fields at every depth, so that a second commit, which prints the stored state again, passes
    // the document check.
    func testNestedComputedFieldsReadAndStayOutOfCommits() throws {
        let set = try GesSchemaSet(parsing: Self.squadSchemas)
        let type = try XCTUnwrap(set.handleTypes.first { $0.name == "Squad" })
        let squad = try GesHandle(typeName: "Squad", id: .integer(1))
        let source = Squads()
        source.states[squad] = .record(typeName: "Squad", [("rank", .integer(1)), ("lead", member(3)), ("members", .list([member(1), member(2)]))])
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .writable).addScript(Self.squadScript).compile()
        let seen = SeenHandler()
        let errors = Errors()
        let host = try GameEventScriptHost.makeBuilder().withHandleSource(source, for: type).withRuntimeObserver(errors).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)

        for rank: Int64 in [2, 3] {
            let arguments = [try GesMessageArgument(name: "squad", value: .handle(squad)), try GesMessageArgument(name: "rank", value: .integer(rank))]
            XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Raise", arguments: arguments)))
            _ = try host.runToCompletion()
        }

        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Read", arguments: [try GesMessageArgument(name: "squad", value: .handle(squad))])))
        _ = try host.runToCompletion()
        XCTAssertEqual(errors.codes, [])
        XCTAssertEqual(seen.seen, ["6", "6", "6"])
        XCTAssertEqual(source.commits.count, 2)
        for state in source.commits {
            XCTAssertEqual(state.asMap?.containsKey("total"), false)
            XCTAssertEqual(state["lead"].asMap?.containsKey("doubled"), false)
            XCTAssertEqual(state["members"].asList.count, 2)
            for member in state["members"].asList { XCTAssertEqual(member.asMap?.containsKey("doubled"), false) }
        }

        XCTAssertEqual(source.commits.last?["rank"], .integer(3))
    }

    private func member(_ power: Int64) -> GesValue { .record(typeName: "Member", [("power", .integer(power))]) }

    private static func type(_ name: String) throws -> GesHandleType {
        try XCTUnwrap(try GesSchemaSet(parsing: schemas).handleTypes.first { $0.name == name })
    }

    private func zone(area: GesValue? = nil, reach: GesValue? = nil, span: GesValue? = nil) -> GesValue {
        var fields: [(String, GesValue)] = [
            ("width", .float(2.5, unit: .meter)),
            ("area", area ?? GesBox(GesPoint(x: 4, y: 5), GesPoint(x: 1, y: 1)).value(unit: .meter)),
            ("outline", GesPoly([GesPoint(x: 0, y: 0), GesPoint(x: 3, y: 0), GesPoint(x: 0, y: 3)]).value(unit: .meter)),
            ("reach", reach ?? GesDisc(center: GesPoint(x: 1, y: 1), radius: 1.5).value(unit: .meter)),
        ]
        if let span { fields.append(("span", span)) }
        return .record(typeName: "Zone", fields)
    }

    private func failure(_ zone: GesValue) throws -> String? {
        let (seen, codes) = try run(zone: zone)
        XCTAssertEqual(seen, [])
        XCTAssertEqual(codes.count, 1)
        return codes.first
    }

    private func run(zone: GesValue? = nil, flat: GesValue? = nil, version: GesValue = .nothing) throws -> ([String], [String]) {
        let set = try GesSchemaSet(parsing: Self.schemas)
        let field = try XCTUnwrap(set.handleTypes.first { $0.name == "Field" })
        let plain = try XCTUnwrap(set.handleTypes.first { $0.name == "Flat" })
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .unknown).withExternalTypeCatalog(GesGeometryLibrary.catalog())
            .addScript(Self.script).compile()
        let seen = SeenHandler()
        let errors = Errors()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(Answer(zone ?? .nothing, version), for: field)
            .withHandleResolver(Answer(flat ?? .nothing, .nothing), for: plain).withExternalTypeRegistry(GesGeometryLibrary.externalTypes())
            .withExtensionRegistry(GesGeometryLibrary.extensions()).withRuntimeObserver(errors).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)
        let handle = try GesHandle(typeName: zone == nil ? "Flat" : "Field", id: .integer(1))
        let argument = try GesMessageArgument(name: zone == nil ? "flat" : "field", value: .handle(handle))
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: zone == nil ? "Flat" : "Read", arguments: [argument])))
        _ = try host.runToCompletion()
        return (seen.seen, errors.codes)
    }

    private final class Answer: GesHandleResolver {
        private let state: GesValue
        private let version: GesValue

        init(_ state: GesValue, _ version: GesValue) {
            self.state = state
            self.version = version
        }

        func resolve(_ call: GesHandleResolveCall) throws { try call.setState(state, version: version) }

        func handles(root: GesHandle?) throws -> [GesHandle]? { nil }
    }

    private final class Squads: GesHandleSource {
        var states: [GesHandle: GesValue] = [:]
        var commits: [GesValue] = []

        func resolve(_ call: GesHandleResolveCall) throws {
            if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { Array(states.keys) }

        func commit(_ changes: [GesHandleChange]) throws {
            for change in changes {
                commits.append(change.state)
                states[change.handle] = change.state
            }
        }
    }

    private final class Errors: GesRuntimeObserver {
        var codes: [String] = []

        func runtimeError(_ diagnostic: GesDiagnostic) { codes.append(diagnostic.code) }
    }

    private final class SeenHandler: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { seen.append(message.arguments.getAsText(0)) }
    }
}
