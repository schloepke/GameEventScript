// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Keyed lists in deltas of generated Swift types: the key order of their elements and the sections of their delta.
extension GesSwiftEmitter {
    // The key of an element of a keyed list as an unsigned order: a signed integer without range has its sign bit flipped.
    static func keyOrder(_ code: inout Code, _ type: GesPlanType) {
        let key = type.fields[0]
        let flip = key.value.encoding.kind == .integer && !key.value.encoding.range ? " ^ 0x8000_0000_0000_0000" : ""
        code.blank()
        code.open("func __keyOrder(_ paths: [String], _ at: Int) throws(GesWireError) -> UInt64 {")
        code.line("try Self.__wire0(\(target(key.base)), paths, at)\(flip)")
        code.close()
        code.blank()
        code.open("static func __readKeyOrder(_ reader: inout GesBitReader, _ paths: [String], _ at: Int) throws(GesWireError) -> UInt64 {")
        code.line("try Self.__read0(&reader, paths, at)\(flip)")
        code.close()
    }

    // A Text key or a Tag key without a set, as in the C# output: its bytes, checked as a write checks them, a static read of
    // the key into storage that the caller keeps, and the comparison of two keys by their UTF-8 bytes.
    static func textKeyHelpers(_ code: inout Code, _ type: GesPlanType) {
        let key = type.fields[0].value
        let bytes = storage(key, "self")
        let max = String(key.encoding.maxCount)
        code.blank()
        code.open("func __key(_ paths: [String], _ at: Int) throws(GesWireError) -> [UInt8] {")
        code.line("if \(bytes).count > \(max) { \(fail("tooLong", key)) }")
        code.line(textCheck(key, bytes))
        code.line("return \(bytes)")
        code.close()
        code.blank()
        code.open("static func __readKey(_ reader: inout GesBitReader, _ storage: inout [UInt8], _ paths: [String], _ at: Int) throws(GesWireError) {")
        code.line("let count = Int(try reader.read(\(key.encoding.width), path: \(path(key))))")
        code.line("if count > \(max) { \(fail("invalidCount", key)) }")
        code.line("try reader.readBytes(count, into: &storage, path: \(path(key)))")
        code.line(textCheck(key, "storage"))
        code.close()
        code.blank()
        code.line("// Compares UTF-8 bytes, which is Unicode scalar order with a prefix first: below 0, 0 for the same key, or above 0.")
        code.open("static func __compareKeys(_ a: [UInt8], _ b: [UInt8]) -> Int {")
        code.line("let shared = Swift.min(a.count, b.count)")
        code.line("var index = 0")
        code.open("while index < shared {")
        code.line("if a[index] != b[index] { return a[index] < b[index] ? -1 : 1 }")
        code.line("index += 1")
        code.close()
        code.line("return a.count - b.count")
        code.close()
    }

    private static func textCheck(_ value: GesPlanValue, _ bytes: String) -> String {
        value.encoding.tagName
            ? "if !\(bytes).withUnsafeBytes({ GesWireRules.isTagName($0) }) { \(fail("invalidTag", value)) }"
            : "if !\(bytes).withUnsafeBytes({ GesWireRules.isValidUTF8($0) }) { \(fail("invalidText", value)) }"
    }

