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

/// <summary>How the external types a registry offers differ from the declared ones.</summary>
public enum GesExternalTypeIssueKind
{
    /// <summary>A schema declares the type, field or constructor, but the registry does not have it.</summary>
    Missing,

    /// <summary>The registry lists the type, field or constructor, but no checked declaration has it.</summary>
    Undeclared,

    /// <summary>The registry gives a field or argument a type that fits no type of its declaration.</summary>
    Different
}

/// <summary>One difference that <see cref="GesSchemaSet.CheckExternalTypes"/> found between declared external types and a registry.</summary>
public readonly struct GesExternalTypeIssue
{
    private readonly string? _fieldName;

    internal GesExternalTypeIssue(GesExternalTypeIssueKind kind, string typeName, string fieldName = "", GesExternalTypeConstructorReference? constructor = null)
    {
        Kind = kind;
        TypeName = typeName;
        _fieldName = fieldName;
        Constructor = constructor;
    }

    /// <summary>Gets what is wrong.</summary>
    public GesExternalTypeIssueKind Kind { get; }

    /// <summary>Gets the name of the external type, without the leading <c>:</c>.</summary>
    public string TypeName { get; }

    /// <summary>Gets the field, or with a <see cref="Constructor"/> its argument; empty when the issue is the whole type or constructor.</summary>
    public string FieldName => _fieldName ?? "";

    /// <summary>Gets the constructor, or <see langword="null"/> when the issue is the type or one of its fields.</summary>
    public GesExternalTypeConstructorReference? Constructor { get; }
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

    /// <summary>
    /// Compares the declared <see cref="ExternalTypes"/> with what a registry offers: the types, their fields and constructors and
    /// the kind and unit of each field and argument (specs/PublicApi.md#registry-check). Meant for a test of the embedding; no host
    /// calls it.
    /// </summary>
    /// <param name="registry">The registry as the host gets it. One that lists no <see cref="IGesExternalTypeRegistry.Types"/> is checked for
    /// declared constructors only.</param>
    /// <param name="types">The types the registry is to implement, each with or without the leading <c>:</c>; none means all that the
    /// set declares. Whatever else the registry lists is undeclared.</param>
    /// <returns>What is missing or different in source order, then what is undeclared by its name; empty when both sides agree.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> or <paramref name="types"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The set declares no external type of one of the names.</exception>
    public IReadOnlyList<GesExternalTypeIssue> CheckExternalTypes(IGesExternalTypeRegistry registry, params string[] types)
    {
        if (registry is null) throw new ArgumentNullException(nameof(registry));
        if (types is null) throw new ArgumentNullException(nameof(types));
        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in types)
        {
            var plain = name is not null && name.StartsWith(":", StringComparison.Ordinal) ? name.Substring(1) : name;
            if (plain is null || !_externals.ByName.ContainsKey(plain)) throw new ArgumentException($"The schemas declare no external type '{name}'.", nameof(types));
            selected.Add(plain);
        }

        var listed = registry.Types;
        var definitions = new Dictionary<string, GesExternalTypeDefinition>(StringComparer.Ordinal);
        foreach (var definition in listed ?? []) definitions.TryAdd(definition.Name, definition);
        var issues = new List<GesExternalTypeIssue>();
        var undeclared = new SortedDictionary<string, GesExternalTypeIssue>(GesText.ScalarComparer);
        foreach (var type in ExternalTypes)
        {
            if (selected.Count > 0 && !selected.Contains(type.Name)) continue;
            definitions.Remove(type.Name, out var definition);
            CheckExternalType(type, definition, listed is not null, registry, issues, undeclared);
        }

        foreach (var name in definitions.Keys) undeclared[name] = new GesExternalTypeIssue(GesExternalTypeIssueKind.Undeclared, name);
        issues.AddRange(undeclared.Values);
        return issues;
    }

    private static void CheckExternalType(GesExternalDeclaration type, GesExternalTypeDefinition? definition, bool lists, IGesExternalTypeRegistry registry,
        List<GesExternalTypeIssue> issues, SortedDictionary<string, GesExternalTypeIssue> undeclared)
    {
        var constructors = new IGesExternalTypeConstructor?[type.Constructors.Count];
        var resolved = 0;
        for (var index = 0; index < constructors.Length; index++)
            if ((constructors[index] = registry.Resolve(type.Constructors[index].Reference)) is not null) resolved++;

        // A registry may resolve what it does not list, as the libraries of GES do; without either it does not know the type.
        if (definition is null && lists && resolved == 0)
        {
            issues.Add(new GesExternalTypeIssue(GesExternalTypeIssueKind.Missing, type.Name));
            return;
        }

        if (definition is not null)
        {
            var given = new Dictionary<string, GesExternalTypeFieldDefinition>(StringComparer.Ordinal);
            foreach (var field in definition.Fields) given.Add(field.Name, field);
            foreach (var field in type.Fields)
            {
                if (!given.Remove(field.Name, out var other)) issues.Add(new GesExternalTypeIssue(GesExternalTypeIssueKind.Missing, type.Name, field.Name));
                else if (!Fits(field, other.TypeName, other.Kind, other.Unit)) issues.Add(new GesExternalTypeIssue(GesExternalTypeIssueKind.Different, type.Name, field.Name));
            }

            foreach (var name in given.Keys) undeclared[type.Name + "." + name] = new GesExternalTypeIssue(GesExternalTypeIssueKind.Undeclared, type.Name, name);
        }

        var signatures = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < constructors.Length; index++)
        {
            var constructor = type.Constructors[index];
            signatures.Add(constructor.Reference.SignatureId);
            if (constructors[index] is not { } found)
            {
                issues.Add(new GesExternalTypeIssue(GesExternalTypeIssueKind.Missing, type.Name, "", constructor.Reference));
                continue;
            }

            foreach (var argument in constructor.Arguments)
                foreach (var parameter in found.Definition.Parameters)
                    if (parameter.Name == argument.Name && !Fits(argument, parameter.TypeName, parameter.Kind, parameter.Unit))
                        issues.Add(new GesExternalTypeIssue(GesExternalTypeIssueKind.Different, type.Name, argument.Name, constructor.Reference));
        }

        if (definition is null) return;
        foreach (var constructor in definition.Constructors)
            if (!signatures.Contains(constructor.SignatureId))
                undeclared[constructor.SignatureId] = new GesExternalTypeIssue(GesExternalTypeIssueKind.Undeclared, type.Name, "",
                    new GesExternalTypeConstructorReference(type.Name, new List<GesExternalTypeParameterDefinition>(constructor.Parameters).ConvertAll(parameter => parameter.Name)));
    }

    // Whether the one type a registry gives a field or argument is one of its declared types. `optional` stays uncompared, since a
    // definition cannot say it.
    private static bool Fits(GesSchemaFieldInfo declared, string typeName, GesBytecodeTypeKind? kind, GesQuantityUnit unit)
    {
        foreach (var type in declared.Alternatives)
            if (Fits(type, typeName, kind, unit)) return true;
        return false;
    }

    // A registry's type without a unit keeps the unit of a value, so it fits every unit; one it only knows by name has the name of
    // the declaration. Flags are a Map for a script.
    private static bool Fits(GesSchemaType declared, string typeName, GesBytecodeTypeKind? kind, GesQuantityUnit unit)
    {
        if (kind is not { } given)
            return typeName == (declared.Kind switch
            {
                GesSchemaTypeKind.External => declared.ExternalType,
                GesSchemaTypeKind.Reference => declared.Schema!.Name,
                _ => declared.Kind.ToString()
            }) || typeName == declared.Named || typeName == declared.Union || typeName == declared.TagSet;
        var free = !unit.IsNumericUnit();
        return declared.Kind switch
        {
            GesSchemaTypeKind.Number => given == GesBytecodeTypeKind.Float && free,
            GesSchemaTypeKind.Quantity => given == GesBytecodeTypeKind.Float && (free || (!declared.HasFreeUnit && unit == declared.Unit)),
            GesSchemaTypeKind.Point => given == GesBytecodeTypeKind.Point && (free || (!declared.HasFreeUnit && unit == declared.Unit)),
            GesSchemaTypeKind.Vector => given == GesBytecodeTypeKind.Vector && (free || (!declared.HasFreeUnit && unit == declared.Unit)),
            GesSchemaTypeKind.Flags => given == GesBytecodeTypeKind.Map,
            _ => given.ToString() == declared.Kind.ToString()
        };
    }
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

    private void DeclareExternal(GesSchemaDeclarationSyntax declaration, bool taken)
    {
        if (IsTaken(declaration.Name)) throw Error(Code.DuplicateName, declaration.Offset, $"'{declaration.Name}' is a built-in type.");
        var external = new GesResolvedExternal { Syntax = declaration, Scope = this };
        if (taken || !_externals.ByName.TryAdd(declaration.Name, external)) throw Error(Code.DuplicateName, declaration.Offset, $"'{declaration.Name}' is declared twice.");
        _externals.Ordered.Add(external);
        _ownExternals.Add(external);
    }

    // Refuses the name of an external type wherever a type needs an encoding (specs/Schemas.md#external-types).
    internal void RefuseExternal(string name, int offset)
    {
        if (_externals.ByName.ContainsKey(name))
            throw Error(Code.InvalidExternal, offset, $"':{name}' is an external type, which has no encoding; only extensions and external types name it.");
    }

    // Resolves fields and constructors like the arguments of an extension.
    internal void ResolveExternals(Dictionary<string, GesResolvedDeclaration> all)
    {
        _lets.Clear();
        _inInterface = true;
        foreach (var external in _ownExternals)
        {
            var syntax = external.Syntax;
            var fields = new Dictionary<string, GesResolvedField>(StringComparer.Ordinal);
            external.Fields = new GesResolvedField[syntax.Fields.Length];
            for (var index = 0; index < external.Fields.Length; index++)
            {
                var field = ResolveField(syntax.Fields[index], index, GesSchemaKind.Message, all);
                if (!fields.TryAdd(field.Name, field)) throw Error(Code.DuplicateName, field.Offset, $"'{field.Name}' is declared twice in ':{syntax.Name}'.");
                external.Fields[index] = field;
            }

            var signatures = new HashSet<string>(StringComparer.Ordinal);
            external.Constructors = new GesResolvedField[syntax.Constructors.Length][];
            for (var index = 0; index < external.Constructors.Length; index++)
            {
                var constructor = syntax.Constructors[index];
                var names = new HashSet<string>(StringComparer.Ordinal);
                var arguments = new GesResolvedField[constructor.Arguments.Length];
                for (var position = 0; position < arguments.Length; position++)
                {
                    var argument = constructor.Arguments[position];
                    if (!fields.TryGetValue(argument.Name, out var field))
                        throw Error(Code.InvalidExternal, argument.Offset, $"The argument '{argument.Name}' is no field of ':{syntax.Name}'; a constructor takes values of its fields.");
                    if (!names.Add(argument.Name)) throw Error(Code.DuplicateName, argument.Offset, $"The constructor takes '{argument.Name}' twice.");
                    arguments[position] = argument.Alternatives.Length == 0 ? field : ResolveField(argument, position, GesSchemaKind.Message, all);
                }

                // The labels decide which constructor a call means, whatever their order.
                var signature = GesExternalTypeConstructorReference.CreateSignatureId(syntax.Name, names);
                if (!signatures.Add(signature)) throw Error(Code.DuplicateName, constructor.Offset, $"':{signature}' is declared twice; the labels of two constructors differ, not only their order.");
                external.Constructors[index] = arguments;
            }
        }

        _inInterface = false;
    }
}
