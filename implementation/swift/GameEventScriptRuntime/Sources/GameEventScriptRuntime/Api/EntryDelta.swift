// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The form of one entry on the wire (specs/Schemas.md#entry-deltas).
@_spi(Network)
public enum GesEntryForm: UInt8, Sendable {
    /// The full encoding of the view state.
    case full = 0
    /// A ``GesSchemaDelta`` against the entry the receiver holds.
    case delta = 1
    /// The receiver's version is current; no payload.
    case unchanged = 2
    /// The entry left the listed set; no payload.
    case removed = 3
    /// The owner has no such object; no payload.
    case missing = 4
    /// The object exists but the receiver may not read it; no payload.
    case notVisible = 5
}

/// How one entry differs between a baseline and a current list.
@_spi(Network)
public enum GesEntryChangeKind: UInt8, Sendable {
    /// The identity is only in the current list.
    case added
    /// The identity is only in the baseline.
    case removed
    /// The identity is in both with another version.
    case changed
}

/// One object of a store on the wire: its identity, the entry hash of its encoded view state, its native version and the
/// encoded view state. `encoded` is nil where only identities and versions are compared, as in an index.
@_spi(Network)
public struct GesEntryItem {
    /// The identity: id and part, without version or projection.
    public let identity: GesHandle
    /// The entry hash of the encoded view state.
    public let version: GesHash32
    /// The native version, or Nothing.
    public let native: GesValue
    /// The encoded view state, or nil.
    public let encoded: [UInt8]?

    /// Creates an item.
    /// - Parameters:
    ///   - identity: The identity.
    ///   - version: The entry hash of the encoded view state.
    ///   - native: The native version, or Nothing.
    ///   - encoded: The encoded view state, or nil.
    public init(_ identity: GesHandle, _ version: GesHash32, _ native: GesValue, _ encoded: [UInt8]?) {
        self.identity = identity
        self.version = version
        self.native = native
        self.encoded = encoded
    }
}

/// One difference found by ``GesEntryDelta/diff(_:_:_:)``; `baseline` is set for removed and changed, `current` for added
/// and changed.
@_spi(Network)
public struct GesEntryChange {
    /// The kind of difference.
    public let kind: GesEntryChangeKind
    /// The baseline item, or nil for an added one.
    public let baseline: GesEntryItem?
    /// The current item, or nil for a removed one.
    public let current: GesEntryItem?
}

/// One entry read from the wire; `payload` is the full encoding or a delta, by `form`.
@_spi(Network)
public struct GesEntryRead {
    /// The identity.
    public let identity: GesHandle
    /// The form.
    public let form: GesEntryForm
    /// The entry hash; meaningful for a full entry or a delta only.
    public let version: GesHash32
    /// The native version, or Nothing.
    public let native: GesValue
    /// The full encoding or the delta; empty for a marker.
    public let payload: [UInt8]
}

/// A growable byte buffer for store frames.
@_spi(Network)
public final class GesWireBuffer {
    // The fields check no exclusivity at run time, which cost more than the writes themselves: every access is a single read or
    // write, or one copy that touches no other field.

    /// The written bytes; only the first ``length`` are valid.
    @exclusivity(unchecked) public private(set) var bytes: [UInt8]
    /// The number of written bytes.
    @exclusivity(unchecked) public private(set) var length = 0

    /// Creates a buffer.
    /// - Parameter capacity: The initial capacity, at least 16.
    public init(capacity: Int = 256) {
        bytes = [UInt8](repeating: 0, count: max(capacity, 16))
    }

    /// The written bytes as an array.
    public var array: [UInt8] { Array(bytes[0..<length]) }

    /// Empties the buffer.
    public func clear() { length = 0 }

    /// Cuts the buffer back to an earlier length.
    /// - Parameter length: The earlier length.
    public func truncate(_ length: Int) { self.length = length }

    /// Appends one byte.
    /// - Parameter value: The byte.
    public func writeByte(_ value: UInt8) {
        ensure(1)
        bytes[length] = value
        length += 1
    }

