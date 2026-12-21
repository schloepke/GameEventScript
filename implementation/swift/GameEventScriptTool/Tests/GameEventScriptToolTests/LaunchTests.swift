// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import XCTest

@testable import GameEventScriptTool

/// Verifies `ges launch`, like the C# CLI tests; scripts/test-cli-build.py holds the expectations both CLIs share, including
/// the interrupt.
final class LaunchTests: XCTestCase {
    private let header = ":Schema(:GesBuild)\n"
    // swift-corelibs-xctest on Linux creates a test case only from a name and a closure.
    #if canImport(Darwin)
        private let tool = ToolTests()
    #else
        private let tool = ToolTests(name: "LaunchTests.tool", testClosure: { _ in })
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

    func testEndedProcessesFinishWithTheirGroup() throws {
        let ended = DispatchSemaphore(value: 0)
        let (started, failure) = LaunchProcess.start(
            name: "child",
            path: "/bin/sh",
            program: "sh",
            arguments: ["-c", "(sleep 1) & exit 0"],
            directory: tool.directory.path,
            environment: [:],
            write: { _, _ in },
            ended: { _ in ended.signal() }
        )
        let process = try XCTUnwrap(started, failure ?? "")
        XCTAssertEqual(ended.wait(timeout: .now() + 10), .success)
        XCTAssertFalse(process.finished, "A process of the group still runs.")
        XCTAssertTrue(process.running)
        let deadline = Date().addingTimeInterval(10)
        while !process.finished && Date() < deadline { usleep(20_000) }
        XCTAssertTrue(process.finished)
        XCTAssertFalse(process.running)
        process.send(SIGKILL)
        XCTAssertTrue(process.waitForOutput(Date().addingTimeInterval(10)))
    }

    func testOneProcessEndingStopsTheOthers() throws {
        _ = try tool.file(
            "build.gesd",
            header + "steps: [run #prepare, program: 'sh', arguments: ['-c', 'echo prepared']]\ntargets: [target #play { prepare }]\nlaunches: [\n"
                + "  launch #pair, build: play {\n"
                + "    process #server, program: 'sh', arguments: ['-c', 'trap \"echo stopping; exit 0\" INT; echo listening; touch ready; while true; do sleep 0.05; done']\n"
                + "    process #client, program: 'sh', arguments: ['-c', 'while [ ! -f ready ]; do sleep 0.02; done; echo done >&2; exit 4']\n  }\n]\n"
        )
        let result = tool.run(["launch", "pair"])
        XCTAssertEqual(result.code, 4, result.error)
        XCTAssertTrue(result.output.hasPrefix("Build build.gesd, target play: 1 step.\nrun prepare: sh -c 'echo prepared'\nprepare | prepared\nrun prepare: done.\n"), result.output)
        // The processes' lines interleave with the CLI's own in the order they arrive, so each is compared on its own.
        let lines = result.output.split(separator: "\n", omittingEmptySubsequences: false)
        XCTAssertTrue(
            lines.filter { !$0.hasPrefix("server | ") }.joined(separator: "\n").hasSuffix(
                "Launch build.gesd, pair: 2 processes.\n"
                    + "process server: sh -c 'trap \"echo stopping; exit 0\" INT; echo listening; touch ready; while true; do sleep 0.05; done'\n"
                    + "process client: sh -c 'while [ ! -f ready ]; do sleep 0.02; done; echo done >&2; exit 4'\n"
                    + "process server: stopped.\n"
            ),
            result.output
        )
        XCTAssertTrue(
            lines.filter { $0.hasPrefix("server | ") || $0.hasPrefix("process server: stopped") }.joined(separator: "\n")
                .hasSuffix("server | listening\nserver | stopping\nprocess server: stopped."),
            result.output
        )
        XCTAssertEqual(
            result.error,
            "client | done\nprocess client: ended with exit code 4.\nbuild.gesd: error build.processEnded: Launch pair stopped: process client ended with exit code 4.\n"
        )
    }

