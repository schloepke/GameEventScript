<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Portable diagnostics specification

> **Since: 0.1.0**

This document defines the language-neutral diagnostic contract shared by the
compiler, `.gesb` decoder, dynamic linker, host, and VM.

## Diagnostic shape

Every diagnostic contains these required fields:

- `phase`: `parse` (1), `validate` (2), `compile` (3), `decode` (4),
  `link` (5), `runtime` (6), or `schema` (7), an error of [schema sources](Schemas.md#source-errors) (**Since: Unreleased** — `schema` and `other`);
- `code`: a stable ASCII identifier such as `validate.missingCallable`;
- `message`: a human-readable explanation that may change and must never decide
  portable conformance.

It may additionally contain `symbol`, `symbolKind`, `sourceLocation`, `other`, the location of the earlier declaration that an error of a schema source conflicts with,
`programName`, `handlerName`, and `technicalDetails`. Missing data is represented
by absence/null, never by a magic string. Its `severity` is `error` (1) or, only for a finding of a script's validation, `warning` (2),
which leaves the script compilable; **Since: Unreleased** — severity. `technicalDetails` is intended for
logs and may contain platform-specific exception information; portable tests
must not match it.

Source locations use the compiler's portable source contract: source name plus
1-based Unicode-scalar line/column positions. Program and handler identify the
runtime/link context. Symbol kinds are the numerically specified
`GesDiagnosticSymbolKind` values.

## Stable codes

Parse uses `parse.syntax` for malformed syntax and `parse.sourceNestingExceeded`
for the portable source limits defined in [Language](Language.md#source-nesting-limits).
`parse.ambiguousUnit` replaces `parse.syntax` for every syntax error at a number
directly followed by an [ambiguous data spelling](Language.md#quantities) such
as `5KB`; its symbol is that spelling (`KB`, `Kb`, `kb`, `KB/s`, `Kb/s` or `kb/s`),
from which the suggested `kB`/`KiB` follows. It is a syntax error in every other
respect, so parsing resumes as after `parse.syntax`. **Since: 0.7.0**
Validation uses the following semantic codes:

- `validate.duplicateType`, `validate.duplicatePredicate`,
  `validate.duplicateFunction`, `validate.predicateFunctionConflict`;
- `validate.missingCallable`, `validate.invalidPredicate`,
  `validate.wrongPredicateArity`, `validate.wrongFunctionArity`;
- `validate.duplicateHandlerParameter`,
  `validate.duplicateConstant`,
  `validate.duplicateDefinitionParameter`,
  `validate.duplicatePublishArgument`, `validate.duplicateVariable`,
  `validate.shadowedVariable`, `validate.unresolvedVariable` (a bare name without
  a visible binding, see [Syntax](Syntax.md#validation)), and `validate.unresolvedConstant` (`$name` without a declaration of that
  constant; **Since: Unreleased**);
- `validate.cyclicCallGraph` (routines that call each other in a [cycle](Language.md#functions-and-predicates); **Since: Unreleased**) and
  `validate.numericLimitExceeded` (a [count, index or bound](BinaryFormat.md#numeric-limits) of one declaration or expression that no instruction holds;
  **Since: Unreleased**);
- `validate.invalidIdentifierCase`, `validate.invalidMessageCase`,
  `validate.invalidTypeConstructor` (also a [date and time](Semantics/Time.md#binding-errors) constructor or cast
  with constant arguments that make no value, and a constant calendar Duration as a delay; **Since: 0.7.0**),
  `validate.invalidTag` (the literal `nothing` or a
  constant with that value in a tag clause; **Since: 0.5.0**),
  `validate.invalidTagFilter` (a `|` alternative inside a `without` filter;
  **Since: 0.6.0**);
- `validate.unknownHandleType` (an `@Name` no [handle type](Language.md#handles) of the
  compilation declares) and `validate.invalidHandleUse` (`as @Name` outside a parameter or
  field, `@Name~` or `h.version` of a type without versions, a union mixing handle and other
  types, a [store read](Language.md#stores) with another selector, a version or projection,
  or of the parts of a type without a part); **Since: 0.7.0**.
- `validate.invalidProjection` (`@Name(:P)` with a `:P` that is no
  [projection](Schemas.md#projections) of the type's state schema, or `as :P` from a
  value that is not of a source of `:P`) and `validate.handleWidening` (a handle of a
  projection converted or passed to the full view or to a projection it does not
  narrow); **Since: 0.7.0**.
- `validate.verbOutsideTransaction` (a [verb](Language.md#transactions) outside a
  `transaction` block), `validate.forbiddenInTransaction` (`emit`, `publish`, `cancel` or
  another `transaction` block inside a `transaction` block),
  `validate.invalidHandleDeclaration` (a [`handle` declaration](Language.md#internal-stores)
  that names an unknown record or root, a key out of range, a name already declared, or a
  record with a field a store cannot hold), `validate.invalidVerb` (a verb whose path does not
  start at a handle of a known type, that writes a computed field, a store the Program does
  not declare or a read-only type, or that applies to a value of the wrong kind) and
  `validate.internalHandleOutbound` (a handle of an internal type in a `publish` or an outbound
  send); **Since: 0.7.0** — transactions. `validate.invalidTransactionKey` (the key of a
  `transaction keyed by` block is statically known to be neither a Text of 1 to 128 UTF-8 bytes
  nor an integral unitless Number); **Since: 0.7.0** — transaction keys.
- `validate.invalidWatch` (a [deferred send](Language.md#deferred-sends) whose watched operand
  has a known type of the wrong kind: an outcome condition on a value that is not an
  `@Transaction`, or `change`, `creation` or `removal` on a value that is not a handle or a
  store, or on a type without state) and `validate.boundEntryArgument` (the `as` name of a deferred send not used exactly
  once, as the whole value of one argument of the message literal); **Since: 0.7.0** —
  deferred sends.
- `validate.invalidSubscription` (the operand of a [subscription](Language.md#subscriptions) has a
  known type that cannot be subscribed: a value that is not a handle, an `@Transaction` or `@Conflict`,
  or a type without state); **Since: 0.7.0** — subscriptions.
- `validate.forbiddenInChangeRequest` (a [change request handler](Language.md#change-requests)
  that writes stores, sends or cancels, or draws random values, in its body or a routine it
  calls), `validate.undecidedChangeRequest` (a path through such a handler that ends without
  `accept` or `reject`), `validate.duplicateChangeRequestHandler` (a second handler for the same
  type in one Program) and `validate.invalidChangeRequestHandler` (a handler without exactly one untyped
  parameter, or one for an internal type or a type marked read only or
  accepts changes); an unknown type is
  `validate.unknownHandleType`; **Since: 0.7.0** — change requests.
- `validate.invalidRefusal` (the place of a [`refuse`](Language.md#change-requests) names a field the
  state's record lacks or a computed field, goes on through anything but a record or one List element,
  has more than 16 parts, or lies in a type without a state); **Since: 0.7.0** — change requests.
- `validate.functionEffect` (a [function, a predicate](Language.md#functions-and-predicates) or a record's computed
  field, default or bound that sends, cancels a send, subscribes, unsubscribes or writes stores, located at that statement,
  expression or assembly instruction), `validate.returnOutsideFunction` (a [`return`](Language.md#return) in a handler) and
  `validate.unreachableStatement` (the first statement behind a `return` or `fail` in the same block; behind `accept` or `reject` it is
  a warning, see below); **Since: Unreleased** — functions.
- `validate.failOutsideFunction` (a [`fail`](Language.md#fail) outside a function or predicate, located at it) and
  `validate.invalidTry` (a [`try`](Language.md#try) in front of a `transaction` block, an `emit` or a `publish`, located at that
  block or send). A predicate named `failure` is `validate.invalidPredicate`, a record named `Failure` `validate.duplicateType`, a schema, message or named type of that name `schema.duplicateName`, and `:Failure` or `:Record` as the
  target of a cast or check or as the type of a parameter, field or element as well as details that are known to be neither a Map nor a Record
  `validate.invalidTypeConstructor`; **Since: Unreleased** — failures.
- `validate.exportedCall` (a script that calls an [exported function](Language.md#exported-functions), which only the application
  calls, located at the call); **Since: Unreleased** — exported functions.
- `validate.undeclaredExtension` (a call or test of an extension that no imported schema
  [declares](Language.md#undeclared-extensions), located at the call); **Since: Unreleased** — imports.
- `validate.unknownImport`, `validate.importNotOpen`, `validate.invalidImport` and `validate.conflictingImport` (an
  [import](Language.md#import-errors) that brings nothing, located at the item or word that is wrong). An error in a list of the host has the
  source `imports` or `open` and the place in the list as its line; so has a `parse.syntax` in one. One in a
  [set of imports](Language.md#sets-of-imports) stands at the entry in the schema source; **Since: Unreleased** — imports.

A validation may also find warnings, which never keep a script from compiling. Each finding has its severity, `error` or `warning`, in
`GesDiagnostic.Severity`; only the [message checks](Language.md#message-checks) can have the one or the other, as the embedding chooses. The warnings stand among the errors in the
[order of the findings](#order-of-the-findings), and `GesProgramBuilder.Warnings` (Swift `warnings`) gives those of the last validation alone,
also after a failed compilation. The warning codes are `validate.handleTypeNotEnumerable`, a store read of a type the
host did not name as enumerable ([Host runtime](HostRuntime.md#stores)), located at the read, and
`validate.unreachableStatement`, a statement after `accept` or `reject` in the same block of a
[change request handler](Language.md#change-requests), located at that statement;
**Since: 0.7.0**; and those of the [message checks](Language.md#message-checks), `validate.unreachableHandler` and `validate.undeliverableSend`, a
handler no message reaches and a message literal nothing takes, which are errors at the level `error`, and `validate.unfollowedSend`, at that level only
and always a warning, a send whose message the compiler cannot tell; **Since: Unreleased** — message checks. The `check` and `compile` commands of both CLIs, and `run` for the sources it compiles without
`--scenario` and `--interactive`, print them to standard error as `path(line,column): warning code: message`, also with
`--quiet`, and keep the exit code; **Since: Unreleased** — warnings of the CLIs.

Documents use the `document.*` codes of [Documents](Documents.md#errors), in a [validation](Documents.md#all-errors) in the phase `document` or, against a schema,
`schema` (**Since: Unreleased** — the phase), and stores the
`store.*` codes of [reading a store](Documents.md#reading-a-store); **Since: 0.7.0**
— stores.

A script without an error of the validation fails to compile for two reasons only: a
[limit of the whole Program](BinaryFormat.md#numeric-limits), `compile.numericLimitExceeded`, whose numbers exist only in the finished
code, and its [inline assembly](InlineAssembly.md), `compile.invalidAssembly` for a wrong instruction or operand and
`compile.unresolvedSymbol` for a name that no operand can mean. `compile.invariantViolation` reports a defect of the compiler
itself, also where the finished Program does not pass its own validator; no source may cause it. **Since: Unreleased** — the other `compile.*` codes became errors of the validation.

## Compiler diagnostic collection

> **Since: 0.5.0**

> **Since: Unreleased** — one validation of all rules, its order and hidden findings.

A validation (`Validate`, Swift `validate()`, of `GesProgramBuilder` or [`GesScriptValidator`](PublicApi.md#script-validator)) reports every error and warning of the host's lists and of all sources in one
list. It has every rule of the parser, the imports, the declarations, the calls and the types, applies each also beside
errors of another one, and has no limit on the number of findings. A compilation validates first and fails with all errors of this list.

Parsing goes on behind a `parse.syntax` error: at declaration level at the next `module`, `constant`, `record`, `predicate`, `function` or `on`
keyword or, behind a failed import, at the next `import` that starts a line or follows a `;`, inside a block at the next statement separator
(`;` or a line break), or at the block's closing brace. A block left open at the end of input reports the missing brace and the failed closing
of its declaration. `parse.sourceNestingExceeded` ends the parsing of that source, after the syntax errors already found in it; the next
source is parsed as usual. An import with a syntax error reports only that.

Lowering stops at the first `compile.*` diagnostic.

### Order of the findings

1. The findings in the host's `open` list and then those in its standard [imports](Language.md#imports-of-the-host), in the order of each list. One
   inside a schema, at an entry of a [set of imports](Language.md#sets-of-imports), stands behind those of the text of the host that first names it.
2. Then source by source in input order, and within a source by start position.
3. At one position errors come before warnings, then `parse` before `validate`, then the codes and then the symbols, both in
   [scalar order](Semantics/Determinism.md).

### Hidden findings

A finding that another error may have caused is left out, because it would vanish with the repair of that error. Everything else is reported. Leaving out a
finding is never an acceptance: the error that hides it always stands in the list.

A **broken part** is what the parser could not read: a whole declaration, or a statement inside one that is otherwise sound. It **may declare** its first
two names, of which the first may be a misspelled keyword, each `$name` in front of `be`, and what stands behind each declaration keyword in it, because an unclosed brace
swallows the declarations behind it. Where such a keyword has no name behind it, any declaration of its kind may be there. A name it merely uses counts for nothing.

- **H1: names of broken parts.** A missing function, predicate, constant, record type, handle type or extension function, or an overload with other labels, is not reported when a broken
  part of any source may declare that name. A variable is not reported when a statement of the same declaration that does not parse
  names it or may bind any name, or when the declaration or its neighbour is broken and binds the name elsewhere, so that a
  missing or additional brace may have moved the binding.
- **H2: messages of broken parts.** Beside a syntax error no `validate.unreachableHandler` is reported, because the broken part may send any
  message. `validate.undeliverableSend` is left out when a broken part names the message, stands right behind its name, so that its arguments may be there, or
  has an `on` without a readable handler. This holds at every
  [level](Language.md#message-checks) and with any imports: the other sends are judged beside a syntax error.
- **H3: the end of a broken declaration.** In a declaration with a broken statement, or next to a broken declaration, nothing is reported that depends on
  all its statements: a missing decision of a change request handler, an unreachable statement, the result of a
  predicate, a [cycle](Language.md#functions-and-predicates) through it, the draw of a routine that a change request handler calls and an unfollowed
  send, whose name a lost statement may bind to a message. The other
  rules hold for its other statements.
- **H4: failed imports.** An import that fails for a type or handle type hides missing types and handle types, one for an extension the missing extensions, one for a module or a set of imports
  all three and messages. A failed `inbound` import hides `validate.unreachableHandler`, a failed `outbound` one `validate.undeliverableSend`. An import that cannot be read, or a broken line
  above the declarations, hides all of this. Where a text of the host's lists cannot be read, it might open what a source imports, so `validate.importNotOpen` of the sources
  is left out, and with one in the `open` list `validate.conflictingImport` of the sources too, since an entry may give a message its form.
- **H5: unknown values.** What is unresolved has no known type, so nothing is reported about how its value is used: a missing function gives any value, a field of
  an unknown type may be a Boolean.

A name declared twice is reported once, and calls are judged against the first declaration. A repeated or misspelled label or name is reported by
its own rule only.

### Places

Every implementation reports the same ordered severities, phases and codes for the
same sources, and each finding starts and ends at the same source lines and
columns. A diagnostic points at the most specific source construct that causes it:

- a syntax error at the offending token, which for an invalid constant
  initializer is the constant name and for a type name that starts no
  constructor is the type name;
- `parse.sourceNestingExceeded` at the first expression, pattern or statement
  body that exceeds the limit;
- a repeated or misspelled declaration at that declaration, parameter, field,
  argument, `if let` condition or binding, and a shadowing binder at the binding
  construct, such as its selector or loop;
- a resolution, arity, predicate or type-constructor error at the call,
  predicate test, constructor or reference;
- `validate.cyclicCallGraph` once for each group of routines that all reach each other, at the earliest declaration of the group;
- `validate.forbiddenInChangeRequest` for a draw in a called routine at the first draw there;
- `validate.undeliverableSend` for a message that a [guard](Language.md#guarded-sends) names at the whole test;
- `compile.numericLimitExceeded` at the declaration that passes the limit, or at the Program's first source for a limit of all
  declarations together;
- `compile.unresolvedSymbol` in [inline assembly](InlineAssembly.md) at the name or call that is not found;
- `compile.invalidAssembly` at the operand when it is not a name or literal of the form the instruction takes, is out of range, or
  names no known type, unit, series or pattern; at the block for an error of its result or at its exit, such as an output that is not
  set on every path; and at the instruction or label for every other error, such as an unknown instruction or label, a wrong number of
  operands or a write to an outer binding.

Diagnostic messages are not part of that contract.

Every existing `GesProgramFormatErrorCode` maps losslessly to
`decode.<lowerCamelErrorCode>`, for example `InvalidMagic` maps to
`decode.invalidMagic`. The format exception keeps byte offset, section type, and
entry index as its specialized structured fields as well.

Linking uses `link.requiredRegisterCountExceeded`,
`link.requiredCallStackDepthExceeded`, `link.invalidExtensionReference`,
`link.missingExtension`, `link.missingExternalTypeConstructor`,
`link.mismatchedExternalTypeConstructor`, `link.cyclicCallGraph`, and
`link.invalidProgram`; **Since: 0.7.0:** `link.missingHandleResolver` (the
Program reads the state, or an [id of several values](Schemas.md#ids-of-several-values), of a handle type without a
registered resolver) and
`link.mismatchedHandleType` (the registered handle type's link hash differs from the
Program's), both with the handle type name in `symbol`. **Since: 0.7.0:**
`link.mismatchedStoreType` (the Program declares an internal handle type that a loaded
Program declared differently, whose entry size is below its complete key, or whose name a handle resolver of the host already owns;
[Host runtime](HostRuntime.md#internal-stores)) with the Program's module name in
`programName`. **Since: 0.7.0:** `link.invalidChangeRequestHandler` (the Program has a
[change request handler](Language.md#change-requests) for a type without a source on the host
that takes change requests: an internal type, a type without a source, or a read-only source
without a participant) with the Program's module name in `programName`. `link.initializationQueueFull` rejects loading when the
host cannot enqueue the instance's initialization snapshot. It carries the
Program's module name in `programName`; its atomicity and retry rules are defined
in [Host runtime](HostRuntime.md#loading-and-startup).

**Since: Unreleased:** preparing an exported function for [calls](HostRuntime.md#function-calls) fails with
`link.missingExportedFunction` (the Program exports no function of that name and those labels) or `link.functionNeedsHost`
(the function needs a host, but a caller without one prepares it; the place is that of the first cause), both with the signature ID in `symbol`, or with one of the
codes of a missing import or of a resource above.

### Link call sites

> **Since: 0.5.0**

A link failure carries a non-empty ordered list of diagnostics; its first one is
the failure's diagnostic. A failure of an import that the source calls
(`link.missingExtension`, `link.missingExternalTypeConstructor` and
`link.mismatchedExternalTypeConstructor`) has one diagnostic per call site, each
with the same code, message and `symbol` (the signature ID, such as
`navigation.nope(x)`) and the `sourceLocation` of that call. The call sites are
the instructions that use the import's binding (`CallExternal` for extensions,
`CreateExternalType` for external type constructors); the shortest SourceMap
entry covering an instruction gives its source range, so a call site is the
call expression: a call without arguments ends at its name, and a test
`value is :sensor.visible` ranges from its operand to that name. Equal ranges count once, ordered by source ID, start and
length. The location takes its source name, source ID, line and end line from
the SourceMap and its Unicode-scalar columns from the SourceArchive; without a
SourceArchive the columns are absent. Without a SourceMap, or when no
instruction maps to the source, the failure has a single diagnostic without
location. `link.missingHandleResolver` has one diagnostic located at the first
instruction that reads the type's state or id of several values, found the same way. Every other link
failure has a single diagnostic without location.
The message names the import, for example
`Unknown extension :navigation.nope(x)`.

Runtime uses these stable codes:

- `runtime.vmStateConflict`, `runtime.preparationFailed`,
  `runtime.instructionPointerOutOfRange`, and `runtime.illegalOpcode`;
- `runtime.registerOverflow`, `runtime.callStackOverflow`,
  `runtime.randomStackUnderflow`, and `runtime.randomScopeImbalance`;
- `runtime.invalidRecordConstructor`, `runtime.invalidExtensionBinding`,
  `runtime.invalidExternalTypeBinding`, `runtime.invalidMessageShape`, and
  `runtime.invalidSeriesKind`;
- `runtime.unhandledFailure`, `runtime.nativeHandlerFailure`,
  `runtime.publishSinkFailure`, and `runtime.storeListenerFailure` (**Since: 0.7.0**);
- `runtime.extensionCallFailed`, `runtime.externalConstructorFailed`, and
  `runtime.externalFieldAccessFailed`;
- `runtime.handleResolveFailed` (a handle resolver threw a non-fatal error or
  returned no valid version for a ref), `runtime.invalidHandleState` (its answer
  gives no single result, does not fit the state schema, or lacks or has a version
  the type does not allow) and `runtime.handleVersionMismatch` (a passed or computed
  version differs from the carried one), each with the handle's text form in
  `symbol`. A store read gives `runtime.handleResolveFailed` with `@` and the type
  name in `symbol` when the source fails to list or enumerate the store, lists a
  missing handle or one of another type or root, lists a handle twice or out of key
  order, or when a commit ended the enumeration it still reads
  ([Stores](HostRuntime.md#stores)); a state read without a registered resolver, which only a read without a
  static handle type reaches, gives `nothing` instead; **Since: 0.7.0**.
- `runtime.handleNotVisible` (a resolver answered that the asking party may not see
  the object) reaches only the host observer, with the handle's text form in
  `symbol`; the read yields `nothing` as for a missing state and the handler
  continues; **Since: 0.7.0**.
- `runtime.internalHandleOutbound` (a published or outbound scheduled message holds a
  handle of one of the host's internal types; the send fails and ends the handler), with the
  message name and the argument's label, or its zero-based index without one, joined by `.` in
  `symbol`;
  **Since: 0.7.0** — transactions.
- `runtime.invalidTransactionKey` (the key of a `transaction keyed by` block is neither a Text
  of 1 to 128 UTF-8 bytes nor an integral unitless Number in the Int64 range; the handler stops
  before the block begins); **Since: 0.7.0** — transaction keys.
- `runtime.functionNeedsHost` (a function called without a host read what only a host knows, with the handle or the type in
  `symbol`), `runtime.functionWithoutContext` (a function that sends was called without a context) and
  `runtime.functionBusy` (the caller is running another call, or the host executes something) and `runtime.functionNotReady` (the host is not ready, or
  the program has not initialized or is detached), all with the signature ID in `symbol`, and `runtime.functionLimitReached` (a limit ended the call,
  with its name, such as `MaxExecutionSteps`, in `symbol`). They reach the application in the result of a
  [function call](HostRuntime.md#function-calls); **Since: Unreleased** — exported functions.

`runtime.randomStackUnderflow` reports an attempted pop across an active runtime
boundary, while `runtime.randomScopeImbalance` reports scopes left open by a
successfully returning native or extension callback. Exceeding
`MaxRandomScopeDepth` is a runtime-limit event rather than a diagnostic. New
codes may be added; an existing code must not be repurposed.

If an extension callback fails, random-scope cleanup still restores its parent
stream, but must not replace the callback's original failure diagnostic with a
scope-cleanup diagnostic.

An extension function, external-type constructor, or external-value field
accessor may throw `GesExtensionFaultException` to deliberately
report a defined failure with its own caller-chosen code, message, and optional
symbol; that code must not use the reserved `runtime.` prefix and is therefore
never one of the codes enumerated above. Any other exception from the same
boundary is unanticipated and is reported with the matching
`runtime.extensionCallFailed`, `runtime.externalConstructorFailed`, or
`runtime.externalFieldAccessFailed` code instead. Both outcomes end only the
current handler; the host remains reusable for subsequently enqueued messages,
as for any other runtime error. Neither ever evaluates to `nothing`.

Native handlers may likewise deliberately report a caller-chosen fault with
`GesExtensionFaultException`. Unanticipated native-handler exceptions
use `runtime.nativeHandlerFailure`.

## Transport and execution

Exceptions are only the C# transport mechanism. `GesCompileException`,
`GesProgramFormatException`, and
`GesDynamicLinkException` expose portable diagnostic data; callers
must branch on phase/code rather than exception message or CLR subtype details.
`GesDynamicLinkException.Diagnostics` and Swift `GesDynamicLinkError.diagnostics`
hold the [call-site diagnostics](#link-call-sites); `Diagnostic`/`diagnostic`
is their first one.

Runtime handler failures abort and reset only the failing handler. Remaining
handlers from the immutable subscription snapshot continue in deterministic
order. The observer receives every runtime diagnostic. The execution result has
state `RuntimeError` and carries the first handler diagnostic observed during
that pump call. Successful, paused, and runtime-limit results carry no
diagnostic.

For handler diagnostics, the Host and VM fill missing `programName` and
`handlerName` from the active Program and handler before reporting the error,
including failures during VM preparation and native callbacks. Native handlers
have a dispatch signature but no owning Program, so they supply `handlerName`
without inventing a `programName`.
Context already supplied by the diagnostic is preserved independently for each
field. The original diagnostic remains immutable; unavailable context stays
absent.

A publish-sink exception remains a rejected outbound attempt: local dispatch is
unchanged, the observer receives `runtime.publishSinkFailure`, and the sink
failure alone does not turn the execution result into `RuntimeError`. A store
listener's exception (**Since: 0.7.0**) likewise leaves the commit and the sends it fires unchanged;
the observer receives `runtime.storeListenerFailure`
(specs/HostRuntime.md#store-listeners).

Diagnostics are allocated only on error paths. Successful queue dispatch,
handler selection, VM stepping/resume, and execution-result creation retain the
zero-allocation hot-path contract after warmup.

## Conformance expectations

Portable Markdown/YAML error expectations match `phase` plus `code` and may additionally
match symbol/source/program/handler fields. `messageContains` is forbidden.
Runtime steps use `expectedRuntimeDiagnostics` in observer order. Human-readable
messages and technical details are deliberately excluded from pass/fail rules.

Initialization safety-limit failures expose `runtime.initializationLimitReached`
in StartResult, with the instance context when available. Limit name and bound
remain structured runtime-limit observations. Ordinary init faults preserve their
original runtime phase/code. The owning lifecycle rules are in HostRuntime.
