// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Api;

// The C# details of checked tags and derived messages that the shared corpus (api/message-derivation.md) cannot observe: shared
// storage, lazy Record arguments that stay lazy, and the bytes the derivation saves over the checked constructors.
[TestClass]
public sealed class GesMessageDerivationTests
{
    private static readonly GesRecordShape ContactShape = new("Contact", ["label", "range"], [GesRecordFieldKind.Cached, GesRecordFieldKind.Plain]);

    [TestMethod]
    public void TagsAreCheckedOnceAndShared()
    {
        var tags = GesMessageTags.Create(" #radio", "urgent", "#radio", "");
        CollectionAssert.AreEqual(new[] { "radio", "urgent" }, tags.ToArray());
        Assert.AreEqual("#radio, #urgent", tags.ToString());
        Assert.AreEqual(GesMessageTags.Create("radio", "urgent"), tags);
        Assert.AreEqual(GesMessageTags.Create("radio", "urgent").GetHashCode(), tags.GetHashCode());
        Assert.AreNotEqual(GesMessageTags.Create("urgent", "radio"), tags);
        Assert.AreSame(GesMessageTags.Empty, GesMessageTags.Create((IEnumerable<string>?)null));
        Assert.AreSame(GesMessageTags.Empty, GesMessageTags.Create("", " # "));
        Assert.ThrowsExactly<ArgumentException>(() => GesMessageTags.Create("Radio"));
        Assert.ThrowsExactly<ArgumentException>(() => GesMessageTags.Create("#réady"));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => tags[2]);

