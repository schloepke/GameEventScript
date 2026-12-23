// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// One canonical map entry; keys compare by exact Unicode scalar sequence. Storage only; the public map API
// exposes keys and values separately, as in C#.
struct GesMapEntry: Hashable {
    let key: String
    let value: GesValue

    static func == (left: Self, right: Self) -> Bool { GesText.scalarEqual(left.key, right.key) && left.value == right.value }

    func hash(into hasher: inout Hasher) {
        GesText.hashScalars(key, into: &hasher)
        hasher.combine(value)
    }
}

/// What a map knows of its keys beside their texts. Maps of one literal share it with their key array; it is immutable and equal
/// for every host.
final class GesMapKeys {
    /// The handle keys after the Text keys.
    let handles: [GesHandle]
    /// The words of the keys, ascending like the keys, when all of them are packed names (GesNameWord); otherwise empty.
    let words: ContiguousArray<UInt64>

    init(handles: [GesHandle]) {
        self.handles = handles
        words = []
    }

    /// The words of the canonical keys of a layout; nil when a key is no packed name.
    init?(words keys: [String]) {
        var words = ContiguousArray<UInt64>()
        words.reserveCapacity(keys.count)
        for key in keys {
            let word = GesNameWord.pack(key)
            if word == GesNameWord.none { return nil }
            words.append(word)
        }
        self.words = words
        handles = []
    }

    /// The position of a packed name among the words, or -1.
    func index(of word: UInt64) -> Int {
        words.withUnsafeBufferPointer { words in
            var low = 0
            var high = words.count
            while low < high {
                let middle = (low &+ high) &>> 1
                let other = words[middle]
                if other == word { return middle }
                if other < word { low = middle &+ 1 } else { high = middle }
            }
            return -1
        }
    }
}

// What a change of a map gives (GesValueMap.merged(with:)): one of the two maps as it is, or a new one.
enum GesMapChange {
    case unchanged
    case right
    // `kept` is whether the depth and handle bit of the new map follow from those of the two maps (GesValue.nests(within:)).
    case new(GesValueMap, kept: Bool)
}

// The keys or values of a changed map: those of a map with the ones at some places replaced, left out or put in between.
private struct GesChangedEntries<Element: GesMapEntryPart>: GesArrayWriter {
    let base: UnsafeBufferPointer<Element>
    // Ascending; the complement of a place puts an entry before the one there.
    let places: UnsafeBufferPointer<Int>
    // The entries for the places, or nil to leave those there out.
    let changes: UnsafePointer<Element>?
    let count: Int

    @inline(__always)
    func write(to storage: UnsafeMutablePointer<Element>) {
        var target = storage
        var from = 0
        for index in 0..<places.count {
            let place = places[index]
            let until = place < 0 ? ~place : place
            target = copy(from..<until, to: target)
            if let changes {
                Element.copy(changes + index, to: target)
                target += 1
            }
            from = place < 0 ? until : until + 1
        }
        _ = copy(from..<base.count, to: target)
    }

    @inline(__always)
    private func copy(_ range: Range<Int>, to target: UnsafeMutablePointer<Element>) -> UnsafeMutablePointer<Element> {
        for index in range { Element.copy(base.baseAddress! + index, to: target + (index - range.lowerBound)) }
        return target + range.count
    }
}

// A key or value, which copies itself into new storage in the fastest way.
private protocol GesMapEntryPart {
    static func copy(_ source: UnsafePointer<Self>, to target: UnsafeMutablePointer<Self>)
}

extension String: GesMapEntryPart {
    @inline(__always)
    fileprivate static func copy(_ source: UnsafePointer<String>, to target: UnsafeMutablePointer<String>) { target.initialize(to: source.pointee) }
}

extension GesValue: GesMapEntryPart {
    @inline(__always)
    fileprivate static func copy(_ source: UnsafePointer<GesValue>, to target: UnsafeMutablePointer<GesValue>) {
        if source.pointee.isPayloadFree { target.initialize(to: source.pointee.payloadFreeCopy) } else { target.initialize(to: source.pointee) }
    }
}

