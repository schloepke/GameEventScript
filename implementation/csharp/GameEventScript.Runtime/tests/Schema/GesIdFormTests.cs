// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Schema;

/// <summary>Checks ids of several values beyond the shared corpus: that a text is accepted exactly when its value writes it
/// again, for random values and changed texts, the longest text of each form, and that the check allocates nothing.</summary>
[TestClass]
[DoNotParallelize]
public sealed class GesIdFormTests
{
    private const string Schemas = """
        schema :State as { n: :Number integer between 0 and 9 }
        schema :Query as {
          tags: :List(:Text max 6) max 4
          kinds: :List(:Tag(#west, #east, #north)) max 3 optional
          sizes: :List(:Number integer between -12 and 120) max 4 optional
          shares: :List(:Percentage between 0% and 100% step 0.5%) max 3 optional
          text: :Text max 8 optional
          price: :Number between -100 and 100 step 0.01 optional
          far: :Quantity(m) between 0m and 5km step 0.1m optional
          on: :Boolean default false
          page: :Number integer between 1 and 10000 default 1
        }
        handle @Page of :State with id :Query versioned by revision
        handle @Texts of :State with id :List(:Text max 6) max 4
        handle @Numbers of :State with id :List(:Number between -1 and 1 step 0.1) max 4
        handle @Note of :State attached to @Page with part :Number integer between 0 and 9
        handle @Seen of :State keyed by @Page
        handle @Number of :State with id :Number integer between 0 and 99
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("ids.gess", Schemas)]);

    private static GesHandleType Type(string name) => Set.HandleTypes.Single(type => type.Name == name);

    private static string RandomText(Random random, int max)
    {
        string[] pieces = ["a", "b", "\"", "\\", "\n", "\u001f", "\u007f", "é", "\uffee", "😀", " ", "/"];
        var text = new StringBuilder();
        for (var left = random.Next(max + 1); left > 0; left--)
        {
            var piece = pieces[random.Next(pieces.Length)];
            if (Encoding.UTF8.GetByteCount(text + piece) <= max) text.Append(piece);
        }

        return text.ToString();
    }

    private static GesValue RandomList(Random random, int max, Func<GesValue> element)
    {
        var items = new GesValue[random.Next(max + 1)];
        for (var index = 0; index < items.Length; index++) items[index] = random.Next(3) == 0 && index > 0 ? items[random.Next(index)] : element();
        return GesValue.GesList(items);
    }

    private static GesValue RandomId(Random random, string type)
    {
        if (type == "Texts") return RandomList(random, 4, () => GesValue.GesText(RandomText(random, 6)));
        if (type == "Numbers") return RandomList(random, 4, () => GesValue.GesFloat(random.NextDouble() * 2 - 1));
        var fields = new List<(string, GesValue)> { ("tags", RandomList(random, 4, () => GesValue.GesText(RandomText(random, 6)))) };
        if (random.Next(2) == 0) fields.Add(("kinds", RandomList(random, 3, () => GesValue.GesTag(new[] { "west", "east", "north" }[random.Next(3)]))));
        if (random.Next(2) == 0) fields.Add(("sizes", RandomList(random, 4, () => GesValue.GesInteger(random.Next(-12, 121)))));
        if (random.Next(2) == 0) fields.Add(("shares", RandomList(random, 3, () => GesValue.GesPercentage(random.NextDouble()))));
        if (random.Next(2) == 0) fields.Add(("text", GesValue.GesText(RandomText(random, 8))));
        if (random.Next(2) == 0) fields.Add(("price", GesValue.GesFloat(random.NextDouble() * 200 - 100)));
        if (random.Next(2) == 0) fields.Add(("far", GesValue.GesFloat(random.NextDouble() * 5000, GesQuantityUnit.UnitMeter)));
        if (random.Next(2) == 0) fields.Add(("on", GesValue.GesBoolean(random.Next(2) == 0)));
        if (random.Next(2) == 0) fields.Add(("page", GesValue.GesInteger(random.Next(1, 10001))));
        return GesValue.GesRecord("Query", fields.ToArray());
    }

    private static string Changed(Random random, string text)
    {
        var position = random.Next(text.Length);
        const string inserted = "\",[]{}:0159-.e \\ua";
        return random.Next(4) switch
        {
            0 => text.Remove(position, 1),
            1 => text.Insert(position, inserted[random.Next(inserted.Length)].ToString()),
            2 => text[..position] + inserted[random.Next(inserted.Length)] + text[(position + 1)..],
            _ => text[..position] + text[position..].Replace("1", "01", StringComparison.Ordinal)
        };
    }

    [TestMethod]
    public void ATextIsAcceptedExactlyWhenItsValueWritesItAgain()
    {
        var random = new Random(20261220);
        foreach (var name in new[] { "Page", "Texts", "Numbers" })
        {
            var type = Type(name);
            var form = type.IdForm!;
            var refused = 0;
            for (var round = 0; round < 3000; round++)
            {
                var handle = type.CreateHandle(RandomId(random, name));
                var text = handle.Id.AsText();
                Assert.IsTrue(form.Accepts(text), text);
                Assert.IsLessThanOrEqualTo(form.MaxLength, Encoding.UTF8.GetByteCount(text));
                Assert.AreEqual(handle, type.CreateHandle(type.IdValue(handle)));
                Assert.AreEqual(text, form.Spelling(text));

                var changed = Changed(random, text);
                if (GesText.GetInvalidUtf16Offset(changed) >= 0) continue;
                Assert.AreEqual(form.Spelling(changed) == changed, form.Accepts(changed), changed);
                if (!form.Accepts(changed)) refused++;
            }

            Assert.IsGreaterThan(1000, refused);
        }
    }

    [TestMethod]
    public void TheLongestTextIsReached()
    {
        var control = new string('\u0001', 5);
        var texts = GesValue.GesList(Enumerable.Range(1, 4).Select(index => GesValue.GesText(control + (char)(index + 1))).ToArray());
        Assert.AreEqual(Type("Texts").IdForm!.MaxLength, Type("Texts").CreateHandle(texts).Id.AsText().Length);
        var numbers = GesValue.GesList([GesValue.GesFloat(-0.9), GesValue.GesFloat(-0.8), GesValue.GesFloat(-0.7), GesValue.GesFloat(-0.6)]);
        Assert.AreEqual("[-0.9,-0.8,-0.7,-0.6]", Type("Numbers").CreateHandle(numbers).Id.AsText());
        Assert.AreEqual(21, Type("Numbers").IdForm!.MaxLength);
        Assert.IsTrue(Type("Numbers").Id!.Value.IsText);
        Assert.AreEqual(21, Type("Numbers").Id!.Value.MaxLength);
    }

    [TestMethod]
    public void HandlesAreMadeOfTheTypeThatHoldsTheId()
    {
        var page = Type("Page").CreateHandle(GesValue.GesMap(("tags", GesValue.GesList([]))));
        Assert.AreEqual(GesHandle.Create("Page", GesValue.GesText("{\"tags\":[],\"on\":false,\"page\":1}")), page);
        Assert.AreEqual(GesHandle.CreateKeyed("Seen", page), Type("Seen").CreateHandle(GesValue.GesMap(("tags", GesValue.GesList([])))));
        Assert.AreEqual(Type("Page").IdValue(page), Type("Note").IdValue(GesHandle.CreateAttached("Note", page, GesValue.GesInteger(3))));
        Assert.ThrowsExactly<ArgumentException>(() => Type("Note").CreateHandle(GesValue.GesMap(("tags", GesValue.GesList([])))));
        Assert.ThrowsExactly<ArgumentException>(() => Type("Page").IdValue(GesHandle.Create("Texts", GesValue.GesText("[]"))));
        Assert.ThrowsExactly<ArgumentException>(() => Type("Page").IdValue(GesHandle.Create("Page", GesValue.GesText("{}"))));
        Assert.ThrowsExactly<ArgumentNullException>(() => Type("Page").IdValue(null!));
        Assert.AreEqual(GesHandle.Create("Number", GesValue.GesInteger(7)), Type("Number").CreateHandle(GesValue.GesFloat(7)));
        Assert.AreEqual(GesValue.GesInteger(7), Type("Number").IdValue(GesHandle.Create("Number", GesValue.GesInteger(7))));
        Assert.ThrowsExactly<ArgumentException>(() => Type("Page").CreateHandle(GesValue.GesMap(("tags", GesValue.GesList([])), ("[]", GesValue.GesInteger(0)))));
        var refused = Assert.ThrowsExactly<ArgumentException>(() => Type("Page").CreateHandle(GesValue.GesMap(("tags", GesValue.GesList([])), ("page", GesValue.GesInteger(0)))));
        StringAssert.StartsWith(refused.Message, "The id of @Page does not take the value: 'page' lies outside its range.");
    }

    [TestMethod]
    public void AnOffStepNumberIsRoundedOnceAndReadExactly()
    {
        var handle = Type("Numbers").CreateHandle(GesValue.GesList([GesValue.GesFloat(0.1 + 0.2), GesValue.GesFloat(0.3)]));
        Assert.AreEqual("[0.3]", handle.Id.AsText());
        Assert.AreEqual(GesValue.GesList([GesValue.GesFloat(0.3)]), Type("Numbers").IdValue(handle));
        Assert.IsFalse(Type("Numbers").IdForm!.Accepts("[0.30000000000000004]"));
        Assert.AreEqual("[0.3]", Type("Numbers").IdForm!.Spelling("[0.30000000000000004]"));
        Assert.AreEqual("{\"tags\":[\"a\",\"b\"],\"on\":false,\"page\":1}", Type("Page").IdForm!.Spelling("{\"page\":null, \"tags\":[\"b\",\"a\"]}"));
    }

    [TestMethod]
    [TestCategory("Allocation")]
    public void CheckingAnIdAllocatesNothing()
    {
        var form = Type("Page").IdForm!;
        var random = new Random(7);
        var texts = new string[64];
        for (var index = 0; index < texts.Length; index++) texts[index] = Type("Page").CreateHandle(RandomId(random, "Page")).Id.AsText();
        for (var index = 0; index < 32; index++) texts[index] = Changed(random, texts[index]);
        var accepted = 0;
        void Round()
        {
            foreach (var text in texts)
                if (form.Accepts(text)) accepted++;
        }

        Round();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 200; index++) Round();
        Assert.AreEqual(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.IsGreaterThanOrEqualTo(32 * 201, accepted);
    }
}
