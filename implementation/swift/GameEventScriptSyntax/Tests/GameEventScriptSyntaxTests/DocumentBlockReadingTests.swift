// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

// The block nodes of the document reader (specs/Documents.md#blocks), which only a schema check consumes; the portable
// outcomes live in the shared corpus.
final class DocumentBlockReadingTests: XCTestCase {
    func testBlockNodesHoldHeadPartsAndBody() throws {
        let text = ":Schema(:V)\nroot: column gap: 2, // more\n  wrap: {\n  text 'a', spacer\n  [k: 1]\n}\n"
        let syntax = GesDocumentReader.read(text, names: true, blocks: true)
        XCTAssertNil(syntax.diagnostic)
        let column = try Self.block(Self.rootValue(syntax, "root"))
        XCTAssertEqual(column.head, "column")
        XCTAssertNil(column.positional)
        XCTAssertEqual(column.labels, ["gap", "wrap"])
        XCTAssertEqual(column.values[1], .boolean(true))
        XCTAssertEqual(column.offset, Self.offset(text, "column"))
        XCTAssertEqual(column.open, Self.offset(text, "{"))
        guard case .list(let elements, _)? = column.body else { return XCTFail("body") }
        XCTAssertEqual(elements.count, 3)
        let textBlock = try Self.block(elements[0])
        XCTAssertEqual(textBlock.head, "text")
        XCTAssertEqual(textBlock.positional, .text("a"))
        XCTAssertNil(textBlock.body)
        guard case .name(.word, "spacer", _, _, _) = elements[1] else { return XCTFail("spacer") }
        guard case .map = elements[2] else { return XCTFail("map") }
        XCTAssertEqual(syntax.blockHeads, [Self.offset(text, "column"), Self.offset(text, "text")])
    }

    func testWithoutBlocksTheFirstBlockReportsItsPendingError() {
        let text = ":Schema(:V)\nroot: row gap: 2 extra\nother: [1,\n"
        let syntax = GesDocumentReader.read(text, names: true)
        XCTAssertNil(syntax.root)
        XCTAssertEqual(syntax.diagnostic?.code, GesDocumentDiagnostic.unexpectedToken)
        XCTAssertEqual(syntax.diagnostic?.start, Self.offset(text, "gap"))
        let read = GesDocumentReader.read(text, names: true, blocks: true)
        XCTAssertEqual(read.diagnostic?.start, Self.offset(text, "extra"))
        XCTAssertEqual(GesDocumentReader.readStore(":Store(@V)\nmain: [root: row {}]\n").diagnostic?.code, GesDocumentDiagnostic.unexpectedToken)
        XCTAssertNil(GesDocumentReader.readStore(":Store(@V)\nmain: [root: row {}]\n", blocks: true).diagnostic)
    }

    func testCommasEndPartsUnlessALabelFollows() throws {
        let list = GesDocumentReader.read("a: [row 'x', spacer]\n", names: true, blocks: true)
        guard case .list(let items, _) = try Self.rootValue(list, "a") else { return XCTFail("list") }
        XCTAssertEqual(items.count, 2)
        let greedy = GesDocumentReader.read("a: row gap: 2, b: 1\n", names: true, blocks: true)
        XCTAssertEqual(try Self.block(Self.rootValue(greedy, "a")).labels, ["gap", "b"])
        let repeated = GesDocumentReader.read("a: row gap: 2, gap: 3\n", names: true, blocks: true)
        XCTAssertEqual(repeated.diagnostic?.code, GesDocumentDiagnostic.duplicateKey)
        XCTAssertEqual(repeated.diagnostic?.start, 15)
        let positional = GesDocumentReader.read("a: when addBefore {\n}\n", names: true, blocks: true)
        let when = try Self.block(Self.rootValue(positional, "a"))
        XCTAssertEqual(when.head, "when")
        guard case .name(.word, "addBefore", _, _, _)? = when.positional else { return XCTFail("positional") }
        XCTAssertEqual(when.body, .list([], offsets: []))
    }

    func testNestedBlocksReachTheDepthLimitLikeTheirMaps() {
        let texts =
            [32, 33].map { "a: " + String(repeating: "row {\n", count: $0) + "spacer" + String(repeating: "\n}", count: $0) + "\n" }
            + [32, 33].map { "a: " + String(repeating: "[word: #row, body: [", count: $0) + "1" + String(repeating: "]]", count: $0) + "\n" }
        let outcomes = Self.onSmallStack {
            texts.map { GesDocumentReader.read($0, names: true, blocks: true).diagnostic?.limitName ?? "value" }
        }
        XCTAssertEqual(outcomes, ["value", "MaxLiteralDepth", "value", "MaxLiteralDepth"])
    }

    private struct Missing: Error {
        let what: String
    }

    private static func rootValue(_ syntax: GesDocumentSyntax, _ key: String) throws -> GesDocumentNode {
        guard case .map(let keys, let values, _, _, _)? = syntax.root, let index = keys.firstIndex(of: key) else { throw Missing(what: "root entry \(key)") }
        return values[index]
    }

    private static func block(_ node: GesDocumentNode) throws -> GesDocumentNode.Block {
        guard case .block(let block) = node else { throw Missing(what: "block") }
        return block
    }

    // The UTF-8 offset of the first occurrence of `token`.
    private static func offset(_ text: String, _ token: String) -> Int { Array(text.utf8).firstRange(of: Array(token.utf8))!.lowerBound }

    // Runs `body` on a thread with a 512 KB stack, the stack of Swift concurrency tasks, and returns its outcomes.
    private static func onSmallStack(_ body: @escaping @Sendable () -> [String]) -> [String] {
        // Written by the reading thread before it signals and read only after the wait.
        final class Outcome: @unchecked Sendable {
            var result: [String] = []
        }

        let outcome = Outcome()
        let done = DispatchSemaphore(value: 0)
        let thread = Thread {
            outcome.result = body()
            done.signal()
        }
        thread.stackSize = 512 * 1024
        thread.start()
        done.wait()
        return outcome.result
    }
}
