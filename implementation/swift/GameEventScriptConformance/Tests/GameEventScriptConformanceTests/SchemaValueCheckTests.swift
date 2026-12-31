// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// The direct check of a state value (`GesSchemaValueCheck`) accepts exactly the states the document check accepts after
/// printing them and reading them back, and yields the same state (specs/HostRuntime.md#handles): random and mutated Records of
/// every record schema of the generation corpus run through both, the document round trip serving as the oracle. Mirrors the
/// C# `GesSchemaValueCheckTests`.
final class SchemaValueCheckTests: XCTestCase {
    private static let valuesPerSchema = 400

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

    // The sources of a fixture; opencontent.gess and openwire.gess build on the schemas of open.gess.
    private static func sources(_ file: URL) -> [URL] {
        ["opencontent.gess", "openwire.gess"].contains(file.lastPathComponent) ? [file.deletingLastPathComponent().appendingPathComponent("open.gess"), file] : [file]
    }

    func testTheDirectCheckAgreesWithTheDocumentRoundTrip() throws {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../conformance/fixtures/SchemaGeneration").standardized
        let manager = FileManager.default
        var groups: [[URL]] = try manager.contentsOfDirectory(at: root, includingPropertiesForKeys: nil).filter { $0.pathExtension == "gess" }.sorted { $0.path < $1.path }.map(Self.sources)
        for directory in try manager.contentsOfDirectory(at: root, includingPropertiesForKeys: [.isDirectoryKey]).sorted(by: { $0.path < $1.path }) where directory.hasDirectoryPath {
            let files = (manager.enumerator(at: directory, includingPropertiesForKeys: nil)?.allObjects as? [URL] ?? []).filter { $0.pathExtension == "gess" }.sorted { $0.path < $1.path }
            if !files.isEmpty { groups.append(files) }
        }
        var random = Seeded(state: 1601)
        var compared = 0
        var accepted = 0
        var failures: [String] = []
        for group in groups {
            let sources = try group.map { GesSchemaSource(name: $0.lastPathComponent, text: try String(contentsOf: $0, encoding: .utf8)) }
            guard let plain = try? GesSchemaSet(sources: sources) else { continue }
            let declarations = plain.schemas.map(\.declaration).filter { $0.kind == .schema && !$0.isAbstract && !$0.isProjection && !$0.fields.isEmpty }
            let handles = declarations.enumerated().map { "handle @Check\($0.offset) of :\($0.element.name) with id :Number integer between 0 and 9" }.joined(separator: "\n")
            guard let set = try? GesSchemaSet(sources: sources + [GesSchemaSource(name: "checks.gess", text: handles)]) else { continue }
            for index in declarations.indices {
                let type = try XCTUnwrap(set.handleTypes.first { $0.name == "Check\(index)" })
                let declaration = try XCTUnwrap(type.resolved.state)
                // Dependent fields are checked against their anchors only in documents (specs/Schemas.md#dependent-fields).
                var seen: Set<ObjectIdentifier> = []
                if Self.dependent(declaration, &seen) { continue }
                for _ in 0..<Self.valuesPerSchema {
                    let record = Self.mutate(&random, Self.record(&random, declaration, depth: 0), declaration)
                    let expected = Self.roundTrip(type, record)
                    let actual = GesHandleStates.normalized(type, record)
                    compared += 1
                    if expected != nil { accepted += 1 }
                    if !Self.agrees(type, expected, actual), failures.count < 10 {
                        failures.append("\(group[0].lastPathComponent) :\(declaration.name): \(record) → expected \(expected.map { "\($0)" } ?? "(fails)"), got \(actual.map { "\($0)" } ?? "(fails)")")
                    }
                }
            }
        }
        XCTAssertEqual(failures, [])
        XCTAssertGreaterThan(compared, 1000)
        XCTAssertGreaterThan(accepted, compared / 10, "\(accepted) of \(compared) accepted")
        XCTAssertLessThan(accepted, compared - compared / 10, "\(accepted) of \(compared) accepted")
    }

