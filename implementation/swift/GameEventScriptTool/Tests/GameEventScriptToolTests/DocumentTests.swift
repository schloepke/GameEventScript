// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime
import XCTest

/// Verifies the document check and format commands and the console's :show, like the C# CLI tests.
final class DocumentTests: XCTestCase {
    private let valid = ":Schema(:DriveUnit)\n// Engine\nid: 'drive'\nmass: 550kg, ready:\nmount: :Vector(x: 0m, y: -0.8m)\n"
    // swift-corelibs-xctest on Linux creates a test case only from a name and a closure.
    #if canImport(Darwin)
        private let tool = ToolTests()
    #else
        private let tool = ToolTests(name: "DocumentTests.tool", testClosure: { _ in })
    #endif

    override func setUpWithError() throws { try tool.setUpWithError() }

    override func tearDownWithError() throws { try tool.tearDownWithError() }

    func testCheckReportsEachInvalidDocument() throws {
        let good = try tool.file("valid.gesd", valid)
        let text = try tool.file("text.gesd", "a: 1\nname: Basic Track\n")
        let form = try tool.file("form.gesd", "range: :Range(1)\n")
        let checked = tool.run(["document", "check", good])
        XCTAssertEqual(checked.code, 0, checked.error)
        XCTAssertEqual(checked.output, "Checked \(good).\n")
        XCTAssertEqual(tool.run(["document", "check", "-q", good]).output, "")

        let invalid = tool.run(["document", "check", good, text, form])
        XCTAssertEqual(invalid.code, 1)
        XCTAssertEqual(invalid.output, "")
        XCTAssertEqual(
            invalid.error,
            "\(text)(2,7): error document.unquotedText: Text values must be quoted.\n\(form)(1,8): error document.invalidLiteral: This is not a valid literal.\n"
        )

        // An unreadable file does not stop the check of the remaining files.
        let missing = tool.directory.appendingPathComponent("missing.gesd").path
        let partial = tool.run(["document", "check", missing, text])
        XCTAssertEqual(partial.code, 1)
        XCTAssertTrue(partial.error.contains("error cli.io:"), partial.error)
        XCTAssertTrue(partial.error.hasSuffix("\(text)(2,7): error document.unquotedText: Text values must be quoted.\n"), partial.error)
        let binary = tool.directory.appendingPathComponent("binary.gesd")
        try Data([0x61, 0x3A, 0x20, 0xFF, 0x0A]).write(to: binary)
        let encoding = tool.run(["document", "check", binary.path, text])
        XCTAssertEqual(encoding.code, 1)
        XCTAssertTrue(encoding.error.hasPrefix("\(binary.path): error cli.invalidEncoding:"), encoding.error)
        XCTAssertTrue(encoding.error.hasSuffix("\(text)(2,7): error document.unquotedText: Text values must be quoted.\n"), encoding.error)
    }

    // Store files, the files they import and state documents have the limits of a host's stores, every other document has those of
    // `GesDocument(parsing:)`, and the message names the limit that applied.
    func testCheckReadsStoresAndTheirStatesWithTheLimitsOfAHost() throws {
        let filler = String(repeating: " ", count: 1_048_576)
        let ordinary = "(1,1): error document.limitExceeded: The document exceeds MaxLiteralInputScalars (1048576).\n"
        let schema = try tool.file(
            "items.gess",
            "schema :Item as { n: :Number, tags: :List(:Number) max 100000 optional }\nhandle @Item of :Item with id :Text max 8\nschema :Note as { n: :Number }\n"
        )
        let state = try tool.file("state.gesd", ":Schema(:Item)\nn: 1" + filler)
        let note = try tool.file("note.gesd", ":Schema(:Note)\nn: 1" + filler)
        let file = try tool.file("file.gesd", ":Schema('items.gess')\nn: 1" + filler)
        let plain = try tool.file("plain.gesd", "n: 1" + filler)
        let store = try tool.file("store.gesd", ":Store(@Item)\nimport 'part.gesd'\na: [n: 1]\nb: import 'state.gesd'" + filler)
        let part = try tool.file("part.gesd", ":Store(@Item)\nc: [n: 1, tags: [" + (0..<70_000).map(String.init).joined(separator: ", ") + "]]" + filler)

        // With its store or without it, a document of the state of a handle type is a state document.
        let stores = tool.run(["document", "check", store, state, "--schema", schema])
        XCTAssertEqual(stores.code, 0, stores.error)
        XCTAssertEqual(stores.output, "Checked store @Item: 3 entries.\nChecked \(state).\n")
        let alone = tool.run(["document", "check", state, "--schema", schema])
        XCTAssertEqual(alone.code, 0, alone.error)
        XCTAssertEqual(alone.output, "Checked \(state).\n")

        let others = tool.run(["document", "check", note, plain, file, store, "--schema", schema])
        XCTAssertEqual(others.code, 1)
        XCTAssertEqual(others.error, note + ordinary + plain + ordinary + file + ordinary)
        // Without --schema nothing tells that the document is a state.
        let unknown = tool.run(["document", "check", state])
        XCTAssertEqual(unknown.code, 1)
        XCTAssertEqual(unknown.error, state + ordinary)

        let beyond = String(repeating: " ", count: 16_777_216)
        _ = try tool.file("state.gesd", ":Schema(:Item)\nn: 1" + beyond)
        _ = try tool.file("part.gesd", ":Store(@Item)\na: [n: 1]" + beyond)
        let refused = tool.run(["document", "check", state, part, "--schema", schema])
        XCTAssertEqual(refused.code, 1)
        XCTAssertEqual(refused.error, part + "(1,1): error document.limitExceeded: GES document exceeds MaxLiteralInputScalars (16777216) at line 1, column 1.\n")
        let long = tool.run(["document", "check", state, "--schema", schema])
        XCTAssertEqual(long.code, 1)
        XCTAssertEqual(long.error, state + "(1,1): error document.limitExceeded: The document exceeds MaxLiteralInputScalars (16777216).\n")
    }

