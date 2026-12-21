// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The TypeScript Conformance adapter: answers the Python runner's protocol V1 (specs/Conformance/Runner.md) for the
// `valueApi`, `messageApi`, `networkApi` and `schemaApi` kinds; networkApi runs the client against a recorded server
// (network.ts), which stands in for the server end and resuming server of `network-server-end` and `network-resume`, and schemaApi runs the value codec of the `schema-values` capability and the change bases of
// `change-bases` over exported layouts (schema.ts) instead of `schema-api`, whose schema sources the client cannot read. It returns observations only; expectations and
// verdicts stay in Python. Cases that require an optional capability the client does not have (`literal-parsing`,
// `external-values`, `network-datagram`, `network-encryption`, `network-client-stores`) and the
// schemaApi cases outside the codec and the change bases get no observation, so that the runner reports them as skipped.

import { readFileSync, writeFileSync } from "node:fs";
import process from "node:process";
import {
    GameEventScriptMessage,
    GesApiError,
    GesMessageArgument,
    GesMessageError,
    GesMessageFormatError,
    GesMessageSignature,
    GesValue,
} from "../../packages/runtime/src/index.js";
import { GesSchemaEncoder } from "../../packages/runtime/src/encode.js";
import { networkApi } from "./network.js";
import { schemaApi } from "./schema.js";
import { temporalText } from "./temporal-text.js";
import { array, construct, encode, encodeMessage, fields, fromEntries, text, type Json, type JsonObject } from "./transport.js";

const capabilities = ["value-api", "message-api", "network-api", "network-server-end", "network-resume", "network-store-views", "network-leases", "network-id-values", "schema-values", "schema-computed", "change-bases", "temporal"];
const supportedKinds = ["valueApi", "messageApi", "networkApi", "schemaApi"];
const implementation = { id: "typescript", version: "0.0.0" };
const maxBytes = 32 * 1024 * 1024;

function failure(message: string): never {
    throw new Error(message);
}

function main(argv: readonly string[]): number {
    if (argv.length === 1 && argv[0] === "--describe") {
        writeFileSync(1, JSON.stringify({ formatVersion: 1, implementation, capabilities, supportedKinds, supportedBinarySteps: false, performanceProfiles: [] }) + "\n");
        return 0;
    }
    if (argv.length === 3 && argv[0] === "--message-json") {
        // The cross-language exchange of scripts/test-message-json-roundtrip.py: read each message JSON and write it again.
        const messages = array(JSON.parse(readFileSync(argv[1]!, "utf8")) as Json).map((json) => GameEventScriptMessage.fromJson(text(json)).toJson());
        writeFileSync(argv[2]!, JSON.stringify(messages));
        return 0;
    }
    if (argv.length === 3 && argv[0] === "--temporal-text") {
        // The date and time text exchange of scripts/test-temporal-text-roundtrip.py --typescript.
        temporalText(argv[1]!, argv[2]!);
        return 0;
    }
    if (argv.length !== 0) failure("Use no arguments for a JSON batch on stdin, --message-json <input> <output>, --temporal-text <input> <output>, or --describe.");
    const input = readFileSync(0, "utf8");
    if (input.length > maxBytes) failure("Request exceeds 32 MiB.");
    const request = fields(JSON.parse(input) as Json, "formatVersion", "requestDigest", "cases");
    if (request["formatVersion"] !== 1) failure("Unsupported protocol version.");
    const digest = text(request["requestDigest"]);
    if (!/^[0-9A-Fa-f]{64}$/.test(digest)) failure("Invalid request digest.");
    const cases = array(request["cases"]);
    if (cases.length < 1 || cases.length > 10000) failure("Invalid case batch.");
    const ids = new Set<string>();
    // Validate the complete batch before running any case.
    for (const test of cases) {
        const item = fields(test, "id", "kind", "sources", "compile", "requires", "api");
        const id = text(item["id"]);
        if (ids.has(id)) failure("Duplicate case ID.");
        ids.add(id);
        if (!supportedKinds.includes(text(item["kind"]))) failure("Unsupported test kind.");
        if (array(item["sources"]).length !== 0) failure("API cases contain no source.");
        const requires = fields(item["requires"], "core", "optional");
        // schema-values answers the codec cases of schemaApi in place of schema-api.
        for (const capability of array(requires["core"]))
            if (!capabilities.includes(text(capability)) && !(capability === "schema-api" && item["kind"] === "schemaApi")) failure("Missing core capability " + capability + ".");
        array(requires["optional"]).forEach(text);
    }
    const observations: JsonObject = {};
    for (const test of cases as JsonObject[]) {
        const optional = array((test["requires"] as JsonObject)["optional"]) as string[];
        // A required optional capability the client lacks: no observation, so the runner skips the case.
        if (optional.some((capability) => !capabilities.includes(capability))) continue;
        try {
            const api = test["api"] as JsonObject;
            const observed =
                test["kind"] === "valueApi"
                    ? valueApi(api)
                    : test["kind"] === "networkApi"
                      ? networkApi(test["id"] as string, api)
                      : test["kind"] === "schemaApi"
                        ? schemaApi(test["id"] as string, api)
                        : messageApi(api);
            if (observed !== undefined) observations[test["id"] as string] = observed;
        } catch (error) {
            observations[test["id"] as string] = { status: "error", detail: error instanceof Error ? error.name + ": " + error.message : String(error) };
        }
    }
    writeFileSync(1, JSON.stringify({ formatVersion: 1, requestDigest: digest, implementation, capabilities, observations }));
    return 0;
}

