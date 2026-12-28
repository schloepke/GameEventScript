// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

internal sealed class RuntimeObservations(string publishSink) : IGesRuntimeObserver, IGesPublishSink
{
    private readonly List<GameEventScriptMessage> _local = new();
    private readonly List<GameEventScriptMessage> _outbound = new();
    private readonly List<object> _limits = new();
    private readonly List<object> _diagnostics = new();
    private readonly List<Dictionary<string, object>> _trace = new();
    // Receives the compensations that failed.
    private AdapterChanges? _changes;

    internal static object Run(GameEventScriptProgram program, JsonElement request) => Run(new Dictionary<string, GameEventScriptProgram> { ["main"] = program }, request);

    internal static object Run(IReadOnlyDictionary<string, GameEventScriptProgram> programs, JsonElement request, AdapterHandles? handles = null)
    {
        var hosts = new object[request.GetProperty("hostCount").GetInt32()];
        for (var index = 0; index < hosts.Length; index++) hosts[index] = RunHost(programs, request, handles);
        return new { hosts };
    }

    private static object RunHost(IReadOnlyDictionary<string, GameEventScriptProgram> programs, JsonElement request, AdapterHandles? handles)
    {
        var observer = new RuntimeObservations(request.GetProperty("publishSink").GetString()!);
        var clock = new VirtualClock();
        var builder = GameEventScriptHost.CreateBuilder().WithClock(clock).WithWallClock(new SteppingWallClock()).WithRuntimeObserver(observer)
            .WithExternalTypeRegistry(GameEventScript.Tests.Conformance.GameEventScriptConformanceExternalTypes.Registry)
            .WithExtensionRegistry(GesHostLibrary.Extensions(GesGeometryLibrary.Extensions(new RuntimeFixtures()))).WithRuntimeLimits(CreateLimits(request.GetProperty("limits")));
        if (request.GetProperty("publishSink").GetString() != "absent") builder.WithPublishSink(observer);
        if (request.GetProperty("limits").TryGetProperty("idempotencyWindowMicroseconds", out var window)) builder.WithIdempotencyWindow(window.GetInt64());
        handles?.Register(builder, clock);
        var changes = new AdapterChanges(handles);
        observer._changes = changes;
        handles?.RegisterChanges(builder, changes);
        RuntimeRandom.Configure(builder, request.GetProperty("random"));
        var host = builder.Build();
        changes.Host = host;
        var scenario = new HostScenario(host, programs, request, clock, handles, changes);
        scenario.Configure();
        host.Start();
        if (host.IsReady && request.GetProperty("initializationPump").GetString() == "completion") host.RunToCompletion();
        var initialization = observer.Capture();
        initialization["actions"] = scenario.Actions.ToArray();
        scenario.CaptureState(initialization);
        var resolvedRefs = handles?.ResolveRefs(host) ?? [];
        var steps = new Dictionary<string, object>();
        foreach (var step in request.GetProperty("steps").EnumerateArray())
        {
            observer.Clear();
            scenario.Actions.Clear();
            changes.Clear();
            var stepId = step.GetProperty("id").GetString()!;
            if (request.GetProperty("stepActions").TryGetProperty(stepId, out var actions)) scenario.Apply("step/" + stepId, actions);
            bool accepted;
            object? rejection = null;
            try
            {
                handles?.Arrive();
                var input = RuntimeValues.DecodeMessage(step.GetProperty("input"));
                var route = step.GetProperty("route");
                accepted = route.ValueKind == JsonValueKind.Null
                    ? host.Receive(input)
                    : host.Receive(input, route.GetProperty("source").GetInt64(), route.GetProperty("route").GetInt32(), route.GetProperty("latest").GetBoolean());
            }
            catch (GesWireException exception)
            {
                // Receive rejects an input it cannot enqueue, such as a handle with an unresolved ref.
                accepted = false;
                rejection = new { phase = "wire", code = exception.Code, path = exception.Path };
            }

            var paused = false;
            var waiting = false;
            var frameOpcodes = new List<int>();
            if (host.IsReady)
            {
                var pump = step.GetProperty("pump").GetString();
                if (pump == "completion")
                {
                    var execution = host.RunToCompletion();
                    paused = execution.State == GesExecutionState.Paused;
                    waiting = execution.State == GesExecutionState.Waiting;
                }
                else if (pump is "frame" or "frames")
                {
                    var frames = 0;
                    GesExecutionResult execution;
                    do
                    {
                        if (++frames > 1_000_000) throw new InvalidOperationException("MaxFramesPerStep exceeded.");
                        execution = host.ExecuteFrame(step.GetProperty("budget").GetInt32());
                        frameOpcodes.Add(execution.ExecutedOpcodes);
                        paused |= execution.State == GesExecutionState.Paused;
                        waiting = execution.State == GesExecutionState.Waiting;
                    }
                    while (pump == "frames" && execution.State == GesExecutionState.Paused);
                }
            }
            var result = observer.Capture();
            scenario.CaptureState(result);
            result["actions"] = scenario.Actions.ToArray();
            result["accepted"] = accepted;
            result["rejection"] = rejection!;
            result["paused"] = paused;
            result["waiting"] = waiting;
            result["frameOpcodes"] = frameOpcodes;
            steps.Add(step.GetProperty("id").GetString()!, result);
        }
        return new { initialization, steps, resolvedRefs };
    }

