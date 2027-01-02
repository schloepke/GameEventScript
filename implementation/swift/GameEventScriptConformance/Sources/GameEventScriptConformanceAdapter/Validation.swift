// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation

enum Validation {
    static func require(_ condition: Bool) throws {
        if !condition { throw ConformanceExecutionError.invalidInput("Invalid adapter request") }
    }

    static func fields(_ input: Input, _ names: [String], optional: [String] = []) throws {
        guard let entries = input.objectValue else { throw ConformanceExecutionError.invalidInput("Expected object") }
        let keys = Set(entries.map(\.key))
        try require(Set(names).isSubset(of: keys) && keys.isSubset(of: Set(names + optional)))
    }

    static func array(_ input: Input) throws -> [Input] {
        guard let value = input.arrayValue else { throw ConformanceExecutionError.invalidInput("Expected array") }
        return value
    }

    static func strings(_ input: Input) throws -> [String] {
        try array(input).map { value in
            guard let text = value.stringValue else { throw ConformanceExecutionError.invalidInput("Expected text") }
            return text
        }
    }

    static func batch(_ input: Input, measuring: Bool) throws {
        try fields(input, ["formatVersion", "requestDigest", "cases"])
        let digest = try input.text("requestDigest")
        try require(input["formatVersion"]?.integerValue == 1 && digest.utf8.count == 64 && digest.utf8.allSatisfy { (48...57).contains($0) || (65...70).contains($0) || (97...102).contains($0) })
        let cases = try array(input.required("cases"))
        try require((1...10000).contains(cases.count))
        var ids = Set<String>()
        for test in cases {
            let id = try test.text("id")
            try require(!id.isEmpty && ids.insert(id).inserted)
            let kind = try test.text("kind")
            try require((kinds.contains(kind) || kind == "editing") && (!measuring || kind == "scriptApi"))
            var fields = ["id", "kind", "sources", "compile", "requires"]
            // A handle setup is optional for compiler, loading and script cases.
            if let store = test["handles"] {
                try require(["scriptApi", "loadError", "compileError", "compileMetadata", "bytecode", "bytecodeSnapshot", "functionApi"].contains(kind))
                try AdapterHandles.validate(store)
                fields.append("handles")
            }
            // The schemas of the compiler, its standard imports and what is open come together.
            if let schemas = test["schemas"] {
                try require(["scriptApi", "loadError", "compileError", "compileMetadata", "bytecode", "bytecodeSnapshot", "functionApi", "editing"].contains(kind))
                if schemas != .null { _ = try strings(schemas) }
                if try test.required("open") != .null { _ = try strings(test.required("open")) }
                _ = try strings(test.required("imports"))
                fields += ["schemas", "imports", "open"]
            }
            if ["loadError", "messageApi", "valueApi", "documentApi", "schemaApi", "networkApi", "functionApi", "editing", "formatting"].contains(kind) { fields.append("api") }
            if kind == "scriptApi" { fields.append("runtime") }
            if kind == "programBinary" { fields.append("binary") }
            if measuring { fields.append("measurement") }
            try self.fields(test, fields)
            var programs = Set<String>()
            for source in try array(test.required("sources")) {
                try self.fields(source, ["name", "program", "text"])
                try require(source["text"]?.stringValue != nil && source["name"]?.stringValue?.isEmpty == false && source["program"]?.stringValue?.isEmpty == false)
                programs.insert(try source.text("program"))
            }
            try require(kind == "scriptApi" || programs.count <= 1)
            let options = try test.required("compile")
            try self.fields(options, ["debugInfo", "binaryRoundTrip"], optional: ["messages"])
            _ = try CompilerObservations.strictness(options)
            try require(options["binaryRoundTrip"]?.boolValue != nil)
            let debug = try strings(options.required("debugInfo"))
            try require(Set(debug).count == debug.count && Set(debug).isSubset(of: ["debugSymbols", "sourceMap", "sourceArchive"]))
            let requires = try test.required("requires")
            try self.fields(requires, ["core", "optional"])
            for category in ["core", "optional"] { try require(Set(strings(requires.required(category))).isSubset(of: Set(capabilities + ["editing"]))) }
            if kind == "scriptApi" { try runtime(test.required("runtime"), programs: programs) }
            if kind == "programBinary" {
                let binary = try test.required("binary")
                try self.fields(binary, ["data", "includeDump", "compareCompiledRuntime", "programVersion", "runtime"])
                try require(Data(base64Encoded: binary.text("data")) != nil && binary["includeDump"]?.boolValue != nil && binary["compareCompiledRuntime"]?.boolValue != nil)
                try require(UInt64(binary.text("programVersion")) != nil && options["binaryRoundTrip"]?.boolValue == false)
                if binary["runtime"] != .null { try runtime(binary.required("runtime"), programs: ["main"]) }
            }
            if let api = test["api"] {
                switch kind {
                case "loadError":
                    try self.fields(api, ["limits", "externalTypeRegistry"])
                    try limits(api.required("limits"))
                    try require(["environment", "absent", "mismatch"].contains(api.text("externalTypeRegistry")))
                case "schemaApi":
                    try self.fields(
                        api,
                        [
                            "sources", "root", "parameters", "bind", "encode", "encodeExternal", "baselineExternal", "externalFields", "failingField", "baselineFailingField", "failingCode", "encodeBuffer", "baseline", "decode", "decodeLimit", "key",
                            "complete",
                            "dump", "dumpBaseline",
                            "deltaEncode",
                            "deltaDecode", "describe", "extensions", "importSets", "modules", "checkExtensions", "externals", "checkExternalTypes", "checkImportSets", "checkMessages", "document", "readDocument", "network", "handle",
                            "contentHash",
                            "changeBase",
                            "store", "visible", "leases", "ids",
                        ]
                    )
                    if api["contentHash"] != nil && api["contentHash"] != .null { try value(api.required("contentHash")) }
                    if let base = api["changeBase"], base != .null {
                        try Self.fields(base, ["state", "path"])
                        try value(base.required("state"))
                    }
                    if let ids = api["ids"], ids != .null {
                        try Self.fields(ids, ["values", "texts"])
                        for raw in try array(ids.required("values")) { try value(raw) }
                        _ = try strings(ids.required("texts"))
                    }
                    if let checks = api["checkExtensions"], checks != .null {
                        for check in try array(checks) {
                            try Self.fields(check, ["resolves", "lists", "behind", "namespaces"])
                            for key in ["resolves", "lists"] where check[key] != .null { for signature in try strings(check.required(key)) { _ = try SchemaApiObservations.reference(signature) } }
                            _ = try strings(check.required("behind"))
                            _ = try strings(check.required("namespaces"))
                        }
                    }
                    if let checks = api["checkExternalTypes"], checks != .null {
                        for check in try array(checks) {
                            try Self.fields(check, ["registry", "lists", "unresolved", "hidden", "behind", "types"])
                            for definition in try array(check.required("registry")) { _ = try SchemaApiObservations.definition(definition) }
                            for key in ["unresolved", "hidden", "types"] { _ = try strings(check.required(key)) }
                        }
                    }
                    if let messages = api["checkMessages"], messages != .null { for message in try array(messages) { try value(message) } }
                    if let leases = api["leases"], leases != .null { try LeaseObservations.validate(leases) }
                    if let visible = api["visible"], visible != .null {
                        try Self.fields(visible, ["store", "state", "self", "party"])
                        try value(visible.required("state"))
                        try value(visible.required("self"))
                        if visible["party"] != .null { try value(visible.required("party")) }
                    }
                case "networkApi":
                    try require(try array(test.required("sources")).isEmpty)
                    try NetworkApiObservations.validate(api)
                case "functionApi": try FunctionApiObservations.validate(api)
                case "formatting": try FormattingObservations.validate(api)
                case "editing": try self.fields(api, ["documents", "questions"])
                case "documentApi":
                    if api["text"] != nil {
                        try self.fields(api, ["text", "print"], optional: ["onlyPrinted"])
                        try require(api["onlyPrinted"] == nil || api["onlyPrinted"]?.boolValue == true && api["print"] != .null)
                        _ = try api.text("text")
                    } else {
                        try self.fields(api, ["value", "schema", "print"])
                        try value(api.required("value"))
                        if api["schema"] != .null { _ = try DocumentApiObservations.schema(api.required("schema")) }
                        try require(api["print"] != .null)
                    }
                    if let print = api["print"], print != .null { _ = try DocumentApiObservations.format(print) }
                case "valueApi" where api["literal"] != nil:
                    try self.fields(api, ["literal"])
                    let literal = try api.required("literal")
                    try self.fields(literal, ["text", "mode"])
                    _ = try literal.text("text")
                    try require(["lenient", "strict"].contains(try literal.text("mode")))
                case "valueApi" where api["access"] != nil:
                    try self.fields(api, ["access"])
                    let access = try api.required("access")
                    try self.fields(access, ["value", "external", "fromEntries", "members", "readFields", "materialize", "toJson", "toMessageJson"])
                    try require(access["fromEntries"]?.boolValue != nil && access["toJson"]?.boolValue != nil && access["toMessageJson"]?.boolValue != nil && (access["external"] == .null) != (access["value"] == .null))
                    if let probe = access["external"], probe != .null { try require(["counting", "typed", "failing", "faulting", "ordered", "sparse"].contains(probe.stringValue ?? "")) }
                    if access["value"] != .null { try value(access.required("value")) }
                    for path in access.values("members") { try require(path.arrayValue?.allSatisfy { $0.stringValue != nil } == true) }
                case "valueApi" where api["trimText"] != nil:
                    try self.fields(api, ["trimText"])
                    _ = try strings(api.required("trimText"))
                case "valueApi":
                    try self.fields(api, ["value", "equalTo", "notEqualTo", "mutateSourceAfterCreate"])
                    try require(api["mutateSourceAfterCreate"]?.boolValue != nil)
                    for key in ["value", "equalTo", "notEqualTo"] where api[key] != .null { try value(api.required(key)) }
                default:
                    try self.fields(api, ["signature", "message"], optional: ["compareSignature", "compareMessage", "compareHandler", "createArguments", "json", "roundTripJson", "includeNormalized", "derive"])
                    for key in ["signature", "compareSignature", "compareHandler"] {
                        if let sig = api[key] {
                            try self.fields(sig, ["name", "parameters"])
                            _ = try strings(sig.required("parameters"))
                            try require(sig["name"]?.stringValue != nil)
                        }
                    }
                    for key in ["message", "compareMessage"] { if let msg = api[key] { try message(msg, allowObject: true) } }
                    if let arguments = api["createArguments"] { for v in try array(arguments) { try value(v) } }
                    if let derive = api["derive"] {
                        try self.fields(derive, [], optional: ["tags", "leading", "arguments"])
                        if let tags = derive["tags"] { _ = try strings(tags) }
                        try require(derive["leading"] == nil || derive["arguments"] == nil)
                        try require(derive["leading"] != nil || derive["arguments"] != nil || derive["tags"] != nil)
                        if let leading = derive["leading"] {
                            try self.fields(leading, ["name", "value"])
                            try require(leading["name"]?.stringValue != nil)
                            try value(leading.required("value"))
                        }
                        if let arguments = derive["arguments"] { for v in try array(arguments) { try value(v) } }
                    }
                    for key in ["roundTripJson", "includeNormalized"] { if let flag = api[key] { try require(flag.boolValue != nil) } }
                    if let json = api["json"] { try require(json.stringValue != nil) }
                }
            }
            if measuring {
                let scenario = try test.required("runtime")
                try require(programs.count == 1 && scenario["hostCount"]?.integerValue == 1)
                try require(scenario.values("nativeHandlers").isEmpty && scenario.values("deferredPrograms").isEmpty && scenario["stepActions"]?.objectValue?.isEmpty == true)
                try require(scenario["initializationPump"]?.stringValue == "completion" && scenario["publishSink"]?.stringValue != "throw")
                try require(!scenario.values("steps").isEmpty && scenario.values("steps").allSatisfy { ["completion", "frames"].contains($0["pump"]?.stringValue ?? "") })
                let measurement = try test.required("measurement")
                try self.fields(measurement, ["profile", "iterations", "warmupIterations", "compileWarmupIterations", "observeRuntime", "metrics"])
                try require(measurement["profile"]?.stringValue == SwiftPerformanceProvider.profile && measurement["observeRuntime"]?.boolValue != nil)
                try require((1...Int(UInt32.max)).contains(measurement["iterations"]?.integerValue ?? 0))
                for field in ["warmupIterations", "compileWarmupIterations"] { try require((0...Int(UInt32.max)).contains(measurement[field]?.integerValue ?? -1)) }
                let metrics = try array(measurement.required("metrics"))
                try require(!metrics.isEmpty)
                var metricIDs = Set<String>()
                for metric in metrics {
                    try self.fields(metric, ["id", "unit"])
                    let id = try metric.text("id")
                    let expectedUnit: String
                    switch id {
                    case "compile.elapsed", "program-load.elapsed", "run.elapsed": expectedUnit = "ms"
                    case "compile.allocated", "program-load.allocated", "run.allocated": expectedUnit = "B"
                    case "run.per-invoke-elapsed": expectedUnit = "ms/iteration"
                    case "run.per-invoke-allocated": expectedUnit = "B/iteration"
                    case "run.allocations": expectedUnit = "count"
                    default: throw ConformanceExecutionError.invalidInput("Unknown metric")
                    }
                    try require(metricIDs.insert(id).inserted && metric["unit"]?.stringValue == expectedUnit)
                }
            }
        }
    }

