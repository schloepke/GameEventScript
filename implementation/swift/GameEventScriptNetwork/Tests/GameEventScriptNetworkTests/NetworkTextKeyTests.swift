// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Network) import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptNetwork

// Entry ids as keys compare and hash their exact scalars over UTF-8: supplementary scalars, empty ids, canonically equivalent
// but different scalars, small and large strings and bridged strings without contiguous UTF-8.
final class NetworkTextKeyTests: XCTestCase {
    private static let texts = [
        "", "a", "😀", "\u{FF01}", "😀\u{FF01}", "\u{FF01}😀", "é", "e\u{301}", "drone.😀", "drone.\u{10FFFF}", "a\u{0}b",
        String(repeating: "long id ", count: 8), String(repeating: "😀", count: 20),
    ]

    func testKeysCompareAndHashExactScalars() {
        for left in Self.texts {
            for right in Self.texts {
                let equal = left.unicodeScalars.elementsEqual(right.unicodeScalars)
                XCTAssertEqual(GesStore.IdKey(left) == GesStore.IdKey(right), equal, "\(left.debugDescription) vs \(right.debugDescription)")
                if equal { XCTAssertEqual(GesStore.IdKey(left).hashValue, GesStore.IdKey(right).hashValue) }
            }
        }
        let keys = Set(Self.texts.map(GesStore.IdKey.init))
        XCTAssertEqual(keys.count, Self.texts.count)
        for text in Self.texts { XCTAssertTrue(keys.contains(GesStore.IdKey(String(text.unicodeScalars)))) }
        XCTAssertNotEqual(GesStore.IdKey("é"), GesStore.IdKey("e\u{301}"))
    }

    // On Apple platforms a bridged NSString with non-ASCII text has no contiguous UTF-8 and takes the fallback paths.
    func testBridgedTextsKeyLikeNativeTexts() {
        for text in Self.texts {
            let bridged = String(NSString(string: text))
            let native = GesStore.IdKey(text)
            XCTAssertEqual(GesStore.IdKey(bridged), native)
            XCTAssertEqual(GesStore.IdKey(bridged).hashValue, native.hashValue, text.debugDescription)
            // A value keeps the bridged text, so its hash takes the fallback of GesText.hashScalars.
            XCTAssertEqual(GesValue.text(bridged), GesValue.text(text))
            XCTAssertEqual(GesValue.text(bridged).hashValue, GesValue.text(text).hashValue, text.debugDescription)
        }
    }

    func testModulesMatchWholeScalarPrefixes() {
        XCTAssertTrue(GesNetworkStoreLink.inModule("😀.a", "😀"))
        XCTAssertTrue(GesNetworkStoreLink.inModule("", ""))
        XCTAssertTrue(GesNetworkStoreLink.inModule("😀", ""))
        XCTAssertFalse(GesNetworkStoreLink.inModule("😀", "😀"))
        XCTAssertFalse(GesNetworkStoreLink.inModule("😀a", "😀"))
        XCTAssertFalse(GesNetworkStoreLink.inModule("😁.a", "😀"))
        XCTAssertFalse(GesNetworkStoreLink.inModule("e\u{301}.a", "é"))
        XCTAssertTrue(GesNetworkStoreLink.inModule("drone.\u{FF01}.x", "drone.\u{FF01}"))
    }

    private func note(_ label: String) -> GesValue { .record(typeName: "Note", [("label", .text(label))]) }

    func testStoreApplyAndLookupsUseExactScalars() throws {
        let set = try GesSchemaSet(parsing: "schema :Note as { label: :Text max 16 }\nhandle @Note of :Note with id :Text max 64")
        let type = set.handleTypes.first { $0.name == "Note" }!
        let ids = ["😀.a", "😀.b", "\u{FF01}", "é", "e\u{301}", "x"]
        let store = try GesStore(type, entries: ids.map { (try GesHandle(typeName: "Note", id: .text($0)), note($0)) })
        XCTAssertEqual(Set(store.entries.map { GesStore.IdKey($0.id) }), Set(ids.map(GesStore.IdKey.init)))
        let changed = try GesStore(type, entries: [(try GesHandle(typeName: "Note", id: .text("😀.a")), note("changed"))]).entries[0]
        let applied = store.apply([changed], ["é", ""])
        XCTAssertEqual(applied.entries.count, ids.count - 1)
        XCTAssertNil(applied["é"])
        XCTAssertNotNil(applied["e\u{301}"])
        XCTAssertNil(applied[""])
        XCTAssertEqual(applied["😀.a"]?.value, changed.value)
        XCTAssertEqual(Set(applied.module("😀").map { GesStore.IdKey($0.id) }), [GesStore.IdKey("😀.a"), GesStore.IdKey("😀.b")])
        XCTAssertEqual(applied.module("\u{FF01}").count, 0)
    }
}
