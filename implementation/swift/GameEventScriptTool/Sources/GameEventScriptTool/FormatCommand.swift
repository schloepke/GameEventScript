// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptEditing
@_spi(Syntax) import GameEventScriptSyntax

extension Tool {
    func format(_ arguments: [String]) throws -> Int {
        var paths: [String] = []
        var chosen: [String: String] = [:]
        var (check, quiet, options) = (false, false, true)
        var index = 0
        while index < arguments.count {
            let argument = arguments[index]
            let key = argument.hasPrefix("--") && !argument.contains("_") ? argument.dropFirst(2).replacingOccurrences(of: "-", with: "_") : ""
            if options && argument == "--" {
                options = false
            } else if options && (argument == "--help" || argument == "-h") {
                io.line(ToolHelp.format)
                return 0
            } else if options && argument == "--check" {
                check = true
            } else if options && (argument == "-q" || argument == "--quiet") {
                quiet = true
            } else if options && EditorConfig.keys.contains(key) {
                guard index + 1 < arguments.count else { throw ToolError.usage("Specify a value after \(argument).") }
                index += 1
                guard EditorConfig.isValid(key, arguments[index]) else { throw ToolError.usage("'\(arguments[index])' is no value of \(argument).") }
                guard chosen.updateValue(arguments[index], forKey: key) == nil else { throw ToolError.usage("\(argument) is given twice.") }
            } else if options && argument.hasPrefix("-") {
                throw ToolError.usage("Unknown format option '\(argument)'.")
            } else {
                guard !argument.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { throw ToolError.usage("Paths must not be empty.") }
                paths.append(argument)
            }
            index += 1
        }
        if arguments.isEmpty {
            io.line(ToolHelp.format)
            return 2
        }

        guard !paths.isEmpty else { throw ToolError.usage("Specify a file or directory.") }
        var files: [(path: String, kind: GesSourceKind)] = []
        for path in paths {
            var isDirectory: ObjCBool = false
            if !FileManager.default.fileExists(atPath: path, isDirectory: &isDirectory) {
                io.line("\(path): error cli.io: There is no such file or directory.", toError: true)
                return 1
            }
            if isDirectory.boolValue {
                try Self.collect(path, &files)
            } else {
                guard let kind = Self.kind(of: path) else { throw ToolError.usage("'\(path)' is no .ges, .gess or .gesd file.") }
                files.append((path, kind))
            }
        }

        var (count, changed, failed) = (0, 0, 0)
        var seen = Set<[UInt8]>()
        for (path, kind) in files {
            let full = try ToolFiles.fullPath(path)
            guard seen.insert(Array(full.utf8)).inserted else { continue }
            count += 1
            do {
                let text = try ToolFiles.exactSource(path)
                guard let formatted = formatted(path, text, kind, try EditorConfig.options(of: path, kind: kind, chosen: chosen)) else {
                    failed += 1
                    continue
                }
                if scalarEqual(formatted, text) { continue }
                changed += 1
                if check {
                    io.line("Not formatted: \(path)")
                } else {
                    try ToolFiles.replace(Data(formatted.utf8), at: full)
                    if !quiet { io.line("Formatted \(path).") }
                }
            } catch ToolError.encoding {
                io.report(ToolError.encoding(path))
                failed += 1
            } catch {
                io.line("\(path): error cli.io: \(error.localizedDescription)", toError: true)
                failed += 1
            }
        }

        if !quiet { io.line("\(count) \(count == 1 ? "file" : "files"), \(changed) \(check ? "not formatted" : "changed")\(failed > 0 ? ", \(failed) with errors" : "").") }
        return failed > 0 || check && changed > 0 ? 1 : 0
    }

    // The formatted text of a file, or nil after reporting the errors for which it stays as it is.
    func formatted(_ path: String, _ text: String, _ kind: GesSourceKind, _ options: GesLayoutOptions) -> String? {
        let result = GesSourceFormatter.format(text, kind: kind, options: options)
        if !result.errors.isEmpty {
            let places = GesTextLines(text)
            for error in result.errors {
                let place = places.place(of: error.start)
                io.line("\(path)(\(place.line),\(place.column)): error \(error.code): \(error.message)", toError: true)
            }
        }
        return result.text
    }

    private static func kind(of path: String) -> GesSourceKind? {
        let name = path.split(separator: "/", omittingEmptySubsequences: false).last ?? ""
        switch name.lastIndex(of: ".").map({ name[$0...].lowercased() }) {
        case ".ges": return .script
        case ".gess": return .schema
        case ".gesd": return .document
        default: return nil
        }
    }

    // The files of a directory in the order of their names, each folder behind the files beside it.
    private static func collect(_ directory: String, _ files: inout [(path: String, kind: GesSourceKind)]) throws {
        let names = try FileManager.default.contentsOfDirectory(atPath: directory).sorted(by: GesText.scalarLess)
        var folders: [String] = []
        for name in names where !name.hasPrefix(".") {
            let entry = directory.hasSuffix("/") ? directory + name : directory + "/" + name
            var isDirectory: ObjCBool = false
            guard !BuildGlob.isLink(entry), FileManager.default.fileExists(atPath: entry, isDirectory: &isDirectory) else { continue }
            if isDirectory.boolValue { folders.append(entry) } else if let kind = kind(of: name) { files.append((entry, kind)) }
        }
        for folder in folders { try collect(folder, &files) }
    }
}
