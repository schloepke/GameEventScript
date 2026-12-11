// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Binding from the language-neutral generation layout (specs/Schemas.md#generation-layout). A client without the
// schema compiler receives the layout that `ges schema layout` prints and binds its types here into the flat node
// form that the delta conversion walks, the same nodes C# GesSchemaBinder and Swift SchemaBinder build from sources.

import { GesApiError } from "./errors.js";

/** @internal The node kinds of a bound schema, as C# GesSchemaNodeKind. */
export const enum NodeKind {
    Boolean,
    Integer,
    Quantized,
    Float,
    Tag,
    Text,
    List,
    Group,
    Union,
    Nothing,
    Flags,
}

/** @internal One node of a bound schema's flat layout; `next` is the index after the node and its children. */
export interface SchemaNode {
    kind: NodeKind;
    optional: boolean;
    key: boolean;
    wrapping: boolean;
    hasRange: boolean;
    isTagText: boolean;
    packed: boolean;
    isBytes: boolean;
    fixed: boolean;
    width: number;
    next: number;
    childCount: number;
    keyedElements: boolean;
    positionWidth: number;
    path: string;
    maxIndex: bigint;
    deltaRange: bigint;
    deltaWidth: number;
    lowerValue: number;
    upperValue: number;
    maxCount: number;
}

/** The kind of a bound type: a schema, a message or a message set. */
export type GesSchemaKind = "schema" | "message" | "messages";

/**
 * One type of a generation layout bound with the layout's parameters: its name, kind, hashes and largest encoding.
 * Only a schema has deltas ({@link GesSchemaDelta}).
 */
export class GesBoundSchema {
    /** The type's name, without `:`. */
    readonly name: string;
    /** Whether the type is a schema, a message or a message set. */
    readonly kind: GesSchemaKind;
    /** The largest encoding of a record, and of its delta, in bytes. */
    readonly maxByteCount: number;
    /** The schema hash (specs/Schemas.md#canonical-form). */
    readonly hash: bigint;
    /** The binding hash: the schema hash with the values of the parameters it reaches. */
    readonly bindingHash: bigint;
    /** @internal */
    readonly nodes: readonly SchemaNode[];
    /** @internal The top-level fields with a change bit in a delta: all but the key. */
    readonly fieldCount: number;
    /** @internal Whether the schema is packed: its delta is a change bit and its whole record. */
    readonly packed: boolean;

    private constructor(name: string, kind: GesSchemaKind, maxByteCount: number, hash: bigint, bindingHash: bigint, nodes: SchemaNode[], packed: boolean) {
        this.name = name;
        this.kind = kind;
        this.maxByteCount = maxByteCount;
        this.hash = hash;
        this.bindingHash = bindingHash;
        this.nodes = nodes;
        this.packed = packed;
        let count = 0;
        for (let index = nodes.length > 0 && nodes[0]!.key ? nodes[0]!.next : 0; index < nodes.length; index = nodes[index]!.next) count++;
        this.fieldCount = count;
    }

    /** Whether the schema's first field is its key. */
    get hasKey(): boolean {
        return this.nodes.length > 0 && this.nodes[0]!.key;
    }

    /** @internal */
    static create(name: string, kind: GesSchemaKind, maxByteCount: number, hash: bigint, bindingHash: bigint, nodes: SchemaNode[], packed: boolean): GesBoundSchema {
        return new GesBoundSchema(name, kind, maxByteCount, hash, bindingHash, nodes, packed);
    }
}

/** A route of a layout's network, as the generation layout writes it. */
export interface GesLayoutRoute {
    /** The route's index, its position in the network. */
    readonly index: number;
    /** The side that sends on the route. */
    readonly side: "client" | "server";
    /** `sends` for messages, `publishes` for a topic. */
    readonly verb: "sends" | "publishes";
    /** The name of the route's root type. */
    readonly root: string;
    /** The delivery class. */
    readonly deliveryClass: "reliable" | "latest" | "bulk";
    /** The `at most every` interval in microseconds, 0 without one. */
    readonly rateMicroseconds: number;
}

