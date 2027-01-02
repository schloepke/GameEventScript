// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;
using DeclarationKind = GameEventScript.Syntax.GesSchemaDeclarationKind;

namespace GameEventScript.Editing;

// A document or store file as it is written now, also with errors.
internal sealed class GesDocumentText(string name, string text) : GesEditText(name, text)
{
    private List<GesEditToken>? _tokens;

    internal List<GesEditToken> Tokens => _tokens ??= GesEditTokens.Of(Text, isDocument: true);

    // The end of a token of a document: `name.` and `a-b` of a store key are several.
    internal string Word(int token) => Text.Substring(Tokens[token].Start, Tokens[token].End - Tokens[token].Start);
}

// What the names of a document mean by the schema of its header, and what may stand at a place. It walks the text once along the types of
// the schema. A place whose type is not sure, such as one in free data, has no answer.
internal sealed class GesDocumentModel
{
    private const int MaximumDepth = 200;

    // A record that is being written: what `name in` and `path in` of its fields look names up in.
    private sealed class Frame(Frame? parent, IReadOnlyList<GesShape> shapes)
    {
        internal Frame? Parent { get; } = parent;

        internal IReadOnlyList<GesShape> Shapes { get; set; } = shapes;

        // The names that the elements of a field have, by the field.
        internal Dictionary<string, List<(string Name, int Start, int End)>> Names { get; } = new(StringComparer.Ordinal);

        internal HashSet<string> Used { get; } = new(StringComparer.Ordinal);

        // Where the value of a field begins, by the field.
        internal Dictionary<string, int> Values { get; } = new(StringComparer.Ordinal);
    }

    private enum PlaceKind : byte
    {
        Header,
        Key,
        Value,
        BlockParts,
        StoreItem,
        HeaderType
    }

    private sealed record Place(PlaceKind Kind, IReadOnlyList<GesShape> Shapes, Frame? Frame)
    {
        // What an element may be where the same brackets take a key or an element.
        internal IReadOnlyList<GesShape> Elements { get; init; } = [];
    }

    private readonly GesDocumentText _text;
    private readonly GesSchemaIndex _schemas;
    private readonly List<GesEditName> _names = [];
    private readonly List<(int Token, Frame Frame, string Field)> _references = [];

    // The values that name an argument of the handler in another field.
    private readonly List<(int Token, Frame Frame, string Field)> _arguments = [];
    private readonly int _cursor;
    private Place? _place;
    private int _index;
    private int _depth;

    // How deep the walk stands in values of a block, none of which holds a block.
    private int _parts;
    private bool _isStore;

    private GesDocumentModel(GesDocumentText text, GesSchemaIndex schemas, int cursor) => (_text, _schemas, _cursor) = (text, schemas, cursor);

    private List<GesEditToken> Tokens => _text.Tokens;

    internal static IReadOnlyList<GesEditName> NamesOf(GesDocumentText text, GesSchemaIndex schemas)
    {
        var model = new GesDocumentModel(text, schemas, int.MaxValue);
        model.Document();
        foreach (var (token, frame, field) in model._references)
            if (model.Target(frame, field, model.Plain(token)) is { } target) model.Add(token, NameKey(text, target.Start));
        foreach (var (token, frame, field) in model._arguments)
            if (model.HandlerAt(frame, field) is { } handler && GesSchemaIndex.Find(schemas.ArgumentsOf(text.Word(handler)), model.Plain(token)) is { } argument) model.Add(token, argument.Key);
        model._names.Sort((left, right) => left.Start.CompareTo(right.Start));
        return model._names;
    }

    private static string NameKey(GesDocumentText text, int start) => $"d-name:{text.Name}|{start}";

    // The symbol of a name that the document itself declares.
    internal static GesEditSymbol? Symbol(GesDocumentText text, string key)
    {
        var start = int.Parse(key.Substring(key.LastIndexOf('|') + 1), System.Globalization.CultureInfo.InvariantCulture);
        var index = GesEditTokens.At(text.Tokens, start);
        if (index >= text.Tokens.Count) return null;
        var line = GesEditTokens.LineStart(text.Text, start);
        while (line < start && GesText.IsInlineWhitespace(text.Text[line])) line++;
        var end = text.Text.IndexOfAny(['\r', '\n'], start);
        if (end < 0) end = text.Text.Length;
        return new GesEditSymbol(key, text.Word(index), new GesEditPlace(text, start, text.Tokens[index].End)) { Declaration = new GesEditPlace(text, line, end) };
    }

    // Tokens ----------------------------------------------------------------------------------------------------------------

    private bool IsEnd => _index >= Tokens.Count;

    private bool Is(int token, char symbol) => token < Tokens.Count && Tokens[token].Kind == GesEditTokenKind.Symbol && _text.Text[Tokens[token].Start] == symbol;

    private bool IsClosing => Is(_index, ']') || Is(_index, ')') || Is(_index, '}');

