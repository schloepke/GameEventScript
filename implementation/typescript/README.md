<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GameEventScript TypeScript port

> **Since: 0.7.0** — development only; no npm package is published.

A client-side runtime and network client for browsers and Node.js. It holds the GameEventScript values and messages,
reads and writes message/value JSON V1 and connects to a GameEventScript network server, so that a game client can
exchange messages with it. It has no compiler, VM or host and runs no scripts.

## Scope

Values and JSON, `@gameeventscript/runtime`:

- The value model with the normalization, equality, hashing and ordering rules of every port: Nothing, Boolean,
  Number (exact Int64 as `bigint`, binary64 as `number`), quantities, Percentage, Text, Tag, Bytes, List, Map,
  Record, Vector, Point, Range, built-in Series (data only), Dice, Message, Handler, handler set, type and handle.
- The quantity unit table, generated from the C# Syntax table by `scripts/generate-typescript-units.py`.
- `GesTypeReference`, `GesMessageSignature`, `GesHandlerSet`, `GesHandle` (text form, parsing, ordering) and
  `GameEventScriptMessage`.
- Message and value JSON V1 exactly as [specs/MessageFormat.md](../../specs/MessageFormat.md) defines it.

Network client, `@gameeventscript/network` ([specs/Network.md](../../specs/Network.md)), and its runtime parts:

- `GesBitReader`, `GesBitWriter`, `GesWireRules` and `GesSchemaDelta` in the runtime, ported from C#, with 64-bit wire
  values as `bigint`; binary64 fields move as `number` (`writeBinary64`, `readBinary64`). `GesSchemaLayout` reads the generation layout JSON
  ([specs/Schemas.md#generation-layout](../../specs/Schemas.md#generation-layout)) losslessly, and also the model layout
  (`ges schema layout --model <group>`, `isModel`), which serves the computed fields but no binding, handle type or network.
- `GesBoundNetwork.fromLayout`/`fromLayoutText` binds a network from that layout; there is no schema parser in the
  client.
- `GesNetworkConnection` (client only): handshake, acknowledgements, keepalive, timeout and close; reliable, latest and
  bulk delivery; ticks; topics with deltas; transfers with Deflate (an exact port of the C# encoder and decoder, not
  `CompressionStream`, so compressed bytes are identical and the API stays synchronous). Security is always `none`:
  a `retry` with a key closes with `network.insecure`.
- `GesNetworkClientEnd`: a connection, a connector and a clock, driven by `poll(handler)`; sends before the handshake
  wait in the end. Connectors are injectable: `GesNetworkMessageConnector` drives any `GesNetworkMessageTransport`,
  `GesNetworkWebSocketConnector` uses the global `WebSocket` (binary messages, `arraybuffer`, no subprotocol) and
  `GesNetworkMemoryTransport.pair()` connects in memory. With a `GesNetworkReconnect` policy the end opens a new
  transport after a lost transport, a timeout or a restarting server and reports `reconnecting` and `reconnected`
  ([reconnecting](../../specs/Network.md#reconnecting)). An attempt of a policy with `resume` (the default) presents the
  resume key of a server with a resume window and the received counts in its hello; when the server's host resumes,
  `reconnected` has `resumed: true`, both sides send again what the other lacks, and caches, subscriptions and open
  change requests stay; otherwise the attempt is a new session ([resuming](../../specs/Network.md#resuming)). A
  reloaded page has lost its end and connects as a new session with the token the page kept
  ([recipe](../../docs/guide/Network.md#10-reconnect-and-resume)). The client
  has no test key seed, so the jitter comes from `crypto.getRandomValues`.
- Times are microseconds as `number` (safe integers up to 2^53 µs, about 285 years) from a `GesClock`;
  `GesSystemClock` reads `performance.now()`, `GesVirtualClock` moves only when advanced. A deadline of
  `Number.MAX_SAFE_INTEGER` means none.

Stores the server owns ([specs/Network.md#stores](../../specs/Network.md#stores)):

- `GesBoundNetwork.stores` lists each store with its channel, side, view schema and whether it sends state and accepts
  changes; the layout must hold each store's view (`ges schema layout --root <view>`).
- `GesNetworkConnection.store(type)` returns the store's `GesNetworkCache`: `fetch(module)` asks for an index and
  requests what the cache lacks, `resolve(handles)` (also on the connection, across stores), `subscribe`/
  `unsubscribe`/`subscription` for a `GesSubscriptionTarget` (store, root or entry), `requestChange` and `compensate`.
  Answers arrive as connection events whose `store` field holds a `GesStoreEvent` (`updated`, `changeAnswered`,
  `compensationAnswered`, `subscriptionRefused`); the cache's listeners hear them when the embedding takes the event.
  The `removed` and `evicted` lists of an `updated` event hold `GesStoreRemoval` values with the handle and a
  `GesStoreRemovalReason` (`missing`, `notVisible`, `removed`, `unlisted` or `evicted`). A `changeAnswered` event carries
  the reason, detail, parked conflicts and `issues`, one `GesChangeIssue` `{ operation, detail }` per operation of the
  request that a rejection names (`detail` `""` for none).
  Entries over `maxStoreBytes` are evicted least recently used and forgotten towards the owner; `maxSubscriptions`
  and `maxSubscribedBytes` bound the subscriptions.
- Each view of an `owns` block is a store with a cache of its own: `store("Workflow", "WorkflowPublic")`, without a name
  the full state or else the only view. `readStore(handle)` gives the cache of the nearest view a handle reads by the
  projection it carries, which decoding takes from the field. A `GesSubscriptionTarget` may name a view;
  `GesNetworkConnection.subscribeStore(target)` refuses an unlisted one with `notShared`, without asking the owner. The
  entries of a projection among several views carry no version. `requestChange` of a cache changes through its view; an
  operation's `projection` names another one, and `path` names the place in the state, also where the view renames it
  ([change paths](../../specs/HostRuntime.md#change-paths), [rights to change](../../specs/Network.md#rights-to-change)).
  It is one text: `"hp"`, `"tags[2]"` with the one-based element, or a nested place such as `"card.bio"` or
  `"steps[3].name"`; no `path` means the whole entry.
- A view reads a cache through the `GesStoreSource` interface (`entries`, `entry`, `module`, `handles`, `listen`), whose
  `GesStoreEntry` holds the handle with its version, the view state as a Record, its full record, entry hash and
  native version (the content hash for a type versioned by `hash(#ges)`). `GesStaticStore` (see static stores below) implements the same interface.
- A store the client owns is answered as an owner without objects: an empty index, missing entries, subscriptions
  that wait, change requests `noRight` or `notOwned`, compensations `notFound`. Owning objects on the client is not
  supported; `ges schema generate --language typescript` for such a network warns with `generate.clientOwnedStore`.

```ts
const cache = connection.store("Unit");
const stop = cache.listen((event) => {
    if (event.kind === "updated") for (const handle of [...event.added, ...event.changed]) render(cache.entry(handle)!.value);
});
cache.fetch("fleet");                                  // index of module fleet, then the missing entries
cache.subscribe(GesSubscriptionTarget.store("Unit"));  // pushed changes from now on
cache.requestChange(1, [{ verb: "set", typeName: "Unit", entry: GesHandle.parse("@Unit:fleet.alpha"), path: "hp", operand: GesValue.integer(5n) }]);
// later: connection.nextEvent() (or the client end's poll) delivers storeUpdated / changeAnswered to the listener
```

Generated schema code ([specs/Schemas.md#typescript](../../specs/Schemas.md#typescript)):

- `ges schema generate --language typescript` (both CLIs, identical output) writes ES modules that import only these two packages:
  wire records with `write`/`read`, deltas and keyed lists, models with `toGesValue`/`fromGesValue` and
  `toJson`/`fromJson`, tag sets, unions, message sets with `dispatch`, handles and, for a network root, the typed client
  end `Game.Client`, whose bound network comes from the layout the module embeds.
- `Generated` holds the checked-in output for the fleet, network, network views, tree, geometry, computed, radar, store and views fixtures,
  which the C# Generator tests and `scripts/compare-schema-generation.py` require current; `scripts/test-generated-schemas.py`
  compiles the TypeScript output of every corpus schema and runs its bytes through a harness.
- An `optional` List of a model stays `undefined` unless given and never becomes `[]`: `toGesValue` leaves it out, and
  `fromGesValue` and `equals` keep absent and empty apart, since a present covering List is checked against its handler
  even when empty. A required List starts as `[]`. `packages/network/tests/model/optional-list-model.test.ts` pins this
  on `Generated/ViewsModel.ts` and `Generated/TreeModel.ts`.

```ts
const client = Game.Client.connect(new GesNetworkWebSocketConnector("wss://example.test/game"));
client.sendCommands({ member: "move", value: Object.assign(new Move(), { x: 12 }) });
client.poll((event) => {
    if (event.kind === "world") render(event.value.x);
});
```

Static stores ([specs/Documents.md#store-exports](../../specs/Documents.md#store-exports)):

- `ges store export <store files> --schema <schemas> [--store @Type] [--format json] [-o file]` (C# and Swift CLIs,
  identical bytes) reads store files as `ges document check` does and writes one JSON document: per handle type its
  entries in id order, each with the handle and its version, the state as a value JSON V1 value object and the content
  hash. Internal types never leave their host and are not exported.
- `GesStaticStore.read(json)` in `@gameeventscript/network` returns one store per exported type. It is a
  `GesStoreSource` with the requests of `GesNetworkCache`: reads work, `fetch(module)` and `resolve(handles)` answer at
  once with the entries, `subscribe` holds a subscription without effect, listeners never hear an event, and
  `requestChange`/`compensate` throw `GesStoreError` with the stable code `store.readOnly`. Entries carry the content
  hash from the export, an empty `encoded` and no native version. A malformed export throws `GesMessageFormatError`
  (`message.invalidJson`, `message.unsupportedVersion`, `message.invalidValue`); each handle and state is decoded under
  the value JSON limits, the document as a whole has none.
- The module imports nothing of the connection, so a client that reads only static stores bundles it with the runtime
  alone (about 33 KB min+gzip); `GesValueJson` in the runtime reads documents that embed value objects.
- `conformance/fixtures/StoreExport/export.json` is the C# export of the fixture stores, which
  `scripts/compare-store-export.py` keeps current and equal to the Swift CLI's; a test reads it with the generated
  `Generated/StoreModel.ts`.

```ts
const [hulls, units] = GesStaticStore.read(await (await fetch("/data/stores.json")).text());
const scout = Unit.fromGesValue(units.entry("scout")!.value);       // generated model
for (const entry of units.module("drone")) render(Unit.fromGesValue(entry.value));
```

Schema values, in the runtime rather than in generated code:

- `GesSchemaValues.decode(schema, bytes)` turns the full record of a bound schema into a Record, a message into a
  `GameEventScriptMessage` value (arguments in signature order under their labels, `_` for an unlabeled one, Nothing
  for an absent optional one; set tags in declared order) and a message set into the Message of the member it carries;
  a set with parameters gives a Message of the set's name with the parameters and the argument `message`. An absent
  optional record field holds Nothing, as in C# and Swift. Computed fields are derived from the expressions the
  generation layout carries (`computed.ts`, the virtual machine's Int64 and binary64 rules; Box, Disc and Poly fail with
  `GesApiError`); `decodeState` leaves them out, `GesSchemaLayout.withComputedFields` adds them to a stored value, and
  cache entries and `GesStaticStore.read(json, layout)` hold them. A model layout carries the same expressions, so
  `GesStaticStore.read(json, GesSchemaLayout.parse(modelLayoutText))` derives the same fields as a generation layout.
- `GesSchemaEncoder` in the entry point `@gameeventscript/runtime/encode` writes a Record, Map or Message as the full
  record, byte-identical to C# `GesSchemaValues.Encode`: defaults, optional fields, unions (also by unit), Lists, Maps,
  handles, tags, flags, quantities and message sets with their parameters, and the same `wire.*` codes and paths for a
  value that does not fit. It is an entry point of its own so that a client that only receives does not bundle it
  (about 4 KB min+gzip on top of the runtime). Box, Disc and Poly fields encode with `wire.typeMismatch`.
- `GesChangeBase.of(layout, typeName, state, path)` in the same entry point computes the
  [change base](../../specs/HostRuntime.md#change-bases) of an entry or a place in it from the state a client read,
  as C# `GesChangeBase.Of` and a host do: up to 8 encoded bytes, else their FNV-1a 64 hash, or for a state that reaches
  a parameter the hash of its normalized value JSON. The layout must hold the handle type and its state schema
  (`--root <Network> --root <State>`). A whole-entry base needs every stored field of the state, optional ones aside;
  a draft or projection that leaves one out is a `GesApiError`. The type `GesChangeBase` belongs to the runtime; the network's
  `GesChangeOperation.base` takes it.
- Date and time values: `GesInstant`, `GesDateTime`, `GesDate`, `GesTime`, `GesYearWeek`, `GesYearMonth` and
  `GesDuration` hold the count of their type as a `number` (all lie below 2^53), with their year, month, day and time
  parts, the canonical text of `toString()` and `parse(text)`, which takes only that text, as value JSON does. Schema
  values, the encoder and generated code read and write them. The entry point `@gameeventscript/runtime/time` reads every
  ISO form (`readDate("2026W513")`), makes values from their parts (`dateFrom({ year: 2026, month: 12, day: 16 })`,
  `durationFrom({ hours: 36 })`), gives the weekday and ISO week and adds the arithmetic and comparison of the language
  (`add`, `subtract`, `multiply`, `compare`, `min`, `max`, `clamp`, ...); a client that only shows values does not bundle
  it, which keeps the core within its size budget.
- `GesLeaseView` in the entry point `@gameeventscript/network/lease` is the client's side of a
  [lease](../../specs/Network.md#lease-views): whether this client, somebody else or nobody works on an entry, with the requests that
  take, keep and return the lease. A client without leases does not bundle it (about 1.7 KB min+gzip on top of the network client).
- The corpus is the oracle: the adapter advertises the optional capabilities `schema-values`, `schema-computed`, `change-bases` and `temporal`
  and answers the codec cases and the change bases of `schemaApi` against generation layouts that the C# fixture exporter
  computes for their sources.

```ts
import { GesSchemaValues, GesValue } from "@gameeventscript/runtime";
import { GesSchemaEncoder } from "@gameeventscript/runtime/encode";

// A received message of a route, as a GES Message.
const message = GesSchemaValues.decode(network.roots[event.route]!, event.payload).messageValue!;
// UpdateProfile(card) as the bytes of the route's message.
const bytes = GesSchemaEncoder.encode(network.roots["UpdateProfile"]!, GesValue.message(updateProfile));
```

Packages and gates:

- Both packages carry their npm metadata ([specs/PublicApi.md#typescript](../../specs/PublicApi.md#typescript)): the
  shared release version, an `exports` map with type declarations, `"sideEffects": false` (the runtime's apart from its entry point `time`), Node.js 20 or later, a README
  each and Apache-2.0. `@gameeventscript/network` imports the runtime by its package name; in the workspace,
  `tsconfig.base.json` maps both names to the sources and `scripts/link-output.mjs` resolves them in the compiled output.
  The manifests stay `private` and nothing publishes them
  ([Packages](../../docs/guide/distribution/Packages.md)).
- `scripts/stage-typescript-packages.py` stages both below `artifacts/typescript/npm` and requires the release version,
  the exact `npm pack --dry-run` file list, imports that stay in the package or name a dependency, and a consumer that
  imports both by name. With `--build --pack` it also compiles the workspace and writes both tarballs, so a project can
  install the packages from a checkout before they are published
  ([Packages](../../docs/guide/distribution/Packages.md)).
- Size budgets in min+gzip bytes: the runtime at most 32,768 (32 KiB), runtime and network client at most 62,464
  (61 KiB), runtime, network client and encoder entry point at most 67,584 (66 KiB), both client budgets 2 KiB larger
  since reconnecting, the network client's another 1 KiB since it reads several views of a handle type, and all three 2 KiB
  larger since date and time values, the network client's another 2 KiB of headroom for fixes after 0.7.0, the encoder's another 2 KiB of headroom since failures; `test-typescript.sh` fails above them and prints the headroom. It also prints the runtime with the encoder entry point, the runtime with the time entry point, the runtime with the handle ids and runtime and network client with the lease view, which have no budget of their own.
- The TypeScript CI workflow (`.github/workflows/typescript-ci.yml`) runs `test-typescript.sh --ci` on Node.js 20 and
  22 when the port, its scripts, the corpus or the C# pieces of the network replay change.
- `scripts/verify-port-names.py` checks every name the entry points export against the C# types
  ([port conventions](../PortConventions.md#typescript-client)).

Outside the client: compiling, executing, `parse` and other GES literal parsing, reading `.gesd` documents, external
values and types, server roles, GES encryption, the datagram transport and stores the client owns with objects.

Names follow the C# and Swift ports in TypeScript spelling (Swift's lowercase members are the model): types keep their
names, members are camelCase, factories are static (`GesValue.integer(5n)`), and every error derives from `GesError`;
`GesMessageFormatError.code` carries the stable `message.*` codes.

## Layout

| Path | Content |
| --- | --- |
| `packages/runtime/src` | `@gameeventscript/runtime`; `index.ts` is the entry point, `encode.ts` the entry point `@gameeventscript/runtime/encode`, `time.ts` the entry point `@gameeventscript/runtime/time`, `handle-id.ts` the entry point `@gameeventscript/runtime/handle-id` |
| `packages/runtime/tests` | `node:test` unit tests for what the shared corpus does not cover |
| `packages/network/src` | `@gameeventscript/network`; `index.ts` is the entry point, `lease.ts` the entry point `@gameeventscript/network/lease` |
| `packages/network/tests` | `node:test` unit tests: varints, Deflate, SHA-256, retries, polls, WebSocket connector, stores, static stores, lease views; `model` reads the store export with generated models and drives the generated client of a network with several views |
| `conformance-adapter/src` | private Node adapter for the Python Conformance runner (`valueApi`, `messageApi`, `networkApi`, the codec cases of `schemaApi`) |
| `Generated` | checked-in `ges schema generate --language typescript` output of the SchemaGeneration fixtures |
| `types/node.d.ts` | the few Node.js declarations the tests and the adapter use |
| `scripts/link-output.mjs` | marks the compiled output as ES modules and resolves the package names in it |

The workspace uses npm workspaces, ECMAScript modules, TypeScript `strict` with target ES2022 and no runtime
dependencies. Its only dev dependencies, `typescript` and `esbuild`, are pinned exactly in `package-lock.json`.
Compiled output goes to `artifacts/typescript`, never into the source tree.

## Build and test

Requires Node.js 20 or later.

```sh
cd implementation/typescript
npm ci
npm run build    # tsc -b into artifacts/typescript
```

`scripts/test-typescript.sh` (from the repository root) installs the dev dependencies when needed (`--ci` always runs
`npm ci`), checks the generated unit table, compiles, runs the unit tests, exports the network and schema fixtures,
runs the shared `valueApi`, `messageApi`, `networkApi` and `schemaApi` corpus with the Node adapter, runs the static
store test with generated models, stages the npm packages and measures the min+gzip sizes of the runtime bundle, of
runtime and network client together (without the static store, which such a client tree-shakes away), of runtime and
the static store, of runtime with the encoder, of runtime with the handle ids (`@gameeventscript/runtime/handle-id`), of runtime with the time entry point, of runtime, network client and lease view and of runtime, network client and encoder, failing above the size
budgets. The adapter advertises `value-api`, `message-api`, `network-api`, `network-server-end`, `network-resume`,
`network-store-views`, `network-leases`, `network-id-values`, `schema-values`, `schema-computed`, `change-bases` and `temporal`, the server end, resume and lease ones because the recorded
C# server stands in for the server end, the resuming server and the owner of the leases; cases that require the optional capabilities `literal-parsing`,
`external-values`, `network-datagram`, `network-encryption`, `network-client-stores` or `network-id-spelling`, and the
`schemaApi` cases outside the codec and the change bases (missing `schema-api`), are reported as skipped, with their count per capability,
and every other case must pass.

The `schemaApi` codec and change base cases need .NET 10 too: `scripts/prepare-schema-fixtures.py` selects them and
the C# fixture exporter (`--schema`) writes the generation layout of each case's root, after its network for a change
base, for its sources and parameters below
`artifacts/typescript/schema-fixtures`, with a manifest bound to each Markdown document's SHA-256 (`--check` fails on
a stale export). The adapter binds the root from that layout and encodes, decodes or computes the base; the expected
bytes, values and bases come only from the corpus.

The network replay needs .NET 10. A networkApi case has two sides, and the client has no server. So
`scripts/prepare-network-fixtures.py` selects the cases without an optional network capability other than
`network-server-end`, `network-resume`, `network-store-views`, `network-leases` and `network-id-values`, and the C# fixture
exporter (`--network`) runs each twice: once as the C# adapter does, and once over a recording proxy of the server and
a copy of the network simulator that records its drawn delays. Both traces must be equal. It writes the unchanged
case input, the client's generation layout (with each store's view as a further root), the value JSON of the GES
literals in the client's change steps and the server recording, whose store steps and store events carry the C#
adapter's trace lines, below `artifacts/typescript/network-fixtures`; with `serverEnd` the recording holds the server
end, whose events, resumptions included, arrive as its trace lines after each step,
with a manifest bound to each Markdown document's SHA-256 (`--check` fails on a stale export). The adapter replays the
server: each call, argument and received packet of the TypeScript run must match the recording, and every recorded
call must be made, else the case ends with status `error` and a detail. The recording holds no client result; the
trace and client state come from the TypeScript client and are checked against the corpus as for every adapter.

To run the corpus by hand after a build:

```sh
python3 conformance/runner/main.py run --kind valueApi \
    --adapter node artifacts/typescript/conformance-adapter/src/main.js
```
