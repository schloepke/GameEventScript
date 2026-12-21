// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

// Runs scripted steps over a client and a server connection and records their events and packets as trace lines.
internal static class NetworkApiObservations
{
    private static readonly string[] Steps =
    [
        "advance",
        "accept",
        "refuse",
        "close",
        "send",
        "publish",
        "subscribe",
        "unsubscribe",
        "receive",
        "transmit",
        "transportClosed",
        "budget",
        "deliver",
        "cookie",
        "cancel",
        "beginTick",
        "include",
        "endTick",
        "own",
        "fetch",
        "resolve",
        "read",
        "list",
        "change",
        "answer",
        "compensate",
        "compensationAnswer",
        "storeSubscribe",
        "storeUnsubscribe",
        "storeChanged",
        "unpublish",
        "setParty",
        "leases",
        "lease",
        "leaseView",
        "dropTransport"
    ];

    internal static void Validate(JsonElement input)
    {
        string[] fields = ["sources", "clientSources", "network", "options", "clientOptions", "token", "link", "steps", "serverEnd", "clientEnd"];
        RuntimeValues.Fields(input, [.. fields.Where(field => field is not ("serverEnd" or "clientEnd") || input.TryGetProperty(field, out _))]);
        if (input.TryGetProperty("serverEnd", out var serverEnd))
        {
            RuntimeValues.Fields(serverEnd, [.. new[] { "subscribeAll", "maxSuspended", "resume", "values" }.Where(field => field == "subscribeAll" || serverEnd.TryGetProperty(field, out _))]);
            _ = serverEnd.GetProperty("subscribeAll").GetBoolean();
            if (serverEnd.TryGetProperty("maxSuspended", out var maxSuspended)) _ = maxSuspended.GetInt64();
            if (serverEnd.TryGetProperty("resume", out var resume)) _ = resume.GetBoolean();
            if (serverEnd.TryGetProperty("values", out var values)) _ = values.GetBoolean();
        }

        if (input.TryGetProperty("clientEnd", out var clientEnd))
        {
            RuntimeValues.Fields(clientEnd, [.. new[] { "reconnect" }.Where(field => clientEnd.TryGetProperty(field, out _))]);
            if (clientEnd.TryGetProperty("reconnect", out var reconnect))
                RuntimeValues.Fields(reconnect, [.. ReconnectFields.Where(field => reconnect.TryGetProperty(field, out _))]);
        }

        _ = Options(input.GetProperty("options"));
        _ = Options(input.GetProperty("clientOptions"));
        _ = Convert.FromHexString(input.GetProperty("token").GetString()!);
        foreach (var step in input.GetProperty("steps").EnumerateArray())
            if (!Steps.Contains(step.GetProperty("action").GetString(), StringComparer.Ordinal)) throw new ArgumentException("Unknown network step.");
    }

    private static readonly string[] ReconnectFields = ["firstDelayMicroseconds", "factorPercent", "maxDelayMicroseconds", "maxAttempts", "jitterPercent", "resume"];

    // The reconnect policy of a client end: the given fields, the others at their defaults.
    private static GesNetworkReconnect Reconnect(JsonElement raw)
    {
        var defaults = new GesNetworkReconnect();
        long Value(string name, long fallback) => raw.TryGetProperty(name, out var value) ? value.GetInt64() : fallback;
        int Small(string name, int fallback)
        {
            var value = Value(name, fallback);
            return value is < int.MinValue or > int.MaxValue ? throw new ArgumentOutOfRangeException(name) : (int)value;
        }

        return new GesNetworkReconnect(
            Value("firstDelayMicroseconds", defaults.FirstDelayMicroseconds),
            Small("factorPercent", defaults.FactorPercent),
            Value("maxDelayMicroseconds", defaults.MaxDelayMicroseconds),
            Small("maxAttempts", defaults.MaxAttempts),
            Small("jitterPercent", defaults.JitterPercent),
            !raw.TryGetProperty("resume", out var resume) || resume.GetBoolean());
    }

    internal static object Run(JsonElement input)
    {
        GesNetworkConnection client;
        GesNetworkConnection server;
        GesSchemaSet serverSet;
        GesSchemaSet clientSet;
        GesBoundNetwork serverNetwork;
        GesNetworkClientEnd? clientEnd = null;
        // With clientEnd the client connection belongs to a client end, which serves the client's session steps and reports
        // its events; each later attempt of its connector opens a new server connection.
        var clock = new StepClock();
        Func<GesNetworkConnection, IGesNetworkLink>? reattach = null;
        try
        {
            serverNetwork = Bind(input.GetProperty("sources"), input.GetProperty("network").GetString()!, out serverSet);
            var clientNetwork = Bind(input.GetProperty("clientSources"), input.GetProperty("network").GetString()!, out clientSet);
            var token = Convert.FromHexString(input.GetProperty("token").GetString()!);
            var clientOptions = Options(input.GetProperty("clientOptions"));
            if (input.TryGetProperty("clientEnd", out var clientEndInput))
            {
                var policy = clientEndInput.TryGetProperty("reconnect", out var reconnectInput) ? Reconnect(reconnectInput) : null;
                clientEnd = new GesNetworkClientEnd(clientNetwork, new StepConnector(clientOptions.Transport, connection => reattach!(connection)), clientOptions, token, clock, policy);
                client = clientEnd.Connection;
            }
            else client = GesNetworkConnection.CreateClient(clientNetwork, token, 0, clientOptions);
            server = GesNetworkConnection.CreateServer(serverNetwork, 0, Options(input.GetProperty("options")));
        }
        catch (GesSchemaException exception)
        {
            return new { status = "ok", network = new { error = new { code = exception.Code } } };
        }
        catch (ArgumentException)
        {
            return new { status = "ok", network = new { error = new { code = "invalidArgument" } } };
        }

        var link = input.GetProperty("link");
        GesNetworkSimulator? simulator = link.ValueKind switch
        {
            JsonValueKind.Object => Simulator(client, server, link),
            _ when link.GetString() == "loopback" => new GesNetworkSimulator(client, server, 0, 0, 0),
            _ => null
        };
        if (simulator is null && link.ValueKind == JsonValueKind.Object) return new { status = "ok", network = new { error = new { code = "invalidArgument" } } };
        var trace = new List<string>();
        var sent = new Dictionary<GesNetworkConnection, List<byte[]>> { [client] = [], [server] = [] };
        var now = 0L;
        // With serverEnd the server connection belongs to a server end, which takes its events and serves the server's
        // topic steps; the packets still move only by the transmit and receive steps.
        var acceptor = new StepAcceptor(server);
        GesNetworkServerEnd? end;
        try
        {
            end = input.TryGetProperty("serverEnd", out var endInput)
                ? new GesNetworkServerEnd(serverNetwork, acceptor, clock, endInput.GetProperty("subscribeAll").GetBoolean(),
                    endInput.TryGetProperty("maxSuspended", out var maxSuspended) ? checked((int)maxSuspended.GetInt64()) : 256)
                : null;
        }
        catch (ArgumentException)
        {
            return new { status = "ok", network = new { error = new { code = "invalidArgument" } } };
        }