    /// Appends an unsigned LEB128 varint.
    /// - Parameter value: The value.
    public func writeVarint(_ value: UInt64) {
        ensure(10)
        var rest = value
        var position = length
        while rest >= 0x80 {
            bytes[position] = UInt8(truncatingIfNeeded: rest | 0x80)
            position += 1
            rest >>= 7
        }
        bytes[position] = UInt8(truncatingIfNeeded: rest)
        length = position + 1
    }

    /// Appends a zigzag varint.
    /// - Parameter value: The value.
    public func writeZigzag(_ value: Int64) { writeVarint(UInt64(bitPattern: (value << 1) ^ (value >> 63))) }

    /// Appends bytes.
    /// - Parameter source: The bytes.
    public func writeBytes(_ source: some Collection<UInt8>) {
        ensure(source.count)
        for byte in source {
            bytes[length] = byte
            length += 1
        }
    }

    /// Appends the bytes of an array with one copy.
    /// - Parameter source: The bytes.
    public func writeBytes(_ source: [UInt8]) {
        source.withUnsafeBytes { write($0) }
    }

    /// Appends the bytes of an array slice with one copy.
    /// - Parameter source: The bytes.
    public func writeBytes(_ source: ArraySlice<UInt8>) {
        source.withUnsafeBytes { write($0) }
    }

    // The generic form walks its collection byte by byte, unspecialized across modules, which allocated per byte
    // in the store push benchmark; arrays and slices, the bytes of every frame, copy at once.
    private func write(_ source: UnsafeRawBufferPointer) {
        let count = source.count
        if count == 0 { return }
        ensure(count)
        let start = length
        bytes.withUnsafeMutableBytes { $0.baseAddress!.advanced(by: start).copyMemory(from: source.baseAddress!, byteCount: count) }
        length += count
    }

    /// Appends a Text as its UTF-8 byte count and bytes.
    /// - Parameter text: The Text.
    public func writeText(_ text: String) {
        var text = text
        text.withUTF8 {
            writeVarint(UInt64($0.count))
            write(UnsafeRawBufferPointer($0))
        }
    }

    private func ensure(_ count: Int) {
        if bytes.count - length >= count { return }
        bytes.append(contentsOf: repeatElement(0, count: max(bytes.count * 2, length + count) - bytes.count))
    }
}

/// Reads store frames; every error is a ``GesWireError``.
@_spi(Network)
public struct GesWireCursor {
    private let data: [UInt8]

    /// The read position.
    public private(set) var position = 0

    /// Creates a cursor over data.
    /// - Parameter data: The data.
    public init(_ data: [UInt8]) { self.data = data }

    /// Whether every byte is read.
    public var atEnd: Bool { position == data.count }

    /// Reads one byte.
    /// - Throws: `wire.truncated` at the end.
    public mutating func readByte() throws(GesWireError) -> UInt8 {
        if position >= data.count { throw GesWireError(code: GesWireError.truncated) }
        position += 1
        return data[position - 1]
    }

    /// Reads an unsigned LEB128 varint in its shortest form.
    /// - Throws: `wire.truncated` or `wire.invalidNumber`.
    public mutating func readVarint() throws(GesWireError) -> UInt64 {
        var value: UInt64 = 0
        var shift: UInt64 = 0
        while shift < 64 {
            let next = try readByte()
            if shift == 63 && next > 1 { break }
            value |= UInt64(next & 0x7f) << shift
            // Only the shortest form is valid: a last byte of zero only as the single byte of 0.
            if next < 0x80 {
                if next == 0 && shift > 0 { throw GesWireError(code: GesWireError.invalidNumber) }
                return value
            }
            shift += 7
        }
        throw GesWireError(code: GesWireError.invalidNumber)
    }

    /// Reads a zigzag varint.
    /// - Throws: `wire.truncated` or `wire.invalidNumber`.
    public mutating func readZigzag() throws(GesWireError) -> Int64 {
        let value = try readVarint()
        return Int64(bitPattern: value >> 1) ^ -Int64(bitPattern: value & 1)
    }

