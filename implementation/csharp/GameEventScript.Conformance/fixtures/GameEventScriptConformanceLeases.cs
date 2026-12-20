// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

// Drives the leases of one lease type with a scripted policy and traces every answer and callback as one line
// (specs/Conformance/MarkdownFormat.md#schemaapi).
internal sealed class GameEventScriptConformanceLeases(JsonElement policy) : IGesLeasePolicy, IGesStoreListener
{
    private readonly Queue<JsonElement> _answers = new(policy.EnumerateArray());
    private readonly List<string> _trace = [];

    internal static List<string> Run(GesHandleType type, JsonElement input)
    {
        var clock = new GesVirtualClock();
        var observed = Create(type, clock, input, out var leases);
        foreach (var step in input.GetProperty("steps").EnumerateArray()) observed.Step(leases, clock, step);
        return observed._trace;
    }

    // Creates the leases of a case with its policy, which traces from then on.
    internal static GameEventScriptConformanceLeases Create(GesHandleType type, IGesClock clock, JsonElement input, out GesLeases leases)
    {
        var observed = new GameEventScriptConformanceLeases(input.GetProperty("policy"));
        var limit = input.GetProperty("maxPerSession");
        leases = limit.ValueKind == JsonValueKind.Null ? new GesLeases(type, clock, observed) : new GesLeases(type, clock, observed, limit.GetInt32());
        leases.Attach(observed);
        return observed;
    }

    // The lines traced since the last call.
    internal List<string> TakeTrace()
    {
        var lines = _trace.ToList();
        _trace.Clear();
        return lines;
    }

    // The same as a network case shows them.
    internal List<string> TakeLines() => TakeTrace().ConvertAll(line => "lease " + line);

    // Runs a step of a network or script case, whose clock only its advance steps move.
    internal void Step(GesLeases leases, JsonElement step) => Step(leases, null, step);

    public GesLeaseDecision Decide(GesLeaseRequest request)
    {
        _trace.Add($"asked {request.Entry} session {request.Session} party {request.Party} idle {request.IdleMicroseconds}{(request.TakeOver ? " overwrite" : "")}{(request.Holder is { } holder ? $" held by {holder.Session}" : "")}");
        var answer = _answers.Dequeue();
        if (answer.TryGetProperty("grant", out var grant))
            return GesLeaseDecision.Grant(
                GesValue.ParseLiteralStrict(grant.GetString()!) ?? throw new ArgumentException("The granted record is no data literal."),
                answer.TryGetProperty("idle", out var idle) ? idle.GetInt64() : long.MaxValue,
                answer.TryGetProperty("grace", out var grace) ? grace.GetInt64() : long.MaxValue);
        if (answer.TryGetProperty("leased", out _)) return GesLeaseDecision.Leased;
        return answer.TryGetProperty("refuse", out var detail)
            ? GesLeaseDecision.Refuse(detail.ValueKind == JsonValueKind.String ? detail.GetString() : null)
            : throw new InvalidOperationException("The scripted policy fails.");
    }

    public void Failed(Exception exception) => _trace.Add(exception is GesFatalRuntimeException fatal ? "failed " + fatal.Diagnostic.Code : "failed");

    public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
    {
        if (created.Count > 0) _trace.Add("created " + string.Join(' ', created));
        if (changed.Count > 0) _trace.Add("changed " + string.Join(' ', changed));
        if (removed.Count > 0) _trace.Add("removed " + string.Join(' ', removed));
    }

    private void Step(GesLeases leases, GesVirtualClock? clock, JsonElement step)
    {
        var target = step.GetProperty("target");
        switch (step.GetProperty("action").GetString())
        {
            case "open": _trace.Add("session " + leases.OpenSession().ToString(CultureInfo.InvariantCulture)); break;
            case "suspend": leases.Suspend(target.GetInt64()); break;
            case "resume": leases.Resume(target.GetInt64()); break;
            case "close": leases.Close(target.GetInt64()); break;
            case "releaseSession": _trace.Add("released " + leases.ReleaseSession(target.GetInt64()).ToString(CultureInfo.InvariantCulture)); break;
            case "clock": clock!.Advance(target.GetInt64()); break;
            case "advance":
                clock?.Advance(target.GetInt64());
                leases.Advance();
                break;
            case "release": _trace.Add(leases.Release(Handle(target)) ? "released 1" : "released 0"); break;
            case "removed": leases.Removed(target.EnumerateArray().Select(Handle).ToArray()); break;
            case "holder":
                _trace.Add(leases.Holder(Handle(target)) is { } holder ? $"holder {holder.Entry} session {holder.Session}{(holder.Suspended ? " suspended" : "")} {holder.State}" : "holder none");
                break;
            case "mayChange": _trace.Add(leases.MayChange(Handle(target.GetProperty("entry")), target.GetProperty("session").GetInt64()) ? "may change" : "may not change"); break;
            case "entries": _trace.Add("entries " + (leases.Resolver.Handles(null) is { Count: > 0 } handles ? string.Join(' ', handles) : "none")); break;
            case "next": _trace.Add("next " + (leases.NextDeadline == long.MaxValue ? "none" : leases.NextDeadline.ToString(CultureInfo.InvariantCulture))); break;
            case "check":
                var issues = leases.Check(GameEventScriptConformanceChangeRequests.Request(target.GetProperty("request")), target.GetProperty("session").GetInt64());
                _trace.Add(issues.Count == 0 ? "passes" : "fails" + Issues(issues));
                break;
            case "request":
                var decision = leases.Request(GameEventScriptConformanceChangeRequests.Request(target.GetProperty("request")), target.GetProperty("session").GetInt64());
                _trace.Add(decision.Accepted ? "accepted" : $"rejected {JsonNamingPolicy.CamelCase.ConvertName(decision.Reason.ToString())}{(decision.Detail is { } detail ? " " + detail : "")}{Issues(decision.Issues)}");
                break;
            default: throw new ArgumentException("Invalid lease step.");
        }
    }

    private static GesHandle Handle(JsonElement text) => GesHandle.Parse(text.GetString()!);

    private static string Issues(IReadOnlyList<GesChangeIssue> issues)
        => string.Concat(issues.Select(issue => $", {issue.Operation.ToString(CultureInfo.InvariantCulture)} {issue.Detail}"));
}
