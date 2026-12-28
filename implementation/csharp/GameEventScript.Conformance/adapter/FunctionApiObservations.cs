// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

/// <summary>Runs the scripted calls of a functionApi case and records them as trace lines.</summary>
internal sealed class FunctionApiObservations
{
    private readonly GameEventScriptProgram _program;
    private readonly GesRuntimeLimits _limits;
    private readonly GesFunctionCaller _caller;
    private readonly Dictionary<string, GesPreparedFunction> _functions = new(StringComparer.Ordinal);
    private readonly List<string> _trace = [];

    private FunctionApiObservations(JsonElement test, JsonElement input)
    {
        _program = AdapterCompiler.Compile(test);
        _limits = RuntimeObservations.CreateLimits(input.GetProperty("limits"));
        long? seed = input.GetProperty("seed") is { ValueKind: JsonValueKind.String } text ? long.Parse(text.GetString()!, CultureInfo.InvariantCulture) : null;
        _caller = new GesFunctionCaller(_program, new RuntimeFixtures(), GameEventScript.Tests.Conformance.GameEventScriptConformanceExternalTypes.Registry, _limits, seed);
    }

    internal static object Run(JsonElement test)
    {
        var input = test.GetProperty("api");
        RuntimeValues.Fields(input, "seed", "limits", "steps");
        var run = new FunctionApiObservations(test, input);
        foreach (var step in input.GetProperty("steps").EnumerateArray())
        {
            RuntimeValues.Fields(step, "action", "target");
            var target = step.GetProperty("target");
            switch (step.GetProperty("action").GetString())
            {
                case "exports": run.Exports(); break;
                case "prepare": run.Prepare(target); break;
                case "call": run.Call(target); break;
                case "host": run.Host(target); break;
                default: throw new ArgumentException("Unknown function step.");
            }
        }

        return new { status = "ok", functions = run._trace };
    }

    private void Exports()
    {
        foreach (var function in _program.ExportedFunctions)
        {
            var line = $"{function.SignatureId} needs {function.Needs}";
            if (function.NeedsReason is { } reason)
            {
                line += $" for {reason.Cause}";
                if (reason.Symbol is { } symbol) line += " " + symbol;
                if (reason.SourceLocation is { } location) line += $" at {location.SourceName}:{location.Line}:{location.Column}";
            }

            if (function.ExtensionCalls.Count > 0) line += " calls " + string.Join(" ", function.ExtensionCalls.Select(call => call.SignatureId));
            _trace.Add(line);
        }

        if (_program.ExportedFunctions.Count == 0) _trace.Add("no exports");
    }

    private void Prepare(JsonElement target)
    {
        RuntimeValues.Fields(target, "id", "name", "labels", "stepLimit");
        var id = target.GetProperty("id").GetString()!;
        try
        {
            _functions[id] = _caller.Prepare(target.GetProperty("name").GetString()!, target.GetProperty("labels").EnumerateArray().Select(label => label.GetString()).ToArray(), Limit(target));
            _trace.Add("prepared " + _functions[id].Function.SignatureId);
        }
        catch (GesDynamicLinkException error)
        {
            foreach (var diagnostic in error.Diagnostics)
                _trace.Add($"error {diagnostic.Code} {diagnostic.Symbol}{(diagnostic.SourceLocation is { } location ? $" at {location.SourceName}:{location.Line}:{location.Column}" : "")}");
        }
        catch (ArgumentOutOfRangeException)
        {
            _trace.Add("error stepLimit");
        }
    }

    private void Call(JsonElement target)
    {
        RuntimeValues.Fields(target, "function", "args", "set", "clear", "receiver", "stepLimit", "steps");
        var function = _functions[target.GetProperty("function").GetString()!];
        var receiver = target.GetProperty("receiver").GetBoolean() ? new Receiver(_trace) : null;
        var limit = Limit(target);
        // The messages of a call follow its result, as an application sees them only with it.
        var place = _trace.Count;
        string line;
        try
        {
            GesFunctionResult result;
            if (target.GetProperty("args") is { ValueKind: JsonValueKind.Array } arguments)
            {
                var a = arguments.EnumerateArray().Select(Value).ToArray();
                result = a.Length switch
                {
                    0 => function.Call(limit, receiver),
                    1 => function.Call(a[0], limit, receiver),
                    2 => function.Call(a[0], a[1], limit, receiver),
                    3 => function.Call(a[0], a[1], a[2], limit, receiver),
                    4 => function.Call(a[0], a[1], a[2], a[3], limit, receiver),
                    5 => function.Call(a[0], a[1], a[2], a[3], a[4], limit, receiver),
                    6 => function.Call(a[0], a[1], a[2], a[3], a[4], a[5], limit, receiver),
                    _ => throw new ArgumentException("Too many arguments.")
                };
            }
            else
            {
                if (target.GetProperty("clear").GetBoolean()) function.Arguments.Clear();
                foreach (var change in target.GetProperty("set").EnumerateArray()) function.Arguments[change.GetProperty("index").GetInt32()] = Value(change.GetProperty("value"));
                result = function.CallWithArguments(limit, receiver);
            }

            line = Describe(result, target.GetProperty("steps").GetBoolean());
        }
        catch (ArgumentOutOfRangeException)
        {
            line = "error stepLimit";
        }
        catch (ArgumentException)
        {
            line = "error argumentCount";
        }

        _trace.Insert(place, line);
    }

