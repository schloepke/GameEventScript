// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using Wire = GameEventScript.Tests.Generator.Visibility.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/visibility.gess: the party values of a network and the
// generated rule functions, which agree with the runtime's GesSchemaValues.IsVisible for every state and party value.
[TestClass]
public sealed class GesVisibilityGeneratedCodeTests
{
    private static GesBoundNetwork Network()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "visibility.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("visibility.gess", File.ReadAllText(fixture))).Network("Account").Bind();
    }

    // A record as the runtime reads it: written and read again, so that both sides see the quantized values.
    private static Wire.Profile Read(Wire.Profile profile)
    {
        var read = new Wire.Profile();
        read.Read(profile.ToBytes());
        return read;
    }

    private static Wire.Profile Profile(bool isPublic, long level = 10)
        => Read(new Wire.Profile { Name = "ann", Card = new Wire.ProfileCard { IsPublic = isPublic, Team = Wire.ProfileCard.TeamTag.Red }, Level = level });

    private static bool Runtime(GesBoundNetwork network, string store, GesValue state, GesHandle handle, in Wire.Account.Party party)
        => GesSchemaValues.IsVisible(network.FindStore(store)!, state, handle, party.ToGesValue());

    [TestMethod]
    public void ConstantsMatchTheBoundNetwork() => Assert.AreEqual(Wire.Account.Hash, Network().Hash);

    [TestMethod]
    public void PublicProfilesAreVisibleAndPrivateOnesOnlyToTheirOwner()
    {
        var network = Network();
        var ann = new Wire.ProfileHandle("ann", 3);
        var open = Profile(isPublic: true);
        var closed = Profile(isPublic: false);
        var parties = new (Wire.Account.Party Party, bool Public, bool Private, string What)[]
        {
            (default, true, false, "without a viewer: true or nothing is true, false or nothing hides"),
            (new Wire.Account.Party(viewer: new Wire.ProfileHandle("bob")), true, false, "another viewer"),
            (new Wire.Account.Party(viewer: new Wire.ProfileHandle("ann")), true, true, "the owner"),
            (new Wire.Account.Party(viewer: new Wire.ProfileHandle("ann", 9)), true, true, "the owner with another version"),
            (new Wire.Account.Party(admin: true), true, false, "a value the rule does not read")
        };
        foreach (var (party, visible, privateVisible, what) in parties)
        {
            Assert.AreEqual(visible, Wire.Account.IsProfileVisible(open, ann, party), what);
            Assert.AreEqual(privateVisible, Wire.Account.IsProfileVisible(closed, ann, party), what);
            Assert.AreEqual(visible, Runtime(network, "Profile", open.ToGesValue(), ann.ToHandle(), party), what);
            Assert.AreEqual(privateVisible, Runtime(network, "Profile", closed.ToGesValue(), ann.ToHandle(), party), what);
        }
    }

    [TestMethod]
    public void PartyValuesConvertToTheCheckedMap()
    {
        Assert.AreEqual(0, default(Wire.Account.Party).ToGesValue().AsMap()!.Length);
        var party = new Wire.Account.Party(new Wire.ProfileHandle("ann", 4), false, Wire.Account.Party.TeamTag.Green, Wire.Account.Party.RankTag.Admin, 42, 12.5, 0.25);
        var map = party.ToGesValue().AsMap()!;
        Assert.AreEqual(7, map.Length);
        Assert.AreEqual("green", map.Get("team")!.Value.TextValue);
        Assert.AreEqual(42, map.Get("level")!.Value.AsInteger());
        Assert.AreEqual(GesQuantityUnit.UnitMeter, map.Get("reach")!.Value.ValueUnit);
        // The runtime accepts every value: IsVisible checks them against their declared types.
        var network = Network();
        Assert.IsTrue(Runtime(network, "Profile", Profile(isPublic: true).ToGesValue(), new Wire.ProfileHandle("ann").ToHandle(), party));
    }

    [TestMethod]
    public void RuleFunctionsAgreeWithTheRuntime()
    {
        var network = Network();
        var random = new Random(17);
        var tested = new int[2];
        var rooted = new int[2];
        for (var round = 0; round < 3000; round++)
        {
            var party = RandomParty(random);
            var profile = new Wire.Profile
            {
                Name = "p" + round,
                Card = new Wire.ProfileCard { IsPublic = random.Next(3) == 0, Team = (Wire.ProfileCard.TeamTag)random.Next(2) },
                Level = random.Next(100),
                Reach = random.Next(201) * 0.5,
                Share = random.Next(101) / 100.0
            };
            if (random.Next(2) == 0)
            {
                profile.HasRank = true;
                profile.Rank = (Wire.Rank)random.Next(3);
            }

            for (var count = random.Next(5); count > 0; count--) profile.Scores.Add(random.Next(101));
            profile = Read(profile);
            var state = profile.ToGesValue();
            var owner = new Wire.ProfileHandle(random.Next(2) == 0 ? "ann" : "bob", random.Next(2) == 0 ? null : random.Next(10));
            var visible = Wire.Account.IsProfileVisible(profile, owner, party);
            Assert.AreEqual(Runtime(network, "Profile", state, owner.ToHandle(), party), visible, $"@Profile in round {round}");
            var member = new Wire.MemberHandle(random.Next(1000));
            visible = Wire.Account.IsMemberVisible(profile, member, party);
            Assert.AreEqual(Runtime(network, "Member", state, member.ToHandle(), party), visible, $"@Member in round {round}");
            tested[visible ? 1 : 0]++;

            var guild = new Wire.Guild { Ticks = random.Next(4) switch { 0 => long.MaxValue - random.Next(3), 1 => long.MinValue + random.Next(3), _ => random.Next(-5, 120) } };
            for (var count = random.Next(5); count > 0; count--) guild.Bonus.Add(random.Next(2) == 0 ? random.Next(-10, 10) : long.MaxValue - random.Next(3));
            var handle = new Wire.GuildHandle(random.Next(1000));
            visible = Wire.Account.IsGuildVisible(guild, handle, party);
            Assert.AreEqual(Runtime(network, "Guild", guild.ToGesValue(), handle.ToHandle(), party), visible, $"@Guild in round {round}");

            var quest = new Wire.Quest { Seat = new Wire.SeatHandle(Owner(random), random.Next(6)) };
            if (random.Next(2) == 0)
            {
                quest.HasRival = true;
                quest.Rival = new Wire.QuestHandle(new Wire.GuildHandle(random.Next(100)), random.Next(10));
            }

            if (random.Next(2) == 0)
            {
                quest.HasHelper = true;
                quest.Helper = new Wire.HandHandle(random.Next(2) == 0 ? "ann" : "bob");
            }

            for (var count = random.Next(5); count > 0; count--) quest.Bonus.Add(random.Next(-4, 5));
            state = quest.ToGesValue();
            var entry = new Wire.QuestHandle(new Wire.GuildHandle(random.Next(3)), random.Next(10));
            visible = Wire.Account.IsQuestVisible(quest, entry, party);
            Assert.AreEqual(Runtime(network, "Quest", state, entry.ToHandle(), party), visible, $"@Quest in round {round}");
            rooted[visible ? 1 : 0]++;
            var seat = new Wire.SeatHandle(Owner(random), random.Next(4) == 0 ? 999_999_999_999_999_999 - random.Next(3) : random.Next(10));
            visible = Wire.Account.IsSeatVisible(quest, seat, party);
            Assert.AreEqual(Runtime(network, "Seat", state, seat.ToHandle(), party), visible, $"@Seat in round {round}");
            rooted[visible ? 1 : 0]++;
            var hand = new Wire.Hand { Shared = random.Next(4) == 0 };
            var handHandle = new Wire.HandHandle(random.Next(2) == 0 ? "ann" : "bob", random.Next(10));
            visible = Wire.Account.IsHandVisible(hand, handHandle, party);
            Assert.AreEqual(Runtime(network, "Hand", hand.ToGesValue(), handHandle.ToHandle(), party), visible, $"@Hand in round {round}");
            Assert.AreEqual(hand.Shared || party.Viewer?.Id == handHandle.Id, visible, "The owner of the root sees its entry.");
        }

        Assert.IsTrue(rooted[0] > 100 && rooted[1] > 100, "The rooted entries are visible and hidden often enough to compare both.");

        Assert.IsTrue(tested[0] > 100 && tested[1] > 100, "The members are visible and hidden often enough to compare both.");
    }

    private static Wire.ProfileHandle Owner(Random random) => new Wire.ProfileHandle(random.Next(2) == 0 ? "ann" : "bob");

    // Party values with each value absent or present.
    private static Wire.Account.Party RandomParty(Random random)
    {
        bool Present() => random.Next(3) != 0;
        return new Wire.Account.Party(
            Present() ? new Wire.ProfileHandle(random.Next(2) == 0 ? "ann" : "bob", random.Next(2) == 0 ? null : random.Next(10)) : null,
            Present() ? random.Next(4) == 0 : null,
            Present() ? (Wire.Account.Party.TeamTag)random.Next(3) : null,
            Present() ? (Wire.Account.Party.RankTag)random.Next(3) : null,
            Present() ? random.Next(100) : null,
            Present() ? random.Next(201) * 0.5 : null,
            Present() ? random.Next(101) / 100.0 : null,
            Present() ? new Wire.GuildHandle(random.Next(3)) : null,
            Present() ? new Wire.QuestHandle(new Wire.GuildHandle(random.Next(3)), random.Next(10)) : null);
    }
}