function entries(value: GesValue): Json {
    const map = value.asMap;
    if (map === undefined) return null;
    const result: Json[] = [];
    for (const [key, item] of map) result.push({ key, value: encode(item) });
    return result;
}

function valueApi(input: JsonObject): Json {
    if ("literal" in input) failure("Literal parsing is outside the TypeScript client.");
    if ("access" in input) {
        const access = fields(input["access"], "value", "external", "fromEntries", "members", "readFields", "materialize", "toJson", "toMessageJson");
        if (access["external"] !== null) failure("External values are outside the TypeScript client.");
        const value = access["fromEntries"] === true ? fromEntries(access["value"]) : construct(access["value"]);
        const members = array(access["members"]).map((path) => encode(array(path).reduce<GesValue>((member, name) => member.get(text(name)), value)));
        const materialized: Json[] = [];
        for (let round = 0; round < (access["materialize"] as number); round++) materialized.push(entries(value));
        return {
            status: "ok",
            access: {
                length: value.length,
                json: access["toJson"] === true ? value.toJson() : null,
                messageJson: access["toMessageJson"] === true ? new GameEventScriptMessage("Done", [new GesMessageArgument("value", value)]).toJson() : null,
                normalized: encode(value),
                members,
                traversal: entries(value),
                asMapPresent: value.asMap !== undefined,
                hostObject: false,
                // Only external values have fields to read; every other value reads none.
                readFields: array(access["readFields"]).map(() => null),
                materialized,
                externalFieldReads: 0,
            },
        };
    }
    if ("trimText" in input) return { status: "ok", trimmed: array(fields(input, "trimText")["trimText"]).map((item) => GesSchemaEncoder.trimText(text(item))) };
    fields(input, "value", "equalTo", "notEqualTo", "mutateSourceAfterCreate");
    const value = construct(input["value"], input["mutateSourceAfterCreate"] === true);
    const other = input["equalTo"] === null ? undefined : construct(input["equalTo"]);
    const different = input["notEqualTo"] === null ? undefined : construct(input["notEqualTo"]);
    return {
        status: "ok",
        value: {
            normalized: encode(value),
            isNumeric: value.isNumeric,
            hasValue: value.hasValue,
            isNothing: value.isNothing,
            hasUnit: value.hasUnit,
            asBoolean: value.asBoolean,
            length: value.length,
            customTypeName: value.customTypeName ?? null,
            equal: other === undefined ? null : value.equals(other),
            equalHash: other === undefined ? null : value.hashCode() === other.hashCode(),
            notEqual: different === undefined ? null : !value.equals(different),
        },
    };
}

