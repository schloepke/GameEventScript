// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Compiler;

// A record a block writes into and, by field in first-write order, the records inside it that verbs at nested paths write.
// A field's record is one for every element of its List.
internal sealed record GesWrittenRecord(GesTypeDefinitionNode Definition)
{
    internal List<(string Field, bool InList, GesWrittenRecord Record)> Inner { get; } = [];

    internal GesWrittenRecord Into(in GesVerbStep step)
    {
        foreach (var (field, _, record) in Inner)
            if (string.Equals(field, step.Field, StringComparison.Ordinal)) return record;
        var added = new GesWrittenRecord(step.Record);
        Inner.Add((step.Field, step.InList, added));
        return added;
    }
}

// Lowering of transaction blocks, their verbs and `@X(key)` (specs/Language.md#transactions, specs/Bytecode.md#transactions).
internal static partial class GesCompiler
{
    private sealed partial class BinaryCompiler
    {
        // The stores the running block writes, in first-write order, for its normalization loops.
        private List<(GesHandleType Type, GesWrittenRecord Record)>? _transactionWrites;

        private void EmitTransaction(GesTransactionStatementNode transaction, LoweringContext context)
        {
            var outer = _transactionWrites;
            var writes = _transactionWrites = [];
            GesLabelRef? commit = null;
            if (transaction.Key is { } keyExpression)
            {
                // The key is evaluated once, before the block begins, on the state before it.
                var key = EmitExpressionForRead(keyExpression, context, new ExpressionState(context.RegisterCount));
                commit = _builder.AddLabel("transaction_commit");
                _builder.TransactionBegin(transaction.Overwrite, key, commit.Value);
            }
            else _builder.TransactionBegin(transaction.Overwrite);
            EmitStatements(transaction.Statements, context.CreateChild());
            foreach (var (type, record) in writes)
                if (type.IsInternal && NeedsNormalization(record)) EmitNormalization(type.Name, record, context);
            _transactionWrites = outer;
            GesRegisterRef? handle = null;
            if (transaction.Binding is { } binding)
            {
                handle = context.Declare(binding);
                context.DeclareType(binding, "@" + GesHandleType.TransactionTypeName);
            }

            if (commit is { } label) _builder.MarkLabel(label);
            _builder.TransactionCommit(handle);
        }

        // A record whose constructor clamps, computes or bounds a field passes every written entry through it before the
        // commit, so that the store holds only what the constructor could have built.
        private static bool NeedsNormalization(GesWrittenRecord record)
        {
            foreach (var field in record.Definition.Fields)
                if (HasRule(field)) return true;
            foreach (var (_, _, inner) in record.Inner)
                if (NeedsNormalization(inner)) return true;
            return false;
        }

        private static bool HasRule(GesTypeFieldDefinitionNode field)
            => field.ComputedExpression is not null || field.IsTypedList || (field.MinimumExpression is not null && field.MaximumExpression is not null);

        private void EmitNormalization(string store, GesWrittenRecord write, LoweringContext context)
        {
            var loop = _builder.AddLabel("transaction_normalize");
            var end = _builder.AddLabel("transaction_normalized");
            var row = context.AddTemporary();
            var record = context.AddTemporary();
            _builder.MarkLabel(loop);
            _builder.TransactionNext(row, store, end);
            var fields = new List<GesRegisterRef>();
            foreach (var field in write.Definition.Fields)
            {
                if (!field.IsConstructorParameter) continue;
                var value = context.AddTemporary();
                _builder.MemberAccess(value, field.Name, row);
                fields.Add(value);
                EmitInnerNormalization(write, field, value, context);
            }

            foreach (var value in fields) _builder.StageRegister(value);
            _builder.CreateRecord(record, ResolveRecordConstructor(write.Definition));
            _builder.TransactionReplace(store, record);
            _builder.Jump(loop);
            _builder.MarkLabel(end);
        }

