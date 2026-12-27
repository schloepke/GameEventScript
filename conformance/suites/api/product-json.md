---
formatVersion: 1
suiteId: api.product-json
title: Portable V1 product JSON
kind: messageApi
level: atomic
categories: [conformance]
---

# Portable V1 product JSON

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite specifies portable data construction and interchange with independent expectations.

---

## Test: nothing

This case verifies nothing.

### Case description

```yaml
gesBlock: case
id: "nothing"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Nothing\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Nothing\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: integer-boundary

This case verifies integer boundary.

### Case description

```yaml
gesBlock: case
id: "integer-boundary"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"9223372036854775807\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"9223372036854775807\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: negative-integer-boundary

This case verifies negative integer boundary.

### Case description

```yaml
gesBlock: case
id: "negative-integer-boundary"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"-9223372036854775808\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"-9223372036854775808\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: binary64

This case verifies binary64.

### Case description

```yaml
gesBlock: case
id: "binary64"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1e-5\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1e-5\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: nan

This case verifies nan.

### Case description

```yaml
gesBlock: case
id: "nan"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"NaN\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: infinity

This case verifies infinity.

### Case description

```yaml
gesBlock: case
id: "infinity"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"Infinity\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"Infinity\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: quantity

This case verifies quantity.

### Case description

```yaml
gesBlock: case
id: "quantity"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"s\",\"value\":\"2.5\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"s\",\"value\":\"2.5\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: derived-quantity

This case verifies that a derived unit uses its canonical symbol.

### Case description

```yaml
gesBlock: case
id: "derived-quantity"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"m/s²\",\"value\":\"9.81\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"m/s²\",\"value\":\"9.81\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: byte-quantity

> **Since: 0.7.0**

This case verifies that a data size uses the byte symbol `B`.

### Case description

```yaml
gesBlock: case
id: "byte-quantity"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"B\",\"value\":\"1048576\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"B\",\"value\":\"1048576\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: conductivity-quantity

> **Since: 0.7.0**

This case verifies that a new derived unit uses its canonical symbol with a middle dot.

### Case description

```yaml
gesBlock: case
id: "conductivity-quantity"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"W/(m·K)\",\"value\":\"0.6\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"W/(m·K)\",\"value\":\"0.6\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: character-quantity

> **Since: 0.7.0**

This case verifies that a user-interface length in characters uses the symbol `ch`.

### Case description

```yaml
gesBlock: case
id: "character-quantity"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"ch\",\"value\":\"40\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"ch\",\"value\":\"40\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: meter-per-watt-quantity

> **Since: 0.7.0**

This case verifies that a range per power uses the symbol `m/W`.

### Case description

```yaml
gesBlock: case
id: "meter-per-watt-quantity"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"m/W\",\"value\":\"0.05\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"m/W\",\"value\":\"0.05\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: angular-speed-vector

This case verifies a vector carrying a derived non-ASCII unit symbol.

### Case description

```yaml
gesBlock: case
id: "angular-speed-vector"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Vector\",\"unit\":\"°/s\",\"x\":\"0\",\"y\":\"0\",\"z\":\"120\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Vector\",\"unit\":\"°/s\",\"x\":\"0\",\"y\":\"0\",\"z\":\"120\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: percentage

This case verifies percentage.

### Case description

```yaml
gesBlock: case
id: "percentage"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Percentage\",\"value\":\"0.1\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Percentage\",\"value\":\"0.1\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: boolean

This case verifies boolean.

### Case description

```yaml
gesBlock: case
id: "boolean"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Boolean\",\"value\":false}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Boolean\",\"value\":false}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: text

This case verifies text.

### Case description

```yaml
gesBlock: case
id: "text"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Text\",\"value\":\"true \\\"quoted\\\" é é 😀\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Text\",\"value\":\"true \\\"quoted\\\" é é 😀\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: tag

This case verifies tag.

### Case description

```yaml
gesBlock: case
id: "tag"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Tag\",\"value\":\"ready\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Tag\",\"value\":\"ready\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: list

This case verifies list.

### Case description

```yaml
gesBlock: case
id: "list"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"items\":[{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},{\"type\":\"Text\",\"value\":\"1\"},{\"type\":\"Nothing\"}],\"type\":\"List\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"items\":[{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},{\"type\":\"Text\",\"value\":\"1\"},{\"type\":\"Nothing\"}],\"type\":\"List\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: map

