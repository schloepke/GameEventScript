// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The networkApi kind for the TypeScript client: the real client connection runs the scripted steps against a server
// replayed from a recording of the C# server (scripts/prepare-network-fixtures.py, the C# fixture exporter's --network
// mode). The recording holds every call the C# run made on its server, with the arguments that come from the client and
// the server's answers; it holds no client result. The replayed server checks each call the client run makes: a call,
// argument or packet the recording does not hold, or a recorded call the run does not make, ends the case with status
// error and a detail. The trace and the client's state come from the TypeScript client alone, so the runner compares
// them with the corpus expectations like those of any other adapter. Store steps of the server replay its recorded trace
// lines; those of the client run on the client's store caches. A client that owns stores with objects needs the optional
// capability network-client-stores, which this client lacks. With clientEnd the client connection belongs to a client
// end, which serves the client's send, publish, tick and close steps; each later attempt of its connector replays the
// next recorded server setup over a new link. With serverEnd the recording holds the C# server end, which resumes the
// sessions of reconnecting clients when the case asks for it: its events arrive as recorded trace lines.

import { readFileSync } from "node:fs";
import process from "node:process";
import { GesApiError, GesHandle, GesSchemaLayout, GesValue, type GesChangeBase } from "../../packages/runtime/src/index.js";
import {
    GesBoundNetwork,
    GesNetworkClientEnd,
    GesNetworkConnection,
    GesNetworkOptions,
    GesNetworkReconnect,
    type GesNetworkEndEvent,
    type GesNetworkLink,
    GesSubscriptionTarget,
    type GesChangeOperation,
    type GesChangeVerb,
    type GesNetworkEvent,
    type GesNetworkSendStatus,
    type GesNetworkState,
    type GesStoreEvent,
} from "../../packages/network/src/index.js";
import { GesLeaseView } from "../../packages/network/src/lease.js";
import { createHandle } from "../../packages/runtime/src/handle-id.js";
import { array, construct, fields, text, type Json, type JsonObject } from "./transport.js";

const never = Number.MAX_SAFE_INTEGER;

/** The recording does not match the client run; the case ends with status error. */
class Divergence extends Error {}

/**
 * A fixture: the recorded case input, the client's generation layout, the server recording and the value JSON of the GES
 * literals of the client's change steps (operands as `parse` reads them, keys as `parse strict`, null for no data).
 */
interface Fixture {
    readonly input: Json;
    readonly layout: string | null;
    readonly script: JsonObject[];
    readonly literals: JsonObject;
    readonly keys: JsonObject;
}

let fixtures: Map<string, Fixture> | undefined;

// The fixture directory: GES_NETWORK_FIXTURES or artifacts/typescript/network-fixtures beside the compiled adapter.
function directory(): string {
    const configured = (process as unknown as { env: Record<string, string | undefined> }).env["GES_NETWORK_FIXTURES"];
    if (configured !== undefined && configured !== "") return configured;
    const script = process.argv[1]!.replace(/\\/g, "/");
    return script.slice(0, script.lastIndexOf("/")) + "/../../network-fixtures";
}

function fixture(id: string): Fixture {
    if (fixtures === undefined) {
        fixtures = new Map();
        const root = directory();
        let manifest: string;
        try {
            manifest = readFileSync(root + "/manifest.tsv", "utf8");
        } catch {
            throw new Divergence("No network fixtures in " + root + "; scripts/test-typescript.sh exports them with .NET.");
        }
        const rows = manifest.split("\n").filter((row) => row !== "");
        if (rows[0] !== "GES-NETWORK-FIXTURES-V1") throw new Divergence("Unknown network fixture manifest.");
        for (const row of rows.slice(1)) {
            const [caseId, file] = row.split("\t");
            const parsed = JSON.parse(readFileSync(root + "/" + file, "utf8")) as JsonObject;
            if (parsed["id"] !== caseId) throw new Divergence("The network fixture " + file + " belongs to another case.");
            fixtures.set(caseId!, {
                input: parsed["input"]!,
                layout: parsed["layout"] as string | null,
                script: parsed["script"] as JsonObject[],
                literals: (parsed["literals"] ?? {}) as JsonObject,
                keys: (parsed["keys"] ?? {}) as JsonObject,
            });
        }
    }
    const found = fixtures.get(id);
    if (found === undefined) throw new Divergence("No network fixture records " + id + "; export the fixtures again.");
    return found;
}

// JSON with sorted keys, which compares the case input with the recorded one independent of key order.
function canonical(value: Json | undefined): string {
    if (value === null || typeof value !== "object") return JSON.stringify(value);
    if (Array.isArray(value)) return "[" + value.map(canonical).join(",") + "]";
    return "{" + Object.keys(value).sort().map((key) => JSON.stringify(key) + ":" + canonical(value[key])).join(",") + "}";
}

/** Runs one networkApi case; a divergence from the recording becomes status error. */
export function networkApi(id: string, input: JsonObject): Json {
    try {
        const recorded = fixture(id);
        if (canonical(recorded.input) !== canonical(input)) throw new Divergence("The network fixture of " + id + " is stale: its input differs from the corpus.");
        return run(input, recorded);
    } catch (error) {
        if (error instanceof Divergence) return { status: "error", detail: error.message };
        throw error;
    }
}

