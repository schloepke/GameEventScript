// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@_spi(Network) @testable import GameEventScriptRuntime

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

    func testTheDirectCheckAgreesWithTheDocumentRoundTrip() throws {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../conformance/fixtures/SchemaGeneration").standardized
        let manager = FileManager.default
        var groups: [[URL]] = try manager.contentsOfDirectory(at: root, includingPropertiesForKeys: nil).filter { $0.pathExtension == "gess" }.sorted { $0.path < $1.path }.map { [$0] }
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
            return try GesSchemaValues.normalizeState(declaration, GesSchemaValues.documentShapes(declaration, value, chosen: chosen), "", type.declarations)
        } catch {
            return nil
        }
    }

    // Geometry values are external values, equal only to themselves, so states compare as the documents they print.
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
                guard let reference = type.reference, value.asMap != nil else { continue }
                var declaration = reference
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
