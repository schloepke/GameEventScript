// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

// ReSharper disable UnusedMember.Global

namespace GameEventScript.Api;

/// <summary>Identifies the pipeline stage in which a diagnostic originated; the numeric values are stable.</summary>
public enum GesDiagnosticPhase
{
    /// <summary>Source tokenization or grammar recognition.</summary>
    Parse = 1,
    /// <summary>Semantic validation of parsed sources.</summary>
    Validate = 2,
    /// <summary>Bytecode generation: limits of the whole Program and inline assembly.</summary>
    Compile = 3,
    /// <summary>Reading or validating a <c>.gesb</c> image or Program; codes are <c>decode.</c> followed by a <see cref="GesProgramFormatErrorCode"/> name.</summary>
    Decode = 4,
    /// <summary>Resolving a Program against a host: limits, extensions, external types and the call graph.</summary>
    Link = 5,
    /// <summary>Execution of script handlers, native handlers, extensions or the publish sink.</summary>
    Runtime = 6,
    /// <summary>Reading, validating or binding schema sources, or checking a document against them; most codes begin with <c>schema.</c>.</summary>
    Schema = 7,
    /// <summary>Reading a GES document; codes begin with <c>document.</c>.</summary>
    Document = 8
}

/// <summary>Tells whether a diagnostic keeps a script from compiling; the numeric values are stable.</summary>
public enum GesDiagnosticSeverity
{
    /// <summary>The source, Program or execution is wrong; every diagnostic that is not of a script's validation has it.</summary>
    Error = 1,
    /// <summary>The source compiles, but probably does not do what it says.</summary>
    Warning = 2
}

/// <summary>Defines the stable diagnostic code strings; a code is compared together with its <see cref="GesDiagnosticPhase"/>, never through the message text.</summary>
public static class GesDiagnosticCodes
{
    /// <summary>Initialization failed because a configured runtime safety limit was exhausted.</summary>
    public const string RuntimeInitializationLimitReached = "runtime.initializationLimitReached";
    /// <summary>Malformed source syntax.</summary>
    public const string ParseSyntax = "parse.syntax";
    /// <summary>Source exceeds the portable expression or statement nesting limit.</summary>
    public const string ParseSourceNestingExceeded = "parse.sourceNestingExceeded";
    /// <summary>A number is followed by an ambiguous data spelling such as <c>KB</c>; the symbol is that spelling.</summary>
    public const string ParseAmbiguousUnit = "parse.ambiguousUnit";
    /// <summary>A record type is declared more than once, or also declared by an external type.</summary>
    public const string ValidateDuplicateType = "validate.duplicateType";
    /// <summary>An import names a module or declaration the schemas do not have, or no schemas are given.</summary>
    public const string ValidateUnknownImport = "validate.unknownImport";
    /// <summary>An import of a script names a declaration the host does not open to scripts.</summary>
    public const string ValidateImportNotOpen = "validate.importNotOpen";
    /// <summary>An import cannot bring what it names, or its direction, <c>partial</c>, <c>leading</c> or <c>by name</c> does not fit.</summary>
    public const string ValidateInvalidImport = "validate.invalidImport";
    /// <summary>Two imports of one message differ in <c>partial</c> or <c>leading</c>, or two schema sets declare an imported handle type differently.</summary>
    public const string ValidateConflictingImport = "validate.conflictingImport";
    /// <summary>No imported message and no message of the program reaches a handler. A warning, or an error when the compiler is told so.</summary>
    public const string ValidateUnreachableHandler = "validate.unreachableHandler";
    /// <summary>No handler of the program and no imported message takes a message the program sends. A warning, or an error when the compiler is told so.</summary>
    public const string ValidateUndeliverableSend = "validate.undeliverableSend";
    /// <summary>Warning: the compiler cannot tell which message is sent, so nothing checks that it is taken. Reported only where the two findings above are errors.</summary>
    public const string ValidateUnfollowedSend = "validate.unfollowedSend";
    /// <summary>No imported declaration has an extension the program calls.</summary>
    public const string ValidateUndeclaredExtension = "validate.undeclaredExtension";
    /// <summary>Two predicates share the same signature (name plus ordered argument labels).</summary>
    public const string ValidateDuplicatePredicate = "validate.duplicatePredicate";
    /// <summary>Two functions share the same signature (name plus ordered argument labels).</summary>
    public const string ValidateDuplicateFunction = "validate.duplicateFunction";
    /// <summary>A predicate and a function share a base name.</summary>
    public const string ValidatePredicateFunctionConflict = "validate.predicateFunctionConflict";
    /// <summary>A call names no existing predicate or function.</summary>
    public const string ValidateMissingCallable = "validate.missingCallable";
    /// <summary>A predicate does not yield a Boolean or nothing, or an <c>is</c> test names no predicate with the required parameter count.</summary>
    public const string ValidateInvalidPredicate = "validate.invalidPredicate";
    /// <summary>A predicate call matches a predicate name but none of its argument-label signatures.</summary>
    public const string ValidateWrongPredicateArity = "validate.wrongPredicateArity";
    /// <summary>A function call matches a function name but none of its argument-label signatures.</summary>
    public const string ValidateWrongFunctionArity = "validate.wrongFunctionArity";
    /// <summary>A handler declares the same parameter name or label more than once.</summary>
    public const string ValidateDuplicateHandlerParameter = "validate.duplicateHandlerParameter";
    /// <summary>A predicate, function or record declares the same parameter name or label more than once.</summary>
    public const string ValidateDuplicateDefinitionParameter = "validate.duplicateDefinitionParameter";
    /// <summary>A message construction or send repeats an argument label.</summary>
    public const string ValidateDuplicatePublishArgument = "validate.duplicatePublishArgument";
    /// <summary>A binding name is declared twice in the same scope.</summary>
    public const string ValidateDuplicateVariable = "validate.duplicateVariable";
    /// <summary>A program-wide constant is declared more than once.</summary>
    public const string ValidateDuplicateConstant = "validate.duplicateConstant";
    /// <summary>A lexical binding shadows a visible ancestor binding.</summary>
    public const string ValidateShadowedVariable = "validate.shadowedVariable";
    /// <summary>A bare name has no visible binding in its own source.</summary>
    public const string ValidateUnresolvedVariable = "validate.unresolvedVariable";
    /// <summary>A name, label, member, map key or module name violates its spelling rules, or sources declare mismatching modules.</summary>
    public const string ValidateInvalidIdentifierCase = "validate.invalidIdentifierCase";
    /// <summary>A message name violates the message spelling rules.</summary>
    public const string ValidateInvalidMessageCase = "validate.invalidMessageCase";
    /// <summary>A type name, type constructor, conversion target or send delay type is unknown or invalid.</summary>
    public const string ValidateInvalidTypeConstructor = "validate.invalidTypeConstructor";