    func testCheckReadsInternalStoresWithTheLimitsOfAHost() throws {
        let filler = String(repeating: " ", count: 1_048_576)
        let program = try tool.file("tides.ges", "module main\nrecord :Tide as { level: :Number default 1 }\nhandle @Tide of :Tide with id :Number integer between 0 and 10\n")
        let store = try tool.file("tides.gesd", ":Store(@Tide)\n4: [level: 2]" + filler)
        let state = try tool.file("tide.gesd", ":Schema(:Tide)\nlevel: 3" + filler)
        let result = tool.run(["document", "check", store, state, "--program", program])
        XCTAssertEqual(result.code, 0, result.error)
        XCTAssertEqual(result.output, "Checked store @Tide: 1 entry.\nChecked \(state).\n")
    }

    // Format and :show take every document up to the limits of a host's stores; a store file shows no false error.
    func testFormatAndShowTakeLongDocuments() throws {
        let filler = String(repeating: " ", count: 1_048_576)
        let schema = try tool.file("items.gess", "schema :Note as { n: :Number }\n")
        let note = try tool.file("note.gesd", ":Schema(:Note)\nn: 1" + filler)
        let list = try tool.file("list.gesd", "list: [" + [String](repeating: "1", count: 70_000).joined(separator: ", ") + "]\n")
        let store = try tool.file("store.gesd", ":Store(@Item)\na: [n: 1]" + filler + "\n")
        for arguments in [["document", "format", note], ["document", "format", note, "--schema", schema]] {
            let formatted = tool.run(arguments)
            XCTAssertEqual(formatted.code, 0, formatted.error)
            XCTAssertEqual(formatted.output, ":Schema(:Note)\nn: 1\n")
        }
        XCTAssertEqual(tool.run(["document", "format", list]).code, 0)

        let shown = tool.run(["run", "--interactive", "--quiet", "--color"], input: [":show \(note)", ":show \(list)", ":show \(store)", ":quit"])
        XCTAssertEqual(shown.code, 0)
        XCTAssertFalse(shown.error.contains(": error "))

        _ = try tool.file("note.gesd", ":Schema(:Note)\nn: 1" + String(repeating: " ", count: 16_777_216))
        for arguments in [["document", "format", note], ["document", "format", note, "--schema", schema]] {
            let refused = tool.run(arguments)
            XCTAssertEqual(refused.code, 1)
            XCTAssertEqual(refused.error, note + "(1,1): error document.limitExceeded: The document exceeds MaxLiteralInputScalars (16777216).\n")
        }
    }

    // Each state keeps the limits of value JSON; the first entry over them is named.
    func testStoreExportReadsLongStoresAndNamesAnEntryThatIsTooLarge() throws {
        let schema = try tool.file("lists.gess", "schema :Unit as { tags: :List(:Number) max 100000 }\nhandle @Unit of :Unit with id :Text max 8\n")

        func entry(_ id: String, _ count: Int) -> String { "\(id): [tags: [" + [String](repeating: "1", count: count).joined(separator: ", ") + "]]\n" }

        let store = try tool.file("lists.gesd", ":Store(@Unit)\n" + entry("a", 40_000) + entry("b", 40_000) + String(repeating: " ", count: 1_048_576))
        let written = tool.run(["store", "export", store, "--schema", schema])
        XCTAssertEqual(written.code, 0, written.error)

        _ = try tool.file("lists.gesd", ":Store(@Unit)\n" + entry("a", 1) + entry("b", 70_000))
        let refused = tool.run(["store", "export", store, "--schema", schema])
        XCTAssertEqual(refused.code, 1)
        XCTAssertEqual(refused.output, "")
        XCTAssertEqual(refused.error, "error message.resourceLimit: The entry @Unit:b cannot be written as value JSON V1.\n")
    }

