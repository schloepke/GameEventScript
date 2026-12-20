// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

// Records the server side of the networkApi cases for a client-only port (the TypeScript client). Each case runs twice:
// once as the C# adapter runs it, with GesNetworkSimulator, and once with a copy of that simulator over endpoints whose
// server records every call it answers. Both runs must trace the same; the recording, the client's generation layout
// and the unchanged case input are written below artifacts. A port replays the server from the recording and runs its
// own client against it: the recording holds what the C# server did, never what the client is expected to do.
internal static class NetworkExport
{
    internal static int Run(string requestsPath, string outputPath)
    {
        using var requests = JsonDocument.Parse(File.ReadAllBytes(requestsPath));
        var output = Path.GetFullPath(outputPath);
        if (!output.Split(Path.DirectorySeparatorChar).Contains("artifacts", StringComparer.Ordinal))
            throw new ArgumentException("Generated network fixtures must be written below artifacts.");
        if (Directory.Exists(output)) Directory.Delete(output, true);
        Directory.CreateDirectory(output);
        var rows = new List<string> { "GES-NETWORK-FIXTURES-V1" };
        var index = 0;
        foreach (var request in requests.RootElement.EnumerateArray())
        {
            var id = request.GetProperty("id").GetString()!;
            var input = request.GetProperty("api");
            var expected = Session.Run(input, null);
            var script = new JsonArray();
            var replayed = Session.Run(input, script);
            if (expected.ToJsonString() != replayed.ToJsonString())
                throw new InvalidOperationException($"The recording run of {id} differs from the simulator run:\n{expected.ToJsonString()}\n{replayed.ToJsonString()}");
            var name = $"case-{++index:D4}.json";
            var fixture = new JsonObject
            {
                ["id"] = id,
                ["documentSha256"] = request.GetProperty("documentSha256").GetString(),
                ["input"] = JsonNode.Parse(input.GetRawText()),
                ["layout"] = Layout(input),
                ["literals"] = NetworkStoreSteps.Literals(input.GetProperty("steps"), false),
                ["keys"] = NetworkStoreSteps.Literals(input.GetProperty("steps"), true),
                ["script"] = script,
            };
            File.WriteAllText(Path.Combine(output, name), fixture.ToJsonString(), new UTF8Encoding(false));
            rows.Add(string.Join('\t', id, name, request.GetProperty("documentSha256").GetString()));
        }

        File.WriteAllText(Path.Combine(output, "manifest.tsv"), string.Join('\n', rows) + "\n", new UTF8Encoding(false));
        Console.WriteLine($"Exported {index} network server recordings from shared Markdown; expectations remain in the corpus.");
        return 0;
    }

    // The generation layout of the client's network, which a layout-bound client binds, with the view of each store as a
    // further root; null when the sources do not bind.
    private static string? Layout(JsonElement input)
    {
        try
        {
            var set = Set(input.GetProperty("clientSources"));
            var network = input.GetProperty("network").GetString()!;
            var roots = new List<string> { network };
            foreach (var store in set.Network(network).Bind().Stores)
                if (!roots.Contains(store.View.Name)) roots.Add(store.View.Name);
            return GesSchemaGenerator.Layout(set, roots, new GesSchemaParameters());
        }
        catch (GesSchemaException)
        {
            return null;
        }
    }

    private static GesSchemaSet Set(JsonElement sources) =>
        GesSchemaSet.Parse(sources.EnumerateArray().Select((text, index) => new GesSchemaSource($"schema{index}.gess", text.GetString()!)).ToArray());

    // One case: the steps of the C# adapter's networkApi kind without the store steps, over endpoints.
    private sealed class Session
    {
        private readonly List<string> _trace = [];

        // With clientEnd: the client end, the server side and its simulator, which each later attempt of the end replaces.
        private GesNetworkClientEnd? _end;
        private IEndpoint _server = null!;
        private ISimulator? _simulator;
        private Dictionary<IEndpoint, List<byte[]>> _sent = [];

