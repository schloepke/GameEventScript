// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.CSharpBridge;
using static GameEventScript.Api.GameEventScriptMessage;

namespace GameEventScript.Tests.Native.Runtime;

// The C# details of the registry check, whose rules the shared corpus owns (api/extension-check.md): the default interface
// member, thrown exceptions, and that neither a load nor a call reads the list.
[TestClass]
public sealed class GesExtensionCheckTests
{
    private static readonly GesSchemaSet Schemas = GesSchemaSet.Parse("extension :app {\n  function keep(_ value: :Number) → :Number\n  function size() → :Number\n}");

    [TestMethod]
    public void ARegistryWithoutTheListCannotListAlsoBehindTheLibraries()
    {
        IGesExtensionRegistry registry = new HandwrittenRegistry();
        Assert.IsNull(registry.References);
        foreach (var checkedRegistry in new[] { registry, GesHostLibrary.Extensions(registry), GesGeometryLibrary.Extensions(registry), GesHostLibrary.Extensions(GesGeometryLibrary.Extensions(registry)) })
        {
            Assert.IsNull(checkedRegistry.References);
            var issue = Schemas.CheckExtensions(checkedRegistry).Single();
            Assert.AreEqual(GesExtensionIssueKind.Missing, issue.Kind);
            Assert.AreSame(Schemas.Extensions[1].Reference, issue.Reference);
        }

        Assert.IsEmpty(GesHostLibrary.Extensions().References!);
        Assert.IsEmpty(GesGeometryLibrary.Extensions().References!);
    }

    [TestMethod]
    public void TheRegistryOfAHostWithoutExtensionsListsNone()
    {
        IReadOnlyList<GesExtensionReference>? listed = null;
        var host = GameEventScriptHost.CreateBuilder().Build().StartForTest();
        host.Subscribe("Start", [], (_, context) => listed = context.ExtensionRegistry.References);
        Assert.IsTrue(host.Receive(Create("Start")));
        host.RunToCompletion();
        Assert.IsEmpty(listed!);
    }

    [TestMethod]
    public void NullArgumentsAndRegistryFailuresAreThrown()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => Schemas.CheckExtensions(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => Schemas.CheckExtensions(new HandwrittenRegistry(), null!));
        Assert.ThrowsExactly<ArgumentException>(() => Schemas.CheckExtensions(new HandwrittenRegistry(), "app", null!));
        Assert.ThrowsExactly<NotSupportedException>(() => Schemas.CheckExtensions(new UnlistableRegistry()));
    }

    [TestMethod]
    public void NeitherALoadNorACallReadsTheList()
    {
        var program = new GesProgramBuilder().WithSchemas(GesSchemaSet.Parse("extension :app { function keep(_ value: :Number) → :Number }")).WithImports(":app").AddScript("on Start() { emit Done(value: :app.keep(7)) }").Compile();
        var host = GameEventScriptHost.CreateBuilder().WithExtensionRegistry(GesHostLibrary.Extensions(GesGeometryLibrary.Extensions(new UnlistableRegistry()))).Build().StartForTest();
        host.Load(program);
        Assert.IsTrue(host.Receive(Create("Start")));
        Assert.AreEqual(GesExecutionState.Completed, host.RunToCompletion().State);
    }

    // As written before the list existed.
    private sealed class HandwrittenRegistry : IGesExtensionRegistry, IGesExtensionFunction
    {
        public IGesExtensionFunction? Resolve(GesExtensionReference reference) => reference.SignatureId == "app.keep(_)" ? this : null;

        public void Invoke(GesExtensionCall call) => call.SetValue(call.Arguments[0]);
    }

    private sealed class UnlistableRegistry : IGesExtensionRegistry, IGesExtensionFunction
    {
        public IReadOnlyList<GesExtensionReference>? References => throw new NotSupportedException();

        public IGesExtensionFunction? Resolve(GesExtensionReference reference) => this;

        public void Invoke(GesExtensionCall call) => call.SetValue(call.Arguments[0]);
    }
}
