// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Network;

/// <summary>
/// The server end of a session: it accepts clients from an acceptor, owns one server connection per client and
/// drives all of them from <see cref="Poll{THandler}"/>. Clients have stable end-local ids. Publishes and ticks reach
/// every client. One caller at a time; not thread-affine.
/// </summary>
public sealed class GesNetworkServerEnd : IDisposable
{
    private readonly GesBoundNetwork _network;
    private readonly IGesNetworkAcceptor _acceptor;
    private readonly IGesClock _clock;
    private readonly bool _subscribeAll;
    private readonly int _maxSuspended;
    // The order of suspensions, which picks the oldest suspended client beyond the bound.
    private long _suspensions;
    // The draws of the test resume keys of all connections.
    private readonly GesNetworkResumeKeys _keys = new();
    // Answers the checks of sends and publishes without a client.
    private readonly GesNetworkConnection _check;
    private readonly List<Client> _clients = [];
    private readonly Dictionary<int, Client> _byId = [];
    private int _nextId;
    private bool _disposed;
    private bool _polling;

    // Whether a send, publish, tick or close outside a poll left packets that only the next poll transmits.
    private bool _transmitDue;

    internal bool Polling => _polling;
    private bool _tickOpen;
    // The last published state of each topic: a latest one's for a client connected during a tick and Include, a reliable
    // one's for each client whose subscription starts (specs/Network.md#ends). One copy per topic, reused.
    private readonly byte[]?[] _kept;
    private readonly int[] _keptLengths;
    private readonly bool[] _hasKept;
    // The members of the open tick, which a client connected during it receives.
    private readonly bool[] _members;
    // Set by a synchronous pair, which runs both ends after every send.
    internal GesNetworkPair? Pair;
    // Clients whose connected or resumed event a synchronous pair's handshake took and the next poll reports.
    private readonly List<(int Id, GesNetworkEndEventKind Kind)> _reportConnected = [];

    /// <summary>Creates a server end. Accepts nothing until the first <see cref="Poll{THandler}"/>.</summary>
    /// <param name="network">The bound network both sides share.</param>
    /// <param name="acceptor">Accepts the transports of clients; the end disposes it.</param>
    /// <param name="clock">The clock the end reads on every poll.</param>
    /// <param name="subscribeAll">Whether every connected client is subscribed to every topic the server publishes.</param>
    /// <param name="maxSuspended">
    /// How many suspended clients the end keeps for their resume window (specs/Network.md#resuming); beyond it the client
    /// suspended longest ends with <c>network.notResumed</c>. The default is 256.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxSuspended"/> is negative.</exception>
    public GesNetworkServerEnd(GesBoundNetwork network, IGesNetworkAcceptor acceptor, IGesClock clock, bool subscribeAll = true, int maxSuspended = 256)
    {
        if (maxSuspended < 0) throw new ArgumentOutOfRangeException(nameof(maxSuspended));
        _maxSuspended = maxSuspended;
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _acceptor = acceptor ?? throw new ArgumentNullException(nameof(acceptor));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _subscribeAll = subscribeAll;
        _check = GesNetworkConnection.CreateServer(network, 0, GesNetworkOptions.InProcess());
        var routes = _check.RouteCount;
        _kept = new byte[]?[routes];
        _keptLengths = new int[routes];
        _hasKept = new bool[routes];
        _members = new bool[routes];
    }

    /// <summary>Gets the bound network the end's connections use.</summary>
    public GesBoundNetwork Network => _network;

    /// <summary>Gets the number of clients the end holds, connecting, connected or suspended.</summary>
    public int ClientCount => _clients.Count;

    /// <summary>Gets the acceptor of the clients' transports.</summary>
    public IGesNetworkAcceptor Acceptor => _acceptor;

    /// <summary>Gets the clock the end reads the time from.</summary>
    public IGesClock Clock => _clock;

    /// <summary>
    /// Gets the earliest deadline of all clients, now while a send, publish, tick or close outside a poll left packets
    /// for the next poll, or the next end of a lease (<see cref="AddLeases"/>); long.MaxValue without clients and leases.
    /// </summary>
    /// <remarks>An acceptor has no deadline: a server end that waits for clients polls at its own pace.</remarks>
    public long NextDeadline
    {
        get
        {
            if (_transmitDue && _clients.Count > 0) return _clock.ElapsedMicroseconds;
            var deadline = long.MaxValue;
            foreach (var client in _clients)
            {
                if (client.Merged) continue;
                deadline = Math.Min(deadline, client.Connection.NextDeadline);
                // A suspended client ends when its resume window passes.
                if (WaitsSuspended(client)) deadline = Math.Min(deadline, client.SuspendedAt + client.Connection.ResumeWindow);
            }

            foreach (var feed in _leases) deadline = Math.Min(deadline, feed.Leases.NextDeadline);
            return deadline;
        }
    }

