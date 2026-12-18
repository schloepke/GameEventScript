// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

/// <summary>The side a network route starts from.</summary>
public enum GesNetworkSide
{
    /// <summary>The route goes from the client to the server.</summary>
    Client,

    /// <summary>The route goes from the server to the client.</summary>
    Server
}

/// <summary>How a network route carries its root.</summary>
public enum GesNetworkVerb
{
    /// <summary>The route sends single values of a schema, a message or a message set.</summary>
    Sends,

    /// <summary>The route publishes the states of a schema, a topic.</summary>
    Publishes
}

/// <summary>The delivery class of a network route.</summary>
public enum GesNetworkClass
{
    /// <summary>Every message arrives once, in order.</summary>
    Reliable,

    /// <summary>Only the newest message counts; an older one may be dropped.</summary>
    Latest,

    /// <summary>Reliable, in order, and sent only when no other message waits.</summary>
    Bulk
}

/// <summary>One route of a network. Immutable.</summary>
public sealed class GesNetworkRoute
{
    internal GesNetworkRoute(int index, GesNetworkSide side, GesNetworkVerb verb, GesSchema root, GesNetworkClass deliveryClass, long rateMicroseconds)
    {
        Index = index;
        Side = side;
        Verb = verb;
        Root = root;
        DeliveryClass = deliveryClass;
        RateMicroseconds = rateMicroseconds;
    }

    /// <summary>Gets the route's position in its network, counting from 0.</summary>
    public int Index { get; }

    /// <summary>Gets the route's channel on the wire, its index plus 1.</summary>
    public int Channel => Index + 1;

    /// <summary>Gets the side the route starts from.</summary>
    public GesNetworkSide Side { get; }

    /// <summary>Gets whether the route sends or publishes.</summary>
    public GesNetworkVerb Verb { get; }

    /// <summary>Gets the schema, message or message set the route carries.</summary>
    public GesSchema Root { get; }

    /// <summary>Gets the delivery class.</summary>
    public GesNetworkClass DeliveryClass { get; }

    /// <summary>Gets the shortest interval between two updates of a topic in microseconds, rounded up; 0 without a rate.</summary>
    public long RateMicroseconds { get; }
}

/// <summary>An <c>owns</c> route of a network: the side that owns the objects of a handle type. Immutable.</summary>
public sealed class GesNetworkOwner
{
    internal GesNetworkOwner(GesNetworkSide side, GesHandleType handle, GesSchema? projection, bool sendsState, bool acceptsChanges, GesResolvedComputed? visibility = null,
        int visibilityOffset = 0)
    {
        Visibility = visibility;
        VisibilityOffset = visibilityOffset;
        Side = side;
        Handle = handle;
        Projection = projection;
        SendsState = sendsState;
        AcceptsChanges = acceptsChanges;
    }

    /// <summary>Gets the side that owns the objects and can resolve their handles.</summary>
    public GesNetworkSide Side { get; }

    /// <summary>Gets the owned handle type, which is never attached to a root.</summary>
    public GesHandleType Handle { get; }

    /// <summary>Gets the projection of <c>owns @Unit as :UnitPublic</c>, the only view of the state the other side reads;
    /// null when it reads the full state.</summary>
    public GesSchema? Projection { get; }

    /// <summary>Gets whether the route is written <c>sending state</c>: the owner sends the state the other side reads with
    /// each handle instead of leaving it to a resolve.</summary>
    public bool SendsState { get; }

    /// <summary>Gets whether the route is written <c>accepting changes from</c> the other side: the owner takes change
    /// requests to the type from it (specs/HostRuntime.md#change-requests); without it, it rejects them with
    /// <see cref="GesTransactionReason.NoRight"/>.</summary>
    public bool AcceptsChanges { get; }

    // The checked rule of `visible where rule` (specs/Network.md#visibility-rules) and where `visible` starts; null without one.
    internal GesResolvedComputed? Visibility { get; }

    internal int VisibilityOffset { get; }
}

