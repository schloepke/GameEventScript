// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Syntax;

// Abstract nodes for the syntax tree

internal abstract record GesStatementNode : GesScriptNode;

internal abstract record GesExpressionNode : GesScriptNode;

// A statement that does not parse, in a source whose other parts are still validated. It may do anything.
internal sealed record GesErrorStatementNode : GesStatementNode;

internal abstract record GesCollectionSelectorNode : GesScriptNode
{
    // Single bindings use the selector identifier; only multiple bindings need storage.
    public IReadOnlyList<string> BindingNames { get; init; } = [];
}

internal abstract record GesObjectMatchValueNode : GesScriptNode;

internal abstract record GesDicePatternNode : GesScriptNode;

internal abstract record GesIterationSourceNode : GesScriptNode;

internal abstract record GesScriptNode
{
    // Binding assigns the range before attaching a fresh node to its parent.
    // Subsequent compiler passes retain copy-on-rewrite semantics.
    public GesSourceLocation? SourceRange { get; set; }
}

// Root node of the syntax tree

internal sealed record GesParsedScript(
    string ModuleName,
    string SourceName,
    IReadOnlyList<GesConstantDefinitionNode> ConstantDefinitions,
    IReadOnlyList<GesTypeDefinitionNode> TypeDefinitions,
    IReadOnlyList<GesPredicateDefinitionNode> PredicateDefinitions,
    IReadOnlyList<GesFunctionDefinitionNode> FunctionDefinitions,
    IReadOnlyList<GesEventHandlerNode> Handlers) : GesScriptNode
{
    // The internal handle types the script declares (`handle @X of :R …`), in source order.
    public IReadOnlyList<GesHandleDefinitionNode> HandleDefinitions { get; init; } = [];
}

// Type/Predicate/Function/Handler nodes

internal sealed record GesConstantDefinitionNode(string Name, GesExpressionNode Value) : GesScriptNode;

internal sealed record GesParameterNode(string? ExternalLabel, string LocalName, string? DeclaredType = null, bool Resolved = false) : GesScriptNode
{
    public string SignatureLabel => ExternalLabel ?? GesMessageSignature.UnlabeledParameterName;
}

internal sealed record GesArgumentNode(string? Label, GesExpressionNode Expression) : GesScriptNode
{
    public string Name => Label ?? GesMessageSignature.UnlabeledParameterName;
}

internal sealed record GesArgumentListNode(IReadOnlyList<GesArgumentNode> Arguments) : GesScriptNode
{
    public static readonly GesArgumentListNode Empty = new([]);

    public int Count => Arguments.Count;

    public IReadOnlyList<GesExpressionNode> Expressions { get; } = GesSyntaxTreeNodeLists.ToExpressions(Arguments);
}

internal static class GesSyntaxTreeNodeLists
{
    public static IReadOnlyList<string> ToParameterNames(IReadOnlyList<GesParameterNode> parameters)
    {
        if (parameters.Count == 0) return [];

        var names = new string[parameters.Count];
        for (var index = 0; index < names.Length; index++) names[index] = parameters[index].LocalName;

        return names;
    }

    public static IReadOnlyList<ushort>? ToResolvedPositions(IReadOnlyList<GesParameterNode> parameters)
    {
        List<ushort>? positions = null;
        for (var index = 0; index < parameters.Count; index++)
        {
            if (parameters[index].Resolved) (positions ??= []).Add((ushort)index);
        }

        return positions;
    }

    public static IReadOnlyList<string> ToSignatureLabels(IReadOnlyList<GesParameterNode> parameters)
    {
        if (parameters.Count == 0) return [];

        var labels = new string[parameters.Count];
        for (var index = 0; index < labels.Length; index++) labels[index] = parameters[index].SignatureLabel;

        return labels;
    }