/** A network of a generation layout: its name, network hash and routes. */
export interface GesLayoutNetwork {
    /** The network's name, without `:`. */
    readonly name: string;
    /** The network hash with the layout's parameters (specs/Network.md#network-hash). */
    readonly hash: bigint;
    /** The routes in route order. */
    readonly routes: readonly GesLayoutRoute[];
    /** The number of `owns` routes; stores need a later phase of the TypeScript client. */
    readonly ownerCount: number;
    /** The number of `subscribes` routes. */
    readonly subscriptionCount: number;
}

type LayoutValue = null | boolean | number | bigint | string | LayoutValue[] | { [key: string]: LayoutValue };
type LayoutObject = { [key: string]: LayoutValue };

/**
 * A generation layout: the JSON that `ges schema layout` prints, with types bound on demand. Read the JSON text with
 * {@link GesSchemaLayout.parse}, which keeps every integer exact; an object from `JSON.parse` works as long as its
 * integers stay within 2^53 (a range-less 64-bit integer's largest index is derived from its width).
 */
export class GesSchemaLayout {
    private readonly types = new Map<string, LayoutObject>();
    private readonly handles = new Map<string, LayoutObject>();
    private readonly networkObjects: LayoutObject[];
    private readonly bound = new Map<string, GesBoundSchema>();

    /** Reads a parsed layout object; a layout of another format version or shape is rejected with a GesApiError. */
    constructor(layout: unknown) {
        const root = object(layout, "layout");
        if (integer(root["layout"], "layout") !== 1) fail("The layout is of an unknown format version.");
        for (const type of array(root["types"], "types")) this.types.set(text(object(type, "type")["name"], "name"), object(type, "type"));
        for (const handle of root["handles"] === undefined ? [] : array(root["handles"], "handles")) this.handles.set(text(object(handle, "handle")["name"], "name"), object(handle, "handle"));
        this.networkObjects = root["networks"] === undefined ? [] : array(root["networks"], "networks").map((network) => object(network, "network"));
    }

    /** Reads layout JSON text; integers beyond 2^53 stay exact. */
    static parse(text: string): GesSchemaLayout {
        return new GesSchemaLayout(parseLayoutJson(text));
    }

    /** The names of the layout's networks in root order. */
    get networkNames(): readonly string[] {
        return this.networkObjects.map((network) => text(network["name"], "name"));
    }

    /** The network of the name, or the only network when no name is given; a GesApiError when there is none. */
    network(name?: string): GesLayoutNetwork {
        const found = name === undefined ? (this.networkObjects.length === 1 ? this.networkObjects[0] : undefined) : this.networkObjects.find((network) => network["name"] === name);
        if (found === undefined) fail(name === undefined ? "The layout holds no single network." : "The layout holds no network '" + name + "'.");
        const routes = array(found["routes"], "routes").map((raw, position) => {
            const route = object(raw, "route");
            const index = integer(route["index"], "index");
            if (index !== position) fail("Routes are in route order.");
            return {
                index,
                side: choice(route["side"], ["client", "server"] as const),
                verb: choice(route["verb"], ["sends", "publishes"] as const),
                root: text(route["root"], "root"),
                deliveryClass: choice(route["class"], ["reliable", "latest", "bulk"] as const),
                rateMicroseconds: integer(route["rateMicroseconds"], "rateMicroseconds"),
            };
        });
        return {
            name: text(found["name"], "name"),
            hash: hex(found["hash"]),
            routes,
            ownerCount: found["owners"] === undefined ? 0 : array(found["owners"], "owners").length,
            subscriptionCount: found["subscriptions"] === undefined ? 0 : array(found["subscriptions"], "subscriptions").length,
        };
    }

