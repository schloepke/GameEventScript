// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Syntax;

// How reading goes on after a syntax error (specs/Schemas.md#reading-on-after-a-syntax-error): with the next entry of the list the error is in,
// else with the next line that begins like a declaration. Nothing here runs before reading has failed, so no valid source is read differently.
internal sealed partial class GesSchemaSourceReader
{
    // What an entry of a list begins with.
    private enum EntryKind : byte
    {
        // A field, `let` or `with :Name` of a schema or extend block.
        Field,
        // `name:` or `_ name:` of a message or message set.
        Argument,
        // The name of a message in a message set.
        Member,
        // The name of a taken field of a projection.
        Taken,
        // `client`, `server`, `party` or `trim` of a network.
        Route,
        // `as` or `attached` of an owns block.
        OwnsLine,
        // `function` or `predicate` of an extension.
        Function,
        // A field or `constructor (` of an external type.
        External,
        // An import of a set of imports.
        Import
    }

    // The findings by offset, then code; of several with the same offset and code the first stays. Null without one.
    private List<(int Offset, int End, string Code, string Message)>? _findings;

    // Whether a declaration or the end of the text ended the list being read without its bracket, so that nothing else of its declaration follows.
    private bool _ended;

    // The broken entries of the declaration being read, each from its start to where reading went on; null without one.
    private List<(int Start, int End)>? _skipped;

    // From where to where the last look of IsInside went.
    private (int Start, int End) _line = (0, -1);

    // How many parentheses and brackets were open before each open brace, while the reader looks for the next entry.
    private Stack<int>? _braces;

    private void Report(int offset, string code, string message) => Report(offset, GesSchemaPlaces.TokenEnd(_text, offset), code, message);

    private void Report(int offset, int end, string code, string message)
    {
        _findings ??= [];
        // A finding mostly stands behind all others; the few that name the start of what they judge go a short way back.
        var index = _findings.Count;
        while (index > 0 && (_findings[index - 1].Offset > offset || _findings[index - 1].Offset == offset && GesText.CompareScalarOrdinal(_findings[index - 1].Code, code) > 0)) index--;
        if (index == 0 || _findings[index - 1].Offset != offset || _findings[index - 1].Code != code) _findings.Insert(index, (offset, end, code, message));
    }

    // The findings with their places, found in one walk through the text.
    private GesSchemaDiagnostic[] Diagnostics()
    {
        if (_findings is null) return [];
        var diagnostics = new GesSchemaDiagnostic[_findings.Count];
        var place = (Index: GesDocumentLines.Start(_text), Line: 1, Column: 1);
        for (var index = 0; index < diagnostics.Length; index++)
        {
            var (offset, endOffset, code, message) = _findings[index];
            GesDocumentLines.Walk(_text, offset, ref place.Index, ref place.Line, ref place.Column);
            var end = place;
            GesDocumentLines.Walk(_text, endOffset, ref end.Index, ref end.Line, ref end.Column);
            diagnostics[index] = new GesSchemaDiagnostic(code, offset, endOffset, (place.Line, place.Column), (end.Line, end.Column), message);
        }

        return diagnostics;
    }

    // Notes why the entry that begins at `start` was not read, and goes to the next entry of its list or to the closing bracket. False when a
    // declaration or the end of the text comes first and ends the list, where the reader then stands.
    private bool NextEntry(int start, char closing, EntryKind kind)
    {
        if (_entryBefore >= 0 && kind != EntryKind.OwnsLine && MayGoOn(start, closing, kind)) (_skipped ??= []).Add((_entryBefore, start));
        var found = FindEntry(start, closing, kind);
        (_skipped ??= []).Add((start, _position));
        return found;
    }

    // Whether what stands at `start` may belong to the entry in front of it: a line that begins like no entry, a sign behind a comma, or what
    // stands in parentheses that it has not opened.
    private bool MayGoOn(int start, char closing, EntryKind kind)
    {
        if (!IsEntry(start, kind) && (AtLineStart(start) || start < _text.Length && !GesText.IsAsciiLetter(_text[start]))) return true;
        return closing == '}' && !AtLineStart(start) && IsInside(start);
    }

