// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>How the extensions a registry offers differ from the declared ones.</summary>
public enum GesExtensionIssueKind
{
    /// <summary>A schema declares the function or predicate, but the registry does not resolve it.</summary>
    Missing,

    /// <summary>The registry lists the function or predicate, but no checked namespace declares it.</summary>
    Undeclared
}

/// <summary>One difference that <see cref="GesRegistryChecks.CheckExtensions"/> found between declared extensions and a registry.</summary>
public readonly struct GesExtensionIssue
{
    internal GesExtensionIssue(GesExtensionIssueKind kind, GesExtensionReference reference)
    {
        Kind = kind;
        Reference = reference;
    }

    /// <summary>Gets what is wrong.</summary>
    public GesExtensionIssueKind Kind { get; }

    /// <summary>Gets the function or predicate: the declared one that is missing, or the registry's one that is not declared.</summary>
    public GesExtensionReference Reference { get; }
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

/// <summary>One difference that <see cref="GesRegistryChecks.CheckExternalTypes"/> found between declared external types and a registry.</summary>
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

/// <summary>Compares the extensions and external types a schema set declares with what the registries of an application offer.</summary>
public static class GesRegistryChecks
{
    /// <summary>
    /// Compares the declared <see cref="GesSchemaSet.Extensions"/> with what a registry offers, by namespace, name and ordered labels
    /// (specs/PublicApi.md#registry-check). Meant for a test of the embedding; no host calls it.
    /// </summary>
    /// <param name="set">The set that declares them.</param>
    /// <param name="registry">The registry as the host gets it. One that lists no <see cref="IGesExtensionRegistry.References"/> is checked for
    /// missing functions only.</param>
    /// <param name="namespaces">The namespaces the registry is to implement, such as <c>navigation.core</c>, each without those below it; none
    /// means all that the set declares. Whatever else the registry lists is undeclared.</param>
    /// <returns>The missing functions in source order, then the undeclared ones by their signature; empty when both sides agree.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="set"/>, <paramref name="registry"/> or <paramref name="namespaces"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The set declares nothing in one of the namespaces.</exception>
    public static IReadOnlyList<GesExtensionIssue> CheckExtensions(this GesSchemaSet set, IGesExtensionRegistry registry, params string[] namespaces)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (registry is null) throw new ArgumentNullException(nameof(registry));
        if (namespaces is null) throw new ArgumentNullException(nameof(namespaces));
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var extension in set.Extensions) declared.Add(extension.Namespace);
        foreach (var name in namespaces)
            if (name is null || !declared.Contains(name)) throw new ArgumentException($"The schemas declare no extension namespace '{name}'.", nameof(namespaces));
        if (namespaces.Length > 0) declared.IntersectWith(namespaces);

        var issues = new List<GesExtensionIssue>();
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        foreach (var extension in set.Extensions)
        {
            if (!declared.Contains(extension.Namespace)) continue;
            signatures.Add(extension.Reference.SignatureId);
            if (registry.Resolve(extension.Reference) is null) issues.Add(new GesExtensionIssue(GesExtensionIssueKind.Missing, extension.Reference));
        }

        if (registry.References is not { } references) return issues;
        var undeclared = new SortedDictionary<string, GesExtensionReference>(GesText.ScalarComparer);
        foreach (var reference in references)
            if (!signatures.Contains(reference.SignatureId)) undeclared[reference.SignatureId] = reference;
        foreach (var reference in undeclared.Values) issues.Add(new GesExtensionIssue(GesExtensionIssueKind.Undeclared, reference));
        return issues;
    }

    /// <summary>
    /// Compares the declared <see cref="GesSchemaSet.ExternalTypes"/> with what a registry offers: the types, their fields and constructors and
    /// the kind and unit of each field and argument (specs/PublicApi.md#registry-check). Meant for a test of the embedding; no host
    /// calls it.
    /// </summary>
    /// <param name="set">The set that declares them.</param>
    /// <param name="registry">The registry as the host gets it. One that lists no <see cref="IGesExternalTypeRegistry.Types"/> is checked for
    /// declared constructors only.</param>
    /// <param name="types">The types the registry is to implement, each with or without the leading <c>:</c>; none means all that the
    /// set declares. Whatever else the registry lists is undeclared.</param>
    /// <returns>What is missing or different in source order, then what is undeclared by its name; empty when both sides agree.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="set"/>, <paramref name="registry"/> or <paramref name="types"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The set declares no external type of one of the names.</exception>
    public static IReadOnlyList<GesExternalTypeIssue> CheckExternalTypes(this GesSchemaSet set, IGesExternalTypeRegistry registry, params string[] types)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        if (registry is null) throw new ArgumentNullException(nameof(registry));
        if (types is null) throw new ArgumentNullException(nameof(types));
        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in types)
        {
            var plain = name is not null && name.StartsWith(":", StringComparison.Ordinal) ? name.Substring(1) : name;
            if (plain is null || set.FindExternal(plain) is null) throw new ArgumentException($"The schemas declare no external type '{name}'.", nameof(types));
            selected.Add(plain);
        }

        var listed = registry.Types;
        var definitions = new Dictionary<string, GesExternalTypeDefinition>(StringComparer.Ordinal);
        foreach (var definition in listed ?? []) definitions.TryAdd(definition.Name, definition);
        var issues = new List<GesExternalTypeIssue>();
        var undeclared = new SortedDictionary<string, GesExternalTypeIssue>(GesText.ScalarComparer);
        foreach (var type in set.ExternalTypes)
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

    /// <summary>What the registry behind a library of GES lists without the members the library hides: none without such a registry,
    /// and null when it cannot list its own.</summary>
    internal static IReadOnlyList<GesExtensionReference>? ListBehind(IGesExtensionRegistry? next, Predicate<GesExtensionReference> hides)
    {
        if (next is null) return [];
        if (next.References is not { } references) return null;
        var visible = new List<GesExtensionReference>(references.Count);
        foreach (var reference in references)
            if (!hides(reference)) visible.Add(reference);
        return visible;
    }
}