/// An immutable map in ascending Unicode scalar key order with last-entry-wins duplicates. Handle keys follow every
/// Text key, in handle order.
public struct GesValueMap: Hashable {
    // Canonical keys in ascending Unicode scalar order and their values at the same positions. Maps built from
    // one constant key layout share its key array. Handle keys follow the Text keys; keyStorage holds their text forms.
    let keyStorage: [String]
    let valueStorage: [GesValue]
    // The handle keys or the words of the Text keys, or nil. One reference for both: neither may grow every Map and Record
    // payload, and no map with handle keys has words.
    let shared: GesMapKeys?

    // The map without entries.
    static var empty: GesValueMap { GesValueMap(canonicalKeys: [], values: []) }

    // The handle keys after the first textCount Text keys; empty without handle keys.
    var handleStorage: [GesHandle] { shared?.handles ?? [] }

    var hasHandleKeys: Bool {
        guard let shared else { return false }
        return !shared.handles.isEmpty
    }

    var textCount: Int {
        guard let shared else { return keyStorage.count }
        return keyStorage.count - shared.handles.count
    }

    // Entries in canonical key order, the last input value of each duplicate key winning. Keys already in strictly ascending
    // scalar order, which one comparison per key detects, are taken as they are; others are sorted.
    init(_ entries: [GesMapEntry]) {
        var ordered = true
        var index = 1
        while index < entries.count {
            if !GesText.scalarLess(entries[index - 1].key, entries[index].key) {
                ordered = false
                break
            }
            index += 1
        }
        let keys = entries.map(\.key)
        let values = entries.map(\.value)
        if ordered {
            keyStorage = keys
            valueStorage = values
        } else {
            (keyStorage, valueStorage) = Self.sorted(keys, values, entries.count)
        }
        shared = nil
    }

    // Parallel keys and values in canonical key order, the last value of each duplicate key winning; extra keys or values
    // beyond the shorter array are ignored. Keys already in strictly ascending scalar order, which one comparison per key
    // detects, are taken as they are, sharing both arrays when they are equally long; others are sorted.
    init(keys: [String], values: [GesValue]) {
        let count = Swift.min(keys.count, values.count)
        var ordered = true
        var index = 1
        while index < count {
            if !GesText.scalarLess(keys[index - 1], keys[index]) {
                ordered = false
                break
            }
            index += 1
        }
        if ordered {
            keyStorage = count == keys.count ? keys : Array(keys[..<count])
            valueStorage = count == values.count ? values : Array(values[..<count])
        } else {
            (keyStorage, valueStorage) = Self.sorted(keys, values, count)
        }
        shared = nil
    }

    // Sorts the first count keys through an array of their positions, not through entries, and keeps the last input value
    // of each duplicate key.
    private static func sorted(_ keys: [String], _ values: [GesValue], _ count: Int) -> ([String], [GesValue]) {
        var order = Array(0..<count)
        order.sort { left, right in
            if GesText.scalarEqual(keys[left], keys[right]) { return left < right }
            return GesText.scalarLess(keys[left], keys[right])
        }
        var sortedKeys: [String] = []
        var sortedValues: [GesValue] = []
        sortedKeys.reserveCapacity(count)
        sortedValues.reserveCapacity(count)
        for position in order {
            if let last = sortedKeys.last, GesText.scalarEqual(last, keys[position]) {
                sortedValues[sortedValues.count - 1] = values[position]
            } else {
                sortedKeys.append(keys[position])
                sortedValues.append(values[position])
            }
        }
        return (sortedKeys, sortedValues)
    }

    // Trusted entries already in canonical order without duplicate keys.
    init(canonical entries: [GesMapEntry]) {
        keyStorage = entries.map(\.key)
        valueStorage = entries.map(\.value)
        shared = nil
    }

    // Trusted canonical keys (shared layout) and values at the same positions.
    init(canonicalKeys: [String], values: [GesValue], shared: GesMapKeys? = nil) {
        keyStorage = canonicalKeys
        valueStorage = values
        self.shared = shared
    }

    // Trusted canonical keys with handle keys: unique Text keys in scalar order, then unique handles in handle order,
    // whose values follow those of the Text keys.
    init(canonicalKeys: [String], handles: [GesHandle], values: [GesValue]) {
        keyStorage = handles.isEmpty ? canonicalKeys : canonicalKeys + handles.map(\.description)
        valueStorage = values
        shared = handles.isEmpty ? nil : GesMapKeys(handles: handles)
    }