// A party value of a network (specs/Network.md#party-values): its name and type, a handle type, a Boolean, a closed Tag or a
// number.
internal sealed class GesResolvedParty
{
    internal string Name { get; init; } = "";

    internal GesResolvedType Type { get; init; } = null!;

    internal int Offset { get; init; }
}

/// <summary>A network declaration: the routes of one client–server pair. Immutable; it can be bound any number of times.</summary>
public sealed class GesNetwork
{
    internal GesNetwork(string name, GesNetworkRoute[] routes, GesNetworkOwner[] owners, GesHandleType[] subscriptions, GesResolvedParty[] parties)
    {
        Parties = parties;
        Name = name;
        Routes = new GesReadOnlyArray<GesNetworkRoute>(routes);
        Owners = new GesReadOnlyArray<GesNetworkOwner>(owners);
        Subscriptions = new GesReadOnlyArray<GesHandleType>(subscriptions);
    }

    /// <summary>Gets the declared name without the leading <c>:</c>.</summary>
    public string Name { get; }

    /// <summary>Gets the routes in declared order; a route's position is its index.</summary>
    public GesReadOnlyArray<GesNetworkRoute> Routes { get; }

    /// <summary>Gets the <c>owns</c> routes in ascending scalar order of the handle type's name; they have no route index.</summary>
    public GesReadOnlyArray<GesNetworkOwner> Owners { get; }

    /// <summary>
    /// Gets the handle types of the <c>subscribes</c> routes in ascending scalar order of their names: the stores the side
    /// that does not own them subscribes to as a whole on every connection (specs/Network.md#static-subscriptions). They have
    /// no route index.
    /// </summary>
    public GesReadOnlyArray<GesHandleType> Subscriptions { get; }

    // The party values in declared order (specs/Network.md#party-values).
    internal GesResolvedParty[] Parties { get; }

    /// <summary>Binds every route root with the same parameter values.</summary>
    /// <param name="parameters">The values of the parameters the roots reach, if they reach any.</param>
    /// <returns>The immutable bound network.</returns>
    /// <exception cref="GesSchemaException">A root cannot be bound, as for <see cref="GesSchema.Bind"/>.</exception>
    public GesBoundNetwork Bind(GesSchemaParameters? parameters = null)
    {
        parameters ??= new GesSchemaParameters();
        var roots = new GesBoundSchema[Routes.Count];
        for (var index = 0; index < roots.Length; index++) roots[index] = Routes[index].Root.Bind(parameters);
        return new GesBoundNetwork(this, roots, GesNetworkStore.Collect(this, parameters));
    }
}

/// <summary>
/// The store of one handle type a network synchronizes (specs/Network.md#stores): an owned type with state, or a type attached
/// to an owned root. Its owner answers the other side's index and resolve requests on the store's channel. Immutable.
/// </summary>
public sealed class GesNetworkStore
{
    internal GesNetworkStore(int index, int channel, GesHandleType type, GesNetworkSide side, GesSchema view, GesBoundSchema boundView, bool sendsState, bool acceptsChanges,
        bool subscribed, GesResolvedComputed? visibility = null, GesResolvedParty[]? parties = null)
    {
        Visibility = visibility;
        Parties = parties ?? [];
        AcceptsChanges = acceptsChanges;
        Subscribed = subscribed;
        Index = index;
        Channel = channel;
        Type = type;
        Side = side;
        View = view;
        BoundView = boundView;
        SendsState = sendsState;
    }

    /// <summary>Gets the store's position among the network's stores, counting from 0.</summary>
    public int Index { get; }

    /// <summary>Gets the store's channel on the wire: the route count plus its index plus 1.</summary>
    public int Channel { get; }

    /// <summary>Gets the handle type whose objects the store holds.</summary>
    public GesHandleType Type { get; }

    /// <summary>Gets the side that owns the objects and answers requests.</summary>
    public GesNetworkSide Side { get; }

    /// <summary>Gets the view the other side reads: the owner's projection, or else the type's state.</summary>
    public GesSchema View { get; }

