// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

/// The fixed, language-neutral fixture catalog specified by Conformance/Environment.md.
struct RuntimeFixtures: GesExtensionRegistry, GesExternalTypeRegistry {
    // This fixed catalog contains only deeply immutable descriptor values, no callbacks or host state.
    // Reuse it like the C# fixture catalog instead of rebuilding test infrastructure for each compilation.
    // The fixtures follow the standard host and geometry libraries, which resolve :HostStorage, :Box, :Poly and :Disc in front of them.
    nonisolated(unsafe) static let fixtures = try! GesDeclaredExternalTypeCatalog([aim(), probe(), spatialProbe(), optionalProbe(), declaredProbe(), readProbe(), numberProbe()])
    nonisolated(unsafe) static let catalog = GesHostLibrary.catalog(next: GesGeometryLibrary.catalog(next: fixtures))
    // The functions of nested namespaces and of those spelled like selector words do what a one-level function does.
    static let nested = [
        "test.nested.echo": "test.echo", "test.if.empty": "test.echo", "test.length.distance": "test.echo", "count.echo": "test.echo", "zip.echo": "test.echo", "split.echo": "test.echo",
        "shuffle.nested.echo": "test.echo", "test.nested.deep.truth": "test.truth", "nav.core.shortestTurn": "nav.shortestTurn", "nav.core.isNorth": "nav.isNorth", "count.isNorth": "nav.isNorth",
    ]
    var mismatch = false

    func resolve(_ reference: GesExtensionReference) -> (any GesExtensionFunction)? {
        let path = reference.extensionName + "." + reference.functionName
        let name = Self.nested[path] ?? path
        let labels = reference.argumentLabels
        let unlabeled = labels.allSatisfy { $0 == "_" }
        let allowed: Bool
        switch name {
        case "math.floor", "test.vectorSum", "test.echo", "test.notify", "test.toJson", "test.fromJson": allowed = labels.count == 1 && unlabeled
        case "test.failing": allowed = labels.count == 2 && unlabeled
        case "math.max": allowed = !labels.isEmpty && unlabeled
        case "nav.shortestTurn": allowed = labels == ["from", "to"]
        case "nav.isNorth": allowed = labels.count == 1
        case "test.truth", "test.fail", "test.declaredFault", "test.failWithRandomScope", "test.declaredFaultWithRandomScope": allowed = labels.isEmpty
        default: allowed = false
        }
        return allowed ? FixtureFunction(name: name) : nil
    }

