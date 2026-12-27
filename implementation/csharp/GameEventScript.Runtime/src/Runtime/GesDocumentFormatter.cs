// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime;

// The recommended document layout of specs/Documents.md. Only its round trip through GesLiteralParser is normative.
internal static class GesDocumentFormatter
{
    internal static string Print(GesDocument document, GesDocumentFormat format) => Print(document, format, null);

    // Prints a document; with the syntax root of the text it was read from, every Map keeps the entry order of that text.
    internal static string Print(GesDocument document, GesDocumentFormat format, GesDocumentNode? root)
    {
        var builder = new StringBuilder();
        if (document.Schema is { } schema)
        {
            builder.Append(":Schema(");
            if (schema.Kind == GesDocumentSchemaKind.Type) builder.Append(':').Append(schema.Name);
            else GesTextLiteralReader.AppendQuoted(builder, schema.Name);
            builder.Append(")\n");
        }
        var entries = document.Entries;
        var order = Order(entries, root);
        for (var position = 0; position < order.Count; position++)
        {
            var (i, node) = order[position];
            var start = builder.Length;
            AppendKey(builder, entries, i);
            builder.Append(": ");
            WriteValue(builder, entries.ValueAt(i), 0, ScalarLength(builder, start), format, commas: false, null, null, node, BlockPlace.None);
            builder.Append('\n');
        }
        return builder.ToString();
    }

    // Writes a document checked against its schema (specs/Documents.md#recommended-layout): its header, then the
    // fields of its record, whose values its fields read by name are written bare and whose nested records are Maps.
    internal static string PrintChecked(bool typeHeader, string schemaName, GesValue record, GesResolvedDeclaration schema, GesDocumentNode? root, GesDocumentFormat format)
    {
        var builder = new StringBuilder(":Schema(");
        if (typeHeader) builder.Append(':').Append(schemaName);
        else GesTextLiteralReader.AppendQuoted(builder, schemaName);
        builder.Append(")\n");
        var entries = record.ObjectValue is GesCustomObject custom ? custom.Map : (GesValueMap)record.ObjectValue!;
        var order = Order(entries, root, schema);
        for (var position = 0; position < order.Count; position++)
        {
            var (i, node) = order[position];
            var start = builder.Length;
            AppendKey(builder, entries, i);
            builder.Append(": ");
            WriteValue(builder, entries.ValueAt(i), 0, ScalarLength(builder, start), format, commas: false, schema.Scope, EntryTypes(entries, i, schema, null), node, Places(format, schema.Scope));
            builder.Append('\n');
        }

        return builder.ToString();
    }

    // Writes one value's literal text; handles print only where a document reads them back.
    internal static string Format(in GesValue value, GesDocumentFormat format, bool handles = false)
    {
        if (!IsPrintable(in value, handles)) throw new ArgumentException("The value has no readable literal text.", nameof(value));
        var builder = new StringBuilder();
        WriteValue(builder, value, 0, 0, format, commas: true, null, null, null, BlockPlace.None);
        return builder.ToString();
    }

    // Values whose literal text reads back: no External values or Handlers of a system endpoint, positive Dice rolls
    // and Record type names that follow the TypeName grammar, at every level. Only documents read handles back; with
    // `geometry`, the geometry library's values print as the Maps and Lists a checked document reads back as them.
    internal static bool IsPrintable(in GesValue value, bool handles = false, bool geometry = false)
    {
        switch (value.Kind)
        {
            case List when value.ObjectValue is GesValue[] list:
                foreach (var item in list)
                    if (!IsPrintable(in item, handles, geometry)) return false;
                return true;
            case Map when value.ObjectValue is GesValueMap map:
                return IsPrintable(map, handles, geometry);
            case Custom when value.ObjectValue is GesCustomObject record:
                return GesText.IsTypeName(record.TypeName) && IsPrintable(record.Map, handles, geometry);
            case Dice:
                if (value.ObjectValue is int[] rolls)
                    foreach (var roll in rolls)
                        if (roll <= 0) return false;
                return true;
            case Message when value.ObjectValue is GameEventScriptMessage message:
                for (var i = 0; i < message.Arguments.Count; i++)
                    if (!IsPrintable(message.Arguments[i], handles, geometry)) return false;
                return true;
            case Nothing when value.IsFailure:
                return IsPrintable(value.FailureDetails, handles, geometry);
            case Nothing or GesBytecodeTypeKind.Boolean or Integer or Float or Percentage or Tag or Text or Bytes or Vector or Point
                or GesBytecodeTypeKind.Range or Series or GesBytecodeTypeKind.Type or GesBytecodeTypeKind.HandlerSet or (>= Instant and <= Duration):
                return true;
            case GesBytecodeTypeKind.Handle:
                return handles;
            case Handler:
                return value.ObjectValue is GesMessageSignature signature && !GesSystemEndpoints.IsSystemEndpointName(signature.Name);
            default:
                return geometry && Geometry(in value) is not null;
        }
    }

    private static bool IsPrintable(GesValueMap map, bool handles, bool geometry)
    {
        if (map.HasHandleKeys && !handles) return false;
        for (var i = 0; i < map.Length; i++)
        {
            var item = map.ValueAt(i);
            if (!IsPrintable(in item, handles, geometry)) return false;
        }
        return true;
    }

