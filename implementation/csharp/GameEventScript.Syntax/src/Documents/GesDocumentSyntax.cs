// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Syntax;

internal enum GesDocumentNodeKind : byte
{
    Text,
    Boolean,
    Nothing,
    Tag,
    Number,
    List,
    Map,
    Dice,
    Bytes,
    Vector,
    Point,
    // An explicit form such as `:Range(1, 5)`, constructed by Runtime.
    Form,
    // The message of `:Message(Done(v: 1))` before its tags.
    Message,
    Handler,
    // The type value of `:Type(:Quantity(m))`, its canonical reference text in Name.
    TypeValue,
    // The handler set of `:HandlerSet(Stop(), Go(x))`, its Handler nodes in Children.
    HandlerSet,
    // A handle in its text form, built by Runtime.
    Handle,
    // A store reference such as `@hull.light`, which a store replaces by a handle (specs/Documents.md#references).
    Reference,
    // A bare name that only a field type gives a value, such as `fault.text` or `SetLevel(level)`, read against a schema
    // (specs/Documents.md#type-directed-names); its pending error is the one plain reading reports.
    Name,
    // A block `head positional, label: value { body }` read against a schema (specs/Documents.md#blocks): the head word
    // in Name, the labelled values in Labels, Children and KeyOffsets, the optional Positional value and Body List, the
    // offset of the body's `{` in Offset (-1 without a body), and the error reading reported for it before blocks.
    Block,
    // A part that could not be read, in a document whose errors are all reported (specs/Documents.md#all-errors).
    Error
}

// How a bare name is written.
internal enum GesDocumentNameForm : byte
{
    // `fault.text` or `GeneratorActions`: names joined by `.`.
    Word,
    // `SetLevel(level, _)`: a message name with its labels.
    Signature,
    // `@Generator`, `@Generator(:P)`, `:Navigation` or `:Quantity(m)`: a type reference, in its canonical text.
    Type
}

/// <summary>
/// A value of a read document. Scalars carry their recognized value; Runtime builds the values of forms, messages
/// and handlers.
/// </summary>
internal sealed class GesDocumentNode
{
    private static readonly GesDocumentNode[] NoChildren = [];

    private GesDocumentNode(GesDocumentNodeKind kind) => Kind = kind;

    internal GesDocumentNodeKind Kind { get; }

    // The Text value, the tag name, the lowercase form type, the message name, the handle text or the reference name.
    internal string Name { get; private init; } = "";

    internal bool Boolean { get; private init; }

    internal GesNumberLiteral Number { get; private init; }

    // Map keys, or the argument labels of a form, message or handler; `_` for an unlabeled one.
    internal string[] Labels { get; private init; } = [];

    internal GesDocumentNode[] Children { get; private init; } = NoChildren;

    internal int[] Rolls { get; private init; } = [];

    internal byte[] Bytes { get; private init; } = [];

    internal double X { get; private init; }

    internal double Y { get; private init; }

    internal double Z { get; private init; }

    internal GesQuantityUnit Unit { get; private init; }

    // The UTF-16 offset where this value starts, and of each key of a Map; schema checks report them.
    internal int Start { get; set; }

    internal int[] KeyOffsets { get; private init; } = [];

    // Whether each Map key is a handle in its text form rather than a Text; empty when no key is.
    internal bool[] HandleKeys { get; private init; } = [];

    // The UTF-16 offset of a form's `:`, where construction errors point.
    internal int Offset { get; private init; }

    // Whether a reference or complete handle of a store ends with `~`, which pins it to the named entry's hash.
    internal bool Pinned { get; private init; }

    // How a bare name is written, and the error plain reading reports for it.
    internal GesDocumentNameForm NameForm { get; private init; }

    internal GesDocumentDiagnostic? Pending { get; private init; }

    // A block's positional value and body List, or null.
    internal GesDocumentNode? Positional { get; private init; }

    internal GesDocumentNode? Body { get; private init; }

    // The explicit value a schema check gives a bare name: a Text, type value, handler or handler set node; for a block or a
    // lone word that spells a record, the record's Map node (specs/Schemas.md#document-checking).
    internal GesDocumentNode? Resolved { get; set; }

    // The first bare name or block of a value in reading order, or null; a block comes before its parts.
    internal static GesDocumentNode? FirstName(GesDocumentNode node)
    {
        if (node.Kind is GesDocumentNodeKind.Name or GesDocumentNodeKind.Block) return node;
        foreach (var child in node.Children)
            if (FirstName(child) is { } name)
                return name;
        return null;
    }