    public static IReadOnlyList<GesExpressionNode> ToExpressions(IReadOnlyList<GesArgumentNode> arguments)
    {
        if (arguments.Count == 0) return [];

        var expressions = new GesExpressionNode[arguments.Count];
        for (var index = 0; index < expressions.Length; index++) expressions[index] = arguments[index].Expression;

        return expressions;
    }
}

internal enum GesEventHandlerDispatchKind
{
    ExactSignature,
    MessageName,
    // `on changeRequest(request) for @Type`: Message is the handle type name with `@` (specs/Language.md#change-requests).
    ChangeRequest
}

internal sealed record GesEventHandlerNode(
    string Message,
    GesEventHandlerDispatchKind DispatchKind,
    IReadOnlyList<GesParameterNode> ParameterList,
    IReadOnlyList<GesStatementNode> Statements,
    IReadOnlyList<string>? RequiredTags = null,
    IReadOnlyList<string>? ExcludedTags = null,
    IReadOnlyList<IReadOnlyList<string>>? RequiredTagAlternatives = null) : GesScriptNode
{
    public IReadOnlyList<string> Parameters { get; } = GesSyntaxTreeNodeLists.ToParameterNames(ParameterList);

    public IReadOnlyList<string> SignatureLabels { get; } = GesSyntaxTreeNodeLists.ToSignatureLabels(ParameterList);

    public IReadOnlyList<string> MatchingTags { get; } = RequiredTags ?? [];

    public IReadOnlyList<string> WithoutTags { get; } = ExcludedTags ?? [];

    // The `|` groups of the matching filters, each of at least two tags; empty without any.
    public IReadOnlyList<IReadOnlyList<string>> MatchingAlternatives { get; } = RequiredTagAlternatives ?? [];

    // The ascending positions of the parameters marked `resolved`; null without any.
    public IReadOnlyList<ushort>? ResolvedArguments { get; } = GesSyntaxTreeNodeLists.ToResolvedPositions(ParameterList);
}

internal sealed record GesTypeDefinitionNode(string Name, IReadOnlyList<GesTypeFieldDefinitionNode> Fields) : GesScriptNode
{
    // The labels of each constructor of the external type this node describes to the validator, null for a record or a schema type.
    public IReadOnlyList<IReadOnlyList<string>>? ExternalConstructors { get; init; }
}

internal sealed record GesTypeFieldDefinitionNode(string Name, string TypeName, GesExpressionNode? MinimumExpression, GesExpressionNode? MaximumExpression, GesExpressionNode? ComputedExpression, string? ConstructorLabel,
    GesExpressionNode? DefaultExpression = null, string? ElementTypeName = null, long ListBound = 0, bool ListExact = false) : GesScriptNode
{
    public bool IsConstructorParameter => ConstructorLabel is not null;

    // Whether the field is a `:List(T)`, whose elements are cast to T and which `max n` or `exactly n` bounds.
    public bool IsTypedList => ElementTypeName is not null;
}
// `handle @X of :R with id <key>` or `handle @X of :R keyed by @Root [with part <key>]`: an internal handle type owned by the script.
internal sealed record GesHandleDefinitionNode(string Name, string RecordTypeName, string? RootName, GesHandleKeyNode? Key) : GesScriptNode;

// A handle key: `:Text max n` or `:Number integer between a and b`.
internal sealed record GesHandleKeyNode(bool IsText, long Minimum, long Maximum, long MaximumLength) : GesScriptNode;

// The body of a predicate or function; `be expression` is the one statement `return expression`.
internal sealed record GesPredicateDefinitionNode(string Name, IReadOnlyList<GesParameterNode> ParameterList, IReadOnlyList<GesStatementNode> Statements) : GesScriptNode
{
    public IReadOnlyList<string> Parameters { get; } = GesSyntaxTreeNodeLists.ToParameterNames(ParameterList);
}