    /// Reads a count of at most a maximum.
    /// - Parameter maximum: The largest valid count.
    /// - Throws: `wire.invalidCount` above it.
    public mutating func readCount(_ maximum: Int64) throws(GesWireError) -> Int {
        let value = try readVarint()
        if value > UInt64(max(0, min(maximum, Int64(Int32.max)))) { throw GesWireError(code: GesWireError.invalidCount) }
        return Int(value)
    }

    /// Reads bytes.
    /// - Parameter count: The number of bytes.
    /// - Throws: `wire.truncated` when fewer remain.
    public mutating func readBytes(_ count: Int) throws(GesWireError) -> [UInt8] {
        if count < 0 || data.count - position < count { throw GesWireError(code: GesWireError.truncated) }
        let bytes = Array(data[position..<position + count])
        position += count
        return bytes
    }

    /// Reads a Text of at most a number of UTF-8 bytes.
    /// - Parameter maxBytes: The largest valid byte count.
    /// - Throws: `wire.invalidCount`, `wire.truncated` or `wire.invalidText`.
    public mutating func readText(_ maxBytes: Int64) throws(GesWireError) -> String {
        let bytes = try readBytes(try readCount(maxBytes))
        guard let text = GesUtf8.decode(bytes) else { throw GesWireError(code: GesWireError.invalidText) }
        return text
    }
}

/// The per-entry codec and delta of stores on the wire (specs/Schemas.md#entry-deltas): identities, versions and view states
/// of objects, compared by identity.
@_spi(Network)
public enum GesEntryDelta {
    private static let textKey: UInt8 = 0
    private static let integerKey: UInt8 = 1
    private static let noPart: UInt8 = 2
    private static let noNative: UInt8 = 0
    private static let integerNative: UInt8 = 1
    private static let bytesNative: UInt8 = 2

    /// Writes the identity of a handle: its id and its part, never its version or projection.
    /// - Parameters:
    ///   - buffer: The buffer.
    ///   - handle: The handle.
    public static func writeIdentity(_ buffer: GesWireBuffer, _ handle: GesHandle) {
        writeKey(buffer, handle.id)
        if handle.hasPart { writeKey(buffer, handle.part) } else { buffer.writeByte(noPart) }
    }

    /// Reads an identity of a type and checks it against the forms of its id and part, which a type with a part requires.
    /// - Parameters:
    ///   - cursor: The cursor.
    ///   - type: The handle type.
    /// - Throws: A ``GesWireError`` for malformed data.
    public static func readIdentity(_ cursor: inout GesWireCursor, _ type: GesHandleType) throws(GesWireError) -> GesHandle {
        let id = try readKey(&cursor, try cursor.readByte(), idForm(type))
        let tag = try cursor.readByte()
        var part = GesValue.nothing
        if tag != noPart {
            guard let form = type.part else { throw GesWireError(code: GesWireError.typeMismatch, path: "part") }
            part = try readKey(&cursor, tag, form)
        } else if type.part != nil {
            throw GesWireError(code: GesWireError.typeMismatch, path: "part")
        }
        return GesHandle.fromWire(typeName: type.name, id: id, version: .nothing, part: part, isKeyed: type.isKeyed)
    }

    /// Reads the identity of a root of a type with a part, as ``writeIdentity(_:_:)`` writes a partless handle: the root's id
    /// and no part.
    /// - Parameters:
    ///   - cursor: The cursor.
    ///   - type: The handle type with a part.
    /// - Throws: A ``GesWireError`` for malformed data or a type without a part.
    public static func readRoot(_ cursor: inout GesWireCursor, _ type: GesHandleType) throws(GesWireError) -> GesHandle {
        guard type.part != nil else { throw GesWireError(code: GesWireError.typeMismatch, path: "part") }
        let id = try readKey(&cursor, try cursor.readByte(), idForm(type))
        guard try cursor.readByte() == noPart else { throw GesWireError(code: GesWireError.typeMismatch, path: "part") }
        return GesHandle.fromWire(typeName: type.name, id: id, version: .nothing, part: .nothing, isKeyed: type.isKeyed)
    }

