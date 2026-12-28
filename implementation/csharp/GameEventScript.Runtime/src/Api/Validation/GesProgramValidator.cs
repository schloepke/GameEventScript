// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBinaryBindKind;

namespace GameEventScript.Api;

/// <summary>
/// Enforces the shared structural and semantic invariants required by the reader, writer, and host linker.
/// </summary>
internal static class GesProgramValidator
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>
    /// Validates the complete portable program object graph without linking host-specific runtime objects.
    /// </summary>
    /// <param name="program">The immutable program to validate.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="program"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesProgramFormatException">Thrown with a stable error code when an invariant is violated.</exception>
    public static void Validate(GameEventScriptProgram program)
    {
        _ = program ?? throw new ArgumentNullException(nameof(program));
        if (program.FormatVersion != GesBinaryFormat.Version)
            Throw(GesProgramFormatErrorCode.UnsupportedFormatVersion, $"Unsupported program format version '{program.FormatVersion}'.");
        if (!GesText.IsModuleName(program.ModuleName))
            Throw(GesProgramFormatErrorCode.InvalidProgram, $"Module name '{program.ModuleName}' does not use the portable module-name grammar.", (ushort)GesSectionType.ProgramMetadata);

        ValidateStrings(program.StringConstants);
        ValidateLists(program.UInt16IndexLists);
        var indexedBindingIds = ValidateBindings(program, out var handleTypeNames, out var storeTypeNames);
        ValidateCode(program, indexedBindingIds, handleTypeNames, storeTypeNames);
        GesProgramDebugValidator.Validate(program);
        GesProgramDebugValidator.ValidateOpaque(program);

        try
        {
            GesProgramCallGraphValidator.Validate(program);
        }
        catch (GesDynamicLinkException exception)
        {
            var code = exception.Diagnostic.Code == GesDiagnosticCodes.LinkCyclicCallGraph
                ? GesProgramFormatErrorCode.CyclicCallGraph
                : GesProgramFormatErrorCode.InvalidCallAddress;
            throw new GesProgramFormatException(code, exception.Message, innerException: exception);
        }
    }

    private static void ValidateStrings(GesStringConstantSegment segment)
    {
        if (segment.Slices.Count > ushort.MaxValue) Throw(GesProgramFormatErrorCode.TooManyEntries, "StringConstantSegment exceeds 65535 entries.");
        var data = segment.Data.AsSpan();
        for (var index = 0; index < segment.Slices.Count; index++)
        {
            var slice = segment.Slices[index];
            if ((long)slice.Start + slice.Length > data.Length)
                Throw(GesProgramFormatErrorCode.InvalidPayloadLength, "String slice is outside the segment payload.", (ushort)GesSectionType.StringConstants, index);
            try { _ = segment.Data.DecodeUtf8(StrictUtf8, slice.Start, slice.Length); }
            catch (DecoderFallbackException exception)
            {
                throw new GesProgramFormatException(
                    GesProgramFormatErrorCode.InvalidUtf8, "StringConstantSegment contains invalid UTF-8.", sectionType: (ushort)GesSectionType.StringConstants, entryIndex: index, innerException: exception);
            }
        }
    }

    private static void ValidateLists(GesUInt16IndexListSegment segment)
    {
        if (segment.Slices.Count > ushort.MaxValue) Throw(GesProgramFormatErrorCode.TooManyEntries, "UInt16IndexListSegment exceeds 65535 lists.");
        for (var index = 0; index < segment.Slices.Count; index++)
        {
            var slice = segment.Slices[index];
            if ((long)slice.Start + slice.Length > segment.Data.Count)
                Throw(GesProgramFormatErrorCode.InvalidPayloadLength, "Index list is outside the segment payload.", (ushort)GesSectionType.UInt16IndexLists, index);
        }
    }

    private static HashSet<ulong> ValidateBindings(GameEventScriptProgram program, out HashSet<string>? handleTypeNames, out HashSet<string>? storeTypeNames)
    {
        handleTypeNames = null;
        storeTypeNames = null;
        List<(int Index, GesStoreTypeLayout Layout)>? storeTypes = null;
        if (program.Bindings.Entries.Count > ushort.MaxValue) Throw(GesProgramFormatErrorCode.TooManyEntries, "BindingSegment exceeds 65535 entries.");
        var maxRegisters = 0;
        var maxDepth = 0;
        var bindingIds = new HashSet<ulong>();
        var functionSignatures = new HashSet<string>(StringComparer.Ordinal);
        var predicateSignatures = new HashSet<string>(StringComparer.Ordinal);
        var functionNames = new HashSet<string>(StringComparer.Ordinal);
        var predicateNames = new HashSet<string>(StringComparer.Ordinal);
        var recordNames = new HashSet<string>(StringComparer.Ordinal);
        HashSet<object>? validatedAlternatives = null;
        HashSet<string>? changeRequestTypes = null;
        for (var index = 0; index < program.Bindings.Entries.Count; index++)
        {
            var bind = program.Bindings.Entries[index];
            if (!GesProgramEnumValidation.IsDefined(bind.Kind))
                Throw(GesProgramFormatErrorCode.InvalidBindingKind, $"Unknown binding kind 0x{(byte)bind.Kind:X2}.", (ushort)GesSectionType.Bindings, index);
            if (bind.Name >= program.StringConstants.Slices.Count)
                Throw(GesProgramFormatErrorCode.InvalidStringIndex, "Binding name references a missing string.", (ushort)GesSectionType.Bindings, index);
            if (bind.Kind == HandleType)
            {
                ValidateHandleTypeBinding(program, bind, index, ref handleTypeNames);
                continue;
            }

            if (bind.Kind == StoreType)
            {
                var layout = ValidateStoreTypeBinding(program, bind, index, ref handleTypeNames);
                (storeTypeNames ??= new HashSet<string>(StringComparer.Ordinal)).Add(program.StringConstants.Resolve(bind.Name));
                (storeTypes ??= []).Add((index, layout));
                continue;
            }

            ValidateTextIndexes(bind.ArgumentNames, program.StringConstants.Slices.Count, index);
            ValidateTextIndexes(bind.RequiredTags, program.StringConstants.Slices.Count, index);
            ValidateTextIndexes(bind.ExcludedTags, program.StringConstants.Slices.Count, index);
            // A group set shared with an earlier handler already passed these checks.
            if (bind.RequiredTagAlternatives.Count > 0 && validatedAlternatives?.Contains(bind.RequiredTagAlternatives.Storage!) != true)
            {
                for (var group = 0; group < bind.RequiredTagAlternatives.Count; group++)
                    ValidateTextIndexes(bind.RequiredTagAlternatives[group], program.StringConstants.Slices.Count, index);
            }
            ValidateBindingText(program, bind, index);
            ValidateTagAlternatives(program, bind, index, ref validatedAlternatives);
            ValidateResolvedArguments(bind, index);
            // A message-name handler receives exactly one direct `:Message` argument under the fixed synthetic label.
            if (bind.Kind == MessageNameHandler && (bind.ArgumentNames.Count != 1 || !MatchesAscii(program.StringConstants, bind.ArgumentNames[0], "message")))
                Throw(GesProgramFormatErrorCode.InvalidProgram, "A message-name handler binding must record exactly the argument name 'message'.", (ushort)GesSectionType.Bindings, index);
            // A change request handler receives the fixed `request` argument, has no ID or tags, and is unique per type.
            if (bind.Kind == ChangeRequestHandler
                && (bind.ArgumentNames.Count != 1 || !MatchesAscii(program.StringConstants, bind.ArgumentNames[0], "request") || bind.Id != ushort.MaxValue
                    || bind.RequiredTags.Count != 0 || bind.ExcludedTags.Count != 0 || bind.RequiredTagAlternatives.Count != 0 || !(changeRequestTypes ??= new HashSet<string>(StringComparer.Ordinal)).Add(program.StringConstants.Resolve(bind.Name))))
                Throw(GesProgramFormatErrorCode.InvalidProgram, "A change request handler binding records exactly the argument name 'request', no ID or tags, and one per type.", (ushort)GesSectionType.Bindings, index);
            if (bind.Kind is Function or Predicate or ExportedFunction)
            {
                var name = program.StringConstants.Resolve(bind.Name);
                var signature = BuildCallableSignature(program, bind, name);
                // An exported function shares the names and signatures of the functions.
                var signatures = bind.Kind != Predicate ? functionSignatures : predicateSignatures;
                var names = bind.Kind != Predicate ? functionNames : predicateNames;
                if (!signatures.Add(signature))
                    Throw(GesProgramFormatErrorCode.InvalidProgram, $"Callable signature '{signature}' is duplicated.", (ushort)GesSectionType.Bindings, index);
                names.Add(name);
            }
            // Casts and `parse` find a Record constructor by its name, so each name has exactly one indexed binding.
            if (bind.Kind == Record && (bind.Id == ushort.MaxValue || !recordNames.Add(program.StringConstants.Resolve(bind.Name))))
                Throw(GesProgramFormatErrorCode.InvalidProgram, "Record binding names must be unique and carry an ID.", (ushort)GesSectionType.Bindings, index);
            var bindingId = bind.Kind is MessageHandler or MessageNameHandler
                ? (1UL << 63) | ((ulong)(byte)bind.Kind << 32) | ((ulong)bind.Name << 16) | bind.Id
                : ((ulong)(byte)bind.Kind << 16) | bind.Id;
            if (bind.Id != ushort.MaxValue && !bindingIds.Add(bindingId))
                Throw(GesProgramFormatErrorCode.DuplicateBindingId, "Binding ID is duplicated in its binding scope.", (ushort)GesSectionType.Bindings, index);

            if (IsExecutable(bind.Kind))
            {
                if (bind.EntryAddress == ushort.MaxValue || bind.EntryAddress >= program.Code.Count)
                    Throw(GesProgramFormatErrorCode.InvalidEntryAddress, "Executable binding has an invalid entry address.", (ushort)GesSectionType.Bindings, index);
            }
            else if (bind.EntryAddress != ushort.MaxValue)
            {
                Throw(GesProgramFormatErrorCode.InvalidEntryAddress, "Non-executable binding must use the no-entry sentinel.", (ushort)GesSectionType.Bindings, index);
            }
            if (bind.Kind is MessageHandler or MessageNameHandler or ChangeRequestHandler or ExportedFunction)
            {
                maxRegisters = Math.Max(maxRegisters, bind.RequiredRegisterCount);
                maxDepth = Math.Max(maxDepth, bind.RequiredCallStackDepth);
            }
        }
        // A store's state is a record of the Program and its root another handle type of it.
        if (storeTypes is not null)
        {
            foreach (var (index, layout) in storeTypes)
            {
                if (!recordNames.Contains(program.StringConstants.Resolve(layout.StateName)))
                    Throw(GesProgramFormatErrorCode.InvalidProgram, "A store type binding names a state without a record binding.", (ushort)GesSectionType.Bindings, index);
                if (layout.Rooted && !handleTypeNames!.Contains(program.StringConstants.Resolve(layout.RootName)))
                    Throw(GesProgramFormatErrorCode.InvalidProgram, "A store type binding names a root without a handle type binding.", (ushort)GesSectionType.Bindings, index);
            }
        }

        foreach (var name in functionNames)
            if (predicateNames.Contains(name))
                Throw(GesProgramFormatErrorCode.InvalidProgram, $"Name '{name}' is declared as both a predicate and a function.", (ushort)GesSectionType.Bindings);
        if (program.RequiredRegisterCount != maxRegisters || program.RequiredCallStackDepth != maxDepth)
            Throw(GesProgramFormatErrorCode.InvalidResourceMetadata, "Program resource requirements must equal the maxima declared by executable bindings.", (ushort)GesSectionType.ProgramMetadata);

        var moduleFound = false;
        for (var index = 0; index < program.StringConstants.Slices.Count; index++)
            if (string.Equals(program.StringConstants.Resolve(checked((ushort)index)), program.ModuleName, StringComparison.Ordinal)) { moduleFound = true; break; }
        if (!moduleFound) Throw(GesProgramFormatErrorCode.InvalidStringIndex, "ModuleName is not present in StringConstantSegment.", (ushort)GesSectionType.ProgramMetadata);
        return bindingIds;
    }

    // A handle type import: a unique type name, its four-word schema hash, the first state read or the sentinel, and no
    // ID, tags or resources (specs/BinaryFormat.md#required-payloads).
    private static void ValidateHandleTypeBinding(GameEventScriptProgram program, GesBindingSegment.Entry bind, int index, ref HashSet<string>? names)
    {
        if (!IsPortableTypeName(program.StringConstants, bind.Name) || bind.ArgumentNames.Count != 4 || bind.Id != ushort.MaxValue
            || bind.RequiredTags.Count != 0 || bind.ExcludedTags.Count != 0 || bind.RequiredTagAlternatives.Count != 0 || bind.ResolvedArguments.Count != 0
            || bind.RequiredRegisterCount != 0 || bind.RequiredCallStackDepth != 0)
            Throw(GesProgramFormatErrorCode.InvalidProgram, "A handle type binding needs a type name, a four-word hash, no ID, no tags and no resources.", (ushort)GesSectionType.Bindings, index);
        if (bind.EntryAddress != ushort.MaxValue && bind.EntryAddress >= program.Code.Count)
            Throw(GesProgramFormatErrorCode.InvalidEntryAddress, "A handle type binding locates a state read outside CodeSegment.", (ushort)GesSectionType.Bindings, index);
        names ??= new HashSet<string>(StringComparer.Ordinal);
        if (!names.Add(program.StringConstants.Resolve(bind.Name)))
            Throw(GesProgramFormatErrorCode.InvalidProgram, "Handle type binding names must be unique.", (ushort)GesSectionType.Bindings, index);
    }

    // An internal store type: a unique type name, the layout words of GesStoreTypeLayout, no ID, tags, entry or resources.
    private static GesStoreTypeLayout ValidateStoreTypeBinding(GameEventScriptProgram program, GesBindingSegment.Entry bind, int index, ref HashSet<string>? names)
    {
        if (!IsPortableTypeName(program.StringConstants, bind.Name) || bind.ArgumentNames.Count != GesStoreTypeLayout.WordCount || bind.Id != ushort.MaxValue
            || bind.EntryAddress != ushort.MaxValue || bind.RequiredTags.Count != 0 || bind.ExcludedTags.Count != 0 || bind.RequiredTagAlternatives.Count != 0
            || bind.ResolvedArguments.Count != 0 || bind.RequiredRegisterCount != 0 || bind.RequiredCallStackDepth != 0)
            Throw(GesProgramFormatErrorCode.InvalidProgram, "A store type binding needs a type name, its layout words, no ID, no entry, no tags and no resources.", (ushort)GesSectionType.Bindings, index);
        var layout = GesStoreTypeLayout.Read(bind.ArgumentNames);
        var strings = program.StringConstants.Slices.Count;
        var valid = layout.StateName < strings && IsPortableTypeName(program.StringConstants, layout.StateName)
            && (layout.Flags & ~GesStoreTypeLayout.KnownFlags) == 0
            && (!layout.Parted || layout.Rooted)
            && (layout.Rooted ? layout.RootName < strings && IsPortableTypeName(program.StringConstants, layout.RootName) : layout.RootName == GesStoreTypeLayout.NoRoot)
            && ValidStoreKey(!layout.Rooted, (layout.Flags & GesStoreTypeLayout.IdText) != 0, layout.IdMinimum, layout.IdMaximum, layout.IdMaxLength)
            && ValidStoreKey(layout.Parted, (layout.Flags & GesStoreTypeLayout.PartText) != 0, layout.PartMinimum, layout.PartMaximum, layout.PartMaxLength)
            && layout.EntryBytes >= 8 + OwnKeyBytes(layout);
        if (!valid) Throw(GesProgramFormatErrorCode.InvalidProgram, "A store type binding has an invalid state, root, key form or entry size.", (ushort)GesSectionType.Bindings, index);
        names ??= new HashSet<string>(StringComparer.Ordinal);
        if (!names.Add(program.StringConstants.Resolve(bind.Name)))
            Throw(GesProgramFormatErrorCode.InvalidProgram, "Handle type binding names must be unique.", (ushort)GesSectionType.Bindings, index);
        return layout;
    }

    // The bytes of the store's own key at its largest, the id or the part; a root adds its own, which another binding holds.
    private static long OwnKeyBytes(GesStoreTypeLayout layout)
        => layout.Rooted
            ? !layout.Parted ? 0 : (layout.Flags & GesStoreTypeLayout.PartText) != 0 ? 2L + layout.PartMaxLength : 8
            : (layout.Flags & GesStoreTypeLayout.IdText) != 0 ? 2L + layout.IdMaxLength : 8;

    // A key that is present is a Text with a positive maximum or an integer range; one that is absent is all zero.
    private static bool ValidStoreKey(bool present, bool text, long minimum, long maximum, uint maxLength)
        => !present ? !text && minimum == 0 && maximum == 0 && maxLength == 0
            : text ? minimum == 0 && maximum == 0 && maxLength > 0
            : minimum <= maximum && maxLength == 0;

    // The store reads `CountStore` through `EntriesOfParts`.
    private static bool IsStoreRead(GesBytecodeOpCode opcode) => opcode is >= GesBytecodeOpCode.CountStore and <= GesBytecodeOpCode.EntriesOfParts;

    // Whether an `@Name`, `@Name~`, `@Name(:P)` or `@Name(:P)~` type operand names a handle type binding, with a type name
    // as its projection; null for any other type name.
    private static bool? IsHandleTypeOperand(GameEventScriptProgram program, ushort stringIndex, HashSet<string>? handleTypeNames)
    {
        var text = program.StringConstants.Resolve(stringIndex);
        // A lowercase `@name` is a handle meta member such as `@id` or `@cached`, not a handle type name.
        if (text.Length < 2 || text[0] != '@' || text[1] is >= 'a' and <= 'z') return null;
        var name = text.EndsWith("~", StringComparison.Ordinal) ? text[1..^1] : text[1..];
        var open = name.IndexOf('(');
        if (open >= 0)
        {
            if (!name.EndsWith(")", StringComparison.Ordinal) || open + 2 >= name.Length - 1 || name[open + 1] != ':' || !GesText.IsTypeName(name[(open + 2)..^1])) return false;
            name = name[..open];
        }

        // The host owns the built-in `@Transaction` and `@Conflict`, which need no binding.
        if (string.Equals(name, GesHandleType.TransactionTypeName, StringComparison.Ordinal) || string.Equals(name, GesHandleType.ConflictTypeName, StringComparison.Ordinal)) return true;
        return handleTypeNames is not null && handleTypeNames.Contains(name);
    }

    private static string BuildCallableSignature(GameEventScriptProgram program, GesBindingSegment.Entry bind, string name)
    {
        var builder = new StringBuilder(name).Append('(');
        for (var index = 0; index < bind.ArgumentNames.Count; index++)
        {
            if (index != 0) builder.Append(',');
            builder.Append(program.StringConstants.Resolve(bind.ArgumentNames[index]));
        }
        return builder.Append(')').ToString();
    }

    private static void ValidateCode(GameEventScriptProgram program, HashSet<ulong> indexedBindingIds, HashSet<string>? handleTypeNames, HashSet<string>? storeTypeNames)
    {
        if (program.Code.Count > ushort.MaxValue) Throw(GesProgramFormatErrorCode.TooManyEntries, "CodeSegment exceeds 65535 instructions.");
        var lists = new Dictionary<int, HashSet<ushort>?>();
        // A tag or type name shared by many instructions is checked once, so that a long name cannot make validation quadratic.
        var checkedNames = new HashSet<int>();
        var paths = new Dictionary<ushort, (int Indexes, int Records, bool EndsInElement)>();
        for (var index = 0; index < program.Code.Count; index++)
        {
            var instruction = program.Code[index];
            if (!GesProgramEnumValidation.IsDefined(instruction.OpCode))
                Throw(GesProgramFormatErrorCode.InvalidOpcode, $"Unknown opcode 0x{(byte)instruction.OpCode:X2}.", (ushort)GesSectionType.Code, index);
            ValidateInstructionOperands(program, indexedBindingIds, handleTypeNames, storeTypeNames, instruction, index, lists, checkedNames, paths);
            // A repeated keyed block continues at its own commit, which lies after the begin.
            if (instruction.OpCode == GesBytecodeOpCode.TransactionBegin && instruction.HasInstructionFlag(GesInstructionFlag.Keyed)
                && (instruction.TargetAddress <= index || instruction.TargetAddress >= program.Code.Count
                    || program.Code[instruction.TargetAddress].OpCode != GesBytecodeOpCode.TransactionCommit))
                InvalidOperand("A keyed transaction begin must target a later transaction commit.", index);
        }
    }

    private static void ValidateInstructionOperands(
        GameEventScriptProgram program,
        HashSet<ulong> indexedBindingIds,
        HashSet<string>? handleTypeNames,
        HashSet<string>? storeTypeNames,
        GesBytecodeInstruction instruction,
        int instructionIndex,
        Dictionary<int, HashSet<ushort>?> lists,
        HashSet<int> checkedNames,
        Dictionary<ushort, (int Indexes, int Records, bool EndsInElement)> paths)
    {
        if (!ValidModifiers(instruction)) InvalidOperand("Instruction contains an unknown unit, mode or instruction flag.", instructionIndex);
        var resultSend = GesOpcodePrinter.IsResultSend(instruction.OpCode);
        var namedSend = GesOpcodePrinter.IsNamedSend(instruction.OpCode);
        var watchSend = GesOpcodePrinter.IsWatchSend(instruction.OpCode);
        var iteratorCreate = instruction.OpCode is GesBytecodeOpCode.IteratorCreate or GesBytecodeOpCode.IteratorCreateOrJump;
        var iteratorNext = instruction.OpCode == GesBytecodeOpCode.IteratorNext;
        var numericArithmetic = instruction.OpCode is GesBytecodeOpCode.Move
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
            or GesBytecodeOpCode.Clamp;
        if (numericArithmetic && (instruction.OpCode == GesBytecodeOpCode.Clamp ? (instruction.Payload & ~0xFFFFUL) != 0 : instruction.Payload != 0))
            InvalidOperand("Arithmetic instruction contains reserved payload bits.", instructionIndex);
        var transaction = instruction.OpCode is >= GesBytecodeOpCode.TransactionBegin and <= GesBytecodeOpCode.TransactionDefaults or GesBytecodeOpCode.TransactionPath;
        if (transaction && !ValidTransactionOperands(instruction))
            InvalidOperand("Transaction instruction contains an invalid kind, field or nonzero reserved operands.", instructionIndex);
        if ((iteratorCreate || iteratorNext) && (instruction.Payload != 0 || instruction.OpCode == GesBytecodeOpCode.IteratorCreate && instruction.YRegister != 0))
            InvalidOperand("Iterator instruction contains nonzero reserved operands.", instructionIndex);
        if (resultSend && (!namedSend && !watchSend && instruction.CU != 0 || !watchSend && instruction.DU != 0 ||
            !instruction.HasInstructionFlag(GesInstructionFlag.WithTags) && instruction.AU != 0 ||
            instruction.HasInstructionFlag(GesInstructionFlag.Indirect) && instruction.YRegister != 0 ||
            instruction.OpCode is GesBytecodeOpCode.EmitInstant or GesBytecodeOpCode.PublishInstant && instruction.BU != 0))
            InvalidOperand("Send instruction contains nonzero reserved operands.", instructionIndex);

        if (instruction.OpCode is GesBytecodeOpCode.ConstructData or GesBytecodeOpCode.SplitText &&
            (instruction.BU != 0 || instruction.CU != 0 || instruction.DU != 0
                || instruction.OpCode == GesBytecodeOpCode.SplitText && (instruction.AU > 1 || instruction.AU == 1 && instruction.YRegister != 0)))
            InvalidOperand("Data instruction contains nonzero reserved operands.", instructionIndex);
        if (instruction.OpCode is GesBytecodeOpCode.CreateVector or GesBytecodeOpCode.CreatePoint && instruction.ImmediateX is < 0 or > 3)
            InvalidOperand("Spatial creation needs the positional form 0, a first component 1 or 2, or the labeled x form 3.", instructionIndex);
        if (watchSend && !ValidWatchOperands(program, instruction))
            InvalidOperand("A watching send needs a known condition, Repeat and the store mode only for change, creation and removal, Repeat only when named, and a bound argument only within a bound message's arguments.", instructionIndex);
        if (instruction.OpCode == GesBytecodeOpCode.CancelTimers && (instruction.YRegister != 0 || instruction.BU != 0
                || instruction.CU != 0 || instruction.DU != 0 || instruction.AU > 2 || instruction.AU != 0 && instruction.XRegister != 0))
            InvalidOperand("CancelTimers needs mode 0 with a key register, or mode 1 or 2 without one, and zero reserved operands.", instructionIndex);
        if (instruction.OpCode is GesBytecodeOpCode.Subscribe or GesBytecodeOpCode.Unsubscribe && (instruction.AU != 2 && instruction.YRegister != 0
                || instruction.BU != 0 || instruction.CU != 0 || instruction.DU != 0 || instruction.AU > 2))
            InvalidOperand("A subscription needs the mode 0, 1 or 2, a root register only in mode 2 and zero reserved operands.", instructionIndex);
        if (instruction.OpCode == GesBytecodeOpCode.Cartesian && instruction.Payload != 0)
            InvalidOperand("Cartesian reserves the payload.", instructionIndex);
        if (instruction.OpCode == GesBytecodeOpCode.ParseLiteral && (instruction.YRegister != 0 || instruction.Payload != 0))
            InvalidOperand("ParseLiteral reserves the Y word and payload.", instructionIndex);

        if (instruction.OpCode == GesBytecodeOpCode.Failure && (instruction.AU > (ushort)GesFailureMode.Details || instruction.BU != 0 || instruction.CU != 0 || instruction.DU != 0
                || instruction.AU != (ushort)GesFailureMode.CreateWithDetails && instruction.YRegister != 0))
            InvalidOperand("Failure needs a mode from 0 to 4, a details register only in mode 1 and zero reserved operands.", instructionIndex);

        var operands = GesOpcodePrinter.PrintInstruction(instruction);
        for (var operandIndex = 0; operandIndex < operands.Length; operandIndex++)
        {
            var operand = operands[operandIndex];
            if (IsRegisterOperand(operand))
            {
                var register = ReadRegisterOperand(instruction, operand, operandIndex);
                if (register == ushort.MaxValue) InvalidOperand("Instruction references a register outside the V1 frame limit.", instructionIndex);
                continue;
            }
            if (IsAddressOperand(operand))
            {
                var address = ReadAddressOperand(instruction, operand);
                if (address >= program.Code.Count) Throw(GesProgramFormatErrorCode.InvalidJumpAddress, "Instruction references an address outside CodeSegment.", (ushort)GesSectionType.Code, instructionIndex);
                continue;
            }
            if (operand == GesOpcodePrinter.OperandPart.StoreName)
            {
                if (instruction.StringIndex >= program.StringConstants.Slices.Count) Throw(GesProgramFormatErrorCode.InvalidStringIndex, "Instruction references a missing string.", (ushort)GesSectionType.Code, instructionIndex);
                // An internal store has a StoreType binding, an external handle type its HandleType binding; the host's
                // log @Transaction and its @Conflict need none.
                var storeName = program.StringConstants.Resolve(instruction.StringIndex);
                if (storeTypeNames?.Contains(storeName) != true && handleTypeNames?.Contains(storeName) != true
                    && !string.Equals(storeName, GesHandleType.TransactionTypeName, StringComparison.Ordinal)
                    && !string.Equals(storeName, GesHandleType.ConflictTypeName, StringComparison.Ordinal))
                    InvalidOperand("A transaction instruction names a store or handle type binding.", instructionIndex);
                continue;
            }

            if (operand == GesOpcodePrinter.OperandPart.ChangePath)
            {
                if (instruction.CU >= program.StringConstants.Slices.Count) Throw(GesProgramFormatErrorCode.InvalidStringIndex, "Instruction references a missing string.", (ushort)GesSectionType.Code, instructionIndex);
                // A path shared by many instructions is read once. One name is a whole field, which a verb of an external type may name
                // this way, but which holds no records whose defaults a store would learn.
                if (!paths.TryGetValue(instruction.CU, out var place))
                {
                    if (GesChangePath.ParseTemplate(program.StringConstants.Resolve(instruction.CU), out var indexes) is not { } path)
                        InvalidOperand("TransactionPath needs a change path with `[]` for each index.", instructionIndex);
                    else paths.Add(instruction.CU, place = (indexes, path.LastStep, path.EndsInElement));
                }

                if (instruction.DU is GesPathVerb.Defaults or GesPathVerb.SetDefaults && place.Records == 0)
                    InvalidOperand("The default records of a path need a path of at least two names.", instructionIndex);
                if (place.EndsInElement && (GesChangeVerb)instruction.DU is GesChangeVerb.Append or GesChangeVerb.RemoveFirst)
                    InvalidOperand("Append and RemoveFirst change a whole List, not one of its elements.", instructionIndex);
                continue;
            }

            if (operand == GesOpcodePrinter.OperandPart.TypeName && instruction.OpCode == GesBytecodeOpCode.LoadType)
            {
                if (instruction.StringIndex >= program.StringConstants.Slices.Count) Throw(GesProgramFormatErrorCode.InvalidStringIndex, "Instruction references a missing string.", (ushort)GesSectionType.Code, instructionIndex);
                // A type value is stored as its canonical reference text, such as `:Quantity(m)` or `@Unit`; source writes no List
                // type, which only documents and `parse` read.
                var reference = program.StringConstants.Resolve(instruction.StringIndex);
                if (GameEventScript.Syntax.GesTypeReferenceText.Parse(reference) is not { } parts || parts.Category == GameEventScript.Syntax.GesTypeReferenceCategory.List
                    || !string.Equals(parts.Text, reference, StringComparison.Ordinal))
                    InvalidOperand("LoadType needs the canonical text of a type reference.", instructionIndex);
                continue;
            }

            if (IsStringOperand(operand))
            {
                var stringIndex = operand == GesOpcodePrinter.OperandPart.CustomTypeName ? instruction.SecondaryStringIndex : instruction.StringIndex;
                if (stringIndex >= program.StringConstants.Slices.Count) Throw(GesProgramFormatErrorCode.InvalidStringIndex, "Instruction references a missing string.", (ushort)GesSectionType.Code, instructionIndex);
                // Casts and checks name handle types as `@Name` or `@Name~`, which need a handle type binding of that name.
                if (operand == GesOpcodePrinter.OperandPart.CustomTypeName && instruction.OpCode is GesBytecodeOpCode.CastCustom or GesBytecodeOpCode.CheckCustomType
                    && IsHandleTypeOperand(program, stringIndex, handleTypeNames) is { } known)
                {
                    if (!known) InvalidOperand("A handle type operand needs a handle type binding of its name.", instructionIndex);
                    continue;
                }

                // Store reads name a handle type binding as `@Name` or `@Name(:P)`, without `~`.
                if (operand == GesOpcodePrinter.OperandPart.CustomTypeName && IsStoreRead(instruction.OpCode))
                {
                    var storeName = program.StringConstants.Resolve(stringIndex);
                    if (IsHandleTypeOperand(program, stringIndex, handleTypeNames) != true || storeName.EndsWith("~", StringComparison.Ordinal))
                        InvalidOperand("A store read names a handle type binding as `@Name` or `@Name(:P)`.", instructionIndex);
                    continue;
                }

                // `h.root` of a type with a root names its root type as the member `@Root`, which needs a handle type binding.
                if (operand == GesOpcodePrinter.OperandPart.MemberName && instruction.OpCode == GesBytecodeOpCode.MemberAccess
                    && IsHandleTypeOperand(program, stringIndex, handleTypeNames) is { } knownRoot)
                {
                    if (!knownRoot || program.StringConstants.Resolve(stringIndex).EndsWith("~", StringComparison.Ordinal))
                        InvalidOperand("A root member names a handle type binding as `@Name`.", instructionIndex);
                    continue;
                }

                var checkedName = stringIndex << 1 | (operand == GesOpcodePrinter.OperandPart.Tag ? 0 : 1);
                if (operand is GesOpcodePrinter.OperandPart.Tag or GesOpcodePrinter.OperandPart.CustomTypeName && checkedNames.Contains(checkedName)) continue;
                if (operand == GesOpcodePrinter.OperandPart.Tag && !IsPortablePlainName(program.StringConstants, stringIndex)) InvalidOperand("Tag constants must use the portable lowercase ASCII name grammar.", instructionIndex);
                if (operand == GesOpcodePrinter.OperandPart.CustomTypeName && !IsPortableTypeName(program.StringConstants, stringIndex))
                    InvalidOperand("Custom type names must use the portable lowercase ASCII type-name grammar.", instructionIndex);
                if (operand is GesOpcodePrinter.OperandPart.Tag or GesOpcodePrinter.OperandPart.CustomTypeName) checkedNames.Add(checkedName);
                continue;
            }
            if (IsListOperand(operand))
            {
                var listIndex = ReadListOperand(instruction, operand);
                if (listIndex >= program.UInt16IndexLists.Slices.Count) Throw(GesProgramFormatErrorCode.InvalidListIndex, "Instruction references a missing list.", (ushort)GesSectionType.Code, instructionIndex);
                ValidateInstructionList(program, listIndex, operand, instructionIndex, lists);
                if (operand == GesOpcodePrinter.OperandPart.IndexRegisterList && program.UInt16IndexLists.Resolve(listIndex).Length != paths[instruction.CU].Indexes + (instruction.HasInstructionFlag(GesInstructionFlag.CheckedCast) ? 1 : 0))
                    InvalidOperand("TransactionPath needs one index register for each index of its path, and with CheckedCast the uncast register.", instructionIndex);
                if (operand == GesOpcodePrinter.OperandPart.RecordRegisterList && program.UInt16IndexLists.Resolve(listIndex).Length != paths[instruction.CU].Records)
                    InvalidOperand("TransactionPath needs one default record for each record of its path.", instructionIndex);
                continue;
            }
            if (operand == GesOpcodePrinter.OperandPart.TypeKind && !GesProgramEnumValidation.IsDefined(instruction.TypeKind)) InvalidOperand("Instruction contains an unknown type kind.", instructionIndex);
            if (operand == GesOpcodePrinter.OperandPart.PatternKind && !GesProgramEnumValidation.IsDefined((GesBytecodePatternKind)instruction.AU))
                InvalidOperand("Instruction contains an unknown pattern kind.", instructionIndex);
            if (operand == GesOpcodePrinter.OperandPart.SeriesKind && !GesProgramEnumValidation.IsDefined((GesBytecodeSeriesKind)instruction.TypeOperand))
                InvalidOperand("Instruction contains an unknown series kind.", instructionIndex);
            if (operand == GesOpcodePrinter.OperandPart.OutboundMessage && !HasBind(indexedBindingIds, OutboundMessage, resultSend ? instruction.BindId : instruction.MessageDestination))
                InvalidOperand("Instruction references a missing outbound-message binding.", instructionIndex);
            if (operand == GesOpcodePrinter.OperandPart.RecordReference && !HasBind(indexedBindingIds, Record, instruction.BindId)) InvalidOperand("Instruction references a missing record binding.", instructionIndex);
            if (operand == GesOpcodePrinter.OperandPart.ExternalReference)
            {
                var kind = instruction.OpCode == GesBytecodeOpCode.CallExternal ? ExtensionCall : ExternalType;
                if (!HasBind(indexedBindingIds, kind, instruction.BindId)) InvalidOperand("Instruction references a missing external binding.", instructionIndex);
            }
        }
        if (instruction.OpCode == GesBytecodeOpCode.ConstructData)
        {
            var type = program.StringConstants.Resolve(instruction.StringIndex);
            var names = program.UInt16IndexLists.Resolve(instruction.AU);
            if (type != "handlerSet" && names.Length > GameEventScript.Syntax.GesLiteralForms.MaxParameters) InvalidOperand("Invalid data constructor type or argument shape.", instructionIndex);
            var labels = new string[names.Length];
            for (var index = 0; index < labels.Length; index++) labels[index] = program.StringConstants.Resolve(names[index]);
            if (type is "vector" or "point" or "type" || !GameEventScript.Runtime.GesDataConstruction.IsType(type) || GameEventScript.Runtime.GesDataConstruction.Positions(type, labels) is null
                || names.Length != program.UInt16IndexLists.Resolve(instruction.ListIndex).Length)
                InvalidOperand("Invalid data constructor type or argument shape.", instructionIndex);
        }
    }

    // The DU word of a watching send (specs/Bytecode.md#deferred-send-instructions): the CU register only when named, reserved bits zero.
    private static bool ValidWatchOperands(GameEventScriptProgram program, GesBytecodeInstruction instruction)
    {
        var word = instruction.DU;
        var condition = word & GesWatchWord.ConditionMask;
        var named = (word & GesWatchWord.Named) != 0;
        var entryEvent = condition <= (int)GesWatchCondition.Removal;
        var bound = word >> GesWatchWord.BoundShift;
        if (condition > (int)GesWatchCondition.Result || (word & 0x00C0) != 0 || !named && instruction.CU != 0) return false;
        if (instruction.HasInstructionFlag(GesInstructionFlag.Repeat) && (!entryEvent || !named)) return false;
        if ((word & GesWatchWord.Store) != 0 && !entryEvent) return false;
        if (bound == 0) return true;
        return entryEvent && !instruction.HasInstructionFlag(GesInstructionFlag.Indirect)
            && instruction.ListIndex < program.UInt16IndexLists.Slices.Count && bound <= program.UInt16IndexLists.Resolve(instruction.ListIndex).Length;
    }

    // The bits each opcode defines in its Modifiers byte (specs/Bytecode.md#modifiers); every other bit must be zero.
    private static readonly byte[] ModifierMasks = BuildModifierMasks();

    private static byte[] BuildModifierMasks()
    {
        var masks = new byte[256];
        void Set(byte mask, params GesBytecodeOpCode[] opcodes)
        {
            foreach (var opcode in opcodes) masks[(byte)opcode] = mask;
        }

        Set(GesBytecodeInstruction.UnitFieldMask, GesBytecodeOpCode.LoadInteger, GesBytecodeOpCode.LoadFloat, GesBytecodeOpCode.StageInteger,
            GesBytecodeOpCode.StageFloat, GesBytecodeOpCode.CastUnit, GesBytecodeOpCode.CheckUnit);
        Set((byte)GesInstructionFlag.NormalizeResultAsPredicate, GesBytecodeOpCode.Call, GesBytecodeOpCode.CallExternal);
        Set((byte)GesInstructionFlag.Numeric, GesBytecodeOpCode.Move, GesBytecodeOpCode.Add, GesBytecodeOpCode.Subtract, GesBytecodeOpCode.Multiply,
            GesBytecodeOpCode.Divide, GesBytecodeOpCode.Power, GesBytecodeOpCode.IntegerDivide, GesBytecodeOpCode.Modulo, GesBytecodeOpCode.Remainder,
            GesBytecodeOpCode.Min, GesBytecodeOpCode.Max, GesBytecodeOpCode.Negate, GesBytecodeOpCode.Abs, GesBytecodeOpCode.Clamp);
        Set((byte)GesInstructionFlag.KeepFailure, GesBytecodeOpCode.Cast);
        Set((byte)GesInstructionFlag.Strict, GesBytecodeOpCode.ParseLiteral);
        Set((byte)GesInstructionFlag.Iterate, GesBytecodeOpCode.KeysOfStore, GesBytecodeOpCode.ValuesOfStore, GesBytecodeOpCode.EntriesOfStore,
            GesBytecodeOpCode.KeysOfParts, GesBytecodeOpCode.ValuesOfParts, GesBytecodeOpCode.EntriesOfParts);
        Set(IteratorModeMask, GesBytecodeOpCode.IteratorCreate, GesBytecodeOpCode.IteratorCreateOrJump);
        Set(IteratorComponents, GesBytecodeOpCode.IteratorNext);
        Set((byte)(GesInstructionFlag.WithTags | GesInstructionFlag.Indirect), GesBytecodeOpCode.EmitInstant, GesBytecodeOpCode.EmitAfter,
            GesBytecodeOpCode.PublishInstant, GesBytecodeOpCode.PublishAfter);
        Set((byte)(GesInstructionFlag.Repeat | GesInstructionFlag.WithTags | GesInstructionFlag.Indirect), GesBytecodeOpCode.EmitNamed,
            GesBytecodeOpCode.PublishNamed, GesBytecodeOpCode.EmitOn, GesBytecodeOpCode.PublishOn);
        Set((byte)(GesInstructionFlag.Overwrite | GesInstructionFlag.Keyed), GesBytecodeOpCode.TransactionBegin);
        Set((byte)(GesInstructionFlag.Element | GesInstructionFlag.CheckedCast), GesBytecodeOpCode.TransactionStore);
        Set((byte)GesInstructionFlag.CheckedCast, GesBytecodeOpCode.TransactionPath);
        Set((byte)GesInstructionFlag.Element, GesBytecodeOpCode.TransactionArithmetic, GesBytecodeOpCode.MakeHandle);
        Set((byte)GesInstructionFlag.WithHandle, GesBytecodeOpCode.TransactionCommit);
        return masks;
    }

    // The iterator creation mode field (bits 5 to 7, modes 0 to 6) and the IteratorNext component output flag.
    private const byte IteratorModeMask = 0xE0;
    private const byte IteratorComponents = 0x20;

    // Only defined bits are set, a unit field holds a defined UnitId, an iterator mode field one of the modes 0 to 6, and a cast
    // keeps failures only where it would give a value for one.
    private static bool ValidModifiers(GesBytecodeInstruction instruction)
    {
        var modifiers = instruction.Modifiers;
        var mask = ModifierMasks[(byte)instruction.OpCode];
        if ((modifiers & ~mask) != 0) return false;
        if (mask == GesBytecodeInstruction.UnitFieldMask)
            return GesProgramEnumValidation.IsDefined((GesQuantityUnit)modifiers) && modifiers != (byte)GesQuantityUnit.UnitInvalid;
        if (instruction.OpCode == GesBytecodeOpCode.Cast) return modifiers == 0 || GesBytecodeInstruction.CastGivesValue(instruction.TypeKind);
        return mask != IteratorModeMask || modifiers != IteratorModeMask;
    }

    // The words a transaction instruction leaves unused are zero, its verb and reason are known and an element names a field.
    private static bool ValidTransactionOperands(GesBytecodeInstruction instruction)
    {
        var element = instruction.HasInstructionFlag(GesInstructionFlag.Element);
        switch (instruction.OpCode)
        {
            case GesBytecodeOpCode.TransactionBegin:
                // A keyed begin reads its key from X and jumps to its commit at Y on a repeat.
                return instruction.DestinationRegister == 0 && instruction.Payload == 0
                    && (instruction.HasInstructionFlag(GesInstructionFlag.Keyed) || instruction.XRegister == 0 && instruction.YRegister == 0);
            case GesBytecodeOpCode.TransactionArithmetic:
                return instruction.DestinationRegister == 0 && instruction.CU != ushort.MaxValue && (element || instruction.BU == 0)
                    && instruction.DU <= (ushort)GesTransactionOperator.Lower;
            case GesBytecodeOpCode.TransactionStore:
                var checkedCast = instruction.HasInstructionFlag(GesInstructionFlag.CheckedCast);
                return instruction.DestinationRegister == 0 && (element ? instruction.CU != ushort.MaxValue : instruction.BU == 0) && (checkedCast || instruction.DU == 0);
            case GesBytecodeOpCode.TransactionVerb:
                if (instruction.DestinationRegister != 0 || instruction.BU != 0 && instruction.DU != (ushort)GesTransactionVerbKind.Append) return false;
                return (GesTransactionVerbKind)instruction.DU switch
                {
                    GesTransactionVerbKind.Append => instruction.CU != ushort.MaxValue && instruction.BU != 0,
                    GesTransactionVerbKind.RemoveFirst => instruction.AU == 0 && instruction.CU != ushort.MaxValue,
                    GesTransactionVerbKind.SetDefaults => instruction.AU == 0 && instruction.CU == 0,
                    GesTransactionVerbKind.RemoveEntry or GesTransactionVerbKind.RemoveParts => instruction.AU == 0 && instruction.CU == 0,
                    GesTransactionVerbKind.RemoveStore => instruction.YRegister == 0 && instruction.AU == 0 && instruction.CU == 0,
                    GesTransactionVerbKind.Reject => instruction.XRegister == 0 && instruction.YRegister == 0 && instruction.AU == 0
                        && instruction.CU is >= (ushort)GesTransactionReason.StorageLimit and <= (ushort)GesTransactionReason.NotOwned,
                    _ => false,
                };
            case GesBytecodeOpCode.TransactionPath:
                return instruction.DestinationRegister == 0 && (instruction.DU == (ushort)GesChangeVerb.Set || !instruction.HasInstructionFlag(GesInstructionFlag.CheckedCast)) && instruction.DU switch
                {
                    (ushort)GesChangeVerb.RemoveFirst => instruction.AU == 0,
                    GesPathVerb.Defaults => instruction.AU == 0 && instruction.BU == 0,
                    GesPathVerb.SetDefaults => instruction.YRegister == 0,
                    _ => instruction.DU < (ushort)GesChangeVerb.RemoveFirst,
                };
            case GesBytecodeOpCode.TransactionNext:
                return instruction.Payload == 0;
            case GesBytecodeOpCode.TransactionDefaults:
                return instruction.DestinationRegister == 0 && instruction.Payload == 0;
            case GesBytecodeOpCode.TransactionReplace:
                return instruction.DestinationRegister == 0 && instruction.Payload == 0;
            case GesBytecodeOpCode.TransactionCommit:
                return (element || instruction.DestinationRegister == 0) && instruction.XRegister == 0 && instruction.YRegister == 0 && instruction.Payload == 0;
            case GesBytecodeOpCode.MakeHandle:
                return instruction.BU == 0 && instruction.CU == 0 && instruction.DU == 0 && (element || instruction.AU == 0);
            default:
                return instruction.YRegister == 0 && instruction.Payload == 0;
        }
    }

    internal static bool IsRegisterOperand(GesOpcodePrinter.OperandPart part)
        => part != GesOpcodePrinter.OperandPart.OutboundMessage &&
           (part is >= GesOpcodePrinter.OperandPart.TargetRegister and <= GesOpcodePrinter.OperandPart.AuxDRegister || part == GesOpcodePrinter.OperandPart.FaceRegister);

    internal static void ValidateInstructionFrame(GameEventScriptProgram program, GesBytecodeInstruction instruction, int instructionIndex, int frameLength, GesProgramListMembers lists)
    {
        var operands = GesOpcodePrinter.PrintInstruction(instruction);
        for (var index = 0; index < operands.Length; index++)
        {
            var operand = operands[index];
            if (IsRegisterOperand(operand) && ReadRegisterOperand(instruction, operand, index) >= frameLength)
                InvalidOperand("Instruction references a register outside its active frame.", instructionIndex);
            if (!IsListOperand(operand) || operand is GesOpcodePrinter.OperandPart.MessageShapeList or GesOpcodePrinter.OperandPart.ArgumentNameList or GesOpcodePrinter.OperandPart.KeyNameList) continue;
            if (lists.Max(ReadListOperand(instruction, operand)) >= frameLength) InvalidOperand("Instruction list references a register outside its active frame.", instructionIndex);
        }
    }

    internal static ushort ReadRegisterOperand(GesBytecodeInstruction instruction, GesOpcodePrinter.OperandPart part, int operandIndex)
        => part switch
        {
            GesOpcodePrinter.OperandPart.TargetRegister or GesOpcodePrinter.OperandPart.OutboundMessage => instruction.DestinationRegister,
            GesOpcodePrinter.OperandPart.RightRegister or GesOpcodePrinter.OperandPart.ObjectRegister or GesOpcodePrinter.OperandPart.ItemRegister or
                GesOpcodePrinter.OperandPart.KeyRegister or GesOpcodePrinter.OperandPart.IndexRegister or GesOpcodePrinter.OperandPart.DefaultRegister or
                GesOpcodePrinter.OperandPart.NeedleRegister or GesOpcodePrinter.OperandPart.ToRegister => instruction.YRegister,
            GesOpcodePrinter.OperandPart.ValueRegister or GesOpcodePrinter.OperandPart.AuxItemBindingRegister or GesOpcodePrinter.OperandPart.StepRegister or
                GesOpcodePrinter.OperandPart.MaximumRegister or GesOpcodePrinter.OperandPart.AuxARegister => instruction.AU,
            GesOpcodePrinter.OperandPart.ItemBindingRegister => operandIndex >= 3 ? instruction.AU : instruction.YRegister,
            GesOpcodePrinter.OperandPart.WeightRegister => instruction.OpCode == GesBytecodeOpCode.TakeWeighted ? instruction.AU : instruction.YRegister,
            GesOpcodePrinter.OperandPart.MinimumRegister => instruction.YRegister,
            GesOpcodePrinter.OperandPart.AuxBRegister or GesOpcodePrinter.OperandPart.FaceRegister => instruction.BU,
            GesOpcodePrinter.OperandPart.AuxCRegister => instruction.CU,
            GesOpcodePrinter.OperandPart.AuxDRegister => instruction.DU,
            _ => instruction.XRegister
        };

    private static bool IsAddressOperand(GesOpcodePrinter.OperandPart part)
        => part is >= GesOpcodePrinter.OperandPart.JumpTarget and <= GesOpcodePrinter.OperandPart.ValueEntry;

    private static ushort ReadAddressOperand(GesBytecodeInstruction instruction, GesOpcodePrinter.OperandPart part)
        => part switch
        {
            GesOpcodePrinter.OperandPart.ProjectionEntry or GesOpcodePrinter.OperandPart.KeyEntry => instruction.AU,
            GesOpcodePrinter.OperandPart.ValueEntry => instruction.BU,
            _ => instruction.EntryAddress
        };

    private static bool IsStringOperand(GesOpcodePrinter.OperandPart part)
        => part is >= GesOpcodePrinter.OperandPart.String and <= GesOpcodePrinter.OperandPart.TypeName &&
           part is not GesOpcodePrinter.OperandPart.TypeKind and not GesOpcodePrinter.OperandPart.PatternKind and not GesOpcodePrinter.OperandPart.SeriesKind;

    private static bool IsListOperand(GesOpcodePrinter.OperandPart part)
        => part is >= GesOpcodePrinter.OperandPart.MessageShapeList and <= GesOpcodePrinter.OperandPart.TagRegisterList;

    internal static ushort ReadListOperand(GesBytecodeInstruction instruction, GesOpcodePrinter.OperandPart part)
        => part switch
        {
            GesOpcodePrinter.OperandPart.ArgumentNameList when instruction.OpCode == GesBytecodeOpCode.ConstructData => instruction.AU,
            GesOpcodePrinter.OperandPart.TagRegisterList when GesOpcodePrinter.IsResultSend(instruction.OpCode) => instruction.AU,
            GesOpcodePrinter.OperandPart.MessageShapeList when instruction.OpCode == GesBytecodeOpCode.LoadMessage => instruction.SecondaryListIndex,
            GesOpcodePrinter.OperandPart.KeyNameList => instruction.SecondaryListIndex,
            GesOpcodePrinter.OperandPart.CaptureRegisterList or GesOpcodePrinter.OperandPart.IndexRegisterList or GesOpcodePrinter.OperandPart.RecordRegisterList => instruction.BU,
            GesOpcodePrinter.OperandPart.SourceRegisterList => instruction.XRegister,
            GesOpcodePrinter.OperandPart.TargetRegisterList => instruction.DestinationRegister,
            GesOpcodePrinter.OperandPart.TagRegisterList when instruction.OpCode is GesBytecodeOpCode.EmitMessageWithTags or GesBytecodeOpCode.PublishMessageWithTags => instruction.SecondaryListIndex,
            _ => instruction.ListIndex
        };

    // A list is validated once per role; later references only check what depends on their instruction, so many
    // instructions sharing one long list stay linear (specs/ProgramModel.md: validation is linear in the Program size).
    private static void ValidateInstructionList(GameEventScriptProgram program, ushort listIndex, GesOpcodePrinter.OperandPart role, int instructionIndex, Dictionary<int, HashSet<ushort>?> lists)
    {
        var key = listIndex << 8 | (int)role;
        if (!lists.TryGetValue(key, out var members))
        {
            members = ValidateListContents(program, listIndex, role, instructionIndex);
            lists.Add(key, members);
        }

        if (members is not null && members.Contains(program.Code[instructionIndex].XRegister))
            InvalidOperand("Iterator output cannot overwrite its iterator.", instructionIndex);
    }

    private static HashSet<ushort>? ValidateListContents(GameEventScriptProgram program, ushort listIndex, GesOpcodePrinter.OperandPart role, int instructionIndex)
    {
        var list = program.UInt16IndexLists.Resolve(listIndex);
        if (role == GesOpcodePrinter.OperandPart.SourceRegisterList && list.Length < 2 ||
            role == GesOpcodePrinter.OperandPart.TargetRegisterList && list.Length == 0)
            InvalidOperand("Iterator register list has an invalid arity.", instructionIndex);
        HashSet<ushort>? members = null;
        if (role == GesOpcodePrinter.OperandPart.TargetRegisterList)
        {
            members = new HashSet<ushort>();
            for (var index = 0; index < list.Length; index++)
                if (!members.Add(list[index])) InvalidOperand("Iterator output registers must be distinct.", instructionIndex);
        }
        var textIndexes = role is GesOpcodePrinter.OperandPart.MessageShapeList or GesOpcodePrinter.OperandPart.ArgumentNameList or GesOpcodePrinter.OperandPart.KeyNameList;
        var validateUniqueArgumentNames = role is GesOpcodePrinter.OperandPart.MessageShapeList or GesOpcodePrinter.OperandPart.ArgumentNameList;
        HashSet<string>? names = validateUniqueArgumentNames ? new HashSet<string>(StringComparer.Ordinal) : null;
        for (var index = 0; index < list.Length; index++)
        {
            if (textIndexes && list[index] >= program.StringConstants.Slices.Count)
                Throw(GesProgramFormatErrorCode.InvalidStringIndex, "Instruction list references a missing string.", (ushort)GesSectionType.Code, instructionIndex);
            if (!textIndexes && list[index] == ushort.MaxValue) InvalidOperand("Instruction list references a register outside the V1 frame limit.", instructionIndex);
            if (!textIndexes) continue;
            if (role == GesOpcodePrinter.OperandPart.MessageShapeList && index == 0)
            {
                if (!IsPortableTypeName(program.StringConstants, list[index])) InvalidOperand("Message shape names must be segments of ASCII letters or digits that start uppercase, joined by single underscores.", instructionIndex);
                continue;
            }

            if (IsPortableUnlabeled(program.StringConstants, list[index])) continue;
            if (!IsPortablePlainName(program.StringConstants, list[index]))
                InvalidOperand("Argument and key names must use the portable lowercase ASCII identifier grammar.", instructionIndex);
            if (names is not null && !names.Add(program.StringConstants.Resolve(list[index])))
                InvalidOperand("Message argument name occurs more than once.", instructionIndex);
        }

        return members;
    }

    private static void ValidateBindingText(GameEventScriptProgram program, GesBindingSegment.Entry bind, int bindingIndex)
    {
        var validName = bind.Kind switch
        {
            MessageHandler or MessageNameHandler => IsPortableMessageName(program.StringConstants, bind.Name),
            OutboundMessage => IsPortableTypeName(program.StringConstants, bind.Name),
            Function or Predicate or ExportedFunction => IsPortablePlainName(program.StringConstants, bind.Name),
            Record or ExternalType or ChangeRequestHandler => IsPortableTypeName(program.StringConstants, bind.Name),
            ExtensionCall => IsPortableExtensionName(program.StringConstants, bind.Name),
            _ => true
        };
        if (!validName)
            Throw(GesProgramFormatErrorCode.InvalidProgram, "Binding name does not use the portable ASCII grammar for its binding kind.", (ushort)GesSectionType.Bindings, bindingIndex);

        ValidateBindingNameList(program, bind.ArgumentNames, bindingIndex, allowUnlabeled: true, "Binding argument name");
        ValidateBindingNameList(program, bind.RequiredTags, bindingIndex, allowUnlabeled: false, "Required tag");
        ValidateBindingNameList(program, bind.ExcludedTags, bindingIndex, allowUnlabeled: false, "Excluded tag");
    }

    // Each alternative group of a handler holds at least two distinct tags; a single tag belongs to RequiredTags. Group
    // sets shared by several handlers (as the Program reader produces) are checked once.
    // The resolved arguments of a message handler name distinct argument positions in ascending order
    // (specs/BinaryFormat.md#required-payloads).
    private static void ValidateResolvedArguments(GesBindingSegment.Entry bind, int index)
    {
        var positions = bind.ResolvedArguments;
        if (positions.Count == 0) return;
        if (bind.Kind != MessageHandler)
            Throw(GesProgramFormatErrorCode.InvalidProgram, "Only a message handler binding may mark resolved arguments.", (ushort)GesSectionType.Bindings, index);
        for (var position = 0; position < positions.Count; position++)
        {
            if (positions[position] >= bind.ArgumentNames.Count || (position > 0 && positions[position] <= positions[position - 1]))
                Throw(GesProgramFormatErrorCode.InvalidProgram, "Resolved argument positions must ascend and name arguments of the handler.", (ushort)GesSectionType.Bindings, index);
        }
    }

    private static void ValidateTagAlternatives(GameEventScriptProgram program, GesBindingSegment.Entry bind, int bindingIndex, ref HashSet<object>? validated)
    {
        if (bind.RequiredTagAlternatives.Count == 0) return;
        if (bind.Kind is not (MessageHandler or MessageNameHandler))
            Throw(GesProgramFormatErrorCode.InvalidProgram, "Only message handler bindings may record tag alternatives.", (ushort)GesSectionType.Bindings, bindingIndex);
        validated ??= []; // Arrays compare by reference.
        if (!validated.Add(bind.RequiredTagAlternatives.Storage!)) return;
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var group = 0; group < bind.RequiredTagAlternatives.Count; group++)
        {
            var tags = bind.RequiredTagAlternatives[group];
            ValidateBindingNameList(program, tags, bindingIndex, allowUnlabeled: false, "Alternative tag");
            names.Clear();
            for (var tag = 0; tag < tags.Count; tag++)
                if (!names.Add(program.StringConstants.Resolve(tags[tag])))
                    Throw(GesProgramFormatErrorCode.InvalidProgram, "Alternative tag occurs more than once in its group.", (ushort)GesSectionType.Bindings, bindingIndex);
            if (names.Count < 2)
                Throw(GesProgramFormatErrorCode.InvalidProgram, "A tag alternative group must hold at least two tags.", (ushort)GesSectionType.Bindings, bindingIndex);
        }
    }

    // Argument labels are plain names: the `_number` suffix belongs to local variables only (specs/Semantics/Text.md),
    // and a message-name handler records the fixed label `message`.
    private static void ValidateBindingNameList(GameEventScriptProgram program, GesReadOnlyArray<ushort> indexes, int bindingIndex, bool allowUnlabeled, string role)
    {
        HashSet<string>? names = null;
        for (var index = 0; index < indexes.Count; index++)
        {
            var unlabeled = allowUnlabeled && IsPortableUnlabeled(program.StringConstants, indexes[index]);
            if (!unlabeled && !IsPortablePlainName(program.StringConstants, indexes[index]))
                Throw(GesProgramFormatErrorCode.InvalidProgram, $"{role} does not use the portable ASCII grammar.", (ushort)GesSectionType.Bindings, bindingIndex);
            if (!allowUnlabeled || unlabeled) continue;
            names ??= new HashSet<string>(StringComparer.Ordinal);
            if (!names.Add(program.StringConstants.Resolve(indexes[index])))
                Throw(GesProgramFormatErrorCode.InvalidProgram, $"{role} occurs more than once.", (ushort)GesSectionType.Bindings, bindingIndex);
        }
    }

    private static bool IsPortableMessageName(GesStringConstantSegment strings, ushort stringIndex)
    {
        var slice = strings.Slices[stringIndex];
        if (slice.Length == 0) return false;
        var data = strings.Data.AsSpan();
        if (!IsAsciiUpper(data[slice.Start]))
            return MatchesAscii(strings, stringIndex, "initialization") || MatchesAscii(strings, stringIndex, "undeliverable");
        return IsPortableTypeName(strings, stringIndex);
    }

    private static bool IsPortablePlainName(GesStringConstantSegment strings, ushort stringIndex)
        => IsPortableName(strings, stringIndex, allowNumericSuffix: false);

    // Segments that each start uppercase, joined by single underscores; regular message names follow it too.
    private static bool IsPortableTypeName(GesStringConstantSegment strings, ushort stringIndex)
    {
        var slice = strings.Slices[stringIndex];
        var data = strings.Data.AsSpan();
        var atSegmentStart = true;
        for (var index = slice.Start; index < slice.Start + slice.Length; index++)
        {
            if (atSegmentStart)
            {
                if (!IsAsciiUpper(data[index])) return false;
                atSegmentStart = false;
            }
            else if (data[index] == (byte)'_') atSegmentStart = true;
            else if (!IsAsciiLetterOrDigit(data[index])) return false;
        }
        return !atSegmentStart;
    }

    private static bool IsPortableName(GesStringConstantSegment strings, ushort stringIndex, bool allowNumericSuffix)
    {
        var slice = strings.Slices[stringIndex];
        if (slice.Length == 0) return false;
        var data = strings.Data.AsSpan();
        var end = slice.Start + slice.Length;
        if (!IsAsciiLower(data[slice.Start])) return false;
        var index = slice.Start + 1;
        while (index < end && IsAsciiLetterOrDigit(data[index])) index++;
        if (index == end) return true;
        if (!allowNumericSuffix || data[index++] != (byte)'_' || index == end) return false;
        if (data[index] == (byte)'0') return index + 1 == end;
        if (data[index] is < (byte)'1' or > (byte)'9') return false;
        for (index++; index < end; index++)
            if (data[index] is < (byte)'0' or > (byte)'9') return false;
        return true;
    }

    private static bool IsPortableUnlabeled(GesStringConstantSegment strings, ushort stringIndex)
    {
        var slice = strings.Slices[stringIndex];
        return slice.Length == 1 && strings.Data.AsSpan()[slice.Start] == (byte)'_';
    }

    private static bool IsPortableExtensionName(GesStringConstantSegment strings, ushort stringIndex)
    {
        var slice = strings.Slices[stringIndex];
        var data = strings.Data.AsSpan();
        var end = slice.Start + slice.Length;
        var segment = slice.Start;
        for (var index = slice.Start; index < end; index++)
        {
            if (data[index] != (byte)'.') continue;
            if (!IsPortablePlainNameRange(data, segment, index)) return false;
            segment = index + 1;
        }

        // Two or more segments: the namespace and, behind the last dot, the function.
        return segment > slice.Start && IsPortablePlainNameRange(data, segment, end);
    }

    private static bool IsPortablePlainNameRange(ReadOnlySpan<byte> data, int start, int end)
    {
        if (start >= end || !IsAsciiLower(data[start])) return false;
        for (var index = start + 1; index < end; index++)
            if (!IsAsciiLetterOrDigit(data[index])) return false;
        return true;
    }

    private static bool IsAsciiLower(byte value) => value is >= (byte)'a' and <= (byte)'z';
    private static bool IsAsciiUpper(byte value) => value is >= (byte)'A' and <= (byte)'Z';
    private static bool IsAsciiLetter(byte value) => IsAsciiLower(value) || value is >= (byte)'A' and <= (byte)'Z';
    private static bool IsAsciiLetterOrDigit(byte value) => IsAsciiLetter(value) || value is >= (byte)'0' and <= (byte)'9';

    private static bool MatchesAscii(GesStringConstantSegment strings, ushort stringIndex, string expected)
    {
        var slice = strings.Slices[stringIndex];
        if (slice.Length != expected.Length) return false;
        var data = strings.Data.AsSpan();
        for (var index = 0; index < expected.Length; index++)
            if (data[slice.Start + index] != (byte)expected[index]) return false;
        return true;
    }

    private static bool HasBind(HashSet<ulong> indexedBindingIds, GesBinaryBindKind kind, ushort id)
        => indexedBindingIds.Contains(((ulong)(byte)kind << 16) | id);

    private static void InvalidOperand(string message, int instructionIndex)
        => Throw(GesProgramFormatErrorCode.InvalidOperand, message, (ushort)GesSectionType.Code, instructionIndex);

    private static void ValidateTextIndexes(GesReadOnlyArray<ushort> values, int stringCount, int bindingIndex)
    {
        for (var index = 0; index < values.Count; index++)
            if (values[index] >= stringCount) Throw(GesProgramFormatErrorCode.InvalidStringIndex, "Binding list references a missing string.", (ushort)GesSectionType.Bindings, bindingIndex);
    }

    private static bool IsExecutable(GesBinaryBindKind kind)
        => kind is MessageHandler or MessageNameHandler or ChangeRequestHandler or ExportedFunction or Function or Predicate or Record;

    internal static void Throw(GesProgramFormatErrorCode code, string message, ushort? sectionType = null, int? entryIndex = null)
        => throw new GesProgramFormatException(code, message, sectionType: sectionType, entryIndex: entryIndex);
}
