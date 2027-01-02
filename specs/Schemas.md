<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GES schemas and wire format

> **Since: 0.5.0**

This document owns GES schemas: `.gess` files that describe data formats, and the
compact binary encoding derived from them. It is written for server-driven
multiplayer games, where a Swift server sends many small objects to C#/Unity
clients about 20 times per second per client. The same schemas check
[GES documents](Documents.md); there is one schema language.

The encoding is independent of `.gesb`, of [product JSON](MessageFormat.md) and of
the script language. `.gess` is a small language of its own in record notation.
Scripts do not change, and a schema is not a script record. The
[schema guide](../docs/guide/Schemas.md) introduces it step by step.

Not part of this document: transport, publish/subscribe, interest management and
the transfer of large data. [GES network](Network.md) owns sessions and the `network`
declaration; [extension points](#extension-points) names where the rest attaches.

## Principles

- The wire carries values only: no field names, type tags or units.
- Sender and receiver hold the same schema and the same parameter values. Neither
  is negotiated by this format; the caller exchanges them at connection setup.
- A range and a step determine the width of a field. Widths are fixed once a schema
  is bound and never depend on a single record.
- A quantized value is lossy by declaration. Encoding is exact and identical in
  every port: equal input produces equal bytes, and equal bytes decode to equal
  values.
- A value outside its declared range is an error to the caller. It is never
  clamped silently.
- Data from a peer is untrusted. Every limit is known before decoding starts.

## Source language

The Syntax module reads a schema source into its declarations. It uses the
[lexical rules](Syntax.md) of GES: line comments, the
number and unit literal grammar of
[Numbers](Semantics/Numbers.md#text-and-number-conversion), and the
[name grammars](Semantics/Text.md#portable-name-grammars). GES never reads files;
hosts pass one or several source texts, and references resolve across all of them,
as in a joint compilation.

```gess
// Constants and parameters belong to this file.
constant $maxHealth be 135
parameter worldWidth: :Quantity(m)
parameter worldHeight: :Quantity(m)

schema :Bot as {
  id: :Number integer between 0 and 65535 key
  x: :Quantity(m) between 0m and worldWidth step 1cm delta within 1.27m
  y: :Quantity(m) between 0m and worldHeight step 1cm delta within 1.27m
  heading: :Quantity(°) wrapping between 0° and 360° step 0.1° delta within 8°
  turretBearing: :Quantity(°) wrapping between 0° and 360° step 0.1° delta within 8°
  radarBearing: :Quantity(°) wrapping between 0° and 360° step 0.1° delta within 8°
  health: :Number integer between 0 and $maxHealth
  firing: :Boolean
  shielded: :Boolean
  overheated: :Boolean
}

message Hit(target: :Number integer between 0 and 65535, _ damage: :Number integer between 0 and 1000) tags (#critical, #splash)
message Died(target: :Number integer between 0 and 65535)
messages Combat as (Hit, Died)
```

### Grammar

```text
source      = [ module ] { constant | parameter | tagsdecl | typedecl | network | handle | extension | external | extend | "abstract" schema | [ roles ] ( [ packed | "open" ] schema | projection | message | messages ) }
module      = "module" ModuleName
packed      = "packed" [ "(" ( "8" | "16" | "32" | "64" ) ")" ]
tagsdecl    = "tags" ":" TypeName "as" tagset
typedecl    = "type" ":" TypeName "as" union
roles       = role [ role ]
role        = ( "wire" | "model" ) [ "(" LowerName ")" ]
constant    = [ "shared" ] "constant" "$" ConstantName "be" literal
parameter   = "parameter" LowerName ":" ( ":Number" | ":Percentage" | quantity )
schema      = "schema" ":" TypeName "as" "{" { field | let | with } "}"
extend      = "extend" "schema" ":" TypeName "with" "{" added { sep added } [ sep ] "}"
added       = LowerName ":" union "optional"
with        = "with" ":" TypeName [ "all" "optional" ] [ "without" "(" LowerName { "," LowerName } ")" ]
projection  = "projection" ":" TypeName "of" ":" TypeName ( "as" "{" [ taken { sep taken } [ sep ] ] "}" [ "where" expression ]
              | "where" expression )
taken       = LowerName [ ":" LowerName { "." LowerName } ]
let         = "let" LowerName "be" ( literal | "$" ConstantName )
message     = "message" MessageName "(" [ argument { "," argument } ] ")" [ "tags" tagset ]
messages    = "messages" MessageName [ "(" argument { "," argument } ")" ] "as" "(" MessageName { "," MessageName } ")"
field       = LowerName ":" union [ "optional" | "key" ] [ block ] [ "default" fallback | "computed" "by" expression ]
block       = "block" ( "word" | "value" | "body" )
argument    = [ "_" ] LowerName ":" union [ "optional" ] [ "default" fallback ]
extension   = "extension" ":" namespace "{" member { sep member } [ sep ] "}"
namespace   = LowerName { "." LowerName }
member      = "function" LowerName "(" [ typed { "," typed } ] ")" ( "→" | "->" ) union [ "optional" ]
              | "predicate" LowerName "(" [ typed { "," typed } ] ")"
typed       = [ "_" ] LowerName ":" union [ "optional" ]
external    = "external" ":" TypeName "as" "{" [ part { sep part } [ sep ] ] "}"
part        = LowerName ":" union [ "optional" ] | "constructor" "(" [ given { "," given } ] ")"
given       = LowerName [ ":" union [ "optional" ] ]

union       = alternative { "|" alternative }
alternative = [ LowerName ":" ] type
type        = ":Boolean"
            | numeric
            | spatial
            | ":Tag" [ tagset | [ "max" maximum ] [ namein ] ]
            | ":Text" [ "max" maximum ] [ "untrimmed" ] [ textanchor ]
            | ":Bytes" [ "max" maximum ]
            | ":List" [ "(" union ")" [ ( "max" | "exactly" ) maximum ] [ "depth" depth ] [ covering ] ]
            | ":" TypeName
            | ":Dice" [ "max" maximum ] constraints
            | temporal
            | "@" TypeName [ "(" ":" TypeName ")" ] [ "~" ] [ "in" ":" TypeName [ when ] ]
            | ":Map" "(" "@" TypeName ( "→" | "->" ) union ")" [ "max" maximum ]
            | ":Map" | ":Range" | ":Series" | ":Message" | ":Handler" [ "in" LowerName ] | ":Nothing"
            | ":Failure" [ tagset ] [ "with" ":" TypeName ]
            | ":Type" [ "handle" | "schema" | "named" | "of" ( "@" TypeName | ":" TypeName ) ] | ":HandlerSet"
            | "type" "at" LowerName | "value" "of" LowerName
textanchor  = "path" "in" LowerName [ "with" "roots" LowerName { "," LowerName } ]
              [ "relative" [ "to" ( LowerName | "enclosing" LowerName [ tagstarts ] ) ] ]
            | namein | "argument" "of" LowerName
namein      = "name" "in" LowerName [ "." LowerName ] [ "or" "first" ] [ when ]
covering    = "covering" LowerName [ "." LowerName by [ "or" "first" ] [ "unless" LowerName ] [ when ] ]
by          = "by" LowerName [ "(" "#" TagName ":" LowerName { "," "#" TagName ":" LowerName } ")" ]
when        = "when" LowerName "(" "#" TagName { "," "#" TagName } ")"
numeric     = ( ":Number" | ":Percentage" | quantity ) constraints
temporal    = ( ":Instant" | ":DateTime" | ":Date" | ":Time" | ":YearWeek" | ":YearMonth" ) [ "between" text "and" text ]
            | ":Duration" [ "calendar" | "exact" [ "between" text "and" text ] ]
quantity    = ":Quantity" "(" unit ")"
spatial     = ( ":Point" | ":Vector" | ":Box" ) [ "(" unit ")" ] [ "{" axis { axis } "}" ]
            | ":Poly" [ "(" unit ")" ] [ "max" maximum ] [ "{" planeaxis { planeaxis } "}" ]
            | ":Disc" [ "(" unit ")" ] [ "{" discaxis { discaxis } "}" ]
axis        = ( "x" | "y" | "z" ) constraints
planeaxis   = ( "x" | "y" ) constraints
discaxis    = ( "x" | "y" | "radius" ) constraints
constraints = [ "integer" ] [ range ] [ "step" value ] [ "delta" "within" value ]
range       = [ "wrapping" ] "between" value "and" value
value       = literal | "$" ConstantName | LowerName
maximum     = integer | LowerName
fallback    = "true" | "false" | "#" TagName | text | value | record | "[" "]"
record      = "[" ":" "]" | "[" entry { "," entry } "]"
entry       = LowerName ":" ( literal | "$" ConstantName | "true" | "false" | "#" TagName | text | record )
tagset      = "(" "#" TagName { "," "#" TagName } ")"
tagstarts   = "or" LowerName "(" "#" TagName ":" type { "," "#" TagName ":" type } ")"
network     = "network" ":" TypeName "as" "{" ( route | party | trim ) { sep ( route | party | trim ) } "}"
route       = ( "client" | "server" ) ( ( "sends" | "publishes" ) ( ":" TypeName | MessageName )
              ( "reliable" | "latest" | "bulk" ) [ "at" "most" "every" value ]
              | "owns" "@" TypeName ( [ "as" ":" TypeName ] clauses | "{" ownsline { sep ownsline } "}" )
              | "subscribes" "@" TypeName [ "(" ":" TypeName ")" ] )
ownsline    = "as" ( "@" TypeName | ":" TypeName ) clauses | "attached" "@" TypeName clauses
clauses     = [ "sending" "state" ]
              [ "accepting" "changes" "from" ( "client" | "server" ) [ "where" expression ] ]
              [ "visible" "where" expression ]
party       = "party" LowerName ":" type
trim        = "trim" "text" "from" "client"
handle      = "handle" "@" TypeName [ "of" ":" TypeName ]
              ( "with" "id" ( handleid | ":List" "(" union ")" "max" integer | ":" TypeName ) [ versioned ]
              | "attached" "to" "@" TypeName [ "with" "part" handleid ]
              | "keyed" "by" "@" TypeName [ "with" "part" handleid ] [ versioned ]
              | "leases" "@" TypeName "idle" bound [ "grace" bound ] )
handleid    = ":Number" "integer" "between" bound "and" bound | ":Text" "max" integer
versioned   = "versioned" "by" ( "revision" [ "max" bound ] | "hash" "(" ( "#ges" | "#sha256" | "#sha1" ) ")" )
bound       = literal | "$" ConstantName
sep         = "," | line break

expression  = fallen [ "when" fallen { "," fallen "when" fallen } [ "," ] "otherwise" fallen ]
fallen      = disjunction { "default" disjunction }
disjunction = conjunction { "or" conjunction }
conjunction = equality { "and" equality }
equality    = relation { ( "=" | "<>" ) relation }
relation    = sum { ( "<" | "<=" | ">" | ">=" ) sum | "has" "value" }
sum         = product { ( "+" | "-" ) product }
product     = unary { ( "*" | "/" ) unary }
unary       = ( "-" | "not" | "abs" | function ) unary | power
function    = "sqrt" | "√" | "cbrt" | "∛" | "sin" | "cos" | "tan" | "asin" | "acos" | "atan" | "exp" | "ln"
            | "floor" | "ceil" | "truncate" | "round" "half" ( "even" | "up" | "down" ) | "rad" | "deg"
power       = ( postfix | ( "abs" | function ) "(" expression ")" ) [ "^" unary | "²" | "³" ]
postfix     = primary { "." name | ".@" LowerName | "[" ":" selector "]" }
selector    = "count" [ LowerName "where" expression ] | ( "any" | "all" ) LowerName "where" expression
            | "sum" [ LowerName "=>" expression ]
primary     = literal | "true" | "false" | "$" ConstantName | "#" TagName | name | "(" expression ")"
            | "self" | "party" "." name
            | ( "min" | "max" ) "of" sum "and" sum { "and" sum }
            | "clamp" sum "between" sum "and" sum
            | ( "atan2" | "hypot" ) "(" expression "," expression [ "," expression ] ")"
name        = LowerName | "`" LowerName "`"
```

`LowerName`, `ConstantName`, `TypeName`, `MessageName` and `TagName` follow the
[portable grammars](Semantics/Text.md#portable-name-grammars). `unit` accepts what
[`:Quantity(unit)`](Language.md#records-and-custom-types) accepts, and in `extension` and `external` declarations also
[the word `unit`](#the-unit-word) (*Since: Unreleased*). `literal` is one exact
finite number of the [number grammar](Semantics/Numbers.md#text-and-number-conversion) without comma grouping, with an
optional `%` or unit suffix; a Text, a constant or a parameter is no literal. Its significant digits fit Int64 and its
written exponent has at most four digits. A [hexadecimal](Semantics/Numbers.md#accepted-numeric-text) literal, such as
`0xff`, `-0x80` or `0xff_ff_ff`, is the exact integer of its digits and takes no suffix, so `0x10m` and `0x10%` are
`schema.syntax`. `integer` is a decimal integer without a leading zero or a hexadecimal one, with a single `_` between
two digits and no sign, and its value is below 10^12, the value of 12 decimal digits: `max 10_000` and `max 0x400`. `depth`
is such an integer from 1 to 999, and a [recursive List](#recursion) needs at least 2. Every literal, `integer` and `depth`
is read by the one number reader of GES; the canonical form, the hash and generated code write their values in decimal,
so `0xffff` and `65535` give the same hash. *Since: 0.7.0 — hexadecimal literals, maximums and depths.* A
`LowerName` in a `value` or `maximum` names a `let` of the schema or, only in a range, a parameter of the file; in a
`fallback` it names a `let` or a sibling field. An [expression](#computed-fields) has its own names. `text` is a GES
[text literal](Language.md#lexical-rules) in single or double quotes, where only the doubled quote escapes the quote and
a backslash is an ordinary character; since a [clause](#clauses-across-lines) stays on one line, it ends on the line where it starts, and one that
does not is `schema.syntax`. *Since: 0.7.0 — text defaults.*

**Layout.** Spaces and tabs may separate any two tokens, and a line comment may end any
line. A source may start with a BOM. Fields, lets, axes and routes are separated by commas or line breaks,
and repeated or trailing separators are allowed. Arguments, members and tags are separated by
exactly one comma. A line break is allowed only in these places: between declarations, after
`as`, inside the parentheses of an argument list, a member list, a tag set, the tag starts of `or t (…)`, the tags of `when t (…)`, the pairs of `by t (…)` (all *Since: 0.7.0*) or a `:List`, inside
the braces of a schema, an axis block, a network or a handle, before or after each `|` of a union, and before each
[clause](#clauses-across-lines) of a field and its type. Each field and each route otherwise stays on one line.

> **Since: 0.5.0** — unions across lines

A union may span lines wherever it stands: in a field, an argument, a List element and with labeled alternatives. A `|` may
end a line with the next alternative on the following line, or start a line, which then continues the union of the field
before it; a field never starts with `|`, so a field whose first token is `|` is `schema.syntax`. Comments and blank lines
may stand between the alternatives, and the field's marker, `default` or `computed by` follows the last one, as on one line:

```gess
schema :Unit_Marker as {
  shape: point: :Point(m) { x between 0m and 2000m step 0.1m, y between 0m and 2000m step 0.1m }
    | box: :Box(m) { x between 0m and 2000m step 0.1m, y between 0m and 2000m step 0.1m }
    // A polygon of up to 16 points.
    | poly: :Poly(m) max 16 { x between 0m and 2000m step 0.1m, y between 0m and 2000m step 0.1m } optional
}
```

An error inside a continued alternative has the line and column of that alternative.

<a id="clauses-across-lines"></a>**Clauses across lines.** A line break, comments and blank lines may precede each clause of
a field and its type. These clauses are `max`, `untrimmed`, `exactly`, `depth`, `covering`, `path in`, `name in`, `or first`,
`unless`, `when t (…)`, `argument of`, `with roots`, `relative`, `or t (…)`, `integer`, `between`, `wrapping`, `step`, `delta within`, `optional`, `key`, `block`,
`default` and `computed by`:

```gess
schema :Menu_Node as {
  kind: :Tag(#row, #entry) block word
  path: :Text
    max 128
    // the model's fields, or the menu's state
    path in source with roots state
    relative
    optional
    block value
  children: :List(:Menu_Node) max 64 depth 24 optional block body
}
```

Order and meaning are those of the field on one line, and so are the canonical form and the hash. The rule holds wherever
the type and its clauses stand: in fields, message arguments, set parameters, alternatives and axes, and in named types, `party`
values and the id or part of a handle type. A clause itself stays on its line, as `max 8` and `path in f` do; so
do the words that belong to a type, `in f` after `:Handler`, `in :P` after a handle type and those after `:Type`. A `computed by` expression keeps its
[own line breaks](#computed-fields) and ends the field. At the start of a line, a word followed by `:`, also after spaces, is always
the next field, so fields may be named `optional`, `key` or `max`; a line that starts with `with :Name` takes fields, while
`with roots` continues a path. The `where` of a [projection](#filtered-projections) may start a line too. *Since: 0.7.0 — clauses across lines.*

A role is written without spaces, as in `wire(world)`, and stands on the line of its
declaration.

### Declarations

A source is an optional [module declaration](#schema-modules) *(Since: Unreleased)* and then a sequence of declarations in any order; a
reference may come before what it names.

- **`constant $name be literal`** names one value of this file. It is replaced where it is used
  and leaves no trace in the [canonical form](#canonical-form).
- **`shared constant $name be literal`** names one value of every file of the set: each file uses it like a constant of
  its own, so `$maxWeight` declared once can bound fields in several files. Like a file constant it is replaced where it
  is used, so the canonical form, the hash and [generated code](#tools) are those of the literal written in its place.
  *Since: 0.7.0.*
- **`parameter name: kind`** names a value that is supplied at [binding](#binding), with its
  kind and unit and no other constraint. It serves only as a bound of a range in this file. A
  parameter that a root does not reach is not part of that root.
- **`schema :Name as { ... }`** declares a record type: named fields in order, none or many.
  It can be a root, the type of a field, argument or list element, and the type name of a
  [Record](#record-values). A schema without fields encodes to no bits.
- **`let name be value`** inside a schema names one value of that schema, a literal or a file constant. Its literal
  gives it its kind and unit: `2s` is a `:Quantity(s)`, `50%` a Percentage, `16` a Number. A whole Number within Int64
  is an integer; any other value is a binary64 in base units and must stay finite and, unless zero, non-zero there, or it
  is `schema.tooWide`. The fields of its schema, and only they, may name it as a bound, step, delta range or `max`, where
  it is replaced by its value; a `max` takes a positive whole Number below 10^12, like a written one. A let is
  never encoded and is no field of a value or document, but it belongs to the [canonical form](#canonical-form) and the
  hash, since both sides of a connection rely on it, and [generated code](#tools) declares it as a static member of the
  schema's types. Its name differs from the fields and lets of its schema and from the parameters of its file, since a
  bound may name either, or it is `schema.duplicateName`. *Since: 0.5.0.*

  A let is one value, not an expression: binding and reading evaluate nothing, and arithmetic between lets, such as
  `peakPower * 2s`, would need an expression language for a single convenience; its result is written instead. File
  constants and parameters are not generated, so a bound stays private to its file unless a schema states it as a let.

- **`with :Name`** inside a schema takes the fields of another schema: they are copied where `with` stands, in their
  declared order, with their types, markers and [defaults](#defaults), as if written there. `all optional` makes each
  taken field optional and drops its default, except a union with a `:Nothing` alternative, which already holds an absent
  value; a taken key becomes optional too. `without (a, b)` leaves fields out. Composition is a schema-level thing only:
  the record stays flat on the wire, in values and in documents, and the [canonical form](#canonical-form) and hash list
  the fields as written, so `with` leaves no trace there. A field keeps its own file's constants, parameters and lets,
  and lets are not taken. A taken field named like a field or let of the schema is `schema.duplicateName`, a field
  `without` names that the taken schema lacks `schema.unknownName`, a taken default whose sibling `without` leaves out
  `schema.invalidDefault`, a taken key that does not end up first `schema.invalidKey`, and schemas that take each other
  `schema.cycle`. Only a schema takes fields; a message has no `with`. *Since: 0.5.0.*
- **`abstract schema :Name as { ... }`** declares a schema that only lends its fields with `with`, such as the fields many
  unit schemas share. It is no field type, list element, union alternative or root, takes no role, is never bound or
  checked against a document, and is never generated as a type of its own: each of these is `schema.invalidAbstract`, a
  role `schema.invalidRole`. It may take other schemas, abstract or not. It is described like other schemas, with a hash
  over its own fields, but has no hash on the wire: its fields belong to the hash of each schema that takes them. The
  keyword is `abstract` rather than `protocol`, since the ports name what is generated differently and a schema
  describes fields, not behaviour. *Since: 0.5.0.*

  `with` is composition within one schema set; taking a schema from another set, such as a mod building on a game's
  contract, is not part of `with`: it would need a version or hash both sides bind.

- **`open schema :Name as { ... }`** declares a schema that **`extend schema :Name with { ... }`** blocks may give
  [added fields](#added-fields), also from other sources. *Since: Unreleased.*

- **`message Name(...) tags (...)`** declares one message signature: its name, its arguments in
  order, and a closed set of tags, of which any subset may be present. An argument has the
  label of its name, as in `target: 5`, or with `_` none, so `_ damage` is passed by position
  and its name serves only the [field handle](#writer-and-reader) and the
  [description](#description). An argument may take a literal [default](#argument-defaults). A message can have no
  arguments. It can be a root, but it is not a type: a field cannot name it.
- **`messages Name as (A, B)`** declares a message set: a closed, ordered choice of one
  of the listed messages, at least one, each once. Its encoding starts with the index of the chosen
  message, so a receiver learns which message follows; see [messages](#messages). A set
  can be a root and nothing else: it is not a type, and a message may belong to several sets. A set is
  named like a message and without `:`, since it is something sent, not data. *Since: 0.7.0 — sets in the message
  namespace.*
- **`messages Name(ids: ...) as (A, B)`** gives a message set [parameters](#set-parameters), values
  that accompany whichever message it carries, such as the units a command addresses. *Since: 0.7.0.*
- **`tags :Name as (#a, #b)`** names a closed tag set, each tag once. A field, argument, list element or union
  alternative of type `:Name` is the `:Tag(#a, #b)` written in place: the same constraints, encoding, values and
  [canonical form](#canonical-form), so the name belongs to no hash and renaming a set changes no bytes. A set
  is no root, and a union cannot hold it beside another Tag. [Generated code](#tools) declares one type per set
  that every field of it uses, instead of one per field. *Since: 0.5.0.* A set is a [type value](#dependent-fields) of
  its own name, as a named type is. *Since: 0.7.0 — tag sets as type values.*
- **`type :Name as :A | label: :B`** names a type of one or more alternatives, with the labels, constraints, tag sets
  and schema types of any union. Wherever it stands, as a field, argument, List element or Map value, `:Name` is its
  alternatives written in place: the same constraints, encoding, values, [canonical form](#canonical-form) and hash, so
  the name belongs to no hash. A named type of one alternative, such as `type :Path as :Text max 128`, is that type and
  no union: it stands wherever the type does, also as a key, a handle's id, with a default or as a labelled alternative
  of a union, as in `number: :Number | path: :Path`. A named type of several
  alternatives is a named union. As an alternative of a bigger union, as in `:Name | :Text max 8`, its alternatives are
  flattened into it under the rules of a union written there; an error they cause stands at the use. `optional`, `key`
  and `default` follow the type written in place, so a named union is no key and takes a default only from another
  field. The use of a named union takes no label (`schema.invalidUnion`), since its alternatives keep their own. A union never holds
  two alternatives of the same type name, also not a Text beside a constrained Text (`schema.invalidUnion`), except Quantities
  of different units, as in `type :UI_Size as :Quantity(dp) | :Quantity(em)` ([rules](#rules)); single-field
  records such as `[text: "Pressure"]` and `[path: fault.text]` keep such values apart. A named type is resolved once
  in its file, without the lets of a schema, so its bounds, steps and maxima are literals or constants, never lets or
  [parameters](#set-parameters) (`schema.invalidUnion` at the name), and it holds no List with `depth`
  (`schema.invalidConstraint`). A named type that reaches itself through the types it names is `schema.cycle` at the
  name that closes the cycle; a named union where only a single type stands is `schema.invalidUnion`, except as a
  handle's id or part, which is `schema.invalidHandle` ([handles](#handles)). It is no root and takes no role. A named
  type, also a named union, is a [type value](#dependent-fields) of its own name: `:Username` names `type :Username as
  :Text max 24`, not `:Text`. There are no generic types. [Generated code](#model-types)
  declares one model type per named union and none for a named type of one alternative; the [generation](#generation-layout)
  and [model layouts](#model-layout) keep the name of a named type of one alternative where it is used, as `named`.
  *Since: 0.7.0.*

- **`network :Name as { ... }`** declares the routes between a client and a server: which side sends or publishes
  which wire root in which delivery class. [GES network](Network.md#declaration) owns its rules, errors, binding and
  hash. A network is no type; only code generation takes it as a root. *Since: 0.6.0.*
- **`handle @Name of :State with id ...`** declares a [handle type](#handles): a reference to an object that lives
  outside the host, optionally with the schema of its state. *Since: 0.7.0.*
- **`projection :Name of :Source as { ... }`** declares a [projection](#projections): a schema of fields selected from
  another schema, through which a handle can be read; `where rule` makes it a
  [filtered projection](#filtered-projections). *Since: 0.7.0.*

Schemas, tag sets, named types and networks share one namespace across all sources, the data namespace; messages and message sets
share the other, the message namespace. Handle types, always written with `@`, have a third, so `handle @Unit of :Unit`
is valid. `:Name` always names data and a plain name what is sent: a message set lists
messages and a [network route](Network.md#declaration) names a message or message set without `:`
(`client sends Move reliable`), a schema with it. So a message or message set may take the name of a schema, tag set or
network, but a message set and a message of the same name are `schema.duplicateName`, as is any name repeated within one
namespace. A root that the API or a tool names may be written plainly while only one of the two namespaces declares it;
otherwise `:Name` selects the schema or network, `Name()` the message or message set, and the plain name is
`schema.ambiguousName`. The spelling of 0.6.0, `messages :Name` and a route or tool naming a set with `:`, is
`schema.syntax` and `schema.unknownName` respectively, each with a message that names the new spelling. *Since:
0.7.0 — message namespace.*

#### Reserved names

A schema, [external type](#external-types), named type, tag set, network, message, message set, [set of imports](#sets-of-imports) or handle type whose name begins with `Ges` followed by an
uppercase letter, such as `:GesBuild` or `@GesUnit`, is `schema.reservedName`: these names belong to GES's own schemas,
such as the [build schema](Build.md#schema), and to the runtime types that generated code names. `Ges` alone and `Ges`
followed by a lowercase letter, a digit or `_`, as in `:Gesture` or `:Ges_Port`, stay free; constants, parameters, lets
and fields are not covered. GES's own schemas are read by the tools that ship them, which recognize their sources; no
option of the API or the CLI lifts the rule (the [CLI reads](Build.md#built-in-schemas) a source as GES's own when its
text is one that it embeds). The error stands at the declaration. *Since: 0.7.0.* An [extension](#extensions) block of the
namespace `host` or one below it, such as `:host.time`, or of `geometry` or one below it is `schema.reservedName` as well, since the [modules of GES](#modules-of-ges) declare
them; `:hosts` is free. *Since: Unreleased.* A block that [adds fields](#added-fields) names a schema and declares none, so `extend schema :GesName` is no reserved
name; it needs an `open` schema like every other. The [module](#schema-modules) `ges` and every module below it, such as `ges.build`, are
`schema.reservedName` at the module declaration; `gesture` and `engine.ges` are free. *Since: Unreleased.*

A union alternative may carry a label, as in `units: :List(:Text max 64 | bind: :Loadout_UnitBind)`. Generated code
names the alternative after its label instead of its type (`.bind`, C# `Bind`); the label changes no bytes, values,
paths, canonical form or hash, as alternatives are told apart by the kind of their value, a Quantity by its unit. An
unlabeled Quantity in a union of several Quantity alternatives is named after the portable name of its unit instead, as if
it carried that label: `:Quantity(dp) | :Quantity(em)` has the alternatives `displayPoint` and `em` (C# `DisplayPoint`,
`Em`), and `:Quantity(dp) | wide: :Quantity(em)` the alternatives `displayPoint` and `wide`. *Since: 0.7.0 — names
by unit.* A label stands only in a union
of two or more alternatives and not on `:Nothing`, which has no value, or it is `schema.invalidUnion`; labels and the
type names of unlabeled alternatives, with a label's first letter capitalized, differ within a union, or it is
`schema.duplicateName`. *Since: 0.5.0.*

### Schema modules

> **Since: Unreleased**

The first declaration of a source may name the module it belongs to:

```gess
module engine.damage

constant $most be 1000

schema :Damage_Report as { amount: :Number integer between 0 and $most }
```

- The name is a [`ModuleName`](Semantics/Text.md#portable-name-grammars), as in a script: lowercase segments with optional digits joined by
  `.`, written without spaces on the line of `module`. No segment is a GES keyword or constant such as `on` or `record`, which no
  script could write there.
- It stands before every other declaration; only a BOM, comments and line breaks may precede it. A later or repeated `module`,
  also behind a role, is `schema.syntax` at that word, a missing or invalid name `schema.syntax` at the offending part.
- `module` is a contextual word: fields, arguments, labels, constants, parameters and groups may be named so.
- Several sources may name the same module, and a source without `module` belongs to none. Segments form no hierarchy: `engine` does
  not include `engine.damage`.
- A module says where a declaration comes from, nothing more. It is no namespace: names stay unique over the whole set, every source
  sees every declaration of the set, and a file constant stays private to its source. A block that [adds fields](#added-fields) may
  stand in another module than the schema, to whose module the fields then belong.
- It is no part of any canonical form, hash, encoding, document, [layout](#generation-layout) or generated type. Only the
  [schema set](#schema-sets) that generated code embeds holds the text of the sources, so its `Hash` changes with the line.

The [description](#description) lists the modules of a set and names the module of each declaration.

### Roles

> **Since: 0.5.0**

A role marks a declaration as a root of a kind of [code generation](#tools), optionally in a named group:

```gess
wire(world) schema :World as { tick: :Number integer between 0 and 1000000, bots: :List(:World_Bot) max 64 }
wire(protocol) messages GameEvents as (Hit, Died)
model(view) messages Orders as (Hit, Died)
model(view) schema :WorldView as { tick: :Number integer, bots: :List(:BotView) }
wire schema :Arena as { size: :Number integer between 1 and 64 }
schema :World_Bot as { id: :Number integer between 0 and 255 key }
```

- **`wire(group)`** makes a schema, message or message set a wire root of the group: code that writes, reads,
  compares, quantizes and deltas its records. **`model(group)`** makes a schema or message set a model root of the group:
  a plain value type that is never encoded. A model message set generates only its value part, its messages as model
  parts; see [model message sets](#model-message-sets). *Since: 0.7.0 — model message sets.* A role without a group belongs to the group `default`. A group is a `LowerName`.
- **Roles belong to roots.** A declaration without a role is a part: it is generated when a root reaches it, through
  fields, union alternatives, list elements or the members of a message set, and takes its form from that root. A part that
  a wire root and a model root both reach is generated in both forms, each in the output of its own generation.
- **A marked declaration can also be a part.** A root of one group that another group's root reaches is generated as a part
  there and is no root of that group, so generating the group pulls in nothing else of the root's own group.
- A declaration takes at most one `wire` and one `model` role, so `wire(world) model(view) schema :Arena` and
  `wire model messages Orders` are both. A model root is a schema or message set; a message is a model part only, reached
  through a model set. A role on a constant, shared or not, or a parameter, `model` on a message, a word in the place of a role that is neither `wire` nor `model`, and a group that is no
  `LowerName` are `schema.invalidRole`; a second `wire` or `model` role is `schema.duplicateRole`.
- **A wire root must be encodable.** Reading the sources reports `schema.notEncodable` for a wire root that reaches a
  document-only type, as far as it is decided without parameter values: the conditions and the order of
  [binding](#binding) without the bounds, so a `:List` without `max`, a `:Text` without a length or a `:Map` fail at
  `ges schema check`. A bound that depends on a parameter stays a binding error.
- **A model root may use every type** that has a [model type](#model-types), document-only ones included, and needs no
  ranges, steps or parameter values. Its constraints document the values and still serve document checking.
- An abstract schema is no root and takes no role: `schema.invalidRole`.
- **Roles are generation metadata.** They are not part of the [canonical form](#canonical-form), so adding, changing or
  removing a role changes neither the schema hash nor the binding hash, and no wire format changes with them.

A field or argument has one of these markers at most:

- **`optional`** allows the value to be absent, which reads as `nothing`, and takes a presence
  bit. It applies to the whole union, and only to a field or argument, not to a list element.
- **`key`** marks the [key](#keys) of a schema.

A field of a schema may additionally carry a [block marker](#block-forms), after `optional` or `key`.

Types:

| Type | Values |
| --- | --- |
| `:Boolean` | `true` or `false` |
| `:Number`, `:Percentage`, `:Quantity(unit)` | a number, a percentage, or a number with that unit; `:Quantity(none)` is `:Number`. Limited by [constraints](#constraints) |
| `:Point`, `:Vector`, with an optional unit | three components with one unit. A block lists the axes that are transmitted, in any order, each with its own constraints |
| `:Box`, with an optional unit and block | an axis-aligned [Box](PublicApi.md#geometry-library) of the corners `lower` and `upper`, each a `:Point` of the unit and block; see [geometry](#geometry) |
| `:Poly max n`, with an optional unit and block | a [Poly](PublicApi.md#geometry-library) of at most `n` points in the plane z = 0; its block names only x and y |
| `:Disc`, with an optional unit and block | a [Disc](PublicApi.md#geometry-library) in the plane z = 0: its `center`, a `:Point` of the unit and the block's x and y, and its `radius`; its block names only x, y and `radius` |
| `:Tag(#a, #b)`, `:Tag max n`, `:Tag` | one tag of the closed set, a tag of at most `n` characters, or any tag |
| `:Flags(#a, #b)` | any subset of 1 to 64 members, as a Map of the members with Boolean values; see [record values](#record-values) |
| `:Text max n`, `:Text` | a text of at most `n` UTF-8 bytes, or any text; `untrimmed` after it marks one whose [white space at both ends counts](#untrimmed-text) |
| `:Bytes max n`, `:Bytes` | at most `n` bytes, or any [Bytes](Language.md#bytes) |
| `:List(T) max n`, `:List(T)`, `:List` | at most `n` elements of `T`, any number of them, or any elements |
| `:List(T) exactly n` | a [fixed List](#fixed-lists) of exactly `n` elements of `T` *Since: 0.7.0.* |
| `:List(:Self) max n depth d` | a [recursive List](#recursion) of the schema that declares it, at most `d` records deep |
| `:Dice max n between a and b`, `:Dice` | at most `n` rolls, each within the range, or any rolls |
| `:Name` | a Record of the schema `Name` |
| `@Name`, `@Name~` | a [handle](#handles) of the type `Name`, without or with its version |
| `:Map(@Name → T) max n`, `:Map(@Name → T)` | a [handle Map](#handles) of at most `n` entries, or any number, from handles of `Name` to values of `T` |
| `T \| U` | a value of one of the alternatives; see [rules](#rules) |
| `:Nothing` | `nothing`, which is useful as an alternative |
| `:Failure(#a, #b)`, `:Failure`, with an optional `with :Name` | a [failure](#failures) of the closed set or of any tag, as an alternative only *Since: Unreleased.* |
| `:Map`, `:Range`, `:Series`, `:Message`, `:Handler` | a value of that kind |
| `:Type`, `:Type handle`, `:Type schema`, `:Type named`, `:Type of @Name`, `:Type of :Name` | a [type value](Language.md#type-values), of any kind or of the kind named; see [dependent fields](#dependent-fields) |
| `:HandlerSet` | a [handler set](Language.md#handler-sets) |
| `:Handler in f`, `:Text … path in f`, `:Text … name in f`, `:Tag … name in f`, `:Text … argument of f`, `type at f`, `value of f` | a value that depends on the field `f`; see [dependent fields](#dependent-fields) |

A schema, message or message set cannot take the name of a built-in type of this table, nor
`Record`, the language's type of all Records.

### Block forms

> **Since: 0.7.0**

A *block form* lets a document spell a record of a schema as a block: a head word, an optional positional value, labelled
values and an optional body between braces. The block markers of a schema's fields declare it:

```gess
tags :UI_Kind as (#column, #row, #text, #spacer)

schema :UI_Node as {
  kind: :UI_Kind block word
  path: :UI_Path optional block value
  children: :List(view: @UI_View | node: :UI_Node) max 64 depth 24 optional block body
  gap: :Gap optional
}
```

- **`block word`** marks the field whose tags, written without `#`, are the schema's *head words*. Its single type is a
  closed Tag: `:Tag(#a, ...)`, a tag set `:Name`, or a named type whose single alternative is one of these. It may be
  `optional` or `key` and take a default.
- **`block value`** marks the field a block's positional value fills; it may have any type.
- **`block body`** marks the field the elements between a block's braces fill; its single type is a `:List(...)`, with or
  without `max`, `exactly`, `depth` or `covering`.
- All other fields are written as labelled values.

A schema has a block form when its fields, after [`with`](#declarations) composition, carry exactly one `block word`. It
carries at most one `block value` and one `block body`, and only beside a `block word`. `with` copies a field's marker
with the field, also under `all optional`, so an abstract schema can lend a block form; `without` that leaves out the
word field of a taken `block value` or `block body` breaks the rule at the `with`. A projection has no block form: its
fields carry no marker.

`block` is contextual: it is a marker only in its slot after the union and `optional` or `key`, and `word`, `value` and
`body` are read only directly after it, so fields, lets and labels may still be named `block`, `word`, `value` or `body`.
A message argument or a set parameter has no marker slot. The marker follows the last
alternative of a union across lines.

Head words choose among the block forms of a union: two alternatives with a block form of one union — of a field, a List
element or a handle Map value, after [named unions](#declarations) are flattened — share no head word, or it is
`schema.invalidUnion` at the later alternative. Alternatives without a block form take no part. The rules need only the
declarations and are checked when the set is read.

Block markers change no value: they are not part of the [canonical form](#canonical-form), so adding, changing or
removing a marker changes neither the schema hash, the binding hash, a handle or network hash nor any content hash, and
no wire format, layout or generated code. Two sets that differ only in markers therefore have equal hashes; a hash does
not say whether a reader accepts blocks. [Formatting](#tools) prints the markers and the [description](#description)
exposes them.

### Geometry

> **Since: 0.5.0**

`:Box`, `:Poly` and `:Disc` hold the shapes of the [geometry library](PublicApi.md#geometry-library), so that a record
carries them as its native types instead of as two `:Point` fields, a `:List(:Point)` or a Point and a radius.

```gess
schema :Zone as {
  area: :Box(m) {
    x between 0m and 100m step 1cm
    y between 0m and 100m step 1cm
  }
  outline: :Poly(m) max 16 {
    x between 0m and 100m step 1cm
    y between 0m and 100m step 1cm
  }
  reach: :Disc(m) {
    x between 0m and 100m step 1cm
    y between 0m and 100m step 1cm
    radius between 0m and 50m step 1cm
  }
}
```

- **A Box** is two corners, `lower` and `upper`, each a `:Point` with the unit and the axes of the block, so it
  binds, encodes, deltas and dumps as two nested Points with the paths `area.lower.x` and so on. Its value orders
  the corners on each axis, as creating a `GesBox` from two corners does: a decoder accepts them in any order and gives the
  ordered Box, and writing that Box writes them in order. Requiring order on the wire would need a check across fields in
  every decoder and delta path for data that only a hand-written writer can produce, so the Box orders it instead.
- **A Poly** is a List of Points with the unit and the axes x and y of the block, or x and y as binary64 without one. A
  polygon lies in the plane z = 0, so `z` is not transmitted: a point with another `z` cannot be written
  (`wire.typeMismatch`), and decoding sets it to 0. Like a List, it needs `max` for encoding. Encoding does not check that
  the polygon is [valid](PublicApi.md#geometry-library), since an invalid polygon is a value of its own.
- **A Disc** is its centre, a `:Point` with the unit and the axes x and y of the block, then its radius, a number of the
  unit within the block's `radius`, or x, y and the radius as binary64 without a block; it binds, encodes, deltas and dumps as a
  nested Point and a number with the paths `reach.center.x` and `reach.radius`. A disc lies in the plane z = 0, so a centre
  with another `z` cannot be written (`wire.typeMismatch`). As for an axis, a block that leaves out the radius transmits
  none: only a disc of radius 0 can be written, and decoding gives radius 0. A decoded negative radius takes its
  magnitude, as creating a `GesDisc` does. Encoding does not check that the disc is
  [valid](PublicApi.md#geometry-library).
- Their values are the external values `:Box`, `:Poly` and `:Disc` of the library with the field's unit; another value or
  unit is `wire.typeMismatch`. A Box, Poly or Disc cannot be a key, has no default literal and cannot be read by a computed
  field.
- A [handle resolver's](HostRuntime.md#handles) Record answer may hold these values in such a field (*Since: 0.7.0*);
  the host checks each as its document form below, with the field's unit and block.

### Date and time

> **Since: 0.7.0**

`:Instant`, `:DateTime`, `:Date`, `:Time`, `:YearWeek`, `:YearMonth` and `:Duration` hold the
[date and time values](Semantics/Time.md), so that a record carries a due date or a length of time as its own type instead
of as a number or a text.

```gess
schema :Task as {
  due: :Date between '2026-01-01' and '2030-12-31'
  remindAt: :Time default '17:00'
  createdAt: :Instant
  estimate: :Duration exact between 'PT0S' and 'PT40H'
  repeat: :Duration calendar optional
}
```

- **Bounds and defaults** are ISO text in the type's [form](Semantics/Time.md#reading): `between` takes two quoted texts
  and `default` one. A bound that is no text or a text that is not in the form is `schema.invalidBound`, a lower bound
  that is not below the upper one `schema.invalidRange`; a default that is not in the form, lies outside the range or holds a part the Duration's form
  excludes is `schema.invalidDefault`. A record default writes these fields as texts too, `[due: '2026-06-01']`.
- **A Duration** holds months, days and milliseconds. `:Duration calendar` holds months and days only, `:Duration exact`
  milliseconds only, and a plain `:Duration` all three. Only an exact Duration takes `between`, over its milliseconds;
  `between` on another Duration is `schema.invalidRange`. `exact` or `calendar` after another type, or written twice, is
  `schema.invalidConstraint`, and so are `integer`, `wrapping`, `step` and `delta within` on any of these types.
- **The names** are built-in type names, so no declaration may take them (`schema.duplicateName`).
- **Generated code** holds them as the runtime's [date and time types](PublicApi.md#date-and-time-values) `GesInstant`,
  `GesDateTime`, `GesDate`, `GesTime`, `GesYearWeek`, `GesYearMonth` and `GesDuration`, in wire and model code of every
  language. Wire code writes a value outside the field's range, or a Duration with a part its form excludes or with parts of
  different signs, as `wire.outOfRange` at the field's path, the milliseconds of an exact Duration at `<field>.milliseconds`.
- **Computed fields** compare them and read their numeric parts, see [Computed date and time](#computed-date-and-time).
- **Keys:** these types are no `key` (`schema.invalidKey`) and no handle id or part.

Each value is the count of its type, an integer with a range, so it encodes, deltas and dumps as one: an index above the
lower count in `width(n)` bits, the [full range](Semantics/Time.md#values) of the type without `between`. A Duration is
a group of its parts in the order months, days, milliseconds, each a signed integer over its bound, and only the parts its
form holds:

| Type | Count | Bits without `between` |
| --- | --- | --- |
| `:Date` | days since 1970-01-01 | 22 |
| `:Time` | milliseconds of the day | 27 |
| `:YearWeek` | weeks since 1970-W01 | 19 |
| `:YearMonth` | months since 1970-01 | 17 |
| `:DateTime`, `:Instant` | milliseconds since 1970-01-01T00:00, an Instant's in UTC | 49 |
| `:Duration` | `months` within ±119,987, `days` within ±3,652,058, `milliseconds` within ±315,537,897,599,999 | 18, 23 and 50 |
| `:Duration exact` | `milliseconds` only, within the range of `between` | 50 |
| `:Duration calendar` | `months` and `days` | 41 |

A value of another kind is `wire.typeMismatch`, and a Duration with a part its form excludes or outside its range is
`wire.outOfRange`. A decoder rejects an index above the range as every integer does (`wire.invalidIndex`), and a Duration
whose nonzero parts have different signs (`wire.outOfRange`). The [dump](#tools) prints a scalar count as its ISO text and
the parts of a Duration as integers.

### Failures

> **Since: Unreleased**

A [failure](Language.md#failures) is a `nothing` that says why: a tag, and details if it has any. A union takes one with a
**`:Failure`** alternative, as it takes a plain `nothing` with `:Nothing`:

```gess
schema :Obstacle as {
  cell: :Number integer between 0 and 255
  note: :Text max 16 optional
}

schema :Order as {
  id: :Number integer between 0 and 255 key
  target: :Number integer between 0 and 1000 | :Failure(#unseen, #gone)
  path: :List(:Number integer between 0 and 255) max 8 | :Nothing | :Failure(#blocked, #tooFar) with :Obstacle
}
```

| Form | Takes |
| --- | --- |
| `:Failure(#a, #b)` | a failure with one of these tags and without details |
| `:Failure(#a, #b) with :Obstacle` | a failure with one of these tags, with details of the schema `Obstacle` or without any |
| `:Failure`, `:Failure with :Obstacle` | a failure with any tag; for documents and values only, since it has no encoding (`schema.notEncodable`) |

- **An alternative only.** `:Failure` stands in a union of at least two alternatives, at most once, takes no label and is no
  type of a field, an argument or a List element by itself: anything else is `schema.invalidUnion`. Its tags are a set: a
  repeated one is `schema.duplicateName`. `with` names a declared schema that is not abstract, on the line of the type; a tag
  set, a named type or a `:Map` is `schema.unknownName` there. A [named type](#declarations) may be a union with a failure.
- **A plain `nothing` is no failure.** It needs its own `:Nothing`, or `optional`, which may stand beside `:Failure`. Without either it
  is `wire.nothingValue`, and in a document `document.fieldType`.
- **The alternative decides.** A failure takes the `:Failure` alternative of its union, wherever it stands, and never `:Nothing`
  beside it. A tag outside the set is refused at the alternative, as one outside a tag set is, details that the alternative does
  not name are refused there too, and details that break their schema at their field; none of them is replaced by a plain `nothing`.
- **Without the alternative** a failure is a plain `nothing`: it is absent in an `optional` field, takes `:Nothing`, and is
  refused in every other field. Only a script's [transaction](Language.md#failures-in-a-transaction) rejects it. The same holds inside
  details, whose fields take a failure only where their own types have the alternative.
- **Order and keys.** A failure takes no part in a `key` (`schema.invalidKey`), a [default](#defaults) or a
  [packed schema](#packed-schemas), as every union. A [computed field](#computed-fields) neither reads a union nor gives a
  failure: its missing result is a plain `nothing`.
- **Paths** name the alternative like every other: `path:Failure`, and for a type with details `path:Failure.tag` and
  `path:Failure.details.cell`. A change request cannot name a place inside a failure; it replaces the field.
- **The name** `Failure` belongs to this type, so a schema, message, message set or named type called so is
  `schema.duplicateName`, as for every [built-in type](#roles).

### Defaults

> **Since: 0.5.0**

A schema field may end with **`default`**, the value it takes when a value or document leaves it out.

```gess
schema :DriveUnit as {
  let waypoints be 32
  power: :Quantity(W) between 0W and 5kW default 0W
  maxPower: :Quantity(W) between 0W and 5kW default power
  efficiency: :Percentage between 0% and 100% default 100%
  maxWaypoints: :Number integer between 1 and 1024 default waypoints
  armed: :Boolean default true
  mount: :Tag(#front, #rear) default #front
  dueTime: :Text max 5 default "17:00"
}
```

- **A literal default** is a number, a file constant or a let of the field's schema for a numeric field, `true` or
  `false` for a `:Boolean`, a tag for a `:Tag`, or a [text literal](#grammar) for a `:Text`. It has the field's unit, lies
  in its range (a wrapping range is half-open), on its step, is whole within Int64 for an `integer` field and keeps its
  meaning in binary64 otherwise, a tag belongs to the set or fits `max`, and a text has at most `max` UTF-8 bytes, as a
  value of the field does; `""` is a text default too. A [dependent](#dependent-fields) Text takes none. A bound that a
  parameter decides checks it at binding. Other types, apart from a schema with a record default, and unions take no
  literal default: their values have no literal in the schema language, and a literal that picks a union alternative by
  its kind would add a rule for a rare case. *Since: 0.7.0 — text defaults.*
- **A sibling default** names another field of the same schema, whose value the field takes, after that field's own
  default; chains resolve in dependency order and must not form a cycle. Both have the same type, constraints included,
  so every value of one is valid for the other without a check on read; only `delta within` and [`untrimmed`](#untrimmed-text) may differ, since they constrain
  no value. A type that generated code declares per field, a closed Tag written in place, Flags, a union or a List of
  them, takes no sibling default; a [tag set](#declarations) shares its type, so its fields can. A range that the sibling
  shares only partly is no default but a rule that rejects data, which stays in host code like other such rules.
- **A record default** is a record literal for a field whose single type is a schema, as in
  `electricity: :Unit_Consumer default [efficiency: 90%]`; `[:]` names no field. Comments and line breaks may stand
  between its tokens. It names fields of that schema, each at most once, and gives each a value that is checked as a
  literal default of that field would be, also against a bound a parameter decides at binding; a field whose type is
  again a schema takes a nested record literal. A field it leaves out takes its own default, or is absent where it is
  optional or accepts `:Nothing`; a required field without a default that it leaves out makes it
  `schema.invalidDefault`. It names no let, parameter or sibling, and no computed field, union, List, Bytes,
  Flags, spatial or other field without a literal: such a field keeps its own default or stays out. A Text field takes a
  text literal, as in `[note: ""]`. *Since: 0.7.0 — text entries.* The literal applies
  only when the whole record is left out; a given record, even a partial one, takes the defaults of its own schema for
  what it leaves out.
- **An empty default**, `[:]` for a `:Map` and `[]` for a `:List`, with or without an element type, gives the field an
  empty value. Only an empty literal is a default of these types; one with entries is `schema.invalidDefault`, as is `[]`
  for a Map, `[:]` for a List or either for another type. A Map or a List without an element type has no wire encoding,
  so such a field belongs to a model root. *Since: 0.7.0.*

```gess
schema :Unit_Consumer as {
  power: :Quantity(W) between 0W and 1_000_000W default 0W
  efficiency: :Percentage between 0% and 100% default 100%
}

model(data) schema :DriveUnit as { electricity: :Unit_Consumer default [:] }
model(data) schema :WeaponUnit as { electricity: :Unit_Consumer default [efficiency: 90%] }
```

- **`optional`** with a default only names an optional sibling: the field is absent when the sibling is, and a literal
  would make `optional` meaningless. Both are optional or both are not. A `key` takes no default, since it identifies the
  record. A record default is no sibling, so an optional field or a union takes none. Message arguments take only
  [literal defaults](#argument-defaults).
- **Where it applies:** reading a [value](#record-values) or a model's value, [checking a document](#document-checking),
  and generated model initializers. The wire always carries the field without a presence bit, since the sender holds the
  resolved value, and decoding gives every field; a record with a record default is encoded in full like any other. `nothing` given for a required field stays `wire.nothingValue`: only
  a field that is left out takes its default.
- A default belongs to the [canonical form](#canonical-form) and the hash, since both sides read values and documents
  alike. `with` takes a record default with its field like any other default, also from an abstract schema, and
  `all optional` drops it. Only sibling fields, literals and lets serve as defaults, not [computed fields](#computed-fields) or
  expressions: a default is a value the sender left out and resolves to a field that the wire carries.

### Argument defaults

> **Since: 0.7.0**

A message argument may end with a literal **`default`**, which a [lenient read](#lenient-read) gives an argument that a
message leaves out.

```gess
tags :FireMode as (#aimed, #snap)
message Fire(count: :Number integer between 1 and 1024 default 1, mode: :FireMode default #aimed, loud: :Boolean default false)
```

- It follows the rules of a [literal default](#defaults): a number or file constant of the argument's unit, in its range
  and on its step, `true` or `false`, a tag of the set, a text of at most `max` UTF-8 bytes, or an
  [empty default](#defaults), `[]` for a List and `[:]` for a Map. A sibling, a record literal, a union argument and an
  argument that is also `optional` take none and are `schema.invalidDefault`; so is a Bytes or other argument without a
  literal. *Since: 0.7.0 — empty argument defaults, text defaults.*
- A defaulted argument is required on the wire: it has no presence bit, an encoder writes the value the message holds,
  and strict decoding gives every argument as before. A default never fills an argument while encoding or decoding.
- The default belongs to the [canonical form](#canonical-form) and the hash, so both sides fill a left-out argument
  alike.
- A [send](Language.md#messages-and-dispatch) in a script stays as written: the compiler fills no argument.

### Set parameters

> **Since: 0.7.0**

A message set may declare parameters: values that accompany whichever message it carries, written like the arguments of a
message.

```gess
schema :DroneId as { id: :Number integer between 0 and 4095 }
message MoveTo(target: :Point(m) { x between 0m and 2000m step 0.1m, y between 0m and 2000m step 0.1m })
message Stop()
wire messages DroneCommands(ids: :List(:DroneId) max 64 default []) as (MoveTo, Stop)
```

- **Parameters are arguments of the set.** They follow every rule of [message arguments](#declarations): labels or `_`,
  `optional`, [literal defaults](#argument-defaults), the [lenient read](#lenient-read) and the bounds of the wire. Their
  names differ from each other and from `message`, which names the carried message, or it is `schema.duplicateName`.
- **Encoding.** A set writes its parameters as a message writes its arguments, then the index of the carried message,
  then the message; see [messages](#messages). The messages themselves are unchanged and encode alike in every set.
- **Hash.** The parameters belong to the set's [canonical form](#canonical-form) and hash, not to those of its messages. A
  set without parameters keeps its form, so its hash is that of 0.6.0.
- **Values.** A set with parameters is a message of its own, named after the set: its parameters in order, followed by
  the argument `message`, which holds the carried message as a `:Message` value, as in
  `DroneCommands(ids: [[id: 3]], message: MoveTo(target: :Point(4m, 2m)))`. A set without parameters reads and writes
  the carried message itself, as before. Since sets and messages share the [message namespace](#declarations), the name of
  such a message never stands for two things.
- A set with parameters carries no tags of its own; the carried message keeps its tags. Encoding or reading a model of
  such a set fails with `wire.unknownTag` when the envelope holds a tag.
- **Paths.** An error inside the carried message, such as a message that is no member of the set, has the path of the
  argument `message` before its own, as in `message.target.x`, when encoding, in the [lenient read](#lenient-read) and in
  [model sets](#model-message-sets).

### Computed fields

> **Since: 0.5.0**

A schema field may be written **`computed by`** an expression, as a field of a [script record](Language.md#records-and-custom-types)
is: a value derived from the other fields, which is never encoded and never read from a document. Rules that both a server
and its clients need, in different languages, are written once in the schema.

```gess
schema :SoundMade as {
  energy: :Quantity(J) between 0J and 1MJ step 1J
  duration: :Quantity(s) between 0s and 60s step 1ms
  sources: :List(:SoundSource) max 8
  power: :Quantity(W) computed by
    0W when duration <= 0s,
    otherwise energy / duration
  signature: :Quantity(W) computed by sources[:sum s => s.power]
  loud: :Boolean computed by power > 50W and not (duration = 0s)
}
```

- **The expression** is a subset of GES expressions with their spellings and precedence, so the same text means the same
  in a script record: number, percentage and quantity literals, `true`, `false`, file constants, lets, the fields of the
  record and of its schema fields (`main.power`), stored and [computed](#computed-field-order), `+ - * /`, unary `-`, `abs`,
  `< <= > >= = <>`, `and`, `or`, `not`, `value when condition, …, otherwise fallback`, `min of a and b …`,
  `max of …`, `clamp x between a and b`, `default`, `has value`, and over a list field `[:count]`, `[:sum]`,
  `[:sum item => value]` and the [counts and tests with a condition](#computed-selectors) `[:count item where condition]`,
  `[:any item where condition]` and `[:all item where condition]`; [spatial values](#computed-spatial-values) add their constructors, parts and arithmetic, and
  [tags and handles](#computed-comparisons-of-tags-and-handles) their comparisons with tag literals such as `#boss`, and
  [date and time values](#computed-date-and-time) their comparisons and numeric parts. A line
  break may follow an operator, a keyword, a comma or `by`.
- **Functions and powers** (*Since: 0.5.0*) are those of GES with its spellings: `sqrt` or `√`, `cbrt` or `∛`, `sin`,
  `cos`, `tan`, `asin`, `acos`, `atan`, `exp`, `ln`, `floor`, `ceil`, `truncate`, `round half even`, `round half up`,
  `round half down`, `rad` and `deg` before their operand, as `sqrt area` or `sqrt (a * a)`; `atan2(y, x)` and
  `hypot(x, y)` or `hypot(x, y, z)` with arguments; and the power `x ^ y`, `x²` and `x³`. A power binds tighter than unary
  minus, so `-x ^ 2` is `-(x ^ 2)`, and `a ^ b ^ c` is `a ^ (b ^ c)`. An operand that starts with `(` right after a
  function or `abs` is its whole operand, and the function is then the base of a power as in GES: `sqrt(x) ^ 2` is
  `(sqrt x) ^ 2` and `floor(x)²` squares the floor, while `sqrt x ^ 2` is the root of `x ^ 2`. A
  power sign belongs to a literal where it completes a unit, as in `16m²`, and is a power otherwise, as in `2²` or `2s²`.
  Likewise a `*` after a unit letter and a parenthesized part after `/` belong to a literal where they complete a unit,
  as in `5N*m` or `4J/(kg*K)`, and are a product or a quotient otherwise, as in `5m*x` or `6J/(2kg)`.
- **Names in backticks** (*Since: 0.5.0*). A name that GES reserves, such as `length`, `e`, `pi` or `on`, names a
  field or let only in backticks, as `` `length` / 2 ``, since a script record reads the plain word differently: `e` is
  Euler's number there. Without backticks it is `schema.invalidExpression`. Backticks are spelling only: the field is the
  same, the [canonical form](#canonical-form) writes its plain name, and a field may be declared `length` without them.
- **Types and units are checked at binding.** Each operand is a Number with a unit, a Percentage or a Boolean, and the
  operations take the [same-unit and derivation rules](Language.md#quantities): `energy / duration` gives watts, `2N + 3J`
  is `schema.unitMismatch`. A percentage scales a number on its left (`x + 10%` is `x * 1.1`) or combines with another
  percentage; on the left of a number it is `schema.invalidExpression`. The expression gives exactly the field's type and
  unit. The field is a `:Number`, `:Quantity`, `:Percentage` or `:Boolean` without constraints, a Number or Quantity
  written [`integer`](#computed-integers), or a [spatial value](#computed-spatial-values) without an axis block or `max`, never a `key`, and takes no `default`.
  A function reads a number or a percentage, whose ratio it takes, and gives a number: `sqrt` and `cbrt` give
  the root of a unit that is a square or cube in the derivation table (`sqrt` of `m²` is `m`), and of another unit, such
  as `m` or `m³` for `sqrt`, they are `schema.unitMismatch`; `sin`, `cos` and `tan` read radians as a plain number or
  degrees as `°`; `asin`, `acos`, `atan`, `exp` and `ln` read plain numbers, and the inverse functions and `atan2` give
  plain radians, which `deg` turns into `°` and `rad` back; `atan2` and `hypot` take arguments of one unit, which `hypot`
  keeps; rounding keeps the unit. A quantity's power takes a literal exponent, which gives the unit of the result from
  the derivation table (`side²` of `m` is `m²`); an exponent has no unit. Every other unit is `schema.unitMismatch`.
- **Values follow the virtual machine.** Integers stay exact Int64 values and fall back to binary64 on overflow, a binary64
  result that is whole within Int64 becomes an integer, `/` divides in binary64, `0 / 0` is nothing and `1 / 0` infinite,
  `=` compares within two ULPs, `and` and `or` are three-valued, an absent optional field is nothing, and a condition passes
  only when it is true. As in scripts, `and`, `or`, `default` and a choice evaluate an operand only when the ones before it
  do not decide: a false left side of `and`, a true one of `or` and a left side of `default` with a value skip the right
  side, and a choice evaluates only the value it picks. The runtimes and generated code skip it too; only a literal, which
  costs nothing, may be passed along. The value is then converted to the field's type as a record converts it: a Percentage takes a
  finite number as its ratio and is nothing when infinite, and a Boolean is `true` only for true, so a computed Boolean is
  never absent and is not `optional`. A required one that gives nothing, such as `0 / 0`, reads as NaN in generated code.
  A function of nothing is nothing, and one without a value is NaN, which is nothing without making the field absent: the
  root of a negative number, `ln` of one, `asin 2` or `sin` of an infinity. Rounding gives an integer, saturated at the
  bounds of Int64. `ln 0` is `-infinity`, `atan2(0, 0)` is `0`, and the square root of `-infinity` is `infinity`, as the
  power 0.5 that it is gives.
- **Square roots are exact, the other functions are not** (*Since: 0.5.0*). `sqrt`, `√` and a power with the
  exponent 0.5 give the correctly rounded square root, so their bits are the same on every platform and in every port, as
  the bits of `+ - * /`, rounding, `rad` and `deg` are. Trigonometry, `exp`, `ln`, `cbrt` and other powers come from the
  platform's math library, as they do in [scripts](Semantics/Numbers.md#transcendental-functions): the runtimes and the
  generated code give the bits of the virtual machine on the same platform, but a value may differ in its last bits
  between platforms, such as a server and its clients. A computed Boolean or choice that compares such a value near a
  boundary, such as `inCone: :Boolean computed by bearing < 30°`, can then come out differently on both sides; a
  classification that both sides must agree on belongs in a stored field, which one side computes and sends.
- **An absent field is handled where it is read.** A required computed field that would give nothing because an optional
  field it reads is absent is `schema.computedMayBeAbsent`: mark it `optional`, guard the read with `has value`, or give a
  fallback with `default`. `x has value` proves `x` and each record on its path present on the right of `and` and in the
  value its `when` condition selects, so `x * 2 when x has value, otherwise 0` and `x has value and x > 1` are required
  fields; a guard on another field proves nothing. NaN, such as `0 / 0`, is no absence and stays allowed. A computed Boolean
  is never optional, so it guards or falls back. `has value` of a field that is never absent is allowed and simply true;
  schemas report errors, not notices, so it gives none.
- <a id="computed-comparisons-of-tags-and-handles"></a>**Tags and handles are compared** (*Since: 0.7.0*). A Tag
  field of a closed set (`:Tag(#a, #b)` or a set named by `tags`, see [Declarations](#declarations)) and a [handle](#handles) field are read only by `=`,
  `<>` and `has value`, as in `kind = #boss`, `kind = rank` or `owner = viewer`. Tags compare their names; handles
  compare their type and identity and ignore the version, as handle equality does in GES, so a viewer `@Profile:4~9` equals
  the owner `@Profile:4`. An absent operand gives nothing, which the three-valued `and` and `or` take as in scripts:
  `(isPublic or owner = viewer) default false` is true for a public card without a viewer and false for a private one.
  Binding rejects with `schema.invalidExpression` what a script would only answer with false or nothing: another
  operator, a tag compared with another type or a handle with a handle of another type, two tag sets that share no tag, a
  tag literal that is no member of the other side's set, and a tag or handle as a value of a choice or a side of
  `default`; compare first and fall back on the Boolean. An open tag (`:Tag`, `:Tag max n`) or a text stays unread.
- **`self` and `party`** (*Since: 0.7.0*) read the entry and the party in the
  [visibility rule](Network.md#visibility-rules) of a network's `owns` route: `self` is the entry's handle and
  `party.viewer` a [party value](Network.md#party-values) of the network. Both words are reserved in every computed
  expression, so a field named `self` or `party` is read in backticks there, as `` `party` ``; outside a visibility
  rule `self` and `party.name` are `schema.invalidExpression`, and a bare `party` without `.name` is too. A rule also reads the
  [meta members](Network.md#visibility-meta-members) `.@root`, `.@id` and `.@part` of a handle, written as in scripts;
  elsewhere they are `schema.invalidExpression`.
- **A sum adds from left to right**, starting with its first element; an empty list gives the integer 0, which the field's
  type gives its unit. That 0 has no unit, so a sum of quantities or percentages stands alone, as the expression, a value of
  a choice or a side of `default`; inside arithmetic it is `schema.invalidExpression`. A sum or count reads a list that is
  no optional field and lies in none. Within a projection, an aggregate without a variable reads a list of the element, as
  in `steps[:sum s => s.notes[:count]]`, the element itself where it is a list, as in `rows[:sum row => row[:sum]]`, or a
  list of the record, as `notes[:sum]`; a second variable, as in `s.notes[:sum n => n * 2]`, is
  `schema.invalidExpression`.
- <a id="computed-selectors"></a>**Counts and tests with a condition** (*Since: 0.7.0*).
  `steps[:count step where step.active]` counts the elements whose condition is true, `steps[:any step where step.active]`
  tells whether there is one, and `steps[:all step where step.active]` whether every element is one. They are those of
  [scripts](Language.md#iterator-backed-selectors): a condition that gives false or nothing, such as a comparison with an
  absent optional field or with `0 / 0`, does not pass, so an element without `extra` is not counted by
  `[:count s where s.extra > 2]` and makes `[:all s where s.extra > 2]` false. `:any` stops at the first element that
  passes and `:all` at the first that does not. Over an empty list the count is 0, `:any` false and `:all` true. A count is
  a whole number without a unit and the other two are Booleans; none of them is ever absent, so a condition may read
  optional fields without a guard. The condition is a Boolean expression, anything else is `schema.invalidExpression`;
  it reads the element and the record as the projection of a sum does, and the list and the variable follow the rules of a
  sum above, so `rows[:count row where row[:count] > 1]` counts the long rows, and a variable named as a field of the
  record is `schema.duplicateName`. Schemas have no `:filter`, whose list could only be counted or
  tested: `steps[:filter s where s.active][:count]` is `schema.syntax`, and `steps[:count s where s.active]` says it. The
  points of a Poly take `[:count]` alone.
- <a id="computed-integers"></a>**Integers** (*Since: 0.7.0*). `:Number integer computed by` and
  `:Quantity(u) integer computed by` promise whole numbers: binding proves that the expression gives one within Int64
  whatever the fields hold, so the virtual machine stays in its exact Int64 values, generated code gives the property an
  [integer type](#integer-types), and a [`type at`](#dependent-fields) value at the field is whole. The word changes no
  value. Without it a computed number stays what it was, however whole its expression is. Whole are
  - a whole literal, let or constant, with its value as the range;
  - a stored `integer` field with the range it declares, which is all of Int64 without one or where a parameter is a bound,
    and an `integer` element likewise;
  - a computed `integer` field with the range proven for it, in either order of declarations;
  - a count, with or without a condition, from 0 to the `max` of its List or Poly, or to 2147483647 without one;
  - a `sum` of whole elements or a whole projection, from 0 to that count times the element's bounds, so that the sums on
    the way count too;
  - `+`, `-` and `*` of whole numbers, the unary `-` and `abs`, whose bounds must lie within Int64;
  - `min`, `max`, `clamp`, a choice and `default` with whole values, with the range that covers what they may give.

  Everything else is `schema.invalidExpression` at the part that is not whole: a division, a percentage, a fraction, a
  power, a function, rounding included, the length of a Vector, and a field or computed field without `integer`. A part
  whose bounds may leave Int64, such as `n + 1` of a field without a range, is the same error at that operation; a range on
  the field it reads repairs it. Conditions of a choice and of a count read any type. Only ranges are compared, so
  `n - n` of a field without a range is refused too. A field may be `integer optional`.
- <a id="computed-field-order"></a>**Order.** Of its own schema a computed field reads the stored fields and the computed
  fields declared before it; naming a later one is `schema.invalidExpression`. Of another schema, on a path or through an
  element, it reads every field, whatever the order of declarations and files. Through a [recursive List](#recursion) the
  elements hold the computed fields of the same schema, and it reads those that do not lead back to itself, also later ones:
  with `below` computed by `children[:sum c => c.size]`, `size` may stand behind `below`, but not read it. A computed field
  that needs itself this way is `schema.cycle` at the name that closes the cycle. A `with` takes the computed fields of its
  schema where it stands, checked against the fields of the schema that takes them, with the lets and constants of where they were written; `without` may
  leave one out, and leaving out a field one reads is `schema.unknownName`. `all optional` makes a taken number optional.
- **Not encoded.** The wire, deltas, the largest encoding and the binding hash ignore computed fields, and a document that
  sets one fails with `document.unknownField`. Decoding a [value](#record-values) adds them, as does the host to a
  [resolved handle state](HostRuntime.md#handles) (*Since: 0.7.0*), encoding ignores them, and they belong to the [canonical form](#canonical-form) and the schema hash, since both sides derive the same values.
- **Not included:** the vector and point functions of GES other than `abs`, such as `distance`, `dot`, `normalize`,
  `cross` or `angle between`, and the functions `:geometry.*` of boxes, discs and polygons, such as `contains`; `wrap
  degree` and `chance`; the index of a tag in its set, which a script cannot compute; text and open tags; and functions with parameters,
  such as a bearing at a given time, which are a possible next step.

The rules come from the virtual machine, which is the reference: `scripts/test-computed-fields.py` turns every corpus record
with computed fields into a script record and requires both virtual machines to print the bits that the value paths of both
runtimes and the generated code of both languages give, within the ULPs a corpus case allows for the functions of the
platform's math library; date and time fields become script record fields of the same type, constructed from their text.
It leaves out records with spatial values; the corpus suite `runtime.computed-spatial-records` runs their expressions as script
records on both virtual machines instead.

#### Computed spatial values

> **Since: 0.5.0**

A computed field may be a `:Vector`, `:Point`, `:Box`, `:Disc` or `:Poly`, with or without a unit, such as the extent of a
map that a server and its clients both need:

```gess
schema :Ground as {
  arena: :Arena
  size: :Vector(m) computed by
    :Vector(x: (arena.columns - 1) * arena.spacing, y: (arena.rows - 1) * arena.spacing, z: 0m)
  bounds: :Box(m) computed by :Box(lower: :Point(x: 0m, y: 0m, z: 0m), upper: :Point(x: size.x, y: size.y, z: 0m))
  area: :Quantity(m²) computed by size.x * size.y
}
```

- **Values.** A Vector or Point has three binary64 components, as in a script: a whole number becomes binary64, a component
  that is NaN, such as `0 / 0`, makes the whole value nothing, and a zero is +0. A Box, Disc or Poly is the geometry
  library's value: a box orders its corners, a disc keeps its radius's magnitude, and a polygon keeps its points in order,
  also off the plane z = 0, which makes it invalid as the runtime's `GesPoly` is. Every part of one value has one unit, the
  field's.
- **Constructors**, with the spellings of scripts: `:Vector(x: a, y: b, z: c)` and `:Point(...)` take their components as a
  labeled run without gaps or as two or three positional ones, and an omitted component is the integer 0 in the unit of the
  others, so `:Vector(x: a, y: b)` lies in the plane; `:Vector()` is the unitless zero. Each component is a number of one
  unit; a percentage, Boolean or spatial value is `schema.invalidExpression`, a component of another unit
  `schema.unitMismatch`. `:Box(lower: p, upper: q)` takes two corners, `:Box(center: p, size: v)` a centre and a size and
  spans half the size to each side; `:Disc(center: p, radius: r)` takes a centre and a radius, `:Disc(radius: r)` a radius
  around the origin. `:Poly(points: [p, q, …])` takes at least one point, `:Poly(points: list)` a list field of Points, and
  `:Poly(points: list[:select item => point])` projects each element of a list field to a point, which reads the list as a
  sum does. Another set of labels is `schema.invalidExpression`, parts of different units `schema.unitMismatch`. Any part
  that is nothing makes the value nothing.
- **Parts.** `.x`, `.y` and `.z` read a component of a Vector or Point; a Box has `.lower`, `.upper` and `.center` (Points)
  and `.size` (a Vector); a Disc has `.center` and `.radius`; and `shape.points[:count]` counts a polygon's points. Parts
  read stored fields, earlier computed fields and any spatial expression, as `around.size.x`. A part that is NaN, such as a
  corner of a box whose infinite centre and size cancel, is nothing; another name is `schema.unknownName`.
- **Arithmetic** follows the virtual machine: vectors add and subtract, `point + vector` and `point - vector` move a point,
  `point - point` gives a vector, and a vector times or divided by a number takes the product or quotient unit
  (`size / 2s` of `m` is `m/s`), or by a percentage scales it and keeps its unit. The scalar must be finite and a divisor
  also not zero, else the value is nothing. `-vector` negates it, and `abs vector` is its length in its unit: the correctly
  rounded square root of `x * x + y * y + z * z`, added from left to right, so its bits are the same everywhere, and it
  overflows to infinity where a square does, unlike `hypot`. A point does not scale or negate, and spatial values are not
  compared; such an expression is `schema.invalidExpression`.
- **Choices, fallbacks and absence** take spatial values of one type and unit, as numbers do: `p + d when d has value,
  otherwise p`, `p + d default p`. A required spatial field that may read an absent optional field without a guard is
  `schema.computedMayBeAbsent`.
- **Canonical form.** Constructors, parts and spatial arithmetic have a prefix form, such as `(vector (field a) (field a)
  (quantity meter 0e0))`, `(boxAround …)` or `(part x (field size))`, and the field's type keeps its unit, as `computed v
  Vector(meter)`.

#### Computed date and time

> **Since: 0.7.0**

A computed field reads [date and time](#date-and-time) fields as a script reads [date and time values](Semantics/Time.md):
it compares them and takes their numeric parts, such as the day a task is due and whether it is late:

```gess
schema :Task as {
  due: :Date
  done: :Date optional
  estimate: :Duration exact
  spent: :Duration exact
  dueDay: :Number integer computed by due.month * 100 + due.day
  weekday: :Number integer computed by due.weekday
  late: :Boolean computed by done has value and done > due
  overrun: :Boolean computed by spent > estimate
}
```

- **Comparisons.** `< <= > >= = <>` compare two values of one type in the order of their counts, as in
  [scripts](Semantics/Time.md#comparison); `=` and `<>` compare Durations by their parts. Ordering two Durations needs both
  in the `exact` form, which binding decides: a field declared `exact` is, and a choice or `default` of Durations is
  exact when all its values are. Values of different types, and an ordering of Durations that may hold months or days, are
  `schema.invalidExpression`. An absent operand gives nothing, as for numbers.
- **Parts** are the numeric [parts](Semantics/Time.md#parts) of each type, whole numbers with fixed ranges that a computed
  [`integer`](#computed-integers) reads: `year` and `weekYear` 1 to 9999, `month` 1 to 12, `day` 1 to 31, `weekday` 1 to 7
  (Monday is 1), `dayOfYear` 1 to 366, `week` 1 to 53, `hour` 0 to 23, `minute` and `second` 0 to 59, `millisecond` 0 to
  999, a YearMonth's `days` 28 to 31, an Instant's `epochMilliseconds` and a Duration's `months`, `days` and
  `milliseconds` within the bounds of their type. A DateTime has the parts of a Date and of a Time. A part of an absent
  value is nothing. `iso`, a DateTime's `date` and `time` and the `start` and `end` of a YearWeek or YearMonth are no
  numbers and are `schema.invalidExpression`; another name is `schema.unknownName`.
- **Choices, fallbacks and absence** take values of one type, as numbers do, and `has value` reads them: `(start default
  due).dayOfYear`. A required field that may read an absent optional field without a guard is `schema.computedMayBeAbsent`.
- **Not included:** a computed field of a date and time type, arithmetic, offsets, `min`, `max`, `clamp` and sums of date
  and time values, which are `schema.invalidExpression`, and the current time: `:host.now()` is no expression of a schema
  (`schema.syntax`), since both sides must derive the same value.
- **Canonical form.** A part is `(part year (field due))`, a comparison `(less (field due) (field done))`, as for numbers.
- **Generated code** compares the counts of the runtime's types and converts the parts to binary64 where the bits provably
  match, and holds the values as the runtime's optional types in the dynamic form, as for spatial values. TypeScript reads
  `weekday`, `dayOfYear`, `week`, `weekYear` and `days`, which its classes hold no getters for, through the entry point
  `@gameeventscript/runtime/time`; the [schema value codec](PublicApi.md#typescript) evaluates such fields once that entry
  point is imported.

### Fixed lists

> **Since: 0.7.0**

`:List(T) exactly n` is a List of exactly `n` elements, such as the four wheels of a vehicle or the slots of a
loadout; `max n` bounds a List from above only. Both are one concept: a bounded List, whose bound is written like a
`max`, as a whole number or a let.

```gess
schema :Loadout as {
  let slots be 4
  wheels: :List(:Number between 0 and 1 step 0.01) exactly 4 default 1
  weapons: :List(:Tag(#none, #laser, #rail)) exactly slots default #none
  marks: :List(:Text max 16) exactly 2
}
```

- **Default.** A fixed List's `default` is the element that fills it: a literal or record default of its single
  element type, checked as that type's own default would be, as in `default 1` above; a union element takes none. A
  value or document that leaves the field out gets `n` copies of it, and a shorter List is filled at its end; a
  generated [model](#model-types) fills it the same way, when it is created and when it reads a value that leaves the
  field out, for a tag default too. `[]`
  on a fixed List of anything but Lists is `schema.invalidDefault`, as is any other default.
- **Without a default** a value or document gives all `n` elements. A shorter List is `wire.tooShort` when it is
  encoded and `document.outOfRange` when a document is checked; a longer one is `wire.tooLong` and
  `document.outOfRange`, with or without a default.
- **Wire.** A fixed List writes its `n` elements without a count, so `exactly 4` of a quantized element costs four
  elements and no count bits. A typed writer begins it with exactly `n` elements; a decoder reads `n`. Its
  [delta](#deltas) is its full encoding, as for other Lists without a key.
- **Restrictions.** `exactly` takes no `depth`, since a recursive List ends empty at its depth, and its element is no
  [keyed](#keyed-lists) schema, whose delta form removes and adds elements; both are `schema.invalidConstraint`.
- **Script records** spell the same type in a [record field](Language.md#records-and-custom-types) and fill it from
  their `default` the same way.

### Untrimmed text

> **Since: 0.7.0**

A Text often comes from a person who types it into a field, and the white space at its ends is an accident there. A
[network](Network.md#trimmed-text) that says `trim text from client` declares that for every Text its client sends.
`untrimmed` marks the Text types for which it is none, such as a chat line or a part of a longer text:

```gess
wire message Chat(text: :Text max 128 untrimmed)
wire message Rename(name: :Text max 24)

network :Game as {
  trim text from client
  client sends Rename reliable
  client sends Chat reliable
}
```

- **`untrimmed`** stands once, after `max` and before `path in`, `name in` and `argument of`, wherever a Text type stands: in
  a field, an argument, a List element, a Map value, an alternative and a [named type](#declarations). It may start a line
  like every [clause](#clauses-across-lines); with `:` after it there, it is the next field's name. `trim` and `untrimmed` are
  no reserved words.
- **The declared type decides.** A field of a named type has the mark of the Text the name stands for, also through several
  names; its use takes no `untrimmed` of its own.
- **It constrains nothing.** Every Text is valid with and without the word, and bytes, quantization, deltas and
  [content hashes](#content-hash) are the same. Only the [canonical form](#canonical-form), and with it the schema hash of a
  schema that uses the word, names it. Without a network that trims, the word has no effect and is no error.
- **Ids are never trimmed**, so the id or part of a handle type takes no `untrimmed` in place: that is
  `schema.invalidHandle`. A named type with the word may be an id; the word changes nothing there.
- On any other type, twice or at another place `untrimmed` is `schema.syntax` at the word.

**Trimming** removes the [white space](Semantics/Text.md#white-space) at both ends of a Text. White space inside stays, and a
Text of only white space becomes the empty Text. `GesSchemaValues.TrimText` (Swift `trimText`, TypeScript
`GesSchemaEncoder.trimText`) does it and returns its argument when there is nothing to remove. A form calls it when it takes
over what was typed into a field whose type is not untrimmed, so that the form shows the Text the server will hold, and a
length check or a comparison sees that Text. The schema description tells the mark as `IsUntrimmed` of a type and the
network's line as `TrimsText`.

### Recursion

> **Since: 0.5.0**

A schema cannot hold itself, except through one recursive List: `units: :List(:Loadout_Bind) max 16 depth 3` in the
schema `:Loadout_Bind` holds records of that schema, which hold such a List in turn, so that at most `d` records of the
schema nest in each other where `d` is the `depth`. A tree of binds needs one schema instead of one per level.

- **Where.** `depth` stands only on a List that is the single type of a field and whose element is the schema that
  declares the field: alone, or as the one schema alternative of a union whose other alternatives are scalars, as in
  `units: :List(id: :Text max 64 | bind: :Loadout_Bind) max 16 depth 3`, where a document writes a unit as its id alone or
  as a bind. A scalar holds no schema and no elements, so no List, Dice or Poly. Anything else, such as a second schema
  alternative, a second recursive List in a schema, and a depth of 1, which would leave the List always empty, are
  `schema.invalidConstraint` at `depth`. Every other reference cycle stays `schema.cycle`, and a List
  of the schema itself without `depth` is such a cycle. The depth belongs to the [canonical form](#canonical-form) and the
  hash; a model List may have no `max`, but `depth` still follows it.
- **Levels.** Binding unrolls the recursion: the outermost record of the schema is level 1, and each record in the List
  is one level deeper. Below the depth the List is an ordinary List of its `max`. At the depth it holds no record and no
  other alternative either: it is always empty, takes no bits, has no element and counts toward no list nesting. Each level above it nests one list
  further, so [lists nest at most 4 levels](#rules) bounds the depth together with the other Lists around it, and the
  [largest encoding](#largest-encoding) follows from `max` and `depth` as for any List.
- **Deeper data.** A record in the List at the depth is deeper than the depth: writing fails with `wire.tooDeep` at the
  List's path, with the detail `deeper than depth <d>` in its message, such as
  `wire.tooDeep at 'root.units[].units[].units': deeper than depth 3`, and a document check with `document.tooDeep` at
  the List, whose message also names the depth. Data cannot be deeper, since a decoder reads nothing there. In a union
  element, too, a document check reports `document.tooDeep` at the List where the depth runs out, not
  `document.fieldType` at the union elements around it: a union whose alternatives all fail and one of them only for
  data deeper than a depth reports that failure. *Since: 0.7.0 — the position in a union.*
- **Taken by `with`.** Where [`with`](#declarations) copies a recursive List into another schema, it is an ordinary List
  of the declaring schema there, whose records nest up to the depth below it. The copy counts as a reference to the
  declaring schema, so a schema that holds it inside the declaring one forms a cycle.
- **Keys and deltas.** A recursive List of a schema with a key is a [keyed list](#keyed-lists) at every level but the
  deepest, which holds nothing and never changes. A delta descends through the levels like through any nested record.

Unrolling keeps the wire format: a recursive record is encoded as if each level had its own schema, and readers and
writers need no stack beyond their running lists. In generated code the item type of a union element takes the level of the
record that holds the List, and the schema alternative's nodes follow the union's other alternatives, so that those keep
their offsets at every level. Only self-recursion is supported, because a schema that holds one
recursive List has one level to count, and generated code of all other schemas stays as it is. A recursion through
several schemas or with several Lists would need a level per path, which no known use requires.

### Packed schemas

> **Since: 0.5.0**

`packed` before `schema` declares a record of fixed width that generated code holds as one machine word. It may follow
[roles](#roles) and is no role itself:

```gess
wire(map) model(map) packed schema :MapPoint as {
  height: :Number integer between 0 and 4095
  surface: :Number integer between 0 and 15
  moisture: :Number integer between 0 and 15
  flags: :Flags(#impassable, #blocksLineOfSight, #indestructible, #reserved)
}

wire(map) model(map) schema :MapTrack as { points: :List(:MapPoint) max 1000000 }
```

- **Fields.** A packed schema holds only fields of a fixed width: an `integer` or stepped number with literal or constant
  bounds and without `delta within`, a `:Boolean`, a closed `:Tag` or tag set, `:Flags`, or another packed schema. Every
  other field is `schema.packedField` at its type, an `optional` field or `key` at the field, and a computed field at its
  name; unions and parameters are not allowed, since either would change the width.
- **Width.** The bits are the sum of the fields' [encoding widths](#field-encodings), at most 64, else
  `schema.packedTooWide` at `packed`. `packed(n)` declares the word of `n` bits, which must hold them, and plain `packed`
  takes the smallest of 8, 16, 32 and 64 that does. An abstract schema is not packed (`schema.syntax`).
- **Bit layout.** The word holds the fields from its least significant bit in declared order, a nested packed schema as its
  own bits: exactly the bits of the record's [wire encoding](#records). The word written in little-endian byte order is
  therefore the record's wire bytes, padded with zero bits to whole bytes; bits above the fields are zero. A packed root
  encodes in `ceil(bits / 8)` bytes.
- **Everywhere else** a packed schema is an ordinary schema: the same wire format, [defaults](#defaults), document form and
  [record value](#record-values) for scripts. Its [delta](#deltas) is a change bit and, when the word differs, the word.

Packed records exist for dense data such as maps of millions of points: [generated code](#tools) stores a `:List` of them as
one array of words, which reads and writes a word at a time.

### Handles

> **Since: 0.7.0**

A handle refers to an object that lives outside the host, such as a drone in the simulation, a contact on the radar or
a unit definition in a repository. A handle type names the schema of the object's state and the form of its identity:

```gess
schema :DroneState as { x: :Quantity(m) between -200m and 200m step 0.05m, y: :Quantity(m) between -200m and 200m step 0.05m }
schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
schema :Composition as { name: :Text max 64, slots: :Number integer between 0 and 16 }
schema :Source as { text: :Text }
schema :UnitSlot as { weapon: :Text max 32 }

handle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision
handle @Target of :Contact with id :Number integer between 0 and 65535
handle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)
handle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)
handle @UnitFile of :Composition attached to @Repository with part :Text max 256
handle @UnitSlot of :UnitSlot attached to @Unit with part :Number integer between 0 and 15

wire schema :Sighting as { target: @Target, seen: :List(@Target) max 16, unit: @Unit~ optional }
model schema :Memory as { lastSeen: :Map(@Target → :Contact) max 64 }
```

A line break or a comment may precede each clause. The forms the clauses replace, the `as { id: ..., version: ... }`
block, `composite @Root`, `:Store(@Type)` as state and the version types `:Nothing`, `:Number integer`, `:Hash(...)`
and `:ContentHash`, are `schema.syntax`, with a message that names the new form.

**Identity.** A handle type names its objects in one of four forms:

- `with id <type>`: by an id of its own;
- `attached to @Root [with part <type>]`: as a part of a root object;
- `keyed by @Root [with part <type>]`: by a root object's id and a part, as an object of its own;
- `leases @Root idle <time> [grace <time>]`: by a root object's id, as the [lease](#leases) on that object. *Since:
  0.7.0.*

An id or part is an `integer` Number with a closed range or a Text with `max`; its bounds are literals or file
constants, never lets or parameters, since a handle type is no schema. It may also be a [named type](#declarations) whose
single alternative is such an id, also through other named types: `type :Username as :Text max 24` allows `with id
:Username`. The id is then that alternative written in place, with the same canonical form, hash and encoding; a named
type of several alternatives or of another type, a tag set or any other name is `schema.invalidHandle`.
*Since: 0.7.0 — named types.* An id, though not a part, may also be a List or a schema, for an
[id of several values](#ids-of-several-values). Ids are unique per handle type, not across
types: `@Drone` 3 and `@Target` 3 are different handles. A type with a root has no id of its own, and a type with
`with id` has no root.

**Versions.** `versioned by` says which state of the object a handle means:

| Clause | Meaning | Value |
| --- | --- | --- |
| none | the type has no versions; every handle means the current state | none |
| `versioned by revision`, `versioned by revision max n` | a revision the owner counts, ascending with each change, from 0 to `n` or unbounded | a Number |
| `versioned by hash(#sha256)`, `versioned by hash(#sha1)` | a hash the owner computes over its own representation, such as a Git commit | Bytes of 32 or 20 |
| `versioned by hash(#ges)` | the [content hash](#content-hash) that GES computes over the state | Bytes of 32 |

A handle value carries a concrete version or none. A field, argument or element of type `@Name` carries the identity
only; `@Name~` carries the identity and a version and exists only for a type with a version, otherwise it is
`schema.invalidHandle`. `@Name~` is what a recording or a launch pins down; `@Name` follows the object.

**Attached.** `handle @UnitFile of :Composition attached to @Repository with part :Text max 256` declares a handle that
addresses one part of a root object: a file in a repository, a slot of a unit. Its identity is the root's identity and
the part; it has the root's version and no version of its own, so `versioned by` is `schema.syntax`, and `@UnitFile~`
exists exactly when `@Repository` has a version and carries the root's version. Without `with part` it is one object
per root, such as the enemy view of a bot: its identity is the root's id alone and its version the root's. Its handles
are those of its own type, never equal to its root's handles; a part-less attached type is written on the wire and in
its text form like a type `with id`, with the root's id and version ([Language](Language.md#handles)).

**Keyed.** `handle @Stats of :Brain keyed by @Enemy with part :Number integer between 0 and 9 versioned by revision`
declares objects of their own that a root's id and a part name: their identity is the root's id and the part, without
the root's version, and they have their own version, lifetime, owner and source. `@Stats~` exists exactly when
`@Stats` has a version. Without `with part` a keyed type has one object per root id.

A type's root is a handle type `with id`: a root that has a root itself, attached, keyed or a lease type, is
`schema.invalidHandle`. Every form compares and orders by type first, then by the root's id and then by the part, so
handles of different types are never equal ([Language](Language.md#handles)).

**Stateless types.** A type without `of`, such as `handle @Repository with id :Text max 64 versioned by hash(#sha1)`,
names objects whose state GES never reads. It stands everywhere another handle type may, but has no projections, no
content hash and no store: `versioned by hash(#ges)` and a projection of it are `schema.invalidHandle`, and a state
read in a script is a compile error that names the missing `of` ([Language](Language.md#handles)). The id of a root
handle is a logical name, which only the host interprets: `@Repository:content` names a source, not a path or address.
A [store](Documents.md#reading-from-handles) is read from such root handles with the paths of their root files.

**State.** The state schema is a declared, non-abstract schema; it may be a field type elsewhere too. Its fields may have any
name, since a script reads the handle's own data through [meta members](Language.md#handle-meta-members). Handle types take
no role; a handle type is reached by the schemas that name it. The state schema is not part of a handle's
[canonical form](#canonical-form), so changing it does not change the hash of a wire schema that sends handles.

**Uses.** A handle type may stand as a field, argument or List element type, as a union alternative
(`subject: @Drone | @Target`) and as the key type of a Map, `:Map(@Name → T)`, whose values are of the union `T`.
`@Name` beside `@Name~` in one union is `schema.invalidUnion`. A Map key is one handle type without `~`, else
`schema.invalidHandle`. A handle field cannot be a `key`. A handle Map is encodable with `max`, which counts entries;
without it, it is document-only.

**Attached types inside their root.** An attached field reached from the state schema of its own root, such as a
`:List(@UnitSlot)` inside `:Composition`, would repeat the root's identity in every element. A relative encoding that
sends only the parts is an open point; until it is specified, such a field is `schema.notEncodable`, while document
checking accepts it.

**Change policy.** *Since: 0.7.0.* Two clauses after `versioned by` tell the owner how to treat
[change requests](HostRuntime.md#change-requests) to the type, in this order:

| Clause | Meaning |
| --- | --- |
| `conflicts reject` (default) | a request whose base no longer matches the owner's value on any path is rejected whole with `#conflict` |
| `conflicts keep`, `conflicts keep max n` | such a request is parked: nothing applies, and one `@Conflict` entry per conflicting place keeps both values, at most `n` (default 64) entries of the type |
| `without overwrite` | a request that may undo another writer's change without a base, `transaction overwrite` or `remove all`, is rejected with `#overwriteForbidden` |

`n` is an integer literal from 1 to 2147483647, else `schema.invalidHandle`; `max` after `conflicts reject`, any other
policy word and a clause out of order are `schema.syntax`. The clauses are owner policy only: they are part of no
[canonical form](#canonical-form) or hash, and two declarations that differ only in them describe the same type on the
wire. An [internal store](Language.md#internal-stores) declared in a `.ges` source has no such clause; there it is
`parse.syntax`.

**Removal policy.** *Since: 0.7.0.* The last clause of a `keyed by` type, after the change policy, says what happens to
the entries of a root when a transaction removes it from the [host's own storage](HostRuntime.md#entries-and-their-root):

| Clause | Meaning |
| --- | --- |
| `on remove keep` (default) | the entries stay; their ids name nothing until the root is created again |
| `on remove cascade` | the entries are removed with the root, every part of it, in the same commit |
| `on remove restrict` | a transaction after which such an entry stays without its removed root is rejected whole with `#missingRoot` |

```gess
handle @Inventory of :Inventory keyed by @Account versioned by revision on remove cascade
handle @Invoice of :Invoice keyed by @Account with part :Number integer between 0 and 9999 on remove restrict
handle @AuditLog of :AuditLog keyed by @Account on remove keep
```

Under `cascade` and `restrict` an entry also needs its root to be created. Any other word and a clause out of order are
`schema.syntax`. The clause on a type `with id` or `attached to` a root, whose entries always go with it, and `cascade` or
`restrict` when the type or its root has no state are `schema.invalidHandle`, at the clause. Like the change policy it is
owner policy only: it is part of no canonical form, hash, layout or encoding. A host that does not keep both types in its
own storage treats every policy as `keep`. Since a root has no root itself, a removal never reaches further than one level. An
[internal store](Language.md#internal-stores) has no such clause, and its entries stay.

<a id="leases"></a>**Leases.** *Since: 0.7.0.* `leases @Root` declares the *lease type* of a root, whose entries say who works on
an entry of the root: one lease per entry, named by the root's id, with the record that the application gives its holder as
state. The application names the type and the record, and GES adds no field to it:

```gess
type :WorkflowId as :Text max 64
schema :Workflow as { name: :Text max 80, archived: :Boolean }
handle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite

schema :WorkflowLease as { holder: :Text max 64, since: :Number integer }
projection :WorkflowBusy of :WorkflowLease as { since }
handle @WorkflowLease of :WorkflowLease
  leases @Workflow
  idle 900s grace 60s
```

| Clause | Meaning | Bounds |
| --- | --- | --- |
| `idle <time>`, required | how long a lease outlives the last action of its holder | 10 seconds to 24 hours |
| `grace <time>`, without it `0s` | how long a lease outlives the suspended session of its holder | 0 seconds to 1 hour |

A time is a time quantity, a literal or a constant, which rounds up to whole microseconds like a network's
[rate](Network.md#declaration); the bounds hold for the time as written. A time without a time unit or outside its bounds is
`schema.invalidHandle` at the time. The clauses stand in this order. A lease type has no part, version, change policy or
removal policy: a missing `idle`, another order and any other clause are `schema.syntax`.

The root is a type `with id` that has a state, and the lease type has a state too; a root has at most one lease type. Every
violation is `schema.invalidHandle` at the root's name, for a second lease type at that of the later one. The root may have
projections and attached or keyed types as before, and the holder's record takes projections like every state.

Everywhere else a lease type is the type `keyed by @Root` without a part and a version: its handles, documents, store
files, networks, models and generated code are those of that type, and so are its [canonical form](#canonical-form) and
its hashes. `idle` and `grace` are owner policy like `on remove`: they are part of no canonical form, hash, layout or
encoding, so an owner changes them without new clients. The declaration changes nothing of the root. `leases`, `idle` and
`grace` are no reserved words. An [internal store](Language.md#internal-stores) is never a lease type; there the clause is
`parse.syntax`.

The declaration alone enforces nothing: without that object hosts, documents and networks treat the entries as ordinary entries of a keyed type. An owner
keeps the leases in a `GesLeases` object ([Host runtime](HostRuntime.md#leases)), which grants them as the application
decides and ends them after `idle` and `grace`. A network connection or server end that gets the object
[enforces them](Network.md#leases) on its clients, and an owner's host [checks the requests it decides and lets scripts read
them](HostRuntime.md#leases-in-a-host). Entries in documents and store files grant nothing.

**Networks.** A [network](Network.md#declaration) names the side that owns the objects of a handle type with
`server owns @Target`. At most one `owns` route names a type per network; an attached type has no route of its own,
since its root's owner owns it; a keyed type has its own, also a lease type, whose root the [same side must own](Network.md#lease-stores). `server owns @Unit as :UnitPublic` lets the other side read the state only as that
[projection](#projections), `sending state` declares that the owner sends the state along with its handles, and `accepting changes from client`
that the owner takes change requests from the other side; `client subscribes @Unit` lets the other side keep the whole
store current through a [static subscription](Network.md#static-subscriptions). An
[`owns` block](Network.md#owns-blocks) lists several views of one type, each with clauses of its own. The
[network declaration](Network.md#declaration) owns their rules; a session synchronizes the [store](Network.md#stores)
of such a type with [entry deltas](#entry-deltas).

A projected side has no revision of its own, so revision handles cross towards it unpinned; a revision counter per
projection that would let it pin them is an open point.

**Owner in a host.** A schema declares no owner of its own: which host [owns](Language.md#ownership) a handle type is
decided per host by the one source the embedding registers for it, the host's own storage, a native source, store
files or a resolver ([Host runtime](HostRuntime.md#sources)), and, across hosts, by a network's `owns` route. A type
whose source is the host's own storage or a writable native source is the only kind a transaction block commits to;
a stateless type has no store and takes no source.

**Store invariants.** The rules of the state schema are invariants of every store of the type: ranges, steps,
`integer`, `max` lengths, tag sets, unions, `optional` and [defaults](#defaults) hold for each entry the host keeps or
reads. A resolver's answer that breaks one fails the reading handler with `runtime.invalidHandleState`. A transaction
block checks each external entry it writes against the state schema exactly as such an answer, after its verbs and
before the storage limit or a `Commit`: a written field that the schema cannot hold rejects the whole block with
`#fieldRule`, so no store ever holds a state its schema forbids ([Transactions](Language.md#transactions)).
[Computed fields](#computed-fields) are recomputed from the written fields and are never written themselves.

#### Ids of several values

> **Since: 0.7.0**

An object that several values name together, such as the page of a search result, has an id of a List or a schema:

```gess
schema :WorkflowQuery as {
  tags: :List(:Text max 24) max 8
  state: :Tag(#open, #done) optional
  minimum: :Quantity(m) between 0m and 5km step 0.5m optional
  page: :Number integer between 1 and 10000 default 1
}
handle @WorkflowPage of :Page with id :WorkflowQuery versioned by revision
handle @WorkflowList of :Page with id :List(:Text max 24) max 8 versioned by revision
```

The id remains a Text: the *canonical text* of the value, its JSON in one spelling. Equality, order, Maps, stores, frames
and the wire treat it like the id `:Text max n`; only the type knows the form, converts a value and refuses every other
spelling.

**Forms.** The id is a `:List(T) max n` or a declared schema, in place or through a [named type](#declarations) of that
single alternative. The scalars `T` are:

- `:Text max n`, where `untrimmed` changes nothing;
- `:Tag(...)`, with its tags or as a tag set;
- `:Number integer` or `:Quantity(u) integer` with a closed range;
- `:Number`, `:Percentage` or `:Quantity(u)` with a closed range and a `step`.

A field of the schema is such a scalar, a `:Boolean` or such a List, and may be `optional` or have a default, also a sibling's
name. Its bounds are literals, constants or lets. Everything else is `schema.invalidHandle` at the type, with a message that names the
field: a union, a nested schema, a handle, `exactly n`, `depth`, `wrapping`, `delta within`, a bound that is a parameter, an
open Tag, `:Flags`, a `key`, a [dependent field](#dependent-fields), a computed field, an abstract schema, a projection or one
without fields. The schema is used for the id alone: it stays an ordinary schema elsewhere.

**A List is a set.** Its order and its repeats do not count: Texts and tags are sorted by Unicode scalars, numbers ascending,
and each stands once. `max` counts what remains.

**Canonical text.** JSON without white space. A List is an array, a record an object with its fields in declared order.

| Value | Written |
| --- | --- |
| Text, Tag | a string, a Tag without `#`; `"` and `\` after a `\`, U+0000 to U+001F as `\u00` and two lowercase hexadecimal digits, everything else as it is |
| integer Number or Quantity | decimal digits with a `-` when negative |
| Number or Quantity with a `step` | the bare number in the base unit in the spelling of [value JSON](MessageFormat.md): `1km` and `1000m` are `1000` |
| Percentage | its ratio, `25%` as `0.25` |
| Boolean | `true`, `false` |
| optional field that is absent | nothing: the field is left out |
| field with a default | always its value, also the default |

A number with a `step` becomes the nearest step, as [quantization](#quantization) of a field does: the value must lie in the
range first, a tie goes to the even index, and the text holds the decoded value of that step. An integer takes whole values
only. This happens once, when a value becomes an id. A received text is never rounded.

**Length.** The longest canonical text follows from the type and takes the place of `max` in every limit and of the count's
width on the wire. It is the sum of the characters above for a record and a List, with every optional field, where

| Part | Longest |
| --- | --- |
| Text | 2 + 6 × `max` |
| Tag | 2 + its longest name |
| integer | the longer spelling of its two bounds |
| number with a `step` of `k` decimal digits in base units | the longer of its bounds' signs and whole digits, and 1 + `k` when `k` > 0 |
| Boolean | 5 |
| List | 1 + `max` × (1 + its longest element) |
| record | 1 for each brace and for the comma between two fields, and each `"name":` with its longest value |

More than 4096 bytes are `schema.invalidHandle` at the type, with the number. Usual ids are far shorter, and only their
real length is sent.

**Only the canonical text is an id.** Wherever the type is known, a Text that is no value of the type or spells one in another
way, such as `["b","a"]`, a space, a repeat, `1.0`, a missing default or a number between two steps, is refused:

- on the wire, also in [entry deltas](#entry-deltas) and [network frames](Network.md#stores), with `wire.invalidText`;
- in a [document](#document-checking) with `document.fieldType`, whose message names the right spelling;
- in a [store file](Documents.md#ids) with `store.invalidId`, whose message names it too;
- in a host and a network as described under [handles in a host](HostRuntime.md#handles).

**Elsewhere.** The text form of a handle quotes the text: `@WorkflowPage:'{"tags":["Partner"],"page":1}'`, a `'` inside
doubled. Types attached to, keyed by or leasing the root take its id with everything that follows from it. `GesHandleType`
[creates a handle from a value and reads the value back](PublicApi.md#handle-api). The [generation layout](#generation-layout)
writes the form on the id's `text` encoding. [Generated](#tools) handles of such a type hold the canonical text as `IdText`
(Swift and TypeScript `idText`), which equality, order and the wire use; they build from the value of the id (`FromIdValue`,
Swift `init(idValue:)`, TypeScript `fromIdValue`) and for a List also from its typed elements (a constructor taking a
sequence of Text, tag names, integers or binary64 values, Percentages as their ratio), and give back the value (`IdValue()`,
Swift `idValue`, TypeScript `idValue()`) and for a List the sorted elements (`Id`, Swift and TypeScript `id`). A text becomes a
handle only when it is canonical (`FromIdText`, Swift `init(idText:)`, TypeScript `fromIdText`; `IsIdText` checks one), and
generated readers refuse another spelling with `wire.invalidText`, as the runtime does. Generated TypeScript converts
through the entry point `@gameeventscript/runtime/handle-id` over a layout of the declaring type that the class embeds;
C# and Swift through the runtime handle type of the embedded sources or of the generation's [schema set](#schema-sets). The
id of a record has no typed form in generated code, since models need not reach its schema. A script reads `h.@id` as the List or the Record ([meta members](Language.md#handle-meta-members)). The id of an [internal store](Language.md#internal-stores)
stays a Number or a Text.

### Content hash

> **Since: 0.7.0**

The content hash of a type `versioned by hash(#ges)` is SHA-256 over the UTF-8 bytes of the compact
[product JSON](MessageFormat.md#value-objects) value object of the state, normalized against the state schema:

- defaults are applied, so a state that leaves out a field with a default equals one that writes the default;
- optional fields that are absent or `nothing` are left out;
- computed fields and keys the schema does not declare are dropped;
- nested Records are normalized in the same way; Lists keep their order, and entries and properties are in scalar
  key order, as product JSON writes them;
- numbers are written by the [number writing rule](MessageFormat.md#number-writing) of product JSON, so `42`,
  `42.0` and `4.2e1` give the same hash and a Quantity writes its canonical unit symbol;
- Text is hashed as it is, without Unicode normalization, so precomposed and decomposed spellings differ.

The state, and each value of a field that only takes Records, must be a Record or Map (`wire.typeMismatch` with its
path), and a field without default that is not optional must be present (`wire.missingField`). That includes a required
field with a `:Nothing` alternative: the hash covers it as `nothing`, and the state must hold it so. A state a host stores
does ([Rules](#rules)), and hashing, like the [base of a whole entry](HostRuntime.md#change-requests), does not complete
one that leaves it out. Other kinds and ranges are not checked; the hash covers the values as given. A Map without a type
name in a union counts as its first alternative that holds the Map, as in [document checking](#document-checking), or as
the first schema of the union where none does.

The state `[label: "Alpha", strength: 42]` of `:Contact` is

```text
{"entries":[{"key":"label","value":{"type":"Text","value":"Alpha"}},{"key":"strength","value":{"type":"Number","unit":"","value":"42"}}],"name":"Contact","type":"Record"}
```

with the content hash `a2951261887894b7bc7f72d4af023c7b7576677f76283d8a524f2496b19cdc50`. The shared corpus holds
further vectors for numbers, Text normalization, field order, defaults and absent optional fields.

### Projections

> **Since: 0.7.0**

A projection is a schema whose fields are selected from another schema. A party that needs only part of an
object's state, such as a unit list that shows names and icons, names the projection instead of the whole schema:

```gess
schema :Presentation as { icon: :Text max 64, color: :Text max 16 optional }
schema :Composition as { name: :Text max 64, kinds: :List(:Text max 16) max 8, mass: :Quantity(kg) between 0kg and 100000kg, presentation: :Presentation }

projection :UnitDisplay of :Composition as { name, kinds, icon: presentation.icon }
projection :UnitLabel of :UnitDisplay as { name }

handle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)
```

**Fields.** A projection names a declared, non-abstract schema or another projection as its *source* and lists its
fields in order, separated by commas or line breaks, each once:

- a bare name `name` takes the source's root field of that name, with its whole type, also a whole Record;
- `icon: presentation.icon` takes the field the path reaches and names it `icon`. Every segment of the path except the
  last names a field whose type is one schema, a Record; a path through a List, a union, a handle, a Map or any other type
  is `schema.invalidProjection`. A path of one segment renames a root field, as in `title: name`.

A taken field keeps its type, constraints, `optional` marker and [default](#defaults), as `with` copies a field, and its
file's constants, parameters and lets; lets are not taken. A path through an optional field makes the taken field
optional and drops its default, as `with ... all optional` does, since the whole Record may be absent. A key stays a key
only when the projection takes it as a bare name, and then it must be the projection's first field, otherwise
`schema.invalidKey`; a field taken through a path is never a key. A default that names a sibling field stays only when
the projection takes the sibling under its own name at the root, otherwise it is `schema.invalidDefault`. A handle field
is taken whole, with its version marker; a path into it is `schema.invalidProjection`.

`schema.invalidProjection` also covers a source that is no declared non-abstract schema or projection, a name that is
no field of the source or of a Record on the path, two fields of one name, a computed field, a field of a
[recursive List](#recursion), a source that is packed, and projections whose sources form a cycle.

**A projection is a schema.** Everywhere else a projection is the schema with the taken fields: a field type, a
List element, a union alternative, a root with [roles](#roles), a bound or checked document root, and a type of
generated code. Its wire form, ranges, optionality, defaults and generated type follow from the taken fields, so
`:UnitDisplay` encodes exactly like

```gess
schema :UnitDisplay as { name: :Text max 64, kinds: :List(:Text max 16) max 8, icon: :Text max 64 }
```

and has the same [canonical form](#canonical-form) and hash: the canonical form writes the taken fields, never the
source or the paths; only the rule of a [filtered projection](#filtered-projections) adds to it. A projection shares
the data namespace with schemas.

**Relation to `with ... without`.** `with :Composition without (mass, presentation)` also makes a flat schema with a
subset of fields, but from inside: the new schema owns its fields, may add its own and does not know that it relates to
`:Composition`. A projection selects from outside, renames along paths into nested Records and keeps its source, so a
value of the source converts to it and a [handle](#handles) can be read through it. `with` composes schemas that grow
independently; a projection is a view that follows its source.

**Narrowing.** A projection *narrows* its source and every schema its source narrows: `:UnitLabel` narrows
`:UnitDisplay` and `:Composition`, and `:UnitDisplay` narrows `:Composition`. Narrowing follows the declared sources,
not a comparison of fields, so two projections with the same fields narrow neither each other nor each other's
sources. A *projection of a handle type* is a projection that narrows the type's state schema.

**Converting.** A value of the source, or of any schema the projection narrows, converts to the projection: each taken
field is read along its path, an absent Record on the path leaves the field absent, and the result is a Record of the
projection's name. The conversion belongs to the schemas, not to handles, so scripts write it as
[`c as :UnitDisplay`](Language.md#projections) on plain data and generated models offer it (see
[model types](#model-types)). Converting in the other direction, from a projection to its source, does not exist.

**Projected handles.** `@Unit(:UnitDisplay)` is a handle of `@Unit` that can read only `:UnitDisplay`, and
`@Unit(:UnitDisplay)~` one that carries the version of that projection. It stands wherever `@Unit` stands: as a field,
argument or List element type and as a union alternative; a Map key is a handle type without projection. To restrict which
entry a document may name instead of what is read, write [`@Unit in :P`](#restricted-handles). A projection
that is no projection of the handle type, a projection of an attached or a stateless type, and a projection with
`@Name` beside `@Name(:P)` of the same type in one union are `schema.invalidProjection`. The projection is part of the
static type only: the wire form, the identity, equality, Map keys and the [handle text form](Language.md#handle-text-form)
are those of `@Unit`, so `@Unit(:UnitDisplay)` encodes and compares like `@Unit`. The version of `@Unit(:UnitDisplay)~`
depends on the version form:

| Version | Version of a projected handle |
| --- | --- |
| `hash(#ges)` | the [content hash](#content-hash) of the projection's Record, normalized against the projection |
| `revision` | the revision of the whole object; a receiver of a projection may see a new revision without a change of the projection |
| `hash(#sha256)`, `hash(#sha1)` | the owner's hash of the whole object |
| none | none; `@Name(:P)~` is `schema.invalidHandle` |

The canonical form writes a projected handle as `@Name(P)` or `@Name(P)~` with the projection's name, so a wire
schema whose fields name a projection changes its hash when another projection is named, although the bytes do not
change: both sides must agree on what a handle lets them read.

**Generation.** A projection takes roles like a schema and is otherwise a part, generated when a root reaches it. A
field of type `@Name(:P)` reaches the handle type and `:P`, never the state schema. A model root that is the state of a
handle type for which [stores](#model-stores) are generated also reaches the projections of that handle type, so a
store can offer them.

#### Filtered projections

A projection with `where` holds only the entries of its source that pass a rule, such as the units that overheat:

```gess
schema :HeatState as {
  temperature: :Quantity(K) between 0K and 2000K step 1K
  limit: :Quantity(K) between 0K and 2000K step 1K
  label: :Text max 32 optional
  hot: :Boolean computed by temperature > limit
}

projection :Overheating of :HeatState as { temperature, limit } where temperature > limit
projection :Hot of :HeatState where hot
```

The rule is an expression of [computed fields](#computed-fields) that gives a Boolean. It reads every field of the
projection's immediate source by its name there, computed fields included, whether the projection takes it or not,
and the constants and parameters of the projection's file; the source's lets are not visible. The rule of a projection of
a projection reads the inner projection's fields under their names there. A rule that gives no Boolean is
`schema.invalidExpression`, a name that is no field of the source `schema.unknownName`, and a rule that may give nothing
because an optional field it reads is absent `schema.computedMayBeAbsent`: guard the read with `has value` or give a
fallback with `default`.

Without `as { ... }` a filtered projection takes every stored field of its source under its own name, in the source's
order; computed fields are never taken. At least one of `as` and `where` is written, otherwise `schema.syntax`.

The rule does not change the fields: a filtered projection encodes, binds and generates like the projection without
it. It does change the hash, since two projections with the same fields and different rules hold different entries:
the [canonical form](#canonical-form) adds the rules of the projection and of every projection it selects from.

**Running scripts.** A handle read through a filtered projection belongs to its view only while its state passes the
rule: a script reading it, narrowing a handle to it or listing a store through it sees `nothing` for the others, and
`as :P` on a Record that fails the rule gives `nothing` ([Language](Language.md#filtered-views)).

**Generation.** A [model type](#model-types) gets one Boolean member per filtered projection whose immediate source it
is, `MatchesHot` in C# and `matchesHot` in Swift, that tests the projection's own rule on the record like a computed
field; a projection of a projection is tested on the inner projection's model. Their names take part in the collision
check of the type's members. Wire code has no rule tests.

### Extensions

> **Since: Unreleased**

An `extension` block declares the functions and predicates of an [extension namespace](Language.md#extensions): with which
arguments a script calls them and what they give.

```gess
type :Bearing as :Quantity(°) | :Tag max 32
schema :Nav_Mark as { name: :Text, position: :Point(m) }

extension :navigation.core {
  function bearing(from: :Point(m), to: :Point(m)) → :Quantity(°) optional
  function bearing(direction: :Tag | :Vector(m)) → :Quantity(°) optional
  function marks(near: :Point(m), count: :Number integer) → :List(:Nav_Mark)
  function log(_ text: :Text) → :Nothing
  predicate reachable(_ target: :Point(m), by: :Bearing optional)
}
```

A declaration describes. Tools list it, an embedding reads it with [`GesSchemaSet.Extensions`](#description), and a script
[imports](Language.md#imports) it by its namespace or module. A call that no imported declaration has is the error
[`validate.undeclaredExtension`](Language.md#undeclared-extensions); the types of arguments and results are not checked.
No Program holds a declaration and no host reads one: loading compares the calls of a Program with the registry of the host. Whether a registry implements what a set
declares is the [registry check](PublicApi.md#registry-check), which an embedding runs in its tests.
A block changes no [canonical form](#canonical-form) and no hash of a schema, binding, handle type or network, and no
layout or generated code has a part for it. Generated code that embeds its sources, with values, documents or `--schemas`, does
carry their whole text, blocks included, and the `Hash` of a [schema set type](#schema-sets) covers that text; a block that
clients should not carry belongs in a file of its own that such a generation is not given. It takes no [role](#roles), and no
root names it.

**Form.** The namespace is contiguous, as in a call, and has any number of segments. A block holds at least one member;
members are separated like fields, by a comma or a line break. Parentheses, also empty ones, and unions may span lines, and
`optional` may start a line [like that of a field](#clauses-across-lines). `extension`, `function` and `predicate` are words
only in these places and stay names everywhere else. The names of functions, predicates and arguments and the segments of a
namespace are LowerNames without `_`. No script can call a namespace whose first segment is `integer` or `degree`, so
declaring one is `schema.invalidExtension`.

**Arguments and results.**

- An argument has a label, its name, unless `_` stands before it, as in a script's own function. `optional` says that a call
  may pass `nothing`; no call leaves an argument out, so there is no default.
- A function names its result. `:Nothing` stands for a function called for its effect, and `optional` for a result that may be
  `nothing`, though not on a union that has `:Nothing` itself (`schema.invalidUnion`, as for a field). A predicate names none:
  it gives a Boolean or `nothing`, as `is` reads it.
- An argument or result takes every type of a [message argument](#declarations): the free forms of `:Tag`, `:Text`, `:Bytes`,
  `:List`, `:Map`, `:Dice` and `:Poly`, `integer`, a closed `:Tag(#a, #b)`, `:Duration exact` and `calendar`, `:Type handle` and its
  siblings, handle types, schemas, tag sets and named types, and [external types](#external-types) as well. A spatial type or a
  `:Quantity` may name [any unit](#the-unit-word) with `unit`. The [rules](#rules) for unknown names, abstract schemas and unions
  hold as for a message, except that spatial types of a union are told apart by their unit, as Quantities are:
  `:Point(m) | :Point` and `:Box(m) | :Box(unit)` are two alternatives each, `:Point(m) | :Point(m)` is `schema.invalidUnion`. In a
  schema, message or named type every second `:Point` of a union stays `schema.invalidUnion`, because it would have no encoding of its own.
- What says how a field is encoded, written or related to its record is `schema.invalidExtension`, at the first word of the
  clause or at the `{` of an axis block: `between`, `wrapping`, `step`, `delta within`, `max`, `exactly`, `depth`, `untrimmed`,
  axis blocks, `path in`, `name in`, `argument of`, `type at`, `value of`, `covering`, `in` after `:Handler` or a handle type,
  `key`, `block`, `default` and `computed by`. A named type and a schema keep what they declare, so `:Bearing` above still says
  `max 32`; whether an anchor inside one finds its record is not checked here.

**Names.** A function is known by its namespace, its name and the ordered labels of its arguments, `_` for one without,
over all blocks and sources of a set: any number of blocks may add to a namespace. Functions of one name with other labels
are overloads. It is `schema.duplicateName`, at the later declaration and with the location of the first, when

- one signature is declared twice, also with other types or once as a function and once as a predicate;
- one name of a namespace is a function and a predicate, with any labels;
- a function or predicate has the name of a namespace, such as `core` in `:navigation` beside `:navigation.core` or
  `:navigation.core.math`: `:navigation.core.find()` never reads `find` of what `:navigation.core()` gives. When the
  namespace comes later, the error stands at its block.

An argument name that repeats within a signature is `schema.duplicateName` too, also behind `_`. These names meet no name of
a schema, message or script. The namespaces `host` and `geometry` and every namespace below them are [reserved](#reserved-names).

#### The unit word

`unit` in the place of a unit, as in `:Quantity(unit)`, `:Point(unit)`, `:Vector(unit)`, `:Box(unit)`, `:Poly(unit)` and `:Disc(unit)`,
stands for one unit or none, the same at every place of one declaration: of one function or predicate, or of one external type
in a single call of a constructor and the value it gives.

```gess
extension :area {
  function distance(_ shape: :Poly(unit) | :Disc(unit), _ point: :Point(unit)) → :Quantity(unit) optional
}
```

So `distance` of a shape and a point in metres gives metres, and of two without a unit a Number. Everything else means what it means in
a schema: `:Point` and `:Number` have no unit, and `:Quantity(m)` is in metres. In a union `unit` counts as a unit of its own, so
`:Point(unit) | :Point(m)` is allowed and `:Point(unit) | :Point(unit)` is not. In a schema, message or named type, whose fields need their
unit for an encoding, it is `schema.invalidConstraint`. It is a word only there and no unit elsewhere.

### External types

> **Since: Unreleased**

An `external` block declares a [type of the application](PublicApi.md#external-type-api) whose values the application makes and
scripts only pass on: the fields a script reads and the constructors it calls.

```gess
module game.navigation

external :Route as {
  length: :Quantity(m)
  stops: :List(:Point(m))
  next: :Route optional
  constructor (stops)
  constructor (stops: :List(:Point(m) | :Nav_Mark), next)
}

schema :Nav_Mark as { name: :Text, position: :Point(m) }
extension :navigation { function route(to: :Point(m)) → :Route optional }
```

Like an extension block, a declaration describes. Tools list it, an embedding reads it with
[`GesSchemaSet.ExternalTypes`](#description), and a script that [imports](Language.md#imports) it [knows the type](#external-types-in-scripts).
No Program holds a declaration, and the host reads none: it links the constructors a Program calls with its registry. Whether a registry offers what a set declares is the [registry check](PublicApi.md#registry-check).

**Form.** Members are fields and constructors in any order, separated like the fields of a schema. A type may have no constructor, when
only the application makes its values, no field, when it is opaque to scripts, or neither: `external :Token as {}`. Parentheses
and unions may span lines. `external` and `constructor` are words only in these places; a field may have either name, as `(` follows the
word otherwise.

- **Fields and arguments** take every type of an [extension's argument](#extensions), other external types and the type itself
  included, with the same rule for unions and the same clauses that are `schema.invalidExtension`. `optional` says that a field may
  give `nothing`, or that a call may pass it.
- **A constructor's argument names a field**, `schema.invalidExternal` otherwise, and has the types of that field and its `optional`.
  With a type of its own, `next: :Route`, only that type and its own `optional` count.
- A call writes the label of every argument, in any order, and leaves none out. There is no default; a second constructor says the
  same. Two constructors with the same set of labels are `schema.duplicateName`, as is a field or an argument that repeats.

**Names.** An external type shares the names of schemas, tag sets, named types and networks and follows their rules, also for [reserved
names](#reserved-names) and those of built-in types, so no project declares `:Box`, `:Poly` or `:Disc`. A name with several segments, such as
`:Unit_Weapon`, is one flat name.

**No encoding.** A value of the application has no bytes, so an external type stands in `external` and `extension` blocks only. As a
type of a schema, message or named type, as the state, id or view of a handle type, in `with`, `of`, `extend schema` or `:Type of`, and in
a network it is `schema.invalidExternal`, at the name, and so is a root of the API or a tool that names one. It takes no
[role](#roles) (`schema.invalidRole`).

A block changes no [canonical form](#canonical-form) and no hash of a schema, binding, handle type or network, and no layout or generated
code has a part for it. Generated code that embeds its sources carries the text, and the `Hash` of a [schema set type](#schema-sets)
covers it, as for an extension block.

#### External types in scripts

An [import](Language.md#imports) of the type or its module makes it a type name of the script, for parameter hints, fields of records, `is`, `as` and
[constructor calls](Language.md#explicit-data-constructors). A script knows an external type in no other way:

```ges
import :Route from game.navigation

on Ordered(route as :Route) {
  emit Planned(length: route.length, next: :Route(stops: [route.stops[0]]))
}
```

- The import also brings the external types and schemas that fields and constructors name, and what those reach, but no handle type.
- The compiler knows a field's type under the rules of [schema types](#schema-types-in-scripts). A field with several alternatives or with the
  unit `unit` reads as unknown.
- A call needs exactly the labels of one declared constructor, in any order, else it is `validate.invalidTypeConstructor`. Types and units of
  arguments are not checked; the host converts them when it calls the constructor.
- The host needs a registry with the constructors a Program calls, or `Load` reports `link.missingExternalTypeConstructor`.

### Modules of GES

> **Since: Unreleased**

Every compiler ships two modules (the CLIs have a third one, [`ges.cli`](#the-module-of-the-clis)), whose declarations a script imports like those of a project, also in a compilation without a schema set:

| Module | External types | Extensions |
| --- | --- | --- |
| `ges.geometry` | `:Box`, `:Poly`, `:Disc` | `:geometry`, the [geometry library](PublicApi.md#geometry-library) |
| `ges.host` | `:HostStorage` | `:host`, the [standard host library](Language.md#standard-host-library) |

```ges
import ges.geometry
import :host

on Placed(at) {
  let area be :Disc(center: at, radius: 5m)
  emit Marked(bounds: :geometry.bounds(area), time: :host.now())
}
```

- The [open list](Language.md#what-is-open) of a host limits them like modules of its own: without a list they are open, with one only what it names.
- They are no part of the set: no hash, no layout, no generated code and no list of the [description](#description) has them. A name without
  `from` is searched in the set first. A project may declare an external type `:HostStorage` of its own; importing both is `validate.duplicateType` at the
  import of `ges.host`.
- They declare and register nothing. The host gives Programs the implementation with `GesGeometryLibrary` and `GesHostLibrary`; the CLIs
  do so in every run.
- The sources stand in `implementation/schemas/library`; [`ges schema builtin`](Build.md#built-in-schemas) prints them.

#### The module of the CLIs

The two CLIs also ship `ges.cli`, whose messages `ges run` exchanges with the scripts it compiles. No compiler of an embedding knows it.

| Message | Direction | What it is |
| --- | --- | --- |
| `Main(args)` | inbound | sent once to start the program, with a List of the texts of `--arg` and `--args` |
| `ConsoleOut`, `ConsoleErr` | outbound, `by name` | print their arguments, any number of any values |
| `ErrorCode(code)` | outbound, `by name` | sets the exit code |
| `Console` | outbound, `by name` | the set of these three |

`ges check`, `ges compile` and `ges run` import `inbound Main from ges.cli` and `outbound Console by name from ges.cli` by themselves, `check` and `compile` only
without `--import`. In a list a script or a `--import` names them so. A project may declare messages of these names: `from` tells them apart, and without `from` the name is
that of the project. The source is `implementation/schemas/cli/Cli.gess`.

### Sets of imports

> **Since: Unreleased**

An `imports` block names what a host [imports for its scripts](Language.md#imports-of-the-host) and what it
[opens](Language.md#what-is-open) to them, so that every host and tool gives one name instead of repeating the lists:

```gess
module game.scripts

imports Common {
  engine.world
  :navigation.core
}

imports DroneScripts {
  Common
  @Target
  inbound DamageEvents leading (drone), outbound LocomotionCommands
  open engine.perception
  open outbound Ping
}
```

`WithImports("DroneScripts")`, `--import DroneScripts` and `imports: ['DroneScripts']` of a [build step](Build.md#imports-of-scripts) then stand for
the block. [Sets of imports](Language.md#sets-of-imports) of the language says what a compilation makes of one.

- **Entries.** Each is written like a standard import, without the word `import`. Entries stand on lines of their own or behind commas; an empty
  block imports nothing. An entry ends with its line, unless a parenthesis is open, or before a comma. As in an import a comma goes on with a
  list, also on the next line, where a name that starts with an uppercase letter, `:` or `@` follows it and the list has neither
  `from`, `partial`, `leading` nor `by name` yet: `inbound Hit, Gone` is one entry, `Common, engine.world` are two. A set therefore stands behind a list of
  messages on a line of its own.
- **`open`** makes the entries that start after it on its line something scripts may import, instead of an import. It is this word only before
  spaces and an import on its line, and names the module `open` elsewhere, also in `open.core`. `open open` opens that module.
- **Other sets.** An entry that is the name of a set, without a direction and optionally `from` its module, includes it. A set that leads back to
  itself, through `open` too, is `schema.cycle` at the name that does, and so are more than 32 sets that include one another in a row.
- **Names.** A set is named like a message and shares the names of messages and message sets (`schema.duplicateName`), also for
  [reserved names](#reserved-names). A schema, handle type or network may have the same name. A set belongs to the
  [module](#schema-modules) of its source, takes no [role](#roles) (`schema.invalidRole`) and is no root (`schema.unknownName`).
- **Errors.** An entry that is no import is `schema.syntax` at the place where it stops being one. What an entry names is looked up when a
  compilation uses the set: a name the schemas do not declare is an [import error](Language.md#import-errors) located at the entry. A
  [check of the sets](#check-of-sets-of-imports) finds them without a script.
- `imports` is a word only before the name of a set; fields, arguments and modules may be named `imports` and `open`.

A set is no part of a [canonical form](#canonical-form), hash, [layout](#generation-layout) or generated code. As for an extension
block, only the text of a [schema set type](#schema-sets) and its `Hash` contain it. The set names what others declare, so it may stand in a source of its own,
also in one that [builds on another set](#building-on-a-set).

#### Check of sets of imports

> **Since: Unreleased**

`CheckImportSets()` of a schema set (Swift `checkImportSets()`) resolves every set of imports of all its sources, as a host that names it alone in `WithImports` would,
and returns what is wrong with what they name, with `validate.*` codes at places in the schemas. The list is empty when a host can use every set.

- An error in a set that others include is one error: of several at one place with one code the first counts.
- The errors stand in the order of the sources as given, in each by place, then by code.
- Loading and [validating](#source-errors) sources do not check this, because a name may come from a source that only the host's whole set has. So a
  source with such an error loads, and the check needs a set that loads. An editor shows the errors of the sources and, when there are none, those of this check.
- `ges schema check` reports both and knows the [module of the CLIs](#the-module-of-the-clis) too; for `CheckImportSets` a name in `ges.cli` is unknown.

### Added fields

> **Since: Unreleased**

A schema written `open` takes fields from other places, for example from the content of a game that adds a component to a
contract it cannot change:

```gess
// contract.gess
schema :Heat as { limit: :Number integer between 0 and 100 }
open schema :Components as { heat: :Heat optional }
schema :Composition as { name: :Text max 32, components: :Components }
handle @Composition of :Composition with id :Text max 64 versioned by hash(#ges)

// repair.gess, another source of the same set
schema :RepairKit as { charges: :Number integer between 0 and 9 }
extend schema :Components with { repairKit: :RepairKit optional }
```

A block may stand in any source of the set, before or after the schema, and any number of blocks may extend one schema. A
set gets the blocks of further sources by [building on it](#building-on-a-set). `open` stands directly before `schema`, after
[roles](#roles), and like them changes no canonical form and no hash. `open` and `extend` are words only there; everywhere else they
are names. A block takes no role (`schema.invalidRole`) and holds at least one field (`schema.syntax`).

**What can be open.** Only an `open` schema takes fields; a block for any other schema or for a projection is `schema.invalidExtend` at the
name, with the place of that declaration as the other place, and one for a name that is no schema `schema.unknownName`. An
abstract or packed schema and a projection cannot be `open` (`schema.invalidExtend` at `open`), nor can a schema with a List with
[`depth`](#recursion) (at the `depth`) or the schema of an [id of several values](#ids-of-several-values) (at the id's type), whose
text an added field would change.

**The fields.** Each is written like a field and must be `optional`; without it, or with a `key`, `default`, `computed by` or a
[block marker](#block-forms), it is `schema.invalidExtend` at the field, as are a `let` and a `with` at their word. So each value
and document of the plain schema is one of the extended schema and means the same. Constants, shared constants and parameters are
those of the block's own source, and types are looked up in the whole set. An added field makes no schema recursive: a List with
`depth` is `schema.invalidExtend`, and a field through which the schema reaches itself `schema.cycle` at that field.
A name that the schema already has, also as a computed field, as a let or through `with`, is `schema.duplicateName` at the added field;
where two blocks add one name, the later one in source order is wrong.

**Who sees them.** Added fields follow the declared ones, in source order. Documents, [values](#record-values), scripts, `transaction`
blocks, stores and [paths](#dependent-fields) read and write them like declared fields, wherever the schema stands. A name written in a
schema source, however, always means a declared field, so that no further source changes what another one says: `with` and
[projections](#projections) take declared fields only, and [computed fields](#computed-fields), rules, record literals of a default and the
names in anchors do not see added ones, nor does the [single root](#document-checking) of a source count a reference from one. An
added field may have an anchor itself, which finds declared fields. In a union, a Map without a type name may fit
an earlier alternative because of an added field.

**Hashes.** Added fields belong to no canonical form and to no hash of a schema, handle type, link or network. A Program compiled with a
set that has them therefore loads in a host whose handle types come from a set that does not, and the other way round. A Program
that reads a field its host does not know gets `nothing`; writing one there rejects the block with `#fieldRule`. A state read by a set that
lacks a field it holds is refused like any unknown field. The [extension hash](#extension-hash) tells whether two sets agree. The
[content hash](#content-hash), hence the version of a type `versioned by hash(#ges)`, covers an added field where a state holds one, so
every other state keeps its version. Two sides that exchange [change bases](HostRuntime.md#change-bases) need the same set.

**No encoding.** Since the schema hash does not cover them, the other side of a connection could not tell that it lacks added fields. So a schema
that reaches a schema with added fields has no [encoding](#wire-format): binding it is `schema.notEncodable` at the block, with the
extended schema as the other place, and so is reading a set with a [wire root](#roles) or a [network](Network.md) whose stores
reach one. A handle to such a state is encoded as ever, and a network may share a projection of it. An open schema without added
fields has its encoding as ever, but a value may still hold a field that it does not declare, read with another set. Such a value has no
encoding either: `wire.typeMismatch` at the field's path, such as `components.repairKit`, instead of a silent loss. An entry that holds
`nothing` counts as absent.

**Generated code.** The [generators](#tools) skip the blocks: types and fields are those of the contract, and wire code for a root
that reaches added fields is refused like its binding. C# and Swift models of an open schema keep what they do not know in
one member, [`addedFields`](#models-of-open-schemas). Sources embedded in generated code keep their blocks, as with
[extensions](#extensions).

### Schema types in scripts

> **Since: 0.7.0**

An [import](Language.md#imports) of a [handle type](#handles) makes its schema types known to a program by name: the state schema,
its projections, and, transitively, every schema a field of these names, also as a List element or a Map value. An import of a schema or
projection makes it known in the same way, with what it reaches and without a handle type (*Since: Unreleased*). A script names a known schema type like a script record: as a parameter hint, in `as` and in
`is` ([Language](Language.md#casts)). A hint or cast passes a Record of that type and gives `nothing` for a Record of
another type, a Number or any other value, with two conversions casts to schema types always make: a handle cast to its
state schema or to a projection of its view gives that state ([Language](Language.md#handles)), and a Record of a
projection's source cast to the projection gives the projected Record ([Language](Language.md#projections)). `is` tests
the Record's type. Only Records pass: an external value whose type has the name of a known schema type gives `nothing`
for the hint and the cast and fails `is`, as the name of a script record or of an internal store's record does
([Language](Language.md#type-checks)). The validator knows the type's fields, stored and computed, with their script types, and checks a
field read as for a script record; a handle field reads as its handle type as source writes it, such as
`@Ship(:ShipView)`, when the program imports that type. A field whose type has several alternatives, no script type name
or names a handle type that is not imported reads as unknown.

A schema type has no constructor: `:SensorContact(range: 1m)` is `validate.invalidTypeConstructor`, and so is a schema
type that no import reaches, which the program does not know. A script record with the
name of a known schema type is `validate.duplicateType`. A compilation has one schema set, in which every name is declared once; sources
of several sets are joined by [building on a set](#building-on-a-set). A script type checks only the Record's
type, not the rules of its fields. The compiled Program holds only the name, as for a cast to a script record. A field of an internal store's record may have a schema type whose fields have a bounded size
and a script type, as for a script record; a field that reads as unknown cannot be stored
(`validate.invalidHandleDeclaration`); the store type hash covers its fields
([BinaryFormat](BinaryFormat.md#required-payloads)), and the entry bound
`[:entryBytes]` ([Language](Language.md#internal-stores)) counts its fields as for a script record.

```ges
on Seen(contact as :SensorContact) {
  if contact.hostile { emit Alarm(range: contact.range) }
}
```

### Constraints

In this order, all optional:

- **`integer`** requires whole values, stored exactly. Not for a `:Percentage`.
- **`between a and b`** is a closed range, **`wrapping between a and b`** a circular one; see
  [rules](#rules) and [wrapping values](#wrapping-values).
- **`step s`** quantizes to multiples of `s`; see [quantization](#quantization).
- **`delta within d`** declares an expected change; see [rules](#rules).

Together, the type and the constraints decide a field's [encoding](#field-encodings).

### Rules

- A bound is a literal, a declared constant, a let of its schema or a parameter; it cannot refer to a field.
  A step and a delta range are literals, constants or lets, never parameters. No expression is evaluated, so reading and
  binding need neither a compiler nor a VM.
- `between a and b` is the closed range `[a, b]`; `wrapping between a and b`
  is the half-open range `[a, b)`. The lower bound must be below the upper bound, and
  both are finite. Nothing is clamped: a value outside a closed range is an error.
- A literal's unit must equal the field's unit. A type names the base unit, and a
  [prefixed spelling](Language.md#quantities) is literal sugar only, as in scripts:
  `:Quantity(N) between 0kN and 50kN step 0.01kN`, never `:Quantity(kN)`. Prefixes scale
  exactly, and no other conversion exists.
- `integer` excludes `step`: an integer field is exact and a fractional value is an
  error. `step` selects a [quantized field](#quantization) and requires a range.
- The bounds of an `integer` field are integral and lie within Int64, `-2^63` to
  `2^63 - 1`, so its width is at most 64 bits. Anything else is `schema.invalidBound`, at
  binding also for a parameter with a fractional value.
- `delta within D` declares the largest change expected between two updates of a value:
  `d = D / step` indices, or `D` for an `integer` field. It requires a range and, unless
  `integer`, a step. `D` is positive and a multiple of the step, and `width(2d + 1)` is below
  the [width](#field-encodings) of the field. It belongs to the description and the hash,
  sets the [range form of a delta](#delta-range) and does not change the encoding of a record.
- Omitted axes of a spatial block are not transmitted and must be zero.
- `key` marks the [key](#keys) of a schema. It is the first field, at most one per schema,
  and an `integer` numeric, a `:Tag` or a `:Text` (*Since: 0.7.0* for a Tag without a set and a Text); it excludes
  `optional` and `delta within` and cannot be a union. Anything else is `schema.invalidKey`. A Tag key spells every
  key as a name, a Text key any text.
- A union lists the types a value may have:
  `facing: :Quantity(°) between 0° and 360° | :Tag(#north, #south)` or
  `units: :List(:Text max 8 | :Unit | :Nothing) max 4`. Each alternative has its own constraints;
  `optional` applies to the whole union. An alternative that repeats a type name, or that has
  `delta within`, is `schema.invalidUnion`, and so is `optional` on a union with `:Nothing`, which
  would give `nothing` two encodings. A Quantity's type name includes its unit, so `:Quantity(dp) | :Quantity(em)` is a
  union of two alternatives, and a Number, whose unit is none, stands beside any Quantity, as in `:Number | :Quantity(dp)`;
  `:Quantity(m) | :Quantity(m) between 0m and 9m` repeats `:Quantity(m)` whatever their constraints. Only a Quantity's unit
  distinguishes alternatives: `:Point(m) | :Point(s)` repeats `:Point`. A value selects the alternative of its own unit
  exactly, and no unit converts (see [Record values](#record-values)). Each Quantity of such a union names its unit in its
  [path](#writer-and-reader), as in `size:Quantity(displayPoint)`, and its alternative in generated code after the unit
  unless it has a label. *Since: 0.7.0 — Quantities of different units.*
- A Dice has no constraint other than a range, whose bounds lie within `1` to `2^31 - 1`, as a roll is a
  positive Int32. Anything else is `schema.invalidConstraint` or `schema.invalidBound`.
- A field with a [default](#defaults) may be left out, in a value and in a document, which gives it its default.
- A field with a `:Nothing` alternative may be left out, in a value and in a document, which
  counts as `nothing`; a [state](HostRuntime.md#handles) a host reads or stores holds the field as `nothing` then, unless it is
  `optional`. Only the [content hash](#content-hash) of a state from outside a host needs it written. A Message holds every argument of its signature, with `nothing` where one
  is absent, since its labels and their order are its signature.
- A schema reference names a `schema`; references must not form a cycle, except through a
  [recursive List](#recursion). Nesting is
  limited to 32 levels. Lists nest at most 4 levels for encoding, so that a writer and
  a reader keep their running lists without allocating; deeper lists are
  `schema.notEncodable`.
- A [computed field](#computed-fields) is derived from the other fields and is never encoded.
- Constants and parameters are visible only in the file that declares them, and lets only in their schema. Shared
  constants, schema, message and message set names are visible across all sources.
- A `max` is positive.
- A position relative to something else, such as a carrier, is a schema of its own
  with its own bounds.
- Names are unique: declarations of schemas, tag sets, named types and networks together, of messages and message sets together,
  of constants and parameters per file, of shared constants across all sources, fields and lets within a schema, a let and the parameters of its file, arguments within a
  message or within a message set's parameters, axes within a block, tags within a set or Flags, members within a message set. A Message's labels and their order are part of its
  signature, as everywhere in GES. A file constant cannot take the name of a shared constant of another file, so a
  name never means two values. The error of a repeated constant is at the later declaration, that of a file constant
  with a shared constant's name at the file constant; both also name the other declaration (see [source errors](#source-errors)).

### Dependent fields

> **Since: 0.7.0**

A field can hold a type, a set of message signatures, or a value whose type another field decides. Documents such as
UI views use them to name a source and select its fields by path; [document checking](#document-checking) validates
the values. A constraint names a field, its *anchor*, by its plain name:

```gess
schema :UI_View as {
  source: :Type handle
  actions: :HandlerSet optional
  state: :List(:UI_Variable) max 16 optional
  body: :UI_Node
}

schema :UI_Variable as {
  name: :Text max 32 key
  type: :Type
  initial: value of type optional
}

schema :UI_Node as {
  path: :Text max 128 path in source with roots state relative optional
  initial: type at path optional
  send: :Handler in actions optional
  arguments: :List(:UI_Argument) max 8 covering send optional
  children: :List(:UI_Node) max 32 depth 24 optional
}

schema :UI_Argument as {
  name: :Text max 32 argument of send
  value: type at name
}
```

| Type | Values | Anchor |
| --- | --- | --- |
| `:Type` | a type value of any kind, also a named type, a tag set or a List type | — |
| `:Type handle` | `@Name` or `@Name(:P)` of a handle type | — |
| `:Type schema` | `:Name` of a schema or projection | — |
| `:Type named` | `:Name` of a [named type](#declarations), also a named union, or of a tag set | — |
| `:Type of @Name`, `:Type of :Name` | that handle type, also through a projection, that schema or a projection of it, or that named type or tag set | — |
| `:HandlerSet` | a handler set, which a message set of the schema set names | — |
| `:Handler in f` | a signature of the set that `f` holds | a `:HandlerSet` |
| `:Text … path in f` | a path of fields in the type that `f` holds | a `:Type` or `:Handler in` field, or a union of them |
| `:Text … name in f`, `:Tag … name in f` | a name that an entry of the keyed List `f` declares | a keyed List, also of a union of schemas |
| `… name in f or first` | the same; left out, it stands for the first name `f` declares *Since: 0.7.0.* | a keyed List |
| `… name in f when t (#a, …)` | such a name where the own record's Tag `t` holds a listed tag, elsewhere a plain Text or Tag *Since: 0.7.0.* | a keyed List, and a closed `:Tag` field of the same record |
| `… name in h.l` | the same in the List `l` of the entry that the handle `h` names; also with `or first` and `when` *Since: 0.7.0.* | a handle field of one type whose state declares the keyed List `l` |
| `:Text … argument of f` | a label of the handler that `f` holds | a `:Handler in` field |
| `type at f` | a value of the type that `f` selects | a `path in`, `name in` or `argument of` field |
| `value of f` | a value of the type that `f` holds | a `:Type` field of the same record |
| `:List(T) … covering f` | one element for each label of the handler that `f` holds | a `:Handler in` field |
| `:List(T) … covering h.l by …` | one element for each name that the List `l` declares in the entry that the handle `h` names *Since: 0.7.0.* | a handle field of one type whose state declares the keyed List `l` |

- A type value names a built-in type, a schema or projection, a handle type, a [named type](#declarations) or a tag set
  of the set; schemas, named types and tag sets share the data namespace, so `:Name` names whichever the set declares,
  and `:Type of :Name` bounds the field to that schema, named type or tag set. A tag set stands for the Tag of its
  members, so `value of t` where `t` holds `:Actor`, declared `tags :Actor as (#office, #client)`, takes `#office` or
  `#client`; `:Type named` takes it, since it is declared by its name as a named type is. *Since: 0.7.0 — tag sets.*
- A type value may also be a List type, `:List(T)`, `:List(T) max n` or `:List(T) exactly n`, whose element `T` is
  again a type value, also a List type, at most 32 Lists deep, and whose bound `n` is a positive decimal integer below
  10^12 without a leading zero; constraints of other types, such as `:Text max 24`, are no type value, so a document
  names such a type through a named type. Only a plain `:Type` field takes a List type, whose element names what the set
  declares as any type value does: `:List(:Nope)` is `document.unknownName`, a List type in a `:Type named`, `:Type
  schema`, `:Type handle` or `:Type of` field `document.fieldType`. `value of t` where `t` holds `:List(:Actor) max 3`
  takes a List of at most three members of `:Actor`, checked as the field `:List(:Actor) max 3` would be; `type at`
  a root of that type selects it the same way. A List type is not a named type and carries no name, and its canonical
  text writes the element without spaces and one space around `max` or `exactly`, as in `:List(:List(:Username) exactly
  2) max 3` ([type values](Language.md#type-values)). *Since: 0.7.0 — List types.*
- A named type keeps its name and its constraints: `value of t` where `t` holds `:Username`, declared `type :Username as
  :Text max 24`, takes a Text of at most 24 bytes and reports a longer one as the field `:Text max 24` would, and a
  named union takes a value of any of its alternatives. Type values are equal when their canonical texts are, so
  `:Username` differs from `:Text max 24`, which is no type value at all, and from `:Text`. A `path in`, `name in` or
  `argument of` field that selects a field declared `:Username` selects `:Username`, the name written at the field as in
  the [layouts](#generation-layout), and a `type at` field takes a value of it; a field declared `:Text max 24` selects
  `:Text` with that constraint. A value carries no type name at run time, so `type of "ab"` stays `:Type(:Text)` ([type
  values](Language.md#type-values)).
  *Since: 0.7.0 — named types.*
- An anchor is looked up in the field's own record, then in the records that enclose it, outward along the way from
  the root; the nearest field of that name wins. A List or Map element belongs to the record of its field. Fields of
  siblings, other entries and other documents are never searched, so a node deep in a recursive List finds its view's
  `source`. `value of` looks only in the own record. A keyed List is also the `name in` anchor of the values inside its
  own entries, at any depth: they check against all of its entries, earlier and later ones and their own, as a value
  outside the List does, so `[name: #a, follows: a]` names its own entry and a variable may name a later one as its
  conflict flag; `type at` such a value takes the named entry's type. A path `with roots` inside an entry of its own
  root list does not see that List: its first segment is read in the anchor's type.
  *Since: 0.7.0 — anchors inside their own List.*
- A path is `LowerName` segments joined by `.`, read in the type its anchor holds: a schema's or projection's fields, a
  handle's state or the projection `@Name(:P)` names, or a handler's named parameters with the types its message set
  declares. An anchor that is a union reads in whichever alternative the document holds; a type without fields, such as
  `:Number`, starts no path. Only a
  field of a single schema type opens a further segment; a List, union, handle or Map ends a path.
- A path also names the [computed fields](#computed-fields) of a schema or projection, read-only, with their declared
  type, so `when canAddFavorite` selects `:Boolean` and a `type at` field takes a Boolean. A field of a single Vector,
  Point, Box or Disc type, stored or computed, continues in its parts as computed fields read them: `x`, `y` and `z` of a
  Vector or Point, a Number or a Quantity of its unit (`size.x` of a `:Vector(m)` selects `:Quantity(m)`), `lower`,
  `upper` and `center`, Points, and `size`, a Vector, of a Box, `center` and `radius` of a Disc; a Poly has no parts. A
  computed field holds no record, so a segment after a computed scalar, like `canAddFavorite.x`, or a part a spatial type
  lacks, is `document.unknownName`, and a relative path or `relative to` never starts in one. A root's or anchor's fields
  and computed fields share one namespace, so a computed name also makes a root of that name ambiguous.
  *Since: 0.7.0 — computed fields and spatial parts in paths.*
- A keyed List is a `:List` of one schema with one `key` field of type `:Text` or of an open `:Tag` (`:Tag` or
  `:Tag max n`), whose value is the name an entry declares. `name in f` takes one of those names; a Tag is written
  `#showAll` where its entry declares it and bare, `showAll`, or as `#showAll` where a `:Tag … name in f` field names it.
  A `type at` field takes the type of the named entry's `:Type` field; an entry without one selects no type, which no
  value fits (`document.fieldType`).
- A keyed List may also hold a union of schemas, written in place or through a named union, such as `steps:
  :List(:Generate | :Run)`. Every alternative has one such `key` field, all of the same name and the same kind: all
  `:Text` or all open `:Tag`; a key of another name or kind, an alternative without a key or an alternative that is no
  schema is `schema.invalidRoot`. An entry thus declares its name whichever alternative it is, also an entry not
  checked yet that a value inside the List names, such as a later block. Names are unique across all alternatives
  (`document.duplicateName`), and a name no entry of any alternative declares is `document.unknownName`. `type at` a
  name takes the `:Type` field of the entry's alternative: the one the check chose, and for an entry not checked yet
  the one its head word names, or for a Map the first alternative that declares each of its labels and whose required
  fields it gives; an alternative without a `:Type` field selects no type. The canonical form, hash, wire format and
  generated code do not change. *Since: 0.7.0 — keyed Lists of a union.*
- The nearest field of an anchor's name wins, so a field that shares the name of a keyed List hides that List from the
  `name in` values in its record and below it. Name such fields apart: a target whose members name steps declares
  `members`, never `steps`, or its members would look up its own field.
- <a id="conditions-of-a-name"></a>`when t (#a, …)` after `name in f` restricts the clause to some records of a schema that
  serves many kinds: it applies where the Tag field `t` of the field's own record holds one of the listed tags, written or by
  the field's `default`. In any other record, also one whose optional `t` is left out, the value is one of the plain `:Text`
  or `:Tag` with its `max`: no List is looked up, a bare name is the error plain reading reports, and the value selects
  nothing, so a `type at` it is `document.missingAnchor`. `t` is never looked up in enclosing records.
- `or first` after `name in f` says what the value means when the document leaves the field out or holds `nothing` in it:
  the first name `f` declares. Such a name must exist, so where the clause applies a document without the List is
  `document.missingAnchor` and one with an empty List `document.unknownName`, both at the record, or at `nothing`. `type at`
  the field then takes the first entry's type. The value itself stays absent: no reader, encoding or generated model fills
  it in. A field without `optional` is still `document.missingField`. `or first` stands before `when`:

  ```gess
  tags :Kind as (#row, #slot, #fill)

  schema :View as {
    slots: :List(:Slot) max 8 default []
    body: :Node
  }

  schema :Slot as { name: :Tag max 32 key }

  schema :Node as {
    kind: :Kind block word
    slot: :Tag max 32 name in slots or first when kind (#slot) optional
    children: :List(:Node) max 16 depth 8 optional block body
  }
  ```

  Where a view declares the slots `#body` and `#aside`, `slot slot: #aside` names the second, `slot` alone the first, `slot
  slot: #foot` is `document.unknownName`, and `fill slot: #title` holds any tag. A `slot` in a view that declares none is
  `document.missingAnchor`; the List's `default` gives the document no List.

  Neither clause takes part in choosing a [union](#rules)'s alternative. An alternative with one of them is tried as its
  plain type; it takes a bare name as any `name in` does, whatever the List declares and whether the clause applies. A name
  that fails is an error of the document once the outermost union has chosen, at the first such value, and never leads to
  another alternative. Without either clause a name the List does not declare still does.
  *Since: 0.7.0 — `or first` and `when`.*
- `name in h.l` and `covering h.l by …` name entries of a List in another entry, see [below](#names-in-another-entry), and
  `@X in :P` names an entry that passes a rule, see [restricted handles](#restricted-handles).
- `with roots r, …` lets a path also start at a name that an entry of the root list `r` declares; the path continues
  in that entry's type. A root list is a keyed List of one schema, never of a union, whose schema also has one `:Type`
  field (the type). Roots are
  looked up like anchors and hold everywhere below them except in the entries of their own root list. A path that is
  only the name selects the entry's type as a path to a field of that type does, so for `relative to` and `relative to
  enclosing` a root whose type value is a List of one schema, a List type or a named one such as `:WorkflowSteps`,
  selects that schema.
  *Since: 0.7.0 — relative paths after a root.*
- `relative to enclosing g` reads a path that starts at its anchor in the type that `g` selects in the nearest record
  that encloses the field's own record and whose `g` selects a schema or the element schema of a List of one schema;
  a `g` that selects anything else, such as a Boolean or a Text, keeps the start of the records around it and is
  skipped, whether it starts at the anchor or at a root. `g` is looked up only outward, never in the own record, and
  must be a `path in` field of the same anchor. Without such a record the path starts at the anchor. Plain `relative` continues the enclosing field of the field's
  own name. `enclosing` after `to` always starts this form. `relative to g` reads it in the type the sibling field `g`
  selects, a `path in` field of the same anchor; a `g` that selects no record, or holds a value of another alternative of
  its union, is `document.unknownName` at the path. When the document leaves an optional `g` out or holds `nothing` in
  it, the path starts at the anchor, as a plain `path in` does, so a record without `g` reads such paths in the anchor's
  type, and `type at` the path takes what they select there; only `g` decides this, not the fields `g` itself is relative to. A required `g` that is absent is
  `document.missingAnchor` at the path, as a missing anchor is. *Since: 0.7.0 — an absent optional sibling.* Roots
  are not relative.
- `relative to enclosing g or t (#a: :A, #b: :B, …)` also lets an enclosing record start the path by its tag: `t`
  names a Tag field, closed or open, of the enclosing records, and each pair names a tag and the type a path starts in
  when that record's `t` holds the tag. A listed type is a schema, or a List of one schema, written in place or as a named
  type such as `type :Cells as :List(:GridCell) max 4`, whose element the path then starts in. The lookup stays outward
  and the nearest record wins: from the record around the field's own record outward, the first record that gives a start
  decides, trying first its `g` (as above, a `g` that selects a schema or the element schema of a List of one schema) and
  then its `t`, which gives the listed type of the tag it holds. A record that gives neither, because it lacks both, its
  `g` selects something else or its `t` holds an unlisted tag or nothing, is skipped. Without such a record the path
  starts at its anchor. The own record never counts, so the tag of a field's own record does not start its paths.
  `type at` such a path takes what it selects from the start the tag gives.

  ```gess
  schema :GridCell as { column: :Number integer between 0 and 9, row: :Number integer between 0 and 9 }
  tags :UI_Kind as (#grid, #empty, #text)
  type :UI_Path as :Text max 128 path in source with roots state relative to enclosing path or kind (#empty: :GridCell)
  ```

  In a document, `text column` inside an `empty` node checks against `:GridCell`, while the same path below a `grid`
  node reads in the type the grid's `path` selects. The schema check, made where the schema is reached as for the other
  anchors: a listed type that is not declared is `schema.unknownName`; a tag listed twice and a listed type that is no
  schema and no List of one schema (a scalar, a union, a List of a union or of a scalar, a List with `depth` or
  `covering`) are `schema.invalidAnchor` at the pair. One path type usually serves records of many kinds, so `t` need not
  fit every enclosing record: a record without a field `t`, one whose `t` is a closed Tag without the tag a pair lists, or
  one whose `t` alternative is no Tag never starts the path by that pair and is skipped. When the set is read, each
  listed tag is checked against the records of the set that can enclose a field of the clause, every use of a named
  type together: the records that reach a field's record through schemas and Lists, as for the other anchors, its own
  record only where it encloses itself. A listed tag that no `t` of these records can hold, as an open Tag holds any
  tag and a closed one its members, is `schema.invalidAnchor`, also where none of them has a field `t`. The error stands
  at the first use of the clause, by sources, declarations and fields in written order, and its first such pair: at the
  use for a named type, at the pair for a clause written in place.
  Like `with roots` and `relative`, `or t` and its `(` stay on the line of the path, so a line starting with `or` is
  `schema.syntax`; line breaks and comments may stand only between the parentheses and the pairs. *Since:
  0.7.0 — tag starts of enclosing records.*
- `covering f` without a `.` stands on a List whose element is a schema, or a union of schemas, with an `argument of f` field each.
- Each anchor is checked where the schema is reached: a missing one is `schema.unknownName` and one of the wrong type
  `schema.invalidAnchor` (`schema.invalidRoot` for a root list). A schema that no other declaration reaches is checked
  when the set is read, any other when it is bound or checks a document as a root. A type that a root reaches is checked
  with that root, so the [generation layout](#generation-layout), [generated value code](#tools) and
  `GesSchema.BindReached` (Swift `bindReached(parameters:)`) do not check it again where they bind the type on its own.
  *Since: 0.7.0 — reached types in the generation layout and generated code.* Siblings whose `relative to`
  form a cycle are `schema.cycle`.
- A dependent constraint makes no key and takes no default. A union holds one dependent value at most, which repeats the
  type name, and a `:Text` or `:Tag` with an anchor repeats its type name: to tell a text from a path, give each its own schema with one
  field, such as `[text: "Pressure"]` and `[path: fault.text]`. A dependent alternative has no type until a document gives
  it one, so the schema check accepts `from: :Text max 128 path in source | value: value of type`; in a document, the
  types such an alternative selects, those `type at f` takes or `value of t` holds, join the union's other alternatives
  under the [union rules](#rules), and two that repeat a type name, such as `:Text` held by `type` beside the path's
  Text, make the union `document.ambiguousUnion` at the value, whatever value is written, since no value could say which
  alternative it is. An alternative whose anchor gives no type takes no part. *Since: 0.7.0 — ambiguous unions.*
- In a document, a record's fields are checked in document order, except that a field comes before the fields that
  name it: its own record's dependent fields, and the fields whose nested records hold dependent fields that look it up
  outside their own record. Enclosing records are checked first. Bare names stand for these values as in
  [type-directed names](Documents.md#type-directed-names). Errors:

  | Code | Reported when | Position |
  | --- | --- | --- |
  | `document.missingAnchor` | the anchor a value depends on, or a required sibling `relative to` names, is absent or `nothing` in the document; also the List of a name left out under `or first`, and a name that selects nothing because its `when` does not apply | the value; the record or `nothing` for a name left out |
  | `document.unknownName` | a path names no field, continues past a field of no single schema, or a name, label or signature is not in its root list, handler or set, or a name left out under `or first` has an empty List | the value; the record or `nothing` for a name left out |
  | `document.fieldType`, `document.outOfRange` | a `type at` or `value of` value does not fit the selected field's union and constraints or the held type | the value |
  | `document.unnamedParameter` | a `:Handler in` value, or a handler a path starts at, has a parameter without a name (`_`) | the handler |
  | `document.duplicateArgument` | a second element of a covering List names a label | that element's label |
  | `document.missingArgument` | a label of the handler has no element of a covering List the document holds, even an empty one; an optional covering List that is absent or `nothing` is not checked | the List |
  | `document.duplicateName` | two entries of a root list declare one name | the second name |
  | `document.ambiguousName` | a path's first segment is declared by two roots, or by a root and a field of the type it would start in | the value |
  | `document.ambiguousUnion` | the types a dependent alternative of a union selects repeat a type name of another alternative under the [union rules](#rules) | the value |

- A value that a block, a change request or a host writes into a state is checked by the rules of its own type, outside
  any document: a `:Type` value names what the set declares within the field's bound, a named type as in a document, a `:HandlerSet` field takes any
  handler set, an anchored value is checked as its base type and a `type at` or `value of` value takes any data with a
  literal text. Anchors are not followed there.

- `:Type`, `:HandlerSet`, `:Handler in`, `type at` and `value of` are only for documents; a `:Text` or `:Tag` with an anchor
  encodes as its Text or Tag, and `covering` does not change a List's encoding. The [canonical form](#canonical-form)
  writes every constraint as written, so it belongs to the hash.

### Names in another entry

> **Since: 0.7.0**

A value may name something that another entry of a store declares: a view passes arguments to the parameters of the view it
uses and fills that view's slots. `h.l` stands for the keyed List `l` in the state of the entry that the handle field `h` names:

```gess
tags :UI_Kind as (#view, #fill, #slot, #row, #text)

handle @UI_View of :UI_View with id :Text max 64

schema :UI_View as {
  parameters: :List(:UI_Parameter) max 8 default []
  slots: :List(:UI_Slot) max 8 default []
  body: :UI_Node
}

schema :UI_Parameter as { name: :Tag max 32 key, optional: :Boolean default false }
schema :UI_Slot as { name: :Tag max 32 key, optional: :Boolean default false }
schema :UI_Pass as { name: :Tag max 32, value: :Text max 64 }

schema :UI_Node as {
  kind: :UI_Kind block word
  view: @UI_View optional
  passing: :List(:UI_Pass) max 8 covering view.parameters by name unless optional optional
  number: :Tag max 32 name in view.parameters optional
  slot: :Tag max 32 name in slots or first when kind (#slot) optional
  children: :List(:UI_Node) max 64 depth 24
    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)
    optional
    block body
}
```

- `h` is looked up as every anchor is: in the own record, then outward, where the nearest record whose schema declares the
  field decides, even when the document leaves it out there. Exactly one of its alternatives is a handle, whose type has a
  state schema; `l` is a keyed List of that state, as `name in` needs one. A name follows one handle only, so `h.a.b` is
  `schema.syntax`, and the `.` stands between the two names without spaces.
- `name in h.l` is the key of an entry of that List. It is always written with its sign, `#title` or `'title'`: the bare
  spelling belongs to Lists of the own entry. It selects no type, so a `type at` it is `schema.invalidAnchor`. With `or
  first` a name left out, or `nothing`, means the first key, which must exist.
- `covering h.l by n` reads a key from the field `n` of each element, as written or by its `default`. `by t (#a: n, …)`
  reads it in `n` only from elements whose Tag `t` holds `#a`; every other element gives no key. An element that gives a
  key no entry of the List has, and one that gives a key a second time, are errors, and every key of the List must be
  given. `unless b` excepts the keys of entries whose Boolean `b` is true. With `or first` all elements that give no key,
  bare handles among them, stand together once for the first key; so loose children beside a `fill slot: #body` fill a
  first slot `#body` twice. Without `or first` every element gives a key, or is outside the listed tags of `by t (…)` and
  counts for nothing.
- A List that the document leaves out, or that holds `nothing`, has no elements and is checked: `view view: @card` alone
  lacks every required parameter. This differs from `covering f`.
- `when t (#a, …)` restricts either clause as it does [a `name in`](#conditions-of-a-name), by the Tag `t` of the own
  record.
- Where the clause does not apply, or the document gives `h` no value, there is nothing to name: an element or a `name in`
  under a clause that applies that gives a key is `document.missingAnchor`, one that gives none is fine. A `name in` whose
  `when` does not apply is a plain Text or Tag. While `h` holds another alternative than a handle, its entry is known only
  when the program runs, and nothing is compared.
- None of this takes part in choosing a union's alternative, and the values keep their types, encodings and generated
  code. The entry a handle names is not known while a document is read alone: these names are compared only by the last
  step of [reading a store](Documents.md#reading-a-store), which therefore reports all errors of an entry, and by reading a
  [state document](Documents.md#state-documents) against stores. Checking a document against its schema alone, creating a
  store, [loading](HostRuntime.md#loading-stores) one into a host, commits, resolver answers and decoding compare none of
  them, so a host may hold names that fitted once.

With a view `card` that declares the parameter `title`, the slot `body` and the optional slot `aside`:

```gesd
:Store(@UI_View)
home: [
  body: view view: @card, passing: [[name: #titel, value: "Home"]] {
    row
    fill slot: #body
    row { fill slot: #aside }
  }
]
```

| Position | Code | Why |
| --- | --- | --- |
| 3:20, `@card` | `document.missingArgument` | the required parameter `#title` is not passed |
| 3:44, `#titel` | `document.unknownName` | `card` declares no such parameter |
| 5:16, `#body` | `document.duplicateArgument` | the loose `row` fills the first slot already |
| 6:22, `#aside` | `document.missingAnchor` | a `row` uses no view |

| Code | Reported when | Position |
| --- | --- | --- |
| `document.unknownName` | the List declares no such key, or no first one that `or first` stands for | the key; for a default the element; the first element without a key; the record or `nothing` for a name left out |
| `document.duplicateArgument` | an element gives a key that an earlier one gave | the same |
| `document.missingArgument` | no element gives a key of the List that `unless` does not except, one error for each | the handle |
| `document.missingAnchor` | a key is given where the clause does not apply or `h` has no value | the key |

The second position of each error but `document.missingAnchor` is the key of the entry that the handle names, when that
entry comes from a file. Errors at one position follow the fields of their record and then the List of the entry.

The schema check reports, where the schema is reached:

| Code | Reported when | Position |
| --- | --- | --- |
| `schema.unknownName` | `h`, `l`, `b`, a field after a tag, or a field after `by` that no element declares, is not found | the name |
| `schema.invalidAnchor` | `h` has no handle alternative or several, or a type without a state schema; a field that gives a key is no single Text or Tag as the key of `l` is, or is `optional` without `or first`; without `or first` and tags, an element is no schema with the field after `by`; no element is a schema; `t` is no closed Tag, cannot hold a listed tag or a tag is listed twice; `b` is no Boolean | the name or the tag |
| `schema.invalidRoot` | `l` is no keyed List | `l` |

### Restricted handles

> **Since: 0.7.0**

`@X in :P` is a handle that a document may point only at an entry whose state passes the rule of the [filtered
projection](#filtered-projections) `:P`. Where nothing can fill the slots of a view, a schema asks for one that needs none:

```gess
tags :UI_Kind as (#view, #list, #row)

handle @UI_View of :UI_View with id :Text max 64
handle @UI_Route of :UI_Route with id :Text max 64

schema :UI_View as {
  parameters: :List(:UI_Parameter) max 8 default []
  slots: :List(:UI_Slot) max 8 default []
  body: :UI_Node
}

schema :UI_Parameter as { name: :Tag max 32 key, optional: :Boolean default false }
schema :UI_Slot as { name: :Tag max 32 key, optional: :Boolean default false }

// Needs no slot filled.
projection :UI_Page of :UI_View as { slots } where slots[:all s where s.optional]

// Needs neither a slot nor an argument.
projection :UI_Plain of :UI_View as { slots, parameters } where
  slots[:all s where s.optional] and
  parameters[:all p where p.optional]

schema :UI_Route as { path: :Text max 128 key, view: @UI_View in :UI_Page }

schema :UI_Node as {
  kind: :UI_Kind block word
  view: @UI_View in :UI_Page when kind (#list) optional
  navigate: view: @UI_View in :UI_Page | path: :Text max 128 | back: :Tag(#back) optional
  children: :List(view: @UI_View in :UI_Plain | node: :UI_Node) max 64 depth 24 optional block body
}
```

- `in :P` follows the handle type and its `~` on the same line. `:P` is a projection that narrows the state schema of the
  handle type and has a `where`, its own or that of a projection it selects from, all of which the entry passes; the type may
  have a root. A rule reads Lists only when they are no `optional` fields, so declare them with `default []`.
- It stands wherever a handle type stands in a field or an argument: alone, as a union alternative, as a List element, as a
  handle Map's value and in a named type. It stands neither on a Map's key nor on a [party
  value](Network.md#party-values), which no document gives.
- It restricts only which entry a document may name. The handle reads the full state, unlike a [projected
  handle](#projections) `@X(:P)`, so `:P` need not stand in an [`owns` block](Network.md#owns-blocks). Its values, printed
  form, encoding, generated code and [generation layout](#generation-layout) are those of `@X`. Both may stand together:
  `@X(:Q) in :P`.
- `when t (#a, …)` after it restricts the rule to the records whose closed Tag `t` holds a listed tag, as it does for [a `name
  in`](#conditions-of-a-name); in any other record the handle may name every entry. `t` is a field of the record whose schema
  declares the handle field, so a value that a `type at` or `value of` field takes from such a field is not restricted by it,
  while one without `when` is.
- A union's alternative is chosen by the type alone, whatever entry the handle names. The rule is tested afterwards and never
  leads to another alternative, so `@X in :P | @X` is `schema.invalidUnion` as every repeated type name is.
- The rule is tested with the [names in another entry](#names-in-another-entry), in the last step of [reading a
  store](Documents.md#reading-a-store) and when a [state document](Documents.md#state-documents) is read against stores, on
  the checked state of the named entry, defaults and computed fields included. Entries may name each other and themselves. A
  handle whose entry is missing, has an error of its own or belongs to a type without a known store is not tested, and neither
  is an absent one. Checking a document against its schema alone, creating a store, loading one into a host, commits, resolver
  answers and decoding test no rule, so a host may hold a handle whose entry passed once.

An entry that fails is an error of the document, and the second position is the key of that entry when it comes from a file:

| Code | Reported when | Position |
| --- | --- | --- |
| `document.invalidEntry` | the named entry does not pass the rule of `:P` | the `@` |

A bare handle among the children of a `#view` node is also an element of a [covering](#names-in-another-entry) List; it gives no
key and stands for the first slot under `or first`. With `card` that declares a required slot `body`:

```gesd
:Store(@UI_Route)
home: [path: "", view: @home]
card: [path: "card", view: @card]
```

`view: @card` is `document.invalidEntry` at 3:28, for `@card` is no `:UI_Page`.

The schema check reports at the projection `schema.unknownName` when `:P` is not declared, and `schema.invalidProjection` when
it is declared but is no filtered projection of the handle type or stands on a Map's key. A `when` that does not fit has the
codes of the other clauses with `when`.

### Encodable and document-only types

Every type is valid in a schema. Only a type with a known width or a hard limit can
be encoded; binding a schema that reaches another type for encoding fails with
`schema.notEncodable`. Document checking accepts all of them.

| Type | Encodable | Document check |
| --- | --- | --- |
| `:Boolean`, numeric, `:Point`, `:Vector`, `:Box`, `:Disc` | yes | yes |
| `:Tag(#a, #b)`, `:Tag max n` | yes | yes |
| `:Flags(#a, #b)` | yes | yes |
| `:Text max n` | yes | yes |
| `:Bytes max n` | yes | yes |
| `:List(T) max n`, `:List(T) exactly n` with an encodable `T` | yes | yes |
| `:Poly max n` | yes | yes |
| `:Dice max n` | yes | yes |
| `:TypeName` with only encodable fields | yes | yes |
| `@Name`, `@Name~`, except an [attached type reached from its root's state](#handles) | yes | yes |
| `:Map(@Name → T) max n` with an encodable `T` | yes | yes |
| A union of encodable alternatives, such as `:Text max 8 \| :Unit \| :Nothing` | yes | yes |
| `:Tag`, `:Text`, `:Bytes`, `:List`, `:List(T)`, `:Map(@Name → T)`, `:Dice`, `:Poly` without a set or `max` | no | yes |
| `:Failure(#a, #b)` as an alternative, `with` an encodable schema if any | yes | yes |
| `:Map`, `:Range`, `:Series`, `:Message`, `:Handler`, `:Nothing` outside a union, `:Failure` without tags | no | yes |
| `:Type`, `:HandlerSet`, `:Handler in f`, `type at f`, `value of f` | no | yes |

### Source errors

Source errors use the phase `schema` with line and column, in the manner of
[document errors](Documents.md#errors). An error between two declarations, a repeated constant or a file constant that
takes a shared constant's name, also names the source, line and column of the other declaration. *Since: 0.7.0 —
the other declaration.*

*Since: Unreleased —* every source is read to its end, every rule is checked, and all errors of all sources are reported, also rules of other declarations beside a
**syntax error**, which is an error that one source alone shows while it is read: every `schema.syntax`, and the other codes where the source itself breaks their rule,
such as `schema.tooLarge` for a source over its size limit or the 65th route of a network. What one error costs is its [part](#parts-of-a-declaration), and an
error that another one may explain is [left out](#hidden-errors). Nothing of any source is declared as long as one has an error. Errors that depend on the values of
parameters or on a chosen root arise at [binding](#binding), one at a time.

The errors stand in the order of the sources as given, in each by place, then by code. Each has a range in lines and columns of Unicode scalars:

- It begins at the place of the error and covers the token there: a name with the `:`, `@`, `$`, `#` or `_` before it, a number, a quoted text or a symbol.
- An error that stands at the start of a declaration reaches through its name, as in `network :Main`. Where the name was not read, it covers the first word.
- Where no token begins, at a space, the end of a line or of the text, it is empty.

Errors with the same place and code are one error, with the text of the first in the order of the declarations. So a wrong field is one error, however many
schemas take it by `with`, messages encode it or projections show it.

#### Reading on after a syntax error

> **Since: Unreleased**

A syntax error costs the smallest **part** it stands in, which gives one error. A part is an entry of a list, or a whole declaration:

| Where | Parts |
| --- | --- |
| schema, `extend schema` block | each field, `let` and `with :Name` |
| projection | each field it takes |
| message | each argument |
| message set | each parameter and each message |
| network | each route, `party` and `trim`, and in the braces of an `owns` route each line |
| extension | each function or predicate, with its arguments and its result |
| external type | each field, and each constructor with its arguments |
| set of imports | each import |
| constant, parameter, tag set, named type, handle type, `module` | the whole declaration |

Where the head of a declaration is broken, nothing behind it is read, also not its braces. A broken `module` line leaves the source without a module.

Behind a broken part, reading goes on at the first of these places, outside quoted texts and comments:

1. An entry of the same list: behind a comma or at the start of a line, outside all brackets opened since the part began, stands what an entry of the list begins with, such as
   `name:`, `let name be` or `with :Name` in a schema, or `function` or `predicate` in an extension. It lies at the error or behind it.
2. The closing bracket of the list. A `}` closes every parenthesis opened behind its `{`.
3. A line that begins like a declaration. It ends every open list. Role words, the keyword and what must follow it have to stand there, such as
   `schema :Name as`, `message Name(` or `constant $name be`, because a field may be named `message` or `type`.

What lies between is skipped without an error. Where such a line stands at the place of an entry, the closing bracket in front of it is missing:
`Expected '}'.` is reported at the start of the line, and the declaration is read. Between two arguments of a message that only lack their comma,
`Expected ','.` is reported at the second, which is read too. Rules about a whole list, such as that a network has a route, are not checked where one of its
parts is broken.

What follows a comma is no entry where a `)` or `]` closes on the same line without having been opened: in `a: :Point x: 0m, y: 0m)` the `y:` belongs to the broken field.
A `}` where reading failed is one too many, and closes nothing, where something other than a comma, a `}` or a declaration follows it on its line.

There is no limit on the number of errors, and the time to find them grows in step with the length of the source.

#### Parts of a declaration

> **Since: Unreleased**

Each part of this table is judged on its own and has at most one error for what it says itself:

| Declaration | Parts |
| --- | --- |
| each with a name | its name: reserved, built-in, used twice, a constant that takes the name of a shared one |
| `module` | its name |
| constant, parameter | its name only; a value that does not fit is an error of the part that uses it |
| tag set | the list of its tags |
| named type | each alternative; the union as a whole |
| schema | each `let`; each `with`; each field; a second List with `depth`, its block form, its packed width, and that it leads back to itself or nests too deep |
| field, argument, parameter of a set | each alternative of its type with bounds, step, delta range and limits; its anchor clause; that it can be encoded, where a wire root reaches it; the union as a whole; its name and markers; its default; its expression |
| projection | its source; each field it takes; its rule |
| message, message set | each argument or parameter; its tags; each message of the set |
| handle type | its state; its root; its id or part; its version; `on remove`; the times of a lease |
| `extend schema` | the schema it names; each field |
| extension | its namespace; for each function or predicate its signature, each argument and its result |
| external type | each field; for each constructor its labels and each argument |
| network | each `party`; each route with its root, class and rate; the handles a route carries; each line of `owns`, its change rule and its visibility rule; each `subscribes`; the lease types of an `owns` route |
| set of imports | that it includes itself or nests too deep |

An alternative owns everything inside it, such as the element type of a List. The union as a whole, such as two alternatives of one kind, is judged only where each alternative is sound.

The first declaration of a name counts for all its uses. Each later one is one error, `schema.duplicateName`, which names the first, and is then judged by its own
rules. A declaration with a broken rule or a syntax error behind its name takes part.

Declarations that lead back to each other are one error, at the first of them in the order of the errors, and a chain that nests too deep is one where it passes the limit.

#### Hidden errors

> **Since: Unreleased**

An error that only follows from another one is not reported, because it would vanish with the repair of the first. Where a rule cannot tell whether its input is whole, it says nothing;
the error that hides another always stands in the list itself.

- **Broken parts.** A part with an error is broken, and so is each part that needs a broken one, without an error of its own: a default or an expression that reads a
  broken field, a route that sends a broken message.
- **Names in broken parts.** A name is not reported as missing where a part that was not read may declare it. A broken declaration may declare its first two names, of
  which one may be a misspelled keyword, and each name behind a declaration keyword or in front of the `as`, `of`, `with` or `(` of a declaration inside it. Where no name can be read, it may declare any name of its
  kind, and a source over its size limit any name at all. A broken constant or parameter that is not `shared` hides its name in its own source only.
- **Incomplete declarations.** One with a part that was not read is known with its other parts and may have more fields, and a field it lacks is not reported where it may have it:

  | Cause | Fields it may have |
  | --- | --- |
  | a broken entry, and what reading skipped behind it | the first two names of the entry, and each `name:` and `let name` in the skipped text; in a projection each name |
  | text directly behind the declaration that is none, as after a `}` or `)` too many | the same of that text; any field where it holds a `with :` |
  | a broken head | any field |
  | a `with :Name` that cannot be read, or that names no schema or one that leads back | any field |
  | a `with` or a projection of an incomplete declaration | what that one may have, except names that the `with` leaves out |
  | an `extend schema :Name` with a broken entry, or that is refused | its names, for `:Name` |
  | an `extend schema` with a broken head | any field, for the schemas it may name |

  Rules about the whole of an incomplete declaration are not checked, such as its packed width, a required field that a record default leaves out, an anchor not found
  below it, or, for a network, a missing route, owner or view.

#### Error codes

| Code | Condition |
| --- | --- |
| `schema.syntax` | the source does not match the grammar |
| `schema.duplicateName` | a name repeats within its namespace, two of message, message set and [set of imports](#sets-of-imports) (*Since: Unreleased*) share a name, a set parameter is named `message`, a schema, message or message set takes the name of a built-in type or `Record`, or an [external type](#external-types) a field, an argument or a set of labels, or an [extension](#extensions) repeats a signature, an argument name, or a name as function and predicate or as function and namespace, or an [added field](#added-fields) a name its schema has (all *Since: Unreleased*) |
| `schema.unknownName` | a type, handle type, message, constant, let or parameter is not declared, the anchor or root of a [dependent field](#dependent-fields) is not found, the field that `when` names is none of its own record, a name of [`h.l`, `by` or `unless`](#names-in-another-entry) or the projection of [`@Name in :P`](#restricted-handles) is not declared (all *Since: 0.7.0*), `:Type of :Name` names neither a schema nor a named type nor a tag set, a step, delta range or `max` names no let of its schema, or a default names neither a field nor a let |
| `schema.reservedName` | a schema, external type, named type, tag set, network, message, message set or handle type takes a [reserved name](#reserved-names), `Ges` followed by an uppercase letter *Since: 0.7.0*, or an [extension](#extensions) block the namespace `host`, `geometry` or one below them, or a source the [module](#schema-modules) `ges` or one below it (both *Since: Unreleased*) |
| `schema.ambiguousName` | a root named by the API or a tool is written plainly, but a message or message set and a schema or network both take the name |
| `schema.cycle` | schema references form a cycle, references or `:List` types nest more than 32 levels, sibling defaults form a cycle, sibling `relative to` paths do, a [computed field](#computed-field-order) needs itself through a recursive List, an [added field](#added-fields) closes a cycle or nests too deep, then at that field, or a [set of imports](#sets-of-imports) includes itself or nests too deep (both *Since: Unreleased*) |
| `schema.unitMismatch` | a bound, step, delta range or default has another unit than its field, a `max` names a let with a unit, or a computed expression combines units that have no result unit or gives another unit than its field, or a function, root or power reads a unit it does not take or a quantity's power has no literal exponent |
| `schema.invalidRange` | a lower bound is not below its upper bound |
| `schema.invalidStep` | a step is not positive, not exact, or a bound or delta range is no multiple of it |
| `schema.invalidConstraint` | `integer` with `step` or on a Percentage, a Dice constraint other than a range, a `max` that is not positive, `step` or `delta within` without a range, `delta within` without a step or not narrower than the field, a `max` that names a let other than a positive whole Number below 10^12, a `depth` other than on a field's List of its own schema, a second `depth` in a schema, or a depth of 1, or `exactly` with `depth` or on a [keyed list](#keyed-lists), or [`unit`](#the-unit-word) as the unit of a type outside `extension` and `external` blocks *(Since: Unreleased)* |
| `schema.notEncodable` | encoding reaches a document-only type, or a schema with [added fields](#added-fields), then at the block (*Since: Unreleased*), also when the sources are read for a [wire root](#roles) |
| `schema.invalidKey` | a `key` breaks the [key rules](#rules), which a handle field does too |
| `schema.invalidAnchor` | the anchor of a [dependent field](#dependent-fields) has the wrong type, a `covering` List has an element without an `argument of` field, or a tag start of `relative to enclosing g or t (...)` repeats a tag, lists a type that is no schema and no List of one schema, or lists a tag that the `t` of no record that can enclose a field of the clause can hold, or a `when t (...)` whose `t` is no closed Tag, lists a tag that `t` cannot hold, or repeats a tag, or a [name in another entry](#names-in-another-entry) whose handle, `by` or `unless` field does not fit *Since: 0.7.0.* |
| `schema.invalidRoot` | a field that `name in`, or `l` of `h.l`, names is no keyed List: no List of one schema, or of a union of schemas, whose alternatives each have one `:Text` or open `:Tag` key of the same name and kind; or one that `with roots` names is no List of one schema or has no `:Type` field *Since: 0.7.0.* |
| `schema.invalidUnion` | a union alternative repeats a type name, for a Quantity, and in an [extension or external type](#extensions) for every type with a unit (*Since: Unreleased*), with its unit, also `@Name` beside `@Name~` or two dependent values, or has `delta within`, or a union with `:Nothing` is `optional`, or two alternatives with a [block form](#block-forms) share a head word, or a [`:Failure`](#failures) stands alone, twice or with a label |
| `schema.invalidBlock` | a [block marker](#block-forms) breaks its rules: `block value` or `block body` in a schema without `block word`, a second `block word`, `block value` or `block body` (also through `with`, then at the `with`), `block word` on a field that is no closed Tag or whose tags include `#true`, `#false` or `#nothing`, `block body` on a field that is no single `:List(...)`, or any marker on a computed field *Since: 0.7.0.* |
| `schema.invalidBound` | an `integer` bound is fractional or outside Int64, or a Dice bound is outside `1` to `2^31 - 1` |
| `schema.tooWide` | a quantized field exceeds the [limits](#quantization), a bound or default of a fractional field or a fractional let becomes infinite or zero in binary64, or Flags have more than 64 members |
| `schema.tooLarge` | the [largest encoding](#largest-encoding) exceeds its limit or overflows, or a [network](Network.md#declaration) has too many routes |
| `schema.invalidRole` | a role stands on a declaration that cannot take it, is no role word, or names an invalid group |
| `schema.duplicateRole` | a declaration has a second `wire` or a second `model` role |
| `schema.packedField` | a [packed schema](#packed-schemas) holds a field without a fixed width, an `optional` field, a key, a union or a computed field |
| `schema.packedTooWide` | a packed schema's fields take more than 64 bits or more than its declared `packed(n)` |
| `schema.invalidAbstract` | an abstract schema is a field type, list element, union alternative, a bound or checked root, or a model root |
| `schema.computedMayBeAbsent` | a required [computed field](#computed-fields), the rule of a [filtered projection](#filtered-projections) or a [visibility rule](Network.md#visibility-rules) reads an optional field that may be absent without `has value` or `default`; a party value, which may be absent too, never asks for a guard |
| `schema.invalidExpression` | a [computed field](#computed-fields) has another type than its expression, constraints other than `integer`, an [`integer`](#computed-integers) expression that is not whole or may leave Int64 (*Since: 0.7.0*), a key or optional Boolean, reads a type or name it cannot (a later computed field of its schema, a union, a reserved GES name without backticks, an optional list in an aggregate or selector, a second variable in one), has a condition in a [selector](#computed-selectors) that is no Boolean, gives `hypot` or `atan2` another number of arguments, combines operands without a value, compares [tags or handles](#computed-comparisons-of-tags-and-handles) otherwise than with `=` or `<>` of one kind or never equally, or a sum of quantities or percentages stands inside arithmetic; the rule of a [filtered projection](#filtered-projections) or a [visibility rule](Network.md#visibility-rules) gives no Boolean; `self` or `party.name` stands outside a visibility rule, or `party` without `.name`; a [meta member](Network.md#visibility-meta-members) of a handle stands outside a visibility rule or names a root, id or part its handle does not have or that is a Text *(Since: 0.7.0)* |
| `schema.invalidExtension` | an [extension](#extensions) gives an argument or result, or an [external type](#external-types) a field or argument, a limit, anchor or field marker, or an extension's namespace begins with `integer` or `degree` *Since: Unreleased.* |
| `schema.invalidExternal` | an [external type](#external-types) stands where a value needs an encoding or a description, outside the fields and arguments of `external` and `extension` blocks, or an argument of a constructor names no field *Since: Unreleased.* |
| `schema.invalidExtend` | an `extend schema` block names a schema that is not `open` or a projection, an [added field](#added-fields) is not `optional`, has a key, default, expression, block marker or List with `depth`, or stands beside a `let` or `with`, or a declaration that cannot be `open` is *Since: Unreleased.* |
| `schema.invalidRoute` | a [network route](Network.md#declaration) breaks its rules |
| `schema.duplicateRoute` | a network says [`trim text from client`](Network.md#trimmed-text) twice, a [network route](Network.md#declaration) repeats a root with the same side and verb, a second `owns` names the same handle type, a second `subscribes` the same view, or an [`owns` block](Network.md#owns-blocks) lists a view or attached type twice |
| `schema.invalidHandle` | a [handle declaration](#handles) has a bound that is no literal or constant, a revision `max` that is no literal or constant, a hash other than `#ges`, `#sha256` or `#sha1`, a state that is not a declared non-abstract schema, a root that is no declared handle type or has a root itself, a [lease type](#leases) that has no state, whose root has none or already has a lease type, or whose `idle` or `grace` is no time or outside its bounds, an `on remove` clause of a type that is not `keyed by` a root, `on remove cascade` or `on remove restrict` where the type or its root has no state, `versioned by hash(#ges)` without a state, an id or part that is no id type nor a named type of one such alternative, an [id of several values](#ids-of-several-values) with a type it cannot hold or a longest text of more than 4096 bytes, or a role; a `~` on a type without a version; a Map key other than one handle type without `~`; an `owns` route of an attached type |
| `schema.invalidProjection` | a [projection](#projections) names a source that is no declared non-abstract, unpacked schema or projection, a field the source or a Record on a path lacks, a path through anything but a Record or into a handle, a field twice, a computed field or a field of a recursive List, or projections form a cycle; `@Name(:P)` names no projection of the handle type, an attached or stateless type, or stands beside `@Name` of the same type in one union; `@Name in :P` names no [filtered projection](#restricted-handles) of the handle type or is a Map's key; in a network, an `owns ... as :P` whose `:P` does not narrow the state, or a route from the owner that carries the type in a view the network does not [list](Network.md#reading-handles) *Since: 0.7.0.* |
| `schema.invalidDefault` | a [default](#defaults) lies outside its field's range or off its step, is fractional for an `integer` field, is no tag of the set, is a tag or text longer than `max`, has another kind than its field, stands on a key, a union, a dependent field or an optional field or argument with a literal, is no literal on an argument, names a sibling of another type or optionality, or names one for a type that generated code declares per field; a default of a [fixed List](#fixed-lists) that is no literal or record default of its single element type, a record literal on a field that is not one schema, or that names an unknown or computed field, a field twice, a field without a literal, a let or a parameter, or leaves out a required field without a default |

`schema.notEncodable`, `schema.invalidRange`, `schema.invalidStep`, `schema.invalidBound`,
`schema.invalidConstraint`, `schema.tooWide` and `schema.tooLarge` can also arise at binding,
when a parameter determines the range.

## Binding

Binding fixes every parameter that a root schema reaches:

```text
bound = schemas.Schema(root).Bind({ worldWidth: 5000m, worldHeight: 5000m })
```

Parameters are never bound per record. A bound schema is immutable, holds every width
and layout, and can be shared by any number of encoders and decoders. Binding needs
neither a compiler nor a VM.

A file can be bound any number of times with different values, also within one
session, and each binding is an independent encoder and decoder. A session can thus
serve two zones of different size at once:

```text
smallZone = schemas.Schema("ZonedPosition").Bind({ zoneSize: 500m })
largeZone = schemas.Schema("ZonedPosition").Bind({ zoneSize: 4km })
```

The wire does not say which binding a record uses; the caller knows it from its
context, such as the zone of a connection or channel. A binding has its own widths, so
a record belongs to the binding that wrote it. Bindings
share nothing mutable and cost nothing per record.

Parameters are supplied by name, as an exact literal such as `5km` or as a number in base
units. A parameter without a value fails binding with `schema.unknownName`. When several files reached by a root declare a
parameter of the same name, they must declare the same kind and unit, and share the
value; otherwise reading the sources fails with `schema.duplicateName`.

Each parameter value must have the declared kind and unit. It converts to an exact
decimal: an Int64 directly, a Binary64 through its shortest
[roundtrip text](Semantics/Numbers.md#numeric-text-output-and-roundtrip). Binding
checks that every range is valid, every bound a multiple of its step, every delta range
narrower than its field, and the [largest encoding](#largest-encoding) within its limit.
GES sets no world size; only the limits apply.

### Largest encoding

A bound schema has `MaxByteCount`, the size of its largest top-level encoding. It is computed at binding with checked arithmetic, counting every optional as
present, every Text, Bytes, List and Dice at its `max` and a [fixed List](#fixed-lists) at its `n`, and every union as its index and its largest alternative. A schema counts the larger of its largest
full record and its largest [delta](#deltas), so one buffer serves both: a Boolean's delta costs its change bit, and a field with a delta range its change bit, the
fallback bit and the larger of both widths. It may be at most 67 108 864 bytes (64 MiB), enough for 16 million packed records of 32 bits.
Exceeding this, or an overflow while computing it, fails binding with `schema.tooLarge`.
A [keyed list](#keyed-lists) counts its form bit and the larger of the whole list and its
element form: three counts and `max · (position + the larger of the largest element and its largest
delta without the key)`. That is the worst case for `removed + changed <= max` and
`changed + added <= max`, because the size is linear in `changed`, so one of both ends gives the largest.
A message set adds its parameters and its index to the bits of its largest member, before rounding up to bytes.
A bound layout has at most 1 048 576 fields, counting each use of a referenced schema and each
List element type once; more also fails with `schema.tooLarge`.

A List element and a Poly point must have at least one bit, or `schema.notEncodable` fails
binding: only then does the data limit the count. A `:Tag` with one tag, a schema without fields
and a wrapping field whose period is one step have no bits, so a Poly whose block names only such
axes has points without bits.

## Schema hash

Every schema, message and message set has a 64-bit hash that checks version equality.
It is not sent with records: the caller compares it at connection setup or stores it in
its own header, and there is no compatibility between different hashes. It is no
security measure.

A bound member of a message set reports the hash and binding hash of its set, not those of
its own declaration: its records exist only within the set's encoding, which starts with the
member index, so the set's hash is the one that the two sides of a connection compare. The
member's declaration keeps its own hash, as every declaration does.

The hash runs over a [canonical form](#canonical-form), never over source text.
Comments, layout, file boundaries, declaration order outside the reached declarations,
[roles](#roles) and the spelling of literals do not change it, so `50kN` and `50000N` hash alike. Field
order, types, bounds, steps and delta ranges do.

The hash is FNV-1a 64 (offset basis `14695981039346656037`, prime
`1099511628211`) over the UTF-8 bytes of the canonical form. On the wire it takes 8
bytes in little-endian order; as text it is 16 lowercase hexadecimal digits of the
number.

### Canonical form

The canonical form is UTF-8 text. Each line ends with one line feed, tokens are
separated by one space, and nothing else is added.

1. The first line is `gess1`.
2. One `parameter` line follows for every parameter reached, in ascending
   [scalar order](Semantics/Text.md) of the name.
3. The declarations follow, starting with the root. Each one reached is written once,
   when first reached in a depth-first walk through its fields in order.

```text
parameter <name> <kind>
schema <TypeName> [packed <width>]
let <name> <kind> <number>
field <name> <type>
computed <name> <kind> [integer] [optional] <expression>
message <MessageName> [tags <#tag> ...]
argument <name or _ name> <type>
messages <MessageName>
argument <name or _ name> <type>
member <MessageName>
handle <HandleName> [attached <HandleName> | keyed <HandleName>]
stateless
id <type>
part <type>
version <version>
```

A [handle type](#handles) is a declaration reached like a schema. Its `handle` line names its form: ` attached <Root>`
or ` keyed <Root>` for a type with a root, nothing for a type `with id`; a [lease type](#leases) writes ` keyed <Root>` and neither of its times. A stateless type then writes `stateless`. A
type `with id` writes `id`, a type with a root and a part `part`; a part-less type writes neither. An
[id of several values](#ids-of-several-values) writes `id set <n> <type>` for a List and `id record { <field> ; <field> }` for a
schema, each field as in a `field` line without that word, without `untrimmed` and without the schema's name: the names of the
fields are part of the text, the name of the schema is not (*Since: 0.7.0*). Every type that is
not attached writes `version`, where `<version>` is `none`, `hash(#ges)`, `hash(#sha256)`, `hash(#sha1)` or
`revision Number integer`, the last with ` between 0e0 and <n>` for `revision max n`. A type with a root is followed by
its root's declaration when first reached. Its state schema is not written, so the three forms of one name, id or
part and version have different hashes. The *handle hash* of a type is FNV-1a 64 over `gess1` and its declarations,
so the [network hash](Network.md#network-hash) can name it.
Its *link hash*, which a Program records for the type, runs FNV-1a 64 over the same text followed by the line
`state <hash>`, where `<hash>` is the state schema's hash as 16 lowercase hexadecimal digits; it therefore covers the
name, the form, the id, part and version and the state schema. A stateless type has no state, so its link hash is its
handle hash. *Since: 0.7.0.*
When the state schema has [projections](#projections) in the schema set, the link hash adds one line
`projection <Name> <hash>` per projection of the handle type, in scalar order of the name, after the `state` line,
with the projection's schema hash, so a Program and a host agree on what each projection reads; without projections the
link hash is unchanged. A projection's own canonical form is that of a schema with its taken fields, under its own name.
*Since: 0.7.0 — projections.*
A [filtered projection](#filtered-projections) adds, after those fields, one `where <rule>` line per rule of the
projection and of the projections it selects from, the innermost source's first, in the prefix form of computed fields.
Each `where` line is followed by the fields of its source that the rule reads, directly or through computed fields, in
the source's order: `reads field ...` as a `field` line and `reads computed ...` as a `computed` line, so a change of
what the rule reads changes the hash. *Since: 0.7.0 — filtered projections.*

A message set writes one `argument` line per [parameter](#set-parameters) after its `messages` line, before its `member`
lines; a set without parameters writes none, so its form stays that of 0.6.0.

A [packed schema](#packed-schemas) adds ` packed` and its word's width, declared or chosen, to its `schema` line, so packing
changes the hash. A schema writes its lets right after its `schema` line, in declared order, so where they stand among the fields does
not matter; `<kind>` is `Number`, `Percentage` or `Quantity(<portable unit name>)`, as for a parameter. Its computed fields
follow its fields, in the order they read each other, with the kind `Boolean` besides; the expression is a prefix form in
parentheses: `(field a b)` for `a.b`, `(item b)` for a projected element, literals as `(number <n>)`, `(percentage <n>)`,
`(quantity <unit> <n>)`, `(true)`, `(false)` and `(tag <name>)` (*Since: 0.7.0*) with constants and lets replaced by their values, and every operation as
`(<name> <operands>)`: `negate`, `not`, `abs`, `add`, `subtract`, `multiply`, `divide`, `less`, `lessOrEqual`,
`greater`, `greaterOrEqual`, `equal`, `notEqual`, `and`, `or`, `choice` with values and conditions in pairs and the
fallback last, `min`, `max`, `clamp`, `default`, `hasValue`, `sum` with the list and an optional projection, `count` with
the list and an optional condition, `any` and `all` with the list and the condition (*Since: 0.7.0*), and
the functions `power` (also for `²` and `³`, whose exponent is `(number 2e0)` or `(number 3e0)`), `sqrt` (also for `√`),
`cbrt`, `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `atan2`, `hypot`, `exp`, `ln`, `floor`, `ceil`, `truncate`,
`roundHalfEven`, `roundHalfUp`, `roundHalfDown`, `rad` and `deg`. A name in backticks is written as its plain name.
A [visibility rule](Network.md#visibility-rules) writes `self` as `(self)`, `party.name` as `(party <name>)` and a
[meta member](Network.md#visibility-meta-members) as `(meta <name> <handle>)`, with `root`, `id` or `part` and the
handle's own form, so `self.@root.@id` is `(meta id (meta root (self)))` (*Since: 0.7.0*).
The variable of a projection or condition is not written, so renaming it keeps the hash.

`<type>` is written as:

| Source | Canonical |
| --- | --- |
| `:Boolean` | `Boolean` |
| `:Number`, `:Percentage` | `Number`, `Percentage` |
| `:Quantity(unit)` | `Quantity(<portable unit name>)`; `:Quantity(none)` is `Number` |
| `:Point(unit)`, `:Vector(unit)`, `:Box(unit)` | `Point(<portable unit name>)`, `Vector(...)`, `Box(...)`; no unit or `none` is `Point(none)` |
| `:Poly(unit) max n` | `Poly(<portable unit name>) max <n>`, `Poly(...)` without `max` |
| `:Disc(unit)` | `Disc(<portable unit name>)` |
| axis block | after the type, `{ <axis> <constraints> ; ... }` in order x, y, z, radius |
| `:Tag(#a, #b)`, `:Tag max n`, `:Tag` | `Tag(#a #b)`, `Tag max <n>`, `Tag` |
| `:Flags(#a, #b)` | `Flags(#a #b)` |
| `:Text max n`, `:Text` | `Text max <n>`, `Text`, then ` untrimmed` when written, also before an anchor below |
| `:Bytes max n`, `:Bytes` | `Bytes max <n>`, `Bytes` |
| `:Date between 'a' and 'b'`, `:Instant`, ... | `Date between "<a>" "<b>"`, `Instant`, ...: the type, then the bounds as [written texts](Semantics/Time.md#writing) in double quotes *Since: 0.7.0.* |
| `:Duration exact between 'a' and 'b'`, `:Duration calendar` | `Duration exact between "<a>" "<b>"`, `Duration calendar`, `Duration` *Since: 0.7.0.* |
| `:Dice max n between a and b`, `:Dice` | `Dice max <n> between <a> <b>`, each part only when written; `Dice` |
| `:List(T) max n`, `:List(T) exactly n` | `List(<T>) max <n>`, `List(<T>) exactly <n>`; `List(<T>)` and `List` without `max` or `T`; ` depth <d>` follows a [recursive List](#recursion) |
| `:TypeName`, `:Map`, ... | `TypeName`, `Map`, ... |
| `:Failure(#a, #b) with :Name`, `:Failure` | `Failure(#a #b) with <Name>`, `Failure`, each part only when written; the schema is reached like a reference *Since: Unreleased.* |
| `@Name`, `@Name~` | `@Name`, `@Name~` |
| `@Name(:P)`, `@Name(:P)~` | `@Name(P)`, `@Name(P)~` *Since: 0.7.0.* |
| `@Name in :P when t (#a, …)` | the handle type as above, ` in <P>`, and ` when <t> (<#tag> …)` when written; the rule of `P` is not written, so it changes only the hash of `P` *Since: 0.7.0.* |
| `:Map(@Name → T) max n` | `Map(@Name -> <T>) max <n>`; `Map(@Name -> <T>)` without `max` |
| `:Type`, `:Type handle`, `:Type schema`, `:Type named`, `:Type of @Name`, `:Type of :Name` | `Type`, `Type handle`, `Type schema`, `Type named`, `Type of @Name`, `Type of Name`, where `Name` is a schema, a named type or a tag set *Since: 0.7.0.* |
| `:HandlerSet`, `:Handler in f` | `HandlerSet`, `Handler in <f>` |
| `:Text … path in f with roots r, s relative to g` | `Text … path in <f>`, then ` with roots <r> <s>` and ` relative`, ` relative to <g>` or ` relative to enclosing <g>` when written, the last followed by ` or <t> (<#tag> <type> …)` for a tag clause, each pair in written order and a named type as the type it stands for, such as ` or kind (#empty GridCell #stack List(GridCell) max 4)`; a listed schema is written by name and not reached (*Since: 0.7.0 — tag starts of enclosing records*); `Text … name in <f>`, `Tag … name in <f>`, each followed by ` or first` and ` when <t> (<#tag> <#tag> …)` when written, the tags in written order (*Since: 0.7.0*); `<f>` is `<h>.<l>` for a List in another entry; `Text … argument of <f>` |
| `type at f`, `value of f` | `type at <f>`, `value of <f>` |
| `covering f` | after a List, ` covering <f>` |
| `covering h.l by t (#a: n, …) or first unless b when k (#c, …)` | after a List, ` covering <h>.<l> by <n>` or ` covering <h>.<l> by <t> (<#tag> <n> …)`, then ` or first`, ` unless <b>` and ` when <k> (<#tag> …)` when written; pairs and tags in written order, separated by a space *Since: 0.7.0.* |

A numeric type is followed by its constraints, and any field or argument then by its
marker, in this order: `integer`, `between <a> <b>` or `wrapping between <a> <b>`,
`step <s>`, `delta <d>`, then `optional` or `key`, then `default` and a number, `true`, `false`, `#<tag>`, a text in
double quotes with each `"` doubled, as in `"say ""hi"""`, which for a [date and time](#date-and-time) field is the written
text of its value, so `'1700'` and `'17:00'` hash alike, `field <name>` for a sibling, `[]` for an empty List, or a record literal: `[:]`, which is also an empty Map, or `[<name>: <value>, ...]` with the named fields in the order of
their schema, each value written like a default and a nested record literal again in brackets. A union writes its alternatives in
source order with ` | ` between them, also inside `List(...)`; the marker follows the last
one. A [block marker](#block-forms) is not written, like a [role](#roles), so it changes no hash. Unit names are the
[portable names](Language.md#quantities). A bound is a number or a parameter name.

A number is its exact decimal value in base units, written `<significand>e<exponent>`:
the significand is an integer without trailing zeros, with a leading `-` when negative,
and zero is `0e0`. Prefixes and percent signs are applied first, and constants are
replaced by their values, and so are lets where a field names them, also as a default. So `1cm`, `0.01m` and `10mm` are all `1e-2`, and `135` is
`135e0`, `5km` is `5e3`.

```text
:Quantity(N) between 0kN and 50kN step 0.01kN
:Quantity(N) between 0N and 50000N step 10N
```

are both `Quantity(newton) between 0e0 5e4 step 1e1`.

### Extension hash

> **Since: Unreleased**

The canonical form of a schema leaves out [added fields](#added-fields). The extension hash covers them for a declaration and everything it
reaches, also through added fields, so that tools and an embedding can compare two sets: `GesSchema.ExtensionHash` and, for the state of a handle type,
`GesHandleType.ExtensionHash`, 0 for a type without state. It is 0 when no schema that the declaration reaches has added fields, and else the FNV-1a 64
hash of UTF-8 text written like a [canonical form](#canonical-form):

1. the line `gess1 extend`;
2. the `parameter` lines of the parameters that only added fields reach, in ascending name order;
3. for each reached schema with added fields, in ascending name order, the line `extend <TypeName>` and the `field` lines of its added
   fields in ascending name order;
4. the lines of the schemas that only added fields reach, in ascending name order, each without its own added fields;
5. then the lines of the handle types that only added fields reach, in the same way.

So the order of sources, blocks and added fields does not count, while every other change of what the blocks add does. For
`:Composition` [above](#added-fields) it is `8349443bb39d7141`, over

```text
gess1 extend
extend Components
field repairKit RepairKit optional
schema RepairKit
field charges Number integer between 0e0 9e0
```

A projection does not reach the fields its source gets. No GES rule compares the hash; a Program and a host with different ones
link.

### Binding hash

Parameter values are not part of the schema hash, because they change per map. The
caller exchanges them and passes them to both sides. A bound schema also offers a
binding hash, so that differing values show up in one comparison. It is FNV-1a 64 over
one line with the schema hash as text, then one line `<name> <number>` for every
parameter in ascending scalar order.

### Hash vectors

The `Drone` of the [worked examples](#drone) has this canonical form and the hash
`585afee9e1eddd77`:

```text
gess1
schema Drone
field id Number integer between 0e0 255e0 key
field x Quantity(meter) between -2e2 2e2 step 5e-2 delta 155e-2
field y Quantity(meter) between -2e2 2e2 step 5e-2 delta 155e-2
field heading Quantity(degree) wrapping between 0e0 36e1 step 5e-1 delta 155e-1
```

The `Bot` of the [source example](#source-language) has the hash `baecf12abb34e7c1`.
Bound with `worldWidth = worldHeight = 5000m` its binding hash is `551dd726cf2392d4`, with
`worldHeight = 2km` it is `358d9465639111b1`:

```text
gess1
parameter worldHeight Quantity(meter)
parameter worldWidth Quantity(meter)
schema Bot
field id Number integer between 0e0 65535e0 key
field x Quantity(meter) between 0e0 worldWidth step 1e-2 delta 127e-2
field y Quantity(meter) between 0e0 worldHeight step 1e-2 delta 127e-2
field heading Quantity(degree) wrapping between 0e0 36e1 step 1e-1 delta 8e0
field turretBearing Quantity(degree) wrapping between 0e0 36e1 step 1e-1 delta 8e0
field radarBearing Quantity(degree) wrapping between 0e0 36e1 step 1e-1 delta 8e0
field health Number integer between 0e0 135e0
field firing Boolean
field shielded Boolean
field overheated Boolean
```

## Wire format

### Bit order

The stream is a sequence of bits. Bit `i` is bit `i mod 8` (least significant first)
of byte `i div 8`. A value of width `w` is written with its least significant bit
first. Implementations may read and write whole little-endian words.

### Records

A record encodes its fields in declaration order without gaps. A nested schema and
list elements follow inline, without alignment. After a top-level record or message,
zero bits fill up to the next byte boundary, so an encoded record can be reused for
several receivers and records can be concatenated. A decoder rejects nonzero
padding. An encoding contains no header and no length; the caller frames records.
The decoder reports the bytes it consumed.

### Keys

A `key` lets a receiver find the object a record belongs to before it reads the rest. A key
is the first field, so it starts at bit 0 of a top-level record, in its ordinary encoding.
Only the encoding of the key is needed to read it: its width, or for a Text and a Tag without a set its count and bytes. The marker takes effect at the top level and for
the elements of a [keyed list](#keyed-lists): a schema with a key that is reached as a nested field
or a list element writes the same bits in a full record, and no key can be read from there. The
caller owns the mapping from keys to objects. Message arguments have no key. A
[delta](#keys-in-a-delta) starts with the same key.

### Field encodings

`width(n)` is the smallest `w` with `2^w >= n`, and `width(1)` is 0.

| Type | Encoding |
| --- | --- |
| `:Boolean` | 1 bit |
| `optional` | 1 presence bit, then the value when present; absent is `nothing` |
| `integer` with a range of `n` values | index `value - lower`, `width(n)` bits, computed modulo `2^64` |
| `integer` without a range | two's complement, 64 bits |
| quantized | [index](#quantization), `width(n)` bits |
| wrapping | [index](#wrapping-values), `width(n)` bits |
| fractional without a step | IEEE 754 bits of the binary64, 64 bits; a range is checked but does not narrow it |
| `:Point`, `:Vector` | declared axes in order x, y, z, each as a numeric; without a block x, y, z as 64-bit binary64 |
| `:Box` | the corner `lower`, then `upper`, each as a `:Point` of the block |
| `:Poly max n` | point count, `width(n + 1)` bits, then each point as a `:Point` of the block, x and y without one |
| `:Disc` | the centre as a `:Point` of the block, x and y without one, then the radius as a numeric of the block's `radius`, a 64-bit binary64 without a block |
| `:Tag(...)` with `n` tags | index in declared order, `width(n)` bits |
| `:Flags(...)` with `n` members | a mask of `n` bits; bit `i`, counted from the first bit written, is set for the member at index `i` in declared order |
| `:Tag max n` | as `:Text max n`: the tag name without `#`, its byte count, then its bytes |
| `:Text max n` | UTF-8 byte count, `width(n + 1)` bits, then the bytes |
| `:Bytes max n` | as `:Text max n`: the byte count, then the bytes, which need not be UTF-8 |
| `:List(T) max n` | element count, `width(n + 1)` bits, then the elements; at the depth of a [recursive List](#recursion) nothing |
| `:List(T) exactly n` | the `n` elements, without a count |
| `:Date`, `:Time`, `:YearWeek`, `:YearMonth`, `:DateTime`, `:Instant` | the count as an `integer` of its range ([date and time](#date-and-time)) |
| `:Duration` | the parts its form holds, each as an `integer` of its range ([date and time](#date-and-time)) |
| `:Dice max n` | roll count, `width(n + 1)` bits, then each roll as an `integer` of its range, `1` to `2^31 - 1` without one. The [value path](#value-path) writes them in descending order and a typed writer in the order of its caller; a decoder accepts any order, since creating a Dice sorts its rolls |
| union of `n` alternatives | index in declared order, `width(n)` bits, then the alternative |
| `:Nothing` as an alternative | no bits |
| `:Failure(...)` with `n` tags as an alternative | the tag as a `:Tag(...)` of them; `with` a schema then 1 presence bit and, when present, the details inline |
| `:TypeName` | its fields inline |
| `@Name` | the id, as its `integer` or `:Text max n`; for a type with a root the root's id, then the part if it has one |
| `@Name~` | the id, then the version: a revision as its `integer`, a hash as its 160 or 256 bits, one byte after the other; for an attached type the root's id and version, for a keyed type the root's id and its own version, each then the part if it has one |
| `:Map(@Name → T) max n` | entry count, `width(n + 1)` bits, then for each entry in ascending [key order](Language.md#handles) the key as `@Name` and the value |

`max` counts UTF-8 bytes for Text, characters for a Tag, which is ASCII, elements for a List,
points for a Poly, rolls for a Dice and entries for a handle Map. A handle on the wire is its identity, never its state;
a handle with a version in an `@Name` field sends only the identity. A range's index never
exceeds `n - 1`; a decoder rejects a larger bit pattern. Units come from the schema.

A fractional field without a step stays at 64 bits, which is a deliberate choice in the
schema; there is no 32-bit form. Independent switches are one `:Flags` field, whose members
cost one bit each, and member order belongs to the hash.

### Messages

A message encodes its arguments in signature order, followed by one bit per declared
tag in declared order. The name and labels are not transmitted. A message with a tag
outside its set cannot be encoded. Tag order is not transmitted: a decoded message
holds its tags in declared order.

A message set encodes its [parameters](#set-parameters) as a message encodes its arguments, then the index of the
message in declared order in `width(n)` bits, followed by the message. A `message` encoded outside a set has no index; the caller
knows what it receives. Message priorities and send IDs belong to the host and are not transmitted.

## Quantization

A quantized field has a range and a step. This section defines it exactly, so that
C# and Swift produce identical bytes and decode identical values.

### Decimal form

A step is an exact decimal `p / 10^k` in lowest terms, with integer `p > 0` and
`0 <= k <= 15`, taken after prefixes are applied. `1cm` is `p = 1, k = 2`, `5cm` is
`p = 5, k = 2`, `5km` is `p = 5000, k = 0`, `0.01kN` is `p = 10, k = 0`. Each bound must be a whole multiple of the step, which gives the
exact integers `lowerN` and `upperN`. For a closed range `n = upperN - lowerN + 1`.

Limits, checked with exact integer arithmetic at reading or binding:

- `|lowerN|` and `|upperN|` are at most `2^50`;
- `|upperN * p|` and `|lowerN * p|` are at most `2^53`.

`S` is the binary64 value of `10^k`, which is exact, and `P` the binary64 value of
`p`, which is exact as well.

### Encoding

For a finite binary64 `v`:

1. Reject NaN and infinities. Convert an Int64 input with a magnitude below `2^53`
   to binary64; a larger one is out of range.
2. For a closed range, reject `v` when it lies outside the
   [decoded](#decoding) values of `lowerN` and `upperN`. The comparison uses
   binary64 values, without rounding `v` into the range.
3. Compute `q = (v * S) / P` in binary64, in exactly this order, each operation
   rounded to nearest-even as IEEE 754 requires.
4. Reject `|q| > 2^50`. Otherwise `N = round(q)` with ties to even.
5. The index is `N - lowerN`.

The rounding of step 3 applies to the binary64 value, not to its decimal spelling:
`1.005` is below its spelling and rounds down, as the vectors below show.

### Decoding

For an index `i`, with `N = i + lowerN`:

- reject `i >= n`;
- compute `M = N * p` in Int64, which the limits keep exact;
- the value is `M / S` in binary64, a single correctly rounded division. It is thus
  the binary64 closest to the exact decimal, equal to the same number written as a
  literal.

A Number or Quantity then follows the
[storage rule](Semantics/Numbers.md#numeric-representations): an integral result is
stored as Int64, so `M` divisible by `10^k` gives the exact integer `M / 10^k`.
Percentages and spatial components remain binary64. Zero is positive zero.

### Why this is exact

Neither formula contains an addition next to a multiplication, so a compiler cannot
fuse them into one operation with different rounding, including under IL2CPP.
Every operation is a single IEEE 754 operation with one defined result.

Decoding followed by encoding returns the same index. A decoded value carries a
relative error of at most `2^-53`; steps 3 and 4 add two more. For `|N| <= 2^50` the
absolute error is at most `3/8`, less than the `1/2` that rounding tolerates. For the
same reason `v` inside the range cannot round to an index outside it, since rounding
is monotonic.

### Vectors

Step `1cm` (`p = 1, k = 2`) unless noted, closed range `[0, 5000]` unless noted:

| Input `v` | `q` | `N` | Decoded | Note |
| --- | --- | --- | --- | --- |
| `1234.565` | `123456.5` | `123456` | `1234.56` | tie to even |
| `0.135` | `13.5` | `14` | `0.14` | tie to even |
| `1.005` | `100.49999999999999` | `100` | `1` | binary64 lies below the spelling |
| `0.30000000000000004` | `30.000000000000004` | `30` | `0.3` | |
| `4999.996` | `499999.60000000003` | `500000` | `5000` | rounds to the upper bound |
| `5000.004` | | | | error: above the upper bound |
| `-0.004` | | | | error: below the lower bound |
| `12.34`, step `5cm` | `246.8` | `247` | `12.35` | `p = 5` |

## Wrapping values

A wrapping field describes a circle such as an angle. Its period holds
`n = upperN - lowerN` indices, and the upper bound is the same point as the lower
one. A finite value of at most `2^50` steps is valid, since it denotes a point on the
circle. A larger or non-finite value is `wire.outOfRange`, because its rounding would no
longer be exact:

1. Compute `N` as in [encoding](#encoding), without the range check of step 2.
2. The index is `(N - lowerN) mod n` with a nonnegative remainder.

All of it after step 1 is integer arithmetic. An `integer` field wraps the same way
with `N = value`, for every Int64. A decoder rejects `i >= n` and returns `lowerN + i` in the
[decoded form](#decoding), always within `[lower, upper)`.

| Input, `[0°, 360°)` step `0.01°` | `N` | Index | Decoded |
| --- | --- | --- | --- |
| `359.9949` | `35999` | `35999` | `359.99°` |
| `359.995` | `36000` | `0` | `0°` |
| `360` | `36000` | `0` | `0°` |
| `-0.004` | `0` | `0` | `0°` |
| `-90` | `-9000` | `27000` | `270°` |

## Non-quantized numbers

- An exact `integer` input must be an Int64 or an integral binary64 in the Int64
  range. Ranges compare exactly, without passing through binary64.
- A fractional field without a step stores the IEEE 754 bits. A Number stored as
  Int64 must be exactly representable in binary64, otherwise it is
  `wire.notRepresentable`. Zero is written as positive zero. A decoder rejects NaN
  patterns and negative zero, because neither is a canonical value. Infinities are
  valid only without a range.

## Deltas

A delta writes what differs from a baseline, the full record the receiver already holds. The
full encoding does not change, and a delta is an operation on two full records: the caller
chooses and confirms baselines, and the format assumes nothing about the transport. A delta and
a full record are not marked on the wire, so a caller that mixes them marks them in its own
framing. Only a `schema` has deltas; a message or message set is `wire.typeMismatch`.

### Form

A delta of a schema is one change bit per field in declaration order, followed by the
payload of each changed field in that order. Padding follows at the top level as in
[records](#records). Comparison uses wire values: indices, not the original numbers, so a
movement smaller than a step is no change and costs nothing.

| Type | Payload of a changed field |
| --- | --- |
| `:Boolean` | none; the change bit toggles the baseline |
| numeric with `delta within` | [range form](#delta-range) |
| other numeric, `:Tag`, `:Text`, `:Bytes`, `:List` of other elements, `:Dice`, `:Poly` | the full encoding |
| `:List` of a schema with a key | a [keyed list](#keyed-lists) |
| `:Point`, `:Vector` with a block | one change bit per declared axis, then the payloads of the changed axes |
| `:Point`, `:Vector` without a block | three change bits, then a raw 64-bit binary64 for each changed axis; bits are compared |
| `:Box` | a nested delta of its corners: two change bits, then the payload of each changed corner as a `:Point` |
| `:Disc` | a nested delta of its centre and radius: a change bit for each that is transmitted, then the payload of the changed centre as a `:Point` and of the changed radius as a numeric |
| `:TypeName` | a nested delta: its own change bits and payloads |
| a [packed schema](#packed-schemas) | its full encoding: the word changes as a whole |
| union | index; when the baseline has the same alternative, its payload, otherwise its full encoding |
| `:Failure(...)` | the full encoding of its tag; `with` a schema a nested delta: two change bits, then the tag and the details, which are an `optional` field |
| `optional` | presence bit; when present and the baseline also has a value, the field's payload, otherwise its full encoding |

A list is replaced as a whole, unless its elements have a key, which is what identifies them, so a List of packed records is
replaced as a whole too. A packed root's delta is one change bit, then its full encoding when it changed.

With `worldWidth = worldHeight = 5000m`:

```gess
schema :Beacon as {
  position: :Point(m) {
    x between 0m and worldWidth step 1cm delta within 1.27m
    y between 0m and worldHeight step 1cm delta within 1.27m
  }
  active: :Boolean
}
```

A full record takes 19 + 19 + 1 = 39 bits, 5 bytes. A delta has 2 change bits for the fields
and, when `position` changed, 2 for its axes:

| Situation | Bits | Bytes |
| --- | --- | --- |
| Only `active` toggled | 2 | 1 |
| Moved along `x` | 2 + 2 + 9 = 13 | 2 |
| Moved along both axes | 2 + 2 + 9 + 9 = 22 | 3 |
| `x` through the fallback, `y` in range | 2 + 2 + 20 + 9 = 33 | 5 |

### Keys in a delta

A top-level [key](#keys) comes first, in its full encoding with the same width, so a reader can
take it without knowing whether a full record or a delta follows. It has no change bit and is
written also when nothing else changed. A key identifies the object, so it is not compared like
other fields but required to be equal: encoding against a baseline with another key is
`wire.keyMismatch`, and decoding against one is `wire.invalidDelta`. A schema with a key that is
reached as a nested field writes it as its ordinary first field, with a change bit in a nested
delta. In a [keyed list](#keyed-lists), an element's key has neither.

### Keyed lists

> **Since: 0.5.0**

A list is keyed when its element type is a single `:TypeName` whose schema has a `key`, at any depth.
This needs no syntax, and the full encoding does not change. A [recursive List](#recursion) is keyed at every level but
its deepest. Lists of other elements, including
unions, are replaced as a whole.

The payload of a changed keyed list starts with a form bit:

- **`1`, whole list:** its full encoding.
- **`0`, by element:** in this order, with counts in `width(max + 1)` bits and positions in the
  baseline in `width(max)` bits:
  1. `removedCount`, then the positions of the removed elements, ascending;
  2. `addedCount`, then the added elements in their full encoding, key included, ascending by key;
  3. `changedCount`, then for each changed element its position, ascending, and its nested delta, in
     which the key is neither written nor has a change bit.

Keys compare by value: an `integer` numerically, a `:Tag` with a set in declared order, and a `:Text` or a `:Tag`
without a set by its UTF-8 bytes, which is Unicode scalar order with a prefix first (*Since: 0.7.0*), so a sender gets the
by-element form by keeping its lists sorted by key. Elements with the same key in baseline and
record are kept, which makes them changed or unchanged. A key only in the baseline is removed, and a
key only in the record is added. The result is the merge of kept and added elements by key. A key
that the game reuses, such as a wrapped id, counts as a change of the same object.

By-element form requires the keys of **both baseline and record to be strictly ascending**, and
whole-list form is used if and only if one of them is not. Duplicate keys need no error of their
own: they are simply not ascending. There is no size comparison between the forms; a caller who wants
the smaller of a delta and a full record compares those at the top level. A field whose baseline
holds no value for it, in an `optional` or another union alternative, takes its full encoding, as
every field does, without a form bit.

With this schema, a full `World` takes 8 + 3 bits and 13 bits per element:

```gess
schema :Item as {
  id: :Number integer between 0 and 255 key
  hp: :Number integer between 0 and 15
  on: :Boolean
}

schema :World as {
  tick: :Number integer between 0 and 255
  items: :List(:Item) max 5
}
```

Against a baseline with the `(id, hp, on)` elements `(1, 5, off)`, `(2, 6, off)`, `(3, 7, off)`,
`(5, 8, off)` and `(7, 9, off)`, take a record with the same `tick` that removes key 2, adds
`(4, 3, on)` and sets `hp` of key 5 to 1:

| Part | Bits |
| --- | --- |
| Change bits `0`, `1` of `World` | 2 |
| Form bit `0` | 1 |
| `removedCount` 1, position 1 | 3 + 3 |
| `addedCount` 1, the element `(4, 3, on)` | 3 + 13 |
| `changedCount` 1, position 3 | 3 + 3 |
| Nested change bits `1`, `0` and `hp` 1 | 2 + 4 |

That is 37 bits, 5 bytes: `4a 42 30 b3 02`. The full record with its five elements takes 76 bits, 10 bytes.

### Delta range

`delta within D` declares `d = D / step` indices, or `D` for an `integer`. The payload is:

- bit `0`, then `delta + d` in `width(2d + 1)` bits, when `|delta| <= d`;
- bit `1`, then the full index otherwise.

`delta` is the signed difference of the indices. For a wrapping field with period `n` it takes
the shorter way: `delta = ((index - base + floor(n / 2)) mod n) - floor(n / 2)` with a nonnegative
remainder, and the decoder computes `(base + delta) mod n`. Differences of `integer` fields are
computed without overflow, also across the whole Int64 range.

### Canonical delta form

A delta has one valid encoding, so ports stay byte-identical. A decoder rejects with
`wire.invalidDelta` a set change bit for an unchanged value (except a Boolean, where it is the
change), a nested delta or axis group whose change bits are all zero, a range form with a
difference of zero or above `d`, a full index for a difference within `d`, a non-wrapping result
outside the range, and a key that differs from the baseline's. All other values are validated as
in a [full record](#decoding-untrusted-data).

In a [keyed list](#keyed-lists) it also rejects:

- whole-list form when both lists are strictly ascending;
- by-element form against a baseline that is not strictly ascending;
- positions that do not ascend strictly or lie outside the baseline, or the same position both
  removed and changed;
- added keys that do not ascend strictly, or that equal the key of a baseline element, removed or
  kept, since an element that stays is a change, not a removal and an addition;
- all three counts zero, since the field's change bit would then be set for an unchanged value;
- a result longer than the list's `max`.

A count above `max` is `wire.invalidCount`, as in a full record. A decoder checks in wire order, and a
check that needs the baseline takes place at the item that triggers it:

- whether the baseline ascends strictly: at the form bit, before any section;
- whether the baseline holds an added key: at that added element;
- whether a position is both removed and changed: at the changed position.

### Entry deltas

> **Since: 0.7.0**

An entry is one object of a handle type on the wire: its identity, the entry hash of its *view state* and the view
state encoded as a [full record](#records) of the view, the projection or state schema a side reads. Entries are
compared by identity: a list of entries sorted by identity differs from a baseline list by the identities only in the
baseline (*removed*), only in the list (*added*) and in both with another entry hash (*changed*). An equal entry
hash skips the comparison of the states. A [network store](Network.md#stores) uses it; later Map deltas keyed by
handles share it.

Varints are unsigned LEB128 of at most 64 bits in their shortest form, so a last byte of zero is valid only as the
single byte of 0; anything else is `wire.invalidNumber`. A zigzag integer maps `n` to `(n << 1) ^ (n >> 63)`. A Text
is a varint UTF-8 byte count and the bytes, invalid UTF-8 being `wire.invalidText`; data that ends early is
`wire.truncated`.

**Identity.** The id and then the part of a handle, never its version or projection. Each is written as a key: `0`
and a Text, `1` and a zigzag integer, or for a missing part `2`. A type with a part has the id form of its root. A
reader rejects a key of the other form with `wire.typeMismatch`, a part for a type without one and a missing part for a type with one with `wire.typeMismatch`,
an integer outside the key's range with `wire.outOfRange`, a Text beyond its length with `wire.invalidCount`, a Text that is
not the canonical text of an [id of several values](#ids-of-several-values) with `wire.invalidText` and another tag with `wire.invalidTag`.

**Entry hash.** SHA-256 over the full record of the view state, in 32 bytes: exactly the bytes the receiver rebuilds
from a full entry or a delta and decodes. The encoding rounds every value to its step and bounds, so the hash covers the
state the receiver holds, never a value between steps that only the owner saw. It depends on the bound view and its
parameter values and is no language value; the [content hash](#content-hash) of a type `versioned by hash(#ges)`
travels as its native version instead. The full record `7b00` of `level: 12.3` with
`level: :Number between 0 and 100 step 0.1` has the entry hash
`4d74440c32c4fad5c28ebb6cf407a7d3433fbd7ae90cff66354d9353b200b5b7`; the shared network corpus holds further vectors.

**Index item.** An identity and an entry hash.

**Entry.** An identity and one form byte:

| Form | Meaning | Rest |
| --- | --- | --- |
| `0` full | the view state | entry hash, native version, varint byte count and the full record |
| `1` delta | the view state against the entry the receiver holds | entry hash, native version, varint byte count and a [delta](#deltas) of the full record against the held one |
| `2` unchanged | the receiver's entry is current | nothing |
| `3` removed | the object left the listed set | nothing |
| `4` missing | the owner has no such object | nothing |
| `5` not visible | the object exists, but the receiver may not read it | nothing |

The native version is `0` for none, `1` and a zigzag integer, or `2` and a varint byte count of at most 32 and the
bytes. A type versioned by `revision`, `sha1` or `sha256` carries its version there, and a type `versioned by
hash(#ges)` the 32 bytes of the [content hash](#content-hash) of the view state the receiver decodes, normalized against
the view: the owner computes it over the state its own full record decodes to, so a value between steps is hashed as
it arrives. An unversioned type carries none. Anything else is `wire.missingVersion`, another tag or form
`wire.invalidTag`. A writer sends a delta only against an entry the receiver holds and only when it is shorter than the
full record. A delta without a held entry, or one that does not end at its byte count, is `wire.invalidDelta`; a full
record must fill its byte count exactly, else `wire.invalidPadding`. The reader checks the entry hash against the full
record it rebuilt before it decodes it, and trusts the native version as it trusts a revision.

### Zones

Very large worlds are split by the game into zones, which needs no feature here:

```gess
parameter zoneSize: :Quantity(m)

schema :LocalPosition as {
  x: :Quantity(m) between 0m and zoneSize step 1cm delta within 1.27m
  y: :Quantity(m) between 0m and zoneSize step 1cm delta within 1.27m
}

schema :ZonedPosition as {
  zone: :Number integer between 0 and 65535
  local: :LocalPosition
}
```

With `zoneSize = 1000m`, `x` and `y` take 17 bits each, and a full `ZonedPosition` takes 50 bits,
7 bytes. A move inside a zone takes 2 change bits, 2 nested change bits and two 9-bit range forms:
22 bits, 3 bytes. A zone change needs nothing special: `zone` is written in full, and the local
coordinates are compared with the baseline as usual and leave their delta range through the
fallback bit, 1 + 17 bits each: 2 + 2 + 16 + 18 + 18 = 56 bits, 7 bytes.

Zones of different size use [one binding each](#binding). A baseline belongs to its binding, so an
object that moves to a zone of another size is sent as a full record of the new binding.

## Decoding untrusted data

A bound schema knows its largest encoding, so a caller can size buffers and a decoder
can bound its work before reading. Decoders also accept a caller limit on the bytes of
one record. Decoding fails without partial results for:

| Code | Condition |
| --- | --- |
| `wire.truncated` | the data ends before the record does |
| `wire.invalidIndex` | an index is at least `n`, for a range, tag, union or message set |
| `wire.invalidCount` | a Text, Bytes, Tag, List or Dice count exceeds its `max` |
| `wire.invalidText` | Text is not valid UTF-8, or not the canonical text of an [id of several values](#ids-of-several-values) |
| `wire.invalidTag` | a `:Tag max n` holds no valid [tag name](Semantics/Text.md#portable-name-grammars) |
| `wire.invalidNumber` | NaN or negative zero, or an infinity with a range |
| `wire.outOfRange` | a fractional field without a step holds a finite binary64 outside its range, in a record or a raw delta value; the same code as when encoding it, since the pattern is a valid Number |
| `wire.invalidPadding` | a padding bit is not zero |
| `wire.invalidKeyOrder` | the keys of a handle Map are not strictly ascending *Since: 0.7.0.* |
| `wire.limitExceeded` | the record exceeds the caller's limit |
| `wire.invalidDelta` | a delta is not [canonical](#canonical-delta-form), leaves its range, or its key differs from the baseline's |

Encoding reports to the caller, and writes no partial record that is reported as
complete:

| Code | Condition |
| --- | --- |
| `wire.outOfRange` | a value is outside its range, not finite in a quantized field, or more than `2^50` steps from zero, also for a wrapping field |
| `wire.notRepresentable` | an integer field receives a fractional value, or a value does not fit its stored form |
| `wire.missingField` | a Record or Map has no key for a field that is neither `optional` nor has a `:Nothing` alternative, a Message lacks trailing arguments of its signature, or a typed writer leaves such a field unwritten or absent |
| `wire.nothingValue` | a field, argument or list element is `nothing` without being `optional` or having a `:Nothing` alternative |
| `wire.typeMismatch` | a value has another kind or unit than its field, a handle another handle type, a nonzero omitted axis, a Message whose labels differ from its signature, a Map with a key that a union alternative does not have, or a failure with details that its [alternative](#failures) does not name |
| `wire.unknownTag` | a tag is not in its set, also that of a [failure](#failures) |
| `wire.missingVersion` | an `@Name~` field receives a handle without a version *Since: 0.7.0.* |
| `wire.unresolvedRef` | a handle that still holds a [ref](Language.md#handles) reaches the wire; only documents and the host API hold refs *Since: 0.7.0.* |
| `wire.invalidTag` | a typed writer gives a `:Tag max n` no valid tag name |
| `wire.tooLong` | a Text, Bytes, Tag, List or Dice exceeds its `max`, or a [fixed List](#fixed-lists) has more than `n` elements |
| `wire.tooShort` | a [fixed List](#fixed-lists) has fewer than `n` elements and no default fills it, or a typed writer begins it with fewer *Since: 0.7.0.* |
| `wire.tooDeep` | a [recursive List](#recursion) holds a record at its depth; the message names the depth |
| `wire.bufferTooSmall` | the caller's buffer is too small |
| `wire.fieldOrder` | a typed writer or reader uses a field out of order |
| `wire.keyMismatch` | a record and its baseline have different keys |
| `wire.overlappingBuffers` | the target buffer of `GesSchemaDelta` overlaps an input, in either direction, or a generated record's baseline shares its storage |

Errors carry the field path but no value from the data, so they can be logged safely. `wire.tooDeep` also carries a
detail from the schema, `deeper than depth <d>`, in `GesWireException.Detail` and its message (Swift `GesWireError.detail`);
other errors have an empty detail.

## Record values

The convenient path converts between `GesValue` and the wire.

- A schema `:Bot` corresponds to a Record with the type name `Bot`. Fields are matched
  by name; a Map works too. Encoding does not convert units.
- A field that a Record or Map leaves out takes its [default](#defaults): its literal, or the value of the sibling it
  names, after that sibling's own default. A chain that ends at a field without a value or default is
  `wire.missingField` at that field, and `nothing` for an optional one.
- Record fields without a schema entry are not transmitted. This covers the computed
  fields of a script record and of the schema. The same holds for the keys of a Map, except when it selects a union
  alternative. In an [`open` schema](#added-fields) such a field, unless it is computed or `nothing`, is `wire.typeMismatch` at its
  path. *Since: Unreleased — open schemas.*
- Decoding builds `:Record("Bot", fields)` without a constructor, as in
  [product JSON](MessageFormat.md), and adds the schema's [computed fields](#computed-fields) with the values a script
  record derives. A host with a Program may still pass the fields to a record's constructor.
- A Message converts in the same way, with its signature and tags.
- `:Flags` take a Map whose keys are members: `true` sets a member, `false` or an absent key
  leaves it unset. Another key is `wire.unknownTag`, a value that is no Boolean or a value that
  is no Map `wire.typeMismatch`. Decoding gives a Map of the set members, each `true`, in key
  order, so `[armed:]` from a script's [flag Map](Language.md#maps) round-trips.
- A handle field takes a handle of its type, and decoding gives a handle without state; an `@Name~` field gives one
  with its version. A handle Map takes and gives a Map with handle keys. *Since: 0.7.0.*
- A `:Box`, `:Poly` or `:Disc` field takes the library's external value of its unit, and decoding gives one; a Box orders
  its corners, and a Disc takes its radius's magnitude.
- A [failure](#failures) takes the `:Failure` alternative of its union, and decoding gives one with its details as a Record; without the
  alternative it counts as `nothing`. *Since: Unreleased.*
- A value selects a union alternative by its kind, with unit, or for a Record by its type name, and for a Box, Poly or Disc by
  being one; no other kind converts. A Number or Quantity selects the alternative of exactly its unit, a Number without
  unit `:Number`, so `1.5dp` selects `:Quantity(dp)` and `2em` `:Quantity(em)` in `:Quantity(dp) | :Quantity(em)`, while
  `2m` selects none (`wire.typeMismatch`); a Percentage selects only `:Percentage`. Since alternatives repeat no type name,
  a union value has exactly one encoding. A Map
  has no type name: the first schema or Flags alternative that holds it decides. A schema holds a Map
  when all its fields fit and every key is one of its fields, also in the Maps nested in it, as in
  a [document check](#document-checking); Flags hold it when every key is a member with a Boolean.
  When none holds, the error of the last schema is reported.

## Document checking

`.gesd` documents use the same schemas through their
[schema header](Documents.md#schema-header). Plain reading stays as specified there; a
separate operation, `CheckDocument`, belongs to the schema set, which follows the header, or
to a `GesSchema`, which ignores it, and takes optional parameters. It fails with the first error; `ValidateDocument` of the set finds
[all of them](Documents.md#all-errors) (*Since: Unreleased*).

- `:Schema(:DriveUnit)` names a `schema` of the set. `:Schema('DriveUnit.gess')` names
  the source with exactly that name, whose declarations are available and that holds exactly
  one schema no other schema of it refers to, which is the root. A reference from a message
  or a [recursive](#recursion) schema's reference to itself does not count. Without such a source or root the check fails with `schema.unknownName`.
- Errors use document positions: `document.missingField`, `document.unknownField`,
  `document.fieldType`, `document.outOfRange`, also for a [fixed List](#fixed-lists) of more elements or, without a
  default, fewer, `document.tooDeep` for a non-empty
  [recursive List](#recursion) at its depth, and `document.unexpectedVersion` for a version or ref on a handle that
  takes none. Units are not cast implicitly. A [bare name](Documents.md#type-directed-names) that the set does not
  declare is `document.unknownName`.
- An explicit form counts as the value it constructs, so `:Number(3, 'm')` checks like `3m`.
  A position inside such a value is reported at the form. The fields of a `:Record(...)` that are written as a Map have their own positions, and fields that a
  form constructs stand at that form: in `:Record('Unit', :Map([count: 13]))` the error is at the inner `:Map`. A form that constructs `nothing`
  is `document.invalidLiteral`, as in [reading](Documents.md).
- A union accepts a value that satisfies one of its alternatives, tried in source order;
  the first one decides. A value that satisfies none reports the error of the alternative that got furthest into it:
  among those that took its kind and failed with another error than `document.fieldType` at the value itself, the one
  whose error stands furthest in the document, the first written at the same place, at its own position and path. For a
  bare name, an alternative that takes no name reports the plain reading error and counts like `document.fieldType`.
  Without one it is `document.fieldType` at the value (*Since: 0.7.0* — the error of the alternative that got
  furthest). A Map
  or a Record of that type satisfies a schema alternative when all its fields check. A Map that a `:Map` or `:Flags`
  alternative accepts stays a Map, also in the state a host keeps, even where a later alternative is a schema it would
  satisfy. A
  model reads the alternative the check chose, also for each element of an explicit form
  such as `:List(...)`: a Map that a schema alternative of a union accepted reads as a Record
  of that schema, so `[value: 42]` that only `:Large` accepts is no `:Small` whose fields
  merely fit, and a Box, Poly or Disc is read only where the check chose that alternative,
  so a List of points that breaks a Poly's `max` stays the List a later alternative accepts.
  Reading of the document itself stays unchanged:

```gess
schema :Unit as {
  name: :Text
  count: :Number integer between 1 and 12
}

schema :Loadout as {
  units: :List(:Text | :Unit)
  facing: :Quantity(°) wrapping between 0° and 360° | :Tag(#north, #east, #south, #west)
}
```

```gesd
:Schema(:Loadout)
units: ['scout', [name: 'tank', count: 2]]
facing: #north
```

- A [failure](#failures) is written `:Failure(#blocked)` or `:Failure(#blocked, [cell: 3])`, its details as a Map or a
  `:Record("Obstacle", ...)` of the schema that the alternative names. A tag outside the set is `document.fieldType` at the tag and
  details that it does not name at the details, whose own errors stand at their fields. Without the alternative a failure is a plain
  `nothing`. *Since: Unreleased.*
- `:Flags` accept a Map whose keys are members with Boolean values; another key is
  `document.fieldType` at the key, a value that is no Boolean at the value.
- A document has no geometry literal, since `parse` resolves no external constructor. A `:Box` is the Map of its corners,
  `[lower: :Point(1m, 0m), upper: :Point(20m, 3m)]`, or a `:Record("Box", ...)` of them: another key is
  `document.unknownField` and a missing corner `document.missingField`. A `:Poly` is the List of its points. A `:Disc` is
  the Map of its `center` and `radius`, `[center: :Point(1m, 0m), radius: 3m]`, or a `:Record("Disc", ...)` of them, with
  the same errors. Each corner, point or centre is a Point of the unit within the axes of the block; without a block a point
  or centre lies in the plane z = 0. A radius is a number of
  the unit whose magnitude, which the disc takes, lies within the block's `radius`, or zero when the block leaves it out.
- A [date and time](#date-and-time) field accepts its explicit form, `:Date('2026-12-16')`, and its quoted ISO text,
  `'2026-12-16'`, which a model reads as the value. A text that is not in the type's form is `document.invalidLiteral`, a
  value outside the range or with a part the Duration's form excludes `document.outOfRange`, and every other value
  `document.fieldType`. A Text alternative before it keeps a text a text. *Since: 0.7.0.*
- A handle field accepts a [handle literal](Documents.md#handles) of its type, with a version or ref for `@Name~`;
  an id outside its range or `max`, another type, a missing version or a version on a type without versions is
  `document.fieldType` at the literal. Only an `@Name~` field takes a version or a ref: on an `@Name` field, a List
  element or a handle Map value of that type, either is `document.unexpectedVersion` at the literal; in a union, as
  every error of an alternative, it leaves the alternative unsatisfied. A handle Map accepts a Map whose keys are handle
  literals of its key type, and checks its values like every other field; a model reads each value with the alternative
  the check chose for its key. A free `:Map` or `:List` holds data without a field type, so its handles are not
  checked. *Since: 0.7.0.*
- A value outside a closed range is an error. A wrapping field accepts any finite
  value. `max` and `integer` are checked; `step` and `delta within` are not.
- A bound that uses an unbound parameter is not checked. A value that is given must have the
  declared kind and unit, otherwise the check fails with `schema.unitMismatch`.
- Printing a schema prints `.gess` source; printing a document is unchanged.

### Block documents

> **Since: 0.7.0**

A [block](Documents.md#blocks), or a lone word as a *leaf*, spells a record of a schema `S` with a
[block form](#block-forms) where the expected type is `S`, a union with exactly one alternative that has a block form,
or a union with several, among which the head word chooses the one whose head words contain it. A block with parts or a
body tries only that alternative. A leaf takes part in the union rule for [bare names](Documents.md#type-directed-names):
alternatives in source order, so an earlier alternative that reads the word, such as a `path in` Text, takes it.

```gesd
:Schema(:UI_View)
source: @Generator
body: column gap: 2,
  role: #main {
  text level, size: 12
  row rows, set: showAll {
    text label, at: value
    spacer
  }
  @UI_View:sampleRow
  [kind: #badge, path: level]
}
```

- The block is checked as the Map of its record: the head word as the tag of the `block word` field, the positional
  value as the `block value` field, each label as the field it names, and the body's elements as the List of the
  `block body` field, at the positions of the text. A missing positional value or body leaves its field absent, so it
  takes its default or must be optional; `{}` is the empty List. Field order, anchors, defaults, union choice,
  [dependent fields](#dependent-fields) and paths follow the record: a block's body elements belong to the record of its
  body field, and document order within a block is head, positional value, labels, body.
- Body elements are checked against the element type of the body field: blocks, leaves and every other value it takes,
  such as Maps, explicit records and handles, also mixed. A body of a [recursive](#recursion) List descends one level per
  block, so `document.tooDeep` stands at the `{` of the first List one level too deep.
- A model, a store and the value a document reads to hold the record, as for a bare name the check resolved, so a
  document written with blocks reads to the same value as its record spelling.
- Anywhere else, including free `:Map` and `:List` data, `:Type`, an explicit form's arguments and a schema without a
  block form, a block keeps the error reading reported for its text before blocks were read: `document.unexpectedToken`
  at the token after the head word, or the head word's plain error, such as `document.unquotedText`, when `{` follows it
  directly; a leaf keeps its bare name's error.

| Code | Reported when | Position |
| --- | --- | --- |
| `document.unknownName` | the head is no head word of the expected schema, or of any block form of the expected union | the head |
| `document.invalidBlock` | a positional value where the schema has no `block value` field, or a body where it has no `block body` field | the positional value; the `{` |
| `document.duplicateKey` | a label names the word field, or the value or body field that the positional value or the body already gives | the label, or the `{` when the body follows the label |
| `document.unknownField` | a label names no field of the schema | the label |
| `document.missingField` | a required field without default is missing | the head |

A label repeated within a block and a second positional value are reading errors (`document.duplicateKey`,
`document.unexpectedToken`); every other field error is the record's, at the part that causes it, with the record's
path, such as `body.children[].kind`. Since a label after a comma continues a block's parts, a field of the enclosing
Map written after a block on its line becomes a label of the block; when it names no field of the block's schema but a
field of the record whose field holds the block, the message of its `document.unknownField` says that it was read as a
part of the block and where that starts. A label that no such record declares, such as a misspelled one, or a label of
a block that a List or a body holds, gets the plain message.

[Store](Documents.md#stores) entries and imported state documents read blocks inside their states; an entry's value
itself stays a Map. Collecting a store's references reads each block as the same record, so a handle in a block's
labels or body has the type of the field that holds it.

Printing writes records as Maps unless the blocks layout option asks for blocks; then a record of a schema with a block
form is written as a block wherever reading the block back gives the same record ([recommended
layout](Documents.md#recommended-layout)).

## API

### Writer and reader

The writer and reader encode into a caller's buffer and decode without `GesValue` or boxing.
One interpreted step runs per field, and the same API serves every schema, with no build step,
on every platform including [Unity](#unity). The dump tool and the value path use them too.

Names follow [port conventions](../implementation/PortConventions.md); the concepts are
the same in every port. Errors of schemas are their own types: C# `GesSchemaException`
and `GesWireException`, Swift `GesSchemaError` and `GesWireError`. An editor or tool that wants all [errors of the sources](#source-errors) as a value instead calls
`GesSchemaSet.Validate(sources)`, Swift `GesSchemaSet.validate(sources:)`; the thrown error lists the same ones in `Diagnostics` (*Since: Unreleased*). In C#:

```csharp
var schemas = GesSchemaSet.Parse(sources);                        // once
var bot = schemas.Schema("Bot").Bind(new GesSchemaParameters()           // per session or map
    .With("worldWidth", "5000m").With("worldHeight", "5km"));
var x = bot.Field("x");                                           // field handles, once
var health = bot.Field("health");
var firing = bot.Field("firing");

var writer = new GesSchemaWriter(bot, buffer);                    // borrows the buffer
writer.WriteNumber(x, position.X);
// ... remaining fields in declaration order ...
writer.WriteInteger(health, 120);
writer.WriteBoolean(firing, true);
var length = writer.Finish();

var reader = new GesSchemaReader(bot, received);
var positionX = reader.ReadNumber(x);                             // double, without boxing
```

- `GesSchemaSet` holds the validated sources, `GesSchema` the description of one
  declaration and `GesBoundSchema` its bound layout. `GesSchema` and `GesBoundSchema` are
  immutable and can be shared between threads; a writer or reader belongs to one caller
  at a time. No port requires locks or threads.
- Field handles are resolved once by path, such as `x`, `position.x`, `units[]`,
  `units[].name`, `#critical` for a message tag, `facing:Tag` for a union alternative or
  `units[]:Unit.name` inside one. A Quantity beside another Quantity in its union names its unit by its portable name,
  `size:Quantity(displayPoint)`, as the [canonical form](#canonical-form) writes it; any other Quantity alternative stays
  `facing:Quantity`. *Since: 0.7.0 — paths by unit.* Reusing a handle costs no lookup.
- Typed operations: `Boolean`, `Integer` (Int64), `Number` (binary64), `Index` (the raw
  wire index, for game code that stores quantized values and skips the conversion), `Tag`
  (index), `Flags` (a 64-bit mask whose bit `i` is the member at index `i`; a writer rejects a bit
  beyond the last member with `wire.unknownTag`), `Text` (validated UTF-8, or for a `:Tag max n` a validated tag name without `#`) and `Bytes`
  (any bytes of a `:Bytes max n`). A reader copies Text and Bytes into a caller's buffer of the
  field's `max`, since a value need not start at a byte boundary.
- `BeginList` writes or reads the element count of a List, Dice or Poly, and the elements follow, each entered at
  the `[]` handle. `BeginNested` enters a nested schema, Point, Vector, Box, corner of a Box (`area.lower`) or point of
  a Poly. There is no end call: the cursor knows where a list or nesting ends.
- A handle field is entered with `BeginNested`; its parts follow as `target.id`, `target.version` for `@Name~` (an
  `Integer` revision or the hash as `Bytes` of exactly 20 or 32 bytes) and `target.part` for a type with a root and a part,
  where `id` is the root's id. A handle Map is a list whose element `lastSeen[]` is entered with `BeginNested` and holds
  `lastSeen[].key`, a handle, and `lastSeen[].value`; the writer and reader leave the key order to the caller. A handle
  alternative of a union is `subject:@Drone`. *Since: 0.7.0.*
- `WriteAbsent` marks an `optional` field as absent; any other write sets its presence bit.
  `ReadPresence` reads the bit, and a reader calls it before an `optional` field.
- `SelectAlternative` writes the index of a union's alternative, in declared order, and `ReadAlternative`
  reads it. The alternative's own handle follows, except for `:Nothing`, which is then complete. A [failure](#failures) without
  details is a `Tag` at `target:Failure`; one of a type with details is entered with `BeginNested` at `path:Failure` and holds the `Tag`
  `path:Failure.tag` and the `optional` nested `path:Failure.details`. *Since: Unreleased.*
- For a message set, `SelectMember` and `ReadMember` write and read the index and move on
  to the member, whose handles come from `bound.Member("Hit")`.
- Fields are used in declaration order; anything else is `wire.fieldOrder`.
- `bot.MaxByteCount` is the [largest encoding](#largest-encoding), for sizing buffers.
- For a schema with a [key](#keys), `reader.ReadKey()` returns it first, as an Int64 or a
  tag index, before the rest is read.
- `Finish` ends the record. A writer adds the padding and returns the bytes written; a
  reader checks the padding and returns the bytes consumed.
- Success allocates nothing and boxes nothing. A failure is reported through the normal
  error mechanism of the port and may allocate.

### Deltas between records

`GesSchemaDelta` converts between full records and [deltas](#deltas), on bytes:

```csharp
var length = GesSchemaDelta.Encode(bot, record, baseline, buffer);        // what differs
var decoded = GesSchemaDelta.Decode(bot, received, baseline, recordBuffer); // the full record again
```

The baseline is simply the full record that the other side holds, so a sender keeps the last
record a receiver confirmed, and a receiver keeps what `Decode` returned. `bot.MaxByteCount`
sizes both buffers. Encoding also uses its buffer as scratch space, for change bits it may drop and
for the [keyed list](#keyed-lists) section it writes before choosing the form, so a smaller buffer can
fail with `wire.bufferTooSmall` even when the delta would fit. A target buffer must be separate from the inputs, because it is written while they are read:
overlapping is `wire.overlappingBuffers`, also for records too short to be damaged. `Decode` returns the bytes of the record and those the delta occupied, and
takes an optional limit on the latter. Writer and reader are unchanged and produce and consume
the full records, and `ReadKey` also reads the key of a delta. Encoding reads both records
and rejects an invalid one with the errors of a [full record](#decoding-untrusted-data). Success
allocates nothing.

### Bit primitives

The writer and reader rest on public primitives that know no schema. Generated schema code
calls them with constant widths and operands, so they are part of the contract:

- `GesBitWriter` writes values of 0 to 64 bits in the [bit order](#bit-order) into a caller's
  buffer, `WriteBytes` writes the bytes of a Text, and `Finish` pads to a byte boundary and
  returns the byte count. A value has no bits above its width. `BitPosition`, `SetBit` for a
  bit already written as zero and `Rewind` to an earlier position serve encoders that learn a
  flag or count only later. A full buffer is `wire.bufferTooSmall`; a buffer of the record's
  byte count suffices. `GesBitWriter.Counting()` (Swift `GesBitWriter.counting()`) creates a writer without a buffer that
  accepts every write, stores nothing and returns from `Finish` the byte count the same writes need; its
  `RequiredByteCount` (Swift `requiredByteCount`) is the room a buffer needs on the way, which exceeds that count when a
  `Rewind` took bits back, as a delta does for an element that turned out unchanged.
- `GesBitReader` reads such values from untrusted data with an optional byte limit. Reading
  past the end is `wire.truncated`, or `wire.limitExceeded` when the limit ends first, with
  the path the caller names; `ReadBytes` reads nothing when the bytes do not fit. `RemainingBits` (Swift
  `remainingBits`) counts the bits left before the end or the limit, so a reader can check once for many fixed-width
  values, as generated code does for a List of packed records. `Require`
  checks remaining bits without reading, `Seek` moves to a position, and `Finish` checks the
  padding (`wire.invalidPadding`) and returns the bytes consumed.
- Positions given to `SetBit`, `Rewind` and `Seek` come from the caller's own writes and reads, never from data. A
  negative position is a programming error, not a wire error: C# throws when the buffer is accessed, and Swift traps
  through a precondition, since its raw buffer access checks no bounds in release builds.
- `GesWireRules` holds the value rules over plain operands: `IsValidUtf8`, `IsTagName`,
  `QuantizedIndex` and `WrappedQuantizedIndex` with the [quantization](#quantization) operands
  `10^k` and `p`, `QuantizedValue` and `WrappedIndex`, and `WriteDeltaRange` and `ReadDeltaRange` for
  the [delta range](#delta-range) of a changed index, including the canonical checks of a decoder.
  Their errors and paths are those of the writer, the reader and `GesSchemaDelta`.
- `GesWireException` and Swift `GesWireError` are created from a code and a path; every
  `wire.*` code is a public constant.

Success allocates nothing.

### Building on a set

> **Since: Unreleased**

`GesSchemaSet.Extend(baseSet, sources)`, Swift `GesSchemaSet(extending: baseSet, sources: sources)`, gives a new set over the
sources of `baseSet` followed by `sources`, for example for content whose schemas refer to those of the generated
[schema set](#schema-sets) of a game. No member gives the texts of a set's sources; this is the way to build on them.

- The result is exactly the set that reading all these sources in this order gives. Its lists start with the declarations
  of `baseSet`, and it can be extended again.
- `baseSet` stays as it is and shares nothing with the result: a description or handle type of one set is not an object of the other.
- Every hash and canonical form of `baseSet` stays the same, with one exception: a further [projection](#projections) of the
  state of a handle type changes the [link hash](#canonical-form) of that type, as everywhere. A Program compiled with
  such a projection therefore does not load in a host whose handle type comes from `baseSet`.
- `GesSchemaSet.Validate(baseSet, sources)`, Swift `GesSchemaSet.validate(extending: baseSet, sources: sources)`, returns the errors instead of throwing them.
- The names of `baseSet` are taken. Errors are reported as when all sources are read at once: they stand in the further
  sources, except where a further `shared constant` has the name of a file constant of `baseSet`, which is reported at that
  file constant and names the shared one as the other declaration.
- Names of sources need not differ, as when sources are read at once. Those of one name count as one source for a document
  header that names a file, so a further source with a name of `baseSet` can leave such a header without a single root schema.
- The further sources never declare [reserved names](#reserved-names), not even beside GES's own schemas.
- The further sources may give the `open` schemas of `baseSet` [added fields](#added-fields), which change no hash either; only the
  [extension hash](#extension-hash) shows them.
- Without further sources the result declares what `baseSet` does.

Every call reads all sources again, so an embedding passes all further sources at once.

### Description

`GesSchemaSet.Schemas` lists every declaration in source order and `Schema(name)` finds one, written `Name`, `:Name`
or `Name()` as for [roots](#declarations); an unknown name is `schema.unknownName`, a plain name that a message or message
set and a schema or network share `schema.ambiguousName`. A `GesSchema` describes what a source declares,
independent of parameter values, so it holds no widths or indices, and writer and reader do
not use it:

- `Name`, `Kind` (`Schema`, `Message` or `Messages`), `Hash`, `CanonicalForm` and the [`ExtensionHash`](#extension-hash) *(Since: Unreleased)*;
- `Parameters`, the reached parameters in ascending name order, each with `Name`, `Kind` and `Unit`;
- `Fields`, the fields or arguments in declared order, each with `Name`, `IsUnlabeled`,
  `IsOptional`, `IsKey`, `Block` (a `GesSchemaBlockPart`: `None`, `Word`, `Value` or `Body`, as its
  [block marker](#block-forms) names it; Swift `block`) *Since: 0.7.0 — `Block`*, `Alternatives` and `Default`, a `GesSchemaDefaultInfo` with `Kind` (`Number`, `Boolean`, `Tag`,
  `Field` or `Record`), the exact `Number`, the `Boolean`, the `Name` of a tag without `#` or of the sibling, and the
  `Entries` of a record literal in the field order of its schema, each a `GesSchemaDefaultEntryInfo` with `Name` and
  `Value`, or null. The [added fields](#added-fields) follow the declared ones, each with `AddedBy`, the source, line and column of its
  block, which is null for every other field *(Since: Unreleased)*;
- `IsOpen`, whether the schema is written `open` *(Since: Unreleased)*;
- `IsAbstract`, and `Takes`, what a schema takes with `with` in declared order: each a `GesSchemaTakeInfo` with
  `Schema`, `IsAllOptional`, `Without` and `IsUnchanged`; `Fields` already holds the taken fields in place;
- `Tags` of a message and `Members` of a message set, in declared order; `Fields` of a message set are its
  [parameters](#set-parameters);
- `Bind` and `CheckDocument`.

`GesSchemaSet.Modules` lists the names of the [modules](#schema-modules) of the sources, each once, in order of appearance, also that of
a source without declarations. `Module` of a `GesSchema`, `GesHandleType`, `GesNetwork`, `GesExtensionDeclaration` and `GesExternalDeclaration` names that of the
source which declares it, or is empty where the source names none; a handle type that a script declares has none. A set
[built on another](#building-on-a-set) keeps the modules of its sources. *Since: Unreleased.*

`GesSchemaSet.Extensions` lists the functions and predicates of all [extension](#extensions) blocks in source order, which
`Schemas` does not. A `GesExtensionDeclaration` has `Namespace`, `Name`, `IsPredicate`, `Arguments` (as `Fields` above), `Result`, the
alternatives of its result, `IsResultOptional` and `Reference`, the
[`GesExtensionReference`](PublicApi.md#extensionregistry-and-references) that a call and a registry use. A predicate has the
result `Boolean` and is always optional, a function without a value the result `Nothing`. *Since: Unreleased.*

`GesSchemaSet.ExternalTypes` lists the [external types](#external-types) of all sources in source order, which `Schemas` does not. A
`GesExternalDeclaration` has `Name`, `Module`, `Fields` (as above) and `Constructors`, each with its `Arguments`, those without a type of
their own described like their field, and `Reference`, the
[`GesExternalTypeConstructorReference`](PublicApi.md#runtime-bindings) that a call and a registry use. *Since: Unreleased.*

`GesSchemaSet.ImportSets` lists the [sets of imports](#sets-of-imports) of all sources in source order. A `GesImportSet` has `Module`, `Name`,
`Imports` and `Open`: the texts of its entries without the word `open`, each in one spelling, with one space between words and without
comments. A compiler reads them as it reads the texts of a host. *Since: Unreleased.*

An alternative is a `GesSchemaType` with `Kind`, `Unit`, `IsInteger`, `IsWrapping`, `Lower`,
`Upper`, `Step`, `Delta`, `Tags`, `Max`, `Element`, `Depth`, 0 except for a [recursive List](#recursion), `Axes` and,
for a reference or the details of a [failure](#failures), `Schema`. A type with [the word `unit`](#the-unit-word) has `HasFreeUnit` and the
unit none, and one of the kind `External` names its declaration in `ExternalType`; both occur only in extensions and external types
(*Since: Unreleased*). An axis
has `Name` and the same limits. Absent limits are absent, and an empty `Tags`, `Element` or `Axes`
means no closed set, no element type and no axis block. A limit is a `GesSchemaBound`: a parameter's
name, or the exact decimal `Significand` and `Exponent` of the [canonical form](#schema-hash),
with a conversion to the closest binary64. `GesBoundSchema.Schema` leads back to the description.

### Lenient read

> **Since: 0.7.0**

A lenient read completes a Message that leaves out arguments before it is typed or encoded. It accepts the declared labels
of the message as any subsequence in declared order: an argument the message leaves out takes its
[default](#argument-defaults), or `nothing` when it is optional. It is a pure function of the schema and the Message,
and it keeps the message name and tags. It depends on no parameter value, so it needs no binding and also completes a
message whose arguments hold free data, such as a `:Map` of a [model](#model-types), which has no wire form.

| Code | Condition |
| --- | --- |
| `wire.missingField` | an argument without a default that is not optional is left out; the path names the argument |
| `wire.typeMismatch` | a label is unknown, repeated or out of declared order, or the message is not the schema's message or a member of its set; the path names the argument of that label, or the message for an unknown label |

For a set with [parameters](#set-parameters), the lenient read completes the set's message with the parameters and the
carried message alike: `message` is never left out, and a left-out argument of the carried message reports its path
below it, as `message.count`.

Labels are matched in declared order, so the first error in that order counts: a label given before an earlier declared
argument without a default leaves that argument missing. It checks labels only. Kinds, ranges and lengths are checked when the
completed message is encoded or a generated wire record reads it. A [model](#model-types) reads kinds but holds numbers outside their
range and texts over their length: a host that hands a message to a model calls the [message check](#message-check) first. A lenient
read belongs to in-process receivers and to the typing step before encoding, such as a host that hands a script's
message to generated code. It never belongs in a decoder: the wire carries every argument, and decoding stays strict.
Runtime offers it as `GesSchemaValues.CompleteMessage(schema, message)` (Swift `completeMessage(_:_:)`) for a
`GesSchema` and for a bound schema alike, which returns the message itself when nothing is missing; generated code with values offers it as [`ReadMessageLenient`](#tools).

### Message check

> **Since: Unreleased**

The message check compares a Message with its schema before anything reads or encodes it, such as a script's command that a host
hands to a [model](#model-types), and gives every issue at once. Runtime offers it as
`GesSchemaValues.CheckMessage(schema, message, parameters)` (Swift `checkMessage(_:_:parameters:)`) for a `GesSchema` that is a message or a
message set, which needs no binding. Existing reads do not call it.

- The Message is taken as it was sent, by the rules of the [lenient read](#lenient-read): a left-out argument with a default or the word
  `optional` is no issue. The completed message has the same issues. No message is returned.
- The parameters are optional. A bound whose parameter has no value is not checked; every other one is.
- For a message that has a [wire form](#encodable-and-document-only-types) and values for all parameters, there is no issue exactly when the
  completed message encodes; otherwise the first issue has the code and path of the error with which encoding refuses it. A message
  that the lenient read refuses has at least one issue.
- A range counts before a number is rounded: `100.4` is outside `between 0 and 100 step 1`. Rounding to a `step` or to the precision of the
  wire is no issue. `wire.notRepresentable` stays for what encoding refuses, such as a fraction in an `integer` field.
- A field without a wire form, such as a `:Map` or a List without `max`, is checked as in a [document](#document-checking), with the
  code of the same meaning from the table of [encoding errors](#decoding-untrusted-data). A [dependent field](#dependent-fields) needs a value; what
  it depends on is not compared.

An issue is a `GesSchemaIssue` with four texts:

| Part | Content |
| --- | --- |
| `Code` | the code of encoding, or of the lenient read for a label |
| `Place` | where the value stands, with numbers counted from 1: `entries[3].level`, in a List of Lists `rows[2][5]`. An entry of a handle Map counts in ascending key order, `seen[2].value.level` and `seen[2].key.id` |
| `Path` | the field path of a wire error, which is the place without its numbers: `entries[].level` |
| `Detail` | what the schema allows, such as `between 0 and 100`, `at most 32 bytes` or `one of #low, #high`. It never contains a value of the message, so an issue can be logged like a wire error. It is informative English text for the author of a script; an application compares and translates by code and place |

Both paths name the chosen alternative of a union after a colon, as wire errors do: `what:Wait.time`. The place is empty for the
message itself.

- A message that is neither the schema's nor a member of its set has the one issue `wire.typeMismatch` at the empty place.
- Tags that the message does not declare are one `wire.unknownTag` at the empty place, before the issues of the arguments.
- The arguments follow in declared order. A left-out one without a default that is not optional is `wire.missingField` at its name.
- The labels that fit nowhere follow in the order of the message, each `wire.typeMismatch` at the label: an unknown one, a further `_`
  and one that stands before an argument declared earlier, for which the declared argument counts as left out. A value under a declared label is
  checked there all the same.
- Inside a value, issues stand in the order of encoding: fields in declared order, elements in their order. A List that is
  too long or too short has that issue and those of all its elements. A value of another kind has one issue and nothing below it.
- Every wrong element has an issue of its own. A field that takes the value of a [sibling](#defaults) by default has the issues of that value too.
- In a union, a value that selects no alternative has the one issue of encoding. Inside the alternative its kind or type name
  selects, all issues count. A Map without a type name that fits none of several schemas has the first issue of the last of them, which is
  the error of encoding.
- For a set with [parameters](#set-parameters), the issues of the carried message stand below `message`, as `message.target`.
- At most 100 issues are given, the first in this order. A list of 100 may be cut off.

A Message of any size and depth can be checked: the time grows with what it holds, also where parts share their storage. A message without
issues allocates nothing in the check when its fields are ordinary ones.

The check throws only for a wrong call: a schema that is neither a message nor a message set, and a parameter value of another kind or unit
than the parameter's. A failing getter of an external value propagates as in the [value path](#value-path).

### Value path

For rare data, Runtime offers `GesSchemaValues`: `Encode(bot, value, buffer)` encodes a
[Record, Map or Message](#record-values), `Decode(bot, bytes)` returns the value and the
bytes it occupied, and `ReadKey(bot, bytes)` returns a [key](#keys) without decoding the
rest. An external value of the schema's type name encodes through its materialized fields, also as a nested Record or a baseline, and a failing getter propagates as the [runtime failure of a field read](PublicApi.md), not as a wire error. `Encode(bot, value, baseline, buffer)` and `Decode(bot, bytes, baseline)` do the same for a
[delta](#deltas) against a baseline value. A delta call encodes both values in full, so it takes scratch space of the
largest encoding per call, whatever the size of the data: the size is known only after encoding, and a counting pass first
would run external getters twice. A receiver of untrusted or frequent deltas uses `GesSchemaDelta` with its own buffers.
Swift uses the idiomatic spelling of the same concepts. Kinds do not convert implicitly:
the language computes with Boolean and Dice as numbers, but a Number, Quantity or Percentage
field rejects them with `wire.typeMismatch`, because decoding could not return them. A script
converts them explicitly with `as :Number`.

## Tools

Both CLIs print every [error of the sources](#source-errors) on a line of its own, `bot.gess(3,8): error schema.syntax: …`, wherever they read schemas
(*Since: Unreleased*; before, the first only), and provide:

```bash
ges schema check bot.gess
ges schema format bot.gess
ges schema hash bot.gess --root Bot --param worldWidth=5000m --param worldHeight=5000m
ges schema canonical bot.gess --root Bot
ges schema dump bot.gess --root Bot --param worldWidth=5000m --param worldHeight=5000m --data data.bin
ges schema dump bot.gess --root Bot --param worldWidth=5000m --param worldHeight=5000m --data delta.bin --baseline record.bin
ges schema layout world.gess panel.gess --root Bot --root GameAnswers --param worldWidth=2000m
ges schema layout world.gess panel.gess --all-roots --param worldWidth=2000m -o wire.layout.json
ges schema generate world.gess --root Bot --param worldWidth=2000m --language csharp --namespace Game.Net -o Bot.g.cs
ges schema generate world.gess --root Bot --param worldWidth=2000m --language swift --namespace Wire -o Bot.swift --check
ges schema generate world.gess panels.gess --wire world --param worldWidth=2000m --language swift --namespace Wire -o Wire.swift
ges schema generate world.gess panels.gess --model view --language csharp --namespace Game.Model -o Model.g.cs
ges schema generate map.gess --wire map --language swift --namespace Wire --models Model -o MapWire.swift
ges schema generate world.gess panels.gess --wire world --param worldWidth=2000m --language swift --namespace Wire -d Generated/Wire
ges schema generate world.gess panels.gess --model view --language swift --namespace Model -d Generated/Model --split file --check
```

`format` prints the recommended layout and, like document formatting, drops comments; input
and output must differ. A [module declaration](#schema-modules) stands first, followed by an empty line before the next declaration.
*Since: Unreleased — modules.* A schema field or a named type stays on one line while that fits 100 Unicode scalars and holds no axis
block; otherwise each further alternative of its union takes a line of its own, starting with `| ` and indented one level beyond the
field, with the marker after the last alternative. A line that is still wider ends with its type, and its
[clauses](#clauses-across-lines) follow in groups, each on a line of its own: size with `untrimmed` and number constraints, the anchor, the marker, `block`,
and `default` or `computed by`. Those of an alternative's type stand one level beyond the alternative, those of the field one level beyond the
field. A polygon keeps its `max` before its axis block, and a group is never broken, however wide it is. *Since: 0.7.0 — clauses on their own lines.*
Message arguments stay on the line of their message. The members of an [extension](#extensions) block stand on lines of their own,
indented by two spaces, with the arrow `→`; one wider than 100 Unicode scalars gives each argument a line of its own, indented
by four. Those of an [external type](#external-types) follow the same layout, the fields first and then the constructors.
A [set of imports](#sets-of-imports) has one entry on each line, those to open each with its own `open`.
*Since: Unreleased — extensions, external types and sets of imports.* An option a command does not use is a usage error.
`hash` prints the schema hash and, with parameters, the binding hash. A `--param` of `hash`
or `dump` for a parameter the root does not reach fails with `schema.unknownName`, so that a
misspelled name cannot go unnoticed; naming a parameter twice is a usage error. `dump` makes binary
data readable through the schema: it lists each field with path, bit offset, width and
decoded value, and ends with the first error, its field path and bit offset; invalid data
gives exit code 1. Its text is the same in every port. Each field is one line,
`<path> bit=<offset> width=<bits> value=<value>`, whose width includes a presence bit. The value
is `true` or `false`, a number, a quoted Text, the [Bytes literal](Language.md#bytes) `:Bytes("…")`, `#<tag> index=<i>`, `#<tag>` for a `:Tag max n`, the set members as `#<member>` separated by spaces, or `none`, then
` mask=<mask>` for Flags, `count=<n>` for a List or Dice (a [fixed List](#fixed-lists) writes no count, so its width is 0),
`<alternative> index=<i>` for a union, with the type name of the alternative, or `absent`. A nested
schema, Point, Vector, Box, Box corner, Disc or Disc centre has no line of its own, only its fields; a Poly has the line of a List. A message set starts with
the lines of its [parameters](#set-parameters), then `message <name> index=<i>`. A valid record ends with `bytes <n>`, an invalid one with
`error <code> path=<path> bit=<offset>`. With `--baseline` the data is a [delta](#deltas): a first
line `delta bytes <n>` is followed by the lines of the resulting record, or the error ends the text
with its bit offset in the delta. An invalid baseline is the single line `baseline error <code> path=<path> bit=<offset>`
with its offset in the baseline. A Text is quoted with `'` on one line:
`\\`, `\'`, `\n`, `\r` and `\t` are escaped, and other controls are written `\u{hex}`. A
decoded number uses its shortest digits. It is positional, without a trailing `.0`, when it
has at most 21 digits before the decimal point or at most 3 zeros directly after `0.`,
otherwise `d.ddde+x` or `d.ddde-x`. `:show` in the
console and the highlighter know `.gess`, and the editor bundles have a grammar for it.

`layout` prints the [generation layout](#generation-layout) of one or more roots. `--root` may be
repeated; naming a root twice is a usage error. A `--root` may name a [network](Network.md#declaration): it follows the
network with the roots of its routes in route order that are not roots yet, and generated code gets the
[network constants and typed functions](#network-constants) beside their types. *Since: 0.6.0.* `--all-roots` makes every declaration of the files
except networks, extensions and external types a root, in declaration order, apart from those that cannot be a root: an abstract schema, and a schema
whose [dependent fields](#dependent-fields) look up an anchor or root list that only an enclosing record holds, which
the declarations that hold it reach (*Since: 0.7.0*). A root is written as in the [API](#declarations): plainly, or as `:Name` or
`Name()` where a message shares its name. `--wire <group>` makes the [wire roots](#roles) of the group in the given files the roots,
in declaration order, and `--model <group>` the model roots, which `layout` then prints as the [model layout](#model-layout)
and `generate` writes as [model types](#model-types). Exactly one of `--root`, `--all-roots`, `--wire` and `--model` is
given, a run names one group, and a group without a root in the files fails with `generate.usage`; wire and model code go to
separate files. A `--param` that no root reaches fails with `schema.unknownName`, and so does a reached parameter without a
value; models reach no parameter, so every `--param` of a `--model` run fails, and `--checked-exclusivity` is a usage
error there.

`generate` takes the same roots and parameters and writes code in the language of `--language`,
`csharp` (C# 9, for Unity), `swift` (Swift 6, without Foundation) or [`typescript`](#typescript) (*Since: 0.7.0*);
every CLI writes every language, and both CLIs write identical text. Each reached schema becomes one type that writes and reads its
records over the [bit primitives](#bit-primitives) with the bytes, `wire.*` codes and field paths of
the writer and reader, with parameters as constants. A type without Text, Bytes, List or Dice, directly or
in a type it holds, is a value type (C# `struct`, Swift `Sendable` struct); otherwise it is a class
whose storage grows when a read or a caller needs more room and is then reused, so that reading and
writing allocate nothing once it has held its largest data. A Text is held as UTF-8 bytes with a
string view, Bytes as bytes (C# a span with a `Set<Field>` method, Swift `[UInt8]`), a List or Dice as a C# `List<T>` or Swift array, and a list element that is a union,
Text, Bytes or List as a generated item type. A closed Tag is an enum `<Field>Tag` nested in its record; a Tag of a
[tag set](#declarations) uses the one enum `Name` that the file declares beside its records, whose raw value is the
index. Flags are a `<Field>Flags` type as in [model types](#model-types), whose
raw value is the wire mask. A `:Point` or `:Vector` is the runtime's
[`GesPoint` or `GesVector`](PublicApi.md#spatial-values), and a `:Box` its [`GesBox`](PublicApi.md#geometry-library) and a
`:Disc` its `GesDisc`, and a [date or time](#date-and-time) its runtime type, such as `GesDate`, in every field, list element and alternative; quantization stays per field, and reading or quantizing
a Box makes a new, ordered one, and a Disc a new one. A `:Poly` is the List of its Points, which reading reuses, with a view `<Field>Poly` (Swift `<field>Poly`) that
makes the `GesPoly`: an immutable polygon that checks its validity when it is made could not be read without allocating. An axis that a block leaves out is not transmitted: writing a record or a delta whose omitted axis is not zero fails
with `wire.typeMismatch` at the field's path, as the [value path](#value-path) does, and reading sets it to zero. An `optional` field adds a presence flag and, for a value
type, a nullable view. A message adds a Boolean per tag, and a message set holds the selected
member and one record per message. After a failed read the values of the target are unspecified.

<a id="message-cases"></a>A message set also generates its nested type `Case` with one case per member that holds the
member's record: C# an abstract class with one sealed subclass per member and its record in `Value`, for pattern
matching; Swift an enum with one associated value per case, `Sendable` when its records are. C# `ToCase()` (Swift
`asCase`) returns the selected member as a case, and `Assign(case)` (Swift `assign(_:)`) selects the case's member and
takes its record. — **Since: 0.6.0**

A set with [parameters](#set-parameters) holds them as fields before the selected member, generated like the arguments of
a message, so `DroneCommands` has `ids` beside `selected` and its records; writing and reading the set write and read
them first. Its `ToMessage` (Swift `toMessage()`) gives the envelope message and `ReadMessage` reads one. A parameter
named like a generated member of the set, such as `selected` or `asCase`, is `generate.nameCollision`. *Since: 0.7.0.*
A field named like its type, which C# does not allow, gets the suffix `Value` in every language.

A schema with a [recursive List](#recursion) is a class whose List holds records of itself. Its internal methods take the
level of the record as a last parameter, 1 by default, and pass one more to the records in the List; at the depth the
List writes and reads nothing and fails with `wire.tooDeep` and its detail when it holds a record, in writing, counting,
comparing, quantizing and deltas alike. Its field paths list its own fields first and then the deeper levels, so its own
offsets stay constants at every level. No other schema changes: a schema that holds a recursive one calls it as any
nested record, and every schema without one generates the same code as before recursion existed, which
`scripts/compare-schema-generation.py` checks against a recorded digest of every corpus schema's output.

A required list of class elements gets `Set<Field>Count(count)` (Swift `set<Field>Count(_:)`), which sets the list to
`count` elements the record reuses, as a read does, so a caller fills it without allocating once it has grown; the
elements keep earlier values until their fields are set. A list of Text or `:Tag max n` elements also gets
`<Field>Values` (Swift `<field>Values`), its elements as C# `string[]` or Swift `[String]`; reading and setting it
allocate, and setting reuses the elements. A field whose name collides with either fails with `generate.nameCollision`.

A record writes into a caller's buffer with `Write` (Swift `write(into:)`), for which `MaxByteCount` always suffices, and
into a new array of its exact size with `ToBytes` (Swift `encoded()`). `ByteCount` (Swift `encodedByteCount()`) returns
that exact size without writing, with the same `wire.*` failures; `ToBytes` uses it, so it never allocates the largest
encoding. A record of `:Bytes max 4194304` that holds a kilobyte allocates a kilobyte. Deltas offer the same with
`DeltaByteCount` and `ToDeltaBytes` (Swift `deltaEncodedByteCount(against:)` and `deltaEncoded(against:)`). Counting
runs the write over a counting [`GesBitWriter`](#bit-primitives) and skips the bytes of a Text or Bytes at once, so a full
write costs about one and a half writes and a sparse large record a fraction of the old allocation. A delta writer tries
elements and takes unchanged ones back, so `ToDeltaBytes` sizes its buffer by the counting writer's `RequiredByteCount`
and returns the exact bytes.

Every generated record compares by wire values with `WireEquals`, the indices and stored bits
that it writes, never raw numbers; `Quantize` replaces each quantized number by the value its index
decodes to, and a class copies another record into its storage with `CopyFrom` (Swift
`copy(from:)`). A schema writes a delta against a baseline with `WriteDelta` and reads one with
`ReadDelta`, with the bytes, codes and paths of [`GesSchemaDelta`](#deltas-between-records); the
baseline is never changed, and a target whose read failed must not serve as a baseline. A read
overwrites the target's storage: the record, the class records it holds and the elements its lists
reuse. The baseline must share none of it. Before it reads, `ReadDelta` rejects with
`wire.overlappingBuffers` and an empty path a baseline that is the target and, in checking builds,
one that holds any record of that storage or, in C#, any list of it. Checking builds define `DEBUG`
or `GES_CHECK_SHARING`, and in C# also Unity's `DEVELOPMENT_BUILD` or `UNITY_EDITOR`; other builds
skip that walk for speed, and a shared baseline gives unspecified values there. `CopyFrom` from the
record itself, or in C# from a record with the same list in the same place, keeps its values, and so
does an unchanged list of that kind in `ReadDelta`; `CopyFrom` checks nothing else, so the source
must not hold another record of the target's storage. Lists of keyed elements take the [keyed-list](#keyed-lists) form, like
every delta.
With `--values`, a schema also converts to and from a GES value with `ToGesValue` and `ReadGesValue` (Swift
`toGesValue()` and `read(gesValue:)`), and a message or message set to and from a message with `ToMessage`
and `ReadMessage` (Swift `toMessage()` and `read(message:)`). The conversion goes through the record's
bytes and the [value path](#value-path), so it gives exactly its values, codes and paths; for that the
code embeds the schema sources under their file names and binds them once per type with the
generation's parameters, and a binding hash that differs from the generated one fails the conversion. Each type binds
on its own as a type that a root reaches (`GesSchema.BindReached`, Swift `bindReached(parameters:)`), as the
[generation layout](#generation-layout) binds it: a reached schema whose [dependent fields](#dependent-fields) look up
an anchor in the record around it, such as a `name in` field of a keyed List of its root, converts its own records too,
and its bytes are those it has inside that record, since a dependent field encodes as its base type. *Since: 0.7.0
— reached types.* It
allocates and serves values from scripts, not the hot path. A message with an [argument default](#argument-defaults), and
a message set with such a member, adds `ReadMessageLenient(message)` (Swift `read(lenientMessage:)`), which completes the
message with the [lenient read](#lenient-read) and then reads it like `ReadMessage`.

A message type with an argument default also gets an initializer from its arguments, unless an argument is a union,
Bytes or List; a message without one generates exactly as before. Swift `init(count: Int64 = 1, …)` gives each defaulted
argument its default and each optional argument `nil`, which leaves it absent. C# allows defaults only on trailing
parameters, so its constructor gives a defaulted argument its default, and an optional one `null`, only when every later
argument has a default or is optional; a C# class keeps a public parameterless constructor beside it. Swift `Fire()`
and C# `new Fire()` still call the initializer that sets every field to its zero value, not the defaults. Encoding writes
the value the type holds. A Swift class marks its stored properties
`@exclusivity(unchecked)`, since the dynamic exclusivity checks would take about half the time of
reading and writing; a caller must therefore not access one record while another access to it is
under way, such as passing a list of it `inout` while the record reads into it, which is undefined
instead of a trap. `--checked-exclusivity` keeps the checks. Bounds and the end of buffers and data stay
checked either way, and classes are not `Sendable`, so Swift 6 does not let threads share them. `--namespace` puts the types into a C#
namespace or nested Swift enums, and `--access internal` hides them from other modules. With
`--check`, `generate` compares its text with the file of `-o` and fails with `cli.outdated` when it
differs or is missing. The text starts with a header that names the roots, parameters and hashes (for a network its
network hash), without a date or version. A generation request that cannot be carried out fails with a
`generate.*` code: `generate.nameCollision` when two generated names of one type are equal (in Swift a
`:Flags` member `#rawValue` meets the mask of its `OptionSet`), when a type that a record nests for a field, such as
`SlotsItem` or `ModeTag`, takes the name of a schema, message or tag set of the generation, which it would hide for every
reference inside the record, when a type or a C# member takes the name of a runtime type that generated code names
without qualification, such as `GesValue`, `GesSchemaSet` or `IGesModel` (only GES's own schemas can declare such
[reserved names](#reserved-names); the generators keep an explicit list of these runtime types, which a test in each port
derives from the checked-in generated code), when a Swift type takes a name that
generated Swift uses without qualification (`Any`, `AnyObject`, `Array`, `Bool`, `CaseIterable`, `Codable`, `Double`,
`Equatable`, `Error`, `GameEventScriptRuntime`, `Hashable`, `Hasher`, `Identifiable`, `Int`, `Int32`, `Int64`, `OptionSet`,
`Protocol`, `Result`, `Self`, `Sendable`, `String`, `Swift`, `Type`, `UInt16`, `UInt64`, `UInt8`, `UTF8`,
`UnsafeMutableRawBufferPointer`, `UnsafeRawBufferPointer`, `Void`), when two decoders of model values (with `--values`) take one name, each named after its record, its tag set or the owner and nested type of its closed Tag, Flags
or union without the dot, such as a record `:ReachList` with a union field `item` (`ReachListItemAlternative`) beside a
named union `:Reach` with a List of a union (`Reach.ListItemAlternative`), or two named unions or tag sets; the rule
follows the C# decoders, so a collision of a closed Tag fails in Swift too, which reads closed Tags without one, or two [split](#split-output) file names differ only in
case, `generate.invalidNamespace`, and `generate.usage` when the [Generator API](PublicApi.md#schema-code-generation)
receives no root or a split that does not fit the call. Generated C# instead qualifies every platform type it uses that
a type or member of the same name could hide, such as `global::System.Math` and `[global::System.Flags]`, so a schema
`:Math` or a field `system` needs no reservation.

<a id="private-names"></a>The internal members of generated types reserve no name either: they begin with two underscores, such as
`__same` or `__Busy`, and the storage, pools and helper methods of a field carry its name between two underscores and one, such
as `__Name_`, `__Name_Length` or `__total_Sum0` for a field `name` or `total`. Field names hold no underscore, so no such name
equals an internal member or the one of another field, and a field or computed field may be named `same`, `busy` or
`nameLength`. Likewise, helpers of a type join its name with two underscores, which no type name holds (`Fleet__Value`), and
locals of generated code never take a declared name. C# code whose member hides one that every object has, such as a field
`memberwiseClone`, switches off the warning CS0108 for the file.

#### Message type names

> **Since: 0.7.0**

A message and a schema, message set, tag set or network may share a name ([declarations](#declarations)), but generated
code declares both as types of one namespace. `--message-suffix <text>` (option `MessageSuffix`, Swift `messageSuffix`,
empty by default) names every generated message type `<Name><text>`, such as `MoveMessage` for a message `Move`, in wire
code and in the [model messages](#model-message-sets) of model code alike; the text holds only ASCII letters, digits and
`_`, else `generate.usage`. Everything else keeps the declared name: message sets, the members, cases and `Case` types of
a message set, the constants, functions and handler names of a network route, the name of the GES message a model
converts to and from, schema hashes, canonical forms, the `name` of the generation and model layouts, documents,
diagnostics, field paths and wire bytes. Generations with different suffixes therefore exchange the same bytes and
messages and interoperate. A generated message type that takes the name of another generated type, a tag set or a
network, such as a message `Shield` beside `:Shield` without a suffix or `Shield` with the suffix `Message` beside
`:ShieldMessage`, is `generate.nameCollision`, whose message names both declarations and suggests `--message-suffix`.
*Since: 0.7.0 — model messages.*

#### Packed records and models

> **Since: 0.5.0**

A [packed schema](#packed-schemas) is one type in model and wire code, its model type below: a value type over one word of
its width, whose fields are computed properties over their bits. A field of it in a wire record is a plain value and a
`:List` of it a `List<T>` or Swift array of words, which a reader fills a word at a time: when the data holds all
elements, it checks the remaining bits once and reads each word as one value, never a GES value. A word with an index
beyond a field's range, such as 10 in a field `between 0 and 9` of 4 bits, or beyond a closed Tag's tags, is
`wire.invalidIndex` at that field's path in either path, and the per-word check is left out when every field uses all of its
bits. Writing checks a word that was taken unchecked field by field, `wire.outOfRange` at the field, and a word with bits
above the fields at the record. A packed wire root gets the wire members of every root over its word; its record takes
`ceil(bits / 8)` bytes and its delta is a change bit and the word, so `MaxByteCount`, which serves both, is
`ceil((bits + 1) / 8)`. Where the wire code declares a packed root itself, its wire members extend the same type, so a
field named like one of them, such as `encoded` in Swift or `ToBytes` in C#, is `generate.nameCollision`.

`--models <namespace>` (an empty string for the global namespace) is for wire code that sits beside model code of the
same schemas, generated with `--model` into that namespace in the same module. The wire code then uses the models'
packed types instead of declaring its own, so a wire record with a List of packed records exposes the models' type as its
array element (`points: [MapPoint]`, C# `List<MapPoint>`), and assigning such a List between a model and a record copies
no element. Every wire record whose schema a model root of any group reaches also converts to and from its model
directly, field by field, without GES values and without the bytes: C# `ToModel()` and `CopyFrom(model)`, Swift
`toModel()`, `read(model:)` and the model's `init(wire:)`. So does every wire message that a [model message
set](#model-message-sets) reaches, into the message's model, and a wire message set that is also a model set (`wire model
messages DroneCommands`) into its model set, with its parameters and the case of its selected member. *Since: 0.7.0
— messages and sets.* The conversion compares the model type's `SchemaHash` with the
record's, so a model generated from another state of the schema fails with C# `InvalidOperationException` or a Swift
precondition and is never converted. Values are checked when the record is written, as for any value a caller sets.
Each field converts as the record holds it: an absent optional field stays absent in the model and back, also where it
[defaults](#defaults) to a sibling that the model's initializer would otherwise give it.
A packed wire root shared with the models gets its wire members in the wire namespace, so that several wire generations
of one module may share the model type: C# as extension methods of the model's struct in a static class `<Name>Wire`,
Swift as static members of an enum `<Name>Wire` that take the record (`Wire.MapPointWire.encoded(point)`,
`read(&point, from: bytes)`); both hold `BindingHash`/`bindingHash` and `MaxByteCount`/`maxByteCount`. Such a root converts
to and from GES values through its model's `--values` conversion, which gives the same Record. The conversion of wire
records and the wire members of a packed root that wire code declares itself extend their types at file scope, also in
split files, and name wire and model types so that neither hides the other. `--models` must name another namespace than
`--namespace`, and where one of the two namespaces continues the other, its next component must not be the name of a
type in the shorter one, else `generate.nameCollision`: a type that the wire code declares, including its `<Name>Wire`
types but not the packed types that the models declare, or a model type of a group whose models the wire code converts to,
whose namespace holds them all; a `<Name>Wire` that another type of the generation already names is
`generate.nameCollision` too. The wire code converts to the models of exactly the groups whose model roots reach one of its
records, messages or sets; another group, such as one of schemas that only a model root reaches, is generated into
another namespace and does not count. The wire code names the model messages with its own `--message-suffix`, so the
models of those groups are generated with the same suffix. Two counted groups whose model types share a name, such as a
message `Shield` in one and a schema `:Shield` in the other without a suffix, would declare that name twice in the models'
namespace and are `generate.nameCollision`, whose message names both groups and suggests generating the wire roots that
reach each group separately, each with that group's namespace in `--models`, or a message suffix where a message is
involved. *Since: 0.7.0 — only converted groups count.* A Swift file declares its namespace components as enums, extending those that another
generation of the module declares, and then extends the whole namespace with its declarations (`enum Wire {}` then
`extension Wire { … }`), as split files do; there Swift finds neither the members of an enclosing component nor a later
component of the namespace. Swift wire code that shares packed types names the models' types through their namespace
from inside the wire namespace, a conversion names the models' and the wire namespace from an extension of its record at
file scope, and a model's `init(wire:)` names the wire namespace from an extension of the model. So the first component
of a non-global models' namespace must not be the name of a type that the wire code declares where it shares packed types,
nor of a type nested in a wire record that names it, and the first component of the wire namespace not that of a type
nested in a model that a conversion extends, else `generate.nameCollision`; C# qualifies them with `global::`. Members
begin with a lowercase letter, so the namespaces of Swift wire code with `--models` and of its models begin with an
uppercase one (`generate.invalidNamespace`), and the first component of any Swift namespace must not be the name of a
Swift type that generated code names without qualification (`generate.nameCollision`). Two generations of one module
whose namespaces share leading components must declare them once: wire code extends the components it shares with the
models' namespace (`extension Game { enum Wire {} }` beside models in `Game.Model`), and `--extend-namespace <A>`
(`ExtendNamespace`) makes any generation extend the leading part `A` of its namespace, which another generation declares:
`Game` for `Game.Panels` writes `extension Game { enum Panels {} }`, and `Game` for `Game` declares no enum.
A part that does not lead the namespace is `generate.usage`, and C# generation, whose namespaces merge, rejects it with
`generate.usage` too. The conversion members take the wire code's `--access` and name the models' types, so the models need the same
`--access`, or a broader one. `--models` is
only for wire code and is a usage error with `--model`.

`ToGesValue` and `ReadGesValue` go through the record's bytes and build one GES value per element, so on a List of millions of
packed records they take far longer and much more memory than the record's own reading and writing; scripts that need
such data take it as a Record, and native code uses the conversion above.

### Network constants

> **Since: 0.6.0**

A [network](Network.md) root generates one type named after the network: a C# `static class` and a Swift `enum` without
cases. It holds the network hash with the given parameters, C# `const ulong Hash` and Swift `static let hash: UInt64`,
and per route its route index, named after side, verb and root (`ClientSendsCommands`, Swift `clientSendsCommands`),
C# `const int` and Swift `Int`. A route with `at most every` adds the interval in microseconds under the route's name and
`EveryMicroseconds`, C# `const long` and Swift `Int64`. A network name takes part in the name checks of the generation like
a type.

Per route the type also holds a typed function named after side, imperative verb and root (`ClientSendCommands`,
`ServerPublishWorld`, Swift `clientSendCommands`). It writes the root record into the caller's buffer, which the root's
`MaxByteCount` bytes always suffice, and passes the written bytes to `Send` or `Publish` of the given connection with the
route's index. It returns that call's status and allocates nothing; a record that does not encode fails like the record's
own write (C# `GesWireException`, Swift `GesWireError`). C# takes `(GesNetworkConnection connection, in Root value,
Span<byte> buffer)`, Swift `(_ value: Root, on connection: GesNetworkConnection, buffer: UnsafeMutableRawBufferPointer)`.
Generated code of a network therefore uses the Network package (C# `GameEventScript.Network`, Swift
`GameEventScriptNetwork`) besides Runtime. Receiving needs no generated member: the event's route selects the root, whose
`Read` decodes the payload.

```gess
network :Game as {
  client sends Commands reliable
  server publishes :World latest at most every 50ms
}
```

```csharp
public static class Game
{
    public const ulong Hash = 0x…UL;
    public const int ClientSendsCommands = 0;
    public const int ServerPublishesWorld = 1;
    public const long ServerPublishesWorldEveryMicroseconds = 50000;

    public static GesNetworkSendStatus ClientSendCommands(GesNetworkConnection connection, in Commands value, Span<byte> buffer)
        => connection.Send(ClientSendsCommands, buffer.Slice(0, value.Write(buffer)));

    public static GesNetworkSendStatus ServerPublishWorld(GesNetworkConnection connection, in World value, Span<byte> buffer)
        => connection.Publish(ServerPublishesWorld, buffer.Slice(0, value.Write(buffer)));
}
```

```swift
public enum Game {
    public static let hash: UInt64 = 0x…
    public static let clientSendsCommands = 0
    public static let serverPublishesWorld = 1
    public static let serverPublishesWorldEveryMicroseconds: Int64 = 50000

    public static func clientSendCommands(_ value: Commands, on connection: GesNetworkConnection, buffer: UnsafeMutableRawBufferPointer) throws(GesWireError) -> GesNetworkSendStatus {
        let count = try value.write(into: buffer)
        return connection.send(route: clientSendsCommands, payload: UnsafeRawBufferPointer(rebasing: buffer[..<count]))
    }

    public static func serverPublishWorld(_ value: World, on connection: GesNetworkConnection, buffer: UnsafeMutableRawBufferPointer) throws(GesWireError) -> GesNetworkSendStatus {
        let count = try value.write(into: buffer)
        return connection.publish(route: serverPublishesWorld, payload: UnsafeRawBufferPointer(rebasing: buffer[..<count]))
    }
}
```

### Typed ends

> **Since: 0.6.0**

Beside its constants, a network root generates one typed end per side, nested in the network type: `Game.Client` and
`Game.Server`, C# `sealed class` and Swift `final class`. Each wraps an [end](Network.md#ends) of its side, which it takes
when it is created and whose bound network must have the network's hash (else C# `ArgumentException`, Swift
`GesApiError.invalidArgument`), and hides route indices, payload bytes and buffers. The untyped end and the connection stay
reachable (C# `End` and `Connection`, Swift `end` and `connection`; on the server `Connection(client)`).

**Sending.** Per outgoing route a method named after the side's verb: `Send` or `Publish` (Swift `send(_:)`,
`publish(_:)`) with the root record, on the server also `Send(value, client)` (Swift `send(_:client:)`) for one client. It
writes the record into a buffer that the end owns, sized by the largest root encoding of the side, and returns the end's
send status; a record that does not encode fails like its own write. A message-set root without
[parameters](#set-parameters) also takes its [case](#message-cases); one with parameters takes the set record only, which
holds them. *Since: 0.7.0 — set parameters.* The methods allocate nothing for a record. The typed end also forwards closing, and on the server
refusing, per-client closing, and, when the side publishes topics, subscribing and unsubscribing with the nested enum
`Topic` of its topics. When the server publishes a reliable topic, its typed end also forgets a topic's kept state with
`Unpublish(Topic)` (Swift `unpublish(_:)`), which forwards to [`Unpublish`](Network.md#ends) and like it rejects a latest
topic (C# `ArgumentException`, Swift `GesApiError.invalidArgument`). *Since: 0.7.0 — `Unpublish(Topic)`.* For
[reconnecting and resuming](Network.md#reconnecting) the client's typed end forwards `SetToken(token)` (Swift
`setToken(_:)`, TypeScript `setToken(token)`) and the server's `Resume(client, previous)` (Swift
`resume(client:previous:)`), each failing like the end's method. *Since: 0.7.0 — `SetToken`, `Resume`.* The
server's `RemoteAddress(client)` (Swift `remoteAddress(client:)`) gives the [address](Network.md#client-addresses) of a
client's transport like the end's method, also inside the handler methods, whose parameters do not carry it.
*Since: 0.7.0 — `RemoteAddress`.*

**Ticks.** A side that publishes topics opens a [tick](Network.md#ticks) through its typed end. The nested `Tick` offers
`Publish` per topic and `Include(Topic)`. C# `BeginTick()` returns it as a `readonly struct` whose `Dispose` closes the
tick once: a further call, also on a copy, does nothing. Swift `publishTick(_:)` passes it to a closure, closes the tick
after the closure, also when it throws, and returns the status of closing.

```csharp
using (var tick = server.BeginTick())
{
    tick.Publish(world);
    tick.Include(Game.Server.Topic.Weather);
}
```

```swift
try server.publishTick { tick in
    try tick.publish(world)
    try tick.include(.weather)
}
```

**Receiving.** `Poll` hands typed events. C# takes a handler of the nested interface `IClientHandler` or `IServerHandler`
with one method per event, each with an empty default, called without allocating for a struct handler. Swift `poll(_:)`
takes a closure over the nested enum `ClientEvent` or `ServerEvent`. One method or case per received route carries its
record, borrowed until the handler returns: the end owns one record per route and reads into it, so a large world at a
high rate allocates nothing in C#. A Swift case carries a struct record as a copy and a class record borrowed like C#. A message-set root carries its case. An event is
named after the root, or after verb and root (`SentWorld`, `PublishedWorld`) when the other side both sends and publishes
that root. The events of the end follow: `Connected`, `Disconnected`, `Reconnecting` (attempt, delay in microseconds and
the drop's code, detail and whether the server closed it) and `Reconnected` (security and whether the session resumed) on
the client, `Connecting` (token and the previous client whose resume key the hello presented, -1 without one),
`ClientConnected`, `ClientDisconnected`, `ClientSuspended` (the drop's code, detail and whether the client closed it) and
`ClientResumed` (security) on the server, `Tick`, `TransferProgress`, `TransferCancelled` and `Received`; server events
carry the client id. *Since: 0.7.0 — reconnect and resume events, the previous client of `Connecting`.* *Since: 0.7.0 — store events.* An end whose side holds a store the other side owns
([stores](Network.md#stores)) also reports `StoreUpdated` with the store index and the [cache view](Network.md#cache-updates) `added`, `changed`,
`removed` and `evicted`, the last two as removals with their [reasons](Network.md#removal-reasons); an end whose side owns a store accepting
the other side's changes reports `ChangeRequested` and `CompensationRequested` with the store index and the request, and
the other end `ChangeAnswered` with transaction id, reason, detail, parked conflicts and [issues](HostRuntime.md#answer-issues) and `CompensationAnswered` with
transaction id and reason. A network without such owners generates none of them. A received name that repeats one of these fails with `generate.nameCollision`; the end's internal fields never collide with received roots. The constants, properties and typed functions of the network type must differ from one another in the spelling of each language, and in C# none may take the network's name (`generate.nameCollision`). The types nested in a network, `Client` and `Server` with `IClientHandler` and `IServerHandler` in
C# or `ClientEvent` and `ServerEvent` in Swift, and `Topic` and `Tick` in an end that publishes, would hide a root, a tag
set or the network of their name for the code inside; such a name fails with `generate.nameCollision` too. A payload that does not
decode as its root closes the connection with the detail `undecodable :Root`, for a message or message set root `undecodable Root`, and reports nothing; the end skips the
connection's later events of that poll up to its disconnect ([ends](Network.md#ends)).

```swift
try client.poll { event in
    switch event {
    case .connected(let security): status = security
    case .world(let world): view.world = world
    case .received: view.commit()
    default: break
    }
}
```

### Generated party values

> **Since: 0.7.0**

A network root with [party values](Network.md#party-values) generates one type for them, nested in the network type:
C# `readonly struct Party` and Swift `struct Party: Hashable, Sendable`, with one optional member per value in declared
order (C# PascalCase, Swift camelCase), absent (`null`, `nil`) until set. A handle value holds the generated handle type
of its handle type, whose version does not count; a Boolean is `bool`/`Bool`; a Tag value a nested enum
`<Name>Tag` of its closed set in declared order, also for a named tag set; a whole number `long`/`Int64`, a fractional one
and a Quantity `double`/`Double` in the declared unit, a Percentage its ratio. C# takes the values as optional constructor
parameters, Swift as an initializer with `nil` defaults and mutable properties. `ToGesValue()` (Swift `toGesValue()`)
returns the Map that [`SetParty`](Network.md#party-values) takes: each present value by its name, empty when none is,
a Quantity with its unit. A name the type and its members would share fails with `generate.nameCollision`, as does
`Party` beside another member of the network type.

Every typed C# and Swift end of a network with party values sets the other side's values with them, since the
[visibility rules](#generated-visibility-rules) and the resolvers of any store the side owns read them: the client end `SetParty(in Party)` (Swift `setParty(_:) throws`), the server end
`SetParty(int client, in Party)` (Swift `setParty(_:client:) throws`). They forward to the connection's or the server
end's `SetParty` and fail as it does. Clearing the values at logout stays the embedding's duty: it sets `default` (Swift
`Party()`).

TypeScript generates the interface `<Network>_Party` (also `<Network>.Party`) with one optional `readonly` member per
value: the handle class, `boolean`, the string literal union of a Tag's set, and `number` or, for an integer without a
range or beyond ±(2^53−1), `bigint`. The TypeScript client sets no party values and applies no rule; it reads them to
predict what an owner shows.

```gess
network :Account as {
  party viewer: @Profile
  server owns @Profile visible where card.isPublic or self = party.viewer
}
```

```csharp
public static class Account
{
    public readonly struct Party
    {
        public Party(ProfileHandle? viewer = null) { Viewer = viewer; }
        public ProfileHandle? Viewer { get; }
        public GesValue ToGesValue() { … }
    }

    public static bool IsProfileVisible(in Profile state, ProfileHandle handle, in Party party)
        => state.Card.IsPublic || party.Viewer != null && handle == party.Viewer.Value;
}
```

### Generated visibility rules

> **Since: 0.7.0**

Per owned handle type with a [visibility rule](Network.md#visibility-rules) whose state record the generation holds (a
root of the generation, or reached from one, and not packed), the network type gets a static function that tests the rule
as the owner does: C# `static bool Is<Type>Visible(in State state, <Type>Handle handle, in Party party)`, Swift
`static func is<Type>Visible(_ state: State, handle: <Type>Handle, party: Party) -> Bool` and TypeScript
`static is<Type>Visible(state, handle, party): boolean`. A network without party values omits the `party` parameter.
`state` is the entry's full state as a wire record, `handle` its handle, which `self` reads without its version, and
`party` the values of the other side. The result is `GesSchemaValues.IsVisible` (Swift `isVisible`) for the same
state, handle and values: true only where the rule is true, false where it is false or gives nothing. A party value
that is absent gives nothing, which the three-valued `and` and `or` take as the virtual machine does, so `card.isPublic
or self = party.viewer` shows a public profile without a viewer, while a private one stays hidden until the viewer is
its owner. The function follows the [computed fields](#computed-fields) exactly: the same analysis chooses the plain
binary64 or Boolean form where the bits provably match, else the dynamic form over `GesComputed`, and sums and polygons
become private static helpers of the network type. A [meta member](Network.md#visibility-meta-members) reads the members
of the generated handle types, and a comparison with `@root` compares the ids alone. An owned type whose state the generation does not hold gets no
function; generate with the state schema as an additional root. Each view of an [`owns` block](Network.md#owns-blocks) with a rule gets its own
function; that of a projection among several views names it: `IsWorkflowAsArchivedWorkflowVisible`. Networks without rules generate unchanged code.

### Schema sets

> **Since: 0.6.0**

`--schemas <Name>` (option `SchemaSet`) generates one public schema set type named `Name` in the generation's namespace,
a C# `static class` and a Swift `enum` without cases, under `--access`. It embeds the schema sources under their file
names, parses them once on first use and holds:

- `Hash` (Swift `hash`), a `ulong` FNV-1a 64 hash over each source's name and text and each parameter's name and literal,
  each followed by a zero byte, in generation order;
- `Set` (Swift `set`), the parsed `GesSchemaSet`, and `Parameters` (Swift `parameters()`), the generation's parameter
  values as a new instance per access (Swift per call);
- `Bind(root, bindingHash)` and `BindNetwork(name, hash)` (Swift `bind(_:bindingHash:)` and `bindNetwork(_:hash:)`), which
  bind with those parameters, a schema as a type that a root reaches as the value conversions do, and fail when the binding or network hash differs from the given one (C#
  `InvalidOperationException`, Swift the nested error `Mismatch` with the name);
- `ReadDocument(text, roots)` (Swift `readDocument(_:roots:)`), document reading against the embedded sources as in
  [model documents](#model-documents).

Several threads may use generated code for the first time at once: each gets the same set, and the same bound schemas,
networks and handle types, also where the generation has helpers of its own instead of a set.

The set replaces the per-generation helpers that `--values` and `--documents` otherwise generate: value conversions
bind through `Bind`, model documents read through `ReadDocument`, and each [network](#network-constants) type adds
`Bound` (Swift `bound`), the network bound once through `BindNetwork` with the generated hash, which throws on access
when it no longer binds. `--use-schemas <A.Name>` (option `UseSchemaSet`) declares no set and uses the set that another
generation declared under its qualified name, so wire code and models of one target embed the sources once; that
generation must hold every source and parameter the using one needs. Both options together, a name that is no
identifier or a keyword, or a qualified name with an empty or invalid part fail with `generate.usage`; a set name that
another type of the generation has, or with C# the name of one of the set's members (`Hash`, `Set`, `Parameters`,
`Bind`, `BindNetwork`, `ReadDocument`, `__set`), fails with `generate.nameCollision`. Model code with `--schemas` declares its set
with the model sources and no parameters.

`--import <Module>` (option `Imports`), repeatable, adds `import Module` lines to generated Swift after the runtime
imports, for a set or models in another module; with C# it fails with `generate.usage`, since C# names the set
qualified. The [split](#split-output) manifest names `schemaSet`, `useSchemaSet` and `imports` only when given. Without these options the generated code is unchanged.

### Shared models

> **Since: 0.7.0**

Two model generations of one module, such as a client's `view` and its `data`, often reach the same schemas. Each would
declare its own type for them, so a value of one could not stand in a field of the other. `--use-models <group>=<A.B>`
(option `UseModels`, a list of `GesSchemaUsedModels` with the `Namespace` and the `Roots` that the group marks; Swift
`useModels` with `namespace` and `roots`) lets a model generation use the types that the generation of that group declared
in the namespace `A.B` instead of declaring them again. The option is repeatable: a generation may use the models of
several others, and takes each part from the first of them, in the order given, that declares it. A generation that itself
uses another one's models therefore follows it (`--use-models view=View --use-models data=Data`, where the data generation
used the view models), so that a part reaches this generation through the namespace that declares it. The generation builds both [model layouts](#model-layout) with the same message suffix
and uses a part of the other one when that part has the same name and lookup and an equal layout:

- a schema type that is no root of this generation, compared with its fields, defaults, computed fields, nested types,
  protocols and conversion sources, and with which of its fields a projection renames;
- the protocol of an abstract schema and a [handle type](#handles), compared the same way;
- a tag set with the same name and tags;
- a [named type](#declarations) with the same name and an equal layout of its alternatives. *Since: 0.7.0.*

A part is used only when every part it names is used too: the types, handles, tag sets, lists, unions and handle maps of
its fields, the protocols it takes or declares, the sources it converts from and the root of a handle. What is not used
stays in this generation, so a projection that converts from a schema that the other generation does not reach is
declared again, and so is every root of this generation. Generated code names a used part qualified, `global::A.B.Name`
in C# and `A.B.Name` in Swift, together with its nested types, and declares no type, protocol, handle, tag set or named type for it;
with `--values` and `--documents` this generation still reads, converts and builds values of the used parts, through
their initializers, and writes them through their own `ToGesValue` and `ToStoredValue` (Swift `toGesValue()` and
`toStoredValue()`), so their computed fields keep the other generation's helpers. The other generation must therefore
declare `--values` whenever this one does. The header names the other namespace and the used parts in [scalar order](Semantics/Determinism.md#text-order)
(`Uses the models in 'A.B' for :Named, :Shape, @Map.`), or says `for none of its parts`, one line per used generation in
the order given; the [split](#split-output) manifest names `useModels` only when given.

An empty namespace, `--use-models <group>=`, uses the models of a generation without `--namespace`, whose types stand at
the top level of the module: Swift names them unqualified (`Name`), C# in the global namespace (`global::Name`), and the
header says `Uses the top-level models for …`. Within this generation's namespace no declaration of its own can hide a
used name, since one layout holds both and names each type once. Where this generation's namespace continues the other
one, the top level included, its next part must not be the name of a type, protocol, handle type or tag set of the other
generation, which stands beside it (`--namespace View.Data` beside the type `View`).

`--use-models` concerns model code and requires `--model`; wire code with the option, a group without model roots
and two used generations in one namespace fail with `generate.usage`, and a value without `=`
or without a group, or a group given twice, with `cli.usage`.
The namespace of this generation, also when both are empty, a namespace part as above, and with Swift a type of this
generation named like the first part of the other namespace fail with `generate.nameCollision`. Swift generations of one module need distinct first namespace parts,
or [`--extend-namespace`](#packed-records-and-models). Without the option the generated code is unchanged.

### Split output

> **Since: 0.5.0**

`-o` writes one file, and without it `generate` prints that file. `-d <dir>` (`--out-dir`) instead writes several files
into a directory that `generate` owns, which compiles on several cores and turns a schema change into a diff of the files
it touches. `--split schema`, the default, writes one file per declaration: a schema, message or message set with its
nested types (list items, closed tags, Flags and union alternatives), a [tag set](#declarations), for models a
[named union](#declarations) with the nested types of its alternatives, and for models the
protocol of an [abstract schema](#declarations) in a file of its own, while the protocol of another schema stands in that
schema's file. `--split file` writes one file per `.gess` source with every type it declares. A type always goes into the
file of its declaration, so a type that another source reaches is never duplicated. `-o` together with `-d`, and `--split`
without `-d`, fail with `generate.usage`.

> **Since: 0.7.0** — handle types

The type `<Name>Handle` of a [handle type](#handles), in wire code and in models alike, follows the same rule: `--split
schema` gives it a file of its own named `<Name>Handle` (`Wire.UnitHandle.swift`), and `--split file` puts it into the
file of the source that declares the handle type, not into the file of a field that names it.

A file is named after its declaration or after its source file without `.gess`, with the namespace in front:
`Wire.World_Bot.swift`, `Wire.world.swift`, `Game.Net.World_Bot.g.cs`. Swift requires distinct file names within a
module, and wire and model code of one target live in different namespaces, so the namespace keeps their files apart.
Two file names that differ only in ASCII case, which case-insensitive file systems cannot hold, fail with
`generate.nameCollision`, and so do two sources of the same file name in a file split. The shared part goes into a file
named `_` and the namespace (`_Wire.swift`), or `_Generated` without a namespace: the Swift namespace enums, the embedded
schema sources of `--values` and the conversions and helpers of models. A split file
declares its types in `extension Wire { … }` (C# `namespace Wire { … }`), and helpers that a single file keeps `private`
are internal there and keep their `__` prefix; their names depend only on the namespace, so adding a root or changing a
schema leaves the other files unchanged. A Swift shared file without content is omitted when there is no namespace to
declare, and so is a C# one. Each split file starts with a short header that refers to the manifest instead of naming
roots and hashes, so that it changes only with its own declarations; the single file of `-o` keeps its header.

The directory holds the manifest `.ges-generated.json`, canonical JSON with the members `manifest` (1), `code` (`wire` or
`model`), `language`, `split` (`schema` or `file`), `namespace`, `access`, `values` (also `true` with `documents`, whose
code includes the value conversions, so that equal code has an equal manifest), `documents` only when given, `checkedExclusivity`,
`extendNamespace` (the part that `--extend-namespace` names) only when given, `schemaSet`, `useSchemaSet` and `imports` only when given, `useModels` only when given (a list of objects with the `namespace` and the `roots` of each used generation), `roots` (each with `name`, `hash` and for wire code `bindingHash`, which a network leaves out), `parameters` (as in the
[generation layout](#generation-layout); empty for models) and `files`, the generated file names in [scalar order](Semantics/Determinism.md#text-order) without
the manifest. Without `--check`, `generate` writes every file whose bytes changed, keeps unchanged files with their time
stamps, removes the files that the previous manifest lists and that are no longer generated, and leaves every other file
alone with the warning `cli.unowned`; a missing or unreadable manifest owns nothing. It removes before it writes, so a
file renamed only in case on a file system that ignores case is written anew, and writes the manifest last, so a run that
fails before keeps the previous manifest and its files stay owned. With `--check` it compares the whole
directory and fails with `cli.outdated` for every changed, missing and surplus file. Names that begin with `.`, Unity's
`.meta` files and Godot's `.uid` files are neither reported nor removed, even when a manifest lists them, so editors and
engines may keep their files beside the code; SwiftPM, Unity and Godot ignore the hidden manifest. Every CLI writes
identical files and manifests.

### Model types

> **Since: 0.5.0**

`generate --model` writes model types: plain values that a program builds, keeps and compares, such as a client's view of
the world, and that never travel. They have no reading, writing, deltas, quantization or storage reuse, so a model schema
needs no ranges, steps or parameters, and every reached schema becomes one type, in name order.

| Schema | Swift | C# |
| --- | --- | --- |
| schema | `struct`, `Hashable`, `Sendable`, `Codable` | `sealed class` with value equality, `IEquatable<T>`, `==` |
| [packed schema](#packed-schemas) | a `struct` as below | a `struct` as below |
| `:Boolean` | `Bool` | `bool` |
| `:Number`, `:Quantity(unit)` | `Double` | `double` |
| `integer` | `Int` or `Int64` by its range, see [integer types](#integer-types) | `long` |
| `:Percentage` | `Double`, the ratio as in wire code | `double` |
| `:Text`, `:Tag` without a set | `String` | `string` |
| `:Bytes` | `[UInt8]` | `byte[]` |
| `:Tag(#a, #b)` | an enum `<Field>Tag` with `String` raw values, `CaseIterable` | an enum `<Field>Tag` |
| `:Name` of a [tag set](#declarations) | one enum `Name` beside the records, as above, for every field of the set | one enum `Name` beside the records |
| `:Flags(#a, #b)` | an `OptionSet` `<Field>Flags` over `UInt64`, one static member per member | a `[Flags]` enum `<Field>Flags` over `ulong`, one value per member |
| `:List(T)` | `[T]` | `List<T>` |
| `:Dice` | `[Int]`, the rolls | `List<int>` |
| `:Point`, `:Vector` | `GesPoint`, `GesVector` | `GesPoint`, `GesVector` |
| `:Box`, `:Poly`, `:Disc` | `GesBox`, `GesPoly`, `GesDisc` | `GesBox`, `GesPoly`, `GesDisc` |
| `:Instant`, `:DateTime`, `:Date`, `:Time`, `:YearWeek`, `:YearMonth`, `:Duration` | `GesInstant`, `GesDateTime`, `GesDate`, `GesTime`, `GesYearWeek`, `GesYearMonth`, `GesDuration` | the same |
| `:Name` | the model type `Name` | the model type `Name` |
| `:Map` | `GesDataMap` | `GesDataMap` |
| `@Name`, `@Name~` | `NameHandle` | `NameHandle` |
| `@Name(:P)`, `@Name(:P)~` | `NameHandle`, which holds a [projection](#handle-projections) | `NameHandle` |
| `:Map(@Name → T)` | `[NameHandle: T]` | `Dictionary<NameHandle, T>` |
| `:List` without an element type | `GesDataList` | `GesDataList` |
| `:Type …` | `GesTypeReference`, a required initializer argument | `GesTypeReference`; the parameterless constructor starts it at `:Type`, as it starts a handle at the zero handle |
| `:Handler …` | `GesMessageSignature` | `GesMessageSignature` |
| `:HandlerSet` | `GesHandlerSet` | `GesHandlerSet` |
| `type at f`, `value of f` | `GesDataValue`, any value | `GesDataValue` |
| union | an enum `<Field>Alternative` with one case and value per alternative | an abstract class `<Field>Alternative` with one sealed subclass per alternative, named after it, holding `Value` |
| `:Failure(#a, #b)` | its tag, an enum `<Field>FailureTag` | the same |
| `:Failure(#a, #b) with :Name` | `GesModelFailure<<Field>FailureTag, Name>` | `GesModelFailure<<Field>FailureTag, Name?>` |

Each alternative is named by its label, else by its type; a Quantity beside another Quantity is named after its unit, so
`:Quantity(dp) | :Quantity(em)` has the Swift cases `.displayPoint(Double)` and `.em(Double)`, the C# subclasses
`DisplayPoint` and `Em` and the TypeScript kinds `displayPoint` and `em`, each holding the number in its unit. Converting
a value selects the alternative of the value's unit, as [encoding](#record-values) does. *Since: 0.7.0 — names by unit.*
| `:Name` of a [named union](#declarations) | one enum `Name` beside the records, as above, for every field of it | one abstract class `Name` beside the records, as above |
| `optional`, `:Nothing` alternative | `Optional`; `nil` is absent or `nothing` | nullable; `null` is absent or `nothing` |

A union with a `:Nothing` alternative becomes a nullable value without it, and when one alternative remains, that
alternative's type. A list element type is named `<Field>Item`, so a closed Tag in a list is `<Field>ItemTag`. `:Range`,
`:Series` and `:Message` have no model type yet: `generate.unsupported`. *Since: 0.7.0* — the
[dependent field](#dependent-fields) types: a `:Text` or `:Tag` with an anchor is a text or tag and `covering` keeps a List; a model of them
reads documents that write bare names, checked against their anchors, and their property documentation writes the
constraints.

**Ordinals.** *Since: 0.7.0.* A closed Tag's enum, nested or of a tag set, and the `Member` enum of a
[model set](#model-message-sets) give each case its place in declared order, counted from 0. In C# it is the numeric value,
`(int)tag`. The Swift enums keep the text as raw value, so they have a property `ordinal` for it, a `UInt8` up to 256 cases
and a `UInt16` above, and hash by it instead of by the text. Swift's raw value, `Codable` form, GES values and documents
keep the text. A tag may be called `#ordinal`. The place changes when the schema's tags are reordered or one is inserted
before others, as its hash does: it suits keys and bits in memory, not data that is stored or sent. A Swift enum of at
most 64 cases adopts `GesTag`, so a program can hold a set of its tags as a
[`GesTagSet`](PublicApi.md#tag-sets), one 64-bit word; in C# the mask of a tag is `1UL << (int)tag`.

**Named unions.** *Since: 0.7.0.* A field, argument, List element or Map value that is a [named union](#declarations)
alone, `:Speed`, takes the one model type `Speed` that the generation declares beside the records, in name order after
them like a tag set, with its cases named as above, by label, else by type. The nested types of its alternatives, a closed
Tag, Flags or a union inside a List, stand inside that type and are named from its alternatives alone (`Speed.ModeTag`,
`Speed.ListItemAlternative`). Its conversions to and from values, its wire conversions and the lenient read are those of
the union written in place, emitted once per union. A named union flattened into a bigger union keeps the per-field type
`<Field>Alternative`, and a `:Nothing` alternative makes the field nullable: with one alternative left, its type, else
the union's type. Wire code is unchanged, holding the alternatives in each record; with `--models` it converts to the
union's model type. A generated name of the union, its cases or nested types that collides is `generate.nameCollision`.
A schema set without named unions generates the code it did before.

**Failures.** *Since: Unreleased.* A [failure](#failures) is an alternative like every other, called `Failure`: Swift
`.failure(.gone)` and `.failure(GesModelFailure(.blocked, details: Obstacle(cell: 3)))`, C# `new
Order.TargetAlternative.Failure(Order.TargetFailureTag.Gone)` and `new Order.PathAlternative.Failure(Order.PathFailureTag.Blocked, new
Obstacle(3))`. Its tag is an enum named like that of a tag field, `<Field>FailureTag`, or a text for the open form, and
[`GesModelFailure`](PublicApi.md#failures-in-models) holds a tag and optional details, which two of them compare. Beside
`:Nothing` alone the field is the nullable tag or `GesModelFailure`, whose missing value is a plain `nothing`, and the enum is
`<Field>Tag`. Wire code selects the alternative `Failure` and holds the tag as `targetFailure`, or for a type with details a record
`<Field>FailureReason` with `tag` and the optional `details` as `pathFailure`.

**Projections.** *Since: 0.7.0.* A [projection](#projections) is a model type like a schema with its taken fields. It
also converts from every schema it narrows that the generation declares: Swift `init(_ source: Composition)`, C# `static
UnitDisplay From(Composition source)`, one per source, in the order of narrowing, nearest first. The conversion reads each
taken field along its path and leaves a field absent when an optional Record on the path is absent; it never fails, since
the model types already hold valid values. The result is a copy that shares no mutable value with its source. A source
the generation does not declare gets no conversion.

**Handles.** *Since: 0.7.0.* Every handle type a generation reaches becomes one value type `<Name>Handle`, in
models and wire code alike. A handle field reaches only its handle type and, for a type with a root and a part, its root's
handle type, whose `<Name>Handle` it holds; it never reaches the state schema, which a handle names in its documentation
only. The state is a model type of a generation only when a root reaches it otherwise or is itself a model root, as in
the [generation layout](#generation-layout). Conversely, a model root that is the state schema of a handle type with a
Text id and no root reaches that handle type, so its `<Name>Handle` exists for [stores](#model-stores).
Wire code generated with
`--models` declares none and names the models' `<Name>Handle`, as it does their packed types, so the model generation
must reach the same handle types:

| Handle type | Swift | C# |
| --- | --- | --- |
| `@Drone`, revision | `struct DroneHandle { let id: Int; let version: Int? }` | `readonly struct DroneHandle { long Id; long? Version }` |
| `@Target`, no version | `struct TargetHandle { let id: Int }` | `readonly struct TargetHandle { long Id }` |
| `@Unit`, content hash | `struct UnitHandle { let id: String; let version: GesHash32? }` | `readonly struct UnitHandle { string Id; GesHash32? Version }` |
| `@Repository`, SHA-1 | `struct RepositoryHandle { let id: String; let version: GesHash20? }` | `readonly struct RepositoryHandle { string Id; GesHash20? Version }` |
| `@UnitFile`, attached | `struct UnitFileHandle { let root: RepositoryHandle; let part: String; var version: GesHash20? }` | `readonly struct UnitFileHandle { RepositoryHandle Root; string Part; GesHash20? Version }` |
| `@Enemy`, attached to `@Drone` without a part | `struct EnemyHandle { let id: Int; let version: Int? }` | `readonly struct EnemyHandle { long Id; long? Version }` |
| `@DroneLog`, keyed by `@Drone`, revision | `struct DroneLogHandle { let root: DroneHandle; let part: Int; let version: Int? }` | `readonly struct DroneLogHandle { DroneHandle Root; long Part; long? Version }` |
| `@WorkflowList` of an [id of several values](#ids-of-several-values), revision | `struct WorkflowListHandle { let idText: String; var id: [String]; let version: Int? }` | `readonly struct WorkflowListHandle { string IdText; IReadOnlyList<string> Id; long? Version }` |

A type without a version has no `version` property, and an attached type's `version` reads its root's. A keyed
type's `root` carries the root's id without a version and `version` is its own; its constructor takes the root, the
part and the version. A part-less type holds its root's id, and an attached one its root's version, itself and reaches
no `<Name>Handle` of its root. A stateless type generates its `<Name>Handle` like any other. Swift types are
`Hashable`, `Comparable`, `Sendable` and `Codable`; C# types implement `IEquatable<T>`, `IComparable<T>`, `==` and `!=`.
Equality, hashing and order use the identity only, as in [scripts](Language.md#handles), so two handles of one object
with different versions are equal. A constructor checks the id or part against its range or `max` and throws, as does
converting a runtime `GesHandle` of another type or form (C# `FromHandle`, Swift `init(_:)`): C# throws
`ArgumentOutOfRangeException`, `ArgumentNullException` for a null Text id and `ArgumentException` for another handle,
Swift `GesApiError.invalidArgument`. A Swift handle has no initializer without an id and so no default value. An
`@Name~` field reads a handle with its version and writing one without a version is `wire.missingVersion`; an `@Name`
field reads one without a version and drops a version when writing. Wire records store a handle in the storage of its
id type, a Text id as UTF-8, and a hash version inline, so reading one reuses storage as for any other field. `Codable`
writes the canonical [handle text form](Language.md#handles), the text of C# `ToString`. With `--values`, a handle
field converts to and from the Runtime's `GesHandle`; its resolver is registered by the [host](HostRuntime.md#handles).
A generated name that collides with a type or tag set of the file is `generate.nameCollision`.

<a id="handle-projections"></a>**Projections of handles.** *Since: 0.7.0.* The `<Name>Handle` of a type with
[projections](#projections) in the generation holds the projection it reads its state through, like the Runtime's
`GesHandle`: `projection` (C# `Projection`), the projection's name without the leading `:`, empty for the full view.
`withProjection(_:)` (C# `WithProjection`) returns the handle with another projection and throws for a name the type
declares no projection of (Swift `GesApiError.invalidArgument`, C# `ArgumentException`, `ArgumentNullException` for
null). Equality, hashing and order ignore the projection, as they ignore the version. Converting keeps it in both
directions: a runtime `GesHandle` with a projection the type declares converts to a handle with that projection, one with
another projection is another form and fails, `toHandle()` (C# `ToHandle`) returns a `GesHandle` with the projection, and
`withoutVersion()` keeps it. The handle text form, and with it `Codable`, documents and wire records, carry no projection,
as for `GesHandle`; a handle read from them has the full view. A type without projections has no projection member.

A `:Map` and a `:List` without an element type hold free data as the Runtime's GES values, so a model carries data whose
shape its schema leaves open. *Since: 0.7.0.* Reading a value or document takes a Map, or a List, whose entries
are data: nested Maps and Lists, scalars, Points, Vectors, Records and, *Since: Unreleased*, the geometry library's Box, Poly
and Disc values, but no other external value, which belongs to its host;
any other value is `wire.typeMismatch` at the field's path. Equality and hashing compare the values as GES equality does.
`GesDataMap` and `GesDataList` are immutable Runtime types that reject an external value when they are created
([PublicApi](PublicApi.md#free-data)), so a Swift model or union that holds free data is `Sendable` like every other
model. `Codable` writes free data as the value object of the [V1 value JSON](MessageFormat.md). An empty default is
`GesDataMap.Empty` or `GesDataList.Empty` (Swift `.empty`); in C# both are the `default` of their struct, so a
constructor takes them as an optional parameter `= default`. Each property is documented with its declaration, so its unit and documented range stay visible.

A [packed schema](#packed-schemas) is a value type over one unsigned word of its width (C# `byte`, `ushort`, `uint` or
`ulong`, Swift `UInt8` to `UInt64`), whose size is the word's: a Swift struct's `MemoryLayout.stride` equals the word's
bytes. Its fields are computed properties over their bits, which follow the [bit layout](#packed-schemas), so the word is
the record's wire encoding; a nested packed schema is its own type in its bits. Setting a field, in the property or the
memberwise initializer, checks the value against the field's range and tags and fails with Swift `precondition` or C#
`ArgumentOutOfRangeException`; a stepped number is stored as its nearest step. A field with a [default](#defaults) has it as its default
argument.

- **Swift**: `struct Name: Hashable, Sendable, Codable` with the one stored property `rawValue`, `static let bits`, a
  memberwise `init`, `init(uncheckedRawValue:)` for words known to be valid, `init?(rawValue:)` and `static func
  isValid(_:)`, which reject a word with bits above the fields, an index beyond a field's range that does not use all of
  its bits, or one beyond a Tag's tags. `Codable` writes the fields by name, not the word.
- **C#**: `struct Name : IEquatable<Name>` with `Bits`, `RawValue`, a constructor with every field, `FromRawUnchecked(raw)`,
  `FromRaw(raw)`, which returns `null` for an invalid word, `IsValid(raw)`, a property per field and `With<Field>(value)`,
  which returns a copy with that field changed. `default(Name)` is the word 0, not the fields' defaults.

- **Swift** stores `var` properties in declared order and has a memberwise `init` whose absent values default to `nil` and
  lists to `[]`. A field with a literal [default](#defaults) has it as its default argument; one with a sibling default takes
  an optional argument that defaults to `nil` and resolves `nil` to the sibling's property, since Swift cannot default one
  argument to another. A record default is a call of the memberwise `init` with the fields it names, as in
  `electricity: Unit_Consumer = Unit_Consumer(efficiency: 0.9)`, units and percentages resolved to the stored values at
  generation. A schema with a `key` is `Identifiable`; the key is `id`, or a computed `id` returns it. `Codable` is part
  of the standard library, so models still import no Foundation; `GesPoint` and `GesVector` are `Codable` with `x`, `y`,
  `z`. With `--values`, one internal helper enum named after the header holds the value conversions.
- **C#** has settable properties in declared order, a constructor with every field and a parameterless one that leaves every
  field at its default or zero value (empty text and lists, new records, the first alternative with its zero value). A
  sibling default takes a nullable parameter that resolves `null` to the sibling's property. A record default is a call of
  the constructor with the fields it names as named arguments, as in `new Unit_Consumer(efficiency: 0.9)`, so that the
  constructor resolves sibling defaults; every other parameter without a C# default, that is every field before the last
  field without a schema default, gets the field's own literal default, or `null` for a sibling default or an absent field. As a parameter a record default
  is no constant, so it takes `= null` and resolves `null` to that call. The parameterless constructor creates records,
  lists and union alternatives, and the other one assigns every field, so no property initializer creates an object that
  a constructor replaces. Reading a value or document that leaves out a field with a record default takes a GES value
  built once per field, not a new model encoded on every read. C# optional parameters end
  the list, so a default becomes one, `= value` or `= null`, only for the fields after the last field without a default. It uses C# 9 with
  neither `record`, `init` accessors nor Reflection, so Unity and IL2CPP need no shim. Classes keep a copy from sharing a
  list with its original; value equality compares lists element by element, and 0 and -0 hash alike. A file holds one
  internal helper class named after its header; with `--values` it also holds the value conversions.
- Every model type carries `SchemaHash` (Swift `static let schemaHash`), the [schema hash](#schema-hash) of its schema,
  which a wire record of the same schema carries too, so a test notices generated code that a schema change left stale.
  A field that would take its name fails with `generate.nameCollision`.
- Every [let](#declarations) of a schema is a static member of its model and wire types, in base units with a Percentage
  as its ratio: C# `public const long` for an integer and `public const double` otherwise, named in PascalCase; Swift
  `static let` of type `Double` for a fractional let, `Int64` for an integer in wire records and, for an integer in models,
  the [integer type](#integer-types) of its value. A member that would take the name
  of a generated member or another member fails with `generate.nameCollision`. *Since: 0.5.0.*
- **Composition.** A schema that types take unchanged with `with`, without `all optional` or `without`, becomes a
  protocol (Swift) or interface (C#) with read-only properties, and every model type that takes it adopts it; a plain
  schema that is taken also adopts its own. An abstract schema is generated only as this protocol. Swift names it after
  an abstract schema, since no type takes the name, and `<Name>Fields` for a plain schema beside its struct; C# names it
  `I<Name>`. It refines the protocols of the schemas it takes unchanged and requires its other fields whose type is shared
  by name: every type except a union, Flags and a closed Tag written in place, which generated code declares per field; a
  [tag set](#declarations) shares its type. `all optional` and `without` change the fields' shape, so such a taking adopts
  nothing. A protocol named like a type or tag set of the file is `generate.nameCollision`. Wire records adopt no
  protocol: their fields are storage that a read reuses, with presence flags and UTF-8 text, so a shared read-only
  property would need an allocating view; a program reads shared fields on models. *Since: 0.5.0.*
- **Computed fields.** A [computed field](#computed-fields) is a read-only property of models and wire records alike,
  derived on each read: `Double` (C# `double`) for a number or percentage ratio, the [integer type](#integer-types) of its
  proven range for an [`integer`](#computed-integers) field (*Since: 0.7.0*), an optional one when it is `optional`,
  and `Bool` for a Boolean; a required number that gives nothing reads as NaN, which an `integer` never does. A spatial field is the runtime's `GesVector`,
  `GesPoint`, `GesBox`, `GesDisc` or `GesPoly`, optional when the field is; a required one that gives nothing reads with NaN
  components, NaN corners, a NaN centre and radius, or a polygon without points. Spatial fields and the numbers that read
  their parts keep the dynamic form, whose `GesComputed` helpers, such as `Vector`, `MovePoint`, `Scale`, `Length`,
  `BoxAround` or `Radius`, repeat the virtual machine on the runtime's types, nothing being `nil`; the checked-in code of
  `conformance/fixtures/SchemaGeneration/spatial.gess` pins them. Binding knows each operand's kind, unit,
  optionality and declared range, so a field is one expression in the language's own operators, such as
  `var power: Double { duration <= 0.0 ? 0.0 : energy / duration }`, with every unit and percentage decision made when the
  code is generated. It gives the virtual machine's bits because binary64 `+ - * /` round correctly and the evaluation order
  is kept. Generated C# never adds a product in the same expression: a product that an addition or subtraction takes,
  including the change of `number + percentage`, comes from the helper `Product`, because a C++ compiler such as the one
  behind IL2CPP may contract `a * b + c` into a fused operation with one rounding, as the [quantization](#why-this-is-exact)
  formulas avoid too; Swift contracts nothing without an explicit option. NaN stands for nothing, an optional field reads as NaN where it is absent (or directly where `has value` proves
  it present), and a Boolean that may be nothing is an optional Bool only where `not`, `=`, `has value` or `default` tells
  nothing from false. The few rules plain code lacks are helpers of one type `GesComputed` per generation (with the
  generation's suffix without a namespace): no negative zero, where binding cannot exclude one; the equality of GES numbers
  (whole numbers exactly, others within two ULPs); `min`, `max` and `clamp`, which give nothing for nothing; three-valued
  `and`, `or` and comparisons; and the conversions to optional fields and ratios. Each sum is a private method with a loop, and
  so is each count, `:any` and `:all` with a condition (*Since: 0.7.0*), one method for both forms, which is left as soon
  as the result is known.
  Functions and powers (*Since: 0.5.0*) call the same platform functions as the virtual machine: a square root is
  `Math.Sqrt` or `.squareRoot()` (through the helper `SquareRoot` only where the operand may be `-infinity`), rounding is
  `Math.Floor`, `Math.Round` or `.rounded(...)`, and the other functions are helpers such as `Sine`, `Power`, `Arctangent`
  (`atan2`, 0 for `(0, 0)`), `Hypotenuse` or `Radians` over `System.Math` and the C math library. Swift reaches the C
  library only through these helpers, so that no member of a record such as a field `exp` hides it, and a Swift file of a
  generation whose computed fields use a function or power imports `Darwin`, `Glibc`, `Musl` or `ucrt`, whichever the
  platform has; the helpers and the import are absent from a generation without them. A rounding of an operand whose
  declared range reaches beyond Int64 keeps the dynamic form, since the virtual machine saturates it.
  The virtual machine adds and multiplies whole numbers as exact Int64 values; where the declared ranges cannot exclude such
  a result beyond 2^53 meeting another operand, as for an `integer` field without a range, or where a computed `integer` itself may lie beyond ±(2^53−1), the field keeps the dynamic
  form: a property over an internal method `__<field>()` that returns the exact GES value through the helpers that repeat
  the virtual machine. The bits hold for the values a record can hold on the wire; a value outside its declared range, which
  no encoding carries, may differ in the last bit of a chain of whole numbers beyond 2^53 or in the sign of a zero, and a
  computed `integer` then stays within the bounds of its type. The
  checked-in code of `conformance/fixtures/SchemaGeneration/computed.gess` pins both forms. A computed field is no initializer
  parameter, is not stored, encoded or part of equality and `Codable`, and its name must not collide with a generated
  member, such as the presence flag `hasMain` of a field `main`. With `--values` a model's value carries it as decoding a
  record's bytes does, and reading ignores it.
  *Since: 0.5.0.*
- A model is a plain value: an optional field that defaults to a sibling holds what it is given, and reading a value that
  gives `nothing` for it keeps it absent, though its initializer resolves `nil` to the sibling. Swift's synthesized
  `Codable` stores every property and applies no default; defaults belong to GES values and documents.
- Model and wire types of one schema are separate types in separate files. Without `--models`, no conversion between both
  forms is generated, since a client's model rarely has the shape of its wire roots, and a program converts in its own
  code; wire code generated with `--models` converts directly, as [packed records and
  models](#packed-records-and-models) describes.

With `--values`, every model type also converts to and from the plain value that the [value path](#record-values) uses
for a record of its schema, so that wire records and models meet there, also where no direct conversion is generated:

- Swift `func toGesValue() -> GesValue` and `init(gesValue: GesValue) throws(GesWireError)`; C# `GesValue ToGesValue()`
  and `static T FromGesValue(GesValue value)`, which throws `GesWireException`.
- The value is the Record that `GesSchemaValues` decodes from the record's bytes: a Record of the schema's name with every
  field in declared order, nested records as Records, Lists, numbers with their units and integral values as integers,
  Percentages, Tags for closed and open tags, Flags as the Map of their set members, Points and Vectors with their unit,
  Boxes, Polys and Discs as the library's external values with their unit, a union as its alternative's value and an absent
  optional or `:Nothing` alternative as `nothing`. *Since: 0.7.0 —* A model of a schema leaves out an absent optional
  field instead, at every depth, as the host keeps a [state](HostRuntime.md#model-answers); a union's `:Nothing`
  alternative and a computed field that gives `nothing` stay. Wire records keep the entry `nothing`, as decoding gives it,
  and reading takes either form.
- *Since: 0.7.0 —* A model gives that Record as a [lazy Record](#lazy-model-values) over a snapshot of its fields.
- Reading takes a Record of the schema's name, whose other fields are ignored, or a Map whose keys are all fields of it,
  and converts strictly: a number needs the field's unit, an integer an integral value, a Tag field also takes a Text, a closed tag one of its
  tags, Flags a Map of members with Boolean values, a List and its elements convert element by element. It fails with the codes of the
  [value path](#value-path), and a field it leaves out takes its [default](#defaults): a required field without a key or default is `wire.missingField`, `nothing` where a value is required
  is `wire.nothingValue`, a value of another type is `wire.typeMismatch`, and a value outside the range of a
  [packed](#packed-records-and-models) model's field, which its word cannot hold, is `wire.outOfRange`, each at the
  field's path; a value that is no
  such Record or Map fails at the empty path. A nested record reports the
  path of its own field and a list element its list's path with `[]`, as the value path names them, such as
  `entries[].level`; a union that holds none of its alternatives reports itself.
- So a wire record reads a model with `read(gesValue:)` (C# `ReadGesValue`), failing as a write would for a value out of
  range or a text too long, and a model reads a wire record's `toGesValue()` back. A model whose fields have no wire meaning, such
  as an unbounded text, still has a value; only the wire side checks constraints.
- *Since: 0.7.0 —* Swift `func toStoredValue() -> GesValue` and C# `GesValue ToStoredValue()` give the same Record
  with only the stored fields at every depth: a record with [computed fields](#computed-fields) leaves them out, in its
  nested records too. That is the value a store resolver, a `Commit` or a store's `Put` takes
  ([handles](HostRuntime.md#handles)); `toGesValue()` carries the computed fields and fails there.
- *Since: 0.7.0 —* A model type of a schema (not of a message) adopts C# `IGesModel` (Swift `GesModel`) and names
  its schema with `SchemaName` (Swift `static let schemaName`) beside `SchemaHash`, so a resolver may answer the model
  itself ([model answers](HostRuntime.md#model-answers)) and [generic code](#generic-code-over-models) may read it back.

A generated name that collides, such as a field named `id` beside a key named otherwise, fails with
`generate.nameCollision`, as in wire code. With `--values`, that includes `toGesValue`, `toStoredValue` and `schemaName` (C# `ToGesValue`, `ToStoredValue`,
`FromGesValue`, `SchemaName` and `ModelReader`). Swift
models are `Hashable`, so they reserve `hashValue` and `hash`, as C# models reserve the members every object inherits:
a stored `hashValue` would otherwise satisfy the deprecated requirement in place of the synthesized hash.

#### Integer types

> **Since: 0.7.0**

A Swift model holds an `integer` Number or Quantity in an `Int` where both bounds of its range are literals
within Int32, `-2^31` to `2^31 - 1` inclusive, and in an `Int64` where a bound is missing, names a parameter or lies
beyond Int32, so that it holds every value of its range on a 32-bit platform such as wasm32 too. The rule holds wherever
such a value appears in a model: a field, a List element, a Map value, a message argument, a message set parameter and a
[packed](#packed-records-and-models) field; a model's integer [let](#declarations) takes the type of its value by the same
rule, and a computed [`integer`](#computed-integers) field that of its proven range: `passed: :Number integer computed by
checks[:count check where check.done]` of a List with `max 4` is an `Int`. `:Number integer between -2147483648 and 2147483647` is an `Int`; `between 0 and 2147483648`, `between
-2147483649 and 0` and a field without a range are an `Int64`. Wire records, handle ids and parts, revisions and party
values hold every integer, computed ones included, in an `Int64`, and C# holds every integer in a `long`; TypeScript chooses between `number` and
`bigint` by the same kind of rule with the bound ±(2^53−1) ([TypeScript](#typescript)). Counts, indices and Dice rolls
are no such values and stay `Int`.

### Model message sets

> **Since: 0.7.0**

A message set with the role `model(group)` generates its value part for programs that build, keep and compare messages,
such as a server that hands a script's command on: a model type named after the set, and a model type for every message
it reaches, which every model set of the generation shares. Neither reads nor writes bytes.

- **A model message** is a value type like a [model schema](#model-types) (Swift `struct`, `Hashable`, `Sendable`,
  `Codable`; C# `sealed class` with value equality), whose properties are its arguments in declared order, with their
  model types, and a `Bool` per tag. Its initializer gives each argument with a [default](#argument-defaults) that
  default and each optional argument absence. An unlabeled argument is named after its type, as a field.
- **A model set** holds its [parameters](#set-parameters) as properties and the carried message as `message` (C#
  `Message`), of its nested type `Case`: Swift an enum with one case per member that holds the member's model, C# an
  abstract class with one sealed subclass per member holding `Value`, as the [message cases](#message-cases) of wire code.
  `Member` lists the members in declared order. Swift builds a set as `DroneCommands(ids: [DroneId(id: 3)],
  .moveTo(MoveTo(target: point)))`, C# as `new DroneCommands(new DroneCommands.Case.MoveTo(new MoveTo(point)), ids)`,
  whose parameters follow the case so that their defaults may end the list.
- **Messages.** A model set converts to and from the GES message of its [values](#set-parameters): Swift `toMessage()`,
  `init(message:)` and `init(lenientMessage:)`, C# `ToMessage()`, `FromMessage(message)` and
  `FromMessageLenient(message)`, which complete the message with the [lenient read](#lenient-read) first. Reading fails
  with the codes and paths of the [value path](#value-path): a message that is no member of a set without parameters, or no
  envelope of a set with parameters, is `wire.typeMismatch` at the empty path, and errors inside an envelope's message
  follow the [paths](#set-parameters) of set parameters. A model message converts alike. The conversions embed the schema
  sources as [`--values`](#model-types) does and are always generated for model sets.
- **Converters.** For every other model set of the generation that shares at least one member, a set's `Case` gets a
  failable conversion from that set's case: Swift `init?(_ other: DroneCommands.Case)` on `PropulsionCommands.Case`, C#
  `static PropulsionCommands.Case? From(DroneCommands.Case other)`. It gives the same message when this set has it as a
  member and else `nil`; parameters belong to the sets, not to their cases, so converting a case drops them.
- A model set is no field type and reaches its members only, never schemas through another model root; the schemas the
  messages hold become model types as for a model schema. A model message takes the [message suffix](#message-type-names)
  (`ShieldMessage` beside a schema `:Shield`), which the case of its member does not (Swift `.shield(ShieldMessage)`, C#
  `Case.Shield` holding a `ShieldMessage`). A generated name that the model types of the generation take twice, such as a
  message `Move` beside a schema `:Move` without a suffix, is `generate.nameCollision`; its message suggests
  `--message-suffix` where a message is involved, or putting the roots that reach them into different model groups,
  generated into different namespaces. The [model layout](#model-layout) lists both under their declared names.

### Generic code over models

> **Since: 0.7.0**

A library can read, build and dispatch the models of any generation without naming their members, through the Runtime's
[model protocols](PublicApi.md#handle-api).

- **Message models.** A type that is the model of exactly one GES message adopts Swift `GesMessageModel` (C#
  `IGesMessageModel`): every model message, and every model set with parameters, whose message is the envelope named after
  the set. A set without parameters is the message it carries and adopts nothing. No option is needed.
- **The name.** Swift `static let messageName`, C# `const string MessageName` hold the declared name of the message or set,
  the name of the message that `toMessage()` gives. The [message suffix](#message-type-names), the namespace and the types
  around the model do not change it: `ShieldMessage` of a message `Shield` has the name `Shield`.
- **Schema models** with values adopt `GesModel` (C# `IGesModel`). Both values a model gives, `toGesValue()` and
  `toStoredValue()`, read back to an equal model, since a model stores no computed field.
- **Reading.** Swift reads through the protocols' `init(message:)` and `init(gesValue:)`. A C# interface cannot require a
  constructor or static method in C# 9, so every such model declares one shared reader, `public static readonly
  GesMessageModelReader<T> ModelReader` or `GesModelReader<T> ModelReader`, which generic code takes as an argument and
  whose `Read` is the model's `FromMessage` or `FromGesValue`.
- **Equality** is no part of the protocols. Every generated model is `Hashable` (C# `IEquatable<T>`), so generic code that
  compares models asks for both, such as `GesModel & Equatable` (C# `where T : IGesModel, IEquatable<T>`).
- In a model message or a set with parameters, a name generated as `messageName` (C# `MessageName` or `ModelReader`) is
  `generate.nameCollision`.

TypeScript models adopt nothing: a client dispatches a set by its `member`.

### Models of open schemas

> **Since: Unreleased**

A C# or Swift model of an [`open` schema](#added-fields) has one more member after its fields, C# `GesDataMap AddedFields { get; set; }`,
Swift `var addedFields: GesDataMap`, with what the value holds beyond the schema. It is empty by default, so constructing a model needs
no further argument; the constructor takes it last. It is part of equality, hashing and `Codable`, which writes it only when it is not empty. A
schema that is not `open` has no such member, and its code does not change. A field that takes the member's name, such as
`addedFields`, is `generate.nameCollision` in an open schema.

- **Reading** a value keeps every field that the schema does not declare, from a Map and from a Record, wherever the record stands: in a
  List, a union, a handle Map, a projection or a message. A computed field is known and never kept, and one that holds `nothing` counts as
  absent. The values are [free data](PublicApi.md#free-data); any other is `wire.typeMismatch` at its path. A Map without a type name in
  a union is read as the first alternative that knows all its fields, and only without one as the open alternative.
- **Writing** (`ToGesValue`, `ToStoredValue`, `ToMessage` and their Swift forms) puts the added fields after the
  declared ones. A name that the schema declares, also as a computed field, is a mistake of the program: C#
  `InvalidOperationException`, in Swift a precondition failure; Swift's `Codable` throws a `DecodingError`. Reading never gives one. A
  record with added fields gives an ordinary Record, one without them its [lazy](#lazy-model-values) one as ever.
- **Wire records** take a model without added fields as ever. With one, C# `CopyFrom(model)` and Swift `read(model:)` fail with
  `wire.typeMismatch` at its path, since it has [no encoding](#added-fields). Swift's `read(model:)` is therefore `throws(GesWireError)` where
  the model reaches an open schema, and only there.

**Another set.** The embedded sources know the contract only. So where a model root or a store's state reaches an open schema,
these members take an optional schema set last, which replaces the embedded sources; other roots and stores have no such parameter:

| | C# | Swift |
| --- | --- | --- |
| read a document | `FromDocument(string text, GesSchemaSet? schemas = null)`, also of the `Document` type | `init(document:schemas:) throws(GesDocumentError)` |
| write a document | `ToDocument(GesDocumentFormat? format = null, GesSchemaSet? schemas = null)` | `document(format:schemas:) throws` |
| read a store | `Read(roots, files, ..., GesSchemaSet? schemas = null)` | `read(roots:files:...schemas:)` |
| create a store | `Create(entries, GesSchemaSet? schemas = null)` | `init(entries:schemas:)` |

```swift
let schemas = try GesSchemaSet(extending: contract, sources: contentSchemas)
let store = try CompositionStore.read(roots: roots, files: files, schemas: schemas)
let kit = store["tug"]?.value.components.addedFields.get("repairKit")   // :Record("RepairKit", [charges: 3])
builder.withHandleResolver(store, for: store.store.type)
```

- The set is usually [built on](#building-on-a-set) one of the same contract. It must declare the root with the same schema hash, and a store's
  handle type with the same [link hash](#canonical-form); a set that lacks or changes it is a usage error that names the type, C# `ArgumentException`,
  Swift `GesApiError.invalidArgument` and, where a document is read, `GesDocumentError` with `document.schemaMismatch`.
- What the set adds is checked and kept as a store keeps it: a nested value becomes a Record of its schema with defaults and computed fields,
  a Box, Poly or Disc the geometry library's value. A script may receive such a value as it is.
- A field that the set, or without one the embedded sources, does not know is `document.unknownField` in a document or store, and
  writing or creating with one fails (C# `ArgumentException`, Swift `GesApiError.invalidArgument`), at any depth. So no direction loses a
  field silently. When the embedded sources hold `extend schema` blocks, their fields need no given set.
- A generated store's untyped store has the set's handle type, and so has to be the type the store or another resolver is registered for: a host with the
  contract's own handle type refuses a state with added fields ([model answers](HostRuntime.md#model-answers)).

A [TypeScript](#typescript) model has no such member and no such parameter. It leaves out what it does not know, as in every schema.

### Lazy model values

> **Since: 0.7.0**

The [value](#model-types) that a model type of a schema gives (Swift `toGesValue()`, C# `ToGesValue()`) is a
[lazy Record](PublicApi.md#lazy-records). Inside it, and in each argument or parameter of a model message or set, every
record of a lazy schema (one with a source, below) that a field holds directly, as an optional value or as the element of
a List at any depth is a lazy Record of its own over a snapshot of that record, built as its own value is built; a List
of such records is an ordinary List of lazy Records. Records inside Maps, unions and handle Maps stay eager. A lazy Record
is equal to, hashes, prints, converts to JSON and to a Map like the eager Record of the same fields, and scripts read the
same values from it, so a resolver that answers a model ([model answers](HostRuntime.md#model-answers)) gives the host a
state whose fields are converted only when a script reads them: reading `latest.range` converts one field of the nested
record, `[:count]` of a List of records converts no element and `contacts[0].range` one field of one element. A nested
lazy Record is charged to the host of the Record that holds it ([lazy Records](HostRuntime.md#lazy-records)): a whole
use of it (`as :Text`, equality, `[:keys]`, storing it) costs one step per declared field of that record, once; field
reads, `[:count]`, `type of` and `has value` cost nothing. `toStoredValue()` (C# `ToStoredValue()`) and every other value
stay eager.

- **Source.** Per model type of a schema the values code declares one source type (`<Schema>__Source`, C# a private
  sealed class, Swift a final class) with one shape for all its records; a schema that another generation declares has one
  only where an argument or parameter holds it and it has no computed fields. Taking the value or creating the message
  takes a snapshot: C# copies the mutable model's fields, Swift holds a copy of the struct, so changing the model afterwards
  changes neither the value nor a record read back from it; a resolver's model answer is taken when the host takes the
  answer. Booleans, Numbers and closed Tags convert on each read from the snapshot's native value (`Plain`); Text, Bytes,
  Dice, open Tags, Points and Vectors convert once with the snapshot and are read as held (`Plain`); handles are `Handle`
  and every other value, including nested records, Lists, Maps, unions and geometry, converts once with the snapshot as
  `Nested`, a nested record of a lazy schema into its lazy Record, which takes a snapshot of its own at the same time.
  Generated sources use no `Cached` field, so reading a field allocates nothing. A record with
  [added fields](#models-of-open-schemas) gives the eager Record instead (*Since: Unreleased*).
- **Computed fields** are evaluated once with the snapshot and held after the stored fields, a Box, Poly or Disc as
  `Nested` and every other result as `Plain`. A lazy Record cannot hold a Nothing entry, so a record of which a computed
  field, or a field that its value keeps as `nothing` (a union's `:Nothing` alternative of a required field), gives
  `nothing` gives the eager Record instead, as a value, as a nested record and as a message argument.
- **Reading back.** `init(gesValue:)`, `init(message:)`, `FromGesValue`, `FromMessage` and every read of the record's
  value in the same file take a lazy Record of their own source without reading a map: Swift returns the held copy, C#
  builds a new model of the snapshot's fields. Every other Record of the schema, eager or lazy, reads as before.
- **Prepared messages.** Each model message and set envelope holds its signature (C# `static readonly
  GesMessageSignature`, Swift `static let`) and its tags as checked `GesMessageTags`, so building a message checks no
  name, label or tag. Each case of a closed Tag converts to one Tag value checked once per enum; a C# value outside its
  enum converts to Nothing, so a required field holding one is absent in the value or message.

### Model documents

> **Since: 0.5.0**

`--documents` (option `Documents`) lets generated models read and write GES document text, so a host that loads and saves
data files repeats no parsing, header check, schema check, error mapping or printing. It includes `--values`, concerns only
model code and does no file I/O: text goes in and a model comes out, or a model goes in and text comes out.

- **Per model root:** Swift `init(document text: String) throws(GesDocumentError)`, C# `static T FromDocument(string text)`.
  It requires the header `:Schema(:Name)` of the root; a missing or other header is `document.schemaMismatch` at line 1,
  column 1, with a message naming both. It checks the document against the schema sources the code embeds, as
  [document checking](#document-checking) does, and converts its entries as `init(gesValue:)` does, so fields it leaves out take
  their [defaults](#defaults). A Box written as the Map of its corners, a Poly as the List of its points and a Disc as the
  Map of its centre and radius become the geometry library's values first.
- *Since: 0.7.0 —* **Writing, per model root:** Swift `func document(format: GesDocumentFormat = .init()) throws -> String`,
  C# `string ToDocument(GesDocumentFormat? format = null)`, the counterpart of reading: the header `:Schema(:Name)` that
  reading requires, then the model's stored fields as `toStoredValue()` (C# `ToStoredValue`) gives them, in declared order
  and in the [recommended layout](Documents.md#recommended-layout) of a checked document: nested records as Maps, values
  that the schema reads by name bare, a Box as the Map of its corners, a Poly as the List of its points and a Disc as the
  Map of its centre and radius. Reading the text gives an equal model. The Runtime's `GesSchemaDocument.Print` (Swift
  `GesSchemaDocument.text(_:schemas:format:)`) does the printing. It leaves out [computed fields](#computed-fields),
  which a document never writes, of the Record and of every nested record whose schema it knows, as a decoded value or
  an internal store's state holds them, and rejects a Record that holds a key its schema declares neither a stored nor
  a computed field for (C# `ArgumentException`, Swift `GesApiError.invalidArgument`), since reading would reject the
  text; Swift throws `GesSchemaError` only when the embedded
  schema sources no longer parse. Roots that reach an open schema take [another set](#models-of-open-schemas). A field named `document` (Swift) or `ToDocument` (C#) is `generate.nameCollision`.
- **Per generation:** one type `Document` inside the namespace, which already qualifies it (Swift `Units.Document`, C#
  `Game.Units.Document`), and `ModelDocument` without a namespace, where `Document` would collide too easily: a Swift enum with one case per model root, holding its model, and a C# abstract class with one sealed subclass per
  root, named after it and holding `Value`. Its `init(document:)` (C# `FromDocument`) accepts the header of any root and
  chooses the case by it, so a host that reads files of several kinds needs no switch on schema names. A model root, tag set
  or other generated type of that name is `generate.nameCollision`.
- **Errors** are the document error of the port (`GesDocumentError`, `GesDocumentException`) with its code, line, column
  and field path: a reading error with its `document.*` code and no path, a schema check error with its `document.*` code
  and the path of the field as the value path names it, such as `parts[].kind`, and a `wire.*` error of the conversion at
  the deepest entry its path names, a List for an element, since paths name no index. The Runtime's
  [`GesSchemaDocument`](PublicApi.md#schemas) does the reading for generated code.
- The embedded sources live in one internal helper per generation, beside the value conversions; split output puts the
  document type and the helper in the shared file, and the manifest adds `documents: true`.

### Model stores

> **Since: 0.7.0**

`--stores` (option `Stores`) generates a typed [store](Documents.md#stores) for every handle type whose state is a
model root, whose id is Text and that has no root: with `handle @Unit of :Unit with id :Text max 64 versioned by
hash(#ges)` and the model root `:Unit`, the type `UnitStore` reads, holds and resolves the units. It includes
`--documents` and concerns only model code; wire code with `--stores` is `generate.usage`. A store type of the
name of another generated type, and a state type named `Entry`, which the store's nested `Entry` would hide, are
`generate.nameCollision`.

```swift
let hulls = try HullStore.read(roots: [GesStoreRoot(name: "content", path: "Hulls.gesd")], files: files)
let units = try UnitStore.read(roots: [GesStoreRoot(name: "content", path: "Units.gesd")], files: files, hull: hulls)
units["ruin.radarTower"]?.value     // Unit
units.module("ruin")                // [UnitStore.Entry], sorted by id
units.index                         // [UnitHandle], sorted by id
units.index(UnitDisplay.self)       // [UnitHandle] with the versions of :UnitDisplay, sorted by id
units.module("ruin", UnitDisplay.self)
builder.withHandleResolver(units, for: units.store.type)
let saved = try UnitStore(entries: [(handle: UnitHandle(uncheckedId: "ruin.radarTower"), state: tower)])
let text = try GesStore.text([hulls.store, saved.store])   // one document of both types
```

| Member | Swift | C# |
| --- | --- | --- |
| type | `final class UnitStore: GesHandleResolver`, not `Sendable`, like `GesStore` | `sealed class UnitStore : IGesHandleResolver` |
| resolution | `resolve`, `resolveRef`, `resolveMany` and `handles(root:)` answer through the untyped store | `Resolve`, `ResolveRef`, `ResolveMany` and `Handles` answer through the untyped store |
| read from files | `static func read(roots: [GesStoreRoot], files: some GesStoreFiles, hull: HullStore? = nil) throws -> UnitStore` | `static UnitStore Read(IReadOnlyList<GesStoreRoot> roots, IGesStoreFiles files, HullStore? hull = null)` |
| read from handles | `static func read(roots: [GesStoreSourceRoot], source: some GesStoreSource, hull: HullStore? = nil) throws -> UnitStore` | `static UnitStore Read(IReadOnlyList<GesStoreSourceRoot> roots, IGesStoreSource source, HullStore? hull = null)` |
| create from entries | `convenience init(entries: [(handle: UnitHandle, state: Unit)]) throws` | `static UnitStore Create(IEnumerable<(UnitHandle Handle, Unit State)> entries)` |
| print | `func text(format: GesDocumentFormat = .init()) throws -> String` | `string Print(GesDocumentFormat? format = null)` |
| untyped store | `store: GesStore` | `GesStore Store` |
| roots read | `sources: [GesHandle]` | `IReadOnlyList<GesHandle> Sources` |
| entries | `entries: [Entry]`, sorted by id | `IReadOnlyList<Entry> Entries` |
| entry by id | `subscript(_ id: String) -> Entry?` | `Entry? this[string id]` (null when unknown) |
| module | `module(_ name: String) -> [Entry]` | `IReadOnlyList<Entry> Module(string name)` |
| handles | `index: [UnitHandle]` | `IReadOnlyList<UnitHandle> Index` |
| entry | `struct Entry` with `id: String`, `handle: UnitHandle`, `value: Unit`, `origin: GesSourceLocation` | `sealed class Entry` with `Id`, `Handle`, `Value`, `Origin` |
| handles of a projection | `index(_: UnitDisplay.Type) -> [UnitHandle]` | `IReadOnlyList<UnitHandle> UnitDisplayIndex` |
| module of a projection | `module(_ name: String, _: UnitDisplay.Type) -> [UnitHandle]` | `IReadOnlyList<UnitHandle> UnitDisplayModule(string name)` |

- **Projections.** *Since: 0.7.0.* The store keeps one index per [projection](#projections) of its handle type
  that the generation declares: the handles of every entry, sorted by id, each with the version of the projection, the
  [content hash](#content-hash) of the projected state for a type `versioned by hash(#ges)` and the entry's version otherwise. Such a
  handle is what a script receives as `@Unit(:UnitDisplay)~`, so a receiver caches per handle and projection, and the
  untyped store computes the same hashes (`GesStore.Index(projection)`). Each handle of a projection's index holds that
  [projection](#handle-projections), and its `toHandle()` (C# `ToHandle`) gives back the `GesHandle` that
  `GesStore.Index(projection)` lists; the handles of `index` (C# `Index`) have the full view. The projected value of an entry is
  `UnitDisplay(entry.value)` (C# `UnitDisplay.From(entry.Value)`).

- **Dependencies.** A store takes one optional parameter per other generated store whose handle type its state
  reaches through a field, a List element, a union alternative or a Map key, at any depth: the handle type's name in
  lower camel case, ordered by name. A passed store becomes a [dependency](PublicApi.md#stores) of the read; a
  parameter named `roots`, `files`, `source`, `resolver` or `dependencies` is `generate.nameCollision`.
- **Reading** delegates to `GesStore` and converts every entry's state to the model once, as `init(gesValue:)` does;
  errors are those of `GesStore` (C# `GesStoreException`, `GesHandleException`, `ArgumentException`; Swift
  `GesStoreError`, `GesHandleError`, `GesApiError`), and Swift adds `GesSchemaError` when the embedded schema sources
  no longer parse. Entries, modules and handles follow the untyped store's order.
- **Another set.** *Since: Unreleased.* Where the state reaches an `open` schema, reading and creating take a schema set in place of the
  embedded sources ([models of open schemas](#models-of-open-schemas)).
- **Resolving.** A generated store is the resolver of its handle type, as the untyped one is: register it with the
  host for `units.store.type`, and scripts read the states of its entries.
- **Creating.** A store is also [created](Documents.md#creating-and-printing-stores) from typed
  entries, each a handle and its model, as the untyped `GesStore.Create` (Swift `GesStore(_:entries:)`) creates one: the
  store finds its handle type itself and passes each model's stored value (`toStoredValue()`), so the entries are checked,
  completed with defaults, sorted and hashed exactly as there, and their origin has no root, path or position. It takes no
  other stores: creating checks no pinned reference, as the untyped one does not. The created store has every member a
  read one has, projections and resolution included. Errors are those of the untyped `Create`: C# `ArgumentNullException`
  for null entries or a null state and `ArgumentException` for a handle with a projection, two handles of one id or a state
  that does not fit; Swift `GesApiError.invalidArgument`, and `GesSchemaError` when the embedded schema sources no longer
  parse.
- **Printing.** `text(format:)` (C# `Print(format)`) prints the store through its untyped store, so a
  read and a created store of the same entries print the same [store document](Documents.md#creating-and-printing-stores),
  which reading gives back as the same entries. Several typed stores print as one document through their untyped stores:
  `GesStore.text([hulls.store, units.store])` (C# `GesStore.Print([hulls.Store, units.Store])`).
- The handle type of the store is the model's `<Name>Handle`, which the [reach rule](#model-types) provides. Split
  output places `<Name>Store` like `<Name>Handle`: `--split schema` gives it a file of its own named after it, and
  `--split file` puts it into the file of the source that declares the handle type. The manifest adds `stores: true`.

### Models in scripts

> **Since: Unreleased**

A script reads a model through the Record that [`ToGesValue()`](#model-types) gives, whose fields are read [lazily](#lazy-model-values), and native
code reads a Record back with `FromGesValue(value)`. A script that names the type, as in `value is :World_Body`, [imports](#schema-types-in-scripts) the
schema. `:Record("World_Body", fields)` builds a Record of the type; it checks nothing, `FromGesValue` does.

### TypeScript

> **Since: 0.7.0**

`generate --language typescript` writes one ES module (or, with `-d`, [split files](#split-output) that import each
other) for browser and Node clients. It compiles with `tsc --strict` and `exactOptionalPropertyTypes` and imports only
`@gameeventscript/runtime` and, for a network, `@gameeventscript/network`. A module has no namespace: `--namespace` only
names the shared file of split output, every type is exported whatever `--access` says (the CLI then warns with
`cli.ignoredAccess`, and the exit code stays 0), and `--import`,
`--extend-namespace` and `--checked-exclusivity` are usage errors. A top-level name that two types or
a type and a global the code uses (such as `Map`, `Number` or `Uint8Array`) would share fails with
`generate.nameCollision`. Members are camel case like Swift's. The records encode, decode, compare and compute exactly as
the C# and Swift code does, with the same bytes, `wire.*` codes and paths.

| Schema | TypeScript |
| --- | --- |
| Boolean | `boolean` |
| integer Number, Quantity or Percentage, stored or computed, whose bounds both lie within ±(2^53−1) | `number` |
| integer without a range or beyond ±(2^53−1), handle id | `bigint` |
| fractional Number, Quantity or Percentage ratio | `number` (binary64) |
| Text, Bytes | `string`, `Uint8Array` |
| List, Dice | array |
| closed Tag, tag set | string literal union `"idle" \| "attack"` and a constant object of the same name |
| Flags | `Set` of the member names, a string literal union `<Owner>_<Field>Flag` |
| Point, Vector, Box, Disc, Poly | `GesPoint`, `GesVector`, `GesBox`, `GesDisc`, an array of Points with a `GesPoly` view |
| Instant, DateTime, Date, Time, YearWeek, YearMonth, Duration | `GesInstant`, `GesDateTime`, `GesDate`, `GesTime`, `GesYearWeek`, `GesYearMonth`, `GesDuration` |
| handle | generated `<Name>Handle` class |
| `optional` field | `T \| undefined` |
| `:Failure(#a, #b)`, and `with` details | the string literal union of its tags, `GesModelFailure<Tag, Details>` |
| union (model and named union) | discriminated union `{ kind: "label"; value: T }` with a constant object of creators; a named type with one alternative is that type |
| message set | discriminated union `{ member: "name"; value: T }` (`<Set>_Case`) |

**Wire code.** Each schema, message and message set becomes a class with `schemaHash`, `bindingHash` and `maxByteCount`
as static constants (hashes as `bigint`), `write(buffer)`, `encodedByteCount()`, `encoded()`, `read(data, byteLimit?)`, a
static `readKey` for keyed lists, and, where the record allows deltas, `writeDelta`, `deltaEncodedByteCount`,
`deltaEncoded`, `readDelta`, `wireEquals`, `copyFrom` and `quantize`, with the [delta](#deltas), packed and keyed list,
recursion and geometry rules of the other ports. A message set holds `selected`, one record per member, `asCase` and
`assign(case)`. Wire code converts no GES values: `--values`, `--models` and schema sets are usage errors. Computed fields
are getters, in the plain binary64 form where binding proves the bits equal, else in the dynamic form over the generated
class `GesComputed` that repeats the [virtual machine's](#computed-fields) exact Int64 and binary64 rules.

**Models.** `--model` writes a class per model record with its fields (and defaults) as properties, a constructor that takes
the fields as one object, `equals`, `toGesValue()`, `toStoredValue()`, `toJson()` (the V1 value JSON), static
`fromGesValue(value)` and `fromJson(text)`, which fail with `GesWireError` codes and paths as the other ports' conversions
do. Messages add `toMessage()` and `fromMessage(message)`; a message set adds typed creators (`from<Message>`), a
`<Set>_Handlers<R>` interface with one method per member and `dispatch(handlers)`. Handles carry their projections, and a
filtered projection's rule is a generated getter. `:Type`, `:Handler`, `:HandlerSet` and their dependent values map to the
runtime's `GesTypeReference`, `GesMessageSignature` and `GesHandlerSet`. `--documents`, `--stores`,
`--use-models` and schema sets are usage errors.

**Networks.** A network root generates its [constants](#network-constants) as static members of the network class, a static
typed send per client route and the client end `Game.Client` (`Game_Client`): `connect(connector, options?, token?, clock?)`
or `new Game.Client(end)`, one `send<Root>`/`publish<Root>` per client route that takes a record or a message case, the
server's stores as `<type>Store` caches, with several [views](Network.md#owns-blocks) of a type the full state's under that
name and a projection's as `<type>As<Projection>Store` (`workflowAsWorkflowPublicStore`), `setToken(token)`, `close` and `poll(handler)`, which hands each received record
decoded into a new record as a `Game.ClientEvent`, a discriminated union on `kind`, beside the end's events (`reconnecting`
and `reconnected` included, as in the other ports). The bound network (`Game.bound`) is created once from
the generation layout that the module embeds as an object literal; no text is parsed. TypeScript has no server end.
The TypeScript client holds no objects: it answers each store the client owns (`client owns @X`) as an owner without
objects, with an empty index, missing entries on resolve, subscriptions that wait and refused change requests. Generation
still succeeds, with the warning `generate.clientOwnedStore` once per network that has such stores, naming the network and
its client-owned handle types; the CLI prints it to stderr as `schema: warning generate.clientOwnedStore: <message>`, and
the exit code and `--check` are unaffected. C# and Swift generation never warns.

**Optional Lists.** An `optional` List field of a model stays `undefined` when it is not given and is never replaced by
an empty List, so `toGesValue()` leaves it out and `fromGesValue` reads an absent or `nothing` field back as `undefined`
and an empty List as `[]`; `equals` tells the two apart, as the C# (`null`) and Swift (`nil`) models do. The distinction
matters: a [covering](#dependent-fields) List that is present is checked against its handler even when it is empty, an
absent one is not. A required List without a default starts empty when the constructor does not get it.

### Model layout

`layout --model` prints the language-neutral model layout in the JSON form of the [generation layout](#generation-layout):
`model` (the format version, 1), `roots` and `types`, ordered by name, and when types take schemas unchanged with `with`,
`protocols`, ordered by name. A type has `name`, `hash`, `open` (`true`) only for an [open schema](#added-fields) whose fields other sources may add to (*Since:
Unreleased*), and `fields`, a schema with lets `constants` and one with computed
fields `computed` as in the generation layout, and `takes`, the schemas it takes unchanged, when it has any. A protocol has `name`, `abstract`, `takes` (the
protocols it refines) and `fields` (the shared fields it requires besides those). A field has
`name`, `path`, `optional`, `key`, `default` as in the generation layout when it has one, and `type`. A type has `kind`,
`named` after it under the rule of the [generation layout](#generation-layout) (*Since: 0.7.0*), and the members of its kind: `number` adds `type`, `unit`,
`integer`, `wrapping`, `lower`, `upper` and `step`, a bound as its canonical decimal or parameter name or `null`; `tag` adds
`tags` and `max`, `flags` adds `tags`, `text` and `bytes` add `max`, an [untrimmed](#untrimmed-text) `text` `untrimmed` (`true`) (*Since: 0.7.0*), `list` adds `max`, `fixed` (`true`) only for a [fixed List](#fixed-lists), `depth` only for a [recursive List](#recursion), and `element`, `dice` adds `max`, `lower` and `upper`, `point` and
`vector` add `unit` and `axes` (the names of an axis block), so do `box` and `disc`, whose axes may name `radius`, `poly` adds `unit`, `axes` and `max`, `schema` adds `name`, `failure` adds `fields`, its `tag` and, for a type with details, the optional `details` of kind `schema` (*Since: Unreleased*), `union` adds `alternatives` and, for a [named union](#declarations) that stands alone, `union`
with its name (*Since: 0.7.0*), `handle` adds `name` and `versioned`, and `handleMap` adds `key`, the
handle type, `max` and `value`, a field named `[]` (*Since: 0.7.0* — handles); `instant`, `dateTime`, `date`, `time`,
`yearWeek`, `yearMonth` and `duration` add `lower` and `upper`, the counts of `between` or `null`, and `duration` adds
`form` before them (*Since: 0.7.0* — date and time);
`boolean`, `nothing`, `map` and `values`, a `:List` without an element type, have none, and so do `type`, `handler`,
`handlerSet` and `dependent` (a `type at` or `value of` value; *Since: 0.7.0*). A missing `max` is `null`.
A [model message](#model-message-sets) is a type with `kind` `message`, its arguments as `fields` and `tags`, and a model
set one with `kind` `messages`, its parameters as `fields` when it has any and `members`; schema types have `kind`
`schema`, which only a generation with a model set writes. *Since: 0.7.0.* When a type reaches a handle type, the layout adds `handles` last, ordered by name, each with `name`, `hash`,
`state` (left out for a stateless type), `version` (`none`, `revision`, `sha1`, `sha256` or `ges`; an attached type's
is its root's), for a type with a root `form` (`attached` or `keyed`) and `root`, and `part` or, without one, `id`, a key with `kind` `integer` and `lower` and `upper` or `kind` `text` and `max`. *Since: 0.7.0* — handles.
A key written as a [named type](#declarations) has `named` after `kind`, as a field's type does: `with id :WorkflowQuery`
with `type :WorkflowQuery as :Text max 32` gives `{"kind": "text", "named": "WorkflowQuery", "max": 32}`; a part-less type's
`id` is its root's and names what the root's id names. When a value names a named type of one alternative, the layout adds
`namedTypes` after `handles`, ordered by name: every named type that a field, List element, Map value or union alternative of
the layout's types and protocols, a handle's `id` or `part`, or another listed named type's own type names, each with `name`
and `type`, the type it stands for as its declaration writes it, in the form of a field's type with paths that start at the
named type (`[]` for a List's element). Its `named` is the named type that declaration names in turn, as `type :Notice as
:FieldError` gives `FieldError`, which is listed too. A named union of several alternatives is not listed; its `union`
names it where it is used. A client reads the type of a name the schemas declare from `namedTypes`, whichever value names
it. *Since: 0.7.0* — named types.
*Since: 0.7.0* — projections: a [projection](#projections) type adds `conversions` after `takes`, one per source the
generation declares, nearest first, each with `source` and `paths`, the path of every taken field from that source's root
as `.`-joined field names in field order; a handle adds `projections`, the generated projections of its state, ordered by
name, when it has any.

### Generation layout

The generation layout describes everything that code generation needs, independent of any
target language. Every port writes identical bytes for identical schemas and parameters.

Every schema, message and message set reached from a root is a type: through fields, union
alternatives, list elements and the members of a message set. Each type is bound on its own
with the given parameters, which is sound because parameters belong to files: a type binds the
same wherever it is reached, so it appears exactly once even when several roots share it. A type
that is no root is bound without the [anchor](#dependent-fields) check of a root, since its
anchors were checked with the root that reaches it: a schema whose `name in` field looks up a
keyed List of the record around it is a type of that record's layout. *Since: 0.7.0.*

The JSON text has two spaces of indentation per level, one member or element per line, a
closing bracket on its own line, `[]` for an empty array, members in the order below and a
final line break. Strings escape only `"`, `\` and control characters (`\u00xx`). Integers are
exact decimals. Hashes are 16 lowercase hexadecimal digits, and a binary64 value is written as
`0x` and the 16 hexadecimal digits of its bit pattern.

- The document has `layout` (the format version, 1), `roots` (the root names in the order
  given, without repetition, each network followed by its route roots), `parameters`, `types`, only when a handle type is
  reached `handles`, and, only with a network root, `networks`.
- Handles are ordered by name and have `name`, `hash` (the [handle hash](#canonical-form)), `state` (the state schema's
  name, left out for a stateless type; the state is a type of the layout only when a root reaches it otherwise, since the
  wire carries only the identity and a state need not be encodable), for a type with a root `form` (`attached` or
  `keyed`), then `id` (an `integer` or `text` encoding) or for a type with a root and a part `root` and `part` instead,
  a part-less type writing `root` before its root's `id`, and `version` (`kind` `none`, `revision` with the `integer`
  encoding, `sha1`, `sha256` or `ges`), which an attached type with a part leaves out; a part-less attached type writes
  its root's. *Since: 0.7.0.* An `id` or `part` written as a [named type](#declarations) has `named` like any other
  encoding; the generation layout lists no named types, which the [model layout](#model-layout) does. *Since:
  0.7.0* — named types.
- A parameter has `name`, `type` (`Number`, `Quantity` or `Percentage`), `unit` (the portable
  unit name, or `none`) and `value`, the exact decimal of its value in base units as the binding
  hash spells it. Parameters are reached by any root and ordered by name.
- Types are ordered by name in [scalar order](Semantics/Determinism.md#text-order). An [open schema](#added-fields) has `open`
  (`true`) before `fields`, so that a client's encoder refuses a value with a field it does not declare. *Since: Unreleased.* A type has `name`, `kind` (`schema`,
  `message` or `messages`), `hash`, `bindingHash`, `bindingHashDepends` (the parameters the type
  reaches), `maxByteCount` and `maxByteCountDepends` (the parameters named in the bounds of its
  fields and of the types it reaches). A message set adds `fields`, its [parameters](#set-parameters), only when it has
any, then `members` and `memberWidth`; a schema
  or message adds `fields`, a schema with [lets](#declarations) `constants`, a schema with
  [computed fields](#computed-fields) `computed`, and a message `tags`. A constant has `name`, `type` and `unit` as a
  parameter, `value`, its exact decimal in base units, and `integer`. A computed field, which no field
  of `fields` repeats, has `name`, `type` (`Number`, `Quantity`, `Percentage`, `Boolean`, `Vector`, `Point`, `Box`, `Disc`
  or `Poly`), `unit`, only for an [`integer`](#computed-integers) field `integer` (`true`) with its proven `lower` and
  `upper` (*Since: 0.7.0*), `optional`, `canonical`, its expression in the [canonical form](#canonical-form) the schema hash
  covers, and `expression`, a node with `op` (the names of the canonical form, and `literal`, `field` and `item`), `type`
  (`Number`, `Percentage`, `Boolean`, `Record`, `List`, `Vector`, `Point`, `Box`, `Disc`, `Poly`, and *Since: 0.7.0* `Tag` for a
  closed tag and `Handle`) and `unit`; a literal adds `value` (an exact decimal, `true`, `false` or a tag's name without `#`) and `integer`, a path `path`, the four
  arithmetic operations `first`, `second` and `third`, the unit checks the virtual machine makes for them, and an operation
  `children`.
- A field has `name`, `path`, `optional`, `key`, `unlabeled`, with a [default](#defaults) `default` with `kind`
  (`number`, `boolean`, `tag`, `text`, `field`, `record` or `empty`) and `value` (an exact decimal in base units, a Boolean, a tag
  without `#`, the text as a JSON string, for a [date and time](#date-and-time) field its written text, or the sibling's name; none for `empty`), or for a record `entries`, each with `name` and its own `default`, and `encoding`. List elements,
  axes and union alternatives are written with `name`, `path` and `encoding` only; an element is
  named `[]` and an alternative by its label, else for a Quantity beside another Quantity by its unit's portable name
  (`displayPoint`), else by its type, as in its path.
- Networks are ordered as roots. A network has `name`, `hash` (its [network hash](Network.md#network-hash) with the
  given parameters) and `routes` in route order; a route has `index`, `side` (`client` or `server`), `verb` (`sends` or
  `publishes`), `root`, `class` (`reliable`, `latest` or `bulk`) and `rateMicroseconds`, the rounded `at most every`
  interval or 0 without one. *Since: 0.6.0.* A network with [`trim text from client`](Network.md#trimmed-text) adds
  `trimsText` (`true`) after its routes and party values. *Since: 0.7.0.* A network with `owns` routes adds `owners`, one per view in the order of the `owns`
  lines of the [network hash](Network.md#network-hash), each with `side` and `handle`, the handle type's name without `@`, `projection`, the name of
  the projection after `as`, only with one, `sendingState: true` only with `sending state` and `acceptingChanges: true` only with `accepting changes from`; they
  have no index.
  *Since: 0.7.0.* A network whose blocks have [`attached` lines](Network.md#attached-types) adds `attached` after `owners`, one per line in
  ascending scalar order of the handle types' names, written like an owner; it never has a `projection`.
  *Since: 0.7.0.* A network with `subscribes` routes adds `subscriptions` after `owners` and `attached`, in the order of their
  stores, each with `side`, the subscribing side, `handle`, and `projection`, the name of the subscribed view, only
  when the network lists several views of the type and the view is not the full state. *Since: 0.7.0.*
  The `owners` and the handle types tell the [stores](Network.md#stores) of a network unless an [`owns`
  block](Network.md#owns-blocks) lists several views of a type, has an `attached` line or leaves a reached attached type without a
  store. Such a network adds `stores` after `subscriptions`, every store in store order, each with `handle`, `side`, the
  owning side, and `view`, the name of the projection or state schema the other side reads, then only with several views of
  the type and when there are any `readBy`, the names of the further projections whose handles [read this
  view](Network.md#reading-handles), in ascending name order, then each only where it holds
  `sendingState: true`, `acceptingChanges: true`, `subscribed: true` and `withoutVersion: true`, the last for a store whose entries
  [carry no version](Network.md#reading-handles) although the type has one. In a layout with such a network, every
  `handle` encoding of a field that reads through a projection names it as `projection`. *Since: 0.7.0.*
  *Since: 0.7.0.* A network with [party values](Network.md#party-values) adds `parties` after `routes`, in declared
  order, each with `name` and `type`, the type as the [network hash](Network.md#network-hash) writes it; an owner with a
  [visibility rule](Network.md#visibility-rules) adds `visible` after its other members, with `canonical`, the rule's
  prefix form, and `rule`, its checked expression tree as a computed field's `expression` writes it, where a party value
  reads as `op` `party` with its name as `path`, `self` as `op` `self`, and a
  [meta member](Network.md#visibility-meta-members) as `op` `meta` with its name (`root`, `id` or `part`) as `path` and its
  handle as the only operand, of type `Handle` for `root` and `Number` for `id` and `part`.
- An encoding has `kind`, then `named` for a value written as a [named type](#declarations) of one alternative, and then
  the members of its kind. `named` is the declared name without `:`, such as `FieldError` for `message: :FieldError` with
  `type :FieldError as :Text max 128`, on a field, a List element, a Map value or a union alternative, also one that a named
  union brings. Where one named type names another, the name written at the use stands: `type :Notice as :FieldError`
  gives `Notice` where a field is written `:Notice`. Inside a named type each value keeps the name it is written with
  there: a field of `type :Errors as :List(:FieldError) max 4` has `named` `Errors`, its element `FieldError`.
  A type written in place has no `named`, and neither has a union: a named union of several alternatives is named by the
  model layout's `union`. The name belongs to no hash and changes no encoding. *Since: 0.7.0* — `named`.
  - `boolean`: none.
  - `integer`, `quantized` and `float`: `type`, `unit`, `range`; `integer` and `quantized` add
    `wrapping`, `lower` and `maxIndex`; then `width`; `quantized` adds `numerator` and `tenPower`,
    the `p` and `10^k` of its step, and with `float` with a range both add `lowerValue` and
    `upperValue`; then `deltaRange`, `deltaWidth` and `depends`, the parameters named in its bounds.
  - `tag`: `tags`, without `#`, `tagSet` with the name of a [tag set](#declarations) the tag takes its members
    from, only then, and `width`.
  - `flags`: `tags`, the members without `#`, and `width`, their count.
  - `text`: `tagName` for a `:Tag max n`, `maxCount` and `width`, and for an [untrimmed](#untrimmed-text) Text
    `untrimmed` (`true`) (*Since: 0.7.0*). The `id` of a handle type with an [id of several
    values](#ids-of-several-values) adds `set`, the `list` encoding of a List with its element `[]`, or `record`, the
    schema's name, and `fields`, its fields written like a type's. *Since: 0.7.0.*
  - `bytes`: `maxCount` and `width`.
  - `list`: `dice`, `maxCount`, `width`, `fixed` (`true`) only for a [fixed List](#fixed-lists), whose `width` is 0,
    `keyed`, `positionWidth`, `depth` only for a [recursive List](#recursion), and `element`.
  - `point` and `vector`: `unit` and `axes`, the transmitted axes in order x, y, z.
  - `box`: `unit` and `corners`, the fields `lower` and `upper`, each a `point`.
  - `poly`: `unit`, `maxCount`, `width` and `element`, a `point` field with the axes x and y.
  - `disc`: `unit`, `center`, a `point` field with the axes x and y, and `radius`, a numeric field, unless the block
    leaves it out.
  - `schema`: `name`, the type it refers to.
  - `union`: `width` and `alternatives`, in declared order.
  - `failure`: `tags` and `width` like a `tag`; for a type with details instead `fields`, its `tag` and the optional `details`, a
    `schema`. *Since: Unreleased.*
  - `handle`: `name`, the handle type, `projection`, the projection the field reads through, only with one and only in a
    layout with a network that lists `stores`, and `versioned`, whether the field carries the version. *Since: 0.7.0.*
  - `handleMap`: `key`, the handle type, `maxCount`, `width` and `value`, a field named `[]`. *Since: 0.7.0.*
  - `instant`, `dateTime`, `date`, `time`, `yearWeek` and `yearMonth`: `lower` and `upper`, the counts of the range, and
    `width`. *Since: 0.7.0.*
  - `duration`: `form` (`full`, `exact` or `calendar`) and `parts`, the fields `months`, `days` and `milliseconds` it holds,
    each an `integer`. *Since: 0.7.0.*
  - `nothing`: none.

The `depends` lists are not used for generation today; they name the constants that a later
binding of parameters at run time would turn into values.

## Modules

- **Syntax** reads `.gess` into its declarations and reports syntax errors. It has no
  dependencies, and highlighting comes with it.
- **Runtime** holds the source rules, binding, hash, quantization, writer, reader, dump,
  document checking and the value path. Everything except the value path uses neither
  `GesValue` nor the VM, so a client that only encodes pays nothing for them at run time, and
  a linker can remove them. Compiler is not needed.
- **Generator** computes the [generation layout](#generation-layout) and writes the generated code
  for both CLIs and for build integrations through its [API](PublicApi.md#schema-code-generation). It
  depends on Syntax and Runtime only. Neither Runtime nor Compiler depends on it, so a game never
  ships it; it is published as the NuGet package `GameEventScript.Generator` and the SwiftPM product
  `GameEventScriptGenerator`. Generated code needs Runtime only.

Schemas add no filesystem, thread or async dependency and import no Foundation.

## Unity

The C# part runs in Unity. It is delivered as a precompiled `netstandard2.1` assembly and
holds to the following, verified against the reference assembly and compiler of Unity
6000.3.

**Profile.** Unity's default API compatibility level is .NET Standard 2.1, and it is the
one with the broadest platform support. Runtime targets it without further
packages, so it also works under the .NET Framework level, which includes those APIs.

| Used | Not available in this profile |
| --- | --- |
| `Span<T>`, `ReadOnlySpan<T>`, `stackalloc` | `System.Numerics.BitOperations` |
| `BinaryPrimitives`, `MemoryMarshal` | `System.Runtime.CompilerServices.Unsafe` |
| `Math.Floor`, `Math.Round(double, MidpointRounding)` | `UInt128` |
| `BitConverter.DoubleToInt64Bits` | `System.Text.Unicode.Utf8`, `System.Text.Rune` |
| `UTF8Encoding` for the value path | `Math.FusedMultiplyAdd`, `Math.BitIncrement` |

Width calculations and UTF-8 validation are therefore written by hand. Exact arithmetic
at binding uses checked Int64 within the [limits](#quantization), without `UInt128`.

**Language.** Unity compiles scripts as C# 9, so:

- the public API can be used from C# 9, without `init` setters, `required` members, ref
  fields or static abstract members. A `ref struct` writer over `Span<byte>` is fine;
- `unsafe` is not part of the public API, so a project needs no special player setting.

**IL2CPP.** There is no code generation at runtime, and the schema code needs none. It
uses no Reflection, so managed code stripping removes nothing it needs, and no
generic virtual methods over value types. A cast from binary64 to Int64 happens only
after the range check of [encoding](#encoding), because an out-of-range cast has no
defined result in the generated C++. The rounding of [quantization](#why-this-is-exact)
has no multiplication next to an addition, so it needs no compiler setting.

**Without allocations.** On success the writer and reader allocate nothing under Mono and
IL2CPP: field handles are structs, Text moves between caller's buffers, and no enum, delegate
or closure takes part. A caller can pass `stackalloc` memory, a pooled array or a
`NativeArray<byte>` through `AsSpan()`. Schema code is not Burst-compatible: a bound schema
is a managed object. Managed worker threads can share it.

**Generated code.** Code from `ges schema generate --language csharp` is C# 9 and holds to the same
rules: no `unsafe`, Reflection or runtime code generation, and nothing allocated by writing, reading or
deltas once a class has held its largest data. The Generator itself is a build-time assembly: a Unity
project keeps it, with the Syntax and Runtime assemblies it needs, in an `Editor` folder, so that a player
build never includes it.

## Extension points

These build on this format and are not part of it.

- **Transport** frames top-level records, adds its own type and sequence fields, and
  carries the hash at connection setup. The byte-aligned, reusable records allow
  concatenation into packets. [GES network](Network.md) is this layer.
- **Interest management** decides which records a client receives. It owns object
  identities; a list or a packet then holds only what it selected.
- **Publish/subscribe** maps channels to message sets or schemas.
- **Large data** is split into records of bounded size by a layer above, because every
  record has a hard maximum.

## Worked examples

Bytes are the size of the record alone, without transport framing.

### Bot

Schema [above](#source-language), with `worldWidth = worldHeight = 5000m`.

| Field | Values `n` | Bits |
| --- | --- | --- |
| `id`, the key | 65536 | 16 |
| `x` | 500001 | 19 |
| `y` | 500001 | 19 |
| `heading` | 3600 | 12 |
| `turretBearing` | 3600 | 12 |
| `radarBearing` | 3600 | 12 |
| `health` | 136 | 8 |
| `firing`, `shielded`, `overheated` | | 3 |

16 + 19 + 19 + 12 + 12 + 12 + 8 + 3 = **101 bits, 13 bytes**. 100 visible bots at 20 updates
per second take 26 000 bytes/s, without framing. Its `MaxByteCount` is 14, for the largest delta.

At 20 updates per second, a delta range of `8°` covers turning up to 160°/s, above the 150°/s of
the fastest units. With the 16-bit key and 9 change bits, a [delta](#deltas) takes 25 bits before
any payload. A range form takes 1 + 8 bits, the fallback of `x` and `y` 1 + 19, and `health` 8:

| Situation | Bits | Bytes |
| --- | --- | --- |
| Unchanged; the caller may send nothing | 16 + 9 = 25 | 4 |
| Standing, radar turning | 25 + 9 = 34 | 5 |
| Moving, all angles turning | 25 + 9 + 9 + 9 + 9 + 9 = 70 | 9 |
| Same, hit and starting to fire | 70 + 8 + 0 = 78 | 10 |
| Teleport: `x` and `y` through the fallback | 25 + 20 + 20 = 65 | 9 |

100 visible bots at 20 updates per second take 18 000 bytes/s as moving deltas.

### Drone

Positions are relative to a carrier, so a drone escorting a moving carrier changes
nothing on the wire. Adding the carrier's position is the game's business.

```gess
schema :Drone as {
  id: :Number integer between 0 and 255 key
  x: :Quantity(m) between -200m and 200m step 5cm delta within 1.55m
  y: :Quantity(m) between -200m and 200m step 5cm delta within 1.55m
  heading: :Quantity(°) wrapping between 0° and 360° step 0.5° delta within 15.5°
}
```

| Field | Values `n` | Bits |
| --- | --- | --- |
| `id`, the key | 256 | 8 |
| `x` | 8001 | 13 |
| `y` | 8001 | 13 |
| `heading` | 720 | 10 |

8 + 13 + 13 + 10 = **44 bits, 6 bytes**. The relative position is a schema of its own, with
bounds that fit the carrier, not the world. A carrier with `drones: :List(:Drone) max 15` packs
them inline: 4 + 15 × 44 = 664 bits, 83 bytes instead of 90. As a list it is replaced in full by a
delta, so drones that change often are better sent as separate records.

With the 8-bit key and 3 change bits, a delta takes 11 bits before any payload:

| Situation | Bits | Bytes |
| --- | --- | --- |
| At rest relative to the carrier; the caller may send nothing | 8 + 3 = 11 | 2 |
| Flying straight | 11 + 7 + 7 = 25 | 4 |
| Flying and turning | 11 + 7 + 7 + 7 = 32 | 4 |
| `x` through the fallback | 11 + 14 = 25 | 4 |

## Verification

Parity is verified like every GES feature.

- `.gess` syntax changes update the TextMate grammars.
- Markdown Conformance suites cover widths, encodings as exact bytes, decoding, the
  vectors above, the worked examples and these rules explicitly:
  - every `schema.*` error, including `schema.invalidKey`, `schema.invalidUnion`,
    `schema.invalidBound`, `schema.tooLarge` and a parameter with a fractional value as an
    `integer` bound;
  - every `wire.*` error, except `wire.fieldOrder` and `wire.overlappingBuffers`, which need calls
    that the corpus cannot express and are covered by native tests in both ports;
  - `key`: its position, a key read before the rest, and its place in the canonical form;
  - deltas: each payload form, the shorter way of a wrapping field, a key, every rejection of the
    [canonical form](#canonical-delta-form) and more change bits than fit one word;
  - [keyed lists](#keyed-lists): each section, positions and key order, whole-list fallback, nested,
    optional and union places, and the largest encoding of each form;
  - unions: first-match order, Quantities of different units selected by unit and of one unit rejected, the index, `:Nothing`,
    lists of unions, a field after a union, and rejection of a document-only alternative with
    `schema.notEncodable`;
  - the document errors `document.missingField`, `document.unknownField`,
    `document.fieldType`, `document.outOfRange`, `document.tooDeep` and `document.unexpectedVersion`, with their
    positions;
  - [recursive Lists](#recursion): the canonical form, trees as deep as their depth, deeper data, keyed trees and their
    deltas, a recursive List that `with` copies, and the source errors.
  - [packed schemas](#packed-schemas): the canonical form, the word as wire bytes, nested packed schemas, invalid
    indices, Lists, deltas, defaults, documents and every source error.
- `scripts/test-schema-roundtrip.py` exchanges real
  bytes between C# and Swift, with random values, edge values at each bound and half-step
  ties, and compares bytes and decoded binary64 bits in both directions. Negative controls
  qualify the comparison.
- The same script compares the canonical form and both hashes of every schema in the
  corpus, byte for byte between the ports, against the [hash vectors](#hash-vectors) and against
  respelled sources that must not change them: comments, layout, `50kN` and `50000N`.
- A fuzz run feeds random and mutated bytes to the decoders of both ports, which must
  agree on accept or reject, for full records and for deltas. Random deltas also match an
  independent oracle.
- `scripts/test-generated-schemas.py` also marks each corpus record root as a model root and generates its wire code
  with `--models`, so every such record converts to its model and back to the same bytes in both languages.
  `scripts/bench-packed-schemas.py` measures a List of 1, 4 and 16 million packed records in both ports: the copy between
  model and wire record, encoding, decoding and the conversion back, and checks that the decoded model is equal.
- Allocation tests prove that the writer, the reader and `GesSchemaDelta` allocate nothing on
  success in both ports, as for the existing hot paths.
- The role suite covers reading and describing roles, every role error, the encodability check of wire roots at reading
  and that roles change neither hash. The role fixture (`conformance/fixtures/SchemaGeneration/roles`) holds wire and model
  groups that reference each other, a part reached from both roles and a marked declaration used as a part; its layouts by
  group and its wire, model and binding code are checked in for both languages, both CLIs must write them identically, and
  the generated-code gate compiles them as C# 9 for Unity and as Swift 6 with warnings as errors. Native tests in both ports
  run spatial wire fields in 2D and 3D, model equality, and scripts that read and construct bound models.
