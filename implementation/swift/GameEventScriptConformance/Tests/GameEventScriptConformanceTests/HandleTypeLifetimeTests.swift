// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// A schema set whose public objects refer to each other in a cycle, such as a handle type whose state or projection holds a
/// handle of that type, is freed once nothing outside holds it, as C#'s collector frees it; a link that closes such a cycle
/// is weak (`GesSchemaType`), gives the same object while its set or its owner lives and nil afterwards.
final class HandleTypeLifetimeTests: XCTestCase {
    private final class Gone {
        weak var set: GesSchemaSet?
        weak var type: GesHandleType?
        weak var state: GesSchema?
        weak var projection: GesSchema?
        weak var host: GameEventScriptHost?
    }

    private static let node = """
        schema :Node as {
          name: :Text max 8
          next: @Node optional
        }
        handle @Node of :Node with id :Number integer between 0 and 99

        """

    // The cycle through the state: the type binds its state (`baseSchema`), whose field holds a handle of the type.
    func testAHandleTypeWhoseStateHoldsItsOwnHandleIsFreed() throws {
        let gone = try Self.drop(Self.node)
        XCTAssertNil(gone.set)
        XCTAssertNil(gone.type)
        XCTAssertNil(gone.state)
    }

    // The cycle through a projection: the state takes a parameter, so the type binds no state, and only its projection, which
    // holds a handle of the type, closes the cycle.
    func testAHandleTypeWhoseProjectionHoldsItsOwnHandleIsFreed() throws {
        let source = """
            parameter most: :Number
            schema :Node as {
              name: :Text max 8
              next: @Node optional
              count: :Number integer between 0 and most
            }
            handle @Node of :Node with id :Number integer between 0 and 99
            projection :NodeView of :Node as { name, next }

            """
        let gone = try Self.drop(source)
        XCTAssertNil(gone.set)
        XCTAssertNil(gone.type)
        XCTAssertNil(gone.state)
        XCTAssertNil(gone.projection)
    }

    // The same cycles in other shapes: through the state and a projection that reads through itself, through a nested record,
    // between two types, and a recursive schema without any handle.
    func testOtherCyclesAreFreed() throws {
        let sources = [
            Self.node + "projection :NodeView of :Node as { name, next }\n",
            "schema :Node as {\n  next: @Node(:NodeView) optional\n  name: :Text max 8\n}\nhandle @Node of :Node with id :Number integer between 0 and 99\nprojection :NodeView of :Node as { name, next }\n",
            "schema :Inner as {\n  node: @Node optional\n}\nschema :Node as {\n  inner: :Inner optional\n}\nhandle @Node of :Node with id :Number integer between 0 and 99\n",
            "schema :A as {\n  b: @B optional\n}\nschema :B as {\n  a: @A optional\n}\nhandle @A of :A with id :Number integer between 0 and 9\nhandle @B of :B with id :Number integer between 0 and 9\n",
            "schema :Tree as {\n  name: :Text max 8\n  kids: :List(:Tree) max 3 depth 2\n}\n",
        ]
        for source in sources {
            let gone = try Self.drop(source)
            XCTAssertNil(gone.set, source)
            XCTAssertNil(gone.type, source)
            XCTAssertNil(gone.state, source)
            XCTAssertNil(gone.projection, source)
        }
    }

    // A weak link gives the object a strong one would while its owner lives, also after the set is dropped, and nil, never a
    // freed object, once the owner is gone too. Address Sanitizer reports a read of a freed object.
    func testALinkThatClosesACycleGivesItsTargetWhileItsOwnerLives() throws {
        var type: GesHandleType?
        var state: GesSchema?
        do {
            let set = try GesSchemaSet(parsing: Self.node + "projection :NodeView of :Node as { name, next }\n")
            type = try set.handleType("Node")
            state = try set.schema("Node")
            XCTAssertTrue(state!.fields[1].alternatives[0].handleType === type)
        }
        // The type holds its state and projection, which link back to it.
        XCTAssertTrue(type!.projections[0].fields[1].alternatives[0].handleType === type)
        XCTAssertTrue(state!.fields[1].alternatives[0].handleType === type)
        type = nil
        // The state alone does not hold the type that holds it.
        XCTAssertNil(state!.fields[1].alternatives[0].handleType)
        XCTAssertEqual(state!.fields[1].alternatives[0].kind, .handle)

        // A recursive schema links itself: its element gives the schema as long as anything holds it.
        var tree: GesSchema? = try GesSchemaSet(parsing: "schema :Tree as {\n  name: :Text max 8\n  kids: :List(:Tree) max 3 depth 2\n}\n").schema("Tree")
        XCTAssertTrue(tree!.fields[1].alternatives[0].element[0].schema === tree)
        weak var freed = tree
        tree = nil
        XCTAssertNil(freed)
    }

