// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;
using NodeKind = GameEventScript.Syntax.GesSyntaxNodeKind;
using Role = GameEventScript.Syntax.GesSyntaxRole;
using TokenKind = GameEventScript.Syntax.GesTokenKind;

namespace GameEventScript.Editing;

// The names of a script, what may be called, which tests hold at a place and what is expected there.
internal sealed partial class GesScriptModel
{
    private readonly Dictionary<GesScriptText, List<GesEditName>> _names = [];
    private HashSet<string>? _modules;

    // The names of a script in their order, without those whose meaning is not known. A parameter of a handler is also the label of a message
    // argument and stands there twice, first as the local name.
    internal IReadOnlyList<GesEditName> NamesOf(GesScriptText text)
    {
        if (_names.TryGetValue(text, out var names)) return names;
        names = [];
        for (var token = 0; token < text.Tokens.Count; token++) Add(names, text, token);
        names.Sort((left, right) => left.Start != right.Start ? left.Start.CompareTo(right.Start) : right.IsDeclaration.CompareTo(left.IsDeclaration));
        return _names[text] = names;
    }

    // The names at one place, without those of the whole script.
    internal List<GesEditName> NamesAt(GesScriptText text, int offset)
    {
        var names = new List<GesEditName>();
        var token = text.TokenAt(offset);
        // A namespace is one name over several tokens, which its first one gives.
        for (var index = Math.Max(0, token - 1 - 16); index <= token && index < text.Tokens.Count; index++)
            if (index >= token - 1 || text.Word(index) is [':', >= 'a' and <= 'z', ..] || text.Word(index) is "import" or "from") Add(names, text, index);
        names.RemoveAll(name => offset < name.Start || offset > name.End);
        // At the border of two names the one that begins counts.
        names.Sort((left, right) => left.Start != right.Start ? right.Start.CompareTo(left.Start) : right.IsDeclaration.CompareTo(left.IsDeclaration));
        return names;
    }

    private void Add(List<GesEditName> names, GesScriptText text, int token)
    {
        var (kind, role, word) = (text.Tokens[token].Kind, text.Tree.Roles[token], text.Word(token));
        switch (kind)
        {
            case TokenKind.Message: Name(MessageKey(word), role == Role.MessageName && _handlers.TryGetValue(word, out var handlers) && handlers.Exists(handler => handler.Source == text && handler.Declaration.Token == token)); return;
            case TokenKind.ConstantReference:
                if (_constants.TryGetValue(word, out var constant)) Name("s-constant:" + word, constant.Source == text && constant.Token == token);
                return;
            case TokenKind.TypeName: Name(TypeKey(word.Substring(1)), _records.TryGetValue(word.Substring(1), out var record) && record.Token == token && _owners[word] == text); return;
            case TokenKind.HandleTypeName:
                var (handle, projection) = SplitHandle(word);
                var start = text.Tokens[token].Start;
                Part(start, handle.Length + 1, HandleKey(handle), _stores.TryGetValue(handle, out var store) && store.Token == token && _owners["@" + handle] == text);
                if (projection.Length > 0) Part(start + word.IndexOf(':'), projection.Length + 1, TypeKey(projection), false);
                return;
            case TokenKind.Tag:
                if (GesSchemaIndex.TagOf(Expected(text, token), word.Substring(1)) is { } tag) Name(tag.Key);
                return;
        }

        if (word.Length > 1 && word[0] == ':' && GesText.IsAsciiLower(word[1]))
        {
            // The namespace of an extension reaches to the last dot of a call and over the whole path of an import.
            var end = token;
            while (end + 2 < text.Tokens.Count && text.Tokens[end + 1].Kind == TokenKind.Dot && IsWord(text.Tokens[end + 2].Text)) end += 2;
            var isImport = Import(text, token) is not null;
            if (!isImport && end == token) return;
            if (!isImport) end -= 2;
            var space = text.Text.Substring(text.Tokens[token].Start + 1, text.Tokens[end].End - text.Tokens[token].Start - 1);
            if (_extensions.Contains(space)) names.Add(new GesEditName(text.Tokens[token].Start, text.Tokens[end].End, "extension:" + space));
            return;
        }

        if (word.Length == 0) return;
        switch (role)
        {
            case Role.LetBinding or Role.ConditionBinding or Role.LoopBinding or Role.SelectorBinding or Role.WeightBinding or Role.FoldAccumulator or Role.GeneratedBinding or Role.WatchBinding or Role.FailureBinding or Role.AssemblyDeclaration:
                Name(LocalKey(text, token), true);
                return;
            case Role.Field or Role.UnlabeledField: Name(FieldKey(text, token), true); return;
            case Role.Parameter or Role.UnlabeledParameter:
                Name(LocalKey(text, token), true);
                if (role == Role.Parameter && HandlerOf(text, token) is { } handler)
                    Name(_inbound.ContainsKey(handler.Name) ? GesSchemaIndex.Find(Schemas.ArgumentsOf(handler.Name), word)?.Key : LabelKey(handler.Name, word), !_inbound.ContainsKey(handler.Name));
                return;
            case Role.Callable:
                foreach (var declaration in text.Declarations)
                    if (declaration.Token == token) Name(CallableKey(declaration), true);
                return;
            case Role.ArgumentLabel: Name(ArgumentKey(text, token)); return;
            case Role.Member:
                if (Extension(text, token) is { } path) Name(FunctionKey(text, path, token));
                else if (text.Tokens[token - 1].Kind == TokenKind.Dot) Name(MemberOf(ShapesBefore(text, token - 1), word)?.Key);
                return;
            case Role.Keyword: break;
            case Role.CallTarget or Role.PredicateTarget or Role.Variable:
                // A call names a function or predicate also where a binding has the same name.
                if (role != Role.Variable && _callables.TryGetValue(word, out var found)) Name(CallKey(text, token, found));
                else if (text.Binding(word, token) is { } binding) Name(BindingKey(text, binding));
                return;
            default:
                if (kind != TokenKind.Identifier && !IsWord(word)) return;
                if (Extension(text, token) is { } call && Import(text, token) is null) Name(FunctionKey(text, call, token));
                break;
        }

        // The module of an import, one name over several tokens.
        if (word is not ("import" or "from") || Import(text, token) is not { } import || token + 1 >= import.EndToken || text.Tokens[token + 1].Kind != TokenKind.Identifier || text.Tree.Roles[token + 1] == Role.Keyword) return;
        var last = token + 1;
        while (last + 2 < import.EndToken && text.Tokens[last + 1].Kind == TokenKind.Dot) last += 2;
        var module = text.Text.Substring(text.Tokens[token + 1].Start, text.Tokens[last].End - text.Tokens[token + 1].Start);
        if (IsVisibleModule(module)) names.Add(new GesEditName(text.Tokens[token + 1].Start, text.Tokens[last].End, "module:" + module));
        return;

        void Name(string? key, bool isDeclaration = false) => Part(text.Tokens[token].Start, text.Tokens[token].End - text.Tokens[token].Start, key, isDeclaration);

        void Part(int start, int length, string? key, bool isDeclaration)
        {
            if (key is not null) names.Add(new GesEditName(start, start + length, key, isDeclaration));
        }
    }

