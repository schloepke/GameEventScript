// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using Code = GameEventScript.Syntax.GesDocumentDiagnostic;

namespace GameEventScript.Syntax;

/// <summary>
/// Reads GES document text: a bracket-free root of entries, an optional schema header, comments and line-break
/// separators around the data literals of <c>parse</c>. Reading stops at the first error, except where all are asked for. Store files and the
/// references of their documents are read only on request (specs/Documents.md#stores).
/// </summary>
internal sealed partial class GesDocumentReader
{
    internal const int MaximumInputScalars = 1048576;
    internal const int MaximumDepth = 64;
    internal const int MaximumItems = 65536;

    private readonly string _text;
    // Whether store references and pinned handles may appear, as in the documents of a store.
    private bool _references;
    // Whether a value that is no literal may be a bare name a schema check reads (specs/Documents.md#type-directed-names).
    private readonly bool _names;
    private readonly int _maximumItems;
    // How many explicit forms enclose the value being read; their arguments take no bare names.
    private int _forms;
    // How many block bodies enclose the value being read; there `}` also ends a token.
    private int _bodies;
    // How many block parts enclose the value being read; there, at any depth, a word starts no block (specs/Documents.md#blocks).
    private int _parts;
    private bool _hasNames;
    private readonly List<int> _blockHeads = [];
    private int _position;
    private int _items;
    private GesDocumentDiagnostic? _error;
    private bool _hasReadableHeader = true;

    private GesDocumentReader(string text, bool references, bool names = false, int maximumItems = MaximumItems)
    {
        _text = text;
        _references = references;
        _names = names;
        _maximumItems = maximumItems;
    }

    // Reads a document; with `references`, a state document of a store entry, whose values may be references. With
    // `names`, for a schema check, a value that is no literal but a bare name becomes a name node and a block a block
    // node (specs/Documents.md#blocks). Only the files of a store take other limits than the literal parsing ones.
    internal static GesDocumentSyntax Read(string text, bool references = false, bool names = false, int maximumInputScalars = MaximumInputScalars, int maximumItems = MaximumItems)
    {
        if (IsTooLong(text, maximumInputScalars))
            return new GesDocumentSyntax(text, null, GesDocumentSchemaSyntax.None, "", InputLimit(maximumInputScalars));
        var reader = new GesDocumentReader(text, references, names, maximumItems);
        var root = reader.ReadDocument(out var schema, out var schemaName);
        var error = reader._error;
        return new GesDocumentSyntax(text, error is null ? root : null, schema, schemaName, error ?? (root is null ? reader.Error(Code.InvalidLiteral, reader._position) : null))
        {
            HasNames = reader._hasNames,
            BlockHeads = reader._blockHeads.ToArray()
        };
    }

    // The schema header alone, which a text of any length has and which decides how the rest is read; None for a text without a
    // readable one.
    internal static (GesDocumentSchemaSyntax Kind, string Name) ReadHeader(string text)
    {
        new GesDocumentReader(text, references: false).ReadDocumentHeader(out var schema, out var name);
        return (schema, name);
    }

    // The type names of a store file's header, or null for a text that is no store file, whatever its length.
    internal static string[]? ReadStoreTypes(string text)
    {
        var reader = new GesDocumentReader(text, references: true);
        reader.SkipStart();
        if (!reader.IsStoreHeader()) return null;
        var typeNames = new List<string>();
        reader.ReadStoreHeader(typeNames);
        return typeNames.ToArray();
    }

    // A text has no more scalars than UTF-16 units, so only a longer one is counted.
    private static bool IsTooLong(string text, int maximumInputScalars) => text.Length > maximumInputScalars && GesText.CountScalars(text) > maximumInputScalars;

    private static GesDocumentDiagnostic InputLimit(int maximumInputScalars) => new(Code.LimitExceeded, 0, 0, "MaxLiteralInputScalars", maximumInputScalars);

    // Reads a store file. A text without a `:Store` header is no store file, however long it is; reading reports no error for
    // it. Of a store file that is too long only the header is read, so that its types are known. Its entries are checked
    // against their state schemas, so a value that is no literal but a bare name becomes a name node and a block a block node.
    internal static GesStoreSyntax ReadStore(string text, int maximumInputScalars = MaximumInputScalars, int maximumItems = MaximumItems)
    {
        var reader = new GesDocumentReader(text, references: true, names: true, maximumItems);
        var items = new List<GesStoreItem>();
        var typeNames = new List<string>();
        reader.ReadStoreFile(items, typeNames, maximumInputScalars, out var isStore, out var headerOffset);
        return new GesStoreSyntax(text, isStore, typeNames.ToArray(), headerOffset, items.ToArray(), reader._error)
        {
            BlockHeads = reader._blockHeads.ToArray()
        };
    }

    // The items a whole text of any kind has, a store file or a document, whatever its size: what the limits of every read of it
    // compare. With the error that ends reading, the count is that of what stands before it.
    internal static (int Items, GesDocumentDiagnostic? Diagnostic) CountItems(string text)
    {
        var reader = new GesDocumentReader(text, references: true, names: true, int.MaxValue);
        reader.ReadStoreFile([], [], int.MaxValue, out var isStore, out _);
        if (!isStore)
        {
            reader._position = 0;
            if (reader.ReadDocument(out _, out _) is null) reader._error ??= reader.Error(Code.InvalidLiteral, reader._position);
        }

        return (reader._items, reader._error);
    }

    private void ReadStoreFile(List<GesStoreItem> items, List<string> typeNames, int maximumInputScalars, out bool isStore, out int headerOffset)
    {
        SkipStart();
        headerOffset = _position;
        isStore = IsStoreHeader();
        if (!isStore) return;
        var readable = ReadStoreHeader(typeNames);
        var tooLong = IsTooLong(_text, maximumInputScalars);
        if (tooLong) _error = InputLimit(maximumInputScalars);
        _hasReadableHeader = false;
        if (!readable || tooLong) return;
        SkipSpacesAndComments();
        if (_position < _text.Length && !AtLineBreak)
        {
            Fail(Code.UnexpectedToken, _position);
            return;
        }
        _hasReadableHeader = true;
        SkipWhitespace();
        // With one type the root is that type's body; with several only sections and imports stand there.
        var body = typeNames.Count == 1 ? typeNames[0] : null;
        while (_position < _text.Length)
        {
            var itemStart = _position;
            if (!ReadStoreItem(body, items, out var hasKey) || !EndEntry())
            {
                if (Recover(itemStart, !hasKey, '\0', -1) < 0) return;
            }
        }
    }

