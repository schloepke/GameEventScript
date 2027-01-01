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
    internal GesNetworkRoute(int index, GesNetworkSide side, GesNetworkVerb verb, GesResolvedDeclaration root, GesNetworkClass deliveryClass, long rateMicroseconds)
    {
        Index = index;
        Side = side;
        Verb = verb;
        Declaration = root;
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
    public GesSchema Root => Declaration.Public;

    internal GesResolvedDeclaration Declaration { get; }

    /// <summary>Gets the delivery class.</summary>
    public GesNetworkClass DeliveryClass { get; }

    /// <summary>Gets the shortest interval between two updates of a topic in microseconds, rounded up; 0 without a rate.</summary>
    public long RateMicroseconds { get; }
}

/// <summary>One view of an <c>owns</c> route of a network: the side that owns the objects of a handle type and what the other
/// side reads of them. A route without a block has one view, a block one per <c>as</c> line. Immutable.</summary>
public sealed class GesNetworkOwner
{
    internal GesNetworkOwner(GesNetworkSide side, GesResolvedHandle type, GesResolvedDeclaration? projected, bool sendsState, bool acceptsChanges, bool inBlock, GesResolvedComputed? changeRule,
        GesResolvedComputed? visibility)
    {
        InBlock = inBlock;
        ChangeRule = changeRule;
        Visibility = visibility;
        Side = side;
        Type = type;
        Projected = projected;
        SendsState = sendsState;
        AcceptsChanges = acceptsChanges;
    }

    /// <summary>Gets the side that owns the objects and can resolve their handles.</summary>
    public GesNetworkSide Side { get; }

    /// <summary>Gets the owned handle type, which is never attached to a root.</summary>
    public GesHandleType Handle => Type.Public;

    /// <summary>Gets the projection of <c>owns @Unit as :UnitPublic</c> or of the line <c>as :UnitPublic</c>, the view of the
    /// state the other side reads; null when it reads the full state.</summary>
    public GesSchema? Projection => Projected?.Public;

    /// <summary>Gets whether the route is written <c>sending state</c>: the owner sends the state the other side reads with
    /// each handle instead of leaving it to a resolve.</summary>
    public bool SendsState { get; }

    /// <summary>Gets whether the route is written <c>accepting changes from</c> the other side: the owner takes change
    /// requests to the type from it (specs/HostRuntime.md#change-requests); without it, it rejects them with
    /// <c>GesTransactionReason.NoRight</c>.</summary>
    public bool AcceptsChanges { get; }

    // Whether the route is written with a block, whose attached types have a store only with a line of their own.
    internal bool InBlock { get; }

    // The checked rule of `accepting changes from side where rule`; null without one.
    internal GesResolvedComputed? ChangeRule { get; }

    // The checked rule of `visible where rule` (specs/Network.md#visibility-rules); null without one.
    internal GesResolvedComputed? Visibility { get; }

    // The schema the other side reads, the projection or else the state; null for a type without state.
    internal GesResolvedDeclaration? View => Projected ?? Type.State;

    // The type and projection as resolved, since the public descriptions exist only once the set has no error.
    internal GesResolvedHandle Type { get; }

    internal GesResolvedDeclaration? Projected { get; }
}

// An `attached @Part` line of an `owns` block: the store of a type attached to the owned root, with clauses of its own.
internal sealed class GesNetworkAttached
{
    internal GesNetworkSide Side { get; init; }

    internal GesResolvedHandle Type { get; init; } = null!;

    internal GesHandleType Handle => Type.Public;

    internal bool SendsState { get; init; }

    internal bool AcceptsChanges { get; init; }

    internal GesResolvedComputed? ChangeRule { get; init; }

    internal GesResolvedComputed? Visibility { get; init; }
}

/// <summary>A <c>subscribes</c> route of a network: the view of a store the side that does not own it subscribes to as a whole
/// on every connection (specs/Network.md#static-subscriptions). Immutable.</summary>
public sealed class GesNetworkSubscription
{
    internal GesNetworkSubscription(GesNetworkSide side, GesResolvedHandle type, GesResolvedDeclaration? projected)
    {
        Side = side;
        Type = type;
        Projected = projected;
    }

    internal GesResolvedHandle Type { get; }

    internal GesResolvedDeclaration? Projected { get; }

    /// <summary>Gets the subscribing side, which does not own the store.</summary>
    public GesNetworkSide Side { get; }

    /// <summary>Gets the handle type.</summary>
    public GesHandleType Handle => Type.Public;

    /// <summary>Gets the projection of the subscribed view, also when the route names none and the rule for an unnamed view
    /// selects it; null for the full state.</summary>
    public GesSchema? Projection => Projected?.Public;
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
    internal GesNetwork(string name, string module, GesNetworkRoute[] routes, GesNetworkOwner[] owners, GesNetworkAttached[] attached, GesNetworkSubscription[] subscriptions, GesResolvedParty[] parties,
        bool trimsText)
    {
        TrimsText = trimsText;
        Attached = attached;
        Parties = parties;
        Name = name;
        Module = module;
        Routes = new GesReadOnlyArray<GesNetworkRoute>(routes);
        Owners = new GesReadOnlyArray<GesNetworkOwner>(owners);
        Subscriptions = new GesReadOnlyArray<GesNetworkSubscription>(subscriptions);
    }

    /// <summary>Gets the declared name without the leading <c>:</c>.</summary>
    public string Name { get; }

    /// <summary>Gets the module of the source that declares the network; empty when that source names none. It is not part of the
    /// canonical form or the hash (specs/Schemas.md#schema-modules).</summary>
    public string Module { get; }

    /// <summary>Gets whether the network says <c>trim text from client</c>: the Texts its client sends are input, whose white
    /// space at both ends does not count unless their type is untrimmed (specs/Network.md#trimmed-text).</summary>
    public bool TrimsText { get; }

