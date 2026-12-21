// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The schemaApi codec cases of the `schema-values` capability and the change bases of `change-bases`: the client has no
// schema compiler, so it binds the generation layout that the C# fixture exporter's --schema mode wrote for each case
// selected by scripts/prepare-schema-fixtures.py, then encodes with GesSchemaEncoder, decodes with GesSchemaValues and
// computes bases with GesChangeBase.of. The layout is the case's input in the form a client receives; the fixture holds no
// expected result. The runner compares only `encoded`, `decoded` and `changeBase` of these cases and skips every other
// schemaApi case.

import { readFileSync } from "node:fs";
import process from "node:process";
import { GesApiError, GesHandle, GesSchemaLayout, GesSchemaValues, GesValue, GesWireError } from "../../packages/runtime/src/index.js";
import { createHandle, idValue } from "../../packages/runtime/src/handle-id.js";
import { GesChangeBase, GesSchemaEncoder } from "../../packages/runtime/src/encode.js";
// Computed fields that compare date and time fields or read their parts need the time entry point.
import "../../packages/runtime/src/time.js";
import { construct, encode, type Json, type JsonObject } from "./transport.js";

/** The fixture does not match the case; the case ends with status error. */
class Stale extends Error {}

let layouts: Map<string, { input: Json; layout: string | null }> | undefined;

// The fixture directory: GES_SCHEMA_FIXTURES or artifacts/typescript/schema-fixtures beside the compiled adapter.
function directory(): string {
    const configured = (process as unknown as { env: Record<string, string | undefined> }).env["GES_SCHEMA_FIXTURES"];
    if (configured !== undefined && configured !== "") return configured;
    const script = process.argv[1]!.replace(/\\/g, "/");
    return script.slice(0, script.lastIndexOf("/")) + "/../../schema-fixtures";
}

function fixture(id: string): { input: Json; layout: string | null } {
    if (layouts === undefined) {
        layouts = new Map();
        const root = directory();
        let manifest: string;
        try {
            manifest = readFileSync(root + "/manifest.tsv", "utf8");
        } catch {
            throw new Stale("No schema fixtures in " + root + "; scripts/test-typescript.sh exports them with .NET.");
        }
        const rows = manifest.split("\n").filter((row) => row !== "");
        if (rows[0] !== "GES-SCHEMA-FIXTURES-V1") throw new Stale("Unknown schema fixture manifest.");
        for (const row of rows.slice(1)) {
            const [caseId, file] = row.split("\t");
            const parsed = JSON.parse(readFileSync(root + "/" + file, "utf8")) as JsonObject;
            if (parsed["id"] !== caseId) throw new Stale("The schema fixture " + file + " belongs to another case.");
            layouts.set(caseId!, { input: parsed["input"]!, layout: parsed["layout"] as string | null });
        }
    }
    const found = layouts.get(id);
    if (found === undefined) throw new Stale("No schema fixture holds " + id + "; export the fixtures again.");
    return found;
}

// JSON with sorted keys, which compares the case input with the exported one independent of key order.
function canonical(value: Json | undefined): string {
    if (value === null || typeof value !== "object") return JSON.stringify(value);
    if (Array.isArray(value)) return "[" + value.map(canonical).join(",") + "]";
    return "{" + Object.keys(value).sort().map((key) => JSON.stringify(key) + ":" + canonical(value[key])).join(",") + "}";
}

function wire(error: unknown): Json {
    if (!(error instanceof GesWireError)) throw error;
    return { error: { code: error.code, path: error.path } };
}

function hex(bytes: Uint8Array): string {
    let result = "";
    for (const byte of bytes) result += byte.toString(16).padStart(2, "0");
    return result;
}

function bytes(text: string): Uint8Array {
    const result = new Uint8Array(text.length / 2);
    for (let index = 0; index < result.length; index++) result[index] = parseInt(text.slice(index * 2, index * 2 + 2), 16);
    return result;
}

// A base in its text form: absent, bytes: and the hex digits, hash: and 16 hex digits, none, or invalidArgument.
function base(layout: GesSchemaLayout, handle: string, input: JsonObject): string {
    try {
        const path = input["path"];
        const found = GesChangeBase.of(layout, handle, construct(input["state"]!), typeof path === "string" ? path : undefined);
        if (found === undefined) return "none";
        if (found.kind === "absent") return "absent";
        return found.kind === "bytes" ? "bytes:" + hex(found.bytes) : "hash:" + found.hash.toString(16).padStart(16, "0");
    } catch (error) {
        if (error instanceof GesApiError) return "invalidArgument";
        throw error;
    }
}

/** Runs one schemaApi codec or change base case; a case without a fixture gets no observation, which the runner skips or reports. */
export function schemaApi(id: string, input: JsonObject): Json | undefined {
    let found: { input: Json; layout: string | null };
    try {
        found = fixture(id);
    } catch (error) {
        if (error instanceof Stale && error.message.startsWith("No schema fixture holds")) return undefined;
        if (error instanceof Stale) return { status: "error", detail: error.message };
        throw error;
    }
    if (canonical(found.input) !== canonical(input)) return { status: "error", detail: "The schema fixture of " + id + " is stale: its input differs from the corpus." };
    if (found.layout === null) return { status: "error", detail: "The sources of " + id + " do not bind." };
    const layout = GesSchemaLayout.parse(found.layout);
    const result: JsonObject = {};
    const changeBase = input["changeBase"];
    if (changeBase !== null && typeof changeBase === "object" && !Array.isArray(changeBase)) {
        result["changeBase"] = base(layout, input["handle"] as string, changeBase);
        return { status: "ok", schema: result };
    }
    const ids = input["ids"];
    if (ids !== null && typeof ids === "object" && !Array.isArray(ids)) {
        result["ids"] = handleIds(layout, input["handle"] as string, ids);
        return { status: "ok", schema: result };
    }
    const schema = layout.schema(input["root"] as string);
    if (input["encode"] !== null) {
        try {
            result["encoded"] = { bytes: hex(GesSchemaEncoder.encode(schema, construct(input["encode"]))) };
        } catch (error) {
            result["encoded"] = wire(error);
        }
    }
    if (typeof input["decode"] === "string") {
        const data = bytes(input["decode"]);
        try {
            result["decoded"] = { value: encode(GesSchemaValues.decode(schema, data)), byteCount: data.length };
        } catch (error) {
            result["decoded"] = wire(error);
        }
    }
    return { status: "ok", schema: result };
}

// The id each value gives a handle of the type and the value each text spells as the type's id, null where the type refuses
// it; a type with a root reads the text as its root's id.
function handleIds(layout: GesSchemaLayout, name: string, input: JsonObject): Json {
    const type = layout.handleType(name);
    const refused = (read: () => Json): Json => {
        try {
            return read();
        } catch (error) {
            if (error instanceof GesApiError) return null;
            throw error;
        }
    };
    return {
        values: (input["values"] as Json[]).map((value) =>
            refused(() => {
                const id = createHandle(type, construct(value)).id;
                return id.integerValue !== undefined ? Number(id.integerValue) : id.asText;
            }),
        ),
        texts: (input["texts"] as Json[]).map((text) =>
            refused(() => {
                const id = GesValue.text(text as string);
                const handle = type.form === "keyed" ? GesHandle.createKeyed(name, GesHandle.create(type.root, id)) : GesHandle.create(name, id);
                return encode(idValue(type, handle));
            }),
        ),
    };
}
