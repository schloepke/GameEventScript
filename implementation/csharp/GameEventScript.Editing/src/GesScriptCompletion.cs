// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;
using Direction = GameEventScript.Syntax.GesImportDirection;
using ItemKind = GameEventScript.Syntax.GesImportItemKind;
using NodeKind = GameEventScript.Syntax.GesSyntaxNodeKind;
using Role = GameEventScript.Syntax.GesSyntaxRole;
using TokenKind = GameEventScript.Syntax.GesTokenKind;

namespace GameEventScript.Editing;

// What may stand at a place of a script. It goes by the tokens before the place only, so that the statement may be as unfinished as it likes.
internal sealed class GesScriptCompletion
{
    // The order of a list: what the place expects, then what is nearest.
    private const int Expected = 0, Near = 1, Program = 2, Imported = 3, Unsure = 4, Language = 5;

    private static readonly string[] Types = ["Bytes", "Boolean", "Date", "DateTime", "Dice", "Duration", "Failure", "Handler", "HandlerSet", "Instant", "List", "Map", "Message", "Nothing", "Number", "Percentage", "Point", "Quantity", "Range", "Record", "Series", "Tag", "Text", "Time", "Type", "Vector", "YearMonth", "YearWeek"];
    private static readonly string[] Constructors = ["Bytes", "Date", "DateTime", "Dice", "Duration", "Failure", "Instant", "Number", "Percentage", "Point", "Quantity", "Record", "Tag", "Text", "Time", "Type", "Vector", "YearMonth", "YearWeek"];
    private static readonly string[] Selectors =
    [
        "all", "any", "argmax", "argmin", "average", "choose", "contains", "count", "distinct", "draw", "drop", "entries", "filter", "first", "fold", "foreach", "group", "has", "highest", "keys", "last", "lowest", "map", "max", "min",
        "order", "reduce", "reverse", "select", "shuffle", "single", "sort", "split", "sum", "take", "term", "values"
    ];
    private static readonly string[] StoreSelectors = ["argmax", "argmin", "count", "entries", "keys", "values"];
    private static readonly string[] OwnStoreSelectors = ["argmax", "argmin", "bytes", "count", "entries", "entryBytes", "keys", "values"];
    private static readonly string[] CombinedSelectors = ["cartesian", "difference", "intersect", "lockstep", "union", "zip"];
    private static readonly string[] Operators = ["and", "as", "default", "div", "ends with", "has value", "in", "is", "mod", "or", "rem", "starts with", "when", "xor"];
    private static readonly string[] Operands = ["clamp", "empty", "false", "max of", "min of", "not", "nothing", "parse", "random", "roll dice", "series", "true", "type of"];

    private readonly GesScriptModel _model;
    private readonly GesScriptText _text;
    private readonly int _offset;
    private readonly List<GesCompletion> _items = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _signatures = new(StringComparer.Ordinal);

    // The part of the text that an item replaces: the word at the place with its sign.
    private int _start;
    private int _end;

    // The token before the word and, when a line begins with the word, none before it in its statement.
    private int _before;
    private bool _isStart;
    private char _sign;

    private GesScriptCompletion(GesScriptModel model, GesScriptText text, int offset) => (_model, _text, _offset) = (model, text, offset);

    internal static GesCompletionList At(GesScriptModel model, GesScriptText text, int offset)
    {
        var completion = new GesScriptCompletion(model, text, offset);
        if (!completion.Place()) return GesCompletionList.Empty(offset);
        completion.Collect();
        return GesCompletionList.Of(completion._start, completion._end, completion._items);
    }

    // Finds the word at the place. Comments, texts and numbers have none.
    private bool Place()
    {
        var source = _text.Text;
        var token = _text.TokenAt(Math.Max(_offset - 1, 0));
        var around = _text.Tokens[token];
        if (_offset > around.FullStart && _offset <= around.Start || around.Kind == TokenKind.EndOfFile)
        {
            for (var index = GesEditTokens.LineStart(source, _offset) is var line && line > around.FullStart ? line : around.FullStart; index + 1 < _offset; index++)
                if (GesEditTokens.IsComment(source, index)) return false;
        }
        else if (around.Start < _offset)
        {
            if (source[around.Start] is '\'' or '"' && (_offset < around.End || around.Kind != TokenKind.Text)) return false;
            if (around.Kind is TokenKind.Float or TokenKind.Percentage or TokenKind.UnitNumber) return false;
        }

        _start = _end = _offset;
        while (_start > 0 && IsNameUnit(source[_start - 1])) _start--;
        while (_end < source.Length && IsNameUnit(source[_end])) _end++;
        if (_start > 0 && source[_start - 1] is ':' or '@' or '#' or '$')
        {
            _sign = source[_start - 1];
            _start--;
        }

        _before = _text.TokenAt(Math.Max(_start - 1, 0));
        while (_before >= 0 && (_text.Tokens[_before].End > _start || _text.Tokens[_before].Start >= _start)) _before--;
        // The colon of a label or field with the type directly behind it is no sign of its own.
        _isStart = _before < 0 || _text.Tokens[_before].Kind is TokenKind.NewLine or TokenKind.Semicolon or TokenKind.LeftBrace or TokenKind.RightBrace;
        return true;
    }

    private static bool IsNameUnit(char c) => GesText.IsAsciiLower(c) || GesText.IsAsciiUpper(c) || GesText.IsAsciiDigit(c) || c == '_';

    private TokenKind Kind(int token) => token < 0 ? TokenKind.NewLine : _text.Tokens[token].Kind;

    private string Word(int token) => token < 0 ? "" : _text.Word(token);

    private bool Is(int token, string word) => token >= 0 && _text.Tokens[token].Kind == TokenKind.Identifier && _text.Word(token) == word;

