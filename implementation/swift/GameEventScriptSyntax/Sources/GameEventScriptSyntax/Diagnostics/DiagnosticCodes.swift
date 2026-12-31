// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Stable, language-neutral diagnostic codes shared by both ports. Compare `GesDiagnostic.code` against these
/// constants instead of diagnostic text.
public enum GesDiagnosticCodes {
    /// Initialization failed because a configured runtime safety limit was exhausted.
    public static let runtimeInitializationLimitReached = "runtime.initializationLimitReached"

    /// Defines the parse syntax value.
    public static let parseSyntax = "parse.syntax"

    /// Source exceeds the portable expression or statement nesting limit.
    public static let parseSourceNestingExceeded = "parse.sourceNestingExceeded"

    /// A number is followed by an ambiguous data spelling such as `KB`; the diagnostic's symbol is that spelling.
    public static let parseAmbiguousUnit = "parse.ambiguousUnit"

    /// Defines the validate duplicate type value.
    public static let validateDuplicateType = "validate.duplicateType"

    /// An import names a module or declaration the schemas do not have, or no schemas are given.
    public static let validateUnknownImport = "validate.unknownImport"

    /// An import of a script names a declaration the host does not open to scripts.
    public static let validateImportNotOpen = "validate.importNotOpen"

    /// An import cannot bring what it names, or its direction, `partial`, `leading` or `by name` does not fit.
    public static let validateInvalidImport = "validate.invalidImport"

    /// Two imports of one message differ in `partial` or `leading`, or two schema sets declare an imported handle type differently.
    public static let validateConflictingImport = "validate.conflictingImport"

    /// No imported message and no message of the program reaches a handler. A warning, or an error when the compiler is told so.
    public static let validateUnreachableHandler = "validate.unreachableHandler"

    /// No handler of the program and no imported message takes a message the program sends. A warning, or an error when the compiler is told so.
    public static let validateUndeliverableSend = "validate.undeliverableSend"

    /// Warning: the compiler cannot tell which message is sent, so nothing checks that it is taken. Reported only where the two findings
    /// above are errors.
    public static let validateUnfollowedSend = "validate.unfollowedSend"

    /// No imported declaration has an extension the program calls.
    public static let validateUndeclaredExtension = "validate.undeclaredExtension"

    /// Defines the validate duplicate predicate value.
    public static let validateDuplicatePredicate = "validate.duplicatePredicate"

    /// Defines the validate duplicate function value.
    public static let validateDuplicateFunction = "validate.duplicateFunction"

    /// Defines the validate predicate function conflict value.
    public static let validatePredicateFunctionConflict = "validate.predicateFunctionConflict"

    /// Defines the validate missing callable value.
    public static let validateMissingCallable = "validate.missingCallable"

    /// Defines the validate invalid predicate value.
    public static let validateInvalidPredicate = "validate.invalidPredicate"

    /// Defines the validate wrong predicate arity value.
    public static let validateWrongPredicateArity = "validate.wrongPredicateArity"

    /// Defines the validate wrong function arity value.
    public static let validateWrongFunctionArity = "validate.wrongFunctionArity"

    /// Defines the validate duplicate handler parameter value.
    public static let validateDuplicateHandlerParameter = "validate.duplicateHandlerParameter"

    /// Defines the validate duplicate definition parameter value.
    public static let validateDuplicateDefinitionParameter = "validate.duplicateDefinitionParameter"

    /// Defines the validate duplicate publish argument value.
    public static let validateDuplicatePublishArgument = "validate.duplicatePublishArgument"

    /// Defines the validate duplicate variable value.
    public static let validateDuplicateVariable = "validate.duplicateVariable"

    /// Defines the validate duplicate constant value.
    public static let validateDuplicateConstant = "validate.duplicateConstant"

    /// Defines the validate shadowed variable value.
    public static let validateShadowedVariable = "validate.shadowedVariable"

    /// Defines the validate unresolved variable value: a bare name without a visible binding of its own source.
    public static let validateUnresolvedVariable = "validate.unresolvedVariable"

    /// Defines the validate invalid identifier case value.
    public static let validateInvalidIdentifierCase = "validate.invalidIdentifierCase"

    /// Defines the validate invalid message case value.
    public static let validateInvalidMessageCase = "validate.invalidMessageCase"

