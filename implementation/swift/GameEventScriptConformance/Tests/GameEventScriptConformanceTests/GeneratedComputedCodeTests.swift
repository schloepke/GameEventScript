// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/computed.gess: computed fields in plain binary64 and Boolean
/// code where binding proves the bits of the virtual machine, the dynamic form where it cannot, and both agree with the value
/// path of the runtime.
final class GeneratedComputedCodeTests: XCTestCase {
    private func reactor(_ energy: Double, _ duration: Double, _ trim: Double?, _ ticks: Int64, _ draws: Double...) -> ComputedWire.Reactor {
        let reactor = ComputedWire.Reactor()
        reactor.energy = energy
        reactor.duration = duration
        reactor.boost = 0.25
        reactor.trimOptional = trim
        reactor.ticks = ticks
        reactor.span = Double(ticks & 0xFF) / 4
        reactor.heading = Double(Swift.abs(ticks % 720)) / 2
        reactor.length = Double(Swift.abs(ticks % 21)) / 2
        for draw in draws {
            var cell = ComputedWire.Cell()
            cell.draw = draw
            reactor.cells.append(cell)
        }
        return reactor
    }

    private func assertNumber(_ expected: GesValue?, _ actual: Double?, _ name: String, file: StaticString = #filePath, line: UInt = #line) {
        guard let expected, !expected.isNothing else {
            XCTAssertTrue(actual == nil || actual!.isNaN, "\(name): expected nothing, got \(String(describing: actual))", file: file, line: line)
            return
        }
        XCTAssertEqual(expected.asNumber.bitPattern, actual?.bitPattern, "\(name): expected \(expected.asNumber), got \(String(describing: actual))", file: file, line: line)
    }

    func testStaticAndDynamicFieldsGiveTheBitsOfTheValuePath() throws {
        let reactors = [
            reactor(900_000, 0.3, 2.5, 12, 100, 250),
            reactor(0, 0, nil, -7),
            reactor(1, 3, -10, Int64.max / 4, 5000, 5000, 5000),
            reactor(1_000_000, 60, 1, 1 << 53, 1),
            reactor(250, 0.001, 0.5, 0),
        ]
        for reactor in reactors {
            let value = try reactor.toValue()
            let fields = value.asMap!
            assertNumber(fields.get("power"), reactor.power, "power")
            assertNumber(fields.get("boosted"), reactor.boosted, "boosted")
            assertNumber(fields.get("level"), reactor.level, "level")
            assertNumber(fields.get("trimmed"), reactor.trimmed, "trimmed")
            assertNumber(fields.get("load"), reactor.load, "load")
            assertNumber(fields.get("cellCount"), reactor.cellCount, "cellCount")
            assertNumber(fields.get("doubled"), reactor.doubled, "doubled")
            assertNumber(fields.get("area"), reactor.area, "area")
            assertNumber(fields.get("side"), reactor.side, "side")
            assertNumber(fields.get("reach"), reactor.reach, "reach")
            assertNumber(fields.get("lean"), reactor.lean, "lean")
            assertNumber(fields.get("half"), reactor.half, "half")
            assertNumber(fields.get("settled"), reactor.settled, "settled")
            assertNumber(fields.get("fallen"), reactor.fallen, "fallen")
            assertNumber(fields.get("stretched"), reactor.stretched, "stretched")
            XCTAssertEqual(fields.get("paired")?.asBoolean, reactor.paired, "paired")
            XCTAssertEqual(fields.get("marked")?.asBoolean, reactor.marked, "marked")
            XCTAssertEqual(fields.get("steady")?.asBoolean, reactor.steady, "steady")
            XCTAssertEqual(fields.get("balanced")?.asBoolean, reactor.balanced, "balanced")

            // A model computes the same values from the same fields and converts them back unchanged.
            let model = try ComputedModel.Reactor(value: value)
            XCTAssertEqual(model.power.bitPattern, reactor.power.bitPattern)
            XCTAssertEqual(model.steady, reactor.steady)
            XCTAssertEqual(model.toValue(), value)

            // The rule tests of the filtered projections; an absent trimmed value fails its rule.
            XCTAssertEqual(model.matchesCharged, reactor.energy > 1000 && reactor.duration > 0, "matchesCharged")
            XCTAssertEqual(model.matchesTrimmed, (reactor.trimmed ?? 0) > 4, "matchesTrimmed")
        }
    }

    // A resolver answers a model's stored value, without the computed fields of the reactor and of its nested cells, and the
    // host computes them; the model's full value carries them and fails as an answer (specs/HostRuntime.md#handles).
    func testAResolverAnswersTheStoredValueOfAModel() throws {
        let reactor = ComputedModel.Reactor(
            energy: 600,
            duration: 2,
            boost: 0.1,
            cells: [ComputedModel.Cell(draw: 100), ComputedModel.Cell(draw: 250)],
            ticks: 3,
            span: 4,
            heading: 90,
            length: 2
        )
        let stored = reactor.toStoredValue()
        XCTAssertNil(stored.asMap!.get("power"))
        XCTAssertNil(stored.asMap!.get("cells")!.asList[0].asMap!.get("peak"))
        XCTAssertNotNil(reactor.toValue().asMap!.get("cells")!.asList[0].asMap!.get("peak"))
        XCTAssertEqual(try ComputedModel.Reactor(value: stored).toValue(), reactor.toValue())

        var (seen, codes) = try resolve(stored)
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen, ["300W", "330W", "700W"])
        (seen, codes) = try resolve(reactor.toValue())
        XCTAssertEqual(seen, [])
        XCTAssertEqual(codes, [GesDiagnosticCodes.runtimeInvalidHandleState])
    }

    private func resolve(_ state: GesValue) throws -> ([String], [String]) {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let source = try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/computed.gess"), encoding: .utf8)
        let set = try GesSchemaSet(parsing: source + "\nhandle @Reactor of :Reactor with id :Number integer between 0 and 9\n")
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .unknown)
            .addScript(
                """
                module main
                on Read(reactor as @Reactor) {
                  emit Out(value: reactor.power as :Text)
                  emit Out(value: reactor.boosted as :Text)
                  emit Out(value: reactor.cells[:sum cell => cell.peak] as :Text)
                }
                """
            ).compile()
        let seen = Seen()
        let errors = Errors()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(Answer(state), for: try XCTUnwrap(set.handleTypes.first)).withRuntimeObserver(errors).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)
        let argument = try GesMessageArgument(name: "reactor", value: .handle(try GesHandle(typeName: "Reactor", id: .integer(1))))
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Read", arguments: [argument])))
        _ = try host.runToCompletion()
        return (seen.seen, errors.codes)
    }

    private final class Answer: GesHandleResolver {
        private let state: GesValue

        init(_ state: GesValue) { self.state = state }

        func resolve(_ call: GesHandleResolveCall) throws { try call.setState(state) }

        func handles(root: GesHandle?) throws -> [GesHandle]? { nil }
    }

    private final class Errors: GesRuntimeObserver {
        var codes: [String] = []

        func runtimeError(_ diagnostic: GesDiagnostic) { codes.append(diagnostic.code) }
    }

    private final class Seen: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { seen.append(message.arguments.getAsText(0)) }
    }
}
