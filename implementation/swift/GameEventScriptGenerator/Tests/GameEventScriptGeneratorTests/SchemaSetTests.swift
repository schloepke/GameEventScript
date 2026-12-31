// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptGenerator
import GameEventScriptRuntime
import XCTest

/// Checks the options and the shape of generated schema sets.
final class SchemaSetTests: XCTestCase {
    private static let source = "parameter size: :Quantity(m)\nwire schema :S as { x: :Quantity(m) between 0m and size step 1m }\n"

    private func generate(_ options: GesSchemaGenerateOptions, size: String = "64m", source: String = source) throws -> String {
        try GesSchemaGenerator.generate(try GesSchemaSet(parsing: source), roots: ["S"], parameters: try GesSchemaParameters().with("size", literal: size), options: options)
    }

    private func failure(_ options: GesSchemaGenerateOptions) -> String {
        do {
            _ = try generate(options)
            return ""
        } catch let error as GesGeneratorError {
            return error.code
        } catch {
            return "\(error)"
        }
    }

    private func hash(_ code: String) -> String {
        for marker in ["Hash => ", "hash: UInt64 = "] {
            if let range = code.range(of: marker) { return String(code[range.upperBound...].prefix(18)) }
        }
        return ""
    }

    func testOptionsMustNameTypesAndModules() throws {
        for language in [GesSchemaLanguage.csharp, .swift] {
            XCTAssertEqual(failure(GesSchemaGenerateOptions(language: language, schemaSet: "Set", useSchemaSet: "Game.Set")), "generate.usage")
            XCTAssertEqual(failure(GesSchemaGenerateOptions(language: language, schemaSet: "1Set")), "generate.usage")
            XCTAssertEqual(failure(GesSchemaGenerateOptions(language: language, schemaSet: "Game.Set")), "generate.usage")
            XCTAssertEqual(failure(GesSchemaGenerateOptions(language: language, schemaSet: "class")), "generate.usage")
            XCTAssertEqual(failure(GesSchemaGenerateOptions(language: language, useSchemaSet: "Game..Set")), "generate.usage")
            XCTAssertEqual(failure(GesSchemaGenerateOptions(language: language, schemaSet: "S")), "generate.nameCollision")
        }
        // A C# member cannot share its class's name; a Swift member can.
        for name in ["Set", "Hash", "Parameters", "Bind", "BindNetwork", "ReadDocument"] {
            XCTAssertEqual(failure(GesSchemaGenerateOptions(language: .csharp, schemaSet: name)), "generate.nameCollision")
        }
        XCTAssertTrue(try generate(GesSchemaGenerateOptions(language: .swift, schemaSet: "Set")).contains("enum Set"))
        // Only Swift files import modules.
        XCTAssertEqual(failure(GesSchemaGenerateOptions(language: .csharp, imports: ["Shared"])), "generate.usage")
        XCTAssertEqual(failure(GesSchemaGenerateOptions(language: .swift, imports: ["Shared.Net"])), "generate.usage")
        XCTAssertTrue(try generate(GesSchemaGenerateOptions(language: .swift, imports: ["Shared"])).contains("\nimport Shared\n"))
    }

    /// The same messages as C# `UnitErrorsSpellTheSymbol`.
    func testUnitErrorsSpellTheSymbol() {
        for (field, message) in [
            ("a: :Quantity(m), b: :Number", "The expression gives a Quantity(m), but 'b' is a Number."), ("a: :Vector(m), b: :Vector(s)", "The expression gives a Vector(m), but 'b' is a Vector(s)."),
        ] {
            XCTAssertThrowsError(try GesSchemaSet(parsing: "schema :S as { \(field) computed by a }")) { error in
                XCTAssertEqual((error as? GesSchemaError)?.message.contains(message), true, "\(error)")
            }
        }
    }

    func testTheSetHashCoversSourcesAndParameters() throws {
        let csharp = try generate(GesSchemaGenerateOptions(language: .csharp, schemaSet: "GameSchemas"))
        let swift = try generate(GesSchemaGenerateOptions(language: .swift, schemaSet: "GameSchemas"))
        XCTAssertTrue(csharp.contains("public static class GameSchemas"))
        XCTAssertTrue(csharp.contains("public static GesBoundSchema Bind(string root, ulong bindingHash)"))
        XCTAssertTrue(swift.contains("public enum GameSchemas"))
        XCTAssertNotEqual(hash(csharp), "")
        XCTAssertEqual(hash(csharp), hash(swift))
        XCTAssertNotEqual(hash(csharp), hash(try generate(GesSchemaGenerateOptions(language: .csharp, schemaSet: "GameSchemas"), size: "65m")))
        XCTAssertNotEqual(hash(csharp), hash(try generate(GesSchemaGenerateOptions(language: .csharp, schemaSet: "GameSchemas"), source: Self.source + "\n")))
        XCTAssertEqual(hash(csharp), hash(try generate(GesSchemaGenerateOptions(language: .csharp, schemaSet: "GameSchemas"))))
    }

