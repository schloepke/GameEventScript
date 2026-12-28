// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The machine that runs calls of exported functions one at a time. A caller without a host owns one for all functions it
/// prepares, and a host one beside that of its handlers; it keeps its storage and drops every reference after a call.
final class GesFunctionMachine {
    static let defaultRegisterLimit = 512

    static func registerLimit(_ limits: GesRuntimeLimits) -> Int { min(65535, limits.maxRegisterValues > 0 ? limits.maxRegisterValues : defaultRegisterLimit) }

    static func callDepthLimit(_ limits: GesRuntimeLimits) -> Int { min(65535, max(0, limits.maxCallDepth)) }

    let vm: GesVirtualMachine
    // Set from the first argument of a call until its sends are released.
    @exclusivity(unchecked) var isBusy = false

    init(limits: GesRuntimeLimits) { vm = GesVirtualMachine(maxRegisters: Self.registerLimit(limits), maxCallDepth: Self.callDepthLimit(limits), withoutHost: true) }

    init(limits: GesRuntimeLimits, handleCache: GesHandleCache, modelChecks: Bool) {
        vm = GesVirtualMachine(maxRegisters: Self.registerLimit(limits), maxCallDepth: Self.callDepthLimit(limits), runsCalls: true)
        vm.handleCache = handleCache
        vm.modelChecks = modelChecks
    }
}
