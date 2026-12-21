// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GameEventScriptHost {
    /// The number of handle states the host holds across handlers (specs/HostRuntime.md#state-cache), at most the limit of
    /// ``GesHostBuilder/withHandleCacheLimit(_:)`` apart from the states a running or paused handler read.
    public var handleCacheCount: Int { handleCache.count }

    /// How many held handle states the host has dropped for its limit since it was built.
    public var handleCacheEvictions: Int64 { handleCache.evictions }

    /// Drops every handle state the host holds across handlers, so the next read of each object asks its resolver without a
    /// held version (specs/HostRuntime.md#state-cache). A running or paused handler keeps the states it has read.
    public func forgetHandleStates() { handleCache.clear() }

    /// Drops the handle states of one type the host holds across handlers.
    ///
    /// - Parameter typeName: The handle type name without `@`.
    public func forgetHandleStates(of typeName: String) { handleCache.forget(ofType: typeName) }

    /// Drops the handle states of one object the host holds across handlers, of every projection and party.
    ///
    /// - Parameter handle: A handle of the object; its version and view do not matter.
    public func forgetHandleStates(of handle: GesHandle) { handleCache.forget(handle) }
}