    // A link that closes no cycle stays strong: a schema that holds a handle of another type keeps that type alive.
    func testALinkThatClosesNoCycleKeepsItsTarget() throws {
        let gone = Gone()
        let holder: GesSchema
        do {
            let set = try GesSchemaSet(parsing: "schema :Holder as {\n  node: @Node optional\n}\nschema :Node as {\n  name: :Text max 8\n}\nhandle @Node of :Node with id :Number integer between 0 and 99\n")
            gone.set = set
            holder = try set.schema("Holder")
        }
        XCTAssertNil(gone.set)
        XCTAssertEqual(holder.fields[0].alternatives[0].handleType?.name, "Node")
        XCTAssertEqual(holder.fields[0].alternatives[0].handleType?.projections.count, 0)
    }

    // A host reads states of a self-referencing type after its caller dropped the set, and frees the set with it.
    func testAHostReadsASelfReferencingTypeAfterItsSetIsDroppedAndFreesItWithIt() throws {
        let gone = Gone()
        try {
            let resolver = NodeResolver()
            let out = GeneratedHandleStateBenchmarkTests.Out()
            let host = try Self.host(resolver, out, gone)
            XCTAssertNil(gone.set)
            XCTAssertNotNil(gone.type)
            for id in 0..<2 {
                let message = try GameEventScriptMessage(name: "Show", arguments: [try GesMessageArgument(name: "node", value: .handle(try GesHandle(typeName: "Node", id: .integer(Int64(id)))))])
                XCTAssertTrue(try host.receive(message))
                XCTAssertEqual(try host.runToCompletion().state, .completed)
            }
            XCTAssertEqual(out.messages.map { $0.arguments[0] }, [.text("n0"), .text("n1")])
            XCTAssertEqual(out.messages.map { $0.arguments[1] }, [.text("n1"), .text("n2")])
        }()
        XCTAssertNil(gone.host)
        XCTAssertNil(gone.type)
        XCTAssertNil(gone.state)
        XCTAssertNil(gone.projection)
    }

    private final class NodeResolver: GesHandleResolver {
        func resolve(_ call: GesHandleResolveCall) throws {
            let id = call.handle.id.asInteger
            try call.setState(.record(typeName: "Node", [("name", .text("n\(id)")), ("next", .handle(try GesHandle(typeName: "Node", id: .integer(id + 1))))]))
        }
    }

    // A ready host with the type and its projection, built while only this function holds the set.
    private static func host(_ resolver: NodeResolver, _ out: GeneratedHandleStateBenchmarkTests.Out, _ gone: Gone) throws -> GameEventScriptHost {
        let set = try GesSchemaSet(parsing: node + "projection :NodeView of :Node as { name, next }\n")
        gone.set = set
        gone.type = try set.handleType("Node")
        gone.state = try set.schema("Node")
        gone.projection = try set.schema("NodeView")
        let builder = GameEventScriptHost.makeBuilder()
        try builder.withHandleResolver(resolver, for: try set.handleType("Node"))
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .unknown)
            .addScript("module main\non Show(node as @Node) { emit Out(name: node.name, next: node.next.name) }")
            .compile()
        let host = try builder.build()
        gone.host = host
        _ = try host.subscribe(.init(name: "Out", parameters: ["name", "next"]), handler: out)
        _ = try host.load(program)
        _ = try host.startForTest()
        return host
    }

    // Reads a set and drops it, keeping weak references to its first handle type, first schema and first projection.
    private static func drop(_ source: String) throws -> Gone {
        let gone = Gone()
        do {
            let set = try GesSchemaSet(parsing: source)
            gone.set = set
            gone.type = set.handleTypes.first
            gone.state = set.schemas.first
            gone.projection = set.handleTypes.first?.projections.first
            // Reading every link once, as generators do, holds nothing afterwards.
            for schema in set.schemas {
                for field in schema.fields {
                    for type in field.alternatives { _ = (type.schema, type.handleType, type.projection, type.within, type.element.map(\.schema)) }
                }
            }
        }
        return gone
    }
}
