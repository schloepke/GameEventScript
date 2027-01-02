// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import XCTest

@testable import GameEventScriptRuntime

/// Blocks of many entries, which the storage finds by an index and commits with one pass per store (GesStorage.searchedRows):
/// random loads and change requests give the same outcome, entries, revisions, prints and calls of the commit writer, listeners
/// and sources as in a host that handles every row on its own, as it does those of a small block. Mirrors the C# tests
/// (GesLargeBlockTests).
final class LargeBlockTests: XCTestCase {
    private static let schemas = """
        schema :Item as { n: :Number integer between -1000 and 1000 default 0, note: :Text max 16 optional }
        handle @Root of :Item with id :Number integer between 0 and 9999 versioned by revision
        handle @Name of :Item with id :Text max 8 versioned by revision
        handle @Part of :Item keyed by @Root with part :Number integer between 0 and 99 on remove cascade
        handle @Lock of :Item keyed by @Name on remove restrict
        handle @Far of :Item with id :Number integer between 0 and 9999
        """

    private static let own = ["Root", "Name", "Part", "Lock"]

    private var types: [String: GesHandleType] = [:]

    override func setUpWithError() throws {
        for type in try GesSchemaSet(parsing: Self.schemas).handleTypes { types[type.name] = type }
    }

    // The keys of the entries of each type: written out of key order, since Text order is not that of Numbers.
    private static func key(_ type: String, _ number: Int) -> String {
        switch type {
        case "Name", "Lock": return "k\(number)"
        case "Part": return "\(number / 3)/\(number % 3 * 7)"
        default: return "\(number)"
        }
    }

    private static func handle(_ type: String, _ number: Int) throws -> GesHandle {
        switch type {
        case "Name": return try GesHandle(typeName: type, id: .text(key(type, number)))
        case "Lock": return try GesHandle(typeName: type, keyedBy: GesHandle(typeName: "Name", id: .text(key(type, number))))
        case "Part": return try GesHandle(typeName: type, keyedBy: GesHandle(typeName: "Root", id: .integer(Int64(number / 3))), part: .integer(Int64(number % 3 * 7)))
        default: return try GesHandle(typeName: type, id: .integer(Int64(number)))
        }
    }

    func testALargeBlockGivesWhatManySmallStepsGive() throws {
        for seed: UInt32 in [0x5EED, 0xC0DE, 0x1234567] {
            var random = Generator(state: seed)
            let large = try Party(types, large: true)
            let small = try Party(types, large: false)
            var reasons: Set<String> = []
            for round in 0..<90 {
                let size = random.next(4) == 0 ? random.next(20) : 40 + random.next(260)
                let outcome: String
                if random.next(2) == 0 {
                    let (document, expected) = try Self.document(&random, size)
                    outcome = try large.load(document)
                    XCTAssertEqual(outcome, try small.load(document), document)
                    if outcome == "none" { try holds(large.host, expected) }
                } else {
                    let operations = try Self.operations(&random, size, large)
                    outcome = try large.submit(round, operations)
                    XCTAssertEqual(outcome, try small.submit(round, operations))
                }

                reasons.insert(String(outcome.prefix { $0 != " " }))
                XCTAssertEqual(small.log.joined(separator: "\n"), large.log.joined(separator: "\n"), "round \(round)")
                large.log = []
                small.log = []
                XCTAssertEqual(try small.everything(types), try large.everything(types), "round \(round)")
            }

            for reason in ["none", "store.duplicateId", "missingRoot"] { XCTAssertTrue(reasons.contains(reason), "\(reason) in \(reasons)") }
        }
    }

    /// A large block leaves neither rows nor an index behind that a later small one would find.
    func testSmallBlocksFollowLargeOnes() throws {
        let party = try Party(types, large: true)
        for round in 0..<3 {
            var text = ":Store(@Root)\n"
            for number in 0..<5000 { text += "\(number): [n: \(number % 7 + round)]\n" }
            XCTAssertEqual("none", try party.load(text))
            let root = try Self.handle("Root", 17)
            XCTAssertEqual("none", try party.submit(round, [GesChangeOperation(verb: .remove, typeName: "Root", entry: root, path: nil, operand: .nothing)]))
            XCTAssertNil(try party.host.storedState(root))
            XCTAssertEqual(4999, try party.host.storedEntries(types["Root"]!).reduce(0) { count, _ in count + 1 })
            XCTAssertEqual("none", try party.load(":Store(@Root)\n3: [n: 5]\n"))
            XCTAssertEqual(":Store(@Root)\n3: [n: 5]\n", try party.host.printStores(["Root"]))
        }
    }

