// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Wire values, comparison, copying, quantization and deltas of generated TypeScript records, as GesSwiftEmitterDeltas.
// Comparison and deltas use wire values: indices and stored bits, never raw doubles. Locals carry the node of their value.
extension GesTypeScriptEmitter {
    // The level argument that a recursive List's own helpers take.
    static func level(_ value: GesPlanValue) -> String { value.depth > 0 ? ", level" : "" }

    static func scalar(_ value: GesPlanValue) -> Bool {
        switch value.encoding.kind {
        case .boolean, .integer, .quantized, .float, .tag, .flags: true
        case .temporal: GesTemporalPlan.isScalar(value)
        default: false
        }
    }

    static func scalars(_ value: GesPlanValue) -> [GesPlanValue] {
        var result: [GesPlanValue] = scalar(value) ? [value] : []
        result += value.axes
        for corner in value.corners {
            if scalar(corner) { result.append(corner) }
            result += corner.axes
        }
        for alternative in value.alternatives { result += scalars(alternative) }
        if value.item == nil, let element = value.element { result += scalars(element) }
        return result
    }

    static func target(_ field: String) -> String { "this." + member(field) }

    static func other(_ owner: String, _ field: String) -> String { owner + "." + member(field) }

    func extras(_ code: inout Code, _ type: GesPlanType, _ deltas: Bool) throws(GesGeneratorError) {
        for field in type.fields {
            for value in Self.scalars(field.value) { helpers(&code, value) }
        }

        code.blank()
        code.line("/** @internal */")
        Self.function(&code, "__same", "other: \(owner), paths: readonly string[], at: number\(Self.levelParameter(type))", ": boolean") { (inner: inout Code) in
            for field in type.fields {
                if !field.optional {
                    same(&inner, field.value, Self.target(field.base), Self.other("other", field.base), "this", "other")
                    continue
                }

                let node = Self.n(field.value.node)
                inner.line("const a\(node) = \(Self.target(field.base));")
                inner.line("const b\(node) = \(Self.other("other", field.base));")
                inner.line("if ((a\(node) === undefined) !== (b\(node) === undefined)) return false;")
                inner.open("if (a\(node) !== undefined && b\(node) !== undefined) {")
                same(&inner, field.value, "a" + node, "b" + node, "this", "other")
                inner.close()
            }

            for tag in type.tags { inner.line("if (this.\(Self.member(tag.base)) !== other.\(Self.member(tag.base))) return false;") }
            inner.line("return true;")
        }

        code.blank()
        code.line("/** Copies the values of another record into this one. */")
        Self.function(&code, "copyFrom", "other: \(owner)", ": void") { (inner: inout Code) in
            inner.line("if (this === other) return;")
            for field in type.fields { copyField(&inner, field, "other") }
            for tag in type.tags { inner.line("this.\(Self.member(tag.base)) = other.\(Self.member(tag.base));") }
        }

        code.blank()
        code.line("/** @internal */")
        Self.function(&code, "__quantize", "paths: readonly string[], at: number\(Self.levelParameter(type))", ": void") { (inner: inout Code) in
            for field in type.fields {
                if !Self.quantized(field.value) { continue }
                if !field.optional {
                    quantize(&inner, field.value, Self.target(field.base))
                    continue
                }

                let node = Self.n(field.value.node)
                inner.line("let q\(node) = \(Self.target(field.base));")
                inner.open("if (q\(node) !== undefined) {")
                quantize(&inner, field.value, "q" + node)
                inner.line("\(Self.target(field.base)) = q\(node);")
                inner.close()
            }
        }
        if type.isFailure { try recordDeltas(&code, type) }
        if type.isItem { return }

        code.blank()
        code.line("/**")
        code.line(" * Returns whether another \(Self.kind(type)) has the same wire values, so that it writes the same bytes.")
        code.line(" * @throws {@link GesWireError} when a compared value has no wire value, such as a number outside its range.")
        code.line(" */")
        code.open("wireEquals(other: \(owner)): boolean {")
        code.line("return this.__same(other, \(owner).__paths, 0);")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Replaces every quantized value by the value its index decodes to, which a receiver reads.")
        code.line(" * @throws {@link GesWireError} when a quantized value lies outside its range.")
        code.line(" */")
        code.open("quantize(): void {")
        code.line("this.__quantize(\(owner).__paths, 0);")
        code.close()
        if GesSchemaPlanner.textKey(type) {
            textKeyHelpers(&code, type)
        } else if !type.fields.isEmpty && type.fields[0].key {
            keyOrder(&code, type)
        }
        if !deltas { return }
        for field in type.fields { sameHelper(&code, field.value) }
        for field in type.fields { try keyedHelpers(&code, field.value) }
        if type.layout.packedWidth > 0 {
            packedDeltas(&code)
        } else {
            try self.deltas(&code, type)
        }
    }

    // The wire value of a scalar, its read with the checks of its encoding, and its value from a wire value.
    func helpers(_ code: inout Code, _ value: GesPlanValue) {
        let node = Self.n(value.node)
        let type = typeName(value)
        // A date and time value's wire value is that of its count, an integer with a range.
        let temporal = GesTemporalPlan.isScalar(value)
        let count = temporal ? GesTemporalPlan.count(value) : value
        let wire = value.encoding.kind == .boolean ? "number" : wireIsBig(count) ? "bigint" : "number"
        code.blank()
        code.line("/** @internal */")
        Self.function(&code, "static __wire\(node)", "value: \(type), paths: readonly string[], at: number", ": \(wire)") { (inner: inout Code) in
            if value.encoding.kind == .boolean {
                inner.line("return value ? 1 : 0;")
            } else {
                inner.line("return \(wireExpression(&inner, count, temporal ? "value." + GesTemporalPlan.countMember(value.encoding.temporalKind, camel: true) : "value"));")
            }
        }
        code.blank()
        code.line("/** @internal */")
        Self.function(&code, "static __read\(node)", "reader: GesBitReader, paths: readonly string[], at: number", ": \(wire)") { (inner: inout Code) in
            if value.encoding.kind == .boolean {
                inner.line("return reader.read(1, \(Self.path(value)));")
            } else {
                inner.line("return \(readWire(&inner, count));")
            }
        }
        code.blank()
        code.line("/** @internal */")
        if value.encoding.kind == .boolean {
            code.line("static __value\(node)(wire: number): boolean { return wire !== 0; }")
        } else if temporal {
            code.line("static __value\(node)(wire: \(wire)): \(type) { return \(GesTemporalPlan.typeScriptValue(value.encoding.temporalKind, valueExpression(count, "wire"))); }")
        } else {
            code.line("static __value\(node)(wire: \(wire)): \(type) { return \(valueExpression(value, "wire")); }")
        }
    }

