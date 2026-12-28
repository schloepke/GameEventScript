<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# `.gesa` assembler format specification

> **Since: 0.1.0**

This document defines the current human-readable dump produced from a validated `GameEventScriptProgram`. It is normative for bytecode snapshot text, syntax highlighting, and diagnostic presentation.

`.gesa` is not an executable transport format and has no reader in the portable API. Program transport uses [`.gesb`](BinaryFormat.md); instruction meaning and operand roles are defined by the [bytecode specification](Bytecode.md).

## Text model

- Output is Unicode text.
- The C# dumper uses the platform line ending. Conformance comparison normalizes `CRLF` and `CR` to `LF`; checked-in snapshots therefore use `LF`.
- The dump ends with a line terminator.
- Indentation and alignment tabs are presentation details emitted canonically by a specific dumper implementation. Semantic tokens, ordering, labels, operands, and comments are portable.
- A dump is deterministic for the same validated Program, dump options, and dumper version.
- Changes to presentation may require bytecode-snapshot approval updates but never change `.gesb` compatibility or runtime behavior.

## Document order

A complete dump has this order:

1. descriptive header comments;
2. `.gesb`, `.module`, and `.program-version` directives;
3. zero or more embedded Source segments in SourceArchive order;
4. the Text segment;
5. the Lists segment;
6. the Bindings segment;
7. the Code segment.

The required top-level directives are:

```gesa
.gesb 1
.module "Example"
.program-version 0
```

`.gesb` is the Program format version, `.module` is the escaped module name, and `.program-version` is the unsigned application-defined Program version. These directives describe the Program; they do not declare a separate assembler binary format.

## Comments, regions, and escaping

`//` begins an explanatory comment outside embedded Source content. The standard region separator is:

```gesa
// -------------------------------------------------------------------------------
```

Every generated presentation region is balanced and separated by blank lines:

```gesa
// -------------------------------------------------------------------------------
.region "Text"

...

.region-end "Text"
// -------------------------------------------------------------------------------
```

Region names are identical at both boundaries. Regions are editor-folding and readability metadata; they do not alter Program meaning.

Quoted dumper strings escape `\` as `\\` and `"` as `\"`. No other escape sequence is introduced by the dumper.

## Source segments

For each SourceArchive entry the dumper emits:

```gesa
.region "Source: example.ges"

.segment source "example.ges"

module example

on Start() {
  emit Done()
}

.region-end "Source: example.ges"
```

The content after the blank line following `.segment source` is the exact logical compiler input, except that `CRLF` and `CR` are normalized to `LF` and a missing final line terminator is added. Source content is presentation data and is not parsed as assembler directives; consequently directive-like Source lines have no structural meaning.

Source segments are absent when the Program has no SourceArchive. SourceMap and DebugSymbols do not require SourceArchive and remain useful independently.

## Text segment

The Text segment lists every StringConstant entry in Program order:

```gesa
.segment text

T_value:            .text "value"
T_value_2:          .text "value"
T_2:                .text ""
```

Labels are diagnostic aliases, not serialized Program data. A label begins with `T_`, derives from an ASCII-safe form of the text when possible, and receives a numeric suffix when needed for uniqueness. Duplicate strings remain separate entries and therefore receive separate labels.

## Lists segment

Every UInt16IndexList entry appears in Program order. Its observed operand role selects one of three views:

```gesa
.segment lists

U16_0:              .u16 [0, 3]
Names_1:            .texts [T_left, T_right] // "left", "right"
Args_2:             .registers [r0, r1]
```

- `.u16` is the raw unsigned list view.
- `.texts` resolves entries as StringConstant labels.
- `.registers` renders entries as physical register identifiers.

Role-specific prefixes include `Shape`, `Names`, `Keys`, `Args`, `Items`, `Values`, `Captures`, and `Tags`. If the same list is observed in more than one role, the first non-raw role discovered from code determines its presentation.

## Bindings segment

Every Binding entry appears in Program order:

```gesa
.segment bind

Handler_Start:      .bind MessageHandler id=0 name=T_Start args=[T_value] entry=Start // "Start(value)"
Outbound_Done:      .bind OutboundMessage id=0 name=T_Done args=[T_result] // "Done(result)"
```

The syntax is:

```text
label: .bind Kind id=(unsigned|none) name=TextLabel args=[TextLabel, ...]
       [entry=CodeLabel] [requiredTags=[TextLabel, ...]]
       [tagAlternatives=[[TextLabel, ...], ...]] [resolvedArguments=[unsigned, ...]]
       [excludedTags=[TextLabel, ...]]
```

A `HandleType` bind writes `hash=0x…` with the type's 64-bit canonical hash in 16 hexadecimal digits instead of `args`, for example `HandleType_Drone: .bind HandleType id=none name=T_Drone hash=0x9478731644d8e1e5 // "@Drone"` (*Since: 0.7.0*). A `StoreType` bind writes the same `hash=0x…` and then `state=` with the state record's name, `root=` with the root type's name when the store is keyed by a root, otherwise `id=` with the id form, `part=` with the part form when the store has parts and `entryBytes=` with the bytes of one full entry; a form is `integer(minimum..maximum)` or `text(maxLength)`, for example `StoreType_Part: .bind StoreType id=none name=T_Part hash=0x2c5502affb1ab64a state=T_Part root=T_Unit part=integer(0..7) entryBytes=24 // "@Part"` (*Since: 0.7.0* — internal stores). The Lists segment keeps the binding's word list as its `.u16` entry. The `entry` field is present only when the bind has an entry address. Tag fields are emitted only when non-empty; `tagAlternatives` lists each alternative group in order; `resolvedArguments` lists the ascending argument positions a handler marks `resolved` and is emitted only when non-empty (*Since: 0.7.0*). The trailing comment resolves the logical signature and tag constraints, writing each group as `#a | #b` inside the `matching` list.

Bind-label prefixes are `Handler`, `Function`, `Predicate`, `Extension`, `Outbound`, `Record`, `ExternalType`, `HandleType`, `StoreType` and, for a change request handler, `ChangeRequest` (*Since: 0.7.0*), whose comment writes the type as `"@Name(request)"`. The prefix of an exported function is `Export` (*Since: Unreleased*). Unrecognized kinds use `Bind`. Labels derive from the binding name where possible and are made unique by numeric suffixes.

## Code segment

The Code segment contains one linear global instruction address space:

```gesa
.segment code

.source-line "example.ges" 3 | on Start(value) {
Start:               // handler Start(value)
                    RegisterLocals #2
                    Add r1(total), r0(value), r2
                    EmitMessage Outbound_Done, Args_2 // "Done(result)"
                    ReturnVoid
```

