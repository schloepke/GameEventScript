// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Api;

// The words of tag names (GesNameWord), which must never show: values, names and message tags compare, order and hash as their
// texts do. The word vectors are the same in both ports (Swift TagNameTests), so both compute the same words. Portable
// behavior belongs to the conformance suite runtime/tag-names.md.
[TestClass]
public sealed class GesTagNameTests
{
    // Names of equal length that share the first ten and the last eleven characters, which are all their hash takes part in.
    private const string Colliding = "collidingtag1sharedending";
    private const string Collided = "collidingtag2sharedending";

    private static readonly (string Name, ulong Word)[] Vectors =
    [
        ("a", 0x0940000000000000),
        ("z", 0x0F80000000000000),
        ("a0", 0x0941000000000000),
        ("a9", 0x094A000000000000),
        ("aA", 0x094B000000000000),
        ("aZ", 0x0964000000000000),
        ("az", 0x097E000000000000),
        ("tracked", 0x0E36967BE9A00000),
        ("contactabc", 0x09F3CB8967E259A7),
        ("zzzzzzzzzz", 0x0FBEFBEFBEFBEFBE),
        ("contactabcd", 0xB759A97414D2575B),
        ("contactstatetracked", 0xF8A86E262DEBBF61),
        ("abcdefghij0123456789", 0xA87D96B68CB77A4C),
        ("aLongTagNameWithMoreThanTwentyCharacters9", 0xDD1921A6BCEFB0C3),
        (Colliding, 0xB1DA49A9B1247AF3),
        (Collided, 0xB1DA49A9B1247AF3)
    ];

    [TestMethod]
    public void WordsAreTheSameInEveryPort()
    {
        foreach (var (name, word) in Vectors)
        {
            Assert.IsTrue(GesNameWord.IsTag(name, out var actual), name);
            Assert.AreEqual(word, actual, name);
            Assert.AreEqual(name.Length <= GesNameWord.MaxLength, GesNameWord.IsPacked(actual), name);
        }
    }

    [TestMethod]
    public void OnlyTagNamesHaveAWord()
    {
        string[] texts = ["", "0", "A", "Tracked", "9a", "#a", "a b", "a_b", "a-b", "a/", "a:", "a@", "a[", "a`", "a{", "a\0", "é", "aé", "a\uD800", "ａ", "contactabcd ", "contactabcdé", "contactab_d", "Contactabcd", "contactabcdefg_"];
        foreach (var text in texts)
        {
            Assert.IsFalse(GesNameWord.IsTag(text, out var word), text);
            Assert.AreEqual(GesNameWord.None, word, text);
            Assert.AreEqual("text", Assert.ThrowsExactly<ArgumentException>(() => new GesTagName(text)).ParamName);
            Assert.ThrowsExactly<ArgumentException>(() => GesValue.GesTag(text));
        }

        Assert.ThrowsExactly<ArgumentException>(() => new GesTagName(null!));
        Assert.AreEqual(GesNameWord.None, GesNameWord.Pack(""));
        Assert.AreNotEqual(GesNameWord.None, GesNameWord.Pack("Sensed"));
        Assert.AreEqual(GesNameWord.None, GesNameWord.Pack("abcdefghijk"));
    }

    // Random names, many of them sharing a prefix or an ending, compare as their texts in every form.
    [TestMethod]
    public void ValuesCompareAsTheirTexts()
    {
        var random = new Random(4210);
        var names = Enumerable.Range(0, 400).Select(_ => RandomName(random)).Append(Colliding).Append(Collided).ToArray();
        var values = names.Select(name => GesValue.GesTag(Copy(name))).ToArray();
        var tagNames = names.Select(name => new GesTagName(Copy(name))).ToArray();
        for (var left = 0; left < names.Length; left++)
        {
            Assert.AreEqual(names[left], values[left].AsText());
            Assert.AreEqual(names[left], tagNames[left].Text);
            for (var right = 0; right < names.Length; right++)
            {
                var order = Math.Sign(string.CompareOrdinal(names[left], names[right]));
                var message = names[left] + " " + names[right];
                Assert.AreEqual(order == 0, values[left].Equals(values[right]), message);
                Assert.AreEqual(order == 0, tagNames[left] == tagNames[right], message);
                Assert.AreEqual(order, Math.Sign(tagNames[left].CompareTo(tagNames[right])), message);
                if (order != 0) continue;
                Assert.AreEqual(values[left].GetHashCode(), values[right].GetHashCode(), message);
                Assert.AreEqual(tagNames[left].GetHashCode(), tagNames[right].GetHashCode(), message);
            }
        }

        Assert.HasCount(names.Distinct(StringComparer.Ordinal).Count(), new HashSet<GesValue>(values));
        Assert.HasCount(names.Distinct(StringComparer.Ordinal).Count(), new HashSet<GesTagName>(tagNames));
    }

    [TestMethod]
    public void EqualHashesOfDifferentNamesDecideNothing()
    {
        var first = GesValue.GesTag(Colliding);
        var second = GesValue.GesTag(Collided);

        Assert.AreEqual(first.GetHashCode(), second.GetHashCode());
        Assert.IsFalse(first.Equals(second));
        Assert.AreNotEqual(new GesTagName(Colliding), new GesTagName(Collided));
        var tags = GesMessageTags.Create(Colliding, Collided, Colliding);
        CollectionAssert.AreEqual(new[] { Colliding, Collided }, tags.ToArray());
        CollectionAssert.AreEqual(new[] { Colliding, Collided }, GameEventScriptMessage.Create("Ping", null, [Colliding]).WithTags(Collided).Tags.ToArray());
        var message = GameEventScriptMessage.Create("Ping", null, [Colliding]);
        Assert.IsTrue(message.HasTag(Colliding));
        Assert.IsFalse(message.HasTag(Collided));
        Assert.IsFalse(message.HasTag(new GesTagName(Collided)));
        Assert.AreNotEqual(message, GameEventScriptMessage.Create("Ping", null, [Collided]));
    }

