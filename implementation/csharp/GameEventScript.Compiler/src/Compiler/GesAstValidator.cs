// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

internal static class GesAstValidator
{
    // The types that bindings and constants are known to have, a constant as `$name`. A scope sees those around it.
    private sealed class DeclaredTypes(DeclaredTypes? parent = null)
    {
        private Dictionary<string, string>? _own;

        public bool TryGetValue(string name, out string type)
        {
            for (var types = this; types is not null; types = types.Parent)
                if (types._own is not null && types._own.TryGetValue(name, out type!)) return true;
            type = string.Empty;
            return false;
        }

        private DeclaredTypes? Parent { get; } = parent;

        public void Add(string name, string type) => (_own ??= new Dictionary<string, string>(StringComparer.Ordinal))[name] = type;
    }

    // The type of a binding whose value names something that does not exist, which counts as any type.
    private const string OpenType = "?";

    private sealed class ValidationScope
    {
        private readonly HashSet<string> _variables = new(StringComparer.Ordinal);

        private ValidationScope(DeclaredTypes parent) => DeclaredTypes = new DeclaredTypes(parent);

        public static ValidationScope Create(IReadOnlyList<GesParameterNode> parameters, ValidationCallables callables, string? predicate = null)
        {
            var scope = new ValidationScope(callables.ConstantTypes) { Predicate = predicate };
            foreach (var parameter in parameters) scope.Declare(parameter.LocalName, callables.DeclaredType(parameter.DeclaredType));
            return scope;
        }

        public static ValidationScope CreateChild(ValidationScope parent) => new(parent.DeclaredTypes) { Predicate = parent.Predicate };

        // The predicate around the statements, whose returned values must be Boolean or nothing; null elsewhere.
        public string? Predicate { get; init; }

        public DeclaredTypes DeclaredTypes { get; }

        public bool ContainsInCurrentScope(string name) => _variables.Contains(name);

        public void Declare(string name, string? declaredType = null)
        {
            _variables.Add(name);
            if (!string.IsNullOrWhiteSpace(declaredType)) DeclaredTypes.Add(name, declaredType!);
        }
    }

    // The program-wide rules of every module; their own source rules are the Syntax validator's. The modules share one
    // result cache, because a callable's result depends only on the callee and holds for every caller.
    internal static void ValidateModules(IReadOnlyList<GesParsedScript> modules, IReadOnlyDictionary<string, GesCallableDefinition> definitions,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, IReadOnlyDictionary<string, GesExpressionNode> constants,
        IReadOnlyDictionary<string, GesHandleType> handleTypes, HashSet<string>? enumerableHandleTypes, IReadOnlyDictionary<string, GesHandleAccess>? handleAccess,
        GesImportResolver imports, HashSet<string> schemaTypeNames, IReadOnlyDictionary<string, GesTypeDefinitionNode> recordDefinitions, IReadOnlyList<GesExchangeNotes> notes, IReadOnlyList<Dictionary<(int Line, int Column), bool>> unbound, GesFindings errors)
    {
        var callables = new ValidationCallables(definitions, typeDefinitions, constants, handleTypes, enumerableHandleTypes, handleAccess, imports, schemaTypeNames, recordDefinitions, unbound);
        ValidateCalls(modules, notes, errors);
        var changeRequestTypes = new HashSet<string>(StringComparer.Ordinal);
        GesImportCheck.CallJudge? calls = null;
        for (var index = 0; index < modules.Count; index++)
        {
            ValidateChangeRequestHandlers(modules[index], callables, changeRequestTypes, errors);
            ValidateModule(modules[index], callables, typeDefinitions, constants, errors);
            if (notes[index].Calls.Count > 0) (calls ??= new GesImportCheck.CallJudge(imports)).Report(modules[index], notes[index], errors);
        }
    }

    // The calls between functions, predicates and records are acyclic, and a change request handler reaches no random value through
    // them. The Syntax validator reports what its own body does.
    private static void ValidateCalls(IReadOnlyList<GesParsedScript> modules, IReadOnlyList<GesExchangeNotes> notes, GesFindings errors)
    {
        var routines = new List<GesRoutine>();
        foreach (var note in notes)
            foreach (var routine in note.Routines)
                // A record with the name of a type of GES is no target of its casts.
                if (routine.Kind != GesRoutineKind.Record || !IsBuiltinConstructorType(routine.Name)) routines.Add(routine);
        var graph = new GesCallGraph(routines);
        foreach (var path in graph.Cycles())
            errors.Add(new GesDiagnostic(GesDiagnosticPhase.Validate, GesDiagnosticCodes.ValidateCyclicCallGraph,
                "Recursive calls are not allowed. Cyclic call path: " + string.Join(" -> ", path.ConvertAll(static routine => routine.Name)) + ".", path[0].Name, SymbolKind(path[0].Kind), path[0].Place, path[0].Place.ModuleName));
        foreach (var (handler, reached) in graph.Draws())
            errors.Add(new GesDiagnostic(GesDiagnosticPhase.Validate, GesDiagnosticCodes.ValidateForbiddenInChangeRequest,
                $"The change request handler for '{handler.Name}' calls '{reached.Name}', which draws random values.", reached.Name, SymbolKind(reached.Kind), reached.Draw, reached.Place.ModuleName));
    }

    private static GesDiagnosticSymbolKind SymbolKind(GesRoutineKind kind) => kind switch
    {
        GesRoutineKind.Function => GesDiagnosticSymbolKind.Function,
        GesRoutineKind.Predicate => GesDiagnosticSymbolKind.Predicate,
        _ => GesDiagnosticSymbolKind.Type
    };