    /// <summary>
    /// A tag clause contains the literal <c>nothing</c>.
    /// </summary>
    public const string ValidateInvalidTag = "validate.invalidTag";

    /// <summary>
    /// A <c>without</c> tag filter uses <c>|</c> alternatives, which only <c>matching</c> filters allow.
    /// </summary>
    public const string ValidateInvalidTagFilter = "validate.invalidTagFilter";
    /// <summary>An <c>@Name</c> names no handle type of the compilation's handle types.</summary>
    public const string ValidateUnknownHandleType = "validate.unknownHandleType";
    /// <summary>
    /// A warning, not an error: a script reads the store of a handle type the host does not enumerate, which reads as
    /// Nothing (<c>GesProgramBuilder.WithEnumerableHandleTypes</c>).
    /// </summary>
    public const string ValidateHandleTypeNotEnumerable = "validate.handleTypeNotEnumerable";
    /// <summary>
    /// A handle type is used where it is not allowed: <c>as @Name</c> outside a parameter or field, <c>@Name~</c> or
    /// <c>h.version</c> of a type without versions, or a union mixing handle and other types.
    /// </summary>
    public const string ValidateInvalidHandleUse = "validate.invalidHandleUse";
    /// <summary>
    /// A projected handle type names no projection of the type's state, projects a type with a part, stands beside the same type
    /// without projection in a union, or reads a member that is no field of its projection.
    /// </summary>
    public const string ValidateInvalidProjection = "validate.invalidProjection";
    /// <summary>A projected handle passes to a wider view, or <c>as</c> converts it to a schema its projection does not narrow.</summary>
    public const string ValidateHandleWidening = "validate.handleWidening";
    /// <summary>A verb (<c>set</c>, <c>add</c>, <c>remove</c>, ...) stands outside a <c>transaction</c> block.</summary>
    public const string ValidateVerbOutsideTransaction = "validate.verbOutsideTransaction";
    /// <summary>A <c>transaction</c> block contains <c>emit</c>, <c>publish</c>, <c>cancel</c> or another block.</summary>
    public const string ValidateForbiddenInTransaction = "validate.forbiddenInTransaction";
    /// <summary>A change request handler writes a store, sends, cancels a send or draws a random value.</summary>
    public const string ValidateForbiddenInChangeRequest = "validate.forbiddenInChangeRequest";
    /// <summary>A path through a change request handler ends without <c>accept</c> or <c>reject</c>.</summary>
    public const string ValidateUndecidedChangeRequest = "validate.undecidedChangeRequest";
    /// <summary>A Program declares a second change request handler for one handle type.</summary>
    public const string ValidateDuplicateChangeRequestHandler = "validate.duplicateChangeRequestHandler";
    /// <summary>
    /// A change request handler does not take exactly one untyped parameter, or names a type this host cannot receive
    /// change requests for: an internal type, or one marked read only or accepting changes.
    /// </summary>
    public const string ValidateInvalidChangeRequestHandler = "validate.invalidChangeRequestHandler";
    /// <summary>
    /// The place of a <c>refuse</c> in a change request handler is no place of its type's state: a name the record lacks, a
    /// computed field, a step through anything but a record or one List element, more than 16 parts, or a type without a state.
    /// </summary>
    public const string ValidateInvalidRefusal = "validate.invalidRefusal";
    /// <summary>
    /// No path reaches a statement: an error for one after <c>return</c> or <c>fail</c> in the same block of a function or predicate, a warning for
    /// one after <c>accept</c> or <c>reject</c> in the same block of a change request handler.
    /// </summary>
    public const string ValidateUnreachableStatement = "validate.unreachableStatement";
    /// <summary>
    /// A function, a predicate or a record's computed field, default or bound sends, cancels a send, subscribes, unsubscribes or
    /// contains a <c>transaction</c> block; only a handler has effects.
    /// </summary>
    public const string ValidateFunctionEffect = "validate.functionEffect";
    /// <summary>A script calls a function declared with <c>export function</c>, which only the application calls.</summary>
    public const string ValidateExportedCall = "validate.exportedCall";
    /// <summary>A <c>return</c> stands in a handler instead of a function or predicate.</summary>
    public const string ValidateReturnOutsideFunction = "validate.returnOutsideFunction";
    /// <summary>A <c>fail</c> stands outside a function or predicate.</summary>
    public const string ValidateFailOutsideFunction = "validate.failOutsideFunction";
    /// <summary>A <c>try</c> stands before something that yields no value it could test, such as a send or a <c>transaction</c>.</summary>
    public const string ValidateInvalidTry = "validate.invalidTry";
    /// <summary>The <c>as</c> name of a deferred send is not used exactly once, as the whole value of one message argument.</summary>
    public const string ValidateBoundEntryArgument = "validate.boundEntryArgument";
    /// <summary>A deferred send watches an operand whose known type does not fit its condition.</summary>
    public const string ValidateInvalidWatch = "validate.invalidWatch";
    /// <summary>
    /// A subscription's operand has a known type that cannot be subscribed: not a handle, a log type, a type without state
    /// or a projected store.
    /// </summary>
    public const string ValidateInvalidSubscription = "validate.invalidSubscription";
    /// <summary>
    /// A <c>handle</c> declaration names an unknown record or root, a key out of range, a name already declared, or a record
    /// with a field a store cannot hold.
    /// </summary>
    public const string ValidateInvalidHandleDeclaration = "validate.invalidHandleDeclaration";
    /// <summary>
    /// A verb writes a path that does not start at a handle of a known type, a computed field, a store this host does not
    /// own or a read-only type, or applies to a value of the wrong kind.
    /// </summary>
    public const string ValidateInvalidVerb = "validate.invalidVerb";
    /// <summary>The key of a <c>transaction keyed by</c> block is statically known to be neither a Text nor an integral unitless Number.</summary>
    public const string ValidateInvalidTransactionKey = "validate.invalidTransactionKey";
    /// <summary>A handle of an internal type is published or sent outbound, where it would leave the host.</summary>
    public const string ValidateInternalHandleOutbound = "validate.internalHandleOutbound";
    /// <summary>A name behind <c>$</c> is no declared constant.</summary>
    public const string ValidateUnresolvedConstant = "validate.unresolvedConstant";
    /// <summary>Functions, predicates and record types reach themselves through their calls, which is not allowed.</summary>
    public const string ValidateCyclicCallGraph = "validate.cyclicCallGraph";
    /// <summary>A literal number, or the number of parts of one statement, exceeds what an instruction holds.</summary>
    public const string ValidateNumericLimitExceeded = "validate.numericLimitExceeded";
    /// <summary>A name in inline assembly is no binding, label, routine or type.</summary>
    public const string CompileUnresolvedSymbol = "compile.unresolvedSymbol";
    /// <summary>An instruction of inline assembly has wrong operands or stands where it cannot.</summary>
    public const string CompileInvalidAssembly = "compile.invalidAssembly";
    /// <summary>The whole Program exceeds a limit of the format, such as its number of instructions, registers or texts.</summary>
    public const string CompileNumericLimitExceeded = "compile.numericLimitExceeded";
    /// <summary>An internal compiler invariant failed; the compiler has a defect.</summary>
    public const string CompileInvariantViolation = "compile.invariantViolation";
    /// <summary>The Program requires more registers than the host allows.</summary>
    public const string LinkRequiredRegisterCountExceeded = "link.requiredRegisterCountExceeded";
    /// <summary>The Program requires a deeper call stack than the host allows.</summary>
    public const string LinkRequiredCallStackDepthExceeded = "link.requiredCallStackDepthExceeded";
    /// <summary>
    /// Loading requires an initialization message but the host's logical-message queue is full.
    /// </summary>
    public const string LinkInitializationQueueFull = "link.initializationQueueFull";
    /// <summary>An extension binding has a malformed <c>namespace.function</c> name.</summary>
    public const string LinkInvalidExtensionReference = "link.invalidExtensionReference";
    /// <summary>The host registry has no extension function for a referenced signature.</summary>
    public const string LinkMissingExtension = "link.missingExtension";
    /// <summary>The host registry has no constructor for a referenced external type.</summary>
    public const string LinkMissingExternalTypeConstructor = "link.missingExternalTypeConstructor";
    /// <summary>A registered external type constructor does not match the referenced signature.</summary>
    public const string LinkMismatchedExternalTypeConstructor = "link.mismatchedExternalTypeConstructor";
    /// <summary>The Program reads the state of a handle type that has no registered resolver.</summary>
    public const string LinkMissingHandleResolver = "link.missingHandleResolver";
    /// <summary>The handle type registered with a resolver has another schema hash than the Program's.</summary>
    public const string LinkMismatchedHandleType = "link.mismatchedHandleType";
    /// <summary>
    /// The Program declares an internal handle type that a loaded Program declared differently, or whose name a resolver
    /// of the host already owns (specs/HostRuntime.md#storage).
    /// </summary>
    public const string LinkMismatchedStoreType = "link.mismatchedStoreType";
    /// <summary>The Program has a change request handler for a handle type for which the host has no source that takes change requests.</summary>
    public const string LinkInvalidChangeRequestHandler = "link.invalidChangeRequestHandler";
    /// <summary>The Program's synchronous call graph contains a cycle.</summary>
    public const string LinkCyclicCallGraph = "link.cyclicCallGraph";
    /// <summary>The Program violates a call-graph or binding invariant that linking requires.</summary>
    public const string LinkInvalidProgram = "link.invalidProgram";
    /// <summary>A Program exports no function of the prepared name and argument labels.</summary>
    public const string LinkMissingExportedFunction = "link.missingExportedFunction";
    /// <summary>An exported function was prepared for calls without a host, but it needs one (<c>GesExportedFunction.NeedsReason</c>).</summary>
    public const string LinkFunctionNeedsHost = "link.functionNeedsHost";
    /// <summary>The virtual machine was asked to start a message while it is not ready.</summary>
    public const string RuntimeVmStateConflict = "runtime.vmStateConflict";
    /// <summary>The virtual machine could not prepare a handler entry, for example because of an invalid entry address.</summary>
    public const string RuntimePreparationFailed = "runtime.preparationFailed";
    /// <summary>The instruction pointer left the code segment.</summary>
    public const string RuntimeInstructionPointerOutOfRange = "runtime.instructionPointerOutOfRange";
    /// <summary>The virtual machine fetched an opcode it cannot execute.</summary>
    public const string RuntimeIllegalOpcode = "runtime.illegalOpcode";
    /// <summary>Register storage could not grow to the required size.</summary>
    public const string RuntimeRegisterOverflow = "runtime.registerOverflow";
    /// <summary>A call exceeded the call stack capacity.</summary>
    public const string RuntimeCallStackOverflow = "runtime.callStackOverflow";
    /// <summary>A random scope pop would cross the active handler, native or extension boundary.</summary>
    public const string RuntimeRandomStackUnderflow = "runtime.randomStackUnderflow";
    /// <summary>A successfully returning native or extension callback left random scopes open.</summary>
    public const string RuntimeRandomScopeImbalance = "runtime.randomScopeImbalance";
    /// <summary>A record constructor call references a missing or malformed constructor binding or passes the wrong argument count.</summary>
    public const string RuntimeInvalidRecordConstructor = "runtime.invalidRecordConstructor";
    /// <summary>An extension call references a missing, mismatched or unbound extension binding.</summary>
    public const string RuntimeInvalidExtensionBinding = "runtime.invalidExtensionBinding";
    /// <summary>An external type construction or field access references a missing or mismatched binding.</summary>
    public const string RuntimeInvalidExternalTypeBinding = "runtime.invalidExternalTypeBinding";
    /// <summary>A message or handler construction has a signature shape that does not match its argument registers.</summary>
    public const string RuntimeInvalidMessageShape = "runtime.invalidMessageShape";
    /// <summary>A series construction names an unknown built-in series kind.</summary>
    public const string RuntimeInvalidSeriesKind = "runtime.invalidSeriesKind";
    /// <summary>Execution failed with an unexpected exception or entered an error state without a diagnostic.</summary>
    public const string RuntimeUnhandledFailure = "runtime.unhandledFailure";
    /// <summary>A native handler threw an exception other than a <c>GesExtensionFaultException</c>.</summary>
    public const string RuntimeNativeHandlerFailure = "runtime.nativeHandlerFailure";
    /// <summary>The publish sink threw; the outbound attempt is rejected while local dispatch is unchanged.</summary>
    public const string RuntimePublishSinkFailure = "runtime.publishSinkFailure";
    /// <summary>A store listener threw; the commit and the sends it fires are unchanged.</summary>
    public const string RuntimeStoreListenerFailure = "runtime.storeListenerFailure";
    /// <summary>
    /// An extension function threw an exception other than a deliberately reported
    /// <c>GesExtensionFaultException</c>.
    /// </summary>
    public const string RuntimeExtensionCallFailed = "runtime.extensionCallFailed";
    /// <summary>
    /// An external-type constructor threw an exception other than a deliberately
    /// reported <c>GesExtensionFaultException</c>.
    /// </summary>
    public const string RuntimeExternalConstructorFailed = "runtime.externalConstructorFailed";
    /// <summary>
    /// An <c>IGesExternalValue</c> field access threw an exception
    /// other than a deliberately reported <c>GesExtensionFaultException</c>.
    /// </summary>
    public const string RuntimeExternalFieldAccessFailed = "runtime.externalFieldAccessFailed";
    /// <summary>A handle resolver threw or reported a failure, or a state read found no resolver for its type.</summary>
    public const string RuntimeHandleResolveFailed = "runtime.handleResolveFailed";
    /// <summary>A handle resolver answered without a result, with two results, or with a state that does not fit the state schema.</summary>
    public const string RuntimeInvalidHandleState = "runtime.invalidHandleState";
    /// <summary>A passed or computed handle version differs from the version the handle carries or from the content hash.</summary>
    public const string RuntimeHandleVersionMismatch = "runtime.handleVersionMismatch";
    /// <summary>
    /// A handle resolver answered that the asking party may not see an object; reported to the runtime observer only, the
    /// read gives <c>nothing</c> and the handler continues.
    /// </summary>
    public const string RuntimeHandleNotVisible = "runtime.handleNotVisible";
    /// <summary>
    /// A published or outbound scheduled message holds a handle of one of the host's internal types, which never leaves
    /// the host; the send fails and ends the handler.
    /// </summary>
    public const string RuntimeInternalHandleOutbound = "runtime.internalHandleOutbound";
    /// <summary>
    /// The key of a keyed transaction block is neither a Text of 1 to 128 UTF-8 bytes nor an integral unitless Number in
    /// the Int64 range; the handler ends before the block begins.
    /// </summary>
    public const string RuntimeInvalidTransactionKey = "runtime.invalidTransactionKey";

