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
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GesChangeBase.Of(Mover, Motion(0.5), "speed", -1));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeBase.Of(Mover, Motion(0.5), null, 1));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeBase.Of(Mover, GesValue.GesRecord("Other", ("speed", GesValue.GesFloat(0.5)))));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeBase.Of(Mover, GesValue.GesRecord("Motion", ("speed", GesValue.GesFloat(0.5)))));
        Assert.IsNotNull(GesChangeBase.Of(Mover, GesValue.GesRecord("Motion", ("speed", GesValue.GesFloat(0.5))), "speed"));
        Assert.AreSame(GesChangeBase.Absent, GesChangeBase.Of(Mover, default, "speed"));
    }
}
