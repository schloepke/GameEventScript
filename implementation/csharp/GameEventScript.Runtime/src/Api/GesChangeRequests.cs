// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>The verb of one operation of a change request, as the transaction block verbs of the same name write it.</summary>
public enum GesChangeVerb
{
    /// <summary>Sets a field, a list element or, without a field, the whole entry; Nothing resets a field to its default.</summary>
    Set,

    /// <summary>Adds a number to a field or list element, or to every element of a list field.</summary>
    Add,

    /// <summary>Subtracts a number from a field or list element, or from every element of a list field.</summary>
    Subtract,

    /// <summary>Multiplies a field or list element, or every element of a list field, by a unitless factor or a percentage.</summary>
    Scale,

    /// <summary>Raises a field or list element to at least the operand.</summary>
    Raise,

    /// <summary>Lowers a field or list element to at most the operand.</summary>
    Lower,

    /// <summary>Appends the operand to a list field.</summary>
    Append,

    /// <summary>Removes the first element of a list field.</summary>
    RemoveFirst,

    /// <summary>Removes the entry.</summary>
    Remove,

    /// <summary>Removes every entry of the type or, with a root handle as the entry, every part of that root.</summary>
    RemoveAll,
}

/// <summary>The form of a <see cref="GesChangeBase"/>.</summary>
public enum GesChangeBaseKind
{
    /// <summary>The writer read the entry and found it missing.</summary>
    Absent,

    /// <summary>The value's canonical encoding of at most 8 bytes.</summary>
    Bytes,

    /// <summary>The FNV-1a 64 hash of a longer canonical encoding.</summary>
    Hash,
}

/// <summary>
/// The value a writer read before it changed an entry or a place in it (specs/HostRuntime.md#change-bases): the owner
/// compares it with the current value to find concurrent changes.
/// </summary>
public sealed class GesChangeBase : IEquatable<GesChangeBase>
{
    private readonly byte[] _bytes;

    // What Of made the base from; null for a base from bytes or a hash, as a network gives it. It only lets a check accept without
    // encoding the current value again, and it is no part of the base: equality, the hash code and the network do not see it.
    private Origin? _origin;

    private GesChangeBase(GesChangeBaseKind kind, byte[] bytes, ulong hash)
    {
        Kind = kind;
        _bytes = bytes;
        Hash = hash;
    }

    // The type, the state Record and the path of a base. The reference keeps the Record alive, so that no other one can take its
    // place in memory while the base compares it by identity.
    private sealed class Origin(GesHandleType type, GesCustomObject state, in GesChangePath path)
    {
        internal readonly GesHandleType Type = type;
        internal readonly GesCustomObject State = state;
        internal readonly GesChangePath Path = path;
    }

    // Whether the base was made of the committed state of the entry at the slot, for the same place. Records never change, so the
    // current value of the place then has this very base. False says nothing.
    internal bool IsOfCurrent(GesInternalStore store, int slot, in GesChangePath path) =>
        _origin is { } origin && store.OwnStorage && ReferenceEquals(origin.Type, store.Type) && store.HoldsState(slot, origin.State) && origin.Path.IsSame(path);

    /// <summary>Gets the base of an entry that the writer read as missing.</summary>
    public static GesChangeBase Absent { get; } = new(GesChangeBaseKind.Absent, [], 0);

    /// <summary>Creates a base from a canonical encoding of at most 8 bytes.</summary>
    /// <param name="bytes">The encoding; the base copies it.</param>
    /// <returns>The base.</returns>
    /// <exception cref="ArgumentException">The encoding is longer than 8 bytes.</exception>
    public static GesChangeBase FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxBytes) throw new ArgumentException($"A base holds at most {MaxBytes} bytes; a longer encoding is hashed.", nameof(bytes));
        return new GesChangeBase(GesChangeBaseKind.Bytes, bytes.ToArray(), 0);
    }

    /// <summary>Creates a base from the FNV-1a 64 hash of a canonical encoding longer than 8 bytes.</summary>
    /// <param name="hash">The hash.</param>
    /// <returns>The base.</returns>
    public static GesChangeBase FromHash(ulong hash) => new(GesChangeBaseKind.Hash, [], hash);

    /// <summary>
    /// Computes the base of an entry or of a place in it from the state a writer read, exactly as a host computes
    /// the bases of the operations it routes (specs/HostRuntime.md#change-bases), so that a writer without a script host
    /// can send them with its own <see cref="GesChangeOperation"/>s.
    /// </summary>
    /// <remarks>
    /// The state is the value read before the change, not the edited copy, and always the whole state: defaults, sibling
    /// defaults and the filling of fixed Lists come from it. The base of a path also comes from a copy that holds only some
    /// fields, such as a projection's Record, for a top-level field the copy takes by its bare name; a whole-entry base needs the
    /// full state as the owner holds it: a Map or Record that holds every stored field of the state schema, where only an
    /// optional field may be left out. Below a List element the base is that of the whole element, which the method finds itself:
    /// pass the path of the operation. Which operations carry a base remains the caller's choice: none does whose
    /// place an earlier operation of the request already replaced. The base keeps the state alive, which lets a host that stores
    /// the entry itself accept it without computing the current base; for a base to keep for long, make one of its
    /// <see cref="Bytes"/> or <see cref="Hash"/>.
    /// </remarks>
    /// <param name="type">The handle type of the entry.</param>
    /// <param name="state">The state the writer read; Nothing for an entry it read as missing.</param>
    /// <param name="path">
    /// The <see cref="GesChangeOperation.Path"/> of the operation, such as <c>card.bio</c>; <see langword="null"/> for the whole
    /// entry.
    /// </param>
    /// <returns>
    /// <see cref="Absent"/> for a Nothing state and for a path below an optional record the state does not hold; otherwise the
    /// canonical encoding, or its hash, of the state, the value at the path or the first List element on it.
    /// <see langword="null"/> when the state has no base there: a name that is no stored field, such as a computed field, a path
    /// through something other than a record or one element of a List, an element beyond the List, or a value that cannot be
    /// encoded.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The path is no change path, the type has no state, or a whole-entry base is asked of a Record of another type,
    /// such as a projection's, or of a Map or Record that lacks a stored field that is not optional, such as a draft of the
    /// edited fields, either of which would give a base that never matches.
    /// </exception>
    public static GesChangeBase? Of(GesHandleType type, GesValue state, string? path = null)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        var target = GesChangeOperation.Parsed(path);
        if (type.Resolved.State is not { } schema) throw new ArgumentException($"'@{type.Name}' has no state.", nameof(type));
        if (state.IsNothing) return Absent;
        if (path is null && state.CustomTypeName is { } name && name != schema.Name)
            throw new ArgumentException($"A whole-entry base needs the state ':{schema.Name}', not a value of ':{name}'.", nameof(state));
        // A whole-entry base encodes the state as the owner holds it, with every stored field present; a field a partial Map
        // or Record leaves out would take its default here and give a base the owner never computes.
        if (path is null && state.AsMap() is { } fields)
            foreach (var declared in schema.Fields)
                if (declared.Marker != GesSchemaFieldMarker.Optional && !fields.ContainsKey(declared.Name))
                    throw new ArgumentException($"A whole-entry base needs every stored field of ':{schema.Name}'; the state lacks '{declared.Name}'.", nameof(state));
        var made = GesSchemaValues.ChangeBase(type, state, target);
        // Only a Record with its fields can be the state a host stores; a lazy one never is. Data of no declared schema may hold
        // external values, whose fields change under the same Record.
        if (made is not null && made.Kind != GesChangeBaseKind.Absent && state.ObjectValue is GesCustomObject { Lazy: null } record && GesStatePlan.Of(type) is { HasFreeData: false })
            made._origin = new Origin(type, record, target);
        return made;
    }

    /// <summary>The most bytes a <see cref="GesChangeBaseKind.Bytes"/> base holds.</summary>
    public const int MaxBytes = 8;

    /// <summary>Gets the form of the base.</summary>
    public GesChangeBaseKind Kind { get; }

    /// <summary>Gets the encoding of a <see cref="GesChangeBaseKind.Bytes"/> base; empty for the other forms.</summary>
    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>Gets the hash of a <see cref="GesChangeBaseKind.Hash"/> base; 0 for the other forms.</summary>
    public ulong Hash { get; }

    /// <summary>Compares the form and its bytes or hash.</summary>
    /// <param name="other">The other base.</param>
    /// <returns>Whether both are equal.</returns>
    public bool Equals(GesChangeBase? other) => other is not null && Kind == other.Kind && Hash == other.Hash && _bytes.AsSpan().SequenceEqual(other._bytes);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is GesChangeBase other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = (int)Kind * 31 + Hash.GetHashCode();
        foreach (var value in _bytes) hash = hash * 31 + value;
        return hash;
    }
}

