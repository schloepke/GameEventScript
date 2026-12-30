// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

// Lowering of handle types: parameter and field checks, `is @Name`, identity members and state reads
// (specs/Language.md#handles, specs/Bytecode.md#canonical-opcode-field-map).
internal static partial class GesCompiler
{
    private sealed partial class BinaryCompiler
    {
        // The handle types the Program names, imported as HandleType bindings.
        private readonly SortedSet<string> _namedHandleTypes = new(GesText.ScalarComparer);

        private void NameHandleType(string name) => _namedHandleTypes.Add(name);

        // `@X[:count]` and the other store reads, with a root those of one root's parts (specs/Language.md#stores).
        private void EmitStoreReadInto(GesStoreReadExpressionNode read, GesRegisterRef destination, LoweringContext context, ExpressionState state, bool iterate = false)
        {
            NameHandleType(GesHandleTypeNames.Split(read.TypeName).Name);
            switch (read.Selector)
            {
                case GesStoreSelector.EntryBytes:
                    _builder.LoadInteger(destination, EntryBytes(module.HandleTypes[read.TypeName.Substring(1)]));
                    return;
                case GesStoreSelector.Bytes:
                    _builder.StoreBytes(destination, read.TypeName.Substring(1));
                    return;
            }

            if (read.Root is null)
            {
                _builder.ReadStore(read.Selector switch
                {
                    GesStoreSelector.Count => GesBytecodeOpCode.CountStore,
                    GesStoreSelector.Keys => GesBytecodeOpCode.KeysOfStore,
                    GesStoreSelector.Values => GesBytecodeOpCode.ValuesOfStore,
                    _ => GesBytecodeOpCode.EntriesOfStore,
                }, destination, read.TypeName, iterate);
                return;
            }

            var root = EmitExpressionForRead(read.Root, context, state);
            _builder.ReadStoreParts(read.Selector switch
            {
                GesStoreSelector.Count => GesBytecodeOpCode.CountParts,
                GesStoreSelector.Keys => GesBytecodeOpCode.KeysOfParts,
                GesStoreSelector.Values => GesBytecodeOpCode.ValuesOfParts,
                _ => GesBytecodeOpCode.EntriesOfParts,
            }, destination, root, read.TypeName, iterate);
        }

        // Registers holding a lazy store read that one iterator consumes next (specs/Language.md#lazy-store-reads).
        private readonly HashSet<int> _lazyStoreSources = new();

        // A store read of keys, values or entries that only feeds one iterator reads the store lazily: its register holds
        // that iterator, or Nothing, instead of a List.
        private GesRegisterRef? TryEmitLazyStoreSource(GesExpressionNode source, LoweringContext context, ExpressionState state)
        {
            if (source is GesIdentifierExpressionNode identifier && context.Contains(identifier.Name))
            {
                var binding = context.Require(identifier.Name, identifier.SourceRange);
                EmitDeferredStoreRead(binding, context, state, iterate: true);
                return IsLazyStoreSource(binding) ? binding : null;
            }

            if (source is not GesStoreReadExpressionNode { Selector: GesStoreSelector.Keys or GesStoreSelector.Values or GesStoreSelector.Entries } read) return null;
            var destination = state.AllocateTemporary(_builder, context);
            EmitStoreReadInto(read, destination, context, state, iterate: true);
            _lazyStoreSources.Add(destination.Id);
            return destination;
        }

        private bool IsLazyStoreSource(GesRegisterRef source) => _lazyStoreSources.Contains(source.Id);

        // Opens an iterator over source or jumps when source has none; a lazy store read already is that iterator.
        private GesRegisterRef IteratorCreateOrJump(GesRegisterRef iterator, GesRegisterRef source, GesLabelRef invalid)
        {
            if (!_lazyStoreSources.Remove(source.Id))
            {
                _builder.IteratorCreateOrJump(iterator, source, invalid);
                return iterator;
            }
            _builder.JumpIfNothing(source, invalid);
            return source;
        }

        // An assembled store read names its type like a source one, when the module declares it.
        private void AssemblyStoreRead(GesBytecodeOpCode opcode, GesRegisterRef destination, GesRegisterRef? root, string typeName)
        {
            if (typeName.Length > 1 && typeName[0] == '@' && module.HandleTypes.ContainsKey(GesHandleTypeNames.Split(typeName).Name)) NameHandleType(GesHandleTypeNames.Split(typeName).Name);
            if (root is { } rootRegister) _builder.ReadStoreParts(opcode, destination, rootRegister, typeName);
            else _builder.ReadStore(opcode, destination, typeName);
        }