    // A map of Text and handle keys in any order; the last value of an equal key wins. Nil when a key is neither a
    // Text nor a handle.
    static func fromKeyValues(_ keys: [GesValue], _ values: [GesValue]) -> GesValueMap? {
        var texts: [GesMapEntry] = []
        var handles: [GesHandle: (key: GesHandle, value: GesValue)] = [:]
        for index in keys.indices {
            let key = keys[index]
            if key.valueKind == .text {
                texts.append(GesMapEntry(key: key.textValue!, value: values[index]))
            } else if let handle = key.handleValue {
                handles[handle] = (handle, values[index])
            } else {
                return nil
            }
        }
        let textMap = GesValueMap(texts)
        let handleKeys = handles.keys.sorted()
        return GesValueMap(
            canonicalKeys: textMap.keyStorage,
            handles: handleKeys.map { handles[$0]!.key },
            values: textMap.valueStorage + handleKeys.map { handles[$0]!.value }
        )
    }

    // The Texts, Tags and handles of a List as keys with the value true, of which the last equal one wins; nil when an item is no
    // key.
    static func ofKeys(_ items: [GesValue]) -> GesValueMap? {
        guard items.allSatisfy({ $0.kind == .handle || $0.textValue != nil }) else { return nil }
        return fromKeyValues(items.map { $0.kind == .tag ? .text($0.asText) : $0 }, .init(repeating: .boolean(true), count: items.count))
    }

    /// Maps are equal when their keys match by exact Unicode scalar sequence and their values are equal in order.
    /// Handle keys are equal by type and identity.
    public static func == (left: Self, right: Self) -> Bool {
        left.keyStorage.count == right.keyStorage.count && left.textCount == right.textCount && left.valueStorage == right.valueStorage
            && zip(left.keyStorage[..<left.textCount], right.keyStorage[..<right.textCount]).allSatisfy { GesText.scalarEqual($0, $1) }
            && left.handleStorage == right.handleStorage
    }

    /// Hashes keys by Unicode scalar sequence or handle identity and values in key order, consistent with `==`.
    public func hash(into hasher: inout Hasher) {
        for key in keyStorage[..<textCount] { GesText.hashScalars(key, into: &hasher) }
        for handle in handleStorage { hasher.combine(handle) }
        hasher.combine(valueStorage)
    }

    /// Number of distinct keys.
    public var length: Int { keyStorage.count }

    var entries: [GesMapEntry] { zip(keyStorage, valueStorage).map { GesMapEntry(key: $0, value: $1) } }

    var keys: [GesValue] { hasHandleKeys ? keyStorage.indices.map(keyValue(at:)) : keyStorage.map(GesValue.text) }

    // The key at a position as a value: a Text or a handle.
    func keyValue(at index: Int) -> GesValue { index < textCount ? .text(keyStorage[index]) : .handle(handleStorage[index - textCount]) }

    var values: [GesValue] { valueStorage }

    /// Looks up an exact scalar Text key, distinguishing absence from a stored Nothing.
    public func get(_ key: String) -> GesValue? { indexOfKey(key).map { valueStorage[$0] } }

    /// Tests whether a scalar-exact key is present, including keys storing Nothing.
    public func containsKey(_ key: String) -> Bool { indexOfKey(key) != nil }

    // Whether the name of a packed Tag is a key.
    func containsKey(packed word: UInt64) -> Bool {
        if let index = indexOfPacked(word) { return index >= 0 }
        return GesNameWord.withBytes(word) { indexOfKey(name: $0.bindMemory(to: UInt8.self)) } != nil
    }

    /// Looks up a handle key by type and identity, ignoring its version; nil when absent.
    public func get(_ key: GesHandle) -> GesValue? { indexOfHandle(key).map { valueStorage[$0] } }

    // A map of the same keys with other values, in the order of the keys. It shares the keys, which no map ever changes.
    func withValues(_ values: [GesValue]) -> GesValueMap { .init(canonicalKeys: keyStorage, values: values, shared: shared) }

