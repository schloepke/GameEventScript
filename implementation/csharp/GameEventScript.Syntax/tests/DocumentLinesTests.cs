// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Syntax;

namespace GameEventScript.Tests;

// The locations of many offsets of one text (GesDocumentLines) are those a walk from its start gives, for every offset and in any
// order: with a byte order mark, every line break, characters of several units and lines longer than its interval. Mirrors the
// Swift tests (DocumentLinesTests).
[TestClass]
public sealed class DocumentLinesTests
{
    private static readonly string[] Pieces = ["a", "bc", "\n", "\r\n", "\r", "\r\r\n", "é", "€", "😀", "\t", "// long comment", "\uFEFF", "\n\n"];

    [TestMethod]
    public void EveryOffsetHasTheLocationOfAWalkFromTheStart()
    {
        var state = 7u;
        int Next(int bound)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (int)(state % (uint)bound);
        }

        for (var round = 0; round < 60; round++)
        {
            var text = new StringBuilder(round % 3 == 0 ? "\uFEFF" : "");
            // Some texts have hardly a line break, some hardly anything else, and their breaks fall on both sides of the interval.
            var kinds = round % 4 == 1 ? 2 : round % 4 == 2 ? 6 : Pieces.Length;
            text.Append('x', Next(300));
            for (var length = Next(1500); length > 0; length--) text.Append(Pieces[Next(kinds)]);
            Compare(text.ToString(), Next);
        }