    /// <summary>Gets the view bound to the network's parameter values, the encoding of each entry.</summary>
    public GesBoundSchema BoundView { get; }

    /// <summary>Gets whether the owner sends the view state with each handle its routes carry (<c>sending state</c>).</summary>
    public bool SendsState { get; }

    /// <summary>Gets whether the owner takes change requests to the store's entries from the other side
    /// (<c>accepting changes from</c> on the route of the type or of its root).</summary>
    public bool AcceptsChanges { get; }

    /// <summary>Gets whether the side that does not own the store subscribes to it as a whole on every connection
    /// (<c>subscribes</c>, specs/Network.md#static-subscriptions).</summary>
    public bool Subscribed { get; }

    // The owner's visibility rule of the store's type and the network's party values it reads; null without a rule.
    internal GesResolvedComputed? Visibility { get; }

    internal GesResolvedParty[] Parties { get; }

    // The stores of a network: every owned type with state in the order of the owns routes, then every type with state attached
    // to an owned root that a route root, a store view or a subscribes route reaches, by name. Each view is bound with the
    // network's parameters.
    internal static GesNetworkStore[] Collect(GesNetwork network, GesSchemaParameters parameters)
    {
        var owned = new Dictionary<GesResolvedHandle, GesNetworkOwner>();
        foreach (var owner in network.Owners) owned[owner.Handle.Resolved] = owner;
        var subscribed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in network.Subscriptions) subscribed.Add(type.Name);
        var stores = new List<GesNetworkStore>();
        var routeCount = network.Routes.Count;
        foreach (var owner in network.Owners)
        {
            if (owner.Handle.Resolved.State is not { } state) continue;
            var view = owner.Projection ?? state.Public;
            stores.Add(new GesNetworkStore(stores.Count, routeCount + stores.Count + 1, owner.Handle, owner.Side, view, view.Bind(parameters), owner.SendsState, owner.AcceptsChanges,
                subscribed.Contains(owner.Handle.Name), owner.Visibility, network.Parties));
        }

        foreach (var handle in Attached(network))
        {
            var root = owned[handle.Root!];
            var view = handle.State!.Public;
            stores.Add(new GesNetworkStore(stores.Count, routeCount + stores.Count + 1, handle.Public, root.Side, view, view.Bind(parameters), root.SendsState, root.AcceptsChanges,
                subscribed.Contains(handle.Name)));
        }

        return stores.ToArray();
    }

    // The types with state attached to an owned root that a route root, a store view or a subscribes route reaches, by name: the
    // network's attached stores, which follow the owned stores.
    internal static ICollection<GesResolvedHandle> Attached(GesNetwork network)
    {
        var owned = new Dictionary<GesResolvedHandle, GesNetworkOwner>();
        foreach (var owner in network.Owners) owned[owner.Handle.Resolved] = owner;
        var declarations = new List<GesResolvedDeclaration>();
        foreach (var route in network.Routes) declarations.Add(route.Root.Declaration);
        foreach (var owner in network.Owners)
            if (owner.Handle.Resolved.State is { } state) declarations.Add(owner.Projection?.Declaration ?? state);
        var attached = new SortedDictionary<string, GesResolvedHandle>(GesText.ScalarComparer);
        foreach (var type in network.Subscriptions)
        {
            var handle = type.Resolved;
            if (handle.Attached && attached.TryAdd(handle.Name, handle)) declarations.Add(handle.State!);
        }

        var visited = new HashSet<GesResolvedDeclaration>();
        for (var next = 0; next < declarations.Count; next++)
        {
            foreach (var handle in GesNetworkReach.Handles(declarations[next], visited))
            {
                if (!handle.Attached || handle.State is null || !owned.ContainsKey(handle.Root!) || !attached.TryAdd(handle.Name, handle)) continue;
                declarations.Add(handle.State);
            }
        }

        return attached.Values;
    }
}