Instructions are emitted in ascending address order. Named entry labels derive from handler, function, predicate, record or exported function binds. The label of an exported function starts with `export_`, and its comment adds what a call needs, the first cause and the extension functions it reaches ([Program model](ProgramModel.md#exported-functions)), for example `// export function announce(_) needs a context for a send of Reward at kills.ges:3:3 calls :game.level(_)` (*Since: Unreleased*). Other referenced targets use an owner-scoped label where possible and otherwise `L_<address>`. Labels are presentation aliases and never replace the numeric addresses in the Program.

When `includeInstructionAddresses` is enabled, every instruction line begins with an address such as `@0000`. Addresses are zero-based instruction indices formatted with at least four decimal digits. The default dump omits these prefixes but retains labels for all referenced targets.

## Source-line annotations

When a SourceMap covers an instruction, the first instruction associated with a different source line is preceded by a blank line and:

```gesa
.source-line "example.ges" 7 |   let total be left + right
```

The line number is one-based. If SourceArchive is present, the text after `|` is the corresponding normalized Source line. Without SourceArchive, the directive ends after `|`. Consecutive instructions mapped to the same source line do not repeat the directive.

An unmapped run is preceded once by:

```gesa
// compiler-generated
```

Source-line annotations are derived metadata and do not affect instruction execution.

## Instruction and operand syntax

An instruction consists of the opcode name followed by its operands in the order defined by [the canonical opcode field map](Bytecode.md#canonical-opcode-field-map). Operands are separated by `, `.

| Operand kind | Form | Example |
| --- | --- | --- |
| Register | `r` followed by an unsigned ID | `r12` |
| Symbolic register | physical register plus active DebugSymbol | `r12(total)` |
| Signed or floating immediate | `#` plus invariant numeric text | `#-1`, `#0.5` |
| Code target | generated Code label | `Start_12` |
| Text, list, or bind reference | generated label | `T_name`, `Args_2`, `Outbound_Done` |
| Unit | `unit:` plus the portable unit name from [Bytecode](Bytecode.md#modifiers) | `unit:meter`, `unit:meterPerSecond` |
| Enum operand | portable enum member name | `Fibonacci` |

Binary64 immediates use the following canonical, locale-independent spelling after `#`:

- For a finite nonzero value, use the fewest significant decimal digits that
  round-trip to the same binary64 bits under round-to-nearest, ties-to-even.
  If multiple such significands exist, choose the decimal value closest to the
  exact binary64 value; an exact tie chooses an even final significand digit.
- Let `e` be the exponent when those digits are normalized to one nonzero digit
  before the decimal point. Use decimal notation when `-4 <= e < 16`; otherwise
  use scientific notation with exactly one digit before the decimal point.
- Use `.` as the decimal separator. Omit insignificant trailing fractional
  zeroes and an empty fractional part. Decimal notation below one retains the
  leading `0`; scientific notation uses lowercase `e`, no positive exponent
  sign, and no exponent leading zeroes.
- Negative nonzero values have a leading `-`. Both signed zeroes write as `0`.
  Nonfinite values write as `Infinity`, `-Infinity`, or `NaN`.

Examples are `#0.0001`, `#1e-5`, `#0.5`, `#1000000000000000`, `#1e16`,
`#1.0000000000000002e16`, `#1e20`, and `#5e-324`. These rules apply to every
binary64 immediate operand, including Percentage ratios and staged values.
They do not change the permitted language-level `as :Text` spellings defined
in [Number semantics](Semantics/Numbers.md#numeric-text-output-and-roundtrip).

The register form always retains the physical register ID. When DebugSymbols contain more than one live symbol for a register and address, the matching symbol with the shortest code range wins.

Non-zero instruction flags follow all normal operands:

```gesa
Call r2(result), function_score flags=NormalizeResultAsPredicate
```

Reference-resolving comments may follow an instruction. They show string contents, message signatures, record or external references, and named callable entries without changing the operand list.

## Canonicality and scope

- Text, list, binding, and instruction order always follows Program order.
- Source order follows SourceArchive order.
- Generated labels are unique within their label domain and deterministic.
- The same Program dumped with and without instruction addresses differs only by address prefixes and the layout needed to retain target labels.
- DebugSymbols, SourceMap, and SourceArchive enrich a dump but are never required to execute the Program.
- VM state is not part of `.gesa`; a VM-state diagnostic may embed a Program dump alongside separate execution-state information.
- `.gesa` does not promise parse/write roundtripping, binary identity, or a stable wire protocol.

`compile.program-dumps/parse-literal` covers the `ParseLiteral r1, r0` instruction
with optional source metadata omitted. Like other instructions, its symbolic
name and ordered operand roles follow the Bytecode registry.

> **Since: 0.5.0** — strict literal parsing

GESA renders ParseLiteral with the Strict flag `0x40` as `mode=Strict`, covered by
`compile.program-dumps/parse-literal-strict`. Inline source assembly accepts an
optional final operand `#strict`, for example `ParseLiteral result, text, #strict`;
other mode names are invalid and the form without a mode remains lenient.

> **Since: Unreleased** — casts of declared types

`Cast` with the KeepFailure flag `0x20` prints ` flags=KeepFailure` behind its type, as in `Cast r0, r0, Text flags=KeepFailure`, covered by
`compile.program-dumps/declared-casts`. Inline source assembly always writes the cast without it, as `as` does.

### Compound iterator operands

> **Since: 0.4.0** — compound iterator transport

IteratorCreate and IteratorCreateOrJump print a nonzero mode as `mode=Union`,
`mode=Intersect`, `mode=Difference`, `mode=Lockstep`, `mode=Cartesian` or
`mode=Entries`. Normal mode omits the suffix. IteratorNext component output
prints `output=Components`. These are opcode-specific fields, not predicate
or message flags. Source and target register lists use `Sources` and `Targets`
labels and the existing register-list representation. Cartesian uses the
ordinary destination/left/right register operand representation.

### Numeric arithmetic annotation

> **Since: 0.4.0**

GESA renders Move/Add/Subtract/Multiply/Divide/Power/IntegerDivide/Modulo/Remainder/Min/Max/Negate/Abs/Clamp with flag `0x40` as `mode=Numeric`.
Inline source assembly accepts an optional final operand `#numeric`, for example
`Add result, left, right, #numeric`. Other mode names are invalid; forms without the mode
retain overloaded semantics. Register read/write and initialization rules
are unchanged.

Unary forms include `Move result, value, #numeric`, `Negate result, value, #numeric` and `Abs result, value, #numeric`.
Clamp uses `Clamp result, value, minimum, maximum, #numeric`.

### Named-timer instructions

> **Since: 0.7.0** — named timers

Result-bearing sends print their nonzero flags in the order `Repeat`, `WithTags`,
`Indirect`, for example `EmitNamed r3(ok), Outbound_Beat, Args_2, r1(delay), r2(name) flags=Repeat`.
`CancelTimers` prints its destination, the key register in mode 0, and the mode
as an integer immediate (`#0` key, `#1` named, `#2` all).

### Deferred-send instructions

> **Since: 0.7.0** — deferred sends

`EmitOn` and `PublishOn` print like `EmitNamed`, with the watched register in place of the duration, the name register
only when the watch word is Named, and the watch word last: its condition name (`Change`, `Creation`, `Removal`,
`Success`, `Failure`, `Conflict`, `Result`), then `+Store`, `+Named` and `+Bound` with the bound argument index, for
example `EmitOn r2(w2), Outbound_Changed, Args_5, r6, r7, Change+Named+Bound0 flags=Repeat`.

### Transaction instructions

> **Since: 0.7.0** — transactions

The [transaction instructions](Bytecode.md#transactions) print the store name as a text
reference whose trailing comment quotes the name, for example
`TransactionStore T_Unit, r3, r4, #0, r2 flags=CheckedCast // "Unit"`. Their operands are,
in order:

| Instruction | Operands |
| --- | --- |
| `TransactionBegin` | none |
| `TransactionArithmetic` | operator, store, handle register, value register, field, and with `Element` the element register |
| `TransactionStore` | store, handle register, value register, field, with `Element` the element register, and with `CheckedCast` the uncast register |
| `TransactionVerb` | verb, then for `Append` store, handle register, value register, field and bound; for `RemoveFirst` store, handle register and field; for `SetDefaults`, `RemoveEntry` and `RemoveParts` store and register; for `RemoveStore` the store; for `Reject` the reason |
| `TransactionPath` | verb, then for `Defaults` store, path text reference and skip label; for `SetDefaults` store, path text reference, default record register list and bound; else store, handle register, without `RemoveFirst` the value register, path text reference, index register list |
| `TransactionNext` | destination register, store, end label |
| `TransactionReplace` | store, record register |
| `TransactionCommit` | with `WithHandle` the destination register, else none |
| `MakeHandle` | destination register, store, key register, and with `Element` the part register |
| `StoreBytes` | destination register, store |
| `TransactionDefaults` | store, skip label |

`Failure` prints its destination register, its [mode](Bytecode.md#failures) as `Create`, `CreateWithDetails`, `Test`, `Tag` or
`Details`, the source register and for `CreateWithDetails` the details register (*Since: Unreleased*).

The operator prints as `Add`, `Subtract`, `Scale`, `Raise` or `Lower` and the verb as
`Append`, `RemoveFirst`, `RemoveEntry`, `RemoveParts`, `RemoveStore`, `Reject` or
`SetDefaults`. The verb of `TransactionPath` prints as `Set`, `Add`, `Subtract`, `Scale`, `Raise`, `Lower`, `Append`,
`RemoveFirst`, `Defaults` or `SetDefaults`, and its comment quotes the store and the path, for example
`TransactionPath Set, T_Flow, r0(flow), r2, T_steps___name, Indexes_3 // "Flow", "steps[].name"`. A field prints as an integer immediate, or as `entry` for the whole entry
(`0xFFFF`); the bound of `Append` and of `SetDefaults` at a path prints as an integer immediate, and the reason of `Reject`
by its name (`StorageLimit`, `IndexOutOfBounds`, `TypeMismatch`, `FieldRule`, `NotOwned`).
Nonzero flags print as `flags=` with `Overwrite` on `TransactionBegin`, `WithHandle` on
`TransactionCommit`, `Iterate` on the store reads of keys, values and entries, `Element` for
flag `0x20` elsewhere, and `CheckedCast`, comma-separated in that order.