    /// <summary>Gets the connection of a client.</summary>
    /// <param name="client">The end-local client id.</param>
    /// <returns>The server connection of the client.</returns>
    /// <exception cref="ArgumentException">No client has the id.</exception>
    public GesNetworkConnection Connection(int client) => Find(client).Connection;

    /// <summary>
    /// Gets the address of a client's transport (specs/Network.md#client-addresses), from its
    /// <see cref="GesNetworkEndEventKind.Connecting"/> event until the handler of its
    /// <see cref="GesNetworkEndEventKind.ClientDisconnected"/> event returns: after a resumption that of the new transport, and
    /// while the client is suspended the last one. GES only hands it to the application and writes it nowhere.
    /// </summary>
    /// <param name="client">The end-local client id.</param>
    /// <returns>The address with its port, or null when the transport has none, such as in process.</returns>
    /// <exception cref="ArgumentException">No client has the id.</exception>
    public GesNetworkAddress? RemoteAddress(int client) => Find(client).RemoteAddress;

    /// <summary>
    /// Gets the listener an owner host registers with <see cref="GesHostBuilder.WithStoreListener"/> for each store the
    /// server owns: it pushes each commit's or report's changes to all clients in one round, as each client's
    /// <see cref="GesNetworkConnection.StoreListener"/> would push what that client's store subscriptions cover, but resolving,
    /// checking, encoding and hashing each changed entry once for the clients whose resolve calls see the same inputs
    /// (specs/Network.md#push-work).
    /// </summary>
    public IGesStoreListener StoreListener => _storeListener ??= new ClientsListener(this);

    private ClientsListener? _storeListener;

    // The owner entry tables and push rounds all clients' connections share, and the connections of a round.
    private readonly GesNetworkOwnerShare _share = new();
    private readonly List<GesNetworkConnection> _pushConnections = [];

    // The published states all clients' connections share, which are encoded once per state and base.
    private GesNetworkStateShare _states = new(true);

    internal GesNetworkStateShare States => _states;

    // Off, each connection encodes for itself, as the tests compare; set before the first client.
    internal bool SharesStates
    {
        init => _states = new GesNetworkStateShare(value);
    }

    // Hands store changes to the connections of all clients at once; one a push closes leaves the end at the next poll.
    private sealed class ClientsListener(GesNetworkServerEnd end) : IGesStoreListener
    {
        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
        {
            // One shared push round for all clients (specs/Network.md#push-work).
            // A resolver that commits a change during a round starts a round with a list of its own.
            var connections = end._pushConnections.Count == 0 ? end._pushConnections : [];
            foreach (var client in end._clients)
                if (!client.Merged) connections.Add(client.Connection);
            try
            {
                GesNetworkConnection.PushRound(connections, typeName, created, changed, removed);
            }
            finally
            {
                connections.Clear();
            }

            end._transmitDue = true;
            if (removed is { Count: > 0 })
                foreach (var feed in end._leases) feed.RootChanged(typeName, removed);
        }
    }

    // The leases the end enforces on every client; replaced as a whole, so that a callback may add some.
    private GesNetworkLeaseFeed[] _leases = [];

    /// <summary>
    /// Enforces leases on every client (specs/Network.md#leases): the end serves the lease type's store, when the network lists
    /// it, in place of a call of <see cref="GesNetworkConnection.Own"/>, opens one session per client when it connects, keeps it
    /// while the client is suspended and resumed, closes it when the client leaves, releases its leases when its party values
    /// change, decides the clients' requests for leases, pushes every lease that begins or ends, refuses a change request against
    /// another session's lease with <see cref="GesTransactionReason.Leased"/>, and calls <see cref="GesLeases.Advance"/> in each
    /// poll. <see cref="StoreListener"/> passes the removed entries of the leased type on. Clients connected already get a session at once.
    /// </summary>
    /// <param name="leases">The leases, with the clock of the end; they serve until the end is disposed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="leases"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The server owns no store of the leased type, the end has leases of the type or a client's connection has another source for
    /// its store already, or the network declares the type differently; nothing changes.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The end is disposed.</exception>
    public void AddLeases(GesLeases leases)
    {
        if (leases is null) throw new ArgumentNullException(nameof(leases));
        if (_disposed) throw new ObjectDisposedException(GetType().Name);
        if (Array.Exists(_leases, feed => feed.Leases.Type.Name == leases.Type.Name)) throw new ArgumentException($"The leases of '@{leases.Type.Name}' are in use already.", nameof(leases));
        _check.RequireLeases(leases);
        foreach (var client in _clients)
            if (!client.Merged) client.Connection.RequireLeases(leases);
        var added = new GesNetworkLeaseFeed(leases, StoreListener, _share);
        _leases = [.. _leases, added];
        foreach (var client in _clients.ToArray())
            if (!client.Merged) client.Connection.AddLeases(added, 0);
        After(GesNetworkSendStatus.Queued);
    }

