// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

// The numeric limits of a Program (specs/BinaryFormat.md#numeric-limits), checked on the optimized code in one order in every
// port. A diagnostic points at the declaration of the routine that passes the limit, in the order of the Program's code, or at
// the first module where no routine does.
internal sealed partial class GesBinaryBuilder
{
    // Entries of each table, instructions, registers of a frame and debug symbols: indexes 0 to 65,534, as 0xFFFF is the sentinel.
    private const int MaxTableEntries = ushort.MaxValue;

    private GesSourceLocation? _moduleRange;

    // Where a limit no routine passes is reported: the first module.
    public GesBinaryBuilder WithModuleRange(GesSourceLocation? range)
    {
        _moduleRange = range;
        return this;
    }

    private GesCompileException LimitExceeded(string what, int limit, int routineId)
    {
        var routine = routineId == NoRoutineId ? null : _routines[routineId];
        return new GesCompileException(new GesDiagnostic(GesDiagnosticPhase.Compile, GesDiagnosticCodes.CompileNumericLimitExceeded,
            routine is null ? $"The program needs more than {limit} {what}, the limit of the program format." : $"'{routine.Name}' passes the limit of the program format of {limit} {what}.",
            routine?.Name, SourceLocation: routine is null ? _moduleRange : routine.SourceRange, ProgramName: _moduleName));
    }

    private void RequireInstructionLimit(IReadOnlyList<PlanItem> items)
    {
        // Labels are items too, so most programs need no count.
        if (items.Count <= MaxTableEntries) return;
        var count = 0;
        for (var index = 0; index < items.Count; index++)
            if (items[index].Instruction is { } instruction && ++count > MaxTableEntries)
                throw LimitExceeded("instructions", MaxTableEntries, instruction.RoutineId);
    }

    // RegisterLocals counts the locals in a signed word, and a frame has at most 65,535 registers.
    private void RequireFrameLimits(int[] localCounts)
    {
        RoutinePlan? first = null;
        foreach (var routine in _routines)
            if ((localCounts[routine.Id] > short.MaxValue || routine.ArgumentRegisters.Count + localCounts[routine.Id] > MaxTableEntries) && (first is null || CompareRoutinePlanForOutput(routine, first) < 0))
                first = routine;
        if (first is null) return;
        throw localCounts[first.Id] > short.MaxValue ? LimitExceeded("local registers in one frame", short.MaxValue, first.Id) : LimitExceeded("registers in one frame", MaxTableEntries, first.Id);
    }

    // The registers and the call depth a routine needs together with those it calls. A routine that calls one over the limit is over
    // it too, so the one reported calls none.
    private void RequireResourceLimits(IReadOnlyList<List<int>> calls, RoutineResourceRequirement[] requirements)
    {
        RoutinePlan? first = null;
        foreach (var routine in _routines)
            if (Exceeds(requirements[routine.Id]) && !calls[routine.Id].Exists(callee => Exceeds(requirements[callee])) && (first is null || CompareRoutinePlanForOutput(routine, first) < 0))
                first = routine;
        if (first is null) return;
        throw requirements[first.Id].RequiredRegisterCount > MaxTableEntries
            ? LimitExceeded("registers for a routine and the ones it calls", MaxTableEntries, first.Id)
            : LimitExceeded("nested calls", MaxTableEntries, first.Id);

        static bool Exceeds(RoutineResourceRequirement requirement) => requirement.RequiredRegisterCount > MaxTableEntries || requirement.RequiredCallStackDepth > MaxTableEntries;
    }

    private void RequireSymbolLimit(int count, IReadOnlyDictionary<int, ushort> registerMap)
    {
        if (count <= MaxTableEntries) return;
        var counts = new int[_routines.Count];
        foreach (var register in _registers)
            if (IsDebugSymbol(register) && registerMap.ContainsKey(register.Id))
                counts[register.RoutineId]++;
        var total = 0;
        foreach (var routine in OrderRoutinesForOutput())
            if ((total += counts[routine.Id]) > MaxTableEntries)
                throw LimitExceeded("debug symbols", MaxTableEntries, routine.Id);
    }

    // Each routine has at least two instructions, so only imports and declared stores pass this limit.
    private void RequireBindingLimit()
    {
        if (_binds.Count + _handleTypes.Count + _storeTypes.Count > MaxTableEntries) throw LimitExceeded("bindings", MaxTableEntries, NoRoutineId);
    }
}
