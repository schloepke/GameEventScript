// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// A network in TypeScript: its constants, the bound network, a typed send per client route and the typed client end, the
// only end of the TypeScript port. The bound network comes from the network's generation layout, which the module holds as
// a constant object with the roots and the views of the stores, so that binding it parses no text.
internal sealed partial class GesTypeScriptEmitter
{
    // The views that the stores of a layout's networks need beside the roots: the projection or state of every owned type and
    // the state of every attached type whose root a network owns.
    internal static List<string> StoreViews(GesSchemaLayout layout)
    {
        var views = new List<string>();
        void Add(string name)
        {
            if (name.Length > 0 && !views.Contains(name)) views.Add(name);
        }

        foreach (var network in layout.Networks)
        {
            // Stores that the layout lists name their views.
            if (network.Stores.Count > 0)
            {
                foreach (var store in network.Stores) Add(store.View);
                continue;
            }

            var owned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var owner in network.Owners)
            {
                owned.Add(owner.Handle);
                var handle = layout.Handles.Find(candidate => candidate.Name == owner.Handle);
                if (handle is not null) Add(owner.Projection.Length > 0 ? owner.Projection : handle.State);
            }

            foreach (var handle in layout.Handles)
                if (handle.Root.Length > 0 && owned.Contains(handle.Root)) Add(handle.State);
        }

