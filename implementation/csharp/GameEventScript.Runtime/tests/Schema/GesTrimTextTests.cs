// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Schema;

/// <summary>Checks <see cref="GesSchemaValues.TrimText"/> beyond the shared corpus: the instance it returns, its allocations and
/// a comparison with a simple reference, and the declarations a server reads.</summary>
[TestClass]
public sealed class GesTrimTextTests
{
    private const string WhiteSpace = "\t\n\v\f\r \u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000";

    [TestMethod]
    public void EveryCodePointIsJudgedLikeTheListOfText()
    {
        for (var code = 0; code <= char.MaxValue; code++)
        {
            var text = ((char)code).ToString();
            Assert.AreEqual(WhiteSpace.Contains((char)code) ? "" : text, GesSchemaValues.TrimText(text), code.ToString("x4"));
        }
    }

    [TestMethod]
    public void NothingToTrimReturnsTheSameInstance()
    {
        foreach (var text in new[] { "", "Hornet", "Iron  Wolf", "a\n\nb", "\u200bx\ufeff", "😀 é" })
        {
            var made = new string(text.ToCharArray());
            Assert.AreSame(made, GesSchemaValues.TrimText(made));
        }

        Assert.AreSame(string.Empty, GesSchemaValues.TrimText(" \t\n"));
        Assert.ThrowsExactly<ArgumentNullException>(() => GesSchemaValues.TrimText(null!));
    }

    [TestMethod]
    [TestCategory("Allocation")]
    public void NothingToTrimAllocatesNothing()
    {
        var text = new string('x', 100) + "  " + new string('y', 100);
        var length = 0;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 1000; round++) length += GesSchemaValues.TrimText(text).Length;
        Assert.AreEqual(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.AreEqual(1000 * text.Length, length);
    }

    // A pattern that looks for white space before the end would take minutes for the long runs inside.
    [TestMethod]
    public void RandomTextsAndLongRunsMatchTheReference()
    {
        var random = new Random(4711);
        const string others = "ab\u001f\u200b\u2060\ufeff\u00e9";
        for (var round = 0; round < 20000; round++)
        {
            var letters = new char[random.Next(12)];
            for (var index = 0; index < letters.Length; index++) letters[index] = random.Next(3) == 0 ? others[random.Next(others.Length)] : WhiteSpace[random.Next(WhiteSpace.Length)];
            var text = new string(letters);
            Assert.AreEqual(text.Trim(WhiteSpace.ToCharArray()), GesSchemaValues.TrimText(text));
        }

        var inner = "x" + new string(' ', 2_000_000) + "x";
        Assert.AreSame(inner, GesSchemaValues.TrimText(inner));
        Assert.AreEqual(inner, GesSchemaValues.TrimText("\n" + inner + "\t"));
    }

    [TestMethod]
    public void DeclarationsTellWhatIsTrimmed()
    {
        const string types = "type :Raw as :Text max 8 untrimmed\nwire message Say(a: :Text max 8, b: :Raw, c: :List(:Text max 8 untrimmed) max 2)\n";
        const string routes = "  client sends Say reliable\n}\n";
        var set = GesSchemaSet.Parse(types + "network :Plain as {\n" + routes + "network :Game as {\n  trim text from client\n" + routes);
        Assert.IsFalse(set.Network("Plain").TrimsText);
        Assert.IsTrue(set.Network("Game").TrimsText);
        var fields = set.Schema("Say").Fields;
        Assert.IsFalse(fields[0].Alternatives[0].IsUntrimmed);
        Assert.IsTrue(fields[1].Alternatives[0].IsUntrimmed);
        Assert.IsFalse(fields[2].Alternatives[0].IsUntrimmed);
        Assert.IsTrue(fields[2].Alternatives[0].Element[0].IsUntrimmed);
        // The encoding never depends on the word.
        Assert.AreEqual(Encoded("schema :S as { t: :Text max 8 }"), Encoded("schema :S as { t: :Text max 8 untrimmed }"));
    }

    private static string Encoded(string source)
    {
        var schema = GesSchemaSet.Parse(source).Schema("S").Bind(new GesSchemaParameters());
        var buffer = new byte[schema.MaxByteCount];
        return Convert.ToHexString(buffer, 0, GesSchemaValues.Encode(schema, GesValue.ParseLiteral("[t: \" a \"]"), buffer));
    }
}
