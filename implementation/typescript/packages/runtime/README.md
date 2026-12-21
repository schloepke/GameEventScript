<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# @gameeventscript/runtime

> **Since: Unreleased** — prepared for npm; not published yet.

The GameEventScript client runtime for browsers and Node.js 20 or later, without dependencies: the immutable GES values
and messages, handles, type references and signatures, message/value JSON V1, the schema wire primitives
(`GesBitWriter`, `GesBitReader`, `GesWireRules`, `GesSchemaDelta`) and the generation layout that generated schema code
binds. It has no compiler, VM or host and runs no scripts.

```ts
import { GameEventScriptMessage, GesMessageArgument, GesValue } from "@gameeventscript/runtime";

const message = new GameEventScriptMessage("Unit_Move", [new GesMessageArgument("to", GesValue.integer(5n))]);
const json = message.toJson();
const same = GameEventScriptMessage.fromJson(json);
```

`GesSchemaValues.decode` turns the bytes of a bound schema, message or message set into a Record or Message; the
encoder lives in its own entry point, so a client that only receives does not bundle it:

```ts
import { GesChangeBase, GesSchemaEncoder } from "@gameeventscript/runtime/encode";

const bytes = GesSchemaEncoder.encode(schema, GesValue.message(updateProfile)); // byte-identical to C#
const base = GesChangeBase.of(layout, "Profile", readState, "name"); // the base of a change operation
```

Besides the main entry point and `encode`, the entry point `@gameeventscript/runtime/time` holds the full ISO 8601
reader and the arithmetic of the date and time values, and `@gameeventscript/runtime/handle-id` the handle ids of several values; a client bundles each only when it
imports it.

The package is an ES module with type declarations and `"sideEffects"` limited to the entry point `time`, which teaches
the schema value codec computed fields over date and time values when it is imported, so bundlers keep only what a client
imports. Exact Int64 numbers are `bigint`, binary64 numbers `number`.

- API: [specs/PublicApi.md#typescript](https://github.com/schloepke/GameEventScript/blob/main/specs/PublicApi.md#typescript)
- Message and value JSON: [specs/MessageFormat.md](https://github.com/schloepke/GameEventScript/blob/main/specs/MessageFormat.md)
- Generated schema code: [specs/Schemas.md#typescript](https://github.com/schloepke/GameEventScript/blob/main/specs/Schemas.md#typescript)
- The network client: [`@gameeventscript/network`](https://www.npmjs.com/package/@gameeventscript/network)

Licensed under the Apache License 2.0.