    /// <summary>Gets the session of a client in the leases of a type, for <see cref="GesLeases.MayChange"/>, <see cref="GesLeases.Check"/> and the like.</summary>
    /// <param name="client">The end-local client id.</param>
    /// <param name="type">The lease type.</param>
    /// <returns>The number of the session; 0 before the client is connected, once it closed and without leases of the type.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">No client has the id.</exception>
    public long LeaseSession(int client, GesHandleType type) => Find(client).Connection.LeaseSession(type);

    /// <summary>
    /// Publishes a state on a topic the server publishes to every subscribed client. In an open tick a latest state is
    /// a member of it. The end keeps the state as the topic's last one; for a reliable topic each client whose
    /// subscription starts later receives it (<see cref="Subscribe"/>), until <see cref="Unpublish"/>.
    /// </summary>
    /// <param name="route">The route index of a <c>publishes</c> route of the server.</param>
    /// <param name="payload">The full record of the topic's schema; it is copied.</param>
    /// <returns>
    /// <see cref="GesNetworkSendStatus.Queued"/>; <see cref="GesNetworkSendStatus.MessageTooLarge"/> when the payload
    /// exceeds the limit of some client, and then no client receives it; <see cref="GesNetworkSendStatus.QueueFull"/>
    /// when the queue of some client is full and the others received it; or the status of an invalid route or payload. Clients that are not connected or not subscribed
    /// are skipped.
    /// </returns>
    public GesNetworkSendStatus Publish(int route, ReadOnlySpan<byte> payload)
    {
        var status = _check.Check(route, payload.Length, publish: true);
        if (status != GesNetworkSendStatus.Queued) return status;
        GesNetworkConnection.Keep(ref _kept[route], payload);
        _keptLengths[route] = payload.Length;
        _hasKept[route] = true;
        if (_tickOpen && _check.IsLatest(route)) _members[route] = true;

        GesNetworkTopicState? state = null;
        foreach (var client in _clients)
        {
            if (client.Merged) continue;
            // An acceptor may bind its connections to a network of its own.
            if (!ReferenceEquals(client.Connection.Network, _network)) status = Merge(status, client.Connection.Publish(route, payload));
            else status = Merge(status, client.Connection.Publish(route, payload, ref state));
        }

        if (state is not null) _states.Release(state);
        return After(status);
    }

    /// <summary>Sends a payload on a route the server sends to every connected client.</summary>
    /// <param name="route">The route index of a <c>sends</c> route of the server.</param>
    /// <param name="payload">The encoded root value; it is copied.</param>
    /// <returns>As <see cref="Publish"/>.</returns>
    public GesNetworkSendStatus Send(int route, ReadOnlySpan<byte> payload)
    {
        var status = _check.Check(route, payload.Length, publish: false);
        if (status != GesNetworkSendStatus.Queued) return status;
        // A transfer limit differs per client; a transfer some client rejects goes to none of them.
        if (_check.IsBulk(route))
        {
            foreach (var client in _clients)
                if (!client.Merged && client.Connection.RejectsTransfer(route, payload.Length)) return GesNetworkSendStatus.MessageTooLarge;
        }

        foreach (var client in _clients)
        {
            if (!client.Merged) status = Merge(status, client.Connection.Send(route, payload));
        }

        return After(status);
    }

    // The status of a send to every client: messageTooLarge when the payload exceeds the limit of some client, else
    // queueFull when the queue of some client is full; clients that are not connected or not subscribed are skipped.
    private static GesNetworkSendStatus Merge(GesNetworkSendStatus status, GesNetworkSendStatus client) => client switch
    {
        GesNetworkSendStatus.MessageTooLarge => client,
        GesNetworkSendStatus.QueueFull when status == GesNetworkSendStatus.Queued => client,
        _ => status,
    };

    /// <summary>Sends a payload on a route the server sends to one client.</summary>
    /// <param name="route">The route index of a <c>sends</c> route of the server.</param>
    /// <param name="payload">The encoded root value; it is copied.</param>
    /// <param name="client">The end-local client id.</param>
    /// <returns>The send status of the client's connection.</returns>
    /// <exception cref="ArgumentException">No client has the id.</exception>
    public GesNetworkSendStatus Send(int route, ReadOnlySpan<byte> payload, int client) => After(Find(client).Connection.Send(route, payload));

    /// <summary>Opens a tick on every client, as <see cref="GesNetworkConnection.BeginTick"/>; a client connected during it joins it.</summary>
    /// <exception cref="InvalidOperationException">A tick is open already.</exception>
    public void BeginTick()
    {
        if (_tickOpen) throw new InvalidOperationException("A tick is open already.");
        _tickOpen = true;
        foreach (var client in _clients)
            if (!client.Merged && client.Connection.State == GesNetworkState.Connected) client.Connection.BeginTick();
    }

