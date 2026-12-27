// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeOpCode;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

// How failures pass through operations (specs/Language.md#passing-failures-on): an operation without a result gives the first
// failure among its operands, and plain Nothing without one. Only the ways that end without a result look for a failure.
internal partial class GesVirtualMachine
{
    internal void SetNothing(ushort index, in GesValue a)
    {
        ref var destination = ref RegisterValues[index + RegisterFrameStart];
        if (a.IsFailure) destination = a;
        else destination.SetNothing();
    }

    internal void SetNothing(ushort index, in GesValue a, in GesValue b)
    {
        if (a.IsFailure) SetNothing(index, in a);
        else SetNothing(index, in b);
    }

    internal void SetNothing(ushort index, in GesValue a, in GesValue b, in GesValue c)
    {
        if (a.IsFailure) SetNothing(index, in a);
        else SetNothing(index, in b, in c);
    }

    internal void SetNothing(ushort index, in GesValue a, in GesValue b, in GesValue c, in GesValue d)
    {
        if (a.IsFailure) SetNothing(index, in a);
        else SetNothing(index, in b, in c, in d);
    }

    internal void SetNothing(ushort index, in GesValue a, in GesValue b, in GesValue c, in GesValue d, in GesValue e, in GesValue f)
    {
        if (a.IsFailure) SetNothing(index, in a);
        else if (b.IsFailure) SetNothing(index, in b);
        else SetNothing(index, in c, in d, in e, in f);
    }

    // The result of an operation that may be Nothing.
    private void SetResult(ushort index, in GesValue result, in GesValue a)
    {
        if (result.Kind is Nothing) SetNothing(index, in a);
        else SetValue(index, in result);
    }

    private void SetResult(ushort index, in GesValue result, in GesValue a, in GesValue b)
    {
        if (result.Kind is Nothing) SetNothing(index, in a, in b);
        else SetValue(index, in result);
    }

    private void SetResult(ushort index, in GesValue result, in GesValue a, in GesValue b, in GesValue c)
    {
        if (result.Kind is Nothing) SetNothing(index, in a, in b, in c);
        else SetValue(index, in result);
    }

    // The operations below give one of GES's own reasons when they have no result although every operand is present
    // (specs/Language.md#reasons-of-ges). A Nothing among the operands is the reason instead and is handed on as above.
    private void SetInvalidMath(ushort index) => RegisterValues[index + RegisterFrameStart].SetInvalidMath();

    private void SetInvalidMath(ushort index, in GesValue a)
    {
        if (a.Kind is Nothing) SetNothing(index, in a);
        else RegisterValues[index + RegisterFrameStart].SetInvalidMath();
    }

    private void SetInvalidMath(ushort index, in GesValue a, in GesValue b)
    {
        if (a.Kind is Nothing || b.Kind is Nothing) SetNothing(index, in a, in b);
        else RegisterValues[index + RegisterFrameStart].SetInvalidMath();
    }

    private void SetInvalidMath(ushort index, in GesValue a, in GesValue b, in GesValue c)
    {
        if (a.Kind is Nothing || b.Kind is Nothing || c.Kind is Nothing) SetNothing(index, in a, in b, in c);
        else RegisterValues[index + RegisterFrameStart].SetInvalidMath();
    }

    private void SetInvalidMath(ushort index, in GesValue a, in GesValue b, in GesValue c, in GesValue d)
    {
        if (a.Kind is Nothing || b.Kind is Nothing || c.Kind is Nothing || d.Kind is Nothing) SetNothing(index, in a, in b, in c, in d);
        else RegisterValues[index + RegisterFrameStart].SetInvalidMath();
    }

    private void SetInvalidMath(ushort index, in GesValue a, in GesValue b, in GesValue c, in GesValue d, in GesValue e, in GesValue f)
    {
        if (a.Kind is Nothing || b.Kind is Nothing || c.Kind is Nothing || d.Kind is Nothing || e.Kind is Nothing || f.Kind is Nothing) SetNothing(index, in a, in b, in c, in d, in e, in f);
        else RegisterValues[index + RegisterFrameStart].SetInvalidMath();
    }

