// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import XCTest

@testable import GameEventScriptTool

/// Verifies the paths and patterns of build files and `ges build`, like the C# CLI tests; scripts/test-cli-build.py holds the
/// expectations both CLIs share.
final class BuildTests: XCTestCase {
    private let header = ":Schema(:GesBuild)\n"
    // swift-corelibs-xctest on Linux creates a test case only from a name and a closure.
    #if canImport(Darwin)
        private let tool = ToolTests()
    #else
        private let tool = ToolTests(name: "BuildTests.tool", testClosure: { _ in })
    #endif
    private var previous = ""

    override func setUpWithError() throws {
        try tool.setUpWithError()
        previous = FileManager.default.currentDirectoryPath
        XCTAssertTrue(FileManager.default.changeCurrentDirectoryPath(tool.directory.path))
    }

    override func tearDownWithError() throws {
        FileManager.default.changeCurrentDirectoryPath(previous)
        try tool.tearDownWithError()
    }

    private func bot(_ name: String) -> String { "module bots.\(name)\non Main(args) {\n    emit ConsoleOut(\"\(name)\")\n}\n" }

    func testPathsNormalizeLexically() {
        XCTAssertEqual(BuildGlob.normalize("./a//b/../c/"), "a/c")
        XCTAssertEqual(BuildGlob.normalize("../shared/./x.gess"), "../shared/x.gess")
        XCTAssertEqual(BuildGlob.normalize("a/.."), ".")
        XCTAssertEqual(BuildGlob.literalBase("schemas/**/*.gess"), "schemas")
        XCTAssertEqual(BuildGlob.literalBase("data/crew.gesd"), "data")
        XCTAssertEqual(BuildGlob.literalBase("*.ges"), ".")
    }

    func testPatternsMatchNamesAndDirectoryRuns() {
        XCTAssertTrue(BuildGlob.matches("scripts/**/*.ges", "scripts/a.ges"))
        XCTAssertTrue(BuildGlob.matches("scripts/**/*.ges", "scripts/bots/deep/b.ges"))
        XCTAssertFalse(BuildGlob.matches("scripts/*.ges", "scripts/bots/b.ges"))
        XCTAssertTrue(BuildGlob.matches("data/?.gesd", "data/a.gesd"))
        XCTAssertFalse(BuildGlob.matches("data/?.gesd", "data/ab.gesd"))
        XCTAssertTrue(BuildGlob.matches("data/?.gesd", "data/\u{1F600}.gesd"), "? takes one character, not one UTF-16 unit.")
        XCTAssertFalse(BuildGlob.matches("data/?.gesd", "data/e\u{301}.gesd"), "? takes one Unicode scalar, as the C# CLI does.")
        XCTAssertFalse(BuildGlob.matches("Data/*.gesd", "data/a.gesd"))
        XCTAssertTrue(BuildGlob.matchesBelow("out/**/*.cs", "out/Wire"))
        XCTAssertTrue(BuildGlob.matchesBelow("out/Wire/*.cs", "out/Wire"))
        XCTAssertFalse(BuildGlob.matchesBelow("out/Wire", "out/Wire"), "A folder output is no file the literal pattern names.")
        XCTAssertTrue(BuildGlob.isWithin("out/Wire/a.cs", "out/Wire"))
        XCTAssertFalse(BuildGlob.isWithin("out/Wired/a.cs", "out/Wire"))
    }

    func testExpansionSortsOrdinally() throws {
        for path in ["s/b.ges", "s/C.ges", "s/x/a.ges", "s/x/y/z.ges", "s/note.txt"] { _ = try tool.file(path, "") }
        let root = tool.directory.path
        XCTAssertEqual(BuildGlob.expand(root, "s/**/*.ges"), ["s/C.ges", "s/b.ges", "s/x/a.ges", "s/x/y/z.ges"])
        XCTAssertEqual(BuildGlob.expand(root, "s/*/*.ges"), ["s/x/a.ges"])
        XCTAssertEqual(BuildGlob.expand(root, "s/note.txt"), ["s/note.txt"])
        XCTAssertEqual(BuildGlob.expand(root, "s/missing.txt"), [])
        XCTAssertEqual(BuildGlob.expand(root, "t/*.ges"), [])
    }