function fromHex(value: string): Uint8Array {
    if (value.length % 2 !== 0 || !/^[0-9A-Fa-f]*$/.test(value)) throw new GesApiError("Invalid hex.");
    const bytes = new Uint8Array(value.length / 2);
    for (let index = 0; index < bytes.length; index++) bytes[index] = parseInt(value.slice(index * 2, index * 2 + 2), 16);
    return bytes;
}

function toHex(bytes: Uint8Array): string {
    let result = "";
    for (const byte of bytes) result += byte.toString(16).padStart(2, "0");
    return result;
}

function integer(value: Json | undefined): number {
    if (typeof value !== "number" || !Number.isSafeInteger(value)) throw new GesApiError("An integer is required.");
    return value;
}

function options(raw: Json | undefined): GesNetworkOptions {
    const result = new GesNetworkOptions();
    const object = raw as JsonObject;
    for (const name of Object.keys(object)) {
        const value = object[name];
        switch (name) {
            case "transport":
                // A datagram case needs network-datagram, which this client lacks; the runner never sends it here.
                if (value !== "message" && value !== "stream") throw new Divergence("The client has no datagram transport.");
                result.transport = value;
                break;
            case "maxPacketBytes": result.maxPacketBytes = integer(value); break;
            case "maxBaselineBytes": result.maxBaselineBytes = integer(value); break;
            case "maxPendingReceiveBytes": result.maxPendingReceiveBytes = integer(value); break;
            case "maxFramesPerSecond": result.maxFramesPerSecond = integer(value); break;
            case "maxSendQueueBytes": result.maxSendQueueBytes = integer(value); break;
            case "timeoutMicroseconds": result.timeoutMicroseconds = integer(value); break;
            case "keepaliveMicroseconds": result.keepaliveMicroseconds = integer(value); break;
            case "ackDelayMicroseconds": result.ackDelayMicroseconds = integer(value); break;
            case "sendBudgetBytesPerSecond": result.sendBudgetBytesPerSecond = integer(value); break;
            case "maxTransferBytes": result.maxTransferBytes = integer(value); break;
            case "deflateTransfers": result.deflateTransfers = value === true; break;
            case "maxStoreBytes": result.maxStoreBytes = integer(value); break;
            case "maxSubscriptions": result.maxSubscriptions = integer(value); break;
            case "maxSubscribedBytes": result.maxSubscribedBytes = integer(value); break;
            // A resume window belongs to a server; a client's options accept it within its range and ignore it.
            case "resumeWindowMicroseconds":
                if (integer(value) < 0 || integer(value) > GesNetworkReconnect.maximumDelayMicroseconds) throw new GesApiError("The resume window is 0 to one hour.");
                break;
            case "clientSecurity":
            case "serverSecurity":
                if (value !== "none") throw new Divergence("The client has no GES encryption.");
                break;
            default: throw new Divergence("Unknown network option " + name + ".");
        }
    }
    return result;
}

// The calls the steps and the simulator make on one side.
interface Endpoint {
    readonly maxPacketBytes: number;
    readonly nextDeadline: number;
    readonly now: number;
    readonly state: GesNetworkState;
    readonly canReceive: boolean;
    readonly frameRefill: number;
    transmit(buffer: Uint8Array): number;
    advance(now: number): void;
    receive(data: Uint8Array, now: number): void;
}

/** The server as the recording answers it. */
class ReplayedServer implements Endpoint {
    private position = 0;

    constructor(private readonly script: JsonObject[]) {}

    get maxPacketBytes(): number {
        return integer(this.next("maxPacketBytes")["result"]);
    }

    get nextDeadline(): number {
        const value = this.next("nextDeadline")["result"] as number;
        return value >= never ? never : value;
    }

    get now(): number {
        return integer(this.next("now")["result"]);
    }

    get state(): GesNetworkState {
        return this.next("state")["result"] as GesNetworkState;
    }

    get canReceive(): boolean {
        return this.next("canReceive")["result"] === true;
    }

    get frameRefill(): number {
        return integer(this.next("frameRefill")["result"]);
    }

    /** The next recorded call, which must be this one. */
    next(op: string): JsonObject {
        const entry = this.script[this.position];
        if (entry === undefined) throw new Divergence("The client run made the server call " + op + " beyond the recording.");
        if (entry["op"] !== op) throw new Divergence("The client run made the server call " + op + " where the recording holds " + entry["op"] + " (call " + this.position + ").");
        this.position++;
        return entry;
    }

    /** A recorded action: its error, if it threw one, is thrown again. */
    act(op: string, check?: (entry: JsonObject) => boolean): JsonObject {
        const entry = this.next(op);
        if (check !== undefined && !check(entry)) throw new Divergence("The client run passed the server call " + op + " other arguments than the recording (call " + (this.position - 1) + ").");
        const error = entry["error"];
        if (error === "invalidOperation" || error === "invalidArgument") throw new GesApiError("Recorded server error.", error);
        return entry;
    }

    transmit(buffer: Uint8Array): number {
        const bytes = fromHex(text(this.next("transmit")["result"]));
        if (bytes.length > buffer.length) throw new Divergence("A recorded server packet exceeds the transmit buffer.");
        buffer.set(bytes);
        return bytes.length;
    }

    advance(now: number): void {
        this.act("advance", (entry) => entry["now"] === now);
    }

    receive(data: Uint8Array, now: number): void {
        const hex = toHex(data);
        const entry = this.script[this.position];
        if (entry?.["op"] === "receive" && entry["bytes"] !== hex)
            throw new Divergence("The client sent the packet " + hex + " where the C# client sent " + entry["bytes"] + " (call " + this.position + ").");
        this.act("receive", (recorded) => recorded["now"] === now);
    }