    static func limits(_ input: Input) throws {
        let allowed = [
            "maxProcessedMessagesPerRun", "maxQueuedMessages", "maxExecutionSteps", "maxRegisterValues", "maxLoopIterations", "maxCallDepth", "maxRandomScopeDepth", "maxRangeItems", "maxGeneratedCollectionItems", "maxValueDepth", "maxDiceCount",
            "maxDiceSides", "maxNamedTimers", "maxPendingTransactions", "maxTransactionLog", "maxIdempotencyKeys", "maxIdempotencyKeysPerParty", "idempotencyWindowMicroseconds",
            "maxCompensationImages",
        ]
        try fields(input, [], optional: allowed)
        for entry in input.objectValue! {
            // A maxCompensationImages of 0 disables its bound.
            try require(((entry.key == "maxCompensationImages" ? 0 : 1)...Int(Int32.max)).contains(entry.value.integerValue ?? -1))
            if entry.key == "maxRandomScopeDepth" { try require(entry.value.integerValue! <= 65535) }
        }
    }

    static func runtime(_ input: Input, programs: Set<String>) throws {
        try fields(input, ["limits", "steps", "random", "hostCount", "nativeHandlers", "deferredPrograms", "stepActions", "initializationPump", "publishSink"])
        try limits(input.required("limits"))
        try require((1...256).contains(input["hostCount"]?.integerValue ?? 0))
        try require(["accept", "absent", "reject", "throw"].contains(input.text("publishSink")))
        try require(["start", "completion"].contains(input.text("initializationPump")))
        let deferred = try strings(input.required("deferredPrograms"))
        try require(Set(deferred).isSubset(of: programs) && Set(deferred).count == deferred.count)
        var handlers = Set<String>()
        for handler in try array(input.required("nativeHandlers")) {
            try fields(handler, ["id", "message", "parameters", "messageName", "priority", "initiallySubscribed", "throw", "faultCode", "faultContext", "emit", "actions", "leakRandomScope", "matchingTags", "withoutTags"])
            try require(handlers.insert(handler.text("id")).inserted)
            _ = try strings(handler.required("parameters"))
            try require(handler["message"]?.stringValue != nil && handler["priority"]?.integerValue.map { (Int(Int32.min)...Int(Int32.max)).contains($0) } == true)
            try require(handler["faultCode"] == .null || handler["faultCode"]?.stringValue != nil)
            let context = try handler.required("faultContext")
            try fields(context, ["programName", "handlerName"])
            for key in ["programName", "handlerName"] { try require(context[key] == .null || context[key]?.stringValue != nil) }
            for key in ["messageName", "initiallySubscribed", "throw", "leakRandomScope"] { try require(handler[key]?.boolValue != nil) }
            for key in ["matchingTags", "withoutTags"] { _ = try strings(handler.required(key)) }
            for emit in try array(handler.required("emit")) {
                try fields(emit, ["message", "forwardArguments"])
                try require(emit["forwardArguments"]?.boolValue != nil)
                try message(emit.required("message"))
            }
        }
        var steps = Set<String>()
        for step in try array(input.required("steps")) {
            try fields(step, ["id", "input", "pump", "budget", "route"])
            let route = try step.required("route")
            if route != .null {
                try fields(route, ["source", "route", "latest"])
                try require(route["source"]?.integerValue != nil && route["route"]?.integerValue != nil && route["latest"]?.boolValue != nil)
            }
            try require(steps.insert(step.text("id")).inserted)
            let pump = try step.text("pump")
            try require(["completion", "enqueue", "frame", "frames"].contains(pump))
            if ["frame", "frames"].contains(pump) { try require((step["budget"]?.integerValue ?? 0) > 0) } else { try require(step["budget"] == .null) }
            try message(step.required("input"))
        }

        func actions(_ values: [Input]) throws {
            for action in values {
                try fields(action, ["operation", "target"])
                if try action.text("operation") == "reportChanges" {
                    try AdapterHandles.validateReport(action.required("target"))
                    continue
                }
                if try action.text("operation") == "acceptSubscription" {
                    try AdapterHandles.validateAccept(action.required("target"))
                    continue
                }
                let operation = try action.text("operation")
                if operation == "submitChangeRequest" || operation == "checkChangeRequest" {
                    try AdapterChanges.validateSubmit(action.required("target"))
                    continue
                }
                if operation == "lease" {
                    try fields(action.required("target"), ["action", "target"])
                    continue
                }
                if operation == "answerChangeRequest" {
                    try AdapterChanges.validateAnswer(action.required("target"))
                    continue
                }
                if operation == "receiveChangeAnswer" {
                    try AdapterChanges.validateReceive(action.required("target"))
                    continue
                }
                if operation == "compensateChangeRequest" {
                    try AdapterChanges.validateCompensate(action.required("target"))
                    continue
                }
                if operation == "receiveCompensationAnswer" {
                    try AdapterChanges.validateReceiveCompensation(action.required("target"))
                    continue
                }
                if operation == "callFunction" {
                    let target = try action.required("target")
                    try fields(target, ["program", "name", "labels", "args", "stepLimit", "callLimit", "seed", "steps"])
                    try require(programs.contains(target.text("program")) && !(try target.text("name")).isEmpty)
                    continue
                }
                if operation == "wantsMessage" {
                    // The message Wants asks about: its name and its tags as given.
                    let target = try action.required("target")
                    try fields(target, ["name", "tags"])
                    try require(!(try target.text("name")).isEmpty)
                    _ = try strings(target.required("tags"))
                    continue
                }
                if operation == "setStoreDocumentLimits" {
                    try require(SchemaApiObservations.documentLimits(action.required("target")) != nil)
                    continue
                }
                if operation == "loadStores" || operation == "printStores" || operation == "measureDocument" {
                    // A store load or a measurement names its document or the printed text; the store actions may name distinct types.
                    let target = try action.required("target")
                    if operation == "printStores" {
                        try fields(target, [], optional: ["types", "blocks", "committed"])
                        try require(target["committed"] == nil || target["committed"]?.boolValue == true && target["types"] == nil && target["blocks"] == nil)
                        try require(target["blocks"] == nil || target["blocks"]?.boolValue == true)
                    } else if target["printed"] != nil {
                        try fields(target, ["printed"], optional: ["types"])
                        try require(target["printed"]?.boolValue == true)
                    } else {
                        try fields(target, ["document"], optional: ["types"])
                        _ = try target.text("document")
                    }
                    if let types = target["types"] {
                        let names = try strings(types)
                        try require(!names.contains("") && Set(names.map { Array($0.unicodeScalars) }).count == names.count)
                    }
                    continue
                }
                let target = try action.text("target")
                switch try action.text("operation") {
                case "advanceMicroseconds", "setStorageLimit": try require(Int64(target).map { $0 >= 0 } == true)
                case "loadProgram": try require(deferred.contains(target))
                case "detachProgram": try require(programs.contains(target))
                case "subscribeHandler", "unsubscribeHandler": try require(handlers.contains(target))
                case "resetHost", "startHost", "handlerRevisionChanged": try require(target == "host")
                default: try require(false)
                }
            }
        }

        try fields(input.required("stepActions"), [], optional: Array(steps))
        for group in input["stepActions"]!.objectValue! { try actions(array(group.value)) }
        for handler in input.values("nativeHandlers") { try actions(array(handler.required("actions"))) }
        let random = try input.required("random")
        try fields(random, [], optional: ["seed", "sequence", "entropy"])
        try require(random.objectValue!.count == 1)
        if let seed = random["seed"] { try require(Int64(seed.stringValue ?? "") != nil) }
        if let sequence = random["sequence"] {
            let values = try strings(sequence)
            try require(!values.isEmpty)
            for value in values { try require(RuntimeValues.parseNumber(value).isFinite) }
        }
        if let entropy = random["entropy"] {
            let text = entropy.stringValue ?? ""
            try require(!text.isEmpty && text.count % 2 == 0 && text.utf8.allSatisfy { (48...57).contains($0) || (65...70).contains($0) })
        }
    }

