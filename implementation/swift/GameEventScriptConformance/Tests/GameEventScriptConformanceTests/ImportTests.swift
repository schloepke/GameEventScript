// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Tool) import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// The Conformance suite compile.imports covers what imports bring and refuse; these tests cover what only the API shows: `imported`,
/// also after a failure, equal bytes with debug sections, replaced sets, and a clash with the external type catalog. Mirrors the C#
/// tests.
final class ImportTests: XCTestCase {
    private static let inboundWayOut = " This program does not send it; if the host does, a schema declares it and an inbound import brings it."
    private static let outboundWayOut = " This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it."

    private static let world = """
        module engine.world
        schema :Team as { title: :Text }
        schema :UnitState as { name: :Text, team: :Team }
        projection :UnitDisplay of :UnitState as { name }
        handle @Unit of :UnitState with id :Number integer between 0 and 9
        schema :Report as { amount: :Number }
        """

    private static let damage = """
        module engine.damage
        message Hit(part: :Tag, _ damage: :Number)
        message Miss()
        message Fire(charge: :Tag)
        messages DamageEvents as (Hit, Miss)
        messages Orders(unit: :Number integer between 0 and 9) as (Fire)
        extension :engine.math { function near(a: :Number, b: :Number) → :Number }
        """

    private func set() throws -> GesSchemaSet { try GesSchemaSet(sources: [.init(name: "world.gess", text: Self.world), .init(name: "damage.gess", text: Self.damage)]) }

    private func diagnostics(_ builder: GesProgramBuilder) -> [GesDiagnostic] {
        do {
            _ = try builder.compile()
            return []
        } catch { return (error as? GesCompileError)?.diagnostics ?? [] }
    }

    private func place(_ diagnostic: GesDiagnostic?) -> String {
        "\(diagnostic?.sourceLocation?.sourceName ?? "")(\(diagnostic?.sourceLocation?.line ?? 0),\(diagnostic?.sourceLocation?.column ?? 0))"
    }

    // Scripts and schemas are enough: types, handle types, extensions and messages compile without a host or a registry.
    func testImportedDescribesWhatAllImportsBring() throws {
        let builder = GesProgramBuilder().withSchemas(try set()).withImports("inbound DamageEvents partial leading (drone)", ":engine.math")
        builder.addScript(
            """
            module main
            import @Unit from engine.world
            import outbound Orders, Miss
            import outbound Fire by name
            on Hit(drone, part) { emit Miss() }
            on Go(unit as @Unit, report as :UnitDisplay) { emit Out(name: unit.name, near: :engine.math.near(a: 1, b: 2), other: report.name) }
            """,
            sourceName: "main.ges"
        )
        let validation = builder.validate()
        XCTAssertFalse(validation.hasErrors)
        let imported = validation.imports
        XCTAssertEqual(imported.schemas.map(\.name), ["Team", "UnitState", "UnitDisplay"])
        XCTAssertEqual(imported.handleTypes.map(\.name), ["Unit"])
        XCTAssertEqual(imported.extensions.map { ":\($0.namespace).\($0.name)(\($0.reference.argumentLabels.joined(separator: ",")))" }, [":engine.math.near(a,b)"])
        XCTAssertEqual(imported.inbound.map(\.description), ["Hit partial leading (drone)", "Miss partial leading (drone)"])
        XCTAssertEqual(imported.inbound[0].signature.parameters, ["drone", "part", "_"])
        XCTAssertTrue(imported.inbound[0].isPartial)
        XCTAssertEqual(imported.inbound[0].leading, ["drone"])
        XCTAssertEqual(Set(imported.outbound.map(\.description)), ["Miss", "Orders", "Fire by name"])
        XCTAssertEqual(imported.outbound.filter(\.isByName).map(\.schema.name), ["Fire"])
        XCTAssertEqual(imported.outbound.first { $0.schema.name == "Orders" }?.signature.parameters, ["unit", "message"])
        XCTAssertFalse(imported.outbound[0].isPartial)
    }

    private static let sets = """
        module engine.scripts
        imports Common { @Unit from engine.world }
        imports Drones {
          Common
          :engine.math
          inbound DamageEvents partial leading (drone)
          open outbound Orders
        }
        imports Hidden { engine.world }
        """

