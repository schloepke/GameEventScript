// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Tool) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

extension Tool {
    private struct Mark {
        let line: Int
        let column: Int
        let length: Int
        let code: String
        let message: String
    }

    // `:show <file>` displays a GES source, GESA, GES document or GES schema file and marks its errors below the text, without
    // loading it; a document whose header names a built-in schema is checked against it. It takes documents as large as
    // a store file may be, whatever they are, since nothing here tells a state document from another one.
    func writeShow(_ path: String, color: Bool) throws {
        let text = try ToolFiles.source(path)
        let lower = path.lowercased()
        let language: GesSyntaxLanguage = lower.hasSuffix(".gesd") ? .gesd : lower.hasSuffix(".gess") ? .gess : lower.hasSuffix(".gesa") ? .gesa : .ges
        let highlighter = try RunHighlighting.whole(language)
        let result = highlighter.highlight(text)
        // Columns do not count a leading byte order mark.
        let lines = Self.lines(text.hasPrefix("\u{feff}") ? String(text.unicodeScalars.dropFirst()) : text)
        // Diagnostic offsets are UTF-16 code units (specs/SyntaxHighlighting.md).
        let units = Array(text.utf16)
        var marks: [Mark] = []
        for diagnostic in result.diagnostics {
            let (line, column) = Self.location(units, diagnostic.start)
            marks.append(Mark(line: line, column: column, length: max(1, Self.scalarCount(units, diagnostic.start, diagnostic.length)), code: diagnostic.code, message: diagnostic.message))
        }
        // A document read without error can still fail to construct an explicit form, or break the built-in schema that its
        // header names (specs/Build.md#built-in-schemas). A store file is no document that could be read alone.
        if language == .gesd && ToolStores.storeTypes(text) == nil {
            let header = ToolDocumentSchemas.header(text)
            var set: GesSchemaSet?
            if case .type(let name) = header { set = try ToolBuiltinSchemas.find(name)?.set }
            // Without its schema nobody knows the bare names of a document that names one, so they count only without another error.
            if set != nil || header == nil || marks.isEmpty {
                let validation = set?.validateDocument(text, parameters: nil, limits: .stores) ?? GesDocument.validate(text, limits: .stores)
                marks = validation.diagnostics.map { error in
                    let place = error.sourceLocation
                    let (line, column) = (place?.line ?? 1, place?.column ?? 1)
                    let length = place?.endLine == line ? max(1, place!.endColumn! - column) : 1
                    return Mark(line: line, column: column, length: length, code: error.code, message: error.message)
                }
            }
        }

        io.line(toError: true)
        let header = "// File: " + quoted(path)
        io.line(color ? RunHighlighting.paint(header, 90) : header, toError: true)
        let expandsTabs = io.errorTerminal && text.utf8.contains(9)
        let display = expandsTabs ? ToolTextDisplay.expandTabs(text) : text
        if color {
            // An expanded display is highlighted again with the same highlighter, so tabs never change its colors.
            let spans = expandsTabs ? highlighter.highlight(display).spans : result.spans
            io.write(try GesAnsiRenderer.render(display, spans: spans), toError: true)
        } else {
            io.write(display, toError: true)
        }
        if !text.isEmpty && text.utf8.last != 10 && text.utf8.last != 13 { io.line(toError: true) }
        for mark in marks {
            let report = "\(path)(\(mark.line),\(mark.column)): error \(mark.code): \(mark.message)"
            io.write((color ? RunHighlighting.paint(report, 31) : report) + "\n", toError: true)
            let source = mark.line <= lines.count ? lines[mark.line - 1] : ""
            io.line("  " + ToolTextDisplay.expandTabs(source), toError: true)
            // A range that continues on later lines is marked to the end of its first line, in display columns.
            let start = Self.displayColumn(source, mark.column - 1)
            let caret = String(repeating: "^", count: max(1, Self.displayColumn(source, mark.column - 1 + mark.length) - start))
            io.line("  " + String(repeating: " ", count: start) + (color ? RunHighlighting.paint(caret, 31) : caret), toError: true)
        }
        io.line(toError: true)
    }

    // The display column after the first `scalars` scalars of a line.
    private static func displayColumn(_ line: String, _ scalars: Int) -> Int {
        ToolTextDisplay.columns(String(String.UnicodeScalarView(line.unicodeScalars.prefix(scalars))))
    }

    private static func lines(_ text: String) -> [String] {
        var result: [String] = []
        var current = String.UnicodeScalarView()
        var previousCR = false
        for scalar in text.unicodeScalars {
            if scalar == "\n" && previousCR {
                previousCR = false
                continue
            }
            previousCR = scalar == "\r"
            if scalar == "\n" || scalar == "\r" {
                result.append(String(current))
                current = String.UnicodeScalarView()
            } else {
                current.append(scalar)
            }
        }
        result.append(String(current))
        return result
    }

    // The 1-based line and column of a UTF-16 offset, in Unicode scalars; CRLF is one line break and a leading byte
    // order mark is not counted, as in document errors.
    private static func location(_ units: [UInt16], _ offset: Int) -> (Int, Int) {
        var line = 1
        var column = 1
        var index = units.first == 0xFEFF ? 1 : 0
        while index < offset && index < units.count {
            let unit = units[index]
            if unit == 13 || unit == 10 {
                if unit == 13 && index + 1 < units.count && units[index + 1] == 10 { index += 1 }
                line += 1
                column = 1
            } else if !(0xDC00...0xDFFF).contains(unit) {
                column += 1
            }
            index += 1
        }
        return (line, column)
    }

    private static func scalarCount(_ units: [UInt16], _ start: Int, _ length: Int) -> Int {
        var count = 0
        var index = start
        while index < start + length && index < units.count {
            if !(0xDC00...0xDFFF).contains(units[index]) && units[index] != 13 && units[index] != 10 { count += 1 }
            index += 1
        }
        return count
    }
}
