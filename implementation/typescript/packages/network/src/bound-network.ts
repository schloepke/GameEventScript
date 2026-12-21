// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// A network bound with its parameters, read from the generation layout (specs/Schemas.md#generation-layout) that
// `ges schema layout <files> --root <Network>` prints: the network hash, the routes, the bound root of each route and
// the stores (specs/Network.md#stores) with the bound view of each store the client receives.

import { GesApiError, GesSchemaLayout, GesWireRules, type GesBoundSchema, type GesHandle, type GesLayoutHandleType, type GesLayoutRoute } from "@gameeventscript/runtime";

/** One route of a bound network. */
export interface GesNetworkRoute extends GesLayoutRoute {
    /** The channel that carries the route's frames: its index plus one. */
    readonly channel: number;
}

/**
 * A store of a bound network (specs/Network.md#stores), as C# and Swift `GesNetworkStore`: the objects of one handle type
 * that one side owns, as the other side reads them through one view. Each view of an `owns` block is a store of its own;
 * without such a block, every owned type with state is a store, in the order of the `owns` routes. The stores of attached
 * types follow by name: one per `attached` line of a block, and without a block one per type with state attached to the owned
 * root that a route root, a store view or a `subscribes` route reaches (specs/Network.md#attached-types).
 */
export interface GesNetworkStore {
    /** The store's position among the network's stores, counting from 0. */
    readonly index: number;
    /** The store's channel on the wire: the route count plus its index plus 1. */
    readonly channel: number;
    /** The handle type whose objects the store holds. */
    readonly type: GesLayoutHandleType;
    /** The side that owns the objects and answers requests. */
    readonly side: "client" | "server";
    /** The projection the other side reads, without `:`; empty for the state schema. */
    readonly projection: string;
    /** With several views of the type, the further projections whose handles read this view (specs/Network.md#reading-handles). */
    readonly readBy: readonly string[];
    /** Whether the store hides the version of a versioned type: its entries carry none. */
    readonly hidesVersion: boolean;
    /**
     * The view the side that does not own the store reads, bound with the layout's parameters: the projection, or else
     * the state schema; the encoding of each entry.
     */
    readonly view: GesBoundSchema;
    /** Whether the owner sends the view state with each handle its routes carry (`sending state`). */
    readonly sendsState: boolean;
    /** Whether the owner takes change requests to the store's entries from the other side (`accepting changes from`). */
    readonly acceptsChanges: boolean;
    /** Whether the side that does not own the store subscribes to it as a whole on every connection (`subscribes`). */
    readonly subscribed: boolean;
}

const maximumBytes = 1 << 30;

/**
 * A network bound with the parameters of its generation layout: what a connection needs to say hello, to check its
 * routes and to keep its stores. Create it with {@link GesBoundNetwork.fromLayout} or {@link GesBoundNetwork.fromLayoutText}.
 */
export class GesBoundNetwork {
    /** The network's name, without `:`. */
    readonly name: string;
    /** The network hash, which the hello carries. */
    readonly hash: bigint;
    /** The routes in route order. */
    readonly routes: readonly GesNetworkRoute[];
    /** The bound root of each route, in route order; its binding hash goes into the hello. */
    readonly roots: readonly GesBoundSchema[];
    /** The stores in store order. */
    readonly stores: readonly GesNetworkStore[];
    /** @internal The largest store frame either side sends; 0 without stores. */
    readonly storeFrameLimit: number;
    /**
     * @internal Per route, whether a reliable or latest route's root reaches a handle of a store its side owns and
     * sends the state of (specs/Network.md#sending-state).
     */
    readonly carriesState: readonly boolean[];
    /** @internal The attached types of the server that the network reaches without a line for them in their root's block. */
    readonly unshared: ReadonlySet<string>;

    /** Creates the network from its parts; the factories read them from a layout. */
    constructor(
        name: string,
        hash: bigint,
        routes: readonly GesLayoutRoute[],
        roots: readonly GesBoundSchema[],
        stores: readonly Omit<GesNetworkStore, "index" | "channel">[] = [],
        carriesState: readonly boolean[] = [],
        unshared: ReadonlySet<string> = new Set(),
    ) {
        if (routes.length !== roots.length) throw new GesApiError("Every route has one root.");
        if (routes.length < 1 || routes.length > 64) throw new GesApiError("A network has 1 to 64 routes.");
        this.name = name;
        this.hash = hash;
        this.routes = Object.freeze(routes.map((route) => Object.freeze({ ...route, channel: route.index + 1 })));
        this.roots = Object.freeze([...roots]);
        this.stores = Object.freeze(stores.map((store, index) => Object.freeze({ ...store, index, channel: routes.length + index + 1 })));
        this.storeFrameLimit = frameLimitOf(this.stores);
        this.carriesState = Object.freeze(routes.map((_, index) => carriesState[index] === true));
        this.unshared = unshared;
    }

    /**
     * The store of a handle type's view, or undefined: exactly the one that shows the named view, a projection or the state
     * schema; without a name the full state, else the only view (specs/Network.md#choosing-a-view).
     */
    findStore(typeName: string, view = ""): GesNetworkStore | undefined {
        const stores = this.stores.filter((store) => store.type.name === typeName);
        return stores.find((store) => (view === "" ? store.projection : store.view.name) === view) ?? (view === "" && stores.length === 1 ? stores[0] : undefined);
    }

    /**
     * The store a handle reads by the projection it carries, the nearest listed view, or undefined without one
     * (specs/Network.md#reading-handles).
     */
    readStore(handle: GesHandle): GesNetworkStore | undefined {
        return readStore(this.stores, handle.typeName, handle.projection);
    }

