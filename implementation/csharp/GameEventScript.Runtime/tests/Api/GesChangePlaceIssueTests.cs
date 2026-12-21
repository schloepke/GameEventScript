// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Api;

// Issues at places (specs/HostRuntime.md#issues-at-places). Markdown Conformance (runtime.change-request-handlers and
// runtime.change-requests) owns the mapping; these tests keep the native argument checks and the operations that name no entry.
[TestClass]
public sealed class GesChangePlaceIssueTests
{
    private static GesHandle Entry(long id) => GesHandle.Create("Profile", GesValue.GesInteger(id));

    private static GesChangeOperation Set(long id, string? path) => new(GesChangeVerb.Set, "Profile", Entry(id), path, GesValue.GesInteger(1));

    [TestMethod]
    public void ArgumentsAreChecked()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => new GesChangePlaceIssue(null!));
        Assert.ThrowsExactly<ArgumentException>(() => new GesChangePlaceIssue(Entry(1), "card..bio"));
        Assert.ThrowsExactly<ArgumentException>(() => new GesChangePlaceIssue(Entry(1), "steps[0]"));
        Assert.ThrowsExactly<ArgumentException>(() => new GesChangePlaceIssue(Entry(1), "level", "#full"));
        var issue = new GesChangePlaceIssue(Entry(1), "steps[2].name", "empty");
        Assert.AreEqual("steps[2].name", issue.Path);
        Assert.AreEqual("empty", issue.Detail);
        Assert.AreEqual(issue, new GesChangePlaceIssue(Entry(1), "steps[2].name", "empty"));

        var request = new GesChangeRequest(2, 1, [Set(1, "level")]);
        Assert.ThrowsExactly<ArgumentNullException>(() => request.IssuesAt(null!));
        Assert.ThrowsExactly<ArgumentException>(() => request.IssuesAt([default]));
        Assert.ThrowsExactly<ArgumentException>(() => request.IssuesAt([new GesChangePlaceIssue(Entry(2), "level")]));
    }

    [TestMethod]
    public void ARemovalOfTheWholeTypeContainsEveryPlace()
    {
        var request = new GesChangeRequest(2, 1, [Set(1, "level"), new GesChangeOperation(GesChangeVerb.RemoveAll, "Profile", null, null, default), Set(2, "card.bio")]);

        var issues = request.IssuesAt([new GesChangePlaceIssue(Entry(1), "card.bio", "bad"), new GesChangePlaceIssue(Entry(2), "level", "low")]);

        // The second issue concerns only the removal, which keeps the first; the unrelated `card.bio` takes none.
        CollectionAssert.AreEqual(new[] { new GesChangeIssue(1, "bad") }, issues.ToArray());
    }
}
