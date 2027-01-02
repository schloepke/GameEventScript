// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Syntax) import GameEventScriptSyntax

// The paths and file patterns of a build file (specs/Build.md#paths-and-file-lists): `/`-separated paths relative to the
// build file's directory, normalized lexically, and patterns whose segments may hold `*` and `?`, and whose whole segment
// `**` matches any number of directories. Matching compares names by Unicode scalars and case-sensitively; the walk never
// follows symbolic links and returns the matches in Unicode scalar order of their paths, as the C# CLI does.
enum BuildGlob {
    // A file a pattern matched: its path relative to the build file's directory and the pattern's literal directory, below
    // which compile keeps its path.
    struct Match {
        let path: String
        let base: String
    }

    // The segments of a path without empty and `.` segments; `..` removes a preceding segment and stays at the start. An
    // absolute path, which a variable such as {root} gives, starts with the empty segment of its root `/`, which `..` keeps.
    static func segments(_ path: String) -> [String] {
        var segments: [String] = path.hasPrefix("/") ? [""] : []
        for part in path.split(separator: "/", omittingEmptySubsequences: false) {
            let segment = String(part)
            if segment.isEmpty || segment == "." { continue }
            if segment == "..", let last = segments.last, last != "..", !last.isEmpty {
                segments.removeLast()
            } else if segment != ".." || segments != [""] {
                segments.append(segment)
            }
        }
        return segments
    }

    // A path in its normal form: its segments joined by `/`, `.` for none and `/` for the root.
    static func normalize(_ path: String) -> String {
        let parts = segments(path)
        return parts.isEmpty ? "." : parts == [""] ? "/" : parts.joined(separator: "/")
    }

    static func hasWildcard(_ text: String) -> Bool { text.unicodeScalars.contains { $0 == "*" || $0 == "?" } }

    // The directory of a pattern before its first segment with a wildcard, in normal form.
    static func literalBase(_ pattern: String) -> String {
        let parts = segments(pattern)
        let count = parts.firstIndex(where: hasWildcard) ?? (parts.count - 1)
        return count <= 0 ? "." : count == 1 && parts[0].isEmpty ? "/" : parts[..<count].joined(separator: "/")
    }

    // Whether a normalized path matches a pattern.
    static func matches(_ pattern: String, _ path: String) -> Bool { matchSegments(segments(pattern), 0, segments(path), 0, prefix: false) }

    // The same for the segments of both.
    static func matches(_ pattern: [String], _ path: [String]) -> Bool { matchSegments(pattern, 0, path, 0, prefix: false) }

    // Whether some path below the folder, a normalized path, can match the pattern.
    static func matchesBelow(_ pattern: String, _ folder: String) -> Bool { matchSegments(segments(pattern), 0, segments(folder), 0, prefix: true) }

    // Whether a path lies inside a folder or is the folder itself; both normalized.
    static func isWithin(_ path: String, _ folder: String) -> Bool { folder == "." || same(path, folder) || path.utf8.starts(with: (folder + "/").utf8) }

    // Exact equality of texts by their scalars, without Swift's canonical equivalence.
    static func same(_ left: String, _ right: String) -> Bool { left.utf8.elementsEqual(right.utf8) }

    // Matches pattern segments against path segments; with prefix, the path is a folder that must be consumed while the pattern
    // still has a segment for the names inside it.
    private static func matchSegments(_ pattern: [String], _ patternIndex: Int, _ path: [String], _ pathIndex: Int, prefix: Bool) -> Bool {
        var patternIndex = patternIndex
        var pathIndex = pathIndex
        while true {
            if patternIndex == pattern.count { return !prefix && pathIndex == path.count }
            if pattern[patternIndex] == "**" {
                for skip in pathIndex...path.count where matchSegments(pattern, patternIndex + 1, path, skip, prefix: prefix) { return true }
                return prefix
            }
            if pathIndex == path.count { return prefix }
            if !matchName(Array(pattern[patternIndex].unicodeScalars), 0, Array(path[pathIndex].unicodeScalars), 0) { return false }
            patternIndex += 1
            pathIndex += 1
        }
    }