    // A Box as the Map of its corners, a Poly as the List of its points and a Disc as the Map of its centre and radius, in
    // the unit of the value, as a checked document writes them (specs/Schemas.md#geometry); null for any other value.
    private static GesValue? Geometry(in GesValue value)
    {
        switch (value.ExternalValue)
        {
            case GesGeometryLibrary.BoxValue box:
                return GesValue.GesMap(["lower", "upper"], [box.Box.Min.ToValue(box.Unit), box.Box.Max.ToValue(box.Unit)]);
            case GesGeometryLibrary.PolyValue poly:
                var points = new GesValue[poly.Poly.Points.Count];
                for (var index = 0; index < points.Length; index++) points[index] = poly.Poly.Points[index].ToValue(poly.Unit);
                return GesValue.GesList(points);
            case GesGeometryLibrary.DiscValue disc:
                return GesValue.GesMap(["center", "radius"], [disc.Disc.Center.ToValue(disc.Unit), GesValue.GesFloat(disc.Disc.Radius, disc.Unit)]);
            default:
                return null;
        }
    }

    // Writes a value inline when it fits from the current column, otherwise a non-empty container in block form.
    // Documents separate block entries by line breaks; single values add commas so that `parse` reads them back.
    // `scope` and `types` are the schema set and the schema types of the value in a store of a type with a state schema.
    // `node` is the syntax of the value in the text it was read from, whose Map entry order printing keeps, or null.
    // `place` says whether the value may be written as a block.
    internal static void WriteValue(
        StringBuilder builder,
        GesValue value,
        int level,
        int column,
        GesDocumentFormat format,
        bool commas,
        GesFileScope? scope,
        GesResolvedType[]? types,
        GesDocumentNode? node,
        BlockPlace place)
    {
        if (Geometry(in value) is { } shape) value = shape;
        if (!IsBlockContainer(in value))
        {
            AppendInline(builder, in value, format, int.MaxValue, scope, types, node, place);
            return;
        }
        if (BlockOf(in value, scope, types, place, out var leaf) is { } block && !leaf)
        {
            WriteBlock(builder, value, block, level, format, scope!, node);
            return;
        }
        // An attempt that does not fit its line is taken back. A lone word may be shorter than the entries of its record tell, so
        // where blocks may stand every value is measured.
        var children = Inner(place, format, scope);
        var remaining = format.LineWidth - column;
        var left = remaining;
        var start = builder.Length;
        if (remaining >= 0 && (children != BlockPlace.None || TakesLeast(ref left, in value, types)))
        {
            if (AppendInline(builder, in value, format, Stop(start, remaining), scope, types, node, place) && Fits(builder, start, remaining)) return;
            builder.Length = start;
        }

        switch (value.ObjectValue)
        {
            case GesValue[] list:
                builder.Append("[\n");
                for (var i = 0; i < list.Length; i++)
                {
                    Indent(builder, level + 1, format);
                    WriteValue(builder, list[i], level + 1, (level + 1) * format.Indentation, format, commas, scope, Elements(types), Element(node, i, list.Length), children);
                    if (commas && i < list.Length - 1) builder.Append(',');
                    builder.Append('\n');
                }
                Indent(builder, level, format);
                builder.Append(']');
                break;
            case GesValueMap map when MapOf(in value, scope, types) is { } declaration:
                WriteMapBlock(builder, map, level, format, commas, scope, declaration, types, RecordNode(node, declaration), children);
                break;
            case GesValueMap map:
                WriteMapBlock(builder, map, level, format, commas, scope, null, types, node, children);
                break;
            case GesCustomObject record when MapOf(in value, scope, types) is { } declaration:
                WriteMapBlock(builder, record.Map, level, format, commas, scope, declaration, null, RecordNode(node, declaration), children);
                break;
            case GesCustomObject record:
                builder.Append(":Record(");
                GesTextLiteralReader.AppendQuoted(builder, record.TypeName);
                builder.Append(", ");
                WriteMapBlock(builder, record.Map, level, format, commas, null, null, null, RecordNode(node, null), BlockPlace.None);
                builder.Append(')');
                break;
        }
    }

    // Takes the fewest scalars a value can be written in from the room left, and returns false once they do not fit: one for a
    // scalar, and for a container its brackets and separators, of two scalars per entry, with three more for a key and its
    // colon. It tells from their number of entries alone that most containers which need several lines do, without writing a
    // line of them only to take it back, once per level that holds them.
    private static bool TakesLeast(ref int left, in GesValue value, GesResolvedType[]? types)
    {
        switch (value.ObjectValue)
        {
            case GesValue[] list when value.Kind == List:
                var elements = Elements(types);
                foreach (ref readonly var item in list.AsSpan())
                {
                    left -= 2;
                    if (!TakesLeast(ref left, in item, elements)) return false;
                }

                break;
            case GesValueMap map:
                return TakesLeast(ref left, map, RecordOf(types, null), types);
            case GesCustomObject record:
                return TakesLeast(ref left, record.Map, RecordOf(types, record.TypeName), null);
            default:
                left--;
                break;
        }

        return left >= 0;
    }