        private void AddHandleTypes()
        {
            AddStoreTypes();
            foreach (var name in _namedHandleTypes)
            {
                // The validator reported every undeclared type before lowering.
                var type = module.HandleTypes[name];
                if (type.IsInternal) continue;
                var projections = new string[type.Projections.Count];
                for (var index = 0; index < projections.Length; index++) projections[index] = type.Projections[index].Name;
                _builder.AddHandleType(name, type.LinkHash, type.StateName, projections);
            }
        }

        // Every internal type the module declares becomes a StoreType binding, whether or not the Program names it, so that the
        // host keeps its store; an external root becomes a HandleType binding, which checks its schema hash.
        private void AddStoreTypes()
        {
            foreach (var type in module.HandleTypes.Values)
            {
                if (!type.IsInternal || ReferenceEquals(type, GesHandleType.Transaction) || ReferenceEquals(type, GesHandleType.Conflict)) continue;
                var root = type.Root;
                if (root is not null && !root.IsInternal) NameHandleType(root.Name);
                var id = root is null ? type.Id : null;
                var part = type.Part;
                _builder.AddStoreType(type.Name, new GesBinaryBuilder.StoreTypePlan(StoreTypeHash(type), type.StateName, root?.Name, part is not null,
                    id?.IsText ?? false, id is { IsText: false } idKey ? idKey.Minimum : 0, id is { IsText: false } idRange ? idRange.Maximum : 0, id is { IsText: true } idText ? checked((uint)idText.MaxLength) : 0,
                    part?.IsText ?? false, part is { IsText: false } partKey ? partKey.Minimum : 0, part is { IsText: false } partRange ? partRange.Maximum : 0,
                    part is { IsText: true } partText ? checked((uint)partText.MaxLength) : 0, EntryBytes(type)));
            }
        }

        // The hash of an internal type covers its identity and the fields of its state record, so that two Programs whose
        // records differ cannot share one store (specs/HostRuntime.md#storage).
        private ulong StoreTypeHash(GesHandleType type)
        {
            var form = new System.Text.StringBuilder(type.CanonicalForm);
            if (module.TypeDefinitions.TryGetValue(type.StateName, out var record)) AppendFieldForms(form, record, 0);
            return GesSchemaCanonical.Hash(form.ToString());
        }

        // One line per field and, after a field whose type or List element is a script record or schema type, that type's
        // fields between `{` and `}` lines, to the nesting depth the entry bound reads.
        private void AppendFieldForms(System.Text.StringBuilder form, GesTypeDefinitionNode record, int depth)
        {
            foreach (var field in record.Fields)
            {
                form.Append("field ").Append(field.Name).Append(' ').Append(field.TypeName);
                if (field.ElementTypeName is { } element) form.Append(" of ").Append(element);
                if (field.ListBound > 0) form.Append(field.ListExact ? " exactly " : " max ").Append(field.ListBound);
                form.Append('\n');
                var nestedName = field.ElementTypeName ?? field.TypeName;
                if (depth >= 8 || !(module.TypeDefinitions.TryGetValue(nestedName, out var nested) || SchemaTypes().TryGetValue(nestedName, out nested))) continue;
                form.Append("{\n");
                AppendFieldForms(form, nested, depth + 1);
                form.Append("}\n");
            }
        }

        // The logical bytes of one entry of an internal type with its lists full (specs/HostRuntime.md#storage): 8, the key
        // with a Text at its maximum length, and each field; a Text field counts its length prefix only, since record Text
        // has no bound.
        private long EntryBytes(GesHandleType type)
        {
            var bytes = 8 + KeyBytes(type);
            if (module.TypeDefinitions.TryGetValue(type.StateName, out var record)) bytes += RecordBytes(record, 0);
            return bytes;
        }

        private static long KeyBytes(GesHandleType type)
        {
            var key = type.Root is null ? type.Id : type.Part;
            var bytes = key is not { } k ? 0 : k.IsText ? 2 + k.MaxLength : 8;
            return type.Root is null ? bytes : KeyBytes(type.Root) + bytes;
        }

        private long RecordBytes(GesTypeDefinitionNode record, int depth)
        {
            long bytes = 0;
            foreach (var field in record.Fields)
                bytes += field.IsTypedList ? 4 + (field.ListBound * TypeBytes(field.ElementTypeName!, depth)) : TypeBytes(field.TypeName, depth);
            return bytes;
        }