// Exported marks `export function`, which only the application calls.
internal sealed record GesFunctionDefinitionNode(string Name, IReadOnlyList<GesParameterNode> ParameterList, IReadOnlyList<GesStatementNode> Statements, bool Exported = false) : GesScriptNode
{
    public IReadOnlyList<string> Parameters { get; } = GesSyntaxTreeNodeLists.ToParameterNames(ParameterList);
}

// Statement nodes

internal enum GesPublishStatementKind
{
    Emit,
    Publish
}

// The condition of a deferred send: a change, the creation or removal of what is watched, or an outcome of a transaction, Result for any.
internal enum GesWatchKind
{
    Change,
    Creation,
    Removal,
    Success,
    Failure,
    Conflict,
    Result
}

internal enum GesSeriesKind
{
    Fibonacci,
    Factorial
}

// A deferred send has a Watch condition on Watched; BoundIndex is the message argument the watched entry fills in, or -1.
internal sealed record GesSendExpressionNode(GesPublishStatementKind Kind, GesExpressionNode Message, IReadOnlyList<GesExpressionNode> Tags, GesExpressionNode? Delay, GesExpressionNode? Name = null, bool Repeat = false,
    GesWatchKind? Watch = null, GesExpressionNode? Watched = null, int BoundIndex = -1) : GesExpressionNode;
// Mode 0 cancels the timer named by Name, 1 every named timer and 2 every delayed send of the sending instance.
internal sealed record GesCancelExpressionNode(int Mode, GesExpressionNode? Name) : GesExpressionNode;
// `subscribe` or `unsubscribe` of a store, a root's parts or an entry; it yields whether the host holds the subscription.
internal sealed record GesSubscribeExpressionNode(bool Unsubscribe, GesExpressionNode Target) : GesExpressionNode;
internal sealed record GesPublishStatementNode(GesPublishStatementKind Kind, GesExpressionNode MessageExpression, IReadOnlyList<GesExpressionNode> TagExpressions) : GesStatementNode;
internal sealed record GesLetStatementNode(string Identifier, GesExpressionNode Expression) : GesStatementNode
{
    // Starts the name of a value that the source does not name, which is no debug symbol.
    public const string HiddenPrefix = " try ";
}
internal sealed record GesStatementBodyNode(bool IsBlock, IReadOnlyList<GesStatementNode> Statements) : GesScriptNode;
internal sealed record GesIfConditionNode(GesExpressionNode Expression, string? Binding = null) : GesScriptNode;
internal sealed record GesIfStatementNode(IReadOnlyList<GesIfConditionNode> Conditions, GesStatementBodyNode ThenBody, GesStatementBodyNode? ElseBody) : GesStatementNode;
internal sealed record GesForStatementNode(string Identifier, GesIterationSourceNode Source, GesStatementBodyNode Body) : GesStatementNode
{
    public IReadOnlyList<string> BindingNames { get; init; } = [];
}
internal sealed record GesSeededRandomStatementNode(GesExpressionNode SeedExpression, GesStatementBodyNode Body) : GesStatementNode;
internal sealed record GesExpressionStatementNode(GesExpressionNode Expression) : GesStatementNode;

// `return expression`, or `return` for nothing, which ends a function or predicate with its result (specs/Language.md#return).
internal sealed record GesReturnStatementNode(GesExpressionNode? Expression) : GesStatementNode;

// `fail tag [with details]`, which ends the function or predicate with a failure (specs/Language.md#fail).
internal sealed record GesFailExpressionNode(GesExpressionNode Tag, GesExpressionNode? Details) : GesExpressionNode;

// `accept`, `reject` or `reject #detail` in a change request handler, which ends the handler with its decision.
internal sealed record GesDecisionStatementNode(bool Accept, string? Detail) : GesStatementNode;

// One step of a refusal's place: a field of the state and, with an index expression, one element of its List.
internal readonly record struct GesRefusalStep(string Name, GesExpressionNode? Index);

