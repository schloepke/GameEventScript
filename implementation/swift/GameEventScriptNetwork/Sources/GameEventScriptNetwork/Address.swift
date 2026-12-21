// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

/// An IPv4 or IPv6 address with a port, as a transport names the other side (specs/Network.md#client-addresses). An IPv4
/// address mapped into IPv6 (`::ffff:203.0.113.7`) is the IPv4 address, so one client has one address however a server
/// listens. Addresses compare and hash by value, the port included.
public struct GesNetworkAddress: Hashable, Sendable, LosslessStringConvertible {
    // The address as a number: IPv4 in the low 32 bits of `low`, IPv6 in both words, most significant first.
    private let high: UInt64
    private let low: UInt64
    private let portNumber: UInt16
    private let isIPv6: Bool

    private init(high: UInt64, low: UInt64, isIPv6: Bool, port: UInt16) {
        // An IPv4 address mapped into IPv6 is the IPv4 address.
        let mapped = isIPv6 && high == 0 && low >> 32 == 0xFFFF
        self.high = high
        self.low = mapped ? low & 0xFFFF_FFFF : low
        self.isIPv6 = isIPv6 && !mapped
        portNumber = port
    }

    /// Creates an address from its bytes.
    /// - Parameters:
    ///   - bytes: The 4 bytes of an IPv4 or the 16 bytes of an IPv6 address, most significant first.
    ///   - port: The port, 0 to 65535; 0 means that it is unknown.
    /// - Throws: `GesApiError.invalidArgument` when there are neither 4 nor 16 bytes or the port is out of range.
    public init(bytes: [UInt8], port: Int = 0) throws {
        if bytes.count != 4 && bytes.count != 16 { throw GesApiError.invalidArgument("An address has 4 or 16 bytes.") }
        guard let port = UInt16(exactly: port) else { throw GesApiError.invalidArgument("A port is a number from 0 to 65535.") }
        var high: UInt64 = 0
        var low: UInt64 = 0
        for byte in bytes {
            high = high << 8 | low >> 56
            low = low << 8 | UInt64(byte)
        }
        self.init(high: high, low: low, isIPv6: bytes.count == 16, port: port)
    }

    /// Whether the address is an IPv4 address, also one that was mapped into IPv6; otherwise it is an IPv6 address.
    public var isIPv4: Bool { !isIPv6 }

    /// The bytes of the address, most significant first: 4 for IPv4 and 16 for IPv6.
    public var bytes: [UInt8] {
        let words = isIPv6 ? [high, low] : [low << 32]
        return words.flatMap { word in (0..<(isIPv6 ? 8 : 4)).map { UInt8(truncatingIfNeeded: word >> UInt64(56 - $0 * 8)) } }
    }

    /// The port, or 0 when it is unknown.
    public var port: Int { Int(portNumber) }

    /// The address without its port, the key of a limit or a ban per address.
    public var withoutPort: GesNetworkAddress { GesNetworkAddress(high: high, low: low, isIPv6: isIPv6, port: 0) }

    /// The network of the address: its first bits, the others 0, without a port. It is the key of a limit or a ban per
    /// network, such as the 64 bits an IPv6 client usually has for itself.
    /// - Parameter length: The number of bits, 0 to 32 for IPv4 and 0 to 128 for IPv6.
    /// - Returns: The network.
    /// - Throws: `GesApiError.invalidArgument` when the length is outside the range of the address.
    public func prefix(_ length: Int) throws -> GesNetworkAddress {
        if length < 0 || length > (isIPv6 ? 128 : 32) { throw GesApiError.invalidArgument("A network has 0 to 32 bits for IPv4 and 0 to 128 for IPv6.") }
        // A shift by the whole width gives 0, so no length needs a case of its own.
        if !isIPv6 { return GesNetworkAddress(high: 0, low: low & 0xFFFF_FFFF & UInt64.max << (32 - length), isIPv6: false, port: 0) }
        let highMask = UInt64.max << max(64 - length, 0)
        let lowMask = UInt64.max << min(128 - length, 64)
        return GesNetworkAddress(high: high & highMask, low: low & lowMask, isIPv6: true, port: 0)
    }

    /// Tells whether the address is in a network, such as `10.0.0.0` with 8 bits. Ports do not count.
    /// - Parameters:
    ///   - network: An address of the network.
    ///   - length: The number of bits the addresses of the network share, 0 to 32 for IPv4 and 0 to 128 for IPv6.
    /// - Returns: Whether the first bits are the same; false when one address is IPv4 and the other IPv6.
    /// - Throws: `GesApiError.invalidArgument` when the length is outside the range of `network`.
    public func isIn(_ network: GesNetworkAddress, length: Int) throws -> Bool {
        let expected = try network.prefix(length)
        return try isIPv6 == network.isIPv6 && prefix(length) == expected
    }

    /// Reads an address from text: an IPv4 address such as `203.0.113.7` or an IPv6 address of RFC 4291 such as
    /// `2001:db8::1`, optionally in brackets, and a port after a colon, for IPv6 only with brackets: `203.0.113.7:4711`,
    /// `[2001:db8::1]:4711`. White space, zone ids, host names and leading zeros in an IPv4 address or a port are invalid.
    /// - Parameter description: The text.
    /// - Returns: The address, whose port is 0 when the text names none; nil when the text is no address.
    public init?(_ description: String) { self.init(utf8: Array(description.utf8)[...]) }

