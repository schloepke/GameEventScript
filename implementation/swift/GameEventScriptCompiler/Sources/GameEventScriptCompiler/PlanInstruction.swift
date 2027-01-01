// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

extension GesBinaryBuilder {
    // One instruction of a routine's plan, as C# GesBinaryBuilder.InstructionPlan. Its operands number the virtual registers,
    // labels, calls, texts and lists of the plan, of which there may be more than a Program holds: only the finished code has the
    // 16-bit limits of the format (specs/BinaryFormat.md#numeric-limits).
    struct PlanInstruction: Equatable {
        let opcode: GesBytecodeOpCode
        let modifiers: UInt8
        let word0: UInt32
        let word1: UInt32
        let word2: UInt32
        let payload: PlanPayload

        init(opcode: GesBytecodeOpCode, modifiers: UInt8 = 0, word0: UInt32 = 0, word1: UInt32 = 0, word2: UInt32 = 0, payload: PlanPayload = 0) {
            self.opcode = opcode
            self.modifiers = modifiers
            self.word0 = word0
            self.word1 = word1
            self.word2 = word2
            self.payload = payload
        }

        // The instruction of the format, whose words hold the low 16 bits of each operand.
        var encoded: GesBytecodeInstruction {
            .init(
                opcode: opcode,
                modifiers: modifiers,
                word0: UInt16(truncatingIfNeeded: word0),
                word1: UInt16(truncatingIfNeeded: word1),
                word2: UInt16(truncatingIfNeeded: word2),
                payload: payload.bits
            )
        }

        // Operand field by slot: words 0...2, then payload parts 3...6.
        func field(_ slot: Int) -> UInt32 {
            switch slot {
            case 0: word0
            case 1: word1
            case 2: word2
            case 3: payload.a
            case 4: payload.b
            case 5: payload.c
            default: payload.d
            }
        }

        var fields: [UInt32] { [word0, word1, word2, payload.a, payload.b, payload.c, payload.d] }

        func replacing(_ fields: [UInt32]) -> Self {
            .init(opcode: opcode, modifiers: modifiers, word0: fields[0], word1: fields[1], word2: fields[2], payload: .init(a: fields[3], b: fields[4], c: fields[5], d: fields[6]))
        }

        func replacing(word2: UInt32) -> Self { .init(opcode: opcode, modifiers: modifiers, word0: word0, word1: word1, word2: word2, payload: payload) }
    }

    // The payload of a plan instruction: four operands, or the 64 bits of a constant split into them.
    struct PlanPayload: Equatable, ExpressibleByIntegerLiteral {
        let a: UInt32
        let b: UInt32
        let c: UInt32
        let d: UInt32

        init(a: UInt32, b: UInt32, c: UInt32, d: UInt32) {
            self.a = a
            self.b = b
            self.c = c
            self.d = d
        }

        // Operands of the plan, such as registers and lists.
        init(_ a: Int, _ b: Int = 0, _ c: Int = 0, _ d: Int = 0) {
            self.init(a: UInt32(truncatingIfNeeded: a), b: UInt32(truncatingIfNeeded: b), c: UInt32(truncatingIfNeeded: c), d: UInt32(truncatingIfNeeded: d))
        }

        // A constant, such as the bits of a number.
        init(bits: UInt64) {
            self.init(a: UInt32(bits & 0xFFFF), b: UInt32(bits >> 16 & 0xFFFF), c: UInt32(bits >> 32 & 0xFFFF), d: UInt32(bits >> 48))
        }

        init(integerLiteral value: UInt64) { self.init(bits: value) }

        var bits: UInt64 {
            UInt64(a & 0xFFFF) | UInt64(b & 0xFFFF) << 16 | UInt64(c & 0xFFFF) << 32 | UInt64(d & 0xFFFF) << 48
        }
    }
}
