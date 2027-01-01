// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

/// <summary>
/// A function or predicate that an <c>extension</c> block of a schema source declares: the arguments a script calls it with and
/// the types of its result. A declaration describes; a compiler imports it, and no Program, Host or registry reads it (specs/Schemas.md#extensions).
/// </summary>
public sealed class GesExtensionDeclaration
{
    internal GesExtensionDeclaration(GesResolvedExtension extension)
    {
        Module = extension.Scope.Module;
        Namespace = extension.Namespace;
        Name = extension.Syntax.Name;
        IsPredicate = extension.Syntax.IsPredicate;
        Arguments = new GesReadOnlyArray<GesSchemaFieldInfo>(Array.ConvertAll(extension.Arguments, argument => new GesSchemaFieldInfo(argument)));
        Result = GesSchema.Types(extension.Result);
        IsResultOptional = IsPredicate || extension.Syntax.ResultOptional;
        Reference = new GesExtensionReference(Namespace, Name, GesFileScope.Labels(extension.Syntax));
    }

    /// <summary>Gets the module of the source whose block declares it; empty when that source names none. Blocks of one namespace may
    /// stand in several modules (specs/Schemas.md#schema-modules).</summary>
    public string Module { get; }

    /// <summary>Gets the namespace without the leading <c>:</c>, its segments joined by dots, such as <c>navigation.core</c>.</summary>
    public string Namespace { get; }

    /// <summary>Gets the name of the function or predicate.</summary>
    public string Name { get; }

    /// <summary>Gets whether it is declared as a predicate.</summary>
    public bool IsPredicate { get; }

    /// <summary>Gets the arguments in the order a call writes them. A default, key or block marker never stands on one.</summary>
    public GesReadOnlyArray<GesSchemaFieldInfo> Arguments { get; }

    /// <summary>Gets the types of the result: one, or the alternatives of a union in source order. That of a predicate is one Boolean,
    /// that of a function called for its effect one Nothing.</summary>
    public GesReadOnlyArray<GesSchemaType> Result { get; }

    /// <summary>Gets whether the result may be nothing because it is written <c>optional</c>; always true for a predicate.</summary>
    public bool IsResultOptional { get; }

    /// <summary>Gets the identity a call and a registry use: the namespace, the name and the ordered argument labels.</summary>
    public GesExtensionReference Reference { get; }
}

internal sealed class GesResolvedExtension
{
    internal string Namespace { get; init; } = "";

    internal GesSchemaExtensionMemberSyntax Syntax { get; init; } = null!;

    internal GesFileScope Scope { get; init; } = null!;

    internal GesResolvedField[] Arguments { get; set; } = [];

    internal GesResolvedType[] Result { get; set; } = [];
}

// The namespaces, names and signatures that the extension blocks of a set declare, each with its first location, since any
// block of any source may add to a namespace (specs/Schemas.md#extensions).
internal sealed class GesExtensionNames
{
    internal List<GesResolvedExtension> Ordered { get; } = [];

    internal Dictionary<string, GesSourceLocation> Namespaces { get; } = new(StringComparer.Ordinal);

    // By namespace and name joined with a dot, as a nested namespace would be written.
    internal Dictionary<string, (bool IsPredicate, GesSourceLocation Location)> Names { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, GesSourceLocation> Signatures { get; } = new(StringComparer.Ordinal);
}

internal sealed partial class GesFileScope
{
    private readonly List<GesResolvedExtension> _ownExtensions = [];

    internal static string[] Labels(GesSchemaExtensionMemberSyntax member) => Array.ConvertAll(member.Arguments, argument => argument.Unlabeled ? "_" : argument.Name);

    // Declares the members of one block: a signature stands once in the set, a name is a function or a predicate, and none is
    // a namespace as well, since `:a.b.c` names the function `c` of `:a.b`, never a member of the result of `:a.b`.
    private void DeclareExtension(GesSchemaDeclarationSyntax declaration, GesExtensionNames names)
    {
        // Every namespace above the declared one is one too; one of a single segment equals no function.
        var segments = declaration.Name.Split('.');
        for (var count = 2; count <= segments.Length; count++) DeclareNamespace(string.Join(".", segments, 0, count), declaration.Offset, names);

        foreach (var member in declaration.ExtensionMembers)
        {
            var location = Location(member.Offset);
            var path = declaration.Name + "." + member.Name;
            var signature = path + "(" + string.Join(",", Labels(member)) + ")";
            if (names.Signatures.TryGetValue(signature, out var first))
                Report(Error(Code.DuplicateName, member.Offset, $"':{signature}' is declared twice, first at {Place(first)}.", first));
            else if (names.Names.TryGetValue(path, out var other) && other.IsPredicate != member.IsPredicate)
                Report(Error(Code.DuplicateName, member.Offset, $"':{path}' is a {(other.IsPredicate ? "predicate" : "function")} at {Place(other.Location)}; one name is not both.", other.Location));
            else if (names.Namespaces.TryGetValue(path, out var space))
                Report(Error(Code.DuplicateName, member.Offset, $"':{path}' is a namespace at {Place(space)}, whose functions a call could not tell from members of a result.", space));
            names.Signatures.TryAdd(signature, location);
            names.Names.TryAdd(path, (member.IsPredicate, location));
            var extension = new GesResolvedExtension { Namespace = declaration.Name, Syntax = member, Scope = this };
            names.Ordered.Add(extension);
            _ownExtensions.Add(extension);
        }
    }

    private void DeclareNamespace(string name, int offset, GesExtensionNames names)
    {
        if (names.Names.TryGetValue(name, out var function))
            Report(Error(Code.DuplicateName, offset, $"':{name}' is a {(function.IsPredicate ? "predicate" : "function")} at {Place(function.Location)}; a namespace of its name would hide members of its result.", function.Location));
        names.Namespaces.TryAdd(name, Location(offset));
    }

    // Resolves arguments and results like those of a message, without lets; what a named type or schema holds stays unchecked
    // here, also an anchor that looks for a record around it.
    internal void ResolveExtensions(Dictionary<string, GesResolvedDeclaration> all)
    {
        _lets.Clear();
        _inInterface = true;
        foreach (var extension in _ownExtensions)
        {
            var syntax = extension.Syntax;
            var names = new HashSet<string>(StringComparer.Ordinal);
            var arguments = new List<GesResolvedField>(syntax.Arguments.Length);
            for (var index = 0; index < syntax.Arguments.Length; index++)
            {
                var argument = syntax.Arguments[index];
                if (!names.Add(argument.Name)) Report(Error(Code.DuplicateName, argument.Offset, $"'{argument.Name}' is declared twice in ':{extension.Namespace}.{syntax.Name}'."));
                try { arguments.Add(ResolveField(argument, index, GesSchemaKind.Message, all)); }
                catch (GesSchemaException error) { Report(error); }
            }

            extension.Arguments = arguments.ToArray();
            try
            {
                extension.Result = syntax.IsPredicate ? [new GesResolvedType { Kind = GesSchemaTypeKind.Boolean, Offset = syntax.Offset }] : ResolveUnion(syntax.Result, all, parts: true);
                if (syntax.ResultOptional && extension.Result.Length > 1 && Array.Exists(extension.Result, alternative => alternative.Kind == GesSchemaTypeKind.Nothing))
                    throw Error(Code.InvalidUnion, syntax.ResultOffset, "A union with Nothing already holds an absent value; it is not optional as well.");
            }
            catch (GesSchemaException error) { Report(error); }
        }

        _inInterface = false;
    }
}