        // Replaces what a field of a written record holds by what the constructors of the written records inside it make of it.
        private void EmitInnerNormalization(GesWrittenRecord outer, GesTypeFieldDefinitionNode field, GesRegisterRef value, LoweringContext context)
        {
            foreach (var (name, inList, inner) in outer.Inner)
            {
                if (!string.Equals(name, field.Name, StringComparison.Ordinal) || !NeedsNormalization(inner)) continue;
                if (!inList)
                {
                    EmitRecordNormalization(inner, value, context);
                    return;
                }

                var iterator = context.AddTemporary();
                var builder = context.AddTemporary();
                var item = context.AddTemporary();
                var next = _builder.AddLabel("transaction_element");
                var end = _builder.AddLabel("transaction_elements");
                var absent = _builder.AddLabel("transaction_no_elements");
                _builder.IteratorCreateOrJump(iterator, value, absent);
                _builder.ListBuilderCreate(builder);
                _builder.MarkLabel(next);
                _builder.IteratorNext(item, iterator, end);
                EmitRecordNormalization(inner, item, context);
                _builder.ListBuilderAdd(builder, item);
                _builder.Jump(next);
                _builder.MarkLabel(end);
                _builder.IteratorClose(iterator);
                _builder.ListBuilderFinish(value, builder);
                _builder.MarkLabel(absent);
                return;
            }
        }

        // Passes a record inside an entry through its constructor, the records inside it first. TransactionReplace checks the
        // entry's own fields; here a field with a rule that had a value and has none now rejects the block.
        private void EmitRecordNormalization(GesWrittenRecord write, GesRegisterRef value, LoweringContext context)
        {
            var kept = _builder.AddLabel("transaction_kept");
            _builder.JumpIfNothing(value, kept);
            var fields = new List<GesRegisterRef>();
            foreach (var field in write.Definition.Fields)
            {
                var before = context.AddTemporary();
                _builder.MemberAccess(before, field.Name, value);
                fields.Add(before);
                if (field.IsConstructorParameter) EmitInnerNormalization(write, field, before, context);
            }

            for (var index = 0; index < fields.Count; index++)
                if (write.Definition.Fields[index].IsConstructorParameter) _builder.StageRegister(fields[index]);
            _builder.CreateRecord(value, ResolveRecordConstructor(write.Definition));
            GesLabelRef? broken = null;
            for (var index = 0; index < fields.Count; index++)
            {
                var field = write.Definition.Fields[index];
                if (!HasRule(field)) continue;
                broken ??= _builder.AddLabel("transaction_rule");
                var absent = _builder.AddLabel("transaction_absent");
                var after = context.AddTemporary();
                _builder.JumpIfNothing(fields[index], absent);
                _builder.MemberAccess(after, field.Name, value);
                _builder.JumpIfNothing(after, broken.Value);
                _builder.MarkLabel(absent);
            }

            if (broken is { } label)
            {
                _builder.Jump(kept);
                _builder.MarkLabel(label);
                _builder.TransactionReject(GesTransactionReason.FieldRule);
            }

            _builder.MarkLabel(kept);
        }

        // Before the first verb that may create an entry, the store learns its fields from the constructor without arguments.
        private void EmitDefaults(GesVerbTarget target, LoweringContext context)
        {
            var store = target.Type.Name;
            var skip = _builder.AddLabel("transaction_defaults");
            _builder.TransactionDefaults(store, skip);
            foreach (var field in target.Record.Fields)
                if (field.IsConstructorParameter) _builder.StageNothing();
            var record = context.AddTemporary();
            _builder.CreateRecord(record, ResolveRecordConstructor(target.Record));
            _builder.TransactionSetDefaults(store, record);
            _builder.MarkLabel(skip);
        }

        // Before a verb at a nested path, the store learns the records the path goes through from their constructors without
        // arguments, which an absent one is made from, and the bound of the List at its end. A store that knows them also knows
        // its fields.
        private void EmitPathDefaults(GesVerbTarget target, LoweringContext context)
        {
            var store = target.Type.Name;
            var skip = _builder.AddLabel("transaction_path_defaults");
            _builder.TransactionPathDefaults(store, target.Path!, skip);
            EmitDefaults(target, context);
            var records = new GesRegisterRef[target.Steps!.Count];
            for (var index = 0; index < records.Length; index++)
            {
                var definition = target.Steps[index].Record;
                foreach (var field in definition.Fields)
                    if (field.IsConstructorParameter) _builder.StageNothing();
                records[index] = context.AddTemporary();
                _builder.CreateRecord(records[index], ResolveRecordConstructor(definition));
            }

            _builder.TransactionSetPathDefaults(store, target.Path!, records, ToListBound(target.Field!));
            _builder.MarkLabel(skip);
        }