        using var disposeEnd = end;
        // The server connection of the session's API steps: the case's or a later attempt's, or after a resumption the
        // resumed one, whose transport the later attempt's connection carries (specs/Network.md#resuming).
        var serverSession = server;
        var requests = new Dictionary<string, GesChangeRequest>(StringComparer.Ordinal);
        var compensations = new Dictionary<string, GesCompensationRequest>(StringComparer.Ordinal);
        var owners = new Dictionary<string, Objects>(StringComparer.Ordinal);
        // The owner hosts without a Program that decide a side's change requests (own steps with decide: host).
        var deciders = new Dictionary<string, GameEventScriptConformanceChangeOwner>(StringComparer.Ordinal);
        var endTrace = new EndTrace(trace, end, input.TryGetProperty("serverEnd", out var resumeInput) && resumeInput.TryGetProperty("resume", out var resumes) && resumes.GetBoolean(),
            requests, compensations, deciders);
        var decodes = input.TryGetProperty("serverEnd", out var valuesInput) && valuesInput.TryGetProperty("values", out var values) && values.GetBoolean();
        var clientTrace = new ClientEndTrace(trace, requests, compensations, deciders, client);
        // The first attempt of the client end gets the case's server connection; each later one a new server connection at the
        // time of the attempt, with a new simulator over it, and the packets of the last transmit steps are gone.
        var attempts = 0;
        reattach = connection =>
        {
            if (attempts++ == 0) return new StepLink(connection);
            server = GesNetworkConnection.CreateServer(serverNetwork, clock.ElapsedMicroseconds, Options(input.GetProperty("options")));
            serverSession = server;
            sent = new Dictionary<GesNetworkConnection, List<byte[]>> { [client] = [], [server] = [] };
            if (simulator is not null)
                simulator = link.ValueKind == JsonValueKind.Object ? Simulator(client, server, link) : new GesNetworkSimulator(client, server, 0, 0, 0);
            acceptor.Add(server);
            return new StepLink(connection);
        };
        // The unchanged answers of owners that answer unchanged, traced after their step.
        var unchanged = new List<string>();
        // The leases of a leases step with their policy, whose lines follow the step's and those of the polls.
        GesLeases? leases = null;
        GameEventScriptConformanceLeases? observedLeases = null;
        var leaseViews = new GameEventScriptConformanceLeaseViews();
        foreach (var step in input.GetProperty("steps").EnumerateArray())
        {
            var action = step.GetProperty("action").GetString()!;
            var onClient = step.TryGetProperty("side", out var side) && side.GetString() == "client";
            // The transport steps act on the connection the packets travel through, the others on the session's.
            var transport = onClient ? client : server;
            var connection = onClient ? client : serverSession;
            var name = action == "cookie" ? "cookie" : onClient ? "client" : "server";
            try
            {
                if (clientEnd is not null && onClient && ClientEndStep(clientEnd, action, step, trace)) { }
                else if (end is null || onClient || !EndStep(end, action, step, trace))
                {
                    switch (action)
                    {
                        case "advance":
                            now = step.GetProperty("now").GetInt64();
                            clock.ElapsedMicroseconds = now;
                            if (simulator is not null) simulator.Advance(now);
                            else
                            {
                                client.Advance(now);
                                server.Advance(now);
                            }
                            break;
                        case "accept":
                            server.Accept();
                            break;
                        case "refuse":
                            server.Refuse(step.GetProperty("detail").GetString()!);
                            break;
                        case "close":
                            connection.Close(step.GetProperty("detail").GetString()!, step.TryGetProperty("reconnect", out var restart) && restart.GetBoolean());
                            break;
                        case "dropTransport":
                            if (simulator is not null) simulator.DropTransport();
                            else
                            {
                                client.TransportClosed();
                                server.TransportClosed();
                            }

                            foreach (var packets in sent.Values) packets.Clear();
                            break;
                        case "send":
                        case "publish":
                            Send(trace, name, action, step, (route, payload) => action == "send" ? connection.Send(route, payload) : connection.Publish(route, payload));
                            break;
                        case "cancel":
                            var cancelled = connection.Cancel(
                                step.GetProperty("route").GetInt32(),
                                step.GetProperty("id").GetInt32(),
                                step.TryGetProperty("code", out var code) ? code.GetString() : null);
                            trace.Add($"{name} cancel {(cancelled ? "true" : "false")}");
                            break;
                        case "subscribe":
                            connection.Subscribe(step.GetProperty("route").GetInt32());
                            break;
                        case "unsubscribe":
                            connection.Unsubscribe(step.GetProperty("route").GetInt32());
                            break;
                        case "beginTick":
                            connection.BeginTick();
                            break;
                        case "include":
                            connection.Include(step.GetProperty("route").GetInt32());
                            break;
                        case "endTick":
                            trace.Add($"{name} endTick {SendStatus(connection.EndTick())}");
                            break;
                        case "receive":
                            transport.Receive(Convert.FromHexString(step.GetProperty("bytes").GetString()!), now);
                            break;
                        case "transmit":
                            var buffer = new byte[transport.MaxPacketBytes + 5];
                            int length;
                            sent[transport].Clear();
                            while ((length = transport.Transmit(buffer)) > 0)
                            {
                                sent[transport].Add(buffer[..length]);
                                trace.Add($"{name} packet {Packet(buffer.AsSpan(0, length))}");
                            }

                            break;
                        case "deliver":
                            var from = sent[onClient ? server : client];
                            foreach (var index in step.GetProperty("packets").EnumerateArray())
                            {
                                var position = index.GetInt32();
                                if (position >= from.Count) throw new ArgumentException("No such packet.");
                                transport.Receive(from[position], now);
                            }

                            break;
                        case "cookie":
                            trace.Add($"cookie {Cookie(step, sent[client])}");
                            break;
                        case "transportClosed":
                            transport.TransportClosed();
                            break;
                        case "budget":
                            connection.SendBudgetBytesPerSecond = step.GetProperty("bytesPerSecond").GetInt64();
                            break;
                        case "own":
                            var owned = HandleType(connection == client ? clientSet : serverSet, step.GetProperty("type").GetString()!);
                            var objects = new Objects(owned, step.GetProperty("objects"), !step.TryGetProperty("enumerable", out var enumerable) || enumerable.GetBoolean(),
                                step.TryGetProperty("unchanged", out var answersUnchanged) && answersUnchanged.GetBoolean() ? (unchanged, name) : null,
                                step.TryGetProperty("traceParty", out var traceParty) && traceParty.GetBoolean() ? (unchanged, name) : null,
                                step.TryGetProperty("traceResolve", out var traceResolve) && traceResolve.GetBoolean() ? (unchanged, name) : null);
                            owners[name + " " + owned.Name] = objects;
                            GameEventScriptConformanceChangeOwner? decider = null;
                            if (step.TryGetProperty("decide", out var decide) && decide.GetString() == "host") deciders.Add(name, decider = new GameEventScriptConformanceChangeOwner(owned, objects));
                            connection.Own(owned, objects, step.TryGetProperty("party", out var party) ? party.GetInt32() : 0, decider?.Host);
                            break;
                        case "setParty":
                            connection.SetParty(step.TryGetProperty("values", out var partyValues) ? GesDocument.Parse(partyValues.GetString()!).Value : default);
                            trace.Add($"{name} setParty");
                            break;
                        case "leases":
                            if (leases is not null) throw new InvalidOperationException("A case has one leases step.");
                            observedLeases = GameEventScriptConformanceLeases.Create(HandleType(serverSet, step.GetProperty("type").GetString()!), clock, step, out leases);
                            if (end is not null) end.AddLeases(leases);
                            else serverSession.UseLeases(leases, leases.OpenSession());
                            trace.Add($"{name} leases");
                            break;
                        case "lease":
                            observedLeases!.Step(leases!, step.GetProperty("step"));
                            break;
                        case "leaseView":
                            trace.Add(leaseViews.Step(client, clientSet, step));
                            break;
                        case "storeSubscribe":
                            trace.Add($"{name} storeSubscribe {(connection.ChangeRoute.Subscribe(Target(connection == client ? clientSet : serverSet, step)) ? "true" : "false")}");
                            break;
                        case "storeUnsubscribe":
                            connection.ChangeRoute.Unsubscribe(Target(connection == client ? clientSet : serverSet, step));
                            trace.Add($"{name} storeUnsubscribe");
                            break;
                        case "storeChanged":
                            var changedType = HandleType(connection == client ? clientSet : serverSet, step.GetProperty("type").GetString()!);
                            if (!owners.TryGetValue(name + " " + changedType.Name, out var changedObjects)) throw new ArgumentException("The side owns no objects of the type.");
                            var created = new List<GesHandle>();
                            var changedHandles = new List<GesHandle>();
                            var removed = new List<GesHandle>();
                            if (step.TryGetProperty("set", out var setObjects))
                                foreach (var raw in setObjects.EnumerateArray()) (changedObjects.Set(changedType, raw) ? created : changedHandles).Add(Handle(changedType, raw));
                            if (step.TryGetProperty("remove", out var removeObjects))
                                foreach (var raw in removeObjects.EnumerateArray())
                                {
                                    var handle = Handle(changedType, raw);
                                    changedObjects.Remove(handle);
                                    removed.Add(handle);
                                }

                            connection.StoreListener.StoreChanged(changedType.Name, created, changedHandles, removed);
                            trace.Add($"{name} storeChanged");
                            break;
                        case "fetch":
                            var fetched = HandleType(connection == client ? clientSet : serverSet, step.GetProperty("type").GetString()!);
                            trace.Add($"{name} fetch {SendStatus(connection.Fetch(fetched, step.GetProperty("module").GetString()!, View(step)))}");
                            break;
                        case "resolve":
                            var set = connection == client ? clientSet : serverSet;
                            var handles = step.GetProperty("handles").EnumerateArray().Select(raw => Handle(set, raw)).ToArray();
                            trace.Add($"{name} resolve {SendStatus(connection.Resolve(handles, View(step)))}");
                            break;
                        case "read":
                            var cache = connection.Store(HandleType(connection == client ? clientSet : serverSet, step.GetProperty("type").GetString()!), View(step));
                            trace.Add($"{name} cache {cache.Type.Name}{ViewText(View(step))} {cache.Entries.Count}");
                            foreach (var entry in cache.Entries)
                                trace.Add($"{name} entry {Key(entry.Handle.Id)}{(entry.Handle.HasPart ? " " + Key(entry.Handle.Part) : "")} {Version(entry.Handle.Version)} {entry.Value.ToJson()}");
                            break;
                        case "list":
                            var listSet = connection == client ? clientSet : serverSet;
                            var listed = connection.Store(HandleType(listSet, step.GetProperty("type").GetString()!))
                                .Handles(step.TryGetProperty("root", out var root) ? Handle(listSet, root) : null) ?? [];
                            trace.Add($"{name} list {listed.Count}");
                            foreach (var handle in listed) trace.Add($"{name} listed {Key(handle.Id)}{(handle.HasPart ? " " + Key(handle.Part) : "")}");
                            break;
                        case "change":
                            var changeSet = connection == client ? clientSet : serverSet;
                            var operations = step.GetProperty("operations").EnumerateArray().Select(raw => Operation(changeSet, raw)).ToArray();
                            var changeKey = step.TryGetProperty("key", out var keyText)
                                ? GesValue.ParseLiteralStrict(keyText.GetString()!) ?? throw new ArgumentException("The change key is no data literal.")
                                : default;
                            connection.ChangeRoute.Send(step.GetProperty("transaction").GetInt64(), changeKey, operations, step.TryGetProperty("overwrite", out var overwrite) && overwrite.GetBoolean());
                            trace.Add($"{name} change sent");
                            break;
                        case "answer":
                            if (!requests.TryGetValue(name, out var kept)) throw new ArgumentException("No change request arrived.");
                            var answer = step.GetProperty("reason").GetString()!;
                            var reason = answer == "applied" ? GesTransactionReason.None : Enum.Parse<GesTransactionReason>(answer, true);
                            var detail = step.TryGetProperty("detail", out var detailText) ? detailText.GetString() : null;
                            var conflicts = step.TryGetProperty("conflicts", out var parked) ? parked.GetInt32() : 0;
                            trace.Add($"{name} answer {SendStatus(connection.AnswerChange(kept, reason, detail, conflicts, GameEventScriptConformanceChangeOwner.StepIssues(step)))}");
                            break;
                        case "compensate":
                            connection.ChangeRoute.Compensate(step.GetProperty("transaction").GetInt64(), step.GetProperty("type").GetString()!);
                            trace.Add($"{name} compensation sent");
                            break;
                        case "compensationAnswer":
                            if (!compensations.TryGetValue(name, out var compensation)) throw new ArgumentException("No compensation arrived.");
                            var compensationText = step.GetProperty("reason").GetString()!;
                            connection.CompensationAnswers.CompensationAnswered(compensation,
                                compensationText == "compensated" ? GesTransactionReason.None : Enum.Parse<GesTransactionReason>(compensationText, true));
                            trace.Add($"{name} compensation answered");
                            break;
                    }
                }
            }
            catch (InvalidOperationException)
            {
                trace.Add($"{name} error invalidOperation");
            }
            catch (ArgumentException)
            {
                trace.Add($"{name} error invalidArgument");
            }

            trace.AddRange(unchanged);
            unchanged.Clear();
            if (observedLeases is not null) trace.AddRange(observedLeases.TakeLines());
            if (clientEnd is not null) clientEnd.Poll(ref clientTrace);
            else Drain(client, "client", trace, requests, compensations, deciders);
            trace.AddRange(leaseViews.TakeChanges());
            if (end is null) Drain(server, "server", trace, requests, compensations, deciders);
            else
            {
                if (decodes) end.PollValues(ref endTrace);
                else end.Poll(ref endTrace);
                if (endTrace.Resumed is { } resumed) serverSession = resumed;
                endTrace.Resumed = null;
                if (observedLeases is not null) trace.AddRange(observedLeases.TakeLines());
            }
        }

