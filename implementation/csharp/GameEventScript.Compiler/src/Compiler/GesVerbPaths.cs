// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

// What a verb of a transaction block changes (specs/Language.md#transactions).
internal enum GesVerbTargetKind
{
    // One entry, written whole or removed.
    Entry,

    // A top-level field of one entry.
    Field,

    // One element of a bounded List field of one entry.
    Element,

    // All parts of one root of a type with a part.
    Parts,

    // All entries of a store.
    Store,
}

// A resolved verb path: the store's type, the handle or store expression, the field and its index among the record's
// fields in canonical (sorted) order, the element index, and the projection a projected binding reads through.
internal sealed record GesVerbTarget(
    GesVerbTargetKind Kind,
    GesHandleType Type,
    GesTypeDefinitionNode Record,
    GesExpressionNode? Handle,
    GesTypeFieldDefinitionNode? Field,
    int FieldIndex,
    GesExpressionNode? Index,
    string? Projection = null);

internal static class GesVerbPaths
{
    // The records an external type's state schema reads as, made once per type.
    private static readonly ConditionalWeakTable<GesHandleType, GesTypeDefinitionNode> ExternalRecords = new();

    // Resolves a path to its target; null with an error message when the path does not name a part of a store this host
    // may write. A path starts at a handle, written `@X(key)` or a binding of that handle type, and goes through one
    // top-level field and at most one list index. An external type is writable unless `accessOf` marks it read only
    // (specs/Language.md#ownership); the host decides the rest when the block runs.
    internal static GesVerbTarget? Resolve(
        GesExpressionNode path,
        Func<string, string?> typeOf,
        IReadOnlyDictionary<string, GesHandleType> handleTypes,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> types,
        out string? error,
        Func<string, GesHandleAccess>? accessOf = null)
    {
        GesExpressionNode? index = null;
        string? member = null;
        var current = path;
        if (current is GesCollectionAccessExpressionNode { Selector: GesExpressionSelectorNode selector } access)
        {
            index = selector.Expression;
            current = access.Target;
            if (current is not GesMemberAccessExpressionNode)
            {
                error = "A list index of a verb path follows a field, such as '@Stats(t).bins[3]'.";
                return null;
            }
        }

        if (current is GesMemberAccessExpressionNode memberAccess)
        {
            member = memberAccess.Member;
            current = memberAccess.Target;
            if (member.StartsWith('@'))
            {
                error = $"'.{member}' belongs to the host; a verb changes record fields only.";
                return null;
            }
        }

        string typeName;
        var projection = "";
        var kind = member is null ? GesVerbTargetKind.Entry : index is null ? GesVerbTargetKind.Field : GesVerbTargetKind.Element;
        switch (current)
        {
            case GesStoreExpressionNode store:
                typeName = store.TypeName.TrimStart('@');
                if (!handleTypes.TryGetValue(typeName, out var storeType)) break;
                var complete = store.Root is not null && (storeType.Part is null) == (store.Part is null);
                if ((store.Part is not null && storeType.Part is null) || (member is not null && !complete))
                {
                    error = $"A verb path starts at one entry, such as '{store.TypeName}({KeyText(storeType)})'.";
                    return null;
                }

                if (member is null && !complete) kind = store.Root is null ? GesVerbTargetKind.Store : GesVerbTargetKind.Parts;
                break;
            case GesIdentifierExpressionNode identifier when typeOf(identifier.Name) is { } declared && declared.StartsWith('@') && declared.IndexOf('|') < 0:
                // A binding read through a projection changes the entry of its type, whether or not it passes a rule.
                typeName = GesHandleTypeNames.Split(declared).Name;
                projection = GesHandleTypeNames.Projection(declared);
                break;
            default:
                error = "A verb path starts at a handle, such as '@Wave(id)' or a binding of a handle type.";
                return null;
        }

        if (!handleTypes.TryGetValue(typeName, out var type))
        {
            error = $"Handle type '@{typeName}' is not declared.";
            return null;
        }

        GesTypeDefinitionNode? record;
        if (!type.IsInternal)
        {
            // A type another host owns and accepts changes to takes the block as a change request.
            if (accessOf?.Invoke(typeName) is GesHandleAccess.ReadOnly or GesHandleAccess.Cached)
            {
                error = accessOf(typeName) == GesHandleAccess.Cached
                    ? $"'@{typeName}' is a cache of a store that accepts no changes, so a transaction cannot change it."
                    : $"'@{typeName}' is read only for this host's scripts, so a transaction cannot change it.";
                return null;
            }

            if (ExternalRecord(type) is not { } external)
            {
                error = $"'@{typeName}' has no state, so a transaction cannot change it.";
                return null;
            }

            record = external;
        }
        else if (ReferenceEquals(type, GesHandleType.Conflict)) record = ConflictRecord;
        else if (!types.TryGetValue(type.StateName, out record))
        {
            error = $"'@{typeName}' stores no record of the program.";
            return null;
        }

        if (member is null)
        {
            error = null;
            return new GesVerbTarget(kind, type, record, current is GesStoreExpressionNode { Root: null } ? null : current, null, -1, null, projection.Length > 0 ? projection : null);
        }

        if (projection.Length > 0)
        {
            if (StateField(type, projection, member, out error) is not { } stateField) return null;
            member = stateField;
        }

        var fieldIndex = -1;
        GesTypeFieldDefinitionNode? field = null;
        foreach (var candidate in record.Fields)
            if (string.Equals(candidate.Name, member, StringComparison.Ordinal)) field = candidate;
        if (field is null)
        {
            error = $"':{record.Name}' has no field '{member}'.";
            return null;
        }

        fieldIndex = CanonicalFieldIndex(record, member);
        if (index is not null && !field.IsTypedList)
        {
            error = $"'{member}' is no bounded List, so it has no elements.";
            return null;
        }

        error = null;
        return new GesVerbTarget(kind, type, record, current, field, fieldIndex, index, projection.Length > 0 ? projection : null);
    }

