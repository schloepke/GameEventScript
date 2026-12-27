// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Binding from the language-neutral generation layout (specs/Schemas.md#generation-layout). A client without the
// schema compiler receives the layout that `ges schema layout` prints and binds its types here into the flat node
// form that the delta conversion walks, the same nodes C# GesSchemaBinder and Swift SchemaBinder build from sources.

import { withComputed, type ComputedField } from "./computed.js";
import { GesApiError } from "./errors.js";
import { GesQuantityUnit } from "./quantity-units.generated.js";
import { temporalTypes } from "./temporal.js";
import { GesQuantityUnits } from "./units.js";
import type { GesValue } from "./value.js";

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
    // What the value decoding needs besides the bits: the field name, the value form and its unit, tag names, the
    // schema or handle type of a group, and the lower bound and step of a number.
    name: string;
    shape: NodeShape;
    unit: GesQuantityUnit;
    percentage: boolean;
    tags: readonly string[] | undefined;
    schemaName: string;
    keyedHandle: boolean;
    // The projection a handle group reads through where the layout names it; empty otherwise.
    handleView: string;
    lower: bigint;
    numerator: number;
    tenPower: number;
    // What only the value encoding reads: whether the node is a message tag's bit, the field's default as the layout
    // writes it, and the depth of a recursive List at its deepest level, which holds no element.
    isTagBit: boolean;
    fallback: LayoutObject | undefined;
    depthLimit: number;
    // The value kind of a date and time field, 0x40 to 0x46: an Integer node of its count or the Group of a Duration's
    // parts; 0 for every other field.
    temporal: number;
    // The names an open schema's group declares, computed fields included, which a value to encode may hold; undefined for others.
    open: ReadonlySet<string> | undefined;
}

/** @internal The value form of a node beyond its kind, as C# GesSchemaTypeKind for the forms the value decoding tells apart. */
export const enum NodeShape {
    Plain,
    Handle,
    HandleMap,
    Point,
    Vector,
    Dice,
    Geometry,
    Duration,
}

/** The kind of a bound type: a schema, a message or a message set. */
export type GesSchemaKind = "schema" | "message" | "messages";

/**
 * One type of a generation layout bound with the layout's parameters: its name, kind, hashes and largest encoding.
 * Only a schema has deltas ({@link GesSchemaDelta}); schemas, messages and message sets have values
 * ({@link GesSchemaValues}).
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
    /** @internal The argument labels of a message or of a message set's parameters, `_` for an unlabeled one. */
    labels: readonly string[] = [];
    /** @internal The members of a message set in declared order. */
    members: readonly GesBoundSchema[] = [];
    /** @internal The names an open schema declares, computed fields included; undefined for any other type. */
    open: ReadonlySet<string> | undefined;
    /** @internal The bits of a message set's member index. */
    memberWidth = 0;
    /**
     * @internal The computed fields of a record type of the layout by name, which decoding adds; undefined when no type of
     * the layout has any.
     */
    computed: ((name: string) => readonly ComputedField[] | undefined) | undefined;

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
    /** The `owns` routes in ascending scalar order of the handle type's name. */
    readonly owners: readonly GesLayoutOwner[];
    /** The `subscribes` routes in ascending scalar order of the handle type's name. */
    readonly subscriptions: readonly GesLayoutSubscription[];
    /**
     * The stores in store order, which a layout lists when an `owns` block gives a type several views
     * (specs/Network.md#stores); empty when the stores follow from the owners.
     */
    readonly stores: readonly GesLayoutStore[];
    /**
     * The party values in declared order, each with its name and its type in the canonical form (specs/Network.md#party-values);
     * a client sets none and applies no visibility rule.
     */
    readonly parties: readonly { readonly name: string; readonly type: string }[];
}

/** An `owns` route of a layout's network. */
export interface GesLayoutOwner {
    /** The side that owns the objects. */
    readonly side: "client" | "server";
    /** The handle type's name, without `@`. */
    readonly handle: string;
    /** The projection the other side reads, without `:`; empty for the state schema. */
    readonly projection: string;
    /** Whether the owner sends state with the handles its routes carry (`sending state`). */
    readonly sendingState: boolean;
    /** Whether the owner takes change requests from the other side (`accepting changes from`). */
    readonly acceptingChanges: boolean;
    /** The owner's visibility rule in the prefix form of the canonical form (specs/Network.md#visibility-rules); empty without one. */
    readonly visible: string;
}