    func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)? {
        if mismatch { return FixtureConstructor(definition: try .init(typeName: "Mismatch", parameters: [.init(name: "value", kind: .float)])) }
        for definition in Self.fixtures.types { for constructor in definition.constructors where constructor.signatureID == reference.signatureID { return FixtureConstructor(definition: constructor) } }
        return nil
    }

    static func aim() throws -> GesExternalTypeDefinition {
        let fields: [GesExternalTypeFieldDefinition] = try [
            .init(name: "bearing", kind: .float, unit: .degree), .init(name: "range", kind: .float, unit: .meter), .init(name: "steps", kind: .float, unit: .meter), .init(name: "direction", kind: .vector, unit: .meter),
            .init(name: "checksum", kind: .float),
        ]
        return try .init(name: "Aim", fields: fields, constructors: [.init(typeName: "Aim", parameters: fields.prefix(4).map { try .init(name: $0.name, kind: $0.kind!, unit: $0.unit) })])
    }

    static func probe() throws -> GesExternalTypeDefinition {
        try .init(
            name: "CallbackProbe",
            fields: [.init(name: "failure", kind: .text), .init(name: "context", kind: .text), .init(name: "value", kind: .float)],
            constructors: [.init(typeName: "CallbackProbe", parameters: [.init(name: "failure", kind: .text), .init(name: "context", kind: .text)])]
        )
    }

    static func spatialProbe() throws -> GesExternalTypeDefinition {
        try .init(
            name: "SpatialProbe",
            fields: [.init(name: "vector", kind: .vector), .init(name: "point", kind: .point), .init(name: "storedVector", typeName: "Vector"), .init(name: "storedPoint", typeName: "Point")],
            constructors: [.init(typeName: "SpatialProbe", parameters: [.init(name: "vector", typeName: "Vector"), .init(name: "point", typeName: "Point")])]
        )
    }

    static func readProbe() throws -> GesExternalTypeDefinition {
        try .init(
            name: "ReadProbe",
            fields: [.init(name: "failOther", kind: .boolean), .init(name: "count", kind: .float), .init(name: "other", kind: .float)],
            constructors: [.init(typeName: "ReadProbe", parameters: [.init(name: "failOther", kind: .boolean)])]
        )
    }

    static func numberProbe() throws -> GesExternalTypeDefinition {
        try .init(
            name: "NumberProbe",
            fields: [.init(name: "value", kind: .float), .init(name: "stored", kind: .float)],
            constructors: [.init(typeName: "NumberProbe", parameters: [.init(name: "value", kind: .float)])]
        )
    }

    static func optionalProbe() throws -> GesExternalTypeDefinition {
        let fields: [GesExternalTypeFieldDefinition] = try [
            .init(name: "mount", kind: .tag), .init(name: "label", kind: .text), .init(name: "armed", kind: .boolean), .init(name: "share", kind: .percentage), .init(name: "power", kind: .float, unit: .watt),
            .init(name: "stall", kind: .tag),
        ]
        return try .init(name: "OptionalProbe", fields: fields, constructors: [.init(typeName: "OptionalProbe", parameters: fields.prefix(5).map { try .init(name: $0.name, kind: $0.kind!, unit: $0.unit) })])
    }

    static func declaredProbe() throws -> GesExternalTypeDefinition {
        try .init(
            name: "DeclaredProbe",
            fields: [
                .init(name: "name", kind: .text), .init(name: "power", kind: .float, unit: .watt), .init(name: "heading", kind: .vector, unit: .meter), .init(name: "ratio", kind: .percentage), .init(name: "label", kind: .text),
                .init(name: "kind", kind: .tag), .init(name: "ready", kind: .boolean),
            ],
            constructors: [.init(typeName: "DeclaredProbe", parameters: [.init(name: "name", kind: .text)])]
        )
    }

    static func fault(symbol: String, context: String) throws -> GesExtensionFaultError {
        try .init(
            code: "test.callbackFault",
            message: "Configured external fault",
            symbol: symbol,
            programName: ["program", "both"].contains(context) ? "reported.program" : nil,
            handlerName: ["handler", "both"].contains(context) ? "Reported()" : nil
        )
    }
}

private struct FixtureFunction: GesExtensionFunction {
    let name: String

    func invoke(_ call: GesExtensionCall) throws {
        let args = call.arguments
        switch name {
        case "math.floor": call.setFloat(args[0].asNumber.rounded(.down), unit: args[0].unit)
        case "math.max":
            var number = args[0].asNumber
            for index in 1..<args.count {
                let next = args[index].asNumber
                number = number.isNaN || next.isNaN ? .nan : max(number, next)
            }
            call.setFloat(number)
        case "nav.shortestTurn": call.setFloat((args[1].asNumber - args[0].asNumber + 540).truncatingRemainder(dividingBy: 360) - 180, unit: .degree)
        case "nav.isNorth":
            let angle = (args[0].asNumber.truncatingRemainder(dividingBy: 360) + 360).truncatingRemainder(dividingBy: 360)
            call.setBoolean(angle <= 45 || angle >= 315)
        case "test.failing": try call.setFailure(args[0].description, details: args[1])
        case "test.vectorSum": if args[0].valueKind == .vector { call.setFloat(args[0].x + args[0].y + args[0].z, unit: args[0].unit) }
        case "test.toJson":
            do { call.setText(try args[0].json()) } catch let error as GesMessageFormatError { throw try GesExtensionFaultError(code: error.code, message: error.code) }
        case "test.fromJson":
            if args[0].valueKind == .text {
                do { call.setValue(try GesValue(json: args[0].textValue!)) } catch let error as GesMessageFormatError { throw try GesExtensionFaultError(code: error.code, message: error.code) }
            }
        case "test.echo": call.setValue(args[0])
        case "test.notify":
            try call.context.emit("Effect", arguments: [.init(name: "value", value: args[0])])
            call.setValue(args[0])
        case "test.truth": call.setBoolean(true)
        default:
            if name.hasSuffix("WithRandomScope") {
                call.random.push(seed: 7)
                _ = call.random.nextInclusiveInteger(1, 100)
            }
            if name.contains("declaredFault") { throw try GesExtensionFaultError(code: "test.declaredFault", message: "Configured extension fault") }
            throw ConformanceExecutionError.invalidInput("Configured extension failure")
        }
    }
}

