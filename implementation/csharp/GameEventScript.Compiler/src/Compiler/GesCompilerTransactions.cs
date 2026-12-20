// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Compiler;

// Lowering of transaction blocks, their verbs and `@X(key)` (specs/Language.md#transactions, specs/Bytecode.md#transactions).
internal static partial class GesCompiler
{
    private sealed partial class BinaryCompiler
    {
        // The stores the running block writes, in first-write order, for its normalization loops.
        private List<GesVerbTarget>? _transactionWrites;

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
            foreach (var write in writes)
                if (write.Type.IsInternal && NeedsNormalization(write.Record)) EmitNormalization(write, context);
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
        private static bool NeedsNormalization(GesTypeDefinitionNode record)
        {
            foreach (var field in record.Fields)
                if (field.ComputedExpression is not null || field.IsTypedList || (field.MinimumExpression is not null && field.MaximumExpression is not null)) return true;
            return false;
        }

        private void EmitNormalization(GesVerbTarget write, LoweringContext context)
        {
            var store = write.Type.Name;
            var loop = _builder.AddLabel("transaction_normalize");
            var end = _builder.AddLabel("transaction_normalized");
            var row = context.AddTemporary();
            var record = context.AddTemporary();
            _builder.MarkLabel(loop);
            _builder.TransactionNext(row, store, end);
            var fields = new List<GesRegisterRef>();
            foreach (var field in write.Record.Fields)
            {
                if (!field.IsConstructorParameter) continue;
                var value = context.AddTemporary();
                _builder.MemberAccess(value, field.Name, row);
                fields.Add(value);
            }

            foreach (var value in fields) _builder.StageRegister(value);
            _builder.CreateRecord(record, ResolveRecordConstructor(write.Record));
            _builder.TransactionReplace(store, record);
            _builder.Jump(loop);
            _builder.MarkLabel(end);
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
            if (!external) EmitDefaults(target, context);
            var handle = EmitExpressionForRead(target.Handle!, context, state);
            if (target.Path is not null)
            {
                EmitPathVerb(verb, target, handle, context, state);
                return;
            }

            var field = target.Field;
            var fieldIndex = target.FieldIndex < 0 ? GesBinaryBuilder.WholeRecordField : checked((ushort)target.FieldIndex);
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

                    var bound = field!.ListBound > 0 ? checked((ushort)field.ListBound) : ushort.MaxValue;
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

        // A verb at a place inside a field: the indexes from left to right, then the value. The host checks and converts it.
        private void EmitPathVerb(GesVerbStatementNode verb, GesVerbTarget target, GesRegisterRef handle, LoweringContext context, ExpressionState state)
        {
            var indexes = new GesRegisterRef[target.Indexes!.Count];
            for (var index = 0; index < indexes.Length; index++) indexes[index] = EmitExpressionForRead(target.Indexes[index], context, state);
            GesRegisterRef? value = verb.Value is null ? null : EmitExpressionForRead(verb.Value, context, state);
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
            }, target.Type.Name, handle, value, target.Path!, indexes);
        }

        private void NoteWrite(GesVerbTarget target)
        {
            foreach (var write in _transactionWrites!)
                if (ReferenceEquals(write.Type, target.Type)) return;
            _transactionWrites!.Add(target);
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
