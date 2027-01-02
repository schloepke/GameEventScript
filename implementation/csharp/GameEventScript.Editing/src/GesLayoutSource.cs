// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;
using static GameEventScript.Syntax.GesTokenKind;

namespace GameEventScript.Editing;

// The tokens and comments of a source as the formatter needs them, and its parts, by which it compares two sources.
internal sealed partial class GesLayoutSource
{
    private byte _breaks;
    private bool _hasSpace;

    private GesLayoutSource(string text) => Text = text;

    internal string Text { get; }

    internal List<GesLayoutToken> Tokens { get; } = [];

    // The nodes or entries of the source with their kind and their tokens, in the order of their starts.
    internal List<(int Kind, int Start, int End)> Shape { get; } = [];

    internal List<GesFormatError> Errors { get; } = [];

    internal static GesLayoutSource Read(string text, GesSourceKind kind)
    {
        var source = new GesLayoutSource(text);
        switch (kind)
        {
            case GesSourceKind.Script: source.ReadScript(); break;
            case GesSourceKind.Schema: source.ReadSchema(); break;
            default: source.ReadDocument(); break;
        }

        return source;
    }

    private void Add(GesLayoutKind kind, int start, int end, GesLayoutFlags flags = GesLayoutFlags.None)
    {
        // A word of the language behind a dot or before a colon is a name.
        if (Tokens.Count > 0 && _breaks == 0)
        {
            var last = Tokens[^1];
            if (last.Kind == GesLayoutKind.Dot && kind is GesLayoutKind.Keyword or GesLayoutKind.Joint or GesLayoutKind.Else) kind = GesLayoutKind.Word;
            else if (kind == GesLayoutKind.Colon && last.Kind is GesLayoutKind.Keyword or GesLayoutKind.Joint or GesLayoutKind.Else)
            {
                last.Kind = GesLayoutKind.Word;
                Tokens[^1] = last;
            }
        }

        Tokens.Add(new GesLayoutToken(kind, start, end, flags, _breaks, _hasSpace));
        _breaks = 0;
        _hasSpace = false;
    }

    // Notes the white space and adds the comments of a part of the text that holds nothing else.
    private void AddTrivia(int start, int end)
    {
        for (var index = start; index < end;)
        {
            if (GesText.IsLineBreak(Text[index]))
            {
                index += Text[index] == '\r' && index + 1 < Text.Length && Text[index + 1] == '\n' ? 2 : 1;
                if (_breaks < 2) _breaks++;
                _hasSpace = false;
            }
            else if (GesEditTokens.IsComment(Text, index))
            {
                var next = GesEditTokens.LineEnd(Text, index);
                var last = next;
                while (GesText.IsInlineWhitespace(Text[last - 1])) last--;
                Add(GesLayoutKind.Comment, index, last);
                index = next;
            }
            else
            {
                _hasSpace = true;
                index++;
            }
        }
    }

    // Scripts.

    private void ReadScript()
    {
        var tree = GesSyntaxParser.Parse(Text);
        if (tree.Diagnostics.Count > 0)
        {
            var lines = new GesTextLines(Text);
            foreach (var error in tree.Diagnostics) Errors.Add(new GesFormatError(error.Code, error.Message, lines.OffsetOf(error.Line, error.Column), lines.OffsetOf(error.EndLine, error.EndColumn)));
            return;
        }

        var flags = new GesLayoutFlags[tree.Tokens.Count];
        // Signs in front of an operand, and words that join two.
        var signs = new bool[tree.Tokens.Count];
        var joints = new bool[tree.Tokens.Count];
        // The number of tokens before each one without those for line breaks.
        var counts = new int[tree.Tokens.Count + 1];
        for (var index = 0; index < tree.Tokens.Count; index++) counts[index + 1] = counts[index] + (tree.Tokens[index].Kind is NewLine ? 0 : 1);
        Mark(tree, tree.Root, flags, signs, joints, counts);
        var brackets = new List<GesTokenKind>();
        for (var index = 0; index < tree.Tokens.Count; index++)
        {
            var token = tree.Tokens[index];
            AddTrivia(index == 0 ? GesDocumentLines.Start(Text) : token.FullStart, token.Start);
            if (token.Kind == NewLine) AddTrivia(token.Start, token.End);
            if (token.Kind is NewLine or EndOfFile) continue;
            var kind = KindOf(token);
            if (kind == GesLayoutKind.Joint && !joints[index]) kind = GesLayoutKind.Keyword;
            if (token.Kind is LeftParen or LeftBracket or LeftBrace) brackets.Add(token.Kind);
            else if (token.Kind is RightParen or RightBracket or RightBrace) brackets.RemoveAt(brackets.Count - 1);
            // Outside a bracket a statement goes on behind a line break only with `otherwise`.
            if (token.Kind is LeftParen or LeftBracket or Otherwise || kind == GesLayoutKind.Joint && brackets is [.., LeftParen or LeftBracket]) flags[index] |= GesLayoutFlags.Breaks;
            if (token.Kind == Otherwise || _breaks > 0 && Text[token.Start] == ':' && GesText.IsAsciiLower(Text[token.Start + 1]) && Tokens[^1].Kind is GesLayoutKind.Word or GesLayoutKind.Close) flags[index] |= GesLayoutFlags.Arm;
            Add(signs[index] ? GesLayoutKind.Prefix : kind, token.Start, token.End, flags[index]);
        }
    }

