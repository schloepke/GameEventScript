// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import GameEventScriptSwiftBridge
import XCTest

/// The native API of failures: creation, reads, bridge conversions and the result of an extension. What scripts do with
/// failures belongs to the conformance suites runtime/failures.md and runtime/failures-transactions.md. Mirrors the C# tests
/// (GesFailureValueTests).
final class FailureValueTests: XCTestCase {
    private static let longTag = "aLongReasonOfAFailure"
    private static var details: GesValue { .map([(key: "cell", value: .integer(7))]) }

    func testAFailureIsANothingWithAReason() throws {
        let details = Self.details
        for tag in ["noPath", Self.longTag] {
            for value in [try GesValue.failure(tag), try .failure(tag, details: details), try .failure(try GesTagName(tag), details: details)] {
                XCTAssertEqual(value.valueKind, .nothing)
                XCTAssertTrue(value.isFailure)
                XCTAssertTrue(value.isNothing)
                XCTAssertFalse(value.hasValue)
                XCTAssertEqual(value.failureTag, tag)
                XCTAssertEqual(value.description, "nothing")
                XCTAssertEqual(value, .nothing)
                XCTAssertEqual(value.hashValue, GesValue.nothing.hashValue)
                XCTAssertEqual(value, try .failure("other"))
            }
            XCTAssertTrue(try GesValue.failure(tag).failureDetails.isNothing)
            XCTAssertEqual(try GesValue.failure(tag, details: details).failureDetails, details)
            let record = try GesValue.record(typeName: "Reason", [(key: "a", value: .integer(1))])
            XCTAssertEqual(try GesValue.failure(tag, details: record).failureDetails, record)
        }
    }

    func testOtherValuesAreNoFailures() throws {
        for value in [GesValue.nothing, try .tag("noPath"), .text("noPath"), .integer(3), Self.details] {
            XCTAssertFalse(value.isFailure)
            XCTAssertNil(value.failureTag)
            XCTAssertTrue(value.failureDetails.isNothing)
        }
    }

    func testInvalidTagsAndDetailsAreRefused() throws {
        for tag in ["", "NoPath", "#noPath", "no_path", "a b"] { XCTAssertThrowsError(try GesValue.failure(tag)) }
        for details in [GesValue.integer(1), .list([.integer(1)])] { XCTAssertThrowsError(try GesValue.failure("noPath", details: details)) }
        let nested = try GesValue.failure("noPath", details: .failure("inner")).failureDetails
        XCTAssertTrue(nested.isNothing && !nested.isFailure)
    }

    func testOptionalsReadAFailureAsNil() throws {
        XCTAssertNil(try GesBridgeValueConversion.decode(.failure("noPath"), as: Int?.self))
        XCTAssertThrowsError(try GesBridgeValueConversion.decode(.failure("noPath"), as: Int.self))
        XCTAssertEqual(try GesBridgeValueConversion.decode(.failure("noPath"), as: GesValue.self).failureTag, "noPath")
    }

    private final class Failing: GesExtensionRegistry, GesExtensionFunction {
        func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? { self }

        func invoke(_ call: GesExtensionCall) throws {
            XCTAssertThrowsError(try call.setFailure("NoTag"))
            if call.arguments[0].asInteger == 1 { try call.setFailure("noPath", details: FailureValueTests.details) } else { try call.setFailure(FailureValueTests.longTag) }
        }
    }

    func testAnExtensionGivesAFailure() throws {
        let host = try GameEventScriptHost.makeBuilder().withExtensionRegistry(Failing()).build()
        let schemas = try GesSchemaSet(parsing: "extension :app { function path(_ value: :Number) → :Number }")
        _ = try host.load(try GesProgramBuilder().withSchemas(schemas).withImports(":app").addScript("on Start() { let x be :app.path(1); emit Done(a: failure of x, b: failure details of x, c: failure of :app.path(2)) }").compile())
        var seen: GameEventScriptMessage?
        _ = try host.subscribe(.init(name: "Done", parameters: ["a", "b", "c"])) { message, _ in seen = message }
        _ = try host.startForTest()
        XCTAssertTrue(try host.receive(.init(name: "Start")))
        _ = try host.runToCompletion()
        let arguments = try XCTUnwrap(seen).arguments
        XCTAssertEqual(arguments[0], try .tag("noPath"))
        XCTAssertEqual(arguments[1], Self.details)
        XCTAssertEqual(arguments[2], try .tag(Self.longTag))
    }
}
