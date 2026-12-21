// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Native code that hears the changes of one handle type the host owns (specs/HostRuntime.md#store-listeners): after
/// each commit that changed the type and after each batch a native source reported.
public protocol GesStoreListener: AnyObject {
    /// Receives the entries one commit or one reported batch created, changed and removed, each in application order.
    ///
    /// - Parameters:
    ///   - typeName: The type the listener was registered for.
    ///   - created: The keys of the created entries.
    ///   - changed: The keys of the changed entries.
    ///   - removed: The keys of the removed entries.
    /// - Throws: Any error, which the host reports to the observer as `runtime.storeListenerFailure` while the commit stands;
    ///   a `GesFatalRuntimeError` ends the running handler.
    func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws
}
