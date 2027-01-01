// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Syntax;

// What a verb of a transaction block changes (specs/Language.md#transactions).
internal enum GesVerbTargetKind
{
    // One entry, written whole or removed.
    Entry,

    // A field of one entry's state or of a record inside it.
    Field,

    // One element of such a bounded List field.
    Element,

    // All parts of one root of a type with a part.
    Parts,

    // All entries of a store.
    Store,
}

// A resolved verb path: the store's type, the handle or store expression, the field and its index among the record's
// fields in canonical (sorted) order, the element index, and the projection a projected binding reads through. A place inside a
// field has the last field of its path, no position, and the path's text with `[]` for each of the indexes; in an internal store
// it also has the records the path goes through.
internal sealed record GesVerbTarget(
    GesVerbTargetKind Kind,
    GesHandleType Type,
    GesTypeDefinitionNode Record,
    GesExpressionNode? Handle,
    GesTypeFieldDefinitionNode? Field,
    int FieldIndex,
    GesExpressionNode? Index,
    string? Projection = null,
    string? Path = null,
    IReadOnlyList<GesExpressionNode>? Indexes = null,
    IReadOnlyList<GesVerbStep>? Steps = null);

// A field a path goes through in an internal store and the record it or, behind an index, each element of its List holds.
internal readonly record struct GesVerbStep(string Field, bool InList, GesTypeDefinitionNode Record);

internal static class GesVerbPaths
{
    // The most names and indexes of a path, counted alone.
    internal const int MaxParts = 16;

    // The records an external type's state schema reads as, made once per type.
    private static readonly ConditionalWeakTable<GesHandleType, GesTypeDefinitionNode> ExternalRecords = new();

    // Resolves a path to its target; null with an error message when the path does not name a part of a store this host
    // may write. A path starts at a handle, written `@X(key)` or a binding of that handle type, and goes through one
    // field and at most one list index, also further into records. An external type is writable unless `accessOf` marks it read only
    // (specs/Language.md#ownership); the host decides the rest when the block runs.
    internal static GesVerbTarget? Resolve(
        GesExpressionNode path,
        Func<string, string?> typeOf,
        IReadOnlyDictionary<string, GesHandleType> handleTypes,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> types,
        out string? error,
        Func<string, GesHandleAccess>? accessOf = null,
        Func<string, bool>? isUnknownType = null)
    {
        // The fields of the path, each with its index, from the entry on.
        var steps = new List<(string Name, GesExpressionNode? Index)>();
        var current = path;
        while (true)
        {
            GesExpressionNode? at = null;
            if (current is GesCollectionAccessExpressionNode { Selector: GesExpressionSelectorNode selector } access)
            {
                at = selector.Expression;
                current = access.Target;
                if (current is not GesMemberAccessExpressionNode)
                {
                    error = "A list index of a verb path follows a field, such as '@Stats(t).bins[3]'.";
                    return null;
                }
            }

            if (current is not GesMemberAccessExpressionNode memberAccess) break;
            if (memberAccess.Member.StartsWith('@'))
            {
                error = $"'.{memberAccess.Member}' belongs to the host; a verb changes record fields only.";
                return null;
            }

            steps.Add((memberAccess.Member, at));
            current = memberAccess.Target;
        }

        steps.Reverse();
        var (member, index) = steps.Count > 0 ? steps[^1] : (null, null);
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
            if (StatePath(type, projection, steps[0].Name, out error) is not { } names) return null;
            // The names of the view end at the first field of the path, which keeps its index.
            steps[0] = (names[^1], steps[0].Index);
            for (var name = names.Count - 2; name >= 0; name--) steps.Insert(0, (names[name], null));
            member = steps[^1].Name;
        }

        if (steps.Count > 1)
        {
            if (!type.IsInternal) return Nested(type, current, steps, projection, out error);
            if (!ReferenceEquals(type, GesHandleType.Conflict)) return NestedInternal(type, record, current, steps, types, out error, isUnknownType);
            error = "'@Conflict' holds the host's parked conflicts; a transaction can only 'remove' its entries.";
            return null;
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

        // A field an `extend schema` block adds has no position both sides know, so a verb names it.
        var state = type.IsInternal ? null : type.Resolved.State;
        fieldIndex = state is null ? CanonicalFieldIndex(record, member) : Array.IndexOf(state.DeclaredNames(), member);
        if (fieldIndex < 0) return Nested(type, current, steps, projection, out error);
        if (index is not null && !field.IsTypedList)
        {
            error = $"'{member}' is no bounded List, so it has no elements.";
            return null;
        }

        error = null;
        return new GesVerbTarget(kind, type, record, current, field, fieldIndex, index, projection.Length > 0 ? projection : null);
    }