    internal static GesDocumentNode BareName(GesDocumentNameForm form, string name, string[] labels, GesDocumentDiagnostic pending)
        => new(GesDocumentNodeKind.Name) { NameForm = form, Name = name, Labels = labels, Pending = pending };

    internal static GesDocumentNode Block(string head, GesDocumentNode? positional, string[] labels, GesDocumentNode[] values, int[] labelOffsets, GesDocumentNode? body, int open, GesDocumentDiagnostic pending)
        => new(GesDocumentNodeKind.Block) { Name = head, Positional = positional, Labels = labels, Children = values, KeyOffsets = labelOffsets, Body = body, Offset = open, Pending = pending };

    internal static GesDocumentNode Error(int start) => new(GesDocumentNodeKind.Error) { Start = start };

    internal static GesDocumentNode Text(string value) => new(GesDocumentNodeKind.Text) { Name = value };

    internal static GesDocumentNode BooleanValue(bool value) => new(GesDocumentNodeKind.Boolean) { Boolean = value };

    internal static GesDocumentNode NothingValue() => new(GesDocumentNodeKind.Nothing);

    internal static GesDocumentNode Tag(string name) => new(GesDocumentNodeKind.Tag) { Name = name };

    internal static GesDocumentNode NumberValue(GesNumberLiteral number) => new(GesDocumentNodeKind.Number) { Number = number };

    internal static GesDocumentNode List(GesDocumentNode[] items) => new(GesDocumentNodeKind.List) { Children = items };

    internal static GesDocumentNode Map(string[] keys, GesDocumentNode[] values, int[]? keyOffsets = null, bool[]? handleKeys = null)
        => new(GesDocumentNodeKind.Map) { KeyOffsets = keyOffsets ?? [], Labels = keys, Children = values, HandleKeys = handleKeys ?? [] };

    internal static GesDocumentNode Handle(string text, bool pinned = false) => new(GesDocumentNodeKind.Handle) { Name = text, Pinned = pinned };

    internal static GesDocumentNode Reference(string name, bool pinned) => new(GesDocumentNodeKind.Reference) { Name = name, Pinned = pinned };

    // Whether a Map key is a handle or a reference; its label holds the text with the `@`.
    internal bool IsHandleKey(int index) => HandleKeys.Length > 0 && HandleKeys[index];

    // Whether a Map key is a reference: a handle key whose label has no type, as `@scout` has none.
    internal bool IsReferenceKey(int index) => IsHandleKey(index) && Labels[index].IndexOf(':') < 0;

    // Whether a part of the value could not be read.
    internal bool HoldsErrors(HashSet<GesDocumentNode>? broken)
    {
        if (Kind == GesDocumentNodeKind.Error || broken?.Contains(this) == true || Positional?.HoldsErrors(broken) == true || Body?.HoldsErrors(broken) == true) return true;
        foreach (var child in Children)
            if (child.HoldsErrors(broken)) return true;
        return false;
    }

    // A Map without some of its entries, in order.
    internal GesDocumentNode Without(HashSet<int> entries)
    {
        var map = Map(Kept(Labels), Kept(Children), Kept(KeyOffsets), Kept(HandleKeys));
        map.Start = Start;
        return map;

        T[] Kept<T>(T[] values)
        {
            var kept = new List<T>(values.Length);
            for (var index = 0; index < values.Length; index++)
                if (!entries.Contains(index)) kept.Add(values[index]);
            return kept.ToArray();
        }
    }

    // A copy with other labels and children, which a store uses to replace references.
    internal GesDocumentNode With(string[] labels, GesDocumentNode[] children) => new(Kind)
    {
        Name = Name,
        Boolean = Boolean,
        Number = Number,
        Labels = labels,
        Children = children,
        Rolls = Rolls,
        Bytes = Bytes,
        X = X,
        Y = Y,
        Z = Z,
        Unit = Unit,
        Start = Start,
        KeyOffsets = KeyOffsets,
        HandleKeys = HandleKeys,
        Offset = Offset,
        Pinned = Pinned,
        NameForm = NameForm,
        Pending = Pending,
        Positional = Positional,
        Body = Body,
        Resolved = Resolved
    };