/// <summary>One operation of a <see cref="GesChangeRequest"/>: a verb on one entry of a handle type or on a place in its state.</summary>
public sealed class GesChangeOperation
{
    /// <summary>Creates an operation.</summary>
    /// <param name="verb">The verb.</param>
    /// <param name="typeName">The handle type the operation changes, without <c>@</c>.</param>
    /// <param name="entry">
    /// The entry; its version, ref and projection are ignored. <see cref="GesChangeVerb.RemoveAll"/> takes
    /// <see langword="null"/> for the whole type or a handle of the type's root for that root's parts.
    /// </param>
    /// <param name="path">
    /// The place in the entry's state the verb changes (specs/HostRuntime.md#change-paths), such as <c>health</c>,
    /// <c>card.bio</c>, <c>tags[2]</c> or <c>steps[3].name</c>; <see langword="null"/> for a whole-entry
    /// <see cref="GesChangeVerb.Set"/>, <see cref="GesChangeVerb.Remove"/> and <see cref="GesChangeVerb.RemoveAll"/>.
    /// </param>
    /// <param name="operand">The value the verb writes or combines; Nothing for verbs without one.</param>
    /// <param name="base">
    /// The value the writer read before the operation; <see langword="null"/> for none. Only <see cref="GesChangeVerb.Set"/>,
    /// <see cref="GesChangeVerb.RemoveFirst"/> and <see cref="GesChangeVerb.Remove"/> carry one, and below a List element every
    /// verb, whose base is that of the whole element.
    /// </param>
    /// <param name="projection">
    /// The name of the view whose rights the operation uses, without <c>:</c>: a projection, or the state schema for the full
    /// state; empty to name none (specs/Network.md#rights-to-change). <paramref name="path"/> names a place of the state, also
    /// through a projection that renames the field.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> or <paramref name="projection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The verb is undefined, the path is no change path, the entry or path does not fit the verb, the entry names another
    /// type, or the verb carries no base there.
    /// </exception>
    public GesChangeOperation(GesChangeVerb verb, string typeName, GesHandle? entry, string? path, GesValue operand, GesChangeBase? @base = null, string projection = "")
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        if (projection is null) throw new ArgumentNullException(nameof(projection));
        if (verb is < GesChangeVerb.Set or > GesChangeVerb.RemoveAll) throw new ArgumentException($"The verb {verb} is not defined.", nameof(verb));
        var target = Parsed(path);
        var whole = verb is GesChangeVerb.Remove or GesChangeVerb.RemoveAll;
        if (verb != GesChangeVerb.RemoveAll)
        {
            if (entry is null) throw new ArgumentException($"The verb {verb} needs an entry.", nameof(entry));
            if (!string.Equals(entry.TypeName, typeName, StringComparison.Ordinal))
                throw new ArgumentException($"The entry is a handle of @{entry.TypeName}, not of @{typeName}.", nameof(entry));
        }