This case verifies map.

### Case description

```yaml
gesBlock: case
id: "map"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"é\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"é\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}}],\"type\":\"Map\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"é\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"é\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}}],\"type\":\"Map\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: record

This case verifies record.

### Case description

```yaml
gesBlock: case
id: "record"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"amount\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"100\"}}],\"name\":\"Hit\",\"type\":\"Record\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"amount\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"100\"}}],\"name\":\"Hit\",\"type\":\"Record\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: vector

This case verifies vector.

### Case description

```yaml
gesBlock: case
id: "vector"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Vector\",\"unit\":\"m\",\"x\":\"1\",\"y\":\"2\",\"z\":\"3\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Vector\",\"unit\":\"m\",\"x\":\"1\",\"y\":\"2\",\"z\":\"3\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: vector-number-writing

Binary64 components below 1e17 write plain digits and from 1e17 on an exponent, by the
[number writing rule](../../../specs/MessageFormat.md#number-writing), whatever spelling the input used.

### Case description

```yaml
gesBlock: case
id: "vector-number-writing"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Vector\",\"unit\":\"m\",\"x\":\"1e15\",\"y\":\"1.5e16\",\"z\":\"100000000000000000\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Vector\",\"unit\":\"m\",\"x\":\"1000000000000000\",\"y\":\"15000000000000000\",\"z\":\"1e17\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: point

This case verifies point.

### Case description

```yaml
gesBlock: case
id: "point"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Point\",\"unit\":\"\",\"x\":\"-1\",\"y\":\"0\",\"z\":\"2.5\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Point\",\"unit\":\"\",\"x\":\"-1\",\"y\":\"0\",\"z\":\"2.5\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: dice

This case verifies dice.

### Case description

```yaml
gesBlock: case
id: "dice"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"rolls\":[\"6\",\"3\",\"1\"],\"type\":\"Dice\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"rolls\":[\"6\",\"3\",\"1\"],\"type\":\"Dice\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: range

This case verifies range.

### Case description

```yaml
gesBlock: case
id: "range"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"from\":\"1.5\",\"step\":\"0.5\",\"to\":\"3.5\",\"type\":\"Range\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"from\":\"1.5\",\"step\":\"0.5\",\"to\":\"3.5\",\"type\":\"Range\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: series

This case verifies series.

### Case description

```yaml
gesBlock: case
id: "series"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"kind\":\"fibonacci\",\"offset\":\"3\",\"type\":\"Series\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"kind\":\"fibonacci\",\"offset\":\"3\",\"type\":\"Series\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: handler

This case verifies handler.

### Case description

```yaml
gesBlock: case
id: "handler"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"labels\":[\"value\",\"_\",\"_\"],\"name\":\"Done\",\"type\":\"Handler\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"labels\":[\"value\",\"_\",\"_\"],\"name\":\"Done\",\"type\":\"Handler\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: type-value

This case verifies that a type value writes its canonical reference text and round-trips.

### Case description

```yaml
gesBlock: case
id: "type-value"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Type\",\"value\":\":Quantity(m/s²)\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Type\",\"value\":\":Quantity(m/s²)\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: type-value-handle

This case verifies that a projected handle type round-trips as a type value.

### Case description

```yaml
gesBlock: case
id: "type-value-handle"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Type\",\"value\":\"@Drone(:View)\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Type\",\"value\":\"@Drone(:View)\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: type-value-list

This case verifies that a List type round-trips as a type value in its canonical text. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: "type-value-list"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Type\",\"value\":\":List(:List(@Drone(:View)) exactly 2) max 3\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Type\",\"value\":\":List(:List(@Drone(:View)) exactly 2) max 3\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: type-value-list-non-canonical

This case verifies that a List type with other spacing than the canonical text is invalid. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: "type-value-list-non-canonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Type\",\"value\":\":List( :Actor )  max 3\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: type-value-non-canonical

This case verifies that a type value with another unit spelling than the canonical one is invalid.

### Case description

```yaml
gesBlock: case
id: "type-value-non-canonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Type\",\"value\":\":Quantity(m/s^2)\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handler-set

This case verifies that a handler set writes its signatures in order and round-trips.

### Case description