    func testAModuleShowsOnlyInTheEmbeddedSources() throws {
        let source = "module engine.damage\n" + Self.source
        for language in [GesSchemaLanguage.csharp, .swift, .typescript] {
            XCTAssertEqual(try generate(GesSchemaGenerateOptions(language: language)), try generate(GesSchemaGenerateOptions(language: language), source: source))
        }
        for language in [GesSchemaLanguage.csharp, .swift] {
            let plain = try generate(GesSchemaGenerateOptions(language: language, schemaSet: "GameSchemas"))
            let named = try generate(GesSchemaGenerateOptions(language: language, schemaSet: "GameSchemas"), source: source)
            XCTAssertNotEqual(hash(plain), hash(named))
            let stripped = named.replacingOccurrences(of: hash(named), with: hash(plain))
                .replacingOccurrences(of: " *\"module engine\\.damage\",\n", with: "", options: .regularExpression)
            XCTAssertEqual(stripped, plain)
        }
        let parameters = try GesSchemaParameters().with("size", literal: "64m")
        XCTAssertEqual(
            try GesSchemaGenerator.layout(try GesSchemaSet(parsing: source), roots: ["S"], parameters: parameters),
            try GesSchemaGenerator.layout(try GesSchemaSet(parsing: Self.source), roots: ["S"], parameters: parameters)
        )
    }

    func testAnExternalTypeShowsOnlyInTheEmbeddedSources() throws {
        let source = Self.source + "external :Arc as { from: :Point(unit) }\n"
        for language in [GesSchemaLanguage.csharp, .swift, .typescript] {
            XCTAssertEqual(try generate(GesSchemaGenerateOptions(language: language)), try generate(GesSchemaGenerateOptions(language: language), source: source))
        }
        for language in [GesSchemaLanguage.csharp, .swift] {
            let plain = try generate(GesSchemaGenerateOptions(language: language, schemaSet: "GameSchemas"))
            let declared = try generate(GesSchemaGenerateOptions(language: language, schemaSet: "GameSchemas"), source: source)
            XCTAssertNotEqual(hash(plain), hash(declared))
            XCTAssertTrue(declared.contains("external :Arc as { from: :Point(unit) }"))
        }
        let parameters = try GesSchemaParameters().with("size", literal: "64m")
        XCTAssertEqual(
            try GesSchemaGenerator.layout(try GesSchemaSet(parsing: source), roots: ["S"], parameters: parameters),
            try GesSchemaGenerator.layout(try GesSchemaSet(parsing: Self.source), roots: ["S"], parameters: parameters)
        )
    }

    func testUsingASetDeclaresNone() throws {
        for language in [GesSchemaLanguage.csharp, .swift] {
            XCTAssertFalse(try generate(GesSchemaGenerateOptions(language: language, useSchemaSet: "Shared.GameSchemas")).contains("GameSchemas\n"))
        }
    }

    func testAMessageSuffixNamesOnlyMessageTypes() throws {
        let set = try GesSchemaSet(
            parsing: "wire schema :Shield as { strength: :Number integer between 0 and 100 }\nwire schema :ShieldMessage as { x: :Boolean }\n"
                + "wire messages Actions as (Shield, Move)\nwire message Shield(level: :Number integer between 0 and 10)\nwire message Move(x: :Number integer between 0 and 255)\n"
        )

        func messages(_ roots: [String], _ suffix: String, _ language: GesSchemaLanguage = .csharp) throws -> String {
            try GesSchemaGenerator.generate(set, roots: roots, parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: language, messageSuffix: suffix))
        }

        func code(_ action: () throws -> Void) -> String {
            do {
                try action()
                return ""
            } catch let error as GesGeneratorError {
                return error.code
            } catch {
                return "\(error)"
            }
        }

