---
formatVersion: 1
suiteId: "performance.core"
title: "PerformanceCore"
categories: [conformance]
---

# PerformanceCore

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite defines repeatable core-runtime workloads, expected behavior, portable bytecode snapshots, and implementation-specific performance budgets.

---

## Test: math integer hot path

This benchmark exercises “math integer hot path” and checks its observable result and configured performance limits.

### Case description

```yaml
gesBlock: case
id: case-0001
kind: performance
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
sources:
  - name: "math integer hot path.ges"
    program: main
```

### Source code under test

```ges
module performancemath

on Start(value) {
  let a be value + 5
  let b be a * 3
  let c be b - 7
  let d be c div 2
  let squaredValue be d * d
  let f be squaredValue mod 97
  let g be f + 10
  let h be g * 2
  let i be h - 15
  let j be i div 5
  emit Done(result: j)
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "10"
    local:
      - name: "Done"
        args:
          - name: "result"
            value:
              type: ":Number.int64"
              value: "29"
performance:
  profiles:
    csharp-dotnet-release-macos-arm64:
      metrics:
        ast-build.elapsed:
          reference: 0.065
          toleranceAbsolute: 0.05
          unit: ms
        ast-build.allocated:
          reference: 32.2344
          maximum: 33.8461
          unit: KiB
        binary-build.elapsed:
          reference: 0.1115
          toleranceAbsolute: 0.05
          unit: ms
        binary-build.allocated:
          reference: 44.1171875
          maximum: 46.3232421875
          unit: KiB
        program-load.elapsed:
          reference: 0.0342
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 13.6953
          maximum: 14.3801
          unit: KiB
        compile.elapsed:
          reference: 0.2112
          toleranceAbsolute: 0.0528
          unit: ms
        compile.allocated:
          reference: 87.8359
          maximum: 92.2278
          unit: KiB
        run.elapsed:
          reference: 2.0253
          toleranceAbsolute: 0.506325
          unit: ms
        run.allocated:
          reference: 140.625
          maximum: 147.656
          unit: KiB
        run.per-invoke-elapsed:
          reference: 0.0020253
          toleranceAbsolute: 0.000506325
          unit: ms
        run.per-invoke-allocated:
          reference: 0.140625
          maximum: 0.1477
          unit: KiB
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 128312
          maximum: 134728
          unit: B
        compile.elapsed:
          reference: 0.197958
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15345
          maximum: 16113
          unit: B
        program-load.elapsed:
          reference: 0.008917
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 136000
          maximum: 142800
          unit: B
        run.allocations:
          reference: 2000
          maximum: 2100
          unit: count
        run.elapsed:
          reference: 0.783625
          toleranceAbsolute: 0.19590625
          unit: ms
        run.per-invoke-allocated:
          reference: 136
          maximum: 143
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.000783625
          toleranceAbsolute: 0.00019590625
          unit: ms/iteration
```

---

## Test: math integer hot path bytecode snapshot

This snapshot checks the generated Game Event Script Assembler representation for “math integer hot path bytecode snapshot”.

### Case description

```yaml
gesBlock: case
id: snapshot-0001
kind: bytecodeSnapshot
level: scenario
sources:
  - name: "math integer hot path.ges"
    program: main
```

### Source code under test

```ges
module performancemath

on Start(value) {
  let a be value + 5
  let b be a * 3
  let c be b - 7
  let d be c div 2
  let squaredValue be d * d
  let f be squaredValue mod 97
  let g be f + 10
  let h be g * 2
  let i be h - 15
  let j be i div 5
  emit Done(result: j)
}

```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: performancemath
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "performancemath"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: math integer hot path.ges"

.segment source "math integer hot path.ges"

module performancemath

on Start(value) {
  let a be value + 5
  let b be a * 3
  let c be b - 7
  let d be c div 2
  let squaredValue be d * d
  let f be squaredValue mod 97
  let g be f + 10
  let h be g * 2
  let i be h - 15
  let j be i div 5
  emit Done(result: j)
}

.region-end "Source: math integer hot path.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Start:			.text "Start"
T_result:			.text "result"
T_Done:				.text "Done"
T_performancemath:	.text "performancemath"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [2]
Args_3:				.registers [r10]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_value] entry=Start // "Start(value)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_result] // "Done(result)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "math integer hot path.ges" 3 | on Start(value) {
Start:				 // handler Start(value)
					RegisterLocals #11

.source-line "math integer hot path.ges" 4 |   let a be value + 5
					LoadInteger r11, #5
					Add r1(a), r0(value), r11

.source-line "math integer hot path.ges" 5 |   let b be a * 3
					LoadInteger r11, #3
					Multiply r2(b), r1(a), r11

.source-line "math integer hot path.ges" 6 |   let c be b - 7
					LoadInteger r11, #7
					Subtract r3(c), r2(b), r11

.source-line "math integer hot path.ges" 7 |   let d be c div 2
					LoadInteger r11, #2
					IntegerDivide r4(d), r3(c), r11

.source-line "math integer hot path.ges" 8 |   let squaredValue be d * d
					Multiply r5(squaredValue), r4(d), r4(d)

.source-line "math integer hot path.ges" 9 |   let f be squaredValue mod 97
					LoadInteger r11, #97
					Modulo r6(f), r5(squaredValue), r11

.source-line "math integer hot path.ges" 10 |   let g be f + 10
					LoadInteger r11, #10
					Add r7(g), r6(f), r11

.source-line "math integer hot path.ges" 11 |   let h be g * 2
					LoadInteger r11, #2
					Multiply r8(h), r7(g), r11

.source-line "math integer hot path.ges" 12 |   let i be h - 15
					LoadInteger r11, #15
					Subtract r9(i), r8(h), r11

.source-line "math integer hot path.ges" 13 |   let j be i div 5
					LoadInteger r11, #5
					IntegerDivide r10(j), r9(i), r11

.source-line "math integer hot path.ges" 14 |   emit Done(result: j)
					EmitMessage Outbound_Done, Args_3 // "Done(result)"