/** A `subscribes` route of a layout's network. */
export interface GesLayoutSubscription {
    /** The subscribing side. */
    readonly side: "client" | "server";
    /** The handle type's name, without `@`. */
    readonly handle: string;
    /** The projection of the subscribed view among several views of the type, without `:`; empty otherwise. */
    readonly projection: string;
}

/** A store a layout's network lists: one view of a handle type. */
export interface GesLayoutStore {
    /** The handle type's name, without `@`. */
    readonly handle: string;
    /** The side that owns the objects. */
    readonly side: "client" | "server";
    /** The schema the other side reads, without `:`: a projection or the state schema. */
    readonly view: string;
    /** With several views of the type, the further projections whose handles read this view (specs/Network.md#reading-handles). */
    readonly readBy: readonly string[];
    /** Whether the owner sends state with the handles its routes carry that read this view. */
    readonly sendingState: boolean;
    /** Whether the owner takes change requests to the store from the other side. */
    readonly acceptingChanges: boolean;
    /** Whether the other side subscribes to the store on every connection. */
    readonly subscribed: boolean;
    /** Whether the store hides the version of a versioned type, whose entries then carry none. */
    readonly withoutVersion: boolean;
}

/** The form of a handle key: a Text of at most `maxLength` UTF-8 bytes, or an integer from `minimum` to `maximum`. */
export interface GesLayoutHandleKey {
    /** Whether the key is a Text. */
    readonly isText: boolean;
    /** The longest Text in UTF-8 bytes; 0 for an integer key. */
    readonly maxLength: number;
    /** The smallest integer. */
    readonly minimum: bigint;
    /** The largest integer. */
    readonly maximum: bigint;
    /** The named type the key is written as, without `:`, such as `WorkflowQuery`; empty for one written in place. */
    readonly named: string;
    /**
     * For an id of several values (specs/Schemas.md#ids-of-several-values) the layout of the Text with its `set` or `record`
     * and `fields`, which `@gameeventscript/runtime/handle-id` reads; undefined for every other key.
     */
    readonly idValues?: object | undefined;
}

/** A handle type of a generation layout (specs/Schemas.md#generation-layout). */
export interface GesLayoutHandleType {
    /** The type's name, without `@`. */
    readonly name: string;
    /** The state schema's name; empty for a stateless type. */
    readonly state: string;
    /** `attached` or `keyed` for a type with a root, else `plain`. */
    readonly form: "plain" | "attached" | "keyed";
    /** The root's name for a type with a root, else empty. */
    readonly root: string;
    /** The form of the id; a type with a root has its root's. */
    readonly id: GesLayoutHandleKey;
    /** The form of the part, or undefined for a type without one. */
    readonly part: GesLayoutHandleKey | undefined;
    /** The version kind; an attached type with a part carries its root's. */
    readonly version: "none" | "revision" | "sha1" | "sha256" | "ges";
}

/** @internal A value of the layout JSON. */
export type LayoutValue = null | boolean | number | bigint | string | LayoutValue[] | { [key: string]: LayoutValue };
/** @internal An object of the layout JSON. */
export type LayoutObject = { [key: string]: LayoutValue };

/**
 * A generation layout, the JSON that `ges schema layout --root` prints, with types bound on demand, or a model layout, the
 * JSON of `ges schema layout --model` (specs/Schemas.md#model-layout). Read the JSON text with {@link GesSchemaLayout.parse},
 * which keeps every integer exact; an object from `JSON.parse` works as long as its integers stay within 2^53 (a range-less
 * 64-bit integer's largest index is derived from its width). Both carry each computed field's checked expression, so
 * {@link GesSchemaLayout.withComputedFields} derives computed fields from either; a model layout describes no wire
 * encoding, so binding, handle types and networks need a generation layout.
 */
export class GesSchemaLayout {
    /** Whether the layout is a model layout (`"model": 1`), which describes no wire encoding. */
    readonly isModel: boolean;
    private readonly types = new Map<string, LayoutObject>();
    private readonly handles = new Map<string, LayoutObject>();
    private readonly networkObjects: LayoutObject[];
    private readonly bound = new Map<string, GesBoundSchema>();
    private readonly hasComputed: boolean;