function signature(input: Json | undefined): GesMessageSignature {
    const item = fields(input, "name", "parameters");
    return new GesMessageSignature(text(item["name"]), array(item["parameters"]).map(text));
}

function message(input: Json | undefined): GameEventScriptMessage {
    const item = fields(input, "name", "args", "tags");
    const arguments_ = array(item["args"]).map((argument) => {
        const pair = fields(argument, "name", "value");
        return new GesMessageArgument(text(pair["name"]), construct(pair["value"]));
    });
    return new GameEventScriptMessage(text(item["name"]), arguments_, array(item["tags"]).map(text));
}

function isConstructionError(error: unknown): boolean {
    return error instanceof GesMessageError || error instanceof GesApiError;
}

function messageApi(input: JsonObject): Json {
    const allowed = ["signature", "message", "compareSignature", "compareMessage", "compareHandler", "createArguments", "json", "roundTripJson", "includeNormalized"];
    if (Object.keys(input).some((key) => !allowed.includes(key))) failure("Invalid message API fields.");
    const error = (code: string): Json => ({ status: "ok", message: { error: code } });
    try {
        const messageInput = input["message"] as JsonObject;
        const args = messageInput["args"];
        if (args !== null && typeof args === "object" && !Array.isArray(args)) return error("invalidArgumentsShape");
        let declared: GesMessageSignature;
        try {
            declared = signature(input["signature"]);
        } catch (failure) {
            if (isConstructionError(failure)) return error("invalidMessage");
            throw failure;
        }
        let created: GameEventScriptMessage;
        try {
            created = typeof input["json"] === "string" ? GameEventScriptMessage.fromJson(input["json"]) : message(messageInput);
        } catch (failure) {
            if (!isConstructionError(failure)) throw failure;
            // Ask the public normalizer for labels; never classify error text.
            try {
                const labels = array(args).map((argument) => GesMessageSignature.normalizeParameterName(text((argument as JsonObject)["name"]))).filter((label) => label !== "_");
                if (new Set(labels).size !== labels.length) return error("duplicateArgumentName");
            } catch (inner) {
                if (isConstructionError(inner)) return error("invalidArgument");
                throw inner;
            }
            return error("invalidMessage");
        }
        if (input["roundTripJson"] === true) created = GameEventScriptMessage.fromJson(created.toJson());
        const jsonMode = "json" in input || "roundTripJson" in input;
        const result: JsonObject = {
            name: created.name,
            signatureId: declared.signatureId,
            messageSignatureId: created.signatureId,
            matches: declared.matches(created),
            argumentCount: created.arguments.count,
        };
        result[jsonMode ? "json" : "normalized"] = jsonMode ? created.toJson() : encodeMessage(created);
        if (input["includeNormalized"] === true) result["normalized"] = encodeMessage(created);
        if ("compareSignature" in input) {
            const other = signature(input["compareSignature"]);
            result["signatureEquals"] = declared.equals(other);
            result["signatureHashEquals"] = declared.hashCode() === other.hashCode();
        }
        if ("compareMessage" in input) {
            const other = message(input["compareMessage"]);
            result["messageEquals"] = created.equals(other);
            result["messageHashEquals"] = created.hashCode() === other.hashCode();
        }
        if ("compareHandler" in input) {
            const left = GesValue.handler(declared);
            const right = GesValue.handler(signature(input["compareHandler"]));
            result["handlerEquals"] = left.equals(right);
            result["handlerHashEquals"] = left.hashCode() === right.hashCode();
        }
        if ("createArguments" in input) {
            result["createdMessageSignatureId"] = declared.makeMessage(array(input["createArguments"]).map((value) => construct(value)))?.signatureId ?? "<null>";
        }
        return { status: "ok", message: result };
    } catch (failure) {
        if (failure instanceof GesMessageFormatError) return error(failure.code);
        throw failure;
    }
}

try {
    process.exitCode = main(process.argv.slice(2));
} catch (error) {
    writeFileSync(2, (error instanceof Error ? error.message : String(error)) + "\n");
    process.exitCode = 2;
}
