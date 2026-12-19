// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    // The batches native sources reported and the acceptances of subscriptions, which the next pump applies in report order
    // (specs/HostRuntime.md#sources, specs/HostRuntime.md#subscriptions).
    private List<(GesHandleChange[]? Changes, GesSubscriptionTarget? Accepted)>? _reports;

    private int ReportCount => _reports?.Count ?? 0;

    /// <summary>
    /// Reports one batch of changes a native source made to its objects (specs/HostRuntime.md#sources): the next
    /// <see cref="ExecuteFrame"/>, between messages, forgets the states the host read of these entries and fires the
    /// deferred sends that watch them, once for the whole batch, as for one committed transaction. It writes no
    /// transaction log entry. A source reports only changes it made itself, never those it took through
    /// <see cref="IGesHandleSource.Commit"/>; an empty batch fires nothing. For a type the host caches through a change
    /// route, the embedding reports the changes a network connection applied to the cache
    /// (specs/HostRuntime.md#subscriptions); they fire only the deferred sends that watch the cache.
    /// </summary>
    /// <param name="changes">The changes; versions, refs and projections of their handles are ignored. The host copies them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="changes"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// A change has no handle or an undefined kind, or names a type the host neither reads from a native source nor caches
    /// through a change route.
    /// </exception>
    public void ReportChanges(IReadOnlyList<GesHandleChange> changes)
    {
        if (changes is null) throw new ArgumentNullException(nameof(changes));
        if (changes.Count == 0) return;
        var batch = new GesHandleChange[changes.Count];
        for (var index = 0; index < batch.Length; index++)
        {
            var change = changes[index];
            if (change.Handle is not { } handle) throw new ArgumentException("A reported change needs a handle.", nameof(changes));
            if (change.Kind is not (GesHandleChangeKind.Created or GesHandleChangeKind.Changed or GesHandleChangeKind.Removed))
                throw new ArgumentException($"The change kind {change.Kind} is not defined.", nameof(changes));
            if (Storage.Store(handle.TypeName) is not { Source: not null } && (Storage.Store(handle.TypeName) is not null || Storage.Routed(handle.TypeName) is null))
                throw new ArgumentException($"The handle type {handle.TypeName} has neither a native source nor a change route in this host.", nameof(changes));
            var key = handle.HasVersion || !handle.Ref.IsNothing || handle.Projection.Length > 0 ? handle.WithView(default, "") : handle;
            batch[index] = new GesHandleChange(change.Kind, key, default, change.Projection);
        }

        (_reports ??= []).Add((batch, null));
    }

    /// <summary>
    /// Returns whether a deferred send of this host watches the store of a handle type now, or a subscription holds it
    /// (specs/HostRuntime.md#subscriptions).
    /// </summary>
    /// <param name="typeName">The handle type name without <c>@</c>.</param>
    /// <returns>Whether a send watches or a subscription holds the type, one of its entries or the parts of one root.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> is <see langword="null"/>.</exception>
    public bool IsWatched(string typeName)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        return Storage.Store(typeName) is { Watchers: > 0 } or { Subscriptions: > 0 };
    }

    /// <summary>
    /// Returns the entries of a handle type that deferred sends of this host watch or subscriptions hold now, so a native
    /// source reports only those (<see cref="IGesHandleResolver.WatchesChanged"/>).
    /// </summary>
    /// <param name="typeName">The handle type name without <c>@</c>.</param>
    /// <returns>
    /// The watched or subscribed entries and the roots whose parts are watched or subscribed, distinct and in key order;
    /// empty when nothing is watched or subscribed, and <see langword="null"/> when a send watches or a subscription holds
    /// the whole store.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> is <see langword="null"/>.</exception>
    public IReadOnlyList<GesHandle>? WatchedHandles(string typeName)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        if (Storage.Store(typeName) is not { } store || store.Watchers == 0 && store.Subscriptions == 0) return [];
        var handles = new List<GesHandle>();
        if (store.Watchers > 0 && _watchers is not null)
            foreach (var watcher in _watchers)
            {
                if (!watcher.Watching || watcher.Store != store) continue;
                if (watcher.Key is not { } key) return null;
                handles.Add(key.HasVersion || !key.Ref.IsNothing || key.Projection.Length > 0 ? key.WithView(default, "") : key);
            }

        if (store.Subscriptions > 0)
            foreach (var target in _ownedSubscriptions!.Keys)
            {
                if (!string.Equals(target.TypeName, typeName, StringComparison.Ordinal)) continue;
                if (target.Handle is not { } handle) return null;
                handles.Add(handle);
            }

        handles.Sort(static (left, right) => left.CompareTo(right));
        var distinct = 0;
        for (var index = 0; index < handles.Count; index++)
            if (distinct == 0 || handles[distinct - 1].CompareTo(handles[index]) != 0)
                handles[distinct++] = handles[index];
        handles.RemoveRange(distinct, handles.Count - distinct);
        return handles;
    }

    // Makes a registered source the type's source in a new host: the host's storage, a writable source with its shadow, an
    // authoritative resolver with a read-only shadow that binds watchers and reports, or a cache without a store.
    internal void AddSource(GesHandleBinding binding)
    {
        var type = binding.Type;
        switch (binding.Kind)
        {
            case GesHandleSourceKind.Storage:
                HandleResolvers.Add(type.Name, new GesHandleBinding(type, Storage.DeclareExternal(type, null, true), GesHandleSourceKind.Storage));
                return;
            case GesHandleSourceKind.Writable:
                Storage.DeclareExternal(type, binding.Resolver, true);
                break;
            default:
                if (type.HasState && binding.Resolver.Authority == GesHandleAuthority.Authoritative) Storage.DeclareExternal(type, binding.Resolver, false);
                break;
        }

        HandleResolvers.Add(type.Name, binding);
    }

    // Applies the reported batches; each fires its watchers once.
    private void ApplyReports()
    {
        var reports = _reports!;
        for (var index = 0; index < reports.Count; index++)
        {
            if (reports[index].Changes is not { } batch)
            {
                // An acceptance takes the membership after the changes reported before it.
                ReseedCacheViews(reports[index].Accepted!);
                continue;
            }

            var cached = false;
            foreach (var change in batch)
            {
                if (Storage.Store(change.Handle.TypeName) is not { } store)
                {
                    // A change of a cache forgets the read state and fires the sends that watch the cache.
                    _vm?.ForgetHandleState(change.Handle, -1, change.Kind != GesHandleChangeKind.Changed);
                    cached = true;
                    continue;
                }

                store.Reported = true;
                _vm?.ForgetHandleState(change.Handle, -1, change.Kind != GesHandleChangeKind.Changed);
                if (!store.RecordsEvents) continue;
                var kind = change.Kind switch
                {
                    GesHandleChangeKind.Created => GesStoreEventKind.Insert,
                    GesHandleChangeKind.Removed => GesStoreEventKind.Remove,
                    _ => GesStoreEventKind.Change,
                };
                Storage.Events.Add(new(store, change.Handle, kind));
            }

            FireStoreWatchers();
            if (cached) FireCacheWatchers(batch);
        }

        reports.Clear();
    }

    // Tells a native source that its watched entries changed.
    private void NotifyWatches(GesInternalStore store)
    {
        if (store.Source is not { } source) return;
        try
        {
            source.WatchesChanged(this);
        }
        catch (GesFatalRuntimeException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _observer?.RuntimeError(CreateRuntimeDiagnostic(GesDiagnosticCodes.RuntimeHandleResolveFailed,
                $"The source of @{store.Type.Name} failed when its watches changed.", GesRuntimeExceptionText.Describe(exception)));
        }
    }
}
