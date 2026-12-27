<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Product message JSON V1

> **Since: 0.2.0**

This document owns the optional, language-neutral product wire format. It is
independent of the Conformance transport and of GESB. Encoding and decoding are
explicit API operations; local Receive, Emit and Publish continue to forward
immutable values directly without JSON, external projection or constructor calls.

## Envelope and canonical writing

A message document contains exactly `version: 1` and `message`. A value document
contains exactly `version: 1` and `value`. A message object contains exactly
`name`, `tags` and `args`. Arguments are an ordered array of objects containing
`name` and `value`; `_` denotes an unlabeled argument. Labels and their order
are part of the signature. Named labels must be unique; `_` may repeat.
Tags use bare lowercase tag names, normalized by the ordinary message API.

> **Since: 0.5.0** — system endpoint names

The `name` of a message or Handler starts uppercase: writing or reading the system
endpoints `initialization` and `undeliverable` is `message.invalidValue`.

```json
{"message":{"args":[{"name":"value","value":{"type":"Number","unit":"","value":"100.25"}}],"name":"Done","tags":["ready"]},"version":1}
```

Writers use compact JSON, scalar-ordinal sorted object properties, and retain
array order. They escape quote and backslash with a backslash and U+0000–001F
with lowercase four-digit `\u` escapes; other Unicode scalars remain literal.
JSON strings use JSON escaping, not GES's doubled-delimiter convention.
Readers accept JSON whitespace, equivalent JSON escapes and arbitrary object
property order. A `\u` escape consists of exactly four ASCII hex digits. Duplicate object properties and unknown/missing properties are
errors. No prefix, trailing content, comments or malformed surrogate escape is
accepted. JSON numeric tokens in this schema are signed decimal integers;
only the envelope version uses one. GES numeric payloads are strings, avoiding
precision loss through an intermediary JSON implementation.

## Value objects

Every value object contains `type` and exactly the fields listed below.
There are no public Integer/Binary64 value tags.

