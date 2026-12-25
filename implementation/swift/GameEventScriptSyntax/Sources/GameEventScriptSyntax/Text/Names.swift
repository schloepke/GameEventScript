// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) public enum GesNames {
    @_spi(Syntax) public static func lower(_ c: UInt8) -> Bool { (97...122).contains(c) }

    @_spi(Syntax) public static func upper(_ c: UInt8) -> Bool { (65...90).contains(c) }

    @_spi(Syntax) public static func digit(_ c: UInt8) -> Bool { (48...57).contains(c) }

    @_spi(Syntax) public static func alnum(_ c: UInt8) -> Bool { lower(c) || upper(c) || digit(c) }

    @_spi(Syntax) public static func plain(_ text: String) -> Bool {
        let bytes = Array(text.utf8)
        return bytes.first.map(lower) == true && bytes.dropFirst().allSatisfy(alnum)
    }

    @_spi(Syntax) public static func type(_ text: String) -> Bool { GesText.isUpperName(text) }

    // The end of an uppercase name, from the end of its first segment. Any other `_` is not part of the name.
    static func upperNameEnd(_ bytes: [UInt8], _ start: Int) -> Int {
        var position = start
        while position + 1 < bytes.count && bytes[position] == 95 && upper(bytes[position + 1]) {
            position += 2
            while position < bytes.count && alnum(bytes[position]) { position += 1 }
        }
        return position
    }

    /// The end of a handle type's projection `(:Name)` directly at `position`, or `position` when none follows.
    static func handleProjectionEnd(_ bytes: [UInt8], _ position: Int) -> Int {
        if position + 3 >= bytes.count || bytes[position] != 40 || bytes[position + 1] != 58 || !upper(bytes[position + 2]) { return position }
        var end = position + 3
        while end < bytes.count && alnum(bytes[end]) { end += 1 }
        end = upperNameEnd(bytes, end)
        return end < bytes.count && bytes[end] == 41 ? end + 1 : position
    }

    @_spi(Syntax) public static func message(_ text: String) -> Bool { type(text) || systemEndpoint(text) }

    /// The system endpoints `initialization` and `undeliverable`, which only the host delivers.
    @_spi(Syntax) public static func systemEndpoint(_ text: String) -> Bool { text == "initialization" || text == "undeliverable" }

    @_spi(Syntax) public static func identifier(_ text: String) -> Bool {
        let parts = text.split(separator: "_", omittingEmptySubsequences: false)
        if parts.count == 1 { return plain(text) }
        guard parts.count == 2, plain(String(parts[0])), !parts[1].isEmpty else { return false }
        return (parts[1] == "0" || parts[1].utf8.first != 48) && parts[1].utf8.allSatisfy(digit)
    }

    @_spi(Syntax) public static func module(_ text: String) -> Bool {
        if text.isEmpty { return false }
        return text.split(separator: ".", omittingEmptySubsequences: false).allSatisfy { part in part.utf8.first.map(lower) == true && part.utf8.allSatisfy { lower($0) || digit($0) } }
    }

    /// The import name of an extension function: its namespace and, behind the last dot, the function.
    @_spi(Syntax) public static func extensionName(_ text: String) -> Bool { text.utf8.contains(46) && extensionNamespace(text) }

    /// An extension namespace: one or more plain names joined by dots, such as `navigation.core`.
    @_spi(Syntax) public static func extensionNamespace(_ text: String) -> Bool {
        text.split(separator: ".", omittingEmptySubsequences: false).allSatisfy { plain(String($0)) }
    }
}