    /**
     * Binds the network of a parsed generation layout: an object from `JSON.parse` (integers up to 2^53) or a
     * {@link GesSchemaLayout}. Without a name the layout must hold exactly one network. The view of every store, its
     * projection or else its state schema, must be a type of the layout: generate it with each view's name as a further
     * root, such as `ges schema layout game.gess --root Game --root UnitPublic --root Contact`; a missing view is a
     * GesApiError naming it.
     */
    static fromLayout(layout: unknown, networkName?: string): GesBoundNetwork {
        const schemas = layout instanceof GesSchemaLayout ? layout : new GesSchemaLayout(layout);
        const network = schemas.network(networkName);
        const roots = network.routes.map((route) => schemas.schema(route.root));
        // The stores: owned types with state in the order of the owns routes, then reached attached types by name.
        const owned = new Map<string, (typeof network.owners)[number]>();
        for (const owner of network.owners) owned.set(owner.handle, owner);
        const listed = network.stores.length > 0;
        const subscribed = new Set(network.subscriptions.map((subscription) => subscription.handle));
        const stores: Omit<GesNetworkStore, "index" | "channel">[] = [];
        const viewOf = (type: GesLayoutHandleType, projection: string): GesBoundSchema => {
            const name = projection !== "" ? projection : type.state;
            if (!schemas.hasType(name))
                throw new GesApiError("The layout lacks the view :" + name + " of the store of @" + type.name + "; generate the layout with --root " + name + ".");
            return schemas.schema(name);
        };
        for (const store of network.stores) {
            const type = schemas.handleType(store.handle);
            const projection = store.view === type.state ? "" : store.view;
            stores.push({
                type,
                side: store.side,
                projection,
                readBy: store.readBy,
                hidesVersion: store.withoutVersion,
                view: viewOf(type, projection),
                sendsState: store.sendingState,
                acceptsChanges: store.acceptingChanges,
                subscribed: store.subscribed,
            });
        }
        const declarations = [...network.routes.map((route) => route.root), ...stores.map((store) => store.view.name)];
        const unshared = new Set<string>();
        for (const owner of listed ? [] : network.owners) {
            const type = schemas.handleType(owner.handle);
            if (type.state === "") continue;
            stores.push({
                type,
                side: owner.side,
                projection: owner.projection,
                readBy: [],
                hidesVersion: false,
                view: viewOf(type, owner.projection),
                sendsState: owner.sendingState,
                acceptsChanges: owner.acceptingChanges,
                subscribed: subscribed.has(type.name),
            });
            declarations.push(owner.projection !== "" ? owner.projection : type.state);
        }
        const attached = new Map<string, GesLayoutHandleType>();
        const reach = (type: GesLayoutHandleType): void => {
            if (type.form !== "attached" || type.state === "" || !owned.has(type.root) || attached.has(type.name)) return;
            if (listed) {
                // The layout lists every store, so an attached type without one has no line in its root's block.
                if (owned.get(type.root)!.side === "server" && !stores.some((store) => store.type.name === type.name)) unshared.add(type.name);
                return;
            }
            attached.set(type.name, type);
            viewOf(type, "");
            declarations.push(type.state);
        };
        for (const subscription of network.subscriptions) reach(schemas.handleType(subscription.handle));
        const visited = new Set<string>();
        for (let next = 0; next < declarations.length; next++)
            for (const { handle } of schemas.reachedHandles(declarations[next]!, visited)) reach(schemas.handleType(handle));
        for (const name of [...attached.keys()].sort(GesWireRules.compareText)) {
            const type = attached.get(name)!;
            const root = owned.get(type.root)!;
            stores.push({
                type,
                side: root.side,
                projection: "",
                readBy: [],
                hidesVersion: false,
                view: viewOf(type, ""),
                sendsState: root.sendingState,
                acceptsChanges: root.acceptingChanges,
                subscribed: subscribed.has(name),
            });
        }
        const carriesState = network.routes.map(
            (route) =>
                route.deliveryClass !== "bulk" &&
                schemas.reachedHandles(route.root).some(({ handle, projection }) => {
                    const store = readStore(stores, handle, projection);
                    return store?.sendsState === true && store.side === route.side;
                }),
        );
        return new GesBoundNetwork(network.name, network.hash, network.routes, roots, stores, carriesState, unshared);
    }

    /** Binds the network of generation layout JSON text, keeping every integer exact. */
    static fromLayoutText(text: string, networkName?: string): GesBoundNetwork {
        return GesBoundNetwork.fromLayout(GesSchemaLayout.parse(text), networkName);
    }
}

// The store a handle of a type with this projection reads: the only view, else the one that shows or is read by it.
function readStore<Store extends Pick<GesNetworkStore, "type" | "projection" | "readBy">>(stores: readonly Store[], typeName: string, projection: string): Store | undefined {
    const views = stores.filter((store) => store.type.name === typeName);
    return views.length === 1 ? views[0] : views.find((store) => store.projection === projection || store.readBy.includes(projection));
}

// The largest store frame of a network: room for its largest entry and a header, at least 64 KiB; 0 without stores.
function frameLimitOf(stores: readonly GesNetworkStore[]): number {
    if (stores.length === 0) return 0;
    let limit = 65536;
    for (const store of stores) {
        const longest = Math.max(store.type.id.isText ? store.type.id.maxLength : 0, store.type.part?.isText === true ? store.type.part.maxLength : 0);
        const key = 1 + Math.max(10, 5 + Math.min(longest, maximumBytes));
        // An identity of two keys, the form, the content hash, a native version and the payload with its length.
        const entry = 2 * key + 1 + 32 + 34 + 10 + Math.min(store.view.maxByteCount, maximumBytes);
        limit = Math.max(limit, entry + 512);
    }
    return Math.min(limit, maximumBytes);
}
