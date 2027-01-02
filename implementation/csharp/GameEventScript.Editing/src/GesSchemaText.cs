// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;
using DeclarationKind = GameEventScript.Syntax.GesSchemaDeclarationKind;

namespace GameEventScript.Editing;

// A schema source as it is written now, also with errors: its declarations and its tokens.
internal sealed class GesSchemaText : GesEditText
{
    private List<GesEditToken>? _tokens;

    internal GesSchemaText(string name, string text) : base(name, text)
    {
        Syntax = GesSchemaSourceReader.Read(Text);
    }

    internal GesSchemaSourceSyntax Syntax { get; }

    internal List<GesEditToken> Tokens => _tokens ??= GesEditTokens.Of(Text);

    internal GesEditPlace Place(int start, int end) => new(this, start, end);

    // The end of a declaration: that of its last token before the next one.
    internal int EndOf(GesSchemaDeclarationSyntax declaration)
    {
        var next = Text.Length;
        foreach (var other in Syntax.Declarations)
            if (other.Offset > declaration.Offset && other.Offset < next) next = other.Offset;
        return LastEnd(declaration.Offset, next);
    }

    // The end of the last token between two offsets.
    internal int LastEnd(int start, int end)
    {
        var index = GesEditTokens.At(Tokens, end - 1);
        if (index >= Tokens.Count || Tokens[index].Start >= end) index--;
        return index < 0 || Tokens[index].End <= start ? start : Tokens[index].End;
    }

    // The end of an entry of a list: before the next comma, line break or closing bracket outside of its own brackets that ends it. A field
    // may go on over lines, so `next` is where the entry behind it starts.
    internal int EndOfEntry(int start, int next)
    {
        var depth = 0;
        var end = start;
        for (var index = GesEditTokens.At(Tokens, start); index < Tokens.Count && Tokens[index].Start < next; index++)
        {
            var token = Tokens[index];
            if (token.Kind == GesEditTokenKind.Symbol)
            {
                var c = Text[token.Start];
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}' && --depth < 0) break;
                else if (c == ',' && depth == 0) break;
            }

            end = token.End;
        }

        return end;
    }

    // Where a name is written at or behind an offset, or -1: behind its sign, a word and spaces.
    internal int Find(string name, int offset)
    {
        for (var index = GesEditTokens.At(Tokens, offset); index < Tokens.Count && Tokens[index].Start < offset + 200; index++)
        {
            var token = Tokens[index];
            var start = token.Kind is GesEditTokenKind.Type or GesEditTokenKind.Selector or GesEditTokenKind.Handle or GesEditTokenKind.Constant or GesEditTokenKind.Tag ? token.Start + 1 : token.Start;
            if (token.End - start == name.Length && string.CompareOrdinal(Text, start, name, 0, name.Length) == 0) return start;
        }

        return -1;
    }

    // The declaration that an offset stands in, or null.
    internal GesSchemaDeclarationSyntax? DeclarationAt(int offset)
    {
        GesSchemaDeclarationSyntax? found = null;
        foreach (var declaration in Syntax.Declarations)
            if (declaration.Offset <= offset && (found is null || declaration.Offset > found.Offset)) found = declaration;
        return found;
    }

    // The modules of GES belong to scripts; the schemas and documents of an application do not take their declarations.
    internal static bool IsShipped(GesSchemaText source) => source.Name.StartsWith("ges:", StringComparison.Ordinal);

    internal static bool IsType(DeclarationKind kind)
        => kind is DeclarationKind.Schema or DeclarationKind.Projection or DeclarationKind.Union or DeclarationKind.TagSet or DeclarationKind.Network or DeclarationKind.External;
}