    // A set of imports gives the same Program, debug sections included, and the same description as its entries written out, also from a
    // source that builds on another set.
    func testASetOfImportsGivesTheBytesOfItsEntries() throws {
        let source = """
            module main
            import outbound Orders
            on Hit(drone, part) { emit Orders(unit: 1, message: Fire(charge: #high)) }
            on Go(unit as @Unit) { emit Out(name: (unit as :UnitDisplay).name, near: :engine.math.near(a: 1, b: 2)) }
            """

        func compiled(_ builder: GesProgramBuilder) throws -> (bytes: [UInt8], imported: [String]) {
            let validation = builder.addScript(source, sourceName: "main.ges").validate()
            let bytes = [UInt8](try builder.compile(validation).encode())
            let imported = validation.imports
            let declared = imported.schemas.map(\.name) + imported.handleTypes.map(\.name) + imported.extensions.map(\.name)
            return (bytes, declared + imported.inbound.map(\.description) + imported.outbound.map(\.description))
        }

        let base = try set()
        let extended = try GesSchemaSet(extending: base, sources: [.init(name: "scripts.gess", text: Self.sets)])
        XCTAssertEqual(extended.importSets.map(\.name), ["Common", "Drones", "Hidden"])
        XCTAssertTrue(base.importSets.isEmpty)
        XCTAssertEqual(base.schemas.map(\.hash), extended.schemas.map(\.hash))
        let written = try compiled(
            GesProgramBuilder().withSchemas(base, open: ["outbound Orders"]).withImports("@Unit from engine.world", ":engine.math", "inbound DamageEvents partial leading (drone)")
        )
        for name in ["Drones", "Drones from engine.scripts"] {
            let named = try compiled(GesProgramBuilder().withSchemas(extended).withImports(name))
            XCTAssertTrue(written.bytes == named.bytes, name)
            XCTAssertEqual(written.imported, named.imported)
        }
    }

    // At most 32 sets include one another in a row, whichever stands first in the source.
    func testSetsOfImportsNestUpTo32Levels() throws {
        func chain(_ count: Int, _ reversed: Bool) throws -> GesSchemaSet {
            let blocks = (0..<count).map { index in "imports S\(index) { \(index + 1 < count ? "S\(index + 1)" : "") }\n" }
            return try GesSchemaSet(sources: [.init(name: "chain.gess", text: (reversed ? blocks.reversed() : blocks).joined())])
        }

        for reversed in [false, true] {
            XCTAssertEqual(try chain(32, reversed).importSets.count, 32)
            for count in [33, 34, 5_000] {
                XCTAssertThrowsError(try chain(count, reversed)) { XCTAssertEqual(($0 as? GesSchemaError)?.code, "schema.cycle") }
            }
        }
    }

    // What a script learns about sets: that they are for the host where one is in use, and otherwise no more than for a name nobody declares.
    func testTextsAboutSetsRevealNoOther() throws {
        let set = try GesSchemaSet(extending: try set(), sources: [.init(name: "scripts.gess", text: Self.sets)])

        func text(_ imports: [String], _ open: [String]?, _ source: String) -> String {
            diagnostics(GesProgramBuilder().withSchemas(set, open: open).withImports(imports).addScript(source, sourceName: "main.ges")).map(\.message).joined(separator: "\n")
        }

        XCTAssertEqual(text(["Drones"], nil, "import Common\n"), "A set of imports is for the host.")
        XCTAssertEqual(text([], nil, "import Hidden\n"), "A set of imports is for the host.")
        let hosts: [(imports: [String], open: [String]?)] = [(["Drones"], nil), ([], []), (["engine.world"], ["engine.world"])]
        for (imports, open) in hosts {
            for form in ["import NAME\n", "import inbound NAME\n", "import NAME from engine.scripts\n", "import inbound NAME from engine.scripts\n"] {
                let hidden = text(imports, open, form.replacingOccurrences(of: "NAME", with: "Hidden"))
                XCTAssertEqual(text(imports, open, form.replacingOccurrences(of: "NAME", with: "Nobody")), hidden.replacingOccurrences(of: "Hidden", with: "Nobody"))
            }
        }
        XCTAssertEqual(text(["Drone"], nil, ""), "A message is imported with its direction: 'inbound Drone' or 'outbound Drone'. The closest set of imports is Drones.")
        XCTAssertEqual(text(["inbound Drones"], nil, ""), "'Drones' is a set of imports, which has no direction.")
        XCTAssertEqual(text(["Drones from engine.world"], nil, ""), "engine.world has no set of imports Drones; engine.scripts has it.")
    }