        clientEnd?.Dispose();
        return new { status = "ok", network = new { trace, client = Describe(client), server = Describe(serverSession) } };
    }

    // Serves a client step of a case with clientEnd through the end; false for the steps the connection serves.
    private static bool ClientEndStep(GesNetworkClientEnd end, string action, JsonElement step, List<string> trace)
    {
        switch (action)
        {
            case "send":
            case "publish":
                Send(trace, "client", action, step, (route, payload) => action == "send" ? end.Send(route, payload) : end.Publish(route, payload));
                return true;
            case "beginTick":
                end.BeginTick();
                return true;
            case "include":
                end.Include(step.GetProperty("route").GetInt32());
                return true;
            case "endTick":
                trace.Add($"client endTick {SendStatus(end.EndTick())}");
                return true;
            case "close":
                end.Close(step.GetProperty("detail").GetString()!);
                return true;
            default:
                return false;
        }
    }

    // Opens the client end's transport: the step links of the case.
    private sealed class StepConnector(GesNetworkTransport transport, Func<GesNetworkConnection, IGesNetworkLink> connect) : IGesNetworkConnector
    {
        public GesNetworkTransport Transport => transport;

        public IGesNetworkLink Connect(GesNetworkConnection connection) => connect(connection);
    }

    // Traces the events of a client end as the client connection's events, the reconnect events as their own lines;
    // received adds no line.
    private sealed class ClientEndTrace(
        List<string> trace,
        Dictionary<string, GesChangeRequest> requests,
        Dictionary<string, GesCompensationRequest> compensations,
        Dictionary<string, GameEventScriptConformanceChangeOwner> deciders,
        GesNetworkConnection connection) : IGesNetworkEndHandler
    {
        public void Handle(GesNetworkEndEvent next)
        {
            const string name = "client";
            switch (next.Kind)
            {
                case GesNetworkEndEventKind.Connected:
                    trace.Add($"{name} connected");
                    break;
                case GesNetworkEndEventKind.Reconnecting:
                    trace.Add($"{name} reconnecting {next.Attempt} {next.DelayMicroseconds} {next.Code} {(next.ByPeer ? "peer" : "local")} \"{next.Detail}\"");
                    break;
                case GesNetworkEndEventKind.Reconnected:
                    trace.Add($"{name} reconnected {(next.Resumed ? "resumed" : "new")} {Camel(next.Security.ToString())}");
                    break;
                case GesNetworkEndEventKind.Disconnected:
                    trace.Add($"{name} closed {next.Code} {(next.ByPeer ? "peer" : "local")} \"{next.Detail}\"{(next.Cause.Length > 0 ? " cause" : "")}");
                    break;
                default:
                    EndEventTrace(trace, name, next, requests, compensations, deciders, connection);
                    break;
            }
        }
    }

