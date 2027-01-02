// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptEditing

enum FormattingObservations {
    static func validate(_ input: Input) throws {
        try Validation.fields(input, ["language", "options", "texts"])
        _ = try options(input)
        _ = try Validation.strings(input.required("texts"))
    }

    static func run(_ input: Input) throws -> [String: Any] {
        let kind = try kind(input)
        let options = try options(input)
        return [
            "status": "ok",
            "results": try Validation.strings(input.required("texts")).map { text -> [String: Any] in
                let result = GesSourceFormatter.format(text, kind: kind, options: options)
                if let formatted = result.text { return ["text": formatted] }
                let places = GesTextLines(text)
                return [
                    "errors": result.errors.map { error -> [String: Any] in
                        let place = places.place(of: error.start)
                        return ["code": error.code, "line": place.line, "column": place.column]
                    }
                ]
            },
        ]
    }

    private static func kind(_ input: Input) throws -> GesSourceKind {
        switch try input.text("language") {
        case "ges": return .script
        case "gess": return .schema
        case "gesd": return .document
        default: throw ConformanceExecutionError.invalidInput("Unknown language")
        }
    }

    private static func options(_ input: Input) throws -> GesLayoutOptions {
        let given = try input.required("options")
        try Validation.fields(given, ["indentStyle", "indentSize", "maxLineLength", "endOfLine", "insertFinalNewline", "tabWidth"])
        let size = given["indentSize"]?.integerValue.map { Int($0) }
        var options = GesLayoutOptions.defaults(of: try kind(input))
        options.usesTabs = given["indentStyle"]?.stringValue == "tab"
        options.tabWidth = given["tabWidth"]?.integerValue.map { Int($0) } ?? size ?? options.tabWidth
        options.indentSize = size ?? options.indentSize
        options.maximumLineLength = given["maxLineLength"]?.integerValue.map { Int($0) }
        options.lineEnd = given["endOfLine"]?.stringValue == "crlf" ? "\r\n" : given["endOfLine"]?.stringValue == "cr" ? "\r" : "\n"
        options.endsWithLineBreak = given["insertFinalNewline"]?.boolValue != false
        return options
    }
}
