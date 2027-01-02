// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using Code = GameEventScript.Syntax.GesDocumentDiagnostic;

namespace GameEventScript.Syntax;

// Reading on behind an error, so that all errors of a document are reported (specs/Documents.md#all-errors). Only the reading that
// asks for them takes this way; every other one ends at the first error and pays nothing for it.
internal sealed partial class GesDocumentReader
{
    // The errors found so far where all are asked for; null where the first one ends reading.
    private List<GesDocumentDiagnostic>? _errors;

    private HashSet<GesDocumentNode>? _broken;

    // Text in which a bracket lacks its partner, in order and apart. Nobody knows which entries belong where in it, so it has one
    // error, its first, and its entries tell nothing. Where the first is one of a value, which is wrong wherever it belongs, the
    // bracket is an error too.
    private List<Unbalanced> _unbalanced = null!;

    // Where reading goes on behind each opening bracket: behind its partner, or where the text it leaves open ends.
    private Dictionary<int, int> _ends = null!;

    // The closing brackets without a partner, which close nothing.
    private HashSet<int> _strays = null!;

    // Where the lines begin that do not begin in a text, while the brackets are matched.
    private List<int> _lines = null!;

    // The end of the line on which the last entry failed to read.
    private int _spoiltLine;

    private sealed class Unbalanced(int start, int end, int bracket)
    {
        internal int Start { get; } = start;

        internal int End { get; } = end;

        // The first bracket without a partner in it.
        internal int Bracket { get; } = bracket;

        internal bool IsReported { get; set; }
    }

    // Reads a document as `Read` does, with all its errors and error nodes in place of what could not be read.
    internal static GesDocumentSyntax ReadAll(string text, bool references = false, bool names = false, int maximumInputScalars = MaximumInputScalars, int maximumItems = MaximumItems)
    {
        if (IsTooLong(text, maximumInputScalars))
        {
            var limit = InputLimit(maximumInputScalars);
            return new GesDocumentSyntax(text, null, GesDocumentSchemaSyntax.None, "", limit) { Diagnostics = [limit] };
        }

        var reader = Recovering(text, references, names, maximumItems);
        var root = reader.ReadDocument(out var schema, out var schemaName);
        var errors = reader.Errors();
        return new GesDocumentSyntax(text, root, schema, schemaName, errors.Length > 0 ? errors[0] : null)
        {
            Diagnostics = errors,
            Broken = reader._broken,
            HasReadableHeader = reader._hasReadableHeader,
            HasNames = reader._hasNames,
            BlockHeads = reader._blockHeads.ToArray()
        };
    }

    // Reads a store file as `ReadStore` does, with all its errors and the items it could read.
    internal static GesStoreSyntax ReadStoreAll(string text, int maximumInputScalars = MaximumInputScalars, int maximumItems = MaximumItems)
    {
        var reader = Recovering(text, references: true, names: true, maximumItems);
        var items = new List<GesStoreItem>();
        var typeNames = new List<string>();
        reader.ReadStoreFile(items, typeNames, maximumInputScalars, out var isStore, out var headerOffset);
        var errors = reader.Errors();
        return new GesStoreSyntax(text, isStore, typeNames.ToArray(), headerOffset, items.ToArray(), errors.Length > 0 ? errors[0] : null)
        {
            Diagnostics = errors,
            Broken = reader._broken,
            HasReadableHeader = reader._hasReadableHeader,
            BlockHeads = reader._blockHeads.ToArray()
        };
    }

    private static GesDocumentReader Recovering(string text, bool references, bool names, int maximumItems)
    {
        var reader = new GesDocumentReader(text, references, names, maximumItems) { _errors = [], _unbalanced = [], _ends = [], _strays = [], _lines = [0] };
        reader.Balance();
        return reader;
    }

    // The errors by place. The one that ended reading, such as a limit, comes last of those at its place.
    private GesDocumentDiagnostic[] Errors()
    {
        if (_error is { } last) _errors!.Add(last);
        var errors = _errors!.ToArray();
        var order = new int[errors.Length];
        for (var index = 0; index < order.Length; index++) order[index] = index;
        Array.Sort(order, (left, right) => errors[left].Start != errors[right].Start ? errors[left].Start.CompareTo(errors[right].Start) : left.CompareTo(right));
        return Array.ConvertAll(order, index => errors[index]);
    }