    private static bool IsWord(string word) => word.Length > 0 && GesText.IsAsciiLower(word[0]);

    private static GesSyntaxNode? Import(GesScriptText text, int token)
    {
        foreach (var node in text.Tree.Root.Children)
            if (node.FirstToken <= token && token < node.EndToken) return node.Kind == NodeKind.ImportDeclaration ? node : null;
        return null;
    }

    private bool IsVisibleModule(string module)
        => (_modules ??= Imports is null ? [] : [.. Imports.VisibleNames(GesImportItemKind.Module, GesImportDirection.None, null)]).Contains(module);

    private static string LabelKey(string message, string label) => $"s-label:{message}|{label}";

    private static string? FieldKey(GesScriptText text, int token)
    {
        foreach (var declaration in text.Declarations)
            if (declaration.Kind == NodeKind.RecordDefinition && declaration.Node.FirstToken <= token && token < declaration.Node.EndToken) return $"s-field:{declaration.Name}.{text.Word(token)}";
        return null;
    }

    internal static string BindingKey(GesScriptText text, GesBinding binding) => binding.Role == Role.Field ? FieldKey(text, binding.Token) ?? LocalKey(text, binding.Token) : LocalKey(text, binding.Token);

    private static GesScriptDeclaration? HandlerOf(GesScriptText text, int token)
    {
        foreach (var declaration in text.Declarations)
            if (declaration.Kind == NodeKind.EventHandler && declaration.Node.FirstToken <= token && token < declaration.Node.EndToken) return declaration;
        return null;
    }

    private string? ArgumentKey(GesScriptText text, int token)
    {
        var open = Enclosing(text, token);
        // A call of an extension without parentheses: `:math.distance from: a to: b`.
        if (open < 0 || text.Tokens[open].Kind != TokenKind.LeftParen) return null;
        var forms = FormsAt(text, open);
        string? key = null;
        if (Matching(text, open, forms) is { } form) forms = [form];
        foreach (var candidate in forms)
            foreach (var parameter in candidate.Parameters)
            {
                if (parameter.Label != text.Word(token)) continue;
                if (key is not null && key != parameter.Key) return null;
                key = parameter.Key;
            }

        return key;
    }

