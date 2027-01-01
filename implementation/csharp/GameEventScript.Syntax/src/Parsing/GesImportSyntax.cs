// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Text;

namespace GameEventScript.Syntax;

internal enum GesImportDirection : byte
{
    None,
    Inbound,
    Outbound
}

internal enum GesImportItemKind : byte
{
    Module,
    Message,
    Type,
    Handle,
    Extension
}

// A name with its tokens' place: the item of an import, a module after `from`, a label or a word of the statement.
internal readonly record struct GesImportName(string Text, int Line, int Column, int EndLine, int EndColumn);

// One item of an import. Name is plain: without the `:` or `@` it is written with.
internal readonly record struct GesImportItem(GesImportItemKind Kind, string Name, GesImportName Place);

// What an import statement says (specs/Language.md#imports), read from its node of a syntax tree. The Compiler reads the
// imports of sources with it and those of the host, which are the same text without the word `import`.
internal sealed class GesImportSyntax
{
    internal GesImportDirection Direction { get; private set; }

    internal List<GesImportItem> Items { get; } = [];

    // The word `partial`, if it is written.
    internal GesImportName? Partial { get; private set; }

    // The labels of `leading (...)`, null without it.
    internal List<GesImportName>? Leading { get; private set; }

    // The word `leading`, if it is written.
    internal GesImportName? LeadingWord { get; private set; }

    // The words `by name`, if they are written.
    internal GesImportName? ByName { get; private set; }

    // The module after `from`, if one is named.
    internal GesImportName? Origin { get; private set; }

    // Reads the imports of a source in order. A statement with a syntax error is an error node and not among them.
    internal static List<GesImportSyntax> ReadAll(GesSyntaxTree tree)
    {
        var result = new List<GesImportSyntax>();
        foreach (var node in tree.Root.Children)
            if (node.Kind == GesSyntaxNodeKind.ImportDeclaration) result.Add(Read(tree, node));
        return result;
    }

    internal static GesImportSyntax Read(GesSyntaxTree tree, GesSyntaxNode node)
    {
        var result = new GesImportSyntax();
        var position = node.FirstToken + 1;
        var word = Word(position);
        if (tree.Roles[position] == GesSyntaxRole.Keyword)
        {
            result.Direction = word == "inbound" ? GesImportDirection.Inbound : GesImportDirection.Outbound;
            position++;
        }

        while (position < node.EndToken)
        {
            var token = tree.Tokens[position];
            if (token.Kind is GesTokenKind.NewLine or GesTokenKind.Comma)
            {
                position++;
                continue;
            }

            if (tree.Roles[position] == GesSyntaxRole.Keyword)
            {
                switch (Word(position))
                {
                    case "partial":
                        result.Partial = Name(position, position + 1);
                        position++;
                        break;
                    case "leading":
                        result.LeadingWord = Name(position, position + 1);
                        result.Leading = [];
                        for (position++; tree.Tokens[position].Kind != GesTokenKind.RightParen; position++)
                            if (tree.Roles[position] == GesSyntaxRole.Parameter) result.Leading.Add(Name(position, position + 1));
                        position++;
                        break;
                    case "by":
                        result.ByName = Name(position, position + 2) with { Text = "by name" };
                        position += 2;
                        break;
                    default:
                        result.Origin = Name(position + 1, node.EndToken);
                        position = node.EndToken;
                        break;
                }

                continue;
            }

            var end = position + 1;
            while (end < node.EndToken && tree.Tokens[end].Kind == GesTokenKind.Dot) end += 2;
            var name = Name(position, end);
            var kind = token.Kind switch
            {
                GesTokenKind.Message => GesImportItemKind.Message,
                GesTokenKind.TypeName => GesImportItemKind.Type,
                GesTokenKind.HandleTypeName => GesImportItemKind.Handle,
                _ => name.Text[0] == ':' ? GesImportItemKind.Extension : GesImportItemKind.Module
            };
            result.Items.Add(new GesImportItem(kind, name.Text[0] is ':' or '@' ? name.Text.Substring(1) : name.Text, name));
            position = end;
        }

        return result;

        string Word(int index) => tree.Tokens[index].Text;

        GesImportName Name(int start, int end)
        {
            var first = tree.Tokens[start];
            var last = tree.Tokens[end - 1];
            var text = first.Text;
            if (end - start > 1)
            {
                var builder = new StringBuilder();
                for (var index = start; index < end; index++) builder.Append(tree.Tokens[index].Text);
                text = builder.ToString();
            }

            return new GesImportName(text, first.Line, first.Column, last.EndLine, last.EndColumn);
        }
    }