    // Notes the error of an entry that began at `start` and goes on behind it: 1 when its container closes, 0 when another entry
    // follows, -1 where the first error ends reading and behind a limit. Behind a broken key the next line follows, behind anything
    // else what the entry's end separates. A `silent` error follows from another one.
    private int Recover(int start, bool key, char close, int open, bool silent = false)
    {
        if (_errors is null || _error is not { LimitName: null } error) return -1;
        _error = null;
        // A body without a head belongs to an entry before it on the line that could not be read.
        silent |= error.Start < _spoiltLine && IsAt(error, '{');
        if (!silent) Report(error);
        _spoiltLine = LineEnd(error.Start);
        if (error.Code == Code.UnclosedBracket && error.Start == open)
        {
            _position = _text.Length;
            return 1;
        }

        _position = EntryEnd(start, error.Start, key && error.Code != Code.DuplicateKey, close == '\0', part: false);
        while (true)
        {
            SkipWhitespace();
            if (_position == _text.Length)
            {
                if (close != '\0' && !silent) Report(Error(Code.UnclosedBracket, open));
                return 1;
            }

            var next = _text[_position];
            if (next == ',')
            {
                _position++;
                continue;
            }

            // A body behind a broken head belongs to it, as no entry begins with one.
            if (next == '{')
            {
                _position = _ends.TryGetValue(_position, out var end) ? end : _position + 1;
                continue;
            }

            if (close == '\0' || next is not (']' or ')' or '}') || _strays.Contains(_position)) return 0;
            // Another bracket closes a container around this one, whose own is missing.
            if (next == close) _position++;
            else if (!silent) Report(Error(Code.UnclosedBracket, open));
            return 1;
        }
    }

    // Notes the error of a part of a block that began at `start` and goes on behind it; false where that is not possible.
    private bool RecoverPart(int start)
    {
        if (_errors is null || _error is not { LimitName: null } error) return false;
        _error = null;
        Report(error);
        _position = EntryEnd(start, error.Start, key: false, root: false, part: true);
        return true;
    }

    private void Report(GesDocumentDiagnostic error)
    {
        if (UnbalancedAt(error.Start) is { } unbalanced)
        {
            if (unbalanced.IsReported) return;
            unbalanced.IsReported = true;
            if (error.Code is Code.UnquotedText or Code.InvalidLiteral or Code.UnknownUnit or Code.AmbiguousUnit or Code.UnknownType or Code.InvalidHandle)
                _errors!.Add(Error(_strays.Contains(unbalanced.Bracket) ? Code.UnexpectedToken : Code.UnclosedBracket, unbalanced.Bracket));
        }

        _errors!.Add(error);
    }

    // Where an entry with an error ends, at the error or behind it: at a comma unless its key is broken, at the end of a line or at a
    // bracket that closes its container, and a block's part also at the block's `{`. What stands in brackets belongs to it.
    private int EntryEnd(int start, int error, bool key, bool root, bool part)
    {
        var position = start;
        while (position < _text.Length)
        {
            var next = _text[position];
            if (OpensText(position))
            {
                position = TextEnd(position, out var closed);
                if (!closed) error = Math.Min(error, position);
                continue;
            }

            if (next == '/' && position + 1 < _text.Length && _text[position + 1] == '/')
            {
                position = LineEnd(position);
                continue;
            }

            if (next is '[' or '(' or '{')
            {
                if (part && next == '{' && position >= error) return position;
                position = _ends.TryGetValue(position, out var end) ? end : position + 1;
                continue;
            }

            if (next is ']' or ')' or '}')
            {
                if (!root && !_strays.Contains(position)) return position;
            }
            else if (position >= error && (next is '\n' or '\r' || next == ',' && !key))
            {
                return position;
            }

            position++;
        }

        return position;
    }

    private int LineEnd(int position)
    {
        while (position < _text.Length && _text[position] is not ('\n' or '\r')) position++;
        return position;
    }

    // Whether a quoted text begins: a quote behind a letter or digit is an apostrophe or the end of a text whose quote is missing.
    private bool OpensText(int position) => _text[position] is '\'' or '"' && (position == 0 || !IsNameCharacter(_text[position - 1]));

    // The end of the quoted text at `position`. One without a second quote ends with its line, and so does one behind which no value
    // could end, over several lines or with an odd number of quotes, because its second quote is the first one of a later text.
    private int TextEnd(int position, out bool closed)
    {
        var quote = _text[position];
        var end = position + 1;
        var line = -1;
        closed = false;
        while (end < _text.Length && !closed)
        {
            var next = _text[end++];
            if (line < 0 && next is '\n' or '\r') line = end - 1;
            if (next != quote) continue;
            if (end < _text.Length && _text[end] == quote) end++;
            else closed = true;
        }

        if (closed && (end == _text.Length || _text[end] is ' ' or '\t' or '\n' or '\r' or ',' or ']' or ')' or '}' or '{' or ':' or '/' or '~' || line < 0 && !IsOpenLine(end, quote))) return end;
        closed = false;
        return line < 0 ? LineEnd(end) : line;
    }