    // The members of a handle's wire parts in node order: the id of a type with a part is its root's.
    func handleMembers(_ value: GesPlanValue, _ a: String, _ b: String) -> [(part: GesPlanValue, a: String, b: String)] {
        let (id, version, part) = handleParts(value)
        var members: [(part: GesPlanValue, a: String, b: String)] = [(id, a + GesCSharpEmitter.idMember(value, camel: true), b + GesCSharpEmitter.idMember(value, camel: true))]
        if let version { members.append((version, "\(a).version", "\(b).version")) }
        if let part { members.append((part, "\(a).part", "\(b).part")) }
        return members
    }

    // Whether two parts of handles differ: a Text by its UTF-8 bytes, a hash by its bytes, an integer by its value.
    static func differs(_ part: GesPlanValue, _ a: String, _ b: String) -> String {
        if part.encoding.kind == .text { return "!GesWireRules.sameText(\(a), \(b))" }
        if part.encoding.kind == .bytes { return "(\(a) === undefined || \(b) === undefined ? \(a) !== \(b) : !GesWireRules.sameBytes(\(a), \(b)))" }
        return "\(a) !== \(b)"
    }

    // A handle changes as a group: one change bit per part, then each changed part whole.
    func handleDelta(_ code: inout Code, _ value: GesPlanValue, _ a: String, _ b: String, _ set: String) {
        let node = Self.n(value.node)
        let members = handleMembers(value, a, b)
        code.open("{")
        code.line("const first\(node) = writer.bitPosition;")
        code.line("writer.write(0, \(Self.n(members.count)));")
        for (index, entry) in members.enumerated() {
            let (part, first, second) = entry
            let partNode = Self.n(part.node)
            if part.base == "Version" {
                code.line("const version\(partNode) = \(first);")
                code.line("if (version\(partNode) === undefined) \(Self.throwing("missingVersion", part))")
                code.open("if (\(Self.differs(part, "version" + partNode, second))) {")
                if part.encoding.kind == .bytes {
                    code.line("writer.writeBytes(version\(partNode));")
                } else {
                    write(&code, part, "version" + partNode)
                }
            } else {
                code.open("if (\(Self.differs(part, first, second))) {")
                writeHandleKey(&code, part, first)
            }

            code.line("writer.setBit(first\(node) + \(Self.n(index)));")
            code.line("\(set) = true;")
            code.close()
        }

        code.line("if (!\(set)) writer.rewind(first\(node));")
        code.close()
    }

    // Reads the changed parts of a handle, each different from the baseline's, and builds it from them and the baseline's.
    func readHandleDelta(_ code: inout Code, _ value: GesPlanValue, _ a: String, _ b: String) {
        let node = Self.n(value.node)
        let members = handleMembers(value, a, b)
        code.open("{")
        // The change bits precede the payloads.
        for member in members { code.line("const set\(Self.n(member.part.node)) = reader.read(1, \(Self.path(value))) === 1;") }
        code.line("if (\(members.map { "!set" + Self.n($0.part.node) }.joined(separator: " && "))) \(Self.throwing("invalidDelta", value))")
        for (part, _, second) in members {
            let partNode = Self.n(part.node)
            let local = Self.lowercased(part.base) + node
            if part.base == "Version" {
                code.line("let \(local) = \(second);")
                code.line("if (\(local) === undefined) \(Self.throwing("missingVersion", part))")
            } else {
                code.line("let \(local) = \(second);")
            }
            code.open("if (set\(partNode)) {")
            if part.base == "Version" && part.encoding.kind == .bytes {
                code.line("const hash\(partNode) = new Uint8Array(\(part.encoding.maxCount));")
                code.line("reader.readBytes(hash\(partNode), \(Self.path(part)));")
                code.line("if (GesWireRules.sameBytes(hash\(partNode), \(local))) \(Self.throwing("invalidDelta", part))")
                code.line("\(local) = hash\(partNode);")
            } else if part.encoding.kind == .text {
                code.line(
                    "const text\(partNode) = GesWireRules.readText(reader, \(Self.n(part.encoding.width)), \(part.encoding.maxCount), undefined, \(Self.path(part)));"
                )
                if part.base == "Id" && GesCSharpEmitter.holdsIdValues(value) {
                    code.line("if (!\(GesCSharpEmitter.idType(value)).isIdText(text\(partNode))) \(Self.throwing("invalidText", part))")
                }
                code.line("if (GesWireRules.sameText(text\(partNode), \(local))) \(Self.throwing("invalidDelta", part))")
                code.line("\(local) = text\(partNode);")
            } else {
                code.line("let read\(partNode): bigint;")
                read(&code, part, "read" + partNode)
                code.line("if (read\(partNode) === \(local)) \(Self.throwing("invalidDelta", part))")
                code.line("\(local) = read\(partNode);")
            }

            code.close()
        }

        code.line("\(a) = \(Self.handleConstruction(value, members.contains { $0.part.base == "Version" }, node));")
        code.close()
    }

    // ASCII letters folded to lowercase, as C# ToLowerInvariant does for the part names Id, Version and Part.
    static func lowercased(_ text: String) -> String {
        String(String.UnicodeScalarView(text.unicodeScalars.map { $0.value >= 65 && $0.value <= 90 ? Unicode.Scalar($0.value + 32)! : $0 }))
    }