    /// <summary>
    /// Makes a latest topic a member of the open tick with its last published state: a client that has received the
    /// state names it, a subscribed client that has not receives it.
    /// </summary>
    /// <param name="route">The route index of a latest topic the server publishes.</param>
    /// <exception cref="InvalidOperationException">No tick is open, or the topic has no published state.</exception>
    /// <exception cref="ArgumentException">The route is no latest topic the server publishes.</exception>
    public void Include(int route)
    {
        if (!_tickOpen) throw new InvalidOperationException("No tick is open.");
        if (!_check.IsLocalLatestTopic(route)) throw new ArgumentException("The route is no latest topic this side publishes.", nameof(route));
        if (!_hasKept[route]) throw new InvalidOperationException("The topic has no published state.");
        _members[route] = true;
        foreach (var client in _clients)
            if (!client.Merged && client.Connection.TickOpen) IncludeKept(client.Connection, route);
    }

    /// <summary>Closes the open tick on every client.</summary>
    /// <returns><see cref="GesNetworkSendStatus.Queued"/>.</returns>
    /// <exception cref="InvalidOperationException">No tick is open.</exception>
    public GesNetworkSendStatus EndTick()
    {
        if (!_tickOpen) throw new InvalidOperationException("No tick is open.");
        _tickOpen = false;
        Array.Clear(_members, 0, _members.Length);
        foreach (var client in _clients)
            if (!client.Merged && client.Connection.TickOpen) client.Connection.EndTick();
        return After(GesNetworkSendStatus.Queued);
    }

    /// <summary>
    /// Subscribes a client to a topic the server publishes. When the subscription of a connected client starts, a
    /// reliable topic's last published state is published to it at once, after the reliable messages queued to it
    /// before; a client subscribed before it connects receives it when it connects. A latest topic sends nothing.
    /// Does nothing when the client is subscribed.
    /// </summary>
    /// <param name="client">The end-local client id.</param>
    /// <param name="route">The route index of a topic the server publishes.</param>
    /// <exception cref="ArgumentException">No client has the id, or the route is no topic the server publishes.</exception>
    public void Subscribe(int client, int route)
    {
        var found = Find(client);
        var connection = found.Connection;
        var subscribed = connection.IsSubscribed(route);
        connection.Subscribe(route);
        if (!subscribed && found.Joined) Replay(connection, route);
        After(GesNetworkSendStatus.Queued);
    }

    /// <summary>
    /// Forgets the last published state of a reliable topic, so that a subscription that starts later receives nothing
    /// until the next <see cref="Publish"/>. Sends nothing: clients that received the state keep it. Does nothing when
    /// the topic has no published state.
    /// </summary>
    /// <param name="route">The route index of a reliable topic the server publishes.</param>
    /// <exception cref="ArgumentException">The route is no reliable topic the server publishes.</exception>
    public void Unpublish(int route)
    {
        if (_check.Check(route, 0, publish: true) == GesNetworkSendStatus.InvalidRoute || _check.IsLatest(route))
            throw new ArgumentException("The route is no reliable topic this side publishes.", nameof(route));
        _hasKept[route] = false;
        _kept[route] = null;
        _keptLengths[route] = 0;
    }

    /// <summary>Unsubscribes a client from a topic the server publishes, as <see cref="GesNetworkConnection.Unsubscribe"/>.</summary>
    /// <param name="client">The end-local client id.</param>
    /// <param name="route">The route index of a topic the server publishes.</param>
    /// <exception cref="ArgumentException">No client has the id, or the route is no topic the server publishes.</exception>
    public void Unsubscribe(int client, int route) => Find(client).Connection.Unsubscribe(route);

    /// <summary>
    /// Sets all party values of a client, as <see cref="GesNetworkConnection.SetParty"/>: the visibility rules and resolvers
    /// of the stores the server owns read them, and a change re-tests every owned store and pushes what it shows or hides to
    /// that client before any message sent after the call. GES authenticates no party: the embedding sets the values after its login and must clear them at logout
    /// itself, for example with <c>SetParty(client, default)</c> (specs/Network.md#party-values).
    /// </summary>
    /// <param name="client">The end-local client id.</param>
    /// <param name="values">A Map or Record keyed by party values of the network, or Nothing to clear all.</param>
    /// <exception cref="ArgumentException">No client has the id, or the values do not fit the network's party values.</exception>
    /// <exception cref="InvalidOperationException">The call comes from inside a resolver the client's connection runs.</exception>
    public void SetParty(int client, GesValue values)
    {
        Find(client).Connection.SetParty(values);
        After(GesNetworkSendStatus.Queued);
    }

    /// <summary>Refuses a client during its <see cref="GesNetworkEndEventKind.Connecting"/> event.</summary>
    /// <param name="client">The end-local client id.</param>
    /// <param name="detail">The detail sent to the client.</param>
    /// <exception cref="ArgumentException">No client has the id.</exception>
    /// <exception cref="InvalidOperationException">The client is not connecting.</exception>
    public void Refuse(int client, string detail)
    {
        Find(client).Connection.Refuse(detail);
        After(GesNetworkSendStatus.Queued);
    }