    /** The bound type of the name; a GesApiError when the layout does not hold it. */
    schema(name: string): GesBoundSchema {
        const known = this.bound.get(name);
        if (known !== undefined) return known;
        const type = this.type(name);
        const kind = choice(type["kind"], ["schema", "message", "messages"] as const);
        const packed = type["packedWidth"] !== undefined && integer(type["packedWidth"], "packedWidth") > 0;
        // Only a schema has deltas, so only its nodes are needed.
        const nodes = kind === "schema" ? new Builder(this).bind(name, type) : [];
        const schema = GesBoundSchema.create(name, kind, integer(type["maxByteCount"], "maxByteCount"), hex(type["hash"]), hex(type["bindingHash"]), nodes, packed);
        this.bound.set(name, schema);
        return schema;
    }

    /** @internal */
    type(name: string): LayoutObject {
        const type = this.types.get(name);
        if (type === undefined) fail("The layout holds no type '" + name + "'.");
        return type;
    }

    /** @internal */
    handle(name: string): LayoutObject {
        const handle = this.handles.get(name);
        if (handle === undefined) fail("The layout holds no handle type '" + name + "'.");
        return handle;
    }
}

// Builds the nodes of one schema as C# GesSchemaBinder.BindNodes does from sources.
class Builder {
    private readonly nodes: SchemaNode[] = [];
    private readonly levels = new Map<string, number>();

    constructor(private readonly layout: GesSchemaLayout) {}

    bind(name: string, type: LayoutObject): SchemaNode[] {
        this.levels.set(name, 1);
        for (const field of array(type["fields"], "fields")) this.field(object(field, "field"), "", true);
        if (type["tags"] !== undefined) {
            for (const tag of array(type["tags"], "tags")) {
                const node = this.node("#" + text(tag, "tag"));
                node.kind = NodeKind.Boolean;
                node.width = 1;
                node.next = this.nodes.length + 1;
                this.nodes.push(node);
            }
        }
        for (let index = 0; index < this.nodes.length; index++) {
            const node = this.nodes[index]!;
            if (node.kind !== NodeKind.Group) continue;
            let count = 0;
            for (let child = index + 1; child < node.next; child = this.nodes[child]!.next) count++;
            node.childCount = count;
        }
        return this.nodes;
    }

    private field(field: LayoutObject, prefix: string, top: boolean): void {
        const name = text(field["name"], "name");
        const path = prefix.length === 0 ? name : prefix + "." + name;
        this.encoding(object(field["encoding"], "encoding"), path, field["optional"] === true, top && field["key"] === true);
    }

    private node(path: string): SchemaNode {
        return {
            kind: NodeKind.Nothing,
            optional: false,
            key: false,
            wrapping: false,
            hasRange: false,
            isTagText: false,
            packed: false,
            isBytes: false,
            fixed: false,
            width: 0,
            next: 0,
            childCount: 0,
            keyedElements: false,
            positionWidth: 0,
            path,
            maxIndex: 0n,
            deltaRange: 0n,
            deltaWidth: 0,
            lowerValue: 0,
            upperValue: 0,
            maxCount: 0,
        };
    }

