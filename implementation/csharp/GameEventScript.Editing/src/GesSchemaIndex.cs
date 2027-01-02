// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;
using DeclarationKind = GameEventScript.Syntax.GesSchemaDeclarationKind;
using TypeKind = GameEventScript.Api.GesSchemaTypeKind;

namespace GameEventScript.Editing;

// The declarations of a schema set as its sources are written now, by name. It reads only the syntax, so it also answers while a source has
// errors; whether a script may see a declaration is left to the imports.
internal sealed partial class GesSchemaIndex
{
    private const int MaximumDepth = 32;

    // A declaration; its name starts with its sign.
    internal readonly record struct Declared(GesSchemaDeclarationSyntax Syntax, GesSchemaText Source)
    {
        internal int NameStart
        {
            get
            {
                var start = Syntax.NameEnd - Syntax.Name.Length;
                return start > 0 && Source.Text[start - 1] is ':' or '@' or '$' ? start - 1 : start;
            }
        }
    }

    private readonly Dictionary<string, Declared> _types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Declared> _messages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Declared> _imports = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Declared> _handles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Declared>> _extensions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Declared>> _extends = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Declared> _sharedConstants = new(StringComparer.Ordinal);
    private readonly Dictionary<(GesSchemaText Source, string Name), Declared> _locals = [];
    private readonly Dictionary<GesFieldInfo, IReadOnlyList<GesShape>> _shapes = [];
    private readonly Dictionary<string, IReadOnlyList<GesFieldInfo>> _fields = new(StringComparer.Ordinal);

    // The sources in their order; of a name that two of them declare the first counts, as the project's set stands before the modules of GES.
    internal GesSchemaIndex(IReadOnlyList<GesSchemaText> sources)
    {
        Sources = sources;
        foreach (var source in sources)
            foreach (var declaration in source.Syntax.Declarations)
            {
                if (declaration.Name.Length == 0) continue;
                var declared = new Declared(declaration, source);
                switch (declaration.Kind)
                {
                    case DeclarationKind.Message or DeclarationKind.Messages: _messages.TryAdd(declaration.Name, declared); break;
                    case DeclarationKind.Imports: _imports.TryAdd(declaration.Name, declared); break;
                    case DeclarationKind.Handle: _handles.TryAdd(declaration.Name, declared); break;
                    case DeclarationKind.Extension: Add(_extensions, declared); break;
                    case DeclarationKind.Extend: Add(_extends, declared); break;
                    case DeclarationKind.Constant when declaration.Shared: _sharedConstants.TryAdd(declaration.Name, declared); break;
                    case DeclarationKind.Constant: _locals.TryAdd((source, "$" + declaration.Name), declared); break;
                    case DeclarationKind.Parameter: _locals.TryAdd((source, declaration.Name), declared); break;
                    case DeclarationKind.None: break;
                    default: _types.TryAdd(declaration.Name, declared); break;
                }
            }

        static void Add(Dictionary<string, List<Declared>> map, Declared declared)
        {
            if (!map.TryGetValue(declared.Syntax.Name, out var list)) map[declared.Syntax.Name] = list = [];
            list.Add(declared);
        }
    }

    internal IReadOnlyList<GesSchemaText> Sources { get; }

    internal IReadOnlyDictionary<string, Declared> Types => _types;

    internal IReadOnlyDictionary<string, Declared> Messages => _messages;

    internal IReadOnlyDictionary<string, Declared> ImportSets => _imports;

    internal IReadOnlyDictionary<string, Declared> Handles => _handles;

    internal IReadOnlyDictionary<string, List<Declared>> Extensions => _extensions;

    internal Declared? Type(string name) => _types.TryGetValue(name, out var found) ? found : null;

    internal Declared? Message(string name) => _messages.TryGetValue(name, out var found) ? found : null;

    internal Declared? Handle(string name) => _handles.TryGetValue(name, out var found) ? found : null;