    /// <summary>
    /// Resumes the session of a suspended or connected client during the <see cref="GesNetworkEndEventKind.Connecting"/> event
    /// of a client whose hello presented that session's resume key (specs/Network.md#resuming). Call it after checking the
    /// token as for any client. The connecting client leaves the end silently and its transport carries the previous
    /// client's session: the end reports <see cref="GesNetworkEndEventKind.ClientResumed"/> for the previous client once the
    /// client's first data packet arrives, and both sides send again what the other lacks. A transport of a still connected
    /// previous client ends without a close packet. When the hello's received counts lie outside what the session holds, the
    /// connecting client closes with <c>network.malformed</c> and the previous client with <c>network.notResumed</c>.
    /// </summary>
    /// <param name="client">The end-local id of the connecting client.</param>
    /// <param name="previous">The client the event's <see cref="GesNetworkEndEvent.Previous"/> names.</param>
    /// <exception cref="ArgumentException">No client has the id, or <paramref name="previous"/> is not the event's previous client.</exception>
    /// <exception cref="InvalidOperationException">The client is not connecting.</exception>
    public void Resume(int client, int previous)
    {
        var found = Find(client);
        if (!found.Connecting || found.Connection.State != GesNetworkState.AwaitAccept) throw new InvalidOperationException("The client is not connecting.");
        if (previous < 0 || previous != found.Previous) throw new ArgumentException("The client's hello presented no resume key of that client.", nameof(previous));
        var resumed = Find(previous);
        found.Previous = -1;
        var shell = found.Connection;
        if (!resumed.Connection.AcceptsCounts(shell.PresentedReliable, shell.PresentedTransfer))
        {
            shell.CloseWith(GesNetworkCodes.Malformed);
            EndPrevious(resumed);
            return;
        }

        // The old transport ends first, so that its end reaches the session before it moves to the new one.
        if (resumed.Link is { } old)
        {
            resumed.Link = null;
            old.Dispose();
        }

        resumed.Connection.Adopt(shell, Math.Max(_clock.ElapsedMicroseconds, shell.Now));
        resumed.Link = found.Link;
        resumed.RemoteAddress = found.RemoteAddress;
        resumed.Resuming = true;
        found.Link = null;
        found.Merged = true;
        _byId.Remove(found.Id);
        After(GesNetworkSendStatus.Queued);
    }

    /// <summary>Closes the connection of a client; it leaves the end with its disconnect event. Does nothing once closed.</summary>
    /// <param name="client">The end-local client id.</param>
    /// <param name="detail">The detail sent to the client.</param>
    /// <exception cref="ArgumentException">No client has the id.</exception>
    public void Close(int client, string detail)
    {
        Find(client).Connection.Close(detail);
        After(GesNetworkSendStatus.Queued);
    }

    /// <summary>
    /// Closes the connections of all clients. This only queues the close packets, which the next poll sends: poll once more
    /// before disposing the end.
    /// </summary>
    /// <param name="detail">The detail sent to the clients.</param>
    public void Close(string detail) => Close(detail, reconnect: false);

    /// <summary>
    /// Closes the connections of all clients; with <paramref name="reconnect"/> it closes them with <c>network.restarting</c>
    /// instead of <c>network.closed</c>, so that client ends with a reconnect policy connect again
    /// (specs/Network.md#reconnecting), for example to a restarted server. The next poll sends the close packets, as with
    /// <see cref="Close(string)"/>.
    /// </summary>
    /// <param name="detail">The detail sent to the clients.</param>
    /// <param name="reconnect">Whether the clients should connect again.</param>
    public void Close(string detail, bool reconnect)
    {
        foreach (var client in _clients)
            if (!client.Merged) client.Connection.Close(detail, reconnect);

        After(GesNetworkSendStatus.Queued);
    }

    /// <summary>
    /// Accepts every waiting client, passes received packets to every connection, hands every event to the handler and
    /// transmits every due packet. A connecting client is accepted after its event unless the handler accepted or
    /// refused it, also when the handler throws; after the handler closes or refuses a client, that client's remaining
    /// events up to its disconnect are skipped, and a closed client leaves the end after its event. Never blocks and
    /// never calls the handler outside this call.
    /// </summary>
    /// <typeparam name="THandler">The handler type; a struct handler is called without allocating.</typeparam>
    /// <param name="handler">The handler of the events.</param>
    /// <exception cref="ObjectDisposedException">The end is disposed.</exception>
    /// <exception cref="InvalidOperationException">The handler polls the end again.</exception>
    public void Poll<THandler>(ref THandler handler) where THandler : IGesNetworkEndHandler => PollCore(ref handler, report: true);