// The handle types a declaration reaches at any depth: through fields, union members, List and Map elements and references.
internal static class GesNetworkReach
{
    internal static List<GesResolvedHandle> Handles(GesResolvedDeclaration declaration, HashSet<GesResolvedDeclaration> visited)
    {
        var result = new List<GesResolvedHandle>();
        var pending = new Stack<GesResolvedDeclaration>();
        if (visited.Add(declaration)) pending.Push(declaration);
        var types = new Stack<GesResolvedType>();
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var member in current.Members)
                if (visited.Add(member)) pending.Push(member);
            foreach (var field in current.Fields)
                foreach (var alternative in field.Alternatives) types.Push(alternative);
            while (types.Count > 0)
            {
                var type = types.Pop();
                if (type.Handle is { } handle && !result.Contains(handle)) result.Add(handle);
                if (type.Element is { } element)
                    foreach (var alternative in element) types.Push(alternative);
                if (type.Reference is { } reference && visited.Add(reference)) pending.Push(reference);
            }
        }

        return result;
    }
}

/// <summary>A network bound to parameter values. Immutable; it can be shared between threads and connections.</summary>
public sealed class GesBoundNetwork
{
    private readonly Dictionary<string, GesNetworkStore> _storesByName = new(StringComparer.Ordinal);
    private readonly bool[] _carriesState;

    internal GesBoundNetwork(GesNetwork network, GesBoundSchema[] roots, GesNetworkStore[] stores)
    {
        Network = network;
        Roots = new GesReadOnlyArray<GesBoundSchema>(roots);
        Stores = new GesReadOnlyArray<GesNetworkStore>(stores);
        foreach (var store in stores) _storesByName[store.Type.Name] = store;
        _carriesState = new bool[roots.Length];
        for (var index = 0; index < roots.Length; index++)
        {
            var route = network.Routes[index];
            if (route.DeliveryClass == GesNetworkClass.Bulk) continue;
            foreach (var handle in GesNetworkReach.Handles(route.Root.Declaration, new HashSet<GesResolvedDeclaration>()))
                if (_storesByName.TryGetValue(handle.Name, out var store) && store.SendsState && store.Side == route.Side) _carriesState[index] = true;
        }

        CanonicalForm = Form(network, roots, stores);
        Hash = GesSchemaCanonical.Hash(CanonicalForm);
    }

    /// <summary>Gets the declaration this binding comes from.</summary>
    public GesNetwork Network { get; }

    /// <summary>Gets the bound root of each route, by route index.</summary>
    public GesReadOnlyArray<GesBoundSchema> Roots { get; }

    /// <summary>Gets the stores the network synchronizes, by store index (specs/Network.md#stores).</summary>
    public GesReadOnlyArray<GesNetworkStore> Stores { get; }

    /// <summary>Gets the canonical form the network hash runs over.</summary>
    public string CanonicalForm { get; }

    /// <summary>Gets the network hash: FNV-1a 64 over the canonical form, which the handshake compares.</summary>
    public ulong Hash { get; }

