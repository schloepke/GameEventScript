// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Tests;

// What only the API of schema validation shows: Validate gives what Parse throws, and the exception describes the first finding. The findings
// themselves belong to the corpus (conformance/suites/api/schema-all-errors.md). Mirrors the Swift tests (SchemaValidationTests).
[TestClass]
public sealed class GesSchemaValidationTests
{
    [TestMethod]
    public void SoundSourcesGiveTheirSet()
    {
        var validation = GesSchemaSet.Validate(new GesSchemaSource("a.gess", "schema :A as { x: :Boolean }"));
        Assert.IsFalse(validation.HasErrors);
        Assert.IsEmpty(validation.Diagnostics);
        Assert.AreEqual("A", validation.Schemas!.Schemas[0].Name);

        var further = GesSchemaSet.Validate(validation.Schemas, new GesSchemaSource("b.gess", "schema :B as { a: :A }"));
        Assert.HasCount(2, further.Schemas!.Schemas);
        Assert.AreEqual("B", GesSchemaSet.Validate(new GesSchemaSource("b.gess", "schema :B as { x: :Boolean }")).Schemas!.Schemas[0].Name);
    }

    [TestMethod]
    public void TheExceptionListsEveryErrorAndDescribesTheFirst()
    {
        GesSchemaSource[] sources = [new("b.gess", "schema :B as {\n  x\n  y: 3\n}"), new("a.gess", "messages S as (1)")];
        var validation = GesSchemaSet.Validate(sources);
        Assert.IsTrue(validation.HasErrors);
        Assert.IsNull(validation.Schemas);
        CollectionAssert.AreEqual(new[] { "b.gess 2:4-2:4", "b.gess 3:6-3:7", "a.gess 1:16-1:17" }, validation.Diagnostics.Select(Place).ToArray());
        foreach (var diagnostic in validation.Diagnostics)
        {
            Assert.AreEqual(GesDiagnosticPhase.Schema, diagnostic.Phase);
            Assert.AreEqual(GesDiagnosticSeverity.Error, diagnostic.Severity);
            Assert.AreEqual("schema.syntax", diagnostic.Code);
        }

        var exception = Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaSet.Parse(sources));
        CollectionAssert.AreEqual(validation.Diagnostics.ToArray(), exception.Diagnostics.ToArray());
        Assert.AreEqual(("schema.syntax", "b.gess", 2, 4, "Expected ':'."), (exception.Code, exception.SourceName, exception.Line, exception.Column, exception.Message));
    }

    [TestMethod]
    public void ARuleErrorStandsAloneWithItsOtherPlace()
    {
        var validation = GesSchemaSet.Validate(GesSchemaSet.Parse("shared constant $a be 1"), new GesSchemaSource("b.gess", "constant $a be 2"));
        var diagnostic = validation.Diagnostics.Single();
        Assert.AreEqual("schema.duplicateName", diagnostic.Code);
        Assert.AreEqual("b.gess 1:1-1:12", Place(diagnostic));
        Assert.AreEqual(1, diagnostic.Other!.Line);
        Assert.AreEqual("", diagnostic.Other.ModuleName);
    }

    [TestMethod]
    public void AnErrorOfABindingIsItsOneDiagnostic()
    {
        var schemas = GesSchemaSet.Parse("parameter most: :Number\nwire schema :A as { x: :Number integer between 0 and most }");
        var exception = Assert.ThrowsExactly<GesSchemaException>(() => schemas.Schemas[0].Bind());
        Assert.AreEqual(exception.Code, exception.Diagnostics.Single().Code);
        Assert.AreEqual(exception.Message, exception.Diagnostics.Single().Message);
        Assert.AreEqual(exception.Line > 0, exception.Diagnostics.Single().SourceLocation is not null);
    }

    // The check of sets of imports is a call of its own on a set that loads: with the sources of a base set, in the order of all sources.
    [TestMethod]
    public void SetsOfImportsAreCheckedOnALoadedSet()
    {
        var validation = GesSchemaSet.Validate(new GesSchemaSource("b.gess", "imports A { :Nothing, inbound Gone }"));
        Assert.IsFalse(validation.HasErrors);
        var further = GesSchemaSet.Extend(validation.Schemas!, new GesSchemaSource("a.gess", "imports B {\n  A\n  @None\n}"));
        var wrong = further.CheckImportSets();
        CollectionAssert.AreEqual(new[] { "b.gess 1:13-1:21", "b.gess 1:31-1:35", "a.gess 3:3-3:8" }, wrong.Select(Place).ToArray());
        Assert.IsTrue(wrong.All(diagnostic => diagnostic is { Code: "validate.unknownImport", Phase: GesDiagnosticPhase.Validate, Severity: GesDiagnosticSeverity.Error }));
        CollectionAssert.AreEqual(wrong.ToArray(), further.CheckImportSets().ToArray());
        Assert.IsEmpty(GesSchemaSet.Parse("schema :A as { b: :Boolean }").CheckImportSets());
    }

    // Every cut and every lost character of a source: reading ends, the findings stand in order, and there is a set exactly without one.
    [TestMethod]
    public void EveryBrokenSourceGivesFindingsInOrder()
    {
        const string text = "module a.b\nschema :A as {\n  a: :Text max 3 // '}'\n  let b be 3\n  with :B without (c)\n}\nwire message M(a: :A, _ b: @H) tags (#x)\nmessages S(a: :T) as (M, N)\n"
            + "projection :P of :A as { a\n  b } where a = \"}\"\nnetwork :N as { server owns @H { as @H, attached @I }\n  party p: :Boolean }\nexternal :E as { constructor (a, b: :Text) }\n"
            + "extension :c.d { function f(a: :Text) -> :Nothing }\nimports I { a.b, inbound (M, N) from c\n  :T }\nhandle @H of :A with id :Text max 3\nconstant $c be 1\nextend schema :A with { q: :Text optional }";
        for (var index = 0; index < text.Length; index++)
            foreach (var broken in new[] { text[..index], text.Remove(index, 1), text.Insert(index, "}"), text.Insert(index, "("), text.Insert(index, "\n"), text.Insert(index, "\"") })
            {
                var validation = GesSchemaSet.Validate(new GesSchemaSource("", broken));
                Assert.AreEqual(validation.Diagnostics.Count == 0, validation.Schemas is not null, broken);
                var last = (Line: 0, Column: 0);
                foreach (var diagnostic in validation.Diagnostics)
                {
                    var place = (diagnostic.SourceLocation!.Line!.Value, diagnostic.SourceLocation.Column!.Value);
                    var end = (diagnostic.SourceLocation.EndLine!.Value, diagnostic.SourceLocation.EndColumn!.Value);
                    Assert.IsTrue(place.CompareTo(last) >= 0 && end.CompareTo(place) >= 0, broken);
                    last = place;
                }
            }
    }

    [TestMethod]
    public void TheExceptionDescribesTheFirstOfSyntaxAndRuleErrors()
    {
        GesSchemaSource[] sources = [new("b.gess", "schema :B as {\n  x: :Missing\n  y: 3\n}"), new("a.gess", "shared constant $a be 1\nschema :B as { z: :Number between 3 and 1 }")];
        var exception = Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaSet.Parse(sources));
        Assert.AreEqual(("schema.unknownName", "b.gess", 2, 6), (exception.Code, exception.SourceName, exception.Line, exception.Column));
        Assert.IsNull(exception.Other);
        CollectionAssert.AreEqual(new[] { "schema.unknownName", "schema.syntax", "schema.duplicateName", "schema.invalidRange" }, exception.Diagnostics.Select(item => item.Code).ToArray());
        Assert.AreEqual("b.gess", exception.Diagnostics[2].Other!.SourceName);
    }

    // Nobody knows what a source over its size limit declares, so no name is missing; what the others get wrong themselves is reported.
    [TestMethod]
    public void ASourceOverItsSizeLimitHidesEveryName()
    {
        var validation = GesSchemaSet.Validate(new GesSchemaSource("a.gess", new string(' ', 1_048_577)),
            new GesSchemaSource("b.gess", "schema :B as {\n  a: :Missing\n  b: @Missing\n  c: :Number between 0 and $missing\n  d: :Number between 3 and 1\n}\nmessages S as (Gone)"));
        CollectionAssert.AreEqual(new[] { "schema.tooLarge", "schema.invalidRange" }, validation.Diagnostics.Select(item => item.Code).ToArray());
    }

    // Whatever stands in a source, Validate returns, and there is a set exactly without a finding.
    [TestMethod]
    public void RandomTextsNeverThrow()
    {
        string[] words = ["schema", ":A", ":B", "as", "{", "}", "(", ")", "[", "]", "with", "x", ":", "y:", ":Number", "between", "0", "and", "$c", "constant", "be", "message", "M", "messages", "@H", "handle", "of", "id", ":Text", "max",
            "8", "projection", "where", "=", "computed by", "+", "default", "network", "owns", "client", "server", "sends", "reliable", "|", ",", "\n", "\n", "optional", "extend", "open", "type", "tags", "#a", "let", "imports", "external", "extension",
            "function", "\"", "//", ":List", "depth", "key", "\0", "\ud800", "é"];
        var random = new Random(20270101);
        for (var round = 0; round < 20_000; round++)
        {
            var text = new StringBuilder();
            for (var count = random.Next(60); count > 0; count--) text.Append(random.Next(20) == 0 ? ((char)random.Next(256)).ToString() : words[random.Next(words.Length)]).Append(random.Next(4) == 0 ? "" : " ");
            var validation = GesSchemaSet.Validate(new GesSchemaSource("", text.ToString()));
            Assert.AreEqual(validation.Diagnostics.Count == 0, validation.Schemas is not null, text.ToString());
        }
    }

    // A megabyte of broken entries is read in one pass. The bound is far above the time it takes, so that only quadratic work fails.
    [TestMethod]
    [Timeout(60_000, CooperativeCancellation = true)]
    [DataRow("schema :A as {\n", "a b: 3\n")]
    [DataRow("schema :A as {\n", "a: (\n")]
    [DataRow("imports A {\n", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa b\n")]
    [DataRow("", "type :A as :Quantity(\n")]
    [DataRow("", "schema :A as {\n")]
    [DataRow("", "x\n")]
    public void AMegabyteOfBrokenLinesIsReadInOnePass(string head, string line)
    {
        var text = new StringBuilder(head);
        while (text.Length + line.Length <= 1_048_576) text.Append(line);
        Assert.IsTrue(GesSchemaSet.Validate(new GesSchemaSource("", text.ToString())).HasErrors);
    }

    // So are declarations that each break a rule, `#` being a number of their own.
    [TestMethod]
    [Timeout(60_000, CooperativeCancellation = true)]
    [DataRow("schema :A# as { a: :B }\n")]
    [DataRow("schema :A as { a: :Number }\n")]
    [DataRow("schema :A# as { a: :Number default b }\n")]
    [DataRow("schema :A# as { a: :Number computed by b }\n")]
    [DataRow("projection :P# of :P as { a }\n")]
    public void AMegabyteOfBrokenRulesIsCheckedInOnePass(string line)
    {
        var text = new StringBuilder();
        for (var number = 0; text.Length + line.Length + 8 <= 1_048_576; number++) text.Append(line.Replace("#", number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.IsGreaterThan(10_000, GesSchemaSet.Validate(new GesSchemaSource("", text.ToString())).Diagnostics.Count);
    }

    private static string Place(GesDiagnostic diagnostic)
        => diagnostic.SourceLocation is { } location ? $"{location.SourceName} {location.Line}:{location.Column}-{location.EndLine}:{location.EndColumn}" : "";
}