    /** Reads a parsed layout object; a layout of another format version or shape is rejected with a GesApiError. */
    constructor(layout: unknown) {
        const root = object(layout, "layout");
        this.isModel = root["layout"] === undefined && root["model"] !== undefined;
        if (integer(root[this.isModel ? "model" : "layout"], "layout") !== 1) fail("The layout is of an unknown format version.");
        for (const type of array(root["types"], "types")) this.types.set(text(object(type, "type")["name"], "name"), object(type, "type"));
        if (!this.isModel)
            for (const handle of root["handles"] === undefined ? [] : array(root["handles"], "handles")) this.handles.set(text(object(handle, "handle")["name"], "name"), object(handle, "handle"));
        this.networkObjects = root["networks"] === undefined ? [] : array(root["networks"], "networks").map((network) => object(network, "network"));
        this.hasComputed = [...this.types.values()].some((type) => type["computed"] !== undefined);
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
            owners: (found["owners"] === undefined ? [] : array(found["owners"], "owners")).map((raw) => {
                const owner = object(raw, "owner");
                return {
                    side: choice(owner["side"], ["client", "server"] as const),
                    handle: text(owner["handle"], "handle"),
                    projection: owner["projection"] === undefined ? "" : text(owner["projection"], "projection"),
                    sendingState: owner["sendingState"] === true,
                    acceptingChanges: owner["acceptingChanges"] === true,
                    visible: owner["visible"] === undefined ? "" : text(object(owner["visible"], "visible")["canonical"], "canonical"),
                };
            }),
            subscriptions: (found["subscriptions"] === undefined ? [] : array(found["subscriptions"], "subscriptions")).map((raw) => {
                const subscription = object(raw, "subscription");
                return {
                    side: choice(subscription["side"], ["client", "server"] as const),
                    handle: text(subscription["handle"], "handle"),
                    projection: subscription["projection"] === undefined ? "" : text(subscription["projection"], "projection"),
                };
            }),
            stores: (found["stores"] === undefined ? [] : array(found["stores"], "stores")).map((raw) => {
                const store = object(raw, "store");
                return {
                    handle: text(store["handle"], "handle"),
                    side: choice(store["side"], ["client", "server"] as const),
                    view: text(store["view"], "view"),
                    readBy: (store["readBy"] === undefined ? [] : array(store["readBy"], "readBy")).map((name) => text(name, "readBy")),
                    sendingState: store["sendingState"] === true,
                    acceptingChanges: store["acceptingChanges"] === true,
                    subscribed: store["subscribed"] === true,
                    withoutVersion: store["withoutVersion"] === true,
                };
            }),
            parties: (found["parties"] === undefined ? [] : array(found["parties"], "parties")).map((raw) => {
                const party = object(raw, "party");
                return { name: text(party["name"], "name"), type: text(party["type"], "type") };
            }),
        };
    }

    /** Whether the layout holds a type of the name. */
    hasType(name: string): boolean {
        return this.types.has(name);
    }

    /** The handle type of the name; a GesApiError when the layout does not hold it or is a model layout. */
    handleType(name: string): GesLayoutHandleType {
        this.wire();
        const handle = this.handle(name);
        const form = handle["form"] === undefined ? "plain" : choice(handle["form"], ["attached", "keyed"] as const);
        const hasPart = handle["part"] !== undefined;
        const root = form === "plain" ? undefined : this.handle(text(handle["root"], "root"));
        const version = handle["version"] ?? root?.["version"] ?? { kind: "none" };
        return {
            name,
            state: handle["state"] === undefined ? "" : text(handle["state"], "state"),
            form,
            root: root === undefined ? "" : text(handle["root"], "root"),
            id: handleKey(object(handle["id"] ?? root?.["id"], "id")),
            part: hasPart ? handleKey(object(handle["part"], "part")) : undefined,
            version: choice(object(version, "version")["kind"], ["none", "revision", "sha1", "sha256", "ges"] as const),
        };
    }

    /**
     * The handles a type reaches at any depth, through fields, union alternatives, List and Map elements, schema
     * references and the members of a message set: each with the name of its handle type and, where the layout names it, the
     * projection its field reads through, empty for the full state. A GesApiError for a model layout.
     */
    reachedHandles(name: string, visited: Set<string> = new Set()): { readonly handle: string; readonly projection: string }[] {
        this.wire();
        const result: { handle: string; projection: string }[] = [];
        const pending: string[] = [];
        if (!visited.has(name)) {
            visited.add(name);
            pending.push(name);
        }
        const encodings: LayoutObject[] = [];
        while (pending.length > 0) {
            const type = this.type(pending.pop()!);
            for (const member of type["members"] === undefined ? [] : array(type["members"], "members")) {
                const memberName = typeof member === "string" ? member : text(object(member, "member")["name"], "name");
                if (!visited.has(memberName)) {
                    visited.add(memberName);
                    pending.push(memberName);
                }
            }
            for (const field of type["fields"] === undefined ? [] : array(type["fields"], "fields")) encodings.push(object(object(field, "field")["encoding"], "encoding"));
            while (encodings.length > 0) {
                const encoding = encodings.pop()!;
                const handle = encoding["kind"] === "handle" ? encoding["name"] : encoding["kind"] === "handleMap" ? encoding["key"] : undefined;
                if (typeof handle === "string") result.push({ handle, projection: (encoding["projection"] as string | undefined) ?? "" });
                if (encoding["kind"] === "schema") {
                    const reference = text(encoding["name"], "name");
                    if (!visited.has(reference)) {
                        visited.add(reference);
                        pending.push(reference);
                    }
                }
                for (const key of ["element", "value"]) if (encoding[key] !== undefined) encodings.push(object(object(encoding[key], key)["encoding"], "encoding"));
                if (encoding["alternatives"] !== undefined)
                    for (const alternative of array(encoding["alternatives"], "alternatives")) encodings.push(object(object(alternative, "alternative")["encoding"], "encoding"));
            }
        }
        return result;
    }

    /**
     * The value with the computed fields (specs/Schemas.md#computed-fields) of every Record whose type the layout holds, at
     * every depth, as decoding adds them: each Record's computed fields follow its stored ones, derived from the fields it
     * holds with the rules of the virtual machine, and replace keys of the same names. A value without such a Record is
     * returned as it is. A generation and a model layout carry each computed field's checked expression, so no generated code
     * is needed.
     * @throws {@link GesApiError} when a computed field is a Box, Disc or Poly, which have no value in the TypeScript client.
     */
    withComputedFields(value: GesValue): GesValue {
        return this.hasComputed ? withComputed(value, (name) => this.computedOf(name)) : value;
    }

    /** @internal The computed fields of a record type as the layout writes them; undefined for a type without any. */
    computedOf(name: string): readonly ComputedField[] | undefined {
        return this.types.get(name)?.["computed"] as unknown as readonly ComputedField[] | undefined;
    }

    /** The bound type of the name; a GesApiError when the layout does not hold it or is a model layout. */
    schema(name: string): GesBoundSchema {
        const known = this.bound.get(name);
        if (known !== undefined) return known;
        this.wire();
        const type = this.type(name);
        const kind = choice(type["kind"], ["schema", "message", "messages"] as const);
        const packed = type["packedWidth"] !== undefined && integer(type["packedWidth"], "packedWidth") > 0;
        // A message set binds its parameters, if any, as a message binds its arguments; its members are types of their own.
        const fields = type["fields"] === undefined ? [] : array(type["fields"], "fields");
        const nodes = new Builder(this).bind(name, fields, type["tags"] === undefined ? [] : array(type["tags"], "tags"));
        const schema = GesBoundSchema.create(name, kind, integer(type["maxByteCount"], "maxByteCount"), hex(type["hash"]), hex(type["bindingHash"]), nodes, packed);
        this.bound.set(name, schema);
        schema.open = this.openNames(type);
        if (this.hasComputed) schema.computed = (type) => this.computedOf(type);
        schema.labels = fields.map((field) => (object(field, "field")["unlabeled"] === true ? "_" : text(object(field, "field")["name"], "name")));
        if (kind === "messages") {
            schema.members = array(type["members"], "members").map((member) => this.schema(text(member, "member")));
            schema.memberWidth = integer(type["memberWidth"], "memberWidth");
        }
        return schema;
    }

    /** @internal The names an open type declares, computed fields included; undefined for any other. */
    openNames(type: LayoutObject): ReadonlySet<string> | undefined {
        if (type["open"] !== true) return undefined;
        return new Set([...array(type["fields"], "fields"), ...array(type["computed"] ?? [], "computed")].map((field) => text(object(field, "field")["name"], "name")));
    }

    // A model layout has no encodings to bind.
    private wire(): void {
        if (this.isModel) fail("A model layout describes no wire encoding; read a generation layout (ges schema layout --root).");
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

    bind(name: string, fields: LayoutValue[], tags: LayoutValue[]): SchemaNode[] {
        this.levels.set(name, 1);
        for (const field of fields) this.field(object(field, "field"), "", true);
        // A message's tags follow its arguments, one bit each.
        for (const tag of tags) {
            const node = this.node("#" + text(tag, "tag"));
            node.kind = NodeKind.Boolean;
            node.width = 1;
            node.name = text(tag, "tag");
            node.isTagBit = true;
            node.next = this.nodes.length + 1;
            this.nodes.push(node);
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
        const index = this.nodes.length;
        this.encoding(object(field["encoding"], "encoding"), path, field["optional"] === true, top && field["key"] === true);
        if (field["default"] !== undefined) this.nodes[index]!.fallback = object(field["default"], "default");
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
            name: path.slice(Math.max(path.lastIndexOf("."), path.lastIndexOf(":")) + 1),
            shape: NodeShape.Plain,
            unit: GesQuantityUnit.none,
            percentage: false,
            tags: undefined,
            schemaName: "",
            keyedHandle: false,
            handleView: "",
            lower: 0n,
            numerator: 1,
            tenPower: 1,
            isTagBit: false,
            fallback: undefined,
            depthLimit: 0,
            temporal: 0,
            open: undefined,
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
                node.tags = array(encoding["tags"], "tags").map((tag) => text(tag, "tag"));
                node.maxIndex = BigInt(node.tags.length - 1);
                node.width = integer(encoding["width"], "width");
                break;
            case "flags":
                node.kind = NodeKind.Flags;
                node.tags = array(encoding["tags"], "tags").map((tag) => text(tag, "tag"));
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
                    // The path names the alternative's type, as `facing:Tag`, never its label.
                    const own = text(alternative["path"], "path");
                    this.encoding(object(alternative["encoding"], "encoding"), path + own.slice(own.lastIndexOf(":")), false, false);
                }
                break;
            }
            case "list": {
                const element = object(object(encoding["element"], "element")["encoding"], "encoding");
                const depth = encoding["depth"] === undefined ? 0 : integer(encoding["depth"], "depth");
                node.kind = NodeKind.List;
                if (encoding["dice"] === true) node.shape = NodeShape.Dice;
                // The deepest level of a recursive List holds no element: it is empty and takes no bits. The List recurses
                // into the enclosing schema that its element is, or that is an alternative of its element.
                const reached = (element["kind"] === "union" ? array(element["alternatives"], "alternatives").map((alternative) => object(object(alternative, "alternative")["encoding"], "encoding")) : [element])
                    .filter((candidate) => candidate["kind"] === "schema")
                    .map((candidate) => this.levels.get(text(candidate["name"], "name")) ?? 0);
                if (depth > 0 && reached.some((level) => level >= depth)) {
                    node.depthLimit = depth;
                    break;
                }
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
                node.shape = kind === "point" ? NodeShape.Point : NodeShape.Vector;
                node.unit = unit(encoding["unit"]);
                this.axes(encoding["axes"], path);
                break;
            case "box":
                node.kind = NodeKind.Group;
                node.shape = NodeShape.Geometry;
                for (const corner of array(encoding["corners"], "corners")) this.corner(object(corner, "corner"), path);
                break;
            case "disc":
                node.kind = NodeKind.Group;
                node.shape = NodeShape.Geometry;
                this.corner(object(encoding["center"], "center"), path);
                if (encoding["radius"] !== undefined) this.encoding(object(object(encoding["radius"], "radius")["encoding"], "encoding"), path + ".radius", false, false);
                break;
            case "instant":
            case "dateTime":
            case "date":
            case "time":
            case "yearWeek":
            case "yearMonth":
                // The count, an integer over the field's range (specs/Schemas.md#date-and-time).
                node.kind = NodeKind.Integer;
                node.temporal = 0x40 + temporalTypes.findIndex(([, name]) => name[0]!.toLowerCase() + name.slice(1) === kind);
                node.hasRange = true;
                node.lower = big(encoding["lower"], "lower");
                node.maxIndex = big(encoding["upper"], "upper") - node.lower;
                node.width = integer(encoding["width"], "width");
                break;
            case "duration":
                // The parts the form holds, each an integer named months, days or milliseconds.
                node.kind = NodeKind.Group;
                node.shape = NodeShape.Duration;
                node.temporal = 0x46;
                for (const raw of array(encoding["parts"], "parts")) {
                    const part = object(raw, "part");
                    this.encoding(object(part["encoding"], "encoding"), path + "." + text(part["name"], "name"), false, false);
                }
                break;
            case "poly":
                node.kind = NodeKind.List;
                node.shape = NodeShape.Geometry;
                node.maxCount = integer(encoding["maxCount"], "maxCount");
                node.width = integer(encoding["width"], "width");
                node.positionWidth = bitLength(node.maxCount - 1);
                this.corner(object(encoding["element"], "element"), path, "[]");
                break;
            case "schema": {
                const name = text(encoding["name"], "name");
                const type = this.layout.type(name);
                node.kind = NodeKind.Group;
                node.schemaName = name;
                node.packed = type["packedWidth"] !== undefined && integer(type["packedWidth"], "packedWidth") > 0;
                node.open = this.layout.openNames(type);
                const level = this.levels.get(name) ?? 0;
                this.levels.set(name, level + 1);
                for (const field of array(type["fields"], "fields")) this.field(object(field, "field"), path, false);
                if (level === 0) this.levels.delete(name);
                else this.levels.set(name, level);
                break;
            }
            case "handle":
                node.kind = NodeKind.Group;
                this.handleNode(node, text(encoding["name"], "name"));
                if (encoding["projection"] !== undefined) node.handleView = text(encoding["projection"], "projection");
                this.handle(text(encoding["name"], "name"), encoding["versioned"] === true, path);
                break;
            case "handleMap": {
                node.kind = NodeKind.List;
                node.shape = NodeShape.HandleMap;
                node.maxCount = integer(encoding["maxCount"], "maxCount");
                node.width = integer(encoding["width"], "width");
                node.positionWidth = bitLength(node.maxCount - 1);
                const entry = this.node(path + "[]");
                entry.kind = NodeKind.Group;
                this.nodes.push(entry);
                const keyNode = this.node(path + "[].key");
                keyNode.kind = NodeKind.Group;
                this.handleNode(keyNode, text(encoding["key"], "key"));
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

    private handleNode(node: SchemaNode, name: string): void {
        node.shape = NodeShape.Handle;
        node.schemaName = name;
        node.keyedHandle = this.layout.handle(name)["form"] === "keyed";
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
    node.unit = unit(encoding["unit"]);
    node.percentage = encoding["type"] === "Percentage";
    if (encoding["lower"] !== undefined) node.lower = big(encoding["lower"], "lower");
    if (kind === "quantized") {
        node.numerator = integer(encoding["numerator"], "numerator");
        node.tenPower = integer(encoding["tenPower"], "tenPower");
    }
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

function unit(value: LayoutValue | undefined): GesQuantityUnit {
    const name = value === undefined ? "none" : text(value, "unit");
    return name === "none" ? GesQuantityUnit.none : (GesQuantityUnits.parseTypeName(name) ?? fail("The layout holds an unknown unit '" + name + "'."));
}

function handleKey(encoding: LayoutObject): GesLayoutHandleKey {
    const named = encoding["named"] === undefined ? "" : text(encoding["named"], "named");
    if (encoding["kind"] === "text")
        return { isText: true, maxLength: integer(encoding["maxCount"], "maxCount"), minimum: 0n, maximum: 0n, named, idValues: encoding["set"] ?? encoding["record"] ? encoding : undefined };
    if (encoding["kind"] !== "integer") fail("A handle key is an integer or a Text.");
    if (encoding["range"] !== true) return { isText: false, maxLength: 0, minimum: -(1n << 63n), maximum: (1n << 63n) - 1n, named };
    const lower = big(encoding["lower"], "lower");
    return { isText: false, maxLength: 0, minimum: lower, maximum: lower + big(encoding["maxIndex"], "maxIndex"), named };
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