```yaml
gesBlock: case
id: "handler-set"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"handlers\":[{\"labels\":[\"level\"],\"name\":\"SetLevel\"},{\"labels\":[],\"name\":\"Stop\"}],\"type\":\"HandlerSet\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"handlers\":[{\"labels\":[\"level\"],\"name\":\"SetLevel\"},{\"labels\":[],\"name\":\"Stop\"}],\"type\":\"HandlerSet\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: handler-set-repeated

This case verifies that a handler set with a repeated signature is invalid.

### Case description

```yaml
gesBlock: case
id: "handler-set-repeated"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"handlers\":[{\"labels\":[],\"name\":\"Stop\"},{\"labels\":[],\"name\":\"Stop\"}],\"type\":\"HandlerSet\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: message

This case verifies message.

### Case description

```yaml
gesBlock: case
id: "message"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"_\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"name\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"hi\"}}],\"name\":\"Other\",\"tags\":[]}}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Message\",\"value\":{\"args\":[{\"name\":\"_\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"5\"}},{\"name\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"hi\"}}],\"name\":\"Other\",\"tags\":[]}}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: ordered-arguments

This case verifies ordered arguments.

### Case description

```yaml
gesBlock: case
id: "ordered-arguments"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"z\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"name\":\"_\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}},{\"name\":\"a\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"}}],\"name\":\"Ordered\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"z\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"name\":\"_\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}},{\"name\":\"a\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"}}],\"name\":\"Ordered\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Ordered(z,_,a)"
```

---

## Test: write-from-value

This case verifies write from value.

### Case description

```yaml
gesBlock: case
id: "write-from-value"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args:
      -
        name: "value"
        value:
          type: ":Quantity.int64"
          value: "10"
          unit: ":second"
    tags:
      - "ready"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"s\",\"value\":\"10\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

---

## Test: wrong-version

This case verifies wrong version.

### Case description

```yaml
gesBlock: case
id: "wrong-version"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[],\"name\":\"Done\",\"tags\":[]},\"version\":2}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.unsupportedVersion"
```

---

## Test: duplicate-json-field

This case verifies duplicate json field.

### Case description

```yaml
gesBlock: case
id: "duplicate-json-field"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"version\":1,\"version\":1,\"message\":{\"name\":\"Done\",\"tags\":[],\"args\":[]}}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidJson"
```

---

## Test: trailing-json

This case verifies trailing json.

### Case description

```yaml
gesBlock: case
id: "trailing-json"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1} false"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidJson"
```

---

## Test: unknown-value-kind

This case verifies unknown value kind.

### Case description

```yaml
gesBlock: case
id: "unknown-value-kind"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"name\":\"Hit\",\"type\":\"External\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: unknown-series

This case verifies unknown series.

### Case description

```yaml
gesBlock: case
id: "unknown-series"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"kind\":\"hostSeries\",\"offset\":\"0\",\"type\":\"Series\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.unsupportedSeries"
```

---

## Test: bad-number

This case verifies bad number.

### Case description

```yaml
gesBlock: case
id: "bad-number"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"12oops\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: bad-unit

This case verifies bad unit.

### Case description

```yaml
gesBlock: case
id: "bad-unit"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"fortnight\",\"value\":\"1\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: embedded-number-unit

This case verifies embedded number unit.

### Case description

```yaml
gesBlock: case
id: "embedded-number-unit"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"s\",\"value\":\"1s\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: bad-dice

This case verifies bad dice.

### Case description

```yaml
gesBlock: case
id: "bad-dice"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"rolls\":[\"0\"],\"type\":\"Dice\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: extra-property

This case verifies extra property.

### Case description

```yaml
gesBlock: case
id: "extra-property"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Nothing\",\"value\":0}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: bad-record-name

This case verifies bad record name.

### Case description

```yaml
gesBlock: case
id: "bad-record-name"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[],\"name\":\"bad\",\"type\":\"Record\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: duplicate-map-key

This case verifies duplicate map key.

### Case description

```yaml
gesBlock: case
id: "duplicate-map-key"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"x\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"x\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}}],\"type\":\"Map\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: unpaired-surrogate

This case verifies unpaired surrogate.

### Case description

```yaml
gesBlock: case
id: "unpaired-surrogate"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"version\":1,\"message\":{\"name\":\"Done\",\"tags\":[],\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Text\",\"value\":\"\\uD800\"}}]}}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidJson"
```

---

## Test: unicode-escape-plus-sign

A `\u` escape requires exactly four hex digits; a leading plus sign is rejected.

