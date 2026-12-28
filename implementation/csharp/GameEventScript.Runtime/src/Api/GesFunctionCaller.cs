// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>
/// Calls the functions a program exports with <c>export function</c>, without a host. It runs functions that need nothing and,
/// with a receiver for their messages, functions that need a context (<see cref="GesFunctionNeeds"/>).
/// </summary>
/// <remarks>
/// Several callers, also on different threads, may share one program. One caller, with everything it prepared, is used by one
/// thread at a time. It touches no host, so a native handler or an extension may use it while a host runs.
/// </remarks>
public sealed class GesFunctionCaller
{
    private readonly IGesExtensionRegistry _extensionRegistry;
    private readonly GesRuntimeLimits _limits;
    private readonly long? _seed;
    private readonly GesLinkedProgram _linked;
    private readonly GesFunctionMachine _machine;

    /// <summary>Creates a caller for a program.</summary>
    /// <param name="program">The program whose exported functions are called.</param>
    /// <param name="extensionRegistry">The extension functions, or <see langword="null"/> for none. One that is missing matters only when a function that reaches it is prepared.</param>
    /// <param name="externalTypeRegistry">The external types, or <see langword="null"/> for none; missing ones are treated alike.</param>
    /// <param name="limits">The runtime limits of each call, or <see langword="null"/> for the defaults. <see cref="GesRuntimeLimits.MaxExecutionSteps"/> is the step limit of a function prepared without one.</param>
    /// <param name="seed">The seed the random state of each function derives from, or <see langword="null"/> for a random one.</param>
    /// <exception cref="ArgumentNullException"><paramref name="program"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesProgramFormatException">The program is invalid.</exception>
    /// <exception cref="GesDynamicLinkException">A registry returned a constructor of another signature.</exception>
    public GesFunctionCaller(GameEventScriptProgram program, IGesExtensionRegistry? extensionRegistry = null, IGesExternalTypeRegistry? externalTypeRegistry = null, GesRuntimeLimits? limits = null, long? seed = null)
    {
        Program = program ?? throw new ArgumentNullException(nameof(program));
        program.EnsureValid();
        _extensionRegistry = extensionRegistry ?? GesEmptyExtensionRegistry.Instance;
        _limits = limits ?? GesRuntimeLimits.Default;
        _seed = seed;
        _linked = new GesLinkedProgram(program, _extensionRegistry, externalTypeRegistry ?? GesEmptyExternalTypeRegistry.Instance, forFunctions: true);
        _machine = new GesFunctionMachine(_limits);
    }

    /// <summary>Gets the program whose functions are called.</summary>
    public GameEventScriptProgram Program { get; }

    /// <summary>
    /// Prepares an exported function for repeated calls. Preparing one twice gives two independent functions, whose random
    /// states start alike when the caller has a seed.
    /// </summary>
    /// <param name="name">The function's name.</param>
    /// <param name="labels">The argument labels in order, <c>_</c> or <see langword="null"/> for a positional one; <see langword="null"/> for no arguments.</param>
    /// <param name="stepLimit">The positive number of steps a call may execute, or <see langword="null"/> for the caller's limit.</param>
    /// <returns>The prepared function.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesDynamicLinkException">
    /// The program exports no such function (<c>link.missingExportedFunction</c>), it needs a host (<c>link.functionNeedsHost</c>),
    /// it reaches an extension or external type the registries lack, or it needs more registers or call depth than the limits allow.
    /// </exception>
    public GesPreparedFunction Prepare(string name, IReadOnlyList<string?>? labels = null, int? stepLimit = null)
    {
        _ = name ?? throw new ArgumentNullException(nameof(name));
        if (stepLimit <= 0) throw new ArgumentOutOfRangeException(nameof(stepLimit), "A step limit is positive.");
        var function = Find(Program, name, labels);
        if (function.Needs == GesFunctionNeeds.Host)
            throw LinkError(Program, GesDiagnosticCodes.LinkFunctionNeedsHost, $"The function {function.SignatureId} needs a host for {function.NeedsReason}.", function.SignatureId, function.NeedsReason!.SourceLocation);
        CheckLimits(Program, function, _limits);
        _linked.RequireImports(function);
        // While a call runs the machine grows on demand instead.
        if (!_machine.IsBusy) _machine.Vm.PrepareCapacity(function.Binding.RequiredRegisterCount);
        var random = _seed is { } seed
            ? GesRandomGenerator.FromSeedForHost(FunctionSeed(seed, function.SignatureId), _limits.MaxRandomScopeDepth)
            : GesRandomGenerator.CreateForHost(_limits.MaxRandomScopeDepth);
        var sends = new GesFunctionSends();
        return new GesPreparedFunction(function, _linked, _machine, sends, new GesContext(sends, random, _limits, _extensionRegistry), stepLimit ?? Math.Max(0, _limits.MaxExecutionSteps));
    }

