// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GameEventScriptMessage;

namespace GameEventScript.Tests.Native.Values;

// The native API of failures: creation, reads and the result of an extension. What scripts do with failures belongs to the
// conformance suites runtime/failures.md and runtime/failures-transactions.md. Mirrors the Swift tests (FailureValueTests).
[TestClass]
public sealed class GesFailureValueTests
{
    private const string LongTag = "aLongReasonOfAFailure";

    private static GesValue Details => GesValue.GesMap(["cell"], [GesValue.GesInteger(7)]);

    [TestMethod]
    [DataRow("noPath")]
    [DataRow(LongTag)]
    public void AFailureIsANothingWithAReason(string tag)
    {
        foreach (var value in new[] { GesValue.Failure(tag), GesValue.Failure(tag, Details), GesValue.Failure(new GesTagName(tag), Details) })
        {
            Assert.AreEqual(GesBytecodeTypeKind.Nothing, value.ValueKind);
            Assert.IsTrue(value.IsFailure);
            Assert.IsTrue(value.IsNothing);
            Assert.IsFalse(value.HasValue);
            Assert.AreEqual(tag, value.FailureTag);
            Assert.AreEqual("nothing", value.ToString());
            Assert.AreEqual(GesValue.GesNothing(), value);
            Assert.AreEqual(GesValue.GesNothing().GetHashCode(), value.GetHashCode());
            Assert.AreEqual(GesValue.Failure("other"), value);
        }

        Assert.IsTrue(GesValue.Failure(tag).FailureDetails.IsNothing);
        Assert.AreEqual(Details, GesValue.Failure(tag, Details).FailureDetails);
        var record = GesValue.GesRecord("Reason", ["a"], [GesValue.GesInteger(1)]);
        Assert.AreEqual(record, GesValue.Failure(tag, record).FailureDetails);
    }

    [TestMethod]
    public void OtherValuesAreNoFailures()
    {
        foreach (var value in new[] { GesValue.GesNothing(), GesValue.GesTag("noPath"), GesValue.GesText("noPath"), GesValue.GesInteger(3), Details })
        {
            Assert.IsFalse(value.IsFailure);
            Assert.IsNull(value.FailureTag);
            Assert.IsTrue(value.FailureDetails.IsNothing);
        }
    }

    [TestMethod]
    public void InvalidTagsAndDetailsAreRefused()
    {
        foreach (var tag in new[] { "", "NoPath", "#noPath", "no_path", "a b", null! }) Assert.ThrowsExactly<ArgumentException>(() => GesValue.Failure(tag));
        Assert.ThrowsExactly<ArgumentException>(() => GesValue.Failure(default(GesTagName)));
        foreach (var details in new[] { GesValue.GesInteger(1), GesValue.GesList([GesValue.GesInteger(1)]), GesValue.Failure("a") })
            if (!details.IsNothing) Assert.ThrowsExactly<ArgumentException>(() => GesValue.Failure("noPath", details));
        Assert.IsTrue(GesValue.Failure("noPath", GesValue.Failure("inner")).FailureDetails is { IsNothing: true, IsFailure: false });
    }

    [TestMethod]
    [TestCategory("Allocation")]
    public void AFailureWithoutDetailsAllocatesNothing()
    {
        var failures = 0;
        for (var warmup = 0; warmup < 2; warmup++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < 1000; index++)
                if (GesValue.Failure("noPath").IsFailure)
                    failures++;
            if (warmup == 1) Assert.AreEqual(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.AreEqual(2000, failures);
    }

    [TestMethod]
    public void AnExtensionGivesAFailure()
    {
        var host = GameEventScriptHost.CreateBuilder().WithExtensionRegistry(new Failing()).Build();
        host.Load(new GesProgramBuilder().WithSchemas(GesSchemaSet.Parse("extension :app { function path(_ value: :Number) → :Number | :Failure }")).WithImports(":app").AddScript("on Start() { let x be :app.path(1); emit Done(a: failure of x, b: failure details of x, c: failure of :app.path(2)) }").Compile());
        GameEventScriptMessage? seen = null;
        host.Subscribe("Done", ["a", "b", "c"], new Handler(message => seen = message));
        host.Start();
        Assert.IsTrue(host.Receive(Create("Start")));
        host.RunToCompletion();
        Assert.AreEqual(GesValue.GesTag("noPath"), seen!.Arguments[0]);
        Assert.AreEqual(Details, seen.Arguments[1]);
        Assert.AreEqual(GesValue.GesTag(LongTag), seen.Arguments[2]);
    }

    private sealed class Handler(Action<GameEventScriptMessage> receive) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => receive(message);
    }

    private sealed class Failing : IGesExtensionRegistry, IGesExtensionFunction
    {
        public IGesExtensionFunction? Resolve(GesExtensionReference reference) => this;

        public void Invoke(GesExtensionCall call)
        {
            Assert.ThrowsExactly<ArgumentException>(() => call.SetFailure("NoTag"));
            if (call.Arguments.ValueAt(0).AsInteger() == 1) call.SetFailure("noPath", Details);
            else call.SetFailure(LongTag);
        }
    }
}
