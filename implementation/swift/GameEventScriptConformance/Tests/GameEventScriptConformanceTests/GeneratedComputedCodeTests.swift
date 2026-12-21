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
            let value = try reactor.toGesValue()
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
            let model = try ComputedModel.Reactor(gesValue: value)
            XCTAssertEqual(model.power.bitPattern, reactor.power.bitPattern)
            XCTAssertEqual(model.steady, reactor.steady)
            // The model leaves out an absent optional field that the wire record's value holds as nothing; a computed field
            // that gives nothing stays.
            XCTAssertEqual(model.toGesValue(), try Self.withoutAbsent(value, "trim"))

            // The rule tests of the filtered projections; an absent trimmed value fails its rule.
            XCTAssertEqual(model.matchesCharged, reactor.energy > 1000 && reactor.duration > 0, "matchesCharged")
            XCTAssertEqual(model.matchesTrimmed, (reactor.trimmed ?? 0) > 4, "matchesTrimmed")
        }
    }

    // Tags compare by name within one set, across two sets and against a literal, handles by identity without the version; an
    // absent operand gives nothing, which `or` lets a true side decide (specs/Schemas.md#computed-fields).
    func testTagAndHandleComparisonsGiveTheValuesOfTheValuePath() throws {
        let ranks: [ComputedWire.Rank?] = [nil, .private, .public, .boss]
        let teams: [ComputedWire.Card.TeamTag?] = [nil, .red, .boss]
        let viewers: [ComputedWire.ProfileHandle?] = [nil, try ComputedWire.ProfileHandle(id: 1, version: 7), try ComputedWire.ProfileHandle(id: 2, version: 3)]
        let owner = try ComputedWire.ProfileHandle(id: 1)
        var count = 0
        for kind in [ComputedWire.Card.KindTag.minion, .boss, .elite] {
            for rank in ranks {
                for team in teams {
                    for viewer in viewers {
                        for isPublic in [false, true] {
                            var card = ComputedWire.Card()
                            card.kind = kind
                            card.rankOptional = rank
                            card.teamOptional = team
                            card.owner = owner
                            card.viewerOptional = viewer
                            card.isPublic = isPublic
                            let value = try card.toGesValue()
                            let fields = value.asMap!
                            let model = try ComputedModel.Card(gesValue: value)
                            let compared: [(String, Bool, Bool)] = [
                                ("boss", card.boss, model.boss), ("notBoss", card.notBoss, model.notBoss), ("sameTeam", card.sameTeam, model.sameTeam),
                                ("own", card.own, model.own), ("visible", card.visible, model.visible), ("hidden", card.hidden, model.hidden),
                                ("ranked", card.ranked, model.ranked), ("guarded", card.guarded, model.guarded),
                            ]
                            for (name, wire, fromModel) in compared {
                                XCTAssertEqual(fields.get(name)?.asBoolean, wire, "\(name) of \(kind) \(String(describing: rank)) \(String(describing: team)) \(String(describing: viewer)) \(isPublic)")
                                XCTAssertEqual(wire, fromModel, name)
                            }

                            // A public card is visible without a viewer; a private one only to its owner, whatever the viewer's version.
                            XCTAssertEqual(card.visible, isPublic || viewer?.id == 1)
                            XCTAssertEqual(card.sameTeam, kind == .boss && team == .boss)

                            var tally = ComputedWire.Tally()
                            tally.ticks = Int64(count % 3 - 1)
                            tally.kind = ComputedWire.Tally.KindTag(rawValue: kind.rawValue)!
                            tally.owner = owner
                            tally.viewerOptional = viewer?.withoutVersion()
                            let tallied = try tally.toGesValue()
                            XCTAssertEqual(tallied.asMap!.get("big")?.asBoolean, tally.big, "big")
                            XCTAssertEqual(try ComputedModel.Tally(gesValue: tallied).big, tally.big, "big of the model")
                            count += 1
                        }
                    }
                }
            }
        }
        XCTAssertEqual(count, 216)
    }

    // Aggregates over a List of the element and over an element that is a List, beside a List of the same name in the record
    // and with no elements; models, lazy Records, the value path and wire code give the numbers below.
    func testNestedAggregatesReadTheListOfTheElement() throws {
        let steps = [
            ComputedModel.Step(notes: [3, 4], ticks: [5, 6, 7], active: true, extra: 3, card: .init(notes: [1])),
            ComputedModel.Step(notes: [], ticks: [8], active: false, extra: nil, card: .init(notes: [])),
            ComputedModel.Step(notes: [9], ticks: [], active: false, extra: 0, card: .init(notes: [2, 3])),
        ]
        try assertWorkflow(.init(notes: [1, 2], steps: steps, rows: [[1, 2, 3], [], [9]]), [3, 57, 8, 26, 104, nil, 6, 4, 15])
        try assertWorkflow(.init(notes: [1, 2], steps: [steps[0]], rows: []), [2, 24, 7, 18, 72, 6, 1, 0, 0])
        try assertWorkflow(.init(notes: [1], steps: [], rows: [[]]), [0, 0, 0, 0, 0, 0, 0, 0, 0])
    }

    private func assertWorkflow(_ model: ComputedModel.Workflow, _ expected: [Double?], line: UInt = #line) throws {
        let bound = try Self.handleSet().schema("Workflow").bind()
        let bytes = try GesSchemaValues.encode(bound, model.toStoredValue())
        let value = try GesSchemaValues.decode(bound, bytes).value
        let wire = ComputedWire.Workflow()
        _ = try wire.read(from: bytes)
        let names = ["counted", "summed", "chosen", "ticked", "mixed", "partly", "pooled", "cells", "total"]
        let fromModel: [Double?] = [model.counted, model.summed, model.chosen, model.ticked, model.mixed, model.partly, model.pooled, model.cells, model.total]
        let fromWire: [Double?] = [wire.counted, wire.summed, wire.chosen, wire.ticked, wire.mixed, wire.partly, wire.pooled, wire.cells, wire.total]
        XCTAssertEqual(fromModel, expected, line: line)
        XCTAssertEqual(fromWire, expected, line: line)
        for (name, number) in zip(names, expected) {
            assertNumber(value.asMap!.get(name), number, name, line: line)
            assertNumber(model.toGesValue().asMap!.get(name), number, "\(name) of the lazy Record", line: line)
        }
        XCTAssertEqual(try ComputedModel.Workflow(gesValue: value), model, line: line)
    }

    // Counts and tests with a condition over records, integers, tags and handles; the second check has no score, so its conditions
    // give nothing, and `high` and `exact` compare integers beyond 2^53.
    func testSelectorsCountAndTestTheElementsThatPass() throws {
        let first = try ComputedModel.ProfileHandle(id: 1)
        let second = try ComputedModel.ProfileHandle(id: 2)
        let versioned = try ComputedModel.ProfileHandle(id: 1, version: 7)
        let checks: [ComputedModel.Check] = [.init(score: 6, notes: [1, 4]), .init(score: nil, notes: [9]), .init(score: 3, notes: [2, 3, 1])]
        let levels: [Int64] = [9_007_199_254_740_992, 5, 9_007_199_254_740_993]
        let third: Double = 1.0 / 3.0
        let full = ComputedModel.Checklist(limit: 2, owner: first, open: true, checks: checks, levels: levels, ranks: [.boss, .public, .boss], watchers: [second, versioned])
        try assertChecklist(full, [1, third, 2, 3, 2, 1], [true, false, false, true, false])
        let absent = ComputedModel.Checklist(open: true, checks: [.init(score: 6), .init(score: 9, notes: [5, 5])], levels: [9_007_199_254_740_993], watchers: [first])
        try assertChecklist(absent, [2, 1, 1, 2, 0, 1], [false, false, true, false, true])
        let passing = ComputedModel.Checklist(limit: 4, owner: first, open: true, checks: [.init(score: 5)], levels: [1], ranks: [.private], watchers: [first, second])
        try assertChecklist(passing, [1, 1, 0, 1, 0, 0], [false, true, true, true, false])
        try assertChecklist(.init(limit: 2, owner: first, open: false), [0, nil, 0, 0, 0, 0], [false, true, false, false, true])
    }

    private func assertChecklist(_ model: ComputedModel.Checklist, _ numbers: [Double?], _ tests: [Bool], line: UInt = #line) throws {
        let bound = try Self.handleSet().schema("Checklist").bind()
        let bytes = try GesSchemaValues.encode(bound, model.toStoredValue())
        let value = try GesSchemaValues.decode(bound, bytes).value
        let converted = model.toGesValue()
        let wire = ComputedWire.Checklist()
        _ = try wire.read(from: bytes)
        let counted = ["done", "share", "noted", "opened", "bosses", "high"]
        let modelNumbers: [Double] = [model.done, model.share, model.noted, model.opened, model.bosses, model.high]
        let wireNumbers: [Double] = [wire.done, wire.share, wire.noted, wire.opened, wire.bosses, wire.high]
        for (index, name) in counted.enumerated() {
            let expected: Double? = numbers[index]
            let expectedBits = (expected ?? .nan).bitPattern
            XCTAssertEqual(modelNumbers[index].bitPattern, expectedBits, "\(name) of the model", line: line)
            XCTAssertEqual(wireNumbers[index].bitPattern, expectedBits, "\(name) of the wire record", line: line)
            assertNumber(value.asMap!.get(name), expected, name, line: line)
            assertNumber(converted.asMap!.get(name), expected, "\(name) of the model's value", line: line)
        }
        let tested = ["missing", "scored", "ready", "watched", "exact"]
        let modelTests: [Bool] = [model.missing, model.scored, model.ready, model.watched, model.exact]
        let wireTests: [Bool] = [wire.missing, wire.scored, wire.ready, wire.watched, wire.exact]
        XCTAssertEqual(modelTests, tests, line: line)
        XCTAssertEqual(wireTests, tests, line: line)
        for (index, name) in tested.enumerated() {
            XCTAssertEqual(value.asMap!.get(name), .boolean(tests[index]), name, line: line)
            XCTAssertEqual(converted.asMap!.get(name), .boolean(tests[index]), "\(name) of the model's value", line: line)
        }
        XCTAssertEqual(try ComputedModel.Checklist(gesValue: value), model, line: line)
    }

    // Fields written `integer` are an Int in models where their range lies within Int32 and an Int64 beyond and in wire
    // records, exact beyond 2^53, and equal the values of the runtime; `twice` negates twice, `flat` reads no element and
    // `ratio` reads a required field behind an optional record.
    func testIntegerFieldsGiveExactIntegers() throws {
        let checks: [ComputedModel.Check] = [.init(score: 6, notes: [1, 4]), .init(score: nil, notes: [9]), .init(score: 9, notes: [2, 3, 1])]
        let full = ComputedModel.Totals(checks: checks, bonus: 9, seed: 700, ticks: 9_007_199_254_740_993, lane: .init(width: 60), spare: .init(width: 30))
        let passed = Int64(checks.filter(\.passed).count)
        let points = Int64(checks.reduce(0) { $0 + ($1.passed ? $1.notes.reduce(0, +) : -1) })
        let expected: [Int64?] = [
            passed, 6, points, -700, -673, 9, 100, 2_147_483_647, 2_147_483_648, 9_007_199_254_740_991, 9_007_199_254_740_989, 9_000_000_000_000_000_027, 120, 180,
        ]
        try assertTotals(full, expected, ratio: 0.5, flat: 6)
        let empty = ComputedModel.Totals(seed: -1000, ticks: Int64.min, lane: .init(width: 100))
        let absent: [Int64?] = [0, 0, 0, 3000, nil, 5, 0, -2_147_483_648, 0, -9_007_199_254_740_991, 9_007_199_254_740_992, nil, 150, nil]
        try assertTotals(empty, absent, ratio: nil, flat: 0)
    }

    private func assertTotals(_ model: ComputedModel.Totals, _ expected: [Int64?], ratio: Double?, flat: Double, line: UInt = #line) throws {
        let bound = try Self.handleSet().schema("Totals").bind()
        let bytes = try GesSchemaValues.encode(bound, model.toStoredValue())
        let value = try GesSchemaValues.decode(bound, bytes).value
        let converted = model.toGesValue()
        let wire = ComputedWire.Totals()
        _ = try wire.read(from: bytes)
        let names = ["passed", "noted", "points", "offset", "extra", "kept", "clamped", "top", "over", "safe", "beyond", "wide", "width", "across"]
        let small: [Int?] = [model.passed, model.noted, model.points, model.offset, model.extra, model.kept, model.clamped, model.top]
        let large: [Int64?] = [model.over, model.safe, model.beyond, model.wide]
        let lengths: [Int?] = [model.width, model.across]
        let fromModel: [Int64?] = small.map { $0.map { Int64($0) } } + large + lengths.map { $0.map { Int64($0) } }
        let firstWire: [Int64?] = [wire.passed, wire.noted, wire.points, wire.offset, wire.extra, wire.kept, wire.clamped]
        let lastWire: [Int64?] = [wire.top, wire.over, wire.safe, wire.beyond, wire.wide, wire.width, wire.across]
        XCTAssertEqual(fromModel, expected, "the model", line: line)
        XCTAssertEqual(firstWire + lastWire, expected, "the wire record", line: line)
        for (index, name) in names.enumerated() {
            for field in [value.asMap!.get(name), converted.asMap!.get(name)] {
                XCTAssertEqual(field?.isNothing ?? true, expected[index] == nil, name, line: line)
                if let present = expected[index] { XCTAssertEqual(field?.asInteger, present, name, line: line) }
            }
        }
        XCTAssertEqual(model.ratio, ratio, line: line)
        XCTAssertEqual(wire.ratio, ratio, line: line)
        XCTAssertEqual([model.flat, wire.flat], [flat, flat], line: line)
        XCTAssertEqual([model.twice, wire.twice], [model.passed > 0, model.passed > 0], line: line)
        assertNumber(value.asMap!.get("share"), model.share, "share", line: line)
        assertNumber(value.asMap!.get("mixed"), wire.mixed, "mixed", line: line)
        assertNumber(value.asMap!.get("halfSpare"), model.halfSpare, "halfSpare", line: line)
        XCTAssertEqual(try ComputedModel.Totals(gesValue: value), model, line: line)
    }

    // A model holds values outside the ranges of its schema; its integers then stay within their type rather than trapping.
    func testIntegerFieldsOfAModelOutsideItsRangesDoNotTrap() {
        let model = ComputedModel.Totals(bonus: Int.max, seed: Int.max, ticks: 0, lane: .init(width: Int.max))
        XCTAssertEqual(model.width, 150)
        XCTAssertEqual(model.wide, Int64.max)
        XCTAssertLessThan(model.offset, 0)
        XCTAssertGreaterThan(model.lane.double, 0)
    }

    // A computed field reads one of the elements that stands behind it in the recursive schema.
    func testRecursiveRecordsReadLaterComputedFieldsOfTheirElements() throws {
        let model = ComputedModel.Branch(own: 1, branches: [.init(own: 2, branches: [.init(own: 3), .init(own: 4)]), .init(own: 5)])
        let bound = try Self.handleSet().schema("Branch").bind()
        let bytes = try GesSchemaValues.encode(bound, model.toStoredValue())
        let value = try GesSchemaValues.decode(bound, bytes).value
        let wire = ComputedWire.Branch()
        _ = try wire.read(from: bytes)
        XCTAssertEqual([model.below, model.grand, model.size], [14, 2, 2])
        XCTAssertEqual([wire.below, wire.grand, wire.size], [14, 2, 2])
        XCTAssertEqual(model.branches[0].below, 14)
        XCTAssertEqual(model.toGesValue(), value)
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
        XCTAssertNotNil(reactor.toGesValue().asMap!.get("cells")!.asList[0].asMap!.get("peak"))
        XCTAssertEqual(try ComputedModel.Reactor(gesValue: stored).toGesValue(), reactor.toGesValue())

        var (seen, codes) = try resolve(stored)
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen, ["300W", "330W", "700W"])
        (seen, codes) = try resolve(reactor.toGesValue())
        XCTAssertEqual(seen, [])
        XCTAssertEqual(codes, [GesDiagnosticCodes.runtimeInvalidHandleState])
    }

    // A resolver answers the model itself (specs/HostRuntime.md#model-answers): the host keeps its value with the computed
    // fields as it is, and reads give what the stored value gives.
    func testAResolverAnswersTheModelItself() throws {
        let reactor = Self.reactor(energy: 600, cells: [ComputedModel.Cell(draw: 100), ComputedModel.Cell(draw: 250)])
        var (seen, codes) = try resolve(ModelAnswer(reactor))
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen, ["300W", "330W", "700W"])
        (seen, codes) = try resolve(ModelAnswer(reactor), checks: true)
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen, ["300W", "330W", "700W"])
        XCTAssertEqual(ComputedModel.Reactor.schemaName, "Reactor")
    }

    // The host trusts a model of the right schema; with model checks it checks the model's stored value like a Record.
    func testModelChecksRejectAModelOutsideItsSchema() throws {
        let reactor = Self.reactor(energy: 2_000_000, cells: [])
        var (seen, codes) = try resolve(ModelAnswer(reactor))
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen.first, "1000000W")
        (seen, codes) = try resolve(ModelAnswer(reactor), checks: true)
        XCTAssertEqual(seen, [])
        XCTAssertEqual(codes, [GesDiagnosticCodes.runtimeInvalidHandleState])
    }

    // A model of another schema, or of a schema with the same name and another hash, fails the read.
    func testAModelOfAnotherSchemaFails() throws {
        for answer in [ModelAnswer(ComputedModel.Cell(draw: 100)), ModelAnswer(Impostor())] {
            let (seen, codes) = try resolve(answer)
            XCTAssertEqual(seen, [])
            XCTAssertEqual(codes, [GesDiagnosticCodes.runtimeInvalidHandleState])
        }
    }

    // The model a resolver answers equals, as the host keeps it, the state the host derives from its stored value.
    private static func withoutAbsent(_ value: GesValue, _ optional: String) throws -> GesValue {
        let fields = try XCTUnwrap(value.asMap)
        var keys: [String] = []
        var values: [GesValue] = []
        for index in 0..<fields.length where fields.key(at: index) != optional || !fields.value(at: index).isNothing {
            keys.append(fields.key(at: index))
            values.append(fields.value(at: index))
        }
        return .record(typeName: try XCTUnwrap(value.customTypeName), keys: keys, values: values)
    }

    func testAModelAnswerReadsLikeItsStoredValue() throws {
        var seed: UInt64 = 16

        func next(_ bound: Int) -> Int {
            seed = seed &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
            return Int((seed >> 33) % UInt64(bound))
        }

        for _ in 0..<50 {
            let cells = (0..<next(5)).map { _ in ComputedModel.Cell(draw: Double(next(5000))) }
            let trim: Double? = next(3) == 0 ? nil : Double(next(41) - 20) / 2
            let reactor = ComputedModel.Reactor(
                energy: Double(next(1_000_000)),
                duration: Double(next(60_000)) / 1000,
                boost: Double(next(51)) / 100,
                trim: trim,
                cells: cells,
                ticks: Int64(next(2000) - 1000),
                span: Double(next(10_000)) / 100,
                heading: Double(next(721)) / 2,
                length: Double(next(21)) / 2
            )
            let whole = try resolve(ModelAnswer(reactor), whole: true)
            let stored = try resolve(Answer(reactor.toStoredValue()), whole: true)
            XCTAssertEqual(whole.1, [String]())
            XCTAssertEqual(whole.0, stored.0)
        }
    }

    // Native code passes its own call to a resolver and reads the model it answered.
    func testNativeCodeReadsTheModelOfItsOwnCall() throws {
        let reactor = Self.reactor(energy: 600, cells: [])
        let type = try XCTUnwrap(try Self.handleSet().handleTypes.first { $0.name == "Reactor" })
        var call = GesHandleResolveCall(handle: try GesHandle(typeName: "Reactor", id: .integer(1)), handleType: type)
        try ModelAnswer(reactor).resolve(call)
        XCTAssertEqual(call.model(as: ComputedModel.Reactor.self), reactor)
        XCTAssertNil(call.model(as: ComputedModel.Cell.self))
        call = GesHandleResolveCall(handle: try GesHandle(typeName: "Reactor", id: .integer(1)), handleType: type)
        try Answer(reactor.toStoredValue()).resolve(call)
        XCTAssertNil(call.model(as: ComputedModel.Reactor.self))
    }

    private static func reactor(energy: Double, cells: [ComputedModel.Cell]) -> ComputedModel.Reactor {
        ComputedModel.Reactor(energy: energy, duration: 2, boost: 0.1, cells: cells, ticks: 3, span: 4, heading: 90, length: 2)
    }

    private static func handleSet() throws -> GesSchemaSet {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let source = try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/computed.gess"), encoding: .utf8)
        return try GesSchemaSet(parsing: source + "\nhandle @Reactor of :Reactor with id :Number integer between 0 and 9\n")
    }

    private func resolve(_ state: GesValue) throws -> ([String], [String]) { try resolve(Answer(state)) }

    private func resolve(_ resolver: any GesHandleResolver, checks: Bool = false, whole: Bool = false) throws -> ([String], [String]) {
        let set = try Self.handleSet()
        let script =
            whole
            ? """
            module main
            on Read(reactor as @Reactor) {
              emit Out(value: (reactor as :Reactor) as :Text)
            }
            """
            : """
            module main
            on Read(reactor as @Reactor) {
              emit Out(value: reactor.power as :Text)
              emit Out(value: reactor.boosted as :Text)
              emit Out(value: reactor.cells[:sum cell => cell.peak] as :Text)
            }
            """
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .unknown).addScript(script).compile()
        let seen = Seen()
        let errors = Errors()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(resolver, for: try XCTUnwrap(set.handleTypes.first { $0.name == "Reactor" })).withModelChecks(checks).withRuntimeObserver(errors).build()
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

    private final class ModelAnswer: GesHandleResolver {
        private let model: any GesModel

        init(_ model: any GesModel) { self.model = model }

        func resolve(_ call: GesHandleResolveCall) throws { try call.setState(model) }
    }

    private struct Impostor: GesModel {
        static let schemaName = "Reactor"
        static let schemaHash = ComputedModel.Reactor.schemaHash ^ 1

        init() {}

        init(gesValue: GesValue) {}

        func toGesValue() -> GesValue { .nothing }

        func toStoredValue() -> GesValue { .nothing }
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