    // A Program has at most one change request handler per type, for an external type this host may receive change requests
    // for (specs/Language.md#change-requests).
    private static void ValidateChangeRequestHandlers(GesParsedScript parsedScript, ValidationCallables callables, HashSet<string> seen, GesFindings errors)
    {
        for (var handlerIndex = 0; handlerIndex < parsedScript.Handlers.Count; handlerIndex++)
        {
            var handler = parsedScript.Handlers[handlerIndex];
            if (handler.DispatchKind != GesEventHandlerDispatchKind.ChangeRequest) continue;
            var typeName = handler.Message;
            var name = typeName.Substring(1);
            if (!callables.HandleTypes.TryGetValue(name, out var type))
                UnknownHandleType(parsedScript, name, handler, errors);
            else if (type.IsInternal)
                errors.Add(parsedScript, $"'{typeName}' is an internal type, which never leaves the host, so no change request reaches it.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidChangeRequestHandler, handler);
            else if (callables.HandleAccess(name) is GesHandleAccess.ReadOnly or GesHandleAccess.AcceptsChanges or GesHandleAccess.Cached)
                errors.Add(parsedScript, $"This host writes change requests for '{typeName}' rather than receiving them.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidChangeRequestHandler, handler);
            else if (!seen.Add(name))
                errors.Add(parsedScript, $"The Program already has a change request handler for '{typeName}'.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateDuplicateChangeRequestHandler, handler);

            WarnUnreachable(parsedScript, handler.Statements, errors);
            if (type is not null && !type.IsInternal) ValidateRefusals(parsedScript, handler.Statements, type, errors);
        }
    }

    // Each refusal's place names a place of the handler's type's state (specs/Language.md#refusing-at-places).
    private static void ValidateRefusals(GesParsedScript parsedScript, IReadOnlyList<GesStatementNode> statements, GesHandleType type, GesFindings errors)
    {
        foreach (var statement in statements)
        {
            switch (statement)
            {
                case GesRefusalStatementNode { Place: { } place } refusal:
                    if (GesVerbPaths.RefusalTemplate(type, place, out var error) is null)
                        errors.Add(parsedScript, error!, place[0].Name, GesDiagnosticSymbolKind.Variable, GesDiagnosticCodes.ValidateInvalidRefusal, refusal);
                    break;
                case GesIfStatementNode ifStatement:
                    ValidateRefusals(parsedScript, ifStatement.ThenBody.Statements, type, errors);
                    if (ifStatement.ElseBody is { } elseBody) ValidateRefusals(parsedScript, elseBody.Statements, type, errors);
                    break;
                case GesForStatementNode forStatement: ValidateRefusals(parsedScript, forStatement.Body.Statements, type, errors); break;
            }
        }
    }

    // A statement after accept or reject in the same block is unreachable.
    private static void WarnUnreachable(GesParsedScript parsedScript, IReadOnlyList<GesStatementNode> statements, GesFindings errors)
    {
        for (var index = 0; index < statements.Count; index++)
        {
            switch (statements[index])
            {
                // Behind a statement that does not parse, nobody knows what belongs to which block.
                case GesErrorStatementNode: return;
                case GesDecisionStatementNode when index + 1 < statements.Count && statements[index + 1] is GesErrorStatementNode: return;
                case GesDecisionStatementNode decision when index + 1 < statements.Count:
                    errors.AddWarning(parsedScript, $"No path reaches this statement after '{(decision.Accept ? "accept" : "reject")}'.", decision.Accept ? "accept" : "reject",
                        GesDiagnosticSymbolKind.Handler, GesDiagnosticCodes.ValidateUnreachableStatement, statements[index + 1]);
                    return;
                case GesIfStatementNode ifStatement:
                    WarnUnreachable(parsedScript, ifStatement.ThenBody.Statements, errors);
                    if (ifStatement.ElseBody is { } elseBody) WarnUnreachable(parsedScript, elseBody.Statements, errors);
                    break;
                case GesForStatementNode forStatement: WarnUnreachable(parsedScript, forStatement.Body.Statements, errors); break;
            }
        }
    }

    private static void ValidateModule(GesParsedScript parsedScript, ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, IReadOnlyDictionary<string, GesExpressionNode> constants, GesFindings errors)
    {
        for (var typeDefinitionIndex = 0; typeDefinitionIndex < parsedScript.TypeDefinitions.Count; typeDefinitionIndex++)
        {
            var typeDefinition = parsedScript.TypeDefinitions[typeDefinitionIndex];
            for (var fieldIndex = 0; fieldIndex < typeDefinition.Fields.Count; fieldIndex++)
            {
                var field = typeDefinition.Fields[fieldIndex];
                if (GesHandleTypeNames.IsHandleType(field.TypeName))
                    ValidateHandleTypeName(parsedScript, field.TypeName, callables.HandleTypes, errors, field);
                else if (!IsKnownType(field.TypeName, typeDefinitions))
                    UnknownType(parsedScript, $"Field '{field.Name}'", "type", field.TypeName, field, callables, errors);

                if (field.ElementTypeName is { } element && !IsKnownType(element, typeDefinitions))
                    UnknownType(parsedScript, $"Field '{field.Name}'", "element type", element, field, callables, errors);

                if (field.MinimumExpression is not null) ValidateExpressionReferences(parsedScript, field.MinimumExpression, callables, typeDefinitions, errors, callables.ConstantTypes);

                if (field.MaximumExpression is not null) ValidateExpressionReferences(parsedScript, field.MaximumExpression, callables, typeDefinitions, errors, callables.ConstantTypes);

                if (field.ComputedExpression is not null) ValidateExpressionReferences(parsedScript, field.ComputedExpression, callables, typeDefinitions, errors, callables.ConstantTypes);

                if (field.DefaultExpression is not null) ValidateExpressionReferences(parsedScript, field.DefaultExpression, callables, typeDefinitions, errors, callables.ConstantTypes);
            }
        }

        for (var predicateIndex = 0; predicateIndex < parsedScript.PredicateDefinitions.Count; predicateIndex++)
        {
            var predicateDefinition = parsedScript.PredicateDefinitions[predicateIndex];
            ValidateParameterTypeHints(parsedScript, "Predicate", predicateDefinition.Name, predicateDefinition.ParameterList, typeDefinitions, callables, errors);
            var predicateScope = ValidationScope.Create(predicateDefinition.ParameterList, callables, predicateDefinition.Name);
            foreach (var statement in predicateDefinition.Statements) ValidateStatementReferences(parsedScript, statement, callables, typeDefinitions, errors, predicateScope);
        }

        for (var functionIndex = 0; functionIndex < parsedScript.FunctionDefinitions.Count; functionIndex++)
        {
            var functionDefinition = parsedScript.FunctionDefinitions[functionIndex];
            ValidateParameterTypeHints(parsedScript, "Function", functionDefinition.Name, functionDefinition.ParameterList, typeDefinitions, callables, errors);
            var functionScope = ValidationScope.Create(functionDefinition.ParameterList, callables);
            foreach (var statement in functionDefinition.Statements) ValidateStatementReferences(parsedScript, statement, callables, typeDefinitions, errors, functionScope);
        }

        for (var handlerIndex = 0; handlerIndex < parsedScript.Handlers.Count; handlerIndex++)
        {
            var handler = parsedScript.Handlers[handlerIndex];
            if (handler.DispatchKind != GesEventHandlerDispatchKind.ChangeRequest) ValidateParameterTypeHints(parsedScript, "Handler", handler.Message, handler.ParameterList, typeDefinitions, callables, errors);
            var handlerScope = ValidationScope.Create(handler.ParameterList, callables);
            for (var statementIndex = 0; statementIndex < handler.Statements.Count; statementIndex++)
            {
                var statement = handler.Statements[statementIndex];
                ValidateStatementReferences(parsedScript, statement, callables, typeDefinitions, errors, handlerScope);
            }
        }
    }

    private static void ValidateStatementReferences(
        GesParsedScript parsedScriptContext,
        GesStatementNode statement,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        GesFindings errors,
        ValidationScope scope)
    {
        switch (statement)
        {
            case GesPublishStatementNode publish:
                ValidateExpressionReferences(parsedScriptContext, publish.MessageExpression, callables, typeDefinitions, errors, scope.DeclaredTypes);
                if (publish.Kind == GesPublishStatementKind.Publish) ValidateInternalHandlesStayLocal(parsedScriptContext, publish.MessageExpression, callables, typeDefinitions, errors, scope.DeclaredTypes);
                for (var tagIndex = 0; tagIndex < publish.TagExpressions.Count; tagIndex++)
                {
                    var tagExpression = publish.TagExpressions[tagIndex];
                    ValidateTagLiteral(parsedScriptContext, tagExpression, errors, scope.DeclaredTypes);
                    ValidateExpressionReferences(parsedScriptContext, tagExpression, callables, typeDefinitions, errors, scope.DeclaredTypes);
                }

                return;

            case GesAssemblyStatementNode assembly:
                foreach (var line in assembly.Block.Lines)
                    foreach (var operand in line.Operands) ValidateExpressionReferences(parsedScriptContext, operand, callables, typeDefinitions, errors, scope.DeclaredTypes);
                foreach (var declaration in assembly.Block.Declarations)
                    if (declaration.Export)
                        ValidateStatementReferences(parsedScriptContext, new GesLetStatementNode(declaration.Name, new GesNothingLiteralExpressionNode()) { SourceRange = declaration.SourceRange }, callables, typeDefinitions, errors, scope);
                return;

            case GesLetStatementNode let:
                ValidateExpressionReferences(parsedScriptContext, let.Expression, callables, typeDefinitions, errors, scope.DeclaredTypes);
                // A repeated binding, which the Syntax validator reports, keeps the type of the first.
                if (scope.ContainsInCurrentScope(let.Identifier)) return;
                // A binding has the statically established type of its value, as a constant has that of its literal.
                scope.Declare(let.Identifier, BindingTypeName(let.Expression, callables, typeDefinitions, scope, new CallableResults()));
                return;

            case GesIfStatementNode ifStatement:
                var conditionScope = ValidationScope.CreateChild(scope);
                foreach (var condition in ifStatement.Conditions)
                {
                    if (condition.Binding is { } binding)
                    {
                        ValidateStatementReferences(parsedScriptContext, new GesLetStatementNode(binding, condition.Expression) { SourceRange = condition.SourceRange }, callables, typeDefinitions, errors, conditionScope);
                    }
                    else ValidateExpressionReferences(parsedScriptContext, condition.Expression, callables, typeDefinitions, errors, conditionScope.DeclaredTypes);
                }
                foreach (var nested in ifStatement.ThenBody.Statements)
                    ValidateStatementReferences(parsedScriptContext, nested, callables, typeDefinitions, errors, conditionScope);

                if (ifStatement.ElseBody is null) return;

                var elseScope = ValidationScope.CreateChild(scope);
                foreach (var nested in ifStatement.ElseBody.Statements)
                    ValidateStatementReferences(parsedScriptContext, nested, callables, typeDefinitions, errors, elseScope);

                return;

            case GesForStatementNode forStatement:
                ValidateIterationSourceReferences(parsedScriptContext, forStatement.Source, callables, typeDefinitions, errors, scope.DeclaredTypes);
                var loopScope = ValidationScope.CreateChild(scope);
                loopScope.Declare(forStatement.Identifier);
                ValidateStatementBodyReferences(parsedScriptContext, forStatement.Body, callables, typeDefinitions, errors, loopScope);

                return;

            case GesSeededRandomStatementNode seededRandom:
                ValidateExpressionReferences(parsedScriptContext, seededRandom.SeedExpression, callables, typeDefinitions, errors, scope.DeclaredTypes);
                ValidateSeedExpression(parsedScriptContext, seededRandom.SeedExpression, callables, typeDefinitions, errors, scope.DeclaredTypes);
                ValidateStatementBodyReferences(parsedScriptContext, seededRandom.Body, callables, typeDefinitions, errors, scope);

                return;

            case GesExpressionStatementNode expressionStatement: ValidateExpressionReferences(parsedScriptContext, expressionStatement.Expression, callables, typeDefinitions, errors, scope.DeclaredTypes); return;

            case GesReturnStatementNode { Expression: { } result }:
                ValidateExpressionReferences(parsedScriptContext, result, callables, typeDefinitions, errors, scope.DeclaredTypes);
                if (scope.Predicate is { } predicate) ValidatePredicateResultExpression(parsedScriptContext, predicate, result, callables, typeDefinitions, errors, scope.DeclaredTypes);
                return;

            case GesTransactionStatementNode transaction:
            {
                if (transaction.Key is { } key)
                {
                    ValidateExpressionReferences(parsedScriptContext, key, callables, typeDefinitions, errors, scope.DeclaredTypes);
                    ValidateTransactionKey(parsedScriptContext, key, callables, typeDefinitions, errors, scope.DeclaredTypes);
                }

                var transactionScope = ValidationScope.CreateChild(scope);
                foreach (var nested in transaction.Statements)
                    ValidateStatementReferences(parsedScriptContext, nested, callables, typeDefinitions, errors, transactionScope);
                if (transaction.Binding is { } binding && !scope.ContainsInCurrentScope(binding)) scope.Declare(binding, "@" + GesHandleType.TransactionTypeName);
                return;
            }

            case GesVerbStatementNode verb:
                ValidateVerb(parsedScriptContext, verb, callables, typeDefinitions, errors, scope);
                return;

            case GesRefusalStatementNode refusal:
                ValidateExpressionReferences(parsedScriptContext, refusal.Entry, callables, typeDefinitions, errors, scope.DeclaredTypes);
                if (refusal.Place is { } place)
                    foreach (var step in place)
                        if (step.Index is { } index) ValidateExpressionReferences(parsedScriptContext, index, callables, typeDefinitions, errors, scope.DeclaredTypes);
                return;
        }
    }

    // A published message leaves the host, so none of its arguments may be a handle of an internal type; a value the
    // compiler cannot type is checked by the host when it publishes (specs/Language.md#internal-stores).
    private static void ValidateInternalHandlesStayLocal(GesParsedScript parsedScriptContext, GesExpressionNode message, ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, GesFindings errors, DeclaredTypes? declaredTypes)
    {
        if (message is not GesMessageLiteralExpressionNode literal) return;
        foreach (var argument in literal.Arguments)
        {
            var type = ClassifyExpression(argument.Expression, callables, typeDefinitions, declaredTypes ?? NoDeclaredTypes, new CallableResults()).TypeName;
            if (!GesHandleTypeNames.IsHandleType(type)) continue;
            foreach (var alternative in type!.Split('|'))
            {
                if (!callables.HandleTypes.TryGetValue(GesHandleTypeNames.Split(alternative).Name, out var handleType) || !handleType.IsInternal) continue;
                errors.Add(
                    parsedScriptContext,
                    $"'@{handleType.Name}' is stored by this host and never leaves it, so a published message cannot carry it; send its id instead.",
                    alternative,
                    GesDiagnosticSymbolKind.Type,
                    GesDiagnosticCodes.ValidateInternalHandleOutbound,
                    argument.Expression);
                break;
            }
        }
    }

    // A verb changes a part of an internal store that its kind applies to (specs/Language.md#transactions).
    private static void ValidateVerb(GesParsedScript parsedScriptContext, GesVerbStatementNode verb, ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, GesFindings errors, ValidationScope scope)
    {
        // A path's keys and index are expressions; `@X` and `@X(root)` name a store only here, for `remove`.
        var path = verb.Path;
        while (true)
        {
            if (path is GesCollectionAccessExpressionNode { Selector: GesExpressionSelectorNode index } access)
            {
                ValidateExpressionReferences(parsedScriptContext, index.Expression, callables, typeDefinitions, errors, scope.DeclaredTypes);
                path = access.Target;
            }
            else if (path is GesMemberAccessExpressionNode member) path = member.Target;
            else break;
        }

        if (path is GesStoreExpressionNode store)
        {
            if (store.Root is not null) ValidateExpressionReferences(parsedScriptContext, store.Root, callables, typeDefinitions, errors, scope.DeclaredTypes);
            if (store.Part is not null) ValidateExpressionReferences(parsedScriptContext, store.Part, callables, typeDefinitions, errors, scope.DeclaredTypes);
        }
        else ValidateExpressionReferences(parsedScriptContext, path, callables, typeDefinitions, errors, scope.DeclaredTypes);
        if (verb.Value is not null) ValidateExpressionReferences(parsedScriptContext, verb.Value, callables, typeDefinitions, errors, scope.DeclaredTypes);
        // A path that starts at an unknown type or value is reported there.
        if (path is GesStoreExpressionNode named && callables.IsUnknownHandleType(named.TypeName))
        {
            UnknownHandleType(parsedScriptContext, GesHandleTypeNames.Split(named.TypeName).Name, verb, errors);
            return;
        }

        var start = ClassifyExpression(path, callables, typeDefinitions, scope.DeclaredTypes, new CallableResults());
        if (start.IsOpen) return;
        var target = GesVerbPaths.Resolve(verb.Path, name => scope.DeclaredTypes.TryGetValue(name, out var declared) ? declared : null, callables.HandleTypes, callables.RecordDefinitions, out var error, callables.HandleAccess, type => !GesHandleTypeNames.IsHandleType(type) && callables.IsUnknownType(type));
        error ??= target is null ? null : VerbError(verb.Verb, target);
        if (error is not null) errors.Add(parsedScriptContext, error, VerbName(verb.Verb), GesDiagnosticSymbolKind.Variable, GesDiagnosticCodes.ValidateInvalidVerb, verb);
        else if (target is not null) ValidateVerbLimits(parsedScriptContext, verb, target, errors);
    }

    // A verb of an internal store holds the position of its field and the bound of its List in a word.
    private static void ValidateVerbLimits(GesParsedScript parsedScriptContext, GesVerbStatementNode verb, GesVerbTarget target, GesFindings errors)
    {
        if (target.Field is not { } field) return;
        if (field.ListBound > ushort.MaxValue && (verb.Verb == GesVerbKind.Append || target.Steps is { Count: > 0 }))
            errors.Add(parsedScriptContext, $"The List '{field.Name}' is bounded to {field.ListBound} elements, but a verb reaches only Lists of at most {ushort.MaxValue}.", field.Name, GesDiagnosticSymbolKind.Variable,
                GesDiagnosticCodes.ValidateNumericLimitExceeded, verb);
        else if (target.Path is null && target.FieldIndex >= ushort.MaxValue)
            errors.Add(parsedScriptContext, $"A verb reaches only the first {ushort.MaxValue} fields of a record.", field.Name, GesDiagnosticSymbolKind.Variable, GesDiagnosticCodes.ValidateNumericLimitExceeded, verb);
    }

    private static string? VerbError(GesVerbKind verb, GesVerbTarget target)
    {
        if (ReferenceEquals(target.Type, GesHandleType.Conflict) && (verb != GesVerbKind.Remove || target.Kind is not (GesVerbTargetKind.Entry or GesVerbTargetKind.Parts or GesVerbTargetKind.Store)))
            return "'@Conflict' holds the host's parked conflicts; a transaction can only 'remove' its entries.";
        var field = target.Field;
        if (target.Projection is { } projection && target.Kind == GesVerbTargetKind.Entry && verb != GesVerbKind.Remove)
            return $"A binding read through ':{projection}' sees only part of the entry; set its fields, or the entry through '@{target.Type.Name}'.";
        if (field?.ComputedExpression is not null) return $"'{field.Name}' is computed by its record, so no verb sets it.";
        switch (verb)
        {
            case GesVerbKind.Remove:
                return target.Kind is GesVerbTargetKind.Entry or GesVerbTargetKind.Parts or GesVerbTargetKind.Store ? null : "'remove' removes an entry, the parts of a root or a whole store; use 'set' to clear a field.";
            case GesVerbKind.Set:
                return target.Kind is GesVerbTargetKind.Parts or GesVerbTargetKind.Store ? "'set' writes one entry, a field or a list element." : null;
            case GesVerbKind.Append or GesVerbKind.RemoveFirst:
                if (target.Kind != GesVerbTargetKind.Field || !field!.IsTypedList) return $"'{VerbName(verb)}' changes a bounded List field.";
                return field.ListExact ? $"'{field.Name}' has exactly {field.ListBound} elements, so '{VerbName(verb)}' cannot change its length." : null;
            default:
                if (target.Kind is not (GesVerbTargetKind.Field or GesVerbTargetKind.Element)) return $"'{VerbName(verb)}' changes a number field or element.";
                var numberType = target.Kind == GesVerbTargetKind.Element || field!.IsTypedList ? field!.ElementTypeName : field!.TypeName;
                if (numberType is "number" || numberType?.StartsWith("quantity:", StringComparison.Ordinal) == true) return null;
                // A date or time value takes a Duration and the later or earlier of two values, but no factor (specs/Language.md#transactions).
                if (numberType is not null && GameEventScript.Syntax.GesLiteralForms.IsTemporal(numberType))
                    return verb == GesVerbKind.Scale ? $"'scale' changes numbers, but '{field.Name}' holds ':{numberType}', which has no factor." : null;
                return $"'{VerbName(verb)}' changes numbers, but '{field.Name}' holds ':{numberType}'.";
        }
    }

    private static string VerbName(GesVerbKind verb) => verb switch
    {
        GesVerbKind.Set => "set",
        GesVerbKind.Add => "add",
        GesVerbKind.Subtract => "subtract",
        GesVerbKind.Scale => "scale",
        GesVerbKind.Raise => "raise",
        GesVerbKind.Lower => "lower",
        GesVerbKind.Append => "append",
        GesVerbKind.RemoveFirst => "remove first",
        _ => "remove",
    };

    private static void ValidateParameterTypeHints(
        GesParsedScript parsedScriptContext,
        string declarationKind,
        string declarationName,
        IReadOnlyList<GesParameterNode> parameters,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        ValidationCallables callables,
        GesFindings errors)
    {
        for (var index = 0; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            if (parameter.Resolved && declarationKind != "Handler")
            {
                errors.Add(
                    parsedScriptContext,
                    $"{declarationKind} '{declarationName}' parameter '{parameter.LocalName}' is marked 'resolved'; only handler parameters wait for current state.",
                    parameter.LocalName,
                    GesDiagnosticSymbolKind.Variable,
                    GesDiagnosticCodes.ValidateInvalidHandleUse,
                    parameter);
            }
            else if (parameter.Resolved && !GesHandleTypeNames.IsHandleType(parameter.DeclaredType))
            {
                errors.Add(
                    parsedScriptContext,
                    $"Parameter '{parameter.LocalName}' is marked 'resolved', but its type is no handle type.",
                    parameter.LocalName,
                    GesDiagnosticSymbolKind.Variable,
                    GesDiagnosticCodes.ValidateInvalidHandleUse,
                    parameter);
            }

            if (GesHandleTypeNames.IsHandleType(parameter.DeclaredType))
            {
                ValidateHandleTypeName(parsedScriptContext, parameter.DeclaredType!, callables.HandleTypes, errors, parameter);
                continue;
            }

            if (string.IsNullOrEmpty(parameter.DeclaredType) ||
                IsBuiltinConstructorType(parameter.DeclaredType!) ||
                typeDefinitions.ContainsKey(parameter.DeclaredType!))
            {
                continue;
            }

            UnknownType(parsedScriptContext, $"{declarationKind} '{declarationName}' parameter '{parameter.LocalName}'", "type", parameter.DeclaredType!, parameter, callables, errors);
        }
    }

    // Reports a type or unit that `user` names and nothing declares.
    private static void UnknownType(GesParsedScript parsedScriptContext, string user, string what, string typeName, GesScriptNode node, ValidationCallables callables, GesFindings errors)
    {
        if (GesQuantityUnits.IsQuantityTypeName(typeName)) UnknownUnit(parsedScriptContext, user, typeName, node, errors);
        else
            errors.Add(parsedScriptContext, $"{user} uses unknown {what} ':{typeName}'" + callables.TypeHint(typeName), typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTypeConstructor, node, GesMissing.Type);
    }

    private static void UnknownUnit(GesParsedScript parsedScriptContext, string user, string typeName, GesScriptNode node, GesFindings errors)
    {
        var unit = typeName.Substring("quantity:".Length);
        errors.Add(parsedScriptContext, $"{user} uses unknown unit '{unit}' in ':Quantity({unit})'.", $"Quantity({unit})", GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTypeConstructor, node);
    }

    private static void UnknownHandleType(GesParsedScript parsedScriptContext, string name, GesScriptNode node, GesFindings errors)
        => errors.Add(parsedScriptContext, $"Handle type '@{name}' is not declared.", "@" + name, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateUnknownHandleType, node, GesMissing.HandleType, name);

    private static bool IsUnknownUnit(string typeName) => GesQuantityUnits.IsQuantityTypeName(typeName) && GesQuantityUnits.ParseQuantityTypeName(typeName) is null;

    // A count that an instruction holds in a signed word.
    private static void ValidateCount(GesParsedScript parsedScriptContext, int count, string what, GesScriptNode node, GesFindings errors)
    {
        if (count > short.MaxValue)
            errors.Add(parsedScriptContext, $"The {what} is at most {short.MaxValue}, and this one is {count}.", what, GesDiagnosticSymbolKind.Unknown, GesDiagnosticCodes.ValidateNumericLimitExceeded, node);
    }

    private static void ValidateStatementBodyReferences(
        GesParsedScript parsedScriptContext,
        GesStatementBodyNode body,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        GesFindings errors,
        ValidationScope parentScope)
    {
        // A body, braced or a single statement, opens a scope of its own.
        var bodyScope = ValidationScope.CreateChild(parentScope);
        for (var index = 0; index < body.Statements.Count; index++)
        {
            var nested = body.Statements[index];
            ValidateStatementReferences(parsedScriptContext, nested, callables, typeDefinitions, errors, bodyScope);
        }
    }

    private enum StaticExpressionKind
    {
        Boolean,
        Nothing,
        Other,
        Unknown
    }

    // The result types of callables classified during one top-level classification. A chain of calls is classified with
    // an explicit stack instead of native recursion (specs/Language.md#functions-and-predicates): while a callable body is classified, a
    // call of a callable without a result records it as missing, and the body is classified again once the missing
    // callable has its result. A call of a callable still on the stack is a cycle and stays unknown.
    // The callables of one compilation with the result types of those whose classification met no cycle. Such a result depends
    // only on the callee, so every later classification reuses it instead of classifying the callee again.
    private sealed class ValidationCallables(IReadOnlyDictionary<string, GesCallableDefinition> definitions, IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        IReadOnlyDictionary<string, GesExpressionNode> constants, IReadOnlyDictionary<string, GesHandleType>? handleTypes = null,
        HashSet<string>? enumerableHandleTypes = null, IReadOnlyDictionary<string, GesHandleAccess>? handleAccess = null, GesImportResolver? imports = null, HashSet<string>? schemaTypeNames = null,
        IReadOnlyDictionary<string, GesTypeDefinitionNode>? recordDefinitions = null, IReadOnlyList<Dictionary<(int Line, int Column), bool>>? unbound = null)
    {
        private DeclaredTypes? _constantTypes;

        public IReadOnlyDictionary<string, GesExpressionNode> Constants { get; } = constants;

        // Every constant as `$name` with the type of its literal.
        public DeclaredTypes ConstantTypes
        {
            get
            {
                if (_constantTypes is not null) return _constantTypes;
                var types = new DeclaredTypes();
                foreach (var constant in Constants)
                    if (ConstantTypeName(constant.Value, Constants) is { } type) types.Add("$" + constant.Key, type);
                return _constantTypes = types;
            }
        }

        public GesCallableNames Names { get; } = new(definitions.Values);

        // Whether nothing declares the type.
        public bool IsUnknownType(string typeName) => GesHandleTypeNames.IsHandleType(typeName) ? IsUnknownHandleType(typeName) : !IsKnownType(typeName, typeDefinitions);

        // Whether nothing declares the handle type, or one of the types of a union.
        public bool IsUnknownHandleType(string typeName)
        {
            if (!GesHandleTypeNames.IsHandleType(typeName)) return false;
            foreach (var name in GesHandleTypeNames.Names(typeName))
                if (!HandleTypes.ContainsKey(name)) return true;
            return false;
        }

        // The type a parameter or a field of the program declares; one that nothing declares is reported there and counts as any.
        public string? DeclaredType(string? typeName) => string.IsNullOrEmpty(typeName) || !IsUnknownType(typeName!) ? typeName : OpenType;

        // Whether a name at this place has no visible binding or may have another one, which the Syntax validator found.
        public bool IsUnbound(GesScriptNode node) => IsUnbound(node, out _);

        // `isHidden` tells that a syntax error may explain it.
        public bool IsUnbound(GesScriptNode node, out bool isHidden)
        {
            isHidden = false;
            return unbound is not null && node.SourceRange is { SourceId: { } source, Line: { } line, Column: { } column } && unbound[(int)source].TryGetValue((line, column), out isHidden);
        }

        // The records the sources define, which a path goes through in an internal store because a constructor keeps their rules.
        public IReadOnlyDictionary<string, GesTypeDefinitionNode> RecordDefinitions { get; } = recordDefinitions ?? NoRecordDefinitions;

        // The imported schema types, which a script names like a record but cannot construct.
        public bool IsSchemaType(string name) => schemaTypeNames is not null && schemaTypeNames.Contains(name);

        // What an unknown type lacks when only an import is missing, as a sentence behind the error, or nothing.
        public string TypeHint(string name, bool isConstructor = false)
            => imports?.OpenType(name, isConstructor) is { } module ? "." + GesImportCheck.NotImported(module, ":" + name, "imported") : string.Empty;

        // The handle types the host enumerates, or null when the compilation does not know; a store read of any other
        // declared type warns.
        public HashSet<string>? EnumerableHandleTypes { get; } = enumerableHandleTypes;

        // What the host's sources may do with external stores; a type without a mark is unknown.
        public GesHandleAccess HandleAccess(string name)
            => handleAccess is not null && handleAccess.TryGetValue(name, out var access) ? access : GesHandleAccess.Unknown;

        public IReadOnlyDictionary<string, GesCallableDefinition> Definitions { get; } = definitions;

        // The handle types by name without `@`; the validator checks every `@Name` against it.
        public IReadOnlyDictionary<string, GesHandleType> HandleTypes { get; } = handleTypes ?? NoHandleTypes;

        public Dictionary<string, StaticExpressionInfo> Results { get; } = new(StringComparer.Ordinal);
    }

    private sealed class CallableResults
    {
        public Dictionary<string, StaticExpressionInfo> Results { get; } = new(StringComparer.Ordinal);

        public List<(GesCallableDefinition Callable, string Key)> Pending { get; } = [];

        public HashSet<string> PendingKeys { get; } = new(StringComparer.Ordinal);

        public GesCallableDefinition? Missing { get; set; }

        // Whether a call met a callable still on the stack, whose unknown result depends on where the chain started.
        public bool Cyclic { get; set; }

        public void Push(GesCallableDefinition callable, string key)
        {
            Pending.Add((callable, key));
            PendingKeys.Add(key);
        }

        public void Pop(string key)
        {
            Pending.RemoveAt(Pending.Count - 1);
            PendingKeys.Remove(key);
        }
    }

    private readonly struct StaticExpressionInfo
    {
        private StaticExpressionInfo(StaticExpressionKind kind, string? typeName, bool isOpen = false)
        {
            Kind = kind;
            TypeName = typeName;
            IsOpen = isOpen;
        }

        public StaticExpressionKind Kind { get; }

        public string? TypeName { get; }

        // Whether the value depends on something that does not exist or does not parse. It counts as any value, because the error that
        // is reported there explains everything else.
        public bool IsOpen { get; }

        public bool IsPredicateCompatible => IsOpen || Kind is StaticExpressionKind.Boolean or StaticExpressionKind.Nothing;

        public static StaticExpressionInfo Boolean { get; } = new(StaticExpressionKind.Boolean, "boolean");

        public static StaticExpressionInfo Nothing { get; } = new(StaticExpressionKind.Nothing, "nothing");

        public static StaticExpressionInfo Unknown { get; } = new(StaticExpressionKind.Unknown, null);

        public static StaticExpressionInfo Open { get; } = new(StaticExpressionKind.Unknown, null, true);

        public static StaticExpressionInfo Other(string? typeName = null) => new(StaticExpressionKind.Other, typeName);
    }

    private static void ValidatePredicateResultExpression(
        GesParsedScript parsedScriptContext,
        string name,
        GesExpressionNode expression,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        GesFindings errors,
        DeclaredTypes declaredTypes)
    {
        var result = ClassifyExpression(expression, callables, typeDefinitions, declaredTypes, new CallableResults());

        if (result.IsPredicateCompatible) return;

        errors.Add(
            parsedScriptContext,
            $"Predicate '{name}' must return :Boolean or nothing; use 'as :Boolean' for explicit boolean coercion.",
            name,
            GesDiagnosticSymbolKind.Predicate,
            GesDiagnosticCodes.ValidateInvalidPredicate,
            expression);
    }

    // A callee sees its declared parameter types and the program's constants.
    private static DeclaredTypes CalleeTypes(IReadOnlyList<GesParameterNode> parameters, ValidationCallables callables)
    {
        var types = new DeclaredTypes(callables.ConstantTypes);
        foreach (var parameter in parameters)
            if (callables.DeclaredType(parameter.DeclaredType) is { Length: > 0 } type) types.Add(parameter.LocalName, type);
        return types;
    }

    private static GesTypeFieldDefinitionNode? FindField(IReadOnlyList<GesTypeFieldDefinitionNode> fields, string name)
    {
        for (var index = 0; index < fields.Count; index++)
        {
            if (string.Equals(fields[index].Name, name, StringComparison.Ordinal)) return fields[index];
        }

        return null;
    }

    private static StaticExpressionInfo ClassifyExpression(
        GesExpressionNode expression,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        DeclaredTypes declaredTypes,
        CallableResults callableResults)
    {
        switch (expression)
        {
            case GesAssemblyExpressionNode { Block.Predicate: true }:
            case GesBooleanLiteralExpressionNode: return StaticExpressionInfo.Boolean;

            case GesIntegerLiteralExpressionNode: return StaticExpressionInfo.Other("integer");

            case GesUnitIntegerLiteralExpressionNode unitInteger: return QuantityType(GesQuantityUnits.ParseTypeName(unitInteger.UnitName));

            case GesFloatLiteralExpressionNode: return StaticExpressionInfo.Other("float");

            case GesUnitFloatLiteralExpressionNode unitFloat: return QuantityType(GesQuantityUnits.ParseTypeName(unitFloat.UnitName));

            case GesPercentageLiteralExpressionNode: return StaticExpressionInfo.Other("percentage");

            case GesTextLiteralExpressionNode: return StaticExpressionInfo.Other("text");

            case GesTagLiteralExpressionNode: return StaticExpressionInfo.Other("tag");

            case GesTypeValueExpressionNode: return StaticExpressionInfo.Other("type");

            case GesTypeCheckExpressionNode:
            case GesSignatureCheckExpressionNode:
            case GesNothingCheckExpressionNode:
            case GesPredicateCallExpressionNode:
            case GesExtensionPredicateExpressionNode: return StaticExpressionInfo.Boolean;

            case GesNothingLiteralExpressionNode: return StaticExpressionInfo.Nothing;

            // A failure is nothing with a reason, and `fail` gives no value at all.
            case GesFailExpressionNode: return StaticExpressionInfo.Nothing;

            // A constant is replaced by its literal, so it has that literal's type (specs/Language.md#declared-constants-and-mathematical-constants).
            case GesConstantReferenceExpressionNode constant:
                return declaredTypes.TryGetValue("$" + constant.Name, out var constantType) ? FromDeclaredType(constantType) :
                    callables.Constants.ContainsKey(constant.Name) ? StaticExpressionInfo.Other() : StaticExpressionInfo.Open;

            case GesIdentifierExpressionNode identifier:
                return callables.IsUnbound(identifier) ? StaticExpressionInfo.Open : declaredTypes.TryGetValue(identifier.Name, out var declaredType) ? FromDeclaredType(declaredType) : StaticExpressionInfo.Unknown;

            case GesMemberAccessExpressionNode memberAccess: return ClassifyMemberAccess(memberAccess, callables, typeDefinitions, declaredTypes, callableResults);

            case GesCollectionAccessExpressionNode { Selector: GesPredicateSelectorNode or GesContainsSelectorNode }: return StaticExpressionInfo.Boolean;

            case GesCollectionAccessExpressionNode collectionAccess: return OpenOrUnknown(collectionAccess.Target);

            // A type that does not enumerate reads nothing, so a store read has no static type beyond its shape.
            case GesStoreReadExpressionNode: return StaticExpressionInfo.Unknown;

            // `@X(key)` of an internal type constructs a handle of that type.
            case GesStoreExpressionNode { Root: not null } store when callables.HandleTypes.TryGetValue(store.TypeName.Substring(1), out var storeType) && storeType.IsInternal &&
                                                                       (storeType.Part is null) == (store.Part is null):
                return StaticExpressionInfo.Other(store.TypeName);

            case GesStoreExpressionNode undeclared when callables.IsUnknownHandleType(undeclared.TypeName): return StaticExpressionInfo.Open;

            case GesCallExpressionNode call: return ClassifyCall(call, callables, typeDefinitions, declaredTypes, callableResults);

            case GesTypeCastExpressionNode typeCast: return callables.IsUnknownHandleType(typeCast.TypeName) || IsUnknownUnit(typeCast.TypeName) ? StaticExpressionInfo.Open : FromDeclaredType(typeCast.TypeName);

            case GesTypeConstructorExpressionNode { TypeName: "number", Arguments.Count: 2 } numberWithUnit: return ClassifyNumberWithUnit(numberWithUnit);

            case GesTypeConstructorExpressionNode typeConstructor:
                return FromDeclaredType(typeConstructor.TypeName is "__split" or "__splitWhitespace" ? typeConstructor.TypeName : callables.DeclaredType(typeConstructor.TypeName));

            case GesBetweenExpressionNode:
            case GesSendExpressionNode:
            case GesCancelExpressionNode:
            case GesSubscribeExpressionNode: return StaticExpressionInfo.Boolean;
            case GesUnaryExpressionNode unary: return ClassifyUnary(unary, callables, typeDefinitions, declaredTypes, callableResults);

            case GesIntrinsicCallExpressionNode intrinsic:
                if (intrinsic.Function is GesIntrinsicFunction.Hypot or GesIntrinsicFunction.Distance)
                    return StaticExpressionInfo.Other(); // These operations can preserve a runtime quantity unit.
                return intrinsic.Function is GesIntrinsicFunction.Normalize ||
                    intrinsic.Function is GesIntrinsicFunction.Cross && intrinsic.Arguments.Count is 2 or 6
                        ? StaticExpressionInfo.Other("vector")
                        : StaticExpressionInfo.Other("number");

            case GesBinaryExpressionNode binary: return ClassifyBinary(binary, callables, typeDefinitions, declaredTypes, callableResults);

            case GesGuardedChoiceExpressionNode guardedChoice: return ClassifyGuardedChoice(guardedChoice, callables, typeDefinitions, declaredTypes, callableResults);

            case GesSeededRandomExpressionNode seededRandom: return ClassifyExpression(seededRandom.BodyExpression, callables, typeDefinitions, declaredTypes, callableResults);

            default: return StaticExpressionInfo.Other();
        }

        StaticExpressionInfo OpenOrUnknown(GesExpressionNode source)
            => ClassifyExpression(source, callables, typeDefinitions, declaredTypes, callableResults).IsOpen ? StaticExpressionInfo.Open : StaticExpressionInfo.Unknown;
    }

    // `:Number(value, unit)` has the quantity type of a literal unit text; an unknown unit name or a literal value with
    // a conflicting unit yields nothing, and a computed unit leaves the type unknown (specs/Language.md#explicit-data-constructors).
    // Every inferred quantity is named by its canonical symbol, such as `quantity:s`, whatever spelling produced it.
    private static StaticExpressionInfo QuantityType(GesQuantityUnit? unit)
        => unit is { } known ? StaticExpressionInfo.Other("quantity:" + known.ToSuffix()) : StaticExpressionInfo.Other();

    private static StaticExpressionInfo ClassifyNumberWithUnit(GesTypeConstructorExpressionNode constructor)
    {
        var labels = new[] { constructor.Arguments[0].Name, constructor.Arguments[1].Name };
        if (GesDataConstruction.Positions("number", labels) is not { } positions)
            return StaticExpressionInfo.Unknown;
        var valueIndex = positions[0] == 0 ? 0 : 1;
        if (constructor.Arguments[1 - valueIndex].Expression is not GesTextLiteralExpressionNode unitText)
            return StaticExpressionInfo.Unknown;
        var unit = unitText.Value.Length == 0 ? GesQuantityUnit.UnitNone : GesQuantityUnits.ParseQuantityName(unitText.Value);
        if (unit is null)
            return StaticExpressionInfo.Nothing;
        var valueUnitName = constructor.Arguments[valueIndex].Expression switch
        {
            GesUnitIntegerLiteralExpressionNode integer => integer.UnitName,
            GesUnitFloatLiteralExpressionNode floating => floating.UnitName,
            _ => null
        };
        if (valueUnitName is not null && (GesQuantityUnits.ParseQuantityName(valueUnitName) ?? GesQuantityUnits.ParseTypeName(valueUnitName)) != unit)
            return StaticExpressionInfo.Nothing;
        return unit == GesQuantityUnit.UnitNone ? StaticExpressionInfo.Other("number") : QuantityType(unit);
    }

    private static StaticExpressionInfo FromDeclaredType(string? typeName)
        => typeName switch
        {
            "boolean" => StaticExpressionInfo.Boolean,
            "nothing" or "failure" => StaticExpressionInfo.Nothing,
            null or "" => StaticExpressionInfo.Unknown,
            OpenType => StaticExpressionInfo.Open,
            _ => StaticExpressionInfo.Other(typeName)
        };

    private static string? StaticTypeName(StaticExpressionInfo info) => info.Kind switch
    {
        StaticExpressionKind.Boolean => "boolean",
        StaticExpressionKind.Nothing => "nothing",
        StaticExpressionKind.Other => info.TypeName,
        _ => info.IsOpen ? OpenType : null
    };

    private static readonly Dictionary<string, GesCallableDefinition> NoCallables = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, GesTypeDefinitionNode> NoTypes = new(StringComparer.Ordinal);
    private static readonly DeclaredTypes NoDeclaredTypes = new();

    // A constant's literal, or nothing; a negated or cast literal keeps the static type of its operand.
    private static string? ConstantTypeName(GesExpressionNode value, IReadOnlyDictionary<string, GesExpressionNode> constants)
        => value is GesNothingLiteralExpressionNode
            ? "nothing"
            : InferImmutableBindingType(value, constants) ?? StaticTypeName(ClassifyExpression(value, new ValidationCallables(NoCallables, NoTypes, constants), NoTypes, NoDeclaredTypes, new CallableResults()));

    private static string? InferImmutableBindingType(GesExpressionNode expression, IReadOnlyDictionary<string, GesExpressionNode> constants)
    {
        if (expression is GesIntegerLiteralExpressionNode) return "integer";

        if (expression is GesFloatLiteralExpressionNode floatingPoint && GesNumber.CanRepresentAsInteger(floatingPoint.Value)) return "integer";

        if (expression is GesTypeCastExpressionNode typeCast) return typeCast.TypeName;

        // `:Number(value, unit)` takes its type from the unit argument (ClassifyNumberWithUnit).
        if (expression is GesTypeConstructorExpressionNode typeConstructor) return typeConstructor is { TypeName: "number", Arguments.Count: 2 } ? null : typeConstructor.TypeName;

        if (expression is GesConstantReferenceExpressionNode constant && constants.TryGetValue(constant.Name, out var value)) return InferImmutableBindingType(value, constants);

        return null;
    }

    // A key is a Text or an integral unitless Number; another statically known type can never be one
    // (specs/Language.md#transaction-keys). The length and integrality of a computed value are checked at run time.
    private static void ValidateTransactionKey(GesParsedScript parsedScriptContext, GesExpressionNode key, ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, GesFindings errors, DeclaredTypes declaredTypes)
    {
        var type = ClassifyExpression(key, callables, typeDefinitions, declaredTypes, new CallableResults()).TypeName;
        var valid = key switch
        {
            GesTextLiteralExpressionNode text => System.Text.Encoding.UTF8.GetByteCount(text.Value) is >= 1 and <= 128,
            GesFloatLiteralExpressionNode floating => GesNumber.CanRepresentAsInteger(floating.Value),
            _ => type is null or "text" or "integer" or "number" or "float"
        };
        if (valid) return;
        errors.Add(parsedScriptContext, "A transaction key must be a Text of 1 to 128 UTF-8 bytes or an integral unitless Number.", "Text", GesDiagnosticSymbolKind.Type,
            GesDiagnosticCodes.ValidateInvalidTransactionKey, key);
    }

    private static void ValidateSeedExpression(
        GesParsedScript parsedScriptContext,
        GesExpressionNode seedExpression,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        GesFindings errors,
        DeclaredTypes declaredTypes)
    {
        var result = ClassifyExpression(seedExpression, callables, typeDefinitions, declaredTypes, new CallableResults());
        if (result.IsOpen || result.TypeName is "integer" ||
            seedExpression is GesConstantReferenceExpressionNode constant && declaredTypes.TryGetValue("$" + constant.Name, out var constantType) && constantType == "integer" ||
            HasExplicitNumberSeedConversion(seedExpression, declaredTypes) ||
            seedExpression is GesFloatLiteralExpressionNode floatingPoint && GesNumber.CanRepresentAsInteger(floatingPoint.Value))
        {
            return;
        }

        errors.Add(
            parsedScriptContext,
            "A random seed must be statically known as a unitless integer or explicitly converted with 'as :Number'; at runtime the result is used as a seed only when it is an exact unitless signed 64-bit integer.",
            "Number",
            GesDiagnosticSymbolKind.Type,
            GesDiagnosticCodes.ValidateInvalidTypeConstructor,
            seedExpression);
    }

    private static bool HasExplicitNumberSeedConversion(GesExpressionNode expression, DeclaredTypes declaredTypes)
    {
        return expression switch
        {
            GesTypeCastExpressionNode { TypeName: "number" } => true,
            GesTypeConstructorExpressionNode { TypeName: "number" } => true,
            GesIdentifierExpressionNode identifier => declaredTypes.TryGetValue(identifier.Name, out var declaredType) && declaredType == "number",
            GesUnaryExpressionNode { Operator: GesUnaryOperator.Negate } unary => HasExplicitNumberSeedConversion(unary.Operand, declaredTypes),
            _ => false
        };
    }

    private static StaticExpressionInfo ClassifyMemberAccess(
        GesMemberAccessExpressionNode memberAccess,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        DeclaredTypes declaredTypes,
        CallableResults callableResults)
    {
        var target = ClassifyExpression(memberAccess.Target, callables, typeDefinitions, declaredTypes, callableResults);
        // `h.@root` of attached or keyed types with one root type is a handle of that root type.
        if (memberAccess.Member == "@root" && GesHandleTypeNames.IsHandleType(target.TypeName))
            return GesHandleTypeNames.CommonRoot(target.TypeName!, callables.HandleTypes) is { } root ? StaticExpressionInfo.Other("@" + root.Name) : StaticExpressionInfo.Unknown;

        if (string.IsNullOrWhiteSpace(target.TypeName) ||
            !typeDefinitions.TryGetValue(target.TypeName!, out var typeDefinition))
        {
            return target.IsOpen ? StaticExpressionInfo.Open : StaticExpressionInfo.Unknown;
        }

        var field = FindField(typeDefinition.Fields, memberAccess.Member);
        return field is null ? StaticExpressionInfo.Unknown : FromDeclaredType(callables.RecordDefinitions.ContainsKey(target.TypeName!) ? callables.DeclaredType(field.TypeName) : field.TypeName);
    }

    private static StaticExpressionInfo ClassifyCall(
        GesCallExpressionNode call,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        DeclaredTypes declaredTypes,
        CallableResults callableResults)
    {
        var callable = GesCallableSignatures.Resolve(callables.Definitions, call);
        // A name that is a binding calls the handler it holds.
        if (callable is null) return callables.Names.Has(call.Name) || callables.IsUnbound(call) ? StaticExpressionInfo.Open : StaticExpressionInfo.Unknown;

        if (callable.Kind == GesCallableKind.PredicateCall) return StaticExpressionInfo.Boolean;

        var callableKey = $"{callable.Kind}:{callable.SignatureId}";
        if (callableResults.Results.TryGetValue(callableKey, out var known) || callables.Results.TryGetValue(callableKey, out known)) return known;
        if (callableResults.PendingKeys.Contains(callableKey))
        {
            callableResults.Cyclic = true;
            return StaticExpressionInfo.Open;
        }

        if (callableResults.Pending.Count > 0)
        {
            callableResults.Missing ??= callable;
            return StaticExpressionInfo.Unknown;
        }

        callableResults.Push(callable, callableKey);
        while (callableResults.Pending.Count > 0)
        {
            var (current, currentKey) = callableResults.Pending[^1];
            callableResults.Missing = null;
            // A callee sees only its own parameters and the constants, so its result holds for every caller.
            var result = ClassifyBody(current, callables, typeDefinitions, callableResults);
            if (callableResults.Missing is { } missing)
            {
                callableResults.Missing = null;
                callableResults.Push(missing, $"{missing.Kind}:{missing.SignatureId}");
                continue;
            }

            callableResults.Results[currentKey] = result;
            callableResults.Pop(currentKey);
        }

        if (!callableResults.Cyclic)
            foreach (var entry in callableResults.Results) callables.Results[entry.Key] = entry.Value;
        return callableResults.Results[callableKey];
    }

    // The result type of a function: that of its one returned value, or what all of its returned values agree on, with nothing
    // for a `return` without a value and for a body whose end is reached (specs/Language.md#return).
    private static StaticExpressionInfo ClassifyBody(
        GesCallableDefinition callable,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        CallableResults callableResults)
    {
        if (callable.Statements.Count == 1 && callable.Statements[0] is GesReturnStatementNode { Expression: { } only })
            return ClassifyExpression(only, callables, typeDefinitions, CalleeTypes(callable.ParameterList, callables), callableResults);
        StaticExpressionInfo? result = ReachesEnd(callable.Statements) ? StaticExpressionInfo.Nothing : null;
        ClassifyReturns(callable.Statements, callables, typeDefinitions, ValidationScope.Create(callable.ParameterList, callables), callableResults, ref result);
        return result ?? StaticExpressionInfo.Nothing;
    }

    private static void ClassifyReturns(
        IReadOnlyList<GesStatementNode> statements,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        ValidationScope scope,
        CallableResults callableResults,
        ref StaticExpressionInfo? result)
    {
        foreach (var statement in statements)
        {
            switch (statement)
            {
                case GesReturnStatementNode returned:
                    var info = returned.Expression is { } value ? ClassifyExpression(value, callables, typeDefinitions, scope.DeclaredTypes, callableResults) : StaticExpressionInfo.Nothing;
                    result = result is { } earlier ? MergeReturnedResults(earlier, info) : info;
                    break;
                // What does not parse may return anything.
                case GesErrorStatementNode: result = StaticExpressionInfo.Open; break;
                case GesLetStatementNode let:
                    if (!scope.ContainsInCurrentScope(let.Identifier)) scope.Declare(let.Identifier, BindingTypeName(let.Expression, callables, typeDefinitions, scope, callableResults));
                    break;
                case GesIfStatementNode ifStatement:
                    var conditionScope = ValidationScope.CreateChild(scope);
                    foreach (var condition in ifStatement.Conditions)
                        if (condition.Binding is { } binding && !conditionScope.ContainsInCurrentScope(binding))
                            conditionScope.Declare(binding, BindingTypeName(condition.Expression, callables, typeDefinitions, conditionScope, callableResults));
                    ClassifyReturns(ifStatement.ThenBody.Statements, callables, typeDefinitions, conditionScope, callableResults, ref result);
                    if (ifStatement.ElseBody is { } elseBody) ClassifyReturns(elseBody.Statements, callables, typeDefinitions, ValidationScope.CreateChild(scope), callableResults, ref result);
                    break;
                case GesForStatementNode forStatement:
                    ClassifyReturns(forStatement.Body.Statements, callables, typeDefinitions, ValidationScope.CreateChild(scope), callableResults, ref result);
                    break;
                case GesSeededRandomStatementNode seeded:
                    ClassifyReturns(seeded.Body.Statements, callables, typeDefinitions, ValidationScope.CreateChild(scope), callableResults, ref result);
                    break;
            }
        }
    }

    // Whether control may reach the end of the statements: not behind a `return` or a `fail`, nor behind an `if` whose branches all return.
    private static bool ReachesEnd(IReadOnlyList<GesStatementNode> statements)
        => statements.Count == 0 || statements[^1] switch
        {
            GesReturnStatementNode or GesExpressionStatementNode { Expression: GesFailExpressionNode } => false,
            GesIfStatementNode ifStatement => ifStatement.ElseBody is null || ReachesEnd(ifStatement.ThenBody.Statements) || ReachesEnd(ifStatement.ElseBody.Statements),
            GesSeededRandomStatementNode seeded => ReachesEnd(seeded.Body.Statements),
            _ => true
        };

    private static StaticExpressionInfo MergeReturnedResults(StaticExpressionInfo left, StaticExpressionInfo right)
    {
        if (left.IsOpen || right.IsOpen) return StaticExpressionInfo.Open;
        if (left.IsPredicateCompatible && right.IsPredicateCompatible) return MergePredicateCompatibleResults(left, right);
        return left.TypeName is { } name && name == right.TypeName ? left : StaticExpressionInfo.Unknown;
    }

    private static string? BindingTypeName(GesExpressionNode expression, ValidationCallables callables, IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, ValidationScope scope, CallableResults callableResults)
    {
        var info = ClassifyExpression(expression, callables, typeDefinitions, scope.DeclaredTypes, callableResults);
        return info.IsOpen ? OpenType : InferImmutableBindingType(expression, callables.Constants) ?? StaticTypeName(info);
    }

    private static StaticExpressionInfo ClassifyUnary(
        GesUnaryExpressionNode unary,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        DeclaredTypes declaredTypes,
        CallableResults callableResults)
    {
        return unary.Operator switch
        {
            GesUnaryOperator.Parse or GesUnaryOperator.ParseStrict or GesUnaryOperator.TypeOf or GesUnaryOperator.FailureOf or GesUnaryOperator.FailureDetailsOf => StaticExpressionInfo.Unknown,
            GesUnaryOperator.HasValue or GesUnaryOperator.Empty or GesUnaryOperator.Chance or GesUnaryOperator.IsFailure => StaticExpressionInfo.Boolean,
            GesUnaryOperator.Abs => ClassifyUnitPreserving(unary.Operand, vectorMagnitude: true, callables, typeDefinitions, declaredTypes, callableResults),
            GesUnaryOperator.Floor or GesUnaryOperator.Ceil or GesUnaryOperator.Truncate or
                GesUnaryOperator.RoundHalfEven or GesUnaryOperator.RoundHalfUp or GesUnaryOperator.RoundHalfDown
                => ClassifyUnitPreserving(unary.Operand, vectorMagnitude: false, callables, typeDefinitions, declaredTypes, callableResults),
            GesUnaryOperator.NaturalLog or GesUnaryOperator.Exp or
                GesUnaryOperator.DegreeToRadians or GesUnaryOperator.DegreeFromRadians or GesUnaryOperator.WrapDegree or
                GesUnaryOperator.Sin or GesUnaryOperator.Cos or GesUnaryOperator.Tan or
                GesUnaryOperator.Asin or GesUnaryOperator.Acos or GesUnaryOperator.Atan => StaticExpressionInfo.Other("number"),
            GesUnaryOperator.Negate => ClassifyExpression(unary.Operand, callables, typeDefinitions, declaredTypes, callableResults),
            GesUnaryOperator.Not => ClassifyExpression(unary.Operand, callables, typeDefinitions, declaredTypes, callableResults).IsPredicateCompatible
                ? StaticExpressionInfo.Boolean
                : StaticExpressionInfo.Unknown,
            _ => StaticExpressionInfo.Other()
        };
    }

    // abs and rounding keep a scalar Quantity's unit, so a statically unknown operand leaves the result unknown too.
    // Only abs accepts a vector, whose magnitude keeps a unit the nominal type does not expose; rounding a vector is
    // nothing, so it classifies as a unitless number.
    private static StaticExpressionInfo ClassifyUnitPreserving(
        GesExpressionNode operand,
        bool vectorMagnitude,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        DeclaredTypes declaredTypes,
        CallableResults callableResults)
    {
        var info = ClassifyExpression(operand, callables, typeDefinitions, declaredTypes, callableResults);
        if (info.IsOpen) return info;
        var type = info.TypeName;
        if (type?.StartsWith("quantity:", StringComparison.Ordinal) == true)
            return StaticExpressionInfo.Other(type);
        return type is null || vectorMagnitude && type == "vector" ? StaticExpressionInfo.Other() : StaticExpressionInfo.Other("number");
    }

    private static StaticExpressionInfo ClassifyBinary(
        GesBinaryExpressionNode binary,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        DeclaredTypes declaredTypes,
        CallableResults callableResults)
    {
        return binary.Operator switch
        {
            GesBinaryOperator.Equal or
                GesBinaryOperator.NotEqual or
                GesBinaryOperator.Less or
                GesBinaryOperator.Greater or
                GesBinaryOperator.LessOrEqual or
                GesBinaryOperator.GreaterOrEqual or
                GesBinaryOperator.Contains or
                GesBinaryOperator.ContainsValue or
                GesBinaryOperator.StartsWith or
                GesBinaryOperator.EndsWith => StaticExpressionInfo.Boolean,
            GesBinaryOperator.And or
                GesBinaryOperator.Or or
                GesBinaryOperator.Xor or
                GesBinaryOperator.Implies => ClassifyExpression(binary.Left, callables, typeDefinitions, declaredTypes, callableResults).IsPredicateCompatible &&
                                             ClassifyExpression(binary.Right, callables, typeDefinitions, declaredTypes, callableResults).IsPredicateCompatible
                ? StaticExpressionInfo.Boolean
                : StaticExpressionInfo.Unknown,
            GesBinaryOperator.Default => MergePredicateCompatibleResults(
                ClassifyExpression(binary.Left, callables, typeDefinitions, declaredTypes, callableResults),
                ClassifyExpression(binary.Right, callables, typeDefinitions, declaredTypes, callableResults)),
            _ => StaticExpressionInfo.Other()
        };
    }

    private static StaticExpressionInfo ClassifyGuardedChoice(
        GesGuardedChoiceExpressionNode guardedChoice,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        DeclaredTypes declaredTypes,
        CallableResults callableResults)
    {
        var result = StaticExpressionInfo.Nothing;
        for (var index = 0; index < guardedChoice.Branches.Count; index++)
        {
            var branch = guardedChoice.Branches[index];
            result = MergePredicateCompatibleResults(result, ClassifyExpression(branch.ValueExpression, callables, typeDefinitions, declaredTypes, callableResults));
            if (!result.IsPredicateCompatible) return result;
        }

        return MergePredicateCompatibleResults(result, ClassifyExpression(guardedChoice.OtherwiseExpression, callables, typeDefinitions, declaredTypes, callableResults));
    }

    private static StaticExpressionInfo MergePredicateCompatibleResults(StaticExpressionInfo left, StaticExpressionInfo right)
    {
        if (!left.IsPredicateCompatible || !right.IsPredicateCompatible)
        {
            return left.Kind == StaticExpressionKind.Unknown || right.Kind == StaticExpressionKind.Unknown
                ? StaticExpressionInfo.Unknown
                : StaticExpressionInfo.Other();
        }

        if (left.IsOpen || right.IsOpen) return StaticExpressionInfo.Open;
        return left.Kind == StaticExpressionKind.Boolean || right.Kind == StaticExpressionKind.Boolean
            ? StaticExpressionInfo.Boolean
            : StaticExpressionInfo.Nothing;
    }

    // A timer name is Text, Tag or a handle; a statically known other type is rejected like a send delay of another unit.
    private static void ValidateTimerName(
        GesParsedScript parsedScriptContext,
        GesExpressionNode name,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        GesFindings errors,
        DeclaredTypes? declaredTypes)
    {
        ValidateExpressionReferences(parsedScriptContext, name, callables, typeDefinitions, errors, declaredTypes);
        var nameType = ClassifyExpression(name, callables, typeDefinitions, declaredTypes ?? NoDeclaredTypes, new CallableResults());
        if (nameType.TypeName is not null && nameType.Kind is not (StaticExpressionKind.Unknown or StaticExpressionKind.Nothing) && nameType.TypeName is not ("text" or "tag") &&
            !GesHandleTypeNames.IsHandleType(nameType.TypeName))
            errors.Add(parsedScriptContext, "Timer name requires Text, Tag or a handle", "Text", GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTypeConstructor, name);
    }

    private static void ValidateExpressionReferences(
        GesParsedScript parsedScriptContext,
        GesExpressionNode expression,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        GesFindings errors,
        DeclaredTypes? declaredTypes = null)
    {
        declaredTypes ??= NoDeclaredTypes;
        while (true)
        {
            switch (expression)
            {
                case GesAssemblyExpressionNode assembly:
                    foreach (var line in assembly.Block.Lines)
                        foreach (var operand in line.Operands) ValidateExpressionReferences(parsedScriptContext, operand, callables, typeDefinitions, errors, declaredTypes);
                    return;

                case GesNothingLiteralExpressionNode: return;

                case GesConstantReferenceExpressionNode constant:
                    if (!callables.Constants.ContainsKey(constant.Name))
                        errors.Add(parsedScriptContext, $"No constant named '${constant.Name}' exists", constant.Name, GesDiagnosticSymbolKind.GlobalDefinition, GesDiagnosticCodes.ValidateUnresolvedConstant, constant, GesMissing.Name);
                    return;

                case GesDiceExpressionNode dice:
                    ValidateCount(parsedScriptContext, dice.DiceCount, "dice count", dice, errors);
                    ValidateCount(parsedScriptContext, dice.SideCount, "dice side count", dice, errors);
                    return;

                case GesIdentifierExpressionNode:
                case GesHandlerLiteralExpressionNode: return;

                case GesCallExpressionNode call:
                    ValidateCallExpression(parsedScriptContext, call, callables, errors);
                    for (var argumentIndex = 0; argumentIndex < call.ArgumentList.Arguments.Count; argumentIndex++)
                        ValidateExpressionReferences(parsedScriptContext, call.ArgumentList.Arguments[argumentIndex].Expression, callables, typeDefinitions, errors, declaredTypes);
                    if (GesCallableSignatures.Resolve(callables.Definitions, call) is { } callee)
                        for (var argumentIndex = 0; argumentIndex < call.ArgumentList.Arguments.Count && argumentIndex < callee.ParameterList.Count; argumentIndex++)
                            ValidateHandleView(parsedScriptContext, call.ArgumentList.Arguments[argumentIndex].Expression, callee.ParameterList[argumentIndex].DeclaredType, callables, typeDefinitions, declaredTypes, errors);

                    return;

                case GesMessageLiteralExpressionNode messageLiteral:
                    for (var argumentIndex = 0; argumentIndex < messageLiteral.Arguments.Count; argumentIndex++)
                        ValidateExpressionReferences(parsedScriptContext, messageLiteral.Arguments[argumentIndex].Expression, callables, typeDefinitions, errors, declaredTypes);

                    return;

                case GesExtensionCallExpressionNode extensionCall:
                    for (var argumentIndex = 0; argumentIndex < extensionCall.Arguments.Count; argumentIndex++)
                    {
                        var argument = extensionCall.Arguments[argumentIndex];
                        ValidateExpressionReferences(parsedScriptContext, argument.Expression, callables, typeDefinitions, errors, declaredTypes);
                    }

                    return;

                case GesTypeConstructorExpressionNode typeConstructor: ValidateTypeConstructorExpression(parsedScriptContext, typeConstructor, callables, typeDefinitions, errors, declaredTypes); return;

                case GesPredicateCallExpressionNode predicateCall:
                    if (callables.Names.ResolvePredicate(predicateCall.PredicateName, predicateCall.Value is null ? 0 : 1) is null)
                    {
                        errors.Add(
                            parsedScriptContext,
                            $"Predicate '{predicateCall.PredicateName}' must exist and declare exactly {(predicateCall.Value is null ? 0 : 1)} parameters for this 'is' form",
                            predicateCall.PredicateName,
                            GesDiagnosticSymbolKind.Predicate,
                            GesDiagnosticCodes.ValidateInvalidPredicate,
                            predicateCall,
                            GesMissing.Name);
                    }

                    if (predicateCall.Value is null) return;
                    expression = predicateCall.Value;
                    continue;

                case GesExtensionPredicateExpressionNode extensionPredicate:
                    expression = extensionPredicate.Value;
                    continue;

                case GesSendExpressionNode send:
                    ValidateExpressionReferences(parsedScriptContext, send.Message, callables, typeDefinitions, errors, declaredTypes);
                    if (send.Kind == GesPublishStatementKind.Publish) ValidateInternalHandlesStayLocal(parsedScriptContext, send.Message, callables, typeDefinitions, errors, declaredTypes);
                    if (send.Delay is not null)
                    {
                        ValidateExpressionReferences(parsedScriptContext, send.Delay, callables, typeDefinitions, errors, declaredTypes);
                        var delayType = ClassifyExpression(send.Delay, callables, typeDefinitions, declaredTypes ?? NoDeclaredTypes, new CallableResults());
                        // An exact Duration delays as its milliseconds; a calendar one has no fixed length (specs/Semantics/Time.md#exact-durations-and-time-quantities).
                        if (delayType.TypeName == "duration")
                        {
                            if (ConstantTemporal(send.Delay) is { Kind: GesBytecodeTypeKind.Duration } constantDelay && (constantDelay.DurationMonths != 0 || constantDelay.DurationDays != 0))
                                errors.Add(parsedScriptContext, "Send delay requires an exact Duration without months or days", "Duration", GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTypeConstructor, send.Delay);
                        }
                        else if (delayType.TypeName is not null && delayType.Kind is not (StaticExpressionKind.Unknown or StaticExpressionKind.Nothing) && GesQuantityUnits.ParseQuantityTypeName(delayType.TypeName) != GesQuantityUnit.UnitSecond)
                            errors.Add(parsedScriptContext, "Send delay requires a time quantity or an exact Duration", "Quantity(s)", GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTypeConstructor, send.Delay);
                    }
                    if (send.Name is not null) ValidateTimerName(parsedScriptContext, send.Name, callables, typeDefinitions, errors, declaredTypes);
                    if (send.BoundIndex >= byte.MaxValue)
                        errors.Add(parsedScriptContext, $"The argument that takes the entry of a deferred send must be among the first {byte.MaxValue} arguments.", "bound argument", GesDiagnosticSymbolKind.Unknown,
                            GesDiagnosticCodes.ValidateNumericLimitExceeded, send);
                    if (send is { Watch: { } watch, Watched: { } watched }) ValidateWatched(parsedScriptContext, watch, watched, callables, typeDefinitions, errors, declaredTypes);
                    foreach (var tag in send.Tags)
                    {
                        ValidateTagLiteral(parsedScriptContext, tag, errors, declaredTypes);
                        ValidateExpressionReferences(parsedScriptContext, tag, callables, typeDefinitions, errors, declaredTypes);
                    }
                    return;

                case GesCancelExpressionNode cancel:
                    if (cancel.Name is not null) ValidateTimerName(parsedScriptContext, cancel.Name, callables, typeDefinitions, errors, declaredTypes);
                    return;
                case GesSubscribeExpressionNode subscribe:
                    ValidateSubscription(parsedScriptContext, subscribe.Target, callables, typeDefinitions, errors, declaredTypes);
                    return;
                case GesUnaryExpressionNode unary: expression = unary.Operand; continue;

                case GesFailExpressionNode fail:
                    ValidateExpressionReferences(parsedScriptContext, fail.Tag, callables, typeDefinitions, errors, declaredTypes);
                    if (fail.Details is null) return;
                    ValidateFailureDetails(parsedScriptContext, fail.Details, callables, typeDefinitions, errors, declaredTypes);
                    expression = fail.Details;
                    continue;

                case GesVariadicTaggedExpressionNode variadic:
                    for (var argumentIndex = 0; argumentIndex < variadic.Arguments.Count; argumentIndex++)
                    {
                        var argument = variadic.Arguments[argumentIndex];
                        ValidateExpressionReferences(parsedScriptContext, argument, callables, typeDefinitions, errors, declaredTypes);
                    }

                    return;

                case GesIntrinsicCallExpressionNode intrinsic:
                    if (ExpectedArguments(intrinsic.Function, intrinsic.Arguments.Count) is { } expected)
                        errors.Add(parsedScriptContext, $"Intrinsic '{intrinsic.Function.ToSourceText()}' expects {expected} arguments but got {intrinsic.Arguments.Count}.", intrinsic.Function.ToSourceText(), GesDiagnosticSymbolKind.Function,
                            GesDiagnosticCodes.ValidateWrongFunctionArity, intrinsic);
                    for (var argumentIndex = 0; argumentIndex < intrinsic.Arguments.Count; argumentIndex++)
                        ValidateExpressionReferences(parsedScriptContext, intrinsic.Arguments[argumentIndex], callables, typeDefinitions, errors, declaredTypes);
                    return;

                case GesBetweenExpressionNode between:
                    ValidateExpressionReferences(parsedScriptContext, between.Value, callables, typeDefinitions, errors, declaredTypes);
                    ValidateExpressionReferences(parsedScriptContext, between.Minimum, callables, typeDefinitions, errors, declaredTypes);
                    expression = between.Maximum;
                    continue;

                case GesClampExpressionNode clamp:
                    ValidateExpressionReferences(parsedScriptContext, clamp.Value, callables, typeDefinitions, errors, declaredTypes);
                    ValidateExpressionReferences(parsedScriptContext, clamp.Minimum, callables, typeDefinitions, errors, declaredTypes);
                    expression = clamp.Maximum;
                    continue;

                case GesRangeExpressionNode rangeExpression:
                    ValidateExpressionReferences(parsedScriptContext, rangeExpression.FromExpression, callables, typeDefinitions, errors, declaredTypes);
                    ValidateExpressionReferences(parsedScriptContext, rangeExpression.ToExpression, callables, typeDefinitions, errors, declaredTypes);
                    if (rangeExpression.StepExpression is not null)
                    {
                        expression = rangeExpression.StepExpression;
                        continue;
                    }

                    return;

                case GesRandomExpressionNode random:
                    ValidateExpressionReferences(parsedScriptContext, random.FromExpression, callables, typeDefinitions, errors, declaredTypes);
                    expression = random.ToExpression;
                    continue;

                case GesSeededRandomExpressionNode seededRandom:
                    ValidateExpressionReferences(parsedScriptContext, seededRandom.SeedExpression, callables, typeDefinitions, errors, declaredTypes);
                    ValidateSeedExpression(parsedScriptContext, seededRandom.SeedExpression, callables, typeDefinitions, errors, declaredTypes ?? NoDeclaredTypes);
                    expression = seededRandom.BodyExpression;
                    continue;

                case GesGeneratedCollectionExpressionNode generatedCollection:
                    ValidateIterationSourceReferences(parsedScriptContext, generatedCollection.Source, callables, typeDefinitions, errors, declaredTypes);
                    if (generatedCollection.Predicate is not null) ValidateExpressionReferences(parsedScriptContext, generatedCollection.Predicate, callables, typeDefinitions, errors, declaredTypes);

                    expression = generatedCollection.Projection;
                    continue;

                case GesGuardedChoiceExpressionNode guardedChoice:
                    for (var branchIndex = 0; branchIndex < guardedChoice.Branches.Count; branchIndex++)
                    {
                        var branch = guardedChoice.Branches[branchIndex];
                        ValidateExpressionReferences(parsedScriptContext, branch.ValueExpression, callables, typeDefinitions, errors, declaredTypes);
                        ValidateExpressionReferences(parsedScriptContext, branch.ConditionExpression, callables, typeDefinitions, errors, declaredTypes);
                    }

                    expression = guardedChoice.OtherwiseExpression;
                    continue;

                case GesBinaryExpressionNode binary:
                    ValidateExpressionReferences(parsedScriptContext, binary.Left, callables, typeDefinitions, errors, declaredTypes);
                    expression = binary.Right;
                    continue;

                case GesTypeCheckExpressionNode typeCheck:
                    // A check may name a custom type bound only later, such as a record value that a message delivers.
                    if (GesHandleTypeNames.IsHandleType(typeCheck.TypeName)) ValidateHandleTypeName(parsedScriptContext, typeCheck.TypeName, callables.HandleTypes, errors, typeCheck);
                    else if (IsUnknownUnit(typeCheck.TypeName)) UnknownUnit(parsedScriptContext, "'is'", typeCheck.TypeName, typeCheck, errors);
                    expression = typeCheck.Value;
                    continue;

                case GesNothingCheckExpressionNode nothingCheck: expression = nothingCheck.Value; continue;
                case GesSignatureCheckExpressionNode signatureCheck: expression = signatureCheck.Value; continue;

                case GesTypeValueExpressionNode typeValue:
                    // A type value names a type without constructing it; only a handle type must be declared.
                    if (GesTypeValueNames.ReferenceText(typeValue.TypeName) is null)
                        errors.Add(parsedScriptContext, $"':Type' holds a built-in, record, schema, external or handle type, not '{typeValue.TypeName}'.", typeValue.TypeName, GesDiagnosticSymbolKind.Type,
                            GesDiagnosticCodes.ValidateInvalidTypeConstructor, typeValue);
                    else if (GesHandleTypeNames.IsHandleType(typeValue.TypeName)) ValidateHandleTypeName(parsedScriptContext, typeValue.TypeName, callables.HandleTypes, errors, typeValue);
                    return;

                case GesTypeCastExpressionNode typeCast:
                    // A constant that is no value of a date or time type is an error (specs/Semantics/Time.md#binding-errors).
                    if (GesDataConstruction.TemporalKind(typeCast.TypeName) is not null && ConstantTemporal(typeCast) is { IsNothing: true })
                        errors.Add(parsedScriptContext, $"The constant is no value of ':{GesValue.TemporalTypeName(GesDataConstruction.TemporalKind(typeCast.TypeName)!.Value)}'.", typeCast.TypeName,
                            GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTypeConstructor, typeCast);
                    if (IsUnknownUnit(typeCast.TypeName)) UnknownUnit(parsedScriptContext, "'as'", typeCast.TypeName, typeCast, errors);
                    if (typeCast.TypeName == "record")
                        errors.Add(parsedScriptContext, "':Record' is no cast target; use ':Record(type, fields)' to build a Record.", "record", GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTypeConstructor, typeCast);
                    // A handle has no constructor and no cast; only parameter and field types check handles (specs/Language.md#handles).
                    if (GesHandleTypeNames.IsHandleType(typeCast.TypeName))
                        errors.Add(
                            parsedScriptContext,
                            $"'as {typeCast.TypeName}' is only a parameter or field type; use 'is {typeCast.TypeName}' to test a value.",
                            typeCast.TypeName,
                            GesDiagnosticSymbolKind.Type,
                            GesDiagnosticCodes.ValidateInvalidHandleUse,
                            typeCast);
                    else if (ClassifyExpression(typeCast.Value, callables, typeDefinitions, declaredTypes ?? NoDeclaredTypes, new CallableResults()).TypeName is { } castSource &&
                             GesHandleTypeNames.IsHandleType(castSource))
                    {
                        if (!IsBuiltinConstructorType(typeCast.TypeName) && StatelessAlternative(castSource, callables.HandleTypes) is { } stateless)
                            errors.Add(
                                parsedScriptContext,
                                $"'@{stateless.Name}' has no state, so 'as :{typeCast.TypeName}' reads nothing; declare it with 'of :State' to read state.",
                                typeCast.TypeName,
                                GesDiagnosticSymbolKind.Type,
                                GesDiagnosticCodes.ValidateInvalidHandleUse,
                                typeCast);
                        else if (GesHandleTypeNames.HasProjection(castSource))
                            ValidateProjectedStateCast(parsedScriptContext, typeCast, castSource, callables.HandleTypes, errors);
                    }
                    expression = typeCast.Value;
                    continue;

                case GesMemberAccessExpressionNode memberAccess:
                {
                    var targetType = ClassifyExpression(memberAccess.Target, callables, typeDefinitions, declaredTypes ?? NoDeclaredTypes, new CallableResults()).TypeName;
                    var meta = IsHandleMetaMember(memberAccess.Member);
                    if (meta && !GesHandleTypeNames.IsKnownMetaMember(memberAccess.Member))
                        errors.Add(
                            parsedScriptContext,
                            $"'.{memberAccess.Member}' is no handle meta member; they are '.@id', '.@version', '.@root', '.@part', '.@cached', '.@resolved' and '.@missing'.",
                            memberAccess.Member,
                            GesDiagnosticSymbolKind.Type,
                            GesDiagnosticCodes.ValidateInvalidHandleUse,
                            memberAccess);
                    else if (meta && !string.IsNullOrEmpty(targetType) && !GesHandleTypeNames.IsHandleType(targetType))
                        errors.Add(
                            parsedScriptContext,
                            $"'.{memberAccess.Member}' reads a handle meta member, but the value is ':{targetType}', no handle.",
                            memberAccess.Member,
                            GesDiagnosticSymbolKind.Type,
                            GesDiagnosticCodes.ValidateInvalidHandleUse,
                            memberAccess);
                    else if (GesHandleTypeNames.IsHandleType(targetType))
                    {
                        if (meta || StatelessAlternative(targetType!, callables.HandleTypes) is not null) ValidateHandleMember(parsedScriptContext, memberAccess, targetType!, callables.HandleTypes, errors);
                        else if (GesHandleTypeNames.HasProjection(targetType!)) ValidateProjectedMember(parsedScriptContext, memberAccess, targetType!, callables.HandleTypes, errors);
                    }
                }

                expression = memberAccess.Target;
                continue;

                case GesStoreExpressionNode store when callables.HandleTypes.TryGetValue(store.TypeName.Substring(1), out var internalType) && internalType.IsInternal &&
                                                       store.Root is not null && (internalType.Part is null) == (store.Part is null):
                    // The owner constructs its own handles: `@X(id)`, `@X(root)` or `@X(root, part)` (specs/Language.md#internal-stores).
                    if (store.Part is not null) ValidateExpressionReferences(parsedScriptContext, store.Part, callables, typeDefinitions, errors, declaredTypes);
                    expression = store.Root;
                    continue;

                case GesStoreExpressionNode store:
                    if (store.Root is not null && callables.IsUnknownHandleType(store.TypeName)) UnknownHandleType(parsedScriptContext, GesHandleTypeNames.Split(store.TypeName).Name, store, errors);
                    else if (store.Part is not null)
                        errors.Add(parsedScriptContext, $"'{store.TypeName}(root, part)' constructs a handle only of an internal type with a part.", store.TypeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, store);
                    else
                        errors.Add(
                            parsedScriptContext,
                            $"'{store.TypeName}' reads a store only with '[:count]', '[:keys]', '[:values]', '[:entries]', '[:bytes]', '[:entryBytes]', '[:argmax]' or '[:argmin]'.",
                            store.TypeName,
                            GesDiagnosticSymbolKind.Type,
                            GesDiagnosticCodes.ValidateInvalidHandleUse,
                            store);
                    if (store.Root is null) return;
                    expression = store.Root;
                    continue;

                case GesStoreReadExpressionNode storeRead:
                    ValidateStoreName(parsedScriptContext, storeRead, callables, errors);
                    if (storeRead.Root is null) return;
                    expression = storeRead.Root;
                    continue;

                case GesCollectionAccessExpressionNode collectionAccess:
                    ValidateExpressionReferences(parsedScriptContext, collectionAccess.Target, callables, typeDefinitions, errors, declaredTypes);
                    ValidateCollectionSelectorReferences(parsedScriptContext, collectionAccess.Selector, callables, typeDefinitions, errors, declaredTypes);
                    return;

                case GesCombinedCollectionExpressionNode combined:
                    foreach (var source in combined.Sources) ValidateExpressionReferences(parsedScriptContext, source, callables, typeDefinitions, errors, declaredTypes);
                    return;
                case GesListLiteralExpressionNode list:
                    for (var itemIndex = 0; itemIndex < list.Items.Count; itemIndex++)
                    {
                        var item = list.Items[itemIndex];
                        ValidateExpressionReferences(parsedScriptContext, item, callables, typeDefinitions, errors, declaredTypes);
                    }

                    return;

                case GesMapLiteralExpressionNode dictionary:
                    for (var entryIndex = 0; entryIndex < dictionary.Entries.Count; entryIndex++)
                        ValidateExpressionReferences(parsedScriptContext, dictionary.Entries[entryIndex].Value, callables, typeDefinitions, errors, declaredTypes);

                    return;
            }

            break;
        }
    }

    private static void ValidateIterationSourceReferences(
        GesParsedScript parsedScriptContext,
        GesIterationSourceNode source,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        GesFindings errors,
        DeclaredTypes? declaredTypes = null)
    {
        switch (source)
        {
            case GesCollectionIterationSourceNode collectionSource: ValidateExpressionReferences(parsedScriptContext, collectionSource.Expression, callables, typeDefinitions, errors, declaredTypes); return;
            case GesRangeIterationSourceNode rangeSource: ValidateExpressionReferences(parsedScriptContext, rangeSource.RangeExpression, callables, typeDefinitions, errors, declaredTypes); return;
        }
    }

    private static void ValidateCollectionSelectorReferences(
        GesParsedScript parsedScriptContext,
        GesCollectionSelectorNode selector,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        GesFindings errors,
        DeclaredTypes? declaredTypes = null)
    {
        switch (selector)
        {
            case GesExpressionSelectorNode expressionSelector: Visit(expressionSelector.Expression); return;
            case GesSeriesTermSelectorNode seriesTermSelector: Visit(seriesTermSelector.IndexExpression); return;
            case GesPredicateSelectorNode predicateSelector: Visit(predicateSelector.Predicate); return;
            case GesCountSelectorNode countSelector: Visit(countSelector.Predicate); return;
            case GesDrawSelectorNode draw: ValidateCount(parsedScriptContext, draw.Count, "draw count", draw, errors); return;
            case GesSequenceSliceSelectorNode slice: ValidateCount(parsedScriptContext, slice.Count, "slice count", slice, errors); return;
            case GesPatternSelectorNode pattern: Pattern(pattern.Pattern); return;
            case GesTakePatternSelectorNode pattern: Pattern(pattern.Pattern); return;
            case GesObjectMatchSelectorNode match: Match(match.Pattern); return;
            case GesChooseSelectorNode chooseSelector:
                ValidateCount(parsedScriptContext, chooseSelector.Count, "choose count", chooseSelector, errors);
                Visit(chooseSelector.Predicate);
                Visit(chooseSelector.WeightExpression);
                return;
            case GesEdgeSelectorNode { Predicate: not null } edgeSelector: Visit(edgeSelector.Predicate); return;
            case GesForeachSelectorNode each: Visit(each.Expression); return;
            case GesFilterSelectorNode filterSelector: Visit(filterSelector.Predicate); return;
            case GesSumSelectorNode sumSelector: Visit(sumSelector.Projection); return;
            case GesAverageSelectorNode averageSelector: Visit(averageSelector.Projection); return;
            case GesFoldSelectorNode fold:
                Visit(fold.Seed);
                Visit(fold.Projection);
                return;
            case GesSelectSelectorNode selectSelector: Visit(selectSelector.Projection); return;
            case GesMapSelectorNode dictionarySelector:
                Visit(dictionarySelector.KeyProjection);
                Visit(dictionarySelector.ValueProjection);
                return;
            case GesMinSelectorNode minSelector: Visit(minSelector.Projection); return;
            case GesMaxSelectorNode maxSelector: Visit(maxSelector.Projection); return;
            case GesArgExtremaSelectorNode argSelector:
                Visit(argSelector.Projection);
                if (argSelector.Keys is not null) Visit(argSelector.Keys);
                return;
            case GesContainsSelectorNode containsSelector: Visit(containsSelector.ValueExpression); return;
            case GesDistinctSelectorNode { Projection: not null } distinctSelector: Visit(distinctSelector.Projection); return;
            case GesGroupBySelectorNode groupBySelector: Visit(groupBySelector.Projection); return;
            case GesOrderBySelectorNode orderBySelector: Visit(orderBySelector.Projection); return;
        }

        void Pattern(GesDicePatternNode pattern)
        {
            if (pattern is GesDiceCountPatternNode count) Visit(count.Face);
        }

        void Match(GesObjectMatchPatternNode pattern)
        {
            foreach (var entry in pattern.Entries)
                if (entry.Value is GesObjectMatchExpressionValueNode value) Visit(value.Expression);
                else if (entry.Value is GesObjectMatchNestedValueNode nested) Match(nested.Pattern);
        }

        void Visit(GesExpressionNode? expression)
        {
            if (expression is not null) ValidateExpressionReferences(parsedScriptContext, expression, callables, typeDefinitions, errors, declaredTypes);
        }
    }

    // The numbers of arguments an intrinsic takes when it does not take `count`.
    private static string? ExpectedArguments(GesIntrinsicFunction function, int count) => function switch
    {
        GesIntrinsicFunction.Atan2 => count == 2 ? null : "2",
        GesIntrinsicFunction.Hypot => count is 2 or 3 ? null : "2 or 3",
        GesIntrinsicFunction.LengthSquared or GesIntrinsicFunction.Normalize => count is 1 or 2 or 3 ? null : "1, 2 or 3",
        _ => count is 2 or 4 or 6 ? null : "2, 4 or 6"
    };

    // A call must name a declared signature (name plus ordered labels); otherwise the name has another arity, or no
    // callable exists. A labeled call of a binding gives the handler it holds these arguments.
    private static void ValidateCallExpression(GesParsedScript parsedScriptContext, GesCallExpressionNode call, ValidationCallables callables, GesFindings errors)
    {
        var resolved = GesCallableSignatures.Resolve(callables.Definitions, call);
        if (resolved is { Exported: false }) return;
        if (resolved is not null || callables.Names.HasOnlyExported(call.Name))
        {
            errors.Add(parsedScriptContext, $"'{call.Name}' is exported and only the application calls it; put what both need into a plain function", call.Name, GesDiagnosticSymbolKind.Function,
                GesDiagnosticCodes.ValidateExportedCall, call, resolved is null ? GesMissing.Name : GesMissing.None);
        }
        else if (callables.Names.Has(call.Name))
        {
            var predicate = callables.Names.IsPredicate(call.Name);
            errors.Add(
                parsedScriptContext,
                $"No overload of '{call.Name}' matches signature '{GesCallableSignatures.Create(call.Name, call.ArgumentList.Arguments)}'",
                call.Name,
                predicate ? GesDiagnosticSymbolKind.Predicate : GesDiagnosticSymbolKind.Function,
                predicate ? GesDiagnosticCodes.ValidateWrongPredicateArity : GesDiagnosticCodes.ValidateWrongFunctionArity,
                call,
                GesMissing.Name);
        }
        else if (callables.IsUnbound(call, out var isHidden) ? !isHidden || AllArgumentsUnlabeled(call.ArgumentList.Arguments) : AllArgumentsUnlabeled(call.ArgumentList.Arguments))
        {
            errors.Add(parsedScriptContext, $"No predicate or function named '{call.Name}' exists", call.Name, GesDiagnosticSymbolKind.GlobalDefinition, GesDiagnosticCodes.ValidateMissingCallable, call, GesMissing.Name);
        }
    }

    private static bool AllArgumentsUnlabeled(IReadOnlyList<GesArgumentNode> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index].Label is not null) return false;
        }

        return true;
    }

