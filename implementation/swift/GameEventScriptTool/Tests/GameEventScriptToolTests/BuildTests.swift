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
        _ = FileManager.default.changeCurrentDirectoryPath(previous)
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

    func testAbsolutePathsKeepTheirRoot() {
        XCTAssertEqual(BuildGlob.normalize("/a/../b"), "/b")
        XCTAssertEqual(BuildGlob.normalize("/.."), "/")
        XCTAssertEqual(BuildGlob.literalBase("/x/*.ges"), "/x")
        XCTAssertTrue(BuildGlob.matches("/x/**/*.ges", "/x/y/a.ges"))
    }

    func testVariablesReplaceTheirNames() throws {
        _ = try tool.file("a.txt", "a\n")
        _ = try tool.file(
            "build.gesd",
            header + "variables: [variable #tool, default: 'sh']\nsteps: [\n  copy #c, files: ['a.txt'], folder: '{root}/out/{system}-{architecture}'\n"
                + "  run #r, program: '{tool}', arguments: ['{{tool}}', '{exe}x']\n]\n"
        )
        let folder = "out/\(BuildFile.system)-\(BuildFile.architecture)"
        let plan = tool.run(["build", "--plan"])
        XCTAssertEqual(plan.code, 0, plan.error)
        XCTAssertEqual(plan.output, "copy c: a.txt into \(folder).\nsh '{tool}' x\n")
        let copy = tool.run(["build", "c"])
        XCTAssertEqual(copy.code, 0, copy.error)
        XCTAssertTrue(copy.output.contains("copy c: 1 file copied to \(folder)."), copy.output)
        XCTAssertTrue(FileManager.default.fileExists(atPath: tool.directory.appendingPathComponent(folder + "/a.txt").path))

        _ = try tool.file("build.gesd", header + "steps: [copy #c, files: ['a.txt'], folder: 'out/{target}']\n")
        let unknown = tool.run(["build", "--plan"])
        XCTAssertEqual(unknown.code, 1)
        XCTAssertEqual(unknown.error, "build.gesd(2,44): error build.unknownVariable: 'target' names no variable; declare it under variables.\n")
    }

    func testHeadersStandOnceAndInOrder() {
        let missing = "build.missingHeader: 'B' is missing in the first 3 lines."
        let order = "build.missingHeader: The header lines do not stand once each and in order in the first 3 lines."
        let cases: [(String, String?)] = [
            ("A\nB", nil), ("\u{FEFF}// A\r\n\r\n// B\r\n", nil), ("#!\r# A\r# B\r", nil), ("A\nB\nx\nA\n", nil),
            ("\n\nA\nB\n", missing), ("A\nb\n", missing), ("B\nA\n", order), ("A B\n", order), ("A\nB\nB\n", order), ("A\nA B\nB", order),
            ("", "build.missingHeader: 'A' is missing in the first 3 lines."),
        ]
        for (text, expected) in cases { XCTAssertEqual(BuildContext.headerFinding(Array(text.utf8), ["A", "B"], 3), expected, text) }
        XCTAssertEqual(
            BuildContext.headerFinding(Array("e\u{301}".utf8), ["\u{E9}"], 1),
            "build.missingHeader: '\u{E9}' is missing in the first line.",
            "The bytes count, not canonical equivalence."
        )
        XCTAssertEqual(BuildContext.headerFinding([0x41, 0x0A, 0xED, 0xA0, 0x80], ["A"], 1), "cli.invalidEncoding: Expected valid UTF-8.")
    }

    func testHeadersStepReportsEveryFile() throws {
        for (name, text) in [("a.ts", "// A\n"), ("b.ts", "\n"), ("c.ts", "\n")] { _ = try tool.file(name, text) }
        _ = try tool.file("build.gesd", header + "steps: [headers #license, lines: ['A'], files: ['*.ts'], within: 1]\n")
        let broken = tool.run(["build"])
        XCTAssertEqual(broken.code, 1)
        XCTAssertEqual(
            broken.error,
            "b.ts: error build.missingHeader: 'A' is missing in the first line.\nc.ts: error build.missingHeader: 'A' is missing in the first line.\nheaders license: failed.\n"
                + "build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license).\n"
        )
        XCTAssertEqual(try String(contentsOf: tool.directory.appendingPathComponent("b.ts"), encoding: .utf8), "\n")
        for name in ["b.ts", "c.ts"] { _ = try tool.file(name, "// A\n") }
        let fixed = tool.run(["build"])
        XCTAssertEqual(fixed.code, 0, fixed.error)
        XCTAssertTrue(fixed.output.contains("headers license: 3 files checked."), fixed.output)
        XCTAssertTrue(tool.run(["build"]).output.contains("headers license: up to date."))
    }

    func testCopiesShareFoldersAndKeepPermissions() throws {
        let binary = try tool.file("bin/tool", "#!/bin/sh\n")
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: binary)
        _ = try tool.file("data/a.txt", "a\n")
        _ = try tool.file(
            "build.gesd",
            header + "steps: [\n  copy #binary, files: ['bin/tool'], folder: 'dist', clean: true\n"
                + "  copy #data, files: ['data/**'], base: '.', folder: 'dist', after: [binary]\n]\n"
        )
        _ = try tool.file("dist/stale.txt", "old\n")
        let result = tool.run(["build"])
        XCTAssertEqual(result.code, 0, result.error)
        XCTAssertTrue(result.output.contains("copy binary: 1 file copied to dist, 1 removed.\ncopy data: 1 file copied to dist."), result.output)
        XCTAssertFalse(FileManager.default.fileExists(atPath: tool.directory.appendingPathComponent("dist/stale.txt").path))
        let mode = try FileManager.default.attributesOfItem(atPath: tool.directory.appendingPathComponent("dist/tool").path)[.posixPermissions] as? NSNumber
        XCTAssertEqual(mode?.intValue, 0o755)
        let again = tool.run(["build", "--check"])
        XCTAssertEqual(again.code, 0, again.error)
        XCTAssertTrue(again.output.contains("copy binary: dist unchanged (1 file).\ncopy data: dist unchanged (1 file)."), again.output)
    }

    func testRunStepsPrefixTheirOutput() throws {
        _ = try tool.file(
            "build.gesd",
            header + "steps: [\n  run #say, program: 'sh', arguments: ['-c', 'echo out; echo err >&2; printf last']\n"
                + "  run #late, program: 'sh', arguments: ['-c', 'exec >&-; sleep 0.2; echo late >&2'], after: [say]\n"
                + "  run #stop, program: '/bin/sh', arguments: ['-c', 'exit 4'], after: [late]\n]\n"
        )
        let result = tool.run(["build"])
        XCTAssertEqual(result.code, 1)
        XCTAssertEqual(
            result.output,
            "Build build.gesd, all steps: 3 steps.\nrun say: sh -c 'echo out; echo err >&2; printf last'\nsay | out\nsay | last\nrun say: done.\n"
                + "run late: sh -c 'exec >&-; sleep 0.2; echo late >&2'\nrun late: done.\nrun stop: /bin/sh -c 'exit 4'\n"
        )
        XCTAssertEqual(result.error, "say | err\nlate | late\nrun stop: failed with exit code 4.\nbuild.gesd: error build.stepFailed: Build failed: 1 step failed (run stop).\n")
    }

    func testSecondBuildIsUpToDate() throws {
        _ = try tool.file("World.gess", "schema :Pose as { x: :Number between 0 and 10 step 1 }\n")
        _ = try tool.file("bots/scout.ges", bot("scout"))
        _ = try tool.file(
            "build.gesd",
            header + "sets: [set #world, files: ['World.gess']]\nsteps: [\n  layout #types, set: world, allRoots: true, output: 'out/types.json'\n"
                + "  compile #programs, files: ['bots/*.ges'], folder: 'out/programs'\n  scripts #bots, files: ['bots/*.ges']\n]\n"
        )
        let first = tool.run(["build"])
        XCTAssertEqual(first.code, 0, first.error)
        XCTAssertTrue(first.output.contains("Built all steps: 3 steps done ("), first.output)
        let second = tool.run(["build"])
        XCTAssertEqual(second.code, 0, second.error)
        XCTAssertTrue(
            second.output.contains("layout types: up to date.\ncompile programs: up to date.\nscripts bots: up to date.\nBuilt all steps: 0 steps done, 3 up to date ("),
            second.output
        )
        let statePath = tool.directory.appendingPathComponent(".ges-build/state.json").path
        let state = try String(contentsOfFile: statePath, encoding: .utf8)
        XCTAssertNotNil(
            state.range(of: #"^\{"steps":\{"bots":"[0-9a-f]{64}","programs":"[0-9a-f]{64}","types":"[0-9a-f]{64}"\},"version":1\}\n$"#, options: .regularExpression),
            state
        )
        XCTAssertEqual(try String(contentsOfFile: tool.directory.appendingPathComponent(".ges-build/.gitignore").path, encoding: .utf8), "*\n")

        // Keys name paths relative to the build file, so another current directory finds the steps up to date too.
        XCTAssertTrue(FileManager.default.changeCurrentDirectoryPath(tool.directory.appendingPathComponent("bots").path))
        let elsewhere = tool.run(["build", "../build.gesd"])
        XCTAssertTrue(FileManager.default.changeCurrentDirectoryPath(tool.directory.path))
        XCTAssertEqual(elsewhere.code, 0, elsewhere.error)
        XCTAssertTrue(elsewhere.output.contains("Built all steps: 0 steps done, 3 up to date ("), elsewhere.output)

        // --check and --plan neither read nor write the state.
        let check = tool.run(["build", "--check"])
        XCTAssertEqual(check.code, 0, check.error)
        XCTAssertTrue(check.output.contains("layout types: out/types.json unchanged."), check.output)
        XCTAssertEqual(try String(contentsOfFile: statePath, encoding: .utf8), state)
    }

    // Another CLI, also one with the same version, runs every step again, and a CLI whose identity is unknown runs every step
    // and forgets its key. The build runs in process, with the identity injected.
    func testAnotherCliRunsEveryStepAgain() throws {
        _ = try tool.file("World.gess", "schema :Pose as { x: :Number between 0 and 10 step 1 }\n")
        _ = try tool.file(
            "build.gesd",
            header + "sets: [set #world, files: ['World.gess']]\nsteps: [layout #types, set: world, allRoots: true, output: 'out/types.json']\n"
        )
        let saved = BuildState.tool
        defer { BuildState.tool = saved }
        let statePath = tool.directory.appendingPathComponent(".ges-build/state.json").path

        func build(_ identity: String?) -> String {
            BuildState.tool = identity
            let result = tool.run(["build"])
            XCTAssertEqual(result.code, 0, result.error)
            return result.output
        }

        XCTAssertFalse(build("ges test 1").contains("up to date"))
        XCTAssertTrue(build("ges test 1").contains("layout types: up to date."))
        let recorded = try String(contentsOfFile: statePath, encoding: .utf8)
        XCTAssertFalse(build("ges test 2").contains("up to date"))
        XCTAssertNotEqual(try String(contentsOfFile: statePath, encoding: .utf8), recorded)
        XCTAssertTrue(build("ges test 2").contains("layout types: up to date."))

        // Without an identity every step runs and the state forgets it.
        XCTAssertFalse(build(nil).contains("up to date"))
        XCTAssertFalse(build(nil).contains("up to date"))
        XCTAssertEqual(try String(contentsOfFile: statePath, encoding: .utf8), "{\"steps\":{},\"version\":1}\n")
    }

    #if os(Linux)
        func testBuildIdsComeFromElfNotes() throws {
            XCTAssertEqual(BuildState.buildId("/proc/self/exe")?.isEmpty, false, "Swift links Linux executables with a build ID.")
            XCTAssertNil(BuildState.buildId(try tool.file("plain.txt", "no ELF file\n")))
        }
    #endif

    func testChangesRunTheirStepsAgain() throws {
        _ = try tool.file("World.gess", "parameter width: :Quantity(m)\nschema :Pose as { x: :Quantity(m) between 0m and width step 1m }\n")
        _ = try tool.file("bots/scout.ges", bot("scout"))
        _ = try tool.file(
            "build.gesd",
            header + "variables: [variable #mode, default: 'debug']\nsets: [set #world, files: ['World.gess'], parameters: [width: 40m]]\nsteps: [\n"
                + "  layout #types, set: world, allRoots: true, output: 'out/types.json'\n  compile #programs, files: ['bots/*.ges'], folder: 'out/programs'\n"
                + "  run #stamp, program: 'sh', arguments: ['-c', 'echo \"$0\" > out/stamp.txt', '{mode}'], inputs: ['out/types.json'], outputs: ['out/stamp.*']\n]\n"
        )
        XCTAssertEqual(tool.run(["build"]).code, 0)
        try assertRuns(["programs"]) { _ = try tool.file("bots/scout.ges", bot("scout2")) }
        try assertRuns(["types"]) { _ = try tool.file("out/types.json", "{}\n") }
        try assertRuns(["programs"]) { try FileManager.default.removeItem(at: tool.directory.appendingPathComponent("out/programs/scout.gesb")) }
        try assertRuns(["stamp"]) { _ = try tool.file("out/stamp.txt", "edited\n") }
        try assertRuns([]) { _ = try tool.file("out/note.md", "not an output\n") }
        try assertRuns(["stamp"]) { _ = try tool.file("out/stamp.old", "an output\n") }
        try assertRuns(["stamp"], ["--set", "mode=release"]) {}
        XCTAssertEqual(try String(contentsOfFile: tool.directory.appendingPathComponent("out/stamp.txt").path, encoding: .utf8), "release\n")
        try assertRuns(["types", "stamp"], ["--param", "width=50m"]) {}
        try assertRuns(["types", "stamp"]) {}
        try assertRuns([]) {}
    }

    func testForceDamageAndFailuresRunStepsAgain() throws {
        let valid = "schema :Pose as { x: :Number between 0 and 10 step 1 }\n"
        _ = try tool.file("World.gess", valid)
        _ = try tool.file(
            "build.gesd",
            header + "sets: [set #world, files: ['World.gess']]\nsteps: [\n  layout #types, set: world, allRoots: true, output: 'out/types.json'\n"
                + "  run #always, program: 'sh', arguments: ['-c', 'echo ran']\n]\n"
        )
        XCTAssertEqual(tool.run(["build"]).code, 0)
        try assertRuns(["always"]) {}
        try assertRuns(["types", "always"], ["--force"]) {}
        try assertRuns(["types", "always"]) { _ = try tool.file(".ges-build/state.json", "{\"steps\":{\"types\":\"x\"},\"version\":1}\n") }
        try assertRuns(["types", "always"]) { _ = try tool.file(".ges-build/state.json", "{\"steps\":{},\"version\":2}\n") }
        try assertRuns(["always"]) {}
        // A damaged entry empties the whole state, also the valid entries before it.
        let stored = try String(contentsOfFile: tool.directory.appendingPathComponent(".ges-build/state.json").path, encoding: .utf8)
        try assertRuns(["types", "always"]) {
            _ = try tool.file(".ges-build/state.json", stored.replacingOccurrences(of: "},\"version\"", with: ",\"zz\":\"x\"},\"version\""))
        }
        try assertRuns(["always"]) {}

        _ = try tool.file("World.gess", "schema :Pose as { x: :Nmber }\n")
        XCTAssertEqual(tool.run(["build", "types"]).code, 1)
        XCTAssertFalse(try String(contentsOfFile: tool.directory.appendingPathComponent(".ges-build/state.json").path, encoding: .utf8).contains("types"))
        _ = try tool.file("World.gess", valid)
        let again = tool.run(["build", "types"])
        XCTAssertEqual(again.code, 0, again.error)
        XCTAssertTrue(again.output.contains("layout types: out/types.json unchanged."), again.output)
    }

    func testWatchBuildsTheChangedStepsAgain() throws {
        let build =
            header + "steps: [\n"
            + "  run #join, program: 'sh', arguments: ['-c', 'mkdir -p out && cat src/*.txt > out/all.txt && ! grep -q fail out/all.txt && echo joined'], inputs: ['src/*.txt'], outputs: ['out/all.txt']\n"
            + "  run #count, program: 'sh', arguments: ['-c', 'wc -l < out/all.txt | tr -d \" \"'], inputs: ['out/all.txt']\n"
            + "  run #other, program: 'sh', arguments: ['-c', 'echo other'], inputs: ['other.txt']\n]\n"
        _ = try tool.file("build.gesd", build)
        _ = try tool.file("src/a.txt", "a\n")
        _ = try tool.file("other.txt", "o\n")
        for option in ["--check", "--plan"] {
            let usage = tool.run(["build", "--watch", option])
            XCTAssertEqual(usage.code, 2)
            XCTAssertEqual(usage.error, "error cli.usage: --watch builds again when files change; it does not go with --check or --plan. Run 'ges build --help' for usage.\n")
        }

        let watch = WatchRun(["build", "--watch"])
        XCTAssertTrue(watch.wait(for: "watch: waiting for changes."), watch.output + watch.error)
        _ = try tool.file("src/b.txt", "b\n")
        XCTAssertTrue(watch.wait(for: "watch: waiting for changes.", 2), watch.output + watch.error)
        XCTAssertTrue(
            watch.output.contains(
                "watch: waiting for changes.\nwatch: src/b.txt changed, rebuilding.\nBuild build.gesd, all steps: 2 steps.\n"
                    + "run join: sh -c 'mkdir -p out && cat src/*.txt > out/all.txt && ! grep -q fail out/all.txt && echo joined'\njoin | joined\nrun join: done.\n"
                    + "run count: sh -c 'wc -l < out/all.txt | tr -d \" \"'\ncount | 2\nrun count: done.\nBuilt all steps: 2 steps done ("
            ),
            watch.output
        )
        XCTAssertEqual(watch.count("other | other"), 1, "A step whose inputs did not change does not run again.")
        _ = try tool.file("src/a.txt", "fail\n")
        XCTAssertTrue(watch.wait(for: "watch: waiting for changes.", 3), watch.output + watch.error)
        XCTAssertTrue(watch.error.contains("run join: failed with exit code 1.\nbuild.gesd: error build.stepFailed: Build failed: 1 step failed (run join), 1 step not run.\n"), watch.error)
        _ = try tool.file("build.gesd", header + "steps: [x]\n")
        XCTAssertTrue(watch.wait(for: "watch: waiting for changes.", 4), watch.output + watch.error)
        XCTAssertTrue(watch.error.contains("watch: build.gesd has errors; the previous version stays in use.\n"), watch.error)
        _ = try tool.file("src/a.txt", "a\n")
        _ = try tool.file("build.gesd", build.replacingOccurrences(of: "echo other", with: "echo again"))
        XCTAssertTrue(watch.wait(for: "watch: waiting for changes.", 5), watch.output + watch.error)
        XCTAssertTrue(watch.output.contains("watch: build.gesd changed, reloading.\nBuild build.gesd, all steps: 3 steps.\n"), watch.output)
        XCTAssertEqual(watch.count("other | again"), 1)
        XCTAssertEqual(watch.interrupt(), 130)
    }

    func testInputsChangedWhileRunningRunTheStepAgain() throws {
        _ = try tool.file("in.txt", "1\n")
        _ = try tool.file("build.gesd", header + "steps: [run #grow, program: 'sh', arguments: ['-c', 'echo 2 >> in.txt'], inputs: ['in.txt']]\n")
        XCTAssertEqual(tool.run(["build"]).code, 0)
        try assertRuns(["grow"]) {}
        try assertRuns(["grow"]) {}
    }

    func testRecordsKeepTheStepsOfOtherBuilds() throws {
        let other = String(repeating: "0", count: 64)
        _ = try tool.file("in.txt", "1\n")
        // The step writes the state as another build recording the step theirs would while this one runs.
        _ = try tool.file("theirs.json", "{\"steps\":{\"theirs\":\"\(other)\"},\"version\":1}\n")
        _ = try tool.file(
            "build.gesd",
            header + "steps: [\n"
                + "  run #mine, program: 'sh', arguments: ['-c', 'mkdir -p .ges-build && cp theirs.json .ges-build/state.json'], inputs: ['in.txt']\n"
                + "  run #theirs, program: 'sh', arguments: ['-c', 'echo theirs'], inputs: ['in.txt']\n]\n"
        )
        let result = tool.run(["build", "mine"])
        XCTAssertEqual(result.code, 0, result.error)
        let state = try String(contentsOfFile: tool.directory.appendingPathComponent(".ges-build/state.json").path, encoding: .utf8)
        XCTAssertNotNil(state.range(of: "^\\{\"steps\":\\{\"mine\":\"[0-9a-f]{64}\",\"theirs\":\"\(other)\"\\},\"version\":1\\}\n$", options: .regularExpression), state)
    }

    func testConcurrentRecordsKeepEveryStep() throws {
        let count = 24
        let steps = (0..<count).map { "step" + ($0 < 10 ? "0" : "") + String($0) }
        let directory = tool.directory.path
        for round in 0..<3 {
            let key = String(repeating: "a", count: 63) + String(round, radix: 16)
            DispatchQueue.concurrentPerform(iterations: count) { index in
                let io = ToolIO(output: { _ in }, error: { _ in }, input: { nil }, inputTerminal: false, outputTerminal: false, errorTerminal: false, noColor: true)
                BuildState.read(directory, directory, steps, io).record(steps[index], key)
            }
            let expected = "{\"steps\":{" + steps.map { "\"\($0)\":\"\(key)\"" }.joined(separator: ",") + "},\"version\":1}\n"
            XCTAssertEqual(try String(contentsOfFile: directory + "/.ges-build/state.json", encoding: .utf8), expected, "Round \(round) lost entries.")
        }
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: directory + "/.ges-build").sorted(), [".gitignore", "state.json", "state.lock"])
    }

    func testLinkedInputsCountWithTheirTarget() throws {
        _ = try tool.file("real.txt", "one\n")
        try FileManager.default.createSymbolicLink(atPath: tool.directory.appendingPathComponent("linked.txt").path, withDestinationPath: "real.txt")
        _ = try tool.file(
            "build.gesd",
            header + "steps: [\n  copy #dist, files: ['linked.txt'], folder: 'dist'\n"
                + "  run #show, program: 'sh', arguments: ['-c', 'cat linked.txt'], inputs: ['linked.txt']\n]\n"
        )
        XCTAssertEqual(tool.run(["build"]).code, 0)
        try assertRuns([]) {}
        try assertRuns(["dist", "show"]) { _ = try tool.file("real.txt", "two\n") }
        XCTAssertEqual(try String(contentsOfFile: tool.directory.appendingPathComponent("dist/linked.txt").path, encoding: .utf8), "two\n")
        try assertRuns(["dist", "show"]) {
            try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: tool.directory.appendingPathComponent("real.txt").path)
        }
        try assertRuns([]) {}

        try FileManager.default.removeItem(at: tool.directory.appendingPathComponent("real.txt"))
        let dangling = tool.run(["build"])
        XCTAssertEqual(dangling.code, 1, dangling.output)
        XCTAssertTrue(dangling.error.contains("build.noMatch"), dangling.error)
    }

    // Changes the project, builds it and checks which steps ran; every other step is up to date.
    private func assertRuns(_ steps: [String], _ options: [String] = [], file: StaticString = #filePath, line: UInt = #line, _ change: () throws -> Void) throws {
        try change()
        let result = tool.run(["build"] + options)
        XCTAssertEqual(result.code, 0, result.error, file: file, line: line)
        let ran = result.output.split(separator: "\n").map(String.init).filter {
            $0.contains(": ") && !$0.contains(" | ") && !$0.hasPrefix("Buil") && !$0.hasSuffix(": up to date.") && !$0.hasSuffix(": done.")
        }.map { line in String(line[line.index(after: line.firstIndex(of: " ")!)..<line.firstIndex(of: ":")!]) }
        XCTAssertEqual(ran, steps, result.output, file: file, line: line)
    }
}

