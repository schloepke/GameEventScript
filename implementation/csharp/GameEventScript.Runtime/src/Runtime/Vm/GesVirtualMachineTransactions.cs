// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Api.GesQuantityUnit;

namespace GameEventScript.Runtime.Vm;

// Transaction blocks on the host's internal stores (specs/Language.md#transactions, specs/HostRuntime.md#storage): the
// verbs stage pending rows in GesStorage, the commit writes them. A rejected block skips its remaining verbs; nothing a
// verb does is a script fault.
internal partial class GesVirtualMachine
{
    private const ushort WholeRecord = ushort.MaxValue;

    // The normalization loop's position among the pending rows and the row TransactionNext read last.
    private int _transactionCursor;
    private int _transactionRow = -1;
    // The first transaction id a repeated keyed block reports instead of committing; 0 outside a repeat.
    private long _transactionReplay;

    private GesStorage Storage => _handleContext!.Storage;

    private void ExecuteTransactionBegin(in GesBytecodeInstruction instruction)
    {
        var overwrite = (instruction.InstructionFlags & GesInstructionFlag.Overwrite) != 0;
        _transactionCursor = 0;
        _transactionRow = -1;
        _transactionReplay = 0;
        if ((instruction.InstructionFlags & GesInstructionFlag.Keyed) == 0)
        {
            Storage.Begin(overwrite);
            return;
        }

        // The key is checked before the block begins, so a fault leaves no open block behind.
        if (Register(instruction.XRegister).IsFailure)
        {
            Storage.Begin(overwrite);
            Storage.RejectFailure(in Register(instruction.XRegister), null, string.Empty);
            return;
        }

        if (GesIdempotencyKeys.KeyOf(0, in Register(instruction.XRegister)) is not { } key)
        {
            RaiseError(GesDiagnosticCodes.RuntimeInvalidTransactionKey,
                "A transaction key is a Text of 1 to 128 UTF-8 bytes or an integral unitless Number in the Int64 range.");
            return;
        }

        // A repeat of a live key skips the body; its commit binds the first result.
        if (Storage.Begin(overwrite, key) is var first and not 0)
        {
            _transactionReplay = first;
            JumpAddress(instruction.TargetAddress);
        }
    }

    // Whether a verb writes nothing: a failure that its place takes is a value, but that of the cast in front of the verb is none.
    private static bool Clears(in GesValue value, bool isCast) => isCast ? value.IsNothing : value.Clears;

    private void ExecuteTransactionStore(in GesBytecodeInstruction instruction)
    {
        var storage = Storage;
        if (storage.Rejected) return;
        ref readonly var value = ref WrittenValue(instruction.AU);
        if (RejectsFailure(storage, instruction, in value, (instruction.InstructionFlags & GesInstructionFlag.CheckedCast) != 0, true)) return;
        if (storage.Routed(FetchStringByPointer(instruction.StringIndex)) is { } routed)
        {
            RecordStore(storage, routed, instruction, in value);
            return;
        }

        if (PendingRow(storage, instruction) is not { } pending) return;
        var (store, row) = pending;
        if (instruction.CU == WholeRecord)
        {
            var fields = storage.Fields(row);
            if (!store.ReadRecord(in value, storage.Scratch(fields.Length))) storage.Reject(GesTransactionReason.TypeMismatch);
            else storage.Scratch(fields.Length).CopyTo(fields);
            return;
        }

        var field = store.OperandField(instruction.CU);
        if (field < 0)
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return;
        }

        ref var slot = ref storage.Field(row, field);
        // A nothing written as such stays nothing even where the cast to the field's type turns it into a value, such as Text.
        var isCast = (instruction.InstructionFlags & GesInstructionFlag.CheckedCast) != 0;
        var written = isCast && Register(instruction.DU).IsNothing;
        var element = (instruction.InstructionFlags & GesInstructionFlag.Element) != 0;
        // An external store's date and time places cast what the block writes, as the replay of a change request does.
        var cast = value;
        if (store.External && !GesStatePlaces.CastTemporal(storage, store.StateField(field), element ? 1 : 0, GesChangeVerb.Set, ref cast)) return;
        if (element)
        {
            if (Clears(in value, isCast) || written)
            {
                storage.Reject(GesTransactionReason.TypeMismatch);
                return;
            }

            if (ElementIndex(storage, in slot, in Register(instruction.BU)) is not { } index) return;
            var copy = CopyList(in slot);
            copy[index] = cast;
            slot.SetList(copy);
            return;
        }

        if (Clears(in value, isCast) || written)
        {
            // A cast that turned a value into nothing is a type mismatch; a nothing written as such clears to the default.
            if (!written && isCast)
                storage.Reject(GesTransactionReason.TypeMismatch);
            else slot = store.Defaults[field];
            return;
        }

