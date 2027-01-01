---
formatVersion: 1
suiteId: program.binary-format
title: Portable .gesb V1 fixture manifest
kind: programBinary
level: atomic
categories: [conformance, program-binary]
---

# Portable `.gesb` V1 fixture manifest

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite is both the portable fixture manifest and its executable contract.
Each case names immutable fixture bytes by resource ID, records their packaged
relative path and SHA-256, and defines the expected read, validation, rewrite,
and—where meaningful—runtime result. Runners receive bytes only from an injected
bounded resolver; paths in this document are packaging metadata, not I/O input.

---

## Test: Canonical runtime program reads, rewrites, and executes

This canonical uncompressed runtime-only fixture must validate, rewrite byte for
byte, load into a Host, and preserve its observable message behavior.

### Case description

```yaml
gesBlock: case
id: valid-runtime
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-runtime
  resourceId: gesb-v1.valid-runtime
  relativePath: GesbV1/valid-runtime.gesb
  sha256: DE88FAF472D5283E908DAD35BEAC07F6243B265F7DD4DA66B0B0D012A78D0FBC
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: true
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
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
  rewriteSha256: DE88FAF472D5283E908DAD35BEAC07F6243B265F7DD4DA66B0B0D012A78D0FBC
  moduleName: binaryfixture
  requiredRegisterCount: 3
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
steps:
  execute:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "2" }
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Number.int64", value: "3" }
```

---

## Test: Canonical debug program retains all known optional sections

This fully instrumented canonical fixture validates the ordinary writer path
when DebugSymbols, SourceMap, SourceArchive, and BuildMetadata are present.

### Case description

```yaml
gesBlock: case
id: valid-debug
binaryFixture:
  id: gesb-v1-valid-debug
  resourceId: gesb-v1.valid-debug
  relativePath: GesbV1/valid-debug.gesb
  sha256: 726C63C9A199CDAA4C1F29197AF01A786B3A8DC31400544F7054244969F221A1
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: true
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 726C63C9A199CDAA4C1F29197AF01A786B3A8DC31400544F7054244969F221A1
  moduleName: binaryfixture
  requiredRegisterCount: 3
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
```

---

## Test: Unknown optional section survives canonical rewriting

This optional private section is retained as opaque payload under PreserveAll and
does not affect validation of the known runtime sections.

### Case description

```yaml
gesBlock: case
id: valid-opaque
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-opaque
  resourceId: gesb-v1.valid-opaque
  relativePath: GesbV1/valid-opaque.gesb
  sha256: C46CAC9FB7FE0E8ED034EF90822B6E22A92CDE30FD7A411A7827581F9CE3E79C
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: true
  derivation: "append optional private section 0x8001 version 7"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: C46CAC9FB7FE0E8ED034EF90822B6E22A92CDE30FD7A411A7827581F9CE3E79C
  moduleName: binaryfixture
  opaqueSectionCount: 1
```

---

## Test: An optional section of a reserved type is retained as opaque

The reserved section types have no V1 meaning, so a reader treats an optional one like any unknown
optional section instead of rejecting it.

### Case description

```yaml
gesBlock: case
id: valid-reserved-optional
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-reserved-optional
  resourceId: gesb-v1.valid-reserved-optional
  relativePath: GesbV1/valid-reserved-optional.gesb
  sha256: E25409FD8B732D03A9255884B65002576DA2675C5B58D5344DDB823740D1D520
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: true
  derivation: "valid-opaque with the reserved signature section type 0x0040"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: E25409FD8B732D03A9255884B65002576DA2675C5B58D5344DDB823740D1D520
  moduleName: binaryfixture
  opaqueSectionCount: 1
```

---

## Test: A Required section of a reserved type is an unknown required section

A reserved type carries no V1 meaning that a reader could honor, so Required fails like any unknown
Required section.

### Case description

```yaml
gesBlock: case
id: invalid-reserved-required
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-reserved-required
  resourceId: gesb-v1.invalid-reserved-required
  relativePath: GesbV1/invalid-reserved-required.gesb
  sha256: A4B03481F181287CCA770EF9D78F55A42DE9C531E0DE2957038B95C718FDAA78
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "invalid-unknown-required with the reserved named custom section type 0xFFFE"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: UnknownRequiredSection
  byteOffset: 337
  sectionType: 65534
```

---

## Test: Noncanonical section order rewrites canonically

This case verifies that the reader accepts a valid reversed section order while the writer restores the
canonical section order rather than preserving known raw section bytes.

### Case description

```yaml
gesBlock: case
id: valid-noncanonical-order
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-noncanonical-order
  resourceId: gesb-v1.valid-noncanonical-order
  relativePath: GesbV1/valid-noncanonical-order.gesb
  sha256: 16E2013841ACA210C8FAAFCFD2275F1EA53DA83DB0575B0B2E5DDD73A11C31B8
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: true
  derivation: "reverse complete section frames without changing payloads"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: false
  rewriteSha256: DE88FAF472D5283E908DAD35BEAC07F6243B265F7DD4DA66B0B0D012A78D0FBC
  moduleName: binaryfixture
  opaqueSectionCount: 0
```

---

## Test: Invalid magic is a structural read error

This case changes the first magic byte, which must fail before any section is materialized.

### Case description

```yaml
gesBlock: case
id: invalid-magic
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-magic
  resourceId: gesb-v1.invalid-magic
  relativePath: GesbV1/invalid-magic.gesb
  sha256: 9A91C8994B76EB30F9F7A28ECCBB8AECE0743E66CC01BF7DCFB4DD8C32FDE5C3
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "replace first GESB magic byte with X"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: InvalidMagic
```

---

## Test: Truncated section payload is a structural read error

This case removes the final payload byte while correcting FileSize and must identify the
section payload boundary rather than escape as a platform exception.

### Case description

```yaml
gesBlock: case
id: invalid-truncated-payload
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-truncated-payload
  resourceId: gesb-v1.invalid-truncated-payload
  relativePath: GesbV1/invalid-truncated-payload.gesb
  sha256: C31DCC0F1B9E0C5E9F2C9542FBD4399CA086C87EEC8129FC4DE343217C1007AA
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "remove final payload byte and update FileSize"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: TruncatedSectionPayload
  byteOffset: 295
  sectionType: 48
```

---

## Test: Missing code section is a structural read error

This Program without its required CodeSegment must be rejected with the stable
required-section error and the missing section ID.

### Case description

```yaml
gesBlock: case
id: invalid-missing-code
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-missing-code
  resourceId: gesb-v1.invalid-missing-code
  relativePath: GesbV1/invalid-missing-code.gesb
  sha256: 1BC9441D55862BB987FE8FD865B840CAFBC004FF15847A646D8B77FC479AA11B
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "remove required CodeSegment"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: MissingRequiredSection
  sectionType: 16
```

---

## Test: Duplicate string section is a structural read error

This case appends a second required StringConstantSegment, which must be rejected at the
duplicate section frame.

### Case description

```yaml
gesBlock: case
id: invalid-duplicate-strings
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-duplicate-strings
  resourceId: gesb-v1.invalid-duplicate-strings
  relativePath: GesbV1/invalid-duplicate-strings.gesb
  sha256: BD9CE480E3EE62CA499FB83972FF2F9C4FA2B37128C4E110FE6A9957BE269C7F
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "append duplicate StringConstantSegment"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: DuplicateSection
  byteOffset: 337
  sectionType: 2
```

---

## Test: Invalid string index is a semantic validation error

This out-of-range BindingSegment string reference must survive framing and fail
the shared semantic Program validator with stable section and entry context.

### Case description

```yaml
gesBlock: case
id: invalid-string-index
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-string-index
  resourceId: gesb-v1.invalid-string-index
  relativePath: GesbV1/invalid-string-index.gesb
  sha256: C94B3058AB01921A1A49A145187A1FAA6EB79DE3CE4B9CF767D650E05CB7CEED
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "replace first BindingSegment name index with 0xFFFE"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidStringIndex
  sectionType: 4
  entryIndex: 0
```

---

## Test: Invalid UTF-8 is a structural read error

This invalid byte in a length-delimited string constant must fail strict UTF-8
decoding at a deterministic byte offset.

### Case description

```yaml
gesBlock: case
id: invalid-utf8
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-utf8
  resourceId: gesb-v1.invalid-utf8
  relativePath: GesbV1/invalid-utf8.gesb
  sha256: 21B63F770343B171B65320BA233981FB15631694B0D0131B37F60AE9ED596C84
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "replace first module-name UTF-8 byte with 0xFF"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: InvalidUtf8
  byteOffset: 90
  sectionType: 2
  entryIndex: 3
```

---

## Test: Unknown required section is a structural read error

This case ensures an implementation never skips an unknown section marked Required, even in
the private section-ID range.

### Case description

```yaml
gesBlock: case
id: invalid-unknown-required
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-unknown-required
  resourceId: gesb-v1.invalid-unknown-required
  relativePath: GesbV1/invalid-unknown-required.gesb
  sha256: 4B8654D2CAFEE27985526BE93E2DE12DACE08BBB3E209DB83D8A32AE6C338D77
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "append private section 0x8000 with Required flag"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: UnknownRequiredSection
  byteOffset: 337
  sectionType: 32768
```

---

## Test: Compression on a required V1 section is a structural read error

This V1 case reserves compression codec bits but requires every known runtime section to
remain uncompressed.

### Case description

```yaml
gesBlock: case
id: invalid-required-compression
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-required-compression
  resourceId: gesb-v1.invalid-required-compression
  relativePath: GesbV1/invalid-required-compression.gesb
  sha256: DD6AA897B289707914851EFB609A61B2B5C083F1B109D88FD661C70C64115163
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "set reserved compression codec 1 on ProgramMetadataSegment"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  let result be value + 1
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: UnsupportedCompression
  byteOffset: 18
  sectionType: 1
```

---

## Test: Indirect cyclic call graph is a semantic validation error

This fixture starts from an acyclic `Start -> helper` Program and patches the
helper return into `helper -> Start`. This graph cannot be emitted from valid
source, but every untrusted `.gesb` reader must reject it before Host linking.

### Case description

```yaml
gesBlock: case
id: invalid-indirect-call-cycle
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-indirect-call-cycle
  resourceId: gesb-v1.invalid-indirect-call-cycle
  relativePath: GesbV1/invalid-indirect-call-cycle.gesb
  sha256: 35521038A0B3F48168AE93FBFBA0FE6F09E388EBC63BA3D8A4BDDD35037BA034
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 7
  derivation: "replace helper ReturnValue with Call to Start entry address"
```

### Source code under test

```ges
module indirectcyclefixture

function helper() be 1

on Start {
  let ignored be helper()
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: CyclicCallGraph
```

---

## Test: valid-direct-call

This case preserves the compiled resource requirements of 5 registers and call depth 1, including live caller frames.

### Case description

```yaml
gesBlock: case
id: valid-direct-call
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-direct-call
  resourceId: gesb-v1.valid-direct-call
  relativePath: GesbV1/valid-direct-call.gesb
  sha256: 55A73F1384849C446D560603DD03CCFEEF62329B1FE63CC7E55101E26A833903
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: true
```

### Source code under test

```ges
module resources
function add(_ value) be value + 1
on Start(value) { emit Done(value: add(value)) }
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
  rewriteSha256: 55A73F1384849C446D560603DD03CCFEEF62329B1FE63CC7E55101E26A833903
  moduleName: resources
  requiredRegisterCount: 5
  requiredCallStackDepth: 1
  opaqueSectionCount: 0
steps:
  execute:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "2" }
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Number.int64", value: "3" }
```

---

## Test: underdeclared-depth-direct-call

This case lowers the declared call depth in both the Program metadata and its handler. The declarations still agree with each other, but contradict the unchanged executable code. The reader must reject this Program before execution.

### Case description

```yaml
gesBlock: case
id: underdeclared-depth-direct-call
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-underdeclared-depth-direct-call
  resourceId: gesb-v1.underdeclared-depth-direct-call
  relativePath: GesbV1/underdeclared-depth-direct-call.gesb
  sha256: 4B8758F404BD571E65F5D99F9A9C46B144E69964CA7C557AE63EAC4B2CD3DE04
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "patch RequiredCallStackDepth in ProgramMetadata and handler binding 0 to 0 at file byte offsets 32 and 181 (u16 Little Endian); retain all code and other bytes"
```

### Source code under test