    // The target of a verb at a place inside a field of an external type's state; null with an error when the state has no such
    // place or it lies in anything but records and the elements of Lists of records.
    private static GesVerbTarget? Nested(GesHandleType type, GesExpressionNode handle, List<(string Name, GesExpressionNode? Index)> steps, string projection, out string? error)
    {
        var schema = type.Resolved.State!;
        var indexes = new List<GesExpressionNode>();
        var text = new StringBuilder();
        for (var step = 0; ; step++)
        {
            var (name, index) = steps[step];
            if (Array.Find(schema.Fields, candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal)) is not { } field)
            {
                error = Array.Exists(schema.Computed, candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))
                    ? $"'{name}' is computed by its record, so no verb sets it."
                    : $"':{schema.Name}' has no field '{name}'.";
                return null;
            }

            var node = FieldNode(field);
            if (index is not null && !node.IsTypedList)
            {
                error = $"'{name}' is no bounded List, so it has no elements.";
                return null;
            }

            text.Append(step == 0 ? "" : ".").Append(name);
            if (index is not null)
            {
                text.Append("[]");
                indexes.Add(index);
            }

            if (step == steps.Count - 1)
            {
                error = TooLong(steps.Count + indexes.Count);
                if (error is not null) return null;
                return new GesVerbTarget(index is null ? GesVerbTargetKind.Field : GesVerbTargetKind.Element, type, ExternalRecord(type)!, handle, node, -1, index,
                    projection.Length > 0 ? projection : null, text.ToString(), indexes);
            }

            var alternatives = index is null ? field.Alternatives : field.Alternatives[0].Element!;
            if (alternatives is not [{ Kind: GesSchemaTypeKind.Reference, Reference: { Kind: GesSchemaKind.Schema } next }])
            {
                error = NoRecord(node, index, steps[step + 1].Name);
                return null;
            }