        return views;
    }

    private void Network(GesSchemaPlanner.Code code, GesLayoutNetwork network, List<GesPlanType> types, string layout)
    {
        var name = network.Name;
        var end = GesNetworkEndPlan.Plan(network, client: true);
        var clientName = name + "_Client";
        var eventName = clientName + "Event";
        var routes = new List<GesLayoutRoute>(end.Outgoing);
        GesPlanType Root(GesLayoutRoute route) => types.Find(type => type.Name == route.Type) ?? throw new InvalidOperationException($"The root '{route.Type}' is not planned.");
        bool IsSet(GesLayoutRoute route) => Root(route).Kind == GesSchemaKind.Messages && Root(route).Fields.Count == 0;
        string Constant(GesLayoutRoute route) => $"{name}.{GesSchemaPlanner.Camel(route.Name)}";

        var members = new List<(string, string)> { ("hash", "the network hash constant"), ("bound", "the bound network property"), ("Client", "the client end") };
        foreach (var route in network.Routes)
        {
            var label = $"the route {route.Side} {route.Verb} {route.Written}";
            members.Add((GesSchemaPlanner.Camel(route.Name), $"the index constant of {label}"));
            if (route.RateMicroseconds != 0) members.Add((GesSchemaPlanner.Camel(route.Name) + "EveryMicroseconds", $"the rate constant of {label}"));
        }

        foreach (var route in routes) members.Add(($"client{(route.Verb == "publishes" ? "Publish" : "Send")}{route.Root}", $"the function of the route {route.Spelling}"));
        var rules = Rules(network, types);
        foreach (var (plan, rule) in rules) members.Add((rule.Function, $"the visibility rule function of @{plan.Handle}"));
        foreach (var reserved in StaticReserved) members.Add((reserved, "a member that every TypeScript class has"));
        GesSchemaPlanner.Unique(name, members);

        // The layout constant first, which the network binds, then the client end, which the network names as its Client.
        Declare("__" + name + "_layout", $"the layout of the network :{name}");
        code.Line($"/** @internal The generation layout of the network `:{name}` with its roots and store views, from which it binds. */");
        code.Line($"export const __{name}_layout = {LayoutLiteral(layout)};");
        code.Blank();
        ClientEnd(code, network, end, clientName, eventName, Root, IsSet, Constant);
        code.Blank();
        if (network.Parties.Length > 0)
        {
            PartyInterface(code, network);
            code.Blank();
        }

        Declare(name, $"the network :{name}");
        code.Line($"/** The network `:{name}`: its hash, the index of each route, the rate of each topic that has one, a typed send per client route and its client end. */");
        code.Open($"export class {name} {{");
        code.Line("/** The network hash over the routes and their bound roots, which the handshake compares. */");
        code.Line($"static readonly hash: bigint = {Hex64(network.Hash)};");
        foreach (var route in network.Routes)
        {
            var constant = GesSchemaPlanner.Camel(route.Name);
            code.Line($"/** The index of the route `{route.Spelling}`. */");
            code.Line($"static readonly {constant} = {N(route.Index)};");
            if (route.RateMicroseconds == 0) continue;
            code.Line($"/** The shortest interval between two updates of the topic `{route.Written}` in microseconds. */");
            code.Line($"static readonly {constant}EveryMicroseconds = {route.RateMicroseconds.ToString(CultureInfo.InvariantCulture)};");
        }

        code.Line("/** The typed client end of the network. */");
        code.Line($"static readonly Client = {clientName};");
        code.Line("private static __bound: GesBoundNetwork | undefined;");
        code.Blank();
        code.Line("/** The network bound from its generation layout on first access. */");
        code.Open("static get bound(): GesBoundNetwork {");
        code.Line($"return ({name}.__bound ??= GesBoundNetwork.fromLayout(__{name}_layout, {Quote(name)}));");
        code.Close();
        foreach (var route in routes)
        {
            var publishes = route.Verb == "publishes";
            var verb = publishes ? "publish" : "send";
            var root = Root(route);
            code.Blank();
            code.Line("/**");
            code.Line($" * Encodes a record into a buffer and {(publishes ? "publishes" : "sends")} it on the route `{route.Spelling}`.");
            code.Line(" * @param value - The record.");
            code.Line(" * @param connection - The client's connection.");
            code.Line(" * @param buffer - The buffer the record is encoded into; its `maxByteCount` bytes always suffice.");
            code.Line($" * @returns The status of `GesNetworkConnection.{verb}`.");
            code.Line(" * @throws {@link GesWireError} when a value does not fit its field or the buffer is too small.");
            code.Line(" */");
            code.Open($"static client{GesSchemaPlanner.Pascal(verb)}{route.Root}(value: {root.Name}, connection: GesNetworkConnection, buffer: Uint8Array): GesNetworkSendStatus {{");
            code.Line($"return connection.{verb}({Constant(route)}, buffer.subarray(0, value.write(buffer)));");
            code.Close();
        }

        RuleFunctions(code, rules);
        code.Close();
        code.Blank();
        code.Line($"/** The types of the network `:{name}`. */");
        code.Open($"export namespace {name} {{");
        code.Line("/** The typed client end. */");
        code.Line($"export type Client = {clientName};");
        code.Line("/** An event of the typed client end. */");
        code.Line($"export type ClientEvent = {eventName};");
        if (network.Parties.Length > 0)
        {
            code.Line("/** The party values the visibility rules read. */");
            code.Line($"export type Party = {name}_Party;");
        }

        code.Close();
    }

    // The typed client end: it encodes the records the client sends and publishes into one buffer and hands every record it
    // receives, decoded into a new record, to the handler of a poll as an event.
    private void ClientEnd(GesSchemaPlanner.Code code, GesLayoutNetwork network, GesNetworkEndPlan end, string clientName, string eventName, Func<GesLayoutRoute, GesPlanType> root,
        Func<GesLayoutRoute, bool> isSet, Func<GesLayoutRoute, string> constant)
    {
        var net = network.Name;
        string Method(GesLayoutRoute route) => (route.Verb == "publishes" ? "publish" : "send") + route.Root;
        string Scratch(GesLayoutRoute route) => "__out" + (route.Verb == "publishes" ? "Publish" : "Send") + route.Root;
        var stores = network.Owners.FindAll(owner => owner.Side != "client");
        // The getter of a view's cache; a projection among several views of the type adds its name.
        static string Getter(GesLayoutOwner owner) => GesSchemaPlanner.Camel(owner.Handle) + (owner.View.Length > 0 ? "As" + owner.View : "") + "Store";
        static string Written(GesLayoutOwner owner) => "@" + owner.Handle + (owner.View.Length > 0 ? "(:" + owner.View + ")" : "");
        var names = new List<(string, string)>
        {
            ("end", "the wrapped end"), ("connection", "the connection"), ("close", "the close method"), ("poll", "the poll method"), ("connect", "the connect function"),
            ("constructor", "the constructor"), ("setToken", "the set token method")
        };
        foreach (var route in end.Outgoing) names.Add((Method(route), $"the method of the route {route.Spelling}"));
        if (end.HasTopics) names.Add(("publishTick", "the tick method"));
        foreach (var owner in stores) names.Add((Getter(owner), $"the cache of the store {Written(owner)}"));
        GesSchemaPlanner.Unique(clientName, names);

        Declare(clientName, $"the client end of the network :{net}");
        code.Line("/**");
        code.Line($" * The typed client end of `:{net}`: it encodes the records the client sends and publishes and hands the records it receives,");
        code.Line($" * each decoded into a new record, to the handler of {{@link {clientName}.poll}} as {{@link {eventName}}} values.");
        code.Line(" */");
        code.Open($"export class {clientName} {{");
        code.Line("/** The wrapped end. */");
        code.Line("readonly end: GesNetworkClientEnd;");
        // The buffer the records are encoded into; a client that sends nothing has none, which noUnusedLocals would reject.
        if (end.Outgoing.Count > 0) code.Line("private readonly __buffer: Uint8Array;");
        foreach (var route in end.Outgoing)
            if (isSet(route)) code.Line($"private readonly {Scratch(route)} = new {root(route).Name}();");
        code.Blank();
        code.Line("/**");
        code.Line(" * Wraps an end of the network.");
        code.Line($" * @param end - The end; its bound network must have the hash `{net}.hash`.");
        code.Line(" * @throws {@link GesApiError} when the end's network has another hash.");
        code.Line(" */");
        code.Open("constructor(end: GesNetworkClientEnd) {");
        code.Line($"if (end.network.hash !== {net}.hash) throw new GesApiError(\"The end's network is no :{net}.\");");
        code.Line("this.end = end;");
        var sizes = new List<string>();
        foreach (var route in end.Outgoing)
        {
            var size = root(route).Name + ".maxByteCount";
            if (!sizes.Contains(size)) sizes.Add(size);
        }

        if (sizes.Count > 0) code.Line($"this.__buffer = new Uint8Array({(sizes.Count == 1 ? sizes[0] : $"Math.max({string.Join(", ", sizes)})")});");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line($" * Creates a client end of `:{net}` that connects through a connector on its first poll.");
        code.Line(" * @param connector - The connector, such as a WebSocket connector.");
        code.Line(" * @param options - The options; they must use the connector's transport.");
        code.Line(" * @param token - The token the hello carries.");
        code.Line(" * @param clock - The clock the end reads at every poll.");
        code.Line(" * @throws {@link GesApiError} for options or a token the connection rejects.");
        code.Line(" */");
        code.Open($"static connect(connector: GesNetworkConnector, options?: GesNetworkOptions, token?: Uint8Array, clock?: GesClock): {clientName} {{");
        code.Line($"return new {clientName}(new GesNetworkClientEnd({net}.bound, connector, options, token, clock));");
        code.Close();
        code.Blank();
        code.Line("/** The end's connection. */");
        code.Open("get connection(): GesNetworkConnection {");
        code.Line("return this.end.connection;");
        code.Close();
        foreach (var owner in stores)
        {
            code.Blank();
            code.Line($"/** The cache of the store of `{Written(owner)}` that the server owns; its listeners receive the store's events. */");
            code.Open($"get {Getter(owner)}(): GesNetworkCache {{");
            code.Line($"return this.end.connection.store({Quote(owner.Handle)}{(owner.View.Length > 0 ? ", " + Quote(owner.View) : "")});");
            code.Close();
        }

        foreach (var route in end.Outgoing)
        {
            var publishes = route.Verb == "publishes";
            var verb = publishes ? "publish" : "send";
            var type = root(route).Name;
            var set = isSet(route);
            code.Blank();
            code.Line("/**");
            code.Line($" * Encodes a {(set ? "record or a message" : "record")} and {(publishes ? "publishes" : "sends")} it on the route `{route.Spelling}`.");
            code.Line($" * @returns The status of `GesNetworkClientEnd.{verb}`.");
            code.Line(" * @throws {@link GesWireError} when a value does not fit its field.");
            code.Line(" */");
            code.Open($"{Method(route)}(value: {type}{(set ? $" | {type}_Case" : "")}): GesNetworkSendStatus {{");
            if (set)
            {
                code.Open($"if (!(value instanceof {type})) {{");
                code.Line($"this.{Scratch(route)}.assign(value);");
                code.Line($"value = this.{Scratch(route)};");
                code.Close();
            }

            code.Line($"return this.end.{verb}({constant(route)}, this.__buffer.subarray(0, value.write(this.__buffer)));");
            code.Close();
        }

        if (end.HasTopics)
        {
            code.Blank();
            code.Line("/**");
            code.Line(" * Opens a tick, runs the body with it and closes it, also when the body throws: the tick's publications arrive together.");
            code.Line(" * @param body - The body; it publishes on the tick and includes latest topics.");
            code.Line(" * @returns The status of closing the tick.");
            code.Line(" * @throws {@link GesApiError} when a tick is open already; an error of the body.");
            code.Line(" */");
            code.Open($"publishTick(body: (tick: {clientName}Tick) => void): GesNetworkSendStatus {{");
            code.Line("this.end.beginTick();");
            code.Open("try {");
            code.Line($"body(new {clientName}Tick(this));");
            code.Close("} catch (error) {");
            code.Indent();
            code.Line("this.end.endTick();");
            code.Line("throw error;");
            code.Close();
            code.Line("return this.end.endTick();");
            code.Close();
        }

        code.Blank();
        code.Line("/**");
        code.Line(" * Sets the token of the next hello, which the server receives when the end connects again; set it, for example, for the");
        code.Line(" * `reconnecting` event.");
        code.Line(" * @param token - The token, at most 512 bytes; it is copied.");
        code.Line(" * @throws {@link GesApiError} when the token holds more than 512 bytes.");
        code.Line(" */");
        code.Open("setToken(token: Uint8Array): void {");
        code.Line("this.end.setToken(token);");
        code.Close();
        code.Blank();
        code.Line("/** Closes the connection with a detail sent to the server. */");
        code.Open("close(detail: string): void {");
        code.Line("this.end.close(detail);");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Polls the end and hands every event to the handler. Never blocks.");
        code.Line(" * @throws {@link GesApiError} when the end is released or polled already; an error of the handler.");
        code.Line(" */");
        code.Open($"poll(handler: (event: {eventName}) => void): void {{");
        code.Line("this.end.poll((event) => this.__handle(event, handler));");
        code.Close();
        code.Blank();
        code.Open($"private __handle(event: GesNetworkEndEvent, handler: (event: {eventName}) => void): void {{");
        code.Open("switch (event.kind) {");
        void Case(string kind, string body)
        {
            code.Open($"case {Quote(kind)}:");
            code.Line(body);
            code.Line("break;");
            code.Dedent();
        }

        Case("connected", "handler({ kind: \"connected\", security: event.security });");
        Case("disconnected", "handler({ kind: \"disconnected\", code: event.code, detail: event.detail, byPeer: event.byPeer });");
        Case("reconnecting", "handler({ kind: \"reconnecting\", attempt: event.attempt, delayMicroseconds: event.delayMicroseconds, code: event.code, detail: event.detail, byPeer: event.byPeer });");
        Case("reconnected", "handler({ kind: \"reconnected\", security: event.security, resumed: event.resumed });");
        if (end.Incoming.Count > 0)
        {
            code.Open("case \"message\":");
            code.Open("switch (event.route) {");
            foreach (var (route, eventKind) in end.Incoming)
            {
                var type = root(route).Name;
                code.Open($"case {constant(route)}: {{");
                code.Line($"const value = new {type}();");
                code.Open("try {");
                code.Line("value.read(event.payload);");
                code.Close("} catch (error) {");
                code.Indent();
                code.Line("if (!(error instanceof GesWireError)) throw error;");
                code.Line($"this.end.close({Quote("undecodable " + route.Written)});");
                code.Line("return;");
                code.Close();
                code.Line($"handler({{ kind: {Quote(GesSchemaPlanner.Camel(eventKind))}, value{(isSet(route) ? ": value.asCase" : "")} }});");
                code.Line("break;");
                code.Close();
            }

            code.Close();
            code.Line("break;");
            code.Dedent();
        }

        Case("tick", "handler({ kind: \"tick\", number: event.tickNumber });");
        Case("transferProgress", "handler({ kind: \"transferProgress\", route: event.route, transferId: event.transferId, bytes: event.bytes, total: event.total });");
        Case("transferCancelled", "handler({ kind: \"transferCancelled\", route: event.route, transferId: event.transferId, code: event.code });");
        Case("received", "handler({ kind: \"received\" });");
        code.Close();
        code.Close();
        code.Close();

        if (end.HasTopics)
        {
            var topics = new List<GesLayoutRoute>(end.Topics);
            code.Blank();
            Declare(clientName + "Topic", $"the client topics of the network :{net}");
            code.Line("/** The topics the client publishes, by their route index. */");
            code.Line($"export const {clientName}Topic = {{ {string.Join(", ", topics.ConvertAll(route => $"{GesSchemaPlanner.Camel(route.Root)}: {N(route.Index)}"))} }} as const;");
            code.Line("/** A topic the client publishes. */");
            code.Line($"export type {clientName}Topic = (typeof {clientName}Topic)[keyof typeof {clientName}Topic];");
            code.Blank();
            Declare(clientName + "Tick", $"the client ticks of the network :{net}");
            code.Line($"/** An open tick of {{@link {clientName}.publishTick}}: its publications arrive together. */");
            code.Open($"export class {clientName}Tick {{");
            code.Line($"private readonly __client: {clientName};");
            code.Blank();
            code.Line("/** @internal */");
            code.Open($"constructor(client: {clientName}) {{");
            code.Line("this.__client = client;");
            code.Close();
            foreach (var route in topics)
            {
                var type = root(route).Name;
                code.Blank();
                code.Line("/**");
                code.Line($" * Publishes a {(isSet(route) ? "record or a message" : "record")} on the topic `{route.Written}` as a member of the tick.");
                code.Line(" * @throws {@link GesWireError} when a value does not fit its field.");
                code.Line(" */");
                code.Open($"{Method(route)}(value: {type}{(isSet(route) ? $" | {type}_Case" : "")}): GesNetworkSendStatus {{");
                code.Line($"return this.__client.{Method(route)}(value);");
                code.Close();
            }

            code.Blank();
            code.Line("/**");
            code.Line(" * Makes a latest topic a member of the tick with its last published state.");
            code.Line(" * @throws {@link GesApiError} when the topic has no published state or is no latest topic.");
            code.Line(" */");
            code.Open($"include(topic: {clientName}Topic): void {{");
            code.Line("this.__client.end.include(topic);");
            code.Close();
            code.Close();
        }

        code.Blank();
        Declare(eventName, $"the client events of the network :{net}");
        code.Line($"/** An event of the typed client end {{@link {clientName}}}, told apart by its kind. */");
        code.Line($"export type {eventName} =");
        var cases = new List<string>
        {
            "{ readonly kind: \"connected\"; readonly security: GesNetworkSecurity }",
            "{ readonly kind: \"disconnected\"; readonly code: string; readonly detail: string; readonly byPeer: boolean }",
            "{ readonly kind: \"reconnecting\"; readonly attempt: number; readonly delayMicroseconds: number; readonly code: string; readonly detail: string; readonly byPeer: boolean }",
            "{ readonly kind: \"reconnected\"; readonly security: GesNetworkSecurity; readonly resumed: boolean }"
        };
        foreach (var (route, eventKind) in end.Incoming)
            cases.Add($"{{ readonly kind: {Quote(GesSchemaPlanner.Camel(eventKind))}; readonly value: {root(route).Name}{(isSet(route) ? "_Case" : "")} }}");
        cases.Add("{ readonly kind: \"tick\"; readonly number: number }");
        cases.Add("{ readonly kind: \"transferProgress\"; readonly route: number; readonly transferId: number; readonly bytes: number; readonly total: number }");
        cases.Add("{ readonly kind: \"transferCancelled\"; readonly route: number; readonly transferId: number; readonly code: string }");
        cases.Add("{ readonly kind: \"received\" }");
        for (var index = 0; index < cases.Count; index++) code.Line("    | " + cases[index] + (index + 1 == cases.Count ? ";" : ""));
    }

    // The layout JSON as an object literal: integers beyond 2^53 become bigints, and the text keeps no blank space.
    private static string LayoutLiteral(string json)
    {
        var text = new StringBuilder();
        var index = 0;
        while (index < json.Length)
        {
            var character = json[index];
            if (character == '"')
            {
                var start = index++;
                while (json[index] != '"')
                {
                    if (json[index] == '\\') index++;
                    index++;
                }

                text.Append(json, start, ++index - start);
                continue;
            }

            if (character is '-' or (>= '0' and <= '9'))
            {
                var start = index++;
                while (index < json.Length && (char.IsDigit(json[index]) || json[index] is '.' or 'e' or 'E' or '+' or '-')) index++;
                var number = json.Substring(start, index - start);
                text.Append(number);
                if (number.IndexOfAny(['.', 'e', 'E']) < 0 && BigInteger.Abs(BigInteger.Parse(number, CultureInfo.InvariantCulture)) > MaxSafe) text.Append('n');
                continue;
            }

            if (!char.IsWhiteSpace(character)) text.Append(character);
            index++;
        }

        return text.ToString();
    }
    // The rules of a network that the generation tests, each with what its expression reads.
    private List<(GesRulePlan Plan, GesComputedRule Rule)> Rules(GesLayoutNetwork network, List<GesPlanType> types)
    {
        var parties = GesPartyPlan.Of(network);
        var rules = new List<(GesRulePlan, GesComputedRule)>();
        foreach (var plan in GesRulePlan.Of(_layout, network, types))
            rules.Add((plan, plan.Computed(parties, plan.State.Name, GesSchemaPlanner.Camel, camel: true, typescript: true, network.Name)));
        return rules;
    }

    // The interface of a network's party values: one optional member per value. A client sets no party values; it reads
    // them to predict what an owner shows.
    private void PartyInterface(GesSchemaPlanner.Code code, GesLayoutNetwork network)
    {
        var name = network.Name + "_Party";
        Declare(name, $"the party values of the network :{network.Name}");
        code.Line($"/** The party values of `:{network.Name}`, which the visibility rules of its stores read: each value is absent until set. */");
        code.Open($"export interface {name} {{");
        foreach (var party in GesPartyPlan.Of(network))
        {
            var type = party.Kind switch
            {
                GesSchemaTypeKind.Handle => GesModelPlanner.HandleName(party.Handle),
                GesSchemaTypeKind.Boolean => "boolean",
                GesSchemaTypeKind.Tag => string.Join(" | ", Array.ConvertAll(party.Tags, Quote)),
                _ => party.Big ? "bigint" : "number"
            };
            code.Line($"/** The party value `{party.Name}`, {GesCSharpEmitter.PartyDescription(party)}. */");
            code.Line($"readonly {GesSchemaPlanner.Camel(party.Name)}?: {type};");
        }

        code.Close();
    }

    // The static function per rule that tests it as the owner does.
    private void RuleFunctions(GesSchemaPlanner.Code code, List<(GesRulePlan Plan, GesComputedRule Rule)> rules)
    {
        foreach (var (plan, rule) in rules)
        {
            var helpers = new List<string>();
            var text = _computed!.Rule(rule, helpers);
            code.Blank();
            code.Line("/**");
            code.Line($" * Tests the visibility rule of `@{plan.Handle}`, `{GesComputedEmitter.Spelling(plan.Rule).Replace("*/", "*\\/")}`, as the owner does for");
            code.Line(" * the other side: true where the rule is true, false where it is false or gives nothing.");
            // A network without party values has no party type, and its rules read none. A parameter the rule does not read
            // starts with an underscore, which unused-parameter checks skip.
            var party = rule.Parties.Count > 0;
            var state = rule.Reads(GesComputedOp.Field) ? "state" : "_state";
            var handle = rule.Reads(GesComputedOp.Self) ? "handle" : "_handle";
            var values = rule.Reads(GesComputedOp.Party) ? "party" : "_party";
            code.Line($" * @param {state} - The entry's full state.");
            code.Line($" * @param {handle} - The entry's handle, `self`; its version does not count.");
            if (party) code.Line($" * @param {values} - The party values of the other side.");
            code.Line(" * @returns Whether the other side sees the entry.");
            code.Line(" */");
            code.Open($"static {rule.Function}({state}: {rule.StateType}, {handle}: {GesModelPlanner.HandleName(plan.Handle)}{(party ? $", {values}: {rule.Class}_Party" : "")}): boolean {{");
            code.Line($"return {text};");
            code.Close();
            foreach (var helper in helpers)
            {
                code.Blank();
                foreach (var line in helper.Split('\n')) code.Line(line);
            }
        }
    }
}