    /// Reads an address from the UTF-8 bytes of its text.
    private init?(utf8 text: ArraySlice<UInt8>) {
        let colon = UInt8(ascii: ":")
        if text.first == UInt8(ascii: "[") {
            guard let close = text.firstIndex(of: UInt8(ascii: "]")), let (high, low) = Self.readIPv6(text[(text.startIndex + 1)..<close]) else { return nil }
            let after = text[(close + 1)...]
            var port: UInt16 = 0
            if let first = after.first {
                guard first == colon, let number = Self.number(after.dropFirst(), 65535) else { return nil }
                port = number
            }
            self.init(high: high, low: low, isIPv6: true, port: port)
            return
        }

        guard let first = text.firstIndex(of: colon) else {
            guard let address = Self.readIPv4(text) else { return nil }
            self.init(high: 0, low: UInt64(address), isIPv6: false, port: 0)
            return
        }
        if text[(first + 1)...].contains(colon) {
            guard let (high, low) = Self.readIPv6(text) else { return nil }
            self.init(high: high, low: low, isIPv6: true, port: 0)
        } else {
            guard let address = Self.readIPv4(text[..<first]), let port = Self.number(text[(first + 1)...], 65535) else { return nil }
            self.init(high: 0, low: UInt64(address), isIPv6: false, port: port)
        }
    }

    private static func readIPv4(_ text: ArraySlice<UInt8>) -> UInt32? {
        let parts = text.split(separator: UInt8(ascii: "."), omittingEmptySubsequences: false)
        if parts.count != 4 { return nil }
        var address: UInt32 = 0
        for part in parts {
            guard let value = number(part, 255) else { return nil }
            address = address << 8 | UInt32(value)
        }
        return address
    }

    // Eight groups of one to four hexadecimal digits, of which one `::` may replace one or more zero groups and an IPv4
    // address the last two.
    private static func readIPv6(_ source: ArraySlice<UInt8>) -> (high: UInt64, low: UInt64)? {
        let colon = UInt8(ascii: ":")
        var text = source
        var groups: [UInt16] = []
        // The number of groups before the `::`, or nil without one.
        var gap: Int?
        if text.starts(with: [colon, colon]) {
            gap = 0
            text = text.dropFirst(2)
        }

        while !text.isEmpty {
            let end = text.firstIndex(of: colon)
            let group = text[..<(end ?? text.endIndex)]
            if end == nil && group.contains(UInt8(ascii: ".")) {
                guard groups.count <= 6, let address = readIPv4(group) else { return nil }
                groups.append(UInt16(truncatingIfNeeded: address >> 16))
                groups.append(UInt16(truncatingIfNeeded: address))
                break
            }

            if groups.count == 8 || group.isEmpty || group.count > 4 { return nil }
            var value: UInt16 = 0
            for digit in group {
                guard let number = hexadecimal(digit) else { return nil }
                value = value << 4 | number
            }
            groups.append(value)
            guard let end else { break }
            text = text[(end + 1)...]
            if text.isEmpty { return nil }
            if text.first != colon { continue }
            if gap != nil { return nil }
            gap = groups.count
            text = text.dropFirst()
        }

        if let gap {
            if groups.count > 7 { return nil }
            groups.insert(contentsOf: [UInt16](repeating: 0, count: 8 - groups.count), at: gap)
        } else if groups.count != 8 {
            return nil
        }

        func word(_ part: ArraySlice<UInt16>) -> UInt64 { part.reduce(0) { $0 << 16 | UInt64($1) } }

        return (word(groups[..<4]), word(groups[4...]))
    }

    private static func hexadecimal(_ digit: UInt8) -> UInt16? {
        switch digit {
        case UInt8(ascii: "0")...UInt8(ascii: "9"): return UInt16(digit - UInt8(ascii: "0"))
        case UInt8(ascii: "a")...UInt8(ascii: "f"): return UInt16(digit - UInt8(ascii: "a") + 10)
        case UInt8(ascii: "A")...UInt8(ascii: "F"): return UInt16(digit - UInt8(ascii: "A") + 10)
        default: return nil
        }
    }

    // A decimal number without a sign or leading zeros.
    private static func number(_ text: ArraySlice<UInt8>, _ maximum: Int) -> UInt16? {
        if text.isEmpty || text.count > 5 || text.count > 1 && text.first == UInt8(ascii: "0") { return nil }
        var value = 0
        for digit in text {
            if digit < UInt8(ascii: "0") || digit > UInt8(ascii: "9") { return nil }
            value = value * 10 + Int(digit - UInt8(ascii: "0"))
        }
        return value > maximum ? nil : UInt16(value)
    }

    /// The address as text that `init(_:)` reads, IPv6 in the form of RFC 5952, with the port when it is known:
    /// `203.0.113.7:4711`, `[2001:db8::1]:4711`, `2001:db8::1`.
    public var description: String {
        let suffix = portNumber == 0 ? "" : ":\(portNumber)"
        if !isIPv6 { return "\(low >> 24 & 0xFF).\(low >> 16 & 0xFF).\(low >> 8 & 0xFF).\(low & 0xFF)\(suffix)" }
        let groups = (0..<8).map { UInt16(truncatingIfNeeded: ($0 < 4 ? high : low) >> UInt64(48 - $0 % 4 * 16)) }
        // `::` replaces the first of the longest runs of at least two zero groups.
        var start = 8
        var length = 1
        for index in 0..<8 {
            let run = groups[index...].prefix { $0 == 0 }.count
            if run > length { (start, length) = (index, run) }
        }

        func text(_ part: ArraySlice<UInt16>) -> String { part.map { String($0, radix: 16) }.joined(separator: ":") }

        let address = start == 8 ? text(groups[...]) : text(groups[..<start]) + "::" + text(groups[(start + length)...])
        return suffix.isEmpty ? address : "[\(address)]\(suffix)"
    }
}
