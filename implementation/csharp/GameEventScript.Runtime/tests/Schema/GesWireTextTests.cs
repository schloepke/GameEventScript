// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Schema;

// Text and bytes on the wire move a word at a time (GesBitWriter, GesBitReader, GesWireRules); every result, error and position
// must be that of a reference that moves one byte after another. Mirrors the Swift and TypeScript tests (WireTextTests,
// wire-text.test.ts).
[TestClass]
public sealed class GesWireTextTests
{
    private const int MaxLength = 20;

    // A character of one to four bytes, and lone surrogates, which are written as U+FFFD.
    private static readonly string[] Characters = ["a", "é", "߿", "ࠀ", "日", "\uFFFF", "😀", "\uD83D", "\uDE00"];

    [TestMethod]
    public void BytesAreWrittenAsOneAfterAnotherAtEveryBitOffset()
    {
        for (var offset = 0; offset < 64; offset++)
            for (var length = 0; length <= MaxLength; length++)
            {
                var bytes = Bytes(length, offset);
                foreach (var size in Sizes(offset, length)) AssertSameWrites(offset, size, bytes, (ref GesBitWriter writer) => writer.WriteBytes(bytes));
                var counting = GesBitWriter.Counting();
                counting.Write(0, offset);
                counting.WriteBytes(bytes);
                Assert.AreEqual(offset + length * 8L, counting.BitPosition);
                Assert.AreEqual((offset + length * 8 + 7) / 8, counting.Finish());
            }
    }