    // The unions, defaults and Lists whose normal form depends on more than the alternative that holds, beside the corpus.
    private static let planSchemas = """
        schema :Leaf as { a: :Number integer between -5 and 5 default 1, b: :Text max 6 optional, twice: :Number computed by a * 2 }
        schema :Twin as { a: :Number integer between -5 and 5 default 2, b: :Text max 6 optional }
        schema :Other as { c: :Boolean, d: :Leaf optional }
        schema :Shape as {
          area: :Box(m), spot: :Disc(m) optional, way: :Poly(m) max 5 optional
          frame: :Box(m) computed by :Box(lower: :Point(x: 0m, y: 0m), upper: :Point(x: 1m, y: 1m))
        }
        schema :Tree as { name: :Text max 4 default 't', kids: :List(:Tree) max 3 depth 3 default [], size: :Number computed by kids[:count] }
        schema :Branch as { name: :Text max 4 default 't', kids: :List(:Branch | :Map) max 3 depth 3 default [] }
        schema :Defaults as {
          base: :Number between -1.5 and 2.5 default 0.5
          copy: :Number between -1.5 and 2.5 default base
          last: :Number between -1.5 and 2.5 default copy
          named: :Text max 8 default 'x'
          leaf: :Leaf default [b: 'q']
          tag: :Tag(#one, #two, #averylongtagname) default #one
          none: :Number | :Nothing
          maybe: :Number optional
          three: :List(:Number integer) exactly 3 default 7
          four: :List(:Number) exactly 4
          wrap: :Number wrapping between 0 and 10 default 0
        }
        schema :Unions as {
          one: :Leaf | :Twin | :Nothing
          two: :Twin | :Leaf | :Text max 3
          lists: :List(:Number | :Leaf | :Map) max 2 | :Leaf | :Map
          mixed: :List(:Leaf | :Twin | :Other) max 4
          entries: :Map(@Plan0 → :Leaf | :Number) max 2 optional
          free: :Map | :Leaf optional
          deep: :List(:List(:Leaf | :Other) max 2 | :Leaf) max 3 optional
          shape: :Box(m) | :Shape | :Number optional
          flags: :Flags(#a, #b) | :Leaf optional
          held: :Leaf | :Map(@Plan0 → :Leaf | :Twin) max 2 optional
          tree: :Map | :Branch optional
        }
        schema :Kinds as {
          big: :Number integer between -9000000000000000000 and 9000000000000000000 optional
          small: :Number between 0.5 and 7.25 optional
          ratio: :Percentage between 0% and 100% optional
          at: :Point(m) {
            x between 0m and 10m
            y between -1m and 1m
          } optional
          go: :Vector optional
          day: :Date between '2026-01-01' and '2026-12-31' optional
          when: :Instant optional
          span: :Duration optional
          bytes: :Bytes max 3 optional
          dice: :Dice max 3 between 1 and 6 optional
          range: :Range optional
          type: :Type optional
          any: :Map optional
          to: @Plan0 optional
        }
        open schema :Grown as { m: :Number integer between -5 and 5 default 3, leaf: :Leaf optional }
        extend schema :Grown with { a: :Leaf | :Twin optional, many: :List(:Grown2 | :Number) max 2 optional, word: :Text max 4 optional }
        open schema :Grown2 as { c: :Boolean default true }
        extend schema :Grown2 with { b: :Number between 0 and 1 optional }
        schema :Holder as { one: :Grown, two: :Grown2 default [c: false], many: :List(:Grown2 | :Leaf) max 3 default [] }
        """

    // Places that take a failure, by themselves, beside a nothing, with details and inside of them, and places that take none.
    private static let failureSchemas = """
        schema :Why as { cell: :Number integer between -5 and 5 default 1, note: :Text max 6 optional, deeper: :Number | :Failure(#one) optional, twice: :Number computed by cell * 2 }
        schema :Taking as {
          one: :Number | :Failure(#one, #two)
          two: :Number | :Nothing | :Failure(#one) with :Why
          any: :Text max 8 | :Failure with :Why optional
          why: :Why | :Failure(#one, #averylongtagname) with :Why optional
          list: :List(:Number | :Failure(#one) with :Why) max 3 optional
          entries: :Map(@Plan0 → :Why | :Failure(#two)) max 2 optional
        }
        schema :Refusing as {
          number: :Number optional
          nothing: :Number | :Nothing
          default: :Text max 8 default 'x'
          union: :Why | :Text max 8 | :Nothing
          single: :Why default [cell: 2]
          list: :List(:Number | :Nothing) max 3 optional
          free: :Map | :Taking optional
          entries: :Map(@Plan0 → :Why | :Nothing) max 2 optional
        }
        schema :Both as { taking: :Taking | :Nothing, refusing: :Refusing optional, all: :List(:Taking | :Refusing | :Failure(#two)) max 3 optional }
        """

    // The walk that checks and normalizes a state at once (GesStatePlan) gives exactly what the full check and normalization
    // after it give, with and without computed fields, and knows a state that does not fit; it leaves few states to them.
    // Mirrors the C# test.
    func testThePlanAgreesWithTheFullCheck() throws {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../conformance/fixtures/SchemaGeneration").standardized
        let files = try FileManager.default.contentsOfDirectory(at: root, includingPropertiesForKeys: nil).filter { $0.pathExtension == "gess" }.sorted { $0.path < $1.path }
        var groups = try files.map { try Self.sources($0).map { GesSchemaSource(name: $0.lastPathComponent, text: try String(contentsOf: $0, encoding: .utf8)) } }
        // The names of the state types repeat, so the first schema of the own set is Plan0.
        groups.append([GesSchemaSource(name: "plan.gess", text: Self.planSchemas)])
        groups.append([GesSchemaSource(name: "failure.gess", text: Self.failureSchemas)])
        var random = Seeded(state: 2212)
        var outcomes = [0, 0, 0, 0]
        var failures: [String] = []
        for (number, sources) in groups.enumerated() {
            let isFailing = number == groups.count - 1
            let own = number >= groups.count - 2
            let names =
                isFailing
                ? ["Why", "Taking", "Refusing", "Both"]
                : own
                    ? ["Leaf", "Twin", "Other", "Shape", "Tree", "Branch", "Defaults", "Unions", "Kinds", "Grown", "Holder"]
                    : try GesSchemaSet(sources: sources).schemas.map(\.declaration).filter { $0.kind == .schema && !$0.isAbstract && !$0.isProjection }.map(\.name)
            let handles = names.enumerated().map { "handle @Plan\($0.offset) of :\($0.element) with id :Number integer between 0 and 9" }.joined(separator: "\n")
            let set: GesSchemaSet
            do { set = try GesSchemaSet(sources: sources + [GesSchemaSource(name: "plans.gess", text: handles)]) } catch {
                XCTAssertFalse(own, "\(error)")
                continue
            }
            for index in names.indices {
                let type = try XCTUnwrap(set.handleTypes.first { $0.name == "Plan\(index)" })
                let declaration = try XCTUnwrap(type.resolved.state)
                let plan = try XCTUnwrap(type.statePlan)
                // A state in normal form and what a script reads of it, of which the next records share parts.
                var earlier: (stored: GesValue, read: GesValue)?
                for _ in 0..<(own ? 6000 : 300) {
                    var record = Self.mutate(&random, Self.record(&random, declaration, depth: 0), declaration)
                    if let earlier, Int.random(in: 0..<3, using: &random) != 0 { record = earlier.stored }
                    for _ in 0..<Int.random(in: 0..<3, using: &random) { record = Self.wild(&random, record, isFailing) }
                    if record.kind != .record || record.customTypeName != declaration.name { continue }
                    for derive in [false, true] {
                        let expected = Self.full(type, record, derive: derive)
                        let (outcome, state) = plan.normalize(record, names: type.names, derive: derive)
                        // Parts of an earlier state need no second look, but change no result.
                        let (sharing, shared) = plan.normalize(record, names: type.names, derive: derive, earlier: earlier)
                        if (outcome == .fails) != (sharing == .fails) && outcome != .unknown && sharing != .unknown || (outcome == .same || outcome == .changed) && (sharing == .same || sharing == .changed) && !Self.same(state, shared),
                            failures.count < 10
                        {
                            failures.append("\(sources[0].name) :\(declaration.name) derive \(derive), earlier \(earlier!.stored): \(record) → \(sharing) \(shared), expected \(outcome) \(state)")
                        }
                        if !derive, failures.count < 10, let failure = try Self.fieldFailure(type, record, earlier?.stored) { failures.append(failure) }
                        let agrees: Bool
                        switch outcome {
                        case .same: agrees = expected.map { Self.same($0, record) && Self.same($0, state) } ?? false
                        case .changed: agrees = expected.map { Self.same($0, state) } ?? false
                        case .fails: agrees = expected == nil
                        case .unknown: agrees = true
                        }
                        outcomes[outcome == .same ? 0 : outcome == .changed ? 1 : outcome == .fails ? 2 : 3] += 1
                        if !agrees, failures.count < 10 {
                            failures.append("\(sources[0].name) :\(declaration.name) derive \(derive): \(record) → \(outcome) \(state), expected \(expected.map { "\($0)" } ?? "(fails)")")
                        }
                    }
                    if let stored = try? GesHandleStates.checked(type, record), let read = try? GesHandleStates.derived(type, record) { earlier = (stored, read) }
                }
            }
        }
        XCTAssertEqual(failures, [])
        let total = outcomes.reduce(0, +)
        for count in outcomes[..<3] { XCTAssertGreaterThan(count, total / 20, "\(outcomes)") }
        XCTAssertLessThan(outcomes[3], total / 10, "\(outcomes)")
    }

