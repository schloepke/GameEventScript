// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

// The types of schemas a program knows (specs/Schemas.md#schema-types-in-scripts): the schemas its imports bring, those of handle types and
// all that these reach included. Each reads as a record of its fields with their script types, without rules or a constructor, so that
// a script names it as a parameter hint, cast or test and the validator knows its fields.
internal static class GesSchemaTypeDefinitions
{
    // The schema types by name, which are unique in the one schema set of a compilation.
    internal static Dictionary<string, GesTypeDefinitionNode> Build(IReadOnlyDictionary<string, GesHandleType> handleTypes, IReadOnlyList<GesSchema> imported)
    {
        var result = new Dictionary<string, GesTypeDefinitionNode>(imported.Count, StringComparer.Ordinal);
        foreach (var schema in imported)
        {
            var declaration = schema.Declaration;
            var fields = new List<GesTypeFieldDefinitionNode>(declaration.Fields.Length + declaration.Computed.Length);
            foreach (var field in declaration.Fields) fields.Add(Field(field, handleTypes, null));
            foreach (var computed in declaration.Computed)
                if (FindField(fields, computed.Name) is null) fields.Add(new(computed.Name, ComputedTypeName(computed), null, null, null, null));
            result[declaration.Name] = new GesTypeDefinitionNode(declaration.Name, fields);
        }

        return result;
    }

    // An imported external type for the validator: its fields as those of a schema type, and the labels its constructors take.
    internal static GesTypeDefinitionNode Build(GesResolvedExternal external, IReadOnlyDictionary<string, GesHandleType> handleTypes)
        => new(external.Syntax.Name, Array.ConvertAll(external.Fields, field => Field(field, handleTypes, field.Name)))
        {
            ExternalConstructors = Array.ConvertAll(external.Constructors, arguments => Array.ConvertAll(arguments, argument => argument.Name))
        };

    private static GesTypeFieldDefinitionNode Field(GesResolvedField field, IReadOnlyDictionary<string, GesHandleType> handleTypes, string? constructorLabel)
    {
        var single = field.Alternatives.Length == 1 ? field.Alternatives[0] : null;
        if (single is { Kind: GesSchemaTypeKind.List, Element: { Length: 1 } element } && TypeName(element[0], handleTypes) is { Length: > 0 } elementName)
            return new(field.Name, "list", null, null, null, constructorLabel, null, elementName, single.Max ?? 0, single.Exact);
        return new(field.Name, single is null ? "" : TypeName(single, handleTypes), null, null, null, constructorLabel);
    }

    private static GesTypeFieldDefinitionNode? FindField(List<GesTypeFieldDefinitionNode> fields, string name)
    {
        foreach (var field in fields)
            if (string.Equals(field.Name, name, StringComparison.Ordinal)) return field;
        return null;
    }

    // The script type of a schema type; empty where no script type name says the same, which the validator treats as unknown.
    // A handle reads as its handle type as source writes it, such as `@Player(:PlayerView)~`, when the program knows it. The unit word
    // `unit` leaves the type unknown too.
    private static string TypeName(GesResolvedType type, IReadOnlyDictionary<string, GesHandleType> handleTypes) => type.Kind switch
    {
        _ when type.FreeUnit => "",
        GesSchemaTypeKind.External => type.ReferenceName,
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