    // An item at the root of a store file. `hasKey` tells whether an entry gave its key.
    private bool ReadStoreItem(string? body, List<GesStoreItem> items, out bool hasKey)
    {
        var itemStart = _position;
        hasKey = false;
        if (IsSchemaHeader() || IsStoreHeader()) return Fail(Code.MisplacedSchemaHeader, itemStart) is not null;
        if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, itemStart) is not null;
        _items++;
        if (_text[_position] == '@') return ReadSection(items);
        if (IsItemWord("import")) return ReadImport(body ?? "", items);
        if (body is null)
            return (IsItemWord("module") ? Fail(Code.UnexpectedModule, itemStart, itemStart + 6) : Fail(Code.UnexpectedToken, itemStart)) is not null;
        return IsItemWord("module") ? ReadModule(body, items) : ReadStoreEntry(body, "", -1, items, out hasKey);
    }

    // Ends an entry at the root and goes on to the next one; false without a separator or with one too many.
    private bool EndEntry()
    {
        SkipSpacesAndComments();
        if (_position == _text.Length) return true;
        if (!Consume(',') && !AtLineBreak) return Fail(Code.UnexpectedToken, _position) is not null;
        SkipWhitespace();
        return _position == _text.Length || _text[_position] != ',' || Fail(Code.UnexpectedToken, _position) is not null;
    }

    private bool IsStoreHeader() => StartsWord(":Store");

    // `:Store(@TypeName, ...)` with distinct type names.
    // The distinct names of a list that grows: a short list is searched, a longer one has a set of them.
    private struct LabelSet(List<string> labels)
    {
        private const int Searched = 16;
        private HashSet<string>? _names;
        private int _count;

        internal bool Contains(string label)
        {
            if (labels.Count <= Searched) return labels.Contains(label);
            _names ??= new HashSet<string>(StringComparer.Ordinal);
            while (_count < labels.Count) _names.Add(labels[_count++]);
            return _names.Contains(label);
        }
    }

    private bool ReadStoreHeader(List<string> typeNames)
    {
        _position += 6;
        SkipWhitespace();
        var open = _position;
        var seen = new LabelSet(typeNames);
        if (!Consume('(')) return Fail(Code.InvalidSchemaHeader, _position) is not null;
        while (true)
        {
            SkipWhitespace();
            if (_position == _text.Length) return Fail(Code.UnclosedBracket, open) is not null;
            var argument = _position;
            if (!Consume('@') || ReadName() is not { } name || !GesText.IsTypeName(name) || seen.Contains(name)) return Fail(Code.InvalidSchemaHeader, argument) is not null;
            typeNames.Add(name);
            SkipWhitespace();
            if (_position == _text.Length) return Fail(Code.UnclosedBracket, open) is not null;
            if (Consume(')')) return true;
            if (!Consume(',')) return Fail(Code.InvalidSchemaHeader, _position) is not null;
        }
    }

    // `import 'path'` in the body of `section`, or with an empty section at the root of a file of several types.
    private bool ReadImport(string section, List<GesStoreItem> items)
    {
        var itemStart = _position;
        _position += 6;
        SkipSpacesAndComments();
        if (ReadImportPath(out var pathOffset) is not { } path) return false;
        items.Add(new GesStoreItem(GesStoreItemKind.Import, section, "", "", itemStart, null, path, pathOffset));
        return true;
    }

    // `@TypeName { body }`; sections do not nest. Whether the type belongs to the header is the store reader's check.
    private bool ReadSection(List<GesStoreItem> items)
    {
        var sectionStart = _position;
        _position++;
        if (ReadName() is not { } name || !GesText.IsTypeName(name)) return Fail(Code.InvalidKey, sectionStart) is not null;
        SkipSpacesAndComments();
        var open = _position;
        if (!Consume('{')) return Fail(Code.UnexpectedToken, _position) is not null;
        items.Add(new GesStoreItem(GesStoreItemKind.Section, name, "", name, sectionStart, null, "", -1));
        SkipWhitespace();
        if (Consume('}')) return true;
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open) is not null;
        while (true)
        {
            var itemStart = _position;
            var separator = ReadSectionItem(name, items, out var hasKey) ? Separator('}', open) : -1;
            if (separator < 0) separator = Recover(itemStart, !hasKey, '}', open);
            if (separator != 0) return separator > 0;
        }
    }

    private bool ReadSectionItem(string section, List<GesStoreItem> items, out bool hasKey)
    {
        var itemStart = _position;
        hasKey = false;
        if (IsSchemaHeader() || IsStoreHeader()) return Fail(Code.MisplacedSchemaHeader, itemStart) is not null;
        if (_text[_position] == '@') return Fail(Code.UnexpectedToken, itemStart) is not null;
        if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, itemStart) is not null;
        _items++;
        return IsItemWord("import") ? ReadImport(section, items)
            : IsItemWord("module") ? ReadModule(section, items)
            : ReadStoreEntry(section, "", -1, items, out hasKey);
    }

    // Whether the text continues with the item word `import` or `module` and no `:` follows it, which would make the
    // word a key.
    private bool IsItemWord(string word)
    {
        if (!_text.AsSpan(_position).StartsWith(word.AsSpan(), StringComparison.Ordinal)) return false;
        var position = _position + word.Length;
        if (position < _text.Length && (IsStoreKeyCharacter(_text[position]) || _text[position] is '.' or '/' or '\'')) return false;
        var saved = _position;
        _position = position;
        SkipSpacesAndComments();
        var isWord = _position == _text.Length || _text[_position] != ':';
        _position = saved;
        return isWord;
    }

    // `module name { entries }`; module blocks do not nest and hold no imports.
    private bool ReadModule(string section, List<GesStoreItem> items)
    {
        _position += 6;
        SkipSpacesAndComments();
        var nameStart = _position;
        var nameEnd = StoreNameEnd(_position);
        if (nameEnd < 0) return Fail(Code.InvalidKey, nameStart) is not null;
        var name = _text.Substring(nameStart, nameEnd - nameStart);
        _position = nameEnd;
        SkipSpacesAndComments();
        var open = _position;
        if (!Consume('{')) return Fail(Code.UnexpectedToken, _position) is not null;
        SkipWhitespace();
        if (Consume('}')) return true;
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open) is not null;
        while (true)
        {
            var entryStart = _position;
            var separator = ReadModuleEntry(section, name, nameStart, items, out var hasKey) ? Separator('}', open) : -1;
            if (separator < 0) separator = Recover(entryStart, !hasKey, '}', open);
            if (separator != 0) return separator > 0;
        }
    }

    private bool ReadModuleEntry(string section, string module, int moduleOffset, List<GesStoreItem> items, out bool hasKey)
    {
        var entryStart = _position;
        hasKey = false;
        if (IsItemWord("module")) return Fail(Code.UnexpectedModule, entryStart, entryStart + 6) is not null;
        if (IsItemWord("import")) return Fail(Code.UnexpectedToken, entryStart, entryStart + 6) is not null;
        if (IsSchemaHeader() || IsStoreHeader()) return Fail(Code.MisplacedSchemaHeader, entryStart) is not null;
        if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, entryStart) is not null;
        _items++;
        return ReadStoreEntry(section, module, moduleOffset, items, out hasKey);
    }

    // `key: value` or `key: import 'path'`, whose key is an id and an optional `/part`, each quoted or bare
    // (specs/Documents.md#store-files).
    private bool ReadStoreEntry(string section, string module, int moduleOffset, List<GesStoreItem> items, out bool hasKey)
    {
        hasKey = false;
        var keyStart = _position;
        var keyEnd = GesHandleLiteral.ScanSegment(_text, keyStart, false, out var key, out var keyQuoted);
        if (keyEnd < 0) return Fail(_position < _text.Length && _text[_position] == '\'' ? Code.UnclosedText : Code.InvalidKey, keyStart) is not null;
        string? part = null;
        var partQuoted = false;
        if (keyEnd < _text.Length && _text[keyEnd] == '/' && !GesHandleLiteral.IsComment(_text, keyEnd))
        {
            var partStart = keyEnd + 1;
            keyEnd = GesHandleLiteral.ScanSegment(_text, partStart, true, out var partText, out partQuoted);
            if (keyEnd < 0) return Fail(partStart < _text.Length && _text[partStart] == '\'' ? Code.UnclosedText : Code.InvalidKey, partStart) is not null;
            part = partText;
        }
        _position = keyEnd;
        SkipSpacesAndComments();
        if (!Consume(':')) return Fail(Code.MissingColon, _position) is not null;
        hasKey = true;
        SkipSpacesAndComments();
        var name = new GesStoreKey(key, keyQuoted, part, partQuoted, moduleOffset);
        var valueStart = _position;
        if (_text.AsSpan(_position).StartsWith("import".AsSpan(), StringComparison.Ordinal)
            && (_position + 6 == _text.Length || !IsStoreKeyCharacter(_text[_position + 6])))
        {
            _position += 6;
            SkipSpacesAndComments();
            if (ReadImportPath(out var pathOffset) is not { } path) return Unread();
            items.Add(new GesStoreItem(GesStoreItemKind.EntryImport, section, module, key, keyStart, null, path, pathOffset, name));
            return true;
        }
        // An entry's value is a Map literal, never a block.
        if (ReadEntryValue(0, block: false) is not { } value) return Unread();
        if (_errors is not null && (value.Kind == GesDocumentNodeKind.Error || UnbalancedAt(keyStart) is not null))
        {
            Unread();
            return true;
        }
        if (value.Kind != GesDocumentNodeKind.Map)
        {
            Fail(Code.UnexpectedToken, valueStart);
            return Unread();
        }
        items.Add(new GesStoreItem(GesStoreItemKind.Entry, section, module, key, keyStart, value, "", -1, name));
        return true;

        // An entry whose value could not be read keeps its key, so that references find it, but not one that may stand in another entry.
        bool Unread()
        {
            if (_errors is not null && UnbalancedAt(keyStart) is null) items.Add(new GesStoreItem(GesStoreItemKind.Entry, section, module, key, keyStart, GesDocumentNode.Error(valueStart), "", -1, name));
            return false;
        }
    }

    // A non-empty quoted import path on the import's line.
    private string? ReadImportPath(out int pathOffset)
    {
        pathOffset = _position;
        if (_position == _text.Length || _text[_position] is not ('\'' or '"'))
        {
            Fail(Code.UnexpectedToken, _position);
            return null;
        }
        var path = ReadText();
        if (path is null)
        {
            Fail(Code.UnclosedText, pathOffset);
            return null;
        }
        if (path.Length == 0)
        {
            Fail(Code.InvalidLiteral, pathOffset, _position);
            return null;
        }
        return path;
    }

    private static bool IsStoreKeyCharacter(char value) => value is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-';

    // The end of a store name, keys joined by `.`, from `start`; -1 when no key starts there or a `.` ends it.
    private int StoreNameEnd(int start)
    {
        var position = start;
        while (true)
        {
            var keyStart = position;
            while (position < _text.Length && IsStoreKeyCharacter(_text[position])) position++;
            if (position == keyStart) return -1;
            if (position == _text.Length || _text[position] != '.') return position;
            position++;
        }
    }

    // Reads a handle, or with references a reference or pinned handle, at the `@` at `start`. A reference's identity is
    // its name. Returns the end, or -1 when no well-formed handle or reference that a delimiter follows is there.
    private int ScanHandle(int start, out bool reference, out string identity, out bool versioned, out int pin)
    {
        reference = false;
        if (!_references)
        {
            pin = -1;
            return GesHandleLiteral.Read(_text, start, false, out identity, out versioned, out _, _bodies > 0);
        }
        var nameEnd = StoreNameEnd(start + 1);
        if (nameEnd > 0 && nameEnd + 1 < _text.Length && _text[nameEnd] == ':' && GesHandleLiteral.IsIdStart(_text[nameEnd + 1])
            && GesText.IsTypeName(_text.Substring(start + 1, nameEnd - start - 1)))
            return GesHandleLiteral.Read(_text, start, true, out identity, out versioned, out pin, _bodies > 0);
        identity = "";
        versioned = false;
        pin = -1;
        if (nameEnd < 0) return -1;
        var end = nameEnd;
        if (end < _text.Length && _text[end] == '~') pin = end++;
        if (end < _text.Length && !GesHandleLiteral.IsDelimiter(_text, end, _bodies > 0)) return -1;
        reference = true;
        identity = _text.Substring(start + 1, nameEnd - start - 1);
        return end;
    }

    private GesDocumentNode? ReadDocument(out GesDocumentSchemaSyntax schema, out string schemaName)
    {
        var broken = false;
        if (!ReadDocumentHeader(out schema, out schemaName))
        {
            if (Recover(0, key: true, '\0', -1) < 0) return null;
            broken = true;
            _hasReadableHeader = false;
            // Nobody knows whether it is a document of a store.
            _references = true;
        }
        var entries = new MapEntries([]);
        while (_position < _text.Length)
        {
            var entryStart = _position;
            var count = entries.Values.Count;
            var read = ReadRootEntry(schema == GesDocumentSchemaSyntax.Type, in entries);
            if (read && _errors is not null) Settle(in entries, count, entryStart);
            if (read && EndEntry()) continue;
            // Text before the first entry that is none may have been meant as the header.
            if (!broken && schema == GesDocumentSchemaSyntax.None && count == 0 && entries.Values.Count == 0) (_hasReadableHeader, _references) = (false, true);
            var keyless = entries.Values.Count == count;
            var extra = AtExtraComma;
            SpoilLine(in entries);
            if (Recover(entryStart, keyless, '\0', -1) < 0) return null;
            if (!extra) Spoil(in entries, count, entryStart);
            broken = true;
        }
        return Contained(entries.Map(), 0, broken);
    }

    // The entries of a Map while they are read.
    private readonly struct MapEntries(List<GesDocumentNode> values)
    {
        private readonly List<string> _keys = [];
        private readonly List<int> _keyOffsets = [];
        private readonly List<bool> _handleKeys = [];
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

        internal List<GesDocumentNode> Values { get; } = values;

        // Whether no entry has the key; `identity` compares keys.
        internal bool Take(string identity) => _seen.Add(identity);

        internal void Add(string key, int offset, bool isHandle, GesDocumentNode value)
        {
            _keys.Add(key);
            _keyOffsets.Add(offset);
            _handleKeys.Add(isHandle);
            Values.Add(value);
        }

        internal int OffsetAt(int index) => _keyOffsets[index];

        internal void DropLast()
        {
            var last = _keys.Count - 1;
            _keys.RemoveAt(last);
            _keyOffsets.RemoveAt(last);
            _handleKeys.RemoveAt(last);
            Values.RemoveAt(last);
        }

        internal GesDocumentNode Map() => GesDocumentNode.Map(_keys.ToArray(), Values.ToArray(), _keyOffsets.ToArray(), HandleKeyFlags(_handleKeys));
    }

    private bool ReadRootEntry(bool record, in MapEntries entries)
    {
        var entryStart = _position;
        if (IsSchemaHeader()) return Fail(Code.MisplacedSchemaHeader, entryStart) is not null;
        // Store headers and module blocks belong only to store files.
        if (IsStoreHeader()) return Fail(Code.InvalidSchemaHeader, entryStart) is not null;
        if (IsItemWord("module")) return Fail(Code.UnexpectedModule, entryStart, entryStart + 6) is not null;
        if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, entryStart) is not null;
        _items++;
        if (record && _text[entryStart] == '@') return Fail(Code.InvalidKey, entryStart) is not null;
        var key = ReadEntryKey(out var isHandle, out var identity);
        if (_error is not null) return false;
        if (key is null) return Fail(_text[entryStart] is '\'' or '"' ? Code.UnclosedText : Code.InvalidKey, entryStart) is not null;
        if (record && !GesText.IsFieldName(key)) return Fail(Code.InvalidKey, entryStart) is not null;
        return ReadMapValue(0, in entries, key, entryStart, isHandle, identity);
    }

    // The rest of a Map entry behind its key. One whose value cannot be read keeps its key where all errors are asked for.
    private bool ReadMapValue(int depth, in MapEntries entries, string key, int keyStart, bool isHandle, string identity)
    {
        // A key in unbalanced text may belong to another Map.
        if ((_errors is null || UnbalancedAt(keyStart) is null) && !entries.Take(identity)) return Fail(Code.DuplicateKey, keyStart) is not null;
        SkipSpacesAndComments();
        if (!Consume(':')) return Fail(Code.MissingColon, _position) is not null;
        var value = ReadEntryValue(depth, block: true);
        if (value is not null) entries.Add(key, keyStart, isHandle, value);
        else if (_errors is not null) entries.Add(key, keyStart, isHandle, GesDocumentNode.Error(keyStart));
        return value is not null;
    }

    // The header, if any, up to the first entry; false after a failure.
    private bool ReadDocumentHeader(out GesDocumentSchemaSyntax schema, out string schemaName)
    {
        schema = GesDocumentSchemaSyntax.None;
        schemaName = "";
        SkipStart();
        if (!IsSchemaHeader()) return true;
        if (!ReadSchemaHeader(out schema, out schemaName)) return false;
        SkipSpacesAndComments();
        if (_position < _text.Length && !AtLineBreak) return Fail(Code.UnexpectedToken, _position) is not null;
        SkipWhitespace();
        return true;
    }

    // A leading byte order mark and what may precede the first item.
    private void SkipStart()
    {
        if (_text.Length > 0 && _text[0] == '\uFEFF') _position = 1;
        SkipWhitespace();
    }

    private static bool[]? HandleKeyFlags(List<bool> flags) => flags.Contains(true) ? flags.ToArray() : null;

    // A Map key: a Text key, or a handle without a version or ref, or a reference without a pin. `identity` compares
    // keys; a handle's never equals a Text's or a reference's. A malformed handle records its error.
    private string? ReadEntryKey(out bool isHandle, out string identity)
    {
        SkipWhitespace();
        isHandle = _position < _text.Length && _text[_position] == '@';
        if (!isHandle)
        {
            var key = ReadKey();
            identity = "t" + key;
            return key;
        }
        var start = _position;
        var end = ScanHandle(start, out var reference, out identity, out var versioned, out var pin);
        if (end < 0 || versioned || pin >= 0)
        {
            Fail(Code.InvalidHandle, start, end < 0 ? start + 1 : end);
            return null;
        }
        identity = (reference ? "r" : "h") + identity;
        _position = end;
        return _text.Substring(start, end - start);
    }

    private GesDocumentNode? ReadHandle()
    {
        var start = _position;
        var end = ScanHandle(start, out var reference, out var identity, out _, out var pin);
        if (end < 0) return Fail(Code.InvalidHandle, start, start + 1);
        _position = end;
        if (reference) return GesDocumentNode.Reference(identity, pin >= 0);
        return GesDocumentNode.Handle(_text.Substring(start, (pin >= 0 ? pin : end) - start), pin >= 0);
    }

    private bool IsSchemaHeader() => StartsWord(":Schema");

    private bool ReadSchemaHeader(out GesDocumentSchemaSyntax schema, out string name)
    {
        schema = GesDocumentSchemaSyntax.None;
        name = "";
        _position += 7;
        SkipWhitespace();
        var open = _position;
        if (!Consume('(')) return Fail(Code.InvalidSchemaHeader, _position) is not null;
        SkipWhitespace();
        var start = _position;
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open) is not null;
        if (Consume(':'))
        {
            var type = ReadName();
            if (type is not null && GesLiteralForms.IsRecordTypeName(type))
            {
                schema = GesDocumentSchemaSyntax.Type;
                name = type;
            }
        }
        else if (_text[_position] is '\'' or '"')
        {
            var path = ReadText();
            if (path is null) return Fail(Code.UnclosedText, start) is not null;
            if (path.Length > 0)
            {
                schema = GesDocumentSchemaSyntax.File;
                name = path;
            }
        }
        if (schema == GesDocumentSchemaSyntax.None) return Fail(Code.InvalidSchemaHeader, start) is not null;
        switch (Separator(')', open))
        {
            case 1: return true;
            case 0: Fail(Code.InvalidSchemaHeader, _position); return false;
            default: return false;
        }
    }

    // The value after a Map or root key: key-only entries are true; otherwise the value starts on the key's line. With
    // `block`, the value may be a block.
    private GesDocumentNode? ReadEntryValue(int depth, bool block)
    {
        SkipSpacesAndComments();
        if (_position == _text.Length || AtLineBreak || _text[_position] is ',' or ']')
        {
            var implied = GesDocumentNode.BooleanValue(true);
            implied.Start = _position;
            return implied;
        }

        return ReadValue(depth, block);
    }

    // Reads a value; with `block`, at a place that takes a block (specs/Documents.md#blocks).
    private GesDocumentNode? ReadValue(int depth, bool block = false)
    {
        SkipWhitespace();
        var start = _position;
        var items = _items;
        var form = start < _text.Length && _text[start] == ':';
        if (form) _forms++;
        var value = ReadValueAtPosition(depth);
        if (form) _forms--;
        // A value that is no literal may be a block or a bare name, which keep the error plain reading reports for them.
        if (value is null && _names && _forms == 0 && _error is { LimitName: null } pending)
        {
            var headEnd = block && _parts == 0 ? BlockHeadEnd(start) : -1;
            if (headEnd >= 0)
            {
                _error = null;
                _items = items;
                _hasNames = true;
                value = ReadBlock(start, headEnd, pending, depth);
            }
            else if (BareName(start, pending) is { } name)
            {
                _error = null;
                _items = items;
                _hasNames = true;
                value = name;
            }
        }

        if (value is not null) value.Start = start;
        return value;
    }

    // The end of a block's head word at `start`: a tag name other than true, false and nothing that `{` follows directly,
    // or spaces or tabs and then `{` or the start of a value; -1 when no block starts there.
    private int BlockHeadEnd(int start)
    {
        if (start >= _text.Length || !GesText.IsAsciiLower(_text[start])) return -1;
        var end = start;
        while (end < _text.Length && IsNameCharacter(_text[end])) end++;
        var word = _text.Substring(start, end - start);
        if (!GesText.IsTagName(word) || word is "true" or "false" or "nothing" || end == _text.Length) return -1;
        if (_text[end] == '{') return end;
        if (_text[end] is not (' ' or '\t')) return -1;
        var next = end;
        while (next < _text.Length && _text[next] is ' ' or '\t') next++;
        return next < _text.Length && (_text[next] == '{' || StartsValue(next)) ? end : -1;
    }

    // Whether a value may start at `position`: a quote, `@`, `:`, `[`, `#`, a digit, a sign or `.`, a letter or `_`.
    private bool StartsValue(int position)
    {
        var c = _text[position];
        if (c == '/' && position + 1 < _text.Length && _text[position + 1] == '/') return false;
        return c is '\'' or '"' or '@' or ':' or '[' or '#' or '+' or '-' or '.' or '_' || GesText.IsAsciiLetter(c) || GesText.IsAsciiDigit(c);
    }

    // A block `head positional, label: value { body }` whose head ends at `headEnd` (specs/Documents.md#blocks). Its
    // pending error is the one reading reported before blocks were read: the plain error of a head that `{` follows
    // directly, otherwise document.unexpectedToken at the token after the head.
    private GesDocumentNode? ReadBlock(int start, int headEnd, GesDocumentDiagnostic plain, int depth)
    {
        _position = headEnd;
        while (_text[_position] is ' ' or '\t') _position++;
        var pending = _position == headEnd ? plain : Error(Code.UnexpectedToken, _position);
        _blockHeads.Add(start);
        if (depth >= MaximumDepth) return Limit("MaxLiteralDepth", MaximumDepth, start);
        if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, start);
        _items++;
        GesDocumentNode? positional = null;
        var broken = false;
        var labels = new List<string>();
        var known = new LabelSet(labels);
        var labelOffsets = new List<int>();
        var values = new List<GesDocumentNode>();
        if (_text[_position] != '{')
        {
            while (true)
            {
                if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
                _items++;
                var partStart = _position;
                if (LabelEnd() is var labelEnd && labelEnd >= 0)
                {
                    var label = _text.Substring(partStart, labelEnd - partStart);
                    if (known.Contains(label))
                    {
                        Fail(Code.DuplicateKey, partStart);
                        if (!RecoverPart(partStart)) return null;
                        broken = true;
                    }
                    else
                    {
                        _position = labelEnd;
                        SkipSpacesAndComments();
                        _position++;
                        if (ReadPart(partStart, label: true) is not { } value) return null;
                        labels.Add(label);
                        labelOffsets.Add(partStart);
                        values.Add(value);
                    }
                }
                else
                {
                    positional = ReadPart(partStart, label: false);
                    if (positional is null) return null;
                }

                // After a comma the parts continue only with a label; otherwise the comma belongs to the container.
                SkipSpacesAndComments();
                if (_position == _text.Length || _text[_position] != ',') break;
                var comma = _position++;
                SkipWhitespace();
                if (LabelEnd() >= 0) continue;
                _position = comma;
                break;
            }
        }

        GesDocumentNode? body = null;
        var open = -1;
        if (_position < _text.Length && _text[_position] == '{')
        {
            open = _position;
            if (depth + 1 >= MaximumDepth) return Limit("MaxLiteralDepth", MaximumDepth, open);
            if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, open);
            _items++;
            _position++;
            _bodies++;
            body = ReadBody(depth + 2, open);
            _bodies--;
            if (body is null) return null;
            body.Start = open;
        }

        return Contained(GesDocumentNode.Block(_text.Substring(start, headEnd - start), positional, labels.ToArray(), values.ToArray(), labelOffsets.ToArray(), body, open, pending), start, broken);

        GesDocumentNode? ReadPart(int partStart, bool label)
        {
            _parts++;
            var value = label ? ReadPartValue(depth + 1) : ReadValue(depth + 1);
            _parts--;
            if (value is null)
            {
                if (!RecoverPart(partStart)) return null;
                broken = true;
                return GesDocumentNode.Error(partStart);
            }

            return _errors is not null && (UnbalancedAt(partStart) is not null || UnbalancedAt(value.Start) is not null) ? GesDocumentNode.Error(partStart) : value;
        }
    }

    // The end of a block label at the position, a field name that a colon follows on its line, or -1.
    private int LabelEnd()
    {
        var position = _position;
        if (position == _text.Length || !GesText.IsAsciiLower(_text[position])) return -1;
        while (position < _text.Length && (GesText.IsAsciiLetter(_text[position]) || GesText.IsAsciiDigit(_text[position]))) position++;
        var end = position;
        while (position < _text.Length && _text[position] is ' ' or '\t') position++;
        return position < _text.Length && _text[position] == ':' ? end : -1;
    }

    // The value of a block label: a key-only label is true; otherwise a value or a bare name, never a block.
    private GesDocumentNode? ReadPartValue(int depth)
    {
        SkipSpacesAndComments();
        if (_position == _text.Length || AtLineBreak || _text[_position] is ',' or ']' or '{' or '}')
        {
            var implied = GesDocumentNode.BooleanValue(true);
            implied.Start = _position;
            return implied;
        }

        return ReadValue(depth);
    }

    // The elements of a block body after its `{`, separated like List items.
    private GesDocumentNode? ReadBody(int depth, int open)
    {
        SkipWhitespace();
        if (Consume('}')) return GesDocumentNode.List([]);
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
        var values = new List<GesDocumentNode>();
        var broken = false;
        var mixed = false;
        while (_position < _text.Length)
        {
            if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
            _items++;
            var separator = ReadItem(depth, values, '}', open, ref broken, ref mixed);
            if (separator < 0) return null;
            if (separator > 0) return Contained(GesDocumentNode.List(values.ToArray()), open, broken);
        }
        return null;
    }

    // An item of a List or body and its end as Separator gives it. Where all errors are asked for, an error node stands for one that fails to read.
    private int ReadItem(int depth, List<GesDocumentNode> values, char close, int open, ref bool broken, ref bool mixed)
    {
        var start = _position;
        var item = ReadValue(depth, block: true);
        if (_errors is not null) return ReadOn(item, start, values, close, open, ref broken, ref mixed);
        if (item is null) return -1;
        values.Add(item);
        return Separator(close, open);
    }

    private int ReadOn(GesDocumentNode? item, int start, List<GesDocumentNode> values, char close, int open, ref bool broken, ref bool mixed)
    {
        if (item is not null)
        {
            values.Add(item);
            if (IsSpoilt(item, start)) Spoil(values);
            var separator = Separator(close, open);
            if (separator >= 0) return separator;
        }

        if (item is null) values.Add(GesDocumentNode.Error(start));
        else if (!AtExtraComma) Spoil(values);
        // An entry of a Map among the items tells only that the brackets hold both, which is one error.
        var keyed = IsKeyed(start);
        mixed |= close == ']' && keyed;
        if (values.Count > 1 && values[values.Count - 2] is var last && last.Start >= LineStart(start))
        {
            // The label of a block stands behind its word or value, which then is no item, and anything else may be a part of the block
            // before it.
            if (keyed && last.Kind is GesDocumentNodeKind.Name or GesDocumentNodeKind.Text) values[values.Count - 2] = GesDocumentNode.Error(last.Start);
            else if (last.Kind == GesDocumentNodeKind.Block) (_broken ??= []).Add(last);
        }

        // In a body it is most often a part of a block that failed before it.
        var next = Recover(start, key: false, close, open, silent: keyed && broken);
        broken = true;
        return next;
    }

    // Whether a store file reads the text as one bare name of the form, a type also as a reference `@Name`, which a place
    // that only a `:Type` value fits reads as that type (specs/Documents.md#references).
    internal static bool ReadsAsStoreName(string text, GesDocumentNameForm form)
    {
        var reader = new GesDocumentReader(text, references: true, names: true);
        if (reader.ReadValue(0) is not { } value || reader._error is not null || reader._position != text.Length) return false;
        if (value.Kind == GesDocumentNodeKind.Name) return value.NameForm == form;
        return form == GesDocumentNameForm.Type && value.Kind == GesDocumentNodeKind.Reference && !value.Pinned && text == "@" + value.Name;
    }

    // A bare name ending where a value ends: a type reference `@Name`, `@Name(:P)` or `:Name`, names joined by `.`, or a
    // message name with its labels, `SetLevel(level, _)`.
    private GesDocumentNode? BareName(int start, GesDocumentDiagnostic pending)
    {
        if (start >= _text.Length) return null;
        var position = start;
        GesDocumentNode? name = null;
        if (_text[position] is ':' or '@')
        {
            if (GesTypeReferenceText.Read(_text, ref position) is { } reference)
                name = GesDocumentNode.BareName(GesDocumentNameForm.Type, reference.Text, [], pending);
        }
        else if (GesText.IsAsciiLetter(_text[position]) || _text[position] == '_')
        {
            while (true)
            {
                while (position < _text.Length && IsNameCharacter(_text[position])) position++;
                if (position + 1 >= _text.Length || _text[position] != '.' || !(GesText.IsAsciiLetter(_text[position + 1]) || _text[position + 1] == '_')) break;
                position++;
            }

            var word = _text.Substring(start, position - start);
            if (position < _text.Length && _text[position] == '(')
            {
                if (!GesText.IsMessageName(word) || Labels(ref position) is not { } labels) return null;
                name = GesDocumentNode.BareName(GesDocumentNameForm.Signature, word, labels, pending);
            }
            else name = GesDocumentNode.BareName(GesDocumentNameForm.Word, word, [], pending);
        }

        if (name is null || position < _text.Length && !IsWhitespace(_text[position]) && _text[position] is not (',' or ']' or ')') && !(_bodies > 0 && _text[position] == '}')
            && !(position + 1 < _text.Length && _text[position] == '/' && _text[position + 1] == '/')) return null;
        _position = position;
        return name;
    }

    // The labels of a bare signature after its name, each a field name or `_` and none twice; null when they are no labels.
    private string[]? Labels(ref int position)
    {
        var labels = new List<string>();
        var known = new LabelSet(labels);
        position++;
        while (position < _text.Length && IsWhitespace(_text[position])) position++;
        if (position < _text.Length && _text[position] == ')')
        {
            position++;
            return [];
        }

        while (position < _text.Length)
        {
            var start = position;
            while (position < _text.Length && IsNameCharacter(_text[position])) position++;
            var label = _text.Substring(start, position - start);
            if (label != "_" && !GesText.IsFieldName(label) || known.Contains(label) && label != "_") return null;
            labels.Add(label);
            while (position < _text.Length && IsWhitespace(_text[position])) position++;
            if (position == _text.Length) return null;
            if (_text[position] == ')')
            {
                position++;
                return labels.ToArray();
            }

            if (_text[position] != ',') return null;
            position++;
            while (position < _text.Length && IsWhitespace(_text[position])) position++;
        }

        return null;
    }

    private GesDocumentNode? ReadValueAtPosition(int depth)
    {
        if (_position == _text.Length) return Fail(Code.UnexpectedToken, _position);
        var valueStart = _position;
        if (_text[_position] is '\'' or '"')
        {
            var text = ReadText();
            return text is null ? Fail(Code.UnclosedText, valueStart) : GesDocumentNode.Text(text);
        }
        if (_text[_position] == '@') return ReadHandle();
        if (_text[_position] == ':')
        {
            if (StartsWord(":Vector")) return ReadSpatial(depth, point: false);
            if (StartsWord(":Point")) return ReadSpatial(depth, point: true);
        }
        if (_text[_position] == ':' && !_text.AsSpan(_position).StartsWith(":Dice[".AsSpan(), StringComparison.Ordinal) &&
            !_text.AsSpan(_position).StartsWith(":Bytes[".AsSpan(), StringComparison.Ordinal))
        {
            var saved = _position;
            var typed = ReadTyped(depth);
            if (typed is not null || _error is not null) return typed;
            _position = saved;
        }
        var dice = _text[_position] == ':' && _text.AsSpan(_position).StartsWith(":Dice".AsSpan(), StringComparison.Ordinal);
        var bytes = _text[_position] == ':' && _text.AsSpan(_position).StartsWith(":Bytes".AsSpan(), StringComparison.Ordinal);
        if (dice || bytes)
        {
            _position += dice ? 5 : 6;
            SkipWhitespace();
            if (_position == _text.Length || _text[_position] != '[') return Fail(Code.InvalidLiteral, valueStart);
        }
        if (_text[_position] == '[')
        {
            if (depth >= MaximumDepth) return Limit("MaxLiteralDepth", MaximumDepth, _position);
            return dice ? ReadDice(valueStart) : bytes ? ReadBytes(valueStart) : ReadCollection(depth + 1);
        }

        var start = _position;
        _position = GesNumberLiteral.TokenEnd(_text, _position, brackets: true);
        EndTokenAtComment(start);
        if (_bodies > 0 && _text.IndexOf('}', start, _position - start) is var brace && brace >= 0) _position = brace;
        if (_position == start) return Fail(Code.UnexpectedToken, _position);
        var token = _text.AsSpan(start, _position - start);
        if (token.SequenceEqual("true".AsSpan())) return GesDocumentNode.BooleanValue(true);
        if (token.SequenceEqual("false".AsSpan())) return GesDocumentNode.BooleanValue(false);
        if (token.SequenceEqual("nothing".AsSpan())) return GesDocumentNode.NothingValue();
        if (token[0] == '#')
        {
            var name = _text.Substring(start + 1, _position - start - 1);
            return GesText.IsTagName(name) ? GesDocumentNode.Tag(name) : Fail(Code.InvalidLiteral, start, _position);
        }
        var number = GesNumberLiteral.Read(_text, start, _position - start, percentage: token[token.Length - 1] == '%', allowGrouping: false);
        if (!number.IsValid) return TokenFailure(start, _position);
        // A number token that constructs nothing, such as `NaN` or `Infinity%`, is no value in a document.
        return number.Kind == GesNumberLiteralKind.Nothing ? Fail(Code.InvalidLiteral, start, _position) : GesDocumentNode.NumberValue(number);
    }

    private GesDocumentNode? ReadTyped(int depth)
    {
        var formStart = _position;
        if (depth >= MaximumDepth) return Limit("MaxLiteralDepth", MaximumDepth, formStart);
        _position++;
        var name = ReadName();
        if (name is null || !GesText.IsTypeName(name)) return Fail(Code.InvalidLiteral, formStart);
        // Built-in names are case-sensitive; documents know no Program Record constructors.
        if (!GesLiteralForms.IsBuiltinName(name)) return Fail(Code.UnknownType, formStart);
        var builtin = GesLiteralForms.FormName(name);
        SkipWhitespace();
        var open = _position;
        // `:Dice [...]` with whitespace is the Dice result literal, read after this form fails.
        if (!Consume('(')) return builtin is "dice" or "bytes" ? null : Fail(Code.InvalidLiteral, formStart);
        SkipWhitespace();
        if (builtin is "handler" or "message" && _position < _text.Length && GesText.IsAsciiUpper(_text[_position]))
            return ReadMessageForm(depth + 1, builtin == "handler", formStart, open);
        if (builtin == "handlerSet") return ReadHandlerSet(formStart, open);
        if (builtin == "type")
        {
            // `:Type(...)` holds one type reference, never a value.
            if (GesTypeReferenceText.Read(_text, ref _position) is not { } reference) return Fail(Code.InvalidLiteral, formStart);
            SkipWhitespace();
            if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
            return Consume(')') ? GesDocumentNode.TypeValue(reference.Text) : Fail(Code.InvalidLiteral, formStart);
        }
        var labels = new List<string>();
        var known = new LabelSet(labels);
        var values = new List<GesDocumentNode>();
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
        if (!Consume(')'))
        {
            while (_position < _text.Length)
            {
                if (_items++ >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
                var saved = _position;
                var label = ReadKey();
                SkipSpacesAndComments();
                if (label is null || !Consume(':')) { label = "_"; _position = saved; }
                else if (!GesText.IsFieldName(label)) return Fail(Code.InvalidKey, saved);
                else if (known.Contains(label)) return Fail(Code.DuplicateKey, saved);
                SkipWhitespace();
                if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
                GesDocumentNode? value;
                if (builtin == "series" && (label == "kind" || label == "_" && values.Count == 0) && _text[_position] is >= 'a' and <= 'z')
                {
                    var valueStart = _position;
                    var kind = ReadName();
                    if (kind is "fibonacci" or "factorial") value = GesDocumentNode.Text(kind);
                    else { _position = valueStart; value = ReadValue(depth + 1); }
                }
                else value = ReadValue(depth + 1);
                if (value is null) return null;
                labels.Add(label);
                values.Add(value);
                var separator = Separator(')', open);
                if (separator < 0) return null;
                if (separator > 0) break;
            }
            if (_position == 0 || _text[_position - 1] != ')') return null;
        }
        if (GesLiteralForms.Positions(builtin, labels) is null) return Fail(Code.InvalidLiteral, formStart);
        return GesDocumentNode.Form(builtin, labels.ToArray(), values.ToArray(), formStart);
    }

    private GesDocumentNode? ReadMessageForm(int depth, bool handler, int formStart, int outerOpen)
    {
        var name = ReadName();
        if (name is null || !GesText.IsMessageName(name)) return Fail(Code.InvalidLiteral, formStart);
        SkipWhitespace();
        var open = _position;
        if (!Consume('(')) return Fail(Code.InvalidLiteral, formStart);
        SkipWhitespace();
        var labels = new List<string>();
        var known = new LabelSet(labels);
        var values = new List<GesDocumentNode>();
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
        if (!Consume(')'))
        {
            while (_position < _text.Length)
            {
                if (_items++ >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
                if (handler)
                {
                    var labelStart = _position;
                    var label = ReadName();
                    if (label is null) return Fail(Code.InvalidLiteral, formStart);
                    if (label != "_" && !GesText.IsFieldName(label)) return Fail(Code.InvalidKey, labelStart);
                    if (label != "_" && known.Contains(label)) return Fail(Code.DuplicateKey, labelStart);
                    labels.Add(label);
                }
                else
                {
                    var saved = _position;
                    var label = ReadKey();
                    SkipSpacesAndComments();
                    if (label is null || !Consume(':')) { label = "_"; _position = saved; }
                    else if (!GesText.IsFieldName(label)) return Fail(Code.InvalidKey, saved);
                    else if (known.Contains(label)) return Fail(Code.DuplicateKey, saved);
                    SkipWhitespace();
                    if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
                    if (ReadValue(depth) is not { } value) return null;
                    labels.Add(label);
                    values.Add(value);
                }
                var separator = Separator(')', open);
                if (separator < 0) return null;
                if (separator > 0) break;
            }
        }
        SkipWhitespace();
        var result = handler ? GesDocumentNode.Handler(name, labels.ToArray()) : GesDocumentNode.Message(name, labels.ToArray(), values.ToArray(), formStart);
        if (!handler && StartsWord("with"))
        {
            _position += 4;
            var tags = new List<GesDocumentNode>();
            while (true)
            {
                if (ReadValue(depth) is not { } tag) return null;
                tags.Add(tag);
                var separator = Separator(')', outerOpen);
                if (separator < 0) return null;
                if (separator > 0) break;
            }
            return GesDocumentNode.Form("message", ["_", "tags"], [result, GesDocumentNode.List(tags.ToArray())], formStart);
        }
        if (Consume(')')) return result;
        return _position == _text.Length ? Fail(Code.UnclosedBracket, outerOpen) : Fail(Code.UnexpectedToken, _position);
    }

    // `:HandlerSet(Name(labels), ...)` after its opening parenthesis: distinct signatures, a repeated one is a duplicate key.
    private GesDocumentNode? ReadHandlerSet(int formStart, int open)
    {
        var handlers = new List<GesDocumentNode>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
        if (Consume(')')) return GesDocumentNode.HandlerSet([]);
        while (_position < _text.Length)
        {
            if (_items++ >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
            var handlerStart = _position;
            var name = ReadName();
            if (name is null || !GesText.IsMessageName(name)) return Fail(Code.InvalidLiteral, formStart);
            SkipWhitespace();
            var handlerOpen = _position;
            if (!Consume('(')) return Fail(Code.InvalidLiteral, formStart);
            SkipWhitespace();
            var labels = new List<string>();
            var known = new LabelSet(labels);
            if (_position == _text.Length) return Fail(Code.UnclosedBracket, handlerOpen);
            if (!Consume(')'))
            {
                while (_position < _text.Length)
                {
                    if (_items++ >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
                    var labelStart = _position;
                    var label = ReadName();
                    if (label is null) return Fail(Code.InvalidLiteral, formStart);
                    if (label != "_" && !GesText.IsFieldName(label)) return Fail(Code.InvalidKey, labelStart);
                    if (label != "_" && known.Contains(label)) return Fail(Code.DuplicateKey, labelStart);
                    labels.Add(label);
                    var labelSeparator = Separator(')', handlerOpen);
                    if (labelSeparator < 0) return null;
                    if (labelSeparator > 0) break;
                }
            }

            if (!seen.Add(name + "(" + string.Join(",", labels) + ")")) return Fail(Code.DuplicateKey, handlerStart);
            handlers.Add(GesDocumentNode.Handler(name, labels.ToArray()));
            var separator = Separator(')', open);
            if (separator < 0) return null;
            if (separator > 0) break;
        }

        return _position > 0 && _text[_position - 1] == ')' ? GesDocumentNode.HandlerSet(handlers.ToArray()) : null;
    }

    // Callers skip any permitted whitespace first; a type name follows its `:` directly, like the source type token.
    private string? ReadName()
    {
        var start = _position;
        while (_position < _text.Length && IsNameCharacter(_text[_position])) _position++;
        return _position == start ? null : _text.Substring(start, _position - start);
    }

    // Whether the text continues with `word` and no further name character.
    private bool StartsWord(string word)
        => _text.AsSpan(_position).StartsWith(word.AsSpan(), StringComparison.Ordinal)
            && (_position + word.Length == _text.Length || !IsNameCharacter(_text[_position + word.Length]));

    private static bool IsNameCharacter(char value) => value is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_';

    private GesDocumentNode? ReadSpatial(int depth, bool point)
    {
        var formStart = _position;
        _position += point ? 6 : 7;
        SkipWhitespace();
        var open = _position;
        if (!Consume('(')) return Fail(Code.InvalidLiteral, formStart);
        if (depth >= MaximumDepth) return Limit("MaxLiteralDepth", MaximumDepth, formStart);
        var x = 0d;
        var y = 0d;
        var z = 0d;
        GesQuantityUnit? unit = null;
        bool? labeled = null;
        var previousIndex = -1;
        SkipWhitespace();
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
        if (Consume(')')) return GesDocumentNode.Spatial(point, x, y, z, GesQuantityUnit.UnitNone);
        while (_position < _text.Length)
        {
            if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
            _items++;
            var hasLabel = _text[_position] is 'x' or 'y' or 'z';
            if (labeled.HasValue && labeled != hasLabel) return Fail(Code.InvalidLiteral, formStart);
            labeled = hasLabel;
            var index = previousIndex + 1;
            var labelStart = _position;
            if (hasLabel)
            {
                index = _text[_position++] - 'x';
                SkipSpacesAndComments();
                if (!Consume(':')) return Fail(Code.InvalidLiteral, formStart);
                SkipWhitespace();
                if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
            }
            if (hasLabel && index == previousIndex) return Fail(Code.DuplicateKey, labelStart);
            if (index > 2 || index <= previousIndex || previousIndex >= 0 && index != previousIndex + 1) return Fail(Code.InvalidLiteral, formStart);
            previousIndex = index;
            var start = _position;
            _position = GesNumberLiteral.TokenEnd(_text, _position, brackets: false);
            EndTokenAtComment(start);
            if (_position == start) return Fail(Code.UnexpectedToken, _position);
            var component = GesNumberLiteral.Read(_text, start, _position - start, percentage: _text[_position - 1] == '%', allowGrouping: false);
            if (!component.IsValid) return TokenFailure(start, _position);
            if (component.Kind is not (GesNumberLiteralKind.Integer or GesNumberLiteralKind.Float or GesNumberLiteralKind.Percentage))
                return Fail(Code.InvalidLiteral, formStart);
            if (unit.HasValue && unit != component.Unit) return Fail(Code.InvalidLiteral, formStart);
            unit = component.Unit;
            var number = component.Kind == GesNumberLiteralKind.Integer ? component.IntegerValue : component.FloatValue;
            if (double.IsNaN(number)) return Fail(Code.InvalidLiteral, formStart);
            switch (index)
            {
                case 0: x = number; break;
                case 1: y = number; break;
                case 2: z = number; break;
            }
            var separator = Separator(')', open);
            if (separator < 0) return null;
            if (separator > 0) return GesDocumentNode.Spatial(point, x, y, z, unit.Value);
        }
        return null;
    }

    private GesDocumentNode? ReadDice(int formStart)
    {
        var open = _position;
        _position++;
        SkipWhitespace();
        if (Consume(']')) return GesDocumentNode.Dice([]);
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
        var rolls = new List<int>();
        while (_position < _text.Length)
        {
            if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
            _items++;
            if (_text[_position] is < '0' or > '9') return Fail(Code.InvalidLiteral, formStart);
            if (ReadValue(0) is not { } roll) return null;
            if (roll.Kind != GesDocumentNodeKind.Number || roll.Number.Kind != GesNumberLiteralKind.Integer || roll.Number.Unit != GesQuantityUnit.UnitNone
                || roll.Number.IntegerValue is <= 0 or > int.MaxValue)
                return Fail(Code.InvalidLiteral, formStart);
            rolls.Add((int)roll.Number.IntegerValue);
            var separator = Separator(']', open);
            if (separator < 0) return null;
            if (separator > 0) return GesDocumentNode.Dice(rolls.ToArray());
        }
        return null;
    }

    // `:Bytes[...]` holds integer literals from 0 to 255.
    private GesDocumentNode? ReadBytes(int formStart)
    {
        var open = _position;
        _position++;
        SkipWhitespace();
        if (Consume(']')) return GesDocumentNode.BytesValue([]);
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);
        var bytes = new List<byte>();
        while (_position < _text.Length)
        {
            if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
            _items++;
            if (_text[_position] is < '0' or > '9') return Fail(Code.InvalidLiteral, formStart);
            if (ReadValue(0) is not { } item) return null;
            if (item.Kind != GesDocumentNodeKind.Number || item.Number.Kind != GesNumberLiteralKind.Integer || item.Number.Unit != GesQuantityUnit.UnitNone
                || item.Number.IntegerValue is < 0 or > 255)
                return Fail(Code.InvalidLiteral, formStart);
            bytes.Add((byte)item.Number.IntegerValue);
            var separator = Separator(']', open);
            if (separator < 0) return null;
            if (separator > 0) return GesDocumentNode.BytesValue(bytes.ToArray());
        }
        return null;
    }

    private GesDocumentNode? ReadCollection(int depth)
    {
        var open = _position;
        _position++;
        SkipWhitespace();
        if (Consume(']')) return GesDocumentNode.List([]);
        var contentStart = _position;
        if (Consume(':'))
        {
            SkipWhitespace();
            if (Consume(']')) return GesDocumentNode.Map([], []);
            // A leading typed literal, such as [:Dice[]], is a List item.
            _position = contentStart;
        }
        if (_position == _text.Length) return Fail(Code.UnclosedBracket, open);

        var saved = _position;
        bool isMap;
        if (_text[_position] == '@')
        {
            var end = ScanHandle(_position, out _, out _, out _, out _);
            if (end >= 0) _position = end;
            SkipSpacesAndComments();
            isMap = end >= 0 && Consume(':');
        }
        else
        {
            var key = ReadKey();
            SkipSpacesAndComments();
            isMap = key is not null && Consume(':');
        }
        _position = saved;
        // The same with all errors stands apart, because its state would cost every collection about 3 %.
        if (_errors is not null) return ReadAllOf(isMap, depth, open);
        var keys = isMap ? new List<string>() : null;
        var keyOffsets = isMap ? new List<int>() : null;
        var handleKeys = isMap ? new List<bool>() : null;
        var seen = isMap ? new HashSet<string>(StringComparer.Ordinal) : null;
        var values = new List<GesDocumentNode>();
        while (_position < _text.Length)
        {
            if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
            _items++;
            if (isMap)
            {
                SkipWhitespace();
                var keyStart = _position;
                var key = ReadEntryKey(out var isHandle, out var identity);
                if (_error is not null) return null;
                if (key is null) return Fail(keyStart < _text.Length && _text[keyStart] is '\'' or '"' ? Code.UnclosedText : Code.InvalidKey, keyStart);
                if (!seen!.Add(identity)) return Fail(Code.DuplicateKey, keyStart);
                SkipSpacesAndComments();
                if (!Consume(':')) return Fail(Code.MissingColon, _position);
                if (ReadEntryValue(depth, block: true) is not { } entry) return null;
                keys!.Add(key);
                keyOffsets!.Add(keyStart);
                handleKeys!.Add(isHandle);
                values.Add(entry);
            }
            else
            {
                if (ReadValue(depth, block: true) is not { } item) return null;
                values.Add(item);
            }
            var separator = Separator(']', open);
            if (separator < 0) return null;
            if (separator > 0) return isMap ? GesDocumentNode.Map(keys!.ToArray(), values.ToArray(), keyOffsets!.ToArray(), HandleKeyFlags(handleKeys!)) : GesDocumentNode.List(values.ToArray());
        }
        return null;
    }

    // The rest of a collection behind its bracket where all errors are asked for.
    private GesDocumentNode? ReadAllOf(bool isMap, int depth, int open)
    {
        var values = new List<GesDocumentNode>();
        var entries = isMap ? new MapEntries(values) : default;
        var broken = false;
        // Whether an entry was of the other kind, so that nobody knows which one the collection is.
        var mixed = false;
        while (_position < _text.Length)
        {
            if (_items >= _maximumItems) return Limit("MaxLiteralItems", _maximumItems, _position);
            _items++;
            int separator;
            if (isMap)
            {
                SkipWhitespace();
                var start = _position;
                var count = values.Count;
                var read = ReadMapEntry(depth, in entries);
                if (read) Settle(in entries, count, start);
                separator = read ? Separator(']', open) : -1;
                if (separator < 0)
                {
                    var other = !IsKeyed(start);
                    var keyless = values.Count == count;
                    var extra = AtExtraComma;
                    SpoilLine(in entries);
                    separator = Recover(start, key: keyless, ']', open, silent: other && broken);
                    if (!extra) Spoil(in entries, count, start);
                    mixed |= other;
                    broken = true;
                }
            }
            else
            {
                separator = ReadItem(depth, values, ']', open, ref broken, ref mixed);
            }
            if (separator < 0) return null;
            if (separator == 0) continue;
            // One of which no item could be read whole may be a List or a Map.
            if (mixed || values.TrueForAll(isMap ? static value => value.Kind == GesDocumentNodeKind.Error : IsSpoilt)) return GesDocumentNode.Error(open);
            return Contained(isMap ? entries.Map() : GesDocumentNode.List(values.ToArray()), open, broken);
        }
        return null;
    }

    private bool ReadMapEntry(int depth, in MapEntries entries)
    {
        var keyStart = _position;
        var key = ReadEntryKey(out var isHandle, out var identity);
        if (_error is not null) return false;
        if (key is null) return Fail(keyStart < _text.Length && _text[keyStart] is '\'' or '"' ? Code.UnclosedText : Code.InvalidKey, keyStart) is not null;
        return ReadMapValue(depth, in entries, key, keyStart, isHandle, identity);
    }

    private string? ReadKey()
    {
        SkipWhitespace();
        if (_position < _text.Length && _text[_position] is '\'' or '"') return ReadText();
        var start = _position;
        if (_position == _text.Length || _text[_position] is < 'a' or > 'z') return null;
        _position++;
        while (_position < _text.Length && _text[_position] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9') _position++;
        return _text.Substring(start, _position - start);
    }

    // Ends one container entry: 1 when the container closes, 0 when another entry follows, -1 on failure. Line
    // breaks also end entries, and one trailing comma is accepted.
    private int Separator(char close, int open)
    {
        SkipSpacesAndComments();
        if (Consume(close)) return 1;
        if (_position == _text.Length) { Fail(Code.UnclosedBracket, open); return -1; }
        if (!Consume(',') && !AtLineBreak) { Fail(Code.UnexpectedToken, _position); return -1; }
        SkipWhitespace();
        if (_position == _text.Length) { Fail(Code.UnclosedBracket, open); return -1; }
        if (Consume(close)) return 1;
        if (_text[_position] == ',') { Fail(Code.UnexpectedToken, _position); return -1; }
        return 0;
    }

    // Classifies an unreadable value token.
    private GesDocumentNode? TokenFailure(int start, int end)
    {
        var first = _text[start];
        if (first is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_') return Fail(Code.UnquotedText, start, end);
        var suffix = UnitSuffixStart(start, end);
        if (suffix < 0) return Fail(Code.InvalidLiteral, start, end);
        var ambiguous = GesQuantityUnits.AmbiguousSpellingAt(_text, suffix, end);
        return Fail(ambiguous is not null && suffix + ambiguous.Length == end ? Code.AmbiguousUnit : Code.UnknownUnit, start, end);
    }

    // The start of the unit suffix when a numeric prefix is followed by an ASCII letter, `°` or `/`, else -1.
    private int UnitSuffixStart(int start, int end)
    {
        var index = start;
        if (index < end && _text[index] is '+' or '-') index++;
        // An invalid hexadecimal number has no unit suffix.
        if (end - index >= 2 && _text[index] == '0' && _text[index + 1] == 'x') return -1;
        var digits = SkipDigits(ref index, end);
        if (index < end && _text[index] == '.')
        {
            index++;
            digits |= SkipDigits(ref index, end);
        }
        if (!digits) return -1;
        if (index < end && _text[index] is 'e' or 'E')
        {
            var exponent = index + 1;
            if (exponent < end && _text[exponent] is '+' or '-') exponent++;
            if (SkipDigits(ref exponent, end)) index = exponent;
        }
        return index < end && _text[index] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '°' or '/' ? index : -1;
    }

    private bool SkipDigits(ref int index, int end)
    {
        if (index >= end || _text[index] is < '0' or > '9') return false;
        index++;
        while (index < end && _text[index] is >= '0' and <= '9' or '_') index++;
        return true;
    }

    // Records the first error. Without an explicit end, the range covers the `:Name` of a form, or the scalar at the
    // position, or nothing at a line break and at the end.
    private GesDocumentNode? Fail(string code, int position, int end = -1)
    {
        _error ??= Error(code, position, end);
        return null;
    }

    private GesDocumentDiagnostic Error(string code, int position, int end = -1)
    {
        if (end < 0)
        {
            end = position;
            if (position < _text.Length && _text[position] == ':' && position + 1 < _text.Length && GesText.IsAsciiLetter(_text[position + 1]))
            {
                end = position + 1;
                while (end < _text.Length && IsNameCharacter(_text[end])) end++;
            }
            else if (position < _text.Length && _text[position] is not ('\n' or '\r'))
                end = position + GesText.ScalarUtf16LengthAt(_text, position);
        }
        return new GesDocumentDiagnostic(code, position, end);
    }

    private GesDocumentNode? Limit(string name, int value, int position)
    {
        _error ??= new GesDocumentDiagnostic(Code.LimitExceeded, position, position, name, value);
        return null;
    }

    private bool Consume(char value)
    {
        if (_position == _text.Length || _text[_position] != value) return false;
        _position++;
        return true;
    }

    // A comment ends an unquoted token.
    private void EndTokenAtComment(int start)
    {
        var comment = _text.IndexOf("//", start, _position - start, StringComparison.Ordinal);
        if (comment >= 0) _position = comment;
    }

    private bool AtComment => _position + 1 < _text.Length && _text[_position] == '/' && _text[_position + 1] == '/';

    private bool AtLineBreak => _position < _text.Length && _text[_position] is '\n' or '\r';

    private void SkipWhitespace()
    {
        SkipSpacesAndComments();
        while (AtLineBreak)
        {
            _position++;
            SkipSpacesAndComments();
        }
    }

    // Trivia between a key or label and its colon or value: documents keep both on one line.
    private void SkipSpacesAndComments()
    {
        while (_position < _text.Length)
        {
            if (_text[_position] is ' ' or '\t') _position++;
            else if (AtComment) while (_position < _text.Length && _text[_position] is not ('\n' or '\r')) _position++;
            else return;
        }
    }

    private static bool IsWhitespace(char value) => value is ' ' or '\t' or '\r' or '\n';
}