    /// <summary>Returns the store of a handle type.</summary>
    /// <param name="typeName">The handle type's name without <c>@</c>.</param>
    /// <returns>The store, or <see langword="null"/> when the network has none for the type.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> is <see langword="null"/>.</exception>
    public GesNetworkStore? FindStore(string typeName)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        return _storesByName.TryGetValue(typeName, out var store) ? store : null;
    }

    // Whether a reliable or latest route's root reaches a handle of a store its side owns and sends the state of: the walker plan of
    // `sending state` (specs/Network.md#sending-state). A bulk route never carries state.
    internal bool CarriesState(int route) => _carriesState[route];

    private static string Form(GesNetwork network, GesBoundSchema[] roots, GesNetworkStore[] stores)
    {
        var text = new StringBuilder();
        text.Append("gesn1\nnetwork ").Append(network.Name).Append('\n');
        for (var index = 0; index < roots.Length; index++)
        {
            var route = network.Routes[index];
            text.Append("route ")
                .Append(route.Side == GesNetworkSide.Client ? "client" : "server").Append(' ')
                .Append(route.Verb == GesNetworkVerb.Sends ? "sends" : "publishes").Append(' ')
                .Append(route.Root.Name).Append(' ')
                .Append(ClassName(route.DeliveryClass)).Append(' ')
                .Append(route.RateMicroseconds.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(GesSchemaCanonical.Hex(roots[index].BindingHash)).Append('\n');
        }

        // One line per party value in declared order (specs/Network.md#network-hash).
        foreach (var party in network.Parties)
        {
            text.Append("party ").Append(party.Name).Append(' ');
            GesSchemaCanonical.WritePartyType(party.Type, text);
            text.Append('\n');
        }

        foreach (var owner in network.Owners)
        {
            text.Append("owns ")
                .Append(owner.Side == GesNetworkSide.Client ? "client" : "server").Append(' ')
                .Append(owner.Handle.Name).Append(' ')
                .Append(GesSchemaCanonical.Hex(owner.Handle.Hash)).Append(' ')
                .Append(owner.Handle.Resolved.State is { } state ? GesSchemaCanonical.Hex(state.Public.Hash) : "none");
            if (owner.Projection is { } projection) text.Append(" as ").Append(projection.Name).Append(' ').Append(GesSchemaCanonical.Hex(projection.Hash));
            if (owner.SendsState) text.Append(" sending");
            if (owner.AcceptsChanges) text.Append(" accepting");
            if (owner.Visibility is { } rule)
            {
                text.Append(" visible ");
                GesComputedCanonical.Write(rule.Expression, text);
            }

            text.Append('\n');
        }

        foreach (var store in stores)
        {
            text.Append("store ")
                .Append(store.Type.Name).Append(' ')
                .Append(store.Side == GesNetworkSide.Client ? "client" : "server").Append(' ')
                .Append(store.View.Name).Append(' ')
                .Append(GesSchemaCanonical.Hex(store.BoundView.BindingHash));
            if (store.SendsState) text.Append(" sending");
            if (store.AcceptsChanges) text.Append(" accepting");
            if (store.Subscribed) text.Append(" subscribed");
            text.Append('\n');
        }

        return text.ToString();
    }

    internal static string ClassName(GesNetworkClass deliveryClass) => deliveryClass switch
    {
        GesNetworkClass.Reliable => "reliable",
        GesNetworkClass.Latest => "latest",
        _ => "bulk"
    };
}

internal sealed partial class GesFileScope
{
    // The largest rate, 3600 seconds, in microseconds.
    private const long MaximumRateMicroseconds = 3_600_000_000;

