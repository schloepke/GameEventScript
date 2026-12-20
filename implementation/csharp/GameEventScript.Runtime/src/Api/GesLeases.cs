// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>
/// The leases on the entries of one handle type, kept for their owner in memory (specs/HostRuntime.md#leases): who holds one,
/// when it ends and the records readers see. It needs neither a script host nor a network and changes nothing by itself: it
/// enforces a lease only where its owner asks <see cref="Check"/> or <see cref="MayChange"/>.
/// </summary>
/// <remarks>
/// An <em>entry</em> is named by a handle of the leased type, by one of a type attached to it, which the lease of its root
/// covers, or by one of the lease type itself; a handle of any other type names an entry without a lease. Every member ends the
/// leases whose deadline is reached before it does anything else. The object is not thread-safe: one caller at a time, as for
/// a host. The policy and the listeners may call it back, except for <see cref="Request"/>.
/// </remarks>
public sealed class GesLeases
{
    private static readonly GesChangeDecision Refused = GesChangeDecision.Answer(GesTransactionReason.Refused, null, false);
    private static readonly GesChangeDecision Leased = GesChangeDecision.Answer(GesTransactionReason.Leased, null, true);
    private static readonly GesChangeDecision Missing = GesChangeDecision.Answer(GesTransactionReason.IndexOutOfBounds, null, true);
    private static readonly GesChangeDecision OwnerLimit = GesChangeDecision.Answer(GesTransactionReason.OwnerLimit, null, false);

    private readonly IGesClock _clock;
    private readonly IGesLeasePolicy _policy;
    private readonly int _maxPerSession;

    // The leased type and the types attached to it, whose entries a lease covers.
    private readonly HashSet<string> _covered;
    private readonly Dictionary<long, Session> _sessions = new();
    private readonly Dictionary<GesHandle, Lease> _byEntry = new(EntryComparer.Instance);

    // The leases in the order they began.
    private readonly List<Lease> _leases = new();

    // The changes not yet reported to every listener, in order; a listener that ends leases adds to them.
    private readonly Queue<(GesHandle[] Created, GesHandle[] Removed)> _changes = new();

    // Replaced as a whole, so that a listener may attach and detach while a change is reported.
    private IGesStoreListener[] _listeners = [];

    // The lease a request is about to begin, which a callback may call off before it does.
    private Lease? _beginning;
    private long _lastSession;
    private bool _deciding;
    private bool _reporting;