    private static bool TakesLeast(ref int left, GesValueMap map, GesResolvedDeclaration? record, GesResolvedType[]? types)
    {
        for (var index = 0; index < map.Length; index++)
        {
            if (record is { Computed.Length: > 0 } && IsComputed(record, map.KeyAt(index))) continue;
            left -= 5;
            var entry = map.ValueAt(index);
            if (!TakesLeast(ref left, in entry, IsBlockContainer(in entry) ? EntryTypes(map, index, record, types) : null)) return false;
        }

        return left >= 0;
    }

    // The length of the builder at which measuring a text from `start` on stops, because it cannot fit: more than twice the
    // remaining UTF-16 units exceed the remaining scalars, so each nesting level renders at most about one line.
    internal static int Stop(int start, int remaining) => remaining > (int.MaxValue - 1 - start) / 2 ? int.MaxValue - 1 : start + (2 * remaining);

    // Whether the text from `start` on has no more scalars than remain; it never has more than UTF-16 units.
    internal static bool Fits(StringBuilder builder, int start, int remaining) => builder.Length - start <= remaining || ScalarLength(builder, start) <= remaining;

    // Where a value may be written as a block (specs/Documents.md#recommended-layout): nowhere, only as a lone word, such
    // as a block's positional or labelled value, or also with parts and a body.
    internal enum BlockPlace
    {
        None,
        Leaf,
        Full
    }

    // The place of a container's entries: blocks only when the options ask for them and a schema directs printing.
    internal static BlockPlace Places(GesDocumentFormat format, GesFileScope? scope) => format.Blocks && scope is not null ? BlockPlace.Full : BlockPlace.None;

    // The place of the entries of a container at a place: inside a block's part, at any depth, only lone words.
    private static BlockPlace Inner(BlockPlace place, GesDocumentFormat format, GesFileScope? scope) => place == BlockPlace.Leaf ? BlockPlace.Leaf : Places(format, scope);

    // The schema a record is written as a block of at its place, or null: a schema with a block form whose head word the
    // record holds, written where reading the block back gives that record (specs/Schemas.md#block-documents). A block
    // with parts or a body needs the alternative its head chooses; a lone word (`leaf`, the record holds only its word)
    // needs no earlier alternative that could read the word as another bare name, since a lone word takes the first.
    private static GesResolvedDeclaration? BlockOf(in GesValue value, GesFileScope? scope, GesResolvedType[]? types, BlockPlace place, out bool leaf)
    {
        leaf = false;
        if (place == BlockPlace.None || scope is null || types is null) return null;
        GesValueMap map;
        GesResolvedType? target = null;
        switch (value.ObjectValue)
        {
            case GesValueMap fields when value.Kind == Map:
                map = fields;
                if (MapOf(in value, scope, types) is not { } only) return null;
                target = Array.Find(types, type => type.Kind == GesSchemaTypeKind.Reference && type.Reference == only);
                break;
            case GesCustomObject record:
                map = record.Map;
                target = Array.Find(types, type => type.Kind == GesSchemaTypeKind.Reference && type.Reference?.Name == record.TypeName);
                break;
            default:
                return null;
        }

        if (target?.Reference is not { HeadWords: { } words } schema || GesSchemaBlocks.Field(schema, GesSchemaBlockPart.Word) is not { } word
            || map.Get(word.Name) is not { Kind: Tag } tag)
            return null;
        var head = tag.AsText();
        if (head.IndexOf('.') >= 0 || Array.IndexOf(words, head) < 0) return null;
        // Computed fields are never written, so they take no part of the block.
        var stored = 0;
        for (var index = 0; index < map.Length; index++)
        {
            if (IsComputed(schema, map.KeyAt(index))) continue;
            if (Array.Find(schema.Fields, field => field.Name == map.KeyAt(index)) is null) return null;
            stored++;
        }

        leaf = stored == 1;
        if (!leaf) return place == BlockPlace.Full && GesSchemaBlocks.Alternative(types, head, out _) == target ? schema : null;
        foreach (var type in types)
        {
            if (type == target) return schema;
            var takes = type.Kind switch
            {
                GesSchemaTypeKind.Text or GesSchemaTypeKind.Tag => type.TakesName,
                GesSchemaTypeKind.HandlerSet => scope.MessageNamed(head) is not null,
                GesSchemaTypeKind.Reference => type.Reference?.HeadWords is { } other && Array.IndexOf(other, head) >= 0,
                GesSchemaTypeKind.Dependent => true,
                _ => false
            };
            if (takes) return null;
        }

        return null;
    }