    internal static GesRuntimeLimits CreateLimits(JsonElement limits)
    {
        var defaults = GesRuntimeLimits.Default;
        int Read(string name, int fallback) => limits.TryGetProperty(name, out var item) ? item.GetInt32() : fallback;
        return new GesRuntimeLimits
        {
            MaxProcessedMessagesPerRun = Read("maxProcessedMessagesPerRun", defaults.MaxProcessedMessagesPerRun),
            MaxQueuedMessages = Read("maxQueuedMessages", defaults.MaxQueuedMessages),
            MaxNamedTimers = Read("maxNamedTimers", defaults.MaxNamedTimers),
            MaxExecutionSteps = Read("maxExecutionSteps", defaults.MaxExecutionSteps),
            MaxRegisterValues = Read("maxRegisterValues", defaults.MaxRegisterValues),
            MaxLoopIterations = Read("maxLoopIterations", defaults.MaxLoopIterations),
            MaxCallDepth = Read("maxCallDepth", defaults.MaxCallDepth),
            MaxRandomScopeDepth = Read("maxRandomScopeDepth", defaults.MaxRandomScopeDepth),
            MaxRangeItems = Read("maxRangeItems", defaults.MaxRangeItems),
            MaxGeneratedCollectionItems = Read("maxGeneratedCollectionItems", defaults.MaxGeneratedCollectionItems),
            MaxValueDepth = Read("maxValueDepth", defaults.MaxValueDepth),
            MaxDiceCount = Read("maxDiceCount", defaults.MaxDiceCount),
            MaxDiceSides = Read("maxDiceSides", defaults.MaxDiceSides),
            MaxPendingTransactions = Read("maxPendingTransactions", defaults.MaxPendingTransactions),
            MaxTransactionLog = Read("maxTransactionLog", defaults.MaxTransactionLog),
            MaxIdempotencyKeys = Read("maxIdempotencyKeys", defaults.MaxIdempotencyKeys),
            MaxIdempotencyKeysPerParty = Read("maxIdempotencyKeysPerParty", defaults.MaxIdempotencyKeysPerParty),
            MaxCompensationImages = Read("maxCompensationImages", defaults.MaxCompensationImages)
        };
    }

    private Dictionary<string, object> Capture() => new()
    {
        ["local"] = _local.Select(RuntimeValues.EncodeMessage).ToArray(),
        ["outbound"] = _outbound.Select(RuntimeValues.EncodeMessage).ToArray(),
        ["runtimeLimits"] = _limits.ToArray(),
        ["diagnostics"] = _diagnostics.ToArray(),
        ["trace"] = _trace.Select(item => item.ToDictionary(pair => pair.Key, pair => pair.Value is GameEventScriptMessage message ? RuntimeValues.EncodeMessage(message) : pair.Value)).ToArray()
    };

    private void Clear()
    {
        _local.Clear();
        _outbound.Clear();
        _limits.Clear();
        _diagnostics.Clear();
        _trace.Clear();
    }

    /// <summary>Records the attempted emission and its acceptance at the callback position.</summary>
    public void MessageEmitted(GameEventScriptMessage message, long id, bool accepted)
    {
        _local.Add(message);
        _trace.Add(new() { ["event"] = "emit", ["message"] = message, ["id"] = Id(id), ["accepted"] = accepted });
    }

    /// <summary>Records publication with all final-delivery acceptance flags.</summary>
    public void MessagePublished(GameEventScriptMessage message, long id, GesPublishResult result)
    {
        _local.Add(message);
        _trace.Add(new()
        {
            ["event"] = "publish",
            ["message"] = message,
            ["id"] = Id(id),
            ["result"] = new { localAccepted = result.LocalAccepted, outboundAttempted = result.OutboundAttempted, outboundAccepted = result.OutboundAccepted, anyAccepted = result.AnyAccepted }
        });
    }

    /// <summary>Records every outbound attempt before accepting, rejecting or throwing as configured.</summary>
    public bool Publish(GameEventScriptMessage message)
    {
        _outbound.Add(message);
        return publishSink switch
        {
            "accept" => true,
            "reject" => false,
            _ => throw new InvalidOperationException("Configured publish sink failure.")
        };
    }

    /// <summary>Records dispatch entry without serializing message values inside the callback.</summary>
    public void DispatchStarted(GameEventScriptMessage message, long id, string dispatchSignatureId)
        => _trace.Add(new() { ["event"] = "dispatchStarted", ["message"] = message, ["id"] = Id(id), ["signatureId"] = dispatchSignatureId });

