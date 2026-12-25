// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Api;

// The public change check (specs/HostRuntime.md#change-checks). Markdown Conformance (runtime.change-checks) owns its
// outcomes; these tests keep the direct call of the recipe, that host and check decide alike, and the native argument
// checks.
[TestClass]
public sealed class GesChangeCheckTests
{
    private const string Schemas = "schema :Motion as { speed: :Number between -1 and 1, turn: :Number between -1 and 1 }\n"
        + "handle @Mover of :Motion with id :Number integer between 0 and 255\n"
        + "handle @Drone of :Motion with id :Number integer between 0 and 255\n";

    private static readonly GesSchemaSet Types = GesSchemaSet.Parse([new GesSchemaSource("motion.gess", Schemas)]);

    private static GesHandleType Mover => Types.HandleTypes.Single(type => type.Name == "Mover");

    private static GesValue Motion(double speed) => GesValue.GesRecord("Motion", ("speed", GesValue.GesFloat(speed)), ("turn", GesValue.GesFloat(0.5)));

    private static GesHandle Entry(long id) => GesHandle.Create("Mover", GesValue.GesInteger(id));

    private static GesChangeRequest Set(long transaction, double speed, GesChangeBase? @base, string type = "Mover")
        => new(2, transaction, [new GesChangeOperation(GesChangeVerb.Set, type, GesHandle.Create(type, GesValue.GesInteger(1)), "speed", GesValue.GesFloat(speed), @base)]);

    [TestMethod]
    public void CheckProposesWithoutChangingTheOwnersState()
    {
        var movers = new Movers { [Entry(1)] = Motion(0.5) };
        var reader = new Reader(Mover, movers);
        var read = GesChangeBase.Of(Mover, Motion(0.5), "speed");

        var result = GesChangeCheck.Check(Set(1, 0.25, read), reader);

        Assert.IsTrue(result.Accepted);
        Assert.HasCount(1, result.Changes);
        Assert.AreEqual(Entry(1), result.Changes[0].Entry);
        Assert.IsTrue(result.Changes[0].Current.EqualsValue(Motion(0.5)));
        Assert.IsTrue(result.Changes[0].Proposed.EqualsValue(Motion(0.25)));
        CollectionAssert.AreEqual(new[] { "speed" }, result.Changes[0].Fields.ToArray());
        Assert.IsTrue(movers[Entry(1)].EqualsValue(Motion(0.5)));

        // The embedding applies the accepted proposal itself; the base the writer read is stale from then on.
        movers[Entry(1)] = result.Changes[0].Proposed;
        Assert.AreEqual(GesTransactionReason.Conflict, GesChangeCheck.Check(Set(2, 0.75, read), reader).Reason);
    }

    [TestMethod]
    public void HostAndCheckDecideAlike()
    {
        var movers = new Movers { [Entry(1)] = Motion(0.5) };
        var reader = new Reader(Mover, movers);
        var participant = new RefusingParticipant();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(Mover, movers).WithChangeParticipant("Mover", participant).Build();
        host.Start();
        var sink = new Answers();
        GesChangeRequest[] requests =
        [
            Set(1, 0.25, GesChangeBase.Of(Mover, Motion(0.5), "speed")),
            Set(2, 0.25, GesChangeBase.Of(Mover, Motion(0.75), "speed")),
            Set(3, 0.5, GesChangeBase.Of(Mover, Motion(0.75), "speed")),
            Set(4, 2, null),
            Set(5, 0.25, null, "Drone"),
        ];
        foreach (var request in requests)
        {
            var check = GesChangeCheck.Check(request, reader);
            host.SubmitChangeRequest(request, sink);
            host.ExecuteFrame(1000);
            var answer = sink.Last!;
            if (check.Accepted && check.Changes.Count > 0)
            {
                // The host proposes what the check accepts; the participant refuses it.
                Assert.AreEqual(GesTransactionReason.Refused, answer.Reason);
                var proposed = participant.Last!.Changes;
                Assert.HasCount(check.Changes.Count, proposed);
                for (var index = 0; index < proposed.Count; index++)
                {
                    Assert.AreEqual(proposed[index].Entry, check.Changes[index].Entry);
                    Assert.IsTrue(proposed[index].Current.EqualsValue(check.Changes[index].Current));
                    Assert.IsTrue(proposed[index].Proposed.EqualsValue(check.Changes[index].Proposed));
                    CollectionAssert.AreEqual(proposed[index].Fields.ToArray(), check.Changes[index].Fields.ToArray());
                }
            }
            else
            {
                Assert.AreEqual(check.Reason, answer.Reason, $"transaction {request.Transaction}");
                CollectionAssert.AreEqual(check.Issues.ToArray(), answer.Issues.ToArray(), $"transaction {request.Transaction}");
            }
        }

        CollectionAssert.AreEqual(
            new[] { GesTransactionReason.Refused, GesTransactionReason.Conflict, GesTransactionReason.None, GesTransactionReason.FieldRule, GesTransactionReason.NotOwned },
            sink.Reasons);
    }