    private void SetMathResult(ushort index, in GesValue result, in GesValue a)
    {
        if (result.Kind is Nothing) SetInvalidMath(index, in a);
        else SetValue(index, in result);
    }

    private void SetMathResult(ushort index, in GesValue result, in GesValue a, in GesValue b)
    {
        if (result.Kind is Nothing) SetInvalidMath(index, in a, in b);
        else SetValue(index, in result);
    }

    private void SetMathResult(ushort index, in GesValue result, in GesValue a, in GesValue b, in GesValue c)
    {
        if (result.Kind is Nothing) SetInvalidMath(index, in a, in b, in c);
        else SetValue(index, in result);
    }

    // The result of a calculation with present operands, for which NaN means that there is none.
    private void SetMathFloat(ushort index, double value, GesQuantityUnit unit = GesQuantityUnit.UnitNone)
    {
        ref var destination = ref RegisterValues[index + RegisterFrameStart];
        if (double.IsNaN(value)) destination.SetInvalidMath();
        else destination.SetNumber(value, unit);
    }

    private void SetMathPercentage(ushort index, double ratio)
    {
        ref var destination = ref RegisterValues[index + RegisterFrameStart];
        destination.SetPercentage(ratio);
        if (destination.Kind is Nothing) destination.SetInvalidMath();
    }

    private void SetMathVector(ushort index, double x, double y, double z, GesQuantityUnit unit = GesQuantityUnit.UnitNone)
    {
        ref var destination = ref RegisterValues[index + RegisterFrameStart];
        destination.SetVector(x, y, z, unit);
        if (destination.Kind is Nothing) destination.SetInvalidMath();
    }

    private void SetMathPoint(ushort index, double x, double y, double z, GesQuantityUnit unit = GesQuantityUnit.UnitNone)
    {
        ref var destination = ref RegisterValues[index + RegisterFrameStart];
        destination.SetPoint(x, y, z, unit);
        if (destination.Kind is Nothing) destination.SetInvalidMath();
    }

    // A cast without a result: `reads` says that it reads a Text, which then does not hold what the type needs.
    private void SetInvalidCast(ushort index, in GesValue source, bool reads = false)
    {
        if (source.Kind is Nothing) SetNothing(index, in source);
        else if (reads && source.Kind is Text) RegisterValues[index + RegisterFrameStart].SetInvalidText();
        else RegisterValues[index + RegisterFrameStart].SetInvalidCast();
    }

    // Whether a cast to the kind reads a Text (specs/Language.md#reasons-of-ges).
    private static bool ReadsText(GesBytecodeTypeKind type) => type is Integer or Float or Percentage or Tag or Bytes or >= Instant and <= Duration;

    // A constructor of data without a result, whose arguments may be a cast's operand alone.
    private void SetConstructed(ushort index, in GesValue constructed, string type, ushort labels, GesValue[] arguments)
    {
        if (constructed.Kind is not Nothing || constructed.IsFailure || type == "nothing")
        {
            SetValue(index, in constructed);
            return;
        }

        for (var argument = 0; argument < arguments.Length; argument++)
        {
            if (arguments[argument].Kind is not Nothing) continue;
            SetNothing(index);
            return;
        }

        // A date or time form with one labeled part is no cast.
        if (arguments.Length == 1)
            SetInvalidCast(index, in arguments[0], type is "number" or "percentage" or "tag" or "bytes"
                || GesDataConstruction.TemporalKind(type) is not null && FetchStringByPointer(Program.UInt16IndexLists.Resolve(labels)[0]) == "_");
        else RegisterValues[index + RegisterFrameStart].SetInvalidCast();
    }

