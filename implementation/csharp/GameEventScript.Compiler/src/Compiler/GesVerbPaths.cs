// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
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

// A resolved verb path: the internal type, the handle or store expression, the field and its index among the record's
// fields in canonical (sorted) order, and the element index.
internal sealed record GesVerbTarget(
    GesVerbTargetKind Kind,
    GesHandleType Type,
    GesTypeDefinitionNode Record,
    GesExpressionNode? Handle,
    GesTypeFieldDefinitionNode? Field,
    int FieldIndex,
    GesExpressionNode? Index);

internal static class GesVerbPaths
{
    // Resolves a path to its target; null with an error message when the path does not name a part of an internal store.
    // A path starts at a handle of an internal type, written `@X(key)` or a binding of that handle type, and goes through
    // one top-level field and at most one list index.
    internal static GesVerbTarget? Resolve(
        GesExpressionNode path,
        Func<string, string?> typeOf,
        IReadOnlyDictionary<string, GesHandleType> handleTypes,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> types,
        out string? error)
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
                typeName = declared.TrimStart('@').TrimEnd('~');
                break;
            default:
                error = "A verb path starts at a handle of an internal type, such as '@Wave(id)' or a binding of that type.";
                return null;
        }

        if (!handleTypes.TryGetValue(typeName, out var type))
        {
            error = $"Handle type '@{typeName}' is not declared.";
            return null;
        }

        if (!type.IsInternal)
        {
            error = $"'@{typeName}' is not stored by this host, so a transaction cannot change it.";
            return null;
        }

        if (!types.TryGetValue(type.StateName, out var record))
        {
            error = $"'@{typeName}' stores no record of the program.";
            return null;
        }

        if (member is null)
        {
            error = null;
            return new GesVerbTarget(kind, type, record, current is GesStoreExpressionNode { Root: null } ? null : current, null, -1, null);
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
        return new GesVerbTarget(kind, type, record, current, field, fieldIndex, index);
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

    private static string KeyText(GesHandleType type)
        => type.Root is null ? "id" : type.Part is null ? "root" : "root, part";
}