    // A copy of a block with other parts, which a store uses to replace references.
    internal GesDocumentNode WithParts(GesDocumentNode? positional, GesDocumentNode[] children, GesDocumentNode? body) => new(Kind)
    {
        Name = Name,
        Labels = Labels,
        Children = children,
        Start = Start,
        KeyOffsets = KeyOffsets,
        Offset = Offset,
        Pending = Pending,
        Positional = positional,
        Body = body,
        Resolved = Resolved
    };

    internal static GesDocumentNode Dice(int[] rolls) => new(GesDocumentNodeKind.Dice) { Rolls = rolls };

    internal static GesDocumentNode BytesValue(byte[] bytes) => new(GesDocumentNodeKind.Bytes) { Bytes = bytes };

    internal static GesDocumentNode Spatial(bool point, double x, double y, double z, GesQuantityUnit unit)
        => new(point ? GesDocumentNodeKind.Point : GesDocumentNodeKind.Vector) { X = x, Y = y, Z = z, Unit = unit };

    internal static GesDocumentNode Form(string type, string[] labels, GesDocumentNode[] arguments, int offset)
        => new(GesDocumentNodeKind.Form) { Name = type, Labels = labels, Children = arguments, Offset = offset };

    internal static GesDocumentNode Message(string name, string[] labels, GesDocumentNode[] arguments, int offset)
        => new(GesDocumentNodeKind.Message) { Name = name, Labels = labels, Children = arguments, Offset = offset };

    internal static GesDocumentNode Handler(string name, string[] labels) => new(GesDocumentNodeKind.Handler) { Name = name, Labels = labels };

    internal static GesDocumentNode TypeValue(string reference) => new(GesDocumentNodeKind.TypeValue) { Name = reference };

    internal static GesDocumentNode HandlerSet(GesDocumentNode[] handlers) => new(GesDocumentNodeKind.HandlerSet) { Children = handlers };
}

internal enum GesDocumentSchemaSyntax : byte
{
    None,
    // `:Schema(:DriveUnit)`: the root is a Record of that type.
    Type,
    // `:Schema('DriveUnit.gess')`: the root is a Map carrying the path.
    File
}

/// <summary>
/// The error of an unreadable document: its stable code and its UTF-16 range, which starts at the position the code
/// reports. A limit error also names the limit and its value.
/// </summary>
internal sealed record GesDocumentDiagnostic(string Code, int Start, int End, string? LimitName = null, int LimitValue = 0)
{
    internal const string InvalidKey = "document.invalidKey";
    internal const string MissingColon = "document.missingColon";
    internal const string DuplicateKey = "document.duplicateKey";
    internal const string UnquotedText = "document.unquotedText";
    internal const string UnknownUnit = "document.unknownUnit";
    internal const string AmbiguousUnit = "document.ambiguousUnit";
    internal const string InvalidLiteral = "document.invalidLiteral";
    internal const string UnknownType = "document.unknownType";
    internal const string UnexpectedToken = "document.unexpectedToken";
    internal const string UnclosedBracket = "document.unclosedBracket";
    internal const string UnclosedText = "document.unclosedText";
    internal const string InvalidSchemaHeader = "document.invalidSchemaHeader";
    internal const string MisplacedSchemaHeader = "document.misplacedSchemaHeader";
    internal const string LimitExceeded = "document.limitExceeded";
    internal const string InvalidHandle = "document.invalidHandle";
    internal const string UnexpectedModule = "document.unexpectedModule";

    // The English explanation of an error code for highlighters and tools; it is not part of the contract.
    internal static string Explain(string code, string? limitName, int limitValue) => code switch
    {
        InvalidKey => "An entry must start with a key; a record field must be a field name.",
        MissingColon => "A key must be followed by ':' on its line.",
        DuplicateKey => "This key is already used in its container.",
        UnquotedText => "Text values must be quoted.",
        UnknownUnit => "The number has an unknown unit.",
        AmbiguousUnit => "The data unit is ambiguous; write kB or KiB, or kB/s or KiB/s for a rate.",
        InvalidLiteral => "This is not a valid literal.",
        UnknownType => "Documents know only the built-in types.",
        UnexpectedToken => "An entry, separator or closing bracket is expected here.",
        UnclosedBracket => "This bracket is never closed.",
        UnclosedText => "This Text is never closed.",
        InvalidSchemaHeader => "A schema header names one record type or a schema file; a store header one or more distinct handle types.",
        MisplacedSchemaHeader => "The schema header must come before the first entry.",
        InvalidHandle => "This is not a handle, or a handle key has a version.",
        UnexpectedModule => "Module blocks belong only in the body of one store type.",
        LimitExceeded => $"The document exceeds {limitName ?? "a limit"} ({limitValue}).",
        _ => "This is not a valid document."
    };
}

