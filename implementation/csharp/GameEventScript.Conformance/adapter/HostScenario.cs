// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using GameEventScript.Api;

internal sealed class HostScenario(GameEventScriptHost host, IReadOnlyDictionary<string, GameEventScriptProgram> programs, JsonElement request, VirtualClock clock, AdapterHandles? handles, AdapterChanges changes)
{
    private readonly Dictionary<string, GesProgramInstance> _instances = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GesSubscription> _subscriptions = new(StringComparer.Ordinal);
    private readonly Dictionary<(GesProgramInstance, string), GesPreparedFunction> _functions = [];
    private string _printed = "";
    private long _revision = host.HandlerRevision;
    internal List<object> Actions { get; } = new();

    internal void Configure()
    {
        var deferred = request.GetProperty("deferredPrograms").EnumerateArray().Select(p => p.GetString()!).ToHashSet(StringComparer.Ordinal);
        foreach (var program in programs) if (!deferred.Contains(program.Key)) Load(program.Key);
        foreach (var definition in request.GetProperty("nativeHandlers").EnumerateArray())
            if (definition.GetProperty("initiallySubscribed").GetBoolean()) Subscribe(definition.GetProperty("id").GetString()!);
    }

    internal void Apply(string origin, JsonElement actions)
    {
        if (actions.GetArrayLength() == 0) return;
        var results = new List<object>();
        Actions.Add(new { origin, results });
        foreach (var action in actions.EnumerateArray())
        {
            var operation = action.GetProperty("operation").GetString();
            var target = operation is "reportChanges" or "acceptSubscription" or "loadStores" or "printStores" or "measureDocument" or "submitChangeRequest" or "checkChangeRequest" or "answerChangeRequest"
                or "receiveChangeAnswer" or "compensateChangeRequest" or "receiveCompensationAnswer" or "wantsMessage" or "lease" or "setStoreDocumentLimits" or "callFunction"
                ? ""
                : action.GetProperty("target").GetString()!;
            try
            {
                if (operation == "measureDocument")
                {
                    var usage = host.StoreDocumentLimits.Measure(Document(action.GetProperty("target")));
                    results.Add(new { result = new { scalars = usage.InputScalars, items = usage.Items, percent = usage.Percent }, errors = Array.Empty<object>() });
                    continue;
                }

                if (operation == "callFunction")
                {
                    results.Add(new { result = CallFunction(action.GetProperty("target")), errors = Array.Empty<object>() });
                    continue;
                }

                var result = operation switch
                {
                    "reportChanges" => handles is not null && handles.Report(host, action.GetProperty("target")),
                    "acceptSubscription" => handles is not null && handles.Accept(host, action.GetProperty("target")),
                    "advanceMicroseconds" => clock.Advance(target),
                    "loadProgram" => Load(target),
                    "detachProgram" => _instances.TryGetValue(target, out var instance) && instance.Detach(),
                    "subscribeHandler" => Subscribe(target),
                    "unsubscribeHandler" => _subscriptions.TryGetValue(target, out var subscription) && subscription.Unsubscribe(),
                    "resetHost" => Reset(),
                    "startHost" => StartHost(),
                    "wantsMessage" => Wants(action.GetProperty("target")),
                    "handlerRevisionChanged" => HandlerRevisionChanged(),
                    "setStorageLimit" => SetStorageLimit(target),
                    "setStoreDocumentLimits" => SetStoreDocumentLimits(action.GetProperty("target")),
                    "loadStores" => LoadStores(action.GetProperty("target")),
                    "printStores" => PrintStores(action.GetProperty("target")),
                    "submitChangeRequest" => changes.Submit(host, action.GetProperty("target")),
                    "checkChangeRequest" => changes.Check(action.GetProperty("target")),
                    "answerChangeRequest" => changes.Answer(host, action.GetProperty("target")),
                    "receiveChangeAnswer" => AdapterChanges.Receive(host, action.GetProperty("target")),
                    "compensateChangeRequest" => changes.Compensate(host, action.GetProperty("target")),
                    "lease" => handles is not null && handles.StepLeases(action.GetProperty("target")),
                    "receiveCompensationAnswer" => AdapterChanges.ReceiveCompensation(host, action.GetProperty("target")),
                    _ => throw new ArgumentException("Unknown host action.")
                };
                results.Add(new { result = (bool?)result, errors = Array.Empty<object>() });
            }
            catch (GesDynamicLinkException exception)
            {
                results.Add(new { result = (bool?)null, errors = exception.Diagnostics.Select(CompilerObservations.Diagnostic).ToArray<object>() });
            }
            catch (GesStoreException exception)
            {
                results.Add(new { result = (bool?)null, errors = exception.Diagnostics.Select(StoreDiagnostic).ToArray<object>() });
            }
            catch (GesDocumentException exception)
            {
                // A print that the host could not load, or a measured text that is no document.
                results.Add(new { result = (bool?)null, errors = new object[] { new { phase = "store", code = exception.Code, line = exception.Line, column = exception.Column } } });
            }
        }
    }

