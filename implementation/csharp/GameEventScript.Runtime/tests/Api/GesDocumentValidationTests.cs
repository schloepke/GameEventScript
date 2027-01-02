// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Tests;

// What only the API of document validation shows: its texts, parameters, limits and the stack it takes. The findings themselves belong to the
// corpus (conformance/suites/api/document-errors.md). Mirrors the Swift tests (DocumentValidationTests).
[TestClass]
public sealed class GesDocumentValidationTests
{
    private const string Tree = "schema :Node as {\n  name: :Text max 4\n  children: :List(:Node) max 4 depth 40 optional\n}\n";

    [TestMethod]
    public void ASoundDocumentHasNoFindings()
    {
        foreach (var validation in new[] { GesDocument.Validate("a: 1\n"), GesSchemaSet.Parse(Tree).ValidateDocument(":Schema(:Node)\nname: 'a'\n") })
        {
            Assert.IsFalse(validation.HasErrors);
            Assert.IsEmpty(validation.Diagnostics);
        }

        Assert.ThrowsExactly<ArgumentNullException>(() => GesDocument.Validate(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => GesSchemaSet.Parse(Tree).ValidateDocument(null!));
    }

    [TestMethod]
    public void FindingsHaveTheTextsOfTheThrownErrors()
    {
        const string text = "a: word\nb: 2\nc [1]\n";
        var validation = GesDocument.Validate(text);
        var thrown = Assert.ThrowsExactly<GesDocumentException>(() => GesDocument.Parse(text));
        Assert.IsTrue(validation.HasErrors);
        Assert.HasCount(2, validation.Diagnostics);
        var first = validation.Diagnostics[0];
        Assert.AreEqual((GesDiagnosticPhase.Document, thrown.Code, GesDiagnosticSeverity.Error), (first.Phase, first.Code, first.Severity));
        Assert.AreEqual(new GesSourceLocation("", 1, 4, 1, 8, ModuleName: ""), first.SourceLocation);
        Assert.AreEqual("Text values must be quoted.", first.Message);

        const string document = ":Schema(:Node)\nname: 'abcde'\n";
        var set = GesSchemaSet.Parse(Tree);
        var error = set.ValidateDocument(document).Diagnostics.Single();
        var broken = Assert.ThrowsExactly<GesSchemaException>(() => set.CheckDocument(document));
        Assert.AreEqual((GesDiagnosticPhase.Schema, broken.Code, broken.Message), (error.Phase, error.Code, error.Message));
    }

    [TestMethod]
    public void TheRestBehindAHundredIsCounted()
    {
        foreach (var (count, rest) in new[] { (100, ""), (101, "There is 1 more error, here."), (250, "There are 150 more errors, the first of them here.") })
        {
            var text = "a: 1\n" + string.Concat(Enumerable.Range(0, count).Select(index => $"k{index}: word\n"));
            var found = GesDocument.Validate(text).Diagnostics;
            Assert.HasCount(Math.Min(count, 101), found);
            if (rest.Length == 0) continue;
            Assert.AreEqual(("document.moreErrors", rest, 102), (found[100].Code, found[100].Message, found[100].SourceLocation!.Line));
        }
    }

    [TestMethod]
    public void ParametersBindTheBoundsOfAValidation()
    {
        var set = GesSchemaSet.Parse("parameter most: :Number\nschema :A as { x: :Number integer between 0 and most, y: :Number between 0 and 1 }");
        const string text = ":Schema(:A)\nx: 9\ny: 2\n";
        Assert.HasCount(1, set.ValidateDocument(text).Diagnostics);
        Assert.HasCount(2, set.ValidateDocument(text, new GesSchemaParameters().With("most", "5")).Diagnostics);
        var wrong = set.ValidateDocument(text, new GesSchemaParameters().With("most", "5m")).Diagnostics.Single();
        Assert.AreEqual("schema.unitMismatch", wrong.Code);
        Assert.IsNull(wrong.SourceLocation);
    }

    [TestMethod]
    public void TheDeepestDocumentIsValidatedOnASmallStack()
    {
        var text = ":Schema(:Node)\nname: 'abcde'\nchildren: " + Repeated("[[name: 'abcde', children: ", 30) + "[]" + Repeated("]]", 30) + "\n";
        var deeper = "a: " + Repeated("[", 64) + "word" + Repeated("]", 64) + "\nb: " + Repeated(":List(", 31) + "[word]" + Repeated(")", 31) + "\n";
        var set = GesSchemaSet.Parse(Tree);
        GesDocumentValidation[]? found = null;
        var thread = new Thread(() => found = [set.ValidateDocument(text), GesDocument.Validate(deeper)], 512 * 1024);
        thread.Start();
        thread.Join();
        Assert.HasCount(31, found![0].Diagnostics);
        Assert.IsTrue(found[1].HasErrors);
    }

    // Each file has its own hundred, and its rest is told at its end.
    [TestMethod]
    public void AStoreCountsTheErrorsOfEachFile()
    {
        var set = GesSchemaSet.Parse("handle @Node of :Node with id :Text max 8\n" + Tree);
        var entries = ":Store(@Node)\n" + string.Concat(Enumerable.Range(0, 120).Select(index => $"KEY{index}: [name: 'abcde']\n"));
        var exception = Assert.ThrowsExactly<GesStoreException>(() => GesStore.Read(
            set.HandleTypes[0], [new GesStoreRoot("a", "a.gesd"), new GesStoreRoot("b", "b.gesd")], new Files(entries.Replace("KEY", "a"), entries.Replace("KEY", "b") + "c: word\n")));
        Assert.HasCount(202, exception.Diagnostics);
        Assert.AreEqual(("document.moreErrors", "There are 20 more errors, the first of them here.", "a", 102), Rest(exception.Diagnostics[100]));
        Assert.AreEqual(("document.moreErrors", "There are 21 more errors, the first of them here.", "b", 102), Rest(exception.Diagnostics[201]));

        static (string, string, string, int?) Rest(GesStoreDiagnostic found) => (found.Code, found.Message, found.Location.ModuleName, found.Location.Line);
    }

    private static string Repeated(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    private sealed class Files(string a, string b) : IGesStoreFiles
    {
        public string? Read(string root, string path) => root == "a" ? a : b;
    }
}