    // The delta of a keyed list, as in the C# output.
    static func keyedHelpers(_ code: inout Code, _ value: GesPlanValue, _ owner: String, _ stored: String) {
        for alternative in value.alternatives { keyedHelpers(&code, alternative, owner, stored) }
        if !GesSchemaPlanner.keyed(value) { return }
        let encoding = value.encoding
        let element = value.element!
        let node = String(value.node)
        let name = elementName(value)
        let at = "at + \(element.node + 1)"
        let width = String(encoding.width)
        let positionWidth = String(encoding.positionWidth)
        let max = String(encoding.maxCount)
        let storage = target(value.base)
        let pool = "self.\(GesSchemaPlanner.privateName(GesSchemaPlanner.camel(value.base), "Pool"))"
        let next = nextLevel(element)
        let text = encoding.textKey
        let keyA = "self.__keyA\(node)"
        let keyB = "self.__keyB\(node)"
        if text {
            code.blank()
            code.line("// The added key that a delta read compares and the one before it.")
            code.line("\(stored)private var __keyA\(node): [UInt8] = []")
            code.line("\(stored)private var __keyB\(node): [UInt8] = []")
        }
        code.blank()
        code.open("private static func __ascending\(node)(_ list: [\(name)], _ paths: [String], _ at: Int) throws(GesWireError) -> Bool {")
        code.line(text ? "var previous: [UInt8] = []" : "var previous: UInt64 = 0")
        code.open("for position in 0..<list.count {")
        code.line("let order = try list[position].\(text ? "__key" : "__keyOrder")(paths, \(at))")
        code.line(text ? "if position > 0 && \(name).__compareKeys(order, previous) <= 0 { return false }" : "if position > 0 && order <= previous { return false }")
        code.line("previous = order")
        code.close()
        code.line("return true")
        code.close()
        code.blank()
        code.open("private func __writeKeyed\(node)(_ baseline: \(owner), _ writer: inout GesBitWriter, _ paths: [String], _ at: Int\(value.depth > 0 ? ", _ level: Int" : "")) throws(GesWireError) -> Bool {")
        code.line("let list = \(storage)")
        code.line("let held = \(other("baseline", value.base))")
        if value.depth > 0 {
            // At its depth the List is no longer keyed: it holds nothing and never changes.
            code.open("if level >= \(value.depth) {")
            code.line("if list.count + held.count > 0 { throw GesWireError(code: GesWireError.tooDeep, path: \(path(value)), detail: \"deeper than depth \(value.depth)\") }")
            code.line("return false")
            code.close()
        }
        code.line("if list.count > \(max) || held.count > \(max) { \(fail("tooLong", value)) }")
        code.line("let listAscending = try Self.__ascending\(node)(list, paths, at)")
        code.line("let heldAscending = try Self.__ascending\(node)(held, paths, at)")
        code.open("if !listAscending || !heldAscending {")
        code.line("if try __same\(node)(baseline, paths, at\(level(value))) { return false }")
        code.line("try writer.write(1, width: 1)")
        write(&code, value, "list")
        code.line("return true")
        code.close()
        code.line("let entry = writer.bitPosition")
        code.line("try writer.write(0, width: 1)")
        code.line("var countBit = writer.bitPosition")
        code.line("try writer.write(0, width: \(width))")
        code.line("var removed: UInt64 = 0")
        code.line("var other = 0")
        code.open("for position in 0..<held.count {")
        match(&code, "held", "list", at, text ? name : nil)
        code.line("if kept { continue }")
        code.line("try writer.write(UInt64(position), width: \(positionWidth))")
        code.line("removed += 1")
        code.close()
        code.line("Self.__setCount(&writer, countBit, removed, \(width))")
        code.line("countBit = writer.bitPosition")
        code.line("try writer.write(0, width: \(width))")
        code.line("var added: UInt64 = 0")
        code.line("other = 0")
        code.open("for position in 0..<list.count {")
        match(&code, "list", "held", at, text ? name : nil)
        code.line("if kept { continue }")
        code.line("try list[position].__writeFields(&writer, paths, \(at)\(next))")
        code.line("added += 1")
        code.close()
        code.line("Self.__setCount(&writer, countBit, added, \(width))")
        code.line("countBit = writer.bitPosition")
        code.line("try writer.write(0, width: \(width))")
        code.line("var changed: UInt64 = 0")
        code.line("other = 0")
        code.open("for position in 0..<held.count {")
        match(&code, "held", "list", at, text ? name : nil)
        code.line("if !kept { continue }")
        code.line("let start = writer.bitPosition")
        code.line("try writer.write(UInt64(position), width: \(positionWidth))")
        code.open("if try list[other].__writeDelta(held[position], &writer, paths, \(at), true\(next)) {")
        code.line("changed += 1")
        code.close("} else {")
        code.line("    writer.rewind(to: start)")
        code.line("}")
        code.close()
        code.line("Self.__setCount(&writer, countBit, changed, \(width))")
        code.line("if removed > 0 || added > 0 || changed > 0 { return true }")
        code.line("writer.rewind(to: entry)")
        code.line("return false")
        code.close()
        code.blank()
        code.open("private func __readKeyed\(node)(_ baseline: \(owner), _ reader: inout GesBitReader, _ paths: [String], _ at: Int\(value.depth > 0 ? ", _ level: Int" : "")) throws(GesWireError) {")
        code.line("let held = \(other("baseline", value.base))")
        if value.depth > 0 {
            // At its depth the List takes no bits, so a change there is none.
            code.open("if level >= \(value.depth) {")
            code.line("\(storage).removeAll(keepingCapacity: true)")
            code.line("if try __same\(node)(baseline, paths, at, level) { \(fail("invalidDelta", value)) }")
            code.line("return")
            code.close()
        }
        code.open("if try reader.read(1, path: \(path(value))) == 1 {")
        read(&code, value, storage)
        code.line("let listAscending = try Self.__ascending\(node)(\(storage), paths, at)")
        code.line("let heldAscending = try Self.__ascending\(node)(held, paths, at)")
        code.line("if listAscending && heldAscending { \(fail("invalidDelta", value)) }")
        code.line("if try __same\(node)(baseline, paths, at\(level(value))) { \(fail("invalidDelta", value)) }")
        code.line("return")
        code.close()
        code.line("if !(try Self.__ascending\(node)(held, paths, at)) { \(fail("invalidDelta", value)) }")
        code.line("let baselineCount = UInt64(held.count)")
        count(&code, value, "removedLeft", width, max)
        code.line("var removedCursor = reader.bitPosition")
        code.open("do {")
        code.line("var previous: UInt64 = 0")
        code.open("for item in 0..<removedLeft {")
        code.line("let position = try reader.read(\(positionWidth), path: \(path(value)))")
        code.line("if position >= baselineCount || (item > 0 && position <= previous) { \(fail("invalidDelta", value)) }")
        code.line("previous = position")
        code.close()
        code.close()
        count(&code, value, "addedLeft", width, max)
        code.line("var addedCursor = reader.bitPosition")
        code.open("do {")
        code.line("var other = 0")
        if text {
            // The key of each added element is read into one scratch array, which then holds the previous key.
            code.open("for item in 0..<addedLeft {")
            code.line("let start = reader.bitPosition")
            code.line("try \(name).__readKey(&reader, &\(keyA), paths, \(at))")
            code.line("if item > 0 && \(name).__compareKeys(\(keyA), \(keyB)) <= 0 { \(fail("invalidDelta", value)) }")
            code.open("while other < held.count {")
            code.line("let next = try \(name).__compareKeys(held[other].__key(paths, \(at)), \(keyA))")
            code.line("if next == 0 { \(fail("invalidDelta", value)) }")
            code.line("if next > 0 { break }")
            code.line("other += 1")
            code.close()
            code.line("Swift.swap(&\(keyA), &\(keyB))")
        } else {
            code.line("var previous: UInt64 = 0")
            code.open("for item in 0..<addedLeft {")
            code.line("let start = reader.bitPosition")
            code.line("let order = try \(name).__readKeyOrder(&reader, paths, \(at))")
            code.line("if item > 0 && order <= previous { \(fail("invalidDelta", value)) }")
            code.line("previous = order")
            code.open("while other < held.count {")
            code.line("let next = try held[other].__keyOrder(paths, \(at))")
            code.line("if next == order { \(fail("invalidDelta", value)) }")
            code.line("if next > order { break }")
            code.line("other += 1")
            code.close()
        }
        code.line("reader.seek(to: start)")
        if element.isClass {
            code.line("if \(pool).isEmpty { \(pool).append(\(name)()) }")
            code.line("try \(pool)[0].__readFields(&reader, paths, \(at)\(next))")
        } else {
            code.line("var scratch = \(name)()")
            code.line("try scratch.__readFields(&reader, paths, \(at)\(next))")
        }
        code.close()
        code.close()
        count(&code, value, "changedLeft", width, max)
        code.line("var changedCursor = reader.bitPosition")
        code.line("if removedLeft == 0 && addedLeft == 0 && changedLeft == 0 { \(fail("invalidDelta", value)) }")
        code.line("if baselineCount - removedLeft + addedLeft > \(max) { \(fail("invalidDelta", value)) }")
        code.line("\(storage).removeAll(keepingCapacity: true)")
        code.line("var nextRemoved = try Self.__nextPosition(&reader, &removedCursor, &removedLeft, \(positionWidth), \(path(value)))")
        code.line("var nextChanged = try Self.__nextPosition(&reader, &changedCursor, &changedLeft, \(positionWidth), \(path(value)))")
        if !text { code.line("var addedOrder: UInt64 = 0") }
        code.open("if addedLeft > 0 {")
        code.line("reader.seek(to: addedCursor)")
        code.line(text ? "try \(name).__readKey(&reader, &\(keyA), paths, \(at))" : "addedOrder = try \(name).__readKeyOrder(&reader, paths, \(at))")
        code.close()
        code.open("for position in 0..<baselineCount {")
        code.line("let element = held[Int(position)]")
        code.line("let order = try element.\(text ? "__key" : "__keyOrder")(paths, \(at))")
        code.open(text ? "while addedLeft > 0 && \(name).__compareKeys(\(keyA), order) < 0 {" : "while addedLeft > 0 && addedOrder < order {")
        readAdded(&code, value, name, at, storage, pool, text ? keyA : nil)
        code.close()
        code.open("if position == nextRemoved {")
        code.line("if position == nextChanged { \(fail("invalidDelta", value)) }")
        code.line("nextRemoved = try Self.__nextPosition(&reader, &removedCursor, &removedLeft, \(positionWidth), \(path(value)))")
        code.close("} else if position == nextChanged {")
        code.indent()
        slot(&code, element, name, storage, pool)
        code.line("reader.seek(to: changedCursor)")
        code.line("if !(try item.__readDelta(element, &reader, paths, \(at), true\(next))) { \(fail("invalidDelta", element)) }")
        code.line("changedCursor = reader.bitPosition")
        code.line("\(storage).append(item)")
        code.line("let before = nextChanged")
        code.line("nextChanged = try Self.__nextPosition(&reader, &changedCursor, &changedLeft, \(positionWidth), \(path(value)))")
        code.line("if nextChanged <= before { \(fail("invalidDelta", value)) }")
        code.close("} else {")
        code.indent()
        if element.isClass {
            slot(&code, element, name, storage, pool)
            code.line("item.copy(from: element)")
            code.line("\(storage).append(item)")
        } else {
            code.line("\(storage).append(element)")
        }
        code.close("}")
        code.close()
        code.line("// A changed position beyond the baseline was never reached.")
        code.line("if nextChanged != UInt64.max { \(fail("invalidDelta", value)) }")
        code.open("while addedLeft > 0 {")
        readAdded(&code, value, name, at, storage, pool, text ? keyA : nil)
        code.close()
        code.line("reader.seek(to: changedCursor)")
        code.close()
    }

