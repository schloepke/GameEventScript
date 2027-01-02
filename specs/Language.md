<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Game Event Script language specification

> **Since: 0.1.0**

Game Event Script (GES) is an event-oriented scripting language for deterministic
game logic. A source declares records, predicates, functions, and message
handlers. Handler execution can enqueue local messages or publish messages to
the host's outbound boundary.

This document is the normative language definition. It specifies accepted source
text, declarations, static semantics, evaluation, and script-visible values.
Exact Unicode rules belong to [Text semantics](Semantics/Text.md), numeric rules
to [Number semantics](Semantics/Numbers.md), and seeded randomness, iteration,
equality, and stable ordering to [Determinism](Semantics/Determinism.md). Host
loading, scheduling, queues, sinks, and observation belong to
[Host runtime](HostRuntime.md). Bytecode lowering is not part of source-language
meaning and is specified separately in [Bytecode](Bytecode.md).

## Contents

- Source compatibility across releases
- State ownership
- Program structure
- Lexical rules
- Messages and dispatch
- Statements
- Expressions and operators
- Types and values
- Collections and selectors
- Randomness, dice, and series
- Extensions
- Static errors and execution limits
- Normative grammar

## Source compatibility across releases

The following guarantees apply from release 1.0 onward, within one major release
line. They do not freeze the current 0.x language. A later compatible compiler
must continue to accept previously valid source under equivalent compiler options
and native stores, preserving its defined meaning. Additions must not silently
reinterpret existing valid source. Incompatible language changes require a major
release under the [version policy](../docs/guide/distribution/Packages.md#version-policy).

Compatibility preserves defined values, control flow and observable native effects,
including calls whose results are unused. Message ordering is owned by
[Host runtime](HostRuntime.md#compatibility-of-message-behavior), conversions by
[Numbers](Semantics/Numbers.md#conversion-compatibility) and
[Text](Semantics/Text.md#conversion-compatibility).

Recompilation need not produce identical instructions, register allocation or
binary bytes. Optimizations may change random consumption and executed opcode
counts as qualified in [Determinism](Semantics/Determinism.md#compatibility-and-recompilation).
Those exceptions do not authorize independently removing or reordering observable
native effects or message operations. Implementations may correct behavior that
violates the owning specification; such fixes are not permission to change the
contract itself. Previously invalid source has no acceptance guarantee.

## State ownership

> **Since: 0.7.0** — transactions and stores

Script bindings and data values are immutable. A script changes state in exactly
one way: a [transaction](#transactions) writes the entries of a store its host
[owns](#ownership) through a writable source, such as the
[internal stores](#internal-stores) its Program declares with `handle`. The host
keeps its own stores across handlers and detaches, applies each block atomically
and counts their bytes ([Host runtime](HostRuntime.md#storage)); a writable native
source takes what a block commits. There is no assignment, no mutable collection
and no other script-owned storage.

The embedding application owns every other mutable game state and all
persistence, the host's stores included: it reads them through the host and
decides whether and how to save them. Native message handlers and extensions may
change application state under the embedding's own contract. Script immutability
does not imply that native calls are pure. External field access still obeys the
per-handler logical-value stability required by the
[External-type API](PublicApi.md#external-type-api); mutating application state
does not relax that requirement.

A transaction block is atomic: it writes the types of at most one source, the host's own storage or one
writable native source, and commits all or nothing (`#severalSources`, [Sources](HostRuntime.md#sources)). The runtime provides no
transaction or rollback guarantee for application state changed by native
callbacks. The embedding defines synchronization, failure recovery and
persistence for that state while respecting the host's serial execution
contract. Reproducibility remains subject to the inputs and native behavior
required by [Determinism](Semantics/Determinism.md).

## Program Structure

A compilation unit consists of one or more source documents. Each source contains
an optional module declaration, [imports](#imports) and top-level declarations:

```ges
module battle

constant $startingHp be 100

record :Unit as {
  hp: :Number clamped between 0 and maxHp,
  maxHp: :Number
}

predicate alive(_ unit) be unit.hp > 0
function missingHp(_ unit) be unit.maxHp - unit.hp

on Damage(unit, amount) {
  if unit is alive {
    emit Damaged(unit: unit, amount: amount)
  }
}
```

Top-level declarations are:

- `constant $name be scalarLiteral`
- `record :Name as { ... }`
- `handle @Name of :Record with id ...` and `handle @Name of :Record keyed by @Root ...`
  ([internal stores](#internal-stores))
- `predicate name(...) be expression` or `predicate name(...) { ... }`
- `function name(...) be expression` or `function name(...) { ... }`
- `export function name(...) be expression` or `export function name(...) { ... }` ([exported functions](#exported-functions))
- `on Message(...) { ... }`
- `on Message as localName { ... }`
- `on initialization { ... }`
- `on undeliverable as localName { ... }`
- `on changeRequest(request) for @Type { ... }` ([change requests](#change-requests))

A source has at most one module declaration, before every other declaration; a
later or repeated `module` is a `parse.syntax` error at that keyword. The module
declaration is metadata and does not create a namespace. Definitions
from every source in one compilation unit share compilation-unit scope and may
refer to one another independent of source order or alphabetical name order.
This includes callable bodies constructing records and record field expressions
calling other constructors or callables. Functions and predicates share
one callable namespace. Records use a separate type namespace because their
source references are prefixed with `:`. Multiple handlers for the same endpoint
are allowed and retain their source registration order. When no non-empty module
name is supplied, the compiler derives a deterministic anonymous Program name
from the complete compiler output. Module identity does not change expression
semantics.

Constants are immutable compile-time names rather than runtime storage. There are
no global variables. Each handler or callable invocation receives fresh
parameters and locals. State that outlives a handler exists in the
[internal stores](#internal-stores) a `handle` declaration creates and a
[transaction](#transactions) changes, in messages, or in host-provided
facilities outside this language.

### Imports

> **Since: Unreleased**

An `import` brings declarations of [schema sources](Schemas.md) into a compilation. Imports stand after the `module` declaration, if there is one, and
before every other declaration:

```ges
module ai.carrier

import engine.damage
import :SensorContact, @Target from engine.perception
import :navigation.core
import inbound DamageEvents leading (drone)
import outbound LocomotionCommands
```

The embedding gives the compiler one [schema set](PublicApi.md#programbuilder); the compiler reads no files, and an import never names one. Spelling
decides what a name means:

| Import | Brings |
| --- | --- |
| `engine.damage` | the schemas, projections, handle types and extension declarations of the [module](Schemas.md#schema-modules), its [external types](Schemas.md#external-types) included, without its messages |
| `:SensorContact` | the schema or projection, and every schema its fields reach, the details of failures included; no handle type |
| `:Route` | the [external type](Schemas.md#external-types), and every external type and schema its fields and constructors name, with what those reach; no handle type |
| `@Target` | the [handle type](#handles) with its state and projections, the schemas they reach, and its root types |
| `:navigation.core` | the functions and predicates that [`extension` blocks](Schemas.md#extensions) declare in exactly this namespace |
| `inbound Hit` | a message the host delivers |
| `outbound Ping` | a message the host accepts, by `emit` and `publish` alike |

- `from` with a module takes the names from that module only; without it they are found in the whole set. A source without `module` has its
  declarations imported by name, without `from`. A module does not include the ones below it: `engine` is not `engine.damage`.
- One import names one module, or a list of types, handle types and extension namespaces, or a list of messages with one direction. A list
  continues on the next line after a comma. The import ends with its line or a `;`.
- A message set stands for each of its messages; a set with parameters is the one message that carries them. One message may be imported in both
  directions.
- [Modules of GES](Schemas.md#modules-of-ges), `ges.geometry` and `ges.host`, need no schema set. A name without `from` is searched in the set first and then in them.
- An import of a message or an extension namespace brings no types: a script that names `:DamageKind` imports it or its module.
- [Added fields](Schemas.md#added-fields) belong to what is brought.
- Networks, abstract schemas, tag sets, named types and constants cannot be imported. A module import skips them.

`import`, `inbound`, `outbound`, `partial`, `leading` and `by name` are contextual words: they are keywords in an import only, and names elsewhere. `inbound`
and `outbound` are a direction only before a message name or a sigil, so a module may be called `inbound.core`. An import after another declaration is
`parse.syntax` at that `import`.

**Scope.** An import holds for the whole compilation, all joint sources included, as records and functions do. A repeated import has no effect.
The declarations of an import are known by their name alone, and the module plays no part afterwards.

**What an import does.** Types and handle types become names of the script. How a script uses a schema type is defined in
[schema types in scripts](Schemas.md#schema-types-in-scripts), an external type under
[external types in scripts](Schemas.md#external-types-in-scripts), a handle type under [handles](#handles). Extension
declarations say what a script may [call](#undeclared-extensions). Messages say what the compilation exchanges with its host; the
[message checks](#message-checks) tell which handlers and sends do not fit them, also where nothing is imported. An imported name clashes with a script's own: a record with the name of an imported type is
`validate.duplicateType`, located at the record. So is a type that both the schema set and a module of GES bring, located at the import of the
module. An internal store `handle @X` beside an imported `@X` is
`validate.invalidHandleDeclaration`. Handlers of imported messages, and functions that are called like a declared extension function, do not clash.

Importing `:UnitDisplay`, a projection, alone makes the type known, but it does not tell the host how to project: `x as :UnitDisplay` projects
another Record only on a host that has a resolver for a handle type with that projection
([projections](#projections)). Importing `@Unit` brings both.

**Scripts and schemas are enough.** Compiling and checking need no host and no registry of extensions, whatever is imported. A registry is
needed to link and run a Program. External types, handle types and extensions reach a compilation in no other way than by an import.

**The Program** keeps no trace of imports. A source that compiles without an import gives the same Program with it, apart from the debug sections
that describe its text (SourceMap and SourceArchive) and two effects of a handle type: a member read behind a field of that type becomes a typed read of its state, and
`value as :P` names the first known handle type with the projection `:P`. Whether an import stands in a source or comes from the host makes no
difference, and neither does the order of imports.

#### How the host delivers a message

An import of inbound messages says how the host delivers them, because another host may do it differently:

- `leading (drone, by)` names arguments the host puts before the declared ones: `Hit(part, damage)` arrives as `Hit(drone, by, part, damage)`. They
  are labels without a type. One that the message declares itself, or a repeated one, is `validate.invalidImport`.
- `partial` says that the host reads the labels of each handler and sends it a message of just these. A handler is then reached when each label it
  names is one of the message or of the `leading` ones, in any order and number.

```ges
import inbound PartEvents partial leading (entity, part)
```

Both hold for every message of the import and stand in this order. They describe the host and change no dispatch: a handler still gets only a
message of its exact [signature](#messages-and-dispatch). Outside an inbound import they are `validate.invalidImport`.

#### A message with any arguments

`by name` behind the names of an outbound import says that the host takes these messages by their name alone, with whatever arguments, as a
handler `on ConsoleOut as message` does. A schema cannot declare that, because each message lists its arguments:

```ges
import outbound ConsoleOut, ConsoleErr by name
```

It holds for every message of the import, stands before `from`, and only turns off the check of the labels of a [send](#message-checks). A message
imported with it and without it is taken by name; the two do not conflict. In another import than an outbound one it is
`validate.invalidImport`.

#### Imports of the host

The host may give *standard imports*, spelled like an import without the word `import`. They count as if every source had written them. An error in
one is reported at source `imports`, its line being the place in the list. An entry may be the name of a [set of imports](#sets-of-imports).

#### What is open

The host may also list what sources import themselves, in the same spelling. Without a list everything in the set is open, and the modules of GES are,
unless a standard import names a [set of imports](#sets-of-imports), which then says what is open; an empty list opens nothing. Standard imports are not bound by the list.

- An entry opens exactly what the same import brings: a module its types, handle types and extensions, not its messages; `:X`, `@X` or a
  namespace that alone, with what it reaches. An import is open when everything it brings is open or imported by the host.
- Messages are opened with their direction, `inbound DamageEvents`. An entry without one is `validate.invalidImport`, as an import is.
- Where an entry says `partial`, `leading (...)` or `by name`, an import of the message takes that without writing it. One that writes another
  `partial` or `leading` is `validate.conflictingImport`. Where the entry says none of them, the import decides.
- An error in an entry is reported at source `open`, its line being the place in the list.

An import of something closed is `validate.importNotOpen`. Its text repeats what the source wrote and nothing more. No diagnostic of an import in a
source names a declaration that is neither open nor imported: suggestions choose among the others. The list keeps scripts within what a host offers them; it
is no protection, since linking decides what a Program can reach.

#### Sets of imports

The schemas may name what a host imports and opens, in an [`imports` block](Schemas.md#sets-of-imports). Wherever the host gives an import, a name
without a direction that is such a set means the set, also with `from` its module: `DroneScripts` or `DroneScripts from game.scripts`.

- A set among the standard imports stands for its entries, those of the sets it includes too. The Program is the one of the same imports
  written out.
- **What is open** follows from the first of these that applies:
  1. The host gives a list. It alone counts, also an empty one, and what the sets open is not even read.
  2. Standard imports name one or more sets. Together the sets open what their entries after `open` name, and everything else is closed, all of it when
     none has such an entry.
  3. Otherwise everything is open.
- In a list of the host, and after `open` in a set, the name of a set opens what that set imports; what it opens itself does not count there.
- Errors in the entries of a set have the codes below and stand in the schema, at source, line and column of the entry, once however often the set is used.
- A script cannot name a set. That is `validate.invalidImport`, and only where the host names the set or everything is open its text says that a set is for the
  host; otherwise the error is that of an unknown name.
- A set has no direction (`validate.invalidImport`), and `from` another module than its own is `validate.unknownImport`.

#### Import errors

| Code | When |
| --- | --- |
| `validate.unknownImport` | the set has no such module or name, `from` names another module than the one that has it, or neither the set nor, without one, a module of GES has it |
| `validate.importNotOpen` | the set has it, and the host does not open it |
| `validate.invalidImport` | a message without a direction, a direction before anything else, a kind that cannot be imported, a module that has only messages, a [set of imports](#sets-of-imports) with a direction or in a script, `partial` or `leading` outside an inbound import, `by name` outside an outbound one, or a wrong `leading` label |
| `validate.conflictingImport` | one message inbound with different `leading` lists or only once with `partial` |

Each is located at the item, one in a set of imports in its schema, a wrong module of `from` and a misplaced `partial`, `leading` or `by name` at these words. An import with an error in one item
still brings the others. What the faulty item could have brought is [not reported again](Diagnostics.md#hidden-findings) where the sources use it.

#### Undeclared extensions

Every call of an [extension](#extensions), and every test with `is`, in inline assembly too, needs an imported declaration with its namespace, name and
argument labels. Otherwise it is `validate.undeclaredExtension`, located at the call, with its signature as the symbol, such as
`navigation.core.distance(_,to)`. This holds with and without schemas and imports. An import in one of several joint sources counts for all, and whether the
declaration is a function or a predicate makes no difference. The extensions of GES are declared by its modules: [`ges.geometry`](PublicApi.md#geometry-library)
or `:geometry`, and [`ges.host`](#standard-host-library) or `:host`.

The text tells the way out:

| Case | Text after `No declaration has the extension :nav.distance(_, to).` |
| --- | --- |
| an imported declaration is [close](#the-closest-declaration) | `The closest is :nav.distance(from, to).` |
| the name is declared and open, but not imported | `game.navigation declares :nav.distance, but it is not imported.` |
| none of these, or the declaration is [not open](#what-is-open) | `A schema declares it, and an import brings it.` |

The error comes with the other [validation errors](Diagnostics.md#compiler-diagnostic-collection). A name that is spelled wrong or repeats a label has only the error for
that.

#### Message checks

A program exchanges with its host only what its imports, those of the host included, bring: a schema declares the message, and an inbound or an
outbound import brings it. The validation judges every handler and every send against that and against the messages of the program itself, also
beside errors and also without any import. Joint sources are one program: an import or a message of one counts for all.

| Code | When | Located at, with the symbol |
| --- | --- | --- |
| `validate.unreachableHandler` | no message reaches a handler | the handler, its signature, or its name with `as` |
| `validate.undeliverableSend` | nothing takes a message the program sends | the message, its signature |
| `validate.unfollowedSend` | a send whose message the compiler cannot tell, only at the level `error` | the sent name, with it as the symbol, or the sent value without one, in inline assembly the instruction |

The embedding chooses the level (`GesProgramBuilder.WithMessageStrictness`, the option `--messages` of the CLIs, `messages` in
[build files](Build.md#checked-messages)):

| Level | Unreachable handlers and undeliverable sends | Programs with `parse` or an unfollowed send | Unfollowed sends |
| --- | --- | --- | --- |
| `off` | not judged | | not judged |
| `warn`, the default | warnings | their handlers are not judged | not reported |
| `error` | errors | judged like every other program | warnings |

The level changes neither the places, symbols and order of the findings nor a byte of the Program. A finding that an error may have caused is
[left out](Diagnostics.md#hidden-findings) at every level. `Main` is a message like any other: a tool that sends it declares and imports it.

**A handler** `on Hit(labels)` is reached when an inbound message has this signature, its `leading` labels in front, or is `partial` and has each label the
handler names, or when a message or handler literal of the program has this signature. `on Hit as message` is reached by any of these with the name.
Every literal counts, wherever it stands and whether or not it is sent: in a handler, a function, an exported function, a list, an argument, `:Message(...)`,
`:Handler(...)`, `:HandlerSet(...)` and inline assembly. A test such as `message is Hit(part)` is none, unless it [guards a send](#guarded-sends). Two kinds are never judged: `initialization` and
`undeliverable`, and [change request handlers](#change-requests).

At the level `warn` no handler is judged in a program where a message may arise that stands nowhere in its sources, since a wrong warning is worse than a missing
one. At `error` such a message has to be declared and imported inbound too. That is a program that

- contains `parse` or `parse strict`, or `ParseLiteral` in inline assembly, whatever the text is, or
- sends anything but a message literal, a followed name or a [guarded name](#guarded-sends): a parameter, the result of a call, a choice, a read, `:Message(value, tags)`, or a register in inline
  assembly. A name is followed when the handler or routine binds it exactly once, by `let`, also in an `if`, to a message literal or as the message of an `on Name as name` or `on undeliverable as name` handler.
  A send of anything else is an *unfollowed send*.

**A send** is judged where `emit` or `publish` stands before a message literal, delayed, repeated, named, on a condition and in inline assembly alike. A
followed name is judged at the literal it is bound to, once however often it is sent: `let m be Hti(part: 1)` is the place of the mistake, not `emit m`. A guarded
name is judged at the tests of its guard. Something takes a message
when a handler of the program has exactly its signature or takes its name with `as`, or when an outbound message is imported [`by name`](#a-message-with-any-arguments) or accepts its labels by the rule of the
[lenient read](Schemas.md#lenient-read): they stand in the declared order, and only optional arguments and those with a default are left out. `undeliverable` takes nothing, and tags
play no part. For a message set with parameters the arguments of its envelope message are judged, not the message it carries. An unfollowed send is not judged: at the level
`error` it is `validate.unfollowedSend` instead, a warning, because nothing shows that something takes its message.

##### Guarded sends

A test tells which messages a name can hold, so a relay may check what it passes on:

```ges
on Relay(message) {
  if message is Hit(part) or message is Gone(_) { emit message }
}
```

A send of a plain name is guarded when an enclosing `if` proves signatures for this name in its first body. A condition proves

- the signature of `name is Hit(labels)`, and of `name is Hit` the empty one;
- with `or` those of both sides, when both sides prove one for the name;
- with `and` those of the side that proves one, the left one's when both do.

Parentheses change nothing, and conditions separated by `;` count like `and`. Of nested `if`s the innermost that proves something for the name counts. Nothing
is proved by `is not` and `not`, in the `else` branch and its `else if`s, by `type of name in ...`, by a variable that holds the result of a test, by the condition of a choice, or for
another name with the same message.

Each proved signature then is a message the program sends: something has to take it, otherwise the finding stands at the whole test, once however often the body sends
the name, and it reaches the handler of this signature. A test without such a send counts for neither.

#### The closest declaration

The text of an undeclared extension, of an unreachable handler and of an undeliverable send names the closest declaration, if there is one, among what is imported for the kind, in the order of the schema set, and for a send among the
handlers of the program after it: of the declarations with the same name the one whose labels need the fewest single insertions, removals and
replacements; without one a declaration of exactly this name that a source could import, with its module; then, for an extension, the same function in another
namespace; then the closest name with fewer than four changes, but only when they change at most half of the longer name's characters. Of equal ones the first wins. Without any the text
of a message check says the ways out: `This program does not send it; if the host does, a schema declares it and an inbound import brings it.`, for a send
`This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it.` No text names a declaration that is neither
open nor imported.

A compilation looks for a closest declaration, or for the closest name of an [import error](#import-errors), at most 100 times, in the order of its diagnostics. A
later text says only what needs no comparison: the declaration that is not imported, or the ways out.

The checks cannot know a message from another Program of the host, or one that the host sends without declaring it or in another form than the import says;
such a message belongs into the schemas or, as `partial` or `leading`, into the import. Sources that send messages to each other and are compiled apart need the
same, or are compiled together.

### Functions and predicates

Functions and predicates are immutable, globally named callables that compute one value. Their body is `be expression` or a
block of statements:

```ges
function damage(base, bonus as :Number) be base + bonus
predicate alive(_ unit) be unit.hp > 0

function nearest(units, position) {
  if units is empty { return }
  let sorted be units[:order by unit => distance(unit.position, position) ascending]
  return sorted[1]
}
```

> **Since: Unreleased** — blocks

A block has the scopes and limits of a handler's body and may hold `let`, [`if`](#if), [`for`](#for), `random with`,
expression statements and `asm` blocks. Its parameters are its outermost scope. [`return`](#return) ends it with its result;
`be expression` means the same as `{ return expression }` and compiles to the same instructions. The brace may stand on the
next line.

> **Since: Unreleased** — effects

Functions and predicates have no effects. They cannot

- send: `emit` and `publish` in every form, or `cancel` a send;
- `subscribe` or `unsubscribe`;
- write stores: a `transaction` block or a [verb](#transactions).

Each of these is `validate.functionEffect`, also inside inline assembly. The same holds for the computed fields, defaults and
bounds of a [record](#records-and-custom-types), which any cast or `parse` may evaluate. Sends and transactions belong into handlers, which use
what a function returns. Reading stores, random draws and extension calls stay allowed; an extension may have effects of its
own, for which the embedding answers.

Callable identity is the callable name plus its ordered external argument
labels. Functions may therefore overload a name when at least one label or the
arity differs:

```ges
function takeDamage(unit, enemy) be unit.hp - enemy.damage
function takeDamage(unit, collision) be unit.hp - collision.force
```

The calls `takeDamage(unit: hero, enemy: attacker)` and
`takeDamage(unit: hero, collision: impact)` select those two signatures
respectively. Parameter local names and declared types are not part of identity,
and there is no overload resolution by type. In particular, two `_` parameters
with different local names or types still have the same external label `_`.

Functions and predicates share one name namespace: if any function named
`takeDamage` exists, no predicate named `takeDamage` may exist, regardless of
either declaration's signature. Within one kind, duplicate signatures are
static errors.

Record identity is likewise the custom type name alone. A record cannot be
overloaded by changing its fields or constructor labels, and a script record
cannot use the name of an imported type or of a built-in type such as
`:Tag` or `:Number` (`validate.duplicateType`). The type namespace is
separate from the callable namespace, so `record :Damage ...` and `function
damage(...) ...` may coexist.

A parameter written `label` has both the external argument label and local name
`label`. `_ localName` declares an unlabeled argument with the indicated local
name. Parameters are evaluated and bound left to right. A declared parameter
type casts the supplied value before evaluation of the body; a failed cast binds
`nothing`, and a [failure](#declared-types-and-failures) stays one whatever the type. Calls must match the declaration's ordered external labels exactly.
Thus `function f(x) ...` is called as `f(x: 10)`, while `function f(_ x) ...` is
called positionally as `f(10)`. Duplicate local parameter names and duplicate
non-`_` labels are static errors. Duplicate local parameter names are rejected
with `validate.duplicateDefinitionParameter`, regardless of whether a call
precedes the definition or appears in another source document of the program.

A function may return any value. A predicate must statically produce a boolean
or `nothing`; predicate results are normalized to that three-state result.
`value is predicateName` is shorthand for invoking the unique unary overload of
that predicate name. The shorthand has no argument label with which to select
between multiple unary overloads, so such a family is ambiguous and rejected;
an explicit ordinary call selects a predicate by its full signature. Every call
receives a fresh frame. The synchronous call graph must be acyclic: direct and
indirect recursion are not part of the
language. Constructing a record, also by a cast to its type, calls its field expressions. Routines that call each other are
`validate.cyclicCallGraph`, once for each such group at its earliest declaration, whether or not the call would ever run
(**Since: Unreleased** — found by the validation).

### `return`

> **Since: Unreleased**

`return expression` ends a function or predicate with the value of the expression, `return` alone with `nothing`. Without a
`return` on its path, a body ends with `nothing` too:

```ges
function firstOver(xs, limit) {
  for x in xs {
    if x > limit return x
  }
}
```

The expression starts on the line of its `return`; a line break, `;`, `}` or `else` behind the word ends the statement. A
`return` may stand in loops, which it leaves, and in `random with`, whose random state it restores like the end of that
body, for every nested one. The expression is evaluated before that, so it draws from the innermost stream.

- A statement behind a `return` or a [`fail`](#fail) in the same block is `validate.unreachableStatement`, one error for each block.
- Every `return` of a predicate must statically give `:Boolean` or `nothing`, as its `be expression` must
  (`validate.invalidPredicate`).
- In a [transaction block](#transactions) of an exported function `return` and `fail` are `validate.forbiddenInTransaction`,
  since a block commits or is rejected as a whole; end the function behind it.
- A handler has no result: `return` in it is `validate.returnOutsideFunction`. A [change request handler](#change-requests)
  ends with `accept` or `reject`.

`return` is a word only at the start of a statement. Elsewhere it is an ordinary name, for example of a label, a binding or
a field; a statement cannot start with a binding of that name.

Where the static type of a call counts, for example as a random seed, a function has the type of its only `return
expression`. With several results, a `return` alone and an end that can be reached count as `nothing`, and the function has a
type only when all results have the same, or when each is `:Boolean` or `nothing`, which makes it `:Boolean`. The end cannot be
reached behind a `return`, an `if` with an `else` whose branches cannot reach theirs, or a `random with` whose body cannot.

### `fail`

> **Since: Unreleased**

`fail` ends a function or predicate like `return`, with a [failure](#failures): a `nothing` that carries a reason, a Tag, and
optionally details, a Map or a Record.

```ges
function route(cell, goal, grid) {
  let start be grid.cells[cell] default fail #unknownCell with [cell: cell]
  if start.blocked { fail #startBlocked }
  return start.paths[goal] default fail #noPath
}
```

`fail tag` and `fail tag with details` are statements and expressions, anywhere in the body, also inside a selector, where they
end the whole function, not one projection. Like `return`, `fail` restores the random state of every `random with` it
leaves. As a statement, the tag and the details are whole expressions, so `fail #far when d > 9 otherwise #blocked` chooses the
tag. In an expression both are single operands, so that a `default` or a choice around it keeps its meaning; a choice as its
tag starts with `when` there or stands in parentheses.

- A failure in place of the tag is passed on as it is, and `with` is ignored. Any other value that is no Tag, `nothing` among
  them, gives the reason `#invalidFailure`, so the function fails in any case.
- Details that are neither a Map nor a Record are left out; where the compiler knows such a value, it is
  `validate.invalidTypeConstructor`.
- Outside functions and predicates `fail` is `validate.failOutsideFunction`; the [constructor](#explicit-data-constructors)
  `:Failure(#tag)` gives the same value without ending anything.
- A `fail` adds nothing to the static type of its function, so a function with `return 1` and `fail #none` has the type
  `:Number`. A function that only fails is statically `nothing`. A predicate may fail; its result is then unknown.

`fail` is a word where a Tag, a name or a constant follows on its line, and inside a function or predicate also before `(` or
`when`. Everywhere else it is an ordinary name; the contextual words `then`, `between`, `where`, `from`, `at` and `named`
behind it leave it one. A function that calls or reads something named `fail` in such a place writes it in backticks.

### Exported functions

> **Since: Unreleased**

`export` in front of a function gives it to the application, which calls it like a native function
([function calls](HostRuntime.md#function-calls)) and gets its result at once, instead of sending a message and waiting for
another one:

```ges
export function damage(base as :Number, _ armor as :Number, range as :Number) {
  if range > 100 { fail #outOfRange }
  return (base - armor * 0.5) / (1 + range)
}

export function announce(_ kill) {
  emit Reward(player: kill.by, points: 100)
  return kill.level * 10
}
```

An exported function begins a script's work as a handler does, so the rule that functions have no effects does not hold for
it. Its body may hold every statement of a handler, such as sends, `cancel`, `subscribe` and `transaction` blocks, beside
`return` and `fail`. In everything else, such as labels, parameter types, scopes and its result, it is a function.
What a call needs, nothing, a context for messages or a host, follows from this code
([Program model](ProgramModel.md#exported-functions)).

A call through a host is [one transaction](HostRuntime.md#transaction-of-a-call): every block is checked when it ends and seen by what follows, but
all of them commit together when the function returns, or none if it returns a failure or is stopped. Everything it sends, sets,
cancels and subscribes [waits for that commit](HostRuntime.md#what-a-call-holds).

```ges
export function absorb(_ unit as @Unit, damage as :Number) {
  let held be damage when damage < unit.shield otherwise unit.shield
  transaction {
    subtract held from unit.shield
    subtract damage - held from unit.hp
  }
  if unit.hp <= 0 { emit Died(unit: unit) }
  return damage - held
}
```

- Scripts never call it, not in its own Program either: `validate.exportedCall`. Put what both need into a plain function and
  call that from the exported one.
- It shares the callable namespace. A plain function with its name and labels is a duplicate, one with other labels an
  overload.
- Predicates, records and handlers cannot be exported; `export` before anything but `function` is `parse.syntax`.

`export` is a word only at the top level directly before `function`. Everywhere else it is an ordinary name.

### Call graphs

Call-graph validation, static result typing through calls and resource analysis
must support acyclic chains within the portable Program limits without depending
on the embedding's native stack size. Runtime call-depth limits apply when loading and executing a Program,
not as an additional source-compilation limit.

## Lexical Rules

ASCII space and tab separate tokens. `LF`, `CRLF`, `CR`, and semicolons separate
statements where the grammar permits a separator. Inside any parentheses or
square brackets, line breaks separate nothing: an argument or parameter list, a
list, map or pattern, a selector such as `[:take highest⏎1]` and a parenthesized
expression may span lines anywhere between their tokens. Inside braces, which
contain statements, line breaks separate statements again, also when the braces
stand inside brackets. Word forms that read a word on the same line, such as
`parse strict`, keep that rule inside brackets. Outside brackets the parenthesis of a call stands on the line of its name,
so `twice` followed by `(x)` on the next line is two statements. The bracket of `:Dice[...]`, `:Bytes[...]` and
`:List[...]` may stand on the line below. Line comments
start with `//` and continue up to, but do not consume, the next logical newline.

<a id="tests-at-the-end-of-a-line"></a>
> **Since: Unreleased** — tests at the end of a line

Outside brackets the test `value is other` against an expression ends at its line,
unless the next line continues it: with `or less` or `or more`, with an operator that
joins the test to a further operand (`and`, `xor`, `=`, `<>`, `|`, `&`, `->`, `zip`,
`default`, `is`, `as`, `has`, `in`, `not in`, `starts with`, `ends with`, `when`), or
with what follows an expression in the form around it, such as a comma, `with`, the
`to` of `add ... to` or the next labeled argument of a call without parentheses. A
line that begins otherwise is the next statement, declaration or record field:

```ges
let exact be value is 2
let small be value is 2
  or less
let both be value is 2
  and other is 3
```

After the other tests and operands an operator stands on the line of its left operand,
except after [a call without arguments](#extensions); its right operand may follow on
the next line. In a record declaration, a word
followed by `:` at the start of a line names the next field, also `clamped` and `computed`.

```ges
let x be 10
let y be 20; let z be x + y // same statement separator model
```

> **Since: 0.5.0** — underscores in message and type names

Names are intentionally narrow:

- Callable names, argument labels, fields, map keys, tags, constant names, and
  extension namespace/function components start with a lowercase ASCII letter
  and continue with ASCII letters or digits. They never contain `_`.
- An argument label is such a name or one of the keyword-like words `to`,
  `transaction` (*Since: 0.7.0*), `nothing`, `pi`, `e`, `tau`, `infinity` and the prefix intrinsic names (`abs`,
  `ln`, `exp`, `sqrt`, `cbrt`, `chance`, `floor`, `ceil`, `truncate`, `rad`,
  `deg`, `wrap`, `round`, `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `atan2`,
  `hypot`, `distance`, `squared`, `length`, `normalize`, `dot`, `cross`,
  `angle`). Any other keyword, such as `empty`, `record` or `if`, followed by `:`
  is a `parse.syntax` error. A record field name in a record declaration and
  the name after `.` in member access accept the same keyword-like words, so
  `record :Shape as { length: :Number }` declares a field that `s.length` reads.
  A map literal key is always a plain name; even
  `to:` does not start a map entry. Every segment of an extension name after
  its first is a plain name or a prefix intrinsic name, so `:ns.empty(1)` is not
  an extension call; ``:ns.`empty`(1)`` is one. The first segment is any
  lowercase word except `integer` and `degree`, so `:if.empty` needs backticks
  only for its second one.
- Local binding names use that same lower-name form and may additionally end in
  one canonical derivation suffix `_0`, `_1`, and so on. Leading zeroes are
  forbidden except for `_0`; `_01` is invalid. This suffix is available only to
  variable bindings and their references, including unlabeled parameter locals,
  loop variables, and selector variables.
- Local names must resolve to a local, parameter, or capture visible at compile
  time. Callable names resolve in the program-wide callable namespace. Unknown
  names are compile errors; they do not evaluate to `nothing`.
- Message names are one or more segments joined by single `_`. Every segment
  starts with an uppercase ASCII letter and continues with ASCII letters or
  digits, for example `Fire` or `Unit_Fire`.
- Tags start with `#` and use a lower name without `_`. `#true`, `#false`,
  `#pi`, and `#infinity` are ordinary tag values.
- Constants start with `$` and use a lower name without `_`.
- Built-in and custom type names follow the same rule as message names, for
  example `:Unit` or `:Unit_Weapon`. Type references, generated collection
  forms, and type constructors use `:` followed by that name.
- Extension references use lowercase `:namespace.function` components; the
  namespace may have several, as in `:navigation.core.distance`.
- A module name is one or more dot-separated components. Every component starts
  with a lowercase ASCII letter and continues with lowercase ASCII letters or
  digits. Uppercase letters, `_`, and `-` are forbidden.

> **Since: 0.5.0** — names in backticks and keyword-like field names

A name in backticks is the plain name wherever a lowercase name stands: a
binding and its reads, a parameter, a callable name, an argument label, a record
field in a declaration and after `.`, a map key and an object-pattern key. It
lets any keyword serve as a name, such as a record field named `record` or a
local named `if`. Between the backticks stands exactly one lowercase name: a
lowercase ASCII letter followed by ASCII letters or digits, which may be any
keyword word, optionally followed by the canonical derivation suffix `_0`,
`_1`, and so on. The name obeys the rules of the position it stands in, so a
suffix is still valid only for variable bindings. A pair of backticks with
nothing, a space, an uppercase letter, `_` other than that suffix, or any other
character between them, and a backtick without a closing backtick on the same
line, are `parse.syntax` errors. A name in backticks and the plain name are the
same name: they declare and read the same binding or field. In backticks a word
is never a keyword or a contextual word, so `` `e` `` reads a binding or field
named `e` while plain `e` stays Euler's number, and `` parse `strict` `` parses
a binding named `strict`. The lexer keeps the backticks in the token's
spelling ([Syntax](Syntax.md#tokens)).

```ges
record :Shape as {
  length: :Quantity(m),
  `record`: :Number,
  half: :Quantity(m) computed by `length` / 2
}

on Start {
  let `if` be :Shape(length: 4m, `record`: 7)
  emit Done(half: `if`.half, length: `if`.length, `record`: `if`.`record`)
}
```

All of these name grammars use only ASCII characters; they do not depend on
platform Unicode classification. Source is strict UTF-8, an optional initial BOM
is removed, and only ASCII space/tab plus `LF`, `CRLF`, or `CR` are portable
whitespace/newlines. The complete normative contract is in
[Text semantics](Semantics/Text.md).

Text literals can use single or double quotes. The quote character is escaped by
doubling it:

```ges
let a be 'didn''t'
let b be "say ""hello"""
```

Text literals may contain logical newlines. Backslash has no escape meaning.
Decoded text is always a value token: quoted keywords, operators, delimiters,
and separators never satisfy grammar-token expectations. For example,
`let x "be" 5` is a syntax error, while `let x be "be"` is valid.
Tokens and keywords are case-sensitive. `of` is a reserved keyword token; it is
valid only in the grammar phrases that use it, including `min of`, `max of`,
extension argument lists, `in values of`, and dice patterns. It does not start a
list literal.

Numeric literals contain an integer part and an optional fractional part, use
`.` as decimal separator, and have no sign or exponent syntax; unary minus
supplies a negative sign. Single underscores may separate adjacent digits but
may not lead, trail, or repeat. A directly following `%` forms a percentage
literal, and a directly following unit spelling from [Quantities](#quantities)
forms a quantity literal. A percentage ends before whitespace, a structural
character or a dice `d` with a digit, a unit before whitespace or a structural
character; any other following character makes the whole word illegal, so
`5%abc` and `90°x` are no products:

```ges
let integer be 42
let groupedInteger be 1_000_000
let fraction be 12.5
let negative be -7             // unary minus followed by an integer literal
let probability be 25%         // percentage literal
let distance be 3.5m           // meter quantity
let duration be 2s             // second quantity
let angle be 90°               // degree quantity
let speed be 3m/s              // meter-per-second quantity
let delay be 250ms             // prefixed spelling of 0.25s
let area be 2m²                // square-meter quantity, not (2m)²
let rate be 4/s                // spelling of 4Hz
let color be 0xff_88_00        // hexadecimal integer 16746496
```

> **Since: 0.5.0** — hexadecimal integer literals

A hexadecimal literal is `0x` followed by hexadecimal digits `0`–`9`, `a`–`f`
or `A`–`F`; single underscores may separate adjacent digits as in decimal
literals. The prefix is lowercase. It denotes an exact integer of at most
`0x7fff_ffff_ffff_ffff`; unary minus supplies a negative sign, so the smallest
hexadecimal operand is `-0x7fff_ffff_ffff_ffff`. It has no fractional part,
percentage or unit suffix: `0x1d` is 29, never a day count. A `0x` without
digits, a larger value or any directly attached letter, digit or other
non-structural character makes the whole word an illegal token. Values print
in decimal; nothing records the spelling.

> **Since: 0.5.0** — physical unit literals

The lexer takes the longest unit spelling that is followed by whitespace, a
structural character or the end of input, so `10m/s` is one quantity literal
while `10m / s` divides `10m` by the binding `s`. Likewise `2/s` is the rate
`2Hz` while `2 / s`, `2/ s` and `2 /s` divide by `s`, and `2m²` or `2m^2` is
two square meters while `(2m)²` squares `2m` to `4m²`. This changes the meaning
of attached spellings such as `10m/s`, `6m/s²`, `2/s` or `2m²`, which earlier
versions read as a division or a power. Without a matching spelling the number
ends before the letters, as before.

> **Since: 0.7.0** — `m/kW`

`5m/kW` is 0.005 meters per watt even where a binding `kW` is visible; `5m / kW`
divides by that binding. `50m / 2kW` and `50m/2kW` divide two quantities, and
`5m/kWh` divides by a binding `kWh`, because no spelling matches up to a
boundary.

Literal value decoding shares the numeric conversion rules with text casts as
defined in [Number semantics](Semantics/Numbers.md#shared-conversion-and-source-token-boundaries).
The source lexer still owns token boundaries; in particular, commas remain
argument and list separators rather than numeric digit separators.

## Messages and Dispatch

Messages have a name, ordered argument names, argument values, and tags. The
ordered argument names form the signature. An unlabeled argument uses `_`.
Argument order is observable; named arguments are not a dictionary. Duplicate
named labels are invalid, while multiple `_` positions are valid. A send keeps
the arguments as written: neither the compiler nor the host fills an argument
that a [schema](Schemas.md#argument-defaults) gives a default; a receiver that
wants them completes the message with a
[lenient read](Schemas.md#lenient-read).

```ges
emit Hit(target: unit, amount: 10)
emit Log('ready')              // signature Log(_)
```

Exact handlers receive messages whose name and ordered argument names match:

```ges
on Hit(target, amount) {
  emit Applied(target: target, amount: amount)
}

on Log(_ text) {
  emit Logged(text: text)
}
```

`on Ready` and `on Ready()` both declare the empty exact signature. The empty
parentheses describe only the absence of message arguments; they place no
restriction on message tags. Without a `matching` or `without` clause, an exact
handler accepts every tag set, including an empty set. A parameter written
`name` has signature label `name` and local name `name`. A parameter written
`_ localName` has signature label `_` and local name `localName`. Parameter
local names must be unique within the handler.

Parameters can declare a type. The runtime casts the incoming value before the
handler body runs. Failed casts produce `nothing`; they do not prevent dispatch:

```ges
on Move(unit, speed as :Quantity(m)) {
  emit Moving(unit: unit, speed: speed)
}
```

Message-name handlers match every signature having the declared message name,
subject to their tag filters. They receive one `:Message` value instead of the
message's individual arguments. The identifier following `as` is a freely chosen
local binding name; the word `message` is not required:

```ges
on Hit as incoming matching #enemy without #silent {
  emit Heard(name: incoming.name, tags: incoming.tags)
}
```

The message value contains its name, signature string, argument map, and tags.
It exposes the read-only members `name`, `signature`, `arguments`, and `tags`.
The message itself retains ordered arguments. Accessing `arguments` materializes
a map keyed by argument label and therefore follows map key ordering and
last-entry-wins behavior; repeated `_` positions are not individually addressable
through that map.

`initialization` is a parameterless special handler invoked once per loaded
instance. The host's initial Start phase and later FIFO initialization, including
failure and output commitment, are defined in [HostRuntime](HostRuntime.md#loading-and-startup).
It is not an externally addressable message:

```ges
on initialization {
  emit Ready
}
```

`undeliverable` is the fallback endpoint for a message that has no matching
ordinary handler after signature, name, and tag filters have been evaluated. It
must use the message-name binding form. The chosen local receives the original
message as a `:Message` value, and filters on the fallback handler inspect the
original message's tags:

```ges
on undeliverable as rejectedMessage without #ignored {
  emit Unknown(message: rejectedMessage)
}
```

Both exact-signature handlers and message-name handlers can filter tags:

```ges
on Radio(channel, payload) matching #open, #enemy without #encrypted {
  emit ExactIntercept(channel: channel, payload: payload)
}

on Radio as incoming matching #open, #enemy without #encrypted {
  emit AnyRadioMessage(message: incoming)
}
```

`matching` requires the message to contain every listed tag. It is a subset
test, not an exact-set comparison: additional message tags remain allowed.
`without` rejects the message when it contains any listed tag. With neither
clause, all tag sets are accepted.

> **Since: 0.6.0** — tag alternatives

An entry of a `matching` list may join tags with `|`; the message must then
contain at least one of them. `|` binds tighter than `,`, so a filter is a
conjunction of alternative groups:

```ges
on Obstacle(distance) matching #lidar | #ultrasonic, #front without #stale {
  emit Brake(distance: distance)
}
```

This handler accepts a message tagged `#lidar, #front` or `#ultrasonic, #front`,
but neither `#front` alone nor `#lidar, #front, #stale`. A line break may follow
`|`. A missing alternative (`matching #a |`, `matching | #a` or
`matching #a | | #b`) is `parse.syntax`; `|` inside a `without` list is
`validate.invalidTagFilter`, because `without` already rejects any listed tag.

For example, this handler accepts both messages below:

```ges
on Something() matching #a {
  emit Matched
}

emit Something() with #a
emit Something() with #a, #b
```

The corresponding rules are:

| Handler filter | Message tags | Eligible |
| --- | --- | --- |
| none | none, `#a`, or any other set | yes |
| `matching #a` | `#a` | yes |
| `matching #a` | `#a, #b` | yes |
| `matching #a` | `#b` or none | no |
| `without #silent` | `#a` or none | yes |
| `without #silent` | `#a, #silent` | no |
| `matching #a without #silent` | `#a, #b` | yes |
| `matching #a without #silent` | `#a, #silent` | no |
| `matching #a \| #b` | `#a` or `#b` or `#a, #b` | yes |
| `matching #a \| #b` | `#c` or none | no |
| `matching #a \| #b, #c \| #d` | `#a, #d` | yes |
| `matching #a \| #b, #c \| #d` | `#a, #b` | no |
| `matching #a \| #b without #silent` | `#b, #silent` | no |

The clauses may appear in either order and may be repeated; all `matching` tags
are combined into one required set and all `without` tags into one excluded
set, and every alternative group of every `matching` clause must be satisfied.
Repeating a tag has the same meaning as listing it once. The compiler normalizes
alternative groups: it removes repeated tags within a group and repeated groups,
treats a group of one distinct tag as a required tag, and drops a group that
contains a required tag or contains every tag of another group, because such a
group is always satisfied when the rest of the filter is. These rules apply to
`undeliverable` filters in the same way. Filtering never
removes tags: the delivered message retains its complete original tag list.
`initialization` is the exception and cannot use tag filters. Exact-signature
and message-name handlers are both eligible for the same message; dispatch
ordering and undeliverable selection are defined by [Host runtime](HostRuntime.md).

## Statements

### `emit` and `publish`

`emit` queues a message only in the local host. `publish` first queues the same
message locally and then offers it to the host's outbound publish sink.

```ges
emit Done
emit Done(value: 10)
emit Done(value: 10) with #combat, #visible

publish Fire(target: enemy)
publish Scan with [#radar, #active]
```

Tags after `with` can be tags or lists of tags.

The message operand may instead be any expression. It is emitted or published
only when its result is a `:Message`; any other result produces no message. Tag
expressions are evaluated left to right. Lists are recursively flattened, each
remaining value is converted to its text form and normalized by the portable tag
grammar, empty tags are omitted, and later duplicates are omitted while retaining
first occurrence order. Applying `with` to an existing message replaces that
message's tags with the normalized clause result.

> **Since: 0.5.0** — statement sends with an invalid tag clause

A clause with an invalid tag
sends nothing and execution continues, as for every other send that cannot be made.

#### Result-Bearing and Delayed Sends

> **Since: 0.2.0**

`emit Message(...)` and `publish Message(...)` are also expressions. Their Boolean
result means the host accepted the send, independent of recipient existence,
handler success, or publish-sink acceptance. A statement discards the result.
Unused results never make sends removable side effects. Ordinary expression
short-circuiting can prevent a send from being evaluated. In result-bearing sends,
an indirect message operand and each `with` operand use unary precedence; binary
operators following them apply to the send result. Parenthesize a compound
message or tag expression, for example `emit (primary default fallback)` or
`emit Ping() with (tags | extraTags)`. This applies to delayed sends as well.
Legacy immediate statement sends retain their full-expression operands.

`emit after duration Message(...) with tags` and the corresponding `publish`
form add a delay. Duration is evaluated first, then additional tags and message
arguments using the existing send argument order; each is evaluated once. The
message and tags are captured immediately. Duration must be a numeric Quantity(s),
not a unitless number or another unit, or an exact `:Duration` (*Since: 0.7.0*;
see [Time](Semantics/Time.md#exact-durations-and-time-quantities)); a statically calendar
`:Duration` constant is `validate.invalidTypeConstructor` and a calendar Duration at run time gives false. Unit-preserving computations such as
`abs (-0.2s)`, `floor 1.5s` or `abs` of a time Vector (*Since: 0.5.0* — rounded and Vector durations) are valid durations; a
numeric result must not be assumed unitless when its unit is unknown, for
example an untyped function parameter. *Since: 0.5.0:* `:Number(value, unit)` with a literal
unit Text has that unit's Quantity type, so `:Number(0, "s")` is a valid
duration; with a computed unit its type is unknown, and an unknown unit name
yields `nothing`. Statically established wrong types, such
as `10m`, `floor 1.5m`, `:Number(0, "m")` or a rounded Vector, produce
`validate.invalidTypeConstructor`; dynamically invalid values, nothing, negative
values, nonfinite values or unrepresentable delays produce false without sending.
*Since: 0.5.0:* a zero duration is identical to the same result-bearing send without `after`:
the message is not delayed and has the same result, acceptance, ordering,
queue-limit behavior and observations. Timing, rounding, delivery snapshots and
initialization staging are defined in HostRuntime. Emit/publish do not become
synchronous handler calls. A result-bearing send also returns false when its
message operand cannot be sent or its tag clause cannot be normalized.

```ges
emit after 0.2s Fire(power: 100%) with #cannon
publish after 5s Ready(unit: unit) with #team

let accepted be emit after 1s Retry(attempt: 2)
if publish Report(value: 42) {
  emit Log("Report accepted for sending")
}
```

The first two statements schedule local delivery and publication, respectively.
The publication reaches the outbound sink only when due. The Boolean check in
the last example confirms acceptance, not successful delivery. Use a time
quantity such as `0.2s`; `emit after 10 Fire()` is invalid because `10` has no
time unit.

#### Named Timers and Heartbeats

> **Since: 0.7.0**

`emit after duration named key Message(...) with tags` and the corresponding
`publish` form give a delayed send a name. `emit every period named key Message(...)`
and `publish every period named key ...` repeat the send every period until it is
cancelled; `every` always requires `named`, otherwise the send is `parse.syntax`.
The key uses unary precedence like the message operand and is evaluated after the
duration and before tags and message arguments. It must be Text, a Tag or a
[handle](#handles); a Tag names the timer by its text, so `'beat'` and `#beat` are the
same name, and a handle names it by its type and identity. *Since: 0.7.0 — handle names.* A
statically established other type is `validate.invalidTypeConstructor`; any other
runtime value yields false without sending.

Names are scoped to the sending Program instance, and emit and publish share one
namespace. A named send replaces a pending entry of the same name. The duration
rules of delayed sends apply; an `every` period must additionally be greater than
zero, otherwise the send yields false. Like every result-bearing send, a named send
yields whether the host accepted it.

`cancel key` removes the sending instance's timer of that name, `cancel named` all
of its named timers, and `cancel all` additionally its unnamed delayed sends. The
expression yields true if it removed anything and false otherwise, including for a
key that is neither Text nor a Tag.

```ges
on Start {
  emit every 1s named 'beat' Heartbeat()
  emit after 30s named #timeout GiveUp()
}
on Answered {
  let stopped be cancel #timeout
  if stopped { emit Log("timeout cancelled") }
}
on Shutdown { cancel all }
```

`cancel` is a reserved keyword: it always starts a cancel expression and cannot
name a binding, function, predicate, parameter or argument label; in backticks,
`` `cancel` `` is such a name, for example a message argument label. `every`, `named`
and `all` are contextual words, not reserved keywords; `every` and `named` have
their meaning only at their send positions. After `cancel`, the names `named` and
`all` always select the modes, so a binding with one of those names is cancelled
as `cancel (named)`. Replacement, firing, re-arming, limits and
lifecycle effects are defined in
[Host runtime](HostRuntime.md#named-timers).

#### Deferred Sends

> **Since: 0.7.0**

A deferred send waits for an event on a [handle](#handles) instead of a time:

```ges
emit on change of drone Redraw(drone: drone)
emit on every change of @Stats(t) named t Review(target: t)
emit on every creation of @Wave as wave named 'waves' Track(wave: wave)
emit on removal of @Enemy(t) Forget(target: t)
let x be transaction { subtract 1 from @Ammo(unit).count }
emit on success of x Done()
emit on failure of x Report(shot: x)
```

The form is `emit|publish on [every] condition of operand [as name] [named key] Message(...) with tags`. The
conditions are `change`, `creation` and `removal`, which watch a store the host [owns](#ownership), and `success`,
`failure`, `conflict` and `result`, which watch an `@Transaction`. The operand uses unary precedence like the message
operand. For `change`, `creation` and `removal` it is an entry handle (`drone`, `@Enemy(t)`), the partless handle of a
root of a type with a part (`@Stats(t)`, all parts of that root) or a store expression without root (`@Wave`, the whole
store).

- A **change** is a committed insert or a committed modification that changes at least one field of what is watched;
  a removal is not a change. A **creation** is a committed insert only. A **removal** is a committed removal.
- **success** holds when the transaction was applied, **failure** when it was rejected, **result** at its first outcome,
  whichever it is. A local transaction's outcome is known when its block ends, so these conditions hold at once; a
  pending [change request](#ownership) fires them when the owner's answer arrives, and a condition its answer does not
  satisfy ends the watch.
  **conflict** holds when the owner rejected a change request with `#conflict` and [parked](#parked-conflicts) its
  conflicts, so the entry's `conflicts` is at least 1; such an outcome is also a failure. A local block never parks.
- **Once or every.** Without `every` the send fires at the first event and is done. `every` repeats it after each event
  until it is cancelled and requires `named`, otherwise the send is `parse.syntax`; only `change`, `creation` and
  `removal` repeat. Watching a single entry, `every change` ends with the entry's removal and `every removal` ends after
  it fired. A once `change` watcher survives a removal and fires at a later insert.
- **Captured at once.** The operand, the key, the tags and the message arguments are evaluated when the send runs, in
  that order, as for [named timers](#named-timers-and-heartbeats). The receiving handler reads the current state
  through the handle.
- **`as name`** binds the entry that fired. The name must be used exactly once, as the whole value of one direct argument
  of the message literal, for example `Track(wave: wave)`; anything else is `validate.boundEntryArgument`. That argument
  carries the fired entry's handle; every other argument is captured at once.
- **Always after the handler.** A firing is delivered after the handler that caused it, never inside it. When the
  condition holds already as the send runs, the firing is queued at once: the outcome of a settled transaction,
  `on removal of` an absent entry and `on creation of` a present one. So a later handler can still watch the outcome
  of a transaction it received.
- **Names** share the namespace and the `cancel` forms of named timers: a named deferred send replaces a pending
  timer or deferred send of the same name, and `cancel` takes either back.

The send yields true if the host set it up or queued its firing, otherwise false without effect. A watched operand
that is nothing or of the wrong kind at run time (a Text, a non-transaction handle for an outcome, an `@Transaction`
for `change`), a type its host neither owns nor caches under a covering [subscription](#subscriptions), an outcome
condition that does not hold, and an `@Transaction` that has left the [transaction log](HostRuntime.md#transaction-log)
all yield false. A watch reports
true only where it can fire.

**Through a filtered projection.** The operand may name a [projection](#projections) of an external type, as an
entry handle that carries it (`target` with `as @Target(:Strong)`) or as a store expression without root
(`@Target(:Strong)`). With a filtered projection the conditions follow membership in the view: an entry that comes to
pass the projection's rules is a creation, one that stops passing them or is removed is a removal, and a change of a
member that stays inside is a change; a change outside the view fires nothing. An entry is not removed because a cache
forgets it. Watching one entry, `every change` ends when it leaves the view. `as name` binds the entry's handle through
the projection. A projection without rules watches like the type itself. A projection that is not one of the type's
state is `validate.invalidProjection`, a store of a type with a part cannot be watched through one, and a store watch
needs a store that can list its entries (see [Host runtime](HostRuntime.md#deferred-sends)).

**Owned stores.** `change`, `creation` and `removal` watch a type whose store the host keeps: an internal type, an
external type the host stores itself, or one a writable or authoritative read-only native
[source](HostRuntime.md#sources) serves. Commits and the batches such a source reports fire them. A type served by a
cache, a type with no source and a type without a state are not owned.

**Cached stores.** A type served by a cache behind a route to its owner can be watched only while the host holds a
[subscription](#subscriptions) that covers the watch, since only the owner's pushes change the cache: a store
subscription covers every watch of the type, a root subscription the watches of that root's parts and of each of its
entries, and an entry subscription the watches of that entry. Otherwise the send yields false. Through a filtered
projection a covered watch follows what the cache applies: an entry that enters the view is a creation, one that leaves
it, is removed or becomes invisible to the host is a removal, and a change inside the view is a change; an eviction never
fires. Where the owner shares the type in [several views](HostRuntime.md#several-views), a watch belongs to the view its
operand reads: only a subscription of that view covers it, only changes in that view fire it, and `as name` binds the entry's
handle through the projection the operand names, also one without rules.

Where the compiler knows the operand's type and it is wrong (an outcome of a non-`@Transaction`, `change`, `creation`
or `removal` of a non-handle, of `@Transaction` or of a type without a state), the send is `validate.invalidWatch`; after `let y be x` the type is not known
and the check happens at run time. There are no value conditions: a script that waits for `hp < 10` watches the entry
and tests the value in its handler. Firing, coalescing, ordering, limits and lifecycle are defined in
[Host runtime](HostRuntime.md#deferred-sends).

### `let`

`let` creates an immutable local binding:

```ges
let damage be base + bonus
let percent be rawPercent as :Percentage
```

`let` has no declared-type form. A desired conversion is part of the value
expression: write `let value be input as :Number`, not
`let value as :Number be input`. Parameter and record-field type declarations
remain part of their respective signatures.

A name may be declared only once in one lexical scope, and a binding may not
reuse a name that is visible from an enclosing lexical scope. This no-shadowing
rule applies uniformly to locals, loop variables, generated-collection
identifiers, and selector identifiers. Parameters occupy the routine's outer
scope. The `if` and `else` blocks are sibling child scopes, so both may declare
the same name when that name does not exist in their common parent. There is no
assignment statement and a binding never changes after initialization.
The same visibility rules apply inside function and predicate bodies, record
field expressions, message tags, and random-seed expressions. A selector or
generated-collection binding is visible to its nested predicate/projection
expressions, but not to its source collection. Separate selector expressions
are sibling scopes, including a `choose` predicate and its weight expression.
Each expression can resolve its own binding and visible ancestor bindings,
but not the other expression's binding. An otherwise unbound reference to that
sibling binding, like every bare name without a visible binding, is
`validate.unresolvedVariable`.
An enclosing collection binding retains its current value throughout every
nested iteration. This also applies when the binding holds the result of an
earlier projection in a selector pipeline.

### `if`

> **Since: 0.2.0 — conditional bindings and branch scopes**

`if` runs the then-branch only when the condition is true. `nothing` is not true.
`else` runs for every non-true condition.

```ges
if unit.hp > 0 {
  emit Alive(unit: unit)
} else {
  emit Defeated(unit: unit)
}
```

Single-statement bodies are allowed:

```ges
if ready emit Ready
```

Every `if` owns a local scope shared by its header and then body. Its else body
owns a separate sibling scope. Braces do not change these scope boundaries:
no binding declared in either branch is visible after the `if`. Only the value
`true` enters the then-branch. `false` and `nothing` select `else` or continue
after the statement. To declare a binding for subsequent statements, use a
conditional expression such as `let y be 20 when condition otherwise nothing`;
the binding always exists, even when its value is nothing.

An `if` header may contain multiple semicolon-separated checks, evaluated from
left to right. Each check is either an ordinary condition or `let name be
expression`. A final semicolon before a braced body is optional. Newlines within
a continued header are formatting; they do not replace the semicolon. Commas
inside guarded-choice expressions retain their normal meaning and require no
additional parentheses.

```ges
if let scan be lookup();
   let target be scan.target;
   target.distance < 100m {
  emit Found(target)
}
```

A binding initializer is evaluated once and implicitly tested with `has value`.
This is not truth conversion: zero and false have value; nothing and empty
collections/text fail according to the existing `has value` rule. The first
failed check selects the else branch without evaluating later checks. Each
successful binding is visible in subsequent checks and the then body, including
an unbraced then body, but never in its own initializer, the else body, or after
the `if`. Bindings cannot shadow visible names or repeat in the chain. Ordinary
conditions still require true; `let` is not a general expression.

### `for`

Loops can iterate a collection expression or a range.

```ges
for unit in units {
  emit Seen(unit: unit)
}

for index from 1 to 10 step 2 {
  emit Tick(index: index)
}
```

A direct range after `in` is rejected. Use `for x from ... to ...`, or bind the
range to a value first.

The iteration expression is evaluated once. Items follow the deterministic order
defined for their value kind. A non-iterable or `nothing` source performs zero
iterations. Each iteration assigns the next value to the immutable loop binding;
bindings created inside a braced loop body do not escape the iteration body.

> **Since: 0.4.0** — compact loop chains

A compact chain is equivalent to nested loops, with the leftmost clause outermost:

```ges
for suit in suits and rank in ranks {
  emit Card(suit: suit, rank: rank)
}

for row from 1 to 3 and column from 1 to row emit Cell(row: row, column: column)
```

Each clause supports the existing collection/range syntax and component bindings.
The inner source is evaluated once **per outer iteration**, may refer to preceding
bindings, and is never evaluated if an outer source has no items. This does not
construct a Cartesian-product list. Every clause introduces the same lexical
scope and counts toward the same statement nesting limit as an explicit nested
loop; bindings cannot shadow one another and do not escape the loop.

At the outer level of a loop source, `and` followed by binding names and `in` or
`from` starts another loop clause. Parenthesize a source expression containing
that token pattern when it is intended as Boolean conjunction/membership instead.
Inside parentheses (including argument lists), list/map literals and pipeline
selectors, `and` retains its ordinary expression meaning. Clauses may span lines,
and the final body may be braced or a single statement.

### `try`

> **Since: Unreleased**

`try` runs a block when an expression gives a [failure](#failures):

```ges
on Move(unit, goal) {
  try let path be route(cell: unit.cell, goal: goal, grid: unit.grid) on failure as reason, details {
    emit Rejected(unit: unit, reason: reason, details: details)
  }
  if path has value { emit Moved(unit: unit, path: path) }
}
```

`try let name be expression on failure { … }` binds the value as `let` does; the name is visible in the block and behind the
statement, and holds the failure if there is one. `try expression on failure { … }` binds nothing. The block runs only for a failure, not for a
plain `nothing`, and afterwards the script goes on behind it; in a function the block may `return` or `fail`. `as` names the
reason, a Tag, and optionally the details, `nothing` without any; both names are visible only in the block. `on failure` may
start the next line, and the braces are required.

`try` stops nothing: the expression is evaluated to its end, and only its result is tested. A `transaction` block, an `emit` and
a `publish` as the expression are `validate.invalidTry`, because their results are never a failure; read the
[`@Transaction`](#transactions) instead.

`try` is a word only at the start of a statement, before `let` or an operand on its line that does not begin with `(`, `[` or a
sign. Everywhere else it is an ordinary name.

### Expression statements

Any expression may be used as a statement. It is evaluated for its observable
effects, such as an extension invocation, and its resulting value is discarded.
Unused computations may be removed when they have no program effects. Emit,
Publish, and calls into host code are program effects; these must be preserved,
including calls into host code reached indirectly through functions, record field casts,
clamps, or computed fields, which have no other [effects](#functions-and-predicates). Host and extension calls without an explicit purity
contract must be treated conservatively as potentially effectful.

Random consumption, allocations, instruction counts, and runtime-budget checks
are not program effects for this rule and do not prevent removal of an unused
computation. Optimized and unoptimized programs need not consume the same random
draws or reach the same runtime limits. Seeded repeatability applies to execution
of the same validated Program as defined in
[determinism semantics](Semantics/Determinism.md), not to different compiler
optimizations. An implementation is not required to remove every unused
computation that is eligible for removal.
An expression statement does not implicitly emit or publish a message.

### Seeded Random Scope

`random with` evaluates a body with a seed-dependent random context. The seed
may be used directly when the compiler can establish that it is a unitless
exact integer. This includes integer literals and immutable bindings inferred
from such values. A statically unknown value, especially a message parameter,
must state the intended conversion explicitly with `as :Number`.

```ges
random with 123 {
  emit Roll(value: random from 1 to 6)
}

let fixedSeed be 123
let fixedValue be random with (fixedSeed) (random from 1 to 100)

on Start(seed) {
  let suppliedValue be random with (seed as :Number) (random from 1 to 100)
  emit Value(value: suppliedValue)
}
```

At runtime, a converted value is a seed only when it becomes a unitless exact
integer in the signed 64-bit range. If conversion instead yields `nothing`, a
fractional value, an out-of-range value, or a quantity-bearing value, no
diagnostic is reported. The body still runs once, but it consumes an isolated
copy of the current random state. On exit the original state is restored
exactly, regardless of the number of draws made by the body.

Random scopes may be nested. Leaving a nested scope resumes its parent at the
exact point where it entered the scope. Integer draws include both ordered bounds.
Binary64 draws use a `[0, 1)` unit source, although binary64 rounding can make
the scaled result equal the upper bound.

The portable seeded PRNG algorithm, bounded sampling rules, and known-answer
vectors are specified in
[Determinism](Semantics/Determinism.md).

### Transactions

> **Since: 0.7.0**

A `transaction` block changes the stores its host [owns](#ownership) through a writable source, the Program's
[internal stores](#internal-stores) among them, atomically: its verbs stage changes, and the host applies all of them at
the end of the block or none.

```ges
on Hit(unit as @Unit, damage) {
  let result be transaction {
    subtract damage from unit.hp
    append "hit" to unit.tags
  }
  if result.status is #rejected { emit Failed(reason: result.reason) }
}
```

`transaction { … }` is a statement, and `let name be transaction { … }` binds the block's entry in the
[transaction log](HostRuntime.md#transaction-log) as an `@Transaction` handle. `transaction overwrite { … }` marks a
block whose sets need no base; a host applies its own stores' blocks on the current state, where the flag does not
change the result, and a routed block sends the flag and no [bases](HostRuntime.md#change-bases) to the owner.

**Body.** The body has its own scope like any block, may contain `let`, `if`, `for`, expression statements and verbs,
and reads every store as it was before the block: a verb's change is visible only after the commit. A body cannot
`emit`, `publish`, start or cancel a send, or contain another transaction block (`validate.forbiddenInTransaction`).
A verb outside a block is `validate.verbOutsideTransaction`. A handler never pauses inside a block: a frame whose budget ends
there runs over it until the block ends ([Frames](HostRuntime.md#frames-and-transaction-blocks), *Since: Unreleased*).

**Verbs.** A verb starts a statement only when an operand follows on the same line, so the verb words remain ordinary
names elsewhere. A *path* starts at one entry, `@Name(key)`, `@Name(root, part)` or a binding of an internal handle
type, or a binding of an external handle type, followed by at most one field and at most one List index, and may go on
from there [inside the field](#places-inside-a-field):

| Verb | Path | Effect |
| --- | --- | --- |
| `set P to E` | entry, field or element | writes `E`; an entry takes a Record of its type, a field is cast to its type, and `nothing` resets a field to its default |
| `add E to P`, `subtract E from P` | number, date or time field or element | adds or subtracts `E` |
| `scale P by E` | number field or element | multiplies by a unitless or percentage `E` |
| `raise P to at least E`, `lower P to at most E` | number, date or time field or element | keeps the larger or smaller of both |
| `append E to P` | bounded List field | appends `E`, cast to the element type |
| `remove first from P` | bounded List field | removes the first element |
| `remove P` | entry, `@Name(root)` of a type with a part, or `@Name` | removes the entry, every part of the root, or every entry |

`remove first` takes the List form only when `from` follows on the same line; otherwise `first` is an ordinary name, so
`remove first` removes the entry of a binding `first`.

An arithmetic verb on a whole number List applies to each element. A List index in a path counts from 1, as in a
read. A path that names no entry of a store with a state, an external type marked read only
([Ownership](#ownership)), a field the record lacks, a computed field, a verb its
target does not admit (such as `append` to a List with an exact length, `add` to a Text field or `scale` of a date), and a `.@member`
are `validate.invalidVerb`.

<a id="date-and-time-verbs"></a>**Date and time fields.** On a field or element of one of the [date and time types](Semantics/Time.md)
*(Since: 0.7.0)* `set` casts `E` to the field's type as `E as :T` does, also on an external type, where the owner casts:
Text in another form or a value of another kind is `#typeMismatch` at that verb. `add` and `subtract` compute
`P + E` and `P - E` ([Arithmetic](Semantics/Time.md#arithmetic)) with a Duration or a seconds Quantity `E`, so
`add :Duration('P1M') to task.due` clamps to the month's end. `raise` and `lower` take `E` of the same type and keep the later
or earlier value where the two [compare](Semantics/Time.md#comparison). An arithmetic result that is `nothing` and an `E`
these verbs do not take are `#typeMismatch`; a result outside the field's `between` breaks its rule
(`#fieldRule`). `scale` does not apply.

<a id="places-inside-a-field"></a>**Places inside a field.** The path may go on through records and elements of Lists of records, and every verb but
`remove` works at the place it ends at:

```ges
transaction {
  set profile.card.bio to 'Knows the hills'
  add 1 to flow.steps[at].card.points
  append 'urgent' to flow.steps[at + 1].tags
  set flow.steps[1].tags[2] to 'done'
}
```

A name or index the state's record type has no place for, a path that goes on below a List without an index or below a field
that holds no record, a computed field at any depth and a path of more than 16 names and indexes are
`validate.invalidVerb`; [Change paths](HostRuntime.md#change-paths) lists what a path goes through. Each index may be any
expression; the indexes of a path run from left to right before the value. The verb does at its place what it does at a
field of the entry, on an external type as the owner of a [change request](HostRuntime.md#change-paths) does it: a write below an absent record
creates the record with its defaults, in an internal store by its constructor without arguments, `set` to `nothing` there creates nothing, and no write creates an element, so an index
outside its List rejects the block. A routed block sends one operation with the path, and on a type that asks for them
its [base](HostRuntime.md#change-bases). In an internal store a path goes only through records the program defines; a field
typed with a [schema type](Schemas.md) of an external type is written whole, since a script has no constructor for it.

A binding of a [projected handle type](#projections) such as `reactor as @Reactor(:Hot)` writes the entry of
`@Reactor`: a field of the projection names the place of the state it takes, through every projection between
them, so `set reactor.title to 'Cooled'` writes `name` for `title: name`, and `set reactor.icon to 'fire'` writes
`look.icon` for `icon: look.icon`. A path that goes on [inside the field](#places-inside-a-field) goes on from that place. The rule of a
[filtered view](#filtered-views) does not apply to the verb, and a write that takes the entry out of the view still
commits; the block's later reads and every later read of the view see the committed state. A field the projection does
not show and `set` of the whole entry are `validate.invalidVerb`; `remove reactor` removes the entry.

**Entries.** Writing a missing entry creates it from the record defaults first. When the block ends, every entry it
wrote passes through its record's constructor whenever the record clamps, computes or bounds a field, so the store holds
only Records the constructor can build: `add 200 to @Unit(2).hp` with `clamped between 0 and 100` stores 100. The same
holds for the records that the block's paths lead through, such as the `weapon` of `set @Unit(2).weapon.power to 200`:
where one of them clamps, computes or bounds a field, they pass through their constructors from the inside out, before the
entry's, and behind a List in every element. Until then a later verb of the block works on what the earlier ones wrote, without
clamps, at every depth.

**Rejection.** A verb that cannot apply rejects the whole block; the remaining verbs are skipped and no store changes.
None of these is a script fault:

| Reason | Cause |
| --- | --- |
| `#indexOutOfBounds` | an index outside the List, `append` beyond `max`, `remove first from` an empty List |
| `#typeMismatch` | a value the field cannot hold, a handle of another type, arithmetic across units or on a non-number |
| `#fieldRule` | normalization turned a field with a value into `nothing`, of the entry or of a record on a written path |
| `#storageLimit` | the commit would exceed the host's [storage limit](HostRuntime.md#storage) |
| `#notOwned` | this host does not own the store: a cache or no source |
| `#readOnly` | this host owns the store through a read-only source |
| `#sourceFailed` | a writable native source or the host's [commit writer](HostRuntime.md#commit-writer) refused the changes, or a source failed to give the entries of a [change request](HostRuntime.md#change-requests) |
| `#severalSources` | the block writes the types of more than one source; the host's own storage counts as one |
| `#noRight` | the owner found that the author may not change the type ([change requests](HostRuntime.md#change-requests)) |
| `#refused` | the owner refused the change request; `detail` may hold a tag saying why |
| `#undecided` | a check of the change request stopped without deciding it |
| `#ownerLimit` | the owner could not take the change request: its queue is full |
| `#unreachable` | no answer to the change request arrived in time, or the owner was reset |
| `#pendingLimit` | the host already waits for as many change request answers as it allows |
| `#conflict` | another writer changed what the change request read since the read ([bases](HostRuntime.md#change-bases)) |
| `#overwriteForbidden` | the change request may undo another writer's change of a type declared `without overwrite` |
| `#missingRoot` | the block would leave an entry tied to its root, of an attached type or of a keyed one with `on remove cascade` or `on remove restrict`, without it in the host's own storage ([entries and their root](HostRuntime.md#entries-and-their-root)); *Since: 0.7.0* |
| `#leased` | another session holds the [lease](HostRuntime.md#leases) of an entry the change request changes or wants to lease; *Since: 0.7.0* |
| `#failedValue` | a verb would write a [failure](#failures-in-a-transaction) that its place does not take, its value could not be made, an arithmetic verb has no number as its result, or a failure stands in its target or in `keyed by`; *Since: Unreleased* |
| `#documentLimit` | the host's [commit writer](HostRuntime.md#commit-writer) could not print a store document, because the host could not load it again ([store document limits](HostRuntime.md#store-document-limits)); *Since: Unreleased* |

The tags `#expired`, `#notFound` and `#notCompensable` answer only a [compensation](HostRuntime.md#compensation) and
never become a transaction's reason.

No write is dropped silently. An arithmetic verb whose operands fit but whose result is no number, such as
`subtract 1 / 0 from P` on an infinite `P`, rejects the block with `#failedValue` and the reason `#invalidMath`, at the element
where a List has one; so does `set P to 0 / 0`, whose value is a [failure of GES](#reasons-of-ges). A value that is there but that
the verb cannot cast to the field's type, a unit that does not fit, a non-number and a plain `nothing` operand of an arithmetic
verb are `#typeMismatch`, and `set P to nothing` resets the field to its default. The `@Transaction` entry reads
`status` (`#applied`, `#rejected`, or `#pending` while a change request waits for its owner or its participant), `reason`
(`nothing` unless rejected), `detail` (the tag a change request was rejected with, else `nothing`) and `conflicts` (the number of
conflicts the owner [parked](#parked-conflicts), else 0), `issues` (a List of `ChangeIssue` Records, one per operation a
rejected change request names and one after `#failedValue`, each with the `entry` handle, the [`path`](HostRuntime.md#change-paths) Text such as `strength` or `tags[2]`, empty for the
whole entry, and the `detail` tag or `nothing`, else empty, [answer issues](HostRuntime.md#answer-issues)), `orphanType` (after `#missingRoot` the Text name of
the type whose entry would have no root, else `nothing`), `failure` (after `#failedValue` the [failure](#failures-in-a-transaction), else `nothing`; *Since: Unreleased*) and
`compensated` (true once the owner undid a change request
this host settled `#unreachable` but the owner applied late, [compensation](HostRuntime.md#compensation)), and its `.@id` is the transaction's number from 1. The change request reasons apply only to change requests,
of other parties to this host or of this host's blocks to an owner elsewhere
([Host runtime](HostRuntime.md#change-requests)).

#### Failures in a transaction

> **Since: Unreleased**

A [failure](#failures) never enters a store silently. A verb stores one only where the state schema has a
[`:Failure` alternative](Schemas.md#failures) that takes it: its tag belongs to the closed set, and it has details only where the
alternative names their schema. Any other failure rejects the whole block with `#failedValue`, also when it stands anywhere inside a
written Record, List or Map. A field of another type, a free `:Map` or `:List` and a store that a Program declares itself take none:

```ges
let result be transaction { set unit.weapon to weaponOf(kind: kind) }
if result.reason is #failedValue { emit NoWeapon(reason: failure of result.failure) }
```

The [`@Transaction`](#transactions) then has the failure as `failure`, with its details, and one issue: `entry` is the written entry,
`path` the place of the failure such as `weapon`, `steps[2].name` or `goal.details.from`, and `detail` its tag. The first failing verb in source
order counts, and within a value the first place in canonical order: List elements by index, Map keys and Record fields by the
[order of their texts](Semantics/Determinism.md). A failure is found before every other check of its verb. One that
its place takes is checked like every value: details that break their schema reject the block with `#fieldRule`.

The [reasons of GES](#reasons-of-ges) count like those of a script, so a value that could not be made never empties a field:

| Verb | Result |
| --- | --- |
| `set P to text as :Number` with `text` = `"x"` | `#failedValue`, the failure `#invalidText` |
| `add list as :Number to P` with a List of numbers | `#failedValue`, the failure `#invalidCast` |
| `set P to 0 / 0` | `#failedValue`, the failure `#invalidMath` |
| `subtract 1 / 0 from P` on an infinite `P`, `scale P by 0` on an infinite element `P[2]` | `#failedValue`, the failure `#invalidMath`; `path` names `P`, or `P[2]` for the first such element |
| `set P to "x"` on a number field, `add 1m to P` on kilograms, `add nothing to P` | `#typeMismatch`: the cast and the check of the verb itself give no failure |
| `set P to map.missing`, `set P to (text as :Number) default nothing` | the field takes its default as for every `nothing` |

A failure in the target of a verb, its handle, root, index or key, or in the block's `keyed by` rejects the block in the same way.
Its issue has the path as far as it is known, for an index that of its List, and no `entry` where the failure keeps the entry unknown.

A block for another host's store is checked before anything is sent: it is rejected at once and is never `#pending`. The owner
of a store checks each [change request](#change-requests) again; the requester then gets `failure` from the tag of the owner's
issue, without details.

A plain `nothing` behaves as in every verb. To write what `nothing` writes instead of a failure, drop the reason with
[`default`](#presence-and-emptiness): `set unit.weapon to weaponOf(kind: kind) default nothing`. A typed field or parameter on the way
[keeps it](#declared-types-and-failures): with `record :Note as { text: :Text }`, `set @Note(1) to :Note(text: titleOf(x))` is rejected when
`titleOf` fails. Only a cast written with `as` to `:Text`, `:Boolean`, `:List`, `:Map` or `:Dice` makes a value of it.

Whoever else writes a state, the type decides in the same places: a failure in a loaded document, in the answer of a native
source or a model stays where the alternative takes it and is a plain `nothing` where a field has none; a tag or details that an
alternative refuses make the state invalid like any other wrong value. A computed field of a state never holds a failure: one whose
expression fails, such as `computed by hits / shots` with no shots, is a plain `nothing` there whatever its type, and never rejects a
block that sets the whole Record. A verb inside the entry that turns the value of a computed field into `nothing` is `#fieldRule`, as for every
field; `(hits / shots > 0.5) default false` gives the field a value in any case.

**Whether an entry changed.** Although `=` ignores the reason, a stored failure is data: writing another tag, other details, or
`nothing` in place of a failure changes the entry, with its revision, its [watches](#deferred-sends) and everything
that follows a change ([Host runtime](HostRuntime.md#storage)). Writing the same failure again changes nothing.

#### Transaction keys

> **Since: 0.7.0**

`transaction keyed by K { … }`, also with `overwrite` before `keyed` and with `let name be`, makes a block idempotent:
the host keeps the first result of each key for its [idempotency window](HostRuntime.md#idempotency-keys), and the same
key within the window does nothing and reports that first result.

```ges
on Buy(order, item) {
  let t be transaction keyed by order { append item to @Inventory(1).items }
  emit Bought(order: order, status: t.status)
}
```

`keyed` is a word only in this position. The key expression ends at the block's `{` and is evaluated once, before the
body, in the scope around the block. A key is a Text of 1 to 128 UTF-8 bytes or an integral unitless Number in the
Int64 range; the Text `"1"` and the Number `1` are different keys. A key statically known to be another type is
`validate.invalidTransactionKey`; any other value at run time stops the handler with `runtime.invalidTransactionKey`
before the block begins.

A repeated key does nothing: the body does not run, no transaction id is taken, nothing is logged, sent or watched,
and `let name be` binds the `@Transaction` handle of the first transaction, whose `status` stays `#pending` while that
one waits. A repeat whose body differs from the first is still a repeat: it does nothing and reports the first result.
A result the host decided without deciding the change, `#unreachable`, `#pendingLimit` or `#ownerLimit`, leaves the
key free, so a retry with it runs anew, and so does `#missingRoot`, `#leased`, `#sourceFailed` or `#documentLimit`, whose cause may be gone by then. A key beyond the host's [bounds](HostRuntime.md#idempotency-keys) rejects the
block with `#ownerLimit`.

#### Parked conflicts

> **Since: 0.7.0**

An owner that rejects a change request with `#conflict` on types declared `conflicts keep` ([Schemas](Schemas.md#handles))
parks the conflicts in the host's built-in store `@Conflict`, one entry per conflicting place
([Host runtime](HostRuntime.md#parked-conflicts)), so that a script can resolve them later. An entry's key is the
owner's transaction id with a Text part naming the entry and path, for example `@Conflict:7/'Target:3/strength'`, and
its fields are `author` and `transaction` (the writer's party and transaction id, Numbers), `entry` and `path` (Texts),
and `base`, `current` and `proposed`, the values printed as Text, each absent when there is none.

```ges
on Review(c as @Conflict) {
  emit Ask(path: c.path, mine: c.current, theirs: c.proposed)
  transaction { remove c }
}
```

A script reads `@Conflict` like any internal store, `[:count]` and `[:keys]` included, and changes it only with
`remove`: of an entry, of every part of one transaction id, or of the whole store. Any other verb on it is
`validate.invalidVerb`.

### Subscriptions

> **Since: 0.7.0**

A host that serves a type from a cache of another side's store keeps the cache current by *subscribing*: the owner
then pushes the changes of what the subscription covers ([Host runtime](HostRuntime.md#subscriptions)).

```ges
on Spotted(target as @Target, fleet as @Fleet) {
  subscribe target        // one entry
  subscribe @Ship(fleet)  // every part of one root
  subscribe @Contact      // the whole store
}
on Lost(target as @Target) { unsubscribe target }
```

`subscribe` and `unsubscribe` are contextual words: they start a subscription only before an operand on the same line,
the operand tokens of a [verb](#transactions). The operand uses unary precedence and is one of three forms:

| Form | Covers |
| --- | --- |
| `@X`, or `@X(:P)` through a [projection](#projections) of the type's state | every entry of the store, present and future |
| `@X(root)`, where `@X` has a part | every part of that root, present and future |
| an entry handle, such as `target` | that entry; a partless handle of a type with a part covers the root's parts |

A subscription is an expression of type `:Boolean` and may stand as a statement. It yields true when the host holds the
subscription afterwards (for `unsubscribe`: when the instance held it), and false otherwise, without effect. A
subscription belongs to the subscribing Program instance and ends with it. The host's own store needs none: a
subscription of a type the host owns does nothing and yields true. Version and reference of a handle are ignored. The owner may refuse a subscription, for example at a
limit; a refusal ends it for every instance of the host, and a later `subscribe` asks again.

**Views.** A network may share a type in [several views](Network.md#owns-blocks). A subscription names one of them and never
gets a wider one: `@Workflow(:ArchivedWorkflow)` is the view of that projection, `@Workflow` the full state or else the only
view. A handle that carries a projection subscribes exactly the view of its projection; while the owner shares the type
in a single view, the handle's projection is ignored and the entry is subscribed in that view. A view the network does not list is
refused: the subscription yields false. `unsubscribe` ends the subscription of the view it names.

```ges
on Open(workflow as @Workflow(:WorkflowPublic)) {
  subscribe @Workflow(:ArchivedWorkflow)  // the archive
  subscribe workflow                      // one entry, as :WorkflowPublic
  emit on every change of @Workflow(:ArchivedWorkflow) as entry named 'archive' Archived(workflow: entry)
}
```

Where the compiler knows the operand's type and it cannot be subscribed (a value that is not a handle, `@Transaction`
or `@Conflict`, or a type without state), the subscription is `validate.invalidSubscription`; a store form with a projection
the type's state does not have, or of a type with a root, is `validate.invalidProjection`; an operand of unknown type compiles and subscribes nothing at run time unless it is
a handle. A transaction block cannot subscribe (`validate.forbiddenInTransaction`), nor can a
[change request handler](#change-requests) (`validate.forbiddenInChangeRequest`).

## Expressions and Operators

Operands are evaluated from left to right except where short-circuiting omits an
operand. Binary operators at one precedence level associate left-to-right, except
implication and power. `and`, `or`, implication, `default` and the guarded choice
short-circuit. `xor` always evaluates both operands.

> **Since: 0.7.0** — lazy fallbacks

An operand that short-circuiting omits is not evaluated and has no effect: it draws
no random value, sends no message, calls no extension or function and reads no store.
A literal operand has no effect in any case, so an implementation may load it beforehand.

From high to low precedence:

1. Postfix: member access `x.y`, lookup/selector `x[...]`
2. Power: `^`, `²`, `³`
3. Unary: `-`, `not`, `!`, `~`, `¬`, `empty`, `parse`, `parse strict`, prefix intrinsics; `fail tag` in an expression has the place of its operand
4. Multiplicative: `*`, `×`, `·`, `⋅`, `/`, `÷`, `div`, `mod`, `rem`
5. Additive: `+`, `-`, `−`
6. Relational: `<`, `>`, `<=`, `>=`, `≤`, `≥`
7. Type and predicate operations: `is`, `is not`, `as`
8. Membership and text boundaries: `in`, `∈`, `∉`, `in values of`, `starts with`, `ends with`
9. Equality: `=`, `<>`, `≠`
10. Boolean conjunction: `and`, `∧`
11. Boolean exclusive-or: `xor`, `⊕`
12. Boolean disjunction: `or`, `∨`
13. Collection zip: `zip`
14. Collection intersection: `&`
15. Collection union: `|`
16. Presence fallback: `default`
17. Implication: `->`, `→`, `⇒`
18. Guarded choice: `value when condition, otherwise fallback`

Power accepts at most one `^` or superscript suffix at each unparenthesized
power node; its right operand is unary, which makes `a ^ b ^ c` right-associative.
A power applies only to a power base: a postfix expression, an intrinsic call
such as `atan2(y, x)`, or a unary intrinsic with a parenthesized operand (see
[Prefix Intrinsics and Selectors](#prefix-intrinsics-and-selectors)). A unary
operator or a unary intrinsic without parentheses ends with its operand, so
`-x² ^ 2` is a syntax error like `x² ^ 2`.
Parentheses override precedence. The fixed Unicode aliases are token aliases and
have exactly the semantics and precedence of their ASCII counterparts.

The complete Unicode token aliases are:

| ASCII or word form | Unicode alias | Meaning |
| --- | --- | --- |
| `*` | `×`, `·`, `⋅` | multiplication |
| `/` | `÷` | floating division |
| `-` | `−` | subtraction or unary negation |
| `<=`, `>=`, `<>` | `≤`, `≥`, `≠` | comparison |
| `and`, `or`, `xor`, `not` | `∧`, `∨`, `⊕`, `¬` | boolean operators |
| `x in y`, `not (x in y)` | `x ∈ y`, `x ∉ y` | membership and negated membership |
| `->` | `→`, `⇒` | implication |
| `=>` | `↦` | selector projection |
| `sqrt`, `cbrt` | `√`, `∛` | unary root intrinsics |
| `x ^ 2`, `x ^ 3` | `x²`, `x³` | square and cube postfix forms |
| `infinity`, `pi`, `e`, `tau` | `∞`, `π`/`∏`, `ℇ`, `τ` | numeric constants |
| `degree` | `°` | degree quantity name and literal suffix |

### Boolean Logic

Predicate declarations must statically evaluate to `:Boolean` or `nothing`.
Use `as :Boolean` when coercion is intentional. Predicate-call results, including
extension predicates used through `is`, are normalized to boolean or `nothing`.

Conditions and logical operators use a three-state truth view:

| Value | Truth view |
| --- | --- |
| `:Boolean` | its boolean value |
| number, quantity, or percentage | false for numeric zero, true otherwise |
| text | true for ASCII-case-insensitive `true` or exact `1`; false otherwise |
| tag | false, including `#true` and `#false` |
| vector or point | false when every component is zero; true otherwise |
| `nothing` with or without a [reason](#failures), list, map, record, range, dice, series, message, or handler | indeterminate |

Logical operators return `nothing` for an indeterminate result. Their complete
truth tables are:

| `a` | `b` | `a and b` | `a or b` | `a xor b` | `a -> b` |
| --- | --- | --- | --- | --- | --- |
| false | false | false | false | false | true |
| false | true | false | true | true | true |
| true | false | false | true | true | false |
| true | true | true | true | false | true |
| false | unknown | false | unknown | unknown | true |
| true | unknown | unknown | true | unknown | unknown |
| unknown | false | false | unknown | unknown | unknown |
| unknown | true | unknown | true | unknown | true |
| unknown | unknown | unknown | unknown | unknown | unknown |

`not` swaps true and false and returns `nothing` for unknown.

`if`, selector predicates, and guarded-choice conditions pass only for a true
truth view. False and indeterminate values do not pass.

Implication `A -> B` is right-associative. It is true when `A` is false or `B` is
true; it is false when `A` is true and `B` is false; unresolved cases produce
`nothing`.

### Guarded Choice

Guarded choices select the first value whose condition is true. `when` and
`otherwise` are keywords; `then` is a contextual keyword in condition-first choices.

```ges
let status be
  #dead when hp <= 0,
  #wounded when hp < maxHp,
  otherwise #healthy
```

> **Since: 0.4.0** — condition-first choices

The condition-first spelling is an equivalent expression:

```ges
let status be
  when hp <= 0 then #dead,
  when hp < maxHp then #wounded
  otherwise #healthy
```

Both spellings have the same precedence, evaluation order and result. Choose one
spelling for an entire choice; mixing value-first and condition-first branches
in the same chain is invalid. Separate branches with commas, optionally followed
by `or`, as in the value-first form. A comma before `otherwise` is optional.
Newlines may separate the keywords and expressions. `then` separates each
condition from its result; `otherwise` is required. Branch results are expressions,
not statement blocks. Use parentheses to nest either spelling inside a condition,
branch result, fallback or higher-precedence expression.

Branch conditions are evaluated in source order. The first condition whose truth
view is true selects its associated value; false and indeterminate conditions are
skipped. Evaluation stops at the first true condition: later conditions and branch
values are not evaluated, and of the selected branch only its value is. If none is
true, only the `otherwise` expression is evaluated. Like `default`, the choice
short-circuits (see [Expressions and Operators](#expressions-and-operators)).

### Predicate Sugar

> **Since: 0.4.0** — parameterless `is name`

Parameterless script predicates can be called as `is name` or `is not name`,
equivalent to `name()` and `not name()`. This is a primary expression, available
wherever expressions are accepted, not only in `if` conditions. It consumes only
the predicate name; following logical operators belong to the surrounding expression.
Newlines may separate `is`, the optional negation operator, and the name.
The target must resolve to a predicate with zero parameters; functions, local
values, unary-only predicates and extension references are not eligible.
Other overloads of the same predicate name do not affect this zero-parameter lookup.
The optional negation accepts the same spellings as ordinary `not`.

```ges
predicate drawable() be true
let available be is drawable
if is not drawable { emit Blocked() }
```

Unary predicates can be used with `is`:

```ges
predicate high(_ value) be value > 50

let ok be value is high
let notOk be value is not high
```

Extension predicates can use the same shape:

```ges
let visible be unit is :sensor.visible
```

### Domain Phrases

The parser accepts several readable comparison forms:

```ges
value is at least 10
value is at most 10
value is between 10 and 20
value is not between 10 and 20
value is less than 10
value is more than 10
value is 10 or less
value is 10 or more
value is empty
value has value
```

> **Since: 0.4.0** — inclusive range comparisons

`value is between lower and upper` is an inclusive range check with the same
comparison and three-valued Boolean semantics as `value >= lower and value <= upper`,
except that `value` is evaluated exactly once. Evaluation is left to right: value,
lower bound, then (unless the lower comparison is `false`) upper bound. A `nothing`
lower comparison does not short-circuit. `is not between` negates the complete
result using ordinary `not` semantics. Bounds are not reordered or clamped.
Each bound accepts an additive expression; parenthesize more complex expressions.
The separating `and` belongs to the range check; a following `and` combines the
completed check with the next condition. `between` remains a contextual word.

### Prefix Intrinsics and Selectors

```ges
items[:count]
chance 25%
map[:keys]
map[:values]
map[:entries]
abs value
ln value
exp value
sin value
cos value
tan value
asin value
acos value
atan value
sqrt value
√ value
cbrt value
∛ value
floor value
ceil(value)
truncate value
round half even value
round half up value
round half down value
rad degrees
deg radians
wrap degree value
clamp value between 0 and 100
min of a and b and c
max of a and b and c
```

`min of` and `max of` give the smallest or greatest operand itself, the first of
several equal ones. Numbers, percentages and Booleans compare by their number and
need one unit. A date or time compares only within its type, as in
[Time](Semantics/Time.md#comparison). Any other pair, also a Dice and a number,
orders by the ranks of [Determinism](Semantics/Determinism.md#values) and within
a rank by the finer order given there: `min of 5 and "a"` is `5`, and Bytes
compare byte by byte and rank behind Lists and Maps. An operand that is `nothing`
gives `nothing`.

`x[:count]` counts Unicode scalar values in text and raw tag text, so
`#active[:count]` is `6`.

`x[:keys]`, `x[:values]`, and `x[:entries]` are defined only for maps and
map-backed custom type values. `x[:keys]` returns a list of `:Text` keys,
`x[:values]` returns the corresponding values, and `x[:entries]` returns maps
with `key` and `value` fields, where `key` is always `:Text`. These projections
preserve the complete key text, including empty strings and text that is not a
valid tag, regardless of whether a key was originally supplied as text or a tag.
All three projections use stable Unicode-scalar key order. If the operand is
`nothing`, the result is `nothing`; if the operand is any other non-map value,
the result is also `nothing`.

Square and cube roots lower to powers with exponents `0.5` and `1/3`. `exp`
is the natural exponential counterpart of `ln`.

Unary intrinsics accept either `operation expression` or
`operation(expression)`. `floor`, `ceil`, `truncate`, and the three `round`
forms round the operand's [numeric view](#numbers) to an integer using
[Number semantics](Semantics/Numbers.md), so Booleans round as `0` or `1` and
dice as the sum of their rolls; an operand without a numeric view, such as a
Vector, Point, Text or List, produces `nothing`. `rad`
converts degrees to unitless radians; `deg` converts unitless radians to a degree
quantity; `wrap degree` reduces a unitless or degree-valued angle to `[0°, 360°)`.
`chance` accepts a unitless percentage or numeric probability: integer inputs and
numeric magnitudes outside `[-1, 1]` are interpreted as percentages, values at or
below zero are false, values at or above one are true, and invalid, unit-bearing,
or non-finite inputs produce `nothing`.

`sin`, `cos`, and `tan` accept unitless radians or degree quantities and return a
unitless number. `asin` and `acos` accept unitless numbers in `[-1, 1]`; `atan`
accepts any unitless number. Invalid domains, incompatible units, unsupported
values, and `nothing` produce `nothing`. Transcendental portability follows
[Number semantics](Semantics/Numbers.md).

> **Since: 0.5.0** — parenthesized intrinsic as power base

When the first token after the intrinsic word, including the mode words of
`round half even`, `round half up`, `round half down` and `wrap degree`, is `(`,
whitespace, comments and line breaks between them included, that parenthesis
opens the intrinsic's whole operand, which ends at its matching `)`. Such an
intrinsic is a power base like the call form `atan2(y, x)`: `floor(x) ^ 2` and
`floor (x) ^ 2` are `(floor x) ^ 2`, `floor(x)²` squares the floor,
`sqrt(16) ^ 2` and `√(16) ^ 2` are `16`, and, since a power binds tighter than
unary minus, `-floor(x) ^ 2` is `-((floor x) ^ 2)`. Without parentheses the
operand is a unary expression that takes the power itself: `floor x ^ 2` is
`floor (x ^ 2)` and `sqrt x²` is the root of `x²`. A postfix suffix such as
`.y` or `[...]` cannot follow the closing parenthesis; parenthesize the whole
intrinsic instead, as in `(floor(x)).y`.

### Multi-argument navigation intrinsics

The following forms require parentheses and comma-separated arguments. Incorrect
arity is a compile error.

| Form | Accepted arities | Result |
| --- | ---: | --- |
| `atan2(y, x)` | 2 | unitless angle in radians; `(0, 0)` is `0` |
| `hypot(x, y)` / `hypot(x, y, z)` | 2 or 3 | Euclidean length retaining the common component unit |
| `distance(a, b)` | 2 | absolute scalar difference or distance between compatible vectors/points |
| `distance(x1, y1, x2, y2)` | 4 | two-dimensional distance |
| `distance(x1, y1, z1, x2, y2, z2)` | 6 | three-dimensional distance |
| `distance squared(...)` | 2, 4, or 6 | corresponding squared distance |
| `length squared(value)` | 1 | squared scalar magnitude or squared vector/point length |
| `length squared(x, y)` / `length squared(x, y, z)` | 2 or 3 | squared component length |
| `normalize(value)` | 1 | unitless vector from a vector or point |
| `normalize(x, y)` / `normalize(x, y, z)` | 2 or 3 | unitless normalized vector |
| `dot(a, b)` | 2 | dot product of compatible vectors/points |
| `dot(x1, y1, x2, y2)` | 4 | two-dimensional dot product |
| `dot(x1, y1, z1, x2, y2, z2)` | 6 | three-dimensional dot product |
| `cross(a, b)` | 2 | three-dimensional vector cross product |
| `cross(x1, y1, x2, y2)` | 4 | scalar two-dimensional cross product |
| `cross(x1, y1, z1, x2, y2, z2)` | 6 | three-dimensional vector cross product |
| `angle between(a, b)` | 2 | unitless angle in radians between compatible vectors/points |
| `angle between(x1, y1, x2, y2)` | 4 | two-dimensional angle |
| `angle between(x1, y1, z1, x2, y2, z2)` | 6 | three-dimensional angle |

Numeric component overloads require numeric operands with one common unit.
Object-pair overloads require matching spatial kinds and units. Dot, cross,
squared-distance, and squared-length results are unitless because the closed
unit set has no squared or general product units. Normalizing a zero vector and computing an
angle with a zero-length operand produce `nothing`. Unsupported operand shapes,
incompatible units, and absent operands likewise produce `nothing`.

### Declared constants and mathematical constants

A declared constant has program-wide scope and is replaced by its literal value
during compilation:

```ges
constant $maximumHealth be 100
constant $readyLabel be 'ready'
constant $defaultRange be 25m

on Start {
  emit Ready(label: $readyLabel, health: $maximumHealth)
}
```

The initializer must be one scalar literal: `nothing`, boolean, number,
percentage, quantity, text, or tag. Unary minus is part of an otherwise numeric
literal initializer. Lists, maps, records, calls, operators, and references to
other constants are not constant initializers. Constant declarations from all
sources in one program share one namespace; duplicate and unresolved names are
static errors. Constants generate no runtime bindings, registers, or bytecode of
their own.

Named scalar constants participate in constant folding and static operand-kind
recognition like their literal values. In particular, multiplying two declared
integer constants such as `48` and `128` folds to `6144`; a declared scalar factor
with a dynamic operand does not require Cartesian list dispatch. Debug source
attribution for substituted or folded values identifies the expression's use
site, not the constant declaration, including after a binary roundtrip.

In particular, unary minus cannot prefix a text, tag, boolean, or `nothing`
constant initializer; this is a syntax error rather than a runtime conversion.

Mathematical constants are built-in keywords, not declared `$` names or tags:

```ges
infinity
0 - infinity
pi      // aliases: π, ∏
e       // alias: ℇ
tau     // alias: τ
```

Tags use `#name`. `#true`, `#false`, `#pi`, and `#infinity` are ordinary tag
values without boolean or numeric meaning. `:name` is reserved for selectors,
types, and namespace-like extension references.

## Types and Values

### Built-in Types

The source language recognizes these built-in types:

- `:Nothing` (`value is nothing` remains the dedicated nothing check)
- `:Boolean`
- `:Number`
- `:Percentage`
- `:Quantity(none)` and `:Quantity(unit)` for every unit name in [Quantities](#quantities), such as `:Quantity(m)`, `:Quantity(m/s)` or `:Quantity(°/s)`
- `:Vector`
- `:Point`
- `:Series`
- `:Range`
- `:Message`
- `:Handler`
- `:HandlerSet` ([handler sets](#handler-sets), *Since: 0.7.0*)
- `:Type` ([type values](#type-values), *Since: 0.7.0*)
- `:Tag`
- `:Text`
- `:List`
- `:Map`
- `:Dice`
- `:Bytes`
- `:Instant`, `:DateTime`, `:Date`, `:Time`, `:YearWeek`, `:YearMonth` and `:Duration` ([date and time values](#date-and-time-values), *Since: 0.7.0*)

[Handle types](#handles), written `@Name`, come from schema sources and are no built-in types. *Since: 0.7.0.*

### Casts

An explicit `as TypeReference` cast reshapes a value when the target type has a
defined representation. A cast that cannot produce that representation returns
`nothing`, except that collection casts deliberately produce the empty target for
unsupported scalar inputs as listed below. Built-in constructor syntax with one
unlabeled argument, such as `:Text(value)` or `:Dice(values)`, has the same
semantics as the corresponding cast. `:Vector` and `:Point` additionally have
component constructors.

| Target | Cast behavior |
| --- | --- |
| `:Nothing` | always `nothing` |
| `:Boolean` | true exactly when the source truth view is true; false otherwise |
| `:Number` | uses the numeric view, parses numeric text according to [Number semantics](Semantics/Numbers.md#text-and-number-conversion), or reads series term zero; failure is `nothing` |
| `:Percentage` | interprets a finite unitless numeric view as a ratio, or parses numeric text, according to [Number semantics](Semantics/Numbers.md#conversion-to-percentage); failure is `nothing` |
| `:Quantity(unit)` | applies the unit to numeric or spatial input that is unitless or already has that unit; a conflicting unit is invalid; `none` removes any supported unit |
| `:Text` | preserves existing Text and formats data values according to [Text semantics](Semantics/Text.md#text-output-of-data-values); numeric spellings and roundtrip guarantees are defined in [Number semantics](Semantics/Numbers.md#numeric-text-output-and-roundtrip) |
| `:Tag` | follows the strict tag rules below |
| `:Vector`, `:Point` | follows the structural conversion rules below |
| `:List` | preserves lists; expands text/tags into Unicode scalars, spatial values into three components, dice into rolls, and ranges into terms; unsupported values become `[]` |
| `:Map` | preserves maps; exposes record/external fields and spatial `x`, `y`, `z`; unsupported values become `[:]` |
| `:Dice` | preserves dice; converts a list of positive Int32 integer rolls; a non-list becomes empty dice and an invalid list becomes `nothing` |
| `:Bytes` | preserves bytes; converts a list of unitless integers from 0 to 255 and hexadecimal Text as in `:Bytes("…")`; anything else is `nothing` |
| `:Range`, `:Series`, `:Message`, `:Handler` | preserves the same runtime kind and returns `nothing` for another kind |
| custom record | preserves the same record type or invokes that record constructor from a map; other values become `nothing` |
| known schema type | preserves a Record of that type; a handle gives its state and a Record of a projection's source its projection as described for [handles](#handles) and [projections](#projections); other values, Maps included, become `nothing` ([Schemas](Schemas.md#schema-types-in-scripts)) |

Tag casts are strict. A runtime tag name is valid only when it matches the same
shape as `#` tag names: the first character must be a lowercase ASCII letter,
followed by ASCII letters or digits. Empty tags, numeric text, unit text,
punctuation, whitespace, brackets,
and colons inside the value are invalid tag names. `nothing as :Tag` is
`nothing`; numeric values and quantities
cast to `:Tag` as `nothing`; formatted vector, point, list, map, dice, and range
text also cast to `:Tag` as `nothing` because those strings are not valid tag
names. Existing valid tags remain unchanged. Text casts to `:Tag` only when the
text is a valid tag name; the text values `'true'`, `'True'`, `'false'`, and
`'False'` are normalized to `#true` and `#false`. Boolean casts to `:Tag` also
write `#true` or `#false`.

Text casts are formatting casts and keep using the value's text representation;
they do not require the formatted text to be a valid tag. Numeric text casts use
explicit `as :Number` and `as :Percentage`, with the grammar,
suffix interpretation, and rounding rules owned by
[Number semantics](Semantics/Numbers.md#text-and-number-conversion).
Invalid numeric text casts to `nothing`.

Vector and point casts are structural conversions. A vector can be cast to a
point by copying `x`, `y`, `z`, and the optional unit; a point can be cast to a
vector the same way. This is a type reshape, not vector/point arithmetic.

Spatial casts from a number, percentage, boolean, tag with a numeric view, dice,
list, range, map, or record read up to three components and fill missing
components with zero. List items and named `x`, `y`, `z` fields must be finite
numeric values. Direct numeric inputs become the `x` component. An invalid
component makes the whole result `nothing`.

### Parse expression

`parse` is a reserved prefix keyword at unary precedence. Its operand may be
parenthesized when a complete lower-precedence expression is required:

```ges
let value be parse input
let restored be parse (value as :Text)
```

For example, `parse input as :Number` means `(parse input) as :Number`.
Literal recognition, quoted Text decoding, and the exact original-Text fallback
are owned by [Text semantics](Semantics/Text.md#literal-recognition-from-text).

> **Since: 0.5.0** — strict literal parsing

`parse strict` recognizes the same literals but produces the failure `#invalidText`
([Reasons of GES](#reasons-of-ges), *Since: Unreleased*) instead of the
original Text when its operand is not a complete data literal:

```ges
let energy be parse strict input
let level be parse strict input default #standard
```

`strict` directly after `parse` on the same line is always the mode word, never
the operand. To parse a binding named `strict`, write `parse (strict)` or
`parse strict strict`; `parse strict` without a further operand is a syntax error.

> **Since: 0.5.0** — GES documents

Hosts read configuration and content files written with the same data literals
from [GES documents](Documents.md) (`.gesd`). Documents are not scripts; `parse`
itself is unchanged.

### Explicit data constructors

> **Since: 0.2.0**

Existing literal forms remain valid. Built-in type constructors are additional
source expressions and their data-only argument forms are recognized by `parse`.

```ges
let measured be :Number(100.3, "s")
let percentage be :Percentage(0.1)
let absent be :Nothing()
let sequence be :Range(from: 1, to: 5, step: 2)
let seriesValue be :Series(fibonacci, offset: 3)
let signature be :Handler(Done(value, _, _))
let message be :Message(Done(value: 10) with #ready)
let snapshot be :Record("Hit", [amount: 100])
let blocked be :Failure(#blocked, [cell: 7])
```

`:Boolean(value)`, `:Text(value)`, `:Tag(value)`, `:List(value)`,
`:Map(value)`, `:Dice(value)`, `:Bytes(value)` and the one-argument numeric/spatial forms retain
their cast behavior. The single argument may also use the label `value`
(except spatial forms, which retain their component labels); `:Text` and `:Bytes`
alternatively take the label `utf8` for the [UTF-8 conversion](#bytes). `:Dice[...]` remains a deterministic result literal,
and `:Bytes[...]` a Bytes literal.
`:Number(value, unit)` accepts empty Text and every `:Quantity(...)` unit name
from [Quantities](#quantities), such as `none`, `m`, `second`, `m/s` or
`deg/s`; prefixed spellings and unknown names yield `nothing`, as does a
conflicting existing unit. Percentage construction uses the numeric ratio.
`:Failure(tag)` and `:Failure(tag, details)` give a [failure](#failures) with the rules of [`fail`](#fail), without ending
anything; both arguments may be labeled `tag` and `details` (**Since: Unreleased**). `Failure` is a built-in type name, so a record cannot have it (`validate.duplicateType`);
as the target of a cast, a check or a type declaration it is `validate.invalidTypeConstructor`.
`:Range(from, to, step)` defaults its step to 1 and takes unitless numbers; a Percentage counts as its ratio, as in
`from 0 to 1 step 50%`. `:Series(kind, offset)` accepts
`fibonacci`/`factorial` (bare or quoted, also with the label `kind`), defaulting
offset to zero; it must be a nonnegative unitless integer. A labeled `:Range` needs
both `from` and `to`. Range and Series remain lazy.

> **Since: 0.5.0** — message names, positional tags and tag checks of these forms

`:Message(...)` explicitly distinguishes a message instance, including an
argumentless one, from `:Handler(Name(labels))`. Both name a message with its
uppercase message name. A lowercase name is a variable or, with an argument list, a
call of a function or predicate. This also applies to `initialization` and
`undeliverable`, which only the host uses as entry points and which can never be
called, so `:Message(initialization())` calls a function and `parse` and documents do
not recognize it. In source, `:Message(Done)` is short for `:Message(Done())`, as `emit Done` is for `emit Done()`;
Text and documents write the argument list. Tags of a message name follow `with`.
`:Message(value, tags)` returns a new Message with the tags added to those of the
Message `value`, unlike `with` on a send, which replaces them. The labels `value` and
`tags` are `validate.invalidTypeConstructor`. The literal `nothing`, also inside a list literal, and a constant with that value are
no tags (`validate.invalidTag`), and a tag value that is `nothing` at runtime makes the tag
clause invalid like any other invalid tag. `:Record` and `:Failure` build values and are
no types: as the target of a cast or check, as the type of a parameter or field and as the element type of a List each is
`validate.invalidTypeConstructor`. A check names the record, `value is :Hit`, and [`value is failure`](#asking-for-a-failure) asks for a failure. Handler labels describe data,
not local variable bindings; repeated `_` labels are allowed.

`:Record(type, fields)` requires a Text name of the
[`TypeName`](Semantics/Text.md#portable-name-grammars) grammar and a Map. It creates
immutable typed data directly. It does not require a Record definition or invoke
its constructor. `:Hit(...)` retains the ordinary declared constructor behavior.
A constructor of an [external type](PublicApi.md#external-type-api) takes its arguments by label, in any order, and needs exactly the labels of one constructor the
type declares in its [schema](Schemas.md#external-types); `:Box(lower: a, size: b)` is `validate.invalidTypeConstructor`, although both are fields of the type.
Arguments in a source expression evaluate in source order, whatever order a declaration has. Invalid constructor
shapes are compile diagnostics; invalid converted values produce `nothing`.
Runtime recognition and execution from Text are owned by
[Text semantics](Semantics/Text.md#explicit-data-forms).

### Text splitting

> **Since: 0.2.0**

`text[:split on separator]` evaluates a nonempty Text separator and splits by
exact scalar sequence. Empty pieces become `nothing`; nonempty pieces remain
Text without trimming or literal recognition. An empty/non-Text separator or a
non-Text receiver yields `nothing`.

`text[:split on whitespace]` merges runs of GES [white space](Semantics/Text.md#white-space).
Leading/trailing runs are discarded; empty or whitespace-only Text yields `[]`. `whitespace` is contextual in this selector.

```ges
let parts be "A,,B,"[:split on ","] // ["A", nothing, "B", nothing]
let words be " Hello   world "[:split on whitespace] // ["Hello", "world"]
```

This operation performs no CSV quoting, escaping or tabular interpretation.

### Type checks

`value is TypeReference` and `value is not TypeReference` test without converting.
`is :Number` and `is numeric` use the same numeric-view test. `is integer` and
`is fractional` are numeric checks rather than type names. `is :Map` is true for
plain maps and map-backed custom values. Quantity checks require the exact unit
and accept numeric, vector, or point values. Other built-in checks require the
corresponding runtime kind; `is failure` asks for a [failure](#asking-for-a-failure); a custom check requires the exact declared or
external type name. An external value never passes as a Record type the Program
knows, a script record, the record of an internal store or a known schema type,
even under the same name ([Schemas](Schemas.md#schema-types-in-scripts));
*Since: 0.7.0*. `nothing` is written without `:` in casts and checks.

Custom record types are type references using the same `:name` syntax:

```ges
record :Unit as {
  hp: :Number,
  name: :Text
}
```

The schema types a Program knows through its [imports](#imports) are type references
too, in parameter hints, casts and checks, with fields the validator knows; they have no
constructor ([Schemas](Schemas.md#schema-types-in-scripts)). *Since: 0.7.0.*

### Numbers

The normative cross-language rules for Int64 overflow, binary64 special values,
rounding, negative division/modulo, ULP comparison, transcendental functions,
and canonical conformance JSON are defined in
[Number semantics](Semantics/Numbers.md). Implementations must
not inherit these semantics from host-language overflow or formatting defaults.

`:Number` is the source-level numeric type. Runtime values are represented as
integer when a finite result is exactly integral and fits signed 64-bit;
otherwise they are represented as IEEE 754 double precision. Equality uses a
strict numeric comparison for integer-only values and a two-ULP tolerant
comparison wherever double precision values participate.

Numeric operations distinguish absence from invalid mathematics. If any operand
of a numeric operation is `nothing`, the result is `nothing`. When all operands
are present but the operation cannot be computed as valid mathematics, the
result is numeric `NaN`, which scripts see as the failure `#invalidMath`
([Reasons of GES](#reasons-of-ges), *Since: Unreleased*).

Examples of invalid mathematics include non-numeric operands in numeric
operators, incompatible quantity units, invalid vector or point arithmetic, and
`mod`/`rem` by zero. Scalar `/` follows IEEE floating-point behavior, so
division by zero can produce `Infinity`, `-Infinity`, or `NaN`.

Vector and point arithmetic is intentionally not symmetric. Vectors support
`vector + vector`, `vector - vector`, `vector * scalar`, `scalar * vector`, and
`vector / scalar` when units are compatible and the scalar is computable.
Points support affine operations only: `point + vector` and `point - vector`
produce points, while `point - point` produces a vector. Point scaling is not
valid mathematics: `point * scalar`, `scalar * point`, `point / scalar`,
`scalar / point`, and point operands in `div`, `mod`, or `rem` produce numeric
`NaN` unless one operand is `nothing`, in which case the result is `nothing`.
Unary negation follows the same model: `-vector` negates each component, while
`-point` is invalid mathematics and produces numeric `NaN`.

> **Since: 0.5.0** — quantity squares, cubes and roots

Power with quantity units follows the closed unit set. A quantity may be raised
only to a unitless numeric exponent: `0` gives a unitless value and `1` keeps the
unit; booleans participate in the normal lenient numeric coercion, so
`10m ^ true` is `10m` and `10m ^ false` is unitless `1`. Exponents `2` and `3`
take the unit of the corresponding product in the
[derivation table](#quantities), so `(3m)²` is `9m²` and `(2m)³` is `8m³`. The
exponents `0.5` and binary64 `1/3`, which `sqrt`/`√` and `cbrt`/`∛` produce,
invert those products, so `sqrt(16m²)` is `4m` and `∛(27m³)` is `3m`. A power
whose unit has no such derivation, for example `(2s)²` or `sqrt(4m)`, is
invalid. An exponent carrying a quantity unit is invalid for every base,
including exponents `0m` and `1m` and units matching the base. Invalid quantity
powers produce numeric `NaN` unless an operand is `nothing`. These rules apply
equally to literal operands, program constants, and values supplied at runtime;
constant folding must preserve the same value and unit semantics.

Numeric checks are keyword constructs, not `:` type references:

```ges
value is numeric
value is integer
value is fractional
```

`:integer` and `:float` are not source-level type references. Use `is integer`
or `is fractional` for checks, and `as :Number` for explicit numeric casts.
`:Integer` and `:Float` are rejected with `validate.invalidTypeConstructor`
wherever a type is named, including record declarations. Other custom type names
in casts and checks need not be declared in the program: they test or convert
values whose type is bound only later, such as records that messages deliver.

Numeric checks and implicit numeric views use the following rules. A runtime
value has an `AsNumeric` value exactly when `is numeric` is true. The explicit
`as :Number` cast uses the same numeric view, except that it may additionally
parse text as described below.

| Runtime value | `is numeric` | `is integer` | `is fractional` | Numeric view |
| --- | --- | --- | --- | --- |
| `nothing` | false | false | false | none |
| `:Boolean` | true | true | false | `false` = `0`, `true` = `1` |
| integer number | true | true | false | integer value, including quantity unit |
| float number | true | true when finite and exactly integral; otherwise false | true when finite and non-integral | float value, including quantity unit |
| percentage | true | true when the stored ratio is finite and exactly integral; otherwise false | true when finite and non-integral | stored ratio |
| dice | true | true | false | sum of rolls |
| text, tag, list, map, range, vector, point, message, handler, series, custom values | false | false | false | none |

Text values are not numeric for implicit mathematics or numeric checks:
`'100' is numeric` is false. Addition is the deliberate exception: if either
present operand is text, both `'10' + 20` and `10 + '20'` concatenate their
text representations. For a formatter that writes these integers as `10` and
`20`, both produce `'1020'`; the permitted numeric spellings are owned by
[Number semantics](Semantics/Numbers.md#numeric-text-output-and-roundtrip).
Other arithmetic operators do not parse text implicitly. An explicit
`as :Number` cast parses text according to that document's numeric text grammar;
invalid text casts to `nothing`. Series are also not numeric for implicit mathematics
or numeric checks, but an explicit `as :Number` cast reads the first term and
casts that term to a number.

Dice have a numeric view for numeric checks, explicit numeric casts, equality,
and numeric comparison: `dice is numeric` and `dice is integer` are true, and
`dice as :Number` is the sum of the rolls. Dice-specific collection operations
keep priority, so `dice + integer` adds a roll and `dice - integer` removes a
roll instead of using the dice sum.

The runtime canonicalizes every finite binary64 result that is exactly integral
and fits signed 64-bit to the integer representation. Consequently a value such
as `12.0` normally becomes an integer value immediately. The float row above
also defines checks at external/program boundaries where a noncanonical but
representable binary64 value may still be presented.

### Equality

Equality operators are `=` and `<>`/`≠`. If either operand is `nothing`, or an invalid numeric result that is
observed as `nothing`, the equality result is `nothing`; `nothing = nothing`
therefore produces `nothing`, not `true`. The reason of a [failure](#failures) never counts in a comparison.

For present operands, exact equality first tries the same numeric view used by
numeric operators. Numeric values, percentages, booleans (`false` = `0`,
`true` = `1`), and dice sums compare by numeric value when both operands have
a numeric view. Quantity units must match exactly; unitless and
unit-bearing values are not equal, including integer fast paths such as
`10 = 10m`, which is `false`. Internal `NaN` numeric values are never equal.
When either numeric side is represented as double precision, finite values
compare equal when their IEEE 754 values are within two ULPs. This handles
binary floating-point artifacts such as `0.1 + 0.2 = 0.3` without adding a
separate approximate-equality operator. Infinities compare equal only when they
have the same sign.
Text is not numeric for equality, so `'10.3' = 10.3` is false while
`('10.3' as :Number) = 10.3` is true.

If the numeric view does not apply, exact equality requires the same value kind:
tags and text compare exact Unicode-scalar sequences within their own kind, vectors and points compare `x`, `y`, `z`,
and unit, ranges compare `from`, `to`, and `step`, series compare signature and
offset, messages compare signature id, arguments, and tag sequence, handlers
compare signature id, lists compare ordered items, dice compare ordered rolls,
and maps/records/custom map-like values compare their key/value pairs. Records
also require the same declared record type. Nested collection, record, and
message values use strict structural equality without top-level numeric
coercion; the complete contract is in
[Determinism](Semantics/Determinism.md).

`abs` preserves the operand's numeric family for percentages and quantities:
absolute percentages remain `:Percentage`, and absolute quantities keep their
unit. `abs` of a Vector is its length with the Vector's unit. Any other
operand uses its numeric view, so a Boolean gives `0` or `1` and dice give the
sum of their rolls; an operand without one, such as a Point, Text or Tag,
produces `nothing`. Finite numeric results that are exactly integral are represented as
integer values.

### Quantities

Quantities attach a numeric unit to an integer or float:

```ges
let distance be 10m
let duration be 2s
let angle be 90°

let a be 100 as :Quantity(m)
let b be 90 as :Quantity(°)
let unitlessDistance be distance as :Quantity(none)
```

> **Since: 0.5.0** — units other than meter, second and degree

The unit set is closed; there is no general dimensional algebra. Each unit has
a canonical symbol, which literals, `:Quantity(...)` and formatting use, and a
portable name used by bytecode, assembler text and host APIs:

| Unit | Symbol | ASCII spelling | Portable name |
| --- | --- | --- | --- |
| degree | `°` | `deg` | `degree` |
| meter | `m` | | `meter` |
| second | `s` | | `second` |
| meter per second | `m/s` | | `meterPerSecond` |
| meter per second squared | `m/s²` | `m/s^2` | `meterPerSecondSquared` |
| kilogram | `kg` | | `kilogram` |
| newton | `N` | | `newton` |
| joule | `J` | | `joule` |
| watt | `W` | | `watt` |
| volt | `V` | | `volt` |
| ampere | `A` | | `ampere` |
| hertz | `Hz` | | `hertz` |
| square meter | `m²` | `m^2` | `squareMeter` |
| cubic meter | `m³` | `m^3` | `cubicMeter` |
| watt per square meter | `W/m²` | `W/m^2` | `wattPerSquareMeter` |
| kelvin | `K` | | `kelvin` |
| degree per second | `°/s` | `deg/s` | `degreePerSecond` |
| decibel | `dB` | | `decibel` |
| watt per kelvin | `W/K` | | `wattPerKelvin` |
| joule per kelvin | `J/K` | | `joulePerKelvin` |
| pascal | `Pa` | | `pascal` |
| kilogram per cubic meter | `kg/m³` | `kg/m^3` | `kilogramPerCubicMeter` |
| joule per kilogram | `J/kg` | | `joulePerKilogram` |
| joule per kilogram kelvin | `J/(kg·K)` | `J/(kg*K)` | `joulePerKilogramKelvin` |
| newton meter | `N·m` | `N*m`, `Nm` | `newtonMeter` |
| kilogram square meter | `kg·m²` | `kg*m^2` | `kilogramSquareMeter` |
| degree per second squared | `°/s²` | `deg/s^2` | `degreePerSecondSquared` |
| kilogram per second | `kg/s` | | `kilogramPerSecond` |
| ohm | `Ω` | `ohm` | `ohm` |
| coulomb | `C` | | `coulomb` |
| byte | `B` | | `byte` |
| byte per second | `B/s` | | `bytePerSecond` |
| display point | `dp` | | `displayPoint` |
| em | `em` | | `em` |
| newton second | `N·s` | `N*s`, `Ns` | `newtonSecond` |
| newton per meter | `N/m` | | `newtonPerMeter` |
| newton second per meter | `N·s/m` | `N*s/m`, `Ns/m` | `newtonSecondPerMeter` |
| cubic meter per second | `m³/s` | `m^3/s` | `cubicMeterPerSecond` |
| kilogram per square meter | `kg/m²` | `kg/m^2` | `kilogramPerSquareMeter` |
| decibel per meter | `dB/m` | | `decibelPerMeter` |
| farad | `F` | | `farad` |
| lux | `lx` | | `lux` |
| lumen | `lm` | | `lumen` |
| tesla | `T` | | `tesla` |
| watt per meter kelvin | `W/(m·K)` | `W/(m*K)` | `wattPerMeterKelvin` |
| joule per square meter | `J/m²` | `J/m^2` | `joulePerSquareMeter` |
| henry | `H` | | `henry` |
| sievert | `Sv` | | `sievert` |
| character | `ch` | | `character` |
| meter per watt | `m/W` | | `meterPerWatt` |

Each quantity has exactly one unit: temperature is kelvin only, mass kilogram
only, and display scales such as Celsius are the host's business. The square
and cube meter carry areas and volumes, the watt per square meter carries flux
or intensity at a receiver, the decibel carries a level on a logarithmic
scale, the watt per kelvin carries thermal conductance and the joule per kelvin
heat capacity.

> **Since: 0.6.0** — pascal through coulomb

The pascal carries pressure, the kilogram per cubic meter density, the joule
per kilogram specific energy, the joule per kilogram kelvin specific heat
capacity, the newton meter torque, the kilogram square meter the moment of
inertia, the degree per second squared angular acceleration, the kilogram per
second mass flow, the ohm resistance and the coulomb charge. The ohm sign
U+2126 reads as `Ω` (U+03A9), which formatting uses. A torque and an energy
are different units even though both are a force times a distance: `N × m`
derives `J`, and `N·m` arises only from a literal, a cast or a derivation of
its own.

> **Since: 0.7.0** — byte through meter per watt

The byte carries an amount of data and the byte per second a data rate, such as
a download size or a bandwidth. `:Quantity(B)` is a number of bytes; the
separate value kind `:Bytes` holds raw data itself. The display point carries a
logical user-interface length, the em a multiple of the theme text size and the
character (`ch`, as in CSS) a multiple of the advance width of the digit zero in
the current font.
The newton second carries impulse and momentum, the newton per meter spring
stiffness and the newton second per meter damping. The cubic meter per second
carries volume flow, the kilogram per square meter area density, the decibel
per meter attenuation over distance, the farad capacitance, the lux
illuminance, the lumen luminous flux, the tesla magnetic flux density, the watt
per meter kelvin thermal conductivity, the joule per square meter energy per
area, such as a fluence or a radiant exposure, the henry inductance, the
sievert a radiation dose and the meter per watt range per power, such as how far
a radar reaches for the power it gets.

The em, the character and the display point do not convert into each other or
into meters: turning an em or a character into display points depends on the
theme and its font, and turning any of them into pixels or meters depends on
the screen, so the host converts them, as it converts kelvin into Celsius. A sievert is a unit of its own although its
dimension equals `J/kg`, as `N·m` stands beside `J`; likewise `N/m` and `J/m²`
are different units. The tesla, the henry and the sievert are storage-only
units: they keep their unit through the same-unit rules and multiplication or
division by a unitless number, but have no derivations, because the products
they would need, such as `T × m²` (weber) or `V·s/A` (henry), are outside the
closed set.

Literals additionally accept prefixed spellings as sugar. They scale the value
exactly to the base unit at compile time; the value keeps the base unit and
formats with the base symbol:

| Spelling | Value |
| --- | --- |
| `km`, `cm`, `mm` | 1000 m, 0.01 m, 0.001 m |
| `ms` | 0.001 s |
| `t` | 1000 kg |
| `kN`, `kJ`, `kW`, `kV`, `kHz` | 1000 N, J, W, V, Hz |
| `MJ`, `MW` | 1 000 000 J, W |
| `mW` | 0.001 W |
| `Wh`, `kWh` | 3600 J, 3 600 000 J |
| `cm²`/`cm^2`, `km²`/`km^2` | 0.0001 m², 1 000 000 m² |
| `mW/m²`/`mW/m^2`, `kW/m²`/`kW/m^2` | 0.001 W/m², 1000 W/m² |
| `mW/K`, `kW/K`, `MW/K` | 0.001 W/K, 1000 W/K, 1 000 000 W/K |
| `kJ/K`, `MJ/K` | 1000 J/K, 1 000 000 J/K |
| `kPa`, `hPa`, `MPa` | 1000 Pa, 100 Pa, 1 000 000 Pa |
| `kJ/kg`, `MJ/kg` | 1000 J/kg, 1 000 000 J/kg |
| `kJ/(kg·K)`/`kJ/(kg*K)` | 1000 J/(kg·K) |
| `kN·m`/`kN*m`/`kNm` | 1000 N·m |
| `mΩ`, `kΩ`, `MΩ` | 0.001 Ω, 1000 Ω, 1 000 000 Ω |
| `Ah`, `mAh` | 3600 C, 3.6 C |
| `/s` | 1 Hz |
| `µs`/`us`, `ns` | 0.000001 s, 0.000000001 s |
| `µm`/`um` | 0.000001 m |
| `rpm` | 6 °/s |
| `MHz`, `GHz` | 1 000 000 Hz, 1 000 000 000 Hz |
| `L`, `mL`, `cm³`/`cm^3` | 0.001 m³, 0.000001 m³, 0.000001 m³ |
| `mV`, `mA` | 0.001 V, A |
| `kB`, `MB`, `GB`, `TB` | 10³, 10⁶, 10⁹, 10¹² B |
| `KiB`, `MiB`, `GiB`, `TiB` | 1024, 1024², 1024³, 1024⁴ B |
| `bit` | 0.125 B |
| `kB/s`, `MB/s`, `GB/s` | 10³, 10⁶, 10⁹ B/s |
| `KiB/s`, `MiB/s`, `GiB/s` | 1024, 1024², 1024³ B/s |
| `bit/s`, `kbit/s`, `Mbit/s`, `Gbit/s` | 0.125, 125, 125 000, 125 000 000 B/s |
| `kN·s`/`kN*s`/`kNs` | 1000 N·s |
| `kN/m`, `N/mm` | 1000 N/m |
| `kN·s/m`/`kN*s/m`/`kNs/m` | 1000 N·s/m |
| `L/s`, `mL/s` | 0.001 m³/s, 0.000001 m³/s |
| `dB/km` | 0.001 dB/m |
| `mF`, `µF`/`uF`, `nF`, `pF` | 10⁻³, 10⁻⁶, 10⁻⁹, 10⁻¹² F |
| `klx` | 1000 lx |
| `klm` | 1000 lm |
| `mT`, `µT`/`uT`, `nT` | 10⁻³, 10⁻⁶, 10⁻⁹ T |
| `kJ/m²`/`kJ/m^2`, `MJ/m²`/`MJ/m^2` | 1000 J/m², 1 000 000 J/m² |
| `J/cm²`/`J/cm^2` | 10 000 J/m² |
| `mH`, `µH`/`uH` | 0.001 H, 0.000001 H |
| `mSv`, `µSv`/`uSv` | 0.001 Sv, 0.000001 Sv |
| `m/kW` | 0.001 m/W |

> **Since: 0.7.0** — the spellings from `µs` on

Every prefixed spelling scales by an exact factor, an integer times a power of
ten such as `36 × 10⁵` for `kWh`, `1024` for `KiB` or `125 × 10⁻³` for `bit`, so
the literal is rounded to binary64 once, from the exact scaled decimal. A
spelling that would need any other factor, such as a division by minutes or
hours, is not added: there are no spellings `km/h`, `L/min` or `L/h`, and the
hour appears only inside the whole spellings `Wh`, `kWh`, `Ah` and `mAh`.
`rpm` reads revolutions per minute as an angular speed, one turn of 360° per 60
seconds, not as a frequency. The prefix `µ` is written with the micro sign
U+00B5 or the Greek letter mu U+03BC, which reads the same, or as the ASCII
letter `u`; formatting uses the micro sign. Within a spelling the dot operator
U+22C5 reads as the middle dot `·` (U+00B7), which formatting uses, as the ohm
sign reads as `Ω`. The decimal prefixes of the byte use a lowercase `k`, the
binary prefixes `Ki`, `Mi`, `Gi` and `Ti`; bytes take no prefix below one.

For example `1.5kWh` is `5400000J`, `250ms` is `0.25s`, `14mW/m²` is
`0.014W/m²` and `2t` is `2000kg`; `1KiB` is `1024B`, `1bit` is `0.125B`,
`3rpm` is `18°/s` and `1L` is `0.001m³`. `/s` directly after the number reads a
rate that is not periodic, such as messages per second: `4/s` is `4Hz`; a data
rate uses `B/s`. Gram, Celsius and Fahrenheit are not units.

A literal's unit runs to the first character that cannot continue a unit
spelling, and a `(` directly after `/` opens a parenthesized part whose `)`
belongs to the unit. So `5N*m`, `3kg*m^2`, `10kg/s` and `4J/(kg*K)` are single
literals, not products or quotients; write `5N * 1m` or `10kg / 1s` with
whitespace for the operation.

The unit is written directly after the number; `2 em` is the number `2`
followed by the name `em`. Spellings are case-sensitive: `2T` is two tesla and
`2t` two tonnes, `5B` five bytes and `5dB` five decibels, and the decibel takes
no byte prefix. The longest spelling wins, so `2dp`, `5dB`, `3mT`, `2mL`,
`4Ns/m`, `4N/mm`, `1m³/s`, `2dB/m`, `8B/s`, `3kg/m²`, `5J/m²` and
`2W/(m·K)` are single literals of the units in their spellings, never a shorter
spelling followed by more text. A `d` with a digit after a number still starts a
dice pattern, as in `2d6`, because no spelling starts with `d` and a digit; a
hexadecimal literal reads its digits greedily and never takes a unit, so `0x1B`
is 27, not bytes.

Wherever number text has an exponent, as in `parse`, documents and schemas, an
`e` or `E` directly after the digits starts the exponent only when digits,
with an optional sign, follow; otherwise it starts the unit. So `2e3` is
`2000`, `2em` is two em and `1e2em` is `100em`. Source literals have no
exponent, so there `2em` is two em as well.

The spellings `KB`, `Kb` and `kb` and their rates `KB/s`, `Kb/s` and `kb/s` are
ambiguous between `kB` and `KiB`, so they are no units and readers reject them
instead of reading something else: directly after a number in source they are
the syntax error `parse.ambiguousUnit`, whose symbol is the spelling, and in a
document `document.ambiguousUnit`. The fix is `kB` or `KiB` (`kB/s` or `KiB/s`).
`parse` yields the original Text and `parse strict` the failure `#invalidText`, as for every
unrecognized text.

`:Quantity(unit)` accepts `none`, every symbol and ASCII spelling, and the long
names `meter`, `second` and `degree`; `degree/s` is accepted for `°/s` because
`°` reads as `degree`. Whitespace between the parts of a unit name is ignored and
`÷` reads as `/`, so `:Quantity(m / s)` and `:Quantity(m÷s)` are `:Quantity(m/s)`
and `:Quantity(W / m ^ 2)` is `:Quantity(W/m²)`; likewise `:Quantity(J / (kg * K))`
is `:Quantity(J/(kg·K))`. The new units follow the same rule, so `:Quantity(B/s)`,
`:Quantity(N*s/m)`, `:Quantity(W/(m*K))` and `:Quantity(dp)` are type names, while
`byte`, `KiB` or `bit` are not.
Prefixed spellings are not type names. `:Percentage` is
not a quantity unit; it is a separate value kind. The names `meter`, `second`,
`degree`, and `seconds` are not quantity types of their own. `:Quantity(none)`
removes a supported numeric or spatial unit and produces the corresponding
unitless value; as a check it matches only numeric or spatial values that are
already unitless. `none` is a unit name only in this type form and is not the
absence value `nothing`. Use `#meter` or `#degree` only when an ordinary tag
value is meant. Vectors and points may carry any unit.

Addition, subtraction, comparisons, `min`, `max` and `clamp` keep their
same-unit rules. Multiplying or dividing a quantity by a unitless number keeps
its unit, and dividing two quantities of the same unit gives a unitless number,
so `10m / 2m` is `5`. `abs` and `hypot` keep the unit, rounding follows
[Number semantics](Semantics/Numbers.md#conversion-and-rounding); trigonometry
is unchanged, and powers follow [Numbers](#numbers) with this table. Any
other product or quotient of two units follows this derivation table, where
multiplication is commutative; every other combination, such as `2N + 3J`,
`6kg * 2s` or `2K * 3K`, gives `nothing`:

| Operation | Result |
| --- | --- |
| `m / s` | `m/s` |
| `m/s × s` | `m` |
| `m / (m/s)` | `s` |
| `m/s / s` | `m/s²` |
| `m/s² × s` | `m/s` |
| `m/s / (m/s²)` | `s` |
| `° / s` | `°/s` |
| `°/s × s` | `°` |
| `° / (°/s)` | `s` |
| `kg × m/s²` | `N` |
| `N / kg` | `m/s²` |
| `N / (m/s²)` | `kg` |
| `N × m` | `J` |
| `J / m` | `N` |
| `J / N` | `m` |
| `J / s` | `W` |
| `W × s` | `J` |
| `J / W` | `s` |
| `V × A` | `W` |
| `W / V` | `A` |
| `W / A` | `V` |
| unitless `/ s` | `Hz` |
| unitless `/ Hz` | `s` |
| `Hz × s` | unitless |
| `m × Hz` | `m/s` |
| `° × Hz` | `°/s` |
| `m/s × Hz` | `m/s²` |
| `J × Hz` | `W` |
| `W / Hz` | `J` |
| `W / J` | `Hz` |
| `m/s / Hz` | `m` |
| `m/s / m` | `Hz` |
| `°/s / Hz` | `°` |
| `°/s / °` | `Hz` |
| `m/s² / Hz` | `m/s` |
| `m/s² / (m/s)` | `Hz` |
| `m × m` | `m²` |
| `m² / m` | `m` |
| `m² × m` | `m³` |
| `m³ / m` | `m²` |
| `m³ / m²` | `m` |
| `W / m²` | `W/m²` |
| `W/m² × m²` | `W` |
| `W / (W/m²)` | `m²` |
| `W / K` | `W/K` |
| `W/K × K` | `W` |
| `W / (W/K)` | `K` |
| `J / K` | `J/K` |
| `J/K × K` | `J` |
| `J / (J/K)` | `K` |
| `W/K × s` | `J/K` |
| `J/K / s` | `W/K` |
| `J/K / (W/K)` | `s` |
| `J/K × Hz` | `W/K` |
| `W/K / Hz` | `J/K` |
| `W/K / (J/K)` | `Hz` |
| `Pa × m²` | `N` |
| `N / m²` | `Pa` |
| `N / Pa` | `m²` |
| `Pa × m³` | `J` |
| `J / m³` | `Pa` |
| `J / Pa` | `m³` |
| `kg / m³` | `kg/m³` |
| `kg/m³ × m³` | `kg` |
| `kg / (kg/m³)` | `m³` |
| `kg/m³ × J/kg` | `Pa` |
| `Pa / (J/kg)` | `kg/m³` |
| `Pa / (kg/m³)` | `J/kg` |
| `J / kg` | `J/kg` |
| `J/kg × kg` | `J` |
| `J / (J/kg)` | `kg` |
| `J/kg / K` | `J/(kg·K)` |
| `J/(kg·K) × K` | `J/kg` |
| `J/kg / (J/(kg·K))` | `K` |
| `J/K / kg` | `J/(kg·K)` |
| `J/(kg·K) × kg` | `J/K` |
| `J/K / (J/(kg·K))` | `kg` |
| `kg × m²` | `kg·m²` |
| `kg·m² / kg` | `m²` |
| `kg·m² / m²` | `kg` |
| `°/s / s` | `°/s²` |
| `°/s² × s` | `°/s` |
| `°/s / (°/s²)` | `s` |
| `°/s × Hz` | `°/s²` |
| `°/s² / Hz` | `°/s` |
| `°/s² / (°/s)` | `Hz` |
| `kg / s` | `kg/s` |
| `kg/s × s` | `kg` |
| `kg / (kg/s)` | `s` |
| `kg × Hz` | `kg/s` |
| `kg/s / Hz` | `kg` |
| `kg/s / kg` | `Hz` |
| `V / A` | `Ω` |
| `Ω × A` | `V` |
| `V / Ω` | `A` |
| `A × s` | `C` |
| `C / s` | `A` |
| `C / A` | `s` |
| `A / Hz` | `C` |
| `C × Hz` | `A` |
| `A / C` | `Hz` |
| `V × C` | `J` |
| `J / V` | `C` |
| `J / C` | `V` |
| `B / s` | `B/s` |
| `B/s × s` | `B` |
| `B / (B/s)` | `s` |
| `N × s` | `N·s` |
| `kg × m/s` | `N·s` |
| `N·s / kg` | `m/s` |
| `N·s / s` | `N` |
| `N/m × m` | `N` |
| `N / m` | `N/m` |
| `N·s/m × m/s` | `N` |
| `m³/s × s` | `m³` |
| `m³ / s` | `m³/s` |
| `kg/m² × m²` | `kg` |
| `kg / m²` | `kg/m²` |
| `dB/m × m` | `dB` |
| `F × V` | `C` |
| `C / V` | `F` |
| `lm / m²` | `lx` |
| `lx × m²` | `lm` |
| `J / m²` | `J/m²` |
| `J/m² × m²` | `J` |
| `W/(m·K) × m` | `W/K` |
| `W/K / m` | `W/(m·K)` |
| `W/K / (W/(m·K))` | `m` |
| `m / W` | `m/W` |
| `m/W × W` | `m` |
| `m / (m/W)` | `W` |

> **Since: 0.7.0** — the derivations from `B / s` on

So `1 / 2s` is `0.5Hz`; use `as :Quantity(none)` when a plain number is
needed. The derivations apply to numbers and to a vector multiplied or divided
by a number. Integer division (`div`), `mod`, `rem`, points and percentages
keep their derivation-free rules, so `10m div 2s` and `50% / 2s` are `nothing`.

The table derives no radians: a torque over a moment of inertia,
`N·m / kg·m²`, would be an angular acceleration in rad/s², not °/s², so it
gives `nothing`, as does a torque times an angle. A squared speed is not a
specific energy, so `3m/s * 3m/s` is `nothing` too.

The new derivations list their quotients explicitly: `N·s / N`, `N / (N/m)`,
`m³ / (m³/s)` or `J / (J/m²)`, for example, give `nothing`. `2T * 3m²`, a tesla
times an area, is `nothing` as well, and so is every product or quotient with a
henry, a sievert, an em, a character or a display point other than by a
unitless number or the same unit.

The decibel has no derivations apart from an attenuation over a distance,
`dB/m × m`: a level never converts to or from watts, so
`3dB * 2W` is `nothing`. Same-unit rules apply as for every unit, so levels add
(`3dB + 3dB` is `6dB`), compare and pass through `min`, `max`, `clamp` and
`abs`; multiplying or dividing by a unitless number keeps `dB`, so `6dB * 0.5`
is `3dB`, and `6dB / 2dB` is `3`. A percentage scales and offsets a quantity by
its own magnitude, which has no meaning for a logarithmic level: every
arithmetic combination of a `dB` operand with a percentage, such as
`6dB + 50%`, `6dB * 50%` or `50% * 6dB`, gives `nothing`. The mapping of a
control position to a level belongs to the host or the script. A decibel per
meter is a rate of change of a level rather than a level, so it accepts
percentages like every other unit: `2dB/m * 50%` is `1dB/m`.

### Percentages

A percentage literal stores a ratio:

```ges
25%       // ratio 0.25
100%      // ratio 1.0
```

Explicit Percentage casts and their Number/Text roundtrip guarantees are owned
by [Number semantics](Semantics/Numbers.md#conversion-to-percentage).

Percentages can be combined with percentages. For value-plus-percentage forms,
the non-percentage value must be on the left:

```ges
10m + 50%     // 15m
10m - 50%     // 5m
50% + 10m     // invalid numeric result
```

In multiplication with a non-percentage scalar or quantity, percentages behave
as their stored ratio and the result follows the other operand's value family:
`10% * 10` and `10 * 10%` both produce numeric `1`, while `10% * 10m` and
`10m * 10%` both produce `1m`.

### Text and Tags

Text is quoted. Tags are lowercase symbolic values:

```ges
let name be 'Scout'
let state be #active
```

Tags are not empty. Tags are text-like symbolic values: they use the same raw
text as quoted text values, but are written without quotes and must follow the
tag naming rules. Text and tags can be used interchangeably for map keys, member
lookup selectors, text containment, and text boundary operations.

Text preserves its exact Unicode scalar sequence without normalization. Text
length, positional indexing, iteration, text-to-list conversion, and terminal
operations count or return Unicode scalar values rather than UTF-8 bytes,
UTF-16 code units, or grapheme clusters. Indexes remain 1-based. Equality is
exact and ordering is lexicographic by Unicode scalar value; see
[Text semantics](Semantics/Text.md).

### Bytes

> **Since: 0.5.0**

Bytes are an immutable sequence of bytes for opaque host data such as hashes,
identifiers and encoded records. A Bytes literal lists integer literals from 0
to 255, in decimal or hexadecimal; `:Bytes("…")` reads pairs of hexadecimal
digits in either case, which single spaces may separate:

```ges
let header be :Bytes[0xa0, 183, 11]
let hash be :Bytes("a0b7 0b")      // the same bytes
let empty be :Bytes[]
```

Items of `:Bytes[...]` follow the rules of `:Dice[...]` items: signs,
fractions, expressions, names and units are syntax errors. `as :Bytes` and
`:Bytes(value)` keep Bytes, convert a List whose items are all unitless integers
from 0 to 255, and read hexadecimal Text as `:Bytes("…")` does; every other
value, and Text with an incomplete pair or another character, gives `nothing`.
`as :Text` writes the canonical literal, lowercase pairs without spaces such as
`:Bytes("a0b70b")`, which `parse` and documents read back; `as :List` gives
the bytes as Int64 numbers.

Bytes count their bytes, index from 1 to an Int64 number from 0 to 255 and
iterate in order. `x in bytes` is true for a unitless integer equal to one of
the bytes, and `:contains any`, `:contains all`, `[:first]`, `[:last]` and
`[:single]` treat Bytes as the List of those numbers. Equality compares the bytes exactly; ordering is lexicographic by
unsigned byte, so a prefix comes first ([Determinism](Semantics/Determinism.md)).
Empty Bytes are `empty`. Like Lists, Bytes are neither true nor false in
Boolean logic. Bytes are not numeric, not Text and no List.

`[:take first n]`, `[:take last n]`, `[:drop first n]` and `[:drop last n]`
give Bytes; a count beyond the length selects all bytes or none. `:take` and
`:drop` with `highest` or `lowest`, as well as `:reverse` and the other list
selectors that reorder, give `nothing` for Bytes. `bytes + bytes` concatenates;
see [Collection Operators](#collection-operators) for the other operands.

`:Bytes(utf8: value)` encodes Text or a Tag as UTF-8 and gives `nothing` for
every other value. `:Text(utf8: value)` decodes Bytes that are valid UTF-8,
without surrogates or overlong forms, and gives `nothing` for invalid UTF-8 and
every other value:

```ges
let encoded be :Bytes(utf8: "hé")             // :Bytes("68c3a9")
let decoded be :Text(utf8: :Bytes("6869"))    // "hi"
```

### Date and time values

> **Since: 0.7.0**

The seven types `:Instant`, `:DateTime`, `:Date`, `:Time`, `:YearWeek`, `:YearMonth` and `:Duration` hold moments,
local dates and times, ISO weeks, months and amounts of time without a time zone. They have no literal; their
constructors read ISO 8601 text or numeric parts, and `as :Text` writes the constructor form:

```ges
let due be :Date("2026-12-16")
let start be :DateTime(due, :Time("09:00"))
let meeting be :Instant(start, offset: "+01:00")
let later be due + :Duration("P1M")
emit Reminder(day: due.iso, weekday: due.weekday, week: :YearWeek(due))
emit after :Duration("PT0.5S") Tick()
```

Their values, text forms, constructors, parts, offsets, casts, arithmetic, comparison and binding errors are owned by
[Time](Semantics/Time.md); their sort order and hashing by [Determinism](Semantics/Determinism.md#date-and-time-values).

### Vector and Point

Vectors and points have `x`, `y`, and `z` numeric components plus an optional
unit.

```ges
let v be :Vector(x: 1, y: 2, z: 0)
let p be :Point(x: 10m, y: 20m, z: 0m)

let x be p.x
```

`:Vector()` is the unitless zero vector. Labeled components are a run without
gaps in `x`, `y`, `z` order, such as `:Point(y: 1m, z: 2m)`; `:Vector(x: 1, z: 2)`
is `validate.invalidTypeConstructor`. Labels cannot be mixed with positional
components, as in `:Vector(v, z: 2)`. Every omitted component is zero with the
unit of the others.

> **Since: 0.5.0** — one positional argument as the cast

One positional argument is the cast, so `:Vector([1, 2])` means
`[1, 2] as :Vector`. Two or three positional components fill `x`, `y` and `z` in
order, except that a Vector or Point as first of two supplies its components and
the second one replaces `z`: `:Vector(v, 7)` adds height to a 2D value. Labeled components never lift, so `:Vector(x: v, y: 3)` is `nothing`. Different units, `NaN` and non-numeric components yield `nothing`.
The literals `true` and `false` are rejected in these forms, also as the one
argument (`validate.invalidTypeConstructor`), although `true as :Vector` converts; every other Boolean value, such as a variable,
a constant or a comparison, counts as 0 or 1.

Vectors describe deltas and may be scaled by scalar numeric values. Points
describe positions and may only be translated by vectors or subtracted from
points; points are not scalar-multiplied or scalar-divided.

`as :Text` writes `:Vector(x: ..., y: ..., z: ...)` or
`:Point(x: ..., y: ..., z: ...)`, including each component's unit when present.
`parse` recognizes the numeric data forms, including positional components
such as `:Vector(10, 20, 0)`. Exact text reconstruction and recognition rules
are owned by [Text semantics](Semantics/Text.md#literal-recognition-from-text).

### Range

Ranges are finite numeric ranges. Bounds and step values can be integer or
floating-point numeric values:

```ges
let r be from 1 to 10
let stepped be from 10 to 0 step -2
let fractional be from 1.5 to 3.5 step 0.5
```

> **Since: 0.2.0 — integral Range normalization**

All three exactly integral, Int64-representable components normalize to an exact
integer range, including inputs supplied through a Binary64 API. Otherwise finite
components use the Binary64 range model. This guarantees that portable numeric
text reconstructs the same sequence without exposing storage-kind tags.

Both bounds are inclusive. A zero step or a step pointing away from the end
produces an empty range. Integer boundary handling is overflow-safe, and
floating iterators emit exactly their precomputed finite range length. Element
calculation and membership are defined in
[Determinism](Semantics/Determinism.md).

### Series

Series are deterministic numeric series. They support zero-based `:term` lookup
and forward `:take first` / `:drop first` selectors. Because series are not
finite, `:take last` and `:drop last` evaluate to `nothing` for series.

```ges
let fib be series fibonacci
let fifth be fib[:term 5]
let later be fib[:drop first 3]
let sample be fib[:take first 5]
```

`:term` is a series-only selector. Lists, dice, ranges, and all other values
return `nothing` for `[:term n]`. Direct `:take first`, `:drop first`, `:take
last`, and `:drop last` selectors are defined for finite lists, dice, and
ranges; range slices stay ranges instead of being materialized as lists, except
for floating ranges whose slice no range can reproduce exactly
([Determinism](Semantics/Determinism.md#iteration-and-ranges)).

Built-in series:

- `series fibonacci`
- `series factorial`

### Message and Handler Values

Messages can be values when created with labeled arguments:

```ges
let msg be Damage(target: unit, amount: 10)
```

Handler values are created with message-style parameter declarations:

```ges
let callback be Done(value)
```

> **Since: 0.7.0** — signature checks

`value is Name(labels)` tests a message signature: it is true for a Message or a
Handler whose name and ordered argument labels equal it, and false for every other
value. Each label is a name or `_` for an unlabeled position. `value is Name` is
`value is Name()`, as `on Ready` is `on Ready()`. Tags take no part. A labeled
argument list, as in `value is Hit(target: 1)`, still compares with that Message.

```ges
on Input(event) {
  if event is Hit(target, _) { emit Struck(target: event.target) }
  if event is not Stop { emit Busy() }
}
```

A bare message name is no value: `let x be Hit` stays invalid.

### Type values

> **Since: 0.7.0**

A value of kind `:Type` holds a type reference: a built-in type from
[Built-in Types](#built-in-types) except `:Nothing`, with `:Quantity(unit)` in its
canonical unit and `:Quantity(none)` as `:Number`; a record, schema or external type
`:Name`; or a handle type `@Name` or `@Name(:Projection)`. Source writes it only in the
explicit form `:Type(reference)`; a bare type reference in an expression stays a
constructor or cast operand. A handle type in it must be declared; a custom name
need not be, as for type checks.

```ges
let speed be :Type(:Quantity(m/s))
if type of value = :Type(:Unit) { emit IsUnit() }
```

`type of expression` gives the runtime type of a value; `type` is a keyword only
before `of`, and `type of` binds like a prefix operator:

| Value | `type of` |
| --- | --- |
| `nothing` | `nothing` |
| Number | `:Type(:Number)` |
| Quantity | `:Type(:Quantity(unit))` with its canonical unit |
| Boolean, Percentage, Text, Tag, Vector, Point, Range, Series, List, Map, Dice, Bytes, Handler, HandlerSet, Type | the built-in type |
| Record, external value | `:Type(:Name)` |
| handle | `:Type(@Name)`; a projection is static only |
| Message | its signature as a Handler, such as `:Handler(Hit(target, _))` |

Two type values are equal when their canonical texts are equal; they order by that
text within rank 8 ([Determinism](Semantics/Determinism.md#values)). `as :Type`
keeps a type value and gives `nothing` for every other value; `is :Type` tests the
kind. There is no dynamic `is` or `as` with a type value: compare with
`type of value = t`. `as :Text`, `parse`, `parse strict` and documents read and
write `:Type(reference)`; `parse` does not resolve the name inside it.

A custom name may also name a [named type](Schemas.md#dependent-fields) of a schema set, such as `:Type(:Username)` for
`type :Username as :Text max 24`, which a `:Type` field of a document or a store takes. It stays a name: a value carries
no type name at run time, so `type of "ab"` is `:Type(:Text)` and `type of v = :Type(:Username)` is always false, and
`:Type(:Username)` is not equal to `:Type(:Text)`. *Since: 0.7.0 — named types.* A tag set of a schema set is named
the same way, `:Type(:Actor)` for `tags :Actor as (#office, #client)`. *Since: 0.7.0 — tag sets.*

Documents and `parse` also read a List type as a type value: `:Type(:List(:Actor) max 3)`, with an element that is
again a type reference or List type and an optional `max n` or `exactly n` ([Schemas](Schemas.md#dependent-fields) owns
its form and canonical text). Source has no List type reference, so a script obtains such a value only as data, from a
document, a store or `parse`, and compares it with `=`; no value has it as its runtime type, so `type of` a List is
`:Type(:List)`. *Since: 0.7.0 — List types.*

### Handler sets

> **Since: 0.7.0**

A value of kind `:HandlerSet` holds distinct message signatures in a given order, as a
Handler holds one. Source writes it in the explicit form `:HandlerSet(handler, ...)`, whose
unlabeled arguments are Handlers, often handler literals; `:HandlerSet()` is empty.

```ges
let actions be :HandlerSet(SetLevel(level), Stop())
if type of message in actions { emit Accepted() }
for handler in actions { emit Offer(action: handler) }
```

- A labeled argument, a message literal and a handler literal that repeats a signature
  are `validate.invalidTypeConstructor`. At run time, an argument that is no Handler or a
  repeated signature makes the form `nothing`.
- `handler in set` is true for a Handler with a signature of the set and false for every
  other value; a Message is no member, so `type of message in set` tests its signature.
- `set[:count]` gives the number of signatures, and `for handler in set` yields them as
  Handlers in their order.
- Two handler sets are equal when they hold the same signatures in the same order, since
  the order of a message set is part of its wire format. They order by their text within
  rank 8 ([Determinism](Semantics/Determinism.md#values)).
- `as :HandlerSet` keeps a handler set and gives `nothing` for every other value;
  `is :HandlerSet` tests the kind. `as :Text`, `parse`, `parse strict` and documents read
  and write `:HandlerSet(SetLevel(level), Stop())`, with the labels of each signature as in
  `:Handler(...)`; a repeated signature makes the text no literal, and a document reports
  `document.duplicateKey` at it.

### Handles

> **Since: 0.7.0**

A handle refers to an object that lives outside the host: a drone of the simulation, a radar contact, a unit definition.
Its type is declared in a schema source as a [handle type](Schemas.md#handles) and reaches the compiler through the
[handle types](PublicApi.md#handle-api) or an [import](#imports); scripts write it with `@`, in a namespace of its own beside `:Types` and
messages. A handle holds the identity of its object and, optionally, a version. It is never a Record: a script has no
handle literal, no constructor and no cast to `@Name`; handles arrive in messages, documents, state, extension results
and Map keys. A [store](Documents.md#stores) is the host's source of handles for content written by hand.

```ges
on Spotted(target as @Target, by as @Drone | @Unit_Probe) {
  let contact be target as :Contact
  if target.strength > 50 { emit Track(target: target, label: contact.label) }
  emit after 5s named target Forget(target: target)
}
```

**Types.** `@Name` is a handle of that type, with or without a version; `@Name~` is one with a version and exists
only for a type with versions. A record field may have a handle type, and a handler, function or predicate parameter
may name one or a union of several, `name as @A | @B~`; a union is written only of handle types. A parameter or field
type of handles checks without converting: a value that is no handle of one of the types, or lacks a version that
`~` requires, binds `nothing`, as a failed cast does. `value is @Name` and `value is @Name~` test the same in any
expression. `as @Name` outside a parameter or field declaration is `validate.invalidHandleUse`; a handle type the
store does not declare is `validate.unknownHandleType`.

**Members.** A plain member `h.name` reads the field `name` of the object's state, so a state may have fields named
`id`, `version`, `root` or `part`. What a handle knows about itself is read through its
[meta members](#handle-meta-members), written `.@`. `h as :State`, with the handle type's state schema, gives the whole
state as a plain Record of that name. A missing object reads as `nothing`. On a
[stateless type](Schemas.md#handles), declared without `of`, a state read or a cast to a state is
`validate.invalidHandleUse`, whose message names the missing `of`. `h as :Text` gives the
[text form](#handle-text-form). Any other cast gives `nothing`. Resolution, caching and failures are owned by
[Host runtime](HostRuntime.md#handles).

**Identity, not presence.** A handle guarantees the identity of its object, not that the object exists: the object may
be missing when a member reads it, which then gives `nothing`. A script lists the objects of a type only through a
[store read](#stores), which asks the host.

**Equality and order.** Two handles are equal when they have the same type and identity; the version does not take
part, so a handle with and one without a version of the same object are equal. Handles of different types are never
equal, also not an attached or keyed handle and its root. A handle equals no other kind of value.
Handles have no numeric view, so `<` and its relatives give `nothing`. Sorting, Map keys and grouping use the key order:
Text keys first, then handles by type name in scalar order, then by identity, integer ids numerically and Text ids in
scalar order; a type with a root orders by its root's identity and then by its part, a handle without a part first.

**Map keys.** A Map key is a Text or a handle. `[:map x by key]` and `[:group by item => key]` keep a handle key as a
handle instead of its text; `m[h]`, `h in m` and `m[:contains key h]` look one up. A Map literal and member syntax
name only Text keys. `[:Map]` checks treat both alike. A handle and the Text of the same characters are different keys.
[`|`, `&` and `-`](#collection-operators) keep handle keys as well; `|` takes an equal handle from the right operand, so
the key has its version.

**Timers.** A [named timer](#named-timers-and-heartbeats) may be named by a handle, so `emit after 5s named target
Forget(target: target)` keeps one timer per target. A handle name differs from every Text name.

#### Handle meta members

> **Since: 0.7.0**

A meta member reads the handle itself or what the host knows about its object; it never reads a state field and has
no alias without `@`. Meta members chain like other members, so `h.@id.root` and `h.@root.@id` are valid.

| Member | Value |
| --- | --- |
| `h.@id` | the identity: an integer Number, a Text, or the value of an [id of several values](Schemas.md#ids-of-several-values); for a type [attached to or keyed by](Schemas.md#handles) a root a Map with `root`, the root's id, and `part`, the part, `nothing` without one |
| `h.@version` | the version the handle carries, a Number for a revision or Bytes for a hash, and `nothing` without one; an attached handle's is the root's version, a keyed handle carries its own |
| `h.@root` | the root's handle without a version, for a type with a root |
| `h.@part` | the part, `nothing` without one |
| `h.@cached` | whether the host holds the object's state without asking another side |
| `h.@resolved` | whether the state the handler reads is current |
| `h.@missing` | whether the object is missing, `nothing` when that is not known |

`@id`, `@version`, `@root` and `@part` need no state and never resolve. *Since: 0.7.0 —* an id of several values,
also a root's in `root`, reads as the List or the Record of the schema that its canonical text stands for, with the units
and kinds a field of the type decodes, an absent optional field as `nothing`; `h as :Text` still gives the
[text form](#handle-text-form). A Text that is not canonical names no object, and its id reads as `nothing`. The host's
type converts, so a statically typed `@id` of such a type needs the type registered, as a state read does
([`link.missingHandleResolver`](HostRuntime.md#handles)); without a static type the id converts when the host knows the
handle's type and is its Text otherwise. A script's own [internal types](#internal-stores) have Number and Text ids only.
`@version` on a type without versions, and
`@root` on a union whose alternatives do not share one root type, are `validate.invalidHandleUse`. On an authoritative
[resolver](HostRuntime.md#resolver-authority) `@resolved` is true, and `@cached` and `@missing` tell whether the object
exists; a type without a resolver counts as resolved and missing. On a cache resolver `@cached` tells whether the cache
holds the object; only a [resolved argument](#resolved-parameters), a handle whose state came with the message and a
pinned handle that the cache holds in exactly that version count as resolved, and `@missing` is `nothing` for every
other handle.

An unknown meta member, such as `h.@name`, and `.@` on a value whose static type is no handle type are
`validate.invalidHandleUse`. Without a static type a meta member of a value that is no handle gives `nothing`.
A key such as `h["@Drone:2"]` or `h["@Repository"]`, constant or not, names no meta member and gives `nothing`.

**Not deterministic.** `@cached`, `@resolved` and `@missing` describe the receiving host's cache, which depends on
arrival times, eviction and the network. Two hosts that receive the same messages may read different values, so a
script that branches on them is not [deterministic](Semantics/Determinism.md) on receivers. A script that must agree on
every receiver marks its arguments [`resolved`](#resolved-parameters) instead.

#### Resolved parameters

> **Since: 0.7.0**

A handler parameter of a handle type may be marked `resolved`: the handler then runs only with the current state of
that object.

```ges
on Steer(self as @Drone resolved, target as @Target) {
  emit Heading(altitude: self.altitude, label: target.label)
}
```

- **Where.** `resolved` follows the declared type of a handler parameter, also a union of handle types. After any other
  type, and on a function or predicate parameter, it is `validate.invalidHandleUse`; without a declared type it is a
  syntax error.
- **Waiting.** Before the handler runs, the host makes the state of every `resolved` argument current. A cache resolver
  may have to ask the object's owner; the host then holds the message until the answer arrives. The wait happens before
  the handler: a handler never pauses for it. No round trip is needed when the state came with the message, when a
  pinned handle's exact version is cached, or when the script runs on the owner.
- **Missing.** When a `resolved` argument is missing, the handlers that mark it do not run; the host counts each such
  skip. The message's other handlers run.
- **One state per message.** Every handler of the message reads the state the host resolved for it, and reads the same
  state for a handle again; `@resolved` is true for it. Handles nested in that state, a List or a Record are not
  resolved.

Holding, ordering, replacing and dropping held messages are owned by
[Host runtime](HostRuntime.md#resolved-arguments).

#### Projections

> **Since: 0.7.0**

A [projection](Schemas.md#projections) of a handle type's state names the part of the state a handle may read.
`@Unit(:UnitDisplay)` is a handle of `@Unit` through which a script reads only `:UnitDisplay`, and `@Unit(:UnitDisplay)~`
one that carries the version of that projection. `@Unit` is the full view.

```ges
on Listed(units as @Unit(:UnitDisplay)) {
  emit Show(name: units.name, icon: units.icon)
  let display be units as :UnitDisplay
}
```

- **Types.** A projected handle type stands wherever `@Name` stands in a parameter or field type, also in a union
  `@Unit(:UnitDisplay) | @Drone`. A name that is no projection of the type's state, a projection of an attached type, and
  `@Name` beside `@Name(:P)` in one union are `validate.invalidProjection`.
- **Members.** The meta members read the identity as for `@Unit`, and `@version` is the projection's version.
  Any other member must be a field of the projection: `units.mass` is `validate.invalidProjection` although `:Composition`
  has `mass`. `h as :P` gives the projected state as a Record named `P`, and so does `h as :Q` for a projection `:Q` that
  narrows `:P`.
- **Narrowing.** A handle converts to a narrower view where a parameter or field declares one: `@Unit` and
  `@Unit(:UnitDisplay)` both pass to `@Unit(:UnitLabel)`, since `:UnitLabel` narrows `:UnitDisplay`. An unpinned target
  drops the carried version, since it named the wider state. A pinned target `@Unit(:UnitLabel)~` computes the
  projection's version: the host reads the wider state and hashes the projection for a type `versioned by hash(#ges)`; a revision
  or owner's hash stays, as it versions the whole object. A value whose state cannot be read passes as `nothing`.
- **No widening.** A script never reads more than its view, also not with `as`: passing `@Unit(:UnitDisplay)` to
  `@Unit` or to a projection that does not narrow `:UnitDisplay`, and `h as :Composition` on it, are
  `validate.handleWidening`. Only the object's owner sees the whole state, so a script on a server that runs a bot
  with a projected view cannot see past it. A value whose static view is unknown, such as an untyped binding, is checked
  at run time: a handle that carries a projection never passes to a wider view and reads as `nothing` there. For a
  union `@Unit(:UnitLabel) | @Squad(:UnitDisplay)`, `h as :UnitDisplay` is accepted when one alternative can read
  `:UnitDisplay`; it is `validate.handleWidening` only when every alternative with that projection would widen, and at
  run time an alternative that cannot read it gives `nothing`. A member read on an expression of a projected type, such
  as `(item as @Unit(:UnitDisplay)).name`, reads through that view.
- **Filtered views.** <a id="filtered-views"></a>Through a [filtered projection](Schemas.md#filtered-projections) the
  view holds only the objects whose state passes the rule, which reads the state of the projection's immediate source.
  A handle of an object outside the filter, or whose state cannot be read, converts to `nothing` where a parameter or
  field declares the filtered view, and `h as :P` on it gives `nothing`; narrowing to a filtered view always reads the
  state, also for an unpinned target. A pinned target outside the filter has no version. The rule is tested when the
  conversion runs: a handle that passed keeps its view when the state changes later.
- **Identity.** The projection is part of the static type, not of the value's identity: a projected handle equals and
  orders like the same handle without projection, is the same Map key and timer name, and writes the same
  [text form](#handle-text-form) and wire form.

`c as :UnitDisplay` converts a plain value too: a Record of `:Composition`, or of any schema `:UnitDisplay` narrows,
becomes a Record named `UnitDisplay` with the taken fields read along their paths; any other value, and a Record that
does not pass the rule of a filtered projection, gives `nothing`. The
conversion belongs to the schema and calls no resolver. A script knows the projections of the handle types the
[handle types](PublicApi.md#handle-api) declares, and the host knows a schema only through a registered handle type,
so the conversion names the first handle type with that projection and links its schema like any named handle type; it
reads no state and needs no resolver. A cast reads state only when its operand is statically a handle.

#### Stores

> **Since: 0.7.0**

`@Name` followed by a selector reads the host's *store* of a handle type: every object of the type the host knows,
such as the entries of a [store](Documents.md#stores) read from files. `@Name(root)` reads the parts of one root of a
type attached to or keyed by a root with a part, such as the slots of one unit.

```ges
on Inspect(fleet as @Fleet) {
  for hull in @Hull[:values] { emit Hull(name: hull.name, armor: hull.armor) }
  emit Fleet(ships: @Ship(fleet)[:count], first: @Ship(fleet)[:keys][:first])
}
```

| Read | Value |
| --- | --- |
| `@Name[:count]` | the number of objects |
| `@Name[:keys]` | a List of their handles, without version |
| `@Name[:values]` | a List of their states, as `h as :State` gives them; `nothing` for a missing object |
| `@Name[:entries]` | a List of Maps `{key: handle, value: state}` |
| `@Name[:argmax e => …]`, `@Name[:argmin e => …]` | the handle of the first object whose projected state is greatest or least ([Aggregates](#aggregates)); `nothing` for an empty store |

- **Order.** Every read lists in the [key order](#handles) of the handles, whatever order the host answers in.
- **Projections.** `@Name(:P)` followed by a selector reads the store through the view of a projection of the type's
  state: the handles carry the view and the states are Records named `P`, as `h as :P` gives them. Through a
  [filtered projection](#filtered-views) only the objects that pass the rule are listed, so `@Name(:P)[:count]`
  reads every state; through a projection without a rule `[:count]` reads none. A projection the type's state does not
  have, of a type without state or with a root, is `validate.invalidProjection`. Of a cached type with
  [several views](HostRuntime.md#several-views) the read lists the entries of the view it names, and without a name those of the
  full state, or `nothing` where that is not shared.
- **Scope.** A store covers the objects of the type in every loaded module, not only the reading Program's. Within one
  handler invocation every read of the same store, or of the parts of the same root, sees the same handles, also
  across a pause, and a state read once is read again from the same answer.
- **Nothing.** When the host's resolver of the type does not enumerate, every read of its store is `nothing`, and so
  is a read of the parts of a value that is no handle of the root type. A host may tell the compiler which types
  enumerate; a read of another type then compiles with the warning `validate.handleTypeNotEnumerable`. How a host lists
  and checks the handles is owned by [Host runtime](HostRuntime.md#stores).
- **Views.** A store read is a List, so further selectors, `for` and `in` apply to it like to any List; it is computed
  when the read runs and is no live view of later changes.
- **Lazy reads.** <a id="lazy-store-reads"></a>A read of `[:keys]`, `[:values]` or `[:entries]` that is the source of a
  `for` loop or of an iterator chain, directly or through a `let` whose only use is that source in the next statement,
  reads the entries one at a time in key order as the iteration reaches them, so a chain that drops most entries never
  lists them; `[:argmax]` and `[:argmin]` fold over the store the same way. It sees the same entries and states as the
  List would: the keys are listed once per type, root and invocation, and a state read once is read again from the same
  answer. A body that commits a [transaction block](#transactions) reads the List before the loop instead. Every other
  use of a read, such as a List field, an argument or a materializing selector, holds the List.
- **Names.** A store is named by its type, optionally with a projection. `@Name` alone, `@Name~`, `@Name(:P)` before
  `[:bytes]` or `[:entryBytes]`, and `@Name(root)` of a type without a part are `validate.invalidHandleUse`; a type the store does not declare is
  `validate.unknownHandleType`. Other selectors than these, `[:argmax]`, `[:argmin]` and the size reads of [internal stores](#internal-stores) on
  `@Name` are `validate.invalidHandleUse` as well.

#### Internal stores

> **Since: 0.7.0**

A Program declares an *internal store* with `handle`: a handle type whose objects the host itself keeps, each entry a
Record of a record type of the Program. Scripts change internal stores only in [transactions](#transactions).

```ges
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
record :Part as { mass: :Number default 1 }
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
```

- **Keys.** `with id` gives a type without a root its key; `keyed by @Root` gives each entry the id of a root handle,
  and `with part` adds a part key, so one root holds several parts. A key is `:Number integer between a and b`, whose
  bounds are integer literals with an optional `-`, or `:Text max n`, a Text of at most `n` UTF-8 bytes with
  `1 <= n <= 65535`.
- **Roots.** The root is a declared or internal handle type without a part; internal types may name each other as
  roots in any order, but not in a cycle.
- **Bounded entries.** Every stored field has a bounded size: a List field needs `max n`, and no field holds an untyped
  or unbounded List, a Map, a Handler, a Message or `:Any`; a nested record field follows the same rule, and records
  nest at most 8 levels below the stored record. Computed fields
  are exempt, since the record recomputes them.
- **Labeled fields.** Every constructor field of a stored record has a label: a [store document](Documents.md#stores)
  names each field it writes, so a field declared positional with `_` is not allowed.
- **Handles.** `@Name(id)`, `@Name(root)` for a type keyed by a root without a part, and `@Name(root, part)` make the
  handle of one entry, without version. A key outside the declared range, an integral unitless Float excepted, and a
  root of another type give `nothing`. Only internal types construct handles this way, and only with the form their
  declaration has.
- **Reads.** An entry reads like any handle: its fields through member access, `nothing` for a missing entry, whose
  `.@missing` is `true`. A field never written reads its record default. Every [store read](#stores) applies, and
  two more selectors read sizes in [logical bytes](HostRuntime.md#logical-bytes):

  | Read | Value |
  | --- | --- |
  | `@Name[:bytes]` | the bytes the store's entries hold now |
  | `@Name[:entryBytes]` | the constant bytes of one entry with a Text key at its maximum length, every List full and each Text value counted by its length prefix only |

  `@Name(root)[:bytes]` and both selectors on a type that is not internal are `validate.invalidHandleUse`.
- **Local only.** A handle of an internal type never leaves the host: a `publish` whose message argument has an internal
  handle type is `validate.internalHandleOutbound`, and the host rejects any other attempt at runtime
  ([Host runtime](HostRuntime.md#internal-stores)). Send its id instead.
- **Transaction log.** The built-in internal type `@Transaction` needs no declaration; its entries are the latest
  transactions ([Transactions](#transactions)), and `@Transaction(id)` names the entry of a transaction id.
- **Parked conflicts.** The built-in internal type `@Conflict` needs no declaration either; its entries are the
  [parked conflicts](#parked-conflicts) of the host. *(Since: 0.7.0)*

An invalid declaration is `validate.invalidHandleDeclaration`: a handle type declared twice, a record that the Program
does not declare, a field without a bounded size, an unlabeled field, an empty or too large key range, a root that has a part, and a root
that names no handle type or closes a cycle. A Program that declares an internal type also declared by an already
loaded Program shares its store when both declarations are equal; how the host keeps stores is owned by
[Host runtime](HostRuntime.md#storage).

#### Ownership

> **Since: 0.7.0**

Every handle type has one *store*, the objects of the type, and in a host at most one *source* of it: the host's own
storage, a native source, store files or a resolver of another side's objects. A host *owns* a type exactly when it holds
its *authoritative* source, the truth for it ([Host runtime](HostRuntime.md#sources)). Owning decides whose reads are
current; whether a block commits depends also on whether that source takes writes.

| Store | Source | Owner | Reads on this host | Transaction blocks on this host |
| --- | --- | --- | --- | --- |
| internal | the Program's `handle` declaration | this host | current | commit |
| external, writable here | the host's storage or a writable native source | this host | current | commit |
| external, read only here | an authoritative resolver: an engine's state, store files, the [leases](HostRuntime.md#leases-in-a-host) of a host | this host | as the source last reported | `validate.invalidVerb` where the type is marked read only, otherwise rejected with `#readOnly` |
| external, owned elsewhere | a cache resolver, or none | another side | the cache, perhaps stale | sent to the owner as a [change request](HostRuntime.md#change-requests) where the host has a route to it, otherwise rejected with `#notOwned` |

- **Internal or external** follows the place of declaration: a `handle` in a source is internal, a handle type from a
  [schema](Schemas.md) is external. A script names the external types it or the host [imports](#imports); it has no handle literal
  for them and reaches their entries through handles it receives, such as `on Seen(target as @Target)`.
- **Access marks.** The compiler may be told what the sources of external types allow: *writable*, *accepts changes*
  (another side owns the type and takes change requests), *read only*, or *cached* (another side owns the type and
  takes no changes; this host reads a cache that [subscriptions](#subscriptions) keep current). A block that writes a
  type marked read only or cached is `validate.invalidVerb`, and a cached type has no change request handler
  (`validate.invalidChangeRequestHandler`); any other type compiles, and the host decides at the commit. A mark holds for one
  type, not for its roots, whether the host or a source [imports](#imports) it. A mark of a type that is not imported has no effect and
  causes no diagnostic ([API](PublicApi.md#access-marks)).
- **Change requests.** A block that writes only types owned elsewhere, all behind one route, commits as a *pending*
  transaction: the host sends its verbs in block order to the owner, and the owner applies them whole or rejects them
  whole. Until the answer arrives the block's `@Transaction` entry has the outcome `#pending`, and the reads of the block
  stay as before; the owner's changes reach this host through the type's cache like any other change. A block that
  writes a routed type beside a type of another source, or of a second route, is rejected with `#severalSources`; a
  host that already waits for as many answers as it allows rejects with `#pendingLimit`. The owner's rejection reason
  becomes the transaction's reason, and no answer in time is `#unreachable`. The verbs carry the values the handler read
  as [bases](HostRuntime.md#change-bases), so that the owner rejects a change another writer overtook with `#conflict`.
- **Reads.** An external entry reads like any handle. On a writable source a committed block is visible at once; a
  native source reads as it last [reported](HostRuntime.md#sources) its changes, unchanged between reports within and
  across handlers.
- **Watchers.** A [deferred send](#deferred-sends) may watch an external entry or store the host owns as it watches an
  internal one; it fires on the host's own commits and on the changes a native source reports. A watch of a cached type
  fires on the owner's pushes and holds only under a covering [subscription](#subscriptions); at run time a watch of a
  type the host neither owns nor so caches yields false.
- **One source.** A type has exactly one source in a host; registering a second one is an embedding fault.
- **Network.** A network's `owns` side must hold an authoritative source of the type, never a cache
  ([Network](Network.md#stores)).

#### Change requests

> **Since: 0.7.0**

A host that owns an external handle type may let other sides propose changes to it. A writer's `transaction` block on a
type it does not own becomes a *change request* to the owner. The owner checks the request and then applies it or
rejects it as a whole. A Program takes part in the check through a change request handler. In this example,
`designer` is an extension function that the embedding provides:

```ges
on changeRequest(request) for @Design {
  if not designer(request.author) { reject #notADesigner }
  for change in request.changes {
    if change.proposed has value and change.proposed.mass > 500 kg { reject #tooHeavy }
  }
  accept
}
```

`changeRequest` is an entry point that only the host invokes, like `initialization` and `undeliverable`. No Message can
be constructed with that name, and no script can send to it.

**The request.** `request` is a built-in record with these fields:

| Field | Value |
| --- | --- |
| `author` | the party that sent the request: a `:Number`, the host-local party number a [network](Network.md) assigns to the connection, as a resolver's party ([Host runtime](HostRuntime.md#sources)) |
| `transaction` | the writer's local transaction id, a `:Number`; unique only together with `author` |
| `key` | the request's [idempotency key](#transaction-keys), a `:Text` or `:Number`, or `nothing` without one |
| `changes` | a List with one element per entry of the handler's type that the request changes, in the [key order](#handles) of their handles |

Each element of `changes` is a built-in record:

| Field | Value |
| --- | --- |
| `entry` | the entry's handle, of the handler's type |
| `current` | the entry's state as this host holds it, typed as the type's record (`:Design`); `nothing` when the request creates the entry |
| `proposed` | the state after the request's operations on `current`, typed as the type's record and normalized by its constructor; `nothing` when the request removes the entry |

`current` and `proposed` read as `h as :Design` reads a committed state: with the [computed fields](Schemas.md#computed-fields)
of every schema they reach, so a rule can name a count such as `change.proposed.favoriteCount`.
| `fields` | a List of the field paths the request's operations name, as Text in source spelling (`"hp"`, `"tags[2]"`), each path once, in the order of its first operation; empty for a creation or removal of the whole entry |

The text in printed [document](Documents.md) form does not appear in the handler. Inside the handler, values are typed and fields are read like any record's.

Roles are not part of the language. Whether a party may write something is a question for the embedding, answered for
example by an extension function (`designer(request.author)`) or by a store lookup
(`request.author in @Designer[:keys]`).

**Deciding.** Inside the handler body, `accept`, `reject` and `refuse` are statements. Elsewhere they remain ordinary names.

- `accept` accepts the request for the handler's type when the handler has collected no issue with `refuse`. After a
  `refuse`, `accept` rejects the request with `#refused`, no detail, and the collected issues.
- `reject` and `reject #detail` reject the whole request. The writer's `@Transaction` entry then has the reason
  `#refused` (the owner's check refused the request), and its field `detail` holds the tag, or `nothing`. The issues
  collected before go with the rejection.

Both end the handler. A statement that no path can reach draws the warning
`validate.unreachableStatement`; here that is a statement after `accept` or `reject` in the same block. Every path through the body must end in `accept` or `reject`, otherwise the handler is
`validate.undecidedChangeRequest`.

**Refusing at places.** `refuse` names one wrong place, collects it as an *issue*, and the handler goes on, so one handler
can name every wrong field before it decides:

```ges
on changeRequest(request) for @Profile {
  for change in request.changes {
    if change.proposed.card.displayName = '' { refuse change at card.displayName with #displayNameEmpty }
    for at from 1 to change.proposed.steps[:count] {
      if change.proposed.steps[at].name = '' { refuse change at steps[at].name with #stepNameEmpty }
    }
  }
  accept
}
```

| Form | Issue |
| --- | --- |
| `refuse entry` | the whole entry |
| `refuse entry at place` | a place in the entry's state |
| `… with #tag` | the issue's detail, a tag literal as `reject #tag` takes it; without it the issue has none |

`refuse` starts a statement only inside a change request handler and only when an operand follows it on its line, as a
[verb](#transactions) does; elsewhere, and alone on its line, it is an ordinary name. `at` and `with` are read only in this
position. A `refuse` decides nothing: every path still ends in `accept` or `reject`.

- **The entry** is any expression. At run time it must give an element of `request.changes` or a handle of the handler's
  type that the request changes; anything else stops the handler without a decision (`#undecided`, see *Failure*).
- **The place** is a path into the state of the handler's type, in the grammar of the verbs' places inside a field: field
  names joined by `.`, each optionally followed by `[index]`, where the index is any expression, evaluated left to right.
  The compiler checks it against the type's record: a name the record lacks, a [computed field](Schemas.md#computed-fields),
  a path that goes on through anything but a record or one element of a List, more than 16 parts, and a place in a type
  without a state are `validate.invalidRefusal`. An index must give a whole number from 1 to 2³¹−1, otherwise the handler
  stops without a decision; an index beyond the List is allowed.

The host turns each issue into the issues of the operations it concerns, by the rule of
[issues at places](HostRuntime.md#issues-at-places), and the answer carries them ([answer issues](HostRuntime.md#answer-issues)):
at most one per operation, in operation order, the first issue that concerns an operation kept. Only the handler that
decides the request reports its issues; a later handler does not run.

**The handler only decides.** The body may read stores, call functions, predicates and extensions, and compute. It must
not:

- write stores: a `transaction` block or a verb;
- `emit`, `publish`, start or `cancel` a send;
- draw random values: `roll`, `random with`, or a random selector (`:shuffle`, `:choose … at random`,
  `:choose … weighted by`).

Each of these is `validate.forbiddenInChangeRequest`. This keeps the decision free of side effects, so the host can
evaluate it before anything applies. It is deterministic as long as the extensions it calls are deterministic.

**Declaration rules.**

- A Program has at most one change request handler per type. A second handler for the same type is
  `validate.duplicateChangeRequestHandler`. Handlers in different Programs of one host all receive the same
  `request`, in load order.
- The type after `for` must be an external handle type that this host may receive change requests for. Each of the
  following is `validate.invalidChangeRequestHandler`:
  - an internal type: internal types never leave the host;
  - a type marked read only or accepts changes: that side writes requests, it does not receive them.
- If the host has no source for the type that takes change requests at Load, the result is
  `link.invalidChangeRequestHandler`.

**Order of checks.** When a request arrives, the owner runs its checks in a fixed order:

1. the route: the host must own every type the request names ([Host runtime](HostRuntime.md#change-requests));
2. the native change validator (`WithChangeValidator`, [Host runtime](HostRuntime.md#change-requests)), which answers
   accept, or reject with `#noRight` or `#refused`, each with an optional detail tag;
3. the type's rules on `proposed`: computing `proposed` applies the operations to `current` as a commit would, so a
   verb that cannot apply rejects with its reason ([Transactions](#transactions)), and a record that the type's
   field rules turn invalid rejects with `#fieldRule`. A handler therefore only ever sees valid records;
4. the change request handlers, which reject with `#refused` and the issues they collected;
5. for a read-only type, the embedding's participant ([Host runtime](HostRuntime.md#change-requests)).

The first rejection decides, its reason is reported, and later checks do not run. This also holds across Programs:
the handlers of several Programs run in load order, and the first one that rejects decides. A request that changes several types
passes each step for every type before the next step begins, with the types in the order the request names them. Each
handler sees only the changes to its own type. The request is accepted only when every handler of every type accepts.
After acceptance, the owner commits the request as one transaction ([Transactions](#transactions)).

The checks and the commit run as one logical work item in the host's queue. No other message runs between
the decision and the commit, so `current` is still the state the commit starts from.

**Failure.** If a handler stops without deciding (a script fault, or a [limit](PublicApi.md#runtimelimits) such as its
instruction budget), the request is rejected with `#undecided`. It is never accepted by default.

#### Handle text form

A handle's text is `@Type:id`, followed by `~version` when it carries one. A type with a root writes its root's id in
place of `id` and appends `/part` when it has a part; an attached handle writes the root's version before the part, a
keyed handle its own version after it:

| Text | Handle |
| --- | --- |
| `@Target:3` | `@Target` with the integer id 3 |
| `@Unit:'One Two'`, `@Unit:drone.gnabblo` | `@Unit` with a quoted or bare Text id |
| `@WorkflowPage:'{"tags":["Partner"],"page":1}'` | `@WorkflowPage` with an [id of several values](Schemas.md#ids-of-several-values), whose Text is always quoted *Since: 0.7.0.* |
| `@Drone:7~120` | `@Drone` 7 at revision 120 |
| `@UnitFile:content~3f2a…/Units/Tier1/radar.basic.gesd` | the file of a repository at a commit |
| `@UnitSlot:drone.gnabblo/1`, `@UnitSlot:drone.gnabblo~3f2a…/1` | slot 1 attached to a unit, with the root's version |
| `@Enemy:3`, `@Enemy:3~12` | keyed by `@Drone` 3 without a part, with its own revision |
| `@Stats:3/7`, `@Stats:3/7~12` | part 7 keyed by `@Drone` 3, with its own revision |

An integer id is a decimal with an optional `-` and no leading zero. A Text id is bare when it is not empty, consists
of the ASCII letters, digits, `.`, `_` and `-` and does not read as an integer, and otherwise quoted with `'`, a quote
inside doubled. A revision
is decimal; a hash version is its bytes as lowercase hexadecimal, 40 digits for SHA-1 and 64 for SHA-256 and content
hashes. A part follows the first `/` after the root and its version, which no id, version or ref contains; a bare Text
part also contains `/`, but neither starts with `/` nor contains `//`, which begins a comment in a document, so such a
part is quoted. A keyed handle's version follows the part after `~`, so a Text part containing `~` is quoted as well. Without a version or ref the text of an attached and of a keyed handle with a part are the same, such as `@Stats:3/7`; the handle's type decides which it is. Writers use the bare form whenever it applies. `parse` does not recognize handles;
[documents](Documents.md#handles) and the host's `GesHandle.Parse` do. A *ref* names a version through the owner instead
of stating it: `~#name` with the characters of a [tag](#text-and-tags), as in `@Unit:drone.gnabblo~#live`, and any other ref as
quoted Text, as in `~'1.0'` or `~'feature/x'`. Refs exist only in documents and the host API, which
[resolve](HostRuntime.md#handles) them before a value reaches a script.

### Presence and Emptiness

`nothing` is the absence value. NaN is not a DSL value or special tag. If an
internal numeric operation or conversion produces NaN, the script-visible value
is a `nothing` with the reason `#invalidMath` ([Reasons of GES](#reasons-of-ges)). The spelling `#nan` is an ordinary tag with no numeric
meaning.

`empty` is true for:

- `nothing`
- empty text
- empty lists, maps, dice, and ranges

It is false for ordinary values, including `0`, `false`, `Infinity`, and
`-Infinity`.

`has value` is the exact complement of `empty`.

`default` uses the same presence semantics as `has value`:

```ges
let displayName be unit.name default 'Unknown'
```

`a default b` evaluates `a` and evaluates `b` only when `a` has no value, like
`b when a is empty, otherwise a` without evaluating `a` twice. A chain
`a default b default c` stops at the first operand that has a value; later
operands are not evaluated (see [Expressions and Operators](#expressions-and-operators)).

### Failures

> **Since: Unreleased**

A failure is a `nothing` that carries a reason: a Tag, and optionally details, a Map or a Record. [`fail`](#fail) ends a function
with one, [`:Failure(tag, details)`](#explicit-data-constructors) builds one anywhere, an extension may give one, and GES gives its
[own](#reasons-of-ges) where a present value has no result.

```ges
function weaponOf(kind) {
  return #laser when kind is #scout, otherwise fail #unarmed with [kind: kind]
}
```

Everything that treats `nothing` as absent treats a failure alike: it is `empty`, `is nothing`, `default` replaces it, `if let` and
a condition do not take it, and its text is `nothing`. A script that never asks for the reason sees no difference, except that a
[transaction](#failures-in-a-transaction) refuses to write one that its field does not take.

**Equality.** The reason and the details never count: in Lists, Maps, Records and messages, in membership, `:distinct`, grouping,
set operators, sorting and Map values a failure equals `nothing` and every other failure
([Determinism](Semantics/Determinism.md#failures)). `[missing, failed][:distinct]` keeps the first. To compare two failures,
compare their tags: `failure of a = failure of b`.

#### Asking for a failure

| Expression | Result |
| --- | --- |
| `x is failure` | true for a failure, false for every other value, a plain `nothing` among them |
| `x is not failure` | the opposite |
| `failure of x` | the reason as a Tag, `nothing` for every other value |
| `failure details of x` | the details, `nothing` without details and for every other value |

`failure of` and `failure details of` take one operand like [`type of`](#type-values), so `failure of result.failure` reads the
field first and `failure of x = #blocked` compares the tag. The word `failure` is special only before `of`, before
`details of` and behind `is`; otherwise it is an ordinary name. A predicate cannot be named `failure`
(`validate.invalidPredicate`). [`try`](#try) asks and names both in one statement.

#### Passing failures on

One rule holds for all operations: **an operation that gives `nothing` because an operand is `nothing` gives that operand.** With
several such operands the first failure from the left counts, and plain `nothing` only when none is a failure. So a reason
survives arithmetic, comparison and `=`, `not`, member and index reads, casts, typed parameters and fields, intrinsics, constructors,
calls of predicates, and the unknown result of `and`, `or`, `xor` and `->`:

```ges
let range be (weaponOf(kind: #civil) as :Number) * 2 + 1  // the failure #unarmed
let known be range > 5                               // the failure #unarmed
```

An operation whose operands are all present gives a [reason of GES](#reasons-of-ges) or a plain `nothing`.

The reason is lost where the result is a value and no `nothing`:

| Place | Result |
| --- | --- |
| `failure and false`, `failure or true`, `failure -> true` | `false`, `true`, `true`: the answer does not depend on it |
| conditions, choice conditions, filters, `:any`, `:all`, `:has` | it does not pass |
| `default`, `if let` | the other branch; `x default nothing` drops the reason |
| `as :Boolean`, `as :List`, `as :Map`, `as :Text` and output | `false`, `[]`, `[:]`, the text `nothing` |
| `as :Dice`, `[:count]`, `for` | empty Dice, 0, no pass |
| checks such as `is :Number` | `false` |

**Selectors.** A selector whose source is a failure gives that failure, except `[:count]`. `:sum` and `:average` give the first failure in order
among their values, also behind a value that is merely not numeric. `:sort` and `:order by` give the first
failure when values cannot be ordered because of it. Selectors that return elements, such as `:first`, `:max` or
`:filter`, return them as they are.

**Containers.** A List, Map, Record or message keeps the failures inside it, with reason and details; it is no failure
itself. `for`, reads and selectors give them out again.

<a id="declared-types-and-failures"></a>**Declared types.** The cast to a declared type **keeps a failure, whatever the type**: a parameter of
a function, predicate or handler, and a field of a script Record, also in a Map cast to the Record. Only the cast written with `as`
makes a value of a failure. A plain `nothing` is cast alike in both:

| Given to `:Text`, `:Boolean`, `:List`, `:Map`, `:Dice` | Declared type | `as` |
| --- | --- | --- |
| a failure | the failure | the text `nothing`, `false`, `[]`, `[:]`, empty Dice |
| a plain `nothing` | the text `nothing`, `false`, `[]`, `[:]`, empty Dice | the same |

```ges
record :Note as { text: :Text, done: :Boolean }
let note be :Note(text: weaponOf(kind: #civil))
let reason be failure of note.text                   // #unarmed
let done be note.done                                // false: a plain nothing was cast
let text be note.text as :Text                       // "nothing"
```

So a value of such a place may be a failure, which then does what a plain `nothing` does there: a condition does not pass, `note.text + "!"`
and `note.text = "nothing"` give the failure, and a List operation gives it too.

- A `default` of a field replaces a failure like every `nothing`; a default that fails itself gives its failure.
- `clamped` keeps a failure. A `:List(T)` field given a failure is that failure, also with `max n` or `exactly n`; with fill elements,
  as in `exactly 2 default 0`, it is the List of fills, as for `nothing`.
- An element that is a failure makes the whole `:List(T)` field that failure, for every `T`.
- A computed field with a declared type keeps the failure of its expression.
- A parameter of an [external type's](PublicApi.md#external-type-api) constructor takes no failure: the call gives the failure instead.

#### Reasons of GES

Where every operand is present and still nothing comes out, GES names the reason itself, always without details:

| Reason | Operations |
| --- | --- |
| `#invalidMath` | `+`, `-`, `*`, `/`, `div`, `mod`, `rem`, `^`, unary `-`, `²`, `³` and the numeric intrinsics, from `abs` and `sqrt` to `distance`, `normalize`, `atan2`, `clamp`, `min of`, `max of` and `chance`, without a result for present operands: units that do not fit, an operand that is no number, `mod` or `rem` by zero, a value outside the domain, a [date or time](Semantics/Time.md#arithmetic) out of its range, a result that is no number such as `0 / 0`; `[:sum]` and `[:average]` over numbers without a common result; `from`, `to` and `step` of a Range that are present but no finite numbers of one unit |
| `#invalidText` | a Text cast to `:Number`, `:Percentage`, `:Tag`, `:Bytes` or a [date or time type](Semantics/Time.md) whose form it does not have, also through a declared parameter or field and as the constructor with one argument such as `:Number(text)`; `parse strict` of a Text it does not recognize |
| `#invalidCast` | every other cast of a present value without a form in the type, also through a declared parameter, field or handle union; an [explicit constructor](#explicit-data-constructors) with several arguments, all present, that make no value |

Everything absent stays a plain `nothing`, and so does everything that is no arithmetic, cast or text:

| Plain `nothing` | Example |
| --- | --- |
| a missing key, field, element, entry or store, and reading a member, an index or a selector on a value that has none | `map.b`, `list[9]`, `(1).name`, `[][:first]` |
| a comparison, an order or a sort that present values do not have | `date < 3`, `[1m, 2s][:sort ascending]` |
| `not` and logic over a value without a truth | `not [1]` |
| `[:sum]` and `[:average]` with a value that is no number, a collection operator over a value it does not take | `[1, "x"][:sum]`, `1 & [2]` |
| a field value outside its bounds, a List longer than its bound | `:Hit(power: 200)` with `between 0 and 100` |
| a cast to `:Nothing`, a handle whose state is not there or not visible read as its record | `h as :State` |
| `parse` and `parse strict` of a value that is no Text, of the text `nothing` and of a form that is recognized but makes no value | `parse strict ':Date(2026, 2, 31)'` |
| the result of an extension, unless it [gives a failure](PublicApi.md#failure-values) itself | |

A reason of GES never replaces what an operand brings: `missing + 1` stays plain, `weaponOf(kind: #civil) * "x"` stays
`#unarmed`, and `[1, text as :Number, 0 / 0][:sum]` gives the first of its two. The compiler folds no constant operation that has a
reason, so `0 / 0` in source gives the same as with values from a message.

[Computed fields](Schemas.md#computed-fields) that a schema evaluates, in models, states and documents, know no reasons: they give a plain
`nothing` in all these cases and where they read a failure, and a `:Boolean` one gives `false`. The same field of a script Record
holds the failure, and `as :Boolean` gives what the schema gives. A field of the type `:Failure` cannot be computed.

#### Failures elsewhere

**Stores, documents and JSON.** A schema type takes a failure with a [`:Failure` alternative](Schemas.md#failures), in
states, on the wire, in documents and in generated models; where a type has none, a failure is a plain `nothing`, and a
[transaction](#failures-in-a-transaction) rejects it.
[Text semantics](Semantics/Text.md#explicit-data-forms) and [documents](Documents.md) read `:Failure(…)`, and
[message JSON](MessageFormat.md) writes and reads failures.

## Collections and Selectors

### Lists

Lists preserve order and can contain mixed values:

```ges
let values be [10, 'hello', [1, 2, 3]]
```

Generated lists use a selector-like form:

```ges
let squares be :List[:select x from 1 to 5 => x * x]
let evens be :List[:select x from 1 to 10 where x mod 2 = 0 => x]
let names be :List[:select unit in units => unit.name]
```

### Maps

Maps are keyed by identifier names in literals. Key-only entries default to
`true`.

```ges
let emptyMap be [:]
let unit be [name: 'Ada', hp: 10]
let flags be [enemy:, visible:, armed:]
```

Lookups use member syntax or bracket syntax. Literal text and tag keys are
member lookups; dynamic selectors are resolved at runtime. The `:` prefix is
reserved for structured selectors, type names, and extension namespaces, and
is never an alternate spelling for a map key. Thus `x[:select]` invokes the
`select` operation and `x[#select]` looks up the key named `select`.

```ges
unit.name
unit['name']
unit[#name]
```

Dynamic map lookup with a non-text and non-tag key returns `nothing`.

### Lookup and Membership

`x[y]` performs positional index lookup for integer selectors and member lookup
for text/tag selectors unless `y` starts with a structured selector. Positional
indexes are 1-based.

```ges
let firstItem be items[1]
let hp be unit[#hp]
let hasEnemyFlag be #enemy in flags
let containsUnit be unit in values of units
```

`x in y` checks membership in `y`. Text and tags use ordinal substring
matching over their raw text, without the leading `#` for tags. Lists and dice
check whether one item equals `x`. Ranges check whether numeric `x` is one of
the range terms. Maps and map-like values check whether text/tag `x` is a
key; non-text keys are false. Vector and point values check their
numeric components. `nothing` is a member where an item [equals](Semantics/Determinism.md#equality)
it, so `nothing in [1, nothing]` is `true` and `nothing in [1]` and `nothing in "a"` are
`false`; only `x in nothing` is `nothing`.

`x in values of y` checks values of map-like `y`. It is defined for maps,
records/custom values, external map-like values, vectors, and points. For maps
and records it compares all stored fields. For vectors and points it compares
the `x`, `y`, and `z` components. `nothing in values of y` follows the same
comparison rule; `x in values of nothing` is `nothing`. Lists, dice, ranges, text,
tags, and scalar values are not value-membership containers and return `false`.

`x starts with y` and `x ends with y` are boundary checks. Text and tags compare
raw text with ordinal rules. Lists, dice, and ranges compare sequence prefixes
or suffixes; the right operand must also be a list, dice, or range. Empty
right-hand sequences match. If the left sequence is shorter than the right
sequence, the result is `false`. `nothing starts with y` and
`nothing ends with y` produce `nothing`; other unsupported shapes return
`false`, a right operand that is `nothing` among them.

### Iterator-Backed Selectors

Selectors operate on lists, ranges, dice, maps, custom map-backed values, text,
tags, and other iterable values. Selector chains lower to explicit iterator
loops when no direct fast path exists.

```ges
units[:filter unit where unit.hp > 0]
units[:select unit => unit.name]
units[:any unit where unit.hp <= 0]
units[:all unit where unit.hp > 0]
units[:count unit where unit.hp > 0]
units[:count]
```

`=>` is the projection arrow. `↦` is an alias.

Iterator predicates are evaluated once per item in deterministic source order.
Only a true truth view passes a filter or satisfies a predicate; false and
indeterminate results do not. `:any` short-circuits on the first true result and
is false for an empty source. `:all` short-circuits on the first non-true result
and is true for an empty source. `:select` materializes projected values in
source order. Iterator-backed operations are bounded by the host's
[iterator and generated-collection limits](HostRuntime.md#iterator-and-generated-collection-limits).

### Aggregates

```ges
units[:sum unit => unit.hp]
units[:average unit => unit.hp]
units[:sum]
units[:average]
units[:min unit => unit.hp]
units[:max unit => unit.hp]
units[:highest unit => unit.hp]
units[:lowest unit => unit.hp]
```

Bare `:count`, `:sum`, and `:average` are identity forms. `items[:count]`
counts all finite items, `items[:sum]` is equivalent to
`items[:sum item => item]`, and `items[:average]` is equivalent to
`items[:average item => item]`.

`sum` and `average` accept exactly the values recognized by `is numeric` after
projection: Number/Quantity, Percentage, Boolean and Dice. Boolean contributes
integer 0/1; Dice contributes the exact integer sum of its rolls (zero for empty
Dice), including singleton input. Number/Quantity and Percentage retain their
existing numeric, unit and percentage arithmetic rules. Text, tags and other
nonnumeric values are not converted.
A nonnumeric value (including Nothing) or incompatible units makes the result
Nothing, even for a singleton; a [failure](#passing-failures-on) among the values gives itself. Remaining projections still execute in order;
an invalid intermediate result cannot recover. Empty valid input gives integer
zero for `sum` and Nothing for `average`; invalid input gives Nothing for both.
String concatenation and other overloaded additions remain available via `fold`.
The first Number/Quantity or Percentage retains its storage kind and unit; no unitless-zero
identity exception is introduced.

`min`/`max` and `highest`/`lowest` return the winning source item, selected by
the projection.

> **Since: 0.7.0** — `argmax` and `argmin`

```ges
[3, 9, 9, 1][:argmax]
units[:argmin unit => unit.hp]
@Unit[:argmax unit => unit.hp]
```

`argmax` and `argmin` select the same winner as `max` and `min`, with the same
comparison and optional projection, but return its 1-based position in the
source: `[3, 9, 9, 1][:argmax]` is 2, since the first of equal winners wins.
Empty input gives Nothing. Over a [store](#stores), `@Name[:argmax e => …]` and
`@Name(root)[:argmax e => …]` project the states and return the winner's handle.

### Fold and Reduce Selectors

> **Since: 0.2.0**

`source[:fold acc be seed, value => expression]` performs a left fold in the
source's ordinary iterator order. Source and seed are evaluated exactly once,
including the seed for an empty or invalid source. The seed is the initial
accumulator; the step runs once per element. Empty sources return the seed.

`source[:reduce acc, value => expression]` uses the first element as the initial
accumulator and evaluates the step for each remaining element. Empty sources
return nothing; a single element is returned unchanged without evaluating the
step. Both operations accept the existing finite iterator sources used by
projection selectors; an invalid iterator source produces nothing.

The accumulator and element names are distinct, cannot shadow visible bindings,
and are visible only in the step. The step is an ordinary expression, including
`when ... otherwise ...`; its result replaces the internal accumulator, even if
nothing. This does not add mutable script bindings or implicit early termination.
The operation does not materialize its source or construct an output collection.
Only actually executed bytecode instructions consume opcode budget, using the
same rules as other selectors. No synthetic cost equalization is performed.

```ges
let scores be [10, 20, 30]
let total be scores[:fold acc be 100, value => acc + value] // 160
let sum be scores[:reduce acc, value => acc + value]       // 60
let seedOnly be [][:fold acc be 100, value => acc + value] // 100
let noResult be [][:reduce acc, value => acc + value]     // nothing

let readings be [10, nothing, 20]
let validTotal be readings[:fold acc be 0, value =>
  acc + value when value has value otherwise acc]         // 30
```

### First, Last, and Single

```ges
units[:first]
units[:last]
units[:single unit where unit.id = targetId]
units[:first unit where unit.hp > 0]
```

Without a filter, `:first`, `:last`, and `:single` are direct terminals for
lists, dice, ranges, maps, custom map-backed values, text, tags, and iterator
chains.
Empty, unsupported, or invalid sources yield `nothing`; `:single` also yields
`nothing` when more than one element is present.

### Sorting, Distinct, and Grouping

```ges
units[:sort ascending]
units[:sort descending]
units[:order by unit => unit.hp ascending]
units[:distinct]
units[:distinct by unit => unit.kind]
units[:group by unit => unit.team]
```

`:sort ascending` and `:sort descending` are defined for lists, dice, ranges,
and iterator chains. Lists and iterator chains materialize sorted lists. Dice
also materialize a list so the requested order is preserved instead of being
normalized back into dice order. Ranges stay ranges when the requested direction
can be represented by swapping the range bounds and negating the step. Maps are
already key-canonical and are not sort targets; sorting a map yields `nothing`.

`:order by` is defined for lists and iterator chains only. It orders the
original items by the projected key and materializes a list. Dice, ranges, maps,
scalars, and `nothing` yield `nothing` for `:order by` because projecting a sort
key over those direct values is not a meaningful collection operation.

`:distinct` is defined for lists, dice, and iterator chains. Lists keep their
first occurrence order, dice keep their dice result type, and iterator chains
materialize a list. `:distinct by` is defined only for lists and iterator
chains because the projection operates on structured items. Dice and other
non-list values yield `nothing` for `:distinct by`.

`:group by` is defined for lists, maps, and iterator chains. Lists and iterator
chains group their source items by the projected key and return a map from the
projected key text to a list of matching source items. Maps group their visible
values in stable key order. Direct dice, ranges, text, tags, scalars, and
`nothing` yield `nothing`; dice and ranges are scalar-like direct values for
grouping and must be iterated explicitly when per-element grouping is wanted.

### Map Selector

The `:map` selector builds a map. Without a value projection, the selected item
is used as the value.

```ges
let byName be units[:map unit by unit.name]
let hpByName be units[:map unit by unit.name => unit.hp]
```

### Contains and Boundaries

```ges
items[:contains target]
items[:contains any candidates]
items[:contains all required]

text starts with 'A'
text ends with 'Z'
#active starts with 'act'
'active' ends with #ive
```

`:contains value` applies ordinary membership to the selected source.
`:contains any candidates` and `:contains all candidates` require the right-hand
source to contain respectively at least one or every item from the candidate
list, dice, text/tag scalar sequence, range, or iterator. Empty candidates make
`any` false and `all` true. If the selected source is `nothing`, the result is
`nothing`; an unsupported candidate shape follows the same empty-candidate rule.

### Slice, Shuffle, Draw, and Choose

```ges
items[:take first 3]
items[:take last 3]
items[:take highest 2]
items[:drop lowest 1]
items[:shuffle]
items[:draw 2]
items[:choose 1 at random]
items[:choose 3 unit where unit.hp > 0 weighted by unit => unit.priority]
```

`:draw 1` is equivalent to `:first`; `:draw n` with `n > 1` is equivalent to
`:take first n`. Deterministic `:choose` follows the same rule:
`:choose 1` is equivalent to `:first`, and `:choose n` with `n > 1` is
equivalent to `:take first n`. Random choice uses random selection without
replacement: `:choose 1 at random` returns one item or `nothing`, while
`:choose n at random` returns up to `n` randomly selected items. Weighted
choice evaluates the `weighted by` expression per candidate and chooses without
replacement from positive finite weights. `:choose 1 weighted by ...` returns
one item or `nothing`; `:choose n weighted by ...` returns a list.

The count in `:choose` must fit the V1 signed 16-bit immediate: `1` through
`32767`, inclusive. A larger count is rejected during compilation with
`validate.numericLimitExceeded`; it must not wrap or truncate. This bound applies
equally to deterministic, random, filtered, and weighted choice.

`:reverse` is defined for lists, dice, ranges, and iterator chains. Lists
reverse into lists. Dice reverse into lists so the requested order is preserved
instead of being normalized back into dice order. Ranges reverse into ranges by
swapping the effective bounds and negating the step, unless a floating range
cannot be reproduced exactly in reverse
([Determinism](Semantics/Determinism.md#iteration-and-ranges)). Iterator chains materialize
reversed lists. Maps, scalars, and `nothing` yield `nothing`.

`:shuffle` is defined for lists, dice, ranges, and iterator chains and always
materializes a list. This allows game-oriented cases such as shuffling a card
range with `from 1 to 32[:shuffle]`. A Range longer than `MaxRangeItems`
shuffles to an empty list with a limit observation, as `as :List` does
([Host runtime](HostRuntime.md#iterator-and-generated-collection-limits)).
Maps, scalars, and `nothing` yield `nothing`.

### Dice Patterns and Object Matching

Dice and dice-like collections support pattern selectors:

```ges
roll[:has pair]
roll[:has three of a kind]
roll[:has pair of 6]
cards[:has four of 'King']
roll[:has full house]
roll[:has straight]
roll[:take pair]
```

Pattern selectors are defined for dice and lists. Other values are not pattern
sequences: `:has ...` yields `false`, while `:take ...` yields `nothing`.

Count patterns use normal value equality. `pair` means at least two equal
values. `three/four/five/six/seven of a kind` mean at least that many equal
values. `... of expression` checks the concrete evaluated face/value instead.

`full house` is exact: the sequence must contain exactly two distinct values
with counts `3` and `2`. For `:take full house`, the first triple in source
order and then the first matching pair in source order are returned.

`straight` is numeric/integer based. It coerces each item to its integer value,
ignores duplicate integers, sorts the unique integers descending, and requires
the whole unique sequence to be consecutive with no gaps. A sequence containing
a value without an integer representation does not match a straight.

`:take ...` returns dice for dice sources and lists for list sources.

Object matching checks map-like structures:

```ges
units[:has [hp: 10]]
units[:has [position: [x: 1, y: 2]]]
units[:has [tags: [#boss, #flying]]]
units[:has [position: ([x: 1, y: 2])]]
```

It is `true` when one element matches every entry of the pattern; the pattern
`[]` has no entry and matches every element. What follows the colon of an entry
decides how the field is matched:

- Brackets that begin with an entry, such as `[x: 1, y: 2]`, are a nested
  pattern. The field matches when it matches every entry of it; other keys of
  the field do not matter. A nested pattern has at least one entry, and nothing
  but the next entry or the end of the pattern follows it.
- Everything else is an expression, and the field matches when it equals the
  value as with `=`. That includes `[]`, the empty List, `[:]`, the empty Map,
  a List such as `[[x: 1]]`, whose Maps are no patterns, and a Map in
  parentheses, which has to have exactly the same keys.

So `[position: [x: 1, y: 2]]` also finds a position with a `z`,
`[position: ([x: 1, y: 2])]` does not. An expression that begins with a
non-empty Map, such as `([x: 1] | rest)`, stands in parentheses. Unlike an entry
of a Map literal, an entry of a pattern always has a value. Line breaks and
comments inside the brackets change nothing.

### Collection Operators

Collection-level binary operators:

```ges
a | b
a & b
a zip b
```

Collection addition uses `+` for single-value insertion. `list + any` appends
exactly one value and `any + list` prepends exactly one value, so
`[1, 2] + [3, 4]` becomes `[1, 2, [3, 4]]`. Dice values preserve dice semantics
only for unitless positive integers: `dice + integer` and `integer + dice`
insert one roll and return sorted dice. Other dice/scalar additions produce
`nothing`.

Collection union uses `|`. `list | list` combines both lists. `list | dice` and
`dice | list` produce a list; `dice | dice` produces sorted dice. `map | map`
merges keys and values with right-hand keys replacing left-hand keys, Text keys
and [handle keys](#handles) each among themselves.
`map | listOfKeys` adds missing keys as flag entries with value `true` and
keeps existing keys and values. Other operand combinations produce `nothing`.

Collection intersection uses `&`. `list & list`, `list & dice`, and
`dice & list` use multiset semantics and produce a list. `dice & dice` produces
sorted dice. `map & map` keeps keys present in both maps, with the keys and
values of the left map. `map & listOfKeys` keeps only listed keys. `dice & integer` and
`integer & dice` are not defined; write `dice & :Dice([integer])` when a
single-roll dice intersection is intended.

Collection subtraction uses `-`. `list - scalar` removes the first matching
item, including when the scalar is `nothing`; an absent match leaves the list
unchanged. For example, `[1, nothing, 2, nothing] - nothing` is `[1, 2, nothing]`.
This collection rule takes precedence over scalar `nothing` propagation.
`list - list` and `list - dice` remove matching items with multiset semantics
and produce a list. `dice - integer` removes one roll and returns dice,
`dice - dice` performs multiset subtraction and returns dice, and `dice - list`
returns a list. `scalar - list` and `list - map` produce `nothing`. `map - map`
removes keys present in the right map. `map - tag`, `map - text`, `map - handle`
and `map - listOfKeys` remove matching keys. Other unsupported operand
combinations produce `nothing`.

`bytes + bytes` concatenates both Bytes. Bytes with Text follow the Text rule
below, and Bytes with a List the insertion rule above; `+` with Bytes and any
other operand produces `nothing`.

`zip` is defined for lists only. It pairs items by index up to the shorter
operand length and returns a list of maps with `left` and `right` entries.
Other operand combinations produce `nothing`.

`listOfKeys` means a list containing only text, tag or handle values. A text or
tag means the Text key and a handle the handle key, whatever its version; of
equal handles in the list the last one becomes the key of an added flag entry.
A key list containing any other value produces `nothing`. *Since: Unreleased —*
handles in a key list and `map - handle`.

`+` concatenates text when either operand is text. The non-text operand is
formatted with the same text representation used by `as :Text`, so
`'100' + '200'` is `'100200'` and `'hp: ' + 10` is `'hp: 10'`.

## Randomness, Dice, and Series

`random` is a built-in random expression form. Bounds are evaluated left to
right. Two integral, unitless bounds draw a uniformly distributed signed-64-bit
integer including both ordered bounds. A bound written as a decimal literal,
such as `10.0`, also negated (`-10.0`), through a constant whose literal is
decimal, or as a math constant such as `pi`, selects the Binary64 draw even
when its value is integral; the spelling is decided at compile time, so a bound
read from a binding or a call counts by its value. Otherwise compatible finite
numeric bounds draw a Binary64 value by scaling a `[0, 1)` source; final Binary64
rounding may nevertheless equal the upper bound. Reversed bounds are accepted.
Equal bounds return that bound without consuming random state. Incompatible
units, absent values, non-numeric values, and invalid non-finite bounds produce
`nothing`:

```ges
let dieRoll be random from 1 to 6
let chance be chance 25%
```

Stored dice results have a deterministic data-literal form:

```ges
let results be :Dice[1, 3, 6, 3]
let noResults be :Dice[]
```

`:Dice[...]` accepts comma-separated, unitless numeric literals with values from
1 through 2,147,483,647. Decimal and underscore spellings follow the
ordinary numeric-literal grammar and must decode to an integer, for example
`:Dice[1.0, 2, 1_000]`. Signs, expressions, identifiers, constants, nested values,
and trailing commas are not part of this literal form. Invalid source literals
fail with `parse.syntax`. Source whitespace and comments follow the normal
source rules. The result preserves duplicates and uses the existing descending
dice order. Literal construction consumes no random values. Selectors and
indexing apply normally after the closing bracket.

`:Dice(values)` and `values as :Dice` remain conversions of an existing value;
they are the forms for computed lists of rolls. Text output and recognition of
stored results are defined in [Text semantics](Semantics/Text.md).

Dice rolls use `roll dice NdM`, where both `N` and `M` are positive integer
literals. They draw `N` independent integers from `1` through `M` inclusive and
produce a sorted dice value. This phrase consumes random. `:Dice(...)` remains
the deterministic dice constructor and `:Dice` remains the dice type reference:

```ges
let diceRoll be roll dice 5d6
let hasFullHouse be diceRoll[:has full house]
```

`series fibonacci` and `series factorial` create deterministic, unbounded lazy
series. `series[:term index]` uses a zero-based, unitless, non-negative integer
index; an invalid index yields `nothing`. Series do not expose mutable position.
Collection limits still apply when a selector materializes multiple values.

The exact generator transition, seed interpretation, integer rejection
sampling, floating-point construction, nested seeded scopes, and known-answer
vectors belong to [Determinism](Semantics/Determinism.md).

## Extensions

Extension references use `:extension.function`. Calls support the same ordered
argument model as script callables and may use any of these source shapes:

```ges
:combat.damage(base: 10, multiplier: 2)
:math.maximum of left and right
:log.write value: result
:text.length value
:clock.now
```

> **Since: Unreleased** — nested namespaces

A namespace may have any number of segments: `:navigation.core.distance(a, b)`
calls `distance` in the namespace `navigation.core`. The longest dotted path is
the name and its last segment the function, in every place an extension is
named: a call in each of its shapes, `value is :sensor.radar.visible`, an index
or selector operand and [inline assembly](InlineAssembly.md). A namespace has no
relation to the one above it: `:navigation.distance` and
`:navigation.core.distance` are two functions, and neither needs the other.

`:clock.now.id` therefore names the function `id` in the namespace `clock.now`,
not a field of what `:clock.now` gives; that is `:clock.now().id` or
`(:clock.now).id`.

The unlabeled unary form accepts any unary expression, including `parse`:
`:test.echo parse value` has the same argument as `:test.echo(parse value)`.
A following binary operator remains outside that unary argument; for example,
`:test.echo parse value + 1` means `(:test.echo(parse value)) + 1`.

> **Since: Unreleased** — calls at the end of a line

A call without parentheses reads its argument also on the next line, except where
that line begins a statement, a declaration or the next field of a schema. The
call then has no argument and ends at its name:

```ges
let now be :clock.now
let later be now + 5s
```

An expression that stands alone on the next line is still read as the argument;
write `:clock.now()` before it.

An extension call with explicit argument parentheses, including `()`, accepts
postfix member access and collection selectors directly on its result:
`:board.top(zone: #discard).id` and `:board.cards(zone: #draw)[:count]`.
These suffixes chain and bind before surrounding arithmetic, just as after an
ordinary function call. Parenthesis-free calls retain their existing argument
binding; use `(:board.top #discard).id` to access the result of that form.

The compiler binds an extension by namespace, function name, and ordered
argument labels. A schema [declares](Schemas.md#extensions) it and the compilation
[imports](#imports) it; a call that no imported declaration has is the error
[`validate.undeclaredExtension`](#undeclared-extensions) (**Since: Unreleased**).
The compiler knows nothing of what a host registers. Loading resolves the same
identity against the registry of the host; no reflection or host-language
callable is part of source semantics.
`value is :extension.predicate` is permitted only for a unary extension with one
unlabeled argument, and its result is normalized to boolean or `nothing`.

Built-in math intrinsics are opcodes rather than standard extensions:

- `floor`, `ceil`, `truncate`
- `round half even`, `round half up`, `round half down`
- `rad`, `deg`, `wrap degree`
- `abs`, `ln`, `exp`, `sqrt`, `cbrt`, `chance`
- `sin`, `cos`, `tan`, `asin`, `acos`, `atan`
- `atan2`, `hypot`, `distance`, `distance squared`, `length squared`,
  `normalize`, `dot`, `cross`, `angle between`
- `series fibonacci`
- `series factorial`

A call or test of a declared extension the Host does not register, or registers with
other labels, compiles and fails to load with `link.missingExtension`
([call sites](Diagnostics.md#link-call-sites)); it is not a language evaluation
result.

### Standard host library

> **Since: 0.7.0**

The extension namespace `host` belongs to GES. Its functions, the *standard host library*, are declared in its module: a compilation
[imports](#imports) `ges.host` or `:host` (**Since: Unreleased**), and the host registers them. Without the import, and for every name
the library does not have, a `:host` call is [`validate.undeclaredExtension`](#undeclared-extensions) like any other. `import ges.host` also brings the type `:HostStorage`, which a script that only
calls the functions does not name. An embedding cannot register its own extension in it: the Bridge registries reject one at
registration ([Public API](PublicApi.md#handle-sources)). Every namespace below `host`, such as `host.time`, belongs to GES
as well and follows the same rules (**Since: Unreleased**); the library has no function there. `hosted` and `app.host` are
ordinary namespaces.

| Call | Result |
| --- | --- |
| `:host.storage()` | `:HostStorage(free:, bytes:, limit:)`, Number fields with exact integer [logical bytes](HostRuntime.md#logical-bytes) of the host's own storage, read once per call |
| `:host.now()` | the `:Instant` of the host's [wall clock](HostRuntime.md#wall-clock), read once per logical message |

`bytes` is what the host's own stores hold, `limit` its [storage limit](HostRuntime.md#storage) and `free` is
`limit - bytes`, never below 0. Without a limit, `limit` and `free` are `nothing`. Entries of native sources do not count.

`:host.now()` gives the same instant to every call in one logical message, in each of its handlers; a reading outside the
years 0001 to 9999 is `nothing`. Computed fields cannot call it.

## Records and Custom Types

Records are immutable map-like values with declared fields:

```ges
record :Gauge as {
  current: :Number clamped between 0 and maximum,
  maximum: :Number clamped between 0 and infinity default 100,
  percentage: :Percentage computed by
    0% when maximum <= 0,
    otherwise (current / maximum) as :Percentage
}

let hp be :Gauge(current: 25)
```

Field constraints:

- Field names must be unique; a repeated field name is `validate.duplicateVariable`.
  The completed Record follows the map/record key order defined in
  [determinism semantics](Semantics/Determinism.md#iteration-and-ranges).
- A field type is a built-in type, a record of the program in any source, or a
  configured external type, so records may contain records and external values.
  Any other field type is `validate.invalidTypeConstructor`.
- A non-computed field is a constructor parameter. Omitted constructor arguments
  bind `nothing`; unknown labels, duplicate labels, or excess positional
  arguments are static errors.
- A field type casts the input value; a [failure](#declared-types-and-failures) stays one. Fields are processed in declaration order.
- `clamped between min and max` evaluates both bounds in the constructor frame,
  clamps the already cast numeric value, and casts the result to the field type
  again.
- `default expression` gives a constructor parameter the value it takes when its
  argument is left out or gives `nothing`, in a static call, a Map cast and
  `parse` alike. It is evaluated in the constructor frame like the clamp bounds,
  only when needed, and then cast and clamped like a given argument. A field
  without a default binds `nothing` as before. A computed field takes no
  default; `default` before `computed by` is `parse.syntax`. A default means the
  same as a [schema default](Schemas.md#defaults): the value of a field that is
  left out; since `nothing` is absence in a script, an argument that gives
  `nothing` counts as left out. *Since: 0.7.0.*
- `:List(T)` casts every element to `T` and gives the field `nothing` when an
  element does not convert, with the reason of the first such element. `max n` bounds it from above and `exactly n` makes
  it a fixed List of `n` elements, `n` being a positive whole number of at most
  12 digits; the same bounded List as a [schema List](Schemas.md#fixed-lists).
  A List longer than its bound gives `nothing`. A fixed List's `default` is
  its fill element, cast to `T`: a left-out argument becomes `n` copies of it
  and a shorter List is filled at its end; without a default a shorter List
  gives `nothing`. `default []` on a fixed List, `clamped` on a List field and
  a bound other than a positive whole number are `parse.syntax`; an unknown
  element type is `validate.invalidTypeConstructor`. *Since: 0.7.0.*
- `computed by expression` derives the field from constructor fields and fields
  computed earlier in declaration order, then casts the result to its field
  type.
- Computed fields are not constructor parameters and cannot be set by record
  construction.
- Prefixing a non-computed field with `_` makes that constructor parameter
  positional/unlabeled while keeping the field name for member access:

```ges
record :Super as {
  _ xValue: :Number clamped between 1 and 10,
  yValue: :Number,
  zValue: :Number computed by xValue * yValue + 10%
}

let rec be :Super(10, yValue: 10)
```

Record values are immutable, expose fields through member access, participate in
map ordering and iteration through their field map, and keep their exact custom
type identity. Custom type checks use `is :TypeName`. Casting a map to a record
invokes the same constructor by matching map keys to constructor labels.

## Language and host boundary

The language defines handler matching, handler evaluation, `emit`, and
`publish`. Program loading, dynamic linking, priorities, subscription snapshots,
queue acceptance, scheduling, runtime observers, outbound sinks, and execution
results are not source-language constructs. Their complete portable contract is
owned by [Host runtime](HostRuntime.md). The transport representation produced
by compilation is owned by [Program model](ProgramModel.md), [Bytecode](Bytecode.md),
and [Binary format](BinaryFormat.md).

## Evaluation Failures, Runtime Errors, and Limits

Ordinary script evaluation has no catchable exception mechanism. An unsupported
value combination, failed cast, missing member/index, or invalid numeric domain
evaluates to a defined value instead of aborting the handler. Depending on the
operation that value is `nothing`, an explicitly documented boolean or empty
collection, or an internal numeric `NaN`; internal `NaN` is normalized and
observed by scripts as `nothing`. A script gives its own reasons with [failures](#failures), which are such a `nothing` too.

Most ordinary operators propagate a `nothing` operand to `nothing`, but this is
not a universal rewrite rule. Presence and recovery constructs intentionally
inspect it: `empty nothing` is `true`, `nothing has value` is `false`,
`nothing is nothing` is `true`, and `nothing default fallback` evaluates to the
fallback. Each operator or cast retains its more specific documented behavior.

Actual runtime errors are host/VM failures rather than ordinary expression
results. Resource-limit violations, invalid executable state, and failures at
native, extension, or external boundaries can terminate the active handler and
produce a structured runtime diagnostic. They do not become script values and
cannot be caught in the language. The host resets the failing handler state and
continues according to the deterministic dispatch contract.

Source processing reports distinct parse, validation, and compile diagnostics.
Their stable language-neutral codes and locations are defined by
[Diagnostics](Diagnostics.md). Compilation validates at least:

- naming conventions
- duplicate definitions and duplicate parameters
- callable arity
- direct and indirect cyclic calls (recursion is not part of the language)
- predicate return type (`:Boolean` or `nothing`)
- effects in functions, predicates and records, `return` and `fail` outside of functions and predicates, and statements behind them
- handler message-name shape
- record field definitions
- unknown or invalid type forms

### Source nesting limits

Compilation accepts expression nesting up to **32** and statement-body nesting
up to **32**, inclusive. These are fixed portable source limits, independent of
the native call stack, optimization, debug options, and runtime Host limits.
Exceeding either limit fails compilation with `parse.sourceNestingExceeded`
and a source location; it must not terminate the embedding process. A limit
failure may stop parsing immediately without further syntax-error recovery.

Expression depth is measured before constant folding. A literal or name has
depth one. A parenthesized expression adds one. Each unary or binary operation,
call, constructor, collection literal, member/selector access, range, random
expression, generated collection, or guarded choice adds one to the greatest
depth of its contained expressions. The expressions in the clauses of a selector,
such as the body of a lambda, are contained in the access like its source, and the
tags of a constructed message in the constructor. Binary chains follow the language's
associativity, so `a + b + c` and `a ^ b ^ c` each have depth three. Negated
tests/membership count the test and its negation separately. Nested object-match
patterns add one per pattern; argument labels, map entries, selector metadata,
and choice-branch separators add no level. Sibling expressions use the maximum,
not the sum. Parentheses belonging to call syntax add no separate grouping level.

Statement-body depth counts enclosing `if`/`else`, `for`, `random with`,
`transaction` and `on failure` bodies, whether braced or single-statement; the
`if` of an `else if` and each further iteration of a `for … and …` stand in a
body of their own. The top-level body of a handler,
function or predicate does not count. Conditions and expressions inside statements retain their independent
expression limit. Depth resets between sibling bodies and source documents.
Whitespace, comments, and delimiters inside text literals do not add depth.

### Runtime limits

Runtime limits cover:

- maximum processed events
- maximum queued messages
- maximum execution steps
- maximum register values
- maximum loop iterations
- maximum call depth
- maximum range items
- maximum generated collection items
- maximum value nesting depth
- maximum dice count and dice sides

Runtime limits are reset per handler, while a host frame budget is an independent
scheduling constraint, which a [transaction block](#transactions) may exceed. Crossing a limit terminates the active handler through a
structured runtime diagnostic; it must not escape as an implementation-language
exception or corrupt later dispatch. Ordinary unsupported value operations use
the explicitly documented `nothing`, [failure](#reasons-of-ges), boolean, empty-collection, or numeric `NaN`
result instead.

## Informative example

```ges
module robot

record :Scan as {
  distance: :Quantity(m),
  angle: :Quantity(°),
  strength: :Percentage
}

predicate close(_ scan) be scan.distance < 30m
predicate strong(_ scan) be scan.strength > 50%

on Tick {
  publish Scan
}

on Scanner(data as :Scan) {
  if data is close and data is strong {
    publish Fire
  } else {
    publish Turn(angle: 15°)
  }
}

on undeliverable as message {
  emit Heard(message: message, tags: message.tags)
}
```

## Grammar

The grammar uses the extended BNF expression syntax understood by JetBrains
Grammar-Kit so that `bnf` code fences receive useful syntax highlighting in
IntelliJ-based editors. A rule uses `::=`; adjacent expressions form a sequence;
`|` separates alternatives; `[ X ]` is optional; and `( X )*` / `( X )+` mean
zero-or-more / one-or-more repetitions. Quoted text is a terminal. Uppercase
bare names such as `LOWER_NAME`, `VARIABLE_NAME`, `TYPE_TAG`, `MODULE_NAME`,
`CONSTANT_REFERENCE`, `MESSAGE_NAME`, `HANDLE_TYPE`, `NUMBER`, and `NL` are lexical token
categories governed by the lexical rules above; `LOWER_NAME` and
`VARIABLE_NAME` include a name in backticks; `UNIT_SYMBOL` is a unit symbol
or ASCII spelling from [Quantities](#quantities).

This is only a notation contract. The specification does not adopt Grammar-Kit
rule attributes, parser generation, recovery, pinning, or PEG conflict
resolution. Separators are required only where shown; `NL` is `LF`, `CRLF`, or
`CR`, and the parser also accepts it around punctuation and operators where
token separation is unambiguous.

```bnf
compilation_unit ::= separators [module_declaration separators] (import_declaration separators)* (top_level_declaration separators)* EOF
separators ::= (NL | ';')*
module_declaration ::= 'module' MODULE_NAME
import_declaration ::= 'import' (MODULE_NAME | import_item (',' import_item)* [import_origin] | import_direction MESSAGE_NAME (',' MESSAGE_NAME)* ['partial'] [import_leading] ['by' 'name'] [import_origin])
import_item ::= custom_type_tag | HANDLE_TYPE | ':' MODULE_NAME
import_direction ::= 'inbound' | 'outbound'
import_leading ::= 'leading' '(' LOWER_NAME (',' LOWER_NAME)* ')'
import_origin ::= 'from' MODULE_NAME
top_level_declaration ::= constant_definition | record_definition | handle_definition | predicate_definition | function_definition | event_handler

constant_definition ::= 'constant' CONSTANT_REFERENCE 'be' scalar_literal

handle_definition ::= 'handle' HANDLE_TYPE 'of' custom_type_tag ('with' 'id' handle_key | 'keyed' 'by' HANDLE_TYPE ['with' 'part' handle_key])
handle_key ::= ':Number' 'integer' 'between' handle_key_bound 'and' handle_key_bound | ':Text' 'max' POSITIVE_INTEGER
handle_key_bound ::= ['-' | '−'] NUMBER

record_definition ::= 'record' custom_type_tag 'as' '{' separators [record_field (record_field_separator record_field)*] separators '}'
record_field_separator ::= ',' separators | separators
record_field ::= ['_'] field_name ':' (list_field_type | (type_reference | handle_union) ['clamped' 'between' expression 'and' expression]) ['default' expression | 'computed' 'by' expression]
list_field_type ::= ':List' '(' type_reference ')' [('max' | 'exactly') LIST_BOUND]

predicate_definition ::= 'predicate' LOWER_NAME definition_parameters callable_body
function_definition ::= ['export' NL*] 'function' LOWER_NAME definition_parameters callable_body
callable_body ::= 'be' expression | NL* '{' separators [statement (statement_separator statement)*] separators '}'
definition_parameters ::= '(' [parameter (',' parameter)*] ')'
parameter ::= LOWER_NAME ['as' (type_reference | handle_union)] | '_' VARIABLE_NAME ['as' (type_reference | handle_union)]

event_handler ::= 'on' handler_endpoint [handler_binding] handler_tag_filter* '{' separators [statement (statement_separator statement)*] separators '}'
handler_endpoint ::= MESSAGE_NAME | 'initialization' | 'undeliverable'
handler_binding ::= '(' [parameter (',' parameter)*] ')' | 'as' VARIABLE_NAME
handler_tag_filter ::= 'matching' tag_alternatives (',' tag_alternatives)*
                     | 'without' TAG_LITERAL (',' TAG_LITERAL)*
tag_alternatives ::= TAG_LITERAL ('|' NL* TAG_LITERAL)*
statement_separator ::= NL | ';'

statement ::= emit_statement | publish_statement | let_statement | if_statement | for_statement | seeded_random_statement | transaction_block | verb_statement | return_statement | fail_statement | try_statement | expression_statement
emit_statement ::= 'emit' (message_expression [tag_clause] | delayed_send)
publish_statement ::= 'publish' (message_expression [tag_clause] | delayed_send)
message_expression ::= MESSAGE_NAME [parenthesized_arguments] | expression
tag_clause ::= 'with' expression (',' expression)*
send_expression ::= ('emit' | 'publish') (send_message_expression [send_tag_clause] | delayed_send)
delayed_send ::= ('after' expression [timer_name] | 'every' expression timer_name) send_message_expression [send_tag_clause]
timer_name ::= 'named' unary_expression
cancel_expression ::= 'cancel' ('named' | 'all' | unary_expression)
send_message_expression ::= MESSAGE_NAME [parenthesized_arguments] | unary_expression
send_tag_clause ::= 'with' unary_expression (',' unary_expression)*
let_statement ::= 'let' VARIABLE_NAME 'be' (transaction_block | expression)
transaction_block ::= 'transaction' ['overwrite'] ['keyed' 'by' expression] '{' separators [statement (statement_separator statement)*] separators '}'
verb_statement ::= 'set' verb_path 'to' expression | 'add' expression 'to' verb_path | 'append' expression 'to' verb_path |
                   'subtract' expression 'from' verb_path | 'scale' verb_path 'by' expression |
                   'raise' verb_path 'to' 'at' 'least' expression | 'lower' verb_path 'to' 'at' 'most' expression |
                   'remove' 'first' 'from' verb_path | 'remove' verb_path
verb_path ::= (store_expression | HANDLE_TYPE | VARIABLE_NAME) ('.' field_name ['[' expression ']'])*
if_statement ::= 'if' if_check (';' if_check)* [';'] statement_body ['else' statement_body]
if_check ::= expression | 'let' VARIABLE_NAME 'be' expression
binding_names ::= VARIABLE_NAME (',' VARIABLE_NAME)*
for_statement ::= 'for' for_clause ('and' for_clause)* statement_body
for_clause ::= binding_names ('in' expression | range_source)
seeded_random_statement ::= 'random' 'with' expression statement_body
return_statement ::= 'return' [expression]
fail_statement ::= 'fail' expression ['with' expression]
try_statement ::= 'try' ('let' VARIABLE_NAME 'be' expression | expression) NL* 'on' 'failure' ['as' VARIABLE_NAME [',' VARIABLE_NAME]] '{' separators [statement (statement_separator statement)*] separators '}'
expression_statement ::= expression
statement_body ::= statement | '{' separators [statement (statement_separator statement)*] separators '}'

expression ::= guarded_choice_expression
guarded_choice_expression ::= value_first_choice | condition_first_choice
value_first_choice ::= implication_expression ['when' implication_expression (',' ['or'] implication_expression 'when' implication_expression)* [','] 'otherwise' implication_expression]
condition_first_choice ::= 'when' implication_expression 'then' implication_expression (',' ['or'] 'when' implication_expression 'then' implication_expression)* [','] 'otherwise' implication_expression
implication_expression ::= default_expression [implication_arrow implication_expression]
implication_arrow ::= '->' | '→' | '⇒'
default_expression ::= collection_union_expression ('default' collection_union_expression)*
collection_union_expression ::= collection_intersection_expression ('|' collection_intersection_expression)*
collection_intersection_expression ::= collection_zip_expression ('&' collection_zip_expression)*
collection_zip_expression ::= or_expression ('zip' or_expression)*
or_expression ::= xor_expression (('or' | '∨') xor_expression)*
xor_expression ::= and_expression (('xor' | '⊕') and_expression)*
and_expression ::= equality_expression (('and' | '∧') equality_expression)*
equality_expression ::= membership_expression (('=' | '<>' | '≠') membership_expression)*

membership_expression ::= type_operation_expression (membership_operator type_operation_expression)*
membership_operator ::= 'in' | '∈' | '∉' | 'has' 'value' | 'in' 'values' 'of' | 'starts' 'with' | 'ends' 'with'
type_operation_expression ::= relational_expression type_operation*
type_operation ::= 'as' type_reference |
                   'is' [not_operator] ('nothing' | 'failure' | type_reference | HANDLE_TYPE | numeric_check | 'empty' | extension_reference | LOWER_NAME |
                   signature_check |
                   'between' additive_expression 'and' additive_expression |
                   'at' ('least' | 'most') additive_expression | ('less' | 'more') 'than' additive_expression |
                   additive_expression ['or' ('less' | 'more')])
relational_expression ::= additive_expression (('<' | '>' | '<=' | '>=' | '≤' | '≥') additive_expression)*
additive_expression ::= multiplicative_expression (('+' | '-' | '−') multiplicative_expression)*
multiplicative_expression ::= unary_expression (('*' | '×' | '·' | '⋅' | '/' | '÷' | 'div' | 'mod' | 'rem') unary_expression)*
unary_expression ::= ('-' | '−' | not_operator | 'empty' | 'parse' ['strict']) unary_expression | unary_intrinsic_expression | power_expression
not_operator ::= 'not' | '!' | '~' | '¬'
power_expression ::= power_base_expression [('^' unary_expression) | '²' | '³']
power_base_expression ::= parenthesized_intrinsic_expression | series_expression | extension_call_expression | intrinsic_call_expression |
                          clamp_expression | variadic_expression | type_of_expression | failure_of_expression | fail_expression | postfix_expression
type_of_expression ::= 'type' 'of' unary_expression
failure_of_expression ::= 'failure' ['details'] 'of' unary_expression
fail_expression ::= 'fail' (condition_first_choice | unary_expression) ['with' unary_expression]
signature_check ::= MESSAGE_NAME ['(' [signature_label (',' signature_label)*] ')']
signature_label ::= LOWER_NAME | '_'

unary_intrinsic_expression ::= unary_intrinsic unary_expression
parenthesized_intrinsic_expression ::= unary_intrinsic '(' expression ')'
unary_intrinsic ::= 'abs' | 'ln' | 'exp' | 'sqrt' | '√' | 'cbrt' | '∛' |
                    'chance' | 'floor' | 'ceil' | 'truncate' |
                    'round' 'half' ('even' | 'up' | 'down') |
                    'rad' | 'deg' | 'sin' | 'cos' | 'tan' | 'asin' |
                    'acos' | 'atan' | 'wrap' 'degree'
intrinsic_call_expression ::= intrinsic_name '(' [expression (',' expression)*] ')'
intrinsic_name ::= 'atan2' | 'hypot' | 'distance' | 'distance' 'squared' | 'length' 'squared' | 'normalize' | 'dot' | 'cross' | 'angle' 'between'
clamp_expression ::= 'clamp' unary_expression 'between' expression 'and' expression
variadic_expression ::= ('min' | 'max') 'of' expression ('and' expression)*

postfix_expression ::= primary_expression postfix_suffix*
postfix_suffix ::= '.' field_name | '[' collection_selector structured_selector* ']'
primary_expression ::= nullary_predicate_expression | literal | CONSTANT_REFERENCE | call_expression | uppercase_call_expression |
                       type_constructor_expression | VARIABLE_NAME |
                       '(' expression ')' | bracket_literal | generated_list_expression | combined_source_expression |
                       range_expression | random_expression | seeded_random_expression | dice_expression | send_expression | cancel_expression |
                       store_expression
store_expression ::= HANDLE_TYPE ['(' expression [',' expression] ')']
nullary_predicate_expression ::= 'is' [not_operator] LOWER_NAME
call_expression ::= LOWER_NAME parenthesized_arguments
uppercase_call_expression ::= MESSAGE_NAME parenthesized_arguments
type_constructor_expression ::= (built_in_type_tag | custom_type_tag) parenthesized_arguments | type_value_expression
type_value_expression ::= ':Type' '(' (type_reference | HANDLE_TYPE) ')'
parenthesized_arguments ::= '(' [argument (',' argument)*] ')'
argument ::= [argument_label ':'] expression
argument_label ::= LOWER_NAME | label_word
field_name ::= LOWER_NAME | label_word
label_word ::= 'to' | 'nothing' | 'pi' | 'e' | 'tau' | 'infinity' | 'abs' | 'ln' | 'exp' | 'sqrt' | 'cbrt' | 'chance' | 'floor' | 'ceil' |
               'truncate' | 'rad' | 'deg' | 'wrap' | 'round' | 'sin' | 'cos' | 'tan' | 'asin' | 'acos' | 'atan' | 'atan2' | 'hypot' |
               'distance' | 'squared' | 'length' | 'normalize' | 'dot' | 'cross' | 'angle'

literal ::= NUMBER | PERCENTAGE | UNIT_NUMBER | TEXT_LITERAL | TAG_LITERAL | 'true' | 'false' | 'nothing' | math_constant
scalar_literal ::= literal | ('-' | '−') (NUMBER | PERCENTAGE | UNIT_NUMBER | math_constant)
math_constant ::= 'infinity' | '∞' | 'pi' | 'π' | '∏' | 'e' | 'ℇ' | 'tau' | 'τ'
bracket_literal ::= list_literal | map_literal
list_literal ::= '[' [expression (',' expression)*] ']'
map_literal ::= '[' ':' ']' | '[' map_entry (',' map_entry)* ']'
map_entry ::= LOWER_NAME ':' [expression]
generated_list_expression ::= ':List' '[' ':select' VARIABLE_NAME (range_source | 'in' expression) ['where' expression] projection_arrow expression ']'
range_expression ::= range_source
range_source ::= 'from' expression 'to' expression ['step' expression]
random_expression ::= 'random' ['from'] additive_expression 'to' additive_expression
seeded_random_expression ::= 'random' 'with' expression expression
dice_expression ::= 'roll' 'dice' POSITIVE_INTEGER 'd' POSITIVE_INTEGER
series_expression ::= 'series' ('fibonacci' | 'factorial')

extension_reference ::= ':' LOWER_NAME ('.' LOWER_NAME)+
extension_call_expression ::= extension_reference (parenthesized_arguments postfix_suffix* |
                              ['of' expression ('and' expression)* |
                              argument_label ':' expression (argument_label ':' expression)* |
                              unary_expression])

combined_source_expression ::= '[' combined_selector structured_selector* ']'
combined_selector ::= (':cartesian' | ':lockstep' | ':zip' | ':union' | ':intersect' | ':difference') expression (',' expression)*
collection_selector ::= structured_selector | expression
structured_selector ::= quantified_selector | pattern_selector | take_selector | drop_selector |
                        term_selector | count_selector | choose_selector | draw_selector |
                        shuffle_selector | reverse_selector | edge_selector | filter_selector |
                        sum_selector | average_selector | extrema_selector | projection_selector |
                        map_selector | contains_selector | distinct_selector | group_selector |
                        sort_selector | order_selector | fold_selector | reduce_selector | split_selector | foreach_selector | combined_selector | arg_extrema_selector |
                        ':keys' | ':values' | ':entries' | ':bytes' | ':entryBytes'
quantified_selector ::= (':any' | ':all') binding_names 'where' expression
pattern_selector ::= ':has' (object_pattern | dice_pattern)
take_selector ::= ':take' (slice | dice_pattern)
drop_selector ::= ':drop' slice
term_selector ::= ':term' expression
count_selector ::= ':count' [binding_names 'where' expression]
choose_selector ::= ':choose' POSITIVE_INTEGER ['at' 'random'] [binding_names 'where' expression] ['weighted' 'by' binding_names projection_arrow expression]
draw_selector ::= ':draw' POSITIVE_INTEGER
shuffle_selector ::= ':shuffle'
reverse_selector ::= ':reverse'
edge_selector ::= (':first' | ':last' | ':single') [binding_names 'where' expression]
filter_selector ::= ':filter' binding_names 'where' expression
sum_selector ::= ':sum' [binding_names projection_arrow expression]
average_selector ::= ':average' [binding_names projection_arrow expression]
extrema_selector ::= (':min' | ':max' | ':highest' | ':lowest') binding_names projection_arrow expression
arg_extrema_selector ::= (':argmax' | ':argmin') [binding_names projection_arrow expression]
projection_selector ::= ':select' binding_names projection_arrow expression
map_selector ::= ':map' binding_names 'by' expression [projection_arrow expression]
contains_selector ::= ':contains' ['all' | 'any'] expression
distinct_selector ::= ':distinct' ['by' binding_names projection_arrow expression]
group_selector ::= ':group' 'by' binding_names projection_arrow expression
sort_selector ::= ':sort' sort_direction
order_selector ::= ':order' 'by' binding_names projection_arrow expression sort_direction
fold_selector ::= ':fold' VARIABLE_NAME 'be' expression ',' binding_names projection_arrow expression
reduce_selector ::= ':reduce' VARIABLE_NAME ',' binding_names projection_arrow expression
split_selector ::= ':split' 'on' ('whitespace' | expression)
foreach_selector ::= ':foreach' binding_names projection_arrow expression
projection_arrow ::= '=>' | '↦'
sort_direction ::= 'ascending' | 'descending'
slice ::= ('first' | 'last' | 'highest' | 'lowest') POSITIVE_INTEGER

dice_pattern ::= 'pair' ['of' unary_expression] |
                 dice_count_word 'of' ('a' 'kind' | unary_expression) |
                 'full' 'house' | 'straight'
dice_count_word ::= 'three' | 'four' | 'five' | 'six' | 'seven'
object_pattern ::= '[' ']' | nested_pattern
nested_pattern ::= '[' object_entry (',' object_entry)* ']'
object_entry ::= LOWER_NAME ':' (nested_pattern | expression)

type_reference ::= built_in_type_tag | custom_type_tag
built_in_type_tag ::= ':Boolean' | ':Number' | ':Percentage' |
                      ':Quantity' '(' unit_name ')' | ':Vector' | ':Point' |
                      ':Series' | ':Range' | ':Message' | ':Handler' | ':HandlerSet' | ':Tag' |
                      ':Text' | ':List' | ':Map' | ':Dice' | ':Bytes' | ':Nothing'
custom_type_tag ::= TYPE_TAG
handle_union ::= HANDLE_TYPE ('|' HANDLE_TYPE)*
unit_name ::= 'none' | 'meter' | 'second' | 'degree' | 'degree/s' | UNIT_SYMBOL
numeric_check ::= 'numeric' | 'integer' | 'fractional'
```

After the colon of an `object_entry`, `[` followed by `LOWER_NAME` and `:` always
begins a `nested_pattern`, never an expression; see
[Dice Patterns and Object Matching](#dice-patterns-and-object-matching).

An uppercase call is resolved contextually because messages and handler values
share the same leading syntax. An empty argument list, or a list containing only
unlabeled parameter declarations (`name` or `_ name`), creates a handler value.
A list containing a labeled argument (`name: expression`) creates a message
value. A bare uppercase name in `emit` or `publish` is a zero-argument message.

A unary intrinsic whose operand starts with `(` as the next token after the
intrinsic word always forms `parenthesized_intrinsic_expression`, never
`unary_intrinsic_expression` with a parenthesized primary; see
[Prefix Intrinsics and Selectors](#prefix-intrinsics-and-selectors).

Adjacent `NUMBER VARIABLE_NAME` tokens without whitespace are also accepted as
implicit multiplication. This applies only to numeric literals followed by an
identifier or math constant; ordinary expressions require an explicit
multiplication operator.

`transaction` is a keyword. `handle` begins a declaration only at the top level,
and the verb words `set`, `add`, `append`, `subtract`, `scale`, `raise`, `lower`
and `remove` begin a `verb_statement` only at the start of a statement when an
operand follows on the same line; elsewhere they remain ordinary names. The same holds for `return`, [`fail`](#fail) and [`try`](#try)
with the conditions given there.


## Inline assembly

> **Since: 0.4.0**

Inline `asm { ... }` blocks expose explicit instructions inside ordinary GES
source. The normative syntax, binding and safety rules and operand forms are
defined in [Inline assembly](InlineAssembly.md).
Only standalone handler statements, `let` initializers, complete callable bodies
and computed-field bodies accept this form. Ordinary expressions do not.

## Compact selector chains and extension names

> **Since: 0.4.0** — compact selector syntax

A selector bracket may contain multiple colon-prefixed steps. For example,
`items[:filter x where x > 0 :select x => x * 2]` is equivalent to
`items[:filter x where x > 0][:select x => x * 2]`. Each step has its own
ordinary binding scope. Types and qualified extensions inside expressions are
not selector delimiters. `[:]` remains the empty Map literal.

An extension's qualified name `:namespace.name` must be contiguous. Whitespace,
comments and line breaks cannot occur between the colon, the segments of the
namespace, the dots and the function name. Whitespace may precede an argument
list, as in `:board.cards (zone: #draw)`.

> **Since: Unreleased** — namespaces spelled like selector words

A selector word that a dot and a segment follow without a gap is an extension
namespace, in brackets as elsewhere: `items[:count.words(text)]` reads
`items` at the index the extension gives, and `[:zip.f(1)]` is a List of one
element. `items[:count]` stays the selector.

## Combined collection sources and component bindings

> **Since: 0.4.0**

`[:cartesian A, B, C]` and `A[:cartesian B, C]` enumerate flat component
Lists, with the last source advancing fastest. `:lockstep` (alias `:zip`)
advances all sources together and stops at the shortest source. At least two
sources are required, counting a leading source. Cartesian and lockstep accept
normal iterable values under the existing `for`/iterator contract. Invalid
source types yield Nothing; Maps supply values in key order. The infix `A zip B` retains its existing `left`/`right`
Map elements. List multiplication `A * B` produces two-component Lists;
ordinary left associativity makes `A * B * C` produce `[[a, b], c]` elements.
Selectors are not automatically rewritten to the binary Cartesian instruction.

`:union`, `:intersect` and `:difference` accept the same source forms and apply
the existing infix operand rules left to right, including duplicate counts,
Map keys, Dice ordering and scalar-right subtraction. A standalone result
retains its operator result kind; a following selector iterates that value.
Selector source-type restrictions still apply to the combined result: direct
projected `:distinct` and `:order` require List, while `:group` accepts List
or Map. A preceding filter/select produces List and changes that boundary.
Direct `:take`, `:drop` and multi-value `:draw` preserve Dice results and
reject Map results, just as when the combined result is stored in a binding
before applying the selector. Single-value `:draw 1` retains `:first` semantics.
For Dice minus a scalar, only unitless integer faces in `1..2147483647` are
valid, matching infix subtraction; invalid faces return Nothing. A List
operand changes a valid Dice/List combination to List, whose ordinary scalar
subtraction rules then apply.
All source expressions evaluate once from left to right before the combined
operation validates them, including when an earlier source is Nothing or empty.
Invalid source combinations return Nothing; they do not suppress effects in
later source expressions. Ordinary faults and execution limits still stop
execution. Short-circuiting inside each source expression is unchanged.
Iterator creation validates the evaluated sources and releases any partially
created child iterators on failure; no preliminary validation iterators are needed.

Multiple binding names in loops and selectors bind List positions or Map values
in ascending key order. Missing components bind Nothing; extra components are
ignored. A scalar supplies the first component and Nothing for the rest.
One binding always receives the complete element. Filtering preserves the
complete element, including unbound components; selecting replaces it.
`:entries` retains its public `key`/`value` Map elements while allowing direct
component transfer to multiple bindings without intermediate entry Maps.
Implicit `:sum` and `:average` consume the complete element, equivalent to an
explicit identity projection, including after filters with multiple bindings.

`[:foreach item => expression]` evaluates the expression for each element and
returns Nothing, including for empty input. It accepts component bindings and
follows the same short-circuit and effect ordering as other terminal selectors.