    // One value object at several places of a state: each place takes its own choices, also those of the unions inside it.
    func testAValueThatOccursTwiceTakesItsChoicesAtEveryPlace() throws {
        let set = try Self.single(
            """
            schema :Small as { a: :Number }
            schema :Large as { a: :Number, b: :Number default 5 }
            schema :Holder as { item: :Small | :Large | :Map, more: :List(:Small | :Large) max 2 optional }
            schema :State as { first: :Holder | :Nothing, second: :Holder | :Nothing, all: :List(:Holder | :Small) max 4 optional }
            """
        )
        let type = set.handleTypes[0]
        let large = GesValue.map(keys: ["a", "b"], values: [.integer(1), .integer(2)])
        let holder = GesValue.map(keys: ["item", "more"], values: [large, .list([large, large])])
        let state = GesValue.record(typeName: "State", keys: ["first", "second", "all"], values: [holder, holder, .list([holder, holder])])
        let largeText = ":Record(\"Large\", [a: 1, b: 2])"
        let holderText = ":Record(\"Holder\", [item: \(largeText), more: [\(largeText), \(largeText)]])"
        let expected = ":Record(\"State\", [all: [\(holderText), \(holderText)], first: \(holderText), second: \(holderText)])"
        XCTAssertEqual(Self.full(type, state, derive: false)?.description, expected)
        XCTAssertEqual(GesHandleStates.normalized(type, state)?.description, expected)
    }

    // The answer for a value at one place holds for another only at the same depth of its recursive Lists, and for a value of the
    // same kind.
    func testAValueThatOccursTwiceIsCheckedForEachPlace() throws {
        let treeSet = try Self.single("schema :State as { kids: :List(:State | :Map) max 2 depth 3 default [] }")
        let tree = treeSet.handleTypes[0]
        let leaf = GesValue.map(keys: ["kids"], values: [.list([.map(keys: [], values: [])])])
        let node = GesValue.map(keys: ["kids"], values: [.list([leaf])])
        // One level below, the List of the leaf is too deep for a State, so the leaf is a Map there.
        let leafText = ":Record(\"State\", [kids: [:Record(\"State\", [kids: []])]])"
        let nodeText = ":Record(\"State\", [kids: [[kids: [[:]]]]])"
        XCTAssertEqual(Self.full(tree, .record(typeName: "State", keys: ["kids"], values: [.list([leaf, node])]), derive: false)?.description, ":Record(\"State\", [kids: [\(leafText), \(nodeText)]])")
        XCTAssertEqual(Self.full(tree, .record(typeName: "State", keys: ["kids"], values: [.list([node, leaf])]), derive: false)?.description, ":Record(\"State\", [kids: [\(nodeText), \(leafText)]])")

        let words = try Self.single("schema :State as { words: :List(:Text max 4 | :Number) max 2 }")
        XCTAssertNil(Self.full(words.handleTypes[0], .record(typeName: "State", keys: ["words"], values: [.list([.text("one"), try .tag("one")])]), derive: false))
    }