    // An editor still learns what the valid imports bring, those of a source that fails to parse included.
    func testImportedRemainsAfterAFailure() throws {
        let builder = GesProgramBuilder().withSchemas(try set()).withImports("inbound Hit").addScript("import :Report, :Nowhere\non Go { emit }\n", sourceName: "broken.ges")
        let validation = builder.validate()
        XCTAssertEqual(validation.diagnostics.map(\.code), [GesDiagnosticCodes.validateUnknownImport, GesDiagnosticCodes.parseSyntax])
        XCTAssertEqual(validation.imports.schemas.map(\.name), ["Report"])
        XCTAssertEqual(validation.imports.inbound.count, 1)
    }

    // Import errors beside syntax errors name the module of their source, also of one with a syntax error.
    func testImportErrorsBesideSyntaxErrorsNameTheirModule() throws {
        let builder = GesProgramBuilder().withSchemas(try set())
            .addScript("module game.first\nimport :Report, :Nowhere\non Go { emit }\n", sourceName: "first.ges")
            .addScript("module game.second\nimport :Team, :Never\n", sourceName: "second.ges")
        XCTAssertEqual(
            diagnostics(builder).map { "\($0.sourceLocation?.sourceName ?? "") \($0.programName ?? "") \($0.symbol ?? "null")" },
            ["first.ges game.first :Nowhere", "first.ges game.first null", "second.ges game.second game.second", "second.ges game.second :Never"]
        )
        XCTAssertEqual(builder.validate().imports.schemas.map(\.name), ["Team", "Report"])
    }

    // The corpus compares codes and places; the text names the constructors the type has.
    func testAMissingExternalConstructorNamesThoseOfTheType() {
        let builder = GesProgramBuilder().withImports("ges.geometry", "ges.host")
            .addScript("on Go(p) { emit Out(a: :Box(size: p, lower: p), b: :Disc(), c: :HostStorage()) }\n", sourceName: "main.ges")
        XCTAssertEqual(
            diagnostics(builder).map(\.message),
            [
                "External type ':Box' has no constructor (size, lower). It has (lower, upper), (center, size).",
                "External type ':Disc' has no constructor (). It has (center, radius), (radius).",
                "External type ':HostStorage' has no constructor.",
            ]
        )
    }

    // A handle type imported by the host, alone or among others, or by the source compiles to the same bytes, debug sections included
    // between the first two.
    func testEveryRouteGivesTheSameBytes() throws {
        let body = "on Go(unit as @Unit) { emit Out(name: unit.name, title: unit.team.title, view: unit as :UnitDisplay) }\n"
        let set = try set()
        let alone = try GesProgramBuilder().withSchemas(set).withImports("@Unit").addScript(body, sourceName: "main.ges").compile()
        let standard = try GesProgramBuilder().withSchemas(set).withImports("engine.damage", "@Unit", "inbound Hit", ":Report").addScript(body, sourceName: "main.ges").compile()
        XCTAssertEqual(try alone.encode(), try standard.encode())
        let plain = try GesProgramBuilder().withSchemas(set).withImports("@Unit").withDebugInfo(.none).addScript(body, sourceName: "main.ges").compile()
        let written = try GesProgramBuilder().withSchemas(set).withDebugInfo(.none).addScript("import engine.world\nimport outbound Miss\n" + body, sourceName: "main.ges").compile()
        XCTAssertEqual(try plain.encode(), try written.encode())
    }