        internal static JsonObject Run(JsonElement input, JsonArray? script)
        {
            // The C# adapter binds the server, binds the client, creates the client and then the server; a client port
            // learns from the recording whether and when the server failed.
            var network = input.GetProperty("network").GetString()!;
            GesBoundNetwork serverNetwork;
            GesSchemaSet serverSet;
            try
            {
                serverSet = Set(input.GetProperty("sources"));
                serverNetwork = serverSet.Network(network).Bind();
            }
            catch (GesSchemaException exception)
            {
                return Setup(script, exception.Code, "bind");
            }

            GesNetworkConnection client;
            GesSchemaSet clientSet;
            var session = new Session();
            var clock = new StepClock();
            try
            {
                clientSet = Set(input.GetProperty("clientSources"));
                var clientNetwork = clientSet.Network(network).Bind();
                var token = Convert.FromHexString(input.GetProperty("token").GetString()!);
                var clientOptions = Options(input.GetProperty("clientOptions"));
                if (input.TryGetProperty("clientEnd", out var clientEndInput))
                {
                    var policy = clientEndInput.TryGetProperty("reconnect", out var reconnect) ? Reconnect(reconnect) : null;
                    session._end = new GesNetworkClientEnd(clientNetwork, new StepConnector(clientOptions.Transport, session.Attempt), clientOptions, token, clock, policy);
                    client = session._end.Connection;
                }
                else client = GesNetworkConnection.CreateClient(clientNetwork, token, 0, clientOptions);
            }
            catch (GesSchemaException exception)
            {
                return Setup(null, exception.Code, "client");
            }
            catch (ArgumentException)
            {
                return Setup(null, "invalidArgument", "client");
            }

            GesNetworkConnection server;
            try
            {
                server = GesNetworkConnection.CreateServer(serverNetwork, 0, Options(input.GetProperty("options")));
            }
            catch (ArgumentException)
            {
                return Setup(script, "invalidArgument", "create");
            }

            // With serverEnd a server end owns the server connections, as in the C# adapter.
            EndServer? endServer;
            try
            {
                endServer = input.TryGetProperty("serverEnd", out var endInput) ? new EndServer(serverNetwork, server, serverSet, clock, endInput) : null;
            }
            catch (ArgumentException)
            {
                return Setup(script, "invalidArgument", "create");
            }

            script?.Add(new JsonObject { ["op"] = "server" });
            var clientEnd = new Direct(client, clientSet, "client", clock);
            var link = input.GetProperty("link");
            // Creates the server side over a server connection, with its simulator; the first for the case, a later one
            // for each further attempt of the client end, recorded as a server setup of its own.
            ISimulator? Connect(GesNetworkConnection connection)
            {
                var side = endServer is null ? new Direct(connection, serverSet, "server", clock) : endServer.Attach(connection);
                IEndpoint serverEnd = script is null ? side : new Recorder(side, script);
                session._server = serverEnd;
                session._sent = new Dictionary<IEndpoint, List<byte[]>> { [clientEnd] = [], [serverEnd] = [] };
                return link.ValueKind switch
                {
                    JsonValueKind.Object => script is null
                        ? new RealSimulator(client, connection, link)
                        : new LocalSimulator(clientEnd, serverEnd, link, script),
                    _ when link.GetString() == "loopback" => script is null
                        ? new RealSimulator(client, connection, default)
                        : new LocalSimulator(clientEnd, serverEnd, default, script),
                    _ => null
                };
            }

            try
            {
                session._simulator = Connect(server);
            }
            catch (ArgumentException)
            {
                return new JsonObject { ["status"] = "ok", ["network"] = new JsonObject { ["error"] = new JsonObject { ["code"] = "invalidArgument" } } };
            }

            var attempts = 0;
            session._reattach = () =>
            {
                if (attempts++ == 0) return;
                script?.Add(new JsonObject { ["op"] = "server" });
                session._simulator = Connect(GesNetworkConnection.CreateServer(serverNetwork, clock.ElapsedMicroseconds, Options(input.GetProperty("options"))));
            };
            session._clock = clock;
            return session.Steps(input, clientEnd);
        }

        private Action _reattach = () => { };
        private StepClock _clock = new();

        // The client end's connector: each attempt gets a link that moves no packets, which the steps and the simulator move.
        private IGesNetworkLink Attempt(GesNetworkConnection connection)
        {
            _reattach();
            return new StepLink(connection);
        }

        // The policy of a client end: the given fields, the others at their defaults.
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

        // A setup that fails: the recording tells a client port whether the server failed before or after its client was
        // created; a failing client is the port's own.
        private static JsonObject Setup(JsonArray? script, string code, string stage)
        {
            script?.Add(new JsonObject { ["op"] = "server", ["error"] = code, ["stage"] = stage });
            return new JsonObject { ["status"] = "ok", ["network"] = new JsonObject { ["error"] = new JsonObject { ["code"] = code } } };
        }

        private JsonObject Steps(JsonElement input, IEndpoint client)
        {
            var now = 0L;
            var endTrace = new EndTrace(_trace);
            foreach (var step in input.GetProperty("steps").EnumerateArray())
            {
                var action = step.GetProperty("action").GetString()!;
                var server = _server;
                var simulator = _simulator;
                var sent = _sent;
                var connection = step.TryGetProperty("side", out var side) && side.GetString() == "client" ? client : server;
                var name = connection == client ? "client" : "server";
                try
                {
                    if (_end is not null && connection == client && EndStep(_end, action, step))
                    {
                        // The end served the step.
                    }
                    else switch (action)
                    {
                        case "advance":
                            now = step.GetProperty("now").GetInt64();
                            _clock.ElapsedMicroseconds = now;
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
                            connection.Close(step.GetProperty("detail").GetString()!, step.TryGetProperty("reconnect", out var reconnect) && reconnect.GetBoolean());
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
                            Send(name, action, connection, step);
                            break;
                        case "cancel":
                            var cancelled = connection.Cancel(step.GetProperty("route").GetInt32(), step.GetProperty("id").GetInt32(),
                                step.TryGetProperty("code", out var code) ? code.GetString() : null);
                            _trace.Add($"{name} cancel {(cancelled ? "true" : "false")}");
                            break;
                        case "subscribe":
                            connection.Subscribe(step.GetProperty("route").GetInt32());
                            break;
                        case "unsubscribe":
                            connection.Unsubscribe(step.GetProperty("route").GetInt32());
                            break;
                        case "unpublish":
                            connection.Unpublish(step.GetProperty("route").GetInt32());
                            break;
                        case "beginTick":
                            connection.BeginTick();
                            break;
                        case "include":
                            connection.Include(step.GetProperty("route").GetInt32());
                            break;
                        case "endTick":
                            _trace.Add($"{name} endTick {Status(connection.EndTick())}");
                            break;
                        case "receive":
                            connection.Receive(Convert.FromHexString(step.GetProperty("bytes").GetString()!), now);
                            break;
                        case "transmit":
                            var buffer = new byte[connection.MaxPacketBytes + 5];
                            int length;
                            sent[connection].Clear();
                            while ((length = connection.Transmit(buffer)) > 0)
                            {
                                sent[connection].Add(buffer[..length]);
                                _trace.Add($"{name} packet {Packet(buffer.AsSpan(0, length))}");
                            }

                            break;
                        case "deliver":
                            var from = sent[connection == client ? server : client];
                            foreach (var item in step.GetProperty("packets").EnumerateArray())
                            {
                                var position = item.GetInt32();
                                if (position >= from.Count) throw new ArgumentException("No such packet.");
                                connection.Receive(from[position], now);
                            }

                            break;
                        case "transportClosed":
                            connection.TransportClosed();
                            break;
                        case "budget":
                            connection.SetBudget(step.GetProperty("bytesPerSecond").GetInt64());
                            break;
                        case var store when NetworkStoreSteps.Actions.Contains(store):
                            _trace.AddRange(connection.Store(name, step));
                            break;
                        default:
                            throw new NotSupportedException($"The step {action} needs a capability a client-only port does not have.");
                    }
                }
                catch (InvalidOperationException)
                {
                    _trace.Add($"{name} error invalidOperation");
                }
                catch (ArgumentException)
                {
                    _trace.Add($"{name} error invalidArgument");
                }

                After(client);
            }

            return new JsonObject
            {
                ["status"] = "ok",
                ["network"] = new JsonObject { ["trace"] = new JsonArray([.. _trace.Select(line => JsonValue.Create(line))]), ["client"] = client.Describe(), ["server"] = _server.Describe() }
            };

            // What an owner logged while answering, as the C# adapter traces it after the step, then the events of both
            // sides: a client end's poll may attempt again and so replace the server side.
            void After(IEndpoint client)
            {
                _trace.AddRange(client.TakeLogged());
                _trace.AddRange(_server.TakeLogged());
                if (_end is not null) _end.Poll(ref endTrace);
                else Drain(client, "client");
                if (client is Direct direct) _trace.AddRange(direct.TakeViewChanges());
                Drain(_server, "server");
            }
        }