    // Writes a record as a block: the head word, the positional value, the labelled values and the body, whose elements
    // stand on their own lines (specs/Documents.md#recommended-layout). Parts are written as values, never as blocks with
    // parts or a body; labels follow the text's order, or the declared field order when no text gives one.
    private static void WriteBlock(StringBuilder builder, GesValue value, GesResolvedDeclaration schema, int level, GesDocumentFormat format, GesFileScope scope, GesDocumentNode? node)
    {
        var map = Fields(in value);
        var word = GesSchemaBlocks.Field(schema, GesSchemaBlockPart.Word)!;
        var positional = GesSchemaBlocks.Field(schema, GesSchemaBlockPart.Value);
        var body = GesSchemaBlocks.Field(schema, GesSchemaBlockPart.Body);
        var fields = RecordNode(node, schema);
        var order = Order(map, fields, schema);
        if (fields is null) order = order.Declared(map, schema);
        builder.Append(map.Get(word.Name)!.Value.AsText());
        var parts = 0;
        if (positional is not null && map.IndexOfKey(positional.Name) is var at and >= 0)
        {
            builder.Append(' ');
            WriteValue(builder, map.ValueAt(at), level, LineColumn(builder), format, commas: false, scope, positional.Alternatives, order.NodeOf(at), BlockPlace.Leaf);
            parts++;
        }

        for (var position = 0; position < order.Count; position++)
        {
            var (index, entry) = order[position];
            var key = map.KeyAt(index);
            if (key == word.Name || key == positional?.Name || key == body?.Name) continue;
            builder.Append(parts++ == 0 ? " " : ", ");
            AppendKey(builder, map, index);
            builder.Append(": ");
            WriteValue(builder, map.ValueAt(index), level, LineColumn(builder), format, commas: false, scope, EntryTypes(map, index, schema, null), entry, BlockPlace.Leaf);
        }

        if (body is null || map.IndexOfKey(body.Name) is not (var open and >= 0)) return;
        var elements = map.ValueAt(open).ObjectValue as GesValue[] ?? [];
        if (elements.Length == 0)
        {
            builder.Append(" {}");
            return;
        }

        builder.Append(" {\n");
        var bodyNode = order.NodeOf(open);
        var types = Elements(body.Alternatives);
        for (var index = 0; index < elements.Length; index++)
        {
            Indent(builder, level + 1, format);
            WriteValue(builder, elements[index], level + 1, (level + 1) * format.Indentation, format, commas: false, scope, types, Element(bodyNode, index, elements.Length), BlockPlace.Full);
            builder.Append('\n');
        }

        Indent(builder, level, format);
        builder.Append('}');
    }

    // The fields of a record value, a Map or a Record.
    private static GesValueMap Fields(in GesValue value) => value.ObjectValue is GesCustomObject record ? record.Map : (GesValueMap)value.ObjectValue!;

    // The scalars of the current line written so far.
    private static int LineColumn(StringBuilder builder)
    {
        var start = builder.Length;
        while (start > 0 && builder[start - 1] != '\n') start--;
        return ScalarLength(builder, start);
    }

    // `record` is the schema whose fields the Map holds; otherwise `types` may make it a handle Map with typed values. `place`
    // says whether the entries may be written as blocks.
    private static void WriteMapBlock(
        StringBuilder builder,
        GesValueMap map,
        int level,
        GesDocumentFormat format,
        bool commas,
        GesFileScope? scope,
        GesResolvedDeclaration? record,
        GesResolvedType[]? types,
        GesDocumentNode? node,
        BlockPlace place)
    {
        var order = Order(map, node, record);
        if (order.Count == 0)
        {
            builder.Append("[:]");
            return;
        }

        builder.Append("[\n");
        for (var position = 0; position < order.Count; position++)
        {
            var (i, entry) = order[position];
            Indent(builder, level + 1, format);
            var start = builder.Length;
            AppendKey(builder, map, i);
            builder.Append(": ");
            WriteValue(builder, map.ValueAt(i), level + 1, (level + 1) * format.Indentation + ScalarLength(builder, start), format, commas, scope, EntryTypes(map, i, record, types), entry, place);
            if (commas && position < order.Count - 1) builder.Append(',');
            builder.Append('\n');
        }
        Indent(builder, level, format);
        builder.Append(']');
    }

    private static bool IsBlockContainer(in GesValue value) => value.ObjectValue switch
    {
        GesValue[] list => value.Kind == List && list.Length > 0,
        GesValueMap map => map.Length > 0,
        GesCustomObject record => record.Map.Length > 0,
        _ => false
    };