    // SetNothingOfStage for a constructor: #invalidCast where every staged argument is present.
    private void SetInvalidCastOfStage(ushort index)
    {
        SetNothingOfStage(index);
        for (ushort staged = 0; staged < StageLength; staged++)
            if (RegisterStaged(staged).Kind is Nothing) return;
        RegisterValues[index + RegisterFrameStart].SetInvalidCast();
    }

    private void ExecuteSplitText(in GesBytecodeInstruction instruction)
    {
        ref readonly var x = ref Register(instruction.XRegister);
        ref readonly var y = ref Register(instruction.YRegister);
        var pieces = GesDataConstruction.Split(x, y, instruction.AU == 1);
        SetResult(instruction.DestinationRegister, in pieces, in x, in y);
    }

    // The first failure among the staged registers, or plain Nothing.
    private void SetNothingOfStage(ushort index)
    {
        for (ushort staged = 0; staged < StageLength; staged++)
        {
            ref readonly var value = ref RegisterStaged(staged);
            if (!value.IsFailure) continue;
            SetNothing(index, in value);
            return;
        }

        SetNothing(index);
    }

    // The first failure of values, or plain nothing.
    internal static GesValue FirstFailure(GesValue[] values, int count)
    {
        for (var index = 0; index < count; index++)
            if (values[index].IsFailure) return values[index];
        return default;
    }

    // Failure: makes a failure of a tag and details, or reads one (specs/Bytecode.md#failures).
    private void ExecuteFailure(in GesBytecodeInstruction instruction)
    {
        ref readonly var x = ref Register(instruction.XRegister);
        switch ((GesFailureMode)instruction.AU)
        {
            case GesFailureMode.Create:
                SetValue(instruction.DestinationRegister, GesValue.MakeFailure(in x, default));
                break;
            case GesFailureMode.CreateWithDetails:
                SetValue(instruction.DestinationRegister, GesValue.MakeFailure(in x, in Register(instruction.YRegister)));
                break;
            case GesFailureMode.Test:
                SetBoolean(instruction.DestinationRegister, x.IsFailure);
                break;
            case GesFailureMode.Tag:
                if (x.IsFailure) SetTag(instruction.DestinationRegister, x.FailureTag!);
                else SetNothing(instruction.DestinationRegister);
                break;
            case GesFailureMode.Details:
                SetValue(instruction.DestinationRegister, x.FailureDetails);
                break;
        }
    }

    // Both compilers end an operation over a source that is not valid at a LoadNothing of the result's register, which the valid
    // way jumps over. The rules below find this LoadNothing, write the failure instead of it and go on behind it
    // (specs/Bytecode.md#failures-of-invalid-sources). They run only when there is a failure.

    // Whether the instruction is such a LoadNothing: the one before it jumps behind it, directly or to where a Jump there leads.
    private bool IsInvalidResult(int address)
    {
        var code = Program.Code;
        return address > 0 && address < code.Count && code[address].OpCode is LoadNothing && code[address - 1] is { OpCode: Jump } skip
            && (skip.TargetAddress == address + 1 || address + 1 < code.Count && code[address + 1] is { OpCode: Jump } next && next.TargetAddress == skip.TargetAddress);
    }

    private void EndWithFailure(in GesValue failure, int invalidResult)
    {
        SetValue(Program.Code[invalidResult].DestinationRegister, in failure);
        JumpAddress((ushort)(invalidResult + 1));
    }

    // IteratorCreateOrJump without an iterator, whose destination holds the failure or plain Nothing.
    private void JumpWithoutIterator(in GesBytecodeInstruction instruction)
    {
        var failure = Register(instruction.DestinationRegister);
        if (failure.IsFailure)
        {
            SetNothing(instruction.DestinationRegister);
            if (IsInvalidResult(instruction.TargetAddress))
            {
                EndWithFailure(in failure, instruction.TargetAddress);
                return;
            }

            if (FoldResult(instruction.TargetAddress) is { } result)
            {
                EndWithFailure(in failure, result);
                return;
            }
        }

        JumpAddress(instruction.TargetAddress);
    }