        // The operand word that carries the bound of a List; a List without a bound has none.
        private ushort ToListBound(GesTypeFieldDefinitionNode field)
            => field.ListBound > ushort.MaxValue
                ? throw CompileFailure(GesDiagnosticCodes.CompileNumericLimitExceeded, $"The List '{field.Name}' is bounded to {field.ListBound} elements, but a verb reaches only Lists of at most {ushort.MaxValue}.", field.Name)
                : (ushort)Math.Max(field.ListBound, 0);

        // The operand word that names a field; 0xFFFF names the whole entry.
        private ushort ToFieldIndex(int index)
            => index >= GesBinaryBuilder.WholeRecordField
                ? throw CompileFailure(GesDiagnosticCodes.CompileNumericLimitExceeded, $"A verb reaches only the first {ushort.MaxValue} fields of a record.")
                : (ushort)index;

        private void EmitVerb(GesVerbStatementNode verb, LoweringContext context)
        {
            if (_transactionWrites is null) throw CompileFailure(GesDiagnosticCodes.CompileUnsupportedConstruct, "GameEventScript store verbs belong in a transaction block.");
            var target = GesVerbPaths.Resolve(verb.Path, context.TypeOf, module.HandleTypes, module.TypeDefinitions, out var error)
                ?? throw CompileFailure(GesDiagnosticCodes.CompileUnsupportedConstruct, error ?? "GameEventScript could not resolve the verb path.");
            var store = target.Type.Name;
            // The verb alone may name the type, as in `remove @Invoice(account)`.
            NameHandleType(store);
            var state = new ExpressionState(context.RegisterCount);
            if (verb.Verb == GesVerbKind.Remove)
            {
                switch (target.Kind)
                {
                    case GesVerbTargetKind.Store:
                        _builder.TransactionRemove(GesTransactionVerbKind.RemoveStore, store, null);
                        return;
                    case GesVerbTargetKind.Parts:
                        _builder.TransactionRemove(GesTransactionVerbKind.RemoveParts, store, EmitExpressionForRead(((GesStoreExpressionNode)target.Handle!).Root!, context, state));
                        return;
                    default:
                        _builder.TransactionRemove(GesTransactionVerbKind.RemoveEntry, store, EmitExpressionForRead(target.Handle!, context, state));
                        return;
                }
            }

            // An external store applies its schema's defaults and rules itself when the block commits.
            var external = !target.Type.IsInternal;
            NoteWrite(target);
            if (target.Steps is not null) EmitPathDefaults(target, context);
            else if (!external) EmitDefaults(target, context);
            var handle = EmitExpressionForRead(target.Handle!, context, state);
            if (target.Path is not null)
            {
                EmitPathVerb(verb, target, handle, context, state);
                return;
            }

            var field = target.Field;
            var fieldIndex = target.FieldIndex < 0 ? GesBinaryBuilder.WholeRecordField : ToFieldIndex(target.FieldIndex);
            GesRegisterRef? element = target.Index is { } index ? EmitExpressionForRead(index, context, state) : null;
            switch (verb.Verb)
            {
                case GesVerbKind.Set:
                {
                    var value = EmitExpressionForRead(verb.Value!, context, state);
                    var typeName = field is null ? null : element.HasValue ? field.ElementTypeName : field.IsTypedList ? null : field.TypeName;
                    if (typeName is null || external)
                    {
                        _builder.TransactionStore(store, handle, value, fieldIndex, element, null);
                        return;
                    }

                    var cast = context.AddTemporary();
                    EmitCastInto(cast, value, typeName, context);
                    _builder.TransactionStore(store, handle, cast, fieldIndex, element, value);
                    return;
                }
                case GesVerbKind.Append:
                {
                    var value = EmitExpressionForRead(verb.Value!, context, state);
                    var cast = value;
                    if (!external)
                    {
                        cast = context.AddTemporary();
                        EmitCastInto(cast, value, field!.ElementTypeName, context);
                    }

                    var bound = field!.ListBound > 0 ? ToListBound(field) : ushort.MaxValue;
                    _builder.TransactionAppend(store, handle, cast, fieldIndex, bound);
                    return;
                }
                case GesVerbKind.RemoveFirst:
                    _builder.TransactionRemoveFirst(store, handle, fieldIndex);
                    return;
                default:
                {
                    var value = EmitExpressionForRead(verb.Value!, context, state);
                    _builder.TransactionArithmetic(verb.Verb switch
                    {
                        GesVerbKind.Add => GesTransactionOperator.Add,
                        GesVerbKind.Subtract => GesTransactionOperator.Subtract,
                        GesVerbKind.Scale => GesTransactionOperator.Scale,
                        GesVerbKind.Raise => GesTransactionOperator.Raise,
                        _ => GesTransactionOperator.Lower,
                    }, store, handle, value, fieldIndex, element);
                    return;
                }
            }
        }

