---
formatVersion: 1
suiteId: api.document-errors
title: All errors of GES documents
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# All errors of GES documents

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the [complete list of errors](../../../specs/Documents.md#all-errors) of a document and of the files of a store: where reading goes on behind an error, what is checked beside it, and which errors stay unsaid because they follow from another one. *Since: Unreleased.*

---

## Test: values that cannot be read

A broken value or form costs its entry, or its element of a List. Reading goes on behind it on the same line too.

### Case description

```yaml
gesBlock: case
id: reading-values
kind: documentApi
documentApi: {"text": "a: word, b: 2mm\nc: [1, word, 3, 0x1z]\nd: :Nope(1)\ne: :Vector(x: word, y: 2)\nf: :Range(1)\ng: 1\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  errors:
    - {"code": "document.unquotedText", "line": 1, "column": 4, "endLine": 1, "endColumn": 8}
    - {"code": "document.unquotedText", "line": 2, "column": 8, "endLine": 2, "endColumn": 12}
    - {"code": "document.invalidLiteral", "line": 2, "column": 17, "endLine": 2, "endColumn": 21}
    - {"code": "document.unknownType", "line": 3, "column": 4, "endLine": 3, "endColumn": 9}
    - {"code": "document.unquotedText", "line": 4, "column": 15, "endLine": 4, "endColumn": 19}
    - {"code": "document.invalidLiteral", "line": 5, "column": 4, "endLine": 5, "endColumn": 10}
```

---

## Test: keys and colons

A broken key or a missing colon costs the rest of its line.

### Case description

```yaml
gesBlock: case
id: reading-keys
kind: documentApi
documentApi: {"text": "a 1, b: word\n= 2\nc: [x: 1\n  y 2, z: word\n  w: word\n]\nd: word\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  errors:
    - {"code": "document.missingColon", "line": 1, "column": 3, "endLine": 1, "endColumn": 4}
    - {"code": "document.invalidKey", "line": 2, "column": 1, "endLine": 2, "endColumn": 2}
    - {"code": "document.missingColon", "line": 4, "column": 5, "endLine": 4, "endColumn": 6}
    - {"code": "document.unquotedText", "line": 5, "column": 6, "endLine": 5, "endColumn": 10}
    - {"code": "document.unquotedText", "line": 7, "column": 4, "endLine": 7, "endColumn": 8}
```

---

## Test: missing separators

What stands where a comma or a line break is missing costs the entry, and the next line is read again.

### Case description

```yaml
gesBlock: case
id: reading-separators
kind: documentApi
documentApi: {"text": "a: 1 b: 2\nc: [1 2\n  3, 4 5]\nd: word\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  errors:
    - {"code": "document.unexpectedToken", "line": 1, "column": 6, "endLine": 1, "endColumn": 7}
    - {"code": "document.unexpectedToken", "line": 2, "column": 7, "endLine": 2, "endColumn": 8}
    - {"code": "document.unexpectedToken", "line": 3, "column": 8, "endLine": 3, "endColumn": 9}
    - {"code": "document.unquotedText", "line": 4, "column": 4, "endLine": 4, "endColumn": 8}
```

---

## Test: a bracket that is never closed

Nothing behind it is judged, because nobody knows where it belongs. Its first error is one of a value, which is wrong wherever it belongs, and is reported beside the bracket.

### Case description

```yaml
gesBlock: case
id: reading-open-bracket
kind: documentApi
documentApi: {"text": "a: word\nb: [x: 1\nc: word\nd: [1, word]\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  errors:
    - {"code": "document.unquotedText", "line": 1, "column": 4, "endLine": 1, "endColumn": 8}
    - {"code": "document.unclosedBracket", "line": 2, "column": 4, "endLine": 2, "endColumn": 5}
    - {"code": "document.unquotedText", "line": 3, "column": 4, "endLine": 3, "endColumn": 8}
```

---

## Test: a bracket too many

The text from the line it may belong to has one error, here at the line that is no entry without the opening bracket.

### Case description

```yaml
gesBlock: case
id: reading-extra-bracket
kind: documentApi
documentApi: {"text": "a: word\nb:\n  1,\n  2 3,\n  4\n]\nc: word\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  errors:
    - {"code": "document.unquotedText", "line": 1, "column": 4, "endLine": 1, "endColumn": 8}
    - {"code": "document.invalidKey", "line": 3, "column": 3, "endLine": 3, "endColumn": 4}
    - {"code": "document.unquotedText", "line": 7, "column": 4, "endLine": 7, "endColumn": 8}
```

---

## Test: a text that is never closed

It ends at its line, although a later line has a quote too.

### Case description

```yaml
gesBlock: case
id: reading-open-text
kind: documentApi
documentApi: {"text": "a: 'one\nb: 'two'\nc: word\nd: [x: 'three, y: 2]\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  error: {"code": "unexpectedToken", "line": 2, "column": 5}
  errors:
    - {"code": "document.unclosedText", "line": 1, "column": 4, "endLine": 1, "endColumn": 5}
    - {"code": "document.unquotedText", "line": 3, "column": 4, "endLine": 3, "endColumn": 8}
    - {"code": "document.unclosedText", "line": 4, "column": 8, "endLine": 4, "endColumn": 9}
```

---

## Test: repeated keys beside other errors

A key repeats also where the value of the first could not be read.

### Case description

```yaml
gesBlock: case
id: reading-duplicate-key
kind: documentApi
documentApi: {"text": "a: word\na: 2\nb: [c: 1, c: 2, d: word]\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  errors:
    - {"code": "document.unquotedText", "line": 1, "column": 4, "endLine": 1, "endColumn": 8}
    - {"code": "document.duplicateKey", "line": 2, "column": 1, "endLine": 2, "endColumn": 2}
    - {"code": "document.duplicateKey", "line": 3, "column": 11, "endLine": 3, "endColumn": 12}
    - {"code": "document.unquotedText", "line": 3, "column": 20, "endLine": 3, "endColumn": 24}
```

---

## Test: a header that cannot be read

A document with a broken header may be of a store, so its references are no errors.

### Case description

```yaml
gesBlock: case
id: reading-header
kind: documentApi
documentApi: {"text": ":Schema(Loadout)\na: word\nb: @hull.light~\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  errors:
    - {"code": "document.invalidSchemaHeader", "line": 1, "column": 9, "endLine": 1, "endColumn": 10}
    - {"code": "document.unquotedText", "line": 2, "column": 4, "endLine": 2, "endColumn": 8}
```

---

## Test: a limit ends the reading

Nothing behind a nesting limit is read.

### Case description

```yaml
gesBlock: case
id: reading-limit
kind: documentApi
documentApi: {"text": "a: word\nb: [[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]\nc: word\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  errors:
    - {"code": "document.unquotedText", "line": 1, "column": 4, "endLine": 1, "endColumn": 8}
    - {"code": "document.limitExceeded", "line": 2, "column": 68, "endLine": 2, "endColumn": 68}
```

---

## Test: more errors than are reported

The hundred and first tells how many more there are.

### Case description

```yaml
gesBlock: case
id: reading-hundred
kind: documentApi
documentApi: {"text": "a: [\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n  word,\n]\n"}
```

### Expectation

```yaml
gesBlock: expect
document:
  errors:
    - {"code": "document.unquotedText", "line": 2, "column": 3, "endLine": 2, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 3, "column": 3, "endLine": 3, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 4, "column": 3, "endLine": 4, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 5, "column": 3, "endLine": 5, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 6, "column": 3, "endLine": 6, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 7, "column": 3, "endLine": 7, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 8, "column": 3, "endLine": 8, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 9, "column": 3, "endLine": 9, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 10, "column": 3, "endLine": 10, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 11, "column": 3, "endLine": 11, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 12, "column": 3, "endLine": 12, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 13, "column": 3, "endLine": 13, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 14, "column": 3, "endLine": 14, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 15, "column": 3, "endLine": 15, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 16, "column": 3, "endLine": 16, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 17, "column": 3, "endLine": 17, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 18, "column": 3, "endLine": 18, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 19, "column": 3, "endLine": 19, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 20, "column": 3, "endLine": 20, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 21, "column": 3, "endLine": 21, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 22, "column": 3, "endLine": 22, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 23, "column": 3, "endLine": 23, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 24, "column": 3, "endLine": 24, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 25, "column": 3, "endLine": 25, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 26, "column": 3, "endLine": 26, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 27, "column": 3, "endLine": 27, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 28, "column": 3, "endLine": 28, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 29, "column": 3, "endLine": 29, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 30, "column": 3, "endLine": 30, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 31, "column": 3, "endLine": 31, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 32, "column": 3, "endLine": 32, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 33, "column": 3, "endLine": 33, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 34, "column": 3, "endLine": 34, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 35, "column": 3, "endLine": 35, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 36, "column": 3, "endLine": 36, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 37, "column": 3, "endLine": 37, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 38, "column": 3, "endLine": 38, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 39, "column": 3, "endLine": 39, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 40, "column": 3, "endLine": 40, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 41, "column": 3, "endLine": 41, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 42, "column": 3, "endLine": 42, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 43, "column": 3, "endLine": 43, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 44, "column": 3, "endLine": 44, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 45, "column": 3, "endLine": 45, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 46, "column": 3, "endLine": 46, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 47, "column": 3, "endLine": 47, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 48, "column": 3, "endLine": 48, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 49, "column": 3, "endLine": 49, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 50, "column": 3, "endLine": 50, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 51, "column": 3, "endLine": 51, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 52, "column": 3, "endLine": 52, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 53, "column": 3, "endLine": 53, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 54, "column": 3, "endLine": 54, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 55, "column": 3, "endLine": 55, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 56, "column": 3, "endLine": 56, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 57, "column": 3, "endLine": 57, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 58, "column": 3, "endLine": 58, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 59, "column": 3, "endLine": 59, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 60, "column": 3, "endLine": 60, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 61, "column": 3, "endLine": 61, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 62, "column": 3, "endLine": 62, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 63, "column": 3, "endLine": 63, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 64, "column": 3, "endLine": 64, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 65, "column": 3, "endLine": 65, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 66, "column": 3, "endLine": 66, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 67, "column": 3, "endLine": 67, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 68, "column": 3, "endLine": 68, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 69, "column": 3, "endLine": 69, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 70, "column": 3, "endLine": 70, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 71, "column": 3, "endLine": 71, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 72, "column": 3, "endLine": 72, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 73, "column": 3, "endLine": 73, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 74, "column": 3, "endLine": 74, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 75, "column": 3, "endLine": 75, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 76, "column": 3, "endLine": 76, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 77, "column": 3, "endLine": 77, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 78, "column": 3, "endLine": 78, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 79, "column": 3, "endLine": 79, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 80, "column": 3, "endLine": 80, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 81, "column": 3, "endLine": 81, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 82, "column": 3, "endLine": 82, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 83, "column": 3, "endLine": 83, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 84, "column": 3, "endLine": 84, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 85, "column": 3, "endLine": 85, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 86, "column": 3, "endLine": 86, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 87, "column": 3, "endLine": 87, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 88, "column": 3, "endLine": 88, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 89, "column": 3, "endLine": 89, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 90, "column": 3, "endLine": 90, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 91, "column": 3, "endLine": 91, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 92, "column": 3, "endLine": 92, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 93, "column": 3, "endLine": 93, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 94, "column": 3, "endLine": 94, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 95, "column": 3, "endLine": 95, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 96, "column": 3, "endLine": 96, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 97, "column": 3, "endLine": 97, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 98, "column": 3, "endLine": 98, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 99, "column": 3, "endLine": 99, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 100, "column": 3, "endLine": 100, "endColumn": 7}
    - {"code": "document.unquotedText", "line": 101, "column": 3, "endLine": 101, "endColumn": 7}
    - {"code": "document.moreErrors", "line": 102, "column": 3, "endLine": 102, "endColumn": 7}
```

---

## Test: each part is checked alone

Fields, List elements and fields of their records are judged one by one, and what is missing is reported beside them.

### Case description

```yaml
gesBlock: case
id: check-parts
schemaApi: {"sources": ["schema :Unit as { name: :Text max 8, count: :Number integer between 1 and 12 }\nschema :Pair as { one: :Unit, two: :Unit optional }\nschema :Loadout as {\n  units: :List(:Unit) max 4\n  pair: :Pair optional\n  facing: :Tag(#north, #south) optional\n  spare: :Text max 8 | :Unit | :Pair optional\n  size: :Quantity(m) between 0m and 9m | :List(:Number between 0 and 2) max 3 optional\n  counts: :Map optional\n}\n"], "root": "Loadout", "bind": false, "document": ":Schema(:Loadout)\nunits: [\n  [name: 'Scout', count: 13]\n  [name: 3, count: 0]\n  [nam: 'Tank', count: 2]\n  'Drone'\n]\nfacing: #up\nextra: 1\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    errors:
      - {"phase": "schema", "code": "document.outOfRange", "line": 3, "column": 26, "endLine": 3, "endColumn": 28}
      - {"phase": "schema", "code": "document.fieldType", "line": 4, "column": 10, "endLine": 4, "endColumn": 11}
      - {"phase": "schema", "code": "document.outOfRange", "line": 4, "column": 20, "endLine": 4, "endColumn": 21}
      - {"phase": "schema", "code": "document.missingField", "line": 5, "column": 3, "endLine": 5, "endColumn": 4}
      - {"phase": "schema", "code": "document.unknownField", "line": 5, "column": 4, "endLine": 5, "endColumn": 7}
      - {"phase": "schema", "code": "document.fieldType", "line": 6, "column": 3, "endLine": 6, "endColumn": 10}
      - {"phase": "schema", "code": "document.fieldType", "line": 8, "column": 9, "endLine": 8, "endColumn": 12}
      - {"phase": "schema", "code": "document.unknownField", "line": 9, "column": 1, "endLine": 9, "endColumn": 6}
```

---

## Test: checks beside reading errors

Of an element that could not be read only what is missing stays unsaid. The other parts are checked.

### Case description

```yaml
gesBlock: case
id: check-beside-reading
schemaApi: {"sources": ["schema :Unit as { name: :Text max 8, count: :Number integer between 1 and 12 }\nschema :Pair as { one: :Unit, two: :Unit optional }\nschema :Loadout as {\n  units: :List(:Unit) max 4\n  pair: :Pair optional\n  facing: :Tag(#north, #south) optional\n  spare: :Text max 8 | :Unit | :Pair optional\n  size: :Quantity(m) between 0m and 9m | :List(:Number between 0 and 2) max 3 optional\n  counts: :Map optional\n}\n"], "root": "Loadout", "bind": false, "document": ":Schema(:Loadout)\nunits: [\n  [name: 'Scout', count: 13],\n  [name: 'Tank' count: 2],\n  [name: 'Drone', count: 0]\n]\nfacing: #up\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    error: {"code": "document.unexpectedToken", "line": 4, "column": 17}
    errors:
      - {"phase": "schema", "code": "document.outOfRange", "line": 3, "column": 26, "endLine": 3, "endColumn": 28}
      - {"phase": "document", "code": "document.unexpectedToken", "line": 4, "column": 17, "endLine": 4, "endColumn": 18}
      - {"phase": "schema", "code": "document.outOfRange", "line": 5, "column": 26, "endLine": 5, "endColumn": 27}
      - {"phase": "schema", "code": "document.fieldType", "line": 7, "column": 9, "endLine": 7, "endColumn": 12}
```

---

## Test: a union where several alternatives take the form

None of the records fits, so the value has one error, that of the alternative that came furthest.

### Case description

```yaml
gesBlock: case
id: check-several-alternatives
schemaApi: {"sources": ["schema :Unit as { name: :Text max 8, count: :Number integer between 1 and 12 }\nschema :Pair as { one: :Unit, two: :Unit optional }\nschema :Loadout as {\n  units: :List(:Unit) max 4\n  pair: :Pair optional\n  facing: :Tag(#north, #south) optional\n  spare: :Text max 8 | :Unit | :Pair optional\n  size: :Quantity(m) between 0m and 9m | :List(:Number between 0 and 2) max 3 optional\n  counts: :Map optional\n}\n"], "root": "Loadout", "bind": false, "document": ":Schema(:Loadout)\nunits: []\nspare: [name: 'Scout', count: 13]\npair: [one: [name: 'Scout', count: 13], two: [name: 4, count: 1]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    errors:
      - {"phase": "schema", "code": "document.outOfRange", "line": 3, "column": 31, "endLine": 3, "endColumn": 33}
      - {"phase": "schema", "code": "document.outOfRange", "line": 4, "column": 36, "endLine": 4, "endColumn": 38}
      - {"phase": "schema", "code": "document.fieldType", "line": 4, "column": 53, "endLine": 4, "endColumn": 54}
```

---

## Test: a union where one alternative takes the form

It is checked like a plain field: both elements have their error.

### Case description

```yaml
gesBlock: case
id: check-only-alternative
schemaApi: {"sources": ["schema :Unit as { name: :Text max 8, count: :Number integer between 1 and 12 }\nschema :Pair as { one: :Unit, two: :Unit optional }\nschema :Loadout as {\n  units: :List(:Unit) max 4\n  pair: :Pair optional\n  facing: :Tag(#north, #south) optional\n  spare: :Text max 8 | :Unit | :Pair optional\n  size: :Quantity(m) between 0m and 9m | :List(:Number between 0 and 2) max 3 optional\n  counts: :Map optional\n}\n"], "root": "Loadout", "bind": false, "document": ":Schema(:Loadout)\nunits: []\nsize: [1, 5, 2, 'x']\nspare: 3\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    errors:
      - {"phase": "schema", "code": "document.outOfRange", "line": 3, "column": 7, "endLine": 3, "endColumn": 8}
      - {"phase": "schema", "code": "document.outOfRange", "line": 3, "column": 11, "endLine": 3, "endColumn": 12}
      - {"phase": "schema", "code": "document.fieldType", "line": 3, "column": 17, "endLine": 3, "endColumn": 20}
      - {"phase": "schema", "code": "document.fieldType", "line": 4, "column": 8, "endLine": 4, "endColumn": 9}
```

---

## Test: a union with a part that could not be read

The unit is the only alternative left, so its other fields are not missing, and the broken value is the only error.

### Case description

```yaml
gesBlock: case
id: check-unknown-alternative
schemaApi: {"sources": ["schema :Unit as { name: :Text max 8, count: :Number integer between 1 and 12 }\nschema :Pair as { one: :Unit, two: :Unit optional }\nschema :Loadout as {\n  units: :List(:Unit) max 4\n  pair: :Pair optional\n  facing: :Tag(#north, #south) optional\n  spare: :Text max 8 | :Unit | :Pair optional\n  size: :Quantity(m) between 0m and 9m | :List(:Number between 0 and 2) max 3 optional\n  counts: :Map optional\n}\n"], "root": "Loadout", "bind": false, "document": ":Schema(:Loadout)\nunits: []\nspare: [name: 'Scout', count: word]\nsize: [1, word, 2]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    errors:
      - {"phase": "schema", "code": "document.unquotedText", "line": 3, "column": 31, "endLine": 3, "endColumn": 35}
      - {"phase": "schema", "code": "document.unquotedText", "line": 4, "column": 11, "endLine": 4, "endColumn": 15}
```

---

## Test: the place of errors inside nested forms

Fields that a form constructs stand at that form, at any depth.

### Case description

```yaml
gesBlock: case
id: nested-forms
schemaApi: {"sources": ["schema :Unit as { name: :Text max 8, count: :Number integer between 1 and 12 }\nschema :Pair as { one: :Unit, two: :Unit optional }\nschema :Loadout as {\n  units: :List(:Unit) max 4\n  pair: :Pair optional\n  facing: :Tag(#north, #south) optional\n  spare: :Text max 8 | :Unit | :Pair optional\n  size: :Quantity(m) between 0m and 9m | :List(:Number between 0 and 2) max 3 optional\n  counts: :Map optional\n}\n"], "root": "Loadout", "bind": false, "document": ":Schema(:Loadout)\nunits: [:Record('Unit', :Map([name: 'A', count: 13])), :Record('Unit', [name: :Text('B'), count: :Number(0)])]\npair: :Record('Pair', :Map([one: :Record('Unit', :Map([name: 'A', count: 13]))]))\nspare: :Record('Unit', :Map([name: 'Scout', count: 14]))\nsize: :List([1, 5])\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    errors:
      - {"phase": "schema", "code": "document.outOfRange", "line": 2, "column": 25, "endLine": 2, "endColumn": 29}
      - {"phase": "schema", "code": "document.outOfRange", "line": 2, "column": 98, "endLine": 2, "endColumn": 105}
      - {"phase": "schema", "code": "document.outOfRange", "line": 3, "column": 23, "endLine": 3, "endColumn": 27}
      - {"phase": "schema", "code": "document.outOfRange", "line": 4, "column": 24, "endLine": 4, "endColumn": 28}
      - {"phase": "schema", "code": "document.outOfRange", "line": 5, "column": 7, "endLine": 5, "endColumn": 12}
```

---

## Test: a form that constructs nothing inside a form

The form around it constructs nothing either, without an error of its own.

### Case description

```yaml
gesBlock: case
id: nested-form-failure
schemaApi: {"sources": ["schema :Unit as { name: :Text max 8, count: :Number integer between 1 and 12 }\nschema :Pair as { one: :Unit, two: :Unit optional }\nschema :Loadout as {\n  units: :List(:Unit) max 4\n  pair: :Pair optional\n  facing: :Tag(#north, #south) optional\n  spare: :Text max 8 | :Unit | :Pair optional\n  size: :Quantity(m) between 0m and 9m | :List(:Number between 0 and 2) max 3 optional\n  counts: :Map optional\n}\n"], "root": "Loadout", "bind": false, "document": ":Schema(:Loadout)\nunits: [:Record('Unit', :Map([name: 'A', count: :Number('x')]))]\nfacing: #up\ncounts: [a: :List(:Range(1)), b: :Text(:Nope)]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    error: {"code": "document.unknownType", "line": 4, "column": 40}
    errors:
      - {"phase": "document", "code": "document.invalidLiteral", "line": 2, "column": 49, "endLine": 2, "endColumn": 56}
      - {"phase": "schema", "code": "document.fieldType", "line": 3, "column": 9, "endLine": 3, "endColumn": 12}
      - {"phase": "document", "code": "document.invalidLiteral", "line": 4, "column": 19, "endLine": 4, "endColumn": 25}
      - {"phase": "document", "code": "document.unknownType", "line": 4, "column": 40, "endLine": 4, "endColumn": 45}
```

---

## Test: a header that names no schema of the set

The document as a whole has the error, which has no place and stands before those of reading. Nobody knows whether a bare word is a name, so it is no error.

### Case description

```yaml
gesBlock: case
id: no-schema
schemaApi: {"sources": ["schema :Unit as { name: :Text max 8, count: :Number integer between 1 and 12 }\nschema :Pair as { one: :Unit, two: :Unit optional }\nschema :Loadout as {\n  units: :List(:Unit) max 4\n  pair: :Pair optional\n  facing: :Tag(#north, #south) optional\n  spare: :Text max 8 | :Unit | :Pair optional\n  size: :Quantity(m) between 0m and 9m | :List(:Number between 0 and 2) max 3 optional\n  counts: :Map optional\n}\n"], "bind": false, "document": ":Schema(:Other)\nunits: word\nsize: 2xx\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    error: {"code": "document.unknownUnit", "line": 3, "column": 7}
    errors:
      - {"phase": "schema", "code": "schema.unknownName"}
      - {"phase": "document", "code": "document.unknownUnit", "line": 3, "column": 7, "endLine": 3, "endColumn": 10}
```

---

## Test: errors in siblings and depths of a recursive List

Each block of the tree is the only alternative that takes its form, so each reports its own errors. The handle before them is fine, and the reference behind them names no entry.

### Case description

```yaml
gesBlock: case
id: tree
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  source: :Text max 12\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Plain of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nschema :Node as {\n  kind: :Tag(#row, #text, #slot) block word\n  path: :Text max 12 optional block value\n  slot: :Tag max 8 name in slots optional\n  size: :Number integer between 0 and 9 optional\n  children: :List(view: @View in :Plain | node: :Node) max 8 depth 4 optional block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\nplain: [source: 'a', body: text]\nmain: [\n  source: 'b'\n  slots: [[name: #head]]\n  body: row size: 10 {\n    @View:plain\n    text 'level', size: 12\n    row slot: #tail {\n      text size: 'big'\n      row { text label: 1, size: 11 }\n      word size: 4\n    }\n    [kind: #text, size: 99]\n    [kind: #none]\n    'level'\n    @missing\n  }\n]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - {"code": "document.outOfRange", "location": {"root": "content", "path": "views.gesd", "line": 6, "column": 19}, "fieldPath": "body.size"}
      - {"code": "document.outOfRange", "location": {"root": "content", "path": "views.gesd", "line": 8, "column": 25}, "fieldPath": "body.children[].size"}
      - {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 9, "column": 15}, "fieldPath": "body.children[].slot"}
      - {"code": "document.fieldType", "location": {"root": "content", "path": "views.gesd", "line": 10, "column": 18}, "fieldPath": "body.children[].children[].size"}
      - {"code": "document.unknownField", "location": {"root": "content", "path": "views.gesd", "line": 11, "column": 18}, "fieldPath": "body.children[].children[].children[].label"}
      - {"code": "document.outOfRange", "location": {"root": "content", "path": "views.gesd", "line": 11, "column": 34}, "fieldPath": "body.children[].children[].children[].size"}
      - {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 12, "column": 7}, "fieldPath": "body.children[].children[]"}
      - {"code": "document.outOfRange", "location": {"root": "content", "path": "views.gesd", "line": 14, "column": 25}, "fieldPath": "body.children[].size"}
      - {"code": "document.fieldType", "location": {"root": "content", "path": "views.gesd", "line": 15, "column": 12}, "fieldPath": "body.children[].kind"}
      - {"code": "document.fieldType", "location": {"root": "content", "path": "views.gesd", "line": 16, "column": 5}, "fieldPath": "body.children[]"}
      - {"code": "store.unknownReference", "location": {"root": "content", "path": "views.gesd", "line": 17, "column": 5}}
```

---

## Test: the same tree with parts that cannot be read

The reading errors stand among the others, and hide only what follows from them.

### Case description

```yaml
gesBlock: case
id: tree-with-reading-errors
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  source: :Text max 12\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Plain of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nschema :Node as {\n  kind: :Tag(#row, #text, #slot) block word\n  path: :Text max 12 optional block value\n  slot: :Tag max 8 name in slots optional\n  size: :Number integer between 0 and 9 optional\n  children: :List(view: @View in :Plain | node: :Node) max 8 depth 4 optional block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\nmain: [\n  source: 'b'\n  slots: [[name: #head], [name: oops]]\n  body: row size: 10 {\n    text 'level', size: 12xx\n    row slot: #tail {\n      text size: 'big', path: = 3\n      text 'x', size: 10\n    }\n    @View:main~\n    text 'x', size: 10\n  }\n]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - {"code": "document.unquotedText", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 33}, "fieldPath": "slots[].name"}
      - {"code": "document.outOfRange", "location": {"root": "content", "path": "views.gesd", "line": 5, "column": 19}, "fieldPath": "body.size"}
      - {"code": "document.unknownUnit", "location": {"root": "content", "path": "views.gesd", "line": 6, "column": 25}}
      - {"code": "document.fieldType", "location": {"root": "content", "path": "views.gesd", "line": 8, "column": 18}, "fieldPath": "body.children[].children[].size"}
      - {"code": "document.invalidLiteral", "location": {"root": "content", "path": "views.gesd", "line": 8, "column": 31}}
      - {"code": "document.outOfRange", "location": {"root": "content", "path": "views.gesd", "line": 9, "column": 23}, "fieldPath": "body.children[].children[].size"}
      - {"code": "store.invalidPin", "location": {"root": "content", "path": "views.gesd", "line": 11, "column": 5}}
      - {"code": "document.outOfRange", "location": {"root": "content", "path": "views.gesd", "line": 12, "column": 21}, "fieldPath": "body.children[].size"}
```

---

## Test: errors of all files of a store

Every file is read and checked beside the broken one. A reference to the type of the broken file is not reported as unknown, because its entry may stand in the part that was not read.

### Case description

```yaml
gesBlock: case
id: store-files
schemaApi: {"sources": ["handle @Unit of :Unit with id :Text max 16\nhandle @Team of :Team with id :Text max 16\nschema :Unit as { name: :Text max 8, count: :Number integer between 1 and 12 }\nschema :Team as { lead: @Unit, size: :Number integer between 1 and 4 }\n"], "store": {"files": [{"root": "content", "path": "units.gesd", "text": ":Store(@Unit)\nscout: [name: 'Scout', count: 13]\ntank [name: 'Tank', count: 1]\ndrone: [name: 'Drone', count: 0]\n"}, {"root": "content2", "path": "teams.gesd", "text": ":Store(@Team)\nred: [lead: @tank, size: 5]\nblue: [lead: @scout, size: word]\n"}], "stores": [{"types": ["Unit", "Team"], "roots": [{"name": "content", "path": "units.gesd"}, {"name": "content2", "path": "teams.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    errors:
      - {"code": "document.outOfRange", "location": {"root": "content", "path": "units.gesd", "line": 2, "column": 31}, "fieldPath": "count"}
      - {"code": "document.missingColon", "location": {"root": "content", "path": "units.gesd", "line": 3, "column": 6}}
      - {"code": "document.outOfRange", "location": {"root": "content", "path": "units.gesd", "line": 4, "column": 31}, "fieldPath": "count"}
      - {"code": "document.outOfRange", "location": {"root": "content2", "path": "teams.gesd", "line": 2, "column": 26}, "fieldPath": "size"}
      - {"code": "document.unquotedText", "location": {"root": "content2", "path": "teams.gesd", "line": 3, "column": 28}, "fieldPath": "size"}
```