        if (path is null ? !whole && verb != GesChangeVerb.Set : whole)
            throw new ArgumentException(whole ? $"The verb {verb} takes no path." : $"The verb {verb} needs a path.", nameof(path));
        if (verb is GesChangeVerb.Append or GesChangeVerb.RemoveFirst && target.EndsInElement)
            throw new ArgumentException($"The verb {verb} takes the path of a List, not of an element.", nameof(path));
        if (@base is not null && !CarriesBase(verb, target)) throw new ArgumentException($"The verb {verb} carries no base here.", nameof(@base));
        Verb = verb;
        TypeName = typeName;
        Entry = entry is not null && (entry.HasVersion || !entry.Ref.IsNothing || entry.Projection.Length > 0) ? entry.WithView(default, "") : entry;
        (_name, _index, _rest) = (target.Name, target.Index, target.Rest);
        Operand = operand;
        Base = @base;
        Projection = projection;
    }

    // An operation a routed block records, whose entry and path already fit the verb.
    internal GesChangeOperation(GesChangeVerb verb, string typeName, GesHandle? entry, in GesChangePath target, in GesValue operand, GesChangeBase? @base, string projection)
    {
        Verb = verb;
        TypeName = typeName;
        Entry = entry;
        (_name, _index, _rest) = (target.Name, target.Index, target.Rest);
        Operand = operand;
        Base = @base;
        Projection = projection;
    }

    // The parsed path of an argument; the default path, the whole entry, for null.
    internal static GesChangePath Parsed(string? path) =>
        path is null ? default : GesChangePath.Parse(path) ?? throw new ArgumentException("The text is no change path, such as 'card.bio' or 'tags[2]'.", nameof(path));

    // The verbs that replace or remove one value, whose writer's read the owner can check (specs/HostRuntime.md#change-bases).
    // Below a List element every verb does: its index may name another element by then.
    internal static bool CarriesBase(GesChangeVerb verb, in GesChangePath target) =>
        verb is GesChangeVerb.Set or GesChangeVerb.RemoveFirst or GesChangeVerb.Remove || target.IsBelowElement;

    // Whether the operation replaces all that the base of a place of an entry covers, so that a later operation of the same
    // request there needs none (specs/HostRuntime.md#change-bases).
    internal bool Replaces(string typeName, GesHandle entry, in GesChangePath path) => Verb switch
    {
        GesChangeVerb.Set or GesChangeVerb.RemoveFirst => string.Equals(TypeName, typeName, StringComparison.Ordinal) && Target.Covers(path) && entry.Equals(Entry),
        GesChangeVerb.Remove => string.Equals(TypeName, typeName, StringComparison.Ordinal) && entry.Equals(Entry),
        GesChangeVerb.RemoveAll => string.Equals(TypeName, typeName, StringComparison.Ordinal) && (Entry is null || GesHandle.KeyEquals(Entry.Id, entry.Id)),
        _ => false,
    };

    /// <summary>Gets the verb.</summary>
    public GesChangeVerb Verb { get; }

    /// <summary>Gets the handle type the operation changes, without <c>@</c>.</summary>
    public string TypeName { get; }

    /// <summary>Gets the entry, without version, ref or projection; for <see cref="GesChangeVerb.RemoveAll"/> the root or <see langword="null"/>.</summary>
    public GesHandle? Entry { get; }

    /// <summary>
    /// Gets the place in the entry's state the operation changes, such as <c>card.bio</c> or <c>tags[2]</c>
    /// (specs/HostRuntime.md#change-paths), or <see langword="null"/> for the whole entry. The text of a path of several parts is
    /// built on each call.
    /// </summary>
    public string? Path => Target.Text;

    // The parsed path, whose parts the operation holds itself: the index shares a word with the verb.
    internal GesChangePath Target => new(_name, _index, _rest);

    private readonly string? _name;
    private readonly int _index;
    private readonly GesChangePathStep[]? _rest;

    /// <summary>Gets the operand; Nothing for verbs without one.</summary>
    public GesValue Operand { get; }

    /// <summary>Gets the value the writer read before the operation, or <see langword="null"/> when it carries none.</summary>
    public GesChangeBase? Base { get; }

    /// <summary>
    /// Gets the name of the view the operation changes the entry through, without <c>:</c>; empty when it names none: the full
    /// state, else the only view (specs/Network.md#choosing-a-view). A connection that received the operation names the
    /// projection of its store and leaves the full state empty. The checks of a host do not read it.
    /// </summary>
    public string Projection { get; }
}

/// <summary>
/// A change request to the owner of external handle types (specs/HostRuntime.md#change-requests): the operations of one
/// writer's transaction block, which the owner applies whole or rejects whole.
/// </summary>
public sealed class GesChangeRequest
{
    /// <summary>Creates a change request.</summary>
    /// <param name="author">The host-local party number of the writer; at least 1, since 0 is the owner itself.</param>
    /// <param name="transaction">The writer's own transaction id of the block; at least 1.</param>
    /// <param name="operations">The operations in block order; the request copies them.</param>
    /// <param name="overwrite">Whether the block was a <c>transaction overwrite</c> block, whose operations carry no base.</param>
    /// <param name="key">
    /// The idempotency key of a <c>keyed by</c> block (specs/HostRuntime.md#idempotency-keys): a Text of 1 to 128 UTF-8 bytes
    /// or an integral unitless Number in Int64; Nothing, the default, for none. An integral binary64 key becomes an Int64.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="operations"/> or one of them is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="author"/> or <paramref name="transaction"/> is less than 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="operations"/> is empty, or <paramref name="key"/> is no idempotency key.</exception>
    public GesChangeRequest(int author, long transaction, IReadOnlyList<GesChangeOperation> operations, bool overwrite = false, GesValue key = default)
    {
        if (author < 1) throw new ArgumentOutOfRangeException(nameof(author), "The author of a change request is a party number of at least 1.");
        if (transaction < 1) throw new ArgumentOutOfRangeException(nameof(transaction), "A transaction id is at least 1.");
        if (operations is null) throw new ArgumentNullException(nameof(operations));
        if (operations.Count == 0) throw new ArgumentException("A change request has at least one operation.", nameof(operations));
        var copy = new GesChangeOperation[operations.Count];
        for (var index = 0; index < copy.Length; index++) copy[index] = operations[index] ?? throw new ArgumentNullException(nameof(operations));
        Author = author;
        Transaction = transaction;
        Operations = GesReadOnlyArray<GesChangeOperation>.FromOwnedArray(copy);
        Overwrite = overwrite;
        if (key.Kind == GesBytecodeTypeKind.Nothing) return;
        IdempotencyKey = GesIdempotencyKeys.KeyOf(author, key) ?? throw new ArgumentException("An idempotency key is a Text of 1 to 128 UTF-8 bytes or an integral unitless Number in Int64.", nameof(key));
        Key = IdempotencyKey.Value.Value;
    }

    /// <summary>Gets the host-local party number of the writer.</summary>
    public int Author { get; }

    /// <summary>Gets the writer's own transaction id of the block.</summary>
    public long Transaction { get; }

    /// <summary>Gets the operations in block order.</summary>
    public IReadOnlyList<GesChangeOperation> Operations { get; }