// `refuse <entry> [at <place>] [with #detail]` in a change request handler (specs/Language.md#refusing-at-places), which
// collects one issue; Place is null for the whole entry.
internal sealed record GesRefusalStatementNode(GesExpressionNode Entry, IReadOnlyList<GesRefusalStep>? Place, string? Detail) : GesStatementNode;

// `transaction [overwrite] { … }`, or `let Binding be transaction …`: the verbs of one atomic store change (specs/Language.md#transactions).
internal sealed record GesTransactionStatementNode(bool Overwrite, GesExpressionNode? Key, IReadOnlyList<GesStatementNode> Statements, string? Binding) : GesStatementNode;

internal enum GesVerbKind
{
    Set,
    Add,
    Subtract,
    Scale,
    Raise,
    Lower,
    Append,
    RemoveFirst,
    Remove,
}

// One store verb inside a transaction block. Path names a field of a store entry, optionally one list element; `remove` names
// an entry, the parts of a root entry or a whole store. Value is absent for `remove` and `remove first`.
internal sealed record GesVerbStatementNode(GesVerbKind Verb, GesExpressionNode Path, GesExpressionNode? Value) : GesStatementNode;

// Expression nodes

internal enum GesUnaryOperator
{
    Parse,
    ParseStrict,
    Negate,
    Not,
    HasValue,
    Empty,
    Chance,
    Keys,
    Values,
    Entries,
    Abs,
    NaturalLog,
    Exp,
    Floor,
    Ceil,
    Truncate,
    RoundHalfEven,
    RoundHalfUp,
    RoundHalfDown,
    DegreeToRadians,
    DegreeFromRadians,
    WrapDegree,
    Sin,
    Cos,
    Tan,
    Asin,
    Acos,
    Atan,
    TypeOf,
    IsFailure,
    FailureOf,
    FailureDetailsOf
}

internal enum GesIntrinsicFunction
{
    Atan2,
    Hypot,
    Distance,
    DistanceSquared,
    LengthSquared,
    Normalize,
    Dot,
    Cross,
    AngleBetween
}

internal enum GesBinaryOperator
{
    Or,
    Xor,
    And,
    Implies,
    Equal,
    NotEqual,
    Less,
    Greater,
    LessOrEqual,
    GreaterOrEqual,
    Add,
    Subtract,
    Multiply,
    Divide,
    IntegerDivide,
    Modulo,
    Remainder,
    Power,
    Default,
    Contains,
    ContainsValue,
    StartsWith,
    EndsWith,
    Union,
    Intersect,
    Zip
}

internal static class GesOperatorText
{
    public static string ToSourceText(this GesUnaryOperator op)
        => op switch
        {
            GesUnaryOperator.Parse => "parse",
            GesUnaryOperator.ParseStrict => "parse strict",
            GesUnaryOperator.Negate => "-",
            GesUnaryOperator.Not => "!",
            GesUnaryOperator.HasValue => "has value",
            GesUnaryOperator.Empty => "empty",
            GesUnaryOperator.Chance => "chance",
            GesUnaryOperator.Keys => "keys",
            GesUnaryOperator.Values => "values",
            GesUnaryOperator.Entries => "entries",
            GesUnaryOperator.Abs => "abs",
            GesUnaryOperator.NaturalLog => "ln",
            GesUnaryOperator.Exp => "exp",
            GesUnaryOperator.Floor => "floor",
            GesUnaryOperator.Ceil => "ceil",
            GesUnaryOperator.Truncate => "truncate",
            GesUnaryOperator.RoundHalfEven => "round half even",
            GesUnaryOperator.RoundHalfUp => "round half up",
            GesUnaryOperator.RoundHalfDown => "round half down",
            GesUnaryOperator.DegreeToRadians => "rad",
            GesUnaryOperator.DegreeFromRadians => "deg",
            GesUnaryOperator.WrapDegree => "wrap degree",
            GesUnaryOperator.Sin => "sin",
            GesUnaryOperator.Cos => "cos",
            GesUnaryOperator.Tan => "tan",
            GesUnaryOperator.Asin => "asin",
            GesUnaryOperator.Acos => "acos",
            GesUnaryOperator.Atan => "atan",
            GesUnaryOperator.TypeOf => "type of",
            GesUnaryOperator.IsFailure => "is failure",
            GesUnaryOperator.FailureOf => "failure of",
            GesUnaryOperator.FailureDetailsOf => "failure details of",
            _ => op.ToString()
        };