    private encoding(encoding: LayoutObject, path: string, optional: boolean, key: boolean): void {
        const node = this.node(path);
        node.optional = optional;
        node.key = key;
        this.nodes.push(node);
        const kind = text(encoding["kind"], "kind");
        switch (kind) {
            case "boolean":
                node.kind = NodeKind.Boolean;
                node.width = 1;
                break;
            case "integer":
            case "quantized":
            case "float":
                number(node, kind, encoding);
                break;
            case "tag":
                node.kind = NodeKind.Tag;
                node.maxIndex = BigInt(array(encoding["tags"], "tags").length - 1);
                node.width = integer(encoding["width"], "width");
                break;
            case "flags":
                node.kind = NodeKind.Flags;
                node.width = integer(encoding["width"], "width");
                node.maxIndex = (1n << BigInt(node.width)) - 1n;
                break;
            case "text":
            case "bytes":
                node.kind = NodeKind.Text;
                node.isTagText = encoding["tagName"] === true;
                node.isBytes = kind === "bytes";
                node.maxCount = integer(encoding["maxCount"], "maxCount");
                node.width = integer(encoding["width"], "width");
                break;
            case "nothing":
                break;
            case "union": {
                const alternatives = array(encoding["alternatives"], "alternatives");
                node.kind = NodeKind.Union;
                node.maxIndex = BigInt(alternatives.length - 1);
                node.width = integer(encoding["width"], "width");
                for (const raw of alternatives) {
                    const alternative = object(raw, "alternative");
                    this.encoding(object(alternative["encoding"], "encoding"), path + ":" + text(alternative["name"], "name"), false, false);
                }
                break;
            }
            case "list": {
                const element = object(object(encoding["element"], "element")["encoding"], "encoding");
                const depth = encoding["depth"] === undefined ? 0 : integer(encoding["depth"], "depth");
                node.kind = NodeKind.List;
                // The deepest level of a recursive List holds no element: it is empty and takes no bits.
                if (depth > 0 && element["kind"] === "schema" && (this.levels.get(text(element["name"], "name")) ?? 0) >= depth) break;
                node.maxCount = integer(encoding["maxCount"], "maxCount");
                node.fixed = encoding["fixed"] === true;
                node.width = integer(encoding["width"], "width");
                node.keyedElements = encoding["keyed"] === true;
                node.positionWidth = integer(encoding["positionWidth"], "positionWidth");
                this.encoding(element, path + "[]", false, false);
                break;
            }
            case "point":
            case "vector":
                node.kind = NodeKind.Group;
                this.axes(encoding["axes"], path);
                break;
            case "box":
                node.kind = NodeKind.Group;
                for (const corner of array(encoding["corners"], "corners")) this.corner(object(corner, "corner"), path);
                break;
            case "disc":
                node.kind = NodeKind.Group;
                this.corner(object(encoding["center"], "center"), path);
                if (encoding["radius"] !== undefined) this.encoding(object(object(encoding["radius"], "radius")["encoding"], "encoding"), path + ".radius", false, false);
                break;
            case "poly":
                node.kind = NodeKind.List;
                node.maxCount = integer(encoding["maxCount"], "maxCount");
                node.width = integer(encoding["width"], "width");
                node.positionWidth = bitLength(node.maxCount - 1);
                this.corner(object(encoding["element"], "element"), path, "[]");
                break;
            case "schema": {
                const name = text(encoding["name"], "name");
                const type = this.layout.type(name);
                node.kind = NodeKind.Group;
                node.packed = type["packedWidth"] !== undefined && integer(type["packedWidth"], "packedWidth") > 0;
                const level = this.levels.get(name) ?? 0;
                this.levels.set(name, level + 1);
                for (const field of array(type["fields"], "fields")) this.field(object(field, "field"), path, false);
                if (level === 0) this.levels.delete(name);
                else this.levels.set(name, level);
                break;
            }
            case "handle":
                node.kind = NodeKind.Group;
                this.handle(text(encoding["name"], "name"), encoding["versioned"] === true, path);
                break;
            case "handleMap": {
                node.kind = NodeKind.List;
                node.maxCount = integer(encoding["maxCount"], "maxCount");
                node.width = integer(encoding["width"], "width");
                node.positionWidth = bitLength(node.maxCount - 1);
                const entry = this.node(path + "[]");
                entry.kind = NodeKind.Group;
                this.nodes.push(entry);
                const keyNode = this.node(path + "[].key");
                keyNode.kind = NodeKind.Group;
                this.nodes.push(keyNode);
                this.handle(text(encoding["key"], "key"), false, path + "[].key");
                keyNode.next = this.nodes.length;
                this.encoding(object(object(encoding["value"], "value")["encoding"], "encoding"), path + "[].value", false, false);
                entry.next = this.nodes.length;
                break;
            }
            default:
                fail("Unknown encoding kind '" + kind + "'.");
        }
        node.next = this.nodes.length;
    }