            schema = next;
        }
    }

    // The target of a verb at a place inside a field of an internal store's entry. The path goes through records the program
    // defines, whose constructors make an absent one and keep its rules; a schema type of an external type has none.
    private static GesVerbTarget? NestedInternal(GesHandleType type, GesTypeDefinitionNode state, GesExpressionNode handle, List<(string Name, GesExpressionNode? Index)> steps,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> types, out string? error, Func<string, bool>? isUnknownType)
    {
        var record = state;
        var records = new List<GesVerbStep>();
        var indexes = new List<GesExpressionNode>();
        var text = new StringBuilder();
        for (var step = 0; ; step++)
        {
            var (name, index) = steps[step];
            GesTypeFieldDefinitionNode? field = null;
            foreach (var candidate in record.Fields)
                if (string.Equals(candidate.Name, name, StringComparison.Ordinal)) field = candidate;
            if (field is null || field.ComputedExpression is not null)
            {
                error = field is null ? $"':{record.Name}' has no field '{name}'." : $"'{name}' is computed by its record, so no verb sets it.";
                return null;
            }

            if (index is not null && !field.IsTypedList)
            {
                error = $"'{name}' is no bounded List, so it has no elements.";
                return null;
            }

            text.Append(step == 0 ? "" : ".").Append(name);
            if (index is not null)
            {
                text.Append("[]");
                indexes.Add(index);
            }

            if (step == steps.Count - 1)
            {
                error = TooLong(steps.Count + indexes.Count);
                return error is not null
                    ? null
                    : new GesVerbTarget(index is null ? GesVerbTargetKind.Field : GesVerbTargetKind.Element, type, state, handle, field, -1, index, null, text.ToString(), indexes, records);
            }

            if (field.IsTypedList == index is null || !types.TryGetValue(index is null ? field.TypeName : field.ElementTypeName!, out var next))
            {
                // A type nothing declares is reported at the field.
                error = isUnknownType?.Invoke(field.ElementTypeName ?? field.TypeName) == true ? null : NoRecord(field, index, steps[step + 1].Name);
                return null;
            }

            records.Add(new GesVerbStep(name, index is not null, next));
            record = next;
        }
    }

    // The template of a refusal's place in the state of an external type (specs/Language.md#refusing-at-places), its names with
    // `[]` for each index, as a verb's place inside a field spells it; null with an error when the state has no such place, the
    // place names a computed field or goes through anything but records and single List elements, or it has too many parts.
    internal static string? RefusalTemplate(GesHandleType type, IReadOnlyList<GesRefusalStep> place, out string? error)
    {
        if (!type.HasState || type.Resolved.State is not { } schema)
        {
            error = $"'@{type.Name}' has no state, so a refusal names no place in it.";
            return null;
        }

        var text = new StringBuilder();
        var parts = 0;
        for (var step = 0; ; step++)
        {
            var (name, index) = place[step];
            if (Array.Find(schema.Fields, candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal)) is not { } field)
            {
                error = Array.Exists(schema.Computed, candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))
                    ? $"'{name}' is computed by its record, so no change request writes it and no refusal names it."
                    : $"':{schema.Name}' has no field '{name}'.";
                return null;
            }

            var node = FieldNode(field);
            if (index is not null && !node.IsTypedList)
            {
                error = $"'{name}' is no bounded List, so it has no elements.";
                return null;
            }

            text.Append(step == 0 ? "" : ".").Append(name);
            parts += index is null ? 1 : 2;
            if (index is not null) text.Append("[]");
            if (step == place.Count - 1)
            {
                error = parts > GesVerbPaths.MaxParts ? $"A refusal's place has at most {GesVerbPaths.MaxParts} names and indexes of the state, and this one has {parts}." : null;
                return error is null ? text.ToString() : null;
            }

            var alternatives = index is null ? field.Alternatives : field.Alternatives[0].Element!;
            if (alternatives is not [{ Kind: GesSchemaTypeKind.Reference, Reference: { Kind: GesSchemaKind.Schema } next }])
            {
                error = node.IsTypedList && index is null
                    ? $"'{name}' is a List, so a refusal's place names one of its elements, such as '{name}[1].{place[step + 1].Name}'."
                    : $"'{name}' holds no record, so a refusal's place cannot go on to '{place[step + 1].Name}'.";
                return null;
            }

            schema = next;
        }
    }

    private static string? TooLong(int parts)
        => parts > GesVerbPaths.MaxParts ? $"A verb path has at most {GesVerbPaths.MaxParts} names and indexes of the state, and this one has {parts}." : null;

    private static string NoRecord(GesTypeFieldDefinitionNode field, GesExpressionNode? index, string next)
        => field.IsTypedList && index is null
            ? $"'{field.Name}' is a List, so a verb path names one of its elements, such as '{field.Name}[1].{next}'."
            : $"'{field.Name}' holds no record, so a verb path cannot go on to '{next}'.";

    // The names that lead from the state to what a field of a projection takes, through every projection between them; null
    // with an error when the projection has no such field.
    private static List<string>? StatePath(GesHandleType type, string projection, string member, out string? error)
    {
        var names = new List<string> { member };
        var state = type.Resolved.State;
        for (var declaration = type.FindProjection(projection)?.Declaration; declaration is not null && declaration != state && declaration.IsProjection; declaration = declaration.Source)
        {
            // Only the first name is a field of the projection; the others are those of the records it takes it from.
            var index = Array.FindIndex(declaration.Fields, field => string.Equals(field.Name, names[0], StringComparison.Ordinal));
            if (index < 0)
            {
                error = $"':{projection}' has no field '{member}', so a verb through it cannot change it.";
                return null;
            }

            names.RemoveAt(0);
            names.InsertRange(0, Array.ConvertAll(declaration.Paths[index], field => field.Name));
        }

        error = null;
        return names;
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
            foreach (var field in state.Fields) fields.Add(FieldNode(field));
            return new GesTypeDefinitionNode(type.StateName, fields);
        });
    }

    private static GesTypeFieldDefinitionNode FieldNode(GesResolvedField field)
    {
        var single = field.Alternatives.Length == 1 ? field.Alternatives[0] : null;
        return single is { Kind: GesSchemaTypeKind.List, Element: { Length: 1 } element }
            ? new(field.Name, "list", null, null, null, null, null, TypeName(element[0]), single.Max ?? 0, single.Exact)
            : new(field.Name, single is null ? "union" : TypeName(single), null, null, null, null);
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
        GesSchemaTypeKind.DateTime => "dateTime",
        GesSchemaTypeKind.YearWeek => "yearWeek",
        GesSchemaTypeKind.YearMonth => "yearMonth",
        _ => type.Kind.ToString().ToLowerInvariant(),
    };

    private static string KeyText(GesHandleType type)
        => type.Root is null ? "id" : type.Part is null ? "root" : "root, part";
}
