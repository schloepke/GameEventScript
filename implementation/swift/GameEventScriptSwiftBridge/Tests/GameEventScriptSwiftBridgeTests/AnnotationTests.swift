// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import GameEventScriptSwiftBridge
import XCTest

@GesType("Player")
private struct AnnotatedPlayer {
    @GesField
    let name: String
    @GesField("score")
    let points: Int
    @GesField
    var doubled: Int { points * 2 }
    let secret: String = "hidden"

    @GesConstruct
    init(points: Int, name: String) {
        self.points = points
        self.name = name
    }
}

@GesType
private struct AnnotatedThruster {
    @GesField(unit: .meterPerSecond)
    var speed: Double = 3
    @GesField(unit: .newton)
    var thrust: Double = 21400
    @GesField(unit: .degreePerSecond)
    var turnRate: Double = 120
}

@GesType
private final class AnnotatedSignature {
    @GesField(unit: .squareMeter)
    var aperture: Double
    @GesField(unit: .cubicMeter)
    var volume: Double
    @GesField(unit: .wattPerSquareMeter)
    var sensitivity: Double
    @GesField(unit: .decibel)
    var gain: Double

    init(aperture: Double, volume: Double, sensitivity: Double, gain: Double) {
        self.aperture = aperture
        self.volume = volume
        self.sensitivity = sensitivity
        self.gain = gain
    }

    @GesConstruct
    static func make(aperture: Double, volume: Double, sensitivity: Double, gain: Double) -> AnnotatedSignature {
        AnnotatedSignature(aperture: aperture, volume: volume, sensitivity: sensitivity, gain: gain)
    }
}

@GesType
private final class AnnotatedSensor {
    @GesField(unit: .meter)
    var distance: Double
    @GesField
    var samples: [Int?] = [1, nil, 3]
    @GesField
    var metadata: [String: Bool] = ["ready": true]
    @GesField(typeName: "Tag")
    var category: GesValue { try! .tag("sensor") }

    init(_ distance: Double) { self.distance = distance }

    @GesConstruct
    static func make(distance: Double) throws -> AnnotatedSensor {
        guard distance >= 0 else { throw GesBridgeConversionError.outOfRange("distance") }
        return AnnotatedSensor(distance)
    }
}

@GesType
private struct ReadOnlyData {
    @GesField
    let active: Swift.Bool
    @GesField
    let amount: Swift.Double?
    @GesField
    let names: [String]
}

@GesType
private struct PositionalData {
    @GesField("count")
    let value: UInt8

    @GesConstruct
    init(_ value: UInt8) { self.value = value }
}

// Date and time fields infer their GES types and convert exactly.
@GesType("Shift")
private struct ShiftData {
    @GesField
    let day: GesDate
    @GesField
    let start: GesTime
    @GesField
    let length: GesDuration?
    @GesField
    var begins: GesDateTime { GesDateTime(day, start) }

    @GesConstruct
    init(day: GesDate, start: GesTime, length: GesDuration?) {
        self.day = day
        self.start = start
        self.length = length
    }
}

// A GesRandomGenerator parameter receives the call's generator in any position and is no script argument.
@GesExtension("arena")
private enum RandomArena {
    @GesFunction
    static func first(random: GesRandomGenerator, count: Int) -> Int { Int(random.nextInclusiveInteger(1, Int64(count))) }

    @GesFunction(units: ["offset": .meter])
    static func middle(count: Int, _ random: GameEventScriptRuntime.GesRandomGenerator, _ offset: Double) -> Double { Double(random.nextInclusiveInteger(1, Int64(count))) + offset }

    @GesFunction
    static func spawnSpots(count: Int, margin: Double, spacing: Double, random: GesRandomGenerator) -> GesValue? { .integer(random.nextInclusiveInteger(1, Int64(count))) }

    @GesFunction
    static func only(_ random: GesRandomGenerator) -> Int { Int(random.nextInclusiveInteger(1, 6)) }
}

@GesExtension("navigation.core")
private enum NestedNavigation {
    @GesFunction
    static func half(_ value: Double) -> Double { value / 2 }

    @GesPredicate
    static func isFar(_ value: Double) -> Bool { value > 10 }
}