    // Traces the session events an end reports as the connection's events.
    private static void EndEventTrace(
        List<string> trace,
        string name,
        GesNetworkEndEvent next,
        Dictionary<string, GesChangeRequest> requests,
        Dictionary<string, GesCompensationRequest> compensations,
        Dictionary<string, GameEventScriptConformanceChangeOwner> deciders,
        GesNetworkConnection connection)
    {
        switch (next.Kind)
        {
            case GesNetworkEndEventKind.Message:
                trace.Add($"{name} message {next.Route} {Bytes(next.Payload)}");
                break;
            case GesNetworkEndEventKind.TransferProgress:
                trace.Add($"{name} progress {next.Route} {next.TransferId} {next.Bytes}/{next.Total}");
                break;
            case GesNetworkEndEventKind.TransferCancelled:
                trace.Add($"{name} cancelled {next.Route} {next.TransferId} {next.Code} {(next.ByPeer ? "peer" : "local")}");
                break;
            case GesNetworkEndEventKind.Tick:
                trace.Add($"{name} tick {next.TickNumber}");
                break;
            case GesNetworkEndEventKind.StoreUpdated:
                trace.Add($"{name} store {next.Route}");
                foreach (var change in next.Changes)
                    trace.Add($"{name} storeChange {Camel(change.Kind.ToString())} {Key(change.Handle.Id)}{(change.Handle.HasPart ? " " + Key(change.Handle.Part) : "")}");
                CacheTrace(trace, name, "cacheAdded", next.Added);
                CacheTrace(trace, name, "cacheChanged", next.Changed);
                CacheTrace(trace, name, "cacheRemoved", next.Removed, true);
                CacheTrace(trace, name, "cacheEvicted", next.Evicted, false);
                break;
            case GesNetworkEndEventKind.SubscriptionRefused:
                trace.Add($"{name} subscriptionRefused {next.Route} {TargetText(next.Subscription!)} {Camel(next.Refusal.ToString())}");
                break;
            case GesNetworkEndEventKind.ChangeRequested:
                var request = next.ChangeRequest!;
                requests[name] = request;
                trace.Add($"{name} changeRequested {next.Route} {request.Author} {request.Transaction} {request.Operations.Count}{(request.Overwrite ? " overwrite" : "")}{KeyText(request.Key)}");
                foreach (var operation in request.Operations)
                {
                    var entry = operation.Entry is { } handle ? Key(handle.Id) + (handle.HasPart ? " " + Key(handle.Part) : "") : "-";
                    var baseText = operation.Base is { } @base ? " " + GameEventScriptConformanceChangeRequests.BaseText(@base) : "";
                    trace.Add($"{name} operation {Camel(operation.Verb.ToString())} {operation.TypeName}{ViewText(operation.Projection)} {entry} {operation.Path ?? "-"} {operation.Operand.ToJson()}{baseText}");
                }

                if (deciders.TryGetValue(name, out var decider)) trace.AddRange(decider.Decide(name, request, connection.ChangeAnswers));
                break;
            case GesNetworkEndEventKind.ChangeAnswered:
                var detailText = next.Detail.Length == 0 ? "-" : next.Detail;
                trace.Add($"{name} changeAnswered {next.Route} {next.Transaction} {(next.Reason == GesTransactionReason.None ? "applied" : Camel(next.Reason.ToString()))} {detailText}{(next.Conflicts > 0 ? " " + next.Conflicts : "")}{GameEventScriptConformanceChangeOwner.IssuesText(next.Issues)}");
                break;
            case GesNetworkEndEventKind.CompensationRequested:
                var compensation = next.CompensationRequest!;
                compensations[name] = compensation;
                trace.Add($"{name} compensationRequested {next.Route} {compensation.Author} {compensation.Transaction} {compensation.TypeName}");
                break;
            case GesNetworkEndEventKind.CompensationAnswered:
                trace.Add($"{name} compensationAnswered {next.Route} {next.Transaction} {(next.Reason == GesTransactionReason.None ? "compensated" : Camel(next.Reason.ToString()))}");
                break;
        }
    }