    // The import as the host writes it, in one spelling.
    public override string ToString()
    {
        var builder = new StringBuilder(Direction switch { GesImportDirection.Inbound => "inbound ", GesImportDirection.Outbound => "outbound ", _ => "" });
        for (var index = 0; index < Items.Count; index++) builder.Append(index > 0 ? ", " : "").Append(Items[index].Place.Text);
        if (Partial is not null) builder.Append(" partial");
        for (var index = 0; index < (Leading?.Count ?? 0); index++) builder.Append(index > 0 ? ", " : " leading (").Append(Leading![index].Text);
        if (Leading is not null) builder.Append(')');
        if (ByName is not null) builder.Append(" by name");
        if (Origin is { } origin) builder.Append(" from ").Append(origin.Text);
        return builder.ToString();
    }

    // Reads an import of the host: the text of one import without the word `import`. Lines and columns count from the given place, where
    // the text stands in its source.
    internal static GesImportSyntax? Parse(string text, out GesSyntaxDiagnostic? error, int firstLine = 1, int firstColumn = 1)
    {
        const string word = "import ";
        var tree = GesSyntaxParser.Parse(word + text, singleImport: true);
        error = tree.Diagnostics.Count > 0 ? tree.Diagnostics[0] : null;
        var result = error is null && tree.Root.Children.Count == 1 && tree.Root.Children[0].Kind == GesSyntaxNodeKind.ImportDeclaration ? Read(tree, tree.Root.Children[0]) : null;
        if (error is null && result is null)
        {
            var second = tree.Root.Children.Count > 1 ? tree.Tokens[tree.Root.Children[1].FirstToken] : tree.Tokens[0];
            error = new GesSyntaxDiagnostic(GesSyntaxDiagnostic.Syntax, "Each text holds one import, without the word 'import'.", second.Line, second.Column, second.EndLine, second.EndColumn, string.Empty);
        }

        if (error is not null)
        {
            // The parser's messages end with a position, which counts the added word.
            var suffix = error.Message.LastIndexOf(" (line ", System.StringComparison.Ordinal);
            error = error with { Message = suffix < 0 ? error.Message : error.Message.Substring(0, suffix), Line = error.Line + firstLine - 1, Column = Shifted(error.Line, error.Column), EndLine = error.EndLine + firstLine - 1, EndColumn = Shifted(error.EndLine, error.EndColumn), ModuleName = string.Empty };
            return null;
        }

        for (var index = 0; index < result!.Items.Count; index++) result.Items[index] = result.Items[index] with { Place = Moved(result.Items[index].Place) };
        for (var index = 0; index < (result.Leading?.Count ?? 0); index++) result.Leading![index] = Moved(result.Leading[index]);
        if (result.Partial is { } partial) result.Partial = Moved(partial);
        if (result.LeadingWord is { } leading) result.LeadingWord = Moved(leading);
        if (result.ByName is { } byName) result.ByName = Moved(byName);
        if (result.Origin is { } origin) result.Origin = Moved(origin);
        return result;

        int Shifted(int line, int column) => line == 1 ? System.Math.Max(1, column - word.Length) + firstColumn - 1 : column;

        GesImportName Moved(GesImportName name)
            => name with { Line = name.Line + firstLine - 1, Column = Shifted(name.Line, name.Column), EndLine = name.EndLine + firstLine - 1, EndColumn = Shifted(name.EndLine, name.EndColumn) };
    }
}
