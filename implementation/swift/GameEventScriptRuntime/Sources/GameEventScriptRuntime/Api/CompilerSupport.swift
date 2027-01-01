// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Shared implementation boundary for the separately packaged compiler.
@_spi(Compiler) public enum GesCompilerSupport {
    /// The modifiers of a `Cast` to the declared type of a parameter or field: KeepFailure where the cast gives a value for Nothing.
    public static func declaredCastFlags(_ kind: GesBytecodeTypeKind) -> UInt8 { kind.castGivesValue ? GesBytecodeInstruction.keepFailureFlag : 0 }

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

    /// Returns operand positions referencing individual string constants.
    public static func textSlots(_ instruction: GesBytecodeInstruction) -> [Int] {
        instruction.operands.compactMap { operand in operand.isString ? (operand == .customTypeName ? 2 : operand == .changePath ? 5 : 1) : nil }
    }

}
