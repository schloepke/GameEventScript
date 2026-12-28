// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using static GameEventScript.Api.GesBinaryBindKind;
using static GameEventScript.Api.GesBytecodeOpCode;

namespace GameEventScript.Api;

// Derives what the exported functions of a valid Program need (specs/ProgramModel.md#exported-functions). It splits the code
// into routines as the call graph validator does and finds the first cause of each routine bottom-up, so its time does not
// grow with the number of exported functions that share a routine.
internal sealed class GesFunctionNeedsAnalysis
{
    private const int None = -1;

    private readonly struct Cause(GesFunctionNeedsCause kind, int address)
    {
        internal GesFunctionNeedsCause Kind { get; } = kind;
        internal int Address { get; } = address;
    }

    private readonly GameEventScriptProgram _program;
    private readonly GesReadOnlyArray<GesBytecodeInstruction> _code;
    private readonly ushort[] _entries;
    private readonly Dictionary<ushort, int> _entryIndexes = [];
    private readonly Dictionary<ushort, int> _recordsById = [];
    private readonly Dictionary<string, int> _recordsByName = new(StringComparer.Ordinal);
    private readonly List<int> _records = [];
    // Per routine: the routines it calls in code order, and whether it parses, which may run every record constructor.
    private readonly List<(int Address, int Callee)>?[] _calls;
    private readonly bool[] _parses;
    private readonly Dictionary<ushort, GesBindingSegment.Entry> _extensions = [];
    // The first state read of each handle type, which the compiler records for the linker.
    private readonly HashSet<int> _typeReads = [];
    // The handle types the Program declares itself, whose roots it knows.
    private readonly HashSet<string> _declaredTypes = new(StringComparer.Ordinal);

    private GesFunctionNeedsAnalysis(GameEventScriptProgram program)
    {
        _program = program;
        _code = program.Code.Instructions;
        var addresses = new SortedSet<ushort>();
        foreach (var bind in program.Bindings.Entries)
        {
            if (bind.Kind is MessageHandler or MessageNameHandler or ChangeRequestHandler or ExportedFunction or Function or Predicate or Record) addresses.Add(bind.EntryAddress);
            else if (bind.Kind == HandleType && bind.EntryAddress != ushort.MaxValue) _typeReads.Add(bind.EntryAddress);
            else if (bind.Kind == StoreType) _declaredTypes.Add(Text(bind.Name));
            else if (bind.Kind == ExtensionCall && bind.Id != ushort.MaxValue) _extensions[bind.Id] = bind;
        }

        for (var index = 0; index < _code.Count; index++)
            if (_code[index].OpCode == Call) addresses.Add(_code[index].TargetAddress);
        _entries = new ushort[addresses.Count];
        addresses.CopyTo(_entries);
        for (var index = 0; index < _entries.Length; index++) _entryIndexes.Add(_entries[index], index);
        foreach (var bind in program.Bindings.Entries)
        {
            if (bind.Kind != Record) continue;
            var routine = _entryIndexes[bind.EntryAddress];
            _recordsById[bind.Id] = routine;
            _recordsByName[Text(bind.Name)] = routine;
            _records.Add(routine);
        }

        _calls = new List<(int, int)>?[_entries.Length];
        _parses = new bool[_entries.Length];
    }

    internal static GesReadOnlyArray<GesExportedFunction> Analyze(GameEventScriptProgram program)
    {
        var count = 0;
        foreach (var bind in program.Bindings.Entries)
            if (bind.Kind == ExportedFunction) count++;
        if (count == 0) return default;
        var analysis = new GesFunctionNeedsAnalysis(program);
        var functions = new GesExportedFunction[count];
        analysis.Fill(functions);
        return GesReadOnlyArray<GesExportedFunction>.FromOwnedArray(functions);
    }