    // A Map stays the alternative that took it, also beside a schema whose fields it lacks (specs/Schemas.md#document-checking).
    func testAMapOfAMapAlternativeStaysAMapBesideASchema() throws {
        let set = try Self.single(
            """
            schema :Leaf as { a: :Number, twice: :Number computed by a * 2 }
            schema :State as { free: :Map | :Leaf, late: :Leaf | :Map, flags: :Flags(#a, #b) | :Leaf, items: :List(:Map | :Leaf) max 4 }
            """
        )
        let type = set.handleTypes[0]
        let free = GesValue.map(keys: ["a"], values: [.integer(1)])
        let other = GesValue.map(keys: ["k"], values: [.integer(1)])
        let flags = GesValue.map(keys: ["a"], values: [.boolean(true)])
        let leaf = GesValue.record(typeName: "Leaf", keys: ["a"], values: [.integer(3)])
        let state = GesValue.record(typeName: "State", keys: ["free", "late", "flags", "items"], values: [free, other, flags, .list([other, leaf, free])])
        let stored = ":Record(\"State\", [flags: [a: true], free: [a: 1], items: [[k: 1], :Record(\"Leaf\", [a: 3]), [a: 1]], late: [k: 1]])"
        let derived = ":Record(\"State\", [flags: [a: true], free: [a: 1], items: [[k: 1], :Record(\"Leaf\", [a: 3, twice: 6]), [a: 1]], late: [k: 1]])"
        XCTAssertEqual(Self.full(type, state, derive: false)?.description, stored)
        XCTAssertEqual(Self.full(type, state, derive: true)?.description, derived)
        XCTAssertEqual(GesHandleStates.normalized(type, state)?.description, stored)
        XCTAssertEqual(try GesHandleStates.derived(type, state).description, derived)
        // The hash of the state as an application holds it is that of the state the host keeps.
        XCTAssertEqual(try GesSchemaValues.contentHash(type, state: XCTUnwrap(GesHandleStates.normalized(type, state))), try GesSchemaValues.contentHash(type, state: state))
    }

    // A List without an element type holds free data like a Map: whatever a document cannot print fails, at every depth.
    func testAFreeListTakesOnlyWhatADocumentPrints() throws {
        let type = try Self.single("schema :State as { items: :List, more: :Map }").handleTypes[0]
        let one = GesValue.integer(1)
        let box = GesBox(GesPoint(x: 0, y: 0), GesPoint(x: 1, y: 1)).value()
        let refused: [GesValue] = [box, .list([box]), .map(keys: ["b"], values: [box]), .record(typeName: "Any", keys: ["b"], values: [box]), .dice([0])]
        for value in refused {
            for state in [Self.freeState([one, value], one), Self.freeState([one], value)] {
                XCTAssertNil(Self.full(type, state, derive: false), state.description)
                XCTAssertNil(GesHandleStates.normalized(type, state), state.description)
            }
        }
        XCTAssertNotNil(Self.full(type, Self.freeState([one, .list([one])], one), derive: false))
    }

    // A part of free data that occurs many times is checked once; checking each occurrence would not end here,
    // and neither would XCTAssertNotNil, which writes the value as text.
    func testSharedFreeDataIsCheckedOnce() throws {
        let type = try Self.single("schema :State as { items: :List, more: :Map }").handleTypes[0]
        let one = GesValue.integer(1)
        var shared = GesValue.list([one])
        for _ in 0..<40 { shared = .list([shared, shared]) }
        XCTAssertTrue(Self.full(type, Self.freeState([shared], one), derive: false) != nil)
        XCTAssertTrue(Self.full(type, Self.freeState([one], shared), derive: false) != nil)
    }

    private static func freeState(_ items: [GesValue], _ more: GesValue) -> GesValue {
        .record(typeName: "State", keys: ["items", "more"], values: [.list(items), .map(keys: ["a"], values: [more])])
    }

    private static func single(_ schemas: String) throws -> GesSchemaSet {
        try GesSchemaSet(sources: [GesSchemaSource(name: "single.gess", text: schemas), GesSchemaSource(name: "handle.gess", text: "handle @State of :State with id :Number integer between 0 and 9")])
    }

    private static func full(_ type: GesHandleType, _ record: GesValue, derive: Bool) -> GesValue? {
        try? GesHandleStates.fullyChecked(type, nil, record, GesHandleStates.Symbol(text: ""), type.resolved.state!, derive: derive)
    }

    // The fields of a commit's row, checked beside those the entry had before, give the normal form of the Record they make.
    private static func fieldFailure(_ type: GesHandleType, _ record: GesValue, _ earlier: GesValue?) throws -> String? {
        let store = GesInternalStore(type: type, source: nil, writable: true)
        let map = record.asMap!
        for index in 0..<map.length where store.fieldIndex(map.key(at: index)) < 0 { return nil }
        var slot = -1
        var fields = [GesValue](repeating: .nothing, count: store.fieldCount)
        if let earlier {
            slot = store.insert(0, try GesHandle(typeName: type.name, id: .integer(1)))
            store.readState(earlier, into: &fields, 0)
            store.write(slot, fields[...], 0, true)
            // Swift gives the stored Record instead of an error, so a check that fails has to show here.
            if full(type, store.record(slot), derive: true) == nil { return "\(type.name): the stored \(store.record(slot)) does not fit" }
            _ = store.state(slot)
        }
        for field in fields.indices {
            let value = map.get(store.fieldName(field)) ?? .nothing
            // No verb writes a failure into a field that takes none.
            let declared = type.resolved.state!.fields.first { $0.name == store.fieldName(field) }
            fields[field] = value.isFailure && declared.map { GesSchemaRules.failureType($0.alternatives) == nil } ?? false ? .nothing : value
        }
        // A row does not tell a field that holds nothing from one that is left out.
        let expected = full(type, store.stateRecord(fields[...]), derive: false)
        let fits = store.normalize(&fields, slot)
        let actual = store.stateRecord(fields[...])
        guard let expected else { return fits ? "\(type.name): the fields of \(record) give \(actual), expected (fails)" : nil }
        // The row drops what holds nothing once more, and computed fields that free data holds.
        var kept = [GesValue](repeating: .nothing, count: store.fieldCount)
        store.readState(expected, into: &kept, 0)
        // What the commit reuses of the entry before changes neither the state a script reads nor the entry's bytes.
        var bytes: Int64 = 0
        if slot >= 0 {
            for field in fields.indices {
                let committed = store.field(slot, field)
                bytes += GesInternalStore.valueBytes(kept[field]) - GesInternalStore.valueBytes(committed) - GesInternalStore.moreBytes(fields[field], than: committed)
            }
        }
        let read = full(type, actual, derive: true)
        if fits, bytes == 0, same(store.stateRecord(kept[...]), actual), read.map({ same($0, store.state(of: actual, slot)) }) ?? false { return nil }
        return "\(type.name): the fields of \(record) give \(fits ? "\(actual)" : "(fails)"), expected \(expected)"
    }

