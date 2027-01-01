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

            if ((line || comma) && index >= _failure.Resume && open == 0 && braces.Count == 0 && IsEntry(index, kind))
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
                    if (c != closing || braces.Count > 0) break;
                    _position = index;
                    return true;
            }

            index++;
        }

        _position = _text.Length;
        _ended = true;
        return false;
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
            EntryKind.Taken => _position < _text.Length && GesText.IsAsciiLower(_text[_position]),
            EntryKind.Route => AtWord("client") || AtWord("server") || AtWord("party") || AtWord("trim"),
            EntryKind.OwnsLine => AtWord("as") || AtWord("attached"),
            EntryKind.Function => AtWord("function") || AtWord("predicate"),
            EntryKind.External => AtLabel() || AtConstructor(),
            _ => _position < _text.Length && (GesText.IsAsciiLetter(_text[_position]) || _text[_position] is ':' or '@')
        };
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
