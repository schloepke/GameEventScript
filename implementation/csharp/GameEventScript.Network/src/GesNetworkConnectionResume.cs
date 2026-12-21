// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using GameEventScript.Api;
using Wire = GameEventScript.Network.GesNetworkWire;

namespace GameEventScript.Network;

// Resuming (specs/Network.md#resuming): a server with a resume window gives its client a resume key in welcome and keeps the
// session of a client whose transport ended. A client end that reconnects presents the key with the counts of what it
// received; when the server's host resumes, both sides keep the session and send again what the other side lacks, byte for
// byte, so every reliable message and transfer arrives exactly once.
public sealed partial class GesNetworkConnection
{
    // A server's resume window in microseconds; 0 for none and on a client.
    private readonly long _resumeWindow;

    // Client: the key of the last welcome, presented by the next resume hello. Server: the valid key of the session, and the
    // key of a resuming welcome until the client's first data packet commits the resumption; both stay valid until then.
    private byte[]? _resumeKey;
    private byte[]? _pendingKey;
    private bool _resumePending;

    // Server: the resume field of the welcome: none, a new session or a resumed one, with its key and received counts.
    private byte _welcomeResume;
    private byte[]? _welcomeKey;
    private long _welcomeReliable;
    private long _welcomeTransfer;

    // Client: whether the last hello presented a key; a welcome that resumes answers only such a hello.
    private bool _helloResumes;

    // The queue serials of the first reliable message and transfer of the session: the counts of the peer start there.
    private long _reliableBase;
    private long _transferBase;

    // Server: the connection the transport of this connection now carries after a resumption (this one then forwards every
    // call of its link), and the connection whose transport this one uses; null for its own.
    private GesNetworkConnection? _forward;
    private GesNetworkConnection? _carrier;
    private long _keyDraws;

    // Client: whether a reconnect attempt presents the resume key; set by the client end from its policy.
    internal bool ResumeAttempts;

    // Client: whether the last welcome resumed the session.
    internal bool LastResumed { get; private set; }

    // Server: the draws of the test resume keys, shared by the connections of a server end so that no two keys repeat.
    internal GesNetworkResumeKeys? KeySource;

    // Server: the key and counts a resume hello presented; null without one.
    internal byte[]? PresentedKey { get; private set; }

    internal long PresentedReliable { get; private set; }

    internal long PresentedTransfer { get; private set; }

    internal long ResumeWindow => _resumeWindow;

    // Whether the handshake reached encryption.
    internal bool Encrypted => _encrypted;

    // Whether a resumption waits for the client's first data packet.
    internal bool ResumePending => _resumePending;

    // The connection whose state a forwarding connection reports, or null when the target moved to another transport.
    private GesNetworkConnection? Target => _forward is { } target && target._carrier == this ? target : null;

    // Whether the client's next hello presents its key: a reconnect attempt of a client end that resumes.
    private bool HelloPresentsKey => _client && ResumeAttempts && _resumeKey is not null && State == GesNetworkState.Suspended;

    // Server: whether a key opens this session in constant time; the valid key and the pending one are compared both.
    internal bool MatchesKey(ReadOnlySpan<byte> key)
    {
        var current = Same(_resumeKey, key);
        var pending = Same(_pendingKey, key);
        return current | pending;
    }

    private static bool Same(byte[]? held, ReadOnlySpan<byte> key)
    {
        if (held is null || key.Length != held.Length) return false;
        var difference = 0;
        for (var index = 0; index < held.Length; index++) difference |= held[index] ^ key[index];
        return difference == 0;
    }

    // Whether the peer's received counts lie within what this side holds: at least what it released, at most what it sent.
    // Cancelled transfers of a datagram transport leave before the peer counts them, and their cancel frames are resent.
    internal bool AcceptsCounts(long reliable, long transfer) =>
        reliable >= _sendReliable.FirstSerial - _reliableBase && reliable <= _sendReliable.SentSerial(_datagram) - _reliableBase &&
        transfer >= (_datagram ? 0 : _sendBulk.FirstSerial - _transferBase) &&
        transfer <= (_datagram ? _sendBulk.NextSerial : _sendBulk.SentSerial(false)) - _transferBase;