    public static string ToSourceText(this GesIntrinsicFunction function)
        => function switch
        {
            GesIntrinsicFunction.Atan2 => "atan2",
            GesIntrinsicFunction.Hypot => "hypot",
            GesIntrinsicFunction.Distance => "distance",
            GesIntrinsicFunction.DistanceSquared => "distance squared",
            GesIntrinsicFunction.LengthSquared => "length squared",
            GesIntrinsicFunction.Normalize => "normalize",
            GesIntrinsicFunction.Dot => "dot",
            GesIntrinsicFunction.Cross => "cross",
            GesIntrinsicFunction.AngleBetween => "angle between",
            _ => function.ToString()
        };

    public static string ToSourceText(this GesBinaryOperator op)
        => op switch
        {
            GesBinaryOperator.Or => "or",
            GesBinaryOperator.Xor => "xor",
            GesBinaryOperator.And => "and",
            GesBinaryOperator.Implies => "->",
            GesBinaryOperator.Equal => "=",
            GesBinaryOperator.NotEqual => "<>",
            GesBinaryOperator.Less => "<",
            GesBinaryOperator.Greater => ">",
            GesBinaryOperator.LessOrEqual => "<=",
            GesBinaryOperator.GreaterOrEqual => ">=",
            GesBinaryOperator.Add => "+",
            GesBinaryOperator.Subtract => "-",
            GesBinaryOperator.Multiply => "*",
            GesBinaryOperator.Divide => "/",
            GesBinaryOperator.IntegerDivide => "div",
            GesBinaryOperator.Modulo => "mod",
            GesBinaryOperator.Remainder => "rem",
            GesBinaryOperator.Power => "^",
            GesBinaryOperator.Default => "default",
            GesBinaryOperator.Contains => "in",
            GesBinaryOperator.ContainsValue => "in values of",
            GesBinaryOperator.StartsWith => "starts with",
            GesBinaryOperator.EndsWith => "ends with",
            GesBinaryOperator.Union => "|",
            GesBinaryOperator.Intersect => "&",
            GesBinaryOperator.Zip => "zip",
            _ => op.ToString()
        };
}

internal sealed record GesIdentifierExpressionNode(string Name) : GesExpressionNode;
internal sealed record GesTagLiteralExpressionNode(string Name) : GesExpressionNode;
internal sealed record GesConstantReferenceExpressionNode(string Name) : GesExpressionNode;
internal sealed record GesHandlerLiteralExpressionNode(string Message, IReadOnlyList<GesParameterNode> ParameterList) : GesExpressionNode
{
    public IReadOnlyList<string> Parameters { get; } = GesSyntaxTreeNodeLists.ToParameterNames(ParameterList);

    public IReadOnlyList<string> SignatureLabels { get; } = GesSyntaxTreeNodeLists.ToSignatureLabels(ParameterList);
}

internal sealed record GesMessageLiteralExpressionNode(string Message, GesArgumentListNode ArgumentList) : GesExpressionNode
{
    public IReadOnlyList<GesArgumentNode> Arguments => ArgumentList.Arguments;
}

internal sealed record GesCallExpressionNode(string Name, GesArgumentListNode ArgumentList) : GesExpressionNode
{
    public IReadOnlyList<GesExpressionNode> Arguments => ArgumentList.Expressions;
}

