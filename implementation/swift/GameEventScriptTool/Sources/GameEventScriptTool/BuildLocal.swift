// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Syntax) import GameEventScriptSyntax

// The per-machine file build.local.gesd beside a build file (specs/Build.md#variables): a document `:Schema(:GesBuild_Local)`
// whose `variables` Map gives declared variables a Text value on this machine. Projects keep it out of version control.
final class BuildLocal {
    static let fileName = "build.local.gesd"

    private let display: String
    private let bytes: [UInt8]
    private var names: [(name: String, offset: Int)] = []
    private var diagnostics: [BuildFile.Diagnostic] = []
    // The value of each variable the file gives.
    private(set) var values: [String: String] = [:]

    private init(display: String, text: String) {
        self.display = display
        bytes = Array(text.utf8)
    }

    // Reads the file of a build file's directory, or none when it does not exist; nil after printing a reading or document
    // error.
    static func read(_ directory: String, _ current: String, _ io: ToolIO) throws -> BuildLocal? {
        let path = BuildGlob.join(directory, fileName)
        let display = BuildGlob.relative(current, path)
        var isDirectory: ObjCBool = false
        guard FileManager.default.fileExists(atPath: path, isDirectory: &isDirectory), !isDirectory.boolValue else { return BuildLocal(display: display, text: "") }
        let data = try Data(contentsOf: URL(fileURLWithPath: path))
        guard let text = String(data: data, encoding: .utf8) else {
            io.line("\(display): error cli.invalidEncoding: Expected valid UTF-8.", toError: true)
            return nil
        }
        if case .type(let name) = ToolDocumentSchemas.header(text), BuildGlob.same(name, "GesBuild_Local") {
            guard try ToolDocumentSchemas.builtin().check(display, text, .type(name), .default, io) else { return nil }
        } else {
            do {
                _ = try Build.GesBuild_Local(document: text)
            } catch {
                io.line("\(display)(\(error.line),\(error.column)): error \(error.code): \(error.message)", toError: true)
                return nil
            }
        }

        let local = BuildLocal(display: display, text: text)
        let root = BuildFile.Located(node: GesDocumentReader.read(text, names: true).root, offset: 0)
        if case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = BuildFile.field(root, "variables").node {
            for (index, name) in keys.enumerated() {
                local.names.append((name, keyOffsets[index]))
                if case .text(let value) = values[index] {
                    local.values[name] = value
                } else {
                    local.diagnostics.append(
                        BuildFile.Diagnostic(offset: valueOffsets[index], code: "build.variableType", message: "The variable '\(name)' takes a Text; write its value in quotes.")
                    )
                }
            }
        }
        return local
    }

    // Prints the names the build file declares no variable for and the values that are no Text, in file order; whether there
    // were any.
    func report(_ file: BuildFile, _ io: ToolIO) -> Bool {
        var all = diagnostics
        for (name, offset) in names where file.findVariable(name) == nil || BuildFile.builtinVariables.contains(name) {
            all.append(BuildFile.Diagnostic(offset: offset, code: "build.unknownVariable", message: "The build file declares no variable '\(name)'."))
        }
        for diagnostic in all.enumerated().sorted(by: { ($0.element.offset, $0.offset) < ($1.element.offset, $1.offset) }).map(\.element) {
            let (line, column) = GesDocumentSyntax.location(bytes, diagnostic.offset)
            io.line("\(display)(\(line),\(column)): error \(diagnostic.code): \(diagnostic.message)", toError: true)
        }
        return !all.isEmpty
    }
}
