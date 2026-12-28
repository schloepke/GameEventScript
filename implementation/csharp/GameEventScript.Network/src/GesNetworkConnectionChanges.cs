// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using Link = GameEventScript.Network.GesNetworkStoreLink;

namespace GameEventScript.Network;

// Change requests across a connection (specs/Network.md#change-requests): the receiver of a store sends the operations of
// a host's block to the owner, whose host decides them; the owner sends the answer back.
public sealed partial class GesNetworkConnection
{
    // The entry forms of an operation on the wire.
    private const byte NoEntry = 0;
    private const byte StoreEntry = 1;
    private const byte RootEntry = 2;

    // The flags of a request and the base forms of an operation on the wire.
    private const byte OverwriteFlag = 1;
    private const byte KeyFlag = 2;
    private const byte TextKey = 0;
    private const byte NumberKey = 1;
    private const byte NoBase = 0;
    private const byte AbsentBase = 1;
    private const byte BytesBase = 2;
    private const byte HashBase = 3;

    private ChangeEnd? _changeEnd;
    private readonly List<GesChangeOperation> _changeOperations = [];

    // Owner: the store each operation of the request being received names.
    private readonly List<int> _changeStores = [];

    // Receiver: the change requests sent and not yet answered, by the store index of their first operation, in send order.
    // A new session after a reconnect answers them #unreachable (specs/Network.md#reconnecting).
    private readonly List<(int Store, long Transaction)> _openChanges = [];

    private void ForgetOpenChange(long transaction)
    {
        for (var position = 0; position < _openChanges.Count; position++)
        {
            if (_openChanges[position].Transaction != transaction) continue;
            _openChanges.RemoveAt(position);
            return;
        }
    }

    /// <summary>
    /// Gets the route a writer host registers with <see cref="GesHostBuilder.WithChangeRoute"/> for each type whose store
    /// this side receives: it sends the operations of a block to the owner as one change request. Its send throws, which
    /// rejects the block with <see cref="GesTransactionReason.Unreachable"/>, when the connection is not connected, an
    /// operation names a type without a store this side receives, or the request does not fit the send queue or a store
    /// frame. The owner's answer arrives as a <see cref="GesNetworkEventKind.ChangeAnswered"/> event.
    /// </summary>
    public IGesChangeRoute ChangeRoute => _changeEnd ??= new ChangeEnd(this);

    /// <summary>
    /// Gets or sets the host that registered <see cref="ChangeRoute"/> for the stores this side receives, or
    /// <see langword="null"/>. When the owner refuses a store subscription, or this side refuses its newest one because its
    /// cache cannot free enough bytes, the connection ends it in this host itself with
    /// <see cref="GameEventScriptHost.RefuseSubscription"/>, so that every instance gives it up and the host's observer hears
    /// it, static subscriptions included (specs/Network.md#store-subscriptions). The
    /// <see cref="GesNetworkEventKind.SubscriptionRefused"/> event that follows only informs the embedding, which does not
    /// pass it on.
    /// </summary>
    public GameEventScriptHost? ReceivingHost { get; set; }

    /// <summary>
    /// Gets the sink an owner host passes to <see cref="GameEventScriptHost.SubmitChangeRequest"/> with the request of a
    /// <see cref="GesNetworkEventKind.ChangeRequested"/> event; it sends the answer as <see cref="AnswerChange"/> does.
    /// </summary>
    public IGesChangeAnswerSink ChangeAnswers => _changeEnd ??= new ChangeEnd(this);

    /// <summary>
    /// Gets the sink an owner host passes to <see cref="GameEventScriptHost.CompensateChangeRequest"/> with the request of a
    /// <see cref="GesNetworkEventKind.CompensationRequested"/> event; it sends the answer to the other side, which reports it
    /// as a <see cref="GesNetworkEventKind.CompensationAnswered"/> event. An answer the send queue cannot take closes the
    /// connection with <c>network.queueFull</c>; on a connection that is no longer connected it is dropped.
    /// </summary>
    public IGesCompensationSink CompensationAnswers => _changeEnd ??= new ChangeEnd(this);