final class AnnotationTests: XCTestCase {
    func testAnnotatedNestedNamespacesRegister() throws {
        let extensions = try NestedNavigation.gesExtensions()
        XCTAssertEqual(extensions.map(\.reference.signatureID), ["navigation.core.half(_)", "navigation.core.isFar(_)"])
        XCTAssertEqual(extensions.map(\.reference.extensionName), ["navigation.core", "navigation.core"])
        XCTAssertNoThrow(try GesBridgeExtensionRegistry(extensions))
    }

    func testRandomGeneratorParametersAreNoScriptArguments() throws {
        let extensions = try RandomArena.gesExtensions()
        XCTAssertEqual(
            extensions.map(\.reference.signatureID),
            ["arena.first(count)", "arena.middle(count,_)", "arena.spawnSpots(count,margin,spacing)", "arena.only()"]
        )
        // Another argument count gives nothing before the generator is read; the call has no host here.
        let call = GesExtensionCall()
        for function in extensions.dropLast() {
            try function.invoke(call)
            XCTAssertEqual(call.result, .nothing)
        }
    }

    func testUnmarkedInitializerIsNotExposedAndOptionalTypesAreInferred() throws {
        let type = try ReadOnlyData.createGesType()
        XCTAssertTrue(type.definition.constructors.isEmpty)
        XCTAssertEqual(type.definition.fields.map(\.typeName), ["Boolean", "Number", "List"])
        let wrapped = type.wrap(ReadOnlyData(active: true, amount: nil, names: ["Ada"]))
        XCTAssertEqual(try wrapped.externalValue?.field("amount"), .nothing)
    }

    func testDateAndTimeFieldsInferTheirTypesAndConvertExactly() throws {
        let type = try ShiftData.createGesType()
        XCTAssertEqual(type.definition.fields.map(\.typeName), ["Date", "Time", "Duration", "DateTime"])
        let registry = try GesBridgeExternalTypeRegistry([type.binding])
        let constructor = try XCTUnwrap(registry.resolve(.init(typeName: "Shift", argumentLabels: ["day", "start", "length"])))
        let day = try XCTUnwrap(GesDate("2026-12-16"))
        let start = try XCTUnwrap(GesTime("08:00"))
        let call = GesExternalTypeConstructorCall(arguments: .init([.date(day), .time(start), .nothing]))
        try constructor.invoke(call)
        XCTAssertEqual(try type.unwrap(call.result).day, day)
        XCTAssertNil(try type.unwrap(call.result).length)
        XCTAssertEqual(try call.result.externalValue?.field("begins"), .dateTime(GesDateTime(day, start)))
        XCTAssertEqual(try call.result.externalValue?.field("length"), .nothing)
        // A Time is no Date, and a Date no Time.
        XCTAssertThrowsError(try constructor.invoke(.init(arguments: .init([.time(start), .time(start), .nothing]))))
        XCTAssertThrowsError(try constructor.invoke(.init(arguments: .init([.date(day), .date(day), .nothing]))))
    }

    func testTheCheckReadsTheAnnotatedTypes() throws {
        let registry = try GesBridgeExternalTypeRegistry([AnnotatedPlayer.createGesType().binding, AnnotatedThruster.createGesType().binding, ShiftData.createGesType().binding])
        XCTAssertEqual((registry as any GesExternalTypeRegistry).types?.map(\.name), ["Player", "AnnotatedThruster", "Shift"])

        func check(_ source: String) throws -> [String] {
            try GesSchemaSet(parsing: source).checkExternalTypes(GesGeometryLibrary.externalTypes(next: registry)).map { "\($0.kind) \($0.constructor?.signatureID ?? $0.typeName).\($0.fieldName)" }
        }

        let player = "external :Player as {\n  name: :Text\n  score: :Number integer\n  doubled: :Number integer\n  constructor (score, name)\n}\n"
        let thruster = "external :AnnotatedThruster as { speed: :Quantity(m/s), thrust: :Quantity(N), turnRate: :Quantity(°/s) }\n"
        let shift = "external :Shift as {\n  day: :Date\n  start: :Time\n  length: :Duration optional\n  begins: :DateTime\n  constructor (day, start, length)\n}\n"
        XCTAssertEqual(try check(player + thruster + shift), [])
        XCTAssertEqual(
            try check(thruster.replacingOccurrences(of: "m/s", with: "m") + shift.replacingOccurrences(of: "day: :Date", with: "day: :Text")),
            ["different AnnotatedThruster.speed", "different Shift.day", "different Shift(day,length,start).day", "undeclared Player."]
        )
    }

