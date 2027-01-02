// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Editing;

// The lines of a text for the two ways to name a place: findings count lines and Unicode scalars from 1 and do not count a leading
// byte order mark, the protocol counts lines and UTF-16 units from 0. A line ends at CR, LF or CRLF in both.
internal sealed class GesTextLines
{
    private readonly List<int> _starts = [0];

    internal GesTextLines(string text)
    {
        Text = text;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
            if (text[index] is '\r' or '\n') _starts.Add(index + 1);
        }
    }

    internal string Text { get; }

    // The offset of a place of the protocol; a character behind the end of its line is that end, a line behind the text the text's end.
    internal int Offset(int line, int character)
    {
        if (line < 0) return 0;
        if (line >= _starts.Count) return Text.Length;
        return (int)Math.Min(_starts[line] + (long)Math.Max(character, 0), End(line));
    }

    // The place of an offset in the protocol.
    internal (int Line, int Character) Place(int offset)
    {
        var line = _starts.BinarySearch(offset);
        if (line < 0) line = ~line - 1;
        return (line, offset - _starts[line]);
    }

    // The offset of a place of a finding.
    internal int OffsetOf(int line, int column)
    {
        if (line < 1) return 0;
        if (line > _starts.Count) return Text.Length;
        var offset = _starts[line - 1];
        if (line == 1) offset = GesDocumentLines.Start(Text);
        var end = End(line - 1);
        for (; column > 1 && offset < end; column--) offset += GesText.ScalarUtf16LengthAt(Text, offset);
        return offset;
    }

    // The place of an offset as a finding names it.
    internal (int Line, int Column) PlaceOf(int offset)
    {
        var (line, character) = Place(offset);
        var column = 1;
        for (var index = line == 0 ? GesDocumentLines.Start(Text) : offset - character; index < offset; index += GesText.ScalarUtf16LengthAt(Text, index)) column++;
        return (line + 1, column);
    }

    // The end of a line before its line break.
    private int End(int line)
    {
        var end = line + 1 < _starts.Count ? _starts[line + 1] : Text.Length;
        if (line + 1 == _starts.Count) return end;
        end--;
        return Text[end] == '\n' && end > _starts[line] && Text[end - 1] == '\r' ? end - 1 : end;
    }
}