private struct FixtureConstructor: GesExternalTypeConstructor {
    let definition: GesExternalTypeConstructorDefinition

    func invoke(_ call: GesExternalTypeConstructorCall) throws {
        if definition.typeName == "Aim" {
            let args = call.arguments
            let sum = args[0].asNumber + args[1].asNumber + args[2].asNumber
            let checksum = sum.isFinite && sum >= -9_223_372_036_854_775_808 && sum < 9_223_372_036_854_775_808 ? Double(Int64(sum)) : 0
            try call.setExternalValue(FixtureValue(definition: RuntimeFixtures.aim(), fields: [args[0], args[1], args[2], args[3], .float(checksum)]))
        } else if definition.typeName == "SpatialProbe" {
            try call.setExternalValue(FixtureValue(definition: RuntimeFixtures.spatialProbe(), fields: [call.arguments[0], call.arguments[1], .vector(x: 1, y: 2, z: 3, unit: .meter), .point(x: 4, y: 5, z: 6, unit: .second)]))
        } else if definition.typeName == "OptionalProbe" {
            let args = call.arguments
            try call.setExternalValue(FixtureValue(definition: RuntimeFixtures.optionalProbe(), fields: [args[0], args[1], args[2], args[3], args[4], .nothing]))
        } else if definition.typeName == "DeclaredProbe" {
            // Every field except name returns a value that differs from its declaration.
            let fields: [GesValue] = [call.arguments[0], .integer(3), .vector(x: 1, y: 2, z: 3, unit: .second), .float(0.5), try .tag("gun"), .text("turret"), .integer(1)]
            try call.setExternalValue(FixtureValue(definition: RuntimeFixtures.declaredProbe(), fields: fields))
        } else if definition.typeName == "NumberProbe" {
            // Keeps the converted argument as `value`; `stored` is an Integer quantity that its Number declaration reads as binary64.
            try call.setExternalValue(FixtureValue(definition: RuntimeFixtures.numberProbe(), fields: [call.arguments[0], .integer(3, unit: .meter)]))
        } else if definition.typeName == "ReadProbe" {
            try call.setExternalValue(ReadProbeValue(definition: RuntimeFixtures.readProbe(), failOther: call.arguments[0].asBoolean))
        } else if definition.typeName == "CallbackProbe" {
            let failure = call.arguments[0].asText
            let context = call.arguments[1].asText
            if !["none", "program", "handler", "both"].contains(context) { return }
            if failure == "constructorUnexpected" { throw ConformanceExecutionError.invalidInput("Configured constructor failure") }
            if failure == "constructorDeclared" { throw try RuntimeFixtures.fault(symbol: "CallbackProbe", context: context) }
            if ["fieldUnexpected", "fieldDeclared"].contains(failure) { try call.setExternalValue(FixtureValue(definition: RuntimeFixtures.probe(), fields: [.text(failure), .text(context)])) }
        }
    }
}

private final class ReadProbeValue: GesExternalValue {
    let definition: GesExternalTypeDefinition
    private let failOther: Bool
    private var reads: Int64 = 0

    init(definition: GesExternalTypeDefinition, failOther: Bool) {
        self.definition = definition
        self.failOther = failOther
    }

    func field(_ name: String) throws -> GesValue? {
        switch name {
        case "failOther": return .boolean(failOther)
        case "count":
            reads += 1
            return .integer(reads)
        case "other":
            if failOther { throw ConformanceExecutionError.invalidInput("Configured field failure") }
            return .integer(0)
        default: return nil
        }
    }
}

private final class FixtureValue: GesExternalValue {
    let definition: GesExternalTypeDefinition
    let fields: [GesValue]

    init(definition: GesExternalTypeDefinition, fields: [GesValue]) {
        self.definition = definition
        self.fields = fields
    }

    func field(_ name: String) throws -> GesValue? {
        if definition.name == "CallbackProbe" && name == "value" {
            if fields[0].asText == "fieldUnexpected" { throw ConformanceExecutionError.invalidInput("Configured field failure") }
            throw try RuntimeFixtures.fault(symbol: "CallbackProbe.value", context: fields[1].asText)
        }
        guard let index = definition.fields.firstIndex(where: { $0.name == name }) else { return nil }
        return fields[index]
    }
}