    // Where the next entry of a list begins, which is here.
    private int NextStart()
    {
        _entryBefore = _entry;
        return _entry = _position;
    }

    private bool FindEntry(int start, char closing, EntryKind kind)
    {
        _failed = false;
        _typeNesting = 0;
        if (AtLineStart(start) && IsDeclaration(start))
        {
            // The bracket in front of this declaration is missing.
            Report(start, Code.Syntax, "Expected '" + closing + "'.");
            _position = start;
            _ended = true;
            return false;
        }

        Report(_failure.Offset, _failure.Code, _failure.Message);
        var braces = _braces ??= new Stack<int>();
        braces.Clear();
        var open = 0;
        var line = false;
        var comma = false;
        for (var index = start; index < _text.Length;)
        {
            var c = _text[index];
            if (c is ' ' or '\t')
            {
                index++;
                continue;
            }

            if (c is '\r' or '\n')
            {
                line = true;
                index++;
                continue;
            }

            if (c == '/' && index + 1 < _text.Length && _text[index + 1] == '/')
            {
                index = LineEnd(index);
                continue;
            }

            if (line && IsDeclaration(index))
            {
                _position = index;
                _ended = true;
                return false;
            }

            if ((line || comma && (closing == ')' || !IsInside(index))) && index >= _failure.Resume && open == 0 && braces.Count == 0 && IsEntry(index, kind))
            {
                _position = index;
                return true;
            }

            line = comma = false;
            switch (c)
            {
                case '"' or '\'':
                    index = GesSchemaHighlighting.TextEnd(_text, index);
                    continue;
                case ',':
                    comma = true;
                    break;
                case '(' or '[':
                    open++;
                    break;
                case '{':
                    braces.Push(open);
                    open = 0;
                    break;
                // It closes everything that was opened behind its brace.
                case '}' when braces.Count > 0:
                    open = braces.Pop();
                    break;
                case ')' or ']' when open > 0:
                    open--;
                    break;
                default:
                    if (c != closing || braces.Count > 0 || c == '}' && IsSurplus(index)) break;
                    _position = index;
                    return true;
            }

            index++;
        }

        _position = _text.Length;
        _ended = true;
        return false;
    }

    // Whether what follows a comma at `index` stands in parentheses or brackets whose opening one is missing, because one of them closes on the
    // same line without being opened: then `y:` is no field but a part of `:Point(x: 0m, y: 0m)`.
    private bool IsInside(int index)
    {
        // One look serves every entry up to the place where it ended.
        if (index < _line.Start || index > _line.End)
        {
            var open = 0;
            var end = index;
            for (; end < _text.Length && _text[end] is not ('\r' or '\n'); end++)
            {
                var c = _text[end];
                if (c is '(' or '[') open++;
                else if (c is ')' or ']' && --open < 0) break;
                else if (c == '/' && end + 1 < _text.Length && _text[end + 1] == '/') end = LineEnd(end) - 1;
                else if (c is '"' or '\'') end = GesSchemaHighlighting.TextEnd(_text, end) - 1;
            }

            _line = (index, end);
        }

        return _line.End < _text.Length && _text[_line.End] is ')' or ']';
    }

    // Whether the brace at `index` is one too many: reading failed at it or right in front of it, and what follows a closing one
    // on its line is a comma, another one or a declaration.
    private bool IsSurplus(int index)
    {
        for (var before = Math.Min(_failure.Offset, index); before < index; before++)
            if (_text[before] is ' ' or '\t' or '\r' or '\n') return false;
        for (index++; index < _text.Length && _text[index] is ' ' or '\t';) index++;
        return index < _text.Length && _text[index] is not ('\r' or '\n' or ',' or '}' or '/') && !IsDeclaration(index);
    }