    static func message(_ input: Input, allowObject: Bool = false) throws {
        try fields(input, ["name", "args", "tags"])
        try require(input["name"]?.stringValue != nil)
        _ = try strings(input.required("tags"))
        if allowObject, let args = input["args"]?.objectValue {
            for item in args { try value(item.value) }
            return
        }
        for arg in try array(input.required("args")) {
            try fields(arg, ["name", "value"])
            try require(arg["name"]?.stringValue != nil)
            try value(arg.required("value"))
        }
    }

    static func value(_ input: Input) throws {
        let type = try input.text("type")
        switch type {
        case ":Nothing": try fields(input, ["type"])
        case ":Failure":
            try fields(input, ["type", "tag"], optional: ["details"])
            _ = try input.text("tag")
            if let details = input["details"] { try value(details) }
        case ":List":
            try fields(input, ["type", "items"])
            for item in try array(input.required("items")) { try value(item) }
        case ":Map": fallthrough
        default:
            if input["entries"] != nil {
                try require(type.first == ":" && type.dropFirst().first?.isUppercase == true)
                if type != ":Map", let form = input["form"]?.stringValue {
                    // A lazy or external Record form (specs/Conformance/MarkdownFormat.md#portable-message-and-value-shape).
                    try require(form == "lazy" || form == "external")
                    try fields(input, ["type", "entries", "form"], optional: form == "lazy" ? ["absent"] : [])
                    for name in try input["absent"].map(array) ?? [] { try require(name.stringValue != nil) }
                } else {
                    try fields(input, ["type", "entries"])
                }
                for entry in try array(input.required("entries")) {
                    if type == ":Map" && entry["handle"] != nil {
                        try fields(entry, ["handle", "value"])
                        try RuntimeValues.checkHandle(entry.text("handle"))
                        try value(entry.required("value"))
                        continue
                    }
                    try fields(entry, ["key", "value"])
                    try require(entry["key"]?.stringValue != nil)
                    try value(entry.required("value"))
                }
            } else if type == ":Handle" {
                try fields(input, ["type", "value"])
                try RuntimeValues.checkHandle(input.text("value"))
            } else if type == ":Type" || type == ":HandlerSet" || type == ":Handler" || [":Instant", ":DateTime", ":Date", ":Time", ":YearWeek", ":YearMonth", ":Duration"].contains(type) {
                try fields(input, ["type", "value"])
                _ = try RuntimeValues.decode(input)
            } else if type == ":Message" {
                try fields(input, ["type", "message"])
                try message(input.required("message"))
            } else if type == ":Disc" {
                try fields(input, ["type", "center", "radius"], optional: ["unit"])
                let center = try input.required("center")
                try fields(center, ["type", "x", "y", "z"])
                try require(center["type"]?.stringValue == ":Point")
                for key in ["x", "y", "z"] { _ = try RuntimeValues.parseNumber(center.text(key)) }
                _ = try RuntimeValues.parseNumber(input.text("radius"))
            } else if type == ":Box" || type == ":Poly" {
                try fields(input, type == ":Box" ? ["type", "lower", "upper"] : ["type", "points"], optional: ["unit"])
                let points = type == ":Box" ? [try input.required("lower"), try input.required("upper")] : try array(input.required("points"))
                for point in points {
                    try fields(point, ["type", "x", "y", "z"])
                    try require(point["type"]?.stringValue == ":Point")
                    for key in ["x", "y", "z"] { _ = try RuntimeValues.parseNumber(point.text(key)) }
                }
            } else if [":Vector", ":Point"].contains(type) {
                try fields(input, ["type", "x", "y", "z"], optional: ["unit"])
                for key in ["x", "y", "z"] { _ = try RuntimeValues.parseNumber(input.text(key)) }
            } else if [":Range.int64", ":Range.binary64"].contains(type) {
                try fields(input, ["type", "from", "to", "step"])
                _ = try RuntimeValues.decode(input)
            } else if type == ":Bytes" {
                try fields(input, ["type", "value"])
                _ = try RuntimeValues.decode(input)
            } else if type == ":Dice" {
                try fields(input, ["type", "rolls"])
                for roll in try array(input.required("rolls")) { try require((1...Int(Int32.max)).contains(roll.integerValue ?? 0)) }
            } else {
                try require([":Number.int64", ":Number.binary64", ":Quantity.int64", ":Quantity.binary64", ":Percentage", ":Boolean", ":Text", ":Tag"].contains(type))
                try fields(input, type.hasPrefix(":Quantity.") ? ["type", "value", "unit"] : ["type", "value"])
                try require(input["value"]?.stringValue != nil)
                if type == ":Boolean" { try require(["true", "false"].contains(input.text("value"))) }
            }
        }
    }
}

