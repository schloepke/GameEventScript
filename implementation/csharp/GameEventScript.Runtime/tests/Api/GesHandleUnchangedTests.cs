// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Api;

// A native caller passes the version it holds and reads whether the resolver answered unchanged
// (specs/HostRuntime.md#unchanged-answers). Markdown Conformance covers the host's reads; these tests keep the native call.
[TestClass]
public sealed class GesHandleUnchangedTests
{
    private const string Schemas = "schema :DroneState as { altitude: :Number integer between 0 and 1000 }\n"
        + "handle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\n"
        + "handle @Plain of :DroneState with id :Number integer between 0 and 255\n";

    private static GesHandleType Type(string name) => GesSchemaSet.Parse([new GesSchemaSource("drones.gess", Schemas)]).HandleTypes.Single(type => type.Name == name);

    [TestMethod]
    public void AResolverAnswersUnchangedForTheHeldVersion()
    {
        var resolver = new Revisions(4);
        var held = new GesHandleResolveCall(GesHandle.Create("Drone", GesValue.GesInteger(7)), Type("Drone"), heldVersion: GesValue.GesInteger(4));
        Assert.AreEqual(GesValue.GesInteger(4), held.HeldVersion);
        ((IGesHandleResolver)resolver).Resolve(held);
        Assert.IsTrue(held.Unchanged);
        Assert.IsNull(held.Model);

        var stale = new GesHandleResolveCall(GesHandle.Create("Drone", GesValue.GesInteger(7)), Type("Drone"), heldVersion: GesValue.GesInteger(3));
        ((IGesHandleResolver)resolver).Resolve(stale);
        Assert.IsFalse(stale.Unchanged);

        var first = new GesHandleResolveCall(GesHandle.Create("Drone", GesValue.GesInteger(7)), Type("Drone"));
        Assert.IsTrue(first.HeldVersion.IsNothing);
        ((IGesHandleResolver)resolver).Resolve(first);
        Assert.IsFalse(first.Unchanged);
    }

    [TestMethod]
    public void ATypeWithoutVersionsHoldsNoVersion()
    {
        var call = new GesHandleResolveCall(GesHandle.Create("Plain", GesValue.GesInteger(7)), Type("Plain"), heldVersion: GesValue.GesInteger(4));
        Assert.IsTrue(call.HeldVersion.IsNothing);
    }

    [TestMethod]
    public void ATypeWithoutVersionsRejectsAVersionAtTheCall()
    {
        var call = new GesHandleResolveCall(GesHandle.Create("Plain", GesValue.GesInteger(7)), Type("Plain"));
        var state = GesValue.GesRecord("DroneState", ("altitude", GesValue.GesInteger(120)));
        var rejected = Assert.ThrowsExactly<ArgumentException>(() => call.SetState(state, GesValue.GesInteger(4)));
        StringAssert.StartsWith(rejected.Message, "@Plain has no version.");
        Assert.AreEqual("version", rejected.ParamName);
        Assert.ThrowsExactly<ArgumentException>(() => call.SetDocument(":Schema(:DroneState)\naltitude: 120\n", GesValue.GesInteger(4)));
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.None, call.Answer);
        call.SetState(state, default);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, call.Answer);
    }

    // Answers unchanged while the held version is the current revision, else the state with that revision.
    private sealed class Revisions(long revision) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call)
        {
            if (call.HeldVersion.ValueKind == GesBytecodeTypeKind.Integer && call.HeldVersion.AsInteger() == revision) call.SetUnchanged();
            else call.SetState(GesValue.GesRecord("DroneState", ("altitude", GesValue.GesInteger(120))), GesValue.GesInteger(revision));
        }
    }
}
