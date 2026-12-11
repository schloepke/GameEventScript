// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

// Keyed lists in deltas of generated TypeScript records, as GesSwiftEmitterKeyedLists: the key order of their elements and the
// sections of their delta. A read allocates the elements of the new list; the baseline's are never shared.
extension GesTypeScriptEmitter {
    // The key of an element of a keyed list in wire order: its wire value, which orders a signed bigint as its value.
    func keyOrder(_ code: inout Code, _ type: GesPlanType) {
        let key = type.fields[0]
        let wire = wireIsBig(key.value) ? "bigint" : "number"
        // The wire value of a signed integer without range is its two's complement, which orders with the sign bit flipped.
        let flip = key.value.encoding.kind == .integer && !key.value.encoding.range ? " ^ 0x8000000000000000n" : ""
        code.blank()
        code.line("/** @internal */")
        code.open("__keyOrder(paths: readonly string[], at: number): \(wire) {")
        code.line("return \(owner).__wire0(\(Self.target(key.base)), paths, at)\(flip);")
        code.close()
        code.blank()
        code.line("/** @internal */")
        code.open("static __readKeyOrder(reader: GesBitReader, paths: readonly string[], at: number): \(wire) {")
        code.line("return \(owner).__read0(reader, paths, at)\(flip);")
        code.close()
    }

    // A Text key: its UTF-8 bytes, checked as a write checks them, and a static read of them; they compare by their bytes.
    func textKeyHelpers(_ code: inout Code, _ type: GesPlanType) {
        let key = type.fields[0]
        let encoding = key.value.encoding
        let max = String(encoding.maxCount)
        let tagName = encoding.tagName ? "true" : "false"
        code.blank()
        code.line("/** @internal */")
        code.open("__key(paths: readonly string[], at: number): Uint8Array {")
        code.line("return GesWireRules.keyBytes(\(Self.target(key.base)), \(max), \(tagName), \(Self.path(key.value)));")
        code.close()
        code.blank()
        code.line("/** @internal */")
        code.open("static __readKey(reader: GesBitReader, paths: readonly string[], at: number): Uint8Array {")
        code.line("return GesWireRules.readKeyBytes(reader, \(Self.n(encoding.width)), \(max), \(tagName), \(Self.path(key.value)));")
        code.close()
    }

