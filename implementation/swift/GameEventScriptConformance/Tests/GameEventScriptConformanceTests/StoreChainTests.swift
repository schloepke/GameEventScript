// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime
import XCTest

/// Chains as long as a store may have entries or files are read on a small stack: entries that pin each other and files that
/// import each other stand in a list of the reading, not on the native stack, and are freed one after the other. Mirrors the
/// C# tests (GesStoreChainTests).
final class StoreChainTests: XCTestCase {
    // The longest chain a store file holds: 65,536 items, two for an entry with a pin and one for the last entry.
    private static let entries = 32768
    private static let files = 5000

    private static func linkType() throws -> GesHandleType {
        try GesSchemaSet(parsing: "schema :Link as { next: @Link~ optional }\nhandle @Link of :Link with id :Text max 16 versioned by hash(#ges)").handleTypes[0]
    }

    func testTheLongestPinChainIsReadInBothOrders() throws {
        try Self.onSmallStack {
            let type = try Self.linkType()
            let first = try Self.read(type, Self.chain(Self.entries, backwards: false, "[:]"))
            let second = try Self.read(type, Self.chain(Self.entries, backwards: true, "[:]"))
            XCTAssertEqual(first.entries.count, Self.entries)
            for (left, right) in zip(first.entries, second.entries) where left.handle != right.handle || left.value != right.value {
                return XCTFail("\(left.handle) and \(right.handle)")
            }
            // Every pin holds the content hash of the entry it names.
            for index in 0..<Self.entries - 1 where Self.next(first[Self.id(index)]) != first[Self.id(index + 1)]?.handle {
                return XCTFail("\(index)")
            }
            XCTAssertEqual(Self.error(type, Self.chain(Self.entries + 1, backwards: false, "[:]"))?.code, "document.limitExceeded")
        }
    }

    // Values are built by recursion over the nodes, one level of a document per call (MaxLiteralDepth).
    func testTheDeepestDocumentIsReadOnASmallStack() throws {
        try Self.onSmallStack {
            for (open, close) in [("[", "]"), ("[a: ", "]"), (":List([", "])"), (":Map([a: ", "])"), (":Message(Move(a: ", "))"), (":Record('R', [a: ", "])")] {
                var depth = 1
                while depth < 70, let document = try? GesDocument(parsing: "a: " + String(repeating: open, count: depth) + "1" + String(repeating: close, count: depth)) {
                    XCTAssertNotNil(document.value.asMap)
                    depth += 1
                }
                XCTAssertGreaterThan(depth, 30, open)
                XCTAssertLessThan(depth, 70, open)
            }
        }
    }

    func testAHostLoadsTheLongestPinChain() throws {
        try Self.onSmallStack {
            let type = try Self.linkType()
            let first = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
            let second = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
            XCTAssertTrue(try first.loadStores(Self.chain(Self.entries, backwards: false, "[:]")).isCommitted)
            XCTAssertTrue(try second.loadStores(Self.chain(Self.entries, backwards: true, "[:]")).isCommitted)
            XCTAssertTrue(try first.printStores() == second.printStores())
        }
    }

    func testAFailureAtTheEndOfAPinChainIsTheOnlyError() throws {
        try Self.onSmallStack {
            let type = try Self.linkType()
            for backwards in [false, true] {
                // A cycle is found where the walk from the first entry of the document meets it again.
                let cycle = Self.error(type, Self.chain(Self.entries - 1, backwards: backwards, "[next: @\(Self.id(0))~]"))
                XCTAssertEqual(cycle?.code, GesStoreError.dependencyCycle)
                XCTAssertEqual(cycle?.location.line, backwards ? 3 : Self.entries)
                let unknown = Self.error(type, Self.chain(Self.entries - 1, backwards: backwards, "[next: @missing~]"))
                XCTAssertEqual(unknown?.code, GesStoreError.unknownReference)
                XCTAssertEqual(unknown?.location.line, backwards ? 2 : Self.entries)
            }
        }
    }

    func testALongImportChainIsRead() throws {
        try Self.onSmallStack {
            let type = try Self.linkType()
            let roots = [GesStoreRoot(name: "r", path: "f0")]
            let store = try GesStore.read(type, roots: roots, files: Imports(last: nil))
            XCTAssertEqual(store.entries.count, Self.files)
            XCTAssertEqual(Self.next(store[Self.id(0)]), store[Self.id(1)]?.handle)
            XCTAssertThrowsError(try GesStore.read(type, roots: roots, files: Imports(last: "f0"))) { error in
                let diagnostics = (error as? GesStoreError)?.diagnostics ?? []
                XCTAssertEqual(diagnostics.map(\.code), [GesStoreError.importCycle])
                XCTAssertEqual(diagnostics.first?.location.sourceName, "f\(Self.files - 1)")
            }
        }
    }

    /// A finished reading frees its entries and with them the handle type they belong to, whether it gave a store or errors.
    func testAReadingIsFreed() throws {
        for last in ["[:]", "[next: @k00000~]", "[next: @missing~]"] {
            weak var type: GesHandleType?
            do {
                let read = try Self.linkType()
                type = read
                _ = try? Self.read(read, Self.chain(3, backwards: false, last))
            }
            XCTAssertNil(type, last)
        }
    }

    private static func next(_ entry: GesStoreEntry?) -> GesHandle? { entry?.value.asMap?.get("next")?.handleValue }

    private static func id(_ number: Int) -> String {
        let digits = String(number)
        return "k" + String(repeating: "0", count: 5 - digits.count) + digits
    }

    private static func chain(_ count: Int, backwards: Bool, _ last: String) -> String {
        var text = ":Store(@Link)\n"
        for place in 0..<count {
            let number = backwards ? count - 1 - place : place
            text += id(number) + ": " + (number + 1 < count ? "[next: @" + id(number + 1) + "~]" : last) + "\n"
        }
        return text
    }

    private static func read(_ type: GesHandleType, _ text: String) throws -> GesStore {
        try GesStore.read(type, roots: [GesStoreRoot(name: "r", path: "a")], files: Text(text: text))
    }

    // The only error of reading a store file.
    private static func error(_ type: GesHandleType, _ text: String) -> GesStoreDiagnostic? {
        do {
            _ = try read(type, text)
        } catch let error as GesStoreError {
            XCTAssertEqual(error.diagnostics.count, 1)
            return error.diagnostics.first
        } catch {
            XCTFail("\(error)")
        }
        return nil
    }

    private static func onSmallStack(_ work: @escaping @Sendable () throws -> Void) throws {
        // Written by the working thread before it signals and read only after the wait.
        final class Outcome: @unchecked Sendable {
            var failure: Error?
        }

        let outcome = Outcome()
        let done = DispatchSemaphore(value: 0)
        let thread = Thread {
            do {
                try work()
            } catch {
                outcome.failure = error
            }
            done.signal()
        }
        thread.stackSize = 512 * 1024
        thread.start()
        done.wait()
        if let failure = outcome.failure { throw failure }
    }

    private struct Text: GesStoreFiles {
        let text: String

        func read(root: String, path: String) -> String? { text }
    }

    // Each file imports the next one and pins its entry; the last one imports `last`.
    private struct Imports: GesStoreFiles {
        let last: String?

        func read(root: String, path: String) -> String? {
            let number = Int(path.dropFirst())!
            if number + 1 < files { return ":Store(@Link)\nimport 'f\(number + 1)'\n\(id(number)): [next: @\(id(number + 1))~]\n" }
            return ":Store(@Link)\n" + (last.map { "import '\($0)'\n" } ?? "") + "\(id(number)): [:]\n"
        }
    }
}
