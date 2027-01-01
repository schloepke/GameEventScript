// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

// The transaction opcodes (specs/Bytecode.md#transactions); each names its internal store by the bare type name in StringIndex.
internal sealed partial class GesBinaryBuilder
{
    // The field immediate of a TransactionStore that writes a whole entry.
    internal const ushort WholeRecordField = 0xFFFF;

    public GesBinaryBuilder TransactionBegin(bool overwrite)
        => AddOpcode(GesBytecodeOpCode.TransactionBegin, flags: overwrite ? GesInstructionFlag.Overwrite : GesInstructionFlag.None);

    // A keyed begin reads the key from a register and, on a repeat of a live key, continues at the block's commit.
    public GesBinaryBuilder TransactionBegin(bool overwrite, GesRegisterRef key, GesLabelRef commit)
        => AddOpcode(GesBytecodeOpCode.TransactionBegin, flags: GesInstructionFlag.Keyed | (overwrite ? GesInstructionFlag.Overwrite : GesInstructionFlag.None),
            x: GesOperand.Register(key), y: GesOperand.Label(commit));

    public GesBinaryBuilder TransactionDefaults(string store, GesLabelRef skip)
        => AddOpcode(GesBytecodeOpCode.TransactionDefaults, x: GesOperand.Text(store), y: GesOperand.Label(skip));

    public GesBinaryBuilder TransactionSetDefaults(string store, GesRegisterRef record)
        => TransactionVerb(GesTransactionVerbKind.SetDefaults, store, GesOperand.Register(record));

    public GesBinaryBuilder TransactionStore(string store, GesRegisterRef target, GesRegisterRef value, ushort field, GesRegisterRef? element, GesRegisterRef? uncast)
    {
        var flags = (element.HasValue ? GesInstructionFlag.Element : GesInstructionFlag.None) | (uncast.HasValue ? GesInstructionFlag.CheckedCast : GesInstructionFlag.None);
        return AddOpcode(GesBytecodeOpCode.TransactionStore, flags: flags, x: GesOperand.Text(store), y: GesOperand.Register(target), a: GesOperand.Register(value),
            b: element is { } index ? GesOperand.Register(index) : default, c: GesOperand.U16(field), d: uncast is { } before ? GesOperand.Register(before) : default);
    }

    public GesBinaryBuilder TransactionArithmetic(GesTransactionOperator op, string store, GesRegisterRef target, GesRegisterRef value, ushort field, GesRegisterRef? element)
        => AddOpcode(GesBytecodeOpCode.TransactionArithmetic, flags: element.HasValue ? GesInstructionFlag.Element : GesInstructionFlag.None, x: GesOperand.Text(store),
            y: GesOperand.Register(target), a: GesOperand.Register(value), b: element is { } index ? GesOperand.Register(index) : default, c: GesOperand.U16(field), d: GesOperand.U16((ushort)op));

    public GesBinaryBuilder TransactionAppend(string store, GesRegisterRef target, GesRegisterRef value, ushort field, ushort bound)
        => AddOpcode(GesBytecodeOpCode.TransactionVerb, x: GesOperand.Text(store), y: GesOperand.Register(target), a: GesOperand.Register(value), b: GesOperand.U16(bound),
            c: GesOperand.U16(field), d: GesOperand.U16((ushort)GesTransactionVerbKind.Append));

    public GesBinaryBuilder TransactionRemoveFirst(string store, GesRegisterRef target, ushort field)
        => AddOpcode(GesBytecodeOpCode.TransactionVerb, x: GesOperand.Text(store), y: GesOperand.Register(target), c: GesOperand.U16(field),
            d: GesOperand.U16((ushort)GesTransactionVerbKind.RemoveFirst));