    // Appends the single-line form. With a finite stop, measuring ends early and returns false once the builder is longer than
    // stop or the text contains a line break, because it then cannot be printed inline.
    // A block with parts or a body is never inline, so a container that holds one is written in block form.
    internal static bool AppendInline(StringBuilder builder, in GesValue value, GesDocumentFormat format, int stop, GesFileScope? scope, GesResolvedType[]? types, GesDocumentNode? node, BlockPlace place)
    {
        if (Geometry(in value) is { } shape) return AppendInline(builder, in shape, format, stop, scope, types, node, place);
        if (scope is not null && Bare(in value, scope, types) is { } bare)
        {
            builder.Append(bare);
            return builder.Length <= stop;
        }

        if (value.IsTemporalValue && TemporalField(types, value.Kind))
        {
            // A date and time field reads its quoted ISO text (specs/Documents.md#type-directed-values).
            GesTextLiteralReader.AppendQuoted(builder, value.TemporalIso);
            return builder.Length <= stop;
        }

        if (BlockOf(in value, scope, types, place, out var leaf) is not null)
        {
            if (!leaf) return false;
            // A lone word: the record holds only its word field.
            builder.Append(Fields(in value).ValueAt(0).AsText());
            return builder.Length <= stop;
        }

        var children = Inner(place, format, scope);

        switch (value.Kind)
        {
            case Text:
                if (stop != int.MaxValue && value.TextValue.IndexOf('\n') >= 0) return false;
                GesTextLiteralReader.AppendQuoted(builder, value.TextValue);
                break;
            case Integer or Float when value.Unit != GesQuantityUnit.UnitNone:
                builder.Append(format.PrefixedUnits ? FormatQuantity(in value) : value.ToText);
                break;
            case List when value.ObjectValue is GesValue[] list:
                builder.Append('[');
                for (var i = 0; i < list.Length; i++)
                {
                    if (i > 0) builder.Append(", ");
                    if (!AppendInline(builder, in list[i], format, stop, scope, Elements(types), Element(node, i, list.Length), children)) return false;
                }
                builder.Append(']');
                break;
            // Where a schema directs printing, a failure without its alternative is a plain nothing.
            case Nothing when value.FailureTag is { } reason && (types is null ? scope is null : GesSchemaRules.FailureType(types) is not null):
                builder.Append(":Failure(#").Append(reason);
                if (value.FailureDetails is { IsNothing: false } details)
                {
                    builder.Append(", ");
                    if (!AppendInline(builder, in details, format, stop, scope, types is null ? null : GesSchemaRules.FailureType(types)!.Details, null, BlockPlace.None)) return false;
                }

                builder.Append(')');
                break;
            case Map when value.ObjectValue is GesValueMap map:
                var fields = MapOf(in value, scope, types);
                if (!AppendInlineMap(builder, map, format, stop, scope, fields, types, fields is null ? node : RecordNode(node, fields), children)) return false;
                break;
            case Custom when value.ObjectValue is GesCustomObject record && MapOf(in value, scope, types) is { } declaration:
                if (!AppendInlineMap(builder, record.Map, format, stop, scope, declaration, null, RecordNode(node, declaration), children)) return false;
                break;
            case Custom when value.ObjectValue is GesCustomObject record:
                builder.Append(":Record(");
                GesTextLiteralReader.AppendQuoted(builder, record.TypeName);
                builder.Append(", ");
                if (!AppendInlineMap(builder, record.Map, format, stop, null, null, null, RecordNode(node, null), BlockPlace.None)) return false;
                builder.Append(')');
                break;
            case Message when value.ObjectValue is GameEventScriptMessage message:
                builder.Append(":Message(").Append(message.Name).Append('(');
                for (var i = 0; i < message.Arguments.Count; i++)
                {
                    if (i > 0) builder.Append(", ");
                    var name = message.Arguments.NameAt(i);
                    if (name != "_") builder.Append(name).Append(": ");
                    if (!AppendInline(builder, message.Arguments[i], format, stop, null, null, null, BlockPlace.None)) return false;
                }
                builder.Append(')');
                for (var i = 0; i < message.Tags.Count; i++) builder.Append(i == 0 ? " with #" : ", #").Append(message.Tags[i]);
                builder.Append(')');
                break;
            default:
                builder.Append(value.ToText);
                break;
        }
        return builder.Length <= stop;
    }

    private static bool AppendInlineMap(
        StringBuilder builder,
        GesValueMap map,
        GesDocumentFormat format,
        int stop,
        GesFileScope? scope,
        GesResolvedDeclaration? record,
        GesResolvedType[]? types,
        GesDocumentNode? node,
        BlockPlace place)
    {
        var order = Order(map, node, record);
        if (order.Count == 0)
        {
            builder.Append("[:]");
            return builder.Length <= stop;
        }
        builder.Append('[');
        for (var position = 0; position < order.Count; position++)
        {
            var (i, entry) = order[position];
            if (position > 0) builder.Append(", ");
            AppendKey(builder, map, i);
            builder.Append(": ");
            var item = map.ValueAt(i);
            if (!AppendInline(builder, in item, format, stop, scope, EntryTypes(map, i, record, types), entry, place)) return false;
        }
        builder.Append(']');
        return builder.Length <= stop;
    }

