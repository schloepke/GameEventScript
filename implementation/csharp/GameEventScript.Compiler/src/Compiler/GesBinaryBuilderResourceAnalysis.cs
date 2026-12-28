// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Compiler;

internal sealed partial class GesBinaryBuilder
{
    private static GesCompileException CompileFailure(string code, string message, string? symbol = null, GesSourceLocation? location = null) => new(new GesDiagnostic(GesDiagnosticPhase.Compile, code, message, symbol, SourceLocation: location));

    private ProgramResourceAnalysis AnalyzeProgramResources(IReadOnlyList<PlanItem> items, RegisterAllocationResult registerAllocation)
    {
        if (_routines.Count == 0) return new ProgramResourceAnalysis([], [], 0, 0);

        var routineByEntryLabel = new int[_labels.Count];
        Array.Fill(routineByEntryLabel, NoRoutineId);
        var recordRoutineByName = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var routine in _routines)
        {
            routineByEntryLabel[routine.EntryLabel.Id] = routine.Id;
            if (routine.Kind == GesBinaryBindKind.Record) recordRoutineByName.Add(routine.Name, routine.Id);
        }

        var calls = new List<int>[_routines.Count];
        var maximumStageCounts = new int[_routines.Count];
        var currentStageCounts = new int[_routines.Count];
        for (var index = 0; index < calls.Length; index++) calls[index] = [];
        // The first instruction of each routine that a change request handler must not reach, as a plan item index.
        int[]? forbidden = null;

        for (var itemIndex = 0; itemIndex < items.Count; itemIndex++)
        {
            if (items[itemIndex].Instruction is not { } instruction || instruction.RoutineId == NoRoutineId) continue;

            var routineId = instruction.RoutineId;
            if (GesProgramCallGraphValidator.IsForbiddenInChangeRequest(instruction.OpCode))
            {
                if (forbidden is null) Array.Fill(forbidden = new int[_routines.Count], -1);
                if (forbidden[routineId] < 0) forbidden[routineId] = itemIndex;
            }

            if (IsStageOpcode(instruction.OpCode))
            {
                var stageCount = ++currentStageCounts[routineId];
                if (stageCount > maximumStageCounts[routineId]) maximumStageCounts[routineId] = stageCount;
            }

            switch (instruction.OpCode)
            {
                case GesBytecodeOpCode.Call:
                    AddCallByEntryLabel(calls[routineId], instruction.Y, routineByEntryLabel, _routines[routineId].Name);
                    currentStageCounts[routineId] = 0;
                    break;
                case GesBytecodeOpCode.CreateRecord:
                    AddRecordConstructorCall(calls[routineId], instruction.X, routineByEntryLabel, _routines[routineId].Name);
                    currentStageCounts[routineId] = 0;
                    break;
                case GesBytecodeOpCode.CastCustom:
                    if (instruction.Y.Kind == GesOperandKind.Text && instruction.Y.TextValue is { } typeName && recordRoutineByName.TryGetValue(typeName, out var recordRoutineId)) AddUniqueCall(calls[routineId], recordRoutineId);
                    break;
                default:
                    if (ClearsStage(instruction.OpCode)) currentStageCounts[routineId] = 0;
                    break;
            }
        }

        var order = OrderRoutineDependencies(calls);
        if (forbidden is not null) RejectForbiddenInChangeRequest(items, calls, forbidden);
        var routineRequirements = new RoutineResourceRequirement[_routines.Count];
        foreach (var routineId in order) routineRequirements[routineId] = CalculateRoutineRequirement(routineId, calls, maximumStageCounts, registerAllocation, routineRequirements);

        var bindRequirements = new RoutineResourceRequirement[_binds.Count];
        var requiredRegisterCount = 0;
        var requiredCallStackDepth = 0;
        foreach (var routine in _routines)
        {
            if (routine.Kind is not (GesBinaryBindKind.MessageHandler or GesBinaryBindKind.MessageNameHandler or GesBinaryBindKind.ChangeRequestHandler or GesBinaryBindKind.ExportedFunction) || routine.Bind is not { } bind) continue;
            var requirement = routineRequirements[routine.Id];
            bindRequirements[bind.Id] = requirement;
            requiredRegisterCount = Math.Max(requiredRegisterCount, requirement.RequiredRegisterCount);
            requiredCallStackDepth = Math.Max(requiredCallStackDepth, requirement.RequiredCallStackDepth);
        }

