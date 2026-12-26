// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// The limits of store documents (specs/HostRuntime.md#store-document-limits): a print decides by cheap upper bounds whether a load
/// of the same host takes its text, so random stores are printed with limits exactly at, one below and one above what the reader
/// counts, in every layout. Mirrors the C# tests (GesStoreDocumentLimitTests).
final class StoreDocumentLimitTests: XCTestCase {
    // The free data of a Bag holds values of every kind; a View gives blocks, geometry and names.
    private static let schemas = """
        schema :Node as {
          kind: :Tag(#row, #text, #gap) block word
          text: :Text max 64 optional block value
          width: :Number optional
          mark: :Tag max 16 optional
          note: :Text max 64 optional
          children: :List(:Node) max 8 depth 20 optional block body
        }
        schema :View as { title: :Text max 64 default '', area: :Box optional, line: :Poly max 8 optional, disc: :Disc optional, body: :Node }
        schema :Bag as { value: :List default [], more: :Map default [:], name: :Text default '' }
        handle @Bag of :Bag with id :Number integer between 0 and 99
        handle @View of :View with id :Text max 32
        handle @Hashed of :View with id :Text max 32 versioned by hash(#ges)
        handle @Pin of :Pin with id :Number integer between 0 and 99
        schema :Pin as { view: @Hashed~ }
        """

    private var types: [String: GesHandleType] = [:]
    private var transaction: Int64 = 0

    override func setUpWithError() throws {
        for type in try GesSchemaSet(parsing: Self.schemas).handleTypes { types[type.name] = type }
    }

    func testAPrintIsRefusedExactlyWhenTheReaderRefusesIt() throws {
        for seed: UInt32 in [0x5EED, 0xC0DE, 0x7A11] {
            var random = Generator(state: seed)
            var tight = 0
            var deep = 0
            var tooDeep = 0
            for _ in 0..<150 {
                let writer = Writer()
                let host = try self.host { try $0.withCommitWriter(writer) }
                let other = try self.host()
                try fill(&random, host)
                for layout in 0..<5 {
                    let format = GesDocumentFormat(indentation: random.next(5), lineWidth: [1, 40, 100, 100, 1000][layout], blocks: layout % 2 == 1)
                    let types: [String]? = [["Bag"], ["View"], nil][random.next(3)]
                    host.storeDocumentLimits = GesDocumentLimits(maxInputScalars: 0, maxItems: -1)
                    let text: String
                    do {
                        text = try host.printStores(types, format: format)
                    } catch let error as GesDocumentError {
                        XCTAssertEqual(error.limitName, "MaxLiteralDepth")
                        XCTAssertEqual(error.limit, 64)
                        tooDeep += 1
                        continue
                    }

                    if types != ["View"], try host.storedEntries(self.types["Bag"]!).contains(where: { $0.state["value"].nestingDepth > 30 }) { deep += 1 }
                    XCTAssertNil(GesDocumentReader.readStore(text, maximumInputScalars: .max, maximumItems: .max).diagnostic, text)
                    let scalars = text.unicodeScalars.count
                    let items = Self.items(text)
                    let bounds = [(scalars, items), (scalars + 1, items + 1), (scalars - 1, items), (scalars, items - 1), (0, items), (scalars, 0), (scalars + 1, items - 1), (0, items - 1)]
                    for (maxScalars, maxItems) in bounds {
                        let limits = GesDocumentLimits(maxInputScalars: maxScalars, maxItems: maxItems)
                        host.storeDocumentLimits = limits
                        other.storeDocumentLimits = limits
                        let expected = maxScalars == scalars - 1 ? "MaxLiteralInputScalars" : maxItems == items - 1 && maxItems > 0 ? "MaxLiteralItems" : nil
                        let usage = try limits.measure(text)
                        XCTAssertEqual([usage.inputScalars, usage.items], [scalars, items], text)
                        XCTAssertEqual(usage.percent <= 100, expected == nil, "\(maxScalars) \(maxItems) \(usage)")
                        XCTAssertEqual(usage.limits, limits)
                        guard let expected else {
                            XCTAssertEqual(try host.printStores(types, format: format), text)
                            XCTAssertTrue(try other.loadStores(text).isCommitted, text)
                            XCTAssertEqual(try other.printStores(types, format: format), text)
                            tight += 1
                            continue
                        }

                        let refused = try XCTUnwrap(refusal { _ = try host.printStores(types, format: format) }, "\(expected) \(items) \(scalars)\n\(text)")
                        XCTAssertEqual(refused.limitName, expected)
                        XCTAssertEqual(refused.limit, expected == "MaxLiteralItems" ? maxItems : maxScalars)
                        XCTAssertEqual(refused.code, "document.limitExceeded")
                        XCTAssertThrowsError(try other.loadStores(text)) { error in
                            let unread = (error as? GesStoreError)?.diagnostics.first
                            XCTAssertEqual(unread?.code, refused.code)
                            XCTAssertEqual(unread?.location.line, refused.line)
                            XCTAssertEqual(unread?.location.column, refused.column)
                        }
                    }

                    // The writer prints the state after the commit with the same check, by the limits of the moment.
                    host.storeDocumentLimits = .stores
                    let held = try XCTUnwrap(host.storedState(GesHandle(typeName: "Bag", id: .integer(0)))).state
                    let (value, more, name) = (held["value"], held["more"], held["name"].textValue!)
                    XCTAssertEqual(try put(host, 0, value, more, "other"), .none)
                    let limits = GesDocumentLimits(maxInputScalars: scalars, maxItems: items)
                    host.storeDocumentLimits = GesDocumentLimits(maxInputScalars: 1)
                    writer.print = { commit in
                        XCTAssertNotNil(try refusal { _ = try commit.printStores(types, format: format) })
                        commit.host.storeDocumentLimits = limits
                        XCTAssertEqual(try commit.printStores(types, format: format), text)
                        let usage = try commit.host.storeDocumentLimits.measure(text)
                        XCTAssertEqual([usage.inputScalars, usage.items, usage.percent], [scalars, items, 100])
                    }
                    XCTAssertEqual(try put(host, 0, value, more, name), .none)
                    XCTAssertEqual(host.storeDocumentLimits, limits)
                    writer.print = nil
                }
            }

            XCTAssertGreaterThan(tight, 1000)
            XCTAssertGreaterThan(deep, 5)
            XCTAssertGreaterThan(tooDeep, 5)
        }
    }