// JSONDecoder otherwise discards duplicate properties before schema validation.
struct JSONAudit {
    let bytes: [UInt8]
    var index = 0

    mutating func whitespace() { while index < bytes.count && [9, 10, 13, 32].contains(bytes[index]) { index += 1 } }

    mutating func string() throws -> Data {
        let start = index
        try Validation.require(index < bytes.count && bytes[index] == 34)
        index += 1
        while index < bytes.count {
            let byte = bytes[index]
            index += 1
            if byte == 92 {
                index += 1
            } else if byte == 34 {
                let text = try JSONDecoder().decode(String.self, from: Data(bytes[start..<index]))
                return Data(text.utf8)
            }
        }
        throw ConformanceExecutionError.invalidInput("Unterminated JSON string")
    }

    mutating func value(depth: Int = 0) throws {
        try Validation.require(depth < 64)
        whitespace()
        try Validation.require(index < bytes.count)
        let opening = bytes[index]
        if opening == 34 {
            _ = try string()
            return
        }
        if opening == 123 || opening == 91 {
            index += 1
            let closing: UInt8 = opening == 123 ? 125 : 93
            var keys = Set<Data>()
            whitespace()
            if index < bytes.count && bytes[index] == closing {
                index += 1
                return
            }
            while true {
                whitespace()
                if opening == 123 {
                    try Validation.require(keys.insert(string()).inserted)
                    whitespace()
                    try Validation.require(index < bytes.count && bytes[index] == 58)
                    index += 1
                }
                try value(depth: depth + 1)
                whitespace()
                try Validation.require(index < bytes.count)
                if bytes[index] == closing {
                    index += 1
                    return
                }
                try Validation.require(bytes[index] == 44)
                index += 1
            }
        }
        let start = index
        while index < bytes.count && ![9, 10, 13, 32, 44, 93, 125].contains(bytes[index]) { index += 1 }
        try Validation.require(index > start)
    }

    static func check(_ data: Data) throws {
        var audit = JSONAudit(bytes: Array(data))
        try audit.value()
        audit.whitespace()
        try Validation.require(audit.index == audit.bytes.count)
    }
}
