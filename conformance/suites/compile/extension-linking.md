---
formatVersion: 1
suiteId: compile.extension-linking
title: Extension dynamic linking
kind: loadError
level: atomic
categories: [conformance]
tags: [extensions, linking, diagnostics]
---

# Extension dynamic linking

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies that a missing extension fails loading with one link diagnostic per call site, located through the Program's SourceMap and SourceArchive.

---

## Test: Missing extension reports every call site

A Program that calls a missing extension twice reports one diagnostic per call site, in source order, each naming the extension and covering the call.

### Case description

```yaml
gesBlock: case
id: missing-extension-call-sites
sources:
  - name: missing-extension-call-sites.ges
    program: main
```

### Source code under test

```ges
on Boot(bot) {
  publish Probe(value: :navigation.nope(x: bot))
}
function probe(_ value) be [1, :navigation.nope(x: value)]
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: link
    code: link.missingExtension
    symbol: navigation.nope(x)
    sourceName: missing-extension-call-sites.ges
    line: 2
    column: 24
    endLine: 2
    endColumn: 48
  - phase: link
    code: link.missingExtension
    symbol: navigation.nope(x)
    sourceName: missing-extension-call-sites.ges
    line: 4
    column: 32
    endLine: 4
    endColumn: 58
```

---

## Test: Missing extension without a SourceArchive reports lines

Without an archived source the call sites keep their lines but no columns.

### Case description

```yaml
gesBlock: case
id: missing-extension-lines-only
compile:
  debugInfo: [sourceMap]
sources:
  - name: missing-extension-lines-only.ges
    program: main
```

### Source code under test

```ges
on Boot(bot) {
  publish Probe(value: :navigation.nope(x: bot))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: link
    code: link.missingExtension
    symbol: navigation.nope(x)
    sourceName: missing-extension-lines-only.ges
    line: 2
    column: null
    endLine: 2
    endColumn: null
```

---

## Test: Missing extension without debug information reports the symbol

Without a SourceMap the failure keeps one diagnostic with the symbol and no location.

### Case description

```yaml
gesBlock: case
id: missing-extension-without-debug-info
compile:
  debugInfo: []
sources:
  - name: missing-extension-without-debug-info.ges
    program: main
```

### Source code under test

```ges
on Boot(bot) {
  publish Probe(value: :navigation.nope(x: bot), again: :navigation.nope(x: 2))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: link
    code: link.missingExtension
    symbol: navigation.nope(x)
    sourceName: null
    line: null
    column: null
```

---

## Test: Missing nested extension names the whole path

A nested namespace is a namespace of its own: a function that only the namespace above it has does not link. Every call site names the whole path; that of a test ranges from its operand to the name.

### Case description

```yaml
gesBlock: case
id: missing-nested-extension
sources:
  - name: missing-nested-extension.ges
    program: main
```

### Source code under test

```ges
on Boot(bot) {
  publish Probe(value: :test.deep.echo(bot), again: bot is :test.deep.echo, never: bot is not :test.deep.echo)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: link
    code: link.missingExtension
    symbol: test.deep.echo(_)
    sourceName: missing-nested-extension.ges
    line: 2
    column: 24
    endLine: 2
    endColumn: 44
  - phase: link
    code: link.missingExtension
    symbol: test.deep.echo(_)
    sourceName: missing-nested-extension.ges
    line: 2
    column: 53
    endLine: 2
    endColumn: 75
  - phase: link
    code: link.missingExtension
    symbol: test.deep.echo(_)
    sourceName: missing-nested-extension.ges
    line: 2
    column: 84
    endLine: 2
    endColumn: 110
```

---

## Test: A field behind an extension call without parentheses is a longer path

`:test.truth.id` names the function `id` in the namespace `test.truth`, not a field of what `:test.truth` gives; that needs `:test.truth().id`. No schema can declare both, because a function has not the name of a namespace, so the call is undeclared.

### Case description

```yaml
gesBlock: case
id: missing-extension-field-path
kind: compileError
sources:
  - name: missing-extension-field-path.ges
    program: main
```

### Source code under test

```ges
on Start {
  publish Probe(field: :test.truth().id, path: :test.truth.id)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.undeclaredExtension
    symbol: test.truth.id()
    sourceName: missing-extension-field-path.ges
    line: 2
    column: 48
    endLine: 2
    endColumn: 62
```

---

## Test: A missing extension without arguments ends at its name

The range of a call without parentheses and arguments ends at its name, not at the line break after it.

### Case description

```yaml
gesBlock: case
id: missing-extension-line-end
sources:
  - name: missing-extension-line-end.ges
    program: main
```

### Source code under test

```ges
on Start(bot) {
  let first be :test.nope
  let second be :test.nope
    and bot
  let third be :test.nope
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: link
    code: link.missingExtension
    symbol: test.nope()
    sourceName: missing-extension-line-end.ges
    line: 2
    column: 16
    endLine: 2
    endColumn: 26
  - phase: link
    code: link.missingExtension
    symbol: test.nope()
    sourceName: missing-extension-line-end.ges
    line: 3
    column: 17
    endLine: 3
    endColumn: 27
  - phase: link
    code: link.missingExtension
    symbol: test.nope()
    sourceName: missing-extension-line-end.ges
    line: 5
    column: 16
    endLine: 5
    endColumn: 26
```