    // Calls an exported function of a loaded program, prepared once for the same instance, signature, step limit and seed.
    private string CallFunction(JsonElement target)
    {
        var instance = _instances[target.GetProperty("program").GetString()!];
        var labels = target.GetProperty("labels").EnumerateArray().Select(label => label.GetString()).ToArray();
        int? limit = target.GetProperty("stepLimit") is { ValueKind: JsonValueKind.Number } steps ? steps.GetInt32() : null;
        long? seed = target.GetProperty("seed") is { ValueKind: JsonValueKind.String } text ? long.Parse(text.GetString()!, CultureInfo.InvariantCulture) : null;
        var key = (instance, $"{target.GetProperty("name").GetString()}({string.Join(",", labels)}) {limit} {seed}");
        if (!_functions.TryGetValue(key, out var function)) _functions[key] = function = instance.PrepareFunction(target.GetProperty("name").GetString()!, labels, limit, seed);
        var index = 0;
        foreach (var argument in target.GetProperty("args").EnumerateArray()) function.Arguments[index++] = FunctionApiObservations.Value(argument);
        var result = function.CallWithArguments(target.GetProperty("callLimit") is { ValueKind: JsonValueKind.Number } call ? call.GetInt32() : null);
        return FunctionApiObservations.Describe(result, target.GetProperty("steps").GetBoolean());
    }