### Case description

```yaml
gesBlock: case
id: "unicode-escape-plus-sign"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Text\",\"value\":\"x\\u+061y\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidJson"
```

---

## Test: unicode-escape-minus-sign

A leading minus sign in a `\u` escape is rejected.

### Case description

```yaml
gesBlock: case
id: "unicode-escape-minus-sign"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Text\",\"value\":\"x\\u-000y\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidJson"
```

---

## Test: unicode-escape-trailing-nul

Three hex digits followed by a raw NUL character do not form a `\u` escape.

### Case description

```yaml
gesBlock: case
id: "unicode-escape-trailing-nul"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Text\",\"value\":\"x\\u006\u0000y\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidJson"
```

---

## Test: depth-limit

This case verifies depth limit.

### Case description

```yaml
gesBlock: case
id: "depth-limit"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"items\":[{\"type\":\"Nothing\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}],\"type\":\"List\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.resourceLimit"
```

---

## Test: number-percent-suffix

This case verifies number-percent-suffix.

### Case description

```yaml
gesBlock: case
id: "number-percent-suffix"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"version\":1,\"message\":{\"name\":\"Done\",\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"10%\"}}],\"tags\":[]}}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: percentage-infinite

This case verifies percentage-infinite.

### Case description

```yaml
gesBlock: case
id: "percentage-infinite"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"version\":1,\"message\":{\"name\":\"Done\",\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Percentage\",\"value\":\"Infinity\"}}],\"tags\":[]}}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: range-infinite

This case verifies range-infinite.

### Case description

```yaml
gesBlock: case
id: "range-infinite"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"version\":1,\"message\":{\"name\":\"Done\",\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Range\",\"from\":\"0\",\"to\":\"Infinity\",\"step\":\"1\"}}],\"tags\":[]}}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handler-empty

This case verifies handler-empty.

### Case description

```yaml
gesBlock: case
id: "handler-empty"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"version\":1,\"message\":{\"name\":\"Done\",\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Handler\",\"name\":\"\",\"labels\":[]}}],\"tags\":[]}}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: underscore-names

This case verifies that message and Record type names with underscores round-trip.

### Case description

```yaml
gesBlock: case
id: "underscore-names"
messageApi:
  signature:
    name: "Unit_Fire"
    parameters:
      - "value"
  message:
    name: "Unit_Fire"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"amount\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"100\"}}],\"name\":\"Unit_Weapon\",\"type\":\"Record\"}}],\"name\":\"Unit_Fire\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"amount\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"100\"}}],\"name\":\"Unit_Weapon\",\"type\":\"Record\"}}],\"name\":\"Unit_Fire\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Unit_Fire(value)"
```

---

## Test: invalid-underscore-record-name-1

This case verifies that a Record type name follows the segment rule in JSON.

### Case description

```yaml
gesBlock: case
id: "invalid-underscore-record-name-1"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"amount\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"100\"}}],\"name\":\"Unit__Weapon\",\"type\":\"Record\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: invalid-underscore-record-name-2

This case verifies that a Record type name follows the segment rule in JSON.

### Case description

```yaml
gesBlock: case
id: "invalid-underscore-record-name-2"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"amount\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"100\"}}],\"name\":\"Unit_1\",\"type\":\"Record\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: invalid-underscore-message-name

This case verifies that a message name follows the segment rule in JSON.

### Case description

```yaml
gesBlock: case
id: "invalid-underscore-message-name"
messageApi:
  signature:
    name: "Done"
    parameters: []
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[],\"name\":\"Unit__Fire\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: system endpoint names are invalid

Only the host uses the system endpoints, so a JSON message cannot name one.

### Case description

```yaml
gesBlock: case
id: "system-endpoint-name"
kind: messageApi
level: atomic
messageApi:
  signature:
    name: "Done"
    parameters: []
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[],\"name\":\"undeliverable\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: bytes

Bytes travel as padded standard Base64.

### Case description

```yaml
gesBlock: case
id: "bytes"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"base64\":\"oLcL\",\"type\":\"Bytes\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"base64\":\"oLcL\",\"type\":\"Bytes\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: bytes-empty

Empty Bytes are the empty Base64 text.

### Case description

```yaml
gesBlock: case
id: "bytes-empty"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"base64\":\"\",\"type\":\"Bytes\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"base64\":\"\",\"type\":\"Bytes\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: bytes-padding

