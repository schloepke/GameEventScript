// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Tests.Native.Network;

/// <summary>
/// The tests run in parallel on threads of the pool and poll while the sockets' continuations wait for a free one. On a
/// machine with few processors the pool adds threads so slowly that a session could time out.
/// </summary>
[TestClass]
public static class GesNetworkSocketTestAssembly
{
    [AssemblyInitialize]
    public static void Start(TestContext context)
    {
        ThreadPool.GetMinThreads(out var workers, out var completions);
        ThreadPool.SetMinThreads(Math.Max(workers, 64), completions);
    }
}