    internal Declared? Constant(GesSchemaText source, string name)
        => _locals.TryGetValue((source, "$" + name), out var found) || _sharedConstants.TryGetValue(name, out found) ? found : null;

    internal IEnumerable<string> Constants(GesSchemaText source)
    {
        foreach (var name in _sharedConstants.Keys) yield return name;
        foreach (var ((owner, name), _) in _locals)
            if (owner == source && name[0] == '$') yield return name.Substring(1);
    }

    internal Declared? Parameter(GesSchemaText source, string name) => _locals.TryGetValue((source, name), out var found) ? found : null;

    // The state of a handle type: the projection that it is read through or its whole state, empty without one.
    internal string StateOf(GesShape handle)
        => handle.Projection.Length > 0 ? handle.Projection : Handle(handle.Name)?.Syntax.State ?? "";

    // Fields --------------------------------------------------------------------------------------------------------

    // The fields that a value of a type has, with those it takes from other declarations and those that blocks of `extend` add.
    internal IReadOnlyList<GesFieldInfo> FieldsOfType(string name) => Fields("field", ":" + name, Type(name), 0);

    // The arguments of a message, or of the envelope of a set of messages.
    internal IReadOnlyList<GesFieldInfo> ArgumentsOf(string message) => Fields("argument", message, Message(message), 0);

    private IReadOnlyList<GesFieldInfo> Fields(string prefix, string owner, Declared? declared, int depth)
    {
        if (declared is not { } found || depth > MaximumDepth) return [];
        if (_fields.TryGetValue(owner, out var known)) return known;
        var result = new List<GesFieldInfo>();
        var (syntax, source) = (found.Syntax, found.Source);
        if (syntax.Kind == DeclarationKind.Projection)
        {
            var taken = FieldsOfTypeAt(syntax.State, depth);
            if (syntax.TakesAll)
            {
                foreach (var field in taken)
                    if (!field.IsComputed) result.Add(field);
            }
            else
                foreach (var entry in syntax.Taken)
                {
                    var target = Path(taken, entry.Path, depth);
                    if (entry.Path.Length == 1 && entry.Path[0] == entry.Name)
                    {
                        if (target is not null) result.Add(target);
                        continue;
                    }

                    result.Add(new GesFieldInfo($"{prefix}:{owner}.{entry.Name}", owner, entry.Name, source, entry.Offset)
                    {
                        From = entry.Offset,
                        To = source.EndOfEntry(entry.Offset, source.Text.Length),
                        Alternatives = target?.Alternatives ?? [],
                        IsOptional = target?.IsOptional ?? true
                    });
                }
        }
        else
        {
            var entries = new List<(int Offset, GesSchemaFieldSyntax? Field, GesSchemaWithSyntax? With)>();
            foreach (var field in syntax.Fields) entries.Add((field.Offset, field, null));
            foreach (var field in syntax.Computed) entries.Add((field.Offset, field, null));
            foreach (var with in syntax.Withs) entries.Add((with.Offset, null, with));
            entries.Sort((left, right) => left.Offset.CompareTo(right.Offset));
            foreach (var (_, field, with) in entries)
            {
                if (field is not null) result.Add(Own(prefix, owner, source, syntax, field));
                else
                    foreach (var taken in FieldsOfTypeAt(with!.Name, depth))
                        if (Array.IndexOf(with.Without, taken.Name) < 0) result.Add(taken);
            }

            if (prefix == "field" && _extends.TryGetValue(syntax.Name, out var extends))
                foreach (var extend in extends)
                    foreach (var field in extend.Syntax.Fields) result.Add(Own(prefix, owner, extend.Source, extend.Syntax, field));
        }

        // A list that a cycle cut short is not kept.
        if (depth == 0) _fields[owner] = result;
        return result;
    }

    private IReadOnlyList<GesFieldInfo> FieldsOfTypeAt(string name, int depth) => Fields("field", ":" + name, Type(name), depth + 1);