    /// <summary>Gets the routes in declared order; a route's position is its index.</summary>
    public GesReadOnlyArray<GesNetworkRoute> Routes { get; }

    /// <summary>Gets the views of the <c>owns</c> routes in ascending scalar order of the handle type's name, those of one type
    /// with the full state first and then in ascending scalar order of the projection's name; they have no route index.</summary>
    public GesReadOnlyArray<GesNetworkOwner> Owners { get; }

    /// <summary>
    /// Gets the <c>subscribes</c> routes in the order of the stores they name, by handle type and view: the stores the side that
    /// does not own them subscribes to as a whole on every connection (specs/Network.md#static-subscriptions). They have no
    /// route index.
    /// </summary>
    public GesReadOnlyArray<GesNetworkSubscription> Subscriptions { get; }

    // The `attached` lines of the blocks in ascending scalar order of the handle type's name.
    internal GesNetworkAttached[] Attached { get; }

    // Whether the owners alone do not tell the stores: a type has several views, or an attached type that a route without a
    // block would give a store has a line or none. Every other network equals one without a block.
    internal bool HasBlockStores
    {
        get
        {
            for (var index = 1; index < Owners.Count; index++)
                if (Owners[index].Type == Owners[index - 1].Type) return true;
            return Attached.Length > 0 || Unshared().Count > 0;
        }
    }

    // The attached types with state that the network reaches and whose root's block has no line for them, by name; they have no
    // store (specs/Network.md#attached-types).
    internal List<GesResolvedHandle> Unshared()
    {
        var unshared = new List<GesResolvedHandle>();
        var stored = GesNetworkStore.Attached(this);
        foreach (var handle in GesNetworkStore.Attached(this, blocks: true))
            if (!stored.Contains(handle)) unshared.Add(handle);
        return unshared;
    }