        // Serves a client step of a case with clientEnd through the end; false for the steps the connection serves. The
        // step's events follow as after every step.
        private bool EndStep(GesNetworkClientEnd end, string action, JsonElement step)
        {
            switch (action)
            {
                case "send":
                case "publish":
                {
                    var route = step.GetProperty("route").GetInt32();
                    var payload = Payload(step.GetProperty("payload"));
                    _trace.Add($"client {action} {Status(action == "send" ? end.Send(route, payload) : end.Publish(route, payload))}");
                    break;
                }
                case "beginTick":
                    end.BeginTick();
                    break;
                case "include":
                    end.Include(step.GetProperty("route").GetInt32());
                    break;
                case "endTick":
                    _trace.Add($"client endTick {Status(end.EndTick())}");
                    break;
                case "close":
                    end.Close(step.GetProperty("detail").GetString()!);
                    break;
                default:
                    return false;
            }

            return true;
        }

        private void Send(string name, string action, IEndpoint connection, JsonElement step)
        {
            var route = step.GetProperty("route").GetInt32();
            var payload = Payload(step.GetProperty("payload"));
            if (!step.TryGetProperty("count", out var count))
            {
                _trace.Add($"{name} {action} {Status(Call())}");
                return;
            }

            var last = GesNetworkSendStatus.Queued;
            var run = 0;
            for (var index = 0; index < count.GetInt32(); index++)
            {
                var status = Call();
                if (run > 0 && status != last)
                {
                    _trace.Add($"{name} {action} {Status(last)} x{run}");
                    run = 0;
                }

                last = status;
                run++;
            }

            _trace.Add($"{name} {action} {Status(last)} x{run}");

            GesNetworkSendStatus Call() => action == "send" ? connection.Send(route, payload) : connection.Publish(route, payload);
        }

        private void Drain(IEndpoint connection, string name)
        {
            while (true)
            {
                var next = connection.NextEvent();
                switch (next["kind"]!.GetValue<string>())
                {
                    case "none":
                        return;
                    case "connecting":
                        _trace.Add($"{name} connecting {Bytes(Hex(next["payload"]))}");
                        break;
                    case "connected":
                        _trace.Add($"{name} connected");
                        break;
                    case "message":
                        _trace.Add($"{name} message {next["route"]!.GetValue<int>()} {Bytes(Hex(next["payload"]))}");
                        break;
                    case "closed":
                        _trace.Add($"{name} closed {next["code"]!.GetValue<string>()} {(next["byPeer"]!.GetValue<bool>() ? "peer" : "local")} \"{next["detail"]!.GetValue<string>()}\"{(next["cause"]?.GetValue<string>() is { Length: > 0 } ? " cause" : "")}");
                        break;
                    case "transferProgress":
                        _trace.Add($"{name} progress {next["route"]!.GetValue<int>()} {next["transferId"]!.GetValue<int>()} {next["bytes"]!.GetValue<long>()}/{next["total"]!.GetValue<long>()}");
                        break;
                    case "transferCancelled":
                        _trace.Add($"{name} cancelled {next["route"]!.GetValue<int>()} {next["transferId"]!.GetValue<int>()} {next["code"]!.GetValue<string>()} {(next["byPeer"]!.GetValue<bool>() ? "peer" : "local")}");
                        break;
                    case "tick":
                        _trace.Add($"{name} tick {next["tickNumber"]!.GetValue<int>()}");
                        break;
                    default:
                        if (next["lines"] is not JsonArray lines) throw new NotSupportedException("An event the exporter does not know.");
                        foreach (var line in lines) _trace.Add(line!.GetValue<string>());
                        break;
                }
            }
        }
    }

    // The connector of a client end: each attempt gets a link that moves no packets, which the steps and the simulator move.
    private sealed class StepConnector(GesNetworkTransport transport, Func<GesNetworkConnection, IGesNetworkLink> connect) : IGesNetworkConnector
    {
        public GesNetworkTransport Transport => transport;

        public IGesNetworkLink Connect(GesNetworkConnection connection) => connect(connection);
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

    private sealed class StepClock : IGesClock
    {
        public long ElapsedMicroseconds { get; set; }
    }