    /// <summary>Records a compensation that failed in the changes observation.</summary>
    public void CompensationFailed(long id, int part, GesTransactionReason reason) => _changes?.Failed(id, reason);

    /// <summary>Records a removal rule without effect in the changes observation.</summary>
    public void RootRuleInactive(string typeName, string rootName) => _changes?.RuleInactive(typeName, rootName);

    /// <summary>Records dispatch completion in callback order.</summary>
    public void DispatchCompleted(GameEventScriptMessage message, long id, string dispatchSignatureId)
        => _trace.Add(new() { ["event"] = "dispatchCompleted", ["message"] = message, ["id"] = Id(id), ["signatureId"] = dispatchSignatureId });

    /// <summary>Records a dispatch the host skipped because a <c>resolved</c> argument is missing.</summary>
    public void DispatchSkipped(GameEventScriptMessage message, long id, string dispatchSignatureId, int argument)
        => _trace.Add(new() { ["event"] = "dispatchSkipped", ["message"] = message, ["id"] = Id(id), ["signatureId"] = dispatchSignatureId, ["argument"] = argument });

    /// <summary>Records a delayed send with its send ID and absolute deadline, and a named send's name and period, as exact decimal text.</summary>
    public void MessageScheduled(GameEventScriptMessage message, long id, long deadline, bool publish, GesValue name, long period)
    {
        var item = new Dictionary<string, object>
        {
            ["event"] = "scheduled",
            ["message"] = message,
            ["id"] = Id(id),
            ["deadline"] = deadline.ToString(CultureInfo.InvariantCulture),
            ["publish"] = publish
        };
        // Only named sends report their name and period, so unnamed traces stay unchanged.
        if (!name.IsNothing)
        {
            item["name"] = TimerName(name);
            item["period"] = period.ToString(CultureInfo.InvariantCulture);
        }
        _trace.Add(item);
    }

    // A Text timer name as its text, a handle name as its text form, which starts with @.
    // A handle name as its text form, a Text name as a single-quoted text literal, so the two stay distinct.
    internal static string TimerName(GesValue name) => name.Handle?.ToString() ?? "'" + name.AsText().Replace("'", "''") + "'";

    /// <summary>Records one host reset.</summary>
    public void HostReset()
        => _trace.Add(new() { ["event"] = "reset" });

    /// <summary>Records the send ID of a delayed send removed before it became due.</summary>
    public void MessageDiscarded(long id)
        => _trace.Add(new() { ["event"] = "discarded", ["id"] = Id(id) });

    // Whether a function call runs, whose transactions the trace shows.
    private bool _calls;

    /// <summary>Records the begin of a function call.</summary>
    public void FunctionCallStarted(GesExportedFunction function)
    {
        _calls = true;
        _trace.Add(new() { ["event"] = "functionStarted", ["function"] = function.SignatureId });
    }

    /// <summary>Records how a function call ended.</summary>
    public void FunctionCallCompleted(GesExportedFunction function, GesFunctionStatus status, int steps)
    {
        _calls = false;
        var name = status.ToString();
        _trace.Add(new() { ["event"] = "functionCompleted", ["function"] = function.SignatureId, ["status"] = char.ToLowerInvariant(name[0]) + name[1..], ["steps"] = steps });
    }

    /// <summary>Records the commit of a function call.</summary>
    public void TransactionCommitted(long id, long delta)
    {
        if (_calls) _trace.Add(new() { ["event"] = "transactionCommitted", ["id"] = Id(id), ["delta"] = delta });
    }

    /// <summary>Records a rejected block or commit of a function call.</summary>
    public void TransactionRejected(long id, GesTransactionReason reason)
    {
        if (_calls) _trace.Add(new() { ["event"] = "transactionRejected", ["id"] = Id(id), ["reason"] = AdapterChanges.Tag(reason) });
    }

    // Send IDs are exact Int64 values, transported as decimal text.
    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>Records stable limit fields in both limit observations and the callback trace.</summary>
    public void RuntimeLimitReached(string limitName, string detail, int limit)
    {
        var value = new { name = limitName, limit };
        _limits.Add(value);
        _trace.Add(new() { ["event"] = "runtimeLimit", ["runtimeLimit"] = value });
    }

    /// <summary>Records structured diagnostics in both channels, excluding English diagnostic text.</summary>
    public void RuntimeError(GesDiagnostic diagnostic)
    {
        var value = CompilerObservations.Diagnostic(diagnostic);
        _diagnostics.Add(value);
        _trace.Add(new() { ["event"] = "diagnostic", ["diagnostic"] = value });
    }
}

// The wall clock of every script host of the corpus: it starts at 2026-12-16T09:00Z and goes one second on at each reading, so
// that a case sees how often the host reads it (specs/HostRuntime.md#wall-clock).
internal sealed class SteppingWallClock : IGesWallClock
{
    internal const long Start = 1797411600000;
    private long _next = Start;

    public long UnixMilliseconds
    {
        get
        {
            var reading = _next;
            _next += 1000;
            return reading;
        }
    }
}