    /// <summary>Gets whether the block was a <c>transaction overwrite</c> block, whose operations carry no base.</summary>
    public bool Overwrite { get; }

    /// <summary>
    /// Gets the idempotency key of a <c>keyed by</c> block: a Text or an Int64 Number; Nothing without a key. The owner
    /// answers a repeat of the same author and key with the first result (specs/HostRuntime.md#idempotency-keys).
    /// </summary>
    public GesValue Key { get; }

    // The key with its author, which the owner's key table holds; null without a key.
    internal GesIdempotencyKey? IdempotencyKey { get; }

    /// <summary>
    /// Gives a copy of the request that names the session of its sender in the leases of a type, which a host with these leases
    /// checks (specs/HostRuntime.md#leases-in-a-host). A network connection names the sessions of the requests it receives itself.
    /// </summary>
    /// <param name="leaseType">The lease type, <see cref="GesLeases.Type"/>.</param>
    /// <param name="session">The number of the session; 0 for none, which holds no lease.</param>
    /// <returns>The copy; the request stays as it is.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="leaseType"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="session"/> is negative.</exception>
    /// <exception cref="ArgumentException">The type is no lease type.</exception>
    public GesChangeRequest WithLeaseSession(GesHandleType leaseType, long session)
    {
        if (leaseType is null) throw new ArgumentNullException(nameof(leaseType));
        if (session < 0) throw new ArgumentOutOfRangeException(nameof(session), "A session number is not negative.");
        if (!leaseType.IsLease) throw new ArgumentException($"'@{leaseType.Name}' is no lease type.", nameof(leaseType));
        var copy = (GesChangeRequest)MemberwiseClone();
        copy._leaseSessions = new Dictionary<string, long>(_leaseSessions ?? [], StringComparer.Ordinal) { [leaseType.Name] = session };
        return copy;
    }

    /// <summary>Gets the sender's session in the leases of a type.</summary>
    /// <param name="leaseType">The lease type.</param>
    /// <returns>The number of the session, or 0 for a request without one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="leaseType"/> is <see langword="null"/>.</exception>
    public long LeaseSession(GesHandleType leaseType)
    {
        if (leaseType is null) throw new ArgumentNullException(nameof(leaseType));
        return _leaseSessions is not null && _leaseSessions.TryGetValue(leaseType.Name, out var session) ? session : 0;
    }

    // The sender's sessions by lease type name; null without any, never changed once set.
    private Dictionary<string, long>? _leaseSessions;

    // The issues of a request that the network would have refused and passes on only because the owner's
    // host knows its key (specs/Network.md#rights-to-change): the host answers the repeat, but rejects the request with
    // RefusedReason when the key is free again by then. Null for every other request.
    internal IReadOnlyList<GesChangeIssue>? Refused { get; init; }

    /// <summary>
    /// Maps issues at places of entries to the issues of the operations they concern (specs/HostRuntime.md#issues-at-places),
    /// by the rule the host applies to a change request handler's <c>refuse</c>: an issue concerns each operation on its entry
    /// whose path equals its place, lies inside it or contains it, a path-less operation containing every place, and otherwise
    /// the operation on the entry whose path shares the most leading parts with the place, the first of equal ones. An
    /// operation keeps the first issue that concerns it. Pass the result to <see cref="GesChangeDecision.Reject"/>.
    /// </summary>
    /// <param name="places">The issues in the order they are named.</param>
    /// <returns>At most one issue per operation, in ascending operation order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="places"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An issue names no entry or an entry no operation of the request is on.</exception>
    public IReadOnlyList<GesChangeIssue> IssuesAt(IReadOnlyList<GesChangePlaceIssue> places)
    {
        if (places is null) throw new ArgumentNullException(nameof(places));
        var details = new string?[Operations.Count];
        var named = new bool[Operations.Count];
        foreach (var place in places)
            if (place.Entry is null || !GesChangePlaces.Map(Operations, place.Entry, place.Target, place.Detail, details, named))
                throw new ArgumentException("An issue at a place names an entry an operation of the request is on.", nameof(places));
        return GesChangePlaces.Issues(details, named);
    }

    // The reason that goes with Refused: #noRight, or #leased for a request another session's lease stands against.
    internal GesTransactionReason RefusedReason { get; init; } = GesTransactionReason.NoRight;
}

/// <summary>What a change request does to one entry: the state before it and the state it proposes.</summary>
public sealed class GesChangeEntry
{
    internal GesChangeEntry(GesHandle entry, GesValue current, GesValue proposed, IReadOnlyList<string> fields)
    {
        Entry = entry;
        Current = current;
        Proposed = proposed;
        Fields = fields;
    }

    /// <summary>Gets the entry, without version, ref or projection.</summary>
    public GesHandle Entry { get; }

    /// <summary>Gets the entry's state Record before the request; Nothing when the entry is missing.</summary>
    public GesValue Current { get; }

    /// <summary>Gets the state Record the request leaves, normalized by the type's field rules; Nothing when it removes the entry.</summary>
    public GesValue Proposed { get; }

    /// <summary>
    /// Gets the field paths the request writes, in source spelling such as <c>tags[2]</c>, each once and in the order of its
    /// first operation; empty when it creates or removes the whole entry.
    /// </summary>
    public IReadOnlyList<string> Fields { get; }
}

/// <summary>The checked form of a change request that the owner hands its native participant to decide.</summary>
public sealed class GesChangeProposal
{
    internal GesChangeProposal(long transactionId, GesChangeRequest request, IReadOnlyList<GesChangeEntry> changes)
    {
        TransactionId = transactionId;
        Request = request;
        Changes = changes;
    }

    /// <summary>Gets the owner's own transaction id of the request, which <see cref="GameEventScriptHost.AnswerChangeRequest"/> names.</summary>
    public long TransactionId { get; }

    /// <summary>Gets the host-local party number of the writer.</summary>
    public int Author => Request.Author;

    /// <summary>Gets the writer's own transaction id.</summary>
    public long Transaction => Request.Transaction;

    /// <summary>Gets the request as submitted.</summary>
    public GesChangeRequest Request { get; }

    /// <summary>Gets one change per entry the request changes, in the order of the first operation on it.</summary>
    public IReadOnlyList<GesChangeEntry> Changes { get; }
}