    // Traces a client end's events as the C# adapter does.
    private sealed class EndTrace(List<string> trace) : IGesNetworkEndHandler
    {
        public void Handle(GesNetworkEndEvent next)
        {
            switch (next.Kind)
            {
                case GesNetworkEndEventKind.Connected:
                    trace.Add("client connected");
                    break;
                case GesNetworkEndEventKind.Reconnecting:
                    trace.Add($"client reconnecting {next.Attempt} {next.DelayMicroseconds} {next.Code} {(next.ByPeer ? "peer" : "local")} \"{next.Detail}\"");
                    break;
                case GesNetworkEndEventKind.Reconnected:
                    trace.Add($"client reconnected {(next.Resumed ? "resumed" : "new")} {Lower(next.Security.ToString())}");
                    break;
                case GesNetworkEndEventKind.Message:
                    trace.Add($"client message {next.Route} {Bytes(next.Payload.ToArray())}");
                    break;
                case GesNetworkEndEventKind.Disconnected:
                    trace.Add($"client closed {next.Code} {(next.ByPeer ? "peer" : "local")} \"{next.Detail}\"{(next.Cause.Length > 0 ? " cause" : "")}");
                    break;
                case GesNetworkEndEventKind.TransferProgress:
                    trace.Add($"client progress {next.Route} {next.TransferId} {next.Bytes}/{next.Total}");
                    break;
                case GesNetworkEndEventKind.TransferCancelled:
                    trace.Add($"client cancelled {next.Route} {next.TransferId} {next.Code} {(next.ByPeer ? "peer" : "local")}");
                    break;
                case GesNetworkEndEventKind.Tick:
                    trace.Add($"client tick {next.TickNumber}");
                    break;
                case GesNetworkEndEventKind.Received:
                    break;
                default:
                    if (NetworkStoreSteps.EndEventLines("client", next) is not { } lines) throw new NotSupportedException("An event the exporter does not know.");
                    trace.AddRange(lines);
                    break;
            }
        }
    }

