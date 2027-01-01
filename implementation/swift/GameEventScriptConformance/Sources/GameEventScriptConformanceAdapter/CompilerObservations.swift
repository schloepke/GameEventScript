// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptCompiler
import GameEventScriptRuntime

func nullable<T>(_ value: T?) -> Any { value.map { $0 as Any } ?? NSNull() }

func title(_ value: Any) -> String {
    let s = String(describing: value)
    return s.prefix(1).uppercased() + s.dropFirst()
}

enum CompilerObservations {
    static func compile(_ test: Input, programID: String? = nil, version: UInt64 = 0) throws -> GameEventScriptProgram {
        var findings: [GesDiagnostic] = []
        return try compile(test, programID: programID, version: version, findings: &findings)
    }

    // Also gives the findings of the validation, in report order.
    static func compile(_ test: Input, programID: String? = nil, version: UInt64 = 0, findings: inout [GesDiagnostic]) throws -> GameEventScriptProgram {
        if ForeignPrograms.inputs != nil { return try ForeignPrograms.read(test, group: programID) }
        let builder = GesProgramBuilder()
        if let handles = AdapterHandles.from(test) {
            try handles.configure(builder)
        } else if let schemas = test["schemas"] {
            if let texts = try Self.texts(schemas) {
                let sources = texts.enumerated().map { GesSchemaSource(name: "schemas-\($0.offset + 1).gess", text: $0.element) }
                builder.withSchemas(try GesSchemaSet(sources: sources), open: try Self.texts(test.required("open")))
            }
            builder.withImports(try Self.texts(test.required("imports")) ?? [])
        } else {
            try ConformanceEnvironment.configure(builder)
        }
        for source in test.values("sources") where programID == nil || source["program"]?.stringValue == programID {
            builder.addScript(try source.text("text"), sourceName: try source.text("name"))
        }
        var options = GesCompileOptions()
        options.debugInfo = []
        options.programVersion = version
        for item in test["compile"]?.values("debugInfo") ?? [] {
            switch item.stringValue {
            case "debugSymbols": options.debugInfo.insert(.symbols)
            case "sourceMap": options.debugInfo.insert(.sourceMap)
            case "sourceArchive": options.debugInfo.insert(.sourceArchive)
            default: throw ConformanceExecutionError.invalidInput("Unknown debug flag")
            }
        }
        if let compile = test["compile"] { builder.withMessageStrictness(try strictness(compile)) }
        let validation = builder.validate()
        findings = validation.diagnostics
        try requireEqualFindings(test, programID, validation)
        let program = try builder.compile(validation, options: options)
        return test["compile"]?["binaryRoundTrip"]?.boolValue == true ? try GameEventScriptProgram.read(program.encode()) : program
    }

    // A validation without the compiler finds the same in every case of the corpus.
    private static func requireEqualFindings(_ test: Input, _ programID: String?, _ expected: GesScriptValidation) throws {
        let validator = GesScriptValidator()
        if let handles = AdapterHandles.from(test) {
            try handles.configure(validator)
        } else if let schemas = test["schemas"] {
            if let texts = try Self.texts(schemas) {
                let sources = texts.enumerated().map { GesSchemaSource(name: "schemas-\($0.offset + 1).gess", text: $0.element) }
                validator.withSchemas(try GesSchemaSet(sources: sources), open: try Self.texts(test.required("open")))
            }
            validator.withImports(try Self.texts(test.required("imports")) ?? [])
        } else {
            try ConformanceEnvironment.configure(validator)
        }
        for source in test.values("sources") where programID == nil || source["program"]?.stringValue == programID {
            validator.addScript(try source.text("text"), sourceName: try source.text("name"))
        }
        if let compile = test["compile"] { validator.withMessageStrictness(try strictness(compile)) }
        let found = validator.validate()
        guard found.hasErrors == expected.hasErrors, found.diagnostics.map(content) == expected.diagnostics.map(content) else {
            throw ConformanceExecutionError.invalidInput("GesScriptValidator and GesProgramBuilder find different errors or warnings.")
        }
    }

    private static func content(_ finding: GesDiagnostic) -> String { "\(finding)" }

    // How a case judges its messages: `messages` of its compile options, or the default of the compiler.
    static func strictness(_ options: Input) throws -> GesMessageStrictness {
        guard let level = options["messages"] else { return .warn }
        switch level.stringValue {
        case "off": return .off
        case "warn": return .warn
        case "error": return .error
        default: throw ConformanceExecutionError.invalidInput("Unknown message strictness")
        }
    }

    // The texts of a list of the import setup, or nil without it.
    static func texts(_ value: Input) throws -> [String]? { value == .null ? nil : try Validation.strings(value) }

    static func diagnostic(_ value: GesDiagnostic) -> [String: Any] {
        [
            "phase": String(describing: value.phase), "code": value.code, "symbol": nullable(value.symbol),
            "symbolKind": value.symbolKind == .unknown ? NSNull() : String(describing: value.symbolKind) as Any,
            "sourceName": nullable(value.sourceLocation?.sourceName), "line": nullable(value.sourceLocation?.line), "column": nullable(value.sourceLocation?.column),
            "endLine": nullable(value.sourceLocation?.endLine), "endColumn": nullable(value.sourceLocation?.endColumn),
            "programName": nullable(value.programName), "handlerName": nullable(value.handlerName),
        ]
    }

    // A diagnostic of a failed compilation, which reports errors and warnings in one list.
    static func finding(_ value: GesDiagnostic) -> [String: Any] { diagnostic(value).merging(["severity": value.severity == .warning ? "warning" : "error"]) { $1 } }

    static func observe(_ kind: String, _ program: GameEventScriptProgram, warnings: [GesDiagnostic] = []) -> [String: Any] {
        let reported = warnings.map(diagnostic)
        if kind == "bytecodeSnapshot" { return ["status": "ok", "dump": program.dump(), "warnings": reported] }
        if kind == "compileError" { return ["status": "ok"] }
        if kind == "bytecode" {
            var counts: [String: Int] = [:]
            for instruction in program.code { counts[title(instruction.opcode), default: 0] += 1 }
            return ["status": "ok", "opcodes": counts, "warnings": reported]
        }
        var signatures: [String: [String]] = [:]
        var handlers: [[String: Any]] = []
        for bind in program.bindings where bind.kind == .messageHandler || bind.kind == .messageNameHandler {
            let name = program.stringConstants[Int(bind.name)]
            let parameters = bind.argumentNames.map { program.stringConstants[Int($0)] }
            let signature = try! GesMessageSignature(name: name, parameters: parameters).signatureId
            signatures[name, default: []].append(signature)
            handlers.append(["name": name, "signatureId": signature, "requiredRegisterCount": bind.requiredRegisterCount, "requiredCallStackDepth": bind.requiredCallStackDepth])
        }
        return [
            "status": "ok",
            "metadata": [
                "messageDefinitions": signatures.map { ["name": $0.key, "count": $0.value.count, "signatureIds": $0.value] as [String: Any] },
                "programResources": ["requiredRegisterCount": program.requiredRegisterCount, "requiredCallStackDepth": program.requiredCallStackDepth], "handlerResources": handlers,
            ],
            "warnings": reported,
        ]
    }
}