    // The word behind the place, so that a call that already has its arguments gets only a name.
    private bool HasArguments => _end < _text.Text.Length && _text.Text[_end] == '(';

    private void Collect()
    {
        var open = GesScriptModel.Enclosing(_text, _before + 1);
        if (Kind(_before) == TokenKind.Dot)
        {
            if (open < 0 && Import() is { } path)
            {
                Import(path);
                return;
            }

            Members();
            return;
        }

        if (open < 0)
        {
            TopLevel();
            return;
        }

        if (_sign == '$')
        {
            Constants(Expected);
            return;
        }

        switch (_text.Tokens[open].Kind)
        {
            case TokenKind.LeftParen when Parentheses(open): return;
            case TokenKind.LeftBracket when Brackets(open): return;
            case TokenKind.LeftBrace when RecordHead(open) >= 0: RecordField(open); return;
        }

        Body(open);
    }

    // Items ---------------------------------------------------------------------------------------------------------------

    private void Add(string label, GesCompletionKind kind, int rank, string? detail = null, string? insert = null, string? snippet = null)
    {
        // An item that the written sign excludes is none.
        if (_sign != '\0' && label[0] != _sign || !_seen.Add(label)) return;
        _items.Add(new GesCompletion(label, kind, insert ?? label, rank) { Detail = string.IsNullOrEmpty(detail) ? null : detail, Snippet = snippet });
    }

    private void Words(int rank, params string[] words)
    {
        foreach (var word in words) Add(word, GesCompletionKind.Keyword, rank);
    }

    // A call with the labels of what it needs.
    private void Call(GesCallForm form, GesCompletionKind kind, int rank, string? prefix = null, string? detail = null)
    {
        var signature = new StringBuilder("(");
        var snippet = new StringBuilder(prefix + form.Name).Append('(');
        var place = 0;
        foreach (var parameter in form.Parameters)
        {
            if (signature.Length > 1) signature.Append(", ");
            signature.Append(parameter.Label == "_" ? "_ " + parameter.Name : parameter.Name);
            if (!parameter.IsRequired)
            {
                signature.Append('?');
                continue;
            }

            if (place > 0) snippet.Append(", ");
            if (parameter.Label != "_") snippet.Append(parameter.Label).Append(": ");
            snippet.Append("${").Append(++place).Append(':').Append(parameter.Name).Append('}');
        }

        signature.Append(')');
        snippet.Append(')');
        var name = prefix + form.Name;
        // Overloads differ in their labels, which then belong to the name in the list.
        var label = name;
        if (_seen.Contains(name))
        {
            label += signature;
            if (_signatures.Remove(name, out var first) && _items.FindIndex(item => item.Label == name) is >= 0 and var index && _seen.Add(name + first)) _items[index] = _items[index] with { Label = name + first };
        }
        else _signatures[name] = signature.ToString();

        Add(label, kind, rank, detail ?? signature.ToString(), name, HasArguments || form.Parameters.Count == 0 && kind == GesCompletionKind.Message ? null : snippet.ToString());
    }

    // `emit` stays in the program and its host, so that the messages with a handler come first there; `publish` also goes out.
    private void Messages(bool isPublish)
    {
        var sent = new HashSet<string>(StringComparer.Ordinal);
        foreach (var message in _model.Imports?.Messages(false) ?? [])
        {
            sent.Add(message.Schema.Name);
            foreach (var form in _model.MessageForms(message.Schema.Name)) Call(form, GesCompletionKind.Message, isPublish ? Expected : Near, detail: Module(message.Schema.Module));
        }

        // A handler of the program also takes what the program itself emits.
        foreach (var name in _model.ScriptMessages())
            if (!sent.Contains(name) && (!isPublish || _model.MessageKey(name) == "s-message:" + name))
                foreach (var form in _model.MessageForms(name)) Call(form, GesCompletionKind.Message, isPublish ? Near : Expected);

        static string? Module(string module) => module.Length == 0 ? null : module;
    }

    private void TypeNames(int rank)
    {
        foreach (var name in _model.TypeNames()) Add(":" + name, GesCompletionKind.Type, rank, _model.TypeKey(name)!.StartsWith("s-", StringComparison.Ordinal) ? null : _model.Schemas.Type(name)?.Source.Syntax.Module);
    }

    private void BuiltInTypes(int rank)
    {
        foreach (var name in Types) Add(":" + name, GesCompletionKind.Type, rank);
    }

    // What stands behind the colon of a field or the `as` of a parameter. A quantity has its unit there, and a failure is no type.
    private void DeclaredTypes(bool isParameter)
    {
        if (isParameter) _seen.Add(":Record");
        TypeNames(Expected);
        Handles(Expected);
        Add(":Quantity", GesCompletionKind.Type, Language, "(unit)", ":Quantity(", ":Quantity(${1:m})");
        _seen.Add(":Failure");
        BuiltInTypes(Language);
    }

    private void Handles(int rank)
    {
        foreach (var name in _model.HandleNames()) Add("@" + name, GesCompletionKind.Handle, rank, _model.Schemas.Handle(name)?.Source.Syntax.Module);
    }

    private void Constants(int rank)
    {
        foreach (var name in _model.ConstantNames()) Add(name, GesCompletionKind.Constant, rank, _model.ConstantText(name));
    }

    private void Extensions(int rank)
    {
        // Only the first part of a namespace; the dot behind it asks for the rest.
        foreach (var space in _model.ExtensionNames())
        {
            var dot = space.IndexOf('.');
            Add(":" + (dot < 0 ? space : space.Substring(0, dot)), GesCompletionKind.Extension, rank, _model.Schemas.Extensions.TryGetValue(space, out var blocks) ? blocks[0].Source.Syntax.Module : null);
        }
    }