        return new ProgramResourceAnalysis(routineRequirements, bindRequirements, ToResourceUShort(requiredRegisterCount, "program register requirement"), ToResourceUShort(requiredCallStackDepth, "program call-stack requirement"));
    }

    // The Syntax validator reports what a change request handler's own body writes, sends or draws; this finds the same
    // in the functions, predicates and record constructors it calls (specs/Language.md#change-requests).
    private void RejectForbiddenInChangeRequest(IReadOnlyList<PlanItem> items, IReadOnlyList<List<int>> calls, int[] forbidden)
    {
        var visited = new bool[_routines.Count];
        var pending = new Stack<int>();
        foreach (var handler in _routines)
        {
            if (handler.Kind != GesBinaryBindKind.ChangeRequestHandler || visited[handler.Id]) continue;
            visited[handler.Id] = true;
            pending.Push(handler.Id);
            while (pending.Count > 0)
            {
                var routineId = pending.Pop();
                if (forbidden[routineId] >= 0)
                {
                    var opCode = items[forbidden[routineId]].Instruction!.OpCode;
                    var what = opCode switch
                    {
                        >= GesBytecodeOpCode.TransactionBegin and <= GesBytecodeOpCode.TransactionCommit or GesBytecodeOpCode.TransactionDefaults
                            or GesBytecodeOpCode.TransactionPath => "writes stores",
                        GesBytecodeOpCode.Chance or >= GesBytecodeOpCode.RandomTake and <= GesBytecodeOpCode.RandomPop or GesBytecodeOpCode.CreateDice or
                            >= GesBytecodeOpCode.OneRandom and <= GesBytecodeOpCode.TakeWeighted or GesBytecodeOpCode.Shuffle => "draws random values",
                        _ => "sends messages",
                    };
                    throw new GesCompileException(new GesDiagnostic(GesDiagnosticPhase.Validate, GesDiagnosticCodes.ValidateForbiddenInChangeRequest,
                        $"The change request handler for '@{handler.Name}' calls '{_routines[routineId].Name}', which {what}.", _routines[routineId].Name,
                        SourceLocation: items[forbidden[routineId]].SourceRange));
                }

                foreach (var callee in calls[routineId])
                {
                    if (visited[callee]) continue;
                    visited[callee] = true;
                    pending.Push(callee);
                }
            }
        }
    }

    private void AddCallByEntryLabel(List<int> calls, GesOperand operand, int[] routineByEntryLabel, string callerName)
    {
        if (operand.Kind != GesOperandKind.Label || operand.LabelRef.Id < 0 || operand.LabelRef.Id >= routineByEntryLabel.Length || routineByEntryLabel[operand.LabelRef.Id] == NoRoutineId)
            throw CompileFailure(GesDiagnosticCodes.CompileInvalidResourceMetadata, $"Routine '{callerName}' calls an address that is not a routine entry point.");

        AddUniqueCall(calls, routineByEntryLabel[operand.LabelRef.Id]);
    }

    private void AddRecordConstructorCall(List<int> calls, GesOperand operand, int[] routineByEntryLabel, string callerName)
    {
        if (operand.Kind != GesOperandKind.Bind || operand.BindRef.Id < 0 || operand.BindRef.Id >= _binds.Count || _binds[operand.BindRef.Id] is not { Kind: GesBinaryBindKind.Record, EntryLabel: { } entryLabel } ||
            routineByEntryLabel[entryLabel.Id] == NoRoutineId)
            throw CompileFailure(GesDiagnosticCodes.CompileInvalidResourceMetadata, $"Routine '{callerName}' references an invalid record-constructor call target.");

        AddUniqueCall(calls, routineByEntryLabel[entryLabel.Id]);
    }

    private static void AddUniqueCall(List<int> calls, int calleeRoutineId)
    {
        if (!calls.Contains(calleeRoutineId)) calls.Add(calleeRoutineId);
    }

    private List<int> OrderRoutineDependencies(IReadOnlyList<List<int>> calls)
    {
        var visitStates = new byte[_routines.Count];
        var ordered = new List<int>(_routines.Count);
        var pending = new List<(int RoutineId, int NextCall)>();
        for (var root = 0; root < _routines.Count; root++)
        {
            if (visitStates[root] != 0) continue;
            visitStates[root] = 1;
            pending.Add((root, 0));
            while (pending.Count > 0)
            {
                var (routineId, nextCall) = pending[^1];
                if (nextCall == calls[routineId].Count)
                {
                    pending.RemoveAt(pending.Count - 1);
                    visitStates[routineId] = 2;
                    ordered.Add(routineId);
                    continue;
                }

                pending[^1] = (routineId, nextCall + 1);
                var callee = calls[routineId][nextCall];
                if (visitStates[callee] == 2) continue;
                if (visitStates[callee] == 1)
                {
                    var cycleStart = 0;
                    while (pending[cycleStart].RoutineId != callee) cycleStart++;
                    var names = new string[pending.Count - cycleStart + 1];
                    for (var index = cycleStart; index < pending.Count; index++) names[index - cycleStart] = _routines[pending[index].RoutineId].Name;
                    names[^1] = _routines[callee].Name;
                    // At the declaration of the cycle's routine that comes first in the sources, independent of traversal order.
                    GesSourceLocation? first = null;
                    for (var index = cycleStart; index < pending.Count; index++)
                        if (_routines[pending[index].RoutineId].SourceRange is { } range && (first is null || CompareSourcePositions(range, first) < 0))
                            first = range;
                    throw CompileFailure(GesDiagnosticCodes.CompileCyclicCallGraph, "Recursive calls are not allowed. Cyclic call path: " + string.Join(" -> ", names) + ".", location: first);
                }

                visitStates[callee] = 1;
                pending.Add((callee, 0));
            }
        }

        return ordered;
    }

    private static int CompareSourcePositions(GesSourceLocation left, GesSourceLocation right)
    {
        var source = (left.SourceId ?? 0).CompareTo(right.SourceId ?? 0);
        if (source != 0) return source;
        var line = (left.Line ?? 0).CompareTo(right.Line ?? 0);
        return line != 0 ? line : (left.Column ?? 0).CompareTo(right.Column ?? 0);
    }

    private RoutineResourceRequirement CalculateRoutineRequirement(int routineId, IReadOnlyList<List<int>> calls, int[] maximumStageCounts, RegisterAllocationResult registerAllocation, RoutineResourceRequirement[] requirements)
    {
        var routine = _routines[routineId];
        var frameRegisterCount = routine.ArgumentRegisters.Count + registerAllocation.RoutineLocalCounts[routineId];
        var requiredRegisterCount = frameRegisterCount + maximumStageCounts[routineId];
        var requiredCallStackDepth = 0;
        foreach (var calleeId in calls[routineId])
        {
            var callee = requirements[calleeId];
            requiredRegisterCount = Math.Max(requiredRegisterCount, frameRegisterCount + callee.RequiredRegisterCount);
            requiredCallStackDepth = Math.Max(requiredCallStackDepth, 1 + callee.RequiredCallStackDepth);
        }

        return new RoutineResourceRequirement(ToResourceUShort(requiredRegisterCount, $"register requirement of routine '{routine.Name}'"), ToResourceUShort(requiredCallStackDepth, $"call-stack requirement of routine '{routine.Name}'"));
    }

    private static ushort ToResourceUShort(int value, string name)
        => value is < 0 or > ushort.MaxValue
            ? throw CompileFailure(GesDiagnosticCodes.CompileInvalidResourceMetadata, $"The {name} is {value}, but portable GameEventScript resource metadata is limited to {ushort.MaxValue}.")
            : checked((ushort)value);

    private static bool IsStageOpcode(GesBytecodeOpCode opcode)
        => opcode is GesBytecodeOpCode.StageRegister or GesBytecodeOpCode.StageNothing or GesBytecodeOpCode.StageTrue or GesBytecodeOpCode.StageFalse or GesBytecodeOpCode.StageInteger or GesBytecodeOpCode.StageFloat or
            GesBytecodeOpCode.StageText or GesBytecodeOpCode.StageTag or GesBytecodeOpCode.StagePercentage;

    private static bool ClearsStage(GesBytecodeOpCode opcode)
        => opcode is GesBytecodeOpCode.CreateVector or GesBytecodeOpCode.CreatePoint or GesBytecodeOpCode.CreateList or GesBytecodeOpCode.CreateMap or GesBytecodeOpCode.CreateExternalType or GesBytecodeOpCode.ReturnVoid or
            GesBytecodeOpCode.ReturnValue;

    private sealed record ProgramResourceAnalysis(IReadOnlyList<RoutineResourceRequirement> RoutineRequirements, IReadOnlyList<RoutineResourceRequirement> BindRequirements, ushort RequiredRegisterCount, ushort RequiredCallStackDepth);

    private readonly record struct RoutineResourceRequirement(ushort RequiredRegisterCount, ushort RequiredCallStackDepth);
}
