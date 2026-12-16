// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// A game server's sensor message per detection: `Sensed(part, contact)` of conformance/fixtures/SchemaGeneration/sensed.gess,
/// whose contact is a model of 16 fields, built as an eager Record with a checked message (the code generated before lazy
/// message arguments, written out by hand), by the generated `toMessage()` as a lazy Record bound to a held signature, by the
/// hand-written source and message that the generated code follows (a control the generated code must match) and, as a
/// control, by a hand-written external value whose getters convert one field per read. Each message is built and queued,
/// then delivered to a script handler that reads nothing, three fields, every field, or formats the whole contact as text
/// (an external value's text is only its kind, so that row prices nothing). Per message, the allocations of build+queue and
/// of delivery+handler are ratchets, apart from that row; a lazy Record's field reads allocate nothing. Times are printed,
/// not asserted. Mirrors the C# tests (GesSensedMessageBenchmarkTests).
final class GeneratedSensedMessageBenchmarkTests: XCTestCase {
    private static let warmupMessages = 5000
    private static let measuredMessages = 20000

    // Upper bounds of the allocations per message. A benchmark that allocates less lowers its bound in the same change.
    private static let eagerBuildAllocations = 24.0
    private static let externalBuildAllocations = 11.0
    private static let generatedBuildAllocations = 10.0
    private static let preparedBuildAllocations = 11.0
    private static let lazyTextDeliveryAllocations = 24.0
    private static let eagerTextDeliveryAllocations = 22.0
    private static let externalReadThreeDeliveryAllocations = 1.0
    private static let externalReadAllDeliveryAllocations = 8.0

    static let fieldNames = ["family", "class", "part", "time", "bearing", "kind", "strength", "tracked", "change", "range", "position", "elevation", "level", "revision", "label", "target"]

    // The script handlers of Sensed: each binds what it reads, so that every read executes, under a condition that never holds.
    private static let handlers: [(name: String, body: String)] = [
        ("nothing", "if part = \"\" { emit Out(value: 0) }"),
        (
            "3 fields",
            "let bearing be contact.bearing\nlet kind be contact.kind\nlet range be contact.range\n"
                + "if bearing < 0° and kind = #none and range = nothing { emit Out(value: 0) }"
        ),
        (
            "16 fields",
            fieldNames.map { "let f\($0) be contact.\($0)\n" }.joined() + "if " + fieldNames.map { "f\($0) = nothing" }.joined(separator: " and ") + " { emit Out(value: 0) }"
        ),
        ("as :Text", "let text be contact as :Text\nif text = \"\" { emit Out(value: 0) }"),
    ]

    // Contacts as a radar reports them: the eight required fields, and of the optional ones a change, a range, a position,
    // a level and the target for a bot, nothing more for an obstacle.
    static func contacts() throws -> [SensedModel.SensorContact] {
        [
            SensedModel.SensorContact(
                family: .radar,
                class: .search,
                part: "radar",
                time: 12.5,
                bearing: 47.25,
                kind: "bot",
                strength: 0.75,
                tracked: true,
                change: .moved,
                range: 120.5,
                position: GesPoint(x: 30, y: 40),
                level: 18.5,
                target: try SensedModel.TargetHandle(id: 42)
            ),
            SensedModel.SensorContact(
                family: .proximity,
                class: .lidar,
                part: "nose",
                time: 12.5,
                bearing: 310,
                kind: "obstacle",
                strength: 0.25,
                tracked: false,
                range: 8.25,
                elevation: 3.5,
                revision: 7,
                label: "rock"
            ),
        ]
    }

    private enum Form: String {
        case eager = "Eager"
        case generated = "Generated"
        case prepared = "Prepared"
        case external = "External"
    }

    private struct Sample {
        var buildMicroseconds: Double
        var buildAllocations: Double
        var buildBytes: Double
        var deliveryMicroseconds: Double
        var deliveryAllocations: Double
        var deliveryBytes: Double
    }

    func testTheMessageRoundTrips() throws {
        for contact in try Self.contacts() {
            let sensed = SensedModel.Sensed(part: "radar", contact: contact)
            XCTAssertEqual(try SensedModel.Sensed(message: sensed.toMessage()), sensed)
            // An ordinary Record of the contact reads the same record.
            XCTAssertEqual(try SensedModel.Sensed(message: Self.eagerMessage("radar", contact)), sensed)
        }
    }