    // A Text key compares by its UTF-8 bytes through the static helper of its element type `textElement`.
    private static func match(_ code: inout Code, _ list: String, _ otherList: String, _ at: String, _ textElement: String?) {
        code.line("let order = try \(list)[position].\(textElement != nil ? "__key" : "__keyOrder")(paths, \(at))")
        code.line("var kept = false")
        code.open("while other < \(otherList).count {")
        if let textElement {
            code.line("let next = try \(textElement).__compareKeys(\(otherList)[other].__key(paths, \(at)), order)")
            code.open("if next >= 0 {")
            code.line("kept = next == 0")
        } else {
            code.line("let next = try \(otherList)[other].__keyOrder(paths, \(at))")
            code.open("if next >= order {")
            code.line("kept = next == order")
        }
        code.line("break")
        code.close()
        code.line("other += 1")
        code.close()
    }

    private static func count(_ code: inout Code, _ value: GesPlanValue, _ name: String, _ width: String, _ max: String) {
        code.line("var \(name) = try reader.read(\(width), path: \(path(value)))")
        code.line("if \(name) > \(max) { \(fail("invalidCount", value)) }")
    }

    private static func slot(_ code: inout Code, _ element: GesPlanValue, _ name: String, _ target: String, _ pool: String) {
        if !element.isClass {
            code.line("var item = \(name)()")
            return
        }
        code.line("if \(target).count == \(pool).count { \(pool).append(\(name)()) }")
        code.line("let item = \(pool)[\(target).count]")
    }

