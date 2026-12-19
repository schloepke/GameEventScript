// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Lazy handle states from model answers (specs/HostRuntime.md#lazy-records): which fields of a hand-written source the host
/// and the VM read, which the value-based corpus cannot observe. A source that is asked for a field it should not need
/// shows that a map was built. Mirrors the C# tests.
final class LazyHandleStateTests: XCTestCase {
    private static let schemas = """
        schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }
        projection :ProbeLabel of :Probe as { label, range }
        handle @Probe of :Probe with id :Number integer between 0 and 255 versioned by revision max 1000
        """

    private static let script = """
        module main
        on Read(probe as @Probe) { emit Out(value: probe.range as :Text) }
        on Viewed(probe as @Probe(:ProbeLabel)) { emit Out(value: probe.label) }
        on Cast(probe as @Probe) {
          let view be probe as :ProbeLabel
          emit Out(value: view.range as :Text)
        }
        on Group(squad, lead as @Probe) { emit Out(value: lead.range as :Text) }
        """

    fileprivate static let set = try! GesSchemaSet(parsing: schemas)
    fileprivate static let probeShape = try! GesRecordShape(typeName: "Probe", fieldNames: ["label", "range", "armed"], fieldKinds: [.cached, .plain, .plain])
    fileprivate static let squadShape = try! GesRecordShape(typeName: "Squad", fieldNames: ["name", "members"], fieldKinds: [.plain, .nested])

    func testAHandleMemberReadsOneFieldOfALazyState() throws {
        let resolver = Models()
        let seen = try run(resolver, [message("Read"), message("Read")])
        XCTAssertEqual(seen, ["120", "120"])
        // One read per message, each of the new revision the resolver answers: never the other fields, so no map is built.
        XCTAssertEqual(resolver.reads, [0, 2, 0])
        XCTAssertEqual(resolver.answers, 2)
    }

    func testAProjectedLazyStateIsALazyRecordOverTheState() throws {
        let resolver = Models()
        let seen = try run(resolver, [message("Viewed"), message("Cast")])
        XCTAssertEqual(seen, ["Alpha", "120"])
        // Each projection reads its taken fields to count them and the scripts read one of them through it; `armed`, which
        // the projections leave out, is never asked for, so neither state builds its map.
        XCTAssertEqual(resolver.reads[2], 0)
        XCTAssertEqual(resolver.reads[0], 2)
    }

    func testHandleListsReadOnlyTheHandleAndNestedFieldsOfALazyArgument() throws {
        let resolver = Models()
        let squad = SquadSource()
        let lead = try GesHandle(typeName: "Probe", id: .integer(1))
        let message = try GameEventScriptMessage(name: "Group", arguments: [GesMessageArgument(name: "squad", value: .record(squad)), GesMessageArgument(name: "lead", value: .handle(lead))])
        let seen = try run(resolver, [message])
        XCTAssertEqual(seen, ["120"])
        // The plain `name` field is never read: collecting the Lists that hold handles walks only the nested `members`.
        XCTAssertEqual(squad.nameReads, 0)
    }

    private func message(_ name: String) throws -> GameEventScriptMessage {
        try GameEventScriptMessage(name: name, arguments: [GesMessageArgument(name: "probe", value: .handle(GesHandle(typeName: "Probe", id: .integer(1))))])
    }

    private func run(_ resolver: Models, _ messages: [GameEventScriptMessage]) throws -> [String] {
        let probe = try XCTUnwrap(Self.set.handleTypes.first { $0.name == "Probe" })
        let program = try GesProgramBuilder().withHandleTypes(Self.set.handleTypes, access: .unknown).addScript(Self.script).compile()
        let seen = SeenHandler()
        let errors = Errors()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(resolver, for: probe).withRuntimeObserver(errors).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)
        for message in messages {
            XCTAssertTrue(try host.receive(message))
            _ = try host.runToCompletion()
        }
        XCTAssertEqual(errors.codes, [])
        return seen.seen
    }

    /// Answers a model of a new revision on every read, whose value is a lazy Record over a source counting its field reads.
    private final class Models: GesHandleResolver {
        var reads = [0, 0, 0]
        var answers = 0

        func resolve(_ call: GesHandleResolveCall) throws {
            answers += 1
            try call.setState(ProbeModel(owner: self), version: .integer(Int64(answers)))
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { nil }
    }

    private struct ProbeModel: GesModel {
        static let schemaName = "Probe"
        static let schemaHash = try! LazyHandleStateTests.set.schema("Probe").hash
        let owner: Models

        init(owner: Models) { self.owner = owner }

        // Nothing reads this model back.
        init(gesValue: GesValue) throws(GesWireError) { throw GesWireError(code: GesWireError.typeMismatch, path: "") }

        func toGesValue() -> GesValue { try! .record(ProbeSource(owner)) }

        func toStoredValue() -> GesValue { toGesValue() }
    }

    private final class ProbeSource: GesRecordSource {
        private let owner: Models

        init(_ owner: Models) { self.owner = owner }

        var shape: GesRecordShape { LazyHandleStateTests.probeShape }
        var presentFieldCount: Int { 3 }

        func field(_ index: Int) -> GesValue {
            owner.reads[index] += 1
            switch index {
            case 0: return .text("Alpha")
            case 1: return .integer(120)
            default: return .boolean(true)
            }
        }
    }

    private final class SquadSource: GesRecordSource {
        private let members: GesValue
        var nameReads = 0

        init() {
            members = .list([.handle(try! GesHandle(typeName: "Probe", id: .integer(1))), .handle(try! GesHandle(typeName: "Probe", id: .integer(2)))])
        }

        var shape: GesRecordShape { LazyHandleStateTests.squadShape }
        var presentFieldCount: Int { 2 }

        func field(_ index: Int) -> GesValue {
            if index == 1 { return members }
            nameReads += 1
            return .float(1.5)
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
