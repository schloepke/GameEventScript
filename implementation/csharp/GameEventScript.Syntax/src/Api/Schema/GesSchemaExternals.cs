// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

/// <summary>
/// A type of the application that an <c>external</c> block of a schema source declares: the fields a script reads and the
/// constructors it calls. A declaration describes; it has no encoding, a compiler imports it, and no Program, Host or registry reads it
/// (specs/Schemas.md#external-types).
/// </summary>
public sealed class GesExternalDeclaration
{
    internal GesExternalDeclaration(GesResolvedExternal external)
    {
        Module = external.Scope.Module;
        Name = external.Syntax.Name;
        Fields = new GesReadOnlyArray<GesSchemaFieldInfo>(Array.ConvertAll(external.Fields, field => new GesSchemaFieldInfo(field)));
        Constructors = new GesReadOnlyArray<GesExternalConstructorDeclaration>(Array.ConvertAll(external.Constructors, constructor => new GesExternalConstructorDeclaration(Name, constructor)));
    }

    /// <summary>Gets the module of the source that declares it; empty when that source names none (specs/Schemas.md#schema-modules).</summary>
    public string Module { get; }

    /// <summary>Gets the type name without the leading <c>:</c>.</summary>
    public string Name { get; }

    /// <summary>Gets the fields in source order. A default, key or block marker never stands on one.</summary>
    public GesReadOnlyArray<GesSchemaFieldInfo> Fields { get; }

    /// <summary>Gets the constructors in source order; empty when only the application makes values of the type.</summary>
    public GesReadOnlyArray<GesExternalConstructorDeclaration> Constructors { get; }
}

/// <summary>One <c>constructor (...)</c> of an <c>external</c> block.</summary>
public sealed class GesExternalConstructorDeclaration
{
    internal GesExternalConstructorDeclaration(string typeName, GesResolvedField[] arguments)
    {
        Arguments = new GesReadOnlyArray<GesSchemaFieldInfo>(Array.ConvertAll(arguments, argument => new GesSchemaFieldInfo(argument)));
        Reference = new GesExternalTypeConstructorReference(typeName, Array.ConvertAll(arguments, argument => argument.Name));
    }

    /// <summary>Gets the arguments in source order, each with the types it names itself or else those of its field. A call writes
    /// every label, in any order.</summary>
    public GesReadOnlyArray<GesSchemaFieldInfo> Arguments { get; }

    /// <summary>Gets the identity a call and a registry use: the type name and the set of labels.</summary>
    public GesExternalTypeConstructorReference Reference { get; }
}

public sealed partial class GesSchemaSet
{
    private readonly GesExternalNames _externals = new();

    // The external types in source order, as an import brings them.
    internal IReadOnlyList<GesResolvedExternal> Externals => _externals.Ordered;

    internal GesResolvedExternal? FindExternal(string name) => _externals.ByName.TryGetValue(name, out var external) ? external : null;

    /// <summary>Gets the external types that the <c>external</c> blocks of all sources declare, in source order. They are no schemas:
    /// <see cref="Schemas"/> does not list them, and no hash or generated code contains them.</summary>
    public GesReadOnlyArray<GesExternalDeclaration> ExternalTypes { get; private set; }
}

internal sealed class GesResolvedExternal
{
    internal GesSchemaDeclarationSyntax Syntax { get; init; } = null!;

    internal GesFileScope Scope { get; init; } = null!;

    internal GesResolvedField[] Fields { get; set; } = [];

    // The arguments of each constructor.
    internal GesResolvedField[][] Constructors { get; set; } = [];

    internal GesExternalDeclaration Public { get; set; } = null!;
}

// The external types of a set, in source order and by name.
internal sealed class GesExternalNames
{
    internal List<GesResolvedExternal> Ordered { get; } = [];

    internal Dictionary<string, GesResolvedExternal> ByName { get; } = new(StringComparer.Ordinal);
}

