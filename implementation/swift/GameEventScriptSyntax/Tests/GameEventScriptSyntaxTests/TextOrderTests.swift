// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

final class TextOrderTests: XCTestCase {
    func testTextOrdersByScalarValueAtTheBoundaryPair() {
        // UTF-16 order puts U+1F600 before U+FF01; scalar order puts it after, also behind equal prefixes of any length.
        for prefix in ["", "a", "drone.heavy.unit.", String(repeating: "x", count: 37)] {
            let pairs = [("\u{FF01}", "\u{1F600}"), ("\u{E000}", "\u{10000}"), ("\u{D7FF}", "\u{E000}"), ("\u{1F600}", "\u{1F601}"), ("", "\u{FF01}")]
            for (less, more) in pairs {
                XCTAssertTrue(GesText.scalarLess(prefix + less, prefix + more), "\(less) < \(more)")
                XCTAssertFalse(GesText.scalarLess(prefix + more, prefix + less), "\(more) > \(less)")
            }
            XCTAssertFalse(GesText.scalarLess(prefix + "\u{1F600}", prefix + "\u{1F600}"))
        }
        let sorted = ["\u{1F600}", "z", "\u{FF01}", "a\u{1F600}", "a\u{FF01}", "\u{E000}"].sorted(by: GesText.scalarLess)
        XCTAssertEqual(sorted, ["a\u{FF01}", "a\u{1F600}", "z", "\u{E000}", "\u{FF01}", "\u{1F600}"])
    }

    func testBridgedTextOrdersAsNativeText() {
        // A bridged string may lack contiguous UTF-8 and takes the fallback path.
        let bridged = NSString(string: "unit.\u{1F600}") as String
        XCTAssertTrue(GesText.scalarLess("unit.\u{FF01}", bridged))
        XCTAssertFalse(GesText.scalarLess(bridged, "unit.\u{FF01}"))
        XCTAssertFalse(GesText.scalarLess(bridged, "unit.\u{1F600}"))
    }

    // Equality and order compare several bytes at a time: a difference at every place of texts of every short length, and one
    // text being the other's prefix, give what comparing the bytes one by one gives.
    func testTextComparesAsItsBytesOneByOne() {
        let base = Array("aZ9\u{E9}b\u{1F600}cdefghijk\u{FF01}mno".utf8)
        var texts: [String] = []
        for length in 0...base.count where String(validatingUTF8: base[..<length].map { CChar(bitPattern: $0) } + [0]) != nil {
            texts.append(String(decoding: base[..<length], as: UTF8.self))
            for place in 0..<length where base[place] < 0x7F {
                var changed = Array(base[..<length])
                changed[place] += 1
                texts.append(String(decoding: changed, as: UTF8.self))
            }
        }
        for left in texts {
            for right in texts {
                XCTAssertEqual(GesText.scalarEqual(left, right), Array(left.utf8) == Array(right.utf8))
                XCTAssertEqual(GesText.scalarLess(left, right), left.utf8.lexicographicallyPrecedes(right.utf8), "\(left) < \(right)")
                XCTAssertEqual(GesText.scalarCompare(left, right).signum(), left.utf8.lexicographicallyPrecedes(right.utf8) ? -1 : right.utf8.lexicographicallyPrecedes(left.utf8) ? 1 : 0)
            }
        }
    }
}