    // The share of the closer limit, rounded up, so that 100 is the last value a read takes, also where 32 bits do not hold it.
    func testTheUsageIsThatOfTheCloserLimit() throws {
        let text = ":Store(@Bag)\n1: [name: 'twos']\n"
        let cases = [
            (31, 0, 100), (0, 2, 100), (62, 4, 50), (30, 2, 104), (31, 1, 200), (1000, 1000, 4), (0, 0, 0), (-1, -5, 0), (Int(Int32.max), Int(Int32.max), 1), (.max, .max, 1), (0, 3, 67),
            (1, 1, 3100),
        ]
        for (scalars, items, percent) in cases {
            let usage = try GesDocumentLimits(maxInputScalars: scalars, maxItems: items).measure(text)
            XCTAssertEqual([usage.inputScalars, usage.items, usage.percent], [31, 2, percent], "\(scalars) \(items)")
        }

        for limits in [GesDocumentLimits.default, .stores, GesDocumentLimits(maxInputScalars: 1, maxItems: 0)] {
            let usage = try limits.measure("")
            XCTAssertEqual([usage.inputScalars, usage.items, usage.percent], [0, 0, 0])
        }

        let host = try self.host()
        XCTAssertEqual(try host.storeDocumentLimits.measure(try host.printStores([])).percent, 0)
        let blank = try GesDocumentLimits(maxInputScalars: 1, maxItems: 1).measure(String(repeating: " ", count: 30_000_000))
        XCTAssertEqual([blank.inputScalars, blank.percent], [30_000_000, Int(Int32.max)])
    }

