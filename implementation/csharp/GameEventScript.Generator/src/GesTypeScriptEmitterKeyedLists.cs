// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace GameEventScript.Generator;

// Keyed lists in deltas of generated TypeScript records, as GesSwiftEmitterKeyedLists: the key order of their elements and the
// sections of their delta. A read allocates the elements of the new list; the baseline's are never shared.
internal sealed partial class GesTypeScriptEmitter
{
    // The key of an element of a keyed list in wire order: its wire value, which orders a signed bigint as its value.
    private void KeyOrder(GesSchemaPlanner.Code code, GesPlanType type)
    {
        var key = type.Fields[0];
        var wire = WireIsBig(key.Value) ? "bigint" : "number";
        // The wire value of a signed integer without range is its two's complement, which orders with the sign bit flipped.
        var flip = key.Value.Encoding.Kind == GesLayoutKind.Integer && !key.Value.Encoding.Range ? " ^ 0x8000000000000000n" : "";
        code.Blank();
        code.Line("/** @internal */");
        code.Open($"__keyOrder(paths: readonly string[], at: number): {wire} {{");
        code.Line($"return {_owner}.__wire0({Target(key.Base)}, paths, at){flip};");
        code.Close();
        code.Blank();
        code.Line("/** @internal */");
        code.Open($"static __readKeyOrder(reader: GesBitReader, paths: readonly string[], at: number): {wire} {{");
        code.Line($"return {_owner}.__read0(reader, paths, at){flip};");
        code.Close();
    }

    // A Text key: its UTF-8 bytes, checked as a write checks them, and a static read of them; they compare by their bytes.
    private void TextKeyHelpers(GesSchemaPlanner.Code code, GesPlanType type)
    {
        var key = type.Fields[0];
        var encoding = key.Value.Encoding;
        var max = encoding.MaxCount.ToString(CultureInfo.InvariantCulture);
        var tagName = encoding.TagName ? "true" : "false";
        code.Blank();
        code.Line("/** @internal */");
        code.Open("__key(paths: readonly string[], at: number): Uint8Array {");
        code.Line($"return GesWireRules.keyBytes({Target(key.Base)}, {max}, {tagName}, {Path(key.Value)});");
        code.Close();
        code.Blank();
        code.Line("/** @internal */");
        code.Open("static __readKey(reader: GesBitReader, paths: readonly string[], at: number): Uint8Array {");
        code.Line($"return GesWireRules.readKeyBytes(reader, {N(encoding.Width)}, {max}, {tagName}, {Path(key.Value)});");
        code.Close();
    }