    // Notes why the declaration that begins at `start` was not read, and goes to the next line that begins like one.
    private void NextDeclaration(int start)
    {
        _failed = false;
        _typeNesting = 0;
        _inInterface = false;
        Report(_failure.Offset, _failure.Offset == start && _nameEnd >= 0 ? _nameEnd : GesSchemaPlaces.TokenEnd(_text, _failure.Offset), _failure.Code, _failure.Message);
        var index = _failure.Offset > start && AtLineStart(_failure.Offset) ? _failure.Offset : LineEnd(Math.Max(_failure.Offset, start));
        while (index < _text.Length)
        {
            while (index < _text.Length && _text[index] is ' ' or '\t' or '\r' or '\n') index++;
            if (IsDeclaration(index)) break;
            index = LineEnd(index);
        }

        _position = index;
    }

    // What is known of a declaration that was not read: its kind and name, if its head got so far, and its text.
    private GesSchemaDeclarationSyntax Broken(GesSchemaDeclarationSyntax read, int start)
    {
        var kind = KindOf(_keyword);
        // `schema :Name with` has lost its `extend`, and declares nothing.
        if (kind == GesSchemaDeclarationKind.Schema && _nameEnd >= 0 && IsWordAt(_nameEnd, "with")) kind = GesSchemaDeclarationKind.Extend;
        return new GesSchemaDeclarationSyntax { Kind = kind, Name = _name, NameEnd = _nameEnd, Offset = start, Shared = read.Shared, IsBroken = true, Skipped = [(start, _position)] };
    }

    private static GesSchemaDeclarationKind KindOf(string keyword) => keyword switch
    {
        "constant" => GesSchemaDeclarationKind.Constant,
        "parameter" => GesSchemaDeclarationKind.Parameter,
        "schema" => GesSchemaDeclarationKind.Schema,
        "message" => GesSchemaDeclarationKind.Message,
        "messages" => GesSchemaDeclarationKind.Messages,
        "tags" => GesSchemaDeclarationKind.TagSet,
        "type" => GesSchemaDeclarationKind.Union,
        "network" => GesSchemaDeclarationKind.Network,
        "handle" => GesSchemaDeclarationKind.Handle,
        "projection" => GesSchemaDeclarationKind.Projection,
        "extension" => GesSchemaDeclarationKind.Extension,
        "external" => GesSchemaDeclarationKind.External,
        "extend" => GesSchemaDeclarationKind.Extend,
        "imports" => GesSchemaDeclarationKind.Imports,
        _ => GesSchemaDeclarationKind.None
    };

    // Whether text at `start` that is no declaration may belong to the declaration in front of it, as behind a bracket too many. What follows a
    // constant or parameter on a line of its own is rather a declaration with a misspelled keyword.
    private bool MayContinue(GesSchemaDeclarationSyntax declaration, int start)
        => !IsDeclaration(start) && (declaration.Kind is not (GesSchemaDeclarationKind.Constant or GesSchemaDeclarationKind.Parameter) || !GesText.IsAsciiLower(_text[start]) || !AtLineStart(start));

    private int LineEnd(int index)
    {
        while (index < _text.Length && _text[index] is not ('\r' or '\n')) index++;
        return index;
    }

    // Whether only spaces stand between the start of a line and `index`.
    private bool AtLineStart(int index)
    {
        while (index > 0 && _text[index - 1] is ' ' or '\t') index--;
        return index <= GesDocumentLines.Start(_text) || _text[index - 1] is '\r' or '\n';
    }

    // Whether what stands at `index` begins an entry of such a list.
    private bool IsEntry(int index, EntryKind kind)
    {
        var start = _position;
        _position = index;
        var found = kind switch
        {
            EntryKind.Field => AtLabel() || AtWithType() || AtLet(),
            EntryKind.Argument => AtLabel() || AtUnlabeled(),
            EntryKind.Member => _position < _text.Length && GesText.IsAsciiUpper(_text[_position]),
            EntryKind.Taken => AtTaken(),
            EntryKind.Route => AtWord("client") || AtWord("server") || AtWord("trim") || SkipWord("party") && _position < _text.Length && _text[_position] != '.',
            EntryKind.OwnsLine => AtWord("as") || AtWord("attached"),
            EntryKind.Function => AtWord("function") || AtWord("predicate"),
            EntryKind.External => AtLabel() || AtConstructor(),
            _ => _position < _text.Length && (GesText.IsAsciiLetter(_text[_position]) || _text[_position] is ':' or '@')
        };
        _position = start;
        return found;
    }

