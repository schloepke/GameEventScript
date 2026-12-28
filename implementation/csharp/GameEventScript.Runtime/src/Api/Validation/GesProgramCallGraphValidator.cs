// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using static GameEventScript.Api.GesBinaryBindKind;

namespace GameEventScript.Api;

internal static class GesProgramCallGraphValidator
{
    internal static void Validate(GameEventScriptProgram program)
    {
        if (program.Code.Count == 0) return;

        var entryAddresses = new HashSet<ushort>();
        var entryNames = new Dictionary<ushort, string>();
        var recordEntriesById = new Dictionary<ushort, ushort>();
        var recordEntriesByName = new Dictionary<string, ushort>(StringComparer.Ordinal);
        List<ushort>? changeRequestEntries = null;
        List<ushort>? effectFreeEntries = null;
        HashSet<ushort>? exportedEntries = null;
        foreach (var bind in program.Bindings.Entries)
        {
            if (!IsExecutableBind(bind.Kind)) continue;
            if (bind.EntryAddress >= program.Code.Count)
            {
                throw LinkError(GesDiagnosticCodes.LinkInvalidProgram,
                    $"Executable bind id '{bind.Id}' has invalid entry address '{bind.EntryAddress}'.", bind.Id.ToString());
            }

            entryAddresses.Add(bind.EntryAddress);
            var name = program.StringConstants.Resolve(bind.Name);
            entryNames[bind.EntryAddress] = name;
            if (bind.Kind == ChangeRequestHandler) (changeRequestEntries ??= []).Add(bind.EntryAddress);
            if (bind.Kind == ExportedFunction) (exportedEntries ??= []).Add(bind.EntryAddress);
            if (bind.Kind is Function or Predicate or Record) (effectFreeEntries ??= []).Add(bind.EntryAddress);
            if (bind.Kind == Record)
            {
                recordEntriesById[bind.Id] = bind.EntryAddress;
                recordEntriesByName[name] = bind.EntryAddress;
            }
        }

        for (var instructionIndex = 0; instructionIndex < program.Code.Count; instructionIndex++)
        {
            var instruction = program.Code[instructionIndex];
            if (instruction.OpCode == GesBytecodeOpCode.Call)
            {
                if (instruction.TargetAddress >= program.Code.Count)
                {
                    throw LinkError(GesDiagnosticCodes.LinkInvalidProgram,
                        $"Call target address '{instruction.TargetAddress}' is outside the instruction table.", instruction.TargetAddress.ToString());
                }

                // Only the application calls an exported function (specs/Language.md#exported-functions).
                if (exportedEntries?.Contains(instruction.TargetAddress) == true)
                {
                    throw new GesProgramFormatException(GesProgramFormatErrorCode.InvalidProgram,
                        $"The call at address {instructionIndex} targets the exported function '{entryNames[instruction.TargetAddress]}'.", sectionType: (ushort)GesSectionType.Code, entryIndex: instructionIndex);
                }

                entryAddresses.Add(instruction.TargetAddress);
            }
        }

        var entries = new ushort[entryAddresses.Count];
        entryAddresses.CopyTo(entries);
        Array.Sort(entries);
        var entryIndexes = new Dictionary<ushort, int>();
        for (var index = 0; index < entries.Length; index++) entryIndexes.Add(entries[index], index);

        var calls = new List<int>[entries.Length];
        for (var index = 0; index < calls.Length; index++) calls[index] = [];
        // lastCaller[target] holds the routine that last added the edge, so each edge is deduplicated in constant time and the
        // whole graph costs time linear in the code size (specs/ProgramModel.md).
        var lastCaller = new int[entries.Length];
        Array.Fill(lastCaller, -1);
        for (var routineIndex = 0; routineIndex < entries.Length; routineIndex++)
        {
            var start = entries[routineIndex];
            var end = routineIndex + 1 < entries.Length ? entries[routineIndex + 1] : program.Code.Count;
            for (var instructionIndex = start; instructionIndex < end; instructionIndex++)
            {
                var instruction = program.Code[instructionIndex];
                switch (instruction.OpCode)
                {
                    case GesBytecodeOpCode.Call:
                        AddCall(calls, routineIndex, instruction.TargetAddress, entryIndexes, lastCaller);
                        break;
                    case GesBytecodeOpCode.CreateRecord:
                        if (!recordEntriesById.TryGetValue(instruction.BindId, out var recordEntry))
                        {
                            throw LinkError(GesDiagnosticCodes.LinkInvalidProgram,
                                $"Record-constructor bind id '{instruction.BindId}' was not found.", instruction.BindId.ToString());
                        }

                        AddCall(calls, routineIndex, recordEntry, entryIndexes, lastCaller);
                        break;
                    case GesBytecodeOpCode.CastCustom:
                        var typeName = program.StringConstants.Resolve(instruction.SecondaryStringIndex);
                        if (recordEntriesByName.TryGetValue(typeName, out var castRecordEntry))
                        {
                            AddCall(calls, routineIndex, castRecordEntry, entryIndexes, lastCaller);
                        }

                        break;
                }
            }
        }

        var states = new byte[entries.Length];
        var path = new int[entries.Length];
        var nextCalls = new int[entries.Length];
        var completed = new int[entries.Length];
        var completedCount = 0;
        for (var routineIndex = 0; routineIndex < entries.Length; routineIndex++)
        {
            RejectCycle(routineIndex, calls, states, path, nextCalls, entries, entryNames, completed, ref completedCount);
        }

        if (changeRequestEntries is not null) RejectForbidden(program, changeRequestEntries, changeRequest: true, entries, entryIndexes, calls, entryNames);
        if (effectFreeEntries is not null) RejectForbidden(program, effectFreeEntries, changeRequest: false, entries, entryIndexes, calls, entryNames);
        new GesProgramResourceValidator(program, entries, entryIndexes, recordEntriesById, recordEntriesByName).Validate(completed);
    }

