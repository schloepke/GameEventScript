// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Linq;
using GameEventScript.Syntax;

namespace GameEventScript.Tests;

// The block nodes of the document reader (specs/Documents.md#blocks), which only a schema check consumes; the portable
// outcomes live in the shared corpus.
[TestClass]
public sealed class DocumentBlockReadingTests
{
    [TestMethod]
    public void BlockNodesHoldHeadPartsAndBody()
    {
        const string text = ":Schema(:V)\nroot: column gap: 2, // more\n  wrap: {\n  text 'a', spacer\n  [k: 1]\n}\n";
        var syntax = GesDocumentReader.Read(text, names: true, blocks: true);
        Assert.IsNull(syntax.Diagnostic);
        var column = RootValue(syntax, "root");
        Assert.AreEqual(GesDocumentNodeKind.Block, column.Kind);
        Assert.AreEqual("column", column.Name);
        Assert.IsNull(column.Positional);
        CollectionAssert.AreEqual(new[] { "gap", "wrap" }, column.Labels);
        Assert.AreEqual(GesDocumentNodeKind.Boolean, column.Children[1].Kind);
        Assert.AreEqual(text.IndexOf("column", StringComparison.Ordinal), column.Start);
        Assert.AreEqual(text.IndexOf('{'), column.Offset);
        var elements = column.Body!.Children;
        Assert.HasCount(3, elements);
        Assert.AreEqual(GesDocumentNodeKind.Block, elements[0].Kind);
        Assert.AreEqual("text", elements[0].Name);
        Assert.AreEqual("a", elements[0].Positional!.Name);
        Assert.IsNull(elements[0].Body);
        Assert.AreEqual(GesDocumentNodeKind.Name, elements[1].Kind);
        Assert.AreEqual(GesDocumentNodeKind.Map, elements[2].Kind);
        CollectionAssert.AreEqual(new[] { text.IndexOf("column", StringComparison.Ordinal), text.IndexOf("text", StringComparison.Ordinal) }, syntax.BlockHeads);
    }

    [TestMethod]
    public void WithoutBlocksTheFirstBlockReportsItsPendingError()
    {
        const string text = ":Schema(:V)\nroot: row gap: 2 extra\nother: [1,\n";
        var syntax = GesDocumentReader.Read(text, names: true);
        Assert.IsNull(syntax.Root);
        Assert.AreEqual(GesDocumentDiagnostic.UnexpectedToken, syntax.Diagnostic!.Code);
        Assert.AreEqual(text.IndexOf("gap", StringComparison.Ordinal), syntax.Diagnostic.Start);
        Assert.AreEqual(text.IndexOf("extra", StringComparison.Ordinal), GesDocumentReader.Read(text, names: true, blocks: true).Diagnostic!.Start);
        Assert.AreEqual(GesDocumentDiagnostic.UnexpectedToken, GesDocumentReader.ReadStore(":Store(@V)\nmain: [root: row {}]\n").Diagnostic!.Code);
        Assert.IsNull(GesDocumentReader.ReadStore(":Store(@V)\nmain: [root: row {}]\n", blocks: true).Diagnostic);
    }

    [TestMethod]
    public void CommasEndPartsUnlessALabelFollows()
    {
        Assert.HasCount(2, RootValue(GesDocumentReader.Read("a: [row 'x', spacer]\n", names: true, blocks: true), "a").Children);
        CollectionAssert.AreEqual(new[] { "gap", "b" }, RootValue(GesDocumentReader.Read("a: row gap: 2, b: 1\n", names: true, blocks: true), "a").Labels);
        var repeated = GesDocumentReader.Read("a: row gap: 2, gap: 3\n", names: true, blocks: true);
        Assert.AreEqual(GesDocumentDiagnostic.DuplicateKey, repeated.Diagnostic!.Code);
        Assert.AreEqual(15, repeated.Diagnostic.Start);
        var when = RootValue(GesDocumentReader.Read("a: when addBefore {\n}\n", names: true, blocks: true), "a");
        Assert.AreEqual("when", when.Name);
        Assert.AreEqual(GesDocumentNodeKind.Name, when.Positional!.Kind);
        Assert.AreEqual("addBefore", when.Positional.Name);
        Assert.IsEmpty(when.Body!.Children);
    }

    [TestMethod]
    public void NestedBlocksReachTheDepthLimitLikeTheirMaps()
    {
        static string Nested(int count) => "a: " + string.Concat(Enumerable.Repeat("row {\n", count)) + "spacer" + string.Concat(Enumerable.Repeat("\n}", count)) + "\n";
        static string Maps(int count) => "a: " + string.Concat(Enumerable.Repeat("[word: #row, body: [", count)) + "1" + string.Concat(Enumerable.Repeat("]]", count)) + "\n";
        var outcomes = new[] { Nested(32), Nested(33), Maps(32), Maps(33) }.Select(text => GesDocumentReader.Read(text, names: true, blocks: true).Diagnostic?.LimitName ?? "value");
        CollectionAssert.AreEqual(new[] { "value", "MaxLiteralDepth", "value", "MaxLiteralDepth" }, outcomes.ToArray());
    }

    private static GesDocumentNode RootValue(GesDocumentSyntax syntax, string key)
    {
        Assert.IsNotNull(syntax.Root, syntax.Diagnostic?.Code);
        return syntax.Root.Children[Array.IndexOf(syntax.Root.Labels, key)];
    }
}