    func testRelativePathsUseSlashes() {
        let root = BuildGlob.absolute(tool.directory.path)
        XCTAssertEqual(BuildGlob.relative(root, root + "/game/out/a.cs"), "game/out/a.cs")
        XCTAssertEqual(BuildGlob.relative(root + "/game", root + "/x"), "../x")
        XCTAssertEqual(BuildGlob.relative(root, root), ".")
    }

    func testCompileKeepsPathsBelowThePattern() throws {
        _ = try tool.file("scripts/bots/scout.ges", bot("scout"))
        _ = try tool.file("scripts/bots/air/guard.ges", bot("guard"))
        _ = try tool.file(
            "build.gesd",
            header
                + "steps: [\n  compile #each, files: ['scripts/**/*.ges'], folder: 'out/each'\n"
                + "  compile #one, files: ['scripts/bots/scout.ges'], together: true, output: 'out/all.gesb'\n]\n"
        )
        let result = tool.run(["build"])
        XCTAssertEqual(result.code, 0, result.error)
        XCTAssertTrue(result.output.contains("compile each: 2 files written to out/each.\n"), result.output)
        XCTAssertTrue(result.output.contains("compile one: out/all.gesb written.\n"), result.output)
        XCTAssertTrue(FileManager.default.fileExists(atPath: tool.directory.appendingPathComponent("out/each/bots/scout.gesb").path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: tool.directory.appendingPathComponent("out/each/bots/air/guard.gesb").path))

        let again = tool.run(["build", "--check"])
        XCTAssertEqual(again.code, 0, again.error)
        XCTAssertTrue(again.output.contains("compile each: out/each unchanged (2 files).\n"), again.output)
    }

    func testOutputsOrderTheirReaders() throws {
        _ = try tool.file("schemas/Pose.gess", "schema :Pose as { x: :Number between 0 and 10 step 1 }\n")
        #if os(Windows)
            let other = "linux"
        #else
            let other = "windows"
        #endif
        _ = try tool.file(
            "build.gesd",
            header + "sets: [set #base, files: ['schemas/Pose.gess'], set #generated, files: ['gen/Pose.gess']]\nsteps: [\n"
                + "  hash #pin, set: generated, root: 'Pose', output: 'out/pose.hash'\n"
                + "  layout #seed, set: base, allRoots: true, output: 'gen/Pose.gess', systems: [#\(other)]\n]\n"
        )
        let plan = tool.run(["build", "--plan", "pin"])
        XCTAssertEqual(plan.code, 0, plan.error)
        XCTAssertEqual(plan.output, "skip layout seed: only on \(other).\nges schema hash gen/Pose.gess --root Pose > out/pose.hash\n")
    }

    func testValidationStopsBeforeTheSteps() throws {
        _ = try tool.file("bot.ges", bot("scout"))
        _ = try tool.file(
            "build.gesd",
            header + "steps: [\n  compile #a, files: ['bot.ges'], output: 'out/a.gesb', together: true\n  compile #b, files: ['bot.ges'], folder: 'out'\n]\n"
        )
        let result = tool.run(["build"])
        XCTAssertEqual(result.code, 1)
        XCTAssertEqual(result.output, "")
        XCTAssertTrue(
            result.error.contains("build.gesd(4,43): error build.outputConflict: The folder 'out' of compile b holds 'out/a.gesb', which compile a writes.\n"),
            result.error
        )
        XCTAssertFalse(FileManager.default.fileExists(atPath: tool.directory.appendingPathComponent("out").path))
    }
}