    // `:fold` over combined sources evaluates its seed behind the iterator and then tests a register that says whether there is
    // one. A seed without effects needs no evaluation when the source is a failure.
    private int? FoldResult(int target)
    {
        var code = Program.Code;
        if (target != InstructionPointer + 1 || code[InstructionPointer] is not { OpCode: LoadTrue } valid) return null;
        for (var address = target; address < code.Count; address++)
        {
            var instruction = code[address];
            switch (instruction.OpCode)
            {
                case JumpIfNotTrue:
                    return instruction.ConditionRegister == valid.DestinationRegister && IsInvalidResult(instruction.TargetAddress) ? instruction.TargetAddress : null;
                case LoadNothing or LoadTrue or LoadFalse or LoadInteger or LoadFloat or LoadPercentage or LoadText or LoadTag or Move
                    or GesBytecodeOpCode.StageRegister or GesBytecodeOpCode.StageNothing or StageTrue or StageFalse or GesBytecodeOpCode.StageInteger or GesBytecodeOpCode.StageFloat
                    or StageText or StageTag or GesBytecodeOpCode.StagePercentage or CreateList or CreateMap:
                    continue;
                default:
                    return null;
            }
        }

        return null;
    }

    // JumpIfNothing of a Nothing, which may be a failure: a store read that only feeds a selector, or an element a typed list field cannot take. The
    // hot loop passes the operands by value, since a reference to its instruction would keep that out of registers.
    private void JumpOfNothing(ushort conditionRegister, ushort target)
    {
        if (!Register(conditionRegister).IsFailure)
        {
            JumpAddress(target);
            return;
        }

        var code = Program.Code;
        // A field's default stands directly behind its test and replaces the failure.
        if (target != InstructionPointer + 1)
        {
            var failure = Register(conditionRegister);
            if (IsInvalidResult(target))
            {
                EndWithFailure(in failure, target);
                return;
            }

            if (code[target] is { OpCode: IteratorClose } close && target + 1 < code.Count)
            {
                var result = code[target + 1] is { OpCode: Jump } jump ? jump.TargetAddress : target + 1;
                if (IsInvalidResult(result))
                {
                    ExecuteIteratorClose(close.XRegister);
                    EndWithFailure(in failure, result);
                    return;
                }
            }
        }

        JumpAddress(target);
    }

    // CheckType of a failure in front of a selector that takes only some kinds: the checks all lead to the LoadNothing that the
    // iterator or the operation behind them leads to as well.
    private void CheckTypeOfFailure(ushort checkRegister, in GesValue failure, GesBytecodeTypeKind type)
    {
        var code = Program.Code;
        if (type is Nothing)
        {
            // The check behind the operation of a combined source, which has handed the failure on.
            var check = code[InstructionPointer - 1];
            if (InstructionPointer < 2 || code[InstructionPointer - 2] is not { OpCode: Union or Intersect or Subtract } operation || operation.DestinationRegister != check.XRegister) return;
            if (code[InstructionPointer] is { OpCode: JumpIfTrue } end && end.ConditionRegister == checkRegister && IsInvalidResult(end.TargetAddress)) EndWithFailure(in failure, end.TargetAddress);
            return;
        }

        for (int address = InstructionPointer; address + 1 < code.Count; address += 2)
        {
            var jump = code[address];
            if (jump.ConditionRegister != checkRegister) return;
            var next = code[address + 1];
            if (jump.OpCode is JumpIfTrue && next.OpCode is CheckType && next.DestinationRegister == checkRegister) continue;
            if (jump.OpCode is not JumpIfNotTrue || !IsInvalidResult(jump.TargetAddress)) return;
            var checks = next.OpCode is IteratorCreateOrJump && next.TargetAddress == jump.TargetAddress
                || next.OpCode is Union or Intersect or Subtract && address + 3 < code.Count
                && code[address + 2] is { OpCode: CheckType, TypeKind: Nothing } result && result.XRegister == next.DestinationRegister
                && code[address + 3] is { OpCode: JumpIfTrue } end && end.ConditionRegister == result.DestinationRegister && end.TargetAddress == jump.TargetAddress;
            if (checks) EndWithFailure(in failure, jump.TargetAddress);
            return;
        }
    }