    private string? CallKey(GesScriptText text, int token, List<(GesScriptText Source, GesScriptDeclaration Declaration)> found)
    {
        if (text.Tokens[token + 1].Kind == TokenKind.LeftParen && text.Tree.Roles[token] != Role.PredicateTarget) return Matching(text, token + 1, FormsOf(found))?.Key;
        // `is ready` and `unit is alive`, which has one argument without a label.
        var before = token - 1;
        while (before > 0 && text.Tokens[before].Kind is TokenKind.Is or TokenKind.OperatorNot) before--;
        var count = before >= 0 && IsValueEnd(text, before) ? 1 : 0;
        string? key = null;
        foreach (var (_, declaration) in found)
        {
            if (declaration.Parameters.Count != count || declaration.Kind != NodeKind.PredicateDefinition) continue;
            if (key is not null) return null;
            key = CallableKey(declaration);
        }

        return key;
    }

    private string? FunctionKey(GesScriptText text, (string Space, string Name, int Start) path, int token)
    {
        if (!_extensions.Contains(path.Space)) return null;
        var forms = ExtensionForms(path.Space, path.Name);
        return text.Tokens[token + 1].Kind == TokenKind.LeftParen ? Matching(text, token + 1, forms)?.Key : forms.Count == 1 ? forms[0].Key : null;
    }

    // Calls ------------------------------------------------------------------------------------------------------------

    // The bracket that a token stands in, or -1. Words that begin a statement or declaration stand in braces only, so that an older bracket
    // without its end says nothing about them.
    internal static int Enclosing(GesScriptText text, int token)
    {
        var isStatement = false;
        for (token--; token >= 0; token--)
        {
            var kind = text.Tokens[token].Kind;
            if (GesScriptText.IsClosing(kind)) token = text.Opening(token);
            else if (kind == TokenKind.LeftBrace || GesScriptText.IsOpening(kind) && !isStatement) return token;
            else if (kind is TokenKind.Let or TokenKind.If or TokenKind.On or TokenKind.Function or TokenKind.Predicate or TokenKind.Record or TokenKind.Constant) isStatement = true;
        }

        return -1;
    }

    // What may be called with the parenthesis at a token.
    internal IReadOnlyList<GesCallForm> FormsAt(GesScriptText text, int open)
    {
        if (open < 1) return [];
        var head = open - 1;
        var word = text.Word(head);
        switch (text.Tokens[head].Kind)
        {
            case TokenKind.Message: return MessageForms(word);
            case TokenKind.TypeName: return ConstructorForms(word.Substring(1));
            case TokenKind.HandleTypeName: return [];
        }

        if (text.Tree.Roles[head] == Role.Keyword || !IsWord(word)) return [];
        if (Extension(text, head) is { } path) return _extensions.Contains(path.Space) ? ExtensionForms(path.Space, path.Name) : [];
        return text.Tokens[Math.Max(head - 1, 0)].Kind != TokenKind.Dot && _callables.TryGetValue(word, out var found) ? FormsOf(found) : [];
    }

    internal IReadOnlyList<GesCallForm> MessageForms(string name)
    {
        if ((_inbound.ContainsKey(name) || _outbound.Contains(name)) && Schemas.Message(name) is not null)
            return [new GesCallForm("message:" + name, name, Parameters(Schemas.ArgumentsOf(name)))];
        var result = new List<GesCallForm>();
        if (!_handlers.TryGetValue(name, out var handlers)) return result;
        foreach (var (source, handler) in handlers)
        {
            var parameters = new List<GesCallParameter>();
            foreach (var parameter in handler.Parameters)
                parameters.Add(new GesCallParameter(parameter.Label, parameter.Name, parameter.IsLabeled ? LabelKey(name, parameter.Name) : null, TypeShapes(source, parameter.TypeStart, parameter.TypeEnd), true, TypeText(source, parameter)));
            if (!result.Exists(known => HasLabels(known, parameters))) result.Add(new GesCallForm("s-message:" + name, name, parameters) { IsOrdered = true });
        }

        return result;
    }

    private static bool HasLabels(GesCallForm form, List<GesCallParameter> parameters)
    {
        if (form.Parameters.Count != parameters.Count) return false;
        for (var index = 0; index < parameters.Count; index++)
            if (form.Parameters[index].Label != parameters[index].Label) return false;
        return true;
    }

    private static string TypeText(GesScriptText source, GesScriptParameter parameter)
        => parameter.TypeStart >= parameter.TypeEnd ? "" : source.Text.Substring(source.Tokens[parameter.TypeStart].Start, source.Tokens[parameter.TypeEnd - 1].End - source.Tokens[parameter.TypeStart].Start);

