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

    func testTrimmingAppearsOnlyWhereItIsDeclared() throws {
        let set = try GesSchemaSet(
            parsing: """
                type :Raw as :Text max 8 untrimmed
                wire schema :World as { name: :Text max 8, raw: :Raw }
                wire message Say(text: :Text max 8)
                network :Plain as { client sends Say reliable, server publishes :World reliable }
                network :Game as { trim text from client, client sends Say reliable, server publishes :World reliable }
                """
        )
        let parameters = GesSchemaParameters()
        let plain = try GesSchemaGenerator.layout(set, roots: ["Plain"], parameters: parameters)
        let game = try GesSchemaGenerator.layout(set, roots: ["Game"], parameters: parameters)
        XCTAssertEqual(plain.components(separatedBy: "\"untrimmed\": true").count, 2)
        XCTAssertFalse(plain.contains("trimsText"))
        XCTAssertEqual(game.components(separatedBy: "\"trimsText\": true").count, 2)
        // The field and its named type.
        XCTAssertEqual(try GesSchemaGenerator.modelLayout(set, roots: ["World"]).components(separatedBy: "\"untrimmed\": true").count, 3)
    }

    func testAnIdOfSeveralValuesIsRefusedWhereItIsReached() throws {
        let set = try GesSchemaSet(
            parsing: """
                schema :Page as { n: :Number integer between 0 and 9 }
                schema :Query as { tags: :List(:Text max 4) max 2 }
                handle @Page of :Page with id :Query
                handle @Note of :Page attached to @Page with part :Number integer between 0 and 9
                wire schema :World as { page: @Page }
                wire schema :Notes as { note: @Note }
                wire schema :Other as { query: :Query }
                network :Game as { server publishes :Other latest, server owns @Page sending state }
                """
        )
        let parameters = GesSchemaParameters()

        func refuses(_ action: () throws -> String, line: UInt = #line) {
            XCTAssertThrowsError(try action(), line: line) { XCTAssertEqual(($0 as? GesGeneratorError)?.code, "generate.unsupported", line: line) }
        }

        for root in ["World", "Notes", "Game"] {
            refuses { try GesSchemaGenerator.layout(set, roots: [root], parameters: parameters) }
            for language in [GesSchemaLanguage.csharp, .swift, .typescript] {
                var options = GesSchemaGenerateOptions()
                options.language = language
                refuses { try GesSchemaGenerator.generate(set, roots: [root], parameters: parameters, options: options) }
            }
        }
        for root in ["World", "Notes"] { refuses { try GesSchemaGenerator.modelLayout(set, roots: [root]) } }
        XCTAssertTrue(try GesSchemaGenerator.layout(set, roots: ["Other"], parameters: parameters).contains("\"Query\""))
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

    func testSeveralViewsListTheStores() throws {
        let set = try GesSchemaSet(
            parsing: """
                schema :Workflow as { title: :Text max 8, isArchived: :Boolean }
                projection :WorkflowPublic of :Workflow as { title }
                projection :Archived of :Workflow where isArchived
                projection :Label of :WorkflowPublic as { title }
                handle @Workflow of :Workflow with id :Number integer between 0 and 99 versioned by revision
                handle @Note of :Workflow with id :Number integer between 0 and 99
                wire schema :World as { tick: :Number integer between 0 and 9, label: @Workflow(:Label) }
                network :Game as {
                  party isAdmin: :Boolean
                  server publishes :World latest
                  server owns @Workflow {
                    as :WorkflowPublic
                    as @Workflow visible where party.isAdmin
                    as :Archived sending state visible where party.isAdmin
                  }
                  server owns @Note { as :WorkflowPublic visible where party.isAdmin }
                  client subscribes @Workflow
                  client subscribes @Workflow(:WorkflowPublic)
                  client subscribes @Note
                }
                """
        )
        let parameters = GesSchemaParameters()
        let text = try GesSchemaGenerator.layout(set, roots: ["Game"], parameters: parameters)
        let stores = """
                  "stores": [
                    {
                      "handle": "Note",
                      "side": "server",
                      "view": "WorkflowPublic",
                      "subscribed": true
                    },
                    {
                      "handle": "Workflow",
                      "side": "server",
                      "view": "Workflow",
                      "subscribed": true
                    },
                    {
                      "handle": "Workflow",
                      "side": "server",
                      "view": "Archived",
                      "sendingState": true,
                      "withoutVersion": true
                    },
                    {
                      "handle": "Workflow",
                      "side": "server",
                      "view": "WorkflowPublic",
                      "readBy": [
                        "Label"
                      ],
                      "subscribed": true,
                      "withoutVersion": true
                    }
                  ]
            """
        XCTAssertTrue(text.contains(stores), text)
        XCTAssertTrue(text.contains("\"handle\": \"Workflow\",\n          \"projection\": \"WorkflowPublic\"\n        }\n      ],\n      \"stores\""), text)
        XCTAssertTrue(text.contains("\"name\": \"Workflow\",\n            \"projection\": \"Label\""), text)
        // Members of a projection among several views name it; those of the full state and of an only view do not.
        let expected: [(GesSchemaLanguage, [String])] = [
            (.csharp, ["IsWorkflowVisible(", "IsWorkflowAsArchivedVisible(", "IsNoteVisible("]),
            (.swift, ["isWorkflowVisible(", "isWorkflowAsArchivedVisible(", "isNoteVisible("]),
            (.typescript, ["get workflowStore()", "get workflowAsArchivedStore()", "get workflowAsWorkflowPublicStore()", "get noteStore()"]),
        ]
        for (language, names) in expected {
            let code = try GesSchemaGenerator.generate(set, roots: ["Game", "Workflow"], parameters: parameters, options: GesSchemaGenerateOptions(language: language))
            for name in names { XCTAssertTrue(code.contains(name), name) }
        }
    }

    func testABlockOfOneViewGeneratesWhatTheRouteDoes() throws {
        let declarations = """
            schema :Workflow as { title: :Text max 8, isArchived: :Boolean }
            projection :WorkflowPublic of :Workflow as { title }
            projection :Archived of :Workflow where isArchived
            handle @Workflow of :Workflow with id :Number integer between 0 and 99 versioned by revision
            handle @Note of :Workflow with id :Number integer between 0 and 99
            wire schema :World as { tick: :Number integer between 0 and 9 }
            network :Game as {
              server publishes :World latest

            """
        let block = try GesSchemaSet(parsing: declarations + "  server owns @Workflow { as @Workflow sending state }\n  server owns @Note { as :WorkflowPublic }\n}\n")
        let route = try GesSchemaSet(parsing: declarations + "  server owns @Workflow sending state\n  server owns @Note as :WorkflowPublic\n}\n")
        let parameters = GesSchemaParameters()
        XCTAssertEqual(try GesSchemaGenerator.layout(route, roots: ["Game"], parameters: parameters), try GesSchemaGenerator.layout(block, roots: ["Game"], parameters: parameters))
        for language in [GesSchemaLanguage.csharp, .swift, .typescript] {
            let options = GesSchemaGenerateOptions(language: language)
            XCTAssertEqual(
                try GesSchemaGenerator.generate(route, roots: ["Game"], parameters: parameters, options: options),
                try GesSchemaGenerator.generate(block, roots: ["Game"], parameters: parameters, options: options)
            )
        }
    }

    func testALeaseTypeGeneratesWhatItsKeyedTypeDoes() throws {
        let declarations = """
            schema :Workflow as { title: :Text max 8, isArchived: :Boolean }
            projection :Busy of :WorkflowLease as { since }
            handle @Workflow of :Workflow with id :Text max 8 versioned by revision
            schema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 99 }
            wire schema :World as { lease: @WorkflowLease, held: :List(@WorkflowLease) max 4 }
            model schema :Memory as { lease: @WorkflowLease optional, seen: :Map(@WorkflowLease → :Number) max 4 }
            network :Game as {
              server publishes :World latest
              server owns @Workflow
              server owns @WorkflowLease { as @WorkflowLease accepting changes from client, as :Busy }
            }

            """
        let lease = try GesSchemaSet(parsing: declarations + "handle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\n")
        let keyed = try GesSchemaSet(parsing: declarations + "handle @WorkflowLease of :WorkflowLease keyed by @Workflow\n")
        XCTAssertTrue(try lease.handleType("WorkflowLease").isKeyed)
        let parameters = GesSchemaParameters()
        XCTAssertEqual(try GesSchemaGenerator.layout(keyed, roots: ["Game"], parameters: parameters), try GesSchemaGenerator.layout(lease, roots: ["Game"], parameters: parameters))
        XCTAssertEqual(try GesSchemaGenerator.modelLayout(keyed, roots: ["Memory"]), try GesSchemaGenerator.modelLayout(lease, roots: ["Memory"]))
        for language in [GesSchemaLanguage.csharp, .swift, .typescript] {
            let options = GesSchemaGenerateOptions(language: language)
            XCTAssertEqual(
                try GesSchemaGenerator.generate(keyed, roots: ["Game"], parameters: parameters, options: options),
                try GesSchemaGenerator.generate(lease, roots: ["Game"], parameters: parameters, options: options)
            )
            if language != .typescript {
                XCTAssertEqual(
                    try GesSchemaGenerator.generateModels(keyed, roots: ["Memory"], options: options),
                    try GesSchemaGenerator.generateModels(lease, roots: ["Memory"], options: options)
                )
            }
        }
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
        let namedTypes = try XCTUnwrap(model.range(of: "\"namedTypes\""))
        XCTAssertEqual(named(String(model[..<namedTypes.lowerBound])), expected)
        XCTAssertTrue(layout.contains("\"kind\": \"text\",\n            \"named\": \"FieldError\",\n            \"tagName\": false"))
        XCTAssertTrue(model.contains("\"kind\": \"text\",\n            \"named\": \"FieldError\",\n            \"max\": 128"))
        XCTAssertTrue(model.contains("\"union\": \"Result\""))
        // The model lists the named types of one alternative it names, each as its declaration writes it; a named union stays
        // in place. The generation layout lists none.
        XCTAssertEqual(
            String(model[model.index(namedTypes.lowerBound, offsetBy: -2)...]),
            """
              "namedTypes": [
                {
                  "name": "FieldError",
                  "type": {
                    "kind": "text",
                    "max": 128
                  }
                },
                {
                  "name": "Notice",
                  "type": {
                    "kind": "text",
                    "named": "FieldError",
                    "max": 128
                  }
                },
                {
                  "name": "Status",
                  "type": {
                    "kind": "number",
                    "type": "Number",
                    "unit": "none",
                    "integer": true,
                    "wrapping": false,
                    "lower": "0e0",
                    "upper": "9e0",
                    "step": null
                  }
                }
              ]
            }

            """
        )
        XCTAssertFalse(layout.contains("namedTypes"))
    }

    func testHandleIdsKeepTheNamedTypeTheyWereWrittenAs() throws {
        let set = try GesSchemaSet(
            parsing: """
                type :WorkflowQuery as :Text max 32
                type :Query as :WorkflowQuery
                type :Slot as :Number integer between 0 and 15
                schema :WorkflowList as { title: :Text max 8 }
                handle @WorkflowList of :WorkflowList with id :Query versioned by revision
                handle @Entry of :WorkflowList keyed by @WorkflowList with part :Slot versioned by revision
                handle @Notes of :WorkflowList attached to @WorkflowList
                handle @Plain of :WorkflowList with id :Text max 8
                schema :View as { list: @WorkflowList, entry: @Entry, notes: @Notes, plain: @Plain }
                """
        )
        let model = try GesSchemaGenerator.modelLayout(set, roots: ["View"])
        let layout = try GesSchemaGenerator.layout(set, roots: ["View"], parameters: GesSchemaParameters())
        // The part, the part-less type's root id, the id; then the named types: the id's definition names WorkflowQuery,
        // which no value names directly.
        XCTAssertEqual(named(model), ["Slot", "Query", "Query", "WorkflowQuery"])
        XCTAssertEqual(named(layout), ["Slot", "Query", "Query"])
        XCTAssertTrue(model.contains("\"id\": {\n        \"kind\": \"text\",\n        \"named\": \"Query\",\n        \"max\": 32\n      }"))
        XCTAssertTrue(model.contains("\"part\": {\n        \"kind\": \"integer\",\n        \"named\": \"Slot\",\n        \"lower\": 0,"))
        XCTAssertTrue(model.contains("\"id\": {\n        \"kind\": \"text\",\n        \"max\": 8\n      }"))
        XCTAssertTrue(layout.contains("\"id\": {\n        \"kind\": \"text\",\n        \"named\": \"Query\",\n        \"tagName\": false,"))
        XCTAssertTrue(layout.contains("\"part\": {\n        \"kind\": \"integer\",\n        \"named\": \"Slot\",\n        \"type\": \"Number\","))
        XCTAssertTrue(model.contains("\"name\": \"Slot\",\n      \"type\": {\n        \"kind\": \"number\","))
        XCTAssertTrue(model.contains("\"name\": \"WorkflowQuery\",\n      \"type\": {\n        \"kind\": \"text\",\n        \"max\": 32\n      }"))
        // A root that is the state of a handle type with a Text id reaches that type and so its id's named types; a root that
        // names none lists none.
        XCTAssertTrue(try GesSchemaGenerator.modelLayout(set, roots: ["WorkflowList"]).contains("\"namedTypes\""))
        let unused = try GesSchemaSet(parsing: "type :Unused as :Text max 4\nschema :S as { a: :Text max 4 }\n")
        XCTAssertFalse(try GesSchemaGenerator.modelLayout(unused, roots: ["S"]).contains("namedTypes"))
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