    /// <summary>
    /// A function called without a host read something only a host has through a handle whose type its code does not name;
    /// the call ends with <c>GesFunctionStatus.Faulted</c>.
    /// </summary>
    public const string RuntimeFunctionNeedsHost = "runtime.functionNeedsHost";
    /// <summary>A function that sends was called without a context; the call is <c>GesFunctionStatus.Refused</c>.</summary>
    public const string RuntimeFunctionWithoutContext = "runtime.functionWithoutContext";
    /// <summary>A function was called while its caller runs another call; the call is <c>GesFunctionStatus.Refused</c>.</summary>
    public const string RuntimeFunctionBusy = "runtime.functionBusy";
    /// <summary>Diagnostic code for <c>runtime.functionNotReady</c>: a call through a host that has not started, or of a program that is not initialized or detached.</summary>
    public const string RuntimeFunctionNotReady = "runtime.functionNotReady";
    /// <summary>A function call exceeded its step limit or another runtime limit, which the symbol names.</summary>
    public const string RuntimeFunctionLimitReached = "runtime.functionLimitReached";

    /// <summary>
    /// The reserved code prefix for internally raised runtime diagnostics. Codes
    /// passed to <c>GesExtensionFaultException</c> must not use it.
    /// </summary>
    internal const string RuntimeCodePrefix = "runtime.";

