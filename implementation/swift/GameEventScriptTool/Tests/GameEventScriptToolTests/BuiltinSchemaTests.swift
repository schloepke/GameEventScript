// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptGenerator
import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptTool

/// Verifies the built-in schemas: their embedded generated code, the registry and the reservation of their names, like the
/// C# CLI tests.
final class BuiltinSchemaTests: XCTestCase {
    // swift-corelibs-xctest on Linux creates a test case only from a name and a closure.
    #if canImport(Darwin)
        private let tool = ToolTests()
    #else
        private let tool = ToolTests(name: "BuiltinSchemaTests.tool", testClosure: { _ in })
    #endif

    private var root: URL {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<6 { root.deleteLastPathComponent() }
        return root
    }

    private var build: URL { root.appendingPathComponent("implementation/schemas/build") }

    override func setUpWithError() throws { try tool.setUpWithError() }

    override func tearDownWithError() throws { try tool.tearDownWithError() }

    /// The generated models that both CLIs embed match the build schema. With GES_UPDATE_BUILTIN_SCHEMAS=1 the test writes
    /// them instead, which a change of the schema needs: the CLIs no longer recognize the changed source as GES's own.
    func testTheEmbeddedBuildModelsAreCurrent() throws {
        let source = try String(contentsOf: build.appendingPathComponent("GesBuild.gess"), encoding: .utf8)
        let set = try ToolBuiltinSchemas.parseOwn([GesSchemaSource(name: "GesBuild.gess", text: source)])
        let roots = GesSchemaGenerator.modelRoots(set, group: "build")
        let update = ProcessInfo.processInfo.environment["GES_UPDATE_BUILTIN_SCHEMAS"] == "1"
        let targets: [(GesSchemaLanguage, String, String)] = [
            (.csharp, "GameEventScript.Tool.Build", "implementation/csharp/GameEventScript.Tool/src/Generated/Build"),
            (.swift, "Build", "implementation/swift/GameEventScriptTool/Sources/GameEventScriptTool/Generated/Build"),
        ]
        var stderr = ""
        let io = ToolIO(output: { _ in }, error: { stderr += $0 }, input: { nil }, inputTerminal: false, outputTerminal: false, errorTerminal: false, noColor: true)
        for (language, namespace, folder) in targets {
            var options = GesSchemaGenerateOptions(language: language, namespace: namespace, access: .internal)
            options.documents = true
            options.schemaSet = "GesBuildSchemas"
            options.split = .file
            let files = try GesSchemaGenerator.generateModelFiles(set, roots: roots, options: options)
            XCTAssertTrue((files[0].text + files[1].text).contains(language == .csharp ? "GesSchemaSet.ParseBuiltin(" : "GesSchemaSet(builtinSources: ["))
            let directory = root.appendingPathComponent(folder).path
            if update {
                XCTAssertEqual(try ToolGeneratedDirectory(io: io).write(directory, files), 0)
            } else {
                XCTAssertEqual(try ToolGeneratedDirectory(io: io).check(directory, files), 0, "\(stderr)\(folder) is outdated; run the test with GES_UPDATE_BUILTIN_SCHEMAS=1.")
            }
        }
    }

