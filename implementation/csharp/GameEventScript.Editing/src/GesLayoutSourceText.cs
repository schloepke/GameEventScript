// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Editing;

// The tokens of schemas and documents. Their readers keep none, so the formatter reads the text beside them, which judge it and say where
// entries start.
internal sealed partial class GesLayoutSource
{
    // Schemas.

    private void ReadSchema()
    {
        var schema = GesSchemaSourceReader.Read(Text);
        foreach (var error in schema.Errors) Errors.Add(new GesFormatError(error.Code, error.Message, error.Offset, error.End));
        if (Errors.Count > 0) return;
        var items = new SortedSet<int>();
        if (schema.Module.Length > 0) items.Add(schema.ModuleOffset);
        foreach (var declaration in schema.Declarations) AddItems(declaration, items);
        // Where a declaration starts that may have words before its offset, such as its role.
        var depth = 0;
        for (var position = GesDocumentLines.Start(Text); position < Text.Length;)
        {
            position = SkipTrivia(position);
            if (position == Text.Length) break;
            var start = position;
            var kind = SchemaToken(ref position);
            var flags = GesLayoutFlags.None;
            if (items.Contains(start) || _breaks > 0 && StartsNetworkLine(start) || depth == 0 && kind == GesLayoutKind.Word && (_breaks > 0 || Tokens.Count == 0) && StartsDeclaration(start, items)) flags |= GesLayoutFlags.Item;
            if (kind is GesLayoutKind.Open or GesLayoutKind.OpenBrace)
            {
                depth++;
                if (kind == GesLayoutKind.OpenBrace || !IsFixedBracket(false)) flags |= GesLayoutFlags.Breaks;
            }
            else if (kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace) depth--;
            // An entry goes on behind a line break only with these two.
            else if (kind == GesLayoutKind.Joint && Text.AsSpan(start, position - start) is "|" or "otherwise") flags |= Text[start] == '|' ? GesLayoutFlags.Breaks : GesLayoutFlags.Breaks | GesLayoutFlags.Arm;
            if (flags.HasFlag(GesLayoutFlags.Item)) Shape.Add((0, Tokens.Count, 0));
            Add(kind, start, position, flags);
        }
    }

    private static void AddItems(GesSchemaDeclarationSyntax declaration, SortedSet<int> items)
    {
        items.Add(declaration.Offset);
        foreach (var field in declaration.Fields) Field(field);
        foreach (var field in declaration.Computed) Field(field);
        foreach (var let in declaration.Lets) items.Add(let.Offset);
        foreach (var with in declaration.Withs) items.Add(with.Offset);
        foreach (var member in declaration.ExtensionMembers)
        {
            items.Add(member.Offset);
            foreach (var argument in member.Arguments) Field(argument);
        }

        foreach (var constructor in declaration.Constructors)
        {
            items.Add(constructor.Offset);
            foreach (var argument in constructor.Arguments) Field(argument);
        }

        foreach (var entry in declaration.ImportEntries) items.Add(entry.Offset);
        foreach (var party in declaration.Parties) items.Add(party.Offset);
        foreach (var taken in declaration.Taken) items.Add(taken.Offset);
        foreach (var route in declaration.Routes)
        {
            items.Add(route.Offset);
            if (!route.Block) continue;
            foreach (var line in route.Lines) items.Add(line.Offset);
        }

        foreach (var type in declaration.Union) Type(type);

        void Field(GesSchemaFieldSyntax field)
        {
            items.Add(field.Offset);
            foreach (var type in field.Alternatives) Type(type);
        }

        void Type(GesSchemaTypeSyntax type)
        {
            foreach (var axis in type.Axes ?? []) items.Add(axis.Offset);
            foreach (var element in type.Element ?? []) Type(element);
        }
    }

    // Whether the offset of a declaration stands on the line that starts here.
    private bool StartsDeclaration(int start, SortedSet<int> items)
    {
        foreach (var item in items.GetViewBetween(start, GesEditTokens.LineEnd(Text, start))) return item >= start;
        return false;
    }

    // Whether a line `party name: :Type` or `trim text from client` of a network starts here, whose words have no offset of their own. In an
    // expression a dot follows `party`.
    private bool StartsNetworkLine(int start)
    {
        var word = Text.AsSpan(start, Math.Min(6, Text.Length - start));
        return word is ['p', 'a', 'r', 't', 'y', ' ' or '\t', ..] or ['t', 'r', 'i', 'm', ' ' or '\t', ..];
    }

