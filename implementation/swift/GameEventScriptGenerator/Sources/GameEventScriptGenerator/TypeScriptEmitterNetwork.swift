// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// A network in TypeScript: its constants, the bound network, a typed send per client route and the typed client end, the
// only end of the TypeScript port. The bound network comes from the network's generation layout, which the module holds as
// a constant object with the roots and the views of the stores, so that binding it parses no text.
extension GesTypeScriptEmitter {
    // The views that the stores of a layout's networks need beside the roots: the projection or state of every owned type and
    // the state of every attached type whose root a network owns.
    static func storeViews(_ layout: GesSchemaLayout) -> [String] {
        var views: [String] = []

        func add(_ name: String) {
            if !name.isEmpty && !views.contains(name) { views.append(name) }
        }

        for network in layout.networks {
            // Stores that the layout lists name their views.
            if !network.stores.isEmpty {
                for store in network.stores { add(store.view) }
                continue
            }

            var owned: Set<String> = []
            for owner in network.owners {
                owned.insert(owner.handle)
                if let handle = layout.handles.first(where: { $0.name == owner.handle }) { add(!owner.projection.isEmpty ? owner.projection : handle.state) }
            }

            for handle in layout.handles where !handle.root.isEmpty && owned.contains(handle.root) { add(handle.state) }
        }

        return views
    }

    func network(_ code: inout Code, _ network: GesLayoutNetwork, _ types: [GesPlanType], _ layout: String) throws(GesGeneratorError) {
        let name = network.name
        let end = try GesNetworkEndPlan.plan(network, client: true)
        let clientName = name + "_Client"
        let eventName = clientName + "Event"
        let routes = end.outgoing
        let root: (GesLayoutRoute) -> GesPlanType = { route in
            guard let type = types.first(where: { $0.name == route.type }) else { fatalError("The root '\(route.type)' is not planned.") }
            return type
        }
        let isSet: (GesLayoutRoute) -> Bool = { route in root(route).kind == .messages && root(route).fields.isEmpty }
        let constant: (GesLayoutRoute) -> String = { route in "\(name).\(GesSchemaPlanner.camel(route.name))" }

        var members: [(name: String, origin: String)] = [("hash", "the network hash constant"), ("bound", "the bound network property"), ("Client", "the client end")]
        for route in network.routes {
            let label = "the route \(route.side) \(route.verb) \(route.written)"
            members.append((GesSchemaPlanner.camel(route.name), "the index constant of \(label)"))
            if route.rateMicroseconds != 0 { members.append((GesSchemaPlanner.camel(route.name) + "EveryMicroseconds", "the rate constant of \(label)")) }
        }

        for route in routes { members.append(("client\(route.verb == "publishes" ? "Publish" : "Send")\(route.root)", "the function of the route \(route.spelling)")) }
        let rules = self.rules(network, types)
        for (plan, rule) in rules { members.append((rule.function, "the visibility rule function of @\(plan.handle)")) }
        for reserved in Self.staticReserved { members.append((reserved, "a member that every TypeScript class has")) }
        try GesSchemaPlanner.unique(name, members)

        // The layout constant first, which the network binds, then the client end, which the network names as its Client.
        try declare("__" + name + "_layout", "the layout of the network :\(name)")
        code.line("/** @internal The generation layout of the network `:\(name)` with its roots and store views, from which it binds. */")
        code.line("export const __\(name)_layout = \(Self.layoutLiteral(layout));")
        code.blank()
        try clientEnd(&code, network, end, clientName, eventName, root, isSet, constant)
        code.blank()
        if !network.parties.isEmpty {
            try partyInterface(&code, network)
            code.blank()
        }
        try declare(name, "the network :\(name)")
        code.line("/** The network `:\(name)`: its hash, the index of each route, the rate of each topic that has one, a typed send per client route and its client end. */")
        code.open("export class \(name) {")
        code.line("/** The network hash over the routes and their bound roots, which the handshake compares. */")
        code.line("static readonly hash: bigint = \(Self.hex64(network.hash));")
        for route in network.routes {
            let constant = GesSchemaPlanner.camel(route.name)
            code.line("/** The index of the route `\(route.spelling)`. */")
            code.line("static readonly \(constant) = \(Self.n(route.index));")
            if route.rateMicroseconds == 0 { continue }
            code.line("/** The shortest interval between two updates of the topic `\(route.written)` in microseconds. */")
            code.line("static readonly \(constant)EveryMicroseconds = \(String(route.rateMicroseconds));")
        }

        code.line("/** The typed client end of the network. */")
        code.line("static readonly Client = \(clientName);")
        code.line("private static __bound: GesBoundNetwork | undefined;")
        code.blank()
        code.line("/** The network bound from its generation layout on first access. */")
        code.open("static get bound(): GesBoundNetwork {")
        code.line("return (\(name).__bound ??= GesBoundNetwork.fromLayout(__\(name)_layout, \(Self.quote(name))));")
        code.close()
        for route in routes {
            let publishes = route.verb == "publishes"
            let verb = publishes ? "publish" : "send"
            let rootType = root(route)
            code.blank()
            code.line("/**")
            code.line(" * Encodes a record into a buffer and \(publishes ? "publishes" : "sends") it on the route `\(route.spelling)`.")
            code.line(" * @param value - The record.")
            code.line(" * @param connection - The client's connection.")
            code.line(" * @param buffer - The buffer the record is encoded into; its `maxByteCount` bytes always suffice.")
            code.line(" * @returns The status of `GesNetworkConnection.\(verb)`.")
            code.line(" * @throws {@link GesWireError} when a value does not fit its field or the buffer is too small.")
            code.line(" */")
            code.open("static client\(GesSchemaPlanner.pascal(verb))\(route.root)(value: \(rootType.name), connection: GesNetworkConnection, buffer: Uint8Array): GesNetworkSendStatus {")
            code.line("return connection.\(verb)(\(constant(route)), buffer.subarray(0, value.write(buffer)));")
            code.close()
        }

        ruleFunctions(&code, rules)
        code.close()
        code.blank()
        code.line("/** The types of the network `:\(name)`. */")
        code.open("export namespace \(name) {")
        code.line("/** The typed client end. */")
        code.line("export type Client = \(clientName);")
        code.line("/** An event of the typed client end. */")
        code.line("export type ClientEvent = \(eventName);")
        if !network.parties.isEmpty {
            code.line("/** The party values the visibility rules read. */")
            code.line("export type Party = \(name)_Party;")
        }
        code.close()
    }

