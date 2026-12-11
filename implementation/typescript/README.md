<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GameEventScript TypeScript port

> **Since: Unreleased** — development only; no npm package is published.

A client-side runtime for browsers and Node.js. It holds the GameEventScript values and messages and reads and writes
message/value JSON V1, so that a game client can exchange messages with a GameEventScript server. It has no
compiler, VM or host and runs no scripts.

## Scope

Phase A, `@gameeventscript/runtime`:

- The value model with the normalization, equality, hashing and ordering rules of every port: Nothing, Boolean,
  Number (exact Int64 as `bigint`, binary64 as `number`), quantities, Percentage, Text, Tag, Bytes, List, Map,
  Record, Vector, Point, Range, built-in Series (data only), Dice, Message, Handler, handler set, type and handle.
- The quantity unit table, generated from the C# Syntax table by `scripts/generate-typescript-units.py`.
- `GesTypeReference`, `GesMessageSignature`, `GesHandlerSet`, `GesHandle` (text form, parsing, ordering) and
  `GameEventScriptMessage`.
- Message and value JSON V1 exactly as [specs/MessageFormat.md](../../specs/MessageFormat.md) defines it.

Outside the client: compiling, executing, `parse` and other GES literal parsing, reading `.gesd` documents, external
values and types, and server roles. Later phases add a WebSocket network client, static stores and generated schema
code.

Names follow the C# and Swift ports in TypeScript spelling (Swift's lowercase members are the model): types keep their
names, members are camelCase, factories are static (`GesValue.integer(5n)`), and every error derives from `GesError`;
`GesMessageFormatError.code` carries the stable `message.*` codes.

## Layout

| Path | Content |
| --- | --- |
| `packages/runtime/src` | `@gameeventscript/runtime`; `index.ts` is the entry point |
| `packages/runtime/tests` | `node:test` unit tests for what the shared corpus does not cover |
| `conformance-adapter/src` | private Node adapter for the Python Conformance runner (`valueApi`, `messageApi`) |
| `types/node.d.ts` | the few Node.js declarations the tests and the adapter use |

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
`npm ci`), checks the generated unit table, compiles, runs the unit tests, runs the shared `valueApi` and `messageApi`
corpus with the Node adapter and reports the min+gzip size of the runtime bundle. The adapter advertises only
`value-api` and `message-api`; cases that require the optional capabilities `literal-parsing` or `external-values`
are reported as skipped, and every other case must pass.

To run the corpus by hand after a build:

```sh
python3 conformance/runner/main.py run --kind valueApi \
    --adapter node artifacts/typescript/conformance-adapter/src/main.js
```