    private void Fill(GesExportedFunction[] functions)
    {
        var order = OrderReached();
        var hostCauses = new Cause?[_entries.Length];
        var contextCauses = new Cause?[_entries.Length];
        var directHost = new List<Cause>?[_entries.Length];
        foreach (var routine in order) DirectCauses(routine, contextCauses, directHost);
        foreach (var routine in order) hostCauses[routine] = FirstHostCause(routine, directHost[routine], hostCauses, null);
        // `parse` may run any constructor. A constructor that parses adds nothing to what parsing reaches already.
        Cause? parsed = null;
        foreach (var record in _records) parsed ??= hostCauses[record];
        if (parsed is not null)
            foreach (var routine in order) hostCauses[routine] = FirstHostCause(routine, directHost[routine], hostCauses, parsed);

        var offset = 0;
        foreach (var bind in _program.Bindings.Entries)
        {
            if (bind.Kind != ExportedFunction) continue;
            var routine = _entryIndexes[bind.EntryAddress];
            var labels = new string[bind.ArgumentNames.Count];
            for (var index = 0; index < labels.Length; index++) labels[index] = Text(bind.ArgumentNames[index]);
            var needs = hostCauses[routine] is not null ? GesFunctionNeeds.Host : contextCauses[routine] is not null ? GesFunctionNeeds.Context : GesFunctionNeeds.Nothing;
            var reason = (hostCauses[routine] ?? contextCauses[routine]) is { } cause
                ? new GesFunctionNeedsReason(_program, cause.Kind, checked((ushort)cause.Address), Symbol(cause))
                : null;
            functions[offset++] = new GesExportedFunction(this, routine, Text(bind.Name), labels, bind, needs, reason);
        }
    }

    private string Text(ushort index) => _program.StringConstants.Resolve(index);

    private int End(int routine) => routine + 1 < _entries.Length ? _entries[routine + 1] : _code.Count;

    // The routines the exported functions reach, each behind those it calls. The call graph of a valid Program has no cycle.
    private List<int> OrderReached()
    {
        var order = new List<int>();
        var states = new byte[_entries.Length];
        var pending = new Stack<int>();
        var constructors = false;
        foreach (var bind in _program.Bindings.Entries)
            if (bind.Kind == ExportedFunction) Visit(_entryIndexes[bind.EntryAddress]);
        if (constructors)
            foreach (var record in _records) Visit(record);
        return order;

        void Visit(int root)
        {
            pending.Push(root);
            while (pending.Count > 0)
            {
                var routine = pending.Peek();
                if (states[routine] == 0)
                {
                    states[routine] = 1;
                    ReadCalls(routine);
                    constructors |= _parses[routine];
                    if (_calls[routine] is { } calls)
                        for (var index = calls.Count - 1; index >= 0; index--)
                            if (states[calls[index].Callee] == 0) pending.Push(calls[index].Callee);
                    continue;
                }

                pending.Pop();
                if (states[routine] == 2) continue;
                states[routine] = 2;
                order.Add(routine);
            }
        }
    }

    private void ReadCalls(int routine)
    {
        var end = End(routine);
        for (var address = (int)_entries[routine]; address < end; address++)
        {
            var instruction = _code[address];
            var callee = instruction.OpCode switch
            {
                Call => _entryIndexes[instruction.TargetAddress],
                CreateRecord => _recordsById[instruction.BindId],
                CastCustom => _recordsByName.TryGetValue(Text(instruction.SecondaryStringIndex), out var record) ? record : None,
                _ => None
            };
            if (callee != None) (_calls[routine] ??= []).Add((address, callee));
            if (instruction.OpCode == ParseLiteral) _parses[routine] = true;
        }
    }

    // The first send of a routine, its callees done before it, and its own causes that need a host.
    private void DirectCauses(int routine, Cause?[] contextCauses, List<Cause>?[] directHost)
    {
        var end = End(routine);
        List<Cause>? host = null;
        Cause? context = null;
        List<(int Address, bool Declared)>? producers = null;
        var call = 0;
        var calls = _calls[routine];
        for (var address = (int)_entries[routine]; address < end; address++)
        {
            if (calls is not null && call < calls.Count && calls[call].Address == address)
            {
                context ??= contextCauses[calls[call].Callee];
                call++;
            }

            var instruction = _code[address];
            if (HostCause(instruction) is { } kind) (host ??= []).Add(new Cause(kind, address));
            else if (_typeReads.Contains(address)) (host ??= []).Add(new Cause(GesFunctionNeedsCause.HandleRead, address));
            else if (instruction.OpCode is >= EmitMessage and <= PublishMessageValueWithTags or EmitInstant or PublishInstant) context ??= new Cause(GesFunctionNeedsCause.Send, address);
            if (GivesHandle(instruction, out var declared)) (producers ??= []).Add((address, declared));
        }

        contextCauses[routine] = context;
        if (producers is not null) HandleReads(routine, producers, ref host);
        host?.Sort(static (left, right) => left.Address.CompareTo(right.Address));
        directHost[routine] = host;
    }

    private Cause? FirstHostCause(int routine, List<Cause>? direct, Cause?[] hostCauses, Cause? parsed)
    {
        Cause? first = direct is null ? null : direct[0];
        var before = first?.Address ?? int.MaxValue;
        if (_calls[routine] is { } calls)
        {
            foreach (var (address, callee) in calls)
            {
                if (address >= before) break;
                if (hostCauses[callee] is not { } cause) continue;
                (first, before) = (cause, address);
                break;
            }
        }

        if (parsed is null || !_parses[routine]) return first;
        for (var address = (int)_entries[routine]; address < End(routine) && address < before; address++)
            if (_code[address].OpCode == ParseLiteral) return parsed;
        return first;
    }

