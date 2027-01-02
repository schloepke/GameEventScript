<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Syntax highlighting

> **Since: 0.2.0**

This document owns the optional presentation API of the Syntax module.
Highlighting classifies source text for display and reports the diagnostics a
single source can know, or all of a [validation](#findings-of-a-validation). It never
executes source. Runtime, Compiler and native Bridges do not depend on it.

> **Since: 0.5.0** — tree-based highlighting, span diagnostics

## Input and result

A reusable highlighter selects GES, GESA, GES documents (`.gesd`) or GES schemas (`.gess`).
`Highlight`/`highlight` processes a whole document; there is no line API and no continuation state. An empty
document is valid. Input is never normalized or expanded. CR, LF and CRLF are
line breaks; U+0085, U+2028, U+2029, vertical tab and form feed are content.

A complete result supplies ordered, nonoverlapping, positive-length spans
covering all input, including whitespace and line breaks. Empty input has no
spans. `Start`/`start` and `Length`/`length` count UTF-16 code units of the
supplied document; they are directly usable as .NET string offsets and
`NSRange`. Adjacent ranges with the same category and the same diagnostics form
one span. No colors or UI objects occur in spans.

The result also lists the document's diagnostics in source order, each with its
severity (*Since: Unreleased*), its stable code, a message whose wording is not stable, and a UTF-16 range; a range
of length zero marks a position. Each span lists the diagnostics whose range
overlaps it. A diagnostic of length zero overlaps the span at its position, or
the last span when it lies at the end of the document.

## GES

GES is categorized from the lossless syntax tree: each token's kind, the role
the parser recorded for it, and for a few constructs the node that owns it.
Leading trivia contributes Plain whitespace, a leading BOM as Plain and `//`
comments as Comment.

> **Since: 0.5.0** — names in backticks and keyword-like field names

A name in backticks is one token, backticks included, and is categorized like
any other name, usually as Identifier; invalid backtick content is an illegal
token and Plain. A keyword-like word that names a record field in a
declaration or after `.` has the field or member role and is Identifier, as it
is as an argument label.

> **Since: 0.7.0** — transactions and deferred sends

`transaction` is a keyword everywhere. A transaction verb, `handle`, `type` before `of`
([type values](Language.md#type-values)) and the
words of a [deferred send](Language.md#deferred-sends) are contextual: they are
Keyword where the parser reads them as such, a verb only where it starts a
statement, and Identifier where they name a variable, parameter or field, as in
`on Go(set)`.

> **Since: Unreleased** — imports

In an [import](Language.md#imports), `import`, `inbound`, `outbound`, `partial`, `leading`, `by name` and `from` are Keyword, a module path is one Module and an extension
namespace with its `:` Builtin, as in `import :navigation.core from engine.map`; message names, types, handle types and the labels of `leading` keep their
categories. Elsewhere these words but `by` and `from` are Identifier.

Input is parsed as a fragment: besides declarations, it may hold statements
outside a handler, as editor and console input does, and those are categorized
as statements. Parsing recovers after each failed declaration or statement, so
the rest of the document keeps its categories; the tokens of a failed one keep
their token-kind category.

Diagnostics are those the Compiler reports for the document as one source: its
syntax errors or, when there are none, the violated rules that need only this
source, such as name spelling, repeated parameters, fields or bindings, and
shadowing (`specs/Diagnostics.md`). Rules that need other sources, stores or
a host are not reported. All of these are errors.

### Findings of a validation

> **Since: Unreleased**

`Highlight(validation, sourceName)`, Swift `highlight(_:sourceName:)`, highlights one source of a [validation](PublicApi.md#validation) as the text
it was given with. The categories are those of the same text highlighted alone. The diagnostics are all errors and warnings that the validation
located in that source, with the severity, the code and the text they have there, in the [order of the findings](Diagnostics.md#order-of-the-findings). A
finding at a place without an extent has length zero. Findings at other sources, at the lists `open` and `imports` of the host and in schemas belong to
no script and are left to the caller.

The same method takes a [validation of schemas](Schemas.md#source-errors), a `GesSchemaValidation`, and highlights one of its `.gess` sources, those of a base set
included, with all its errors: besides the syntax errors those of rules, also of rules across sources. Errors in what [sets of imports](Schemas.md#check-of-sets-of-imports) name are
none of a validation and are left to the caller.

A source added without a name has the name that its diagnostics show. Of several sources with one name the first is highlighted, with its own findings
alone; give each source a name of its own. A name that the validation does not have is an
argument error, and only a highlighter of GES takes a validation of scripts and only one of schemas that of schemas (C# `InvalidOperationException`; Swift `GesApiError.invalidArgument` for
each).

## GESA

GESA is categorized line by line. A dumper string may contain line breaks and
then continues its line. A `.segment source` line opens embedded GES that ends
before the first line, outside a GES token, that starts with `.region-end` or
`.segment`; a `.source-line` annotation holds one GES line after its `|`. Both
are categorized as GES without diagnostics. `.region` and `.region-end` lines
are Comment. GESA has no diagnostics.

## GES documents

> **Since: 0.5.0** — GES document highlighting

A GES document ([Documents](Documents.md)) is categorized token by token, so
text after an error keeps its categories. Whitespace, line breaks and a leading
BOM are Plain and `//` comments are Comment. The `:Schema` of a header is
Keyword; every other `:Name` of a typed form is Type. A word or quoted Text
followed by `:` on its line is a key or label: a word is Identifier, quoted
Text stays String. The first word inside `:Message(` or `:Handler(` that starts
with an uppercase letter is Message;
the parameter names of a handler are Identifier, and `with` after a message's
arguments is Keyword. `fibonacci` and `factorial` as the first argument of
`:Series(` or after its label `kind` are Builtin. `true`, `false` and `nothing` are Keyword; `#name` is
Tag; quoted Text, also when unterminated, is String. An unquoted token that
starts with a digit, or with a sign or `.` before a digit, and `Infinity` and
`NaN` are Number, also with an unknown unit. Brackets, parentheses, commas and
colons are Symbol. Other words, such as unquoted Text, are Plain.

In a handle, such as `@Drone:7~120/arm`, the `@Type` is Type and the `:`, `~`
and `/` that follow it are Symbol; a quoted id, part or ref is String, a ref
`#name` is Tag, an integer id or part and a version are Number, and other bare
ids and parts are Plain. When the text after `@Type` is no well-formed handle,
only `@Type` is categorized as a handle and the rest as other tokens. *Since:
0.7.0 — handles.*

A document whose first item is a `:Store` header is highlighted as a [store](Documents.md#stores) file;
every other document as a state document a store may import, so references are allowed in both. In a store
file, `:Store` is Keyword and the `@Type` of its header Type; `import`
and `module` that start an item, and `import` before an entry's path, are Keyword, and a module name is
Identifier with its `.` as Symbol. A key is Identifier also when it starts with a digit, an uppercase letter or
contains `-`. A reference such as `@hull.light~` is Identifier with its `@`, its `.` and `~` as Symbol; braces are
Symbol. The diagnostics hold the reading errors of the file alone, never errors that need other files or the
store; a reference in a document that is read on its own as a `GesDocument` is no highlighting error. *Since: 0.7.0 — stores.*

A document with a schema header and a store file are read with bare names and
[blocks](Documents.md#blocks), so neither is a highlighting error there. The head word
of each block that reading reads is Tag; positional bare words
stay Plain like other bare words, and labels are Identifier. Braces are Symbol in every
document, and a `}` ends an unquoted value token and a handle. Without a header, a block keeps the
reading error of its text, such as `document.unquotedText` at its head word, which
stays Plain. *Since: 0.7.0 — blocks.*

The diagnostics hold [all reading errors](Documents.md#all-errors) of the document (*Since: Unreleased*), each with the code and
position [Documents](Documents.md#errors) defines. The range covers the token
of `document.unquotedText`, `document.unknownUnit`, `document.ambiguousUnit` and a token's
`document.invalidLiteral`, and the `:Name` of an error at a form; otherwise it
covers the scalar at the position, or has length zero at a line break or the
end of the document. Errors of the construction that follows a complete read,
such as `:Range(1)` constructing nothing or the Range materialization total,
are reported only by reading the document (`GesDocument`).

## GES schemas

> **Since: 0.5.0** — GES schema highlighting

A GES schema source ([Schemas](Schemas.md)) is categorized token by token from left to right, so text after an error
keeps its categories. Whitespace, line breaks, a leading BOM and every character that starts no token below, such as
`{`, `:`, `|` and `,`, are Plain; `//` to the end of the line is Comment. `:` before an ASCII uppercase letter starts a
Type that runs over letters and digits and over each `_` followed by an uppercase letter, as in `:Unit_Weapon`. `#` or
`$` before an ASCII letter starts a Tag or Constant over letters and digits. A digit, or `-` before a digit, starts a
Number that runs up to whitespace, a line break, `,`, a parenthesis, a brace, `|`, `#` or `//`, so `1cm` and `0.1°` are
one Number. A word of ASCII letters and digits is Keyword when it is one of `schema`, `message`, `messages`, `constant`,
`parameter`, `as`, `be`, `between`, `and`, `wrapping`, `step`, `delta`, `within`, `integer`, `optional`, `key`, `max`, `exactly`,
`depth`, `tags`, `wire`, `model`, `let`, `default`, `true`, `false`, `abstract`, `shared`, `with`, `all`, `without`, `computed`,
`by`, `when`, `otherwise`, `or`, `not`, `of`, `min`, `clamp`, `abs`, `has`, `handle`, `attached`, `keyed`, `versioned`, `owns`, `projection` and `sending`, or `state` directly after `sending`, `to` directly after `attached`, `id` or `part` directly after `with`, or `revision` or `hash` directly after `by`, `block` directly before `word`, `value` or `body`, and those three directly after `block`, `on` directly before `remove`, `remove` directly after `on`, or `keep`, `cascade` or `restrict` directly after `on remove`, `leases` directly before a handle type such as `@Unit`, or `idle` or `grace` where the last word before it other than these two is such a `leases`, `untrimmed` where no `:` follows, `trim` directly before `text`, `text` directly after `trim` or `from` directly after `trim text`; otherwise a word that starts with an
uppercase letter, joined like a Type, is Message, and any other word is Identifier. `@` before an uppercase letter
starts a Type joined the same way, including a directly following `(:Name)` and `~`, as in `@Unit(:UnitDisplay)~`. `@` directly after `.` and before a lowercase letter starts a Builtin over
letters and digits, as in `self.@root`. *Since: 0.7.0 — handles, meta members, projections, `sending state`, `exactly`, handle clauses, lease clauses, `shared`, block markers, `untrimmed` and `trim text from`.*
A `"` or `'` starts a String that ends after the same quote, where a doubled quote stays inside, or else at the end of
its line, as in `default "17:00"`. *Since: 0.7.0 — text defaults.*

`open` and `extend` are Keyword directly before `schema`. *Since: Unreleased.*

`module` is Keyword where it is the first token after a BOM, whitespace, line breaks and comments and spaces and a lowercase letter
follow it on its line; the dotted path of lowercase names from that letter is one Module, as in
[`module engine.damage`](Schemas.md#schema-modules). Everywhere else it is Identifier. *Since: Unreleased.*

An [extension block](Schemas.md#extensions) has words of its own. `extension` is Keyword before spaces and a `:` that directly starts a
dotted path of lowercase names, unless another `:` follows that path; the path with its first `:` is Builtin, as in a
script. From there to the next `}`, `function` and `predicate` are Keyword before spaces, a lowercase name and `(`; that name is
Function; and a word before `:` is Identifier, also where it is a keyword elsewhere, as in `key: :Text`. *Since: Unreleased.*

A [set of imports](Schemas.md#sets-of-imports) has the words of imports. `imports` is Keyword before spaces and an uppercase letter. In the
braces that follow, `open` is Keyword at the start of an entry before spaces and a letter, `:` or `@`; `inbound` and `outbound` before an uppercase
letter, `:` or `@`; `from`, `partial`, `leading` and `by` where no entry starts, and `name` behind such a `by` and spaces. The words in the parentheses of `leading` are Identifier. Any
other lowercase word starts a dotted path that is one Module, and with a `:` before it one Builtin. *Since: Unreleased.*

The diagnostics hold every syntax error of the source, with the code, order and range [Schemas](Schemas.md#source-errors) defines: the token
at the error, or length zero where none begins (*Since: Unreleased*; before, the first error over one scalar). Errors of rules are shown only for a [validation](#findings-of-a-validation). Binding and generation errors need parameters or roots and are not reported.

## Categories

Categories are Plain, Keyword, Builtin, Identifier, Message, Type, Tag,
Constant, Number, String, Comment, Symbol, Function, Module, Label and Register.

| Category | GES | GESA | GES documents | GES schemas |
| --- | --- | --- | --- | --- |
| Plain | whitespace, line breaks, a BOM, unrecognized text | whitespace, other words | whitespace, line breaks, a BOM, unquoted words | whitespace, line breaks, a BOM, punctuation |
| Keyword | keywords such as `transaction`, contextual keywords such as `between`, `from`, `first`, `resolved`, `handle`, the verbs `set`, `add`, `subtract`, `scale`, `raise`, `lower`, `append`, `remove` where they start a statement, the words of deferred sends such as `change`, `creation`, `removal`, `success`, `failure`, `conflict` and `result` after `emit on`, operators, `true`, `false`, `nothing` | directives, mnemonics, `unit`, `=` | `:Schema`, `true`, `false`, `nothing`, `with` | the schema keywords |
| Builtin | intrinsics, selectors, extension names such as `:namespace.name` and `:navigation.core.distance` as a whole, units of `:Quantity(...)`, inline-assembly opcodes, handle meta members such as `@id` after `.` | — | `fibonacci` and `factorial` of `:Series` | meta members such as `@root` after `.`, namespaces of `extension` blocks, `unit` as the unit of a type there and in `external` blocks |
| Identifier | variables, bindings, parameters, fields, members, argument labels, map keys | attribute names before `=` | keys, labels, handler parameters | other words starting in lowercase, such as field and parameter names |
| Message | message and handler names | — | message names of `:Message` and `:Handler` | other words starting in uppercase |
| Type | type names such as `:Number` and record types, handle types such as `@Target~` and `@Unit(:UnitDisplay)` | capitalized words that name no label | `:Name` of typed forms and the schema type, the `@Type` of a handle | `:Name`, `@Name` and `@Name~` |
| Tag | tags | segment names, units after `unit:` | tags | `#name` |
| Constant | `$constant` references | — | — | `$name` |
| Number | numeric literals with their whole unit spelling, such as `2m²`, `2m^2` and `4/s`, compact dice such as `2d6`, math constants | numbers, `#` immediates | numbers with units, `Infinity`, `NaN` | numbers with their unit spelling |
| String | strings, including an unterminated string to the end of the document | dumper strings | quoted Text and keys, also unterminated | text defaults, an unterminated one to the end of its line |
| Comment | `//` comments | comments, `@` addresses, region lines | `//` comments | `//` comments |
| Symbol | punctuation, `_` | punctuation | brackets, parentheses, commas, colons | — |
| Function | function and predicate names where declared, called or tested | — | — | names of declared functions and predicates |
| Module | the module name of a module declaration, module names in an import | — | — | the module name of a module declaration |
| Label | inline-assembly labels | label definitions and references, symbolic register names | — | — |
| Register | — | registers such as `r1` | — | — |

Classification does not prove that text is valid GES.

## Resource bounds and failure

Each call accepts at most a configurable positive UTF-16 length, default 262144.
A longer input returns `IsComplete == false` / `isComplete == false`, no spans
and no diagnostics; the caller displays unchanged plain text. C# rejects text
with an unpaired surrogate with `ArgumentException`; Swift strings cannot hold
one. Malformed source is never an API error. A GES document is read with the document
[limits](Documents.md#limits); over them its diagnostic is `document.limitExceeded` and its tokens are still
categorized. *Since: Unreleased —* the CLIs highlight with the larger limits of stores, which the API does not offer.

## ANSI presentation

The optional ANSI renderer accepts the unchanged source and its spans, preserving
every character. It supports a default category palette and an optional callback
returning a basic/bright foreground SGR code (30–37, 39, 90–97) or no color.
It validates range order, bounds and UTF-16 surrogate boundaries, coalesces adjacent
same-color spans and resets color after painted text. Invalid ranges or colors
are API errors. Terminal detection, `NO_COLOR`, redirection, tab expansion and
whether coloring is enabled belong to the embedding, not this library.

## Mapping and verification

- C#: `GameEventScript.Syntax` package and namespace, .NET Standard 2.1,
  no third-party or other GES library dependency.
- Swift: `GameEventScriptSyntax` SwiftPM product without Foundation, Runtime or
  Compiler dependency.

Both implementations expose `GesSyntaxHighlighter`, `GesSyntaxLanguage`,
`GesSyntaxKind`, `GesHighlightSpan`, `GesHighlightDiagnostic`,
`GesHighlightResult` and `GesAnsiRenderer`. Swift reports invalid API input
through `GesHighlightingError`, and through `GesApiError` where it concerns a validation.

The shared executable examples live in
[`conformance/highlighting/SyntaxHighlighting.md`](../conformance/highlighting/SyntaxHighlighting.md).
Native package tests run those Markdown cases without Runtime or Compiler and
verify categories, diagnostics, span coverage and ANSI text preservation.
`scripts/test-syntax-roundtrip.py --trees` additionally requires both ports to
produce identical spans and diagnostics for every corpus source, every
document text of the document suite, every schema text of the schema suite and the schema fixtures, and every shared
case, each in its own language. These are presentation conformance, separate from the VM
capability corpus.

The TextMate grammars under `tools/editors` serve editor bundles only; the
highlighter does not read them.