/// A `ges build --watch` or `ges launch --watch` running in this process on a thread of its own, with its output collected; the
/// tests stop it through its event queue instead of SIGINT to the test process.
final class WatchRun: @unchecked Sendable {
    private let lock = NSLock()
    private var stdout = ""
    private var stderr = ""
    private var code: Int?
    private let events = LaunchEvents()

    init(_ arguments: [String]) {
        let io = ToolIO(
            output: { [self] text in locked { stdout += text } },
            error: { [self] text in locked { stderr += text } },
            input: { nil },
            inputTerminal: false,
            outputTerminal: false,
            errorTerminal: false
        )
        let tool = Tool(io: io)
        tool.watchEvents = events
        let body = WatchBody { [self] in
            let result = tool.run(arguments)
            locked { code = result }
        }
        Thread { body.run() }.start()
    }

    private func locked<T>(_ body: () -> T) -> T {
        lock.lock()
        defer { lock.unlock() }
        return body()
    }

    var output: String { locked { stdout } }
    var error: String { locked { stderr } }

    /// How often stdout and stderr together printed the line.
    func count(_ line: String) -> Int {
        locked { (stdout + stderr).split(separator: "\n", omittingEmptySubsequences: false).filter { $0 == line }.count }
    }

    /// Waits until stdout and stderr together printed the line count times; false after 60 s or when the command ended.
    func wait(for line: String, _ times: Int = 1) -> Bool {
        let deadline = Date().addingTimeInterval(60)
        while Date() < deadline {
            if count(line) >= times { return true }
            if locked({ code }) != nil { return false }
            Thread.sleep(forTimeInterval: 0.02)
        }
        return false
    }

    /// Posts the interrupt that SIGINT posts and waits for the exit code.
    func interrupt() -> Int? {
        events.post(LaunchEvents.interrupt)
        let deadline = Date().addingTimeInterval(60)
        while Date() < deadline {
            if let code = locked({ code }) { return code }
            Thread.sleep(forTimeInterval: 0.02)
        }
        return nil
    }
}

/// A body for the watch's thread.
private final class WatchBody: @unchecked Sendable {
    private let body: () -> Void

    init(_ body: @escaping () -> Void) { self.body = body }

    func run() { body() }
}
