// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Syntax;

namespace GameEventScript.Editing;

// What a token means for the space around it and for the indentation.
internal enum GesLayoutKind : byte
{
    // A name, a literal or any other word. Between two of them a space stays, and none stays none.
    Word,
    // A word such as `if` or `and`, which has a space before a bracket.
    Keyword,
    // `else` of a script, which stands beside the brace of a block over several lines.
    Else,
    // `when`, `otherwise`, `and`, `or` and `|`, before which a line that is too long breaks.
    Joint,
    Operator,
    // A sign before its operand, without a space behind it.
    Prefix,
    Dot,
    // A sign such as `²` or the `~` of a handle, which belongs to the word before it.
    Suffix,
    Comma,
    Colon,
    Open,
    Close,
    OpenBrace,
    CloseBrace,
    Comment
}

// The rules for a token beside its kind.
[Flags]
internal enum GesLayoutFlags : byte
{
    None = 0,
    // A statement, declaration, field or entry starts here. A line that starts otherwise goes on with the one before it.
    Item = 1,
    // The head word of a block of a document, whose parts go on behind a comma.
    Head = 2,
    // The space before it stays as it is, also where a rule says otherwise.
    Keep = 4,
    // A long line may break inside this bracket, or before this joint.
    Breaks = 8,
    // A comma that also parts entries between braces, as in a document.
    Parts = 16,
    // `otherwise` of a choice or an operator such as `:select` behind what it works on. In a bracket it stands below the entry, not deeper.
    Arm = 32
}

// A token or comment of a source with the line breaks (at most two count) and the space that stand before it.
internal struct GesLayoutToken(GesLayoutKind kind, int start, int end, GesLayoutFlags flags, byte breaks, bool hasSpace)
{
    internal readonly int Start = start;
    internal readonly int End = end;
    internal GesLayoutKind Kind = kind;
    internal GesLayoutFlags Flags = flags;
    internal byte Breaks = breaks;
    internal readonly bool HasSpace = hasSpace;

    internal readonly bool Has(GesLayoutFlags flag) => (Flags & flag) != 0;
}

// The settings of a layout; without a maximum no line is broken.
internal sealed record GesLayoutOptions
{
    internal bool UsesTabs { get; init; }

    internal int IndentSize { get; init; } = 4;

    internal int TabWidth { get; init; } = 4;

    internal int? MaximumLineLength { get; init; }

    internal string LineEnd { get; init; } = "\n";

    internal bool EndsWithLineBreak { get; init; } = true;

    internal static GesLayoutOptions Of(GesSourceKind kind) => kind == GesSourceKind.Script ? new() : new() { IndentSize = 2, TabWidth = 2 };
}

// Lays the tokens of a source out anew (specs/Layout.md). It decides only about white space: what it writes between two tokens never
// depends on more than their kinds, what stood there, and the brackets around them.
internal sealed class GesLayout(string text, List<GesLayoutToken> tokens, GesLayoutOptions options, HashSet<int> refused)
{
    // An open bracket: the indentation of the line that closes it, of what it holds, and of the item it holds now.
    private struct Frame(bool isBrace, int close, int content)
    {
        internal readonly bool IsBrace = isBrace;
        internal readonly int Close = close;
        internal readonly int Content = content;
        internal int Item = close;
        // Whether the item holds the head of a block, so that a name behind a comma goes on with it.
        internal bool HasHead;
        // Whether the item starts with a name and its colon.
        internal bool HasLabel;
    }

    // A comment behind code, or one below it in its column.
    private struct Trailing(int token, int oldColumn, int oldEnd, int newEnd, int run, bool isBelow)
    {
        internal readonly int Token = token;
        internal int OldColumn = oldColumn;
        internal int OldEnd = oldEnd;
        internal readonly int NewEnd = newEnd;
        // The lines without an empty one between them.
        internal readonly int Run = run;
        internal readonly bool IsBelow = isBelow;
        internal int Column;
        internal bool IsGrouped;
    }

    private readonly List<Frame> _frames = [new Frame(true, 0, 0)];
    private readonly int[] _indents = new int[tokens.Count];
    private readonly List<Trailing> _trailing = [];
    // Where each token starts in the result, and the breaks this layout made with the token that stands for the decision.
    private readonly int[] _starts = new int[tokens.Count];
    private readonly SortedDictionary<int, int> _breaks = [];

