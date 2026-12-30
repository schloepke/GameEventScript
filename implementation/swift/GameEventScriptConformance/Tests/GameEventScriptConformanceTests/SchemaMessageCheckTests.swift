// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import Foundation
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// The message check (specs/Schemas.md#message-check) against the encoder as its oracle: random valid and broken messages over the
/// messages and record schemas of the generation corpus and over a set of its own. What a message gives is owned by the shared
/// corpus (api/message-check.md); allocation, limits and untrusted values are checked here. Mirrors the C#
/// `GesSchemaMessageCheckTests`.
final class SchemaMessageCheckTests: XCTestCase {
    // The types and combinations that the generation corpus holds rarely or not at all.
    private static let ownSchemas = """
        parameter reach: :Quantity(m)
        parameter share: :Percentage
        tags :Mood as (#calm, #angry, #averylongtagname)
        schema :State as { n: :Number integer between 0 and 9 }
        handle @Bot of :State with id :Number integer between 0 and 9 versioned by revision max 100
        handle @File of :State with id :Text max 4 versioned by hash(#ges)
        handle @Old of :State with id :Text max 4 versioned by hash(#sha1)
        handle @Slot of :State attached to @Bot with part :Number integer between 0 and 3
        handle @Log of :State keyed by @Bot with part :Text max 2 versioned by revision
        handle @Many with id :List(:Number integer between 0 and 9) max 3
        schema :Leaf as { a: :Number integer between -5 and 5 default 1, b: :Text max 6 optional }
        schema :Twin as { a: :Number integer between -9 and 5 default 2, c: :Boolean optional }
        schema :Inner as { one: :Leaf | :Twin, deep: :Leaf | :Twin | :Nothing }
        schema :Outer as { one: :Inner | :Leaf, two: :Inner | :Twin | :Flags(#a, #c) }
        schema :Chain as {
          last: :Number between -1.5 and 2.5 default copy
          copy: :Number between -1.5 and 2.5 default base
          base: :Number between -1.5 and 2.5
          word: :Text max 3 default other
          other: :Text max 3
        }
        schema :Tree as { name: :Text max 4, kids: :List(:Tree) max 3 depth 3 }
        schema :Branch as { kids: :List(:Branch | word: :Text max 3 | :Number integer between 0 and 9) max 3 depth 2 }
        schema :Fixed as { three: :List(:Number integer between 0 and 9) exactly 3 default 7, two: :List(:Leaf | :Number between 0 and 1) exactly 2 }
        open schema :Grown as { m: :Number integer between -5 and 5 default 3, leaf: :Leaf optional }
        schema :Why as { cell: :Number integer between 0 and 5, note: :Text max 2 optional }
        message Numbers(
          turn: :Quantity(°) wrapping between 0° and 360° step 0.5°, cycle: :Number integer wrapping between -10 and 10,
          wide: :Number integer between -9000000000000000000 and 9000000000000000000, all: :Number integer, plain: :Number,
          steps: :Number between 0 and 1125899906842624 step 1, fine: :Number between -1 and 1 step 0.000000000000001 optional,
          near: :Number wrapping between 0 and 1 step 0.000000000000001, far: :Quantity(m) between 0m and reach step 0.5m,
          part: :Percentage between 0% and share, tiny: :Number between 0.1 and 0.3)
        message Kinds(
          on: :Boolean, mood: :Mood, tag: :Tag max 8, text: :Text max 5, bytes: :Bytes max 3, flags: :Flags(#a, #b), dice: :Dice max 3 between 2 and 6,
          at: :Point(m) {
            x between 0m and 10m
            y between -1m and 1m step 0.5m
          }, go: :Vector, any: :Dice max 2)
        message Times(day: :Date between '2026-01-01' and '2026-12-31', at: :Time, now: :Instant, span: :Duration, exact: :Duration exact between 'PT0S' and 'PT1H', calendar: :Duration calendar)
        message Handles(bot: @Bot, pin: @Bot~, file: @File~, old: @Old~, slot: @Slot, slots: @Slot~, log: @Log~, many: @Many,
          map: :Map(@Bot → :Leaf | :Twin) max 2, either: :Map(@Bot → :Number) max 2 | :Leaf | @File | :Boolean)
        message Unions(one: :Outer, two: :List(:List(:Leaf | :Text max 3) max 2 | :Number integer between 0 and 9 | :Quantity(m) | :Quantity(kg)) max 3, three: :Inner | :Outer, four: :Leaf | @Bot,
          five: :Grown | :Leaf optional, six: :Mood | :Flags(#a) | :Bytes max 2)
        message Trees(tree: :Tree, branch: :Branch, chain: :Chain, fixed: :Fixed, grown: :Grown)
        message Reasons(one: :Number integer between 0 and 9 | :Failure(#one, #two), two: :Leaf | :Nothing | :Failure(#one) with :Why, list: :List(:Boolean | :Failure(#one) with :Why) max 2 optional)
        message Args(first: :Number integer between 0 and 9, _ second: :Text max 3 optional, third: :Quantity(m) between 0m and 9m default 2m, _ fourth: :Boolean, fifth: :List(:Number integer between 0 and 9) max 3 default []) tags (#fast, #slow)
        messages All as (Numbers, Kinds, Times, Handles, Unions, Trees, Reasons, Args)
        messages Framed(tick: :Number integer between 0 and 9 default 3, _ who: :Text max 2, notes: :List(:Leaf) max 2 optional) as (Args, Reasons)
        """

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

