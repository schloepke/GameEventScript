<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Syntax module

> **Since: 0.5.0**

This document owns the structure of the Syntax module that both ports share:
its dependencies, the lossless token stream, the syntax tree with error nodes,
name roles, fragment parsing, the validation of one source and of all
sources together, and the split of document reading and of schemas between Syntax and
Runtime. The grammar itself is owned by [Language](Language.md); diagnostic
codes, recovery points and diagnostic positions by
[Diagnostics](Diagnostics.md); documents by [Documents](Documents.md);
highlighting by [Syntax highlighting](SyntaxHighlighting.md).

The lexer, parser, trees, binder, import resolver, validators and document reader are internal to the
module. Their public results are the diagnostics of a [validation](PublicApi.md#validation), document errors
and the highlighter's spans; the rules
below make those results equal across ports.

## Dependencies

Syntax depends on no other GES module and no third-party package. Runtime
builds on it for the Quantity unit table, the text, number-text and name
rules, the explicit form parameters and the document reader; the Compiler generates a Program from its
validation. In Swift, Syntax, Runtime and Compiler import only each other and
the platform's C library, never Foundation.

## Tokens

The lexer turns source text into tokens that end with one end-of-file token.
Each token carries its kind, its spelling and three offsets: `FullStart`,
`Start` and `End`. `[FullStart, Start)` is its leading trivia, `[Start, End)`
its own spelling. Trivia holds inline whitespace, `//` comments, a leading
BOM and the line breaks inside parentheses and square brackets; other line
breaks are tokens, because they separate statements. The lexer tracks the open
`(`, `[` and `{`: a line break is trivia while the innermost open one is `(` or
`[`. A closer also ends the unclosed groups opened after its partner, but never
one outside the innermost open `{`. The tokens of a
source therefore cover it without gaps and reproduce it exactly, for valid and
malformed source alike: text the lexer cannot read becomes an illegal token.

> **Since: 0.5.0** — names in backticks

A name in backticks ([Language](Language.md#lexical-rules)) is one identifier
token whose spelling includes both backticks and whose value is the name
between them. Content that is no name becomes one illegal token from the
opening through the closing backtick; a backtick without a closing backtick on
its line is an illegal token of that backtick alone. The parser compares
contextual words such as `from`, `where` or `strict` with identifiers whose
spelling is their value, so a name in backticks never matches one.

> **Since: 0.7.0** — handle types

`@` directly followed by an ASCII uppercase letter starts one handle-type token over
the name, joined like a type name, and a directly following `~`, as in `@Unit~`.
A directly following `(:Name)` of a type name joins the token before the `~`, as in
`@Unit(:UnitDisplay)~` (**Since: 0.7.0** — projections); with whitespace or
anything else inside the parentheses the token ends before `(`.
`@` before anything else keeps its existing meaning.

Offsets are indices of the port's string storage; lines and columns are
one-based and columns count Unicode scalars. Numeric token values are read by
the binder, not the lexer.

## Syntax tree

The parser builds one tree per source. Each node has a kind and covers a
contiguous token range; its children are ordered and lie inside it, and the
root covers every token. A node's own tokens are those no child covers. Node
kinds follow the grammar's declarations, statements and expressions: every
expression, down to each operand, literal and argument, is a node of its own with its operands as
children. An expression node also keeps its nesting depth, its diagnostic
range and, for literals, their shape. What it means is not in the node: the [binder](#semantic-tree-and-program-validation) builds the semantic tree by
reading each node's tokens, with their roles, in parser order.

A tree exists for every source. A declaration or statement that fails to parse
becomes one error node from its start through the recovery point that
[Diagnostics](Diagnostics.md#compiler-diagnostic-collection) defines; the
parser then continues with the next declaration or statement. Exceeding a
source nesting limit turns the innermost open statement and the rest of the
source into one error node and ends parsing. The tree carries the source's
syntax diagnostics in source order.

> **Since: 0.7.0** — internal stores and transactions

A `handle` declaration of an [internal store](Language.md#internal-stores) is a
`HandleDefinition` node; `handle` starts one only when a handle-type token follows it,
otherwise the word keeps its existing meanings. A `transaction` block is a
`TransactionBlock` node holding one `Block`, whether it stands as a statement or as the
value of a `let`. Each [verb](Language.md#transactions) is a `VerbStatement` node: a verb
word (`set`, `add`, `subtract`, `scale`, `raise`, `lower`, `append`, `remove`) starts one
only when the next token on the same line can begin an operand, so a variable named like a
verb still starts an expression statement.

> **Since: 0.7.0** — subscriptions

`subscribe` and `unsubscribe` followed on the same line by a token that can begin an operand form a
`SubscribeExpression` node, as a statement and inside an expression; otherwise both words keep their existing
meanings. Placing one in a transaction block or a change request handler is checked on the tree
([Language](Language.md#subscriptions)).

> **Since: 0.7.0** — change requests

`on changeRequest(...) for @Type { ... }` is a `ChangeRequestHandler` node. Inside its body,
`accept` and `reject` at the start of a statement are a `DecisionStatement` node, `reject`
with an optional tag; elsewhere both words keep their existing meanings. `refuse` at the start of a
statement there, followed on the same line by a token that can begin an operand, is a
`RefusalStatement` node: the entry expression, an optional `at` place of field names (role
`Member`) each with an optional bracketed index expression, joined by `.`, and an optional `with`
tag; otherwise `refuse` keeps its meaning as a name.

> **Since: Unreleased** — function blocks

The body of a `FunctionDefinition` or `PredicateDefinition` is an expression, or an `AssemblyBlock`, behind `be`, or a `Block` node.
`return` at the start of a statement, in every body, is a `ReturnStatement` node with an optional expression that starts on the
same line; elsewhere the word keeps its meaning as a name.

> **Since: Unreleased** — exported functions

`export` directly before `function` at the top level, line breaks between them aside, starts a `FunctionDefinition` node, whose first token is then
`export` in the contextual keyword role; elsewhere the word is a name. Validation applies the rules of a handler's effects to its body, and reports
`return` and `fail` in one of its transaction blocks (`validate.forbiddenInTransaction`).

> **Since: Unreleased** — imports

An [import](Language.md#imports) is an `ImportDeclaration` node without children. The tokens `import`, `inbound`, `outbound`, `partial`, `leading`, `by`, `name` and
`from` have the contextual keyword role in it, and the labels in the parentheses of `leading` the role of parameters. `import` begins one at the start of a
source or behind the `module` declaration and other imports; behind another declaration it does so at the top level only, and the node is an error node.
Since a line ends an import, a broken one is one error node up to the end of its line or the next `import`, and an open parenthesis or bracket does not reach past an
`import` that starts a line. The module reads the names of an import from the tree, and the same form without `import` from a text of the host or an
entry of a [set of imports](Schemas.md#sets-of-imports), whose places it counts in the schema source.

> **Since: Unreleased** — failures

[`fail`](Language.md#fail) with its operand is a `FailStatement` node at the start of a statement and a `FailExpression` node inside an
expression, each with the tag and optionally the details as children. The parser recognizes the word before a Tag, a name or a constant
in every body, and before `(` and `when` inside a function or predicate, so that a `fail` in a handler is reported by validation.
[`try`](Language.md#try) at the start of a statement is a `TryStatement` node: a `LetStatement` or the tested expression, then the `Block`. A
`transaction` block or a send as the tested part keeps its own node. `x is failure` is an ordinary type operation, and `failure of x` and `failure details of x` are
`UnaryExpression` nodes. `fail`, `try`, `failure` and `details` have the contextual keyword role there and are names elsewhere.

## Roles

The parser records a role for each token whose meaning depends on its
position: bindings by their binding construct (let, condition, loop, selector,
weight, fold accumulator, generated collection, deferred-send entry `as`
(**Since: 0.7.0**), reason and details of `try` (**Since: Unreleased**)), parameters and fields with or
without label, called and declared callables, predicate tests, argument
labels, members, map keys, message names, inline-assembly declarations,
opcodes and labels, and identifiers that the grammar reads as contextual
keywords such as `between` or `first`, including `handle`, `type` before `of`, the verb words and their
connecting words such as `from` or `least` (**Since: 0.7.0**). Other tokens have no role. Validation
and highlighting read roles instead of reinterpreting the tokens.

An expression node additionally records the token range its diagnostics point
at, which may differ from its own range: a parenthesized expression points at
its content, a member access at its target.

## Fragments

A fragment parse accepts, besides declarations, statements at top level, as
editor and console input contains them. A top-level token that starts no
declaration starts a statement, which recovers like a statement inside a
block. Fragment parsing serves highlighting; compilation parses whole sources.

## Validation

`GesSyntaxValidator` checks the rules a single source decides on its own tree:
name spelling, repeated parameters, argument labels, record fields and
bindings, the forms of the system endpoints, removed type names,
shadowing, variable references without a visible binding, and the placement of
verbs and transaction blocks (`validate.verbOutsideTransaction` for a verb outside a
block, `validate.forbiddenInTransaction` for a send, `cancel` or nested block inside one;
**Since: 0.7.0**), and the use of a deferred send's `as` binding, which must be
the whole value of exactly one direct message argument (`validate.boundEntryArgument`;
**Since: 0.7.0**), and the form of a change request handler: its single untyped
parameter (`validate.invalidChangeRequestHandler`), the statements and expressions it may not
contain (`validate.forbiddenInChangeRequest`) and a decision on every path
(`validate.undecidedChangeRequest`; **Since: 0.7.0**), and the effects of functions, predicates and
records (`validate.functionEffect`), `return` in a handler (`validate.returnOutsideFunction`) and statements
behind a `return` or `fail` (`validate.unreachableStatement`), `fail` outside functions and predicates (`validate.failOutsideFunction`), a `transaction` or
send behind `try` (`validate.invalidTry`) and a predicate named `failure` (`validate.invalidPredicate`; **Since: Unreleased**). A send, `cancel`, verb or block in a function,
predicate or record reports only `validate.functionEffect`, once for the outermost. It also checks a tree with syntax errors: declarations and statements that parse have every rule, while
error nodes have none and [hide](Diagnostics.md#hidden-findings) what they may have caused. The rules
that need other sources, the imports or the host are those of the [program validation](#semantic-tree-and-program-validation).

The module also holds the types of the result: `GesDiagnostic` with its phase, severity, symbol kind and codes, and
`GesSourceLocation`. **Since: Unreleased.**

> **Since: 0.5.0** — unresolved variables

A bare name in an expression (the Variable role) refers only to a binding of
its own source: a parameter, a `let`, `if let`, loop, selector, weight, fold or
generated-collection binding, or an inline-assembly `let` export, each in the
scope [Language](Language.md#let) defines. Another source can declare none of
them, so a bare name without such a visible binding is
`validate.unresolvedVariable` at the name, whatever the other sources of the
program declare. The check leaves alone what another source, the host or the
assembly rules may resolve: `$constants`, called functions and predicates,
extension calls, types and record constructors, which the program validation checks, and
the operands inside inline assembly. A name in a record field expression
resolves against all fields of its record. The value of a selector pattern,
such as `:has [level: wanted]` or `:has pair of face`, is an ordinary expression. Top-level statements of a fragment
are not validated.

## Semantic tree and program validation

> **Since: Unreleased**

A validation finds every error and warning of a set of sources without generating code, so an editor that links only Syntax checks scripts as the Compiler
does. `GesScriptValidator` ([API](PublicApi.md#script-validator)) is its public form, and the program builder of the Compiler uses it. Its steps are:

1. parse each source and check its own rules,
2. resolve the [imports](Language.md#imports) of the host and of the sources against the schema set,
3. bind the semantic tree of each source from its syntax tree, which reads the tokens of each node in parser order; broken parts are skipped,
4. check the declarations, calls, types and constant values of all sources together, and judge their messages ([message checks](Language.md#message-checks)),
5. report everything in the one [order of the findings](Diagnostics.md#order-of-the-findings), without what broken parts may have caused
   ([hidden findings](Diagnostics.md#hidden-findings)).

The result keeps the semantic trees and the resolved imports, and the Compiler lowers these; it binds and checks nothing again. Two things are left to it, because they depend on
generated code: the [limits of a whole Program](BinaryFormat.md#numeric-limits) and the instructions of [inline assembly](InlineAssembly.md).

Syntax knows no value, no opcode and no number of the bytecode. The semantic tree has its own kinds for series and for the events of a store handler, which
lowering translates. Constant expressions are evaluated on a small type of literal values, which both the validation and the Compiler use, so a constant the
validation accepts is the one in the Program. It folds numbers, percentages, conversions and the forms of dates, times and durations, with the results
of the [Runtime](Semantics/Numbers.md); everything else is no constant.

## Schema sets

> **Since: Unreleased**

The Syntax module reads the declarations of [schema sources](Schemas.md#source-language) and links a
set of them: it checks their rules, resolves references, extensions, computed fields and networks,
computes the canonical forms and hashes and binds parameters into the flat layout of a bound schema.
All of that needs neither a value of GES nor the virtual machine and reports `GesSchemaException`
(Swift `GesSchemaError`). Reading goes on [behind a syntax error](Schemas.md#reading-on-after-a-syntax-error), and every rule is checked, without what [only follows](Schemas.md#hidden-errors)
from another error, so an editor that links only Syntax gets all errors of
its schema files from `GesSchemaSet.Validate`. Runtime builds on the linked set and keeps everything that touches bytes,
values or a registry: the wire format with its writer, reader, deltas and dump, the conversion of
Records and Messages, the document and message checks, the evaluation of computed fields and the
registry checks. What Runtime derives from a declaration once, such as the value of a record default,
it keeps on the declaration in a place that is filled atomically on first use, since hosts on other
threads share a set.

## Documents

The Syntax module also reads [GES documents](Documents.md). Its reader
recognizes the schema header, entries, separators, comments and every data
literal, reports the first reading error with its code and position, or [all of them](Documents.md#all-errors) (*Since: Unreleased*), and
builds a value tree of scalars, containers and explicit forms. Runtime builds
the document value from that tree and constructs the explicit forms, which
reports construction errors and the Range materialization total. Where all errors are asked for, a part that cannot be read is an error node, and the
tree tells which containers could not be read whole. The
recognition of number text and the parameters of the explicit forms live in
Syntax and are shared with Runtime's `parse`. One number reader splits every
number text of GES once, in source, documents, `parse`, casts and
[schemas](Schemas.md#grammar), and converts it either to an exact Int64 or
binary64 value or, for schemas, to an exact decimal.

> **Since: 0.7.0** — stores

The reader also reads [store files](Documents.md#store-files) into their header
type, imports, module blocks and entries, and reads state documents in a mode that
accepts [references](Documents.md#references) and pinned handles as reference nodes.
Runtime's store reading resolves
the imports through the host's files, the ids and references and the schema check, and
builds the values; no step that needs other files lives in Syntax.

> **Since: 0.7.0** — blocks

In the mode that reads bare names, the reader also reads [blocks](Documents.md#blocks)
into neutral block nodes: the head word and its offset, the optional positional value,
the labelled values with their offsets, and the optional body as a List with the offset
of its `{`, together with the error reading reported for the block's text before blocks
were read. A block node is no value; only Runtime's [schema check](Schemas.md#block-documents)
gives it one, as the record it spells, or reports that pending error. Each read lists
the offsets of the head words it read, which highlighting categorizes.

## Verification

`scripts/test-syntax-roundtrip.py` requires that each port's tokens reproduce
every corpus source and that both ports produce equal token streams. With
`--trees` it also requires equal trees, error nodes, roles and diagnostic
ranges, equal fragment trees and equal highlighting for every source in both
ports, including sources at the nesting limits, and equal document
highlighting and diagnostics for the texts of the document suite. With
`--nesting` it compiles every expression form in every place of an expression
around the [nesting limits](Language.md#source-nesting-limits).
`scripts/verify-swift-portable-imports.py` rejects other imports and remote
package dependencies in those three Swift packages; its controls are
`scripts/test-swift-portable-imports.py`.