        var message = GameEventScriptMessage.Create("Ping", [], ["b", "a"]);
        var taken = GesMessageTags.Of(message);
        CollectionAssert.AreEqual(new[] { "b", "a" }, taken.ToArray());
        Assert.AreSame(GesMessageTags.Empty, GesMessageTags.Of(GameEventScriptMessage.Create("Ping")));
        // A message without tags shares the checked tags; with tags of its own it merges them.
        Assert.AreSame(tags.List, GameEventScriptMessage.Create("Ping").WithTags(tags).Tags);
        Assert.AreSame(message.Tags, taken.List);
        Assert.AreSame(message, message.WithTags(GesMessageTags.Create("a")));
        Assert.AreSame(message, message.WithTags(GesMessageTags.Empty));
        Assert.AreEqual(message.WithTags("radio", "a", "urgent"), message.WithTags(GesMessageTags.Create("radio", "a", "urgent")));
        CollectionAssert.AreEqual(new[] { "b", "a", "radio", "urgent" }, message.WithTags(tags).Tags.ToArray());
        Assert.ThrowsExactly<ArgumentNullException>(() => message.WithTags((GesMessageTags)null!));
    }

    [TestMethod]
    public void ALeadingArgumentGivesTheOrdinaryMessage()
    {
        var contact = GesValue.GesRecord("Contact", ("label", GesValue.GesText("rock")), ("range", GesValue.GesFloat(8.25, GesQuantityUnit.UnitMeter)));
        var original = GameEventScriptMessage.Create("Sensed", [new("part", GesValue.GesText("nose")), new("contact", contact)], ["radar"]);
        var derived = original.WithLeadingArgument(" bot ", GesValue.GesInteger(7), GesMessageTags.Create("#part", "radar"));
        var ordinary = GameEventScriptMessage.Create("Sensed",
            [new("bot", GesValue.GesInteger(7)), new("part", GesValue.GesText("nose")), new("contact", contact)], ["radar", "part"]);
        AssertSame(ordinary, derived);
        Assert.AreEqual("Sensed(bot,part,contact)", derived.SignatureId);

        // Without tags the message keeps its own; positional labels may repeat, also in front of a message without arguments.
        AssertSame(GameEventScriptMessage.Create("Sensed", [new(null, GesValue.GesInteger(1)), new("part", GesValue.GesText("nose")), new("contact", contact)], ["radar"]),
            original.WithLeadingArgument(null, GesValue.GesInteger(1)));
        var positional = GameEventScriptMessage.Create("Pair", [new("_", GesValue.GesInteger(2))]).WithLeadingArgument("", GesValue.GesInteger(1));
        AssertSame(GameEventScriptMessage.Create("Pair", [new(null, GesValue.GesInteger(1)), new(null, GesValue.GesInteger(2))]), positional);
        AssertSame(GameEventScriptMessage.Create("Ping", [new("first", GesValue.GesBoolean(true))]), GameEventScriptMessage.Create("Ping").WithLeadingArgument("first", GesValue.GesBoolean(true)));

        Assert.ThrowsExactly<ArgumentException>(() => original.WithLeadingArgument("part", GesValue.GesInteger(1)));
        Assert.ThrowsExactly<ArgumentException>(() => original.WithLeadingArgument(" contact\t", GesValue.GesInteger(1)));
        Assert.ThrowsExactly<ArgumentException>(() => original.WithLeadingArgument("Bot", GesValue.GesInteger(1)));
        Assert.ThrowsExactly<ArgumentException>(() => original.WithLeadingArgument("\uD800", GesValue.GesInteger(1)));
        // The original is unchanged.
        AssertSame(GameEventScriptMessage.Create("Sensed", [new("part", GesValue.GesText("nose")), new("contact", contact)], ["radar"]), original);
    }

    [TestMethod]
    public void ASignatureWithCheckedTagsGivesTheOrdinaryMessage()
    {
        var signature = GesMessageSignature.Create("Sensed", ["part", "contact"]);
        var tags = GesMessageTags.Create("radar");
        var values = new[] { GesValue.GesText("nose"), GesValue.GesInteger(3) };
        var created = signature.CreateMessage(values, tags)!;
        values[1] = GesValue.GesInteger(4);
        AssertSame(GameEventScriptMessage.Create("Sensed", [new("part", GesValue.GesText("nose")), new("contact", GesValue.GesInteger(3))], ["radar"]), created);
        AssertSame(GameEventScriptMessage.Create("Sensed", [new("part", GesValue.GesText("nose")), new("contact", GesValue.GesInteger(4))]), signature.CreateMessage(values, null)!);
        AssertSame(GameEventScriptMessage.Create("Ready", [], ["radar"]), GesMessageSignature.Create("Ready", []).CreateMessage([], tags)!);
        Assert.IsNull(signature.CreateMessage([GesValue.GesInteger(1)], tags));
        Assert.IsNull(GesMessageSignature.Empty.CreateMessage([], tags));
        Assert.IsNull(GesMessageSignature.Create("undeliverable", []).CreateMessage([], tags));
        Assert.ThrowsExactly<ArgumentNullException>(() => signature.CreateMessage(null!, tags));
    }

    [TestMethod]
    public void LazyRecordArgumentsStayLazy()
    {
        var source = new CountingSource();
        var contact = GesValue.GesRecord(source);
        var signature = GesMessageSignature.Create("Sensed", ["part", "contact"]);
        var tags = GesMessageTags.Create("radar");
        var created = signature.CreateMessage([GesValue.GesText("nose"), contact], tags)!;
        var derived = created.WithLeadingArgument("bot", GesValue.GesInteger(7), GesMessageTags.Create("part")).WithTags(tags);
        CollectionAssert.AreEqual(new[] { 0, 0 }, source.Reads);
        Assert.AreSame(source, derived.Arguments[2].RecordSource);

        var eager = GesValue.GesRecord("Contact", ("label", GesValue.GesText("rock")), ("range", GesValue.GesInteger(8)));
        AssertSame(GameEventScriptMessage.Create("Sensed", [new("bot", GesValue.GesInteger(7)), new("part", GesValue.GesText("nose")), new("contact", eager)], ["radar", "part"]), derived);
    }

    // Per message, the bytes of a derivation and of a message from a held signature stay below their bounds and below the checked
    // constructors that build the same message.
    [TestMethod]
    [TestCategory("Allocation")]
    public void DerivedMessagesAllocateLessThanCheckedOnes()
    {
        const int rounds = 10_000;
        const double leadingBytes = 360;
        const double signatureBytes = 180;
        var contact = GesValue.GesRecord(new CountingSource());
        var part = GesValue.GesText("nose");
        var bot = GesValue.GesInteger(7);
        var signature = GesMessageSignature.Create("Sensed", ["part", "contact"]);
        var partTags = GesMessageTags.Create("part");
        var values = new[] { part, contact };
        var arguments = new GesMessageArgument[3];
        var sensed = signature.CreateMessage(values, null)!;
        string[] tagNames = ["part"];
        string[] noTags = [];

        var leading = PerMessage(rounds, () => sensed.WithLeadingArgument("bot", bot, partTags));
        var checkedLeading = PerMessage(rounds, () =>
        {
            arguments[0] = new GesMessageArgument("bot", bot);
            arguments[1] = new GesMessageArgument("part", part);
            arguments[2] = new GesMessageArgument("contact", contact);
            return GameEventScriptMessage.Create("Sensed", arguments, tagNames);
        });
        var held = PerMessage(rounds, () => signature.CreateMessage(values, GesMessageTags.Empty)!);
        var checkedHeld = PerMessage(rounds, () =>
        {
            var pair = new GesMessageArgument[2];
            pair[0] = new GesMessageArgument("part", part);
            pair[1] = new GesMessageArgument("contact", contact);
            return GameEventScriptMessage.Create("Sensed", pair, noTags);
        });
        Console.WriteLine($"WithLeadingArgument {leading:0.0} bytes (checked Create {checkedLeading:0.0}); CreateMessage {held:0.0} bytes (checked Create {checkedHeld:0.0})");
        Assert.IsLessThanOrEqualTo(leadingBytes, leading);
        Assert.IsLessThanOrEqualTo(signatureBytes, held);
        Assert.IsLessThan(checkedLeading, leading);
        Assert.IsLessThan(checkedHeld, held);
    }

    private static double PerMessage(int rounds, Func<GameEventScriptMessage> build)
    {
        for (var round = 0; round < 1_000; round++) _ = build();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < rounds; round++) _ = build();
        return (GC.GetAllocatedBytesForCurrentThread() - before) / (double)rounds;
    }

    private static void AssertSame(GameEventScriptMessage expected, GameEventScriptMessage actual)
    {
        Assert.AreEqual(expected, actual);
        Assert.AreEqual(expected.GetHashCode(), actual.GetHashCode());
        Assert.AreEqual(expected.SignatureId, actual.SignatureId);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        Assert.AreEqual(expected.ToJson(), actual.ToJson());
        Assert.AreEqual(expected, GameEventScriptMessage.FromJson(actual.ToJson()));
        CollectionAssert.AreEqual(expected.Tags.ToArray(), actual.Tags.ToArray());
        CollectionAssert.AreEqual(expected.Arguments.SignatureLabels.ToArray(), actual.Arguments.SignatureLabels.ToArray());
    }

    // label: "rock", range: 8; counts the reads of each field.
    private sealed class CountingSource : IGesRecordSource
    {
        public int[] Reads { get; } = new int[2];

        public GesRecordShape Shape => ContactShape;

        public int PresentFieldCount => 2;

        public GesValue Field(int index)
        {
            Reads[index]++;
            return index == 0 ? GesValue.GesText("rock") : GesValue.GesInteger(8);
        }
    }
}
