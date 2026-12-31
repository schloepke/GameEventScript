// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Syntax;

// Categorizes schema source token by token, also after an error: keywords, type names, tags, constants, numbers, texts and
// comments. The diagnostic is the reader's.
internal static class GesSchemaHighlighting
{
    private static readonly HashSet<string> Keywords = new(System.StringComparer.Ordinal)
    {
        "schema", "message", "messages", "constant", "parameter", "as", "be", "between", "and", "wrapping", "step", "delta",
        "within", "integer", "optional", "key", "max", "exactly", "depth", "tags", "wire", "model", "let",
        "default", "true", "false", "abstract", "shared", "packed", "with", "all", "without", "computed", "by", "when", "otherwise", "or", "not", "of",
        "min", "clamp", "abs", "has", "sqrt", "cbrt", "sin", "cos", "tan", "asin", "acos", "atan", "atan2", "hypot", "exp", "ln",
        "floor", "ceil", "truncate", "round", "rad", "deg", "network", "client", "server", "sends", "publishes", "reliable",
        "latest", "bulk", "at", "most", "every", "handle", "attached", "keyed", "versioned", "owns", "subscribes", "projection", "sending", "accepting", "conflicts", "where"
    };

    internal static void Highlight(string text, GesSpanBuilder spans, List<GesHighlightDiagnostic> diagnostics)
    {
        var position = 0;
        var previous = "";
        // Whether the token before the current one, spaces aside, is the type `:Handler` or a handle type, which `in` may follow.
        var afterHandler = false;
        // Whether that token is the type `:Type`, which `named` may follow.
        var afterType = false;
        // Whether that token is the type `:Duration`, which `exact` and `calendar` may follow.
        var afterDuration = false;
        // Whether a `name in` or `covering` clause of the field stands before the current token, which `or first` and `unless` may follow.
        var names = false;
        // Whether the current token stands in the clauses of a lease type, after `leases @Root`, where `idle` and `grace` are keywords.
        var lease = false;
        // Whether the current token stands in an `extension` or `external` block, where a word before ':' is an argument, a field or a
        // label and never a keyword, and which of both it is.
        var extension = false;
        var external = false;
        // Where the type before the current token ends, whose `(unit)` names any one unit in such a block.
        var typeEnd = -1;
        // How deep the current token stands in the parentheses of a `constructor`, 0 before them and -1 elsewhere, and whether the
        // name of an argument comes next, which is never a keyword.
        var constructor = -1;
        var argument = false;
        // Whether the token before the current one, spaces aside, is `function` or `predicate` at the start of a member of that block.
        var member = false;
        // Whether the current token stands behind `imports Name` (1) or in the block that follows (2), whether an import may start there,
        // and whether the labels of `leading (...)` stand there.
        var imports = 0;
        var entry = false;
        var labels = false;
        // Where the word `by` of an import ended, which `name` follows.
        var by = -1;
        if (text.Length > 0 && text[0] == '﻿') spans.Add(position++, 1, GesSyntaxKind.Plain);
        // Where the first word of the source stands, whose `module` declares the module before a name on its line.
        var first = FirstWord(text, position);
        while (position < text.Length)
        {
            var start = position;
            if (start == first && ModuleNameStart(text, start) is var name and > 0)
            {
                spans.Add(start, 6, GesSyntaxKind.Keyword);
                spans.Add(start + 6, name - start - 6, GesSyntaxKind.Plain);
                position = PathEnd(text, name);
                spans.Add(name, position - name, GesSyntaxKind.Module);
                continue;
            }

            var c = text[position];
            GesSyntaxKind kind;
            if (c == '/' && position + 1 < text.Length && text[position + 1] == '/')
            {
                while (position < text.Length && text[position] is not ('\r' or '\n')) position++;
                kind = GesSyntaxKind.Comment;
            }
            else if (c == ':' && position + 1 < text.Length && GesText.IsAsciiUpper(text[position + 1]))
            {
                position = GesText.UpperNameEnd(text, WordEnd(text, position + 1));
                kind = GesSyntaxKind.Type;
                spans.Add(start, position - start, kind);
                typeEnd = position;
                entry = false;
                previous = "";
                names = false;
                afterHandler = string.CompareOrdinal(text, start, ":Handler", 0, position - start) == 0 && position - start == 8;
                afterType = string.CompareOrdinal(text, start, ":Type", 0, position - start) == 0 && position - start == 5;
                afterDuration = string.CompareOrdinal(text, start, ":Duration", 0, position - start) == 0 && position - start == 9;
                continue;
            }
            else if ((extension && previous == "extension" || imports == 2) && c == ':' && NamespaceEnd(text, position) is var end and > 0)
            {
                // The namespace of an extension with its colon, as a script writes it in a call.
                position = end;
                entry = false;
                kind = GesSyntaxKind.Builtin;
            }
            else if (c == '@' && position + 1 < text.Length && GesText.IsAsciiUpper(text[position + 1]))
            {
                // A handle type `@Name`, with a directly following projection `(:Name)` and `~` for its version.
                position = GesText.HandleProjectionEnd(text, GesText.UpperNameEnd(text, WordEnd(text, position + 1)));
                if (position < text.Length && text[position] == '~') position++;
                kind = GesSyntaxKind.Type;
                spans.Add(start, position - start, kind);
                previous = "";
                afterHandler = true;
                entry = false;
                afterType = false;
                afterDuration = false;
                continue;
            }
            else if (c == '@' && start > 0 && text[start - 1] == '.' && position + 1 < text.Length && GesText.IsAsciiLower(text[position + 1]))
            {
                // A meta member of a handle in a visibility rule, `self.@root`.
                position = WordEnd(text, position + 1);
                kind = GesSyntaxKind.Builtin;
            }
            else if (c == '#' && position + 1 < text.Length && GesText.IsAsciiLetter(text[position + 1]))
            {
                position = WordEnd(text, position + 1);
                kind = GesSyntaxKind.Tag;
            }
            else if (c == '$' && position + 1 < text.Length && GesText.IsAsciiLetter(text[position + 1]))
            {
                position = WordEnd(text, position + 1);
                kind = GesSyntaxKind.Constant;
            }
            else if (c is >= '0' and <= '9' || (c == '-' && position + 1 < text.Length && text[position + 1] is >= '0' and <= '9'))
            {
                position++;
                while (position < text.Length && !IsNumberEnd(text, position)) position++;
                kind = GesSyntaxKind.Number;
            }
            else if (c is '"' or '\'')
            {
                // A text literal of a default ends at its closing quote, a doubled quote inside it, or else at the line's end.
                position = TextEnd(text, position);
                kind = GesSyntaxKind.String;
            }
            else if (c == '`' && QuotedEnd(text, position) is var quoted and > 0)
            {
                // A name in backticks is a name, also where its word is a keyword.
                position = quoted;
                kind = GesSyntaxKind.Identifier;
            }
            else if (imports == 2 && GesText.IsAsciiLower(c))
            {
                // The words of an import are keywords where an import has them; every other one is a label or starts a module.
                position = WordEnd(text, position);
                var word = text.Substring(start, position - start);
                var keyword = !labels && (entry && word == "open" && ImportFollows(text, position, true) || word is "inbound" or "outbound" && ImportFollows(text, position, false)
                    || !entry && (word is "from" or "partial" or "leading" or "by" || word == "name" && by >= 0 && text.AsSpan(by, start - by).Trim(" \t").IsEmpty));
                if (!keyword && !labels) position = PathEnd(text, start);
                spans.Add(start, position - start, keyword ? GesSyntaxKind.Keyword : labels ? GesSyntaxKind.Identifier : GesSyntaxKind.Module);
                entry = keyword && word is "open" or "from";
                by = keyword && word == "by" ? position : -1;
                continue;
            }
            else if (GesText.IsAsciiLetter(c))
            {
                position = WordEnd(text, position);
                if (GesText.IsAsciiUpper(c)) position = GesText.UpperNameEnd(text, position);
                var word = text.Substring(start, position - start);
                if (member || (extension || external) && FollowedByColon(text, position) || argument)
                {
                    spans.Add(start, position - start, member ? GesSyntaxKind.Function : GesSyntaxKind.Identifier);
                    member = false;
                    argument = false;
                    previous = "";
                    afterHandler = false;
                    afterType = false;
                    afterDuration = false;
                    continue;
                }

                // `extension` is a keyword only before a namespace that is no label, `function` and `predicate` before a name and `(`;
                // `external` only before the name of a type, `constructor` in its block before `(`, and `unit` in both blocks as the
                // whole of a type's parentheses.
                var opens = word == "extension" && ExtensionFollows(text, position);
                extension |= opens;
                var declares = word == "external" && DeclaresName(text, position);
                external |= declares;
                var collects = word == "imports" && MessageFollows(text, position);
                if (collects) imports = 1;
                entry = false;
                var constructs = external && word == "constructor" && NextIs(text, position, '(');
                if (constructs) constructor = 0;
                var unit = (extension || external) && word == "unit" && IsUnitOf(text, start, position, typeEnd);
                member = extension && word is "function" or "predicate" && MemberFollows(text, position);

                // The words of `round half even`, `round half up` and `round half down` are keywords only there, and
                // `state` is a keyword only in `sending state`, `changes` and `from` only in `accepting changes from`; `to`, `id`, `part`, `revision` and `hash` only in a handle's
                // `attached to`, `with id`, `with part`, `versioned by revision` and `versioned by hash`; `keep` and `reject` only in
                // `conflicts keep` and `conflicts reject`, `overwrite` only in `without overwrite`;
                // `on`, `remove` and a removal policy only in `on remove keep`, `on remove cascade` and `on remove restrict`; `type` only before the type name
                // of a declaration, `type :Name`, so a field or label `type:` stays a name. The anchors of dependent fields are
                // keywords only in their phrases: `path in`, `name in`, `argument of`, `type at`, `value of`, `:Handler in`, `@Name in`,
                // `with roots`, `relative to`, `to enclosing`, and `relative`, `covering` and `untrimmed` where no `:` makes them a field or
                // label; `trim`, `text` and `from` only in `trim text from`;
                // `named` only after `:Type`, `exact` and `calendar` only after `:Duration`; `block` only before `word`, `value` or `body`, which are keywords only after it;
                // `first` only in `or first` and `unless` only after `name in f` or `covering f`;
                // `leases` only before `@` and `idle` and `grace` only after it;
                // `all` is none as the list selector `[:all item where …]`, whose siblings are no keywords either;
                // `open` and `extend` only before `schema`, `imports` only before a name with an uppercase letter;
                // `visible` only before `where`, and `self` and `party` where no `:` makes them a field and no `.` a member.
                var leases = word == "leases" && HandleFollows(text, position) || lease && word is "idle" or "grace";
                var mode = previous == "round" && word == "half" || previous == "half" && word is "even" or "up" or "down" || previous == "sending" && word == "state"
                    || previous == "accepting" && word == "changes" || previous == "changes" && word == "from"
                    || word == "trim" && NextWord(text, position) == "text" || previous == "trim" && word == "text" || previous == "trim text" && word == "from"
                    || previous == "attached" && word == "to" || previous == "with" && word is "id" or "part" || previous == "by" && word is "revision" or "hash" && !names
                    || previous == "conflicts" && word is "keep" or "reject" || previous == "without" && word == "overwrite"
                    || word == "on" && NextWord(text, position) == "remove" || previous == "on" && word == "remove" || previous == "on remove" && word is "keep" or "cascade" or "restrict"
                    || word == "type" && DeclaresName(text, position)
                    || word is "path" or "name" && NextWord(text, position) == "in" || word is "argument" or "value" && NextWord(text, position) == "of"
                    || word == "type" && NextWord(text, position) == "at" || word == "in" && (previous is "path" or "name" || afterHandler)
                    || previous == "with" && word == "roots" || previous == "relative" && word == "to" || previous == "to" && word == "enclosing"
                    || word is "relative" or "covering" or "untrimmed" && !FollowedByColon(text, position) || word == "named" && afterType
                    || word is "exact" or "calendar" && afterDuration
                    || word == "block" && NextWord(text, position) is "word" or "value" or "body" || previous == "block" && word is "word" or "value" or "body"
                    || (previous == "or" && word == "first" || word == "unless") && names && !FollowedByColon(text, position)
                    || leases
                    || opens || member || declares || constructs || unit || collects
                    || word is "open" or "extend" && NextWord(text, position) == "schema"
                    || word == "visible" && NextWord(text, position) == "where"
                    || word is "self" or "party" && !FollowedByColon(text, position) && !(start > 0 && text[start - 1] == '.');
                var selector = word == "all" && start > 0 && text[start - 1] == ':';
                kind = Keywords.Contains(word) && !selector || mode ? GesSyntaxKind.Keyword : char.IsUpper(c) ? GesSyntaxKind.Message : GesSyntaxKind.Identifier;
                names = previous == "name" && word == "in" || word == "covering" || names && word is not ("computed" or "where") && !FollowedByColon(text, position);
                lease = leases;
                previous = previous == "on" && word == "remove" ? "on remove" : previous == "trim" && word == "text" ? "trim text" : word;
                afterHandler = false;
                afterType = false;
                afterDuration = false;
                spans.Add(start, position - start, kind);
                continue;
            }
            else
            {
                position += char.IsHighSurrogate(c) && position + 1 < text.Length ? 2 : 1;
                kind = GesSyntaxKind.Plain;
                if (imports > 0)
                {
                    if (c == '{') imports = 2;
                    labels = c == '(' || labels && c != ')';
                    entry = c is '{' or ',' or '\r' or '\n' || entry && c is ' ' or '\t';
                }

                if (c == '}')
                {
                    imports = 0;
                    extension = external = false;
                    constructor = -1;
                }
                else if (constructor >= 0)
                {
                    if (c == '(') constructor++;
                    else if (c == ')' && --constructor <= 0) constructor = -1;
                    if (c is not (' ' or '\t' or '\r' or '\n')) argument = constructor == 1 && c is '(' or ',';
                }
            }

            if (kind != GesSyntaxKind.Plain || c is not (' ' or '\t' or '\r' or '\n'))
            {
                previous = "";
                afterHandler = false;
                afterType = false;
                afterDuration = false;
            }
            spans.Add(start, position - start, kind);
        }

        if (GesSchemaSourceReader.Read(text).Error is { } error)
        {
            // The scalar at the error, or a position at the end of the text, as Swift measures it.
            var length = error.Offset >= text.Length ? 0 : char.IsHighSurrogate(text[error.Offset]) && error.Offset + 1 < text.Length ? 2 : 1;
            diagnostics.Add(new GesHighlightDiagnostic(error.Code, error.Message, Math.Min(error.Offset, text.Length), length));
        }
    }

