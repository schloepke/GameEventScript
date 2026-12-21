// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The instructions of one linked Program in storage its `GesLinkedProgram` owns and frees.
///
/// The counterpart of `GesRegisterFile` for code: the VM checks the instruction pointer against `count` itself, because an
/// address outside the code is a runtime error, and then reads through `subscript(checked:)` without a second check. With
/// an Array the optimizer has to fold its own bounds check into that range check, which it stops doing once the dispatch
/// function grows past its inlining limits (docs/development/HostDataReadPerformance.md). The store never moves and is
/// immutable while its linked Program lives.
struct GesInstructionStore {
    let base: UnsafeMutablePointer<GesBytecodeInstruction>
    let count: Int

    init(_ instructions: [GesBytecodeInstruction]) {
        count = instructions.count
        base = .allocate(capacity: Swift.max(count, 1))
        _ = instructions.withUnsafeBufferPointer { UnsafeMutableBufferPointer(start: base, count: count).initialize(fromContentsOf: $0) }
    }

    /// Reads the instruction at an address the caller has already checked against `count`.
    @inline(__always)
    subscript(checked address: Int) -> GesBytecodeInstruction { base[address] }

    func deallocate() {
        base.deinitialize(count: count)
        base.deallocate()
    }
}
