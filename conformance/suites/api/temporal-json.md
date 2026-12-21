---
formatVersion: 1
suiteId: api.temporal-json
title: Date and time values in product JSON
kind: messageApi
level: atomic
categories: [conformance]
requires:
  optional: [temporal]
---

# Date and time values in product JSON

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

A [date and time value](../../../specs/MessageFormat.md) is `{"type":"Date","value":"2026-12-16"}` with the canonical
extended text; readers refuse every other spelling with `message.invalidValue`.

---

## Test: instant-canonical

A canonical `Instant` text round-trips.

### Case description

```yaml
gesBlock: case
id: "instant-canonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Instant\",\"value\":\"2026-12-16T09:30:00.250Z\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Instant\",\"value\":\"2026-12-16T09:30:00.250Z\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: date-time-canonical

A canonical `DateTime` text round-trips.

### Case description

```yaml
gesBlock: case
id: "date-time-canonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"DateTime\",\"value\":\"2026-12-16T10:30\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"DateTime\",\"value\":\"2026-12-16T10:30\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: date-canonical

A canonical `Date` text round-trips.

### Case description

```yaml
gesBlock: case
id: "date-canonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Date\",\"value\":\"2026-12-16\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Date\",\"value\":\"2026-12-16\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: time-canonical

A canonical `Time` text round-trips.

### Case description

```yaml
gesBlock: case
id: "time-canonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Time\",\"value\":\"09:00:15\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Time\",\"value\":\"09:00:15\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: year-week-canonical

A canonical `YearWeek` text round-trips.

### Case description

```yaml
gesBlock: case
id: "year-week-canonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"YearWeek\",\"value\":\"2026-W51\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"YearWeek\",\"value\":\"2026-W51\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: year-month-canonical

A canonical `YearMonth` text round-trips.

### Case description

```yaml
gesBlock: case
id: "year-month-canonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"YearMonth\",\"value\":\"2026-12\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"YearMonth\",\"value\":\"2026-12\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: duration-canonical

A canonical `Duration` text round-trips.

### Case description

```yaml
gesBlock: case
id: "duration-canonical"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Duration\",\"value\":\"-P1Y2M3DT4H5M6.789S\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Duration\",\"value\":\"-P1Y2M3DT4H5M6.789S\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: duration-canonical-zero

A canonical `Duration` text round-trips.

### Case description

```yaml
gesBlock: case
id: "duration-canonical-zero"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Duration\",\"value\":\"PT0S\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Duration\",\"value\":\"PT0S\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  messageSignatureId: "Done(value)"
  argumentCount: 1
```

---

## Test: date-the-basic-format

A `Date` text with the basic format is not canonical.

### Case description

```yaml
gesBlock: case
id: "date-the-basic-format"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Date\",\"value\":\"20261216\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: date-a-week-date

A `Date` text with a week date is not canonical.

### Case description

```yaml
gesBlock: case
id: "date-a-week-date"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Date\",\"value\":\"2026-W51-3\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: time-zero-seconds

A `Time` text with zero seconds is not canonical.

### Case description

```yaml
gesBlock: case
id: "time-zero-seconds"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Time\",\"value\":\"09:00:00\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: time-a-short-fraction

A `Time` text with a fraction of fewer than three digits is not canonical.

### Case description

```yaml
gesBlock: case
id: "time-a-short-fraction"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Time\",\"value\":\"09:00:15.5\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: instant-an-offset-other-than-z

A `Instant` text with an offset other than Z is not canonical.

### Case description

```yaml
gesBlock: case
id: "instant-an-offset-other-than-z"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Instant\",\"value\":\"2026-12-16T10:30+01:00\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: date-time-an-offset

A `DateTime` text with an offset is not canonical.

### Case description

```yaml
gesBlock: case
id: "date-time-an-offset"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"DateTime\",\"value\":\"2026-12-16T10:30Z\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: duration-weeks

A `Duration` text with weeks is not canonical.

### Case description

```yaml
gesBlock: case
id: "duration-weeks"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Duration\",\"value\":\"P2W\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: duration-months-not-split-into-years

A `Duration` text with months not split into years is not canonical.

### Case description

```yaml
gesBlock: case
id: "duration-months-not-split-into-years"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Duration\",\"value\":\"P14M\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: duration-trailing-fraction-zeros

A `Duration` text with trailing fraction zeros is not canonical.

### Case description

```yaml
gesBlock: case
id: "duration-trailing-fraction-zeros"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Duration\",\"value\":\"PT0.500S\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: duration-mixed-signs

A `Duration` text with mixed signs is not canonical.

### Case description

```yaml
gesBlock: case
id: "duration-mixed-signs"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"Duration\",\"value\":\"P1DT-1H\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: year-month-month-13

A `YearMonth` text with month 13 is not canonical.

### Case description

```yaml
gesBlock: case
id: "year-month-month-13"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"YearMonth\",\"value\":\"2026-13\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```

---

## Test: year-week-a-week-the-year-lacks

A `YearWeek` text with a week the year lacks is not canonical.

### Case description

```yaml
gesBlock: case
id: "year-week-a-week-the-year-lacks"
messageApi:
  signature:
    name: "Done"
    parameters:
      - "value"
  message:
    name: "Done"
    args: []
  json: "{\"message\":{\"args\":[{\"name\":\"value\",\"value\":{\"type\":\"YearWeek\",\"value\":\"2025-W53\"}}],\"name\":\"Done\",\"tags\":[\"ready\"]},\"version\":1}"
  roundTripJson: true
```

### Expectation

```yaml
gesBlock: expect
message:
  error: "message.invalidValue"
```