```ges
module resources
function add(_ value) be value + 1
on Start(value) { emit Done(value: add(value)) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: underdeclared-registers-direct-call

This case lowers the declared register requirement in both the Program metadata and its handler. The declarations still agree with each other, but contradict the unchanged executable code. The reader must reject this Program before execution.

### Case description

```yaml
gesBlock: case
id: underdeclared-registers-direct-call
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-underdeclared-registers-direct-call
  resourceId: gesb-v1.underdeclared-registers-direct-call
  relativePath: GesbV1/underdeclared-registers-direct-call.gesb
  sha256: A543CE814AF066B4E991D262C8805807D6CE3FF9FF9D0833A88770DC287B687E
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "patch RequiredRegisterCount in ProgramMetadata and handler binding 0 to 3 at file byte offsets 30 and 179 (u16 Little Endian); retain all code and other bytes"
```

### Source code under test

```ges
module resources
function add(_ value) be value + 1
on Start(value) { emit Done(value: add(value)) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: valid-nested-call

This case preserves the compiled resource requirements of 9 registers and call depth 2, including live caller frames.

### Case description

```yaml
gesBlock: case
id: valid-nested-call
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-nested-call
  resourceId: gesb-v1.valid-nested-call
  relativePath: GesbV1/valid-nested-call.gesb
  sha256: 64AC5E356FFFAD78F56A09B173B8B538B830546E6C0FB20CAC85110A336D5A2D
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: true
```

### Source code under test

```ges
module resources
function add(_ value) be value + 1
function twice(_ value) be add(value) + add(value)
on Start(value) { emit Done(value: twice(value)) }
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
  rewriteSha256: 64AC5E356FFFAD78F56A09B173B8B538B830546E6C0FB20CAC85110A336D5A2D
  moduleName: resources
  requiredRegisterCount: 9
  requiredCallStackDepth: 2
  opaqueSectionCount: 0
steps:
  execute:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "2" }
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Number.int64", value: "6" }
```

---

## Test: underdeclared-depth-nested-call

This case lowers the declared call depth in both the Program metadata and its handler. The declarations still agree with each other, but contradict the unchanged executable code. The reader must reject this Program before execution.

### Case description

```yaml
gesBlock: case
id: underdeclared-depth-nested-call
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-underdeclared-depth-nested-call
  resourceId: gesb-v1.underdeclared-depth-nested-call
  relativePath: GesbV1/underdeclared-depth-nested-call.gesb
  sha256: 2E8CAFA6A91AA09A0B241599038D86651097ACCD9679FC167126FE820744F0C5
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "patch RequiredCallStackDepth in ProgramMetadata and handler binding 0 to 1 at file byte offsets 32 and 190 (u16 Little Endian); retain all code and other bytes"
```

### Source code under test

```ges
module resources
function add(_ value) be value + 1
function twice(_ value) be add(value) + add(value)
on Start(value) { emit Done(value: twice(value)) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: underdeclared-registers-nested-call

This case lowers the declared register requirement in both the Program metadata and its handler. The declarations still agree with each other, but contradict the unchanged executable code. The reader must reject this Program before execution.

### Case description

```yaml
gesBlock: case
id: underdeclared-registers-nested-call
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-underdeclared-registers-nested-call
  resourceId: gesb-v1.underdeclared-registers-nested-call
  relativePath: GesbV1/underdeclared-registers-nested-call.gesb
  sha256: 5F4645897C5E4158815C5CA20397D048ED460241A352E97D53D7D5D58EED8B3E
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "patch RequiredRegisterCount in ProgramMetadata and handler binding 0 to 4 at file byte offsets 30 and 188 (u16 Little Endian); retain all code and other bytes"
```

### Source code under test

```ges
module resources
function add(_ value) be value + 1
function twice(_ value) be add(value) + add(value)
on Start(value) { emit Done(value: twice(value)) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: valid-resource-staging

This case validates the resource contract independently of the stored declarations. Canonical compiler output; code is retained unchanged by its underdeclaration variants.

### Case description

```yaml
gesBlock: case
id: valid-resource-staging
binaryFixture:
  id: gesb-v1-valid-resource-staging
  resourceId: gesb-v1.valid-resource-staging
  relativePath: GesbV1/valid-resource-staging.gesb
  sha256: 9ADB846D67388DD07ECFD27E5E1B5B6404FA73DB02BFAA24A35491ADDA9E0A2B
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Canonical compiler output; code is retained unchanged by its underdeclaration variants."
```

### Source code under test

```ges
module resourceproof
on Start { let values be [1, 2, 3]
 emit Done(value: values) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 9ADB846D67388DD07ECFD27E5E1B5B6404FA73DB02BFAA24A35491ADDA9E0A2B
  moduleName: resourceproof
  requiredRegisterCount: 4
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
```

---

## Test: underdeclared-resource-staging-registers

This case validates the resource contract independently of the stored declarations. Reduce only the selected handler register requirement by one and set the program requirement to the same value; retain every instruction.

### Case description

```yaml
gesBlock: case
id: underdeclared-resource-staging-registers
binaryFixture:
  id: gesb-v1-underdeclared-resource-staging-registers
  resourceId: gesb-v1.underdeclared-resource-staging-registers
  relativePath: GesbV1/underdeclared-resource-staging-registers.gesb
  sha256: 644BE694E2EB1D05AF248D2DC0739D2093318949852CA514CC5B6E89A803787B
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Reduce only the selected handler register requirement by one and set the program requirement to the same value; retain every instruction."
```

### Source code under test

```ges
module resourceproof
on Start { let values be [1, 2, 3]
 emit Done(value: values) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: invalid-resource-interrupted-stage

This case validates the resource contract independently of the stored declarations. Replace the middle StageInteger of the three-value sequence with Nop; keep all resource declarations.

### Case description

```yaml
gesBlock: case
id: invalid-resource-interrupted-stage
binaryFixture:
  id: gesb-v1-invalid-resource-interrupted-stage
  resourceId: gesb-v1.invalid-resource-interrupted-stage
  relativePath: GesbV1/invalid-resource-interrupted-stage.gesb
  sha256: F80EEE903232D7B16DFBEB5967C2F42A6834333931C7430DF29C91B2C7FE0DB4
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Replace the middle StageInteger of the three-value sequence with Nop; keep all resource declarations."
```

### Source code under test

```ges
module resourceproof
on Start { let values be [1, 2, 3]
 emit Done(value: values) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: invalid-resource-growing-loop

This case validates the resource contract independently of the stored declarations. Replace the final ReturnVoid with Jump to the entry prolog. Each iteration would allocate the frame again.

### Case description

```yaml
gesBlock: case
id: invalid-resource-growing-loop
binaryFixture:
  id: gesb-v1-invalid-resource-growing-loop
  resourceId: gesb-v1.invalid-resource-growing-loop
  relativePath: GesbV1/invalid-resource-growing-loop.gesb
  sha256: B1E0C0E33CCA5EB56047BBDE6BA74B5907FB707D027040EDB02122BCE701E516
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Replace the final ReturnVoid with Jump to the entry prolog. Each iteration would allocate the frame again."
```

### Source code under test

```ges
module resourceproof
on Start { let values be [1, 2, 3]
 emit Done(value: values) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: valid-resource-balanced-loop

This case validates the resource contract independently of the stored declarations. Direct V1 control-flow fixture: reserve one root local, reserve/release one iteration local, then return to the unchanged one-local loop header. Peak is two registers, depth zero. This validation fixture is not executed.

### Case description

```yaml
gesBlock: case
id: valid-resource-balanced-loop
binaryFixture:
  id: gesb-v1-valid-resource-balanced-loop
  resourceId: gesb-v1.valid-resource-balanced-loop
  relativePath: GesbV1/valid-resource-balanced-loop.gesb
  sha256: 81CCBEF01CFB24565EC06A4CD9CCF2489A058CB49B3C6C46BA794EFB75F5EC0A
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Direct V1 control-flow fixture: reserve one root local, reserve/release one iteration local, then return to the unchanged one-local loop header. Peak is two registers, depth zero. This validation fixture is not executed."
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 81CCBEF01CFB24565EC06A4CD9CCF2489A058CB49B3C6C46BA794EFB75F5EC0A
  moduleName: resourceproof
  requiredRegisterCount: 2
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
```

---

## Test: valid-resource-record-create

This case validates the resource contract independently of the stored declarations. Canonical compiler output; code is retained unchanged by its underdeclaration variants.

### Case description

```yaml
gesBlock: case
id: valid-resource-record-create
binaryFixture:
  id: gesb-v1-valid-resource-record-create
  resourceId: gesb-v1.valid-resource-record-create
  relativePath: GesbV1/valid-resource-record-create.gesb
  sha256: D29690D35FEC9C984EE468DA493F1B68D94130BA26F7F98FFDA91CA2F84DC23C
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Canonical compiler output; code is retained unchanged by its underdeclaration variants."
```

### Source code under test

```ges
module resourceproof
record :Item as { value: :Number }
on Start(value) { let item be :Item(value: value)
 emit Done(value: item.value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: D29690D35FEC9C984EE468DA493F1B68D94130BA26F7F98FFDA91CA2F84DC23C
  moduleName: resourceproof
  requiredRegisterCount: 7
  requiredCallStackDepth: 1
  opaqueSectionCount: 0
```

---

## Test: underdeclared-resource-record-create-registers

This case validates the resource contract independently of the stored declarations. Reduce only the selected handler register requirement by one and set the program requirement to the same value; retain every instruction.

### Case description

```yaml
gesBlock: case
id: underdeclared-resource-record-create-registers
binaryFixture:
  id: gesb-v1-underdeclared-resource-record-create-registers
  resourceId: gesb-v1.underdeclared-resource-record-create-registers
  relativePath: GesbV1/underdeclared-resource-record-create-registers.gesb
  sha256: 357605C8341EF8B68D11F851BB1A193EA422233536EAA6B0444CF6C7104BC9AA
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Reduce only the selected handler register requirement by one and set the program requirement to the same value; retain every instruction."
```

### Source code under test

```ges
module resourceproof
record :Item as { value: :Number }
on Start(value) { let item be :Item(value: value)
 emit Done(value: item.value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: underdeclared-resource-record-create-depth

This case validates the resource contract independently of the stored declarations. Set handler and program call depth to zero; retain the constructor call and all other bytes.

### Case description

```yaml
gesBlock: case
id: underdeclared-resource-record-create-depth
binaryFixture:
  id: gesb-v1-underdeclared-resource-record-create-depth
  resourceId: gesb-v1.underdeclared-resource-record-create-depth
  relativePath: GesbV1/underdeclared-resource-record-create-depth.gesb
  sha256: 79BE8A60FB1E262A716A95B6F9384C94D2E595FD0DD0D656A2489BB877F35A51
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Set handler and program call depth to zero; retain the constructor call and all other bytes."
```

### Source code under test

```ges
module resourceproof
record :Item as { value: :Number }
on Start(value) { let item be :Item(value: value)
 emit Done(value: item.value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: valid-resource-record-cast

This case validates the resource contract independently of the stored declarations. Canonical compiler output; code is retained unchanged by its underdeclaration variants.

### Case description

```yaml
gesBlock: case
id: valid-resource-record-cast
binaryFixture:
  id: gesb-v1-valid-resource-record-cast
  resourceId: gesb-v1.valid-resource-record-cast
  relativePath: GesbV1/valid-resource-record-cast.gesb
  sha256: 1278A351FC903AE22163091F2EC53BB7EB59AE8156A2C21CD4A0F9874EBB1EC0
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Canonical compiler output; code is retained unchanged by its underdeclaration variants."
```

### Source code under test

```ges
module resourceproof
record :Item as { value: :Number }
on Start(value) { let item be ([value: value]) as :Item
 emit Done(value: item.value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 1278A351FC903AE22163091F2EC53BB7EB59AE8156A2C21CD4A0F9874EBB1EC0
  moduleName: resourceproof
  requiredRegisterCount: 7
  requiredCallStackDepth: 1
  opaqueSectionCount: 0
```

---

## Test: underdeclared-resource-record-cast-registers

This case validates the resource contract independently of the stored declarations. Reduce only the selected handler register requirement by one and set the program requirement to the same value; retain every instruction.

### Case description

```yaml
gesBlock: case
id: underdeclared-resource-record-cast-registers
binaryFixture:
  id: gesb-v1-underdeclared-resource-record-cast-registers
  resourceId: gesb-v1.underdeclared-resource-record-cast-registers
  relativePath: GesbV1/underdeclared-resource-record-cast-registers.gesb
  sha256: F0F47B7BFCC2173AA682884B574EFE4015D5643778F739B72D16FA6590BA28C2
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Reduce only the selected handler register requirement by one and set the program requirement to the same value; retain every instruction."
```

### Source code under test

```ges
module resourceproof
record :Item as { value: :Number }
on Start(value) { let item be ([value: value]) as :Item
 emit Done(value: item.value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: underdeclared-resource-record-cast-depth

This case validates the resource contract independently of the stored declarations. Set handler and program call depth to zero; retain the constructor call and all other bytes.

### Case description

```yaml
gesBlock: case
id: underdeclared-resource-record-cast-depth
binaryFixture:
  id: gesb-v1-underdeclared-resource-record-cast-depth
  resourceId: gesb-v1.underdeclared-resource-record-cast-depth
  relativePath: GesbV1/underdeclared-resource-record-cast-depth.gesb
  sha256: 38D00E426972285BCBF82654970E043A82FDFFB3B7CC99FAF98132BB0DFB9A1A
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Set handler and program call depth to zero; retain the constructor call and all other bytes."
```

### Source code under test

```ges
module resourceproof
record :Item as { value: :Number }
on Start(value) { let item be ([value: value]) as :Item
 emit Done(value: item.value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: valid-resource-per-handler

This case validates the resource contract independently of the stored declarations. Canonical compiler output; code is retained unchanged by its underdeclaration variants.

### Case description

```yaml
gesBlock: case
id: valid-resource-per-handler
binaryFixture:
  id: gesb-v1-valid-resource-per-handler
  resourceId: gesb-v1.valid-resource-per-handler
  relativePath: GesbV1/valid-resource-per-handler.gesb
  sha256: 9FB5EC245800D7AC681BA6E9229D0D951CC978125D85D30C3C2F8584D380FFE6
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Canonical compiler output; code is retained unchanged by its underdeclaration variants."
```

### Source code under test

```ges
module resourceproof
function add(_ value) be value + 1
on First(value) {
 emit Done(value: add(value)) }
on Second(value) {
 emit Done(value: add(add(value))) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 9FB5EC245800D7AC681BA6E9229D0D951CC978125D85D30C3C2F8584D380FFE6
  moduleName: resourceproof
  requiredRegisterCount: 5
  requiredCallStackDepth: 1
  opaqueSectionCount: 0
```

---

## Test: underdeclared-resource-per-handler-registers

This case validates the resource contract independently of the stored declarations. Reduce only the selected handler register requirement by one; retain the larger program maximum supplied by the other handler.

### Case description

```yaml
gesBlock: case
id: underdeclared-resource-per-handler-registers
binaryFixture:
  id: gesb-v1-underdeclared-resource-per-handler-registers
  resourceId: gesb-v1.underdeclared-resource-per-handler-registers
  relativePath: GesbV1/underdeclared-resource-per-handler-registers.gesb
  sha256: DFF5E5A0B803AC9D40621241E10448B21FEC7E91710CA70FBEB9ED4B4F70FEC5
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Reduce only the selected handler register requirement by one; retain the larger program maximum supplied by the other handler."
```

### Source code under test

```ges
module resourceproof
function add(_ value) be value + 1
on First(value) {
 emit Done(value: add(value)) }
on Second(value) {
 emit Done(value: add(add(value))) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
```

---

## Test: valid-parse-literal

This case checks the ParseLiteral binary contract. Canonical ParseLiteral with a separate input and output register.

### Case description

```yaml
gesBlock: case
id: valid-parse-literal
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-parse-literal
  resourceId: gesb-v1.valid-parse-literal
  relativePath: GesbV1/valid-parse-literal.gesb
  sha256: 7ED102B0D8264E5A7E1D2BF1E80D4711D8E514D9348CEFC9D2BBB97BFCE11D07
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Canonical ParseLiteral with a separate input and output register."
  compareCompiledRuntime: true
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse value) }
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
  rewriteSha256: 7ED102B0D8264E5A7E1D2BF1E80D4711D8E514D9348CEFC9D2BBB97BFCE11D07
  moduleName: parsefixture
  requiredRegisterCount: 2
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
steps:
  execute:
    input:
      args:
        - name: value
          value: { type: ":Text", value: "[1, \"1\"]" }
    local:
      - name: Done
        args:
          - name: value
            value:
              type: ":List"
              items:
                - { type: ":Number.int64", value: "1" }
                - { type: ":Text", value: "1" }
```

---

## Test: invalid-parse-source

This case checks the ParseLiteral binary contract. Replace byte(s) at ParseLiteral instruction 1, operand offset 4, with ffff.

### Case description

```yaml
gesBlock: case
id: invalid-parse-source
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-parse-source
  resourceId: gesb-v1.invalid-parse-source
  relativePath: GesbV1/invalid-parse-source.gesb
  sha256: 8B6E8431FEF718314A38F9F335F5B0ED8FC9A19FE009998AE943555A1FC4E66E
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace byte(s) at ParseLiteral instruction 1, operand offset 4, with ffff."
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse value) }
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

## Test: invalid-parse-target

This case checks the ParseLiteral binary contract. Replace byte(s) at ParseLiteral instruction 1, operand offset 2, with ffff.

### Case description

```yaml
gesBlock: case
id: invalid-parse-target
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-parse-target
  resourceId: gesb-v1.invalid-parse-target
  relativePath: GesbV1/invalid-parse-target.gesb
  sha256: FAC1069083B1EE1D43D2D0C49133F55F8371DC81207DF64AE50BDC2D32568093
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace byte(s) at ParseLiteral instruction 1, operand offset 2, with ffff."
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse value) }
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

## Test: invalid-parse-flags

This case checks the ParseLiteral binary contract. Replace byte(s) at ParseLiteral instruction 1, operand offset 1, with 01.

### Case description

```yaml
gesBlock: case
id: invalid-parse-flags
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-parse-flags
  resourceId: gesb-v1.invalid-parse-flags
  relativePath: GesbV1/invalid-parse-flags.gesb
  sha256: 03A8AC49A85A700B043BA0B7B81E8642FD658A61831A6EE6052F3033E4ED36BA
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace byte(s) at ParseLiteral instruction 1, operand offset 1, with 01."
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse value) }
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

## Test: invalid-parse-unused-word

This case checks the ParseLiteral binary contract. Replace byte(s) at ParseLiteral instruction 1, operand offset 6, with 01.

### Case description

```yaml
gesBlock: case
id: invalid-parse-unused-word
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-parse-unused-word
  resourceId: gesb-v1.invalid-parse-unused-word
  relativePath: GesbV1/invalid-parse-unused-word.gesb
  sha256: 40A09D9F516880F94C6E79877C018752076F8EDEBC2CF0105D49557F3B622194
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace byte(s) at ParseLiteral instruction 1, operand offset 6, with 01."
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse value) }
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

## Test: invalid-parse-payload

This case checks the ParseLiteral binary contract. Replace byte(s) at ParseLiteral instruction 1, operand offset 8, with 01.

### Case description

```yaml
gesBlock: case
id: invalid-parse-payload
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-parse-payload
  resourceId: gesb-v1.invalid-parse-payload
  relativePath: GesbV1/invalid-parse-payload.gesb
  sha256: BC42434037383F709C20400B3381784FF4E89E94D986A329A1AD2FD0C4B5015B
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace byte(s) at ParseLiteral instruction 1, operand offset 8, with 01."
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse value) }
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

## Test: valid-parse-literal-strict

This case checks the ParseLiteral binary contract. Canonical strict ParseLiteral sets only the Strict flag `0x40` in the unit/flag byte and writes `nothing` for unrecognized Text.

### Case description

```yaml
gesBlock: case
id: valid-parse-literal-strict
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-parse-literal-strict
  resourceId: gesb-v1.valid-parse-literal-strict
  relativePath: GesbV1/valid-parse-literal-strict.gesb
  sha256: B8D347079C0A95E256134A1B6E411F7FD9D51F9235CF12A8AF20CDB59AFFB2E6
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Canonical strict ParseLiteral with a separate input and output register."
  compareCompiledRuntime: true
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse strict value) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| recognized | Start | completion | |
| unrecognized | Start | completion | |

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: B8D347079C0A95E256134A1B6E411F7FD9D51F9235CF12A8AF20CDB59AFFB2E6
  moduleName: parsefixture
  requiredRegisterCount: 2
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
steps:
  recognized:
    input:
      args:
        - name: value
          value: { type: ":Text", value: "'standard'" }
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Text", value: "standard" }
  unrecognized:
    input:
      args:
        - name: value
          value: { type: ":Text", value: "standard" }
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Nothing" }
```

---

## Test: invalid-parse-strict-flags

This case checks the ParseLiteral binary contract. Replace byte(s) at strict ParseLiteral instruction 1, operand offset 1, with 60, adding a reserved flag to Strict.

### Case description

```yaml
gesBlock: case
id: invalid-parse-strict-flags
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-parse-strict-flags
  resourceId: gesb-v1.invalid-parse-strict-flags
  relativePath: GesbV1/invalid-parse-strict-flags.gesb
  sha256: 561E1EBBB3EA80705C749BE6CBC64AA476B1059EFDC509C155A3004FDADBB918
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace byte(s) at strict ParseLiteral instruction 1, operand offset 1, with 60."
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse strict value) }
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

## Test: invalid-reserved-opcode-f5

This case checks the ParseLiteral binary contract. Replace byte(s) at ParseLiteral instruction 1, operand offset 0, with f5.

### Case description

```yaml
gesBlock: case
id: invalid-reserved-opcode-f5
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-reserved-opcode-f5
  resourceId: gesb-v1.invalid-reserved-opcode-f5
  relativePath: GesbV1/invalid-reserved-opcode-f5.gesb
  sha256: 4714486C6D07E3CF1CC5FBA605BAF68ADA0369DF4636D80A154FC7E83DEFF005
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace byte(s) at ParseLiteral instruction 1, operand offset 0, with f5."
```

### Source code under test

```ges
module parsefixture
on Start(value) { emit Done(value: parse value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOpcode
  sectionType: 16
  entryIndex: 1
```

---

## Test: valid-unused-routine

This case retains a fully instrumented unused function whose frame exceeds the handler resource maximum.

### Case description

```yaml
gesBlock: case
id: valid-unused-routine
binaryFixture:
  id: gesb-v1-valid-unused-routine
  resourceId: gesb-v1.valid-unused-routine
  relativePath: GesbV1/valid-unused-routine.gesb
  sha256: 70A5C7CB18ADCF365FCDF34F0A37AB577D4676263CEB1E1D2987E0BF099D6C56
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Canonical compiler output with all debug sections."
  compareCompiledRuntime: true
```

### Source code under test

```ges
module unusedfixture
function unused(first, second) be first + second
on Start(value) { emit Done(value: value) }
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
  rewriteSha256: 70A5C7CB18ADCF365FCDF34F0A37AB577D4676263CEB1E1D2987E0BF099D6C56
  moduleName: unusedfixture
  requiredRegisterCount: 1
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
steps:
  execute:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "42" }
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Number.int64", value: "42" }
```

---

## Test: valid-unused-routine-no-handler

This case retains a fully instrumented unused function whose frame exceeds the handler resource maximum.

### Case description

```yaml
gesBlock: case
id: valid-unused-routine-no-handler
binaryFixture:
  id: gesb-v1-valid-unused-routine-no-handler
  resourceId: gesb-v1.valid-unused-routine-no-handler
  relativePath: GesbV1/valid-unused-routine-no-handler.gesb
  sha256: 6B70F8FEF7312D2255C302AADF8107479062B7489953D8CF90E8A0277C7D05EE
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Canonical compiler output with all debug sections."
  compareCompiledRuntime: true
```

### Source code under test

```ges
module unusedfixture
function unused(first, second) be first + second
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 6B70F8FEF7312D2255C302AADF8107479062B7489953D8CF90E8A0277C7D05EE
  moduleName: unusedfixture
  requiredRegisterCount: 0
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
```

---

## Test: invalid-unused-routine-register

This case rejects register 100 in the unused function, whose frame has only three registers.

### Case description

```yaml
gesBlock: case
id: invalid-unused-routine-register
binaryFixture:
  id: gesb-v1-invalid-unused-routine-register
  resourceId: gesb-v1.invalid-unused-routine-register
  relativePath: GesbV1/invalid-unused-routine-register.gesb
  sha256: 66577A4197605BE0D59D4AF35C0E27988E87A338B27E4F5631BED5297B86770B
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "From valid-unused-routine.gesb, set the Add instruction X register at code index 4 to 100."
```

### Source code under test

```ges
module unusedfixture
function unused(first, second) be first + second
on Start(value) { emit Done(value: value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 4
```

---

## Test: invalid-unused-routine-debug-register

This case rejects debug register 100 in an unused function, independent of handler reachability.

### Case description

```yaml
gesBlock: case
id: invalid-unused-routine-debug-register
binaryFixture:
  id: gesb-v1-invalid-unused-routine-debug-register
  resourceId: gesb-v1.invalid-unused-routine-debug-register
  relativePath: GesbV1/invalid-unused-routine-debug-register.gesb
  sha256: 363815E791997490234EFB298E78D55940B6549AFB404B48B6C627CCF0FE62A1
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "From valid-unused-routine.gesb, set the first DebugSymbols record RegisterId to 100."
```

### Source code under test

```ges
module unusedfixture
function unused(first, second) be first + second
on Start(value) { emit Done(value: value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidDebugSymbol
  sectionType: 32
  entryIndex: 0
```

---

## Test: map stage count mismatch produces Nothing and clears staging

This case executes accepted V1 bytecode with too few, too many, and no staged map values, including a key list longer than the register storage. Each mismatch produces Nothing, and a subsequent valid map proves that staging is cleared.

### Case description

```yaml
gesBlock: case
id: valid-map-stage-count-mismatch
binaryFixture:
  id: gesb-v1-valid-map-stage-count-mismatch
  resourceId: gesb-v1.valid-map-stage-count-mismatch
  relativePath: GesbV1/valid-map-stage-count-mismatch.gesb
  sha256: 7246EBD7ED9EC6EA5C6A6F7685465C9B11483AFE15C316DBD63531DEB675D3A1
  compilerId: ges.fixture.direct
  compilerVersion: 0.1.0
  programVersion: 0
  compareCompiledRuntime: false
  derivation: "Direct V1 fixture without debug or build metadata. Strings: mapstaging, Start, Done, key, missing, extra, unstaged, empty, valid. Lists: empty, 64 copies of string index 3, [3], [4,5,6,7,8], [0,1,2,3,4]. Start() reserves five locals, stages 1 and creates r0 with 64 keys; stages 1 and 2 and creates r1 with one key; creates r2 with one key and no staged values; stages 3 and creates r3 with no keys; stages 7 and creates r4 with one key; emits Done(missing:r0,extra:r1,unstaged:r2,empty:r3,valid:r4) and returns. Program and handler resource declarations are seven registers and zero call depth."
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
  rewriteSha256: 7246EBD7ED9EC6EA5C6A6F7685465C9B11483AFE15C316DBD63531DEB675D3A1
  moduleName: mapstaging
  requiredRegisterCount: 7
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
steps:
  execute:
    input: { args: [] }
    local:
      - name: Done
        args:
          - name: missing
            value: { type: ":Nothing" }
          - name: extra
            value: { type: ":Nothing" }
          - name: unstaged
            value: { type: ":Nothing" }
          - name: empty
            value: { type: ":Nothing" }
          - name: valid
            value:
              type: ":Map"
              entries:
                - key: key
                  value: { type: ":Number.int64", value: "7" }
```

---

## Test: valid-result-send

This case verifies canonical result-bearing send compilation.

### Case description

```yaml
gesBlock: case
id: valid-result-send
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-result-send
  resourceId: gesb-v1.valid-result-send
  relativePath: GesbV1/valid-result-send.gesb
  sha256: 877ECDAD1CD167BFBF5091BBB1334AB4DE85140947F089FA9BBE8B22D1914ECF
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Canonical result-bearing send compilation."
```

### Source code under test

```ges
module sendfixture
on Start(delay) {
  let accepted be emit after delay Ping(value: 7) with #ready
  emit Done(value: accepted)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
```

---

## Test: send-invalid-flags

This case rejects instruction 3 after replacing operand offset 1 with 20.

### Case description

```yaml
gesBlock: case
id: send-invalid-flags
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-send-invalid-flags
  resourceId: gesb-v1.send-invalid-flags
  relativePath: GesbV1/send-invalid-flags.gesb
  sha256: CFD69147DF5746D75C269DE9DF27789E57CE12D693B2B325014787EEDF52659C
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 operand offset 1 with 20."
```

### Source code under test

```ges
module sendfixture
on Start(delay) {
  let accepted be emit after delay Ping(value: 7) with #ready
  emit Done(value: accepted)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: send-invalid-unit

This case rejects instruction 3 after replacing operand offset 1 with 43.

### Case description

```yaml
gesBlock: case
id: send-invalid-unit
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-send-invalid-unit
  resourceId: gesb-v1.send-invalid-unit
  relativePath: GesbV1/send-invalid-unit.gesb
  sha256: 2F9B49361E4A0C136C4E6D7857BAC3E8CBD25996E4015231D2CC80C932D54C86
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 operand offset 1 with 43."
```

### Source code under test

```ges
module sendfixture
on Start(delay) {
  let accepted be emit after delay Ping(value: 7) with #ready
  emit Done(value: accepted)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: send-invalid-result

This case rejects instruction 3 after replacing operand offset 2 with ffff.

### Case description

```yaml
gesBlock: case
id: send-invalid-result
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-send-invalid-result
  resourceId: gesb-v1.send-invalid-result
  relativePath: GesbV1/send-invalid-result.gesb
  sha256: D11EB1EA2976C303EF1D4242CC72028623C965DF107A5297628D34F0AB7E6B4C
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 operand offset 2 with ffff."
```

### Source code under test

```ges
module sendfixture
on Start(delay) {
  let accepted be emit after delay Ping(value: 7) with #ready
  emit Done(value: accepted)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: send-invalid-binding

This case rejects instruction 3 after replacing operand offset 4 with feff.

### Case description

```yaml
gesBlock: case
id: send-invalid-binding
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-send-invalid-binding
  resourceId: gesb-v1.send-invalid-binding
  relativePath: GesbV1/send-invalid-binding.gesb
  sha256: 7F195C57E0E346312272B19B5CB5B42117FE1390044BAD3D31BD5A7C4E50E1A6
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 operand offset 4 with feff."
```

### Source code under test

```ges
module sendfixture
on Start(delay) {
  let accepted be emit after delay Ping(value: 7) with #ready
  emit Done(value: accepted)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: send-invalid-tags

This case rejects instruction 3 after replacing operand offset 8 with ffff.

### Case description

```yaml
gesBlock: case
id: send-invalid-tags
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-send-invalid-tags
  resourceId: gesb-v1.send-invalid-tags
  relativePath: GesbV1/send-invalid-tags.gesb
  sha256: 1C33B1D1195B197C028276809BC469812E2C3D99B415E6FEF6146E6A4B5F8D3F
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 operand offset 8 with ffff."
```

### Source code under test

```ges
module sendfixture
on Start(delay) {
  let accepted be emit after delay Ping(value: 7) with #ready
  emit Done(value: accepted)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidListIndex
  sectionType: 16
  entryIndex: 3
```

---

## Test: send-invalid-delay

This case rejects instruction 3 after replacing operand offset 10 with ffff.

### Case description

```yaml
gesBlock: case
id: send-invalid-delay
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-send-invalid-delay
  resourceId: gesb-v1.send-invalid-delay
  relativePath: GesbV1/send-invalid-delay.gesb
  sha256: 7DB3DB550172FCC7C6505DE3C1FA95C20AFA7C422E08986C0BF584FABF7A0993
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 operand offset 10 with ffff."
```

### Source code under test

```ges
module sendfixture
on Start(delay) {
  let accepted be emit after delay Ping(value: 7) with #ready
  emit Done(value: accepted)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: send-reserved-payload

This case rejects instruction 3 after replacing operand offset 12 with 0100.

### Case description

```yaml
gesBlock: case
id: send-reserved-payload
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-send-reserved-payload
  resourceId: gesb-v1.send-reserved-payload
  relativePath: GesbV1/send-reserved-payload.gesb
  sha256: 8749F958289647DF6CCC8CFE60A59F5559C473CD5FFEFE6B60D82187F64D5D65
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 operand offset 12 with 0100."
```

### Source code under test

```ges
module sendfixture
on Start(delay) {
  let accepted be emit after delay Ping(value: 7) with #ready
  emit Done(value: accepted)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: data-forms

This case checks: Canonical constructor and split compilation.

### Case description

```yaml
gesBlock: case
id: data-forms
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-data-forms
  resourceId: gesb-v1.data-forms
  relativePath: GesbV1/data-forms.gesb
  sha256: 816953604C3092DD91CC0C45CC2854E7BCD5AAC48FB9E5BDDC91C9DC7E5609E2
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Canonical constructor and split compilation."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 816953604C3092DD91CC0C45CC2854E7BCD5AAC48FB9E5BDDC91C9DC7E5609E2
```

---

## Test: data-invalid-flags

This case checks: Replace instruction 3 byte offset 1 with 20.

### Case description

```yaml
gesBlock: case
id: data-invalid-flags
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-data-invalid-flags
  resourceId: gesb-v1.data-invalid-flags
  relativePath: GesbV1/data-invalid-flags.gesb
  sha256: 53662267481ED8FC64E3A26C1300EF74E0FD7FABA83323380506D8E1BF34BFED
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 byte offset 1 with 20."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: data-invalid-type-index

This case checks: Replace instruction 3 byte offset 4 with ffff.

### Case description

```yaml
gesBlock: case
id: data-invalid-type-index
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-data-invalid-type-index
  resourceId: gesb-v1.data-invalid-type-index
  relativePath: GesbV1/data-invalid-type-index.gesb
  sha256: 3175719197A34F7D65537CE10AD1FE2A7D0BCDE426537344CEC40A680DC83C97
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 byte offset 4 with ffff."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidStringIndex
  sectionType: 16
  entryIndex: 3
```

---

## Test: data-invalid-label-list

This case checks: Replace instruction 3 byte offset 8 with ffff.

### Case description

```yaml
gesBlock: case
id: data-invalid-label-list
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-data-invalid-label-list
  resourceId: gesb-v1.data-invalid-label-list
  relativePath: GesbV1/data-invalid-label-list.gesb
  sha256: 488DF9AB62121B0C04B2973AF0F1AE460AB181A726BA0503B61F6C3E25FDBBC0
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 byte offset 8 with ffff."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidListIndex
  sectionType: 16
  entryIndex: 3
```

---

## Test: data-invalid-reserved

This case checks: Replace instruction 3 byte offset 10 with 0100.

### Case description

```yaml
gesBlock: case
id: data-invalid-reserved
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-data-invalid-reserved
  resourceId: gesb-v1.data-invalid-reserved
  relativePath: GesbV1/data-invalid-reserved.gesb
  sha256: C49C0512C103D8B86AA89405F053E05ABD0FF37AD1029BE3BA8158B8D9E6B22A
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 byte offset 10 with 0100."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: split-invalid-mode

This case checks: Replace instruction 9 byte offset 8 with 0200.

### Case description

```yaml
gesBlock: case
id: split-invalid-mode
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-split-invalid-mode
  resourceId: gesb-v1.split-invalid-mode
  relativePath: GesbV1/split-invalid-mode.gesb
  sha256: 035F2C92F45EC8E67E6D1FCDB2EFC680DD35D4E808DB4ACB24BD45C9E20467C9
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 9 byte offset 8 with 0200."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 9
```

---

## Test: split-invalid-register

This case checks: Replace instruction 9 byte offset 4 with ffff.

### Case description

```yaml
gesBlock: case
id: split-invalid-register
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-split-invalid-register
  resourceId: gesb-v1.split-invalid-register
  relativePath: GesbV1/split-invalid-register.gesb
  sha256: 3FFED0CB35AD1D12CFB3CF12C291909CC6C8AD0A0C1B2777389DBE16D699660D
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 9 byte offset 4 with ffff."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 9
```

---

## Test: split-invalid-unit

This case checks: Replace instruction 9 byte offset 1 with 01.

### Case description

```yaml
gesBlock: case
id: split-invalid-unit
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-split-invalid-unit
  resourceId: gesb-v1.split-invalid-unit
  relativePath: GesbV1/split-invalid-unit.gesb
  sha256: 25E095F90ECB73C5761E7D37F64600C291F6C95127B5E4272B75F9331B6DE18A
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 9 byte offset 1 with 01."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 9
```

---

## Test: split-invalid-whitespace-register

This case checks: Replace instruction 10 byte offset 6 with 0100.

### Case description

```yaml
gesBlock: case
id: split-invalid-whitespace-register
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-split-invalid-whitespace-register
  resourceId: gesb-v1.split-invalid-whitespace-register
  relativePath: GesbV1/split-invalid-whitespace-register.gesb
  sha256: 5F8575A17FDF9DFBB1857358C93BD3AC73530D5837C5438979675DD53BC8CF61
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 10 byte offset 6 with 0100."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 10
```

---

## Test: data-unknown-constructor

This case checks: Replace instruction 3 word offset 4 with 0.

### Case description

```yaml
gesBlock: case
id: data-unknown-constructor
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-data-unknown-constructor
  resourceId: gesb-v1.data-unknown-constructor
  relativePath: GesbV1/data-unknown-constructor.gesb
  sha256: 17E10C9B87922FB12B4E52C6B30EC2F11352E5A37E669A293F6CE73EFDE059DC
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 word offset 4 with 0."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: data-mismatched-labels

This case checks: Replace instruction 3 word offset 8 with 1.

### Case description

```yaml
gesBlock: case
id: data-mismatched-labels
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-data-mismatched-labels
  resourceId: gesb-v1.data-mismatched-labels
  relativePath: GesbV1/data-mismatched-labels.gesb
  sha256: EA3D5C59F199EFBA0D9EC01F74AF28A7F49EFCF29B21BE41D5B2E40A2C94C6D1
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Replace instruction 3 word offset 8 with 1."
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

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: The message name Unit__ire is a semantic validation error

A `_` in a message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: invalid-message-name-doubled-underscore
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-message-name-doubled-underscore
  resourceId: gesb-v1.invalid-message-name-doubled-underscore
  relativePath: GesbV1/invalid-message-name-doubled-underscore.gesb
  sha256: 6BADDAC29DE82529C87ACC90016036B92793458129DD9329E6473123B3A5B3B8
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant Unit_Fire with Unit__ire"
```

### Source code under test

```ges
module binaryfixture

record :Unit_Mount as {
  slot: :Number
}

on Unit_Fire {
  emit Done(value: :Unit_Mount(slot: 1))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 0
```

---

## Test: The message name Unit_1ire is a semantic validation error

A `_` in a message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: invalid-message-name-digit-segment
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-message-name-digit-segment
  resourceId: gesb-v1.invalid-message-name-digit-segment
  relativePath: GesbV1/invalid-message-name-digit-segment.gesb
  sha256: AB2CD85E84ED051164310FA230F0744E6EAA0FBF2C9D861B135F8DA06C453517
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant Unit_Fire with Unit_1ire"
```

### Source code under test

```ges
module binaryfixture

record :Unit_Mount as {
  slot: :Number
}

on Unit_Fire {
  emit Done(value: :Unit_Mount(slot: 1))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 0
```

---

## Test: The message name Unit_fire is a semantic validation error

A `_` in a message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: invalid-message-name-lowercase-segment
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-message-name-lowercase-segment
  resourceId: gesb-v1.invalid-message-name-lowercase-segment
  relativePath: GesbV1/invalid-message-name-lowercase-segment.gesb
  sha256: 593C0B06A77F58B7B76B3B384CA1162D87EEC89B632C582F2406099FD1234970
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant Unit_Fire with Unit_fire"
```

### Source code under test

```ges
module binaryfixture

record :Unit_Mount as {
  slot: :Number
}

on Unit_Fire {
  emit Done(value: :Unit_Mount(slot: 1))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 0
```

---

## Test: The message name Unit_Fir_ is a semantic validation error

A `_` in a message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: invalid-message-name-trailing-underscore
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-message-name-trailing-underscore
  resourceId: gesb-v1.invalid-message-name-trailing-underscore
  relativePath: GesbV1/invalid-message-name-trailing-underscore.gesb
  sha256: F037502185838C9C1957AE1BA2F2E312FDC6183CE2DECC370A9F65CB96D3FD08
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant Unit_Fire with Unit_Fir_"
```

### Source code under test

```ges
module binaryfixture

record :Unit_Mount as {
  slot: :Number
}

on Unit_Fire {
  emit Done(value: :Unit_Mount(slot: 1))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 0
```

---

## Test: The type name Unit__ount is a semantic validation error

A `_` in a type name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: invalid-type-name-doubled-underscore
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-type-name-doubled-underscore
  resourceId: gesb-v1.invalid-type-name-doubled-underscore
  relativePath: GesbV1/invalid-type-name-doubled-underscore.gesb
  sha256: D5485B2C61954D4AD4AA6E1432A5C99419B417879559C641E294E70C88A3D711
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant Unit_Mount with Unit__ount"
```

### Source code under test

```ges
module binaryfixture

record :Unit_Mount as {
  slot: :Number
}

on Unit_Fire {
  emit Done(value: :Unit_Mount(slot: 1))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 1
```

---

## Test: The type name Unit_1ount is a semantic validation error

A `_` in a type name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: invalid-type-name-digit-segment
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-type-name-digit-segment
  resourceId: gesb-v1.invalid-type-name-digit-segment
  relativePath: GesbV1/invalid-type-name-digit-segment.gesb
  sha256: A64D4F96371BB27AC95C87EC681DF560B603605AE9EB73DA092E02EF1666F21E
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant Unit_Mount with Unit_1ount"
```

### Source code under test

```ges
module binaryfixture

record :Unit_Mount as {
  slot: :Number
}

on Unit_Fire {
  emit Done(value: :Unit_Mount(slot: 1))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 1
```

---

## Test: A CreateVector immediate above 3 is a semantic validation error

`ImmediateX` is 0 for the positional form, 1 or 2 for labeled y or z, and 3 for labeled x.

### Case description

```yaml
gesBlock: case
id: invalid-create-vector-immediate
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-create-vector-immediate
  resourceId: gesb-v1.invalid-create-vector-immediate
  relativePath: GesbV1/invalid-create-vector-immediate.gesb
  sha256: 493FBC1612B6FBABE5BFC8F871F52FA312C4851ADADC0E49D1DCD2E3B72AD0A0
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "set ImmediateX of instruction 3 from 0 to 4"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  emit Done(value: :Vector(value, 2))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 3
```

---

## Test: ConstructData with a spatial type is a semantic validation error

Vectors and Points have their own opcodes, so `ConstructData` does not build them.

### Case description

```yaml
gesBlock: case
id: invalid-construct-data-spatial
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-construct-data-spatial
  resourceId: gesb-v1.invalid-construct-data-spatial
  relativePath: GesbV1/invalid-construct-data-spatial.gesb
  sha256: 4404BAF5FEE9BE9C022FD5783DAE77A37D33BA4FBF341825BDE7418D27FD0393
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant range with point"
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  emit Done(value: :Range(value, 2))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
  sectionType: 16
  entryIndex: 2
```

---

## Test: Canonical spatial program keeps every start form

This canonical fixture pins the `ImmediateX` values of positional and labeled spatial forms, and it must read, rewrite and run like a fresh compilation.

### Case description

```yaml
gesBlock: case
id: valid-spatial-start-forms
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-spatial-start-forms
  resourceId: gesb-v1.valid-spatial-start-forms
  relativePath: GesbV1/valid-spatial-start-forms.gesb
  sha256: E7D440C687B762465D0650E6C9BCAE3288FC2332DEF8D8DF42A42B7A03A29501
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  compareCompiledRuntime: true
```

### Source code under test

```ges
module binaryfixture

on Start(value) {
  emit Done(a: :Vector(value, 2), b: :Vector(x: value, y: 2), c: :Point(y: value), d: :Point(z: value))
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
  rewriteSha256: E7D440C687B762465D0650E6C9BCAE3288FC2332DEF8D8DF42A42B7A03A29501
  moduleName: binaryfixture
  requiredRegisterCount: 7
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
steps:
  execute:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "1" }
    local:
      - name: Done
        args:
          - name: a
            value: { type: ":Vector", x: "1", y: "2", z: "0" }
          - name: b
            value: { type: ":Vector", x: "1", y: "2", z: "0" }
          - name: c
            value: { type: ":Point", x: "0", y: "1", z: "0" }
          - name: d
            value: { type: ":Point", x: "0", y: "0", z: "1" }
```

---

## Test: An outbound binding cannot name a system endpoint

Only handler entries may name a system endpoint, so a Program cannot send one.

### Case description

```yaml
gesBlock: case
id: invalid-outbound-endpoint
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-outbound-endpoint
  resourceId: gesb-v1.invalid-outbound-endpoint
  relativePath: GesbV1/invalid-outbound-endpoint.gesb
  sha256: BF23115488D297B2C40096F51A7D1712477351F58E979A50A7DC3873DB04D8A1
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "compile with ProgramVersion 42 and replace the string constant Undeliverable with undeliverable"
```

### Source code under test

```ges
module binaryfixture

on Start {
  emit Undeliverable()
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 1
```


---

## Test: A message shape cannot name a system endpoint

Only handler entries may name a system endpoint, so a Program cannot build a Message with that name.

### Case description

```yaml
gesBlock: case
id: invalid-shape-endpoint
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-shape-endpoint
  resourceId: gesb-v1.invalid-shape-endpoint
  relativePath: GesbV1/invalid-shape-endpoint.gesb
  sha256: 7D9E516FD2D69A061D8238702046A04F7494354D58B183B6E50F3A4DBEAB46D5
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "compile with ProgramVersion 42 and replace the string constant Undeliverable with undeliverable"
```

### Source code under test

```ges
module binaryfixture

on Start {
  emit Done(value: :Message(Undeliverable()))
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

## Test: binding-argument-suffix

A handler binding argument named `amou_1` uses the `_number` suffix, which only local variables may carry, so Program validation rejects it instead of failing when a Host links the handler.

### Case description

```yaml
gesBlock: case
id: binding-argument-suffix
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-binding-argument-suffix
  resourceId: gesb-v1.binding-argument-suffix
  relativePath: GesbV1/binding-argument-suffix.gesb
  sha256: 10FE9DA98B5DA5B73AF0D98DDBAD83496A9F593E4B6AE5A7454C2384B7714407
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the handler binding argument name string `amount` with `amou_1` at file byte offset 64; retain all other bytes"
```

### Source code under test

```ges
module labelsuffix
on Damage(amount) {}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
```

---

## Test: message-name-handler-label

A message-name handler binding must record exactly the synthetic argument label `message`. A binding that records `payload` instead is rejected by Program validation instead of being dispatched with a mislabeled message parameter.

### Case description

```yaml
gesBlock: case
id: message-name-handler-label
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-message-name-handler-label
  resourceId: gesb-v1.message-name-handler-label
  relativePath: GesbV1/message-name-handler-label.gesb
  sha256: 0E8F56F29E06C3A2FE4E48717F19035F08E3B08B13FB7BC47C8FB8140BD651A4
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the message-name handler binding argument name string `message` with `payload` at file byte offset 64; retain all other bytes"
```

### Source code under test

```ges
module namehandler
on Damage as incoming {}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 0
```

---

## Test: duplicate-record-name

Two Record bindings named `Aaa` would let casts and `parse` pick different constructors, so Program validation rejects the second name.

### Case description

```yaml
gesBlock: case
id: duplicate-record-name
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-duplicate-record-name
  resourceId: gesb-v1.duplicate-record-name
  relativePath: GesbV1/duplicate-record-name.gesb
  sha256: 45E8E0A973BFC458DCD9490E3D345959CC151398DC740CC58CE4EE2EF5061FF7
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the second Record name string `Bbb` with `Aaa` at file byte offset 89; retain all other bytes"
```

### Source code under test

```ges
module recordnames
record :Aaa as { value: :Number }
record :Bbb as { value: :Number }
on Start(value) { emit Done(first: [value: value] as :Aaa, second: [value: value] as :Bbb) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
```

---

## Test: Canonical handler tag alternatives read, rewrite, and execute

A handler binding with Flags bit `0x01` stores its `|` group in the former reserved field as a list of tag count and tag indexes; the Program rewrites byte for byte and dispatches only messages that carry one tag of the group.

### Case description

```yaml
gesBlock: case
id: tag-alternatives
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-tag-alternatives
  resourceId: gesb-v1.tag-alternatives
  relativePath: GesbV1/tag-alternatives.gesb
  sha256: 18790ACA94301997A923753E56F8FDD4D02791AD0EA2C237D4699EB645E6CF77
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  compareCompiledRuntime: true
```

### Source code under test

```ges
module tagalternatives

on Start {
  emit Probe(value: 1) with #front, #ultrasonic
  emit Probe(value: 2) with #front
}

on Probe(value) matching #front, #lidar | #ultrasonic {
  emit Seen(value: value)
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
  rewriteSha256: 18790ACA94301997A923753E56F8FDD4D02791AD0EA2C237D4699EB645E6CF77
  moduleName: tagalternatives
  opaqueSectionCount: 0
steps:
  execute:
    input:
      args: []
    local:
      - name: Probe
        tags: [front, ultrasonic]
        args:
          - name: value
            value: { type: ":Number.int64", value: "1" }
      - name: Probe
        tags: [front]
        args:
          - name: value
            value: { type: ":Number.int64", value: "2" }
      - name: Seen
        args:
          - name: value
            value: { type: ":Number.int64", value: "1" }
```

---

## Test: Unknown binding flag bit is a read error

Only binding flag bits `0x01` and `0x02` are defined; this fixture also sets bit `0x04` on the handler binding.

### Case description

```yaml
gesBlock: case
id: tag-alternatives-unknown-flag
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-tag-alternatives-unknown-flag
  resourceId: gesb-v1.tag-alternatives-unknown-flag
  relativePath: GesbV1/tag-alternatives-unknown-flag.gesb
  sha256: 4409D4454ACAB65F13B320A073AEF11765EDD68DED762D6BB596B3B14C845EF8
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "set handler binding Flags to 0x05 at file byte offset 219; retain all other bytes"
```

### Source code under test

```ges
module tagalternatives

on Start {
  emit Probe(value: 1) with #front, #ultrasonic
  emit Probe(value: 2) with #front
}

on Probe(value) matching #front, #lidar | #ultrasonic {
  emit Seen(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: InvalidSectionFlags
```

---

## Test: Tag alternatives field without its flag is a read error

Without Flags bits `0x01` and `0x02` the HandlerList field must be zero; this fixture clears the flag and keeps the list index 3.

### Case description

```yaml
gesBlock: case
id: tag-alternatives-reserved
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-tag-alternatives-reserved
  resourceId: gesb-v1.tag-alternatives-reserved
  relativePath: GesbV1/tag-alternatives-reserved.gesb
  sha256: BE079E99025B38F9F93F308664BB64FDC979C5608B37940D099665F3D0EEF776
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "set handler binding Flags to 0x00 at file byte offset 219; retain all other bytes"
```

### Source code under test

```ges
module tagalternatives

on Start {
  emit Probe(value: 1) with #front, #ultrasonic
  emit Probe(value: 2) with #front
}

on Probe(value) matching #front, #lidar | #ultrasonic {
  emit Seen(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: readError
  errorCode: InvalidSectionReserved
```

---

## Test: Tag alternative group running past its list is invalid

The group count 3 claims more tag indexes than the two the list still holds.

### Case description

```yaml
gesBlock: case
id: tag-alternatives-count
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-tag-alternatives-count
  resourceId: gesb-v1.tag-alternatives-count
  relativePath: GesbV1/tag-alternatives-count.gesb
  sha256: 6560C92E7A7FBE9C05ED63548C553450E8867B6ADF6CFDE25C34C74AA9927C48
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "set the first element of UInt16IndexList 3 from 2 to 3 at file byte offset 182; retain all other bytes"
```

### Source code under test

```ges
module tagalternatives

on Start {
  emit Probe(value: 1) with #front, #ultrasonic
  emit Probe(value: 2) with #front
}

on Probe(value) matching #front, #lidar | #ultrasonic {
  emit Seen(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
```

---

## Test: Tag alternative group with one distinct tag is a validation error

A group must hold at least two distinct tags; this fixture repeats the first tag instead of the second.

### Case description

```yaml
gesBlock: case
id: tag-alternatives-duplicate
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-tag-alternatives-duplicate
  resourceId: gesb-v1.tag-alternatives-duplicate
  relativePath: GesbV1/tag-alternatives-duplicate.gesb
  sha256: 60092BAAD3DB42BEB7EAF61E0D750771D1499D27AB88F1CAD2F20100A0BDA174
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the second tag index of UInt16IndexList 3 with 2 at file byte offset 186; retain all other bytes"
```

### Source code under test

```ges
module tagalternatives

on Start {
  emit Probe(value: 1) with #front, #ultrasonic
  emit Probe(value: 2) with #front
}

on Probe(value) matching #front, #lidar | #ultrasonic {
  emit Seen(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
```

---

## Test: Canonical handle type imports read and rewrite

> **Since: 0.7.0**

Each handle type the Program names is a `HandleType` binding (`0x22`) with the sentinel ID, its four-word hash and, for a type whose state is read, the first read as its entry address; the Program rewrites byte for byte.

### Case description

```yaml
gesBlock: case
id: handle-types
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-handle-types
  resourceId: gesb-v1.handle-types
  relativePath: GesbV1/handle-types.gesb
  sha256: B4104BC02A6101671E358922CC255654A7DF64866B7263104BF54A2FDAB28B89
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module handles
on Seen(file as @RepoFile, other) {
  emit Out(root: file.@root, label: file.label, drone: other is @Drone~)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: B4104BC02A6101671E358922CC255654A7DF64866B7263104BF54A2FDAB28B89
  moduleName: handles
  opaqueSectionCount: 0
```

---

## Test: Two handle type imports of one name are a validation error

> **Since: 0.7.0**

Handle type names are unique among `HandleType` bindings, because instructions name the types by text.

### Case description

```yaml
gesBlock: case
id: handle-type-duplicate-name
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-handle-type-duplicate-name
  resourceId: gesb-v1.handle-type-duplicate-name
  relativePath: GesbV1/handle-type-duplicate-name.gesb
  sha256: E0985AB5F8D76748555DD9DE5D5CCC5AE815672B547C15EE6C0A5F3FDD94A7FC
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the name string index of the fifth binding (`Repository`, 9) with the index of `Drone` (7) at file byte offset 387; retain all other bytes"
```

### Source code under test

```ges
module handles
on Seen(file as @RepoFile, other) {
  emit Out(root: file.@root, label: file.label, drone: other is @Drone~)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 4
```

---

## Test: Canonical resolved arguments read and rewrite

> **Since: 0.7.0**

Binding Flags bit `0x02` marks the parameters a handler marks `resolved`: its HandlerList names one list holding their count and ascending positions, here `[2, 0, 2]`; the Program rewrites byte for byte.

### Case description

```yaml
gesBlock: case
id: resolved-arguments
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-resolved-arguments
  resourceId: gesb-v1.resolved-arguments
  relativePath: GesbV1/resolved-arguments.gesb
  sha256: B1B550EDE4D8EF4EAA1E571F2397398566C06FEB2F732942850727BB6A9848A9
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module resolved
on Seen(drone as @Drone resolved, count, other as @Drone resolved) {
  emit Out(id: drone.@id, altitude: other.altitude)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: B1B550EDE4D8EF4EAA1E571F2397398566C06FEB2F732942850727BB6A9848A9
  moduleName: resolved
  opaqueSectionCount: 0
```

---

## Test: Resolved argument positions out of order are invalid

> **Since: 0.7.0**

Resolved argument positions ascend strictly; this fixture lists them as 2, 0.

### Case description

```yaml
gesBlock: case
id: resolved-arguments-order
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-resolved-arguments-order
  resourceId: gesb-v1.resolved-arguments-order
  relativePath: GesbV1/resolved-arguments-order.gesb
  sha256: 2C28CE61E78139FBAD4F7F9342E8035E42EFF9AEF20511B6CD0E6BFDFD2FAA44
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "swap the two positions of UInt16IndexList 2 to 2, 0 at file byte offsets 194 and 196; retain all other bytes"
```

### Source code under test

```ges
module resolved
on Seen(drone as @Drone resolved, count, other as @Drone resolved) {
  emit Out(id: drone.@id, altitude: other.altitude)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
```

---

## Test: A resolved argument position past the arguments is invalid

> **Since: 0.7.0**

Each resolved position is less than the handler's argument count; this fixture names position 3 of three arguments.

### Case description

```yaml
gesBlock: case
id: resolved-arguments-position
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-resolved-arguments-position
  resourceId: gesb-v1.resolved-arguments-position
  relativePath: GesbV1/resolved-arguments-position.gesb
  sha256: 3CCAC85F3EA8DC18605D7A95E4EE8DB05D235C1EC061656CEE44AFB99D176B4D
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "set the last element of UInt16IndexList 2 from 2 to 3 at file byte offset 196; retain all other bytes"
```

### Source code under test

```ges
module resolved
on Seen(drone as @Drone resolved, count, other as @Drone resolved) {
  emit Out(id: drone.@id, altitude: other.altitude)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
```

---

## Test: A resolved argument count running past its list is invalid

> **Since: 0.7.0**

The count 3 claims more positions than the two the list still holds.

### Case description

```yaml
gesBlock: case
id: resolved-arguments-count
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-resolved-arguments-count
  resourceId: gesb-v1.resolved-arguments-count
  relativePath: GesbV1/resolved-arguments-count.gesb
  sha256: 1DC1B9DD2ED76D104BF6922395310CF4B3F37501ACB4F43A4BA9F70AD2E12548
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "set the first element of UInt16IndexList 2 from 2 to 3 at file byte offset 192; retain all other bytes"
```

### Source code under test

```ges
module resolved
on Seen(drone as @Drone resolved, count, other as @Drone resolved) {
  emit Out(id: drone.@id, altitude: other.altitude)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
```

---

## Test: Resolved arguments on a binding other than a message handler are invalid

> **Since: 0.7.0**

Only `MessageHandler` bindings may carry resolved arguments; this fixture gives the outbound `Out` binding the flag and the list.

### Case description

```yaml
gesBlock: case
id: resolved-arguments-kind
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-resolved-arguments-kind
  resourceId: gesb-v1.resolved-arguments-kind
  relativePath: GesbV1/resolved-arguments-kind.gesb
  sha256: A2C228630224A0F398F220273D88C6F32BE5D8C76D07D7635422D06750542E0F
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "set the Flags of the second binding to 0x02 at file byte offset 263 and its HandlerList to 2 at file byte offset 280; retain all other bytes"
```

### Source code under test

```ges
module resolved
on Seen(drone as @Drone resolved, count, other as @Drone resolved) {
  emit Out(id: drone.@id, altitude: other.altitude)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
```

---

## Test: A unit in the Modifiers of `Add` is invalid

> **Since: 0.7.0**

Only the unit opcodes define a unit field; `Add` defines only Numeric (`0x40`). Every bit an opcode does not define in its Modifiers must be zero.

### Case description

```yaml
gesBlock: case
id: modifiers-add-unit
binaryFixture:
  id: gesb-v1-modifiers-add-unit
  resourceId: gesb-v1.modifiers-add-unit
  relativePath: GesbV1/modifiers-add-unit.gesb
  sha256: BED40AAC24BBE1AD6CAABA395C9903AF9F7E803F281E598A6A802A6857A87900
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Replace the Modifiers of instruction 2 (Add) of valid-runtime.gesb with 2 (meter); all remaining bytes are unchanged."
```

### Source code under test

```ges
module binaryfixture
on Start(value) { emit Done(value: value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A flag in the Modifiers of `LoadInteger` is invalid

> **Since: 0.7.0**

`LoadInteger` defines only its unit field (bits 0..5); bit `0x40` is undefined for it. Every bit an opcode does not define in its Modifiers must be zero.

### Case description

```yaml
gesBlock: case
id: modifiers-load-integer-flag
binaryFixture:
  id: gesb-v1-modifiers-load-integer-flag
  resourceId: gesb-v1.modifiers-load-integer-flag
  relativePath: GesbV1/modifiers-load-integer-flag.gesb
  sha256: E81FD0DF68802E790B6DBF2909CD77165FD6F87DBB80B0CD97871AAEE1E2D62D
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Replace the Modifiers of instruction 1 (LoadInteger) of valid-runtime.gesb with 0x40; all remaining bytes are unchanged."
```

### Source code under test

```ges
module binaryfixture
on Start(value) { emit Done(value: value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A bit above the unit field of `LoadInteger` is invalid

> **Since: 0.7.0**

`LoadInteger` defines only its unit field (bits 0..5); a defined unit with bit `0x80` is still invalid. Every bit an opcode does not define in its Modifiers must be zero.

### Case description

```yaml
gesBlock: case
id: modifiers-load-integer-high-bit
binaryFixture:
  id: gesb-v1-modifiers-load-integer-high-bit
  resourceId: gesb-v1.modifiers-load-integer-high-bit
  relativePath: GesbV1/modifiers-load-integer-high-bit.gesb
  sha256: 52EBFC7278E12F2793F68B7C3676D4D47410B6F2BC5EA574D35F58E237C7356E
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Replace the Modifiers of instruction 1 (LoadInteger) of valid-runtime.gesb with 0x82; all remaining bytes are unchanged."
```

### Source code under test

```ges
module binaryfixture
on Start(value) { emit Done(value: value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: The largest reserved UnitId in the unit field of `LoadInteger` is invalid

> **Since: 0.7.0**

The unit field of `LoadInteger` spans bits 0..5 and holds UnitIds 0 to 63, of which only the defined ids 0 to 50 are valid; `0x3F` is the reserved UnitId 63.

### Case description

```yaml
gesBlock: case
id: modifiers-load-integer-reserved-unit
binaryFixture:
  id: gesb-v1-modifiers-load-integer-reserved-unit
  resourceId: gesb-v1.modifiers-load-integer-reserved-unit
  relativePath: GesbV1/modifiers-load-integer-reserved-unit.gesb
  sha256: 571B318624B7904F5B6A882B7B05FC3E664FB46DBADCF3C6C78F3D36ABCB944E
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Replace the Modifiers of instruction 1 (LoadInteger) of valid-runtime.gesb with 0x3F (UnitId 63); all remaining bytes are unchanged."
```

### Source code under test

```ges
module binaryfixture
on Start(value) { emit Done(value: value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: The first reserved UnitId 51 in the unit field of `LoadInteger` is invalid

> **Since: 0.7.0**

UnitId 51 follows the last defined UnitId 50 and fits the unit field of `LoadInteger`, but it is reserved, so it is invalid like every other undefined UnitId.

### Case description

```yaml
gesBlock: case
id: modifiers-load-integer-unit-51
binaryFixture:
  id: gesb-v1-modifiers-load-integer-unit-51
  resourceId: gesb-v1.modifiers-load-integer-unit-51
  relativePath: GesbV1/modifiers-load-integer-unit-51.gesb
  sha256: 86FBD0B7813A84907DBD68A378B3BD8C0B6AEE4C99E6A6F6332262D4B8EC920F
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Replace the Modifiers of instruction 1 (LoadInteger) of valid-runtime.gesb with 0x33 (UnitId 51); all remaining bytes are unchanged."
```

### Source code under test

```ges
module binaryfixture
on Start(value) { emit Done(value: value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A flag in the Modifiers of `EmitMessage` is invalid

> **Since: 0.7.0**

`EmitMessage` defines no Modifiers field, so its byte is zero; bit `0x20` is no predicate flag for it. Every bit an opcode does not define in its Modifiers must be zero.

### Case description

```yaml
gesBlock: case
id: modifiers-emit-flag
binaryFixture:
  id: gesb-v1-modifiers-emit-flag
  resourceId: gesb-v1.modifiers-emit-flag
  relativePath: GesbV1/modifiers-emit-flag.gesb
  sha256: EB1C42827784EB6F3F787CD9E76E414A123C09F9E23EACA5F9A9DB4A7D70AB3B
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Replace the Modifiers of instruction 3 (EmitMessage) of valid-runtime.gesb with 0x20; all remaining bytes are unchanged."
```

### Source code under test

```ges
module binaryfixture
on Start(value) { emit Done(value: value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A unit in the Modifiers of `ReturnVoid` is invalid

> **Since: 0.7.0**

`ReturnVoid` defines no Modifiers field, so its byte is zero. Every bit an opcode does not define in its Modifiers must be zero.

### Case description

```yaml
gesBlock: case
id: modifiers-return-unit
binaryFixture:
  id: gesb-v1-modifiers-return-unit
  resourceId: gesb-v1.modifiers-return-unit
  relativePath: GesbV1/modifiers-return-unit.gesb
  sha256: BEF349DFFD7496DCB70FABEE82D6C91EF6471800F9A2FFD2DB3CB78C573ACA25
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: false
  derivation: "Replace the Modifiers of instruction 4 (ReturnVoid) of valid-runtime.gesb with 1 (degree); all remaining bytes are unchanged."
```

### Source code under test

```ges
module binaryfixture
on Start(value) { emit Done(value: value) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A unit in the Modifiers of `Call` is invalid

> **Since: 0.7.0**

`Call` defines only NormalizeResultAsPredicate (`0x20`); a unit is undefined for it. Every bit an opcode does not define in its Modifiers must be zero.

### Case description

```yaml
gesBlock: case
id: modifiers-call-unit
binaryFixture:
  id: gesb-v1-modifiers-call-unit
  resourceId: gesb-v1.modifiers-call-unit
  relativePath: GesbV1/modifiers-call-unit.gesb
  sha256: 255522A87F3C1FD4E92B70FCB613B9780A86A8587F315ADFC50E35812EE9FFE6
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  compareCompiledRuntime: false
  derivation: "Replace the Modifiers of instruction 2 (Call) of gesa-float-staging.gesb with 2 (meter); all remaining bytes are unchanged."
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
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: Canonical nested verb paths read and rewrite

> **Since: 0.7.0**

`TransactionPath` names its place by a path text with `[]` for each index and lists the registers of the indexes; the Program rewrites byte for byte.

### Case description

```yaml
gesBlock: case
id: transaction-path
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path
  resourceId: gesb-v1.transaction-path
  relativePath: GesbV1/transaction-path.gesb
  sha256: 9ABC334C5AE45FD8EE090D8AF889467A6F260AD2AF0139A0C19B2474FB347FD9
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 9ABC334C5AE45FD8EE090D8AF889467A6F260AD2AF0139A0C19B2474FB347FD9
  moduleName: paths
  opaqueSectionCount: 0
```

---

## Test: A path that does not name the indexes of its registers is invalid

> **Since: 0.7.0**

The path has one `[]` for each index register; this one names a whole field, while the instruction lists two registers.

### Case description

```yaml
gesBlock: case
id: transaction-path-one-name
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-one-name
  resourceId: gesb-v1.transaction-path-one-name
  relativePath: GesbV1/transaction-path-one-name.gesb
  sha256: 13A95D417888BED7B58D9152B65DA546D1B26EF6D14A3CF52A2982927F7D7A81
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the path (word C) of the first TransactionPath with the index of `Flow` (3) at file byte offset 376; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: The default records of a path need two names

> **Since: Unreleased**

One name is a whole field, which holds no record whose defaults a store would learn.

### Case description

```yaml
gesBlock: case
id: transaction-path-defaults-one-name
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-defaults-one-name
  resourceId: gesb-v1.transaction-path-defaults-one-name
  relativePath: GesbV1/transaction-path-defaults-one-name.gesb
  sha256: 21AFEF05FEF47E098CDB0385576DD5AF555F947C3018A04AD9487DE5AFEFB483
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the path (word C) of the first TransactionPath, a Defaults verb, with the index of `item` (2) at file byte offset 406; retain all other bytes"
```

### Source code under test

```ges
module defaults
record :Item as { label: :Text default 'a' }
record :Box as { item: :Item default :Item() }
handle @Box of :Box with id :Number integer between 0 and 9
on Go(at) {
  transaction { set @Box(at).item.label to 'x' }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A path outside the text table is invalid

> **Since: 0.7.0**

The path is an index into the StringTable.

### Case description

```yaml
gesBlock: case
id: transaction-path-missing-text
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-missing-text
  resourceId: gesb-v1.transaction-path-missing-text
  relativePath: GesbV1/transaction-path-missing-text.gesb
  sha256: 25581F3A019577434FA9D039DC3D862FEA39D797CA724A4DAAE07F015BAEB230
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the path (word C) of the first TransactionPath with 200 at file byte offset 376; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidStringIndex
```

---

## Test: A path with another number of index registers is invalid

> **Since: 0.7.0**

`steps[].card.tags[]` has two indexes, so the empty register list does not fit.

### Case description

```yaml
gesBlock: case
id: transaction-path-index-count
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-index-count
  resourceId: gesb-v1.transaction-path-index-count
  relativePath: GesbV1/transaction-path-index-count.gesb
  sha256: 89E9CA26C0E9EF3B00AE88A764DAEE815D9194DD38697272BCD2145B05B42666
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the index registers (word B) of the first TransactionPath with the index of the empty list (1) at file byte offset 374; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: Index registers outside the list table are invalid

> **Since: 0.7.0**

The registers of the indexes are one list of the Program.

### Case description

```yaml
gesBlock: case
id: transaction-path-missing-list
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-missing-list
  resourceId: gesb-v1.transaction-path-missing-list
  relativePath: GesbV1/transaction-path-missing-list.gesb
  sha256: FA235C869FDC5E4FCF37EA5F95450ECA601111EB4C905C5D519CE1C0C4742344
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the index registers (word B) of the first TransactionPath with 200 at file byte offset 374; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidListIndex
```

---

## Test: A path with an unknown verb is invalid

> **Since: 0.7.0**

The verbs are numbered 0 to 9; the removal of entries has no path.

### Case description

```yaml
gesBlock: case
id: transaction-path-unknown-verb
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-unknown-verb
  resourceId: gesb-v1.transaction-path-unknown-verb
  relativePath: GesbV1/transaction-path-unknown-verb.gesb
  sha256: FB80AE38D17642DE061B802C1B320C7FAF77AA1B0396DB49AFF1BC15309CFDAC
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the verb (word D) of the first TransactionPath with 10 at file byte offset 378; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: An `append` to an element of a List is invalid

> **Since: 0.7.0**

`append` and `remove first` need a List at the end of the path, and no List holds Lists.

### Case description

```yaml
gesBlock: case
id: transaction-path-append-element
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-append-element
  resourceId: gesb-v1.transaction-path-append-element
  relativePath: GesbV1/transaction-path-append-element.gesb
  sha256: 6D99F8975A979ABD041A5D0F45F2555FBF7504199AA9818AFA27B56A59BB3460
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the verb (word D) of the first TransactionPath with 6 (Append) at file byte offset 378; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A `remove first` with a value is invalid

> **Since: 0.7.0**

The value register is zero for `remove first`.

### Case description

```yaml
gesBlock: case
id: transaction-path-remove-first-value
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-remove-first-value
  resourceId: gesb-v1.transaction-path-remove-first-value
  relativePath: GesbV1/transaction-path-remove-first-value.gesb
  sha256: 5069D6E31C29107DFC6450F823199EAC7EC8817B4781AC298ED430C13EB13F46
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the value (word A) of the second TransactionPath with 1 at file byte offset 388; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A path value outside the registers is invalid

> **Since: 0.7.0**

The value is a register of the routine.

### Case description

```yaml
gesBlock: case
id: transaction-path-value-register
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-value-register
  resourceId: gesb-v1.transaction-path-value-register
  relativePath: GesbV1/transaction-path-value-register.gesb
  sha256: BC92809FC193BF6B4E72135E36B3337AE685B0155D7CF7EB4AD37B91A3416013
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the value (word A) of the first TransactionPath with 200 at file byte offset 372; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A path with Modifiers is invalid

> **Since: 0.7.0**

Every bit an opcode does not define in its Modifiers must be zero.

### Case description

```yaml
gesBlock: case
id: transaction-path-modifiers
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-modifiers
  resourceId: gesb-v1.transaction-path-modifiers
  relativePath: GesbV1/transaction-path-modifiers.gesb
  sha256: 18F89D2891478CD97B9F27A876CFC24B554CBD3D941DF8AA52B3A4D5BEF8163A
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the Modifiers of the first TransactionPath with 1 at file byte offset 367; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: The path text `steps[1].car.tags[]` is invalid

> **Since: 0.7.0**

A path text holds no index numbers; `[]` stands for each index.

### Case description

```yaml
gesBlock: case
id: transaction-path-literal-index
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-literal-index
  resourceId: gesb-v1.transaction-path-literal-index
  relativePath: GesbV1/transaction-path-literal-index.gesb
  sha256: 245F429412C6E90F929AB286C9459746D5D87160BAC2D9FD445EA6F5F342B6D1
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the text `steps[].card.tags[]` with `steps[1].car.tags[]` at file byte offset 106; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: The path text `steps[]..ard.tags[]` is invalid

> **Since: 0.7.0**

Every name of a path is a field name.

### Case description

```yaml
gesBlock: case
id: transaction-path-empty-name
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-empty-name
  resourceId: gesb-v1.transaction-path-empty-name
  relativePath: GesbV1/transaction-path-empty-name.gesb
  sha256: 92CDCB89C4A3BBB3E01C54C3391DDC26E226718A8D43831025D29CE3281BDDDD
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the text `steps[].card.tags[]` with `steps[]..ard.tags[]` at file byte offset 106; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: The path text `steps[].card.tag[].` is invalid

> **Since: 0.7.0**

A path ends with a name or an index.

### Case description

```yaml
gesBlock: case
id: transaction-path-trailing-dot
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-trailing-dot
  resourceId: gesb-v1.transaction-path-trailing-dot
  relativePath: GesbV1/transaction-path-trailing-dot.gesb
  sha256: 312F249F54CA3446B9170F1A5F498A1DB723F1219C7688754AA6E4FE7C6457F5
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the text `steps[].card.tags[]` with `steps[].card.tag[].` at file byte offset 106; retain all other bytes"
```

### Source code under test

```ges
module paths
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at].card.tags[2] to 'x'
    remove first from flow.card.tags
    set flow.card.bio to 'y'
  }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: Canonical nested verb paths of an internal store read and rewrite

> **Since: 0.7.0**

`Defaults` and `SetDefaults` teach the store the records of the path, and a checked cast lists the uncast value behind the indexes; the Program rewrites byte for byte.

### Case description

```yaml
gesBlock: case
id: transaction-path-internal
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-internal
  resourceId: gesb-v1.transaction-path-internal
  relativePath: GesbV1/transaction-path-internal.gesb
  sha256: 132164679D50F257FC2CAA883F16FE7E796919134AB410248CD2A4649B7364EF
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module paths
record :Pos as { x: :Number default 0 }
record :Unit as { trail: :List(:Pos) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 9
on Go(at) {
  transaction { set @Unit(1).trail[at].x to 3 }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 132164679D50F257FC2CAA883F16FE7E796919134AB410248CD2A4649B7364EF
  moduleName: paths
  opaqueSectionCount: 0
```

---

## Test: Defaults at a path takes no register list

> **Since: 0.7.0**

`Defaults` reads only the store, the path and its label.

### Case description

```yaml
gesBlock: case
id: transaction-path-defaults-list
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-defaults-list
  resourceId: gesb-v1.transaction-path-defaults-list
  relativePath: GesbV1/transaction-path-defaults-list.gesb
  sha256: 0921263BF96D4BABAB4BF56372532DAE80B59836177D293B82B65B0EAFF24100
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the register list (word B) of the Defaults TransactionPath with 5 at file byte offset 395; retain all other bytes"
```

### Source code under test

```ges
module paths
record :Pos as { x: :Number default 0 }
record :Unit as { trail: :List(:Pos) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 9
on Go(at) {
  transaction { set @Unit(1).trail[at].x to 3 }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: SetDefaults at a path needs a record for each record of the path

> **Since: 0.7.0**

`trail[].x` goes through one record, so its list holds one register.

### Case description

```yaml
gesBlock: case
id: transaction-path-set-defaults-count
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-set-defaults-count
  resourceId: gesb-v1.transaction-path-set-defaults-count
  relativePath: GesbV1/transaction-path-set-defaults-count.gesb
  sha256: 0FF8388BA10F0568096F81DD3DA1A5DDBDA9D45A6C9440AC4E7C5E36848EF60D
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the register list (word B) of the SetDefaults TransactionPath with the list of two registers (6) at file byte offset 507; retain all other bytes"
```

### Source code under test

```ges
module paths
record :Pos as { x: :Number default 0 }
record :Unit as { trail: :List(:Pos) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 9
on Go(at) {
  transaction { set @Unit(1).trail[at].x to 3 }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: SetDefaults at a path names no entry

> **Since: 0.7.0**

`YRegister` is zero.

### Case description

```yaml
gesBlock: case
id: transaction-path-set-defaults-handle
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-set-defaults-handle
  resourceId: gesb-v1.transaction-path-set-defaults-handle
  relativePath: GesbV1/transaction-path-set-defaults-handle.gesb
  sha256: 0805150FB81FB7541D075CF5DAFE336ABDAEEDF01AEA745999C039422517D252
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace YRegister of the SetDefaults TransactionPath with 1 at file byte offset 503; retain all other bytes"
```

### Source code under test

```ges
module paths
record :Pos as { x: :Number default 0 }
record :Unit as { trail: :List(:Pos) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 9
on Go(at) {
  transaction { set @Unit(1).trail[at].x to 3 }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A path without a checked cast lists its indexes alone

> **Since: 0.7.0**

The register of the uncast value needs the flag CheckedCast.

### Case description

```yaml
gesBlock: case
id: transaction-path-checked-cast-missing
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-checked-cast-missing
  resourceId: gesb-v1.transaction-path-checked-cast-missing
  relativePath: GesbV1/transaction-path-checked-cast-missing.gesb
  sha256: 540BB9C1F9E9007A0C57116C7C3A85A8CCB5DB3A8ADD6D3A3E66CDAA9DEEB76E
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the Modifiers of the Set TransactionPath with 0 at file byte offset 578; retain all other bytes"
```

### Source code under test

```ges
module paths
record :Pos as { x: :Number default 0 }
record :Unit as { trail: :List(:Pos) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 9
on Go(at) {
  transaction { set @Unit(1).trail[at].x to 3 }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: Only Set at a path has a checked cast

> **Since: 0.7.0**

Arithmetic checks the kinds of its numbers itself.

### Case description

```yaml
gesBlock: case
id: transaction-path-checked-cast-add
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-transaction-path-checked-cast-add
  resourceId: gesb-v1.transaction-path-checked-cast-add
  relativePath: GesbV1/transaction-path-checked-cast-add.gesb
  sha256: F8CFF819105354D3D5B38F16C2545B381B5F5508BE452FC63D7F074621077693
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the verb (word D) of the Set TransactionPath with Add (1) at file byte offset 591; retain all other bytes"
```

### Source code under test

```ges
module paths
record :Pos as { x: :Number default 0 }
record :Unit as { trail: :List(:Pos) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 9
on Go(at) {
  transaction { set @Unit(1).trail[at].x to 3 }
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: valid-nested-extension

An extension import name has two or more segments. The last dot separates the function, here `echo` in the namespace `test.nested`.

### Case description

```yaml
gesBlock: case
id: valid-nested-extension
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-valid-nested-extension
  resourceId: gesb-v1.valid-nested-extension
  relativePath: GesbV1/valid-nested-extension.gesb
  sha256: 1E1082D57746BD493F3EE6BDA57473AB7DF735120CDFE928EC51CF4C0768F725
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "Canonical compilation of a call in a nested extension namespace."
  compareCompiledRuntime: true
```

### Source code under test

```ges
module nestedextension
on Start(value) {
  emit Done(value: :test.nested.echo(value))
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
  rewriteSha256: 1E1082D57746BD493F3EE6BDA57473AB7DF735120CDFE928EC51CF4C0768F725
  moduleName: nestedextension
steps:
  execute:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "2" }
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Number.int64", value: "2" }
```

---

## Test: The extension import name test..ested.echo is a semantic validation error

A segment of an extension import name is never empty.

### Case description

```yaml
gesBlock: case
id: invalid-extension-name-doubled-dot
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-extension-name-doubled-dot
  resourceId: gesb-v1.invalid-extension-name-doubled-dot
  relativePath: GesbV1/invalid-extension-name-doubled-dot.gesb
  sha256: FCF104B00C2F4855248B38FFD88CB605C158B348B263A059BE0A0539D9F0AEFC
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant test.nested.echo with test..ested.echo"
```

### Source code under test

```ges
module nestedextension
on Start(value) {
  emit Done(value: :test.nested.echo(value))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 2
```

---

## Test: The extension import name .est.nested.echo is a semantic validation error

An extension import name starts with a segment.

### Case description

```yaml
gesBlock: case
id: invalid-extension-name-leading-dot
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-extension-name-leading-dot
  resourceId: gesb-v1.invalid-extension-name-leading-dot
  relativePath: GesbV1/invalid-extension-name-leading-dot.gesb
  sha256: C051A8C6097747E0D048F1FBAA2ADA1570D4769B81F4678BFD57F87C8D4BF935
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant test.nested.echo with .est.nested.echo"
```

### Source code under test

```ges
module nestedextension
on Start(value) {
  emit Done(value: :test.nested.echo(value))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 2
```

---

## Test: The extension import name test.nested.ech. is a semantic validation error

The function behind the last dot of an extension import name is never empty.

### Case description

```yaml
gesBlock: case
id: invalid-extension-name-trailing-dot
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-extension-name-trailing-dot
  resourceId: gesb-v1.invalid-extension-name-trailing-dot
  relativePath: GesbV1/invalid-extension-name-trailing-dot.gesb
  sha256: 3BC04E73F7BC4CDB1BE4E2489158468FE37A51725BD6BA5E75E832CE6C6B64D6
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant test.nested.echo with test.nested.ech."
```

### Source code under test

```ges
module nestedextension
on Start(value) {
  emit Done(value: :test.nested.echo(value))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 2
```

---

## Test: The extension import name testxnestedxecho is a semantic validation error

An extension import name has a namespace, so one segment is not enough.

### Case description

```yaml
gesBlock: case
id: invalid-extension-name-one-segment
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-extension-name-one-segment
  resourceId: gesb-v1.invalid-extension-name-one-segment
  relativePath: GesbV1/invalid-extension-name-one-segment.gesb
  sha256: E5FD93068E27ED485A0AB06AB48255E0A4C5DB7C52104392DA78E7167A55A356
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant test.nested.echo with testxnestedxecho"
```

### Source code under test

```ges
module nestedextension
on Start(value) {
  emit Done(value: :test.nested.echo(value))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 2
```

---

## Test: The extension import name test.Nested.echo is a semantic validation error

Every segment of an extension import name starts with a lowercase letter.

### Case description

```yaml
gesBlock: case
id: invalid-extension-name-uppercase-segment
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-extension-name-uppercase-segment
  resourceId: gesb-v1.invalid-extension-name-uppercase-segment
  relativePath: GesbV1/invalid-extension-name-uppercase-segment.gesb
  sha256: 8D6EF6FE372BFC75CA2258770040F16F47092005107ACF7B12C64000B878B13F
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the string constant test.nested.echo with test.Nested.echo"
```

### Source code under test

```ges
module nestedextension
on Start(value) {
  emit Done(value: :test.nested.echo(value))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
  entryIndex: 2
```

---

## Test: A change request handler cannot send

A handler of change requests only decides, so a Program in which one sends, writes stores or draws random values is invalid, whatever produced it.

### Case description

```yaml
gesBlock: case
id: invalid-change-request-effect
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-change-request-effect
  resourceId: gesb-v1.invalid-change-request-effect
  relativePath: GesbV1/invalid-change-request-effect.gesb
  sha256: 1DCCC5DA425A005DD2813BBB0BA11C54545B8849528261806730E04E4D3DD87C
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "compile with ProgramVersion 42 and a handle type @Target, and replace the LoadInteger of the changeRequest handler with the EmitMessage of Start (instruction 1)"
```

### Source code under test

```ges
module binaryfixture

on Start {
  emit Done(value: 1)
}

on changeRequest(request) for @Target {
  let a be 1
  accept
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
```

---

## Test: A function cannot send

A Program whose functions, predicates or records send, change timers or subscriptions or write stores is invalid, whatever produced it.

### Case description

```yaml
gesBlock: case
id: invalid-function-effect
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-function-effect
  resourceId: gesb-v1.invalid-function-effect
  relativePath: GesbV1/invalid-function-effect.gesb
  sha256: 864683BDB469B431E4153E6A87AD32A8C68512B523E5484E5692245511416DA4
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "compile with ProgramVersion 42 and replace the LoadInteger of act with the EmitMessage of Start (instruction 5)"
```

### Source code under test

```ges
module binaryfixture

on Start {
  emit Done(value: act())
}

function act() be 1
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
```

---

## Test: A predicate cannot send

A Program whose functions, predicates or records send, change timers or subscriptions or write stores is invalid, whatever produced it.

### Case description

```yaml
gesBlock: case
id: invalid-predicate-effect
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-predicate-effect
  resourceId: gesb-v1.invalid-predicate-effect
  relativePath: GesbV1/invalid-predicate-effect.gesb
  sha256: 0D656A5BF0ECC325A73F49D8442424A9A77A30620B048FDF1892B0E8F4E2D2A8
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "compile with ProgramVersion 42 and replace the LoadTrue of act with the EmitMessage of Start (instruction 5)"
```

### Source code under test

```ges
module binaryfixture

on Start {
  emit Done(value: act())
}

predicate act() be true
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
```

---

## Test: A record cannot send

A Program whose functions, predicates or records send, change timers or subscriptions or write stores is invalid, whatever produced it.

### Case description

```yaml
gesBlock: case
id: invalid-record-effect
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-record-effect
  resourceId: gesb-v1.invalid-record-effect
  relativePath: GesbV1/invalid-record-effect.gesb
  sha256: 3BF75A5E244955816531BD98E3761AC58852F0C15DB56781EAC34D6B8D77915D
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "compile with ProgramVersion 42 and replace the LoadInteger of the constructor of Probe with the EmitMessage of Start (instruction 5)"
```

### Source code under test

```ges
module binaryfixture

record :Probe as { level: :Number computed by 1 }

on Start {
  emit Done(value: :Probe())
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
```

---

## Test: A function cannot reach a send

A Program whose functions, predicates or records send, change timers or subscriptions or write stores is invalid, whatever produced it.

### Case description

```yaml
gesBlock: case
id: invalid-function-reaches-effect
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-invalid-function-reaches-effect
  resourceId: gesb-v1.invalid-function-reaches-effect
  relativePath: GesbV1/invalid-function-reaches-effect.gesb
  sha256: 47EF15BE7FB76E106BC91715BEF56F8B34B60F04BF07764031F9CAC07B203F84
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  derivation: "compile with ProgramVersion 42 and let the Call of relay target the entry of Start (instruction 8)"
```

### Source code under test

```ges
module binaryfixture

function relay() be act()

on Start {
  emit Done(value: 1)
}

function act() be 1
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
```

---

## Test: Canonical failure instructions read and rewrite

> **Since: Unreleased**

`Failure` makes a failure with and without details, tests a value and reads its tag and its details; the Program rewrites byte for byte.

### Case description

```yaml
gesBlock: case
id: failure
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-failure
  resourceId: gesb-v1.failure
  relativePath: GesbV1/failure.gesb
  sha256: A6202EF110468F62D750EB8B05F3423BD6942494648B59D624A2E29932AA14C2
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module failing
function a(x) {
  if x = 1 { fail #one }
  fail #two with [x: x]
}
on Go(x) {
  let f be a(x: x)
  emit Done(test: f is failure, tag: failure of f, details: failure details of f)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: A6202EF110468F62D750EB8B05F3423BD6942494648B59D624A2E29932AA14C2
  moduleName: failing
  opaqueSectionCount: 0
```

---

## Test: An unknown failure mode is invalid

> **Since: Unreleased**

`AU` is 0 to 4.

### Case description

```yaml
gesBlock: case
id: failure-unknown-mode
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-failure-unknown-mode
  resourceId: gesb-v1.failure-unknown-mode
  relativePath: GesbV1/failure-unknown-mode.gesb
  sha256: DD8DF003B70A37FD6EED7E29AF0B940CD299FBDC5911006A0B42D4BBEC7F1063
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace AU of the first Failure with 5 at file byte offset 328; retain all other bytes"
```

### Source code under test

```ges
module failing
function a(x) {
  if x = 1 { fail #one }
  fail #two with [x: x]
}
on Go(x) {
  let f be a(x: x)
  emit Done(test: f is failure, tag: failure of f, details: failure details of f)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A test takes no details register

> **Since: Unreleased**

Only the mode that makes a failure with details uses `Y`.

### Case description

```yaml
gesBlock: case
id: failure-test-with-details
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-failure-test-with-details
  resourceId: gesb-v1.failure-test-with-details
  relativePath: GesbV1/failure-test-with-details.gesb
  sha256: 97D9F6D7F1F17D423720994EE881FE769D78020AC5DBE5EA67E8E6192C19E9A0
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace Y of the first Failure with 1 at file byte offset 326; retain all other bytes"
```

### Source code under test

```ges
module failing
function a(x) {
  if x = 1 { fail #one }
  fail #two with [x: x]
}
on Go(x) {
  let f be a(x: x)
  emit Done(test: f is failure, tag: failure of f, details: failure details of f)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: The value register of a failure lies in the frame

> **Since: Unreleased**

`X` names a register of the handler.

### Case description

```yaml
gesBlock: case
id: failure-value-register
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-failure-value-register
  resourceId: gesb-v1.failure-value-register
  relativePath: GesbV1/failure-value-register.gesb
  sha256: 6C315320AEEC66E95D8074E8F508529900B96806823C6568CD7AA1D4129C6E93
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace X of the first Failure with 64 at file byte offset 324; retain all other bytes"
```

### Source code under test

```ges
module failing
function a(x) {
  if x = 1 { fail #one }
  fail #two with [x: x]
}
on Go(x) {
  let f be a(x: x)
  emit Done(test: f is failure, tag: failure of f, details: failure details of f)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: The details register of a failure lies in the frame

> **Since: Unreleased**

`Y` of the mode with details names a register of the function.

### Case description

```yaml
gesBlock: case
id: failure-details-register
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-failure-details-register
  resourceId: gesb-v1.failure-details-register
  relativePath: GesbV1/failure-details-register.gesb
  sha256: 725E1838104BFE35CA72135AFA8DC2D285A2A652882EA3706EA165CA9DBF8820
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace Y of the last Failure with 64 at file byte offset 566; retain all other bytes"
```

### Source code under test

```ges
module failing
function a(x) {
  if x = 1 { fail #one }
  fail #two with [x: x]
}
on Go(x) {
  let f be a(x: x)
  emit Done(test: f is failure, tag: failure of f, details: failure details of f)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: The reserved operands of a failure are zero

> **Since: Unreleased**

`BU`, `CU` and `DU` are zero.

### Case description

```yaml
gesBlock: case
id: failure-reserved-operand
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-failure-reserved-operand
  resourceId: gesb-v1.failure-reserved-operand
  relativePath: GesbV1/failure-reserved-operand.gesb
  sha256: 2AF53321DD199A539CC714094692DB9DC1218E81D628D5563E6D55AAD9CC5833
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace BU of the second Failure with 1 at file byte offset 346; retain all other bytes"
```

### Source code under test

```ges
module failing
function a(x) {
  if x = 1 { fail #one }
  fail #two with [x: x]
}
on Go(x) {
  let f be a(x: x)
  emit Done(test: f is failure, tag: failure of f, details: failure details of f)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A failure instruction takes no modifiers

> **Since: Unreleased**

The modifier byte is zero.

### Case description

```yaml
gesBlock: case
id: failure-modifiers
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-failure-modifiers
  resourceId: gesb-v1.failure-modifiers
  relativePath: GesbV1/failure-modifiers.gesb
  sha256: 148378C504C12744CD66714D9C7EB2A39BF2CA47603D1C6955862B66C612044A
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the Modifiers of the second Failure with 1 at file byte offset 336; retain all other bytes"
```

### Source code under test

```ges
module failing
function a(x) {
  if x = 1 { fail #one }
  fail #two with [x: x]
}
on Go(x) {
  let f be a(x: x)
  emit Done(test: f is failure, tag: failure of f, details: failure details of f)
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A cast that keeps a failure is canonical

> **Since: Unreleased**

The `Cast` of a declared type carries `KeepFailure`, the one written with `as` does not; the Program rewrites byte for byte.

### Case description

```yaml
gesBlock: case
id: cast-keep-failure
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-cast-keep-failure
  resourceId: gesb-v1.cast-keep-failure
  relativePath: GesbV1/cast-keep-failure.gesb
  sha256: FBC294804C0B0ED02EF36FFCD28D029B118AF42A88B6594B4CF200F59AEEC49C
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module keeping
function label(_ x as :Text) be x
on Go(x) { emit Done(kept: label(x), cast: x as :Text) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: FBC294804C0B0ED02EF36FFCD28D029B118AF42A88B6594B4CF200F59AEEC49C
  moduleName: keeping
  opaqueSectionCount: 0
```

---

## Test: A cast that gives no value for nothing takes no flag

> **Since: Unreleased**

`KeepFailure` belongs to the kinds whose cast gives a value for `nothing`; a `Percentage` keeps a failure without it.

### Case description

```yaml
gesBlock: case
id: cast-keep-failure-kind
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-cast-keep-failure-kind
  resourceId: gesb-v1.cast-keep-failure-kind
  relativePath: GesbV1/cast-keep-failure-kind.gesb
  sha256: 6873C0F39D322A2EF60E389C010C4CB8E96061BE7315A77768F1E5E18288E4F5
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the type kind of the second Cast with Percentage at file byte offset 378; retain all other bytes"
```

### Source code under test

```ges
module keeping
function label(_ x as :Text) be x
on Go(x) { emit Done(kept: label(x), cast: x as :Text) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: A cast takes no other flag

> **Since: Unreleased**

`KeepFailure` is the only flag of `Cast`.

### Case description

```yaml
gesBlock: case
id: cast-unknown-flag
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-cast-unknown-flag
  resourceId: gesb-v1.cast-unknown-flag
  relativePath: GesbV1/cast-unknown-flag.gesb
  sha256: 3E9DB0D63EC49538318738B5E0A3A41F218B2BC876C20B85F5A819505F910A2A
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the Modifiers of the second Cast with 33 at file byte offset 373; retain all other bytes"
```

### Source code under test

```ges
module keeping
function label(_ x as :Text) be x
on Go(x) { emit Done(kept: label(x), cast: x as :Text) }
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidOperand
```

---

## Test: An exported function keeps its bytes

> **Since: Unreleased**

The entry of the function has the kind `0x15` and resource requirements like that of a handler.

### Case description

```yaml
gesBlock: case
id: exported-function
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-exported-function
  resourceId: gesb-v1.exported-function
  relativePath: GesbV1/exported-function.gesb
  sha256: 648EEC854AE58A64FDD0E84B08F42CDA303CA4078808C69F352B45318CF82E0D
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
```

### Source code under test

```ges
module exporting
export function total(_ values as :List, bonus as :Number) {
  if values is empty { fail #empty }
  emit Counted(count: values[:count])
  return part(values) + bonus
}
function part(_ values) be values[:sum value => value]
on Go(values) {
  emit Done(value: part(values))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 648EEC854AE58A64FDD0E84B08F42CDA303CA4078808C69F352B45318CF82E0D
  moduleName: exporting
  opaqueSectionCount: 0
```

---

## Test: No code calls an exported function

> **Since: Unreleased**

Only the application enters it.

### Case description

```yaml
gesBlock: case
id: exported-function-called
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-exported-function-called
  resourceId: gesb-v1.exported-function-called
  relativePath: GesbV1/exported-function-called.gesb
  sha256: 07FBB28D6A855A747CDE8D894668EB2C11D9285396C84E9D3D8209CA378F11EB
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the target of the Call in Go with the entry of total at file byte offset 394; retain all other bytes"
```

### Source code under test

```ges
module exporting
export function total(_ values as :List, bonus as :Number) {
  if values is empty { fail #empty }
  emit Counted(count: values[:count])
  return part(values) + bonus
}
function part(_ values) be values[:sum value => value]
on Go(values) {
  emit Done(value: part(values))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 16
```

---

## Test: An exported function has its own signature

> **Since: Unreleased**

Exported and plain functions share their names and signatures.

### Case description

```yaml
gesBlock: case
id: exported-function-duplicate
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-exported-function-duplicate
  resourceId: gesb-v1.exported-function-duplicate
  relativePath: GesbV1/exported-function-duplicate.gesb
  sha256: 0649F4C37C7B1AEFA71F9F3D8889FA96C8891B5F45C6C3AACB992C46A3496E30
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "give the Function part the name and argument list of total at file byte offsets 264 and 266; retain all other bytes"
```

### Source code under test

```ges
module exporting
export function total(_ values as :List, bonus as :Number) {
  if values is empty { fail #empty }
  emit Counted(count: values[:count])
  return part(values) + bonus
}
function part(_ values) be values[:sum value => value]
on Go(values) {
  emit Done(value: part(values))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidProgram
  sectionType: 4
```

---

## Test: An exported function declares the registers it needs

> **Since: Unreleased**

The host prepares them before it enters the function, as for a handler.

### Case description

```yaml
gesBlock: case
id: exported-function-registers
compile:
  debugInfo: []
binaryFixture:
  id: gesb-v1-exported-function-registers
  resourceId: gesb-v1.exported-function-registers
  relativePath: GesbV1/exported-function-registers.gesb
  sha256: 7E5E5FCC8A4B4F6AD0A6A3612AE77A5A3A0E730EAB1873620ADD272BA806D3F4
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 0
  derivation: "replace the RequiredRegisterCount 8 of total and of the Program with 7 at file byte offsets 294 and 30; retain all other bytes"
```

### Source code under test

```ges
module exporting
export function total(_ values as :List, bonus as :Number) {
  if values is empty { fail #empty }
  emit Counted(count: values[:count])
  return part(values) + bonus
}
function part(_ values) be values[:sum value => value]
on Go(values) {
  emit Done(value: part(values))
}
```

### Expectation

```yaml
gesBlock: expect
binary:
  outcome: validationError
  errorCode: InvalidResourceMetadata
  sectionType: 4
```
