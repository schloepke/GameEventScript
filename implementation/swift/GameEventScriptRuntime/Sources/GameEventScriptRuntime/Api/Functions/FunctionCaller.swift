// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Calls the functions a Program exports with `export function`, without a host. It runs functions that need nothing and, with a
/// receiver for their messages, functions that need a context (``GesFunctionNeeds``).
///
/// Several callers, also on different threads, may share one Program. One caller, with everything it prepared, is used by one
/// thread at a time. It touches no host, so a native handler or an extension may use it while a host runs.
///
/// ```swift
/// let caller = try GesFunctionCaller(program: program)
/// let damage = try caller.prepare("damage", labels: ["amount", "armor"])
/// let result = try damage.call(.integer(20), .integer(8))
/// if result.isCompleted { apply(result.value) }
/// ```
public final class GesFunctionCaller {
    /// The Program whose functions are called.
    public let program: GameEventScriptProgram
    private let extensionRegistry: (any GesExtensionRegistry)?
    private let limits: GesRuntimeLimits
    private let seed: Int64?
    private let linked: GesLinkedProgram
    private let machine: GesFunctionMachine

    /// Creates a caller for a Program.
    ///
    /// - Parameters:
    ///   - program: The Program whose exported functions are called.
    ///   - extensionRegistry: The extension functions, or nil for none. One that is missing matters only when a function that
    ///     reaches it is prepared.
    ///   - externalTypeRegistry: The external types, or nil for none; missing ones are treated alike.
    ///   - limits: The runtime limits of each call. `maxExecutionSteps` is the step limit of a function prepared without one.
    ///   - seed: The seed the random state of each function derives from, or nil for a random one.
    /// - Throws: `GesProgramFormatError` for an invalid Program, `GesDynamicLinkError` when a registry returned a constructor of
    ///   another signature, or what a registry throws.
    public init(
        program: GameEventScriptProgram,
        extensionRegistry: (any GesExtensionRegistry)? = nil,
        externalTypeRegistry: (any GesExternalTypeRegistry)? = nil,
        limits: GesRuntimeLimits = .init(),
        seed: Int64? = nil
    ) throws {
        try program.ensureValid()
        self.program = program
        self.extensionRegistry = extensionRegistry
        self.limits = limits
        self.seed = seed
        linked = try GesLinkedProgram(program, extensions: extensionRegistry, types: externalTypeRegistry, forFunctions: true)
        machine = GesFunctionMachine(limits: limits)
    }

    /// Prepares an exported function for repeated calls. Preparing one twice gives two independent functions, whose random
    /// states start alike when the caller has a seed.
    ///
    /// - Parameters:
    ///   - name: The function's name.
    ///   - labels: The argument labels in order, `_` for a positional one.
    ///   - stepLimit: The positive number of steps a call may execute, or nil for the caller's limit.
    /// - Returns: The prepared function.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for a step limit that is not positive, or `GesDynamicLinkError` when the Program
    ///   exports no such function (`link.missingExportedFunction`), when it needs a host (`link.functionNeedsHost`), when it reaches
    ///   an extension or external type the registries lack, or when it needs more registers or call depth than the limits allow.
    public func prepare(_ name: String, labels: [String] = [], stepLimit: Int? = nil) throws -> GesPreparedFunction {
        if let stepLimit, stepLimit <= 0 { throw GesApiError.invalidArgument("A step limit is positive.") }
        let function = try Self.find(program, name, labels)
        let signature = function.signatureID
        if function.needs == .host, let reason = function.needsReason {
            throw Self.linkError(program, GesDiagnosticCodes.linkFunctionNeedsHost, "The function \(signature) needs a host for \(reason).", signature, reason.sourceLocation)
        }
        try Self.checkLimits(program, function, limits)
        try linked.requireImports(function)
        // While a call runs the machine grows on demand instead.
        if !machine.isBusy { machine.vm.prepareCapacity(Int(function.binding.requiredRegisterCount)) }
        let start = seed.map { Self.functionSeed($0, signature) } ?? GesRandomGenerator.entropySeed()
        let random = GesRandomGenerator(seed: start, sequence: [], maxScopeDepth: limits.maxRandomScopeDepth)
        let sends = GesFunctionSends()
        let context = GesContext(sends: sends, random: random, limits: limits, extensions: extensionRegistry)
        return GesPreparedFunction(function, linked, machine, sends, context, stepLimit: stepLimit ?? max(0, limits.maxExecutionSteps))
    }

    static func checkLimits(_ program: GameEventScriptProgram, _ function: GesExportedFunction, _ limits: GesRuntimeLimits) throws {
        let signature = function.signatureID
        let registers = GesFunctionMachine.registerLimit(limits)
        if function.binding.requiredRegisterCount > registers {
            throw linkError(program, "link.requiredRegisterCountExceeded", "The function \(signature) requires \(function.binding.requiredRegisterCount) registers but the limit is \(registers).", signature)
        }
        let depth = GesFunctionMachine.callDepthLimit(limits)
        if function.binding.requiredCallStackDepth > depth {
            throw linkError(program, "link.requiredCallStackDepthExceeded", "The function \(signature) requires call-stack depth \(function.binding.requiredCallStackDepth) but the limit is \(depth).", signature)
        }
    }

    // An empty label is a positional argument.
    static func find(_ program: GameEventScriptProgram, _ name: String, _ given: [String]) throws -> GesExportedFunction {
        let labels = given.map { $0.isEmpty ? GesMessageSignature.unlabeledParameterName : $0 }
        if let function = program.exportedFunctions.first(where: { GesText.scalarEqual($0.name, name) && $0.labels.elementsEqual(labels, by: GesText.scalarEqual) }) { return function }
        let signature = name + "(" + labels.joined(separator: ",") + ")"
        throw linkError(program, GesDiagnosticCodes.linkMissingExportedFunction, "The program exports no function \(signature).", signature)
    }

    // FNV-1a 64 over the seed's eight bytes, lowest first, and the UTF-8 bytes of the signature (specs/HostRuntime.md#random-of-a-function).
    // A host puts the position of its program's load between them.
    static func functionSeed(_ seed: Int64, _ signature: String, position: Int64? = nil) -> Int64 {
        var hash: UInt64 = 14_695_981_039_346_656_037
        for index in 0..<8 { hash = (hash ^ (UInt64(bitPattern: seed) >> UInt64(index * 8) & 0xFF)) &* 1_099_511_628_211 }
        if let position { for index in 0..<8 { hash = (hash ^ (UInt64(bitPattern: position) >> UInt64(index * 8) & 0xFF)) &* 1_099_511_628_211 } }
        for byte in signature.utf8 { hash = (hash ^ UInt64(byte)) &* 1_099_511_628_211 }
        return Int64(bitPattern: hash)
    }

    private static func linkError(_ program: GameEventScriptProgram, _ code: String, _ message: String, _ symbol: String, _ location: GesSourceLocation? = nil) -> GesDynamicLinkError {
        GesDynamicLinkError(.init(phase: .link, code: code, message: message, symbol: symbol, sourceLocation: location, programName: program.moduleName))
    }
}