    // Whether the bracket behind the last word takes no line break, as in `wire(world)` of a schema and the types a document holds as values.
    private bool IsFixedBracket(bool isDocument)
        => Tokens.Count > 0 && Tokens[^1].Kind == GesLayoutKind.Word && !_hasSpace && Text.AsSpan(Tokens[^1].Start, Tokens[^1].End - Tokens[^1].Start) is var word && (word is "wire" or "model" or "packed" or "hash" || isDocument && word is ":List" or ":Type" or ":Quantity");

    private GesLayoutKind SchemaToken(ref int position)
    {
        var start = position;
        var c = Text[position];
        var next = position + 1 < Text.Length ? Text[position + 1] : '\0';
        if (Punctuation(c) is { } punctuation && (c != ':' || IsLabelEnd(start) && !GesText.IsAsciiUpper(next) && !EndsWith("extension") || !GesText.IsAsciiLetter(next)))
        {
            position++;
            return punctuation;
        }

        switch (c)
        {
            case '"' or '\'':
                position = GesSchemaHighlighting.TextEnd(Text, position);
                return GesLayoutKind.Word;
            case '`':
                while (++position < Text.Length && Text[position] != '`') { }
                position++;
                return GesLayoutKind.Word;
            case >= '0' and <= '9':
                position = NumberEnd(position);
                return GesLayoutKind.Word;
            case '-' when next != '>':
                position++;
                // Behind a name with a space on its left side only it may be either, and stays as it is.
                var isApart = _hasSpace && position < Text.Length && !GesText.IsTokenWhitespace(Text[position]) && !GesEditTokens.IsComment(Text, position);
                return EndsOperand() && !(isApart && GesText.IsAsciiLower(Text[Tokens[^1].Start])) ? GesLayoutKind.Operator : GesLayoutKind.Prefix;
            case '²' or '³' or '~':
                position++;
                return GesLayoutKind.Suffix;
            case '|':
                position++;
                return GesLayoutKind.Joint;
            case '.':
                position++;
                return GesLayoutKind.Dot;
            case '+' or '*' or '/' or '^' or '=' or '<' or '>' or '→' or '-':
                position += c is '<' && next is '=' or '>' || c == '>' && next == '=' || c == '=' && next == '>' || c == '-' ? 2 : 1;
                return GesLayoutKind.Operator;
            case ':' or '@' or '#' or '$':
                position++;
                break;
        }

        while (position < Text.Length && (GesText.IsAsciiLetter(Text[position]) || GesText.IsAsciiDigit(Text[position]) || Text[position] == '_')) position++;
        if (position == start) position += GesText.ScalarUtf16LengthAt(Text, position);
        if (c == '@' && position < Text.Length && Text[position] == '~') position++;

        var word = Text.AsSpan(start, position - start);
        if (c == ':')
        {
            if (word is ":Quantity" or ":Point" or ":Vector" or ":Box" or ":Poly" or ":Disc") position = UnitEnd(position);
            return GesLayoutKind.Word;
        }

        return word switch
        {
            "when" or "otherwise" or "or" => GesLayoutKind.Joint,
            "and" => ContinuesRange() ? GesLayoutKind.Keyword : GesLayoutKind.Joint,
            "as" or "not" or "where" or "by" or "unless" or "default" => GesLayoutKind.Keyword,
            _ => GesLayoutKind.Word
        };
    }

    // Whether the last token ends an operand, so that a minus behind it subtracts. It is a sign behind the words of a type and of a function.
    private bool EndsOperand()
    {
        if (Tokens.Count == 0) return false;
        var last = Tokens[^1];
        return last.Kind is GesLayoutKind.Close or GesLayoutKind.Suffix || last.Kind == GesLayoutKind.Word && Text.AsSpan(last.Start, last.End - last.Start) is not
            ("between" or "step" or "max" or "be" or "of" or "div" or "mod" or "rem" or "sqrt" or "cbrt" or "√" or "∛" or "sin" or "cos" or "tan" or "asin" or "acos" or "atan" or "exp" or "ln" or
            "floor" or "ceil" or "truncate" or "even" or "up" or "down" or "rad" or "deg");
    }