    status(op: string): GesNetworkSendStatus {
        return this.act(op)["result"] as GesNetworkSendStatus;
    }

    /** The lines an owner of the server logged while answering during the last step, if the recording holds any. */
    logged(): string[] {
        const entry = this.script[this.position];
        if (entry?.["op"] !== "logged") return [];
        this.position++;
        return array(entry["result"]).map(text);
    }

    /** Ends the replay: every recorded call must have been made. */
    finish(): void {
        if (this.position < this.script.length)
            throw new Divergence("The client run left " + (this.script.length - this.position) + " recorded server calls unmade, first " + this.script[this.position]!["op"] + " (call " + this.position + ").");
    }
}

/** The client connection as an endpoint. */
class Client implements Endpoint {
    constructor(readonly connection: GesNetworkConnection) {}

    get maxPacketBytes(): number {
        return this.connection.maxPacketBytes;
    }

    get nextDeadline(): number {
        return this.connection.nextDeadline;
    }

    get now(): number {
        return this.connection.now;
    }

    get state(): GesNetworkState {
        return this.connection.state;
    }

    get canReceive(): boolean {
        return this.connection.canReceive;
    }

    get frameRefill(): number {
        return this.connection.frameRefill;
    }

    transmit(buffer: Uint8Array): number {
        return this.connection.transmit(buffer);
    }

    advance(now: number): void {
        this.connection.advance(now);
    }

    receive(data: Uint8Array, now: number): void {
        this.connection.receive(data, now);
    }
}

interface Flight {
    readonly time: number;
    readonly sequence: number;
    readonly bytes: Uint8Array;
}

// GesNetworkSimulator for stream and message connections, which have no loss, duplicates or reordering. The delays the C#
// simulator drew from its seed come from the recording, in the same order as its other server calls.
class Simulator {
    private static readonly heldPackets = 64;
    private readonly toServer: Flight[] = [];
    private readonly toClient: Flight[] = [];
    private readonly buffer = new Uint8Array(65535 + 3);
    private lastToServer = 0;
    private lastToClient = 0;
    private sequence = 0;
    private now = 0;
    private dropped = false;

    // As GesNetworkSimulator, the link starts at the time of both connections, later than 0 for a reconnect.
    constructor(private readonly client: Client, private readonly server: ReplayedServer) {
        this.now = this.lastToServer = this.lastToClient = client.now;
    }

    /** Ends the transport: the packets on their way are lost, both sides see its end and the link moves no further packets. */
    dropTransport(): void {
        this.toServer.length = 0;
        this.toClient.length = 0;
        this.dropped = true;
        this.client.connection.transportClosed();
        this.server.act("transportClosed");
    }

    static validate(link: JsonObject): void {
        const value = (name: string): number => (name in link ? integer(link[name]) : 0);
        const loss = value("lossPerMille");
        const duplicate = value("duplicatePerMille");
        if (value("latencyMicroseconds") < 0 || value("jitterMicroseconds") < 0 || loss < 0 || loss > 1000 || duplicate < 0 || duplicate > 1000)
            throw new GesApiError("The link is out of its range.");
        // Loss, duplicates and reordering require datagram connections.
        if (loss > 0 || duplicate > 0 || link["reorder"] === true) throw new GesApiError("Loss, duplicates and reordering require datagram connections.");
    }

    private get nextDeadline(): number {
        let deadline = Math.min(this.deadline(this.client, this.server, this.toServer), this.deadline(this.server, this.client, this.toClient));
        deadline = Math.min(deadline, Simulator.arrival(this.toServer, this.server));
        deadline = Math.min(deadline, Simulator.arrival(this.toClient, this.client));
        return Math.max(deadline, this.now);
    }

    advance(now: number): void {
        if (now < this.now) throw new GesApiError("Time does not go back.");
        for (;;) {
            this.transmitAll();
            const next = this.nextDeadline;
            if (next > now || next === never) break;
            this.now = next;
            const toServer = Simulator.arrival(this.toServer, this.server) <= next;
            const toClient = Simulator.arrival(this.toClient, this.client) <= next;
            if (toServer && (!toClient || this.toServer[0]!.sequence < this.toClient[0]!.sequence)) this.deliver(this.toServer, this.server);
            else if (toClient) this.deliver(this.toClient, this.client);
            else {
                this.client.advance(next);
                this.server.advance(next);
            }
        }
        this.now = now;
        this.client.advance(now);
        this.server.advance(now);
        this.transmitAll();
    }

    private deadline(sender: Endpoint, receiver: Endpoint, queue: Flight[]): number {
        const deadline = sender.nextDeadline;
        return deadline <= sender.now && Simulator.held(sender, receiver, queue) ? never : deadline;
    }

    private static arrival(queue: Flight[], receiver: Endpoint): number {
        if (queue.length === 0) return never;
        const time = queue[0]!.time;
        return receiver.canReceive ? time : Math.max(time, receiver.frameRefill);
    }

    private deliver(queue: Flight[], receiver: Endpoint): void {
        receiver.advance(this.now);
        if (!receiver.canReceive) return;
        const flight = queue.shift()!;
        receiver.receive(flight.bytes, this.now);
    }