    // Resolves the networks of this source once every declaration has its public description.
    internal void ResolveNetworks(Dictionary<string, GesResolvedDeclaration> all, Dictionary<string, GesResolvedDeclaration> messages, List<GesNetwork> networks)
    {
        foreach (var syntax in _networks)
        {
            var parties = ResolveParties(syntax, all);
            var routes = new List<GesNetworkRoute>(syntax.Routes.Length);
            var owners = new List<GesNetworkOwner>();
            var carried = new List<(GesSchemaRouteSyntax Syntax, GesResolvedDeclaration Root)>();
            var seen = new HashSet<(bool, bool, GesResolvedDeclaration)>();
            foreach (var route in syntax.Routes)
            {
                if (route.Subscribes) continue;
                if (route.Owns)
                {
                    var handle = Handle(route.Root, route.RootOffset);
                    if (handle.Attached)
                        throw Error(Code.InvalidHandle, route.RootOffset, $"'@{route.Root}' is attached to '@{handle.Root!.Name}'; its root's owner owns it.");
                    if (route.SendingState && handle.State is null)
                        throw Error(Code.InvalidHandle, route.RootOffset, $"'@{route.Root}' has no state to send.");
                    if (route.ChangesFrom.Length > 0 && route.ChangesFrom == (route.Server ? "server" : "client"))
                        throw Error(Code.InvalidRoute, route.ChangesOffset, $"The owner of '@{route.Root}' changes it itself; it accepts changes only from the other side.");
                    if (route.ChangesFrom.Length > 0 && handle.State is null)
                        throw Error(Code.InvalidHandle, route.RootOffset, $"'@{route.Root}' has no state to change.");
                    if (owners.Exists(owner => owner.Handle.Name == route.Root))
                        throw Error(Code.DuplicateRoute, route.Offset, $"The network names '@{route.Root}' in two owns routes.");
                    GesResolvedDeclaration? projection = null;
                    if (route.Projection.Length > 0)
                    {
                        if (!all.TryGetValue(route.Projection, out projection))
                            throw Error(Code.UnknownName, route.ProjectionOffset, $"':{route.Projection}' is no declared schema.");
                        if (handle.State is null || !projection.Narrows(handle.State))
                            throw Error(Code.InvalidProjection, route.ProjectionOffset, $"':{route.Projection}' is no projection of the state of '@{route.Root}'.");
                    }

                    GesResolvedComputed? visibility = null;
                    if (route.Visibility is not null)
                    {
                        if (handle.State is null)
                            throw Error(Code.InvalidRoute, route.VisibilityOffset, $"'@{route.Root}' has no state for a visibility rule to read.");
                        visibility = ResolveVisibility(handle, route, syntax.Name, parties);
                    }

                    owners.Add(new GesNetworkOwner(route.Server ? GesNetworkSide.Server : GesNetworkSide.Client, handle.Public, projection?.Public, route.SendingState, route.ChangesFrom.Length > 0,
                        visibility, route.VisibilityOffset));
                    continue;
                }

                var index = routes.Count;
                // A route names a message or message set without a colon and a schema with one.
                if (!(route.IsMessage ? messages : all).TryGetValue(route.Root, out var root))
                    throw Error(Code.UnknownName, route.RootOffset, route.IsMessage ? $"Message or message set '{route.Root}' is not declared."
                        : messages.TryGetValue(route.Root, out var set) && set.Kind == GesSchemaKind.Messages
                            ? $"':{route.Root}' is no declared schema; a message set is named without ':', as '{route.Root}'."
                            : $"':{route.Root}' is no declared schema.");
                if (root.Syntax.WireGroup is null)
                    throw Error(Code.InvalidRoute, route.RootOffset, $"'{route.Root}' has no wire role.");
                if (root.Abstract) throw Error(Code.InvalidRoute, route.RootOffset, $"'{route.Root}' is abstract.");
                if (route.Publishes && root.Kind != GesSchemaKind.Schema)
                    throw Error(Code.InvalidRoute, route.RootOffset, $"'{route.Root}' is no schema; only a schema is published.");
                var deliveryClass = route.Class switch
                {
                    GesSchemaRouteClass.Reliable => GesNetworkClass.Reliable,
                    GesSchemaRouteClass.Latest => GesNetworkClass.Latest,
                    _ => GesNetworkClass.Bulk
                };
                if (route.Publishes ? deliveryClass == GesNetworkClass.Bulk : deliveryClass == GesNetworkClass.Latest)
                    throw Error(Code.InvalidRoute, route.ClassOffset, route.Publishes ? "A topic is published latest or reliable." : "A route sends reliable or bulk.");
                long rate = 0;
                if (route.Rate is { } value)
                {
                    if (!route.Publishes) throw Error(Code.InvalidRoute, value.Offset, "Only a published topic has a rate.");
                    rate = RateMicroseconds(value);
                }

                if (!seen.Add((route.Server, route.Publishes, root)))
                    throw Error(Code.DuplicateRoute, route.Offset, $"The {(route.Server ? "server" : "client")} {(route.Publishes ? "publishes" : "sends")} '{route.Root}' twice.");
                routes.Add(new GesNetworkRoute(index, route.Server ? GesNetworkSide.Server : GesNetworkSide.Client,
                    route.Publishes ? GesNetworkVerb.Publishes : GesNetworkVerb.Sends, root.Public, deliveryClass, rate));
                carried.Add((route, root));
            }

            // A route from the owner of a projected type carries its handles only in the view of the other side.
            foreach (var owner in owners)
            {
                if (owner.Projection is null) continue;
                foreach (var (route, root) in carried)
                    if (route.Server == (owner.Side == GesNetworkSide.Server))
                        CheckView(root, owner.Handle.Resolved, owner.Projection.Declaration, route, new HashSet<GesResolvedDeclaration>());
            }

            owners.Sort((left, right) => GesText.CompareScalarOrdinal(left.Handle.Name, right.Handle.Name));
            var subscriptions = Subscriptions(syntax, owners);
            var network = new GesNetwork(syntax.Name, routes.ToArray(), owners.ToArray(), subscriptions, parties);
            // An attached store would have to follow its root's visibility, which needs the root's state per entry.
            foreach (var attached in GesNetworkStore.Attached(network))
                if (owners.Find(owner => owner.Handle.Resolved == attached.Root && owner.Visibility is not null) is { } ruled)
                    throw Error(Code.InvalidRoute, ruled.VisibilityOffset,
                        $"'@{attached.Name}' is attached to '@{ruled.Handle.Name}' and has a store in the network, which a visibility rule cannot cover.");
            networks.Add(network);
        }
    }