    [TestMethod]
    public void ArgumentsAndReaderAreChecked()
    {
        var reader = new Reader(Mover, new Movers { [Entry(1)] = Motion(0.5) });
        Assert.ThrowsExactly<ArgumentNullException>(() => GesChangeCheck.Check(null!, reader));
        Assert.ThrowsExactly<ArgumentNullException>(() => GesChangeCheck.Check(Set(1, 0.25, null), null!));
        Assert.ThrowsExactly<InvalidOperationException>(() => GesChangeCheck.Check(Set(1, 0.25, null, "Drone"), new Reader(Mover, new Movers(), answerAnyName: true)));
        Assert.AreEqual(GesTransactionReason.NotOwned, GesChangeCheck.Check(Set(1, 0.25, null), new Reader(Mover, new Movers(GesHandleAuthority.Cache))).Reason);
        var failing = new Movers { Fails = true };
        // A resolver that fails or answers with an invalid state rejects the request as in a host, and a fatal error reaches the caller.
        Assert.AreEqual(GesTransactionReason.SourceFailed, GesChangeCheck.Check(Set(1, 0.25, null), new Reader(Mover, failing)).Reason);
        Assert.AreEqual(GesTransactionReason.SourceFailed, GesChangeCheck.Check(Set(1, 0.25, null), new Reader(Mover, new Movers { [Entry(1)] = GesValue.GesInteger(1) })).Reason);
        var fatal = new Movers { IsFatal = true };
        Assert.AreEqual("disk.unknown", Assert.Throws<GesFatalRuntimeException>(() => GesChangeCheck.Check(Set(1, 0.25, null), new Reader(Mover, fatal))).Diagnostic.Code);
        var hidden = new Movers(hidden: true) { [Entry(1)] = Motion(0.5) };
        Assert.AreEqual(GesTransactionReason.SourceFailed, GesChangeCheck.Check(Set(1, 0.25, null), new Reader(Mover, hidden)).Reason);
    }