    private static byte[] Hex(JsonNode? node) => Convert.FromHexString(node!.GetValue<string>());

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
                    options.ClientSecurity = property.Value.GetString() == "none"
                        ? GesNetworkClientSecurity.None
                        : throw new NotSupportedException("GES encryption is outside a client-only port.");
                    break;
                case "serverSecurity":
                    options.ServerSecurity = property.Value.GetString() == "none"
                        ? GesNetworkServerSecurity.None
                        : throw new NotSupportedException("GES encryption is outside a client-only port.");
                    break;
                default: throw new NotSupportedException("Unknown or unsupported network option " + property.Name + ".");
            }
        }

        return options;
    }

    private static byte[] Payload(JsonElement raw)
    {
        if (raw.TryGetProperty("hex", out var hex)) return Convert.FromHexString(hex.GetString()!);
        var bytes = new byte[raw.GetProperty("length").GetInt32()];
        var seed = raw.GetProperty("seed").GetInt32();
        for (var index = 0; index < bytes.Length; index++) bytes[index] = (byte)((index + seed) % 251);
        return bytes;
    }

    private static string Status(GesNetworkSendStatus status) => status switch
    {
        GesNetworkSendStatus.Queued => "queued",
        GesNetworkSendStatus.NotConnected => "notConnected",
        GesNetworkSendStatus.QueueFull => "queueFull",
        GesNetworkSendStatus.MessageTooLarge => "messageTooLarge",
        GesNetworkSendStatus.NotSubscribed => "notSubscribed",
        _ => "invalidRoute"
    };

    private static string Packet(ReadOnlySpan<byte> bytes) => bytes.Length <= 512 ? Convert.ToHexString(bytes).ToLowerInvariant() : Bytes(bytes);

    private static string Bytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length <= 32) return bytes.Length == 0 ? "-" : Convert.ToHexString(bytes).ToLowerInvariant();
        var hash = 0xcbf29ce484222325UL;
        foreach (var value in bytes) hash = (hash ^ value) * 0x100000001b3UL;
        return $"{bytes.Length}:{hash:x16}";
    }

    private static string Lower(string text) => char.ToLowerInvariant(text[0]) + text[1..];

    // The calls the steps and the simulator make on one connection.
    private interface IEndpoint
    {
        int MaxPacketBytes { get; }
        long NextDeadline { get; }
        long Now { get; }
        GesNetworkState State { get; }
        bool CanReceive { get; }
        long FrameRefill { get; }
        int Transmit(Span<byte> buffer);
        void Advance(long now);
        void Receive(ReadOnlySpan<byte> data, long now);
        void Accept();
        void Refuse(string detail);
        void Close(string detail, bool reconnect);
        GesNetworkSendStatus Send(int route, ReadOnlySpan<byte> payload);
        GesNetworkSendStatus Publish(int route, ReadOnlySpan<byte> payload);
        bool Cancel(int route, int id, string? code);
        void Subscribe(int route);
        void Unsubscribe(int route);
        void Unpublish(int route);
        void BeginTick();
        void Include(int route);
        GesNetworkSendStatus EndTick();
        void TransportClosed();
        void SetBudget(long bytesPerSecond);
        JsonObject NextEvent();
        JsonObject Describe();
        List<string> Store(string name, JsonElement step);
        List<string> TakeLogged();
    }

    private sealed class Direct(GesNetworkConnection connection, GesSchemaSet set, string name, IGesClock clock) : IEndpoint
    {
        private readonly NetworkStoreSteps _stores = new(connection, set, clock);

        // FrameRefill is internal to the Network assembly; only this development exporter reads it.
        private static readonly PropertyInfo Refill = typeof(GesNetworkConnection).GetProperty("FrameRefill", BindingFlags.Instance | BindingFlags.NonPublic)!;

        internal static long FrameRefillOf(GesNetworkConnection connection) => (long)Refill.GetValue(connection)!;

        public int MaxPacketBytes => connection.MaxPacketBytes;
        public long NextDeadline => connection.NextDeadline;
        public long Now => connection.Now;
        public GesNetworkState State => connection.State;
        public bool CanReceive => connection.CanReceive;
        public long FrameRefill => FrameRefillOf(connection);
        public int Transmit(Span<byte> buffer) => connection.Transmit(buffer);
        public void Advance(long now) => connection.Advance(now);
        public void Receive(ReadOnlySpan<byte> data, long now) => connection.Receive(data, now);
        public void Accept() => connection.Accept();
        public void Refuse(string detail) => connection.Refuse(detail);
        public void Close(string detail, bool reconnect) => connection.Close(detail, reconnect);
        public GesNetworkSendStatus Send(int route, ReadOnlySpan<byte> payload) => connection.Send(route, payload);
        public GesNetworkSendStatus Publish(int route, ReadOnlySpan<byte> payload) => connection.Publish(route, payload);
        public bool Cancel(int route, int id, string? code) => connection.Cancel(route, id, code);
        public void Subscribe(int route) => connection.Subscribe(route);
        public void Unsubscribe(int route) => connection.Unsubscribe(route);

        // Without a server end, unpublish is no step of a connection, as in the C# adapter.
        public void Unpublish(int route)
        {
        }

        public void BeginTick() => connection.BeginTick();
        public void Include(int route) => connection.Include(route);
        public GesNetworkSendStatus EndTick() => connection.EndTick();
        public void TransportClosed() => connection.TransportClosed();
        public void SetBudget(long bytesPerSecond) => connection.SendBudgetBytesPerSecond = bytesPerSecond;
        public List<string> Store(string name, JsonElement step) => _stores.Run(name, step);
        public List<string> TakeLogged() => _stores.TakeLogged();
        internal List<string> TakeViewChanges() => _stores.TakeViewChanges();

        // A store event carries the trace lines of the C# adapter.
        public JsonObject NextEvent()
        {
            var next = connection.NextEvent();
            var lines = _stores.EventLines(name, next);
            var result = new JsonObject
            {
                ["kind"] = Lower(next.Kind.ToString()),
                ["route"] = next.Route,
                ["payload"] = Convert.ToHexString(next.Payload).ToLowerInvariant(),
                ["code"] = next.Code,
                ["detail"] = next.Detail,
                ["cause"] = next.Cause,
                ["byPeer"] = next.ByPeer,
                ["transferId"] = next.TransferId,
                ["bytes"] = next.Bytes,
                ["total"] = next.Total,
                ["tickNumber"] = next.TickNumber,
            };
            if (lines is not null) result["lines"] = new JsonArray([.. lines.Select(line => JsonValue.Create(line))]);
            return result;
        }

        public JsonObject Describe() => Description(connection);

        internal static JsonObject Description(GesNetworkConnection connection) => new()
        {
            ["state"] = Lower(connection.State.ToString()),
            ["security"] = Lower(connection.Security.ToString()),
            ["roundTripMicroseconds"] = connection.RoundTripMicroseconds,
            ["queuedSendBytes"] = connection.QueuedSendBytes,
            ["pendingReceiveBytes"] = connection.PendingReceiveBytes,
        };
    }

    // Answers every call through the server and records it with its arguments that come from the client and its result,
    // or the kind of exception it threw, in call order.
    private sealed class Recorder(IEndpoint server, JsonArray script) : IEndpoint
    {
        public int MaxPacketBytes => (int)Record("maxPacketBytes", server.MaxPacketBytes);
        public long NextDeadline => Record("nextDeadline", server.NextDeadline);
        public long Now => Record("now", server.Now);

        public GesNetworkState State
        {
            get
            {
                var state = server.State;
                script.Add(new JsonObject { ["op"] = "state", ["result"] = Lower(state.ToString()) });
                return state;
            }
        }

        public bool CanReceive
        {
            get
            {
                var value = server.CanReceive;
                script.Add(new JsonObject { ["op"] = "canReceive", ["result"] = value });
                return value;
            }
        }

        public long FrameRefill => Record("frameRefill", server.FrameRefill);

        public int Transmit(Span<byte> buffer)
        {
            var length = server.Transmit(buffer);
            script.Add(new JsonObject { ["op"] = "transmit", ["result"] = Convert.ToHexString(buffer[..length]).ToLowerInvariant() });
            return length;
        }

        public void Advance(long now) => Act("advance", () => server.Advance(now), new JsonObject { ["now"] = now });

        public void Receive(ReadOnlySpan<byte> data, long now)
        {
            var bytes = data.ToArray();
            Act("receive", () => server.Receive(bytes, now), new JsonObject { ["bytes"] = Convert.ToHexString(bytes).ToLowerInvariant(), ["now"] = now });
        }

        public void Accept() => Act("accept", server.Accept);
        public void Refuse(string detail) => Act("refuse", () => server.Refuse(detail));
        public void Close(string detail, bool reconnect) =>
            Act("close", () => server.Close(detail, reconnect), reconnect ? new JsonObject { ["reconnect"] = true } : null);

        public GesNetworkSendStatus Send(int route, ReadOnlySpan<byte> payload)
        {
            var bytes = payload.ToArray();
            return Call("send", () => server.Send(route, bytes), status => JsonValue.Create(Status(status)));
        }

        public GesNetworkSendStatus Publish(int route, ReadOnlySpan<byte> payload)
        {
            var bytes = payload.ToArray();
            return Call("publish", () => server.Publish(route, bytes), status => JsonValue.Create(Status(status)));
        }

        public bool Cancel(int route, int id, string? code) => Call("cancel", () => server.Cancel(route, id, code), cancelled => JsonValue.Create(cancelled));
        public void Subscribe(int route) => Act("subscribe", () => server.Subscribe(route));
        public void Unsubscribe(int route) => Act("unsubscribe", () => server.Unsubscribe(route));
        public void Unpublish(int route) => Act("unpublish", () => server.Unpublish(route));
        public void BeginTick() => Act("beginTick", server.BeginTick);
        public void Include(int route) => Act("include", () => server.Include(route));
        public GesNetworkSendStatus EndTick() => Call("endTick", server.EndTick, status => JsonValue.Create(Status(status)));
        public void TransportClosed() => Act("transportClosed", server.TransportClosed);
        public void SetBudget(long bytesPerSecond) => Act("budget", () => server.SetBudget(bytesPerSecond));

        public JsonObject NextEvent()
        {
            var next = server.NextEvent();
            script.Add(new JsonObject { ["op"] = "nextEvent", ["result"] = next.DeepClone() });
            return next;
        }

        public List<string> Store(string name, JsonElement step) => Call(
            "store",
            () => server.Store(name, step),
            lines => new JsonArray([.. lines.Select(line => JsonValue.Create(line))]),
            new JsonObject { ["action"] = step.GetProperty("action").GetString() });

        // Recorded only when the owner logged lines, which a replay finds as the next call after the step.
        public List<string> TakeLogged()
        {
            var lines = server.TakeLogged();
            if (lines.Count > 0) script.Add(new JsonObject { ["op"] = "logged", ["result"] = new JsonArray([.. lines.Select(line => JsonValue.Create(line))]) });
            return lines;
        }

        public JsonObject Describe()
        {
            var described = server.Describe();
            script.Add(new JsonObject { ["op"] = "describe", ["result"] = described.DeepClone() });
            return described;
        }

        private long Record(string op, long value)
        {
            script.Add(new JsonObject { ["op"] = op, ["result"] = value });
            return value;
        }

        private void Act(string op, Action action, JsonObject? arguments = null) => Call(op, () =>
        {
            action();
            return true;
        }, _ => null, arguments);

        private T Call<T>(string op, Func<T> call, Func<T, JsonNode?> json, JsonObject? arguments = null)
        {
            var entry = new JsonObject { ["op"] = op };
            if (arguments is not null)
                foreach (var (key, value) in arguments) entry[key] = value?.DeepClone();
            script.Add(entry);
            try
            {
                var result = call();
                if (json(result) is { } node) entry["result"] = node;
                return result;
            }
            catch (InvalidOperationException)
            {
                entry["error"] = "invalidOperation";
                throw;
            }
            catch (ArgumentException)
            {
                entry["error"] = "invalidArgument";
                throw;
            }
        }
    }

    // The server side of a case with serverEnd: a server end owns the server connections, which its acceptor hands it once
    // each. The transport calls act on the connection of the last attempt, which after a resumption carries the resumed
    // session (specs/Network.md#resuming); the session steps act through the end or on the session's connection, and each
    // poll's events become the trace lines of the C# adapter, which a replay finds as one event with lines.
    private sealed class EndServer : IEndpoint, IGesNetworkEndHandler, IGesNetworkValueHandler
    {
        private readonly GesNetworkServerEnd _end;
        private readonly Queue<GesNetworkConnection> _waiting = [];
        private readonly NetworkStoreSteps _stores;
        private readonly bool _resume;
        private readonly bool _values;
        private readonly List<string> _lines = [];
        private GesNetworkConnection _transport;
        private GesNetworkConnection _session;
        private GesNetworkConnection? _resumed;
        private bool _polled;

        internal EndServer(GesBoundNetwork network, GesNetworkConnection server, GesSchemaSet set, IGesClock clock, JsonElement input)
        {
            _transport = _session = server;
            _resume = input.TryGetProperty("resume", out var resume) && resume.GetBoolean();
            _values = input.TryGetProperty("values", out var values) && values.GetBoolean();
            _end = new GesNetworkServerEnd(network, new Acceptor(_waiting), clock, input.GetProperty("subscribeAll").GetBoolean(),
                input.TryGetProperty("maxSuspended", out var maxSuspended) ? checked((int)maxSuspended.GetInt64()) : 256);
            _stores = new NetworkStoreSteps(server, set, clock, _end);
        }

        // Hands the end the server connection of an attempt; the steps act on it until a resumption.
        internal IEndpoint Attach(GesNetworkConnection connection)
        {
            _waiting.Enqueue(connection);
            _transport = _session = connection;
            _stores.Rebind(connection);
            return this;
        }

        public int MaxPacketBytes => _transport.MaxPacketBytes;
        public long NextDeadline => _transport.NextDeadline;
        public long Now => _transport.Now;
        public GesNetworkState State => _transport.State;
        public bool CanReceive => _transport.CanReceive;
        public long FrameRefill => Direct.FrameRefillOf(_transport);
        public int Transmit(Span<byte> buffer) => _transport.Transmit(buffer);
        public void Advance(long now) => _transport.Advance(now);
        public void Receive(ReadOnlySpan<byte> data, long now) => _transport.Receive(data, now);
        public void Accept() => _transport.Accept();
        public void Refuse(string detail) => _transport.Refuse(detail);
        public void Close(string detail, bool reconnect) => _end.Close(detail, reconnect);
        public GesNetworkSendStatus Send(int route, ReadOnlySpan<byte> payload) => _end.Send(route, payload);
        public GesNetworkSendStatus Publish(int route, ReadOnlySpan<byte> payload) => _end.Publish(route, payload);
        public bool Cancel(int route, int id, string? code) => _session.Cancel(route, id, code);
        public void Subscribe(int route) => _end.Subscribe(0, route);
        public void Unsubscribe(int route) => _end.Unsubscribe(0, route);
        public void Unpublish(int route) => _end.Unpublish(route);
        public void BeginTick() => _end.BeginTick();
        public void Include(int route) => _end.Include(route);
        public GesNetworkSendStatus EndTick() => _end.EndTick();
        public void TransportClosed() => _transport.TransportClosed();
        public void SetBudget(long bytesPerSecond) => _session.SendBudgetBytesPerSecond = bytesPerSecond;
        public List<string> Store(string name, JsonElement step) => _stores.Run(name, step);
        public List<string> TakeLogged() => _stores.TakeLogged();
        public JsonObject Describe() => Direct.Description(_session);

        // Polls the end once and returns its lines as one event, then none.
        public JsonObject NextEvent()
        {
            if (!_polled)
            {
                _lines.Clear();
                var handler = this;
                if (_values) _end.PollValues(ref handler);
                else _end.Poll(ref handler);
                if (_resumed is { } resumed)
                {
                    _session = resumed;
                    _stores.Rebind(resumed);
                    _resumed = null;
                }

                _lines.AddRange(_stores.TakeLeaseLines());
                _polled = _lines.Count > 0;
                if (_polled) return new JsonObject { ["kind"] = "lines", ["lines"] = new JsonArray([.. _lines.Select(line => JsonValue.Create(line))]) };
            }

            _polled = false;
            return new JsonObject
            {
                ["kind"] = "none",
                ["route"] = -1,
                ["payload"] = "",
                ["code"] = "",
                ["detail"] = "",
                ["cause"] = "",
                ["byPeer"] = false,
                ["transferId"] = -1,
                ["bytes"] = 0,
                ["total"] = 0,
                ["tickNumber"] = -1,
            };
        }

        // A case with values traces the decoded value of a message in place of its bytes.
        public void Handle(GesNetworkEndEvent next, GesValue value)
        {
            if (next.Kind == GesNetworkEndEventKind.Message) _lines.Add($"server message {next.Route} {value.ToJson()}");
            else Handle(next);
        }

        // Traces the end's events as the C# adapter does; a connecting client whose hello presented a resume key names the
        // previous client, which the end resumes when the case asks for it.
        public void Handle(GesNetworkEndEvent next)
        {
            var by = next.ByPeer ? "peer" : "local";
            switch (next.Kind)
            {
                case GesNetworkEndEventKind.Connecting:
                    _lines.Add($"server connecting {Bytes(next.Payload)}{(next.Previous >= 0 ? " previous " + next.Previous : "")}");
                    if (_resume && next.Previous >= 0)
                    {
                        _end.Resume(next.Client, next.Previous);
                        _resumed = _end.Connection(next.Previous);
                    }

                    break;
                case GesNetworkEndEventKind.ClientSuspended:
                    _lines.Add($"server suspended {next.Code} {by} \"{next.Detail}\"");
                    break;
                case GesNetworkEndEventKind.ClientResumed:
                    _lines.Add($"server resumed {Lower(next.Security.ToString())}");
                    break;
                case GesNetworkEndEventKind.ClientConnected:
                    _lines.Add("server connected");
                    break;
                case GesNetworkEndEventKind.ClientDisconnected:
                    _lines.Add($"server closed {next.Code} {by} \"{next.Detail}\"{(next.Cause.Length > 0 ? " cause" : "")}");
                    break;
                case GesNetworkEndEventKind.Received:
                    break;
                case GesNetworkEndEventKind.Message:
                    _lines.Add($"server message {next.Route} {Bytes(next.Payload)}");
                    break;
                case GesNetworkEndEventKind.TransferProgress:
                    _lines.Add($"server progress {next.Route} {next.TransferId} {next.Bytes}/{next.Total}");
                    break;
                case GesNetworkEndEventKind.TransferCancelled:
                    _lines.Add($"server cancelled {next.Route} {next.TransferId} {next.Code} {by}");
                    break;
                case GesNetworkEndEventKind.Tick:
                    _lines.Add($"server tick {next.TickNumber}");
                    break;
                default:
                    _lines.AddRange(_stores.ServerEndEventLines("server", next, _end.Connection(next.Client)) ?? throw new NotSupportedException("An event the exporter does not know."));
                    break;
            }
        }

        // Hands the server connections to the end once each; their links move no packets, which the steps move.
        private sealed class Acceptor(Queue<GesNetworkConnection> waiting) : IGesNetworkAcceptor
        {
            public IGesNetworkLink? Accept(long now) => waiting.TryDequeue(out var connection) ? new StepLink(connection) : null;

            public void Dispose()
            {
            }
        }
    }

    private interface ISimulator
    {
        void Advance(long now);

        void DropTransport();
    }

    private sealed class RealSimulator : ISimulator
    {
        private readonly GesNetworkSimulator _simulator;

        internal RealSimulator(GesNetworkConnection client, GesNetworkConnection server, JsonElement link) =>
            _simulator = link.ValueKind == JsonValueKind.Object
                ? new GesNetworkSimulator(client, server, link.GetProperty("seed").GetInt64(), link.GetProperty("latencyMicroseconds").GetInt64(),
                    link.GetProperty("jitterMicroseconds").GetInt64(), link.TryGetProperty("lossPerMille", out var loss) ? loss.GetInt32() : 0,
                    link.TryGetProperty("duplicatePerMille", out var duplicate) ? duplicate.GetInt32() : 0,
                    link.TryGetProperty("reorder", out var reorder) && reorder.GetBoolean())
                : new GesNetworkSimulator(client, server, 0, 0, 0);

        public void Advance(long now) => _simulator.Advance(now);

        public void DropTransport() => _simulator.DropTransport();
    }

    // A copy of GesNetworkSimulator over endpoints for stream and message connections: no loss, duplicates or
    // reordering, which need datagrams. It records each drawn delay, which a port without the generator replays.
    private sealed class LocalSimulator : ISimulator
    {
        private const int HeldPackets = 64;
        private readonly IEndpoint _client;
        private readonly IEndpoint _server;
        private readonly JsonArray _script;
        private readonly GesRandomGenerator _random;
        private readonly long _latency;
        private readonly long _jitter;
        private readonly List<(long Time, long Sequence, byte[] Bytes)> _toServer = [];
        private readonly List<(long Time, long Sequence, byte[] Bytes)> _toClient = [];
        private readonly byte[] _buffer = new byte[65535 + 3];
        private long _lastToServer;
        private long _lastToClient;
        private long _sequence;
        private long _now;
        private bool _dropped;

        internal LocalSimulator(IEndpoint client, IEndpoint server, JsonElement link, JsonArray script)
        {
            _client = client;
            _server = server;
            _script = script;
            var seed = link.ValueKind == JsonValueKind.Object ? link.GetProperty("seed").GetInt64() : 0;
            _latency = link.ValueKind == JsonValueKind.Object ? link.GetProperty("latencyMicroseconds").GetInt64() : 0;
            _jitter = link.ValueKind == JsonValueKind.Object ? link.GetProperty("jitterMicroseconds").GetInt64() : 0;
            var loss = link.ValueKind == JsonValueKind.Object && link.TryGetProperty("lossPerMille", out var lossValue) ? lossValue.GetInt32() : 0;
            var duplicate = link.ValueKind == JsonValueKind.Object && link.TryGetProperty("duplicatePerMille", out var duplicateValue) ? duplicateValue.GetInt32() : 0;
            var reorder = link.ValueKind == JsonValueKind.Object && link.TryGetProperty("reorder", out var reorderValue) && reorderValue.GetBoolean();
            if (_latency < 0 || _jitter < 0 || loss is < 0 or > 1000 || duplicate is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(link));
            // Neither connection of a recorded case uses datagrams, which these need.
            if (loss > 0 || duplicate > 0 || reorder) throw new ArgumentException("Loss, duplicates and reordering require datagram connections.");
            _random = GesRandomGenerator.FromSeed(seed);
            // As GesNetworkSimulator: the link starts at the time of both connections, later than 0 for a reconnect.
            _now = _lastToServer = _lastToClient = client.Now;
        }

        private long NextDeadline
        {
            get
            {
                var deadline = Math.Min(Deadline(_client, _server, _toServer), Deadline(_server, _client, _toClient));
                deadline = Math.Min(deadline, Arrival(_toServer, _server));
                deadline = Math.Min(deadline, Arrival(_toClient, _client));
                return Math.Max(deadline, _now);
            }
        }

        public void Advance(long now)
        {
            if (now < _now) throw new ArgumentOutOfRangeException(nameof(now), "Time does not go back.");
            while (true)
            {
                TransmitAll();
                var next = NextDeadline;
                if (next > now || next == long.MaxValue) break;
                _now = next;
                var toServer = Arrival(_toServer, _server) <= next;
                var toClient = Arrival(_toClient, _client) <= next;
                if (toServer && (!toClient || _toServer[0].Sequence < _toClient[0].Sequence)) Deliver(_toServer, _server);
                else if (toClient) Deliver(_toClient, _client);
                else
                {
                    _client.Advance(next);
                    _server.Advance(next);
                }
            }

            _now = now;
            _client.Advance(now);
            _server.Advance(now);
            TransmitAll();
        }

        private static long Deadline(IEndpoint sender, IEndpoint receiver, List<(long Time, long Sequence, byte[] Bytes)> queue)
        {
            var deadline = sender.NextDeadline;
            return deadline <= sender.Now && Held(sender, receiver, queue) ? long.MaxValue : deadline;
        }

        private static long Arrival(List<(long Time, long Sequence, byte[] Bytes)> queue, IEndpoint receiver)
        {
            if (queue.Count == 0) return long.MaxValue;
            var time = queue[0].Time;
            return receiver.CanReceive ? time : Math.Max(time, receiver.FrameRefill);
        }

        private void Deliver(List<(long Time, long Sequence, byte[] Bytes)> queue, IEndpoint receiver)
        {
            receiver.Advance(_now);
            if (!receiver.CanReceive) return;
            var flight = queue[0];
            queue.RemoveAt(0);
            receiver.Receive(flight.Bytes, _now);
        }

        // As GesNetworkSimulator.DropTransport: the packets on their way are lost and the link moves no further packets.
        public void DropTransport()
        {
            _toServer.Clear();
            _toClient.Clear();
            _dropped = true;
            _client.TransportClosed();
            _server.TransportClosed();
        }

        private void TransmitAll()
        {
            if (_dropped) return;
            Send(_client, _server, _toServer, ref _lastToServer);
            Send(_server, _client, _toClient, ref _lastToClient);
        }

        private static bool Held(IEndpoint sender, IEndpoint receiver, List<(long Time, long Sequence, byte[] Bytes)> queue) =>
            queue.Count >= HeldPackets && !receiver.CanReceive && sender.State != GesNetworkState.Closed;

        private void Send(IEndpoint sender, IEndpoint receiver, List<(long Time, long Sequence, byte[] Bytes)> queue, ref long last)
        {
            int length;
            while (!Held(sender, receiver, queue) && (length = sender.Transmit(_buffer)) > 0)
            {
                var delay = _latency + _random.NextInclusiveInteger(0, _jitter);
                _script.Add(new JsonObject { ["op"] = "delay", ["result"] = delay });
                var time = last = Math.Max(_now + delay, last);
                var index = queue.Count;
                while (index > 0 && queue[index - 1].Time > time) index--;
                queue.Insert(index, (time, _sequence++, _buffer[..length]));
            }
        }
    }
}