    // The children of a handle group: the id or the root's id, the version for `~`, and the part of a type with one.
    private handle(name: string, versioned: boolean, path: string): void {
        const handle = this.layout.handle(name);
        const hasPart = handle["part"] !== undefined;
        const root = hasPart ? this.layout.handle(text(handle["root"], "root")) : undefined;
        this.encoding(object((root ?? handle)["id"], "id"), path + ".id", false, false);
        if (versioned) {
            // An attached type with a part carries its root's version.
            const owner = hasPart && handle["form"] === "attached" ? root! : handle;
            const version = object(owner["version"], "version");
            const kind = text(version["kind"], "kind");
            if (kind === "revision") this.encoding(object(version["encoding"], "encoding"), path + ".version", false, false);
            else if (kind !== "none") {
                const node = this.node(path + ".version");
                node.kind = NodeKind.Text;
                node.isBytes = true;
                node.fixed = true;
                node.maxCount = kind === "sha1" ? 20 : 32;
                node.next = this.nodes.length + 1;
                this.nodes.push(node);
            }
        }
        if (hasPart) this.encoding(object(handle["part"], "part"), path + ".part", false, false);
    }

    private axes(raw: LayoutValue | undefined, path: string): void {
        for (const axis of array(raw, "axes")) {
            const field = object(axis, "axis");
            this.encoding(object(field["encoding"], "encoding"), path + "." + text(field["name"], "name"), false, false);
        }
    }

    // A corner of a Box, a point of a Poly or the centre of a Disc: a Point of the axes the field's encoding lists.
    private corner(field: LayoutObject, path: string, name?: string): void {
        const cornerPath = name === undefined ? path + "." + text(field["name"], "name") : path + name;
        const node = this.node(cornerPath);
        node.kind = NodeKind.Group;
        this.nodes.push(node);
        this.axes(object(field["encoding"], "encoding")["axes"], cornerPath);
        node.next = this.nodes.length;
    }
}

function number(node: SchemaNode, kind: string, encoding: LayoutObject): void {
    node.hasRange = encoding["range"] === true;
    node.width = integer(encoding["width"], "width");
    if (kind === "float") {
        node.kind = NodeKind.Float;
    } else {
        node.kind = kind === "integer" ? NodeKind.Integer : NodeKind.Quantized;
        node.wrapping = encoding["wrapping"] === true;
        // A range-less integer takes 64 bits: every value is an index.
        node.maxIndex = kind === "integer" && !node.hasRange ? (1n << 64n) - 1n : big(encoding["maxIndex"], "maxIndex");
    }
    if (encoding["lowerValue"] !== undefined) {
        node.lowerValue = binary64(encoding["lowerValue"]);
        node.upperValue = binary64(encoding["upperValue"]);
    }
    node.deltaRange = big(encoding["deltaRange"], "deltaRange");
    node.deltaWidth = integer(encoding["deltaWidth"], "deltaWidth");
}

/** @internal The bits a value needs, 0 for 0. */
export function bitLength(value: number): number {
    let bits = 0;
    for (let rest = value; rest >= 1; rest = Math.floor(rest / 2)) bits++;
    return bits;
}

function fail(message: string): never {
    throw new GesApiError(message);
}

function object(value: LayoutValue | unknown, what: string): LayoutObject {
    if (typeof value !== "object" || value === null || Array.isArray(value)) fail("The layout's " + what + " is no object.");
    return value as LayoutObject;
}

function array(value: LayoutValue | undefined, what: string): LayoutValue[] {
    if (!Array.isArray(value)) fail("The layout's " + what + " is no array.");
    return value;
}

function text(value: LayoutValue | undefined, what: string): string {
    if (typeof value !== "string") fail("The layout's " + what + " is no string.");
    return value;
}