    // The typed client end: it encodes the records the client sends and publishes into one buffer and hands every record it
    // receives, decoded into a new record, to the handler of a poll as an event.
    func clientEnd(
        _ code: inout Code,
        _ network: GesLayoutNetwork,
        _ end: GesNetworkEndPlan,
        _ clientName: String,
        _ eventName: String,
        _ root: (GesLayoutRoute) -> GesPlanType,
        _ isSet: (GesLayoutRoute) -> Bool,
        _ constant: (GesLayoutRoute) -> String
    ) throws(GesGeneratorError) {
        let net = network.name

        func method(_ route: GesLayoutRoute) -> String { (route.verb == "publishes" ? "publish" : "send") + route.root }

        func scratch(_ route: GesLayoutRoute) -> String { "__out" + (route.verb == "publishes" ? "Publish" : "Send") + route.root }

        let stores = network.lines.filter { $0.side != "client" }

        // The getter of a view's cache; a projection among several views of the type adds its name.
        func getter(_ owner: GesLayoutOwner) -> String { GesSchemaPlanner.camel(owner.handle) + (owner.view.isEmpty ? "" : "As" + owner.view) + "Store" }

        func written(_ owner: GesLayoutOwner) -> String { "@" + owner.handle + (owner.view.isEmpty ? "" : "(:" + owner.view + ")") }

        var names: [(name: String, origin: String)] = [
            ("end", "the wrapped end"), ("connection", "the connection"), ("close", "the close method"), ("poll", "the poll method"), ("connect", "the connect function"),
            ("constructor", "the constructor"), ("setToken", "the set token method"),
        ]
        for route in end.outgoing { names.append((method(route), "the method of the route \(route.spelling)")) }
        if end.hasTopics { names.append(("publishTick", "the tick method")) }
        for owner in stores { names.append((getter(owner), "the cache of the store \(written(owner))")) }
        try GesSchemaPlanner.unique(clientName, names)

        try declare(clientName, "the client end of the network :\(net)")
        code.line("/**")
        code.line(" * The typed client end of `:\(net)`: it encodes the records the client sends and publishes and hands the records it receives,")
        code.line(" * each decoded into a new record, to the handler of {@link \(clientName).poll} as {@link \(eventName)} values.")
        code.line(" */")
        code.open("export class \(clientName) {")
        code.line("/** The wrapped end. */")
        code.line("readonly end: GesNetworkClientEnd;")
        // The buffer the records are encoded into; a client that sends nothing has none, which noUnusedLocals would reject.
        if !end.outgoing.isEmpty { code.line("private readonly __buffer: Uint8Array;") }
        for route in end.outgoing where isSet(route) { code.line("private readonly \(scratch(route)) = new \(root(route).name)();") }
        code.blank()
        code.line("/**")
        code.line(" * Wraps an end of the network.")
        code.line(" * @param end - The end; its bound network must have the hash `\(net).hash`.")
        code.line(" * @throws {@link GesApiError} when the end's network has another hash.")
        code.line(" */")
        code.open("constructor(end: GesNetworkClientEnd) {")
        code.line("if (end.network.hash !== \(net).hash) throw new GesApiError(\"The end's network is no :\(net).\");")
        code.line("this.end = end;")
        var sizes: [String] = []
        for route in end.outgoing {
            let size = root(route).name + ".maxByteCount"
            if !sizes.contains(size) { sizes.append(size) }
        }

        if !sizes.isEmpty { code.line("this.__buffer = new Uint8Array(\(sizes.count == 1 ? sizes[0] : "Math.max(\(sizes.joined(separator: ", ")))"));") }
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Creates a client end of `:\(net)` that connects through a connector on its first poll.")
        code.line(" * @param connector - The connector, such as a WebSocket connector.")
        code.line(" * @param options - The options; they must use the connector's transport.")
        code.line(" * @param token - The token the hello carries.")
        code.line(" * @param clock - The clock the end reads at every poll.")
        code.line(" * @throws {@link GesApiError} for options or a token the connection rejects.")
        code.line(" */")
        code.open("static connect(connector: GesNetworkConnector, options?: GesNetworkOptions, token?: Uint8Array, clock?: GesClock): \(clientName) {")
        code.line("return new \(clientName)(new GesNetworkClientEnd(\(net).bound, connector, options, token, clock));")
        code.close()
        code.blank()
        code.line("/** The end's connection. */")
        code.open("get connection(): GesNetworkConnection {")
        code.line("return this.end.connection;")
        code.close()
        for owner in stores {
            code.blank()
            code.line("/** The cache of the store of `\(written(owner))` that the server owns; its listeners receive the store's events. */")
            code.open("get \(getter(owner))(): GesNetworkCache {")
            code.line("return this.end.connection.store(\(Self.quote(owner.handle))\(owner.view.isEmpty ? "" : ", " + Self.quote(owner.view)));")
            code.close()
        }

        for route in end.outgoing {
            let publishes = route.verb == "publishes"
            let verb = publishes ? "publish" : "send"
            let type = root(route).name
            let set = isSet(route)
            code.blank()
            code.line("/**")
            code.line(" * Encodes a \(set ? "record or a message" : "record") and \(publishes ? "publishes" : "sends") it on the route `\(route.spelling)`.")
            code.line(" * @returns The status of `GesNetworkClientEnd.\(verb)`.")
            code.line(" * @throws {@link GesWireError} when a value does not fit its field.")
            code.line(" */")
            code.open("\(method(route))(value: \(type)\(set ? " | \(type)_Case" : "")): GesNetworkSendStatus {")
            if set {
                code.open("if (!(value instanceof \(type))) {")
                code.line("this.\(scratch(route)).assign(value);")
                code.line("value = this.\(scratch(route));")
                code.close()
            }

            code.line("return this.end.\(verb)(\(constant(route)), this.__buffer.subarray(0, value.write(this.__buffer)));")
            code.close()
        }

        if end.hasTopics {
            code.blank()
            code.line("/**")
            code.line(" * Opens a tick, runs the body with it and closes it, also when the body throws: the tick's publications arrive together.")
            code.line(" * @param body - The body; it publishes on the tick and includes latest topics.")
            code.line(" * @returns The status of closing the tick.")
            code.line(" * @throws {@link GesApiError} when a tick is open already; an error of the body.")
            code.line(" */")
            code.open("publishTick(body: (tick: \(clientName)Tick) => void): GesNetworkSendStatus {")
            code.line("this.end.beginTick();")
            code.open("try {")
            code.line("body(new \(clientName)Tick(this));")
            code.close("} catch (error) {")
            code.indent()
            code.line("this.end.endTick();")
            code.line("throw error;")
            code.close()
            code.line("return this.end.endTick();")
            code.close()
        }

        code.blank()
        code.line("/**")
        code.line(" * Sets the token of the next hello, which the server receives when the end connects again; set it, for example, for the")
        code.line(" * `reconnecting` event.")
        code.line(" * @param token - The token, at most 512 bytes; it is copied.")
        code.line(" * @throws {@link GesApiError} when the token holds more than 512 bytes.")
        code.line(" */")
        code.open("setToken(token: Uint8Array): void {")
        code.line("this.end.setToken(token);")
        code.close()
        code.blank()
        code.line("/** Closes the connection with a detail sent to the server. */")
        code.open("close(detail: string): void {")
        code.line("this.end.close(detail);")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Polls the end and hands every event to the handler. Never blocks.")
        code.line(" * @throws {@link GesApiError} when the end is released or polled already; an error of the handler.")
        code.line(" */")
        code.open("poll(handler: (event: \(eventName)) => void): void {")
        code.line("this.end.poll((event) => this.__handle(event, handler));")
        code.close()
        code.blank()
        code.open("private __handle(event: GesNetworkEndEvent, handler: (event: \(eventName)) => void): void {")
        code.open("switch (event.kind) {")

        func handle(_ code: inout Code, _ kind: String, _ body: String) {
            code.open("case \(Self.quote(kind)):")
            code.line(body)
            code.line("break;")
            code.dedent()
        }

        handle(&code, "connected", "handler({ kind: \"connected\", security: event.security });")
        handle(&code, "disconnected", "handler({ kind: \"disconnected\", code: event.code, detail: event.detail, byPeer: event.byPeer });")
        handle(&code, "reconnecting", "handler({ kind: \"reconnecting\", attempt: event.attempt, delayMicroseconds: event.delayMicroseconds, code: event.code, detail: event.detail, byPeer: event.byPeer });")
        handle(&code, "reconnected", "handler({ kind: \"reconnected\", security: event.security, resumed: event.resumed });")
        if !end.incoming.isEmpty {
            code.open("case \"message\":")
            code.open("switch (event.route) {")
            for (route, eventKind) in end.incoming {
                let type = root(route).name
                code.open("case \(constant(route)): {")
                code.line("const value = new \(type)();")
                code.open("try {")
                code.line("value.read(event.payload);")
                code.close("} catch (error) {")
                code.indent()
                code.line("if (!(error instanceof GesWireError)) throw error;")
                code.line("this.end.close(\(Self.quote("undecodable " + route.written)));")
                code.line("return;")
                code.close()
                code.line("handler({ kind: \(Self.quote(GesSchemaPlanner.camel(eventKind))), value\(isSet(route) ? ": value.asCase" : "") });")
                code.line("break;")
                code.close()
            }

            code.close()
            code.line("break;")
            code.dedent()
        }

        handle(&code, "tick", "handler({ kind: \"tick\", number: event.tickNumber });")
        handle(&code, "transferProgress", "handler({ kind: \"transferProgress\", route: event.route, transferId: event.transferId, bytes: event.bytes, total: event.total });")
        handle(&code, "transferCancelled", "handler({ kind: \"transferCancelled\", route: event.route, transferId: event.transferId, code: event.code });")
        handle(&code, "received", "handler({ kind: \"received\" });")
        code.close()
        code.close()
        code.close()

        if end.hasTopics {
            let topics = end.topics
            code.blank()
            try declare(clientName + "Topic", "the client topics of the network :\(net)")
            code.line("/** The topics the client publishes, by their route index. */")
            code.line("export const \(clientName)Topic = { \(topics.map { "\(GesSchemaPlanner.camel($0.root)): \(Self.n($0.index))" }.joined(separator: ", ")) } as const;")
            code.line("/** A topic the client publishes. */")
            code.line("export type \(clientName)Topic = (typeof \(clientName)Topic)[keyof typeof \(clientName)Topic];")
            code.blank()
            try declare(clientName + "Tick", "the client ticks of the network :\(net)")
            code.line("/** An open tick of {@link \(clientName).publishTick}: its publications arrive together. */")
            code.open("export class \(clientName)Tick {")
            code.line("private readonly __client: \(clientName);")
            code.blank()
            code.line("/** @internal */")
            code.open("constructor(client: \(clientName)) {")
            code.line("this.__client = client;")
            code.close()
            for route in topics {
                let type = root(route).name
                code.blank()
                code.line("/**")
                code.line(" * Publishes a \(isSet(route) ? "record or a message" : "record") on the topic `\(route.written)` as a member of the tick.")
                code.line(" * @throws {@link GesWireError} when a value does not fit its field.")
                code.line(" */")
                code.open("\(method(route))(value: \(type)\(isSet(route) ? " | \(type)_Case" : "")): GesNetworkSendStatus {")
                code.line("return this.__client.\(method(route))(value);")
                code.close()
            }

            code.blank()
            code.line("/**")
            code.line(" * Makes a latest topic a member of the tick with its last published state.")
            code.line(" * @throws {@link GesApiError} when the topic has no published state or is no latest topic.")
            code.line(" */")
            code.open("include(topic: \(clientName)Topic): void {")
            code.line("this.__client.end.include(topic);")
            code.close()
            code.close()
        }

        code.blank()
        try declare(eventName, "the client events of the network :\(net)")
        code.line("/** An event of the typed client end {@link \(clientName)}, told apart by its kind. */")
        code.line("export type \(eventName) =")
        var cases = [
            "{ readonly kind: \"connected\"; readonly security: GesNetworkSecurity }",
            "{ readonly kind: \"disconnected\"; readonly code: string; readonly detail: string; readonly byPeer: boolean }",
            "{ readonly kind: \"reconnecting\"; readonly attempt: number; readonly delayMicroseconds: number; readonly code: string; readonly detail: string; readonly byPeer: boolean }",
            "{ readonly kind: \"reconnected\"; readonly security: GesNetworkSecurity; readonly resumed: boolean }",
        ]
        for (route, eventKind) in end.incoming {
            cases.append("{ readonly kind: \(Self.quote(GesSchemaPlanner.camel(eventKind))); readonly value: \(root(route).name)\(isSet(route) ? "_Case" : "") }")
        }
        cases.append("{ readonly kind: \"tick\"; readonly number: number }")
        cases.append("{ readonly kind: \"transferProgress\"; readonly route: number; readonly transferId: number; readonly bytes: number; readonly total: number }")
        cases.append("{ readonly kind: \"transferCancelled\"; readonly route: number; readonly transferId: number; readonly code: string }")
        cases.append("{ readonly kind: \"received\" }")
        for (index, item) in cases.enumerated() { code.line("    | " + item + (index + 1 == cases.count ? ";" : "")) }
    }