    /// <summary>Creates the leases of one lease type, without any session.</summary>
    /// <param name="type">The lease type, declared <c>leases @Root</c> (specs/Schemas.md#leases).</param>
    /// <param name="clock">The monotonic clock of every deadline, the one of the network end or host that uses the leases.</param>
    /// <param name="policy">The application's decision on every lease that would begin.</param>
    /// <param name="maxPerSession">The most leases one session holds at a time; at least 1.</param>
    /// <exception cref="ArgumentNullException"><paramref name="type"/>, <paramref name="clock"/> or <paramref name="policy"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="type"/> is no lease type.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPerSession"/> is less than 1.</exception>
    public GesLeases(GesHandleType type, IGesClock clock, IGesLeasePolicy policy, int maxPerSession = 16)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        if (!type.IsLease) throw new ArgumentException($"'@{type.Name}' is no lease type.", nameof(type));
        if (maxPerSession < 1) throw new ArgumentOutOfRangeException(nameof(maxPerSession), "A session holds at least one lease.");
        Type = type;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _maxPerSession = maxPerSession;
        _covered = new HashSet<string>(type.Root!.AttachedTypes, StringComparer.Ordinal) { type.Root.Name };
        Resolver = new Source(this, true);
        HostResolver = new Source(this, false);
    }

    /// <summary>Gets the lease type; its root is the leased type.</summary>
    public GesHandleType Type { get; }

    /// <summary>
    /// Gets the owned source of the lease type's entries, one per lease with the record of its holder, for whoever reads the
    /// type like any owned type: a network connection, a host or a change check. It enumerates.
    /// </summary>
    public IGesHandleResolver Resolver { get; }

    // The same source for a host, which ends due leases itself before a handler runs, so that a read never ends one.
    internal IGesHandleResolver HostResolver { get; }

    /// <summary>
    /// Gets the earliest time of the clock at which a lease ends by itself, when <see cref="Advance"/> should be called;
    /// <see cref="long.MaxValue"/> without one.
    /// </summary>
    public long NextDeadline { get; private set; } = long.MaxValue;

    /// <summary>Opens a session, which may hold leases until it is closed.</summary>
    /// <returns>The number of the session, from 1; a number is never issued twice.</returns>
    public long OpenSession()
    {
        _sessions.Add(++_lastSession, new Session(_lastSession));
        return _lastSession;
    }

    /// <summary>
    /// Suspends a session whose client is not reachable: its leases end after the type's <c>grace</c>, at once without one,
    /// while their <c>idle</c> time runs on, and it begins none. A suspended, closed or unknown session stays as it is.
    /// </summary>
    /// <param name="session">The number of the session.</param>
    public void Suspend(long session)
    {
        Advance();
        if (!_sessions.TryGetValue(session, out var found) || found.Suspended) return;
        found.Suspended = true;
        found.SuspendedAt = _clock.ElapsedMicroseconds;
        Refresh();
        Advance();
    }

    /// <summary>Resumes a suspended session, which still holds the leases that did not end meanwhile; any other session stays as it is.</summary>
    /// <param name="session">The number of the session.</param>
    public void Resume(long session)
    {
        Advance();
        if (!_sessions.TryGetValue(session, out var found) || !found.Suspended) return;
        found.Suspended = false;
        Refresh();
    }

    /// <summary>Closes a session and ends its leases; a closed or unknown one is ignored.</summary>
    /// <param name="session">The number of the session.</param>
    public void Close(long session)
    {
        Advance();
        if (!_sessions.TryGetValue(session, out var found)) return;
        _sessions.Remove(session);
        found.Closed = true;
        End(_leases.FindAll(lease => lease.Session == found));
    }

    /// <summary>
    /// Decides a change request for a lease (specs/HostRuntime.md#lease-requests): exactly one operation on the lease type, either
    /// <see cref="GesChangeVerb.Set"/> of the entry without a base, which acquires the lease or, with
    /// <see cref="GesChangeRequest.Overwrite"/>, takes it over, or <see cref="GesChangeVerb.Remove"/>, which releases it. The
    /// operand of a set is Nothing, a time for a shorter <c>idle</c>, or the Tag <c>#acted</c>, which starts the <c>idle</c>
    /// time of the sender's own lease again and never begins one. The caller checks the sender's rights before.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="session">The number of the sender's open session.</param>
    /// <param name="partyValues">The party values of the sender as a Map, which the policy receives unchecked; Nothing for none.</param>
    /// <returns>
    /// <see cref="GesChangeDecision.Accept"/>, or a rejection with the reason
    /// <see cref="GesTransactionReason.Leased"/> when another session holds the lease and the policy leaves it there,
    /// <see cref="GesTransactionReason.IndexOutOfBounds"/> for <c>#acted</c> without a lease and for an entry the type cannot name,
    /// <see cref="GesTransactionReason.OwnerLimit"/> when the session holds as many leases as it may, and
    /// <see cref="GesTransactionReason.Refused"/> for any other request, a refusal or failure of the policy, a suspended session
    /// and a lease that a callback called off.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The request has no operation on the lease type, or the session is not open.</exception>
    /// <exception cref="InvalidOperationException">The policy or a listener calls back with a request; nothing changes.</exception>
    public GesChangeDecision Request(GesChangeRequest request, long session, GesValue partyValues = default)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (_deciding || _reporting) throw new InvalidOperationException("The policy and the listeners of leases make no request.");
        var named = false;
        foreach (var item in request.Operations) named |= IsLeaseType(item.TypeName);
        if (!named) throw new ArgumentException($"The request has no operation on '@{Type.Name}'.", nameof(request));
        if (!IsOpen(session)) throw new ArgumentException($"The session {session} is not open.", nameof(session));
        return Answer(request, session, partyValues, null);
    }

    // Whether a session is open, suspended or not.
    internal bool IsOpen(long session) => _sessions.ContainsKey(session);

    // Answers a request for a network connection (specs/Network.md#leases), which never throws: from within a callback and for a
    // session that is not open it is #refused. `mayHold` tests the record of a lease that would begin against the sender's rights
    // before it takes the place of another one; without the right the request is #noRight.
    internal GesChangeDecision Answer(GesChangeRequest request, long session, GesValue partyValues, Func<GesValue, bool>? mayHold)
    {
        if (_deciding || _reporting) return Refused;
        Advance();
        // A listener that heard of an ended lease may have closed the session.
        if (!_sessions.TryGetValue(session, out var sender)) return Refused;
        var operation = request.Operations[0];
        if (request.Operations.Count > 1 || operation.Field is not null || operation.Base is not null || operation.Entry is not { } entry) return Refused;
        var current = Find(entry);
        if (operation.Verb == GesChangeVerb.Remove)
        {
            if (current?.Session == sender) End([current]);
            return GesChangeDecision.Accept;
        }

        var idle = Type.IdleMicroseconds;
        var acted = false;
        if (operation.Verb != GesChangeVerb.Set || !ReadOperand(operation.Operand, ref acted, ref idle)) return Refused;
        if (acted && current?.Session != sender) return current is null ? Missing : Leased;
        if (sender.Suspended) return Refused;
        if (current?.Session == sender)
        {
            current.ActedAt = _clock.ElapsedMicroseconds;
            Refresh();
            return GesChangeDecision.Accept;
        }

        if (!GesStore.Fits(Type, entry)) return Missing;
        if (sender.Leases >= _maxPerSession) return OwnerLimit;
        var lease = new Lease(entry, sender);
        _beginning = lease;
        try
        {
            var decision = Decide(new GesLeaseRequest(Root(entry), session, request.Author, partyValues, idle, request.Overwrite, current is null ? null : Holder(current)), lease, mayHold);
            return decision is null ? Refused : decision.Answered ?? Begin(lease, Math.Min(idle, decision.Idle), decision.Grace);
        }
        finally
        {
            _beginning = null;
        }
    }

    /// <summary>
    /// Names the operations of a change request that would change an entry whose lease another session holds
    /// (specs/HostRuntime.md#lease-checks). The owner rejects a request with such an operation as a whole with
    /// <see cref="GesTransactionReason.Leased"/> and these issues.
    /// </summary>
    /// <param name="request">The request, on whichever types.</param>
    /// <param name="session">The number of the sender's session; 0 for a sender without one, who holds no lease.</param>
    /// <returns>One issue per such operation in ascending order, each with the detail <c>leased</c>; empty when no lease stands against the request.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    public IReadOnlyList<GesChangeIssue> Check(GesChangeRequest request, long session)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        Advance();
        return Issues(request, session);
    }

    // The same without ending due leases, for a host in the midst of a request.
    internal IReadOnlyList<GesChangeIssue> Issues(GesChangeRequest request, long session)
    {
        if (_leases.Count == 0) return GesChangeIssue.Empty;
        List<GesChangeIssue>? issues = null;
        var operations = request.Operations;
        for (var index = 0; index < operations.Count; index++)
        {
            var operation = operations[index];
            if (_covered.Contains(operation.TypeName) && IsHeldByAnother(operation.Entry, session))
                (issues ??= new List<GesChangeIssue>()).Add(new GesChangeIssue(index, GesTransactionReason.Leased));
        }

        return issues is null ? GesChangeIssue.Empty : GesReadOnlyArray<GesChangeIssue>.FromOwnedArray(issues.ToArray());
    }

    /// <summary>Tells whether a command of the application on behalf of a session may change an entry: unless another session holds its lease.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="session">The number of the session; 0 for a change without one, which no lease admits.</param>
    /// <returns>Whether no other session holds the lease.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    public bool MayChange(GesHandle entry, long session)
    {
        if (entry is null) throw new ArgumentNullException(nameof(entry));
        Advance();
        return Find(entry) is not { } lease || lease.Session.Number == session;
    }

    // Whether a session holds the lease of an entry, without ending due leases.
    internal bool IsLeased(GesHandle entry) => Find(entry) is not null;

    /// <summary>Gives the holder of an entry's lease.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The holder as it is now, or <see langword="null"/> without a lease.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    public GesLeaseHolder? Holder(GesHandle entry)
    {
        if (entry is null) throw new ArgumentNullException(nameof(entry));
        Advance();
        return Find(entry) is { } lease ? Holder(lease) : null;
    }

    /// <summary>Ends the lease on an entry, whoever holds it.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>Whether there was one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    public bool Release(GesHandle entry)
    {
        if (entry is null) throw new ArgumentNullException(nameof(entry));
        Advance();
        if (Find(entry) is not { } lease) return CallOff(Names(entry));
        End([lease]);
        return true;
    }

    /// <summary>Ends the leases of the holders a condition names, such as those of a blocked account.</summary>
    /// <param name="where">
    /// The condition, asked once per lease in the order the leases began and before any of them ends; what it throws
    /// leaves every lease as it is.
    /// </param>
    /// <returns>The number of leases ended.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="where"/> is <see langword="null"/>.</exception>
    public int Release(Func<GesLeaseHolder, bool> where)
    {
        if (where is null) throw new ArgumentNullException(nameof(where));
        Advance();
        var named = new List<Lease>();
        foreach (var lease in _leases.ToArray())
            if (where(Holder(lease))) named.Add(lease);
        CallOff(_beginning is { Decided: true } beginning && where(Holder(beginning)));
        return End(named);
    }

    /// <summary>
    /// Ends every lease of a session, which stays open. The owner calls it when the party values of the session change, so that a
    /// lease never passes from one user to the next.
    /// </summary>
    /// <param name="session">The number of the session; a closed or unknown one holds none.</param>
    /// <returns>The number of leases ended.</returns>
    public int ReleaseSession(long session)
    {
        Advance();
        if (_beginning?.Session.Number == session) _beginning.Ended = true;
        return End(_leases.FindAll(lease => lease.Session.Number == session));
    }

    /// <summary>
    /// Ends the leases on entries that the owner removed from the leased type; a new entry of the same id starts without one.
    /// The removed list of a <see cref="IGesStoreListener"/> of the leased type fits.
    /// </summary>
    /// <param name="entries">The removed entries; handles of other types, attached ones included, are ignored.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entries"/> or one of them is <see langword="null"/>.</exception>
    public void Removed(IReadOnlyList<GesHandle> entries)
    {
        if (entries is null) throw new ArgumentNullException(nameof(entries));
        foreach (var entry in entries)
            if (entry is null) throw new ArgumentNullException(nameof(entries));
        Advance();
        List<Lease>? removed = null;
        foreach (var entry in entries)
        {
            if (!string.Equals(entry.TypeName, Type.Root!.Name, StringComparison.Ordinal)) continue;
            if (_beginning is { } beginning && GesHandle.KeyEquals(beginning.Entry.Id, entry.Id)) beginning.Ended = true;
            if (Find(entry) is { } lease && removed?.Contains(lease) != true) (removed ??= new List<Lease>()).Add(lease);
        }

        if (removed is not null) End(removed);
    }

    /// <summary>
    /// Ends every lease whose deadline is reached, the earliest deadline first and equal ones in the order the leases began. A
    /// call after <see cref="NextDeadline"/> is enough for the listeners to hear it in time; a late one changes no decision.
    /// Without a due lease it allocates nothing.
    /// </summary>
    public void Advance()
    {
        if (_leases.Count == 0) return;
        var now = _clock.ElapsedMicroseconds;
        if (now < NextDeadline) return;
        var due = new List<Lease>();
        foreach (var lease in _leases)
        {
            if (now < lease.Deadline) continue;
            var position = due.Count;
            while (position > 0 && due[position - 1].Deadline > lease.Deadline) position--;
            due.Insert(position, lease);
        }

        End(due);
    }

    /// <summary>
    /// Attaches a listener, which from then on hears every lease that begins as a created entry of the lease type and every one
    /// that ends as a removed one, never as a changed one: a lease that passes to another session is removed first and created in
    /// a second call. During a call <see cref="Resolver"/> holds the entries as that change left them, apart from later ends,
    /// which the listener hears next. An attached listener stays attached.
    /// </summary>
    /// <param name="listener">The listener; what it throws goes to <see cref="IGesLeasePolicy.Failed"/>, and the others still hear the change.</param>
    /// <exception cref="ArgumentNullException"><paramref name="listener"/> is <see langword="null"/>.</exception>
    public void Attach(IGesStoreListener listener)
    {
        if (listener is null) throw new ArgumentNullException(nameof(listener));
        if (!IsAttached(listener)) _listeners = [.. _listeners, listener];
    }

    /// <summary>Detaches a listener, which hears nothing more; an unknown one is ignored.</summary>
    /// <param name="listener">The listener.</param>
    /// <exception cref="ArgumentNullException"><paramref name="listener"/> is <see langword="null"/>.</exception>
    public void Detach(IGesStoreListener listener)
    {
        if (listener is null) throw new ArgumentNullException(nameof(listener));
        _listeners = Array.FindAll(_listeners, other => !ReferenceEquals(other, listener));
    }

    private bool IsAttached(IGesStoreListener listener) => Array.Exists(_listeners, other => ReferenceEquals(other, listener));

    private bool IsLeaseType(string typeName) => string.Equals(typeName, Type.Name, StringComparison.Ordinal);

    private Lease? Find(GesHandle entry)
        => (IsLeaseType(entry.TypeName) || _covered.Contains(entry.TypeName)) && _byEntry.TryGetValue(entry, out var lease) ? lease : null;

    // Whether another session than the given one holds the lease of an entry, or of any entry without one, as `remove all` names them.
    private bool IsHeldByAnother(GesHandle? entry, long session)
    {
        if (entry is not null) return _byEntry.TryGetValue(entry, out var lease) && lease.Session.Number != session;
        foreach (var other in _leases)
            if (other.Session.Number != session) return true;
        return false;
    }

    // The operand that asks for an idle time, as ReadOperand takes it.
    internal static GesValue IdleOperand(long microseconds) => microseconds % 1_000_000 == 0
        ? GesValue.GesInteger(microseconds / 1_000_000, GesQuantityUnit.UnitSecond)
        : GesValue.GesFloat(microseconds / 1_000_000d, GesQuantityUnit.UnitSecond);

    // Reads what a set asks for: nothing, the Tag #acted, or a time greater than zero, which only shortens `idle`.
    private static bool ReadOperand(GesValue operand, ref bool acted, ref long idle)
    {
        if (operand.IsNothing) return true;
        if (operand.ValueKind == GesBytecodeTypeKind.Tag) return acted = string.Equals(operand.TextValue, "acted", StringComparison.Ordinal);
        if (operand.Unit != GesQuantityUnit.UnitSecond) return false;
        if (operand.ValueKind == GesBytecodeTypeKind.Integer)
        {
            var seconds = operand.AsInteger();
            if (seconds <= 0) return false;
            if (seconds < idle / 1_000_000 + 1) idle = Math.Min(idle, seconds * 1_000_000);
            return true;
        }

        if (operand.ValueKind != GesBytecodeTypeKind.Float || !(operand.AsNumber() > 0)) return false;
        var rounded = Math.Ceiling(operand.AsNumber() * 1_000_000);
        if (rounded < idle) idle = Math.Max(1, (long)rounded);
        return true;
    }

    // Asks the policy about the lease that would begin and checks the record it grants and the sender's right to it; null when
    // it failed.
    private GesLeaseDecision? Decide(GesLeaseRequest request, Lease lease, Func<GesValue, bool>? mayHold)
    {
        _deciding = true;
        try
        {
            var decision = _policy.Decide(request) ?? throw new InvalidOperationException("The policy gave no decision.");
            if (decision.Answered is not null) return decision;
            lease.State = GesHandleStates.Checked(Type, decision.State);
            return mayHold is null || mayHold(lease.State) ? decision : GesLeaseDecision.NoRight;
        }
        catch (Exception exception)
        {
            _policy.Failed(exception);
            return null;
        }
        finally
        {
            _deciding = false;
        }
    }

    // Ends the lease that stands in the way and begins the granted one, as two changes, unless a callback called it off or the
    // time that passed ended the session's right to it.
    private GesChangeDecision Begin(Lease lease, long idle, long grace)
    {
        lease.Decided = true;
        Advance();
        if (lease.IsCalledOff) return Refused;
        if (Find(lease.Entry) is { } current) End([current]);
        if (lease.IsCalledOff) return Refused;
        lease.Idle = idle;
        lease.Grace = Math.Min(Type.GraceMicroseconds, grace);
        lease.ActedAt = _clock.ElapsedMicroseconds;
        lease.Session.Leases++;
        _byEntry.Add(lease.Entry, lease);
        _leases.Add(lease);
        _beginning = null;
        Refresh();
        Report([lease.Entry], []);
        return lease.Ended ? Refused : GesChangeDecision.Accept;
    }

    // Calls off the granted lease that has not begun yet.
    private bool CallOff(bool named)
    {
        if (!named || _beginning is not { Decided: true, Ended: false }) return false;
        _beginning.Ended = true;
        return true;
    }

    private bool Names(GesHandle entry)
        => _beginning is { } beginning && (IsLeaseType(entry.TypeName) || _covered.Contains(entry.TypeName)) && GesHandle.KeyEquals(beginning.Entry.Id, entry.Id);

    // Ends the leases in the given order as one change, apart from those that ended already, and returns their number.
    private int End(List<Lease> leases)
    {
        var entries = new List<GesHandle>(leases.Count);
        foreach (var lease in leases)
        {
            if (lease.Ended) continue;
            lease.Ended = true;
            lease.Session.Leases--;
            _byEntry.Remove(lease.Entry);
            _leases.Remove(lease);
            entries.Add(lease.Entry);
        }

        if (entries.Count == 0) return 0;
        Refresh();
        Report([], entries.ToArray());
        return entries.Count;
    }

    // Computes every deadline and the next one.
    private void Refresh()
    {
        var next = long.MaxValue;
        foreach (var lease in _leases)
        {
            lease.Deadline = After(lease.ActedAt, lease.Idle);
            if (lease.Session.Suspended) lease.Deadline = Math.Min(lease.Deadline, After(lease.Session.SuspendedAt, lease.Grace));
            next = Math.Min(next, lease.Deadline);
        }

        NextDeadline = next;
    }

    private static long After(long start, long time) => time > long.MaxValue - start ? long.MaxValue : start + time;

    // Reports a change to every listener; one that a listener causes meanwhile follows once everybody heard this one.
    private void Report(GesHandle[] created, GesHandle[] removed)
    {
        _changes.Enqueue((created, removed));
        if (_reporting) return;
        _reporting = true;
        try
        {
            while (_changes.Count > 0)
            {
                var change = _changes.Dequeue();
                var began = GesReadOnlyArray<GesHandle>.FromOwnedArray(change.Created);
                var ended = GesReadOnlyArray<GesHandle>.FromOwnedArray(change.Removed);
                foreach (var listener in _listeners)
                {
                    if (!IsAttached(listener)) continue;
                    try
                    {
                        listener.StoreChanged(Type.Name, began, GesReadOnlyArray<GesHandle>.FromOwnedArray([]), ended);
                    }
                    catch (Exception exception)
                    {
                        _policy.Failed(exception);
                    }
                }
            }
        }
        finally
        {
            _reporting = false;
        }
    }

    private GesHandle Root(GesHandle entry) => GesHandle.Create(Type.Root!.Name, entry.Id);

    private GesLeaseHolder Holder(Lease lease) => new(Root(lease.Entry), lease.Session.Number, lease.State, lease.Session.Suspended);

    private sealed class Session(long number)
    {
        internal long Number { get; } = number;

        internal bool Suspended { get; set; }

        internal long SuspendedAt { get; set; }

        internal bool Closed { get; set; }

        internal int Leases { get; set; }
    }

    private sealed class Lease(GesHandle entry, Session session)
    {
        internal GesHandle Entry { get; } = entry;

        internal Session Session { get; } = session;

        internal GesValue State { get; set; }

        internal long Idle { get; set; }

        internal long Grace { get; set; }

        internal long ActedAt { get; set; }

        internal long Deadline { get; set; }

        // Whether the policy granted it.
        internal bool Decided { get; set; }

        internal bool Ended { get; set; }

        internal bool IsCalledOff => Ended || Session.Closed || Session.Suspended;
    }

    // Compares entries by their root's id alone, so that handles of every covered type find the lease.
    private sealed class EntryComparer : IEqualityComparer<GesHandle>
    {
        internal static EntryComparer Instance { get; } = new();

        public bool Equals(GesHandle? left, GesHandle? right) => GesHandle.KeyEquals(left!.Id, right!.Id);

        public int GetHashCode(GesHandle handle)
            => handle.Id.ValueKind == GesBytecodeTypeKind.Integer ? handle.Id.AsInteger().GetHashCode() : StringComparer.Ordinal.GetHashCode(handle.Id.TextValue);
    }

    // The entries of the lease type as their owner reads them.
    private sealed class Source(GesLeases leases, bool advances) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call)
        {
            if (call is null) throw new ArgumentNullException(nameof(call));
            if (advances) leases.Advance();
            if (leases.IsLeaseType(call.Handle.TypeName) && leases.Find(call.Handle) is { } lease) call.SetState(lease.State);
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle> Handles(GesHandle? root)
        {
            if (advances) leases.Advance();
            if (root is not null) return leases.Find(root) is { } lease ? [lease.Entry] : [];
            var entries = new GesHandle[leases._leases.Count];
            for (var index = 0; index < entries.Length; index++) entries[index] = leases._leases[index].Entry;
            return entries;
        }
    }
}