    [TestMethod]
    public void IssuesAreCheckedAndCopied()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesChangeIssue(-1));
        Assert.ThrowsExactly<ArgumentException>(() => new GesChangeIssue(0, "Not a tag"));
        Assert.AreEqual(new GesChangeIssue(1, "late"), new GesChangeIssue(1, "late"));
        Assert.AreNotEqual(new GesChangeIssue(1, "late"), new GesChangeIssue(1));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeDecision.Reject(GesTransactionReason.Refused, issues: [new GesChangeIssue(1), new GesChangeIssue(1)]));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeDecision.Reject(GesTransactionReason.Refused, issues: [new GesChangeIssue(2), new GesChangeIssue(0)]));
        Assert.ThrowsExactly<ArgumentException>(() => GesChangeDecision.Reject(GesTransactionReason.Refused, issues: [new GesChangeIssue(0), new GesChangeIssue(0, "x")]));
        var issues = new List<GesChangeIssue> { new(0, "speedHigh"), new(3) };
        var decision = GesChangeDecision.Reject(GesTransactionReason.Refused, "invalid", issues);
        issues.Clear();
        CollectionAssert.AreEqual(new[] { new GesChangeIssue(0, "speedHigh"), new GesChangeIssue(3) }, decision.Issues.ToArray());
        Assert.IsEmpty(GesChangeDecision.Accept.Issues);

        // A check names the operation whose value breaks its field's rule.
        var reader = new Reader(Mover, new Movers { [Entry(1)] = Motion(0.5) });
        var result = GesChangeCheck.Check(Set(1, 2, null), reader);
        Assert.AreEqual(GesTransactionReason.FieldRule, result.Reason);
        CollectionAssert.AreEqual(new[] { new GesChangeIssue(0, "fieldRule") }, result.Issues.ToArray());
        Assert.IsEmpty(GesChangeCheck.Check(Set(2, 0.25, null), reader).Issues);
    }

    [TestMethod]
    public void LaterAnswersNameOperationsOfTheRequest()
    {
        var movers = new Movers { [Entry(1)] = Motion(0.5) };
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(Mover, movers).WithChangeParticipant("Mover", new PendingParticipant()).Build();
        host.Start();
        var sink = new Answers();
        host.SubmitChangeRequest(Set(1, 0.25, null), sink);
        host.ExecuteFrame(1000);
        Assert.IsNull(sink.Last);
        Assert.ThrowsExactly<ArgumentException>(() => host.AnswerChangeRequest(1, GesChangeDecision.Reject(GesTransactionReason.Refused, issues: [new GesChangeIssue(1)])));
        Assert.IsTrue(host.AnswerChangeRequest(1, GesChangeDecision.Reject(GesTransactionReason.Refused, issues: [new GesChangeIssue(0, "tooSlow")])));
        CollectionAssert.AreEqual(new[] { new GesChangeIssue(0, "tooSlow") }, sink.Last!.Issues.ToArray());
    }

    // The embedding's own state of one type, read as an authoritative resolver.
    private sealed class Movers(GesHandleAuthority authority = GesHandleAuthority.Authoritative, bool hidden = false) : Dictionary<GesHandle, GesValue>, IGesHandleResolver
    {
        internal bool Fails { get; init; }

        internal bool IsFatal { get; init; }

        public GesHandleAuthority Authority => authority;

        public void Resolve(GesHandleResolveCall call)
        {
            if (IsFatal) throw new GesExtensionFaultException("disk.unknown", "The files are in an unknown state.");
            if (Fails) throw new InvalidOperationException("The source fails.");
            if (hidden)
            {
                call.SetNotVisible();
                return;
            }

            if (TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }
    }

    private sealed class Reader(GesHandleType type, IGesHandleResolver resolver, bool answerAnyName = false) : IGesChangeReader
    {
        public GesHandleType? HandleType(string typeName) => answerAnyName || typeName == type.Name ? type : null;

        public IGesHandleResolver Resolver(GesHandleType handleType) => resolver;
    }

    private sealed class RefusingParticipant : IGesChangeParticipant
    {
        internal GesChangeProposal? Last { get; private set; }

        public GesChangeDecision? Decide(GesChangeProposal proposal)
        {
            Last = proposal;
            return GesChangeDecision.Reject(GesTransactionReason.Refused);
        }
    }

    private sealed class PendingParticipant : IGesChangeParticipant
    {
        public GesChangeDecision? Decide(GesChangeProposal proposal) => null;
    }

    private sealed class Answers : IGesChangeAnswerSink
    {
        internal GesChangeAnswer? Last { get; private set; }

        internal List<GesTransactionReason> Reasons { get; } = [];

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer)
        {
            Last = answer;
            Reasons.Add(answer.Reason);
        }
    }
}
