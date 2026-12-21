// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

#if canImport(NIOSSL)

    import GameEventScriptNetwork
    import GameEventScriptRuntime
    import NIOCore

    // The proxies a WebSocket listener trusts to name their clients (specs/Network.md#trusted-proxies).
    struct GesNetworkSocketProxies: Sendable {
        private let networks: [(address: GesNetworkAddress, length: Int)]

        // Reads the list: addresses such as `10.0.0.5` and networks such as `10.0.0.0/8`, without ports.
        init(_ trusted: [String]?) throws {
            networks = try (trusted ?? []).map { text in
                guard let network = Self.network(text) else { throw GesApiError.invalidArgument("The trusted proxy '\(text)' is no IP address or network.") }
                return network
            }
        }

        // A network with bits beyond its length is refused: it is more likely a mistyped length than a wish to trust so many
        // addresses. So is a length behind an IPv4 address in IPv6 form, which could count either address's bits.
        private static func network(_ text: String) -> (address: GesNetworkAddress, length: Int)? {
            let parts = text.utf8.split(separator: UInt8(ascii: "/"), maxSplits: 1, omittingEmptySubsequences: false).map { String(decoding: $0, as: UTF8.self) }
            // A bracket or a single colon belongs to a port.
            let colons = parts[0].utf8.filter { $0 == UInt8(ascii: ":") }.count
            if parts[0].hasPrefix("[") || colons == 1 { return nil }
            guard let address = GesNetworkAddress(parts[0]) else { return nil }
            let bits = address.isIPv4 ? 32 : 128
            if parts.count == 1 { return (address, bits) }
            guard !address.isIPv4 || colons == 0, let length = Int(parts[1]), length <= bits, String(length) == parts[1] else { return nil }
            return (try? address.prefix(length)) == address ? (address, length) : nil
        }

        func trusts(_ address: GesNetworkAddress) -> Bool {
            networks.contains { (try? address.isIn($0.address, length: $0.length)) == true }
        }

        // The address of the client whose request arrived from a peer. While the address is a trusted proxy's, the next entry
        // of X-Forwarded-For from the right, which that proxy wrote, names the one before it; reading stops at the first
        // address that is not trusted, so no entry a client wrote itself is reached, and at an entry that is no address.
        func client(_ peer: GesNetworkAddress, _ request: String) -> GesNetworkAddress {
            var client = peer
            if !trusts(client) { return client }
            // Several header lines are one list in their order. A name with white space around it is no header name. Bytes, not
            // characters, so that a combining mark hides no separator.
            for line in request.split(separator: "\r\n", omittingEmptySubsequences: false).dropFirst().reversed() {
                let bytes = line.utf8
                guard let colon = bytes.firstIndex(of: UInt8(ascii: ":")), GesNetworkSocketUpgrade.equalIgnoringCase(line[..<colon], "X-Forwarded-For") else { continue }
                for entry in bytes[bytes.index(after: colon)...].split(separator: UInt8(ascii: ","), omittingEmptySubsequences: false).reversed() {
                    let text = GesNetworkSocketUpgrade.trim(String(decoding: entry, as: UTF8.self)[...])
                    guard let address = GesNetworkAddress(String(text)) else { return client }
                    client = address
                    if !trusts(client) { return client }
                }
            }
            return client
        }
    }

    extension SocketAddress {
        // The address with its port; nil without an IP address.
        var networkAddress: GesNetworkAddress? {
            switch self {
            case .v4(let ip): return try? GesNetworkAddress(bytes: withUnsafeBytes(of: ip.address.sin_addr) { Array($0) }, port: port ?? 0)
            case .v6(let ip): return try? GesNetworkAddress(bytes: withUnsafeBytes(of: ip.address.sin6_addr) { Array($0) }, port: port ?? 0)
            default: return nil
            }
        }
    }

#endif