    // The layout JSON as an object literal: integers beyond 2^53 become bigints, and the text keeps no blank space.
    static func layoutLiteral(_ json: String) -> String {
        let source = Array(json.unicodeScalars)
        var text = String.UnicodeScalarView()
        var index = 0

        func digit(_ scalar: Unicode.Scalar) -> Bool { scalar.value >= 48 && scalar.value <= 57 }

        while index < source.count {
            let character = source[index]
            if character == "\"" {
                let start = index
                index += 1
                while source[index] != "\"" {
                    if source[index] == "\\" { index += 1 }
                    index += 1
                }

                index += 1
                text.append(contentsOf: source[start..<index])
                continue
            }

            if character == "-" || digit(character) {
                let start = index
                index += 1
                while index < source.count && (digit(source[index]) || source[index] == "." || source[index] == "e" || source[index] == "E" || source[index] == "+" || source[index] == "-") {
                    index += 1
                }
                let number = source[start..<index]
                text.append(contentsOf: number)
                if !number.contains(where: { $0 == "." || $0 == "e" || $0 == "E" }) && isBeyondSafe(String(String.UnicodeScalarView(number))) { text.append("n") }
                continue
            }

            if !character.properties.isWhitespace { text.append(character) }
            index += 1
        }

        return String(text)
    }
}