    private static GesFieldInfo Own(string prefix, string owner, GesSchemaText source, GesSchemaDeclarationSyntax declaration, GesSchemaFieldSyntax field)
    {
        var next = source.Text.Length;
        foreach (var other in declaration.Fields) Next(other.Offset);
        foreach (var other in declaration.Computed) Next(other.Offset);
        foreach (var other in declaration.Lets) Next(other.Offset);
        foreach (var other in declaration.Withs) Next(other.Offset);
        foreach (var other in declaration.Constructors) Next(other.Offset);
        return new GesFieldInfo($"{prefix}:{owner}.{field.Name}", owner, field.Name, source, NameStart(source, field))
        {
            From = field.Offset,
            To = source.EndOfEntry(field.Offset, next),
            IsUnlabeled = field.Unlabeled,
            IsComputed = field.Computed is not null,
            IsOptional = field.Marker == GesSchemaFieldMarker.Optional || field.Default is not null,
            IsKey = field.Marker == GesSchemaFieldMarker.Key,
            Block = field.Block,
            Alternatives = field.Alternatives
        };

        void Next(int offset)
        {
            if (offset > field.Offset && offset < next) next = offset;
        }
    }

    internal static int NameStart(GesSchemaText source, GesSchemaFieldSyntax field)
    {
        var start = field.Offset;
        if (field.Unlabeled) start++;
        while (start < source.Text.Length && source.Text[start] is ' ' or '\t') start++;
        return start;
    }

    private GesFieldInfo? Path(IReadOnlyList<GesFieldInfo> fields, IReadOnlyList<string> path, int depth)
    {
        GesFieldInfo? found = null;
        foreach (var segment in path)
        {
            if (found is not null)
            {
                var type = "";
                foreach (var shape in ShapesOf(found))
                    if (shape.Kind == GesShapeKind.Type) type = type.Length == 0 ? shape.Name : "?";
                fields = depth < MaximumDepth ? FieldsOfTypeAt(type, depth) : [];
            }

            found = Find(fields, segment);
            if (found is null) return null;
        }

        return found;
    }

    internal static GesFieldInfo? Find(IReadOnlyList<GesFieldInfo> fields, string name)
    {
        foreach (var field in fields)
            if (field.Name == name) return field;
        return null;
    }

    // The fields that `.name` may read on a value, those of every alternative that has some.
    internal IReadOnlyList<GesFieldInfo> MembersOf(IReadOnlyList<GesShape> shapes)
    {
        List<GesFieldInfo>? result = null;
        foreach (var shape in shapes)
        {
            var fields = shape.Kind switch
            {
                GesShapeKind.Type => FieldsOfType(shape.Name),
                GesShapeKind.Handle => StateOf(shape) is { Length: > 0 } state ? FieldsOfType(state) : [],
                GesShapeKind.Message => ArgumentsOf(shape.Name),
                _ => []
            };
            if (result is null && fields.Count > 0 && shapes.Count == 1) return fields;
            foreach (var field in fields)
                if (!(result ??= []).Exists(known => known.Key == field.Key)) result.Add(field);
        }

        return result ?? (IReadOnlyList<GesFieldInfo>)[];
    }

    // The one field of a name, or null when alternatives have different ones.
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

    // Shapes -------------------------------------------------------------------------------------------------------

    internal IReadOnlyList<GesShape> ShapesOf(GesFieldInfo field)
    {
        if (_shapes.TryGetValue(field, out var known)) return known;
        return _shapes[field] = field.Source is GesSchemaText source ? ShapesOf(field.Alternatives, source, SelfOf(field)) : [];
    }

    // The schema that `:Self` stands for in a field.
    private static string SelfOf(GesFieldInfo field) => field.Owner[0] == ':' ? field.Owner.Substring(1) : "";

    internal IReadOnlyList<GesShape> ShapesOf(IReadOnlyList<GesSchemaTypeSyntax> alternatives, GesSchemaText source, string self = "")
    {
        var result = new List<GesShape>(alternatives.Count);
        foreach (var alternative in alternatives) Add(result, alternative, source, self, 0);
        return result;
    }