    [TestMethod]
    public void TextsAreWrittenAsTheirBytesAtEveryBitOffset()
    {
        // Failures are slow, so each text meets the small buffers at one offset only, which moves on from text to text.
        var small = 0;
        foreach (var text in Texts())
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            small = (small + 11) % 64;
            for (var offset = small % 5; offset < 64; offset += 5)
            {
                foreach (var size in offset == small ? Sizes(offset, bytes.Length) : [(offset + (bytes.Length * 8) + 7) / 8]) AssertSameWrites(offset, size, bytes, (ref GesBitWriter writer) => GesWireRules.WriteText(ref writer, text, 0, 100, "p"));
                var counting = GesBitWriter.Counting();
                counting.Write(0, offset);
                GesWireRules.WriteText(ref counting, text, 0, 100, "p");
                Assert.AreEqual(offset + bytes.Length * 8L, counting.BitPosition);
                Assert.AreEqual((offset + bytes.Length * 8 + 7) / 8, counting.Finish());
            }

            if (bytes.Length > 0 && small < 8) AssertWire(GesWireException.TooLong, "p", () => { var writer = new GesBitWriter(new byte[64]); GesWireRules.WriteText(ref writer, text, 7, bytes.Length - 1, "p"); });
        }
    }

    [TestMethod]
    public void BytesAreReadAsOneAfterAnotherUpToTheEndOfTheData()
    {
        for (var offset = 0; offset < 8; offset++)
            for (var length = 0; length <= MaxLength; length++)
            {
                var bytes = Bytes(length, offset);
                var exact = Reference(offset, bytes);
                foreach (var after in new[] { 0, 1, 7, 8, 9 })
                {
                    var data = new byte[exact.Length + after];
                    data.AsSpan().Fill(0xFF);
                    exact.CopyTo(data, 0);
                    var reader = new GesBitReader(data);
                    reader.Read(offset, "");
                    var target = new byte[length + 2];
                    reader.ReadBytes(target.AsSpan(1, length), "p");
                    CollectionAssert.AreEqual(bytes, target[1..(length + 1)]);
                    Assert.AreEqual(0, target[0] | target[length + 1], "Nothing is stored beside the destination.");
                    Assert.AreEqual(offset + length * 8L, reader.BitPosition);
                }

                for (var missing = 1; missing <= length; missing++)
                {
                    AssertUnread(GesWireException.Truncated, exact[..^missing], long.MaxValue, offset, length);
                    AssertUnread(GesWireException.LimitExceeded, exact, exact.Length - missing, offset, length);
                }
            }
    }

    [TestMethod]
    public void TextsAreReadBackWithAndWithoutAHeldString()
    {
        foreach (var text in Texts())
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var expected = Encoding.UTF8.GetString(bytes);
            for (var offset = 0; offset < 8; offset++)
            {
                var data = new byte[bytes.Length + 2];
                var writer = new GesBitWriter(data);
                writer.Write(0, offset);
                GesWireRules.WriteText(ref writer, text, 7, 100, "p");
                var size = writer.Finish();
                foreach (var held in new[] { null, new string(expected.ToCharArray()), expected + "a", expected.Length == 0 ? "a" : expected[..^1], "é" + expected })
                {
                    var reader = new GesBitReader(data.AsSpan(0, size));
                    reader.Read(offset, "");
                    var read = GesWireRules.ReadText(ref reader, 7, 100, held, "p");
                    Assert.AreEqual(expected, read);
                    if (held == expected && held.Length > 0) Assert.AreSame(held, read);
                    Assert.AreEqual(offset + 7 + bytes.Length * 8L, reader.BitPosition);
                }
            }
        }
    }

    [TestMethod]
    public void Utf8IsCheckedLikeAStrictDecoderAtEveryPlaceOfAWord()
    {
        var strict = new UTF8Encoding(false, true);
        byte[][] sequences =
        [
            [0x80], [0xBF], [0xC0, 0x80], [0xC1, 0xBF], [0xC2], [0xC2, 0x7F], [0xC2, 0xC0], [0xDF, 0xBF], [0xE0, 0x9F, 0xBF], [0xE0, 0xA0, 0x80], [0xE1, 0x80], [0xE1, 0x80, 0x41], [0xED, 0x9F, 0xBF],
            [0xED, 0xA0, 0x80], [0xED, 0xBF, 0xBF], [0xEE, 0x80, 0x80], [0xEF, 0xBF, 0xBF], [0xF0, 0x8F, 0xBF, 0xBF], [0xF0, 0x90, 0x80, 0x80], [0xF0, 0x90, 0x80], [0xF4, 0x8F, 0xBF, 0xBF], [0xF4, 0x90, 0x80, 0x80],
            [0xF5, 0x80, 0x80, 0x80], [0xFF], [0x00], [0x7F],
        ];
        foreach (var sequence in sequences)
            for (var length = sequence.Length; length <= MaxLength; length++)
                for (var place = 0; place + sequence.Length <= length; place++)
                {
                    var bytes = new byte[length];
                    bytes.AsSpan().Fill(0x61);
                    sequence.CopyTo(bytes, place);
                    AssertValidity(strict, bytes);
                    // The same after a valid character of two bytes, which ends the run of ASCII words.
                    byte[] shifted = [0xC3, 0xA9, .. bytes];
                    AssertValidity(strict, shifted);
                }
    }

    [TestMethod]
    public void TagNamesAreCheckedByteByByteAtEveryPlaceOfAWord()
    {
        for (var length = 1; length <= MaxLength; length++)
            for (var place = 0; place < length; place++)
                for (var value = 0; value < 256; value++)
                {
                    var bytes = new byte[length];
                    for (var index = 0; index < length; index++) bytes[index] = (byte)"az09AZ"[index == 0 ? 0 : (index + place) % 6];
                    bytes[place] = (byte)value;
                    var valid = value is >= 'a' and <= 'z' || (place > 0 && value is >= '0' and <= '9' or >= 'A' and <= 'Z' && place > 0);
                    Assert.AreEqual(valid, GesWireRules.IsTagName(bytes), $"{length} {place} {value}");
                }

        Assert.IsFalse(GesWireRules.IsTagName(default));
    }

    [TestMethod]
    public void DeltasCheckTextsLikeReadersAtEveryPlaceOfAWord()
    {
        var set = GesSchemaSet.Parse("schema :Texts as { shift: :Number integer between 0 and 7, text: :Text max 31, tag: :Tag max 31 }");
        var schema = set.Schema("Texts").Bind();
        byte[][] sequences = [[0x80], [0xC3], [0xC3, 0xA9], [0xE2, 0x82], [0xE2, 0x82, 0xAC], [0xED, 0xA0, 0x80], [0xF0, 0x9F, 0x98, 0x80], [0xF0, 0x9F, 0x98], [0x40], [0x5B], [0x60], [0x7B], [0x2F], [0x3A]];
        var baseline = Record("b"u8, "b"u8);
        foreach (var sequence in sequences)
            for (var length = sequence.Length; length <= MaxLength; length++)
                for (var place = 0; place + sequence.Length <= length; place++)
                {
                    var bytes = new byte[length];
                    bytes.AsSpan().Fill(0x61);
                    sequence.CopyTo(bytes, place);
                    AssertDelta(Record(bytes, "a"u8), GesWireRules.IsValidUtf8(bytes) ? null : GesWireException.InvalidText, "text");
                    AssertDelta(Record("a"u8, bytes), GesWireRules.IsTagName(bytes) ? null : GesWireException.InvalidTag, "tag");
                }

        AssertDelta(Record("a"u8, default), GesWireException.InvalidTag, "tag");

        void AssertDelta(byte[] record, string? code, string path)
        {
            var delta = new byte[64];
            if (code is not null)
            {
                AssertWire(code, path, () => GesSchemaDelta.Encode(schema, record, baseline, delta));
                return;
            }

            var size = GesSchemaDelta.Encode(schema, record, baseline, delta);
            var full = new byte[64];
            var decoded = GesSchemaDelta.Decode(schema, delta.AsSpan(0, size), baseline, full);
            CollectionAssert.AreEqual(record, full[..decoded.ByteCount]);
        }

        static byte[] Record(ReadOnlySpan<byte> text, ReadOnlySpan<byte> tag)
        {
            var data = new byte[64];
            var writer = new GesBitWriter(data);
            writer.Write(5, 3);
            writer.Write((ulong)text.Length, 5);
            foreach (var value in text) writer.Write(value, 8);
            writer.Write((ulong)tag.Length, 5);
            foreach (var value in tag) writer.Write(value, 8);
            return data[..writer.Finish()];
        }
    }

    [TestMethod]
    public void KeyedListsOrderTextKeysByTheirBytes()
    {
        var set = GesSchemaSet.Parse("schema :Item as { id: :Text max 20 key, n: :Number integer between 0 and 7 }\nschema :Items as { list: :List(:Item) max 2 }");
        var schema = set.Schema("Items").Bind();
        string[] keys = ["", "a", "b", "ab", "aaaaaaa", "aaaaaaaa", "aaaaaaab", "baaaaaaa", "aaaaaaaaa", "aaaaaaaaz", "aaaaaaaéa", "aaaaaaa😀", "aaaaaaa\uFFFF", "aaaaaaaaaaaaaaab", "aaaaaaaaaaaaaaaa", "é", "日", "😀"];
        foreach (var first in keys)
            foreach (var second in keys)
            {
                // Only a list whose keys ascend is written by element, so a changed list shows the order.
                var record = Record(first, second, 1);
                var changed = Record(first, second, 2);
                var delta = new byte[128];
                var size = GesSchemaDelta.Encode(schema, changed, record, delta);
                var byElement = (delta[0] & 2) == 0;
                Assert.AreEqual(Encoding.UTF8.GetBytes(first).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(second)) < 0, byElement, $"{first} {second}");
                var full = new byte[128];
                var decoded = GesSchemaDelta.Decode(schema, delta.AsSpan(0, size), record, full);
                CollectionAssert.AreEqual(changed, full[..decoded.ByteCount]);
            }

        static byte[] Record(string first, string second, ulong value)
        {
            var data = new byte[64];
            var writer = new GesBitWriter(data);
            writer.Write(2, 2);
            GesWireRules.WriteText(ref writer, first, 5, 20, "");
            writer.Write(value, 3);
            GesWireRules.WriteText(ref writer, second, 5, 20, "");
            writer.Write(value, 3);
            return data[..writer.Finish()];
        }
    }

    [TestMethod]
    public void ValuesCarryTextsOfEveryLength()
    {
        var schema = GesSchemaSet.Parse("schema :Card as { shift: :Number integer between 0 and 7, text: :Text max 300 }").Schema("Card").Bind();
        string[] longer = [new('a', 85), new('a', 86), new('a', 300), new('日', 85), new('日', 86), new('日', 100)];
        foreach (var text in Texts().Where(text => Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text)) == text).Concat(longer))
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var buffer = new byte[schema.MaxByteCount];
            var data = buffer[..GesSchemaValues.Encode(schema, Card(text), buffer)];
            var expected = Reference(12, bytes);
            expected[0] |= (byte)(5 | (bytes.Length << 3));
            expected[1] |= (byte)(bytes.Length >> 5);
            Assert.IsTrue(expected.AsSpan().SequenceEqual(data), text);
            Assert.AreEqual(Encoding.UTF8.GetString(bytes), GesSchemaValues.Decode(schema, data).Value.AsMap()!.Get("text")!.Value.AsText());
        }

        AssertWire(GesWireException.TooLong, "text", () => GesSchemaValues.Encode(schema, Card(new string('a', 301)), new byte[schema.MaxByteCount]));
        AssertWire(GesWireException.TooLong, "text", () => GesSchemaValues.Encode(schema, Card(new string('日', 101)), new byte[schema.MaxByteCount]));

        static GesValue Card(string text) => GesValue.GesMap(("shift", GesValue.GesInteger(5)), ("text", GesValue.GesText(text)));
    }

    // Texts of 0 to 20 characters: ASCII alone, and every other character at every place, alone and before ASCII.
    private static IEnumerable<string> Texts()
    {
        for (var length = 0; length <= MaxLength; length++)
        {
            var ascii = "abcdefghijklmnopqrst"[..length];
            yield return ascii;
            foreach (var character in Characters)
                for (var place = 0; place < length; place++)
                {
                    yield return ascii[..place] + character + ascii[(place + 1)..];
                    if (place + 2 < length) yield return ascii[..place] + character + character + ascii[(place + 2)..];
                }
        }

        foreach (var character in Characters)
            for (var count = 1; count <= 9; count++) yield return string.Concat(Enumerable.Repeat(character, count));
    }

    // Buffer sizes around the end of the bits and of their last whole word, which the writer stores alone.
    private static IEnumerable<int> Sizes(int offset, int length)
    {
        var bits = offset + (length * 8);
        var whole = bits / 64 * 8;
        return new[] { whole - 1, whole, ((bits + 7) / 8) - 1, (bits + 7) / 8, whole + 16 }.Where(size => size >= 0).Distinct();
    }

    private static byte[] Bytes(int length, int seed)
    {
        var bytes = new byte[length];
        for (var index = 0; index < length; index++) bytes[index] = (byte)((index * 73) + (seed * 31) + 129);
        return bytes;
    }

    // The bytes after an offset of zero bits, moved bit by bit.
    private static byte[] Reference(int offset, byte[] bytes)
    {
        var data = new byte[(offset + (bytes.Length * 8) + 7) / 8];
        for (var bit = 0; bit < bytes.Length * 8; bit++)
            if ((bytes[bit / 8] >> (bit % 8) & 1) != 0) data[(offset + bit) / 8] |= (byte)(1 << ((offset + bit) % 8));
        return data;
    }

    private delegate void Writes(ref GesBitWriter writer);

    // Compares writing with single writes of eight bits, in a buffer of any size: the bytes stored, the failure and the position.
    private static void AssertSameWrites(int offset, int size, byte[] bytes, Writes write)
    {
        var expected = new byte[size];
        var actual = new byte[size];
        expected.AsSpan().Fill(0xA5);
        actual.AsSpan().Fill(0xA5);
        var (expectedPosition, expectedCount) = Run(expected, (ref GesBitWriter writer) => { foreach (var value in bytes) writer.Write(value, 8); });
        var (position, count) = Run(actual, write);
        Assert.AreEqual(expectedPosition, position, $"offset {offset}, size {size}, {bytes.Length} bytes");
        Assert.AreEqual(expectedCount, count);
        Assert.IsTrue(expected.AsSpan().SequenceEqual(actual), $"offset {offset}, size {size}, {bytes.Length} bytes");
        if (count >= 0) Assert.IsTrue(Reference(offset, bytes).AsSpan().SequenceEqual(actual.AsSpan(0, count)));

        (long Position, int Count) Run(byte[] buffer, Writes run)
        {
            var writer = new GesBitWriter(buffer);
            var position = -1L;
            try
            {
                writer.Write(0, offset);
                try
                {
                    run(ref writer);
                }
                finally
                {
                    position = writer.BitPosition;
                }

                return (position, writer.Finish());
            }
            catch (GesWireException error) when (error.Code == GesWireException.BufferTooSmall)
            {
                Assert.AreEqual("", error.Path);
                return (position, -1);
            }
        }
    }

    private static void AssertUnread(string code, byte[] data, long limit, int offset, int length)
    {
        var reader = new GesBitReader(data, limit);
        if (offset > reader.RemainingBits) return;
        reader.Read(offset, "");
        var target = new byte[length];
        try
        {
            reader.ReadBytes(target, "p");
            Assert.Fail("The data ends early.");
        }
        catch (GesWireException error)
        {
            Assert.AreEqual(code, error.Code);
            Assert.AreEqual("p", error.Path);
        }

        Assert.AreEqual(offset, reader.BitPosition);
        CollectionAssert.AreEqual(new byte[length], target);
    }

    private static void AssertValidity(UTF8Encoding strict, byte[] bytes)
    {
        bool valid;
        try
        {
            strict.GetCharCount(bytes);
            valid = true;
        }
        catch (DecoderFallbackException)
        {
            valid = false;
        }

        Assert.AreEqual(valid, GesWireRules.IsValidUtf8(bytes), Convert.ToHexString(bytes));
    }

    private static void AssertWire(string code, string path, Action action)
    {
        var error = Assert.ThrowsExactly<GesWireException>(action);
        Assert.AreEqual(code, error.Code);
        Assert.AreEqual(path, error.Path);
    }
}
