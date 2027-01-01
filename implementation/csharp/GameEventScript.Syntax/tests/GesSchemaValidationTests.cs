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

    private static string Place(GesDiagnostic diagnostic)
        => diagnostic.SourceLocation is { } location ? $"{location.SourceName} {location.Line}:{location.Column}-{location.EndLine}:{location.EndColumn}" : "";
}
