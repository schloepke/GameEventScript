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

// One argument that a call may have. The label of one without a label is `_`.
internal sealed record GesCallParameter(string Label, string Name, string? Key, IReadOnlyList<GesShape> Shapes, bool IsRequired, string Detail);

// One way to call something.
internal sealed record GesCallForm(string Key, string Name, IReadOnlyList<GesCallParameter> Parameters)
{
    // Whether only messages and constructors take arguments in any order.
    internal bool IsOrdered { get; init; }

    internal bool IsPredicate { get; init; }

    // Only the application calls it.
    internal bool IsExported { get; init; }
}

// The scripts that compile together with what their imports bring. It says what every name of them means. What the scripts alone declare has
// keys that begin with `s-`; they hold for this model only.
internal sealed partial class GesScriptModel
{
    private const int MaximumDepth = 16;

    private readonly Dictionary<string, GesScriptDeclaration> _records = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GesScriptText> _owners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GesScriptDeclaration> _stores = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(GesScriptText Source, GesScriptDeclaration Declaration)>> _callables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(GesScriptText Source, GesScriptDeclaration Declaration)>> _handlers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (GesScriptText Source, int Token)> _constants = new(StringComparer.Ordinal);
    private readonly HashSet<string> _types = new(StringComparer.Ordinal);
    private readonly HashSet<string> _handles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _extensions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GesImportForm> _inbound = new(StringComparer.Ordinal);
    private readonly HashSet<string> _outbound = new(StringComparer.Ordinal);
    private readonly Dictionary<GesBinding, IReadOnlyList<GesShape>> _bindingShapes = [];
    private int _depth;

    // `imports` is what the compiler resolved for these scripts, also beside errors; null before the first check.
    internal GesScriptModel(IReadOnlyList<GesScriptText> scripts, GesSchemaIndex schemas, GesImportResolver? imports)
    {
        Scripts = scripts;
        Schemas = schemas;
        Imports = imports;
        foreach (var script in scripts)
            foreach (var declaration in script.Declarations)
                switch (declaration.Kind)
                {
                    case NodeKind.RecordDefinition when _records.TryAdd(declaration.Name.Substring(1), declaration): _owners[declaration.Name] = script; break;
                    case NodeKind.HandleDefinition when _stores.TryAdd(declaration.Name.Substring(1), declaration): _owners[declaration.Name] = script; break;
                    case NodeKind.ConstantDefinition: _constants.TryAdd(declaration.Name, (script, declaration.Token)); break;
                    case NodeKind.FunctionDefinition or NodeKind.PredicateDefinition: Add(_callables, script, declaration); break;
                    case NodeKind.EventHandler: Add(_handlers, script, declaration); break;
                }

        if (imports is null) return;
        foreach (var schema in imports.Imported.Schemas.Keys) _types.Add(schema.Name);
        foreach (var external in imports.Imported.Externals.Keys) _types.Add(external.Syntax.Name);
        foreach (var handle in imports.Imported.Handles) _handles.Add(handle.Name);
        foreach (var extension in imports.Imported.Extensions) _extensions.Add(extension.Namespace);
        foreach (var (message, form) in imports.Imported.Inbound) _inbound[message.Name] = form;
        foreach (var message in imports.Imported.Outbound.Keys) _outbound.Add(message.Name);

        static void Add(Dictionary<string, List<(GesScriptText, GesScriptDeclaration)>> map, GesScriptText script, GesScriptDeclaration declaration)
        {
            if (!map.TryGetValue(declaration.Name, out var list)) map[declaration.Name] = list = [];
            list.Add((script, declaration));
        }
    }

    internal IReadOnlyList<GesScriptText> Scripts { get; }

    internal GesSchemaIndex Schemas { get; }

    internal GesImportResolver? Imports { get; }

    internal IEnumerable<string> RecordNames() => _records.Keys;

    // The records of the scripts and the imported types.
    internal IEnumerable<string> TypeNames()
    {
        foreach (var name in _records.Keys) yield return name;
        foreach (var name in _types)
            if (!_records.ContainsKey(name) && Schemas.Type(name) is not null) yield return name;
    }

    internal IEnumerable<string> HandleNames()
    {
        foreach (var name in _stores.Keys) yield return name;
        foreach (var name in _handles)
            if (!_stores.ContainsKey(name)) yield return name;
        yield return GesHandleType.TransactionTypeName;
        yield return GesHandleType.ConflictTypeName;
    }

    // The handle types that another type may be keyed by: those without a part.
    internal IEnumerable<string> RootNames(string except)
    {
        foreach (var (name, declaration) in _stores)
            if ("@" + name != except && !HasPart(_owners["@" + name], declaration.Token)) yield return name;
        foreach (var handle in Imports?.Imported.Handles ?? [])
            if (handle.Part is null && !_stores.ContainsKey(handle.Name) && "@" + handle.Name != except) yield return handle.Name;

        static bool HasPart(GesScriptText source, int token)
        {
            for (; token < source.Tokens.Count && source.Tokens[token].Kind is not (TokenKind.NewLine or TokenKind.EndOfFile); token++)
                if (source.Word(token) == "part") return true;
            return false;
        }
    }

