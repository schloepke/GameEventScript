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
        CallableNames = new GesCallableNames(callables.Values);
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

    // The external types of the imports; the validator has checked their constructors.
    internal HashSet<string> ExternalTypeNames { get; }

    internal IReadOnlyDictionary<string, GesCallableDefinition> Callables { get; }

    internal GesCallableNames CallableNames { get; }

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

    public static GesCallableDefinition? Resolve(IReadOnlyDictionary<string, GesCallableDefinition> callables, GesCallExpressionNode call)
    {
        callables.TryGetValue(Create(call.Name, call.ArgumentList.Arguments), out var result);
        return result;
    }
}

// The callables of a program by name, each name's in declaration order.
internal sealed class GesCallableNames
{
    private readonly Dictionary<string, List<GesCallableDefinition>> _named = new(StringComparer.Ordinal);

    internal GesCallableNames(IEnumerable<GesCallableDefinition> callables)
    {
        foreach (var callable in callables)
        {
            if (!_named.TryGetValue(callable.Name, out var named)) _named.Add(callable.Name, named = []);
            named.Add(callable);
        }
    }

    internal bool Has(string name) => _named.ContainsKey(name);

    internal bool IsPredicate(string name) => _named.TryGetValue(name, out var named) && named[0].Kind == GesCallableKind.PredicateCall;

    internal bool HasOnlyExported(string name)
    {
        if (!_named.TryGetValue(name, out var named)) return false;
        foreach (var callable in named)
            if (!callable.Exported) return false;
        return true;
    }

    // The one predicate of this name with this number of parameters.
    internal GesCallableDefinition? ResolvePredicate(string name, int parameterCount)
    {
        if (!_named.TryGetValue(name, out var named)) return null;
        GesCallableDefinition? result = null;
        foreach (var callable in named)
        {
            if (callable.Kind != GesCallableKind.PredicateCall || callable.Parameters.Count != parameterCount) continue;
            if (result is not null) return null;
            result = callable;
        }

        return result;
    }
}