    // The delta of a keyed list: removed positions, added elements and changed positions, or the whole list when either list is
    // out of key order.
    private void KeyedHelpers(GesSchemaPlanner.Code code, GesPlanValue value)
    {
        foreach (var alternative in value.Alternatives) KeyedHelpers(code, alternative);
        if (!GesSchemaPlanner.Keyed(value)) return;
        var encoding = value.Encoding;
        var element = value.Element!;
        var node = N(value.Node);
        var name = ElementName(value);
        var at = $"at + {N(element.Node + 1)}";
        var width = N(encoding.Width);
        var positionWidth = N(encoding.PositionWidth);
        var max = encoding.MaxCount.ToString(CultureInfo.InvariantCulture);
        var next = NextLevel(element);
        var depth = N(value.Depth);
        var text = encoding.TextKey;
        var order = text ? "__key" : "__keyOrder";
        var levelParameter = value.Depth > 0 ? ", level: number" : "";

        code.Blank();
        code.Line("/** @internal */");
        code.Open($"static __ascending{node}(list: readonly {name}[], paths: readonly string[], at: number): boolean {{");
        code.Open("for (let position = 1; position < list.length; position++) {");
        code.Line(text
            ? $"if (GesWireRules.compareBytes(list[position]!.__key(paths, {at}), list[position - 1]!.__key(paths, {at})) <= 0) return false;"
            : $"if (list[position]!.__keyOrder(paths, {at}) <= list[position - 1]!.__keyOrder(paths, {at})) return false;");
        code.Close();
        code.Line("return true;");
        code.Close();

        code.Blank();
        code.Line("/** @internal */");
        code.Open($"static __writeKeyed{node}(list: {name}[], held: {name}[], writer: GesBitWriter, paths: readonly string[], at: number{levelParameter}): boolean {{");
        if (value.Depth > 0)
        {
            // At its depth the List is no longer keyed: it holds nothing and never changes.
            code.Open($"if (level >= {depth}) {{");
            code.Line($"if (list.length + held.length > 0) throw new GesWireError(GesWireError.tooDeep, {Path(value)}, \"deeper than depth {depth}\");");
            code.Line("return false;");
            code.Close();
        }

        code.Line($"if (list.length > {max} || held.length > {max}) {Throw("tooLong", value)}");
        code.Line($"const listAscending = {_owner}.__ascending{node}(list, paths, at);");
        code.Line($"const heldAscending = {_owner}.__ascending{node}(held, paths, at);");
        code.Open("if (!listAscending || !heldAscending) {");
        code.Line($"if ({_owner}.__same{node}(list, held, paths, at{Level(value)})) return false;");
        code.Line("writer.write(1, 1);");
        Write(code, value, "list");
        code.Line("return true;");
        code.Close();
        code.Line("const entry = writer.bitPosition;");
        code.Line("writer.write(0, 1);");
        code.Line("let countBit = writer.bitPosition;");
        code.Line($"writer.write(0, {width});");
        code.Line("let removed = 0;");
        code.Line("let other = 0;");
        code.Open("for (let position = 0; position < held.length; position++) {");
        Match(code, "held", "list", at, text);
        code.Line("if (kept) continue;");
        code.Line($"writer.write(position, {positionWidth});");
        code.Line("removed++;");
        code.Close();
        code.Line($"GesWireRules.setCount(writer, countBit, removed, {width});");
        code.Line("countBit = writer.bitPosition;");
        code.Line($"writer.write(0, {width});");
        code.Line("let added = 0;");
        code.Line("other = 0;");
        code.Open("for (let position = 0; position < list.length; position++) {");
        Match(code, "list", "held", at, text);
        code.Line("if (kept) continue;");
        code.Line($"list[position]!.__writeFields(writer, paths, {at}{next});");
        code.Line("added++;");
        code.Close();
        code.Line($"GesWireRules.setCount(writer, countBit, added, {width});");
        code.Line("countBit = writer.bitPosition;");
        code.Line($"writer.write(0, {width});");
        code.Line("let changed = 0;");
        code.Line("other = 0;");
        code.Open("for (let position = 0; position < held.length; position++) {");
        Match(code, "held", "list", at, text);
        code.Line("if (!kept) continue;");
        code.Line("const start = writer.bitPosition;");
        code.Line($"writer.write(position, {positionWidth});");
        code.Line($"if (list[other]!.__writeDelta(held[position]!, writer, paths, {at}, true{next})) changed++;");
        code.Line("else writer.rewind(start);");
        code.Close();
        code.Line($"GesWireRules.setCount(writer, countBit, changed, {width});");
        code.Line("if (removed > 0 || added > 0 || changed > 0) return true;");
        code.Line("writer.rewind(entry);");
        code.Line("return false;");
        code.Close();

        code.Blank();
        code.Line("/** @internal */");
        code.Open($"static __readKeyed{node}(held: {name}[], reader: GesBitReader, paths: readonly string[], at: number{levelParameter}): {name}[] {{");
        if (value.Depth > 0)
        {
            // At its depth the List takes no bits, so a change there is none.
            code.Open($"if (level >= {depth}) {{");
            code.Line($"if ({_owner}.__same{node}([], held, paths, at, level)) {Throw("invalidDelta", value)}");
            code.Line("return [];");
            code.Close();
        }

        code.Open($"if (reader.read(1, {Path(value)}) === 1) {{");
        code.Line($"let list: {name}[];");
        Read(code, value, "list");
        code.Line($"const listAscending = {_owner}.__ascending{node}(list, paths, at);");
        code.Line($"const heldAscending = {_owner}.__ascending{node}(held, paths, at);");
        code.Line($"if (listAscending && heldAscending) {Throw("invalidDelta", value)}");
        code.Line($"if ({_owner}.__same{node}(list, held, paths, at{Level(value)})) {Throw("invalidDelta", value)}");
        code.Line("return list;");
        code.Close();
        code.Line($"if (!{_owner}.__ascending{node}(held, paths, at)) {Throw("invalidDelta", value)}");
        code.Line("const baselineCount = held.length;");
        Count(code, value, "removedLeft", width, max);
        code.Line("let removedCursor = reader.bitPosition;");
        code.Open("{");
        code.Line("let previous = 0;");
        code.Open("for (let item = 0; item < removedLeft; item++) {");
        code.Line($"const position = reader.read({positionWidth}, {Path(value)});");
        code.Line($"if (position >= baselineCount || (item > 0 && position <= previous)) {Throw("invalidDelta", value)}");
        code.Line("previous = position;");
        code.Close();
        code.Close();
        Count(code, value, "addedLeft", width, max);
        code.Line("let addedCursor = reader.bitPosition;");
        code.Open("{");
        code.Line("let other = 0;");
        code.Line(text ? "let previous: Uint8Array | undefined;" : $"let previous: ReturnType<typeof {name}.__readKeyOrder> | undefined;");
        code.Open("for (let item = 0; item < addedLeft; item++) {");
        code.Line("const start = reader.bitPosition;");
        if (text)
        {
            code.Line($"const order = {name}.__readKey(reader, paths, {at});");
            code.Line($"if (previous !== undefined && GesWireRules.compareBytes(order, previous) <= 0) {Throw("invalidDelta", value)}");
            code.Line("previous = order;");
            code.Open("while (other < held.length) {");
            code.Line($"const next = GesWireRules.compareBytes(held[other]!.__key(paths, {at}), order);");
        }
        else
        {
            code.Line($"const order = {name}.__readKeyOrder(reader, paths, {at});");
            code.Line($"if (previous !== undefined && order <= previous) {Throw("invalidDelta", value)}");
            code.Line("previous = order;");
            code.Open("while (other < held.length) {");
            code.Line($"const key = held[other]!.__keyOrder(paths, {at});");
            code.Line("const next = key === order ? 0 : key > order ? 1 : -1;");
        }

        code.Line($"if (next === 0) {Throw("invalidDelta", value)}");
        code.Line("if (next > 0) break;");
        code.Line("other++;");
        code.Close();
        code.Line("reader.seek(start);");
        code.Line($"new {name}().__readFields(reader, paths, {at}{next});");
        code.Close();
        code.Close();
        Count(code, value, "changedLeft", width, max);
        code.Line("let changedCursor = reader.bitPosition;");
        code.Line($"if (removedLeft === 0 && addedLeft === 0 && changedLeft === 0) {Throw("invalidDelta", value)}");
        code.Line($"if (baselineCount - removedLeft + addedLeft > {max}) {Throw("invalidDelta", value)}");
        code.Line($"const result: {name}[] = [];");
        code.Line("// The next position of a section, read at its cursor, or Infinity when the section has ended.");
        code.Open("const nextRemoved = (): number => {");
        code.Line("if (removedLeft === 0) return Infinity;");
        code.Line("removedLeft--;");
        code.Line("reader.seek(removedCursor);");
        code.Line($"const position = reader.read({positionWidth}, {Path(value)});");
        code.Line("removedCursor = reader.bitPosition;");
        code.Line("return position;");
        code.Close("};");
        code.Open("const nextChanged = (): number => {");
        code.Line("if (changedLeft === 0) return Infinity;");
        code.Line("changedLeft--;");
        code.Line("reader.seek(changedCursor);");
        code.Line($"const position = reader.read({positionWidth}, {Path(value)});");
        code.Line("changedCursor = reader.bitPosition;");
        code.Line("return position;");
        code.Close("};");
        code.Line(text ? "let addedOrder: Uint8Array | undefined;" : $"let addedOrder: ReturnType<typeof {name}.__readKeyOrder> | undefined;");
        code.Open("const readAdded = (): void => {");
        code.Line($"const item = new {name}();");
        code.Line("reader.seek(addedCursor);");
        code.Line($"item.__readFields(reader, paths, {at}{next});");
        code.Line("addedCursor = reader.bitPosition;");
        code.Line("result.push(item);");
        code.Line("addedLeft--;");
        code.Line($"if (addedLeft > 0) addedOrder = {name}.{(text ? "__readKey" : "__readKeyOrder")}(reader, paths, {at});");
        code.Close("};");
        code.Line("let removedPosition = nextRemoved();");
        code.Line("let changedPosition = nextChanged();");
        code.Open("if (addedLeft > 0) {");
        code.Line("reader.seek(addedCursor);");
        code.Line($"addedOrder = {name}.{(text ? "__readKey" : "__readKeyOrder")}(reader, paths, {at});");
        code.Close();
        code.Open("for (let position = 0; position < baselineCount; position++) {");
        code.Line("const element = held[position]!;");
        code.Line($"const order = element.{order}(paths, {at});");
        code.Line(text
            ? "while (addedLeft > 0 && GesWireRules.compareBytes(addedOrder!, order) < 0) readAdded();"
            : "while (addedLeft > 0 && addedOrder! < order) readAdded();");
        code.Open("if (position === removedPosition) {");
        code.Line($"if (position === changedPosition) {Throw("invalidDelta", value)}");
        code.Line("removedPosition = nextRemoved();");
        code.Close("} else if (position === changedPosition) {");
        code.Indent();
        code.Line($"const item = new {name}();");
        code.Line("reader.seek(changedCursor);");
        code.Line($"if (!item.__readDelta(element, reader, paths, {at}, true{next})) {Throw("invalidDelta", element)}");
        code.Line("changedCursor = reader.bitPosition;");
        code.Line("result.push(item);");
        code.Line("const before = changedPosition;");
        code.Line("changedPosition = nextChanged();");
        code.Line($"if (changedPosition <= before) {Throw("invalidDelta", value)}");
        code.Close("} else {");
        code.Indent();
        code.Line($"const item = new {name}();");
        code.Line("item.copyFrom(element);");
        code.Line("result.push(item);");
        code.Close();
        code.Close();
        code.Line("// A changed position beyond the baseline was never reached.");
        code.Line($"if (changedPosition !== Infinity) {Throw("invalidDelta", value)}");
        code.Line("while (addedLeft > 0) readAdded();");
        code.Line("reader.seek(changedCursor);");
        code.Line("return result;");
        code.Close();
    }

    // Finds whether the element at `position` of one list has a key in the other, which advances `other` past smaller keys.
    private static void Match(GesSchemaPlanner.Code code, string list, string otherList, string at, bool text)
    {
        code.Line(text ? $"const order = {list}[position]!.__key(paths, {at});" : $"const order = {list}[position]!.__keyOrder(paths, {at});");
        code.Line("let kept = false;");
        code.Open($"while (other < {otherList}.length) {{");
        if (text)
        {
            code.Line($"const next = GesWireRules.compareBytes({otherList}[other]!.__key(paths, {at}), order);");
            code.Open("if (next >= 0) {");
            code.Line("kept = next === 0;");
        }
        else
        {
            code.Line($"const next = {otherList}[other]!.__keyOrder(paths, {at});");
            code.Open("if (next >= order) {");
            code.Line("kept = next === order;");
        }

        code.Line("break;");
        code.Close();
        code.Line("other++;");
        code.Close();
    }

    private static void Count(GesSchemaPlanner.Code code, GesPlanValue value, string name, string width, string max)
    {
        code.Line($"let {name} = reader.read({width}, {Path(value)});");
        code.Line($"if ({name} > {max}) {Throw("invalidCount", value)}");
    }
}
