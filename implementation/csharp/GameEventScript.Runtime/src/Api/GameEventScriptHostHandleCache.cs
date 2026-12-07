// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    // The states the host holds across handler invocations (specs/HostRuntime.md#state-cache).
    internal GesHandleCache HandleCache { get; init; } = new(GesHandleCache.DefaultLimit);

    /// <summary>
    /// Gets the number of handle states the host holds across handlers (specs/HostRuntime.md#state-cache), at most the limit
    /// of <see cref="GesHostBuilder.WithHandleCacheLimit(int)"/> apart from the states a running or paused handler read.
    /// </summary>
    public int HandleCacheCount => HandleCache.Count;

    /// <summary>Gets how many held handle states the host has dropped for its limit since it was built.</summary>
    public long HandleCacheEvictions => HandleCache.Evictions;

    /// <summary>
    /// Drops every handle state the host holds across handlers, so the next read of each object asks its resolver without a
    /// held version (specs/HostRuntime.md#state-cache). A running or paused handler keeps the states it has read.
    /// </summary>
    public void ForgetHandleStates() => HandleCache.Clear();

    /// <summary>Drops the handle states of one type the host holds across handlers.</summary>
    /// <param name="typeName">The handle type name without <c>@</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> is <see langword="null"/>.</exception>
    public void ForgetHandleStates(string typeName) => HandleCache.Forget(typeName ?? throw new ArgumentNullException(nameof(typeName)));

    /// <summary>Drops the handle states of one object the host holds across handlers, of every projection and party.</summary>
    /// <param name="handle">A handle of the object; its version and view do not matter.</param>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is <see langword="null"/>.</exception>
    public void ForgetHandleStates(GesHandle handle) => HandleCache.Forget(handle ?? throw new ArgumentNullException(nameof(handle)));
}