    /// The form of a type's id: its own, or its root's for a type with a part.
    /// - Parameter type: The handle type.
    public static func idForm(_ type: GesHandleType) -> GesHandleKey {
        var current = type
        while true {
            if let form = current.id { return form }
            current = current.root!
        }
    }

    /// The entry hash of an encoded view state (specs/Schemas.md#entry-deltas): SHA-256 over its full record, the bytes the
    /// receiver rebuilds.
    /// - Parameters:
    ///   - sha: The hash to compute it with, which is reset.
    ///   - encoded: The full record of the view state.
    public static func entryHash(_ sha: GesSha256, _ encoded: [UInt8]) -> GesHash32 {
        encoded.withUnsafeBytes { sha.digest($0) }
    }

    /// The native version an entry carries: a revision or SHA type's own, and for a hash(#ges) type the content hash of the
    /// state the receiver decodes from the encoding, which rounds to the view's steps; none for an unversioned type.
    /// - Parameters:
    ///   - type: The handle type.
    ///   - bound: The bound view.
    ///   - view: The view schema.
    ///   - viewVersion: The version the resolver answered for the view.
    ///   - encoded: The full record of the view state.
    /// - Throws: A schema error for an encoding the view does not decode.
    public static func nativeVersion(_ type: GesHandleType, _ bound: GesBoundSchema, _ view: GesSchema, _ viewVersion: GesValue, _ encoded: [UInt8]) throws -> GesValue {
        if type.version == .none { return .nothing }
        if type.version != .gesHash { return viewVersion }
        return .bytes(try GesSchemaValues.projectedHash(type, view.declaration, decode(bound, encoded)).bytes)
    }

    /// Writes an identity and a version, as an index lists them.
    /// - Parameters:
    ///   - buffer: The buffer.
    ///   - identity: The identity.
    ///   - version: The entry hash.
    public static func writeIndexItem(_ buffer: GesWireBuffer, _ identity: GesHandle, _ version: GesHash32) {
        writeIdentity(buffer, identity)
        buffer.writeBytes(version.bytes)
    }

    /// Reads an identity and a version, as an index lists them.
    /// - Parameters:
    ///   - cursor: The cursor.
    ///   - type: The handle type.
    /// - Throws: A ``GesWireError`` for malformed data.
    public static func readIndexItem(_ cursor: inout GesWireCursor, _ type: GesHandleType) throws(GesWireError) -> GesEntryItem {
        let identity = try readIdentity(&cursor, type)
        return GesEntryItem(identity, try readHash(&cursor), .nothing, nil)
    }

    /// Writes an entry with its state: in full, or as a delta against the baseline the receiver holds when that is shorter.
    /// - Parameters:
    ///   - buffer: The buffer.
    ///   - view: The bound view.
    ///   - item: The entry, with its encoding.
    ///   - baseline: The encoding the receiver holds, or nil.
    ///   - scratch: A buffer of at least `view.maxByteCount` bytes.
    /// - Returns: The form written.
    /// - Throws: A ``GesWireError`` from the delta encoder.
    @discardableResult
    public static func writeEntry(_ buffer: GesWireBuffer, _ view: GesBoundSchema, _ item: GesEntryItem, _ baseline: [UInt8]?, _ scratch: inout [UInt8]) throws(GesWireError) -> GesEntryForm {
        writeIdentity(buffer, item.identity)
        let encoded = item.encoded!
        var form = GesEntryForm.full
        var deltaLength = -1
        if let baseline {
            // The buffer accessors rethrow untyped errors, so the typed result crosses them as a value.
            var result: Result<Int, GesWireError> = .success(0)
            encoded.withUnsafeBytes { record in
                baseline.withUnsafeBytes { base in
                    scratch.withUnsafeMutableBytes { into in
                        result = Result { () throws(GesWireError) -> Int in try GesSchemaDelta.encode(view, record: record, baseline: base, into: into) }
                    }
                }
            }
            let length = try result.get()
            if length < encoded.count {
                form = .delta
                deltaLength = length
            }
        }
        buffer.writeByte(form.rawValue)
        buffer.writeBytes(item.version.bytes)
        writeNative(buffer, item.native)
        if form == .delta {
            buffer.writeVarint(UInt64(deltaLength))
            buffer.writeBytes(scratch[0..<deltaLength])
        } else {
            buffer.writeVarint(UInt64(encoded.count))
            buffer.writeBytes(encoded)
        }
        return form
    }