    /// <summary>
    /// Polls the end as <see cref="Poll{THandler}"/> does and hands the handler each message decoded, for code that serves any
    /// network without generated types (specs/Network.md#decoded-messages). The events and their order are the same. A message
    /// whose bytes do not decode as its route's root closes that client with the detail <c>undecodable Root</c>
    /// (<c>undecodable :Root</c> for a schema) and never reaches the handler. Decoding allocates for every message.
    /// </summary>
    /// <typeparam name="THandler">The handler type.</typeparam>
    /// <param name="handler">The handler of the events and values.</param>
    /// <exception cref="ObjectDisposedException">The end is disposed.</exception>
    /// <exception cref="InvalidOperationException">The handler polls the end again.</exception>
    public void PollValues<THandler>(ref THandler handler) where THandler : IGesNetworkValueHandler
    {
        var adapter = new ValueAdapter<THandler>(this, handler);
        try
        {
            PollCore(ref adapter, report: true);
        }
        finally
        {
            handler = adapter.Handler;
        }
    }

    // Decodes the messages of a poll for a value handler.
    private struct ValueAdapter<THandler>(GesNetworkServerEnd end, THandler handler) : IGesNetworkEndHandler where THandler : IGesNetworkValueHandler
    {
        internal THandler Handler = handler;

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            var value = default(GesValue);
            if (networkEvent.Kind == GesNetworkEndEventKind.Message)
            {
                try
                {
                    value = GesSchemaValues.Decode(end._network.Roots[networkEvent.Route], networkEvent.Payload).Value;
                }
                catch (GesWireException)
                {
                    // As the generated typed ends close it; the route spells a schema with a colon.
                    var root = end._network.Network.Routes[networkEvent.Route].Root;
                    end.Close(networkEvent.Client, (root.Kind == GesSchemaKind.Schema ? "undecodable :" : "undecodable ") + root.Name);
                    return;
                }
            }