/// <summary>How the owner decided a change request.</summary>
public enum GesChangeStatus
{
    /// <summary>The owner applied the whole request.</summary>
    Applied,

    /// <summary>The owner rejected the whole request.</summary>
    Rejected,
}

/// <summary>
/// One issue of a rejected change request (specs/HostRuntime.md#answer-issues): the operation it concerns, by its 0-based
/// position in <see cref="GesChangeRequest.Operations"/>, and an optional detail tag that names the problem, such as
/// <c>displayNameEmpty</c>, which the writer maps to its own text.
/// </summary>
public readonly struct GesChangeIssue : IEquatable<GesChangeIssue>
{
    /// <summary>Creates an issue.</summary>
    /// <param name="operation">The 0-based position of the operation in the request.</param>
    /// <param name="detail">An optional tag name, without <c>#</c>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="operation"/> is negative.</exception>
    /// <exception cref="ArgumentException"><paramref name="detail"/> is no tag name.</exception>
    public GesChangeIssue(int operation, string? detail = null)
    {
        if (operation < 0) throw new ArgumentOutOfRangeException(nameof(operation), "An issue names an operation by its position from 0.");
        if (detail is not null && !GesText.IsTagName(detail)) throw new ArgumentException($"'{detail}' is no tag name.", nameof(detail));
        Operation = operation;
        Detail = detail;
    }

    /// <summary>Gets the 0-based position of the operation in the request.</summary>
    public int Operation { get; }

    /// <summary>Gets the detail tag name, without <c>#</c>, or <see langword="null"/>.</summary>
    public string? Detail { get; }

    /// <inheritdoc/>
    public bool Equals(GesChangeIssue other) => Operation == other.Operation && string.Equals(Detail, other.Detail, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is GesChangeIssue other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Operation, Detail is null ? 0 : StringComparer.Ordinal.GetHashCode(Detail));

    /// <summary>Compares two issues by operation and detail.</summary>
    /// <param name="left">The first issue.</param>
    /// <param name="right">The second issue.</param>
    /// <returns>Whether they are equal.</returns>
    public static bool operator ==(GesChangeIssue left, GesChangeIssue right) => left.Equals(right);

    /// <summary>Compares two issues by operation and detail.</summary>
    /// <param name="left">The first issue.</param>
    /// <param name="right">The second issue.</param>
    /// <returns>Whether they differ.</returns>
    public static bool operator !=(GesChangeIssue left, GesChangeIssue right) => !left.Equals(right);

    // An issue the host made itself: its detail is the reason's tag (specs/HostRuntime.md#answer-issues).
    internal GesChangeIssue(int operation, GesTransactionReason reason)
    {
        Operation = operation;
        Detail = GesTransactionLog.ReasonTag(reason);
    }

    internal static readonly GesChangeIssue[] None = [];

    // No issues, as the list an answer or a result exposes.
    internal static readonly IReadOnlyList<GesChangeIssue> Empty = GesReadOnlyArray<GesChangeIssue>.FromOwnedArray(None);

    // The list view of copied issues.
    internal static IReadOnlyList<GesChangeIssue> View(GesChangeIssue[] issues) => issues.Length == 0 ? Empty : GesReadOnlyArray<GesChangeIssue>.FromOwnedArray(issues);

    // Copies issues for an answer or a decision: in strictly ascending operation order, so at most one per operation; an
    // empty or null list is none.
    internal static GesChangeIssue[] Copy(IReadOnlyList<GesChangeIssue>? issues, string parameter)
    {
        if (issues is null || issues.Count == 0) return None;
        var copy = new GesChangeIssue[issues.Count];
        for (var index = 0; index < copy.Length; index++)
        {
            copy[index] = issues[index];
            if (copy[index].Operation < 0) throw new ArgumentException("An issue names an operation by its position from 0.", parameter);
            if (index > 0 && copy[index].Operation <= copy[index - 1].Operation)
                throw new ArgumentException("Issues name their operations in strictly ascending order.", parameter);
        }

        return copy;
    }

    // Whether every issue names an operation of a request with the given number of operations.
    internal static bool Fit(IReadOnlyList<GesChangeIssue> issues, int operations) => issues.Count == 0 || issues[issues.Count - 1].Operation < operations;
}

/// <summary>
/// An issue at a place of an entry's state (specs/HostRuntime.md#issues-at-places), which
/// <see cref="GesChangeRequest.IssuesAt"/> maps to the operations it concerns.
/// </summary>
public readonly struct GesChangePlaceIssue : IEquatable<GesChangePlaceIssue>
{
    private readonly GesChangePath _target;

    /// <summary>Creates an issue at a place.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="path">The place in the entry's state in the spelling of a change path, such as <c>card.displayName</c> or
    /// <c>steps[3].name</c>; <see langword="null"/>, the default, for the whole entry.</param>
    /// <param name="detail">An optional tag name, without <c>#</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is no change path, or <paramref name="detail"/> is no tag name.</exception>
    public GesChangePlaceIssue(GesHandle entry, string? path = null, string? detail = null)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        _target = path is null ? default : GesChangePath.Parse(path) ?? throw new ArgumentException($"'{path}' is no change path.", nameof(path));
        if (detail is not null && !GesText.IsTagName(detail)) throw new ArgumentException($"'{detail}' is no tag name.", nameof(detail));
        Path = path;
        Detail = detail;
    }

    // An issue a change request handler named, whose place the host already checked.
    internal GesChangePlaceIssue(GesHandle entry, in GesChangePath target, string? detail)
    {
        Entry = entry;
        _target = target;
        Path = target.Text;
        Detail = detail;
    }

    /// <summary>Gets the entry.</summary>
    public GesHandle Entry { get; }

    /// <summary>Gets the place in the entry's state, or <see langword="null"/> for the whole entry.</summary>
    public string? Path { get; }

    /// <summary>Gets the detail tag name, without <c>#</c>, or <see langword="null"/>.</summary>
    public string? Detail { get; }

    internal GesChangePath Target => _target;

    /// <inheritdoc/>
    public bool Equals(GesChangePlaceIssue other)
        => Equals(Entry, other.Entry) && string.Equals(Path, other.Path, StringComparison.Ordinal) && string.Equals(Detail, other.Detail, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is GesChangePlaceIssue other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
        => HashCode.Combine(Entry, Path is null ? 0 : StringComparer.Ordinal.GetHashCode(Path), Detail is null ? 0 : StringComparer.Ordinal.GetHashCode(Detail));

    /// <summary>Compares two issues by entry, place and detail.</summary>
    /// <param name="left">The first issue.</param>
    /// <param name="right">The second issue.</param>
    /// <returns>Whether they are equal.</returns>
    public static bool operator ==(GesChangePlaceIssue left, GesChangePlaceIssue right) => left.Equals(right);

    /// <summary>Compares two issues by entry, place and detail.</summary>
    /// <param name="left">The first issue.</param>
    /// <param name="right">The second issue.</param>
    /// <returns>Whether they differ.</returns>
    public static bool operator !=(GesChangePlaceIssue left, GesChangePlaceIssue right) => !left.Equals(right);
}

