// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesOpcodePrinter.OperandPart;

namespace GameEventScript.Api;

/// <summary>
/// Creates an assembler-style disassembly of a portable GameEventScript program.
/// </summary>
internal static class GesProgramDumper
{
    private const string CodeIndent = "\t\t\t\t\t";
    private const string RegionSeparator = "// -------------------------------------------------------------------------------";
    private const ushort NoAddress = 0xFFFF;

    /// <summary>
    /// Dumps program metadata, tables, binds, and code as an assembler-like text format.
    /// </summary>
    public static string Dump(GameEventScriptProgram program)
        => Dump(program, includeInstructionAddresses: false);

    /// <summary>
    /// Dumps program metadata, tables, binds, and code as an assembler-like text format.
    /// </summary>
    public static string Dump(GameEventScriptProgram program, bool includeInstructionAddresses)
    {
        var context = new DisassemblyContext(program);
        var builder = new StringBuilder();

        AppendHeader(builder, program);

        builder
            .Append(".gesb ").Append(program.FormatVersion.ToString(CultureInfo.InvariantCulture)).AppendLine()
            .Append(".module \"").Append(Escape(program.ModuleName)).AppendLine("\"")
            .Append(".program-version ").Append(program.ProgramVersion.ToString(CultureInfo.InvariantCulture)).AppendLine();

        AppendSourceSegments(builder, program);
        AppendTextSegment(builder, context);
        AppendListSegment(builder, context);
        AppendBindSegment(builder, context);
        AppendCodeSegment(builder, context, includeInstructionAddresses);
        return builder.ToString();
    }

    private static void AppendHeader(StringBuilder builder, GameEventScriptProgram program)
    {
        builder
            .AppendLine(RegionSeparator)
            .Append("//  Module: ").AppendLine(program.ModuleName)
            .AppendLine("//  Type: Game Event Script Assembler")
            .Append("//  Format version: ").Append(program.FormatVersion.ToString(CultureInfo.InvariantCulture)).AppendLine(".0")
            .AppendLine(RegionSeparator);

        builder.AppendLine();
    }

    private static void AppendSourceSegments(StringBuilder builder, GameEventScriptProgram program)
    {
        if (program.SourceArchive is null) return;
        for (var index = 0; index < program.SourceArchive.Sources.Count; index++)
        {
            var source = program.SourceArchive.Sources[index];
            var regionName = "Source: " + source.SourceName;
            AppendRegionStart(builder, regionName);
            builder.Append(".segment source \"").Append(Escape(source.SourceName)).AppendLine("\"").AppendLine();
            AppendEmbeddedSource(builder, source.ResolveText());
            AppendRegionEnd(builder, regionName);
        }
    }

    private static void AppendRegionStart(StringBuilder builder, string name)
    {
        EnsureBlankLine(builder);
        builder
            .AppendLine(RegionSeparator)
            .Append(".region \"").Append(Escape(name)).AppendLine("\"")
            .AppendLine();
    }

    private static void AppendRegionEnd(StringBuilder builder, string name)
    {
        EnsureBlankLine(builder);
        builder
            .Append(".region-end \"").Append(Escape(name)).AppendLine("\"")
            .AppendLine(RegionSeparator);
    }

    private static void AppendEmbeddedSource(StringBuilder builder, string scriptSource)
    {
        var normalized = scriptSource.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        builder.Append(normalized);
        if (normalized.Length == 0 || normalized[^1] != '\n')
        {
            builder.AppendLine();
        }
    }

    private static void AppendTextSegment(StringBuilder builder, DisassemblyContext context)
    {
        AppendRegionStart(builder, "Text");
        builder.AppendLine(".segment text").AppendLine();
        for (var i = 0; i < context.Program.StringConstants.Slices.Length; i++)
        {
            AppendAlignedLabel(builder, context.TextLabel(i))
                .Append(".text \"")
                .Append(Escape(context.Program.StringConstants.Resolve(checked((ushort)i))))
                .AppendLine("\"");
        }

        AppendRegionEnd(builder, "Text");
    }

    private static void AppendListSegment(StringBuilder builder, DisassemblyContext context)
    {
        var table = context.Program.UInt16IndexLists;
        AppendRegionStart(builder, "Lists");
        builder.AppendLine(".segment lists").AppendLine();
        for (var i = 0; i < table.Slices.Length; i++)
        {
            var label = context.ListLabel(i);
            var values = table.Resolve(checked((ushort)i));
            AppendAlignedLabel(builder, label);
            switch (context.GetListRole(i))
            {
                case ListRole.Registers:
                    builder.Append(".registers [");
                    AppendRegisters(builder, values);
                    builder.Append(']');
                    break;
                case ListRole.Texts:
                    builder.Append(".texts [");
                    AppendTextLabels(builder, context, values);
                    builder.Append(']');
                    break;
                default:
                    builder.Append(".u16 [");
                    AppendU16Values(builder, values);
                    builder.Append(']');
                    break;
            }

            AppendListComment(builder, context, values, context.GetListRole(i));
            builder.AppendLine();
        }

        AppendRegionEnd(builder, "Lists");
    }

    private static void AppendBindSegment(StringBuilder builder, DisassemblyContext context)
    {
        AppendRegionStart(builder, "Bindings");
        builder.AppendLine(".segment bind").AppendLine();
        var entries = context.Program.Bindings.Entries;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            AppendAlignedLabel(builder, context.BindLabel(i))
                .Append(".bind ")
                .Append(entry.Kind)
                .Append(" id=")
                .Append(entry.Id == NoAddress ? "none" : entry.Id.ToString(CultureInfo.InvariantCulture))
                .Append(" name=")
                .Append(context.TextLabel(entry.Name));
            // A handle type import keeps its schema hash, not text, in its argument list.
            if (entry.Kind == GesBinaryBindKind.HandleType)
            {
                builder.Append(" hash=0x").Append(HandleTypeHash(entry).ToString("x16", CultureInfo.InvariantCulture));
            }
            else if (entry.Kind == GesBinaryBindKind.StoreType)
            {
                AppendStoreType(builder, context, GesStoreTypeLayout.Read(entry.ArgumentNames));
            }
            else
            {
                builder.Append(" args=[");
                AppendTextLabels(builder, context, entry.ArgumentNames);
                builder.Append(']');
            }

            if (entry.EntryAddress != NoAddress)
            {
                builder.Append(" entry=").Append(context.CodeLabel(entry.EntryAddress));
            }

            if (entry.RequiredTags.Count > 0)
            {
                builder
                    .Append(" requiredTags=[");
                AppendTextLabels(builder, context, entry.RequiredTags);
                builder.Append(']');
            }

            if (entry.RequiredTagAlternatives.Count > 0)
            {
                builder.Append(" tagAlternatives=[");
                for (var group = 0; group < entry.RequiredTagAlternatives.Count; group++)
                {
                    builder.Append(group > 0 ? ", [" : "[");
                    AppendTextLabels(builder, context, entry.RequiredTagAlternatives[group]);
                    builder.Append(']');
                }

                builder.Append(']');
            }

            if (entry.ResolvedArguments.Count > 0)
            {
                builder.Append(" resolvedArguments=[");
                for (var position = 0; position < entry.ResolvedArguments.Count; position++)
                {
                    if (position > 0) builder.Append(", ");
                    builder.Append(entry.ResolvedArguments[position].ToString(CultureInfo.InvariantCulture));
                }

                builder.Append(']');
            }

            if (entry.ExcludedTags.Count > 0)
            {
                builder
                    .Append(" excludedTags=[");
                AppendTextLabels(builder, context, entry.ExcludedTags);
                builder.Append(']');
            }

            builder
                .Append(" // ")
                .AppendLine(FormatBindSignatureComment(context, entry));
        }

