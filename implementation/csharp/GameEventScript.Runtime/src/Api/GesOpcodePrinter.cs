// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using static GameEventScript.Api.GesOpcodePrinter.OperandPart;

namespace GameEventScript.Api;

// ReSharper disable InconsistentNaming
internal static class GesOpcodePrinter
{
    // Whether the instruction is a store read of keys, values or entries with the Iterate flag, which writes an iterator.
    internal static bool IsLazyStoreRead(GesBytecodeInstruction instruction)
        => instruction.OpCode is GesBytecodeOpCode.KeysOfStore or GesBytecodeOpCode.ValuesOfStore or GesBytecodeOpCode.EntriesOfStore
               or GesBytecodeOpCode.KeysOfParts or GesBytecodeOpCode.ValuesOfParts or GesBytecodeOpCode.EntriesOfParts &&
           (instruction.Modifiers & (byte)GesInstructionFlag.Iterate) != 0;

    internal static bool IsResultSend(GesBytecodeOpCode opcode)
        => opcode is >= GesBytecodeOpCode.EmitInstant and <= GesBytecodeOpCode.PublishAfter or GesBytecodeOpCode.EmitNamed or GesBytecodeOpCode.PublishNamed
            or GesBytecodeOpCode.EmitOn or GesBytecodeOpCode.PublishOn;

    internal static bool IsNamedSend(GesBytecodeOpCode opcode)
        => opcode is GesBytecodeOpCode.EmitNamed or GesBytecodeOpCode.PublishNamed;

    internal static bool IsWatchSend(GesBytecodeOpCode opcode)
        => opcode is GesBytecodeOpCode.EmitOn or GesBytecodeOpCode.PublishOn;

    internal enum OperandPart
    {
        TargetRegister,
        OutboundMessage,

        SourceRegister,
        LeftRegister,
        RightRegister,
        OperandRegister,
        ReturnRegister,
        MessageRegister,
        HandlerRegister,
        PropertyRegister,
        ObjectRegister,
        BuilderRegister,
        ItemRegister,
        KeyRegister,
        ValueRegister,
        ItemBindingRegister,
        AuxItemBindingRegister,
        WeightRegister,
        ConditionRegister,
        CollectionRegister,
        IteratorRegister,
        SourceIteratorRegister,
        SeriesRegister,
        IndexRegister,
        DefaultRegister,
        SeedRegister,
        NeedleRegister,
        FromRegister,
        ToRegister,
        StepRegister,
        MinimumRegister,
        MaximumRegister,
        AuxARegister,
        AuxBRegister,
        AuxCRegister,
        AuxDRegister,

        LocalRegisterDelta,
        DiceCount,
        DiceSideCount,
        SpatialStart,
        CountImmediate,
        IndexImmediate,
        FromImmediate,
        ToImmediate,
        StepImmediate,
        IntegerImmediate,
        FloatImmediate,
        Unit,
        FieldImmediate,
        VerbKind,
        WatchCondition,
        ArithmeticOperator,
        PathVerb,
        FailureMode,

        JumpTarget,
        EntryTarget,
        CallableEntry,
        PredicateEntry,
        NextEntry,
        ProjectionEntry,
        KeyEntry,
        ValueEntry,
        FaceRegister,

        String,
        Text,
        Tag,
        MemberName,
        TypeKind,
        PatternKind,
        SeriesKind,
        CustomTypeName,
        TypeName,
        StoreName,
        ChangePath,

        MessageShapeList,
        ArgumentNameList,
        ArgumentRegisterList,
        ItemRegisterList,
        KeyNameList,
        ValueRegisterList,
        CaptureRegisterList,
        IndexRegisterList,
        RecordRegisterList,
        SourceRegisterList,
        TargetRegisterList,
        TagRegisterList,
        RecordReference,
        ExternalReference
    }