    // CheckCustomType that does not hold, where a parameter or field takes one of several handle types: checks of one register
    // that all jump behind a LoadNothing of it. A failure passes that LoadNothing, and a present value that no check takes gives
    // #invalidCast there.
    private void CheckCustomTypeWithoutMatch(in GesBytecodeInstruction instruction)
    {
        var code = Program.Code;
        ref readonly var value = ref Register(instruction.XRegister);
        if (value.Kind is not Nothing)
        {
            if (InstructionPointer + 1 < code.Count && code[InstructionPointer] is { OpCode: JumpIfTrue } last && last.ConditionRegister == instruction.DestinationRegister
                && last.TargetAddress == InstructionPointer + 2 && code[InstructionPointer + 1] is { OpCode: LoadNothing } none
                && none.DestinationRegister == instruction.XRegister && instruction.XRegister != instruction.DestinationRegister)
            {
                SetInvalidCast(instruction.XRegister, in value);
                JumpAddress(last.TargetAddress);
            }

            return;
        }

        if (!value.IsFailure) return;
        for (int address = InstructionPointer; address + 1 < code.Count; address += 2)
        {
            if (code[address] is not { OpCode: JumpIfTrue } jump || jump.ConditionRegister != instruction.DestinationRegister) return;
            var next = code[address + 1];
            if (next.OpCode is CheckCustomType && next.XRegister == instruction.XRegister && next.DestinationRegister == instruction.DestinationRegister) continue;
            if (next.OpCode is LoadNothing && next.DestinationRegister == instruction.XRegister && instruction.XRegister != instruction.DestinationRegister
                && jump.TargetAddress == address + 2) JumpAddress(jump.TargetAddress);
            return;
        }
    }

    // The value of a register as a verb writes it. The failure of a computed field of a Record is no written one: it is a plain
    // Nothing in a state, as the constructor gives it again when the block ends (specs/Language.md#failures-in-a-transaction).
    private ref readonly GesValue WrittenValue(ushort register)
    {
        ref readonly var value = ref Register(register);
        if (!value.HoldsFailure) return ref value;
        _writtenValue = WithoutComputedFailures(in value);
        return ref _writtenValue;
    }

    private GesValue _writtenValue;

    private GesValue WithoutComputedFailures(in GesValue value)
    {
        if (!value.HoldsFailure) return value;
        var written = new GesValue();
        switch (value.Kind)
        {
            case Nothing when value.FailureDetails is { HoldsFailure: true } details:
                return GesValue.Failure(value.FailureTag!, WithoutComputedFailures(in details));
            case List:
            {
                var items = CopyList(in value);
                for (var index = 0; index < items.Length; index++) items[index] = WithoutComputedFailures(in items[index]);
                written.SetList(items);
                return written;
            }
            case Map:
            {
                var map = value.AsMap()!;
                var values = new GesValue[map.Length];
                for (var index = 0; index < values.Length; index++) values[index] = WithoutComputedFailures(map.ValueAt(index));
                written.SetMap(map.WithValues(values));
                return written;
            }
            case Custom when value.ObjectValue is GesCustomObject record:
            {
                var constructor = ActiveProgram!.RecordConstructor(record.TypeName);
                var values = new GesValue[record.Map.Length];
                for (var index = 0; index < values.Length; index++)
                {
                    var field = record.Map.ValueAt(index);
                    values[index] = field.HoldsFailure && constructor is { } known && IsComputed(known, record.Map, index) ? field.WithoutFailures() : WithoutComputedFailures(in field);
                }

                written.SetRecord(record.TypeName, record.Map.WithValues(values));
                return written;
            }
            default:
                return value;
        }
    }