        slot = cast;
    }

    private void ExecuteTransactionArithmetic(in GesBytecodeInstruction instruction)
    {
        var storage = Storage;
        if (storage.Rejected || RejectsFailure(storage, instruction, in Register(instruction.AU), false, false)) return;
        if (storage.Routed(FetchStringByPointer(instruction.StringIndex)) is { } routed)
        {
            RecordArithmetic(storage, routed, instruction);
            return;
        }

        if (PendingRow(storage, instruction) is not { } pending) return;
        var (store, row) = pending;
        var field = store.OperandField(instruction.CU);
        if (field < 0)
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return;
        }

        var op = (GesTransactionOperator)instruction.DU;
        ref readonly var operand = ref Register(instruction.AU);
        ref var slot = ref storage.Field(row, field);
        if ((instruction.InstructionFlags & GesInstructionFlag.Element) != 0)
        {
            if (ElementIndex(storage, in slot, in Register(instruction.BU)) is not { } index) return;
            var element = slot.AsList()[index];
            var status = Combine(op, ref element, in operand);
            if (status == ArithmeticStatus.Mismatch)
            {
                storage.Reject(GesTransactionReason.TypeMismatch);
                return;
            }

            if (status == ArithmeticStatus.NotANumber)
            {
                RejectInvalidMath(storage, instruction, index);
                return;
            }

            var copy = CopyList(in slot);
            copy[index] = element;
            slot.SetList(copy);
            return;
        }

        if (slot.Kind == List)
        {
            var copy = CopyList(in slot);
            for (var index = 0; index < copy.Length; index++)
            {
                var status = Combine(op, ref copy[index], in operand);
                if (status == ArithmeticStatus.Mismatch)
                {
                    storage.Reject(GesTransactionReason.TypeMismatch);
                    return;
                }

                if (status == ArithmeticStatus.NotANumber)
                {
                    RejectInvalidMath(storage, instruction, index);
                    return;
                }
            }

            slot.SetList(copy);
            return;
        }

        var result = slot;
        switch (Combine(op, ref result, in operand))
        {
            case ArithmeticStatus.Mismatch:
                storage.Reject(GesTransactionReason.TypeMismatch);
                return;
            case ArithmeticStatus.NotANumber:
                RejectInvalidMath(storage, instruction, -1);
                return;
            default:
                slot = result;
                return;
        }
    }

    // Rejects the block for an arithmetic verb whose operands are numbers that have no result, at the field or an element of it.
    private void RejectInvalidMath(GesStorage storage, in GesBytecodeInstruction instruction, int element)
    {
        storage.RejectInvalidMath(element);
        storage.PlaceFailure(Register(instruction.YRegister).ObjectValue as GesHandle, VerbField(storage, instruction));
    }

    // A verb at a place inside a field of an entry (specs/Language.md#transactions): the entry of an owned external type is written
    // as the replay of a change request writes it, a routed one takes one operation, and an internal store writes into the records
    // of the Program, whose constructors run when the block ends.
    private void ExecuteTransactionPath(in GesBytecodeInstruction instruction)
    {
        var storage = Storage;
        if (instruction.DU == GesPathVerb.Defaults)
        {
            if (storage.Store(FetchStringByPointer(instruction.StringIndex))?.Place(FetchStringByPointer(instruction.CU)) is not null) JumpAddress(instruction.TargetAddress);
            return;
        }

        if (storage.Rejected) return;
        if (instruction.DU == GesPathVerb.SetDefaults)
        {
            SetPathDefaults(storage, instruction);
            return;
        }

        var verb = (GesChangeVerb)instruction.DU;
        var operand = verb == GesChangeVerb.RemoveFirst ? default : WrittenValue(instruction.AU);
        if (RejectsFailureAtPath(storage, instruction, in operand)) return;
        if ((instruction.InstructionFlags & GesInstructionFlag.CheckedCast) != 0)
        {
            // A nothing written as such stays nothing; a cast that turned a value into nothing is a type mismatch.
            if (Register(Program.UInt16IndexLists.Resolve(instruction.BU)[^1]).IsNothing) operand = default;
            else if (operand.IsNothing)
            {
                storage.Reject(GesTransactionReason.TypeMismatch);
                return;
            }
        }

        if (storage.Routed(FetchStringByPointer(instruction.StringIndex)) is { } routed)
        {
            ref readonly var target = ref Register(instruction.YRegister);
            if (RoutedEntry(storage, routed, in target) is not { } entry) return;
            var template = ActiveProgram!.ChangePath(instruction.CU);
            if (operand.Clears && (verb == GesChangeVerb.Append || verb == GesChangeVerb.Set && template.EndsInElement))
            {
                storage.Reject(GesTransactionReason.TypeMismatch);
                return;
            }

            if (IndexedPath(storage, template, instruction.BU) is not { } place) return;
            storage.Record(routed, new GesChangeOperation(verb, routed.Type.Name, entry, place, operand,
                GesChangeOperation.CarriesBase(verb, place) ? RoutedBase(storage, routed, entry, in target, place) : null, RoutedView(routed, in target)));
            return;
        }

        if (PendingRow(storage, instruction) is not { } pending || storage.Rejected) return;
        var (store, row) = pending;
        if (IndexedPath(storage, ActiveProgram!.ChangePath(instruction.CU), instruction.BU) is not { } path) return;
        if (store.Type.IsInternal)
        {
            // An internal store takes no failure, so one here is that of the cast to the element's type.
            if (operand.IsFailure) operand = default;
            if (store.Place(FetchStringByPointer(instruction.CU)) is not { Field: >= 0 } place) storage.Reject(GesTransactionReason.TypeMismatch);
            else if (!GesStatePlaces.Write(storage, place, ref storage.Field(row, place.Field), path, 0, verb, in operand, default))
                storage.PlaceFailure(Register(instruction.YRegister).ObjectValue as GesHandle, path);
            return;
        }

        var state = store.Type.Resolved.State;
        var missing = state is null ? GesTransactionReason.TypeMismatch : GesStatePlaces.Missing(state, path);
        if (missing != GesTransactionReason.None) storage.Reject(missing);
        else if (!GesStatePlaces.Write(storage, state!, ref storage.Field(row, store.FieldIndex(path.Name!)), path, verb, in operand))
            storage.PlaceFailure(Register(instruction.YRegister).ObjectValue as GesHandle, path);
    }

    // Records what an internal store needs for a verb at a path: a default record for each record on it and the bound of its List.
    private void SetPathDefaults(GesStorage storage, in GesBytecodeInstruction instruction)
    {
        if (storage.Routed(FetchStringByPointer(instruction.StringIndex)) is not null || StoreOf(storage, instruction.StringIndex) is not { } store) return;
        var registers = Program.UInt16IndexLists.Resolve(instruction.BU);
        var records = new GesValue[registers.Length];
        for (var index = 0; index < records.Length; index++) records[index] = Register(registers[index]).WithoutFailures();
        store.SetPlace(FetchStringByPointer(instruction.CU), new GesStoredPlace(store.FieldIndex(ActiveProgram!.ChangePath(instruction.CU).Name!), records, instruction.AU > 0 ? instruction.AU : long.MaxValue));
    }

    // The path of a verb with the indexes its registers hold; null rejects. The place's List checks them against its length.
    private GesChangePath? IndexedPath(GesStorage storage, in GesChangePath template, ushort registers)
    {
        var count = template.Indexes;
        if (count == 0) return template;
        var list = Program.UInt16IndexLists.Resolve(registers);
        Span<int> indexes = stackalloc int[GesVerbPaths.MaxParts];
        for (var position = 0; position < count; position++)
        {
            if (RoutedIndex(storage, in Register(list[position])) is not { } index) return null;
            indexes[position] = index;
        }

        return template.With(indexes.Slice(0, count));
    }

    private void ExecuteTransactionVerb(in GesBytecodeInstruction instruction)
    {
        var storage = Storage;
        if (storage.Rejected) return;
        var kind = (GesTransactionVerbKind)instruction.DU;
        if (kind == GesTransactionVerbKind.Reject)
        {
            storage.Reject((GesTransactionReason)instruction.CU);
            return;
        }

        if (kind is not (GesTransactionVerbKind.SetDefaults or GesTransactionVerbKind.RemoveStore) && RejectsFailureInVerb(storage, kind, instruction)) return;

        if (storage.Routed(FetchStringByPointer(instruction.StringIndex)) is { } routed)
        {
            RecordVerb(storage, routed, kind, instruction);
            return;
        }

        if (StoreOf(storage, instruction.StringIndex) is not { } store) return;
        switch (kind)
        {
            case GesTransactionVerbKind.SetDefaults:
                store.SetDefaults(in Register(instruction.YRegister));
                return;
            case GesTransactionVerbKind.RemoveStore:
                if (!ShadowAll(storage, store, null)) return;
                storage.RemoveAll(store, null);
                return;
            case GesTransactionVerbKind.RemoveEntry:
                if (EntryKey(storage, store, in Register(instruction.YRegister)) is { } key)
                {
                    LoadShadow(storage, store, key);
                    storage.Remove(store, key);
                }

                return;
            case GesTransactionVerbKind.RemoveParts:
                if (Register(instruction.YRegister).ObjectValue is not GesHandle root || root.HasPart || store.Type.Root is not { } rootType ||
                    !string.Equals(root.TypeName, rootType.Name, StringComparison.Ordinal) || !store.Type.TakesId(root))
                {
                    storage.Reject(GesTransactionReason.TypeMismatch);
                    return;
                }

                if (!ShadowAll(storage, store, root)) return;
                storage.RemoveAll(store, root);
                return;
        }

        if (PendingRow(storage, instruction) is not { } pending) return;
        var field = store.OperandField(instruction.CU);
        if (field < 0)
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return;
        }

        ref var slot = ref storage.Field(pending.Row, field);
        var length = slot.Kind == List ? slot.AsList().Length : 0;
        if (slot.Kind is not (List or Nothing))
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return;
        }

        if (kind == GesTransactionVerbKind.Append)
        {
            var value = WrittenValue(instruction.AU);
            // An internal store takes no failure, so one here is that of the cast to the element's type.
            if (Clears(in value, !store.External))
            {
                storage.Reject(GesTransactionReason.TypeMismatch);
                return;
            }

            if (store.External && !GesStatePlaces.CastTemporal(storage, store.StateField(field), 0, GesChangeVerb.Append, ref value)) return;

            if (length >= instruction.BU)
            {
                storage.Reject(GesTransactionReason.IndexOutOfBounds);
                return;
            }

            var grown = new GesValue[length + 1];
            var items = slot.AsList();
            for (var index = 0; index < length; index++) grown[index] = items[index];
            grown[length] = value;
            slot.SetList(grown);
            return;
        }

        if (length == 0)
        {
            storage.Reject(GesTransactionReason.IndexOutOfBounds);
            return;
        }

        var shrunk = new GesValue[length - 1];
        var list = slot.AsList();
        for (var index = 1; index < length; index++) shrunk[index - 1] = list[index];
        slot.SetList(shrunk);
    }

    private void ExecuteTransactionNext(in GesBytecodeInstruction instruction)
    {
        var storage = Storage;
        var store = storage.Store(FetchStringByPointer(instruction.StringIndex));
        var row = storage.Rejected || store is null ? -1 : storage.Next(store, ref _transactionCursor);
        if (row < 0)
        {
            _transactionCursor = 0;
            _transactionRow = -1;
            JumpAddress(instruction.TargetAddress);
            return;
        }

        _transactionRow = row;
        SetValue(instruction.DestinationRegister, store!.RecordOf(storage.Fields(row)));
    }

    private void ExecuteTransactionReplace(in GesBytecodeInstruction instruction)
    {
        var storage = Storage;
        if (storage.Rejected || _transactionRow < 0 || storage.Store(FetchStringByPointer(instruction.StringIndex)) is not { } store) return;
        var fields = storage.Fields(_transactionRow);
        var scratch = storage.Scratch(fields.Length);
        // The written fields hold no failure. What the constructor makes of them may: a computed field's is a plain nothing in a
        // state, and one in place of a written value breaks the field's rule below.
        if (!store.ReadRecord(Register(instruction.YRegister).WithoutFailures(), scratch))
        {
            storage.Reject(GesTransactionReason.FieldRule);
            return;
        }

        // The constructor clamps and recomputes; a field it turns from a value into nothing broke a field rule.
        for (var field = 0; field < fields.Length; field++)
            if (scratch[field].IsNothing && !fields[field].IsNothing)
            {
                storage.Reject(GesTransactionReason.FieldRule);
                return;
            }

        scratch.CopyTo(fields);
    }

    private void ExecuteTransactionCommit(in GesBytecodeInstruction instruction)
    {
        long id;
        if (_transactionReplay != 0)
        {
            id = _transactionReplay;
            _transactionReplay = 0;
        }
        else
        {
            id = Storage.Commit(_handleContext!.RuntimeObserver, this);
            if (Storage.PendingSend is not null) _handleContext.SendChange();
            if (Storage.Events.Count > 0) _handleContext.FireStoreWatchers();
        }

        _transactionCursor = 0;
        _transactionRow = -1;
        _writtenValue = default;
        _handleContext!.RuntimeBudget.EndBlock();
        if ((instruction.InstructionFlags & GesInstructionFlag.WithHandle) == 0) return;
        var handle = new GesValue();
        handle.SetHandle(GesHandle.Create(GesHandleType.TransactionTypeName, GesValue.GesInteger(id)));
        SetValue(instruction.DestinationRegister, handle);
    }

    private void ExecuteMakeHandle(in GesBytecodeInstruction instruction)
    {
        // The log @Transaction is no store, but its entries have handles too.
        var name = FetchStringByPointer(instruction.StringIndex);
        var type = string.Equals(name, GesHandleType.TransactionTypeName, StringComparison.Ordinal) ? GesHandleType.Transaction
            : WithoutHost ? ActiveProgram!.DeclaredHandleType(name) : Storage.Store(name)?.Type;
        var handle = type is null ? null : MakeStoreHandle(type, in Register(instruction.YRegister),
            (instruction.InstructionFlags & GesInstructionFlag.Element) != 0, in Register(instruction.AU));
        if (handle is null)
        {
            if ((instruction.InstructionFlags & GesInstructionFlag.Element) != 0) SetNothing(instruction.DestinationRegister, in Register(instruction.YRegister), in Register(instruction.AU));
            else SetNothing(instruction.DestinationRegister, in Register(instruction.YRegister));
            return;
        }

        var value = new GesValue();
        value.SetHandle(handle);
        SetValue(instruction.DestinationRegister, value);
    }

    private void ExecuteStoreBytes(in GesBytecodeInstruction instruction)
        => SetInteger(instruction.DestinationRegister, Storage.BytesOf(FetchStringByPointer(instruction.StringIndex)));

    private void ExecuteTransactionDefaults(in GesBytecodeInstruction instruction)
    {
        if (Storage.Store(FetchStringByPointer(instruction.StringIndex))?.HasDefaults == true) JumpAddress(instruction.TargetAddress);
    }

    // The handle of an entry of an internal type from its id, or its root and part; null for a key outside the type's range.
    private static GesHandle? MakeStoreHandle(GesHandleType type, in GesValue idOrRoot, bool hasPart, in GesValue part)
    {
        if (type.Root is not { } rootType)
            return type.Id is { } key && KeyValue(key, in idOrRoot) is { } id ? GesHandle.FromWire(type.Name, id, default, default, false) : null;
        if (idOrRoot.ObjectValue is not GesHandle root || root.HasPart || !string.Equals(root.TypeName, rootType.Name, StringComparison.Ordinal)) return null;
        if (!hasPart) return GesHandle.FromWire(type.Name, root.Id, default, default, false);
        return type.Part is { } partKey && KeyValue(partKey, in part) is { } partValue ? GesHandle.FromWire(type.Name, root.Id, default, partValue, true) : null;
    }

    // A key value inside the key's range: an integer between its bounds, or a Text of at most MaxLength UTF-8 bytes.
    private static GesValue? KeyValue(GesHandleKey key, in GesValue value)
    {
        if (key.IsText)
        {
            if (value.Kind != Text) return null;
            return key.MaxLength <= 0 || Encoding.UTF8.GetByteCount(value.AsText()) <= key.MaxLength ? value : null;
        }

        long integer;
        if (value.Kind == Integer && value.Unit == UnitNone) integer = value.IntegerValue;
        else if (value.Kind == Float && value.Unit == UnitNone && Math.Floor(value.FloatValue) == value.FloatValue &&
                 value.FloatValue >= long.MinValue && value.FloatValue < 9.2233720368547758E18)
            integer = (long)value.FloatValue;
        else return null;
        return integer >= key.Minimum && integer <= key.Maximum ? GesValue.GesInteger(integer) : null;
    }

    private static GesInternalStore? StoreOf(GesStorage storage, string typeName)
    {
        var store = storage.Store(typeName);
        if (store is null) storage.Reject(GesTransactionReason.NotOwned);
        else if (store.ReadOnly)
        {
            storage.Reject(GesTransactionReason.ReadOnly);
            return null;
        }

        return store;
    }

    private GesInternalStore? StoreOf(GesStorage storage, ushort typeTextPointer) => StoreOf(storage, FetchStringByPointer(typeTextPointer));

    // The key of an entry of the store from a handle of its type, without version, ref or projection; null rejects.
    private static GesHandle? EntryKey(GesStorage storage, GesInternalStore store, in GesValue value)
    {
        if (value.ObjectValue is not GesHandle handle || !string.Equals(handle.TypeName, store.Type.Name, StringComparison.Ordinal) || !store.Type.TakesId(handle))
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return null;
        }

        return handle.HasVersion || !handle.Ref.IsNothing || handle.Projection.Length > 0 ? handle.WithView(default, "") : handle;
    }

    // The store and pending row of the entry an instruction's object register names, inserted with defaults if missing.
    private (GesInternalStore Store, int Row)? PendingRow(GesStorage storage, in GesBytecodeInstruction instruction)
    {
        if (StoreOf(storage, instruction.StringIndex) is not { } store || EntryKey(storage, store, in Register(instruction.YRegister)) is not { } key) return null;
        LoadShadow(storage, store, key);
        return (store, storage.Upsert(store, key));
    }

    // Loads a writable native source's committed entry into its shadow the first time a block touches it, so the block
    // starts from the state the source reads (specs/HostRuntime.md#sources). An entry the source does not let this
    // host's party see rejects the block, which must not create it again over the hidden state.
    private void LoadShadow(GesStorage storage, GesInternalStore store, GesHandle key)
    {
        if (store.Source is null || storage.HasRow(store, key)) return;
        var state = ResolveHandleState(key);
        if (state.NotVisible)
        {
            storage.Reject(GesTransactionReason.SourceFailed);
            return;
        }

        storage.Shadow(store, key, state.State);
    }

    // Loads every entry of a writable native source, or of one root's parts, before a block removes them; a source that
    // does not list its entries rejects the block.
    private bool ShadowAll(GesStorage storage, GesInternalStore store, GesHandle? root)
    {
        if (store.Source is null) return true;
        if (StoreBinding(store.Type.Name) is not { } binding || GesHandleStates.Handles(binding, root) is not { } handles)
        {
            storage.Reject(GesTransactionReason.SourceFailed);
            return false;
        }

        for (var index = 0; index < handles.Count; index++) LoadShadow(storage, store, handles[index]);
        return true;
    }

    // Records a store verb on a type another host owns as a change request operation (specs/HostRuntime.md#change-requests);
    // the owner checks the state, so the writer rejects only what no request can carry.
    private void RecordStore(GesStorage storage, GesRoutedType routed, in GesBytecodeInstruction instruction, in GesValue value)
    {
        if (RoutedEntry(storage, routed, in Register(instruction.YRegister)) is not { } entry) return;
        var view = RoutedView(routed, in Register(instruction.YRegister));
        var field = instruction.CU;
        if (field == WholeRecord)
        {
            if (value.IsNothing) storage.Reject(GesTransactionReason.TypeMismatch);
            else storage.Record(routed, new GesChangeOperation(GesChangeVerb.Set, routed.Type.Name, entry, default(GesChangePath), value, RoutedBase(storage, routed, entry, in Register(instruction.YRegister), default), view));
            return;
        }

        if (field >= routed.FieldNames.Length)
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return;
        }

        var cast = (instruction.InstructionFlags & GesInstructionFlag.CheckedCast) != 0;
        var written = cast && Register(instruction.DU).IsNothing;
        var index = 0;
        if ((instruction.InstructionFlags & GesInstructionFlag.Element) != 0)
        {
            if (Clears(in value, cast) || written)
            {
                storage.Reject(GesTransactionReason.TypeMismatch);
                return;
            }

            if (RoutedIndex(storage, in Register(instruction.BU)) is not { } element) return;
            index = element;
        }
        else if (value.IsNothing && !written && cast)
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return;
        }

        var path = new GesChangePath(routed.FieldNames[field], index);
        storage.Record(routed, new GesChangeOperation(GesChangeVerb.Set, routed.Type.Name, entry, path, written ? default : value,
            RoutedBase(storage, routed, entry, in Register(instruction.YRegister), path), view));
    }

    private void RecordArithmetic(GesStorage storage, GesRoutedType routed, in GesBytecodeInstruction instruction)
    {
        if (RoutedEntry(storage, routed, in Register(instruction.YRegister)) is not { } entry) return;
        var field = instruction.CU;
        if (field >= routed.FieldNames.Length)
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return;
        }

        var index = 0;
        if ((instruction.InstructionFlags & GesInstructionFlag.Element) != 0)
        {
            if (RoutedIndex(storage, in Register(instruction.BU)) is not { } element) return;
            index = element;
        }

        var verb = (GesTransactionOperator)instruction.DU switch
        {
            GesTransactionOperator.Add => GesChangeVerb.Add,
            GesTransactionOperator.Subtract => GesChangeVerb.Subtract,
            GesTransactionOperator.Scale => GesChangeVerb.Scale,
            GesTransactionOperator.Raise => GesChangeVerb.Raise,
            _ => GesChangeVerb.Lower,
        };
        storage.Record(routed, new GesChangeOperation(verb, routed.Type.Name, entry, new GesChangePath(routed.FieldNames[field], index), Register(instruction.AU), null,
            RoutedView(routed, in Register(instruction.YRegister))));
    }

    private void RecordVerb(GesStorage storage, GesRoutedType routed, GesTransactionVerbKind kind, in GesBytecodeInstruction instruction)
    {
        var name = routed.Type.Name;
        switch (kind)
        {
            case GesTransactionVerbKind.SetDefaults:
                // The owner's defaults apply; the writer keeps none.
                return;
            case GesTransactionVerbKind.RemoveStore:
                storage.Record(routed, new GesChangeOperation(GesChangeVerb.RemoveAll, name, null, default(GesChangePath), default, null, ""));
                return;
            case GesTransactionVerbKind.RemoveEntry:
                if (RoutedEntry(storage, routed, in Register(instruction.YRegister)) is { } key)
                {
                    var keyView = RoutedView(routed, in Register(instruction.YRegister));
                    storage.Record(routed, new GesChangeOperation(GesChangeVerb.Remove, name, key, default(GesChangePath), default, RoutedBase(storage, routed, key, in Register(instruction.YRegister), default), keyView));
                }

                return;
            case GesTransactionVerbKind.RemoveParts:
                if (Register(instruction.YRegister).ObjectValue is not GesHandle root || root.HasPart || routed.Type.Root is not { } rootType ||
                    !string.Equals(root.TypeName, rootType.Name, StringComparison.Ordinal) || !routed.Type.TakesId(root))
                {
                    storage.Reject(GesTransactionReason.TypeMismatch);
                    return;
                }

                storage.Record(routed, new GesChangeOperation(GesChangeVerb.RemoveAll, name, root.HasVersion || !root.Ref.IsNothing || root.Projection.Length > 0 ? root.WithView(default, "") : root, default(GesChangePath), default, null, ""));
                return;
        }

        if (RoutedEntry(storage, routed, in Register(instruction.YRegister)) is not { } entry) return;
        var field = instruction.CU;
        if (field >= routed.FieldNames.Length)
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return;
        }

        var view = RoutedView(routed, in Register(instruction.YRegister));
        var path = new GesChangePath(routed.FieldNames[field]);
        if (kind == GesTransactionVerbKind.Append)
        {
            ref readonly var value = ref WrittenValue(instruction.AU);
            if (value.Clears) storage.Reject(GesTransactionReason.TypeMismatch);
            else storage.Record(routed, new GesChangeOperation(GesChangeVerb.Append, name, entry, path, value, null, view));
            return;
        }

        storage.Record(routed, new GesChangeOperation(GesChangeVerb.RemoveFirst, name, entry, path, default,
            RoutedBase(storage, routed, entry, in Register(instruction.YRegister), path), view));
    }

    // The base an operation on a `conflicts keep` or `without overwrite` type carries (specs/HostRuntime.md#change-bases): the value the running
    // invocation read of the entry, field or element, or absent when it read the entry as missing. None in an overwrite
    // block, for a path an earlier operation of the block replaced, or without a visible read of the entry. Through a projected
    // handle the base comes from the state read through it, which proves no absence and holds no whole entry; with a single
    // view the full state the invocation read serves it too.
    private GesChangeBase? RoutedBase(GesStorage storage, GesRoutedType routed, GesHandle entry, in GesValue target, in GesChangePath path)
    {
        if ((routed.Type.Conflicts != GesConflictPolicy.Keep && !routed.Type.ForbidsOverwrite) || storage.Overwrite || storage.Replaced(routed.Type.Name, entry, path)) return null;
        var projection = target.ObjectValue is GesHandle handle ? handle.Projection : "";
        var views = projection.Length > 0 && GameEventScriptHost.HasViews(routed);
        if (!views && _handleStates is not null && _handleStates.TryGetValue(entry, out var read))
        {
            if (read.NotVisible) return null;
            return read.State.IsNothing ? GesChangeBase.Absent : GesSchemaValues.ChangeBase(routed.Type, read.State, path);
        }

        return projection.Length > 0 && !path.IsEntry ? RoutedViewBase(routed, entry, projection, path) : null;
    }

    // The base of a place of the state that a projection shows, from the projected state the invocation read. A field the view
    // takes from inside a record proves nothing when it is absent: the record itself may be missing.
    private GesChangeBase? RoutedViewBase(GesRoutedType routed, GesHandle entry, string view, in GesChangePath path)
    {
        if (_handleStates is null || routed.Type.FindProjection(view) is not { } projection || !_handleStates.TryGetValue(entry.WithView(default, view), out var read)) return null;
        var taken = projection.Declaration.Taking(routed.Type.Resolved.State!, path, out var steps);
        if (taken < 0 || read.State.AsMap() is not { } fields) return null;
        // A field the view names as the state does is read with its siblings, as in the full state.
        var name = projection.Declaration.Fields[taken].Name;
        if (steps == 1 && string.Equals(name, path.Name, StringComparison.Ordinal)) return GesSchemaValues.ChangeBase(routed.Type, read.State, path);
        if (fields.Get(name) is not { } value) return steps > 1 ? null : GesSchemaValues.ChangeBase(routed.Type, GesValue.GesMap(new GesValueMap([], [])), path);
        for (var step = steps - 1; step >= 0; step--) value = GesValue.GesMap(new GesValueMap([path.Step(step).Name], [value]));
        return GesSchemaValues.ChangeBase(routed.Type, value, path);
    }

    // The view a change through a handle names (specs/HostRuntime.md#several-views): its projection on a type whose owner shares
    // several, otherwise none.
    private static string RoutedView(GesRoutedType routed, in GesValue value)
        => value.ObjectValue is GesHandle { Projection.Length: > 0 } handle && GameEventScriptHost.HasViews(routed) ? handle.Projection : "";

    // The entry of a routed type from a handle of it, without version, ref or projection; null rejects.
    private static GesHandle? RoutedEntry(GesStorage storage, GesRoutedType routed, in GesValue value)
    {
        if (value.ObjectValue is not GesHandle handle || !string.Equals(handle.TypeName, routed.Type.Name, StringComparison.Ordinal) || !routed.Type.TakesId(handle))
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return null;
        }

        return handle.HasVersion || !handle.Ref.IsNothing || handle.Projection.Length > 0 ? handle.WithView(default, "") : handle;
    }

    // A one-based list element position for a routed operation; the owner checks it against the list.
    private static int? RoutedIndex(GesStorage storage, in GesValue index)
    {
        if (index.Kind != Integer || index.Unit != UnitNone)
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return null;
        }

        if (index.IntegerValue < 1 || index.IntegerValue > int.MaxValue)
        {
            storage.Reject(GesTransactionReason.IndexOutOfBounds);
            return null;
        }

        return (int)index.IntegerValue;
    }

    // The index of a list element inside the list's bounds; anything else rejects the block.
    internal static int? ElementIndex(GesStorage storage, in GesValue list, in GesValue index)
    {
        if (list.Kind != List)
        {
            storage.Reject(list.Kind == Nothing ? GesTransactionReason.IndexOutOfBounds : GesTransactionReason.TypeMismatch);
            return null;
        }

        if (index.Kind != Integer || index.Unit != UnitNone)
        {
            storage.Reject(GesTransactionReason.TypeMismatch);
            return null;
        }

        // Positions are 1-based, as in reads.
        var length = list.AsList().Length;
        if (index.IntegerValue < 1 || index.IntegerValue > length)
        {
            storage.Reject(GesTransactionReason.IndexOutOfBounds);
            return null;
        }

        return (int)index.IntegerValue - 1;
    }

    internal static GesValue[] CopyList(in GesValue list)
    {
        var items = list.AsList();
        var copy = new GesValue[items.Length];
        for (var index = 0; index < copy.Length; index++) copy[index] = items[index];
        return copy;
    }

    internal enum ArithmeticStatus : byte
    {
        Changed,
        Mismatch,
        NotANumber,
    }

    // Applies an arithmetic verb to one number: units must agree (a scale factor is unitless or a percentage), a
    // percentage adds to a quantity by its own magnitude, and a result that is not a number leaves the target as it is.
    internal static ArithmeticStatus Combine(GesTransactionOperator op, ref GesValue target, in GesValue operand)
    {
        if (target.IsTemporalValue) return CombineTemporal(op, ref target, in operand);
        if (target.Kind is not (Integer or Float or Percentage) || operand.Kind is not (Integer or Float or Percentage)) return ArithmeticStatus.Mismatch;
        var result = new GesValue();
        switch (op)
        {
            case GesTransactionOperator.Add or GesTransactionOperator.Subtract:
            {
                var sign = op == GesTransactionOperator.Add ? 1d : -1d;
                if (target.Kind == Percentage)
                {
                    if (operand.Kind != Percentage) return ArithmeticStatus.Mismatch;
                    result.SetPercentage(target.FloatValue + (sign * operand.FloatValue));
                }
                else if (operand.Kind == Percentage)
                {
                    if (!target.Unit.AcceptsPercentage()) return ArithmeticStatus.Mismatch;
                    result.SetFloat(target.AsNumeric + (sign * target.AsNumeric * operand.FloatValue), target.Unit);
                }
                else if (target.Unit != operand.Unit) return ArithmeticStatus.Mismatch;
                else if (target.Kind == Integer && operand.Kind == Integer)
                {
                    var exact = op == GesTransactionOperator.Add
                        ? GesNumber.AddExact(target.IntegerValue, operand.IntegerValue)
                        : GesNumber.SubtractExact(target.IntegerValue, operand.IntegerValue);
                    if (exact is { } integer) result.SetInteger(integer, target.Unit);
                    else result.SetFloat(target.AsNumeric + (sign * operand.AsNumeric), target.Unit);
                }
                else result.SetFloat(target.AsNumeric + (sign * operand.AsNumeric), target.Unit);

                break;
            }
            case GesTransactionOperator.Scale:
            {
                if (operand.Kind != Percentage && operand.Unit != UnitNone) return ArithmeticStatus.Mismatch;
                if (target.Kind == Percentage) result.SetPercentage(target.FloatValue * operand.AsNumeric);
                else if (target.Kind == Integer && operand.Kind == Integer && GesNumber.MultiplyExact(target.IntegerValue, operand.IntegerValue) is { } product)
                    result.SetInteger(product, target.Unit);
                else result.SetFloat(target.AsNumeric * operand.AsNumeric, target.Unit);
                break;
            }
            default:
            {
                if ((target.Kind == Percentage) != (operand.Kind == Percentage) || target.Unit != operand.Unit) return ArithmeticStatus.Mismatch;
                var raise = op == GesTransactionOperator.Raise;
                var take = raise ? operand.AsNumeric > target.AsNumeric : operand.AsNumeric < target.AsNumeric;
                result = take ? operand : target;
                break;
            }
        }

        if (result.IsNothing) return ArithmeticStatus.NotANumber;
        target = result;
        return ArithmeticStatus.Changed;
    }

    // Applies an arithmetic verb to a date or time value (specs/Language.md#transactions): `add` and `subtract` take a Duration or a
    // seconds Quantity as `target ± operand` does, `raise` and `lower` the later or earlier of two values of the type that compare,
    // and `scale` none. A result that is no value of the type is a mismatch.
    private static ArithmeticStatus CombineTemporal(GesTransactionOperator op, ref GesValue target, in GesValue operand)
    {
        GesValue result;
        switch (op)
        {
            case GesTransactionOperator.Add or GesTransactionOperator.Subtract:
                if (!GesTemporalOperations.ReadDuration(in operand, out _, out _, out _)) return ArithmeticStatus.Mismatch;
                result = op == GesTransactionOperator.Add ? GesTemporalOperations.Add(in target, in operand) : GesTemporalOperations.Subtract(in target, in operand);
                break;
            case GesTransactionOperator.Raise or GesTransactionOperator.Lower:
                if (GesTemporalOperations.Compare(in target, in operand) is not { } order) return ArithmeticStatus.Mismatch;
                result = (op == GesTransactionOperator.Raise ? order < 0 : order > 0) ? operand : target;
                break;
            default:
                return ArithmeticStatus.Mismatch;
        }

        if (result.Kind != target.Kind) return ArithmeticStatus.Mismatch;
        target = result;
        return ArithmeticStatus.Changed;
    }
}
