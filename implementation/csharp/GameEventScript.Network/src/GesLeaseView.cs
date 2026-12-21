// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Network;

/// <summary>What a client knows of the lease on an entry (specs/Network.md#lease-views).</summary>
public enum GesLeaseViewState
{
    /// <summary>The connection is not connected, or no accepted subscription covers the lease.</summary>
    Unknown,

    /// <summary>This client holds the lease, taken through a view.</summary>
    Mine,

    /// <summary>Somebody else holds the lease.</summary>
    Other,

    /// <summary>The owner shows this client no lease.</summary>
    Free,
}

/// <summary>Why a client no longer holds a lease (specs/Network.md#lease-views).</summary>
public enum GesLeaseLostReason
{
    /// <summary>The lease ended and another one followed.</summary>
    TakenOver,

    /// <summary>The lease ended and none followed: its idle time passed, or the owner released it or no longer shows it.</summary>
    Ended,

    /// <summary>The session that held the lease is gone: the connection closed or began a new session.</summary>
    Session,

    /// <summary>The owner answered a request of the holder that the client holds no lease.</summary>
    Refused,
}

/// <summary>
/// The lease on one entry as a client sees it, with the requests that take, keep and return it
/// (specs/Network.md#lease-views). It needs a subscription to the lease or its whole store, which the application makes, and
/// never takes a lease by itself. The views of one entry on one connection share their state, since the session holds the lease,
/// not the view. Like the connection it is serial and not synchronized.
/// </summary>
public sealed class GesLeaseView
{
    private readonly GesNetworkLeaseViews _views;
    private readonly GesNetworkLeaseRecord _record;

    /// <summary>Creates a view, which sends nothing by itself.</summary>
    /// <param name="connection">The client's connection, which hears the view until <see cref="Detach"/>.</param>
    /// <param name="leaseType">The lease type, whose store this side receives.</param>
    /// <param name="entry">A handle of the entry that is leased, or of its lease, whatever its version and view.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The type is no lease type, the network has no store of it that this side receives, or the entry is of another type.</exception>
    public GesLeaseView(GesNetworkConnection connection, GesHandleType leaseType, GesHandle entry)
    {
        if (connection is null) throw new ArgumentNullException(nameof(connection));
        if (leaseType is null) throw new ArgumentNullException(nameof(leaseType));
        if (entry is null) throw new ArgumentNullException(nameof(entry));
        if (!leaseType.IsLease) throw new ArgumentException($"@{leaseType.Name} is no lease type.", nameof(leaseType));
        var root = leaseType.Root!.Name;
        if (entry.HasPart || entry.TypeName != root && entry.TypeName != leaseType.Name)
            throw new ArgumentException($"The entry is a handle of @{entry.TypeName}, not of @{root} or @{leaseType.Name}.", nameof(entry));
        _views = connection.LeaseViews;
        Lease = entry.TypeName == root ? GesHandle.CreateKeyed(leaseType.Name, entry.WithView(default, "")) : entry.WithView(default, "");
        _record = _views.Add(leaseType, Lease, this);
        Seen = _record.Changes;
    }

    /// <summary>
    /// Occurs after the state, the holder, the lost reason or the refusal changed: once the events of the connection are taken,
    /// when <see cref="GesNetworkConnection.NextEvent"/> finds no further one, so a poll of an end reports at most one change.
    /// An exception of a handler reaches whoever takes the events.
    /// </summary>
    public event Action? Changed;

    /// <summary>Gets the handle of the lease, which a subscription to this one entry names.</summary>
    public GesHandle Lease { get; }

    /// <summary>
    /// Gets the state as of the last taken event. While a request to take or return the lease is unanswered, a connected view
    /// keeps the state it had.
    /// </summary>
    public GesLeaseViewState State => _record.State;

    /// <summary>
    /// Gets the record of the lease, also of one's own, as the store's view shows it; Nothing while the state is
    /// <see cref="GesLeaseViewState.Free"/> or <see cref="GesLeaseViewState.Unknown"/>.
    /// </summary>
    public GesValue Holder => _record.Entry?.Value ?? default;

    /// <summary>
    /// Gets why this client lost the lease it held, until it holds one again; <see langword="null"/> when it never held one or
    /// returned it itself.
    /// </summary>
    public GesLeaseLostReason? LostReason => _record.Lost;

    /// <summary>Gets why the owner refused the last request to take the lease; <see cref="GesTransactionReason.None"/> when it did not.</summary>
    public GesTransactionReason Refusal => _record.Refusal;

    /// <summary>Gets the detail tag of <see cref="Refusal"/>, such as the one a policy gave, without <c>#</c>; <see langword="null"/> without one.</summary>
    public string? RefusalDetail => _record.RefusalDetail;

    /// <summary>
    /// Asks for the lease. The answer sets the state to <see cref="GesLeaseViewState.Mine"/> or gives a <see cref="Refusal"/>.
    /// For the holder the request is an action that keeps the lease.
    /// </summary>
    /// <param name="idleMicroseconds">A shorter idle time than the type's; <see langword="null"/> for the type's.</param>
    /// <returns>Whether the request was sent: not without a subscription, a session or room in the send queue.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The idle time is not positive.</exception>
    public bool Acquire(long? idleMicroseconds = null) => Take(idleMicroseconds, false);

    /// <summary>Asks for the lease of whoever holds it, which the owner's policy decides; otherwise like <see cref="Acquire"/>.</summary>
    /// <param name="idleMicroseconds">A shorter idle time than the type's; <see langword="null"/> for the type's.</param>
    /// <returns>Whether the request was sent: not without a subscription, a session or room in the send queue.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The idle time is not positive.</exception>
    public bool TakeOver(long? idleMicroseconds = null) => Take(idleMicroseconds, true);

    /// <summary>
    /// Tells the owner that the holder is active, which starts the idle time again. Call it at every action of the user: it sends
    /// only while the state is <see cref="GesLeaseViewState.Mine"/>, at most every 30 seconds and at most three times in an
    /// idle time that the client asked for.
    /// </summary>
    /// <returns>Whether a request was sent.</returns>
    public bool Acted() => _views.Act(_record);

    /// <summary>
    /// Returns the lease and calls off a request to take it. Without a lease of this client it sends nothing. The state changes
    /// once the owner answered.
    /// </summary>
    /// <returns>Whether a request was sent: not without a lease, a session or room in the send queue.</returns>
    public bool Release() => _views.Return(_record);

    /// <summary>
    /// Ends the view: it reports no further change. It releases nothing, so a lease of this client stays until its idle time
    /// passes or another view of the entry releases it. A second call does nothing.
    /// </summary>
    public void Detach() => _record.Views.Remove(this);

    // The change the view reported last.
    internal int Seen { get; set; }

    internal void Report() => Changed?.Invoke();

    private bool Take(long? idle, bool overwrite)
    {
        if (idle <= 0) throw new ArgumentOutOfRangeException(nameof(idle));
        return _views.Take(_record, idle, overwrite);
    }
}
