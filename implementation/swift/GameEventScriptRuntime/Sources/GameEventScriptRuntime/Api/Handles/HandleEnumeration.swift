// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The entries a resolver enumerates for a store read, taken one at a time and able to fail mid-way
/// (specs/HostRuntime.md#stores); the counterpart of the C# `IEnumerable` that `IGesHandleResolver.Enumerate` returns.
///
/// The host calls `next()` only on its serial path and releases the enumeration as soon as the read no longer needs it:
/// when it is complete, fails, ends early or the handler invocation ends. Releasing it is the end of the enumeration, so a
/// source frees what it holds in the deinitializer of an object the closure captures. Copies share one position: `next()`
/// on any copy advances them all, so a source hands the enumeration only to the host.
public struct GesHandleEnumeration {
    private let nextEntry: () throws -> (handle: GesHandle, state: GesValue)?

    /// Creates an enumeration that asks a closure for each next entry.
    ///
    /// - Parameter next: Returns the next entry in key order, nil after the last one; a thrown error ends the read with
    ///   `runtime.handleResolveFailed`, a `GesFatalRuntimeError` with its own diagnostic. It is not called again after it
    ///   returned nil or threw.
    public init(_ next: @escaping () throws -> (handle: GesHandle, state: GesValue)?) {
        nextEntry = next
    }

    /// Creates an enumeration of a sequence's entries, which the host takes lazily as the read reaches them.
    ///
    /// - Parameter entries: The entries in key order.
    public init<S: Sequence>(_ entries: S) where S.Element == (handle: GesHandle, state: GesValue) {
        var iterator = entries.makeIterator()
        nextEntry = { iterator.next() }
    }

    /// The next entry.
    ///
    /// - Returns: The next entry in key order, or nil after the last one.
    /// - Throws: The error of the source, which the host turns into `runtime.handleResolveFailed`.
    public func next() throws -> (handle: GesHandle, state: GesValue)? { try nextEntry() }
}
