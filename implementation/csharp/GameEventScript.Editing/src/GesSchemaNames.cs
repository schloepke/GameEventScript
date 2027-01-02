// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;
using GameEventScript.Syntax;
using DeclarationKind = GameEventScript.Syntax.GesSchemaDeclarationKind;
using ExpressionKind = GameEventScript.Syntax.GesSchemaExpressionKind;
using TypeKind = GameEventScript.Api.GesSchemaTypeKind;

namespace GameEventScript.Editing;

// The names in schema sources and what they stand for. A name with a sign is found by its token, also in a declaration that could not be
// read; a bare one only where the syntax says what it is.
internal sealed partial class GesSchemaIndex
{
    private readonly Dictionary<GesSchemaText, List<GesEditName>> _names = [];

    // The names of a source in their order, without those whose meaning is not known.
    internal IReadOnlyList<GesEditName> NamesOf(GesSchemaText source)
    {
        if (_names.TryGetValue(source, out var names)) return names;
        var finder = new NameFinder(this, source);
        return _names[source] = finder.Run();
    }

    // The key of a type name that stands behind a colon: also a set of messages, which a route names so.
    internal string? TypeKey(string name) => _types.ContainsKey(name) ? "type:" + name : Message(name) is { Syntax.Kind: DeclarationKind.Messages } ? "message:" + name : null;

    internal string? MessageKey(string name) => _messages.ContainsKey(name) ? "message:" + name : _imports.ContainsKey(name) ? "imports:" + name : null;

    private sealed class NameFinder(GesSchemaIndex index, GesSchemaText source)
    {
        private readonly Dictionary<int, GesEditName> _found = [];
        private readonly string _text = source.Text;

        internal List<GesEditName> Run()
        {
            if (source.Syntax.Module.Length > 0)
            {
                var start = _text.LastIndexOf(source.Syntax.Module, Math.Max(source.Syntax.ModuleEnd - 1, 0), StringComparison.Ordinal);
                if (start >= 0) Add(start, start + source.Syntax.Module.Length, "module:" + source.Syntax.Module, true);
            }

            foreach (var declaration in source.Syntax.Declarations) Declaration(declaration);
            foreach (var token in source.Tokens)
            {
                if (_found.ContainsKey(token.Start)) continue;
                var name = _text.Substring(token.Start, token.End - token.Start);
                var key = token.Kind switch
                {
                    GesEditTokenKind.Type => index.TypeKey(name.Substring(1)),
                    GesEditTokenKind.Handle when index.Handle(name.Substring(1)) is not null => "handle:" + name.Substring(1),
                    GesEditTokenKind.Constant => ConstantKey(name.Substring(1)),
                    GesEditTokenKind.UpperWord => index.MessageKey(name),
                    _ => null
                };
                if (key is not null) Add(token.Start, token.End, key);
            }

            var result = new List<GesEditName>(_found.Values);
            result.Sort((left, right) => left.Start.CompareTo(right.Start));
            return result;
        }

        private void Add(int start, int end, string? key, bool isDeclaration = false)
        {
            if (key is not null && start >= 0 && end > start) _found.TryAdd(start, new GesEditName(start, end, key, isDeclaration));
        }

        // A bare name that the syntax places; a quoted one in backticks stays without a meaning.
        private void Bare(int offset, string name, string? key, bool isDeclaration = false)
        {
            if (name.Length > 0 && offset + name.Length <= _text.Length && string.CompareOrdinal(_text, offset, name, 0, name.Length) == 0) Add(offset, offset + name.Length, key, isDeclaration);
        }

        private string? ConstantKey(string name)
            => index.Constant(source, name) is { } constant ? $"constant:{constant.Source.Name}|{name}" : null;