    // Returns false from the enclosing function when the wire values of a and b differ.
    func same(_ code: inout Code, _ value: GesPlanValue, _ a: String, _ b: String, _ ownerA: String, _ ownerB: String) {
        let node = Self.n(value.node)
        switch value.encoding.kind {
        case .boolean:
            code.line("if (\(a) !== \(b)) return false;")
        case .handle:
            for (part, first, second) in handleMembers(value, a, b) { code.line("if (\(Self.differs(part, first, second))) return false;") }
        case .temporal where GesTemporalPlan.isScalar(value), .integer, .quantized, .float, .tag, .flags:
            code.line("if (\(owner).__wire\(node)(\(a), paths, at) !== \(owner).__wire\(node)(\(b), paths, at)) return false;")
        case .text:
            code.line("if (!GesWireRules.sameText(\(a), \(b))) return false;")
        case .bytes:
            code.line("if (!GesWireRules.sameBytes(\(a), \(b))) return false;")
        case .point, .vector:
            for axis in value.axes { same(&code, axis, a + "." + Self.member(axis.base), b + "." + Self.member(axis.base), ownerA, ownerB) }
        case .box, .disc, .temporal:
            for corner in value.corners { same(&code, corner, a + "." + Self.member(corner.base), b + "." + Self.member(corner.base), ownerA, ownerB) }
        case .schema:
            code.line("if (!\(a).__same(\(b), paths, at + \(Self.n(value.node + 1))\(Self.nextLevel(value)))) return false;")
        case .list:
            if value.depth > 0 { Self.openLevels(&code, value, "\(a).length + \(b).length") }
            code.line("if (\(a).length !== \(b).length) return false;")
            code.open("for (let index\(node) = 0; index\(node) < \(a).length; index\(node)++) {")
            let element = value.element!
            if value.item != nil {
                code.line("if (!\(a)[index\(node)]!.__same(\(b)[index\(node)]!, paths, at + \(Self.n(element.node))\(Self.itemLevel(element)))) return false;")
            } else {
                same(&code, element, "\(a)[index\(node)]!", "\(b)[index\(node)]!", ownerA, ownerB)
            }
            code.close()
            if value.depth > 0 { code.close() }
        case .union:
            code.line("if (\(a) !== \(b)) return false;")
            if !value.alternatives.contains(where: { $0.encoding.kind != .nothing }) { break }
            code.line("switch (\(a)) {")
            for alternative in value.alternatives {
                if alternative.encoding.kind == .nothing { continue }
                code.open("case \(Self.quote(Self.member(alternative.label))):")
                same(&code, alternative, Self.other(ownerA, alternative.base), Self.other(ownerB, alternative.base), ownerA, ownerB)
                code.line("break;")
                code.dedent()
            }

            code.line("}")
        default:
            break
        }
    }

    // Copies a field of another record, `other` or the baseline, into this one.
    func copyField(_ code: inout Code, _ field: GesPlanField, _ other: String) {
        if !field.optional {
            copy(&code, field.value, Self.target(field.base), Self.other(other, field.base), other)
            return
        }

        let node = Self.n(field.value.node)
        code.line("const copy\(node) = \(Self.other(other, field.base));")
        code.open("if (copy\(node) === undefined) {")
        code.line("\(Self.target(field.base)) = undefined;")
        code.close("} else {")
        code.indent()
        code.line("let local\(node): \(typeName(field.value)) = \(Self.target(field.base)) ?? \(zero(field.value));")
        copy(&code, field.value, "local" + node, "copy" + node, other)
        code.line("\(Self.target(field.base)) = local\(node);")
        code.close()
    }

    // Copies b into a: immutable values by reference, records into a's own, lists and bytes as new arrays.
    func copy(_ code: inout Code, _ value: GesPlanValue, _ a: String, _ b: String, _ ownerB: String) {
        switch value.encoding.kind {
        case .schema:
            code.line("\(a).copyFrom(\(b));")
        case .list:
            code.line("\(a) = \(copyList(value, b));")
        case .bytes:
            code.line("\(a) = \(b).slice();")
        case .flags:
            code.line("\(a) = new Set(\(b));")
        case .union:
            code.line("\(a) = \(b);")
            if !value.alternatives.contains(where: { $0.encoding.kind != .nothing }) { break }
            code.line("switch (\(a)) {")
            for alternative in value.alternatives {
                if alternative.encoding.kind == .nothing { continue }
                code.open("case \(Self.quote(Self.member(alternative.label))):")
                copy(&code, alternative, Self.target(alternative.base), Self.other(ownerB, alternative.base), ownerB)
                code.line("break;")
                code.dedent()
            }

            code.line("}")
        default:
            code.line("\(a) = \(b);")
        }
    }

    // A new array with copies of a list's elements.
    func copyList(_ value: GesPlanValue, _ list: String) -> String {
        let element = value.element!
        let node = Self.n(value.node)
        if value.item != nil || element.encoding.kind == .schema {
            return "\(list).map((item\(node)) => { const copy\(node) = new \(elementName(value))(); copy\(node).copyFrom(item\(node)); return copy\(node); })"
        }
        switch element.encoding.kind {
        case .bytes: return "\(list).map((item\(node)) => item\(node).slice())"
        case .flags: return "\(list).map((item\(node)) => new Set(item\(node)))"
        default: return "[...\(list)]"
        }
    }

    // The value of an immutable quantized value: a quantized number or a Point, Vector, Box or Disc of quantized parts.
    func quantizedValue(_ value: GesPlanValue, _ expression: String) -> String {
        let node = Self.n(value.node)
        switch value.encoding.kind {
        case .quantized:
            return "\(owner).__value\(node)(\(owner).__wire\(node)(\(expression), paths, at))"
        case .point, .vector:
            var axes: [String] = []
            for axis in ["X", "Y", "Z"] {
                let plan = value.axes.first { $0.base == axis }
                let member = expression + "." + Self.member(axis)
                if let plan, Self.quantized(plan) { axes.append(quantizedValue(plan, member)) } else { axes.append(member) }
            }

            return "new \(value.encoding.kind == .point ? "GesPoint" : "GesVector")(\(axes.joined(separator: ", ")))"
        case .box:
            let corners = value.corners.map { corner in
                Self.quantized(corner) ? quantizedValue(corner, expression + "." + Self.member(corner.base)) : expression + "." + Self.member(corner.base)
            }
            return "new GesBox(\(corners.joined(separator: ", ")))"
        default:
            // A Disc: its centre and radius; a block may leave out the radius, which then stays.
            let center = value.corners.first { $0.label == "center" }
            let radius = value.corners.first { $0.label == "radius" }
            let centerValue = center.map { Self.quantized($0) ? quantizedValue($0, expression + ".center") : expression + ".center" } ?? expression + ".center"
            let radiusValue = radius.map { Self.quantized($0) ? quantizedValue($0, expression + ".radius") : expression + ".radius" } ?? expression + ".radius"
            return "new GesDisc(\(centerValue), \(radiusValue))"
        }
    }

