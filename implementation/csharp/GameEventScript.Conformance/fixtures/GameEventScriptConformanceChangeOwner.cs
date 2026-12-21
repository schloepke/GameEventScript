// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

// The owner host without a Program of one side of a networkApi case (specs/Conformance/MarkdownFormat.md#networkapi): it
// owns the type an `own` step with `decide: host` names, behind the same resolver as the side's connection, which names it as
// the store's host, and decides each change request the connection reports with the host's checks (specs/HostRuntime.md#change-checks). Its participant
// traces each proposal as `<side> proposal <id>[ <part>] <proposed JSON> <fields>|-` and accepts it; the host answers through
// the connection's answer sink.
internal sealed class GameEventScriptConformanceChangeOwner
{
    private readonly Participant _participant = new();

    internal GameEventScriptConformanceChangeOwner(GesHandleType type, IGesHandleResolver resolver)
    {
        Host = GameEventScriptHost.CreateBuilder().WithHandleResolver(type, resolver).WithChangeParticipant(type.Name, _participant).Build();
        Host.Start();
    }

    internal GameEventScriptHost Host { get; }

    // Submits the request with the connection's answer sink, pumps the host once and returns the participant's lines.
    internal List<string> Decide(string side, GesChangeRequest request, IGesChangeAnswerSink answers)
    {
        _participant.Side = side;
        Host.SubmitChangeRequest(request, answers);
        Host.ExecuteFrame(10_000);
        var lines = new List<string>(_participant.Lines);
        _participant.Lines.Clear();
        return lines;
    }

    // The issues of an answer step, `[{ operation, detail }]`; null without (specs/Conformance/MarkdownFormat.md#networkapi).
    internal static GesChangeIssue[]? StepIssues(System.Text.Json.JsonElement step)
    {
        if (!step.TryGetProperty("issues", out var raw)) return null;
        return raw.EnumerateArray()
            .Select(item => new GesChangeIssue(item.GetProperty("operation").GetInt32(), item.TryGetProperty("detail", out var detail) ? detail.GetString() : null))
            .ToArray();
    }

    // The issues of a received answer in its trace line: ` issues <operation>:<detail>|-,...`, empty without issues.
    internal static string IssuesText(IReadOnlyList<GesChangeIssue> issues)
        => issues.Count == 0 ? "" : " issues " + string.Join(",", issues.Select(issue => issue.Operation.ToString(CultureInfo.InvariantCulture) + ":" + (issue.Detail ?? "-")));

    private sealed class Participant : IGesChangeParticipant
    {
        internal string Side = "server";
        internal readonly List<string> Lines = [];

        public GesChangeDecision? Decide(GesChangeProposal proposal)
        {
            foreach (var change in proposal.Changes)
            {
                var entry = change.Entry;
                var identity = Key(entry.Id) + (entry.HasPart ? " " + Key(entry.Part) : "");
                var fields = change.Fields.Count == 0 ? "-" : string.Join(",", change.Fields);
                Lines.Add($"{Side} proposal {identity} {change.Proposed.ToJson()} {fields}");
            }

            return GesChangeDecision.Accept;
        }

        private static string Key(GesValue key) => key.ValueKind == GesBytecodeTypeKind.Integer ? key.AsInteger().ToString(CultureInfo.InvariantCulture) : key.AsText();
    }
}