        private void Declaration(GesSchemaDeclarationSyntax declaration)
        {
            if (declaration.Name.Length > 0 && declaration.NameEnd >= declaration.Name.Length)
            {
                var sign = declaration.Kind is DeclarationKind.Parameter or DeclarationKind.Message or DeclarationKind.Messages or DeclarationKind.Imports ? 0 : 1;
                var key = declaration.Kind switch
                {
                    DeclarationKind.Constant => $"constant:{source.Name}|{declaration.Name}",
                    DeclarationKind.Parameter => $"parameter:{source.Name}|{declaration.Name}",
                    DeclarationKind.Message or DeclarationKind.Messages => "message:" + declaration.Name,
                    DeclarationKind.Imports => "imports:" + declaration.Name,
                    DeclarationKind.Handle => "handle:" + declaration.Name,
                    DeclarationKind.Extension => "extension:" + declaration.Name,
                    DeclarationKind.Extend => index.TypeKey(declaration.Name),
                    DeclarationKind.None => null,
                    _ => "type:" + declaration.Name
                };
                Add(declaration.NameEnd - declaration.Name.Length - sign, declaration.NameEnd, key, declaration.Kind != DeclarationKind.Extend);
            }

            if (declaration.IsBroken) return;
            var isMessage = declaration.Kind is DeclarationKind.Message or DeclarationKind.Messages;
            var fields = isMessage ? index.ArgumentsOf(declaration.Name) : GesSchemaText.IsType(declaration.Kind) || declaration.Kind == DeclarationKind.Extend ? index.FieldsOfType(declaration.Name) : [];
            var scope = new Scope(declaration, fields);
            foreach (var field in declaration.Fields) Field(field, scope, isMessage ? $"argument:{declaration.Name}." : $"field::{declaration.Name}.");
            foreach (var field in declaration.Computed) Field(field, scope, $"field::{declaration.Name}.");
            foreach (var let in declaration.Lets)
            {
                var start = source.Find(let.Name, let.Offset + 3);
                Add(start, start + let.Name.Length, $"let:{declaration.Name}.{let.Name}", true);
            }

            foreach (var with in declaration.Withs)
                for (var without = 0; without < with.Without.Length; without++)
                    Bare(with.WithoutOffsets[without], with.Without[without], Find(index.FieldsOfType(with.Name), with.Without[without])?.Key);
            foreach (var alternative in declaration.Union) Type(alternative, scope);
            if (declaration.Kind == DeclarationKind.TagSet) Tags(TagsBehind(source, declaration.NameEnd, declaration.Tags));
            if (declaration.Kind == DeclarationKind.Message && index.TagsOf(new Declared(declaration, source)) is [var delivery]) Tags(delivery.Tags!);
            foreach (var taken in declaration.Taken) Taken(declaration, taken);
            if (declaration.Filter is { } filter) Expression(filter, new Scope(declaration, index.FieldsOfType(declaration.State)));
            foreach (var member in declaration.ExtensionMembers)
            {
                var block = new Declared(declaration, source);
                var start = source.Find(member.Name, member.Offset);
                Add(start, start + member.Name.Length, MemberKey(block, member), true);
                foreach (var argument in member.Arguments)
                    foreach (var alternative in argument.Alternatives) Type(alternative, null);
                foreach (var alternative in member.Result) Type(alternative, null);
            }

            foreach (var constructor in declaration.Constructors)
                foreach (var argument in constructor.Arguments)
                {
                    Bare(NameStart(source, argument), argument.Name, Find(fields, argument.Name)?.Key);
                    foreach (var alternative in argument.Alternatives) Type(alternative, null);
                }

            foreach (var route in declaration.Routes)
                foreach (var line in route.Lines)
                {
                    var self = new Scope(declaration, []) { Self = new GesShape(GesShapeKind.Handle, line.Attached ? line.Handle : route.Root) };
                    if (line.ChangeRule is { } change) Expression(change, self);
                    if (line.Visibility is { } visibility) Expression(visibility, self);
                }

            foreach (var entry in declaration.ImportEntries) Import(entry.Import);
        }