    // Whether both maps have the very same key array.
    func sharesKeys(with other: borrowing GesValueMap) -> Bool {
        keyStorage.withUnsafeBufferPointer { keys in other.keyStorage.withUnsafeBufferPointer { keys.baseAddress == $0.baseAddress && keys.count == $0.count } }
    }

    // Finds a Text key by its UTF-8 bytes, which are contiguous for every key of a Program.
    func indexOfKey(name bytes: UnsafeBufferPointer<UInt8>) -> Int? {
        var low = 0
        var high = textCount
        while low < high {
            let middle = low + (high - low) / 2
            let order = GesText.compare(keyStorage[middle], bytes)
            if order == 0 { return middle }
            if order < 0 { low = middle + 1 } else { high = middle }
        }
        return nil
    }

    // The bit of a remembered place that says the instruction has not found two keys in a row there.
    private static let doubtfulPlace: UInt16 = 0x8000

    // The position of a Text key, or -1, for an instruction that reads Maps again and again. `place` is what the instruction
    // remembers: one more than the position where it found its last key, 0 for none, with `doubtfulPlace` unless it found two
    // keys in a row there. Only this map's own key at that position decides, so a place found in another map is no more than
    // a guess: it refers to no map, keeps none alive and is never wrong. Maps of one literal and Records of one type hold the
    // very Text of a constant key; another Text there is compared only without doubt, so keys that change with every read
    // cost no comparison more than a plain search.
    @inline(__always)
    func indexOfKey(_ key: String, _ place: UnsafeMutablePointer<UInt16>) -> Int {
        let last = place.pointee
        let at = Int(last & ~Self.doubtfulPlace) - 1
        if UInt(bitPattern: at) < UInt(bitPattern: textCount) && isKey(key, at, last) { return at }
        let index = indexOfKey(key) ?? -1
        remember(index, at, place)
        return index
    }

    // The same for the one constant key of an instruction, whose place holds for no other key. A key with `@` names a meta
    // member, which only handles have, and never gets a place; so a position with a handle key, whose stored text starts
    // with `@`, needs no check of its own. `tag` gives the word of the key as a Tag, which the words of a map literal's keys
    // find without comparing texts.
    @inline(__always)
    func indexOfConstantKey(_ key: String, _ place: UnsafeMutablePointer<UInt16>, tag: () -> UInt64) -> Int {
        let last = place.pointee
        let at = Int(last & ~Self.doubtfulPlace) - 1
        if UInt(bitPattern: at) < UInt(bitPattern: keyStorage.count) && isKey(key, at, last) { return at }
        return searchConstantKey(key, tag(), at, place)
    }

    private func searchConstantKey(_ key: String, _ tag: UInt64, _ last: Int, _ place: UnsafeMutablePointer<UInt16>) -> Int {
        if key.utf8.first == UInt8(ascii: "@") { return -1 }
        let index = indexOfPacked(tag) ?? indexOfKey(key) ?? -1
        remember(index, last, place)
        return index
    }

    @inline(__always)
    private func isKey(_ key: String, _ index: Int, _ place: UInt16) -> Bool {
        GesText.sameStorage(keyStorage[index], key) || place < Self.doubtfulPlace && GesText.scalarEqual(keyStorage[index], key)
    }

    @inline(__always)
    private func remember(_ index: Int, _ last: Int, _ place: UnsafeMutablePointer<UInt16>) {
        if index >= 0 && index < Int(Self.doubtfulPlace) - 1 { place.pointee = UInt16(truncatingIfNeeded: index + 1) | (index == last ? 0 : Self.doubtfulPlace) }
    }

    // The entry named by a packed Tag. It remembers no place: comparing the bytes there costs a map without words more than
    // it saves for the Tags of a loop, and one with words searches those.
    func get(packed word: UInt64) -> GesValue? {
        if let index = indexOfPacked(word) { return index < 0 ? nil : valueStorage[index] }
        return GesNameWord.withBytes(word) { indexOfKey(name: $0.bindMemory(to: UInt8.self)) }.map { valueStorage[$0] }
    }