    // The generated message passes the contact as a lazy Record over a copy: changing the model afterwards changes neither the
    // message nor the record read back, which is the copy.
    func testTheGeneratedMessageHoldsACopy() throws {
        for var contact in try Self.contacts() {
            let expected = contact
            let message = SensedModel.Sensed(part: "radar", contact: contact).toMessage()
            XCTAssertNotNil(message.arguments[1].recordSource)
            contact.time += 1
            contact.label = "changed"
            XCTAssertEqual(try SensedModel.Sensed(message: message).contact, expected)
            XCTAssertEqual(message.arguments[1], expected.toGesValue())
        }
    }

    // Every field a script reads, of every contact: the eager Record, the generated lazy Record and the external value give
    // equal values.
    func testScriptsReadTheSameFieldsFromEveryForm() throws {
        let fields = Self.fieldNames.map { "\($0): contact.\($0)" }.joined(separator: ", ")
        let program = try GesProgramBuilder().addScript("module main\non Sensed(part, contact) { emit Out(sender: part, \(fields)) }").compile()
        for contact in try Self.contacts() {
            let eager = try run(program, Self.eagerMessage("radar", contact))
            let generated = try run(program, SensedModel.Sensed(part: "radar", contact: contact).toMessage())
            let external = try run(program, Self.externalMessage("radar", contact))
            XCTAssertEqual(eager, generated)
            XCTAssertEqual(eager, external)
            XCTAssertEqual(eager.arguments.getAsNumber(5), contact.bearing)
        }
    }

    // The generated lazy contact is the eager Record of the same fields: equal, with the same hash, text and JSON.
    func testTheGeneratedContactIsTheEagerRecord() throws {
        for contact in try Self.contacts() {
            let eager = Self.eagerMessage("radar", contact).arguments[1]
            let lazy = SensedModel.Sensed(part: "radar", contact: contact).toMessage().arguments[1]
            XCTAssertNotNil(lazy.recordSource)
            XCTAssertNil(eager.recordSource)
            XCTAssertEqual(eager.length, lazy.length)
            XCTAssertEqual(eager.hashValue, lazy.hashValue)
            XCTAssertEqual(eager, lazy)
            XCTAssertEqual(eager.toText, lazy.toText)
            XCTAssertEqual(try eager.json(), try lazy.json())
        }
    }

    // The generated message, the hand-written message bound to a held signature and the eager message are one message: equal,
    // with the same hash, text and JSON.
    func testTheGeneratedMessageIsTheEagerMessage() throws {
        for contact in try Self.contacts() {
            let eager = Self.eagerMessage("radar", contact)
            for message in [SensedModel.Sensed(part: "radar", contact: contact).toMessage(), Self.preparedMessage("radar", contact)] {
                XCTAssertNotNil(message.arguments[1].recordSource)
                XCTAssertEqual(eager, message)
                XCTAssertEqual(eager.hashValue, message.hashValue)
                XCTAssertEqual(eager.description, message.description)
                XCTAssertEqual(try eager.json(), try message.json())
            }
        }
    }

    private func run(_ program: GameEventScriptProgram, _ message: GameEventScriptMessage) throws -> GameEventScriptMessage {
        let host = try GameEventScriptHost.makeBuilder().build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let out = Out()
        _ = try host.subscribe(.init(name: "Out", parameters: ["sender"] + Self.fieldNames), handler: out)
        _ = try host.receive(message)
        _ = try host.runToCompletion()
        return try XCTUnwrap(out.messages.last)
    }

