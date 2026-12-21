// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Nested model records per tick (artifacts/design/doctrine2-handle-reads-draft.md, R11): the states of
/// conformance/fixtures/SchemaGeneration/contacts.gess, which a resolver answers as generated models with a new revision on every
/// tick, the readings of two 16-field contacts, up to eight passive signals and the contacts of two sweeps, and a bot's view and
/// part view once and then as unchanged. A message `Tick(readings, passive, bot)` reaches script handlers that read one nested
/// field, the count of a List of records, both, format a nested record as text, read both from unchanged answers, reach the
/// contacts through the bot's Map of part handles and the part view's handle and count them or run `:min` over both Lists, one
/// field per element; a message `SweepCompleted(part, contacts)` built from its model reaches a handler that runs the same `:min`
/// over its argument. Per read the time and the allocations are printed; the allocations per tick of each row are ratchets.
/// Mirrors the C# tests (GesHandleStateBenchmarkTests, contacts).
extension GeneratedHandleStateBenchmarkTests {
    // Upper bounds of the allocations per tick by each row. A benchmark that allocates less lowers its bound in the same change.
    // Nested model records and the records of Lists are lazy Records of their own (Doctrine-2 phase A); as eager Records they
    // allocated 30 times for the nested field, 34.8 for the count, 55 as text, 202 for the count and `:min` through the parts
    // and 101 for the message. Before phase B (holders without weak links, `[:count]` and the nesting word without temporary
    // arrays) the rows allocated 19, 15.7, 34.7, 46, 1, 107, 107, 53 and 54 times.
    private static let contactBounds: [String: Double] = [
        "empty handler": 0,
        "empty, handle parameters": 0,
        "nested field": 14,
        "list count": 13,
        "both": 27,
        "nested as :Text": 41,
        "both, unchanged": 0,
        "parts → contacts count": 87,
        "parts → contacts :min": 88,
        "message, empty handler": 45,
        "message :min": 46,
    ]

    private static let contactParameters = "readings as @Readings, passive as @Passive, bot as @Bot"
    private static let emptyBody = "if 1 < 0 { emit Out(value: 0) }"
    private static let minBody =
        "let s be bot.parts['em'].scannerContacts\nlet m be s.contacts[:min c => c.range] default s.previousContacts[:min c => c.range]\nif m = nothing { emit Out(value: 0) }"

    private static func tickHandler(_ body: String) -> String { "on Tick(\(contactParameters)) {\n\(body)\n}" }

    // The rows: the handler, the reference row its reads are measured against, the number of reads, whether the resolver answers
    // unchanged after the first tick and whether the tick sends `SweepCompleted` instead of `Tick`. Each body binds what it
    // reads, so that every read executes, under a condition that never holds.
    private static let contactRows: [(name: String, handler: String, reference: String, reads: Int, frozen: Bool, sweep: Bool)] = [
        ("empty handler", "on Tick(readings, passive, bot) {\n\(emptyBody)\n}", "", 0, false, false),
        ("empty, handle parameters", tickHandler(emptyBody), "empty handler", 0, false, false),
        ("nested field", tickHandler("let r be readings.latestReading.range\nif r = nothing { emit Out(value: 0) }"), "empty, handle parameters", 1, false, false),
        ("list count", tickHandler("let n be passive.signals[:count]\nif n < 0 { emit Out(value: 0) }"), "empty, handle parameters", 1, false, false),
        (
            "both", tickHandler("let r be readings.latestReading.range\nlet n be passive.signals[:count]\nif r = nothing and n < 0 { emit Out(value: 0) }"), "empty, handle parameters", 2, false,
            false
        ),
        ("nested as :Text", tickHandler("let t be readings.latestReading as :Text\nif t = \"\" { emit Out(value: 0) }"), "empty, handle parameters", 1, false, false),
        (
            "both, unchanged", tickHandler("let r be readings.latestReading.range\nlet n be passive.signals[:count]\nif r = nothing and n < 0 { emit Out(value: 0) }"), "empty, handle parameters", 2,
            true, false
        ),
        (
            "parts → contacts count", tickHandler("let n be bot.parts['em'].scannerContacts.contacts[:count]\nif n < 0 { emit Out(value: 0) }"), "empty, handle parameters", 1, false,
            false
        ),
        ("parts → contacts :min", tickHandler(minBody), "empty, handle parameters", 1, false, false),
        ("message, empty handler", "on SweepCompleted(part, contacts) {\n\(emptyBody)\n}", "", 0, false, true),
        ("message :min", "on SweepCompleted(part, contacts) {\nlet m be contacts[:min c => c.range]\nif m = nothing { emit Out(value: 0) }\n}", "message, empty handler", 1, false, true),
    ]