    // The position of a packed name, or -1; nil when the word or this map has none.
    @inline(__always)
    func indexOfPacked(_ word: UInt64) -> Int? {
        guard GesNameWord.isPacked(word), let shared, !shared.words.isEmpty else { return nil }
        return shared.index(of: word)
    }

    // The position of a Text key, or nil. The bytes of the key are taken once for the whole search.
    func indexOfKey(_ key: String) -> Int? {
        if let index = key.utf8.withContiguousStorageIfAvailable({ indexOfKey(name: $0) }) { return index }
        // Only a bridged text has no contiguous bytes.
        return Array(key.utf8).withUnsafeBufferPointer { indexOfKey(name: $0) }
    }

    // The position of a handle key, or nil.
    func indexOfHandle(_ key: GesHandle) -> Int? {
        var low = 0
        var high = handleStorage.count
        while low < high {
            let middle = low + (high - low) / 2
            let comparison = GesHandle.compare(handleStorage[middle], key)
            if comparison == 0 { return textCount + middle }
            if comparison < 0 { low = middle + 1 } else { high = middle }
        }
        return nil
    }

    /// Tests whether a handle key is present by type and identity, including keys storing Nothing.
    public func containsKey(_ key: GesHandle) -> Bool { get(key) != nil }

    /// The handle key at a zero-based index, or nil for a Text key. Invalid indices are caller errors.
    public func handleKey(at index: Int) -> GesHandle? {
        precondition(index >= 0 && index < keyStorage.count, "Map index out of range.")
        return index < textCount ? nil : handleStorage[index - textCount]
    }

    subscript(index: Int) -> GesMapEntry { GesMapEntry(key: keyStorage[index], value: valueStorage[index]) }

    /// The key at a zero-based index in canonical key order; a handle key is its text form. Invalid indices are caller
    /// errors.
    public func key(at index: Int) -> String { keyStorage[index] }

    /// The value at a zero-based index, in the same order as `key(at:)`. Invalid indices are caller errors.
    public func value(at index: Int) -> GesValue { valueStorage[index] }

    // A copy of a map without handle keys with one entry set, or left out for Nothing; it shares the keys when they stay.
    func with(_ key: String, _ value: GesValue) -> GesValueMap {
        let place = place(of: key, from: 0, step: step(from: 0, remaining: 1))
        if value.isNothing { return place < 0 ? self : without(at: place) }
        return changing(at: place, key, value)
    }

    // A copy of a Record's fields with one of them set, where a field keeps its place when it holds Nothing.
    func withField(_ key: String, _ value: GesValue) -> GesValueMap {
        guard let index = indexOfKey(key) else { return with(key, value) }
        return changing(at: index, key, value)
    }

    // The map with the entries at ascending places replaced or put in, the complement of a place for one that is put in before
    // the entry there. It shares the keys when none is put in.
    private func changing(_ places: UnsafeBufferPointer<Int>, _ changes: borrowing GesValueMap, count: Int) -> GesValueMap {
        changes.keyStorage.withUnsafeBufferPointer { keys in
            changes.valueStorage.withUnsafeBufferPointer { changing(places, keys.baseAddress, $0.baseAddress, count: count) }
        }
    }

    // The same, where nil for the changed keys and values leaves the entries at the places out.
    @inline(__always)
    private func changing(_ places: UnsafeBufferPointer<Int>, _ keys: UnsafePointer<String>?, _ values: UnsafePointer<GesValue>?, count: Int) -> GesValueMap {
        let changedValues = valueStorage.withUnsafeBufferPointer { [GesValue](writing: GesChangedEntries(base: $0, places: places, changes: values, count: count)) }
        if count == length { return withValues(changedValues) }
        let changedKeys = keyStorage.withUnsafeBufferPointer { [String](writing: GesChangedEntries(base: $0, places: places, changes: keys, count: count)) }
        return .init(canonicalKeys: changedKeys, values: changedValues)
    }

    private func changing(at place: Int, _ change: borrowing GesValueMap) -> GesValueMap {
        withUnsafePointer(to: place) { changing(.init(start: $0, count: 1), change, count: place < 0 ? length + 1 : length) }
    }