    private transmitAll(): void {
        if (this.dropped) return;
        this.lastToServer = this.send(this.client, this.server, this.toServer, this.lastToServer);
        this.lastToClient = this.send(this.server, this.client, this.toClient, this.lastToClient);
    }

    private static held(sender: Endpoint, receiver: Endpoint, queue: Flight[]): boolean {
        return queue.length >= Simulator.heldPackets && !receiver.canReceive && sender.state !== "closed";
    }

    private send(sender: Endpoint, receiver: Endpoint, queue: Flight[], last: number): number {
        let length: number;
        while (!Simulator.held(sender, receiver, queue) && (length = sender.transmit(this.buffer)) > 0) {
            const delay = integer(this.server.next("delay")["result"]);
            const time = (last = Math.max(this.now + delay, last));
            let index = queue.length;
            while (index > 0 && queue[index - 1]!.time > time) index--;
            queue.splice(index, 0, { time, sequence: this.sequence++, bytes: this.buffer.slice(0, length) });
        }
        return last;
    }
}

function fnv(bytes: Uint8Array): string {
    let hash = 0xcbf29ce484222325n;
    for (const byte of bytes) hash = ((hash ^ BigInt(byte)) * 0x100000001b3n) & 0xffffffffffffffffn;
    return hash.toString(16).padStart(16, "0");
}

function shown(bytes: Uint8Array): string {
    if (bytes.length <= 32) return bytes.length === 0 ? "-" : toHex(bytes);
    return bytes.length + ":" + fnv(bytes);
}

function packet(bytes: Uint8Array): string {
    return bytes.length <= 512 ? toHex(bytes) : shown(bytes);
}

function payload(raw: Json | undefined): Uint8Array {
    const object = raw as JsonObject;
    if ("hex" in object) return fromHex(text(object["hex"]));
    const bytes = new Uint8Array(integer(object["length"]));
    const seed = integer(object["seed"]);
    for (let index = 0; index < bytes.length; index++) bytes[index] = (index + seed) % 251;
    return bytes;
}

function setupError(code: string): Json {
    return { status: "ok", network: { error: { code } } };
}

// The reconnect policy of a client end: the given fields, the others at their defaults.
function reconnectPolicy(raw: JsonObject): GesNetworkReconnect {
    const value = (name: string): number | undefined => (name in raw ? integer(raw[name]) : undefined);
    return new GesNetworkReconnect({
        firstDelayMicroseconds: value("firstDelayMicroseconds"),
        factorPercent: value("factorPercent"),
        maxDelayMicroseconds: value("maxDelayMicroseconds"),
        maxAttempts: value("maxAttempts"),
        jitterPercent: value("jitterPercent"),
        resume: "resume" in raw ? raw["resume"] === true : undefined,
    });
}

// A link of a client end that moves no packets, which the steps and the simulator move.
class StepLink implements GesNetworkLink {
    constructor(readonly connection: GesNetworkConnection) {}

    receive(): void {}

    transmit(): void {}

    release(): void {}
}