    // Draws a resume key: from the system's random generator, or from the insecure test seed.
    private byte[] DrawResumeKey()
    {
        var key = new byte[Wire.ResumeKeyBytes];
        if (!_testKeys)
        {
            RandomNumberGenerator.Fill(key);
            return key;
        }

        var draw = KeySource is { } source ? source.Draws++ : _keyDraws++;
        Span<byte> input = stackalloc byte[4 + 8 + 8];
        "GESS"u8.CopyTo(input);
        BinaryPrimitives.WriteUInt64LittleEndian(input.Slice(4), _testKeySeed);
        BinaryPrimitives.WriteUInt64LittleEndian(input.Slice(12), (ulong)draw);
        Span<byte> digest = stackalloc byte[32];
        using var sha = SHA256.Create();
        if (!sha.TryComputeHash(input, digest, out _)) throw new InvalidOperationException("SHA-256 wrote no digest.");
        digest.Slice(0, key.Length).CopyTo(key);
        return key;
    }

    // Server: a new session with a window gives its client a key.
    private void IssueResumeKey()
    {
        if (_resumeWindow == 0) return;
        _resumeKey = DrawResumeKey();
        _welcomeKey = _resumeKey;
        _welcomeResume = 1;
    }

    // Writes the resume field of a welcome from the position on and returns the end.
    private int WriteWelcomeResume(Span<byte> packet, int position)
    {
        if (_welcomeResume == 0) return position;
        packet[position++] = _welcomeResume;
        _welcomeKey.CopyTo(packet.Slice(position));
        position += Wire.ResumeKeyBytes;
        if (_welcomeResume != 2) return position;
        Wire.WriteUInt64(packet, position, (ulong)_welcomeReliable);
        Wire.WriteUInt64(packet, position + 8, (ulong)_welcomeTransfer);
        return position + 16;
    }

    // Writes the key and the received counts a resume hello presents.
    private void WriteResumeBlock(Span<byte> block)
    {
        _resumeKey.CopyTo(block);
        Wire.WriteUInt64(block, Wire.ResumeKeyBytes, (ulong)ReceivedReliableCount);
        Wire.WriteUInt64(block, Wire.ResumeKeyBytes + 8, (ulong)ReceivedTransferCount);
    }

    // Reads the key and the counts of a resume hello; false when a count is out of range.
    private bool ReadResumeBlock(ReadOnlySpan<byte> block)
    {
        var reliable = Wire.ReadUInt64(block, Wire.ResumeKeyBytes);
        var transfer = Wire.ReadUInt64(block, Wire.ResumeKeyBytes + 8);
        if (reliable > long.MaxValue || transfer > long.MaxValue) return false;
        PresentedKey = block.Slice(0, Wire.ResumeKeyBytes).ToArray();
        PresentedReliable = (long)reliable;
        PresentedTransfer = (long)transfer;
        return true;
    }

    // Server: takes over the transport of the connecting connection whose hello presented this session's key, as the host's
    // Resume asks. The suspended session sends a welcome that resumes, with a new key and its received counts, and again
    // what the client lacks; the connecting connection forwards every call of its link to this one from now on.
    internal void Adopt(GesNetworkConnection shell, long now)
    {
        if (State == GesNetworkState.Connected) Suspend(GesNetworkCodes.TransportClosed, string.Empty, false);
        _now = Math.Max(_now, Math.Max(now, shell._now));
        _keys = shell._keys;
        shell._keys = null;
        _encrypted = shell._encrypted;
        _security = _encrypted ? GesNetworkSecurity.Encrypted : GesNetworkSecurity.None;
        _peerPacketLimit = shell._peerPacketLimit;
        _baselineLimit = shell._baselineLimit;
        _peerTransferLimit = shell._peerTransferLimit;
        _peerDeflate = shell._peerDeflate;
        _stream = shell._stream;
        _streamLength = shell._streamLength;
        _frameUnits = Math.Min(_frameUnits, shell._frameUnits);
        _lastReceive = _lastSend = _now;
        _detached = false;
        _carrier = shell;
        shell._forward = this;
        State = GesNetworkState.Connected;
        _pendingKey = DrawResumeKey();
        _resumePending = true;
        _welcomeKey = _pendingKey;
        _welcomeResume = 2;
        _welcomeReliable = ReceivedReliableCount;
        _welcomeTransfer = ReceivedTransferCount;
        _welcomePending = true;
        ResumeSession(shell.PresentedReliable, shell.PresentedTransfer);
    }