    // A script in a host calls the function through the extension `lent.call(_)`, which lends it its context.
    private void Host(JsonElement target)
    {
        RuntimeValues.Fields(target, "function", "message", "value", "queue", "publishSink");
        var function = _functions[target.GetProperty("function").GetString()!];
        var limits = target.GetProperty("queue").GetInt32() is > 0 and var queue ? new GesRuntimeLimits { MaxQueuedMessages = queue } : _limits;
        var builder = GameEventScriptHost.CreateBuilder().WithRuntimeLimits(limits).WithRuntimeObserver(new Observer(_trace)).WithExtensionRegistry(new Lent(call =>
        {
            var result = function.Call(call.Arguments[0], context: call.Context);
            _trace.Add(Describe(result, false));
            call.SetValue(result.Value);
        }));
        if (target.GetProperty("publishSink").GetBoolean()) builder.WithPublishSink(new Sink());
        var host = builder.Build();
        host.Load(_program);
        host.Start();
        host.Receive(GameEventScriptMessage.Create(target.GetProperty("message").GetString()!, [new GesMessageArgument("value", Value(target.GetProperty("value")))]));
        host.RunToCompletion();
    }

    private static int? Limit(JsonElement target) => target.GetProperty("stepLimit") is { ValueKind: JsonValueKind.Number } limit ? limit.GetInt32() : null;

    internal static GesValue Value(JsonElement text)
        => text.GetString() is "nothing" ? GesValue.GesNothing() : text.GetString() is ['@', ..] handle ? GesValue.GesHandle(GesHandle.Parse(handle)) : GesValue.ParseLiteralStrict(text.GetString()!) is { IsNothing: false } value ? value : throw new InvalidOperationException("An argument is no data literal.");

    internal static string Describe(GesFunctionResult result, bool steps)
    {
        var line = result.Status switch
        {
            GesFunctionStatus.Completed => $"completed {Text(result.Value)}",
            GesFunctionStatus.Failed => $"failed #{result.Failure.FailureTag}{(result.Failure.FailureDetails.IsNothing ? "" : " " + result.Failure.FailureDetails)}",
            GesFunctionStatus.LimitReached => $"limitReached {result.Diagnostic!.Code} {result.Diagnostic.Symbol}",
            GesFunctionStatus.Faulted => $"faulted {result.Diagnostic!.Code}",
            GesFunctionStatus.Rejected => $"rejected #{AdapterChanges.Tag(result.Reason)}",
            _ => $"refused {result.Diagnostic!.Code}"
        };
        return steps ? line + $" after {result.Steps} steps" : line;
    }

    private static string Text(GesValue value) => value.IsNothing ? "nothing" : value.ToString();

    private static string Text(GameEventScriptMessage message) => $"{message.Name}({string.Join(", ", message.Arguments.Select(argument => (argument.Name.Length == 0 ? "_" : argument.Name) + ": " + Text(argument.Value)))})";

    private sealed class Receiver(List<string> trace) : IGesMessageReceiver
    {
        /// <summary>Records an emitted message; its answer has no effect.</summary>
        public bool Emit(GameEventScriptMessage message)
        {
            trace.Add("emit " + Text(message));
            return false;
        }

        /// <summary>Records a published message; its answer has no effect.</summary>
        public GesPublishResult Publish(GameEventScriptMessage message)
        {
            trace.Add("publish " + Text(message));
            return default;
        }
    }

    private sealed class Observer(List<string> trace) : IGesRuntimeObserver
    {
        /// <summary>Records the host's answer to an emitted message.</summary>
        public void MessageEmitted(GameEventScriptMessage message, long id, bool accepted) => trace.Add($"emitted {Text(message)} {(accepted ? "queued" : "dropped")}");

        /// <summary>Records the host's answer to a published message.</summary>
        public void MessagePublished(GameEventScriptMessage message, long id, GesPublishResult result)
            => trace.Add($"published {Text(message)} {(result.LocalAccepted ? "queued" : "dropped")}{(result.OutboundAccepted ? " outbound" : "")}");
    }

    private sealed class Sink : IGesPublishSink
    {
        /// <summary>Accepts every publication.</summary>
        public bool Publish(GameEventScriptMessage message) => true;
    }

    private sealed class Lent(Action<GesExtensionCall> call) : IGesExtensionRegistry, IGesExtensionFunction
    {
        /// <summary>Resolves the lending extension and the shared fixtures.</summary>
        public IGesExtensionFunction? Resolve(GesExtensionReference reference) => reference.SignatureId == "lent.call(_)" ? this : new RuntimeFixtures().Resolve(reference);

        /// <summary>Calls the function with the calling script's context.</summary>
        public void Invoke(GesExtensionCall extension) => call(extension);
    }
}