    func testFormatPrintsAndWritesTheRecommendedLayout() throws {
        let path = try tool.file("valid.gesd", valid)
        let expected = ":Schema(:DriveUnit)\nid: \"drive\"\nmass: 550kg\nready: true\nmount: :Vector(x: 0m, y: -0.8m, z: 0m)\n"
        let printed = tool.run(["document", "format", path])
        XCTAssertEqual(printed.code, 0, printed.error)
        XCTAssertEqual(printed.output, expected)
        XCTAssertEqual(try GesDocument(parsing: printed.output), try GesDocument(parsing: valid))
        let destination = tool.directory.appendingPathComponent("out/formatted.gesd").path
        XCTAssertEqual(tool.run(["document", "format", path, "-o", destination]).code, 0)
        XCTAssertEqual(try String(contentsOfFile: destination, encoding: .utf8), expected)
    }

    // Format keeps the entry order of the text in nested Maps and Records.
    func testFormatKeepsTheEntryOrderOfTheText() throws {
        let path = try tool.file("order.gesd", "zeta: 1\nalpha: [c: 1, b: [y: 2, x: 1]]\nrecord: :Record(\"Unit\", [z: 1, a: 2])\n")
        let printed = tool.run(["document", "format", path])
        XCTAssertEqual(printed.code, 0, printed.error)
        XCTAssertEqual(printed.output, "zeta: 1\nalpha: [c: 1, b: [y: 2, x: 1]]\nrecord: :Record(\"Unit\", [z: 1, a: 2])\n")
    }

    func testFormatOfAnInvalidDocumentKeepsTheOutput() throws {
        let bad = try tool.file("bad.gesd", "a: [1, 2\n")
        let previous = try tool.file("previous.gesd", "previous")
        let result = tool.run(["document", "format", bad, "-o", previous])
        XCTAssertEqual(result.code, 1)
        XCTAssertEqual(result.error, "\(bad)(1,4): error document.unclosedBracket: This bracket is never closed.\n")
        XCTAssertEqual(try String(contentsOfFile: previous, encoding: .utf8), "previous")
    }

    // Data deeper than a recursive List's depth inside a union is reported at the List where the depth runs out.
    func testCheckReportsDataTooDeepWhereTheDepthRunsOut() throws {
        let schema = try tool.file("deep.gess", "schema :Loadout as { root: :Bind }\nschema :Bind as {\n  name: :Text max 8\n  units: :List(id: :Text max 8 | bind: :Bind) max 4 depth 3\n}\n")
        let document = try tool.file("deep.gesd", ":Schema(:Loadout)\nroot: [name: 'a', units: [[name: 'b', units: [[name: 'c', units: ['z']]]]]]\n")
        let check = tool.run(["document", "check", document, "--schema", schema])
        XCTAssertEqual(check.code, 1)
        XCTAssertTrue(check.error.contains("deep.gesd(2,66): error document.tooDeep: "), check.error)
        XCTAssertTrue(check.error.contains(": deeper than depth 3."), check.error)
    }