internal sealed record GesExtensionCallExpressionNode(string ExtensionName, string FunctionName, GesArgumentListNode ArgumentList) : GesExpressionNode
{
    public IReadOnlyList<GesArgumentNode> Arguments => ArgumentList.Arguments;
}

internal sealed record GesTypeConstructorExpressionNode(string TypeName, GesArgumentListNode ArgumentList) : GesExpressionNode
{
    public IReadOnlyList<GesArgumentNode> Arguments => ArgumentList.Arguments;
}

internal sealed record GesBooleanLiteralExpressionNode(bool Value) : GesExpressionNode;
internal sealed record GesNothingLiteralExpressionNode : GesExpressionNode;
internal sealed record GesIntegerLiteralExpressionNode(long Value, bool HasDecimalPoint = false) : GesExpressionNode;
internal sealed record GesFloatLiteralExpressionNode(double Value) : GesExpressionNode;
internal sealed record GesPercentageLiteralExpressionNode(double RatioValue) : GesExpressionNode;
internal sealed record GesUnitIntegerLiteralExpressionNode(long Value, string UnitName, bool HasDecimalPoint = false) : GesExpressionNode;
internal sealed record GesUnitFloatLiteralExpressionNode(double Value, string UnitName) : GesExpressionNode;
internal sealed record GesTextLiteralExpressionNode(string Value) : GesExpressionNode;
internal sealed record GesListLiteralExpressionNode(IReadOnlyList<GesExpressionNode> Items) : GesExpressionNode;
internal sealed record GesMapLiteralExpressionNode(IReadOnlyList<GesMapEntryNode> Entries) : GesExpressionNode;
internal sealed record GesMapEntryNode(string Key, GesExpressionNode Value) : GesScriptNode;
internal sealed record GesUnaryExpressionNode(GesUnaryOperator Operator, GesExpressionNode Operand) : GesExpressionNode;
internal sealed record GesIntrinsicCallExpressionNode(GesIntrinsicFunction Function, IReadOnlyList<GesExpressionNode> Arguments) : GesExpressionNode;
internal sealed record GesVariadicTaggedExpressionNode(string Operator, IReadOnlyList<GesExpressionNode> Arguments) : GesExpressionNode;
internal sealed record GesBetweenExpressionNode(GesExpressionNode Value, GesExpressionNode Minimum, GesExpressionNode Maximum) : GesExpressionNode;

internal sealed record GesClampExpressionNode(GesExpressionNode Value, GesExpressionNode Minimum, GesExpressionNode Maximum) : GesExpressionNode;
internal sealed record GesRangeExpressionNode(GesExpressionNode FromExpression, GesExpressionNode ToExpression, GesExpressionNode? StepExpression) : GesExpressionNode;
internal sealed record GesRandomExpressionNode(GesExpressionNode FromExpression, GesExpressionNode ToExpression) : GesExpressionNode;
internal sealed record GesSeededRandomExpressionNode(GesExpressionNode SeedExpression, GesExpressionNode BodyExpression) : GesExpressionNode;
internal sealed record GesDiceExpressionNode(int DiceCount, int SideCount) : GesExpressionNode;
internal sealed record GesSeriesExpressionNode(GesSeriesKind Series) : GesExpressionNode;
internal sealed record GesGeneratedCollectionExpressionNode(string CollectionType, string Identifier, GesIterationSourceNode Source, GesExpressionNode? Predicate, GesExpressionNode Projection) : GesExpressionNode;
internal sealed record GesGuardedChoiceExpressionNode(IReadOnlyList<GesGuardedChoiceBranchNode> Branches, GesExpressionNode OtherwiseExpression) : GesExpressionNode;
internal sealed record GesGuardedChoiceBranchNode(GesExpressionNode ValueExpression, GesExpressionNode ConditionExpression) : GesScriptNode;
internal sealed record GesBinaryExpressionNode(GesExpressionNode Left, GesBinaryOperator Operator, GesExpressionNode Right) : GesExpressionNode;
internal sealed record GesPredicateCallExpressionNode(GesExpressionNode? Value, string PredicateName) : GesExpressionNode;
internal sealed record GesExtensionPredicateExpressionNode(GesExpressionNode Value, string ExtensionName, string FunctionName) : GesExpressionNode;
internal sealed record GesTypeCheckExpressionNode(GesExpressionNode Value, string TypeName) : GesExpressionNode;
// `:Type(reference)`: TypeName is the bound type name, such as `quantity:m/s`, `number`, `@Unit` or `Unit`.
internal sealed record GesTypeValueExpressionNode(string TypeName) : GesExpressionNode;
// `x is Hit(target, _)`: true for a Message or Handler of exactly this signature; Labels holds `_` for an unlabeled position.
internal sealed record GesSignatureCheckExpressionNode(GesExpressionNode Value, string Message, IReadOnlyList<string> Labels) : GesExpressionNode
{
    // The whole test, where a finding about the message it tells of stands. The node itself ranges over its value, as the source map holds it.
    internal GesSourceLocation? Place { get; init; }
}