// The mapping of issues at places to the operations they concern (specs/HostRuntime.md#issues-at-places).
internal static class GesChangePlaces
{
    // Records the issue at a place on the operations it concerns that have none yet; false when no operation is on the entry.
    internal static bool Map(IReadOnlyList<GesChangeOperation> operations, GesHandle entry, in GesChangePath place, string? detail, string?[] details, bool[] named)
    {
        var steps = Steps(place);
        var nearest = -1;
        var shared = -1;
        var related = false;
        for (var index = 0; index < operations.Count; index++)
        {
            var operation = operations[index];
            if (!IsOn(operation, entry)) continue;
            var target = operation.Target;
            if (Related(target, place))
            {
                related = true;
                Name(index, detail, details, named);
                continue;
            }

            var parts = target.SharedParts(steps);
            if (parts > shared) (nearest, shared) = (index, parts);
        }

        if (!related && nearest >= 0) Name(nearest, detail, details, named);
        return related || nearest >= 0;
    }

    // The named operations' issues in ascending operation order.
    internal static IReadOnlyList<GesChangeIssue> Issues(string?[] details, bool[] named)
    {
        var count = 0;
        foreach (var flag in named)
            if (flag) count++;
        var issues = new GesChangeIssue[count];
        count = 0;
        for (var index = 0; index < named.Length; index++)
            if (named[index]) issues[count++] = new GesChangeIssue(index, details[index]);
        return GesChangeIssue.View(issues);
    }

    // An operation that names the entry, or a RemoveAll of its type or of its root, which removes it.
    private static bool IsOn(GesChangeOperation operation, GesHandle entry)
        => operation.Verb == GesChangeVerb.RemoveAll
            ? string.Equals(operation.TypeName, entry.TypeName, StringComparison.Ordinal) && (operation.Entry is not { } root || GesHandle.KeyEquals(root.Id, entry.Id))
            : entry.Equals(operation.Entry);

    // Whether one path equals, lies inside or contains the other: they agree on every step of the shorter one, a step without an
    // index holding every element of its List. The whole entry contains every place.
    private static bool Related(in GesChangePath operation, in GesChangePath place)
    {
        if (operation.IsEntry || place.IsEntry) return true;
        var last = Math.Min(operation.LastStep, place.LastStep);
        for (var step = 0; step <= last; step++)
        {
            var (name, index) = operation.Step(step);
            var (placeName, placeIndex) = place.Step(step);
            if (!string.Equals(name, placeName, StringComparison.Ordinal) || (index != placeIndex && index > 0 && placeIndex > 0)) return false;
        }

        return true;
    }

    private static GesChangePathStep[] Steps(in GesChangePath place)
    {
        if (place.IsEntry) return [];
        var steps = new GesChangePathStep[place.LastStep + 1];
        for (var step = 0; step < steps.Length; step++) steps[step] = place.Step(step);
        return steps;
    }

    private static void Name(int operation, string? detail, string?[] details, bool[] named)
    {
        if (named[operation]) return;
        named[operation] = true;
        details[operation] = detail;
    }
}

/// <summary>The decision of a native validator or participant on a change request, and that of <see cref="GesLeases.Request"/>.</summary>
public sealed class GesChangeDecision
{
    private GesChangeDecision(GesTransactionReason reason, string? detail, GesChangeIssue[] issues)
    {
        Reason = reason;
        Detail = detail;
        Issues = GesChangeIssue.View(issues);
    }

    /// <summary>Gets the decision that accepts the request.</summary>
    public static GesChangeDecision Accept { get; } = new(GesTransactionReason.None, null, GesChangeIssue.None);

    // The decision of a participant that failed.
    internal static GesChangeDecision Undecided { get; } = new(GesTransactionReason.Undecided, null, GesChangeIssue.None);

    // The decision on a request for a lease (specs/HostRuntime.md#lease-requests), whose one operation it may name.
    internal static GesChangeDecision Answer(GesTransactionReason reason, string? detail, bool named)
        => new(reason, detail, named ? [new GesChangeIssue(0, reason)] : GesChangeIssue.None);

    /// <summary>Creates a decision that rejects the request.</summary>
    /// <param name="reason"><see cref="GesTransactionReason.NoRight"/> or <see cref="GesTransactionReason.Refused"/>.</param>
    /// <param name="detail">An optional tag name, without <c>#</c>, that the log entry's <c>detail</c> field reports.</param>
    /// <param name="issues">
    /// The operations the rejection concerns, each with an optional detail tag, in strictly ascending operation order
    /// (specs/HostRuntime.md#answer-issues); the decision copies them. An issue whose operation the request does not have
    /// makes the host reject the request with <see cref="GesTransactionReason.Undecided"/>.
    /// </param>
    /// <returns>The decision.</returns>
    /// <exception cref="ArgumentException">
    /// The reason is another one, the detail is no tag name, or the issues are not in strictly ascending operation order.
    /// </exception>
    public static GesChangeDecision Reject(GesTransactionReason reason, string? detail = null, IReadOnlyList<GesChangeIssue>? issues = null)
    {
        if (reason is not (GesTransactionReason.NoRight or GesTransactionReason.Refused))
            throw new ArgumentException("A native decision rejects with NoRight or Refused.", nameof(reason));
        if (detail is not null && !GesText.IsTagName(detail)) throw new ArgumentException($"'{detail}' is no tag name.", nameof(detail));
        return new GesChangeDecision(reason, detail, GesChangeIssue.Copy(issues, nameof(issues)));
    }

    /// <summary>Gets whether the decision accepts the request.</summary>
    public bool Accepted => Reason == GesTransactionReason.None;

