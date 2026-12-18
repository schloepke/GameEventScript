// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GameEventScriptMessage;

namespace GameEventScript.Tests.Native.Values;

// The C# details of lazy Records that the value-based corpus cannot observe: which fields a source is asked for and how
// often, the validation of shapes and sources, and that a field read neither builds the map nor reads other fields.
[TestClass]
public sealed class GesLazyRecordTests
{
    private static readonly GesRecordShape Shape = new("Contact", ["label", "range", "target", "trail"],
        [GesRecordFieldKind.Cached, GesRecordFieldKind.Plain, GesRecordFieldKind.Handle, GesRecordFieldKind.Nested]);

    [TestMethod]
    public void ShapesRejectInvalidDeclarations()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => new GesRecordShape(null!, [], []));
        Assert.ThrowsExactly<ArgumentException>(() => new GesRecordShape("Contact", ["a", "a"], [GesRecordFieldKind.Plain, GesRecordFieldKind.Plain]));
        Assert.ThrowsExactly<ArgumentException>(() => new GesRecordShape("Contact", ["a"], []));
        Assert.ThrowsExactly<ArgumentException>(() => new GesRecordShape("Contact", ["a"], [(GesRecordFieldKind)7]));
        Assert.ThrowsExactly<ArgumentException>(() => new GesRecordShape("Contact", ["\uD800"], [GesRecordFieldKind.Plain]));
        Assert.AreEqual(2, Shape.IndexOf("target"));
        Assert.AreEqual(-1, Shape.IndexOf("missing"));
        Assert.AreEqual(4, Shape.FieldCount);
    }

    [TestMethod]
    public void CreationReadsOnlyHandleAndNestedFields()
    {
        var source = new CountingSource();
        var value = GesValue.GesRecord(source);
        CollectionAssert.AreEqual(new[] { 0, 0, 1, 1 }, source.Reads);
        Assert.AreSame(source, value.RecordSource);
        Assert.AreEqual(3, value.Length);
        CollectionAssert.AreEqual(new[] { 0, 0, 1, 1 }, source.Reads);
    }

    [TestMethod]
    public void CachedAndNestedFieldsAreReadOncePlainAndHandleFieldsOnEachRead()
    {
        var source = new CountingSource();
        var value = GesValue.GesRecord(source);
        for (var round = 0; round < 3; round++)
        {
            Assert.AreEqual(GesValue.GesText("rock"), value["label"]);
            Assert.IsTrue(value["range"].IsNothing);
            Assert.AreEqual(GesBytecodeTypeKind.Handle, value["target"].ValueKind);
            Assert.AreEqual(1, value["trail"].Length);
        }

        CollectionAssert.AreEqual(new[] { 1, 3, 4, 1 }, source.Reads);
    }

    [TestMethod]
    public void ScriptFieldReadsDoNotBuildTheRecord()
    {
        var source = new CountingSource();
        var host = Host("on Seen(contact) { emit Out(label: contact.label, again: contact.label, other: contact.missing) }");
        host.Receive(Create("Seen", [new GesMessageArgument("contact", GesValue.GesRecord(source))]));
        host.RunToCompletion();
        // The handle field is read at creation and once more by the ref scan of Receive.
        CollectionAssert.AreEqual(new[] { 1, 0, 2, 1 }, source.Reads);
    }

    [TestMethod]
    public void WholeRecordUsesBuildTheMapOnce()
    {
        var source = new CountingSource();
        var value = GesValue.GesRecord(source);
        var eager = GesValue.GesRecord("Contact", ("label", GesValue.GesText("rock")), ("target", GesValue.GesHandle(GesHandle.Create("Target", GesValue.GesInteger(7)))),
            ("trail", GesValue.GesList([GesValue.GesInteger(1)])));
        Assert.AreEqual(eager, value);
        Assert.AreEqual(eager.GetHashCode(), value.GetHashCode());
        Assert.AreEqual(eager.ToString(), value.ToString());
        Assert.AreEqual(eager.ToJson(), value.ToJson());
        CollectionAssert.AreEqual(new[] { 1, 1, 2, 1 }, source.Reads);
    }

    [TestMethod]
    public void AnInconsistentSourceFailsWhenTheRecordIsBuilt()
    {
        var miscounted = GesValue.GesRecord(new CountingSource(present: 2));
        Assert.ThrowsExactly<InvalidOperationException>(() => miscounted.GetHashCode());
        var misdeclared = GesValue.GesRecord(new MisdeclaredSource());
        Assert.ThrowsExactly<InvalidOperationException>(() => misdeclared.ToString());
        Assert.ThrowsExactly<ArgumentException>(() => GesValue.GesRecord(new CountingSource(present: 5)));
    }

    [TestMethod]
    public void ANestedLazyRecordSharedByTwoRecordsChargesTheDeliveredOne()
    {
        // The instructions of `Show` fit a budget of 5 with an eager child; building the four declared fields of a lazy
        // child exceeds it.
        const string Script = "on Show(squad) { emit Out(text: squad.leader as :Text) }";
        var eager = Host(Script, maxExecutionSteps: 5);
        eager.Receive(Create("Show", [new GesMessageArgument("squad", Squad(GesValue.GesRecord("Contact", ("label", GesValue.GesText("rock")))))]));
        Assert.AreEqual(GesExecutionState.Completed, eager.RunToCompletion().State);

        var unshared = Host(Script, maxExecutionSteps: 5);
        unshared.Receive(Create("Show", [new GesMessageArgument("squad", Squad(GesValue.GesRecord(new CountingSource())))]));
        Assert.AreEqual(GesExecutionState.RuntimeLimitReached, unshared.RunToCompletion().State);

        var child = GesValue.GesRecord(new CountingSource());
        _ = Squad(child);
        var shared = Host(Script, maxExecutionSteps: 5);
        shared.Receive(Create("Show", [new GesMessageArgument("squad", Squad(child))]));
        Assert.AreEqual(GesExecutionState.RuntimeLimitReached, shared.RunToCompletion().State);
    }

    private static readonly GesRecordShape SquadShape = new("Squad", ["leader"], [GesRecordFieldKind.Nested]);

    private static GesValue Squad(GesValue leader) => GesValue.GesRecord(new SquadSource(leader));

    private sealed class SquadSource(GesValue leader) : IGesRecordSource
    {
        public GesRecordShape Shape => SquadShape;

        public int PresentFieldCount => 1;

        public GesValue Field(int index) => leader;
    }

    private static GameEventScriptHost Host(string source, int maxExecutionSteps = 0)
    {
        var program = new GesProgramBuilder().AddScript("module main\n" + source).Compile();
        var builder = GameEventScriptHost.CreateBuilder();
        if (maxExecutionSteps > 0) builder.WithRuntimeLimits(new GesRuntimeLimits { MaxExecutionSteps = maxExecutionSteps });
        var host = builder.Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return host;
    }

    // label: "rock", range: absent, target: a handle, trail: a List; counts the reads of each field.
    private sealed class CountingSource(int present = 3) : IGesRecordSource
    {
        public int[] Reads { get; } = new int[4];

        public GesRecordShape Shape => GesLazyRecordTests.Shape;

        public int PresentFieldCount => present;

        public GesValue Field(int index)
        {
            Reads[index]++;
            return index switch
            {
                0 => GesValue.GesText("rock"),
                2 => GesValue.GesHandle(GesHandle.Create("Target", GesValue.GesInteger(7))),
                3 => GesValue.GesList([GesValue.GesInteger(1)]),
                _ => default,
            };
        }
    }

    // Declares a List field as Plain, which a full map rejects.
    private sealed class MisdeclaredSource : IGesRecordSource
    {
        public GesRecordShape Shape { get; } = new("Contact", ["trail"], [GesRecordFieldKind.Plain]);

        public int PresentFieldCount => 1;

        public GesValue Field(int index) => GesValue.GesList([GesValue.GesInteger(1)]);
    }
}