    // The end of a name in backticks on one line, or 0 where the backtick closes none.
    private static int QuotedEnd(string text, int position)
    {
        var end = position + 1;
        while (end < text.Length && GesText.IsAsciiLetter(text[end]) || end < text.Length && text[end] is >= '0' and <= '9') end++;
        return end > position + 1 && end < text.Length && text[end] == '`' ? end + 1 : 0;
    }

    // The end of a text literal: after its closing quote, where a doubled quote stays inside, or at the end of its line.
    private static int TextEnd(string text, int position)
    {
        var quote = text[position++];
        while (position < text.Length && text[position] is not ('\r' or '\n'))
        {
            if (text[position++] != quote) continue;
            if (position < text.Length && text[position] == quote) position++;
            else return position;
        }

        return position;
    }

    private static int WordEnd(string text, int position)
    {
        while (position < text.Length && (GesText.IsAsciiLetter(text[position]) || text[position] is >= '0' and <= '9')) position++;
        return position;
    }

    // Whether a type name `:Name` follows, after optional spaces, the word that ends at `position`.
    private static bool DeclaresName(string text, int position)
    {
        var at = position;
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at + 1 < text.Length && text[at] == ':' && GesText.IsAsciiUpper(text[at + 1]);
    }

    // The end of an extension's namespace `:a.b` that starts at `position`, or 0 where none does.
    private static int NamespaceEnd(string text, int position)
    {
        if (position + 1 >= text.Length || text[position] != ':' || !GesText.IsAsciiLower(text[position + 1])) return 0;
        return PathEnd(text, position + 1);
    }