    func testParametersFlagsAndTheRestFillTheArguments() throws {
        _ = try tool.file(
            "build.gesd",
            header + "variables: [variable #tool, default: 'sh']\nsteps: [run #prepare, program: 'sh', arguments: ['-c', 'echo prepared']]\n"
                + "targets: [target #play { prepare }]\nlaunches: [\n"
                + "  launch #play, build: play, parameters: [[name: #port, default: '4000'], [name: #mode], [name: #verbose, kind: #flag, value: '-v']] {\n"
                + "    process #server, program: '{tool}', arguments: ['server.sh', '{verbose}', '--port={port}', '{mode}'], directory: 'srv', environment: ['PORT={port}']\n"
                + "    process #client, program: 'client', arguments: ['{verbose}'], rest: true\n"
                + "    process #win, program: 'win.exe', systems: [#windows]\n  }\n]\n"
        )
        let plan = tool.run(["launch", "play", "--plan", "--mode", "", "--port=5", "--", "a b", "c"])
        XCTAssertEqual(plan.code, 0, plan.error)
        XCTAssertEqual(
            plan.output,
            "sh -c 'echo prepared'\nprocess server: (cd srv && PORT=5 sh server.sh --port=5)\nprocess client: client 'a b' c\nskip process win: only on windows.\n"
        )
        let flagged = tool.run(["launch", "play", "--plan", "--no-build", "--verbose", "--mode", "fast", "--set", "tool=bash"])
        XCTAssertEqual(flagged.output, "process server: (cd srv && PORT=4000 bash server.sh -v --port=4000 fast)\nprocess client: client -v\nskip process win: only on windows.\n")
        let list = tool.run(["launch"])
        XCTAssertEqual(list.output, "Launches in build.gesd:\n  play [--port <value>] --mode <value> [--verbose]: builds play, starts server, client, win (only on windows).\n")
        let missing = tool.run(["launch", "play"])
        XCTAssertEqual(missing.code, 2)
        XCTAssertEqual(missing.error, "error cli.usage: The launch play needs --mode <value>. Run 'ges launch --help' for usage.\n")
    }

    func testGesdArgumentsAfterParametersAreTheirValues() throws {
        let text =
            header + "steps: []\nlaunches: [\n"
            + "  launch #play, parameters: [[name: #config], [name: #verbose, kind: #flag, value: '-v']] {\n"
            + "    process #server, program: 'sh', arguments: ['{config}', '{verbose}']\n  }\n]\n"
        _ = try tool.file("build.gesd", text)
        _ = try tool.file("sub/build.gesd", text)
        let value = tool.run(["launch", "play", "--plan", "--config", "game.gesd"])
        XCTAssertEqual(value.code, 0, value.error)
        XCTAssertEqual(value.output, "process server: sh game.gesd\n")
        XCTAssertEqual(tool.run(["launch", "sub/build.gesd", "play", "--plan", "--config", "game.gesd"]).output, "process server: (cd sub && sh game.gesd)\n")
        XCTAssertEqual(tool.run(["launch", "play", "--plan", "--config", "a.gesd", "--verbose", "sub/build.gesd"]).output, "process server: (cd sub && sh a.gesd -v)\n")
        let twice = tool.run(["launch", "build.gesd", "play", "--verbose", "sub/build.gesd"])
        XCTAssertEqual(twice.code, 2)
        XCTAssertEqual(twice.error, "error cli.usage: Specify one build file. Run 'ges launch --help' for usage.\n")
        XCTAssertTrue(FileManager.default.changeCurrentDirectoryPath(tool.directory.appendingPathComponent("sub").path))
        XCTAssertEqual(tool.run(["launch", "play", "--plan", "--config", "../build.gesd"]).output, "process server: sh ../build.gesd\n")
        try FileManager.default.removeItem(atPath: tool.directory.appendingPathComponent("sub/build.gesd").path)
        let file = tool.run(["launch", "play", "--plan", "--config", "../build.gesd"])
        XCTAssertEqual(file.code, 2)
        XCTAssertEqual(file.error, "error cli.usage: ../build.gesd was taken as the build file, so --config has no value; write --config=../build.gesd if it is the value. Run 'ges launch --help' for usage.\n")
    }