function run(input: JsonObject, recorded: Fixture): Json {
    fields(input, ...["sources", "clientSources", "network", "options", "clientOptions", "token", "link", "steps", "serverEnd", "clientEnd"].filter((name) => (name !== "serverEnd" && name !== "clientEnd") || name in input));
    const script = recorded.script;
    // The C# adapter binds the server before the client; a server that fails to bind ends the case before the client.
    // An empty recording: the C# client failed before its server was created.
    const start = script[0];
    if (start !== undefined && start["op"] !== "server") throw new Divergence("The recording does not start with the server setup.");
    if (start?.["stage"] === "bind") return setupError(text(start["error"]));
    if (recorded.layout === null) throw new Divergence("The recording holds no client layout.");
    let connection: GesNetworkConnection;
    let layout: GesSchemaLayout;
    let end: GesNetworkClientEnd | undefined;
    // The clock of a client end, which the advance steps set, and the attempts of its connector.
    const clock = { elapsedMicroseconds: 0 };
    let attempts = 0;
    let reattach = (): void => {};
    try {
        layout = GesSchemaLayout.parse(recorded.layout);
        const network = GesBoundNetwork.fromLayout(layout, text(input["network"]));
        const clientOptions = options(input["clientOptions"]);
        const token = fromHex(text(input["token"]));
        if ("clientEnd" in input) {
            const raw = fields(input["clientEnd"], ...Object.keys(input["clientEnd"] as JsonObject).filter((key) => key === "reconnect"));
            const policy = "reconnect" in raw ? reconnectPolicy(raw["reconnect"] as JsonObject) : undefined;
            const connector = {
                transport: clientOptions.transport,
                connect: (target: GesNetworkConnection): GesNetworkLink => {
                    if (attempts++ > 0) reattach();
                    return new StepLink(target);
                },
            };
            end = new GesNetworkClientEnd(network, connector, clientOptions, token, clock, policy);
            connection = end.connection;
        } else connection = GesNetworkConnection.createClient(network, token, 0, clientOptions);
    } catch (error) {
        if (error instanceof GesApiError) return setupError("invalidArgument");
        throw error;
    }
    if (start === undefined) throw new Divergence("The C# client failed to set up where the TypeScript client did not.");
    if (start["stage"] === "create") return setupError(text(start["error"]));
    const server = new ReplayedServer(script.slice(1));
    const client = new Client(connection);
    const link = input["link"];
    // Each later attempt of the client end connects to the next recorded server, with a new link over it.
    reattach = () => {
        server.next("server");
        if (simulator !== undefined) simulator = new Simulator(client, server);
        for (const packets of sent.values()) packets.length = 0;
    };
    let simulator: Simulator | undefined;
    if (link !== null && typeof link === "object") {
        try {
            Simulator.validate(link as JsonObject);
        } catch (error) {
            if (error instanceof GesApiError) {
                server.finish();
                return setupError("invalidArgument");
            }
            throw error;
        }
        simulator = new Simulator(client, server);
    } else if (link === "loopback") simulator = new Simulator(client, server);

    const trace: string[] = [];
    const leaseViews = new LeaseViews();
    const sent = new Map<string, Uint8Array[]>([["client", []], ["server", []]]);
    // A client end reports store events to the listeners of its caches, in event order.
    if (end !== undefined)
        for (const store of connection.network.stores)
            if (store.side === "server") connection.store(store.type.name, store.view.name).listen((event) => trace.push(...storeLines("client", store.index, event)));
    const handler = (next: GesNetworkEndEvent): void => {
        const shownLine = endLine(next);
        if (shownLine !== undefined) trace.push(shownLine);
    };
    let now = 0;
    for (const raw of array(input["steps"])) {
        const step = raw as JsonObject;
        const action = text(step["action"]);
        const name = step["side"] === "client" ? "client" : "server";
        const isClient = name === "client";
        try {
            if (end !== undefined && isClient && endStep(end, action, step, trace)) {
                // The end served the step.
            } else switch (action) {
                case "advance":
                    now = integer(step["now"]);
                    clock.elapsedMicroseconds = now;
                    if (simulator !== undefined) simulator.advance(now);
                    else {
                        connection.advance(now);
                        server.advance(now);
                    }
                    break;
                case "accept":
                    server.act("accept");
                    break;
                case "refuse":
                    server.act("refuse");
                    break;
                case "close":
                    if (isClient) connection.close(text(step["detail"]));
                    else server.act("close", (entry) => (entry["reconnect"] === true) === (step["reconnect"] === true));
                    break;
                case "dropTransport":
                    if (simulator !== undefined) simulator.dropTransport();
                    else {
                        connection.transportClosed();
                        server.act("transportClosed");
                    }
                    for (const packets of sent.values()) packets.length = 0;
                    break;
                case "send":
                case "publish":
                    send(trace, name, action, isClient ? connection : server, step);
                    break;
                case "cancel": {
                    const cancelled = isClient
                        ? "code" in step
                            ? connection.cancel(integer(step["route"]), integer(step["id"]), text(step["code"]))
                            : connection.cancel(integer(step["route"]), integer(step["id"]))
                        : server.act("cancel")["result"] === true;
                    trace.push(name + " cancel " + (cancelled ? "true" : "false"));
                    break;
                }
                case "subscribe":
                case "unsubscribe":
                    // Topic subscriptions belong to the server; a client connection rejects them.
                    if (isClient) throw new GesApiError("This is a client connection.", "invalidOperation");
                    server.act(action);
                    break;
                case "unpublish":
                    // A topic of a server end; no step of a client connection, as in the C# adapter.
                    if (!isClient) server.act("unpublish");
                    break;
                case "beginTick":
                    if (isClient) connection.beginTick();
                    else server.act("beginTick");
                    break;
                case "include":
                    if (isClient) connection.include(integer(step["route"]));
                    else server.act("include");
                    break;
                case "endTick":
                    trace.push(name + " endTick " + (isClient ? connection.endTick() : server.status("endTick")));
                    break;
                case "receive":
                    if (isClient) connection.receive(fromHex(text(step["bytes"])), now);
                    else server.receive(fromHex(text(step["bytes"])), now);
                    break;
                case "transmit": {
                    const side: Endpoint = isClient ? client : server;
                    const buffer = new Uint8Array(side.maxPacketBytes + 5);
                    const packets = sent.get(name)!;
                    packets.length = 0;
                    let length: number;
                    while ((length = side.transmit(buffer)) > 0) {
                        packets.push(buffer.slice(0, length));
                        trace.push(name + " packet " + packet(buffer.subarray(0, length)));
                    }
                    break;
                }
                case "deliver": {
                    const from = sent.get(isClient ? "server" : "client")!;
                    for (const position of array(step["packets"])) {
                        const index = integer(position);
                        if (index >= from.length) throw new GesApiError("No such packet.");
                        if (isClient) connection.receive(from[index]!, now);
                        else server.receive(from[index]!, now);
                    }
                    break;
                }
                case "transportClosed":
                    if (isClient) connection.transportClosed();
                    else server.act("transportClosed");
                    break;
                case "budget":
                    if (isClient) connection.sendBudgetBytesPerSecond = integer(step["bytesPerSecond"]);
                    else server.act("budget");
                    break;
                case "leaseView":
                    trace.push(leaseViews.step(connection, step));
                    break;
                case "own":
                case "storeChanged":
                case "answer":
                case "compensationAnswer":
                case "setParty":
                case "leases":
                case "lease":
                case "storeSubscribe":
                case "storeUnsubscribe":
                case "fetch":
                case "resolve":
                case "read":
                case "list":
                case "change":
                case "compensate":
                    if (isClient) trace.push(...new ClientStores(connection, layout, recorded).run(action, step));
                    else trace.push(...array(server.act("store", (entry) => entry["action"] === action)["result"]).map(text));
                    break;
                default:
                    throw new Divergence("The step " + action + " needs a capability the TypeScript client does not have.");
            }
        } catch (error) {
            if (!(error instanceof GesApiError)) throw error;
            trace.push(name + " error " + error.reason);
        }
        trace.push(...server.logged());
        if (end !== undefined) end.poll(handler);
        else drainClient(connection, trace);
        trace.push(...leaseViews.takeChanges());
        drainServer(server, trace);
    }
    end?.release();
    const result = {
        status: "ok",
        network: {
            trace,
            client: {
                state: connection.state,
                security: connection.security,
                roundTripMicroseconds: connection.roundTripMicroseconds,
                queuedSendBytes: connection.queuedSendBytes,
                pendingReceiveBytes: connection.pendingReceiveBytes,
            },
            server: server.next("describe")["result"]!,
        },
    };
    server.finish();
    return result;
}