    private List<GesCallParameter> Parameters(IReadOnlyList<GesFieldInfo> fields)
    {
        var result = new List<GesCallParameter>(fields.Count);
        foreach (var field in fields)
            if (!field.IsComputed) result.Add(new GesCallParameter(field.IsUnlabeled ? "_" : field.Name, field.Name, field.Key, ShapesOf(field), !field.IsOptional, field.Detail));
        return result;
    }

    internal IReadOnlyList<GesCallForm> ConstructorForms(string name)
    {
        if (RecordFields(name) is { } fields) return [new GesCallForm("s-record:" + name, ":" + name, Parameters(fields))];
        if (!_types.Contains(name) || Schemas.Type(name) is not { Syntax.Kind: GesSchemaDeclarationKind.External } external) return [];
        var result = new List<GesCallForm>();
        var known = Schemas.FieldsOfType(name);
        foreach (var constructor in external.Syntax.Constructors)
        {
            var parameters = new List<GesCallParameter>();
            foreach (var argument in constructor.Arguments)
            {
                var field = GesSchemaIndex.Find(known, argument.Name);
                var shapes = argument.Alternatives.Length > 0 ? Schemas.ShapesOf(argument.Alternatives, external.Source, name) : field is null ? [] : ShapesOf(field);
                parameters.Add(new GesCallParameter(argument.Name, argument.Name, field?.Key, shapes, true, field?.Detail ?? ""));
            }

            result.Add(new GesCallForm("type:" + name, ":" + name, parameters));
        }

        return result;
    }

    internal List<GesCallForm> ExtensionForms(string space, string? name)
    {
        var result = new List<GesCallForm>();
        foreach (var (block, member) in Schemas.Members(space, name))
        {
            var key = GesSchemaIndex.MemberKey(block, member);
            var parameters = new List<GesCallParameter>();
            foreach (var argument in member.Arguments)
                parameters.Add(new GesCallParameter(argument.Unlabeled ? "_" : argument.Name, argument.Name, $"parameterOf:{key}|{argument.Name}", Schemas.ShapesOf(argument.Alternatives, block.Source), true, ""));
            result.Add(new GesCallForm(key, member.Name, parameters) { IsOrdered = true, IsPredicate = member.IsPredicate });
        }

        return result;
    }

    // Every function and predicate of the scripts.
    internal IEnumerable<GesCallForm> CallableForms()
    {
        foreach (var found in _callables.Values)
            foreach (var form in FormsOf(found)) yield return form;
    }

    private List<GesCallForm> FormsOf(List<(GesScriptText Source, GesScriptDeclaration Declaration)> found)
    {
        var result = new List<GesCallForm>(found.Count);
        foreach (var (source, declaration) in found)
        {
            var parameters = new List<GesCallParameter>();
            foreach (var parameter in declaration.Parameters)
                parameters.Add(new GesCallParameter(parameter.Label, parameter.Name, LocalKey(source, parameter.Token), TypeShapes(source, parameter.TypeStart, parameter.TypeEnd), true, TypeText(source, parameter)));
            result.Add(new GesCallForm(CallableKey(declaration), declaration.Name, parameters) { IsOrdered = true, IsPredicate = declaration.Kind == NodeKind.PredicateDefinition, IsExported = source.Tokens[declaration.Node.FirstToken].IsWord("export") });
        }

        return result;
    }

    // The labels that a call has in front of each argument, `_` without one.
    internal static List<string> Labels(GesScriptText text, int open, int until = int.MaxValue)
    {
        var result = new List<string>();
        var close = Math.Min(text.Closing(open), until);
        for (var token = open + 1; token < close; token++)
        {
            while (token < close && text.Tokens[token].Kind is TokenKind.NewLine) token++;
            if (token >= close) break;
            result.Add(token + 1 < close && text.Tokens[token + 1].Kind == TokenKind.Colon ? text.Word(token) : "_");
            while (token < close && text.Tokens[token].Kind != TokenKind.Comma)
                if (GesScriptText.IsOpening(text.Tokens[token].Kind)) token = text.Closing(token) + 1;
                else token++;
        }

        return result;
    }

    // The form that a call has by its labels. A single form also answers for a call that does not fit it yet.
    private static GesCallForm? Matching(GesScriptText text, int open, IReadOnlyList<GesCallForm> forms)
    {
        if (forms.Count <= 1) return forms.Count == 0 ? null : forms[0];
        var labels = Labels(text, open);
        GesCallForm? found = null;
        foreach (var form in forms)
        {
            if (form.Parameters.Count != labels.Count) continue;
            var fits = true;
            for (var index = 0; fits && index < labels.Count; index++)
            {
                fits = false;
                if (form.IsOrdered) fits = form.Parameters[index].Label == labels[index];
                else
                    foreach (var parameter in form.Parameters) fits |= parameter.Label == labels[index];
            }

            if (!fits) continue;
            if (found is not null) return null;
            found = form;
        }

        return found;
    }