    // Conformance compares codes and places only. Each step that finds the closest declaration, with its text.
    func testWarningsNameTheClosestDeclaration() throws {
        var found = try warnings(
            ["inbound Hit partial leading (drone)", "outbound Fire, Orders"],
            """
            module main
            on Hit(part, damage) { emit Hit(part: #a) }
            on Hot() { emit Fire() }
            on Miss(x) { emit Orders(unit: 1, message: Fire(charge: #a)) }
            on Go(value) { emit Orders(units: 1) }
            on Hit as message { emit Miss() }
            on Far as message { emit Go(value: 1) }
            """
        )
        XCTAssertEqual(
            found,
            [
                "(2,1) No message reaches the handler Hit(part, damage). The closest is Hit(drone, part, _).",
                "(3,1) No message reaches the handler Hot(). The closest is Hit(drone, part, _).",
                "(3,17) Nothing takes the message Fire(). The closest is Fire(charge).",
                "(4,1) No message reaches the handler Miss(x). engine.damage declares Miss, but it is not imported inbound.",
                "(5,21) Nothing takes the message Orders(units). The closest is Orders(unit, message).",
                "(6,26) Nothing takes the message Miss(). The closest is Miss(x).",
                "(7,1) No message reaches the handler Far. This program does not send it; if the host does, a schema declares it and an inbound import brings it.",
            ]
        )
        found = try warnings(
            ["inbound Hit", "outbound Fire by name"],
            """
            module main
            on Hit(message) { if message is Fier(a) or message is Xylophone() { emit message } }
            on Somewhere() { }
            """
        )
        XCTAssertEqual(
            found,
            [
                "(2,1) No message reaches the handler Hit(message). The closest is Hit(part, _).",
                "(2,22) Nothing takes the message Fier(a). The closest is Fire.",
                "(2,44) Nothing takes the message Xylophone(). This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it.",
                "(3,1) No message reaches the handler Somewhere(). This program does not send it; if the host does, a schema declares it and an inbound import brings it.",
            ]
        )
    }

    // Each search compares a name with all declarations, so only the first 100 of a compilation look, in the order of the diagnostics.
    // What needs no search is still said.
    func testOnlyTheFirstFindingsLookForTheClosestDeclaration() throws {
        let handlers = (0..<60).map { "on Hit(a\($0)) { emit Fire(b\($0): 1) }\n" }.joined()
        let warnings = try warnings(["inbound Hit", "outbound Fire"], handlers + "on Miss(x) { }\n")
        XCTAssertEqual(warnings.count, 121)
        for index in 0..<100 { XCTAssertTrue(warnings[index].hasSuffix(index % 2 == 0 ? " The closest is Hit(part, _)." : " The closest is Fire(charge)."), warnings[index]) }
        for index in 100..<120 { XCTAssertTrue(warnings[index].hasSuffix(index % 2 == 0 ? Self.inboundWayOut : Self.outboundWayOut), warnings[index]) }
        XCTAssertTrue(warnings[120].hasSuffix(" engine.damage declares Miss, but it is not imported inbound."), warnings[120])
        let values = (0..<101).map { ":engine.math.near(a\($0): 1)" }.joined(separator: ", ")
        let calls = try errors([":engine.math"], "on Go(a) { emit Out(all: [\(values), :host.now()]) }\n")
        XCTAssertEqual(calls.count, 102)
        for index in 0..<100 { XCTAssertTrue(calls[index].hasSuffix(" The closest is :engine.math.near(a, b)."), calls[index]) }
        XCTAssertTrue(calls[100].hasSuffix(" A schema declares it, and an import brings it."), calls[100])
        XCTAssertTrue(calls[101].hasSuffix(" ges.host declares :host.now, but it is not imported."), calls[101])
        let imports = found(GesProgramBuilder().withSchemas(try set()), String(repeating: "import :Reprot\n", count: 101))
        XCTAssertEqual(imports.count, 101)
        for index in 0..<101 { XCTAssertEqual(imports[index].message.hasSuffix(" The closest is :Report."), index < 100, imports[index].message) }
    }

    // The error of a call no declaration has: the step that finds the closest one, and the way out where none is close. A closed
    // declaration reads like one that does not exist.
    func testUndeclaredCallsNameTheClosestDeclarationOrTheWayOut() throws {
        let source = """
            module main
            on Far as message { emit Go(value: :engine.math.near(a: 1)) }
            on initialization { emit Go(value: [:engine.maths.near(a: 1, b: 2), :other.near(a: 1), :other.nope(), :host.now()]) }
            """
        let wayOut = " A schema declares it, and an import brings it."
        XCTAssertEqual(
            try errors([":engine.math"], source),
            [
                "(2,36) No declaration has the extension :engine.math.near(a). The closest is :engine.math.near(a, b).",
                "(3,37) No declaration has the extension :engine.maths.near(a, b). The closest is :engine.math.near(a, b).",
                "(3,69) No declaration has the extension :other.near(a). The closest is :engine.math.near(a, b).",
                "(3,88) No declaration has the extension :other.nope()." + wayOut,
                "(3,103) No declaration has the extension :host.now(). ges.host declares :host.now, but it is not imported.",
            ]
        )
        XCTAssertEqual(
            try errors([], source, open: []),
            [
                "(2,36) No declaration has the extension :engine.math.near(a)." + wayOut,
                "(3,37) No declaration has the extension :engine.maths.near(a, b)." + wayOut,
                "(3,69) No declaration has the extension :other.near(a)." + wayOut,
                "(3,88) No declaration has the extension :other.nope()." + wayOut,
                "(3,103) No declaration has the extension :host.now()." + wayOut,
            ]
        )
        XCTAssertEqual(
            try errors([], source).first,
            "(2,36) No declaration has the extension :engine.math.near(a). engine.damage declares :engine.math.near, but it is not imported."
        )
    }