    // The delta of a keyed list: removed positions, added elements and changed positions, or the whole list when either list is
    // out of key order.
    func keyedHelpers(_ code: inout Code, _ value: GesPlanValue) throws(GesGeneratorError) {
        for alternative in value.alternatives { try keyedHelpers(&code, alternative) }
        if !GesSchemaPlanner.keyed(value) { return }
        let encoding = value.encoding
        let element = value.element!
        let node = Self.n(value.node)
        let name = elementName(value)
        let at = "at + \(Self.n(element.node + 1))"
        let width = Self.n(encoding.width)
        let positionWidth = Self.n(encoding.positionWidth)
        let max = String(encoding.maxCount)
        let next = Self.nextLevel(element)
        let depth = Self.n(value.depth)
        let text = encoding.textKey
        let order = text ? "__key" : "__keyOrder"
        let levelParameter = value.depth > 0 ? ", level: number" : ""
        let path = Self.path(value)
        let invalidDelta = Self.throwing("invalidDelta", value)
        let readKey = text ? "__readKey" : "__readKeyOrder"

        code.blank()
        code.line("/** @internal */")
        code.open("static __ascending\(node)(list: readonly \(name)[], paths: readonly string[], at: number): boolean {")
        code.open("for (let position = 1; position < list.length; position++) {")
        code.line(
            text
                ? "if (GesWireRules.compareBytes(list[position]!.__key(paths, \(at)), list[position - 1]!.__key(paths, \(at))) <= 0) return false;"
                : "if (list[position]!.__keyOrder(paths, \(at)) <= list[position - 1]!.__keyOrder(paths, \(at))) return false;"
        )
        code.close()
        code.line("return true;")
        code.close()

        code.blank()
        code.line("/** @internal */")
        code.open("static __writeKeyed\(node)(list: \(name)[], held: \(name)[], writer: GesBitWriter, paths: readonly string[], at: number\(levelParameter)): boolean {")
        if value.depth > 0 {
            // At its depth the List is no longer keyed: it holds nothing and never changes.
            code.open("if (level >= \(depth)) {")
            code.line("if (list.length + held.length > 0) throw new GesWireError(GesWireError.tooDeep, \(path), \"deeper than depth \(depth)\");")
            code.line("return false;")
            code.close()
        }

        code.line("if (list.length > \(max) || held.length > \(max)) \(Self.throwing("tooLong", value))")
        code.line("const listAscending = \(owner).__ascending\(node)(list, paths, at);")
        code.line("const heldAscending = \(owner).__ascending\(node)(held, paths, at);")
        code.open("if (!listAscending || !heldAscending) {")
        code.line("if (\(owner).__same\(node)(list, held, paths, at\(Self.level(value)))) return false;")
        code.line("writer.write(1, 1);")
        write(&code, value, "list")
        code.line("return true;")
        code.close()
        code.line("const entry = writer.bitPosition;")
        code.line("writer.write(0, 1);")
        code.line("let countBit = writer.bitPosition;")
        code.line("writer.write(0, \(width));")
        code.line("let removed = 0;")
        code.line("let other = 0;")
        code.open("for (let position = 0; position < held.length; position++) {")
        Self.match(&code, "held", "list", at, text)
        code.line("if (kept) continue;")
        code.line("writer.write(position, \(positionWidth));")
        code.line("removed++;")
        code.close()
        code.line("GesWireRules.setCount(writer, countBit, removed, \(width));")
        code.line("countBit = writer.bitPosition;")
        code.line("writer.write(0, \(width));")
        code.line("let added = 0;")
        code.line("other = 0;")
        code.open("for (let position = 0; position < list.length; position++) {")
        Self.match(&code, "list", "held", at, text)
        code.line("if (kept) continue;")
        code.line("list[position]!.__writeFields(writer, paths, \(at)\(next));")
        code.line("added++;")
        code.close()
        code.line("GesWireRules.setCount(writer, countBit, added, \(width));")
        code.line("countBit = writer.bitPosition;")
        code.line("writer.write(0, \(width));")
        code.line("let changed = 0;")
        code.line("other = 0;")
        code.open("for (let position = 0; position < held.length; position++) {")
        Self.match(&code, "held", "list", at, text)
        code.line("if (!kept) continue;")
        code.line("const start = writer.bitPosition;")
        code.line("writer.write(position, \(positionWidth));")
        code.line("if (list[other]!.__writeDelta(held[position]!, writer, paths, \(at), true\(next))) changed++;")
        code.line("else writer.rewind(start);")
        code.close()
        code.line("GesWireRules.setCount(writer, countBit, changed, \(width));")
        code.line("if (removed > 0 || added > 0 || changed > 0) return true;")
        code.line("writer.rewind(entry);")
        code.line("return false;")
        code.close()

        code.blank()
        code.line("/** @internal */")
        code.open("static __readKeyed\(node)(held: \(name)[], reader: GesBitReader, paths: readonly string[], at: number\(levelParameter)): \(name)[] {")
        if value.depth > 0 {
            // At its depth the List takes no bits, so a change there is none.
            code.open("if (level >= \(depth)) {")
            code.line("if (\(owner).__same\(node)([], held, paths, at, level)) \(invalidDelta)")
            code.line("return [];")
            code.close()
        }

        code.open("if (reader.read(1, \(path)) === 1) {")
        code.line("let list: \(name)[];")
        read(&code, value, "list")
        code.line("const listAscending = \(owner).__ascending\(node)(list, paths, at);")
        code.line("const heldAscending = \(owner).__ascending\(node)(held, paths, at);")
        code.line("if (listAscending && heldAscending) \(invalidDelta)")
        code.line("if (\(owner).__same\(node)(list, held, paths, at\(Self.level(value)))) \(invalidDelta)")
        code.line("return list;")
        code.close()
        code.line("if (!\(owner).__ascending\(node)(held, paths, at)) \(invalidDelta)")
        code.line("const baselineCount = held.length;")
        Self.count(&code, value, "removedLeft", width, max)
        code.line("let removedCursor = reader.bitPosition;")
        code.open("{")
        code.line("let previous = 0;")
        code.open("for (let item = 0; item < removedLeft; item++) {")
        code.line("const position = reader.read(\(positionWidth), \(path));")
        code.line("if (position >= baselineCount || (item > 0 && position <= previous)) \(invalidDelta)")
        code.line("previous = position;")
        code.close()
        code.close()
        Self.count(&code, value, "addedLeft", width, max)
        code.line("let addedCursor = reader.bitPosition;")
        code.open("{")
        code.line("let other = 0;")
        code.line(text ? "let previous: Uint8Array | undefined;" : "let previous: ReturnType<typeof \(name).__readKeyOrder> | undefined;")
        code.open("for (let item = 0; item < addedLeft; item++) {")
        code.line("const start = reader.bitPosition;")
        if text {
            code.line("const order = \(name).__readKey(reader, paths, \(at));")
            code.line("if (previous !== undefined && GesWireRules.compareBytes(order, previous) <= 0) \(invalidDelta)")
            code.line("previous = order;")
            code.open("while (other < held.length) {")
            code.line("const next = GesWireRules.compareBytes(held[other]!.__key(paths, \(at)), order);")
        } else {
            code.line("const order = \(name).__readKeyOrder(reader, paths, \(at));")
            code.line("if (previous !== undefined && order <= previous) \(invalidDelta)")
            code.line("previous = order;")
            code.open("while (other < held.length) {")
            code.line("const key = held[other]!.__keyOrder(paths, \(at));")
            code.line("const next = key === order ? 0 : key > order ? 1 : -1;")
        }

        code.line("if (next === 0) \(invalidDelta)")
        code.line("if (next > 0) break;")
        code.line("other++;")
        code.close()
        code.line("reader.seek(start);")
        code.line("new \(name)().__readFields(reader, paths, \(at)\(next));")
        code.close()
        code.close()
        Self.count(&code, value, "changedLeft", width, max)
        code.line("let changedCursor = reader.bitPosition;")
        code.line("if (removedLeft === 0 && addedLeft === 0 && changedLeft === 0) \(invalidDelta)")
        code.line("if (baselineCount - removedLeft + addedLeft > \(max)) \(invalidDelta)")
        code.line("const result: \(name)[] = [];")
        code.line("// The next position of a section, read at its cursor, or Infinity when the section has ended.")
        code.open("const nextRemoved = (): number => {")
        code.line("if (removedLeft === 0) return Infinity;")
        code.line("removedLeft--;")
        code.line("reader.seek(removedCursor);")
        code.line("const position = reader.read(\(positionWidth), \(path));")
        code.line("removedCursor = reader.bitPosition;")
        code.line("return position;")
        code.close("};")
        code.open("const nextChanged = (): number => {")
        code.line("if (changedLeft === 0) return Infinity;")
        code.line("changedLeft--;")
        code.line("reader.seek(changedCursor);")
        code.line("const position = reader.read(\(positionWidth), \(path));")
        code.line("changedCursor = reader.bitPosition;")
        code.line("return position;")
        code.close("};")
        code.line(text ? "let addedOrder: Uint8Array | undefined;" : "let addedOrder: ReturnType<typeof \(name).__readKeyOrder> | undefined;")
        code.open("const readAdded = (): void => {")
        code.line("const item = new \(name)();")
        code.line("reader.seek(addedCursor);")
        code.line("item.__readFields(reader, paths, \(at)\(next));")
        code.line("addedCursor = reader.bitPosition;")
        code.line("result.push(item);")
        code.line("addedLeft--;")
        code.line("if (addedLeft > 0) addedOrder = \(name).\(readKey)(reader, paths, \(at));")
        code.close("};")
        code.line("let removedPosition = nextRemoved();")
        code.line("let changedPosition = nextChanged();")
        code.open("if (addedLeft > 0) {")
        code.line("reader.seek(addedCursor);")
        code.line("addedOrder = \(name).\(readKey)(reader, paths, \(at));")
        code.close()
        code.open("for (let position = 0; position < baselineCount; position++) {")
        code.line("const element = held[position]!;")
        code.line("const order = element.\(order)(paths, \(at));")
        code.line(
            text
                ? "while (addedLeft > 0 && GesWireRules.compareBytes(addedOrder!, order) < 0) readAdded();"
                : "while (addedLeft > 0 && addedOrder! < order) readAdded();"
        )
        code.open("if (position === removedPosition) {")
        code.line("if (position === changedPosition) \(invalidDelta)")
        code.line("removedPosition = nextRemoved();")
        code.close("} else if (position === changedPosition) {")
        code.indent()
        code.line("const item = new \(name)();")
        code.line("reader.seek(changedCursor);")
        code.line("if (!item.__readDelta(element, reader, paths, \(at), true\(next))) \(Self.throwing("invalidDelta", element))")
        code.line("changedCursor = reader.bitPosition;")
        code.line("result.push(item);")
        code.line("const before = changedPosition;")
        code.line("changedPosition = nextChanged();")
        code.line("if (changedPosition <= before) \(invalidDelta)")
        code.close("} else {")
        code.indent()
        code.line("const item = new \(name)();")
        code.line("item.copyFrom(element);")
        code.line("result.push(item);")
        code.close()
        code.close()
        code.line("// A changed position beyond the baseline was never reached.")
        code.line("if (changedPosition !== Infinity) \(invalidDelta)")
        code.line("while (addedLeft > 0) readAdded();")
        code.line("reader.seek(changedCursor);")
        code.line("return result;")
        code.close()
    }

    // Finds whether the element at `position` of one list has a key in the other, which advances `other` past smaller keys.
    static func match(_ code: inout Code, _ list: String, _ otherList: String, _ at: String, _ text: Bool) {
        code.line(text ? "const order = \(list)[position]!.__key(paths, \(at));" : "const order = \(list)[position]!.__keyOrder(paths, \(at));")
        code.line("let kept = false;")
        code.open("while (other < \(otherList).length) {")
        if text {
            code.line("const next = GesWireRules.compareBytes(\(otherList)[other]!.__key(paths, \(at)), order);")
            code.open("if (next >= 0) {")
            code.line("kept = next === 0;")
        } else {
            code.line("const next = \(otherList)[other]!.__keyOrder(paths, \(at));")
            code.open("if (next >= order) {")
            code.line("kept = next === order;")
        }

        code.line("break;")
        code.close()
        code.line("other++;")
        code.close()
    }

    static func count(_ code: inout Code, _ value: GesPlanValue, _ name: String, _ width: String, _ max: String) {
        code.line("let \(name) = reader.read(\(width), \(path(value)));")
        code.line("if (\(name) > \(max)) \(throwing("invalidCount", value))")
    }
}
