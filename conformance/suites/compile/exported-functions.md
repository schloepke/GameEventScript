---
formatVersion: 1
suiteId: compile.exported-functions
title: Exported functions: declaration and rules
categories: [conformance]
tags: [functions, diagnostics]
---

# Exported functions: declaration and rules

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify what `export function` declares and rejects ([exported functions](../../../specs/Language.md#exported-functions)), and that `export` stays
an ordinary name elsewhere.

---

## Test: no script calls an exported function

Not a handler, a function or another exported function of the program, and not the function itself. The hint names a plain function to share.

### Case description

```yaml
gesBlock: case
id: called-by-script
kind: compileError
level: atomic
sources:
  - name: called-by-script.ges
    program: main
```

### Source code under test

```ges
module main
export function damage(_ x) be x * 2
export function again(_ x) be damage(x)
function helper(_ x) be damage(x)
on Hit(value) { emit Done(damage(value)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.exportedCall
    line: 3
    column: 31
  - phase: validate
    code: validate.exportedCall
    line: 4
    column: 25
  - phase: validate
    code: validate.exportedCall
    line: 5
    column: 27
```

---

## Test: a call with other labels names the export too

A name that only exported functions have is reported as one, whatever the labels.

### Case description

```yaml
gesBlock: case
id: called-with-other-labels
kind: compileError
level: atomic
sources:
  - name: called-with-other-labels.ges
    program: main
```

### Source code under test

```ges
module main
export function damage(amount) be amount * 2
on Hit(value) { emit Done(damage(strength: value)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.exportedCall
    line: 3
    column: 27
```

---

## Test: inline assembly calls no exported function

The call instruction follows the rule of a call.

### Case description

```yaml
gesBlock: case
id: called-in-assembly
kind: compileError
level: atomic
sources:
  - name: called-in-assembly.ges
    program: main
```

### Source code under test

```ges
module main
export function damage(_ x) be x * 2
function helper(x) {
  let y be asm {
    Call y, damage(x)
  }
  return y
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.exportedCall
    line: 5
    column: 13
```

---

## Test: an exported function shares the names of functions

A plain function of the same name and labels is a duplicate, and a predicate of the name is no function.

### Case description

```yaml
gesBlock: case
id: duplicate-of-plain
kind: compileError
level: atomic
sources:
  - name: duplicate-of-plain.ges
    program: main
```

### Source code under test

```ges
module main
function damage(_ x) be x
export function damage(_ y) be y
predicate alive(_ x) be x > 0
export function alive(x, y) be x > y
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.duplicateFunction
    line: 3
    column: 1
  - phase: validate
    code: validate.predicateFunctionConflict
    line: 5
    column: 1
```

---

## Test: only a function is exported

`export` before a predicate, a record, a constant or a handler is an error of its own, and the next declaration is read.

### Case description

```yaml
gesBlock: case
id: exports-only-functions
kind: compileError
level: atomic
sources:
  - name: exports-only-functions.ges
    program: main
```

### Source code under test

```ges
module main
export predicate alive(_ x) be x > 0
export record :Slot as { count: :Number }
export constant $limit be 3
export on Hit { }
function fine() be 1 +
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: parse
    code: parse.syntax
    line: 2
    column: 1
  - phase: parse
    code: parse.syntax
    line: 3
    column: 1
  - phase: parse
    code: parse.syntax
    line: 4
    column: 1
  - phase: parse
    code: parse.syntax
    line: 5
    column: 1
  - phase: parse
    code: parse.syntax
    line: 6
    column: 23
```

---

## Test: a transaction block is not left by return or fail

An exported function may have a transaction, whose block runs to its end.

### Case description

```yaml
gesBlock: case
id: transaction-is-not-left
kind: compileError
level: atomic
sources:
  - name: transaction-is-not-left.ges
    program: main
```

### Source code under test

```ges
module main
record :Slot as { count: :Number }
handle @Stock of :Slot with id :Number integer between 0 and 9
export function take(_ key as @Stock) {
  transaction {
    if key.count = 0 { fail #empty }
    subtract 1 from key.count
    if key.count = 5 { return 5 }
    let x be key.count when key.count > 3 otherwise fail #low
  }
  return key.count
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.forbiddenInTransaction
    line: 6
    column: 24
  - phase: validate
    code: validate.forbiddenInTransaction
    line: 8
    column: 24
  - phase: validate
    code: validate.forbiddenInTransaction
    line: 9
    column: 53
```

---

## Test: the rules of its statements hold

What a handler may not do, an exported function may not either; the labels and names of a function apply.

### Case description

```yaml
gesBlock: case
id: handler-rules-hold
kind: compileError
level: atomic
sources:
  - name: handler-rules-hold.ges
    program: main
```

### Source code under test

```ges
module main
export function twice(x, x) be x
export function shadow(_ x) {
  let x be 1
  return y
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.duplicateDefinitionParameter
    line: 2
    column: 26
  - phase: validate
    code: validate.duplicateVariable
    line: 4
    column: 3
  - phase: validate
    code: validate.unresolvedVariable
    line: 5
    column: 10
```

---

## Test: a plain function still has no effects

Neither beside an exported function nor when only that calls it.

### Case description

```yaml
gesBlock: case
id: effects-stay-forbidden
kind: compileError
level: atomic
sources:
  - name: effects-stay-forbidden.ges
    program: main
```

### Source code under test

```ges
module main
function tell(_ x) { emit Told(x) }
export function announce(_ x) be tell(x)
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 2
    column: 22
```

---

## Test: export stays a name

A variable, a parameter, a field or a function may be named `export`; it is a word only before `function` at the start of a declaration, also with line breaks between them.

### Case description

```yaml
gesBlock: case
id: names
kind: scriptApi
level: scenario
sources:
  - name: names.ges
    program: main
```

### Source code under test

```ges
module main
function export(export) be export * 2
export
function given(export) be export(export: export)
on Start {
  let export be 3
  emit Run(export: export(export: export), field: [export: 1].export)
}
on Run(export, field) { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Run", "args": [{"name": "export", "value": {"type": ":Number.int64", "value": "6"}}, {"name": "field", "value": {"type": ":Number.int64", "value": "1"}}]}
    diagnostics: []
```

---

## Test: an exported function has a binding of its own

The binding kind stands behind the functions and carries the required registers and call depth, as a handler's. The dump says what a call needs and which extensions it reaches; neither is stored.

### Case description

```yaml
gesBlock: case
id: lowering
kind: bytecodeSnapshot
level: atomic
sources:
  - name: lowering.ges
    program: main
```

### Source code under test

```ges
module exported

function half(x) be x / 2

export function damage(amount as :Number, _ armor) be amount - half(x: armor)

export function announce(x) {
  let y be :game.rank(x)
  if y > 3 { emit Ranked(y) }
  return y
}

export function delayed() { emit after 1s Ranked(1) }

on Ranked(x) { publish Seen(half(x: x)) }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: exported
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "exported"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: lowering.ges"

.segment source "lowering.ges"

module exported

function half(x) be x / 2

export function damage(amount as :Number, _ armor) be amount - half(x: armor)

export function announce(x) {
  let y be :game.rank(x)
  if y > 3 { emit Ranked(y) }
  return y
}

export function delayed() { emit after 1s Ranked(1) }

on Ranked(x) { publish Seen(half(x: x)) }

.region-end "Source: lowering.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_x:				.text "x"
T_Ranked:			.text "Ranked"
T_half:				.text "half"
T_announce:			.text "announce"
T_amount:			.text "amount"
T_5:				.text "_"
T_damage:			.text "damage"
T_delayed:			.text "delayed"
T_Seen:				.text "Seen"
T_game_rank:		.text "game.rank"
T_exported:			.text "exported"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

Args_0:				.registers [r0]
U16_1:				.u16 []
U16_2:				.u16 [4, 5]
U16_3:				.u16 [5]
Args_4:				.registers [r1]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Ranked:		.bind MessageHandler id=0 name=T_Ranked args=[T_x] entry=Ranked // "Ranked(x)"
Function_half:		.bind Function id=0 name=T_half args=[T_x] entry=function_half // "half(x)"
Export_announce:	.bind ExportedFunction id=0 name=T_announce args=[T_x] entry=export_announce // "announce(x)"
Export_damage:		.bind ExportedFunction id=1 name=T_damage args=[T_amount, T_5] entry=export_damage // "damage(amount, _)"
Export_delayed:		.bind ExportedFunction id=2 name=T_delayed args=[] entry=export_delayed // "delayed()"
Outbound_Ranked:	.bind OutboundMessage id=0 name=T_Ranked args=[T_5] // "Ranked(_)"
Outbound_Seen:		.bind OutboundMessage id=1 name=T_Seen args=[T_5] // "Seen(_)"
Extension_game_rank:	.bind ExtensionCall id=0 name=T_game_rank args=[T_5] // "game.rank(_)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "lowering.ges" 15 | on Ranked(x) { publish Seen(half(x: x)) }
Ranked:				 // handler Ranked(x)
					RegisterLocals #1
					StageRegister r0(x)
					Call r1, function_half // function half(x)
					PublishMessage Outbound_Seen, Args_4 // "Seen(_)"
					ReturnVoid

.source-line "lowering.ges" 3 | function half(x) be x / 2
function_half:		 // function half(x)
					RegisterLocals #2
					LoadInteger r1, #2
					Divide r2, r0(x), r1
					ReturnValue r2

.source-line "lowering.ges" 7 | export function announce(x) {
export_announce:	 // export function announce(x) needs a context for a send of Ranked at lowering.ges:9:14 calls :game.rank(_)
					RegisterLocals #3

.source-line "lowering.ges" 8 |   let y be :game.rank(x)
					CallExternal r1(y), Extension_game_rank, Args_0 // "game.rank(_)"

.source-line "lowering.ges" 9 |   if y > 3 { emit Ranked(y) }
					LoadInteger r2, #3
					Greater r3, r1(y), r2
					JumpIfNotTrue r3, export_announce_15
					EmitMessage Outbound_Ranked, Args_4 // "Ranked(_)"

.source-line "lowering.ges" 10 |   return y
export_announce_15:	ReturnValue r1(y)

.source-line "lowering.ges" 5 | export function damage(amount as :Number, _ armor) be amount - half(x: armor)
export_damage:		 // export function damage(amount, _) needs nothing
					RegisterLocals #2
					CastNumeric r0(amount), r0(amount)
					StageRegister r1(_)
					Call r2, function_half // function half(x)
					Subtract r3, r0(amount), r2
					ReturnValue r3

.source-line "lowering.ges" 13 | export function delayed() { emit after 1s Ranked(1) }
export_delayed:		 // export function delayed() needs a host for a delayed send of Ranked at lowering.ges:13:29
					RegisterLocals #3
					LoadInteger r0, #1, unit:second
					LoadInteger r1, #1
					EmitAfter r2, Outbound_Ranked, Args_4, r0 // "Ranked(_)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```
