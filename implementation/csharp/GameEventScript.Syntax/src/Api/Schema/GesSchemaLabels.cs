// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The label rules of messages that may leave out arguments (specs/Schemas.md#values-and-documents), on which reading and the message checks agree.
internal static class GesSchemaLabels
{
    // The label of an argument; an unlabeled one has the label _.
    internal static string Label(GesResolvedField field) => field.Unlabeled ? "_" : field.Name;

    // What a declared argument gets from the given ones: the next of them, its default, nothing because it is optional, or a fault.
    internal enum Filling : byte
    {
        Given,
        Default,
        Nothing,
        Missing,
        Unknown
    }

    // The label rule of the lenient read for one declared argument; `next` is the label of the next given one, null after the last.
    // An unknown label names its own argument (the message itself), as a label left over at the end does.
    internal static Filling Fill(GesResolvedDeclaration current, int argument, string? next)
    {
        var field = current.Fields[argument];
        if (next is not null && next == Label(field)) return Filling.Given;
        if (field.Default is not null) return Filling.Default;
        if (field.Marker == GesSchemaFieldMarker.Optional) return Filling.Nothing;
        return next is not null && !Declared(current, argument, next) ? Filling.Unknown : Filling.Missing;
    }

    // Whether the lenient read finds no fault with these labels. The message
    // that the envelope of a set with parameters carries is not judged.
    internal static bool Completes(GesSchema schema, IReadOnlyList<string> labels)
    {
        var declaration = schema.Declaration;
        var count = labels.Count;
        if (declaration.Kind == GesSchemaKind.Messages)
        {
            if (count == 0 || labels[count - 1] != GesSchemaSet.MessageLabel) return false;
            count--;
        }

        var position = 0;
        for (var argument = 0; argument < declaration.Fields.Length; argument++)
        {
            var filling = Fill(declaration, argument, position < count ? labels[position] : null);
            if (filling is Filling.Missing or Filling.Unknown) return false;
            if (filling == Filling.Given) position++;
        }

        return position == count;
    }

    // Whether a label is declared at or after an argument, so that a missing argument rather than a wrong label stops a read.
    private static bool Declared(GesResolvedDeclaration schema, int from, string label)
    {
        for (var index = from; index < schema.Fields.Length; index++)
            if (Label(schema.Fields[index]) == label) return true;
        return false;
    }
}