    private void Tags(IReadOnlyList<GesShape> expected)
    {
        var isKnown = false;
        foreach (var shape in expected)
            foreach (var tag in shape.Tags ?? [])
            {
                isKnown = true;
                Add("#" + tag.Name, GesCompletionKind.Tag, Expected, shape.Name.Length > 0 ? ":" + shape.Name : null);
            }

        // Without a closed set every tag is possible; those that the program and its imports name are offered where a tag is being written.
        if (isKnown || _sign != '#') return;
        foreach (var shape in expected)
            if (shape.Kind is GesShapeKind.Boolean or GesShapeKind.List or GesShapeKind.Handle) return;
        foreach (var (name, owner) in _model.KnownTags()) Add("#" + name, GesCompletionKind.Tag, owner is null ? Near : Imported, owner);
    }

    // Top level --------------------------------------------------------------------------------------------------------------

    private GesSyntaxNode? Import()
    {
        foreach (var node in _text.Tree.Root.Children)
        {
            if (node.FirstToken > _before || node.EndToken <= _before) continue;
            return Kind(node.FirstToken) == TokenKind.Identifier && Word(node.FirstToken) == "import" ? node : null;
        }

        return null;
    }

    private void TopLevel()
    {
        if (_isStart)
        {
            if (_sign != '\0') return;
            Words(Expected, "constant", "export function", "function", "handle", "on", "predicate", "record");
            if (MayImport(_before + 1)) Words(Expected, "import");
            if (_text.Declarations.Count == 0 && _text.Tree.ModuleName().Length == 0) Words(Expected, "module");
            return;
        }

        // The statement before the place, from its first word.
        var first = _before;
        while (first > 0 && _text.Tokens[first - 1].Kind is not (TokenKind.NewLine or TokenKind.Semicolon or TokenKind.RightBrace)) first--;
        if (Is(first, "import"))
        {
            if (MayImport(first)) ImportAt(first);
            return;
        }

        var previous = Kind(_before);
        switch (_text.Tokens[first].Kind)
        {
            case TokenKind.On:
                if (_before == first)
                {
                    Handlers();
                    return;
                }

                if (previous == TokenKind.Identifier && Word(_before) == "for") Handles(Expected);
                else if (_sign == '#' || previous is TokenKind.Matching or TokenKind.Without) Tags(_model.Expected(_text, _before + 1));
                else if (previous is TokenKind.RightParen or TokenKind.Message or TokenKind.Tag && _sign == '\0')
                {
                    if (first + 1 < _text.Tokens.Count && Word(first + 1) == "changeRequest") Words(Expected, "for");
                    else Words(Expected, previous == TokenKind.Message ? ["as", "matching", "without"] : ["matching", "without"]);
                }

                return;
            case TokenKind.Function or TokenKind.Predicate or TokenKind.Identifier when _before > first:
                if (previous == TokenKind.RightParen && _sign == '\0') Words(Expected, "be");
                else if (first < _before && HasBe(first)) Expression([], first);
                else if (_text.Tokens[first].IsWord("handle")) HandleHead(first);
                else if (Is(first, "export") && _before == first) Words(Expected, "function");
                return;
            case TokenKind.Record:
                if (previous == TokenKind.TypeName && _sign == '\0') Words(Expected, "as");
                return;
            case TokenKind.Constant:
                if (previous == TokenKind.ConstantReference) Words(Expected, "be");
                else if (previous == TokenKind.Be && _sign == '\0') Words(Expected, "false", "infinity", "nothing", "pi", "true");
                return;
        }

        if (Is(first, "export") && _before == first) Words(Expected, "function");
        if (Is(first, "handle")) HandleHead(first);
    }

    private bool HasBe(int first)
    {
        for (var token = first; token <= _before; token++)
            if (GesScriptText.IsOpening(Kind(token))) token = _text.Closing(token);
            else if (Kind(token) == TokenKind.Be) return true;
        return false;
    }

    private void HandleHead(int first)
    {
        switch (Word(_before))
        {
            case "of":
                foreach (var name in _model.RecordNames()) Add(":" + name, GesCompletionKind.Type, Expected);
                return;
            case "by":
                foreach (var name in _model.RootNames(Word(first + 1))) Add("@" + name, GesCompletionKind.Handle, Expected, _model.Schemas.Handle(name)?.Source.Syntax.Module);
                return;
            case "keyed": Words(Expected, "by"); return;
            case "with": Words(Expected, "id", "part"); return;
            case "id" or "part": Words(Expected, ":Number", ":Text"); return;
        }

        if (_sign != '\0') return;
        if (_before == first + 1) Words(Expected, "of");
        else if (Kind(_before) == TokenKind.TypeName) Words(Expected, "keyed by", "with id");
        else if (Kind(_before) == TokenKind.HandleTypeName) Words(Expected, "with part");
    }

    // Behind `on`: the messages that arrive, each with the parameters of its arguments.
    private void Handlers()
    {
        if (_sign != '\0') return;
        foreach (var message in _model.Imports?.Messages(true) ?? [])
        {
            // The host puts the leading arguments in front; of a partial message a handler names what it needs of them.
            var name = message.Schema.Name;
            var parameters = new List<string>();
            if (!message.IsPartial) parameters.AddRange(message.Leading);
            var canBind = true;
            foreach (var argument in _model.Schemas.ArgumentsOf(name))
            {
                canBind &= argument.IsUnlabeled || IsFreeName(argument.Name);
                parameters.Add(argument.IsUnlabeled ? "_ " + argument.Name : argument.Name);
            }

            // No handler can name an argument whose label is a word of the language, such as `to`.
            if (canBind) Add(name, GesCompletionKind.Message, Expected, message.Schema.Module, HasArguments || parameters.Count == 0 ? name : $"{name}({string.Join(", ", parameters)})");
        }

        Words(Language, "initialization");
        Add("changeRequest", GesCompletionKind.Keyword, Language, null, HasArguments ? "changeRequest" : "changeRequest(request)");
        Add("undeliverable", GesCompletionKind.Keyword, Language, null, "undeliverable as ", "undeliverable as ${1:message}");
    }

