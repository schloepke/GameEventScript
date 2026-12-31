// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime;

namespace GameEventScript.Compiler;

internal enum GesCallableKind
{
    PredicateCall,
    FunctionCall
}

internal sealed class GesSyntaxTreeModule
{
    internal GesSyntaxTreeModule(string moduleName,
        IReadOnlyDictionary<string, GesExpressionNode> constants,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, IReadOnlyDictionary<string, GesCallableDefinition> callables,
        IReadOnlyDictionary<string, IReadOnlyList<GesEventHandlerNode>> handlers,
        HashSet<string>? externalTypeNames = null,
        IReadOnlyList<GesSourceDocument>? sources = null,
        IReadOnlyDictionary<string, GesHandleType>? handleTypes = null,
        GesSourceLocation? sourceRange = null)
    {
        ModuleName = moduleName ?? throw new ArgumentNullException(nameof(moduleName));
        Constants = constants ?? throw new ArgumentNullException(nameof(constants));
        TypeDefinitions = typeDefinitions ?? throw new ArgumentNullException(nameof(typeDefinitions));
        Callables = callables ?? throw new ArgumentNullException(nameof(callables));
        Handlers = handlers ?? throw new ArgumentNullException(nameof(handlers));
        ExternalTypeNames = externalTypeNames ?? [];
        Sources = sources ?? [];
        HandleTypes = handleTypes ?? NoHandleTypes;
        SourceRange = sourceRange;
    }

    private static readonly Dictionary<string, GesHandleType> NoHandleTypes = new(StringComparer.Ordinal);

    internal string ModuleName { get; }

    internal IReadOnlyDictionary<string, GesExpressionNode> Constants { get; }

    internal IReadOnlyDictionary<string, GesTypeDefinitionNode> TypeDefinitions { get; }

    // The external types of the catalog and of the imports; the validator has checked their constructors.
    internal HashSet<string> ExternalTypeNames { get; }

    internal IReadOnlyDictionary<string, GesCallableDefinition> Callables { get; }

    internal IReadOnlyDictionary<string, IReadOnlyList<GesEventHandlerNode>> Handlers { get; }

    internal IReadOnlyList<GesSourceDocument> Sources { get; }

    // The handle types by type name without `@` (specs/Language.md#handles).
    internal IReadOnlyDictionary<string, GesHandleType> HandleTypes { get; }

    // The schemas that imports bring without a handle type; they only type the fields of values, as the states of handle types do.
    internal IReadOnlyList<GesSchema> ImportedSchemas { get; init; } = [];

    // The range of the first source, where a limit of the whole Program is reported.
    internal GesSourceLocation? SourceRange { get; }
}

internal sealed record GesSourceDocument(uint SourceId, string SourceName, string Text);

internal sealed class GesCallableDefinition(string name, IReadOnlyList<GesParameterNode> parameterList, IReadOnlyList<GesStatementNode> statements, GesCallableKind kind, GesSourceLocation? sourceRange = null, bool exported = false)
{
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));

    public IReadOnlyList<GesParameterNode> ParameterList { get; } = parameterList ?? throw new ArgumentNullException(nameof(parameterList));

    public IReadOnlyList<string> Parameters { get; } = GesSyntaxTreeNodeLists.ToParameterNames(parameterList);

    public IReadOnlyList<string> SignatureLabels { get; } = GesSyntaxTreeNodeLists.ToSignatureLabels(parameterList);

    public string SignatureId { get; } = GesCallableSignatures.Create(name, parameterList);

    public IReadOnlyList<GesStatementNode> Statements { get; } = statements ?? throw new ArgumentNullException(nameof(statements));

    public GesCallableKind Kind { get; } = kind;

    // Only the application calls it (specs/Language.md#exported-functions).
    public bool Exported { get; } = exported;

    public GesSourceLocation? SourceRange { get; } = sourceRange;
}

internal static class GesCallableSignatures
{
    public static string Create(string name, IReadOnlyList<GesParameterNode> parameters)
    {
        var labels = new string[parameters.Count];
        for (var index = 0; index < labels.Length; index++) labels[index] = parameters[index].SignatureLabel;
        return Create(name, labels);
    }

    public static string Create(string name, IReadOnlyList<GesArgumentNode> arguments)
    {
        var labels = new string[arguments.Count];
        for (var index = 0; index < labels.Length; index++) labels[index] = arguments[index].Name;
        return Create(name, labels);
    }

    public static string Create(string name, IReadOnlyList<string> labels) => name + "(" + string.Join(",", labels) + ")";

    public static bool HasName(IReadOnlyDictionary<string, GesCallableDefinition> callables, string name)
    {
        foreach (var callable in callables.Values)
            if (string.Equals(callable.Name, name, StringComparison.Ordinal)) return true;
        return false;
    }

    public static GesCallableDefinition? Resolve(IReadOnlyDictionary<string, GesCallableDefinition> callables, GesCallExpressionNode call)
    {
        callables.TryGetValue(Create(call.Name, call.ArgumentList.Arguments), out var result);
        return result;
    }

    public static GesCallableDefinition? ResolvePredicate(IReadOnlyDictionary<string, GesCallableDefinition> callables, string name, int parameterCount)
    {
        GesCallableDefinition? result = null;
        foreach (var callable in callables.Values)
        {
            if (callable.Kind != GesCallableKind.PredicateCall || callable.Parameters.Count != parameterCount || !string.Equals(callable.Name, name, StringComparison.Ordinal)) continue;
            if (result is not null) return null;
            result = callable;
        }
        return result;
    }
}