    private func changing(at place: Int, _ key: String, _ value: GesValue) -> GesValueMap {
        withUnsafePointer(to: place) { place in
            withUnsafePointer(to: key) { key in
                withUnsafePointer(to: value) { changing(.init(start: place, count: 1), key, $0, count: place.pointee < 0 ? length + 1 : length) }
            }
        }
    }

    private func without(at places: UnsafeBufferPointer<Int>) -> GesValueMap { changing(places, nil, nil, count: length - places.count) }

    private func without(at place: Int) -> GesValueMap { withUnsafePointer(to: place) { without(at: .init(start: $0, count: 1)) } }

    // The most places a change of several entries keeps on the stack.
    private static let stackPlaces = 128

    // The entries of this map and of `right`, whose value a key in both takes. The result is one of the two maps when it has
    // the same entries, and shares the keys of this map when `right` adds none. `remembered` is the place the instruction
    // found its last key, as for indexOfKey.
    func merged(with right: borrowing GesValueMap, _ remembered: UnsafeMutablePointer<UInt16>) -> GesMapChange {
        if hasHandleKeys || right.hasHandleKeys { return mergedByKeys(with: copy right) }
        let count = right.length
        if count == 0 { return .unchanged }
        if length == 0 || sharesKeys(with: right) { return .right }
        if count == 1 {
            let place = onlyPlace(of: right, remembered)
            if place >= 0 && length == 1 { return .right }
            return .new(changing(at: place, right), kept: place < 0 || valueStorage[place].nests(within: right.valueStorage[0]))
        }
        if count > Self.stackPlaces { return .new(mergedInOnePass(with: right), kept: false) }
        return withUnsafeTemporaryAllocation(of: Int.self, capacity: count) { places in
            var added = 0
            var kept = true
            var from = 0
            for index in 0..<count {
                let place = place(of: right, index, from: from, remaining: count - index)
                places[index] = place
                if place < 0 { added += 1 } else if !valueStorage[place].nests(within: right.valueStorage[index]) { kept = false }
                from = place < 0 ? ~place : place + 1
            }

            // Every key of this map is one of `right`.
            if count - added == length { return .right }
            return .new(changing(.init(places), right, count: length + added), kept: kept)
        }
    }

    // The same for many entries, without a List of places.
    private func mergedInOnePass(with right: borrowing GesValueMap) -> GesValueMap {
        var keys: [String] = []
        var values: [GesValue] = []
        keys.reserveCapacity(length + right.length)
        values.reserveCapacity(length + right.length)
        var left = 0
        var other = 0
        while left < length || other < right.length {
            let order = other == right.length ? -1 : left == length ? 1 : GesText.scalarCompare(keyStorage[left], right.keyStorage[other])
            if order < 0 {
                keys.append(keyStorage[left])
                values.append(valueStorage[left])
                left += 1
            } else {
                if order == 0 { left += 1 }
                keys.append(right.keyStorage[other])
                values.append(right.valueStorage[other])
                other += 1
            }
        }
        // As many keys as before are the keys of this map.
        return keys.count == length ? withValues(values) : .init(canonicalKeys: keys, values: values)
    }

    // The same for maps of which at least one has handle keys: Text keys and handle keys each in their own part. An equal handle
    // of `right` replaces the one here, and its version with it.
    func mergedByKeys(with right: GesValueMap) -> GesMapChange {
        if right.length == 0 { return .unchanged }
        if length == 0 { return .right }
        // The complement of a place is one in `right`.
        var places: [Int] = []
        places.reserveCapacity(length + right.length)
        var from = 0
        var other = 0
        while from < length || other < right.length {
            let order = other == right.length ? -1 : from == length ? 1 : compareKeys(from, right, other)
            places.append(order < 0 ? from : ~other)
            if order <= 0 { from += 1 }
            if order >= 0 { other += 1 }
        }

        // Every key of this map is one of `right`.
        if places.count == right.length { return .right }
        let merged = taking(places, right)
        // No new key and no other handle, so the keys are those of this map.
        return .new(places.count == length && !right.hasHandleKeys ? withValues(merged.valueStorage) : merged, kept: false)
    }