    private GesFunctionNeedsCause? HostCause(GesBytecodeInstruction instruction)
        => instruction.OpCode switch
        {
            EmitAfter or PublishAfter => GesFunctionNeedsCause.DelayedSend,
            EmitNamed or PublishNamed => GesFunctionNeedsCause.NamedSend,
            EmitOn or PublishOn => GesFunctionNeedsCause.DeferredSend,
            CancelTimers => GesFunctionNeedsCause.Cancel,
            Subscribe or Unsubscribe => GesFunctionNeedsCause.Subscription,
            >= TransactionBegin and <= TransactionCommit or TransactionDefaults or TransactionPath => GesFunctionNeedsCause.Transaction,
            >= CountStore and <= EntriesOfParts or StoreBytes => GesFunctionNeedsCause.StoreRead,
            CallExternal when _extensions.TryGetValue(instruction.BindId, out var bind) && IsLibrary(Text(bind.Name)) => GesFunctionNeedsCause.HostExtension,
            _ => null
        };

    private static bool IsLibrary(string import)
    {
        var separator = import.LastIndexOf('.');
        return separator > 0 && GesHostLibrary.Owns(import[..separator]);
    }

    // The instructions behind which a register is known to hold a handle or nothing.
    private bool GivesHandle(GesBytecodeInstruction instruction, out bool declared)
    {
        declared = false;
        switch (instruction.OpCode)
        {
            case MakeHandle:
                declared = true;
                return true;
            case CastCustom or CheckCustomType:
                var type = Text(instruction.SecondaryStringIndex);
                declared = type.Length > 0 && _declaredTypes.Contains(type[1..]);
                return type is ['@', ..];
            case MemberAccess:
                // The root of an entry, by its type where the compiler knows it.
                var member = Text(instruction.StringIndex);
                declared = member.Length > 0 && _declaredTypes.Contains(member[1..]);
                return member is "@root" or ['@', >= 'A' and <= 'Z', ..];
            default:
                return false;
        }
    }

    // Follows each register known to hold a handle until it is overwritten and finds the reads through it, one origin at a
    // time as the check of internal values does (GesProgramInternalValueValidator).
    private void HandleReads(int routine, List<(int Address, bool Declared)> producers, ref List<Cause>? host)
    {
        var start = (int)_entries[routine];
        var end = End(routine);
        var visited = new int[end - start];
        var pending = new int[end - start];
        var known = new HashSet<(int, bool)>(producers);
        for (var next = 0; next < producers.Count; next++)
        {
            var (origin, declared) = producers[next];
            var producer = _code[origin];
            var register = producer.DestinationRegister;
            var count = 0;
            if (producer.OpCode == CheckCustomType)
            {
                // `x is @Type` followed by the jump that tests it: the value itself is a handle where the test holds.
                register = producer.XRegister;
                if (origin + 1 >= end) continue;
                var test = _code[origin + 1];
                if (test.ConditionRegister != producer.DestinationRegister) continue;
                if (test.OpCode == JumpIfTrue) Enqueue(test.TargetAddress);
                else if (test.OpCode is JumpIfFalse or JumpIfNotTrue) Enqueue(origin + 2);
                else continue;
            }
            else Enqueue(origin + 1);

            for (var cursor = 0; cursor < count; cursor++)
            {
                var address = pending[cursor];
                var instruction = _code[address];
                if (ReadsThrough(instruction, register, declared)) (host ??= []).Add(new Cause(GesFunctionNeedsCause.HandleRead, address));
                if ((instruction.OpCode == Move && instruction.XRegister == register || instruction.OpCode == Default && (instruction.XRegister == register || instruction.YRegister == register)) && known.Add((address, declared)))
                    producers.Add((address, declared));
                if (Overwrites(instruction, register) || instruction.OpCode is ReturnVoid or ReturnValue) continue;
                if (instruction.OpCode is Jump or JumpIfTrue or JumpIfFalse or JumpIfNotTrue or JumpIfNothing or IteratorCreateOrJump or IteratorNext)
                    Enqueue(instruction.TargetAddress);
                if (instruction.OpCode != Jump) Enqueue(address + 1);
            }

            void Enqueue(int address)
            {
                if (address < start || address >= end || visited[address - start] == next + 1) return;
                visited[address - start] = next + 1;
                pending[count++] = address;
            }
        }
    }