    // Equality in kind, exact number, reason of a failure and key order; geometry values, which equal only themselves, by their shape.
    private static func same(_ left: GesValue, _ right: GesValue) -> Bool {
        if left.kind != right.kind || left.nestingDepth != right.nestingDepth || left.mayHoldHandle != right.mayHoldHandle || left.holdsFailure != right.holdsFailure { return false }
        switch left.kind {
        case .external: return shapeNumbers(left) == shapeNumbers(right)
        case .list: return left.asList.count == right.asList.count && zip(left.asList, right.asList).allSatisfy(same)
        case .map, .record:
            let (a, b) = (left.asMap!, right.asMap!)
            return left.customTypeName == right.customTypeName && a.length == b.length && (0..<a.length).allSatisfy { a.keyValue(at: $0) == b.keyValue(at: $0) && a.key(at: $0) == b.key(at: $0) && same(a.value(at: $0), b.value(at: $0)) }
        default: return left.equalsWithReasons(right)
        }
    }

    // One part at any depth replaced by a value of any kind, dropped, or by a copy of another part.
    private static func wild(_ random: inout Seeded, _ value: GesValue, _ isFailing: Bool) -> GesValue {
        if value.externalValue == nil, Int.random(in: 0..<4, using: &random) != 0 {
            if value.kind == .list, !value.asList.isEmpty {
                var items = value.asList
                let at = Int.random(in: 0..<items.count, using: &random)
                switch Int.random(in: 0..<6, using: &random) {
                case 0: items.remove(at: at)
                case 1: items.append(items[at])
                default: items[at] = wild(&random, items[at], isFailing)
                }
                return .list(items)
            }
            if let map = value.asMap, map.length > 0, !map.hasHandleKeys {
                var keys = (0..<map.length).map { map.key(at: $0) }
                var values = (0..<map.length).map { map.value(at: $0) }
                let at = Int.random(in: 0..<values.count, using: &random)
                switch Int.random(in: 0..<8, using: &random) {
                case 0:
                    keys.remove(at: at)
                    values.remove(at: at)
                case 1: values[at] = values[Int.random(in: 0..<values.count, using: &random)]
                default: values[at] = wild(&random, values[at], isFailing)
                }
                if let name = value.customTypeName, Int.random(in: 0..<12, using: &random) != 0 { return .record(typeName: name, keys: keys, values: values) }
                return .map(keys: keys, values: values)
            }
        }
        if isFailing, value.isFailure, let failure = try? GesValue.failure("one", details: wild(&random, value.failureDetails, true)), !failure.failureDetails.isNothing { return failure }
        switch Int.random(in: 0..<(isFailing ? 36 : 26), using: &random) {
        case 0: return .nothing
        case 1: return .boolean(true)
        case 2: return .integer(Int64.random(in: -9...9, using: &random), unit: value.unit)
        case 3: return .float(Double(Int.random(in: -40...40, using: &random)) / 8, unit: value.unit)
        case 4: return .percentage(Double(Int.random(in: -4...12, using: &random)) / 8)
        case 5: return .integer(Bool.random(using: &random) ? .max : .min)
        case 6: return .float(Double.infinity, unit: value.unit)
        case 7: return .text("text")
        case 8: return .text("äöüß€")
        case 9: return try! .tag("averylongtagname")
        case 10: return try! .tag("one")
        case 11: return .list([])
        case 12: return .list([.integer(1), .integer(2)])
        case 13: return .map(keys: [], values: [])
        case 14: return .map(keys: ["a"], values: [.integer(3)])
        case 15: return .map(keys: ["a", "b"], values: [.boolean(true), .boolean(false)])
        case 16: return .handle(try! GesHandle(typeName: "Plan0", id: .integer(Int64.random(in: 0...10, using: &random))))
        case 17: return .dice([3, 2])
        case 18: return .temporal(.date, 20_500 + Int64.random(in: -400...400, using: &random))
        case 19: return .temporal(.instant, 5)
        case 20: return .durationOf(1, 2, 3)
        case 21: return .record(typeName: "Leaf", keys: ["a"], values: [.integer(4)])
        case 22: return .record(typeName: "Twin", keys: [], values: [])
        case 23: return .float(.nan, unit: value.unit)
        case 24: return .percentage(.nan)
        case 26, 27: return try! .failure("one")
        case 28: return try! .failure("averylongtagname")
        case 29: return try! .failure("other")
        case 30, 31: return try! .failure("one", details: .map(keys: ["cell"], values: [.integer(Int64.random(in: -6...6, using: &random))]))
        case 32: return try! .failure("two", details: .record(typeName: "Why", keys: ["cell", "deeper"], values: [.integer(2), .failure(Bool.random(using: &random) ? "one" : "two")]))
        case 33: return .list([.integer(1), try! .failure("one")])
        case 34: return .map(keys: ["a", "note"], values: [try! .failure("one"), try! .failure("two")])
        case 35: return .record(typeName: "Why", keys: ["cell", "note"], values: [try! .failure("one"), try! .failure("two")])
        default: return .point(x: 1, y: 0.5, unit: .meter)
        }
    }

