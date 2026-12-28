// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// What an exported function needs from the one that calls it (specs/ProgramModel.md#exported-functions). It covers the
/// function's script code and that of every function it calls, not what extension functions do.
public enum GesFunctionNeeds: UInt8, Sendable {
    /// The function only computes: a ``GesFunctionCaller`` runs it with nothing else.
    case nothing = 0
    /// The function sends with `emit` or `publish` at once: a call without a host needs a receiver.
    case context = 1
    /// The function uses what only a host has, such as stores, transactions, handles' states, timers or its library.
    case host = 2
}

/// The kinds of causes why an exported function needs a context or a host.
public enum GesFunctionNeedsCause: UInt8, Sendable {
    /// An `emit` or `publish` without a delay, a name or a condition; the only cause that needs just a context.
    case send = 0
    /// A send with a delay.
    case delayedSend = 1
    /// A send with a name.
    case namedSend = 2
    /// A send that waits for a condition.
    case deferredSend = 3
    /// A `cancel`.
    case cancel = 4
    /// A `subscribe` or `unsubscribe`.
    case subscription = 5
    /// A `transaction` block.
    case transaction = 6
    /// A read of a store, such as its count, keys, values or entries.
    case storeRead = 7
    /// A read of the state or of the resolver of the object a handle names.
    case handleRead = 8
    /// A call of the library of GES, `:host.…`, which also gives the wall clock.
    case hostExtension = 9
}

/// The first cause why an exported function needs a context or a host, in the order of the code it runs.
public struct GesFunctionNeedsReason: Sendable, CustomStringConvertible {
    /// The kind of the cause.
    public let cause: GesFunctionNeedsCause
    /// The address of the causing instruction, which may belong to a function the exported one calls.
    public let codeAddress: UInt16
    /// What the cause names: the message of a send, the type of a store with `@`, the member read through a handle or the
    /// signature of a library call; nil when it names nothing.
    public let symbol: String?
    /// The place in the source, or nil when the Program has no SourceMap that covers it.
    public let sourceLocation: GesSourceLocation?

    /// Describes the cause with its symbol and place for messages; the text is not a portable comparison value.
    public var description: String {
        var what =
            switch cause {
            case .send: "a send"
            case .delayedSend: "a delayed send"
            case .namedSend: "a named send"
            case .deferredSend: "a deferred send"
            case .cancel: "a cancel"
            case .subscription: "a subscription"
            case .transaction: "a transaction"
            case .storeRead: "a store read"
            case .handleRead: "a read through a handle"
            case .hostExtension: "a call of the host library"
            }
        if let symbol { what += " of " + symbol }
        guard let location = sourceLocation, let line = location.line else { return what }
        what += " at \(location.sourceName):\(line)"
        if let column = location.column { what += ":\(column)" }
        return what
    }
}

/// A function a Program exports to the application with `export function`, as ``GameEventScriptProgram/exportedFunctions`` lists
/// it. What it needs is derived from its code and never stored in a `.gesb` file.
public struct GesExportedFunction: Sendable, CustomStringConvertible {
    /// The function's name.
    public let name: String
    /// The argument labels in order, `_` for a positional one.
    public let labels: [String]
    /// The canonical identity `name(label,...)`.
    public let signatureID: String
    /// What a call needs besides the Program.
    public let needs: GesFunctionNeeds
    /// The first cause of ``needs``, or nil when the function needs nothing.
    public let needsReason: GesFunctionNeedsReason?
    // The entry point with its resource requirements.
    let binding: GesBindingSegment.Entry
    private let analysis: GesFunctionNeedsAnalysis
    private let routine: Int

    init(analysis: GesFunctionNeedsAnalysis, routine: Int, name: String, labels: [String], binding: GesBindingSegment.Entry, needs: GesFunctionNeeds, reason: GesFunctionNeedsReason?) {
        self.analysis = analysis
        self.routine = routine
        self.name = name
        self.labels = labels
        signatureID = name + "(" + labels.joined(separator: ",") + ")"
        self.binding = binding
        self.needs = needs
        needsReason = reason
    }

    /// The extension functions the function reaches, itself or through functions it calls, in the Program's binding order.
    /// ``needs`` says nothing about what their native code does. Each read walks the code the function reaches.
    public var extensionCalls: [GesExtensionReference] { analysis.extensionCalls(routine) }

    /// The signature, ``signatureID``.
    public var description: String { signatureID }

    // The IDs of the extension or external type bindings the function reaches, in ascending order.
    func reachedBinds(_ kind: GesBinaryBindKind) -> [UInt16] { analysis.reachedBinds(routine, kind) }
}