    // Whether the word stands at `index`, behind any spaces.
    private bool IsWordAt(int index, string word)
    {
        var start = _position;
        _position = index;
        SkipSpaces();
        var found = AtWord(word);
        _position = start;
        return found;
    }

    // `name:`
    private bool AtLabel()
    {
        var start = _position;
        var found = SkipName(upper: false) && ColonFollows(0);
        _position = start;
        return found;
    }

    // `name` or `name: path`, and nothing else on the line but another one.
    private bool AtTaken()
    {
        var start = _position;
        var found = SkipName(upper: false);
        SkipSpaces();
        found &= _position >= _text.Length || _text[_position] is ':' or ',' or '}' or '\r' or '\n' or '/';
        _position = start;
        return found;
    }

    // `_ name:`
    private bool AtUnlabeled()
    {
        if (!Consume('_')) return false;
        SkipSpaces();
        return AtLabel();
    }

    // `let name be`
    private bool AtLet()
    {
        if (!SkipWord("let")) return false;
        if (!SkipName(upper: false)) return false;
        SkipSpaces();
        return AtWord("be");
    }

    // `with :Name`
    private bool AtWithType() => SkipWord("with") && Consume(':') && SkipName(upper: true);

    // Whether what stands at `index` begins a declaration: its role words, its keyword and what must follow it. The keyword alone does not
    // tell, because a field may be named `message` or `type`.
    private bool IsDeclaration(int index)
    {
        if (index >= _text.Length || !GesText.IsAsciiLower(_text[index])) return false;
        var start = _position;
        _position = index;
        var found = AtDeclaration();
        _position = start;
        return found;
    }

    private bool AtDeclaration()
    {
        while (true)
        {
            if (SkipWord("shared") || SkipWord("open") || SkipWord("abstract")) continue;
            if (!SkipWord("wire") && !SkipWord("model") && !SkipWord("packed")) break;
            if (!Consume('(')) continue;
            SkipSpaces();
            while (_position < _text.Length && IsNameCharacter(_text[_position])) _position++;
            SkipSpaces();
            if (!Consume(')')) return false;
            SkipSpaces();
        }

        if (SkipWord("schema") || SkipWord("tags") || SkipWord("type") || SkipWord("network") || SkipWord("external")) return NamesType("as");
        if (SkipWord("projection")) return NamesType("of");
        if (SkipWord("extend")) return SkipWord("schema") && NamesType("with");
        if (SkipWord("handle")) return Consume('@') && SkipName(upper: true);
        if (SkipWord("imports")) return SkipName(upper: true);
        if (SkipWord("parameter")) return AtLabel();
        if (SkipWord("constant"))
        {
            if (!Consume('$') || !SkipName(upper: false)) return false;
            SkipSpaces();
            return AtWord("be");
        }

        if (SkipWord("extension")) return Consume(':') && SkipName(upper: false) && !ColonFollows(0);
        var set = SkipWord("messages");
        if (!set && !SkipWord("message") || !SkipName(upper: true)) return false;
        SkipSpaces();
        return _position < _text.Length && _text[_position] == '(' || set && AtWord("as");

        bool NamesType(string word)
        {
            if (!Consume(':') || !SkipName(upper: true)) return false;
            SkipSpaces();
            return AtWord(word);
        }
    }

    // Skips the word and the spaces behind it.
    private bool SkipWord(string word)
    {
        if (!AtWord(word)) return false;
        _position += word.Length;
        SkipSpaces();
        return true;
    }