    // Any document can be measured, one over its limits as well; a text no reader takes has no count and says why.
    func testEveryDocumentIsMeasuredAndNoOtherText() throws {
        let limits = GesDocumentLimits(maxInputScalars: 1, maxItems: 1)
        let texts = [
            (":Store(@View)\nimport 'b.gesd'\nb: import 'c.gesd'\nmodule m {\n  c: [title: 'x']\n}\n", 5), (":Schema(:View)\nbody: row { text \"a\", @b~, SetLevel(level, _) }\n", 8),
            ("a: 1, b: 2 // , [\n", 2), ("// nothing\n", 0),
        ]
        for (text, items) in texts {
            let usage = try limits.measure(text)
            XCTAssertEqual([usage.inputScalars, usage.items], [text.utf8.count, items], text)
        }

        for (text, code, line, column) in [("a: 1\nb: [", "document.unclosedBracket", 2, 4), (":Store(Bag)", "document.invalidSchemaHeader", 1, 8), ("a", "document.missingColon", 1, 2)] {
            let error = try XCTUnwrap(refusal { _ = try limits.measure(text) })
            XCTAssertEqual(error.code, code)
            XCTAssertEqual([error.line, error.column], [line, column], text)
        }

        let deep = try XCTUnwrap(refusal { _ = try limits.measure("a: " + String(repeating: "[", count: 65) + String(repeating: "]", count: 65)) })
        XCTAssertEqual([deep.code, deep.limitName], ["document.limitExceeded", "MaxLiteralDepth"])
        XCTAssertEqual(deep.limit, 64)
    }

    // Texts that hold the most items for what separates them, one for each thing the bound counts: a bound that counts it less lets
    // such a text through one item over the limit.
    func testTheDensestTextsStayWithinTheBound() throws {
        for (item, width) in [("text \"a\"", 100), ("text \"a\" {}", 100), (":Vector(x: 1, y: 2, z: 0)", 10_000), ("[1]", 10_000), ("7", 10_000), ("7", 1)] {
            let host = try self.host()
            let blocks = item.hasPrefix("text")
            if blocks {
                let leaf = item.hasSuffix("}") ? "[kind: #text, text: 'a', children: []]" : "[kind: #text, text: 'a']"
                let row = "[kind: #row, children: [" + [String](repeating: leaf, count: 8).joined(separator: ", ") + "]]"
                let rows = [String](repeating: row, count: 8).joined(separator: ", ")
                XCTAssertTrue(try host.loadStores(":Store(@View)\na: [body: [kind: #row, children: [" + rows + "]]]\n").isCommitted)
            } else {
                XCTAssertTrue(try host.loadStores(":Store(@Bag)\n1: [value: [" + [String](repeating: item, count: 64).joined(separator: ", ") + "]]\n").isCommitted)
            }

            let types = [blocks ? "View" : "Bag"]
            let format = GesDocumentFormat(lineWidth: width, blocks: blocks)
            let text = try host.printStores(types, format: format)
            XCTAssertGreaterThanOrEqual(text.components(separatedBy: item).count - 1, 64, text)
            let items = Self.items(text)
            host.storeDocumentLimits = GesDocumentLimits(maxItems: items)
            XCTAssertEqual(try host.printStores(types, format: format), text)
            for fewer in 1..<40 {
                host.storeDocumentLimits = GesDocumentLimits(maxItems: items - fewer)
                XCTAssertEqual(try refusal { _ = try host.printStores(types, format: format) }?.limit, items - fewer, "\(item) \(width)")
            }
        }
    }