    // A verb at a nested path, with `[]` for each index and the registers that hold them; RemoveFirst takes no value. A checked
    // cast has the uncast value behind the indexes.
    public GesBinaryBuilder TransactionPath(GesChangeVerb verb, string store, GesRegisterRef target, GesRegisterRef? value, string path, IReadOnlyList<GesRegisterRef> indexes, bool checkedCast = false)
        => AddOpcode(GesBytecodeOpCode.TransactionPath, flags: checkedCast ? GesInstructionFlag.CheckedCast : GesInstructionFlag.None, x: GesOperand.Text(store), y: GesOperand.Register(target), a: value is { } operand ? GesOperand.Register(operand) : default,
            b: GesOperand.RegisterList(indexes), c: GesOperand.Text(path), d: GesOperand.U16((ushort)verb));

    // Continues at the label when the internal store knows the default records of the path.
    public GesBinaryBuilder TransactionPathDefaults(string store, string path, GesLabelRef skip)
        => AddOpcode(GesBytecodeOpCode.TransactionPath, x: GesOperand.Text(store), y: GesOperand.Label(skip), c: GesOperand.Text(path), d: GesOperand.U16(GesPathVerb.Defaults));

    // Records the default records of a path from the outside in and the bound of the List at its end, or 0.
    public GesBinaryBuilder TransactionSetPathDefaults(string store, string path, IReadOnlyList<GesRegisterRef> records, ushort bound)
        => AddOpcode(GesBytecodeOpCode.TransactionPath, x: GesOperand.Text(store), a: GesOperand.U16(bound), b: GesOperand.RegisterList(records), c: GesOperand.Text(path),
            d: GesOperand.U16(GesPathVerb.SetDefaults));

    // Removes one entry, every part of a root, or with no target every entry of the store.
    public GesBinaryBuilder TransactionRemove(GesTransactionVerbKind kind, string store, GesRegisterRef? target)
        => TransactionVerb(kind, store, target is { } handle ? GesOperand.Register(handle) : default);

    public GesBinaryBuilder TransactionNext(GesRegisterRef destination, string store, GesLabelRef exhausted)
        => AddOpcode(GesBytecodeOpCode.TransactionNext, dst: GesOperand.Register(destination), x: GesOperand.Text(store), y: GesOperand.Label(exhausted));

    public GesBinaryBuilder TransactionReplace(string store, GesRegisterRef record)
        => AddOpcode(GesBytecodeOpCode.TransactionReplace, x: GesOperand.Text(store), y: GesOperand.Register(record));

    public GesBinaryBuilder TransactionCommit(GesRegisterRef? handle)
        => handle is { } destination
            ? AddOpcode(GesBytecodeOpCode.TransactionCommit, flags: GesInstructionFlag.WithHandle, dst: GesOperand.Register(destination))
            : AddOpcode(GesBytecodeOpCode.TransactionCommit);

    public GesBinaryBuilder MakeHandle(GesRegisterRef destination, string store, GesRegisterRef key, GesRegisterRef? part)
        => AddOpcode(GesBytecodeOpCode.MakeHandle, flags: part.HasValue ? GesInstructionFlag.Element : GesInstructionFlag.None, dst: GesOperand.Register(destination),
            x: GesOperand.Text(store), y: GesOperand.Register(key), a: part is { } partKey ? GesOperand.Register(partKey) : default);

    public GesBinaryBuilder StoreBytes(GesRegisterRef destination, string store)
        => AddOpcode(GesBytecodeOpCode.StoreBytes, dst: GesOperand.Register(destination), x: GesOperand.Text(store));

    public GesBinaryBuilder TransactionReject(GesTransactionReason reason)
        => AddOpcode(GesBytecodeOpCode.TransactionVerb, c: GesOperand.U16((ushort)reason), d: GesOperand.U16((ushort)GesTransactionVerbKind.Reject));

    private GesBinaryBuilder TransactionVerb(GesTransactionVerbKind kind, string store, GesOperand target)
        => AddOpcode(GesBytecodeOpCode.TransactionVerb, x: GesOperand.Text(store), y: target, d: GesOperand.U16((ushort)kind));
}