        // A verb at a place inside a field: the indexes from left to right, then the value. The host checks and converts it for an
        // external type; in an internal store a value that `set` or `append` writes is cast to the type of its place here.
        private void EmitPathVerb(GesVerbStatementNode verb, GesVerbTarget target, GesRegisterRef handle, LoweringContext context, ExpressionState state)
        {
            var indexes = new List<GesRegisterRef>(target.Indexes!.Count);
            foreach (var index in target.Indexes) indexes.Add(EmitExpressionForRead(index, context, state));
            GesRegisterRef? value = verb.Value is null ? null : EmitExpressionForRead(verb.Value, context, state);
            var typeName = target.Steps is null || verb.Verb is not (GesVerbKind.Set or GesVerbKind.Append) ? null
                : target.Field!.IsTypedList ? target.Index is null && verb.Verb == GesVerbKind.Set ? null : target.Field.ElementTypeName
                : target.Field.TypeName;
            var checkedCast = typeName is not null && verb.Verb == GesVerbKind.Set;
            if (typeName is not null)
            {
                var cast = context.AddTemporary();
                EmitCastInto(cast, value!.Value, typeName, context);
                if (checkedCast) indexes.Add(value.Value);
                value = cast;
            }

            _builder.TransactionPath(verb.Verb switch
            {
                GesVerbKind.Set => GesChangeVerb.Set,
                GesVerbKind.Add => GesChangeVerb.Add,
                GesVerbKind.Subtract => GesChangeVerb.Subtract,
                GesVerbKind.Scale => GesChangeVerb.Scale,
                GesVerbKind.Raise => GesChangeVerb.Raise,
                GesVerbKind.Lower => GesChangeVerb.Lower,
                GesVerbKind.Append => GesChangeVerb.Append,
                _ => GesChangeVerb.RemoveFirst,
            }, target.Type.Name, handle, value, target.Path!, indexes, checkedCast);
        }

        private void NoteWrite(GesVerbTarget target)
        {
            GesWrittenRecord? written = null;
            foreach (var (type, record) in _transactionWrites!)
                if (ReferenceEquals(type, target.Type)) written = record;
            if (written is null) _transactionWrites.Add((target.Type, written = new GesWrittenRecord(target.Record)));
            if (target.Steps is null) return;
            foreach (var step in target.Steps) written = written.Into(step);
        }

        // `@X(key)` and `@X(root, part)` make the handle of one entry; a key outside the type's range gives nothing.
        private void EmitStoreHandleInto(GesStoreExpressionNode store, GesRegisterRef destination, LoweringContext context, ExpressionState state)
        {
            var name = store.TypeName.Substring(1);
            if (!module.HandleTypes.TryGetValue(name, out var type) || !type.IsInternal || store.Root is null)
                throw CompileFailure(GesDiagnosticCodes.CompileUnsupportedConstruct, $"GameEventScript binary compiler cannot make a handle of '{store.TypeName}'.");
            if (type.Root is { IsInternal: false } root) NameHandleType(root.Name);
            var key = EmitExpressionForRead(store.Root, context, state);
            GesRegisterRef? part = store.Part is null ? null : EmitExpressionForRead(store.Part, context, state);
            _builder.MakeHandle(destination, name, key, part);
        }
    }
}