    func quantize(_ code: inout Code, _ value: GesPlanValue, _ target: String) {
        let node = Self.n(value.node)
        switch value.encoding.kind {
        case .quantized, .point, .vector, .box, .disc:
            code.line("\(target) = \(quantizedValue(value, target));")
        case .schema:
            code.line("\(target).__quantize(paths, at + \(Self.n(value.node + 1))\(Self.nextLevel(value)));")
        case .list:
            let element = value.element!
            if value.depth > 0 { Self.openLevels(&code, value, target + ".length") }
            code.open("for (let index\(node) = 0; index\(node) < \(target).length; index\(node)++) {")
            if value.item != nil {
                code.line("\(target)[index\(node)]!.__quantize(paths, at + \(Self.n(element.node))\(Self.itemLevel(element)));")
            } else if element.encoding.kind == .schema {
                code.line("\(target)[index\(node)]!.__quantize(paths, at + \(Self.n(element.node + 1))\(Self.nextLevel(element)));")
            } else {
                code.line("\(target)[index\(node)] = \(quantizedValue(element, "\(target)[index\(node)]!"));")
            }
            code.close()
            if value.depth > 0 { code.close() }
        case .union:
            code.line("switch (\(target)) {")
            for alternative in value.alternatives {
                if !Self.quantized(alternative) { continue }
                code.open("case \(Self.quote(Self.member(alternative.label))):")
                quantize(&code, alternative, Self.target(alternative.base))
                code.line("break;")
                code.dedent()
            }

            code.line("}")
        default:
            break
        }
    }

    // A Point without axes, the centre of a Disc whose block names only the radius, which transmits nothing.
    static func empty(_ value: GesPlanValue) -> Bool { value.encoding.kind == .point && value.axes.isEmpty }

    // Whether quantizing changes anything below a value: a quantized number, or a record, which may hold one.
    static func quantized(_ value: GesPlanValue) -> Bool {
        switch value.encoding.kind {
        case .schema: true
        case .quantized: true
        case .point, .vector: value.axes.contains(where: quantized)
        case .box, .disc: value.corners.contains(where: quantized)
        case .union: value.alternatives.contains(where: quantized)
        case .list: value.item != nil || quantized(value.element!)
        default: false
        }
    }

    // The delta of a packed record: a change bit and, when the record differs, all of its fields.
    func packedDeltas(_ code: inout Code) {
        let name = owner
        code.blank()
        code.line("/**")
        code.line(" * Writes the delta against a baseline: a change bit and, when the records differ, the record's fields.")
        code.line(" * @returns The number of bytes written.")
        code.line(" * @throws {@link GesWireError} when a value does not fit its field or the buffer is too small.")
        code.line(" */")
        code.open("writeDelta(baseline: \(name), buffer: Uint8Array): number {")
        code.line("const writer = new GesBitWriter(buffer);")
        code.line("this.__writeDelta(baseline, writer);")
        code.line("return writer.finish();")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Counts the bytes that `writeDelta` writes against a baseline, without writing them.")
        code.line(" * @throws {@link GesWireError} when a value does not fit its field.")
        code.line(" */")
        code.open("deltaEncodedByteCount(baseline: \(name)): number {")
        code.line("const writer = GesBitWriter.counting();")
        code.line("this.__writeDelta(baseline, writer);")
        code.line("return writer.finish();")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Writes the delta against a baseline into a new array of its exact size.")
        code.line(" * @throws {@link GesWireError} when a value does not fit its field.")
        code.line(" */")
        code.open("deltaEncoded(baseline: \(name)): Uint8Array {")
        code.line("const buffer = new Uint8Array(this.deltaEncodedByteCount(baseline));")
        code.line("this.writeDelta(baseline, buffer);")
        code.line("return buffer;")
        code.close()
        code.blank()
        code.open("private __writeDelta(baseline: \(name), writer: GesBitWriter): void {")
        code.line("const paths = \(name).__paths;")
        code.open("if (this.__same(baseline, paths, 0)) {")
        code.line("writer.write(0, 1);")
        code.close("} else {")
        code.indent()
        code.line("writer.write(1, 1);")
        code.line("this.__writeFields(writer, paths, 0);")
        code.close()
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Reads a delta against a baseline into this instance. After an error its values are unspecified.")
        code.line(" * @returns The number of bytes the delta occupies.")
        code.line(" * @throws {@link GesWireError} when the data is no valid delta, such as a record equal to the baseline.")
        code.line(" */")
        code.open("readDelta(data: Uint8Array, baseline: \(name), byteLimit: number = Number.MAX_SAFE_INTEGER): number {")
        code.line("if (this === baseline) throw new GesWireError(GesWireError.overlappingBuffers, \"\");")
        code.line("const reader = new GesBitReader(data, byteLimit);")
        code.line("const paths = \(name).__paths;")
        code.open("if (reader.read(1, \"\") === 0) {")
        code.line("this.copyFrom(baseline);")
        code.close("} else {")
        code.indent()
        code.line("this.__readFields(reader, paths, 0);")
        code.line("if (this.__same(baseline, paths, 0)) throw new GesWireError(GesWireError.invalidDelta, \"\");")
        code.close()
        code.line("return reader.finish();")
        code.close()
    }