    /// Writes an entry without a state: unchanged, removed, missing or not visible.
    /// - Parameters:
    ///   - buffer: The buffer.
    ///   - identity: The identity.
    ///   - form: The form.
    public static func writeMarker(_ buffer: GesWireBuffer, _ identity: GesHandle, _ form: GesEntryForm) {
        writeIdentity(buffer, identity)
        buffer.writeByte(form.rawValue)
    }

    /// Reads an entry.
    /// - Parameters:
    ///   - cursor: The cursor.
    ///   - type: The handle type.
    ///   - maxPayload: The largest payload.
    ///   - hidesVersion: Whether the store hides its versions, so that its entries carry none (specs/Network.md#stores).
    /// - Throws: A ``GesWireError`` for malformed data.
    public static func readEntry(_ cursor: inout GesWireCursor, _ type: GesHandleType, _ maxPayload: Int64, hidesVersion: Bool = false) throws(GesWireError) -> GesEntryRead {
        let identity = try readIdentity(&cursor, type)
        guard let form = GesEntryForm(rawValue: try cursor.readByte()) else { throw GesWireError(code: GesWireError.invalidTag) }
        if form != .full && form != .delta { return GesEntryRead(identity: identity, form: form, version: zeroHash, native: .nothing, payload: []) }
        let version = try readHash(&cursor)
        let native = try readNative(&cursor, type, hidden: hidesVersion)
        let payload = try cursor.readBytes(try cursor.readCount(maxPayload))
        return GesEntryRead(identity: identity, form: form, version: version, native: native, payload: payload)
    }

    /// The full encoding of a read entry: its payload, or its delta applied to the baseline the receiver holds.
    /// - Parameters:
    ///   - view: The bound view.
    ///   - entry: The read entry.
    ///   - baseline: The encoding the receiver holds, or nil.
    ///   - scratch: A buffer of at least `view.maxByteCount` bytes.
    /// - Throws: `wire.invalidDelta` for a delta without baseline or with trailing bytes, and the errors of the delta decoder.
    public static func encoding(_ view: GesBoundSchema, _ entry: GesEntryRead, _ baseline: [UInt8]?, _ scratch: inout [UInt8]) throws(GesWireError) -> [UInt8] {
        if entry.form == .full { return entry.payload }
        guard let baseline else { throw GesWireError(code: GesWireError.invalidDelta) }
        let limit = scratch.count
        // The buffer accessors rethrow untyped errors, so the typed result crosses them as a value.
        var result: Result<GesSchemaDeltaDecoded, GesWireError>?
        entry.payload.withUnsafeBytes { delta in
            baseline.withUnsafeBytes { base in
                scratch.withUnsafeMutableBytes { into in
                    result = Result { () throws(GesWireError) -> GesSchemaDeltaDecoded in
                        try GesSchemaDelta.decode(view, delta: delta, baseline: base, into: into, byteLimit: limit)
                    }
                }
            }
        }
        let decoded = try result!.get()
        if decoded.deltaByteCount != entry.payload.count { throw GesWireError(code: GesWireError.invalidDelta) }
        return Array(scratch[0..<decoded.byteCount])
    }

    /// Decodes a full encoding of the view state, which it must fill exactly, as its stored fields: the cache answers it to a
    /// host, which adds the computed fields itself.
    /// - Parameters:
    ///   - view: The bound view.
    ///   - encoded: The encoding.
    /// - Returns: The state without computed fields.
    /// - Throws: `wire.invalidPadding` for trailing bytes, and the errors of the decoder.
    public static func decode(_ view: GesBoundSchema, _ encoded: [UInt8]) throws -> GesValue {
        let decoded = try GesSchemaValues.decode(view, encoded)
        if decoded.byteCount != encoded.count { throw GesWireError(code: GesWireError.invalidPadding) }
        return GesSchemaValues.storedFields(view, decoded.value)
    }