    // Whether an `and` belongs to `between a and b` or `min of a and b` before it, inside the same brackets.
    private bool ContinuesRange()
    {
        var depth = 0;
        for (var index = Tokens.Count - 1; index >= 0; index--)
        {
            var token = Tokens[index];
            if (token.Kind is GesLayoutKind.Close or GesLayoutKind.CloseBrace) depth++;
            else if (token.Kind is GesLayoutKind.Open or GesLayoutKind.OpenBrace && --depth < 0) return false;
            if (depth != 0) continue;
            if (token.Kind is GesLayoutKind.Joint or GesLayoutKind.Comma or GesLayoutKind.Colon) return false;
            if (token.Kind == GesLayoutKind.Word && Text.AsSpan(token.Start, token.End - token.Start) is "between" or "of") return true;
            if (token.Has(GesLayoutFlags.Item)) return false;
        }

        return false;
    }

    // The end of a unit in parentheses behind a type, which is one word with it: `:Quantity(kJ/(kg·K))`.
    private int UnitEnd(int position)
    {
        if (position == Text.Length || Text[position] != '(') return position;
        var depth = 0;
        for (var index = position; index < Text.Length && Text[index] is not (':' or ',' or '\r' or '\n' or '"' or '\''); index++)
        {
            if (Text[index] == '(') depth++;
            else if (Text[index] == ')' && --depth == 0) return index + 1;
        }

        return position;
    }

    private int NumberEnd(int position)
    {
        while (position < Text.Length && (GesText.IsAsciiDigit(Text[position]) || Text[position] == '_')) position++;
        if (position + 1 < Text.Length && Text[position] == '.' && GesText.IsAsciiDigit(Text[position + 1]))
            for (position++; position < Text.Length && (GesText.IsAsciiDigit(Text[position]) || Text[position] == '_');) position++;
        if (position + 1 < Text.Length && Text[position] is 'e' or 'E')
        {
            var digits = position + (Text[position + 1] is '+' or '-' ? 2 : 1);
            if (digits < Text.Length && GesText.IsAsciiDigit(Text[digits]))
            {
                position = digits;
                while (position < Text.Length && GesText.IsAsciiDigit(Text[position])) position++;
            }
        }

        foreach (var suffix in GesQuantityUnits.Suffixes)
            if (string.CompareOrdinal(Text, position, suffix.Text, 0, suffix.Text.Length) == 0) return position + suffix.Text.Length;
        while (position < Text.Length && (GesText.IsAsciiLetter(Text[position]) || GesText.IsAsciiDigit(Text[position]) || Text[position] is '_' or '%')) position++;
        return position;
    }

    // Documents.

    private void ReadDocument()
    {
        var store = GesDocumentReader.ReadStoreAll(Text, int.MaxValue, int.MaxValue);
        // A document that names its schema may hold bare names and blocks.
        var names = !store.IsStore && GesDocumentReader.ReadHeader(Text).Kind != GesDocumentSchemaSyntax.None;
        var document = store.IsStore ? null : GesDocumentReader.ReadAll(Text, references: true, names, int.MaxValue, int.MaxValue);
        foreach (var error in document?.Diagnostics ?? store.Diagnostics)
            Errors.Add(new GesFormatError(error.Code, GesDocumentDiagnostic.Explain(error.Code, error.LimitName, error.LimitValue), error.Start, error.End));
        if (Errors.Count > 0) return;
        var heads = new HashSet<int>(document?.BlockHeads ?? store.BlockHeads);
        for (var position = GesDocumentLines.Start(Text); position < Text.Length;)
        {
            position = SkipTrivia(position);
            if (position == Text.Length) break;
            var start = position;
            var kind = DocumentToken(ref position);
            var flags = heads.Contains(start) ? GesLayoutFlags.Head : kind is GesLayoutKind.Open or GesLayoutKind.OpenBrace && !IsFixedBracket(true) ? GesLayoutFlags.Breaks : kind == GesLayoutKind.Comma ? GesLayoutFlags.Parts : GesLayoutFlags.None;
            if (_breaks > 0 && LastToken() is not (GesLayoutKind.Comma or GesLayoutKind.Comment)) flags |= GesLayoutFlags.Item;
            Add(kind, start, position, flags);
        }

        MarkEntries();
        var next = 0;
        if (document?.Root is { } root) AddShape(root, ref next);
        foreach (var item in store.Items)
        {
            Shape.Add(((int)item.Kind + 100, TokenAt(item.KeyOffset, ref next), 0));
            if (item.Value is { } value) AddShape(value, ref next);
        }
    }