    private void Add(List<GesShape> result, GesSchemaTypeSyntax type, GesSchemaText source, string self, int depth)
    {
        if (depth > MaximumDepth) return;
        switch (type.Kind)
        {
            case TypeKind.Nothing or TypeKind.Failure: return;
            case TypeKind.Reference:
                var name = type.Name == "Self" ? self : type.Name;
                if (Type(name) is not { } declared) result.Add(new GesShape(GesShapeKind.Other, type.Name) { Syntax = type, Source = source });
                else if (declared.Syntax.Kind == DeclarationKind.Union)
                    foreach (var alternative in declared.Syntax.Union) Add(result, alternative, declared.Source, name, depth + 1);
                else if (declared.Syntax.Kind == DeclarationKind.TagSet)
                    result.Add(new GesShape(GesShapeKind.Tag, name) { Tags = TagsBehind(declared.Source, declared.Syntax.NameEnd, declared.Syntax.Tags), Syntax = type, Source = source });
                else result.Add(new GesShape(GesShapeKind.Type, name) { Syntax = type, Source = source });
                return;
            case TypeKind.Handle: result.Add(new GesShape(GesShapeKind.Handle, type.Name) { Projection = type.Projection, Syntax = type, Source = source }); return;
            case TypeKind.Tag: result.Add(new GesShape(GesShapeKind.Tag) { Tags = type.Tags is null ? null : TagsBehind(source, type.Offset, type.Tags), Syntax = type, Source = source }); return;
            case TypeKind.Flags: result.Add(new GesShape(GesShapeKind.Map) { Tags = TagsBehind(source, type.Offset, type.Tags!), Element = [new GesShape(GesShapeKind.Boolean)], Syntax = type, Source = source }); return;
            case TypeKind.Boolean: result.Add(new GesShape(GesShapeKind.Boolean) { Syntax = type, Source = source }); return;
            case TypeKind.List or TypeKind.Map:
                var element = new List<GesShape>();
                foreach (var alternative in type.Element ?? []) Add(element, alternative, source, self, depth + 1);
                result.Add(new GesShape(type.Kind == TypeKind.List ? GesShapeKind.List : GesShapeKind.Map, type.Key) { Element = element, Syntax = type, Source = source });
                return;
            default: result.Add(new GesShape(GesShapeKind.Other) { Syntax = type, Source = source }); return;
        }
    }

    // The tags written behind an offset, in their order.
    private static GesEditTag[] TagsBehind(GesSchemaText source, int offset, string[] tags)
    {
        var result = new List<GesEditTag>(tags.Length);
        for (var index = GesEditTokens.At(source.Tokens, offset); index < source.Tokens.Count && result.Count < tags.Length; index++)
        {
            var token = source.Tokens[index];
            if (token.Kind == GesEditTokenKind.Tag && string.CompareOrdinal(source.Text, token.Start + 1, tags[result.Count], 0, token.End - token.Start - 1) == 0)
                result.Add(new GesEditTag(tags[result.Count], source.Place(token.Start, token.End)));
        }

        return result.ToArray();
    }

    // The tags that a message declares for its delivery.
    internal IReadOnlyList<GesShape> TagsOf(Declared message)
        => message.Syntax.Tags is { Length: > 0 } tags ? [new GesShape(GesShapeKind.Tag) { Tags = TagsBehind(message.Source, TagsStart(message), tags) }] : [];

    // The tags of a message stand behind its arguments, which may have tags too.
    private static int TagsStart(Declared message)
    {
        var (source, end) = (message.Source, message.Source.EndOf(message.Syntax));
        var start = message.Syntax.NameEnd;
        for (var index = GesEditTokens.At(source.Tokens, start); index < source.Tokens.Count && source.Tokens[index].End <= end; index++)
            if (source.Tokens[index].End - source.Tokens[index].Start == 4 && string.CompareOrdinal(source.Text, source.Tokens[index].Start, "tags", 0, 4) == 0) start = source.Tokens[index].Start;
        return start;
    }