    // Tests ------------------------------------------------------------------------------------------------------------

    // What tests around a place prove for a name: an enclosing `if`, the left side of an `and`, or the condition of a choice.
    private IReadOnlyList<GesShape>? Narrowed(GesScriptText text, GesBinding binding, int token)
    {
        var name = binding.Name;
        // To the left, as long as every step is an `and`; an operand of anything else says nothing about the other.
        for (var index = token - 1; index > binding.Token; index--)
        {
            var kind = text.Tokens[index].Kind;
            if (GesScriptText.IsClosing(kind)) index = text.Opening(index);
            else if (kind is TokenKind.LeftBrace or TokenKind.NewLine or TokenKind.Semicolon or TokenKind.If or TokenKind.Let) break;
            else if (kind == TokenKind.OperatorAnd || text.Tree.Roles[index] == Role.Keyword && text.Word(index) == "then")
            {
                if (Proof(text, index, name) is { } proved) return proved;
            }
            else if (kind is TokenKind.OperatorOr or TokenKind.OperatorXor or TokenKind.OperatorImplication or TokenKind.Default or TokenKind.When or TokenKind.Otherwise or TokenKind.Comma)
            {
                index = Enclosing(text, index);
                if (index < 0 || text.Tokens[index].Kind == TokenKind.LeftBrace) break;
            }
        }

        // To the right, the condition of the value before its `when`.
        for (var index = token + 1; index < text.Tokens.Count; index++)
        {
            var kind = text.Tokens[index].Kind;
            if (GesScriptText.IsOpening(kind)) index = kind == TokenKind.LeftBrace ? text.Tokens.Count : text.Closing(index);
            else if (kind is TokenKind.RightBrace or TokenKind.NewLine or TokenKind.Semicolon or TokenKind.Otherwise or TokenKind.ProjectionArrow || kind == TokenKind.Comma && Enclosing(text, index) == Enclosing(text, token)) break;
            else if (kind == TokenKind.When)
            {
                var end = index + 1;
                while (end < text.Tokens.Count && text.Tokens[end].Kind is not (TokenKind.Comma or TokenKind.Otherwise or TokenKind.EndOfFile) && !GesScriptText.IsClosing(text.Tokens[end].Kind))
                    end = GesScriptText.IsOpening(text.Tokens[end].Kind) ? text.Closing(end) + 1 : end + 1;
                if (ProofIn(text, index + 1, end, name) is { } proved) return proved;
                break;
            }
        }

        // The conditions of the `if` statements around the place, the innermost first.
        var around = text.Around(token);
        for (var index = around.Count - 1; index >= 0; index--)
        {
            if (around[index].Kind != NodeKind.IfStatement || around[index].FirstToken < binding.Token) continue;
            if (index + 1 < around.Count && around[index + 1].Kind == NodeKind.ElseClause) continue;
            foreach (var child in around[index].Children)
                if (child.Kind == NodeKind.IfCondition && child.EndToken <= token && ProofIn(text, child.FirstToken, child.EndToken, name) is { } proved) return proved;
        }

        return null;
    }

    private IReadOnlyList<GesShape>? ProofIn(GesScriptText text, int start, int end, string name)
    {
        while (end > start && text.Tokens[end - 1].Kind is TokenKind.NewLine or TokenKind.Semicolon) end--;
        IReadOnlyList<GesShape>? found = null;
        for (var token = start; token <= end; token++)
        {
            var kind = token == end ? TokenKind.OperatorAnd : text.Tokens[token].Kind;
            if (token < end && GesScriptText.IsOpening(kind)) token = Math.Min(text.Closing(token), end - 1);
            else if (kind is TokenKind.OperatorOr or TokenKind.OperatorXor or TokenKind.OperatorImplication or TokenKind.Default or TokenKind.When or TokenKind.Let) return null;
            else if (kind == TokenKind.OperatorAnd) found ??= Proof(text, token, name);
        }

        return found;
    }