A final group of one or two bytes is padded.

### Case description

```yaml
gesBlock: case
id: "bytes-padding"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"base64\":\"oLc=\",\"type\":\"Bytes\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"base64\":\"oLc=\",\"type\":\"Bytes\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: bytes-noncanonical

Base64 whose unused bits are set has no canonical spelling and is invalid.

### Case description

```yaml
gesBlock: case
id: "bytes-noncanonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"base64\":\"oLd=\",\"type\":\"Bytes\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: bytes-unpadded

Base64 without its padding is invalid.

### Case description

```yaml
gesBlock: case
id: "bytes-unpadded"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"base64\":\"oLc\",\"type\":\"Bytes\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: bytes-url-alphabet

Only the standard alphabet is accepted.

### Case description

```yaml
gesBlock: case
id: "bytes-url-alphabet"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"base64\":\"-_8=\",\"type\":\"Bytes\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handle-text-id

A Handle carries its type name and a Text id.

### Case description

```yaml
gesBlock: case
id: "handle-text-id"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"drone.brakk\"},\"name\":\"Unit\",\"type\":\"Handle\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"drone.brakk\"},\"name\":\"Unit\",\"type\":\"Handle\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: handle-integer-id

An integer id is a unitless Number.

### Case description

```yaml
gesBlock: case
id: "handle-integer-id"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"42\"},\"name\":\"Target\",\"type\":\"Handle\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"42\"},\"name\":\"Target\",\"type\":\"Handle\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: handle-revision

A revision is an integer Number.

### Case description

```yaml
gesBlock: case
id: "handle-revision"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"scout\"},\"name\":\"Unit\",\"type\":\"Handle\",\"version\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"scout\"},\"name\":\"Unit\",\"type\":\"Handle\",\"version\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: handle-hash

A hash version is 20 or 32 Bytes.

### Case description

```yaml
gesBlock: case
id: "handle-hash"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"scout\"},\"name\":\"Unit\",\"type\":\"Handle\",\"version\":{\"base64\":\"AAECAwQFBgcICQoLDA0ODxAREhM=\",\"type\":\"Bytes\"}}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"scout\"},\"name\":\"Unit\",\"type\":\"Handle\",\"version\":{\"base64\":\"AAECAwQFBgcICQoLDA0ODxAREhM=\",\"type\":\"Bytes\"}}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: handle-composite

A composite writes its root's id and version and its part.

### Case description