    // What the host does not open is never named, not even as the closest one; what is open but not imported is.
    func testWarningsNameNothingClosed() throws {
        let source = """
            module main
            import inbound Miss
            import outbound Miss
            import :engine.math
            on Hit(part) { }
            on Hot(part) { emit Fire(charge: #a) }
            """
        let texts = ["(5,1) No message reaches the handler Hit(part).", "(6,1) No message reaches the handler Hot(part)." + Self.inboundWayOut, "(6,21) Nothing takes the message Fire(charge)."]
        XCTAssertEqual(try warnings([], source, open: ["inbound Miss", "outbound Miss", ":engine.math"]), [texts[0] + Self.inboundWayOut, texts[1], texts[2] + Self.outboundWayOut])
        XCTAssertEqual(
            try warnings([], source, open: ["inbound DamageEvents", "outbound DamageEvents, Fire", ":engine.math"]),
            [texts[0] + " engine.damage declares Hit, but it is not imported inbound.", texts[1], texts[2] + " engine.damage declares Fire, but it is not imported outbound."]
        )
    }

    // The modules of GES are declared like every other one, and an error keeps the warnings.
    func testUndeclaredCallsKnowTheShippedModules() throws {
        let source = "on Go(a) { emit Out(all: [:host.now(), :geometry.area(a), :geometry.area(a, by: 1)]) }\n"
        XCTAssertEqual(try errors(["ges.geometry", "ges.host"], source), ["(1,59) No declaration has the extension :geometry.area(_, by). The closest is :geometry.area(_)."])
        let hint = " ges.geometry declares :geometry.area, but it is not imported."
        XCTAssertEqual(
            try errors(["ges.host"], source),
            ["(1,40) No declaration has the extension :geometry.area(_)." + hint, "(1,59) No declaration has the extension :geometry.area(_, by)." + hint]
        )
        let failed = GesProgramBuilder().withSchemas(try set()).withImports("inbound Hit").addScript("on Never { emit Out(value: missing) }\n", sourceName: "main.ges")
        XCTAssertThrowsError(try failed.compile())
        XCTAssertEqual(failed.warnings.map(\.code), [GesDiagnosticCodes.validateUnreachableHandler, GesDiagnosticCodes.validateUndeliverableSend])
    }

    // A program has the same bytes at every level.
    func testTheLevelOfMessagesChangesNoByte() throws {
        let source = "module main\nimport inbound Hit\non Hit as hit { emit Fire(charge: #a) }\non Relay(message) { emit message }\n"
        let set = try set()

        func builder(_ level: GesMessageStrictness) -> GesProgramBuilder { GesProgramBuilder().withSchemas(set).withMessageStrictness(level).addScript(source, sourceName: "main.ges") }

        let off = builder(.off)
        let expected = try off.compile().encode()
        XCTAssertTrue(off.warnings.isEmpty)
        let warn = builder(.warn)
        XCTAssertEqual(try warn.compile().encode(), expected)
        XCTAssertEqual(warn.warnings.map(\.code), [GesDiagnosticCodes.validateUndeliverableSend])
        XCTAssertEqual(try GesProgramBuilder().withSchemas(set).addScript(source, sourceName: "main.ges").compile().encode(), expected)
        let strict = builder(.error).withImports("outbound Fire").addScript("module main\non initialization { emit Relay(message: 1) }\n", sourceName: "start.ges")
        _ = try strict.compile()
        XCTAssertEqual(
            strict.warnings.map(\.message),
            [
                "The compiler cannot tell which message this sends, so nothing checks that it is taken. Send a message literal, a name bound once to one, or a name inside an 'if' that tests it, such as 'if message is Ping()'."
            ]
        )
        XCTAssertEqual(diagnostics(builder(.error)).count, 2)
    }

