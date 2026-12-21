// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

// Leases at a host (specs/HostRuntime.md#leases-in-a-host): their store is a read-only source, the host ends due leases between
// messages, checks the change requests it decides once more, and ends the leases on entries that leave the leased type.
public sealed partial class GameEventScriptHost
{
    // The leases the host reads and enforces, in registration order; null without any.
    private GesLeases[]? _leases;

    // Connects the new host with leases whose source it has; the leased types then record their removals.
    internal void AttachLeases(List<GesLeases> leases)
    {
        _leases = leases.ToArray();
        foreach (var item in _leases)
        {
            item.Attach(new LeaseReports(this, item));
            if (Storage.Store(item.Type.Root!.Name) is { } store) store.Leased = true;
        }
    }

    // Ends the leases that are due. It runs at the start of each frame and between messages only: what a handler reads never ends one.
    private void AdvanceLeases()
    {
        foreach (var leases in _leases!) leases.Advance();
    }

    // Rejects a request that changes an entry another session leases, with the issues of all leases in operation order.
    private void CheckLeases(GesChangeRequest request)
    {
        List<GesChangeIssue>? leased = null;
        foreach (var leases in _leases!)
        {
            var issues = leases.Issues(request, request.LeaseSession(leases.Type));
            if (issues.Count > 0) (leased ??= []).AddRange(issues);
        }

        if (leased is null) return;
        leased.Sort(static (left, right) => left.Operation.CompareTo(right.Operation));
        Storage.Reject(GesTransactionReason.Leased);
        foreach (var issue in leased) Storage.AddIssue(request.Operations, issue);
    }

    // Whether a session holds the lease of an entry.
    private bool IsLeased(GesHandle entry)
    {
        if (_leases is null) return false;
        foreach (var leases in _leases)
            if (leases.IsLeased(entry)) return true;
        return false;
    }

    // Ends the leases on the entries a commit or reported batch removed from a leased type, after the store listeners heard it.
    private void EndLeases(List<GesStoreEvent> events)
    {
        foreach (var leases in _leases!)
        {
            List<GesHandle>? removed = null;
            foreach (var change in events)
                if (change.Kind == GesStoreEventKind.Remove && string.Equals(change.Store.Type.Name, leases.Type.Root!.Name, StringComparison.Ordinal)) (removed ??= []).Add(change.Key);
            if (removed is null) continue;
            _callbackDepth++;
            try { leases.Removed(removed); }
            finally { _callbackDepth--; }
        }
    }

    // A reset that clears the host's storage ends the leases on the types it stores.
    private void ReleaseStoredLeases()
    {
        foreach (var leases in _leases!)
            if (Storage.Store(leases.Type.Root!.Name) is { Source: null }) leases.Release(static _ => true);
    }

    // Hears the leases that begin and end, and queues each change as a report for the next message boundary. Leases outlive the
    // hosts that read them, so it keeps none alive.
    private sealed class LeaseReports(GameEventScriptHost host, GesLeases leases) : IGesStoreListener
    {
        private readonly WeakReference<GameEventScriptHost> _host = new(host);

        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
        {
            if (!_host.TryGetTarget(out var host))
            {
                leases.Detach(this);
                return;
            }

            var batch = new GesHandleChange[created.Count + removed.Count];
            var count = 0;
            foreach (var entry in removed) batch[count++] = new GesHandleChange(GesHandleChangeKind.Removed, entry);
            foreach (var entry in created) batch[count++] = new GesHandleChange(GesHandleChangeKind.Created, entry);
            (host._reports ??= []).Add((batch, null));
        }
    }
}
