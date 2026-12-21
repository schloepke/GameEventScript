---
formatVersion: 1
suiteId: performance.text-conversion
title: Text conversion allocation profiles
kind: performance
level: scenario
categories: [conformance, allocation]
---

# Text conversion allocation profiles

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

These paired N/2N workloads measure dynamic parsing and formatting separately from ordinary dispatch. Reused numeric inputs, normalization and unrecognized plain Text have a zero-allocation C# managed-thread profile after warmup. Percentage formatting and parsing measure 176 bytes per iteration on this profile and permit at most 192 bytes, including result and temporary strings. Other runtimes select their own instrumentation and budgets. The macOS correctness adapter echoes references without making an allocation measurement.

---

## Test: parse-integer-1000

This case executes 1000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "parse-integer-1000"
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be parse value
  if not (parsed is :Number and parsed = 12345) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "12345"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "12345"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "12345"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 71592
          maximum: 75172
          unit: B
        compile.elapsed:
          reference: 0.112584
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15113
          maximum: 15869
          unit: B
        program-load.elapsed:
          reference: 0.007875
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 107000
          maximum: 112350
          unit: B
        run.allocations:
          reference: 3000
          maximum: 3150
          unit: count
        run.elapsed:
          reference: 0.861667
          toleranceAbsolute: 0.21541675
          unit: ms
        run.per-invoke-allocated:
          reference: 107
          maximum: 113
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.000861667
          toleranceAbsolute: 0.00021541675
          unit: ms/iteration
```

---

## Test: parse-integer-2000

This case executes 2000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "parse-integer-2000"
performance:
  iterations: 2000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be parse value
  if not (parsed is :Number and parsed = 12345) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "12345"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "12345"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "12345"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 71592
          maximum: 75172
          unit: B
        compile.elapsed:
          reference: 0.110667
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15113
          maximum: 15869
          unit: B
        program-load.elapsed:
          reference: 0.007791
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 214000
          maximum: 224700
          unit: B
        run.allocations:
          reference: 6000
          maximum: 6300
          unit: count
        run.elapsed:
          reference: 1.724958
          toleranceAbsolute: 0.4312395
          unit: ms
        run.per-invoke-allocated:
          reference: 107
          maximum: 113
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.000862479
          toleranceAbsolute: 0.00021561975
          unit: ms/iteration
```

---

## Test: parse-plain-text-1000

This case executes 1000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "parse-plain-text-1000"
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be parse value
  if not (parsed is :Text and parsed = value) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "Hello, world"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "Hello, world"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "Hello, world"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 71435
          maximum: 75007
          unit: B
        compile.elapsed:
          reference: 0.113833
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15097
          maximum: 15852
          unit: B
        program-load.elapsed:
          reference: 0.007666
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 81000
          maximum: 85050
          unit: B
        run.allocations:
          reference: 2000
          maximum: 2100
          unit: count
        run.elapsed:
          reference: 0.810667
          toleranceAbsolute: 0.20266675
          unit: ms
        run.per-invoke-allocated:
          reference: 81
          maximum: 86
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.000810667
          toleranceAbsolute: 0.00020266675
          unit: ms/iteration
```

---

## Test: parse-plain-text-2000

This case executes 2000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "parse-plain-text-2000"
performance:
  iterations: 2000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be parse value
  if not (parsed is :Text and parsed = value) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "Hello, world"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "Hello, world"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "Hello, world"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 71435
          maximum: 75007
          unit: B
        compile.elapsed:
          reference: 0.112792
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15097
          maximum: 15852
          unit: B
        program-load.elapsed:
          reference: 0.00775
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 162000
          maximum: 170100
          unit: B
        run.allocations:
          reference: 4000
          maximum: 4200
          unit: count
        run.elapsed:
          reference: 1.627667
          toleranceAbsolute: 0.40691675
          unit: ms
        run.per-invoke-allocated:
          reference: 81
          maximum: 86
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.0008138335
          toleranceAbsolute: 0.000203458375
          unit: ms/iteration
```

---

## Test: cast-separated-number-1000

This case executes 1000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "cast-separated-number-1000"
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be value as :Number
  if not (parsed is :Number and parsed = 1234.5) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "1_234.5"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "1_234.5"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "1_234.5"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 72460
          maximum: 76083
          unit: B
        compile.elapsed:
          reference: 0.111875
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15113
          maximum: 15869
          unit: B
        program-load.elapsed:
          reference: 0.007708
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 72000
          maximum: 75600
          unit: B
        run.allocations:
          reference: 2000
          maximum: 2100
          unit: count
        run.elapsed:
          reference: 0.788584
          toleranceAbsolute: 0.197146
          unit: ms
        run.per-invoke-allocated:
          reference: 72
          maximum: 76
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.000788584
          toleranceAbsolute: 0.000197146
          unit: ms/iteration
```

---

## Test: cast-separated-number-2000

This case executes 2000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "cast-separated-number-2000"
performance:
  iterations: 2000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be value as :Number
  if not (parsed is :Number and parsed = 1234.5) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "1_234.5"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "1_234.5"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "1_234.5"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 72460
          maximum: 76083
          unit: B
        compile.elapsed:
          reference: 0.112792
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15113
          maximum: 15869
          unit: B
        program-load.elapsed:
          reference: 0.007584
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 144000
          maximum: 151200
          unit: B
        run.allocations:
          reference: 4000
          maximum: 4200
          unit: count
        run.elapsed:
          reference: 1.579458
          toleranceAbsolute: 0.3948645
          unit: ms
        run.per-invoke-allocated:
          reference: 72
          maximum: 76
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.000789729
          toleranceAbsolute: 0.00019743225
          unit: ms/iteration
```