    // Whether a record reaches a field whose document check depends on another field.
    private static func dependent(_ declaration: GesResolvedDeclaration, _ seen: inout Set<ObjectIdentifier>) -> Bool {
        guard seen.insert(ObjectIdentifier(declaration)).inserted else { return false }
        return declaration.fields.contains { field in field.alternatives.contains { dependent($0, &seen) } }
    }

    private static func dependent(_ type: GesResolvedType, _ seen: inout Set<ObjectIdentifier>) -> Bool {
        if type.anchor != .none || type.kind == .dependent { return true }
        if (type.element ?? []).contains(where: { dependent($0, &seen) }) { return true }
        if let reference = type.reference { return dependent(reference, &seen) }
        return false
    }

    // The check through text that the direct check replaces: the Record printed as a document, read back, checked against its
    // schema and normalized, or nil when any step fails.
    private static func roundTrip(_ type: GesHandleType, _ record: GesValue) -> GesValue? {
        guard let declaration = type.resolved.state, record.kind == .record, record.customTypeName == declaration.name else { return nil }
        do {
            let text = try GesDocument(shapeDocuments(declaration, record, type.declarations)).text()
            let syntax = GesDocumentReader.read(text)
            let value = try GesDocumentReading.read(syntax).0
            let (failure, chosen, _, _) = try GesSchemaDocumentCheck.choosing(syntax, declaration, nil, names: type.names)
            if failure != nil { return nil }
            return try GesSchemaValues.normalizeState(declaration, GesSchemaValues.documentShapes(declaration, value, chosen: chosen), type.declarations, chosen: chosen)
        } catch {
            return nil
        }
    }

    // States compare as the documents they print, which tells what a difference is.
    private static func agrees(_ type: GesHandleType, _ expected: GesValue?, _ actual: GesValue?) -> Bool {
        guard let expected else { return actual == nil }
        guard let actual else { return false }
        return printed(type, expected) == printed(type, actual)
    }

    private static func printed(_ type: GesHandleType, _ state: GesValue) -> String? {
        try? GesDocument(shapeDocuments(type.resolved.state!, state, type.declarations)).text()
    }

    // A Record of the schema whose fields mostly fit it.
    private static func record(_ random: inout Seeded, _ declaration: GesResolvedDeclaration, depth: Int) -> GesValue {
        var keys: [String] = []
        var values: [GesValue] = []
        for field in declaration.fields {
            // A field with a default, an optional one or one that takes Nothing may be left out.
            if !GesSchemaRules.required(field) && Int.random(in: 0..<3, using: &random) == 0 { continue }
            keys.append(field.name)
            values.append(value(&random, field.alternatives[Int.random(in: 0..<field.alternatives.count, using: &random)], depth: depth + 1))
        }
        return .record(typeName: declaration.name, keys: keys, values: values)
    }

    private static func value(_ random: inout Seeded, _ type: GesResolvedType, depth: Int) -> GesValue {
        switch type.kind {
        case .boolean:
            return .boolean(Bool.random(using: &random))
        case .number, .quantity:
            let number = self.number(&random, type.constraints)
            if type.constraints.integer || Int.random(in: 0..<4, using: &random) == 0 { return .integer(Int64(number.rounded()), unit: type.unit) }
            return .float(number, unit: type.unit)
        case .percentage:
            return .percentage(number(&random, type.constraints))
        case .point:
            return .point(x: axis(&random, type, "x"), y: axis(&random, type, "y"), z: axis(&random, type, "z"), unit: type.unit)
        case .vector:
            return .vector(x: axis(&random, type, "x"), y: axis(&random, type, "y"), z: axis(&random, type, "z"), unit: type.unit)
        case .box:
            let lower = GesPoint(x: axis(&random, type, "x"), y: axis(&random, type, "y"), z: axis(&random, type, "z"))
            let upper = GesPoint(x: axis(&random, type, "x"), y: axis(&random, type, "y"), z: axis(&random, type, "z"))
            return Int.random(in: 0..<3, using: &random) == 0 ? .map(keys: ["lower", "upper"], values: [lower.value(unit: type.unit), upper.value(unit: type.unit)]) : GesBox(lower, upper).value(unit: type.unit)
        case .disc:
            let center = GesPoint(x: axis(&random, type, "x"), y: axis(&random, type, "y"))
            let radius = abs(axis(&random, type, "radius"))
            return Int.random(in: 0..<3, using: &random) == 0 ? .map(keys: ["center", "radius"], values: [center.value(unit: type.unit), .float(radius, unit: type.unit)]) : GesDisc(center: center, radius: radius).value(unit: type.unit)
        case .poly:
            let count = Int.random(in: 3...max(3, limit(type, 6)), using: &random)
            let points = (0..<count).map { _ in GesPoint(x: axis(&random, type, "x"), y: axis(&random, type, "y")) }
            return Int.random(in: 0..<3, using: &random) == 0 ? .list(points.map { $0.value(unit: type.unit) }) : GesPoly(points).value(unit: type.unit)
        case .tag:
            let tags = type.tags ?? []
            return (try? GesValue.tag(tags.isEmpty ? "alpha" : tags[Int.random(in: 0..<tags.count, using: &random)])) ?? .nothing
        case .text:
            return .text(String(repeating: "t", count: Int.random(in: 0...limit(type, 8), using: &random)))
        case .bytes:
            return .bytes([UInt8](repeating: 0, count: Int.random(in: 0...limit(type, 4), using: &random)))
        case .list:
            guard let element = type.element, depth <= 4 else { return .list([]) }
            let count = type.exact ? Int(type.max!) : Int.random(in: 0...limit(type, 3), using: &random)
            return .list((0..<count).map { _ in value(&random, element[Int.random(in: 0..<element.count, using: &random)], depth: depth + 1) })
        case .reference:
            guard let reference = type.reference, depth <= 4, reference.kind == .schema, !reference.isAbstract else { return .nothing }
            let record = self.record(&random, reference, depth: depth)
            return Int.random(in: 0..<4, using: &random) == 0 ? .map(record.asMap!.entries.map { ($0.key, $0.value) }) : record
        case .handle:
            return .handle(handle(&random, type.handle!, versioned: type.versioned))
        case .map:
            guard let key = type.handle, let values = type.element else { return .map(keys: ["a"], values: [.integer(1)]) }
            var entries: [GesHandle: GesValue] = [:]
            for _ in 0..<Int.random(in: 0...limit(type, 3), using: &random) {
                entries[handle(&random, key, versioned: false)] = value(&random, values[Int.random(in: 0..<values.count, using: &random)], depth: depth + 1)
            }
            return (try? GesValue.map(keyValues: entries.keys.map { .handle($0) }, values: Array(entries.values))) ?? .nothing
        case .flags:
            let members = (type.tags ?? []).filter { _ in Bool.random(using: &random) }
            return .map(keys: members, values: members.map { _ in .boolean(Bool.random(using: &random)) })
        case .dice:
            return .dice([Int32.random(in: 1...6, using: &random), Int32.random(in: 1...6, using: &random)])
        case .failure:
            let details = type.details.map { Bool.random(using: &random) ? .nothing : value(&random, $0[0], depth: depth + 1) } ?? .nothing
            let reasons = type.tags ?? []
            return try! .failure(reasons.isEmpty ? "alpha" : reasons[Int.random(in: 0..<reasons.count, using: &random)], details: details)
        default:
            return .nothing
        }
    }

