---
formatVersion: 1
suiteId: "compile.program-dumps"
title: "Portable Program Dumps"
kind: bytecodeSnapshot
level: scenario
categories: [conformance]
tags: [portable-api, assembler]
---

# Portable Program Dumps

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the canonical, source-aware Game Event Script Assembler representation produced for compiled programs.

---

## Test: functions predicates handlers and outbound bindings have a compact portable dump

This snapshot checks the generated Game Event Script Assembler representation for “functions predicates handlers and outbound bindings have a compact portable dump”.

### Case description

```yaml
gesBlock: case
id: compact-bindings
```

### Source code under test

```ges
module binaryshape

function score(value) be value + 1
predicate high(value) be value > 3

on Start(value) {
  let rounded be floor value
  emit Done(score: score(value: value), high: value is high, rounded: rounded)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: binaryshape
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "binaryshape"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.compact-bindings.ges"

.segment source "compile.program-dumps.compact-bindings.ges"

module binaryshape

function score(value) be value + 1
predicate high(value) be value > 3

on Start(value) {
  let rounded be floor value
  emit Done(score: score(value: value), high: value is high, rounded: rounded)
}

.region-end "Source: compile.program-dumps.compact-bindings.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Start:			.text "Start"
T_high:				.text "high"
T_score:			.text "score"
T_rounded:			.text "rounded"
T_Done:				.text "Done"
T_binaryshape:		.text "binaryshape"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [3, 2, 4]
Args_3:				.registers [r2, r3, r1]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_value] entry=Start // "Start(value)"
Predicate_high:		.bind Predicate id=0 name=T_high args=[T_value] entry=predicate_high // "high(value)"
Function_score:		.bind Function id=0 name=T_score args=[T_value] entry=function_score // "score(value)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_score, T_high, T_rounded] // "Done(score, high, rounded)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.compact-bindings.ges" 6 | on Start(value) {
Start:				 // handler Start(value)
					RegisterLocals #3

.source-line "compile.program-dumps.compact-bindings.ges" 7 |   let rounded be floor value
					Floor r1(rounded), r0(value)

.source-line "compile.program-dumps.compact-bindings.ges" 8 |   emit Done(score: score(value: value), high: value is high, rounded: rounded)
					StageRegister r0(value)
					Call r2, function_score // function score(value)
					StageRegister r0(value)
					Call r3, predicate_high flags=NormalizeResultAsPredicate // predicate high(value)
					EmitMessage Outbound_Done, Args_3 // "Done(score, high, rounded)"

.source-line "compile.program-dumps.compact-bindings.ges" 6 | on Start(value) {
					ReturnVoid

.source-line "compile.program-dumps.compact-bindings.ges" 4 | predicate high(value) be value > 3
predicate_high:		 // predicate high(value)
					RegisterLocals #2
					LoadInteger r1, #3
					Greater r2, r0(value), r1
					ReturnValue r2

.source-line "compile.program-dumps.compact-bindings.ges" 3 | function score(value) be value + 1
function_score:		 // function score(value)
					RegisterLocals #2
					LoadInteger r1, #1
					Add r2, r0(value), r1
					ReturnValue r2

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: message-name handlers and embedded source use the portable dump syntax

This snapshot checks the generated Game Event Script Assembler representation for “message-name handlers and embedded source use the portable dump syntax”.

### Case description

```yaml
gesBlock: case
id: message-name-and-source
```

### Source code under test

```ges
module binarymessagenamedump

on Ping as message {
  emit Done(value: message.name)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: binarymessagenamedump
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "binarymessagenamedump"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.message-name-and-source.ges"

.segment source "compile.program-dumps.message-name-and-source.ges"

module binarymessagenamedump

on Ping as message {
  emit Done(value: message.name)
}

.region-end "Source: compile.program-dumps.message-name-and-source.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_message:			.text "message"
T_Ping:				.text "Ping"
T_value:			.text "value"
T_Done:				.text "Done"
T_name:				.text "name"
T_binarymessagenamedump:	.text "binarymessagenamedump"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [2]
Args_3:				.registers [r1]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Ping:		.bind MessageNameHandler id=0 name=T_Ping args=[T_message] entry=Ping // "Ping as message"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_value] // "Done(value)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.message-name-and-source.ges" 3 | on Ping as message {
Ping:				 // handler Ping as message
					RegisterLocals #1
					Cast r0(message), r0(message), Message

.source-line "compile.program-dumps.message-name-and-source.ges" 4 |   emit Done(value: message.name)
					MemberAccess r1, T_name, r0(message) // "name"
					EmitMessage Outbound_Done, Args_3 // "Done(value)"

.source-line "compile.program-dumps.message-name-and-source.ges" 3 | on Ping as message {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: parse-literal

This snapshot checks the dedicated literal-reading instruction and its register operands without optional source metadata.

### Case description

```yaml
gesBlock: case
id: parse-literal
compile:
  debugInfo: []
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse value) }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: parsefixture
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "parsefixture"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Start:			.text "Start"
T_Done:				.text "Done"
T_parsefixture:		.text "parsefixture"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
Args_2:				.registers [r1]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_value] entry=Start // "Start(value)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_value] // "Done(value)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Start:				 // handler Start(value)
					RegisterLocals #1
					ParseLiteral r1, r0
					EmitMessage Outbound_Done, Args_2 // "Done(value)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: parse-literal-strict

This snapshot checks that `parse strict` lowers to the same literal-reading instruction with the Strict mode annotation.

### Case description

```yaml
gesBlock: case
id: parse-literal-strict
compile:
  debugInfo: []
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse strict value) }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: parsefixture
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "parsefixture"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Start:			.text "Start"
T_Done:				.text "Done"
T_parsefixture:		.text "parsefixture"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
Args_2:				.registers [r1]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_value] entry=Start // "Start(value)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_value] // "Done(value)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Start:				 // handler Start(value)
					RegisterLocals #1
					ParseLiteral r1, r0 mode=Strict
					EmitMessage Outbound_Done, Args_2 // "Done(value)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: floating immediates use portable exponent spelling