extension GesTypeScriptEmitter {
    /// The rules of a network that the generation tests, each with what its expression reads.
    func rules(_ network: GesLayoutNetwork, _ types: [GesPlanType]) -> [(plan: GesRulePlan, rule: GesComputedRule)] {
        let parties = GesPartyPlan.of(network)
        return GesRulePlan.of(layout, network, types).map { plan in
            (plan, plan.computed(parties, plan.state.name, GesSchemaPlanner.camel, camel: true, typescript: true, network.name))
        }
    }

    /// The interface of a network's party values: one optional member per value. A client sets no party values; it reads
    /// them to predict what an owner shows.
    func partyInterface(_ code: inout Code, _ network: GesLayoutNetwork) throws(GesGeneratorError) {
        let name = network.name + "_Party"
        try declare(name, "the party values of the network :\(network.name)")
        code.line("/** The party values of `:\(network.name)`, which the visibility rules of its stores read: each value is absent until set. */")
        code.open("export interface \(name) {")
        for party in GesPartyPlan.of(network) {
            let type: String
            switch party.kind {
            case .handle: type = GesModelPlanner.handleName(party.handle)
            case .boolean: type = "boolean"
            case .tag: type = party.tags.map(Self.quote).joined(separator: " | ")
            default: type = party.big ? "bigint" : "number"
            }
            code.line("/** The party value `\(party.name)`, \(GesCSharpEmitter.partyDescription(party)). */")
            code.line("readonly \(GesSchemaPlanner.camel(party.name))?: \(type);")
        }
        code.close()
    }