    // Whether a line ends between a token and the one before it.
    private bool IsNewLine(int token)
    {
        if (token == 0 || token >= Tokens.Count) return true;
        for (var index = Tokens[token - 1].End; index < Tokens[token].Start; index++)
            if (GesText.IsLineBreak(_text.Text[index])) return true;
        return false;
    }

    // Whether a value of several tokens such as `draft.steps` goes on with a token.
    private bool GoesOn(int token) => IsAdjacent(token) && !(Tokens[token].Kind == GesEditTokenKind.Symbol && _text.Text[Tokens[token].Start] is ',' or '[' or ']' or '{' or '}' or ')');

    private bool IsAdjacent(int token) => token > 0 && token < Tokens.Count && Tokens[token].Start == Tokens[token - 1].End;

    // The name that a word, a quoted text or a tag stands for.
    private string Plain(int token)
    {
        var word = _text.Word(token);
        return Tokens[token].Kind switch
        {
            GesEditTokenKind.Tag => word.Substring(1),
            GesEditTokenKind.Text when word.Length >= 2 => word.Substring(1, word.Length - 2).Replace($"{word[0]}{word[0]}", $"{word[0]}"),
            _ => word
        };
    }

    private void Add(int token, string? key, bool isDeclaration = false)
    {
        if (key is not null && token < Tokens.Count) _names.Add(new GesEditName(Tokens[token].Start, Tokens[token].End, key, isDeclaration));
    }

    // Whether the word that is being written stands at the next token. The first place that asks is the innermost one.
    private bool IsReached => _place is null && _cursor != int.MaxValue && (IsEnd || Tokens[_index].Start >= _cursor) && (_index == 0 || Tokens[_index - 1].End <= _cursor);

    // Whether the word being written starts on the line of the token before it.
    private bool IsOnLine
    {
        get
        {
            if (_index == 0) return false;
            for (var index = Tokens[_index - 1].End; index < _cursor; index++)
                if (GesText.IsLineBreak(_text.Text[index])) return false;
            return true;
        }
    }

    // Document ----------------------------------------------------------------------------------------------------------------

    private void Document()
    {
        if (IsReached)
        {
            _place = new Place(PlaceKind.Header, [], null);
            return;
        }

        var types = new List<GesShape>();
        if (!IsEnd && _text.Word(0) is ":Schema" or ":Store" && Is(1, '('))
        {
            _isStore = _text.Word(0) == ":Store";
            for (_index = 2; !IsEnd && !IsClosing; _index++)
            {
                if (IsReached) _place = new Place(PlaceKind.HeaderType, [], null);
                var word = _text.Word(_index);
                if (_isStore && Tokens[_index].Kind == GesEditTokenKind.Handle && _schemas.Handle(word.Substring(1)) is not null)
                {
                    Add(_index, "handle:" + word.Substring(1));
                    types.Add(new GesShape(GesShapeKind.Handle, word.Substring(1)));
                }
                else if (!_isStore && Tokens[_index].Kind == GesEditTokenKind.Type && _schemas.Type(word.Substring(1)) is not null)
                {
                    Add(_index, "type:" + word.Substring(1));
                    if (types.Count == 0) types.Add(new GesShape(GesShapeKind.Type, word.Substring(1)));
                }
            }

            if (IsReached) _place = new Place(PlaceKind.HeaderType, [], null);
            if (!IsEnd) _index++;
        }

        if (_isStore) Store(types, isRoot: true);
        else Entries(types, new Frame(null, types));
    }

    // The items of a store file, of one section or of a module.
    private void Store(List<GesShape> types, bool isRoot)
    {
        while (true)
        {
            while (Is(_index, ',')) _index++;
            if (IsReached && !(IsOnLine && _index > 0 && !Is(_index - 1, ',') && !Is(_index - 1, '{'))) _place = new Place(PlaceKind.StoreItem, isRoot ? types : [], null);
            if (IsEnd) return;
            if (IsClosing)
            {
                if (!isRoot) return;
                _index++;
                continue;
            }

            var (token, word) = (_index, _text.Word(_index));
            if (Tokens[token].Kind == GesEditTokenKind.Handle && Is(token + 1, '{'))
            {
                _index += 2;
                var section = _schemas.Handle(word.Substring(1)) is null ? [] : new List<GesShape> { new(GesShapeKind.Handle, word.Substring(1)) };
                if (section.Count > 0) Add(token, "handle:" + word.Substring(1));
                Store(section, isRoot: false);
                if (!IsEnd) _index++;
                continue;
            }

            if (word is "import" or "module" && !Is(token + 1, ':'))
            {
                while (!IsEnd && !Is(_index, '{') && (_index == token || !IsNewLine(_index))) _index++;
                if (word == "import" || !Is(_index, '{')) continue;
                _index++;
                Store(types, isRoot: false);
                if (!IsEnd) _index++;
                continue;
            }

            // A key may have several tokens, such as `drone.gnabblo/3`.
            for (_index++; !IsEnd && !IsNewLine(_index) && !Is(_index, ':') && !IsClosing && !Is(_index, ',') && !Is(_index, '{');) _index++;
            if (!Is(_index, ':')) continue;
            _index++;
            var state = new List<GesShape>();
            if (types.Count == 1 && _schemas.StateOf(types[0]) is { Length: > 0 } name) state.Add(new GesShape(GesShapeKind.Type, name));
            if (IsReached && IsOnLine) _place = new Place(PlaceKind.Value, state, null);
            if (!IsEnd && !IsNewLine(_index)) Value(state, null, default((Frame, GesFieldInfo?, string)?));
        }
    }