This snapshot covers positive and negative scientific exponents in Number operands.

### Case description

```yaml
gesBlock: case
id: float-exponents
kind: programBinary
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-gesa-float-exponents
  resourceId: gesb-v1.gesa-float-exponents
  relativePath: GesbV1/gesa-float-exponents.gesb
  sha256: 5CDD1E4C6AFFA0FF76CCF17AC09B715368673F1D846F6F09F1921CED0164A57A
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module gesadump.floatexponents

on Start {
  emit Done(small: 0.00001, large: 100000000000000000000.0, negativeSmall: '-0.00001' as :Number, negativeLarge: '-1e20' as :Number)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 5CDD1E4C6AFFA0FF76CCF17AC09B715368673F1D846F6F09F1921CED0164A57A
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: gesadump.floatexponents
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "gesadump.floatexponents"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_Start:			.text "Start"
T_small:			.text "small"
T_large:			.text "large"
T_negativeSmall:	.text "negativeSmall"
T_negativeLarge:	.text "negativeLarge"
T_Done:				.text "Done"
T_gesadump_floatexponents:	.text "gesadump.floatexponents"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 []
U16_1:				.u16 [1, 2, 3, 4]
Args_2:				.registers [r0, r1, r2, r3]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[] entry=Start // "Start()"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_small, T_large, T_negativeSmall, T_negativeLarge] // "Done(small, large, negativeSmall, negativeLarge)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Start:				 // handler Start()
					RegisterLocals #4
					LoadFloat r0, #1e-5
					LoadFloat r1, #1e20
					LoadFloat r2, #-1e-5
					LoadFloat r3, #-1e20
					EmitMessage Outbound_Done, Args_2 // "Done(small, large, negativeSmall, negativeLarge)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: floating immediates share decimal and scientific boundaries

This snapshot uses Percentage ratios to retain Binary64 operands even for integral values and zero.

### Case description

```yaml
gesBlock: case
id: float-notation-boundaries
kind: programBinary
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-gesa-float-notation-boundaries
  resourceId: gesb-v1.gesa-float-notation-boundaries
  relativePath: GesbV1/gesa-float-notation-boundaries.gesb
  sha256: 412BB3C67B01BFB20F20C5CB38CE1BD1CAFEC9F898E905A2A9AE73794D45F2CA
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module gesadump.floatnotationboundaries