    // A pinned reference in an unpinned handle field breaks the schema, which reading alone accepts.
    func testCheckWithSchemasChecksEachDocumentAgainstItsHeader() throws {
        let state = try tool.file("state.gess", "schema :Composition as { name: :Text max 32 }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\n")
        let army = try tool.file("army.gess", "schema :Army as { parts: :List(@Unit) max 4 }\n")
        let pinned = try tool.file("pinned.gesd", ":Schema(:Army)\nparts: [@Unit:x~#live]\n")
        let good = try tool.file("army.gesd", ":Schema(:Army)\nparts: [@Unit:x, @Unit:y]\n")
        let plain = try tool.file("plain.gesd", "parts: [@Unit:x~#live]\n")
        let file = try tool.file("sub/file.gesd", ":Schema('../army.gess')\nparts: [@Unit:x]\n")
        let filePinned = try tool.file("sub/pinned.gesd", ":Schema('../army.gess')\nparts: [@Unit:x~#live]\n")
        let other = try tool.file("other.gesd", ":Schema('other.gess')\nparts: [@Unit:x]\n")
        let unknown = try tool.file("unknown.gesd", ":Schema(:Navy)\nparts: [@Unit:x]\n")

        // Without --schema only reading is checked.
        let read = tool.run(["document", "check", pinned, other, unknown])
        XCTAssertEqual(read.code, 0, read.error)
        XCTAssertEqual(read.output, "Checked 3 documents.\n")

        let valid = tool.run(["document", "check", good, plain, file, "--schema", state, "--schema", army])
        XCTAssertEqual(valid.code, 0, valid.error)
        XCTAssertEqual(valid.output, "Checked 3 documents.\n")

        let pattern = tool.directory.appendingPathComponent("*.gess").path
        let invalid = tool.run(["document", "check", pinned, filePinned, other, unknown, good, "--schema", pattern])
        XCTAssertEqual(invalid.code, 1)
        XCTAssertEqual(invalid.output, "")
        XCTAssertEqual(
            invalid.error,
            """
            \(pinned)(2,9): error document.unexpectedVersion: The document breaks its schema (document.unexpectedVersion) at line 2, column 9.
            \(filePinned)(2,9): error document.unexpectedVersion: The document breaks its schema (document.unexpectedVersion) at line 2, column 9.
            \(other): error schema.unknownName: The schema file 'other.gess' is none of the files given with --schema.
            \(unknown): error schema.unknownName: ':Navy' is not declared.

            """
        )

        // A schema error stops before any document, as for compile.
        let broken = try tool.file("broken.gess", "schema :Broken { }\n")
        let failed = tool.run(["document", "check", good, "--schema", broken])
        XCTAssertEqual(failed.code, 1)
        XCTAssertTrue(failed.error.hasPrefix("\(broken)(1,16): error schema.syntax:"), failed.error)
        XCTAssertEqual(failed.output, "")
    }

    // Check with --schema reads the bare names of a document with a schema header, which plain reading rejects, and reports
    // a name the schema does not declare and a reading error at their positions.
    func testCheckWithSchemasReadsBareNames() throws {
        let schema = try tool.file(
            "view.gess",
            "schema :State as { level: :Percentage }\nhandle @Generator of :State with id :Number integer between 0 and 7\n"
                + "message SetLevel(level: :Percentage)\nmessages Actions as (SetLevel)\n"
                + "schema :View as { source: :Type handle, actions: :HandlerSet, path: :Text max 32 path in source }\n"
        )
        let view = try tool.file("view.gesd", ":Schema(:View)\nsource: @Generator\nactions: Actions\npath: level\n")
        let unknown = try tool.file("unknown.gesd", ":Schema(:View)\nsource: @Generator\nactions: Actions\npath: mode\n")
        let broken = try tool.file("broken.gesd", ":Schema(:View)\nsource: @Generator\nactions: [\n")
        let plain = try tool.file("plain.gesd", "path: level\n")
        let valid = tool.run(["document", "check", view, "--schema", schema])
        XCTAssertEqual(valid.code, 0, valid.error)
        XCTAssertEqual(valid.output, "Checked \(view).\n")

        let invalid = tool.run(["document", "check", unknown, broken, plain, "--schema", schema])
        XCTAssertEqual(invalid.code, 1)
        let lines = invalid.error.split(separator: "\n").map(String.init)
        XCTAssertEqual(lines.count, 3, invalid.error)
        guard lines.count == 3 else { return }
        XCTAssertTrue(lines[0].hasPrefix("\(unknown)(4,7): error document.unknownName: "), lines[0])
        XCTAssertEqual(lines[1], "\(broken)(3,10): error document.unclosedBracket: This bracket is never closed.")
        XCTAssertTrue(lines[2].hasPrefix("\(plain)(1,7): error document.unquotedText: "), lines[2])
    }