        // Whether an event of the given chance happens.
        mutating func happens(_ chance: Double) -> Bool { Double.random(in: 0..<1, using: &self) < chance }

        mutating func below(_ limit: Int) -> Int { Int.random(in: 0..<limit, using: &self) }
    }

    private static func groups() throws -> [[GesSchemaSource]] {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../conformance/fixtures/SchemaGeneration").standardized
        let files = try FileManager.default.contentsOfDirectory(at: root, includingPropertiesForKeys: nil).filter { $0.pathExtension == "gess" }.sorted { $0.path < $1.path }
        return [[GesSchemaSource(name: "own.gess", text: ownSchemas)]]
            + (try files.map { file in
                let isBuilt = ["opencontent.gess", "openwire.gess"].contains(file.lastPathComponent)
                return try (isBuilt ? [root.appendingPathComponent("open.gess"), file] : [file]).map { GesSchemaSource(name: $0.lastPathComponent, text: try String(contentsOf: $0, encoding: .utf8)) }
            })
    }

    // A set beside messages that carry each of its record schemas alone, in a List and beside other alternatives.
    private static func parse(_ sources: [GesSchemaSource]) throws -> GesSchemaSet {
        let plain = try GesSchemaSet(sources: sources)
        let names = plain.schemas.filter { $0.kind == .schema && !$0.isAbstract && $0.source == nil }.map(\.name)
        let messages = names.enumerated().map { "message Carried\($0.offset)(value: :\($0.element), list: :List(:\($0.element) | :Number) max 3 optional, either: :Text max 4 | :\($0.element) optional)" }
        return (try? GesSchemaSet(sources: sources + [GesSchemaSource(name: "carried.gess", text: messages.joined(separator: "\n"))])) ?? plain
    }

    private static func parameters(_ schema: GesSchema) throws -> GesSchemaParameters {
        let parameters = GesSchemaParameters()
        for parameter in schema.parameters {
            if parameter.kind == .percentage { try parameters.with(parameter.name, literal: "50%") } else { parameters.with(parameter.name, Int64(1000), unit: parameter.unit) }
        }
        return parameters
    }

    // For a message with a wire form the list is empty exactly when the completed message encodes; otherwise its first issue about
    // a value is the error of encoding.
    func testTheCheckAgreesWithEncoding() throws {
        var random = Seeded(state: 4711)
        var failures: [String] = []
        var codes: [String: Int] = [:]
        var valid = 0
        var broken = 0
        var incomplete = 0
        for sources in try Self.groups() {
            let set = try Self.parse(sources)
            for schema in set.schemas where schema.kind != .schema {
                let parameters = try Self.parameters(schema)
                // Free data and Lists without a maximum have no wire form; such messages are only checked.
                let bound = (try? schema.bind(parameters: parameters)).flatMap { $0.maxByteCount < 1 << 22 ? $0 : nil }
                for sample in 0..<(sources[0].name == "own.gess" ? 4000 : 300) {
                    let message = try Self.message(&random, schema, sample % 3 == 0 ? 0 : sample % 3 == 1 ? 0.03 : 0.2)
                    let issues = try GesSchemaValues.checkMessage(schema, message, parameters: parameters)
                    for issue in issues {
                        codes[issue.code, default: 0] += 1
                        if issue.detail.isEmpty || Self.pathlike(issue.place) != issue.path { failures.append("\(schema.name): \(issue), path \(issue.path)") }
                    }

                    let completed: GameEventScriptMessage
                    do { completed = try GesSchemaValues.completeMessage(schema, message) } catch is GesWireError {
                        incomplete += 1
                        if issues.isEmpty { failures.append("\(schema.name): \(message) misses arguments, but has no issue") }
                        continue
                    }

                    if issues != (try GesSchemaValues.checkMessage(schema, completed, parameters: parameters)) { failures.append("\(schema.name): \(message) and \(completed) have other issues") }
                    guard let bound else { continue }
                    var expected: String?
                    do {
                        _ = try GesSchemaValues.encode(bound, .message(completed))
                        valid += 1
                    } catch let error as GesWireError {
                        expected = "\(error.code) at '\(error.path)'"
                        broken += 1
                    }
                    let actual = issues.first.map { "\($0.code) at '\($0.path)'" }
                    if expected != actual { failures.append("\(schema.name): \(message) → \(actual ?? "(fits)"), expected \(expected ?? "(fits)")") }
                }
            }
        }

        XCTAssertEqual(Array(failures.prefix(12)), [])
        let summary = "\(valid) valid, \(broken) broken, \(incomplete) incomplete; \(codes)"
        XCTAssertGreaterThan(valid, 5000, summary)
        XCTAssertGreaterThan(broken, 5000, summary)
        XCTAssertGreaterThan(incomplete, 500, summary)
        for code in [
            GesWireError.missingField, GesWireError.nothingValue, GesWireError.typeMismatch, GesWireError.outOfRange, GesWireError.notRepresentable, GesWireError.unknownTag, GesWireError.tooLong,
            GesWireError.tooShort, GesWireError.tooDeep, GesWireError.missingVersion, GesWireError.unresolvedRef, GesWireError.invalidText,
        ] {
            XCTAssertGreaterThan(codes[code] ?? 0, 10, code + ": " + summary)
        }
    }

    // The place without its indexes.
    private static func pathlike(_ place: String) -> String { place.replacingOccurrences(of: "\\[[0-9]+\\]", with: "[]", options: .regularExpression) }

    // A message of the schema whose parts each break with the given chance.
    private static func message(_ random: inout Seeded, _ schema: GesSchema, _ chance: Double) throws -> GameEventScriptMessage {
        let isEnvelope = schema.kind == .messages && !schema.fields.isEmpty
        if schema.kind == .messages && !isEnvelope { return try message(&random, schema.members.randomElement(using: &random)!, chance) }
        var arguments: [GesMessageArgument] = []
        for field in schema.declaration.fields {
            if (field.defaultValue != nil || field.marker == .optional) && random.below(4) == 0 { continue }
            let isLeftOut = field.marker == .optional && random.below(4) == 0
            arguments.append(try GesMessageArgument(name: field.unlabeled ? "_" : field.name, value: isLeftOut ? .nothing : value(&random, field.alternatives, chance, 0)))
        }
        if isEnvelope { arguments.append(try GesMessageArgument(name: "message", value: .message(try message(&random, schema.members.randomElement(using: &random)!, chance)))) }
        if !arguments.isEmpty && random.happens(chance) {
            let at = random.below(arguments.count)
            switch random.below(4) {
            case 0: arguments.remove(at: at)
            case 1: arguments[at] = try GesMessageArgument(name: "unknown", value: arguments[at].value)
            case 2: arguments.append(try GesMessageArgument(name: "_", value: arguments[at].value))
            default: arguments.swapAt(at, random.below(arguments.count))
            }
        }
        var tags = schema.tags.filter { _ in random.below(2) == 0 }
        if random.happens(chance / 4) { tags.append("odd") }
        return try GameEventScriptMessage(name: random.happens(chance / 10) ? "Other" : schema.name, arguments: arguments, tags: tags)
    }

    private static func value(_ random: inout Seeded, _ alternatives: [GesResolvedType], _ chance: Double, _ depth: Int) throws -> GesValue {
        random.happens(chance) ? try junk(&random) : try value(&random, alternatives.randomElement(using: &random)!, chance, depth)
    }

    private static func junk(_ random: inout Seeded) throws -> GesValue {
        switch random.below(22) {
        case 0, 1: return .nothing
        case 2: return .integer(Int64(random.below(40) - 20))
        case 3: return .float(Double.random(in: -10..<10, using: &random))
        case 4: return .text("junk")
        case 5: return try .tag("junk")
        case 6: return .boolean(true)
        case 7: return .list([.integer(1), .nothing])
        case 8: return .map(keys: [], values: [])
        case 9: return .map(keys: ["a"], values: [.integer(Int64(random.below(40) - 20))])
        case 10: return .map(keys: ["a", "zz"], values: [.boolean(true), .integer(1)])
        case 11: return .record(typeName: "Leaf", keys: ["a", "zz"], values: [.integer(Int64(random.below(18) - 9)), .integer(1)])
        case 12: return try .failure("one", details: random.below(2) == 0 ? .nothing : .map(keys: ["cell"], values: [.integer(Int64(random.below(9)))]))
        case 13: return try .failure("strange")
        case 14: return .dice([1, 2, 3, 4])
        case 15: return .handle(try GesHandle(typeName: "Bot", id: .integer(Int64(random.below(12))), version: .integer(3)))
        case 16: return try .map(keyValues: [.handle(try GesHandle(typeName: "Bot", id: .integer(1))), .text("a")], values: [.integer(1), .integer(1)])
        case 17: return GesBox(GesPoint(x: 0, y: 0), GesPoint(x: 1, y: 1, z: 1)).value(unit: .meter)
        case 18: return .percentage(0.25)
        case 19: return .float(.infinity)
        case 20: return .point(x: 1, y: 2, z: 3)
        default: return .bytes([1, 2, 3, 4])
        }
    }

    private static func bound(_ value: GesResolvedValue?, _ otherwise: Double) -> Double {
        guard let value else { return otherwise }
        return value.isParameter ? value.parameter == "share" ? 0.5 : 1000 : GesSchemaRules.binary(value.value)
    }

    private static func number(_ random: inout Seeded, _ constraints: GesResolvedConstraints, _ chance: Double) -> Double {
        let lower = bound(constraints.lower, -100)
        let upper = bound(constraints.upper, 100)
        if random.happens(chance) {
            return [upper + 1, lower - 1, .infinity, -.infinity, 1e300, 9_007_199_254_740_992 * 4, upper.nextUp, lower.nextDown, (lower + upper) / 3].randomElement(using: &random)!
        }
        if random.below(4) == 0 { return random.below(2) == 0 ? lower : constraints.wrapping ? upper * 3 + lower : upper }
        let value = lower + Double.random(in: 0..<1, using: &random) * (upper - lower)
        return constraints.integer ? value.rounded(.down) : value
    }

    private static func point(_ random: inout Seeded, _ type: GesResolvedType, _ chance: Double, isFlat: Bool) -> GesPoint {
        func part(_ name: String) -> Double {
            guard let axes = type.axes else { return isFlat && name == "z" ? 0 : Double(random.below(100) - 50) / 4 }
            if let declared = axes.first(where: { $0.axis == name }) { return number(&random, declared.constraints, chance) }
            return random.happens(chance) ? 1 : 0
        }

        let x = part("x")
        let y = part("y")
        return GesPoint(x: x, y: y, z: part("z"))
    }

    // A count up to the maximum, or a little beyond.
    private static func count(_ random: inout Seeded, _ max: Int64?, _ otherwise: Int, _ most: Int, _ chance: Double) -> Int {
        random.below(min(max.map(Int.init) ?? otherwise, most) + (random.happens(chance) ? 4 : 1))
    }

    private static func value(_ random: inout Seeded, _ type: GesResolvedType, _ chance: Double, _ depth: Int) throws -> GesValue {
        switch type.kind {
        case .nothing: return .nothing
        case .boolean: return .boolean(random.below(2) == 0)
        case .number, .quantity, .percentage:
            let number = number(&random, type.constraints, chance)
            if type.kind == .percentage { return .percentage(number) }
            let unit = random.happens(chance) ? GesQuantityUnit.kilogram : type.unit
            if random.happens(chance) { return .integer([Int64.max, .min, 1 << 53 + 1].randomElement(using: &random)!, unit: unit) }
            return number.magnitude < 9e18 && number == number.rounded(.down) && random.below(2) == 0 ? .integer(Int64(number), unit: unit) : .float(number, unit: unit)
        case .tag:
            if let tags = type.tags, !random.happens(chance) { return try .tag(tags.randomElement(using: &random)!) }
            return try .tag("a" + String(repeating: "b", count: random.below(random.happens(chance) ? 30 : 4)))
        case .text:
            let letter = random.happens(chance) ? "ß" : "x"
            return .text(String(repeating: letter, count: count(&random, type.max, 9, 60, chance)))
        case .bytes: return .bytes([UInt8](repeating: 0, count: count(&random, type.max, 9, 60, chance)))
        case .flags:
            var keys = type.tags!.filter { _ in random.below(2) == 0 }
            if random.happens(chance) { keys.append("strange") }
            return .map(keys: keys, values: keys.map { _ in random.happens(chance) ? .integer(1) : .boolean(random.below(2) == 0) })
        case .dice: return .dice((0..<count(&random, type.max, 4, 60, chance)).map { _ in random.happens(chance) ? 99 : Int32(2 + random.below(5)) })
        case .point: return point(&random, type, chance, isFlat: false).value(unit: type.unit)
        case .vector:
            let point = point(&random, type, chance, isFlat: false)
            return .vector(x: point.x, y: point.y, z: point.z, unit: type.unit)
        case .box:
            let corner = point(&random, type, chance, isFlat: false)
            return GesBox(corner, point(&random, type, chance, isFlat: false)).value(unit: type.unit)
        case .disc:
            let center = point(&random, type, chance, isFlat: true)
            let declared = type.axes.map { axes in axes.first { $0.axis == "radius" }?.constraints } ?? GesResolvedConstraints()
            let radius = declared.map { number(&random, $0, chance).magnitude } ?? (random.happens(chance) ? 1 : 0)
            return GesDisc(center: center, radius: radius).value(unit: type.unit)
        case .poly: return GesPoly((0..<count(&random, type.max, 4, 60, chance)).map { _ in point(&random, type, chance, isFlat: true) }).value(unit: type.unit)
        case .duration:
            let wrong = random.happens(chance)
            let months = GesSchemaTemporal.holds(type.durationForm, 0) || wrong ? random.below(20) : 0
            let days = GesSchemaTemporal.holds(type.durationForm, 1) || wrong && random.below(2) == 0 ? random.below(20) : 0
            let milliseconds = GesSchemaTemporal.holds(type.durationForm, 2) || wrong ? random.below(random.happens(chance) ? 9_000_000 : 3_600_000) : 0
            return .durationOf(Int64(months), Int64(days), Int64(milliseconds))
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth:
            let lower = type.constraints.lower.map { GesSchemaTemporal.count($0.value) } ?? GesSchemaTemporal.lower(type.kind)
            let upper = type.constraints.upper.map { GesSchemaTemporal.count($0.value) } ?? GesSchemaTemporal.upper(type.kind)
            if type.constraints.lower != nil, random.happens(chance) { return .temporal(GesSchemaValues.valueKind(type.kind), random.below(2) == 0 ? lower - 1 : upper + 1) }
            return .temporal(GesSchemaValues.valueKind(type.kind), Int64.random(in: lower...upper, using: &random))
        case .list:
            let isDeepest = depth > 5 || type.recursion != nil && depth >= type.depth && !random.happens(chance)
            let count = isDeepest ? 0 : type.exact && !random.happens(chance) ? Int(type.max!) : count(&random, type.max, 3, 4, chance)
            return .list(try (0..<count).map { _ in try type.element.map { try value(&random, $0, chance, depth + 1) } ?? junk(&random) })
        case .reference: return try record(&random, type.reference!, chance, depth)
        case .failure:
            let name = type.tags.flatMap { random.happens(chance) ? nil : $0.randomElement(using: &random) } ?? "strange"
            var details = GesValue.nothing
            if let described = type.details {
                if random.below(3) != 0 { details = try value(&random, described[0], chance, depth + 1) }
            } else if random.happens(chance) {
                details = .map(keys: ["cell"], values: [.integer(1)])
            }
            return try .failure(name, details: details.isFailureDetails ? details : .nothing)
        case .handle: return .handle(try handle(&random, type.handle!, isVersioned: type.versioned, chance))
        case .map where type.handle != nil:
            var keys: [GesHandle] = []
            for _ in 0..<count(&random, type.max, 3, 3, chance) {
                let key = try handle(&random, type.handle!, isVersioned: random.below(2) == 0, chance)
                if !keys.contains(key) { keys.append(key) }
            }
            return try .map(keyValues: keys.map(GesValue.handle), values: try keys.map { _ in try value(&random, type.element!, chance, depth + 1) })
        case .map: return .map(keys: ["k"], values: [try junk(&random)])
        case .message: return .message(try GameEventScriptMessage(name: "Any", arguments: [try GesMessageArgument(name: "x", value: try junk(&random))]))
        default: return try junk(&random)
        }
    }

    private static func record(_ random: inout Seeded, _ schema: GesResolvedDeclaration, _ chance: Double, _ depth: Int) throws -> GesValue {
        var fields: [(key: String, value: GesValue)] = []
        for field in schema.fields {
            if !GesSchemaRules.required(field) && random.below(3) == 0 || random.happens(chance / 2) { continue }
            fields.append((field.name, field.marker == .optional && random.below(4) == 0 ? .nothing : try value(&random, field.alternatives, chance, depth)))
        }
        if random.happens(chance / 2) { fields.append(("zz", random.below(2) == 0 ? .nothing : .integer(1))) }
        return random.below(3) == 0 ? .map(fields) : .record(typeName: random.happens(chance / 2) ? "Strange" : schema.name, fields)
    }

    private static func key(_ random: inout Seeded, _ type: GesResolvedType, _ chance: Double) throws -> GesValue {
        guard let form = type.idForm else {
            let key = try value(&random, [type], chance, 0)
            return (key.kind == .integer || key.kind == .text) && key.unit == .none ? key : .integer(Int64(bound(type.constraints.lower, 0)))
        }
        let texts = ["[]", "[1]", "[1,3]", "[3,1]", "[\"a\"]", "{\"on\":false,\"page\":1}", "[\"west\"]", "x"]
        let valid = texts.filter(form.accepts)
        return .text(random.happens(chance) || valid.isEmpty ? texts.randomElement(using: &random)! : valid.randomElement(using: &random)!)
    }

    private static func handle(_ random: inout Seeded, _ type: GesResolvedHandle, isVersioned: Bool, _ chance: Double) throws -> GesHandle {
        let name = random.happens(chance / 2) ? "Strange" : type.name
        let id = try key(&random, (type.root ?? type).id, chance)
        var version = GesValue.nothing
        if isVersioned && !random.happens(chance) {
            let kind = type.versionOwner.versionKind
            let other = random.happens(chance)
            version =
                kind == .revision && !other || kind == .none
                ? .integer(Int64(1 + random.below(random.happens(chance) ? 199 : 99))) : .bytes([UInt8](repeating: 0, count: (kind == .sha1) != other ? 20 : 32))
        }
        let part = type.hasPart && !random.happens(chance) ? try key(&random, type.id, chance) : .nothing
        let handle: GesHandle
        if let root = type.root {
            handle =
                type.isKeyed
                ? try GesHandle(typeName: name, keyedBy: GesHandle(typeName: root.name, id: id), part: part, version: version)
                : try GesHandle(typeName: name, attachedTo: GesHandle(typeName: root.name, id: id, version: version), part: part)
        } else {
            handle = try GesHandle(typeName: name, id: id, version: version)
        }
        return random.happens(chance / 2) ? GesHandle.withRef(handle, try .tag("live")) : handle
    }

    private static func set(_ schemas: String) throws -> GesSchemaSet { try GesSchemaSet(sources: [GesSchemaSource(name: "check.gess", text: schemas)]) }

    private static func check(_ schema: GesSchema, _ arguments: [(String, GesValue)]) throws -> [String] {
        try GesSchemaValues.checkMessage(schema, GameEventScriptMessage(name: schema.name, arguments: arguments.map { try GesMessageArgument(name: $0.0, value: $0.1) })).map(\.description)
    }

    func testAListStopsAtOneHundredIssues() throws {
        let schema = try Self.set("message Many(values: :List(:Number integer between 0 and 9) max 500, last: :Boolean)").schemas[0]
        let message = try GameEventScriptMessage(name: "Many", arguments: [GesMessageArgument(name: "values", value: .list([GesValue](repeating: .integer(10), count: 300)))])
        let issues = try GesSchemaValues.checkMessage(schema, message)
        XCTAssertEqual(issues.count, 100)
        XCTAssertEqual(issues[99].place, "values[100]")
        XCTAssertEqual(issues[99].path, "values[]")
    }

    // The details are the same in both ports; no value of the message is in them.
    func testADetailSaysWhatTheSchemaAllows() throws {
        let set = try Self.set(
            """
            parameter most: :Number
            tags :Mood as (#calm, #angry)
            schema :Leaf as { a: :Number, b: :Text max 9 }
            handle @Bot with id :Number integer between 0 and 99
            handle @Cell with id :List(:Number integer between 0 and 9) max 2
            message Say(
              whole: :Number integer between 0 and 100, part: :Quantity(m/s) between -0.05m/s and 2.5m/s, large: :Number between 0 and 1000000, tiny: :Number between 0 and 0.0000001,
              open: :Number between 0 and most, share: :Percentage between 0% and 12.5%, turn: :Quantity(°) wrapping between 0° and 360° step 0.5°,
              odd: :Number integer, day: :Date between '2026-01-01' and '2026-12-31', span: :Duration exact between 'PT0S' and 'PT1H30M',
              text: :Text max 1, tag: :Mood, flags: :Flags(#a, #b), list: :List(:Boolean) max 1, two: :List(:Boolean) exactly 2, map: :Map(@Bot → :Boolean) max 1,
              one: :Boolean | :Quantity(m) | :Leaf | @Bot, leaf: :Leaf, none: :Text max 3, bot: @Bot, cell: @Cell) tags (#fast)
            """
        )
        let values: [(String, GesValue)] = [
            ("whole", .integer(101)),
            ("part", .float(2.6, unit: .meterPerSecond)),
            ("large", .integer(-1)),
            ("tiny", .integer(1)),
            ("open", .integer(-1)),
            ("share", .percentage(0.13)),
            ("turn", .float(.infinity, unit: .degree)),
            ("odd", .float(0.5)),
            ("day", .temporal(.date, 0)),
            ("span", .durationOf(0, 0, 6_000_000)),
            ("text", .text("ab")),
            ("tag", try .tag("sad")),
            ("flags", .integer(1)),
            ("list", .list([.boolean(true), .boolean(true)])),
            ("two", .list([.boolean(true)])),
            ("map", try .map(keyValues: [1, 2].map { .handle(try GesHandle(typeName: "Bot", id: .integer($0))) }, values: [.boolean(true), .boolean(true)])),
            ("one", .integer(1)),
            ("leaf", .integer(1)),
            ("none", .nothing),
            ("bot", .handle(try GesHandle(typeName: "Bot", id: .integer(100)))),
            ("cell", .handle(try GesHandle(typeName: "Cell", id: .text("[1,2,3]")))),
            ("more", .integer(1)),
        ]
        let message = try GameEventScriptMessage(name: "Say", arguments: values.map { try GesMessageArgument(name: $0.0, value: $0.1) }, tags: ["odd"])
        XCTAssertEqual(
            try GesSchemaValues.checkMessage(XCTUnwrap(set.schemas.first { $0.name == "Say" }), message).map { $0.place + ": " + $0.detail },
            [
                ": only #fast",
                "whole: between 0 and 100",
                "part: between -0.05m/s and 2.5m/s",
                "large: between 0 and 1000000",
                "tiny: between 0 and 1e-7",
                "open: at least 0",
                "share: between 0% and 12.5%",
                "turn: at most 2^50 steps from zero",
                "odd: a whole number",
                "day: between '2026-01-01' and '2026-12-31'",
                "span.milliseconds: between 'PT0S' and 'PT1H30M'",
                "text: at most 1 byte",
                "tag: one of #calm, #angry",
                "flags: a Map of a, b to Booleans",
                "list: at most 1 element",
                "two: exactly 2 elements",
                "map: at most 1 entry",
                "one: expected :Boolean | :Quantity(m) | :Leaf | @Bot",
                "leaf: expected :Leaf",
                "none: expected :Text",
                "bot.id: between 0 and 99",
                "cell.id: at most 5 bytes",
                "more: the arguments whole, part, large, tiny, open, share, turn, odd, day, span, text, tag and 9 more once and in this order",
            ]
        )
    }

    func testOnlyAWrongCallThrows() throws {
        let set = try Self.set("parameter most: :Number\nschema :Leaf as { a: :Boolean }\nmessage Set(value: :Number between 0 and most)")
        let schema = try XCTUnwrap(set.schemas.first { $0.name == "Set" })
        let message = try GameEventScriptMessage(name: "Set", arguments: [GesMessageArgument(name: "value", value: .integer(12))])
        XCTAssertThrowsError(try GesSchemaValues.checkMessage(XCTUnwrap(set.schemas.first { $0.name == "Leaf" }), message)) { XCTAssertEqual(($0 as? GesWireError)?.code, GesWireError.typeMismatch) }
        XCTAssertThrowsError(try GesSchemaValues.checkMessage(schema, message, parameters: GesSchemaParameters().with("most", Int64(10), unit: .meter))) {
            XCTAssertEqual(($0 as? GesSchemaError)?.code, GesSchemaDiagnostic.unitMismatch)
        }
        // A bound whose parameter has no value is not checked.
        XCTAssertEqual(try GesSchemaValues.checkMessage(schema, message), [])
        XCTAssertEqual(try GesSchemaValues.checkMessage(schema, message, parameters: GesSchemaParameters().with("most", Int64(10))).count, 1)
    }

    // A value whose parts share their storage many times over, and one that is nested deeply, cost no more than what they hold.
    func testSharedAndDeepValuesStayCheap() throws {
        let levels = (1...30).map { "schema :L\($0) as { v: :L\($0 - 1) | :M\($0 - 1) }\nschema :M\($0) as { v: :M\($0 - 1) | :L\($0 - 1) }" }.joined(separator: "\n")
        let set = try Self.set(
            """
            schema :A as { kids: :List(:A) max 2 depth 16 }
            schema :L0 as { v: :Number integer between 0 and 9 }
            schema :M0 as { v: :Number integer between 0 and 8 }
            \(levels)
            message Shared(forest: :List(:A) max 60000)
            message Nested(value: :L30 | :M30)
            message Free(data: :Map, list: :List)
            """
        )

        func schema(_ name: String) throws -> GesSchema { try XCTUnwrap(set.schemas.first { $0.name == name }) }

        let start = Date()
        var tree = GesValue.map(keys: ["kids"], values: [.list([])])
        for _ in 1..<16 { tree = .map(keys: ["kids"], values: [.list([tree, tree])]) }
        XCTAssertEqual(try Self.check(schema("Shared"), [("forest", .list([GesValue](repeating: tree, count: 60_000)))]), [])

        // Every level tries two schemas, each of which tries two for the level below.
        for (number, count) in [(9, 0), (10, 1)] {
            var nested = GesValue.map(keys: ["v"], values: [.integer(Int64(number))])
            for _ in 1...30 { nested = .map(keys: ["v"], values: [nested]) }
            XCTAssertEqual(try Self.check(schema("Nested"), [("value", nested)]).count, count)
        }

        var data = GesValue.integer(1)
        for _ in 0..<200 { data = .list([data, data]) }
        XCTAssertEqual(try Self.check(schema("Free"), [("data", .map(keys: ["a"], values: [data])), ("list", data)]), [])
        XCTAssertLessThan(Date().timeIntervalSince(start), 20)
    }

    private final class Foreign: GesExternalValue {
        nonisolated(unsafe) static let type = try! GesExternalTypeDefinition(name: "Foreign", fields: [], constructors: [])

        var definition: GesExternalTypeDefinition { Self.type }

        func field(_ name: String) -> GesValue? { nil }
    }

    // Neither data that no document can hold nor its place in a Map or List gets past the check.
    func testFreeDataIsWhatADocumentHolds() throws {
        let schema = try Self.set("message Free(data: :Map, list: :List, either: :Text | :Map)").schemas[0]
        let foreign = GesValue.map(keys: ["a"], values: [.external(Foreign())])
        let held = GesValue.list([foreign])
        let arguments = [try GesMessageArgument(name: "data", value: foreign), try GesMessageArgument(name: "list", value: held), try GesMessageArgument(name: "either", value: .map(keys: ["a"], values: [held]))]
        XCTAssertEqual(try GesSchemaValues.checkMessage(schema, GameEventScriptMessage(name: "Free", arguments: arguments)).map(\.place), ["data", "list[1]", "either"])
    }

    // A handle Map beside other alternatives reaches the wire and comes back (specs/Schemas.md#record-values).
    func testAHandleMapOfAUnionRoundTrips() throws {
        let set = try Self.set(
            """
            handle @Bot with id :Number integer between 0 and 9
            schema :Leaf as { a: :Number integer between 0 and 9 }
            message Say(value: :Map(@Bot → :Leaf) max 2 | :Leaf | :Boolean)
            """
        )
        let bound = try XCTUnwrap(set.schemas.first { $0.name == "Say" }).bind()
        let leaf = GesValue.record(typeName: "Leaf", keys: ["a"], values: [.integer(3)])
        for value in [try GesValue.map(keyValues: [.handle(try GesHandle(typeName: "Bot", id: .integer(1)))], values: [leaf]), leaf, .boolean(true)] {
            let message = GesValue.message(try GameEventScriptMessage(name: "Say", arguments: [GesMessageArgument(name: "value", value: value)]))
            XCTAssertEqual(try GesSchemaValues.decode(bound, GesSchemaValues.encode(bound, message)).value, message)
        }
    }

    func testAValidMessageAllocatesNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let set = try Self.set(
                """
                tags :Mood as (#calm, #angry)
                handle @Bot with id :Number integer between 0 and 99
                schema :Leaf as { a: :Number between -5 and 5 step 0.25 default 1, b: :Text max 9 optional, on: :Boolean }
                message Move(
                  to: :Point(m) {
                    x between 0m and 100m step 0.05m
                    y between -1.5m and 1.5m
                  }, speed: :Quantity(m/s) | :Percentage between 0% and 100%, mood: :Mood, bot: @Bot | :Nothing, area: :Box(m), way: :Poly max 4,
                  leaves: :List(:Leaf) max 4, one: :Leaf | :Nothing, day: :Date, span: :Duration exact between 'PT0S' and 'PT1H', flags: :Flags(#a, #b), dice: :Dice max 3,
                  map: :Map(@Bot → :Number) max 2, free: :Map, _ note: :Text max 20 optional, count: :Number integer between 0 and 9 default 2) tags (#fast)
                """
            )
            let schema = try XCTUnwrap(set.schemas.first { $0.name == "Move" })
            let leaf = GesValue.record(typeName: "Leaf", keys: ["a", "on"], values: [.float(0.5), .boolean(true)])
            let values: [(String, GesValue)] = [
                ("to", .point(x: 1.05, y: 1, unit: .meter)), ("speed", .percentage(0.5)), ("mood", try .tag("angry")), ("bot", .handle(try GesHandle(typeName: "Bot", id: .integer(7), version: .integer(3)))),
                ("area", GesBox(GesPoint(x: 0, y: 0), GesPoint(x: 1, y: 1)).value(unit: .meter)), ("way", GesPoly([GesPoint(x: 0, y: 0), GesPoint(x: 1, y: 1)]).value()),
                ("leaves", .list([leaf, leaf, .map(keys: ["b", "on"], values: [.text("x"), .boolean(false)])])), ("one", leaf), ("day", .temporal(.date, 20000)), ("span", .durationOf(0, 0, 1000)),
                ("flags", .map(keys: ["a"], values: [.boolean(true)])), ("dice", .dice([3, 2])),
                ("map", try .map(keyValues: [.handle(try GesHandle(typeName: "Bot", id: .integer(1)))], values: [.integer(1)])), ("free", .map(keys: ["k"], values: [.integer(1)])), ("_", .text("note")),
            ]
            let message = try GameEventScriptMessage(name: "Move", arguments: values.map { try GesMessageArgument(name: $0.0, value: $0.1) }, tags: ["fast"])
            XCTAssertEqual(try GesSchemaValues.checkMessage(schema, message), [])
            var issues = 0
            XCTAssertTrue(ges_allocation_begin())
            for _ in 0..<1000 { issues += try GesSchemaValues.checkMessage(schema, message).count }
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            AllocationBounds.check(Double(sample.allocations), 0)
            XCTAssertEqual(issues, 0)
        #endif
    }
}