    // Imports precede all other declarations.
    private bool MayImport(int token)
    {
        foreach (var declaration in _text.Declarations)
            if (declaration.Token < token) return false;
        return true;
    }

    private static bool IsFreeName(string name) => new GesLexer(name).ReadNextToken() is { Kind: TokenKind.Identifier } token && token.End == name.Length;

    // Imports ------------------------------------------------------------------------------------------------------------------

    private void Import(GesSyntaxNode node) => ImportAt(node.FirstToken);

    // An import statement whose first token is known. Everything offered is open to the script.
    private void ImportAt(int first)
    {
        // The path of a module is one name with its dots.
        var source = _text.Text;
        if (_sign == '\0')
            while (_start > 0 && (IsNameUnit(source[_start - 1]) || source[_start - 1] == '.')) _start--;
        else if (_sign == ':' && source.Substring(_start, _offset - _start).Contains('.')) return;
        if (_start > 0 && source[_start - 1] == ':' && _sign == '\0')
        {
            _sign = ':';
            _start--;
        }

        while (_end < source.Length && (IsNameUnit(source[_end]) || source[_end] == '.')) _end++;
        while (_before > first && _text.Tokens[_before].End > _start) _before--;

        var direction = Direction.None;
        if (first + 1 <= _before && Word(first + 1) is "inbound" or "outbound") direction = Word(first + 1) == "inbound" ? Direction.Inbound : Direction.Outbound;
        if (_model.Imports is not { } imports)
        {
            if (_before == first) Words(Expected, "inbound", "outbound");
            return;
        }

        var previous = Word(_before);
        if (previous == "from")
        {
            foreach (var module in imports.VisibleNames(ItemKind.Module, direction, null)) Add(module, GesCompletionKind.Module, Expected);
            return;
        }

        if (Kind(_before) == TokenKind.LeftParen || _text.Tokens[_before].IsWord("leading") || _text.Tokens[_before].IsWord("partial")) return;
        var isItem = _before == first || Kind(_before) == TokenKind.Comma || direction != Direction.None && _before == first + 1;
        if (!isItem)
        {
            if (_sign != '\0') return;
            if (_text.Tokens[_before].IsWord("by")) Words(Expected, "name");
            else if (direction == Direction.None) Words(Expected, "from");
            else Words(Expected, "by name", "from", "leading", "partial");
            return;
        }

        // What already stands in the statement is not offered again, and a module behind it limits the names.
        string? from = null;
        for (var token = first + 1; token < _text.Tokens.Count && _text.Tokens[token].Kind is not (TokenKind.NewLine or TokenKind.Semicolon or TokenKind.EndOfFile); token++)
        {
            if (_text.Tokens[token].Start >= _start && _text.Tokens[token].End <= _end) continue;
            if (!Is(token, "from"))
            {
                _seen.Add(Word(token));
                continue;
            }

            from = "";
            for (token++; token < _text.Tokens.Count && Kind(token) is TokenKind.Identifier or TokenKind.Dot; token++) from += Word(token) is { Length: > 0 } word ? word : ".";
            break;
        }

        if (direction != Direction.None)
        {
            // What comes in another form already, such as with leading arguments, cannot be imported again.
            var taken = new HashSet<GesSchema>();
            foreach (var message in imports.Messages(direction == Direction.Inbound))
                if (message.IsPartial || message.Leading.Count > 0) taken.Add(message.Schema);
            foreach (var name in imports.VisibleNames(ItemKind.Message, direction, from))
                if (imports.FindMessage(name, from) is not { } message || !IsTaken(message, taken)) Add(name, GesCompletionKind.Message, Expected, from is null ? _model.Schemas.Message(name)?.Source.Syntax.Module : null);
            return;
        }

        if (_before == first)
        {
            Words(Expected, "inbound", "outbound");
            if (from is null)
                foreach (var module in imports.VisibleNames(ItemKind.Module, direction, null)) Add(module, GesCompletionKind.Module, Near);
        }

        foreach (var name in imports.VisibleNames(ItemKind.Type, direction, from)) Add(":" + name, GesCompletionKind.Type, Program, _model.Schemas.Type(name)?.Source.Syntax.Module);
        foreach (var name in imports.VisibleNames(ItemKind.Handle, direction, from)) Add("@" + name, GesCompletionKind.Handle, Program, _model.Schemas.Handle(name)?.Source.Syntax.Module);
        foreach (var name in imports.VisibleNames(ItemKind.Extension, direction, from)) Add(":" + name, GesCompletionKind.Extension, Program, _model.Schemas.Extensions.TryGetValue(name, out var blocks) ? blocks[0].Source.Syntax.Module : null);
    }

    private static bool IsTaken(GesSchema message, HashSet<GesSchema> taken)
    {
        if (taken.Contains(message)) return true;
        if (message.Kind != GesSchemaKind.Messages) return false;
        foreach (var member in message.Members)
            if (IsTaken(member, taken)) return true;
        return false;
    }

    // Members ------------------------------------------------------------------------------------------------------------------