            Handler.Handle(networkEvent, value);
        }
    }

    internal void PollCore<THandler>(ref THandler handler, bool report) where THandler : IGesNetworkEndHandler
    {
        if (_disposed) throw new ObjectDisposedException(GetType().Name);
        if (_polling) throw new InvalidOperationException("The end is polled already.");
        _polling = true;
        _transmitDue = true;
        try
        {
            foreach (var feed in _leases) feed.Leases.Advance();
            var now = _clock.ElapsedMicroseconds;
            while (_acceptor.Accept(now) is { } link)
            {
                var client = new Client(_nextId++, link);
                client.Connection.KeySource = _keys;
                client.Connection.OwnerShare = _share;
                if (ReferenceEquals(client.Connection.Network, _network)) client.Connection.ShareStates(_states);
                foreach (var feed in _leases) client.Connection.AddLeases(feed, 0);
                _clients.Add(client);
                _byId.Add(client.Id, client);
                _states.Fit(_clients.Count, false);
            }

            // A suspended client whose resume window passed ends; its disconnect is reported below.
            foreach (var client in _clients)
                if (WaitsSuspended(client) && now - client.SuspendedAt >= client.Connection.ResumeWindow) client.Connection.Expire(GesNetworkCodes.NotResumed);

            var received = false;
            if (report)
            {
                foreach (var (id, connectedKind) in _reportConnected)
                {
                    if (!_byId.TryGetValue(id, out var client)) continue;
                    var open = client.Connection.State != GesNetworkState.Closed;
                    handler.Handle(new GesNetworkEndEvent(connectedKind, id, client.Connection.Security, client.RemoteAddress));
                    client.Skipping = open && client.Connection.State == GesNetworkState.Closed;
                }

                _reportConnected.Clear();
            }

            // Clients that join during the poll wait for the next one; a client that leaves is removed after its events.
            var count = _clients.Count;
            for (var index = 0; index < count; index++)
            {
                var client = _clients[index];
                if (client.Merged) continue;
                client.Link?.Receive(Math.Max(now, client.Connection.Now));
                Drain(client, ref handler, report, now, ref received);
            }

            // Clients that a later client's hello or the bound on suspended clients ended report their disconnect too.
            for (var index = 0; index < count; index++)
            {
                var client = _clients[index];
                if (!client.Ended) continue;
                client.Ended = false;
                Drain(client, ref handler, report, now, ref received);
            }

            var left = false;
            for (var index = _clients.Count - 1; index >= 0; index--)
            {
                var client = _clients[index];
                if (!client.Left && !client.Merged) continue;
                _clients.RemoveAt(index);
                left = true;
                if (client.Merged) continue;
                _byId.Remove(client.Id);
                client.Link?.Transmit();
                client.Link?.Dispose();
            }

            if (left) _states.Fit(_clients.Count, true);
            if (received) handler.Handle(new GesNetworkEndEvent(GesNetworkEndEventKind.Received, -1, GesNetworkSecurity.None));
            foreach (var client in _clients) client.Link?.Transmit();
            _transmitDue = false;
        }
        finally
        {
            _polling = false;
        }

        Pair?.Exchange();
    }

    /// <summary>Releases every client's transport once the packets already handed to it have left, and the acceptor, and ends the clients' store subscriptions and lease sessions.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var feed in _leases) feed.Stop();
        foreach (var client in _clients)
        {
            client.Connection.ReleaseOwner();
            client.Link?.Dispose();
        }

        _clients.Clear();
        _byId.Clear();
        _acceptor.Dispose();
    }

    // Hands a client's events to the handler. After the handler closed or refused the connection, its remaining events up to
    // the disconnect are skipped, also after the ClientConnected event that a synchronous pair reports late. A client whose
    // transport ended with a resume key is suspended: the end releases its transport and reports it once.
    private void Drain<THandler>(Client client, ref THandler handler, bool report, long now, ref bool received) where THandler : IGesNetworkEndHandler
    {
        var connection = client.Connection;
        var skipping = client.Skipping;
        client.Skipping = false;
        while (true)
        {
            for (var next = connection.NextEvent(); next.Kind != GesNetworkEventKind.None; next = connection.NextEvent())
            {
                if (skipping && next.Kind != GesNetworkEventKind.Closed) continue;
                var kind = GesNetworkEnds.Kind(next.Kind, client: false);
                if (kind == GesNetworkEndEventKind.ClientConnected)
                {
                    if (client.Resuming)
                    {
                        kind = GesNetworkEndEventKind.ClientResumed;
                        client.Resuming = false;
                        client.Reported = false;
                        JoinTick(connection);
                    }
                    else
                    {
                        Join(client);
                    }
                }
                else if (kind == GesNetworkEndEventKind.ClientDisconnected)
                {
                    client.Left = true;
                }

                if (!report)
                {
                    if (kind is GesNetworkEndEventKind.ClientConnected or GesNetworkEndEventKind.ClientResumed) _reportConnected.Add((client.Id, kind));
                    // A client is accepted when no handler sees its request.
                    else if (kind == GesNetworkEndEventKind.Connecting && connection.State == GesNetworkState.AwaitAccept) connection.Accept();
                    continue;
                }

                if (kind == GesNetworkEndEventKind.Connecting)
                {
                    var previous = FindPrevious(client);
                    client.Previous = previous;
                    client.Connecting = true;
                    try
                    {
                        handler.Handle(new GesNetworkEndEvent(kind, client.Id, next, GesNetworkSecurity.None, previous: previous, remoteAddress: client.RemoteAddress));
                    }
                    finally
                    {
                        client.Connecting = false;
                        // A client the handler neither accepted, refused nor resumed is accepted, also when the handler throws.
                        if (!client.Merged && connection.State == GesNetworkState.AwaitAccept) connection.Accept();
                        // A hello that presented a key and was not resumed consumes it: the previous client ends.
                        if (client.Previous >= 0 && _byId.TryGetValue(client.Previous, out var ended)) EndPrevious(ended);
                        client.Previous = -1;
                    }

                    if (client.Merged) return;
                    skipping = connection.State == GesNetworkState.Closed;
                    continue;
                }

                received |= kind is GesNetworkEndEventKind.Message or GesNetworkEndEventKind.Tick;
                var connected = kind is GesNetworkEndEventKind.ClientConnected or GesNetworkEndEventKind.ClientResumed;
                var open = connection.State != GesNetworkState.Closed;
                handler.Handle(new GesNetworkEndEvent(kind, client.Id, next, connected ? connection.Security : GesNetworkSecurity.None, remoteAddress: connected ? client.RemoteAddress : null));
                skipping = open && connection.State == GesNetworkState.Closed;
            }

            if (!report || connection.State != GesNetworkState.Suspended || !connection.Detached || client.Link is null) return;
            client.Link.Dispose();
            client.Link = null;
            if (client.Reported) continue;
            client.Reported = true;
            client.SuspendedAt = now;
            client.Suspension = _suspensions++;
            var stillOpen = connection.State != GesNetworkState.Closed;
            handler.Handle(new GesNetworkEndEvent(GesNetworkEndEventKind.ClientSuspended, GesNetworkSecurity.None, connection.DropCode, connection.DropDetail, connection.DropByPeer, 0, 0, false, client.Id));
            skipping = stillOpen && connection.State == GesNetworkState.Closed;
            LimitSuspended();
        }
    }

    // Whether a client is suspended without a transport and waits for its resumption or the end of its window.
    private static bool WaitsSuspended(Client client) =>
        client.Reported && client.Connection.State == GesNetworkState.Suspended && client.Connection.Detached;

    // Beyond the bound, the client suspended longest ends with network.notResumed.
    private void LimitSuspended()
    {
        while (true)
        {
            Client? oldest = null;
            var waiting = 0;
            foreach (var client in _clients)
            {
                if (client.Merged || !WaitsSuspended(client)) continue;
                waiting++;
                if (oldest is null || client.Suspension < oldest.Suspension) oldest = client;
            }

            if (waiting <= _maxSuspended || oldest is null) return;
            oldest.Connection.Expire(GesNetworkCodes.NotResumed);
            oldest.Ended = true;
        }
    }

    // The suspended or connected client whose resume key the client's hello presented, at no lower security than the
    // session it resumes; -1 without one. Every candidate's key is compared, in constant time each.
    private int FindPrevious(Client client)
    {
        var connection = client.Connection;
        if (connection.PresentedKey is not { } key) return -1;
        var found = -1;
        foreach (var other in _clients)
        {
            if (other == client || other.Merged || other.Left) continue;
            var candidate = other.Connection;
            if (candidate.ResumeWindow == 0 || candidate.State is not (GesNetworkState.Suspended or GesNetworkState.Connected)) continue;
            if (candidate.MatchesKey(key) && found < 0 && (candidate.Security == GesNetworkSecurity.None || connection.Encrypted)) found = other.Id;
        }

        return found;
    }

    // Ends the client whose key a hello presented that was not resumed, with network.notResumed: a suspended one without a
    // packet, a connected one with a close packet over its old transport.
    private static void EndPrevious(Client client)
    {
        var connection = client.Connection;
        if (connection.State == GesNetworkState.Suspended) connection.Expire(GesNetworkCodes.NotResumed);
        else if (connection.State == GesNetworkState.Connected) connection.CloseWith(GesNetworkCodes.NotResumed);
        client.Ended = true;
    }

    // Prepares a client that just connected: its subscriptions, the last states of its reliable topics and the open tick
    // with the members so far.
    private void Join(Client client)
    {
        var connection = client.Connection;
        client.Joined = true;
        for (var route = 0; route < _check.RouteCount; route++)
        {
            if (_check.Check(route, 0, publish: true) == GesNetworkSendStatus.InvalidRoute) continue;
            if (_subscribeAll) connection.Subscribe(route);
            if (connection.IsSubscribed(route)) Replay(connection, route);
        }

        JoinTick(connection);
    }

    // A client connected or resumed during an open tick joins it with the members so far.
    private void JoinTick(GesNetworkConnection connection)
    {
        if (!_tickOpen || connection.TickOpen) return;
        connection.BeginTick();
        for (var route = 0; route < _members.Length; route++)
            if (_members[route]) IncludeKept(connection, route);
    }

    // A connection whose last state of the topic is the kept one names it; another one, which missed a later publish
    // while it was not subscribed, receives the kept state.
    private void IncludeKept(GesNetworkConnection connection, int route)
    {
        var kept = _kept[route].AsSpan(0, _keptLengths[route]);
        if (connection.LastIs(route, kept)) connection.Include(route);
        else if (connection.IsSubscribed(route)) connection.Publish(route, kept);
    }

    // Publishes a reliable topic's last state to a client whose subscription starts; a replay that does not fit the
    // client's send queue closes its connection, so that the client never misses the state silently.
    private void Replay(GesNetworkConnection connection, int route)
    {
        if (!_hasKept[route] || _check.IsLatest(route) || !connection.Live) return;
        if (connection.Publish(route, _kept[route].AsSpan(0, _keptLengths[route])) == GesNetworkSendStatus.QueueFull) connection.CloseWith(GesNetworkCodes.QueueFull);
    }

    private Client Find(int client) =>
        _byId.TryGetValue(client, out var found) ? found : throw new ArgumentException("No client has the id.", nameof(client));

    // Lets a synchronous pair deliver what a send outside a poll produced; another link transmits it with the next
    // poll, which the next deadline brings forward.
    private GesNetworkSendStatus After(GesNetworkSendStatus status)
    {
        if (_polling) return status;
        if (Pair is null) _transmitDue = true;
        else Pair.Exchange();
        return status;
    }

    private sealed class Client(int id, IGesNetworkLink link)
    {
        internal readonly int Id = id;
        internal readonly GesNetworkConnection Connection = link.Connection;

        // The client's transport; none while it is suspended, and none once a resumption moved it to the previous client.
        internal IGesNetworkLink? Link = link;

        // The address of the transport, also after the client lost it.
        internal GesNetworkAddress? RemoteAddress = link.RemoteAddress;
        internal bool Left;

        // Resuming (specs/Network.md#resuming): the end reported the client suspended, at the time and in the order; the
        // host resumed it and the next connected event reports it resumed; its transport moved to a previous client, and it
        // leaves silently; it is in its connecting event, whose hello presented the previous client's key; it ended outside
        // its own turn and reports its disconnect later in the poll.
        internal bool Reported;
        internal long SuspendedAt;
        internal long Suspension;
        internal bool Resuming;
        internal bool Merged;
        internal bool Connecting;
        internal int Previous = -1;
        internal bool Ended;

        // The end took the client's connected event: a subscription that starts from now on replays at once.
        internal bool Joined;

        // The handler closed the connection while it handled the late ClientConnected event.
        internal bool Skipping;
    }
}