    // selecting(_:keep:) for maps of which at least one has handle keys, where a handle and its text form are different keys.
    private func selectingByKeys(_ other: GesValueMap, keep: Bool) -> GesValueMap? {
        var places: [Int] = []
        places.reserveCapacity(length)
        var at = 0
        for index in 0..<length {
            while at < other.length && other.compareKeys(at, self, index) < 0 { at += 1 }
            if (at < other.length && other.compareKeys(at, self, index) == 0) == keep { places.append(index) }
        }
        return places.count == length ? nil : places.isEmpty ? .empty : taking(places, self)
    }

    // The entries at ascending places of this map, or of `other` for the complement of a place.
    private func taking(_ places: [Int], _ other: GesValueMap) -> GesValueMap {
        let handles = places.compactMap { $0 < 0 ? other.handleKey(at: ~$0) : handleKey(at: $0) }
        return .init(
            canonicalKeys: places.map { $0 < 0 ? other.keyStorage[~$0] : keyStorage[$0] },
            values: places.map { $0 < 0 ? other.valueStorage[~$0] : valueStorage[$0] },
            shared: handles.isEmpty ? nil : GesMapKeys(handles: handles)
        )
    }

    // The order of the keys at two positions: Texts by scalars, then handles by type and identity.
    private func compareKeys(_ index: Int, _ other: GesValueMap, _ otherIndex: Int) -> Int {
        let isText = index < textCount
        if isText != (otherIndex < other.textCount) { return isText ? -1 : 1 }
        return isText
            ? GesText.scalarCompare(keyStorage[index], other.keyStorage[otherIndex])
            : GesHandle.compare(handleStorage[index - textCount], other.handleStorage[otherIndex - other.textCount])
    }

    // The entries whose key is (`keep`) or is not one of the other map's; nil when that is all of them.
    func selecting(_ other: borrowing GesValueMap, keep: Bool) -> GesValueMap? {
        if hasHandleKeys || other.hasHandleKeys { return selectingByKeys(copy other, keep: keep) }
        if sharesKeys(with: other) { return keep ? nil : .empty }
        return selecting(sortedKeys: other.keyStorage, keep: keep)
    }

    // The same for the keys in a List: nil when an item is no key, and a nil map when that is all entries.
    func selecting(keys items: [GesValue], keep: Bool) -> GesValueMap?? {
        if !hasHandleKeys && items.allSatisfy({ $0.textValue != nil }) { return .some(selecting(sortedKeys: Self.sortedKeys(items.map(\.asText)), keep: keep)) }
        return Self.ofKeys(items).map { selectingByKeys($0, keep: keep) }
    }

    // The same for scalar-sorted keys, which may repeat, of a map without handle keys.
    func selecting(sortedKeys: [String], keep: Bool) -> GesValueMap? {
        if sortedKeys.count > Self.stackPlaces { return selectingInOnePass(sortedKeys: sortedKeys, keep: keep) }
        return withUnsafeTemporaryAllocation(of: Int.self, capacity: sortedKeys.count) { places in
            var found = 0
            var from = 0
            for index in 0..<sortedKeys.count where from < length {
                let place = place(of: sortedKeys[index], from: from, step: step(from: from, remaining: sortedKeys.count - index))
                from = place < 0 ? ~place : place + 1
                // A repeated key is not found again, because the search goes on behind its entry.
                if place >= 0 {
                    places[found] = place
                    found += 1
                }
            }

            let count = keep ? found : length - found
            if count == length { return nil }
            if count == 0 { return .empty }
            if !keep { return without(at: .init(rebasing: places[..<found])) }
            var keys: [String] = []
            var values: [GesValue] = []
            keys.reserveCapacity(count)
            values.reserveCapacity(count)
            for index in 0..<count {
                keys.append(keyStorage[places[index]])
                values.append(valueStorage[places[index]])
            }
            return .init(canonicalKeys: keys, values: values)
        }
    }

    private func selectingInOnePass(sortedKeys: [String], keep: Bool) -> GesValueMap? {
        var keys: [String] = []
        var values: [GesValue] = []
        var other = 0
        for index in keyStorage.indices {
            let key = keyStorage[index]
            while other < sortedKeys.count && GesText.scalarLess(sortedKeys[other], key) { other += 1 }
            if (other < sortedKeys.count && GesText.scalarEqual(sortedKeys[other], key)) == keep {
                keys.append(key)
                values.append(valueStorage[index])
            }
        }
        return keys.count == length ? nil : .init(canonicalKeys: keys, values: values)
    }