    // Format with --schema formats a document with a schema header as its check reads it, writing bare names bare again, and
    // reports the check's first error; without --schema a bare name stays a reading error.
    func testFormatWithSchemasWritesBareNames() throws {
        let schema = try tool.file(
            "view.gess",
            "schema :State as { level: :Percentage }\nhandle @Generator of :State with id :Number integer between 0 and 7\n"
                + "message SetLevel(level: :Percentage)\nmessages Actions as (SetLevel)\n"
                + "schema :Node as { path: :Text max 32 path in source, send: :Handler in actions optional }\n"
                + "schema :View as { source: :Type handle, actions: :HandlerSet, body: :Node }\n"
        )
        let view = try tool.file("view.gesd", ":Schema(:View)\nsource: @Generator  // the generator\nactions: Actions\nbody: [path: level, send: SetLevel(level)]\n")
        let unknown = try tool.file("unknown.gesd", ":Schema(:View)\nsource: @Generator\nactions: Actions\nbody: [path: mode]\n")
        let formatted = tool.run(["document", "format", view, "--schema", schema])
        XCTAssertEqual(formatted.code, 0, formatted.error)
        XCTAssertEqual(formatted.output, ":Schema(:View)\nsource: @Generator\nactions: Actions\nbody: [path: level, send: SetLevel(level)]\n")

        let out = try tool.file("out.gesd", "")
        let written = tool.run(["document", "format", view, "--schema", schema, "-o", out])
        XCTAssertEqual(written.code, 0, written.error)
        let check = tool.run(["document", "check", out, "--schema", schema])
        XCTAssertEqual(check.code, 0, check.error)

        let failed = tool.run(["document", "format", unknown, "--schema", schema])
        XCTAssertEqual(failed.code, 1)
        XCTAssertTrue(failed.error.hasPrefix("\(unknown)(4,14): error document.unknownName: "), failed.error)

        let plain = tool.run(["document", "format", view])
        XCTAssertEqual(plain.code, 1)
        XCTAssertTrue(plain.error.hasPrefix("\(view)(2,9): error document."), plain.error)
    }

    // Format with --schema and --blocks writes the records of a schema with a block form as blocks, which format without --blocks
    // writes back as the records the document wrote as Maps.
    func testFormatWithBlocksWritesBlocks() throws {
        let schema = try tool.file(
            "view.gess",
            "tags :Kind as (#column, #row, #text, #spacer)\n"
                + "schema :Node as {\n  kind: :Kind block word\n  path: :Text max 32 optional block value\n  gap: :Number integer between 0 and 8 optional\n"
                + "  children: :List(:Node) max 8 depth 4 optional block body\n}\nschema :View as { body: :Node }\n"
        )
        let records = try tool.file(
            "records.gesd",
            ":Schema(:View)\nbody: [kind: #column, gap: 2, children: [[kind: #row, path: 'rows', children: [[kind: #text, path: 'label'], [kind: #spacer]]], [kind: #row, children: []]]]\n"
        )
        let blocks = ":Schema(:View)\nbody: column gap: 2 {\n  row \"rows\" {\n    text \"label\"\n    spacer\n  }\n  row {}\n}\n"
        let formatted = tool.run(["document", "format", records, "--schema", schema, "--blocks"])
        XCTAssertEqual(formatted.code, 0, formatted.error)
        XCTAssertEqual(formatted.output, blocks)

        let written = try tool.file("blocks.gesd", blocks)
        let back = tool.run(["document", "format", written, "--schema", schema])
        XCTAssertEqual(back.code, 0, back.error)
        XCTAssertEqual(
            back.output,
            ":Schema(:View)\nbody: [\n  kind: #column\n  gap: 2\n  children: [\n    [kind: #row, path: \"rows\", children: [[kind: #text, path: \"label\"], [kind: #spacer]]]\n    [kind: #row, children: []]\n  ]\n]\n"
        )
    }