    private static ReadOnlySpan<OperandPart> SendOperands(GesBytecodeInstruction instruction)
    {
        var indirect = (instruction.InstructionFlags & GesInstructionFlag.Indirect) != 0;
        var tags = (instruction.InstructionFlags & GesInstructionFlag.WithTags) != 0;
        var after = instruction.OpCode is GesBytecodeOpCode.EmitAfter or GesBytecodeOpCode.PublishAfter;
        if (IsWatchSend(instruction.OpCode))
        {
            var named = (instruction.DU & GesWatchWord.Named) != 0;
            return (indirect, tags, named) switch
            {
                (false, false, false) => [TargetRegister, OutboundMessage, ArgumentRegisterList, AuxBRegister, WatchCondition],
                (false, false, true) => [TargetRegister, OutboundMessage, ArgumentRegisterList, AuxBRegister, AuxCRegister, WatchCondition],
                (false, true, false) => [TargetRegister, OutboundMessage, ArgumentRegisterList, TagRegisterList, AuxBRegister, WatchCondition],
                (false, true, true) => [TargetRegister, OutboundMessage, ArgumentRegisterList, TagRegisterList, AuxBRegister, AuxCRegister, WatchCondition],
                (true, false, false) => [TargetRegister, MessageRegister, AuxBRegister, WatchCondition],
                (true, false, true) => [TargetRegister, MessageRegister, AuxBRegister, AuxCRegister, WatchCondition],
                (true, true, false) => [TargetRegister, MessageRegister, TagRegisterList, AuxBRegister, WatchCondition],
                (true, true, true) => [TargetRegister, MessageRegister, TagRegisterList, AuxBRegister, AuxCRegister, WatchCondition],
            };
        }
        if (IsNamedSend(instruction.OpCode))
        {
            return (indirect, tags) switch
            {
                (false, false) => [TargetRegister, OutboundMessage, ArgumentRegisterList, AuxBRegister, AuxCRegister],
                (false, true) => [TargetRegister, OutboundMessage, ArgumentRegisterList, TagRegisterList, AuxBRegister, AuxCRegister],
                (true, false) => [TargetRegister, MessageRegister, AuxBRegister, AuxCRegister],
                (true, true) => [TargetRegister, MessageRegister, TagRegisterList, AuxBRegister, AuxCRegister],
            };
        }
        return (indirect, tags, after) switch
        {
            (false, false, false) => [TargetRegister, OutboundMessage, ArgumentRegisterList],
            (false, false, true) => [TargetRegister, OutboundMessage, ArgumentRegisterList, AuxBRegister],
            (false, true, false) => [TargetRegister, OutboundMessage, ArgumentRegisterList, TagRegisterList],
            (false, true, true) => [TargetRegister, OutboundMessage, ArgumentRegisterList, TagRegisterList, AuxBRegister],
            (true, false, false) => [TargetRegister, MessageRegister],
            (true, false, true) => [TargetRegister, MessageRegister, AuxBRegister],
            (true, true, false) => [TargetRegister, MessageRegister, TagRegisterList],
            (true, true, true) => [TargetRegister, MessageRegister, TagRegisterList, AuxBRegister],
        };
    }

