// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptGenerator
import GameEventScriptRuntime
import XCTest

/// Checks the layout model that the shared corpus cannot reach: deduplication, dependencies and network owners.
final class LayoutTests: XCTestCase {
    func testSharedTypesAppearOnceWithTheirDependencies() throws {
        let set = try GesSchemaSet(
            parsing: """
                parameter size: :Quantity(m)

                schema :Cell as {
                  x: :Quantity(m) between 0m and size step 1m
                }

                schema :A as {
                  cell: :Cell
                }

                schema :B as {
                  cells: :List(:Cell) max 2
                }
                """
        )
        let parameters = GesSchemaParameters()
        try parameters.with("size", literal: "10m")
        let text = try GesSchemaGenerator.layout(set, roots: ["A", "B"], parameters: parameters)
        XCTAssertEqual(text.components(separatedBy: "\"name\": \"Cell\",\n      \"kind\"").count, 2)
        XCTAssertTrue(text.contains("\"maxByteCountDepends\": [\n        \"size\"\n      ]"))
        XCTAssertThrowsError(try GesSchemaGenerator.layout(set, roots: [], parameters: parameters)) { XCTAssertEqual(($0 as? GesGeneratorError)?.code, "generate.usage") }
    }

    func testOwnersCarryTheirProjectionAndSendingState() throws {
        let set = try GesSchemaSet(
            parsing: """
                schema :Composition as { name: :Text max 8, mass: :Number integer between 0 and 9 }
                projection :UnitPublic of :Composition as { name }
                handle @Unit of :Composition with id :Text max 8 versioned by hash(#ges)
                handle @Drone of :Composition with id :Number integer between 0 and 9 versioned by hash(#ges)
                wire schema :World as { unit: @Unit(:UnitPublic), drone: @Drone }
                network :Game as {
                  server publishes :World latest
                  server owns @Unit as :UnitPublic sending state
                  server owns @Drone
                }
                """
        )
        let text = try GesSchemaGenerator.layout(set, roots: ["Game"], parameters: GesSchemaParameters())
        XCTAssertTrue(text.contains("\"handle\": \"Drone\"\n"))
        XCTAssertTrue(text.contains("\"handle\": \"Unit\",\n          \"projection\": \"UnitPublic\",\n          \"sendingState\": true\n"))
    }

    func testTypeScriptWarnsAboutStoresTheClientOwns() throws {
        let set = try GesSchemaSet(
            parsing: """
                schema :Contact as { label: :Text max 8 }
                handle @Unit of :Contact with id :Number integer between 0 and 9
                handle @Target of :Contact with id :Number integer between 0 and 9
                handle @Far of :Contact with id :Number integer between 0 and 9
                wire schema :World as { tick: :Number integer between 0 and 9 }
                network :Game as {
                  server publishes :World latest
                  server owns @Unit
                  client owns @Target
                  client owns @Far accepting changes from server
                }
                network :Lobby as {
                  server publishes :World latest
                  server owns @Unit
                }
                """
        )
        let parameters = GesSchemaParameters()
        let typescript = GesSchemaGenerateOptions(language: .typescript)
        let warnings = try GesSchemaGenerator.warnings(set, roots: ["Lobby", "Game"], parameters: parameters, options: typescript)
        XCTAssertEqual(warnings.map(\.code), ["generate.clientOwnedStore"])
        XCTAssertEqual(
            warnings.first?.message,
            "The TypeScript client of the network 'Game' holds no objects of @Far, @Target, which the client owns; it answers their stores as an owner without objects: an empty index, missing entries on resolve and refused change requests."
        )
        // Generation still succeeds; a network without client-owned stores and the other languages give no warnings.
        XCTAssertFalse(try GesSchemaGenerator.generate(set, roots: ["Game"], parameters: parameters, options: typescript).isEmpty)
        XCTAssertEqual(try GesSchemaGenerator.warnings(set, roots: ["Lobby"], parameters: parameters, options: typescript), [])
        XCTAssertEqual(try GesSchemaGenerator.warnings(set, roots: ["Game"], parameters: parameters, options: GesSchemaGenerateOptions(language: .csharp)), [])
        XCTAssertEqual(try GesSchemaGenerator.warnings(set, roots: ["Game"], parameters: parameters, options: GesSchemaGenerateOptions(language: .swift)), [])
    }

    func testSubscriptionsNameTheSubscribingSide() throws {
        let set = try GesSchemaSet(
            parsing: """
                schema :Composition as { name: :Text max 8 }
                schema :Contact as { label: :Text max 8 }
                handle @Unit of :Composition with id :Text max 8 versioned by hash(#ges)
                handle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 3
                handle @Target of :Contact with id :Number integer between 0 and 9
                wire schema :World as { tick: :Number integer between 0 and 9 }
                network :Game as {
                  server publishes :World latest
                  server owns @Unit
                  client owns @Target
                  client subscribes @Slot
                  server subscribes @Target
                }
                """
        )
        let text = try GesSchemaGenerator.layout(set, roots: ["Game"], parameters: GesSchemaParameters())
        XCTAssertTrue(
            text.contains(
                "\"subscriptions\": [\n        {\n          \"side\": \"client\",\n          \"handle\": \"Slot\"\n        },\n        {\n          \"side\": \"server\",\n          \"handle\": \"Target\"\n        }\n      ]"
            )
        )
        XCTAssertTrue(text.contains("\"name\": \"Slot\""))
    }

    func testTypesKeepTheNamedTypeTheyWereWrittenAs() throws {
        let set = try GesSchemaSet(
            parsing: """
                type :FieldError as :Text max 128
                type :Notice as :FieldError
                type :Status as :Number integer between 0 and 9
                type :Result as :Status | text: :Text max 8
                schema :Form as {
                  message: :FieldError
                  alias: :Notice
                  errors: :List(:FieldError) max 4
                  outcome: :Result
                  value: count: :Number integer between 0 and 9 | error: :FieldError
                  note: :Text max 8
                }
                """
        )
        // The field, the outermost of two names, a List element, an alternative of a named union and one written in place;
        // a type written in place has no name.
        let expected = ["FieldError", "Notice", "FieldError", "Status", "FieldError"]
        let layout = try GesSchemaGenerator.layout(set, roots: ["Form"], parameters: GesSchemaParameters())
        let model = try GesSchemaGenerator.modelLayout(set, roots: ["Form"])
        XCTAssertEqual(named(layout), expected)
        XCTAssertEqual(named(model), expected)
        XCTAssertTrue(layout.contains("\"kind\": \"text\",\n            \"named\": \"FieldError\",\n            \"tagName\": false"))
        XCTAssertTrue(model.contains("\"kind\": \"text\",\n            \"named\": \"FieldError\",\n            \"max\": 128"))
        XCTAssertTrue(model.contains("\"union\": \"Result\""))
    }

    private func named(_ json: String) -> [String] {
        json.components(separatedBy: "\"named\": \"").dropFirst().map { String($0.prefix { $0 != "\"" }) }
    }

    func testTheLayoutIsCanonicalJson() throws {
        let set = try GesSchemaSet(parsing: "schema :S as {\n  on: :Boolean\n}\n")
        let text = try GesSchemaGenerator.layout(set, roots: ["S", "S"], parameters: GesSchemaParameters())
        XCTAssertTrue(text.hasPrefix("{\n  \"layout\": 1,\n  \"roots\": [\n    \"S\"\n  ],\n  \"parameters\": [],\n"))
        XCTAssertTrue(text.hasSuffix("}\n"))
        XCTAssertTrue(text.contains("\"encoding\": {\n            \"kind\": \"boolean\"\n          }"))
    }
}