/// <summary>
/// The application's side of <see cref="GesLeases"/> (specs/HostRuntime.md#lease-policy): it grants, takes over and refuses
/// leases and hears what went wrong in its callbacks.
/// </summary>
public interface IGesLeasePolicy
{
    /// <summary>
    /// Decides whether a lease begins. It is asked only when one would: not for a holder that acquires or acts again, a release
    /// or a session at its limit. It may call the leases back, except for <see cref="GesLeases.Request"/>.
    /// </summary>
    /// <param name="request">Who wants the lease of which entry, and who holds it.</param>
    /// <returns>The decision; <see langword="null"/> and any exception refuse the lease and go to <see cref="Failed"/>.</returns>
    GesLeaseDecision Decide(GesLeaseRequest request);

    /// <summary>
    /// Hears a failure that no caller sees: an exception of <see cref="Decide"/>, a granted record that does not fit the lease
    /// type's state (<see cref="GesFatalRuntimeException"/> with <c>runtime.invalidHandleState</c>), which refuses the lease, or an
    /// exception of a listener, which changes nothing. It must not throw. The default ignores it.
    /// </summary>
    /// <param name="exception">The failure.</param>
    void Failed(Exception exception)
    {
    }
}

/// <summary>A lease that would begin, which an <see cref="IGesLeasePolicy"/> decides.</summary>
public sealed class GesLeaseRequest
{
    private static readonly GesValue NoPartyValues = GesValue.GesMap([], []);