    // The bare text of a value its schema types read by name (specs/Documents.md#type-directed-names) when reading it back
    // as a store value gives that name: a type, a handler, a declared message set, an anchored Text or Tag. Null otherwise.
    private static string? Bare(in GesValue value, GesFileScope scope, GesResolvedType[]? types)
    {
        if (types is null) return null;
        string? text;
        GesDocumentNameForm form;
        switch (value.Kind)
        {
            case GesBytecodeTypeKind.Type when Has(types, GesSchemaTypeKind.Type) && !Has(types, GesSchemaTypeKind.Handle):
                text = value.TypeReference?.Text;
                form = GesDocumentNameForm.Type;
                break;
            case Handler when Has(types, GesSchemaTypeKind.Handler) && value.ObjectValue is GesMessageSignature signature:
                text = signature.SignatureId.Replace(",", ", ");
                form = GesDocumentNameForm.Signature;
                break;
            case GesBytecodeTypeKind.HandlerSet when Has(types, GesSchemaTypeKind.HandlerSet) && !Anchored(types, GesSchemaTypeKind.Text)
                && !Anchored(types, GesSchemaTypeKind.Tag) && value.HandlerSet is { } set:
                text = scope.MessageSetOf(set);
                form = GesDocumentNameForm.Word;
                break;
            case Text when Anchored(types, GesSchemaTypeKind.Text) && !Has(types, GesSchemaTypeKind.HandlerSet) && !Anchored(types, GesSchemaTypeKind.Tag):
                text = value.TextValue;
                form = GesDocumentNameForm.Word;
                break;
            case Tag when Anchored(types, GesSchemaTypeKind.Tag) && !Has(types, GesSchemaTypeKind.HandlerSet) && !Anchored(types, GesSchemaTypeKind.Text):
                text = value.AsText();
                form = GesDocumentNameForm.Word;
                break;
            default:
                return null;
        }

        if (text is null || !GesDocumentReader.ReadsAsStoreName(text, form)) return null;
        // A word an earlier block-form or dependent alternative could take would read back as another value.
        return form != GesDocumentNameForm.Word || !TakenAsLeaf(types, text, value.Kind == GesBytecodeTypeKind.HandlerSet ? GesSchemaTypeKind.HandlerSet : value.Kind == Tag ? GesSchemaTypeKind.Tag : GesSchemaTypeKind.Text) ? text : null;
    }

    // Whether the schema types read a quoted text as a date and time value of the kind: the first alternative that takes a
    // text is that type; a Text, a dependent type or another date and time type before it keeps the explicit form.
    private static bool TemporalField(GesResolvedType[]? types, GesBytecodeTypeKind kind)
    {
        if (types is null) return false;
        foreach (var type in types)
        {
            if (type.Kind is GesSchemaTypeKind.Text or GesSchemaTypeKind.Dependent) return false;
            if (GesSchemaTypeNames.IsTemporal(type.Kind)) return GesSchemaValues.BytecodeKind(type.Kind) == kind;
        }

        return false;
    }

    // Whether an alternative before the first one of `kind` that reads a bare word (an anchored Text or Tag, a message set)
    // could take the word first, since a bare word takes the first alternative in source order that reads it
    // (specs/Schemas.md#block-documents): a schema with a block form whose head words contain the word, which reading the
    // lone word back would give its record, or a dependent type, whose types the document selects (conservative, as for
    // lone words in BlockOf). An anchor under `when` takes a bare word only where the clause applies, so the value keeps its
    // explicit form everywhere.
    private static bool TakenAsLeaf(GesResolvedType[] types, string word, GesSchemaTypeKind kind)
    {
        foreach (var type in types)
        {
            if (type.Kind == kind && (kind == GesSchemaTypeKind.HandlerSet || type.TakesName)) return type.When.Length > 0;
            if (type.Kind == GesSchemaTypeKind.Reference && type.Reference?.HeadWords is { } words && Array.IndexOf(words, word) >= 0) return true;
            if (type.Kind == GesSchemaTypeKind.Dependent) return true;
        }
        return false;
    }

    private static bool Has(GesResolvedType[] types, GesSchemaTypeKind kind)
    {
        foreach (var type in types)
            if (type.Kind == kind)
                return true;
        return false;
    }

    // Whether a Text alternative depends on an anchor, so that it reads a bare word.
    private static bool Anchored(GesResolvedType[] types, GesSchemaTypeKind kind)
    {
        foreach (var type in types)
            if (type.Kind == kind && type.TakesName)
                return true;
        return false;
    }

    // The schema of a record value, when its types hold exactly one record and it has that name (any name for a Map).
    private static GesResolvedDeclaration? RecordOf(GesResolvedType[]? types, string? typeName)
    {
        if (types is null) return null;
        GesResolvedDeclaration? found = null;
        foreach (var type in types)
        {
            if (type.Kind != GesSchemaTypeKind.Reference) continue;
            if (found is not null) return null;
            found = type.Reference;
        }

        return found is not null && (typeName is null || found.Name == typeName) ? found : null;
    }

    // The schema a record value is written as a Map of (specs/Documents.md#recommended-layout), or null. Beside another
    // alternative that takes a Map, such as `:Map` or `:Flags`, a Map is one of the schema only where the schema is the first
    // that holds it, and a Record is written as a Map only where no alternative before its schema holds that Map.
    private static GesResolvedDeclaration? MapOf(in GesValue value, GesFileScope? scope, GesResolvedType[]? types)
    {
        var record = value.ObjectValue as GesCustomObject;
        var schema = RecordOf(types, record?.TypeName);
        if (schema is null || scope is null || types!.Length == 1 || !GesSchemaValues.TakesMapInSeveral(types)) return schema;
        var map = record is null ? value : GesValue.GesMap(Stored(record.Map, schema));
        foreach (var type in types)
        {
            if (type.Reference == schema && type.Kind == GesSchemaTypeKind.Reference)
            {
                if (record is not null || GesSchemaValueCheck.Holds(type, map, scope)) return schema;
            }
            else if (GesSchemaValues.TakesMap(type) && GesSchemaValueCheck.Holds(type, map, scope)) return null;
        }

        return schema;
    }