    /// The suggestions of many unknown references are those of specs/Documents.md#references computed plainly: the first id with
    /// the same last segment, else the first of the smallest distance of at most 3, the id qualified with the module included.
    func testSuggestionsAreThePlainlyComputedOnes() throws {
        let type = try GesSchemaSet(parsing: "schema :Node as { next: @Node optional }\nhandle @Node of :Node with id :Text max 32\n").handleTypes[0]
        var random = Generator(state: 0xFACE)

        func name(_ length: Int) -> String {
            var name = "a"
            while name.count < length { name += random.next(9) == 0 && name.last != "." ? "." : ["a", "b", "c"][random.next(3)] }
            while name.last == "." { name.removeLast() }
            return name.map { $0 == "." ? ".b" : String($0) }.joined()
        }

        var suggested = [Int](repeating: 0, count: 5)
        for round in 0..<200 {
            let module = round % 2 == 0 ? "" : name(1 + random.next(4))
            let ids = Set((0..<1 + random.next(12)).map { _ in name(1 + random.next(12)) }).sorted()
            let wrong = (0..<20).map { _ in name(1 + random.next(12)) }.filter { !ids.contains($0) && !ids.contains(module + "." + $0) }
            if wrong.isEmpty { continue }
            let own = wrong.indices.map { "zzzzzzzzzzzzzzzzzzzz\($0 < 10 ? "0" : "")\($0)" }
            var text = ":Store(@Node)\n" + ids.map { "\($0): [:]\n" }.joined()
            if !module.isEmpty { text += "module \(module) {\n" }
            for (index, target) in wrong.enumerated() { text += "\(own[index]): [next: @\(target)]\n" }
            if !module.isEmpty { text += "}\n" }
            let all = (ids + own.map { module.isEmpty ? $0 : module + "." + $0 }).sorted()
            let expected = wrong.map { Self.plain($0, $0.contains(".") || module.isEmpty ? nil : module + "." + $0, all) }
            XCTAssertThrowsError(try GesStore.read(type, roots: [GesStoreRoot(name: "r", path: "a")], files: Files(text: text))) { error in
                XCTAssertEqual((error as? GesStoreError)?.diagnostics.map(\.suggestion), expected, text)
            }
            for (index, suggestion) in expected.enumerated() { suggested[suggestion.map { min(3, Self.levenshtein(wrong[index], $0)) } ?? 4] += 1 }
        }

        for distance in 1..<5 { XCTAssertGreaterThan(suggested[distance], 20, "\(suggested)") }
    }

    /// A file reports its first 100 errors, each with its suggestion, and counts the later ones at the first of them.
    func testAFileReportsItsFirstHundredUnknownReferences() throws {
        let type = try GesSchemaSet(parsing: Self.nodes).handleType("Node")
        for count in [99, 100, 101, 3000] {
            var text = ":Store(@Node)\nnode: [:]\n"
            for number in 0..<count { text += "zzzzzzzz\(number): [next: @nodd]\n" }
            for _ in 0..<2 {
                // Every read starts anew.
                let errors = try Self.errors { try GesStore.read(type, roots: [GesStoreRoot(name: "r", path: "a")], files: Files(text: text)) }
                XCTAssertEqual(min(count, 101), errors.count)
                if count > 100, let rest = errors.last {
                    XCTAssertEqual("document.moreErrors", rest.code)
                    XCTAssertEqual(103, rest.location.line)
                    XCTAssertEqual(count == 101 ? "There is 1 more error, here." : "There are 2900 more errors, the first of them here.", rest.message)
                }
                for (index, error) in errors.prefix(100).enumerated() {
                    XCTAssertEqual(GesStoreError.unknownReference, error.code)
                    XCTAssertEqual(index + 3, error.location.line)
                    XCTAssertEqual("node", error.suggestion)
                    XCTAssertEqual("@nodd names no entry. Did you mean @node?", error.message)
                }
            }
        }
    }

