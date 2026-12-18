// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Compiler) import GameEventScriptRuntime
import TerminalSupport

#if canImport(CommonCrypto)
    import CommonCrypto
#endif

// The state of incremental builds (specs/Build.md#incremental-builds): the key of each step's last successful run, kept as
// canonical JSON in .ges-build/state.json beside the build file. A state this version cannot read counts as empty.
final class BuildState {
    static let folderName = ".ges-build"

    // The lock file beside the state that serializes the records of builds running at the same time.
    static let lockName = "state.lock"

    private static let version = 1

    // The CLI as its keys name it: its version and an identity of its executable, computed once when a key first needs it, so
    // that a new version and a rebuilt CLI with the same version build every step again. Nil, so that every step runs, when
    // the executable cannot be read. Tests replace it; the CLI only reads it, from one thread.
    nonisolated(unsafe) static var tool: String? = identify()

    // The version and the SHA-256 of the executable, or on Linux the build ID its linker derived from its content: the
    // system's SHA-256 and the build ID keep Debug builds, whose Runtime digest is slow, from spending seconds on each build.
    private static func identify() -> String? {
        guard let path = executablePath() else { return nil }
        #if os(Linux)
            if let id = buildId(path) { return "ges \(ToolBuildInfo.version) (Swift) build " + hex(id) }
        #endif
        guard let data = FileManager.default.contents(atPath: path) else { return nil }
        #if canImport(CommonCrypto)
            var digest = [UInt8](repeating: 0, count: Int(CC_SHA256_DIGEST_LENGTH))
            data.withUnsafeBytes { _ = CC_SHA256($0.baseAddress, CC_LONG($0.count), &digest) }
            return "ges \(ToolBuildInfo.version) (Swift) " + hex(digest)
        #else
            return "ges \(ToolBuildInfo.version) (Swift) " + contentHash(Array(data))
        #endif
    }

    #if os(Linux)
        // The GNU build ID of an ELF64 executable, which the linker derives from its content; nil without one.
        static func buildId(_ path: String) -> [UInt8]? {
            guard let file = FileHandle(forReadingAtPath: path) else { return nil }
            defer { try? file.close() }

            func read(_ offset: UInt64, _ count: Int) -> [UInt8]? {
                guard (try? file.seek(toOffset: offset)) != nil, let data = try? file.read(upToCount: count), data.count == count else { return nil }
                return Array(data)
            }

            func word(_ bytes: [UInt8], _ at: Int, _ size: Int) -> Int {
                var value = 0
                for index in (0..<size).reversed() { value = value << 8 | Int(bytes[at + index]) }
                return value
            }

            // ELF64, little endian; the program header table and the note segments it lists.
            guard let header = read(0, 64), header[0..<6] == [0x7F, 0x45, 0x4C, 0x46, 2, 1] else { return nil }
            let entrySize = word(header, 0x36, 2)
            let count = word(header, 0x38, 2)
            guard entrySize >= 56, let table = read(UInt64(word(header, 0x20, 8)), entrySize * count) else { return nil }
            for index in 0..<count where word(table, index * entrySize, 4) == 4 {
                let size = word(table, index * entrySize + 32, 8)
                guard size <= 1 << 16, let notes = read(UInt64(word(table, index * entrySize + 8, 8)), size) else { continue }
                var at = 0
                while at + 12 <= size {
                    let nameSize = word(notes, at, 4)
                    let descriptorSize = word(notes, at + 4, 4)
                    let descriptor = at + 12 + ((nameSize + 3) & ~3)
                    guard descriptor + descriptorSize <= size else { break }
                    if word(notes, at + 8, 4) == 3, nameSize == 4, notes[at + 12..<at + 16] == [0x47, 0x4E, 0x55, 0], descriptorSize > 0 {
                        return Array(notes[descriptor..<descriptor + descriptorSize])
                    }
                    at = descriptor + ((descriptorSize + 3) & ~3)
                }
            }
            return nil
        }
    #endif

    // The path of the running executable.
    private static func executablePath() -> String? {
        #if canImport(Darwin)
            var size: UInt32 = 0
            _ = _NSGetExecutablePath(nil, &size)
            var buffer = [CChar](repeating: 0, count: Int(size) + 1)
            guard _NSGetExecutablePath(&buffer, &size) == 0 else { return nil }
            return buffer.withUnsafeBufferPointer { String(cString: $0.baseAddress!) }
        #elseif os(Linux)
            return "/proc/self/exe"
        #else
            return nil
        #endif
    }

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

    // Records a step's key, or forgets the step without one, and writes the state when it changed. Under the exclusive lock of
    // state.lock the state on disk is read again, the step's entry changed and the state replaced, so that builds of one build
    // file running at the same time keep each other's steps: the last writer wins per step.
    func record(_ step: String, _ key: String?) {
        if keys[step] == key { return }
        do {
            try FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
            // flock(LOCK_EX), as .NET locks the file for the C# CLI; another build holds it only while it merges and replaces
            // the state, so the wait is bounded (30 seconds). Closing the descriptor releases it.
            let gate = ges_build_lock(folder + "/" + Self.lockName)
            guard gate >= 0 else { throw CocoaError(.fileLocking) }
            defer { ges_build_unlock(gate) }
            if let stored = Self.load(folder) { keys = declaredOnly(stored) }
            keys[step] = key
            let ignore = folder + "/.gitignore"
            if !FileManager.default.fileExists(atPath: ignore) { try ToolFiles.write(Data("*\n".utf8), to: ignore) }
            try ToolFiles.write(Data(Self.json(keys).utf8), to: folder + "/state.json")
        } catch {
            keys[step] = key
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
    // never following links inside it. With follow, a symbolic link at the path itself counts as the file it points to, with
    // that file's content and permissions, and as missing when it points to nothing: an input the step reads through the link.
    // False when a file cannot be read.
    static func addFile(_ parts: inout [String], _ label: String, _ relative: String, _ path: String, follow: Bool = false) -> Bool {
        var path = path
        if BuildGlob.isLink(path) {
            if !follow {
                guard let target = try? FileManager.default.destinationOfSymbolicLink(atPath: path) else { return false }
                parts += [label, relative, "link", target]
                return true
            }
            let resolved = URL(fileURLWithPath: path).resolvingSymlinksInPath().path
            guard !BuildGlob.isLink(resolved), FileManager.default.fileExists(atPath: resolved) else {
                parts += [label, relative, "missing"]
                return true
            }
            path = resolved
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
