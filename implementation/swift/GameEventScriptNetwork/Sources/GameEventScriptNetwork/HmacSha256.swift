// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

// HMAC-SHA256 (RFC 2104) with a fixed key over the Runtime's SHA-256, without Foundation or CryptoKit: the chaining states
// after the inner and the outer key block are computed once. It owns its working memory from creation on, so hashing
// allocates nothing. Not thread-safe.
final class GesNetworkHmacSha256 {
    private let sha = GesSha256()
    private let inner = UnsafeMutablePointer<UInt32>.allocate(capacity: 8)
    private let outer = UnsafeMutablePointer<UInt32>.allocate(capacity: 8)
    private let digest = UnsafeMutableRawBufferPointer.allocate(byteCount: GesSha256.digestBytes, alignment: 1)

    // Copies nothing of the key: it is reduced to the two chaining states.
    init(key: UnsafeRawBufferPointer) {
        let pad = UnsafeMutableRawBufferPointer.allocate(byteCount: GesSha256.blockBytes, alignment: 1)
        defer { pad.deallocate() }
        pad.initializeMemory(as: UInt8.self, repeating: 0)
        if key.count > GesSha256.blockBytes {
            sha.update(key)
            sha.finish(into: UnsafeMutableRawBufferPointer(rebasing: pad[0..<GesSha256.digestBytes]))
            sha.reset()
        } else if !key.isEmpty {
            pad.baseAddress!.copyMemory(from: key.baseAddress!, byteCount: key.count)
        }

        for index in 0..<pad.count { pad[index] ^= 0x36 }
        sha.update(UnsafeRawBufferPointer(pad))
        sha.save(into: inner)
        sha.reset()
        for index in 0..<pad.count { pad[index] ^= 0x36 ^ 0x5c }
        sha.update(UnsafeRawBufferPointer(pad))
        sha.save(into: outer)
        sha.reset()
    }

    deinit {
        inner.deallocate()
        outer.deallocate()
        digest.deallocate()
    }

    // Writes the 32-byte HMAC of the message.
    func compute(_ message: UnsafeRawBufferPointer, into result: UnsafeMutableRawBufferPointer) {
        sha.reset(from: inner, bytes: UInt64(GesSha256.blockBytes))
        sha.update(message)
        sha.finish(into: digest)
        sha.reset(from: outer, bytes: UInt64(GesSha256.blockBytes))
        sha.update(UnsafeRawBufferPointer(digest))
        sha.finish(into: result)
    }
}