    /// Only the first 100 unknown references of one read search for a suggestion; the later ones keep code, position and message.
    /// The first references are those of the reported order over all files and types: the errors of the root file stand before those
    /// of its imports, which are found first here. Errors without a search count nothing, searches without a result do.
    func testTheFirstUnknownReferencesAreThoseReportedFirst() throws {
        let types = try GesSchemaSet(parsing: Self.nodes)
        var root = ":Store(@Node, @Part)\nimport 'more.gesd'\n@Node {\n  doc: import 'doc.gesd'\n  node: [:]\n"
        for number in 0..<24 { root += "  zzzzzzzz\(number): [next: @nodd, lost: @gone, part: @weel, links: [@xxxxxxxxxxxxxxxx]]\n" }
        root += "}\n@Part { wheel: [:] }\n"
        let files = Files(texts: [
            "a": root,
            "more.gesd": ":Store(@Node)\n" + (0..<20).map { "yyyyyyyy\($0): [next: @nodd]\n" }.joined(),
            "doc.gesd": ":Schema(:Node)\nlinks: [" + [String](repeating: "@nodd", count: 20).joined(separator: ", ") + "]\n",
        ])
        let errors = try Self.errors { try GesStore.read([types.handleType("Node"), types.handleType("Part")], roots: [GesStoreRoot(name: "r", path: "a")], files: files) }
        var expected: [String?] = []
        for _ in 0..<24 { expected += ["node", nil, "wheel", nil] }
        for index in 0..<40 { expected.append(index < 28 ? "node" : nil) }
        XCTAssertEqual(expected, errors.map(\.suggestion))
        guard errors.count == 136 else { return }
        XCTAssertEqual(["a", "a", "a", "a", "more.gesd", "doc.gesd"], [0, 1, 2, 95, 96, 135].map { errors[$0].location.sourceName })
    }

    /// A state document read alone and a host's load have the same limit, and a dependency's ids are searched like read ones.
    func testStateDocumentsAndLoadsHaveTheSameLimit() throws {
        let type = try GesSchemaSet(parsing: Self.nodes).handleType("Node")
        let store = try GesStore.read(type, roots: [GesStoreRoot(name: "r", path: "a")], files: Files(text: ":Store(@Node)\nnode: [:]\n"))
        let links = [String](repeating: "@nodd", count: 120).joined(separator: ", ")
        let expected: [String?] = (0..<101).map { $0 < 100 ? "node" : nil }
        XCTAssertEqual(expected, try Self.errors { try GesStore.readState(type, text: ":Schema(:Node)\nlinks: [\(links)]\n", stores: [store]) }.map(\.suggestion))
        let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
        XCTAssertEqual(try host.start().state, .ready)
        XCTAssertEqual(expected, try Self.errors { try host.loadStores(":Store(@Node)\nnode: [links: [\(links)]]\n") }.map(\.suggestion))
    }

    private static let nodes = """
        schema :Node as { next: @Node optional, part: @Part optional, lost: @Lost optional, links: :List(@Node) max 128 optional }
        handle @Node of :Node with id :Text max 32
        schema :Piece as { n: :Number integer between 0 and 9 default 0 }
        handle @Part of :Piece with id :Text max 32
        handle @Lost of :Piece with id :Text max 32
        """

    // The errors of a read that fails.
    private static func errors<Value>(_ read: () throws -> Value) throws -> [GesStoreDiagnostic] {
        do {
            _ = try read()
        } catch let error as GesStoreError {
            return error.diagnostics
        }
        XCTFail("The read has no errors.")
        return []
    }

    private static func plain(_ id: String, _ qualified: String?, _ ids: [String]) -> String? {
        func last(_ id: String) -> Substring { id.split(separator: ".").last! }

        if let same = ids.first(where: { last($0) == last(id) }) { return same }
        let distances = ids.map { min(levenshtein(id, $0), qualified.map { [other = $0] name in levenshtein(name, other) } ?? 99) }
        guard let least = distances.min(), least <= 3 else { return nil }
        return ids[distances.firstIndex(of: least)!]
    }

    private static func levenshtein(_ left: String, _ right: String) -> Int {
        let right = Array(right)
        var row = Array(0...right.count)
        for letter in left {
            var next = [row[0] + 1]
            for index in right.indices { next.append(min(row[index] + (letter == right[index] ? 0 : 1), min(row[index + 1], next[index]) + 1)) }
            row = next
        }
        return row.last!
    }