    /// <summary>
    /// Sends the answer to a change request this side received to the other side, which reports it as a
    /// <see cref="GesNetworkEventKind.ChangeAnswered"/> event. An answer waits in the send queue regardless of its byte
    /// limit. Never throws for the connection's state.
    /// </summary>
    /// <param name="request">The request of a <see cref="GesNetworkEventKind.ChangeRequested"/> event.</param>
    /// <param name="reason"><see cref="GesTransactionReason.None"/> when applied, otherwise the reason of the rejection.</param>
    /// <param name="detail">The detail tag name of a rejection, without <c>#</c>, or <see langword="null"/>.</param>
    /// <param name="conflicts">The number of conflicts the owner parked the request with; only with <see cref="GesTransactionReason.Conflict"/>.</param>
    /// <param name="issues">
    /// The issues of a rejection, each naming an operation of the request, in strictly ascending operation order
    /// (specs/HostRuntime.md#answer-issues).
    /// </param>
    /// <returns>The send status.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The request's first operation names a type without a store this side owns, the reason is undefined, the detail is no
    /// tag name or comes with an application, the conflicts are negative or come without <see cref="GesTransactionReason.Conflict"/>,
    /// or the issues come with an application, are not in strictly ascending operation order or name an operation the request
    /// does not have.
    /// </exception>
    public GesNetworkSendStatus AnswerChange(GesChangeRequest request, GesTransactionReason reason, string? detail = null, int conflicts = 0, IReadOnlyList<GesChangeIssue>? issues = null)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        var index = StoreIndex(request.Operations[0].TypeName, true, request.Operations[0].Projection);
        if (!GesTransactionLog.AnswersChange(reason)) throw new ArgumentException($"The reason {reason} is not defined.", nameof(reason));
        if (detail is not null && (reason == GesTransactionReason.None || !IsDetail(detail)))
            throw new ArgumentException($"'{detail}' is no detail of this answer.", nameof(detail));
        if (conflicts < 0 || (conflicts > 0 && reason != GesTransactionReason.Conflict))
            throw new ArgumentException("Only a #conflict answer parks conflicts.", nameof(conflicts));
        CheckIssues(issues, reason, request.Operations.Count);
        if (!Live) return GesNetworkSendStatus.NotConnected;
        return SendChangeAnswer(index, request.Transaction, reason, detail, conflicts, issues);
    }

    // The issues of an answer: only with a rejection, strictly ascending, each naming an operation of the request.
    private static void CheckIssues(IReadOnlyList<GesChangeIssue>? issues, GesTransactionReason reason, int operations)
    {
        if (issues is null || issues.Count == 0) return;
        if (reason == GesTransactionReason.None) throw new ArgumentException("An applied answer has no issues.", nameof(issues));
        for (var index = 0; index < issues.Count; index++)
        {
            var operation = issues[index].Operation;
            if (operation >= operations || (index > 0 && operation <= issues[index - 1].Operation))
                throw new ArgumentException("Issues name operations of the request in strictly ascending order.", nameof(issues));
        }
    }

    // Queues an answer on a store's channel, regardless of the byte limit: after the parked conflicts the issue count and per
    // issue the operation index and the detail tag, empty for none.
    private GesNetworkSendStatus SendChangeAnswer(int index, long transaction, GesTransactionReason reason, string? detail, int conflicts, IReadOnlyList<GesChangeIssue>? issues)
    {
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.ChangeAnswer);
        _storeFrame.WriteVarint((ulong)transaction);
        _storeFrame.WriteText(reason == GesTransactionReason.None ? string.Empty : GesTransactionLog.ReasonTag(reason));
        _storeFrame.WriteText(detail ?? string.Empty);
        _storeFrame.WriteVarint((ulong)conflicts);
        var count = issues?.Count ?? 0;
        _storeFrame.WriteVarint((ulong)count);
        for (var item = 0; item < count; item++)
        {
            _storeFrame.WriteVarint((ulong)issues![item].Operation);
            _storeFrame.WriteText(issues[item].Detail ?? string.Empty);
        }

        if (!HasStoreRoom(_storeFrame.Length, false)) return GesNetworkSendStatus.QueueFull;
        EnqueueStoreFrame(index, _storeFrame.Span);
        return GesNetworkSendStatus.Queued;
    }

    // Owner: queues a compensation answer on a store's channel, regardless of the byte limit; the reason's tag, empty when
    // the owner compensated the request.
    private GesNetworkSendStatus SendCompensationAnswer(int index, long transaction, GesTransactionReason reason)
    {
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.CompensationAnswer);
        _storeFrame.WriteVarint((ulong)transaction);
        _storeFrame.WriteText(reason == GesTransactionReason.None ? string.Empty : GesTransactionLog.ReasonTag(reason));
        if (!HasStoreRoom(_storeFrame.Length, false)) return GesNetworkSendStatus.QueueFull;
        EnqueueStoreFrame(index, _storeFrame.Span);
        return GesNetworkSendStatus.Queued;
    }

    // Writer: queues the compensation of a request on the channel of the store its first operation named; sent once.
    private void SendCompensation(long transactionId, string typeName)
    {
        if (transactionId < 1) throw new ArgumentException("A compensation names a transaction id.", nameof(transactionId));
        if (!Live) throw new InvalidOperationException("The connection is not connected.");
        // Among several views the first that accepts changes: the owner knows the request by its author and id.
        var index = Array.Find(Network.Views(typeName), static view => view.AcceptsChanges) is { } store && !_storeLinks[store.Index].Owner ? store.Index : StoreIndex(typeName, false);
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.Compensate);
        _storeFrame.WriteVarint((ulong)transactionId);
        if (!HasStoreRoom(_storeFrame.Length, true)) throw new InvalidOperationException("The send queue is full.");
        EnqueueStoreFrame(index, _storeFrame.Span);
    }

    // Writer: queues the operations of a block as one change request on the channel of its first operation's store.
    private void SendChangeRequest(long transactionId, GesValue key, IReadOnlyList<GesChangeOperation> operations, bool overwrite)
    {
        if (operations is null) throw new ArgumentNullException(nameof(operations));
        if (operations.Count == 0 || transactionId < 1) throw new ArgumentException("A change request has a transaction id and at least one operation.");
        if (!Live) throw new InvalidOperationException("The connection is not connected.");
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.ChangeRequest);
        _storeFrame.WriteVarint((ulong)transactionId);
        var keyed = key.Kind != GesBytecodeTypeKind.Nothing;
        var sent = keyed ? GesIdempotencyKeys.KeyOf(0, key) ?? throw new ArgumentException("The key is no idempotency key.", nameof(key)) : default;
        _storeFrame.WriteByte((byte)((overwrite ? OverwriteFlag : 0) | (keyed ? KeyFlag : 0)));
        if (keyed) WriteKey(sent);
        _storeFrame.WriteVarint((ulong)operations.Count);
        var first = -1;
        foreach (var operation in operations)
        {
            var index = StoreIndex(operation.TypeName, false, operation.Projection);
            if (first < 0) first = index;
            _storeFrame.WriteVarint((ulong)index);
            _storeFrame.WriteByte((byte)operation.Verb);
            if (operation.Entry is not { } entry)
            {
                _storeFrame.WriteByte(NoEntry);
            }
            else
            {
                _storeFrame.WriteByte(string.Equals(entry.TypeName, operation.TypeName, StringComparison.Ordinal) ? StoreEntry : RootEntry);
                GesEntryDelta.WriteIdentity(_storeFrame, entry);
            }

            _storeFrame.WriteText(operation.Path ?? string.Empty);
            _storeFrame.WriteText(operation.Operand.ToJson());
            WriteBase(operation.Base);
        }

        if (_storeFrame.Length > _storeLinks[first].FrameLimit) throw new InvalidOperationException("The change request does not fit a store frame.");
        if (!HasStoreRoom(_storeFrame.Length, true)) throw new InvalidOperationException("The send queue is full.");
        EnqueueStoreFrame(first, _storeFrame.Span);
        _openChanges.Add((first, transactionId));
    }

    // The key of a request: a kind byte, then the length and the UTF-8 bytes of a Text or the 8 Little Endian bytes of an Int64.
    private void WriteKey(GesIdempotencyKey key)
    {
        if (key.Text is { } text)
        {
            _storeFrame.WriteByte(TextKey);
            _storeFrame.WriteText(text);
            return;
        }

        _storeFrame.WriteByte(NumberKey);
        _storeFrame.WriteVarint(8);
        Span<byte> number = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(number, key.Number);
        _storeFrame.WriteBytes(number);
    }

    private static GesValue ReadKey(ref GesWireCursor cursor)
    {
        switch (cursor.ReadByte())
        {
            case TextKey:
                var text = cursor.ReadText(GesIdempotencyKeys.MaxKeyBytes);
                return text.Length == 0 ? throw new GesWireException(GesWireException.TypeMismatch, "key") : GesValue.GesText(text);
            case NumberKey:
                if (cursor.ReadVarint() != 8) throw new GesWireException(GesWireException.TypeMismatch, "key");
                // Through the key, so that this assembly references no Syntax type of a default unit parameter.
                return new GesIdempotencyKey(0, null, BinaryPrimitives.ReadInt64LittleEndian(cursor.ReadBytes(8))).Value;
            default:
                throw new GesWireException(GesWireException.TypeMismatch, "key");
        }
    }

    // The base of an operation: a form byte, then up to 8 bytes with their count or the 8-byte hash in Little Endian.
    private void WriteBase(GesChangeBase? @base)
    {
        switch (@base?.Kind)
        {
            case null:
                _storeFrame.WriteByte(NoBase);
                break;
            case GesChangeBaseKind.Absent:
                _storeFrame.WriteByte(AbsentBase);
                break;
            case GesChangeBaseKind.Bytes:
                _storeFrame.WriteByte(BytesBase);
                _storeFrame.WriteVarint((ulong)@base.Bytes.Length);
                _storeFrame.WriteBytes(@base.Bytes);
                break;
            default:
                _storeFrame.WriteByte(HashBase);
                Span<byte> hash = stackalloc byte[8];
                BinaryPrimitives.WriteUInt64LittleEndian(hash, @base.Hash);
                _storeFrame.WriteBytes(hash);
                break;
        }
    }

    private static GesChangeBase? ReadBase(ref GesWireCursor cursor) => cursor.ReadByte() switch
    {
        NoBase => null,
        AbsentBase => GesChangeBase.Absent,
        BytesBase => GesChangeBase.FromBytes(cursor.ReadBytes(cursor.ReadCount(GesChangeBase.MaxBytes))),
        HashBase => GesChangeBase.FromHash(BinaryPrimitives.ReadUInt64LittleEndian(cursor.ReadBytes(8))),
        _ => throw new GesWireException(GesWireException.TypeMismatch, "base"),
    };

    // Handles a change request or a compensation at the owner, or an answer to one at the receiver. False when it closed the
    // connection.
    private bool ReceiveChangeFrame(int index, Link link, ReadOnlySpan<byte> message)
    {
        var kind = message[0];
        var request = kind is Link.ChangeRequest or Link.Compensate;
        if (request != link.Owner) return Fail(GesNetworkCodes.Malformed);
        try
        {
            return kind switch
            {
                Link.ChangeRequest => ReceiveChangeRequest(index, message),
                Link.ChangeAnswer => ReceiveChangeAnswer(index, message),
                Link.Compensate => ReceiveCompensation(index, message),
                _ => ReceiveCompensationAnswer(index, message),
            };
        }
        catch (GesWireException exception)
        {
            return Fail(GesNetworkCodes.Malformed, exception.Message);
        }
        catch (Exception exception) when (exception is GesMessageFormatException or ArgumentException or OverflowException)
        {
            // Operations that are well formed on the wire but do not form a request close the connection as well.
            return Fail(GesNetworkCodes.Malformed);
        }
    }

    // Owner: reads a request. One with an operation the other side has no right to is answered #noRight, one on an unowned
    // store #notOwned and one against another session's lease #leased at once, and one for a lease is decided; otherwise the
    // host decides it.
    private bool ReceiveChangeRequest(int index, ReadOnlySpan<byte> message)
    {
        var cursor = new GesWireCursor(message.Slice(1));
        var transaction = checked((long)cursor.ReadVarint());
        var flags = cursor.ReadByte();
        if ((flags & ~(OverwriteFlag | KeyFlag)) != 0) return Fail(GesNetworkCodes.Malformed);
        var key = (flags & KeyFlag) != 0 ? ReadKey(ref cursor) : default;
        var count = cursor.ReadCount(message.Length);
        if (count == 0) return Fail(GesNetworkCodes.Malformed);
        _changeOperations.Clear();
        _changeStores.Clear();
        for (var position = 0; position < count; position++)
        {
            var store = checked((int)cursor.ReadVarint());
            if (store >= _storeLinks.Length || !_storeLinks[store].Owner || (position == 0 && store != index)) return Fail(GesNetworkCodes.Malformed);
            var link = _storeLinks[store];
            var verb = cursor.ReadByte();
            if (verb > (byte)GesChangeVerb.RemoveAll) return Fail(GesNetworkCodes.Malformed);
            var entry = cursor.ReadByte() switch
            {
                NoEntry => null,
                StoreEntry => GesEntryDelta.ReadIdentity(ref cursor, link.Type),
                RootEntry when verb == (byte)GesChangeVerb.RemoveAll && link.Type.Root is { } root => GesEntryDelta.ReadIdentity(ref cursor, root),
                _ => throw new GesWireException(GesWireException.TypeMismatch, "entry"),
            };
            var path = cursor.ReadText(link.FrameLimit);
            var operand = GesValue.FromJson(cursor.ReadText(link.FrameLimit));
            var @base = ReadBase(ref cursor);
            var operation = new GesChangeOperation((GesChangeVerb)verb, link.Type.Name, entry, path.Length == 0 ? null : path, operand, @base, link.Projection?.Name ?? "");
            // Everything behind this point sees the trimmed operand; the base stays, as the owner's value does.
            _changeOperations.Add(_trimsChanges ? GesChangeCheck.Trimmed(link.Type, operation) : operation);
            _changeStores.Add(store);
        }

        if (!cursor.AtEnd || transaction < 1) return Fail(GesNetworkCodes.Malformed);
        var first = _storeLinks[index];
        if (!CheckRights(out var refused, out var owned)) return false;
        if (refused is null && !owned) return Answered(SendChangeAnswer(index, transaction, GesTransactionReason.NotOwned, null, 0, null));
        var overwrite = (flags & OverwriteFlag) != 0;
        var reason = GesTransactionReason.NoRight;
        if (_leases is not null && refused is null)
        {
            // The order of specs/Network.md#lease-checks: rights, source, lease, application. A request for a lease is decided here.
            var leaseStore = _changeStores.FindIndex(store => _storeLinks[store].Leases is not null);
            if (leaseStore >= 0) return DecideLease(index, _changeStores[leaseStore], transaction, overwrite, key);
            refused = CheckLeases(new GesChangeRequest(first.Party, transaction, _changeOperations, overwrite, key));
            reason = GesTransactionReason.Leased;
            // The check may have ended leases whose end closed this connection.
            if (!Live) return false;
        }

        // A repeat of a key the owner's host knows only fetches the first answer; the host checks the key once more.
        if (refused is not null && !(owned && first.Host?.KnowsKey(first.Party, key) == true))
            return Answered(SendChangeAnswer(index, transaction, reason, null, 0, refused));
        var received = new GesChangeRequest(first.Party, transaction, _changeOperations, overwrite, key) { Refused = refused, RefusedReason = reason };
        if (_leases is not null) received = WithSessions(received);
        _changeOperations.Clear();
        return ReserveEvent(GesNetworkEventKind.ChangeRequested, index, 0, Counter.None, string.Empty, string.Empty, false, -1, 0, 0, out _, received)
            || Fail(GesNetworkCodes.QueueFull);
    }

    // Owner: the rights of the other side to the operations of the received request (specs/Network.md#rights-to-change), each
    // against the one view its store is. An issue names each operation without a right, none of them why; null when all have
    // one. `owned` tells whether every store has a resolver; otherwise only stores that accept no changes refuse. False when it
    // closed the connection.
    private bool CheckRights(out List<GesChangeIssue>? refused, out bool owned)
    {
        var rights = new bool[_changeOperations.Count];
        refused = null;
        owned = _changeStores.TrueForAll(HasSource);
        for (var position = 0; position < rights.Length; position++) rights[position] = _storeLinks[_changeStores[position]].Store.AcceptsChanges;
        for (var first = 0; owned && first < rights.Length; first++)
        {
            var index = _changeStores[first];
            if (!rights[first] || _changeStores.IndexOf(index) < first) continue;
            var link = _storeLinks[index];
            if (!Serving(link, () => link.Leases is { } lease ? CheckLeaseRights(link, lease, index, rights) : CheckRights(link, link.Binding!, index, rights))) return false;
        }

        for (var position = 0; position < rights.Length; position++)
            if (!rights[position]) (refused ??= []).Add(new GesChangeIssue(position, GesTransactionReason.NoRight));
        return true;
    }

    // Owner: grants the operations on one store that accepts changes. Through a projection an operation changes a place the view shows, in
    // an entry that exists. The entry must be visible through the view and pass the rule for changes; a missing entry is the
    // host's to judge, but one the request creates must pass the rules as the request leaves it.
    private bool CheckRights(Link link, GesHandleBinding binding, int index, bool[] rights)
    {
        var entries = new Dictionary<GesHandle, bool?>();
        IReadOnlyList<GesHandle>? listed = null;
        var state = link.Type.Resolved.State!;
        for (var position = 0; position < rights.Length; position++)
        {
            if (_changeStores[position] != index) continue;
            var operation = _changeOperations[position];
            rights[position] = link.Projection is not { } projection
                || !operation.Target.IsEntry && projection.Declaration.Shows(state, operation.Target);
            if (!rights[position]) continue;
            if (operation.Verb != GesChangeVerb.RemoveAll)
            {
                entries[operation.Entry!] = null;
                continue;
            }

            // Removing all entries needs the right to each, so a resolver that lists none gives no right to them.
            listed ??= ListHandles(binding);
            if (listed is null) rights[position] = false;
            else
                foreach (var handle in listed)
                {
                    if (handle is null || handle.TypeName != link.Type.Name) throw GesHandleStates.InvalidHandles(link.Type, "a handle of another type");
                    if (operation.Entry is null || GesHandle.KeyEquals(operation.Entry.Id, handle.Id)) entries[handle.WithView(default, "")] = null;
                }
        }

        var identities = new List<GesHandle>(entries.Keys);
        ResolveStates(link, binding, identities, withoutHeld: true);
        for (var position = 0; position < identities.Count; position++)
        {
            var answered = _storeStates[position];
            if (!answered.State.IsNothing) entries[identities[position]] = link.Store.ChangeRule is not { } rule || Shown(link, rule, identities[position], in answered);
            else if (answered.NotVisible) entries[identities[position]] = false;
        }

        for (var position = 0; position < rights.Length; position++)
        {
            if (!rights[position] || _changeStores[position] != index) continue;
            var operation = _changeOperations[position];
            if (operation.Verb == GesChangeVerb.RemoveAll)
            {
                foreach (var (entry, right) in entries)
                    if (right == false && (operation.Entry is null || GesHandle.KeyEquals(operation.Entry.Id, entry.Id))) rights[position] = false;
            }
            else
            {
                entries[operation.Entry!] ??= link.Projection is null && MayCreate(link, operation.Entry!);
                rights[position] = entries[operation.Entry!] == true;
            }
        }

        return true;
    }

    // Owner: whether the state the request gives an entry that is missing passes the rules of the full view.
    private bool MayCreate(Link link, GesHandle entry)
    {
        if ((link.Store.Visibility ?? link.Store.ChangeRule) is null) return true;
        var created = GesChangeCheck.Created(link.Type, _changeOperations.FindAll(operation => operation.Entry is { } changed && changed.Equals(entry)));
        if (created.IsNothing) return true;
        var state = new GesHandleState(created, default);
        return (link.Store.Visibility is not { } visible || Shown(link, visible, entry, in state)) && (link.Store.ChangeRule is not { } rule || Shown(link, rule, entry, in state));
    }

    private bool Answered(GesNetworkSendStatus status) => status == GesNetworkSendStatus.Queued || Fail(GesNetworkCodes.QueueFull);

    // Receiver: reads an answer and reports it. It keeps no request, so it checks the issues' order, not their operations.
    private bool ReceiveChangeAnswer(int index, ReadOnlySpan<byte> message)
    {
        var cursor = new GesWireCursor(message.Slice(1));
        var transaction = checked((long)cursor.ReadVarint());
        var tag = cursor.ReadText(Link.MaxModuleBytes);
        var detail = cursor.ReadText(Link.MaxModuleBytes);
        var conflicts = cursor.ReadVarint();
        var count = cursor.ReadCount(message.Length);
        var reason = GesTransactionReason.None;
        if (tag.Length > 0 && (!TryReason(tag, out reason) || !GesTransactionLog.AnswersChange(reason))) return Fail(GesNetworkCodes.Malformed);
        if (count > 0 && reason == GesTransactionReason.None) return Fail(GesNetworkCodes.Malformed);
        var issues = count == 0 ? null : new GesChangeIssue[count];
        for (var item = 0; item < count; item++)
        {
            var operation = cursor.ReadVarint();
            var text = cursor.ReadText(Link.MaxModuleBytes);
            if (operation > int.MaxValue || (item > 0 && (int)operation <= issues![item - 1].Operation) || (text.Length > 0 && !IsDetail(text)))
                return Fail(GesNetworkCodes.Malformed);
            issues![item] = new GesChangeIssue((int)operation, text.Length == 0 ? null : text);
        }

        if (!cursor.AtEnd || transaction < 1 || conflicts > int.MaxValue) return Fail(GesNetworkCodes.Malformed);
        if (detail.Length > 0 && (reason == GesTransactionReason.None || !IsDetail(detail))) return Fail(GesNetworkCodes.Malformed);
        if (conflicts > 0 && reason != GesTransactionReason.Conflict) return Fail(GesNetworkCodes.Malformed);
        ForgetOpenChange(transaction);
        // An answer event carries its conflicts in the transfer id slot, which it does not use otherwise, and its issues as
        // its item.
        return ReserveEvent(GesNetworkEventKind.ChangeAnswered, index, 0, Counter.None, string.Empty, detail, false, (int)conflicts, transaction, (long)reason, out _,
                issues is null ? null : new ChangeIssues(issues))
            || Fail(GesNetworkCodes.QueueFull);
    }

    // The issues of a received answer, the item of its event.
    private sealed class ChangeIssues(GesChangeIssue[] issues)
    {
        internal IReadOnlyList<GesChangeIssue> Issues { get; } = new GesReadOnlyArray<GesChangeIssue>(issues);
    }

    // Owner: reads a compensation. A store that does not accept changes, one this side does not bind, or one of leases keeps no
    // request, so it answers #notFound at once; otherwise the host compensates it.
    private bool ReceiveCompensation(int index, ReadOnlySpan<byte> message)
    {
        var cursor = new GesWireCursor(message.Slice(1));
        var transaction = checked((long)cursor.ReadVarint());
        if (!cursor.AtEnd || transaction < 1) return Fail(GesNetworkCodes.Malformed);
        var link = _storeLinks[index];
        if (!link.Store.AcceptsChanges || link.Binding is null || link.Leases is not null) return Answered(SendCompensationAnswer(index, transaction, GesTransactionReason.NotFound));
        var received = new GesCompensationRequest(link.Party, transaction, link.Type.Name, link.Projection?.Name ?? "");
        return ReserveEvent(GesNetworkEventKind.CompensationRequested, index, 0, Counter.None, string.Empty, string.Empty, false, -1, 0, 0, out _, received)
            || Fail(GesNetworkCodes.QueueFull);
    }

    // Receiver: reads a compensation answer and reports it.
    private bool ReceiveCompensationAnswer(int index, ReadOnlySpan<byte> message)
    {
        var cursor = new GesWireCursor(message.Slice(1));
        var transaction = checked((long)cursor.ReadVarint());
        var tag = cursor.ReadText(Link.MaxModuleBytes);
        if (!cursor.AtEnd || transaction < 1) return Fail(GesNetworkCodes.Malformed);
        var reason = GesTransactionReason.None;
        if (tag.Length > 0 && (!TryReason(tag, out reason) || !IsCompensationReason(reason))) return Fail(GesNetworkCodes.Malformed);
        return ReserveEvent(GesNetworkEventKind.CompensationAnswered, index, 0, Counter.None, string.Empty, string.Empty, false, 0, transaction, (long)reason, out _)
            || Fail(GesNetworkCodes.QueueFull);
    }

    // The reasons an owner answers a compensation with.
    private static bool IsCompensationReason(GesTransactionReason reason)
        => reason is GesTransactionReason.None or GesTransactionReason.Conflict or GesTransactionReason.Expired or GesTransactionReason.NotFound
            or GesTransactionReason.NotCompensable or GesTransactionReason.OwnerLimit or GesTransactionReason.Unreachable;

    // The reason of a rejection or compensation tag, such as noRight or expired.
    private static bool TryReason(string tag, out GesTransactionReason reason)
    {
        for (var candidate = GesTransactionReason.StorageLimit; candidate <= GesTransactionReason.FailedValue; candidate++)
        {
            if (!string.Equals(GesTransactionLog.ReasonTag(candidate), tag, StringComparison.Ordinal)) continue;
            reason = candidate;
            return true;
        }

        reason = GesTransactionReason.None;
        return false;
    }

    // Whether a text is a tag name a rejection may carry as its detail.
    private static bool IsDetail(string detail)
    {
        try
        {
            GesChangeDecision.Reject(GesTransactionReason.Refused, detail);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // The route and the answer sink of a connection.
    private sealed class ChangeEnd(GesNetworkConnection connection) : IGesChangeRoute, IGesChangeAnswerSink, IGesCompensationSink, IGesStoreListener
    {
        public void Send(long transactionId, GesValue key, IReadOnlyList<GesChangeOperation> operations, bool overwrite)
            => connection.SendChangeRequest(transactionId, key, operations, overwrite);

        public void Compensate(long transactionId, string typeName) => connection.SendCompensation(transactionId, typeName);

        public bool Subscribe(GesSubscriptionTarget target) => target is not null && connection.SendSubscribe(target);

        public bool CanSubscribe(GesSubscriptionTarget target) => target is not null && connection.CanSubscribe(target);

        public void Unsubscribe(GesSubscriptionTarget target)
        {
            if (target is not null) connection.SendUnsubscribe(target);
        }

        public bool SubscribesStore(string typeName, string projection) => typeName is not null && projection is not null && connection.SubscribesStore(typeName, projection);

        public bool HasViews(string typeName) => typeName is not null && connection.Network.Views(typeName).Length > 1;

        public string? ReadView(string typeName, string projection)
            => typeName is not null && projection is not null && connection.Network.ReadStore(typeName, projection) is { } store ? store.Projection?.Name ?? "" : null;

        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
            => connection.PushChanges(typeName, created, changed, removed);

        public void CompensationAnswered(GesCompensationRequest request, GesTransactionReason reason)
        {
            if (request is null) throw new ArgumentNullException(nameof(request));
            if (!IsCompensationReason(reason)) throw new ArgumentException($"The reason {reason} answers no compensation.", nameof(reason));
            // As a change answer: one the queue cannot take would leave the writer waiting, so it closes the connection.
            if (connection.Live && connection.FindView(request.TypeName, request.Projection) is { } store && connection._storeLinks[store.Index].Owner
                && connection.SendCompensationAnswer(store.Index, request.Transaction, reason) != GesNetworkSendStatus.Queued)
                connection.Fail(GesNetworkCodes.QueueFull);
        }

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer)
        {
            // An answer the queue cannot take would leave the writer waiting, so it closes the connection as an automatic one does.
            if (connection.Live && connection.FindView(request.Operations[0].TypeName, request.Operations[0].Projection) is { } store && connection._storeLinks[store.Index].Owner
                && connection.SendChangeAnswer(store.Index, request.Transaction, answer.Reason, answer.Detail, answer.Conflicts, answer.Issues) != GesNetworkSendStatus.Queued)
                connection.Fail(GesNetworkCodes.QueueFull);
        }
    }
}