    internal string Write()
    {
        Join();
        for (var first = 0; first < tokens.Count;)
        {
            var end = LineEnd(first);
            if (options.MaximumLineLength is { } maximum)
                while (IsTooLong(first, end, maximum) && Break(first, end)) end = LineEnd(first);
            Place(first, end);
            first = end;
        }

        Align();
        return Text();
    }

    // The token at a place of the result.
    internal int TokenAt(int offset)
    {
        var index = Array.BinarySearch(_starts, offset);
        return Math.Max(index < 0 ? ~index - 1 : index, 0);
    }

    // The decision of the last break before a token or at it, else of the first one; null without one.
    internal int? DecisionAt(int token)
    {
        int? decision = null;
        foreach (var made in _breaks)
            if (made.Key <= token || decision is null) decision = made.Value;
        return decision;
    }

    private int LineEnd(int first)
    {
        var end = first + 1;
        while (end < tokens.Count && tokens[end].Breaks == 0) end++;
        return end;
    }

    // Which line breaks go: those before the `{` of a block and before the `else` behind a block over several lines, and empty lines
    // at the start, behind an opening bracket and before a closing one.
    private void Join()
    {
        var opened = new List<int>();
        var lastClosedSpans = false;
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            var previous = index > 0 ? tokens[index - 1].Kind : GesLayoutKind.Comment;
            if (index == 0) token.Breaks = 0;
            else if (token.Breaks > 0 && (token.Kind == GesLayoutKind.OpenBrace && previous is not (GesLayoutKind.Comment or GesLayoutKind.OpenBrace or GesLayoutKind.CloseBrace or GesLayoutKind.Comma) ||
                token.Kind == GesLayoutKind.Else && previous == GesLayoutKind.CloseBrace && lastClosedSpans)) token.Breaks = 0;
            else if (token.Breaks == 2 && (previous is GesLayoutKind.Open or GesLayoutKind.OpenBrace || token.Kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace)) token.Breaks = 1;
            tokens[index] = token;
            if (token.Kind is GesLayoutKind.Open or GesLayoutKind.OpenBrace) opened.Add(index);
            else if (token.Kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace && opened.Count > 0)
            {
                lastClosedSpans = HasBreak(opened[^1] + 1, index + 1);
                opened.RemoveAt(opened.Count - 1);
            }
        }
    }

    private bool HasBreak(int start, int end)
    {
        for (; start < end; start++)
            if (tokens[start].Breaks > 0) return true;
        return false;
    }

    // Whether the line of some tokens is longer than allowed, without a comment behind it.
    private bool IsTooLong(int first, int end, int maximum)
    {
        if (tokens[first].Kind == GesLayoutKind.Comment) return false;
        var width = Indentation(first) * options.IndentSize;
        for (var index = first; index < end && tokens[index].Kind != GesLayoutKind.Comment; index++)
        {
            if (index > first && HasSpace(index)) width++;
            width = EndOf(width, tokens[index]);
            if (width > maximum) return true;
        }

        return false;
    }

    // Breaks a line behind the commas of the bracket it stands in, else at its widest outermost bracket with a comma, each entry on a line
    // of its own, else before its joints, else at any bracket. False where nothing can be broken.
    private bool Break(int first, int end) => BreakCommas(first, end) || BreakBracket(first, end, true) || BreakJoints(first, end) || BreakBracket(first, end, false);

    private bool BreakCommas(int first, int end)
    {
        var (found, depth) = (false, 0);
        for (var index = first; index + 1 < end; index++)
            if (tokens[index].Kind is GesLayoutKind.Open or GesLayoutKind.OpenBrace) depth++;
            else if (tokens[index].Kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace)
            {
                // Behind the bracket of the line stand the parts of another one.
                if (--depth < 0) break;
            }
            else if (tokens[index].Kind == GesLayoutKind.Comma && depth == 0 && (!_frames[^1].IsBrace || tokens[index].Has(GesLayoutFlags.Parts))) found |= SetBreak(index + 1, first);
        return found;
    }

    private bool BreakBracket(int first, int end, bool withComma)
    {
        var (open, close, start, depth, hasComma) = (-1, -1, -1, 0, false);
        for (var index = first; index < end; index++)
        {
            hasComma |= depth == 1 && tokens[index].Kind == GesLayoutKind.Comma;
            if (tokens[index].Kind is GesLayoutKind.Open or GesLayoutKind.OpenBrace)
            {
                if (depth++ == 0) (start, hasComma) = (index, false);
            }
            else if (tokens[index].Kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace && depth > 0 && --depth == 0 && tokens[start].Has(GesLayoutFlags.Breaks) && (hasComma || !withComma) &&
                index > start + 1 && !refused.Contains(start + 1) && (open < 0 || tokens[index].Start - tokens[start].Start > tokens[close].Start - tokens[open].Start)) (open, close) = (start, index);
        }

        if (open < 0) return false;
        var decision = open + 1;
        SetBreak(decision, decision);
        SetBreak(close, decision);
        depth = 0;
        for (var index = decision; index < close; index++)
            if (tokens[index].Kind is GesLayoutKind.Open or GesLayoutKind.OpenBrace) depth++;
            else if (tokens[index].Kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace) depth--;
            else if (tokens[index].Kind == GesLayoutKind.Comma && depth == 0 && index + 1 < close) SetBreak(index + 1, decision);
        return true;
    }

    private bool BreakJoints(int first, int end)
    {
        var (found, depth) = (false, 0);
        for (var index = first; index < end; index++)
        {
            if (index > first && depth == 0 && tokens[index].Kind == GesLayoutKind.Joint && tokens[index].Has(GesLayoutFlags.Breaks)) found |= SetBreak(index, index);
            if (tokens[index].Kind is GesLayoutKind.Open or GesLayoutKind.OpenBrace) depth++;
            else if (tokens[index].Kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace && depth > 0) depth--;
        }

        return found;
    }

    private bool SetBreak(int index, int decision)
    {
        var token = tokens[index];
        if (token.Kind == GesLayoutKind.Comment || token.Breaks > 0 || refused.Contains(decision)) return false;
        token.Breaks = 1;
        tokens[index] = token;
        _breaks[index] = decision;
        return true;
    }

    // The indentation of a line that starts with a token.
    private int Indentation(int index)
    {
        var token = tokens[index];
        var frame = _frames[^1];
        switch (token.Kind)
        {
            case GesLayoutKind.Comment:
                // That of what follows, but inside the bracket that a closing one ends.
                var next = index + 1;
                while (next < tokens.Count && tokens[next].Kind == GesLayoutKind.Comment) next++;
                return next == tokens.Count || tokens[next].Kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace ? frame.Content : Indentation(next);
            case GesLayoutKind.Close or GesLayoutKind.CloseBrace: return frame.Close;
            case GesLayoutKind.Else: return frame.Item;
            default: return StartsItem(index) ? frame.Content : token.Kind == GesLayoutKind.OpenBrace ? frame.Item : frame.Item + 1;
        }
    }

    private bool StartsItem(int index)
    {
        if (tokens[index].Has(GesLayoutFlags.Item) || index == 0 || tokens[index].Has(GesLayoutFlags.Arm) && !_frames[^1].IsBrace && !_frames[^1].HasLabel) return true;
        var previous = index - 1;
        while (previous >= 0 && tokens[previous].Kind == GesLayoutKind.Comment) previous--;
        if (previous < 0) return true;
        return tokens[previous].Kind switch
        {
            GesLayoutKind.Comma => (!_frames[^1].IsBrace || tokens[previous].Has(GesLayoutFlags.Parts)) && !_frames[^1].HasHead,
            GesLayoutKind.Open or GesLayoutKind.OpenBrace => true,
            _ => false
        };
    }

    // Gives a line its indentation and follows its brackets.
    private void Place(int first, int end)
    {
        var indentation = Indentation(first);
        _indents[first] = indentation;
        for (var index = first; index < end; index++)
        {
            var token = tokens[index];
            var frame = _frames[^1];
            if (token.Kind == GesLayoutKind.Comment)
            {
                if (index > first) AddTrailing(index, first, false);
                else if (_trailing.Count > 0 && _trailing[^1].Token == index - 1 && token.Breaks == 1 && OldColumn(token.Start) is var column && column == _trailing[^1].OldColumn &&
                    column > indentation * options.IndentSize) AddTrailing(index, first, true);
                continue;
            }

            if (token.Kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace)
            {
                if (_frames.Count > 1) _frames.RemoveAt(_frames.Count - 1);
                continue;
            }

            if (StartsItem(index))
            {
                if (index == first) frame.Item = indentation;
                frame.HasHead = false;
                frame.HasLabel = index + 1 < tokens.Count && tokens[index + 1].Kind == GesLayoutKind.Colon;
            }

            if (token.Has(GesLayoutFlags.Head)) frame.HasHead = true;
            _frames[^1] = frame;
            if (token.Kind == GesLayoutKind.Open) _frames.Add(new Frame(false, indentation, indentation + 1));
            else if (token.Kind == GesLayoutKind.OpenBrace) _frames.Add(new Frame(true, frame.Item, frame.Item + 1));
        }
    }

    private void AddTrailing(int index, int first, bool isBelow)
    {
        var run = _trailing.Count == 0 ? 0 : _trailing[^1].Run;
        if (_trailing.Count > 0)
            for (var token = _trailing[^1].Token + 1; token <= index; token++)
                if (tokens[token].Breaks == 2)
                {
                    run++;
                    break;
                }

        var width = 0;
        if (!isBelow)
        {
            width = _indents[first] * options.IndentSize;
            for (var token = first; token < index; token++)
            {
                if (token > first && HasSpace(token)) width++;
                width = EndOf(width, tokens[token]);
            }
        }

        _trailing.Add(new Trailing(index, OldColumn(tokens[index].Start), isBelow ? 0 : OldColumn(tokens[index - 1].End), width, run, isBelow));
    }

    // Comments in one column, with no empty line between them, keep one column, moved as far as the code before them grew. A comment that
    // misses their column by little joins them, and one that stands alone in a column of the source stays in it; any other one stands one
    // space behind its code. A move can bring a comment into a column, so this goes on until nothing moves.
    private void Align()
    {
        for (var round = 0; round < 8 && AlignOnce(); round++)
            for (var index = 0; index < _trailing.Count; index++)
            {
                var comment = _trailing[index];
                (comment.OldColumn, comment.OldEnd, comment.Column, comment.IsGrouped) = (comment.Column, comment.NewEnd, 0, false);
                _trailing[index] = comment;
            }
    }

    private bool AlignOnce()
    {
        // The columns of the source with the new ones.
        var columns = new Dictionary<int, int>();
        for (var (first, end) = (0, 0); first < _trailing.Count; first = end)
        {
            while (end < _trailing.Count && _trailing[end].Run == _trailing[first].Run) end++;
            for (var index = first; index < end; index++) AlignGroup(index, end, columns);
            for (var index = first; index < end; index++)
            {
                var single = _trailing[index];
                for (var other = first; other < end && single.Column == 0; other++)
                    if (_trailing[other].IsGrouped && single.NewEnd < _trailing[other].Column && Math.Abs(single.OldColumn - _trailing[other].OldColumn) <= 2) single.Column = _trailing[other].Column;
                _trailing[index] = single;
            }
        }

        var hasMoved = false;
        for (var index = 0; index < _trailing.Count; index++)
        {
            var single = _trailing[index];
            foreach (var distance in (ReadOnlySpan<int>)[0, -1, 1, -2, 2])
                if (single.Column == 0 && columns.TryGetValue(single.OldColumn + distance, out var column) && single.NewEnd < column) single.Column = column;
            if (single.Column == 0) single.Column = single.NewEnd + 1;
            hasMoved |= single.Column != single.OldColumn || single.NewEnd != single.OldEnd && !single.IsBelow;
            _trailing[index] = single;
        }

        return hasMoved;
    }

    // Gives all comments up to an end that stand in the column of one their new column, if they are several and not each one space apart.
    private void AlignGroup(int first, int end, Dictionary<int, int> columns)
    {
        if (_trailing[first].Column > 0) return;
        var (count, old, width, isApart) = (0, 0, 0, false);
        var column = _trailing[first].OldColumn;
        for (var index = first; index < end; index++)
        {
            var comment = _trailing[index];
            if (comment.OldColumn != column) continue;
            count++;
            if (comment.IsBelow) continue;
            old = Math.Max(old, comment.OldEnd);
            width = Math.Max(width, comment.NewEnd);
            isApart |= column > comment.OldEnd + 1;
        }

        if (count < 2 || !isApart && !HasBelow()) return;
        columns.TryAdd(column, width + Math.Max(column - old, 1));
        for (var index = first; index < end; index++)
        {
            var comment = _trailing[index];
            if (comment.OldColumn != column) continue;
            (comment.Column, comment.IsGrouped) = (width + Math.Max(column - old, 1), true);
            _trailing[index] = comment;
        }

        bool HasBelow()
        {
            for (var index = first; index < end; index++)
                if (_trailing[index].OldColumn == column && _trailing[index].IsBelow) return true;
            return false;
        }
    }

    private string Text()
    {
        var builder = new StringBuilder(text.Length + text.Length / 16);
        var trailing = 0;
        if (GesDocumentLines.Start(text) > 0) builder.Append(text[0]);
        var width = 0;
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (index > 0)
                for (var count = 0; count < token.Breaks; count++) builder.Append(options.LineEnd);
            var isTrailing = trailing < _trailing.Count && _trailing[trailing].Token == index;
            if (index == 0 || token.Breaks > 0)
            {
                width = isTrailing ? 0 : _indents[index] * options.IndentSize;
                if (isTrailing) { }
                else if (options.UsesTabs) builder.Append('\t', width / options.TabWidth).Append(' ', width % options.TabWidth);
                else builder.Append(' ', width);
            }

            if (isTrailing)
            {
                builder.Append(' ', _trailing[trailing].Column - width);
                trailing++;
            }
            else if (index > 0 && token.Breaks == 0 && HasSpace(index))
            {
                builder.Append(' ');
                width++;
            }

            _starts[index] = builder.Length;
            builder.Append(text, token.Start, token.End - token.Start);
            width = EndOf(width, token);
        }

        if (tokens.Count > 0 && options.EndsWithLineBreak) builder.Append(options.LineEnd);
        return builder.ToString();
    }

    // Whether a space stands before a token that follows another on its line.
    private bool HasSpace(int index)
    {
        var token = tokens[index];
        var (left, right) = (tokens[index - 1].Kind, token.Kind);
        if (token.Has(GesLayoutFlags.Keep) && left is not (GesLayoutKind.Open or GesLayoutKind.Comma) && right is not (GesLayoutKind.Close or GesLayoutKind.Comma)) return token.HasSpace;
        if (left == GesLayoutKind.Open || right is GesLayoutKind.Close or GesLayoutKind.Comma or GesLayoutKind.Colon) return false;
        if (left == GesLayoutKind.OpenBrace && right == GesLayoutKind.CloseBrace) return false;
        if (left is GesLayoutKind.Comma or GesLayoutKind.Colon or GesLayoutKind.OpenBrace || right is GesLayoutKind.CloseBrace or GesLayoutKind.Comment) return true;
        if (left is GesLayoutKind.Dot or GesLayoutKind.Prefix || right is GesLayoutKind.Dot or GesLayoutKind.Suffix) return false;
        if (right == GesLayoutKind.OpenBrace || left == GesLayoutKind.CloseBrace) return true;
        if (left is GesLayoutKind.Operator or GesLayoutKind.Joint or GesLayoutKind.Keyword or GesLayoutKind.Else || right is GesLayoutKind.Operator or GesLayoutKind.Joint) return true;
        // A word behind a bracket, and a type or an operator such as `:select` behind any other word.
        if (right is GesLayoutKind.Word or GesLayoutKind.Keyword && (left == GesLayoutKind.Close || text[token.Start] == ':')) return true;
        return token.HasSpace;
    }

    // The column behind a token that starts at a column; a text over several lines starts anew.
    private int EndOf(int column, GesLayoutToken token)
    {
        for (var index = token.Start; index < token.End; index++)
            if (text[index] is '\n' or '\r') column = 0;
            else if (!char.IsLowSurrogate(text[index])) column++;
        return column;
    }

    // The column of a place of the source, its tabs as wide as those of the result.
    private int OldColumn(int offset)
    {
        var start = GesEditTokens.LineStart(text, offset);
        if (start == 0) start = GesDocumentLines.Start(text);
        var column = 0;
        for (var index = start; index < offset; index++)
            if (text[index] == '\t') column += options.TabWidth - column % options.TabWidth;
            else if (!char.IsLowSurrogate(text[index])) column++;
        return column;
    }
}