    // Each benchmark read gives what the resolver answered in that tick: the nested field, the count, the text of the nested
    // record, the count and the minimum through the bot's parts, and the minimum of a message's argument.
    func testScriptsReadTheNestedModelValues() throws {
        let (host, resolver, out) = try Self.contactHost(
            """
            module main
            on Tick(\(Self.contactParameters)) {
              let s be bot.parts['em'].scannerContacts
              emit Out(value: [range: readings.latestReading.range, count: passive.signals[:count], text: readings.latestReading as :Text, contacts: s.contacts[:count], least: (s.contacts[:min c => c.range] default s.previousContacts[:min c => c.range]).range, previous: readings.previousReading.tick])
            }
            on SweepCompleted(part, contacts) {
              emit Out(value: contacts[:min c => c.range].range)
            }
            """
        )
        for _ in 1...3 {
            resolver.advance()
            _ = try host.receive(try Self.contactMessage())
            _ = try host.receive(resolver.sweep().toMessage())
            _ = try host.runToCompletion()
            let values = out.messages.map { $0.arguments[0] }
            out.messages.removeAll()
            XCTAssertEqual(values.count, 2)
            guard values.count == 2 else { return }
            let latest = resolver.readings.latestReading!
            XCTAssertEqual(values[0]["range"], .float(latest.range!, unit: .meter))
            XCTAssertEqual(values[0]["count"], .integer(Int64(resolver.passive.signals.count)))
            XCTAssertEqual(values[0]["text"].textValue, latest.toGesValue().toText)
            XCTAssertEqual(values[0]["contacts"], .integer(Int64(resolver.contacts.contacts.count)))
            let least = resolver.contacts.contacts.map { $0.range! }.min()!
            XCTAssertEqual(values[0]["least"], .float(least, unit: .meter))
            XCTAssertEqual(values[0]["previous"], .integer(resolver.readings.previousReading!.tick!))
            XCTAssertEqual(values[1], .float(least, unit: .meter))
        }
    }

