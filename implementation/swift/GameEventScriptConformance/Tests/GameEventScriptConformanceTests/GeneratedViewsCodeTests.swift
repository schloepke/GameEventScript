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
        // The printed document writes the values its fields read by name bare and reads back to an equal model.
        XCTAssertEqual(try ViewsModel.UI_View(document: try view.document()), view)
        XCTAssertEqual(view.source, type("@Generator"))
        XCTAssertEqual(view.actions?.signatures, [signature("SetLevel", "level"), signature("Stop")])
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
        again.actions = try GesHandlerSet(again.actions!.reversed())
        XCTAssertNotEqual(again, view)
    }

    func testOptionalListsStayAbsentUnlessGiven() throws {
        // An absent covering List is not checked against its handler, a present empty one is, so models keep them apart.
        let absent = ViewsModel.UI_Node()
        XCTAssertNil(absent.arguments)
        XCTAssertEqual(absent.toGesValue()["arguments"], .nothing)
        XCTAssertNil(try ViewsModel.UI_Node(gesValue: absent.toGesValue()).arguments)
        let empty = ViewsModel.UI_Node(arguments: [])
        XCTAssertEqual(empty.toGesValue()["arguments"], .list([]))
        XCTAssertEqual(try ViewsModel.UI_Node(gesValue: empty.toGesValue()).arguments, [])
        XCTAssertNotEqual(absent, empty)
        XCTAssertEqual(try ViewsModel.UI_Node(gesValue: absent.toGesValue()), absent)
        XCTAssertEqual(try ViewsModel.UI_Node(gesValue: empty.toGesValue()), empty)
        XCTAssertNil(try ViewsModel.UI_View(document: viewDocument.replacingOccurrences(of: "arguments: [[name: level, value: 50%]]", with: "")).body.arguments)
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
            events: try GesHandlerSet([signature("Stop"), signature("SetLevel", "level")]),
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

    func testHandlerSetsHoldEachSignatureOnce() throws {
        // Program code that repeats a signature fails where it creates the set, with an error and never a trap.
        XCTAssertThrowsError(try GesHandlerSet([signature("Stop"), signature("Stop")])) { error in
            guard case .invalidArgument = error as? GesApiError else { return XCTFail("expected invalidArgument, got \(error)") }
        }
        let set = try GesHandlerSet([signature("SetLevel", "level"), signature("Stop")])
        XCTAssertEqual(set.count, 2)
        XCTAssertTrue(set.contains(signature("Stop")))
        XCTAssertEqual(set.description, ":HandlerSet(SetLevel(level), Stop())")
        XCTAssertEqual(GesHandlerSet(value: set.toValue()), set)
        XCTAssertNil(GesHandlerSet(value: .text("Stop")))
        XCTAssertEqual(GesHandlerSet.empty, try GesHandlerSet([]))
        XCTAssertEqual(GesHandlerSet().toValue(), try .handlerSet([]))

        // A document or JSON that repeats one reports it instead.
        XCTAssertThrowsError(try ViewsModel.UI_View(document: viewDocument.replacingOccurrences(of: "actions: GeneratorActions", with: "actions: :HandlerSet(Stop(), Stop())"))) { error in
            let failure = error as? GesDocumentError
            XCTAssertEqual([failure?.code, failure.map { "\($0.line)" }, failure.map { "\($0.column)" }], ["document.duplicateKey", "3", "30"])
        }
        let json = String(decoding: try JSONEncoder().encode(set), as: UTF8.self).replacingOccurrences(of: "SetLevel", with: "Stop").replacingOccurrences(of: "\"level\"", with: "")
        XCTAssertThrowsError(try JSONDecoder().decode(GesHandlerSet.self, from: Data(json.utf8)), json)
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
            events: try GesHandlerSet([signature("Stop")]),
            held: try GesDataValue(.text("x"))
        )
        XCTAssertEqual(try JSONDecoder().decode(ViewsModel.UI_Binding.self, from: JSONEncoder().encode(binding)), binding)
        XCTAssertEqual(try JSONDecoder().decode(GesValue.self, from: JSONEncoder().encode(type(":Quantity(m)"))), .type(type(":Quantity(m)")))
        XCTAssertThrowsError(try JSONDecoder().decode(GesTypeReference.self, from: JSONEncoder().encode(signature("Stop"))))
        XCTAssertThrowsError(try JSONDecoder().decode(GesMessageSignature.self, from: JSONEncoder().encode(type(":Number"))))
    }
}