    /// Defines the validate invalid type constructor value.
    public static let validateInvalidTypeConstructor = "validate.invalidTypeConstructor"

    /// A tag clause contains the literal `nothing`.
    public static let validateInvalidTag = "validate.invalidTag"

    /// A `without` tag filter uses `|` alternatives, which only `matching` filters allow.
    public static let validateInvalidTagFilter = "validate.invalidTagFilter"

    /// An `@Name` names no handle type of the compilation's handle types.
    public static let validateUnknownHandleType = "validate.unknownHandleType"

    /// A handle type is used where it is not allowed: `as @Name` outside a parameter or field, `@Name~` or `h.version`
    /// of a type without versions, or a union mixing handle and other types.
    public static let validateInvalidHandleUse = "validate.invalidHandleUse"

    /// A projected handle type names no projection of the type's state, projects a type with a part, stands beside the same type
    /// without projection in a union, or reads a member that is no field of its projection.
    public static let validateInvalidProjection = "validate.invalidProjection"

    /// A projected handle passes to a wider view, or `as` converts it to a schema its projection does not narrow.
    public static let validateHandleWidening = "validate.handleWidening"

    /// A verb (`set`, `add`, `remove`, ...) stands outside a `transaction` block.
    public static let validateVerbOutsideTransaction = "validate.verbOutsideTransaction"

    /// A `transaction` block contains `emit`, `publish`, `cancel` or another block.
    public static let validateForbiddenInTransaction = "validate.forbiddenInTransaction"

    /// A change request handler writes a store, sends, cancels a send or draws a random value.
    public static let validateForbiddenInChangeRequest = "validate.forbiddenInChangeRequest"

    /// A path through a change request handler ends without `accept` or `reject`.
    public static let validateUndecidedChangeRequest = "validate.undecidedChangeRequest"

    /// A Program declares a second change request handler for one handle type.
    public static let validateDuplicateChangeRequestHandler = "validate.duplicateChangeRequestHandler"

    /// A change request handler does not take exactly one untyped parameter, or names a type this host cannot receive
    /// change requests for: an internal type, or one marked read only or accepting changes.
    public static let validateInvalidChangeRequestHandler = "validate.invalidChangeRequestHandler"

    /// The place of a `refuse` in a change request handler is no place of its type's state: a name the record lacks, a
    /// computed field, a step through anything but a record or one List element, more than 16 parts, or a type without a state.
    public static let validateInvalidRefusal = "validate.invalidRefusal"

    /// No path reaches a statement: an error for one after `return` or `fail` in the same block of a function or predicate, a warning for
    /// one after `accept` or `reject` in the same block of a change request handler.
    public static let validateUnreachableStatement = "validate.unreachableStatement"

    /// A function, a predicate or a record's computed field, default or bound sends, cancels a send, subscribes, unsubscribes or
    /// contains a `transaction` block; only a handler has effects.
    public static let validateFunctionEffect = "validate.functionEffect"

    /// A script calls a function declared with `export function`, which only the application calls.
    public static let validateExportedCall = "validate.exportedCall"

    /// A `return` stands in a handler instead of a function or predicate.
    public static let validateReturnOutsideFunction = "validate.returnOutsideFunction"

    /// A `fail` stands outside a function or predicate.
    public static let validateFailOutsideFunction = "validate.failOutsideFunction"

    /// A `try` stands before something that yields no value it could test, such as a send or a `transaction`.
    public static let validateInvalidTry = "validate.invalidTry"

    /// The `as` name of a deferred send is not used exactly once, as the whole value of one message argument.
    public static let validateBoundEntryArgument = "validate.boundEntryArgument"

    /// A deferred send watches an operand whose known type does not fit its condition.
    public static let validateInvalidWatch = "validate.invalidWatch"

    /// A subscription's operand has a known type that cannot be subscribed: not a handle, a log type, a type without state or a projected store.
    public static let validateInvalidSubscription = "validate.invalidSubscription"

    /// A `handle` declaration names an unknown record or root, a key out of range, a name already declared, or a record
    /// with a field a store cannot hold.
    public static let validateInvalidHandleDeclaration = "validate.invalidHandleDeclaration"

    /// A verb writes a path that does not start at a handle of a known type, a computed field, a store this host does not
    /// own or a read-only type, or applies to a value of the wrong kind.
    public static let validateInvalidVerb = "validate.invalidVerb"

