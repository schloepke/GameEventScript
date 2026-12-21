// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesNetworkStoreLink {
    // What a connection holds of a store's entries by slot number: an open-addressing table with linear probing, a Fibonacci hash
    // and backward-shift deletion. Swift's Dictionary hashes every Int key with SipHash; slot numbers are small and dense, so a
    // multiplicative hash suffices and one lookup per entry and connection stays a few instructions (push per connection, Q4): measured
    // about 6 % faster than Dictionary on the push of 5 changed entries to 1000 connections.
    struct HeldMap {
        private var keys: [Int] = []
        private var items: [GesNetworkHeld?] = []
        private var shift = 64
        private(set) var count = 0

        var isEmpty: Bool { count == 0 }

        // The held values in no particular order.
        var values: [GesNetworkHeld] { items.compactMap { $0 } }

        private func home(_ key: Int) -> Int { Int(truncatingIfNeeded: (UInt64(bitPattern: Int64(key)) &* 0x9E37_79B9_7F4A_7C15) >> UInt64(shift)) }

        subscript(_ key: Int) -> GesNetworkHeld? {
            get {
                if count == 0 { return nil }
                let mask = items.count - 1
                var index = home(key)
                while let item = items[index] {
                    if keys[index] == key { return item }
                    index = (index + 1) & mask
                }
                return nil
            }
            set {
                guard let newValue else {
                    removeValue(forKey: key)
                    return
                }
                if (count + 1) * 4 > items.count * 3 { grow() }
                let mask = items.count - 1
                var index = home(key)
                while items[index] != nil {
                    if keys[index] == key {
                        items[index] = newValue
                        return
                    }
                    index = (index + 1) & mask
                }
                keys[index] = key
                items[index] = newValue
                count += 1
            }
        }

        @discardableResult
        mutating func removeValue(forKey key: Int) -> GesNetworkHeld? {
            if count == 0 { return nil }
            let mask = items.count - 1
            var index = home(key)
            while let item = items[index] {
                if keys[index] == key {
                    count -= 1
                    // Backward shift: moves each later item of the probe run into the gap that its home allows.
                    var gap = index
                    var next = (gap + 1) & mask
                    while items[next] != nil {
                        let wanted = home(keys[next])
                        if (next - wanted) & mask >= (next - gap) & mask {
                            keys[gap] = keys[next]
                            items[gap] = items[next]
                            gap = next
                        }
                        next = (next + 1) & mask
                    }
                    items[gap] = nil
                    return item
                }
                index = (index + 1) & mask
            }
            return nil
        }

        mutating func removeAll() {
            keys = []
            items = []
            shift = 64
            count = 0
        }

        private mutating func grow() {
            let old = items
            let oldKeys = keys
            let capacity = max(8, old.count * 2)
            shift = 64 - capacity.trailingZeroBitCount
            keys = Array(repeating: 0, count: capacity)
            items = Array(repeating: nil, count: capacity)
            count = 0
            for index in 0..<old.count {
                if let item = old[index] { self[oldKeys[index]] = item }
            }
        }
    }
}
