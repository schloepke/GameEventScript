// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private bool Send(GesBytecodeInstruction instruction, GesContext context)
    {
        long microseconds = 0;
        if (instruction.OpCode is GesBytecodeOpCode.EmitAfter or GesBytecodeOpCode.PublishAfter && !TryReadDelay(instruction.BU, out microseconds)) return false;
        var publish = instruction.OpCode is GesBytecodeOpCode.PublishInstant or GesBytecodeOpCode.PublishAfter;
        return SendResolved(instruction, publish, context, microseconds, null, false);
    }

    private bool SendNamed(GesBytecodeInstruction instruction, GesContext context)
    {
        if (!TryReadDelay(instruction.BU, out var microseconds) || !TryReadTimerName(instruction.CU, out var name)) return false;
        var repeat = (instruction.InstructionFlags & GesInstructionFlag.Repeat) != 0;
        if (repeat && microseconds == 0) return false;
        return SendResolved(instruction, instruction.OpCode == GesBytecodeOpCode.PublishNamed, context, microseconds, name, repeat);
    }

    private bool ExecuteCancelTimers(GesBytecodeInstruction instruction, GesContext context)
    {
        object? name = null;
        if (instruction.AU == 0 && !TryReadTimerName(instruction.XRegister, out name)) return false;
        return context.CancelTimers(instruction.AU, name);
    }

    private bool ExecuteSubscribe(GesBytecodeInstruction instruction, GesContext context)
        => TryReadSubscriptionTarget(instruction, out var typeName, out var handle) && context.Subscribe(typeName, handle, instruction.AU == 2);

    private bool ExecuteUnsubscribe(GesBytecodeInstruction instruction, GesContext context)
        => TryReadSubscriptionTarget(instruction, out var typeName, out var handle) && context.Unsubscribe(typeName, handle, instruction.AU == 2);

    // Mode 0 holds a handle in X; modes 1 (store) and 2 (root) a type name as Text in X, mode 2 also the root's handle in Y.
    // Anything else subscribes nothing.
    private bool TryReadSubscriptionTarget(GesBytecodeInstruction instruction, out string typeName, out GesHandle? handle)
    {
        ref readonly var target = ref Register(instruction.XRegister);
        if (instruction.AU == 0)
        {
            handle = target.Kind is Handle ? target.ObjectValue as GesHandle : null;
            typeName = handle?.TypeName ?? "";
            return handle is not null;
        }

        typeName = target.Kind is Text ? target.TextValue : "";
        if (instruction.AU == 1)
        {
            handle = null;
            return typeName.Length > 0;
        }

        ref readonly var root = ref Register(instruction.YRegister);
        handle = root.Kind is Handle ? root.ObjectValue as GesHandle : null;
        return typeName.Length > 0 && handle is { HasPart: false };
    }

    // A Text or Tag names a timer by its text, a handle by itself (specs/HostRuntime.md#named-timers).
    private bool TryReadTimerName(ushort register, out object name)
    {
        ref readonly var key = ref Register(register);
        if (key.Kind is Text or Tag)
        {
            name = key.TextValue;
            return true;
        }

        name = key.ObjectValue as GesHandle ?? (object)"";
        return key.Kind is Handle && key.ObjectValue is GesHandle;
    }

    // A delay is a seconds Quantity rounded up to whole microseconds; negative or unrepresentable delays fail.
    private bool TryReadDelay(ushort register, out long microseconds)
    {
        microseconds = 0;
        ref readonly var delay = ref Register(register);
        // An exact Duration counts its milliseconds (specs/Semantics/Time.md#exact-durations-and-time-quantities); a calendar one has no fixed length.
        if (delay.Kind == Duration)
        {
            if (delay.ObjectValue is not null || delay.IntegerValue < 0) return false;
            microseconds = delay.IntegerValue * 1000;
            return true;
        }

        if (delay.Kind is not (Integer or Float) || delay.Unit != GesQuantityUnit.UnitSecond) return false;
        if (delay.Kind == Integer)
        {
            if (delay.IntegerValue < 0 || delay.IntegerValue > long.MaxValue / 1_000_000) return false;
            microseconds = delay.IntegerValue * 1_000_000;
            return true;
        }
        var rounded = Math.Ceiling(delay.FloatValue * 1_000_000);
        if (delay.FloatValue < 0 || double.IsNaN(rounded) || rounded < 0 || rounded >= 9223372036854775808d) return false;
        microseconds = (long)rounded;
        return true;
    }

    private bool SendResolved(GesBytecodeInstruction instruction, bool publish, GesContext context, long? delay, object? name, bool repeat)
    {
        var tags = (instruction.InstructionFlags & GesInstructionFlag.WithTags) != 0;
        try
        {
            if ((instruction.InstructionFlags & GesInstructionFlag.Indirect) != 0)
            {
                var message = Register(instruction.XRegister);
                return tags ? EmitOrPublishMessageValueWithTags(message, Program.UInt16IndexLists.Resolve(instruction.AU), publish, context, delay, name, repeat)
                    : EmitOrPublishMessageValue(message, publish, context, delay, name, repeat);
            }
            return tags ? EmitOrPublishMessageWithTags(instruction.BindId, Program.UInt16IndexLists.Resolve(instruction.YRegister), Program.UInt16IndexLists.Resolve(instruction.AU), publish, context, delay, name, repeat)
                : EmitOrPublishMessage(instruction.BindId, Program.UInt16IndexLists.Resolve(instruction.YRegister), publish, context, delay, name, repeat);
        }
        catch (ArgumentException) { return false; }
    }

    // The deferred send that the message being built sets up, or null for an ordinary send (specs/HostRuntime.md#deferred-sends).
    private GesWatchRequest? _watch;
    private GesWatchRequest? _watchRequest;

    private sealed class GesWatchRequest
    {
        internal GesWatchCondition Condition;
        internal bool Every;
        internal object? Name;
        internal GesHandle? Key;
        internal string TypeName = "";
        internal int BoundIndex;
    }

    private bool ExecuteEmitOn(GesBytecodeInstruction instruction, GesContext context) => SetUpWatch(instruction, context);

    private bool ExecutePublishOn(GesBytecodeInstruction instruction, GesContext context) => SetUpWatch(instruction, context);

    // `emit|publish on [every] CONDITION of X [as name] [named key] Message(...)`: true when the send watches or is queued.
    private bool SetUpWatch(GesBytecodeInstruction instruction, GesContext context)
    {
        var word = instruction.DU;
        var request = _watchRequest ??= new();
        request.Condition = (GesWatchCondition)(word & GesWatchWord.ConditionMask);
        request.Every = (instruction.InstructionFlags & GesInstructionFlag.Repeat) != 0;
        request.BoundIndex = (word >> GesWatchWord.BoundShift) - 1;
        request.Name = null;
        if ((word & GesWatchWord.Named) != 0 && !TryReadTimerName(instruction.CU, out request.Name!)) return false;
        ref readonly var watched = ref Register(instruction.BU);
        if ((word & GesWatchWord.Store) != 0)
        {
            if (watched.Kind is not Text) return false;
            request.Key = null;
            request.TypeName = watched.TextValue;
        }
        else
        {
            if (watched.Kind is not Handle || watched.ObjectValue is not GesHandle handle) return false;
            request.Key = handle;
            request.TypeName = handle.TypeName;
        }

        _watch = request;
        try { return SendResolved(instruction, instruction.OpCode == GesBytecodeOpCode.PublishOn, context, null, null, false); }
        finally { _watch = null; }
    }

    private bool Deliver(GameEventScriptMessage message, bool publish, GesContext context, long? delay, object? name, bool repeat)
        => _watch is { } watch ? watch.BoundIndex < message.Arguments.Count && context.Watch(message, publish, watch.Condition, watch.Every, watch.Name, watch.Key, watch.TypeName, watch.BoundIndex)
            : name is not null ? context.SendNamed(message, publish, delay ?? 0, name, repeat)
            : delay is { } microseconds ? context.Send(message, publish, microseconds)
            : publish ? context.PublishUnchecked(message).AnyAccepted : context.EmitUnchecked(message);

    private bool EmitOrPublishMessage(ushort outboundMessageSignatureIndex, GesUInt16IndexList argumentRegisters, bool publish, GesContext context, long? delay = null, object? name = null, bool repeat = false)
    {
        if (outboundMessageSignatureIndex >= OutboundMessageSignatures.Length) return false;
        var signature = OutboundMessageSignatures[outboundMessageSignatureIndex];
        if (!signature.IsValid || argumentRegisters.Length != signature.ArgumentNames.Count) return false;

        try
        {
            GesMessageArguments arguments;
            if (argumentRegisters.Length == 0)
            {
                arguments = GesMessageArguments.Empty;
            }
            else
            {
                var values = new GesValue[argumentRegisters.Length];
                for (var index = 0; index < argumentRegisters.Length; index++)
                {
                    values[index] = Register(argumentRegisters[index]);
                }

                arguments = GesMessageArguments.CreatePrecomputed(signature.ArgumentNames, values);
            }

            var message = GameEventScriptMessage.CreatePrecomputed(signature.Name, arguments, signature.SignatureId);
            return Deliver(message, publish, context, delay, name, repeat);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private bool EmitOrPublishMessageWithTags(
        ushort outboundMessageSignatureIndex,
        GesUInt16IndexList argumentRegisters,
        GesUInt16IndexList tagRegisters,
        bool publish,
        GesContext context, long? delay = null, object? name = null, bool repeat = false)
    {
        if (outboundMessageSignatureIndex >= OutboundMessageSignatures.Length) return false;
        var signature = OutboundMessageSignatures[outboundMessageSignatureIndex];
        if (!signature.IsValid || argumentRegisters.Length != signature.ArgumentNames.Count) return false;

        try
        {
            var tags = new GesMessageTags.Builder(tagRegisters.Length);
            for (var index = 0; index < tagRegisters.Length; index++)
            {
                AddTags(ref tags, in Register(tagRegisters[index]));
            }

            GesMessageArguments arguments;
            if (argumentRegisters.Length == 0)
            {
                arguments = GesMessageArguments.Empty;
            }
            else
            {
                var values = new GesValue[argumentRegisters.Length];
                for (var index = 0; index < argumentRegisters.Length; index++)
                {
                    values[index] = Register(argumentRegisters[index]);
                }

                arguments = GesMessageArguments.CreatePrecomputed(signature.ArgumentNames, values);
            }

            var message = GameEventScriptMessage.CreatePrecomputedWithNormalizedTags(signature.Name, arguments, signature.SignatureId, tags.ToTags());
            return Deliver(message, publish, context, delay, name, repeat);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private bool EmitOrPublishMessageValue(in GesValue messageValue, bool publish, GesContext context, long? delay = null, object? name = null, bool repeat = false)
    {
        if (messageValue.Kind is Message && messageValue.ObjectValue is GameEventScriptMessage msg)
        {
            return Deliver(msg, publish, context, delay, name, repeat);
        }
        return false;
    }

    private bool EmitOrPublishMessageValueWithTags(in GesValue messageValue, GesUInt16IndexList tagRegisters, bool publish, GesContext context, long? delay = null, object? name = null, bool repeat = false)
    {
        if (messageValue.Kind is not Message || messageValue.ObjectValue is not GameEventScriptMessage msg) return false;
        try
        {
            var tags = new GesMessageTags.Builder(tagRegisters.Length);
            for (var index = 0; index < tagRegisters.Length; index++)
            {
                AddTags(ref tags, in Register(tagRegisters[index]));
            }
            // The clause replaces the tags the message has.
            var message = GameEventScriptMessage.CreatePrecomputedWithNormalizedTags(msg.Name, msg.Arguments, msg.SignatureId, tags.ToTags());
            return Deliver(message, publish, context, delay, name, repeat);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void AddTags(ref GesMessageTags.Builder tags, in GesValue value)
    {
        if (value.Kind is List && value.ObjectValue is GesValue[] values)
        {
            for (var index = 0; index < values.Length; index++)
            {
                AddTags(ref tags, in values[index]);
            }
        }
        else if (value.Kind is Tag)
        {
            tags.Add(value.TagName);
        }
        else
        {
            // `_` is no tag name, so `nothing` makes the tag clause invalid.
            tags.Add(value.IsNothing ? "_" : value.TextValue.Length > 0 || value.Kind is Text ? value.TextValue : value.ToText);
        }
    }
}