---

## Test: cast-percentage-1000

This case executes 1000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "cast-percentage-1000"
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be value as :Percentage
  if not (parsed is :Percentage and parsed = 1.005%) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "1.005%"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "1.005%"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "1.005%"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 76107
          maximum: 79913
          unit: B
        compile.elapsed:
          reference: 0.121125
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15113
          maximum: 15869
          unit: B
        program-load.elapsed:
          reference: 0.007833
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 70000
          maximum: 73500
          unit: B
        run.allocations:
          reference: 2000
          maximum: 2100
          unit: count
        run.elapsed:
          reference: 0.856958
          toleranceAbsolute: 0.2142395
          unit: ms
        run.per-invoke-allocated:
          reference: 70
          maximum: 74
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.000856958
          toleranceAbsolute: 0.0002142395
          unit: ms/iteration
```

---

## Test: cast-percentage-2000

This case executes 2000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "cast-percentage-2000"
performance:
  iterations: 2000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be value as :Percentage
  if not (parsed is :Percentage and parsed = 1.005%) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "1.005%"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "1.005%"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Text"
                value: "1.005%"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 0
          maximum: 0
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 76107
          maximum: 79913
          unit: B
        compile.elapsed:
          reference: 0.120875
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15113
          maximum: 15869
          unit: B
        program-load.elapsed:
          reference: 0.007709
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 140000
          maximum: 147000
          unit: B
        run.allocations:
          reference: 4000
          maximum: 4200
          unit: count
        run.elapsed:
          reference: 1.713458
          toleranceAbsolute: 0.4283645
          unit: ms
        run.per-invoke-allocated:
          reference: 70
          maximum: 74
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.000856729
          toleranceAbsolute: 0.00021418225
          unit: ms/iteration
```

---

## Test: format-percentage-1000

This case executes 1000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "format-percentage-1000"
performance:
  iterations: 1000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be parse (value as :Text)
  if not (parsed is :Percentage and parsed = value) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Percentage"
            value: "0.1005"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Percentage"
                value: "0.1005"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Percentage"
                value: "0.1005"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 176000
          maximum: 192000
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 176000
          maximum: 192000
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 77219
          maximum: 81080
          unit: B
        compile.elapsed:
          reference: 0.123833
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15113
          maximum: 15869
          unit: B
        program-load.elapsed:
          reference: 0.00775
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 542000
          maximum: 569100
          unit: B
        run.allocations:
          reference: 11000
          maximum: 11550
          unit: count
        run.elapsed:
          reference: 2.140583
          toleranceAbsolute: 0.53514575
          unit: ms
        run.per-invoke-allocated:
          reference: 542
          maximum: 570
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.002140583
          toleranceAbsolute: 0.00053514575
          unit: ms/iteration
```

---

## Test: format-percentage-2000

This case executes 2000 dynamic conversions with reused input. A failed conversion emits Wrong and therefore fails correctness before allocation is evaluated.

### Case description

```yaml
gesBlock: case
id: "format-percentage-2000"
performance:
  iterations: 2000
  warmupIterations: 100
  compileWarmupIterations: 3
  observeRuntime: false
sources:
  - name: "conversion.ges"
    program: "main"
```

### Source code under test

```ges
module allocationconversion
on Start(value) {
  let parsed be parse (value as :Text)
  if not (parsed is :Percentage and parsed = value) { emit Wrong(value: parsed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| dispatch | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  dispatch:
    input:
      args:
        - name: "value"
          value:
            type: ":Percentage"
            value: "0.1005"
    accepted: true
    local: []
    outbound: []
    paused: false
    runtimeLimits:
      exclude:
        - any: true
    diagnostics: []
    trace:
      - event: "dispatchStarted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Percentage"
                value: "0.1005"
        signatureId: "Start(value)"
      - event: "dispatchCompleted"
        id: "1"
        message:
          name: "Start"
          args:
            - name: "value"
              value:
                type: ":Percentage"
                value: "0.1005"
        signatureId: "Start(value)"
performance:
  profiles:
    csharp-dotnet-release-managed:
      metrics:
        run.allocated:
          reference: 352000
          maximum: 384000
          unit: "B"
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.allocated:
          reference: 352000
          maximum: 384000
          unit: "B"
    swift-6.4-release-macos27-arm64-m3max:
      metrics:
        compile.allocated:
          reference: 77219
          maximum: 81080
          unit: B
        compile.elapsed:
          reference: 0.123292
          toleranceAbsolute: 0.05
          unit: ms
        program-load.allocated:
          reference: 15113
          maximum: 15869
          unit: B
        program-load.elapsed:
          reference: 0.007625
          toleranceAbsolute: 0.05
          unit: ms
        run.allocated:
          reference: 1084000
          maximum: 1138200
          unit: B
        run.allocations:
          reference: 22000
          maximum: 23100
          unit: count
        run.elapsed:
          reference: 4.274958
          toleranceAbsolute: 1.0687395
          unit: ms
        run.per-invoke-allocated:
          reference: 542
          maximum: 570
          unit: B/iteration
        run.per-invoke-elapsed:
          reference: 0.002137479
          toleranceAbsolute: 0.00053436975
          unit: ms/iteration
```