// Serves a client step of a case with clientEnd through the end; false for the steps the connection serves.
function endStep(end: GesNetworkClientEnd, action: string, step: JsonObject, trace: string[]): boolean {
    switch (action) {
        case "send":
        case "publish":
            send(trace, "client", action, end, step);
            return true;
        case "beginTick":
            end.beginTick();
            return true;
        case "include":
            end.include(integer(step["route"]));
            return true;
        case "endTick":
            trace.push("client endTick " + end.endTick());
            return true;
        case "close":
            end.close(text(step["detail"]));
            return true;
        default:
            return false;
    }
}

// The trace line of a client end's event, as the C# adapter writes it; undefined for received.
function endLine(next: GesNetworkEndEvent): string | undefined {
    const by = next.byPeer ? "peer" : "local";
    switch (next.kind) {
        case "received": return undefined;
        case "reconnecting": return "client reconnecting " + next.attempt + " " + next.delayMicroseconds + " " + next.code + " " + by + ' "' + next.detail + '"';
        case "reconnected": return "client reconnected " + (next.resumed ? "resumed" : "new") + " " + next.security;
        case "disconnected": return line("client", { ...next, kind: "closed" });
        default: return line("client", next);
    }
}

function send(trace: string[], name: string, action: string, side: GesNetworkConnection | GesNetworkClientEnd | ReplayedServer, step: JsonObject): void {
    const route = integer(step["route"]);
    const bytes = payload(step["payload"]);
    const call = (): GesNetworkSendStatus =>
        side instanceof ReplayedServer ? side.status(action) : action === "send" ? side.send(route, bytes) : side.publish(route, bytes);
    if (!("count" in step)) {
        trace.push(name + " " + action + " " + call());
        return;
    }
    let last: GesNetworkSendStatus = "queued";
    let run = 0;
    const count = integer(step["count"]);
    for (let index = 0; index < count; index++) {
        const status = call();
        if (run > 0 && status !== last) {
            trace.push(name + " " + action + " " + last + " x" + run);
            run = 0;
        }
        last = status;
        run++;
    }
    trace.push(name + " " + action + " " + last + " x" + run);
}

interface EventFields {
    readonly kind: string;
    readonly route: number;
    readonly payload: Uint8Array;
    readonly code: string;
    readonly detail: string;
    /** Whether this side closed with a local cause; the client never has one, a recorded server may. */
    readonly cause?: boolean;
    readonly byPeer: boolean;
    readonly transferId: number;
    readonly bytes: number;
    readonly total: number;
    readonly tickNumber: number;
}

// The trace line of an event, or undefined for `none`.
function line(name: string, next: EventFields): string | undefined {
    const by = next.byPeer ? "peer" : "local";
    switch (next.kind) {
        case "none": return undefined;
        case "connecting": return name + " connecting " + shown(next.payload);
        case "connected": return name + " connected";
        case "message": return name + " message " + next.route + " " + shown(next.payload);
        case "closed": return name + " closed " + next.code + " " + by + ' "' + next.detail + '"' + (next.cause === true ? " cause" : "");
        case "transferProgress": return name + " progress " + next.route + " " + next.transferId + " " + next.bytes + "/" + next.total;
        case "transferCancelled": return name + " cancelled " + next.route + " " + next.transferId + " " + next.code + " " + by;
        case "tick": return name + " tick " + next.tickNumber;
        default: throw new Divergence("A store event without its store.");
    }
}

// The trace lines of a store event of the client, as the C# adapter writes them.
function storeLines(name: string, route: number, event: GesStoreEvent): string[] {
    switch (event.kind) {
        case "updated":
            return [
                name + " store " + route,
                ...event.changes.map((change) => name + " storeChange " + change.kind + " " + identity(change.handle)),
                ...event.added.map((handle) => name + " cacheAdded " + identity(handle)),
                ...event.changed.map((handle) => name + " cacheChanged " + identity(handle)),
                ...event.removed.map((removal) => name + " cacheRemoved " + identity(removal.handle) + " " + removal.reason),
                ...event.evicted.map((removal) => name + " cacheEvicted " + identity(removal.handle)),
            ];
        case "subscriptionRefused": {
            const target = event.target;
            const type = target.kind + " " + target.typeName + viewText(target.projection);
            const shownTarget = target.kind === "store" ? type : type + " " + (target.kind === "root" ? key(target.handle!.id) : identity(target.handle!));
            return [name + " subscriptionRefused " + route + " " + shownTarget + " " + event.refusal];
        }
        case "changeAnswered":
            return [
                name + " changeAnswered " + route + " " + event.transaction + " " + (event.reason === "none" ? "applied" : event.reason) + " " + (event.detail === "" ? "-" : event.detail) +
                    (event.conflicts > 0 ? " " + event.conflicts : "") +
                    (event.issues.length > 0 ? " issues " + event.issues.map((issue) => issue.operation + ":" + (issue.detail === "" ? "-" : issue.detail)).join(",") : ""),
            ];
        case "compensationAnswered":
            return [name + " compensationAnswered " + route + " " + event.transaction + " " + (event.reason === "none" ? "compensated" : event.reason)];
    }
}

