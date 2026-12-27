// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptGenerator
@_spi(Builtin) import GameEventScriptRuntime
import XCTest

/// Checks the generation rules that the corpus harness cannot reach: names, namespaces and the shape of types.
final class GenerateTests: XCTestCase {
    private func generate(_ source: String, _ root: String, _ language: GesSchemaLanguage, _ namespace: String = "") throws -> String {
        try GesSchemaGenerator.generate(try GesSchemaSet(parsing: source), roots: [root], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: language, namespace: namespace))
    }

    func testCheckedInUnionsCodeIsCurrent() throws {
        // The goldens of conformance/fixtures/SchemaGeneration/unions.gess, which the Conformance tests compile and run.
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let source = try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/unions.gess"), encoding: .utf8)
        let generated = root.appendingPathComponent("implementation/swift/GameEventScriptConformance/Tests/GameEventScriptConformanceTests/Generated")
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "unions.gess", text: source)])
        let model = try GesSchemaGenerator.generateModels(
            set,
            roots: GesSchemaGenerator.modelRoots(set, group: "commands"),
            options: GesSchemaGenerateOptions(language: .swift, namespace: "UnionsModel", access: .internal, values: true)
        )
        XCTAssertEqual(model, try String(contentsOf: generated.appendingPathComponent("UnionsModel.swift"), encoding: .utf8))
        let wire = try GesSchemaGenerator.generate(
            set,
            roots: GesSchemaGenerator.wireRoots(set, group: "commands"),
            parameters: GesSchemaParameters(),
            options: GesSchemaGenerateOptions(language: .swift, namespace: "UnionsWire", access: .internal, values: true, models: "UnionsModel")
        )
        XCTAssertEqual(wire, try String(contentsOf: generated.appendingPathComponent("UnionsWire.swift"), encoding: .utf8))
    }

    func testSeveralUsedGenerationsShareInTheirOrder() throws {
        // conformance/fixtures/SchemaGeneration/sharedchain.gess: each part comes from the first used generation that declares it.
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let source = try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/sharedchain.gess"), encoding: .utf8)
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "sharedchain.gess", text: source)])
        let view = GesSchemaUsedModels(namespace: "View", roots: GesSchemaGenerator.modelRoots(set, group: "view"))
        let data = GesSchemaUsedModels(namespace: "Data", roots: GesSchemaGenerator.modelRoots(set, group: "data"))
        let events = GesSchemaGenerator.modelRoots(set, group: "events")
        let ordered = try GesSchemaGenerator.generateModels(set, roots: events, options: GesSchemaGenerateOptions(language: .swift, namespace: "Events", useModels: [view, data]))
        XCTAssertTrue(ordered.contains("//     Uses the models in 'View' for :Marker, :Mood, :Pose.\n//     Uses the models in 'Data' for :Crate, :Depot, :Stock.\n"), ordered)
        XCTAssertTrue(ordered.contains("var crate: Data.Crate"), ordered)
        XCTAssertTrue(ordered.contains("var pose: View.Pose"), ordered)
        let reversed = try GesSchemaGenerator.generateModels(set, roots: events, options: GesSchemaGenerateOptions(language: .swift, namespace: "Events", useModels: [data, view]))
        XCTAssertTrue(reversed.contains("//     Uses the models in 'Data' for :Crate, :Depot, :Mood, :Pose, :Stock.\n//     Uses the models in 'View' for :Marker.\n"), reversed)
        do {
            _ = try GesSchemaGenerator.generateModels(
                set,
                roots: events,
                options: GesSchemaGenerateOptions(language: .swift, namespace: "Events", useModels: [view, GesSchemaUsedModels(namespace: "View", roots: data.roots)])
            )
            XCTFail("Two used generations in one namespace generated.")
        } catch let error as GesGeneratorError {
            XCTAssertEqual(error.code, "generate.usage")
        }
    }

    func testTheDecodersOfTheValuesTakeDistinctNames() throws {
        // Each source has two decoders of one name: the List alternative of :Reach and the field item of :ReachList, the
        // fields bC of :A and c of :AB, the record :SXAlternative and the field x of :S, the List alternative b of the named union
        // :A and the named union :ABItemAlternative, the alternative b of :A and the tag set :ABTag.
        let sources = [
            "type :Reach as :Percentage | :List(:Number | :Text max 4) max 3\nschema :ReachList as { item: :Number | :Boolean }\nschema :S as { reach: :Reach, list: :ReachList }\n",
            "schema :A as { bC: :Number | :Boolean }\nschema :AB as { c: :Number | :Text max 4 }\nschema :S as { a: :A, ab: :AB }\n",
            "schema :SXAlternative as { b: :Boolean }\nschema :S as { x: :Number | :Boolean, y: :SXAlternative }\n",
            "type :A as :Percentage | b: :List(:Number | :Text max 4) max 3\ntype :ABItemAlternative as :Number | :Boolean\nschema :S as { a: :A, c: :ABItemAlternative }\n",
            "tags :ABTag as (#x, #y)\ntype :A as :Percentage | b: :Tag(#p, #q)\nschema :S as { a: :A, t: :ABTag }\n",
        ]
        for source in sources {
            let set = try GesSchemaSet(parsing: source)
            for language in [GesSchemaLanguage.csharp, .swift] {
                XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["S"], options: GesSchemaGenerateOptions(language: language, values: true)) }, "generate.nameCollision")
                XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["S"], options: GesSchemaGenerateOptions(language: language, bindings: true)) }, "generate.nameCollision")
                // Without values or bindings the models hold no decoders.
                XCTAssertFalse(try GesSchemaGenerator.generateModels(set, roots: ["S"], options: GesSchemaGenerateOptions(language: language)).isEmpty)
            }
        }
    }

    func testTheValuesOfRecordDefaultsTakeNoTypeName() throws {
        // The values of the record defaults of :S are held by SDefaults, which the schema of that name would also be.
        let set = try GesSchemaSet(parsing: "schema :C as { a: :Number default 1 }\nschema :SDefaults as { b: :Boolean }\nschema :S as {\n  c: :C default [:]\n  d: :SDefaults\n}\n")
        for language in [GesSchemaLanguage.csharp, .swift] {
            XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["S"], options: GesSchemaGenerateOptions(language: language, values: true)) }, "generate.nameCollision")
            XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["S"], options: GesSchemaGenerateOptions(language: language, bindings: true)) }, "generate.nameCollision")
            XCTAssertTrue(try GesSchemaGenerator.generateModels(set, roots: ["S"], options: GesSchemaGenerateOptions(language: language)).contains("SDefaults"))
        }
    }

    func testNetworkTypesHideNoTopLevelType() throws {
        // A network nests its typed ends, their handler or event types and, in an end that publishes, Topic and Tick; each
        // would hide a root, a tag set or the network of its name for the code inside.
        func network(_ root: String, _ network: String, _ verb: String = "publishes") -> String {
            "wire schema :\(root) as {\n  x: :Number integer between 0 and 255\n}\nnetwork :\(network) as {\n  server \(verb) :\(root) reliable\n}\n"
        }

        for language in [GesSchemaLanguage.csharp, .swift] {
            for (root, name) in [("Client", "Game"), ("Server", "Game"), ("Topic", "Game"), ("Tick", "Game"), ("Chunk", "Client"), ("Chunk", "Server")] {
                XCTAssertEqual(code { _ = try generate(network(root, name), name, language) }, "generate.nameCollision", "\(root) in \(name)")
            }
            XCTAssertTrue(try generate(network("Topic", "Game", "sends"), "Game", language).contains("Game"))
            let handler = language == .swift ? "ServerEvent" : "IServerHandler"
            XCTAssertEqual(code { _ = try generate(network("Chunk", handler), handler, language) }, "generate.nameCollision")
        }
        XCTAssertTrue(try generate(network("ClientEvent", "Game"), "Game", .csharp).contains("ClientEvent"))
        XCTAssertTrue(try generate(network("IClientHandler", "Game"), "Game", .swift).contains("IClientHandler"))

        // C# forbids a member named like the network class: its hash, bound network, route constants and functions.
        for name in ["Hash", "Bound", "ServerPublishesChunk", "ServerPublishChunk"] {
            XCTAssertEqual(code { _ = try generate(network("Chunk", name), name, .csharp) }, "generate.nameCollision", name)
            XCTAssertTrue(try generate(network("Chunk", name), name, .swift).contains(name))
        }

        // The members of the network type must also differ from one another: a rate constant may not repeat a route constant.
        let rates =
            "wire schema :X as {\n  a: :Number integer between 0 and 255\n}\nwire schema :XEveryMicroseconds as {\n  a: :Number integer between 0 and 255\n}\n"
            + "network :Net as {\n  server publishes :X latest at most every 50ms\n  server publishes :XEveryMicroseconds latest\n}\n"
        for language in [GesSchemaLanguage.csharp, .swift] {
            XCTAssertEqual(code { _ = try generate(rates, "Net", language) }, "generate.nameCollision", "\(language)")
        }

        // Swift reserves Void, which the closures of the typed ends name.
        XCTAssertEqual(code { _ = try generate(network("Void", "Game"), "Game", .swift) }, "generate.nameCollision")
        XCTAssertTrue(try generate(network("Void", "Game"), "Game", .csharp).contains("Void"))
    }

    func testEveryEndOfANetworkWithPartyValuesSetsThem() throws {
        // No store has a rule, but resolvers read the party values too, so both typed ends set them; a client that sends
        // nothing still generates.
        let source =
            "schema :Secret as { name: :Text max 16 }\nhandle @Secret of :Secret with id :Text max 32\nwire schema :Note as { value: :Boolean }\n"
            + "network :Vault as {\n  party admin: :Boolean\n  server publishes :Note reliable\n  server owns @Secret\n}\n"
        let csharp = try generate(source, "Vault", .csharp)
        XCTAssertTrue(csharp.contains("public void SetParty(in Party party) => End.Connection.SetParty(party.ToGesValue());"))
        XCTAssertTrue(csharp.contains("public void SetParty(int client, in Party party) => End.SetParty(client, party.ToGesValue());"))
        let swift = try generate(source, "Vault", .swift)
        XCTAssertTrue(swift.contains("func setParty(_ party: Party) throws { try end.connection.setParty(party.toGesValue()) }"))
        XCTAssertTrue(swift.contains("func setParty(_ party: Party, client: Int) throws { try end.setParty(party.toGesValue(), client: client) }"))
        let typescript = try generate(source, "Vault", .typescript)
        XCTAssertFalse(typescript.contains("setParty"), "The TypeScript client sets no party values.")
        XCTAssertFalse(typescript.contains("__buffer"), "A client that sends nothing has no buffer.")
    }

    func testRouteDocumentationSpellsTheDeclaredRoute() throws {
        // A message set goes by its bare name, a schema with `:`, and a rate in the largest of s and ms that writes it exactly.
        let source =
            "wire schema :X as {\n  a: :Number integer between 0 and 255\n}\nwire schema :Y as {\n  a: :Boolean\n}\nwire messages Commands as (Go)\nmessage Go()\n"
            + "network :Net as {\n  client sends Commands reliable\n  server publishes :X latest at most every 1.5ms\n  server publishes :Y reliable at most every 2s\n}\n"
        for (language, open, close) in [(GesSchemaLanguage.csharp, "<c>", "</c>"), (.swift, "`", "`")] {
            let code = try generate(source, "Net", language)
            for route in ["client sends Commands reliable", "server publishes :X latest at most every 1.5ms", "server publishes :Y reliable at most every 2s"] {
                XCTAssertTrue(code.contains("/// The index of the route \(open)\(route)\(close)") || code.contains("/// <summary>The index of the route \(open)\(route)\(close)"), "\(language) \(route)")
            }
            XCTAssertFalse(code.contains(" :Commands"), "\(language)")
        }
    }

    func testCaseFieldsOfTypedEndsStayDistinct() throws {
        // Message-set roots Foo_Bar with Baz and Foo with Bar_Baz would share one case field if its parts joined with one `_`.
        let source = "wire messages Foo_Bar as (Baz, Qux)\nwire messages Foo as (Bar_Baz, Qux)\nmessage Baz()\nmessage Qux()\nmessage Bar_Baz()\n\nnetwork :Net as {\n  client sends Foo_Bar reliable\n  client sends Foo reliable\n}\n"
        let code = try generate(source, "Net", .csharp)
        XCTAssertTrue(code.contains("__case_foo_Bar__Baz"))
        XCTAssertTrue(code.contains("__case_foo__Bar_Baz"))
    }

    func testModelsNeedTheirOwnNamespaceAndWireName() throws {
        let set = try GesSchemaSet(parsing: "wire model packed schema :Cell as { a: :Boolean }\nwire schema :CellWire as { b: :Boolean }\nwire model schema :Grid as { c: :List(:Cell) max 4 }\n")
        let roots = ["Cell", "Grid"]

        func wire(_ language: GesSchemaLanguage, _ namespace: String, _ models: String, _ more: [String] = []) -> String {
            code { try GesSchemaGenerator.generate(set, roots: roots + more, parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: language, namespace: namespace, models: models)) }
        }

        for language in [GesSchemaLanguage.csharp, .swift] {
            // Wire records and models of one schema share its name, so they need different namespaces.
            XCTAssertEqual(wire(language, "", ""), "generate.nameCollision")
            XCTAssertEqual(wire(language, "Game.Shared", "Game.Shared"), "generate.nameCollision")
            // The wire members of the shared packed root Cell take the name CellWire.
            XCTAssertEqual(wire(language, "Wire", "", ["CellWire"]), "generate.nameCollision")
            XCTAssertEqual(wire(language, "Wire", ""), "")
        }
        // Swift namespace components are enums: wire code extends those it shares with the models' namespace.
        let extended = try GesSchemaGenerator.generate(set, roots: roots, parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift, namespace: "Game.Wire", models: "Game.Model"))
        XCTAssertTrue(extended.contains("extension Game {\n    /// The namespace `Wire` of generated schema types.\n    public enum Wire {"))
        XCTAssertEqual(wire(.csharp, "Game.Wire", "Game.Model"), "")
        let panels = try GesSchemaGenerator.generateModels(set, roots: ["Grid"], options: GesSchemaGenerateOptions(language: .swift, namespace: "Game.Panels", extendNamespace: "Game"))
        XCTAssertTrue(panels.contains("extension Game {\n    /// The namespace `Panels` of generated model types.\n    public enum Panels {"))
        // A namespace that starts in the global one of the other side must not take the name of a type there.
        XCTAssertEqual(wire(.swift, "Grid.Wire", ""), "generate.nameCollision")
        XCTAssertEqual(wire(.csharp, "", "Grid.Model"), "generate.nameCollision")
        // Nor where one namespace continues the other: models in Game hold Grid, so wire code cannot live in Game.Grid.
        XCTAssertEqual(wire(.swift, "Game.Grid", "Game"), "generate.nameCollision")
        // Wire code in the whole namespace that the models' one begins with extends it with one brace for every one it opens.
        let whole = try GesSchemaGenerator.generate(set, roots: roots, parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift, namespace: "Game", models: "Game.Model"))
        XCTAssertTrue(whole.contains("\nextension Game {\n"))
        XCTAssertEqual(whole.filter { $0 == "{" }.count, whole.filter { $0 == "}" }.count)
        // C# merges namespaces, so extending them is a usage error there.
        XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["Grid"], options: GesSchemaGenerateOptions(language: .csharp, namespace: "Game.Panels", extendNamespace: "Game")) }, "generate.usage")
        // A one-part namespace can be extended as a whole, and only a leading part of the namespace can be extended.
        let single = try GesSchemaGenerator.generateModels(set, roots: ["Grid"], options: GesSchemaGenerateOptions(language: .swift, namespace: "Game", extendNamespace: "Game"))
        XCTAssertTrue(single.contains("\nextension Game {\n"))
        XCTAssertEqual(single.filter { $0 == "{" }.count, single.filter { $0 == "}" }.count)
        XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["Grid"], options: GesSchemaGenerateOptions(language: .swift, namespace: "Game.Panels", extendNamespace: "Panels")) }, "generate.usage")
        // A type of the model group that the wire code converts to counts, since the models' namespace holds it: models in Game
        // hold Report, so wire code cannot live in Game.Report. A type of another group lives where its own generation puts it.
        let report = GesSchemaGenerateOptions(language: .swift, namespace: "Game.Report", models: "Game")
        let sameGroup = try GesSchemaSet(parsing: "wire model schema :Grid as { a: :Boolean }\nmodel schema :Report as { b: :Boolean }\n")
        XCTAssertEqual(code { try GesSchemaGenerator.generate(sameGroup, roots: ["Grid"], parameters: GesSchemaParameters(), options: report) }, "generate.nameCollision")
        let other = try GesSchemaSet(parsing: "wire model schema :Grid as { a: :Boolean }\nmodel(hud) schema :Report as { b: :Boolean }\n")
        XCTAssertTrue(try GesSchemaGenerator.generate(other, roots: ["Grid"], parameters: GesSchemaParameters(), options: report).contains("enum Report"))
        // The wire namespace holds the `<Name>Wire` members of packed roots, which a models' namespace continuing it cannot name.
        XCTAssertEqual(wire(.swift, "Game", "Game.CellWire"), "generate.nameCollision")
        // Swift wire code names model types through the models' namespace and its conversions name the wire namespace. Inside
        // the wire namespace a wire type hides the models' first component, inside a record its nested types, inside a model
        // the model's nested types hide the wire's, and a lowercase component is hidden by members; the first component of a
        // namespace must not hide a Swift type either. C# qualifies with global:: and is not affected.
        let hiding = try GesSchemaSet(parsing: "wire(w) model(m) packed schema :Cell as { level: :Number integer between 0 and 9 }\nwire(w) schema :Model as { cell: :Cell }\nwire(w) schema :Holder as { cell: :Cell\n  model: :Flags(#a, #b) }\n")
        let converted = try GesSchemaSet(parsing: "wire(w) model(m) schema :Model as { a: :Boolean }\nwire(w) model(m) schema :Holder as { net: :Flags(#a, #b) }\n")
        let rejected: [(GesSchemaSet, [String], String, String, String, String)] = [
            (hiding, ["Cell", "Model"], "Wire", "Model", "generate.nameCollision", "The wire type 'Model' hides"),
            (hiding, ["Cell", "Holder"], "Wire", "ModelFlags", "generate.nameCollision", "hides the namespace 'ModelFlags'"),
            (converted, ["Holder"], "NetFlags", "Game", "generate.nameCollision", "hides the wire namespace"),
            (set, roots, "Wire", "Swift.Models", "generate.nameCollision", "the name of a Swift type"),
            (set, roots, "Wire", "model", "generate.invalidNamespace", "lowercase"),
            (set, roots, "wire", "Model", "generate.invalidNamespace", "lowercase"),
        ]
        for (rejectedSet, rejectedRoots, space, modelSpace, expected, message) in rejected {
            do {
                _ = try GesSchemaGenerator.generate(rejectedSet, roots: rejectedRoots, parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift, namespace: space, models: modelSpace))
                XCTFail("\(space) \(modelSpace) is accepted.")
            } catch let error as GesGeneratorError {
                XCTAssertEqual(error.code, expected, space + " " + modelSpace)
                XCTAssertTrue(error.message.contains(message), error.message)
            }
        }
        let csharp = try GesSchemaGenerator.generate(hiding, roots: ["Cell", "Model"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .csharp, namespace: "Wire", models: "Model"))
        XCTAssertTrue(csharp.contains("global::Model.Cell"))
        XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["Grid"], options: GesSchemaGenerateOptions(language: .swift, namespace: "String")) }, "generate.nameCollision")
        // Accepted: a later wire component, which the code extending the full namespace does not see; the first component only;
        // a wire type named like the models' namespace where only file-scope conversions or nothing names it; model types of
        // an enclosing namespace, which the extension of the full namespace does not see either; and namespaces whose names
        // only resemble those reserved for types.
        let accepted: [(GesSchemaSet, [String], String, String)] = [
            (hiding, ["Cell"], "Wire.Model", "Model"),
            (hiding, ["Cell", "Model"], "Wire", "Game.Model"),
            (converted, ["Model"], "Wire", "Model"),
            (try GesSchemaSet(parsing: "wire(w) schema :Model as { a: :Boolean }\n"), ["Model"], "Wire", "Model"),
            (set, roots, "Game", "Game.Cell"),
            (set, roots, "Cell.Net", "Cell"),
            (set, roots, "Wire", "GesModels"),
        ]
        for (acceptedSet, acceptedRoots, space, modelSpace) in accepted {
            _ = try GesSchemaGenerator.generate(acceptedSet, roots: acceptedRoots, parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift, namespace: space, models: modelSpace))
        }
        // Wire generation also extends only a leading part, and the larger of that part and the one shared with the models.
        XCTAssertEqual(code { try GesSchemaGenerator.generate(set, roots: roots, parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift, namespace: "Game.Wire", extendNamespace: "Wire")) }, "generate.usage")
        let deeper = try GesSchemaGenerator.generate(set, roots: roots, parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift, namespace: "Game.Wire.Packed", models: "Game.Model", extendNamespace: "Game.Wire"))
        XCTAssertTrue(deeper.contains("\nextension Game.Wire {\n"))
        // Models that read documents extend the namespace too.
        let documents = try GesSchemaGenerator.generateModels(set, roots: ["Grid"], options: GesSchemaGenerateOptions(language: .swift, namespace: "Game.Panels", documents: true, extendNamespace: "Game"))
        XCTAssertTrue(documents.contains("extension Game {\n    /// The namespace `Panels` of generated model types.\n    public enum Panels {"))
        // An invalid namespace reports itself first.
        XCTAssertEqual(wire(.swift, ".Wire", ".Wire"), "generate.invalidNamespace")
    }

    func testTheDocumentTypeTakesNoGeneratedName() throws {
        // In a namespace the reading type is Document, which a model root of that name would also be.
        let set = try GesSchemaSet(parsing: "schema :Document as { a: :Boolean }\n")
        XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["Document"], options: GesSchemaGenerateOptions(language: .swift, namespace: "Units", documents: true)) }, "generate.nameCollision")
        XCTAssertTrue(try GesSchemaGenerator.generateModels(set, roots: ["Document"], options: GesSchemaGenerateOptions(language: .swift, documents: true)).contains("enum ModelDocument"))
    }

    private func code<Result>(_ body: () throws -> Result) -> String {
        do {
            _ = try body()
            return ""
        } catch let error as GesGeneratorError {
            return error.code
        } catch {
            return "\(error)"
        }
    }

    func testNamesFollowTheLanguage() throws {
        let source = "schema :S as {\n  default: :Boolean\n  state: :Tag(#idle, #in)\n}\n"
        let csharp = try generate(source, "S", .csharp, "Game.Net")
        XCTAssertTrue(csharp.contains("namespace Game.Net\n{"))
        XCTAssertTrue(csharp.contains("public bool Default;"))
        XCTAssertTrue(csharp.contains("public StateTag State;"))
        XCTAssertTrue(csharp.contains("            In,\n"))
        let swift = try generate(source, "S", .swift, "Game.Net")
        XCTAssertTrue(swift.contains("public enum Game {\n    /// The namespace `Net` of generated schema types.\n    public enum Net {"))
        XCTAssertTrue(swift.contains("public var `default`: Bool = false"))
        XCTAssertTrue(swift.contains("case `in`"))
        XCTAssertTrue(swift.contains("public struct S: Sendable {"))
    }

    func testPackedRootsReserveTheirWireMembers() throws {
        // Wire code that declares a packed root extends its type with the wire members, which its fields must not take.
        let root = "packed schema :P as {\n  encoded: :Boolean\n}\n"
        XCTAssertEqual(code { try generate(root, "P", .swift) }, "generate.nameCollision")
        XCTAssertTrue(try generate(root, "P", .csharp).contains("public bool Encoded"))
        XCTAssertEqual(code { try generate("packed schema :P as {\n  toBytes: :Boolean\n}\n", "P", .csharp) }, "generate.nameCollision")
        // A packed type that only a field holds gets no wire members.
        XCTAssertTrue(try generate(root + "schema :S as {\n  p: :P\n}\n", "S", .swift).contains("public var encoded: Bool {"))
        // A packed schema without fields has keys without a raw type, which Swift requires of an enum without cases.
        XCTAssertTrue(try generate("packed schema :E as {\n}\n", "E", .swift).contains("private enum __CodingKeys: Swift.CodingKey {\n"))
    }

    func testModelsBoundedByParametersDescribeTheirNames() throws {
        // A parameter's name may hold an e, which a canonical decimal also holds.
        let set = try GesSchemaSet(parsing: "parameter worldHeight: :Quantity(m)\nmodel schema :Spot as { y: :Quantity(m) between 0m and worldHeight step 1cm }\n")
        for language in [GesSchemaLanguage.csharp, .swift] {
            XCTAssertTrue(try GesSchemaGenerator.generateModels(set, roots: ["Spot"], options: GesSchemaGenerateOptions(language: language)).contains("worldHeight"))
        }
    }

    func testLentFieldsKeepOneNameInTheirInterfaceAndEveryTypeTakingThem() throws {
        // A field named like the lending schema, or like a schema that takes it, is renamed alike everywhere it is lent.
        let lent = [
            ("abstract schema :Base as { base: :Number }\nmodel schema :Child as {\n  with :Base\n  b: :Boolean\n}\n", "BaseValue", "baseValue"),
            ("abstract schema :Base as { child: :Number }\nmodel schema :Child as {\n  with :Base\n  b: :Boolean\n}\n", "ChildValue", "childValue"),
        ]
        for (source, csharp, swift) in lent {
            let set = try GesSchemaSet(parsing: source)
            let roots = GesSchemaGenerator.modelRoots(set, group: "default")
            var code = try GesSchemaGenerator.generateModels(set, roots: roots, options: GesSchemaGenerateOptions(language: .csharp))
            XCTAssertTrue(code.contains("double \(csharp) { get; }"))
            XCTAssertTrue(code.contains("public double \(csharp) { get; set; }"))
            code = try GesSchemaGenerator.generateModels(set, roots: roots, options: GesSchemaGenerateOptions(language: .swift))
            XCTAssertTrue(code.contains("var \(swift): Double { get }"))
            XCTAssertTrue(code.contains("public var \(swift): Double"))
        }
    }

    func testCSharpModelMembersDoNotTakeTheNameOfTheirType() throws {
        // C# rejects a member named like its type: a record FromGesValue with values, and a document class Value or FromDocument
        // beside the document type's members. Swift takes all of them.
        let cases: [(String, Bool, Bool)] = [
            ("model schema :FromGesValue as { a: :Boolean }\n", true, false),
            ("model schema :Value as { a: :Boolean }\n", false, true),
            ("model schema :FromDocument as { a: :Boolean }\n", false, true),
        ]
        for (source, values, documents) in cases {
            let set = try GesSchemaSet(parsing: source)
            let roots = GesSchemaGenerator.modelRoots(set, group: "default")
            XCTAssertEqual(
                code { try GesSchemaGenerator.generateModels(set, roots: roots, options: GesSchemaGenerateOptions(language: .csharp, values: values, documents: documents)) },
                "generate.nameCollision",
                source
            )
            _ = try GesSchemaGenerator.generateModels(set, roots: roots, options: GesSchemaGenerateOptions(language: .swift, values: values, documents: documents))
        }
    }

    func testCollidingNamesAreRejected() throws {
        XCTAssertEqual(code { try generate("schema :S as {\n  write: :Boolean\n}\n", "S", .csharp) }, "generate.nameCollision")
        XCTAssertEqual(code { try generate("schema :S as {\n  write: :Boolean\n}\n", "S", .swift) }, "generate.nameCollision")
        XCTAssertTrue(try generate("schema :S as {\n  s: :Boolean\n}\n", "S", .csharp).contains("public bool SValue;"))
        XCTAssertEqual(code { try generate("schema :S as {\n  s: :Boolean\n  sValue: :Boolean\n}\n", "S", .csharp) }, "generate.nameCollision")
        XCTAssertEqual(code { try generate("schema :S as {\n  quantize: :Boolean\n}\n", "S", .swift) }, "generate.nameCollision")
        XCTAssertEqual(code { try generate("schema :S as {\n  state: :Tag(#a)\n  stateTag: :Boolean\n}\n", "S", .csharp) }, "generate.nameCollision")
        XCTAssertEqual(code { try generate("schema :S as {\n  heat: :Boolean optional\n  hasHeat: :Boolean\n}\n", "S", .swift) }, "generate.nameCollision")
        XCTAssertEqual(code { try generate("schema :S as {\n  mode: :Flags(#rawValue, #other)\n}\n", "S", .swift) }, "generate.nameCollision")
        let keywords = try GesSchemaSet(parsing: "model schema :S as {\n  default: :Text\n  in: :Boolean\n  var: :Boolean\n}\n")
        let model = try GesSchemaGenerator.generateModels(
            keywords,
            roots: GesSchemaGenerator.modelRoots(keywords, group: "default"),
            options: GesSchemaGenerateOptions(language: .swift, values: true, bindings: true)
        )
        XCTAssertTrue(model.contains("init(default: String, in: Bool, `var`: Bool)"))
        XCTAssertTrue(model.contains("S(default: field0, in: field1, var: field2)"))
        XCTAssertTrue(try generate("schema :S as {\n  mode: :Flags(#rawValue, #other)\n}\n", "S", .csharp).contains("RawValue = 1UL << 0,"))
        XCTAssertTrue(try generate("schema :S as {\n  s: :Boolean\n}\n", "S", .swift).contains("public var sValue: Bool = false"))
    }

    func testInvalidNamespacesAreRejected() {
        XCTAssertEqual(code { try generate("schema :S as {\n  a: :Boolean\n}\n", "S", .csharp, "Game..Net") }, "generate.invalidNamespace")
        XCTAssertEqual(code { try generate("schema :S as {\n  a: :Boolean\n}\n", "S", .csharp, "class") }, "generate.invalidNamespace")
        XCTAssertEqual(code { try generate("schema :S as {\n  a: :Boolean\n}\n", "S", .swift, "1Wire") }, "generate.invalidNamespace")
    }

    func testStorageMakesClassesAndMessagesGetTagsAndSets() throws {
        let source =
            "schema :Cell as {\n  x: :Boolean\n}\nschema :S as {\n  name: :Text max 4\n  cells: :List(:Cell) max 2\n  words: :List(:Text max 2) max 2\n  heat: :Number optional\n}\n"
            + "message Hit(target: :Number integer between 0 and 9) tags (#critical)\nmessage Miss()\nmessages Events as (Hit, Miss)\n"
        let set = try GesSchemaSet(parsing: source)
        let csharp = try GesSchemaGenerator.generate(set, roots: ["S", "Events"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions())
        XCTAssertTrue(csharp.contains("public sealed partial class S"))
        XCTAssertTrue(csharp.contains("public partial struct Cell"))
        XCTAssertTrue(csharp.contains("public List<Cell> Cells = new List<Cell>();"))
        XCTAssertTrue(csharp.contains("public sealed partial class WordsItem"))
        XCTAssertTrue(csharp.contains("public ReadOnlySpan<byte> NameUtf8"))
        XCTAssertTrue(csharp.contains("public double? HeatOptional"))
        XCTAssertTrue(csharp.contains("public bool Critical;"))
        XCTAssertTrue(csharp.contains("public partial struct Events"))
        XCTAssertTrue(csharp.contains("public Member Selected;"))
        let swift = try GesSchemaGenerator.generate(set, roots: ["S", "Events"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift))
        XCTAssertTrue(swift.contains("public final class S {"))
        XCTAssertTrue(swift.contains("public var cells: [Cell] = []"))
        XCTAssertTrue(swift.contains("public var nameUTF8: [UInt8] = []"))
        XCTAssertTrue(swift.contains("public var heatOptional: Double? {"))
        XCTAssertTrue(swift.contains("public var critical = false"))
        XCTAssertTrue(swift.contains("public var selected: Member = .hit"))
        XCTAssertEqual(code { try generate("schema :S as {\n  name: :Text max 4\n  nameUtf8: :Boolean\n}\n", "S", .csharp) }, "generate.nameCollision")
        XCTAssertEqual(code { try generate("message M(critical: :Boolean) tags (#critical)\n", "M", .swift) }, "generate.nameCollision")
    }

    // Only a private name of a declared field holds `_` after its leading two, behind the field's name, which holds none. So no
    // field name gives a name that the generator itself uses.
    func testPrivateNamesOfFieldsNeverMeetInternalOnes() throws {
        let source =
            "schema :S as {\n  first: :Text max 4\n  second: :List(:Item) max 2\n  third: :Number integer\n  fourth: :Number computed by third * 2 + 1\n"
            + "  fifth: :Number computed by third + second[:sum item => item.value]\n}\nschema :Item as {\n  id: :Text max 4 key\n  value: :Number integer\n}\n"
        let fields: Set<String> = ["first", "second", "third", "fourth", "fifth", "id", "value"]
        for language in [GesSchemaLanguage.csharp, .swift, .typescript] {
            let set = try GesSchemaSet(parsing: source)
            let code = try GesSchemaGenerator.generate(set, roots: ["S"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: language))
            var derived = 0
            for word in code.split(whereSeparator: { !($0.isASCII && ($0.isLetter || $0.isNumber || $0 == "_")) }) where word.hasPrefix("__") {
                let rest = word.dropFirst(2)
                let name = rest.prefix { $0 != "_" }
                let declared = fields.contains(name.prefix(1).lowercased() + name.dropFirst())
                let marked = name.count < rest.count
                if marked { derived += 1 }
                if language != .typescript || declared { XCTAssertEqual(declared, marked, "\(language): \(word)") }
            }
            XCTAssertGreaterThan(derived, 0, "\(language)")
        }
    }

    func testSchemasGetDeltasWithKeyedLists() throws {
        let source =
            "schema :Item as {\n  id: :Number integer between 0 and 9 key\n}\nschema :S as {\n  x: :Number integer between 0 and 9 delta within 2\n  name: :Text max 4\n}\n"
            + "schema :K as {\n  items: :List(:Item) max 2\n}\nmessage M(a: :Boolean)\n"
        let set = try GesSchemaSet(parsing: source)
        let csharp = try GesSchemaGenerator.generate(set, roots: ["S", "K", "M"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions())
        XCTAssertTrue(csharp.contains("public int WriteDelta(S baseline, Span<byte> buffer)"))
        XCTAssertTrue(csharp.contains("public void CopyFrom(S other)"))
        XCTAssertTrue(csharp.contains("public bool WireEquals(S other)"))
        XCTAssertTrue(csharp.contains("GesWireRules.WriteDeltaRange(ref writer"))
        XCTAssertTrue(csharp.contains("public int WriteDelta(K baseline, Span<byte> buffer)"))
        XCTAssertTrue(csharp.contains("private bool __WriteKeyed0(K baseline, ref GesBitWriter writer, string[] paths, int at)"))
        XCTAssertTrue(csharp.contains("internal readonly ulong __KeyOrder(string[] paths, int at) => __Wire0(Id, paths, at);"))
        XCTAssertTrue(csharp.contains("var order = global::Item.__ReadKeyOrder(ref reader, paths, at + 2);"))
        XCTAssertFalse(csharp.contains("WriteDelta(in M baseline"))
        let spaced = try GesSchemaGenerator.generate(set, roots: ["K"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(namespace: "Game.Net"))
        XCTAssertTrue(spaced.contains("global::Game.Net.Item.__ReadKeyOrder("))
        let swift = try GesSchemaGenerator.generate(set, roots: ["S", "K", "M"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift))
        XCTAssertTrue(swift.contains("public func writeDelta(against baseline: S, into buffer: UnsafeMutableRawBufferPointer) throws(GesWireError) -> Int {"))
        XCTAssertTrue(swift.contains("public func copy(from other: S) {"))
        XCTAssertTrue(swift.contains("public func quantize() throws(GesWireError) {"))
        XCTAssertTrue(swift.contains("public func writeDelta(against baseline: K, into buffer: UnsafeMutableRawBufferPointer) throws(GesWireError) -> Int {"))
        XCTAssertTrue(swift.contains("let order = try Item.__readKeyOrder(&reader, paths, at + 2)"))
    }

    func testTextKeysCompareByTheirBytes() throws {
        let source =
            "schema :Item as {\n  name: :Text max 7 key\n}\nschema :Unit as {\n  name: :Tag max 7 key\n}\n"
            + "schema :K as {\n  items: :List(:Item) max 4\n}\n"
        let set = try GesSchemaSet(parsing: source)
        let csharp = try GesSchemaGenerator.generate(set, roots: ["K", "Unit"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions())
        XCTAssertTrue(csharp.contains("internal ReadOnlySpan<byte> __Key(string[] paths, int at)"))
        XCTAssertTrue(csharp.contains("public static string ReadKey(ReadOnlySpan<byte> data)"))
        XCTAssertTrue(csharp.contains("if (position > 0 && order.SequenceCompareTo(previous) <= 0) return false;"))
        XCTAssertTrue(csharp.contains("var keyCount = global::Item.__ReadKey(ref reader, ref __keyA0, paths, at + 2);"))
        XCTAssertTrue(csharp.contains("if (!key.SequenceEqual(baseline.__Key(paths, at))) throw new GesWireException(GesWireException.KeyMismatch, paths[0]);"))
        XCTAssertTrue(csharp.contains("if (!GesWireRules.IsTagName(text)) throw new GesWireException(GesWireException.InvalidTag, paths[at + 0]);"))
        XCTAssertFalse(csharp.contains("__KeyOrder"))
        let swift = try GesSchemaGenerator.generate(set, roots: ["K", "Unit"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift))
        XCTAssertTrue(swift.contains("static func __compareKeys(_ a: [UInt8], _ b: [UInt8]) -> Int {"))
        XCTAssertTrue(swift.contains("public static func readKey(from data: UnsafeRawBufferPointer) throws(GesWireError) -> String {"))
        XCTAssertTrue(swift.contains("if item > 0 && Item.__compareKeys(self.__keyA0, self.__keyB0) <= 0 {"))
        XCTAssertTrue(swift.contains("@exclusivity(unchecked) private var __keyA0: [UInt8] = []"))
        XCTAssertFalse(swift.contains("__keyOrder"))
    }

    func testValuesEmbedTheSourcesAndParameters() throws {
        let source = "parameter p: :Percentage\nparameter w: :Quantity(°)\nschema :S as {\n  a: :Percentage between 0% and p step 1%\n  b: :Quantity(°) between 0° and w\n}\nmessage M(a: :Boolean)\n"
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "dir/s.gess", text: source)])
        let parameters = GesSchemaParameters()
        try parameters.with("p", literal: "50%")
        try parameters.with("w", literal: "90°")
        let csharp = try GesSchemaGenerator.generate(set, roots: ["S", "M"], parameters: parameters, options: GesSchemaGenerateOptions(values: true))
        XCTAssertTrue(csharp.contains("public readonly global::GameEventScript.Runtime.Values.GesValue ToGesValue()"))
        XCTAssertTrue(csharp.contains("public void ReadMessage(GameEventScriptMessage message)"))
        XCTAssertTrue(csharp.contains("new GesSchemaSource(\"s.gess\", string.Join(\"\\n\", new[]"))
        XCTAssertTrue(csharp.contains("\"parameter w: :Quantity(\\u00B0)\","))
        XCTAssertTrue(csharp.contains(".With(\"p\", \"5e1%\").With(\"w\", \"9e1\\u00B0\")"))
        XCTAssertFalse(try GesSchemaGenerator.generate(set, roots: ["S"], parameters: parameters, options: GesSchemaGenerateOptions()).contains("ToGesValue"))
        let swift = try GesSchemaGenerator.generate(set, roots: ["S", "M"], parameters: parameters, options: GesSchemaGenerateOptions(language: .swift, values: true))
        XCTAssertTrue(swift.contains("public func toGesValue() throws -> GesValue {"))
        XCTAssertTrue(swift.contains("public mutating func read(message: GameEventScriptMessage) throws {"))
        XCTAssertTrue(swift.contains("try parameters.with(\"w\", literal: \"9e1\\u{B0}\")"))
        let storage = try GesSchemaSet(parsing: "schema :T as {\n  name: :Text max 4\n  flag: :Boolean\n}\n")
        let unchecked = try GesSchemaGenerator.generate(storage, roots: ["T"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift))
        XCTAssertTrue(unchecked.contains("@exclusivity(unchecked) public var flag: Bool = false"))
        XCTAssertTrue(unchecked.contains("@exclusivity(unchecked) public var nameUTF8: [UInt8] = []"))
        let checked = try GesSchemaGenerator.generate(storage, roots: ["T"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift, checkedExclusivity: true))
        XCTAssertFalse(checked.contains("@exclusivity"))
        XCTAssertFalse(try GesSchemaGenerator.generate(set, roots: ["S"], parameters: parameters, options: GesSchemaGenerateOptions(language: .swift)).contains("@exclusivity"))
        let collision = try GesSchemaSet(parsing: "schema :S as {\n  toGesValue: :Boolean\n}\n")
        XCTAssertEqual(code { try GesSchemaGenerator.generate(collision, roots: ["S"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(values: true)) }, "generate.nameCollision")
        XCTAssertEqual(code { try GesSchemaGenerator.generate(collision, roots: ["S"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: .swift, values: true)) }, "generate.nameCollision")
        // A model with `--values` also declares toStoredValue (C# ToStoredValue), plain or packed.
        for stored in ["schema :S as {\n  toStoredValue: :Boolean\n}\n", "packed schema :S as {\n  toStoredValue: :Boolean\n}\n"] {
            let set = try GesSchemaSet(parsing: stored)
            for language in [GesSchemaLanguage.csharp, .swift] {
                XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["S"], options: GesSchemaGenerateOptions(language: language, values: true)) }, "generate.nameCollision")
            }
        }
    }

    func testModelsReserveTheirMessageNameAndReader() throws {
        func generate(_ source: String, _ language: GesSchemaLanguage, values: Bool) throws -> String? {
            let set = try GesSchemaSet(parsing: source)
            do {
                _ = try GesSchemaGenerator.generateModels(set, roots: GesSchemaGenerator.modelRoots(set, group: "default"), options: GesSchemaGenerateOptions(language: language, values: values))
                return nil
            } catch let error as GesGeneratorError {
                return error.code
            }
        }

        let collision = "generate.nameCollision"
        // The model of a message and of a set with parameters, also without values: (source, the code in C#, the code in Swift).
        let messages: [(source: String, csharp: String?, swift: String?)] = [
            ("message M(messageName: :Boolean)\nmodel messages S as (M)\n", collision, collision),
            ("message M(modelReader: :Boolean)\nmodel messages S as (M)\n", collision, nil),
            ("message M()\nmodel messages S(messageName: :Boolean) as (M)\n", collision, collision),
            ("message M()\nmodel messages S(modelReader: :Boolean) as (M)\n", collision, nil),
            // A C# member cannot take the name of its type, but a set without parameters has neither member.
            ("message ModelReader()\nmodel messages S as (ModelReader)\n", collision, nil),
            ("message M()\nmodel messages MessageName as (M)\n", nil, nil),
        ]
        for (source, csharp, swift) in messages {
            XCTAssertEqual(try generate(source, .csharp, values: false), csharp, source)
            XCTAssertEqual(try generate(source, .swift, values: false), swift, source)
        }
        // The model of a schema has a reader with values only, plain or packed, and only in C#.
        for source in ["model schema :S as { modelReader: :Boolean }\n", "model packed schema :S as { modelReader: :Boolean }\n"] {
            XCTAssertEqual(try generate(source, .csharp, values: true), collision, source)
            XCTAssertNil(try generate(source, .csharp, values: false), source)
            XCTAssertNil(try generate(source, .swift, values: true), source)
        }
    }

    func testSharedTypesAreGeneratedOnce() throws {
        let source = "schema :Inner as {\n  a: :Boolean\n}\nschema :A as {\n  i: :Inner\n}\nschema :B as {\n  i: :Inner\n}\n"
        let text = try GesSchemaGenerator.generate(try GesSchemaSet(parsing: source), roots: ["A", "B"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions())
        XCTAssertEqual(text.components(separatedBy: "partial struct Inner").count, 2)
        XCTAssertTrue(text.contains("from the roots A, B."))
        XCTAssertTrue(text.contains("\"i.a\","))
    }

    func testSplitOutputPlacesEachDeclarationInTheFileOfItsDeclaration() throws {
        let set = try GesSchemaSet(sources: [
            GesSchemaSource(name: "maps/world.gess", text: "tags :Side as (#left, #right)\nschema :World as {\n  bot: :Bot\n  side: :Side\n}\n"),
            GesSchemaSource(name: "bots.gess", text: "schema :Bot as {\n  names: :List(:Text max 4) max 2\n}\n"),
        ])
        for language in [GesSchemaLanguage.csharp, .swift] {
            let fileExtension = language == .swift ? ".swift" : ".g.cs"
            var options = GesSchemaGenerateOptions(language: language, namespace: "Game.Wire", values: true, split: .schema)
            var files = try GesSchemaGenerator.generateFiles(set, roots: ["World"], parameters: GesSchemaParameters(), options: options)
            XCTAssertEqual(files.map(\.path), ["Game.Wire.Bot", "Game.Wire.Side", "Game.Wire.World", "_Game.Wire"].map { $0 + fileExtension } + [".ges-generated.json"])
            XCTAssertTrue(files[0].text.contains("NamesItem"))
            XCTAssertFalse(files[2].text.contains("NamesItem"))
            XCTAssertTrue(files[3].text.contains("__GesSchemas"))
            XCTAssertTrue(files[4].text.contains("\"split\": \"schema\""))
            XCTAssertTrue(files[4].text.contains("\"files\": [\n    \"Game.Wire.Bot\(fileExtension)"))
            options.split = .file
            files = try GesSchemaGenerator.generateFiles(set, roots: ["World"], parameters: GesSchemaParameters(), options: options)
            XCTAssertEqual(files.map(\.path), ["Game.Wire.bots" + fileExtension, "Game.Wire.world" + fileExtension, "_Game.Wire" + fileExtension, ".ges-generated.json"])
            XCTAssertTrue(files[1].text.contains("Side"))
        }
        let swift = try GesSchemaGenerator.generateFiles(
            set,
            roots: ["World"],
            parameters: GesSchemaParameters(),
            options: GesSchemaGenerateOptions(language: .swift, namespace: "Game.Wire", split: .schema)
        )
        XCTAssertTrue(swift[0].text.contains("extension Game.Wire {\n"))
        XCTAssertTrue(swift[3].text.contains("public enum Game {\n    /// The namespace `Wire` of generated schema types.\n    public enum Wire {}\n}\n"))
        XCTAssertFalse(swift[0].text.contains("from the root"))
    }

    func testSplitOutputPlacesAMessageSetInItsOwnFileBesideASchemaOfTheSameName() throws {
        let set = try GesSchemaSet(sources: [
            GesSchemaSource(name: "order.gess", text: "schema :Order as {\n  on: :Boolean\n}\n"),
            GesSchemaSource(name: "commands.gess", text: "message Go()\nmessages Order as (Go)\n"),
        ])
        for language in [GesSchemaLanguage.csharp, .swift] {
            let fileExtension = language == .swift ? ".swift" : ".g.cs"
            let options = GesSchemaGenerateOptions(language: language, namespace: "Game.Wire", split: .file)
            let files = try GesSchemaGenerator.generateFiles(set, roots: ["Order()"], parameters: GesSchemaParameters(), options: options)
            XCTAssertEqual(files.first?.path, "Game.Wire.commands" + fileExtension)
            XCTAssertFalse(files.contains { $0.path.contains("order") })
        }
    }

    func testSplitOutputPlacesAHandleTypeInTheFileOfItsDeclaration() throws {
        let set = try GesSchemaSet(sources: [
            GesSchemaSource(name: "states.gess", text: "schema :Composition as { name: :Text max 4 }\n"),
            GesSchemaSource(name: "handles.gess", text: "handle @Unit of :Composition with id :Text max 4 versioned by hash(#ges)\n"),
            GesSchemaSource(name: "commands.gess", text: "model schema :Move as { unit: @Unit, units: :List(@Unit~) max 2 }\n"),
        ])
        for language in [GesSchemaLanguage.csharp, .swift] {
            let fileExtension = language == .swift ? ".swift" : ".g.cs"
            var options = GesSchemaGenerateOptions(language: language, namespace: "Game.Net", split: .file)
            // Swift wire code declares its namespace enums in the shared file.
            let shared = language == .swift ? ["_Game.Net" + fileExtension] : []
            let wire = try GesSchemaGenerator.generateFiles(set, roots: ["Move"], parameters: GesSchemaParameters(), options: options)
            XCTAssertEqual(wire.map(\.path), ["Game.Net.commands" + fileExtension, "Game.Net.handles" + fileExtension] + shared + [".ges-generated.json"])
            XCTAssertTrue(wire[1].text.contains(" UnitHandle"))
            XCTAssertFalse(wire[0].text.contains("struct UnitHandle"))
            let models = try GesSchemaGenerator.generateModelFiles(set, roots: ["Move"], options: options)
            XCTAssertEqual(models.map(\.path), ["Game.Net.commands", "Game.Net.handles", "_Game.Net"].map { $0 + fileExtension } + [".ges-generated.json"])
            XCTAssertTrue(models[1].text.contains(" UnitHandle"))
            options.split = .schema
            let wireBySchema = try GesSchemaGenerator.generateFiles(set, roots: ["Move"], parameters: GesSchemaParameters(), options: options)
            XCTAssertEqual(wireBySchema.map(\.path), ["Game.Net.Move" + fileExtension, "Game.Net.UnitHandle" + fileExtension] + shared + [".ges-generated.json"])
            let modelsBySchema = try GesSchemaGenerator.generateModelFiles(set, roots: ["Move"], options: options)
            XCTAssertEqual(modelsBySchema.map(\.path), ["Game.Net.Move", "Game.Net.UnitHandle", "_Game.Net"].map { $0 + fileExtension } + [".ges-generated.json"])
        }
    }

    func testHandlesWithAPartCheckTheirFormOnlyWithAVersion() throws {
        // `@Log:3/7` reads as attached, so a keyed handle with a part but without a version must still convert.
        let set = try GesSchemaSet(sources: [
            GesSchemaSource(
                name: "handles.gess",
                text: "schema :Note as { text: :Text max 16 }\nhandle @Drone with id :Number integer between 0 and 9 versioned by revision\n"
                    + "handle @Log of :Note keyed by @Drone with part :Number integer between 0 and 9 versioned by revision\n"
                    + "handle @Slot of :Note attached to @Drone with part :Number integer between 0 and 9\nmodel schema :Move as { log: @Log~, slot: @Slot~ }\n"
            )
        ])
        let csharp = try GesSchemaGenerator.generateModels(set, roots: ["Move"], options: GesSchemaGenerateOptions(language: .csharp))
        XCTAssertTrue(csharp.contains("|| !handle.HasPart || (handle.HasVersion && !handle.IsKeyed)) return false;"))
        XCTAssertTrue(csharp.contains("|| !handle.HasPart || (handle.HasVersion && handle.IsKeyed)) return false;"))
        let swift = try GesSchemaGenerator.generateModels(set, roots: ["Move"], options: GesSchemaGenerateOptions(language: .swift))
        XCTAssertTrue(swift.contains(", handle.hasPart, !handle.hasVersion || handle.isKeyed else { return nil }"))
        XCTAssertTrue(swift.contains(", handle.hasPart, !handle.hasVersion || !handle.isKeyed else { return nil }"))
    }

    func testSplitOutputPlacesAStoreInTheFileOfItsHandleType() throws {
        // The store type has no declaration of its own; it goes with the handle type, as <Name>Handle does.
        let set = try GesSchemaSet(sources: [
            GesSchemaSource(name: "states.gess", text: "model(data) schema :Unit as { name: :Text max 64 }\n"),
            GesSchemaSource(name: "handles.gess", text: "handle @Unit of :Unit with id :Text max 64 versioned by hash(#ges)\n"),
        ])
        let single = try GesSchemaSet(sources: [
            GesSchemaSource(
                name: "units.gess",
                text: "handle @Unit of :Unit with id :Text max 64 versioned by hash(#ges)\nmodel(data) schema :Unit as { name: :Text max 64 }\n"
            )
        ])
        for language in [GesSchemaLanguage.csharp, .swift] {
            let fileExtension = language == .swift ? ".swift" : ".g.cs"
            var options = GesSchemaGenerateOptions(language: language, namespace: "Game.Data", split: .file)
            options.stores = true
            let files = try GesSchemaGenerator.generateModelFiles(set, roots: GesSchemaGenerator.modelRoots(set, group: "data"), options: options)
            let handles = try XCTUnwrap(files.first { $0.path == "Game.Data.handles" + fileExtension })
            XCTAssertTrue(handles.text.contains("UnitStore"))
            XCTAssertTrue(handles.text.contains(" UnitHandle"))
            XCTAssertFalse(try XCTUnwrap(files.first { $0.path == "Game.Data.states" + fileExtension }).text.contains("UnitStore"))
            let one = try GesSchemaGenerator.generateModelFiles(single, roots: GesSchemaGenerator.modelRoots(single, group: "data"), options: options)
            XCTAssertTrue(try XCTUnwrap(one.first { $0.path == "Game.Data.units" + fileExtension }).text.contains("UnitStore"))
            options.split = .schema
            let bySchema = try GesSchemaGenerator.generateModelFiles(set, roots: GesSchemaGenerator.modelRoots(set, group: "data"), options: options)
            XCTAssertTrue(bySchema.contains { $0.path == "Game.Data.UnitStore" + fileExtension })
        }
    }

    func testHandleFieldsReachTheirHandleTypesButNotTheirStates() throws {
        let set = try GesSchemaSet(
            parsing: "schema :Composition as { name: :Text max 4 }\nschema :Source as { text: :Text }\n"
                + "handle @Unit of :Composition with id :Text max 4 versioned by hash(#ges)\n"
                + "handle @Repository of :Source with id :Text max 4 versioned by hash(#sha1)\n"
                + "handle @UnitFile of :Composition attached to @Repository with part :Text max 8\n"
                + "model schema :Move as { unit: @Unit~, parts: :List(@Unit) max 2, file: @UnitFile~ | :Nothing }\n"
                + "model schema :Stock as { move: :Move, unit: :Composition }\n"
        )
        for language in [GesSchemaLanguage.csharp, .swift] {
            let fileExtension = language == .swift ? ".swift" : ".g.cs"
            let options = GesSchemaGenerateOptions(language: language, namespace: "Game.Net", split: .schema)

            func types(_ roots: [String]) throws -> [String] {
                try GesSchemaGenerator.generateModelFiles(set, roots: roots, options: options).map { $0.path.hasSuffix(fileExtension) ? String($0.path.dropLast(fileExtension.count)) : $0.path }
            }

            // An attached type brings its root's handle type, which it holds, and neither handle brings its state.
            XCTAssertEqual(try types(["Move"]), ["Game.Net.Move", "Game.Net.RepositoryHandle", "Game.Net.UnitFileHandle", "Game.Net.UnitHandle", "_Game.Net", ".ges-generated.json"])
            // A state that a root reaches otherwise is a model type; a state of no reached field stays out.
            XCTAssertEqual(
                try types(["Stock"]),
                ["Game.Net.Composition", "Game.Net.Move", "Game.Net.RepositoryHandle", "Game.Net.Stock", "Game.Net.UnitFileHandle", "Game.Net.UnitHandle", "_Game.Net", ".ges-generated.json"]
            )
        }
    }

    func testSplitOutputRejectsMismatchedRequestsAndCollidingFileNames() throws {
        let set = try GesSchemaSet(parsing: "schema :S as {\n  on: :Boolean\n}\n")
        let split = GesSchemaGenerateOptions(split: .schema)
        XCTAssertEqual(code { try GesSchemaGenerator.generate(set, roots: ["S"], parameters: GesSchemaParameters(), options: split) }, "generate.usage")
        XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["S"], options: split) }, "generate.usage")
        XCTAssertEqual(code { try GesSchemaGenerator.generateFiles(set, roots: ["S"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions()) }, "generate.usage")
        XCTAssertEqual(code { try GesSchemaGenerator.generateModelFiles(set, roots: ["S"], options: GesSchemaGenerateOptions()) }, "generate.usage")
        let cases = try GesSchemaSet(parsing: "schema :Ab as {\n  b: :AB\n}\nschema :AB as {\n  on: :Boolean\n}\n")
        XCTAssertEqual(code { try GesSchemaGenerator.generateFiles(cases, roots: ["Ab"], parameters: GesSchemaParameters(), options: split) }, "generate.nameCollision")
        let sources = try GesSchemaSet(sources: [
            GesSchemaSource(name: "a/s.gess", text: "schema :A as {\n  b: :B\n}\n"), GesSchemaSource(name: "b/s.gess", text: "schema :B as {\n  on: :Boolean\n}\n"),
        ])
        XCTAssertEqual(code { try GesSchemaGenerator.generateModelFiles(sources, roots: ["A"], options: GesSchemaGenerateOptions(split: .file)) }, "generate.nameCollision")
        XCTAssertEqual(try GesSchemaGenerator.generateModelFiles(sources, roots: ["A"], options: GesSchemaGenerateOptions(split: .schema)).count, 4)
    }

    func testNestedTypesMustNotHideTopLevelTypes() throws {
        let set = try GesSchemaSet(
            parsing:
                "tags :ModeTag as (#p, #q, #r)\nschema :SlotsItem as {\n  a: :Boolean\n}\nschema :Squad as {\n  mode: :Tag(#a, #b)\n  other: :ModeTag\n}\nschema :Crew as {\n  slots: :List(:Text max 4 | :Number integer between 0 and 3) max 3\n  spare: :SlotsItem\n}\n"
        )
        for language in [GesSchemaLanguage.csharp, .swift] {
            let options = GesSchemaGenerateOptions(language: language)
            XCTAssertEqual(code { try GesSchemaGenerator.generate(set, roots: ["Squad"], parameters: GesSchemaParameters(), options: options) }, "generate.nameCollision")
            XCTAssertEqual(code { try GesSchemaGenerator.generate(set, roots: ["Crew"], parameters: GesSchemaParameters(), options: options) }, "generate.nameCollision")
            XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["Squad"], options: options) }, "generate.nameCollision")
        }
    }

    func testTypesMustNotTakeNamesThatGeneratedCodeUses() throws {
        let swift = GesSchemaGenerateOptions(language: .swift)
        let csharp = GesSchemaGenerateOptions()
        for name in ["String", "Int", "Protocol", "Swift", "Hasher", "UInt16"] {
            let set = try GesSchemaSet(parsing: "schema :\(name) as {\n  on: :Boolean\n}\n")
            XCTAssertEqual(code { try GesSchemaGenerator.generate(set, roots: [name], parameters: GesSchemaParameters(), options: swift) }, "generate.nameCollision")
            XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: [name], options: swift) }, "generate.nameCollision")
            _ = try GesSchemaGenerator.generate(set, roots: [name], parameters: GesSchemaParameters(), options: csharp)
        }
        // Only GES's own schemas may declare such a name at all (schema.reservedName); the generator still keeps them off the
        // runtime's names.
        let runtime = try GesSchemaSet(builtinSources: [GesSchemaSource(name: "schema.gess", text: "schema :GesValue as {\n  on: :Boolean\n}\n")])
        for options in [csharp, swift] {
            XCTAssertEqual(code { try GesSchemaGenerator.generate(runtime, roots: ["GesValue"], parameters: GesSchemaParameters(), options: options) }, "generate.nameCollision")
            XCTAssertEqual(code { try GesSchemaGenerator.generateModels(runtime, roots: ["GesValue"], options: options) }, "generate.nameCollision")
        }
        let member = try GesSchemaSet(parsing: "schema :S as {\n  gesValue: :Boolean\n  gesture: :Boolean\n}\n")
        XCTAssertEqual(code { try GesSchemaGenerator.generate(member, roots: ["S"], parameters: GesSchemaParameters(), options: csharp) }, "generate.nameCollision")
        _ = try GesSchemaGenerator.generate(try GesSchemaSet(parsing: "schema :Gesture as {\n  gesture: :Boolean\n}\n"), roots: ["Gesture"], parameters: GesSchemaParameters(), options: csharp)
    }

    func testTheRuntimeNamesCoverTheCheckedInGeneratedCode() throws {
        // Every runtime type that checked-in generated code names without qualification, in every language, is a name that
        // no generated type may take, while GES's own schemas take every other name of the reserved prefix.
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let folders = [
            "implementation/csharp/GameEventScript.Generator/tests/Generated", "implementation/swift/GameEventScriptConformance/Tests/GameEventScriptConformanceTests/Generated",
            "implementation/typescript/Generated", "implementation/csharp/GameEventScript.Tool/src/Generated", "implementation/swift/GameEventScriptTool/Sources/GameEventScriptTool/Generated",
        ]
        var texts: [String] = []
        for folder in folders {
            let enumerator = FileManager.default.enumerator(at: root.appendingPathComponent(folder), includingPropertiesForKeys: nil)
            while let url = enumerator?.nextObject() as? URL {
                if ["cs", "swift", "ts"].contains(url.pathExtension) { texts.append(try String(contentsOf: url, encoding: .utf8)) }
            }
        }
        // The types that generated code declares itself, such as those of the build schema, and the names it derives from
        // them, such as their field lists, are no runtime names; a name after `:` is a schema type of an embedded source.
        let declared = try NSRegularExpression(pattern: "\\b(?:class|struct|enum|interface|protocol|typealias|type)\\s+(I?Ges[A-Z][A-Za-z0-9_]*)")
        let identifier = try NSRegularExpression(pattern: "(?<![A-Za-z0-9_.:])I?Ges[A-Z][A-Za-z0-9_]*")
        var own: [String] = []
        for text in texts {
            for match in declared.matches(in: text, range: NSRange(text.startIndex..., in: text)) { own.append(String(text[Range(match.range(at: 1), in: text)!])) }
        }
        var names: Set<String> = []
        for text in texts {
            for match in identifier.matches(in: text, range: NSRange(text.startIndex..., in: text)) {
                let name = String(text[Range(match.range, in: text)!])
                if !own.contains(where: { name.hasPrefix($0) }) { names.insert(name) }
            }
        }
        XCTAssertTrue(names.contains("GesValue") && names.contains("IGesModel"))
        var free: [String] = []
        for name in names.sorted() {
            let set = try GesSchemaSet(builtinSources: [GesSchemaSource(name: "schema.gess", text: "schema :\(name) as {\n  on: :Boolean\n}\n")])
            for language in [GesSchemaLanguage.csharp, .swift, .typescript] {
                if code({ try GesSchemaGenerator.generate(set, roots: [name], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: language)) }) != "generate.nameCollision" {
                    free.append("\(name) (\(language))")
                }
            }
        }
        XCTAssertEqual(free, [], "Add these names to the runtime names of the generator.")
        // A name of the prefix that no generated code uses stays free for GES's own schemas.
        let builtin = try GesSchemaSet(builtinSources: [GesSchemaSource(name: "schema.gess", text: "schema :GesBuild as {\n  on: :Boolean\n}\n")])
        var documents = GesSchemaGenerateOptions(language: .swift)
        documents.documents = true
        XCTAssertTrue(try GesSchemaGenerator.generateModels(builtin, roots: ["GesBuild"], options: documents).contains("try GesSchemaSet(builtinSources: ["))
        documents.language = .csharp
        XCTAssertTrue(try GesSchemaGenerator.generateModels(builtin, roots: ["GesBuild"], options: documents).contains("GesSchemaSet.ParseBuiltin("))
        XCTAssertThrowsError(try GesSchemaSet(parsing: "schema :GesBuild as {\n  on: :Boolean\n}\n")) { XCTAssertEqual(($0 as? GesSchemaError)?.code, "schema.reservedName") }
    }

    func testSwiftModelsReserveTheHashableMembers() throws {
        for field in ["hashValue", "hash"] {
            let set = try GesSchemaSet(parsing: "schema :Unit as {\n  \(field): :Number integer between 0 and 9\n}\n")
            XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: ["Unit"], options: GesSchemaGenerateOptions(language: .swift)) }, "generate.nameCollision")
            _ = try GesSchemaGenerator.generateModels(set, roots: ["Unit"], options: GesSchemaGenerateOptions())
        }
    }

    func testManifestNamesTheValueConversionsThatDocumentsInclude() throws {
        let set = try GesSchemaSet(parsing: "schema :S as {\n  on: :Boolean\n}\n")
        var documents = GesSchemaGenerateOptions(split: .schema)
        documents.documents = true
        var both = documents
        both.values = true
        let documentFiles = try GesSchemaGenerator.generateModelFiles(set, roots: ["S"], options: documents)
        XCTAssertEqual(documentFiles, try GesSchemaGenerator.generateModelFiles(set, roots: ["S"], options: both))
        XCTAssertTrue(try XCTUnwrap(documentFiles.last).text.contains("\"values\": true"))
    }

    private func stores(_ language: GesSchemaLanguage) -> GesSchemaGenerateOptions {
        GesSchemaGenerateOptions(language: language, namespace: "Names", access: .internal, stores: true)
    }

    func testStoreNamesCollideWithNoTopLevelType() throws {
        // A dependency parameter named roots, a store named like a top-level type and a state type named Entry.
        let sources = [
            "model(store) schema :Roots as { name: :Text max 8 }\nhandle @Roots of :Roots with id :Text max 8 versioned by hash(#ges)\n"
                + "model(store) schema :Unit as { roots: @Roots }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n",
            "model(store) schema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n"
                + "model(store) schema :UnitStore as { name: :Text max 8 }\n",
            "model(store) schema :Entry as { name: :Text max 8 }\nhandle @Entry of :Entry with id :Text max 8 versioned by hash(#ges)\n",
            "model(store) schema :Source as { name: :Text max 8 }\nhandle @Source of :Source with id :Text max 8 versioned by hash(#ges)\n"
                + "model(store) schema :Unit as { source: @Source }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n",
        ]
        for source in sources {
            let set = try GesSchemaSet(parsing: source)
            for language in [GesSchemaLanguage.csharp, .swift] {
                XCTAssertEqual(code { try GesSchemaGenerator.generateModels(set, roots: GesSchemaGenerator.modelRoots(set, group: "store"), options: stores(language)) }, "generate.nameCollision")
            }
        }
    }

    func testAProjectionNamedEntriesKeepsItsIndexApartFromTheEntries() throws {
        // The projection's local once shared the name of the entries local (CS0128).
        let set = try GesSchemaSet(
            parsing: "model(store) schema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n"
                + "model(store) projection :Entries of :Unit as { name }\n"
        )
        let generated = try GesSchemaGenerator.generateModels(set, roots: GesSchemaGenerator.modelRoots(set, group: "store"), options: stores(.csharp))
        XCTAssertEqual(generated.components(separatedBy: "var entries ").count, 2)
        XCTAssertTrue(generated.contains("var entriesIndex = store.Index("))
    }

    func testHandleTypesWithoutAModelStoreGenerateNone() throws {
        // A Number id, an attached type and a state that is no model root generate no store.
        let set = try GesSchemaSet(
            parsing: "model(store) schema :Contact as { label: :Text max 8 }\nhandle @Target of :Contact with id :Number integer between 0 and 9\n"
                + "handle @Slot of :Contact attached to @Target with part :Text max 8\nschema :Other as { label: :Text max 8 }\n"
                + "handle @Other of :Other with id :Text max 8\n"
        )
        for language in [GesSchemaLanguage.csharp, .swift] {
            let generated = try GesSchemaGenerator.generateModels(set, roots: GesSchemaGenerator.modelRoots(set, group: "store"), options: stores(language))
            XCTAssertFalse(generated.contains("Store: GesHandleResolver") || generated.contains("Store : IGesHandleResolver"))
        }
    }

    func testWireCodeTakesNoStores() throws {
        let set = try GesSchemaSet(parsing: "model(store) schema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n")
        XCTAssertEqual(code { try GesSchemaGenerator.generate(set, roots: ["Unit"], parameters: GesSchemaParameters(), options: stores(.swift)) }, "generate.usage")
    }

    // Generated code follows the contract alone: the fields of `extend schema` blocks give no member, though the sources a C# or Swift
    // model embeds hold the blocks, and `open` changes neither TypeScript models nor wire code. Wire code for a root that reaches
    // added fields has nothing to write them with and is refused, as binding the root is.
    func testAddedFieldsStayOutOfGeneratedCode() throws {
        let contract = "schema :Heat as { limit: :Number integer between 0 and 100 }\nschema :Unit as { name: :Text max 16, heat: :Heat }\nschema :Trip as { unit: @Unit }\nhandle @Unit of :Unit with id :Text max 16\n"
        let added = "schema :Kit as { charges: :Number }\nextend schema :Heat with { kit: :Kit optional }\n"
        let plain = try GesSchemaSet(sources: [GesSchemaSource(name: "contract.gess", text: contract)])
        let open = try GesSchemaSet(sources: [GesSchemaSource(name: "contract.gess", text: "open " + contract)])
        let extended = try GesSchemaSet(sources: [GesSchemaSource(name: "contract.gess", text: "open " + contract), GesSchemaSource(name: "kit.gess", text: added)])
        let none = GesSchemaParameters()
        for language in [GesSchemaLanguage.csharp, .swift, .typescript] {
            let options = GesSchemaGenerateOptions(language: language)
            let model = try GesSchemaGenerator.generateModels(open, roots: ["Unit"], options: options)
            XCTAssertEqual(model, try GesSchemaGenerator.generateModels(extended, roots: ["Unit"], options: options))
            XCTAssertEqual(try model == GesSchemaGenerator.generateModels(plain, roots: ["Unit"], options: options), language == .typescript)
            XCTAssertEqual(
                try GesSchemaGenerator.generate(plain, roots: ["Trip"], parameters: none, options: options),
                try GesSchemaGenerator.generate(extended, roots: ["Trip"], parameters: none, options: options)
            )
            XCTAssertThrowsError(try GesSchemaGenerator.generate(extended, roots: ["Unit"], parameters: none, options: options)) { error in
                let refused = error as? GesSchemaError
                XCTAssertEqual(refused.map { "\($0.sourceName)(\($0.line),\($0.column)) \($0.code)" }, "kit.gess(2,1) schema.notEncodable")
            }
        }

        XCTAssertEqual(try GesSchemaGenerator.modelLayout(open, roots: ["Unit"]), try GesSchemaGenerator.modelLayout(extended, roots: ["Unit"]))
        XCTAssertNotEqual(try GesSchemaGenerator.modelLayout(plain, roots: ["Unit"]), try GesSchemaGenerator.modelLayout(open, roots: ["Unit"]))
        // The wire layout marks the open schema, so that an encoder over it refuses a field without an encoding.
        XCTAssertEqual(try GesSchemaGenerator.layout(open, roots: ["Unit"], parameters: none).components(separatedBy: "\"open\": true").count, 2)
        XCTAssertEqual(try GesSchemaGenerator.layout(plain, roots: ["Trip"], parameters: none), try GesSchemaGenerator.layout(extended, roots: ["Trip"], parameters: none))
        XCTAssertThrowsError(try GesSchemaGenerator.layout(extended, roots: ["Unit"], parameters: none)) { XCTAssertEqual(($0 as? GesSchemaError)?.code, "schema.notEncodable") }
    }

    // The member that keeps added fields takes its name in models of open schemas, and nowhere else.
    func testAFieldNamedAsTheMemberCollides() throws {
        func result(_ word: String, _ language: GesSchemaLanguage) throws -> String {
            let set = try GesSchemaSet(parsing: "model(a) \(word)schema :A as { addedFields: :Boolean }")
            return code { try GesSchemaGenerator.generateModels(set, roots: GesSchemaGenerator.modelRoots(set, group: "a"), options: GesSchemaGenerateOptions(language: language)) }
        }

        XCTAssertEqual(try result("open ", .csharp), "generate.nameCollision")
        XCTAssertEqual(try result("open ", .swift), "generate.nameCollision")
        XCTAssertEqual(try result("open ", .typescript), "")
        XCTAssertEqual(try result("", .csharp), "")
        XCTAssertEqual(try result("", .swift), "")
    }
}