/// <summary>
/// A read document: the Map root of its entries and its schema reference, or the first error that stops reading.
/// Construction of explicit forms and the Range materialization total are left to Runtime.
/// </summary>
internal sealed class GesDocumentSyntax(string text, GesDocumentNode? root, GesDocumentSchemaSyntax schema, string schemaName, GesDocumentDiagnostic? diagnostic)
{
    internal string Text { get; } = text;

    // The locations of the text's offsets.
    internal GesDocumentLines Lines => _lines ??= new GesDocumentLines(Text);
    private GesDocumentLines? _lines;

    // The entries as a Map node, absent when reading failed.
    internal GesDocumentNode? Root { get; } = root;

    internal GesDocumentSchemaSyntax Schema { get; } = schema;

    // The record type name or the file path of the schema.
    internal string SchemaName { get; } = schemaName;

    internal GesDocumentDiagnostic? Diagnostic { get; } = diagnostic;

    // Every reading error where all were asked for, which leaves a root with error nodes unless a limit or the header ended
    // reading; else empty.
    internal GesDocumentDiagnostic[] Diagnostics { get; init; } = [];

    // The containers in which an entry failed to read, so that they may lack what the text holds; null without one.
    internal HashSet<GesDocumentNode>? Broken { get; init; }

    // Whether the schema header could be read, or none stands there.
    internal bool HasReadableHeader { get; init; } = true;

    // Whether a value is a bare name, which only a schema check gives a value.
    internal bool HasNames { get; init; }

    // The offsets of the head words of the blocks read before any error, in text order.
    internal int[] BlockHeads { get; init; } = [];

    /// <summary>The 1-based line and column of a UTF-16 offset, in Unicode scalars; CRLF is one line break and a
    /// leading byte order mark is not counted.</summary>
    internal static (int Line, int Column) Location(string text, int offset)
    {
        var line = 1;
        var column = 1;
        var index = GesDocumentLines.Start(text);
        GesDocumentLines.Walk(text, offset, ref index, ref line, ref column);
        return (line, column);
    }
}

/// <summary>The lines and columns of many offsets of one text, each exactly what <see cref="GesDocumentSyntax.Location"/> gives for
/// it. It keeps the location of about every <see cref="Interval"/>th place it passed, so each answer walks a short way.</summary>
internal sealed class GesDocumentLines(string text)
{
    internal const int Interval = 256;

    // The first place at or after each multiple of the interval at which a walk through the whole text stops.
    private readonly List<(int Index, int Line, int Column)> _places = [];

    internal string Text { get; } = text;

    internal (int Line, int Column) Location(int offset)
    {
        var place = (Index: Start(Text), Line: 1, Column: 1);
        var number = Math.Min(offset, Text.Length) / Interval;
        if (number > 0)
        {
            var last = _places.Count > 0 ? _places[_places.Count - 1] : place;
            while (_places.Count < number)
            {
                Walk(Text, (_places.Count + 1) * Interval, ref last.Index, ref last.Line, ref last.Column, whole: true);
                _places.Add(last);
            }

            // A place after a line break or a character of two units may lie one unit behind the offset.
            if (_places[number - 1].Index > offset) number--;
            if (number > 0) place = _places[number - 1];
        }

        Walk(Text, offset, ref place.Index, ref place.Line, ref place.Column);
        return (place.Line, place.Column);
    }

    // The end of the token at an offset: a name with the `:`, `@` or `#` before it, a number, a quoted text on its line or one
    // symbol; the offset itself at a space or the end of a line or of the text.
    internal static int TokenEnd(string text, int offset)
    {
        if (offset >= text.Length || text[offset] is ' ' or '\t' or '\n' or '\r') return offset;
        var end = offset;
        if (text[offset] is '\'' or '"')
        {
            if (GesTextLiteralReader.Read(text, ref end) is null) end = text.Length;
            var line = text.AsSpan(offset, end - offset).IndexOfAny('\n', '\r');
            return line < 0 ? end : offset + line;
        }

        if (text[offset] == '@' && GesHandleLiteral.Read(text, offset, out _, out _) is var handle && handle > offset) return handle;
        if (text[end] is ':' or '@' or '#') end++;
        while (end < text.Length && (GesText.IsAsciiLetter(text[end]) || GesText.IsAsciiDigit(text[end]) || text[end] is '_' or '.' or '%' or '+' or '-' or '°')) end++;
        return end > offset + 1 || end > offset && text[offset] is not (':' or '@' or '#') ? end : offset + GesText.ScalarUtf16LengthAt(text, offset);
    }

