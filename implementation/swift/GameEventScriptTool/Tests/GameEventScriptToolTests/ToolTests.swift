// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptTool

final class ToolTests: XCTestCase {
    func testInteractiveUnknownTypeHasReadableDiagnostic() {
        let result = run(["run", "--interactive", "-q"], input: ["let x be [1, 2, 3]; let y be :Data(input: x)", ":quit"])
        XCTAssertEqual(result.code, 1)
        XCTAssertTrue(result.error.contains("validate.invalidTypeConstructor: Unknown type ':Data' in this program."), result.error)
        XCTAssertFalse(result.error.contains("program=,"), result.error)
    }

    func testCompilerErrorsExplainTheirCause() throws {
        let cases = [
            ("on Main(args) { let x be 1; let x be 2 }", "validate.duplicateVariable", "already declared in the current scope"),
            ("on Main(args) { emit ConsoleOut(missing) }", "validate.unresolvedVariable", "Unknown variable"),
            ("on Main(args) { emit ConsoleOut($missing) }", "validate.unresolvedConstant", "No constant named"),
            ("on Main(args) { emit after 10 Tick() }", "validate.invalidTypeConstructor", "requires a time quantity"),
            ("record :Data as { input: :List }\non Main(args) { let y be :Data(wrong: []) }", "validate.invalidTypeConstructor", "argument count and labels"),
        ]
        for (index, entry) in cases.enumerated() {
            let path = try file("diagnostic\(index).ges", entry.0)
            let result = run(["check", path])
            XCTAssertEqual(result.code, 1, result.error)
            XCTAssertTrue(result.error.contains(entry.1), result.error)
            XCTAssertTrue(result.error.contains(entry.2), result.error)
            XCTAssertFalse(result.error.contains("\(entry.1): \(entry.1)"), result.error)
        }
    }

    // check, compile and run print the compiler's warnings to stderr, also with --quiet, and keep the exit code; the console and
    // scenarios print none.
    func testCompilerWarningsGoToStandardError() throws {
        let schema = try file("target.gess", "schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 9\n")
        let source = try file("a.ges", "module m\non changeRequest(request) for @Target {\n  accept\n  reject\n}\non Main(args) { emit ConsoleOut('must not run') }\n")
        let other = try file("b.ges", "module m\non Other {\n  emit ConsoleOut('b')\n}\n")
        let scenario = try file("scenario.ges", "module scenario\non initialization { emit ConsoleOut('scenario') }\n")
        let warning = "\(source)(4,3): warning validate.unreachableStatement: No path reaches this statement after 'accept'.\n"
        for command in [["check", other, source], ["compile", other, source, "-o", directory.appendingPathComponent("m.gesb").path]] {
            let quiet = run(command + ["--schema", schema, "--messages", "off", "--quiet"])
            XCTAssertEqual(quiet.code, 0)
            XCTAssertEqual(quiet.output, "")
            XCTAssertEqual(quiet.error, warning)
            let report = run(command + ["--schema", schema, "--messages", "off"])
            XCTAssertEqual(report.code, 0)
            XCTAssertEqual(report.error, warning)
            XCTAssertFalse(report.output.contains("warning"), report.output)
        }

        // The CLI registers no source for @Target, so the program compiles with its warning and does not link.
        let link = "link: error link.invalidChangeRequestHandler: "
        let linked = run(["run", source, "--schema", schema, "--messages", "off", "--quiet"])
        XCTAssertEqual(linked.code, 1)
        XCTAssertEqual(linked.output, "")
        XCTAssertTrue(linked.error.hasPrefix(warning + link), linked.error)
        for mode in [["--interactive"], ["--scenario", scenario]] {
            let result = run(["run", source, "--schema", schema, "--quiet"] + mode)
            XCTAssertEqual(result.code, 1)
            XCTAssertTrue(result.error.hasPrefix(link), result.error)
        }

        // Errors and warnings stand in one list by position; the script fails for its error.
        _ = try file("a.ges", "module m\non changeRequest(request) for @Target {\n  accept\n  reject\n}\non Main(args) { emit ConsoleOut(missing) }\n")
        let failed = run(["check", source, "--schema", schema, "--messages", "off", "--quiet"])
        XCTAssertEqual(failed.code, 1)
        XCTAssertTrue(failed.error.hasPrefix(warning + "\(source)(6,33): error validate.unresolvedVariable: "), failed.error)
        let ranges = run(["check", source, "--schema", schema, "--messages", "off", "--quiet", "--ranges"])
        XCTAssertTrue(ranges.error.hasPrefix("\(source)(4,3,4,9): warning "), ranges.error)
        XCTAssertTrue(ranges.error.contains("\(source)(6,33,6,40): error "), ranges.error)
    }

    // What the CLI imports by itself, the levels of --messages and the note about them; the console and scenarios judge no message.
    func testMessagesAreJudgedAgainstWhatTheCliImports() throws {
        let schema = try file("contract.gess", "module contract\nmessage Hit(part: :Text)\n")
        let source = try file(
            "a.ges",
            "module m\nimport inbound Hit from contract\nimport outbound Hit from contract\non Main(args) { emit ConsoleOut('a')\n  emit ErrorCode(0)\n  emit Lost() }\non Main { emit ConsoleErr('b') }\n"
        )
        let scenario = try file("scenario.ges", "module scenario\non initialization { emit Main(args: []) }\n")
        let options = [source, "--schema", schema]

        func report(_ severity: String) -> String {
            "\(source)(6,8): \(severity) validate.undeliverableSend: Nothing takes the message Lost(). This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it.\n"
                + "\(source)(7,1): \(severity) validate.unreachableHandler: No message reaches the handler Main(). The closest is Main(args).\n"
        }

        let note = "note: Messages are checked against what schemas declare and imports bring. '--messages off' turns that off.\n"

        func check(_ arguments: [String], _ code: Int, _ output: String, _ error: String, line: UInt = #line) {
            let result = run(arguments)
            XCTAssertEqual(Int(result.code), code, "\(arguments)", line: line)
            XCTAssertEqual(result.output, output, "\(arguments)", line: line)
            XCTAssertEqual(result.error, error, "\(arguments)", line: line)
        }

        for command in ["check", "compile", "run"] {
            let output = command == "run" ? "a\n" : ""
            check([command] + options + ["--quiet"], 0, output, report("warning"))
            check([command] + options + ["--quiet", "--messages", "warn"], 0, output, report("warning"))
            check([command] + options + ["--quiet", "--messages", "off"], 0, output, "")
            // An error names its program, handler and arguments behind the text.
            let refused = run([command] + options + ["--quiet", "--messages", "error"])
            XCTAssertEqual(refused.code, 1)
            XCTAssertEqual(refused.output, "")
            XCTAssertEqual(refused.error.split(separator: "\n").map { String($0.prefix { $0 != "[" }).trimmingCharacters(in: .whitespaces) }, report("error").split(separator: "\n").map(String.init))
            XCTAssertTrue(run([command] + options).error.contains(report("warning") + note), command)
            XCTAssertFalse(run([command] + options + ["--messages", "warn"]).error.contains("note:"), command)
        }

        // A list of imports is the whole list for check and compile; run knows its own messages always.
        let listed = run(["check"] + options + ["--quiet", "--import", ""]).error.split(separator: "\n").map { String($0.dropFirst(source.count).prefix { $0 != ")" }) }
        XCTAssertEqual(listed, ["(4,1", "(4,22", "(5,8", "(6,8", "(7,1", "(7,16"])
        check(["check"] + options + ["--quiet", "--import", "inbound Main from ges.cli", "--import", "outbound Console by name from ges.cli"], 0, "", report("warning"))
        check(["run"] + options + ["--quiet", "--import", ""], 0, "a\n", report("warning"))

        // Scenarios and the console send what they like, so nothing is judged, and a level is no option there. A binary is not judged again.
        for mode in [["--interactive"], ["--scenario", scenario]] {
            XCTAssertEqual(run(["run"] + options + ["--quiet"] + mode, input: [":quit"]).error, "")
            let refused = run(["run"] + options + mode + ["--messages", "warn"])
            XCTAssertEqual(refused.code, 2)
            XCTAssertTrue(refused.error.contains("error cli.usage: --messages is available only when running Main; a scenario or the console exchanges further messages."), refused.error)
        }
        check(["run", source + "b", "--messages", "error", "--quiet"], 0, "a\n", "")
        for (level, message) in [(["--messages", "strict"], "Specify off, warn or error after --messages."), (["--messages", "off", "--messages", "off"], "Specify --messages only once.")] {
            let refused = run(["check"] + options + level)
            XCTAssertEqual(refused.code, 2)
            XCTAssertTrue(refused.error.contains("error cli.usage: \(message)"), refused.error)
        }
    }

    func testNumericProgramSelectorsAndLegacyAliases() throws {
        let source = try file("numeric.ges", "module inspect.selection\non Start { emit ConsoleOut('active') }")
        for selector in ["1", "@1"] {
            let result = run(["run", source, "--interactive", "-q"], input: [":list", ":source \(selector)", ":dump \(selector)", ":unload \(selector)", ":list", ":quit"])
            XCTAssertEqual(result.code, 0, result.error)
            XCTAssertTrue(result.error.contains("  1  inspect.selection"))
            XCTAssertTrue(result.error.contains("on Start"))
            XCTAssertTrue(result.error.contains(".segment code"))
            XCTAssertTrue(result.error.contains("Loaded programs (0):"))
        }
        for selector in ["0", "999999999999999999999999999999"] {
            let result = run(["run", source, "--interactive", "-q"], input: [":unload \(selector)", "emit Start", ":quit"])
            XCTAssertEqual(result.code, 1)
            XCTAssertEqual(result.output, "active\n")
        }
    }

    var directory: URL!