    // The type's maximum count, at most the limit.
    private static func limit(_ type: GesResolvedType, _ limit: Int) -> Int { Int(min(type.max ?? Int64(limit), Int64(limit))) }

    private static func handle(_ random: inout Seeded, _ type: GesResolvedHandle, versioned: Bool) -> GesHandle {
        func key(_ key: GesResolvedType) -> GesValue {
            key.kind == .text ? .text("k\(Int.random(in: 0..<4, using: &random))") : .integer(Int64(number(&random, key.constraints).rounded()))
        }

        let owner = (type.root ?? type).versionOwner
        let version: GesValue =
            !versioned ? .nothing : owner.revision != nil ? .integer(Int64.random(in: 1..<9, using: &random)) : .bytes([UInt8](repeating: 0, count: owner.versionKind == .sha1 ? 20 : 32))
        do {
            guard let rootType = type.root else { return try GesHandle(typeName: type.name, id: key(type.id), version: version) }
            let root = try GesHandle(typeName: rootType.name, id: key(rootType.id), version: version.isNothing || type.isKeyed ? .nothing : version)
            let part = type.hasPart ? key(type.id) : .nothing
            return type.isKeyed ? try GesHandle(typeName: type.name, keyedBy: root, part: part, version: version) : try GesHandle(typeName: type.name, attachedTo: root, part: part)
        } catch {
            return try! GesHandle(typeName: "Unknown", id: .integer(1))
        }
    }

    private static func number(_ random: inout Seeded, _ constraints: GesResolvedConstraints) -> Double {
        let lower = constraints.lower.flatMap { $0.isParameter ? nil : Double($0.value.canonical) } ?? -50
        var upper = constraints.upper.flatMap { $0.isParameter ? nil : Double($0.value.canonical) } ?? 50
        if upper - lower > 1e6 { upper = lower + 1e6 }
        let number = lower + Double.random(in: 0..<1, using: &random) * (upper - lower)
        return constraints.integer ? number.rounded() : number
    }

    private static func axis(_ random: inout Seeded, _ type: GesResolvedType, _ axis: String) -> Double {
        guard let axes = type.axes else { return axis == "z" ? 0 : Double(Int.random(in: -5...5, using: &random)) }
        guard let declared = axes.first(where: { $0.axis == axis }) else { return 0 }
        return number(&random, declared.constraints)
    }

    // One change to a Record in most samples: a field dropped, retyped, set to Nothing or out of range, an unknown field added,
    // or the Record renamed or turned into a Map.
    private static func mutate(_ random: inout Seeded, _ record: GesValue, _ declaration: GesResolvedDeclaration) -> GesValue {
        let map = record.asMap!
        var keys = (0..<map.length).map { map.key(at: $0) }
        var values = (0..<map.length).map { map.value(at: $0) }
        let at = keys.isEmpty ? -1 : Int.random(in: 0..<keys.count, using: &random)
        switch Int.random(in: 0..<12, using: &random) {
        case 0 where at >= 0:
            keys.remove(at: at)
            values.remove(at: at)
        case 1 where at >= 0: values[at] = .text("wrong")
        case 2 where at >= 0: values[at] = .nothing
        case 3 where at >= 0: values[at] = .float(.nan, unit: values[at].unit)
        case 4 where at >= 0: values[at] = .integer(1_000_000_000, unit: values[at].unit)
        case 5:
            keys.append("unknownField")
            values.append(.integer(1))
        case 6: return .record(typeName: declaration.name + "Other", keys: keys, values: values)
        case 7: return .map(keys: keys, values: values)
        case 8 where at >= 0: values[at] = nested(&random, values[at])
        default: break
        }
        return .record(typeName: declaration.name, keys: keys, values: values)
    }

