// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Compiler) import GameEventScriptRuntime

// The state of incremental builds (specs/Build.md#incremental-builds): the key of each step's last successful run, kept as
// canonical JSON in .ges-build/state.json beside the build file. A state this version cannot read counts as empty.
final class BuildState {
    static let folderName = ".ges-build"

    private static let version = 1

    // The CLI as its keys name it: a new version builds every step again.
    static let tool = "ges \(ToolBuildInfo.version) (Swift)"

    private let folder: String
    private let display: String
    private let io: ToolIO
    private let declared: [String]
    private var keys: [String: String] = [:]
    private var warned = false

    private init(folder: String, display: String, steps: [String], io: ToolIO) {
        self.folder = folder
        self.display = display
        self.declared = steps
        self.io = io
    }

    // Reads the state of a build file's directory, which must be in canonical form; the entries of steps the file does not
    // declare are dropped.
    static func read(_ directory: String, _ current: String, _ steps: [String], _ io: ToolIO) -> BuildState {
        let folder = BuildGlob.join(directory, folderName)
        let state = BuildState(folder: folder, display: BuildGlob.relative(current, folder + "/state.json"), steps: steps, io: io)
        state.keys = state.declaredOnly(load(folder) ?? [:])
        return state
    }

    // The keys of a state file in canonical form, or nil when it is missing, cannot be read or is in another form.
    private static func load(_ folder: String) -> [String: String]? {
        guard let data = FileManager.default.contents(atPath: folder + "/state.json"),
            let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
            let entries = root["steps"] as? [String: Any]
        else { return nil }
        var keys: [String: String] = [:]
        for (name, value) in entries {
            guard let key = value as? String, isDigest(key) else { return nil }
            keys[name] = key
        }
        return Array(json(keys).utf8) == Array(data) ? keys : nil
    }

    // The entries of the steps the build file declares.
    private func declaredOnly(_ keys: [String: String]) -> [String: String] {
        keys.filter { entry in declared.contains { BuildGlob.same($0, entry.key) } }
    }

    private static func isDigest(_ text: String) -> Bool {
        text.utf8.count == 64 && text.utf8.allSatisfy { (48...57).contains($0) || (97...102).contains($0) }
    }

    // Whether a step's last successful run had this key.
    func isCurrent(_ step: String, _ key: String?) -> Bool { key != nil && keys[step] == key }

    // Records a step's key, or forgets the step without one, and writes the state when it changed. The state on disk is read
    // again first, so that builds of one build file running at the same time keep each other's steps: the last writer wins per
    // step.
    func record(_ step: String, _ key: String?) {
        if keys[step] == key { return }
        if let stored = Self.load(folder) { keys = declaredOnly(stored) }
        keys[step] = key
        do {
            let ignore = folder + "/.gitignore"
            if !FileManager.default.fileExists(atPath: ignore) { try ToolFiles.write(Data("*\n".utf8), to: ignore) }
            try ToolFiles.write(Data(Self.json(keys).utf8), to: folder + "/state.json")
        } catch {
            if warned { return }
            warned = true
            io.line("warning cli.io: \(display) cannot be written; the steps it misses run again.", toError: true)
        }
    }

    // The canonical JSON: keys in ordinal order, no spaces, a final line break.
    private static func json(_ keys: [String: String]) -> String {
        let entries = sorted(Swift.Set(keys.keys)).map { "\"\(escape($0))\":\"\(keys[$0]!)\"" }
        return "{\"steps\":{" + entries.joined(separator: ",") + "},\"version\":\(version)}\n"
    }

    private static func escape(_ text: String) -> String {
        var escaped = ""
        for unit in text.unicodeScalars {
            if unit == "\"" || unit == "\\" {
                escaped += "\\" + String(unit)
            } else if unit.value < 0x20 {
                let hex = String(unit.value, radix: 16)
                escaped += "\\u" + String(repeating: "0", count: 4 - hex.count) + hex
            } else {
                escaped.unicodeScalars.append(unit)
            }
        }
        return escaped
    }

    // Paths in ordinal order of their UTF-16 code units, as C# sorts them.
    static func sorted(_ paths: Swift.Set<String>) -> [String] { paths.sorted { $0.utf16.lexicographicallyPrecedes($1.utf16) } }

    // A step's key: SHA-256 over its parts, each written as its UTF-8 length, `:`, the text and a line break.
    static func digest(_ parts: [String]) -> String {
        var text: [UInt8] = []
        for part in parts { text += Array("\(part.utf8.count):\(part)\n".utf8) }
        return hex(GesCompilerSupport.sha256(text))
    }

    // The SHA-256 of a file's bytes in hexadecimal.
    static func contentHash(_ bytes: [UInt8]) -> String { hex(GesCompilerSupport.sha256(bytes)) }

    private static func hex(_ bytes: [UInt8]) -> String {
        let digits = Array("0123456789abcdef".utf8)
        var text: [UInt8] = []
        for byte in bytes { text += [digits[Int(byte >> 4)], digits[Int(byte & 15)]] }
        return String(decoding: text, as: UTF8.self)
    }

    // Adds a file to a key as its path (relative to the build file), its content hash and its permissions, a symbolic link as
    // its target, a missing file as missing, and a directory as every entry below it in ordinal order but the state's folder,
    // never following links. False when a file cannot be read.
    static func addFile(_ parts: inout [String], _ label: String, _ relative: String, _ path: String) -> Bool {
        if BuildGlob.isLink(path) {
            guard let target = try? FileManager.default.destinationOfSymbolicLink(atPath: path) else { return false }
            parts += [label, relative, "link", target]
            return true
        }
        var isDirectory: ObjCBool = false
        guard FileManager.default.fileExists(atPath: path, isDirectory: &isDirectory) else {
            parts += [label, relative, "missing"]
            return true
        }
        if isDirectory.boolValue {
            guard let entries = try? FileManager.default.contentsOfDirectory(atPath: path) else { return false }
            for entry in sorted(Swift.Set(entries)) where entry != folderName {
                guard addFile(&parts, label, relative + "/" + entry, path + "/" + entry) else { return false }
            }
            return true
        }
        guard let data = FileManager.default.contents(atPath: path),
            let mode = (try? FileManager.default.attributesOfItem(atPath: path)[.posixPermissions] as? NSNumber)?.intValue
        else { return false }
        parts += [label, relative, hex(GesCompilerSupport.sha256(Array(data))), String(mode, radix: 8)]
        return true
    }
}
