// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import XCTest

@testable import GameEventScriptRuntime

/// Code generated from conformance/fixtures/SchemaGeneration/failures.gess: failures in wire records, where one with details is
/// a record of its tag and its details, and in models, which hold a tag or a GesModelFailure.
final class GeneratedFailuresCodeTests: XCTestCase {
    private func makeOrder() -> FailuresWire.Order {
        let order = FailuresWire.Order()
        order.id = 7
        order.target = .failure
        order.targetFailure = .gone
        order.path = .failure
        order.pathFailure.tag = .tooFar
        order.pathFailure.hasDetails = true
        order.pathFailure.details.cell = 9
        order.pathFailure.details.hasNote = true
        order.pathFailure.details.note = "wall"
        order.price = .failure
        order.priceFailure.tag = .tooExpensive
        order.priceFailure.detailsOptional = lack(12)
        order.wish = .failure
        order.wishFailure = .late
        order.quote = .failure
        order.quoteFailure.tag = .sold
        order.speed = .quantity
        order.speedQuantity = 2.5
        let (first, second) = (FailuresWire.Order.StepsItem(), FailuresWire.Order.StepsItem())
        first.value = .boolean
        first.valueBoolean = true
        second.value = .failure
        order.steps = [first, second]
        return order
    }

    private func lack(_ missing: Int64) -> FailuresWire.Lack {
        var lack = FailuresWire.Lack()
        lack.missing = missing
        return lack
    }

    func testFailuresRoundTripThroughBytesAndValues() throws {
        let order = makeOrder()
        order.hasBest = true
        order.best = .failure
        let bytes = try order.encoded()
        // The bytes of the C# and TypeScript tests.
        XCTAssertEqual(bytes.map { String(format: "%02x", $0) }.joined(), "077b427217c6c63603cb363200")
        let read = FailuresWire.Order()
        _ = try read.read(from: bytes)
        XCTAssertTrue(try read.wireEquals(order))
        XCTAssertEqual(read.pathFailure.tag, .tooFar)
        XCTAssertEqual(read.pathFailure.details.note, "wall")
        XCTAssertEqual(read.priceFailure.detailsOptional?.missing, 12)
        XCTAssertNil(read.quoteFailure.detailsOptional)

        let value = try read.toGesValue()
        let fields = try XCTUnwrap(value.asMap)
        let target = try XCTUnwrap(fields.get("target"))
        XCTAssertTrue(target.isNothing)
        XCTAssertEqual(target.failureTag, "gone")
        let path = try XCTUnwrap(fields.get("path"))
        XCTAssertEqual(path.failureTag, "tooFar")
        XCTAssertEqual(path.failureDetails.asMap?.get("cell"), .integer(9))
        XCTAssertEqual(fields.get("wish")?.failureTag, "late")
        XCTAssertEqual(fields.get("best")?.failureTag, "closed")
        let copy = FailuresWire.Order()
        try copy.read(gesValue: value)
        XCTAssertEqual(bytes, try copy.encoded())

        // The model converts the value the same way, and gives an equal one, lazily and at once.
        let model = try FailuresModel.Order(gesValue: value)
        XCTAssertEqual(model.target, .failure(.gone))
        XCTAssertEqual(model.path, .failure(GesModelFailure(.tooFar, details: FailuresModel.Obstacle(cell: 9, note: "wall"))))
        XCTAssertEqual(model.wish, .late)
        XCTAssertEqual(model.steps[1], .failure(GesModelFailure(.blocked)))
        XCTAssertEqual(model.quote, .failure(GesModelFailure(.sold)))
        XCTAssertEqual(model.best, .failure(GesModelFailure(.closed)))
        XCTAssertEqual(try value.json(), try model.toGesValue().json())
        XCTAssertEqual(try value.json(), try model.toStoredValue().json())
        XCTAssertEqual(model, try FailuresModel.Order(gesValue: model.toGesValue()))
        XCTAssertEqual(model, try JSONDecoder().decode(FailuresModel.Order.self, from: JSONEncoder().encode(model)))
    }

    func testAReasonDistinguishesRecordsAndModels() throws {
        let first = makeOrder()
        let second = makeOrder()
        second.targetFailure = .unseen
        XCTAssertFalse(try first.wireEquals(second))
        let details = makeOrder()
        details.priceFailure.detailsOptional = lack(13)
        XCTAssertFalse(try first.wireEquals(details))
        let model = try FailuresModel.Order(gesValue: first.toGesValue())
        XCTAssertNotEqual(model, try FailuresModel.Order(gesValue: second.toGesValue()))
        XCTAssertNotEqual(model, try FailuresModel.Order(gesValue: details.toGesValue()))
    }