    /// The key of a `transaction keyed by` block is statically known to be neither a Text nor an integral unitless Number.
    public static let validateInvalidTransactionKey = "validate.invalidTransactionKey"

    /// A handle of an internal type is published or sent outbound, where it would leave the host.
    public static let validateInternalHandleOutbound = "validate.internalHandleOutbound"

    /// A name behind `$` is no declared constant.
    public static let validateUnresolvedConstant = "validate.unresolvedConstant"

    /// Functions, predicates and record types reach themselves through their calls, which is not allowed.
    public static let validateCyclicCallGraph = "validate.cyclicCallGraph"

    /// A literal number, or the number of parts of one statement, exceeds what an instruction holds.
    public static let validateNumericLimitExceeded = "validate.numericLimitExceeded"

    /// A name in inline assembly is no binding, label, routine or type.
    public static let compileUnresolvedSymbol = "compile.unresolvedSymbol"

    /// An instruction of inline assembly has wrong operands or stands where it cannot.
    public static let compileInvalidAssembly = "compile.invalidAssembly"

    /// The whole Program exceeds a limit of the format, such as its number of instructions, registers or texts.
    public static let compileNumericLimitExceeded = "compile.numericLimitExceeded"

    /// An internal compiler invariant failed; the compiler has a defect.
    public static let compileInvariantViolation = "compile.invariantViolation"

    /// Defines the link required register count exceeded value.
    public static let linkRequiredRegisterCountExceeded = "link.requiredRegisterCountExceeded"

    /// Defines the link required call stack depth exceeded value.
    public static let linkRequiredCallStackDepthExceeded = "link.requiredCallStackDepthExceeded"

    /// Loading requires an initialization message but the host's logical-message queue is full.
    public static let linkInitializationQueueFull = "link.initializationQueueFull"

    /// Defines the link invalid extension reference value.
    public static let linkInvalidExtensionReference = "link.invalidExtensionReference"

    /// Defines the link missing extension value.
    public static let linkMissingExtension = "link.missingExtension"

    /// Defines the link missing external type constructor value.
    public static let linkMissingExternalTypeConstructor = "link.missingExternalTypeConstructor"

    /// Defines the link mismatched external type constructor value.
    public static let linkMismatchedExternalTypeConstructor = "link.mismatchedExternalTypeConstructor"

    /// The Program reads the state of a handle type that has no registered resolver.
    public static let linkMissingHandleResolver = "link.missingHandleResolver"

    /// The handle type registered with a resolver has another schema hash than the Program's.
    public static let linkMismatchedHandleType = "link.mismatchedHandleType"

    /// The Program declares an internal handle type that a loaded Program declared differently, or whose name a resolver
    /// of the host already owns (specs/HostRuntime.md#storage).
    public static let linkMismatchedStoreType = "link.mismatchedStoreType"

    /// The Program has a change request handler for a handle type for which the host has no source that takes change
    /// requests.
    public static let linkInvalidChangeRequestHandler = "link.invalidChangeRequestHandler"

    /// Defines the link cyclic call graph value.
    public static let linkCyclicCallGraph = "link.cyclicCallGraph"

    /// Defines the link invalid program value.
    public static let linkInvalidProgram = "link.invalidProgram"

    /// Defines the runtime vm state conflict value.
    public static let runtimeVmStateConflict = "runtime.vmStateConflict"

    /// Defines the runtime preparation failed value.
    public static let runtimePreparationFailed = "runtime.preparationFailed"

    /// Defines the runtime instruction pointer out of range value.
    public static let runtimeInstructionPointerOutOfRange = "runtime.instructionPointerOutOfRange"

    /// Defines the runtime illegal opcode value.
    public static let runtimeIllegalOpcode = "runtime.illegalOpcode"

    /// Defines the runtime register overflow value.
    public static let runtimeRegisterOverflow = "runtime.registerOverflow"

    /// Defines the runtime call stack overflow value.
    public static let runtimeCallStackOverflow = "runtime.callStackOverflow"

    /// Defines the runtime random stack underflow value.
    public static let runtimeRandomStackUnderflow = "runtime.randomStackUnderflow"

    /// Defines the runtime random scope imbalance value.
    public static let runtimeRandomScopeImbalance = "runtime.randomScopeImbalance"

