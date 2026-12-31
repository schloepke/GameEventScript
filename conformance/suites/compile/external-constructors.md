---
formatVersion: 1
suiteId: compile.external-constructors
title: Constructors of external types
level: scenario
categories: [conformance]
tags: [external-types, validator]
requires:
  core: [external-types]
---

# Constructors of external types

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite owns what the compiler checks at a constructor of an external type, and that its arguments evaluate as they are written.

---

## Test: labels of the type without such a constructor

`:Box` has the constructors `(lower, upper)` and `(center, size)`. Labels that name fields but no constructor are reported at the constructor, wherever it stands.

### Case description

```yaml
gesBlock: case
id: no-such-constructor
kind: compileError
sources:
  - name: no-such-constructor.ges
    program: main
```

### Source code under test

```ges
module main
record :Area as {
  box: :Box default :Box(lower: :Point(0m, 0m), size: :Vector(1m, 1m))
  half: :Box computed by :Box(upper: box.upper)
}
function disc(size) be :Disc(center: :Point(0m, 0m))
predicate fits(box) be box = :Box(lower: box.lower)
on Start(p) {
  let none be :Box()
  let items be [:Box(lower: p, size: 1m), :Poly(points: [p]), :Box(upper: p, size: 1m)]
  let named be [a: :Box(center: p)]
  emit Done(box: :Box(lower: p, upper: p, size: p), type: :Area(box: :Box(size: p)))
  if :Box(center: p, upper: p) has value { :Box(size: p) }
  let built be asm { CreateExternalType built, :Box(lower: p, center: p) }
  let outer be :Box(lower: :Box(lower: p), upper: p)
  let stored be :HostStorage()
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 3, "column": 21}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 4, "column": 26}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Disc", "line": 6, "column": 24}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 7, "column": 30}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 9, "column": 15}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 10, "column": 17}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 10, "column": 63}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 11, "column": 20}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 12, "column": 18}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 12, "column": 70}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 13, "column": 6}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 13, "column": 44}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 14, "column": 48}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 15, "column": 28}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "HostStorage", "line": 16, "column": 17}
```

---

## Test: one mistake is reported once

A repeated, unknown or missing label is reported for itself; the constructor that would be missing because of it is not.

### Case description

```yaml
gesBlock: case
id: one-report-per-mistake
kind: compileError
sources:
  - name: one-report-per-mistake.ges
    program: main
```

### Source code under test

```ges
module main
on Start(p) {
  let twice be :Box(lower: p, lower: p)
  let wrong be :Box(lower: p, wide: p)
  let bare be :Box(p)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.duplicatePublishArgument", "symbol": "Box", "line": 3, "column": 31}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 4, "column": 16}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "Box", "line": 5, "column": 15}
```

---

## Test: written order of arguments

Arguments evaluate as they are written, whatever order the declaration has, so each draws the same number of the random sequence.

### Case description

```yaml
gesBlock: case
id: written-order
kind: scriptApi
random:
  sequence: ["1", "2", "3", "4"]
sources:
  - name: written-order.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  let declared be :Disc(center: :Point((random from 1 to 9) * 1m, 0m), radius: (random from 1 to 9) * 1m)
  let turned be :Disc(radius: (random from 1 to 9) * 1m, center: :Point((random from 1 to 9) * 1m, 0m))
  emit Done(declaredX: declared.center.x, declaredRadius: declared.radius, turnedX: turned.center.x, turnedRadius: turned.radius)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    local:
      - name: Done
        args:
          - {name: declaredX, value: {type: ":Quantity.int64", value: "1", unit: ":meter"}}
          - {name: declaredRadius, value: {type: ":Quantity.int64", value: "2", unit: ":meter"}}
          - {name: turnedX, value: {type: ":Quantity.int64", value: "4", unit: ":meter"}}
          - {name: turnedRadius, value: {type: ":Quantity.int64", value: "3", unit: ":meter"}}
```

---

## Test: written order in the program

The import and the argument names of the instruction keep the order of the first call that is written; a later call with the same labels shares the import.

### Case description

```yaml
gesBlock: case
id: written-order-program
kind: bytecodeSnapshot
sources:
  - name: written-order-program.ges
    program: main
compile:
  debugInfo: []
```

### Source code under test

```ges
module main
on Start(c, r) {
  emit Done(turned: :Disc(radius: r, center: c), declared: :Disc(center: c, radius: r))
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_c:				.text "c"
T_r:				.text "r"
T_Start:			.text "Start"
T_turned:			.text "turned"
T_declared:			.text "declared"
T_Done:				.text "Done"
T_radius:			.text "radius"
T_center:			.text "center"
T_Disc:				.text "Disc"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
U16_2:				.u16 [3, 4]
Names_3:			.texts [T_radius, T_center] // "radius", "center"
Names_4:			.texts [T_center, T_radius] // "center", "radius"
Args_5:				.registers [r2, r3]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_c, T_r] entry=Start // "Start(c, r)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_turned, T_declared] // "Done(turned, declared)"
ExternalType_Disc:	.bind ExternalType id=0 name=T_Disc args=[T_radius, T_center] // "Disc(radius, center)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Start:				 // handler Start(c, r)
					RegisterLocals #2
					StageRegister r1
					StageRegister r0
					CreateExternalType r2, ExternalType_Disc, Names_3 // "Disc(radius, center)", "radius", "center"
					StageRegister r0
					StageRegister r1
					CreateExternalType r3, ExternalType_Disc, Names_4 // "Disc(radius, center)", "center", "radius"
					EmitMessage Outbound_Done, Args_5 // "Done(turned, declared)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```
