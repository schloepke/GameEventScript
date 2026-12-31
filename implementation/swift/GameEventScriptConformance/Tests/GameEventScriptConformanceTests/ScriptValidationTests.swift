// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

// What only the API of a validation shows; the findings belong to the corpus.
final class ScriptValidationTests: XCTestCase {
    private static let faulty = "import inbound Hit from game\non Never(a) { emit Out(value: missing) }\non Go { emit Out(value: $missing) }\n"

    private func builder(_ source: String) throws -> GesProgramBuilder {
        GesProgramBuilder().withSchemas(try GesSchemaSet(parsing: "module game\nmessage Hit(a: :Number)\n")).addScript(source, sourceName: "main.ges")
    }

    private func errors(_ compile: () throws -> GameEventScriptProgram) -> [GesDiagnostic] {
        do {
            _ = try compile()
            return []
        } catch { return (error as? GesCompileError)?.diagnostics ?? [] }
    }

    private func texts(_ diagnostics: [GesDiagnostic]) -> [String] { diagnostics.map { String(describing: $0) } }

    // A script, `open` or `imports` with any error gives a result; compiling it throws its errors only.
    func testValidateReportsInsteadOfThrowing() throws {
        for source in ["", "on", "on A { emit", "\"", "import", "import :No", "\u{1}", Self.faulty] {
            let builder = try builder(source).withImports("import", "ges.no")
            let validation = builder.validate()
            XCTAssertTrue(validation.hasErrors, source)
            XCTAssertEqual(texts(errors { try builder.compile(validation) }), texts(validation.diagnostics.filter { $0.severity == .error }))
        }
        XCTAssertFalse(GesProgramBuilder().validate().hasErrors)
    }

    // One list holds errors and warnings by position; the error holds the errors, and the warnings remain after it.
    func testAFailureKeepsItsWarnings() throws {
        let builder = try builder(Self.faulty)
        XCTAssertEqual(errors { try builder.compile() }.map(\.code), [GesDiagnosticCodes.validateUnresolvedVariable, GesDiagnosticCodes.validateUnresolvedConstant])
        XCTAssertEqual(builder.warnings.map(\.code), [2, 3].flatMap { _ in [GesDiagnosticCodes.validateUnreachableHandler, GesDiagnosticCodes.validateUndeliverableSend] })
        XCTAssertEqual(builder.warnings.map { $0.sourceLocation?.line }, [2, 2, 3, 3])
        XCTAssertEqual(builder.validate().diagnostics.map { $0.sourceLocation?.line }, [2, 2, 2, 3, 3, 3])
        XCTAssertTrue(builder.warnings.allSatisfy { $0.severity == .warning })
    }

    // A validation gives the bytes of compile, also later and again, and belongs to its builder.
    func testAValidationCompilesWhatItChecked() throws {
        let builder = try builder("on Go(a) { emit Out(value: a) }\n")
        let validation = builder.validate()
        let expected = try builder.compile().encode()
        builder.addScript("on Later { emit }\n", sourceName: "later.ges")
        XCTAssertEqual(try builder.compile(validation).encode(), expected)
        XCTAssertEqual(try builder.compile(validation).encode(), expected)
        var options = GesCompileOptions()
        options.debugInfo = .none
        XCTAssertNil(try builder.compile(validation, options: options).sourceArchive)
        XCTAssertTrue(builder.validate().hasErrors)
        XCTAssertThrowsError(try GesProgramBuilder().compile(validation)) { XCTAssertTrue($0 is GesApiError) }
    }

    // The same sources give the same list, whatever order hash tables have.
    func testRepeatedValidationsAgree() throws {
        let source = (0..<60).map { "on M\($0)(a) { emit Out(value: f\($0)(a), other: g\($0)()) }\nfunction f\($0)(_ x) be f\(($0 + 1) % 60)(x)\n" }.joined()
        let first = texts(try builder(source).validate().diagnostics)
        for _ in 0..<5 { XCTAssertEqual(texts(try builder(source).validate().diagnostics), first) }
        XCTAssertEqual(first.count, 181)
    }
}