    // The entries of a record or Map up to its closing bracket.
    private void Entries(IReadOnlyList<GesShape> shapes, Frame frame, IReadOnlyList<GesShape>? elements = null, (Frame Frame, string Field)? owner = null)
    {
        while (true)
        {
            while (Is(_index, ',')) _index++;
            if (IsReached && (!IsOnLine || _index == 0 || Is(_index - 1, ',') || Is(_index - 1, '[') || Is(_index - 1, '{')))
                _place = elements is null || shapes.Count > 0 && frame.Used.Count > 0 ? new Place(PlaceKind.Key, shapes, frame) { Elements = elements ?? [] } : new Place(PlaceKind.Value, elements, frame);
            if (IsEnd || IsClosing && _depth > 0) return;
            var token = _index;
            if (IsClosing)
            {
                _index++;
                continue;
            }

            if (IsKey(token))
            {
                var name = Plain(token);
                var field = Tokens[token].Kind is GesEditTokenKind.LowerWord or GesEditTokenKind.Text ? _schemas.MemberOf(shapes, name) : null;
                if (field is { IsComputed: true }) field = null;
                Add(token, field?.Key);
                if (field is null && Tokens[token].Kind == GesEditTokenKind.Handle && _schemas.Handle(_text.Word(token).Substring(1)) is not null) Add(token, "handle:" + _text.Word(token).Substring(1));
                frame.Used.Add(name);
                // A name in a Map of names, which a handle is not.
                if (owner is { } map && field is null && Tokens[token].Kind != GesEditTokenKind.Handle) Declare(map.Frame, map.Field, token);
                IReadOnlyList<GesShape> value = field is not null ? _schemas.ShapesOf(field) : shapes is [{ Kind: GesShapeKind.Map }] ? shapes[0].Element : [];
                _index = (Tokens[token].Kind == GesEditTokenKind.Handle ? IdEnd(token) ?? token + 1 : token + 1) + 1;
                if (IsReached && IsOnLine) _place = new Place(PlaceKind.Value, value, frame);
                if (!IsEnd && !IsNewLine(_index) && !Is(_index, ',') && !IsClosing) Value(value, frame, field is null ? null : (frame, field));
                continue;
            }

            if (elements is null || shapes.Count > 0 && frame.Used.Count > 0) Skip();
            else Value(elements, owner?.Frame ?? frame, owner is { } list ? (list.Frame, null, list.Field) : null);
        }
    }

    private bool IsKey(int token)
    {
        if (Tokens[token].Kind is GesEditTokenKind.LowerWord or GesEditTokenKind.Text) return Is(token + 1, ':');
        // `@Unit:3: value` of a Map by handles.
        return Tokens[token].Kind == GesEditTokenKind.Handle && IdEnd(token) is not null;
    }

    // The colon behind the id of a handle, which starts with a colon of its own, or null.
    private int? IdEnd(int token)
    {
        if (!IsAdjacent(token + 1) || _text.Text[Tokens[token + 1].Start] != ':') return null;
        for (token += 2; IsAdjacent(token); token++)
            if (Is(token, ':')) return token;
        return null;
    }

    private void Declare(Frame frame, string field, int token)
    {
        if (!frame.Names.TryGetValue(field, out var names)) frame.Names[field] = names = [];
        names.Add((Plain(token), Tokens[token].Start, Tokens[token].End));
        Add(token, NameKey(_text, Tokens[token].Start), true);
    }

    private (string Name, int Start, int End)? Target(Frame frame, string field, string name)
    {
        for (var current = frame; current is not null; current = current.Parent!)
        {
            if (_schemas.MemberOf(current.Shapes, field) is null) continue;
            if (!current.Names.TryGetValue(field, out var names)) return null;
            foreach (var declared in names)
                if (declared.Name == name) return declared;
            return null;
        }

        return null;
    }

    private void Value(IReadOnlyList<GesShape> shapes, Frame? frame, (Frame Frame, GesFieldInfo Field)? place) => Value(shapes, frame, place is { } known ? (known.Frame, known.Field, known.Field.Name) : null);