    // The two nesting bounds at their edges: the values that take the most reader levels for their nesting, Records in the List of a
    // field around every kind of leaf, and the shortest text for its levels, empty Lists on one line with names of one character.
    func testTheNestingBoundsHoldAtTheirEdges() throws {
        let hit = try GesMessageSignature(name: "Hit", parameters: ["a"])
        let leaves: [GesValue] = [
            .vector(x: 1, y: 2), .dice([1]), .bytes([1]), .integerRange(from: 0, to: 9, step: 2), .date(try GesDate(year: 2026, month: 1, day: 1)), .handler(hit), try .handlerSet([hit]),
        ]
        for leaf in leaves {
            var value = leaf
            for depth in 1...31 {
                value = .record(typeName: "R", [("a", value)])
                // The entry's Map, the List and the leaf take one level each and a Record two, so 64 levels hold 30 Records.
                if depth < 28 { continue }
                for width in [1, 10_000] { XCTAssertEqual(try prints(types["Bag"]!, "value", .list([value]), width), depth <= 30, "\(leaf) \(depth) \(width)") }
            }

            // A leaf takes one level: the entry's Map, 62 Lists and the leaf are 64.
            var listed = leaf
            for depth in 1...63 {
                listed = .list([listed])
                if depth >= 61 { XCTAssertEqual(try prints(types["Bag"]!, "value", listed, 10_000), depth <= 62, "\(leaf) \(depth)") }
            }
        }

        // The 64 levels are the entry's Map and 63 Lists; one List more takes a line of at least 136 characters.
        let thin = try GesSchemaSet(parsing: "schema :Thin as { a: :List }\nhandle @Thin of :Thin with id :Number integer between 0 and 9\n").handleTypes[0]
        var list = GesValue.list([])
        for depth in 2...64 {
            list = .list([list])
            if depth < 62 { continue }
            for width in 120...150 { XCTAssertEqual(try prints(thin, "a", list, width), depth <= 63, "\(depth) \(width)") }
        }
    }