    func testBuildFilesCheckWithoutSchemaFiles() throws {
        let fixtures = try FileManager.default.contentsOfDirectory(atPath: build.appendingPathComponent("fixtures").path).filter { $0.hasSuffix(".gesd") }.sorted()
            .map { build.appendingPathComponent("fixtures/\($0)").path }
        XCTAssertEqual(fixtures.count, 2)
        let checked = tool.run(["document", "check"] + fixtures)
        XCTAssertEqual(checked.code, 0, checked.error)
        XCTAssertEqual(checked.error, "")

        // Formatting with blocks reads back to a valid document. It refuses one whose comments it would lose.
        for fixture in fixtures {
            let refused = tool.run(["document", "format", fixture, "--blocks"])
            XCTAssertEqual(refused.code, 1)
            XCTAssertTrue(refused.error.contains(": error format.comment: "), refused.error)
            let plain = try String(contentsOfFile: fixture, encoding: .utf8).replacingOccurrences(of: "(?m)(^| )//.*$", with: "", options: .regularExpression)
            let formatted = tool.run(["document", "format", try tool.file("plain.gesd", plain), "--blocks"])
            XCTAssertEqual(formatted.code, 0, formatted.error)
            let again = tool.run(["document", "check", try tool.file("formatted.gesd", formatted.output)])
            XCTAssertEqual(again.code, 0, again.error)
        }

        // A build file breaks its schema at the place of the error.
        let broken = try tool.file("build.gesd", ":Schema(:GesBuild)\nsteps: [\n  compile #all, files: ['*.ges'], after: [missing]\n]\n")
        let result = tool.run(["document", "check", broken])
        XCTAssertEqual(result.code, 1)
        XCTAssertTrue(result.error.hasPrefix("\(broken)(3,43): error document.unknownName:"), result.error)

        // The imports of scripts are lists of texts, whose spelling the build checks.
        let imports =
            ":Schema(:GesBuild)\nsets: [set #all, files: ['*.gess']]\nsteps: [\n  scripts #a, set: all, files: ['*.ges'], imports: ['@Unit', 'inbound Hit'], open: []\n"
            + "  compile #b, set: all, files: ['*.ges'], folder: 'out', imports: [], open: ['engine.damage']\n]\n"
        let lists = tool.run(["document", "check", try tool.file("build.gesd", imports)])
        XCTAssertEqual(lists.code, 0, lists.error)
        let text = tool.run(["document", "check", try tool.file("build.gesd", imports.replacingOccurrences(of: "imports: []", with: "imports: '@Unit'"))])
        XCTAssertEqual(text.code, 1)
        XCTAssertTrue(text.error.hasPrefix("\(broken)(5,67): error document.fieldType:"), text.error)

        // A schema of --schema of the same name comes first; without it, a header that names no built-in schema leaves the
        // document only read.
        let own = try tool.file("own.gess", "schema :Build as { steps: :List(:Text max 8) max 4 }\n")
        let document = try tool.file("own.gesd", ":Schema(:Build)\nsteps: ['a']\n")
        XCTAssertEqual(tool.run(["document", "check", document, "--schema", own]).code, 0)
        XCTAssertEqual(tool.run(["document", "check", document]).code, 0)
    }

    func testSchemaBuiltinListsAndPrintsTheSchemas() throws {
        let list = tool.run(["schema", "builtin"])
        XCTAssertEqual(list.code, 0, list.error)
        XCTAssertEqual(list.output, "GesBuild\nges.cli\nges.geometry\nges.host\n")
        let source = try String(contentsOf: build.appendingPathComponent("GesBuild.gess"), encoding: .utf8).replacingOccurrences(of: "\r\n", with: "\n")
        XCTAssertEqual(tool.run(["schema", "builtin", "GesBuild"]).output, source)
        XCTAssertEqual(tool.run(["schema", "builtin", ":GesBuild_Run"]).output, source)
        for (module, file) in [("ges.geometry", "Geometry.gess"), ("ges.host", "Host.gess"), ("ges.cli", "../cli/Cli.gess")] {
            let path = build.deletingLastPathComponent().appendingPathComponent("library/\(file)")
            XCTAssertEqual(tool.run(["schema", "builtin", module]).output, try String(contentsOf: path, encoding: .utf8).replacingOccurrences(of: "\r\n", with: "\n"))
            XCTAssertEqual(tool.run(["schema", "check", path.path]).code, 0)
        }
        let unknown = tool.run(["schema", "builtin", "Nothing"])
        XCTAssertEqual(unknown.code, 1)
        XCTAssertEqual(unknown.error, "schema: error schema.unknownName: No built-in schema is named 'Nothing'.\n")
    }

    func testOnlyTheShippedSourcesTakeTheReservedPrefix() throws {
        let shipped = tool.run(["schema", "check", build.appendingPathComponent("GesBuild.gess").path])
        XCTAssertEqual(shipped.code, 0, shipped.error)
        let copy = try tool.file("copy.gess", try String(contentsOf: build.appendingPathComponent("GesBuild.gess"), encoding: .utf8) + "// changed\n")
        let changed = tool.run(["schema", "check", copy])
        XCTAssertEqual(changed.code, 1)
        XCTAssertTrue(changed.error.contains("error schema.reservedName: ':GesBuild_Name' begins with 'Ges' and an uppercase letter"), changed.error)
        XCTAssertEqual(tool.run(["schema", "check", try tool.file("mine.gess", "schema :Gesture as { on: :Boolean }\n")]).code, 0)
    }
}