    /// Compares two lists sorted by identity: every identity only in the baseline is removed, only in the current list added,
    /// and in both with another version changed.
    /// - Parameters:
    ///   - baseline: The baseline list.
    ///   - current: The current list.
    ///   - changes: Receives the differences.
    public static func diff(_ baseline: [GesEntryItem], _ current: [GesEntryItem], _ changes: inout [GesEntryChange]) {
        var left = 0
        var right = 0
        while left < baseline.count || right < current.count {
            let order = left == baseline.count ? 1 : right == current.count ? -1 : GesHandle.compare(baseline[left].identity, current[right].identity)
            if order < 0 {
                changes.append(GesEntryChange(kind: .removed, baseline: baseline[left], current: nil))
                left += 1
            } else if order > 0 {
                changes.append(GesEntryChange(kind: .added, baseline: nil, current: current[right]))
                right += 1
            } else {
                if baseline[left].version != current[right].version {
                    changes.append(GesEntryChange(kind: .changed, baseline: baseline[left], current: current[right]))
                }
                left += 1
                right += 1
            }
        }
    }

    /// Orders two handles by identity, as ``diff(_:_:_:)`` expects.
    /// - Parameters:
    ///   - left: The first handle.
    ///   - right: The second handle.
    /// - Returns: A negative number, zero or a positive number.
    public static func compare(_ left: GesHandle, _ right: GesHandle) -> Int { GesHandle.compare(left, right) }

    private static let zeroHash = GesHash32(bytes: [UInt8](repeating: 0, count: GesHash32.length))!

    private static func writeKey(_ buffer: GesWireBuffer, _ key: GesValue) {
        if key.valueKind == .integer {
            buffer.writeByte(integerKey)
            buffer.writeZigzag(key.asInteger)
            return
        }
        buffer.writeByte(textKey)
        buffer.writeText(key.asText)
    }

    private static func readKey(_ cursor: inout GesWireCursor, _ tag: UInt8, _ form: GesHandleKey) throws(GesWireError) -> GesValue {
        if tag == textKey && form.isText {
            let text = try cursor.readText(form.maxLength)
            if let values = form.form, !values.accepts(text) { throw GesWireError(code: GesWireError.invalidText) }
            return .text(text)
        }
        if tag == integerKey && !form.isText {
            let value = try cursor.readZigzag()
            if value < form.minimum || value > form.maximum { throw GesWireError(code: GesWireError.outOfRange) }
            return .integer(value)
        }
        if tag == textKey || tag == integerKey { throw GesWireError(code: GesWireError.typeMismatch) }
        throw GesWireError(code: GesWireError.invalidTag)
    }

    private static func readHash(_ cursor: inout GesWireCursor) throws(GesWireError) -> GesHash32 {
        GesHash32(bytes: try cursor.readBytes(GesHash32.length))!
    }

    private static func writeNative(_ buffer: GesWireBuffer, _ native: GesValue) {
        if native.isNothing {
            buffer.writeByte(noNative)
        } else if native.valueKind == .integer {
            buffer.writeByte(integerNative)
            buffer.writeZigzag(native.asInteger)
        } else {
            let bytes = native.asBytes
            buffer.writeByte(bytesNative)
            buffer.writeVarint(UInt64(bytes.count))
            buffer.writeBytes(bytes)
        }
    }

    // A native version, which every versioned type requires and an unversioned one or a store that hides it leaves out.
    private static func readNative(_ cursor: inout GesWireCursor, _ type: GesHandleType, hidden: Bool) throws(GesWireError) -> GesValue {
        let native: GesValue
        switch try cursor.readByte() {
        case noNative: native = .nothing
        case integerNative: native = .integer(try cursor.readZigzag())
        case bytesNative: native = .bytes(try cursor.readBytes(try cursor.readCount(Int64(GesHash32.length))))
        default: throw GesWireError(code: GesWireError.invalidTag)
        }
        let required = !hidden && type.version != .none
        if required ? !GesHandleStates.isVersionOf(type.version, native) : !native.isNothing {
            throw GesWireError(code: GesWireError.missingVersion)
        }
        return native
    }
}