    private static int CountUnlabeledArguments(IReadOnlyList<GesArgumentNode> arguments)
    {
        var count = 0;
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index].Label is null) count++;
        }

        return count;
    }

    private static int CountLabeledArguments(IReadOnlyList<GesArgumentNode> arguments)
    {
        var count = 0;
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index].Label is not null) count++;
        }

        return count;
    }

    private static GesTypeFieldDefinitionNode[] ReadConstructorFields(IReadOnlyList<GesTypeFieldDefinitionNode> fields)
    {
        var count = 0;
        for (var index = 0; index < fields.Count; index++)
        {
            if (fields[index].IsConstructorParameter) count++;
        }

        if (count == 0) return [];

        var constructorFields = new GesTypeFieldDefinitionNode[count];
        var targetIndex = 0;
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            if (field.IsConstructorParameter) constructorFields[targetIndex++] = field;
        }

        return constructorFields;
    }

    private static int CountUnlabeledConstructorFields(IReadOnlyList<GesTypeFieldDefinitionNode> fields)
    {
        var count = 0;
        for (var index = 0; index < fields.Count; index++)
        {
            if (string.Equals(fields[index].ConstructorLabel, GesMessageSignature.UnlabeledParameterName, StringComparison.Ordinal)) count++;
        }

        return count;
    }

    private static HashSet<string> BuildLabeledConstructorFieldSet(IReadOnlyList<GesTypeFieldDefinitionNode> fields)
    {
        var fieldNames = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < fields.Count; index++)
        {
            var label = fields[index].ConstructorLabel;
            if (label is not null &&
                !string.Equals(label, GesMessageSignature.UnlabeledParameterName, StringComparison.Ordinal))
            {
                fieldNames.Add(label);
            }
        }

        return fieldNames;
    }

    private static void ValidateTypeConstructorExpression(
        GesParsedScript parsedScriptContext,
        GesTypeConstructorExpressionNode constructor,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        GesFindings errors,
        DeclaredTypes? declaredTypes = null)
    {
        for (var argumentIndex = 0; argumentIndex < constructor.Arguments.Count; argumentIndex++)
            ValidateExpressionReferences(parsedScriptContext, constructor.Arguments[argumentIndex].Expression, callables, typeDefinitions, errors, declaredTypes);

        if (constructor.TypeName is "__split" or "__splitWhitespace") return;
        if (constructor.TypeName == "handlerSet")
        {
            ValidateHandlerSetConstructor(parsedScriptContext, constructor, errors);
            return;
        }
        if (GesDataConstruction.TemporalKind(constructor.TypeName) is { } temporalKind)
        {
            ValidateTemporalConstructor(parsedScriptContext, constructor, temporalKind, errors);
            return;
        }
        if (constructor.TypeName == "failure")
        {
            var names = new string[constructor.Arguments.Count];
            for (var i = 0; i < names.Length; i++) names[i] = constructor.Arguments[i].Name;
            if (GesDataConstruction.Positions(constructor.TypeName, names) is not { } positions)
            {
                AddTypeConstructorError(parsedScriptContext, constructor, "A failure takes a tag and optionally details; use ':Failure(#tag, details)'.", errors);
                return;
            }

            if (names.Length == 2) ValidateFailureDetails(parsedScriptContext, constructor.Arguments[positions[1]].Expression, callables, typeDefinitions, errors, declaredTypes);
            return;
        }
        if (constructor.TypeName is "record" or "range" or "series" or "number" or "message" or "nothing" or "percentage" or "boolean" or "text" or "tag" or "list" or "map" or "dice" or "bytes" or "handler")
        {
            var labels = new string[constructor.Arguments.Count];
            for (var i = 0; i < labels.Length; i++) labels[i] = constructor.Arguments[i].Name;
            if (constructor.TypeName == "message")
            {
                foreach (var argument in constructor.Arguments)
                    if (argument.Label == "value" || argument.Label == "tags" && constructor.Arguments[0].Expression is not GesMessageLiteralExpressionNode)
                    {
                        AddTypeConstructorError(parsedScriptContext, constructor, "A message form takes no 'value' or 'tags' label; use ':Message(Name(...) with #tag)'.", errors);
                        return;
                    }
                if (constructor.Arguments.Count == 2) ValidateTagLiteral(parsedScriptContext, constructor.Arguments[1].Expression, errors, declaredTypes);
            }
            if (GesDataConstruction.Positions(constructor.TypeName, labels) is null)
                AddTypeConstructorError(parsedScriptContext, constructor, "Invalid data constructor arguments", errors);
            return;
        }
        if (IsBuiltinConstructorType(constructor.TypeName))
        {
            ValidateBuiltinTypeConstructor(parsedScriptContext, constructor, errors);
            return;
        }

        if (!typeDefinitions.TryGetValue(constructor.TypeName, out var typeDefinition))
        {
            if (IsUnknownUnit(constructor.TypeName)) UnknownUnit(parsedScriptContext, "A constructor", constructor.TypeName, constructor, errors);
            else
                errors.Add(parsedScriptContext, $"Unknown type constructor ':{constructor.TypeName}'" + callables.TypeHint(constructor.TypeName, true), constructor.TypeName, GesDiagnosticSymbolKind.Type,
                    GesDiagnosticCodes.ValidateInvalidTypeConstructor, constructor, GesMissing.Type);
            return;
        }

        if (callables.IsSchemaType(constructor.TypeName))
        {
            AddTypeConstructorError(parsedScriptContext, constructor, $"Schema type ':{constructor.TypeName}' has no constructor", errors);
            return;
        }

        var constructorFields = ReadConstructorFields(typeDefinition.Fields);
        var unlabeledConstructorFieldCount = CountUnlabeledConstructorFields(constructorFields);
        var unlabeledArgumentCount = CountUnlabeledArguments(constructor.Arguments);
        if (unlabeledArgumentCount > unlabeledConstructorFieldCount) AddTypeConstructorError(parsedScriptContext, constructor, $"Custom type constructor ':{constructor.TypeName}' requires labeled field arguments", errors);

        var fieldNames = BuildLabeledConstructorFieldSet(constructorFields);
        var known = new HashSet<string>(StringComparer.Ordinal);
        for (var argumentIndex = 0; argumentIndex < constructor.Arguments.Count; argumentIndex++)
        {
            var argument = constructor.Arguments[argumentIndex];
            if (argument.Label is null) continue;

            if (fieldNames.Contains(argument.Label)) known.Add(argument.Label);
            if (!fieldNames.Contains(argument.Label)) AddTypeConstructorError(parsedScriptContext, constructor, $"Custom type constructor ':{constructor.TypeName}' has unknown constructor field '{argument.Label}'", errors);
            else if (FindField(typeDefinition.Fields, argument.Label) is { } field)
                ValidateHandleView(parsedScriptContext, argument.Expression, field.TypeName, callables, typeDefinitions, declaredTypes, errors);
        }

        // An unlabeled, unknown or repeated label is reported for itself.
        if (typeDefinition.ExternalConstructors is { } constructors && known.Count == constructor.Arguments.Count && !constructors.Any(labels => labels.Count == known.Count && known.IsSupersetOf(labels)))
            AddTypeConstructorError(parsedScriptContext, constructor, MissingConstructorText(constructor, constructors), errors);
    }

    private static string MissingConstructorText(GesTypeConstructorExpressionNode call, IReadOnlyList<IReadOnlyList<string>> constructors)
    {
        if (constructors.Count == 0) return $"External type ':{call.TypeName}' has no constructor.";
        return $"External type ':{call.TypeName}' has no constructor ({string.Join(", ", call.Arguments.Select(static argument => argument.Name))}). It has {string.Join(", ", constructors.Select(static labels => $"({string.Join(", ", labels)})"))}.";
    }

    private static void ValidateBuiltinTypeConstructor(GesParsedScript parsedScriptContext, GesTypeConstructorExpressionNode constructor, GesFindings errors)
    {
        switch (constructor.TypeName)
        {
            case "vector":
            case "point": ValidateVectorConstructor(parsedScriptContext, constructor, ["x", "y", "z"], errors); return;
            default:
                if (constructor.Arguments.Count != 1 || constructor.Arguments[0].Label is not null)
                {
                    AddTypeConstructorError(parsedScriptContext, constructor, $"Type conversion ':{constructor.TypeName}' expects exactly one unlabeled argument", errors);
                }

                return;
        }
    }

    private static void ValidateVectorConstructor(GesParsedScript parsedScriptContext, GesTypeConstructorExpressionNode constructor, IReadOnlyList<string> labels, GesFindings errors)
    {
        foreach (var argument in constructor.Arguments)
        {
            if (argument.Expression is not GesBooleanLiteralExpressionNode) continue;
            AddTypeConstructorError(parsedScriptContext, constructor, $"Type constructor ':{constructor.TypeName}' cannot have a true or false literal as a component.", errors);
            return;
        }

        if (constructor.Arguments.Count == 1 && constructor.Arguments[0].Label is null) return;

        if (constructor.Arguments.Count is 2 &&
            AllArgumentsUnlabeled(constructor.Arguments))
        {
            return;
        }

        var labeledCount = CountLabeledArguments(constructor.Arguments);
        if (labeledCount is not 0 && labeledCount != constructor.Arguments.Count)
        {
            AddTypeConstructorError(parsedScriptContext, constructor, $"Type constructor ':{constructor.TypeName}' cannot mix labeled and unlabeled component arguments", errors);
            return;
        }

        if (labeledCount > 0 || constructor.Arguments.Count == 0)
        {
            ValidateLabeledVectorConstructor(parsedScriptContext, constructor, labels, errors);
            return;
        }

        if (constructor.Arguments.Count is < 1 or > 3) AddTypeConstructorError(parsedScriptContext, constructor, $"Type constructor ':{constructor.TypeName}' expects up to {labels.Count} component arguments", errors);
    }

    private static void ValidateLabeledVectorConstructor(GesParsedScript parsedScriptContext, GesTypeConstructorExpressionNode constructor, IReadOnlyList<string> labels, GesFindings errors)
    {
        var previousIndex = -1;
        for (var argumentIndex = 0; argumentIndex < constructor.Arguments.Count; argumentIndex++)
        {
            var label = constructor.Arguments[argumentIndex].Label;
            var componentIndex = IndexOf(labels, label);
            if (componentIndex < 0)
            {
                AddTypeConstructorError(parsedScriptContext, constructor, $"Type constructor ':{constructor.TypeName}' has unknown component label '{label}'", errors);
                return;
            }

            if (componentIndex <= previousIndex || previousIndex >= 0 && componentIndex != previousIndex + 1)
            {
                AddTypeConstructorError(parsedScriptContext, constructor, $"Type constructor ':{constructor.TypeName}' component labels must follow x, y, z order", errors);
                return;
            }

            previousIndex = componentIndex;
        }
    }

    private static int IndexOf(IReadOnlyList<string> values, string? value)
    {
        for (var index = 0; index < values.Count; index++)
        {
            if (string.Equals(values[index], value, StringComparison.Ordinal)) return index;
        }

        return -1;
    }

    // A store is named by one declared handle type without version, optionally read through one of its projections; the
    // parts of one root need a type with a part (specs/Language.md#stores).
    private static void ValidateStoreName(GesParsedScript parsedScriptContext, GesStoreReadExpressionNode storeRead, ValidationCallables callables, GesFindings errors)
    {
        var handleTypes = callables.HandleTypes;
        var typeName = storeRead.TypeName;
        if (typeName.IndexOf('~') >= 0)
        {
            errors.Add(parsedScriptContext, $"A store is named by its handle type without version, not '{typeName}'.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, storeRead);
            return;
        }

        var (name, _) = GesHandleTypeNames.Split(typeName);
        var projection = GesHandleTypeNames.Projection(typeName);
        if (!handleTypes.TryGetValue(name, out var type))
            UnknownHandleType(parsedScriptContext, name, storeRead, errors);
        else if (projection.Length > 0 && (!type.HasState || type.Root is not null || type.FindProjection(projection) is null))
            errors.Add(parsedScriptContext, $"':{projection}' is no projection of '@{name}'.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidProjection, storeRead);
        else if (projection.Length > 0 && storeRead.Selector is GesStoreSelector.Bytes or GesStoreSelector.EntryBytes)
            errors.Add(parsedScriptContext, $"'{typeName}' reads through a projection; the host keeps bytes only of '@{name}'.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, storeRead);
        else if (storeRead.Root is not null && type.Part is null)
            errors.Add(parsedScriptContext, $"'{typeName}(root)' lists the parts of one root; '{typeName}' has no part.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, storeRead);
        else if (storeRead.Selector is GesStoreSelector.Bytes or GesStoreSelector.EntryBytes && !type.IsInternal)
            errors.Add(parsedScriptContext, $"'{typeName}' is no internal type, so the host keeps no bytes for it.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, storeRead);
        else if (storeRead.Selector is GesStoreSelector.Bytes && storeRead.Root is not null)
            errors.Add(parsedScriptContext, $"'{typeName}(root)[:bytes]' is not available; '{typeName}[:bytes]' reads the bytes of the whole store.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, storeRead);
        else if (!type.HasState && storeRead.Selector is GesStoreSelector.Values or GesStoreSelector.Entries)
            errors.Add(parsedScriptContext, $"'{typeName}' has no state, so its store has no values; declare it with 'of :State' to read them.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, storeRead);
        else if (!type.IsInternal && callables.EnumerableHandleTypes is { } enumerable && !enumerable.Contains(name))
            errors.AddWarning(parsedScriptContext, $"The host does not enumerate '{typeName}', so this store reads as nothing.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateHandleTypeNotEnumerable, storeRead);
    }

    // Each alternative of a handle type or union is a declared `@Name`, and `@Name~` names a type with versions.
    private static void ValidateHandleTypeName(GesParsedScript parsedScriptContext, string typeName, IReadOnlyDictionary<string, GesHandleType> handleTypes, GesFindings errors, GesScriptNode node)
    {
        var alternatives = typeName.Split('|');
        for (var index = 0; index < alternatives.Length; index++)
        {
            var alternative = alternatives[index];
            if (!GesHandleTypeNames.IsHandleType(alternative))
            {
                errors.Add(
                    parsedScriptContext,
                    $"A union is written only of handle types, not '{GesHandleTypeNames.SourceName(alternative)}'.",
                    GesHandleTypeNames.SourceName(alternative),
                    GesDiagnosticSymbolKind.Type,
                    GesDiagnosticCodes.ValidateInvalidHandleUse,
                    node);
                continue;
            }

            var (name, versioned) = GesHandleTypeNames.Split(alternative);
            var projection = GesHandleTypeNames.Projection(alternative);
            if (!handleTypes.TryGetValue(name, out var type))
                UnknownHandleType(parsedScriptContext, name, node, errors);
            else if (versioned && type.Version == GesHandleVersionKind.None)
                errors.Add(parsedScriptContext, $"'@{name}~' needs a handle type with versions.", alternative, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, node);
            else if (projection.Length > 0 && type.Root is not null)
                errors.Add(parsedScriptContext, $"'@{name}' has a root; a projection reads a handle type without one.", alternative, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidProjection, node);
            else if (projection.Length > 0 && !type.HasState)
                errors.Add(parsedScriptContext, $"'@{name}' has no state, which a projection could read.", alternative, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidProjection, node);
            else if (projection.Length > 0 && type.FindProjection(projection) is null)
                errors.Add(parsedScriptContext, $"':{projection}' is no projection of '@{name}', whose state is ':{type.StateName}'.", alternative, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidProjection, node);
            else
            {
                for (var earlier = 0; earlier < index; earlier++)
                {
                    var other = alternatives[earlier];
                    if (GesHandleTypeNames.IsHandleType(other) && GesHandleTypeNames.Split(other).Name == name &&
                        (projection.Length > 0 || GesHandleTypeNames.Projection(other).Length > 0))
                    {
                        errors.Add(parsedScriptContext, $"A union holds '@{name}' with two projections or with and without one.", alternative, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidProjection, node);
                        break;
                    }
                }
            }
        }
    }

    // A member other than the identity of a projected handle must be a field of its projection (specs/Language.md#projections).
    private static void ValidateProjectedMember(GesParsedScript parsedScriptContext, GesMemberAccessExpressionNode memberAccess, string typeName, IReadOnlyDictionary<string, GesHandleType> handleTypes, GesFindings errors)
    {
        foreach (var alternative in typeName.Split('|'))
        {
            var projectionName = GesHandleTypeNames.Projection(alternative);
            if (projectionName.Length == 0 || !handleTypes.TryGetValue(GesHandleTypeNames.Split(alternative).Name, out var type) || type.FindProjection(projectionName) is not { } projection) continue;
            if (!HasSchemaField(projection, memberAccess.Member))
            {
                errors.Add(
                    parsedScriptContext,
                    $"'{memberAccess.Member}' is no field of ':{projectionName}', the view of '{alternative}'.",
                    memberAccess.Member,
                    GesDiagnosticSymbolKind.Type,
                    GesDiagnosticCodes.ValidateInvalidProjection,
                    memberAccess);
                return;
            }
        }
    }

    // `h as :S` on a projected handle reads no more than its view: the state schema or a projection that does not narrow the
    // view is widening; any other target is an ordinary cast.
    private static void ValidateProjectedStateCast(GesParsedScript parsedScriptContext, GesTypeCastExpressionNode cast, string typeName, IReadOnlyDictionary<string, GesHandleType> handleTypes, GesFindings errors)
    {
        // A union reads the view through every alternative that can, so only a cast none of them reads would widen.
        string? widening = null;
        string? wideningView = null;
        foreach (var alternative in typeName.Split('|'))
        {
            if (!handleTypes.TryGetValue(GesHandleTypeNames.Split(alternative).Name, out var type)) continue;
            var target = type.FindProjection(cast.TypeName);
            if (!string.Equals(type.StateName, cast.TypeName, StringComparison.Ordinal) && target is null) continue;
            var projectionName = GesHandleTypeNames.Projection(alternative);
            if (projectionName.Length == 0 || type.FindProjection(projectionName) is not { } view) return;
            if (target is not null && (target == view || target.Declaration.Narrows(view.Declaration))) return;
            widening ??= alternative;
            wideningView ??= projectionName;
        }

        if (widening is not null)
            errors.Add(parsedScriptContext, $"'{widening}' reads only ':{wideningView}', so 'as :{cast.TypeName}' would read more.", cast.TypeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateHandleWidening, cast);
    }

    // A value of a statically projected handle type passes only to a view it narrows to (specs/Language.md#projections).
    private static void ValidateHandleView(
        GesParsedScript parsedScriptContext,
        GesExpressionNode value,
        string? declaredType,
        ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions,
        DeclaredTypes? declaredTypes,
        GesFindings errors)
    {
        if (!GesHandleTypeNames.IsHandleType(declaredType)) return;
        if (ClassifyExpression(value, callables, typeDefinitions, declaredTypes ?? NoDeclaredTypes, new CallableResults()).TypeName is not { } sourceType ||
            !GesHandleTypeNames.IsHandleType(sourceType) || !GesHandleTypeNames.HasProjection(sourceType)) return;
        foreach (var alternative in sourceType.Split('|'))
        {
            var viewName = GesHandleTypeNames.Projection(alternative);
            var name = GesHandleTypeNames.Split(alternative).Name;
            if (viewName.Length == 0 || !callables.HandleTypes.TryGetValue(name, out var type) || type.FindProjection(viewName) is not { } view) continue;
            foreach (var target in declaredType!.Split('|'))
            {
                if (!GesHandleTypeNames.IsHandleType(target) || GesHandleTypeNames.Split(target).Name != name) continue;
                var targetName = GesHandleTypeNames.Projection(target);
                var targetView = targetName.Length == 0 ? null : type.FindProjection(targetName);
                if (targetView is null && targetName.Length > 0) break;
                if (targetView is not null && (targetView == view || targetView.Declaration.Narrows(view.Declaration))) break;
                errors.Add(parsedScriptContext, $"'{alternative}' reads only ':{viewName}', so it cannot pass to '{target}'.", target, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateHandleWidening, value);
                return;
            }
        }
    }

    private static bool HasSchemaField(GesSchema schema, string name)
    {
        foreach (var field in schema.Fields)
            if (string.Equals(field.Name, name, StringComparison.Ordinal)) return true;
        foreach (var field in schema.ComputedFields)
            if (string.Equals(field.Name, name, StringComparison.Ordinal)) return true;
        return false;
    }

    // The watched operand of a deferred send (specs/Language.md#deferred-sends): a store expression of a declared store
    // keeps its forms (`@X`, `@X(root)` for its parts, `@X(key)`); any other operand is checked only where its type is known.
    private static void ValidateWatched(GesParsedScript parsedScriptContext, GesWatchCondition watch, GesExpressionNode watched, ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, GesFindings errors, DeclaredTypes? declaredTypes)
    {
        var outcome = watch >= GesWatchCondition.Success;
        if (watched is GesStoreExpressionNode store)
        {
            // `@X(:P)` watches the store or an entry through a projection; a filtered one fires on membership.
            var projection = GesHandleTypeNames.Projection(store.TypeName);
            if (!outcome && projection.Length > 0 && callables.HandleTypes.TryGetValue(GesHandleTypeNames.Split(store.TypeName).Name, out var viewed) &&
                (!viewed.HasState || viewed.Root is not null || viewed.FindProjection(projection) is null))
            {
                errors.Add(parsedScriptContext, $"':{projection}' is no projection of '@{viewed.Name}'.", store.TypeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidProjection, store);
                return;
            }

            if (!outcome && callables.HandleTypes.TryGetValue(GesHandleTypeNames.Split(store.TypeName).Name, out var type) && MayOwn(type) &&
                (store.Root is null ? store.Part is null : store.Part is null || type.Part is not null))
            {
                if (store.Root is not null) ValidateExpressionReferences(parsedScriptContext, store.Root, callables, typeDefinitions, errors, declaredTypes);
                if (store.Part is not null) ValidateExpressionReferences(parsedScriptContext, store.Part, callables, typeDefinitions, errors, declaredTypes);
                return;
            }

            if (!outcome && callables.IsUnknownHandleType(store.TypeName))
            {
                UnknownHandleType(parsedScriptContext, GesHandleTypeNames.Split(store.TypeName).Name, store, errors);
                return;
            }

            errors.Add(parsedScriptContext, outcome ? $"'on {WatchWord(watch)} of' watches an @Transaction, not '{store.TypeName}'." : $"'{store.TypeName}' is not a store the host may own.",
                store.TypeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidWatch, store);
            return;
        }

        ValidateExpressionReferences(parsedScriptContext, watched, callables, typeDefinitions, errors, declaredTypes);
        var info = ClassifyExpression(watched, callables, typeDefinitions, declaredTypes ?? NoDeclaredTypes, new CallableResults());
        if (info.Kind is StaticExpressionKind.Unknown or StaticExpressionKind.Nothing) return;
        var transaction = info.TypeName == "@" + GesHandleType.TransactionTypeName;
        var handle = info.TypeName is { Length: > 1 } name && name[0] == '@';
        if (outcome ? transaction : handle && !transaction && (!callables.HandleTypes.TryGetValue(GesHandleTypeNames.Split(info.TypeName!).Name, out var watchedType) || MayOwn(watchedType))) return;
        errors.Add(parsedScriptContext, outcome ? $"'on {WatchWord(watch)} of' watches an @Transaction." : handle && !transaction ? $"'{info.TypeName}' is not a store the host may own." : $"'on {WatchWord(watch)} of' watches a handle or a store.",
            info.TypeName ?? info.Kind.ToString(), GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidWatch, watched);
    }

    // The operand of a subscription (specs/Language.md#subscriptions): `@X` of a declared type with state, also through
    // one of its projections, `@X(root)` of such a type with a part, or a handle; any other operand is checked only where its type is
    // known, and an Unknown one compiles.
    private static void ValidateSubscription(GesParsedScript parsedScriptContext, GesExpressionNode target, ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, GesFindings errors, DeclaredTypes? declaredTypes)
    {
        if (target is GesStoreExpressionNode { Part: null } store && (store.Root is null || IsRootSubscription(store, callables.HandleTypes)))
        {
            var name = GesHandleTypeNames.Split(store.TypeName).Name;
            if (!IsLogType(name) && (!callables.HandleTypes.TryGetValue(name, out var stored) || MayOwn(stored)))
            {
                var projection = GesHandleTypeNames.Projection(store.TypeName);
                if (projection.Length > 0 && stored is not null && (stored.Root is not null || stored.FindProjection(projection) is null))
                {
                    errors.Add(parsedScriptContext, $"':{projection}' is no projection of '@{name}'.", store.TypeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidProjection, store);
                    return;
                }

                if (store.Root is not null) ValidateExpressionReferences(parsedScriptContext, store.Root, callables, typeDefinitions, errors, declaredTypes);
                return;
            }

            errors.Add(parsedScriptContext, $"'{store.TypeName}' is not a store that can be subscribed.", store.TypeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidSubscription, store);
            return;
        }

        ValidateExpressionReferences(parsedScriptContext, target, callables, typeDefinitions, errors, declaredTypes);
        var info = ClassifyExpression(target, callables, typeDefinitions, declaredTypes ?? NoDeclaredTypes, new CallableResults());
        if (info.Kind is StaticExpressionKind.Unknown or StaticExpressionKind.Nothing) return;
        if (GesHandleTypeNames.IsHandleType(info.TypeName) && Array.TrueForAll(GesHandleTypeNames.Names(info.TypeName!),
                name => !IsLogType(name) && (!callables.HandleTypes.TryGetValue(name, out var type) || MayOwn(type))))
            return;

        errors.Add(parsedScriptContext, $"'{info.TypeName ?? info.Kind.ToString()}' is not a handle or a store that can be subscribed.", info.TypeName ?? info.Kind.ToString(),
            GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidSubscription, target);
    }

    // `@X(root)` subscribes the parts of one root of a type with a part; of any other type it constructs a handle.
    internal static bool IsRootSubscription(GesStoreExpressionNode store, IReadOnlyDictionary<string, GesHandleType> handleTypes)
        => store is { Root: not null, Part: null } && handleTypes.TryGetValue(GesHandleTypeNames.Split(store.TypeName).Name, out var type) && type.Part is not null;

    private static bool IsLogType(string name)
        => string.Equals(name, GesHandleType.TransactionTypeName, StringComparison.Ordinal) || string.Equals(name, GesHandleType.ConflictTypeName, StringComparison.Ordinal);

    // A watch needs a type with a state (specs/Language.md#deferred-sends): an internal type, or an external type the host
    // owns or serves from a cache that a subscription keeps current.
    private static bool MayOwn(GesHandleType type) => type.IsInternal || type.HasState;

    private static string WatchWord(GesWatchCondition watch) => watch switch
    {
        GesWatchCondition.Change => "change",
        GesWatchCondition.Creation => "creation",
        GesWatchCondition.Removal => "removal",
        GesWatchCondition.Success => "success",
        GesWatchCondition.Failure => "failure",
        GesWatchCondition.Conflict => "conflict",
        _ => "result",
    };

    private static bool IsHandleMetaMember(string member) => member.Length > 1 && member[0] == '@';

    // `h.@version` needs a type with versions, `h.@root` types with one root type and any state member types with state;
    // other alternatives are not declared and already reported.
    private static void ValidateHandleMember(GesParsedScript parsedScriptContext, GesMemberAccessExpressionNode memberAccess, string typeName, IReadOnlyDictionary<string, GesHandleType> handleTypes, GesFindings errors)
    {
        var known = false;
        var versioned = false;
        GesHandleType? stateless = null;
        foreach (var alternative in typeName.Split('|'))
        {
            if (!handleTypes.TryGetValue(GesHandleTypeNames.Split(alternative).Name, out var type)) return;
            known = true;
            versioned |= type.Version != GesHandleVersionKind.None;
            if (!type.HasState) stateless ??= type;
        }

        if (!known) return;
        if (stateless is not null && !IsHandleMetaMember(memberAccess.Member))
            errors.Add(
                parsedScriptContext,
                $"'@{stateless.Name}' has no state, so '{memberAccess.Member}' reads nothing; declare it with 'of :State' to read state.",
                memberAccess.Member,
                GesDiagnosticSymbolKind.Type,
                GesDiagnosticCodes.ValidateInvalidHandleUse,
                memberAccess);
        else if (memberAccess.Member == "@version" && !versioned)
            errors.Add(parsedScriptContext, $"'{typeName}' has no versions.", typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, memberAccess);
        else if (memberAccess.Member == "@root" && typeName.Contains('|') && GesHandleTypeNames.CommonRoot(typeName, handleTypes) is null)
            errors.Add(parsedScriptContext, NoCommonRoot(typeName, handleTypes), typeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidHandleUse, memberAccess);
    }

    // The first declared alternative of a handle type or union without state, whose members other than the identity read nothing.
    private static GesHandleType? StatelessAlternative(string typeName, IReadOnlyDictionary<string, GesHandleType> handleTypes)
    {
        foreach (var alternative in typeName.Split('|'))
            if (handleTypes.TryGetValue(GesHandleTypeNames.Split(alternative).Name, out var type) && !type.HasState) return type;
        return null;
    }

    // Names the two alternatives whose roots differ, or the first one without a root.
    private static string NoCommonRoot(string typeName, IReadOnlyDictionary<string, GesHandleType> handleTypes)
    {
        (string Name, GesHandleType Root)? first = null;
        foreach (var alternative in typeName.Split('|'))
        {
            var name = GesHandleTypeNames.Split(alternative).Name;
            if (handleTypes[name].Root is not { } root) return $"'@{name}' has no root, so '{typeName}' has no common root type.";
            if (first is null) first = (name, root);
            else if (!string.Equals(first.Value.Root.Name, root.Name, StringComparison.Ordinal))
                return $"The root of '@{first.Value.Name}' is '@{first.Value.Root.Name}' and the root of '@{name}' is '@{root.Name}', so '{typeName}' has no common root type.";
        }

        return $"The alternatives of '{typeName}' have no common root type.";
    }

    // `:HandlerSet(...)` takes unlabeled Handlers; a message literal or a repeated handler literal is an error here, while
    // other values that are no distinct Handlers make the set nothing at run time.
    private static void ValidateHandlerSetConstructor(GesParsedScript parsedScriptContext, GesTypeConstructorExpressionNode constructor, GesFindings errors)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var argument in constructor.Arguments)
        {
            if (argument.Label is not null)
            {
                AddTypeConstructorError(parsedScriptContext, constructor, "A handler set takes unlabeled Handlers such as ':HandlerSet(Stop(), Go(x))'.", errors);
                return;
            }

            switch (argument.Expression)
            {
                case GesMessageLiteralExpressionNode message:
                    AddTypeConstructorError(parsedScriptContext, constructor, $"A handler set holds Handlers, not the Message '{message.Message}(...)'; write its labels without values.", errors);
                    return;
                case GesHandlerLiteralExpressionNode handler when !seen.Add(GesMessageSignature.CreateSignatureId(handler.Message, handler.SignatureLabels)):
                    AddTypeConstructorError(parsedScriptContext, constructor, $"A handler set holds each signature once, but '{GesMessageSignature.CreateSignatureId(handler.Message, handler.SignatureLabels)}' repeats.", errors);
                    return;
            }
        }
    }

    // The date and time forms: their argument shape, and constant arguments that make no value (specs/Semantics/Time.md#binding-errors).
    private static void ValidateTemporalConstructor(GesParsedScript parsedScriptContext, GesTypeConstructorExpressionNode constructor, GesBytecodeTypeKind kind, GesFindings errors)
    {
        var labels = new string[constructor.Arguments.Count];
        for (var i = 0; i < labels.Length; i++) labels[i] = constructor.Arguments[i].Name;
        var typeName = GesValue.TemporalTypeName(kind);
        if (GesDataConstruction.Positions(constructor.TypeName, labels) is null)
        {
            AddTypeConstructorError(parsedScriptContext, constructor, $"Invalid ':{typeName}' arguments; see the forms of specs/Semantics/Time.md#constructors.", errors);
            return;
        }

        foreach (var argument in constructor.Arguments)
            if (argument.Label == "offset" && GesAstOptimizer.EvaluateConstantValue(argument.Expression) is { } offset && GesTemporalOperations.Offset(in offset) is null)
            {
                AddTypeConstructorError(parsedScriptContext, constructor, "An offset is 'Z', '+hh:mm', '-hhmm' or '+hh' Text, an exact Duration or a seconds Quantity of whole minutes under 24 hours.", errors);
                return;
            }

        if (ConstantTemporal(constructor) is { IsNothing: true })
            AddTypeConstructorError(parsedScriptContext, constructor, $"The constant arguments make no ':{typeName}' value.", errors);
    }

    // The value of a date or time constructor or cast whose arguments are all constants; null when one is not.
    private static GesValue? ConstantTemporal(GesExpressionNode expression)
    {
        switch (expression)
        {
            case GesTypeCastExpressionNode cast when GesDataConstruction.TemporalKind(cast.TypeName) is { } castKind:
                return ConstantOperand(cast.Value) is { } source ? GesTemporalOperations.Cast(in source, castKind) : null;
            case GesTypeConstructorExpressionNode constructor when GesDataConstruction.TemporalKind(constructor.TypeName) is not null:
            {
                var labels = new string[constructor.Arguments.Count];
                var values = new GesValue[labels.Length];
                for (var i = 0; i < labels.Length; i++)
                {
                    labels[i] = constructor.Arguments[i].Name;
                    if (ConstantOperand(constructor.Arguments[i].Expression) is not { } value) return null;
                    values[i] = value;
                }

                return GesDataConstruction.Create(constructor.TypeName, labels, values, null, null);
            }
            default:
                return null;
        }
    }

    private static GesValue? ConstantOperand(GesExpressionNode expression) => GesAstOptimizer.EvaluateConstantValue(expression) ?? ConstantTemporal(expression);

    private static readonly Dictionary<string, GesHandleType> NoHandleTypes = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, GesTypeDefinitionNode> NoRecordDefinitions = new(StringComparer.Ordinal);

    // The details of a failure are a Map or a Record; an expression known to be anything else is an error, a value that turns
    // out to be something else at run time is left out (specs/Language.md#failures).
    private static void ValidateFailureDetails(GesParsedScript parsedScriptContext, GesExpressionNode details, ValidationCallables callables,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions, GesFindings errors, DeclaredTypes? declaredTypes)
    {
        if (details is GesFailExpressionNode) return;
        var info = ClassifyExpression(details, callables, typeDefinitions, declaredTypes ?? NoDeclaredTypes, new CallableResults());
        var known = details is GesListLiteralExpressionNode || info.Kind is StaticExpressionKind.Boolean or StaticExpressionKind.Nothing ||
                    info.TypeName is { } type && type.IndexOf('|') < 0 &&
                    (type is "integer" or "float" || type[0] == '@' || type is not ("map" or "record") && IsBuiltinConstructorType(type));
        if (known)
            errors.Add(parsedScriptContext, "The details of a failure are a Map or a Record.", "failure", GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTypeConstructor, details);
    }

    private static bool IsBuiltinConstructorType(string typeName)
        => typeName is "nothing" or "tag" or "text" or "percentage" or
            "vector" or "point" or "boolean" or "number" or "numeric" or "series" or
            "list" or "range" or "message" or "handler" or "handlerSet" or "type" or "map" or "dice" or "bytes" ||
            GesDataConstruction.TemporalKind(typeName) is not null ||
            GesQuantityUnits.ParseQuantityTypeName(typeName) is not null;

    private static bool IsKnownType(string typeName, IReadOnlyDictionary<string, GesTypeDefinitionNode> typeDefinitions)
        => IsBuiltinConstructorType(typeName) || typeName is "record" or "numeric:integer" or "numeric:fractional" || typeDefinitions.ContainsKey(typeName);

    private static void ValidateTagLiteral(GesParsedScript parsedScriptContext, GesExpressionNode tag, GesFindings errors, DeclaredTypes? declaredTypes)
    {
        if (tag is GesListLiteralExpressionNode list)
            foreach (var item in list.Items) ValidateTagLiteral(parsedScriptContext, item, errors, declaredTypes);
        else if (tag is GesNothingLiteralExpressionNode || tag is GesConstantReferenceExpressionNode constant && declaredTypes is not null && declaredTypes.TryGetValue("$" + constant.Name, out var type) && type == "nothing")
            errors.Add(parsedScriptContext, "The value nothing is no tag.", "nothing", GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTag, tag);
    }

    private static void AddTypeConstructorError(GesParsedScript parsedScriptContext, GesTypeConstructorExpressionNode constructor, string message, GesFindings errors)
        => errors.Add(parsedScriptContext, message, constructor.TypeName, GesDiagnosticSymbolKind.Type, GesDiagnosticCodes.ValidateInvalidTypeConstructor, constructor);

}