    // Skips a name that begins with such a letter.
    private bool SkipName(bool upper)
    {
        if (_position >= _text.Length || !(upper ? GesText.IsAsciiUpper(_text[_position]) : GesText.IsAsciiLower(_text[_position]))) return false;
        while (_position < _text.Length && IsNameCharacter(_text[_position])) _position++;
        if (upper) _position = GesText.UpperNameEnd(_text, _position);
        return true;
    }
}

/// <summary>Finds where a place in a schema source ends.</summary>
internal static class GesSchemaPlaces
{
    // The names and signs of a text without comments, also those in quotes, of which one may be missing, as the words of a script: a name after `:`, `@` or `$` with its sign.
    internal static List<GesToken> Tokens(string text, int start, int end)
    {
        var tokens = new List<GesToken>();
        for (var index = start; index < end;)
        {
            var c = text[index];
            if (c == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                while (index < end && text[index] is not ('\r' or '\n')) index++;
                continue;
            }

            var next = TokenEnd(text, index);
            if (next == index || c is '"' or '\'')
            {
                index++;
                continue;
            }

            var first = index;
            // `_ name` is an argument without a label.
            if (c == '_') while (first < next - 1 && text[first] is '_' or ' ' or '\t') first++;
            var name = c is ':' or '@' or '$' ? index + 1 : first;
            var upper = name < next && GesText.IsAsciiUpper(text[name]);
            var kind = name == next || !GesText.IsAsciiLetter(text[name]) ? GesTokenKind.Illegal
                : c == ':' ? upper ? GesTokenKind.TypeName : GesTokenKind.Selector
                : c == '@' ? upper ? GesTokenKind.HandleTypeName : GesTokenKind.Illegal
                : c == '$' ? upper ? GesTokenKind.Illegal : GesTokenKind.ConstantReference
                : upper ? GesTokenKind.Message : GesTokenKind.Identifier;
            tokens.Add(new GesToken(kind, text.Substring(first, next - first), 0, 0, 0, 0, first, first, next));
            index = next;
        }

        return tokens;
    }

    // The end of the token that starts at `offset`: a name with its `:`, `@`, `$`, `#` or `_`, a number, a quoted text or a symbol. A place where no
    // token starts, such as a space, the end of a line or of the text, has no length.
    internal static int TokenEnd(string text, int offset)
    {
        if (offset >= text.Length) return text.Length;
        var c = text[offset];
        if (c is ' ' or '\t' or '\r' or '\n') return offset;
        var next = offset + 1 < text.Length ? text[offset + 1] : '\0';
        if (c == '_')
        {
            var name = offset + 1;
            while (name < text.Length && text[name] is ' ' or '\t') name++;
            return name < text.Length && GesText.IsAsciiLetter(text[name]) ? NameEnd(text, name) : offset + 1;
        }

        if (c == '/' && next == '/') return offset;
        if (c is '"' or '\'') return GesSchemaHighlighting.TextEnd(text, offset);
        if (c is >= '0' and <= '9' || c == '-' && next is >= '0' and <= '9') return NumberEnd(text, offset + 1);
        if (GesText.IsAsciiLetter(c)) return NameEnd(text, offset);
        if (c is ':' or '@' or '$' or '#' && GesText.IsAsciiLetter(next)) return NameEnd(text, offset + 1);
        if (c == '<' && next is '=' or '>' || c == '>' && next == '=' || c == '-' && next == '>' || char.IsHighSurrogate(c) && char.IsLowSurrogate(next)) return offset + 2;
        return offset + 1;
    }

    private static int NameEnd(string text, int offset)
    {
        var end = offset;
        while (end < text.Length && (GesText.IsAsciiLetter(text[end]) || text[end] is >= '0' and <= '9')) end++;
        return GesText.IsAsciiUpper(text[offset]) ? GesText.UpperNameEnd(text, end) : end;
    }

    private static int NumberEnd(string text, int offset)
    {
        var end = offset;
        while (end < text.Length && (GesText.IsAsciiLetter(text[end]) || text[end] is >= '0' and <= '9' or '_' or '%'
            || text[end] == '.' && end + 1 < text.Length && text[end + 1] is >= '0' and <= '9')) end++;
        return end;
    }
}