    func testSensedMessageCost() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            var samples: [String: Sample] = [:]
            var keys: [String] = []
            // The first pass warms caches and code of every combination; the second one counts, as in the C# tests.
            for pass in 0..<2 {
                for form in [Form.eager, .generated, .prepared, .external] {
                    for (name, body) in Self.handlers {
                        let key = "\(form.rawValue) \(name)"
                        samples[key] = try measure(form, body)
                        if pass == 1 { keys.append(key) }
                    }
                }
            }
            let lines = keys.map { key in
                let sample = samples[key]!
                let label = key.padding(toLength: 19, withPad: " ", startingAt: 0)
                return "\(label): build+queue \(format(sample.buildMicroseconds, 3)) µs, \(format(sample.buildAllocations, 1)) allocations, \(format(sample.buildBytes, 1)) bytes; "
                    + "delivery+handler \(format(sample.deliveryMicroseconds, 3)) µs, \(format(sample.deliveryAllocations, 1)) allocations, \(format(sample.deliveryBytes, 1)) bytes"
            }
            print("Sensed(part, contact) per message (Swift):\n" + lines.joined(separator: "\n"))
            for (name, _) in Self.handlers {
                XCTAssertLessThanOrEqual(samples["Eager \(name)"]!.buildAllocations, Self.eagerBuildAllocations, name)
                XCTAssertLessThanOrEqual(samples["Generated \(name)"]!.buildAllocations, Self.generatedBuildAllocations, name)
                XCTAssertLessThanOrEqual(samples["Prepared \(name)"]!.buildAllocations, Self.preparedBuildAllocations, name)
                XCTAssertLessThanOrEqual(samples["External \(name)"]!.buildAllocations, Self.externalBuildAllocations, name)
            }
            // A lazy contact reads its fields without allocating, and builds its full map once for the text.
            XCTAssertEqual(samples["Generated nothing"]!.deliveryAllocations, 0)
            XCTAssertEqual(samples["Generated 3 fields"]!.deliveryAllocations, 0)
            XCTAssertEqual(samples["Generated 16 fields"]!.deliveryAllocations, 0)
            XCTAssertLessThanOrEqual(samples["Generated as :Text"]!.deliveryAllocations, Self.lazyTextDeliveryAllocations)
            XCTAssertEqual(samples["Prepared nothing"]!.deliveryAllocations, 0)
            XCTAssertEqual(samples["Prepared 3 fields"]!.deliveryAllocations, 0)
            XCTAssertEqual(samples["Prepared 16 fields"]!.deliveryAllocations, 0)
            XCTAssertLessThanOrEqual(samples["Prepared as :Text"]!.deliveryAllocations, Self.lazyTextDeliveryAllocations)
            XCTAssertEqual(samples["Eager nothing"]!.deliveryAllocations, 0)
            XCTAssertEqual(samples["Eager 3 fields"]!.deliveryAllocations, 0)
            XCTAssertEqual(samples["Eager 16 fields"]!.deliveryAllocations, 0)
            XCTAssertLessThanOrEqual(samples["Eager as :Text"]!.deliveryAllocations, Self.eagerTextDeliveryAllocations)
            XCTAssertEqual(samples["External nothing"]!.deliveryAllocations, 0)
            XCTAssertLessThanOrEqual(samples["External 3 fields"]!.deliveryAllocations, Self.externalReadThreeDeliveryAllocations)
            XCTAssertLessThanOrEqual(samples["External 16 fields"]!.deliveryAllocations, Self.externalReadAllDeliveryAllocations)
        #endif
    }

    private func format(_ value: Double, _ digits: Int) -> String {
        let scale = Double([1, 10, 100, 1000][digits])
        return "\((value * scale).rounded() / scale)"
    }

    private func measure(_ form: Form, _ body: String) throws -> Sample {
        let program = try GesProgramBuilder().addScript("module main\non Sensed(part, contact) {\n\(body)\n}").compile()
        let host = try GameEventScriptHost.makeBuilder().build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let out = Out()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: out)
        var contacts = try Self.contacts()
        var build = (nanoseconds: UInt64(0), allocations: UInt64(0), bytes: UInt64(0))
        var delivery = build

        func message(_ round: Int, counted: Bool) throws {
            // Each message differs from the last, as consecutive detections do.
            let index = round % contacts.count
            contacts[index].time = Double(round) * 0.01
            let contact = contacts[index]
            let start = ges_monotonic_nanoseconds()
            XCTAssertTrue(ges_allocation_begin())
            let sent =
                switch form {
                case .eager: Self.eagerMessage(contact.part, contact)
                case .generated: SensedModel.Sensed(part: contact.part, contact: contact).toMessage()
                case .prepared: Self.preparedMessage(contact.part, contact)
                case .external: Self.externalMessage(contact.part, contact)
                }
            _ = try host.receive(sent)
            let built = ges_allocation_end()
            let middle = ges_monotonic_nanoseconds()
            XCTAssertTrue(ges_allocation_begin())
            _ = try host.runToCompletion()
            let delivered = ges_allocation_end()
            let end = ges_monotonic_nanoseconds()
            XCTAssertTrue(built.valid && delivered.valid)
            guard counted else { return }
            build.nanoseconds += middle - start
            build.allocations += built.allocations
            build.bytes += built.bytes
            delivery.nanoseconds += end - middle
            delivery.allocations += delivered.allocations
            delivery.bytes += delivered.bytes
        }

        for round in 0..<Self.warmupMessages { try message(round, counted: false) }
        for round in 0..<Self.measuredMessages { try message(round, counted: true) }
        XCTAssertTrue(out.messages.isEmpty)
        let count = Double(Self.measuredMessages)
        return Sample(
            buildMicroseconds: Double(build.nanoseconds) / count / 1000,
            buildAllocations: Double(build.allocations) / count,
            buildBytes: Double(build.bytes) / count,
            deliveryMicroseconds: Double(delivery.nanoseconds) / count / 1000,
            deliveryAllocations: Double(delivery.allocations) / count,
            deliveryBytes: Double(delivery.bytes) / count
        )
    }

    // The message toMessage() built before lazy message arguments: the contact as an eager Record, the message checked.
    static func eagerMessage(_ part: String, _ contact: SensedModel.SensorContact) -> GameEventScriptMessage {
        // The generated values enum still builds the eager Record, which toGesValue() gave before it gave a lazy one.
        let arguments: [(String, GesValue)] = [("part", .text(part)), ("contact", SensedModel.__GesModelValuesea1004d0a4a4b37b.value(contact, stored: false))]
        return try! GameEventScriptMessage(name: "Sensed", arguments: arguments.map { try! GesMessageArgument(name: $0.0, value: $0.1) }, tags: [])
    }

    // The message type's signature, checked once for every message, as the generated code holds it.
    private static let sensedSignature = try! GesMessageSignature(name: "Sensed", parameters: ["part", "contact"])

    // The message the generated code follows: the lazy contact bound to the held signature with checked (here no) tags, so no
    // name, label or tag is checked per message.
    static func preparedMessage(_ part: String, _ contact: SensedModel.SensorContact) -> GameEventScriptMessage {
        sensedSignature.makeMessage([.text(part), try! .record(ContactSource(contact))], tags: .empty)!
    }

    // A contact as a hand-written lazy Record source, which the generated source follows: an immutable snapshot of the model's
    // fields, taken when the message is built. Numbers and closed tags convert on each read; texts and the open tag are made once with
    // the snapshot, and the Point and the handle, whose values allocate, are built with it, so reads allocate nothing. The
    // shape is shared by every contact.
    private final class ContactSource: GesRecordSource {
        static let contactShape = try! GesRecordShape(
            typeName: "SensorContact",
            fieldNames: GeneratedSensedMessageBenchmarkTests.fieldNames,
            fieldKinds: Array(repeating: .plain, count: 15) + [.handle]
        )
        // The values of the closed tags, made once.
        nonisolated(unsafe) static let tags: [String: GesValue] = Dictionary(
            uniqueKeysWithValues: ["proximity", "radar", "passive", "field", "ultrasonic", "lidar", "search", "tracking", "entered", "left", "moved"].map { ($0, try! GesValue.tag($0)) }
        )

        let presentFieldCount: Int
        private let family: GesValue
        private let klass: GesValue
        private let part: GesValue
        private let time: Double
        private let bearing: Double
        private let kind: GesValue
        private let strength: Double
        private let tracked: Bool
        private let change: GesValue
        private let range: Double?
        private let position: GesValue
        private let elevation: Double?
        private let level: Double?
        private let revision: Int64?
        private let label: GesValue
        private let target: GesValue

        init(_ contact: SensedModel.SensorContact) {
            family = Self.tags[contact.family.rawValue]!
            klass = Self.tags[contact.class.rawValue]!
            part = .text(contact.part)
            time = contact.time
            bearing = contact.bearing
            kind = try! .tag(contact.kind)
            strength = contact.strength
            tracked = contact.tracked
            change = contact.change.map { Self.tags[$0.rawValue]! } ?? .nothing
            range = contact.range
            position = contact.position.map { $0.value(unit: .meter) } ?? .nothing
            elevation = contact.elevation
            level = contact.level
            revision = contact.revision.map { Int64($0) }
            label = contact.label.map { .text($0) } ?? .nothing
            target = contact.target.map { .handle($0.toHandle()) } ?? .nothing
            let optional = [change.isNothing, range == nil, position.isNothing, elevation == nil, level == nil, revision == nil, label.isNothing, target.isNothing]
            presentFieldCount = 8 + optional.filter { !$0 }.count
        }

        var shape: GesRecordShape { Self.contactShape }

        func field(_ index: Int) -> GesValue {
            switch index {
            case 0: family
            case 1: klass
            case 2: part
            case 3: .float(time, unit: .second)
            case 4: .float(bearing, unit: .degree)
            case 5: kind
            case 6: .float(strength)
            case 7: .boolean(tracked)
            case 8: change
            case 9: range.map { .float($0, unit: .meter) } ?? .nothing
            case 10: position
            case 11: elevation.map { .float($0, unit: .degree) } ?? .nothing
            case 12: level.map { .float($0, unit: .decibel) } ?? .nothing
            case 13: revision.map { .integer($0) } ?? .nothing
            case 14: label
            case 15: target
            default: .nothing
            }
        }
    }

    // The message the generated toMessage() builds, with the contact as the hand-written external value.
    static func externalMessage(_ part: String, _ contact: SensedModel.SensorContact) -> GameEventScriptMessage {
        let arguments: [(String, GesValue)] = [("part", .text(part)), ("contact", .external(ContactValue(contact)))]
        return try! GameEventScriptMessage(name: "Sensed", arguments: arguments.map { try! GesMessageArgument(name: $0.0, value: $0.1) }, tags: [])
    }

    // A contact as a hand-written external value: one getter per field that converts the held copy's field on each read.
    private final class ContactValue: GesExternalValue {
        nonisolated(unsafe) static let declaration = try! GesExternalTypeDefinition(
            name: "SensorContact",
            fields: [
                .init(name: "family", kind: .tag), .init(name: "class", kind: .tag), .init(name: "part", kind: .text), .init(name: "time", kind: .float, unit: .second),
                .init(name: "bearing", kind: .float, unit: .degree), .init(name: "kind", kind: .tag), .init(name: "strength", kind: .float), .init(name: "tracked", kind: .boolean),
                .init(name: "change", kind: .tag), .init(name: "range", kind: .float, unit: .meter), .init(name: "position", kind: .point, unit: .meter),
                .init(name: "elevation", kind: .float, unit: .degree), .init(name: "level", kind: .float, unit: .decibel), .init(name: "revision", kind: .float),
                .init(name: "label", kind: .text), .init(name: "target", typeName: "Value"),
            ],
            constructors: []
        )
        let contact: SensedModel.SensorContact

        init(_ contact: SensedModel.SensorContact) { self.contact = contact }

        var definition: GesExternalTypeDefinition { Self.declaration }

        func field(_ name: String) throws -> GesValue? {
            switch name {
            case "family": try .tag(contact.family.rawValue)
            case "class": try .tag(contact.class.rawValue)
            case "part": .text(contact.part)
            case "time": .float(contact.time, unit: .second)
            case "bearing": .float(contact.bearing, unit: .degree)
            case "kind": try .tag(contact.kind)
            case "strength": .float(contact.strength)
            case "tracked": .boolean(contact.tracked)
            case "change": try contact.change.map { try .tag($0.rawValue) }
            case "range": contact.range.map { .float($0, unit: .meter) }
            case "position": contact.position.map { $0.value(unit: .meter) }
            case "elevation": contact.elevation.map { .float($0, unit: .degree) }
            case "level": contact.level.map { .float($0, unit: .decibel) }
            case "revision": contact.revision.map { .integer(Int64($0)) }
            case "label": contact.label.map { .text($0) }
            case "target": contact.target.map { .handle($0.toHandle()) }
            default: nil
            }
        }
    }

    private final class Out: GesNativeMessageHandler {
        var messages: [GameEventScriptMessage] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { messages.append(message) }
    }
}