function key(value: GesValue): string {
    return value.integerValue !== undefined ? value.integerValue.toString() : value.textValue!;
}

function identity(handle: GesHandle): string {
    return key(handle.id) + (handle.hasPart ? " " + key(handle.part) : "");
}

function version(value: GesValue): string {
    if (value.isNothing) return "-";
    if (value.integerValue !== undefined) return value.integerValue.toString();
    return toHex(value.bytesValue!);
}

const verbs: readonly GesChangeVerb[] = ["set", "add", "subtract", "scale", "raise", "lower", "append", "removeFirst", "remove", "removeAll"];

/** The lease views of the client by name, with the lines of their calls and changes. */
class LeaseViews {
    private readonly views = new Map<string, GesLeaseView>();
    private changes: string[] = [];

    step(connection: GesNetworkConnection, step: JsonObject): string {
        const name = text(step["view"]);
        if ("type" in step) {
            const view = new GesLeaseView(connection, text(step["type"]), GesHandle.parse(text(step["entry"])));
            this.views.set(name, view);
            view.onChange = () => this.changes.push(leaseLine(name, view));
            return leaseLine(name, view);
        }
        const view = this.views.get(name)!;
        const idle = "idle" in step ? integer(step["idle"]) : undefined;
        const call = text(step["call"]);
        if (call === "detach") view.detach();
        const sent = call === "acquire" ? view.acquire(idle) : call === "takeOver" ? view.takeOver(idle) : call === "acted" ? view.acted() : call === "release" ? view.release() : undefined;
        return "client view " + name + " " + call + (sent === undefined ? "" : " " + sent);
    }

    /** The changes the views reported since the last call. */
    takeChanges(): string[] {
        const lines = this.changes;
        this.changes = [];
        return lines;
    }
}

function leaseLine(name: string, view: GesLeaseView): string {
    return (
        "client view " + name + " " + view.state + (view.holder.isNothing ? "" : " " + view.holder.toJson()) +
        (view.lostReason === undefined ? "" : " lost " + view.lostReason) +
        (view.refusal === "none" ? "" : " refused " + view.refusal + (view.refusalDetail === undefined ? "" : " " + view.refusalDetail))
    );
}

/** The store steps of the client, which runs them on its caches like the C# adapter on its connection. */
class ClientStores {
    constructor(
        private readonly connection: GesNetworkConnection,
        private readonly layout: GesSchemaLayout,
        private readonly recorded: Fixture,
    ) {}

    run(action: string, step: JsonObject): string[] {
        const name = "client";
        switch (action) {
            case "storeSubscribe": {
                const target = this.target(step);
                return [name + " storeSubscribe " + (this.connection.subscribeStore(target) ? "true" : "false")];
            }
            case "storeUnsubscribe": {
                const target = this.target(step);
                this.connection.unsubscribeStore(target);
                return [name + " storeUnsubscribe"];
            }
            case "fetch":
                return [name + " fetch " + this.connection.store(this.type(step["type"]).name, view(step)).fetch(text(step["module"]))];
            case "resolve":
                return [name + " resolve " + this.connection.resolve(array(step["handles"]).map((raw) => this.handle(raw as JsonObject)), view(step))];
            case "read": {
                const cache = this.connection.store(this.type(step["type"]).name, view(step));
                return [
                    name + " cache " + cache.typeName + viewText(view(step)) + " " + cache.entries.length,
                    ...cache.entries.map((entry) => name + " entry " + identity(entry.handle) + " " + version(entry.handle.version) + " " + entry.value.toJson()),
                ];
            }
            case "list": {
                const cache = this.connection.store(this.type(step["type"]).name);
                const listed = cache.handles("root" in step ? this.handle(step["root"] as JsonObject) : undefined);
                return [name + " list " + listed.length, ...listed.map((handle) => name + " listed " + identity(handle))];
            }
            case "change": {
                const operations = array(step["operations"]).map((raw) => this.operation(raw as JsonObject));
                let changeKey: GesValue | undefined;
                if ("key" in step) {
                    const found = this.recorded.keys[text(step["key"])];
                    if (found === undefined) throw new Divergence("The fixture holds no value of the change key " + text(step["key"]) + ".");
                    if (found === null) throw new GesApiError("The change key is no data literal.");
                    changeKey = GesValue.fromJson(text(found));
                }
                if (operations.length === 0) throw new GesApiError("A change request has at least one operation.");
                this.connection.store(operations[0]!.typeName, operations[0]!.projection).requestChange(BigInt(integer(step["transaction"])), operations, { key: changeKey, overwrite: step["overwrite"] === true });
                return [name + " change sent"];
            }
            case "compensate":
                this.connection.store(text(step["type"])).compensate(BigInt(integer(step["transaction"])));
                return [name + " compensation sent"];
            default:
                // own, storeChanged, answer, compensationAnswer and setParty on the client need network-client-stores.
                throw new Divergence("The client step " + action + " needs a client that owns stores.");
        }
    }