        Compare("", Next);
        Compare(new string('\r', 255) + "\r\n" + new string('\n', 600), Next);
        Compare(new string('x', 255) + "\r\n😀" + new string('y', 253) + "😀\r\n", Next);
        Compare(new string('x', 255) + "😀" + new string('y', 254) + "😀", Next);
    }

    private static void Compare(string text, Func<int, int> next)
    {
        var forward = new GesDocumentLines(text);
        var backward = new GesDocumentLines(text);
        var mixed = new GesDocumentLines(text);
        for (var offset = -1; offset <= text.Length + 2; offset++) Assert.AreEqual(GesDocumentSyntax.Location(text, offset), forward.Location(offset), $"{offset} of {text}");
        for (var offset = text.Length + 2; offset >= -1; offset--) Assert.AreEqual(GesDocumentSyntax.Location(text, offset), backward.Location(offset), $"{offset} of {text}");
        for (var index = 0; index < 50; index++)
        {
            var offset = next(text.Length + 1);
            Assert.AreEqual(GesDocumentSyntax.Location(text, offset), mixed.Location(offset), $"{offset} of {text}");
        }
    }

    // The header decides whether a text is a store file, before its length (specs/Documents.md#limits).
    [TestMethod]
    public void ATooLongTextIsAStoreFileOnlyWithAStoreHeader()
    {
        var filler = new string(' ', GesDocumentReader.MaximumInputScalars + 1);
        foreach (var start in new[] { "a: 1", ":Schema(:Item)\nn: 1", "", "\uFEFFa: 1", "// :Store(@Item)\na: 1", ":Stores(@Item)" })
        {
            var other = GesDocumentReader.ReadStore(start + filler);
            Assert.IsFalse(other.IsStore, start);
            Assert.IsNull(other.Diagnostic);
            var document = GesDocumentReader.Read(start + filler).Diagnostic!;
            Assert.AreEqual((GesDocumentDiagnostic.LimitExceeded, 0, "MaxLiteralInputScalars"), (document.Code, document.Start, document.LimitName));
        }

        foreach (var (start, types) in new[] { ("\uFEFF// c\n:Store(@B, @A)\n1: [:]", "B,A"), (":Store(@A)", "A"), (":Store(@A, @A)", "A"), (":Store(", ""), (":Store(@A) x", "A") })
        {
            var store = GesDocumentReader.ReadStore(start + filler);
            Assert.IsTrue(store.IsStore, start);
            Assert.AreEqual(types, string.Join(",", store.TypeNames));
            Assert.IsEmpty(store.Items);
            Assert.AreEqual((GesDocumentDiagnostic.LimitExceeded, 0, "MaxLiteralInputScalars"), (store.Diagnostic!.Code, store.Diagnostic.Start, store.Diagnostic.LimitName));
        }

        Assert.IsNull(GesDocumentReader.ReadStore(":Store(@A)" + filler[11..]).Diagnostic);
    }

    // The header alone, of a text of any length, and the limits of a highlighter: the public one keeps those of every document.
    [TestMethod]
    public void TheHeaderAndTheHighlighterOfALongText()
    {
        var filler = new string(' ', GesDocumentReader.MaximumInputScalars + 1);
        foreach (var (text, kind, name) in new[]
        {
            (":Schema(:Item)\nn: 1", GesDocumentSchemaSyntax.Type, "Item"), ("\uFEFF// c\n:Schema('a.gess')", GesDocumentSchemaSyntax.File, "a.gess"),
            ("n: 1", GesDocumentSchemaSyntax.None, ""), (":Schema(:List)", GesDocumentSchemaSyntax.None, ""), (":Store(@Item)", GesDocumentSchemaSyntax.None, "")
        })
        {
            Assert.AreEqual((kind, name), GesDocumentReader.ReadHeader(text + filler), text);
            var read = GesDocumentReader.Read(text);
            Assert.AreEqual((read.Schema, read.SchemaName), GesDocumentReader.ReadHeader(text), text);
        }

        Assert.IsNull(GesDocumentReader.ReadStoreTypes("a: 1" + filler));
        CollectionAssert.AreEqual(new[] { "B", "A" }, GesDocumentReader.ReadStoreTypes("// c\n:Store(@B, @A)\n1: [:]" + filler));

        foreach (var text in new[] { "n: 1" + filler, ":Store(@Item)\na: [n: 1]" + filler })
        {
            var refused = new GesSyntaxHighlighter(GesSyntaxLanguage.Gesd, int.MaxValue).Highlight(text);
            Assert.AreEqual(GesDocumentDiagnostic.LimitExceeded, refused.Diagnostics.Single().Code);
            var shown = new GesSyntaxHighlighter(GesSyntaxLanguage.Gesd, int.MaxValue) { MaxDocumentScalars = text.Length }.Highlight(text);
            Assert.IsEmpty(shown.Diagnostics);
        }
    }

    // A name that repeats is found in short and in long lists of labels.
    [TestMethod]
    public void RepeatedNamesOfLongListsAreFound()
    {
        foreach (var count in new[] { 3, 16, 17, 18, 40 })
        {
            foreach (var repeated in new[] { 0, count / 2, count - 1 })
            {
                var names = Enumerable.Range(0, count).Select(index => "n" + (char)('a' + index / 26) + (char)('a' + index % 26)).ToArray();
                string List(Func<string, string> item, bool repeats) => string.Join(", ", (repeats ? names.Append(names[repeated]) : names).Select(item));
                foreach (var (text, code) in new (Func<bool, string>, string)[]
                {
                    (repeats => $"a: :Message(Hit({List(name => name + ": 1", repeats)}))", GesDocumentDiagnostic.DuplicateKey),
                    (repeats => $"a: :Handler(Hit({List(name => name, repeats)}))", GesDocumentDiagnostic.DuplicateKey),
                    (repeats => $"a: :HandlerSet(Hit({List(name => name, repeats)}))", GesDocumentDiagnostic.DuplicateKey),
                })
                {
                    Assert.IsNull(GesDocumentReader.Read(text(false)).Diagnostic, text(false));
                    var error = GesDocumentReader.Read(text(true)).Diagnostic!;
                    Assert.AreEqual((code, text(true).LastIndexOf(names[repeated], StringComparison.Ordinal)), (error.Code, error.Start), text(true));
                }

                var block = (bool repeats) => $"a: box {List(name => name + ": 1", repeats)}";
                Assert.IsNull(GesDocumentReader.Read(block(false), names: true).Diagnostic);
                Assert.AreEqual(GesDocumentDiagnostic.DuplicateKey, GesDocumentReader.Read(block(true), names: true).Diagnostic!.Code);
                var header = (bool repeats) => $":Store({List(name => "@N" + name, repeats)})\n";
                Assert.IsNull(GesDocumentReader.ReadStore(header(false)).Diagnostic);
                Assert.AreEqual(GesDocumentDiagnostic.InvalidSchemaHeader, GesDocumentReader.ReadStore(header(true)).Diagnostic!.Code);
            }
        }
    }
}