```yaml
gesBlock: case
id: "handle-composite"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"scout\"},\"name\":\"Slot\",\"part\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"},\"type\":\"Handle\",\"version\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"scout\"},\"name\":\"Slot\",\"part\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"},\"type\":\"Handle\",\"version\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: handle-map-key

Handle keys follow the Text keys of a Map.

### Case description

```yaml
gesBlock: case
id: "handle-map-key"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":{\"id\":{\"type\":\"Text\",\"value\":\"a\"},\"name\":\"Unit\",\"type\":\"Handle\"},\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":{\"id\":{\"type\":\"Text\",\"value\":\"b\"},\"name\":\"Unit\",\"type\":\"Handle\"},\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}}],\"type\":\"Map\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":{\"id\":{\"type\":\"Text\",\"value\":\"a\"},\"name\":\"Unit\",\"type\":\"Handle\"},\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":{\"id\":{\"type\":\"Text\",\"value\":\"b\"},\"name\":\"Unit\",\"type\":\"Handle\"},\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}}],\"type\":\"Map\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: handle-key-version

A Map key Handle has no version.

### Case description

```yaml
gesBlock: case
id: "handle-key-version"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":{\"id\":{\"type\":\"Text\",\"value\":\"a\"},\"name\":\"Unit\",\"type\":\"Handle\",\"version\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"type\":\"Map\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handle-key-duplicate

Equal Handle keys are duplicates.

### Case description

```yaml
gesBlock: case
id: "handle-key-duplicate"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":{\"id\":{\"type\":\"Text\",\"value\":\"a\"},\"name\":\"Unit\",\"type\":\"Handle\"},\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":{\"id\":{\"type\":\"Text\",\"value\":\"a\"},\"name\":\"Unit\",\"type\":\"Handle\"},\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}}],\"type\":\"Map\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handle-record-key

Record keys are Text only.

### Case description

```yaml
gesBlock: case
id: "handle-record-key"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"entries\":[{\"key\":{\"id\":{\"type\":\"Text\",\"value\":\"a\"},\"name\":\"Unit\",\"type\":\"Handle\"},\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"Item\",\"type\":\"Record\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handle-id-unit

An id has no unit.

### Case description

```yaml
gesBlock: case
id: "handle-id-unit"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Number\",\"unit\":\"m\",\"value\":\"1\"},\"name\":\"Unit\",\"type\":\"Handle\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handle-id-binary64

An id has integer storage.

### Case description

```yaml
gesBlock: case
id: "handle-id-binary64"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1.5\"},\"name\":\"Unit\",\"type\":\"Handle\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handle-name

The name is a type name.

### Case description

```yaml
gesBlock: case
id: "handle-name"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"a\"},\"name\":\"unit\",\"type\":\"Handle\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handle-version-bytes

A hash version has 20 or 32 bytes.

### Case description

```yaml
gesBlock: case
id: "handle-version-bytes"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"a\"},\"name\":\"Unit\",\"type\":\"Handle\",\"version\":{\"base64\":\"oLcL\",\"type\":\"Bytes\"}}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: handle-extra-field

A Handle has no other fields.

### Case description

```yaml
gesBlock: case
id: "handle-extra-field"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"id\":{\"type\":\"Text\",\"value\":\"a\"},\"name\":\"Unit\",\"ref\":{\"type\":\"Text\",\"value\":\"x\"},\"type\":\"Handle\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: a failure

> **Since: Unreleased**

A failure keeps its tag.

### Case description

```yaml
gesBlock: case
id: "failure"
requires:
  optional: [failure-values]
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"tag\":\"noPath\",\"type\":\"Failure\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"tag\":\"noPath\",\"type\":\"Failure\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: a failure with details

> **Since: Unreleased**

Details are a Map or a Record, and a failure stands inside any container.

### Case description

```yaml
gesBlock: case
id: "failure-details"
requires:
  optional: [failure-values]
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"items\":[{\"details\":{\"entries\":[{\"key\":\"n\",\"value\":{\"tag\":\"inner\",\"type\":\"Failure\"}}],\"name\":\"Data\",\"type\":\"Record\"},\"tag\":\"aNameOfMoreThanTen\",\"type\":\"Failure\"},{\"details\":{\"entries\":[],\"type\":\"Map\"},\"tag\":\"x\",\"type\":\"Failure\"}],\"type\":\"List\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"items\":[{\"details\":{\"entries\":[{\"key\":\"n\",\"value\":{\"tag\":\"inner\",\"type\":\"Failure\"}}],\"name\":\"Data\",\"type\":\"Record\"},\"tag\":\"aNameOfMoreThanTen\",\"type\":\"Failure\"},{\"details\":{\"entries\":[],\"type\":\"Map\"},\"tag\":\"x\",\"type\":\"Failure\"}],\"type\":\"List\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: a failure without a tag

> **Since: Unreleased**

The reader rejects the value.

### Case description

```yaml
gesBlock: case
id: "failure-without-tag"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Failure\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: a failure with an invalid tag

> **Since: Unreleased**

The reader rejects the value.

### Case description

```yaml
gesBlock: case
id: "failure-empty-tag"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"tag\":\"no path\",\"type\":\"Failure\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: a failure whose tag is no text

> **Since: Unreleased**

The reader rejects the value.

### Case description

```yaml
gesBlock: case
id: "failure-number-tag"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"tag\":1,\"type\":\"Failure\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: a failure with details of another kind

> **Since: Unreleased**

The reader rejects the value.

### Case description

```yaml
gesBlock: case
id: "failure-scalar-details"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"details\":{\"type\":\"Text\",\"value\":\"x\"},\"tag\":\"x\",\"type\":\"Failure\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: a failure with nothing as details

> **Since: Unreleased**

The reader rejects the value.

### Case description

```yaml
gesBlock: case
id: "failure-nothing-details"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"details\":{\"type\":\"Nothing\"},\"tag\":\"x\",\"type\":\"Failure\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: a failure with an unknown field

> **Since: Unreleased**

The reader rejects the value.

### Case description

```yaml
gesBlock: case
id: "failure-unknown-field"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"reason\":\"x\",\"tag\":\"x\",\"type\":\"Failure\"}}],\"name\":\"Done\",\"tags\":[]},\"version\":1}"
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```