    // Matches one name against one pattern segment of `*` (any run of characters) and `?` (one character), by Unicode scalars.
    private static func matchName(_ pattern: [Unicode.Scalar], _ patternIndex: Int, _ name: [Unicode.Scalar], _ nameIndex: Int) -> Bool {
        var patternIndex = patternIndex
        var nameIndex = nameIndex
        while patternIndex < pattern.count {
            let character = pattern[patternIndex]
            if character == "*" {
                for skip in nameIndex...name.count where matchName(pattern, patternIndex + 1, name, skip) { return true }
                return false
            }
            if nameIndex == name.count { return false }
            if character != "?" && character != name[nameIndex] { return false }
            patternIndex += 1
            nameIndex += 1
        }
        return nameIndex == name.count
    }

    // The files a pattern matches below the root, as normalized paths in scalar order; a pattern without wildcards names
    // one file, which must exist (a symbolic link must point to one). Directories and symbolic links that a wildcard would
    // reach are skipped.
    static func expand(_ root: String, _ pattern: String) -> [String] {
        let parts = segments(pattern)
        var found: [String] = []
        if parts.isEmpty { return found }
        guard let first = parts.firstIndex(where: hasWildcard) else {
            let relative = parts.joined(separator: "/")
            var isDirectory: ObjCBool = false
            if FileManager.default.fileExists(atPath: join(root, relative), isDirectory: &isDirectory) && !isDirectory.boolValue { found.append(relative) }
            return found
        }
        let prefix = first == 1 && parts[0].isEmpty ? "/" : parts[..<first].joined(separator: "/")
        let rest = Array(parts[first...])
        let directory = prefix.isEmpty ? root : join(root, prefix)
        var isDirectory: ObjCBool = false
        guard FileManager.default.fileExists(atPath: directory, isDirectory: &isDirectory), isDirectory.boolValue, !isLink(directory) else { return found }
        var relative: [String] = []
        walk(directory, prefix, rest, &relative, &found, rest.contains("**") ? Int.max : rest.count)
        return found.sorted(by: GesText.scalarLess)
    }

    private static func walk(_ directory: String, _ prefix: String, _ pattern: [String], _ relative: inout [String], _ found: inout [String], _ depth: Int) {
        guard let names = try? FileManager.default.contentsOfDirectory(atPath: directory) else { return }
        for name in names {
            let entry = (directory as NSString).appendingPathComponent(name)
            if isLink(entry) { continue }
            relative.append(name)
            var isDirectory: ObjCBool = false
            if FileManager.default.fileExists(atPath: entry, isDirectory: &isDirectory) && isDirectory.boolValue {
                if relative.count < depth && matchSegments(pattern, 0, relative, 0, prefix: true) { walk(entry, prefix, pattern, &relative, &found, depth) }
            } else if matchSegments(pattern, 0, relative, 0, prefix: false) {
                let path = relative.joined(separator: "/")
                found.append(prefix.isEmpty ? path : prefix.hasSuffix("/") ? prefix + path : prefix + "/" + path)
            }
            relative.removeLast()
        }
    }

    static func isLink(_ path: String) -> Bool {
        (try? FileManager.default.attributesOfItem(atPath: path)[.type] as? FileAttributeType) == .typeSymbolicLink
    }

    // An absolute path joined from a root and a normalized relative path.
    static func join(_ root: String, _ relative: String) -> String { relative == "." ? root : absolute(relative.hasPrefix("/") ? relative : root + "/" + relative) }

    // An absolute path in normal form: relative paths are taken against the current directory, `.` and `..` resolved
    // lexically.
    static func absolute(_ path: String) -> String {
        let full = path.hasPrefix("/") ? path : FileManager.default.currentDirectoryPath + "/" + path
        var parts: [String] = []
        for part in full.split(separator: "/") {
            let segment = String(part)
            if segment == "." { continue }
            if segment == ".." {
                if !parts.isEmpty { parts.removeLast() }
            } else {
                parts.append(segment)
            }
        }
        return "/" + parts.joined(separator: "/")
    }

    // The path of an absolute target relative to an absolute directory, with `/` separators: `.` for the directory itself.
    static func relative(_ directory: String, _ target: String) -> String {
        let from = absolute(directory).split(separator: "/").map(String.init)
        let to = absolute(target).split(separator: "/").map(String.init)
        var common = 0
        while common < from.count && common < to.count && same(from[common], to[common]) { common += 1 }
        let parts = Array(repeating: "..", count: from.count - common) + to[common...]
        return parts.isEmpty ? "." : parts.joined(separator: "/")
    }
}
