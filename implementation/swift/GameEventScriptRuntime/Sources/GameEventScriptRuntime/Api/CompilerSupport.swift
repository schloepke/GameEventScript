// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Shared implementation boundary for the separately packaged compiler.
@_spi(Compiler) public enum GesCompilerSupport {
    /// Recognizes a source numeric literal using the runtime's numeric rules; returns nil for invalid input.
    public static func number(_ text: String, percentage: Bool = false) -> GesValue? { GesTextNumberCast.read(text, percentage: percentage, allowGrouping: false) }

    /// Validates labels for an explicit built-in data constructor without evaluating its arguments.
    public static func dataArguments(_ type: String, _ labels: [String]) -> Bool { GesLiteralForms.positions(type, labels) != nil }

    /// The source type name of a date or time form name such as `dateTime`, `DateTime`; nil for every other name.
    public static func temporalTypeName(_ type: String) -> String? { GesDataConstruction.temporalKind(type).map(GesValue.temporalTypeName) }

    /// The value a date or time cast of a constant gives, Nothing when it is no value of the type; nil for another type.
    public static func temporalCast(_ value: GesValue, _ type: String) -> GesValue? { GesDataConstruction.temporalKind(type).map { GesTemporalOperations.cast(value, $0) } }

    /// The value a date or time constructor of constant arguments gives, Nothing when they make no value.
    public static func temporalConstruct(_ type: String, _ labels: [String], _ values: [GesValue]) -> GesValue {
        (try? GesDataConstruction.create(type, labels, values, nil)) ?? .nothing
    }

    /// Whether a constant is an offset: ISO Text, an exact Duration or a seconds Quantity of whole minutes under 24 hours.
    public static func isTemporalOffset(_ value: GesValue) -> Bool { GesTemporalOperations.offset(value) != nil }

    /// Whether a value is a Duration with months or days, which has no fixed length.
    public static func isCalendarDuration(_ value: GesValue) -> Bool { value.kind == .duration && (value.durationMonths != 0 || value.durationDays != 0) }

    /// Applies the source Number cast, including text parsing and invalid-input-to-Nothing conversion.
    public static func castNumber(_ value: GesValue) -> GesValue { GesCasts.number(value) }

    /// The modifiers of a `Cast` to the declared type of a parameter or field: KeepFailure where the cast gives a value for Nothing.
    public static func declaredCastFlags(_ kind: GesBytecodeTypeKind) -> UInt8 { kind.castGivesValue ? GesBytecodeInstruction.keepFailureFlag : 0 }

    /// Evaluates a supported constant arithmetic operation; returns nil for an unsupported opcode.
    public static func arithmetic(_ opcode: GesBytecodeOpCode, _ left: GesValue, _ right: GesValue) -> GesValue? {
        switch opcode {
        case .add: return GesMath.add(left, right)
        case .subtract: return GesMath.add(left, right, subtract: true)
        case .multiply, .divide, .integerDivide, .modulo, .remainder, .power: return GesMath.arithmetic(opcode, left, right)
        default: return nil
        }
    }

    /// Unit of a product of two quantities by the closed derivation table, or nil when unsupported.
    public static func productUnit(_ left: GesQuantityUnit, _ right: GesQuantityUnit) -> GesQuantityUnit? { GesQuantityUnit.product(left, right) }

    /// Unit of a quotient of two quantities by the closed derivation table, or nil when unsupported.
    public static func quotientUnit(_ dividend: GesQuantityUnit, _ divisor: GesQuantityUnit) -> GesQuantityUnit? { GesQuantityUnit.quotient(dividend, divisor) }

    /// Parses a `:Quantity(...)` unit name, such as `m/s`, `°/s` or `none`.
    public static func quantityUnit(_ name: String) -> GesQuantityUnit? { GesQuantityUnit(quantityName: name) }

    /// Parses a portable unit type name such as `meterPerSecond`.
    public static func unit(typeName: String) -> GesQuantityUnit? { GesQuantityUnit(typeName: typeName) }