        private void Import(GesImportSyntax import)
        {
            foreach (var item in import.Items)
                At(item.Place, item.Kind switch
                {
                    GesImportItemKind.Module => "module:" + item.Name,
                    GesImportItemKind.Extension => index._extensions.ContainsKey(item.Name) ? "extension:" + item.Name : null,
                    GesImportItemKind.Message => index.MessageKey(item.Name),
                    _ => null
                });
            if (import.Origin is { } origin) At(origin, "module:" + origin.Text);

            void At(GesImportName name, string? key)
            {
                if (key?.StartsWith("module:", StringComparison.Ordinal) == true && !Exists(name.Text)) return;
                Add(source.Lines.OffsetOf(name.Line, name.Column), source.Lines.OffsetOf(name.EndLine, name.EndColumn), key);
            }

            bool Exists(string module)
            {
                foreach (var other in index.Sources)
                    if (other.Syntax.Module == module) return true;
                return false;
            }
        }

        // What the bare names of a declaration may stand for: its fields, lets and the parameters of the file, and what an expression binds.
        private sealed class Scope(GesSchemaDeclarationSyntax declaration, IReadOnlyList<GesFieldInfo> fields)
        {
            internal GesSchemaDeclarationSyntax Declaration { get; } = declaration;

            internal IReadOnlyList<GesFieldInfo> Fields { get; } = fields;

            internal List<(string Name, IReadOnlyList<GesShape> Shapes)> Bound { get; } = [];

            internal GesShape? Self { get; init; }
        }

        private void Field(GesSchemaFieldSyntax field, Scope scope, string prefix)
        {
            Bare(NameStart(source, field), field.Name, prefix + field.Name, true);
            foreach (var alternative in field.Alternatives) Type(alternative, scope);
            if (field.Default is { } value) Default(value, index.ShapesOf(field.Alternatives, source, scope.Declaration.Name), scope);
            if (field.Computed is { } computed) Expression(computed, scope);
        }

        private void Default(GesSchemaDefaultSyntax value, IReadOnlyList<GesShape> shapes, Scope scope)
        {
            if (value.Value is { } number) Value(number, scope);
            if (value.Tag is { } tag) Tag(tag, value.Offset, shapes);
            foreach (var entry in value.Record ?? [])
            {
                var field = index.MemberOf(shapes, entry.Name);
                Bare(entry.Offset, entry.Name, field?.Key);
                Default(entry.Value, field is null ? [] : index.ShapesOf(field), scope);
            }
        }

        private void Value(GesSchemaValueSyntax? value, Scope? scope)
        {
            if (value is not { Name.Length: > 0 } || scope is null) return;
            Bare(value.Offset, value.Name, NameKey(value.Name, scope));
        }

        private string? NameKey(string name, Scope scope)
        {
            if (Find(scope.Fields, name) is { } field) return field.Key;
            foreach (var let in scope.Declaration.Lets)
                if (let.Name == name) return $"let:{scope.Declaration.Name}.{name}";
            return index.Parameter(source, name) is null ? null : $"parameter:{source.Name}|{name}";
        }

        private void Tags(IReadOnlyList<GesEditTag> tags)
        {
            foreach (var tag in tags) Add(tag.Place.Start, tag.Place.End, tag.Key, true);
        }

        private void Tag(string name, int offset, IReadOnlyList<GesShape> shapes)
        {
            if (TagOf(shapes, name) is not { } tag) return;
            var start = source.Find(name, offset);
            if (start > 0) Add(start - 1, start + name.Length, tag.Key);
        }

        private void Type(GesSchemaTypeSyntax type, Scope? scope)
        {
            if (type.Kind is TypeKind.Tag or TypeKind.Flags && type.Tags is { } tags) Tags(TagsBehind(source, type.Offset, tags));
            foreach (var element in type.Element ?? []) Type(element, scope);
            Constraints(type.Constraints, scope);
            foreach (var axis in type.Axes ?? []) Constraints(axis.Constraints, scope);
            if (scope is null) return;
            if (type.MaxName.Length > 0) Bare(type.MaxOffset, type.MaxName, NameKey(type.MaxName, scope));
            Sibling(type.AnchorOffset, type.AnchorName);
            Sibling(type.RelativeToOffset, type.RelativeTo);
            for (var root = 0; root < type.Roots.Length; root++) Sibling(type.RootOffsets[root], type.Roots[root]);
            if (type.When.Length > 0)
            {
                var when = Find(scope.Fields, type.When);
                Sibling(type.WhenOffset, type.When);
                foreach (var tag in type.WhenTags) Tag(tag.Tag, tag.Offset, when is null ? [] : index.ShapesOf(when));
            }

            if (type.EntryList is not { } list || Find(scope.Fields, type.AnchorName) is not { } handle) return;
            var entries = index.MemberOf(index.ShapesOf(handle), list.List);
            Bare(list.ListOffset, list.List, entries?.Key);

            void Sibling(int offset, string name)
            {
                if (name.Length > 0) Bare(offset, name, Find(scope.Fields, name)?.Key);
            }
        }