    // A rejected reset or start (while the host starts, pumps or runs script) reports false; a start on a ready host returns its original result.
    private bool Reset()
    {
        try
        {
            host.Reset();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    // Asks Wants with the tags as given, with or without `#`.
    private bool Wants(JsonElement target) =>
        host.Wants(target.GetProperty("name").GetString()!, target.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()!).ToArray());

    // Reports whether HandlerRevision changed since the previous check, or since the host was built.
    private bool HandlerRevisionChanged()
    {
        var changed = host.HandlerRevision != _revision;
        _revision = host.HandlerRevision;
        return changed;
    }

    // Sets the host's storage limit in logical bytes; 0 removes it.
    private bool SetStorageLimit(string? target)
    {
        host.StorageLimit = long.Parse(target!, NumberStyles.None, CultureInfo.InvariantCulture);
        return true;
    }

    // Sets the limits of the store documents the host loads and prints.
    private bool SetStoreDocumentLimits(JsonElement target)
    {
        host.StoreDocumentLimits = SchemaApiObservations.DocumentLimits(target)!;
        return true;
    }

    // The document text of a target, or the last printed one.
    private string Document(JsonElement target) => target.TryGetProperty("document", out var text) ? text.GetString()! : _printed;

    // Loads a store document or the last printed text; a rejected transaction or a refused call reports false.
    private bool LoadStores(JsonElement target)
    {
        var document = Document(target);
        try
        {
            var result = host.LoadStores(document, StoreTypes(target));
            changes.Orphaned(result);
            return result.IsCommitted;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    // Prints the owned stores and keeps the text for a later load; a type the host does not own or a refused call
    // reports false.
    private bool PrintStores(JsonElement target)
    {
        if (target.TryGetProperty("committed", out _)) return handles is not null && handles.PrintsLastCommit(host);
        try
        {
            _printed = host.PrintStores(StoreTypes(target), new GesDocumentFormat { Blocks = target.TryGetProperty("blocks", out var blocks) && blocks.GetBoolean() });
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static string[]? StoreTypes(JsonElement target) =>
        target.TryGetProperty("types", out var names) ? names.EnumerateArray().Select(name => name.GetString()!).ToArray() : null;

    private static object StoreDiagnostic(GesStoreDiagnostic diagnostic) => new
    {
        phase = "store",
        code = diagnostic.Code,
        line = diagnostic.Location.Line,
        column = diagnostic.Location.Column,
    };

    private bool StartHost()
    {
        try
        {
            return host.Start().State == GesStartState.Ready;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    internal void CaptureState(Dictionary<string, object> observation)
    {
        changes.Capture(observation);
        observation["hostReady"] = host.IsReady;
        observation["idleDurationMicroseconds"] = host.IdleDurationMicroseconds?.ToString(CultureInfo.InvariantCulture) ?? "none";
        observation["programStarts"] = _instances.ToDictionary(pair => pair.Key, pair => pair.Value.StartResult?.State switch
        {
            GesStartState.Ready => "ready",
            GesStartState.RuntimeError => "runtimeError",
            GesStartState.RuntimeLimitReached => "runtimeLimitReached",
            _ => "pending"
        }, StringComparer.Ordinal);
        observation["pendingTimers"] = host.PendingTimers.Select(timer => new Dictionary<string, object>
        {
            ["name"] = RuntimeObservations.TimerName(timer.Name),
            ["deadline"] = timer.Deadline.ToString(CultureInfo.InvariantCulture),
            ["period"] = timer.Period.ToString(CultureInfo.InvariantCulture),
            ["message"] = timer.MessageName,
            ["program"] = _instances.First(pair => ReferenceEquals(pair.Value, timer.Instance)).Key,
            ["publish"] = timer.Publish
        }).ToArray();
    }

    private bool Load(string id)
    {
        if (_instances.TryGetValue(id, out var instance) && instance.IsAttached) return true;
        _instances[id] = host.Load(programs[id]);
        return true;
    }

    private bool Subscribe(string id)
    {
        if (_subscriptions.TryGetValue(id, out var existing) && existing.IsSubscribed) return true;
        var definition = request.GetProperty("nativeHandlers").EnumerateArray().Single(d => d.GetProperty("id").GetString() == id);
        var handler = NativeHandlers.Create(definition, this);
        var name = definition.GetProperty("message").GetString()!;
        var priority = definition.GetProperty("priority").GetInt32();
        var matching = definition.GetProperty("matchingTags").EnumerateArray().Select(tag => tag.GetString()!).ToArray();
        var without = definition.GetProperty("withoutTags").EnumerateArray().Select(tag => tag.GetString()!).ToArray();
        _subscriptions[id] = definition.GetProperty("messageName").GetBoolean()
            ? host.SubscribeMessageName(name, handler, matching, without, priority)
            : host.Subscribe(GesMessageSignature.Create(name, definition.GetProperty("parameters").EnumerateArray().Select(p => p.GetString()!).ToArray()), handler, matching, without, priority);
        return true;
    }

    // A store load names its document or the printed text; both store actions may name distinct types, and a print may
    // write blocks.
    private static void ValidateStoreAction(JsonElement target, bool load)
    {
        if (target.ValueKind != JsonValueKind.Object || target.EnumerateObject().Any(p => p.Name is not ("document" or "printed" or "types" or "blocks" or "committed")
                || (load ? p.Name is "blocks" or "committed" : p.Name is not ("types" or "blocks" or "committed") || p.Name != "types" && p.Value.ValueKind != JsonValueKind.True))
            || target.TryGetProperty("committed", out _) && target.EnumerateObject().Count() > 1)
            throw new ArgumentException("Invalid store action.");
        var document = target.TryGetProperty("document", out var text);
        var printed = target.TryGetProperty("printed", out var flag);
        if (load && (document == printed || (document && text.ValueKind != JsonValueKind.String) || (printed && flag.ValueKind != JsonValueKind.True)))
            throw new ArgumentException("Invalid store load.");
        if (!target.TryGetProperty("types", out var types)) return;
        if (types.ValueKind != JsonValueKind.Array || types.EnumerateArray().Any(t => t.ValueKind != JsonValueKind.String || t.GetString()!.Length == 0)
            || types.EnumerateArray().Select(t => t.GetString()).Distinct(StringComparer.Ordinal).Count() != types.GetArrayLength())
            throw new ArgumentException("Invalid store action types.");
    }

    internal static void Validate(JsonElement request, IReadOnlySet<string> programs)
    {
        var deferred = request.GetProperty("deferredPrograms").EnumerateArray().Select(p => p.GetString()!).ToArray();
        if (deferred.Any(p => !programs.Contains(p)) || deferred.Distinct(StringComparer.Ordinal).Count() != deferred.Length) throw new ArgumentException("Invalid deferred Programs.");
        var handlers = request.GetProperty("nativeHandlers").EnumerateArray().Select(h => h.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
        void ValidateActions(JsonElement actions)
        {
            foreach (var action in actions.EnumerateArray())
            {
                RuntimeValues.Fields(action, "operation", "target");
                var operation = action.GetProperty("operation").GetString();
                if (operation == "reportChanges")
                {
                    AdapterHandles.ValidateReport(action.GetProperty("target"));
                    continue;
                }

                if (operation == "acceptSubscription")
                {
                    AdapterHandles.ValidateAccept(action.GetProperty("target"));
                    continue;
                }

                if (operation is "submitChangeRequest" or "checkChangeRequest")
                {
                    AdapterChanges.ValidateSubmit(action.GetProperty("target"));
                    continue;
                }

                if (operation == "lease")
                {
                    RuntimeValues.Fields(action.GetProperty("target"), "action", "target");
                    continue;
                }

                if (operation == "answerChangeRequest")
                {
                    AdapterChanges.ValidateAnswer(action.GetProperty("target"));
                    continue;
                }

                if (operation == "receiveChangeAnswer")
                {
                    AdapterChanges.ValidateReceive(action.GetProperty("target"));
                    continue;
                }

                if (operation == "compensateChangeRequest")
                {
                    AdapterChanges.ValidateCompensate(action.GetProperty("target"));
                    continue;
                }

                if (operation == "receiveCompensationAnswer")
                {
                    AdapterChanges.ValidateReceiveCompensation(action.GetProperty("target"));
                    continue;
                }

                if (operation == "callFunction")
                {
                    var called = action.GetProperty("target");
                    RuntimeValues.Fields(called, "program", "name", "labels", "args", "stepLimit", "callLimit", "seed", "steps");
                    if (!programs.Contains(called.GetProperty("program").GetString()!) || string.IsNullOrEmpty(called.GetProperty("name").GetString()))
                        throw new ArgumentException("Invalid function call.");
                    continue;
                }

                if (operation == "wantsMessage")
                {
                    var wanted = action.GetProperty("target");
                    RuntimeValues.Fields(wanted, "name", "tags");
                    if (string.IsNullOrEmpty(wanted.GetProperty("name").GetString()) || wanted.GetProperty("tags").EnumerateArray().Any(tag => tag.ValueKind != JsonValueKind.String))
                        throw new ArgumentException("Invalid wanted message.");
                    continue;
                }

                if (operation == "setStoreDocumentLimits")
                {
                    if (SchemaApiObservations.DocumentLimits(action.GetProperty("target")) is null) throw new ArgumentException("Invalid store document limits.");
                    continue;
                }

                if (operation is "loadStores" or "printStores" or "measureDocument")
                {
                    ValidateStoreAction(action.GetProperty("target"), operation != "printStores");
                    continue;
                }

                var target = action.GetProperty("target").GetString();
                var valid = operation switch
                {
                    "advanceMicroseconds" or "setStorageLimit" => VirtualClock.ValidDuration(target),
                    "loadProgram" => deferred.Contains(target, StringComparer.Ordinal),
                    "detachProgram" => target is not null && programs.Contains(target),
                    "subscribeHandler" or "unsubscribeHandler" => target is not null && handlers.Contains(target),
                    "resetHost" or "startHost" or "handlerRevisionChanged" => target == "host",
                    _ => false
                };
                if (!valid) throw new ArgumentException("Invalid host action target.");
            }
        }
        foreach (var handler in request.GetProperty("nativeHandlers").EnumerateArray()) ValidateActions(handler.GetProperty("actions"));
        var steps = request.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
        foreach (var step in request.GetProperty("stepActions").EnumerateObject())
        {
            if (!steps.Contains(step.Name)) throw new ArgumentException("Unknown action step.");
            ValidateActions(step.Value);
        }
    }
}