    // The views of an owned type; none for another type.
    internal List<GesNetworkOwner> Views(GesResolvedHandle handle)
    {
        var views = new List<GesNetworkOwner>();
        foreach (var owner in Owners)
            if (owner.Type == handle) views.Add(owner);
        return views;
    }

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
/// A store a network synchronizes (specs/Network.md#stores): one view of an owned type with state, or a type attached to an
/// owned root. Its owner answers the other side's index and resolve requests on the store's channel. Immutable.
/// </summary>
public sealed class GesNetworkStore
{
    internal GesNetworkStore(int index, int channel, GesHandleType type, GesNetworkSide side, GesSchema? projection, GesBoundSchema boundView, bool sendsState, bool acceptsChanges,
        bool subscribed, bool hidesVersion, GesResolvedComputed? changeRule, GesResolvedComputed? visibility, GesResolvedParty[] parties)
    {
        Projection = projection;
        HidesVersion = hidesVersion;
        ChangeRule = changeRule;
        Visibility = visibility;
        Parties = parties;
        AcceptsChanges = acceptsChanges;
        Subscribed = subscribed;
        Index = index;
        Channel = channel;
        Type = type;
        Side = side;
        View = boundView.Schema;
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

    /// <summary>Gets the projection of the state the other side reads; null when it reads the full state.</summary>
    public GesSchema? Projection { get; }

    /// <summary>Gets the view the other side reads: the projection, or else the type's state.</summary>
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

    // Whether the entries of a type with versions carry none, since the version would tell of changes the view does not show
    // (specs/Network.md#stores).
    internal bool HidesVersion { get; }

    // The rule of `accepting changes from side where rule`; null without one.
    internal GesResolvedComputed? ChangeRule { get; }

    // The store's visibility rule and the network's party values it reads; null without a rule.
    internal GesResolvedComputed? Visibility { get; }

    internal GesResolvedParty[] Parties { get; }

    // Whether the view of an owned type with the given number of views hides its version, which counts changes of the whole
    // object: a projection among several views, and every view where the lines of attached types hide it. The content hash covers
    // only what the view itself shows and stays.
    internal static bool Hides(GesResolvedHandle type, bool projected, int views, bool lines)
        => type.VersionKind is not (GesHandleVersionKind.None or GesHandleVersionKind.GesHash) && (lines || views > 1 && projected);

    // Whether the attached lines of a root's block hide its version, which may count changes of the attached state: with several
    // views or a rule in the block. Otherwise the block equals a route without one, whose stores carry the version.
    internal static bool LinesHide(GesResolvedHandle root, IEnumerable<GesNetworkOwner> owners, IEnumerable<GesNetworkAttached> attached)
    {
        var lines = false;
        var hides = false;
        var views = 0;
        foreach (var line in attached)
        {
            if (line.Type.Root != root) continue;
            lines = true;
            hides |= (line.ChangeRule ?? line.Visibility) is not null;
        }

        foreach (var owner in owners)
            if (owner.Type == root) hides |= ++views > 1 || (owner.ChangeRule ?? owner.Visibility) is not null;
        return lines && hides;
    }

    // The stores of a network: every view of an owned type with state in the order of the owners, then by name every type of an
    // `attached` line and every type with state attached to a root owned without a block that a route root, a store view or a
    // subscribes route reaches. Each view is bound with the network's parameters.
    internal static GesNetworkStore[] Collect(GesNetwork network, GesSchemaParameters parameters)
    {
        bool Subscribed(GesHandleType type, GesSchema? projection)
        {
            foreach (var subscription in network.Subscriptions)
                if (subscription.Handle.Name == type.Name && subscription.Projection == projection) return true;
            return false;
        }

        var stores = new List<GesNetworkStore>();
        void Add(GesHandleType type, GesNetworkSide side, GesSchema? projection, bool sends, bool accepts, bool hides, GesResolvedComputed? changes, GesResolvedComputed? visible)
            => stores.Add(new GesNetworkStore(stores.Count, network.Routes.Count + stores.Count + 1, type, side, projection, (projection ?? type.Resolved.State!.Public).Bind(parameters),
                sends, accepts, Subscribed(type, projection), hides, changes, visible, network.Parties));

        foreach (var owner in network.Owners)
        {
            if (owner.Type.State is null) continue;
            var lines = LinesHide(owner.Type, network.Owners, network.Attached);
            Add(owner.Handle, owner.Side, owner.Projection, owner.SendsState, owner.AcceptsChanges,
                Hides(owner.Type, owner.Projection is not null, network.Views(owner.Type).Count, lines), owner.ChangeRule, owner.Visibility);
        }

        foreach (var handle in Attached(network))
        {
            if (Array.Find(network.Attached, line => line.Type == handle) is { } line)
                Add(line.Handle, line.Side, null, line.SendsState, line.AcceptsChanges, line.Type.Versioned && LinesHide(handle.Root!, network.Owners, network.Attached), line.ChangeRule, line.Visibility);
            else
            {
                var root = network.Views(handle.Root!)[0];
                Add(handle.Public, root.Side, null, root.SendsState, root.AcceptsChanges, false, null, null);
            }
        }

        return stores.ToArray();
    }

    // The schemas the stores of a network encode their entries with, as Collect binds them.
    internal static List<GesResolvedDeclaration> Views(GesNetwork network)
    {
        var views = new List<GesResolvedDeclaration>();
        foreach (var owner in network.Owners)
            if (owner.View is { } view) views.Add(view);
        foreach (var handle in Attached(network)) views.Add(handle.State!);
        return views;
    }

    // The attached types with a store, by name, which follow the views of the owned types: those of `attached` lines and those
    // with state attached to a root owned without a block that a route root, a store view or a subscribes route reaches; with
    // `blocks` also those a block leaves without a store.
    internal static ICollection<GesResolvedHandle> Attached(GesNetwork network, bool blocks = false)
    {
        var owned = new HashSet<GesResolvedHandle>();
        foreach (var owner in network.Owners)
            if (blocks || !owner.InBlock) owned.Add(owner.Type);
        var declarations = new List<GesResolvedDeclaration>();
        foreach (var route in network.Routes) declarations.Add(route.Declaration);
        foreach (var owner in network.Owners)
            if (owner.View is { } view) declarations.Add(view);
        var attached = new SortedDictionary<string, GesResolvedHandle>(GesText.ScalarComparer);
        foreach (var line in network.Attached)
            if (attached.TryAdd(line.Type.Name, line.Type)) declarations.Add(line.Type.State!);
        foreach (var subscription in network.Subscriptions)
        {
            var handle = subscription.Type;
            if (handle.Attached && attached.TryAdd(handle.Name, handle)) declarations.Add(handle.State!);
        }

        var visited = new HashSet<GesResolvedDeclaration>();
        for (var next = 0; next < declarations.Count; next++)
        {
            foreach (var (handle, _) in GesNetworkReach.Handles(declarations[next], visited))
            {
                if (!handle.Attached || handle.State is null || !owned.Contains(handle.Root!) || !attached.TryAdd(handle.Name, handle)) continue;
                declarations.Add(handle.State);
            }
        }

        return attached.Values;
    }

    // The listed view that a handle with this projection, null for the full state, reads (specs/Network.md#reading-handles): the
    // only one; or among several the nearest the projection selects from without dropping a `where`; -1 when there is none.
    internal static int Read(GesResolvedDeclaration state, GesResolvedDeclaration? projection, IReadOnlyList<GesResolvedDeclaration> views)
    {
        if (views.Count == 1) return 0;
        for (var view = projection ?? state; view is not null; view = view.Source)
        {
            for (var index = 0; index < views.Count; index++)
                if (views[index] == view) return index;
            if (view == state || view.Filter is not null) return -1;
        }

        return -1;
    }
}

// The handle types a declaration reaches at any depth, each with the projections it is read through, null for the full state:
// through fields, union members, List and Map elements and references.
internal static class GesNetworkReach
{
    internal static List<(GesResolvedHandle Handle, GesResolvedDeclaration? Projection)> Handles(GesResolvedDeclaration declaration, HashSet<GesResolvedDeclaration> visited)
    {
        var result = new List<(GesResolvedHandle, GesResolvedDeclaration?)>();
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
                if (type.Handle is { } handle && !result.Contains((handle, type.Projection))) result.Add((handle, type.Projection));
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
    private static readonly GesNetworkStore[] NoStores = [];

    // The stores of each handle type by its name, in store order, the declarations of their views, and the store that a lookup
    // without a view gives.
    private readonly Dictionary<string, (GesNetworkStore[] Views, GesResolvedDeclaration[] Declarations, GesNetworkStore? Unnamed)> _storesByType = new(StringComparer.Ordinal);
    private readonly bool[] _carriesState;
    private readonly bool[] _trims;

    // The stores of the attached types by the name of their root, and the sides that own the attached types a block names no
    // line for; null without any.
    private readonly Dictionary<string, GesNetworkStore[]>? _attachedStores;
    private readonly Dictionary<string, GesNetworkSide>? _unshared;

    internal GesBoundNetwork(GesNetwork network, GesBoundSchema[] roots, GesNetworkStore[] stores)
    {
        Network = network;
        Roots = new GesReadOnlyArray<GesBoundSchema>(roots);
        Stores = new GesReadOnlyArray<GesNetworkStore>(stores);
        foreach (var store in stores)
        {
            if (_storesByType.ContainsKey(store.Type.Name)) continue;
            // The full state comes first; without it, only a single view needs no name.
            var views = Array.FindAll(stores, other => other.Type.Name == store.Type.Name);
            SeveralViews |= views.Length > 1;
            HasLeaseStores |= store.Type.IsLease;
            _storesByType.Add(store.Type.Name, (views, Array.ConvertAll(views, view => view.View.Declaration), store.Projection is null || views.Length == 1 ? store : null));
        }

        foreach (var store in stores)
            if (store.Type.IsAttached)
                (_attachedStores ??= new(StringComparer.Ordinal))[store.Type.Root!.Name] = Array.FindAll(stores, other => other.Type.IsAttached && other.Type.Root!.Name == store.Type.Root.Name);
        foreach (var handle in network.Unshared()) (_unshared ??= new(StringComparer.Ordinal)).Add(handle.Name, network.Views(handle.Root!)[0].Side);

        _trims = new bool[roots.Length];
        for (var index = 0; network.TrimsText && index < roots.Length; index++)
            _trims[index] = network.Routes[index].Side == GesNetworkSide.Client && roots[index].HoldsTrimmed;

        _carriesState = new bool[roots.Length];
        for (var index = 0; index < roots.Length; index++)
        {
            var route = network.Routes[index];
            if (route.DeliveryClass == GesNetworkClass.Bulk) continue;
            foreach (var (handle, projection) in GesNetworkReach.Handles(route.Root.Declaration, new HashSet<GesResolvedDeclaration>()))
                if (ReadStore(handle, projection) is { SendsState: true } store && store.Side == route.Side) _carriesState[index] = true;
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

    /// <summary>Returns the store of a handle type when no view is named: that of the full state, or else of the only view
    /// (specs/Network.md#choosing-a-view).</summary>
    /// <param name="typeName">The handle type's name without <c>@</c>.</param>
    /// <returns>The store, or <see langword="null"/> when the network has none for the type or several views without the full state.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> is <see langword="null"/>.</exception>
    public GesNetworkStore? FindStore(string typeName)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        return _storesByType.TryGetValue(typeName, out var stores) ? stores.Unnamed : null;
    }

    /// <summary>Returns the store of exactly one view of a handle type.</summary>
    /// <param name="typeName">The handle type's name without <c>@</c>.</param>
    /// <param name="viewName">The name of the store's <see cref="GesNetworkStore.View"/> without <c>:</c>, a projection or the
    /// state schema.</param>
    /// <returns>The store, or <see langword="null"/> when the network has none for the view.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public GesNetworkStore? FindStore(string typeName, string viewName)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        if (viewName is null) throw new ArgumentNullException(nameof(viewName));
        if (!_storesByType.TryGetValue(typeName, out var stores)) return null;
        foreach (var store in stores.Views)
            if (store.View.Name == viewName) return store;
        return null;
    }

    // Whether the network lists several views of any handle type.
    internal bool SeveralViews { get; }

    // Whether the network lists a lease type, whose entries are seen only with the entry they stand for (specs/Network.md#who-sees-a-lease).
    internal bool HasLeaseStores { get; }

    // The stores of a handle type, one per listed view in store order; empty without one.
    internal GesNetworkStore[] Views(string typeName) => _storesByType.TryGetValue(typeName, out var stores) ? stores.Views : NoStores;

    // The stores of the types attached to a root type, whose entries live with those of the root (specs/Network.md#attached-types).
    internal GesNetworkStore[] AttachedStores(string rootName) => _attachedStores is not null && _attachedStores.TryGetValue(rootName, out var stores) ? stores : NoStores;

    // The side that owns an attached type the network reaches whose root's block has no line for it, so that it has no store;
    // null for every other type.
    internal GesNetworkSide? UnsharedSide(string typeName) => _unshared is not null && _unshared.TryGetValue(typeName, out var side) ? side : null;

    // The store a handle with this projection, null for the full state, reads (specs/Network.md#reading-handles); null without one.
    internal GesNetworkStore? ReadStore(GesResolvedHandle handle, GesResolvedDeclaration? projection)
    {
        if (handle.State is null || !_storesByType.TryGetValue(handle.Name, out var stores)) return null;
        var read = GesNetworkStore.Read(handle.State, projection, stores.Declarations);
        return read < 0 ? null : stores.Views[read];
    }

    internal GesNetworkStore? ReadStore(string typeName, string projectionName)
    {
        if (!_storesByType.TryGetValue(typeName, out var stores)) return null;
        if (stores.Views.Length == 1) return stores.Views[0];
        var type = stores.Views[0].Type;
        if (projectionName.Length == 0) return ReadStore(type.Resolved, null);
        return type.FindProjection(projectionName) is { } projection ? ReadStore(type.Resolved, projection.Declaration) : null;
    }

    // Whether a reliable or latest route's root reaches a handle of a store its side owns and sends the state of: the walker plan of
    // `sending state` (specs/Network.md#sending-state). A bulk route never carries state.
    internal bool CarriesState(int route) => _carriesState[route];

    // Whether the server trims the Texts of the messages a route brings it: a client's route of a network with
    // `trim text from client` whose root can hold such a Text (specs/Network.md#trimmed-text).
    internal bool Trims(int route) => _trims[route];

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

        if (network.TrimsText) text.Append("trim client\n");
        for (var index = 0; index < network.Owners.Count; index++)
        {
            var owner = network.Owners[index];
            text.Append("owns ")
                .Append(owner.Side == GesNetworkSide.Client ? "client" : "server").Append(' ')
                .Append(owner.Handle.Name).Append(' ')
                .Append(GesSchemaCanonical.Hex(owner.Handle.Hash)).Append(' ')
                .Append(owner.Type.State is { } state ? GesSchemaCanonical.Hex(state.Public.Hash) : "none");
            if (owner.Projection is { } projection) text.Append(" as ").Append(projection.Name).Append(' ').Append(GesSchemaCanonical.Hex(projection.Hash));
            if (owner.SendsState) text.Append(" sending");
            Rights(owner.AcceptsChanges, owner.ChangeRule, owner.Visibility, text);
            text.Append('\n');
            if (index + 1 < network.Owners.Count && network.Owners[index + 1].Type == owner.Type) continue;

            // An attached line with a rule follows the views of its root; one without is told by its store line alone.
            foreach (var line in network.Attached)
            {
                if (line.Type.Root != owner.Type || line.ChangeRule is null && line.Visibility is null) continue;
                text.Append("attached ")
                    .Append(line.Side == GesNetworkSide.Client ? "client" : "server").Append(' ')
                    .Append(line.Handle.Name).Append(' ')
                    .Append(GesSchemaCanonical.Hex(line.Handle.Hash)).Append(' ')
                    .Append(GesSchemaCanonical.Hex(line.Type.State!.Public.Hash));
                Rights(line.AcceptsChanges, line.ChangeRule, line.Visibility, text);
                text.Append('\n');
            }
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

    // ` accepting [where <rule>]` and ` visible <rule>`, each only when declared.
    private static void Rights(bool accepts, GesResolvedComputed? changes, GesResolvedComputed? visible, StringBuilder text)
    {
        if (accepts) text.Append(" accepting");
        if (changes is not null)
        {
            text.Append(" where ");
            GesComputedCanonical.Write(changes.Expression, text);
        }

        if (visible is null) return;
        text.Append(" visible ");
        GesComputedCanonical.Write(visible.Expression, text);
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

    // Resolves the networks of this source once every declaration is checked.
    internal void ResolveNetworks(Dictionary<string, GesResolvedDeclaration> all, Dictionary<string, GesResolvedDeclaration> messages, List<(GesNetwork Network, GesFileScope Scope)> networks)
    {
        foreach (var syntax in _networks) networks.Add((ResolveNetwork(syntax, all, messages), this));
    }

    // What is known of a network while its routes are checked. Its owners are not known when it may own a type its text does not tell, or for a
    // type one of whose lines is broken, so that nothing that needs them is judged.
    private sealed class NetworkContext(GesResolvedDeclaration network)
    {
        // The network's name and the party values that a broken part of it may declare.
        internal GesResolvedDeclaration Network { get; } = network;

        internal GesResolvedParty[] Parties { get; set; } = [];

        internal List<GesNetworkOwner> Owners { get; set; } = [];

        internal List<GesNetworkAttached> Attached { get; set; } = [];

        internal bool MayOwnAny { get; set; }

        // The types of the owns routes, and those of them that are not known completely.
        internal HashSet<GesResolvedHandle> Owned { get; } = [];

        internal HashSet<GesResolvedHandle>? Broken { get; set; }

        internal bool IsUnknown(GesResolvedHandle root) => MayOwnAny || Broken?.Contains(root) == true;
    }

    private GesNetwork ResolveNetwork(GesSchemaDeclarationSyntax syntax, Dictionary<string, GesResolvedDeclaration> all, Dictionary<string, GesResolvedDeclaration> messages)
    {
        var holder = new GesResolvedDeclaration { Name = syntax.Name, Offset = syntax.Offset, Scope = this, Syntax = syntax };
        AddPossible(syntax, holder);
        var context = new NetworkContext(holder) { MayOwnAny = syntax.IsIncomplete };
        context.Parties = ResolveParties(syntax, holder, all);
        var routes = new List<GesNetworkRoute>(syntax.Routes.Length);
        var carried = new List<(GesSchemaRouteSyntax Syntax, GesResolvedDeclaration Root)>();
        var seen = new HashSet<(bool, bool, GesResolvedDeclaration)>();
        foreach (var route in syntax.Routes)
        {
            if (route.Subscribes) continue;
            try
            {
                if (route.Owns)
                {
                    ResolveOwns(route, all, context);
                    continue;
                }

                var resolved = ResolveRoute(route, routes.Count, all, messages);
                if (!seen.Add((route.Server, route.Publishes, resolved.Declaration)))
                    throw Error(Code.DuplicateRoute, route.Offset, $"The {(route.Server ? "server" : "client")} {(route.Publishes ? "publishes" : "sends")} '{route.Root}' twice.");
                routes.Add(resolved);
                carried.Add((route, resolved.Declaration));
            }
            catch (GesSchemaException error) { Report(error); }
        }

        var owners = context.Owners;
        owners.Sort((left, right) => left.Type != right.Type ? GesText.CompareScalarOrdinal(left.Type.Name, right.Type.Name)
            : GesText.CompareScalarOrdinal(left.Projected?.Name ?? "", right.Projected?.Name ?? ""));
        context.Attached.Sort((left, right) => GesText.CompareScalarOrdinal(left.Type.Name, right.Type.Name));
        CheckLeases(syntax, context);
        foreach (var (route, root) in carried)
        {
            try { CheckHandles(root, route, context, new HashSet<GesResolvedDeclaration>()); }
            catch (GesSchemaException error) { Report(error); }
        }

        var subscriptions = Subscriptions(syntax, all, context);
        var network = new GesNetwork(syntax.Name, Module, routes.ToArray(), owners.ToArray(), context.Attached.ToArray(), subscriptions, context.Parties, syntax.TrimIndex is not null);
        // Without a block an attached store follows its root's route, whose rules cannot read the attached state.
        foreach (var handle in GesNetworkStore.Attached(network))
            foreach (var route in syntax.Routes)
                if (route is { Owns: true, Block: false } && route.Root == handle.Root!.Name && route.Lines is [var line] && (line.Visibility ?? line.ChangeRule) is not null)
                    Report(Error(Code.InvalidRoute, line.Visibility is null ? line.ChangeRuleOffset : line.VisibilityOffset,
                        $"'@{handle.Name}' is attached to '@{route.Root}' and has a store in the network, which a rule of its root cannot cover; write a block with a line for each, as in 'owns @{route.Root} {{ as @{route.Root} ... attached @{handle.Name} ... }}'."));
        foreach (var view in GesNetworkStore.Views(network)) GesSchemaBinder.ReportAddedFields(view);
        return network;
    }

    // A route that sends or publishes: its root, its class and its rate.
    private GesNetworkRoute ResolveRoute(GesSchemaRouteSyntax route, int index, Dictionary<string, GesResolvedDeclaration> all, Dictionary<string, GesResolvedDeclaration> messages)
    {
        // A route names a message or message set without a colon and a schema with one.
        if (!route.IsMessage) RefuseExternal(route.Root, route.RootOffset);
        if (!(route.IsMessage ? messages : all).TryGetValue(route.Root, out var root))
            throw Missing(route.IsMessage ? GesMissing.Message : GesMissing.Type, route.Root, Code.UnknownName, route.RootOffset, route.IsMessage ? $"Message or message set '{route.Root}' is not declared."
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

        return new GesNetworkRoute(index, route.Server ? GesNetworkSide.Server : GesNetworkSide.Client,
            route.Publishes ? GesNetworkVerb.Publishes : GesNetworkVerb.Sends, root, deliveryClass, rate);
    }

    // A lease type's store stands beside the store of the leased type at the same owner, whose rights a request for a lease needs
    // (specs/Network.md#lease-stores).
    private void CheckLeases(GesSchemaDeclarationSyntax syntax, NetworkContext context)
    {
        foreach (var route in syntax.Routes)
        {
            if (!route.Owns || !_handles.TryGetValue(route.Root, out var lease) || !lease.IsLease || lease.Root is not { } root || context.IsUnknown(root)) continue;
            var side = route.Server ? GesNetworkSide.Server : GesNetworkSide.Client;
            if (!context.Owners.Exists(owner => owner.Type == root && owner.Side == side))
                Report(Error(Code.InvalidRoute, route.RootOffset,
                    $"'@{route.Root}' leases '@{root.Name}', which the {(route.Server ? "server" : "client")} does not own; both have the same owner."));
        }
    }

    // An `owns` route: one owner per view of its type, the one of a route without a block or the `as` lines of its block, and
    // the `attached` lines of the block. Each line is judged on its own, and so is each of its rules.
    private void ResolveOwns(GesSchemaRouteSyntax route, Dictionary<string, GesResolvedDeclaration> all, NetworkContext context)
    {
        if (!_handles.TryGetValue(route.Root, out var handle))
        {
            context.MayOwnAny = true;
            throw Missing(GesMissing.HandleType, route.Root, Code.UnknownName, route.RootOffset, $"Handle type '@{route.Root}' is not declared.");
        }

        if (handle.Attached)
            throw Error(Code.InvalidHandle, route.RootOffset, $"'@{route.Root}' is attached to '@{handle.Syntax.Root}'; its root's owner owns it.");
        var side = route.Server ? GesNetworkSide.Server : GesNetworkSide.Client;
        var (owners, attached) = (context.Owners, context.Attached);
        if (!context.Owned.Add(handle))
        {
            // The first route counts, and this one is only judged.
            Report(Error(Code.DuplicateRoute, route.Offset, $"The network names '@{route.Root}' in two owns routes."));
            (owners, attached) = ([], []);
        }

        foreach (var line in route.Lines)
        {
            var isSound = false;
            try { isSound = ResolveOwnsLine(route, line, handle, side, all, context, owners, attached); }
            catch (GesSchemaException error) { Report(error); }
            if (!isSound) (context.Broken ??= []).Add(handle);
        }
    }

    // One line of an `owns` route; false when one of its rules is wrong.
    private bool ResolveOwnsLine(GesSchemaRouteSyntax route, GesSchemaOwnsLineSyntax line, GesResolvedHandle handle, GesNetworkSide side, Dictionary<string, GesResolvedDeclaration> all,
        NetworkContext context, List<GesNetworkOwner> owners, List<GesNetworkAttached> attached)
    {
        var type = handle;
        if (line.Attached)
        {
            type = Handle(line.Handle, line.NameOffset);
            if (type.IsRootBroken || type.IsStateBroken) throw GesSchemaException.Hidden();
            if (!type.Attached || type.Root != handle || type.State is null)
                throw Error(Code.InvalidRoute, line.NameOffset, $"'@{line.Handle}' is no type with state attached to '@{route.Root}'.");
            if (attached.Exists(other => other.Type == type))
                throw Error(Code.DuplicateRoute, line.Offset, $"The block of '@{route.Root}' names '@{line.Handle}' twice.");
        }
        else if (line.Handle.Length > 0 && line.Handle != route.Root)
            throw Error(Code.InvalidRoute, line.NameOffset, $"The block of '@{route.Root}' lists its full state as '@{route.Root}', not as '@{line.Handle}'.");

        var hasState = type.State is not null || type.IsStateBroken;
        if (line.SendingState && !hasState)
            throw Error(Code.InvalidHandle, route.RootOffset, $"'@{route.Root}' has no state to send.");
        if (line.ChangesFrom.Length > 0 && line.ChangesFrom == (route.Server ? "server" : "client"))
            throw Error(Code.InvalidRoute, line.ChangesOffset, $"The owner of '@{type.Name}' changes it itself; it accepts changes only from the other side.");
        if (line.ChangesFrom.Length > 0 && !hasState)
            throw Error(Code.InvalidHandle, route.RootOffset, $"'@{route.Root}' has no state to change.");
        GesResolvedDeclaration? projection = null;
        if (line.Projection.Length > 0)
        {
            RefuseExternal(line.Projection, line.NameOffset);
            if (!all.TryGetValue(line.Projection, out projection))
                throw Missing(GesMissing.Type, line.Projection, Code.UnknownName, line.NameOffset, $"':{line.Projection}' is no declared schema.");
            if (handle.IsStateBroken) throw GesSchemaException.Hidden();
            if (handle.State is null || !projection.Narrows(handle.State))
                throw Error(Code.InvalidProjection, line.NameOffset, $"':{line.Projection}' is no projection of the state of '@{route.Root}'.");
        }

        if (!line.Attached && owners.Exists(owner => owner.Type == handle && owner.Projected == projection))
            throw Error(Code.DuplicateRoute, line.Offset, $"The block of '@{route.Root}' lists '{(projection is null ? "@" + route.Root : ":" + projection.Name)}' twice.");
        if (line.Visibility is not null && !hasState)
            throw Error(Code.InvalidRoute, line.VisibilityOffset, $"'@{route.Root}' has no state for a visibility rule to read.");
        if (type.IsStateBroken) return false;
        GesResolvedComputed? changes = null;
        GesResolvedComputed? visibility = null;
        var isSound = true;
        if (line.ChangeRule is { } changeRule)
        {
            try { changes = ResolveVisibility(type, changeRule, line.ChangeRuleOffset, "change", context.Network, context.Parties); }
            catch (GesSchemaException error)
            {
                Report(error);
                isSound = false;
            }
        }

        if (line.Visibility is { } rule)
        {
            try { visibility = ResolveVisibility(type, rule, line.VisibilityOffset, "visibility", context.Network, context.Parties); }
            catch (GesSchemaException error)
            {
                Report(error);
                isSound = false;
            }
        }

        if (line.Attached)
            attached.Add(new GesNetworkAttached
            {
                Side = side,
                Type = type,
                SendsState = line.SendingState,
                AcceptsChanges = line.ChangesFrom.Length > 0,
                ChangeRule = changes,
                Visibility = visibility
            });
        else owners.Add(new GesNetworkOwner(side, handle, projection, line.SendingState, line.ChangesFrom.Length > 0, route.Block, changes, visibility));
        return isSound;
    }

    // The party values of a network in declared order: each named once, a handle type without '~' and projection, a Boolean, a
    // closed Tag, or a Number, Quantity or Percentage with at most `integer` and a range of literals or constants.
    private GesResolvedParty[] ResolveParties(GesSchemaDeclarationSyntax syntax, GesResolvedDeclaration network, Dictionary<string, GesResolvedDeclaration> all)
    {
        var parties = new List<GesResolvedParty>(syntax.Parties.Length);
        _lets.Clear();
        foreach (var party in syntax.Parties)
        {
            try
            {
                if (parties.Exists(other => other.Name == party.Name))
                    throw Error(Code.DuplicateName, party.Offset, $"The network declares the party value '{party.Name}' twice.");
                var type = ResolveType(party.Type, all);
                var constraints = type.Constraints;
                var valid = type.Kind switch
                {
                    GesSchemaTypeKind.Boolean => true,
                    GesSchemaTypeKind.Handle => type.Projection is null && type.Within is null && !type.Versioned,
                    GesSchemaTypeKind.Tag => type.Tags is not null && type.Anchor == GesSchemaAnchorKind.None,
                    GesSchemaTypeKind.Number or GesSchemaTypeKind.Quantity or GesSchemaTypeKind.Percentage => !constraints.Wrapping && constraints.Step is null && constraints.Delta is null
                        && constraints.Lower is not { IsParameter: true } && constraints.Upper is not { IsParameter: true },
                    _ => false
                };
                if (!valid)
                    throw Error(Code.InvalidRoute, party.Type.Offset,
                        "A party value is a handle without '~', projection and 'in', a Boolean, a closed Tag, or a Number, Quantity or Percentage with at most integer and a range of literals or constants.");
                parties.Add(new GesResolvedParty { Name = party.Name, Type = type, Offset = party.Offset });
            }
            catch (GesSchemaException error)
            {
                network.AddPossible(party.Name);
                Report(error);
            }
        }

        return parties.ToArray();
    }

    // The subscribes routes by store: each names a type with state that the other side owns, directly or through its root, and a
    // listed view of it; without a projection the full state or else the only view.
    private GesNetworkSubscription[] Subscriptions(GesSchemaDeclarationSyntax syntax, Dictionary<string, GesResolvedDeclaration> all, NetworkContext context)
    {
        var subscriptions = new List<GesNetworkSubscription>();
        foreach (var route in syntax.Routes)
        {
            if (!route.Subscribes) continue;
            try { subscriptions.Add(Subscription(route, all, context, subscriptions)); }
            catch (GesSchemaException error) { Report(error); }
        }

        subscriptions.Sort((left, right) => left.Type != right.Type ? GesText.CompareScalarOrdinal(left.Type.Name, right.Type.Name)
            : GesText.CompareScalarOrdinal(left.Projected?.Name ?? "", right.Projected?.Name ?? ""));
        return subscriptions.ToArray();
    }

    private GesNetworkSubscription Subscription(GesSchemaRouteSyntax route, Dictionary<string, GesResolvedDeclaration> all, NetworkContext context, List<GesNetworkSubscription> earlier)
    {
        var handle = Handle(route.Root, route.RootOffset);
        var side = route.Server ? "server" : "client";
        if (handle.IsStateBroken || (handle.Attached ? handle.Root : handle) is not { } owned || context.IsUnknown(owned)) throw GesSchemaException.Hidden();
        var views = context.Owners.FindAll(owner => owner.Type == owned);
        if (views.Count == 0)
            throw Error(Code.InvalidRoute, route.RootOffset, $"No side owns '@{route.Root}'; a side subscribes only to a store the other side owns.");
        if (views[0].Side == (route.Server ? GesNetworkSide.Server : GesNetworkSide.Client))
            throw Error(Code.InvalidRoute, route.RootOffset, $"The {side} owns '@{route.Root}'; it subscribes only to a store the other side owns.");
        if (handle.State is null) throw Error(Code.InvalidHandle, route.RootOffset, $"'@{route.Root}' has no state to subscribe to.");
        if (handle.Attached && views[0].InBlock && !context.Attached.Exists(line => line.Type == handle))
            throw Error(Code.InvalidRoute, route.RootOffset, $"The block of '@{owned.Name}' has no line for '@{route.Root}', so it has no store.");
        GesResolvedDeclaration? projection = null;
        if (route.Projection.Length > 0)
        {
            RefuseExternal(route.Projection, route.ProjectionOffset);
            if (!all.TryGetValue(route.Projection, out projection))
                throw Missing(GesMissing.Type, route.Projection, Code.UnknownName, route.ProjectionOffset, $"':{route.Projection}' is no declared schema.");
            if (handle.Attached || !views.Exists(view => view.Projected == projection))
                throw Error(Code.InvalidRoute, route.ProjectionOffset, $"The network lists no view ':{route.Projection}' of '@{route.Root}'.");
        }
        else if (!handle.Attached && views[0].Projected is { } first)
        {
            if (views.Count > 1)
                throw Error(Code.InvalidRoute, route.RootOffset, $"The network lists several views of '@{route.Root}' without its full state; name one, as in '@{route.Root}(:{first.Name})'.");
            projection = first;
        }

        if (earlier.Exists(other => other.Type == handle && other.Projected == projection))
            throw Error(Code.DuplicateRoute, route.Offset, projection is null ? $"The network names '@{route.Root}' in two subscribes routes."
                : $"The network names '@{route.Root}' as ':{projection.Name}' in two subscribes routes.");
        return new GesNetworkSubscription(route.Server ? GesNetworkSide.Server : GesNetworkSide.Client, handle, projection);
    }

    // Every handle of a type that the route's side owns, at any depth of the route's root, reads a view that the other side has,
    // and pins a version only where the entries of that view carry it (specs/Network.md#reading-handles).
    private void CheckHandles(GesResolvedDeclaration declaration, GesSchemaRouteSyntax route, NetworkContext context, HashSet<GesResolvedDeclaration> visited)
    {
        if (!visited.Add(declaration)) return;
        foreach (var field in declaration.Fields)
            foreach (var type in field.Alternatives) CheckHandles(type, route, context, visited);
        foreach (var member in declaration.Members) CheckHandles(member, route, context, visited);
    }

    private void CheckHandles(GesResolvedType type, GesSchemaRouteSyntax route, NetworkContext context, HashSet<GesResolvedDeclaration> visited)
    {
        if (type is { Kind: GesSchemaTypeKind.Handle, Handle: { } handle }) CheckHandle(type, handle, route, context);
        if (type.Element is { } element)
            foreach (var alternative in element) CheckHandles(alternative, route, context, visited);
        if (type.Reference is { } reference) CheckHandles(reference, route, context, visited);
    }

    private void CheckHandle(GesResolvedType type, GesResolvedHandle handle, GesSchemaRouteSyntax route, NetworkContext context)
    {
        if ((handle.Attached ? handle.Root : handle) is not { } root || handle.IsStateBroken || context.IsUnknown(root)) return;
        var views = context.Owners.FindAll(owner => owner.Type == root);
        if (views.Count == 0 || views[0].Side == GesNetworkSide.Server != route.Server) return;
        var lines = GesNetworkStore.LinesHide(root, context.Owners, context.Attached);
        bool hides;
        var written = $"'@{handle.Name}{(type.Projection is { } other ? "(:" + other.Name + ")" : "")}'";
        // A handle of an attached type pins its root's version, which needs a view that carries it.
        if (handle.Attached) hides = lines || views.Count > 1 && views.TrueForAll(view => view.Projected is not null);
        else if (views.Count == 1)
        {
            // The only view: the reading side applies what the handle's projection selects from it.
            var projection = views[0].Projected;
            if (projection is not null && type.Projection != projection && type.Projection?.Narrows(projection) != true)
                throw Error(Code.InvalidProjection, route.RootOffset, $"'{route.Root}' carries {written} to a side that reads it only as ':{projection.Name}'.");
            hides = projection is not null && handle.VersionKind == GesHandleVersionKind.Revision || GesNetworkStore.Hides(handle, projection is not null, 1, lines);
        }
        else
        {
            var read = GesNetworkStore.Read(handle.State!, type.Projection, views.ConvertAll(view => view.View!));
            if (read < 0)
                throw Error(Code.InvalidProjection, route.RootOffset, $"'{route.Root}' carries {written}, which no view that the network lists of '@{handle.Name}' covers without dropping a rule.");
            hides = GesNetworkStore.Hides(handle, views[read].Projected is not null, views.Count, lines);
        }

        if (type.Versioned && hides)
            throw Error(Code.InvalidHandle, route.RootOffset, $"'{route.Root}' pins a version of {written} to a side whose view of it carries no version; leave out '~'.");
    }

    // A rate in microseconds, rounded up: a time quantity greater than zero and at most 3600 seconds.
    private long RateMicroseconds(GesSchemaValueSyntax value)
    {
        var micros = Microseconds(value, "A rate", Code.InvalidRoute, MaximumRateMicroseconds).Up;
        if (micros <= 0) throw Error(Code.InvalidRoute, value.Offset, "A rate is greater than zero.");
        if (micros > MaximumRateMicroseconds) throw Error(Code.InvalidRoute, value.Offset, "A rate is at most 3600s.");
        return micros;
    }

    // A time quantity, a literal or a constant, in microseconds rounded down and up: -1 for a negative one and some number
    // above the maximum for one beyond it.
    private (long Down, long Up) Microseconds(GesSchemaValueSyntax value, string what, string code, long maximum)
    {
        var literal = Constant(value);
        if (literal.Unit != GesQuantityUnit.UnitSecond || literal.IsPercent)
            throw Error(code, value.Offset, $"{what} is a time quantity.");
        var micros = literal.Value.Significand;
        if (micros < 0) return (-1, -1);
        // The literal is significand × 10^exponent seconds, so significand × 10^(exponent + 6) microseconds.
        var shift = literal.Value.Exponent + 6;
        var remainder = false;
        for (var step = 0; step < shift && micros <= maximum; step++) micros *= 10;
        for (var step = 0; step < -shift && micros != 0; step++)
        {
            remainder |= micros % 10 != 0;
            micros /= 10;
        }

        return (micros, remainder ? micros + 1 : micros);
    }
}