        for language in [GesSchemaLanguage.csharp, .swift] {
            // Without a suffix the message and the schema both claim Shield; with one, ShieldMessage meets the schema of that name.
            XCTAssertEqual(code { _ = try messages([":Shield", "Shield()"], "", language) }, "generate.nameCollision")
            XCTAssertEqual(code { _ = try messages([":ShieldMessage", "Shield()"], "Message", language) }, "generate.nameCollision")
            XCTAssertTrue(try messages([":Shield", "Shield()"], "Message", language).contains("ShieldMessage"))
            for suffix in ["a-b", "Ä", " "] {
                XCTAssertEqual(code { _ = try messages(["Shield()"], suffix, language) }, "generate.usage")
            }
            XCTAssertTrue(try messages(["Move"], "1x", language).contains("Move1x"))
            XCTAssertEqual(code { _ = try GesSchemaGenerator.generateModels(set, roots: [":Shield"], options: GesSchemaGenerateOptions(language: language, messageSuffix: "a-b")) }, "generate.usage")
        }
        // Set members keep the declared names; only the message types they hold take the suffix.
        let actions = try messages(["Actions"], "Message")
        XCTAssertTrue(actions.contains("public MoveMessage Move"))
        XCTAssertTrue(actions.contains("case Member.Move:"))
        XCTAssertFalse(actions.contains("Member.MoveMessage"))
        // The suffix exists only in code: hashes and paths keep the declared name.
        let plain = try messages(["Shield()"], "")
        let suffixed = try messages(["Shield()"], "Message")
        XCTAssertTrue(plain.contains("SchemaHash = 0x03181e32445ba5acUL"))
        XCTAssertEqual(plain, suffixed.replacing("ShieldMessage", with: "Shield"))
    }

    func testANetworkAndAMessageOfOneNameNeedAQualifiedRoot() throws {
        let set = try GesSchemaSet(parsing: "wire message Lobby(level: :Number integer between 0 and 10)\nnetwork :Lobby as {\n  client sends Lobby reliable\n}\n")

        func schemaCode(_ action: () throws -> Void) -> String {
            do {
                try action()
                return ""
            } catch let error as GesSchemaError {
                return error.code
            } catch {
                return "\(error)"
            }
        }

        for language in [GesSchemaLanguage.csharp, .swift] {
            func lobby(_ root: String) throws -> String {
                try GesSchemaGenerator.generate(set, roots: [root], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: language, messageSuffix: "Message"))
            }

            XCTAssertEqual(schemaCode { _ = try lobby("Lobby") }, "schema.ambiguousName")
            XCTAssertTrue(try lobby(":Lobby").contains("LobbyMessage"))
            XCTAssertNotEqual(try lobby(":Lobby"), try lobby("Lobby()"))
        }
        XCTAssertEqual(schemaCode { _ = try set.schema("Lobby") }, "schema.ambiguousName")
        XCTAssertEqual(try set.schema("Lobby()").kind, .message)
    }

    func testAMessageSuffixNamesModelMessages() throws {
        // A component and the command of its system share a name in one model group.
        let source =
            "model schema :Components as { shield: :Shield optional }\nschema :Shield as { strength: :Number integer between 0 and 100 }\n"
            + "message Shield(level: :Number integer between 0 and 10)\nmessage Move(x: :Number integer between 0 and 255)\nmodel messages Actions as (Shield, Move)\n"
        let set = try GesSchemaSet(parsing: source)
        let roots = GesSchemaGenerator.modelRoots(set, group: "default")
        for language in [GesSchemaLanguage.csharp, .swift] {
            func models(_ suffix: String) throws -> String {
                try GesSchemaGenerator.generateModels(set, roots: roots, options: GesSchemaGenerateOptions(language: language, namespace: "Game", messageSuffix: suffix))
            }

            func code(_ action: () throws -> Void) -> String {
                do {
                    try action()
                    return ""
                } catch let error as GesGeneratorError {
                    return error.code
                } catch {
                    return "\(error)"
                }
            }

            do {
                _ = try models("")
                XCTFail("Expected a name collision")
            } catch let error as GesGeneratorError {
                XCTAssertEqual(error.code, "generate.nameCollision")
                XCTAssertTrue(error.message.contains("--message-suffix"), error.message)
            }
            // The message types take the suffix; the set, its members and cases, the GES message names and hashes do not.
            let generated = try models("Message")
            let csharp = language == .csharp
            XCTAssertTrue(generated.contains(csharp ? "public sealed class ShieldMessage" : "struct ShieldMessage"))
            XCTAssertTrue(generated.contains(csharp ? "public sealed class Shield " : "struct Shield:"))
            XCTAssertTrue(generated.contains(csharp ? "public sealed class Shield : Case" : "case shield(ShieldMessage)"))
            XCTAssertTrue(generated.contains(csharp ? "public Shield(global::Game.ShieldMessage value)" : "case move(MoveMessage)"))
            XCTAssertTrue(generated.contains(csharp ? "GesMessageSignature.Create(\"Shield\"" : "GesMessageSignature(name: \"Shield\""))
            XCTAssertFalse(generated.contains("\"ShieldMessage\""))
            XCTAssertFalse(generated.contains(csharp ? "class ActionsMessage" : "struct ActionsMessage"))
            // Split output names a declaration's file after its generated type and finds the source of a message by its declared name.
            let files = try GesSchemaGenerator.generateModelFiles(
                set,
                roots: roots,
                options: GesSchemaGenerateOptions(language: language, namespace: "Game", split: .schema, messageSuffix: "Message")
            )
            let fileExtension = csharp ? ".g.cs" : ".swift"
            XCTAssertTrue(files.contains { $0.path == "Game.ShieldMessage" + fileExtension }, files.map(\.path).joined(separator: ", "))
            XCTAssertTrue(files.contains { $0.path == "Game.Shield" + fileExtension })
            XCTAssertFalse(
                try GesSchemaGenerator.generateModelFiles(set, roots: roots, options: GesSchemaGenerateOptions(language: language, namespace: "Game", split: .file, messageSuffix: "Message")).isEmpty
            )
            XCTAssertEqual(code { _ = try models("Ä") }, "generate.usage")
        }
        // The language-neutral layout lists both under their declared names.
        let layout = try GesSchemaGenerator.modelLayout(set, roots: roots)
        XCTAssertTrue(layout.contains("\"name\": \"Shield\",\n      \"kind\": \"schema\""))
        XCTAssertTrue(layout.contains("\"name\": \"Shield\",\n      \"kind\": \"message\""))
    }

    func testWireCodeCountsOnlyTheModelGroupsItConvertsTo() throws {
        let shield =
            "schema :Shield as { maxShield: :Number between 0 and 100_000 }\n"
            + "schema :Components as { shield: :Shield optional }\n"
            + "message Shield(range: :Quantity(m) between 0m and 1000m step 1cm)\n"
            + "model(commands) messages ShieldCommands as (Shield)\n"
            + "wire model(commands) messages DroneCommands as (Shield)\n"
            + "model(data) schema :Composition as { components: :Components }\n"

        func conversions(_ code: String, _ language: GesSchemaLanguage) -> Int {
            code.components(separatedBy: language == .csharp ? ".ToModel()" : ".toModel()").count - 1
                + code.components(separatedBy: language == .csharp ? " ToModel()" : " toModel()").count - 1
        }

        for language in [GesSchemaLanguage.csharp, .swift] {
            // The models of data hold a type Shield too, but the wire code converts only to those of commands.
            let set = try GesSchemaSet(parsing: shield)
            let roots = GesSchemaGenerator.wireRoots(set, group: "default")

            func generate(_ set: GesSchemaSet, _ roots: [String], suffix: String = "") throws -> String {
                try GesSchemaGenerator.generate(
                    set,
                    roots: roots,
                    parameters: GesSchemaParameters(),
                    options: GesSchemaGenerateOptions(language: language, namespace: "Wire", models: "Commands", schemaSet: "Schemas", messageSuffix: suffix)
                )
            }

            let wire = try generate(set, roots)
            XCTAssertGreaterThan(conversions(wire, language), 0)

            // A suffixed wire message converts to its model, which the model generation names with the same suffix.
            let suffixed = try generate(set, roots, suffix: "Message")
            XCTAssertEqual(conversions(suffixed, language), conversions(wire, language))
            XCTAssertTrue(suffixed.contains("Commands.ShieldMessage"))

            // A wire root that reaches data as well puts both groups into the models' namespace, where Shield collides
            // unless the message types take a suffix.
            let both = try GesSchemaSet(parsing: shield.replacingOccurrences(of: "schema :Components", with: "wire schema :Components"))
            let bothRoots = GesSchemaGenerator.wireRoots(both, group: "default")
            do {
                _ = try generate(both, bothRoots)
                XCTFail("Expected a name collision")
            } catch let error as GesGeneratorError {
                XCTAssertEqual(error.code, "generate.nameCollision")
                XCTAssertTrue(error.message.contains("--message-suffix"), error.message)
            }
            let apart = try generate(both, bothRoots, suffix: "Message")
            XCTAssertTrue(apart.contains("Commands.ShieldMessage"))
            XCTAssertTrue(apart.contains("Commands.Shield "))
        }
    }

    func testRoutesWriteMessageSetsWithoutAColon() throws {
        let set = try GesSchemaSet(
            parsing: "wire schema :World as { tick: :Number integer between 0 and 255 }\nwire messages Commands as (Fire)\n"
                + "wire message Fire()\nnetwork :Game as {\n  client sends Commands reliable\n  server publishes :World latest\n}\n"
        )
        for language in [GesSchemaLanguage.csharp, .swift] {
            let code = try GesSchemaGenerator.generate(set, roots: [":Game"], parameters: GesSchemaParameters(), options: GesSchemaGenerateOptions(language: language))
            XCTAssertTrue(code.contains("client sends Commands reliable"))
            XCTAssertTrue(code.contains("undecodable Commands"))
            XCTAssertTrue(code.contains("undecodable :World"))
            XCTAssertTrue(code.contains("The message " + (language == .csharp ? "<c>Fire</c>" : "`Fire`") + ", read and written"))
            for name in ["Commands", "Fire"] {
                XCTAssertFalse(code.replacingOccurrences(of: "::" + name, with: "").contains(":" + name), name)
            }
        }
    }
}