    private type(raw: Json | undefined) {
        return this.layout.handleType(text(raw));
    }

    // The id of a type as a step gives it: a number, a Text, or a value in the valueApi transport, which the type turns
    // into the canonical text of an id of several values.
    private idValue(typeName: string, raw: Json | undefined): GesValue {
        return raw !== null && typeof raw === "object" ? createHandle(this.layout.handleType(typeName), construct(raw)).id : keyValue(raw);
    }

    // A handle of {"type", "id", "part"}: the id belongs to the root of an attached or keyed type.
    private handle(raw: JsonObject, typeName?: string): GesHandle {
        const type = this.type(typeName ?? raw["type"]);
        const id = this.idValue(type.form === "plain" ? type.name : type.root, raw["id"]);
        const part = "part" in raw ? keyValue(raw["part"]) : GesValue.nothing;
        if (type.form === "plain") return GesHandle.create(type.name, id);
        const root = GesHandle.create(type.root, id);
        return type.form === "keyed" ? GesHandle.createKeyed(type.name, root, part) : GesHandle.createAttached(type.name, root, part);
    }

    // The target of {"type"} for the store, with "root" for the parts of a root or "handle" for one entry.
    private target(step: JsonObject): GesSubscriptionTarget {
        const type = this.type(step["type"]);
        if ("handle" in step) return GesSubscriptionTarget.entry(this.handle(step["handle"] as JsonObject, type.name), view(step));
        if ("root" in step && type.form !== "plain") {
            const root = GesHandle.create(type.root, this.idValue(type.root, step["root"]));
            return GesSubscriptionTarget.root(type.form === "keyed" ? GesHandle.createKeyed(type.name, root) : GesHandle.createAttached(type.name, root), view(step));
        }
        return GesSubscriptionTarget.store(type.name, view(step));
    }

    // An operation of {"verb", "type", "entry", "path", "operand", "base", "projection"}; the operand's value comes from the fixture.
    private operation(raw: JsonObject): GesChangeOperation {
        const verbText = text(raw["verb"]).toLowerCase();
        const verb = verbs.find((candidate) => candidate.toLowerCase() === verbText);
        if (verb === undefined) throw new GesApiError("Unknown verb.");
        let operand: GesValue | undefined;
        if ("operand" in raw) {
            const found = this.recorded.literals[text(raw["operand"])];
            if (typeof found !== "string") throw new Divergence("The fixture holds no value of the operand " + text(raw["operand"]) + ".");
            operand = GesValue.fromJson(found);
        }
        return {
            verb,
            typeName: text(raw["type"]),
            ...("entry" in raw ? { entry: this.handle(raw["entry"] as JsonObject) } : {}),
            ...("path" in raw ? { path: text(raw["path"]) } : {}),
            ...(operand !== undefined ? { operand } : {}),
            ...("base" in raw ? { base: changeBase(text(raw["base"])) } : {}),
            ...("projection" in raw ? { projection: view(raw) } : {}),
        };
    }
}

// The view a step names, empty for none, and its text behind a type's name in a trace line.
function view(step: JsonObject): string {
    return step["projection"] === undefined ? "" : text(step["projection"]);
}

function viewText(name: string): string {
    return name === "" ? "" : "(:" + name + ")";
}

function keyValue(raw: Json | undefined): GesValue {
    return typeof raw === "number" ? GesValue.integer(BigInt(integer(raw))) : GesValue.text(text(raw));
}

// A base in its text form: `absent`, `bytes:` with lowercase hex or `hash:` with 16 lowercase hex digits.
function changeBase(value: string): GesChangeBase {
    if (value === "absent") return { kind: "absent" };
    if (value.startsWith("bytes:")) return { kind: "bytes", bytes: fromHex(value.slice(6)) };
    if (value.startsWith("hash:") && value.length === 21 && /^[0-9a-fA-F]+$/.test(value.slice(5))) return { kind: "hash", hash: BigInt("0x" + value.slice(5)) };
    throw new GesApiError("Invalid change base.");
}

function drainClient(connection: GesNetworkConnection, trace: string[]): void {
    for (;;) {
        const next: GesNetworkEvent = connection.nextEvent();
        if (next.store !== undefined) {
            trace.push(...storeLines("client", next.route, next.store));
            continue;
        }
        const shownLine = line("client", next);
        if (shownLine === undefined) return;
        trace.push(shownLine);
    }
}

function drainServer(server: ReplayedServer, trace: string[]): void {
    for (;;) {
        const raw = server.next("nextEvent")["result"] as JsonObject;
        if (Array.isArray(raw["lines"])) {
            trace.push(...raw["lines"].map(text));
            continue;
        }
        const next: EventFields = {
            kind: text(raw["kind"]),
            route: raw["route"] as number,
            payload: fromHex(text(raw["payload"])),
            code: (raw["code"] as string | null) ?? "",
            detail: (raw["detail"] as string | null) ?? "",
            cause: ((raw["cause"] as string | null) ?? "") !== "",
            byPeer: raw["byPeer"] === true,
            transferId: raw["transferId"] as number,
            bytes: raw["bytes"] as number,
            total: raw["total"] as number,
            tickNumber: raw["tickNumber"] as number,
        };
        const shownLine = line("server", next);
        if (shownLine === undefined) return;
        trace.push(shownLine);
    }
}
