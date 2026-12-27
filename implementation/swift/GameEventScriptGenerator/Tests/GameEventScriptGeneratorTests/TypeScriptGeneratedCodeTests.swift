// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptGenerator
import GameEventScriptRuntime
import XCTest

/// The checked-in TypeScript code under implementation/typescript/Generated, which the Swift generator must write byte for
/// byte as the C# generator does. TypeScript wire code converts no GES values; its models always do.
final class TypeScriptGeneratedCodeTests: XCTestCase {
    private static let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
    private static let options = GesSchemaGenerateOptions(language: .typescript)

    private static func set(_ fixture: String) throws -> GesSchemaSet {
        let source = try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/" + fixture), encoding: .utf8)
        return try GesSchemaSet(sources: [GesSchemaSource(name: fixture, text: source)])
    }

    private static func golden(_ name: String) throws -> String {
        try String(contentsOf: root.appendingPathComponent("implementation/typescript/Generated/" + name), encoding: .utf8)
    }

    func testCheckedInFleetCodeIsCurrent() throws {
        let set = try Self.set("fleet.gess")
        let parameters = try GesSchemaParameters().with("worldSize", literal: "2km")
        XCTAssertEqual(try Self.golden("Fleet.ts"), try GesSchemaGenerator.generate(set, roots: ["Fleet"], parameters: parameters, options: Self.options), "Regenerate Fleet.ts with ges schema generate.")
    }

    func testCheckedInTreeCodeIsCurrent() throws {
        try checkGroup("tree.gess", "tree", "TreeWire.ts", "TreeModel.ts")
    }

    func testCheckedInGeometryCodeIsCurrent() throws {
        try checkGroup("geometry.gess", "geometry", "GeometryWire.ts", "GeometryModel.ts")
    }

    func testCheckedInFailuresCodeIsCurrent() throws {
        try checkGroup("failures.gess", "failures", "FailuresWire.ts", "FailuresModel.ts")
    }

    func testCheckedInComputedCodeIsCurrent() throws {
        try checkGroup("computed.gess", "computed", "ComputedWire.ts", "ComputedModel.ts")
    }

    func testCheckedInTemporalCodeIsCurrent() throws {
        try checkGroup("temporal.gess", "temporal", "TemporalWire.ts", "TemporalModel.ts")
    }

    // A handle's id is a bigint, made for each handle field; the counts of date and time fields generated after it stay
    // numbers, whatever objects the generator makes and releases in between.
    func testDateAndTimeCountsAfterHandlesAreNumbers() throws {
        let fields = (0..<8).map { "  target\($0): @Target\n  due\($0): :Time default '12:00'\n  since\($0): :Instant\n  day\($0): :Date optional\n" }.joined()
        let set = try GesSchemaSet(parsing: "schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nschema :Step as {\n\(fields)}\n")
        let code = try GesSchemaGenerator.generate(set, roots: ["Step"], parameters: GesSchemaParameters(), options: Self.options)
        for index in 0..<8 {
            XCTAssertTrue(code.contains("writer.write(this.due\(index).millisecondOfDay, 27);"), "due\(index)")
            XCTAssertTrue(code.contains("writer.write(this.since\(index).epochMilliseconds - (-62135596800000), 49);"), "since\(index)")
        }
        XCTAssertFalse(code.contains("millisecondOfDay - 0n"))
        XCTAssertFalse(code.contains("epochMilliseconds < -62135596800000n"))
    }

    func testCheckedInViewsModelIsCurrent() throws {
        let set = try Self.set("views.gess")
        XCTAssertEqual(try Self.golden("ViewsModel.ts"), try GesSchemaGenerator.generateModels(set, roots: GesSchemaGenerator.modelRoots(set, group: "views"), options: Self.options))
    }

    func testOptionsOfOtherLanguagesAreRejected() throws {
        let set = try GesSchemaSet(parsing: "schema :S as { a: :Number integer between 0 and 9 }\n")

        func wire(_ options: GesSchemaGenerateOptions) -> String? {
            do {
                _ = try GesSchemaGenerator.generate(set, roots: ["S"], parameters: GesSchemaParameters(), options: options)
                return nil
            } catch let error as GesGeneratorError { return error.code } catch { return "\(error)" }
        }

        func models(_ options: GesSchemaGenerateOptions) -> String? {
            do {
                _ = try GesSchemaGenerator.generateModels(set, roots: ["S"], options: options)
                return nil
            } catch let error as GesGeneratorError { return error.code } catch { return "\(error)" }
        }

        XCTAssertNil(wire(Self.options))
        XCTAssertNil(models(Self.options))
        XCTAssertEqual(wire(GesSchemaGenerateOptions(language: .typescript, values: true)), "generate.usage")
        XCTAssertEqual(wire(GesSchemaGenerateOptions(language: .typescript, checkedExclusivity: true)), "generate.usage")
        XCTAssertEqual(wire(GesSchemaGenerateOptions(language: .typescript, models: "Models")), "generate.usage")
        XCTAssertEqual(wire(GesSchemaGenerateOptions(language: .typescript, imports: ["Shared"])), "generate.usage")
        XCTAssertEqual(wire(GesSchemaGenerateOptions(language: .typescript, namespace: "A.B", extendNamespace: "A")), "generate.usage")
        XCTAssertEqual(models(GesSchemaGenerateOptions(language: .typescript, bindings: true)), "generate.usage")
        XCTAssertEqual(models(GesSchemaGenerateOptions(language: .typescript, documents: true)), "generate.usage")
        XCTAssertEqual(models(GesSchemaGenerateOptions(language: .typescript, stores: true)), "generate.usage")
        XCTAssertEqual(models(GesSchemaGenerateOptions(language: .typescript, schemaSet: "Schemas")), "generate.usage")
    }

    private func checkGroup(_ fixture: String, _ group: String, _ wire: String, _ model: String) throws {
        let set = try Self.set(fixture)
        let wireRoots = GesSchemaGenerator.wireRoots(set, group: group)
        let modelRoots = GesSchemaGenerator.modelRoots(set, group: group)
        XCTAssertEqual(try Self.golden(wire), try GesSchemaGenerator.generate(set, roots: wireRoots, parameters: GesSchemaParameters(), options: Self.options))
        XCTAssertEqual(try Self.golden(model), try GesSchemaGenerator.generateModels(set, roots: modelRoots, options: Self.options))
    }
}
