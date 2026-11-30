// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    private long? _idleSinceMicroseconds;

    /// <summary>Gets the elapsed whole microseconds in the current ready, work-free phase, or null before readiness or while work is active, queued or delayed.</summary>
    /// <remarks>Uses the host's monotonic clock. Reading never pumps or schedules work. Rejected messages do not reset the duration; callers must serialize access as for other host operations.</remarks>
    public long? IdleDurationMicroseconds => IsReady && !_pumping && IsIdle && _idleSinceMicroseconds is { } since
        ? Math.Max(0, _clock.ElapsedMicroseconds - since) : null;

    private void UpdateIdleDuration()
    {
        if (IsReady && IsIdle) _idleSinceMicroseconds ??= _clock.ElapsedMicroseconds;
        else _idleSinceMicroseconds = null;
    }

    private readonly IGesClock _clock;
    private GesDelayedQueue? _delayed;

    /// <summary>
    /// Gets whole microseconds until the earliest delayed message or change request deadline, or null when neither remains.
    /// Reading never pumps the host.
    /// </summary>
    public long? NextMessageDelay
    {
        get
        {
            long? first = _delayed is { Count: > 0 } ? _delayed.First.Deadline : null;
            if (NextChangeDeadline is { } deadline && (first is null || deadline < first)) first = deadline;
            return first is { } due ? Math.Max(0, due - _clock.ElapsedMicroseconds) : null;
        }
    }

    internal bool SendFromContext(GameEventScriptMessage message, bool publish, long microseconds)
    {
        // Pumping already rejects Reset, so the hot path skips the guard.
        if (_pumping) return SendFromContextCore(message, publish, microseconds);
        _callbackDepth++;
        try { return SendFromContextCore(message, publish, microseconds); }
        finally { _callbackDepth--; }
    }

    private bool SendFromContextCore(GameEventScriptMessage message, bool publish, long microseconds)
    {
        if (microseconds < 0 || _random.HasActiveScopeFault) return false;
        if (microseconds == 0)
        {
            // Absence of a recipient is still successful acceptance; a full queue is not.
            if (IsMessageQueueFull && (HasMatch(message, Get(_exact, message.SignatureId), Get(_byName, message.Name)) ||
                !GesSystemEndpoints.IsUndeliverableName(message.Name) && HasMatch(message, Get(_exact, GesSystemEndpoints.UndeliverableSignatureId), Get(_byName, GesSystemEndpoints.UndeliverableName))))
            {
                _context.RuntimeBudget.Exhaust(nameof(GesRuntimeLimits.MaxQueuedMessages), "Message queue limit reached.", _limits.MaxQueuedMessages);
                return false;
            }
            if (publish) PublishFromContext(message);
            else EmitFromContext(message);
            return !_context.RuntimeBudget.IsExhausted;
        }
        if (publish) RejectInternal(message);
        var now = _clock.ElapsedMicroseconds;
        if (now < 0 || microseconds > long.MaxValue - now) return false;
        var exact = Get(_exact, message.SignatureId);
        var names = Get(_byName, message.Name);
        var local = HasMatch(message, exact, names);
        if (!local && !GesSystemEndpoints.IsUndeliverableName(message.Name))
        {
            exact = Get(_exact, GesSystemEndpoints.UndeliverableSignatureId);
            names = Get(_byName, GesSystemEndpoints.UndeliverableName);
            local = HasMatch(message, exact, names);
        }
        // An emit without recipients can never be delivered; like the instant emit it is observed as not queued.
        if (!local && !publish)
        {
            EmitFromContext(message);
            return !_context.RuntimeBudget.IsExhausted;
        }
        if (IsMessageQueueFull)
        {
            _context.RuntimeBudget.Exhaust(nameof(GesRuntimeLimits.MaxQueuedMessages), "Delayed message queue limit reached.", _limits.MaxQueuedMessages);
            return false;
        }
        var pending = new GesPendingMessage(message, exact, names, ++_lastSendId, initializationOutput: _initializationInstance);
        var delayed = new GesDelayedMessage(now + microseconds, pending, publish, _initializationInstance, _activeHandler?.Instance);
        _delayed ??= new();
        _delayed.Add(in delayed);
        _idleSinceMicroseconds = null;
        _observer?.MessageScheduled(message, delayed.Id, delayed.Deadline, publish, default, 0);
        if (publish)
        {
            _stepPublishedMessages++;
            if (_initializationInstance is not null) _initializationPublishes++;
        }
        else
        {
            _stepEmittedMessages++;
            if (_initializationInstance is not null) _initializationEmits++;
            _observer?.MessageEmitted(message, delayed.Id, true);
        }
        return true;
    }

    private void PromoteDelayed()
    {
        if (_delayed is not { Count: > 0 }) return;
        var now = _clock.ElapsedMicroseconds;
        while (_delayed.Count > 0 && _delayed.First.Deadline <= now)
        {
            // Failed initializations removed their entries already, so every due entry is delivered.
            var delayed = _delayed.RemoveFirst();
            if (delayed.Timer is not null)
            {
                PromoteTimer(in delayed, now);
                continue;
            }

            var localAccepted = delayed.Pending.HasRecipients() && Admit(delayed.Pending);
            if (!delayed.Publish) continue;
            var attempted = _publishSink is not null;
            var accepted = false;
            if (attempted)
            {
                try { accepted = _publishSink!.Publish(delayed.Pending.Message); }
                catch (Exception exception)
                {
                    _observer?.RuntimeError(CreateRuntimeDiagnostic(GesDiagnosticCodes.RuntimePublishSinkFailure, "Publish sink failed.", GesRuntimeExceptionText.Describe(exception)));
                }
            }
            _observer?.MessagePublished(delayed.Pending.Message, delayed.Id, new(localAccepted, attempted, accepted));
        }
    }

    // Removes entries abandoned by a failed initialization. Each is reported in deadline order before the list
    // changes, so a throwing observer cannot leave it inconsistent.
    private void RemoveFailedDelayed()
    {
        if (_delayed is null) return;
        if (_observer is { } observer)
        {
            foreach (var entry in _delayed.InOrder())
            {
                if (entry.IsAbandoned) observer.MessageDiscarded(entry.Id);
            }
        }

        _delayed.RemoveAll(static item => item.IsAbandoned);
    }

    // Discards every delayed entry, reporting each in deadline order.
    private void ClearDelayed()
    {
        if (_delayed is null) return;
        if (_observer is { } observer)
        {
            foreach (var entry in _delayed.InOrder()) observer.MessageDiscarded(entry.Id);
        }

        _delayed.Clear();
    }
}