    private void Members()
    {
        // The path of an extension.
        var first = _before - 1;
        while (first > 1 && Kind(first - 1) == TokenKind.Dot && Word(first)[..1] != ":") first -= 2;
        if (first >= 0 && Word(first) is [':', >= 'a' and <= 'z', ..])
        {
            if (_sign != '\0') return;
            var path = Word(first).Substring(1);
            for (var token = first + 2; token < _before; token += 2) path += "." + Word(token);
            foreach (var form in _model.ExtensionForms(path, null))
                if (_model.IsImportedExtension(path)) Call(form, form.IsPredicate ? GesCompletionKind.Predicate : GesCompletionKind.Function, Expected);
            foreach (var space in _model.ExtensionNames())
            {
                if (!space.StartsWith(path + ".", StringComparison.Ordinal)) continue;
                var rest = space.Substring(path.Length + 1);
                Add(rest.IndexOf('.') is > 0 and var dot ? rest.Substring(0, dot) : rest, GesCompletionKind.Extension, Near);
            }

            return;
        }

        if (_before < 1 || !GesScriptModel.IsValueEnd(_text, _before - 1)) return;
        var shapes = _model.ShapesBefore(_text, _before);
        var isHandle = shapes.Count == 0;
        foreach (var shape in shapes) isHandle |= shape.Kind == GesShapeKind.Handle;
        if (isHandle)
            foreach (var name in new[] { "@cached", "@id", "@missing", "@part", "@resolved", "@root", "@version" })
                if (shapes.Count > 0 || _sign == '@') Add(name, GesCompletionKind.Field, shapes.Count > 0 ? Program : Unsure);
        foreach (var field in _model.MembersOf(shapes)) Add(field.Name, GesCompletionKind.Field, Expected, field.Detail);
        foreach (var shape in shapes)
            foreach (var part in Parts(shape)) Add(part, GesCompletionKind.Field, Expected);
        if (shapes.Count > 0) return;
        // Nothing is known: the fields of every type that the value may have, each with its types.
        foreach (var (name, owners) in _model.AllFields()) Add(name, GesCompletionKind.Field, Unsure, owners);
    }

    // The parts of spatial values, which no declaration names.
    private static string[] Parts(GesShape shape)
        => shape.Syntax?.Kind switch
        {
            GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector => ["x", "y", "z"],
            _ => shape is { Kind: GesShapeKind.Other, Name: "Point" or "Vector" } ? ["x", "y", "z"] : []
        };

    // Brackets -------------------------------------------------------------------------------------------------------------------

    // The arguments of a call. Gives whether nothing else may stand here.
    private bool Parentheses(int open)
    {
        var previous = Kind(_before);
        var head = open - 1;
        // The head of a declaration: names of its own, and types behind `as`.
        var isDeclaration = head > 0 && (Kind(head - 1) is TokenKind.Function or TokenKind.Predicate or TokenKind.On);
        if (isDeclaration)
        {
            if (previous is TokenKind.As or TokenKind.OperatorCollectionUnion)
            {
                DeclaredTypes(true);
            }
            else if (previous is TokenKind.LeftParen or TokenKind.Comma)
            {
                if (Kind(head - 1) != TokenKind.On || _sign != '\0') return true;
                if (_model.LeadingOf(Word(head)) is { } leading)
                    foreach (var label in leading)
                        if (!HasWord(open, label)) Add(label, GesCompletionKind.Label, Near);
                foreach (var argument in _model.Schemas.ArgumentsOf(_model.MessageKey(Word(head))?.StartsWith("message:", StringComparison.Ordinal) == true ? Word(head) : ""))
                    if (!HasWord(open, argument.Name) && (argument.IsUnlabeled || IsFreeName(argument.Name))) Add(argument.Name, GesCompletionKind.Label, Expected, argument.Detail, argument.IsUnlabeled ? "_ " + argument.Name : argument.Name);
            }
            else if (_sign == '\0' && Kind(_before) == TokenKind.Identifier) Words(Expected, "as");
            return true;
        }

        if (previous is not (TokenKind.LeftParen or TokenKind.Comma)) return false;
        var forms = _model.FormsAt(_text, open);
        if (forms.Count == 0 || _sign != '\0') return false;
        var isTest = head > 0 && Kind(head) == TokenKind.Message && Kind(head - 1) is TokenKind.Is or TokenKind.OperatorNot;
        var written = GesScriptModel.Labels(_text, open, _before + 1);
        var position = written.Count;
        var takesValue = false;
        foreach (var form in forms)
        {
            if (!Fits(form, written)) continue;
            var (from, to) = IsMessage(form) ? Between(form, open, written) : (0, form.Parameters.Count);
            for (var index = from; index < to; index++)
            {
                var parameter = form.Parameters[index];
                if (parameter.Label == "_")
                {
                    takesValue |= index == position;
                    continue;
                }

                if (HasLabel(open, parameter.Label) || form.IsOrdered && index != position) continue;
                if (isTest) Add(parameter.Label, GesCompletionKind.Label, Expected, parameter.Detail);
                else Add(parameter.Label + ":", GesCompletionKind.Label, parameter.IsRequired ? Expected : Near, parameter.Detail, parameter.Label + ": ");
            }
        }

        return isTest || !takesValue && _items.Count > 0;
    }

    private static bool IsMessage(GesCallForm form) => form.Key.StartsWith("message:", StringComparison.Ordinal) || form.Key.StartsWith("s-message:", StringComparison.Ordinal);

    // A receiver takes the labels of a message in their declared order only, so that those between the written ones are left.
    private (int From, int To) Between(GesCallForm form, int open, List<string> written)
    {
        var (from, to) = (0, form.Parameters.Count);
        for (var index = 0; index < form.Parameters.Count; index++)
        {
            var label = form.Parameters[index].Label;
            if (written.Contains(label)) from = index + 1;
            else if (to == form.Parameters.Count && label != "_" && index >= from && HasLabel(open, label)) to = index;
        }

        return (from, to);
    }

    private static bool Fits(GesCallForm form, List<string> written)
    {
        if (!form.IsOrdered) return true;
        if (written.Count >= form.Parameters.Count) return false;
        for (var index = 0; index < written.Count; index++)
            if (form.Parameters[index].Label != written[index]) return false;
        return true;
    }

