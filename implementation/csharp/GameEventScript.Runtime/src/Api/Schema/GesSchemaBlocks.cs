// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The records that blocks and lone words spell where a schema with a block form is expected (specs/Schemas.md#block-forms): the
// document check checks the Map a block becomes, and a store's reference walk finds the field types of a block's parts.
internal static class GesSchemaBlocks
{
    internal const string InvalidBlock = "document.invalidBlock";

    // A record a block spells, or why it spells none: a code with its offset and detail.
    internal readonly record struct Spelled(GesDocumentNode? Record, string Code, int Offset, GesSchemaDocumentCheck.FailureDetail Detail);

    // The field of a schema's block form that holds the part, or null.
    internal static GesResolvedField? Field(GesResolvedDeclaration schema, GesSchemaBlockPart part)
    {
        foreach (var field in schema.Fields)
            if (field.Block == part)
                return field;
        return null;
    }

    // The block-form alternative a block with the head stands for: the one whose head words hold the head, else the only
    // block-form alternative; null when no alternative or several others have a block form. `forms` counts them.
    internal static GesResolvedType? Alternative(GesResolvedType[] alternatives, string head, out int forms)
    {
        GesResolvedType? only = null;
        forms = 0;
        foreach (var alternative in alternatives)
        {
            if (alternative.Kind != GesSchemaTypeKind.Reference || alternative.Reference?.HeadWords is not { } words) continue;
            if (Array.IndexOf(words, head) >= 0) return alternative;
            only = alternative;
            forms++;
        }

        return forms == 1 ? only : null;
    }

    // The record Map a block, or a lone word, spells for a schema with a block form: the word field holds the head as a tag,
    // the value field the positional value, the body field the body's List; labels name the other fields. Keys keep the
    // offsets of their parts: the word at the head, the value at the positional value, the body at its `{`.
    internal static Spelled Record(GesDocumentNode node, GesResolvedDeclaration schema)
    {
        var word = Field(schema, GesSchemaBlockPart.Word)!;
        var head = node.Name;
        if (Array.IndexOf(schema.HeadWords!, head) < 0)
            return new Spelled(null, GesSchemaRules.UnknownName, node.Start, GesSchemaDocumentCheck.FailureDetail.Of(":{0} has no block '{1}'", schema.Name, head));
        var keys = new List<string> { word.Name };
        var tag = GesDocumentNode.Tag(head);
        tag.Start = node.Start;
        var values = new List<GesDocumentNode> { tag };
        var offsets = new List<int> { node.Start };
        if (node.Kind == GesDocumentNodeKind.Block)
        {
            var valueField = Field(schema, GesSchemaBlockPart.Value);
            var bodyField = Field(schema, GesSchemaBlockPart.Body);
            if (node.Positional is { } positional)
            {
                if (valueField is null)
                    return new Spelled(null, InvalidBlock, positional.Start, GesSchemaDocumentCheck.FailureDetail.Of(":{0} has no field marked 'block value', so a block '{1}' takes no positional value", schema.Name, head));
                keys.Add(valueField.Name);
                values.Add(positional);
                offsets.Add(positional.Start);
            }

            for (var index = 0; index < node.Labels.Length; index++)
            {
                var label = node.Labels[index];
                if (label == word.Name)
                    return new Spelled(null, GesDocumentDiagnostic.DuplicateKey, node.KeyOffsets[index], GesSchemaDocumentCheck.FailureDetail.Of("the head word '{0}' gives '{1}' already", head, label));
                if (node.Positional is not null && label == valueField?.Name)
                    return new Spelled(null, GesDocumentDiagnostic.DuplicateKey, node.KeyOffsets[index], GesSchemaDocumentCheck.FailureDetail.Of("the positional value gives '{0}' already", label));
                keys.Add(label);
                values.Add(node.Children[index]);
                offsets.Add(node.KeyOffsets[index]);
            }

            if (node.Body is { } body)
            {
                if (bodyField is null)
                    return new Spelled(null, InvalidBlock, node.Offset, GesSchemaDocumentCheck.FailureDetail.Of(":{0} has no field marked 'block body', so a block '{1}' takes no body", schema.Name, head));
                if (Array.IndexOf(node.Labels, bodyField.Name) >= 0)
                    return new Spelled(null, GesDocumentDiagnostic.DuplicateKey, node.Offset, GesSchemaDocumentCheck.FailureDetail.Of("the label '{0}' gives the body already", bodyField.Name));
                keys.Add(bodyField.Name);
                values.Add(body);
                offsets.Add(node.Offset);
            }
        }

        var record = GesDocumentNode.Map(keys.ToArray(), values.ToArray(), offsets.ToArray());
        record.Start = node.Start;
        return new Spelled(record, "", 0, default);
    }

    // The schema types a part of a block may have among the types of its place: the alternatives of the field the part
    // fills, `part` for the positional value or the body, `label` for a labelled value, in each block-form schema whose head
    // words hold the head. A block no such schema takes gives none.
    internal static List<GesResolvedType> PartTypes(List<GesResolvedType> types, string head, GesSchemaBlockPart part, string label)
    {
        var result = new List<GesResolvedType>();
        foreach (var type in types)
        {
            if (type.Kind != GesSchemaTypeKind.Reference || type.Reference?.HeadWords is not { } words || Array.IndexOf(words, head) < 0) continue;
            var field = part == GesSchemaBlockPart.None ? GesSchemaRules.Field(type.Reference.Fields, label) : Field(type.Reference, part);
            if (field is not null) result.AddRange(field.Alternatives);
        }

        return result;
    }
}