    // The end of the lowercase names joined by dots that start at `position`.
    private static int PathEnd(string text, int position)
    {
        var end = WordEnd(text, position);
        while (end + 1 < text.Length && text[end] == '.' && GesText.IsAsciiLower(text[end + 1])) end = WordEnd(text, end + 1);
        return end;
    }

    // Where the first token after whitespace and comments stands.
    private static int FirstWord(string text, int position)
    {
        while (position < text.Length)
        {
            if (text[position] is ' ' or '\t' or '\r' or '\n') position++;
            else if (text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/')
                while (position < text.Length && text[position] is not ('\r' or '\n')) position++;
            else break;
        }

        return position;
    }

    // Where the name after `module` and spaces starts, if that word stands at `position` and a lowercase name follows it, or 0.
    private static int ModuleNameStart(string text, int position)
    {
        if (string.CompareOrdinal(text, position, "module", 0, 6) != 0) return 0;
        var at = position + 6;
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at > position + 6 && at < text.Length && GesText.IsAsciiLower(text[at]) ? at : 0;
    }

    // Whether a namespace follows, after optional spaces, the word that ends at `position`; a field's label has a colon of its own.
    private static bool ExtensionFollows(string text, int position)
    {
        while (position < text.Length && text[position] is ' ' or '\t') position++;
        return NamespaceEnd(text, position) is var end and > 0 && !FollowedByColon(text, end);
    }

    // Whether the name of a member and its `(` follow, after spaces, the word that ends at `position`.
    private static bool MemberFollows(string text, int position)
    {
        var at = position;
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        if (at == position || at == text.Length || !GesText.IsAsciiLower(text[at])) return false;
        at = WordEnd(text, at);
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at < text.Length && text[at] == '(';
    }

    // Whether a handle type `@Name` follows, after optional spaces, the word that ends at `position`.
    private static bool HandleFollows(string text, int position)
    {
        var at = position;
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at + 1 < text.Length && text[at] == '@' && GesText.IsAsciiUpper(text[at + 1]);
    }

    // Whether an import follows, after spaces, the word that ends at `position`: one that starts with a name or, where that is allowed, a module.
    private static bool ImportFollows(string text, int position, bool module)
    {
        var at = position;
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        if (at == text.Length || module && at == position) return false;
        return GesText.IsAsciiUpper(text[at]) || text[at] is ':' or '@' || module && GesText.IsAsciiLower(text[at]);
    }

    // Whether the name of a message or a set follows, after spaces, the word that ends at `position`.
    private static bool MessageFollows(string text, int position)
    {
        var at = position;
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at > position && at < text.Length && GesText.IsAsciiUpper(text[at]);
    }

    // The word after spaces that follows the word ending at `position`, or empty.
    private static string NextWord(string text, int position)
    {
        var at = position;
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        return at == position ? "" : text.Substring(at, WordEnd(text, at) - at);
    }

    // Whether `:` follows the word that ends at `position`, after optional spaces: a field or a label.
    private static bool FollowedByColon(string text, int position) => NextIs(text, position, ':');

    // Whether a character follows, after optional spaces, the word that ends at `position`.
    private static bool NextIs(string text, int position, char c)
    {
        while (position < text.Length && text[position] is ' ' or '\t') position++;
        return position < text.Length && text[position] == c;
    }

    // Whether the word from `start` to `end` stands alone in the parentheses after a type that ends at `typeEnd`.
    private static bool IsUnitOf(string text, int start, int end, int typeEnd)
    {
        if (!NextIs(text, end, ')')) return false;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        if (start == 0 || text[--start] != '(') return false;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        return start == typeEnd;
    }

    private static bool IsNumberEnd(string text, int index)
        => text[index] is ' ' or '\t' or '\r' or '\n' or ',' or '(' or ')' or '{' or '}' or '[' or ']' or '|' or '#' || (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '/');
}