    // One value. `place` is the field that it is written for, or whose List or Map it is an element of.
    private void Value(IReadOnlyList<GesShape> shapes, Frame? frame, (Frame Frame, GesFieldInfo? Field, string Name)? place)
    {
        if (++_depth > MaximumDepth)
        {
            _depth--;
            Skip();
            return;
        }

        var token = _index;
        var word = _text.Word(token);
        if (place is { Field: { } own } at) at.Frame.Values.TryAdd(own.Name, token);
        switch (Tokens[token].Kind)
        {
            case GesEditTokenKind.Symbol when Is(token, '['): Container(shapes, frame, place); break;
            case GesEditTokenKind.LowerWord when _parts == 0 && IsBlock(token): Block(shapes, frame, place); break;
            case GesEditTokenKind.LowerWord or GesEditTokenKind.Tag or GesEditTokenKind.Text:
                if (Tokens[token].Kind != GesEditTokenKind.Text && GesSchemaIndex.TagOf(shapes, Plain(token)) is { } tag && !GoesOn(token + 1)) Add(token, tag.Key);
                else if (!GoesOn(token + 1)) Name(shapes, frame, token);
                Rest();
                break;
            case GesEditTokenKind.UpperWord:
                Add(token, _schemas.MessageKey(word));
                foreach (var label in Labels(token))
                    if (GesSchemaIndex.Find(_schemas.ArgumentsOf(word), _text.Word(label)) is { } argument) Add(label, argument.Key);
                Rest();
                break;
            case GesEditTokenKind.Type:
                Add(token, _schemas.TypeKey(word.Substring(1)));
                Rest();
                break;
            case GesEditTokenKind.Handle:
                if (_schemas.Handle(word.Substring(1)) is not null) Add(token, "handle:" + word.Substring(1));
                Rest();
                break;
            default: Skip(); break;
        }

        _depth--;
    }

    // A name that other entries of the document declare (specs/Schemas.md#dependent-fields).
    private void Name(IReadOnlyList<GesShape> shapes, Frame? frame, int token)
    {
        if (frame is null) return;
        if (AnchorField(shapes, GesSchemaAnchorKind.Name) is { } field) _references.Add((token, frame, field));
        else if (AnchorField(shapes, GesSchemaAnchorKind.Argument) is { } handler) _arguments.Add((token, frame, handler));
    }

    // The handler that the nearest field of this name holds, such as `Hit(part, damage)`, or null.
    private int? HandlerAt(Frame frame, string field) => ValueAt(frame, field) is { } token && Is(token + 1, '(') ? token : null;

    // The message or set of messages that the nearest field of this name holds.
    private int? ValueAt(Frame? frame, string field)
    {
        for (; frame is not null; frame = frame.Parent)
            if (_schemas.MemberOf(frame.Shapes, field) is not null) return frame.Values.TryGetValue(field, out var token) && Tokens[token].Kind == GesEditTokenKind.UpperWord ? token : null;
        return null;
    }

    // The labels in the parentheses behind a message.
    private IEnumerable<int> Labels(int token)
    {
        if (!Is(token + 1, '(') || !IsAdjacent(token + 1)) yield break;
        for (token += 2; token < Tokens.Count && !Is(token, ')') && (Tokens[token].Kind == GesEditTokenKind.LowerWord || Is(token, ',')); token++)
            if (!Is(token, ',')) yield return token;
    }

    private static string? AnchorField(IReadOnlyList<GesShape> shapes, GesSchemaAnchorKind kind)
    {
        string? field = null;
        foreach (var shape in shapes)
        {
            if (shape.Syntax is not { EntryList: null } syntax || syntax.Anchor != kind) continue;
            if (field is not null && field != syntax.AnchorName) return null;
            field = syntax.AnchorName;
        }

        return field;
    }

    // Goes on behind a value: adjacent tokens and everything in its parentheses.
    private void Rest()
    {
        for (_index++; GoesOn(_index);)
            if (Is(_index, '(')) Skip();
            else _index++;
    }

    // Goes on behind one token or a whole bracket, whose types and handles keep their meaning.
    private void Skip()
    {
        if (!Is(_index, '[') && !Is(_index, '(') && !Is(_index, '{'))
        {
            _index++;
            return;
        }

        var depth = 0;
        for (; !IsEnd; _index++)
        {
            if (Is(_index, '[') || Is(_index, '(') || Is(_index, '{')) depth++;
            else if (IsClosing && --depth == 0)
            {
                _index++;
                return;
            }
            else if (Tokens[_index].Kind == GesEditTokenKind.Type) Add(_index, _schemas.TypeKey(_text.Word(_index).Substring(1)));
            if (IsReached) _place = new Place(PlaceKind.Value, [], null);
        }
    }

    private static List<GesShape> Of(IReadOnlyList<GesShape> shapes, GesShapeKind kind)
    {
        var result = new List<GesShape>();
        foreach (var shape in shapes)
            if (shape.Kind == kind) result.Add(shape);
        return result;
    }