    // Whether a field of a Record is computed: its constructor takes every other field by its name. A record with an unlabeled
    // field is in no state.
    private bool IsComputed(GesBindingSegment.Entry constructor, GesValueMap fields, int index)
    {
        foreach (var argument in constructor.ArgumentNames)
            if (FetchStringByPointer(argument) is var name && (name == "_" || string.Equals(name, fields.KeyAt(index), StringComparison.Ordinal))) return false;
        return true;
    }

    // Whether a verb at a field, at one of its elements or at a whole entry would write a failure or names its place with one, which
    // rejects the block (specs/Language.md#failures-in-a-transaction). A failure its value held before the cast to the field's type
    // counts too, since the cast may give a value without it. Where that cast alone fails, the value has not the field's type,
    // which the verb rejects itself. A `set` writes a failure that the type of its place in an external store takes.
    private bool RejectsFailure(GesStorage storage, in GesBytecodeInstruction instruction, in GesValue value, bool isCast, bool isSet)
    {
        ref readonly var target = ref Register(instruction.YRegister);
        var isElement = (instruction.InstructionFlags & GesInstructionFlag.Element) != 0;
        if (!target.IsFailure && !value.HoldsFailure && !(isElement && Register(instruction.BU).IsFailure) && !(isCast && Register(instruction.DU).HoldsFailure)) return false;
        if (storage.RejectFailure(in target, null, string.Empty)) return true;
        var entry = target.ObjectValue as GesHandle;
        var path = instruction.CU == WholeRecord ? string.Empty : VerbField(storage, instruction);
        if (isElement)
        {
            ref readonly var index = ref Register(instruction.BU);
            if (storage.RejectFailure(in index, entry, path)) return true;
            if (index.Kind == Integer) path += "[" + index.IntegerValue.ToString(CultureInfo.InvariantCulture) + "]";
        }

        if (isCast) return RejectsFailureOfCast(storage, WithoutComputedFailures(in Register(instruction.DU)), in value, entry, path);
        return storage.RejectFailure(in value, entry, path, isSet ? StateOf(storage, instruction) : null,
            instruction.CU == WholeRecord ? default : new GesChangePath(VerbField(storage, instruction), isElement ? 1 : 0));
    }

    // The state schema of the type a verb writes, null for an internal store, whose records take no failure.
    private GesResolvedDeclaration? StateOf(GesStorage storage, in GesBytecodeInstruction instruction)
    {
        var name = FetchStringByPointer(instruction.StringIndex);
        return storage.Routed(name) is { } routed ? routed.Type.Resolved.State : storage.Store(name) is { External: true } store ? store.Type.Resolved.State : null;
    }

    // The same for a value and what a cast to the type of its place made of it.
    private static bool RejectsFailureOfCast(GesStorage storage, in GesValue before, in GesValue value, GesHandle? entry, string path)
        => storage.RejectFailure(in before, entry, path) || !value.IsFailure && storage.RejectFailure(in value, entry, path);

    private bool RejectsFailureInVerb(GesStorage storage, GesTransactionVerbKind kind, in GesBytecodeInstruction instruction)
    {
        ref readonly var target = ref Register(instruction.YRegister);
        if (storage.RejectFailure(in target, null, string.Empty)) return true;
        return kind == GesTransactionVerbKind.Append && (Register(instruction.AU).HoldsFailure || UncastRegister(storage, instruction) is not null)
            && RejectsAppendedFailure(storage, instruction, target.ObjectValue as GesHandle, VerbField(storage, instruction), new GesChangePath(VerbField(storage, instruction)));
    }