    // A change inside a nested Record or List: one field or element dropped to Nothing or retyped.
    private static func nested(_ random: inout Seeded, _ value: GesValue) -> GesValue {
        if value.kind == .list, !value.asList.isEmpty {
            var items = value.asList
            items[Int.random(in: 0..<items.count, using: &random)] = Bool.random(using: &random) ? .nothing : .text("x")
            return .list(items)
        }
        if let map = value.asMap, map.length > 0, value.externalValue == nil {
            let keys = (0..<map.length).map { map.key(at: $0) }
            var values = (0..<map.length).map { map.value(at: $0) }
            values[Int.random(in: 0..<values.count, using: &random)] = Bool.random(using: &random) ? .nothing : .text("x")
            if let name = value.customTypeName { return .record(typeName: name, keys: keys, values: values) }
            return .map(keys: keys, values: values)
        }
        return value
    }

    // The Box, Poly and Disc values of a Record where its schema declares that shape, written as the document forms
    // documentShapes reads back, so that a state prints as a document, as the host printed state
    // answers before it checked them directly; a shape where the schema declares none stays external, which a document cannot print.
    // A map with a key that is no Text stays as it is: it holds no fields, and its keys keep their kind for the check that
    // rejects it.
    private static func shapeDocuments(_ schema: GesResolvedDeclaration, _ value: GesValue, _ declarations: [String: GesResolvedDeclaration]) -> GesValue {
        guard value.externalValue == nil, let map = value.asMap else { return value }
        for index in 0..<map.length where map.keyValue(at: index).valueKind != .text { return value }
        var keys: [String] = []
        var values: [GesValue] = []
        keys.reserveCapacity(map.length)
        values.reserveCapacity(map.length)
        for index in 0..<map.length {
            let key = map.key(at: index)
            let entry = map.value(at: index)
            keys.append(key)
            values.append(schema.fields.first { GesText.scalarEqual($0.name, key) }.map { shapeDocument($0.alternatives, entry, declarations) } ?? entry)
        }
        if let name = value.customTypeName { return .record(typeName: name, keys: keys, values: values) }
        return .map(keys: keys, values: values)
    }

    private static func knows(_ schema: GesResolvedDeclaration, _ map: GesValueMap) -> Bool {
        (0..<map.length).allSatisfy { index in map.keyValue(at: index).valueKind == .text && schema.fields.contains { GesText.scalarEqual($0.name, map.key(at: index)) } }
    }

    private static func shapeDocument(_ alternatives: [GesResolvedType], _ value: GesValue, _ declarations: [String: GesResolvedDeclaration]) -> GesValue {
        if let external = value.externalValue {
            for type in alternatives {
                if let box = external as? GesGeometryLibrary.BoxValue, type.kind == .box {
                    return .map(keys: ["lower", "upper"], values: [box.box.min.value(unit: box.unit), box.box.max.value(unit: box.unit)])
                }
                if let poly = external as? GesGeometryLibrary.PolyValue, type.kind == .poly { return .list(poly.poly.points.map { $0.value(unit: poly.unit) }) }
                if let disc = external as? GesGeometryLibrary.DiscValue, type.kind == .disc {
                    return .map(keys: ["center", "radius"], values: [disc.disc.center.value(unit: disc.unit), .float(disc.disc.radius, unit: disc.unit)])
                }
            }
            return value
        }
        for type in alternatives {
            switch type.kind {
            case .reference:
                guard let reference = type.reference, let fields = value.asMap else { continue }
                var declaration = reference
                // A Map names no schema, so its shapes are those of the first alternative that knows all its fields.
                if value.customTypeName == nil { declaration = alternatives.compactMap(\.reference).first { knows($0, fields) } ?? reference }
                if let name = value.customTypeName, name != reference.name, let named = declarations[name] { declaration = named }
                return shapeDocuments(declaration, value, declarations)
            case .list:
                guard let element = type.element, value.valueKind == .list else { continue }
                return .list(value.asList.map { shapeDocument(element, $0, declarations) })
            case .map:
                guard let element = type.element, value.customTypeName == nil, let entries = value.asMap else { continue }
                var keys: [GesValue] = []
                var shaped: [GesValue] = []
                keys.reserveCapacity(entries.length)
                shaped.reserveCapacity(entries.length)
                for index in 0..<entries.length {
                    keys.append(entries.keyValue(at: index))
                    shaped.append(shapeDocument(element, entries.value(at: index), declarations))
                }
                // The keys are those of a Map, so they stay distinct; should the map fail anyway, the value stays as it is, as in C#.
                return (try? GesValue.map(keyValues: keys, values: shaped)) ?? value
            default:
                continue
            }
        }
        return value
    }
}

// The shape of a geometry value.
private func shapeNumbers(_ value: GesValue) -> [Double] {
    if let box = value.externalValue as? GesGeometryLibrary.BoxValue { return [0, box.box.min.x, box.box.min.y, box.box.min.z, box.box.max.x, box.box.max.y, box.box.max.z] }
    if let disc = value.externalValue as? GesGeometryLibrary.DiscValue { return [1, disc.disc.center.x, disc.disc.center.y, disc.disc.center.z, disc.disc.radius] }
    if let poly = value.externalValue as? GesGeometryLibrary.PolyValue { return [2] + poly.poly.points.flatMap { [$0.x, $0.y, $0.z] } }
    return []
}