    private void Mark(GesSyntaxTree tree, GesSyntaxNode node, GesLayoutFlags[] flags, bool[] signs, bool[] joints, int[] counts)
    {
        Shape.Add(((int)node.Kind, counts[node.FirstToken], counts[node.EndToken]));
        var isAssembly = node.Kind == GesSyntaxNodeKind.AssemblyBlock;
        var isOpen = node.Kind == GesSyntaxNodeKind.CompilationUnit;
        var index = node.FirstToken;
        foreach (var child in node.Children)
        {
            OwnTokens(child.FirstToken);
            if (isOpen)
            {
                var first = child.FirstToken;
                while (first < child.EndToken && tree.Tokens[first].Kind == NewLine) first++;
                flags[first] |= GesLayoutFlags.Item;
            }

            Mark(tree, child, flags, signs, joints, counts);
            index = child.EndToken;
        }

        OwnTokens(node.EndToken);

        void OwnTokens(int end)
        {
            for (; index < end; index++)
            {
                if (isAssembly) flags[index] |= isOpen && tree.Tokens[index - 1].Kind is NewLine ? GesLayoutFlags.Keep | GesLayoutFlags.Item : GesLayoutFlags.Keep;
                if (tree.Tokens[index].Kind == LeftBrace) isOpen = true;
                if (node.Kind is GesSyntaxNodeKind.BinaryExpression or GesSyntaxNodeKind.GuardedChoiceExpression or GesSyntaxNodeKind.ChoiceBranch) joints[index] = true;
                else if (tree.Tokens[index].Kind is OperatorMinus or OperatorPlus) signs[index] = true;
            }
        }
    }

    private static GesLayoutKind KindOf(GesToken token) => token.Kind switch
    {
        GesTokenKind.Else => GesLayoutKind.Else,
        // One that joins no expression, as in `between 1 and 5`, is a mere word (Mark).
        When or Otherwise or OperatorAnd or OperatorOr => GesLayoutKind.Joint,
        If or For or Let or Be or In or NotIn or Is or As or Of or To or With or Without or Emit or Publish or OperatorNot or OperatorXor or Matching or Default => GesLayoutKind.Keyword,
        OperatorImplication or ProjectionArrow or OperatorCollectionUnion or OperatorCollectionIntersect or OperatorEqual or OperatorNotEqual or OperatorLess or OperatorGreater or
            OperatorLessOrEqual or OperatorGreaterOrEqual or OperatorPlus or OperatorMinus or OperatorMultiply or OperatorDivide or OperatorIntegerDivide or OperatorModulo or
            OperatorRemainder or OperatorPower => GesLayoutKind.Operator,
        Dot => GesLayoutKind.Dot,
        SuperscriptInteger => GesLayoutKind.Suffix,
        Comma or Semicolon => GesLayoutKind.Comma,
        GesTokenKind.Colon => GesLayoutKind.Colon,
        LeftParen or LeftBracket => GesLayoutKind.Open,
        RightParen or RightBracket => GesLayoutKind.Close,
        LeftBrace => GesLayoutKind.OpenBrace,
        RightBrace => GesLayoutKind.CloseBrace,
        _ => GesLayoutKind.Word
    };
}