internal sealed partial class GesFileScope
{
    private readonly List<GesResolvedExternal> _ownExternals = [];
    private GesExternalNames _externals = new();

    // Whether an `extension` or `external` block is being resolved, whose types may name external types and hold one type with
    // several units.
    private bool _inInterface;

    // Whether the source is one of GES's own, which may declare the types of the geometry library under their built-in names.
    internal bool Builtin { get; init; }

    private bool IsTaken(string name) => GesSchemaTypeNames.IsBuiltIn(name) && !(Builtin && name is "Box" or "Poly" or "Disc");

    // Refuses the name of an external type wherever a type needs an encoding (specs/Schemas.md#external-types).
    internal void RefuseExternal(string name, int offset)
    {
        if (_externals.ByName.ContainsKey(name))
            throw Mismatch(name, Code.InvalidExternal, offset, $"':{name}' is an external type, which has no encoding; only extensions and external types name it.");
    }

    // Resolves fields and constructors like the arguments of an extension.
    internal void ResolveExternals(Dictionary<string, GesResolvedDeclaration> all)
    {
        _lets.Clear();
        _inInterface = true;
        foreach (var external in _ownExternals)
        {
            var syntax = external.Syntax;
            var fields = new Dictionary<string, GesResolvedField?>(StringComparer.Ordinal);
            var resolved = new List<GesResolvedField>(syntax.Fields.Length);
            // The names that its broken parts may declare.
            GesResolvedDeclaration? holder = null;
            if (syntax.IsIncomplete) AddPossible(syntax, holder = new GesResolvedDeclaration { Name = syntax.Name, Scope = this, Syntax = syntax });
            for (var index = 0; index < syntax.Fields.Length; index++)
            {
                var written = syntax.Fields[index];
                if (!fields.TryAdd(written.Name, null)) Report(Error(Code.DuplicateName, written.Offset, $"'{written.Name}' is declared twice in ':{syntax.Name}'."));
                try
                {
                    var field = ResolveField(written, index, GesSchemaKind.Message, all);
                    resolved.Add(field);
                    fields[field.Name] ??= field;
                }
                catch (GesSchemaException error) { Report(error); }
            }

            external.Fields = resolved.ToArray();
            var signatures = new HashSet<string>(StringComparer.Ordinal);
            external.Constructors = new GesResolvedField[syntax.Constructors.Length][];
            for (var index = 0; index < external.Constructors.Length; index++)
            {
                var constructor = syntax.Constructors[index];
                var names = new HashSet<string>(StringComparer.Ordinal);
                var arguments = new List<GesResolvedField>(constructor.Arguments.Length);
                for (var position = 0; position < constructor.Arguments.Length; position++)
                {
                    var argument = constructor.Arguments[position];
                    try
                    {
                        if (!names.Add(argument.Name)) throw Error(Code.DuplicateName, argument.Offset, $"The constructor takes '{argument.Name}' twice.");
                        if (!fields.TryGetValue(argument.Name, out var field))
                            throw MissingField(holder, argument.Name, Code.InvalidExternal, argument.Offset,
                                $"The argument '{argument.Name}' is no field of ':{syntax.Name}'; a constructor takes values of its fields.");
                        if (argument.Alternatives.Length > 0) field = ResolveField(argument, position, GesSchemaKind.Message, all);
                        if (field is not null) arguments.Add(field);
                    }
                    catch (GesSchemaException error) { Report(error); }
                }

                // The labels decide which constructor a call means, whatever their order.
                var signature = GesExternalTypeConstructorReference.CreateSignatureId(syntax.Name, names);
                if (!signatures.Add(signature)) Report(Error(Code.DuplicateName, constructor.Offset, $"':{signature}' is declared twice; the labels of two constructors differ, not only their order."));
                external.Constructors[index] = arguments.ToArray();
            }
        }

        _inInterface = false;
    }
}