    // The first index that counts: after a leading byte order mark.
    internal static int Start(string text) => text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;

    // Moves a location to an offset. An offset between the two units of a CRLF counts the CR as a line break, unless the walk
    // takes a `whole` one.
    internal static void Walk(string text, int offset, ref int index, ref int line, ref int column, bool whole = false)
    {
        while (index < offset && index < text.Length)
        {
            var c = text[index++];
            if (c is '\n' or '\r')
            {
                if (c == '\r' && index < text.Length && text[index] == '\n' && (whole || index < offset)) index++;
                line++;
                column = 1;
            }
            else
            {
                if (char.IsHighSurrogate(c) && index < text.Length && char.IsLowSurrogate(text[index])) index++;
                column++;
            }
        }
    }
}

internal enum GesStoreItemKind : byte
{
    // An `import 'path'` of a further store file, in a body or at the root of a file of several types.
    Import,
    // `key: value` in a body or in a module block.
    Entry,
    // `key: import 'path'`, whose state comes from a state document.
    EntryImport,
    // The opening `@Type {` of a section; its key is the type name and its key offset that of the `@`.
    Section
}

/// <summary>One item of a store file: an entry with its module, key and value, an import with its path, or the
/// opening of a section.</summary>
internal sealed class GesStoreItem(GesStoreItemKind kind, string section, string module, string key, int keyOffset, GesDocumentNode? value, string path, int pathOffset, GesStoreKey? name = null)
{
    internal GesStoreItemKind Kind { get; } = kind;

    // The type name of the body holding the item, without `@`: the section's, or the header's type at the root of a
    // file of one type; empty for an import at the root of a file of several types.
    internal string Section { get; } = section;

    // The module name of the block holding the entry, empty at the root.
    internal string Module { get; } = module;

    internal string Key { get; } = key;

    internal int KeyOffset { get; } = keyOffset;

    // The entry's Map value, which may contain references.
    internal GesDocumentNode? Value { get; } = value;

    // The import path as written, and the offset of its opening quote.
    internal string Path { get; } = path;

    internal int PathOffset { get; } = pathOffset;

    // How an entry's key is written: quoting and part; null for an import or a section.
    internal GesStoreKey? Name { get; } = name;
}

/// <summary>
/// The written form of an entry's key: whether the id segment is quoted, the part after `/` and whether it is quoted, and the
/// offset of the module name of the block holding the entry. The store reader interprets it by the type's id form.
/// </summary>
internal sealed class GesStoreKey(string id, bool idQuoted, string? part, bool partQuoted, int moduleOffset)
{
    // The id segment's value: the text of a bare segment, the Text of a quoted one.
    internal string Id { get; } = id;

    internal bool IdQuoted { get; } = idQuoted;

    // The part's value, null without a part.
    internal string? Part { get; } = part;

    internal bool PartQuoted { get; } = partQuoted;

    // The offset of the module name, -1 outside a module block.
    internal int ModuleOffset { get; } = moduleOffset;
}

/// <summary>
/// A read store file (specs/Documents.md#store-files): its handle types and items, or the first error. A text
/// without a <c>:Store</c> header is no store file and has no error.
/// </summary>
internal sealed class GesStoreSyntax(string text, bool isStore, string[] typeNames, int headerOffset, GesStoreItem[] items, GesDocumentDiagnostic? diagnostic)
{
    internal string Text { get; } = text;

    internal bool IsStore { get; } = isStore;

    // The distinct handle type names of the header in written order, without `@`.
    internal string[] TypeNames { get; } = typeNames;

    // The offset of the header's `:`.
    internal int HeaderOffset { get; } = headerOffset;

    internal GesStoreItem[] Items { get; } = items;

    internal GesDocumentDiagnostic? Diagnostic { get; } = diagnostic;

    // Every reading error where all were asked for, which leaves the items that could be read; else empty.
    internal GesDocumentDiagnostic[] Diagnostics { get; init; } = [];

    // The containers in which an entry failed to read; null without one.
    internal HashSet<GesDocumentNode>? Broken { get; init; }

    // False where an error hides which types the file names.
    internal bool HasReadableHeader { get; init; } = true;

    // The offsets of the head words of the blocks read before any error, in text order.
    internal int[] BlockHeads { get; init; } = [];
}