on Start {
  emit Done(belowLower: 0.009999999999999999%, lower: 0.01%, belowUpper: 999999999999999800%, upper: 1000000000000000000%, aboveUpper: 1000000000000000200%, negativeUpper: -1000000000000000000%, zero: 0%, negativeZero: -0%, fraction: 12.5%)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 412BB3C67B01BFB20F20C5CB38CE1BD1CAFEC9F898E905A2A9AE73794D45F2CA
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: gesadump.floatnotationboundaries
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "gesadump.floatnotationboundaries"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_Start:			.text "Start"
T_belowLower:		.text "belowLower"
T_lower:			.text "lower"
T_belowUpper:		.text "belowUpper"
T_upper:			.text "upper"
T_aboveUpper:		.text "aboveUpper"
T_negativeUpper:	.text "negativeUpper"
T_zero:				.text "zero"
T_negativeZero:		.text "negativeZero"
T_fraction:			.text "fraction"
T_Done:				.text "Done"
T_gesadump_floatnotationboundaries:	.text "gesadump.floatnotationboundaries"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 []
U16_1:				.u16 [1, 2, 3, 4, 5, 6, 7, 8, 9]
Args_2:				.registers [r0, r1, r2, r3, r4, r6, r5, r8, r7]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[] entry=Start // "Start()"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_belowLower, T_lower, T_belowUpper, T_upper, T_aboveUpper, T_negativeUpper, T_zero, T_negativeZero, T_fraction] // "Done(belowLower, lower, belowUpper, upper, aboveUpper, negativeUpper, zero, negativeZero, fraction)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Start:				 // handler Start()
					RegisterLocals #9
					LoadPercentage r0, #9.999999999999999e-5
					LoadPercentage r1, #0.0001
					LoadPercentage r2, #9999999999999998
					LoadPercentage r3, #1e16
					LoadPercentage r4, #1.0000000000000002e16
					LoadPercentage r5, #1e16
					Negate r6, r5
					LoadPercentage r5, #0
					LoadPercentage r7, #0
					Negate r8, r7
					LoadPercentage r7, #0.125
					EmitMessage Outbound_Done, Args_2 // "Done(belowLower, lower, belowUpper, upper, aboveUpper, negativeUpper, zero, negativeZero, fraction)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: floating immediates preserve subnormal normal and infinite values

This snapshot covers the smallest subnormal, the normal/subnormal boundary, the largest finite value and positive infinity.

### Case description

```yaml
gesBlock: case
id: float-extremes
kind: programBinary
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-gesa-float-extremes
  resourceId: gesb-v1.gesa-float-extremes
  relativePath: GesbV1/gesa-float-extremes.gesb
  sha256: FFC414931C843F37A821798E4A9A4FBF92517E9A2B6A445B9CA1D1B3C5D1E107
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module gesadump.floatextremes

on Start {
  emit Done(least: 0.000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000005, subnormal: 0.00000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000002225073858507201, normal: 0.000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000022250738585072014, greatest: 179769313486231570000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0, positiveInfinity: infinity)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: FFC414931C843F37A821798E4A9A4FBF92517E9A2B6A445B9CA1D1B3C5D1E107
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: gesadump.floatextremes
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "gesadump.floatextremes"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_Start:			.text "Start"
T_least:			.text "least"
T_subnormal:		.text "subnormal"
T_normal:			.text "normal"
T_greatest:			.text "greatest"
T_positiveInfinity:	.text "positiveInfinity"
T_Done:				.text "Done"
T_gesadump_floatextremes:	.text "gesadump.floatextremes"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 []
U16_1:				.u16 [1, 2, 3, 4, 5]
Args_2:				.registers [r0, r1, r2, r3, r4]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[] entry=Start // "Start()"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_least, T_subnormal, T_normal, T_greatest, T_positiveInfinity] // "Done(least, subnormal, normal, greatest, positiveInfinity)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Start:				 // handler Start()
					RegisterLocals #5
					LoadFloat r0, #5e-324
					LoadFloat r1, #2.225073858507201e-308
					LoadFloat r2, #2.2250738585072014e-308
					LoadFloat r3, #1.7976931348623157e308
					LoadFloat r4, #Infinity
					EmitMessage Outbound_Done, Args_2 // "Done(least, subnormal, normal, greatest, positiveInfinity)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: staged floating immediates follow the same canonical spelling

This snapshot checks float and Percentage operands staged for a function call.

### Case description

```yaml
gesBlock: case
id: float-staging
kind: programBinary
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-gesa-float-staging
  resourceId: gesb-v1.gesa-float-staging
  relativePath: GesbV1/gesa-float-staging.gesb
  sha256: B139194C7246C3EB790F587FAE6ADAAF638C4C8A34BB786B0EE9FED32D06DDD0
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module gesadump.floatstaging

function identity(_ value) be value

on Start {
  emit Done(small: identity(0.00001), large: identity(100000000000000000000.0), percentage: identity(1000000000000000000%))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: B139194C7246C3EB790F587FAE6ADAAF638C4C8A34BB786B0EE9FED32D06DDD0
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: gesadump.floatstaging
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "gesadump.floatstaging"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_Start:			.text "Start"
T_1:				.text "_"
T_identity:			.text "identity"
T_small:			.text "small"
T_large:			.text "large"
T_percentage:		.text "percentage"
T_Done:				.text "Done"
T_gesadump_floatstaging:	.text "gesadump.floatstaging"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 []
U16_1:				.u16 [1]
U16_2:				.u16 [3, 4, 5]
Args_3:				.registers [r0, r1, r2]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[] entry=Start // "Start()"
Function_identity:	.bind Function id=0 name=T_identity args=[T_1] entry=function_identity // "identity(_)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_small, T_large, T_percentage] // "Done(small, large, percentage)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Start:				 // handler Start()
					RegisterLocals #3
					StageFloat #1e-5
					Call r0, function_identity // function identity(_)
					StageFloat #1e20
					Call r1, function_identity // function identity(_)
					StagePercentage #1e16
					Call r2, function_identity // function identity(_)
					EmitMessage Outbound_Done, Args_3 // "Done(small, large, percentage)"
					ReturnVoid

function_identity:	 // function identity(_)
					RegisterLocals #0
					ReturnValue r0

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: native compilation uses canonical floating immediates

This snapshot verifies the source compiler and dumper together for small and large Number literals; the fixture-backed cases above isolate all remaining operand forms from compiler optimization choices.

### Case description

```yaml
gesBlock: case
id: float-source
compile:
  debugInfo: []
  binaryRoundTrip: true
```

### Source code under test

```ges
module gesadump.source

on Start {
  emit Done(small: 0.00001, large: 100000000000000000000.0)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: gesadump.source
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "gesadump.source"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_Start:			.text "Start"
T_small:			.text "small"
T_large:			.text "large"
T_Done:				.text "Done"
T_gesadump_source:	.text "gesadump.source"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 []
U16_1:				.u16 [1, 2]
Args_2:				.registers [r0, r1]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[] entry=Start // "Start()"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_small, T_large] // "Done(small, large)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Start:				 // handler Start()
					RegisterLocals #2
					LoadFloat r0, #1e-5
					LoadFloat r1, #1e20
					EmitMessage Outbound_Done, Args_2 // "Done(small, large)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: Result-bearing and delayed sends use flag-dependent operands

This snapshot verifies all four result-bearing opcodes alongside unchanged statement sends.

### Case description

```yaml
gesBlock: case
id: result-send-layouts
```

### Source code under test

```ges
module resultlayout
on Start(message, delay, tags) {
  let a be emit Ping(value: 1)
  let b be publish message with tags
  let c be emit after delay Ping(value: 2) with tags
  let d be publish after delay message
  emit Done(a: a, b: b, c: c, d: d)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: resultlayout
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "resultlayout"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.result-send-layouts.ges"

.segment source "compile.program-dumps.result-send-layouts.ges"

module resultlayout
on Start(message, delay, tags) {
  let a be emit Ping(value: 1)
  let b be publish message with tags
  let c be emit after delay Ping(value: 2) with tags
  let d be publish after delay message
  emit Done(a: a, b: b, c: c, d: d)
}

.region-end "Source: compile.program-dumps.result-send-layouts.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_message:			.text "message"
T_delay:			.text "delay"
T_tags:				.text "tags"
T_Start:			.text "Start"
T_value:			.text "value"
T_Ping:				.text "Ping"
T_a:				.text "a"
T_b:				.text "b"
T_c:				.text "c"
T_d:				.text "d"
T_Done:				.text "Done"
T_resultlayout:		.text "resultlayout"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1, 2]
U16_1:				.u16 []
U16_2:				.u16 [4]
U16_3:				.u16 [6, 7, 8, 9]
Args_4:				.registers [r7]
Tags_5:				.registers [r2]
Args_6:				.registers [r3, r4, r5, r6]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_message, T_delay, T_tags] entry=Start // "Start(message, delay, tags)"
Outbound_Ping:		.bind OutboundMessage id=0 name=T_Ping args=[T_value] // "Ping(value)"
Outbound_Done:		.bind OutboundMessage id=1 name=T_Done args=[T_a, T_b, T_c, T_d] // "Done(a, b, c, d)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.result-send-layouts.ges" 2 | on Start(message, delay, tags) {
Start:				 // handler Start(message, delay, tags)
					RegisterLocals #5

.source-line "compile.program-dumps.result-send-layouts.ges" 3 |   let a be emit Ping(value: 1)
					LoadInteger r7, #1
					EmitInstant r3(a), Outbound_Ping, Args_4 // "Ping(value)"

.source-line "compile.program-dumps.result-send-layouts.ges" 4 |   let b be publish message with tags
					PublishInstant r4(b), r0(message), Tags_5 flags=WithTags, Indirect

.source-line "compile.program-dumps.result-send-layouts.ges" 5 |   let c be emit after delay Ping(value: 2) with tags
					LoadInteger r7, #2
					EmitAfter r5(c), Outbound_Ping, Args_4, Tags_5, r1(delay) flags=WithTags // "Ping(value)"

.source-line "compile.program-dumps.result-send-layouts.ges" 6 |   let d be publish after delay message
					PublishAfter r6(d), r0(message), r1(delay) flags=Indirect

.source-line "compile.program-dumps.result-send-layouts.ges" 7 |   emit Done(a: a, b: b, c: c, d: d)
					EmitMessage Outbound_Done, Args_6 // "Done(a, b, c, d)"

.source-line "compile.program-dumps.result-send-layouts.ges" 2 | on Start(message, delay, tags) {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: explicit-data-opcodes

This case checks: Pins constructor argument labels and both split modes in portable GESA.

### Case description

```yaml
gesBlock: case
id: explicit-data-opcodes
compile:
  debugInfo: []
```

### Source code under test

```ges
module dataforms
on Start(value) {
  let range be :Range(1, 3)
  let data be :Record("Hit", [amount: value])
  emit Done(range: range, data: data, parts: value[:split on ","], words: value[:split on whitespace])
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: dataforms
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "dataforms"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Start:			.text "Start"
T_range:			.text "range"
T_data:				.text "data"
T_parts:			.text "parts"
T_words:			.text "words"
T_Done:				.text "Done"
T_7:				.text "_"
T_Hit:				.text "Hit"
T_amount:			.text "amount"
T_record:			.text "record"
T_11:				.text ","
T_dataforms:		.text "dataforms"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [2, 3, 4, 5]
Args_3:				.registers [r3, r4]
Names_4:			.texts [T_7, T_7] // "_", "_"
Keys_5:				.texts [T_amount] // "amount"
Args_6:				.registers [r1, r2, r4, r3]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_value] entry=Start // "Start(value)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_range, T_data, T_parts, T_words] // "Done(range, data, parts, words)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Start:				 // handler Start(value)
					RegisterLocals #4
					LoadInteger r3, #1
					LoadInteger r4, #3
					ConstructData r1, T_range, Args_3, Names_4 // "range", "_", "_"
					LoadText r3, T_Hit // "Hit"
					StageRegister r0
					CreateMap r4, Keys_5 // "amount"
					ConstructData r2, T_record, Args_3, Names_4 // "record", "_", "_"
					LoadText r3, T_11 // ","
					SplitText r4, r0, r3, #0
					SplitText r3, r0, r0, #1
					EmitMessage Outbound_Done, Args_6 // "Done(range, data, parts, words)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: constant keys branch inversions and short circuit expressions use compact code

This snapshot covers constant Text keys, collection type guards, nested short-circuit
expressions, and source attribution at constant use sites.

### Case description

```yaml
gesBlock: case
id: optimized-access-and-branches
```

### Source code under test

```ges
module parity
constant $limit be 7
on Start(items, a, b) {
    let sorted be items[:order by item => item descending]
    let grouped be sorted[:group by item => item]
    let value be grouped["red"][:count]
    if a or b or value > $limit { emit Done(value) }
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: parity
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "parity"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.optimized-access-and-branches.ges"

.segment source "compile.program-dumps.optimized-access-and-branches.ges"

module parity
constant $limit be 7
on Start(items, a, b) {
    let sorted be items[:order by item => item descending]
    let grouped be sorted[:group by item => item]
    let value be grouped["red"][:count]
    if a or b or value > $limit { emit Done(value) }
}

.region-end "Source: compile.program-dumps.optimized-access-and-branches.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_items:			.text "items"
T_a:				.text "a"
T_b:				.text "b"
T_Start:			.text "Start"
T_4:				.text "_"
T_Done:				.text "Done"
T_red:				.text "red"
T_parity:			.text "parity"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1, 2]
U16_1:				.u16 []
U16_2:				.u16 [4]
Args_3:				.registers [r5]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_items, T_a, T_b] entry=Start // "Start(items, a, b)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_4] // "Done(_)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.optimized-access-and-branches.ges" 3 | on Start(items, a, b) {
Start:				 // handler Start(items, a, b)
					RegisterLocals #7

.source-line "compile.program-dumps.optimized-access-and-branches.ges" 4 |     let sorted be items[:order by item => item descending]
					CheckType r6, r0(items), List
					JumpIfNotTrue r6, Start_11
					IteratorCreateOrJump r6, r0(items), Start_11
					OrderBuilderCreate r7
Start_5:			IteratorNext r8, r6, Start_8
					OrderBuilderAdd r7, r8, r8
					Jump Start_5
Start_8:			IteratorClose r6
					OrderBuilderFinishDescending r3(sorted), r7
					Jump Start_12
Start_11:			LoadNothing r3(sorted)

.source-line "compile.program-dumps.optimized-access-and-branches.ges" 5 |     let grouped be sorted[:group by item => item]
Start_12:			CheckType r6, r3(sorted), List
					JumpIfTrue r6, Start_18
					CheckType r6, r3(sorted), Map
					JumpIfTrue r6, Start_18
					CheckType r6, r3(sorted), Custom
					JumpIfNotTrue r6, Start_26
Start_18:			IteratorCreateOrJump r6, r3(sorted), Start_26
					GroupBuilderCreate r7
Start_20:			IteratorNext r8, r6, Start_23
					GroupBuilderAdd r7, r8, r8
					Jump Start_20
Start_23:			IteratorClose r6
					GroupBuilderFinish r4(grouped), r7
					Jump Start_27
Start_26:			LoadNothing r4(grouped)

.source-line "compile.program-dumps.optimized-access-and-branches.ges" 6 |     let value be grouped["red"][:count]
Start_27:			MemberAccess r6, T_red, r4(grouped) // "red"
					Count r5(value), r6

.source-line "compile.program-dumps.optimized-access-and-branches.ges" 7 |     if a or b or value > $limit { emit Done(value) }
					Or r6, r1(a), r1(a)
					JumpIfTrue r1(a), Start_32
					Or r6, r1(a), r2(b)
Start_32:			Or r7, r6, r6
					JumpIfTrue r6, Start_37
					LoadInteger r8, #7
					Greater r9, r5(value), r8
					Or r7, r6, r9
Start_37:			JumpIfNotTrue r7, Start_39
					EmitMessage Outbound_Done, Args_3 // "Done(_)"

.source-line "compile.program-dumps.optimized-access-and-branches.ges" 3 | on Start(items, a, b) {
Start_39:			ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: named constants fold at their use site

This snapshot verifies that named scalar constants fold to one integer load. Source attribution stays on the use site after a binary roundtrip, with no runtime multiplication or Cartesian dispatch.

### Case description

```yaml
gesBlock: case
id: named-constant-folding
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
module constantfolding
constant $rounds be 48
constant $items be 128
on Main() {
  let count be $rounds * $items
  emit Done(count)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: constantfolding
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "constantfolding"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.named-constant-folding.ges"

.segment source "compile.program-dumps.named-constant-folding.ges"

module constantfolding
constant $rounds be 48
constant $items be 128
on Main() {
  let count be $rounds * $items
  emit Done(count)
}

.region-end "Source: compile.program-dumps.named-constant-folding.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_Main:				.text "Main"
T_1:				.text "_"
T_Done:				.text "Done"
T_constantfolding:	.text "constantfolding"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 []
U16_1:				.u16 [1]
Args_2:				.registers [r0]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Main:		.bind MessageHandler id=0 name=T_Main args=[] entry=Main // "Main()"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_1] // "Done(_)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.named-constant-folding.ges" 4 | on Main() {
Main:				 // handler Main()
					RegisterLocals #1

.source-line "compile.program-dumps.named-constant-folding.ges" 5 |   let count be $rounds * $items
					LoadInteger r0(count), #6144

.source-line "compile.program-dumps.named-constant-folding.ges" 6 |   emit Done(count)
					EmitMessage Outbound_Done, Args_2 // "Done(_)"

.source-line "compile.program-dumps.named-constant-folding.ges" 4 | on Main() {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: named scalar constants avoid Cartesian dispatch

This snapshot verifies that a named scalar factor on either side of a dynamic operand needs only Multiply, without list checks or Cartesian dispatch. The binary roundtrip retains use-site source attribution.

### Case description

```yaml
gesBlock: case
id: named-scalar-multiply
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
module constantscalar
constant $factor be 48
on Main(value) {
  emit Done($factor * value, value * $factor)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: constantscalar
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "constantscalar"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.named-scalar-multiply.ges"

.segment source "compile.program-dumps.named-scalar-multiply.ges"

module constantscalar
constant $factor be 48
on Main(value) {
  emit Done($factor * value, value * $factor)
}

.region-end "Source: compile.program-dumps.named-scalar-multiply.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Main:				.text "Main"
T_2:				.text "_"
T_Done:				.text "Done"
T_constantscalar:	.text "constantscalar"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [2, 2]
Args_3:				.registers [r2, r3]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Main:		.bind MessageHandler id=0 name=T_Main args=[T_value] entry=Main // "Main(value)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_2, T_2] // "Done(_, _)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.named-scalar-multiply.ges" 3 | on Main(value) {
Main:				 // handler Main(value)
					RegisterLocals #3

.source-line "compile.program-dumps.named-scalar-multiply.ges" 4 |   emit Done($factor * value, value * $factor)
					LoadInteger r1, #48
					Multiply r2, r1, r0(value)
					LoadInteger r1, #48
					Multiply r3, r0(value), r1
					EmitMessage Outbound_Done, Args_3 // "Done(_, _)"

.source-line "compile.program-dumps.named-scalar-multiply.ges" 3 | on Main(value) {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: underscore names keep their labels in the dump

This snapshot checks the labels of a Record, handler and outbound message whose names contain underscores.

### Case description

```yaml
gesBlock: case
id: underscore-names
```

### Source code under test

```ges
module underscorenames

record :Unit_Mount as {
  slot: :Number
}

on Unit_Fire(x) {
  emit Hit_Now(y: :Unit_Mount(slot: x))
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: underscorenames
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "underscorenames"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.underscore-names.ges"

.segment source "compile.program-dumps.underscore-names.ges"

module underscorenames

record :Unit_Mount as {
  slot: :Number
}

on Unit_Fire(x) {
  emit Hit_Now(y: :Unit_Mount(slot: x))
}

.region-end "Source: compile.program-dumps.underscore-names.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_x:				.text "x"
T_Unit_Fire:		.text "Unit_Fire"
T_slot:				.text "slot"
T_Unit_Mount:		.text "Unit_Mount"
T_y:				.text "y"
T_Hit_Now:			.text "Hit_Now"
T_underscorenames:	.text "underscorenames"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
Keys_2:				.texts [T_slot] // "slot"
U16_3:				.u16 [4]
Args_4:				.registers [r1]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Unit_Fire:	.bind MessageHandler id=0 name=T_Unit_Fire args=[T_x] entry=Unit_Fire // "Unit_Fire(x)"
Record_Unit_Mount:	.bind Record id=0 name=T_Unit_Mount args=[T_slot] entry=record_Unit_Mount // "Unit_Mount(slot)"
Outbound_Hit_Now:	.bind OutboundMessage id=0 name=T_Hit_Now args=[T_y] // "Hit_Now(y)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.underscore-names.ges" 7 | on Unit_Fire(x) {
Unit_Fire:			 // handler Unit_Fire(x)
					RegisterLocals #1

.source-line "compile.program-dumps.underscore-names.ges" 8 |   emit Hit_Now(y: :Unit_Mount(slot: x))
					StageRegister r0(x)
					CreateRecord r1, Record_Unit_Mount // "Unit_Mount(slot)"
					EmitMessage Outbound_Hit_Now, Args_4 // "Hit_Now(y)"

.source-line "compile.program-dumps.underscore-names.ges" 7 | on Unit_Fire(x) {
					ReturnVoid

.source-line "compile.program-dumps.underscore-names.ges" 3 | record :Unit_Mount as {
record_Unit_Mount:	 // record Unit_Mount(slot)
					RegisterLocals #2

.source-line "compile.program-dumps.underscore-names.ges" 4 |   slot: :Number
					CastNumeric r0(slot), r0(slot)

.source-line "compile.program-dumps.underscore-names.ges" 3 | record :Unit_Mount as {
					StageRegister r0(slot)
					CreateMap r1, Keys_2 // "slot"
					CreateRecordValue r2, r1, T_Unit_Mount // "Unit_Mount"
					ReturnValue r2

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: spatial creation start forms

This snapshot checks the `ImmediateX` value of each positional and labeled spatial form.

### Case description

```yaml
gesBlock: case
id: spatial-start-forms
```

### Source code under test

```ges
module spatialforms

on Start(value) {
  emit Done(a: :Vector(value, 1), b: :Vector(x: value, y: 1), c: :Point(y: value), d: :Point(z: value))
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: spatialforms
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "spatialforms"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.spatial-start-forms.ges"

.segment source "compile.program-dumps.spatial-start-forms.ges"

module spatialforms

on Start(value) {
  emit Done(a: :Vector(value, 1), b: :Vector(x: value, y: 1), c: :Point(y: value), d: :Point(z: value))
}

.region-end "Source: compile.program-dumps.spatial-start-forms.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Start:			.text "Start"
T_a:				.text "a"
T_b:				.text "b"
T_c:				.text "c"
T_d:				.text "d"
T_Done:				.text "Done"
T_spatialforms:		.text "spatialforms"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [2, 3, 4, 5]
Args_3:				.registers [r1, r2, r3, r4]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_value] entry=Start // "Start(value)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_a, T_b, T_c, T_d] // "Done(a, b, c, d)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.spatial-start-forms.ges" 3 | on Start(value) {
Start:				 // handler Start(value)
					RegisterLocals #4

.source-line "compile.program-dumps.spatial-start-forms.ges" 4 |   emit Done(a: :Vector(value, 1), b: :Vector(x: value, y: 1), c: :Point(y: value), d: :Point(z: value))
					StageRegister r0(value)
					StageInteger #1
					CreateVector r1, #0
					StageRegister r0(value)
					StageInteger #1
					CreateVector r2, #3
					StageRegister r0(value)
					CreatePoint r3, #1
					StageRegister r0(value)
					CreatePoint r4, #2
					EmitMessage Outbound_Done, Args_3 // "Done(a, b, c, d)"

.source-line "compile.program-dumps.spatial-start-forms.ges" 3 | on Start(value) {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: tag alternatives appear as groups in the bind dump

This snapshot checks that a handler's `|` groups appear as `tagAlternatives` between its required and excluded tags and in the signature comment, after repeated tags, repeated groups and groups containing another are dropped.

### Case description

```yaml
gesBlock: case
id: tag-alternatives
```

### Source code under test

```ges
module tagalternativesdump

on Probe(value) matching #front, #lidar | #ultrasonic, #rear | #side without #stale {
  emit Seen(value: value)
}

on Probe as probe matching #lidar | #ultrasonic | #lidar, #rear | #ultrasonic | #lidar, #ultrasonic | #lidar {
  emit Any(value: probe.name)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: tagalternativesdump
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "tagalternativesdump"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.tag-alternatives.ges"

.segment source "compile.program-dumps.tag-alternatives.ges"

module tagalternativesdump

on Probe(value) matching #front, #lidar | #ultrasonic, #rear | #side without #stale {
  emit Seen(value: value)
}

on Probe as probe matching #lidar | #ultrasonic | #lidar, #rear | #ultrasonic | #lidar, #ultrasonic | #lidar {
  emit Any(value: probe.name)
}

.region-end "Source: compile.program-dumps.tag-alternatives.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_front:			.text "front"
T_stale:			.text "stale"
T_lidar:			.text "lidar"
T_ultrasonic:		.text "ultrasonic"
T_rear:				.text "rear"
T_side:				.text "side"
T_Probe:			.text "Probe"
T_message:			.text "message"
T_Seen:				.text "Seen"
T_Any:				.text "Any"
T_name:				.text "name"
T_tagalternativesdump:	.text "tagalternativesdump"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

Args_0:				.registers [r0]
Args_1:				.registers [r1]
U16_2:				.u16 [2]
U16_3:				.u16 [2, 3, 4, 2, 5, 6]
U16_4:				.u16 [8]
U16_5:				.u16 []
U16_6:				.u16 [2, 3, 4]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Probe:		.bind MessageHandler id=0 name=T_Probe args=[T_value] entry=Probe requiredTags=[T_front] tagAlternatives=[[T_lidar, T_ultrasonic], [T_rear, T_side]] excludedTags=[T_stale] // "Probe(value) matching #front, #lidar | #ultrasonic, #rear | #side without #stale"
Handler_Probe_2:	.bind MessageNameHandler id=1 name=T_Probe args=[T_message] entry=Probe_1 tagAlternatives=[[T_lidar, T_ultrasonic]] // "Probe as message matching #lidar | #ultrasonic"
Outbound_Seen:		.bind OutboundMessage id=0 name=T_Seen args=[T_value] // "Seen(value)"
Outbound_Any:		.bind OutboundMessage id=1 name=T_Any args=[T_value] // "Any(value)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.tag-alternatives.ges" 3 | on Probe(value) matching #front, #lidar | #ultrasonic, #rear | #side without #stale {
Probe:				 // handler Probe(value)
					RegisterLocals #0

.source-line "compile.program-dumps.tag-alternatives.ges" 4 |   emit Seen(value: value)
					EmitMessage Outbound_Seen, Args_0 // "Seen(value)"

.source-line "compile.program-dumps.tag-alternatives.ges" 3 | on Probe(value) matching #front, #lidar | #ultrasonic, #rear | #side without #stale {
					ReturnVoid

.source-line "compile.program-dumps.tag-alternatives.ges" 7 | on Probe as probe matching #lidar | #ultrasonic | #lidar, #rear | #ultrasonic | #lidar, #ultrasonic | #lidar {
Probe_1:			 // handler Probe as message
					RegisterLocals #1
					Cast r0(probe), r0(probe), Message

.source-line "compile.program-dumps.tag-alternatives.ges" 8 |   emit Any(value: probe.name)
					MemberAccess r1, T_name, r0(probe) // "name"
					EmitMessage Outbound_Any, Args_1 // "Any(value)"

.source-line "compile.program-dumps.tag-alternatives.ges" 7 | on Probe as probe matching #lidar | #ultrasonic | #lidar, #rear | #ultrasonic | #lidar, #ultrasonic | #lidar {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: nested extension names appear as whole paths

This snapshot checks that the dump writes the whole path of an extension function, in the text segment, in the bind segment and as operand of a call.

### Case description

```yaml
gesBlock: case
id: nested-extension-names
```

### Source code under test

```ges
module nestedextensionsdump

on Probe(value) {
  let assembled be asm {
    CallExternal assembled, :test.nested.echo(value)
  }
  emit Seen(value: :test.nested.echo(value), tested: value is :nav.core.isNorth, truth: :test.nested.deep.truth, assembled)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: nestedextensionsdump
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "nestedextensionsdump"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: compile.program-dumps.nested-extension-names.ges"

.segment source "compile.program-dumps.nested-extension-names.ges"

module nestedextensionsdump

on Probe(value) {
  let assembled be asm {
    CallExternal assembled, :test.nested.echo(value)
  }
  emit Seen(value: :test.nested.echo(value), tested: value is :nav.core.isNorth, truth: :test.nested.deep.truth, assembled)
}

.region-end "Source: compile.program-dumps.nested-extension-names.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Probe:			.text "Probe"
T_tested:			.text "tested"
T_truth:			.text "truth"
T_4:				.text "_"
T_Seen:				.text "Seen"
T_test_nested_echo:	.text "test.nested.echo"
T_nav_core_isNorth:	.text "nav.core.isNorth"
T_test_nested_deep_truth:	.text "test.nested.deep.truth"
T_nestedextensionsdump:	.text "nestedextensionsdump"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

Args_0:				.registers [r0]
Args_1:				.registers []
U16_2:				.u16 [0, 2, 3, 4]
U16_3:				.u16 [4]
Args_4:				.registers [r2, r3, r4, r1]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Probe:		.bind MessageHandler id=0 name=T_Probe args=[T_value] entry=Probe // "Probe(value)"
Outbound_Seen:		.bind OutboundMessage id=0 name=T_Seen args=[T_value, T_tested, T_truth, T_4] // "Seen(value, tested, truth, _)"
Extension_test_nested_echo:	.bind ExtensionCall id=0 name=T_test_nested_echo args=[T_4] // "test.nested.echo(_)"
Extension_nav_core_isNorth:	.bind ExtensionCall id=1 name=T_nav_core_isNorth args=[T_4] // "nav.core.isNorth(_)"
Extension_test_nested_deep_truth:	.bind ExtensionCall id=2 name=T_test_nested_deep_truth args=[] // "test.nested.deep.truth()"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "compile.program-dumps.nested-extension-names.ges" 3 | on Probe(value) {
Probe:				 // handler Probe(value)
					RegisterLocals #4

.source-line "compile.program-dumps.nested-extension-names.ges" 5 |     CallExternal assembled, :test.nested.echo(value)
					CallExternal r1(assembled), Extension_test_nested_echo, Args_0 // "test.nested.echo(_)"

.source-line "compile.program-dumps.nested-extension-names.ges" 7 |   emit Seen(value: :test.nested.echo(value), tested: value is :nav.core.isNorth, truth: :test.nested.deep.truth, assembled)
					CallExternal r2, Extension_test_nested_echo, Args_0 // "test.nested.echo(_)"
					CallExternal r3, Extension_nav_core_isNorth, Args_0 flags=NormalizeResultAsPredicate // "nav.core.isNorth(_)"
					CallExternal r4, Extension_test_nested_deep_truth, Args_1 // "test.nested.deep.truth()"
					EmitMessage Outbound_Seen, Args_4 // "Seen(value, tested, truth, _)"

.source-line "compile.program-dumps.nested-extension-names.ges" 3 | on Probe(value) {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: declared-casts

This snapshot checks that the casts of declared types carry `KeepFailure` where their type gives a value for `nothing`, and that a cast written with `as` does not.

### Case description

```yaml
gesBlock: case
id: declared-casts
compile:
  debugInfo: []
```

### Source code under test

```ges
module keeping
record :Kept as { name: :Text, many: :List(:Boolean) max 2, size: :Number }
function label(_ x as :Text) be x
on Go(x, flag as :Boolean) { emit Done(kept: label(x), cast: x as :Text, built: :Kept(name: x, many: [flag], size: x)) }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: keeping
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "keeping"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_x:				.text "x"
T_flag:				.text "flag"
T_Go:				.text "Go"
T_name:				.text "name"
T_many:				.text "many"
T_size:				.text "size"
T_Kept:				.text "Kept"
T_7:				.text "_"
T_label:			.text "label"
T_kept:				.text "kept"
T_cast:				.text "cast"
T_built:			.text "built"
T_Done:				.text "Done"
T_keeping:			.text "keeping"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
Keys_2:				.texts [T_name, T_many, T_size] // "name", "many", "size"
U16_3:				.u16 [7]
U16_4:				.u16 [9, 10, 11]
Args_5:				.registers [r2, r3, r4]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_x, T_flag] entry=Go // "Go(x, flag)"
Record_Kept:		.bind Record id=0 name=T_Kept args=[T_name, T_many, T_size] entry=record_Kept // "Kept(name, many, size)"
Function_label:		.bind Function id=0 name=T_label args=[T_7] entry=function_label // "label(_)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_kept, T_cast, T_built] // "Done(kept, cast, built)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(x, flag)
					RegisterLocals #3
					Cast r1, r1, Boolean flags=KeepFailure
					StageRegister r0
					Call r2, function_label // function label(_)
					Cast r3, r0, Text
					StageRegister r1
					CreateList r4
					StageRegister r0
					StageRegister r4
					StageRegister r0
					CreateRecord r4, Record_Kept // "Kept(name, many, size)"
					EmitMessage Outbound_Done, Args_5 // "Done(kept, cast, built)"
					ReturnVoid

record_Kept:		 // record Kept(name, many, size)
					RegisterLocals #4
					Cast r0, r0, Text flags=KeepFailure
					ListBuilderCreate r3
					LoadInteger r4, #0
					LoadInteger r5, #2
					Cast r1, r1, List flags=KeepFailure
					JumpIfNothing r1, record_Kept_34
					Count r4, r1
					Greater r6, r4, r5
					JumpIfTrue r6, record_Kept_34
					IteratorCreateOrJump r4, r1, record_Kept_34
record_Kept_24:		IteratorNext r5, r4, record_Kept_31
					Cast r5, r5, Boolean flags=KeepFailure
					JumpIfNothing r5, record_Kept_29
					ListBuilderAdd r3, r5
					Jump record_Kept_24
record_Kept_29:		IteratorClose r4
					Jump record_Kept_34
record_Kept_31:		IteratorClose r4
					ListBuilderFinish r1, r3
					Jump record_Kept_35
record_Kept_34:		LoadNothing r1
record_Kept_35:		CastNumeric r2, r2
					StageRegister r0
					StageRegister r1
					StageRegister r2
					CreateMap r3, Keys_2 // "name", "many", "size"
					CreateRecordValue r4, r3, T_Kept // "Kept"
					ReturnValue r4

function_label:		 // function label(_)
					RegisterLocals #0
					Cast r0, r0, Text flags=KeepFailure
					ReturnValue r0

.region-end "Code"
// -------------------------------------------------------------------------------

```