    func deltas(_ code: inout Code, _ type: GesPlanType) throws(GesGeneratorError) {
        let name = owner
        let key = !type.fields.isEmpty && type.fields[0].key ? type.fields[0] : nil
        var body: [String] = []
        if let key, GesSchemaPlanner.textKey(type) {
            // A Text key compares and is written as its UTF-8 bytes.
            body.append("const paths = \(name).__paths;")
            body.append("const key = this.__key(paths, 0);")
            body.append("if (GesWireRules.compareBytes(key, baseline.__key(paths, 0)) !== 0) throw new GesWireError(GesWireError.keyMismatch, paths[0]!);")
            body.append("writer.write(key.length, \(Self.n(key.value.encoding.width)));")
            body.append("writer.writeBytes(key);")
        } else if let key {
            body.append("const paths = \(name).__paths;")
            body.append("const key = \(name).__wire0(\(Self.target(key.base)), paths, 0);")
            body.append("if (key !== \(name).__wire0(\(Self.other("baseline", key.base)), paths, 0)) throw new GesWireError(GesWireError.keyMismatch, paths[0]!);")
            body.append("writer.write(key, \(Self.n(key.value.encoding.width)));")
        }

        body.append("this.__writeDelta(baseline, writer, \(name).__paths, 0, true);")
        code.blank()
        code.line("/**")
        code.line(" * Writes what differs from a baseline, the full record the receiver holds; `maxByteCount` bytes always suffice.")
        code.line(" * @returns The number of bytes written.")
        code.line(" * @throws {@link GesWireError} when a value does not fit its field, the keys differ, or the buffer is too small.")
        code.line(" */")
        code.open("writeDelta(baseline: \(name), buffer: Uint8Array): number {")
        code.line("const writer = new GesBitWriter(buffer);")
        for line in body { code.line(line) }
        code.line("return writer.finish();")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Counts the bytes that `writeDelta` writes against a baseline, without writing them.")
        code.line(" * @throws {@link GesWireError} when a value does not fit its field or the keys differ.")
        code.line(" */")
        code.open("deltaEncodedByteCount(baseline: \(name)): number {")
        code.line("const writer = GesBitWriter.counting();")
        for line in body { code.line(line) }
        code.line("return writer.finish();")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Writes what differs from a baseline into a new array of its exact size.")
        code.line(" * @throws {@link GesWireError} when a value does not fit its field or the keys differ.")
        code.line(" */")
        code.open("deltaEncoded(baseline: \(name)): Uint8Array {")
        code.line("// A delta writes some bits it drops again, so the buffer takes every byte the writing reaches.")
        code.line("const writer = GesBitWriter.counting();")
        for line in body { code.line(line) }
        code.line("const count = writer.finish();")
        code.line("const buffer = new Uint8Array(writer.requiredByteCount);")
        code.line("this.writeDelta(baseline, buffer);")
        code.line("return buffer.length === count ? buffer : buffer.slice(0, count);")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Reads a delta against a baseline into this instance. After an error its values are unspecified.")
        code.line(" * @param data - The delta; it may continue after it.")
        code.line(" * @param baseline - The baseline, another instance.")
        code.line(" * @param byteLimit - An optional limit on the bytes of this delta.")
        code.line(" * @returns The number of bytes the delta occupies.")
        code.line(" * @throws {@link GesWireError} when the data is no valid delta for this baseline.")
        code.line(" */")
        code.open("readDelta(data: Uint8Array, baseline: \(name), byteLimit: number = Number.MAX_SAFE_INTEGER): number {")
        code.line("if (this === baseline) throw new GesWireError(GesWireError.overlappingBuffers, \"\");")
        code.line("const reader = new GesBitReader(data, byteLimit);")
        if key != nil && GesSchemaPlanner.textKey(type) {
            code.line("const paths = \(name).__paths;")
            code.line("const key = \(name).__readKey(reader, paths, 0);")
            code.line("if (GesWireRules.compareBytes(key, baseline.__key(paths, 0)) !== 0) throw new GesWireError(GesWireError.invalidDelta, paths[0]!);")
        } else if let key {
            code.line("const paths = \(name).__paths;")
            code.line("const key = \(name).__read0(reader, paths, 0);")
            code.line("if (key !== \(name).__wire0(\(Self.other("baseline", key.base)), paths, 0)) throw new GesWireError(GesWireError.invalidDelta, paths[0]!);")
        }

        code.line("this.__readDelta(baseline, reader, \(name).__paths, 0, true);")
        code.line("return reader.finish();")
        code.close()
        try recordDeltas(&code, type)
    }

    // The changed fields of a record inside another one, or of the root, whose key its delta names.
    private func recordDeltas(_ code: inout Code, _ type: GesPlanType) throws(GesGeneratorError) {
        let name = owner
        let key = !type.fields.isEmpty && type.fields[0].key ? type.fields[0] : nil
        let count = Self.n(type.fields.count)
        let counted = key == nil ? count : "top ? \(Self.n(type.fields.count - 1)) : \(count)"
        let parameters = "baseline: \(name), writer: GesBitWriter, paths: readonly string[], at: number, top: boolean\(Self.levelParameter(type))"
        code.blank()
        code.line("/** @internal */")
        try Self.function(&code, "__writeDelta", parameters, ": boolean") { (inner: inout Code) throws(GesGeneratorError) in
            if type.fields.isEmpty {
                // A schema without fields has no change bits and never changes.
                inner.line("return false;")
                return
            }

            inner.line("const first = writer.bitPosition;")
            inner.line("let left = \(counted);")
            inner.open("while (left > 0) {")
            inner.line("writer.write(0, left < 32 ? left : 32);")
            inner.line("left -= 32;")
            inner.close()
            inner.line("let changed = false;")
            inner.line("let ordinal = 0;")
            for field in type.fields {
                let node = Self.n(field.value.node)
                inner.open(field.key ? "if (!top) {" : "{")
                inner.line("let set\(node) = false;")
                try deltaField(&inner, field, "set\(node)")
                inner.open("if (set\(node)) {")
                inner.line("writer.setBit(first + ordinal);")
                inner.line("changed = true;")
                inner.close()
                inner.line("ordinal++;")
                inner.close()
            }

            inner.line("return changed;")
        }
        code.blank()
        code.line("/** @internal */")
        try Self.function(&code, "__readDelta", GesComputedEmitter.replace(parameters, "writer: GesBitWriter", "reader: GesBitReader"), ": boolean") { (inner: inout Code) throws(GesGeneratorError) in
            if type.fields.isEmpty {
                inner.line("return false;")
                return
            }

            inner.line("const fieldCount = \(counted);")
            inner.line("reader.require(fieldCount, at === 0 ? \"\" : paths[at - 1]!);")
            inner.line("const changeBits = reader.bitPosition;")
            inner.line("reader.seek(changeBits + fieldCount);")
            inner.line("let changed = false;")
            inner.line("let ordinal = 0;")
            for field in type.fields {
                let node = Self.n(field.value.node)
                inner.open(field.key ? "if (!top) {" : "{")
                inner.line("const payload\(node) = reader.bitPosition;")
                inner.line("reader.seek(changeBits + ordinal);")
                inner.line("const set\(node) = reader.read(1, \(Self.path(field.value))) === 1;")
                inner.line("reader.seek(payload\(node));")
                inner.open("if (set\(node)) {")
                try readDeltaField(&inner, field)
                inner.line("changed = true;")
                inner.close("} else {")
                inner.indent()
                copyField(&inner, field, "baseline")
                inner.close()
                inner.line("ordinal++;")
                if !field.key {
                    inner.close()
                    continue
                }

                // Without a change bit the key equals the baseline's: the caller has compared it, or it identifies a list element.
                inner.close("} else {")
                inner.indent()
                if field.value.encoding.kind == .text {
                    inner.line("baseline.__key(paths, at);")
                    inner.line("\(Self.target(field.base)) = \(Self.other("baseline", field.base));")
                } else {
                    inner.line("\(Self.target(field.base)) = \(name).__value0(\(name).__wire0(\(Self.other("baseline", field.base)), paths, at));")
                }
                inner.close()
            }

            inner.line("return changed;")
        }
    }