function choice<T extends string>(value: LayoutValue | undefined, choices: readonly T[]): T {
    if (typeof value !== "string" || !(choices as readonly string[]).includes(value)) fail("The layout holds an unknown value '" + String(value) + "'.");
    return value as T;
}

function big(value: LayoutValue | undefined, what: string): bigint {
    if (typeof value === "bigint") return value;
    if (typeof value === "number" && Number.isSafeInteger(value)) return BigInt(value);
    if (typeof value === "string" && /^-?[0-9]+$/.test(value)) return BigInt(value);
    return fail("The layout's " + what + " is no exact integer; read the layout text with GesSchemaLayout.parse.");
}

function integer(value: LayoutValue | undefined, what: string): number {
    const result = big(value, what);
    if (result > BigInt(Number.MAX_SAFE_INTEGER) || result < -BigInt(Number.MAX_SAFE_INTEGER)) fail("The layout's " + what + " is too large.");
    return Number(result);
}

function hex(value: LayoutValue | undefined): bigint {
    if (typeof value !== "string" || !/^[0-9a-f]{16}$/.test(value)) fail("A layout hash has 16 lowercase hexadecimal digits.");
    return BigInt("0x" + value);
}

function binary64(value: LayoutValue | undefined): number {
    if (typeof value !== "string" || !/^0x[0-9a-f]{16}$/.test(value)) fail("A layout binary64 is 0x and 16 hexadecimal digits.");
    const view = new DataView(new ArrayBuffer(8));
    view.setBigUint64(0, BigInt(value));
    return view.getFloat64(0);
}

/** @internal Reads layout JSON keeping integers beyond 2^53 exact as bigint. */
export function parseLayoutJson(source: string): LayoutValue {
    let position = 0;
    const invalid = (): never => fail("The layout is no valid JSON at offset " + position + ".");
    const space = (): void => {
        while (position < source.length && " \t\r\n".includes(source[position]!)) position++;
    };
    const value = (): LayoutValue => {
        space();
        const c = source[position];
        if (c === "{") {
            position++;
            const result: LayoutObject = {};
            space();
            if (source[position] === "}") {
                position++;
                return result;
            }
            for (;;) {
                space();
                const key = value();
                if (typeof key !== "string") invalid();
                space();
                if (source[position++] !== ":") invalid();
                result[key as string] = value();
                space();
                const next = source[position++];
                if (next === "}") return result;
                if (next !== ",") invalid();
            }
        }
        if (c === "[") {
            position++;
            const result: LayoutValue[] = [];
            space();
            if (source[position] === "]") {
                position++;
                return result;
            }
            for (;;) {
                result.push(value());
                space();
                const next = source[position++];
                if (next === "]") return result;
                if (next !== ",") invalid();
            }
        }
        if (c === '"') {
            const match = /"(?:[^"\\\u0000-\u001f]|\\(?:["\\/bfnrt]|u[0-9a-fA-F]{4}))*"/y;
            match.lastIndex = position;
            const found = match.exec(source);
            if (found === null) return invalid();
            position += found[0].length;
            return JSON.parse(found[0]) as string;
        }
        for (const [token, result] of [["true", true], ["false", false], ["null", null]] as const) {
            if (source.startsWith(token, position)) {
                position += token.length;
                return result;
            }
        }
        const match = /-?(?:0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?/y;
        match.lastIndex = position;
        const found = match.exec(source);
        if (found === null) return invalid();
        position += found[0].length;
        if (found[1] !== undefined || found[2] !== undefined) return Number(found[0]);
        const exact = BigInt(found[0]);
        return exact >= -BigInt(Number.MAX_SAFE_INTEGER) && exact <= BigInt(Number.MAX_SAFE_INTEGER) ? Number(exact) : exact;
    };
    const root = value();
    space();
    if (position !== source.length) invalid();
    return root;
}