    private static bool IsExecutableBind(GesBinaryBindKind kind)
        => kind is MessageHandler or MessageNameHandler or ChangeRequestHandler or ExportedFunction or Function or Predicate or Record;

    // A change request handler only decides (specs/Language.md#change-requests): no routine it reaches may write stores,
    // send, cancel a send or draw from the host's random generator. A function, a predicate and a record have no effects
    // (specs/Language.md#functions-and-predicates), but may draw random values.
    private static void RejectForbidden(
        GameEventScriptProgram program,
        List<ushort> owners,
        bool changeRequest,
        ushort[] entries,
        IReadOnlyDictionary<ushort, int> entryIndexes,
        List<int>[] calls,
        IReadOnlyDictionary<ushort, string> entryNames
    )
    {
        var visited = new bool[entries.Length];
        var pending = new Stack<int>();
        foreach (var owner in owners)
        {
            var ownerIndex = entryIndexes[owner];
            if (visited[ownerIndex]) continue;
            visited[ownerIndex] = true;
            pending.Push(ownerIndex);
            while (pending.Count > 0)
            {
                var routineIndex = pending.Pop();
                var end = routineIndex + 1 < entries.Length ? entries[routineIndex + 1] : program.Code.Count;
                for (var instructionIndex = (int)entries[routineIndex]; instructionIndex < end; instructionIndex++)
                {
                    var opCode = program.Code[instructionIndex].OpCode;
                    if (changeRequest ? IsForbiddenInChangeRequest(opCode) : HasEffect(opCode))
                    {
                        throw new GesProgramFormatException(GesProgramFormatErrorCode.InvalidProgram,
                            changeRequest
                                ? $"The change request handler for '@{entryNames[owner]}' reaches '{opCode}' at address {instructionIndex}, which a change request handler must not execute."
                                : $"'{entryNames[owner]}' reaches '{opCode}' at address {instructionIndex}, which a function, predicate or record must not execute.",
                            sectionType: (ushort)GesSectionType.Bindings);
                    }
                }

                foreach (var callee in calls[routineIndex])
                {
                    if (visited[callee]) continue;
                    visited[callee] = true;
                    pending.Push(callee);
                }
            }
        }
    }

