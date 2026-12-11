// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * The GameEventScript network client (specs/Network.md) for browsers and Node.js: a client end over a message transport
 * such as WebSocket, with reliable, latest and bulk delivery, ticks, topics with deltas and transfers with Deflate.
 * Networks are bound from the generation layout that `ges schema layout` prints. Without GES encryption, stores and
 * datagrams; a `wss:` WebSocket protects the session.
 * @packageDocumentation
 */

export { GesBoundNetwork, type GesNetworkRoute } from "./bound-network.js";
export { GesNetworkClientEnd } from "./client-end.js";
export { GesNetworkConnection } from "./connection.js";
export type { GesNetworkConnector, GesNetworkEndEvent, GesNetworkEndEventKind, GesNetworkEndHandler, GesNetworkLink } from "./end.js";
export { GesNetworkMemoryTransport, GesNetworkMessageConnector, type GesNetworkMessageTransport, type GesNetworkMessageTransportState } from "./message-link.js";
export {
    GesNetworkCodes,
    GesNetworkOptions,
    type GesNetworkEvent,
    type GesNetworkEventKind,
    type GesNetworkSecurity,
    type GesNetworkSendStatus,
    type GesNetworkState,
    type GesNetworkTransport,
} from "./types.js";
export { GesNetworkWebSocketConnector, GesNetworkWebSocketTransport, type GesWebSocketLike } from "./websocket.js";