    // What the test `name is :Type` or `name is Message(...)` directly before a token proves for the name.
    private IReadOnlyList<GesShape>? Proof(GesScriptText text, int end, string name)
    {
        var last = end - 1;
        while (last > 0 && text.Tokens[last].Kind == TokenKind.NewLine) last--;
        if (last < 2) return null;
        var type = last;
        if (text.Tokens[last].Kind == TokenKind.RightParen)
        {
            var open = text.Opening(last);
            if (open < 3) return null;
            if (text.Tokens[open - 1].Kind == TokenKind.Message) type = open - 1;
            else return text.Tokens[open - 1].Kind is TokenKind.Identifier or TokenKind.TypeName or TokenKind.HandleTypeName or TokenKind.OperatorNot ? null : ProofIn(text, open + 1, last, name);
        }

        if (type < 2 || text.Tokens[type - 1].Kind != TokenKind.Is || text.Word(type - 2) != name) return null;
        if (type >= 3)
        {
            var before = text.Tokens[type - 3];
            if (before.Kind is not (TokenKind.OperatorAnd or TokenKind.LeftParen or TokenKind.LeftBracket or TokenKind.If or TokenKind.When or TokenKind.Semicolon or TokenKind.NewLine or TokenKind.Be or TokenKind.ProjectionArrow or TokenKind.Comma or TokenKind.LeftBrace or TokenKind.Colon or TokenKind.To) && text.Tree.Roles[type - 3] != Role.Keyword) return null;
        }

        return text.Tokens[type].Kind switch
        {
            TokenKind.TypeName => [TypeShape(text.Word(type).Substring(1))],
            TokenKind.HandleTypeName => [HandleShape(text.Word(type))],
            TokenKind.Message => [new GesShape(GesShapeKind.Message, text.Word(type))],
            _ => null
        };
    }

    // Expectations -----------------------------------------------------------------------------------------------------

    // What the operand that starts at a token is expected to be, empty when nothing is known.
    internal IReadOnlyList<GesShape> Expected(GesScriptText text, int token)
    {
        if (_depth >= MaximumDepth) return [];
        _depth++;
        var result = ExpectedAt(text, token);
        _depth--;
        return result;
    }

    private IReadOnlyList<GesShape> ExpectedAt(GesScriptText text, int token)
    {
        var before = token - 1;
        while (before >= 0 && text.Tokens[before].Kind == TokenKind.NewLine) before--;
        if (before < 1) return [];
        switch (text.Tokens[before].Kind)
        {
            case TokenKind.OperatorEqual or TokenKind.OperatorNotEqual or TokenKind.Is: return ShapesBefore(text, before);
            case TokenKind.OperatorNot when text.Tokens[before - 1].Kind == TokenKind.Is: return ShapesBefore(text, before - 1);
            case TokenKind.Default or TokenKind.Otherwise:
                // The type is that of the other alternatives, or what is expected of the whole.
                if (text.Tokens[before].Kind == TokenKind.Default && ShapesBefore(text, before) is { Count: > 0 } other) return other;
                var start = before - 1;
                while (start >= 0 && !IsStart(text.Tokens[start].Kind)) start = GesScriptText.IsClosing(text.Tokens[start].Kind) ? text.Opening(start) - 1 : start - 1;
                return start < 1 ? [] : Expected(text, start + 1);
            case TokenKind.To when StatementWord(text, before) == "set": return ShapesBefore(text, before);
            case TokenKind.Colon or TokenKind.LeftParen or TokenKind.Comma or TokenKind.LeftBracket or TokenKind.Selector or TokenKind.SelectorContains or TokenKind.SelectorAll or TokenKind.SelectorAny:
                if (IsSelector(text, before)) return text.Word(before) == ":contains" ? ElementsBefore(text, before) : [];
                var open = text.Tokens[before].Kind is TokenKind.LeftParen or TokenKind.LeftBracket ? before : Enclosing(text, before);
                if (open < 0) return [];
                if (text.Tokens[open].Kind == TokenKind.LeftParen)
                {
                    var forms = FormsAt(text, open);
                    if (Matching(text, open, forms) is { } form) forms = [form];
                    if (forms.Count == 0) return before == open && open > 0 && !IsValueEnd(text, open - 1) ? Expected(text, open) : [];
                    return Expected(forms, text.Tokens[before].Kind == TokenKind.Colon ? text.Word(before - 1) : null, Labels(text, open, before + 1).Count - (text.Tokens[before].Kind == TokenKind.Colon ? 1 : 0));
                }

                if (text.Tokens[open].Kind != TokenKind.LeftBracket || text.Tokens[before].Kind == TokenKind.Colon) return [];
                if (open > 0 && IsValueEnd(text, open - 1))
                    return before == open && SourceOf(text, open) is [{ Kind: GesShapeKind.Map, Tags: { } keys }] ? [new GesShape(GesShapeKind.Tag) { Tags = keys }] : [];
                // An element of a list.
                if (open > 1 && text.Tokens[open - 1].Kind is TokenKind.In or TokenKind.NotIn) return ShapesBefore(text, open - 1);
                return Elements(Expected(text, open));
            default:
                // `#tag = value` names the type behind it.
                if (text.Tokens[token].Kind == TokenKind.Tag && token + 2 < text.Tokens.Count && text.Tokens[token + 1].Kind is TokenKind.OperatorEqual or TokenKind.OperatorNotEqual && text.Tokens[token + 2].Kind == TokenKind.Identifier)
                    return ShapesBefore(text, ChainEnd(text, token + 2));
                return DeliveryTags(text, before);
        }

        static bool IsStart(TokenKind kind) => GesScriptText.IsOpening(kind) || kind is TokenKind.Colon or TokenKind.Be or TokenKind.NewLine or TokenKind.Semicolon or TokenKind.OperatorEqual or TokenKind.OperatorNotEqual or TokenKind.To or TokenKind.ProjectionArrow or TokenKind.LeftBrace;
    }