    /// The static function per rule that tests it as the owner does.
    func ruleFunctions(_ code: inout Code, _ rules: [(plan: GesRulePlan, rule: GesComputedRule)]) {
        for (plan, rule) in rules {
            var helpers: [String] = []
            let text = computed!.rule(rule, &helpers)
            code.blank()
            code.line("/**")
            code.line(" * Tests the visibility rule of `@\(plan.handle)`, `\(GesComputedEmitter.replace(plan.rule.spelling, "*/", "*\\/"))`, as the owner does for")
            code.line(" * the other side: true where the rule is true, false where it is false or gives nothing.")
            // A network without party values has no party type, and its rules read none. A parameter the rule does not read
            // starts with an underscore, which unused-parameter checks skip.
            let party = !rule.parties.isEmpty
            let state = rule.reads(.field) ? "state" : "_state"
            let handle = rule.reads(.`self`) ? "handle" : "_handle"
            let values = rule.reads(.party) ? "party" : "_party"
            code.line(" * @param \(state) - The entry's full state.")
            code.line(" * @param \(handle) - The entry's handle, `self`; its version does not count.")
            if party { code.line(" * @param \(values) - The party values of the other side.") }
            code.line(" * @returns Whether the other side sees the entry.")
            code.line(" */")
            code.open("static \(rule.function)(\(state): \(rule.stateType), \(handle): \(GesModelPlanner.handleName(plan.handle))\(party ? ", \(values): \(rule.holder)_Party" : "")): boolean {")
            code.line("return \(text);")
            code.close()
            for helper in helpers {
                code.blank()
                for line in helper.split(separator: "\n", omittingEmptySubsequences: false) { code.line(String(line)) }
            }
        }
    }
}