    internal GesLeaseRequest(GesHandle entry, long session, int party, GesValue partyValues, long idleMicroseconds, bool takeOver, GesLeaseHolder? holder)
    {
        Entry = entry;
        Session = session;
        Party = party;
        PartyValues = partyValues.IsNothing ? NoPartyValues : partyValues;
        IdleMicroseconds = idleMicroseconds;
        TakeOver = takeOver;
        Holder = holder;
    }

    /// <summary>Gets the entry to lease, a handle of the leased type; whether it exists is the application's matter.</summary>
    public GesHandle Entry { get; }

    /// <summary>Gets the number of the session that asks.</summary>
    public long Session { get; }

    /// <summary>Gets the host-local party number of the request's author.</summary>
    public int Party { get; }

    /// <summary>Gets the party values of the sender, a Map from each name to its value; empty without any.</summary>
    public GesValue PartyValues { get; }

    /// <summary>Gets the <c>idle</c> time the lease would have in whole microseconds: the sender's wish, at most the type's.</summary>
    public long IdleMicroseconds { get; }

    /// <summary>Gets whether the sender asks to take the lease from its holder.</summary>
    public bool TakeOver { get; }

    /// <summary>Gets the other session that holds the lease, which a grant ends; <see langword="null"/> for a free entry.</summary>
    public GesLeaseHolder? Holder { get; }
}