    // Server: the client's first data packet after a resuming welcome makes the resumption final: the new key replaces the
    // old one, and the connected event tells the end. Until then a replayed hello, which never authenticates a packet, takes
    // nothing over, and a transport that ends returns the session to suspended with both keys valid.
    private void CommitResume()
    {
        _resumePending = false;
        _resumeKey = _pendingKey;
        _pendingKey = null;
        ResumeLeases(false);
        AddEvent(GesNetworkEventKind.Connected, -1, default, Counter.None, string.Empty, string.Empty, false);
    }

    // Ends a suspended connection without a packet, with the code the end gives: network.notResumed.
    internal void Expire(string code)
    {
        if (State != GesNetworkState.Suspended) return;
        DropCode = code;
        DropDetail = string.Empty;
        DropByPeer = false;
        GiveUp();
    }

    // Continues the session over a new transport from the peer's received counts: what the peer received leaves the queues,
    // the rest is sent again from offset 0 with its first ids; partly received messages are dropped and sent again by the
    // peer; latest numbering, latest topic rings and ticks start anew. False when a count is out of range, which closes the
    // connection.
    private bool ResumeSession(long peerReliable, long peerTransfer)
    {
        if (!AcceptsCounts(peerReliable, peerTransfer)) return Fail(GesNetworkCodes.Malformed);
        _sendReliable.Rewind(_reliableBase + peerReliable);
        _sendBulk.Rewind(_transferBase + peerTransfer);
        _nextReliableId = (ushort)peerReliable;
        var unsent = new int[_routeCount];
        for (var index = 0; index < _sendReliable.Count; index++)
        {
            var route = _sendReliable.Route(index);
            if (route < _routeCount) unsent[route]++;
        }

        for (var route = 0; route < _routeCount; route++)
        {
            if (_topics[route] is not { } topic) continue;
            if (_classes[route] == GesNetworkClass.Latest) topic.Reset();
            else if (_localSends[route]) topic.Resume(unsent[route]);
        }

        // A latest route sends its newest state again; a topic only to a subscribed client.
        for (var route = 0; route < _routeCount; route++)
        {
            if (_sendLatest[route] is not { } slot) continue;
            if (_topics[route] is { Subscribed: false }) slot.Reset();
            else slot.Resume();
        }
        ResumeTicks();
        _cancels.LoseAll();
        _written.Clear();
        _bulkWritten = 0;
        _receiveReliable.Reset(false);
        _receiveReliable.NextId = (ushort)ReceivedReliableCount;
        _receiveBulk.Reset(false);
        _receiveBulk.NextId = (ushort)ReceivedTransferCount;
        foreach (var assembly in _receiveLatest) assembly?.Reset(true);
        if (_datagram)
        {
            _orderedReliable!.Reset(false);
            _orderedBulk!.Reset(false);
            foreach (var partial in _partialLatest)
            {
                if (partial is null) continue;
                partial.Active = false;
                partial.HasReported = false;
            }
        }

        RecountPending();
        return true;
    }

    // A resumed session: no tick is in transmission or held and the numbering restarts; a closed tick that waited starts.
    private void ResumeTicks()
    {
        _tickSending = _tickCurrent = _tickFrameDue = false;
        _tickNumber = _nextTick = 0;
        _tickPending = 0;
        Array.Clear(_tickMembers, 0, _tickMembers.Length);
        Array.Clear(_tickUnsent, 0, _tickUnsent.Length);
        Array.Clear(_held, 0, _held.Length);
        Array.Clear(_reported, 0, _reported.Length);
        _hasHeldTick = _hasReportedTick = false;
        _heldTickCount = 0;
        if (_tickWaiting) StartTick();
    }
}

// The draws of the test resume keys of a server end's connections.
internal sealed class GesNetworkResumeKeys
{
    internal long Draws;
}
