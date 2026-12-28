// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The runner needs threads and Dispatch; single-threaded targets such as WASI pump the Host directly.
#if canImport(Dispatch)

    import Dispatch
    import Foundation
    import GameEventScriptRuntime

    /// A runner-owned registration. All lifecycle access uses the same serialization gate as execution.
    public struct GesBridgeHostRunnerRegistration: Sendable {
        /// Stable identifier within the runner's owning host.
        public let registrationID: Int64
        private let owner: GesBridgeHostRunner

        fileprivate init(_ id: Int64, owner: GesBridgeHostRunner) {
            registrationID = id
            self.owner = owner
        }

        /// Reads whether the instance or subscription is still attached under the runner's gate.
        public var isAttached: Bool { owner.isAttached(registrationID) }
        /// Initialization result for a tracked Program, or nil while pending, detached, or for native subscriptions.
        public var startResult: GesStartResult? { owner.startResult(registrationID) }

        /// Idempotently detaches a registration under the serialization gate. Returns true only when this call removes it.
        @discardableResult public func detach() -> Bool { owner.detach(registrationID) }

        /// Prepares an exported function of the loaded Program for calls from any thread.
        ///
        /// - Parameters:
        ///   - name: The function's name.
        ///   - labels: The argument labels in order, `_` for a positional one.
        ///   - stepLimit: The positive number of steps a call may execute; the limit of the host by default.
        ///   - seed: The seed of the function's random state, derived from the host by default.
        /// - Returns: The function, whose calls take the runner's gate.
        /// - Throws: An API error if the runner is closed, the registration is a subscription or was detached, or `stepLimit` is
        ///   not positive; a `GesDynamicLinkError` if the Program exports no such function or it needs more registers or call depth
        ///   than the limits allow.
        public func prepareFunction(_ name: String, labels: [String] = [], stepLimit: Int? = nil, seed: Int64? = nil) throws -> GesBridgeFunction {
            try owner.prepareFunction(registrationID, name, labels, stepLimit, seed)
        }
    }

    /// An exported function of a Program loaded by a `GesBridgeHostRunner`. A call takes the runner's serialization gate, so any
    /// thread may call: it waits for a pump that runs, and what it sends is pumped after it.
    ///
    /// A call from inside the host, such as from a native handler on the runner's thread, is refused with
    /// `runtime.functionBusy`, like a call of the function itself (specs/HostRuntime.md#function-calls-of-a-host).
    public final class GesBridgeFunction: @unchecked Sendable {
        /// The function with its name, labels and needs.
        public let function: GesExportedFunction
        private let owner: GesBridgeHostRunner
        // Only the owner uses it, under its gate.
        fileprivate let prepared: GesPreparedFunction
        // Whether a call may leave work for the pump.
        fileprivate let mayTouchHost: Bool

        fileprivate init(_ prepared: GesPreparedFunction, owner: GesBridgeHostRunner) {
            function = prepared.function
            self.owner = owner
            self.prepared = prepared
            mayTouchHost = function.needs != .nothing || !function.extensionCalls.isEmpty
        }

        /// Calls the function and schedules a pump for what the call left to do.
        ///
        /// - Parameters:
        ///   - arguments: The arguments in the order of the labels.
        ///   - stepLimit: The positive number of steps this call may execute; the limit it was prepared with by default.
        /// - Returns: The status and what the function returned.
        /// - Throws: An API error if the runner is closed, the number of arguments differs from that of the labels or `stepLimit` is
        ///   not positive, or a `GesWireError` if an argument contains a handle that carries a ref.
        public func call(_ arguments: GesValue..., stepLimit: Int? = nil) throws -> GesFunctionResult { try owner.call(self, arguments, stepLimit) }

        /// Calls the function with the arguments of an array; otherwise as `call(_:stepLimit:)`.
        public func call(arguments: [GesValue], stepLimit: Int? = nil) throws -> GesFunctionResult { try owner.call(self, arguments, stepLimit) }
    }

    /// Owns a transferred Host and serializes all access. Ready hosts pump on a shared serial dispatcher.
    /// Start is explicit for a host still in its initial loading phase; recursive receives only enqueue.
    /// Callbacks, external objects and the Host must not be accessed outside the runner after transfer.
    public final class GesBridgeHostRunner: @unchecked Sendable {
        private let gate = NSRecursiveLock()
        private var host: GameEventScriptHost?
        private var instances: [Int64: GesProgramInstance] = [:]
        private var subscriptions: [Int64: GesSubscription] = [:]
        private var pumping = false
        private var result: GesExecutionResult?
        private var wakeup: DispatchWorkItem?
        private var scheduled = false
        private static let dispatcher = DispatchQueue(label: "GameEventScript shared dispatch pump")

        /// Transfers exclusive ownership. An already ready host schedules pending work; a loading host waits for start.
        public init(_ host: sending GameEventScriptHost) {
            self.host = host
            gate.lock()
            if host.isReady && !host.isIdle { schedule() }
            gate.unlock()
        }

        /// Last completed pump result, read under the serialization gate; nil before the first pump.
        public var lastResult: GesExecutionResult? { locked { result } }
        /// Whether the owned host has no active or queued work; true after close.
        public var isIdle: Bool { locked { host?.isIdle ?? true } }
        /// Whether the owned host successfully started; false after close.
        public var isReady: Bool { locked { host?.isReady ?? false } }

        /// The owned host's idle duration in whole microseconds, read under the runner gate; nil when not idle or closed.
        /// Reading never schedules work.
        public var idleDurationMicroseconds: Int64? { locked { host?.idleDurationMicroseconds } }

        /// Starts the initial Program group under the gate, then schedules ordinary queued work on success.
        ///
        /// - Throws: An API error if the runner is closed or host startup preconditions fail.
        public func start() throws -> GesStartResult {
            try locked {
                let host = try activeHost()
                let result = try host.start()
                if host.isReady && !host.isIdle { schedule() }
                return result
            }
        }

        fileprivate func startResult(_ id: Int64) -> GesStartResult? { locked { instances[id]?.startResult } }

        /// Transfers and enqueues a message under the gate, scheduling a pump when accepted.
        ///
        /// - Returns: Whether local delivery was accepted.
        /// - Throws: An API error if the runner is closed.
        @discardableResult public func receive(_ message: sending GameEventScriptMessage) throws -> Bool {
            try locked {
                let host = try activeHost()
                let accepted = try host.receive(message)
                if accepted { schedule() }
                return accepted
            }
        }

        /// Programs contain immutable transport data and remain reusable across independent runners.
        public func load(_ program: GameEventScriptProgram, priority: Int = 0) throws -> GesBridgeHostRunnerRegistration {
            try locked {
                let host = try activeHost()
                let instance = try host.load(program, priority: priority)
                instances[instance.registrationID] = instance
                if host.isReady && !host.isIdle { schedule() }
                return .init(instance.registrationID, owner: self)
            }
        }

        /// Transfers a native closure into the runner and registers an exact signature with optional tag filters.
        ///
        /// - Returns: A registration whose lifecycle uses the same gate as execution.
        /// - Throws: An API error if closed, or a registration validation error.
        public func subscribe(_ signature: GesMessageSignature, matchingTags: [String] = [], withoutTags: [String] = [], priority: Int = 0, handler: sending @escaping (GameEventScriptMessage, GesContext) throws -> Void) throws
            -> GesBridgeHostRunnerRegistration
        {
            try locked {
                let subscription = try activeHost().subscribe(signature, matchingTags: matchingTags, withoutTags: withoutTags, priority: priority, handler: handler)
                subscriptions[subscription.registrationID] = subscription
                return .init(subscription.registrationID, owner: self)
            }
        }

        fileprivate func prepareFunction(_ id: Int64, _ name: String, _ labels: [String], _ stepLimit: Int?, _ seed: Int64?) throws -> GesBridgeFunction {
            try locked {
                _ = try activeHost()
                guard let instance = instances[id] else { throw GesApiError.invalidOperation("The registration is no attached Program") }
                return try GesBridgeFunction(instance.prepareFunction(name, labels: labels, stepLimit: stepLimit, seed: seed), owner: self)
            }
        }

        fileprivate func call(_ function: GesBridgeFunction, _ arguments: [GesValue], _ stepLimit: Int?) throws -> GesFunctionResult {
            try locked {
                let host = try activeHost()
                let buffer = function.prepared.arguments
                if arguments.count != buffer.count { throw GesApiError.invalidArgument("\(function.function.signatureID) takes \(buffer.count) arguments, not \(arguments.count).") }
                for index in arguments.indices { buffer[index] = arguments[index] }
                defer { buffer.clear() }
                let result = try function.prepared.callWithArguments(stepLimit: stepLimit)
                if function.mayTouchHost && result.isCompleted && !host.isIdle { schedule() }
                return result
            }
        }

        /// Drains existing work; recursive pump requests are rejected before altering host state.
        @discardableResult public func runToCompletion() throws -> GesExecutionResult {
            try locked {
                guard !pumping else { throw GesApiError.invalidOperation("A runner cannot be pumped recursively") }
                try pump(activeHost())
                return result!
            }
        }

        /// Stops accepting work and releases the owned Host. A synchronous pump already running may finish.
        public func close() {
            locked {
                for instance in instances.values { instance.detach() }
                for subscription in subscriptions.values { subscription.unsubscribe() }
                instances.removeAll()
                subscriptions.removeAll()
                wakeup?.cancel()
                wakeup = nil
                host = nil
            }
        }

        fileprivate func isAttached(_ id: Int64) -> Bool { locked { instances[id]?.isAttached ?? subscriptions[id]?.isSubscribed ?? false } }

        fileprivate func detach(_ id: Int64) -> Bool {
            locked {
                if let instance = instances.removeValue(forKey: id) { return instance.detach() }
                return subscriptions.removeValue(forKey: id)?.unsubscribe() ?? false
            }
        }

        private func schedule() {
            wakeup?.cancel()
            wakeup = nil
            guard !scheduled else { return }
            scheduled = true
            Self.dispatcher.async { self.automaticPump() }
        }

        private func automaticPump() {
            locked {
                defer {
                    scheduled = false
                    if let host, host.isReady && !host.isIdle {
                        if result?.state == .waiting, let delay = host.nextMessageDelay {
                            // The wake-up retains the runner, as immediate work and the C# timer do, so delayed work is not dropped
                            // with the last outside reference; close() cancels it.
                            let work = DispatchWorkItem { self.locked { self.schedule() } }
                            wakeup = work
                            Self.dispatcher.asyncAfter(deadline: .now() + .microseconds(Int(clamping: min(delay, 86_400_000_000))), execute: work)
                        } else {
                            schedule()
                        }
                    }
                }
                guard let host, host.isReady, !host.isIdle else { return }
                // A valid ready host cannot fail the pump API preconditions under this gate.
                do { try pump(host) } catch { return }
            }
        }

        private func pump(_ host: GameEventScriptHost) throws {
            guard !pumping else { return }
            pumping = true
            defer { pumping = false }
            result = try host.runToCompletion()
        }

        private func activeHost() throws -> GameEventScriptHost {
            guard let host else { throw GesApiError.invalidOperation("The runner is closed") }
            return host
        }

        private func locked<T>(_ body: () throws -> T) rethrows -> T {
            gate.lock()
            defer { gate.unlock() }
            return try body()
        }
    }

#endif