    // Whether the rest of the line has an odd number of quotes.
    private bool IsOpenLine(int position, char quote)
    {
        var open = false;
        for (; position < _text.Length && _text[position] is not ('\n' or '\r'); position++)
            if (_text[position] == quote) open = !open;
        return open;
    }

    // Reads the quoted text at the position; null for one without an end.
    private string? ReadText() => _errors is not null && !IsClosed(_position) ? null : GesTextLiteralReader.Read(_text, ref _position);

    private bool IsClosed(int position)
    {
        TextEnd(position, out var closed);
        return closed;
    }

    // Finds the partner of every bracket outside texts and comments, and the text in which one lacks its partner.
    private void Balance()
    {
        // Each open bracket with the closing one it waits for and the place behind it or behind the last one too many in it.
        var open = new List<(int Position, char Close, int From)>();
        var outside = 0;
        var position = 0;
        while (position < _text.Length)
        {
            var next = _text[position];
            if (OpensText(position)) position = TextEnd(position, out _);
            else if (IsComment(position)) position = LineEnd(position);
            else
            {
                if (next is '[' or '(' or '{') open.Add((position, next == '[' ? ']' : next == '(' ? ')' : '}', position + 1));
                else if (next is ']' or ')' or '}') Close(next);
                else if (next is '\n' or '\r') _lines.Add(position + 1);
                position++;
            }
        }

        foreach (var left in open) _ends[left.Position] = _text.Length;
        if (open.Count > 0) Add(open[0].Position, _text.Length, open[0].Position);

        void Close(char bracket)
        {
            var partner = open.Count - 1;
            while (partner >= 0 && open[partner].Close != bracket) partner--;
            if (partner < 0)
            {
                _strays.Add(position);
                Add(Math.Max(BlockStart(position), open.Count > 0 ? open[open.Count - 1].From : outside), StrayEnd(position), position);
                if (open.Count > 0) open[open.Count - 1] = open[open.Count - 1] with { From = position + 1 };
                else outside = position + 1;
                return;
            }

            if (partner < open.Count - 1) Add(open[partner + 1].Position, position, open[partner + 1].Position);
            for (var index = partner + 1; index < open.Count; index++) _ends[open[index].Position] = position;
            _ends[open[partner].Position] = position + 1;
            open.RemoveRange(partner, open.Count - partner);
        }

        // Their brackets come in order, so a new one takes in the last ones it reaches.
        void Add(int start, int end, int bracket)
        {
            while (_unbalanced.Count > 0 && _unbalanced[_unbalanced.Count - 1].End + 1 >= start)
            {
                start = Math.Min(start, _unbalanced[_unbalanced.Count - 1].Start);
                bracket = Math.Min(bracket, _unbalanced[_unbalanced.Count - 1].Bracket);
                end = Math.Max(end, _unbalanced[_unbalanced.Count - 1].End);
                _unbalanced.RemoveAt(_unbalanced.Count - 1);
            }

            _unbalanced.Add(new Unbalanced(start, end, bracket));
        }
    }

    private bool IsComment(int position) => _text[position] == '/' && position + 1 < _text.Length && _text[position + 1] == '/';

    // Where the text ends that a closing bracket too many spoils: behind a value right behind it that lost its beginning, whose parts commas
    // may connect with it, at the end of the line or before the bracket that closes what stands around it.
    private int StrayEnd(int bracket)
    {
        var position = bracket + 1;
        if (position == _text.Length || _text[position] is ' ' or '\t' or ',' or ']' or ')' or '}') return bracket;
        var depth = 0;
        while (position < _text.Length && _text[position] is not ('\n' or '\r') && !IsComment(position))
        {
            if (OpensText(position))
            {
                position = TextEnd(position, out _);
                continue;
            }

            if (_text[position] is '[' or '(' or '{') depth++;
            else if (_text[position] is ']' or ')' or '}' && --depth < 0) break;
            position++;
        }

        return position - 1;
    }

    // The last unbalanced text that begins at the position or before it, or null.
    private Unbalanced? UnbalancedBefore(int position)
    {
        int low = 0, high = _unbalanced.Count;
        while (low < high)
        {
            var middle = (low + high) >>> 1;
            if (_unbalanced[middle].Start <= position) low = middle + 1;
            else high = middle;
        }

        return low == 0 ? null : _unbalanced[low - 1];
    }

