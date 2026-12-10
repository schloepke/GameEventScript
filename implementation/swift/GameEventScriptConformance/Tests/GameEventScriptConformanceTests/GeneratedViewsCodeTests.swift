// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/views.gess: models that hold type values, handlers, handler
/// sets and values whose type another field decides, read from documents that write them as bare names.
final class GeneratedViewsCodeTests: XCTestCase {
    private func signature(_ name: String, _ labels: String...) -> GesMessageSignature { try! GesMessageSignature(name: name, parameters: labels) }

    private func type(_ text: String) -> GesTypeReference { try! GesTypeReference(parsing: text) }

    private let viewDocument = """
        :Schema(:UI_View)
        source: @Generator
        actions: GeneratorActions
        state: [[name: "boost", type: :Boolean, initial: true]]
        body: [
          send: SetLevel(level)
          arguments: [[name: level, value: 50%]]
          children: [[path: level, initial: 20%], [path: boost]]
        ]

        """

    func testModelsReadDocumentsWithBareNames() throws {
        let view = try ViewsModel.UI_View(document: viewDocument)
        XCTAssertEqual(view.source, type("@Generator"))
        XCTAssertEqual(view.actions, [signature("SetLevel", "level"), signature("Stop")])
        XCTAssertEqual(view.state?[0].type, type(":Boolean"))
        XCTAssertEqual(view.state?[0].initial?.toValue(), .boolean(true))
        XCTAssertEqual(view.body.send, signature("SetLevel", "level"))
        XCTAssertEqual(view.body.arguments?[0].value.toValue(), .percentage(0.5))
        XCTAssertEqual(view.body.children?[0].path, "level")
        XCTAssertEqual(view.body.children?[0].initial?.toValue(), .percentage(0.2))
        XCTAssertNil(view.body.children?[1].initial)

        var again = try ViewsModel.UI_View(gesValue: view.toGesValue())
        XCTAssertEqual(again, view)
        XCTAssertEqual(again.hashValue, view.hashValue)
        again.actions?.reverse()
        XCTAssertNotEqual(again, view)
    }

    func testDocumentsCheckWhatTheirAnchorsSelect() {
        func failure(_ from: String, _ to: String) -> [String] {
            do {
                _ = try ViewsModel.UI_View(document: viewDocument.replacingOccurrences(of: from, with: to))
                XCTFail("expected a document error")
                return []
            } catch {
                return [error.code, "\(error.line)", "\(error.column)"]
            }
        }

        XCTAssertEqual(failure("[path: level, initial: 20%]", "[path: level, initial: true]"), ["document.fieldType", "8", "37"])
        XCTAssertEqual(failure("arguments: [[name: level, value: 50%]]", "arguments: []"), ["document.missingArgument", "7", "14"])
    }

    func testRecordsConvertTypeValuesAndHandlers() throws {
        let binding = ViewsModel.UI_Binding(
            kind: type("@Generator"),
            event: signature("Stop"),
            events: [signature("Stop"), signature("SetLevel", "level")],
            held: try GesDataValue(.integer(3))
        )
        let value = binding.toGesValue()
        XCTAssertEqual(value["kind"], .type(type("@Generator")))
        XCTAssertEqual(value["events"], try .handlerSet([signature("Stop"), signature("SetLevel", "level")]))
        XCTAssertEqual(try ViewsModel.UI_Binding(gesValue: value), binding)

        let wrong: GesValue = .record(typeName: "UI_Binding", [("kind", .text("@Generator")), ("event", value["event"]), ("events", value["events"]), ("held", .integer(3))])
        XCTAssertThrowsError(try ViewsModel.UI_Binding(gesValue: wrong)) { error in
            XCTAssertEqual((error as? GesWireError)?.code, GesWireError.typeMismatch)
            XCTAssertEqual((error as? GesWireError)?.path, "kind")
        }
    }

    func testDataValuesHoldNoExternalValues() throws {
        let external = ViewsModel.UI_Binding(kind: type(":Number"), event: signature("Stop")).externalValue()
        XCTAssertThrowsError(try GesDataValue(.list([external])))
        XCTAssertNil(GesDataValue(value: external))
        XCTAssertEqual(GesDataValue.nothing, GesDataValue())
        XCTAssertEqual(GesDataValue.nothing.toValue(), .nothing)
        XCTAssertEqual(try GesDataValue(.integer(3)).description, "3")
    }

    /// Codable goes over the value-object JSON form of type values, handlers and data values.
    func testCodableRoundTripsTypeValues() throws {
        let binding = ViewsModel.UI_Binding(
            kind: type("@Generator"),
            event: signature("SetLevel", "level"),
            events: [signature("Stop")],
            held: try GesDataValue(.text("x"))
        )
        XCTAssertEqual(try JSONDecoder().decode(ViewsModel.UI_Binding.self, from: JSONEncoder().encode(binding)), binding)
        XCTAssertEqual(try JSONDecoder().decode(GesValue.self, from: JSONEncoder().encode(type(":Quantity(m)"))), .type(type(":Quantity(m)")))
        XCTAssertThrowsError(try JSONDecoder().decode(GesTypeReference.self, from: JSONEncoder().encode(signature("Stop"))))
        XCTAssertThrowsError(try JSONDecoder().decode(GesMessageSignature.self, from: JSONEncoder().encode(type(":Number"))))
    }
}
