// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace GameEventScript.Api;

/// <summary>
/// Native code that hears the changes of one handle type the host owns (specs/HostRuntime.md#store-listeners): after each
/// commit that changed the type and after each batch a native source reported.
/// </summary>
public interface IGesStoreListener
{
    /// <summary>
    /// Receives the entries one commit or one reported batch created, changed and removed, each in application order. The
    /// lists belong to the host and are valid only during the call.
    /// </summary>
    /// <param name="typeName">The type the listener was registered for.</param>
    /// <param name="created">The keys of the created entries.</param>
    /// <param name="changed">The keys of the changed entries.</param>
    /// <param name="removed">The keys of the removed entries.</param>
    void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed);
}