        private void Constraints(GesSchemaConstraintsSyntax constraints, Scope? scope)
        {
            Value(constraints.Lower, scope);
            Value(constraints.Upper, scope);
            Value(constraints.Step, scope);
            Value(constraints.Delta, scope);
        }

        private void Taken(GesSchemaDeclarationSyntax declaration, GesSchemaTakenSyntax taken)
        {
            var fields = index.FieldsOfType(declaration.State);
            if (taken.Path.Length != 1 || taken.Path[0] != taken.Name || taken.PathOffsets[0] != taken.Offset) Bare(taken.Offset, taken.Name, $"field::{declaration.Name}.{taken.Name}", true);
            for (var segment = 0; segment < taken.Path.Length; segment++)
            {
                if (Find(fields, taken.Path[segment]) is not { } field) return;
                Bare(taken.PathOffsets[segment], taken.Path[segment], field.Key);
                fields = index.MembersOf(index.ShapesOf(field));
            }
        }

        // The names of an expression; gives what its value is known to be.
        private IReadOnlyList<GesShape> Expression(GesSchemaExpressionSyntax expression, Scope scope)
        {
            switch (expression.Kind)
            {
                case ExpressionKind.Name:
                    for (var bound = scope.Bound.Count - 1; bound >= 0; bound--)
                        if (scope.Bound[bound].Name == expression.Name) return scope.Bound[bound].Shapes;
                    Bare(expression.Offset, expression.Name, NameKey(expression.Name, scope));
                    return Find(scope.Fields, expression.Name) is { } field ? index.ShapesOf(field) : [];
                case ExpressionKind.Self: return scope.Self is null ? [] : [scope.Self];
                case ExpressionKind.Party:
                    foreach (var party in scope.Declaration.Parties)
                        if (party.Name == expression.Name) return index.ShapesOf([party.Type], source);
                    return [];
                case ExpressionKind.Member:
                    var shapes = Expression(expression.Children[0], scope);
                    if (index.MemberOf(shapes, expression.Name) is not { } member) return [];
                    // The place of a member access may be its dot.
                    var start = expression.Offset;
                    while (start < _text.Length && _text[start] is '.' or ' ' or '\t') start++;
                    Bare(start, expression.Name, member.Key);
                    return index.ShapesOf(member);
                case ExpressionKind.Binary:
                    var left = Expression(expression.Children[0], scope);
                    var right = Expression(expression.Children[1], scope);
                    if (expression.Children[0] is { Kind: ExpressionKind.Tag } first) Tag(first.Name, first.Offset, right);
                    if (expression.Children[1] is { Kind: ExpressionKind.Tag } second) Tag(second.Name, second.Offset, left);
                    return [];
                case ExpressionKind.Sum or ExpressionKind.Count or ExpressionKind.Any or ExpressionKind.All or ExpressionKind.Select:
                    var list = Expression(expression.Children[0], scope);
                    var element = new List<GesShape>();
                    foreach (var shape in list)
                        if (shape.Kind == GesShapeKind.List) element.AddRange(shape.Element);
                    scope.Bound.Add((expression.Name, element));
                    for (var child = 1; child < expression.Children.Length; child++) Expression(expression.Children[child], scope);
                    scope.Bound.RemoveAt(scope.Bound.Count - 1);
                    return [];
                default:
                    foreach (var child in expression.Children) Expression(child, scope);
                    return [];
            }
        }
    }
}