    // Each store is read after the ones before it, every error is reported with its file and position, and a valid
    // store reports its entry count.
    func testCheckReadsStoreFilesAsOneRead() throws {
        let schemas = try tool.file(
            "units.gess",
            """
            schema :Hull as { armor: :Number integer between 0 and 100 }
            handle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)
            schema :Composition as { name: :Text max 64, hull: @Hull~, escort: @Unit optional }
            handle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)
            handle @Slot of :Composition attached to @Unit with part :Number integer between 0 and 15

            """
        )
        let hulls = try tool.file("content/hulls.gesd", ":Store(@Hull)\nlight: [armor: 20]\nheavy: [armor: 80]\n")
        let units = try tool.file("content/units.gesd", ":Store(@Unit)\nimport 'drones/all.gesd'\nscout: [name: 'Scout', hull: @Hull:light~]\n")
        let drones = try tool.file("content/drones/all.gesd", ":Store(@Unit)\nmodule drone {\n  gnabblo: [name: 'Gnabblo', hull: @Hull:heavy~, escort: @scout]\n}\n")
        let plain = try tool.file("plain.gesd", "a: 1\n")
        let stores = [hulls, units]

        let valid = tool.run(["document", "check", "--schema", schemas] + stores + [plain])
        XCTAssertEqual(valid.code, 0, valid.error)
        XCTAssertEqual(valid.output, "Checked store @Hull: 2 entries.\nChecked store @Unit: 2 entries.\nChecked \(plain).\n")
        XCTAssertEqual(tool.run(["document", "check", "--schema", schemas, "-q"] + stores).output, "")

        // One file of both types, read whole or for one type; a pin into an unread type needs its store.
        let all = try tool.file(
            "all.gesd",
            ":Store(@Hull, @Unit)\n@Hull {\n  light: [armor: 20]\n}\n@Unit {\n  import 'content/drones/all.gesd'\n  scout: [name: 'Scout', hull: @Hull:light~]\n}\n"
        )
        _ = try tool.file("content/drones/all.gesd", ":Store(@Unit)\nmodule drone {\n  gnabblo: [name: 'Gnabblo', hull: @Hull:light~, escort: @scout]\n}\n")
        let both = tool.run(["document", "check", "--schema", schemas, all])
        XCTAssertEqual(both.code, 0, both.error)
        XCTAssertEqual(both.output, "Checked store @Hull: 1 entry.\nChecked store @Unit: 2 entries.\n")
        let hullsOnly = tool.run(["document", "check", "--schema", schemas, all, "--store", "@Hull"])
        XCTAssertEqual(hullsOnly.code, 0, hullsOnly.error)
        XCTAssertEqual(hullsOnly.output, "Checked store @Hull: 1 entry.\n")
        let unitsOnly = tool.run(["document", "check", "--schema", schemas, all, "--store", "@Unit"])
        XCTAssertEqual(unitsOnly.code, 1)
        XCTAssertTrue(unitsOnly.error.contains("error store.invalidPin:"), unitsOnly.error)

        _ = try tool.file("content/drones/all.gesd", ":Store(@Unit)\nmodule drone {\n  gnabblo: [name: 'Gnabblo', hull: @Hull:hevy~, escort: @scout]\n}\n")
        let invalid = tool.run(["document", "check", "--schema", schemas] + stores)
        XCTAssertEqual(invalid.code, 1)
        XCTAssertEqual(invalid.output, "")
        XCTAssertEqual(invalid.error, "\(drones)(3,36): error store.unknownReference: @Hull:hevy names no entry. Did you mean @Hull:heavy?\n")

        let missing = tool.run(["document", "check", "--schema", schemas, hulls, "--store", "@Unit"])
        XCTAssertEqual(missing.code, 1)
        XCTAssertTrue(missing.error.contains("\(hulls)(1,1): error store.importType:"), missing.error)

        let ships = try tool.file("ships.gesd", ":Store(@Ship)\n")
        let unknown = tool.run(["document", "check", "--schema", schemas, ships])
        XCTAssertEqual(unknown.code, 1)
        XCTAssertEqual(unknown.error, "\(ships): error schema.unknownName: The schemas of --schema declare no handle type @Ship.\n")

        // An attached type's entries are keyed by their root's id and their part.
        _ = try tool.file("content/drones/all.gesd", ":Store(@Unit)\nmodule drone {\n  gnabblo: [name: 'Gnabblo', hull: @Hull:light~, escort: @scout]\n}\n")
        let slots = try tool.file("slots.gesd", ":Store(@Slot)\nscout/0: [name: 'Bay', hull: @Hull:light~]\n")
        let attached = tool.run(["document", "check", "--schema", schemas, all, slots])
        XCTAssertEqual(attached.code, 0, attached.error)
        XCTAssertEqual(attached.output, "Checked store @Hull: 1 entry.\nChecked store @Unit: 2 entries.\nChecked store @Slot: 1 entry.\n")
    }

    // An internal type of a Program of --program is read as its host loads it: id range and field rules apply.
    func testCheckReadsStateDocumentsAgainstTheStores() throws {
        let schemas = try tool.file(
            "units.gess",
            "schema :Composition as { name: :Text max 64, parts: :List(composition: @Unit | part: :Part) max 8 optional }\n"
                + "schema :Part as { use: @Unit, mount: :Tag max 16 optional }\nhandle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\n"
        )
        let units = try tool.file("units.gesd", ":Store(@Unit)\nmodule chassis.rover {\n  basic: [name: 'Rover']\n}\nmodule drive.wheeled { basic: [name: 'Wheels'] }\n")
        let bot = try tool.file("bot.gesd", ":Schema(:Composition)\nname: 'Rusher'\nparts: [[use: @chassis.rover.basic, mount: #front], @drive.wheeled.basic]\n")
        let bad = try tool.file("bad.gesd", ":Schema(:Composition)\nname: 'Bad'\nparts: [[use: @chassis.rover.basik]]\n")

        let valid = tool.run(["document", "check", bot, units, "--schema", schemas])
        XCTAssertEqual(valid.code, 0, valid.error)
        XCTAssertEqual(valid.output, "Checked store @Unit: 2 entries.\nChecked \(bot).\n")
        let invalid = tool.run(["document", "check", bot, bad, units, "--schema", schemas, "-q"])
        XCTAssertEqual(invalid.code, 1)
        XCTAssertEqual(invalid.error, "\(bad)(3,15): error store.unknownReference: @chassis.rover.basik names no entry. Did you mean @chassis.rover.basic?\n")
        let alone = tool.run(["document", "check", bot, "--schema", schemas])
        XCTAssertEqual(alone.code, 1)
        let message = "error document.invalidHandle: This is not a handle, or a handle key has a version."
        XCTAssertEqual(alone.error, "\(bot)(3,15): \(message)\n\(bot)(3,53): \(message)\n")
        _ = try tool.file("units.gesd", ":Store(@Unit)\nscout: [name: 3]\n")
        let broken = tool.run(["document", "check", bad, units, "--schema", schemas])
        XCTAssertEqual(broken.code, 1)
        XCTAssertTrue(broken.error.hasPrefix("\(units)(2,15): error document."), broken.error)
        XCTAssertFalse(broken.error.dropLast().contains("\n"), broken.error)
    }