    // The fields a document writes of a record: all but the computed ones.
    private static GesValueMap Stored(GesValueMap map, GesResolvedDeclaration schema)
    {
        if (schema.Computed.Length == 0) return map;
        var keys = new List<string>(map.Length);
        var values = new List<GesValue>(map.Length);
        for (var index = 0; index < map.Length; index++)
        {
            if (IsComputed(schema, map.KeyAt(index))) continue;
            keys.Add(map.KeyAt(index));
            values.Add(map.ValueAt(index));
        }

        return new GesValueMap(keys.ToArray(), values.ToArray());
    }

    // The types of a List's elements, when its types hold exactly one List.
    private static GesResolvedType[]? Elements(GesResolvedType[]? types)
    {
        if (types is null) return null;
        GesResolvedType[]? found = null;
        foreach (var type in types)
        {
            if (type.Kind != GesSchemaTypeKind.List) continue;
            if (found is not null) return null;
            found = type.Element;
        }

        return found;
    }

    // The entries of a Map in the order of its syntax node, each with the node of its value: first the keys the text
    // wrote, in their order, then any other entry (a schema default) in Map order. Without a Map node, Map order. The
    // computed fields of `record`, the schema whose fields the Map holds, are left out: a document never writes them
    // (specs/Schemas.md#computed-fields), and reading rejects one.
    private static EntryOrder Order(GesValueMap map, GesDocumentNode? node, GesResolvedDeclaration? record = null)
    {
        var fields = node is { Kind: GesDocumentNodeKind.Map } ? node : null;
        if (fields is null && record is not { Computed.Length: > 0 }) return new EntryOrder(map.Length, null);
        var order = new List<(int, GesDocumentNode?)>(map.Length);
        var used = new bool[map.Length];
        if (record is { Computed.Length: > 0 })
            for (var i = 0; i < map.Length; i++)
                used[i] = IsComputed(record, map.KeyAt(i));
        if (fields is not null)
            for (var j = 0; j < fields.Labels.Length; j++)
            {
                var index = fields.IsHandleKey(j) ? map.IndexOfHandle(GesHandle.Parse(fields.Labels[j])) : map.IndexOfKey(fields.Labels[j]);
                if (index < 0 || used[index]) continue;
                used[index] = true;
                order.Add((index, fields.Children[j]));
            }

        for (var i = 0; i < map.Length; i++)
            if (!used[i]) order.Add((i, null));
        return new EntryOrder(order.Count, order);
    }

    // The entries of a Map to write, in order; without a list all of them in Map order, which needs no storage.
    private readonly struct EntryOrder
    {
        private readonly List<(int Index, GesDocumentNode? Node)>? _entries;

        internal EntryOrder(int count, List<(int Index, GesDocumentNode? Node)>? entries)
        {
            Count = count;
            _entries = entries;
        }

        internal int Count { get; }

        internal (int Index, GesDocumentNode? Node) this[int position] => _entries is null ? (position, null) : _entries[position];

        // The order by the position of each entry's field in the schema.
        internal EntryOrder Declared(GesValueMap map, GesResolvedDeclaration schema)
        {
            var entries = new List<(int Index, GesDocumentNode? Node)>(Count);
            for (var position = 0; position < Count; position++) entries.Add(this[position]);
            entries.Sort((left, right) => Array.FindIndex(schema.Fields, field => field.Name == map.KeyAt(left.Index))
                .CompareTo(Array.FindIndex(schema.Fields, field => field.Name == map.KeyAt(right.Index))));
            return new EntryOrder(Count, entries);
        }

        // The syntax node of an entry, or null.
        internal GesDocumentNode? NodeOf(int index)
        {
            if (_entries is null) return null;
            foreach (var (at, node) in _entries)
                if (at == index)
                    return node;
            return null;
        }
    }

    // Whether a key names a computed field of the schema.
    internal static bool IsComputed(GesResolvedDeclaration? record, string key)
    {
        if (record is null) return false;
        foreach (var computed in record.Computed)
            if (computed.Name == key)
                return true;
        return false;
    }

    // The node of a List element, when the node is a List of the same length.
    private static GesDocumentNode? Element(GesDocumentNode? node, int index, int length)
        => node is { Kind: GesDocumentNodeKind.List } list && list.Children.Length == length ? list.Children[index] : null;

    // The field Map node of a record: a Map read as the record, the Map of an explicit `:Record(...)` form, or the Map a
    // block or lone word spells for the record's schema, whose entries follow the block's parts.
    private static GesDocumentNode? RecordNode(GesDocumentNode? node, GesResolvedDeclaration? schema) => node switch
    {
        { Kind: GesDocumentNodeKind.Map } => node,
        { Kind: GesDocumentNodeKind.Form, Name: "record", Children: [_, { Kind: GesDocumentNodeKind.Map } fields] } => fields,
        { Kind: GesDocumentNodeKind.Block or GesDocumentNodeKind.Name } when schema?.HeadWords is not null => GesSchemaBlocks.Record(node, schema).Record,
        _ => null
    };