internal sealed record GesNothingCheckExpressionNode(GesExpressionNode Value) : GesExpressionNode;
internal sealed record GesTypeCastExpressionNode(GesExpressionNode Value, string TypeName) : GesExpressionNode;
internal sealed record GesDiceCountPatternNode(int Count, GesExpressionNode? Face) : GesDicePatternNode;
internal sealed record GesMemberAccessExpressionNode(GesExpressionNode Target, string Member) : GesExpressionNode;
internal sealed record GesCombinedCollectionExpressionNode(string Operation, IReadOnlyList<GesExpressionNode> Sources) : GesExpressionNode;
internal sealed record GesForeachSelectorNode(string Identifier, GesExpressionNode Expression) : GesCollectionSelectorNode;

// `@X` and `@X(root)` before their selector; only a store read may hold one (specs/Language.md#stores). The type name
// keeps its `@`.
internal sealed record GesStoreExpressionNode(string TypeName, GesExpressionNode? Root, GesExpressionNode? Part = null) : GesExpressionNode;

internal enum GesStoreSelector
{
    Count,
    Keys,
    Values,
    Entries,
    Bytes,
    EntryBytes,
}

// `@X[:count]`, `@X[:keys]`, `@X[:values]` and `@X[:entries]`, with a root the same of that root's parts; `@X[:bytes]` and
// `@X[:entryBytes]` of an internal type.
internal sealed record GesStoreReadExpressionNode(string TypeName, GesExpressionNode? Root, GesStoreSelector Selector) : GesExpressionNode;

internal sealed record GesCollectionAccessExpressionNode(GesExpressionNode Target, GesCollectionSelectorNode Selector) : GesExpressionNode;

// Collection selector nodes