    private struct Files: GesStoreFiles {
        let texts: [String: String]

        init(texts: [String: String]) { self.texts = texts }

        init(text: String) { self.init(texts: ["a": text]) }

        func read(root: String, path: String) -> String? { texts[path] }
    }

    // A document of the entries of some types in a random order, now and then with a repeated id or a value that does not fit.
    private static func document(_ random: inout Generator, _ size: Int) throws -> (String, [GesHandle: Int64]) {
        var expected: [GesHandle: Int64] = [:]
        let choice = random.next(3)
        let types = choice == 0 ? own : choice == 1 ? ["Name"] : ["Root", "Part", "Far"]
        var text = ":Store(\(types.map { "@\($0)" }.joined(separator: ", ")))\n"
        let roots = 1 + random.next(size + 1)
        for type in types {
            var written: [String] = []
            var taken: Set<Int> = []
            var index = random.next(size + 1)
            while index > 0 {
                defer { index -= 1 }
                // Most entries of a type with a root have one.
                var number = random.next(type == "Part" ? roots * 3 : type == "Lock" ? roots : 400)
                if random.next(40) != 0 && (type == "Root" || type == "Name") && index <= roots { number = roots - index }
                if !taken.insert(number).inserted && random.next(400) != 0 { continue }
                let value = random.next(3000) == 0 ? 5000 : random.next(9)
                expected[try handle(type, number)] = Int64(value)
                written.append("\(key(type, number)): [n: \(value)]")
            }

            for index in stride(from: written.count - 1, to: 0, by: -1) { written.swapAt(index, random.next(index + 1)) }
            let separator = random.next(3) == 0 ? ", " : random.next(2) == 0 ? "\r\n" : "\n"
            let body = written.joined(separator: separator)
            text += types.count == 1 ? body + "\n" : "@\(type) { \(body) }\n"
        }

        return (text, expected)
    }

    // Operations that change, remove, write again and create entries, all of one source.
    private static func operations(_ random: inout Generator, _ size: Int, _ party: Party) throws -> [GesChangeOperation] {
        let far = random.next(4) == 0
        var operations: [GesChangeOperation] = []

        func add(_ verb: GesChangeVerb, _ type: String, _ entry: GesHandle?, _ path: String? = nil, _ operand: GesValue = .nothing) throws {
            operations.append(try GesChangeOperation(verb: verb, typeName: type, entry: entry, path: path, operand: operand))
        }

        let kinds = 1 + random.next(6)
        for _ in 0..<size {
            let type = far ? "Far" : own[random.next(random.next(3) == 0 ? 4 : 3)]
            let entry = try handle(type, random.next(400))
            let kind = random.next(kinds)
            if kind == 1 {
                try add(.remove, type, entry)
            } else if kind == 2 {
                try add(.remove, type, entry)
                try add(.set, type, entry, nil, item(random.next(9)))
            } else if kind == 3 && random.next(size) == 0 {
                try add(.removeAll, type, nil)
            } else if kind == 4 && !far && random.next(size) == 0 {
                try add(.removeAll, "Part", handle("Root", random.next(130)))
            } else if try !party.has(entry) {
                try add(.set, type, entry, nil, item(random.next(9)))
            } else {
                try add(.add, type, entry, "n", .integer(Int64(random.next(3))))
            }
        }

        if operations.isEmpty { try add(.remove, "Name", handle("Name", 1)) }
        return operations
    }

    private static func item(_ n: Int) -> GesValue { .record(typeName: "Item", [("n", .integer(Int64(n)))]) }

    private func holds(_ host: GameEventScriptHost, _ expected: [GesHandle: Int64]) throws {
        for type in Self.own {
            let handles = expected.keys.filter { $0.typeName == type }.sorted()
            if handles.isEmpty { continue }
            let held = Array(try host.storedEntries(types[type]!))
            XCTAssertEqual(handles, held.map { $0.handle.withoutVersion() })
            for entry in held { XCTAssertTrue(entry.state["n"] == .integer(expected[entry.handle.withoutVersion()] ?? -1), "\(entry.handle)") }
        }
    }