    // The types of a schema's field; null for a name it does not declare.
    internal static GesResolvedType[]? FieldTypes(GesResolvedDeclaration record, string name)
    {
        foreach (var field in record.Fields)
            if (field.Name == name)
                return field.Alternatives;
        return null;
    }

    // The types of a Map entry's value: a field of the record the Map holds, or the value of a handle Map.
    private static GesResolvedType[]? EntryTypes(GesValueMap map, int index, GesResolvedDeclaration? record, GesResolvedType[]? types)
    {
        if (record is not null) return FieldTypes(record, map.KeyAt(index));
        if (types is null || map.HandleKey(index) is null) return null;
        GesResolvedType[]? found = null;
        foreach (var type in types)
        {
            if (type.Kind != GesSchemaTypeKind.Map || type.Handle is null) continue;
            if (found is not null) return null;
            found = type.Element;
        }

        return found;
    }

    private static void AppendKey(StringBuilder builder, GesValueMap map, int index)
    {
        var key = map.KeyAt(index);
        if (map.HandleKey(index) is not null) builder.Append(key);
        else if (GesText.IsFieldName(key)) builder.Append(key);
        else GesTextLiteralReader.AppendQuoted(builder, key);
    }

    // Writes a scalar quantity with the exact prefixed spelling whose magnitude is closest to [1, 1000).
    private static string FormatQuantity(in GesValue value)
    {
        var baseText = value.ToText;
        var number = value.Kind == Integer ? value.IntegerValue.ToString(CultureInfo.InvariantCulture) : GesNumber.FormatCanonicalFloat(value.FloatValue);
        if (!Decompose(number, out var negative, out var digits, out var exponent)) return baseText;
        var lead = digits.Length - 1 + exponent;
        string? spelling = null;
        var power = 0;
        var distance = Distance(lead);
        foreach (var suffix in GesQuantityUnits.Suffixes)
        {
            if (suffix.Unit != value.Unit || suffix.Factor != 1 || suffix.Exponent == 0) continue;
            var candidate = Distance(lead - suffix.Exponent);
            if (candidate >= distance) continue;
            distance = candidate;
            spelling = suffix.Text;
            power = suffix.Exponent;
        }
        if (spelling is null) return baseText;
        var text = DecimalText(negative, digits, exponent - power) + spelling;
        return GesTextNumberCast.Read(text, allowGrouping: false) is { } read && read.Kind == value.Kind && read.Unit == value.Unit
            && (value.Kind == Integer ? read.IntegerValue == value.IntegerValue : BitConverter.DoubleToInt64Bits(read.FloatValue) == BitConverter.DoubleToInt64Bits(value.FloatValue))
            ? text
            : baseText;
    }

    // Distance of a decimal leading-digit exponent from the magnitude interval [1, 1000).
    private static int Distance(int lead) => lead < 0 ? -lead : lead > 2 ? lead - 2 : 0;

    // Splits finite numeric text into sign, significant digits without leading or trailing zeros, and the exponent
    // of the last digit. Zero and infinities have no digits.
    private static bool Decompose(string text, out bool negative, out string digits, out int exponent)
    {
        negative = text.StartsWith("-", StringComparison.Ordinal);
        var body = negative ? text.Substring(1) : text;
        exponent = 0;
        var exponentIndex = body.IndexOfAny(['e', 'E']);
        if (exponentIndex >= 0)
        {
            exponent = int.Parse(body.AsSpan(exponentIndex + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            body = body.Substring(0, exponentIndex);
        }
        var point = body.IndexOf('.');
        if (point >= 0)
        {
            exponent -= body.Length - point - 1;
            body = body.Remove(point, 1);
        }
        digits = body.TrimStart('0');
        var trimmed = digits.TrimEnd('0');
        exponent += digits.Length - trimmed.Length;
        digits = trimmed;
        foreach (var c in digits)
            if (c is < '0' or > '9') return false;
        return digits.Length > 0;
    }

    private static string DecimalText(bool negative, string digits, int exponent)
    {
        var builder = new StringBuilder();
        if (negative) builder.Append('-');
        var lead = digits.Length - 1 + exponent;
        if (lead is < -6 or >= 21)
        {
            builder.Append(digits[0]);
            if (digits.Length > 1) builder.Append('.').Append(digits, 1, digits.Length - 1);
            return builder.Append('e').Append(lead.ToString(CultureInfo.InvariantCulture)).ToString();
        }
        if (exponent >= 0) return builder.Append(digits).Append('0', exponent).ToString();
        var point = digits.Length + exponent;
        if (point > 0) return builder.Append(digits, 0, point).Append('.').Append(digits, point, digits.Length - point).ToString();
        return builder.Append("0.").Append('0', -point).Append(digits).ToString();
    }

    internal static void Indent(StringBuilder builder, int level, GesDocumentFormat format) => builder.Append(' ', level * format.Indentation);

    internal static int ScalarLength(StringBuilder builder, int start)
    {
        var length = 0;
        for (var i = start; i < builder.Length; i++)
            if (!char.IsLowSurrogate(builder[i])) length++;
        return length;
    }
}