    // The party values of a network in declared order: each named once, a handle type without '~' and projection, a Boolean, a
    // closed Tag, or a Number, Quantity or Percentage with at most `integer` and a range of literals or constants.
    private GesResolvedParty[] ResolveParties(GesSchemaDeclarationSyntax syntax, Dictionary<string, GesResolvedDeclaration> all)
    {
        var parties = new List<GesResolvedParty>(syntax.Parties.Length);
        _lets.Clear();
        foreach (var party in syntax.Parties)
        {
            if (parties.Exists(other => other.Name == party.Name))
                throw Error(Code.DuplicateName, party.Offset, $"The network declares the party value '{party.Name}' twice.");
            var type = ResolveType(party.Type, all);
            var constraints = type.Constraints;
            var valid = type.Kind switch
            {
                GesSchemaTypeKind.Boolean => true,
                GesSchemaTypeKind.Handle => type.Projection is null && !type.Versioned,
                GesSchemaTypeKind.Tag => type.Tags is not null && type.Anchor == GesSchemaAnchorKind.None,
                GesSchemaTypeKind.Number or GesSchemaTypeKind.Quantity or GesSchemaTypeKind.Percentage => !constraints.Wrapping && constraints.Step is null && constraints.Delta is null
                    && constraints.Lower is not { IsParameter: true } && constraints.Upper is not { IsParameter: true },
                _ => false
            };
            if (!valid)
                throw Error(Code.InvalidRoute, party.Type.Offset,
                    "A party value is a handle without '~' and projection, a Boolean, a closed Tag, or a Number, Quantity or Percentage with at most integer and a range of literals or constants.");
            parties.Add(new GesResolvedParty { Name = party.Name, Type = type, Offset = party.Offset });
        }

        return parties.ToArray();
    }

    // The handle types of the subscribes routes by name: each has state and the other side owns it, directly or through its root.
    private GesHandleType[] Subscriptions(GesSchemaDeclarationSyntax syntax, List<GesNetworkOwner> owners)
    {
        var subscriptions = new List<GesHandleType>();
        foreach (var route in syntax.Routes)
        {
            if (!route.Subscribes) continue;
            var handle = Handle(route.Root, route.RootOffset);
            var side = route.Server ? "server" : "client";
            var owned = handle.Attached ? handle.Root! : handle;
            if (owners.Find(owner => owner.Handle.Resolved == owned) is not { } owner)
                throw Error(Code.InvalidRoute, route.RootOffset, $"No side owns '@{route.Root}'; a side subscribes only to a store the other side owns.");
            if (owner.Side == (route.Server ? GesNetworkSide.Server : GesNetworkSide.Client))
                throw Error(Code.InvalidRoute, route.RootOffset, $"The {side} owns '@{route.Root}'; it subscribes only to a store the other side owns.");
            if (handle.State is null) throw Error(Code.InvalidHandle, route.RootOffset, $"'@{route.Root}' has no state to subscribe to.");
            if (subscriptions.Exists(type => type.Name == route.Root))
                throw Error(Code.DuplicateRoute, route.Offset, $"The network names '@{route.Root}' in two subscribes routes.");
            subscriptions.Add(handle.Public);
        }

        subscriptions.Sort((left, right) => GesText.CompareScalarOrdinal(left.Name, right.Name));
        return subscriptions.ToArray();
    }