internal sealed record GesExpressionSelectorNode(GesExpressionNode Expression) : GesCollectionSelectorNode;
internal sealed record GesPatternSelectorNode(GesDicePatternNode Pattern) : GesCollectionSelectorNode;
internal sealed record GesObjectMatchSelectorNode(GesObjectMatchPatternNode Pattern) : GesCollectionSelectorNode;
internal sealed record GesTakePatternSelectorNode(GesDicePatternNode Pattern) : GesCollectionSelectorNode;
internal sealed record GesSequenceSliceSelectorNode(string Operation, string Scope, int Count) : GesCollectionSelectorNode;
internal sealed record GesSeriesTermSelectorNode(GesExpressionNode IndexExpression) : GesCollectionSelectorNode;
internal sealed record GesPredicateSelectorNode(string Operator, string Identifier, GesExpressionNode Predicate) : GesCollectionSelectorNode;
internal sealed record GesCountSelectorNode(string Identifier, GesExpressionNode Predicate) : GesCollectionSelectorNode;
internal sealed record GesChooseSelectorNode(int Count, bool AtRandom, string? Identifier, GesExpressionNode? Predicate, string? WeightIdentifier, GesExpressionNode? WeightExpression) : GesCollectionSelectorNode
{
    public IReadOnlyList<string> WeightBindingNames { get; init; } = [];
}
internal sealed record GesDrawSelectorNode(int Count) : GesCollectionSelectorNode;
internal sealed record GesShuffleSelectorNode : GesCollectionSelectorNode;
internal sealed record GesReverseSelectorNode : GesCollectionSelectorNode;
internal sealed record GesEdgeSelectorNode(string Mode, string? Identifier, GesExpressionNode? Predicate) : GesCollectionSelectorNode;
internal sealed record GesFilterSelectorNode(string Identifier, GesExpressionNode Predicate) : GesCollectionSelectorNode;
internal sealed record GesSumSelectorNode(string Identifier, GesExpressionNode Projection) : GesCollectionSelectorNode;
internal sealed record GesAverageSelectorNode(string Identifier, GesExpressionNode Projection) : GesCollectionSelectorNode;
internal sealed record GesFoldSelectorNode(string Accumulator, string Identifier, GesExpressionNode? Seed, GesExpressionNode Projection) : GesCollectionSelectorNode;
internal sealed record GesSelectSelectorNode(string Identifier, GesExpressionNode Projection) : GesCollectionSelectorNode;
internal sealed record GesMapSelectorNode(string Identifier, GesExpressionNode KeyProjection, GesExpressionNode? ValueProjection) : GesCollectionSelectorNode;
internal sealed record GesMinSelectorNode(string Identifier, GesExpressionNode Projection) : GesCollectionSelectorNode;
internal sealed record GesMaxSelectorNode(string Identifier, GesExpressionNode Projection) : GesCollectionSelectorNode;

// `[:argmax]` and `[:argmin]`: the position of the first greatest or least projection; over a store, Keys reads the
// handles at the same positions and the result is the winner's handle.
internal sealed record GesArgExtremaSelectorNode(string Identifier, GesExpressionNode Projection, bool IsMax, GesExpressionNode? Keys = null) : GesCollectionSelectorNode;
internal sealed record GesContainsSelectorNode(string Mode, GesExpressionNode ValueExpression) : GesCollectionSelectorNode;
internal sealed record GesSortSelectorNode(string Direction) : GesCollectionSelectorNode;
internal sealed record GesDistinctSelectorNode(string? Identifier, GesExpressionNode? Projection) : GesCollectionSelectorNode;
internal sealed record GesGroupBySelectorNode(string Identifier, GesExpressionNode Projection) : GesCollectionSelectorNode;
internal sealed record GesOrderBySelectorNode(string Direction, string Identifier, GesExpressionNode Projection) : GesCollectionSelectorNode;

// Dice Pattern nodes

internal sealed record GesDiceFullHousePatternNode : GesDicePatternNode;
internal sealed record GesDiceStraightPatternNode : GesDicePatternNode;

// Object matcher nodes

internal sealed record GesObjectMatchPatternNode(IReadOnlyList<GesObjectMatchEntryNode> Entries) : GesScriptNode;
internal sealed record GesObjectMatchEntryNode(string Key, GesObjectMatchValueNode Value) : GesScriptNode;
internal sealed record GesObjectMatchExpressionValueNode(GesExpressionNode Expression) : GesObjectMatchValueNode;
internal sealed record GesObjectMatchNestedValueNode(GesObjectMatchPatternNode Pattern) : GesObjectMatchValueNode;

// Iteration source nodes

internal sealed record GesCollectionIterationSourceNode(GesExpressionNode Expression) : GesIterationSourceNode;
internal sealed record GesRangeIterationSourceNode(GesRangeExpressionNode RangeExpression) : GesIterationSourceNode;