    // Serves a server step of a case with serverEnd through the end; false for the steps the connection serves.
    private static bool EndStep(GesNetworkServerEnd end, string action, JsonElement step, List<string> trace)
    {
        switch (action)
        {
            case "send":
            case "publish":
                Send(trace, "server", action, step, (route, payload) => action == "send" ? end.Send(route, payload) : end.Publish(route, payload));
                return true;
            case "subscribe":
                end.Subscribe(0, step.GetProperty("route").GetInt32());
                return true;
            case "unsubscribe":
                end.Unsubscribe(0, step.GetProperty("route").GetInt32());
                return true;
            case "unpublish":
                end.Unpublish(step.GetProperty("route").GetInt32());
                return true;
            case "beginTick":
                end.BeginTick();
                return true;
            case "include":
                end.Include(step.GetProperty("route").GetInt32());
                return true;
            case "endTick":
                trace.Add($"server endTick {SendStatus(end.EndTick())}");
                return true;
            case "close":
                end.Close(step.GetProperty("detail").GetString()!, step.TryGetProperty("reconnect", out var reconnect) && reconnect.GetBoolean());
                return true;
            default:
                return false;
        }
    }

    // The clock of a server end: the time of the last advance step.
    private sealed class StepClock : IGesClock
    {
        public long ElapsedMicroseconds { get; set; }
    }

    // Hands the case's server connections to a server end once each; their links move no packets, which the steps move.
    private sealed class StepAcceptor(GesNetworkConnection server) : IGesNetworkAcceptor
    {
        private readonly Queue<GesNetworkConnection> _waiting = new([server]);

        internal void Add(GesNetworkConnection connection) => _waiting.Enqueue(connection);

        public IGesNetworkLink? Accept(long now) => _waiting.TryDequeue(out var connection) ? new StepLink(connection) : null;

        public void Dispose()
        {
        }
    }

    private sealed class StepLink(GesNetworkConnection connection) : IGesNetworkLink
    {
        public GesNetworkConnection Connection { get; } = connection;

        public void Receive(long now)
        {
        }

        public void Transmit()
        {
        }

        public void Dispose()
        {
        }
    }

    // Traces the events of a server end as the server connection's events; received adds no line. A connecting client whose
    // hello presented a resume key names the previous client, which the end resumes when the case asks for it.
    private sealed class EndTrace(
        List<string> trace,
        GesNetworkServerEnd? end,
        bool resume,
        Dictionary<string, GesChangeRequest> requests,
        Dictionary<string, GesCompensationRequest> compensations,
        Dictionary<string, GameEventScriptConformanceChangeOwner> deciders) : IGesNetworkEndHandler, IGesNetworkValueHandler
    {
        // The connection a resumption continued during the last poll.
        internal GesNetworkConnection? Resumed;

        // A case with values traces the decoded value of a message in place of its bytes.
        public void Handle(GesNetworkEndEvent next, GesValue value)
        {
            if (next.Kind == GesNetworkEndEventKind.Message) trace.Add($"server message {next.Route} {value.ToJson()}");
            else Handle(next);
        }

        public void Handle(GesNetworkEndEvent next)
        {
            switch (next.Kind)
            {
                case GesNetworkEndEventKind.Connecting:
                    trace.Add($"server connecting {Bytes(next.Payload)}{(next.Previous >= 0 ? " previous " + next.Previous : "")}");
                    if (resume && next.Previous >= 0 && end is not null)
                    {
                        end.Resume(next.Client, next.Previous);
                        Resumed = end.Connection(next.Previous);
                    }

                    break;
                case GesNetworkEndEventKind.ClientSuspended:
                    trace.Add($"server suspended {next.Code} {(next.ByPeer ? "peer" : "local")} \"{next.Detail}\"");
                    break;
                case GesNetworkEndEventKind.ClientResumed:
                    trace.Add($"server resumed {Camel(next.Security.ToString())}");
                    break;
                case GesNetworkEndEventKind.ClientConnected:
                    trace.Add("server connected");
                    break;
                case GesNetworkEndEventKind.ClientDisconnected:
                    trace.Add($"server closed {next.Code} {(next.ByPeer ? "peer" : "local")} \"{next.Detail}\"{(next.Cause.Length > 0 ? " cause" : "")}");
                    break;
                case GesNetworkEndEventKind.Received:
                    break;
                default:
                    EndEventTrace(trace, "server", next, requests, compensations, deciders, end!.Connection(next.Client));
                    break;
            }
        }
    }

