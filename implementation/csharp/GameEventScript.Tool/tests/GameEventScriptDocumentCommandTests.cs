// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Tests.Native.Tool;

/// <summary>Verifies the document check and format commands and the console's :show through the CLI process.</summary>
[TestClass]
public sealed class GameEventScriptDocumentCommandTests
{
    private const string Valid = ":Schema(:DriveUnit)\n// Engine\nid: 'drive'\nmass: 550kg, ready:\nmount: :Vector(x: 0m, y: -0.8m)\n";
    private string _directory = null!;

    /// <summary>Creates an isolated directory for document files.</summary>
    [TestInitialize]
    public void CreateWorkspace()
    {
        _directory = Path.Combine(TestRepositoryPaths.Root, "artifacts", "csharp", "tests", "tool-document", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Deletes the test's files.</summary>
    [TestCleanup]
    public void DeleteWorkspace() => Directory.Delete(_directory, true);

    /// <summary>Verifies that check reports the first error of each document with its line and column.</summary>
    [TestMethod]
    public void CheckReportsEachInvalidDocument()
    {
        Write("valid.gesd", Valid);
        Write("text.gesd", "a: 1\nname: Basic Track\n");
        Write("form.gesd", "range: :Range(1)\n");
        var valid = Run("document", "check", "valid.gesd");
        Assert.AreEqual(0, valid.ExitCode, valid.StandardError);
        Assert.AreEqual(Lines("Checked valid.gesd."), valid.StandardOutput);
        Assert.AreEqual(string.Empty, valid.StandardError);
        Assert.AreEqual(string.Empty, Run("document", "check", "-q", "valid.gesd").StandardOutput);

        var invalid = Run("document", "check", "valid.gesd", "text.gesd", "form.gesd");
        Assert.AreEqual(1, invalid.ExitCode);
        Assert.AreEqual(string.Empty, invalid.StandardOutput);
        Assert.AreEqual(Lines(
            "text.gesd(2,7): error document.unquotedText: Text values must be quoted.",
            "form.gesd(1,8): error document.invalidLiteral: This is not a valid literal."), invalid.StandardError);

        // An unreadable file does not stop the check of the remaining files.
        var partial = Run("document", "check", "missing.gesd", "text.gesd");
        Assert.AreEqual(1, partial.ExitCode);
        StringAssert.Contains(partial.StandardError, "error cli.io:");
        StringAssert.EndsWith(partial.StandardError, Lines("text.gesd(2,7): error document.unquotedText: Text values must be quoted."));
        File.WriteAllBytes(Path.Combine(_directory, "binary.gesd"), [0x61, 0x3A, 0x20, 0xFF, 0x0A]);
        var encoding = Run("document", "check", "binary.gesd", "text.gesd");
        Assert.AreEqual(1, encoding.ExitCode);
        StringAssert.StartsWith(encoding.StandardError, "binary.gesd: error cli.invalidEncoding:");
        StringAssert.EndsWith(encoding.StandardError, Lines("text.gesd(2,7): error document.unquotedText: Text values must be quoted."));
    }

    /// <summary>
    /// Verifies the limits of check: store files, the files they import and state documents have those of a host's stores, every
    /// other document has those of the application's Parse, and the message names the limit that applied.
    /// </summary>
    [TestMethod]
    public void CheckReadsStoresAndTheirStatesWithTheLimitsOfAHost()
    {
        var filler = new string(' ', 1_048_576);
        const string ordinary = "(1,1): error document.limitExceeded: The document exceeds MaxLiteralInputScalars (1048576).";
        Write("items.gess", "schema :Item as { n: :Number, tags: :List(:Number) max 100000 optional }\nhandle @Item of :Item with id :Text max 8\nschema :Note as { n: :Number }\n");
        Write("state.gesd", ":Schema(:Item)\nn: 1" + filler);
        Write("note.gesd", ":Schema(:Note)\nn: 1" + filler);
        Write("file.gesd", ":Schema('items.gess')\nn: 1" + filler);
        Write("plain.gesd", "n: 1" + filler);
        Write("store.gesd", ":Store(@Item)\nimport 'part.gesd'\na: [n: 1]\nb: import 'state.gesd'" + filler);
        Write("part.gesd", ":Store(@Item)\nc: [n: 1, tags: [" + string.Join(", ", Enumerable.Range(0, 70_000)) + "]]" + filler);

        // With its store or without it, a document of the state of a handle type is a state document.
        var stores = Run("document", "check", "store.gesd", "state.gesd", "--schema", "items.gess");
        Assert.AreEqual((0, Lines("Checked store @Item: 3 entries.", "Checked state.gesd.")), (stores.ExitCode, stores.StandardOutput), stores.StandardError);
        var alone = Run("document", "check", "state.gesd", "--schema", "items.gess");
        Assert.AreEqual((0, Lines("Checked state.gesd.")), (alone.ExitCode, alone.StandardOutput), alone.StandardError);

        var others = Run("document", "check", "note.gesd", "plain.gesd", "file.gesd", "store.gesd", "--schema", "items.gess");
        Assert.AreEqual((1, Lines("note.gesd" + ordinary, "plain.gesd" + ordinary, "file.gesd" + ordinary)), (others.ExitCode, others.StandardError));
        // Without --schema nothing tells that the document is a state.
        var unknown = Run("document", "check", "state.gesd");
        Assert.AreEqual((1, Lines("state.gesd" + ordinary)), (unknown.ExitCode, unknown.StandardError));

        var beyond = new string(' ', 16_777_216);
        Write("state.gesd", ":Schema(:Item)\nn: 1" + beyond);
        Write("part.gesd", ":Store(@Item)\na: [n: 1]" + beyond);
        var refused = Run("document", "check", "state.gesd", "part.gesd", "--schema", "items.gess");
        Assert.AreEqual((1, Lines("part.gesd(1,1): error document.limitExceeded: GES document exceeds MaxLiteralInputScalars (16777216) at line 1, column 1.")), (refused.ExitCode, refused.StandardError));
        var state = Run("document", "check", "state.gesd", "--schema", "items.gess");
        Assert.AreEqual((1, Lines("state.gesd(1,1): error document.limitExceeded: The document exceeds MaxLiteralInputScalars (16777216).")), (state.ExitCode, state.StandardError));
    }

    /// <summary>Verifies that the internal stores of a Program and documents of their states have the limits of a host's stores.</summary>
    [TestMethod]
    public void CheckReadsInternalStoresWithTheLimitsOfAHost()
    {
        var filler = new string(' ', 1_048_576);
        Write("tides.ges", "module main\nrecord :Tide as { level: :Number default 1 }\nhandle @Tide of :Tide with id :Number integer between 0 and 10\n");
        Write("tides.gesd", ":Store(@Tide)\n4: [level: 2]" + filler);
        Write("tide.gesd", ":Schema(:Tide)\nlevel: 3" + filler);
        var result = Run("document", "check", "tides.gesd", "tide.gesd", "--program", "tides.ges");
        Assert.AreEqual((0, Lines("Checked store @Tide: 1 entry.", "Checked tide.gesd.")), (result.ExitCode, result.StandardOutput), result.StandardError);
    }

    /// <summary>Verifies that format and :show take every document up to the limits of a host's stores.</summary>
    [TestMethod]
    public void FormatAndShowTakeLongDocuments()
    {
        var filler = new string(' ', 1_048_576);
        Write("items.gess", "schema :Note as { n: :Number }\n");
        Write("note.gesd", ":Schema(:Note)\nn: 1" + filler);
        Write("list.gesd", "list: [" + string.Join(", ", Enumerable.Repeat("1", 70_000)) + "]\n");
        Write("store.gesd", ":Store(@Item)\na: [n: 1]" + filler + "\n");
        var plain = Run("document", "format", "note.gesd");
        Assert.AreEqual((0, ":Schema(:Note)\nn: 1\n"), (plain.ExitCode, plain.StandardOutput), plain.StandardError);
        var typed = Run("document", "format", "note.gesd", "--schema", "items.gess");
        Assert.AreEqual((0, ":Schema(:Note)\nn: 1\n"), (typed.ExitCode, typed.StandardOutput), typed.StandardError);
        Assert.AreEqual(0, Run("document", "format", "list.gesd", "-o", "out.gesd").ExitCode);

        var shown = ToolProcess.ExecuteWithInput(_directory, ":show note.gesd\n:show list.gesd\n:show store.gesd\n:quit\n", ["run", "--interactive", "--quiet", "--color"]);
        Assert.AreEqual(0, shown.ExitCode);
        Assert.IsFalse(shown.StandardError.Contains("error", StringComparison.Ordinal), "No limit and no false error of a store file.");

        Write("note.gesd", ":Schema(:Note)\nn: 1" + new string(' ', 16_777_216));
        const string error = "note.gesd(1,1): error document.limitExceeded: The document exceeds MaxLiteralInputScalars (16777216).";
        foreach (var arguments in new[] { new[] { "document", "format", "note.gesd" }, ["document", "format", "note.gesd", "--schema", "items.gess"] })
        {
            var refused = Run(arguments);
            Assert.AreEqual((1, Lines(error)), (refused.ExitCode, refused.StandardError));
        }
    }

    /// <summary>Verifies that format prints the document's recommended layout, which reads back to an equal document.</summary>
    [TestMethod]
    public void FormatPrintsAndWritesTheRecommendedLayout()
    {
        Write("valid.gesd", Valid);
        const string expected = ":Schema(:DriveUnit)\nid: \"drive\"\nmass: 550kg\nready: true\nmount: :Vector(x: 0m, y: -0.8m, z: 0m)\n";
        var printed = Run("document", "format", "valid.gesd");
        Assert.AreEqual(0, printed.ExitCode, printed.StandardError);
        Assert.AreEqual(expected, printed.StandardOutput);
        Assert.AreEqual(GesDocument.Parse(Valid), GesDocument.Parse(printed.StandardOutput));

        var written = Run("document", "format", "valid.gesd", "-o", "out/formatted.gesd");
        Assert.AreEqual(0, written.ExitCode, written.StandardError);
        Assert.AreEqual(expected, File.ReadAllText(Path.Combine(_directory, "out", "formatted.gesd")));
    }

    /// <summary>Verifies that format keeps the entry order of the text in nested Maps and Records.</summary>
    [TestMethod]
    public void FormatKeepsTheEntryOrderOfTheText()
    {
        Write("order.gesd", "zeta: 1\nalpha: [c: 1, b: [y: 2, x: 1]]\nrecord: :Record(\"Unit\", [z: 1, a: 2])\n");
        var printed = Run("document", "format", "order.gesd");
        Assert.AreEqual(0, printed.ExitCode, printed.StandardError);
        Assert.AreEqual("zeta: 1\nalpha: [c: 1, b: [y: 2, x: 1]]\nrecord: :Record(\"Unit\", [z: 1, a: 2])\n", printed.StandardOutput);
    }

    /// <summary>Verifies that an invalid document keeps an existing output file.</summary>
    [TestMethod]
    public void FormatOfAnInvalidDocumentKeepsTheOutput()
    {
        Write("bad.gesd", "a: [1, 2\n");
        Write("previous.gesd", "previous");
        var result = Run("document", "format", "bad.gesd", "-o", "previous.gesd");
        Assert.AreEqual(1, result.ExitCode);
        Assert.AreEqual(Lines("bad.gesd(1,4): error document.unclosedBracket: This bracket is never closed."), result.StandardError);
        Assert.AreEqual("previous", File.ReadAllText(Path.Combine(_directory, "previous.gesd")));
    }

    /// <summary>Verifies usage errors.</summary>
    [TestMethod]
    [DataRow("document")]
    [DataRow("document", "lint", "a.gesd")]
    [DataRow("document", "check")]
    [DataRow("document", "format", "a.gesd", "b.gesd")]
    [DataRow("document", "format", "a.gesd", "-o", "a.gesd")]
    [DataRow("document", "check", "--color", "a.gesd")]
    [DataRow("document", "check", "")]
    [DataRow("document", "format", "", "-o", "out.gesd")]
    [DataRow("document", "check", "a.gesd", "--schema")]
    [DataRow("document", "check", "a.gesd", "--schema", "-q")]
    [DataRow("document", "check", "--store", "@Unit", "a.gesd")]
    [DataRow("document", "check", "--schema", "a.gess", "--store", "Unit", "a.gesd")]
    [DataRow("document", "check", "--schema", "a.gess", "a.gesd", "--store")]
    [DataRow("document", "check", "--schema", "a.gess", "--store", "@Unit")]
    [DataRow("document", "check", "--schema", "a.gess", "--store", "@Unit", "a.gesd")]
    [DataRow("document", "check", "--schema", "a.gess", "--store", "@Unit", "--store", "@Unit", "s.gesd")]
    [DataRow("document", "check", "--schema", "a.gess", "s.gesd", "s.gesd")]
    [DataRow("document", "check", "s.gesd")]
    [DataRow("document", "format", "a.gesd", "--store", "@Unit")]
    [DataRow("document", "format", "a.gesd", "--blocks")]
    [DataRow("document", "check", "a.gesd", "--schema", "a.gess", "--blocks")]
    [DataRow("document", "check", "a.gesd", "--param", "x=1")]
    [DataRow("document", "check", "a.gesd", "--schema", "a.gess", "--param")]
    [DataRow("document", "check", "a.gesd", "--schema", "a.gess", "--param", "x")]
    [DataRow("document", "check", "a.gesd", "--schema", "a.gess", "--param", "=1")]
    [DataRow("document", "format", "a.gesd", "--schema", "a.gess", "--param", "x=1")]
    public void UsageErrorsExitWithTwo(params string[] arguments)
    {
        Write("a.gesd", Valid);
        Write("b.gesd", Valid);
        Write("a.gess", "schema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n");
        Write("s.gesd", ":Store(@Unit)\nscout: [name: 'Scout']\n");
        var result = Run(arguments);
        Assert.AreEqual(2, result.ExitCode, result.StandardError + result.StandardOutput);
        if (arguments.Length > 1) StringAssert.Contains(result.StandardError, "cli.usage");
    }

    /// <summary>Verifies that data deeper than a recursive List's depth inside a union is reported at the List where the depth
    /// runs out, with the depth in the message.</summary>
    [TestMethod]
    public void CheckReportsDataTooDeepWhereTheDepthRunsOut()
    {
        Write("deep.gess", "schema :Loadout as { root: :Bind }\nschema :Bind as {\n  name: :Text max 8\n  units: :List(id: :Text max 8 | bind: :Bind) max 4 depth 3\n}\n");
        Write("deep.gesd", ":Schema(:Loadout)\nroot: [name: 'a', units: [[name: 'b', units: [[name: 'c', units: ['z']]]]]]\n");
        var check = Run("document", "check", "deep.gesd", "--schema", "deep.gess");
        Assert.AreEqual(1, check.ExitCode);
        StringAssert.Contains(check.StandardError, "deep.gesd(2,66): error document.tooDeep: ");
        StringAssert.Contains(check.StandardError, ": deeper than depth 3.");
    }

    /// <summary>
    /// Verifies that check with <c>--schema</c> checks each document against the schema its header names: a pinned
    /// reference in an unpinned handle field breaks it, which reading alone accepts.
    /// </summary>
    [TestMethod]
    public void CheckWithSchemasChecksEachDocumentAgainstItsHeader()
    {
        Write("state.gess", "schema :Composition as { name: :Text max 32 }\nhandle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)\n");
        Write("army.gess", "schema :Army as { parts: :List(@Unit) max 4 }\n");
        Write("pinned.gesd", ":Schema(:Army)\nparts: [@Unit:x~#live]\n");
        Write("army.gesd", ":Schema(:Army)\nparts: [@Unit:x, @Unit:y]\n");
        Write("plain.gesd", "parts: [@Unit:x~#live]\n");
        Directory.CreateDirectory(Path.Combine(_directory, "sub"));
        Write(Path.Combine("sub", "file.gesd"), ":Schema('../army.gess')\nparts: [@Unit:x]\n");
        Write(Path.Combine("sub", "pinned.gesd"), ":Schema('../army.gess')\nparts: [@Unit:x~#live]\n");
        Write("other.gesd", ":Schema('other.gess')\nparts: [@Unit:x]\n");
        Write("unknown.gesd", ":Schema(:Navy)\nparts: [@Unit:x]\n");

        // Without --schema only reading is checked.
        var read = Run("document", "check", "pinned.gesd", "other.gesd", "unknown.gesd");
        Assert.AreEqual(0, read.ExitCode, read.StandardError);
        Assert.AreEqual(Lines("Checked 3 documents."), read.StandardOutput);

        var valid = Run("document", "check", "army.gesd", "plain.gesd", Path.Combine("sub", "file.gesd"), "--schema", "state.gess", "--schema", "army.gess");
        Assert.AreEqual(0, valid.ExitCode, valid.StandardError);
        Assert.AreEqual(Lines("Checked 3 documents."), valid.StandardOutput);

        var invalid = Run("document", "check", "pinned.gesd", Path.Combine("sub", "pinned.gesd"), "other.gesd", "unknown.gesd", "army.gesd", "--schema", "*.gess");
        Assert.AreEqual(1, invalid.ExitCode);
        Assert.AreEqual(string.Empty, invalid.StandardOutput);
        Assert.AreEqual(Lines(
            "pinned.gesd(2,9): error document.unexpectedVersion: The document breaks its schema (document.unexpectedVersion) at line 2, column 9.",
            $"{Path.Combine("sub", "pinned.gesd")}(2,9): error document.unexpectedVersion: The document breaks its schema (document.unexpectedVersion) at line 2, column 9.",
            "other.gesd: error schema.unknownName: The schema file 'other.gess' is none of the files given with --schema.",
            "unknown.gesd: error schema.unknownName: ':Navy' is not declared."), invalid.StandardError);

        // A schema error stops before any document, as for compile.
        Write("broken.gess", "schema :Broken { }\n");
        var broken = Run("document", "check", "army.gesd", "--schema", "broken.gess");
        Assert.AreEqual(1, broken.ExitCode);
        StringAssert.StartsWith(broken.StandardError, "broken.gess(1,16): error schema.syntax:");
        Assert.AreEqual(string.Empty, broken.StandardOutput);
    }

    /// <summary>
    /// Verifies that check with <c>--schema</c> reads the bare names of a document with a schema header, which plain reading
    /// rejects, and reports a name the schema does not declare and a reading error at their positions.
    /// </summary>
    [TestMethod]
    public void CheckWithSchemasReadsBareNames()
    {
        Write("view.gess", "schema :State as { level: :Percentage }\nhandle @Generator of :State with id :Number integer between 0 and 7\n"
            + "message SetLevel(level: :Percentage)\nmessages Actions as (SetLevel)\n"
            + "schema :View as { source: :Type handle, actions: :HandlerSet, path: :Text max 32 path in source }\n");
        Write("view.gesd", ":Schema(:View)\nsource: @Generator\nactions: Actions\npath: level\n");
        Write("unknown.gesd", ":Schema(:View)\nsource: @Generator\nactions: Actions\npath: mode\n");
        Write("broken.gesd", ":Schema(:View)\nsource: @Generator\nactions: [\n");
        Write("plain.gesd", "path: level\n");
        var valid = Run("document", "check", "view.gesd", "--schema", "view.gess");
        Assert.AreEqual(0, valid.ExitCode, valid.StandardError);
        Assert.AreEqual(Lines("Checked view.gesd."), valid.StandardOutput);

        var invalid = Run("document", "check", "unknown.gesd", "broken.gesd", "plain.gesd", "--schema", "view.gess");
        Assert.AreEqual(1, invalid.ExitCode);
        var lines = invalid.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.HasCount(3, lines, invalid.StandardError);
        StringAssert.StartsWith(lines[0], "unknown.gesd(4,7): error document.unknownName: ");
        Assert.AreEqual("broken.gesd(3,10): error document.unclosedBracket: This bracket is never closed.", lines[1]);
        StringAssert.StartsWith(lines[2], "plain.gesd(1,7): error document.unquotedText: ");
    }

    /// <summary>
    /// Verifies that format with <c>--schema</c> formats a document with a schema header as its check reads it, writing bare
    /// names bare again, and reports the check's first error; without <c>--schema</c> a bare name stays a reading error.
    /// </summary>
    [TestMethod]
    public void FormatWithSchemasWritesBareNames()
    {
        Write("view.gess", "schema :State as { level: :Percentage }\nhandle @Generator of :State with id :Number integer between 0 and 7\n"
            + "message SetLevel(level: :Percentage)\nmessages Actions as (SetLevel)\n"
            + "schema :Node as { path: :Text max 32 path in source, send: :Handler in actions optional }\n"
            + "schema :View as { source: :Type handle, actions: :HandlerSet, body: :Node }\n");
        Write("view.gesd", ":Schema(:View)\nsource: @Generator  // the generator\nactions: Actions\nbody: [path: level, send: SetLevel(level)]\n");
        Write("unknown.gesd", ":Schema(:View)\nsource: @Generator\nactions: Actions\nbody: [path: mode]\n");
        var formatted = Run("document", "format", "view.gesd", "--schema", "view.gess");
        Assert.AreEqual(0, formatted.ExitCode, formatted.StandardError);
        Assert.AreEqual(":Schema(:View)\nsource: @Generator\nactions: Actions\nbody: [path: level, send: SetLevel(level)]\n", formatted.StandardOutput);

        Write("out.gesd", "");
        var written = Run("document", "format", "view.gesd", "--schema", "view.gess", "-o", "out.gesd");
        Assert.AreEqual(0, written.ExitCode, written.StandardError);
        var check = Run("document", "check", "out.gesd", "--schema", "view.gess");
        Assert.AreEqual(0, check.ExitCode, check.StandardError);

        var unknown = Run("document", "format", "unknown.gesd", "--schema", "view.gess");
        Assert.AreEqual(1, unknown.ExitCode);
        StringAssert.StartsWith(unknown.StandardError, "unknown.gesd(4,14): error document.unknownName: ");

        var plain = Run("document", "format", "view.gesd");
        Assert.AreEqual(1, plain.ExitCode);
        StringAssert.StartsWith(plain.StandardError, "view.gesd(2,9): error document.");
    }

    /// <summary>
    /// Verifies that format with <c>--schema</c> and <c>--blocks</c> writes the records of a schema with a block form as
    /// blocks, which format without <c>--blocks</c> writes back as the records the document wrote as Maps.
    /// </summary>
    [TestMethod]
    public void FormatWithBlocksWritesBlocks()
    {
        Write("view.gess", "tags :Kind as (#column, #row, #text, #spacer)\n"
            + "schema :Node as {\n  kind: :Kind block word\n  path: :Text max 32 optional block value\n  gap: :Number integer between 0 and 8 optional\n"
            + "  children: :List(:Node) max 8 depth 4 optional block body\n}\nschema :View as { body: :Node }\n");
        Write("records.gesd", ":Schema(:View)\nbody: [kind: #column, gap: 2, children: [[kind: #row, path: 'rows', children: [[kind: #text, path: 'label'], [kind: #spacer]]], [kind: #row, children: []]]]\n");
        const string blocks = ":Schema(:View)\nbody: column gap: 2 {\n  row \"rows\" {\n    text \"label\"\n    spacer\n  }\n  row {}\n}\n";
        var formatted = Run("document", "format", "records.gesd", "--schema", "view.gess", "--blocks");
        Assert.AreEqual(0, formatted.ExitCode, formatted.StandardError);
        Assert.AreEqual(blocks, formatted.StandardOutput);

        Write("blocks.gesd", blocks);
        var back = Run("document", "format", "blocks.gesd", "--schema", "view.gess");
        Assert.AreEqual(0, back.ExitCode, back.StandardError);
        Assert.AreEqual(":Schema(:View)\nbody: [\n  kind: #column\n  gap: 2\n  children: [\n    [kind: #row, path: \"rows\", children: [[kind: #text, path: \"label\"], [kind: #spacer]]]\n"
            + "    [kind: #row, children: []]\n  ]\n]\n", back.StandardOutput);
    }

    /// <summary>
    /// Verifies that check reads the given store files as the roots of one read, of every type of their headers or
    /// of the types of <c>--store</c>, reports every error with its file and position and counts the entries of each
    /// valid store.
    /// </summary>
    [TestMethod]
    public void CheckReadsStoreFilesAsOneRead()
    {
        Write("units.gess", "schema :Hull as { armor: :Number integer between 0 and 100 }\n"
            + "handle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)\n"
            + "schema :Composition as { name: :Text max 64, hull: @Hull~, escort: @Unit optional }\n"
            + "handle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)\n");
        Directory.CreateDirectory(Path.Combine(_directory, "content", "drones"));
        Write(Path.Combine("content", "hulls.gesd"), ":Store(@Hull)\nlight: [armor: 20]\nheavy: [armor: 80]\n");
        Write(Path.Combine("content", "units.gesd"), ":Store(@Unit)\nimport 'drones/all.gesd'\nscout: [name: 'Scout', hull: @Hull:light~]\n");
        Write(Path.Combine("content", "drones", "all.gesd"), ":Store(@Unit)\nmodule drone {\n  gnabblo: [name: 'Gnabblo', hull: @Hull:heavy~, escort: @scout]\n}\n");
        Write("plain.gesd", "a: 1\n");
        string[] stores = [Path.Combine("content", "hulls.gesd"), Path.Combine("content", "units.gesd")];

        var valid = Run(["document", "check", "--schema", "units.gess", .. stores, "plain.gesd"]);
        Assert.AreEqual(0, valid.ExitCode, valid.StandardError);
        Assert.AreEqual(Lines("Checked store @Hull: 2 entries.", "Checked store @Unit: 2 entries.", "Checked plain.gesd."), valid.StandardOutput);
        Assert.AreEqual(string.Empty, Run(["document", "check", "--schema", "units.gess", "-q", .. stores]).StandardOutput);

        // One file of both types, read whole or for one type; a pin into an unread type needs its store.
        Write("all.gesd", ":Store(@Hull, @Unit)\n@Hull {\n  light: [armor: 20]\n}\n@Unit {\n  import 'content/drones/all.gesd'\n  scout: [name: 'Scout', hull: @Hull:light~]\n}\n");
        Write(Path.Combine("content", "drones", "all.gesd"), ":Store(@Unit)\nmodule drone {\n  gnabblo: [name: 'Gnabblo', hull: @Hull:light~, escort: @scout]\n}\n");
        var both = Run("document", "check", "--schema", "units.gess", "all.gesd");
        Assert.AreEqual(0, both.ExitCode, both.StandardError);
        Assert.AreEqual(Lines("Checked store @Hull: 1 entry.", "Checked store @Unit: 2 entries."), both.StandardOutput);
        var hulls = Run("document", "check", "--schema", "units.gess", "all.gesd", "--store", "@Hull");
        Assert.AreEqual(0, hulls.ExitCode, hulls.StandardError);
        Assert.AreEqual(Lines("Checked store @Hull: 1 entry."), hulls.StandardOutput);
        var units = Run("document", "check", "--schema", "units.gess", "all.gesd", "--store", "@Unit");
        Assert.AreEqual(1, units.ExitCode);
        StringAssert.Contains(units.StandardError, "error store.invalidPin:");

        Write(Path.Combine("content", "drones", "all.gesd"), ":Store(@Unit)\nmodule drone {\n  gnabblo: [name: 'Gnabblo', hull: @Hull:hevy~, escort: @scout]\n}\n");
        var invalid = Run(["document", "check", "--schema", "units.gess", .. stores]);
        Assert.AreEqual(1, invalid.ExitCode);
        Assert.AreEqual(string.Empty, invalid.StandardOutput);
        Assert.AreEqual(Lines(
            $"{Path.Combine("content", "drones", "all.gesd")}(3,36): error store.unknownReference: @Hull:hevy names no entry. Did you mean @Hull:heavy?"),
            invalid.StandardError);

        var missing = Run("document", "check", "--schema", "units.gess", Path.Combine("content", "hulls.gesd"), "--store", "@Unit");
        Assert.AreEqual(1, missing.ExitCode);
        StringAssert.Contains(missing.StandardError, $"{Path.Combine("content", "hulls.gesd")}(1,1): error store.importType:");

        Write("ships.gesd", ":Store(@Ship)\n");
        var unknown = Run("document", "check", "--schema", "units.gess", "ships.gesd");
        Assert.AreEqual(1, unknown.ExitCode);
        Assert.AreEqual(Lines("ships.gesd: error schema.unknownName: The schemas of --schema declare no handle type @Ship."), unknown.StandardError);
    }

    /// <summary>Verifies that a document of the state of a store's type is read after the stores, its references naming their
    /// entries, and that one of another type or without stores keeps the plain schema check.</summary>
    [TestMethod]
    public void CheckReadsStateDocumentsAgainstTheStores()
    {
        Write("units.gess", "schema :Composition as { name: :Text max 64, parts: :List(composition: @Unit | part: :Part) max 8 optional }\n"
            + "schema :Part as { use: @Unit, mount: :Tag max 16 optional }\n"
            + "handle @Unit of :Composition with id :Text max 32 versioned by hash(#ges)\n");
        Write("units.gesd", ":Store(@Unit)\nmodule chassis.rover {\n  basic: [name: 'Rover']\n}\nmodule drive.wheeled { basic: [name: 'Wheels'] }\n");
        Write("bot.gesd", ":Schema(:Composition)\nname: 'Rusher'\nparts: [[use: @chassis.rover.basic, mount: #front], @drive.wheeled.basic]\n");
        Write("bad.gesd", ":Schema(:Composition)\nname: 'Bad'\nparts: [[use: @chassis.rover.basik]]\n");

        var valid = Run("document", "check", "bot.gesd", "units.gesd", "--schema", "units.gess");
        Assert.AreEqual(0, valid.ExitCode, valid.StandardError);
        Assert.AreEqual(Lines("Checked store @Unit: 2 entries.", "Checked bot.gesd."), valid.StandardOutput);
        var invalid = Run("document", "check", "bot.gesd", "bad.gesd", "units.gesd", "--schema", "units.gess", "-q");
        Assert.AreEqual(1, invalid.ExitCode);
        Assert.AreEqual(Lines("bad.gesd(3,15): error store.unknownReference: @chassis.rover.basik names no entry. Did you mean @chassis.rover.basic?"), invalid.StandardError);
        var alone = Run("document", "check", "bot.gesd", "--schema", "units.gess");
        Assert.AreEqual(1, alone.ExitCode);
        Assert.AreEqual(Lines("bot.gesd(3,15): error document.invalidHandle: This is not a handle, or a handle key has a version.",
            "bot.gesd(3,53): error document.invalidHandle: This is not a handle, or a handle key has a version."), alone.StandardError);
        Write("units.gesd", ":Store(@Unit)\nscout: [name: 3]\n");
        var broken = Run("document", "check", "bad.gesd", "units.gesd", "--schema", "units.gess");
        Assert.AreEqual(1, broken.ExitCode);
        StringAssert.StartsWith(broken.StandardError, "units.gesd(2,15): error document.");
        Assert.DoesNotContain("\n", broken.StandardError.TrimEnd(), broken.StandardError);
    }

    /// <summary>Verifies that --param binds the parameters of the schemas of --schema, declared with the kind and unit of their
    /// literal, and that the bounds of the check use them.</summary>
    [TestMethod]
    public void CheckBindsParameters()
    {
        Write("world.gess", "parameter worldWidth: :Quantity(m)\nschema :Place as { x: :Quantity(m) between 0m and worldWidth }\n");
        Write("place.gesd", ":Schema(:Place)\nx: 300m\n");
        Assert.AreEqual(0, Run("document", "check", "place.gesd", "--schema", "world.gess").ExitCode);
        var wide = Run("document", "check", "place.gesd", "--schema", "world.gess", "--param", "worldWidth=500m");
        Assert.AreEqual(0, wide.ExitCode, wide.StandardError);
        var narrow = Run("document", "check", "place.gesd", "--schema", "world.gess", "--param", "worldWidth=200m");
        Assert.AreEqual(1, narrow.ExitCode);
        StringAssert.StartsWith(narrow.StandardError, "place.gesd(2,4): error document.");
        var unknown = Run("document", "check", "place.gesd", "--schema", "world.gess", "--param", "height=2m");
        Assert.AreEqual(2, unknown.ExitCode);
        Assert.AreEqual(Lines("error build.unknownParameter: No source of --schema declares the parameter 'height'."), unknown.StandardError);
        var kind = Run("document", "check", "place.gesd", "--schema", "world.gess", "--param", "worldWidth=5");
        Assert.AreEqual(2, kind.ExitCode);
        Assert.AreEqual(Lines("error build.parameterType: 'worldWidth' is declared :Quantity(m) in world.gess; this is a Number."), kind.StandardError);
    }

    /// <summary>Verifies that check reads the internal stores of the Programs of --program against their record constructors.</summary>
    [TestMethod]
    public void CheckReadsInternalStoresAgainstTheirPrograms()
    {
        Write("tides.ges", "module main\nrecord :Wave as { origin: :Number default 0, speed: :Number clamped between 0 and 9 default 0 }\n"
            + "handle @Wave of :Wave with id :Number integer between 0 and 100\nrecord :Tide as { level: :Number default 1 }\n"
            + "handle @Tide of :Tide with id :Number integer between 0 and 10\n");
        Write("tides.gesd", ":Store(@Wave, @Tide)\n@Wave {\n  1: [speed: 7]\n  2: [origin: 3]\n}\n@Tide {\n  4: [level: 2]\n}\n");
        Write("far.gesd", ":Store(@Wave)\n200: [speed: 1]\n");
        Write("field.gesd", ":Store(@Wave)\n3: [foo: 1]\n");

        var valid = Run("document", "check", "tides.gesd", "--program", "tides.ges");
        Assert.AreEqual(0, valid.ExitCode, valid.StandardError);
        Assert.AreEqual(Lines("Checked store @Wave: 2 entries.", "Checked store @Tide: 1 entry."), valid.StandardOutput);
        var tides = Run("document", "check", "tides.gesd", "--program", "tides.ges", "--store", "@Tide");
        Assert.AreEqual(0, tides.ExitCode, tides.StandardError);
        Assert.AreEqual(Lines("Checked store @Tide: 1 entry."), tides.StandardOutput);

        var far = Run("document", "check", "far.gesd", "--program", "tides.ges");
        Assert.AreEqual(1, far.ExitCode);
        Assert.AreEqual(Lines("far.gesd(2,1): error store.invalidId: The id 200 lies outside 0...100."), far.StandardError);
        var field = Run("document", "check", "field.gesd", "--program", "tides.ges");
        Assert.AreEqual(1, field.ExitCode);
        Assert.AreEqual(Lines("field.gesd(2,5): error document.unknownField: The state :Wave of @Wave has no written field foo."), field.StandardError);

        var binary = Run("compile", "tides.ges", "-o", "tides.gesb", "-q");
        Assert.AreEqual(0, binary.ExitCode, binary.StandardError);
        Assert.AreEqual(0, Run("document", "check", "tides.gesd", "--program", "tides.gesb", "-q").ExitCode);

        Write("ships.gesd", ":Store(@Ship)\n");
        var unknown = Run("document", "check", "ships.gesd", "--program", "tides.ges");
        Assert.AreEqual(1, unknown.ExitCode);
        Assert.AreEqual(Lines("ships.gesd: error schema.unknownName: Neither --schema nor --program declares a handle type @Ship."), unknown.StandardError);
        Assert.AreEqual(2, Run("document", "check", "tides.gesd").ExitCode);
        Write("plain.gesd", "a: 1\n");
        Assert.AreEqual(2, Run("document", "check", "plain.gesd", "--program", "tides.ges").ExitCode);
    }

    /// <summary>Verifies that :show displays a file and marks its errors without loading it.</summary>
    [TestMethod]
    public void ShowMarksErrorsBelowTheText()
    {
        Write("bad.gesd", "a: 1\nname: Basic Track\n");
        Write("form.gesd", "range: :Range(1)\n");
        Write("source.ges", "on Start {\n");
        Write("wide.gesd", "t: ['\u65E5\u672C', '\uD83D\uDC68\u200D\uD83D\uDC69\u200D\uD83D\uDC67',\tBasic]\n");
        var result = ToolProcess.ExecuteWithInput(_directory, ":show bad.gesd\n:show form.gesd\n:show source.ges\n:quit\n", ["run", "--interactive", "--quiet"]);
        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        Assert.AreEqual(Lines(
            "", "// File: \"bad.gesd\"", "a: 1", "name: Basic Track",
            "bad.gesd(2,7): error document.unquotedText: Text values must be quoted.", "  name: Basic Track", "        ^^^^^", "",
            "", "// File: \"form.gesd\"", "range: :Range(1)",
            "form.gesd(1,8): error document.invalidLiteral: This is not a valid literal.", "  range: :Range(1)", "         ^^^^^^", "",
            "", "// File: \"source.ges\"", "on Start {"), result.StandardError[..result.StandardError.IndexOf("source.ges(", StringComparison.Ordinal)]);
        StringAssert.Contains(result.StandardError, "source.ges(2,1): error parse.syntax:");
        Assert.AreEqual(string.Empty, result.StandardOutput);

        // With --color each error line is red once.
        var colored = ToolProcess.ExecuteWithInput(_directory, ":show form.gesd\n:quit\n", ["run", "--interactive", "--quiet", "--color"]);
        StringAssert.Contains(colored.StandardError, Lines("\u001b[31mform.gesd(1,8): error document.invalidLiteral: This is not a valid literal.\u001b[0m", "  range: :Range(1)"));

        // Tabs and wide characters before the range move the caret by their display width.
        var wide = ToolProcess.ExecuteWithInput(_directory, ":show wide.gesd\n:quit\n", ["run", "--interactive", "--quiet"]);
        StringAssert.Contains(wide.StandardError, Lines(
            "wide.gesd(1,20): error document.unquotedText: Text values must be quoted.", "  t: ['\u65E5\u672C', '\uD83D\uDC68\u200D\uD83D\uDC69\u200D\uD83D\uDC67',   Basic]", "                      ^^^^^"));
    }

    private void Write(string file, string text) => File.WriteAllText(Path.Combine(_directory, file), text, new UTF8Encoding(false, true));

    private DotNetProcessResult Run(params string[] arguments) => ToolProcess.Execute(_directory, arguments);

    private static string Lines(params string[] values) => string.Join(Environment.NewLine, values) + Environment.NewLine;
}
