// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The numeric limits of a Program (specs/BinaryFormat.md#numeric-limits), checked on the optimized code in one order in every
// port, as GesBinaryBuilderLimits of the C# builder. A diagnostic points at the declaration of the routine that passes the
// limit, in the order of the Program's code, or at the first module where no routine does.
extension GesBinaryBuilder {
    // Entries of each table, instructions, registers of a frame and debug symbols: indexes 0 to 65,534, as 0xFFFF is the sentinel.
    static let maxTableEntries = Int(UInt16.max)

    func limitExceeded(_ what: String, _ limit: Int, _ routine: GesRoutinePlan?) -> GesCompileError {
        let name = routine.map { $0.definition.kind == "changeRequestHandler" ? String($0.definition.name.dropFirst()) : $0.definition.name }
        return compileError(
            GesDiagnosticCodes.compileNumericLimitExceeded,
            routine?.definition.location ?? fallbackLocation,
            symbol: name,
            phase: .compile,
            message: name.map { "'\($0)' passes the limit of the program format of \(limit) \(what)." } ?? "The program needs more than \(limit) \(what), the limit of the program format."
        )
    }

    func requireInstructionLimit() throws {
        if let routine = routinePassing({ $0.instructionCount }) { throw limitExceeded("instructions", Self.maxTableEntries, routine) }
    }

    // RegisterLocals counts the locals in a signed word, and a frame has at most 65,535 registers.
    func requireFrameLimits() throws {
        for r in routines {
            if r.registers - r.definition.parameters.count > Int(Int16.max) { throw limitExceeded("local registers in one frame", Int(Int16.max), r) }
            if r.registers > Self.maxTableEntries { throw limitExceeded("registers in one frame", Self.maxTableEntries, r) }
        }
    }

    // The registers and the call depth a routine needs together with those it calls. A routine that calls one over the limit is over
    // it too, so the one reported calls none.
    func requireResourceLimits(_ requirements: [String: (Int, Int)]) throws {
        func exceeds(_ key: String) -> Bool { requirements[key]!.0 > Self.maxTableEntries || requirements[key]!.1 > Self.maxTableEntries }

        for r in routines where exceeds(r.key) && !r.dependencies.contains(where: exceeds) {
            throw limitExceeded(requirements[r.key]!.0 > Self.maxTableEntries ? "registers for a routine and the ones it calls" : "nested calls", Self.maxTableEntries, r)
        }
    }

    func requireSymbolLimit() throws {
        if let routine = routinePassing({ $0.symbols.count }) { throw limitExceeded("debug symbols", Self.maxTableEntries, routine) }
    }

    // Each routine has at least two instructions, so only imports and declared stores pass this limit.
    func requireBindingLimit() throws {
        if routines.count + bindings.count + handleTypes.count + storeTypes.count > Self.maxTableEntries { throw limitExceeded("bindings", Self.maxTableEntries, nil) }
    }

    // The first routine with which the sum of a count passes the size of a table.
    private func routinePassing(_ count: (GesRoutinePlan) -> Int) -> GesRoutinePlan? {
        var total = 0
        return routines.first {
            total += count($0)
            return total > Self.maxTableEntries
        }
    }
}