    private static IReadOnlyList<GesShape> Expected(IReadOnlyList<GesCallForm> forms, string? label, int index)
    {
        IReadOnlyList<GesShape>? result = null;
        foreach (var form in forms)
            for (var parameter = 0; parameter < form.Parameters.Count; parameter++)
            {
                if (label is null ? parameter != index || form.Parameters[parameter].Label != "_" : form.Parameters[parameter].Label != label) continue;
                if (result is not null) return [];
                result = form.Parameters[parameter].Shapes;
            }

        return result ?? [];
    }

    // The tags that a message is declared to be sent with: `emit Hit() with #fire`, `on Hit() matching #fire`.
    private IReadOnlyList<GesShape> DeliveryTags(GesScriptText text, int before)
    {
        while (before > 1 && text.Tokens[before].Kind is TokenKind.OperatorCollectionUnion or TokenKind.Tag or TokenKind.Comma) before--;
        if (text.Tokens[before].Kind is not (TokenKind.With or TokenKind.Matching or TokenKind.Without)) return [];
        for (var token = before - 1; token > 0; token--)
        {
            var kind = text.Tokens[token].Kind;
            if (GesScriptText.IsClosing(kind)) token = text.Opening(token);
            else if (kind == TokenKind.Message) return Schemas.Message(text.Word(token)) is { } message && MessageKey(text.Word(token)) == "message:" + text.Word(token) ? Schemas.TagsOf(message) : [];
            else if (kind is not (TokenKind.Tag or TokenKind.Comma or TokenKind.OperatorCollectionUnion or TokenKind.Matching or TokenKind.Without)) return [];
        }

        return [];
    }

    private static int ChainEnd(GesScriptText text, int token)
    {
        for (token++; token < text.Tokens.Count; token++)
        {
            var kind = text.Tokens[token].Kind;
            if (kind is TokenKind.LeftBracket or TokenKind.LeftParen) token = text.Closing(token);
            else if (kind == TokenKind.Dot) token++;
            else break;
        }

        return token;
    }

    // The first word of the statement that a token stands in.
    internal static string StatementWord(GesScriptText text, int token)
    {
        var start = token;
        for (token--; token >= 0; token--)
        {
            var kind = text.Tokens[token].Kind;
            if (GesScriptText.IsClosing(kind)) token = text.Opening(token);
            else if (kind is TokenKind.NewLine or TokenKind.Semicolon or TokenKind.LeftBrace) break;
            start = token;
        }

        return start < 0 ? "" : text.Word(start);
    }

    // Symbols ----------------------------------------------------------------------------------------------------------

    internal GesEditSymbol? Symbol(string key)
    {
        if (key.StartsWith("b-", StringComparison.Ordinal)) return GesBuiltInFields.Symbol(key);
        if (!key.StartsWith("s-", StringComparison.Ordinal)) return Schemas.Symbol(key);
        var separator = key.IndexOf(':');
        var name = key.Substring(separator + 1);
        switch (key.Substring(2, separator - 2))
        {
            case "record": return Of(_owners[":" + name], _records[name], ":" + name);
            case "store": return Of(_owners["@" + name], _stores[name], "@" + name);
            case "constant": return Of(_constants[name].Source, _constants[name].Source.Declarations.Find(declaration => declaration.Token == _constants[name].Token)!, name);
            case "call":
                foreach (var (source, declaration) in _callables[name.Substring(0, name.IndexOf('('))])
                    if (CallableKey(declaration) == key) return Of(source, declaration, declaration.Name);
                return null;
            case "message":
                var handlers = _handlers[name];
                return Of(handlers[0].Source, handlers[0].Declaration, name) with { Places = handlers.ConvertAll(handler => handler.Source.Place(handler.Declaration.Token)) };
            case "label":
                var (message, label) = (name.Substring(0, name.IndexOf('|')), name.Substring(name.IndexOf('|') + 1));
                var places = new List<GesEditPlace>();
                GesEditSymbol? found = null;
                foreach (var (source, handler) in _handlers[message])
                    foreach (var parameter in handler.Parameters)
                    {
                        if (!parameter.IsLabeled || parameter.Name != label) continue;
                        places.Add(source.Place(parameter.Token));
                        found ??= new GesEditSymbol(key, label, source.Place(parameter.Token)) { Declaration = source.Place(parameter.Token, Math.Max(parameter.TypeEnd - 1, parameter.Token)), Owner = message };
                    }
                return found is null ? null : found with { Places = places };
            case "field":
                var dot = name.IndexOf('.');
                foreach (var field in RecordFields(name.Substring(1, dot - 1)) ?? [])
                    if (field.Key == key) return GesSchemaIndex.Of(field);
                return null;
            default: return Local(key, name);
        }

        GesEditSymbol Of(GesScriptText source, GesScriptDeclaration declaration, string name)
        {
            // A declaration with a block shows its head.
            var last = declaration.Token;
            var end = declaration.Node.EndToken - 1;
            if (declaration.Kind is not NodeKind.RecordDefinition)
                for (var token = last; token <= end; token++)
                    if (source.Tokens[token].Kind == TokenKind.LeftBrace) end = token - 1;
            while (end > last && source.Tokens[end].Kind is TokenKind.NewLine or TokenKind.Semicolon) end--;
            return new GesEditSymbol(key, name, source.Place(declaration.Token)) { Declaration = source.Place(declaration.Node.FirstToken, end) };
        }
    }