    func testCheckBindsParameters() throws {
        let world = try tool.file("world.gess", "parameter worldWidth: :Quantity(m)\nschema :Place as { x: :Quantity(m) between 0m and worldWidth }\n")
        let place = try tool.file("place.gesd", ":Schema(:Place)\nx: 300m\n")
        XCTAssertEqual(tool.run(["document", "check", place, "--schema", world]).code, 0)
        let wide = tool.run(["document", "check", place, "--schema", world, "--param", "worldWidth=500m"])
        XCTAssertEqual(wide.code, 0, wide.error)
        let narrow = tool.run(["document", "check", place, "--schema", world, "--param", "worldWidth=200m"])
        XCTAssertEqual(narrow.code, 1)
        XCTAssertTrue(narrow.error.hasPrefix("\(place)(2,4): error document."), narrow.error)
        let unknown = tool.run(["document", "check", place, "--schema", world, "--param", "height=2m"])
        XCTAssertEqual(unknown.code, 2)
        XCTAssertEqual(unknown.error, "error build.unknownParameter: No source of --schema declares the parameter 'height'.\n")
        let kind = tool.run(["document", "check", place, "--schema", world, "--param", "worldWidth=5"])
        XCTAssertEqual(kind.code, 2)
        XCTAssertEqual(kind.error, "error build.parameterType: 'worldWidth' is declared :Quantity(m) in \(world); this is a Number.\n")
    }

    func testCheckReadsInternalStoresAgainstTheirPrograms() throws {
        let source = try tool.file(
            "tides.ges",
            "module main\nrecord :Wave as { origin: :Number default 0, speed: :Number clamped between 0 and 9 default 0 }\n"
                + "handle @Wave of :Wave with id :Number integer between 0 and 100\nrecord :Tide as { level: :Number default 1 }\n"
                + "handle @Tide of :Tide with id :Number integer between 0 and 10\n"
        )
        let tides = try tool.file("tides.gesd", ":Store(@Wave, @Tide)\n@Wave {\n  1: [speed: 7]\n  2: [origin: 3]\n}\n@Tide {\n  4: [level: 2]\n}\n")
        let far = try tool.file("far.gesd", ":Store(@Wave)\n200: [speed: 1]\n")
        let field = try tool.file("field.gesd", ":Store(@Wave)\n3: [foo: 1]\n")

        let valid = tool.run(["document", "check", tides, "--program", source])
        XCTAssertEqual(valid.code, 0, valid.error)
        XCTAssertEqual(valid.output, "Checked store @Wave: 2 entries.\nChecked store @Tide: 1 entry.\n")
        let tidesOnly = tool.run(["document", "check", tides, "--program", source, "--store", "@Tide"])
        XCTAssertEqual(tidesOnly.code, 0, tidesOnly.error)
        XCTAssertEqual(tidesOnly.output, "Checked store @Tide: 1 entry.\n")

        let outside = tool.run(["document", "check", far, "--program", source])
        XCTAssertEqual(outside.code, 1)
        XCTAssertEqual(outside.error, "\(far)(2,1): error store.invalidId: The id 200 lies outside 0...100.\n")
        let unknownField = tool.run(["document", "check", field, "--program", source])
        XCTAssertEqual(unknownField.code, 1)
        XCTAssertEqual(unknownField.error, "\(field)(2,5): error document.unknownField: The state :Wave of @Wave has no written field foo.\n")

        let binary = tool.directory.appendingPathComponent("tides.gesb").path
        let compiled = tool.run(["compile", source, "-o", binary, "-q"])
        XCTAssertEqual(compiled.code, 0, compiled.error)
        XCTAssertEqual(tool.run(["document", "check", tides, "--program", binary, "-q"]).code, 0)

        let ships = try tool.file("ships.gesd", ":Store(@Ship)\n")
        let unknown = tool.run(["document", "check", ships, "--program", source])
        XCTAssertEqual(unknown.code, 1)
        XCTAssertEqual(unknown.error, "\(ships): error schema.unknownName: Neither --schema nor --program declares a handle type @Ship.\n")
        XCTAssertEqual(tool.run(["document", "check", tides]).code, 2)
        let plain = try tool.file("plain.gesd", "a: 1\n")
        XCTAssertEqual(tool.run(["document", "check", plain, "--program", source]).code, 2)
    }

