// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// How close two names are, for the suggestions of store documents and of imports.
@_spi(Syntax) public enum GesNameDistance {
    /// Names this far apart, or farther, are no suggestion.
    @_spi(Syntax) public static let limit = 4

    /// The Levenshtein distance of two names in UTF-16 code units, as the C# port counts chars, so both ports suggest the same
    /// name, or the limit, at most 4, when it is no smaller. The bytes of ASCII names are those units, so these do not allocate.
    @_spi(Syntax) public static func distance(_ left: String, _ right: String, _ limit: Int = limit) -> Int {
        let ascii = left.utf8.withContiguousStorageIfAvailable { left in
            right.utf8.withContiguousStorageIfAvailable { right in
                left.allSatisfy { $0 < 128 } && right.allSatisfy { $0 < 128 } ? distance(left, right, limit) : nil
            }
        }
        if let known = ascii, let known, let known { return known }
        return Array(left.utf16).withUnsafeBufferPointer { left in Array(right.utf16).withUnsafeBufferPointer { distance(left, $0, limit) } }
    }

    /// The first of the closest candidates below the limit, or nil. One that differs in more than half of its characters is only a short name.
    @_spi(Syntax) public static func closest(_ name: String, _ candidates: some Sequence<String>) -> String? {
        var best: String?
        var bestDistance = limit
        for candidate in candidates {
            let found = distance(name, candidate, bestDistance)
            if found >= bestDistance || found * 2 > max(name.utf16.count, candidate.utf16.count) { continue }
            best = candidate
            bestDistance = found
        }
        return best
    }

    // Distances smaller than the limit, at most 4, only pass cells fewer than `limit` places from the diagonal: `cells` holds
    // those of one row.
    private static func distance<Unit: Equatable>(_ left: UnsafeBufferPointer<Unit>, _ right: UnsafeBufferPointer<Unit>, _ limit: Int) -> Int {
        let width = limit - 1
        if abs(left.count - right.count) > width { return limit }
        return withUnsafeTemporaryAllocation(of: Int.self, capacity: 9) { cells in
            for place in 0...width * 2 + 1 { cells[place] = place < width || place > width * 2 ? limit : place - width }
            for i in 0..<left.count {
                var least = limit
                var before = limit
                for place in 0...width * 2 {
                    let j = i + 1 + place - width
                    if j < 0 || j > right.count {
                        before = limit
                    } else if j == 0 {
                        before = i + 1
                    } else {
                        before = min(cells[place] + (left[i] == right[j - 1] ? 0 : 1), min(cells[place + 1], before) + 1)
                    }
                    cells[place] = before
                    least = min(least, before)
                }
                if least >= limit { return limit }
            }
            return min(limit, cells[right.count - left.count + width])
        }
    }
}