    private static GesNetworkSimulator? Simulator(GesNetworkConnection client, GesNetworkConnection server, JsonElement link)
    {
        try
        {
            return new GesNetworkSimulator(
                client,
                server,
                link.GetProperty("seed").GetInt64(),
                link.GetProperty("latencyMicroseconds").GetInt64(),
                link.GetProperty("jitterMicroseconds").GetInt64(),
                link.TryGetProperty("lossPerMille", out var loss) ? loss.GetInt32() : 0,
                link.TryGetProperty("duplicatePerMille", out var duplicate) ? duplicate.GetInt32() : 0,
                link.TryGetProperty("reorder", out var reorder) && reorder.GetBoolean());
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Checks a datagram at a fresh gate and names the result, with the retry's bytes.
    private static string Cookie(JsonElement step, List<byte[]> sent)
    {
        var packet = step.TryGetProperty("bytes", out var bytes)
            ? Convert.FromHexString(bytes.GetString()!)
            : step.GetProperty("packet").GetInt32() < sent.Count ? sent[step.GetProperty("packet").GetInt32()] : throw new ArgumentException("No such packet.");
        using var cookies = new GesNetworkCookies(Convert.FromHexString(step.GetProperty("key").GetString()!), step.GetProperty("windowMicroseconds").GetInt64());
        var retry = new byte[GesNetworkCookies.RetryBytes];
        return cookies.Check(packet, Convert.FromHexString(step.GetProperty("address").GetString()!), step.GetProperty("now").GetInt64(), retry) switch
        {
            GesNetworkCookieResult.Accept => "accept",
            GesNetworkCookieResult.Retry => "retry " + Convert.ToHexString(retry).ToLowerInvariant(),
            _ => "drop"
        };
    }

    // A packet up to 512 bytes as hexadecimal, a longer one as its length and FNV-1a 64 hash.
    private static string Packet(ReadOnlySpan<byte> bytes) => bytes.Length <= 512 ? Convert.ToHexString(bytes).ToLowerInvariant() : Bytes(bytes);

    private static GesBoundNetwork Bind(JsonElement sources, string network, out GesSchemaSet set)
    {
        var parsed = sources.EnumerateArray().Select((text, index) => new GesSchemaSource($"schema{index}.gess", text.GetString()!)).ToArray();
        set = GesSchemaSet.Parse(parsed);
        return set.Network(network).Bind();
    }

    private static GesHandleType HandleType(GesSchemaSet set, string name)
        => set.HandleTypes.FirstOrDefault(type => type.Name == name) ?? throw new ArgumentException("No such handle type.");

    private static GesHandle Handle(GesSchemaSet set, JsonElement raw) => Handle(HandleType(set, raw.GetProperty("type").GetString()!), raw);

    // A handle of {"id", "part"}: the id belongs to the root of an attached or keyed type. One given as a value is made by
    // the type.
    private static GesHandle Handle(GesHandleType type, JsonElement raw)
    {
        var id = Id(type.Root ?? type, raw.GetProperty("id"));
        var part = raw.TryGetProperty("part", out var rawPart) ? KeyValue(rawPart) : default;
        if (type.Root is not { } root) return GesHandle.Create(type.Name, id);
        var rootHandle = GesHandle.Create(root.Name, id);
        return type.IsKeyed ? GesHandle.CreateKeyed(type.Name, rootHandle, part) : GesHandle.CreateAttached(type.Name, rootHandle, part);
    }

    private static GesValue Id(GesHandleType type, JsonElement raw) => raw.ValueKind == JsonValueKind.Object ? type.CreateHandle(ValueApiObservations.Construct(raw)).Id : KeyValue(raw);

    private static GesValue KeyValue(JsonElement raw) => raw.ValueKind == JsonValueKind.Number ? GesValue.GesInteger(raw.GetInt64()) : GesValue.GesText(raw.GetString()!);

    // An idempotency key in a trace line: ` key` and its integer or text, or nothing without one.
    private static string KeyText(GesValue key) => key.ValueKind == GesBytecodeTypeKind.Nothing ? "" : " key " + Key(key);

    private static string Key(GesValue key) => key.ValueKind == GesBytecodeTypeKind.Integer ? key.AsInteger().ToString(System.Globalization.CultureInfo.InvariantCulture) : key.AsText();

    private static string Version(GesValue version) => version.IsNothing
        ? "-"
        : version.ValueKind == GesBytecodeTypeKind.Integer
            ? version.AsInteger().ToString(System.Globalization.CultureInfo.InvariantCulture)
            : Convert.ToHexString(version.AsBytes()).ToLowerInvariant();

    // The view a step names, empty for none, and its text behind a type's name in a trace line.
    private static string View(JsonElement step) => step.TryGetProperty("projection", out var projection) ? projection.GetString()! : "";

    private static string ViewText(string view) => view.Length == 0 ? "" : "(:" + view + ")";

    // The target of a store subscription step: {"type"} for the store, with "root" for a root's parts or "handle" for one entry,
    // and with the "projection" it reads through.
    private static GesSubscriptionTarget Target(GesSchemaSet set, JsonElement step)
    {
        var type = HandleType(set, step.GetProperty("type").GetString()!);
        if (step.TryGetProperty("handle", out var handle)) return GesSubscriptionTarget.ForHandle(Handle(type, handle), false, View(step));
        if (step.TryGetProperty("root", out var root) && type.Root is { } rootType)
        {
            var rootHandle = GesHandle.Create(rootType.Name, Id(rootType, root));
            return GesSubscriptionTarget.ForHandle(type.IsKeyed ? GesHandle.CreateKeyed(type.Name, rootHandle) : GesHandle.CreateAttached(type.Name, rootHandle), true, View(step));
        }

        return GesSubscriptionTarget.ForStore(type.Name, View(step));
    }

    // The objects of an owner: states parsed from GES literals, an optional revision, and objects the receiver may not read.
    // An owner that is not enumerable cannot list them. One with a log answers unchanged while the held version is the
    // object's revision and logs "side unchanged id".
    private sealed class Objects : IGesHandleResolver
    {
        private readonly List<GesHandle> _handles = [];
        private readonly Dictionary<GesHandle, (GesValue State, long? Revision, bool Visible, string? VisibleIf)> _objects = [];
        private readonly bool _enumerable;
        private readonly (List<string> Lines, string Side)? _log;

        // Traces the party values each resolve call passes: "side partyValues id json".
        private readonly (List<string> Lines, string Side)? _partyLog;

        // Traces each resolve call with the projection it asks for: "side resolves id full|projection[ held]".
        private readonly (List<string> Lines, string Side)? _callLog;

        internal Objects(
            GesHandleType type, JsonElement objects, bool enumerable, (List<string> Lines, string Side)? log = null, (List<string> Lines, string Side)? partyLog = null,
            (List<string> Lines, string Side)? callLog = null)
        {
            _callLog = callLog;
            _enumerable = enumerable;
            _log = log;
            _partyLog = partyLog;
            foreach (var raw in objects.EnumerateArray()) Set(type, raw);
        }

        // Sets an object; true when it is new.
        internal bool Set(GesHandleType type, JsonElement raw)
        {
            var handle = Handle(type, raw);
            var created = !_objects.ContainsKey(handle);
            if (created) _handles.Add(handle);
            _objects[handle] = (
                GesValue.ParseLiteral(raw.GetProperty("state").GetString()!),
                raw.TryGetProperty("revision", out var revision) ? revision.GetInt64() : null,
                !raw.TryGetProperty("visible", out var visible) || visible.GetBoolean(),
                raw.TryGetProperty("visibleIf", out var visibleIf) ? visibleIf.GetString() : null);
            return created;
        }

        internal void Remove(GesHandle handle)
        {
            if (_objects.Remove(handle)) _handles.Remove(handle);
        }

        // Whether the call's party values hold the Boolean party value of the name as true.
        private static bool Allows(GesHandleResolveCall call, string name) => call.PartyValues.AsMap()?.Get(name) is { } value && value.Equals(GesValue.GesBoolean(true));

        public void Resolve(GesHandleResolveCall call)
        {
            if (_partyLog is { } partyLog) partyLog.Lines.Add($"{partyLog.Side} partyValues {Key(call.Handle.Id)} {call.PartyValues.ToJson()}");
            if (_callLog is { } callLog) callLog.Lines.Add($"{callLog.Side} resolves {Key(call.Handle.Id)} {call.Projection?.Name ?? "full"}{(call.HeldVersion.IsNothing ? "" : " held")}");
            if (!_objects.TryGetValue(call.Handle, out var entry)) call.SetMissing();
            else if (!entry.Visible || entry.VisibleIf is { } party && !Allows(call, party)) call.SetNotVisible();
            else if (_log is { } log && entry.Revision is { } held && call.HeldVersion.ValueKind == GesBytecodeTypeKind.Integer && call.HeldVersion.AsInteger() == held)
            {
                log.Lines.Add($"{log.Side} unchanged {Key(call.Handle.Id)}");
                call.SetUnchanged();
            }
            else if (entry.Revision is { } revision) call.SetState(entry.State, GesValue.GesInteger(revision));
            else call.SetState(entry.State);
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => _enumerable ? _handles : null;
    }

    private static GesNetworkOptions Options(JsonElement raw)
    {
        var options = new GesNetworkOptions();
        foreach (var property in raw.EnumerateObject())
        {
            switch (property.Name)
            {
                case "transport":
                    options.Transport = property.Value.GetString() switch
                    {
                        "stream" => GesNetworkTransport.Stream,
                        "datagram" => GesNetworkTransport.Datagram,
                        _ => GesNetworkTransport.Message
                    };
                    break;
                case "maxPacketBytes": options.MaxPacketBytes = checked((int)property.Value.GetInt64()); break;
                case "maxBaselineBytes": options.MaxBaselineBytes = property.Value.GetInt64(); break;
                case "maxPendingReceiveBytes": options.MaxPendingReceiveBytes = property.Value.GetInt64(); break;
                case "maxFramesPerSecond": options.MaxFramesPerSecond = checked((int)property.Value.GetInt64()); break;
                case "maxSendQueueBytes": options.MaxSendQueueBytes = property.Value.GetInt64(); break;
                case "timeoutMicroseconds": options.TimeoutMicroseconds = property.Value.GetInt64(); break;
                case "keepaliveMicroseconds": options.KeepaliveMicroseconds = property.Value.GetInt64(); break;
                case "ackDelayMicroseconds": options.AckDelayMicroseconds = property.Value.GetInt64(); break;
                case "sendBudgetBytesPerSecond": options.SendBudgetBytesPerSecond = property.Value.GetInt64(); break;
                case "maxTransferBytes": options.MaxTransferBytes = property.Value.GetInt64(); break;
                case "deflateTransfers": options.DeflateTransfers = property.Value.GetBoolean(); break;
                case "maxStoreBytes": options.MaxStoreBytes = property.Value.GetInt64(); break;
                case "maxSubscriptions": options.MaxSubscriptions = checked((int)property.Value.GetInt64()); break;
                case "maxSubscribedBytes": options.MaxSubscribedBytes = property.Value.GetInt64(); break;
                case "resumeWindowMicroseconds": options.ResumeWindowMicroseconds = property.Value.GetInt64(); break;
                case "clientSecurity":
                    options.ClientSecurity = property.Value.GetString() switch
                    {
                        "none" => GesNetworkClientSecurity.None,
                        "development" => GesNetworkClientSecurity.Development,
                        _ => GesNetworkClientSecurity.Pinned(Convert.FromHexString(raw.GetProperty("serverPublicKey").GetString()!))
                    };
                    break;
                case "serverSecurity":
                    options.ServerSecurity = property.Value.GetString() == "key"
                        ? GesNetworkServerSecurity.Key(GesNetworkKey.FromPrivateKey(Convert.FromHexString(raw.GetProperty("key").GetString()!)))
                        : GesNetworkServerSecurity.None;
                    break;
                case "key":
                case "serverPublicKey":
                    break;
                case "testKeySeed": options.InsecureTestKeySeed = property.Value.GetUInt64(); break;
                default: throw new ArgumentException("Unknown network option.");
            }
        }

        return options;
    }

    // Sends or publishes once, or count times with each run of equal results traced once as "status xN".
    private static void Send(List<string> trace, string name, string action, JsonElement step, Func<int, byte[], GesNetworkSendStatus> send)
    {
        var route = step.GetProperty("route").GetInt32();
        var payload = Payload(step.GetProperty("payload"));
        if (!step.TryGetProperty("count", out var count))
        {
            trace.Add($"{name} {action} {SendStatus(Call())}");
            return;
        }

        var last = GesNetworkSendStatus.Queued;
        var run = 0;
        for (var index = 0; index < count.GetInt32(); index++)
        {
            var status = Call();
            if (run > 0 && status != last)
            {
                trace.Add($"{name} {action} {SendStatus(last)} x{run}");
                run = 0;
            }

            last = status;
            run++;
        }

        trace.Add($"{name} {action} {SendStatus(last)} x{run}");

        GesNetworkSendStatus Call() => send(route, payload);
    }

    private static byte[] Payload(JsonElement raw)
    {
        if (raw.TryGetProperty("hex", out var hex)) return Convert.FromHexString(hex.GetString()!);
        var bytes = new byte[raw.GetProperty("length").GetInt32()];
        var seed = raw.GetProperty("seed").GetInt32();
        for (var index = 0; index < bytes.Length; index++) bytes[index] = (byte)((index + seed) % 251);
        return bytes;
    }

    private static string SendStatus(GesNetworkSendStatus status) => status switch
    {
        GesNetworkSendStatus.Queued => "queued",
        GesNetworkSendStatus.NotConnected => "notConnected",
        GesNetworkSendStatus.QueueFull => "queueFull",
        GesNetworkSendStatus.MessageTooLarge => "messageTooLarge",
        GesNetworkSendStatus.NotSubscribed => "notSubscribed",
        _ => "invalidRoute"
    };

    // An operation of {"verb", "type", "entry", "path", "operand", "base", "projection"}: the operand is a GES literal.
    private static GesChangeOperation Operation(GesSchemaSet set, JsonElement raw)
    {
        var verb = Enum.Parse<GesChangeVerb>(raw.GetProperty("verb").GetString()!, true);
        var entry = raw.TryGetProperty("entry", out var rawEntry) ? Handle(set, rawEntry) : (GesHandle?)null;
        return new GesChangeOperation(
            verb,
            raw.GetProperty("type").GetString()!,
            entry,
            raw.TryGetProperty("path", out var path) ? path.GetString() : null,
            raw.TryGetProperty("operand", out var operand) ? GesValue.ParseLiteral(operand.GetString()!) : GesValue.GesNothing(),
            raw.TryGetProperty("base", out var @base) ? GameEventScriptConformanceChangeRequests.ParseBase(@base.GetString()!) : null,
            View(raw));
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    // Traces one cache-view list of a store updated event, one line per identity.
    private static void CacheTrace(List<string> trace, string name, string label, IReadOnlyList<GesHandle> handles)
    {
        foreach (var handle in handles) trace.Add($"{name} {label} {Key(handle.Id)}{(handle.HasPart ? " " + Key(handle.Part) : "")}");
    }

    // Traces the removed entries of a store updated event with their reasons, or the evicted ones without.
    private static void CacheTrace(List<string> trace, string name, string label, IReadOnlyList<GesStoreRemoval> removals, bool reasons)
    {
        foreach (var removal in removals)
        {
            var handle = removal.Handle;
            trace.Add($"{name} {label} {Key(handle.Id)}{(handle.HasPart ? " " + Key(handle.Part) : "")}{(reasons ? " " + Camel(removal.Reason.ToString()) : "")}");
        }
    }

    private static void Drain(GesNetworkConnection connection, string name, List<string> trace, Dictionary<string, GesChangeRequest> requests,
        Dictionary<string, GesCompensationRequest> compensations, Dictionary<string, GameEventScriptConformanceChangeOwner> deciders)
    {
        while (true)
        {
            var next = connection.NextEvent();
            switch (next.Kind)
            {
                case GesNetworkEventKind.None:
                    return;
                case GesNetworkEventKind.Connecting:
                    trace.Add($"{name} connecting {Bytes(next.Payload)}");
                    break;
                case GesNetworkEventKind.Connected:
                    trace.Add($"{name} connected");
                    break;
                case GesNetworkEventKind.Message:
                    trace.Add($"{name} message {next.Route} {Bytes(next.Payload)}");
                    break;
                case GesNetworkEventKind.Closed:
                    trace.Add($"{name} closed {next.Code} {(next.ByPeer ? "peer" : "local")} \"{next.Detail}\"{(next.Cause.Length > 0 ? " cause" : "")}");
                    break;
                case GesNetworkEventKind.TransferProgress:
                    trace.Add($"{name} progress {next.Route} {next.TransferId} {next.Bytes}/{next.Total}");
                    break;
                case GesNetworkEventKind.TransferCancelled:
                    trace.Add($"{name} cancelled {next.Route} {next.TransferId} {next.Code} {(next.ByPeer ? "peer" : "local")}");
                    break;
                case GesNetworkEventKind.Tick:
                    trace.Add($"{name} tick {next.TickNumber}");
                    break;
                case GesNetworkEventKind.StoreUpdated:
                    trace.Add($"{name} store {next.Route}");
                    foreach (var change in next.Changes)
                        trace.Add($"{name} storeChange {Camel(change.Kind.ToString())} {Key(change.Handle.Id)}{(change.Handle.HasPart ? " " + Key(change.Handle.Part) : "")}");
                    CacheTrace(trace, name, "cacheAdded", next.Added);
                    CacheTrace(trace, name, "cacheChanged", next.Changed);
                    CacheTrace(trace, name, "cacheRemoved", next.Removed, true);
                    CacheTrace(trace, name, "cacheEvicted", next.Evicted, false);
                    break;
                case GesNetworkEventKind.SubscriptionRefused:
                    trace.Add($"{name} subscriptionRefused {next.Route} {TargetText(next.Subscription!)} {Camel(next.Refusal.ToString())}");
                    break;
                case GesNetworkEventKind.ChangeRequested:
                    var request = next.ChangeRequest!;
                    requests[name] = request;
                    trace.Add($"{name} changeRequested {next.Route} {request.Author} {request.Transaction} {request.Operations.Count}{(request.Overwrite ? " overwrite" : "")}{KeyText(request.Key)}");
                    foreach (var operation in request.Operations)
                    {
                        var entry = operation.Entry is { } handle ? Key(handle.Id) + (handle.HasPart ? " " + Key(handle.Part) : "") : "-";
                        var baseText = operation.Base is { } @base ? " " + GameEventScriptConformanceChangeRequests.BaseText(@base) : "";
                        trace.Add($"{name} operation {Camel(operation.Verb.ToString())} {operation.TypeName}{ViewText(operation.Projection)} {entry} {operation.Path ?? "-"} {operation.Operand.ToJson()}{baseText}");
                    }

                    if (deciders.TryGetValue(name, out var decider)) trace.AddRange(decider.Decide(name, request, connection.ChangeAnswers));
                    break;
                case GesNetworkEventKind.ChangeAnswered:
                    var detailText = next.Detail.Length == 0 ? "-" : next.Detail;
                    trace.Add($"{name} changeAnswered {next.Route} {next.Transaction} {(next.Reason == GesTransactionReason.None ? "applied" : Camel(next.Reason.ToString()))} {detailText}{(next.Conflicts > 0 ? " " + next.Conflicts : "")}{GameEventScriptConformanceChangeOwner.IssuesText(next.Issues)}");
                    break;
                case GesNetworkEventKind.CompensationRequested:
                    var compensation = next.CompensationRequest!;
                    compensations[name] = compensation;
                    trace.Add($"{name} compensationRequested {next.Route} {compensation.Author} {compensation.Transaction} {compensation.TypeName}");
                    break;
                case GesNetworkEventKind.CompensationAnswered:
                    trace.Add($"{name} compensationAnswered {next.Route} {next.Transaction} {(next.Reason == GesTransactionReason.None ? "compensated" : Camel(next.Reason.ToString()))}");
                    break;
            }
        }
    }

    // A subscription target in a trace line: `store <type>`, `root <type> <id>` or `entry <type> <id>[ <part>]`, the type
    // followed by `(:<view>)` when the target names one.
    private static string TargetText(GesSubscriptionTarget target) => target.Kind switch
    {
        GesSubscriptionKind.Store => "store " + target.TypeName + ViewText(target.Projection),
        GesSubscriptionKind.Root => $"root {target.TypeName}{ViewText(target.Projection)} {Key(target.Handle!.Id)}",
        _ => $"entry {target.TypeName}{ViewText(target.Projection)} {Key(target.Handle!.Id)}{(target.Handle!.HasPart ? " " + Key(target.Handle.Part) : "")}"
    };

    // Up to 32 bytes as hexadecimal, longer payloads as their length and FNV-1a 64 hash.
    private static string Bytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length <= 32) return bytes.Length == 0 ? "-" : Convert.ToHexString(bytes).ToLowerInvariant();
        var hash = 0xcbf29ce484222325UL;
        foreach (var value in bytes) hash = (hash ^ value) * 0x100000001b3UL;
        return $"{bytes.Length}:{hash:x16}";
    }

    private static object Describe(GesNetworkConnection connection) => new
    {
        state = connection.State switch
        {
            GesNetworkState.Hello => "hello",
            GesNetworkState.AwaitHello => "awaitHello",
            GesNetworkState.AwaitAccept => "awaitAccept",
            GesNetworkState.Connected => "connected",
            GesNetworkState.Suspended => "suspended",
            _ => "closed"
        },
        security = connection.Security switch
        {
            GesNetworkSecurity.Verified => "verified",
            GesNetworkSecurity.Encrypted => "encrypted",
            _ => "none"
        },
        roundTripMicroseconds = connection.RoundTripMicroseconds,
        queuedSendBytes = connection.QueuedSendBytes,
        pendingReceiveBytes = connection.PendingReceiveBytes
    };
}