    // A tool's set stands beside that of the application: `from` tells them apart, a name both declare is the one of the application, and neither replaces the other.
    func testAToolAddsASetOfItsOwn() throws {
        let tool = try GesSchemaSet(parsing: "module tool.cli\nmessage Hit(code: :Number)\nmessage Stop()\n")

        func codes(_ source: String, _ imports: String...) throws -> [String] {
            let builder = GesProgramBuilder().withSchemas(try set()).withHostSchemas(tool).addScript(source, sourceName: "main.ges")
            for text in imports { builder.withImports(text) }
            return builder.validate().diagnostics.map(\.code)
        }

        XCTAssertEqual(try codes("on Hit(code) { }\non Stop() { }\n", "inbound Hit from tool.cli", "inbound Stop"), [])
        XCTAssertEqual(try codes("on Hit as hit { }\n", "inbound Hit"), [])
        XCTAssertEqual(try codes("on Hit as hit { }\n", "inbound Hit from engine.damage"), [])
        XCTAssertEqual(try codes("on Stop() { }\n"), [GesDiagnosticCodes.validateUnreachableHandler])
    }

    private func errors(_ imports: [String], _ source: String, open: [String]? = nil) throws -> [String] {
        let builder = GesProgramBuilder().withSchemas(try set(), open: open).withMessageStrictness(.off).addScript(source, sourceName: "main.ges")
        for text in imports { builder.withImports(text) }
        let errors = diagnostics(builder)
        XCTAssertTrue(builder.warnings.isEmpty)
        for error in errors {
            XCTAssertEqual(error.phase, .validate)
            XCTAssertEqual(error.code, GesDiagnosticCodes.validateUndeclaredExtension)
            XCTAssertEqual(error.symbolKind, .function)
        }
        return errors.map { "(\($0.sourceLocation?.line ?? 0),\($0.sourceLocation?.column ?? 0)) \($0.message)" }
    }

    private func warnings(_ imports: [String], _ source: String, open: [String]? = nil) throws -> [String] {
        let builder = GesProgramBuilder().withSchemas(try set(), open: open).addScript(source, sourceName: "main.ges")
        for text in imports { builder.withImports(text) }
        _ = try builder.compile()
        return builder.warnings.map { "(\($0.sourceLocation?.line ?? 0),\($0.sourceLocation?.column ?? 0)) \($0.message)" }
    }

    // The builder has one set; a later one replaces it together with what is open.
    func testALaterSetReplacesTheFirst() throws {
        let builder = GesProgramBuilder().withSchemas(try set(), open: []).addScript("import :Report\n", sourceName: "main.ges")
        XCTAssertEqual(diagnostics(builder).map(\.code), [GesDiagnosticCodes.validateImportNotOpen])
        XCTAssertNoThrow(try builder.withSchemas(try set()).compile())
        builder.withSchemas(try GesSchemaSet(parsing: "schema :Other as { a: :Number }"))
        XCTAssertEqual(diagnostics(builder).map(\.code), [GesDiagnosticCodes.validateUnknownImport])
        XCTAssertTrue(builder.validate().imports.schemas.isEmpty)
    }

    // The import that brings a second type of a name is what clashes, a standard import at its place in the list. Only a module of GES
    // can meet a type of the set.
    func testAShippedTypeClashesAtTheImport() throws {
        let set = try GesSchemaSet(parsing: "schema :HostStorage as { a: :Number }\nschema :Team as { a: :Number }")
        let written = diagnostics(GesProgramBuilder().withSchemas(set).withImports(":HostStorage").addScript("module main\nimport :Team\nimport ges.host\n", sourceName: "main.ges"))
        XCTAssertEqual(written.map(\.code), [GesDiagnosticCodes.validateDuplicateType])
        XCTAssertEqual(place(written.first), "main.ges(3,8)")
        let standard = diagnostics(GesProgramBuilder().withSchemas(set).withImports(":HostStorage", "ges.host").addScript("module main\n", sourceName: "main.ges"))
        XCTAssertEqual(place(standard.first), "imports(2,1)")
    }

    private static let fleet = """
        schema :TeamState as { title: :Text }
        schema :ShipState as { name: :Text, owner: @Team }
        schema :LogState as { text: :Text }
        handle @Team of :TeamState with id :Number integer between 0 and 9
        handle @Ship of :ShipState with id :Number integer between 0 and 9
        handle @Log of :LogState keyed by @Ship
        """

    private static let rename = "module main\nimport @Ship\non Go(ship as @Ship) { transaction { set ship.name to 'x' } }\n"