    // The labels that the host puts in front of an imported message that only arrives, or null.
    internal IReadOnlyList<string>? LeadingOf(string message) => _inbound.TryGetValue(message, out var form) && form.Leading.Count > 0 ? form.Leading : null;

    internal bool IsOwnStore(string name) => _stores.ContainsKey(name);

    internal IEnumerable<string> ConstantNames() => _constants.Keys;

    // The value of a constant as it is written.
    internal string ConstantText(string name)
    {
        var (source, token) = (_constants[name].Source, _constants[name].Token);
        if (token + 2 >= source.Tokens.Count || source.Tokens[token + 1].Kind != TokenKind.Be) return "";
        var start = source.Tokens[token + 2].Start;
        var end = source.Text.IndexOfAny(['\r', '\n'], start);
        var text = source.Text.Substring(start, (end < 0 ? source.Text.Length : end) - start);
        var comment = text.IndexOf("//", StringComparison.Ordinal);
        return (comment < 0 ? text : text.Substring(0, comment)).TrimEnd();
    }

    internal IEnumerable<string> ExtensionNames() => _extensions;

    // The messages that only the scripts know, by their handlers.
    internal IEnumerable<string> ScriptMessages() => _handlers.Keys;

    // Every message that a value may be: what arrives and what the scripts handle, and with `isAny` also what goes out.
    internal IEnumerable<string> MessageNames(bool isAny)
    {
        var names = new HashSet<string>(_inbound.Keys, StringComparer.Ordinal);
        names.UnionWith(_handlers.Keys);
        if (isAny) names.UnionWith(_outbound);
        names.Remove("initialization");
        names.Remove("undeliverable");
        return names;
    }

    // The fields of every known type by name, each with the types that have it.
    internal IReadOnlyList<(string Name, string Owners)> AllFields()
    {
        if (_allFields is not null) return _allFields;
        var owners = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var type in TypeNames())
            foreach (var field in MembersOf(new GesShape(GesShapeKind.Type, type)))
            {
                if (!owners.TryGetValue(field.Name, out var list)) owners[field.Name] = list = [];
                list.Add(":" + type);
            }

        _allFields = [];
        foreach (var (name, types) in owners)
        {
            types.Sort(StringComparer.Ordinal);
            _allFields.Add((name, types.Count <= 3 ? string.Join(", ", types) : $"{types[0]}, {types[1]} and {types.Count - 2} more"));
        }