    // Whether a call already has a label, before or behind the place on its line.
    private bool HasLabel(int open, string label)
    {
        for (var token = open + 1; token + 1 < _text.Tokens.Count; token++)
        {
            var kind = Kind(token);
            if (GesScriptText.IsClosing(kind) || kind is TokenKind.NewLine or TokenKind.Semicolon or TokenKind.Let or TokenKind.Emit) return false;
            if (GesScriptText.IsOpening(kind)) token = _text.Closing(token);
            else if (Word(token) == label && Kind(token + 1) == TokenKind.Colon && _text.Tokens[token].Start != _start) return true;
        }

        return false;
    }

    private bool HasWord(int open, string word)
    {
        for (var token = open + 1; token < _text.Tokens.Count && !GesScriptText.IsClosing(Kind(token)); token++)
            if (Word(token) == word && _text.Tokens[token].Start != _start) return true;
        return false;
    }

    // What stands in square brackets. Gives whether nothing else may stand here.
    private bool Brackets(int open)
    {
        var isSelection = open > 0 && GesScriptModel.IsValueEnd(_text, open - 1);
        var selector = -1;
        for (var token = open + 1; token <= _before; token++)
        {
            if (GesScriptText.IsOpening(Kind(token))) token = _text.Closing(token);
            else if (Word(token) is [':', >= 'a' and <= 'z', ..] && Kind(token + 1) != TokenKind.Dot) selector = token;
        }

        if (_before == open || _before == selector && Word(selector) is ":keys" or ":values" or ":entries" or ":shuffle" or ":reverse" or ":count" or ":first" or ":last" or ":single" or ":distinct" or ":sum" or ":average")
        {
            if (_sign is '\0' or ':')
            {
                var store = open > 0 && StoreBefore(open) is { } name ? _model.IsOwnStore(name) ? OwnStoreSelectors : StoreSelectors : null;
                foreach (var word in _before == open && !isSelection ? CombinedSelectors : _before == open && store is not null ? store : Selectors) Add(":" + word, GesCompletionKind.Keyword, _sign == ':' ? Expected : Near);
            }

            if (_before != open)
            {
                if (_sign == '\0' && Word(selector) == ":distinct") Words(Expected, "by");
                return true;
            }

            if (isSelection && _model.Expected(_text, _before + 1) is { Count: > 0 } keys) Tags(keys);
            return isSelection && _sign == ':';
        }

        if (selector < 0) return false;
        if (_before == selector)
        {
            switch (Word(selector))
            {
                case ":sort": Words(Expected, "ascending", "descending"); return true;
                case ":order" or ":group": Words(Expected, "by"); return true;
                case ":split": Words(Expected, "on"); return true;
                case ":drop": Words(Expected, "first", "highest", "last", "lowest"); return true;
                case ":take": Words(Expected, "first", "full house", "highest", "last", "lowest", "pair", "straight"); return true;
                case ":has": Words(Expected, "full house", "pair", "straight"); return true;
                case ":contains": Words(Near, "all", "any"); return false;
                case ":term" or ":cartesian" or ":lockstep" or ":zip" or ":union" or ":intersect" or ":difference": return false;
                // A new name follows.
                default: return true;
            }
        }

        // The word behind the names of a selector.
        var role = _before >= 0 ? _text.Tree.Roles[_before] : Role.None;
        if (role is not (Role.SelectorBinding or Role.WeightBinding or Role.FoldAccumulator) && !(Kind(_before) == TokenKind.Identifier && (_before == selector + 1 || Kind(_before - 1) == TokenKind.Comma && Word(selector) is not (":contains" or ":term"))))
        {
            if (Is(_before, "by") && _before == selector + 1) return true;
            if (_sign == '\0' && Word(selector) == ":order" && GesScriptModel.IsValueEnd(_text, _before)) Words(Expected, "ascending", "descending");
            return false;
        }

        if (_sign != '\0') return true;
        switch (Word(selector))
        {
            case ":filter" or ":any" or ":all" or ":count" or ":first" or ":last" or ":single" or ":choose": Words(Expected, "where"); return true;
            case ":map": Words(Expected, "by"); return true;
            case ":fold" when Word(_before - 1) == ":fold": Words(Expected, "be"); return true;
            case ":contains" or ":term" or ":union" or ":zip" or ":cartesian" or ":lockstep" or ":intersect" or ":difference": return false;
            default: return true;
        }
    }

    private string? StoreBefore(int open)
    {
        var token = open - 1;
        if (Kind(token) == TokenKind.RightParen) token = _text.Opening(token) - 1;
        return token >= 0 && Kind(token) == TokenKind.HandleTypeName ? GesScriptModel.SplitHandle(Word(token)).Name : null;
    }

    // Records --------------------------------------------------------------------------------------------------------------------

    // The `record` that a brace belongs to, or -1.
    private int RecordHead(int open)
    {
        if (open < 2 || Kind(open - 1) != TokenKind.As) return -1;
        return Kind(open - 2) == TokenKind.TypeName && open > 2 && Kind(open - 3) == TokenKind.Record ? open - 3 : -1;
    }

    private void RecordField(int open)
    {
        if (_isStart || Kind(_before) == TokenKind.Comma) return;
        // The name of a field, its type, and what follows the type.
        var first = _before;
        while (first > open + 1 && Kind(first - 1) is not (TokenKind.NewLine or TokenKind.Comma)) first--;
        var colon = first;
        while (colon <= _before && Kind(colon) != TokenKind.Colon) colon++;
        if (colon > _before) return;
        if (_before == colon || Kind(_before) == TokenKind.OperatorCollectionUnion)
        {
            DeclaredTypes(false);
            return;
        }

        for (var token = colon + 1; token <= _before; token++)
            if (Kind(token) == TokenKind.Default || Is(token, "by") || Is(token, "between"))
            {
                Expression([], token);
                return;
            }

        if (_sign != '\0') return;
        if (Is(_before, "computed")) Words(Expected, "by");
        else if (Is(_before, "clamped")) Words(Expected, "between");
        else Words(Expected, "clamped between", "computed by", "default");
    }

