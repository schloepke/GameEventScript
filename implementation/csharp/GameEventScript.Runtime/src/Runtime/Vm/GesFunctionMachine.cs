// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;

namespace GameEventScript.Runtime.Vm;

// The machine that runs calls of exported functions one at a time. A caller without a host owns one for all functions it
// prepares; it keeps its storage and drops every reference after a call.
internal sealed class GesFunctionMachine(GesRuntimeLimits limits, bool withoutHost)
{
    internal static int RegisterLimit(GesRuntimeLimits limits)
        => Math.Min(ushort.MaxValue, limits.MaxRegisterValues > 0 ? limits.MaxRegisterValues : GameEventScriptHost.DefaultRegisterLimit);

    internal static int CallDepthLimit(GesRuntimeLimits limits) => Math.Min(ushort.MaxValue, Math.Max(0, limits.MaxCallDepth));

    internal GesVirtualMachine Vm { get; } = new((ushort)RegisterLimit(limits), (ushort)CallDepthLimit(limits)) { WithoutHost = withoutHost };

    // Set from the first argument of a call until its sends are released.
    internal bool IsBusy { get; set; }
}