    // The identity of a handle is a plain value; its state and what only its resolver knows are not, nor the root of an entry
    // whose type the Program does not declare.
    private bool ReadsThrough(GesBytecodeInstruction instruction, ushort register, bool declared)
        => instruction.OpCode switch
        {
            MemberAccess when instruction.YRegister == register => Text(instruction.StringIndex) is "@cached" or "@resolved" or "@missing" or not ['@', ..] || !declared && Text(instruction.StringIndex) == "@root",
            PropertyAccess when instruction.YRegister == register => true,
            CastCustom when instruction.XRegister == register => Text(instruction.SecondaryStringIndex) is not ['@', ..],
            _ => false
        };

    private bool Overwrites(GesBytecodeInstruction instruction, ushort register)
    {
        foreach (var operand in GesOpcodePrinter.PrintInstruction(instruction))
        {
            if (operand == GesOpcodePrinter.OperandPart.TargetRegister && instruction.DestinationRegister == register) return true;
            if (operand != GesOpcodePrinter.OperandPart.TargetRegisterList) continue;
            var targets = _program.UInt16IndexLists.Resolve(instruction.DestinationRegister);
            for (var index = 0; index < targets.Length; index++)
                if (targets[index] == register) return true;
        }

        return false;
    }

    private string? Symbol(Cause cause)
    {
        var instruction = _code[cause.Address];
        switch (cause.Kind)
        {
            case GesFunctionNeedsCause.Send or GesFunctionNeedsCause.DelayedSend or GesFunctionNeedsCause.NamedSend or GesFunctionNeedsCause.DeferredSend:
                if (instruction.OpCode is EmitMessageValue or EmitMessageValueWithTags or PublishMessageValue or PublishMessageValueWithTags ||
                    GesOpcodePrinter.IsResultSend(instruction.OpCode) && (instruction.InstructionFlags & GesInstructionFlag.Indirect) != 0) return null;
                var message = GesOpcodePrinter.IsResultSend(instruction.OpCode) ? instruction.BindId : instruction.MessageDestination;
                foreach (var bind in _program.Bindings.Entries)
                    if (bind.Kind == OutboundMessage && bind.Id == message) return Text(bind.Name);
                return null;
            case GesFunctionNeedsCause.StoreRead:
                foreach (var operand in GesOpcodePrinter.PrintInstruction(instruction))
                {
                    if (operand == GesOpcodePrinter.OperandPart.StoreName) return "@" + Text(instruction.StringIndex);
                    if (operand != GesOpcodePrinter.OperandPart.CustomTypeName) continue;
                    return Text(instruction.SecondaryStringIndex);
                }

                return null;
            case GesFunctionNeedsCause.HandleRead:
                return instruction.OpCode == MemberAccess ? Text(instruction.StringIndex) : null;
            case GesFunctionNeedsCause.HostExtension:
                return Reference(_extensions[instruction.BindId])?.SignatureId;
            default:
                return null;
        }
    }

    private GesExtensionReference? Reference(GesBindingSegment.Entry bind)
    {
        var labels = new string[bind.ArgumentNames.Count];
        for (var index = 0; index < labels.Length; index++) labels[index] = Text(bind.ArgumentNames[index]);
        return GesExtensionReference.FromImport(Text(bind.Name), labels);
    }

    internal IReadOnlyList<GesExtensionReference> ExtensionCalls(int routine)
    {
        var binds = ReachedBinds(routine, ExtensionCall);
        var result = new List<GesExtensionReference>(binds.Count);
        foreach (var bind in binds)
            if (Reference(_extensions[bind]) is { } reference) result.Add(reference);
        return result.Count == 0 ? [] : GesReadOnlyArray<GesExtensionReference>.FromOwnedArray([.. result]);
    }

    // The binding IDs, in ascending order, of the extension calls or the external constructions a routine reaches.
    internal List<ushort> ReachedBinds(int routine, GesBinaryBindKind kind)
    {
        var opCode = kind == ExtensionCall ? CallExternal : CreateExternalType;
        var binds = new SortedSet<ushort>();
        var visited = new bool[_entries.Length];
        var pending = new Stack<int>();
        Push(routine);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            var end = End(current);
            for (var address = (int)_entries[current]; address < end; address++)
                if (_code[address].OpCode == opCode) binds.Add(_code[address].BindId);
            if (_calls[current] is { } calls)
                foreach (var (_, callee) in calls) Push(callee);
            if (_parses[current])
                foreach (var record in _records) Push(record);
        }

        return [.. binds];

        void Push(int target)
        {
            if (visited[target]) return;
            visited[target] = true;
            pending.Push(target);
        }
    }
}
