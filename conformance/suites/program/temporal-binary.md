---
formatVersion: 1
suiteId: program.temporal-binary
title: Date and time type kinds in binaries
kind: programBinary
level: atomic
categories: [conformance]
requires:
  optional: [temporal]
---

# Date and time type kinds in binaries

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

The [type kinds](../../../specs/Bytecode.md#registers-and-coercion) `0x40..0x46` are valid `Cast`, `CheckType` and `TypeOf`
operands and results, `ConstructData` accepts the seven constructor names with at most eight parameters, and the next
kind `0x47` is undefined.

---

## Test: temporal

A canonical program with a `Cast` and a `CheckType` to `Date`, a `ConstructData` of a Duration with all eight labels,
a `Cast` to `Duration`, a `CastUnit` to seconds and a `MemberAccess` of a part.

### Case description

```yaml
gesBlock: case
id: temporal
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-temporal
  resourceId: gesb-v1.temporal
  relativePath: GesbV1/temporal.gesb
  sha256: 1879FE8DEEBB5AE9F51BD0D5BD1A776852A32AF1C83AF746F8999743A73B9A46
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  compareCompiledRuntime: true
  derivation: "Canonical C# compilation without debug information."
```

### Source code under test

```ges
module temporal
on Start(value) {
  let date be value as :Date
  let span be :Duration(years: 1, months: 2, weeks: 3, days: 4, hours: 5, minutes: 6, seconds: 7, milliseconds: 8)
  emit Done(date: date, isDate: date is :Date, type: type of date, span: span, later: date + :Duration(months: 1), seconds: :Duration("PT90S") as :Quantity(s), week: date.week, text: span as :Text, zero: :Duration())
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| execute | Start | completion | |

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 1879FE8DEEBB5AE9F51BD0D5BD1A776852A32AF1C83AF746F8999743A73B9A46
  moduleName: temporal
  opaqueSectionCount: 0
steps:
  execute:
    input:
      args:
        - name: value
          value: { type: ":Text", value: "2026-12-16" }
    local:
      - name: Done
        args:
          - { name: date, value: { type: ":Date", value: "2026-12-16" } }
          - { name: isDate, value: { type: ":Boolean", value: true } }
          - { name: type, value: { type: ":Type", value: ":Date" } }
          - { name: span, value: { type: ":Duration", value: "P1Y2M25DT5H6M7.008S" } }
          - { name: later, value: { type: ":Date", value: "2027-01-16" } }
          - { name: seconds, value: { type: ":Quantity.int64", value: "90", unit: ":second" } }
          - { name: week, value: { type: ":Number.int64", value: "51" } }
          - { name: text, value: { type: ":Text", value: ":Duration(\"P1Y2M25DT5H6M7.008S\")" } }
          - { name: zero, value: { type: ":Duration", value: "PT0S" } }
```

---

## Test: temporal-invalid-kind

The type kind after `Duration` is undefined.

### Case description

```yaml
gesBlock: case
id: temporal-invalid-kind
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-temporal-invalid-kind
  resourceId: gesb-v1.temporal-invalid-kind
  relativePath: GesbV1/temporal-invalid-kind.gesb
  sha256: 883F5F37B2392BC454EA94A34A0637C9DAE058CE4B686180F61ED4E9163A516A
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace the type operand of instruction 1 (Cast) of temporal.gesb from 0x42 (Date) with 0x47 at file byte offset 485; all remaining bytes are unchanged."
```

### Source code under test

```ges
module temporal
on Start(value) {
  let date be value as :Date
  let span be :Duration(years: 1, months: 2, weeks: 3, days: 4, hours: 5, minutes: 6, seconds: 7, milliseconds: 8)
  emit Done(date: date, isDate: date is :Date, type: type of date, span: span, later: date + :Duration(months: 1), seconds: :Duration("PT90S") as :Quantity(s), week: date.week, text: span as :Text, zero: :Duration())
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 1
```

---

## Test: temporal-construct-nine-labels

A constructor takes at most eight parameters.

### Case description

```yaml
gesBlock: case
id: temporal-construct-nine-labels
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-temporal-construct-nine-labels
  resourceId: gesb-v1.temporal-construct-nine-labels
  relativePath: GesbV1/temporal-construct-nine-labels.gesb
  sha256: 56BEF794CB448B37DB4F82D0461DFE7E1FE416F4E7CDDEECF1645141FAB2CCFB
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace the argument list of instruction 10 (ConstructData of duration) of temporal.gesb with the nine-register list 7 at file byte offset 629 and its label list with the nine-string list 2 at file byte offset 631; all remaining bytes are unchanged."
```

### Source code under test

```ges
module temporal
on Start(value) {
  let date be value as :Date
  let span be :Duration(years: 1, months: 2, weeks: 3, days: 4, hours: 5, minutes: 6, seconds: 7, milliseconds: 8)
  emit Done(date: date, isDate: date is :Date, type: type of date, span: span, later: date + :Duration(months: 1), seconds: :Duration("PT90S") as :Quantity(s), week: date.week, text: span as :Text, zero: :Duration())
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 10
```