        return _allFields;
    }

    private List<(string Name, string Owners)>? _allFields;

    // The tags that the scripts write, without an owner, and those of the closed sets that imported declarations have, with the first owner.
    internal IReadOnlyList<(string Name, string? Owner)> KnownTags()
    {
        if (_knownTags is not null) return _knownTags;
        _knownTags = [];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var script in Scripts)
            foreach (var token in script.Tokens)
                if (token.Kind == TokenKind.Tag && token.Text.Length > 1 && seen.Add(token.Text)) _knownTags.Add((token.Text.Substring(1), null));
        foreach (var name in TypeNames()) AddAll(MembersOf(new GesShape(GesShapeKind.Type, name)), ":" + name);
        foreach (var name in _inbound.Keys) AddAll(Schemas.ArgumentsOf(name), name);
        foreach (var name in _outbound) AddAll(Schemas.ArgumentsOf(name), name);
        return _knownTags;

        void AddAll(IReadOnlyList<GesFieldInfo> fields, string owner)
        {
            foreach (var field in fields)
                foreach (var shape in ShapesOf(field)) AddShape(shape, owner + "." + field.Name);
        }

        void AddShape(GesShape shape, string owner)
        {
            foreach (var tag in shape.Tags ?? [])
                if (seen.Add("#" + tag.Name)) _knownTags!.Add((tag.Name, owner));
            foreach (var element in shape.Element) AddShape(element, owner);
        }
    }

    private List<(string Name, string? Owner)>? _knownTags;

    // Keys ----------------------------------------------------------------------------------------------------------

    // A record of the scripts stands before an imported type, which then has an error.
    internal string? TypeKey(string name) => _records.ContainsKey(name) ? "s-record:" + name : _types.Contains(name) && Schemas.Type(name) is not null ? "type:" + name : null;

    internal string? HandleKey(string name) => _stores.ContainsKey(name) ? "s-store:" + name : _handles.Contains(name) && Schemas.Handle(name) is not null ? "handle:" + name : null;

    internal string? MessageKey(string name)
        => (_inbound.ContainsKey(name) || _outbound.Contains(name)) && Schemas.Message(name) is not null ? "message:" + name : _handlers.ContainsKey(name) ? "s-message:" + name : null;

    internal static string LocalKey(GesScriptText text, int token) => $"s-local:{text.Name}|{token}";

    private static string CallableKey(GesScriptDeclaration declaration)
    {
        var labels = new string[declaration.Parameters.Count];
        for (var index = 0; index < labels.Length; index++) labels[index] = declaration.Parameters[index].Label;
        return $"s-call:{declaration.Name}({string.Join(",", labels)})";
    }

    // Fields ----------------------------------------------------------------------------------------------------------

    private List<GesFieldInfo>? RecordFields(string name)
    {
        if (!_records.TryGetValue(name, out var record)) return null;
        var source = _owners[":" + name];
        var result = new List<GesFieldInfo>(record.Parameters.Count);
        foreach (var field in record.Parameters)
        {
            var node = record.Node;
            foreach (var child in record.Node.Children)
                if (child.FirstToken <= field.Token && field.Token < child.EndToken) node = child;
            var computed = false;
            var isOptional = false;
            for (var token = field.TypeEnd; token < node.EndToken; token++)
            {
                computed |= source.Tokens[token].IsWord("computed");
                isOptional |= source.Tokens[token].Kind == TokenKind.Default;
            }

            result.Add(new GesFieldInfo($"s-field::{name}.{field.Name}", ":" + name, field.Name, source, source.Tokens[field.Token].Start)
            {
                From = source.Tokens[node.FirstToken].Start,
                To = source.Tokens[node.EndToken - 1].End,
                IsUnlabeled = !field.IsLabeled,
                IsComputed = computed,
                IsOptional = isOptional,
                ScriptType = (field.TypeStart, field.TypeEnd)
            });
        }

        return result;
    }

    internal IReadOnlyList<GesFieldInfo> MembersOf(IReadOnlyList<GesShape> shapes)
    {
        if (shapes.Count == 1) return MembersOf(shapes[0]);
        var result = new List<GesFieldInfo>();
        foreach (var shape in shapes)
            foreach (var field in MembersOf(shape))
                if (!result.Exists(known => known.Key == field.Key)) result.Add(field);
        return result;
    }

    private IReadOnlyList<GesFieldInfo> MembersOf(GesShape shape)
    {
        if (GesBuiltInFields.Of(shape) is { } builtIn) return builtIn;
        if (shape.Kind == GesShapeKind.Type && RecordFields(shape.Name) is { } fields) return fields;
        if (shape.Kind != GesShapeKind.Handle || !_stores.TryGetValue(shape.Name, out _)) return Schemas.MembersOf([shape]);
        return shape.Projection.Length == 0 && StateOf(shape) is { Length: > 0 } state && RecordFields(state) is { } entry ? entry : [];
    }

    // The type of the state that a handle is read as.
    private string StateOf(GesShape shape)
    {
        if (!_stores.TryGetValue(shape.Name, out var store)) return Schemas.StateOf(shape);
        var source = _owners["@" + shape.Name];
        for (var token = store.Token + 1; token < store.Node.EndToken; token++)
            if (source.Tokens[token].Kind == TokenKind.TypeName) return source.Word(token).Substring(1);
        return "";
    }

    internal GesFieldInfo? MemberOf(IReadOnlyList<GesShape> shapes, string name)
    {
        GesFieldInfo? found = null;
        foreach (var field in MembersOf(shapes))
        {
            if (field.Name != name) continue;
            if (found is not null) return null;
            found = field;
        }

        return found;
    }

    internal IReadOnlyList<GesShape> ShapesOf(GesFieldInfo field)
    {
        if (field.Source is GesScriptText script) return TypeShapes(script, field.ScriptType.Start, field.ScriptType.End);
        // A field of a built-in record has its handle type from where the record was read.
        return field.BuiltIn ?? Schemas.ShapesOf(field);
    }

    // Types ------------------------------------------------------------------------------------------------------------

    // The alternatives of a type that a script writes.
    internal IReadOnlyList<GesShape> TypeShapes(GesScriptText text, int start, int end)
    {
        if (start >= end) return [];
        var result = new List<GesShape>();
        for (var token = start; token < end; token++)
        {
            var kind = text.Tokens[token].Kind;
            if (kind == TokenKind.HandleTypeName) result.Add(HandleShape(text.Word(token)));
            else if (kind == TokenKind.TypeName)
            {
                var name = text.Word(token).Substring(1);
                IReadOnlyList<GesShape> element = [];
                if (token + 1 < end && text.Tokens[token + 1].Kind == TokenKind.LeftParen)
                {
                    var close = text.Closing(token + 1);
                    if (name == "List") element = TypeShapes(text, token + 2, close);
                    token = close;
                }

                result.Add(TypeShape(name) with { Element = element });
            }
        }

        return result;
    }

    private GesShape TypeShape(string name)
        => name switch
        {
            "Boolean" => new GesShape(GesShapeKind.Boolean),
            "List" => new GesShape(GesShapeKind.List),
            "Map" => new GesShape(GesShapeKind.Map),
            "Tag" => new GesShape(GesShapeKind.Tag),
            _ => new GesShape(TypeKey(name) is null ? GesShapeKind.Other : GesShapeKind.Type, name)
        };

    // `@Unit(:View)~`.
    private GesShape HandleShape(string word)
    {
        var (name, projection) = SplitHandle(word);
        return new GesShape(GesShapeKind.Handle, name) { Projection = projection };
    }

    internal static (string Name, string Projection) SplitHandle(string word)
    {
        var open = word.IndexOf('(');
        if (open < 0) return (word.Substring(1).TrimEnd('~'), "");
        var start = word.IndexOf(':', open) + 1;
        var end = word.IndexOf(')', open);
        return (word.Substring(1, open - 1).TrimEnd(), start > 0 && end > start ? word.Substring(start, end - start).Trim() : "");
    }

    // Values -----------------------------------------------------------------------------------------------------------

    // What a name is known to be where it is read, with the tests that hold there.
    internal IReadOnlyList<GesShape> ShapesAt(GesScriptText text, GesBinding binding, int token)
        => Narrowed(text, binding, token) ?? ShapesOf(text, binding);

    internal IReadOnlyList<GesShape> ShapesOf(GesScriptText text, GesBinding binding)
    {
        if (_bindingShapes.TryGetValue(binding, out var known)) return known;
        if (_depth >= MaximumDepth) return [];
        _bindingShapes[binding] = [];
        _depth++;
        var result = Infer(text, binding);
        _depth--;
        _bindingShapes[binding] = result;
        return result;
    }

    private IReadOnlyList<GesShape> Infer(GesScriptText text, GesBinding binding)
    {
        var token = binding.Token;
        switch (binding.Role)
        {
            case Role.Parameter or Role.UnlabeledParameter:
                foreach (var declaration in text.Declarations)
                    for (var index = 0; index < declaration.Parameters.Count; index++)
                    {
                        var parameter = declaration.Parameters[index];
                        if (parameter.Token != token) continue;
                        if (parameter.TypeStart < parameter.TypeEnd) return TypeShapes(text, parameter.TypeStart, parameter.TypeEnd);
                        if (declaration.Kind == NodeKind.ChangeRequestHandler) return index == 0 ? [GesBuiltInFields.Request(HandleOf(text, declaration))] : [];
                        return ArgumentOf(declaration, index) is { } argument ? ShapesOf(argument) : [];
                    }

                // In a head with an error only the type behind the name is known.
                if (text.Tokens[token + 1].Kind != TokenKind.As) return [];
                var end = token + 2;
                while (text.Tokens[end].Kind is TokenKind.TypeName or TokenKind.HandleTypeName or TokenKind.OperatorCollectionUnion) end++;
                return TypeShapes(text, token + 2, end);
            case Role.Field:
                foreach (var declaration in text.Declarations)
                    foreach (var field in declaration.Parameters)
                        if (field.Token == token) return TypeShapes(text, field.TypeStart, field.TypeEnd);
                return [];
            case Role.LetBinding or Role.ConditionBinding:
                if (text.Tokens[token + 1].Kind != TokenKind.Be) return [];
                return ExpressionShapes(text, token + 2, EndOfExpression(text, token + 2));
            case Role.LoopBinding or Role.GeneratedBinding:
                // Several names take a value apart; what each holds is not followed.
                if (text.Tokens[token - 1].Kind == TokenKind.Comma || text.Tokens[token + 1].Kind != TokenKind.In) return [];
                return Elements(ExpressionShapes(text, token + 2, EndOfExpression(text, token + 2)));
            case Role.SelectorBinding or Role.WeightBinding:
                if (text.Tokens[token + 1].Kind == TokenKind.Comma || text.Tokens[token - 1].Kind == TokenKind.Comma && !IsFoldElement(text, token)) return [];
                var selector = SelectorStart(text, token);
                return selector < 0 ? [] : ElementsBefore(text, selector);
            default: return [];
        }
    }

    private static bool IsFoldElement(GesScriptText text, int token)
    {
        for (var index = token - 1; index >= 0 && token - index < 200; index--)
            if (text.Tree.Roles[index] == Role.FoldAccumulator) return true;
            else if (text.Tree.Roles[index] == Role.SelectorBinding) return false;
        return false;
    }

    private static GesShape? HandleOf(GesScriptText text, GesScriptDeclaration handler)
    {
        for (var token = handler.Token; token < handler.Node.EndToken && text.Tokens[token].Kind != TokenKind.LeftBrace; token++)
            if (text.Tokens[token].Kind == TokenKind.HandleTypeName)
            {
                var (name, projection) = SplitHandle(text.Word(token));
                return new GesShape(GesShapeKind.Handle, name) { Projection = projection };
            }

        return null;
    }

    // The argument of an imported message that a parameter of its handler receives.
    private GesFieldInfo? ArgumentOf(GesScriptDeclaration handler, int index)
    {
        if (handler.Kind != NodeKind.EventHandler || !_inbound.TryGetValue(handler.Name, out var form)) return null;
        var arguments = Schemas.ArgumentsOf(handler.Name);
        if (handler.Parameters[index].IsLabeled)
        {
            foreach (var argument in arguments)
                if (!argument.IsUnlabeled && argument.Name == handler.Parameters[index].Name) return argument;
            return null;
        }

        index -= form.Leading.Count;
        return index >= 0 && index < arguments.Count && arguments[index].IsUnlabeled ? arguments[index] : null;
    }

    private static IReadOnlyList<GesShape> Elements(IReadOnlyList<GesShape> shapes)
    {
        if (shapes.Count == 1) return shapes[0].Kind is GesShapeKind.List or GesShapeKind.Map ? shapes[0].Element : [];
        var result = new List<GesShape>();
        foreach (var shape in shapes)
        {
            if (shape.Kind is not (GesShapeKind.List or GesShapeKind.Map) || shape.Element.Count == 0) return [];
            result.AddRange(shape.Element);
        }

        return result;
    }

    // Where an expression ends that starts at a token: the bracket around it, or a word, sign or line end that none goes on behind.
    private static int EndOfExpression(GesScriptText text, int start)
    {
        for (var token = start; token < text.Tokens.Count; token++)
        {
            var kind = text.Tokens[token].Kind;
            if (kind == TokenKind.LeftBrace && token > start) return token;
            if (GesScriptText.IsOpening(kind)) token = text.Closing(token);
            else if (GesScriptText.IsClosing(kind) || kind is TokenKind.EndOfFile or TokenKind.Semicolon or TokenKind.Comma or TokenKind.ProjectionArrow) return token;
            else if (kind == TokenKind.NewLine && token > start && !GoesOn(text, token)) return token;
            else if (text.Tree.Roles[token] == Role.Keyword && text.Tokens[token].Text is "where" or "step" or "by") return token;
            else if (text.Tokens[token].Kind == TokenKind.On) return token;
        }

        return text.Tokens.Count;
    }

    // Whether the line behind a line end goes on with the expression before it.
    private static bool GoesOn(GesScriptText text, int line)
    {
        var next = line;
        while (next < text.Tokens.Count && text.Tokens[next].Kind == TokenKind.NewLine) next++;
        return text.Tokens[next].Kind is TokenKind.Dot or TokenKind.Default or TokenKind.As or TokenKind.When or TokenKind.Otherwise || text.Tokens[line - 1].Kind is TokenKind.Default or TokenKind.Otherwise or TokenKind.When;
    }

    // What a whole expression gives. Only forms whose type is sure: values read by name, constructors, casts, `default` and choices of them.
    internal IReadOnlyList<GesShape> ExpressionShapes(GesScriptText text, int start, int end)
    {
        while (start < end && text.Tokens[start].Kind == TokenKind.NewLine) start++;
        while (end > start && text.Tokens[end - 1].Kind == TokenKind.NewLine) end--;
        if (start >= end || _depth >= MaximumDepth) return [];
        _depth++;
        var result = Shapes(start, end);
        _depth--;
        return result;

        IReadOnlyList<GesShape> Shapes(int from, int to)
        {
            if (text.Tokens[from].Kind == TokenKind.Transaction) return [new GesShape(GesShapeKind.Handle, GesHandleType.TransactionTypeName)];
            var parts = new List<(int Start, int End)>();
            var isChoice = false;
            var skip = false;
            var part = from;
            var hasOperator = false;
            var cast = -1;
            for (var token = from; token < to; token++)
            {
                var kind = text.Tokens[token].Kind;
                if (GesScriptText.IsOpening(kind))
                {
                    token = text.Closing(token);
                    continue;
                }

                switch (kind)
                {
                    case TokenKind.When: isChoice = true; Part(token); skip = true; break;
                    case TokenKind.Comma or TokenKind.Otherwise when isChoice:
                        if (!skip) Part(token);
                        skip = false;
                        part = token + 1;
                        break;
                    case TokenKind.Default: if (!skip) Part(token); part = token + 1; break;
                    case TokenKind.As: if (!skip) cast = token; break;
                    case TokenKind.Identifier or TokenKind.NewLine or TokenKind.Dot or TokenKind.TypeName or TokenKind.HandleTypeName or TokenKind.Message or TokenKind.Selector or TokenKind.HandleMetaName or TokenKind.True or TokenKind.False or TokenKind.Nothing or TokenKind.Tag: break;
                    default: if (!skip && !IsValueEnd(text, token)) hasOperator = true; break;
                }
            }

            if (isChoice && text.Tokens[from].Kind == TokenKind.When) return [];
            if (!skip) Part(to);
            if (parts.Count == 1 && !isChoice)
            {
                if (cast >= 0 && !hasOperator && cast > from) return TypeShapes(text, cast + 1, to);
                return hasOperator ? [] : ValueShapes(text, from, to);
            }

            var result = new List<GesShape>();
            foreach (var (first, last) in parts)
            {
                if (last - first == 1 && text.Tokens[first].Kind == TokenKind.Nothing) continue;
                var shapes = ExpressionShapes(text, first, last);
                if (shapes.Count == 0) return [];
                foreach (var shape in shapes)
                    if (!result.Contains(shape)) result.Add(shape);
            }

            return result;

            void Part(int until)
            {
                if (part < until) parts.Add((part, until));
                part = until + 1;
            }
        }
    }

    private IReadOnlyList<GesShape> ValueShapes(GesScriptText text, int start, int end)
    {
        if (end - start == 1)
            switch (text.Tokens[start].Kind)
            {
                case TokenKind.True or TokenKind.False: return [new GesShape(GesShapeKind.Boolean)];
                case TokenKind.Tag: return [new GesShape(GesShapeKind.Tag)];
            }

        return ChainStart(text, end) == start ? ShapesBefore(text, end) : [];
    }

    // Whether an operand ends with a token.
    internal static bool IsValueEnd(GesScriptText text, int token)
        => text.Tokens[token].Kind is TokenKind.Identifier or TokenKind.RightParen or TokenKind.RightBracket or TokenKind.HandleMetaName or TokenKind.ConstantReference or TokenKind.Tag or TokenKind.Float or TokenKind.Percentage or
               TokenKind.UnitNumber or TokenKind.Text or TokenKind.True or TokenKind.False or TokenKind.Nothing or TokenKind.Message or TokenKind.TypeName or TokenKind.HandleTypeName or TokenKind.MathConstantPi or TokenKind.MathConstantE or
               TokenKind.MathConstantTau or TokenKind.MathConstantInfinity or TokenKind.Empty or TokenKind.Numeric or TokenKind.SuperscriptInteger
           && text.Tree.Roles[token] != Role.Keyword;

    // The first token of the value that ends before a token, with everything read from it: `a.b[:first].c`.
    internal int ChainStart(GesScriptText text, int end)
    {
        var token = end - 1;
        while (token >= 0)
        {
            var kind = text.Tokens[token].Kind;
            if (GesScriptText.IsClosing(kind))
            {
                var open = text.Opening(token);
                if (open <= 0) return Math.Max(open, 0);
                var before = text.Tokens[open - 1].Kind;
                if (kind == TokenKind.RightBracket && IsValueEnd(text, open - 1) || kind == TokenKind.RightParen && (before is TokenKind.Identifier or TokenKind.Message or TokenKind.TypeName or TokenKind.HandleTypeName) && text.Tree.Roles[open - 1] != Role.Keyword)
                {
                    token = open - 1;
                    continue;
                }

                return open;
            }

            if (token > 0 && text.Tokens[token - 1].Kind == TokenKind.Dot)
            {
                token -= 2;
                while (token > 0 && text.Tokens[token].Kind == TokenKind.NewLine) token--;
                continue;
            }

            return token;
        }

        return 0;
    }

    // What the value is known to be that ends before a token, such as the one a dot reads from.
    internal IReadOnlyList<GesShape> ShapesBefore(GesScriptText text, int end)
    {
        var token = end - 1;
        while (token > 0 && text.Tokens[token].Kind == TokenKind.NewLine) token--;
        if (token < 0 || _depth >= MaximumDepth) return [];
        _depth++;
        var result = Before(token);
        _depth--;
        return result;

        IReadOnlyList<GesShape> Before(int token)
        {
            switch (text.Tokens[token].Kind)
            {
                case TokenKind.HandleMetaName:
                    if (text.Word(token) != "@root" || ShapesBefore(text, token - 1) is not [{ Kind: GesShapeKind.Handle } child] || Schemas.Handle(child.Name) is not { Syntax.Root.Length: > 0 } declared) return [];
                    return [new GesShape(GesShapeKind.Handle, declared.Syntax.Root)];
                case TokenKind.HandleTypeName: return [];
                case TokenKind.RightBracket:
                    var bracket = text.Opening(token);
                    if (bracket <= 0 || !IsValueEnd(text, bracket - 1)) return bracket < 0 ? [] : LiteralShapes(text, bracket, token);
                    return AfterSelector(text, bracket, token);
                case TokenKind.RightParen:
                    var open = text.Opening(token);
                    if (open < 0) return [];
                    if (open == 0) return ExpressionShapes(text, 1, token);
                    var head = open - 1;
                    return text.Tokens[head].Kind switch
                    {
                        TokenKind.TypeName => [TypeShape(text.Word(head).Substring(1))],
                        TokenKind.HandleTypeName => [HandleShape(text.Word(head))],
                        TokenKind.Message => [new GesShape(GesShapeKind.Message, text.Word(head))],
                        TokenKind.Identifier when text.Tree.Roles[head] != Role.Keyword => ResultShapes(text, open),
                        _ => ExpressionShapes(text, open + 1, token)
                    };
                default:
                    if (token > 1 && text.Tokens[token - 1].Kind == TokenKind.Dot) return MemberOf(ShapesBefore(text, token - 1), text.Word(token)) is { } field ? ShapesOf(field) : [];
                    return text.Tokens[token].Kind == TokenKind.Identifier && text.Binding(text.Word(token), token) is { } binding ? ShapesAt(text, binding, token) : [];
            }
        }
    }

    // A list literal whose first element is known, so that the others are not asked.
    private IReadOnlyList<GesShape> LiteralShapes(GesScriptText text, int open, int close)
    {
        if (open + 1 < close && text.Tokens[open + 1].Kind == TokenKind.Identifier && text.Tokens[open + 2].Kind == TokenKind.Colon || open + 1 < close && text.Tokens[open + 1].Kind == TokenKind.Colon) return [new GesShape(GesShapeKind.Map)];
        return [new GesShape(GesShapeKind.List)];
    }

    // The result of a call, whose list of arguments opens at a token.
    private IReadOnlyList<GesShape> ResultShapes(GesScriptText text, int open)
    {
        if (Extension(text, open - 1) is { } path)
        {
            IReadOnlyList<GesShape>? result = null;
            foreach (var (block, member) in Schemas.Members(path.Space, path.Name))
            {
                if (result is not null) return [];
                result = member.IsPredicate ? [new GesShape(GesShapeKind.Boolean)] : Schemas.ShapesOf(member.Result, block.Source);
            }

            return result ?? [];
        }

        if (text.Tokens[Math.Max(open - 2, 0)].Kind == TokenKind.Dot || !_callables.TryGetValue(text.Word(open - 1), out var found) || Matching(text, open, FormsOf(found)) is not { } form) return [];
        foreach (var (source, declaration) in found)
        {
            if (CallableKey(declaration) != form.Key) continue;
            if (declaration.Kind == NodeKind.PredicateDefinition) return [new GesShape(GesShapeKind.Boolean)];
            for (var token = declaration.Token; token < declaration.Node.EndToken; token++)
            {
                if (text.Tokens.Count == 0) return [];
                if (source.Tokens[token].Kind == TokenKind.LeftParen) token = source.Closing(token);
                else if (source.Tokens[token].Kind == TokenKind.Be) return ExpressionShapes(source, token + 1, declaration.Node.EndToken);
                else if (source.Tokens[token].Kind == TokenKind.LeftBrace) return [];
            }
        }

        return [];
    }

    // The namespace and function of an extension call whose last word is at a token; the namespace must be imported.
    internal (string Space, string Name, int Start)? Extension(GesScriptText text, int token)
    {
        var start = token;
        while (start > 1 && text.Tokens[start - 1].Kind == TokenKind.Dot && IsPathWord(text.Word(start - 2)))
        {
            start -= 2;
            if (text.Word(start)[0] == ':') break;
        }

        if (start == token || text.Word(start)[0] != ':') return null;
        var space = text.Word(start).Substring(1);
        for (var index = start + 2; index < token; index += 2) space += "." + text.Word(index);
        return (space, text.Word(token), start);
    }

    private static bool IsPathWord(string word) => word.Length > 0 && (GesText.IsAsciiLower(word[0]) || word[0] == ':' && word.Length > 1 && GesText.IsAsciiLower(word[1]));

    internal bool IsImportedExtension(string space) => _extensions.Contains(space);

    // What `target[...]` gives.
    private IReadOnlyList<GesShape> AfterSelector(GesScriptText text, int bracket, int close)
    {
        var shapes = SourceOf(text, bracket);
        var selector = bracket + 1;
        if (selector >= close) return [];
        // Selectors may follow each other in one bracket.
        while (true)
        {
            var next = selector + 1;
            while (next < close && !IsSelector(text, next))
                if (GesScriptText.IsOpening(text.Tokens[next].Kind)) next = text.Closing(next) + 1;
                else next++;
            shapes = Selected(text, selector, Math.Min(next, close), shapes);
            if (next >= close || shapes.Count == 0) return shapes;
            selector = next;
        }
    }

    private static bool IsSelector(GesScriptText text, int token) => text.Word(token) is [':', >= 'a' and <= 'z', ..] && text.Tokens[token + 1].Kind != TokenKind.Dot;

    // What stands before a bracket: a value, or the store of a handle type.
    private IReadOnlyList<GesShape> SourceOf(GesScriptText text, int bracket)
    {
        if (text.Tokens[bracket - 1].Kind == TokenKind.HandleTypeName) return [HandleShape(text.Word(bracket - 1)) with { Element = StoreMark }];
        if (text.Tokens[bracket - 1].Kind == TokenKind.RightParen && text.Opening(bracket - 1) is > 0 and var open && text.Tokens[open - 1].Kind == TokenKind.HandleTypeName)
            return [HandleShape(text.Word(open - 1)) with { Element = StoreMark }];
        return ShapesBefore(text, bracket);
    }

    // Marks the shape of a store, which is no handle.
    private static readonly IReadOnlyList<GesShape> StoreMark = [new GesShape(GesShapeKind.Other, "store")];

    private IReadOnlyList<GesShape> Selected(GesScriptText text, int selector, int end, IReadOnlyList<GesShape> source)
    {
        var word = text.Word(selector);
        if (source is [{ Kind: GesShapeKind.Handle } store] && store.Element == StoreMark)
        {
            var handle = store with { Element = [] };
            return word switch
            {
                ":keys" => [new GesShape(GesShapeKind.List) { Element = [handle] }],
                ":values" => StateOf(handle) is { Length: > 0 } state ? [new GesShape(GesShapeKind.List) { Element = [new GesShape(GesShapeKind.Type, state)] }] : [],
                ":entries" => [new GesShape(GesShapeKind.List) { Element = [GesBuiltInFields.Entry(handle, StateOf(handle))] }],
                ":argmax" or ":argmin" => [handle],
                _ => []
            };
        }

        switch (word)
        {
            case ":filter" or ":sort" or ":order" or ":take" or ":drop" or ":shuffle" or ":reverse" or ":distinct":
                return source is [{ Kind: GesShapeKind.List }] ? source : [];
            case ":first" or ":last" or ":single" or ":min" or ":max" or ":highest" or ":lowest": return source is [{ Kind: GesShapeKind.List }] ? source[0].Element : [];
            case ":choose" or ":draw": return source is [{ Kind: GesShapeKind.List }] && text.Word(selector + 1) == "1" ? source[0].Element : [];
            case ":any" or ":all" or ":contains" or ":has": return [new GesShape(GesShapeKind.Boolean)];
            case ":select":
                for (var token = selector; token < end; token++)
                    if (text.Tokens[token].Kind == TokenKind.ProjectionArrow)
                        return ExpressionShapes(text, token + 1, end) is { Count: > 0 } element ? [new GesShape(GesShapeKind.List) { Element = element }] : [];
                return [];
            default:
                return word[0] == ':' ? [] : source is [{ Kind: GesShapeKind.List or GesShapeKind.Map }] ? source[0].Element : [];
        }
    }

    // The selector that a name binds in, or -1: the one before it in the same bracket.
    private static int SelectorStart(GesScriptText text, int token)
    {
        for (token--; token >= 0; token--)
        {
            var kind = text.Tokens[token].Kind;
            if (GesScriptText.IsClosing(kind)) token = text.Opening(token);
            else if (GesScriptText.IsOpening(kind)) return -1;
            else if (IsSelector(text, token)) return token;
        }

        return -1;
    }

    // The elements that a selector goes over, which those before it in the same bracket may have changed.
    private IReadOnlyList<GesShape> ElementsBefore(GesScriptText text, int selector)
    {
        var bracket = selector;
        for (bracket--; bracket >= 0; bracket--)
        {
            var kind = text.Tokens[bracket].Kind;
            if (GesScriptText.IsClosing(kind)) bracket = text.Opening(bracket);
            else if (GesScriptText.IsOpening(kind)) break;
        }

        if (bracket < 1 || !IsValueEnd(text, bracket - 1)) return [];
        var source = SourceOf(text, bracket);
        // `@X[:argmax e => ...]` goes over the states.
        if (source is [{ Kind: GesShapeKind.Handle } store] && store.Element == StoreMark) return bracket + 1 == selector && StateOf(store) is { Length: > 0 } state ? [new GesShape(GesShapeKind.Type, state)] : [];
        for (var token = bracket + 1; token < selector;)
        {
            var next = token + 1;
            while (next < selector && !IsSelector(text, next))
                if (GesScriptText.IsOpening(text.Tokens[next].Kind)) next = text.Closing(next) + 1;
                else next++;
            source = Selected(text, token, next, source);
            token = next;
        }

        return Elements(source);
    }
}