    func testDeltasChangeTheTagAndTheDetails() throws {
        let baseline = makeOrder()
        let changes: [(FailuresWire.Order) -> Void] = [
            { $0.targetFailure = .unseen },
            { $0.pathFailure.tag = .blocked },
            { $0.pathFailure.details.cell = 10 },
            { $0.pathFailure.hasDetails = false },
            { $0.path = .nothing },
            { $0.priceFailure.detailsOptional = nil },
            { $0.wish = .nothing },
            { $0.steps[1].valueFailure.hasDetails = true },
            { next in
                next.quote = .number
                next.quoteNumber = 4
            },
            { next in
                next.hasBest = true
                next.best = .failure
            },
        ]
        let fixture = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../conformance/fixtures/SchemaGeneration/failures.gess").standardized
        let bound = try GesSchemaSet(sources: [GesSchemaSource(name: "failures.gess", text: String(contentsOf: fixture, encoding: .utf8))]).schema("Order").bind()
        let base = try baseline.encoded()
        for change in changes {
            let next = makeOrder()
            change(next)
            let delta = try next.deltaEncoded(against: baseline)
            let read = FailuresWire.Order()
            _ = try read.readDelta(from: delta, against: baseline)
            XCTAssertTrue(try read.wireEquals(next))
            // The generated delta is that of the schema.
            let record = try next.encoded()
            var buffer = [UInt8](repeating: 0, count: 256)
            let length = try record.withUnsafeBytes { record in
                try base.withUnsafeBytes { base in try buffer.withUnsafeMutableBytes { try GesSchemaDelta.encode(bound, record: record, baseline: base, into: $0) } }
            }
            XCTAssertEqual(Array(buffer[..<length]), delta)
        }
    }

    func testMessagesCarryAFailure() throws {
        let answered = FailuresModel.Answered(order: 3, result: .failure(GesModelFailure(.refused, details: FailuresModel.Obstacle(cell: 1))))
        let message = answered.toMessage()
        XCTAssertEqual(message.arguments[1].failureTag, "refused")
        XCTAssertEqual(answered, try FailuresModel.Answered(message: message))
        let wire = FailuresWire.Answered()
        try wire.read(message: message)
        XCTAssertEqual(wire.resultFailure.tag, .refused)
        XCTAssertEqual(answered, try FailuresModel.Answered(message: wire.toMessage()))
        let plain = FailuresModel.Answered(order: 3, result: .lack(FailuresModel.Lack(missing: 2)))
        XCTAssertEqual(plain, try FailuresModel.Answered(message: plain.toMessage()))
    }

    func testOtherReasonsAreRefused() throws {
        let fields = try XCTUnwrap(makeOrder().toGesValue().asMap)

        func with(_ name: String, _ value: GesValue) -> GesValue {
            .record(typeName: "Order", keys: fields.entries.map(\.key), values: fields.entries.map { $0.key == name ? value : $0.value })
        }

        for value in [try GesValue.failure("lost"), try GesValue.failure("gone", details: .map(keys: ["cell"], values: [.integer(1)])), .nothing] {
            XCTAssertThrowsError(try FailuresModel.Order(gesValue: with("target", value))) { XCTAssertTrue($0 is GesWireError) }
        }
        XCTAssertNil(try FailuresModel.Order(gesValue: with("path", .nothing)).path)
        // A closed tag set without details refuses the tag at its place.
        XCTAssertThrowsError(try FailuresWire.Order().read(gesValue: with("target", GesValue.failure("lost")))) { error in
            XCTAssertEqual((error as? GesWireError)?.code, GesWireError.unknownTag)
            XCTAssertEqual((error as? GesWireError)?.path, "target:Failure")
        }
    }

    func testModelsReadTheirDocuments() throws {
        let text = ":Schema(:Remark)\ncause: :Failure(#blocked, [cell: 3])\ntext: :Failure(#anything)\n"
        let remark = try FailuresModel.Remark(document: text)
        XCTAssertEqual(remark.text, .failure("anything"))
        XCTAssertEqual(remark.cause, GesModelFailure("blocked", details: FailuresModel.Obstacle(cell: 3)))
        XCTAssertEqual(try remark.document(), text)
        XCTAssertThrowsError(try FailuresModel.Remark(document: text.replacingOccurrences(of: "#anything", with: "#anything, [cell: 1]"))) { error in
            XCTAssertEqual((error as? GesDocumentError)?.code, "document.fieldType")
        }
    }
}