    override func setUpWithError() throws {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<6 { root.deleteLastPathComponent() }
        directory = root.appendingPathComponent("artifacts/swift/tool-tests/\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    }

    override func tearDownWithError() throws { try FileManager.default.removeItem(at: directory) }

    func file(_ name: String, _ text: String) throws -> String {
        let path = directory.appendingPathComponent(name)
        try FileManager.default.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data(text.utf8).write(to: path)
        return path.path
    }

    struct Result {
        let code: Int
        let output: String
        let error: String
    }

    func run(_ arguments: [String], input: [String] = [], noColor: Bool = false, beforeInput: ((String) throws -> Void)? = nil) -> Result {
        var stdout = ""
        var stderr = ""
        var lines = input
        let io = ToolIO(
            output: { stdout += $0 },
            error: { stderr += $0 },
            input: {
                guard !lines.isEmpty else { return nil }
                let line = lines.removeFirst()
                try beforeInput?(line)
                return line
            },
            inputTerminal: false,
            outputTerminal: false,
            errorTerminal: false,
            noColor: noColor
        )
        return Result(code: Tool(io: io).run(arguments), output: stdout, error: stderr)
    }

    func testRunReportsEveryMissingExtensionCallSite() throws {
        let source = try file("game.ges", "on initialization {\n    publish First(value: :probe.missing(1))\n    publish Second(value: :probe.missing(2))\n}\n")
        let schema = try file("probe.gess", "extension :probe { function missing(_ value: :Number) → :Number }\n")
        let result = run(["run", source, "--schema", schema])
        XCTAssertEqual(result.code, 1)
        XCTAssertTrue(result.error.contains("game.ges(2,26): error link.missingExtension: Unknown extension :probe.missing(_)"), result.error)
        XCTAssertTrue(result.error.contains("game.ges(3,27): error link.missingExtension: Unknown extension :probe.missing(_)"), result.error)
        XCTAssertEqual(result.output, "")
    }

    func testSchemaFormatWritesRemovalPolicies() throws {
        let formatted =
            "handle @A of :S with id :Number integer between 0 and 9\n\nhandle @B of :S keyed by @A conflicts keep without overwrite on remove cascade\n\nhandle @C of :S keyed by @A on remove restrict\n\nhandle @D of :S keyed by @A on remove keep\n\nhandle @E of :S keyed by @A\n"
        let source = try file(
            "roots.gess",
            "handle @A of :S with id :Number integer between 0 and 9\nhandle @B of :S keyed by @A conflicts keep\n  without   overwrite\n  on  remove   cascade\nhandle @C of :S keyed by @A on remove restrict\nhandle @D of :S keyed by @A on remove keep\nhandle @E of :S keyed by @A\n"
        )
        XCTAssertEqual(run(["schema", "format", source]).output, formatted)
    }

    func testSchemaFormatWritesLeaseTypes() throws {
        let formatted =
            "constant $grace be 60s\n\nhandle @A of :S with id :Number integer between 0 and 9\n\nhandle @B of :S leases @A idle 900s grace $grace\n\nhandle @C of :S leases @D idle 1500000ms\n\nhandle @E of :S leases @F idle 10s grace 0s\n"
        let source = try file(
            "leases.gess",
            "constant $grace be 60s\nhandle @A of :S with id :Number integer between 0 and 9\nhandle @B of :S\n  leases   @A\n  idle  900s\n  grace   $grace\nhandle @C of :S leases @D idle 1500000ms\nhandle @E of :S leases @F idle 10s grace 0s\n"
        )
        XCTAssertEqual(run(["schema", "format", source]).output, formatted)
        XCTAssertEqual(run(["schema", "format", try file("formatted.gess", formatted)]).output, formatted)
    }

    func testSchemaFormatKeepsTrimmingInPlace() throws {
        let formatted =
            "network :Game as {\n  party viewer: @U\n  client sends Say reliable\n  trim text from client\n  server owns @U\n}\n\nschema :S as {\n"
            + "  a: :Text max 8 untrimmed name in names optional\n"
            + "  commentOfTheWorkflow: :Text\n    max 1024 untrimmed\n    path in source with roots state, parameters, questions\n    optional\n}\n"
        let source =
            "network :Game as {\n  party viewer: @U\n  client sends  Say reliable\n  trim   text from client // all\n  server owns @U\n}\nschema :S as {\n"
            + "  a: :Text max 8  untrimmed name in names optional\n"
            + "  commentOfTheWorkflow: :Text max 1024\n untrimmed path in source with roots state, parameters, questions optional\n}\n"
        for (name, text) in [("trim.gess", source), ("formatted.gess", formatted)] {
            let result = run(["schema", "format", try file(name, text)])
            XCTAssertEqual(result.code, 0, result.error)
            XCTAssertEqual(result.output, formatted)
        }
    }

    func testSchemaFormatWritesOwnsBlocks() throws {
        let formatted =
            "network :Game as {\n  party admin: :Boolean\n  server publishes :World latest\n  client subscribes @A(:P)\n  server owns @A {\n    as :P visible where party.admin or open\n    as @A sending state accepting changes from client where open visible where party.admin\n    attached @B accepting changes from client\n  }\n  server owns @C {\n    as @C\n  }\n  server owns @D as :P accepting changes from client where open\n}\n"
        let source = try file(
            "network.gess",
            "network   :Game as { party admin: :Boolean, server publishes :World latest, client subscribes @A( :P ), server owns @A { as  :P visible where party.admin or\n open, as @A sending state accepting   changes from client where open visible where party.admin // all\n\n attached @B accepting changes from client }, server owns @C { as @C }, server owns @D as :P accepting changes from client where open }\n"
        )
        XCTAssertEqual(run(["schema", "format", source]).output, formatted)
        XCTAssertEqual(run(["schema", "format", try file("formatted.gess", formatted)]).output, formatted)
    }

    func testSchemaSharedConstantsSpanFiles() throws {
        let limits = try file("limits.gess", "shared   constant $cap be 7\nconstant $local be 1\n")
        let box = try file("box.gess", "schema :Crate as { n: :Number integer between 0 and $cap }\n")
        let clash = try file("clash.gess", "constant $cap be 3\n")
        let format = run(["schema", "format", limits])
        XCTAssertEqual(format.code, 0, format.error)
        XCTAssertEqual(format.output, "shared constant $cap be 7\nconstant $local be 1\n")
        let hash = run(["schema", "hash", limits, box, "--root", "Crate"])
        XCTAssertEqual(hash.code, 0, hash.error)
        let failed = run(["schema", "hash", limits, box, clash, "--root", "Crate"])
        XCTAssertEqual(failed.code, 1)
        XCTAssertTrue(failed.error.contains("clash.gess(1,1): error schema.duplicateName: Constant 'cap' shadows the shared constant at "), failed.error)
        XCTAssertTrue(failed.error.contains("limits.gess(1,1)."), failed.error)
    }

    func testSchemaFormatBreaksLongFieldsBeforeTheirClauses() throws {
        let formatted = """
            schema :N as {
              kind: :Tag(#row) block word
              children: :List(view: :Text max 64 | node: :N)
                max 64 depth 24
                covering send
                optional
                block body
                default []
              path: :Text
                max 128
                path in source with roots state, parameters relative to other
                optional
                block value
              slot: :Tag max 32 name in slots or first when kind (#row) optional
              longSlot: :Tag
                max 32
                name in slotsOfTheEnclosingView or first when kind (#row, #column, #stack)
                optional
              fills: :List(:N)
                max 64 depth 24
                covering view.slots by kind (#fill: slot, #row: longSlot) or first unless optional when kind (#row)
                optional
              use: :Tag name in view.slots or first optional
              page: @View in :Page optional
              open: view: @View~ in :Page when kind (#row, #slot) | path: :Text max 32 optional
              targets: :List(view: @View in :Page | back: :Tag(#back, #home, #overview, #previous))
                max 4
                optional
              amount: :Quantity(m)
                wrapping between -1000000m and 1000000m step 1cm delta within 1000m
                optional
                default 1m
              roll: :Dice
                max 30 integer between 1000000000 and 2000000000
                optional
                default [firstName: 1, secondName: 2]
              shape: :Text max 64
                | area: :Poly(m) max 16 {
                  x between 0m and 9m
                }
                | pathOfTheOther: :Text
                  max 128
                  path in source with roots state, parameters relative to other
                optional
              sum: :Number
                computed by firstNumberOfTheList + secondNumberOfTheList + thirdNumberOfTheListOfNumbe
              fits: :Number computed by firstNumberOfTheList + secondNumberOfTheList + thirdNumberOfTheListOfNum
              area: :Poly(m) max 16 {
                x between 0m and 9m
              }
                optional
                default [firstName: 100000000, secondName: 2000000000, third: 3, fourthName: 4000000000]
            }

            type :LongPath as :Text
              max 128
              path in source with roots state, parameters, questions relative to others

            message Hit(path: :Text max 128 path in source with roots state, parameters relative to other optional, _ key: :Number)

            """
        let source = try file(
            "long.gess",
            """
            schema :N as {
              kind: :Tag(#row)
                // one word
                block word
              children: :List(view: :Text max 64 | node: :N) max 64 depth 24 covering send optional block body default []
              path: :Text max 128 path in source with roots state, parameters relative to other optional block value
              slot: :Tag max 32 name in slots or first when kind (#row) optional
              longSlot: :Tag max 32 name in slotsOfTheEnclosingView or first when kind (
                #row, #column, // three
                #stack) optional
              fills: :List(:N) max 64 depth 24 covering view.slots by kind ( // two
                #fill:slot,#row : longSlot) or first unless  optional when kind (#row) optional
              use: :Tag name in view.slots  or  first optional
              page: @View  in :Page optional
              open: view:@View~ in  :Page
                when kind ( #row,#slot)|path: :Text max 32 optional
              targets: :List( view: @View in :Page|back: :Tag(#back, #home, #overview, #previous) ) max 4 optional
              amount: :Quantity(m) wrapping between -1000000m and 1000000m step 1cm delta within 1000m optional default 1m
              roll: :Dice max 30 integer between 1000000000 and 2000000000 optional default [firstName: 1, secondName: 2]
              shape: :Text max 64 | area: :Poly(m) max 16 { x between 0m and 9m } | pathOfTheOther: :Text max 128 path in source with roots state, parameters relative to other optional
              sum: :Number computed by firstNumberOfTheList + secondNumberOfTheList + thirdNumberOfTheListOfNumbe
              fits: :Number computed by firstNumberOfTheList + secondNumberOfTheList + thirdNumberOfTheListOfNum
              area: :Poly(m) max 16 { x between 0m and 9m } optional default [firstName: 100000000, secondName: 2000000000, third: 3, fourthName: 4000000000]
            }
            type :LongPath as :Text max 128 path in source with roots state, parameters, questions relative to others
            message Hit(path: :Text max 128 path in source with roots state, parameters relative to other optional, _ key: :Number)

            """
        )
        let format = run(["schema", "format", source])
        XCTAssertEqual(format.code, 0, format.error)
        XCTAssertEqual(format.output, formatted)
        XCTAssertEqual(run(["schema", "format", try file("formatted.gess", formatted)]).output, formatted)
    }

    func testSchemaFormatBreaksLongUnions() throws {
        let source = try file(
            "union.gess",
            "schema :Unit as {\n"
                + "  shape: point: :Point(m) { x between 0m and 2000m step 0.1m, y between 0m and 2000m step 0.1m }\n"
                + "    | box: :Box(m) { x between 0m and 2000m step 0.1m }\n"
                + "    // a comment\n"
                + "    | id: :Text max 64 optional\n"
                + "  name: :Text max 8 |\n"
                + "    :Number\n"
                + "}\n"
        )
        let format = run(["schema", "format", source])
        XCTAssertEqual(format.code, 0, format.error)
        XCTAssertEqual(
            format.output,
            "schema :Unit as {\n"
                + "  shape: point: :Point(m) {\n"
                + "      x between 0m and 2000m step 0.1m\n"
                + "      y between 0m and 2000m step 0.1m\n"
                + "    }\n"
                + "    | box: :Box(m) {\n"
                + "      x between 0m and 2000m step 0.1m\n"
                + "    }\n"
                + "    | id: :Text max 64 optional\n"
                + "  name: :Text max 8 | :Number\n"
                + "}\n"
        )
    }

    func testSchemaLayoutCoversSeveralRoots() throws {
        let nested = try file("nested.gess", "parameter width: :Quantity(m)\nschema :Inner as {\n  x: :Quantity(m) between 0m and width step 1m\n}\nschema :Outer as {\n  inner: :Inner\n}\nschema :Other as {\n  inner: :Inner\n}\n")
        let layout = run(["schema", "layout", nested, "--root", "Outer", "--root", "Other", "--param", "width=8m"])
        XCTAssertEqual(layout.code, 0, layout.error)
        XCTAssertTrue(layout.output.hasPrefix("{\n  \"layout\": 1,\n  \"roots\": [\n    \"Outer\",\n    \"Other\"\n  ],"))
        XCTAssertEqual(layout.output.components(separatedBy: "\"name\": \"Inner\",\n      \"kind\"").count, 2)
        XCTAssertEqual(
            layout.output.replacingOccurrences(of: "\"Outer\",\n    \"Other\"", with: "\"Inner\",\n    \"Outer\",\n    \"Other\""),
            run(["schema", "layout", nested, "--all-roots", "--param", "width=8m"]).output
        )
        let output = directory.appendingPathComponent("layout.json").path
        XCTAssertEqual(run(["schema", "layout", nested, "--root", "Outer", "--param", "width=8m", "-o", output]).code, 0)
        XCTAssertTrue(FileManager.default.fileExists(atPath: output))
        XCTAssertEqual(run(["schema", "layout", nested, "--param", "width=8m"]).code, 2)
        XCTAssertEqual(run(["schema", "layout", nested, "--root", "Outer", "--all-roots", "--param", "width=8m"]).code, 2)
        XCTAssertEqual(run(["schema", "layout", nested, "--root", "Outer", "--root", "Outer", "--param", "width=8m"]).code, 2)
        XCTAssertEqual(run(["schema", "hash", nested, "--all-roots"]).code, 2)
        let unknown = run(["schema", "layout", nested, "--root", "Outer", "--param", "width=8m", "--param", "height=1m"])
        XCTAssertEqual(unknown.code, 1)
        XCTAssertTrue(unknown.error.contains("error schema.unknownName: No root reaches the parameter 'height'."))
        let missing = run(["schema", "layout", nested, "--root", "Outer"])
        XCTAssertEqual(missing.code, 1)
        XCTAssertTrue(missing.error.contains("error schema.unknownName"))
    }

    func testSchemaLayoutBindsReachedTypesWithoutTheRootAnchorCheck() throws {
        let doc = try file(
            "doc.gess",
            "abstract schema :Named as { title: :Text max 8 }\nschema :Doc as { with :Named, vars: :List(:Var) max 4, item: :Item }\n"
                + "schema :Var as { name: :Text max 8 key }\nschema :Item as { ref: :Text max 8 name in vars }\n"
        )
        let layout = run(["schema", "layout", doc, "--root", "Doc"])
        XCTAssertEqual(layout.code, 0, layout.error)
        XCTAssertTrue(layout.output.contains("\"name\": \"Item\",\n      \"kind\""))
        let all = run(["schema", "layout", doc, "--all-roots"])
        XCTAssertEqual(all.code, 0, all.error)
        XCTAssertEqual(layout.output.replacingOccurrences(of: "\"Doc\"\n  ]", with: "\"Doc\",\n    \"Var\"\n  ]"), all.output)
        XCTAssertEqual(run(["schema", "generate", doc, "--root", "Doc", "--language", "csharp"]).code, 0)
        // Rooted itself, the schema lacks its anchor.
        let item = run(["schema", "layout", doc, "--root", "Item"])
        XCTAssertEqual(item.code, 1)
        XCTAssertTrue(
            item.error.contains("(4,44): error schema.unknownName: The anchor 'vars' of a field of 'Item' is no field of it or of a record that encloses it from the root 'Item'."),
            item.error
        )
    }

    func testSchemaRolesSelectTheRootsOfAGroup() throws {
        let world = try file("world.gess", "parameter w: :Quantity(m)\nwire(world) schema :World as {\n  at: :Point(m) { x between 0m and w step 1m }\n  badge: :Badge optional\n}\n")
        let panels = try file("panels.gess", "wire(panels) schema :Badge as { on: :Boolean }\nwire(panels) schema :Panel as { badge: :Badge }\n")
        let view = try file("view.gess", "model(view) schema :View as {\n  name: :Text\n  at: :Point(m)\n}\n")
        let wire = run(["schema", "layout", world, panels, view, "--wire", "world", "--param", "w=10m"])
        XCTAssertEqual(wire.code, 0, wire.error)
        XCTAssertTrue(wire.output.hasPrefix("{\n  \"layout\": 1,\n  \"roots\": [\n    \"World\"\n  ],"))
        XCTAssertTrue(wire.output.contains("\"name\": \"Badge\""))
        XCTAssertFalse(wire.output.contains("\"Panel\""))
        let model = run(["schema", "layout", world, panels, view, "--model", "view"])
        XCTAssertEqual(model.code, 0, model.error)
        XCTAssertTrue(model.output.hasPrefix("{\n  \"model\": 1,\n  \"roots\": [\n    \"View\"\n  ],"))
        let swift = run(["schema", "generate", world, panels, view, "--model", "view", "--language", "swift"])
        XCTAssertTrue(swift.output.contains("public struct View: Hashable, Sendable, Codable {"))
        XCTAssertTrue(swift.output.contains("public var at: GesPoint"))
        let csharp = run(["schema", "generate", world, panels, view, "--wire", "world", "--param", "w=10m", "--language", "csharp"])
        XCTAssertTrue(csharp.output.contains("public GesPoint At;"))
        let typescript = run(["schema", "generate", world, panels, view, "--model", "view", "--language", "typescript"])
        XCTAssertEqual(typescript.code, 0, typescript.error)
        XCTAssertTrue(typescript.output.contains("export class View {"), typescript.output)
        XCTAssertEqual(run(["schema", "generate", view, "--model", "view", "--language", "kotlin"]).code, 2)
        XCTAssertEqual(run(["schema", "generate", world, panels, "--wire", "world", "--param", "w=10m", "--language", "typescript", "--values"]).code, 1)
        let empty = run(["schema", "generate", world, panels, "--wire", "nothing", "--param", "w=10m", "--language", "csharp"])
        XCTAssertEqual(empty.code, 1)
        XCTAssertTrue(empty.error.contains("error generate.usage: The files have no wire root in the group 'nothing'."), empty.error)
        XCTAssertEqual(run(["schema", "layout", view, "--model", "view", "--param", "w=10m"]).code, 1)
        XCTAssertEqual(run(["schema", "layout", view, "--model", "view", "--wire", "world"]).code, 2)
        XCTAssertEqual(run(["schema", "layout", view, "--model", "view", "--root", "View"]).code, 2)
        XCTAssertEqual(run(["schema", "generate", view, "--model", "view", "--language", "swift", "--checked-exclusivity"]).code, 2)
        // Extending a leading part of the namespace concerns Swift alone.
        XCTAssertEqual(run(["schema", "generate", view, "--model", "view", "--language", "csharp", "--namespace", "Game.View", "--extend-namespace", "Game"]).code, 2)
        XCTAssertEqual(run(["schema", "layout", view, "--model", "view", "--extend-namespace", "Game"]).code, 2)
        let extended = run(["schema", "generate", view, "--model", "view", "--language", "swift", "--namespace", "Game.View", "--extend-namespace", "Game"])
        XCTAssertEqual(extended.code, 0, extended.error)
        XCTAssertTrue(extended.output.contains("extension Game {"))
        XCTAssertEqual(run(["schema", "generate", view, "--model", "view", "--language", "swift", "--namespace", "Game.View", "--extend-namespace", "View"]).code, 1)
        let extendedDirectory = directory.appendingPathComponent("ExtendedView").path
        XCTAssertEqual(run(["schema", "generate", view, "--model", "view", "--language", "swift", "--namespace", "Game.View", "--extend-namespace", "Game", "-d", extendedDirectory]).code, 0)
        let manifest = try String(contentsOfFile: extendedDirectory + "/.ges-generated.json", encoding: .utf8)
        XCTAssertTrue(manifest.contains("\"extendNamespace\": \"Game\""))
        // Schema sets: declaring and using one exclude each other, imports concern Swift alone, and the manifest names them.
        XCTAssertEqual(run(["schema", "layout", view, "--model", "view", "--schemas", "ViewSchemas"]).code, 2)
        XCTAssertEqual(run(["schema", "generate", view, "--model", "view", "--language", "swift", "--schemas", "ViewSchemas", "--use-schemas", "Game.ViewSchemas"]).code, 2)
        XCTAssertEqual(run(["schema", "generate", view, "--model", "view", "--language", "csharp", "--import", "Shared"]).code, 2)
        XCTAssertEqual(run(["schema", "generate", view, "--model", "view", "--language", "swift", "--schemas", "View"]).code, 1)
        let schemas = run(["schema", "generate", view, "--model", "view", "--language", "csharp", "--namespace", "Game", "--documents", "--schemas", "ViewSchemas"])
        XCTAssertEqual(schemas.code, 0, schemas.error)
        XCTAssertTrue(schemas.output.contains("public static class ViewSchemas"))
        let usedDirectory = directory.appendingPathComponent("UsedSchemas").path
        XCTAssertEqual(run(["schema", "generate", view, "--model", "view", "--language", "swift", "--use-schemas", "Shared.ViewSchemas", "--import", "Shared", "-d", usedDirectory]).code, 0)
        let used = try String(contentsOfFile: usedDirectory + "/.ges-generated.json", encoding: .utf8)
        XCTAssertTrue(used.contains("\"useSchemaSet\": \"Shared.ViewSchemas\""), used)
        XCTAssertTrue(used.contains("\"imports\": ["), used)
        // A missing language is reported as such, not as an option that concerns Swift.
        let noLanguage = run(["schema", "generate", view, "--model", "view", "--extend-namespace", "Game"])
        XCTAssertEqual(noLanguage.code, 2)
        XCTAssertTrue(noLanguage.error.contains("requires --language"), noLanguage.error)
        XCTAssertEqual(run(["schema", "hash", view, "--model", "view"]).code, 2)
        let bad = try file("bad.gess", "wire schema :Bad as { name: :Text }\n")
        let check = run(["schema", "check", bad])
        XCTAssertEqual(check.code, 1)
        XCTAssertTrue(check.error.contains("(1,29): error schema.notEncodable"), check.error)
    }

    func testSchemaGenerateUsesTheModelsOfAnotherGeneration() throws {
        let shared = try file("s.gess", "schema :Shape as { name: :Text }\nmodel(view) schema :View as { shape: :Shape }\nmodel(data) schema :Data as { shape: :Shape }\n")
        let csharp = run(["schema", "generate", shared, "--model", "data", "--use-models", "view=Game.View", "--namespace", "Game.Data", "--language", "csharp"])
        XCTAssertEqual(csharp.code, 0, csharp.error)
        XCTAssertTrue(csharp.output.contains("//     Uses the models in 'Game.View' for :Shape."), csharp.output)
        XCTAssertTrue(csharp.output.contains("public global::Game.View.Shape Shape { get; set; }"), csharp.output)
        let swift = run(["schema", "generate", shared, "--model", "data", "--use-models", "view=View", "--namespace", "Data", "--language", "swift"])
        XCTAssertEqual(swift.code, 0, swift.error)
        XCTAssertTrue(swift.output.contains("public var shape: View.Shape"), swift.output)
        let dataDirectory = directory.appendingPathComponent("Data").path
        XCTAssertEqual(run(["schema", "generate", shared, "--model", "data", "--use-models", "view=Game.View", "--namespace", "Game.Data", "--language", "csharp", "-d", dataDirectory]).code, 0)
        let manifest = try String(contentsOfFile: dataDirectory + "/.ges-generated.json", encoding: .utf8)
        XCTAssertTrue(manifest.contains("\"namespace\": \"Game.View\",\n      \"roots\": [\n        \"View\""), manifest)
        // Models at the top level are named unqualified in Swift and in the global namespace in C#.
        let top = run(["schema", "generate", shared, "--model", "data", "--use-models", "view=", "--namespace", "Data", "--language", "swift"])
        XCTAssertEqual(top.code, 0, top.error)
        XCTAssertTrue(top.output.contains("//     Uses the top-level models for :Shape."), top.output)
        XCTAssertTrue(top.output.contains("public var shape: Shape"), top.output)
        let global = run(["schema", "generate", shared, "--model", "data", "--use-models", "view=", "--namespace", "Data", "--language", "csharp"])
        XCTAssertEqual(global.code, 0, global.error)
        XCTAssertTrue(global.output.contains("public global::Shape Shape { get; set; }"), global.output)
        let hidden = run(["schema", "generate", shared, "--model", "data", "--use-models", "view=", "--namespace", "View.Data", "--language", "swift"])
        XCTAssertEqual(hidden.code, 1)
        XCTAssertTrue(hidden.error.contains("error generate.nameCollision"), hidden.error)
        XCTAssertEqual(run(["schema", "generate", shared, "--model", "data", "--use-models", "view=", "--language", "swift"]).code, 1)
        for malformed in ["view", "=Game.View"] {
            XCTAssertEqual(run(["schema", "generate", shared, "--model", "data", "--use-models", malformed, "--language", "csharp"]).code, 2, malformed)
        }
        XCTAssertEqual(run(["schema", "generate", shared, "--root", "Data", "--use-models", "view=Game.View", "--language", "csharp"]).code, 2)
        let none = run(["schema", "generate", shared, "--model", "data", "--use-models", "none=Game.View", "--language", "csharp"])
        XCTAssertEqual(none.code, 1)
        XCTAssertTrue(none.error.contains("error generate.usage: The files have no model root in the group 'none' of --use-models."), none.error)
        let same = run(["schema", "generate", shared, "--model", "data", "--use-models", "view=Game.Data", "--namespace", "Game.Data", "--language", "csharp"])
        XCTAssertEqual(same.code, 1)
        XCTAssertTrue(same.error.contains("error generate.nameCollision"), same.error)

        // Several generations: each part comes from the first one that declares it, here the cargo from the data generation,
        // which itself takes the shape from the view generation.
        let chain = try file(
            "m.gess",
            "schema :Shape as { name: :Text }\nschema :Cargo as { shape: :Shape }\nmodel(view) schema :View as { shape: :Shape }\n"
                + "model(data) schema :Data as { cargo: :Cargo }\nmodel(events) schema :Moved as { view: :View, cargo: :Cargo, shape: :Shape }\n"
        )
        let events = run(["schema", "generate", chain, "--model", "events", "--use-models", "view=Game.View", "--use-models", "data=Game.Data", "--namespace", "Game.Events", "--language", "csharp"])
        XCTAssertEqual(events.code, 0, events.error)
        XCTAssertTrue(events.output.contains("//     Uses the models in 'Game.View' for :Shape, :View.\n//     Uses the models in 'Game.Data' for :Cargo.\n"), events.output)
        XCTAssertTrue(events.output.contains("public global::Game.Data.Cargo Cargo { get; set; }"), events.output)
        XCTAssertTrue(events.output.contains("public global::Game.View.Shape Shape { get; set; }"), events.output)
        let twice = run(["schema", "generate", chain, "--model", "events", "--use-models", "view=Game.View", "--use-models", "view=Game.Other", "--language", "csharp"])
        XCTAssertEqual(twice.code, 2)
        XCTAssertTrue(twice.error.contains("error cli.usage: The model group 'view' is given twice to --use-models."), twice.error)
        let sharedSpace = run(["schema", "generate", chain, "--model", "events", "--use-models", "view=Game.View", "--use-models", "data=Game.View", "--language", "csharp"])
        XCTAssertEqual(sharedSpace.code, 1)
        XCTAssertTrue(sharedSpace.error.contains("error generate.usage: Two used generations live in the namespace 'Game.View'"), sharedSpace.error)
    }

    func testSchemaGenerateWritesAndChecksCode() throws {
        let drone = try file("drone.gess", "schema :Drone as {\n  id: :Number integer between 0 and 255 key\n  on: :Boolean\n}\n")
        let csharp = run(["schema", "generate", drone, "--root", "Drone", "--language", "csharp", "--namespace", "Game.Net"])
        XCTAssertEqual(csharp.code, 0, csharp.error)
        XCTAssertTrue(csharp.output.contains("public partial struct Drone"))
        let swift = run(["schema", "generate", drone, "--all-roots", "--language", "swift", "--access", "internal"])
        XCTAssertTrue(swift.output.contains("struct Drone: Sendable {"))
        XCTAssertFalse(swift.output.contains("public "))
        let output = directory.appendingPathComponent("Drone.g.cs").path
        XCTAssertEqual(run(["schema", "generate", drone, "--root", "Drone", "--language", "csharp", "-o", output, "--check"]).code, 1)
        XCTAssertEqual(run(["schema", "generate", drone, "--root", "Drone", "--language", "csharp", "-o", output]).code, 0)
        XCTAssertEqual(run(["schema", "generate", drone, "--root", "Drone", "--language", "csharp", "-o", output, "--check"]).code, 0)
        try (try String(contentsOfFile: output, encoding: .utf8) + "// edited\n").write(toFile: output, atomically: true, encoding: .utf8)
        let outdated = run(["schema", "generate", drone, "--root", "Drone", "--language", "csharp", "-o", output, "--check"])
        XCTAssertEqual(outdated.code, 1)
        XCTAssertTrue(outdated.error.contains("error cli.outdated: \(output) differs from the generated code."))
        XCTAssertEqual(run(["schema", "generate", drone, "--root", "Drone"]).code, 2)
        XCTAssertEqual(run(["schema", "generate", drone, "--root", "Drone", "--language", "java"]).code, 2)
        XCTAssertEqual(run(["schema", "generate", drone, "--root", "Drone", "--language", "swift", "--check"]).code, 2)
        XCTAssertEqual(run(["schema", "generate", drone, "--root", "Drone", "--language", "swift", "--access", "private"]).code, 2)
        XCTAssertTrue(run(["schema", "generate", drone, "--root", "Drone", "--language", "swift", "--values"]).output.contains("func toGesValue() throws -> GesValue"))
        XCTAssertEqual(run(["schema", "layout", drone, "--root", "Drone", "--values"]).code, 2)
        XCTAssertEqual(run(["schema", "generate", drone, "--root", "Drone", "--language", "swift", "--checked-exclusivity"]).code, 0)
        XCTAssertEqual(run(["schema", "layout", drone, "--root", "Drone", "--checked-exclusivity"]).code, 2)
        XCTAssertEqual(run(["schema", "layout", drone, "--root", "Drone", "--language", "swift"]).code, 2)
        let extra = try file("extra.gess", "schema :Extra as {\n  on: :Boolean\n}\n")
        XCTAssertEqual(run(["schema", "generate", drone, extra, "--all-roots", "--language", "csharp", "-o", extra]).code, 2)
        XCTAssertEqual(try String(contentsOfFile: extra, encoding: .utf8), "schema :Extra as {\n  on: :Boolean\n}\n")
        let invalid = run(["schema", "generate", drone, "--root", "Drone", "--language", "swift", "--namespace", "1x"])
        XCTAssertEqual(invalid.code, 1)
        XCTAssertTrue(invalid.error.contains("error generate.invalidNamespace"))
    }

    func testSchemaGenerateTypeScriptWarns() throws {
        let game = try file(
            "game.gess",
            "wire schema :World as { tick: :Number integer between 0 and 9 }\nschema :Contact as { label: :Text max 8 }\n"
                + "handle @Target of :Contact with id :Number integer between 0 and 9\nnetwork :Game as {\n  server publishes :World latest\n  client owns @Target\n}\n"
        )
        let owned =
            "schema: warning generate.clientOwnedStore: The TypeScript client of the network 'Game' holds no objects of @Target, which the client owns; it answers their stores as an owner without objects: an empty index, missing entries on resolve and refused change requests."
        let access = "warning cli.ignoredAccess: --access has no effect for TypeScript, whose generated modules export every type."
        let typescript = run(["schema", "generate", game, "--root", "Game", "--language", "typescript", "--access", "internal"])
        XCTAssertEqual(typescript.code, 0, typescript.error)
        XCTAssertEqual(typescript.error, "\(access)\n\(owned)\n")
        XCTAssertTrue(typescript.output.contains("export class Game"))
        // Written and checked, the code warns alike and the check still decides the exit code.
        let output = directory.appendingPathComponent("game.ts").path
        XCTAssertEqual(run(["schema", "generate", game, "--root", "Game", "--language", "typescript", "-o", output]).code, 0)
        let check = run(["schema", "generate", game, "--root", "Game", "--language", "typescript", "-o", output, "--check"])
        XCTAssertEqual(check.code, 0, check.error)
        XCTAssertEqual(check.error, "\(owned)\n")
        try (try String(contentsOfFile: output, encoding: .utf8) + "// edited\n").write(toFile: output, atomically: true, encoding: .utf8)
        XCTAssertEqual(run(["schema", "generate", game, "--root", "Game", "--language", "typescript", "-o", output, "--check"]).code, 1)
        let split = run(["schema", "generate", game, "--root", "Game", "--language", "typescript", "-d", directory.appendingPathComponent("split").path])
        XCTAssertEqual(split.code, 0, split.error)
        XCTAssertTrue(split.error.contains(owned), split.error)
        // Other languages and models give neither warning.
        let csharp = run(["schema", "generate", game, "--root", "Game", "--language", "csharp", "--access", "internal"])
        XCTAssertEqual(csharp.code, 0, csharp.error)
        XCTAssertEqual(csharp.error, "")
        let model = try file("model.gess", "model schema :Drone as { on: :Boolean }\n")
        let models = run(["schema", "generate", model, "--model", "default", "--language", "typescript", "--access", "public"])
        XCTAssertEqual(models.code, 0, models.error)
        XCTAssertEqual(models.error, "\(access)\n")
        XCTAssertEqual(run(["schema", "generate", model, "--model", "default", "--language", "typescript"]).error, "")
    }

    func testSchemaGenerateKeepsFilesRenamedOnlyInCase() throws {
        // A namespace renamed only in case keeps the generated files, also where the file system ignores case.
        let source = try file("s.gess", "model schema :Alpha as { a: :Number }\n")
        let output = directory.appendingPathComponent("out").path
        XCTAssertEqual(run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "game.net", "-d", output]).code, 0)
        let renamed = run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "Game.Net", "-d", output])
        XCTAssertEqual(renamed.code, 0, renamed.error)
        XCTAssertEqual(run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "Game.Net", "-d", output, "--check"]).code, 0)
    }

    func testSchemaGenerateOwnsItsOutputDirectory() throws {
        let source = try file("s.gess", "model schema :Alpha as { a: :Number }\nmodel schema :Beta as { b: :Text }\n")
        let output = directory.appendingPathComponent("out").path
        let manager = FileManager.default

        func names(_ path: String) throws -> [String] { try manager.contentsOfDirectory(atPath: path).sorted { $0.utf16.lexicographicallyPrecedes($1.utf16) } }

        let write = run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", output])
        XCTAssertEqual(write.code, 0, write.error)
        XCTAssertEqual(try names(output), [".ges-generated.json", "Game.Alpha.g.cs", "Game.Beta.g.cs", "_Game.g.cs"])
        XCTAssertTrue(try String(contentsOfFile: output + "/.ges-generated.json", encoding: .utf8).contains("\"code\": \"model\""))
        XCTAssertEqual(run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", output, "--check"]).code, 0)
        let stamp = Date(timeIntervalSince1970: 1_577_836_800)
        try manager.setAttributes([.modificationDate: stamp], ofItemAtPath: output + "/Game.Alpha.g.cs")
        try "// mine\n".write(toFile: output + "/Mine.cs", atomically: true, encoding: .utf8)
        try "unity\n".write(toFile: output + "/Game.Alpha.g.cs.meta", atomically: true, encoding: .utf8)
        try "model schema :Alpha as { a: :Number }\n".write(toFile: source, atomically: true, encoding: .utf8)
        let rewrite = run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "Game", "--out-dir", output, "--split", "schema"])
        XCTAssertEqual(rewrite.code, 0, rewrite.error)
        XCTAssertTrue(rewrite.error.contains("warning cli.unowned: \(output)/Mine.cs is not generated and was left alone."), rewrite.error)
        XCTAssertFalse(rewrite.error.contains(".meta"))
        XCTAssertFalse(manager.fileExists(atPath: output + "/Game.Beta.g.cs"))
        XCTAssertEqual(try manager.attributesOfItem(atPath: output + "/Game.Alpha.g.cs")[.modificationDate] as? Date, stamp)
        try (try String(contentsOfFile: output + "/Game.Alpha.g.cs", encoding: .utf8) + "// edited\n").write(toFile: output + "/Game.Alpha.g.cs", atomically: true, encoding: .utf8)
        try manager.removeItem(atPath: output + "/_Game.g.cs")
        let check = run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", output, "--check"])
        XCTAssertEqual(check.code, 1)
        XCTAssertTrue(check.error.contains("error cli.outdated: \(output)/Game.Alpha.g.cs differs from the generated code."), check.error)
        XCTAssertTrue(check.error.contains("error cli.outdated: \(output)/_Game.g.cs does not exist."), check.error)
        XCTAssertTrue(check.error.contains("error cli.outdated: \(output)/Mine.cs is not generated."), check.error)
        let files = directory.appendingPathComponent("files").path
        let split = run(["schema", "generate", source, "--model", "default", "--language", "swift", "-d", files, "--split", "file"])
        XCTAssertEqual(split.code, 0, split.error)
        XCTAssertEqual(try names(files), [".ges-generated.json", "s.swift"])
        let both = run(["schema", "generate", source, "--model", "default", "--language", "swift", "-o", output + "/x.swift", "-d", output])
        XCTAssertEqual(both.code, 1)
        XCTAssertTrue(both.error.contains("error generate.usage"))
        let lone = run(["schema", "generate", source, "--model", "default", "--language", "swift", "--split", "file"])
        XCTAssertEqual(lone.code, 1)
        XCTAssertTrue(lone.error.contains("error generate.usage"))
        XCTAssertEqual(run(["schema", "generate", source, "--model", "default", "--language", "swift", "-d", output, "--split", "type"]).code, 2)
        XCTAssertEqual(run(["schema", "layout", source, "--model", "default", "-d", output]).code, 2)
    }

    func testSchemaGenerateLeavesEngineMetadataAlone() throws {
        // Godot's .uid and Unity's .meta files beside generated code are neither reported nor removed, even when a manifest names them.
        let source = try file("s.gess", "model schema :Alpha as { a: :Number }\n")
        let output = directory.appendingPathComponent("out").path
        let write = run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", output, "--split", "file"])
        XCTAssertEqual(write.code, 0, write.error)
        try "uid://b0qk2b3v8x1y\n".write(toFile: output + "/X.cs.uid", atomically: true, encoding: .utf8)
        try "unity\n".write(toFile: output + "/X.cs.meta", atomically: true, encoding: .utf8)
        let manifestPath = output + "/.ges-generated.json"
        var manifest = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: URL(fileURLWithPath: manifestPath))) as? [String: Any])
        manifest["files"] = try XCTUnwrap(manifest["files"] as? [Any]) + ["X.cs.uid", "X.cs.meta"]
        try JSONSerialization.data(withJSONObject: manifest).write(to: URL(fileURLWithPath: manifestPath))
        let rewrite = run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", output, "--split", "file"])
        XCTAssertEqual(rewrite.code, 0, rewrite.error)
        XCTAssertFalse(rewrite.error.contains("warning"), rewrite.error)
        XCTAssertTrue(FileManager.default.fileExists(atPath: output + "/X.cs.uid"))
        XCTAssertTrue(FileManager.default.fileExists(atPath: output + "/X.cs.meta"))
        let check = run(["schema", "generate", source, "--model", "default", "--language", "csharp", "--namespace", "Game", "-d", output, "--split", "file", "--check"])
        XCTAssertEqual(check.code, 0, check.error)
        XCTAssertEqual(check.error, "")
    }

    // Each error in a set of imports is reported once, at its entry.
    func testSchemaCheckResolvesSetsOfImports() throws {
        let world = try file("world.gess", "module engine.world\nschema :Size as { width: :Boolean }\nmessage Ping()\nimports Good {\n  :Size, inbound Ping\n  open engine.world\n}\n")
        let scripts = try file("scripts.gess", "module engine.scripts\n// both\nimports Broken {\n  Good, :Siz\n  open inbound Ping leading (a), engine.worlds\n}\nimports Second {\n  Broken\n  Ping\n}\n")
        let good = run(["schema", "check", world])
        XCTAssertEqual(good.code, 0, good.error)
        XCTAssertEqual(good.output, "Checked \(world).\n")
        let bad = run(["schema", "check", world, scripts])
        XCTAssertEqual(bad.code, 1)
        XCTAssertEqual(bad.output, "")
        XCTAssertEqual(
            bad.error,
            """
            \(scripts)(4,9): error validate.unknownImport: The schemas have no type :Siz. The closest is :Size.
            \(scripts)(5,34): error validate.unknownImport: The schemas have no module engine.worlds. The closest is engine.world.
            \(scripts)(9,3): error validate.invalidImport: A message is imported with its direction: 'inbound Ping' or 'outbound Ping'.

            """
        )
    }

    func testSchemaCommandsCheckHashFormatAndDump() throws {
        let source = try file("drone.gess", "// note\nschema :Drone as {\n  id: :Number integer between 0 and 255 key\n  x: :Quantity(m) between 0m and 2km step 1cm\n}\n")
        XCTAssertEqual(run(["schema", "check", source, "--quiet"]).code, 0)
        XCTAssertTrue(run(["schema", "canonical", source, "--root", "Drone"]).output.contains("field x Quantity(meter) between 0e0 2e3 step 1e-2"))
        XCTAssertEqual(run(["schema", "hash", source, "--root", "Drone"]).output.count, 17)
        let dice = try file("dice.gess", "schema :S as { d: :Dice max 2 between 1 and 6, e: :Dice, t: :Tag max 3, u: :Text max 1 | :Nothing }\n")
        XCTAssertEqual(run(["schema", "format", dice]).output, "schema :S as {\n  d: :Dice max 2 between 1 and 6\n  e: :Dice\n  t: :Tag max 3\n  u: :Text max 1 | :Nothing\n}\n")
        let blocks = try file("blocks.gess", "schema :N as { kind: :Tag(#row) block word, path: :Text max 8 optional block value, children: :List(:N) max 4 depth 2 optional   block   body }\n")
        XCTAssertEqual(
            run(["schema", "format", blocks]).output,
            "schema :N as {\n  kind: :Tag(#row) block word\n  path: :Text max 8 optional block value\n  children: :List(:N) max 4 depth 2 optional block body\n}\n"
        )
        let format = run(["schema", "format", source])
        XCTAssertTrue(format.output.contains("x: :Quantity(m) between 0m and 2km step 1cm"))
        XCTAssertFalse(format.output.contains("// note"))
        let data = directory.appendingPathComponent("data.bin")
        try Data([7, 0xE8, 3, 0]).write(to: data)
        XCTAssertTrue(run(["schema", "dump", source, "--root", "Drone", "--data", data.path]).output.contains("id bit=0 width=8 value=7"))
        let delta = directory.appendingPathComponent("delta.bin")
        try Data([7, 0]).write(to: delta)
        XCTAssertTrue(run(["schema", "dump", source, "--root", "Drone", "--data", delta.path, "--baseline", data.path]).output.hasPrefix("delta bytes 2\nid bit=0 width=8 value=7"))
        XCTAssertEqual(run(["schema", "hash", source, "--root", "Drone", "--baseline", data.path]).code, 2)
        XCTAssertEqual(run(["schema", "format", source, "-o", source]).code, 2)
        XCTAssertEqual(run(["schema", "format", source, "-o", ""]).code, 2)
        XCTAssertEqual(run(["schema", "format", "", "-o", source + ".out"]).code, 2)
        XCTAssertEqual(run(["schema", "check", ""]).code, 2)
        XCTAssertTrue(try String(contentsOfFile: source, encoding: .utf8).contains("// note"))
        XCTAssertEqual(run(["schema", "check", source, "--root", "Drone"]).code, 2)
        XCTAssertEqual(run(["schema", "canonical", source, "--root", "Drone", "--param", "a=1"]).code, 2)
        XCTAssertEqual(run(["schema", "hash", source, "--root", "Drone", "--data", data.path]).code, 2)
        XCTAssertEqual(run(["schema", "format", source, "--root", "Drone"]).code, 2)
        let unknown = run(["schema", "hash", source, "--root", "Drone", "--param", "wrong=1"])
        XCTAssertEqual(unknown.code, 1)
        XCTAssertTrue(unknown.error.contains("error schema.unknownName: The root 'Drone' has no parameter 'wrong'."))
        let nested = try file("nested.gess", "parameter width: :Quantity(m)\nschema :Inner as {\n  x: :Quantity(m) between 0m and width step 1m\n}\nschema :Outer as {\n  inner: :Inner\n}\n")
        XCTAssertEqual(run(["schema", "hash", nested, "--root", "Outer", "--param", "width=8m"]).code, 0)
        let twice = run(["schema", "hash", nested, "--root", "Outer", "--param", "width=8m", "--param", "width=9m"])
        XCTAssertEqual(twice.code, 2)
        XCTAssertTrue(twice.error.contains("The parameter 'width' is given twice."))
        XCTAssertEqual(run(["schema", "dump", nested, "--root", "Outer", "--param", "width=8m", "--param", "widht=9m", "--data", data.path]).code, 1)
        let broken = try file("broken.gess", "schema :A as {\n  a: :Quantity(kN)\n}\n")
        let failed = run(["schema", "check", broken])
        XCTAssertEqual(failed.code, 1)
        XCTAssertTrue(failed.error.contains("(2,16): error schema.syntax"), failed.error)

        // Every error of every file has a line of its own, whichever command reads the schemas.
        let first = try file("first.gess", "schema :A as {\n  a b\n  b: 3\n}\n")
        let second = try file("second.gess", "schema :B as { b }\n")
        let script = try file("main.ges", "on Main(args) { ConsoleOut(args) }\n")
        let document = try file("empty.gesd", "a: 1\n")
        let firstErrors = "\(first)(2,5): error schema.syntax: Expected ':'.\n\(first)(3,6): error schema.syntax: Expected ':'.\n"
        let allErrors = firstErrors + "\(second)(1,18): error schema.syntax: Expected ':'.\n"
        for arguments in [
            ["schema", "check", first, second], ["schema", "canonical", first, second, "--root", "A"], ["check", script, "--schema", first, "--schema", second],
            ["document", "check", document, "--schema", first, "--schema", second],
        ] {
            let all = run(arguments)
            XCTAssertEqual(all.code, 1)
            XCTAssertEqual(all.error, allErrors)
        }
        XCTAssertEqual(run(["schema", "format", first]).error, firstErrors)
    }

    func testHelpVersionAndUsage() {
        XCTAssertEqual(run([]).code, 0)
        XCTAssertTrue(run(["--version"]).output.contains("(Swift)"))
        for command in ["compile", "check", "run", "dump", "document"] {
            let help = run([command, "--help"])
            XCTAssertEqual(help.code, 0)
            XCTAssertTrue(help.output.contains("ges " + command))
            XCTAssertEqual(help.error, "")
            XCTAssertEqual(run([command]).code, 2)
        }
        XCTAssertEqual(run(["unknown"]).code, 2)
    }

    func testExportedFunctionsAreReportedWithWhatTheyNeed() throws {
        let source = try file(
            "source.ges",
            "export function half(_ value) be value / 2\nexport function shout(base) {\n    emit Said(text: base)\n}\nexport function later() {\n    emit after 1s Said(text: 1)\n}\n"
        )
        let check = run(["check", source, "--verbose"])
        XCTAssertEqual(check.code, 0, check.error)
        XCTAssertTrue(
            check.output.contains("Exported functions (3):\n  half(_) needs nothing\n  later() needs a host for a delayed send of Said at \(source):6:5\n  shout(base) needs a context for a send of Said at \(source):3:5\n"),
            check.output
        )
        XCTAssertEqual(run(["compile", source]).code, 0)
        let dump = run(["dump", directory.appendingPathComponent("source.gesb").path])
        XCTAssertEqual(dump.code, 0, dump.error)
        XCTAssertTrue(dump.output.contains("delayed send of Said"))
    }

    func testCompileBinaryDebugOptionsAndCheck() throws {
        let source = try file("game.ges", "module cli.test\non Main(args) { emit ConsoleOut(args[:count]) }\n")
        let checked = run(["check", source, "--verbose"])
        XCTAssertEqual(checked.code, 0, checked.error)
        XCTAssertTrue(checked.output.contains("Required registers:"))
        let binary = directory.appendingPathComponent("game.gesb")
        XCTAssertFalse(FileManager.default.fileExists(atPath: binary.path))
        let compile = run(["compile", source])
        XCTAssertEqual(compile.code, 0, compile.error)
        XCTAssertTrue(compile.output.contains("Handlers: 1"))
        let program = try GameEventScriptProgram.read(Array(Data(contentsOf: binary)))
        XCTAssertEqual(program.moduleName, "cli.test")
        XCTAssertEqual(program.sourceArchive?.first?.text, try String(contentsOfFile: source, encoding: .utf8))
        XCTAssertNotNil(program.sourceMap)
        XCTAssertNotNil(program.debugSymbols)
        let minimal = run(["compile", source, "--no-debug", "--quiet"])
        XCTAssertEqual(minimal.code, 0, minimal.error)
        XCTAssertEqual(minimal.output, "")
        let decoded = try GameEventScriptProgram.read(Array(Data(contentsOf: binary)))
        XCTAssertNil(decoded.sourceArchive)
        XCTAssertNil(decoded.sourceMap)
        XCTAssertNil(decoded.debugSymbols)
    }

    func testVerboseTraceReportsScheduledMessages() throws {
        let source = try file("game.ges", "on Main(args) { emit after 0.001s Later(); publish after 0.002s Out() }\non Later {}\n")
        let result = run(["run", source, "--verbose"])
        XCTAssertEqual(result.code, 0, result.error)
        let time = #"(\d{4}-\d{2}-\d{2} )?\d{2}:\d{2}:\d{2}\.\d{3}"#
        let trace = #"dispatch #1 Main\(args\) <- Main\(args: \[\]\)\nschedule #2 emit Later at "# + time + #"\nemit #2 Later\nschedule #3 publish Out at "# + time
        XCTAssertNotNil(result.error.range(of: trace, options: .regularExpression), result.error)
    }

    func testVerboseTraceReportsDiscardedScheduledMessages() throws {
        let source = try file("game.ges", "on initialization {\n  emit after 1s Tick()\n  for item in [1, 2, 3, 4, 5, 6, 7, 8, 9, 10] { let doubled be item * 2 }\n}\non Tick {}\non Main(args) {}\n")
        let result = run(["run", source, "--verbose", "--max-steps", "10"])
        XCTAssertEqual(result.code, 1, result.error)
        XCTAssertNotNil(result.error.range(of: #"emit #2 Tick\nerror cli\.runtimeLimit: MaxExecutionSteps=10: [^\n]*\ndiscard #2\n"#, options: .regularExpression), result.error)
    }

    func testRunClockShowsDeadlinesAsLocalTimes() {
        let clock = RunClock()
        XCTAssertNotNil(clock.formatDeadline(172_800_000_000).range(of: #"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}$"#, options: .regularExpression))
        XCTAssertTrue(clock.formatDeadline(.max).hasPrefix("in "))
    }

    func testJointCompilationOrderWildcardAndDeduplication() throws {
        let a = try file("parts/a.ges", "on Main(args) { emit ConsoleOut(double(21)) }")
        let b = try file("parts/b.ges", "function double(_ x) be x + x")
        let output = directory.appendingPathComponent("nested/game.gesb").path
        XCTAssertEqual(run(["compile", a, b]).code, 2)
        let compiled = run(["compile", directory.appendingPathComponent("parts/*.ges").path, a, "-o", output])
        XCTAssertEqual(compiled.code, 0, compiled.error)
        XCTAssertTrue(compiled.output.contains("Sources (2):"))
        let result = run(["run", output, "-q"])
        XCTAssertEqual(result.output, "42\n", result.error)
        let program = try ToolFiles.read(output)
        XCTAssertEqual(program.sourceArchive?.map(\.sourceName), [a, b])
        XCTAssertEqual(run(["check", directory.appendingPathComponent("*/a.ges").path]).code, 2)
        XCTAssertEqual(run(["check", directory.appendingPathComponent("parts/**.ges").path]).code, 2)
        XCTAssertEqual(run(["check", directory.appendingPathComponent("missing*.ges").path]).code, 1)
    }

    func testAtomicOutputsAndInvalidEncodingPreserveFiles() throws {
        let source = try file("game.ges", "on Main(args) { emit ConsoleOut(1) }")
        let output = try file("output.gesb", "sentinel")
        XCTAssertEqual(run(["compile", source, "-o", source]).code, 2)
        _ = try file("game.ges", "on Main(args) { broken }")
        let failure = run(["compile", source, "-o", output])
        XCTAssertEqual(failure.code, 1)
        XCTAssertTrue(failure.error.contains(source))
        XCTAssertEqual(try String(contentsOfFile: output, encoding: .utf8), "sentinel")
        try Data([0xff, 0xfe]).write(to: URL(fileURLWithPath: source))
        let encoding = run(["check", source])
        XCTAssertEqual(encoding.code, 1)
        XCTAssertTrue(encoding.error.contains("cli.invalidEncoding"))
        XCTAssertTrue(encoding.error.contains(source))
        let bom = try file("bom.ges", "\u{feff}on Main(args) {}")
        XCTAssertEqual(run(["check", bom]).code, 0)
        XCTAssertFalse(try FileManager.default.contentsOfDirectory(atPath: directory.path).contains { $0.hasSuffix(".tmp") })
    }

    func testDumpRoundtripOutputAndDecodeContext() throws {
        let source = try file("source.ges", "on Main(args) {\n\temit ConsoleOut(42)\n}\n")
        XCTAssertEqual(run(["compile", source, "-q"]).code, 0)
        let binary = directory.appendingPathComponent("source.gesb").path
        let program = try ToolFiles.read(binary)
        let result = run(["dump", binary])
        XCTAssertEqual(result.code, 0, result.error)
        XCTAssertEqual(result.output, program.dump())
        let addresses = run(["dump", binary, "--addresses"])
        XCTAssertEqual(addresses.output, program.dump(includeInstructionAddresses: true))
        XCTAssertEqual(run(["dump", binary, "-o", binary]).code, 2)
        let destination = directory.appendingPathComponent("dump/output.gesa").path
        XCTAssertEqual(run(["dump", binary, "-o", destination]).code, 0)
        XCTAssertEqual(try String(contentsOfFile: destination, encoding: .utf8), result.output)
        var bytes = Array(try Data(contentsOf: URL(fileURLWithPath: binary)))
        bytes[0] = 0
        try Data(bytes).write(to: URL(fileURLWithPath: binary))
        let bad = run(["dump", binary, "-o", destination])
        XCTAssertEqual(bad.code, 1)
        XCTAssertTrue(bad.error.contains("decode.invalidMagic"))
        XCTAssertTrue(bad.error.contains(binary))
        XCTAssertEqual(try String(contentsOfFile: destination, encoding: .utf8), result.output)
    }

    func testMainArgumentFormsRemainText() throws {
        let source = try file("args.ges", "on Main(args) { for arg in args { emit ConsoleOut(arg is :Text, \":\", arg) } }")
        let result = run(["run", source, "--arg", "--help", "--args", "12", "-.5", "-", "Hello", "--color", "--", "--quiet", "34"])
        XCTAssertEqual(result.code, 0, result.error)
        let plain = result.output.replacingOccurrences(of: "\u{1b}[35m", with: "").replacingOccurrences(of: "\u{1b}[0m", with: "")
        XCTAssertEqual(plain, "true:--help\ntrue:12\ntrue:-.5\ntrue:-\ntrue:Hello\ntrue:--quiet\ntrue:34\n")
        XCTAssertTrue(result.error.contains("Run completed:"))
        XCTAssertEqual(run(["run", source, "--arg", "", "-q"]).output, "true:\n")
    }

    func testInvalidRunOptionsNeverExecute() throws {
        let source = try file("init.ges", "on initialization { emit ConsoleOut(\"should not run\") }")
        let invalid: [[String]] = [
            ["--args"], ["--args", "--color"], ["--seed", "1.5"], ["--seed", "9223372036854775808"], ["--seed", "1", "--seed", "2"], ["--max-steps", "0"], ["--max-messages", "2147483648"], ["--max-messages", "+1"], ["--quiet", "--verbose"],
            ["--interactive", "--scenario", source], ["--interactive", "--arg", "x"], ["--interactive", "--"], ["--scenario", source, "--args", "x"], ["--args", "12", "--colro"], ["--scenario", ""], ["--scenario", "--color"], ["--arg"],
        ]
        for options in invalid {
            let result = run(["run", source] + options)
            XCTAssertEqual(result.code, 2, "\(options): \(result.error)")
            XCTAssertEqual(result.output, "", "\(options)")
        }
    }

    func testMainRequirementsAndInitializationOrdering() throws {
        let missing = try file("missing.ges", "on initialization { emit ConsoleOut(\"must not run\") }")
        let result = run(["run", missing])
        XCTAssertEqual(result.code, 1)
        XCTAssertTrue(result.error.contains("cli.missingMain"))
        XCTAssertEqual(result.output, "")
        for handler in ["on Main(value) {}", "on Main(args) matching #ready {}"] {
            let path = try file("wrong.ges", handler)
            XCTAssertTrue(run(["run", path]).error.contains("cli.missingMain"))
        }
        let source = try file("main.ges", "on initialization { emit ConsoleOut(\"init\") }\non Main(args) { emit ConsoleOut(\"main\") }")
        XCTAssertEqual(run(["run", source, "-q"]).output, "init\nmain\n")
        let byName = try file("name.ges", "on Main as message { emit ConsoleOut(message) }")
        XCTAssertEqual(run(["run", byName, "-q"]).code, 0)
    }

    func testMultipleBinariesAndScenarioAreLoadedBeforeInitialization() throws {
        let a = try file("first.ges", "on initialization { emit Start() }\non Main(args) { emit ConsoleOut(\"first\") }")
        let b = try file("second.ges", "on Start() { emit ConsoleOut(\"ready\") }\non Main(args) { emit ConsoleOut(\"second\") }")
        XCTAssertEqual(run(["compile", a, "-q"]).code, 0)
        XCTAssertEqual(run(["compile", b, "-q"]).code, 0)
        let binaries = [directory.appendingPathComponent("first.gesb").path, directory.appendingPathComponent("second.gesb").path]
        XCTAssertEqual(run(["run"] + binaries + ["-q"]).output, "ready\nfirst\nsecond\n")
        XCTAssertEqual(run(["run", a, binaries[1]]).code, 2)
        let scenario = try file("scenario.ges", "on initialization { emit Start() }")
        XCTAssertEqual(run(["run", b, "--scenario", scenario, "-q"]).output, "ready\n")
    }

    func testConsoleChannelsColorsExitCodesAndFailureOverride() throws {
        let source = try file("console.ges", "on Main(args) { emit ConsoleOut(\"value=\", 12, true); emit ConsoleErr(\"bad\", 3); emit ErrorCode(code: 7); emit ConsoleOut(\"after\") }")
        let plain = run(["run", source, "-q"])
        XCTAssertEqual(plain.code, 7, plain.error)
        XCTAssertEqual(plain.output, "value=12true\nafter\n")
        XCTAssertEqual(plain.error, "bad3\n")
        let colored = run(["run", source, "-q", "--color"])
        XCTAssertTrue(colored.output.contains("\u{1b}[34m12\u{1b}[0m"))
        XCTAssertTrue(colored.error.contains("\u{1b}[31mbad3\u{1b}[0m"))
        XCTAssertEqual(run(["run", source, "-q", "--color"], noColor: true).output, plain.output)
        let reset = try file("reset.ges", "on Main(args) { emit ErrorCode(255); emit ErrorCode(nothing) }")
        XCTAssertEqual(run(["run", reset, "-q"]).code, 0)
        for value in ["256", "-1", "1.5", "true", "\"2\"", "2m", "20%", "1, 2"] {
            let invalid = try file("invalid.ges", "on Main(args) { emit ErrorCode(\(value)) }")
            let result = run(["run", invalid, "-q"])
            XCTAssertEqual(result.code, 1, result.error)
            XCTAssertTrue(result.error.contains("cli.errorCodeArgument"), result.error)
            XCTAssertTrue(result.error.contains("handler=ErrorCode"), result.error)
        }
        let limit = try file("loop.ges", "on Main(args) { emit ErrorCode(7); emit Tick() }\non Tick() { emit Tick() }")
        let result = run(["run", limit, "--max-messages", "4"])
        XCTAssertEqual(result.code, 1)
        XCTAssertTrue(result.error.contains("cli.runtimeLimit"))
    }

    func testInteractiveRecoveryLoadAndInspection() throws {
        let source = try file("loaded file.ges", "module cli.loaded\non initialization { emit ConsoleOut(\"init\") }\non Start(value) matching #ready { emit ConsoleOut(value) }\non Main(args) { emit ConsoleOut(\"main\") }\n")
        let result = run(
            ["run", "--interactive", "--quiet"],
            input: [
                ":help", ":load \"\(source)\"", ":list", ":handler", ":source @1", ":dump cli.loaded", "emit Start(value: 42) with #ready", "let local be 3", "emit ConsoleOut(local)", ":load missing.ges", "emit ConsoleOut(\"still active\")", ":quit",
            ]
        )
        XCTAssertEqual(result.code, 1)
        XCTAssertEqual(result.output, "init\n42\nstill active\n")
        XCTAssertTrue(result.error.hasPrefix("\nGES event console"))
        XCTAssertTrue(result.error.contains("Loaded programs (1):"))
        XCTAssertTrue(result.error.contains("Registered handlers (5):"))
        XCTAssertTrue(result.error.contains("Start(value) [signature] matching #ready"))
        XCTAssertTrue(result.error.contains("// Source:"))
        XCTAssertTrue(result.error.contains(".segment code"))
        XCTAssertFalse(result.error.contains("ges> "))
        XCTAssertFalse(result.error.contains("Run completed:"))
    }

    func testInteractiveFailuresDoNotRegisterOrConsumeIds() throws {
        let bad = try file("bad.ges", "on Start() { broken }")
        let good = try file("good.ges", "module cli.same\non Start() { emit ConsoleOut(1) }")
        let result = run(["run", "--interactive", "-q"], input: [":load \(bad)", ":load \(good)", ":load \(good)", ":dump cli.same", ":dump @99", ":list", ":unknown", "emit Start()", ":quit"])
        XCTAssertEqual(result.code, 1)
        XCTAssertEqual(result.output, "1\n1\n")
        XCTAssertTrue(result.error.contains("Loaded programs (2):"))
        XCTAssertTrue(result.error.contains("1  cli.same"))
        XCTAssertTrue(result.error.contains("2  cli.same"))
        XCTAssertTrue(result.error.contains("more than once"))
        XCTAssertFalse(result.error.contains("3  "))
    }

    func testSourcePreservesCRLFWithoutExtraBlankLines() throws {
        let text = "module cli.crlf\r\non Main(args) {}\r\n"
        let source = try file("crlf.ges", text)
        let result = run(["run", source, "--interactive", "-q"], input: [":source @1", ":quit"])
        XCTAssertEqual(result.code, 0, result.error)
        XCTAssertEqual(result.error, "\n// Source: " + quoted(source) + "\n" + text + "\n")
    }

    func testInteractiveNoDebugSourceNoticeAndTerminalColors() throws {
        let source = try file("no-debug.ges", "module cli.nodebug\non Start() {}")
        XCTAssertEqual(run(["compile", source, "--no-debug", "-q"]).code, 0)
        let binary = directory.appendingPathComponent("no-debug.gesb").path
        let result = run(["run", binary, "--interactive", "--color", "-v"], input: [":source @1", "emit ConsoleOut(12)", ":quit"])
        XCTAssertEqual(result.code, 0, result.error)
        XCTAssertTrue(result.error.contains("No embedded sources available"))
        XCTAssertTrue(result.error.contains("\u{1b}[33memit "))
        XCTAssertTrue(result.output.contains("\u{1b}[34m12"))
    }

    func testInteractiveRuntimeLimitEndsSessionAndRejectsAdditionalHandlers() throws {
        let source = try file("loop.ges", "on Tick() { emit Tick() }")
        let result = run(["run", source, "--interactive", "--max-messages", "2"], input: ["emit Tick()", "emit ConsoleOut(\"must not run\")"])
        XCTAssertEqual(result.code, 1)
        XCTAssertEqual(result.output, "")
        XCTAssertTrue(result.error.contains("cli.runtimeLimit"))
        let injection = run(["run", "--interactive", "-q"], input: ["}\non Injected() {}\non initialization {", ":handler", ":quit"])
        XCTAssertEqual(injection.code, 1)
        XCTAssertTrue(injection.error.contains("cli.interactiveInput"))
        XCTAssertTrue(injection.error.contains("Registered handlers (3):"))
    }

    func testOutputFailureReturnsFailureAndLoadQuoting() throws {
        let source = try file("output.ges", "on Main(args) { emit ConsoleOut(42); emit ErrorCode(7) }")
        let io = ToolIO(output: { _ in throw ToolError.io("closed") }, error: { _ in }, input: { nil }, inputTerminal: false, outputTerminal: false, errorTerminal: false)
        XCTAssertEqual(Tool(io: io).run(["run", source]), 1)
        XCTAssertEqual(try Tool.loadPath("'it''s.ges'"), "it's.ges")
        XCTAssertEqual(try Tool.loadPath("C:\\games\\x.ges"), "C:\\games\\x.ges")
        XCTAssertThrowsError(try Tool.loadPath("\"missing"))
        XCTAssertThrowsError(try Tool.loadPath("\"\""))
    }

    static let schemaText = "schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"
    static let narrowerSchemaText = "schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 255\n"
    static let otherHandleText = "handle @Other of :Contact with id :Number integer between 0 and 9\n"
    static let passingText = "module pass\non Main(args) { emit Seen(target: nothing) }\non Seen(target as @Target) { emit ConsoleOut(target is @Target) }\n"

    func testSchemaOptionDeclaresHandleTypesWithoutResolver() throws {
        let schema = try file("handles.gess", Self.schemaText)
        let pass = try file("pass.ges", Self.passingText)
        let reads = try file("reads.ges", "module reads\non Main(args) { emit ConsoleOut('must not run') }\non Seen(target as @Target) { emit ConsoleOut(target.label) }\n")
        let unknown = run(["check", pass])
        XCTAssertEqual(unknown.code, 1)
        XCTAssertTrue(unknown.error.contains("validate.unknownHandleType"), unknown.error)
        XCTAssertEqual(run(["check", pass, "--schema", schema, "--messages", "off", "--quiet"]).code, 0)
        let binary = directory.appendingPathComponent("reads.gesb").path
        let compile = run(["compile", reads, "--schema", directory.appendingPathComponent("*.gess").path, "-o", binary, "--quiet"])
        XCTAssertEqual(compile.code, 0, compile.error)
        let dump = run(["dump", binary])
        XCTAssertTrue(dump.output.contains("HandleType") && dump.output.contains("\"@Target\""), dump.output)
        let passing = run(["run", pass, "--schema", schema, "--messages", "off", "--quiet"])
        XCTAssertEqual(passing.code, 0, passing.error)
        XCTAssertEqual(passing.output, "false\n")
        let reading = run(["run", reads, "--schema", schema, "--messages", "off", "--quiet"])
        XCTAssertEqual(reading.code, 1)
        XCTAssertTrue(reading.error.contains("link.missingHandleResolver"), reading.error)
        XCTAssertEqual(reading.output, "")
        let bad = try file("bad.gess", "bad\n")
        for command in ["check", "compile", "run"] {
            let failed = run([command, pass, "--schema", bad])
            XCTAssertEqual(failed.code, 1)
            XCTAssertTrue(failed.error.contains("bad.gess(1,1): error schema."), failed.error)
            XCTAssertEqual(failed.output, "")
            let usage = run([command, pass, "--schema"])
            XCTAssertEqual(usage.code, 2)
            XCTAssertTrue(usage.error.contains("cli.usage"), usage.error)
            let removed = run([command, pass, "--handles", schema])
            XCTAssertEqual(removed.code, 2)
            XCTAssertTrue(removed.error.contains("'--handles'"), removed.error)
        }
        XCTAssertFalse(FileManager.default.fileExists(atPath: directory.appendingPathComponent("pass.gesb").path))
        let interactive = run(
            ["run", "--interactive", "--schema", schema, "--quiet"],
            input: ["emit ConsoleOut(nothing is @Target)", ":load \(pass)", "emit Seen(target: nothing)", ":reload", "emit Seen(target: nothing)", ":load \(reads)"]
        )
        XCTAssertEqual(interactive.code, 1)
        XCTAssertEqual(interactive.output, "false\nfalse\nfalse\n")
        XCTAssertTrue(interactive.error.contains("link.missingHandleResolver"), interactive.error)
        XCTAssertTrue(run(["run", "--interactive", "--quiet"], input: ["emit ConsoleOut(nothing is @Target)"]).error.contains("validate.unknownHandleType"))
    }

    func testImportAndOpenOptionsLimitWhatSourcesKnow() throws {
        let schema = try file("handles.gess", Self.schemaText + "schema :Note as { text: :Text }\nmessage Ping(level: :Number)\n")
        let pass = try file("pass.ges", Self.passingText)
        let imports = try file("imports.ges", "import @Target, :Note\nimport inbound Ping\non Main(args) { emit ConsoleOut(args is :Note) }\non Ping(level) { emit ConsoleOut(level) }\n")
        for command in ["check", "compile", "run"] {
            XCTAssertEqual(run([command, pass, "--schema", schema, "--import", "@Target", "--quiet"]).code, 0)
            let other = run([command, pass, "--schema", schema, "--import", ":Note", "--quiet"])
            XCTAssertEqual(other.code, 1)
            XCTAssertTrue(other.error.contains("validate.unknownHandleType"), other.error)
            let bad = run([command, pass, "--schema", schema, "--import", "@Target", "--import", ":Nothere"])
            XCTAssertTrue(bad.error.contains("imports(2,1): error validate.unknownImport"), bad.error)
            XCTAssertEqual(run([command, imports, "--schema", schema, "--messages", "off", "--quiet"]).code, 0)
            XCTAssertEqual(run([command, imports, "--schema", schema, "--open", "@Target", "--open", ":Note", "--open", "inbound Ping", "--quiet"]).code, 0)
            let closed = run([command, imports, "--schema", schema, "--open", ":Note"])
            XCTAssertEqual(closed.code, 1)
            XCTAssertTrue(closed.error.contains("(2,16): error validate.importNotOpen"), closed.error)
            let none = run([command, imports, "--schema", schema, "--open", ""])
            XCTAssertEqual(none.error.components(separatedBy: "validate.importNotOpen").count, 3, none.error)
            // An empty import imports nothing, not even the handle types; sources still import themselves.
            let empty = run([command, pass, "--schema", schema, "--import", ""])
            XCTAssertTrue(empty.error.contains("validate.unknownHandleType"), empty.error)
            XCTAssertEqual(run([command, imports, "--schema", schema, "--import", "", "--quiet"]).code, 0)
            let alone = run([command, pass, "--import", "@Target"])
            XCTAssertTrue(alone.error.contains("imports(1,1): error validate.unknownImport"), alone.error)
            for arguments in [[command, pass, "--open", "@Target"], [command, pass, "--schema", schema, "--import"], [command, pass, "--schema", schema, "--open"]] {
                let usage = run(arguments)
                XCTAssertEqual(usage.code, 2)
                XCTAssertTrue(usage.error.contains("cli.usage"), usage.error)
            }
        }
        let interactive = run(["run", "--interactive", "--schema", schema, "--import", ":Note", "--quiet"], input: ["emit ConsoleOut(nothing is :Note)", ":load \(imports)", "emit Main(args: 1)", ":reload", "emit Ping(level: 2)"])
        XCTAssertEqual(interactive.code, 0, interactive.error)
        XCTAssertEqual(interactive.output, "false\nfalse\n2\n")
    }

    // The modules GES ships need no --schema, and a run and a measurement offer what they declare.
    func testShippedModulesNeedNoSchema() throws {
        let body = "on Main(args) { let disc be :Disc(radius: 2m)\n emit ConsoleOut(:geometry.bounds(disc).upper, :host.storage().bytes, :host.now() is :Instant) }\n"
        let written = try file("written.ges", "import ges.geometry\nimport ges.host\n" + body)
        let plain = try file("plain.ges", body)
        let binary = directory.appendingPathComponent("shapes.gesb").path
        for arguments in [[written], [plain, "--import", "ges.geometry", "--import", "ges.host"]] {
            XCTAssertEqual(run(["check"] + arguments + ["--quiet"]).code, 0)
            XCTAssertEqual(run(["compile"] + arguments + ["-o", binary, "--quiet"]).code, 0)
            for result in [run(["run"] + arguments + ["--quiet"]), run(["run", binary, "--quiet"])] { XCTAssertEqual(result.output, ":Point(x: 2m, y: 2m, z: 0m)0true\n", result.error) }
        }
        XCTAssertEqual(run(["bench", binary, "--warmup", "1", "--iterations", "1"]).code, 0)
        let missing = run(["check", plain])
        XCTAssertEqual(missing.code, 1)
        XCTAssertTrue(missing.error.contains("ges.geometry declares :Disc, but it is not imported."), missing.error)
        XCTAssertTrue(missing.error.contains("ges.host declares :host.now, but it is not imported."), missing.error)
    }

    func testSchemaOptionChecksBinaryHandleImports() throws {
        let schema = try file("handles.gess", Self.schemaText)
        let pass = try file("pass.ges", Self.passingText)
        let binary = directory.appendingPathComponent("pass.gesb").path
        let mismatches = [
            try file("narrower.gess", Self.narrowerSchemaText),
            try file("other.gess", "schema :Contact as { label: :Text max 16 }\n" + Self.otherHandleText),
            try file("empty.gess", "schema :Contact as { label: :Text max 16 }\n"),
        ]
        let compile = run(["compile", pass, "--schema", schema, "--messages", "off", "--quiet"])
        XCTAssertEqual(compile.code, 0, compile.error)
        let matching = run(["run", binary, "--schema", schema, "--messages", "off", "--quiet"])
        XCTAssertEqual(matching.code, 0, matching.error)
        XCTAssertEqual(matching.output, "false\n")
        XCTAssertEqual(run(["run", binary, "--quiet"]).code, 0)
        for mismatch in mismatches {
            let failed = run(["run", binary, "--schema", mismatch, "--quiet"])
            XCTAssertEqual(failed.code, 1)
            XCTAssertTrue(failed.error.contains("link: error link.mismatchedHandleType: ") && failed.error.contains("@Target"), failed.error)
            XCTAssertTrue(failed.error.contains("[program=pass, symbol=Target]"), failed.error)
            XCTAssertEqual(failed.output, "")
        }
        let load = run(["run", "--interactive", "--schema", mismatches[0], "--quiet"], input: [":load \(binary)", "emit Seen(target: nothing)"])
        XCTAssertEqual(load.code, 1)
        XCTAssertTrue(load.error.contains("link.mismatchedHandleType"), load.error)
        XCTAssertEqual(load.output, "")
    }

    // `:reload` reads the schema files again; a schema that fails to read or no longer matches keeps the old session.
    func testReloadReadsSchemasAgain() throws {
        let schema = try file("handles.gess", Self.schemaText)
        let pass = try file("pass.ges", Self.passingText)
        let binary = directory.appendingPathComponent("pass.gesb").path
        let compile = run(["compile", pass, "--schema", schema, "--messages", "off", "--quiet"])
        XCTAssertEqual(compile.code, 0, compile.error)
        var replacements = [Self.narrowerSchemaText, "bad\n", Self.schemaText + Self.otherHandleText]
        let step = [":reload", "emit Seen(target: nothing)"]
        let result = run(
            ["run", "--interactive", "--schema", schema, binary, "--quiet"],
            input: step + step + step + ["emit ConsoleOut(nothing is @Other)"],
            beforeInput: { line in if line == ":reload" { _ = try self.file("handles.gess", replacements.removeFirst()) } }
        )
        XCTAssertEqual(result.code, 1)
        XCTAssertEqual(result.output, "false\nfalse\nfalse\nfalse\n")
        XCTAssertTrue(result.error.contains("link.mismatchedHandleType"), result.error)
        XCTAssertTrue(result.error.contains("handles.gess(1,1): error schema."), result.error)
        XCTAssertFalse(result.error.contains("validate.unknownHandleType"), result.error)
    }
}