    // The opcodes that write stores, send, cancel sends or subscribe.
    private static bool HasEffect(GesBytecodeOpCode opCode)
        => opCode is >= GesBytecodeOpCode.EmitMessage and <= GesBytecodeOpCode.PublishMessageValueWithTags
            or >= GesBytecodeOpCode.EmitInstant and <= GesBytecodeOpCode.PublishAfter
            or GesBytecodeOpCode.EmitNamed or GesBytecodeOpCode.PublishNamed or GesBytecodeOpCode.CancelTimers
            or >= GesBytecodeOpCode.TransactionBegin and <= GesBytecodeOpCode.TransactionCommit
            or GesBytecodeOpCode.TransactionDefaults or GesBytecodeOpCode.TransactionPath or GesBytecodeOpCode.EmitOn or GesBytecodeOpCode.PublishOn
            or GesBytecodeOpCode.Subscribe or GesBytecodeOpCode.Unsubscribe;

    // The opcodes with an effect or a draw from the host's random generator.
    internal static bool IsForbiddenInChangeRequest(GesBytecodeOpCode opCode)
        => HasEffect(opCode) || opCode is GesBytecodeOpCode.Chance or GesBytecodeOpCode.RandomTake or GesBytecodeOpCode.RandomTakeFloat
            or GesBytecodeOpCode.RandomPush or GesBytecodeOpCode.RandomPushConstant or GesBytecodeOpCode.RandomPop
            or GesBytecodeOpCode.CreateDice or GesBytecodeOpCode.OneRandom or GesBytecodeOpCode.TakeRandom
            or GesBytecodeOpCode.OneWeighted or GesBytecodeOpCode.TakeWeighted or GesBytecodeOpCode.Shuffle;

    private static void AddCall(List<int>[] calls, int routineIndex, ushort targetAddress, IReadOnlyDictionary<ushort, int> entryIndexes, int[] lastCaller)
    {
        if (!entryIndexes.TryGetValue(targetAddress, out var targetIndex))
        {
            throw LinkError(GesDiagnosticCodes.LinkInvalidProgram,
                $"Call target address '{targetAddress}' is not a routine entry point.", targetAddress.ToString());
        }

        if (lastCaller[targetIndex] == routineIndex) return;
        lastCaller[targetIndex] = routineIndex;
        calls[routineIndex].Add(targetIndex);
    }

    private static void RejectCycle(
        int routineIndex,
        IReadOnlyList<List<int>> calls,
        byte[] states,
        int[] path,
        int[] nextCalls,
        ushort[] entries,
        IReadOnlyDictionary<ushort, string> entryNames,
        int[] completed,
        ref int completedCount
    )
    {
        if (states[routineIndex] == 2) return;
        var depth = 1;
        path[0] = routineIndex;
        states[routineIndex] = 1;
        while (depth > 0)
        {
            var current = path[depth - 1];
            if (nextCalls[current] == calls[current].Count)
            {
                states[current] = 2;
                completed[completedCount++] = current;
                depth--;
                continue;
            }

            var target = calls[current][nextCalls[current]++];
            if (states[target] == 2) continue;
            if (states[target] == 1)
            {
                var cycleStart = 0;
                while (path[cycleStart] != target) cycleStart++;
                var names = new string[depth - cycleStart + 1];
                for (var index = cycleStart; index < depth; index++)
                {
                    names[index - cycleStart] = ResolveName(path[index], entries, entryNames);
                }

                names[^1] = ResolveName(target, entries, entryNames);
                throw LinkError(GesDiagnosticCodes.LinkCyclicCallGraph,
                    "Recursive calls are not allowed. Cyclic call path: " + string.Join(" -> ", names) + ".",
                    names[0]);
            }

            states[target] = 1;
            path[depth++] = target;
        }
    }

    private static string ResolveName(int routineIndex, IReadOnlyList<ushort> entries, IReadOnlyDictionary<ushort, string> entryNames)
    {
        var entry = entries[routineIndex];
        return entryNames.TryGetValue(entry, out var name) ? name : "@" + entry;
    }

    private static GesDynamicLinkException LinkError(string code, string message, string? symbol = null)
        => new(new GesDiagnostic(GesDiagnosticPhase.Link, code, message, symbol));
}