    /// <summary>Gets the reason of a rejection; <see cref="GesTransactionReason.None"/> for an acceptance.</summary>
    public GesTransactionReason Reason { get; }

    /// <summary>Gets the detail tag name of a rejection, or <see langword="null"/>.</summary>
    public string? Detail { get; }

    /// <summary>Gets the issues of a rejection in ascending operation order; empty for an acceptance or a rejection without issues.</summary>
    public IReadOnlyList<GesChangeIssue> Issues { get; }
}

/// <summary>The owner's final answer to a change request.</summary>
public sealed class GesChangeAnswer
{
    internal GesChangeAnswer(long transactionId, GesTransactionReason reason, string? detail, int conflicts = 0, IReadOnlyList<GesChangeIssue>? issues = null)
    {
        TransactionId = transactionId;
        Reason = reason;
        Detail = detail;
        Conflicts = conflicts;
        Issues = issues ?? GesChangeIssue.Empty;
    }

    /// <summary>Gets the owner's own transaction id of the request; 0 when the owner could not take it.</summary>
    public long TransactionId { get; }

    /// <summary>Gets whether the owner applied or rejected the request.</summary>
    public GesChangeStatus Status => Reason == GesTransactionReason.None ? GesChangeStatus.Applied : GesChangeStatus.Rejected;

    /// <summary>Gets the reason of a rejection; <see cref="GesTransactionReason.None"/> when applied.</summary>
    public GesTransactionReason Reason { get; }

    /// <summary>Gets the detail tag name of a rejection, or <see langword="null"/>.</summary>
    public string? Detail { get; }

    /// <summary>
    /// Gets the conflicts the owner parked in its <c>@Conflict</c> store for a rejection with
    /// <see cref="GesTransactionReason.Conflict"/> (specs/HostRuntime.md#parked-conflicts); 0 when it parked none.
    /// </summary>
    public int Conflicts { get; }

    /// <summary>
    /// Gets the issues of a rejection in ascending operation order (specs/HostRuntime.md#answer-issues): the operations the
    /// host found conflicting, without a base or breaking a rule, or those a native decider named; empty when applied.
    /// </summary>
    public IReadOnlyList<GesChangeIssue> Issues { get; }
}

/// <summary>
/// The owner's native check of change requests for one handle type (specs/HostRuntime.md#change-requests), run after the
/// route and before the type's field rules.
/// </summary>
public interface IGesChangeValidator
{
    /// <summary>Decides whether the author of a request may change a type.</summary>
    /// <param name="typeName">The type the validator was registered for, which the request changes.</param>
    /// <param name="request">The whole request.</param>
    /// <returns><see cref="GesChangeDecision.Accept"/> or a rejection; <see langword="null"/> rejects with <see cref="GesTransactionReason.Undecided"/>.</returns>
    GesChangeDecision? Validate(string typeName, GesChangeRequest request);
}

/// <summary>
/// Host code that owns a handle type behind a read-only authoritative resolver and decides the change requests for it
/// (specs/HostRuntime.md#change-requests): it applies an accepted request itself and reports the changes through
/// <see cref="GameEventScriptHost.ReportChanges"/>.
/// </summary>
public interface IGesChangeParticipant
{
    /// <summary>Decides a checked request now or later.</summary>
    /// <param name="proposal">The request with the current and proposed state of each entry it changes.</param>
    /// <returns>
    /// The decision, or <see langword="null"/> to answer later with <see cref="GameEventScriptHost.AnswerChangeRequest"/>;
    /// until then the transaction is pending.
    /// </returns>
    GesChangeDecision? Decide(GesChangeProposal proposal);
}

/// <summary>Receives the owner's final answer to a submitted change request.</summary>
public interface IGesChangeAnswerSink
{
    /// <summary>
    /// Called once with the final answer, during <see cref="GameEventScriptHost.ExecuteFrame"/>, <see cref="GameEventScriptHost.AnswerChangeRequest"/>
    /// or, when the owner cannot take the request, <see cref="GameEventScriptHost.SubmitChangeRequest"/>.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="answer">The answer.</param>
    void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer);
}

/// <summary>
/// The writer's way to the owner of an external handle type that another host owns (specs/HostRuntime.md#change-requests):
/// a transaction block that changes the type sends its operations here as one change request, and the block's
/// transaction stays pending until <see cref="GameEventScriptHost.ReceiveChangeAnswer"/> settles it.
/// </summary>
public interface IGesChangeRoute
{
    /// <summary>Sends the operations of one committed block to the owner; called during the block's commit.</summary>
    /// <param name="transactionId">The writer's own transaction id of the block, which the answer names.</param>
    /// <param name="key">
    /// The idempotency key of a <c>keyed by</c> block, a Text or an Int64 Number, which the request carries to the owner;
    /// Nothing without a key.
    /// </param>
    /// <param name="operations">The operations in block order; the list is valid only during the call.</param>
    /// <param name="overwrite">Whether the block was a <c>transaction overwrite</c> block, whose operations carry no base.</param>
    /// <remarks>
    /// An exception other than <see cref="GesFatalRuntimeException"/> settles the transaction at once as rejected with
    /// <see cref="GesTransactionReason.Unreachable"/>. The route may answer at once, during this call.
    /// </remarks>
    void Send(long transactionId, GesValue key, IReadOnlyList<GesChangeOperation> operations, bool overwrite);

    /// <summary>
    /// Asks the owner to compensate a request it applied after the writer had already settled the block as unreachable
    /// (specs/HostRuntime.md#compensation); called during <see cref="GameEventScriptHost.ReceiveChangeAnswer"/>.
    /// </summary>
    /// <param name="transactionId">The writer's own transaction id of the block, as <see cref="Send"/> named it.</param>
    /// <param name="typeName">The type of the request's first operation, whose way to the owner carries the compensation.</param>
    /// <remarks>
    /// The owner's answer goes to <see cref="GameEventScriptHost.ReceiveCompensationAnswer"/>; the compensation is sent once
    /// and not repeated. An exception other than <see cref="GesFatalRuntimeException"/> reports the compensation as failed
    /// with <see cref="GesTransactionReason.Unreachable"/>.
    /// </remarks>
    void Compensate(long transactionId, string typeName);