        private long TypeBytes(string typeName, int depth)
        {
            if (typeName.Length > 1 && typeName[0] == '@')
                return module.HandleTypes.TryGetValue(GesHandleTypeNames.Split(typeName).Name, out var handle) ? KeyBytes(handle) : 8;
            var open = typeName.IndexOf('(');
            switch (open < 0 ? typeName : typeName.Substring(0, open))
            {
                case "boolean": return 1;
                case "tag": return 4;
                case "text": return 2;
                case "vector" or "point": return 24;
                case "range": return 16;
                case "bytes" or "dice": return 4;
            }

            if (depth >= 8) return 8;
            return module.TypeDefinitions.TryGetValue(typeName, out var nested) || SchemaTypes().TryGetValue(typeName, out nested) ? RecordBytes(nested, depth + 1) : 8;
        }

        // A parameter or field of a handle type keeps a matching handle and turns any other value into nothing.
        private void EmitHandleTypeCast(GesRegisterRef destination, GesRegisterRef value, string typeName, LoweringContext? context)
        {
            if (typeName.IndexOf('|') < 0)
            {
                NameHandleType(GesHandleTypeNames.Split(typeName).Name);
                _builder.CastCustom(destination, value, typeName);
                return;
            }

            if (context is null) throw CompileFailure(GesDiagnosticCodes.CompileUnsupportedConstruct, "GameEventScript binary compiler requires a lowering context for a handle union.");
            var matches = context.AddTemporary();
            if (GesHandleTypeNames.HasProjection(typeName))
            {
                // Each alternative gives its own view, so a matching value casts to the alternative it matched.
                var alternatives = typeName.Split('|');
                var labels = new GesLabelRef[alternatives.Length];
                var end = _builder.AddLabel();
                for (var index = 0; index < alternatives.Length; index++)
                {
                    NameHandleType(GesHandleTypeNames.Split(alternatives[index]).Name);
                    labels[index] = _builder.AddLabel();
                    _builder.CheckCustomType(matches, value, alternatives[index]);
                    _builder.JumpIfTrue(matches, labels[index]);
                }

                _builder.LoadNothing(destination);
                _builder.Jump(end);
                for (var index = 0; index < alternatives.Length; index++)
                {
                    _builder.MarkLabel(labels[index]);
                    _builder.CastCustom(destination, value, alternatives[index]);
                    if (index < alternatives.Length - 1) _builder.Jump(end);
                }

                _builder.MarkLabel(end);
                return;
            }

            var keep = _builder.AddLabel();
            var done = _builder.AddLabel();
            foreach (var alternative in typeName.Split('|'))
            {
                NameHandleType(GesHandleTypeNames.Split(alternative).Name);
                _builder.CheckCustomType(matches, value, alternative);
                _builder.JumpIfTrue(matches, keep);
            }

            _builder.LoadNothing(destination);
            _builder.Jump(done);
            _builder.MarkLabel(keep);
            if (destination.Id != value.Id) _builder.Move(destination, value);
            _builder.MarkLabel(done);
        }

        // `is @Name` and `is @Name~` check the handle type and, with `~`, a carried version.
        private void EmitHandleTypeCheck(GesRegisterRef destination, GesRegisterRef value, string typeName)
        {
            NameHandleType(GesHandleTypeNames.Split(typeName).Name);
            _builder.CheckCustomType(destination, value, typeName);
        }