    // Statements -------------------------------------------------------------------------------------------------------------------

    private void Body(int open)
    {
        var (inFunction, inTransaction, inRequest) = Surroundings();
        if (_isStart)
        {
            if (_sign == '\0')
            {
                if (Kind(_before) == TokenKind.RightBrace && !IsNewLine()) Words(Expected, "else");
                Words(Near, "for", "if", "let", "random with", "try");
                if (inFunction) Words(Near, "fail", "return");
                else if (inTransaction) Words(Near, "add", "append", "lower", "raise", "remove", "scale", "set", "subtract");
                else Words(Near, "cancel", "emit", "publish", "subscribe", "transaction", "unsubscribe");
                if (inRequest && !inTransaction) Words(Near, "accept", "refuse", "reject");
            }

            Callables(Program);
            Variables([], Program);
            if (_sign == ':') Extensions(Imported);
            if (_sign == '@' && inTransaction) Handles(Expected);
            return;
        }

        // The first token of the statement in these brackets.
        var first = _before;
        while (first > open + 1 && Kind(first - 1) is not (TokenKind.NewLine or TokenKind.Semicolon or TokenKind.LeftBrace))
        {
            first--;
            if (GesScriptText.IsClosing(Kind(first))) first = Math.Max(_text.Opening(first), open + 1);
        }

        var previous = Kind(_before);
        switch (previous)
        {
            case TokenKind.Let or TokenKind.For: return;
            case TokenKind.Emit or TokenKind.Publish: Send(previous == TokenKind.Publish); return;
            case TokenKind.Matching or TokenKind.Without: Tags(_model.Expected(_text, _before + 1)); return;
        }

        if (previous == TokenKind.With && (_sign == '#' || _sign == '\0') && Kind(first) is TokenKind.Emit or TokenKind.Publish) Tags(_model.Expected(_text, _before + 1));
        if (_before > 0 && Kind(_before - 1) == TokenKind.Let && _sign == '\0')
        {
            Words(Expected, "be");
            return;
        }

        if (_before > 0 && Kind(_before - 1) == TokenKind.For && _sign == '\0')
        {
            Words(Expected, "from", "in");
            return;
        }

        if (Is(_before, "subscribe") || Is(_before, "unsubscribe") || Is(_before, "set") || Is(_before, "remove"))
        {
            Handles(Expected);
            Variables([], Expected);
            return;
        }

        if (inTransaction && previous == TokenKind.Identifier && _before == first && _sign == '\0' && Word(first) is "scale" or "raise" or "lower")
        {
            Handles(Expected);
            Variables([], Expected);
            return;
        }

        Expression(_model.Expected(_text, _before + 1), first);

        bool IsNewLine()
        {
            for (var index = _text.Tokens[_before].End; index < _start; index++)
                if (GesText.IsLineBreak(_text.Text[index])) return true;
            return false;
        }
    }

    private (bool InFunction, bool InTransaction, bool InRequest) Surroundings()
    {
        var inTransaction = false;
        var open = _before + 1;
        while ((open = GesScriptModel.Enclosing(_text, open)) >= 0)
        {
            if (Kind(open) != TokenKind.LeftBrace) continue;
            var head = open - 1;
            while (head >= 0 && Kind(head) is not (TokenKind.NewLine or TokenKind.Semicolon or TokenKind.LeftBrace or TokenKind.RightBrace or TokenKind.Transaction)) head--;
            inTransaction |= Kind(head) == TokenKind.Transaction;
            if (GesScriptModel.Enclosing(_text, open) >= 0) continue;
            for (head = Math.Max(head, 0); head < open; head++)
            {
                if (Kind(head) is TokenKind.Function or TokenKind.Predicate) return (true, inTransaction, false);
                if (Kind(head) == TokenKind.On) return (false, inTransaction, Word(head + 1) == "changeRequest");
            }
        }

        return (false, inTransaction, false);
    }

    // Behind `emit` and `publish`: the messages that go out.
    private void Send(bool isPublish)
    {
        if (_sign != '\0') return;
        Messages(isPublish);
        // A name that holds something else is nothing to send.
        foreach (var (binding, shapes) in Visible(isHere: true))
        {
            var isMessage = shapes.Count == 0;
            foreach (var shape in shapes) isMessage |= shape.Kind is GesShapeKind.Message or GesShapeKind.Other;
            if (isMessage) Add(binding.Name, GesCompletionKind.Variable, Program, GesScriptModel.Describe(shapes));
        }

        Words(Language, "after", "every");
    }

    // Expressions ------------------------------------------------------------------------------------------------------------------

