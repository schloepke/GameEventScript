// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

// The schema types a program knows through its declared handle types (specs/Schemas.md#schema-types-in-scripts): the state
// schemas and their projections and, transitively, every schema a field names, also as a List element or a Map value. Each
// reads as a record of its fields with their script types, without rules or a constructor, so that a script names it as a
// parameter hint, cast or test and the validator knows its fields.
internal static class GesSchemaTypeDefinitions
{
    // The schema types by name; a name that handle types of different schema sets declare with different fields goes to
    // conflicts, in name order, and keeps the fields of the first.
    internal static Dictionary<string, GesTypeDefinitionNode> Build(IReadOnlyDictionary<string, GesHandleType> handleTypes, List<string>? conflicts = null)
    {
        var result = new Dictionary<string, GesTypeDefinitionNode>(StringComparer.Ordinal);
        var names = new List<string>(handleTypes.Keys);
        names.Sort(StringComparer.Ordinal);
        var pending = new Stack<GesResolvedDeclaration>();
        foreach (var name in names)
        {
            var type = handleTypes[name];
            if (type.IsInternal || type.Resolved.State is not { } state) continue;
            pending.Push(state);
            foreach (var projection in type.Projections) pending.Push(projection.Declaration);
        }

        var visited = new HashSet<GesResolvedDeclaration>();
        var conflicting = new SortedSet<string>(StringComparer.Ordinal);
        while (pending.Count > 0)
        {
            var declaration = pending.Pop();
            if (declaration.Kind != GesSchemaKind.Schema || declaration.Abstract || !visited.Add(declaration)) continue;
            var fields = new List<GesTypeFieldDefinitionNode>(declaration.Fields.Length + declaration.Computed.Length);
            foreach (var field in declaration.Fields)
            {
                foreach (var alternative in field.Alternatives) Reach(alternative, pending);
                var single = field.Alternatives.Length == 1 ? field.Alternatives[0] : null;
                if (single is { Kind: GesSchemaTypeKind.List, Element: { Length: 1 } element } && TypeName(element[0], handleTypes) is { Length: > 0 } elementName)
                    fields.Add(new(field.Name, "list", null, null, null, null, null, elementName, single.Max ?? 0, single.Exact));
                else fields.Add(new(field.Name, single is null ? "" : TypeName(single, handleTypes), null, null, null, null));
            }

            foreach (var computed in declaration.Computed)
                if (FindField(fields, computed.Name) is null) fields.Add(new(computed.Name, ComputedTypeName(computed), null, null, null, null));
            if (!result.TryGetValue(declaration.Name, out var known)) result[declaration.Name] = new GesTypeDefinitionNode(declaration.Name, fields);
            else if (!SameFields(known.Fields, fields)) conflicting.Add(declaration.Name);
        }

        conflicts?.AddRange(conflicting);
        return result;
    }

    private static void Reach(GesResolvedType type, Stack<GesResolvedDeclaration> pending)
    {
        if (type is { Kind: GesSchemaTypeKind.Reference, Reference: { } reference }) pending.Push(reference);
        if (type.Element is { } element)
            foreach (var alternative in element) Reach(alternative, pending);
    }

    private static GesTypeFieldDefinitionNode? FindField(List<GesTypeFieldDefinitionNode> fields, string name)
    {
        foreach (var field in fields)
            if (string.Equals(field.Name, name, StringComparison.Ordinal)) return field;
        return null;
    }

    private static bool SameFields(IReadOnlyList<GesTypeFieldDefinitionNode> left, List<GesTypeFieldDefinitionNode> right)
    {
        if (left.Count != right.Count) return false;
        for (var index = 0; index < left.Count; index++)
        {
            var a = left[index];
            var b = right[index];
            if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal) || !string.Equals(a.TypeName, b.TypeName, StringComparison.Ordinal) ||
                !string.Equals(a.ElementTypeName, b.ElementTypeName, StringComparison.Ordinal) || a.ListBound != b.ListBound || a.ListExact != b.ListExact)
                return false;
        }

        return true;
    }

    // The script type of a schema type; empty where no script type name says the same, which the validator treats as unknown.
    // A handle reads as its handle type as source writes it, such as `@Player(:PlayerView)~`, when the program declares it.
    private static string TypeName(GesResolvedType type, IReadOnlyDictionary<string, GesHandleType> handleTypes) => type.Kind switch
    {
        GesSchemaTypeKind.Boolean => "boolean",
        GesSchemaTypeKind.Number => "number",
        GesSchemaTypeKind.Percentage => "percentage",
        GesSchemaTypeKind.Quantity => "quantity:" + type.Unit.ToSuffix(),
        GesSchemaTypeKind.Point => "point",
        GesSchemaTypeKind.Vector => "vector",
        GesSchemaTypeKind.Tag => "tag",
        GesSchemaTypeKind.Text => "text",
        GesSchemaTypeKind.List => "list",
        GesSchemaTypeKind.Map => "map",
        GesSchemaTypeKind.Range => "range",
        GesSchemaTypeKind.Series => "series",
        GesSchemaTypeKind.Dice => "dice",
        GesSchemaTypeKind.Bytes => "bytes",
        GesSchemaTypeKind.Reference when type.Reference is { Kind: GesSchemaKind.Schema, Abstract: false } reference => reference.Name,
        GesSchemaTypeKind.Handle when type.Handle is { } handle && handleTypes.TryGetValue(handle.Name, out var declared) && !declared.IsInternal
            => "@" + handle.Name + (type.Projection is { } projection ? "(:" + projection.Name + ")" : "") + (type.Versioned ? "~" : ""),
        _ => "",
    };

    private static string ComputedTypeName(GesResolvedComputed computed) => computed.Kind switch
    {
        GesSchemaTypeKind.Boolean => "boolean",
        GesSchemaTypeKind.Number => "number",
        GesSchemaTypeKind.Percentage => "percentage",
        GesSchemaTypeKind.Quantity => "quantity:" + computed.Unit.ToSuffix(),
        GesSchemaTypeKind.Point => "point",
        GesSchemaTypeKind.Vector => "vector",
        _ => "",
    };
}