    // The state's root field a field of a projection takes, through every projection between them; null with an error
    // when the projection has no such field or takes it along a path into a Record, which no verb reaches.
    private static string? StateField(GesHandleType type, string projection, string member, out string? error)
    {
        var view = type.FindProjection(projection)?.Declaration;
        var state = type.Resolved.State;
        var name = member;
        for (var declaration = view; declaration is not null && declaration != state && declaration.IsProjection; declaration = declaration.Source)
        {
            var index = Array.FindIndex(declaration.Fields, field => string.Equals(field.Name, name, StringComparison.Ordinal));
            if (index < 0)
            {
                error = $"':{projection}' has no field '{member}', so a verb through it cannot change it.";
                return null;
            }

            var path = declaration.Paths[index];
            if (path.Length != 1)
            {
                error = $"':{projection}' takes '{member}' from inside a Record, and a verb changes top-level fields only.";
                return null;
            }

            name = path[0].Name;
        }

        error = null;
        return name;
    }

    // The position of a field among all fields of the record in canonical key order, which is the order of a Record value.
    internal static int CanonicalFieldIndex(GesTypeDefinitionNode record, string field)
    {
        var position = 0;
        foreach (var candidate in record.Fields)
            if (GesText.ScalarComparer.Compare(candidate.Name, field) < 0) position++;
        return position;
    }

    // The field names of a record in canonical key order.
    internal static string[] CanonicalFieldNames(GesTypeDefinitionNode record)
    {
        var names = new string[record.Fields.Count];
        for (var index = 0; index < names.Length; index++) names[index] = record.Fields[index].Name;
        Array.Sort(names, GesText.ScalarComparer);
        return names;
    }

    // The record an external type's state reads as: its fields with their schema types, without rules, defaults or
    // constructor, which the host applies when the block commits. Null for a type without a state.
    private static GesTypeDefinitionNode? ExternalRecord(GesHandleType type)
    {
        if (!type.HasState || type.Resolved.State is not { } state) return null;
        return ExternalRecords.GetValue(type, _ =>
        {
            var fields = new List<GesTypeFieldDefinitionNode>(state.Fields.Length);
            foreach (var field in state.Fields)
            {
                var single = field.Alternatives.Length == 1 ? field.Alternatives[0] : null;
                if (single is { Kind: GesSchemaTypeKind.List, Element: { Length: 1 } element })
                    fields.Add(new(field.Name, "list", null, null, null, null, null, TypeName(element[0]), single.Max ?? 0, single.Exact));
                else fields.Add(new(field.Name, single is null ? "union" : TypeName(single), null, null, null, null));
            }

            return new GesTypeDefinitionNode(type.StateName, fields);
        });
    }

    // The fields of a parked conflict, which the host writes; scripts only read and remove its entries.
    private static readonly GesTypeDefinitionNode ConflictRecord = new(GesHandleType.ConflictTypeName,
    [
        new("author", "number", null, null, null, null),
        new("base", "text", null, null, null, null),
        new("current", "text", null, null, null, null),
        new("entry", "text", null, null, null, null),
        new("path", "text", null, null, null, null),
        new("proposed", "text", null, null, null, null),
        new("transaction", "number", null, null, null, null),
    ]);

    private static string TypeName(GesResolvedType type) => type.Kind switch
    {
        GesSchemaTypeKind.Number => "number",
        GesSchemaTypeKind.Quantity => "quantity:" + type.Unit.ToSuffix(),
        _ => type.Kind.ToString().ToLowerInvariant(),
    };

    private static string KeyText(GesHandleType type)
        => type.Root is null ? "id" : type.Part is null ? "root" : "root, part";
}