    func deltaField(_ code: inout Code, _ field: GesPlanField, _ set: String) throws(GesGeneratorError) {
        if !field.optional {
            try deltaPayload(&code, field.value, Self.target(field.base), Self.other("baseline", field.base), set)
            return
        }

        let node = Self.n(field.value.node)
        code.line("const a\(node) = \(Self.target(field.base));")
        code.line("const b\(node) = \(Self.other("baseline", field.base));")
        code.open("if ((a\(node) === undefined) !== (b\(node) === undefined)) {")
        code.line("writer.write(a\(node) !== undefined ? 1 : 0, 1);")
        code.open("if (a\(node) !== undefined) {")
        write(&code, field.value, "a" + node)
        code.close()
        code.line("\(set) = true;")
        code.close("} else if (a\(node) !== undefined && b\(node) !== undefined) {")
        code.indent()
        code.line("const presence\(node) = writer.bitPosition;")
        code.line("writer.write(1, 1);")
        try deltaPayload(&code, field.value, "a" + node, "b" + node, set)
        code.line("if (!\(set)) writer.rewind(presence\(node));")
        code.close()
    }

    func deltaPayload(_ code: inout Code, _ value: GesPlanValue, _ a: String, _ b: String, _ set: String) throws(GesGeneratorError) {
        let encoding = value.encoding
        let node = Self.n(value.node)
        let width = Self.n(encoding.width)
        switch encoding.kind {
        case .boolean:
            code.line("if (\(a) !== \(b)) \(set) = true;")
        case .temporal where GesTemporalPlan.isScalar(value), .integer, .quantized, .float, .tag, .flags:
            code.open("{")
            code.line("const value\(node) = \(owner).__wire\(node)(\(a), paths, at);")
            code.line("const held\(node) = \(owner).__wire\(node)(\(b), paths, at);")
            code.open("if (value\(node) !== held\(node)) {")
            if encoding.deltaRange == 0 {
                code.line(Self.writeWire(value, "value" + node))
            } else {
                try checkDeltaRange(value)
                code.line(
                    "GesWireRules.writeDeltaRange(writer, value\(node), held\(node), \(Self.unsigned(encoding.maxIndex)), \(encoding.wrapping ? "true" : "false"), "
                        + "\(Self.unsigned(encoding.deltaRange)), \(Self.n(encoding.deltaWidth)), \(width));"
                )
            }

            code.line("\(set) = true;")
            code.close()
            code.close()
        case .list where encoding.keyed:
            code.line("if (\(owner).__writeKeyed\(node)(\(a), \(b), writer, paths, at\(Self.level(value)))) \(set) = true;")
        case .handle:
            handleDelta(&code, value, a, b, set)
        case .text, .bytes, .list:
            code.open("if (!\(owner).__same\(node)(\(a), \(b), paths, at\(Self.level(value)))) {")
            write(&code, value, a)
            code.line("\(set) = true;")
            code.close()
        case .point, .vector:
            code.open("{")
            code.line("const first\(node) = writer.bitPosition;")
            code.line("writer.write(0, \(Self.n(value.axes.count)));")
            for (index, axis) in value.axes.enumerated() {
                code.open("{")
                code.line("let set\(Self.n(axis.node)) = false;")
                try deltaPayload(&code, axis, a + "." + Self.member(axis.base), b + "." + Self.member(axis.base), "set\(Self.n(axis.node))")
                code.open("if (set\(Self.n(axis.node))) {")
                code.line("writer.setBit(first\(node) + \(Self.n(index)));")
                code.line("\(set) = true;")
                code.close()
                code.close()
            }

            for axis in GesSchemaPlanner.omitted(value) { code.line("if (\(a).\(Self.member(axis)) !== 0) \(Self.throwing("typeMismatch", value))") }
            code.line("if (!\(set)) writer.rewind(first\(node));")
            code.close()
        case .box, .disc, .temporal:
            // A nested delta of the corners, each one of a Point, or of a disc's centre and radius, or of a Duration's parts.
            code.open("{")
            code.line("const first\(node) = writer.bitPosition;")
            code.line("writer.write(0, \(Self.n(value.corners.count)));")
            for (index, corner) in value.corners.enumerated() {
                if Self.empty(corner) {
                    // A centre without axes transmits nothing: its change bit stays clear, and it must lie at the origin.
                    for axis in GesSchemaPlanner.omitted(corner) {
                        code.line("if (\(a).\(Self.member(corner.base)).\(Self.member(axis)) !== 0) \(Self.throwing("typeMismatch", corner))")
                    }
                    continue
                }

                code.open("{")
                code.line("let set\(Self.n(corner.node)) = false;")
                try deltaPayload(&code, corner, a + "." + Self.member(corner.base), b + "." + Self.member(corner.base), "set\(Self.n(corner.node))")
                code.open("if (set\(Self.n(corner.node))) {")
                code.line("writer.setBit(first\(node) + \(Self.n(index)));")
                code.line("\(set) = true;")
                code.close()
                code.close()
            }

            if value.encoding.kind == .disc && value.corners.count == 1 { code.line("if (\(a).radius !== 0) \(Self.throwing("typeMismatch", value))") }
            for excluded in GesTemporalPlan.isDuration(value) ? GesTemporalPlan.excluded(value) : [] {
                code.line("if (\(a).\(Self.member(excluded)) !== 0) \(Self.throwing("outOfRange", value))")
            }
            code.line("if (!\(set)) writer.rewind(first\(node));")
            code.close()
        case .schema where value.packed != nil:
            // A packed record changes as a whole: its fields follow the change bit.
            code.open("if (!\(a).__same(\(b), paths, at + \(Self.n(value.node + 1)))) {")
            write(&code, value, a)
            code.line("\(set) = true;")
            code.close()
        case .schema:
            code.open("{")
            code.line("const start\(node) = writer.bitPosition;")
            code.open("if (\(a).__writeDelta(\(b), writer, paths, at + \(Self.n(value.node + 1)), false\(Self.nextLevel(value)))) {")
            code.line("\(set) = true;")
            code.close("} else {")
            code.line("    writer.rewind(start\(node));")
            code.line("}")
            code.close()
        case .union:
            code.open("if (\(a) !== \(b)) {")
            write(&code, value, a)
            code.line("\(set) = true;")
            code.close("} else {")
            code.indent()
            code.line("const entry\(node) = writer.bitPosition;")
            code.line("switch (\(a)) {")
            for (index, alternative) in value.alternatives.enumerated() {
                code.open("case \(Self.quote(Self.member(alternative.label))):")
                code.line("writer.write(\(Self.n(index)), \(width));")
                if alternative.encoding.kind != .nothing {
                    try deltaPayload(&code, alternative, Self.target(alternative.base), Self.other("baseline", alternative.base), set)
                }
                code.line("break;")
                code.dedent()
            }

            code.line("}")
            code.line("if (!\(set)) writer.rewind(entry\(node));")
            code.close()
        default:
            break
        }
    }

