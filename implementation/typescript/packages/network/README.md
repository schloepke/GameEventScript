<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# @gameeventscript/network

> **Since: Unreleased** — prepared for npm; not published yet.

The client end of a GameEventScript network session for browsers and Node.js 20 or later: handshake, reliable, latest
and bulk delivery, ticks, topics with deltas, transfers with Deflate and the caches of the stores the server owns,
over a WebSocket (`GesNetworkWebSocketConnector`) or any message transport. `GesStaticStore` reads a store export of
`ges store export` without a connection. It depends only on
[`@gameeventscript/runtime`](https://www.npmjs.com/package/@gameeventscript/runtime) of the same version.

Generated code (`ges schema generate --language typescript`) gives a network root a typed client end:

```ts
import { GesNetworkWebSocketConnector } from "@gameeventscript/network";
import { Game } from "./Game.js"; // generated

const client = Game.Client.connect(new GesNetworkWebSocketConnector("wss://example.test/game"));
client.poll((event) => { /* typed events */ });
```

`GesLeaseView` of the entry point `@gameeventscript/network/lease` shows who works on an entry and takes, keeps and returns the
[lease](https://github.com/schloepke/GameEventScript/blob/main/specs/Network.md#lease-views) of this client:

```ts
import { GesSubscriptionTarget } from "@gameeventscript/network";
import { GesLeaseView } from "@gameeventscript/network/lease";

const lease = new GesLeaseView(client.end.connection, "WorkflowLease", workflow); // a handle of the entry
client.end.connection.store("WorkflowLease").subscribe(GesSubscriptionTarget.entry(lease.lease));
lease.onChange = () => render(lease.state, lease.holder);
lease.acquire();
```

The client speaks security `none`; protect the session with `wss:`. GES encryption, datagrams and stores the client
owns with objects are not part of this package. The package is an ES module with type declarations and
`"sideEffects": false`: a client that imports only `GesStaticStore` leaves the connection out of its bundle.

- API: [specs/PublicApi.md#typescript](https://github.com/schloepke/GameEventScript/blob/main/specs/PublicApi.md#typescript)
- Network contract: [specs/Network.md](https://github.com/schloepke/GameEventScript/blob/main/specs/Network.md)

Licensed under the Apache License 2.0.