    /// The stable bytecode UnitId of a unit.
    public static func unitID(_ unit: GesQuantityUnit) -> UInt8 { unit.unitID }

    /// Computes the portable SHA-256 digest used by compiler source metadata.
    public static func sha256(_ bytes: [UInt8]) -> [UInt8] { GesSha256.digest(bytes) }

    /// Assembles and validates a V1 Program from compiler-produced transport data.
    ///
    /// - Throws: `GesProgramFormatError` for inconsistent data or resource metadata.
    public static func program(
        moduleName: String,
        programVersion: UInt64,
        requiredRegisterCount: UInt16,
        requiredCallStackDepth: UInt16,
        strings: [String],
        indexLists: [[UInt16]],
        bindings: [GesBindingSegment.Entry],
        code: [GesBytecodeInstruction],
        debugSymbols: [GesDebugSymbol]?,
        sourceMap: GesSourceMapSegment?,
        sourceArchive: [GesSourceArchiveEntry]?,
        buildMetadata: GesBuildMetadataSegment?
    ) throws -> GameEventScriptProgram {
        let result = GameEventScriptProgram(
            formatVersion: 1,
            moduleName: moduleName,
            programVersion: programVersion,
            requiredRegisterCount: requiredRegisterCount,
            requiredCallStackDepth: requiredCallStackDepth,
            stringConstants: strings,
            uint16IndexLists: indexLists,
            bindings: bindings,
            code: code,
            debugSymbols: debugSymbols,
            sourceMap: sourceMap,
            sourceArchive: sourceArchive,
            buildMetadata: buildMetadata,
            opaqueSections: [],
            validated: true
        )
        try result.validate()
        result.deriveExportedFunctions()
        return result
    }
}

extension GesCompilerSupport {
    /// Logical operand positions: words 0...2, then payload words 3...6.
    public static func registerSlots(_ instruction: GesBytecodeInstruction) -> [Int] {
        if instruction.opcode == .splitText && instruction.a == 1 { return [0, 1] }
        return instruction.operands.enumerated().compactMap { position, operand in
            guard operand.isRegister else { return nil }
            switch operand {
            case .targetRegister: return 0
            case .rightRegister, .objectRegister, .itemRegister, .keyRegister, .indexRegister, .defaultRegister, .needleRegister, .toRegister, .minimumRegister: return 2
            case .valueRegister, .auxItemBindingRegister, .stepRegister, .maximumRegister, .auxARegister: return 3
            case .itemBindingRegister: return position >= 3 ? 3 : 2
            case .weightRegister: return instruction.opcode == .takeWeighted ? 3 : 2
            case .auxBRegister, .faceRegister: return 4
            case .auxCRegister: return 5
            case .auxDRegister: return 6
            default: return 1
            }
        }
    }

    /// Returns operand positions referencing index lists, selecting text lists or register lists with `text`.
    public static func listSlots(_ instruction: GesBytecodeInstruction, text: Bool) -> [Int] {
        instruction.operands.compactMap { operand in
            guard operand.isList && operand.isTextList == text else { return nil }
            switch operand {
            case .messageShapeList where instruction.opcode == .loadMessage, .keyNameList: return 1
            case .argumentNameList where instruction.opcode == .constructData: return 3
            case .sourceRegisterList: return 1
            case .targetRegisterList: return 0
            case .captureRegisterList, .indexRegisterList, .recordRegisterList: return 4
            case .tagRegisterList where instruction.opcode.isResultSend: return 3
            case .tagRegisterList where instruction.opcode == .emitMessageWithTags || instruction.opcode == .publishMessageWithTags: return 1
            default: return 2
            }
        }
    }

    /// The most names and indexes a verb path may have, counted alone (specs/HostRuntime.md#change-paths).
    public static var maxChangePathParts: Int { GesChangePath.maxParts }

    /// Returns operand positions referencing individual string constants.
    public static func textSlots(_ instruction: GesBytecodeInstruction) -> [Int] {
        instruction.operands.compactMap { operand in operand.isString ? (operand == .customTypeName ? 2 : operand == .changePath ? 5 : 1) : nil }
    }

}
