// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Network;

// The lease views of a case's client with the lines of their requests and changes (specs/Conformance/MarkdownFormat.md, the
// leaseView step).
internal sealed class GameEventScriptConformanceLeaseViews
{
    private readonly Dictionary<string, GesLeaseView> _views = new(StringComparer.Ordinal);
    private readonly List<string> _changes = [];

    internal string Step(GesNetworkConnection connection, GesSchemaSet set, JsonElement step)
    {
        var name = step.GetProperty("view").GetString()!;
        if (step.TryGetProperty("type", out var type))
        {
            var typeName = type.GetString()!;
            var view = new GesLeaseView(connection, set.HandleTypes.FirstOrDefault(candidate => candidate.Name == typeName) ?? throw new ArgumentException("No such handle type."), GesHandle.Parse(step.GetProperty("entry").GetString()!));
            _views.Add(name, view);
            view.Changed += () => _changes.Add(Line(name, view));
            return Line(name, view);
        }

        var called = _views[name];
        var call = step.GetProperty("call").GetString()!;
        long? idle = step.TryGetProperty("idle", out var time) ? time.GetInt64() : null;
        if (call == "detach")
        {
            called.Detach();
            return $"client view {name} detach";
        }

        var sent = call switch
        {
            "acquire" => called.Acquire(idle),
            "takeOver" => called.TakeOver(idle),
            "acted" => called.Acted(),
            "release" => called.Release(),
            _ => throw new ArgumentException("Unknown call of a lease view."),
        };
        return $"client view {name} {call} {(sent ? "true" : "false")}";
    }

    // The changes the views reported since the last call.
    internal List<string> TakeChanges()
    {
        var lines = new List<string>(_changes);
        _changes.Clear();
        return lines;
    }

    private static string Line(string name, GesLeaseView view)
        => $"client view {name} {Lower(view.State)}{(view.Holder.IsNothing ? "" : " " + view.Holder.ToJson())}"
            + (view.LostReason is { } lost ? " lost " + Lower(lost) : "")
            + (view.Refusal == GesTransactionReason.None ? "" : " refused " + Lower(view.Refusal) + (view.RefusalDetail is { } detail ? " " + detail : ""));

    private static string Lower<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