    internal static ReadOnlySpan<OperandPart> PrintInstruction(GesBytecodeInstruction instruction)
    {
        return instruction.OpCode switch
        {
            GesBytecodeOpCode.Nop => [],
            GesBytecodeOpCode.RegisterLocals => [LocalRegisterDelta],
            GesBytecodeOpCode.Jump => [JumpTarget],
            GesBytecodeOpCode.JumpIfTrue => [ConditionRegister, JumpTarget],
            GesBytecodeOpCode.JumpIfFalse => [ConditionRegister, JumpTarget],
            GesBytecodeOpCode.JumpIfNotTrue => [ConditionRegister, JumpTarget],
            GesBytecodeOpCode.JumpIfNothing => [ConditionRegister, JumpTarget],
            GesBytecodeOpCode.Call => [TargetRegister, CallableEntry],
            GesBytecodeOpCode.CreateSeries => [TargetRegister, SeriesKind],
            GesBytecodeOpCode.CallExternal => [TargetRegister, ExternalReference, ArgumentRegisterList],
            GesBytecodeOpCode.ReturnVoid => [],
            GesBytecodeOpCode.ReturnValue => [ReturnRegister],

            GesBytecodeOpCode.EmitInstant or GesBytecodeOpCode.EmitAfter or GesBytecodeOpCode.PublishInstant or GesBytecodeOpCode.PublishAfter
                or GesBytecodeOpCode.EmitNamed or GesBytecodeOpCode.PublishNamed or GesBytecodeOpCode.EmitOn or GesBytecodeOpCode.PublishOn => SendOperands(instruction),
            GesBytecodeOpCode.CancelTimers => instruction.AU == 0 ? [TargetRegister, SourceRegister, CountImmediate] : [TargetRegister, CountImmediate],
            GesBytecodeOpCode.Subscribe or GesBytecodeOpCode.Unsubscribe => instruction.AU == 2 ? [TargetRegister, SourceRegister, RightRegister, CountImmediate] : [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.TransactionBegin => (instruction.InstructionFlags & GesInstructionFlag.Keyed) != 0 ? [SourceRegister, JumpTarget] : [],
            GesBytecodeOpCode.TransactionArithmetic => (instruction.InstructionFlags & GesInstructionFlag.Element) != 0
                ? [ArithmeticOperator, StoreName, ObjectRegister, ValueRegister, FieldImmediate, AuxBRegister]
                : [ArithmeticOperator, StoreName, ObjectRegister, ValueRegister, FieldImmediate],
            GesBytecodeOpCode.TransactionStore => ((instruction.InstructionFlags & GesInstructionFlag.Element) != 0, (instruction.InstructionFlags & GesInstructionFlag.CheckedCast) != 0) switch
            {
                (false, false) => [StoreName, ObjectRegister, ValueRegister, FieldImmediate],
                (true, false) => [StoreName, ObjectRegister, ValueRegister, FieldImmediate, AuxBRegister],
                (false, true) => [StoreName, ObjectRegister, ValueRegister, FieldImmediate, AuxDRegister],
                (true, true) => [StoreName, ObjectRegister, ValueRegister, FieldImmediate, AuxBRegister, AuxDRegister],
            },
            GesBytecodeOpCode.TransactionVerb => (GesTransactionVerbKind)instruction.DU switch
            {
                GesTransactionVerbKind.Append => [VerbKind, StoreName, ObjectRegister, ValueRegister, FieldImmediate, CountImmediate],
                GesTransactionVerbKind.RemoveFirst => [VerbKind, StoreName, ObjectRegister, FieldImmediate],
                GesTransactionVerbKind.SetDefaults => [VerbKind, StoreName, ObjectRegister],
                GesTransactionVerbKind.RemoveEntry or GesTransactionVerbKind.RemoveParts => [VerbKind, StoreName, ObjectRegister],
                GesTransactionVerbKind.RemoveStore => [VerbKind, StoreName],
                _ => [VerbKind, FieldImmediate],
            },
            GesBytecodeOpCode.TransactionPath => instruction.DU switch
            {
                (ushort)GesChangeVerb.RemoveFirst => [PathVerb, StoreName, ObjectRegister, ChangePath, IndexRegisterList],
                GesPathVerb.Defaults => [PathVerb, StoreName, ChangePath, JumpTarget],
                GesPathVerb.SetDefaults => [PathVerb, StoreName, ChangePath, RecordRegisterList, CountImmediate],
                _ => [PathVerb, StoreName, ObjectRegister, ValueRegister, ChangePath, IndexRegisterList],
            },
            GesBytecodeOpCode.TransactionNext => [TargetRegister, StoreName, JumpTarget],
            GesBytecodeOpCode.TransactionReplace => [StoreName, ObjectRegister],
            GesBytecodeOpCode.TransactionCommit => (instruction.InstructionFlags & GesInstructionFlag.WithHandle) != 0 ? [TargetRegister] : [],
            GesBytecodeOpCode.MakeHandle => (instruction.InstructionFlags & GesInstructionFlag.Element) != 0
                ? [TargetRegister, StoreName, ObjectRegister, AuxARegister]
                : [TargetRegister, StoreName, ObjectRegister],
            GesBytecodeOpCode.StoreBytes => [TargetRegister, StoreName],
            GesBytecodeOpCode.TransactionDefaults => [StoreName, JumpTarget],
            GesBytecodeOpCode.EmitMessage => [OutboundMessage, ArgumentRegisterList],
            GesBytecodeOpCode.EmitMessageWithTags => [OutboundMessage, ArgumentRegisterList, TagRegisterList],
            GesBytecodeOpCode.EmitMessageValue => [MessageRegister],
            GesBytecodeOpCode.EmitMessageValueWithTags => [MessageRegister, TagRegisterList],
            GesBytecodeOpCode.PublishMessage => [OutboundMessage, ArgumentRegisterList],
            GesBytecodeOpCode.PublishMessageWithTags => [OutboundMessage, ArgumentRegisterList, TagRegisterList],
            GesBytecodeOpCode.PublishMessageValue => [MessageRegister],
            GesBytecodeOpCode.PublishMessageValueWithTags => [MessageRegister, TagRegisterList],

            GesBytecodeOpCode.Cast => [TargetRegister, SourceRegister, TypeKind],
            GesBytecodeOpCode.CastCustom => [TargetRegister, SourceRegister, CustomTypeName],
            GesBytecodeOpCode.CastUnit => [TargetRegister, SourceRegister, Unit],
            GesBytecodeOpCode.CastNumeric => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.ConstructData => [TargetRegister, Text, ArgumentRegisterList, ArgumentNameList],
            GesBytecodeOpCode.SplitText => [TargetRegister, SourceRegister, RightRegister, CountImmediate],
            GesBytecodeOpCode.ParseLiteral => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.CheckType => [TargetRegister, SourceRegister, TypeKind],
            GesBytecodeOpCode.CheckCustomType => [TargetRegister, SourceRegister, CustomTypeName],
            GesBytecodeOpCode.CheckUnit => [TargetRegister, SourceRegister, Unit],
            GesBytecodeOpCode.CheckNumeric => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.CheckInteger => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.CheckFractional => [TargetRegister, SourceRegister],

            GesBytecodeOpCode.Move => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.MemberAccess => [TargetRegister, MemberName, ObjectRegister],
            GesBytecodeOpCode.IndexAccess => [TargetRegister, IndexImmediate, ObjectRegister],
            GesBytecodeOpCode.PropertyAccess => [TargetRegister, PropertyRegister, ObjectRegister],
            GesBytecodeOpCode.BindHandler => [TargetRegister, HandlerRegister, ArgumentRegisterList],

            GesBytecodeOpCode.LoadNothing => [TargetRegister],
            GesBytecodeOpCode.LoadTrue => [TargetRegister],
            GesBytecodeOpCode.LoadFalse => [TargetRegister],
            GesBytecodeOpCode.LoadInteger => [TargetRegister, IntegerImmediate, Unit],
            GesBytecodeOpCode.LoadFloat => [TargetRegister, FloatImmediate, Unit],
            GesBytecodeOpCode.LoadPercentage => [TargetRegister, FloatImmediate],
            GesBytecodeOpCode.LoadText => [TargetRegister, Text],
            GesBytecodeOpCode.LoadTag => [TargetRegister, Tag],
            GesBytecodeOpCode.LoadHandler => [TargetRegister, MessageShapeList],
            GesBytecodeOpCode.LoadType => [TargetRegister, TypeName],
            GesBytecodeOpCode.TypeOf => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.Failure => instruction.AU == (ushort)GesFailureMode.CreateWithDetails ? [TargetRegister, FailureMode, SourceRegister, RightRegister] : [TargetRegister, FailureMode, SourceRegister],
            GesBytecodeOpCode.CheckSignature => [TargetRegister, SourceRegister, MessageShapeList],
            GesBytecodeOpCode.LoadMessage => [TargetRegister, MessageShapeList, ArgumentRegisterList],

            GesBytecodeOpCode.StageRegister => [SourceRegister],
            GesBytecodeOpCode.StageNothing => [],
            GesBytecodeOpCode.StageTrue => [],
            GesBytecodeOpCode.StageFalse => [],
            GesBytecodeOpCode.StageInteger => [IntegerImmediate, Unit],
            GesBytecodeOpCode.StageFloat => [FloatImmediate, Unit],
            GesBytecodeOpCode.StageText => [Text],
            GesBytecodeOpCode.StageTag => [Tag],
            GesBytecodeOpCode.StagePercentage => [FloatImmediate],

            GesBytecodeOpCode.CreateDice => [TargetRegister, DiceCount, DiceSideCount],
            GesBytecodeOpCode.CreateVector => [TargetRegister, SpatialStart],
            GesBytecodeOpCode.CreatePoint => [TargetRegister, SpatialStart],
            GesBytecodeOpCode.CreateList => [TargetRegister],
            GesBytecodeOpCode.CreateMap => [TargetRegister, KeyNameList],
            GesBytecodeOpCode.CreateRange => [TargetRegister, FromRegister, ToRegister],
            GesBytecodeOpCode.CreateRangeWithStep => [TargetRegister, FromRegister, ToRegister, StepRegister],
            GesBytecodeOpCode.CreateRangeIterator => [TargetRegister, FromRegister, ToRegister],
            GesBytecodeOpCode.CreateRangeIteratorWithStep => [TargetRegister, FromRegister, ToRegister, StepRegister],
            GesBytecodeOpCode.CreateRangeIteratorShort => [TargetRegister, FromImmediate, ToImmediate, StepImmediate],
            GesBytecodeOpCode.CreateRecord => [TargetRegister, RecordReference],
            GesBytecodeOpCode.CreateRecordValue => [TargetRegister, SourceRegister, CustomTypeName],
            GesBytecodeOpCode.CreateExternalType => [TargetRegister, ExternalReference, ArgumentNameList],
            GesBytecodeOpCode.HasValue => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.IsEmpty => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Default => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.CountStore => [TargetRegister, CustomTypeName],
            GesBytecodeOpCode.KeysOfStore => [TargetRegister, CustomTypeName],
            GesBytecodeOpCode.ValuesOfStore => [TargetRegister, CustomTypeName],
            GesBytecodeOpCode.EntriesOfStore => [TargetRegister, CustomTypeName],
            GesBytecodeOpCode.CountParts => [TargetRegister, SourceRegister, CustomTypeName],
            GesBytecodeOpCode.KeysOfParts => [TargetRegister, SourceRegister, CustomTypeName],
            GesBytecodeOpCode.ValuesOfParts => [TargetRegister, SourceRegister, CustomTypeName],
            GesBytecodeOpCode.EntriesOfParts => [TargetRegister, SourceRegister, CustomTypeName],

            GesBytecodeOpCode.Or => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.And => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Xor => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Implies => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Not => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Equal => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.NotEqual => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Less => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Greater => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.LessOrEqual => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.GreaterOrEqual => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Add => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Subtract => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Multiply => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Divide => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Power => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.IntegerDivide => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Modulo => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Remainder => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Min => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Max => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Negate => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Abs => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.LogN => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Chance => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Clamp => [TargetRegister, SourceRegister, MinimumRegister, MaximumRegister],
            GesBytecodeOpCode.RandomTake => [TargetRegister, FromRegister, ToRegister],
            GesBytecodeOpCode.RandomTakeFloat => [TargetRegister, FromRegister, ToRegister],
            GesBytecodeOpCode.RandomPush => [SeedRegister],
            GesBytecodeOpCode.RandomPushConstant => [IntegerImmediate],
            GesBytecodeOpCode.RandomPop => [],
            GesBytecodeOpCode.Term => [TargetRegister, SeriesRegister, IndexRegister],
            GesBytecodeOpCode.Exp => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Floor => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Ceil => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Truncate => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.RoundHalfEven => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.RoundHalfUp => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.RoundHalfDown => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.DegreeToRadians => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.DegreeFromRadians => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.WrapDegree => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Sin => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Cos => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Tan => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Asin => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Acos => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Atan => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Atan2 => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Hypot2D => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Hypot3D => [TargetRegister, LeftRegister, RightRegister, AuxARegister],
            GesBytecodeOpCode.Distance => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Distance2D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister],
            GesBytecodeOpCode.Distance3D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister, AuxCRegister, AuxDRegister],
            GesBytecodeOpCode.DistanceSquared => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.DistanceSquared2D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister],
            GesBytecodeOpCode.DistanceSquared3D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister, AuxCRegister, AuxDRegister],
            GesBytecodeOpCode.LengthSquared => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.LengthSquared2D => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.LengthSquared3D => [TargetRegister, LeftRegister, RightRegister, AuxARegister],
            GesBytecodeOpCode.Normalize => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Normalize2D => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Normalize3D => [TargetRegister, LeftRegister, RightRegister, AuxARegister],
            GesBytecodeOpCode.Dot => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Dot2D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister],
            GesBytecodeOpCode.Dot3D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister, AuxCRegister, AuxDRegister],
            GesBytecodeOpCode.Cross => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Cross2D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister],
            GesBytecodeOpCode.Cross3D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister, AuxCRegister, AuxDRegister],
            GesBytecodeOpCode.AngleBetween => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.AngleBetween2D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister],
            GesBytecodeOpCode.AngleBetween3D => [TargetRegister, LeftRegister, RightRegister, AuxARegister, AuxBRegister, AuxCRegister, AuxDRegister],
            GesBytecodeOpCode.TakeFirst => [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.DropFirst => [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.TakeLast => [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.DropLast => [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.TakeHighest => [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.TakeLowest => [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.DropHighest => [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.DropLowest => [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.OneRandom => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.TakeRandom => [TargetRegister, SourceRegister, CountImmediate],
            GesBytecodeOpCode.OneWeighted => [TargetRegister, SourceRegister, WeightRegister],
            GesBytecodeOpCode.TakeWeighted => [TargetRegister, SourceRegister, CountImmediate, WeightRegister],

            GesBytecodeOpCode.Count => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.StartsWith => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.EndsWith => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Contains => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.ContainsAny => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.ContainsAll => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.ContainsValue => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Union => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Intersect => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.Zip => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.KeysOfMap => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.ValuesOfMap => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.EntriesOfMap => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.First => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Last => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Single => [TargetRegister, OperandRegister],
            GesBytecodeOpCode.Cartesian => [TargetRegister, LeftRegister, RightRegister],
            GesBytecodeOpCode.IteratorCreate => (instruction.Modifiers >> 5) is 0 or 6 ? [TargetRegister, CollectionRegister] : [TargetRegister, SourceRegisterList],
            GesBytecodeOpCode.IteratorCreateOrJump => (instruction.Modifiers >> 5) is 0 or 6 ? [TargetRegister, CollectionRegister, JumpTarget] : [TargetRegister, SourceRegisterList, JumpTarget],
            GesBytecodeOpCode.IteratorNext => instruction.Modifiers == 0 ? [TargetRegister, IteratorRegister, JumpTarget] : [TargetRegisterList, IteratorRegister, JumpTarget],
            GesBytecodeOpCode.IteratorClose => [IteratorRegister],

            GesBytecodeOpCode.HasAny => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.HasAll => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.Distinct => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.SortAscending => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.SortDescending => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.Reverse => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.Shuffle => [TargetRegister, SourceRegister],
            GesBytecodeOpCode.ListBuilderCreate => [TargetRegister],
            GesBytecodeOpCode.ListBuilderAdd => [BuilderRegister, ItemRegister],
            GesBytecodeOpCode.ListBuilderFinish => [TargetRegister, BuilderRegister],
            GesBytecodeOpCode.MapBuilderCreate => [TargetRegister],
            GesBytecodeOpCode.MapBuilderAdd => [BuilderRegister, KeyRegister, ValueRegister],
            GesBytecodeOpCode.MapBuilderFinish => [TargetRegister, BuilderRegister],
            GesBytecodeOpCode.DistinctBuilderCreate => [TargetRegister],
            GesBytecodeOpCode.DistinctBuilderAdd => [BuilderRegister, KeyRegister, ValueRegister],
            GesBytecodeOpCode.DistinctBuilderFinish => [TargetRegister, BuilderRegister],
            GesBytecodeOpCode.GroupBuilderCreate => [TargetRegister],
            GesBytecodeOpCode.GroupBuilderAdd => [BuilderRegister, KeyRegister, ValueRegister],
            GesBytecodeOpCode.GroupBuilderFinish => [TargetRegister, BuilderRegister],
            GesBytecodeOpCode.OrderBuilderCreate => [TargetRegister],
            GesBytecodeOpCode.OrderBuilderAdd => [BuilderRegister, KeyRegister, ValueRegister],
            GesBytecodeOpCode.OrderBuilderFinishAscending => [TargetRegister, BuilderRegister],
            GesBytecodeOpCode.OrderBuilderFinishDescending => [TargetRegister, BuilderRegister],
            GesBytecodeOpCode.HasPattern => instruction.AU == (ushort)GesBytecodePatternKind.CountFace
                ? [TargetRegister, IteratorRegister, PatternKind, CountImmediate, FaceRegister]
                : instruction.AU == (ushort)GesBytecodePatternKind.CountAny
                    ? [TargetRegister, IteratorRegister, PatternKind, CountImmediate]
                    : [TargetRegister, IteratorRegister, PatternKind],
            GesBytecodeOpCode.TakePattern => instruction.AU == (ushort)GesBytecodePatternKind.CountFace
                ? [TargetRegister, IteratorRegister, PatternKind, CountImmediate, FaceRegister]
                : instruction.AU == (ushort)GesBytecodePatternKind.CountAny
                    ? [TargetRegister, IteratorRegister, PatternKind, CountImmediate]
                    : [TargetRegister, IteratorRegister, PatternKind],

            _ => throw new ArgumentOutOfRangeException(nameof(instruction.OpCode), instruction.OpCode, null)
        };
    }
}