    // A List, Map or record in square brackets.
    private void Container(IReadOnlyList<GesShape> shapes, Frame? frame, (Frame Frame, GesFieldInfo? Field, string Name)? place)
    {
        var open = _index++;
        var records = Of(shapes, GesShapeKind.Type);
        var maps = Of(shapes, GesShapeKind.Map);
        var lists = Of(shapes, GesShapeKind.List);
        var hasKeys = !IsEnd && !IsClosing && IsKey(_index);
        records = Fitting(records, _index, _ => true);
        List<GesShape>? elements = null;
        if (!hasKeys && lists.Count > 0)
        {
            elements = [];
            foreach (var list in lists) elements.AddRange(list.Element);
        }

        List<GesShape> entries = hasKeys || lists.Count == 0 ? records : [];
        // A Map takes its own keys only where no record can be meant.
        if (entries.Count == 0) entries = maps;
        var inner = new Frame(frame, entries);
        if (hasKeys && records.Count == 1 && place is { Field: null } element) Key(records, element, open);
        // What a List or Map holds is named by the field it stands in.
        var holds = place is { Field: not null } field && (elements is not null || entries == maps) ? (field.Frame, field.Name) : default((Frame, string)?);
        Entries(entries, inner, elements, holds);
        if (IsClosing) _index++;
    }

    // Declares the name of a List element that is written with labels: the value of its key field.
    private void Key(List<GesShape> records, (Frame Frame, GesFieldInfo? Field, string Name) place, int open)
    {
        foreach (var field in _schemas.MembersOf(records))
        {
            if (!field.IsKey) continue;
            if (ValueOf(open + 1, field.Name) is { } value && Tokens[value].Kind is GesEditTokenKind.LowerWord or GesEditTokenKind.Tag or GesEditTokenKind.Text) Declare(place.Frame, place.Name, value);
            return;
        }
    }

    // The token behind a key among the entries that begin at a token, or null.
    private int? ValueOf(int token, string key)
    {
        for (var depth = 0; token < Tokens.Count; token++)
        {
            if (Is(token, '[') || Is(token, '(') || Is(token, '{')) depth++;
            else if ((Is(token, ']') || Is(token, ')') || Is(token, '}')) && --depth < 0) return null;
            else if (depth == 0 && IsKey(token) && Plain(token) == key && token + 2 < Tokens.Count) return token + 2;
        }

        return null;
    }

    // The records that what is written fits: every key has a field, and a tag that a field takes is one of its tags.
    private List<GesShape> Fitting(List<GesShape> records, int token, Func<GesShape, bool> isPossible)
    {
        if (records.Count < 2) return records;
        var result = new List<GesShape>();
        foreach (var record in records)
        {
            var fits = isPossible(record);
            for (var (index, depth) = (token, 0); fits && index < Tokens.Count; index++)
            {
                if (Is(index, '[') || Is(index, '(') || Is(index, '{')) depth++;
                else if ((Is(index, ']') || Is(index, ')') || Is(index, '}')) && --depth < 0) break;
                else if (depth == 0 && IsKey(index))
                {
                    if (Tokens[index].Start == _cursor) continue;
                    var field = _schemas.MemberOf([record], Plain(index));
                    fits = field is not null && (index + 2 >= Tokens.Count || Tokens[index + 2].Kind != GesEditTokenKind.Tag || Takes(field, Plain(index + 2)));
                }
            }

            if (fits) result.Add(record);
        }

        return result.Count == 0 ? records : result;
    }

    private bool Takes(GesFieldInfo field, string tag)
    {
        var shapes = _schemas.ShapesOf(field);
        foreach (var shape in shapes)
            if (shape.Kind != GesShapeKind.Tag || shape.Tags is null) return true;
        return GesSchemaIndex.TagOf(shapes, tag) is not null;
    }

    // Blocks -------------------------------------------------------------------------------------------------------------------

    // `text title, wrap:` and `row {`.
    private bool IsBlock(int token)
    {
        if (_text.Word(token) is "true" or "false" or "nothing") return false;
        // The value behind the word is being written.
        if (_cursor != int.MaxValue && Tokens[token].End < _cursor && (token + 1 >= Tokens.Count || Tokens[token + 1].Start >= _cursor) && GesEditTokens.LineEnd(_text.Text, Tokens[token].End) >= _cursor) return true;
        if (token + 1 >= Tokens.Count) return false;
        if (Is(token + 1, '{')) return !IsNewLine(token + 1);
        if (IsAdjacent(token + 1) || IsNewLine(token + 1)) return false;
        return Tokens[token + 1].Kind != GesEditTokenKind.Symbol || Is(token + 1, '[');
    }

    private GesFieldInfo? Part(IReadOnlyList<GesShape> records, GesSchemaBlockPart part)
    {
        GesFieldInfo? found = null;
        foreach (var field in _schemas.MembersOf(records))
        {
            if (field.Block != part) continue;
            // The same field of several records counts once.
            if (found is not null && found.Key != field.Key) return null;
            found = field;
        }

        return found;
    }