/// <summary>The decision of an <see cref="IGesLeasePolicy"/>.</summary>
public sealed class GesLeaseDecision
{
    private GesLeaseDecision(GesChangeDecision? answered, GesValue state, long idle, long grace)
    {
        Answered = answered;
        State = state;
        Idle = idle;
        Grace = grace;
    }

    /// <summary>Gets the decision that somebody else keeps the entry: the request is rejected with <see cref="GesTransactionReason.Leased"/>.</summary>
    public static GesLeaseDecision Leased { get; } = new(GesChangeDecision.Answer(GesTransactionReason.Leased, null, true), default, 0, 0);

    /// <summary>Creates the decision that the lease begins, after that of another holder ended.</summary>
    /// <param name="state">The record of the holder, a Record of the lease type's state schema, which everybody who reads the lease sees.</param>
    /// <param name="idleMicroseconds">
    /// A shorter <c>idle</c> time in microseconds; a longer one than the request's counts as that, one below 1 as 1.
    /// </param>
    /// <param name="graceMicroseconds">A shorter <c>grace</c> time in microseconds; a longer one than the type's counts as that, a negative one as 0.</param>
    /// <returns>The decision.</returns>
    public static GesLeaseDecision Grant(GesValue state, long idleMicroseconds = long.MaxValue, long graceMicroseconds = long.MaxValue)
        => new(null, state, Math.Max(1, idleMicroseconds), Math.Max(0, graceMicroseconds));