    // The map without the entry of a key; nil when it has none.
    func without(_ key: String) -> GesValueMap? {
        if hasHandleKeys { return selectingByKeys(.init(canonicalKeys: [key], values: [.nothing]), keep: false) }
        let place = place(of: key, from: 0, step: step(from: 0, remaining: 1))
        return place < 0 ? nil : length == 1 ? .empty : without(at: place)
    }

    // How far a search for the next of `remaining` ascending keys looks first: as far as the keys lie apart when they are
    // spread evenly, so few keys are found by halving and many by stepping along.
    @inline(__always)
    private func step(from: Int, remaining: Int) -> Int { Swift.max(1, (keyStorage.count - from) / (remaining + 1)) }

    // The place of a Text key at or after `from`, all keys before which are smaller, or the complement of the place where it
    // belongs.
    private func place(of key: String, from: Int, step: Int) -> Int {
        keyStorage.withUnsafeBufferPointer { keys in Self.place(count: keys.count, from: from, step: step) { GesText.scalarCompare(keys[$0], key) } }
    }

    // The place of the only key of `other`, looked for first where the instruction found its last one.
    private func onlyPlace(of other: borrowing GesValueMap, _ remembered: UnsafeMutablePointer<UInt16>) -> Int {
        let last = remembered.pointee
        let at = Int(last & ~Self.doubtfulPlace) - 1
        if UInt(bitPattern: at) < UInt(bitPattern: keyStorage.count) && isKey(other.keyStorage[0], at, last) { return at }
        let place = place(of: other, 0, from: 0, remaining: 1)
        remember(place, at, remembered)
        return place
    }

    // The place of the key of `other` at a position, by their words when both maps have them.
    private func place(of other: borrowing GesValueMap, _ index: Int, from: Int, remaining: Int) -> Int {
        let step = step(from: from, remaining: remaining)
        guard let shared, let otherShared = other.shared, !shared.words.isEmpty, !otherShared.words.isEmpty else { return place(of: other.keyStorage[index], from: from, step: step) }
        let word = otherShared.words[index]
        return shared.words.withUnsafeBufferPointer { words in Self.place(count: words.count, from: from, step: step) { words[$0] < word ? -1 : words[$0] == word ? 0 : 1 } }
    }

    // The search looks `step` ahead, doubles that while the key lies behind, and then halves the last stretch.
    @inline(__always)
    private static func place(count: Int, from: Int, step: Int, _ order: (Int) -> Int) -> Int {
        var low = from
        var high = count
        var step = step
        while low < high {
            let probe = low + step - 1
            if probe >= high { break }
            let order = order(probe)
            if order == 0 { return probe }
            if order > 0 {
                high = probe
                break
            }
            low = probe + 1
            step <<= 1
        }

        while low < high {
            let middle = low + (high - low) / 2
            let order = order(middle)
            if order == 0 { return middle }
            if order < 0 { low = middle + 1 } else { high = middle }
        }
        return ~low
    }

    // Key operands in scalar order for `selecting`; a map's own keys already are.
    static func sortedKeys(_ keys: [String]) -> [String] { keys.sorted(by: GesText.scalarLess) }
}

extension GesValueMap: Sequence {
    /// Iterates the entries of a map in ascending Unicode scalar key order.
    public struct Iterator: IteratorProtocol {
        private let map: GesValueMap
        private var index = 0

        init(_ map: GesValueMap) { self.map = map }

        /// The next entry, or nil after the last one.
        public mutating func next() -> (key: String, value: GesValue)? {
            guard index < map.keyStorage.count else { return nil }
            defer { index += 1 }
            return (map.keyStorage[index], map.valueStorage[index])
        }
    }

    /// Returns an iterator over the entries in ascending Unicode scalar key order.
    public func makeIterator() -> Iterator { Iterator(self) }

    /// The exact number of entries.
    public var underestimatedCount: Int { length }
}