    /// <summary>Returns the decode-phase diagnostic code for a format error code: <c>decode.</c> followed by the lower-camel-case name.</summary>
    /// <param name="code">The binary format error code.</param>
    /// <returns>The diagnostic code, for example <c>decode.invalidMagic</c> for <see cref="GesProgramFormatErrorCode.InvalidMagic"/>.</returns>
    public static string Decode(GesProgramFormatErrorCode code)
    {
        var name = code.ToString();
        return "decode." + char.ToLowerInvariant(name[0]) + name[1..];
    }
}

/// <summary>
/// A portable diagnostic of a source, binary, linking or runtime failure. <c>Phase</c> and <c>Code</c> identify it;
/// the optional fields add structured context and are absent when unknown.
/// </summary>
/// <param name="Phase">The pipeline stage that reported the diagnostic.</param>
/// <param name="Code">The stable machine-readable code, such as <c>validate.missingCallable</c>.</param>
/// <param name="Message">The human-readable explanation; it may change and is not a comparison key.</param>
/// <param name="Symbol">The affected symbol, such as a name or signature ID, when available.</param>
/// <param name="SymbolKind">The role of <paramref name="Symbol"/>.</param>
/// <param name="SourceLocation">The source range that caused the diagnostic, when available.</param>
/// <param name="ProgramName">The module name of the affected Program; the host fills it for handler failures when absent.</param>
/// <param name="HandlerName">The signature of the affected handler; the host fills it for handler failures when absent.</param>
/// <param name="TechnicalDetails">Non-normative implementation details for logs, such as exception text or byte positions.</param>
/// <param name="Severity">Whether the diagnostic is an error or a warning; only the validation of scripts gives warnings.</param>
public sealed record GesDiagnostic(
    GesDiagnosticPhase Phase,
    string Code,
    string Message,
    string? Symbol = null,
    GesDiagnosticSymbolKind SymbolKind = GesDiagnosticSymbolKind.Unknown,
    GesSourceLocation? SourceLocation = null,
    string? ProgramName = null,
    string? HandlerName = null,
    string? TechnicalDetails = null,
    GesDiagnosticSeverity Severity = GesDiagnosticSeverity.Error)
{
    /// <summary>
    /// Gets the earlier declaration that an error of a schema source conflicts with, such as the first of two with one name, or
    /// <see langword="null"/>; its <see cref="GesSourceLocation.ModuleName"/> is empty.
    /// </summary>
    public GesSourceLocation? Other { get; init; }

    /// <summary>Formats the diagnostic as <c>[code] message</c> for display.</summary>
    /// <returns>The code in brackets followed by the message.</returns>
    public override string ToString() => $"[{Code}] {Message}";
}

/// <summary>Identifies the role of the optional symbol named by a diagnostic.</summary>
public enum GesDiagnosticSymbolKind
{
    /// <summary>No specific symbol category is available.</summary>
    Unknown,

    /// <summary>A source record type or an external type.</summary>
    Type,

    /// <summary>A declared predicate.</summary>
    Predicate,

    /// <summary>A declared function.</summary>
    Function,

    /// <summary>A message handler.</summary>
    Handler,

    /// <summary>A message signature or a message being sent.</summary>
    Message,

    /// <summary>A lexical variable binding.</summary>
    Variable,

    /// <summary>A program-wide definition, such as a constant, a module or a callable referenced by name.</summary>
    GlobalDefinition
}