    // A mark holds whether the host or only the source imports the type, before or after the set is given; a later call replaces the
    // marks of the names it gives and no others.
    func testAccessMarksHoldForWhatSourcesImport() throws {
        let set = try GesSchemaSet(parsing: Self.fleet)
        let refused = [GesDiagnosticCodes.validateInvalidVerb]
        XCTAssertEqual(codes(GesProgramBuilder().withSchemas(set).withHandleAccess(.readOnly, for: ["Ship"]), Self.rename), refused)
        XCTAssertEqual(codes(GesProgramBuilder().withHandleAccess(.cached, for: ["Team", "Ship"]).withSchemas(set), Self.rename), refused)
        let standard = GesProgramBuilder().withSchemas(set).withImports("@Ship").withHandleAccess(.readOnly, for: ["Ship"])
        XCTAssertEqual(codes(standard, Self.rename.replacingOccurrences(of: "import @Ship\n", with: "")), refused)
        XCTAssertEqual(codes(GesProgramBuilder().withSchemas(set), Self.rename), [])
        let marked = GesProgramBuilder().withSchemas(set).withImports("@Log").withHandleAccess(.readOnly, for: ["Ship", "Log"]).withHandleAccess(.writable, for: ["Ship"])
        XCTAssertEqual(codes(marked, Self.rename + "on Write(log as @Log) { transaction { set log.text to 'x' } }\n"), refused)
        XCTAssertEqual(codes(GesProgramBuilder().withSchemas(set).withHandleAccess(.readOnly, for: ["Ship"]).withHandleAccess(.unknown, for: ["Ship"]), Self.rename), [])
    }

    // The mark of a type is not one of its root.
    func testAnAccessMarkLeavesTheRootAlone() throws {
        XCTAssertEqual(codes(GesProgramBuilder().withSchemas(try GesSchemaSet(parsing: Self.fleet)).withImports("@Log").withHandleAccess(.readOnly, for: ["Log"]), Self.rename), [])
    }

    // A mark of a type that the compilation does not import, or that no set declares, is neither an error nor a warning, and nothing a
    // script is told depends on it: not even that a type the host does not open exists.
    func testAMarkOfATypeThatIsNotImportedHasNoEffect() throws {
        let set = try GesSchemaSet(parsing: Self.fleet)
        let quiet = GesProgramBuilder().withHandleAccess(.readOnly, for: ["Ship", "Nowhere", ""]).withMessageStrictness(.off).addScript("on Go { emit Out() }\n")
        _ = try quiet.compile()
        XCTAssertTrue(quiet.warnings.isEmpty)
        _ = try quiet.withSchemas(set).withImports("@Team").compile()
        XCTAssertTrue(quiet.warnings.isEmpty)
        XCTAssertEqual(quiet.validate().imports.handleTypes.map(\.name), ["Team"])
        for source in [
            "import @Ship\non Go(ship as @Ship) { transaction { set ship.owner.title to 'x' } }\n",
            "import @Ship\non Go(ship as @Ship) { emit Out(title: ship.owner.title, id: ship.owner.@id) }\n",
            "import @Ship\non Go(team as @Team) { transaction { set team.title to 'x' } }\n",
            "import @Ship\non changeRequest(request) for @Team { accept }\n",
            "import @Tea\n",
            "import @Team\n",
        ] {
            let plain = texts(GesProgramBuilder().withSchemas(set, open: ["@Ship"]), source)
            let marked = texts(GesProgramBuilder().withSchemas(set, open: ["@Ship"]).withHandleAccess(.readOnly, for: ["Team"]), source)
            XCTAssertEqual(plain, marked, source)
            if !source.contains("@Team") { XCTAssertFalse(marked.contains("Team"), marked) }
        }
    }

    private func codes(_ builder: GesProgramBuilder, _ source: String) -> [String] { found(builder, source).map(\.code) }

    private func texts(_ builder: GesProgramBuilder, _ source: String) -> String { (found(builder, source) + builder.warnings).map { "\($0)" }.joined(separator: "\n") }

    private func found(_ builder: GesProgramBuilder, _ source: String) -> [GesDiagnostic] {
        do {
            _ = try builder.addScript(source, sourceName: "main.ges").compile()
            return []
        } catch let error as GesCompileError {
            return error.diagnostics
        } catch {
            XCTFail("\(error)")
            return []
        }
    }
}