    [TestMethod]
    public void ATagAndItsTextAreDifferentValues()
    {
        foreach (var name in new[] { "alice", "contactstatetracked" })
        {
            Assert.IsFalse(GesValue.GesTag(name).Equals(GesValue.GesText(name)));
            Assert.IsFalse(GesValue.GesText(name).Equals(GesValue.GesTag(name)));
            Assert.HasCount(2, new HashSet<GesValue> { GesValue.GesTag(name), GesValue.GesText(name), GesValue.GesTag(Copy(name)) });
        }
    }

    [TestMethod]
    public void NamesServeWhereTheirTextDoes()
    {
        var shortName = new GesTagName("tracked");
        var longName = new GesTagName("contactstatetracked");

        Assert.AreEqual("#tracked", shortName.ToString());
        Assert.AreEqual(GesValue.GesTag("tracked"), GesValue.GesTag(shortName));
        Assert.AreEqual(GesValue.GesTag("contactstatetracked"), GesValue.GesTag(longName));
        var tags = GesMessageTags.Create(shortName, longName, new GesTagName("tracked"));
        CollectionAssert.AreEqual(new[] { "tracked", "contactstatetracked" }, tags.ToArray());
        Assert.AreEqual(GesMessageTags.Create("tracked", "contactstatetracked"), tags);
        var message = GameEventScriptMessage.Create("Ping").WithTags(tags);
        Assert.IsTrue(message.HasTag(shortName) && message.HasTag(longName));
        Assert.IsFalse(message.HasTag(new GesTagName("contactstatetracker")));
        CollectionAssert.AreEqual(new[] { "contactstatetracked", "tracked" }, new[] { shortName, longName }.Order().Select(name => name.Text).ToArray());
    }

    [TestMethod]
    public void TheDefaultNameIsNoTag()
    {
        var name = default(GesTagName);

        Assert.AreEqual("", name.Text);
        Assert.AreEqual("", name.ToString());
        Assert.AreEqual(name, default);
        Assert.IsLessThan(0, name.CompareTo(new GesTagName("a")));
        Assert.ThrowsExactly<ArgumentException>(() => GesValue.GesTag(name));
        Assert.IsFalse(GameEventScriptMessage.Create("Ping", null, ["a"]).HasTag(name));
        CollectionAssert.AreEqual(new[] { "a" }, GesMessageTags.Create(name, new GesTagName("a")).ToArray());
    }

    // More tags than any port keeps words for.
    [TestMethod]
    public void ManyTagsKeepTheirFirstOccurrence()
    {
        var random = new Random(77);
        for (var round = 0; round < 200; round++)
        {
            var given = Enumerable.Range(0, random.Next(12)).Select(_ => random.Next(3) == 0 ? "contactstate" + (char)('a' + random.Next(3)) : "t" + random.Next(6)).ToArray();
            var more = Enumerable.Range(0, random.Next(6)).Select(_ => "t" + random.Next(9)).ToArray();
            var tags = GesMessageTags.Create(given.Select((tag, index) => index % 3 == 0 ? " #" + tag : tag).ToArray());
            CollectionAssert.AreEqual(given.Distinct().ToArray(), tags.ToArray());
            var merged = GameEventScriptMessage.Create("Ping").WithTags(tags).WithTags(GesMessageTags.Create(more));
            CollectionAssert.AreEqual(given.Concat(more).Distinct().ToArray(), merged.Tags.ToArray());
            foreach (var tag in given.Concat(more).Append("t99")) Assert.AreEqual(merged.Tags.Contains(tag), merged.HasTag(new GesTagName(tag)), tag);
        }
    }

    // Names, values and tags are immutable, so threads share them without synchronization.
    [TestMethod]
    public void ThreadsShareNamesAndValues()
    {
        var names = new[] { "tracked", "contactstatetracked", Colliding, Collided };
        var values = names.Select(name => GesValue.GesTag(name)).ToArray();
        var tagNames = names.Select(name => new GesTagName(name)).ToArray();
        var tags = GesMessageTags.Create(names);
        var failures = 0;
        var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
        {
            for (var round = 0; round < 20_000; round++)
            {
                var index = round & 3;
                var copy = values[index];
                if (!copy.Equals(GesValue.GesTag(tagNames[index])) || copy.Equals(values[index ^ 1]) || !tags.Contains(names[index]) || copy.AsText().Length != names[index].Length) Interlocked.Increment(ref failures);
            }
        })).ToArray();
        foreach (var thread in threads) thread.Start();
        foreach (var thread in threads) thread.Join();
        Assert.AreEqual(0, failures);
    }

    private static string Copy(string text) => new(text.ToCharArray());

    private static string RandomName(Random random)
    {
        const string characters = "abcxyzABYZ0189";
        string[] starts = ["", "a", "contactab", "contactabc", "contactabcd", "collidingtag"];
        var name = starts[random.Next(starts.Length)];
        if (name.Length == 0) name = ((char)('a' + random.Next(26))).ToString();
        for (var count = random.Next(random.Next(3) == 0 ? 16 : 3); count > 0; count--) name += characters[random.Next(characters.Length)];
        return random.Next(4) == 0 ? name + "sharedending" : name;
    }
}
