// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    private readonly GesMessageQueue _startupQueue = new(4);
    private GesStartResult? _startResult;
    private GesStartResult? _initializationFailure;
    private int _initializationOpcodes, _initializationEmits, _initializationPublishes;
    private bool _starting;
    private bool _pumping;
    private bool _executingScript;
    // Counts host operations outside pumping that may call the observer or publish sink, so those callbacks cannot reset the host.
    private int _callbackDepth;
    // Whether a commit writer or a native source's Commit runs, outside a pump for a store load, so that it cannot pump the host.
    private bool _storageCallback;
    private GesProgramInstance? _initializationInstance;
    private GesDiagnostic? _initializationDiagnostic;
    private List<GesDeferredPublication>? _initializationPublications;
    private List<GesDeferredPublication>? _startupPublications;

    /// <summary>Gets whether the initial load group started successfully. Pending messages and later instance failures do not change this value.</summary>
    public bool IsReady => _startResult is { State: GesStartState.Ready };

    /// <summary>Initializes the complete initial load group in load order without dispatching ordinary messages.</summary>
    /// <returns>The shared startup outcome. Repeated calls return the original result without running initialization again.</returns>
    /// <remarks>Register all programs and native handlers before calling this method. A failed start is terminal until <see cref="Reset"/> returns the host to the loading state.</remarks>
    /// <exception cref="InvalidOperationException">The host is already executing a callback or initialization.</exception>
    public GesStartResult Start()
    {
        if (_pumping || _starting || _storageCallback) throw new InvalidOperationException("A host cannot be started recursively.");
        if (_startResult is { } existing) return existing;
        var opcodes = 0;
        var processed = 0;
        var emitted = 0;
        var published = 0;
        _starting = true;
        _pumping = true;
        try
        {
            if (_observer is { } observer)
                foreach (var (type, root) in Storage.InactiveRootRules()) observer.RootRuleInactive(type, root);
            while (_startupQueue.Count > 0 || _hasActiveMessage)
            {
                var execution = ExecuteFrameCore(int.MaxValue);
                opcodes += execution.ExecutedOpcodes;
                processed += execution.ProcessedMessages;
                emitted += execution.EmittedMessages;
                published += execution.PublishedMessages;
                if (execution.State is GesExecutionState.RuntimeError or GesExecutionState.RuntimeLimitReached)
                {
                    var state = execution.State == GesExecutionState.RuntimeError
                        ? GesStartState.RuntimeError : GesStartState.RuntimeLimitReached;
                    var failure = new GesStartResult(state, execution.Diagnostic ?? _initializationFailure?.Diagnostic ?? InitializationLimitDiagnostic(null), opcodes, processed, emitted, published);
                    _startResult = failure;
                    while (_instances is { } instance)
                    {
                        var prior = instance.StartResult;
                        instance.StartResult = new(state, failure.Diagnostic, prior?.ExecutedOpcodes ?? 0, prior?.ProcessedMessages ?? 0,
                            prior?.EmittedMessages ?? 0, prior?.PublishedMessages ?? 0);
                        instance.Detach();
                    }
                    // Discards are reported once: pending initializations, then queued messages, then delayed entries.
                    _startupQueue.Clear(_observer);
                    _queue.Clear(_observer);
                    ClearDelayed();
                    DiscardDeferredPublications(_startupPublications);
                    return failure;
                }
            }
            var ready = new GesStartResult(GesStartState.Ready, null, opcodes, processed, emitted, published);
            for (var instance = _instances; instance is not null; instance = instance.NextRegistration)
                instance.StartResult ??= new(GesStartState.Ready);
            _startResult = ready;
            ChangeHandlers();
            FlushPublications(_startupPublications);
            return ready;
        }
        finally
        {
            _starting = false;
            _pumping = false;
            UpdateIdleDuration();
        }
    }

    // Marks the call of a commit writer or of a native source's Commit as a callback of the host.
    internal void BeginStorageCallback()
    {
        _callbackDepth++;
        _storageCallback = true;
    }

    internal void EndStorageCallback()
    {
        _storageCallback = false;
        _callbackDepth--;
    }

    private void CompleteInitialization()
    {
        if (_initializationInstance is not { } instance) return;
        instance.StartResult = new(GesStartState.Ready, null, _initializationOpcodes, 1, _initializationEmits, _initializationPublishes);
        _initializationInstance = null;
        _initializationDiagnostic = null;
        if (_starting && _initializationPublications is { Count: > 0 } publications)
        {
            _startupPublications ??= new();
            _startupPublications.AddRange(publications);
            publications.Clear();
        }
        else FlushPublications(_initializationPublications);
    }

    private void FailInitialization(GesStartState state)
    {
        if (_initializationInstance is not { } instance) return;
        instance.StartResult = new(state, _initializationDiagnostic ?? InitializationLimitDiagnostic(instance), _initializationOpcodes, 0, _initializationEmits, _initializationPublishes);
        _initializationFailure = instance.StartResult;
        instance.Detach();
        _initializationInstance = null;
        _initializationDiagnostic = null;
        _hasActiveMessage = false;
        // A failure during Start fails the whole group, which then discards and reports every entry in one pass.
        if (_starting)
        {
            if (_initializationPublications is { Count: > 0 } publications)
            {
                _startupPublications ??= new();
                _startupPublications.AddRange(publications);
                publications.Clear();
            }

            return;
        }

        _queue.RemoveFailedRecipients(_observer);
        RemoveFailedDelayed();
        DiscardDeferredPublications(_initializationPublications);
    }

    // A deferred publication with a local queue entry was reported with that entry; one that only waited for the sink is
    // reported here, in send-ID order, so every send ID of a failed initialization reaches the observer.
    private void DiscardDeferredPublications(List<GesDeferredPublication>? publications)
    {
        if (publications is null) return;
        if (_observer is { } observer)
        {
            foreach (var publication in publications)
                if (!publication.LocalAccepted) observer.MessageDiscarded(publication.Id);
        }

        publications.Clear();
    }

    private static GesDiagnostic InitializationLimitDiagnostic(GesProgramInstance? instance)
        => new(GesDiagnosticPhase.Runtime, GesDiagnosticCodes.RuntimeInitializationLimitReached, "Initialization exceeded a runtime limit.",
            ProgramName: instance?.Program.ModuleName, HandlerName: "initialization()");

    private void FlushPublications(List<GesDeferredPublication>? publications)
    {
        if (publications is null) return;
        foreach (var publication in publications)
        {
            var attempted = _publishSink is not null;
            var accepted = false;
            if (attempted)
            {
                try { accepted = _publishSink!.Publish(publication.Message); }
                catch (Exception exception)
                {
                    _observer?.RuntimeError(new GesDiagnostic(GesDiagnosticPhase.Runtime,
                        GesDiagnosticCodes.RuntimePublishSinkFailure, "Publish sink failed.",
                        ProgramName: publication.Instance.Program.ModuleName, HandlerName: "initialization()",
                        TechnicalDetails: GesRuntimeExceptionText.Describe(exception)));
                }
            }
            _observer?.MessagePublished(publication.Message, publication.Id, new(publication.LocalAccepted, attempted, accepted));
        }
        publications.Clear();
    }
}