    // The tag of this name that a value may be, or null when it is none of a closed set or one of several.
    internal static GesEditTag? TagOf(IReadOnlyList<GesShape> shapes, string name)
    {
        GesEditTag? found = null;
        foreach (var shape in shapes)
            foreach (var tag in shape.Tags ?? [])
            {
                if (tag.Name != name) continue;
                if (found is not null && found.Value.Place != tag.Place) return null;
                found = tag;
            }

        return found;
    }

    // Symbols -----------------------------------------------------------------------------------------------------

    // What a key of this index stands for, or null.
    internal GesEditSymbol? Symbol(string key) => Find(key) is { } found ? found with { Key = key } : null;

    private GesEditSymbol? Find(string key)
    {
        var separator = key.IndexOf(':');
        var (kind, name) = (key.Substring(0, separator), key.Substring(separator + 1));
        switch (kind)
        {
            case "type": return Type(name) is { } type ? Of(type, ":" + name) : null;
            case "message": return Message(name) is { } message ? Of(message, name) : null;
            case "imports": return _imports.TryGetValue(name, out var imports) ? Of(imports, name) : null;
            case "handle": return Handle(name) is { } handle ? Of(handle, "@" + name) : null;
            case "extension":
                if (!_extensions.TryGetValue(name, out var blocks)) return null;
                return Of(blocks[0], ":" + name) with { Places = blocks.ConvertAll(block => block.Source.Place(block.NameStart, block.Syntax.NameEnd)) };
            case "function":
                return Function(key) is { } called ? Of(key, called.Block, called.Member) : null;
            case "parameterOf":
                // An argument of a function or predicate of an extension: the key of the function, then its name.
                var bar2 = name.LastIndexOf('|');
                if (Function(name.Substring(0, bar2)) is not { } function) return null;
                foreach (var argument in function.Member.Arguments)
                {
                    if (argument.Name != name.Substring(bar2 + 1)) continue;
                    var first = NameStart(function.Block.Source, argument);
                    return new GesEditSymbol(key, argument.Name, function.Block.Source.Place(first, first + argument.Name.Length))
                    {
                        Declaration = function.Block.Source.Place(argument.Offset, function.Block.Source.EndOfEntry(argument.Offset, function.Block.Source.Text.Length)),
                        Owner = $":{function.Block.Syntax.Name}.{function.Member.Name}"
                    };
                }
                return null;
            case "module":
                var places = new List<GesEditPlace>();
                foreach (var source in Sources)
                    if (source.Syntax.Module == name)
                    {
                        var at = source.Text.LastIndexOf(name, Math.Max(source.Syntax.ModuleEnd - 1, 0), StringComparison.Ordinal);
                        if (at >= 0) places.Add(source.Place(at, at + name.Length));
                    }
                return places.Count == 0 ? null : new GesEditSymbol(key, name, places[0]) { Text = "module " + name, Places = places };
            case "constant" or "parameter":
                var bar = name.LastIndexOf('|');
                foreach (var source in Sources)
                {
                    if (source.Name != name.Substring(0, bar)) continue;
                    var local = name.Substring(bar + 1);
                    return (kind == "constant" ? Constant(source, local) : Parameter(source, local)) is { } found ? Of(found, kind == "constant" ? "$" + local : local) : null;
                }
                return null;
            case "let":
                var dot = name.IndexOf('.');
                if (Type(name.Substring(0, dot)) is not { } owner) return null;
                foreach (var let in owner.Syntax.Lets)
                {
                    if (let.Name != name.Substring(dot + 1)) continue;
                    var start = owner.Source.Find(let.Name, let.Offset + 3);
                    return start < 0 ? null : new GesEditSymbol(key, let.Name, owner.Source.Place(start, start + let.Name.Length)) { Declaration = owner.Source.Place(let.Offset, owner.Source.EndOfEntry(let.Offset, NextLine(owner.Source, let.Offset))), Owner = ":" + owner.Syntax.Name };
                }
                return null;
            case "field" or "argument":
                var last = name.LastIndexOf('.');
                var fields = kind == "field" ? FieldsOfType(name.Substring(1, last - 1)) : ArgumentsOf(name.Substring(0, last));
                foreach (var field in fields)
                    if (field.Key == key) return Of(field);
                return null;
            case "tag":
                var colon = name.LastIndexOf(':');
                foreach (var source in Sources)
                {
                    if (source.Name != name.Substring(0, colon)) continue;
                    var start = int.Parse(name.Substring(colon + 1), System.Globalization.CultureInfo.InvariantCulture);
                    var end = GesSchemaPlaces.TokenEnd(source.Text, start);
                    var around = source.DeclarationAt(start);
                    return new GesEditSymbol(key, source.Text.Substring(start, end - start), source.Place(start, end))
                    {
                        Declaration = source.Place(start, end),
                        Owner = around is null ? null : GesSchemaText.IsType(around.Kind) ? ":" + around.Name : around.Name
                    };
                }
                return null;
            default: return null;
        }
    }