    // A host with every kind of owned type and a source, and all it reports.
    private final class Party: GesCommitWriter, GesStoreListener, GesHandleSource, GesChangeAnswerSink {
        private(set) var host: GameEventScriptHost! = nil
        var log: [String] = []
        private var far: [(handle: GesHandle, state: GesValue)] = []

        init(_ types: [String: GesHandleType], large: Bool) throws {
            let builder = GameEventScriptHost.makeBuilder()
            for name in LargeBlockTests.own { try builder.withHandleStorage(types[name]!).withStoreListener(Unowned(self), for: name) }
            try builder.withHandleSource(Unowned(self), for: types["Far"]!).withStoreListener(Unowned(self), for: "Far").withCommitWriter(Unowned(self))
            host = try builder.build()
            if !large { host.storage.searchedRows = .max }
            XCTAssertEqual(try host.start().state, .ready)
        }

        func has(_ entry: GesHandle) throws -> Bool { entry.typeName == "Far" ? far.contains { $0.handle == entry } : try host.storedState(entry) != nil }

        func load(_ document: String) throws -> String {
            do {
                let result = try host.loadStores(document)
                return "\(result.reason)" + result.orphans.map { " \($0.handle) \(String(describing: $0.origin))" }.joined()
            } catch let error as GesStoreError {
                return error.diagnostics.map { "\($0.code) \($0.location) \(String(describing: $0.other)) \($0.message)" }.joined(separator: "; ")
            }
        }

        func submit(_ transaction: Int, _ operations: [GesChangeOperation]) throws -> String {
            host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: Int64(transaction + 1), operations: operations), sink: self)
            _ = try host.runToCompletion()
            return log.removeLast()
        }

        func everything(_ types: [String: GesHandleType]) throws -> String {
            var text = try host.printStores(LargeBlockTests.own)
            for name in LargeBlockTests.own {
                for entry in try host.storedEntries(types[name]!) { text += "\(entry.handle)\(entry.handle.version)=\(entry.state)\n" }
            }
            for (handle, state) in far { text += "\(handle)=\(state)\n" }
            return text + "\(host.storageBytes)"
        }

        func write(_ commit: GesStorageCommit) {
            log.append("\(commit.kind) \(commit.transactionId): " + commit.changes.map { "\($0.kind) \($0.handle) \($0.revision) \($0.state)" }.joined(separator: ", "))
        }

        func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) { log.append("\(typeName): \(created) | \(changed) | \(removed)") }

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) {
            log.append("\(answer.reason)" + answer.issues.map { " \($0.operation) \($0.detail ?? "")" }.joined())
        }

        func resolve(_ call: GesHandleResolveCall) throws {
            if let entry = far.first(where: { $0.handle == call.handle }) { try call.setState(entry.state, version: .integer(1)) } else { try call.setMissing() }
        }

        // In the order they came, which is no key order.
        func handles(root: GesHandle?) -> [GesHandle]? { far.map(\.handle) }

        func commit(_ changes: [GesHandleChange]) {
            log.append("source: " + changes.map { "\($0.kind) \($0.handle) \($0.state)" }.joined(separator: ", "))
            for change in changes {
                let index = far.firstIndex { $0.handle == change.handle }
                if change.kind == .removed {
                    far.remove(at: index!)
                } else if let index {
                    far[index].state = change.state
                } else {
                    far.insert((change.handle, change.state), at: far.count / 2)
                }
            }
        }
    }

    // The party as the host holds it, without a cycle.
    private final class Unowned: GesCommitWriter, GesStoreListener, GesHandleSource {
        private unowned let party: Party

        init(_ party: Party) { self.party = party }

        func write(_ commit: GesStorageCommit) { party.write(commit) }

        func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) { party.storeChanged(typeName, created: created, changed: changed, removed: removed) }

        func resolve(_ call: GesHandleResolveCall) throws { try party.resolve(call) }

        func handles(root: GesHandle?) -> [GesHandle]? { party.handles(root: root) }

        func commit(_ changes: [GesHandleChange]) { party.commit(changes) }
    }

    // The same sequence in both ports.
    private struct Generator {
        var state: UInt32

        mutating func next(_ bound: Int) -> Int {
            state ^= state << 13
            state ^= state >> 17
            state ^= state << 5
            return Int(state % UInt32(bound))
        }
    }
}