    private void Block(IReadOnlyList<GesShape> shapes, Frame? frame, (Frame Frame, GesFieldInfo? Field, string Name)? place)
    {
        var head = _index++;
        var word = _text.Word(head);
        var records = new List<GesShape>();
        foreach (var shape in Of(shapes, GesShapeKind.Type))
            if (Part([shape], GesSchemaBlockPart.Word) is { } kind && GesSchemaIndex.TagOf(_schemas.ShapesOf(kind), word) is not null) records.Add(shape);
        if (records.Count > 1) records = FittingBlock(records);
        if (records.Count == 1) Add(head, GesSchemaIndex.TagOf(_schemas.ShapesOf(Part(records, GesSchemaBlockPart.Word)!), word)!.Value.Key);
        var inner = new Frame(frame, records);
        inner.Used.UnionWith(Names(records, GesSchemaBlockPart.Word));
        _parts++;
        // The parts: a value without a label, then labelled ones.
        var isFirst = true;
        while (true)
        {
            if (IsReached && (isFirst ? IsOnLine : _index > 0 && Is(_index - 1, ','))) _place = new Place(PlaceKind.BlockParts, records, inner) { Elements = isFirst && Part(records, GesSchemaBlockPart.Value) is { } first ? _schemas.ShapesOf(first) : [] };
            if (IsEnd || IsClosing || Is(_index, '{') || isFirst && IsNewLine(_index)) break;
            if (Tokens[_index].Kind == GesEditTokenKind.LowerWord && Is(_index + 1, ':'))
            {
                var field = _schemas.MemberOf(records, _text.Word(_index));
                Add(_index, field?.Key);
                inner.Used.Add(_text.Word(_index));
                _index += 2;
                var value = field is null ? [] : _schemas.ShapesOf(field);
                if (IsReached && IsOnLine) _place = new Place(PlaceKind.Value, value, inner);
                if (!IsEnd && !IsNewLine(_index) && !Is(_index, ',') && !IsClosing && !Is(_index, '{')) Value(value, inner, field is null ? null : (inner, field));
            }
            else if (isFirst)
            {
                var field = Part(records, GesSchemaBlockPart.Value);
                inner.Used.UnionWith(Names(records, GesSchemaBlockPart.Value));
                if (field is { IsKey: true } && place is { Field: null } element && Tokens[_index].Kind is GesEditTokenKind.LowerWord or GesEditTokenKind.Tag or GesEditTokenKind.Text)
                {
                    Declare(element.Frame, element.Name, _index);
                    Rest();
                }
                else Value(field is null ? [] : _schemas.ShapesOf(field), inner, field is null ? null : (inner, field));
            }
            else break;

            isFirst = false;
            if (!Is(_index, ',')) break;
            // The comma belongs to the list around the block where no label follows.
            if (_index + 2 < Tokens.Count && Tokens[_index + 1].Kind == GesEditTokenKind.LowerWord && Is(_index + 2, ':') || _place is null && _cursor != int.MaxValue && (_index + 1 >= Tokens.Count || Tokens[_index + 1].Start >= _cursor)) _index++;
            else break;
        }

        _parts--;
        if (!Is(_index, '{') || IsNewLine(_index)) return;
        _index++;
        var body = Part(records, GesSchemaBlockPart.Body);
        var elements = new List<GesShape>();
        if (body is not null)
            foreach (var shape in _schemas.ShapesOf(body))
                if (shape.Kind == GesShapeKind.List) elements.AddRange(shape.Element);
        Entries([], inner, elements, body is null ? null : (inner, body.Name));
        if (IsClosing) _index++;
    }

    private IEnumerable<string> Names(IReadOnlyList<GesShape> records, GesSchemaBlockPart part)
    {
        foreach (var field in _schemas.MembersOf(records))
            if (field.Block == part) yield return field.Name;
    }

    // Of several records with one head word those that have all labels of the line.
    private List<GesShape> FittingBlock(List<GesShape> records)
    {
        var result = new List<GesShape>();
        foreach (var record in records)
        {
            var fits = true;
            for (var (index, depth) = (_index, 0); fits && index < Tokens.Count && (!IsNewLine(index) || Is(index - 1, ',') || depth > 0); index++)
            {
                if (Is(index, '{') && depth == 0) break;
                if (Is(index, '[') || Is(index, '(')) depth++;
                else if ((Is(index, ']') || Is(index, ')') || Is(index, '}')) && --depth < 0) break;
                else if (depth == 0 && Tokens[index].Kind == GesEditTokenKind.LowerWord && Is(index + 1, ':') && Tokens[index].Start != _cursor) fits = _schemas.MemberOf([record], _text.Word(index)) is not null;
            }

            if (fits) result.Add(record);
        }

        return result.Count == 0 ? records : result;
    }

    // Completion -----------------------------------------------------------------------------------------------------------------