    func testNestedModelValueCost() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            var samples: [String: Sample] = [:]
            // The first pass warms caches and code of every row; the second one counts, as in the C# tests.
            for _ in 0..<2 {
                for row in Self.contactRows { samples[row.name] = try measureContacts(row.handler, frozen: row.frozen, sweep: row.sweep) }
            }
            let lines = Self.contactRows.map { row in
                let sample = samples[row.name]!
                let label = row.name.padding(toLength: 24, withPad: " ", startingAt: 0)
                var line = "\(label): \(format(sample.microseconds, 3)) µs, \(format(sample.allocations, 1)) allocations, \(format(sample.bytes, 1)) bytes per tick"
                if row.reads > 0 {
                    let reference = samples[row.reference]!
                    let reads = Double(row.reads)
                    line +=
                        "; per read \(format((sample.microseconds - reference.microseconds) / reads, 3)) µs, \(format((sample.allocations - reference.allocations) / reads, 1)) allocations, \(format((sample.bytes - reference.bytes) / reads, 1)) bytes"
                }
                return line
            }
            print("Nested model values per tick (Swift):\n" + lines.joined(separator: "\n"))
            for row in Self.contactRows { AllocationBounds.check(samples[row.name]!.allocations, Self.contactBounds[row.name]!, row.name) }
        #endif
    }

    // Upper bounds of the allocations of one eager build of each row: the stored value of a generated model, which stays an
    // eager Record with eager nested records (specs/Schemas.md#lazy-model-values), as a store keeps it. Generated code lists the
    // fields in canonical order and the runtime takes such keys without sorting or an array of entries (Doctrine-2 phase C);
    // sorted, the rows allocated 12, 31, 202 and 11 times in five to twelve times the time.
    private static let eagerBounds: [String: Double] = [
        "contact": 5,
        "readings": 12,
        "contacts": 86,
        "scanner state": 3,
    ]

    // The eager rows: one 16-field contact, the readings with two of them, the contacts of two sweeps with eight each and the
    // 19-field scanner state of scanner.gess.
    func testEagerModelValueCost() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let resolver = try ContactResolver()
            resolver.advance()
            let scanner = try Resolver()
            scanner.advance()
            let rows: [(name: String, build: () -> GesValue)] = [
                ("contact", { resolver.readings.latestReading!.toStoredValue() }),
                ("readings", { resolver.readings.toStoredValue() }),
                ("contacts", { resolver.contacts.toStoredValue() }),
                ("scanner state", { scanner.scannerState.toStoredValue() }),
            ]
            var samples: [String: Sample] = [:]
            for _ in 0..<2 {
                for row in rows { samples[row.name] = measureEager(row.build) }
            }
            let lines = rows.map { row in
                let sample = samples[row.name]!
                return "\(row.name.padding(toLength: 14, withPad: " ", startingAt: 0)): \(format(sample.microseconds, 3)) µs, \(format(sample.allocations, 1)) allocations, \(format(sample.bytes, 1)) bytes"
            }
            print("Eager model values per build (Swift):\n" + lines.joined(separator: "\n"))
            for row in rows { AllocationBounds.check(samples[row.name]!.allocations, Self.eagerBounds[row.name]!, row.name) }
        #endif
    }

    private func measureEager(_ build: () -> GesValue) -> Sample {
        let warmup = 20000
        let measured = 100_000
        var keep = 0
        for _ in 0..<warmup { keep += build().length }
        var total = (nanoseconds: UInt64(0), allocations: UInt64(0), bytes: UInt64(0))
        // Counted in blocks, so that the counter's own cost stays out of the time.
        for _ in 0..<(measured / 1000) {
            let start = ges_monotonic_nanoseconds()
            XCTAssertTrue(ges_allocation_begin())
            for _ in 0..<1000 { keep += build().length }
            let sample = ges_allocation_end()
            let end = ges_monotonic_nanoseconds()
            XCTAssertTrue(sample.valid)
            total.nanoseconds += end - start
            total.allocations += sample.allocations
            total.bytes += sample.bytes
        }
        XCTAssertGreaterThan(keep, 0)
        let count = Double(measured)
        return Sample(microseconds: Double(total.nanoseconds) / count / 1000, allocations: Double(total.allocations) / count, bytes: Double(total.bytes) / count)
    }

    private func measureContacts(_ handler: String, frozen: Bool, sweep: Bool) throws -> Sample {
        let (host, resolver, out) = try Self.contactHost("module main\n" + handler + "\n")
        resolver.frozen = frozen
        var total = (nanoseconds: UInt64(0), allocations: UInt64(0), bytes: UInt64(0))

        func tick(counted: Bool) throws {
            resolver.advance()
            let message = sweep ? nil : try Self.contactMessage()
            let start = ges_monotonic_nanoseconds()
            XCTAssertTrue(ges_allocation_begin())
            // A game server builds the sweep's message from its model when it sends it.
            _ = try host.receive(message ?? resolver.sweep().toMessage())
            _ = try host.runToCompletion()
            let sample = ges_allocation_end()
            let end = ges_monotonic_nanoseconds()
            XCTAssertTrue(sample.valid)
            guard counted else { return }
            total.nanoseconds += end - start
            total.allocations += sample.allocations
            total.bytes += sample.bytes
        }

        for _ in 0..<Self.warmupTicks { try tick(counted: false) }
        for _ in 0..<Self.measuredTicks { try tick(counted: true) }
        XCTAssertTrue(out.messages.isEmpty)
        let ticks = Double(Self.measuredTicks)
        return Sample(microseconds: Double(total.nanoseconds) / ticks / 1000, allocations: Double(total.allocations) / ticks, bytes: Double(total.bytes) / ticks)
    }

    // The fixture's schema set, read anew for every host; the host keeps working after the set is dropped.
    static func contactSet() throws -> GesSchemaSet {
        let fixture = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../conformance/fixtures/SchemaGeneration/contacts.gess").standardizedFileURL
        return try GesSchemaSet(parsing: String(contentsOf: fixture, encoding: .utf8))
    }

    // A ready host that loads the script with the fixture's handle types, every type with a state resolved by one resolver.
    static func contactHost(_ script: String) throws -> (GameEventScriptHost, ContactResolver, Out) {
        let set = try contactSet()
        let resolver = try ContactResolver()
        let builder = GameEventScriptHost.makeBuilder()
        for type in set.handleTypes where type.hasState { try builder.withHandleResolver(resolver, for: type) }
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .unknown).addScript(script).compile()
        let host = try builder.build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let out = Out()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: out)
        return (host, resolver, out)
    }

    // The tick's message: the bot's handles, without versions, as a game server sends them. No model names the readings',
    // signals', part view's or bot view's own types, so the generated code has no handle structs of them.
    static func contactMessage() throws -> GameEventScriptMessage {
        let entity = try ContactsModel.EntityHandle(id: 1).toHandle()
        return try GameEventScriptMessage(
            name: "Tick",
            arguments: [
                try GesMessageArgument(name: "readings", value: .handle(try GesHandle(typeName: "Readings", keyedBy: entity, part: .integer(3)))),
                try GesMessageArgument(name: "passive", value: .handle(try GesHandle(typeName: "Passive", keyedBy: entity, part: .integer(4)))),
                try GesMessageArgument(name: "bot", value: .handle(try GesHandle(typeName: "Bot", keyedBy: entity))),
            ],
            tags: []
        )
    }

    /// Answers the readings, the signals and the scanner contacts with the tick's content and the tick as their revision,
    /// unchanged when the asker holds it; the bot view and the part view with revision 1, then unchanged. A game system keeps one
    /// model per state and changes its fields every tick; frozen, it keeps the first tick's content.
    final class ContactResolver: GesHandleResolver {
        private(set) var tick: Int64 = 0
        private var revision: GesValue = .integer(0)
        var frozen = false
        private(set) var readings: ContactsModel.ScannerReadings
        private(set) var passive = ContactsModel.PassiveSignals()
        private(set) var contacts: ContactsModel.ScannerContacts
        let bot: ContactsModel.BotView
        let part: ContactsModel.PartView

        init() throws {
            let entity = try ContactsModel.EntityHandle(id: 1)
            readings = ContactsModel.ScannerReadings(latestReading: try Self.contact(0), previousReading: try Self.contact(1))
            contacts = ContactsModel.ScannerContacts(contacts: try (0..<8).map { try Self.contact($0) }, previousContacts: try (8..<16).map { try Self.contact($0) })
            let partHandle = GesValue.handle(try GesHandle(typeName: "Part", keyedBy: entity.toHandle(), part: .integer(3)))
            bot = ContactsModel.BotView(parts: GesDataMap(value: .map([("em", partHandle), ("radar", partHandle)]))!)
            part = ContactsModel.PartView(key: "radar", scannerContacts: try ContactsModel.ScannerContactsHandle(root: entity, part: 3))
        }

        private static func contact(_ seed: Int64) throws -> ContactsModel.SensorContact {
            ContactsModel.SensorContact(
                range: Double(10 + seed),
                bearing: 20,
                elevation: 1,
                speed: 3,
                heading: 90,
                size: 2,
                strength: 0.5,
                confidence: 0.9,
                age: 0.1,
                tick: seed,
                count: 1,
                position: GesPoint(x: Double(seed), y: 2),
                velocity: GesPoint(x: 1, y: 0),
                kind: .bot,
                friendly: false,
                target: try ContactsModel.EntityHandle(id: seed % 64)
            )
        }

        /// The sweep's message: the contacts of the last sweep.
        func sweep() -> ContactsModel.SweepCompleted { ContactsModel.SweepCompleted(part: "radar", contacts: contacts.contacts) }

        /// The next tick: new content for the readings, the signals and the contacts.
        func advance() {
            if frozen && tick > 0 { return }
            tick += 1
            revision = .integer(tick)
            readings.previousReading!.range = readings.latestReading!.range
            readings.previousReading!.tick = readings.latestReading!.tick
            readings.latestReading!.range = Double(tick * 7 % 500)
            readings.latestReading!.bearing = Double(tick % 360)
            readings.latestReading!.tick = tick
            readings.latestReading!.position = GesPoint(x: Double(tick % 100), y: 1)
            let count = Int(tick % 9)
            while passive.signals.count > count { passive.signals.removeLast() }
            while passive.signals.count < count { passive.signals.append(ContactsModel.SensorSignal(bearing: Double(passive.signals.count * 40), strength: 0.5, kind: .projectile)) }
            if count > 0 { passive.signals[0].bearing = Double(tick % 360) }
            for index in contacts.contacts.indices { contacts.contacts[index].range = Double((tick * 13 + Int64(index) * 37) % 900) }
        }

        func resolve(_ call: GesHandleResolveCall) throws {
            let held = call.heldVersion
            switch call.handle.typeName {
            case "Bot" where held.integerValue == 1, "Part" where held.integerValue == 1:
                try call.setUnchanged()
            case "Readings" where held.integerValue == tick, "Passive" where held.integerValue == tick, "ScannerContacts" where held.integerValue == tick:
                try call.setUnchanged()
            case "Readings":
                try call.setState(readings, version: revision)
            case "Passive":
                try call.setState(passive, version: revision)
            case "ScannerContacts":
                try call.setState(contacts, version: revision)
            case "Bot":
                try call.setState(bot, version: .integer(1))
            default:
                try call.setState(part, version: .integer(1))
            }
        }
    }
}