    // Every handle of the owned type the declaration reaches, at any depth, reads the party's projection or one that narrows
    // it; a pinned revision handle is an error, since the version of a projected party's handle is no revision.
    private void CheckView(GesResolvedDeclaration declaration, GesResolvedHandle handle, GesResolvedDeclaration projection, GesSchemaRouteSyntax route,
        HashSet<GesResolvedDeclaration> visited)
    {
        if (!visited.Add(declaration)) return;
        foreach (var field in declaration.Fields)
            foreach (var type in field.Alternatives) CheckView(type, handle, projection, route, visited);
        foreach (var member in declaration.Members) CheckView(member, handle, projection, route, visited);
    }

    private void CheckView(GesResolvedType type, GesResolvedHandle handle, GesResolvedDeclaration projection, GesSchemaRouteSyntax route,
        HashSet<GesResolvedDeclaration> visited)
    {
        if (type.Kind == GesSchemaTypeKind.Handle && type.Handle == handle)
        {
            if (type.Projection is not { } view || view != projection && !view.Narrows(projection))
                throw Error(Code.InvalidProjection, route.RootOffset,
                    $"'{route.Root}' carries '@{handle.Name}{(type.Projection is { } other ? "(:" + other.Name + ")" : "")}' to a side that reads it only as ':{projection.Name}'.");
            if (type.Versioned && handle.VersionKind == GesHandleVersionKind.Revision)
                throw Error(Code.InvalidHandle, route.RootOffset,
                    $"'{route.Root}' pins a revision of '@{handle.Name}' to a side that reads it as ':{projection.Name}', which has no revision; leave out '~'.");
        }

        if (type.Element is { } element)
            foreach (var alternative in element) CheckView(alternative, handle, projection, route, visited);
        if (type.Reference is { } reference) CheckView(reference, handle, projection, route, visited);
    }

    // A rate in microseconds, rounded up: a time quantity greater than zero and at most 3600 seconds.
    private long RateMicroseconds(GesSchemaValueSyntax value)
    {
        var literal = value;
        if (value.Constant.Length > 0 && !_constants.TryGetValue(value.Constant, out literal!))
            throw Error(Code.UnknownName, value.Offset, $"Constant '${value.Constant}' is neither declared in this file nor shared.");
        if (literal.Unit != GesQuantityUnit.UnitSecond || literal.IsPercent)
            throw Error(Code.InvalidRoute, value.Offset, "A rate is a time quantity.");
        var significand = literal.Value.Significand;
        if (significand <= 0) throw Error(Code.InvalidRoute, value.Offset, "A rate is greater than zero.");
        // The literal is significand × 10^exponent seconds, so significand × 10^(exponent + 6) microseconds.
        var shift = literal.Value.Exponent + 6;
        var micros = significand;
        if (shift >= 0)
        {
            for (var step = 0; step < shift && micros <= MaximumRateMicroseconds; step++) micros *= 10;
        }
        else
        {
            var remainder = false;
            for (var step = 0; step < -shift && micros != 0; step++)
            {
                remainder |= micros % 10 != 0;
                micros /= 10;
            }

            if (remainder) micros++;
        }

        if (micros > MaximumRateMicroseconds) throw Error(Code.InvalidRoute, value.Offset, "A rate is at most 3600s.");
        return micros;
    }
}