    // A generator the Bridge gives a function is no argument of a call, so neither a declaration nor the check names it; one
    // namespace may come from several blocks and several registries.
    func testTheCheckKnowsNoGeneratorAndJoinsBlocksAndRegistriesOfOneNamespace() throws {
        let arena = try GesSchemaSet(
            parsing: "extension :arena {\n  function first(count: :Number integer) → :Number integer\n  function middle(count: :Number integer, _ offset: :Number) → :Number\n}\n"
                + "extension :arena {\n  function spawnSpots(count: :Number integer, margin: :Number, spacing: :Number) → :Number\n  function only() → :Number integer\n}"
        )
        XCTAssertEqual(try arena.checkExtensions(GesBridgeExtensionRegistry(RandomArena.gesExtensions())).map(\.reference.signatureID), [])

        let core = try GesSchemaSet(sources: [
            GesSchemaSource(name: "a.gess", text: "module engine.a\nextension :navigation.core { function half(_ value: :Number) → :Number }"),
            GesSchemaSource(name: "b.gess", text: "module engine.b\nextension :navigation.core { predicate isFar(_ value: :Number) }\nextension :navigation.core { function third(value: :Number) → :Number }"),
        ])
        let third = try GesBridgeExtension(namespace: "navigation.core", name: "third", parameters: ["value"]) { _ in }
        let nested = try GesBridgeExtensionRegistry(NestedNavigation.gesExtensions())
        XCTAssertEqual(try core.checkExtensions(GesBridgeExtensionRegistry([third], fallback: nested)).map(\.reference.signatureID), [])
        XCTAssertEqual(try core.checkExtensions(nested).map(\.reference.signatureID), ["navigation.core.third(value)"])
    }

    func testPositionalNativeParameterUsesRenamedFieldAndChecksOverflow() throws {
        let type = try PositionalData.createGesType()
        let registry = try GesBridgeExternalTypeRegistry([type.binding])
        let constructor = try XCTUnwrap(registry.resolve(.init(typeName: "PositionalData", argumentLabels: ["count"])))
        let call = GesExternalTypeConstructorCall(arguments: .init([.integer(255)]))
        try constructor.invoke(call)
        XCTAssertEqual(try type.unwrap(call.result).value, 255)
        XCTAssertThrowsError(try constructor.invoke(.init(arguments: .init([.integer(256)]))))
    }

    func testGeneratedBindingsExposeOnlyMarkedFieldsAndPreserveIdentity() throws {
        let type = try AnnotatedPlayer.createGesType()
        XCTAssertEqual(type.definition.name, "Player")
        XCTAssertEqual(type.definition.fields.map(\.name), ["name", "score", "doubled"])
        XCTAssertEqual(type.definition.fields.map(\.typeName), ["Text", "Number", "Number"])
        let registry = try GesBridgeExternalTypeRegistry([type.binding])
        let constructor = try XCTUnwrap(registry.resolve(.init(typeName: "Player", argumentLabels: ["name", "score"])))
        XCTAssertEqual(constructor.definition.parameters.map(\.name), ["score", "name"])
        let call = GesExternalTypeConstructorCall(arguments: .init([.integer(21), .text("Ada")]))
        try constructor.invoke(call)
        XCTAssertEqual(try type.unwrap(call.result).points, 21)
        XCTAssertEqual(try call.result.externalValue?.field("doubled"), .integer(42))
        XCTAssertNil(try call.result.externalValue?.field("secret"))
        XCTAssertThrowsError(try AnnotatedPlayer.createGesType().unwrap(call.result))
        let invalid = GesExternalTypeConstructorCall(arguments: .init([.float(1.5), .text("Ada")]))
        XCTAssertThrowsError(try constructor.invoke(invalid))
    }

    func testPhysicalUnitFieldsKeepTheirUnits() throws {
        let type = try AnnotatedThruster.createGesType()
        XCTAssertEqual(type.definition.fields.map { $0.unit }, [GesQuantityUnit.meterPerSecond, .newton, .degreePerSecond])
        let value = type.wrap(AnnotatedThruster())
        XCTAssertEqual(try value.externalValue?.field("speed"), .integer(3, unit: .meterPerSecond))
        XCTAssertEqual(try value.externalValue?.field("thrust"), .integer(21400, unit: .newton))
        XCTAssertEqual(try value.externalValue?.field("turnRate"), .integer(120, unit: .degreePerSecond))
    }