    // Behind a comma an entry starts unless a name and its colon follow, which may go on with a block.
    private void MarkEntries()
    {
        for (var index = 1; index < Tokens.Count; index++)
        {
            if (Tokens[index].Kind == GesLayoutKind.Comment || LastToken(index) != GesLayoutKind.Comma) continue;
            if (index + 1 < Tokens.Count && Tokens[index].Kind == GesLayoutKind.Word && Tokens[index + 1].Kind == GesLayoutKind.Colon) continue;
            var token = Tokens[index];
            token.Flags |= GesLayoutFlags.Item;
            Tokens[index] = token;
        }
    }

    // The kind of the last token before a place that is no comment; a comma where none stands before it.
    private GesLayoutKind LastToken(int index = -1)
    {
        for (index = index < 0 ? Tokens.Count - 1 : index - 1; index >= 0; index--)
            if (Tokens[index].Kind != GesLayoutKind.Comment) return Tokens[index].Kind;
        return GesLayoutKind.Comma;
    }

    private void AddShape(GesDocumentNode node, ref int next)
    {
        Shape.Add(((int)node.Kind, TokenAt(node.Start, ref next), node.Children.Length));
        if (node.Positional is { } positional) AddShape(positional, ref next);
        foreach (var child in node.Children) AddShape(child, ref next);
        if (node.Body is { } body) AddShape(body, ref next);
    }

    // The number of the token at an offset, which is rarely before that of the last one asked for.
    private int TokenAt(int offset, ref int next)
    {
        if (next >= Tokens.Count || Tokens[next].Start > offset) next = 0;
        while (next < Tokens.Count && Tokens[next].End <= offset) next++;
        return next;
    }

    private GesLayoutKind DocumentToken(ref int position)
    {
        var start = position;
        var c = Text[position];
        var next = position + 1 < Text.Length ? Text[position + 1] : '\0';
        if (Punctuation(c) is { } punctuation && (c != ':' || IsLabelEnd(start) || !GesText.IsAsciiLetter(next)))
        {
            position++;
            return punctuation;
        }

        if (c is '"' or '\'')
        {
            if (GesTextLiteralReader.Read(Text, ref position) is null) position = Text.Length;
            return GesLayoutKind.Word;
        }

        if (c == '@' && GesHandleLiteral.Read(Text, start, true, out _, out _, out _, true) is var handle && handle > start)
        {
            position = handle;
            return GesLayoutKind.Word;
        }

        // Everything else ends at a space, a bracket, a comma, a quote, a comment or the colon of a label; one between digits belongs to a time.
        for (position++; position < Text.Length; position++)
        {
            var other = Text[position];
            if (GesText.IsTokenWhitespace(other) || Punctuation(other) is not null && (other != ':' || !GesText.IsAsciiDigit(c) && c != '-' || position + 1 == Text.Length || !GesText.IsAsciiDigit(Text[position + 1])) || other is '"' or '\'' || GesEditTokens.IsComment(Text, position)) break;
        }

        return GesLayoutKind.Word;
    }

    // What both have in common.

    private int SkipTrivia(int start)
    {
        var position = start;
        while (position < Text.Length)
            if (GesText.IsTokenWhitespace(Text[position])) position++;
            else if (GesEditTokens.IsComment(Text, position)) position = GesEditTokens.LineEnd(Text, position);
            else break;
        AddTrivia(start, position);
        return position;
    }

    private static GesLayoutKind? Punctuation(char c) => c switch
    {
        '(' or '[' => GesLayoutKind.Open,
        ')' or ']' => GesLayoutKind.Close,
        '{' => GesLayoutKind.OpenBrace,
        '}' => GesLayoutKind.CloseBrace,
        ',' => GesLayoutKind.Comma,
        ':' => GesLayoutKind.Colon,
        _ => null
    };

    private bool EndsWith(string word) => Tokens.Count > 0 && Text.AsSpan(Tokens[^1].Start, Tokens[^1].End - Tokens[^1].Start).SequenceEqual(word);

    // Whether a colon stands directly behind a name or text, whose label it then ends.
    private bool IsLabelEnd(int start)
        => Tokens.Count > 0 && Tokens[^1].End == start && Tokens[^1].Kind is GesLayoutKind.Word or GesLayoutKind.Keyword or GesLayoutKind.Joint && Text[Tokens[^1].Start] is not (':' or '#' or '$');
}