    // The range form of a delta works on number indices; an index beyond 2^53 − 1 with one is not supported.
    func checkDeltaRange(_ value: GesPlanValue) throws(GesGeneratorError) {
        if wireIsBig(value) {
            throw GesGeneratorError(
                GesGeneratorError.unsupported,
                "TypeScript code does not support `delta within` on the field '\(value.base)', whose indices exceed 2^53 - 1."
            )
        }
    }

    func readDeltaField(_ code: inout Code, _ field: GesPlanField) throws(GesGeneratorError) {
        if !field.optional {
            try readDeltaPayload(&code, field.value, Self.target(field.base), Self.other("baseline", field.base))
            return
        }

        let node = Self.n(field.value.node)
        let type = typeName(field.value)
        code.line("const present\(node) = reader.read(1, \(Self.path(field.value))) === 1;")
        code.line("const stored\(node) = \(Self.other("baseline", field.base));")
        code.line("if (!present\(node) && stored\(node) === undefined) \(Self.throwing("invalidDelta", field.value))")
        code.open("if (present\(node) && stored\(node) !== undefined) {")
        code.line("let local\(node): \(type) = \(Self.target(field.base)) ?? \(zero(field.value));")
        try readDeltaPayload(&code, field.value, "local" + node, "stored" + node)
        code.line("\(Self.target(field.base)) = local\(node);")
        code.close("} else if (present\(node)) {")
        code.indent()
        code.line("let local\(node): \(type) = \(Self.target(field.base)) ?? \(zero(field.value));")
        code.line("if (local\(node) === stored\(node)) local\(node) = \(zero(field.value));")
        read(&code, field.value, "local" + node)
        code.line("\(Self.target(field.base)) = local\(node);")
        code.close("} else {")
        code.line("    \(Self.target(field.base)) = undefined;")
        code.line("}")
    }

