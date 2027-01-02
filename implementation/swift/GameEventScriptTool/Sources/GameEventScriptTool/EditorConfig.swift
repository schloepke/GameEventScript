// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptEditing

// The layout that the `.editorconfig` files above a file ask for (specs/Layout.md#settings). Of the standard keys it knows those that
// concern a layout; every other key and every value it cannot use is ignored, as the standard says.
enum EditorConfig {
    static let fileName = ".editorconfig"

    static let keys = ["indent_style", "indent_size", "tab_width", "max_line_length", "end_of_line", "insert_final_newline"]

    private static let maximumIndent = 100

    private typealias Entry = (pattern: [Unicode.Scalar], key: String, value: String)

    // The settings of a file: those of a command come before the files, and the files before the defaults.
    static func options(of path: String, kind: GesSourceKind, chosen: [String: String] = [:]) throws -> GesLayoutOptions {
        let path = absolute(path)
        var settings: [String: String] = [:]
        var sections: [(folder: String, entries: [Entry])] = []
        var folder = path
        repeat {
            folder = (folder as NSString).deletingLastPathComponent
            let file = (folder as NSString).appendingPathComponent(fileName)
            var isDirectory: ObjCBool = false
            guard FileManager.default.fileExists(atPath: file, isDirectory: &isDirectory), !isDirectory.boolValue else { continue }
            let (entries, isRoot) = read(String(decoding: try Data(contentsOf: URL(fileURLWithPath: file)), as: UTF8.self))
            sections.append((folder, entries))
            if isRoot { break }
        } while folder != "/" && !folder.isEmpty

        // The nearest file and the last of its sections decide.
        for (folder, entries) in sections.reversed() {
            let relative = Array(path.unicodeScalars.dropFirst(folder == "/" ? 1 : folder.unicodeScalars.count + 1))
            for entry in entries where matches(entry.pattern, relative) { settings[entry.key] = entry.value }
        }

        for (key, value) in chosen { settings[key] = value }
        return options(settings, .defaults(of: kind))
    }

    // The absolute path of a file with the letters as they are; Foundation would take an `é` apart.
    private static func absolute(_ path: String) -> String {
        var parts: [Substring] = []
        for part in (path.hasPrefix("/") ? path : FileManager.default.currentDirectoryPath + "/" + path).split(separator: "/") where part != "." {
            if part == ".." { _ = parts.popLast() } else { parts.append(part) }
        }
        return "/" + parts.joined(separator: "/")
    }

    // Whether a value means something for a key.
    static func isValid(_ key: String, _ value: String) -> Bool {
        switch key {
        case "indent_style": return value == "space" || value == "tab"
        case "indent_size": return value == "tab" || number(value, maximumIndent) != nil
        case "tab_width": return number(value, maximumIndent) != nil
        case "max_line_length": return value == "off" || number(value, Int(Int32.max)) != nil
        case "end_of_line": return value == "lf" || value == "crlf" || value == "cr"
        default: return value == "true" || value == "false"
        }
    }

    private static func options(_ settings: [String: String], _ defaults: GesLayoutOptions) -> GesLayoutOptions {
        let settings = settings.filter { isValid($0.key, $0.value) }
        let usesTabs = settings["indent_style"] == "tab"
        let tab = number(settings["tab_width"], maximumIndent)
        // Without a size of their own, tabs are one level wide each.
        let size = settings["indent_size"].map { number($0, maximumIndent) ?? tab } ?? (usesTabs ? tab : nil)
        var options = defaults
        options.usesTabs = usesTabs
        options.indentSize = size ?? defaults.indentSize
        options.tabWidth = tab ?? size ?? defaults.tabWidth
        options.maximumLineLength = number(settings["max_line_length"], Int(Int32.max))
        options.lineEnd = settings["end_of_line"] == "crlf" ? "\r\n" : settings["end_of_line"] == "cr" ? "\r" : "\n"
        options.endsWithLineBreak = settings["insert_final_newline"] != "false"
        return options
    }

    private static func number(_ value: String?, _ maximum: Int) -> Int? {
        guard let value, value.utf8.allSatisfy({ (48...57).contains($0) }), let number = Int(value), number > 0, number <= maximum else { return nil }
        return number
    }

    // The entries of a file in their order, each with the pattern of its section.
    private static func read(_ text: String) -> (entries: [Entry], isRoot: Bool) {
        func trim(_ line: some BidirectionalCollection<Unicode.Scalar>) -> [Unicode.Scalar] {
            let isSpace: (Unicode.Scalar) -> Bool = { $0 == " " || $0 == "\t" || $0 == "\r" }
            return Array(line.drop(while: isSpace).reversed().drop(while: isSpace).reversed())
        }

        func lower(_ text: [Unicode.Scalar]) -> String {
            var result = ""
            result.unicodeScalars += text
            return result.lowercased()
        }

        var isRoot = false
        var entries: [Entry] = []
        var pattern: [Unicode.Scalar]?
        for raw in text.unicodeScalars.drop(while: { $0 == "\u{FEFF}" }).split(separator: "\n") {
            let line = trim(raw)
            if line.isEmpty || line[0] == "#" || line[0] == ";" { continue }
            if line[0] == "[" && line[line.count - 1] == "]" && line.count > 1 {
                pattern = Array(line[1..<(line.count - 1)])
                continue
            }

            guard let equals = line.firstIndex(of: "="), equals > 0 else { continue }
            let key = lower(trim(line[..<equals]))
            let value = lower(trim(line[(equals + 1)...]))
            if let pattern {
                if keys.contains(key) { entries.append((pattern, key, value)) }
            } else if key == "root" && value == "true" {
                isRoot = true
            }
        }
        return (entries, isRoot)
    }