    internal static GesCompletionList Completion(GesDocumentText text, GesSchemaIndex schemas, int offset)
    {
        if (GesEditTokens.IsInComment(text.Text, text.Tokens, offset)) return GesCompletionList.Empty(offset);
        var source = text.Text;
        var at = GesEditTokens.At(text.Tokens, offset);
        if (at < text.Tokens.Count && text.Tokens[at].Start < offset && text.Tokens[at].Kind is GesEditTokenKind.Text or GesEditTokenKind.Number) return GesCompletionList.Empty(offset);
        if (at > 0 && text.Tokens[at - 1].End == offset && (text.Tokens[at - 1].Kind == GesEditTokenKind.Number || text.Tokens[at - 1].Kind == GesEditTokenKind.Text && !IsClosed(source, text.Tokens[at - 1]))) return GesCompletionList.Empty(offset);
        var (start, end) = (offset, offset);
        while (start > 0 && IsNameUnit(source[start - 1])) start--;
        while (end < source.Length && IsNameUnit(source[end])) end++;
        // A name with a dot or behind a handle is a path or an id, which only other entries know.
        if (start > 0 && source[start - 1] == '.') return GesCompletionList.Empty(offset);
        var sign = '\0';
        if (start > 0 && source[start - 1] is '@' or '#' || start > 0 && source[start - 1] == ':' && (start < 2 || !IsNameUnit(source[start - 2]) && source[start - 2] is not ('\'' or '"'))) sign = source[--start];
        else if (start > 1 && source[start - 1] == ':' && InHandle(text, start - 1)) return GesCompletionList.Empty(offset);
        var model = new GesDocumentModel(text, schemas, start);
        model.Document();
        if (model._place is not { } place) return GesCompletionList.Empty(offset);
        var items = new List<GesCompletion>();
        model.Collect(items, place, sign, end < source.Length && source[end] == ':', end < source.Length && source[end] == '(');
        return GesCompletionList.Of(start, end, items);
    }

    private static bool IsNameUnit(char c) => GesText.IsAsciiLower(c) || GesText.IsAsciiUpper(c) || GesText.IsAsciiDigit(c) || c == '_';

    private static bool IsClosed(string source, GesEditToken token) => token.End - token.Start > 1 && source[token.End - 1] == source[token.Start];

    private static bool InHandle(GesDocumentText text, int colon)
    {
        var index = GesEditTokens.At(text.Tokens, colon - 1);
        return index < text.Tokens.Count && text.Tokens[index].Kind == GesEditTokenKind.Handle;
    }

    private void Collect(List<GesCompletion> items, Place place, char sign, bool hasColon, bool hasArguments)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        switch (place.Kind)
        {
            case PlaceKind.Header:
                Add(":Schema", GesCompletionKind.Keyword, 0, null, ":Schema(:${1:Name})");
                Add(":Store", GesCompletionKind.Keyword, 0, null, ":Store(@${1:Name})");
                return;
            case PlaceKind.HeaderType:
                if (_isStore)
                    foreach (var (name, handle) in _schemas.Handles)
                    {
                        if (handle.Syntax.State.Length > 0) Add("@" + name, GesCompletionKind.Handle, 0, handle.Source.Syntax.Module);
                    }
                else
                    foreach (var (name, type) in _schemas.Types)
                        if (type.Syntax is { Kind: DeclarationKind.Schema, Abstract: false }) Add(":" + name, GesCompletionKind.Type, 0, type.Source.Syntax.Module);
                return;
            case PlaceKind.StoreItem:
                foreach (var type in place.Shapes) Add("@" + type.Name, GesCompletionKind.Handle, 0, null, $"@{type.Name} {{\n\t$0\n}}");
                Add("import", GesCompletionKind.Keyword, 1, null, "import '$0'");
                Add("module", GesCompletionKind.Keyword, 1, null, "module ${1:name} {\n\t$0\n}");
                return;
            case PlaceKind.Key: Keys(place.Shapes, place.Frame); return;
            case PlaceKind.BlockParts:
                Values(place.Elements, place.Frame, 0);
                Keys(place.Shapes, place.Frame, place.Elements.Count > 0 ? 1 : 0);
                return;
            case PlaceKind.Value:
                Values(place.Shapes, place.Frame, 0);
                return;
        }

        void Add(string label, GesCompletionKind kind, int rank, string? detail = null, string? snippet = null, string? insert = null)
        {
            if (sign != '\0' && label[0] != sign || !seen.Add(label)) return;
            items.Add(new GesCompletion(label, kind, insert ?? label, rank) { Detail = string.IsNullOrEmpty(detail) ? null : detail, Snippet = snippet });
        }

        void Keys(IReadOnlyList<GesShape> shapes, Frame? frame, int rank = 0)
        {
            foreach (var field in _schemas.MembersOf(shapes))
            {
                if (field.IsComputed || frame is not null && frame.Used.Contains(field.Name) && !IsCursorKey(field.Name)) continue;
                Add(field.Name + ":", GesCompletionKind.Field, field.IsOptional ? rank + 1 : rank, field.Detail, null, hasColon ? field.Name : field.Name + ": ");
            }

            foreach (var shape in shapes)
                if (shape.Kind == GesShapeKind.Map)
                    foreach (var tag in shape.Tags ?? []) Add(tag.Name + ":", GesCompletionKind.Field, 0, null, null, hasColon ? tag.Name : tag.Name + ": ");
        }