    func testUsageErrorsExitWithTwo() throws {
        let a = try tool.file("a.gesd", valid)
        let b = try tool.file("b.gesd", valid)
        let g = try tool.file("a.gess", "schema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n")
        let s = try tool.file("s.gesd", ":Store(@Unit)\nscout: [name: 'Scout']\n")
        for arguments in [
            ["document"], ["document", "lint", a], ["document", "check"], ["document", "format", a, b], ["document", "format", a, "-o", a], ["document", "check", "--color", a], ["document", "check", ""], ["document", "format", "", "-o", "out.gesd"],
            ["document", "check", a, "--schema"], ["document", "check", a, "--schema", "-q"],
            ["document", "check", "--store", "@Unit", a], ["document", "check", "--schema", "a.gess", "--store", "Unit", a], ["document", "check", "--schema", g, a, "--store"],
            ["document", "check", "--schema", g, "--store", "@Unit"], ["document", "check", "--schema", g, "--store", "@Unit", a],
            ["document", "check", "--schema", g, "--store", "@Unit", "--store", "@Unit", s], ["document", "check", "--schema", g, s, s],
            ["document", "check", s], ["document", "format", a, "--store", "@Unit"], ["document", "format", a, "--blocks"], ["document", "check", a, "--schema", g, "--blocks"],
            ["document", "check", a, "--param", "x=1"], ["document", "check", a, "--schema", g, "--param"], ["document", "check", a, "--schema", g, "--param", "x"],
            ["document", "check", a, "--schema", g, "--param", "=1"], ["document", "format", a, "--schema", g, "--param", "x=1"],
        ] {
            let result = tool.run(arguments)
            XCTAssertEqual(result.code, 2, "\(arguments) \(result.error)")
            if arguments.count > 1 { XCTAssertTrue(result.error.contains("cli.usage"), result.error) }
        }
    }

    func testShowMarksErrorsBelowTheText() throws {
        let bad = try tool.file("bad.gesd", "a: 1\nname: Basic Track\n")
        let form = try tool.file("form.gesd", "range: :Range(1)\n")
        let source = try tool.file("source.ges", "on Start {\n")
        let result = tool.run(["run", "--interactive", "--quiet"], input: [":show \(bad)", ":show \(form)", ":show \(source)", ":quit"])
        XCTAssertEqual(result.code, 0, result.error)
        let expected = [
            "", "// File: \"\(bad)\"", "a: 1", "name: Basic Track",
            "\(bad)(2,7): error document.unquotedText: Text values must be quoted.", "  name: Basic Track", "        ^^^^^", "",
            "", "// File: \"\(form)\"", "range: :Range(1)",
            "\(form)(1,8): error document.invalidLiteral: This is not a valid literal.", "  range: :Range(1)", "         ^^^^^^", "",
            "", "// File: \"\(source)\"", "on Start {", "",
        ].joined(separator: "\n")
        XCTAssertTrue(result.error.hasPrefix(expected), result.error)
        XCTAssertTrue(result.error.contains("\(source)(2,1): error parse.syntax:"), result.error)
        XCTAssertEqual(result.output, "")

        // Tabs and wide characters before the range move the caret by their display width.
        let wide = try tool.file("wide.gesd", "t: ['\u{65E5}\u{672C}', '\u{1F468}\u{200D}\u{1F469}\u{200D}\u{1F467}',\tBasic]\n")
        let shown = tool.run(["run", "--interactive", "--quiet"], input: [":show \(wide)", ":quit"])
        XCTAssertTrue(shown.error.contains("\(wide)(1,20): error document.unquotedText: Text values must be quoted.\n  t: ['\u{65E5}\u{672C}', '\u{1F468}\u{200D}\u{1F469}\u{200D}\u{1F467}',   Basic]\n                      ^^^^^\n"), shown.error)
    }
}