    // Whether a pattern of a section matches a path relative to the folder of its file. One without `/` matches a name in every folder.
    private static func matches(_ pattern: [Unicode.Scalar], _ path: [Unicode.Scalar]) -> Bool {
        guard let slash = pattern.firstIndex(of: "/") else { return matches(Array("**/".unicodeScalars) + pattern, 0, path, 0) || matches(pattern, 0, path, 0) }
        return matches(slash == 0 ? Array(pattern.dropFirst()) : pattern, 0, path, 0)
    }

    private static func matches(_ pattern: [Unicode.Scalar], _ start: Int, _ path: [Unicode.Scalar], _ first: Int) -> Bool {
        var (index, place) = (start, first)
        while index < pattern.count {
            var scalar = pattern[index]
            switch scalar {
            case "*":
                let isDeep = index + 1 < pattern.count && pattern[index + 1] == "*"
                while index < pattern.count && pattern[index] == "*" { index += 1 }
                while true {
                    if matches(pattern, index, path, place) { return true }
                    if place == path.count || !isDeep && path[place] == "/" { return false }
                    place += 1
                }
            case "?":
                if place == path.count || path[place] == "/" { return false }
                place += 1
                index += 1
                continue
            case "[":
                guard let end = setEnd(pattern, index) else { break }
                if place == path.count || !isInSet(Array(pattern[(index + 1)..<end]), path[place]) { return false }
                place += 1
                index = end + 1
                continue
            case "{":
                guard let end = braceEnd(pattern, index) else { break }
                return matchesBraces(pattern, index, end, path, place)
            case "\\" where index + 1 < pattern.count:
                index += 1
                scalar = pattern[index]
            default: break
            }
            if place == path.count || path[place] != scalar { return false }
            place += 1
            index += 1
        }
        return place == path.count
    }

    // One of `{a,b}` or a number of `{1..9}`; braces around anything else stand for themselves.
    private static func matchesBraces(_ pattern: [Unicode.Scalar], _ start: Int, _ end: Int, _ path: [Unicode.Scalar], _ place: Int) -> Bool {
        let inner = Array(pattern[(start + 1)..<end])
        let rest = Array(pattern[(end + 1)...])
        let parts = parts(inner)
        if parts.count > 1 { return parts.contains { matches($0 + rest, 0, path, place) } }
        if let dots = inner.indices.dropLast().first(where: { inner[$0] == "." && inner[$0 + 1] == "." }), dots > 0, let first = integer(inner[..<dots]), let last = integer(inner[(dots + 2)...]) {
            var next = place < path.count && path[place] == "-" ? place + 1 : place
            while next < path.count && ("0"..."9").contains(path[next]) { next += 1 }
            while next > place {
                if let number = integer(path[place..<next]), number >= min(first, last), number <= max(first, last), matches(rest, 0, path, next) { return true }
                next -= 1
            }
            return false
        }
        return place < path.count && path[place] == "{" && matches(inner + ["\\", "}"] + rest, 0, path, place + 1)
    }

    private static func integer(_ text: ArraySlice<Unicode.Scalar>) -> Int32? {
        var digits = ""
        digits.unicodeScalars += text
        return text.first == "+" ? nil : Int32(digits)
    }

    private static func setEnd(_ pattern: [Unicode.Scalar], _ start: Int) -> Int? {
        var index = start + 1
        while index < pattern.count && pattern[index] != "/" {
            if pattern[index] == "\\" { index += 1 } else if pattern[index] == "]" && index > start + 1 { return index }
            index += 1
        }
        return nil
    }

    private static func isInSet(_ set: [Unicode.Scalar], _ scalar: Unicode.Scalar) -> Bool {
        let isNegated = set[0] == "!" && set.count > 1
        var index = isNegated ? 1 : 0
        while index < set.count {
            if set[index] == "\\" && index + 1 < set.count { index += 1 }
            let isRange = index + 2 < set.count && set[index + 1] == "-"
            if isRange ? scalar >= set[index] && scalar <= set[index + 2] : scalar == set[index] { return !isNegated }
            index += isRange ? 3 : 1
        }
        return isNegated && scalar != "/"
    }

    private static func braceEnd(_ pattern: [Unicode.Scalar], _ start: Int) -> Int? {
        var (index, depth) = (start, 0)
        while index < pattern.count {
            switch pattern[index] {
            case "\\": index += 1
            case "{": depth += 1
            case "}":
                depth -= 1
                if depth == 0 { return index }
            default: break
            }
            index += 1
        }
        return nil
    }

    private static func parts(_ inner: [Unicode.Scalar]) -> [[Unicode.Scalar]] {
        var parts: [[Unicode.Scalar]] = []
        var (index, start, depth) = (0, 0, 0)
        while index < inner.count {
            switch inner[index] {
            case "\\": index += 1
            case "{": depth += 1
            case "}": depth -= 1
            case "," where depth == 0:
                parts.append(Array(inner[start..<index]))
                start = index + 1
            default: break
            }
            index += 1
        }
        return parts + [Array(inner[start...])]
    }
}
