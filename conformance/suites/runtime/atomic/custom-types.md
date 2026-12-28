---
formatVersion: 1
suiteId: "runtime.atomic.custom-types"
title: "RuntimeAtomicCustomTypes"
categories: [conformance]
---

# RuntimeAtomicCustomTypes

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite isolates custom record types, constructors, fields, and type checks.

---

## Test: create custom record with computed field and casts

This runtime case exercises “create custom record with computed field and casts” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0001
kind: scriptApi
level: atomic
requires:
  core: [external-types]
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "create custom record with computed field and casts.ges"
    program: main
```

### Source code under test

```ges
module atomiccreatecustomrecord
record :Gauge as {
  current: :Number clamped between 0 and maximum,
  maximum: :Number clamped between 0 and infinity,
  percentage: :Percentage computed by
    0% when maximum <= 0,
    otherwise (current / maximum) as :Percentage
}

on Start {
  let gauge be :Gauge(current: 125, maximum: 100)
  let gaugeFromMap be ([current: 125, maximum: 100]) as :Gauge
  let gaugeList be (gauge) as :List
  let gaugeMap be (gauge) as :Map
  emit Done(gauge: gauge, current: gauge.current, percentage: gauge.percentage, gaugeFromMap: gaugeFromMap, fromMapCurrent: gaugeFromMap.current, fromMapPercentage: gaugeFromMap.percentage, fromMapIsGauge: gaugeFromMap is :Gauge, gaugeList: gaugeList, gaugeListLength: gaugeList[:count], gaugeMap: gaugeMap, mapCurrent: gaugeMap.current, mapPercentage: gaugeMap.percentage, recordKeys: gauge[:keys], recordValues: gauge[:values], recordEntries: gauge[:entries], isGauge: gauge is :Gauge, isAim: gauge is :Aim)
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
          - name: "gauge"
            value:
              type: ":Gauge"
              entries:
                - key: "current"
                  value:
                    type: ":Number.int64"
                    value: "100"
                - key: "maximum"
                  value:
                    type: ":Number.int64"
                    value: "100"
                - key: "percentage"
                  value:
                    type: ":Percentage"
                    value: "1"
          - name: "current"
            value:
              type: ":Number.int64"
              value: "100"
          - name: "percentage"
            value:
              type: ":Percentage"
              value: "1"
          - name: "gaugeFromMap"
            value:
              type: ":Gauge"
              entries:
                - key: "current"
                  value:
                    type: ":Number.int64"
                    value: "100"
                - key: "maximum"
                  value:
                    type: ":Number.int64"
                    value: "100"
                - key: "percentage"
                  value:
                    type: ":Percentage"
                    value: "1"
          - name: "fromMapCurrent"
            value:
              type: ":Number.int64"
              value: "100"
          - name: "fromMapPercentage"
            value:
              type: ":Percentage"
              value: "1"
          - name: "fromMapIsGauge"
            value:
              type: ":Boolean"
              value: true
          - name: "gaugeList"
            value:
              type: ":List"
              items: []
          - name: "gaugeListLength"
            value:
              type: ":Number.int64"
              value: "0"
          - name: "gaugeMap"
            value:
              type: ":Map"
              entries:
                - key: "current"
                  value:
                    type: ":Number.int64"
                    value: "100"
                - key: "maximum"
                  value:
                    type: ":Number.int64"
                    value: "100"
                - key: "percentage"
                  value:
                    type: ":Percentage"
                    value: "1"
          - name: "mapCurrent"
            value:
              type: ":Number.int64"
              value: "100"
          - name: "mapPercentage"
            value:
              type: ":Percentage"
              value: "1"
          - name: "recordKeys"
            value:
              type: ":List"
              items:
                - type: ":Text"
                  value: "current"
                - type: ":Text"
                  value: "maximum"
                - type: ":Text"
                  value: "percentage"
          - name: "recordValues"
            value:
              type: ":List"
              items:
                - type: ":Number.int64"
                  value: "100"
                - type: ":Number.int64"
                  value: "100"
                - type: ":Percentage"
                  value: "1"
          - name: "recordEntries"
            value:
              type: ":List"
              items:
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "current"
                    - key: "value"
                      value:
                        type: ":Number.int64"
                        value: "100"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "maximum"
                    - key: "value"
                      value:
                        type: ":Number.int64"
                        value: "100"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "percentage"
                    - key: "value"
                      value:
                        type: ":Percentage"
                        value: "1"
          - name: "isGauge"
            value:
              type: ":Boolean"
              value: true
          - name: "isAim"
            value:
              type: ":Boolean"
              value: false
```

---

## Test: create record with positional constructor and computed field

This runtime case exercises “create record with positional constructor and computed field” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0002
kind: scriptApi
level: atomic
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "create record with positional constructor and computed field.ges"
    program: main
```

### Source code under test

```ges
module atomiccreaterecordconstructor
record :Stat as {
  _ base: :Number clamped between 0 and cap,
  cap: :Number clamped between 1 and 99,
  bonus: :Number,
  total: :Number computed by base + bonus,
  label: :Text
}

on Start {
  let stat be :Stat(15, cap: 10, bonus: 3, label: 'hp')
  let statMap be (stat) as :Map
  let statList be (stat) as :List
  emit Done(stat: stat, base: stat.base, cap: stat.cap, bonus: stat.bonus, total: stat.total, label: stat.label, map: statMap, mapTotal: statMap.total, listLen: statList[:count], keys: stat[:keys], values: stat[:values], entries: stat[:entries], isStat: stat is :Stat, isGauge: stat is :Gauge, nothing: stat.missing)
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
          - name: "stat"
            value:
              type: ":Stat"
              entries:
                - key: "base"
                  value:
                    type: ":Number.int64"
                    value: "10"
                - key: "bonus"
                  value:
                    type: ":Number.int64"
                    value: "3"
                - key: "cap"
                  value:
                    type: ":Number.int64"
                    value: "10"
                - key: "label"
                  value:
                    type: ":Text"
                    value: "hp"
                - key: "total"
                  value:
                    type: ":Number.int64"
                    value: "13"
          - name: "base"
            value:
              type: ":Number.int64"
              value: "10"
          - name: "cap"
            value:
              type: ":Number.int64"
              value: "10"
          - name: "bonus"
            value:
              type: ":Number.int64"
              value: "3"
          - name: "total"
            value:
              type: ":Number.int64"
              value: "13"
          - name: "label"
            value:
              type: ":Text"
              value: "hp"
          - name: "map"
            value:
              type: ":Map"
              entries:
                - key: "base"
                  value:
                    type: ":Number.int64"
                    value: "10"
                - key: "bonus"
                  value:
                    type: ":Number.int64"
                    value: "3"
                - key: "cap"
                  value:
                    type: ":Number.int64"
                    value: "10"
                - key: "label"
                  value:
                    type: ":Text"
                    value: "hp"
                - key: "total"
                  value:
                    type: ":Number.int64"
                    value: "13"
          - name: "mapTotal"
            value:
              type: ":Number.int64"
              value: "13"
          - name: "listLen"
            value:
              type: ":Number.int64"
              value: "0"
          - name: "keys"
            value:
              type: ":List"
              items:
                - type: ":Text"
                  value: "base"
                - type: ":Text"
                  value: "bonus"
                - type: ":Text"
                  value: "cap"
                - type: ":Text"
                  value: "label"
                - type: ":Text"
                  value: "total"
          - name: "values"
            value:
              type: ":List"
              items:
                - type: ":Number.int64"
                  value: "10"
                - type: ":Number.int64"
                  value: "3"
                - type: ":Number.int64"
                  value: "10"
                - type: ":Text"
                  value: "hp"
                - type: ":Number.int64"
                  value: "13"
          - name: "entries"
            value:
              type: ":List"
              items:
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "base"
                    - key: "value"
                      value:
                        type: ":Number.int64"
                        value: "10"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "bonus"
                    - key: "value"
                      value:
                        type: ":Number.int64"
                        value: "3"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "cap"
                    - key: "value"
                      value:
                        type: ":Number.int64"
                        value: "10"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "label"
                    - key: "value"
                      value:
                        type: ":Text"
                        value: "hp"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "total"
                    - key: "value"
                      value:
                        type: ":Number.int64"
                        value: "13"
          - name: "isStat"
            value:
              type: ":Boolean"
              value: true
          - name: "isGauge"
            value:
              type: ":Boolean"
              value: false
          - name: "nothing"
            value:
              type: ":Nothing"
```

---

## Test: create external type with computed field and casts

This runtime case exercises “create external type with computed field and casts” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0003
kind: scriptApi
level: atomic
requires:
  core: [external-types]
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "create external type with computed field and casts.ges"
    program: main
```

### Source code under test

```ges
module atomiccreateexternaltype
on Start {
  let aim be :Aim(range: 12m, bearing: 90°, steps: 4m, direction: :Vector(1m, 2m, 3m))
  let aimList be (aim) as :List
  let aimMap be (aim) as :Map
  emit Done(aim: aim, bearing: aim.bearing, checksum: aim.checksum, directionZ: aim.direction.z, aimList: aimList, aimListLength: aimList[:count], aimMap: aimMap, mapChecksum: aimMap.checksum, mapDirectionZ: aimMap.direction.z, aimKeys: aim[:keys], aimValues: aim[:values], aimEntries: aim[:entries], isAim: aim is :Aim, isGauge: aim is :Gauge)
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
          - name: "aim"
            value:
              type: ":Aim"
              entries:
                - key: "bearing"
                  value:
                    type: ":Quantity.int64"
                    unit: ":degree"
                    value: "90"
                - key: "checksum"
                  value:
                    type: ":Number.int64"
                    value: "106"
                - key: "direction"
                  value:
                    type: ":Vector"
                    unit: ":meter"
                    x: "1"
                    y: "2"
                    z: "3"
                - key: "range"
                  value:
                    type: ":Quantity.int64"
                    unit: ":meter"
                    value: "12"
                - key: "steps"
                  value:
                    type: ":Quantity.int64"
                    unit: ":meter"
                    value: "4"
          - name: "bearing"
            value:
              type: ":Quantity.int64"
              unit: ":degree"
              value: "90"
          - name: "checksum"
            value:
              type: ":Number.int64"
              value: "106"
          - name: "directionZ"
            value:
              type: ":Quantity.int64"
              unit: ":meter"
              value: "3"
          - name: "aimList"
            value:
              type: ":List"
              items: []
          - name: "aimListLength"
            value:
              type: ":Number.int64"
              value: "0"
          - name: "aimMap"
            value:
              type: ":Map"
              entries:
                - key: "bearing"
                  value:
                    type: ":Quantity.int64"
                    unit: ":degree"
                    value: "90"
                - key: "checksum"
                  value:
                    type: ":Number.int64"
                    value: "106"
                - key: "direction"
                  value:
                    type: ":Vector"
                    unit: ":meter"
                    x: "1"
                    y: "2"
                    z: "3"
                - key: "range"
                  value:
                    type: ":Quantity.int64"
                    unit: ":meter"
                    value: "12"
                - key: "steps"
                  value:
                    type: ":Quantity.int64"
                    unit: ":meter"
                    value: "4"
          - name: "mapChecksum"
            value:
              type: ":Number.int64"
              value: "106"
          - name: "mapDirectionZ"
            value:
              type: ":Quantity.int64"
              unit: ":meter"
              value: "3"
          - name: "aimKeys"
            value:
              type: ":List"
              items:
                - type: ":Text"
                  value: "bearing"
                - type: ":Text"
                  value: "checksum"
                - type: ":Text"
                  value: "direction"
                - type: ":Text"
                  value: "range"
                - type: ":Text"
                  value: "steps"
          - name: "aimValues"
            value:
              type: ":List"
              items:
                - type: ":Quantity.int64"
                  unit: ":degree"
                  value: "90"
                - type: ":Number.int64"
                  value: "106"
                - type: ":Vector"
                  unit: ":meter"
                  x: "1"
                  y: "2"
                  z: "3"
                - type: ":Quantity.int64"
                  unit: ":meter"
                  value: "12"
                - type: ":Quantity.int64"
                  unit: ":meter"
                  value: "4"
          - name: "aimEntries"
            value:
              type: ":List"
              items:
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "bearing"
                    - key: "value"
                      value:
                        type: ":Quantity.int64"
                        unit: ":degree"
                        value: "90"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "checksum"
                    - key: "value"
                      value:
                        type: ":Number.int64"
                        value: "106"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "direction"
                    - key: "value"
                      value:
                        type: ":Vector"
                        unit: ":meter"
                        x: "1"
                        y: "2"
                        z: "3"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "range"
                    - key: "value"
                      value:
                        type: ":Quantity.int64"
                        unit: ":meter"
                        value: "12"
                - type: ":Map"
                  entries:
                    - key: "key"
                      value:
                        type: ":Text"
                        value: "steps"
                    - key: "value"
                      value:
                        type: ":Quantity.int64"
                        unit: ":meter"
                        value: "4"
          - name: "isAim"
            value:
              type: ":Boolean"
              value: true
          - name: "isGauge"
            value:
              type: ":Boolean"
              value: false
```

---

## Test: cast map into custom record constructor

This runtime case exercises “cast map into custom record constructor” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0004
kind: scriptApi
level: atomic
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "cast map into custom record constructor.ges"
    program: main
```

### Source code under test

```ges
module atomiccastmaptorecord
record :Gauge as {
  current: :Number clamped between 0 and maximum,
  maximum: :Number clamped between 0 and infinity,
  percentage: :Percentage computed by
    0% when maximum <= 0,
    otherwise (current / maximum) as :Percentage
}

on Start {
  let raw be [current: 125, maximum: 100]
  let gauge be (raw) as :Gauge
  emit Done(gauge: gauge, current: gauge.current, maximum: gauge.maximum, percentage: gauge.percentage, isGauge: gauge is :Gauge)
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
          - name: "gauge"
            value:
              type: ":Gauge"
              entries:
                - key: "current"
                  value:
                    type: ":Number.int64"
                    value: "100"
                - key: "maximum"
                  value:
                    type: ":Number.int64"
                    value: "100"
                - key: "percentage"
                  value:
                    type: ":Percentage"
                    value: "1"
          - name: "current"
            value:
              type: ":Number.int64"
              value: "100"
          - name: "maximum"
            value:
              type: ":Number.int64"
              value: "100"
          - name: "percentage"
            value:
              type: ":Percentage"
              value: "1"
          - name: "isGauge"
            value:
              type: ":Boolean"
              value: true
```

---

## Test: r23-used-record-cast-consumes-random

This case checks random consumption when the computed Record field is used in a message.

### Case description

```yaml
gesBlock: case
id: r23-used-record-cast-consumes-random
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
random:
  sequence: ["2", "5"]
```

### Source code under test

```ges
record :Sample as { value: :Number, rolled: :Number computed by random 1 to 6 }
on Start(value) {
  let data be [value: value]
  let a be value
  let b be value
  let c be value
  let converted be data as :Sample
  emit Done(rolled: converted.rolled, next: random 1 to 6, a: a, b: b, c: c)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "rolled"
            value:
              type: ":Number.int64"
              value: "2"
          - name: "next"
            value:
              type: ":Number.int64"
              value: "5"
          - name: "a"
            value:
              type: ":Number.int64"
              value: "42"
          - name: "b"
            value:
              type: ":Number.int64"
              value: "42"
          - name: "c"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r23-used-record-cast-keeps-parse-limit

This case checks that a Record conversion whose result is required stops the handler when literal parsing reaches its depth limit.

### Case description

```yaml
gesBlock: case
id: "r23-used-record-cast-keeps-parse-limit"
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
comparison:
  binary64:
    mode: "ulp"
    maxUlps: 0
```

### Source code under test

```ges
record :Parsed as { value: :Text, result: :List computed by parse value }
on Start(value) {
  let data be [value: value]
  let a be value
  let b be value
  let c be value
  emit Before
  emit After(result: (data as :Parsed).result, a: a, b: b, c: c)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[0]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]"
    local:
      - name: "Before"
        args: []
    runtimeLimits:
      include:
        - name: "MaxLiteralDepth"
```

---

## Test: discarded-record-retains-direct-effect

This case checks that a discarded Record cast preserves its computed extension invocation.

### Case description

```yaml
gesBlock: case
id: discarded-record-retains-direct-effect
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
record :Sample as { value: :Number, result: :Number computed by :test.notify(value) }
on Start(value) {
  emit Before
  [value: value] as :Sample
  emit After
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "42" }
    local:
      - name: Before
      - name: Effect
        args:
          - name: value
            value: { type: ":Number.int64", value: "42" }
      - name: After
```

---

## Test: discarded-record-retains-transitive-effect

This case checks that an extension effect propagates through forward function calls to a discarded Record cast.

### Case description

```yaml
gesBlock: case
id: discarded-record-retains-transitive-effect
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
record :Sample as { value: :Number, result: :Number computed by forward(value) }
function forward(_ value) be finish(value)
function finish(_ value) be :test.notify(value)
on Start(value) {
  emit Before
  [value: value] as :Sample
  emit After
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "42" }
    local:
      - name: Before
      - name: Effect
        args:
          - name: value
            value: { type: ":Number.int64", value: "42" }
      - name: After
```

---

## Test: discarded-record-retains-nested-constructor-effect

This case checks that an effect propagates through a nested Record constructor.

### Case description

```yaml
gesBlock: case
id: discarded-record-retains-nested-constructor-effect
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
record :Outer as { value: :Number, inner: :Inner computed by :Inner(value: value) }
record :Inner as { value: :Number, result: :Number computed by :test.notify(value) }
on Start(value) {
  emit Before
  [value: value] as :Outer
  emit After
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "42" }
    local:
      - name: Before
      - name: Effect
        args:
          - name: value
            value: { type: ":Number.int64", value: "42" }
      - name: After
```

---

## Test: discarded-record-retains-nested-cast-effect

This case checks that an effect propagates through a nested Record cast.

### Case description

```yaml
gesBlock: case
id: discarded-record-retains-nested-cast-effect
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
record :Outer as { value: :Number, inner: :Inner computed by [value: value] as :Inner }
record :Inner as { value: :Number, result: :Number computed by :test.notify(value) }
on Start(value) {
  emit Before
  [value: value] as :Outer
  emit After
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "42" }
    local:
      - name: Before
      - name: Effect
        args:
          - name: value
            value: { type: ":Number.int64", value: "42" }
      - name: After
```

---

## Test: discarded-pure-cast-retains-input-effect

This case checks that an effect in the input expression survives removal of a pure conversion.

### Case description

```yaml
gesBlock: case
id: discarded-pure-cast-retains-input-effect
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
record :Sample as { value: :Number }
on Start(value) {
  emit Before
  (:test.notify(value)) as :Sample
  emit After
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "42" }
    local:
      - name: Before
      - name: Effect
        args:
          - name: value
            value: { type: ":Number.int64", value: "42" }
      - name: After
```

---

## Test: external-declared-fields-keep-nothing

This case checks that Nothing stays Nothing for every declared external field type, both as a constructor argument and as a direct field value, while present values still follow their declared types.

### Case description

```yaml
gesBlock: case
id: external-declared-fields-keep-nothing
kind: scriptApi
level: atomic
requires:
  core: [external-types]
sources:
  - name: "external declared fields keep nothing.ges"
    program: main
```

### Source code under test

```ges
module externaldeclaredfieldskeepnothing
on Start(missing) {
  let absentProbe be :OptionalProbe(mount: missing, label: missing, armed: missing, share: missing, power: missing)
  let textProbe be :OptionalProbe(mount: 'gun', label: #gun, armed: 1, share: 0.5, power: 3)
  let tagProbe be :OptionalProbe(mount: #turret, label: 'turret', armed: false, share: 25%, power: 2kW)
  emit Empty(mount: absentProbe.mount, mountIsNothing: absentProbe.mount is nothing, label: absentProbe.label, armed: absentProbe.armed, share: absentProbe.share, power: absentProbe.power, stall: absentProbe.stall, stallIsNothing: absentProbe.stall is nothing, fields: absentProbe as :Map)
  emit Full(mount: textProbe.mount, label: textProbe.label, armed: textProbe.armed, share: textProbe.share, power: textProbe.power, stall: textProbe.stall)
  emit Tagged(mount: tagProbe.mount, label: tagProbe.label, armed: tagProbe.armed, share: tagProbe.share, power: tagProbe.power)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: missing
          value: { type: ":Nothing" }
    local:
      - name: Empty
        args:
          - name: mount
            value: { type: ":Nothing" }
          - name: mountIsNothing
            value: { type: ":Boolean", value: true }
          - name: label
            value: { type: ":Nothing" }
          - name: armed
            value: { type: ":Nothing" }
          - name: share
            value: { type: ":Nothing" }
          - name: power
            value: { type: ":Nothing" }
          - name: stall
            value: { type: ":Nothing" }
          - name: stallIsNothing
            value: { type: ":Boolean", value: true }
          - name: fields
            value: { type: ":Map", entries: [] }
      - name: Full
        args:
          - name: mount
            value: { type: ":Tag", value: "gun" }
          - name: label
            value: { type: ":Text", value: "#gun" }
          - name: armed
            value: { type: ":Boolean", value: true }
          - name: share
            value: { type: ":Percentage", value: "0.5" }
          - name: power
            value: { type: ":Quantity.int64", unit: ":watt", value: "3" }
          - name: stall
            value: { type: ":Nothing" }
      - name: Tagged
        args:
          - name: mount
            value: { type: ":Tag", value: "turret" }
          - name: label
            value: { type: ":Text", value: "turret" }
          - name: armed
            value: { type: ":Boolean", value: false }
          - name: share
            value: { type: ":Percentage", value: "0.25" }
          - name: power
            value: { type: ":Quantity.int64", unit: ":watt", value: "2000" }
```

---

## Test: external-constructors-pass-failures-on

> **Since: Unreleased**

A failure given to a parameter of an external constructor is the constructor's result, whatever the declared type; a plain nothing given to `:Text` is its text.

### Case description

```yaml
gesBlock: case
id: external-constructors-pass-failures-on
kind: scriptApi
level: atomic
requires:
  core: [external-types]
sources:
  - name: "external constructors pass failures on.ges"
    program: main
```

### Source code under test

```ges
module externalconstructorspassfailureson
on Start {
  let f be :Failure(#f)
  emit Texts(text: failure of :DeclaredProbe(name: f), plain: :DeclaredProbe(name: nothing) is failure)
  emit Others(tag: failure of :OptionalProbe(mount: f, label: 'a', armed: true, share: 1%, power: 1W), text: failure of :OptionalProbe(mount: #a, label: f, armed: true, share: 1%, power: 1W), boolean: failure of :OptionalProbe(mount: #a, label: 'a', armed: f, share: 1%, power: 1W), quantity: failure of :OptionalProbe(mount: #a, label: 'a', armed: true, share: 1%, power: f))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Texts", "args": [{"name": "text", "value": {"type": ":Tag", "value": "f"}}, {"name": "plain", "value": {"type": ":Boolean", "value": false}}]}
      - {"name": "Others", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "f"}}, {"name": "text", "value": {"type": ":Tag", "value": "f"}}, {"name": "boolean", "value": {"type": ":Tag", "value": "f"}}, {"name": "quantity", "value": {"type": ":Tag", "value": "f"}}]}
    diagnostics: []
```

---

## Test: external-number-declarations-keep-units

A constructor parameter or field declared as a Number without a unit keeps a Quantity's unit and makes the value
binary64, as a Point or Vector declaration without a unit keeps its unit; a unitless value stays unitless.

### Case description

```yaml
gesBlock: case
id: external-number-declarations-keep-units
kind: scriptApi
level: atomic
requires:
  core: [external-types]
sources:
  - name: "external number declarations keep units.ges"
    program: main
```

### Source code under test

```ges
module externalnumberdeclarationskeepunits
on Start {
  let meters be :NumberProbe(value: 5m)
  let plain be :NumberProbe(value: 2)
  emit Fields(value: meters.value, sum: meters.value + 1m, plain: plain.value, stored: meters.stored)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: "Fields"
        args:
          - name: "value"
            value:
              type: ":Quantity.int64"
              value: "5"
              unit: ":meter"
          - name: "sum"
            value:
              type: ":Quantity.int64"
              value: "6"
              unit: ":meter"
          - name: "plain"
            value:
              type: ":Number.int64"
              value: "2"
          - name: "stored"
            value:
              type: ":Quantity.int64"
              value: "3"
              unit: ":meter"
```

---

## Test: external-field-reads-follow-declared-types

This case checks that values returned by an external field follow the field's declared type, both for direct reads and for Map materialization.

### Case description

```yaml
gesBlock: case
id: external-field-reads-follow-declared-types
kind: scriptApi
level: atomic
requires:
  core: [external-types]
sources:
  - name: "external field reads follow declared types.ges"
    program: main
```

### Source code under test

```ges
module externalfieldreadsfollowdeclaredtypes
on Start {
  let probe be :DeclaredProbe(name: 'probe')
  emit Fields(name: probe.name, power: probe.power, heading: probe.heading, ratio: probe.ratio, label: probe.label, kind: probe.kind, ready: probe.ready, fields: probe as :Map)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args: []
    local:
      - name: Fields
        args:
          - name: name
            value: { type: ":Text", value: "probe" }
          - name: power
            value: { type: ":Quantity.int64", unit: ":watt", value: "3" }
          - name: heading
            value: { type: ":Vector", unit: ":meter", x: "1", y: "2", z: "3" }
          - name: ratio
            value: { type: ":Percentage", value: "0.5" }
          - name: label
            value: { type: ":Text", value: "#gun" }
          - name: kind
            value: { type: ":Tag", value: "turret" }
          - name: ready
            value: { type: ":Boolean", value: true }
          - name: fields
            value:
              type: ":Map"
              entries:
                - key: heading
                  value: { type: ":Vector", unit: ":meter", x: "1", y: "2", z: "3" }
                - key: kind
                  value: { type: ":Tag", value: "turret" }
                - key: label
                  value: { type: ":Text", value: "#gun" }
                - key: name
                  value: { type: ":Text", value: "probe" }
                - key: power
                  value: { type: ":Quantity.int64", unit: ":watt", value: "3" }
                - key: ratio
                  value: { type: ":Percentage", value: "0.5" }
                - key: ready
                  value: { type: ":Boolean", value: true }
```

---

## Test: record-field-defaults-fill-left-out-arguments

A field with `default` takes its default when its constructor argument is left out or gives nothing, in a static call,
a Map cast and `parse`; the default sees earlier fields, is cast and clamped like an argument, and a given argument
keeps its value.

### Case description

```yaml
gesBlock: case
id: record-field-defaults-fill-left-out-arguments
kind: scriptApi
level: atomic
sources:
  - name: "record field defaults fill left out arguments.ges"
    program: main
```

### Source code under test

```ges
module recordfielddefaults
record :Wave as {
  origin: :Number,
  bearing: :Number clamped between 0 and 360 default 400,
  range: :Number default origin * 2,
  name: :Text default 'w' + 'ave'
}

on Start {
  let left be :Wave(origin: 1)
  let given be :Wave(origin: 2, bearing: 10, range: 5, name: nothing)
  let cast be [origin: 3] as :Wave
  let parsed be parse ':Wave(origin: 4)'
  emit Waves(left: left, given: given, cast: cast, parsed: parsed)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: "Waves"
        args:
          - name: "left"
            value:
              type: ":Wave"
              entries:
                - { key: bearing, value: { type: ":Number.int64", value: "360" } }
                - { key: name, value: { type: ":Text", value: "wave" } }
                - { key: origin, value: { type: ":Number.int64", value: "1" } }
                - { key: range, value: { type: ":Number.int64", value: "2" } }
          - name: "given"
            value:
              type: ":Wave"
              entries:
                - { key: bearing, value: { type: ":Number.int64", value: "10" } }
                - { key: name, value: { type: ":Text", value: "wave" } }
                - { key: origin, value: { type: ":Number.int64", value: "2" } }
                - { key: range, value: { type: ":Number.int64", value: "5" } }
          - name: "cast"
            value:
              type: ":Wave"
              entries:
                - { key: bearing, value: { type: ":Number.int64", value: "360" } }
                - { key: name, value: { type: ":Text", value: "wave" } }
                - { key: origin, value: { type: ":Number.int64", value: "3" } }
                - { key: range, value: { type: ":Number.int64", value: "6" } }
          - name: "parsed"
            value:
              type: ":Wave"
              entries:
                - { key: bearing, value: { type: ":Number.int64", value: "360" } }
                - { key: name, value: { type: ":Text", value: "wave" } }
                - { key: origin, value: { type: ":Number.int64", value: "4" } }
                - { key: range, value: { type: ":Number.int64", value: "8" } }
```

---

## Test: record-list-fields-bound-and-fill

A `:List(T)` field casts each element to `T`; `max n` rejects a longer List and `exactly n` pads a shorter one with its
fill element, the cast default. A List that is too long, or an element that does not convert, makes the field nothing,
in a static call, a Map cast and `parse` alike.

### Case description

```yaml
gesBlock: case
id: record-list-fields-bound-and-fill
kind: scriptApi
level: atomic
sources:
  - name: "record list fields bound and fill.ges"
    program: main
```

### Source code under test

```ges
module recordlistfields
record :Grid as {
  cells: :List(:Number) exactly 3 default 1,
  tags: :List(:Text) max 2 default []
}

on Start {
  let filled be :Grid(cells: [5], tags: ['a'])
  let omitted be :Grid()
  let tooLong be :Grid(cells: [1, 2, 3, 4], tags: ['a', 'b', 'c'])
  let cast be :Grid(cells: ['7', 8], tags: [1])
  let map be [cells: [2, 2, 2], tags: ['z']] as :Grid
  let parsed be parse ':Grid(cells: [3])'
  emit Grids(filled: filled, omitted: omitted, tooLong: tooLong, cast: cast, map: map, parsed: parsed)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: "Grids"
        args:
          - name: "filled"
            value:
              type: ":Grid"
              entries:
                - { key: cells, value: { type: ":List", items: [{ type: ":Number.int64", value: "5" }, { type: ":Number.int64", value: "1" }, { type: ":Number.int64", value: "1" }] } }
                - { key: tags, value: { type: ":List", items: [{ type: ":Text", value: "a" }] } }
          - name: "omitted"
            value:
              type: ":Grid"
              entries:
                - { key: cells, value: { type: ":List", items: [{ type: ":Number.int64", value: "1" }, { type: ":Number.int64", value: "1" }, { type: ":Number.int64", value: "1" }] } }
                - { key: tags, value: { type: ":List", items: [] } }
          - name: "tooLong"
            value:
              type: ":Grid"
              entries:
                - { key: cells, value: { type: ":Nothing" } }
                - { key: tags, value: { type: ":Nothing" } }
          - name: "cast"
            value:
              type: ":Grid"
              entries:
                - { key: cells, value: { type: ":List", items: [{ type: ":Number.int64", value: "7" }, { type: ":Number.int64", value: "8" }, { type: ":Number.int64", value: "1" }] } }
                - { key: tags, value: { type: ":List", items: [{ type: ":Text", value: "1" }] } }
          - name: "map"
            value:
              type: ":Grid"
              entries:
                - { key: cells, value: { type: ":List", items: [{ type: ":Number.int64", value: "2" }, { type: ":Number.int64", value: "2" }, { type: ":Number.int64", value: "2" }] } }
                - { key: tags, value: { type: ":List", items: [{ type: ":Text", value: "z" }] } }
          - name: "parsed"
            value:
              type: ":Grid"
              entries:
                - { key: cells, value: { type: ":List", items: [{ type: ":Number.int64", value: "3" }, { type: ":Number.int64", value: "1" }, { type: ":Number.int64", value: "1" }] } }
                - { key: tags, value: { type: ":List", items: [] } }
```
