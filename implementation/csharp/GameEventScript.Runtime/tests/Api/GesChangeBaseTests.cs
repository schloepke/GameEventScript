// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Api;

// The public base computation (specs/HostRuntime.md#change-bases). Markdown Conformance (api.change-bases) owns its
// vectors; these tests keep what its transport cannot spell, −0, and the native argument checks.
[TestClass]
public sealed class GesChangeBaseTests
{
    private const string Schemas = "schema :Motion as { speed: :Number between -1 and 1, turn: :Number between -1 and 1 }\n"
        + "handle @Mover of :Motion with id :Number integer between 0 and 255\n";

    private static GesHandleType Mover => GesSchemaSet.Parse([new GesSchemaSource("motion.gess", Schemas)]).HandleTypes.Single(type => type.Name == "Mover");

    private static GesValue Motion(double speed) => GesValue.GesRecord("Motion", ("speed", GesValue.GesFloat(speed)), ("turn", GesValue.GesFloat(0.5)));

    [TestMethod]
    public void NegativeZeroHasTheBaseOfZero()
    {
        var type = Mover;
        Assert.AreEqual(GesChangeBase.Of(type, Motion(0.0), "speed"), GesChangeBase.Of(type, Motion(-0.0), "speed"));
        Assert.AreEqual(GesChangeBase.Of(type, Motion(0.0)), GesChangeBase.Of(type, Motion(-0.0)));
        Assert.AreEqual(GesChangeBaseKind.Hash, GesChangeBase.Of(type, Motion(-0.0))!.Kind);
        CollectionAssert.AreEqual(new byte[8], GesChangeBase.Of(type, Motion(-0.0), "speed")!.Bytes.ToArray());
    }

    [TestMethod]
    public void ArgumentsAreChecked()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => GesChangeBase.Of(null!, Motion(0.5)));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeBase.Of(Mover, Motion(0.5), "speed[0]"));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeBase.Of(Mover, Motion(0.5), ""));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeBase.Of(Mover, GesValue.GesRecord("Other", ("speed", GesValue.GesFloat(0.5)))));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeBase.Of(Mover, GesValue.GesRecord("Motion", ("speed", GesValue.GesFloat(0.5)))));
        Assert.IsNotNull(GesChangeBase.Of(Mover, GesValue.GesRecord("Motion", ("speed", GesValue.GesFloat(0.5))), "speed"));
        Assert.AreSame(GesChangeBase.Absent, GesChangeBase.Of(Mover, default, "speed"));
    }

    // The buffer that takes an encoding has 512 bytes for a place and 8 KB for an entry and grows sixteenfold: around each size,
    // and for every small one, the base is that of an encoding into a buffer that fits at once.
    [TestMethod]
    public void EverySizeHasTheBaseOfItsEncoding()
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("note.gess", "schema :Note as { parts: :List(:Text max 4096) max 40 }\nhandle @Note of :Note with id :Number integer between 0 and 255\n")]);
        var type = set.HandleTypes.Single();
        var schema = set.Schema("Note").Bind();
        var buffer = new byte[schema.MaxByteCount];
        var sizes = new SortedSet<int>();
        foreach (var length in Enumerable.Range(0, 700).Concat(Enumerable.Range(8192 - 40, 60)).Concat(Enumerable.Range(131072 - 90, 120)))
        {
            var parts = new List<GesValue>();
            for (var rest = length; rest > 0; rest -= 4096) parts.Add(GesValue.GesText(new string((char)('a' + (rest % 26)), Math.Min(rest, 4096))));
            var state = GesValue.GesRecord("Note", ("parts", GesValue.GesList(parts.ToArray())));
            var count = GesSchemaValues.Encode(schema, state, buffer);
            sizes.Add(count);
            var expected = BaseOf(buffer.AsSpan(0, count));
            Assert.AreEqual(expected, GesChangeBase.Of(type, state), $"The entry of {count} bytes.");
            // The only field alone has the bytes of the entry.
            Assert.AreEqual(expected, GesChangeBase.Of(type, state, "parts"), $"The place of {count} bytes.");
        }

        foreach (var size in new[] { 8, 9, 64, 65, 512, 513, 8192, 8193, 131072, 131073 }) Assert.Contains(size, sizes);
    }

    // The largest encoding of a schema ends the growth: a value that fills it has a base, and one that is too long has none.
    [TestMethod]
    public void TheLargestValueHasABaseAndALongerOneNone()
    {
        foreach (var max in Enumerable.Range(500, 20).Concat(Enumerable.Range(8180, 20)))
        {
            var set = GesSchemaSet.Parse([new GesSchemaSource("full.gess", $"schema :Full as {{ text: :Text max {max} }}\nhandle @Full of :Full with id :Number integer between 0 and 255\n")]);
            var type = set.HandleTypes.Single();
            var schema = set.Schema("Full").Bind();
            var full = GesValue.GesRecord("Full", ("text", GesValue.GesText(new string('x', max))));
            var buffer = new byte[schema.MaxByteCount];
            var expected = BaseOf(buffer.AsSpan(0, GesSchemaValues.Encode(schema, full, buffer)));
            Assert.AreEqual(expected, GesChangeBase.Of(type, full));
            Assert.AreEqual(expected, GesChangeBase.Of(type, full, "text"));
            var longer = GesValue.GesRecord("Full", ("text", GesValue.GesText(new string('x', max + 1))));
            Assert.IsNull(GesChangeBase.Of(type, longer));
            Assert.IsNull(GesChangeBase.Of(type, longer, "text"));
        }
    }

    // The buffer of an entry up to 8 KB comes from the pool and that of a place up to 512 bytes from the stack. Beside
    // other tests a collection may empty the pool in between, which would count as a buffer.
    [TestMethod]
    [DoNotParallelize]
    [TestCategory("Allocation")]
    public void ABaseAllocatesNoBuffer()
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("note.gess", "schema :Note as { text: :Text max 400, more: :List(:Text max 400) max 90 }\nhandle @Note of :Note with id :Number integer between 0 and 255\n")]);
        var type = set.HandleTypes.Single();
        var state = GesValue.GesRecord("Note", ("text", GesValue.GesText(new string('x', 80))), ("more", GesValue.GesList(Enumerable.Repeat(GesValue.GesText(new string('y', 80)), 80).ToArray())));
        for (var index = 0; index < 100; index++) Round();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 100; index++) Round();
        // Two bases of 48 bytes, each with what it was made from in 56 more, and nothing else.
        Assert.IsLessThanOrEqualTo(100L * 2 * (48 + 56), GC.GetAllocatedBytesForCurrentThread() - before);

        void Round()
        {
            Assert.IsNotNull(GesChangeBase.Of(type, state));
            Assert.IsNotNull(GesChangeBase.Of(type, state, "text"));
        }
    }

    private static GesChangeBase BaseOf(ReadOnlySpan<byte> encoding)
    {
        if (encoding.Length <= GesChangeBase.MaxBytes) return GesChangeBase.FromBytes(encoding);
        var hash = 14695981039346656037UL;
        foreach (var value in encoding) hash = (hash ^ value) * 1099511628211UL;
        return GesChangeBase.FromHash(hash);
    }
}