    /// Defines the runtime invalid record constructor value.
    public static let runtimeInvalidRecordConstructor = "runtime.invalidRecordConstructor"

    /// Defines the runtime invalid extension binding value.
    public static let runtimeInvalidExtensionBinding = "runtime.invalidExtensionBinding"

    /// Defines the runtime invalid external type binding value.
    public static let runtimeInvalidExternalTypeBinding = "runtime.invalidExternalTypeBinding"

    /// Defines the runtime invalid message shape value.
    public static let runtimeInvalidMessageShape = "runtime.invalidMessageShape"

    /// Defines the runtime invalid series kind value.
    public static let runtimeInvalidSeriesKind = "runtime.invalidSeriesKind"

    /// Defines the runtime unhandled failure value.
    public static let runtimeUnhandledFailure = "runtime.unhandledFailure"

    /// Defines the runtime native handler failure value.
    public static let runtimeNativeHandlerFailure = "runtime.nativeHandlerFailure"

    /// Defines the runtime publish sink failure value.
    public static let runtimePublishSinkFailure = "runtime.publishSinkFailure"

    /// A store listener threw; the commit and the sends it fires are unchanged.
    public static let runtimeStoreListenerFailure = "runtime.storeListenerFailure"

    /// An extension function threw an exception other than a deliberately reported <see cref="GesExtensionFaultException"/>.
    public static let runtimeExtensionCallFailed = "runtime.extensionCallFailed"

    /// An external-type constructor threw an exception other than a deliberately reported <see cref="GesExtensionFaultException"/>.
    public static let runtimeExternalConstructorFailed = "runtime.externalConstructorFailed"

    /// An <see cref="IGesExternalValue"/> field access threw an exception other than a deliberately reported <see cref="GesExtensionFaultException"/>.
    public static let runtimeExternalFieldAccessFailed = "runtime.externalFieldAccessFailed"

    /// A handle resolver threw or reported a failure, or a state read found no resolver for its type.
    public static let runtimeHandleResolveFailed = "runtime.handleResolveFailed"

    /// A handle resolver answered without a result, with two results, or with a state that does not fit the state
    /// schema.
    public static let runtimeInvalidHandleState = "runtime.invalidHandleState"

    /// A passed or computed handle version differs from the version the handle carries or from the content hash.
    public static let runtimeHandleVersionMismatch = "runtime.handleVersionMismatch"

    /// A handle resolver answered that the asking party may not see an object; reported to the runtime observer only, the
    /// read gives `nothing` and the handler continues.
    public static let runtimeHandleNotVisible = "runtime.handleNotVisible"

    /// A published or outbound scheduled message holds a handle of one of the host's internal types, which never leaves
    /// the host; the send fails and ends the handler.
    public static let runtimeInternalHandleOutbound = "runtime.internalHandleOutbound"

    /// The key of a keyed transaction block is neither a Text of 1 to 128 UTF-8 bytes nor an integral unitless Number in
    /// the Int64 range; the handler ends before the block begins.
    public static let runtimeInvalidTransactionKey = "runtime.invalidTransactionKey"

    /// A Program exports no function of the prepared name and argument labels.
    public static let linkMissingExportedFunction = "link.missingExportedFunction"

    /// An exported function was prepared for calls without a host, but it needs one (``GesExportedFunction/needsReason``).
    public static let linkFunctionNeedsHost = "link.functionNeedsHost"

    /// A function called without a host read something only a host has through a handle whose type its code does not name; the call
    /// ends with ``GesFunctionStatus/faulted``.
    public static let runtimeFunctionNeedsHost = "runtime.functionNeedsHost"

    /// A function that sends was called without a context; the call is ``GesFunctionStatus/refused``.
    public static let runtimeFunctionWithoutContext = "runtime.functionWithoutContext"

    /// A function was called while its caller runs another call; the call is ``GesFunctionStatus/refused``.
    public static let runtimeFunctionBusy = "runtime.functionBusy"

    /// A function was called through a host that has not started, or whose program is not initialized or is detached; the call is
    /// ``GesFunctionStatus/refused``.
    public static let runtimeFunctionNotReady = "runtime.functionNotReady"

    /// A function call exceeded its step limit or another runtime limit, which the symbol names.
    public static let runtimeFunctionLimitReached = "runtime.functionLimitReached"
}
