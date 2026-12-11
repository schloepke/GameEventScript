// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// A network bound with its parameters, read from the generation layout (specs/Schemas.md#generation-layout) that
// `ges schema layout <files> --root <Network>` prints: the network hash, the routes and the bound root of each route.

import { GesApiError, GesSchemaLayout, type GesBoundSchema, type GesLayoutRoute } from "../../runtime/src/index.js";

/** One route of a bound network. */
export interface GesNetworkRoute extends GesLayoutRoute {
    /** The channel that carries the route's frames: its index plus one. */
    readonly channel: number;
}

/**
 * A network bound with the parameters of its generation layout: what a connection needs to say hello and to check its
 * routes. Create it with {@link GesBoundNetwork.fromLayout} or {@link GesBoundNetwork.fromLayoutText}.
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

    /** Creates the network from its parts; the factories read them from a layout. */
    constructor(name: string, hash: bigint, routes: readonly GesLayoutRoute[], roots: readonly GesBoundSchema[]) {
        if (routes.length !== roots.length) throw new GesApiError("Every route has one root.");
        if (routes.length < 1 || routes.length > 64) throw new GesApiError("A network has 1 to 64 routes.");
        this.name = name;
        this.hash = hash;
        this.routes = Object.freeze(routes.map((route) => Object.freeze({ ...route, channel: route.index + 1 })));
        this.roots = Object.freeze([...roots]);
    }

    /**
     * Binds the network of a parsed generation layout: an object from `JSON.parse` (integers up to 2^53) or a
     * {@link GesSchemaLayout}. Without a name the layout must hold exactly one network. A network with `owns` or
     * `subscribes` routes needs stores, which this client does not have yet, and is rejected with a GesApiError.
     */
    static fromLayout(layout: unknown, networkName?: string): GesBoundNetwork {
        const schemas = layout instanceof GesSchemaLayout ? layout : new GesSchemaLayout(layout);
        const network = schemas.network(networkName);
        if (network.ownerCount > 0 || network.subscriptionCount > 0) throw new GesApiError("Networks with stores are not supported by this client yet.");
        return new GesBoundNetwork(network.name, network.hash, network.routes, network.routes.map((route) => schemas.schema(route.root)));
    }

    /** Binds the network of generation layout JSON text, keeping every integer exact. */
    static fromLayoutText(text: string, networkName?: string): GesBoundNetwork {
        return GesBoundNetwork.fromLayout(GesSchemaLayout.parse(text), networkName);
    }
}