    internal static void CheckLimits(GameEventScriptProgram program, GesExportedFunction function, GesRuntimeLimits limits)
    {
        var binding = function.Binding;
        var registers = GesFunctionMachine.RegisterLimit(limits);
        if (binding.RequiredRegisterCount > registers)
            throw LinkError(program, GesDiagnosticCodes.LinkRequiredRegisterCountExceeded, $"The function {function.SignatureId} requires {binding.RequiredRegisterCount} registers but the limit is {registers}.", function.SignatureId);
        var depth = GesFunctionMachine.CallDepthLimit(limits);
        if (binding.RequiredCallStackDepth > depth)
            throw LinkError(program, GesDiagnosticCodes.LinkRequiredCallStackDepthExceeded, $"The function {function.SignatureId} requires call-stack depth {binding.RequiredCallStackDepth} but the limit is {depth}.", function.SignatureId);
    }

    internal static GesExportedFunction Find(GameEventScriptProgram program, string name, IReadOnlyList<string?>? labels)
    {
        var count = labels?.Count ?? 0;
        foreach (var function in program.ExportedFunctions)
        {
            if (!string.Equals(function.Name, name, StringComparison.Ordinal) || function.Labels.Count != count) continue;
            var index = 0;
            while (index < count && string.Equals(function.Labels[index], string.IsNullOrEmpty(labels![index]) ? GesMessageSignature.UnlabeledParameterName : labels[index], StringComparison.Ordinal)) index++;
            if (index == count) return function;
        }

        var signature = new StringBuilder(name).Append('(');
        for (var index = 0; index < count; index++) signature.Append(index > 0 ? "," : "").Append(string.IsNullOrEmpty(labels![index]) ? GesMessageSignature.UnlabeledParameterName : labels[index]);
        signature.Append(')');
        throw LinkError(program, GesDiagnosticCodes.LinkMissingExportedFunction, $"The program exports no function {signature}.", signature.ToString());
    }

    // FNV-1a 64 over the seed's eight bytes, lowest first, and the UTF-8 bytes of the signature (specs/HostRuntime.md#random-of-a-function).
    // A host puts the position of its program's load between them.
    internal static long FunctionSeed(long seed, string signature, long? position = null)
    {
        const ulong prime = 1099511628211;
        var hash = 14695981039346656037;
        unchecked
        {
            for (var index = 0; index < 8; index++) hash = (hash ^ (byte)(seed >> (index * 8))) * prime;
            for (var index = 0; position is { } load && index < 8; index++) hash = (hash ^ (byte)(load >> (index * 8))) * prime;
            foreach (var value in Encoding.UTF8.GetBytes(signature)) hash = (hash ^ value) * prime;
            return (long)hash;
        }
    }

    private static GesDynamicLinkException LinkError(GameEventScriptProgram program, string code, string message, string symbol, GesSourceLocation? location = null)
        => new(new GesDiagnostic(GesDiagnosticPhase.Link, code, message, symbol, SourceLocation: location, ProgramName: program.ModuleName));
}
