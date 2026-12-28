// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;

namespace GameEventScript.Runtime.Vm;

// The machine that runs calls of exported functions one at a time. A caller without a host owns one for all functions it
// prepares, and a host one beside that of its handlers; it keeps its storage and drops every reference after a call.
internal sealed class GesFunctionMachine
{
    internal GesFunctionMachine(GesRuntimeLimits limits) => Vm = new((ushort)RegisterLimit(limits), (ushort)CallDepthLimit(limits)) { WithoutHost = true };

    internal GesFunctionMachine(GesRuntimeLimits limits, GesHandleCache handleCache, bool modelChecks)
        => Vm = new((ushort)RegisterLimit(limits), (ushort)CallDepthLimit(limits)) { RunsCalls = true, HandleCache = handleCache, ModelChecks = modelChecks };

    internal static int RegisterLimit(GesRuntimeLimits limits)
        => Math.Min(ushort.MaxValue, limits.MaxRegisterValues > 0 ? limits.MaxRegisterValues : GameEventScriptHost.DefaultRegisterLimit);

    internal static int CallDepthLimit(GesRuntimeLimits limits) => Math.Min(ushort.MaxValue, Math.Max(0, limits.MaxCallDepth));

    internal GesVirtualMachine Vm { get; }

    // Set from the first argument of a call until its sends are released.
    internal bool IsBusy { get; set; }
}