    func testUnitsComputedFieldsCollectionsAndStaticFactory() throws {
        let type = try AnnotatedSensor.createGesType()
        XCTAssertEqual(type.definition.fields.first?.unit, .meter)
        let registry = try GesBridgeExternalTypeRegistry([type.binding])
        let constructor = try XCTUnwrap(registry.resolve(.init(typeName: "AnnotatedSensor", argumentLabels: ["distance"])))
        XCTAssertEqual(constructor.definition.parameters.first?.unit, .meter)
        let call = GesExternalTypeConstructorCall(arguments: .init([.float(1.5, unit: .meter)]))
        try constructor.invoke(call)
        let sensor = try type.unwrap(call.result)
        XCTAssertEqual(sensor.distance, 1.5)
        sensor.distance = 2
        XCTAssertEqual(try call.result.externalValue?.field("distance"), .integer(2, unit: .meter))
        XCTAssertEqual(try call.result.externalValue?.field("samples"), .list([.integer(1), .nothing, .integer(3)]))
        XCTAssertEqual(try call.result.externalValue?.field("category"), try .tag("sensor"))
        XCTAssertNil(registry.resolve(try .init(typeName: "AnnotatedSensor")))
        for value in [GesValue.float(1.5), .float(1.5, unit: .second), .text("1.5m"), .float(-1, unit: .meter)] {
            XCTAssertThrowsError(try constructor.invoke(GesExternalTypeConstructorCall(arguments: .init([value]))))
        }
    }

    func testAreaVolumeIntensityAndLevelFieldsReadAndWriteTheirUnits() throws {
        let type = try AnnotatedSignature.createGesType()
        let registry = try GesBridgeExternalTypeRegistry([type.binding])
        let constructor = try XCTUnwrap(registry.resolve(.init(typeName: "AnnotatedSignature", argumentLabels: ["aperture", "volume", "sensitivity", "gain"])))
        XCTAssertEqual(constructor.definition.parameters.map(\.unit), [.squareMeter, .cubicMeter, .wattPerSquareMeter, .decibel])
        let arguments: [GesValue] = [.float(2.5, unit: .squareMeter), .integer(12, unit: .cubicMeter), .float(0.014, unit: .wattPerSquareMeter), .integer(6, unit: .decibel)]
        let call = GesExternalTypeConstructorCall(arguments: .init(arguments))
        try constructor.invoke(call)
        let signature = try type.unwrap(call.result)
        XCTAssertEqual([signature.aperture, signature.volume, signature.sensitivity, signature.gain], [2.5, 12, 0.014, 6])
        signature.gain = -3
        XCTAssertEqual(try call.result.externalValue?.field("aperture"), .float(2.5, unit: .squareMeter))
        XCTAssertEqual(try call.result.externalValue?.field("volume"), .integer(12, unit: .cubicMeter))
        XCTAssertEqual(try call.result.externalValue?.field("sensitivity"), .float(0.014, unit: .wattPerSquareMeter))
        XCTAssertEqual(try call.result.externalValue?.field("gain"), .integer(-3, unit: .decibel))
        var wrong = arguments
        wrong[0] = .float(2.5, unit: .meter)
        XCTAssertThrowsError(try constructor.invoke(GesExternalTypeConstructorCall(arguments: .init(wrong))))
    }

    func testQuantityConversionNeverDiscardsUnexpectedUnitsOrKinds() throws {
        XCTAssertEqual(try GesBridgeValueConversion.encode(Optional<Double>.none, unit: .meter), .nothing)
        let value: Double? = try GesBridgeValueConversion.decode(.nothing, unit: .meter)
        XCTAssertNil(value)
        XCTAssertThrowsError(try GesBridgeValueConversion.encode(GesValue.integer(2, unit: .second), unit: .meter))
        XCTAssertThrowsError(try GesBridgeValueConversion.encode(true, unit: .meter))
        XCTAssertThrowsError(try GesBridgeValueConversion.decode(.float(1.5, unit: .meter), as: Int.self, unit: .meter))
    }
}
