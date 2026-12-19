// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The client of a network that lists several views of a handle type, as `ges schema generate --root Office --language
// typescript` generates it for SchemaGeneration/networkviews.gess: which cache each lookup gives, the view a handle reads and
// the subscriptions. The wire traces belong to the conformance suite network.views. test-typescript.sh type-checks this file
// with its own tsconfig, which maps the package names to the sources, bundles it with esbuild and runs it.

import assert from "node:assert/strict";
import test from "node:test";
import { GesApiError, GesHandle, GesSchemaLayout, GesSchemaValues, GesValue, GesVirtualClock } from "@gameeventscript/runtime";
import { GesNetworkMemoryTransport, GesNetworkMessageConnector, GesNetworkOptions, GesSubscriptionTarget, type GesNetworkEvent } from "@gameeventscript/network";
import { AccountHandle, AccountPersonalHandle, AccountSeatHandle, Board, Office, WorkflowHandle, __Office_layout } from "../../../../Generated/NetworkViewsWire.js";

// The typed client over one side of a memory pair whose other side welcomes it.
function connected() {
    const [client, server] = GesNetworkMemoryTransport.pair();
    const office = Office.Client.connect(new GesNetworkMessageConnector(() => client), GesNetworkOptions.message(), new Uint8Array(0), new GesVirtualClock());
    office.poll(() => {});
    server.receive();
    server.send(Uint8Array.from([3, 1, 0x80, 0x80, 0x01, 0x80, 0x80, 0x04, 0x80, 0x80, 0x40, 1]));
    const kinds: string[] = [];
    office.poll((event) => kinds.push(event.kind));
    assert.deepEqual(kinds, ["connected"]);
    return office;
}

function workflow(projection: string): GesHandle {
    return GesHandle.create("Workflow", GesValue.integer(7n)).withProjection(projection);
}

test("each view has a cache of its own", () => {
    const office = connected();
    const connection = office.connection;
    assert.deepEqual(connection.network.stores.map((store) => store.type.name + " " + store.view.name), ["Account AccountPublic", "Workflow Workflow", "Workflow ArchivedWorkflow", "Workflow WorkflowPublic", "AccountPersonal Personal"]);
    // Without a name the full state, else the only view; with one exactly that view.
    assert.equal(office.workflowStore.store.view.name, "Workflow");
    assert.equal(connection.store("Workflow", "Workflow"), office.workflowStore);
    assert.equal(connection.store("Workflow", "ArchivedWorkflow"), office.workflowAsArchivedWorkflowStore);
    assert.equal(connection.store("Workflow", "WorkflowPublic"), office.workflowAsWorkflowPublicStore);
    assert.notEqual(office.workflowAsWorkflowPublicStore, office.workflowStore);
    assert.equal(connection.store("Account", "AccountPublic"), office.accountStore);
    assert.throws(() => connection.store("Workflow", "WorkflowLabel"), (error) => error instanceof GesApiError && error.message.includes("@Workflow(:WorkflowLabel)"));
    assert.throws(() => connection.store("Account", "Account"), GesApiError);
    assert.throws(() => connection.resolve([workflow("")], "WorkflowLabel"), GesApiError);
    // A store of a projection among several views hides the version of its type, and so does an
    // attached line of a ruled block; the only view of a type keeps it.
    assert.deepEqual(connection.network.stores.map((store) => store.hidesVersion), [false, false, true, true, true]);
});

test("a handle reads the nearest view of its projection", () => {
    const office = connected();
    const connection = office.connection;
    assert.equal(connection.readStore(workflow("")), office.workflowStore);
    assert.equal(connection.readStore(workflow("ArchivedWorkflow")), office.workflowAsArchivedWorkflowStore);
    assert.equal(connection.readStore(workflow("WorkflowPublic")), office.workflowAsWorkflowPublicStore);
    // Not listed: it selects from :WorkflowPublic without a filter.
    assert.equal(connection.readStore(workflow("WorkflowLabel")), office.workflowAsWorkflowPublicStore);
    assert.equal(connection.readStore(workflow("Unknown")), undefined);
    // A type with one view reads that one, an attached type its own line; one the block leaves out has no store.
    assert.equal(connection.readStore(GesHandle.create("Account", GesValue.text("ada"))), office.accountStore);
    assert.equal(connection.readStore(new AccountPersonalHandle("ada").toGesHandle()), office.accountPersonalStore);
    assert.equal(connection.readStore(new AccountSeatHandle(new AccountHandle("ada"), 2n).toGesHandle()), undefined);
});