        AppendRegionEnd(builder, "Bindings");
    }

    private static void AppendCodeSegment(StringBuilder builder, DisassemblyContext context, bool includeInstructionAddresses)
    {
        var instructions = context.Program.Code.Instructions;
        AppendRegionStart(builder, "Code");
        builder.AppendLine(".segment code").AppendLine();
        uint? previousSourceId = null;
        var previousSourceLine = -1;
        var previousWasCompilerGenerated = false;
        for (var i = 0; i < instructions.Length; i++)
        {
            var hasCodeLabel = context.HasCodeLabel(i);
            var isNamedCodeEntry = hasCodeLabel && context.IsNamedCodeEntry(i);
            var inlineLocalLabel = hasCodeLabel && !isNamedCodeEntry && !includeInstructionAddresses;
            if (isNamedCodeEntry && i > 0)
            {
                EnsureBlankLine(builder);
            }

            AppendSourceComment(builder, context, checked((uint)i), ref previousSourceId, ref previousSourceLine, ref previousWasCompilerGenerated);
            if (hasCodeLabel && !inlineLocalLabel)
            {
                AppendAlignedLabel(builder, context.CodeLabel(i));
                if (context.GetCodeLabelComment(i) is { } labelComment)
                {
                    builder.Append(" // ").Append(labelComment);
                }

                builder.AppendLine();
            }

            var instruction = instructions[i];
            if (includeInstructionAddresses)
            {
                builder.Append("\t\t").Append('@').Append(i.ToString("0000", CultureInfo.InvariantCulture)).Append("\t\t");
            }
            else if (inlineLocalLabel)
            {
                AppendAlignedLabel(builder, context.CodeLabel(i));
            }
            else
            {
                builder.Append(CodeIndent);
            }

            builder.Append(instruction.OpCode);

            var operands = GesOpcodePrinter.PrintInstruction(instruction);
            for (var operandIndex = 0; operandIndex < operands.Length; operandIndex++)
            {
                var operand = FormatOperand(context, instruction, operands[operandIndex], operandIndex, i);
                if (operand.Length == 0)
                {
                    continue;
                }

                builder
                    .Append(operandIndex == 0 ? ' ' : ", ")
                    .Append(operand);
            }

            AppendInstructionFlags(builder, instruction);
            AppendInstructionComment(builder, context, instruction, operands);
            builder.AppendLine();
        }

        AppendRegionEnd(builder, "Code");
    }

    private static void AppendSourceComment(StringBuilder builder, DisassemblyContext context, uint codeAddress, ref uint? previousSourceId, ref int previousSourceLine, ref bool previousWasCompilerGenerated)
    {
        var current = context.FindSourceMapping(codeAddress);
        if (!current.HasValue)
        {
            if (!previousWasCompilerGenerated)
            {
                builder.AppendLine("// compiler-generated");
                previousWasCompilerGenerated = true;
                previousSourceId = null;
                previousSourceLine = -1;
            }
            return;
        }

        previousWasCompilerGenerated = false;
        // A source's ID is its index in a validated Program.
        var sources = context.Program.SourceMap!.Sources;
        if (current.Value.SourceId >= (uint)sources.Count) return;
        var source = sources[(int)current.Value.SourceId];
        var lineIndex = ResolveSourceLine(source, current.Value.SourceStartByteOffset);
        if (previousSourceId == current.Value.SourceId && previousSourceLine == lineIndex) return;
        previousSourceId = current.Value.SourceId;
        previousSourceLine = lineIndex;
        EnsureBlankLine(builder);
        builder
            .Append(".source-line \"")
            .Append(Escape(source.SourceName))
            .Append("\" ")
            .Append((lineIndex + 1).ToString(CultureInfo.InvariantCulture))
            .Append(" | ")
            .AppendLine(context.SourceLine(source.SourceId, lineIndex));
    }

    private static void EnsureBlankLine(StringBuilder builder)
    {
        if (builder.Length == 0) return;
        var index = builder.Length - 1;
        if (builder[index] == '\n') index--;
        if (index >= 0 && builder[index] == '\r') index--;
        if (index < 0 || builder[index] == '\n') return;
        builder.AppendLine();
    }

    // The last line that starts at or before a byte offset; line starts increase and the first is 0.
    private static int ResolveSourceLine(GesSourceMapSource source, uint byteOffset)
    {
        var low = 0;
        var high = source.LineStartByteOffsets.Count;
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            if (source.LineStartByteOffsets[middle] <= byteOffset) low = middle;
            else high = middle;
        }
        return low;
    }

    private static string FormatOperand(DisassemblyContext context, GesBytecodeInstruction instruction, GesOpcodePrinter.OperandPart part, int operandIndex, int codeAddress)
    {
        string RegisterAtAddress(ushort registerId) => context.Register(registerId, codeAddress);

        return part switch
        {
            TargetRegister => RegisterAtAddress(instruction.DestinationRegister),
            OutboundMessage => context.OutboundMessageLabel(GesOpcodePrinter.IsResultSend(instruction.OpCode) ? instruction.BindId : instruction.MessageDestination),

            SourceRegister => RegisterAtAddress(instruction.XRegister),
            LeftRegister => RegisterAtAddress(instruction.XRegister),
            OperandRegister => RegisterAtAddress(instruction.XRegister),
            ReturnRegister => RegisterAtAddress(instruction.XRegister),
            MessageRegister => RegisterAtAddress(instruction.XRegister),
            HandlerRegister => RegisterAtAddress(instruction.XRegister),
            PropertyRegister => RegisterAtAddress(instruction.XRegister),
            BuilderRegister => RegisterAtAddress(instruction.XRegister),
            ConditionRegister => RegisterAtAddress(instruction.ConditionRegister),
            CollectionRegister => RegisterAtAddress(instruction.XRegister),
            IteratorRegister => RegisterAtAddress(instruction.XRegister),
            SourceIteratorRegister => RegisterAtAddress(instruction.XRegister),
            SeriesRegister => RegisterAtAddress(instruction.XRegister),
            FromRegister => RegisterAtAddress(instruction.XRegister),

            RightRegister => RegisterAtAddress(instruction.YRegister),
            ObjectRegister => RegisterAtAddress(instruction.YRegister),
            ItemRegister => RegisterAtAddress(instruction.YRegister),
            KeyRegister => RegisterAtAddress(instruction.YRegister),
            ValueRegister => RegisterAtAddress(instruction.AU),
            IndexRegister => RegisterAtAddress(instruction.YRegister),
            DefaultRegister => RegisterAtAddress(instruction.YRegister),
            SeedRegister => RegisterAtAddress(instruction.XRegister),
            NeedleRegister => RegisterAtAddress(instruction.YRegister),
            ToRegister => RegisterAtAddress(instruction.YRegister),

            ItemBindingRegister => RegisterAtAddress(operandIndex >= 3 ? instruction.AU : instruction.YRegister),
            AuxItemBindingRegister => RegisterAtAddress(instruction.AU),
            WeightRegister => RegisterAtAddress(instruction.OpCode == GesBytecodeOpCode.TakeWeighted ? instruction.AU : instruction.YRegister),
            StepRegister => RegisterAtAddress(instruction.AU),
            MinimumRegister => RegisterAtAddress(instruction.YRegister),
            MaximumRegister => RegisterAtAddress(instruction.AU),
            AuxARegister => RegisterAtAddress(instruction.AU),
            AuxBRegister => RegisterAtAddress(instruction.BU),
            AuxCRegister => RegisterAtAddress(instruction.CU),
            AuxDRegister => RegisterAtAddress(instruction.DU),

            LocalRegisterDelta => Immediate(instruction.Count),
            DiceCount => Immediate(instruction.Count),
            DiceSideCount => Immediate(instruction.ImmediateY),
            SpatialStart => Immediate(instruction.ImmediateX),
            CountImmediate => Immediate(instruction.OpCode is GesBytecodeOpCode.SplitText or GesBytecodeOpCode.CancelTimers or GesBytecodeOpCode.Subscribe or GesBytecodeOpCode.Unsubscribe
                    or GesBytecodeOpCode.TransactionPath ? instruction.AU
                : instruction.OpCode == GesBytecodeOpCode.TransactionVerb ? instruction.BU : instruction.ImmediateY),
            IndexImmediate => Immediate(instruction.Index),
            FromImmediate => Immediate(instruction.ImmediateX),
            ToImmediate => Immediate(instruction.ImmediateY),
            StepImmediate => Immediate(instruction.AS),
            IntegerImmediate => Immediate(instruction.I64),
            FloatImmediate => Immediate(instruction.F64),
            Unit => FormatUnit(instruction.Modifiers),
            FieldImmediate => instruction.CU == ushort.MaxValue ? "entry" : instruction.OpCode == GesBytecodeOpCode.TransactionVerb && instruction.DU == (ushort)GesTransactionVerbKind.Reject
                ? ((GesTransactionReason)instruction.CU).ToString()
                : Immediate(instruction.CU),
            VerbKind => ((GesTransactionVerbKind)instruction.DU).ToString(),
            WatchCondition => FormatWatchCondition(instruction.DU),
            ArithmeticOperator => ((GesTransactionOperator)instruction.DU).ToString(),
            FailureMode => ((GesFailureMode)instruction.AU).ToString(),
            PathVerb => instruction.DU switch
            {
                GesPathVerb.Defaults => "Defaults",
                GesPathVerb.SetDefaults => "SetDefaults",
                var verb => ((GesChangeVerb)verb).ToString(),
            },

            JumpTarget => context.CodeLabel(instruction.TargetAddress),
            EntryTarget => context.CodeLabel(instruction.EntryAddress),
            CallableEntry => context.CodeLabel(instruction.EntryAddress),
            PredicateEntry => context.CodeLabel(instruction.EntryAddress),
            NextEntry => context.CodeLabel(instruction.EntryAddress),
            ProjectionEntry => context.CodeLabel(instruction.AU),
            KeyEntry => context.CodeLabel(instruction.AU),
            ValueEntry => context.CodeLabel(instruction.BU),
            FaceRegister => RegisterAtAddress(instruction.BU),

            GesOpcodePrinter.OperandPart.String => FormatTextReference(context, instruction.StringIndex),
            Text => FormatTextReference(context, instruction.StringIndex),
            Tag => FormatTextReference(context, instruction.StringIndex),
            MemberName => FormatTextReference(context, instruction.StringIndex),
            TypeKind => instruction.TypeKind.ToString(),
            PatternKind => ((GesBytecodePatternKind)instruction.AU).ToString(),
            SeriesKind => ((GesBytecodeSeriesKind)instruction.TypeOperand).ToString(),
            CustomTypeName => FormatTextReference(context, instruction.SecondaryStringIndex),
            TypeName => FormatTextReference(context, instruction.StringIndex),
            StoreName => FormatTextReference(context, instruction.StringIndex),
            ChangePath => FormatTextReference(context, instruction.CU),

            MessageShapeList => context.ListLabel(instruction.OpCode == GesBytecodeOpCode.LoadMessage ? instruction.SecondaryListIndex : instruction.ListIndex),
            ArgumentNameList => context.ListLabel(instruction.OpCode == GesBytecodeOpCode.ConstructData ? instruction.AU : instruction.ListIndex),
            ArgumentRegisterList => context.ListLabel(instruction.ListIndex),
            ItemRegisterList => context.ListLabel(instruction.ListIndex),
            SourceRegisterList => context.ListLabel(instruction.XRegister),
            TargetRegisterList => context.ListLabel(instruction.DestinationRegister),
            KeyNameList => context.ListLabel(instruction.SecondaryListIndex),
            ValueRegisterList => context.ListLabel(instruction.ListIndex),
            CaptureRegisterList => context.ListLabel(CaptureRegisterListIndex(instruction)),
            IndexRegisterList or RecordRegisterList => context.ListLabel(instruction.BU),
            TagRegisterList => context.ListLabel(GesOpcodePrinter.IsResultSend(instruction.OpCode) ? instruction.AU
                : instruction.OpCode is GesBytecodeOpCode.EmitMessageWithTags or GesBytecodeOpCode.PublishMessageWithTags
                ? instruction.SecondaryListIndex
                : instruction.ListIndex),
            RecordReference => context.RecordLabel(instruction.BindId),
            ExternalReference => context.ExternalReferenceLabel(instruction.OpCode, instruction.BindId),

            _ => throw new ArgumentOutOfRangeException(nameof(part), part, null)
        };
    }

    private static ushort CaptureRegisterListIndex(GesBytecodeInstruction instruction)
        => instruction.BU;

    private static void AppendInstructionFlags(StringBuilder builder, GesBytecodeInstruction instruction)
    {
        if (instruction.OpCode is GesBytecodeOpCode.IteratorCreate or GesBytecodeOpCode.IteratorCreateOrJump)
        {
            var mode = instruction.Modifiers >> 5;
            if (mode != 0) builder.Append(" mode=").Append(mode switch { 1 => "Union", 2 => "Intersect", 3 => "Difference", 4 => "Lockstep", 5 => "Cartesian", 6 => "Entries", _ => "Invalid" });
            return;
        }
        if (instruction.OpCode == GesBytecodeOpCode.IteratorNext)
        {
            if (instruction.Modifiers != 0) builder.Append(" output=Components");
            return;
        }
        if (instruction.OpCode is GesBytecodeOpCode.Move
            or GesBytecodeOpCode.Add
            or GesBytecodeOpCode.Subtract
            or GesBytecodeOpCode.Multiply
            or GesBytecodeOpCode.Divide
            or GesBytecodeOpCode.Power
            or GesBytecodeOpCode.IntegerDivide
            or GesBytecodeOpCode.Modulo
            or GesBytecodeOpCode.Remainder
            or GesBytecodeOpCode.Min
            or GesBytecodeOpCode.Max
            or GesBytecodeOpCode.Negate
            or GesBytecodeOpCode.Abs
            or GesBytecodeOpCode.Clamp)
        {
            if ((instruction.Modifiers & 0x40) != 0) builder.Append(" mode=Numeric");
            return;
        }
        if (instruction.OpCode == GesBytecodeOpCode.Cast)
        {
            if ((instruction.Modifiers & 0x20) != 0) builder.Append(" flags=KeepFailure");
            return;
        }
        if (instruction.OpCode == GesBytecodeOpCode.ParseLiteral)
        {
            if ((instruction.Modifiers & 0x40) != 0) builder.Append(" mode=Strict");
            return;
        }
        if (GesOpcodePrinter.IsResultSend(instruction.OpCode))
        {
            var sendFlags = instruction.Modifiers & 0xE0;
            if (sendFlags == 0) return;
            var separator = " flags=";
            if ((sendFlags & 0x20) != 0) { builder.Append(separator).Append("Repeat"); separator = ", "; }
            if ((sendFlags & 0x40) != 0) { builder.Append(separator).Append("WithTags"); separator = ", "; }
            if ((sendFlags & 0x80) != 0) builder.Append(separator).Append("Indirect");
            return;
        }
        if (instruction.OpCode is >= GesBytecodeOpCode.TransactionBegin and <= GesBytecodeOpCode.TransactionDefaults or GesBytecodeOpCode.TransactionPath)
        {
            var transactionFlags = instruction.Modifiers & 0xE0;
            if (transactionFlags == 0) return;
            var separator = " flags=";
            if ((transactionFlags & 0x20) != 0)
            {
                builder.Append(separator).Append(instruction.OpCode switch
                {
                    GesBytecodeOpCode.TransactionBegin => "Overwrite",
                    GesBytecodeOpCode.TransactionCommit => "WithHandle",
                    _ => "Element",
                });
                separator = ", ";
            }

            if ((transactionFlags & 0x40) != 0) builder.Append(separator).Append(instruction.OpCode == GesBytecodeOpCode.TransactionBegin ? "Keyed" : "CheckedCast");
            return;
        }

        if (GesOpcodePrinter.IsLazyStoreRead(instruction))
        {
            builder.Append(" flags=Iterate");
            return;
        }

        var flags = (GesInstructionFlag)(instruction.Modifiers & 0xE0);
        if (flags != GesInstructionFlag.None)
        {
            builder.Append(" flags=").Append(flags == GesInstructionFlag.NormalizeResultAsPredicate ? "NormalizeResultAsPredicate" : flags.ToString());
        }
    }

    private static void AppendInstructionComment(StringBuilder builder, DisassemblyContext context, GesBytecodeInstruction instruction, ReadOnlySpan<GesOpcodePrinter.OperandPart> operands)
    {
        var comments = new List<string>();
        foreach (var operand in operands)
        {
            switch (operand)
            {
                case GesOpcodePrinter.OperandPart.String:
                case Text:
                case Tag:
                case MemberName:
                case TypeName:
                case StoreName:
                    AddTextComment(comments, context, instruction.StringIndex);
                    break;
                case CustomTypeName:
                    AddTextComment(comments, context, instruction.SecondaryStringIndex);
                    break;
                case ChangePath:
                    AddTextComment(comments, context, instruction.CU);
                    break;
                case MessageShapeList:
                    AddListTextComment(comments, context, instruction.OpCode == GesBytecodeOpCode.LoadMessage ? instruction.SecondaryListIndex : instruction.ListIndex);
                    break;
                case ArgumentNameList:
                    AddListTextComment(comments, context, instruction.OpCode == GesBytecodeOpCode.ConstructData ? instruction.AU : instruction.ListIndex);
                    break;
                case KeyNameList:
                    AddListTextComment(comments, context, instruction.SecondaryListIndex);
                    break;
                case OutboundMessage:
                    AddOutboundMessageComment(comments, context, GesOpcodePrinter.IsResultSend(instruction.OpCode) ? instruction.BindId : instruction.MessageDestination);
                    break;
                case RecordReference:
                    AddRecordComment(comments, context, instruction.BindId);
                    break;
                case ExternalReference:
                    AddExternalReferenceComment(comments, context, instruction.OpCode, instruction.BindId);
                    break;
                case CallableEntry:
                    AddCodeEntryComment(comments, context, instruction.EntryAddress);
                    break;
                case PredicateEntry:
                case NextEntry:
                    AddCodeEntryComment(comments, context, instruction.EntryAddress);
                    break;
                case ProjectionEntry:
                    AddCodeEntryComment(comments, context, instruction.AU);
                    break;
                case KeyEntry:
                    AddCodeEntryComment(comments, context, instruction.BU);
                    break;
                case ValueEntry:
                    AddCodeEntryComment(comments, context, instruction.BU);
                    break;
            }
        }

        if (comments.Count > 0)
        {
            builder.Append(" // ");
            AppendComments(builder, comments);
        }
    }

    private static void AppendRegisters(StringBuilder builder, GesUInt16IndexList values)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append(Register(values[index]));
        }
    }

    private static void AppendTextLabels(StringBuilder builder, DisassemblyContext context, GesUInt16IndexList values)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append(context.TextLabel(values[index]));
        }
    }

    private static void AppendTextLabels(StringBuilder builder, DisassemblyContext context, IReadOnlyList<ushort> values)
    {
        for (var index = 0; index < values.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append(context.TextLabel(values[index]));
        }
    }

    private static void AppendU16Values(StringBuilder builder, GesUInt16IndexList values)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append(values[index].ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void AppendComments(StringBuilder builder, IReadOnlyList<string> comments)
    {
        for (var index = 0; index < comments.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append(comments[index]);
        }
    }

    private static void AppendEscapedResolvedTexts(StringBuilder builder, DisassemblyContext context, IReadOnlyList<ushort> values)
    {
        for (var index = 0; index < values.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append(Escape(context.ResolveText(values[index])));
        }
    }

    private static void AppendEscapedTags(StringBuilder builder, DisassemblyContext context, IReadOnlyList<ushort> values)
    {
        for (var index = 0; index < values.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append('#').Append(Escape(context.ResolveText(values[index])));
        }
    }

    private static void AddTextComment(List<string> comments, DisassemblyContext context, ushort textIndex)
    {
        if (textIndex < context.Program.StringConstants.Slices.Length)
        {
            comments.Add("\"" + Escape(context.ResolveText(textIndex)) + "\"");
        }
    }

    private static void AddListTextComment(List<string> comments, DisassemblyContext context, ushort listIndex)
    {
        if (listIndex >= context.Program.UInt16IndexLists.Slices.Length)
        {
            return;
        }

        var values = context.Program.UInt16IndexLists.Resolve(listIndex);
        if (values.Length == 0)
        {
            return;
        }

        var text = new List<string>();
        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];
            if (value < context.Program.StringConstants.Slices.Length)
            {
                text.Add("\"" + Escape(context.ResolveText(value)) + "\"");
            }
        }

        if (text.Count > 0)
        {
            var builder = new StringBuilder();
            AppendComments(builder, text);
            comments.Add(builder.ToString());
        }
    }

    private static void AddOutboundMessageComment(List<string> comments, DisassemblyContext context, ushort id)
    {
        if (context.GetBindEntry(GesBinaryBindKind.OutboundMessage, id) is { } entry)
        {
            AddBindSignatureComment(comments, context, entry);
        }
    }

    private static void AddRecordComment(List<string> comments, DisassemblyContext context, ushort id)
    {
        if (context.GetBindEntry(GesBinaryBindKind.Record, id) is { } entry)
        {
            AddBindSignatureComment(comments, context, entry);
        }
    }

    private static void AddExternalReferenceComment(List<string> comments, DisassemblyContext context, GesBytecodeOpCode opCode, ushort id)
    {
        var kind = opCode == GesBytecodeOpCode.CreateExternalType
            ? GesBinaryBindKind.ExternalType
            : GesBinaryBindKind.ExtensionCall;
        if (context.GetBindEntry(kind, id) is { } entry)
        {
            AddBindSignatureComment(comments, context, entry);
        }
    }

    // An internal store type: its hash, state record, root, the forms of its id and part and the bytes of one full entry.
    private static void AppendStoreType(StringBuilder builder, DisassemblyContext context, GesStoreTypeLayout layout)
    {
        builder.Append(" hash=0x").Append(layout.Hash.ToString("x16", CultureInfo.InvariantCulture))
            .Append(" state=").Append(context.TextLabel(layout.StateName));
        if (layout.Rooted) builder.Append(" root=").Append(context.TextLabel(layout.RootName));
        if (!layout.Rooted)
            AppendStoreKey(builder.Append(" id="), (layout.Flags & GesStoreTypeLayout.IdText) != 0, layout.IdMinimum, layout.IdMaximum, layout.IdMaxLength);
        if (layout.Parted)
            AppendStoreKey(builder.Append(" part="), (layout.Flags & GesStoreTypeLayout.PartText) != 0, layout.PartMinimum, layout.PartMaximum, layout.PartMaxLength);
        builder.Append(" entryBytes=").Append(layout.EntryBytes.ToString(CultureInfo.InvariantCulture));
    }

    private static void AppendStoreKey(StringBuilder builder, bool text, long minimum, long maximum, uint maxLength)
    {
        if (text) builder.Append("text(").Append(maxLength.ToString(CultureInfo.InvariantCulture)).Append(')');
        else builder.Append("integer(").Append(minimum.ToString(CultureInfo.InvariantCulture)).Append("..").Append(maximum.ToString(CultureInfo.InvariantCulture)).Append(')');
    }

    // The 64-bit schema hash of a handle type import, stored as four 16-bit words with the least significant first.
    internal static ulong HandleTypeHash(GesBindingSegment.Entry entry)
    {
        ulong hash = 0;
        for (var index = 0; index < entry.ArgumentNames.Count && index < 4; index++) hash |= (ulong)entry.ArgumentNames[index] << (16 * index);
        return hash;
    }

    private static void AddBindSignatureComment(List<string> comments, DisassemblyContext context, GesBindingSegment.Entry entry)
    {
        comments.Add(FormatBindSignatureComment(context, entry));
    }

    private static string FormatBindSignatureComment(DisassemblyContext context, GesBindingSegment.Entry entry)
    {
        var name = Escape(context.ResolveText(entry.Name));
        string signature;
        if (entry.Kind is GesBinaryBindKind.HandleType or GesBinaryBindKind.StoreType)
        {
            return "\"@" + name + "\"";
        }

        if (entry.Kind == GesBinaryBindKind.MessageNameHandler)
        {
            signature = "\"" + name + " as message\"";
        }
        else
        {
            var signatureBuilder = new StringBuilder();
            signatureBuilder.Append('"').Append(entry.Kind == GesBinaryBindKind.ChangeRequestHandler ? "@" : string.Empty).Append(name).Append('(');
            AppendEscapedResolvedTexts(signatureBuilder, context, entry.ArgumentNames);
            signature = signatureBuilder.Append(")\"").ToString();
        }

        if (entry.RequiredTags.Count == 0 && entry.RequiredTagAlternatives.Count == 0 && entry.ExcludedTags.Count == 0)
        {
            return signature;
        }

        var builder = new StringBuilder(signature[..^1]);
        if (entry.RequiredTags.Count > 0 || entry.RequiredTagAlternatives.Count > 0)
        {
            builder.Append(" matching ");
            AppendEscapedTags(builder, context, entry.RequiredTags);
            for (var group = 0; group < entry.RequiredTagAlternatives.Count; group++)
            {
                if (group > 0 || entry.RequiredTags.Count > 0) builder.Append(", ");
                var tags = entry.RequiredTagAlternatives[group];
                for (var tag = 0; tag < tags.Count; tag++)
                {
                    if (tag > 0) builder.Append(" | ");
                    builder.Append('#').Append(Escape(context.ResolveText(tags[tag])));
                }
            }
        }

        if (entry.ExcludedTags.Count > 0)
        {
            builder.Append(" without ");
            AppendEscapedTags(builder, context, entry.ExcludedTags);
        }

        return builder.Append('"').ToString();
    }

    private static void AddCodeEntryComment(List<string> comments, DisassemblyContext context, ushort address)
    {
        if (context.GetCodeLabelComment(address) is { } comment)
        {
            comments.Add(comment);
        }
    }

    private static void AppendListComment(StringBuilder builder, DisassemblyContext context, GesUInt16IndexList values, ListRole role)
    {
        if (values.Length == 0 || role != ListRole.Texts)
        {
            return;
        }

        var anyText = false;
        var comment = new StringBuilder();
        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];
            if (value >= context.Program.StringConstants.Slices.Length)
            {
                continue;
            }

            if (comment.Length > 0)
            {
                comment.Append(", ");
            }

            comment.Append('"').Append(Escape(context.ResolveText(value))).Append('"');
            anyText = true;
        }

        if (anyText)
        {
            builder.Append(" // ").Append(comment);
        }
    }

    private static string FormatTextReference(DisassemblyContext context, ushort index)
        => context.TextLabel(index);

    // The condition of a watching send, with `+Store` for a whole store, `+Named` for a named watcher and `+BoundN` for the
    // argument the firing entry fills.
    private static string FormatWatchCondition(ushort word)
    {
        var text = ((GesWatchCondition)(word & GesWatchWord.ConditionMask)).ToString();
        if ((word & GesWatchWord.Store) != 0) text += "+Store";
        if ((word & GesWatchWord.Named) != 0) text += "+Named";
        if (word >> GesWatchWord.BoundShift is var bound and > 0) text += "+Bound" + (bound - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return text;
    }

    private static string FormatUnit(byte modifiers)
    {
        var unit = GesBytecodeInstruction.DecodeUnit(modifiers);
        return unit == GesQuantityUnit.UnitNone ? string.Empty : "unit:" + unit.ToTypeName();
    }

    private static string Immediate(long value)
        => "#" + value.ToString(CultureInfo.InvariantCulture);

    private static string Immediate(double value)
    {
        var text = GesNumber.FormatCanonicalFloat(value);
        if (value == 0 || double.IsNaN(value) || double.IsInfinity(value)) return "#" + text;

        // Runtime formatters choose different decimal/exponential thresholds. Retain
        // their shortest round-trip digits, but apply the GESA spelling independently.
        var negative = text[0] == '-';
        var start = negative ? 1 : 0;
        var exponentIndex = text.IndexOf('e');
        var end = exponentIndex < 0 ? text.Length : exponentIndex;
        var exponent = exponentIndex < 0 ? 0 : int.Parse(text.Substring(exponentIndex + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var point = text.IndexOf('.');
        var digits = text.Substring(start, end - start).Replace(".", string.Empty);
        var first = 0;
        var last = digits.Length - 1;
        while (digits[first] == '0') first++;
        while (digits[last] == '0') last--;
        exponent += (point < 0 ? end : point) - start - first - 1;
        digits = digits.Substring(first, last - first + 1);

        string magnitude;
        if (exponent is >= -4 and < 16)
        {
            point = exponent + 1;
            magnitude = point <= 0 ? "0." + new string('0', -point) + digits
                : point >= digits.Length ? digits + new string('0', point - digits.Length)
                : digits.Insert(point, ".");
        }
        else
        {
            magnitude = (digits.Length == 1 ? digits : digits.Insert(1, ".")) + "e" + exponent.ToString(CultureInfo.InvariantCulture);
        }
        return (negative ? "#-" : "#") + magnitude;
    }

    private static string Register(ushort value)
        => "r" + value.ToString(CultureInfo.InvariantCulture);

    private static StringBuilder AppendAlignedLabel(StringBuilder builder, string label)
    {
        builder.Append(label).Append(':');
        AppendTabsToColumn(builder, label.Length + 1, 20);
        return builder;
    }

    private static void AppendTabsToColumn(StringBuilder builder, int currentColumn, int targetColumn)
    {
        var tabCount = currentColumn >= targetColumn
            ? 1
            : ((targetColumn - currentColumn + 3) / 4);
        for (var i = 0; i < tabCount; i++)
        {
            builder.Append('\t');
        }
    }

    private static string Escape(string value)
        => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private enum ListRole
    {
        Raw,
        Registers,
        Texts
    }

    // The names of registers by address, for lookups at addresses that never decrease: each debug symbol is taken up and
    // dropped once, so a dump costs its symbols and operands instead of their product.
    private sealed class RegisterNames
    {
        private sealed class Track
        {
            internal readonly List<int> Symbols = []; // By start address, then symbol order.
            internal readonly List<int> Active = [];
            internal int Next;
        }

        private readonly IReadOnlyList<GesDebugSymbol> _symbols;
        private readonly Dictionary<ushort, Track> _tracks = [];

        internal RegisterNames(IReadOnlyList<GesDebugSymbol> symbols)
        {
            _symbols = symbols;
            var order = new int[symbols.Count];
            for (var index = 0; index < order.Length; index++) order[index] = index;
            Array.Sort(order, (left, right) => symbols[left].CodeStart != symbols[right].CodeStart ? symbols[left].CodeStart.CompareTo(symbols[right].CodeStart) : left.CompareTo(right));
            foreach (var index in order)
            {
                if (!_tracks.TryGetValue(symbols[index].RegisterId, out var track)) _tracks[symbols[index].RegisterId] = track = new Track();
                track.Symbols.Add(index);
            }
        }

        // The name of the shortest symbol of the register that covers the address, the first of equally long ones.
        internal string? Find(ushort register, uint address)
        {
            if (!_tracks.TryGetValue(register, out var track)) return null;
            while (track.Next < track.Symbols.Count && _symbols[track.Symbols[track.Next]].CodeStart <= address) track.Active.Add(track.Symbols[track.Next++]);
            var best = -1;
            for (var position = track.Active.Count - 1; position >= 0; position--)
            {
                var index = track.Active[position];
                var symbol = _symbols[index];
                if ((ulong)symbol.CodeStart + symbol.CodeLength <= address)
                {
                    track.Active.RemoveAt(position);
                    continue;
                }
                if (best < 0 || symbol.CodeLength < _symbols[best].CodeLength || symbol.CodeLength == _symbols[best].CodeLength && index < best) best = index;
            }
            return best < 0 ? null : _symbols[best].Name;
        }
    }

    // The labels given so far. The next number of a repeated name is remembered, so that many handlers of one name cost no
    // search from the first number each.
    private sealed class UniqueLabels
    {
        private readonly HashSet<string> _used = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _next = new(StringComparer.Ordinal);

        // The name when it is free, otherwise the base with the first free number from `first` on.
        internal string Add(string name, string baseName, int first)
        {
            if (_used.Add(name)) return name;
            if (!_next.TryGetValue(baseName, out var suffix)) suffix = first;
            string unique;
            while (!_used.Add(unique = baseName + "_" + suffix.ToString(CultureInfo.InvariantCulture))) suffix++;
            _next[baseName] = suffix + 1;
            return unique;
        }

        internal void Remove(string name)
        {
            _used.Remove(name);
            _next.Clear();
        }
    }

    private sealed class DisassemblyContext
    {
        private readonly string[] _bindLabels;
        private readonly SortedSet<int> _codeLabels = [];
        private readonly Dictionary<int, string> _codeLabelNames = [];
        private readonly Dictionary<int, string> _codeLabelComments = [];
        private readonly string[] _textLabels;
        private readonly string[] _listLabels;
        private readonly ListRole[] _listRoles;
        private readonly Dictionary<(GesBinaryBindKind Kind, ushort Id), int> _bindsByKindAndId = [];
        private readonly RegisterNames? _registerNames;
        private readonly Dictionary<uint, string[]> _sourceLines = [];
        private int _nextMapping;

        internal DisassemblyContext(GameEventScriptProgram program)
        {
            Program = program;
            _bindLabels = BuildBindLabels(program, _bindsByKindAndId);
            _textLabels = BuildTextLabels(program);
            _listLabels = new string[program.UInt16IndexLists.Slices.Length];
            _listRoles = new ListRole[program.UInt16IndexLists.Slices.Length];
            BuildListLabels(program, _listLabels, _listRoles);
            BuildCodeLabels(program, _codeLabels, _codeLabelNames, _codeLabelComments);
            if (program.DebugSymbols is not null) _registerNames = new RegisterNames(program.DebugSymbols.Symbols);
        }

        // The mapping of an address no smaller than the last one asked for; those of a validated Program are ordered and disjoint.
        internal GesSourceMapEntry? FindSourceMapping(uint codeAddress)
        {
            if (Program.SourceMap is not { } sourceMap) return null;
            while (_nextMapping < sourceMap.Entries.Count && (ulong)sourceMap.Entries[_nextMapping].CodeStart + sourceMap.Entries[_nextMapping].CodeLength <= codeAddress) _nextMapping++;
            return _nextMapping < sourceMap.Entries.Count && sourceMap.Entries[_nextMapping].CodeStart <= codeAddress ? sourceMap.Entries[_nextMapping] : null;
        }

        // A line of an archived source, which is split once; empty without the archive.
        internal string SourceLine(uint sourceId, int line)
        {
            if (!_sourceLines.TryGetValue(sourceId, out var lines))
            {
                lines = [];
                for (var index = 0; index < (Program.SourceArchive?.Sources.Count ?? 0); index++)
                {
                    var source = Program.SourceArchive!.Sources[index];
                    if (source.SourceId != sourceId) continue;
                    lines = source.ResolveText().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
                    break;
                }
                _sourceLines[sourceId] = lines;
            }
            return line < lines.Length ? lines[line] : string.Empty;
        }

        internal GameEventScriptProgram Program { get; }

        internal bool HasCodeLabel(int address)
            => _codeLabels.Contains(address);

        internal bool IsNamedCodeEntry(int address)
            => _codeLabelComments.ContainsKey(address);

        internal string CodeLabel(ushort address)
            => address == NoAddress ? "L_none" : CodeLabel((int)address);

        internal string CodeLabel(int address)
            => _codeLabelNames.TryGetValue(address, out var label)
                ? label
                : "L_" + address.ToString(CultureInfo.InvariantCulture);

        internal string TextLabel(int index)
            => (uint)index < (uint)_textLabels.Length ? _textLabels[index] : "T_" + index.ToString(CultureInfo.InvariantCulture);

        internal string? GetCodeLabelComment(ushort address)
        {
            if (address == NoAddress)
            {
                return null;
            }

            return GetCodeLabelComment((int)address);
        }

        internal string? GetCodeLabelComment(int address)
            => _codeLabelComments.TryGetValue(address, out var comment) ? comment : null;

        internal string ListLabel(int index)
            => (uint)index < (uint)_listLabels.Length ? _listLabels[index] : "U16_" + index.ToString(CultureInfo.InvariantCulture);

        internal ListRole GetListRole(int index)
            => (uint)index < (uint)_listRoles.Length ? _listRoles[index] : GesProgramDumper.ListRole.Raw;

        internal string BindLabel(int index)
            => (uint)index < (uint)_bindLabels.Length ? _bindLabels[index] : "Bind_" + index.ToString(CultureInfo.InvariantCulture);

        internal string OutboundMessageLabel(ushort id)
            => BindLabel(GesBinaryBindKind.OutboundMessage, id, "Outbound_" + id.ToString(CultureInfo.InvariantCulture));

        internal string RecordLabel(ushort id)
            => BindLabel(GesBinaryBindKind.Record, id, "Record_" + id.ToString(CultureInfo.InvariantCulture));

        internal string ExternalReferenceLabel(GesBytecodeOpCode opCode, ushort id)
            => opCode == GesBytecodeOpCode.CreateExternalType
                ? BindLabel(GesBinaryBindKind.ExternalType, id, "ExternalType_" + id.ToString(CultureInfo.InvariantCulture))
                : BindLabel(GesBinaryBindKind.ExtensionCall, id, "External_" + id.ToString(CultureInfo.InvariantCulture));

        internal string ResolveText(ushort index)
            => index < Program.StringConstants.Slices.Length ? Program.StringConstants.Resolve(index) : "#" + index.ToString(CultureInfo.InvariantCulture);

        internal string Register(ushort registerId, int codeAddress)
        {
            var physicalName = GesProgramDumper.Register(registerId);
            return _registerNames?.Find(registerId, checked((uint)codeAddress)) is { } name ? physicalName + "(" + name + ")" : physicalName;
        }

        internal GesBindingSegment.Entry? GetBindEntry(GesBinaryBindKind kind, ushort id)
        {
            if (_bindsByKindAndId.TryGetValue((kind, id), out var index))
            {
                return Program.Bindings.Entries[index];
            }

            return null;
        }

        private string BindLabel(GesBinaryBindKind kind, ushort id, string fallback)
            => _bindsByKindAndId.TryGetValue((kind, id), out var index) ? BindLabel(index) : fallback;

        private static string[] BuildTextLabels(GameEventScriptProgram binary)
        {
            var labels = new string[binary.StringConstants.Slices.Length];
            var used = new UniqueLabels();
            for (var i = 0; i < labels.Length; i++)
            {
                var text = binary.StringConstants.Resolve(checked((ushort)i));
                var baseName = ToCodeLabelName(text);
                if (baseName.Length == 0 || baseName == "_")
                {
                    baseName = i.ToString(CultureInfo.InvariantCulture);
                }

                labels[i] = used.Add("T_" + baseName, "T_" + baseName, 2);
            }

            return labels;
        }

        private static string[] BuildBindLabels(GameEventScriptProgram binary, Dictionary<(GesBinaryBindKind Kind, ushort Id), int> bindsByKindAndId)
        {
            var entries = binary.Bindings.Entries;
            var labels = new string[entries.Count];
            var used = new UniqueLabels();
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                labels[i] = BuildBindLabel(binary, entry, i, used);
                if (entry.Id != NoAddress)
                {
                    bindsByKindAndId[(entry.Kind, entry.Id)] = i;
                }
            }

            return labels;
        }

        private static string BuildBindLabel(GameEventScriptProgram binary, GesBindingSegment.Entry entry, int index, UniqueLabels used)
        {
            var prefix = BindPrefix(entry.Kind);
            var name = entry.Name < binary.StringConstants.Slices.Length
                ? ToCodeLabelName(binary.StringConstants.Resolve(entry.Name))
                : string.Empty;
            var candidate = name.Length == 0 || name == "_"
                ? prefix + "_" + (entry.Id == NoAddress ? index : entry.Id).ToString(CultureInfo.InvariantCulture)
                : prefix + "_" + name;

            return used.Add(candidate, candidate, 2);
        }

        private static void BuildListLabels(GameEventScriptProgram binary, string[] labels, ListRole[] roles)
        {
            for (var i = 0; i < labels.Length; i++)
            {
                labels[i] = "U16_" + i.ToString(CultureInfo.InvariantCulture);
            }

            foreach (var instruction in binary.Code.Instructions)
            {
                var operands = GesOpcodePrinter.PrintInstruction(instruction);
                for (var operandIndex = 0; operandIndex < operands.Length; operandIndex++)
                {
                    if (GetListIndex(instruction, operands[operandIndex]) is not { } list)
                    {
                        continue;
                    }

                    if ((uint)list.Index >= (uint)labels.Length)
                    {
                        continue;
                    }

                    labels[list.Index] = list.Prefix + "_" + list.Index.ToString(CultureInfo.InvariantCulture);
                    roles[list.Index] = PreferListRole(roles[list.Index], list.Role);
                }
            }
        }

        private static void BuildCodeLabels(GameEventScriptProgram binary, SortedSet<int> codeLabels, Dictionary<int, string> codeLabelNames, Dictionary<int, string> codeLabelComments)
        {
            if (binary.Code.Instructions.Length > 0)
            {
                codeLabels.Add(0);
            }

            var usedNames = new UniqueLabels();
            foreach (var entry in binary.Bindings.Entries)
            {
                AddCodeLabel(codeLabels, binary, entry.EntryAddress);
                AddNamedCodeLabel(codeLabelNames, usedNames, codeLabelComments, binary, entry);
            }

            foreach (var instruction in binary.Code.Instructions)
            {
                foreach (var part in GesOpcodePrinter.PrintInstruction(instruction))
                {
                    AddCodeLabelsForOperand(codeLabels, binary, instruction, part);
                }
            }

            AddScopedCodeLabels(codeLabels, codeLabelNames, usedNames);
        }

        private static void AddCodeLabelsForOperand(SortedSet<int> labels, GameEventScriptProgram binary, GesBytecodeInstruction instruction, GesOpcodePrinter.OperandPart part)
        {
            switch (part)
            {
                case JumpTarget:
                    AddCodeLabel(labels, binary, instruction.TargetAddress);
                    break;
                case EntryTarget:
                case CallableEntry:
                case PredicateEntry:
                case NextEntry:
                    AddCodeLabel(labels, binary, instruction.EntryAddress);
                    break;
                case ProjectionEntry:
                    AddCodeLabel(labels, binary, instruction.AU);
                    break;
                case KeyEntry:
                    AddCodeLabel(labels, binary, instruction.BU);
                    break;
                case ValueEntry:
                    AddCodeLabel(labels, binary, instruction.BU);
                    break;
            }
        }

        private static void AddCodeLabel(SortedSet<int> labels, GameEventScriptProgram binary, ushort address)
        {
            if (address != NoAddress && address < binary.Code.Instructions.Length)
            {
                labels.Add(address);
            }
        }

        private static void AddNamedCodeLabel(Dictionary<int, string> labels, UniqueLabels usedNames, Dictionary<int, string> comments, GameEventScriptProgram binary, GesBindingSegment.Entry entry)
        {
            if (entry.EntryAddress == NoAddress || entry.EntryAddress >= binary.Code.Instructions.Length)
            {
                return;
            }

            if (entry.Kind is not (GesBinaryBindKind.MessageHandler or GesBinaryBindKind.MessageNameHandler or GesBinaryBindKind.Function or
                GesBinaryBindKind.Predicate or GesBinaryBindKind.Record or GesBinaryBindKind.ChangeRequestHandler or GesBinaryBindKind.ExportedFunction))
            {
                return;
            }

            var name = entry.Name < binary.StringConstants.Slices.Length
                ? binary.StringConstants.Resolve(entry.Name)
                : string.Empty;
            var label = ToCodeLabelName(name);
            if (label.Length == 0)
            {
                return;
            }

            var candidate = usedNames.Add(CodeLabelPrefix(entry.Kind) + label, label, 1);
            if (labels.TryGetValue(entry.EntryAddress, out var replaced)) usedNames.Remove(replaced);
            labels[entry.EntryAddress] = candidate;
            comments[entry.EntryAddress] = FormatCodeLabelComment(binary, entry);
        }

        private static void AddScopedCodeLabels(SortedSet<int> codeLabels, Dictionary<int, string> codeLabelNames, UniqueLabels usedNames)
        {
            if (codeLabelNames.Count == 0)
            {
                return;
            }

            var namedAddresses = new int[codeLabelNames.Count];
            var namedAddressIndex = 0;
            foreach (var address in codeLabelNames.Keys)
            {
                namedAddresses[namedAddressIndex++] = address;
            }

            Array.Sort(namedAddresses);

            var ownerIndex = -1;
            foreach (var address in codeLabels)
            {
                while (ownerIndex + 1 < namedAddresses.Length && namedAddresses[ownerIndex + 1] <= address)
                {
                    ownerIndex++;
                }

                if (ownerIndex < 0 || codeLabelNames.ContainsKey(address))
                {
                    continue;
                }

                var owner = codeLabelNames[namedAddresses[ownerIndex]];
                var candidate = owner + "_" + address.ToString(CultureInfo.InvariantCulture);
                codeLabelNames[address] = usedNames.Add(candidate, candidate, 1);
            }
        }

        private static string FormatCodeLabelComment(GameEventScriptProgram binary, GesBindingSegment.Entry entry)
        {
            var kind = entry.Kind switch
            {
                GesBinaryBindKind.MessageHandler => "handler",
                GesBinaryBindKind.MessageNameHandler => "handler",
                GesBinaryBindKind.Predicate => "predicate",
                GesBinaryBindKind.Record => "record",
                GesBinaryBindKind.ChangeRequestHandler => "changeRequest",
                GesBinaryBindKind.ExportedFunction => "export function",
                _ => "function"
            };
            var name = entry.Name < binary.StringConstants.Slices.Length
                ? binary.StringConstants.Resolve(entry.Name)
                : "#" + entry.Name.ToString(CultureInfo.InvariantCulture);
            if (entry.Kind == GesBinaryBindKind.MessageNameHandler)
            {
                return kind + " " + name + " as message";
            }

            var builder = new StringBuilder();
            builder.Append(kind).Append(' ').Append(entry.Kind == GesBinaryBindKind.ChangeRequestHandler ? "@" : string.Empty).Append(name).Append('(');
            for (var index = 0; index < entry.ArgumentNames.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append(", ");
                }

                var argumentName = entry.ArgumentNames[index];
                builder.Append(argumentName < binary.StringConstants.Slices.Length
                    ? binary.StringConstants.Resolve(argumentName)
                    : "#" + argumentName.ToString(CultureInfo.InvariantCulture));
            }

            builder.Append(')');
            if (entry.Kind == GesBinaryBindKind.ExportedFunction && binary.IsValidated) AppendNeeds(builder, binary, entry);
            return builder.ToString();
        }

        // What an exported function needs and why, and the extension functions it reaches.
        private static void AppendNeeds(StringBuilder builder, GameEventScriptProgram binary, GesBindingSegment.Entry entry)
        {
            foreach (var function in binary.ExportedFunctions)
            {
                if (function.Binding.EntryAddress != entry.EntryAddress || function.Binding.Name != entry.Name) continue;
                builder.Append(" needs ").Append(function.Needs switch
                {
                    GesFunctionNeeds.Nothing => "nothing",
                    GesFunctionNeeds.Context => "a context",
                    _ => "a host"
                });
                if (function.NeedsReason is { } reason) builder.Append(" for ").Append(reason);
                for (var index = 0; index < function.ExtensionCalls.Count; index++)
                    builder.Append(index == 0 ? " calls :" : ", :").Append(function.ExtensionCalls[index].SignatureId);
                return;
            }
        }

        private static string CodeLabelPrefix(GesBinaryBindKind kind)
            => kind switch
            {
                GesBinaryBindKind.Function => "function_",
                GesBinaryBindKind.Predicate => "predicate_",
                GesBinaryBindKind.Record => "record_",
                GesBinaryBindKind.ChangeRequestHandler => "changeRequest_",
                GesBinaryBindKind.ExportedFunction => "export_",
                _ => string.Empty
            };

        private static string ToCodeLabelName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(name.Length);
            for (var i = 0; i < name.Length; i++)
            {
                var ch = name[i];
                if (i == 0)
                {
                    if (GesText.IsAsciiLetter(ch) || ch == '_')
                    {
                        builder.Append(ch);
                    }
                    else
                    {
                        builder.Append('_');
                        if (GesText.IsAsciiDigit(ch))
                        {
                            builder.Append(ch);
                        }
                    }

                    continue;
                }

                builder.Append(GesText.IsAsciiLetter(ch) || GesText.IsAsciiDigit(ch) || ch == '_' ? ch : '_');
            }

            return builder.ToString();
        }

        private static string BindPrefix(GesBinaryBindKind kind)
            => kind switch
            {
                GesBinaryBindKind.MessageHandler => "Handler",
                GesBinaryBindKind.MessageNameHandler => "Handler",
                GesBinaryBindKind.Function => "Function",
                GesBinaryBindKind.Predicate => "Predicate",
                GesBinaryBindKind.ExtensionCall => "Extension",
                GesBinaryBindKind.OutboundMessage => "Outbound",
                GesBinaryBindKind.Record => "Record",
                GesBinaryBindKind.ExternalType => "ExternalType",
                GesBinaryBindKind.HandleType => "HandleType",
                GesBinaryBindKind.StoreType => "StoreType",
                GesBinaryBindKind.ChangeRequestHandler => "ChangeRequest",
                GesBinaryBindKind.ExportedFunction => "Export",
                _ => "Bind"
            };

        private static ListRole PreferListRole(ListRole current, ListRole candidate)
            => current == ListRole.Raw ? candidate : current;

        private static (ushort Index, string Prefix, ListRole Role)? GetListIndex(GesBytecodeInstruction instruction, GesOpcodePrinter.OperandPart part)
        {
            switch (part)
            {
                case MessageShapeList:
                    return (instruction.OpCode == GesBytecodeOpCode.LoadMessage ? instruction.SecondaryListIndex : instruction.ListIndex, "Shape", ListRole.Texts);
                case ArgumentNameList:
                    return (instruction.OpCode == GesBytecodeOpCode.ConstructData ? instruction.AU : instruction.ListIndex, "Names", ListRole.Texts);
                case KeyNameList:
                    return (instruction.SecondaryListIndex, "Keys", ListRole.Texts);
                case ArgumentRegisterList:
                    return (instruction.ListIndex, "Args", ListRole.Registers);
                case SourceRegisterList:
                    return (instruction.XRegister, "Sources", ListRole.Registers);
                case TargetRegisterList:
                    return (instruction.DestinationRegister, "Targets", ListRole.Registers);
                case ItemRegisterList:
                    return (instruction.ListIndex, "Items", ListRole.Registers);
                case ValueRegisterList:
                    return (instruction.ListIndex, "Values", ListRole.Registers);
                case CaptureRegisterList:
                    return (CaptureRegisterListIndex(instruction), "Captures", ListRole.Registers);
                case IndexRegisterList:
                    return (instruction.BU, "Indexes", ListRole.Registers);
                case RecordRegisterList:
                    return (instruction.BU, "Records", ListRole.Registers);
                case TagRegisterList:
                    var index = GesOpcodePrinter.IsResultSend(instruction.OpCode) ? instruction.AU
                : instruction.OpCode is GesBytecodeOpCode.EmitMessageWithTags or GesBytecodeOpCode.PublishMessageWithTags
                        ? instruction.SecondaryListIndex
                        : instruction.ListIndex;
                    return (index, "Tags", ListRole.Registers);
                default:
                    return null;
            }
        }
    }
}