    // Reads the next added element into the list, then the key of the one after it: into scratch storage for a Text key.
    private static func readAdded(_ code: inout Code, _ value: GesPlanValue, _ name: String, _ at: String, _ target: String, _ pool: String, _ textKey: String?) {
        slot(&code, value.element!, name, target, pool)
        code.line("reader.seek(to: addedCursor)")
        code.line("try item.__readFields(&reader, paths, \(at)\(nextLevel(value.element!)))")
        code.line("addedCursor = reader.bitPosition")
        code.line("\(target).append(item)")
        code.line("addedLeft -= 1")
        if let textKey {
            code.line("if addedLeft > 0 { try \(name).__readKey(&reader, &\(textKey), paths, \(at)) }")
        } else {
            code.line("if addedLeft > 0 { addedOrder = try \(name).__readKeyOrder(&reader, paths, \(at)) }")
        }
    }

    static func keyedStatics(_ code: inout Code) {
        code.blank()
        code.open("private static func __setCount(_ writer: inout GesBitWriter, _ countBit: Int, _ count: UInt64, _ width: Int) {")
        code.line("for bit in 0..<width where (count >> UInt64(bit)) & 1 != 0 { writer.setBit(countBit + bit) }")
        code.close()
        code.blank()
        code.line("// The next position of a section, read at its cursor, or the largest number when the section has ended.")
        code.open("private static func __nextPosition(_ reader: inout GesBitReader, _ cursor: inout Int, _ left: inout UInt64, _ width: Int, _ path: String) throws(GesWireError) -> UInt64 {")
        code.line("if left == 0 { return .max }")
        code.line("left -= 1")
        code.line("reader.seek(to: cursor)")
        code.line("let position = try reader.read(width, path: path)")
        code.line("cursor = reader.bitPosition")
        code.line("return position")
        code.close()
    }
}