    /// <summary>
    /// Asks the owner to keep the receiver's cache of a target current (specs/HostRuntime.md#subscriptions); called when the
    /// first instance of the host subscribes to the target.
    /// </summary>
    /// <param name="target">The subscribed store, root or entry.</param>
    /// <returns>Whether the owner can be reached; <see langword="false"/> leaves the target unsubscribed.</returns>
    /// <remarks>
    /// An exception other than <see cref="GesFatalRuntimeException"/> counts as <see langword="false"/>: the script's
    /// <c>subscribe</c> yields false and the host counts nothing.
    /// </remarks>
    bool Subscribe(GesSubscriptionTarget target);

    /// <summary>
    /// Gets whether <see cref="Subscribe"/> would accept a target now, without asking the owner. A function call reads this
    /// answer and subscribes when it completes (specs/HostRuntime.md#what-a-call-holds). By default every target is accepted.
    /// </summary>
    /// <param name="target">The store, root or entry.</param>
    /// <returns>Whether <see cref="Subscribe"/> would return <see langword="true"/>.</returns>
    /// <remarks>An exception other than <see cref="GesFatalRuntimeException"/> counts as <see langword="false"/>.</remarks>
    bool CanSubscribe(GesSubscriptionTarget target) => true;

    /// <summary>
    /// Ends the subscription of a target (specs/HostRuntime.md#subscriptions); called when the last instance of the host that
    /// held it unsubscribes, is detached or fails its initialization, or the host is reset.
    /// </summary>
    /// <param name="target">The target the route accepted in <see cref="Subscribe"/>.</param>
    /// <remarks>An exception other than <see cref="GesFatalRuntimeException"/> is ignored; the target counts as ended.</remarks>
    void Unsubscribe(GesSubscriptionTarget target);

    /// <summary>
    /// Gets whether the route keeps the whole store of a type current without a subscription of the host, as the static
    /// <c>subscribes</c> route of a network does (specs/Network.md#static-subscriptions); called when a script watches the
    /// cached type.
    /// </summary>
    /// <param name="typeName">The cached type the watch names.</param>
    /// <param name="projection">The view the watch reads, as <see cref="ReadView"/> gives it, without <c>:</c>; empty for the
    /// full state and for a type without several views.</param>
    /// <returns>Whether the owner pushes every change of the view's store; such a store covers every watch of the view.</returns>
    /// <remarks>An exception other than <see cref="GesFatalRuntimeException"/> counts as <see langword="false"/>.</remarks>
    bool SubscribesStore(string typeName, string projection);

    /// <summary>
    /// Gets whether the owner shares a type in several views (specs/Network.md#owns-blocks), so that the subscriptions, watches
    /// and changes of scripts name theirs. The default implementation returns <see langword="false"/>.
    /// </summary>
    /// <param name="typeName">A type of this route, without <c>@</c>.</param>
    /// <returns>Whether the type has several views.</returns>
    /// <remarks>An exception other than <see cref="GesFatalRuntimeException"/> counts as <see langword="false"/>.</remarks>
    bool HasViews(string typeName) => false;

    /// <summary>
    /// Gets the view a handle of a type with several views reads (specs/Network.md#reading-handles); called when a script
    /// watches the cached type. The default implementation returns the projection itself.
    /// </summary>
    /// <param name="typeName">A type of this route, without <c>@</c>.</param>
    /// <param name="projection">The handle's projection without <c>:</c>; empty for a handle without one.</param>
    /// <returns>The view's projection, empty for the full state, or <see langword="null"/> when no view covers the handle.</returns>
    /// <remarks>An exception other than <see cref="GesFatalRuntimeException"/> counts as no view.</remarks>
    string? ReadView(string typeName, string projection) => projection;
}

/// <summary>
/// A writer's request that the owner undo a change request it applied (specs/HostRuntime.md#compensation), named by the
/// writer's party and its own transaction id.
/// </summary>
public sealed class GesCompensationRequest
{
    /// <summary>Creates a compensation request.</summary>
    /// <param name="author">The host-local party number of the writer; at least 1.</param>
    /// <param name="transaction">The writer's own transaction id of the request to compensate; at least 1.</param>
    /// <param name="typeName">The type of the request's first operation, which routes the answer back to the writer.</param>
    /// <param name="projection">The name of the projection of that operation's view, without <c>:</c>; empty for the full state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> or <paramref name="projection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="author"/> or <paramref name="transaction"/> is less than 1.</exception>
    public GesCompensationRequest(int author, long transaction, string typeName, string projection = "")
    {
        if (author < 1) throw new ArgumentOutOfRangeException(nameof(author), "The author of a compensation is a party number of at least 1.");
        if (transaction < 1) throw new ArgumentOutOfRangeException(nameof(transaction), "A transaction id is at least 1.");
        Author = author;
        Transaction = transaction;
        TypeName = typeName ?? throw new ArgumentNullException(nameof(typeName));
        Projection = projection ?? throw new ArgumentNullException(nameof(projection));
    }

    /// <summary>Gets the host-local party number of the writer.</summary>
    public int Author { get; }

    /// <summary>Gets the writer's own transaction id of the request to compensate.</summary>
    public long Transaction { get; }

    /// <summary>Gets the type of the request's first operation.</summary>
    public string TypeName { get; }

    /// <summary>Gets the name of the projection of that operation's view, without <c>:</c>; empty for the full state.</summary>
    public string Projection { get; }
}

/// <summary>Receives the owner's answer to a compensation request.</summary>
public interface IGesCompensationSink
{
    /// <summary>
    /// Called once with the answer, during <see cref="GameEventScriptHost.ExecuteFrame"/> or, when the owner cannot take the
    /// request, <see cref="GameEventScriptHost.CompensateChangeRequest"/>.
    /// </summary>
    /// <param name="request">The compensation request.</param>
    /// <param name="reason">
    /// <see cref="GesTransactionReason.None"/> when the owner compensated every entry; otherwise
    /// <see cref="GesTransactionReason.Conflict"/>, <see cref="GesTransactionReason.Expired"/>,
    /// <see cref="GesTransactionReason.NotFound"/>, <see cref="GesTransactionReason.NotCompensable"/>,
    /// <see cref="GesTransactionReason.OwnerLimit"/> or <see cref="GesTransactionReason.Unreachable"/>.
    /// </param>
    void CompensationAnswered(GesCompensationRequest request, GesTransactionReason reason);
}