    internal static GesEditSymbol Of(GesFieldInfo field)
        => new(field.Key, field.Name, new GesEditPlace(field.Source, field.Start, field.Start + field.Name.Length)) { Declaration = new GesEditPlace(field.Source, field.From, field.To), Owner = field.Owner };

    private static GesEditSymbol? Of(string key, Declared block, GesSchemaExtensionMemberSyntax member)
    {
        var start = block.Source.Find(member.Name, member.Offset);
        return start < 0 ? null : new GesEditSymbol(key, $":{block.Syntax.Name}.{member.Name}", block.Source.Place(start, start + member.Name.Length))
        {
            Declaration = block.Source.Place(member.Offset, EndOfMember(block, member)),
            Owner = ":" + block.Syntax.Name
        };
    }

    private (Declared Block, GesSchemaExtensionMemberSyntax Member)? Function(string key)
    {
        var start = key.IndexOf(':') + 1;
        foreach (var (block, member) in Members(key.Substring(start, key.IndexOf('|') - start)))
            if (MemberKey(block, member) == key) return (block, member);
        return null;
    }

    private static int NextLine(GesSchemaText source, int offset) => GesEditTokens.LineEnd(source.Text, offset);

    private static GesEditSymbol Of(Declared declared, string name)
        => new("", name, declared.Source.Place(declared.NameStart, declared.Syntax.NameEnd)) { Declaration = declared.Source.Place(declared.Syntax.Offset, declared.Source.EndOf(declared.Syntax)) };

    internal static int EndOfMember(Declared block, GesSchemaExtensionMemberSyntax member)
    {
        var next = block.Source.EndOf(block.Syntax);
        foreach (var other in block.Syntax.ExtensionMembers)
            if (other.Offset > member.Offset && other.Offset < next) next = other.Offset;
        return block.Source.EndOfEntry(member.Offset, next);
    }

    // Overloads differ in the labels of their arguments.
    internal static string MemberKey(Declared block, GesSchemaExtensionMemberSyntax member)
        => $"function:{block.Syntax.Name}|{member.Name}({string.Join(",", Array.ConvertAll(member.Arguments, argument => argument.Unlabeled ? "_" : argument.Name))})";

    // The functions and predicates of a namespace with this name, or all of them.
    internal IEnumerable<(Declared Block, GesSchemaExtensionMemberSyntax Member)> Members(string space, string? name = null)
    {
        if (!_extensions.TryGetValue(space, out var blocks)) yield break;
        foreach (var block in blocks)
            foreach (var member in block.Syntax.ExtensionMembers)
                if (name is null || member.Name == name) yield return (block, member);
    }
}
