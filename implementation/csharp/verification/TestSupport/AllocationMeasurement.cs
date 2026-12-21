// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Tests.Native;

internal static class AllocationMeasurement
{
    // The per-thread counter subtracts the unused rest of the thread's allocation context. While parallel tests allocate,
    // the runtime can retire that context without a counted collection, which adds up to one allocation quantum (8 KB)
    // to the counter of a thread that allocates nothing. A blocking collection first retires the context itself, so
    // the measured action starts without a rest that could be added; any allocation in it still counts in full.
    internal static long MeasureBytes(Action action)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
