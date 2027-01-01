// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptCompiler
import GameEventScriptNetwork
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable @_spi(Compiler) import GameEventScriptRuntime

#if canImport(Darwin)
    import Darwin
    import ObjectiveC
#endif

/// A host keeps working with the handle types of a schema set that its caller dropped, as in C#, where the declarations hold
/// their public schemas strongly; and the set, its schemas and types are freed with the host, without a cycle between them.
final class SchemaSetLifetimeTests: XCTestCase {
    private final class Gone {
        weak var set: GesSchemaSet?
        weak var schema: GesSchema?
        weak var type: GesHandleType?
        weak var host: GameEventScriptHost?
    }

    func testAHostAcceptsModelAnswersAfterItsSchemaSetIsDroppedAndFreesTheSetWithIt() throws {
        let gone = Gone()
        try {
            let resolver = try GeneratedHandleStateBenchmarkTests.ContactResolver()
            let host = try Self.host(resolver, gone)
            // Bot has no projections, and its state, which holds a Map, binds to no base schema, so nothing but the set held
            // the public schema of its state.
            XCTAssertNil(gone.set)
            XCTAssertNil(gone.schema)
            XCTAssertNotNil(gone.type)
            let out = GeneratedHandleStateBenchmarkTests.Out()
            _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: out)
            for _ in 0..<2 {
                resolver.advance()
                XCTAssertTrue(try host.receive(try GeneratedHandleStateBenchmarkTests.contactMessage()))
                XCTAssertEqual(try host.runToCompletion().state, .completed)
            }
            XCTAssertEqual(out.messages.count, 2)
            let value = out.messages.last?.arguments[0]
            XCTAssertEqual(value?["range"], .float(resolver.readings.latestReading!.range!, unit: .meter))
            XCTAssertEqual(value?["parts"], .integer(2))
        }()
        XCTAssertNil(gone.host)
        XCTAssertNil(gone.type)
    }

    #if canImport(Darwin)
        // What a set resolves is internal, so the test measures the memory in use: a kept set takes 15 KB and more.
        func testAFailedLoadAndADroppedSetKeepNoMemory() throws {
            let start = "schema :State as { n: :Number integer between 0 and 9, other: @Page optional }\nhandle @Page of :State with id :Text max 8 versioned by revision\n"
            let sources: [(text: String, code: String?)] = [
                (start + "schema :Broken as { a: :Missing }\n", "schema.unknownName"),
                (start + "schema :Broken as { a: :Text max 8, a: :Text max 8 }\n", "schema.duplicateName"),
                (start + "schema :Broken as { a: :Text max 8 name in slots }\n", "schema.unknownName"),
                (start + "schema :Broken as { own: :Number, all: :List(:Broken) max 3 depth 3, total: :Number computed by own + all[:sum b => b.total] }\n", "schema.cycle"),
                (
                    "schema :State as { n: :Number integer between 0 and 9, at: :State_Place default [x: 1] }\nschema :State_Place as { x: :Number integer between 0 and 9 }\n"
                        + "handle @Page of :State with id :Text max 8 versioned by revision\nhandle @Note of :State attached to @Page\n", nil
                ),
            ]
            for (text, code) in sources {
                func load() {
                    // Casting an error leaves autoreleased objects.
                    autoreleasepool {
                        do {
                            _ = try GesSchemaSet(sources: [GesSchemaSource(name: "state.gess", text: text)])
                            XCTAssertNil(code)
                        } catch {
                            XCTAssertEqual((error as? GesSchemaError)?.code, code, text)
                        }
                    }
                }

                for _ in 0..<5 { load() }
                let before = Self.memoryInUse()
                for _ in 0..<100 { load() }
                XCTAssertLessThan(Self.memoryInUse() - before, 200_000, text)
            }
        }

        // The schema sets of the corpus and the fixtures, those that fail to load included, among them every kind of circle: a
        // recursive List, a state with a handle of its own type, types that hold handles of each other, defaults, named types,
        // projections, computed fields and networks over them.
        func testEverySchemaSetOfTheCorpusIsFreedWhenDropped() throws {
            let sets = try Self.corpusSets()
            XCTAssertGreaterThan(sets.count, 1400)
            var loaded = 0
            var kept: [String] = []
            for sources in sets {
                var code = ""

                func load() {
                    autoreleasepool {
                        do {
                            _ = try GesSchemaSet(sources: sources.enumerated().map { GesSchemaSource(name: "s\($0).gess", text: $1) })
                            code = ""
                        } catch {
                            code = (error as? GesSchemaError)?.code ?? "\(error)"
                        }
                    }
                }

                load()
                load()
                let before = Self.blocksInUse()
                for _ in 0..<4 { load() }
                // A set that stays keeps far more than one block for each load.
                let blocks = Self.blocksInUse() - before
                if blocks >= 8 { kept.append("\(blocks) blocks \(code): " + sources.joined(separator: "\n").prefix(400)) }
                if code.isEmpty { loaded += 1 }
            }
            XCTAssertGreaterThan(loaded, 750)
            XCTAssertLessThan(loaded, sets.count)
            XCTAssertEqual(kept.count, 0, "\(kept.count) of \(sets.count) sets stay in memory, \(loaded) load:\n" + kept.prefix(5).joined(separator: "\n\n"))
        }

        private static func blocksInUse() -> Int {
            var statistics = malloc_statistics_t()
            malloc_zone_statistics(nil, &statistics)
            return Int(statistics.blocks_in_use)
        }

        private static func memoryInUse() -> Int {
            var statistics = malloc_statistics_t()
            malloc_zone_statistics(nil, &statistics)
            return Int(statistics.size_in_use)
        }
    #endif

    // Every schema, handle type, network and store of the corpus gives the same with its set as it gives alone, once the set
    // and everything else of it are gone. A link that lacks its owner stops the test, and Address Sanitizer reports a freed
    // object.
    func testEveryPublicObjectOfTheCorpusWorksOnceItsSetIsGone() throws {
        var checked = 0
        var read = 0
        for sources in try Self.corpusSets() {
            guard let set = try? Self.load(sources), !set.schemas.contains(where: Self.isLarge) else { continue }
            for index in set.schemas.indices {
                let expected = Self.describe(set.schemas[index])
                let schema = try Self.load(sources).schemas[index]
                XCTAssertEqual(Self.describe(schema), expected)
                if expected.hasSuffix("checked") { read += 1 }
                let fields = try Self.load(sources).schemas[index].computedFields
                XCTAssertEqual(fields.map(Self.describe), set.schemas[index].computedFields.map(Self.describe))
                if let bound = try? Self.load(sources).schemas[index].bind() { XCTAssertEqual(Self.describe(bound), Self.describe(try set.schemas[index].bind())) }
                checked += 1
            }
            for index in set.handleTypes.indices {
                let type = try Self.load(sources).handleTypes[index]
                XCTAssertEqual(Self.describe(type), Self.describe(set.handleTypes[index]))
                checked += 1
            }
            for index in set.networks.indices {
                let network = try Self.load(sources).networks[index]
                XCTAssertEqual(Self.describe(network), Self.describe(set.networks[index]))
                for owner in set.networks[index].owners.indices {
                    let alone = try Self.load(sources).networks[index].owners[owner]
                    XCTAssertEqual(alone.visibility.map(Self.describe), set.networks[index].owners[owner].visibility.map(Self.describe))
                }
                guard let bound = try? set.networks[index].bind() else { continue }
                for position in bound.stores.indices {
                    let store = try Self.load(sources).networks[index].bind().stores[position]
                    XCTAssertEqual(Self.describe(store), Self.describe(bound.stores[position]))
                }
                checked += 1
            }
        }
        XCTAssertGreaterThan(checked, 1500)
        XCTAssertGreaterThan(read, 1000)
    }

    // Threads that share a set drop it and go on with one object each, in any order.
    func testObjectsOfADroppedSetWorkOnSeveralThreads() throws {
        for _ in 0..<50 {
            var set: GesSchemaSet? = try Self.load([Self.circles])
            let schemas = set!.schemas
            let types = set!.handleTypes
            let network = set!.networks[0]
            let expected = schemas.map(Self.describe) + types.map { Self.describe($0) } + [Self.describe(network)]
            let work = Work(schemas.map { schema in { Self.describe(schema) } } + types.map { type in { Self.describe(type) } } + [{ Self.describe(network) }])
            set = nil
            DispatchQueue.concurrentPerform(iterations: expected.count) { index in work.run(index) }
            XCTAssertEqual(work.results, expected)
        }
    }

    // A recursive List and a state with a handle of its own type go through writer, delta, document, host storage and a network
    // pair whose set nothing holds any more, and all of it is freed at the end.
    func testAHostAndANetworkOverCircularTypesWorkOnceTheirSetIsGone() throws {
        let gone = Gone()
        try {
            let parts = try Self.parts(gone)
            XCTAssertNil(gone.set)
            let state = try GesStore.readState(parts.type, text: ":Schema(:Node)\nname: 'a'\nnext: @Node:1\ntree: [name: 'r', kids: [[name: 'k', kids: []]]]\n")
            let bytes = try GesSchemaValues.encode(parts.bound, state)
            XCTAssertEqual(try GesSchemaValues.decode(parts.bound, bytes).value["tree"]["kids"].listValue?.count, 1)
            let delta = try GesSchemaValues.encode(parts.bound, state, baseline: state)
            XCTAssertEqual(try GesSchemaValues.decode(parts.bound, delta, baseline: state).value["count"], .integer(2))

            _ = try parts.host.startForTest()
            XCTAssertTrue(try parts.host.loadStores(":Store(@Node)\n@Node {\n  1: [name: 'a', next: @Node:2, tree: [name: 'r', kids: [[name: 'k', kids: []]]]]\n  2: [name: 'b', tree: [name: 's']]\n}\n").isCommitted)
            let server = try parts.pair.server

            func poll() throws {
                for _ in 0..<6 {
                    try parts.pair.client.poll { _ in }
                    try server.poll { _ in }
                }
            }

            try poll()
            try server.connection(client: 0).own(parts.type, resolver: parts.host.storageResolver(parts.type), party: 1, host: parts.host)
            XCTAssertTrue(try parts.pair.client.connection.changeRoute.subscribe(.forStore("Node")))
            try poll()
            XCTAssertEqual(try parts.pair.client.connection.store(parts.type).entries.map { $0.value["name"].asText }, ["a", "b"])
            XCTAssertTrue(try parts.host.receive(GameEventScriptMessage(name: "Rename", arguments: [.init(name: "node", value: .handle(try GesHandle(typeName: "Node", id: .integer(1))))])))
            XCTAssertEqual(try parts.host.runToCompletion().state, .completed)
            try poll()
            XCTAssertEqual(try parts.pair.client.connection.store(parts.type).entries.map { $0.value["name"].asText }, ["b", "b"])
            parts.pair.release()
        }()
        XCTAssertNil(gone.host)
        XCTAssertNil(gone.type)
        XCTAssertNil(gone.schema)
    }

    // A validation holds its set, so the compiler never meets a verb through a projection without it. Whoever keeps only the type still gets
    // the paths a verb takes to the state. The state holds a Map, so no wire format keeps its public schema either.
    func testAHandleTypeAloneStillLeadsThroughItsProjections() throws {
        let gone = Gone()

        func type() throws -> GesHandleType {
            let set = try GesSchemaSet(
                parsing: """
                    schema :BotView as { label: :Text max 8, range: :Number, extra: :Map optional }
                    projection :BotShown of :BotView as { title: label, far: range }
                    projection :BotName of :BotShown as { name: title }
                    handle @Bot of :BotView with id :Number integer between 0 and 9
                    """
            )
            gone.set = set
            gone.schema = try set.schema("BotView")
            return try set.handleType("Bot")
        }

        let bot = try type()
        XCTAssertNil(gone.set)
        XCTAssertNil(gone.schema)
        let sources = try XCTUnwrap(bot.findProjection("BotName")).projectionSources
        XCTAssertEqual(sources.map(\.paths), [[["title"]], [["label"]]])
        XCTAssertNil(sources.last?.source)
    }

    private static let circles = """
        schema :Tree as { name: :Text max 8, kids: :List(:Tree) max 3 depth 3 default [] }
        schema :Node as {
          name: :Text max 8
          next: @Node optional
          tree: :Tree
          count: :Number computed by tree.kids[:count] + 1
        }
        handle @Node of :Node with id :Number integer between 0 and 99 versioned by revision
        projection :NodeView of :Node as { name, next }
        wire schema :Tick as { v: :Number integer between 0 and 255 }
        network :Net as {
          server publishes :Tick latest
          server owns @Node
        }
        """

    // What outlives the set; made while only this function holds it.
    private static func parts(_ gone: Gone) throws -> (type: GesHandleType, bound: GesBoundSchema, host: GameEventScriptHost, pair: GesNetworkPair) {
        let set = try load([circles])
        gone.set = set
        let type = try set.handleType("Node")
        gone.type = type
        gone.schema = try set.schema("Node")
        let pair = try GesNetworkPair.synchronous(network: set.network("Net").bind(), token: Array("a".utf8))
        let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).withStoreListener(pair.server.storeListener, for: "Node").build()
        gone.host = host
        _ = try host.load(
            GesProgramBuilder().importHandles(set, access: .writable, "Node").addScript("module main\non Rename(node as @Node) { transaction { set node.name to node.next.name } }").compile()
        )
        return (type, try set.schema("Node").bind(), host, pair)
    }

    private final class Work: @unchecked Sendable {
        private let lock = NSLock()
        private var tasks: [(() -> String)?]
        private(set) var results: [String]

        init(_ tasks: [() -> String]) {
            self.tasks = tasks
            results = tasks.map { _ in "" }
        }

        // Takes the task and what it holds along to the running thread.
        func run(_ index: Int) {
            lock.lock()
            var task = tasks[index]
            tasks[index] = nil
            lock.unlock()
            let result = task!()
            task = nil
            lock.lock()
            results[index] = result
            lock.unlock()
        }
    }

    private static func load(_ sources: [String]) throws -> GesSchemaSet {
        try GesSchemaSet(sources: sources.enumerated().map { GesSchemaSource(name: "s\($0).gess", text: $1) })
    }

    private static func attempt(_ body: () throws -> String) -> String { do { return try body() } catch { return "\(error)" } }

    // The corpus tests of the size limits bind up to a million nodes, too many to bind for each object.
    private static func isLarge(_ schema: GesSchema) -> Bool {
        do { return try schema.bind().nodes.count > 2000 } catch { return (error as? GesSchemaError)?.code == "schema.tooLarge" }
    }

    private static func describe(_ schema: GesSchema) -> String {
        var lines = [schema.canonicalForm, "\(schema.hash)", "\(schema.projectionSources.map(\.paths))", schema.match.map(describe) ?? ""]
        lines += schema.computedFields.map(describe)
        lines.append(attempt { describe(try schema.bind()) })
        lines.append(attempt { describe(try schema.bindReached()) })
        for text in ["x: 1", document(try? schema.bind())] {
            lines.append(
                attempt {
                    try schema.checkDocument(text)
                    return "checked"
                }
            )
        }
        return lines.joined(separator: "\n")
    }

    private static func describe(_ field: GesSchemaComputedFieldInfo) -> String { "\(field.name) \(field.expression) \(handles(field.tree))" }

    private static func handles(_ node: GesComputedNode) -> [String] {
        (node.type == .handle ? ["\(node.handleKey) \(node.handleHoldsIdValues)"] : []) + node.children.flatMap(handles)
    }

    // The layout, the value that zero bytes hold and its bytes again.
    private static func describe(_ bound: GesBoundSchema) -> String {
        "\(bound.maxByteCount) \(bound.bindingHash) \(bound.nodes.count) " + attempt { "\(try zero(bound))" } + attempt { "\(try GesSchemaValues.encode(bound, zero(bound)))" }
    }

    private static func zero(_ bound: GesBoundSchema) throws -> GesValue { try GesSchemaValues.decode(bound, [UInt8](repeating: 0, count: min(bound.maxByteCount, 256))).value }

    // The value of zero bytes as a document, which the checks of its schema read in full.
    private static func document(_ bound: GesBoundSchema?) -> String { bound.flatMap { bound in try? GesDocument(zero(bound)).text() } ?? "" }

    private static func describe(_ type: GesHandleType) -> String {
        var lines = [type.canonicalForm, "\(type.linkHash)", type.root?.name ?? "", "\(type.stateFieldTypes.map { "\($0)" } ?? "")"]
        lines += type.projections.map(describe)
        lines.append(attempt { "\(try type.bindNodes().nodes.count) \(type.idSetNodes?.nodes.count ?? 0)" })
        for text in ["x: 1", document(type.baseSchema)] { lines.append(attempt { "\(try GesStore.readState(type, text: ":Schema(:\(type.stateName))\n" + text))" }) }
        if let state = type.baseSchema.flatMap({ try? zero($0) }) {
            lines.append(attempt { "\(try GesSchemaValues.contentHash(type, state: state))" })
            if let plan = type.statePlan { lines.append("\(plan.normalize(state, names: type.names, derive: true))") }
            for projection in type.projections { lines.append(attempt { "\(try GesSchemaValues.project(projection, state: state))" }) }
        }
        return lines.joined(separator: "\n")
    }

    private static func describe(_ network: GesNetwork) -> String {
        var lines = ["\(network.partyTypes)", "\(network.partyDescriptions)"]
        lines += network.owners.map { $0.visibility.map(describe) ?? "" } + network.attached.map { $0.visibility.map(describe) ?? "" }
        lines.append(
            attempt {
                let bound = try network.bind()
                return "\(bound.hash) " + bound.stores.map(describe).joined(separator: "\n")
            }
        )
        return lines.joined(separator: "\n")
    }

    private static func describe(_ store: GesNetworkStore) -> String {
        store.view.name + " " + store.type.name + " "
            + attempt {
                let id: GesValue = store.type.id?.isText == true ? .text("a") : .integer(0)
                return "\(try GesSchemaValues.isVisible(store, state: zero(store.boundView), handle: try GesHandle(typeName: store.type.name, id: id)))"
            }
    }

    // The distinct lists of schema sources in the YAML of the suites, written as block items or as
    // one JSON list, and the schema fixtures.
    private static func corpusSets() throws -> [[String]] {
        let conformance = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../conformance").standardizedFileURL
        let paths = FileManager.default.enumerator(at: conformance, includingPropertiesForKeys: nil)!.compactMap { $0 as? URL }.sorted { $0.path < $1.path }
        let declares = try NSRegularExpression(pattern: "(?m)^\\s*(schema|message|messages|projection|network) :[A-Z]|^\\s*handle @")
        let string = "\"(?:[^\"\\\\]|\\\\.)*\""
        let list = try NSRegularExpression(pattern: "\\[\\s*\(string)(?:\\s*,\\s*\(string))*\\s*\\]")
        var found: [[String]] = []
        var known: Set<[String]> = []

        func add(_ texts: [String]) {
            if texts.contains(where: { declares.firstMatch(in: $0, range: NSRange($0.startIndex..., in: $0)) != nil }), known.insert(texts).inserted { found.append(texts) }
        }

        for path in paths where path.pathExtension == "gess" { add([try String(contentsOf: path, encoding: .utf8)]) }
        for path in paths where path.pathExtension == "md" {
            var texts: [String] = []
            for line in try String(contentsOf: path, encoding: .utf8).components(separatedBy: "\n") {
                let item = line.trimmingCharacters(in: .whitespaces)
                if item.hasPrefix("- \""), let text = try? JSONDecoder().decode(String.self, from: Data(item.dropFirst(2).utf8)) {
                    texts.append(text)
                } else {
                    for match in list.matches(in: item, range: NSRange(item.startIndex..., in: item)) {
                        if let texts = try? JSONDecoder().decode([String].self, from: Data(item[Range(match.range, in: item)!].utf8)) { add(texts) }
                    }
                    if !texts.isEmpty { add(texts) }
                    texts = []
                }
            }
        }
        return found
    }

    // A ready host with the fixture's types, built while only this function holds the set.
    private static func host(_ resolver: GeneratedHandleStateBenchmarkTests.ContactResolver, _ gone: Gone) throws -> GameEventScriptHost {
        let set = try GeneratedHandleStateBenchmarkTests.contactSet()
        gone.set = set
        gone.schema = try set.schema("BotView")
        gone.type = try set.handleType("Bot")
        let builder = GameEventScriptHost.makeBuilder()
        for type in set.handleTypes where type.hasState { try builder.withHandleResolver(resolver, for: type) }
        let program = try GesProgramBuilder().importHandles(set)
            .addScript("module main\non Tick(readings as @Readings, passive as @Passive, bot as @Bot) { emit Out(value: [range: readings.latestReading.range, parts: bot.parts[:count]]) }")
            .compile()
        let host = try builder.build()
        gone.host = host
        _ = try host.load(program)
        _ = try host.startForTest()
        return host
    }
}