    private Unbalanced? UnbalancedAt(int position) => UnbalancedBefore(position) is { } last && position <= last.End ? last : null;

    // Whether an item that was read stands in unbalanced text or is a block with such text, whose word may be a key.
    private bool IsSpoilt(GesDocumentNode item, int start)
        => UnbalancedAt(start) is not null || item.Kind == GesDocumentNodeKind.Block && UnbalancedBefore(_position) is { } last && last.End >= start;

    // Whether an item tells nothing of the List it stands in: an error node, or a block with an error that may be an entry of a Map,
    // as its word has a value and no colon.
    private bool IsSpoilt(GesDocumentNode item)
        => item.Kind == GesDocumentNodeKind.Error || item is { Kind: GesDocumentNodeKind.Block, Positional: not null, Body: null } && item.HoldsErrors(_broken);

    // Whether the error is a comma behind a separator, which leaves the entry before it as it is.
    private bool AtExtraComma => _error is { } error && IsAt(error, ',');

    private bool IsAt(GesDocumentDiagnostic error, char token) => error.Code == Code.UnexpectedToken && error.Start < _text.Length && _text[error.Start] == token;

    // Puts an error node in the place of the last value.
    private static void Spoil(List<GesDocumentNode> values) => values[values.Count - 1] = GesDocumentNode.Error(values[values.Count - 1].Start);

    // What is left of an entry of a Map that gave something and has an error: its key, or nothing in unbalanced text, where it may
    // belong to another Map.
    private void Spoil(in MapEntries entries, int count, int start)
    {
        if (entries.Values.Count <= count) return;
        if (UnbalancedAt(start) is not null) entries.DropLast();
        else Spoil(entries.Values);
    }

    // The same for an entry without an error, which unbalanced text spoils all the same.
    private void Settle(in MapEntries entries, int count, int start)
    {
        if (entries.Values.Count > count && IsSpoilt(entries.Values[count], start)) Spoil(in entries, count, start);
    }

    // A body without a head may belong to any entry on its line, which then tell nothing.
    private void SpoilLine(in MapEntries entries)
    {
        if (_error is not { } error || !IsAt(error, '{')) return;
        var line = LineStart(error.Start);
        while (entries.Values.Count > 0 && entries.OffsetAt(entries.Values.Count - 1) >= line) entries.DropLast();
    }

    private int LineStart(int position) => position == 0 ? 0 : _text.LastIndexOfAny(['\n', '\r'], position - 1) + 1;

    // Where the text may begin in which the partner of a closing bracket is missing: at the nearest line that its own may belong to
    // by the indentation, its own only where nothing is indented and no closing bracket begins it.
    private int BlockStart(int bracket)
    {
        var number = _lines.Count - 1;
        var line = _lines[number];
        var own = Indentation(line);
        var leads = _text[line + own] is ']' or ')' or '}';
        if (own == 0 && !leads) return line;
        while (number > 0)
        {
            line = _lines[--number];
            var indentation = Indentation(line);
            if (indentation < own || leads && indentation == own) break;
        }

        return line;
    }

    // How far a line is indented; an empty one as far as nothing is.
    private int Indentation(int line)
    {
        var position = line;
        while (position < _text.Length && _text[position] is ' ' or '\t') position++;
        return position == _text.Length || _text[position] is '\n' or '\r' ? int.MaxValue : position - line;
    }

    // A container from `open` to the position, which may lack entries when one of them failed to read or its text is unbalanced.
    private GesDocumentNode Contained(GesDocumentNode node, int open, bool broken)
        => _errors is null ? node : Marked(node, open, broken);

    private GesDocumentNode Marked(GesDocumentNode node, int open, bool broken)
    {
        if (broken || UnbalancedBefore(_position) is { } last && last.End >= open) (_broken ??= []).Add(node);
        return node;
    }

    // Whether an entry begins like one of a Map: one word, quoted text or handle that a colon follows on its line.
    private bool IsKeyed(int position)
    {
        if (position == _text.Length) return false;
        if (OpensText(position)) position = TextEnd(position, out _);
        else if (_text[position] == '@' && GesHandleLiteral.Read(_text, position, out _, out _) is var handle && handle > position) position = handle;
        else
        {
            var start = position;
            while (position < _text.Length && !IsWhitespace(_text[position]) && _text[position] is not (',' or ':' or '[' or ']' or '(' or ')' or '{' or '}')) position++;
            if (position == start) return false;
        }

        while (position < _text.Length && _text[position] is ' ' or '\t') position++;
        return position < _text.Length && _text[position] == ':';
    }
}