    func testWatchRestartsTheProcessesOfChangedSteps() throws {
        _ = try tool.file(
            "build.gesd",
            header
                + "steps: [run #config, program: 'sh', arguments: ['-c', 'mkdir -p out && cp config.txt out/config.txt && ! grep -q bad out/config.txt'], inputs: ['config.txt'], outputs: ['out/config.txt']]\n"
                + "targets: [target #all { config }]\nlaunches: [\n  launch #dev, build: all {\n"
                + "    process #server, program: 'sh', arguments: ['-c', 'trap \"echo stopping; exit 0\" INT; echo $$ > server.pid; echo \"serving $(cat out/config.txt)\"; while true; do sleep 0.05; done'], restart: [config]\n"
                + "    process #viewer, program: 'sh', arguments: ['-c', 'trap \"echo stopping; exit 0\" INT; echo $$ > viewer.pid; echo viewing; while true; do sleep 0.05; done']\n  }\n]\n"
        )
        _ = try tool.file("config.txt", "a\n")
        for option in ["--plan", "--no-build"] {
            let usage = tool.run(["launch", "dev", "--watch", option])
            XCTAssertEqual(usage.code, 2)
            XCTAssertTrue(usage.error.hasPrefix("error cli.usage: --watch "), usage.error)
        }

        let watch = WatchRun(["launch", "dev", "--watch"])
        XCTAssertTrue(watch.wait(for: "server | serving a"), watch.output + watch.error)
        XCTAssertTrue(watch.wait(for: "viewer | viewing"), watch.output + watch.error)
        XCTAssertTrue(watch.wait(for: "watch: waiting for changes."), watch.output + watch.error)
        _ = try tool.file("config.txt", "b\n")
        XCTAssertTrue(watch.wait(for: "server | serving b"), watch.output + watch.error)
        XCTAssertTrue(watch.wait(for: "watch: waiting for changes.", 2), watch.output + watch.error)
        XCTAssertTrue(watch.output.contains("watch: config.txt changed, rebuilding.\n"), watch.output)
        XCTAssertTrue(watch.output.contains("Built target all: 1 step done ("), watch.output)
        XCTAssertEqual(watch.count("process server: restarting."), 1)
        XCTAssertEqual(watch.count("viewer | viewing"), 1, "A process without a changed restart step keeps running.")
        _ = try tool.file("config.txt", "bad\n")
        XCTAssertTrue(watch.wait(for: "watch: waiting for changes.", 3), watch.output + watch.error)
        XCTAssertTrue(watch.error.contains("run config: failed with exit code 1.\n"), watch.error)
        XCTAssertEqual(watch.count("process server: restarting."), 1, "A failed build restarts nothing.")
        XCTAssertEqual(watch.interrupt(), 130)
        XCTAssertTrue(watch.output.contains("process server: stopped.\nprocess viewer: stopped.\n"), watch.output)
        for name in ["server.pid", "viewer.pid"] {
            let pid = try String(contentsOfFile: tool.directory.appendingPathComponent(name).path, encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines)
            XCTAssertNotEqual(kill(Int32(pid)!, 0), 0, "\(name) still runs.")
        }
    }

    func testParametersKeepNamesOfTheirOwn() throws {
        _ = try tool.file(
            "build.gesd",
            header + "variables: [variable #tool, default: 'sh']\nsteps: []\nlaunches: [\n"
                + "  launch #a, parameters: [[name: #plan], [name: #root], [name: #tool]] {\n    process #p, program: 'sh'\n  }\n]\n"
        )
        let result = tool.run(["launch", "a"])
        XCTAssertEqual(result.code, 1)
        XCTAssertEqual(
            result.error,
            "build.gesd(5,34): error build.duplicateName: 'plan' is an option of ges launch.\n"
                + "build.gesd(5,49): error build.duplicateName: 'root' names a variable; a parameter of the launch a takes a name of its own.\n"
                + "build.gesd(5,64): error build.duplicateName: 'tool' names a variable; a parameter of the launch a takes a name of its own.\n"
        )
    }
}