        // The meta members `h.@...` read the identity and the local view of a handle without its state; any other member
        // of a statically typed handle reads its state, which the binding of each possible type locates.
        private void EmitMemberAccessInto(GesMemberAccessExpressionNode member, GesRegisterRef destination, LoweringContext context, ExpressionState state)
        {
            var target = EmitExpressionForRead(member.Target, context, state);
            if (StaticTypeName(member.Target, context) is not { } typeName || !GesHandleTypeNames.IsHandleType(typeName))
            {
                _builder.MemberAccess(destination, member.Member, target);
                return;
            }

            switch (member.Member)
            {
                case "@id":
                    // A type with a root and without a part holds its root's id as its own, so its identity reads as a root
                    // without a part. An id of several values reads as its value, which the host's type gives, so like a state
                    // read it needs the type registered (specs/Language.md#handle-meta-members).
                    var idKey = GesHandleTypeNames.HasRootWithoutPart(typeName, module.HandleTypes) ? "@rootId" : "@id";
                    if (GesHandleTypeNames.IdValueTypes(typeName, module.HandleTypes) is { } idTypes)
                    {
                        foreach (var name in idTypes) NameHandleType(name);
                        _builder.HandleStateRead(destination, idKey, target, idTypes);
                    }
                    else _builder.MemberAccess(destination, idKey, target);

                    return;
                case "@root":
                    if (GesHandleTypeNames.CommonRoot(typeName, module.HandleTypes) is { } root)
                    {
                        NameHandleType(root.Name);
                        _builder.MemberAccess(destination, "@" + root.Name, target);
                    }
                    else _builder.MemberAccess(destination, member.Member, target);

                    return;
                case "@version" or "@part" or "@cached" or "@resolved" or "@missing":
                    foreach (var name in GesHandleTypeNames.Names(typeName)) NameHandleType(name);
                    _builder.MemberAccess(destination, member.Member, target);
                    return;
            }

            var names = GesHandleTypeNames.Names(typeName);
            foreach (var name in names) NameHandleType(name);
            // A parameter already holds its view; a handle from elsewhere, such as a Record field a message delivered,
            // takes the static view first, so the read never sees more than the type allows.
            if (GesHandleTypeNames.HasProjection(typeName) && member.Target is not GesIdentifierExpressionNode)
            {
                var viewed = context.AddTemporary();
                EmitHandleTypeCast(viewed, target, typeName, context);
                target = viewed;
            }

            _builder.HandleStateRead(destination, member.Member, target, names);
        }

        // `h as :State` and `h as :P` of a statically typed handle read the state of the alternatives with that state schema
        // or projection, which the returned names carry as the resolver duty. `c as :P` of any other value projects a Record
        // with a projection of a handle type's state, which the Program names so that the host links the schema it was
        // compiled against; it reads no state and needs no resolver.
        private string[]? NoteHandleStateCast(GesTypeCastExpressionNode cast, LoweringContext context)
        {
            if (StaticTypeName(cast.Value, context) is { } typeName && GesHandleTypeNames.IsHandleType(typeName))
            {
                List<string>? reads = null;
                foreach (var name in GesHandleTypeNames.Names(typeName))
                    if (module.HandleTypes.TryGetValue(name, out var type) && (string.Equals(type.StateName, cast.TypeName, StringComparison.Ordinal) || type.FindProjection(cast.TypeName) is not null))
                    {
                        NameHandleType(name);
                        (reads ??= []).Add(name);
                    }
                return reads?.ToArray();
            }

            foreach (var type in module.HandleTypes.Values)
            {
                if (type.FindProjection(cast.TypeName) is null) continue;
                NameHandleType(type.Name);
                return null;
            }

            return null;
        }

        private Dictionary<string, GesTypeDefinitionNode>? _schemaTypes;

        // The schema types the handle types and imports make known, which type fields as script records do; built on first use.
        private Dictionary<string, GesTypeDefinitionNode> SchemaTypes() => _schemaTypes ??= GesSchemaTypeDefinitions.Build(module.HandleTypes, module.ImportedSchemas);

        // The static type of an expression as far as handle lowering needs it: bindings with a declared type, record
        // and schema type fields, `h.@root` of types with a root and casts.
        private string? StaticTypeName(GesExpressionNode expression, LoweringContext context)
        {
            switch (expression)
            {
                case GesIdentifierExpressionNode identifier:
                    return context.TypeOf(identifier.Name);
                case GesTypeCastExpressionNode cast:
                    return cast.TypeName;
                case GesStoreExpressionNode { Root: not null } store:
                    return store.TypeName;
                case GesMemberAccessExpressionNode member:
                {
                    if (StaticTypeName(member.Target, context) is not { } targetType) return null;
                    if (GesHandleTypeNames.IsHandleType(targetType))
                        return member.Member == "@root" && GesHandleTypeNames.CommonRoot(targetType, module.HandleTypes) is { } root ? "@" + root.Name : null;
                    if (!module.TypeDefinitions.TryGetValue(targetType, out var record) && !SchemaTypes().TryGetValue(targetType, out record)) return null;
                    foreach (var field in record.Fields)
                        if (string.Equals(field.Name, member.Member, StringComparison.Ordinal)) return field.TypeName;
                    return null;
                }
                default:
                    return null;
            }
        }
    }
}
