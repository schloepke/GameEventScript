// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import GameEventScriptSwiftBridge
import XCTest

final class ValueTests: XCTestCase {
    func testScalarConversionsAndExactIntegerBoundaries() throws {
        for value: Int64 in [.min, .max, 0, 9_007_199_254_740_993] { XCTAssertEqual(try Int64.fromGesValue(value.toGesValue()), value) }
        XCTAssertEqual(try GesBridgeValueConversion.decode(.boolean(true), as: Bool.self), true)
        XCTAssertEqual(try GesBridgeValueConversion.encode("e\u{301}"), .text("e\u{301}"))
        XCTAssertEqual(try UInt64.fromGesValue(.integer(.max)), UInt64(Int64.max))
        XCTAssertThrowsError(try UInt64.max.toGesValue())
        XCTAssertThrowsError(try UInt64.fromGesValue(.float(9_223_372_036_854_775_808)))
        XCTAssertThrowsError(try UInt.fromGesValue(.integer(-1)))
        XCTAssertThrowsError(try Int8.fromGesValue(.integer(128)))
        XCTAssertThrowsError(try Int.fromGesValue(.float(1.5)))
        XCTAssertThrowsError(try Int64.fromGesValue(.float(.infinity)))
    }

    func testFloatingConversionRejectsPrecisionLossAndPreservesFactoryNormalization() throws {
        XCTAssertEqual(try Double.fromGesValue(.integer(42)), 42)
        XCTAssertEqual(try Float.fromGesValue(.float(0.5)), 0.5)
        XCTAssertEqual(try Double.fromGesValue(Double.infinity.toGesValue()), .infinity)
        XCTAssertEqual(try Float.fromGesValue(.float(.infinity)), .infinity)
        XCTAssertThrowsError(try Double.fromGesValue(.integer(.max)))
        XCTAssertThrowsError(try Float.fromGesValue(.float(0.1)))
        XCTAssertTrue(Double.nan.toGesValue().isNothing)
        XCTAssertThrowsError(try Double.fromGesValue(.nothing))
    }

    func testNativeConversionIsStrictAndGesValuePreservesSpecializedKinds() throws {
        XCTAssertThrowsError(try String.fromGesValue(.integer(1)))
        XCTAssertThrowsError(try String.fromGesValue(.tag("ready")))
        XCTAssertThrowsError(try Bool.fromGesValue(.text("true")))
        XCTAssertThrowsError(try Double.fromGesValue(.percentage(0.1)))
        XCTAssertThrowsError(try Int.fromGesValue(.integer(3, unit: .meter)))
        for value in [GesValue.percentage(0.1), .integer(3, unit: .meter), .dice([2, 5]), .nothing] { XCTAssertEqual(try GesBridgeValueConversion.decode(value, as: GesValue.self), value) }
    }

    func testDateAndTimeValuesConvertOnlyToTheirOwnKind() throws {
        let instant = try XCTUnwrap(GesInstant("2026-12-16T09:30:00.250Z"))
        let dateTime = try XCTUnwrap(GesDateTime("2026-12-16T10:30"))
        let date = try XCTUnwrap(GesDate("2026-12-16"))
        let time = try XCTUnwrap(GesTime("10:30"))
        let week = try XCTUnwrap(GesYearWeek("2026-W51"))
        let month = try XCTUnwrap(GesYearMonth("2026-12"))
        let duration = try XCTUnwrap(GesDuration("P1M2DT3H"))
        XCTAssertEqual(try GesInstant.fromGesValue(instant.toGesValue()), instant)
        XCTAssertEqual(try GesDateTime.fromGesValue(dateTime.toGesValue()), dateTime)
        XCTAssertEqual(try GesDate.fromGesValue(date.toGesValue()), date)
        XCTAssertEqual(try GesTime.fromGesValue(time.toGesValue()), time)
        XCTAssertEqual(try GesYearWeek.fromGesValue(week.toGesValue()), week)
        XCTAssertEqual(try GesYearMonth.fromGesValue(month.toGesValue()), month)
        XCTAssertEqual(try GesDuration.fromGesValue(duration.toGesValue()), duration)
        XCTAssertEqual(try GesBridgeValueConversion.encode([date, nil] as [GesDate?]), .list([.date(date), .nothing]))
        XCTAssertThrowsError(try GesDate.fromGesValue(dateTime.toGesValue()))
        XCTAssertThrowsError(try GesInstant.fromGesValue(dateTime.toGesValue()))
        XCTAssertThrowsError(try GesTime.fromGesValue(.text("10:30")))
        XCTAssertThrowsError(try GesDuration.fromGesValue(.integer(1)))
    }

    func testNestedCollectionsAndOptionalValuesAreSnapshots() throws {
        var values: [String: [Int?]] = ["z": [1, nil], "a": [2]]
        let encoded = try values.toGesValue()
        values["z"] = [8]
        XCTAssertEqual(encoded.asMap.map { map in (0..<map.length).map { map.key(at: $0) } }, ["a", "z"])
        XCTAssertEqual(try [String: [Int?]].fromGesValue(encoded), ["z": [1, nil], "a": [2]])
        let optionalMap = try [String: Int?].fromGesValue(.map(keys: ["x"], values: [.nothing]))
        XCTAssertEqual(optionalMap.count, 1)
        XCTAssertNotNil(optionalMap.index(forKey: "x"))
        XCTAssertNil(try Int?.fromGesValue(.nothing))
        XCTAssertThrowsError(try [Int].fromGesValue(.list([.text("1")])))
    }

    func testEmptyArraysKeepTheirKind() throws {
        // A dynamic cast of an empty array succeeds for any element type, so the static element type must decide.
        XCTAssertEqual(try [Int]().toGesValue().valueKind, .list)
        XCTAssertEqual(try [String]().toGesValue().valueKind, .list)
        XCTAssertEqual(try [UInt8]().toGesValue().valueKind, .bytes)
        XCTAssertEqual(try [String].fromGesValue(try [String]().toGesValue()), [])
        XCTAssertEqual(try [UInt8].fromGesValue(try [UInt8]().toGesValue()), [])
    }

    func testDictionaryDecodeRejectsCanonicalEquivalenceCollisions() throws {
        let value = GesValue.map(keys: ["é", "e\u{301}"], values: [.integer(1), .integer(2)])
        XCTAssertEqual(value.length, 2)
        XCTAssertThrowsError(try [String: Int].fromGesValue(value)) { guard case GesBridgeConversionError.dictionaryKeyCollision = $0 else { return XCTFail("\($0)") } }
        XCTAssertThrowsError(try [String: Int].fromGesValue(.record(typeName: "Thing", keys: [], values: [])))
    }
}