.source-line "math integer hot path.ges" 3 | on Start(value) {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: range select and aggregate

This benchmark exercises “range select and aggregate” and checks its observable result and configured performance limits.

### Case description

```yaml
gesBlock: case
id: case-0002
kind: performance
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
sources:
  - name: "range select and aggregate.ges"
    program: main
```

### Source code under test

```ges
module performanceranges

on Start {
  let values be :List[:select item from 1 to 100 => item * 2]
  let total be values[:sum value => value]
  let count be values[:count]
  emit Done(total: total, count: count)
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
    input:
      args: []
    local:
      - name: "Done"
        args:
          - name: "total"
            value:
              type: ":Number.int64"
              value: "10100"
          - name: "count"
            value:
              type: ":Number.int64"
              value: "100"
performance:
  profiles:
    csharp-dotnet-release-macos-arm64:
      metrics:
        ast-build.elapsed:
          reference: 0.0465
          toleranceAbsolute: 0.05
          unit: ms
        ast-build.allocated:
          reference: 23.9609
          maximum: 25.159
          unit: KiB
        binary-build.elapsed:
          reference: 0.134
          toleranceAbsolute: 0.05
          unit: ms
        binary-build.allocated:
          reference: 43.9765625
          maximum: 46.17578125
          unit: KiB
        program-load.elapsed:
          reference: 0.0414
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 13.9531
          maximum: 14.6508
          unit: KiB
        compile.elapsed:
          reference: 0.2234
          toleranceAbsolute: 0.05585
          unit: ms
        compile.allocated:
          reference: 79.6719
          maximum: 83.6555
          unit: KiB
        run.elapsed:
          reference: 34.0699
          toleranceAbsolute: 7.657185
          unit: ms
        run.allocated:
          reference: 11437.5
          maximum: 11476.602
          unit: KiB
        run.per-invoke-elapsed:
          reference: 0.0340699
          toleranceAbsolute: 0.008517475
          unit: ms
        run.per-invoke-allocated:
          reference: 11.4375
          maximum: 11.477
          unit: KiB
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 91497
          maximum: 96072
          unit: B
        compile.elapsed:
          reference: 0.164708
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15417
          maximum: 16188
          unit: B
        program-load.elapsed:
          reference: 0.008708
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 7768000
          maximum: 8156400
          unit: B
        run.allocations:
          reference: 16000
          maximum: 16800
          unit: count
        run.elapsed:
          reference: 7.104083
          toleranceAbsolute: 1.77602075
          unit: ms
        run.per-invoke-allocated:
          reference: 7768
          maximum: 8157
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.007104083
          toleranceAbsolute: 0.00177602075
          unit: ms/iteration
```

---

## Test: range select and aggregate bytecode snapshot

This snapshot checks the generated Game Event Script Assembler representation for “range select and aggregate bytecode snapshot”.

### Case description

```yaml
gesBlock: case
id: snapshot-0002
kind: bytecodeSnapshot
level: scenario
sources:
  - name: "range select and aggregate.ges"
    program: main
```

### Source code under test

```ges
module performanceranges

on Start {
  let values be :List[:select item from 1 to 100 => item * 2]
  let total be values[:sum value => value]
  let count be values[:count]
  emit Done(total: total, count: count)
}

```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: performanceranges
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "performanceranges"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: range select and aggregate.ges"

.segment source "range select and aggregate.ges"

module performanceranges

on Start {
  let values be :List[:select item from 1 to 100 => item * 2]
  let total be values[:sum value => value]
  let count be values[:count]
  emit Done(total: total, count: count)
}

.region-end "Source: range select and aggregate.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_Start:			.text "Start"
T_total:			.text "total"
T_count:			.text "count"
T_Done:				.text "Done"
T_performanceranges:	.text "performanceranges"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 []
U16_1:				.u16 [1, 2]
Args_2:				.registers [r2, r3]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[] entry=Start // "Start()"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_total, T_count] // "Done(total, count)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "range select and aggregate.ges" 3 | on Start {
Start:				 // handler Start()
					RegisterLocals #8

.source-line "range select and aggregate.ges" 4 |   let values be :List[:select item from 1 to 100 => item * 2]
					ListBuilderCreate r4
					CreateRangeIteratorShort r5, #1, #100, #1
					LoadInteger r6, #2
Start_4:			IteratorNext r1(item), r5, Start_8
					Multiply r7, r1(item), r6
					ListBuilderAdd r4, r7
					Jump Start_4
Start_8:			IteratorClose r5
					ListBuilderFinish r0(values), r4

.source-line "range select and aggregate.ges" 5 |   let total be values[:sum value => value]
					IteratorCreateOrJump r4, r0(values), Start_21
					IteratorNext r5, r4, Start_16
					Move r2(total), r5 mode=Numeric
Start_13:			IteratorNext r5, r4, Start_19
					Add r2(total), r2(total), r5 mode=Numeric
					Jump Start_13
Start_16:			IteratorClose r4
					LoadInteger r2(total), #0
					Jump Start_22
Start_19:			IteratorClose r4
					Jump Start_22
Start_21:			LoadNothing r2(total)

.source-line "range select and aggregate.ges" 6 |   let count be values[:count]
Start_22:			Count r3(count), r0(values)

.source-line "range select and aggregate.ges" 7 |   emit Done(total: total, count: count)
					EmitMessage Outbound_Done, Args_2 // "Done(total, count)"

.source-line "range select and aggregate.ges" 3 | on Start {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: record creation and casts

This benchmark exercises “record creation and casts” and checks its observable result and configured performance limits.

### Case description

```yaml
gesBlock: case
id: case-0003
kind: performance
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
sources:
  - name: "record creation and casts.ges"
    program: main
```

### Source code under test

```ges
module performancetypes

record :Sample as {
  _ value: :Number,
  label: :Text,
  doubled: :Number computed by value * 2
}

on Start {
  let rec be :Sample(21, label: 'ok')
  let textNumber be '42' as :Number
  emit Done(doubled: rec.doubled, label: rec.label, textNumber: textNumber, isSample: rec is :Sample)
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
    input:
      args: []
    local:
      - name: "Done"
        args:
          - name: "doubled"
            value:
              type: ":Number.int64"
              value: "42"
          - name: "label"
            value:
              type: ":Text"
              value: "ok"
          - name: "textNumber"
            value:
              type: ":Number.int64"
              value: "42"
          - name: "isSample"
            value:
              type: ":Boolean"
              value: true
performance:
  profiles:
    csharp-dotnet-release-macos-arm64:
      metrics:
        ast-build.elapsed:
          reference: 0.0587
          toleranceAbsolute: 0.05
          unit: ms
        ast-build.allocated:
          reference: 30.1484
          maximum: 31.6559
          unit: KiB
        binary-build.elapsed:
          reference: 0.126
          toleranceAbsolute: 0.05
          unit: ms
        binary-build.allocated:
          reference: 43.6484375
          maximum: 45.8310546875
          unit: KiB
        program-load.elapsed:
          reference: 0.0398
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 14.390625
          maximum: 15.1103515625
          unit: KiB
        compile.elapsed:
          reference: 0.2245
          toleranceAbsolute: 0.056125
          unit: ms
        compile.allocated:
          reference: 87.25
          maximum: 91.6125
          unit: KiB
        run.elapsed:
          reference: 2.1449
          toleranceAbsolute: 0.536225
          unit: ms
        run.allocated:
          reference: 429.6875
          maximum: 451.171875
          unit: KiB
        run.per-invoke-elapsed:
          reference: 0.0021449
          toleranceAbsolute: 0.000536225
          unit: ms
        run.per-invoke-allocated:
          reference: 0.4296875
          maximum: 0.451171875
          unit: KiB
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 142766
          maximum: 149905
          unit: B
        compile.elapsed:
          reference: 0.223708
          toleranceAbsolute: 0.055927
          unit: ms
        program-load.allocated:
          reference: 15956
          maximum: 16754
          unit: B
        program-load.elapsed:
          reference: 0.009791
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 408000
          maximum: 428400
          unit: B
        run.allocations:
          reference: 5000
          maximum: 5250
          unit: count
        run.elapsed:
          reference: 1.358667
          toleranceAbsolute: 0.33966675
          unit: ms
        run.per-invoke-allocated:
          reference: 408
          maximum: 429
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.001358667
          toleranceAbsolute: 0.00033966675
          unit: ms/iteration
```

---

## Test: record creation and casts bytecode snapshot

This snapshot checks the generated Game Event Script Assembler representation for “record creation and casts bytecode snapshot”.

### Case description

```yaml
gesBlock: case
id: snapshot-0003
kind: bytecodeSnapshot
level: scenario
sources:
  - name: "record creation and casts.ges"
    program: main
```

### Source code under test

```ges
module performancetypes

record :Sample as {
  _ value: :Number,
  label: :Text,
  doubled: :Number computed by value * 2
}

on Start {
  let rec be :Sample(21, label: 'ok')
  let textNumber be '42' as :Number
  emit Done(doubled: rec.doubled, label: rec.label, textNumber: textNumber, isSample: rec is :Sample)
}

```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: performancetypes
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "performancetypes"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: record creation and casts.ges"

.segment source "record creation and casts.ges"

module performancetypes

record :Sample as {
  _ value: :Number,
  label: :Text,
  doubled: :Number computed by value * 2
}

on Start {
  let rec be :Sample(21, label: 'ok')
  let textNumber be '42' as :Number
  emit Done(doubled: rec.doubled, label: rec.label, textNumber: textNumber, isSample: rec is :Sample)
}

.region-end "Source: record creation and casts.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_Start:			.text "Start"
T_1:				.text "_"
T_label:			.text "label"
T_Sample:			.text "Sample"
T_doubled:			.text "doubled"
T_textNumber:		.text "textNumber"
T_isSample:			.text "isSample"
T_Done:				.text "Done"
T_ok:				.text "ok"
T_value:			.text "value"
T_performancetypes:	.text "performancetypes"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 []
U16_1:				.u16 [1, 2]
U16_2:				.u16 [4, 2, 5, 6]
Args_3:				.registers [r2, r3, r1, r4]
Keys_4:				.texts [T_value, T_label, T_doubled] // "value", "label", "doubled"

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[] entry=Start // "Start()"
Record_Sample:		.bind Record id=0 name=T_Sample args=[T_1, T_label] entry=record_Sample // "Sample(_, label)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_doubled, T_label, T_textNumber, T_isSample] // "Done(doubled, label, textNumber, isSample)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "record creation and casts.ges" 9 | on Start {
Start:				 // handler Start()
					RegisterLocals #5

.source-line "record creation and casts.ges" 10 |   let rec be :Sample(21, label: 'ok')
					StageInteger #21
					StageText T_ok // "ok"
					CreateRecord r0(rec), Record_Sample // "Sample(_, label)"

.source-line "record creation and casts.ges" 11 |   let textNumber be '42' as :Number
					LoadInteger r1(textNumber), #42

.source-line "record creation and casts.ges" 12 |   emit Done(doubled: rec.doubled, label: rec.label, textNumber: textNumber, isSample: rec is :Sample)
					MemberAccess r2, T_doubled, r0(rec) // "doubled"
					MemberAccess r3, T_label, r0(rec) // "label"
					CheckCustomType r4, r0(rec), T_Sample // "Sample"
					EmitMessage Outbound_Done, Args_3 // "Done(doubled, label, textNumber, isSample)"

.source-line "record creation and casts.ges" 9 | on Start {
					ReturnVoid

.source-line "record creation and casts.ges" 3 | record :Sample as {
record_Sample:		 // record Sample(_, label)
					RegisterLocals #3

.source-line "record creation and casts.ges" 4 |   _ value: :Number,
					CastNumeric r0(_), r0(_)

.source-line "record creation and casts.ges" 5 |   label: :Text,
					Cast r1(label), r1(label), Text flags=KeepFailure

.source-line "record creation and casts.ges" 6 |   doubled: :Number computed by value * 2
					LoadInteger r3, #2
					Multiply r4, r0(_), r3
					CastNumeric r2(doubled), r4

.source-line "record creation and casts.ges" 3 | record :Sample as {
					StageRegister r0(_)
					StageRegister r1(label)
					StageRegister r2(doubled)
					CreateMap r3, Keys_4 // "value", "label", "doubled"
					CreateRecordValue r4, r3, T_Sample // "Sample"
					ReturnValue r4

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: pipeline filter select sum and direct list slice

This benchmark exercises “pipeline filter select sum and direct list slice” and checks its observable result and configured performance limits.

### Case description

```yaml
gesBlock: case
id: case-0004
kind: performance
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
sources:
  - name: "pipeline filter select sum and direct list slice.ges"
    program: main
```

### Source code under test

```ges
module performancepipelines

on Start {
  let values be [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20]
  let firstTen be values[:take first 10]
  let directTotal be firstTen[:sum value => value]
  let streamTotal be values[:filter value where value mod 2 = 0][:select value => value * 2][:sum value => value]
  let streamCount be values[:filter value where value > 10][:count value where true]
  emit Done(directTotal: directTotal, streamTotal: streamTotal, streamCount: streamCount)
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
    input:
      args: []
    local:
      - name: "Done"
        args:
          - name: "directTotal"
            value:
              type: ":Number.int64"
              value: "55"
          - name: "streamTotal"
            value:
              type: ":Number.int64"
              value: "220"
          - name: "streamCount"
            value:
              type: ":Number.int64"
              value: "10"
performance:
  profiles:
    csharp-dotnet-release-macos-arm64:
      metrics:
        ast-build.elapsed:
          reference: 0.1118
          toleranceAbsolute: 0.05
          unit: ms
        ast-build.allocated:
          reference: 40.5156
          maximum: 42.5415
          unit: KiB
        binary-build.elapsed:
          reference: 0.3167
          toleranceAbsolute: 0.079175
          unit: ms
        binary-build.allocated:
          reference: 100.1328125
          maximum: 105.139648438
          unit: KiB
        program-load.elapsed:
          reference: 0.1002
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 18.125
          maximum: 19.03125
          unit: KiB
        compile.elapsed:
          reference: 0.5215
          toleranceAbsolute: 0.130375
          unit: ms
        compile.allocated:
          reference: 145.703125
          maximum: 152.98828125
          unit: KiB
        run.elapsed:
          reference: 16.2299
          toleranceAbsolute: 2.92875
          unit: ms
        run.allocated:
          reference: 1273.4375
          maximum: 1312.539
          unit: KiB
        run.per-invoke-elapsed:
          reference: 0.0162299
          toleranceAbsolute: 0.004057475
          unit: ms
        run.per-invoke-allocated:
          reference: 1.2734375
          maximum: 1.313
          unit: KiB
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 219771
          maximum: 230760
          unit: B
        compile.elapsed:
          reference: 0.338667
          toleranceAbsolute: 0.08466675
          unit: ms
        program-load.allocated:
          reference: 17993
          maximum: 18893
          unit: B
        program-load.elapsed:
          reference: 0.008917
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 1136000
          maximum: 1192800
          unit: B
        run.allocations:
          reference: 9000
          maximum: 9450
          unit: count
        run.elapsed:
          reference: 3.003875
          toleranceAbsolute: 0.75096875
          unit: ms
        run.per-invoke-allocated:
          reference: 1136
          maximum: 1193
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.003003875
          toleranceAbsolute: 0.00075096875
          unit: ms/iteration
```

---

## Test: pipeline filter select sum and direct list slice bytecode snapshot

This snapshot checks the generated Game Event Script Assembler representation for “pipeline filter select sum and direct list slice bytecode snapshot”.

### Case description

```yaml
gesBlock: case
id: snapshot-0004
kind: bytecodeSnapshot
level: scenario
sources:
  - name: "pipeline filter select sum and direct list slice.ges"
    program: main
```

### Source code under test

```ges
module performancepipelines

on Start {
  let values be [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20]
  let firstTen be values[:take first 10]
  let directTotal be firstTen[:sum value => value]
  let streamTotal be values[:filter value where value mod 2 = 0][:select value => value * 2][:sum value => value]
  let streamCount be values[:filter value where value > 10][:count value where true]
  emit Done(directTotal: directTotal, streamTotal: streamTotal, streamCount: streamCount)
}

```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: performancepipelines
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "performancepipelines"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: pipeline filter select sum and direct list slice.ges"

.segment source "pipeline filter select sum and direct list slice.ges"

module performancepipelines

on Start {
  let values be [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20]
  let firstTen be values[:take first 10]
  let directTotal be firstTen[:sum value => value]
  let streamTotal be values[:filter value where value mod 2 = 0][:select value => value * 2][:sum value => value]
  let streamCount be values[:filter value where value > 10][:count value where true]
  emit Done(directTotal: directTotal, streamTotal: streamTotal, streamCount: streamCount)
}

.region-end "Source: pipeline filter select sum and direct list slice.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_Start:			.text "Start"
T_directTotal:		.text "directTotal"
T_streamTotal:		.text "streamTotal"
T_streamCount:		.text "streamCount"
T_Done:				.text "Done"
T_performancepipelines:	.text "performancepipelines"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 []
U16_1:				.u16 [1, 2, 3]
Args_2:				.registers [r2, r3, r4]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[] entry=Start // "Start()"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_directTotal, T_streamTotal, T_streamCount] // "Done(directTotal, streamTotal, streamCount)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "pipeline filter select sum and direct list slice.ges" 3 | on Start {
Start:				 // handler Start()
					RegisterLocals #13
// compiler-generated
					StageInteger #1
					StageInteger #2
					StageInteger #3
					StageInteger #4
					StageInteger #5
					StageInteger #6
					StageInteger #7
					StageInteger #8
					StageInteger #9
					StageInteger #10
					StageInteger #11
					StageInteger #12
					StageInteger #13
					StageInteger #14
					StageInteger #15
					StageInteger #16
					StageInteger #17
					StageInteger #18
					StageInteger #19
					StageInteger #20

.source-line "pipeline filter select sum and direct list slice.ges" 4 |   let values be [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20]
					CreateList r0(values)

.source-line "pipeline filter select sum and direct list slice.ges" 5 |   let firstTen be values[:take first 10]
					TakeFirst r1(firstTen), r0(values), #10

.source-line "pipeline filter select sum and direct list slice.ges" 6 |   let directTotal be firstTen[:sum value => value]
					IteratorCreateOrJump r5, r1(firstTen), Start_34
					IteratorNext r6, r5, Start_29
					Move r2(directTotal), r6 mode=Numeric
Start_26:			IteratorNext r6, r5, Start_32
					Add r2(directTotal), r2(directTotal), r6 mode=Numeric
					Jump Start_26
Start_29:			IteratorClose r5
					LoadInteger r2(directTotal), #0
					Jump Start_35
Start_32:			IteratorClose r5
					Jump Start_35
Start_34:			LoadNothing r2(directTotal)

.source-line "pipeline filter select sum and direct list slice.ges" 7 |   let streamTotal be values[:filter value where value mod 2 = 0][:select value => value * 2][:sum value => value]
Start_35:			IteratorCreateOrJump r5, r0(values), Start_56
					LoadFalse r6
					LoadNothing r3(streamTotal)
					LoadInteger r7, #2
					LoadInteger r8, #0
					LoadInteger r9, #2
Start_41:			IteratorNext r10, r5, Start_52
					Modulo r11, r10, r7
					Equal r12, r11, r8
					JumpIfNotTrue r12, Start_41
					Multiply r11, r10, r9
					JumpIfTrue r6, Start_50
					Move r3(streamTotal), r11 mode=Numeric
					LoadTrue r6
					Jump Start_41
Start_50:			Add r3(streamTotal), r3(streamTotal), r11 mode=Numeric
					Jump Start_41
Start_52:			IteratorClose r5
					JumpIfTrue r6, Start_57
					LoadInteger r3(streamTotal), #0
					Jump Start_57
Start_56:			LoadNothing r3(streamTotal)

.source-line "pipeline filter select sum and direct list slice.ges" 8 |   let streamCount be values[:filter value where value > 10][:count value where true]
Start_57:			IteratorCreateOrJump r5, r0(values), Start_68
					LoadInteger r4(streamCount), #0
					LoadInteger r6, #1
					LoadInteger r7, #10
Start_61:			IteratorNext r8, r5, Start_66
					Greater r9, r8, r7
					JumpIfNotTrue r9, Start_61
					Add r4(streamCount), r4(streamCount), r6
					Jump Start_61
Start_66:			IteratorClose r5
					Jump Start_69
Start_68:			LoadNothing r4(streamCount)

.source-line "pipeline filter select sum and direct list slice.ges" 9 |   emit Done(directTotal: directTotal, streamTotal: streamTotal, streamCount: streamCount)
Start_69:			EmitMessage Outbound_Done, Args_2 // "Done(directTotal, streamTotal, streamCount)"

.source-line "pipeline filter select sum and direct list slice.ges" 3 | on Start {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: engine performance mixed pipelines control flow and messages

This benchmark exercises “engine performance mixed pipelines control flow and messages” and checks its observable result and configured performance limits.

### Case description

```yaml
gesBlock: case
id: case-0005
kind: performance
level: scenario
runtimeLimits:
  maxProcessedMessagesPerRun: 128
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
performance:
  iterations: 1000
  warmupIterations: 50
  compileWarmupIterations: 3
sources:
  - name: "engine performance mixed pipelines control flow and messages.ges"
    program: main
```

### Source code under test

```ges
module engineperformance

predicate high(value as :Number) be value >= 10

on Start(values) {
  let total be values[:filter value where value is high][:select value => value + 5%][:sum value => floor value]
  let average be values[:filter value where value is high][:select value => value + 5%][:average value => floor value]
  let oddCount be values[:filter value where value mod 2 = 1][:count value where true]
  let firstBoosted be values[:filter value where value is high][:select value => value + 5%][:first]
  let scaled be (100m + 5%) as :Quantity(m)
  let folded be (15% + 15%) * 2
  let directOddScaled be values[:filter value where value mod 2 = 1][:select value => value * 2][:count value where value > 10]
  if scaled > 100m {
    let success be scaled + folded
    let divis be scaled ÷ folded
    let myHandler be Success(message, value)
    let myMessage be myHandler(message: 'hello', value: success)
    let myMessageDirect be Success(message: 'world', value: scaled)
  }
  for item from 1 to 16 {
    let foldedBucket be values[:filter value where (value + item) mod 7 > 0][:select value => (value + item) * 2][:sum value => value]
  }
  let workTotal be values[:filter value where value >= 10][:select value => value + 5%][:select value => value * 2][:sum value => value]
  emit Done(total: total, average: average, oddCount: oddCount, directOddScaled: directOddScaled, first: firstBoosted, scaled: scaled, folded: folded, workTotal: workTotal)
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
    input:
      args:
        - name: "values"
          value:
            type: ":List"
            items:
              - type: ":Number.int64"
                value: "1"
              - type: ":Number.int64"
                value: "2"
              - type: ":Number.int64"
                value: "3"
              - type: ":Number.int64"
                value: "4"
              - type: ":Number.int64"
                value: "5"
              - type: ":Number.int64"
                value: "6"
              - type: ":Number.int64"
                value: "7"
              - type: ":Number.int64"
                value: "8"
              - type: ":Number.int64"
                value: "9"
              - type: ":Number.int64"
                value: "10"
              - type: ":Number.int64"
                value: "11"
              - type: ":Number.int64"
                value: "12"
              - type: ":Number.int64"
                value: "13"
              - type: ":Number.int64"
                value: "14"
              - type: ":Number.int64"
                value: "15"
              - type: ":Number.int64"
                value: "16"
              - type: ":Number.int64"
                value: "17"
              - type: ":Number.int64"
                value: "18"
              - type: ":Number.int64"
                value: "19"
              - type: ":Number.int64"
                value: "20"
              - type: ":Number.int64"
                value: "21"
              - type: ":Number.int64"
                value: "22"
              - type: ":Number.int64"
                value: "23"
              - type: ":Number.int64"
                value: "24"
              - type: ":Number.int64"
                value: "25"
              - type: ":Number.int64"
                value: "26"
              - type: ":Number.int64"
                value: "27"
              - type: ":Number.int64"
                value: "28"
              - type: ":Number.int64"
                value: "29"
              - type: ":Number.int64"
                value: "30"
              - type: ":Number.int64"
                value: "31"
              - type: ":Number.int64"
                value: "32"
              - type: ":Number.int64"
                value: "33"
              - type: ":Number.int64"
                value: "34"
              - type: ":Number.int64"
                value: "35"
              - type: ":Number.int64"
                value: "36"
              - type: ":Number.int64"
                value: "37"
              - type: ":Number.int64"
                value: "38"
              - type: ":Number.int64"
                value: "39"
              - type: ":Number.int64"
                value: "40"
              - type: ":Number.int64"
                value: "41"
              - type: ":Number.int64"
                value: "42"
              - type: ":Number.int64"
                value: "43"
              - type: ":Number.int64"
                value: "44"
              - type: ":Number.int64"
                value: "45"
              - type: ":Number.int64"
                value: "46"
              - type: ":Number.int64"
                value: "47"
              - type: ":Number.int64"
                value: "48"
              - type: ":Number.int64"
                value: "49"
              - type: ":Number.int64"
                value: "50"
    local:
      - name: "Done"
        args:
          - name: "total"
            value:
              type: ":Number.int64"
              value: "1272"
          - name: "average"
            value:
              type: ":Number.binary64"
              value: "31.024390243902438"
          - name: "oddCount"
            value:
              type: ":Number.int64"
              value: "25"
          - name: "directOddScaled"
            value:
              type: ":Number.int64"
              value: "22"
          - name: "first"
            value:
              type: ":Number.binary64"
              value: "10.5"
          - name: "scaled"
            value:
              type: ":Quantity.int64"
              value: "105"
              unit: ":meter"
          - name: "folded"
            value:
              type: ":Number.binary64"
              value: "0.6"
          - name: "workTotal"
            value:
              type: ":Number.int64"
              value: "2583"
performance:
  profiles:
    csharp-dotnet-release-macos-arm64:
      metrics:
        ast-build.elapsed:
          reference: 0.365
          toleranceAbsolute: 0.09125
          unit: ms
        ast-build.allocated:
          reference: 89.6016
          maximum: 94.0817
          unit: KiB
        binary-build.elapsed:
          reference: 0.8864
          toleranceAbsolute: 0.2216
          unit: ms
        binary-build.allocated:
          reference: 242.109375
          maximum: 253.586
          unit: KiB
        program-load.elapsed:
          reference: 0.1042
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 26.3984375
          maximum: 27.71875
          unit: KiB
        compile.elapsed:
          reference: 1.3559
          toleranceAbsolute: 0.338975
          unit: ms
        compile.allocated:
          reference: 348.0078125
          maximum: 365.408203125
          unit: KiB
        run.elapsed:
          reference: 69.9597
          toleranceAbsolute: 17.489925
          unit: ms
        run.allocated:
          reference: 2289.06
          maximum: 2403.52
          unit: KiB
        run.per-invoke-elapsed:
          reference: 0.0699597
          toleranceAbsolute: 0.017489925
          unit: ms
        run.per-invoke-allocated:
          reference: 2.28906
          maximum: 2.4036
          unit: KiB
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 589792
          maximum: 619282
          unit: B
        compile.elapsed:
          reference: 1.003459
          toleranceAbsolute: 0.25086475
          unit: ms
        program-load.allocated:
          reference: 19457
          maximum: 20430
          unit: B
        program-load.elapsed:
          reference: 0.016125
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 2234000
          maximum: 2345700
          unit: B
        run.allocations:
          reference: 40000
          maximum: 42000
          unit: count
        run.elapsed:
          reference: 48.963542
          toleranceAbsolute: 12.2408855
          unit: ms
        run.per-invoke-allocated:
          reference: 2234
          maximum: 2346
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.048963542
          toleranceAbsolute: 0.0122408855
          unit: ms/iteration
```

---

## Test: engine performance mixed pipelines control flow and messages bytecode snapshot

This snapshot checks the generated Game Event Script Assembler representation for “engine performance mixed pipelines control flow and messages bytecode snapshot”.

### Case description

```yaml
gesBlock: case
id: snapshot-0005
kind: bytecodeSnapshot
level: scenario
sources:
  - name: "engine performance mixed pipelines control flow and messages.ges"
    program: main
```

### Source code under test

```ges
module engineperformance

predicate high(value as :Number) be value >= 10

on Start(values) {
  let total be values[:filter value where value is high][:select value => value + 5%][:sum value => floor value]
  let average be values[:filter value where value is high][:select value => value + 5%][:average value => floor value]
  let oddCount be values[:filter value where value mod 2 = 1][:count value where true]
  let firstBoosted be values[:filter value where value is high][:select value => value + 5%][:first]
  let scaled be (100m + 5%) as :Quantity(m)
  let folded be (15% + 15%) * 2
  let directOddScaled be values[:filter value where value mod 2 = 1][:select value => value * 2][:count value where value > 10]
  if scaled > 100m {
    let success be scaled + folded
    let divis be scaled ÷ folded
    let myHandler be Success(message, value)
    let myMessage be myHandler(message: 'hello', value: success)
    let myMessageDirect be Success(message: 'world', value: scaled)
  }
  for item from 1 to 16 {
    let foldedBucket be values[:filter value where (value + item) mod 7 > 0][:select value => (value + item) * 2][:sum value => value]
  }
  let workTotal be values[:filter value where value >= 10][:select value => value + 5%][:select value => value * 2][:sum value => value]
  emit Done(total: total, average: average, oddCount: oddCount, directOddScaled: directOddScaled, first: firstBoosted, scaled: scaled, folded: folded, workTotal: workTotal)
}

```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: engineperformance
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "engineperformance"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: engine performance mixed pipelines control flow and messages.ges"

.segment source "engine performance mixed pipelines control flow and messages.ges"

module engineperformance

predicate high(value as :Number) be value >= 10

on Start(values) {
  let total be values[:filter value where value is high][:select value => value + 5%][:sum value => floor value]
  let average be values[:filter value where value is high][:select value => value + 5%][:average value => floor value]
  let oddCount be values[:filter value where value mod 2 = 1][:count value where true]
  let firstBoosted be values[:filter value where value is high][:select value => value + 5%][:first]
  let scaled be (100m + 5%) as :Quantity(m)
  let folded be (15% + 15%) * 2
  let directOddScaled be values[:filter value where value mod 2 = 1][:select value => value * 2][:count value where value > 10]
  if scaled > 100m {
    let success be scaled + folded
    let divis be scaled ÷ folded
    let myHandler be Success(message, value)
    let myMessage be myHandler(message: 'hello', value: success)
    let myMessageDirect be Success(message: 'world', value: scaled)
  }
  for item from 1 to 16 {
    let foldedBucket be values[:filter value where (value + item) mod 7 > 0][:select value => (value + item) * 2][:sum value => value]
  }
  let workTotal be values[:filter value where value >= 10][:select value => value + 5%][:select value => value * 2][:sum value => value]
  emit Done(total: total, average: average, oddCount: oddCount, directOddScaled: directOddScaled, first: firstBoosted, scaled: scaled, folded: folded, workTotal: workTotal)
}

.region-end "Source: engine performance mixed pipelines control flow and messages.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_values:			.text "values"
T_Start:			.text "Start"
T_value:			.text "value"
T_high:				.text "high"
T_total:			.text "total"
T_average:			.text "average"
T_oddCount:			.text "oddCount"
T_directOddScaled:	.text "directOddScaled"
T_first:			.text "first"
T_scaled:			.text "scaled"
T_folded:			.text "folded"
T_workTotal:		.text "workTotal"
T_Done:				.text "Done"
T_Success:			.text "Success"
T_message:			.text "message"
T_hello:			.text "hello"
T_world:			.text "world"
T_engineperformance:	.text "engineperformance"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [2]
U16_3:				.u16 [4, 5, 6, 7, 8, 9, 10, 11]
Shape_4:			.texts [T_Success, T_message, T_value] // "Success", "message", "value"
Args_5:				.registers [r16, r8]
Args_6:				.registers [r16, r5]
Args_7:				.registers [r1, r2, r3, r7, r4, r5, r6, r15]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_values] entry=Start // "Start(values)"
Predicate_high:		.bind Predicate id=0 name=T_high args=[T_value] entry=predicate_high // "high(value)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_total, T_average, T_oddCount, T_directOddScaled, T_first, T_scaled, T_folded, T_workTotal] // "Done(total, average, oddCount, directOddScaled, first, scaled, folded, workTotal)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "engine performance mixed pipelines control flow and messages.ges" 5 | on Start(values) {
Start:				 // handler Start(values)
					RegisterLocals #24

.source-line "engine performance mixed pipelines control flow and messages.ges" 6 |   let total be values[:filter value where value is high][:select value => value + 5%][:sum value => floor value]
					IteratorCreateOrJump r16, r0(values), Start_21
					LoadFalse r17
					LoadNothing r1(total)
					LoadPercentage r18, #0.05
Start_5:			IteratorNext r19, r16, Start_17
					StageRegister r19
					Call r20, predicate_high flags=NormalizeResultAsPredicate // predicate high(value)
					JumpIfNotTrue r20, Start_5
					Add r20, r19, r18
					Floor r19, r20
					JumpIfTrue r17, Start_15
					Move r1(total), r19 mode=Numeric
					LoadTrue r17
					Jump Start_5
Start_15:			Add r1(total), r1(total), r19 mode=Numeric
					Jump Start_5
Start_17:			IteratorClose r16
					JumpIfTrue r17, Start_22
					LoadInteger r1(total), #0
					Jump Start_22
Start_21:			LoadNothing r1(total)

.source-line "engine performance mixed pipelines control flow and messages.ges" 7 |   let average be values[:filter value where value is high][:select value => value + 5%][:average value => floor value]
Start_22:			IteratorCreateOrJump r16, r0(values), Start_47
					LoadInteger r2(average), #0
					LoadInteger r17, #1
					LoadFalse r18
					LoadNothing r20
					LoadPercentage r19, #0.05
Start_28:			IteratorNext r21, r16, Start_41
					StageRegister r21
					Call r22, predicate_high flags=NormalizeResultAsPredicate // predicate high(value)
					JumpIfNotTrue r22, Start_28
					Add r22, r21, r19
					Floor r21, r22
					Add r2(average), r2(average), r17
					JumpIfTrue r18, Start_39
					Move r20, r21 mode=Numeric
					LoadTrue r18
					Jump Start_28
Start_39:			Add r20, r20, r21 mode=Numeric
					Jump Start_28
Start_41:			IteratorClose r16
					JumpIfNotTrue r2(average), Start_45
					Divide r2(average), r20, r2(average) mode=Numeric
					Jump Start_48
Start_45:			LoadNothing r2(average)
					Jump Start_48
Start_47:			LoadNothing r2(average)

.source-line "engine performance mixed pipelines control flow and messages.ges" 8 |   let oddCount be values[:filter value where value mod 2 = 1][:count value where true]
Start_48:			IteratorCreateOrJump r16, r0(values), Start_61
					LoadInteger r3(oddCount), #0
					LoadInteger r17, #1
					LoadInteger r18, #2
					LoadInteger r20, #1
Start_53:			IteratorNext r19, r16, Start_59
					Modulo r22, r19, r18
					Equal r19, r22, r20
					JumpIfNotTrue r19, Start_53
					Add r3(oddCount), r3(oddCount), r17
					Jump Start_53
Start_59:			IteratorClose r16
					Jump Start_62
Start_61:			LoadNothing r3(oddCount)

.source-line "engine performance mixed pipelines control flow and messages.ges" 9 |   let firstBoosted be values[:filter value where value is high][:select value => value + 5%][:first]
Start_62:			IteratorCreateOrJump r16, r0(values), Start_74
					LoadNothing r4(firstBoosted)
					LoadPercentage r17, #0.05
Start_65:			IteratorNext r18, r16, Start_72
					StageRegister r18
					Call r20, predicate_high flags=NormalizeResultAsPredicate // predicate high(value)
					JumpIfNotTrue r20, Start_65
					Add r4(firstBoosted), r18, r17
					Jump Start_72
					Jump Start_65
Start_72:			IteratorClose r16
					Jump Start_75
Start_74:			LoadNothing r4(firstBoosted)

.source-line "engine performance mixed pipelines control flow and messages.ges" 10 |   let scaled be (100m + 5%) as :Quantity(m)
Start_75:			LoadInteger r16, #105, unit:meter
					CastUnit r5(scaled), r16, unit:meter

.source-line "engine performance mixed pipelines control flow and messages.ges" 11 |   let folded be (15% + 15%) * 2
					LoadFloat r6(folded), #0.6

.source-line "engine performance mixed pipelines control flow and messages.ges" 12 |   let directOddScaled be values[:filter value where value mod 2 = 1][:select value => value * 2][:count value where value > 10]
					IteratorCreateOrJump r16, r0(values), Start_96
					LoadInteger r7(directOddScaled), #0
					LoadInteger r17, #1
					LoadInteger r18, #2
					LoadInteger r20, #1
					LoadInteger r22, #2
					LoadInteger r19, #10
Start_85:			IteratorNext r21, r16, Start_94
					Modulo r23, r21, r18
					Equal r24, r23, r20
					JumpIfNotTrue r24, Start_85
					Multiply r23, r21, r22
					Greater r21, r23, r19
					JumpIfNotTrue r21, Start_85
					Add r7(directOddScaled), r7(directOddScaled), r17
					Jump Start_85
Start_94:			IteratorClose r16
					Jump Start_97
Start_96:			LoadNothing r7(directOddScaled)

.source-line "engine performance mixed pipelines control flow and messages.ges" 13 |   if scaled > 100m {
Start_97:			LoadInteger r16, #100, unit:meter
					Greater r17, r5(scaled), r16
					JumpIfNotTrue r17, Start_107

.source-line "engine performance mixed pipelines control flow and messages.ges" 14 |     let success be scaled + folded
					Add r8(success), r5(scaled), r6(folded)

.source-line "engine performance mixed pipelines control flow and messages.ges" 15 |     let divis be scaled ÷ folded
					Divide r9(divis), r5(scaled), r6(folded)

.source-line "engine performance mixed pipelines control flow and messages.ges" 16 |     let myHandler be Success(message, value)
					LoadHandler r10(myHandler), Shape_4 // "Success", "message", "value"

.source-line "engine performance mixed pipelines control flow and messages.ges" 17 |     let myMessage be myHandler(message: 'hello', value: success)
					LoadText r16, T_hello // "hello"
					BindHandler r11(myMessage), r10(myHandler), Args_5

.source-line "engine performance mixed pipelines control flow and messages.ges" 18 |     let myMessageDirect be Success(message: 'world', value: scaled)
					LoadText r16, T_world // "world"
					LoadMessage r12(myMessageDirect), Shape_4, Args_6 // "Success", "message", "value"

.source-line "engine performance mixed pipelines control flow and messages.ges" 20 |   for item from 1 to 16 {
Start_107:			CreateRangeIteratorShort r16, #1, #16, #1

.source-line "engine performance mixed pipelines control flow and messages.ges" 21 |     let foldedBucket be values[:filter value where (value + item) mod 7 > 0][:select value => (value + item) * 2][:sum value => value]
					LoadInteger r17, #7
					LoadInteger r18, #0
					LoadInteger r20, #2

.source-line "engine performance mixed pipelines control flow and messages.ges" 20 |   for item from 1 to 16 {
Start_111:			IteratorNext r13(item), r16, Start_134

.source-line "engine performance mixed pipelines control flow and messages.ges" 21 |     let foldedBucket be values[:filter value where (value + item) mod 7 > 0][:select value => (value + item) * 2][:sum value => value]
					IteratorCreateOrJump r22, r0(values), Start_132
					LoadFalse r19
					LoadNothing r14(foldedBucket)
Start_115:			IteratorNext r23, r22, Start_128
					Add r21, r23, r13(item)
					Modulo r24, r21, r17
					Greater r21, r24, r18
					JumpIfNotTrue r21, Start_115
					Add r24, r23, r13(item)
					Multiply r23, r24, r20
					JumpIfTrue r19, Start_126
					Move r14(foldedBucket), r23 mode=Numeric
					LoadTrue r19
					Jump Start_115
Start_126:			Add r14(foldedBucket), r14(foldedBucket), r23 mode=Numeric
					Jump Start_115
Start_128:			IteratorClose r22
					JumpIfTrue r19, Start_111
					LoadInteger r14(foldedBucket), #0
					Jump Start_111
Start_132:			LoadNothing r14(foldedBucket)

.source-line "engine performance mixed pipelines control flow and messages.ges" 20 |   for item from 1 to 16 {
					Jump Start_111
Start_134:			IteratorClose r16

.source-line "engine performance mixed pipelines control flow and messages.ges" 23 |   let workTotal be values[:filter value where value >= 10][:select value => value + 5%][:select value => value * 2][:sum value => value]
					IteratorCreateOrJump r16, r0(values), Start_156
					LoadFalse r17
					LoadNothing r15(workTotal)
					LoadInteger r18, #10
					LoadPercentage r20, #0.05
					LoadInteger r22, #2
Start_141:			IteratorNext r19, r16, Start_152
					GreaterOrEqual r24, r19, r18
					JumpIfNotTrue r24, Start_141
					Add r24, r19, r20
					Multiply r19, r24, r22
					JumpIfTrue r17, Start_150
					Move r15(workTotal), r19 mode=Numeric
					LoadTrue r17
					Jump Start_141
Start_150:			Add r15(workTotal), r15(workTotal), r19 mode=Numeric
					Jump Start_141
Start_152:			IteratorClose r16
					JumpIfTrue r17, Start_157
					LoadInteger r15(workTotal), #0
					Jump Start_157
Start_156:			LoadNothing r15(workTotal)

.source-line "engine performance mixed pipelines control flow and messages.ges" 24 |   emit Done(total: total, average: average, oddCount: oddCount, directOddScaled: directOddScaled, first: firstBoosted, scaled: scaled, folded: folded, workTotal: workTotal)
Start_157:			EmitMessage Outbound_Done, Args_7 // "Done(total, average, oddCount, directOddScaled, first, scaled, folded, workTotal)"

.source-line "engine performance mixed pipelines control flow and messages.ges" 5 | on Start(values) {
					ReturnVoid

.source-line "engine performance mixed pipelines control flow and messages.ges" 3 | predicate high(value as :Number) be value >= 10
predicate_high:		 // predicate high(value)
					RegisterLocals #2
					CastNumeric r0(value), r0(value)
					LoadInteger r1, #10
					GreaterOrEqual r2, r0(value), r1
					ReturnValue r2

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: compute benchmark

This benchmark runs the compute benchmark example: function calls, nested iterator loops, records with computed fields,
ordering, grouping, folds and a text roundtrip over 48 chained messages.

### Case description

```yaml
gesBlock: case
id: case-0006
kind: performance
level: scenario
performance:
  iterations: 20
  warmupIterations: 5
  compileWarmupIterations: 3
sources:
  - name: "compute benchmark.ges"
    program: main
```

### Source code under test

```ges
module ges.cli.computebenchmark

constant $rounds be 48
constant $items be 128
constant $expected be 2069276181

function score(_ item as :Number, _ batch as :Number) be
    :Range(1, 16)[:fold acc be item + batch, iteration => (acc * 33 + item * 17 + batch * 13 + iteration * 7) mod 1000003]

record :Candidate as {
    id: :Number,
    score: :Number,
    metric: :Number computed by sqrt (score + 1),
    faction: :Text computed by "red" when id mod 2 = 0 otherwise "blue"
}

on Main(args) {
    emit Compute(batch: 1, checksum: 0)
}

on Compute(batch, checksum) {
    // Build immutable records through function calls and nested iterator loops.
    let candidates be :Range(1, $items)[:select item => :Candidate(id: item, score: score(item, batch))]
    let selected be candidates[:filter candidate where candidate.score mod 3 <> 0]
    let ordered be selected[:order by candidate => candidate.score descending]
    let scores be ordered[:select candidate => candidate.score]
    let total be scores[:reduce acc, value => acc + value]

    // Exercise grouping, map lookup, property access and another fold.
    let factions be ordered[:group by candidate => candidate.faction]
    let groupedCount be factions["red"][:count] + factions["blue"][:count]
    let distanceSum be ordered[:fold acc be 0, candidate => acc + candidate.metric]
    let report be [count: scores[:count], total: total, highest: scores[:first], lowest: scores[:last]]

    // Runtime literal parsing and formatting, without per-item console I/O.
    let restored be parse (report as :Text)
    if restored <> report or groupedCount <> report.count or distanceSum <= 0 {
        emit ConsoleErr("Benchmark validation failed in batch ", batch)
        emit ErrorCode(code: 1)
    } else {
        let nextChecksum be checksum + restored.total + restored.count + restored.highest + restored.lowest
        if batch < $rounds {
            emit Compute(batch: batch + 1, checksum: nextChecksum)
        } else if nextChecksum = $expected {
            emit ConsoleOut("Benchmark OK: rounds=", $rounds, ", candidates=", $rounds * $items, ", checksum=", nextChecksum)
        } else {
            emit ConsoleErr("Benchmark checksum mismatch: ", nextChecksum, "; expected ", $expected)
            emit ErrorCode(code: 1)
        }
    }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Main | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "args"
          value:
            type: ":List"
            items: []
    local:
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "1" } }, { name: checksum, value: { type: ":Number.int64", value: "0" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "2" } }, { name: checksum, value: { type: ":Number.int64", value: "45097314" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "3" } }, { name: checksum, value: { type: ":Number.int64", value: "89670416" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "4" } }, { name: checksum, value: { type: ":Number.int64", value: "133723563" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "5" } }, { name: checksum, value: { type: ":Number.int64", value: "176275401" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "6" } }, { name: checksum, value: { type: ":Number.int64", value: "219326703" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "7" } }, { name: checksum, value: { type: ":Number.int64", value: "261853793" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "8" } }, { name: checksum, value: { type: ":Number.int64", value: "303856671" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "9" } }, { name: checksum, value: { type: ":Number.int64", value: "344358099" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "10" } }, { name: checksum, value: { type: ":Number.int64", value: "384358675" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "11" } }, { name: checksum, value: { type: ":Number.int64", value: "423827041" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "12" } }, { name: checksum, value: { type: ":Number.int64", value: "463783907" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "13" } }, { name: checksum, value: { type: ":Number.int64", value: "502234925" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "14" } }, { name: checksum, value: { type: ":Number.int64", value: "540187290" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "15" } }, { name: checksum, value: { type: ":Number.int64", value: "577609644" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "16" } }, { name: checksum, value: { type: ":Number.int64", value: "616537218" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "17" } }, { name: checksum, value: { type: ":Number.int64", value: "655940583" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "18" } }, { name: checksum, value: { type: ":Number.int64", value: "695852765" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "19" } }, { name: checksum, value: { type: ":Number.int64", value: "737271260" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "20" } }, { name: checksum, value: { type: ":Number.int64", value: "780190967" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "21" } }, { name: checksum, value: { type: ":Number.int64", value: "823586465" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "22" } }, { name: checksum, value: { type: ":Number.int64", value: "867488581" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "23" } }, { name: checksum, value: { type: ":Number.int64", value: "912899209" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "24" } }, { name: checksum, value: { type: ":Number.int64", value: "958785628" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "25" } }, { name: checksum, value: { type: ":Number.int64", value: "1006173259" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "26" } }, { name: checksum, value: { type: ":Number.int64", value: "1054065309" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "27" } }, { name: checksum, value: { type: ":Number.int64", value: "1102442132" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "28" } }, { name: checksum, value: { type: ":Number.int64", value: "1152324692" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "29" } }, { name: checksum, value: { type: ":Number.int64", value: "1202695752" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "30" } }, { name: checksum, value: { type: ":Number.int64", value: "1251534907" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "31" } }, { name: checksum, value: { type: ":Number.int64", value: "1298873515" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "32" } }, { name: checksum, value: { type: ":Number.int64", value: "1346710063" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "33" } }, { name: checksum, value: { type: ":Number.int64", value: "1394022399" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "34" } }, { name: checksum, value: { type: ":Number.int64", value: "1440810523" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "35" } }, { name: checksum, value: { type: ":Number.int64", value: "1486098721" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "36" } }, { name: checksum, value: { type: ":Number.int64", value: "1531889257" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "37" } }, { name: checksum, value: { type: ":Number.int64", value: "1577155581" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "38" } }, { name: checksum, value: { type: ":Number.int64", value: "1621897693" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "39" } }, { name: checksum, value: { type: ":Number.int64", value: "1665135481" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "40" } }, { name: checksum, value: { type: ":Number.int64", value: "1707873854" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "41" } }, { name: checksum, value: { type: ":Number.int64", value: "1750081454" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "42" } }, { name: checksum, value: { type: ":Number.int64", value: "1792777554" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "43" } }, { name: checksum, value: { type: ":Number.int64", value: "1833944134" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "44" } }, { name: checksum, value: { type: ":Number.int64", value: "1873612552" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "45" } }, { name: checksum, value: { type: ":Number.int64", value: "1913774140" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "46" } }, { name: checksum, value: { type: ":Number.int64", value: "1954424228" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "47" } }, { name: checksum, value: { type: ":Number.int64", value: "1993542597" } }] }
      - { name: Compute, args: [{ name: batch, value: { type: ":Number.int64", value: "48" } }, { name: checksum, value: { type: ":Number.int64", value: "2031160605" } }] }
      - { name: ConsoleOut, args: [{ name: _, value: { type: ":Text", value: "Benchmark OK: rounds=" } }, { name: _, value: { type: ":Number.int64", value: "48" } }, { name: _, value: { type: ":Text", value: ", candidates=" } }, { name: _, value: { type: ":Number.int64", value: "6144" } }, { name: _, value: { type: ":Text", value: ", checksum=" } }, { name: _, value: { type: ":Number.int64", value: "2069276181" } }] }
performance:
  profiles:
    csharp-dotnet-release-macos-arm64:
      metrics:
        ast-build.elapsed:
          reference: 0.4631
          toleranceAbsolute: 0.115775
          unit: ms
        ast-build.allocated:
          reference: 119.6796875
          maximum: 125.6636719
          unit: KiB
        binary-build.elapsed:
          reference: 1.257
          toleranceAbsolute: 0.31425
          unit: ms
        binary-build.allocated:
          reference: 295.4140625
          maximum: 310.1847656
          unit: KiB
        program-load.elapsed:
          reference: 0.1754
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 23.703125
          maximum: 24.88828125
          unit: KiB
        compile.elapsed:
          reference: 1.8955
          toleranceAbsolute: 0.473875
          unit: ms
        compile.allocated:
          reference: 438.796875
          maximum: 460.7367188
          unit: KiB
        run.elapsed:
          reference: 140.6421
          toleranceAbsolute: 35.160525
          unit: ms
        run.allocated:
          reference: 135205.7812
          maximum: 141966.0703
          unit: KiB
        run.per-invoke-elapsed:
          reference: 7.032105
          toleranceAbsolute: 1.75802625
          unit: ms
        run.per-invoke-allocated:
          reference: 6760.289062
          maximum: 7098.303516
          unit: KiB
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 742626
          maximum: 779758
          unit: B
        compile.elapsed:
          reference: 1.359334
          toleranceAbsolute: 0.3398335
          unit: ms
        program-load.allocated:
          reference: 23494
          maximum: 24669
          unit: B
        program-load.elapsed:
          reference: 0.025958
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 90149640
          maximum: 94657122
          unit: B
        run.allocations:
          reference: 753000
          maximum: 790650
          unit: count
        run.elapsed:
          reference: 210.69675
          toleranceAbsolute: 52.6741875
          unit: ms
        run.per-invoke-allocated:
          reference: 4507482
          maximum: 4732857
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 10.5348375
          toleranceAbsolute: 2.633709375
          unit: ms/iteration
```

---

## Test: host data reads

This benchmark reads a handle parameter through a resolver, reads and changes an internal store in a transaction and
reads an external store lazily in a fold and a `for` loop.

### Case description

```yaml
gesBlock: case
id: case-0007
kind: performance
level: scenario
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
sources:
  - name: "host data reads.ges"
    program: main
handles:
  schemas: ["schema :Probe as { speed: :Number integer between 0 and 1000, mass: :Number integer between 0 and 1000 }\nhandle @Probe of :Probe with id :Number integer between 0 and 65535\nschema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32\n"]
  resolvers: [Probe]
  answers:
    - { handle: "@Probe:3", document: ":Schema(:Probe)\nspeed: 12\nmass: 5\n" }
  stores:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nh0: [name: 'Hull 0', armor: 10]\nh1: [name: 'Hull 1', armor: 17]\nh2: [name: 'Hull 2', armor: 24]\nh3: [name: 'Hull 3', armor: 31]\nh4: [name: 'Hull 4', armor: 38]\nh5: [name: 'Hull 5', armor: 45]\nh6: [name: 'Hull 6', armor: 52]\nh7: [name: 'Hull 7', armor: 59]\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
```

### Source code under test

```ges
module performancehostdata
record :Unit as { hp: :Number clamped between 0 and 999 default 0 }
handle @Unit of :Unit with id :Number integer between 1 and 999

on Tick(probe as @Probe, step as :Number) {
  let read be probe.speed * probe.mass + probe.speed
  transaction {
    set @Unit(1).hp to (@Unit(1).hp + read) mod 1000
    set @Unit(2).hp to step
  }
  let armor be @Hull[:values][:fold acc be 0, hull => acc + hull.armor]
  for hull in @Hull[:values] {
    if hull.armor < 0 {
      emit Invalid(name: hull.name)
    }
  }
  emit Done(read: read, step: @Unit(2).hp, armor: armor)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Tick | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - { name: probe, value: { type: ":Handle", value: "@Probe:3" } }
        - { name: step, value: { type: ":Number.int64", value: "7" } }
    local:
      - { name: Done, args: [{ name: read, value: { type: ":Number.int64", value: "72" } }, { name: step, value: { type: ":Number.int64", value: "7" } }, { name: armor, value: { type: ":Number.int64", value: "276" } }] }
performance:
  profiles:
    csharp-dotnet-release-macos-arm64:
      metrics:
        ast-build.elapsed:
          reference: 0.1942
          toleranceAbsolute: 0.05
          unit: ms
        ast-build.allocated:
          reference: 87.7734375
          maximum: 92.16210938
          unit: KiB
        binary-build.elapsed:
          reference: 0.4602
          toleranceAbsolute: 0.11505
          unit: ms
        binary-build.allocated:
          reference: 121.3125
          maximum: 127.378125
          unit: KiB
        program-load.elapsed:
          reference: 0.1615
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 125.3984375
          maximum: 131.66835937
          unit: KiB
        compile.elapsed:
          reference: 0.8099
          toleranceAbsolute: 0.202475
          unit: ms
        compile.allocated:
          reference: 332.8046875
          maximum: 349.44492188
          unit: KiB
        run.elapsed:
          reference: 59.3212
          toleranceAbsolute: 14.8303
          unit: ms
        run.allocated:
          reference: 69820.34375
          maximum: 73311.36094
          unit: KiB
        run.per-invoke-elapsed:
          reference: 0.0593212
          toleranceAbsolute: 0.05
          unit: ms
        run.per-invoke-allocated:
          reference: 69.82034375
          maximum: 73.31136094
          unit: KiB
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 367584
          maximum: 385964
          unit: B
        compile.elapsed:
          reference: 0.610792
          toleranceAbsolute: 0.152698
          unit: ms
        program-load.allocated:
          reference: 164357
          maximum: 172575
          unit: B
        program-load.elapsed:
          reference: 0.200625
          toleranceAbsolute: 0.05015625
          unit: ms
        run.allocated:
          reference: 63313000
          maximum: 66478650
          unit: B
        run.allocations:
          reference: 802000
          maximum: 842100
          unit: count
        run.elapsed:
          reference: 107.954
          toleranceAbsolute: 26.9885
          unit: ms
        run.per-invoke-allocated:
          reference: 63313
          maximum: 66479
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.107954
          toleranceAbsolute: 0.0269885
          unit: ms/iteration
```