| type | Additional fields |
| --- | --- |
| `Nothing` | none |
| `Failure` | `tag`: bare valid tag name of the reason; optionally `details`: a Map or Record value object ([failures](#failures)). *Since: Unreleased* |
| `Number` | `value`: numeric Text; `unit`: `""` or the canonical unit symbol, such as `"s"`, `"m/s"` or `"°/s"`; ASCII and prefixed spellings are invalid |
| `Percentage` | `value`: numeric Text containing the ratio, e.g. `"0.1"` for 10% |
| `Boolean` | `value`: JSON Boolean |
| `Text` | `value`: JSON string |
| `Tag` | `value`: bare valid tag name |
| `List` | `items`: ordered value objects |
| `Map` | `entries`: ordered `{key: Text, value: value-object}` objects |
| `Record` | `name`: type name; `entries`: Map-style entries |
| `Vector`, `Point` | `x`, `y`, `z`: numeric Text; `unit`: the Number unit strings |
| `Dice` | `rolls`: positive Int32 numeric strings, decimal and descending on output |
| `Bytes` | `base64`: the bytes in padded standard Base64 (RFC 4648 section 4) without line breaks; other spellings, such as missing padding or set unused bits, are invalid |
| `Range` | `from`, `to`, `step`: unitless numeric Text |
| `Series` | `kind`: `"fibonacci"` or `"factorial"`; `offset`: nonnegative Int64 numeric Text |
| `Handler` | `name`: message name; `labels`: ordered argument labels |
| `HandlerSet` | `handlers`: the signatures in order, each an object with `name` and `labels` as for `Handler`; a repeated signature is invalid. *Since: 0.7.0* |
| `Type` | `value`: the canonical text of a [type value](Language.md#type-values), such as `":Quantity(m/s)"`, `"@Drone(:View)"` or `":List(:Actor) max 3"`; any other spelling is invalid. *Since: 0.7.0* |
| `Instant`, `DateTime`, `Date`, `Time`, `YearWeek`, `YearMonth`, `Duration` | `value`: the [extended ISO text](Semantics/Time.md#writing) of the [date and time value](#date-and-time-values), such as `"2026-12-16"` or `"PT36H"`. *Since: 0.7.0* |
| `Message` | `value`: message object |
| `Handle` | `name`: handle type name; `id`: a Number with integer storage and unit `""`, or a Text value object; for a type with a root `name` is that type's name and `id` its root's, and a handle with a part additionally has `part`: like `id`; a keyed handle with a part additionally has `keyed`: `true`; optionally `version`: a Number value object for a revision or a Bytes value object of 20 or 32 bytes; an attached handle's version is its root's, a keyed handle's its own. *Since: 0.7.0* |

### Date and time values

> **Since: 0.7.0**

A [date and time value](Semantics/Time.md) writes its type name and its canonical extended text:
`{"type":"Date","value":"2026-12-16"}`, `{"type":"Instant","value":"2026-12-16T09:00Z"}`. Readers accept only that
canonical text: the basic format, a week or ordinal date, an offset other than `Z`, `09:00:00` for `09:00`, `P2W` for
`P14D` or any other spelling is `message.invalidValue`. The [content hash](Schemas.md#content-hash) and every export that uses
product JSON follow.

### Failures

> **Since: Unreleased**

A [failure](Language.md#failures) writes its reason, so that message and value JSON lose nothing:
`{"tag":"noPath","type":"Failure"}`, or with details
`{"details":{"entries":[{"key":"cell","value":{"type":"Number","unit":"","value":"7"}}],"type":"Map"},"tag":"noPath","type":"Failure"}`. A plain
`nothing` stays `Nothing`. A missing or invalid tag, details that are no Map or Record, `Nothing` among them, and any
other field are `message.invalidValue`. A reader that does not know the type, such as that of an earlier release or the TypeScript client,
rejects the message with the same code instead of reading a `nothing`. The [content hash](Schemas.md#content-hash) and exports of states never see
failures, because states hold none.

### Number writing

> **Since: 0.7.0**

Writers spell every numeric Text of a value object, Number, Percentage, Vector and Point components, Range
endpoints and steps, Dice rolls and Series offsets, by one rule, so that equal values write equal bytes in every port:

- a value with Int64 storage writes as a decimal integer, with a leading `-` when negative and no leading zeroes or `+`;
- a finite binary64 writes as the shortest decimal that reads back to the same binary64 bits, with `.` as the
  decimal point, a lowercase `e` as the exponent marker, no `+` in a positive exponent and no exponent leading zeroes;
  with its first significant digit at the decimal exponent *e* (the value is d.ddd × 10^*e*), it writes plain digits
  when −5 < *e* < 17 and otherwise the digits with one integer digit and `e` *e*, as `12345678901234568`,
  `0.0001`, `1e17`, `1.5e-5` and `5e-324` show;
- both signed zeroes write as `0`;
- infinity writes as `Infinity` or `-Infinity`.

The rule is the [canonical scalar encoding](Semantics/Numbers.md#canonical-conformance-scalar-encoding) of the
Conformance transport with a fixed choice between plain and exponent spelling; it does not constrain `as :Text`.
Readers accept every numeric Text that [Numbers](Semantics/Numbers.md) reads. Product JSON, the
[content hash](Schemas.md#content-hash) and the hashed [change bases](HostRuntime.md#change-bases) all write numbers by
this rule.

Numeric decoding and normalization follow [Numbers](Semantics/Numbers.md).
Number payloads do not embed units or percent suffixes. NaN is not a Number
value; its canonical value representation is Nothing. Number infinities use
`Infinity` and `-Infinity`. Percentage and Range components must be finite.
Map/Record writers order entries by Unicode scalar key order; duplicate decoded
keys are rejected. A Map entry key may also be a Handle object without a version;
such entries follow the Text keys in the [key order](Language.md#handles) of handles.
*Since: 0.7.0 — handle keys.* Refs are never written: encoding a value that
contains one fails with `message.invalidValue`. Scalar-distinct Unicode keys remain distinct.

A Record contains immutable typed field data. Decoding never resolves a Record
definition and never invokes its constructor. External values are exported as
Records using their declared type name and readable field snapshot, recursively.
There is no External wire type and decoding does not recreate native identity.
Getter failures propagate to the encoding caller. Series transport supports
only the two built-in data series and their offsets.

Ranges remain lazy. Integral representable endpoints and steps normalize to
exact Int64 ranges as defined by [Language](Language.md#range); other finite
ranges use the existing Binary64 term rule. Transport does not materialize terms.

## Limits and failures

Both implementations enforce at most 64 data nesting levels (the root is level
zero), 65,536 visited data values/message objects, and 4,194,304 UTF-16 code units
of JSON. Syntax parsing additionally limits JSON nesting to 256 and visited JSON
values to 524,288. Cyclic external graphs terminate with a resource-limit error.
No partially decoded message is returned or enqueued. Limits do not consume a
Host's opcode budget; the codec operates independently of a Host.

Stable failure codes are `message.invalidJson`, `message.invalidValue`,
`message.unsupportedVersion`, `message.unsupportedSeries`, and
`message.resourceLimit`. In C# they are carried by
`GesMessageFormatException.Code`; in Swift by
`GesMessageFormatError.code`.