    // Whether a host prints an entry with this field, which must then load again.
    private func prints(_ type: GesHandleType, _ field: String, _ value: GesValue, _ width: Int) throws -> Bool {
        func storing() throws -> GameEventScriptHost {
            let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
            _ = try host.start()
            return host
        }

        let host = try storing()
        let sink = Reasons()
        let entry = try GesHandle(typeName: type.name, id: .integer(1))
        let operation = try GesChangeOperation(verb: .set, typeName: type.name, entry: entry, path: nil, operand: .record(typeName: type.name, [(field, value)]))
        host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: 1, operations: [operation]), sink: sink)
        _ = try host.runToCompletion()
        XCTAssertEqual(sink.last, GesTransactionReason.none)
        let text: String
        do {
            text = try host.printStores(format: GesDocumentFormat(indentation: 0, lineWidth: width))
        } catch let error as GesDocumentError {
            XCTAssertEqual(error.limitName, "MaxLiteralDepth")
            return false
        }

        XCTAssertNil(GesDocumentReader.readStore(text, maximumInputScalars: .max, maximumItems: .max).diagnostic, text)
        XCTAssertTrue(try storing().loadStores(text).isCommitted, text)
        return true
    }

    // Every nesting around the border at which the reader has to decide, for containers of one and of two reader levels.
    func testEveryNestingThatPrintsLoads() throws {
        var refused = Set<String>()
        for kind in 0..<4 {
            var value = GesValue.vector(x: 1, y: 2)
            for depth in 1...64 {
                switch kind {
                case 0: value = .list([value])
                case 1: value = .map([("a", value)])
                case 2: value = .record(typeName: "Unknown", [("a", value)])
                default: value = .message(try GameEventScriptMessage(name: "M", arguments: [.init(name: "a", value: value)]))
                }
                for width in [1, 100, 127, 200, 10_000] {
                    let host = try self.host()
                    XCTAssertEqual(try put(host, 1, value, .integer(1)), .none)
                    let text: String
                    do {
                        text = try host.printStores(["Bag"], format: GesDocumentFormat(indentation: 0, lineWidth: width))
                    } catch let error as GesDocumentError {
                        XCTAssertEqual(error.limitName, "MaxLiteralDepth")
                        refused.insert("\(kind) \(depth) \(width)")
                        continue
                    }
                    XCTAssertTrue(try host.loadStores(text).isCommitted, "\(kind) \(depth) \(width)")
                }
            }
        }

        // The entry's Map, the List around a Record and the Vector take one level each, a Record two.
        XCTAssertTrue(refused.contains("0 63 1") && !refused.contains("0 62 1"))
        XCTAssertTrue(refused.contains("2 31 10000") && !refused.contains("2 30 10000"))
    }

    func testARefusedPrintLeavesTheHostAsItWasAndRejectsTheTransactionItLeaves() throws {
        let writer = Writer()
        writer.print = { _ = try $0.printStores() }
        let host = try self.host { try $0.withStoreDocumentLimits(GesDocumentLimits(maxInputScalars: 130)).withCommitWriter(writer) }
        XCTAssertEqual(host.storeDocumentLimits.maxItems, GesDocumentLimits.default.maxItems)
        XCTAssertEqual(try put(host, 1, .integer(1), .text("a")), .none)
        let (text, id, bytes) = (try host.printStores(["Bag"]), host.lastTransactionId, host.storageBytes)
        XCTAssertEqual(try put(host, 2, .integer(1), .text(String(repeating: "b", count: 130))), .documentLimit)
        XCTAssertEqual(try host.printStores(["Bag"]), text)
        XCTAssertEqual(host.lastTransactionId, id + 1)
        XCTAssertEqual(host.storageBytes, bytes)

        // The host goes on, and a writer may catch the error and store something else, or raise the limit and print again.
        XCTAssertEqual(try put(host, 2, .integer(2), .text("c")), .none)
        writer.print = { commit in
            XCTAssertNotNil(try refusal { _ = try commit.printStores() })
        }
        XCTAssertEqual(try put(host, 3, .integer(1), .text(String(repeating: "d", count: 130))), .none)
        writer.print = { commit in
            XCTAssertNotNil(try refusal { _ = try commit.printStores() })
            commit.host.storeDocumentLimits = .stores
            XCTAssertFalse(try commit.printStores().isEmpty)
        }
        XCTAssertEqual(try put(host, 4, .integer(1), .text(String(repeating: "e", count: 130))), .none)
        XCTAssertTrue(try host.loadStores(try host.printStores()).isCommitted)
    }

    // Only a refused print is #documentLimit, whatever kind of transaction it ends; every other error stays #sourceFailed and a fatal
    // one fatal, and so does what a native source throws (specs/HostRuntime.md#commit-writer).
    func testOnlyTheLimitErrorThatLeavesTheWriterIsTheDocumentLimit() throws {
        let writer = Writer()
        let host = try self.host { try $0.withCommitWriter(writer) }
        XCTAssertEqual(try put(host, 1, .integer(1), .integer(1)), .none)
        let document = ":Store(@Bag)\n2: [name: 'two']\n"
        let refused = GesDocumentError(code: "document.limitExceeded", line: 1, column: 1, limitName: "MaxLiteralItems", limit: 5)
        var unread: (any Error)?
        XCTAssertThrowsError(try GesStore.readState(types["View"]!, text: "body: [kind: #row]", limits: GesDocumentLimits(maxItems: 1))) { unread = $0 }
        let errors: [(any Error, GesTransactionReason)] = [
            (refused, .documentLimit),
            (GesDocumentError(code: "document.limitExceeded", line: 1, column: 1), .sourceFailed),
            (GesDocumentError(code: "document.duplicateKey", line: 1, column: 1), .sourceFailed),
            (try XCTUnwrap(unread as? GesStoreError), .sourceFailed),
            (Wrapped(cause: refused), .sourceFailed),
        ]
        for (error, reason) in errors {
            writer.print = { _ in throw error }
            let id = host.lastTransactionId
            let bag = try host.printStores(["Bag"])
            XCTAssertEqual(try put(host, 2, .integer(1), .integer(1)), reason)
            let result = try host.loadStores(document)
            XCTAssertEqual(result.transactionId, id + 2)
            XCTAssertEqual(result.reason, reason)
            XCTAssertFalse(result.isCommitted)
            XCTAssertEqual(try host.printStores(["Bag"]), bag)
        }

        writer.print = { _ in throw try GesExtensionFaultError(code: "disk.unknown", message: "The files are in an unknown state.") }
        XCTAssertThrowsError(try host.loadStores(document)) { XCTAssertTrue($0 is GesExtensionFaultError) }

        let source = try GameEventScriptHost.makeBuilder().withHandleSource(Refusing(error: refused), for: types["Bag"]!).build()
        _ = try source.start()
        XCTAssertEqual(try put(source, 2, .integer(1), .integer(1)), .sourceFailed)
        XCTAssertEqual(try source.loadStores(document).reason, .sourceFailed)
    }

    // Every reason has the tag of its name, which scripts, answers and the network share.
    func testEveryReasonHasItsTag() throws {
        for reason in GesTransactionReason.allCases.dropFirst() { XCTAssertEqual(reason.tagName, "\(reason)") }
        XCTAssertTrue(GesTransactionReason.documentLimit.answersChange)
    }

    // The hash a pinned handle is written with makes the print longer than the text it was loaded from.
    func testAStoreThatLoadedCanPrintBeyondTheLimit() throws {
        let text = ":Store(@Hashed, @Pin)\n@Hashed {\na: [body: [kind: #row]]\n}\n@Pin {\n1: [view: @a~]\n}\n"
        let host = try GameEventScriptHost.makeBuilder().withHandleStorage(types["Hashed"]!).withHandleStorage(types["Pin"]!)
            .withStoreDocumentLimits(GesDocumentLimits(maxInputScalars: text.utf8.count + 10)).build()
        _ = try host.start()
        XCTAssertTrue(try host.loadStores(text).isCommitted)
        XCTAssertEqual(try refusal { _ = try host.printStores() }?.limitName, "MaxLiteralInputScalars")
        XCTAssertFalse(try host.printStores(["Hashed"]).isEmpty)
        host.storeDocumentLimits = .stores
        XCTAssertTrue(try host.loadStores(try host.printStores()).isCommitted)
    }

    func testReadsTakeTheLimitsPerFile() throws {
        let entry = "a: [body: [kind: #row]]\n"
        let state = ":Schema(:View)\nbody: [kind: #row]\n"
        let files = Files(texts: ["a.gesd": ":Store(@View)\nimport 'b.gesd'\nb: import 'c.gesd'\n", "b.gesd": ":Store(@View)\n" + entry, "c.gesd": state])
        let longest = files.texts.values.map(\.utf8.count).max()!
        let view = types["View"]!
        let roots = [GesStoreRoot(name: "r", path: "a.gesd")]
        XCTAssertEqual(try GesStore.read(view, roots: roots, files: files, limits: GesDocumentLimits(maxInputScalars: longest, maxItems: 3)).entries.count, 2)
        XCTAssertEqual(exceeded { _ = try GesStore.read(view, roots: roots, files: files, limits: GesDocumentLimits(maxInputScalars: longest - 1)) }, true)
        XCTAssertEqual(exceeded { _ = try GesStore.read(view, roots: roots, files: files, limits: GesDocumentLimits(maxItems: 1)) }, true)
        XCTAssertEqual(try GesStore.readState(view, text: state, limits: GesDocumentLimits(maxItems: 2))["body"].customTypeName, "Node")
        XCTAssertEqual(exceeded { _ = try GesStore.readState(view, text: state, limits: GesDocumentLimits(maxItems: 1)) }, true)

        // A longer text than any document may have, which only the stores of a host take.
        let text = ":Store(@View)\n" + entry + "//" + String(repeating: "-", count: GesDocumentLimits.default.maxInputScalars)
        let long = Files(texts: ["a.gesd": text])
        XCTAssertEqual(exceeded { _ = try GesStore.read(view, roots: roots, files: long) }, true)
        XCTAssertEqual(try GesStore.read(view, roots: roots, files: long, limits: .stores).entries.count, 1)
        XCTAssertTrue(try host().loadStores(text).isCommitted)
    }

    private func exceeded(_ read: () throws -> Void) -> Bool {
        do {
            try read()
            return false
        } catch {
            return (error as? GesStoreError)?.diagnostics.first?.code == "document.limitExceeded"
        }
    }

    // The least item limit with which the reader takes a text.
    private static func items(_ text: String) -> Int {
        var low = 0
        var high = text.unicodeScalars.count + 1
        while low < high {
            let middle = (low + high) / 2
            if GesDocumentReader.readStore(text, maximumInputScalars: .max, maximumItems: middle).diagnostic == nil { high = middle } else { low = middle + 1 }
        }
        return low
    }

    private func fill(_ random: inout Generator, _ host: GameEventScriptHost) throws {
        for entry in 0..<(1 + random.next(4)) {
            let value = random.next(4) == 0 ? try Self.deep(&random, 20 + random.next(20)) : try Self.value(&random, random.next(5))
            let more = try Self.value(&random, random.next(4))
            XCTAssertEqual(try put(host, entry, value, more, Self.text(&random)), .none)
        }

        var views = ":Store(@View)\n"
        for entry in 0..<random.next(4) {
            views += "v\(entry): [body: "
            Self.node(&random, &views, random.next(6) == 0 ? 15 : 3)
            if random.next(2) == 0 { views += ", title: " + Self.quoted(Self.text(&random)) }
            if random.next(2) == 0 { views += ", area: [lower: :Point(0, 0), upper: :Point(2, 3)], disc: [center: :Point(1, 1), radius: 4]" }
            if random.next(2) == 0 { views += ", line: [:Point(0, 0), :Point(2, 3), :Point(4, 0)]" }
            views += "]\n"
        }
        XCTAssertTrue(try host.loadStores(views).isCommitted, views)
    }

    private static func node(_ random: inout Generator, _ text: inout String, _ depth: Int) {
        text += "[kind: #" + ["row", "text", "gap"][random.next(3)]
        if random.next(2) == 0 { text += ", text: " + quoted(Self.text(&random)) }
        if random.next(2) == 0 { text += ", width: \(random.next(100))" }
        if random.next(3) == 0 { text += ", mark: #m" }
        if random.next(4) == 0 { text += ", note: " + quoted(Self.text(&random)) }
        if depth > 0 && random.next(4) != 0 {
            text += ", children: ["
            // A deep tree stays narrow.
            for child in 0..<(depth > 3 ? 1 : random.next(4)) {
                if child > 0 { text += ", " }
                node(&random, &text, depth - 1)
            }
            text += "]"
        }
        text += "]"
    }

    private static func quoted(_ text: String) -> String { "\"" + text.unicodeScalars.map { $0 == "\"" ? "\"\"" : String($0) }.joined() + "\"" }

    // Texts with what the bounds count: line breaks, commas and brackets, and characters of several bytes.
    private static func text(_ random: inout Generator) -> String {
        let characters = ["\n", ",", "[", "{", "\u{1F600}", "é", "\"", "€"]
        var text = ""
        for _ in 0..<random.next(9) {
            let next = random.next(12)
            text += next < characters.count ? characters[next] : "a"
        }
        return text
    }

    private static func deep(_ random: inout Generator, _ depth: Int) throws -> GesValue {
        var value = try self.value(&random, 0)
        let most = random.next(4)
        for _ in 0..<depth { value = try wrapped(&random, [value], random.next(4) == 0 ? random.next(4) : most) }
        return value
    }

    private static func wrapped(_ random: inout Generator, _ items: [GesValue], _ kind: Int) throws -> GesValue {
        let names = items.indices.map { "k\($0)" }
        switch kind {
        case 1:
            let keys = random.next(2) == 0 ? names : names.map { $0 + " [" }
            return .map(keys: keys, values: items)
        case 2: return .record(typeName: "Unknown", keys: names, values: items)
        case 3:
            let arguments = try zip(names, items).map { try GesMessageArgument(name: $0, value: $1) }
            return .message(try GameEventScriptMessage(name: "Hit", arguments: arguments, tags: random.next(2) == 0 ? [] : ["one", "two"]))
        default: return .list(items)
        }
    }

    private static func value(_ random: inout Generator, _ depth: Int) throws -> GesValue {
        if depth > 0 {
            var items: [GesValue] = []
            for _ in 0..<random.next(5) { items.append(try value(&random, random.next(depth))) }
            return try wrapped(&random, items, random.next(4))
        }
        switch random.next(16) {
        case 0: return .vector(x: Double(random.next(3)), y: Double(random.next(3)), z: 1)
        case 1: return .point(x: 1.5, y: 2)
        case 2: return .dice((0..<random.next(4)).map { _ in Int32(1 + random.next(6)) })
        case 3: return .bytes((0..<random.next(9)).map { _ in UInt8(random.next(256)) })
        case 4: return .integerRange(from: 0, to: Int64(random.next(9)), step: 2)
        case 5: return .handler(try signature(&random))
        case 6: return try .handlerSet([signature(&random), GesMessageSignature(name: "Bare")])
        case 7: return .percentage(0.5)
        case 8: return .date(try GesDate(year: 2026, month: 1, day: 1 + random.next(20)))
        case 9: return try .tag("tag")
        case 10: return .boolean(true)
        case 11: return .float(Double(random.next(9)) / 4)
        case 12: return .handle(try GesHandle(typeName: "Far", id: .integer(Int64(random.next(9)))))
        default: return .text(text(&random))
        }
    }

    private static func signature(_ random: inout Generator) throws -> GesMessageSignature { try GesMessageSignature(name: "Hit", parameters: (0..<random.next(4)).map { "k\($0)" }) }

    // Writes a Bag, any value within the containers its fields hold, and gives the outcome of its transaction.
    private func put(_ host: GameEventScriptHost, _ id: Int, _ value: GesValue, _ more: GesValue, _ name: String = "") throws -> GesTransactionReason {
        let list = value.valueKind == .list ? value : .list([value])
        let map = more.valueKind == .map ? more : .map([("more", more)])
        let state = GesValue.record(typeName: "Bag", [("value", list), ("more", map), ("name", .text(name))])
        let sink = Reasons()
        transaction += 1
        let operation = try GesChangeOperation(verb: .set, typeName: "Bag", entry: GesHandle(typeName: "Bag", id: .integer(Int64(id))), path: nil, operand: state)
        host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction, operations: [operation]), sink: sink)
        _ = try host.runToCompletion()
        return try XCTUnwrap(sink.last)
    }

    private func host(_ configure: (GesHostBuilder) throws -> GesHostBuilder = { $0 }) throws -> GameEventScriptHost {
        let builder = try GameEventScriptHost.makeBuilder().withHandleStorage(types["View"]!).withHandleStorage(types["Bag"]!)
        let host = try configure(builder).build()
        XCTAssertEqual(try host.start().state, .ready)
        return host
    }

    private final class Writer: GesCommitWriter {
        var print: ((GesStorageCommit) throws -> Void)?

        func write(_ commit: GesStorageCommit) throws { try print?(commit) }
    }

    private struct Wrapped: Error {
        let cause: GesDocumentError
    }

    // An empty native source whose commit throws.
    private final class Refusing: GesHandleSource {
        let error: GesDocumentError

        init(error: GesDocumentError) { self.error = error }

        func resolve(_ call: GesHandleResolveCall) throws { try call.setMissing() }

        func handles(root: GesHandle?) throws -> [GesHandle]? { [] }

        func commit(_ changes: [GesHandleChange]) throws { throw error }
    }

    private final class Reasons: GesChangeAnswerSink {
        private(set) var last: GesTransactionReason?

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) { last = answer.reason }
    }

    private struct Files: GesStoreFiles {
        let texts: [String: String]

        func read(root: String, path: String) -> String? { texts[path] }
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

/// The limit error of a call, or nil when it returns; every other error passes on.
private func refusal(_ call: () throws -> Void) throws -> GesDocumentError? {
    do {
        try call()
        return nil
    } catch let error as GesDocumentError {
        return error
    }
}
