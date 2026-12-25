// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Tests.Native.Api;

[TestClass]
public sealed class GameEventScriptReferenceImmutabilityTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExtensionLabelsRemainConsistentWithTheirSignature(bool enumerableOnly)
    {
        var input = new[] { "first", "second" };
        var reference = new GesExtensionReference("test", "combine", enumerableOnly ? input.Select(label => label) : input);
        input[0] = "changed";

        CollectionMutationProbe.ReplaceFirstIfWritable(reference.ArgumentLabels, "changed");

        CollectionAssert.AreEqual(new[] { "first", "second" }, reference.ArgumentLabels.ToArray());
        Assert.AreEqual("test.combine(first,second)", reference.SignatureId);
        Assert.AreEqual(reference.SignatureId, new GesExtensionReference(reference.ExtensionName, reference.FunctionName, reference.ArgumentLabels).SignatureId);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ConstructorLabelsRemainConsistentWithTheirSignature(bool enumerableOnly)
    {
        var input = new[] { "first", "second" };
        var reference = new GesExternalTypeConstructorReference("Sample", enumerableOnly ? input.Select(label => label) : input);
        input[0] = "changed";

        CollectionMutationProbe.ReplaceFirstIfWritable(reference.ArgumentLabels, "changed");

        CollectionAssert.AreEqual(new[] { "first", "second" }, reference.ArgumentLabels.ToArray());
        Assert.AreEqual("Sample(first,second)", reference.SignatureId);
        Assert.AreEqual(reference.SignatureId, GesExternalTypeConstructorReference.CreateSignatureId(reference.TypeName, reference.ArgumentLabels));
    }

    [TestMethod]
    public void ExtensionNamespacesHaveOneOrMoreSegments()
    {
        var nested = new GesExtensionReference("navigation.core", "distance", ["from"]);
        Assert.AreEqual("navigation.core", nested.ExtensionName);
        Assert.AreEqual("distance", nested.FunctionName);
        Assert.AreEqual("navigation.core.distance(from)", nested.SignatureId);
        Assert.AreEqual(nested.SignatureId, new GesExtensionReference(" navigation.core ", "distance", ["from"]).SignatureId);
        foreach (var name in new[] { "", ".", "a.", ".a", "a..b", "a.B", "a.b_1", "a. b", "a.1" })
            Assert.ThrowsExactly<ArgumentException>(() => new GesExtensionReference(name, "distance", []), name);
        Assert.ThrowsExactly<ArgumentException>(() => new GesExtensionReference("navigation", "core.distance", []));
    }

    [TestMethod]
    public void TheHostLibraryKeepsEveryNamespaceBelowHost()
    {
        var asked = new List<string>();
        var registry = GesHostLibrary.Extensions(new RecordingRegistry(asked));
        Assert.IsNotNull(registry.Resolve(new GesExtensionReference("host", "storage", [])));
        Assert.IsNull(registry.Resolve(new GesExtensionReference("host.time", "now", [])));
        Assert.IsNull(registry.Resolve(new GesExtensionReference("host.host", "storage", [])));
        Assert.IsNull(registry.Resolve(new GesExtensionReference("hosted.time", "now", [])));
        Assert.IsNull(registry.Resolve(new GesExtensionReference("app.host", "now", [])));
        CollectionAssert.AreEqual(new[] { "hosted.time", "app.host" }, asked);
    }

    private sealed class RecordingRegistry(List<string> asked) : IGesExtensionRegistry
    {
        public IGesExtensionFunction? Resolve(GesExtensionReference reference)
        {
            asked.Add(reference.ExtensionName);
            return null;
        }
    }
}