test("a decoded handle carries the projection of its field", () => {
    const layout = new GesSchemaLayout(__Office_layout);
    const board = new Board();
    board.first = new WorkflowHandle(1n, 3n);
    board.rest = [new WorkflowHandle(2n)];
    board.label = new WorkflowHandle(4n);
    const value = GesSchemaValues.decode(layout.schema("Board"), board.encoded());
    assert.equal(value.get("first").handleValue!.projection, "");
    assert.equal(value.get("rest").listValue![0]!.handleValue!.projection, "WorkflowPublic");
    assert.equal(value.get("label").handleValue!.projection, "WorkflowLabel");
    // The projection is no part of the identity.
    assert.ok(value.get("label").handleValue!.equals(new WorkflowHandle(4n).toGesHandle()));
    assert.equal(new AccountHandle("ada").toString(), "@Account:ada");
});

test("a subscription belongs to the view it names", () => {
    const office = connected();
    const connection = office.connection;
    const pub = office.workflowAsWorkflowPublicStore;
    // The static subscription names the view, since the type alone gives the full state.
    assert.equal(pub.subscription(GesSubscriptionTarget.store("Workflow", "WorkflowPublic")), "waiting");
    assert.equal(pub.subscription(GesSubscriptionTarget.store("Workflow")), "waiting");
    assert.equal(office.workflowStore.subscription(GesSubscriptionTarget.store("Workflow")), "none");
    assert.equal(office.accountStore.subscription(GesSubscriptionTarget.store("Account")), "waiting");
    const entry = GesSubscriptionTarget.entry(workflow(""));
    assert.ok(!entry.equals(GesSubscriptionTarget.entry(workflow(""), "ArchivedWorkflow")));
    // On a cache a target without a name means its view; one that names another view is refused.
    const archived = office.workflowAsArchivedWorkflowStore;
    assert.equal(archived.subscribe(entry), true);
    assert.equal(archived.subscription(GesSubscriptionTarget.entry(workflow(""), "ArchivedWorkflow")), "waiting");
    assert.equal(office.workflowStore.subscription(entry), "none");
    assert.equal(archived.subscribe(GesSubscriptionTarget.store("Workflow", "WorkflowPublic")), false);
    connection.unsubscribeStore(GesSubscriptionTarget.entry(workflow(""), "ArchivedWorkflow"));
    assert.equal(archived.subscription(entry), "none");
});

test("a change request belongs to the view of its cache", () => {
    const office = connected();
    const archived = office.workflowAsArchivedWorkflowStore;
    const operation = { verb: "set", typeName: "Workflow", entry: workflow(""), field: "title", operand: GesValue.text("x") } as const;
    archived.requestChange(1n, [operation, { ...operation, projection: "WorkflowPublic" }]);
    office.workflowStore.requestChange(2n, [{ ...operation, projection: "Workflow" }]);
    const refused = (send: () => void) => assert.throws(send, (error) => error instanceof GesApiError && error.reason === "invalidArgument");
    refused(() => archived.requestChange(3n, [{ ...operation, projection: "Workflow" }]));
    refused(() => archived.requestChange(3n, [operation, { ...operation, projection: "WorkflowLabel" }]));
    refused(() => office.workflowStore.requestChange(3n, [{ ...operation, typeName: "Account", entry: GesHandle.create("Account", GesValue.text("ada")) }]));
});

test("a view the network does not list is refused without a frame", () => {
    const { connection } = connected();
    const packet = new Uint8Array(16384);
    while (connection.transmit(packet) > 0);
    const target = GesSubscriptionTarget.store("Workflow", "WorkflowLabel");
    assert.equal(connection.subscribeStore(target), false);
    assert.equal(connection.transmit(packet), 0);
    const event: GesNetworkEvent = connection.nextEvent();
    assert.equal(event.kind, "subscriptionRefused");
    assert.equal(event.route, -1);
    assert.ok(event.store?.kind === "subscriptionRefused" && event.store.refusal === "notShared" && event.store.target.equals(target));
    // So is an attached type the block has no line for; an unknown type gives no event.
    assert.equal(connection.subscribeStore(GesSubscriptionTarget.store("AccountSeat")), false);
    assert.equal(connection.transmit(packet), 0);
    const seat = connection.nextEvent();
    assert.ok(seat.route === -1 && seat.store?.kind === "subscriptionRefused" && seat.store.refusal === "notShared");
    assert.equal(connection.subscribeStore(GesSubscriptionTarget.store("Unknown")), false);
    assert.equal(connection.nextEvent().kind, "none");
});