    private void Expression(IReadOnlyList<GesShape> expected, int first)
    {
        var previous = Kind(_before);
        if (_before >= first && GesScriptModel.IsValueEnd(_text, _before) && !_isStart)
        {
            if (_sign != '\0' || IsNewLineBefore()) return;
            Behind(first);
            return;
        }

        if (previous is TokenKind.As or TokenKind.Is || previous == TokenKind.OperatorNot && _before > 0 && Kind(_before - 1) == TokenKind.Is || previous == TokenKind.OperatorCollectionUnion && Kind(_before - 1) is TokenKind.HandleTypeName)
        {
            TypeNames(Expected);
            if (previous == TokenKind.As)
            {
                // A value becomes no handle, and a record of no type is none.
                _seen.Add(":Failure");
                _seen.Add(":Record");
                BuiltInTypes(Near);
                return;
            }

            Handles(Expected);
            BuiltInTypes(Language);
            Tags(expected);
            if (_sign == ':') Extensions(Imported);
            if (_sign != '\0') return;
            if (previous == TokenKind.Is) Words(Near, "not");
            Words(Language, "at least", "at most", "between", "empty", "failure", "fractional", "integer", "less than", "more than", "nothing", "numeric");
            foreach (var form in _model.CallableForms())
                if (form.IsPredicate && form.Parameters is [{ Label: "_" }]) Add(form.Name, GesCompletionKind.Predicate, Program, null, form.Name);
            foreach (var name in _model.MessageNames(true))
                foreach (var form in _model.MessageForms(name))
                {
                    var labels = new List<string>();
                    if (form.Key == "message:" + name && _model.LeadingOf(name) is { } leading) labels.AddRange(leading);
                    foreach (var parameter in form.Parameters) labels.Add(parameter.Label);
                    if (labels.TrueForAll(label => label == "_" || IsFreeName(label))) Add(name, GesCompletionKind.Message, Program, null, HasArguments || labels.Count == 0 ? name : $"{name}({string.Join(", ", labels)})");
                }
            return;
        }

        // Behind words of the grammar whose next word is fixed or new.
        if (_before >= 0 && _text.Tree.Roles[_before] == Role.Keyword && Word(_before) is "computed" or "clamped") return;

        foreach (var shape in expected)
            if (shape.Kind == GesShapeKind.Boolean) Words(Expected, "false", "true");
        Tags(expected);
        switch (_sign)
        {
            case '#': return;
            case '$': Constants(Expected); return;
            case '@': Handles(Expected); return;
            case ':':
                ConstructorNames(expected);
                Extensions(Imported);
                foreach (var name in Constructors) Add(":" + name, GesCompletionKind.Type, Language);
                return;
        }

        Variables(expected, Near);
        Callables(Program);
        Constants(Program);
        ConstructorNames(expected);
        Extensions(Imported);
        foreach (var shape in expected)
            if (shape.Kind == GesShapeKind.Handle && _model.IsOwnStore(shape.Name)) Add("@" + shape.Name, GesCompletionKind.Handle, Expected);
        Words(Language, Operands);
        if (previous is TokenKind.If or TokenKind.Semicolon) Words(Language, "let");
        if (previous == TokenKind.Be && _before > 1 && Kind(_before - 2) == TokenKind.Let) Words(Language, "emit", "publish", "transaction");
    }

    private bool IsNewLineBefore() => Kind(_before) == TokenKind.NewLine;

    private void ConstructorNames(IReadOnlyList<GesShape> expected)
    {
        foreach (var name in _model.TypeNames())
            foreach (var form in _model.ConstructorForms(name))
            {
                var rank = Program;
                foreach (var shape in expected)
                    if (shape.Kind == GesShapeKind.Type && shape.Name == name) rank = Expected;
                Call(form, GesCompletionKind.Type, rank);
            }
    }

    private void Variables(IReadOnlyList<GesShape> expected, int rank)
    {
        if (_sign != '\0') return;
        foreach (var (binding, shapes) in Visible(expected.Count > 0))
            Add(binding.Name, GesCompletionKind.Variable, IsExpected(shapes, expected) ? Expected : rank, GesScriptModel.Describe(shapes));
    }

    // The names of the scopes around the place with their types, those that a guard gives here if `isHere`.
    private IEnumerable<(GesBinding Binding, IReadOnlyList<GesShape> Shapes)> Visible(bool isHere)
    {
        var token = _before + 1;
        foreach (var binding in _text.Bindings)
            if (binding.From <= token && token < binding.To && _text.Tokens[binding.Token].Start != _start) yield return (binding, isHere ? _model.ShapesAt(_text, binding, token) : _model.ShapesOf(_text, binding));
    }

    private static bool IsExpected(IReadOnlyList<GesShape> shapes, IReadOnlyList<GesShape> expected)
    {
        foreach (var shape in shapes)
            foreach (var other in expected)
                if (shape.Kind == other.Kind && shape.Kind != GesShapeKind.Other && (shape.Name == other.Name || other.Name.Length == 0)) return true;
        return false;
    }

    private void Callables(int rank)
    {
        if (_sign != '\0') return;
        foreach (var form in _model.CallableForms())
            if (!form.IsExported) Call(form, form.IsPredicate ? GesCompletionKind.Predicate : GesCompletionKind.Function, rank);
    }

    // The words that go on behind a complete value.
    private void Behind(int first)
    {
        var word = Word(first);
        var has = new HashSet<string>(StringComparer.Ordinal);
        for (var token = first; token <= _before; token++)
        {
            if (GesScriptText.IsOpening(Kind(token))) token = _text.Closing(token);
            else has.Add(Word(token));
        }

        switch (word)
        {
            case "emit" or "publish" when !has.Contains("with"): Words(Expected, "with"); break;
            case "set" or "add" or "append" when !has.Contains("to"): Words(Expected, "to"); break;
            case "subtract" when !has.Contains("from"): Words(Expected, "from"); break;
            case "scale" when !has.Contains("by"): Words(Expected, "by"); break;
            case "raise" when !has.Contains("to"): Words(Expected, "to at least"); break;
            case "lower" when !has.Contains("to"): Words(Expected, "to at most"); break;
            case "fail" when !has.Contains("with"): Words(Expected, "with"); break;
            case "refuse": Words(Expected, has.Contains("at") ? ["with"] : ["at", "with"]); return;
            case "try" when !has.Contains("on"): Words(Expected, "on failure"); break;
        }

        // A message that is sent is no operand.
        if (word is "emit" or "publish" && Kind(_before) is TokenKind.Message or TokenKind.RightParen && has.Count <= 3) return;
        if (has.Contains("when")) Words(Near, "otherwise");
        if (has.Contains("from") && !has.Contains("to")) Words(Expected, "to");
        else if (has.Contains("from") && has.Contains("to") && word is not "subtract") Words(Near, "step");
        Words(Near, Operators);
    }
}
