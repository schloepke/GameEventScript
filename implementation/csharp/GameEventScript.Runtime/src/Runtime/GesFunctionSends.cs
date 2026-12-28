// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;

namespace GameEventScript.Runtime;

// The messages of a running function call, held in their order until it returns (specs/HostRuntime.md#sends-of-a-call). Its
// answers are those the receiver would give at once, counting the places the call holds already.
internal sealed class GesFunctionSends
{
    private readonly struct Entry(GameEventScriptMessage message, bool publish)
    {
        internal GameEventScriptMessage Message { get; } = message;
        internal bool Publish { get; } = publish;
    }

    private Entry[] _entries = [];
    private int _count;
    // Places in the receiving host's queue the held messages will take.
    private int _reserved;
    private IGesMessageReceiver? _receiver;
    // The receiver when it is a context, the only one that can say no.
    private GesContext? _context;

    internal int Count => _count;

    internal void Begin(IGesMessageReceiver? receiver)
    {
        _receiver = receiver;
        _context = receiver as GesContext;
    }

    // Every message is kept, also one nobody will take: the host reports it at the release as it would at once.
    internal bool Emit(GameEventScriptMessage message)
    {
        if (_receiver is null) return false;
        var accepted = Reserve(message);
        Add(message, false);
        return accepted;
    }

    internal GesPublishResult Publish(GameEventScriptMessage message)
    {
        if (_receiver is null) return default;
        _context?.RejectInternal(message);
        var accepted = Reserve(message);
        Add(message, true);
        return new GesPublishResult(accepted, false, false, _context?.HasPublishSink == true);
    }

    internal bool IsFullFor(GameEventScriptMessage message) => _context is { } context && !context.HasRoom(_reserved) && context.HasRecipient(message);

    internal bool HasRecipient(GameEventScriptMessage message) => _receiver is not null && (_context is null || _context.HasRecipient(message));

    internal bool HasRoom(int reserved) => _context is null || _context.HasRoom(reserved + _reserved);

    internal bool HasPublishSink => _context?.HasPublishSink == true;

    internal int QueueLimit => _context?.QueueLimit ?? 0;

    internal void RejectInternal(GameEventScriptMessage message) => _context?.RejectInternal(message);

    // Hands the messages to the receiver in their order.
    internal void Release()
    {
        for (var index = 0; index < _count; index++)
        {
            var entry = _entries[index];
            if (_context is { } context)
            {
                if (entry.Publish) context.PublishUnchecked(entry.Message);
                else context.EmitUnchecked(entry.Message);
            }
            else if (entry.Publish) _receiver!.Publish(entry.Message);
            else _receiver!.Emit(entry.Message);
        }
    }

    internal void End()
    {
        if (_count > 0) Array.Clear(_entries, 0, _count);
        _count = 0;
        _reserved = 0;
        _receiver = null;
        _context = null;
    }

    private bool Reserve(GameEventScriptMessage message)
    {
        if (_context is null) return true;
        if (!_context.HasRecipient(message) || !_context.HasRoom(_reserved)) return false;
        _reserved++;
        return true;
    }

    private void Add(GameEventScriptMessage message, bool publish)
    {
        if (_count == _entries.Length) Array.Resize(ref _entries, Math.Max(4, _count * 2));
        _entries[_count++] = new Entry(message, publish);
    }
}