    /// <summary>Creates the decision that the sender gets no lease: the request is rejected with <see cref="GesTransactionReason.Refused"/>.</summary>
    /// <param name="detail">An optional tag name, without <c>#</c>, that tells the sender why.</param>
    /// <returns>The decision.</returns>
    /// <exception cref="ArgumentException">The detail is no tag name.</exception>
    public static GesLeaseDecision Refuse(string? detail = null) => new(GesChangeDecision.Reject(GesTransactionReason.Refused, detail), default, 0, 0);

    // The decision on a grant whose record the sender has no right to hold (specs/Network.md#lease-requests-on-a-connection).
    internal static GesLeaseDecision NoRight { get; } = new(GesChangeDecision.Answer(GesTransactionReason.NoRight, null, true), default, 0, 0);

    // The answer of a decision that begins no lease; null for a grant.
    internal GesChangeDecision? Answered { get; }

    internal GesValue State { get; }

    internal long Idle { get; }

    internal long Grace { get; }
}

/// <summary>The holder of a lease at one moment.</summary>
public sealed class GesLeaseHolder
{
    internal GesLeaseHolder(GesHandle entry, long session, GesValue state, bool suspended)
    {
        Entry = entry;
        Session = session;
        State = state;
        Suspended = suspended;
    }

    /// <summary>Gets the leased entry, a handle of the leased type.</summary>
    public GesHandle Entry { get; }

    /// <summary>Gets the number of the session that holds the lease.</summary>
    public long Session { get; }

    /// <summary>Gets the record the application granted, with the defaults of its schema.</summary>
    public GesValue State { get; }

    /// <summary>Gets whether the session was suspended.</summary>
    public bool Suspended { get; }
}