        bool IsCursorKey(string name) => _cursor + name.Length <= _text.Text.Length && string.CompareOrdinal(_text.Text, _cursor, name, 0, name.Length) == 0;

        void Values(IReadOnlyList<GesShape> shapes, Frame? frame, int rank)
        {
            foreach (var shape in shapes)
                switch (shape.Kind)
                {
                    case GesShapeKind.Boolean:
                        Add("false", GesCompletionKind.Keyword, rank);
                        Add("true", GesCompletionKind.Keyword, rank);
                        break;
                    case GesShapeKind.Tag:
                        foreach (var tag in shape.Tags ?? []) Add("#" + tag.Name, GesCompletionKind.Tag, rank, shape.Name.Length > 0 ? ":" + shape.Name : null);
                        break;
                    case GesShapeKind.Handle: Add("@" + shape.Name, GesCompletionKind.Handle, rank, null, null, "@" + shape.Name + ":"); break;
                    case GesShapeKind.Type when Part([shape], GesSchemaBlockPart.Word) is { } head:
                        foreach (var word in _schemas.ShapesOf(head))
                            foreach (var tag in word.Tags ?? []) Add(tag.Name, GesCompletionKind.Tag, rank, ":" + shape.Name);
                        break;
                    case GesShapeKind.Other when shape.Syntax is { Kind: GesSchemaTypeKind.Type } type: TypeValues(type, rank); break;
                    case GesShapeKind.Other when shape.Syntax is { Kind: GesSchemaTypeKind.HandlerSet }:
                        foreach (var (name, message) in _schemas.Messages)
                            if (message.Syntax.Kind == DeclarationKind.Messages && !GesSchemaText.IsShipped(message.Source)) Add(name, GesCompletionKind.Message, rank, message.Source.Syntax.Module);
                        break;
                    case GesShapeKind.Other when shape.Syntax is { Kind: GesSchemaTypeKind.Handler, Anchor: GesSchemaAnchorKind.Handler } handler:
                        if (ValueAt(frame, handler.AnchorName) is { } set && _schemas.Messages.TryGetValue(_text.Word(set), out var declaredSet))
                            foreach (var name in declaredSet.Syntax.Members)
                            {
                                var labels = new List<string>();
                                foreach (var argument in _schemas.ArgumentsOf(name)) labels.Add(argument.Name);
                                Add(name, GesCompletionKind.Message, rank, null, null, hasArguments ? name : $"{name}({string.Join(", ", labels)})");
                            }

                        break;
                }

            if (frame is null) return;
            if (AnchorField(shapes, GesSchemaAnchorKind.Argument) is { } source && HandlerAt(frame, source) is { } received)
                foreach (var label in Labels(received)) Add(_text.Word(label), GesCompletionKind.Label, rank, _text.Word(received));
            if (AnchorField(shapes, GesSchemaAnchorKind.Name) is not { } field) return;
            for (var current = frame; current is not null; current = current.Parent)
            {
                if (_schemas.MemberOf(current.Shapes, field) is null) continue;
                foreach (var declared in current.Names.TryGetValue(field, out var names) ? names : [])
                    if (declared.Name.Length > 0 && IsPlain(declared.Name)) Add(sign == '#' ? "#" + declared.Name : declared.Name, GesCompletionKind.Variable, rank, field);
                return;
            }
        }

        static bool IsPlain(string name)
        {
            foreach (var c in name)
                if (!IsNameUnit(c)) return false;
            return true;
        }

        void TypeValues(GesSchemaTypeSyntax type, int rank)
        {
            if (type.Bound is GesSchemaTypeBound.Any or GesSchemaTypeBound.Handle)
                foreach (var name in _schemas.Handles.Keys)
                    if (type.BoundName.Length == 0 || type.BoundName == name) Add("@" + name, GesCompletionKind.Handle, rank);
            foreach (var (name, declared) in _schemas.Types)
            {
                var fits = type.Bound switch
                {
                    GesSchemaTypeBound.Any => declared.Syntax.Kind is DeclarationKind.Schema or DeclarationKind.Projection or DeclarationKind.Union or DeclarationKind.TagSet,
                    GesSchemaTypeBound.Schema => declared.Syntax.Kind is DeclarationKind.Schema or DeclarationKind.Projection,
                    GesSchemaTypeBound.Named => declared.Syntax.Kind == DeclarationKind.Union,
                    _ => false
                };
                if (type.BoundName.Length > 0) fits &= name == type.BoundName || declared.Syntax.Kind == DeclarationKind.Projection && declared.Syntax.State == type.BoundName;
                if (fits && !declared.Syntax.Abstract) Add(":" + name, GesCompletionKind.Type, rank, declared.Source.Syntax.Module);
            }
        }
    }
}