    func readDeltaPayload(_ code: inout Code, _ value: GesPlanValue, _ a: String, _ b: String) throws(GesGeneratorError) {
        let encoding = value.encoding
        let node = Self.n(value.node)
        let width = Self.n(encoding.width)
        switch encoding.kind {
        case .boolean:
            code.line("\(a) = !\(b);")
        case .handle:
            readHandleDelta(&code, value, a, b)
        case .temporal where GesTemporalPlan.isScalar(value), .integer, .quantized, .float, .tag, .flags:
            if encoding.deltaRange == 0 {
                code.open("{")
                code.line("const held\(node) = \(owner).__wire\(node)(\(b), paths, at);")
                code.line("const value\(node) = \(owner).__read\(node)(reader, paths, at);")
                code.line("if (value\(node) === held\(node)) \(Self.throwing("invalidDelta", value))")
                code.line("\(a) = \(owner).__value\(node)(value\(node));")
                code.close()
                break
            }
            // Only integers and quantized numbers take the range form; other kinds with one write nothing here, as in C#.
            if encoding.kind != .integer && encoding.kind != .quantized { break }
            try checkDeltaRange(value)
            code.line("\(a) = \(owner).__value\(node)(")
            code.line(
                "    GesWireRules.readDeltaRange(reader, \(owner).__wire\(node)(\(b), paths, at), \(Self.unsigned(encoding.maxIndex)), \(encoding.wrapping ? "true" : "false"), "
                    + "\(Self.unsigned(encoding.deltaRange)), \(Self.n(encoding.deltaWidth)), \(width), \(Self.path(value))),"
            )
            code.line(");")
        case .list where encoding.keyed:
            code.line("\(a) = \(owner).__readKeyed\(node)(\(b), reader, paths, at\(Self.level(value)));")
        case .text, .bytes, .list:
            read(&code, value, a)
            code.line("if (\(owner).__same\(node)(\(a), \(b), paths, at\(Self.level(value)))) \(Self.throwing("invalidDelta", value))")
        case .point, .vector:
            code.open("{")
            code.line("reader.require(\(Self.n(value.axes.count)), \(Self.path(value)));")
            code.line("const bits\(node) = reader.bitPosition;")
            code.line("reader.seek(bits\(node) + \(Self.n(value.axes.count)));")
            code.line("let changed\(node) = false;")
            var axes: [String] = []
            for (index, axis) in value.axes.enumerated() {
                let axisNode = Self.n(axis.node)
                let local = Self.member(axis.base) + axisNode
                code.line("let \(local) = \(b).\(Self.member(axis.base));")
                code.open("{")
                code.line("const payload\(axisNode) = reader.bitPosition;")
                code.line("reader.seek(bits\(node) + \(Self.n(index)));")
                code.line("const set\(axisNode) = reader.read(1, \(Self.path(axis))) === 1;")
                code.line("reader.seek(payload\(axisNode));")
                code.open("if (set\(axisNode)) {")
                try readDeltaPayload(&code, axis, local, "\(b).\(Self.member(axis.base))")
                code.line("changed\(node) = true;")
                code.close()
                code.close()
            }

            for axis in ["X", "Y", "Z"] {
                let plan = value.axes.first { $0.base == axis }
                axes.append(plan.map { Self.member(axis) + Self.n($0.node) } ?? "0")
            }

            while let last = axes.last, last == "0" { axes.removeLast() }
            code.line("if (!changed\(node)) \(Self.throwing("invalidDelta", value))")
            code.line("\(a) = new \(encoding.kind == .point ? "GesPoint" : "GesVector")(\(axes.joined(separator: ", ")));")
            code.close()
        case .box, .disc, .temporal:
            // The corners start as the baseline's; the box orders what the delta changes. A disc takes its centre and radius
            // likewise, and a Duration its parts.
            code.open("{")
            code.line("reader.require(\(Self.n(value.corners.count)), \(Self.path(value)));")
            code.line("const bits\(node) = reader.bitPosition;")
            code.line("reader.seek(bits\(node) + \(Self.n(value.corners.count)));")
            code.line("let changed\(node) = false;")
            for (index, corner) in value.corners.enumerated() {
                let cornerNode = Self.n(corner.node)
                code.line("\(Self.empty(corner) ? "const" : "let") \(corner.label)\(node) = \(b).\(Self.member(corner.base));")
                if Self.empty(corner) {
                    // A centre without axes never changes, so its change bit must be clear in the canonical delta.
                    code.open("{")
                    code.line("const payload\(cornerNode) = reader.bitPosition;")
                    code.line("reader.seek(bits\(node) + \(Self.n(index)));")
                    code.line("if (reader.read(1, \(Self.path(corner))) === 1) \(Self.throwing("invalidDelta", corner))")
                    code.line("reader.seek(payload\(cornerNode));")
                    code.close()
                    continue
                }

                code.open("{")
                code.line("const payload\(cornerNode) = reader.bitPosition;")
                code.line("reader.seek(bits\(node) + \(Self.n(index)));")
                code.line("const set\(cornerNode) = reader.read(1, \(Self.path(corner))) === 1;")
                code.line("reader.seek(payload\(cornerNode));")
                code.open("if (set\(cornerNode)) {")
                try readDeltaPayload(&code, corner, corner.label + node, b + "." + Self.member(corner.base))
                code.line("changed\(node) = true;")
                code.close()
                code.close()
            }

            code.line("if (!changed\(node)) \(Self.throwing("invalidDelta", value))")
            if encoding.kind == .temporal {
                // Nonzero parts of different signs are no Duration.
                if let mixed = GesTemporalPlan.mixedSigns(value, node) { code.line("if (\(mixed)) \(Self.throwing("outOfRange", value))") }
                code.line("\(a) = new GesDuration(\(GesTemporalPlan.parts(value, node)));")
            } else if encoding.kind == .disc {
                let hasRadius = value.corners.contains { $0.label == "radius" }
                code.line("\(a) = new GesDisc(center\(node), \(hasRadius ? "radius" + node : "0"));")
            } else {
                code.line("\(a) = new GesBox(lower\(node), upper\(node));")
            }
            code.close()
        case .schema where value.packed != nil:
            code.line("if (\(a) === \(b)) \(a) = new \(typeName(value))();")
            read(&code, value, a)
            code.line("if (\(a).__same(\(b), paths, at + \(Self.n(value.node + 1)))) \(Self.throwing("invalidDelta", value))")
        case .schema:
            code.line("if (\(a) === \(b)) \(a) = new \(typeName(value))();")
            code.line("if (!\(a).__readDelta(\(b), reader, paths, at + \(Self.n(value.node + 1)), false\(Self.nextLevel(value)))) \(Self.throwing("invalidDelta", value))")
        case .union:
            code.open("{")
            code.line("const choice\(node) = reader.read(\(width), \(Self.path(value)));")
            if UInt64(value.alternatives.count) &- 1 < Self.full(encoding.width) {
                code.line("if (choice\(node) > \(Self.n(value.alternatives.count - 1))) \(Self.throwing("invalidIndex", value))")
            }
            code.line("const selected\(node) = ([\(value.alternatives.map { Self.quote(Self.member($0.label)) }.joined(separator: ", "))] as const)[choice\(node)]!;")
            code.line("const same\(node) = selected\(node) === \(b);")
            code.line("\(a) = selected\(node);")
            code.line("switch (selected\(node)) {")
            for alternative in value.alternatives {
                code.open("case \(Self.quote(Self.member(alternative.label))):")
                if alternative.encoding.kind == .nothing {
                    code.line("if (same\(node)) \(Self.throwing("invalidDelta", alternative))")
                } else {
                    code.open("if (same\(node)) {")
                    try readDeltaPayload(&code, alternative, Self.target(alternative.base), Self.other("baseline", alternative.base))
                    code.close("} else {")
                    code.indent()
                    if alternative.encoding.kind == .schema {
                        code.line(
                            "if (\(Self.target(alternative.base)) === \(Self.other("baseline", alternative.base))) \(Self.target(alternative.base)) = new \(typeName(alternative))();"
                        )
                    }
                    read(&code, alternative, Self.target(alternative.base))
                    code.close()
                }

                code.line("break;")
                code.dedent()
            }

            code.line("}")
            code.close()
        default:
            break
        }
    }

    // A static comparison per Text, Bytes and List, which deltas use to decide whether the value changed.
    func sameHelper(_ code: inout Code, _ value: GesPlanValue) {
        if value.encoding.kind == .text || value.encoding.kind == .bytes || value.encoding.kind == .list {
            let type = typeName(value)
            code.blank()
            code.line("/** @internal */")
            Self.function(
                &code,
                "static __same\(Self.n(value.node))",
                "a: \(type), b: \(type), paths: readonly string[], at: number\(value.depth > 0 ? ", level: number" : "")",
                ": boolean"
            ) { (inner: inout Code) in
                same(&inner, value, "a", "b", "this", "other")
                inner.line("return true;")
            }
        }

        for alternative in value.alternatives { sameHelper(&code, alternative) }
    }
}