    private bool RejectsAppendedFailure(GesStorage storage, in GesBytecodeInstruction instruction, GesHandle? entry, string path, in GesChangePath place)
    {
        ref readonly var value = ref WrittenValue(instruction.AU);
        return UncastRegister(storage, instruction) is { } uncast
            ? RejectsFailureOfCast(storage, WithoutComputedFailures(in Register(uncast)), in value, entry, path)
            : storage.RejectFailure(in value, entry, path, StateOf(storage, instruction), place, append: true);
    }

    // An Append names no uncast value: it is the source of the Cast in front of it, which the compiler emits for an internal
    // store. Null without such a cast, and where neither its source nor its result holds a failure.
    private ushort? UncastRegister(GesStorage storage, in GesBytecodeInstruction instruction)
    {
        var cast = Program.Code[InstructionPointer - 2];
        if (cast.OpCode is not (Cast or CastNumeric or CastUnit or CastCustom) || cast.DestinationRegister != instruction.AU || cast.XRegister == instruction.AU) return null;
        if (!Register(cast.XRegister).HoldsFailure && !Register(instruction.AU).HoldsFailure) return null;
        var name = FetchStringByPointer(instruction.StringIndex);
        return storage.Routed(name) is null && storage.Store(name) is { External: false } ? cast.XRegister : null;
    }

    private bool RejectsFailureAtPath(GesStorage storage, in GesBytecodeInstruction instruction, in GesValue operand)
    {
        ref readonly var target = ref Register(instruction.YRegister);
        if (storage.RejectFailure(in target, null, string.Empty)) return true;
        var template = ActiveProgram!.ChangePath(instruction.CU);
        var isCast = (instruction.InstructionFlags & GesInstructionFlag.CheckedCast) != 0;
        var isAppend = (GesChangeVerb)instruction.DU == GesChangeVerb.Append;
        var isSet = (GesChangeVerb)instruction.DU == GesChangeVerb.Set;
        var indexes = template.Indexes;
        var isFailing = operand.HoldsFailure || isAppend && UncastRegister(storage, instruction) is not null;
        if (indexes == 0 && !isCast && !isAppend) return isFailing && storage.RejectFailure(in operand, target.ObjectValue as GesHandle, template.Text!, isSet ? StateOf(storage, instruction) : null, template);
        var registers = Program.UInt16IndexLists.Resolve(instruction.BU);
        for (var position = 0; position < indexes; position++) isFailing |= Register(registers[position]).IsFailure;
        if (isCast) isFailing |= Register(registers[^1]).HoldsFailure;
        if (!isFailing) return false;
        var entry = target.ObjectValue as GesHandle;
        var path = new StringBuilder();
        for (int step = 0, at = 0; step <= template.LastStep; step++)
        {
            if (step > 0) path.Append('.');
            path.Append(template.Step(step).Name);
            if (template.Step(step).Index == 0) continue;
            ref readonly var index = ref Register(registers[at++]);
            if (storage.RejectFailure(in index, entry, path.ToString())) return true;
            if (index.Kind == Integer) path.Append('[').Append(index.IntegerValue.ToString(CultureInfo.InvariantCulture)).Append(']');
        }

        if (isCast) return RejectsFailureOfCast(storage, WithoutComputedFailures(in Register(registers[^1])), in operand, entry, path.ToString());
        return isAppend ? RejectsAppendedFailure(storage, instruction, entry, path.ToString(), template) : storage.RejectFailure(in operand, entry, path.ToString(), isSet ? StateOf(storage, instruction) : null, template);
    }

    // The name of the field a verb's operand names, empty where its store is not known.
    private string VerbField(GesStorage storage, in GesBytecodeInstruction instruction)
    {
        var name = FetchStringByPointer(instruction.StringIndex);
        if (storage.Routed(name) is { } routed) return instruction.CU < routed.FieldNames.Length ? routed.FieldNames[instruction.CU] : string.Empty;
        return storage.Store(name) is { } store && store.OperandField(instruction.CU) is >= 0 and var field ? store.FieldName(field) : string.Empty;
    }
}