    private GesEditSymbol? Local(string key, string name)
    {
        var bar = name.LastIndexOf('|');
        var token = int.Parse(name.Substring(bar + 1), System.Globalization.CultureInfo.InvariantCulture);
        foreach (var source in Scripts)
        {
            if (source.Name != name.Substring(0, bar)) continue;
            foreach (var binding in source.Bindings)
                if (binding.Token == token) return new GesEditSymbol(key, binding.Name, source.Place(token)) { Text = LocalText(source, binding, out var first), Declaration = source.Place(first, token), Type = Describe(ShapesOf(source, binding)) };
            return new GesEditSymbol(key, source.Word(token), source.Place(token)) { Text = source.Word(token) };
        }

        return null;
    }

    // How a local name is bound, on one line.
    private static string LocalText(GesScriptText source, GesBinding binding, out int first)
    {
        first = binding.Token;
        var last = binding.Token;
        switch (binding.Role)
        {
            case Role.LetBinding or Role.ConditionBinding:
                first--;
                if (source.Tokens[last + 1].Kind == TokenKind.Be) last = Math.Max(last, EndOfExpression(source, last + 2) - 1);
                break;
            case Role.Parameter or Role.UnlabeledParameter:
                foreach (var declaration in source.Declarations)
                    foreach (var parameter in declaration.Parameters)
                        if (parameter.Token == binding.Token) last = Math.Max(last, parameter.TypeEnd - 1);
                break;
            case Role.LoopBinding:
                if (source.Tokens[last - 1].Kind == TokenKind.For) first--;
                if (source.Tokens[last + 1].Kind == TokenKind.In) last = Math.Max(last, EndOfExpression(source, last + 2) - 1);
                break;
        }

        while (last > first && source.Tokens[last].Kind == TokenKind.NewLine) last--;
        var text = source.Text.Substring(source.Tokens[first].Start, source.Tokens[last].End - source.Tokens[first].Start);
        var line = text.IndexOfAny(['\r', '\n']);
        return line < 0 ? text : text.Substring(0, line).TrimEnd() + " ...";
    }

    // A type as a script writes it, or null when it is not known.
    internal static string? Describe(IReadOnlyList<GesShape> shapes)
    {
        var parts = new List<string>();
        foreach (var shape in shapes)
        {
            var part = shape.Kind switch
            {
                GesShapeKind.Type => shape.Name is ['\0', ..] ? "" : ":" + shape.Name,
                GesShapeKind.Handle => "@" + shape.Name + (shape.Projection.Length > 0 ? $"(:{shape.Projection})" : ""),
                GesShapeKind.Message => shape.Name,
                GesShapeKind.List => Describe(shape.Element) is { Length: > 0 } element ? $":List({element})" : ":List",
                GesShapeKind.Map => ":Map",
                GesShapeKind.Tag => shape.Name.Length > 0 ? ":" + shape.Name : ":Tag",
                GesShapeKind.Boolean => ":Boolean",
                _ => shape.Name.Length > 0 ? ":" + shape.Name : shape.Syntax is { } syntax ? shape.Source!.Text.Substring(syntax.Offset, GesSchemaPlaces.TokenEnd(shape.Source.Text, syntax.Offset) - syntax.Offset) : ""
            };
            if (part.Length == 0) return null;
            if (!parts.Contains(part)) parts.Add(part);
        }

        return parts.Count == 0 ? null : string.Join(" | ", parts);
    }
}
