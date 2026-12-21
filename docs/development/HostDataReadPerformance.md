<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Host data read performance and the 0.5.0 regression

Status: sections 1–5 are the step 13 analysis; proposals 2 and 4 are implemented in step 14 (section 6) and
proposal 3 in step 15 (section 7), without language, specification, public API, bytecode or opcode changes. The other
proposals wait for a decision.

The 2026-12-06 run measured `feature/language-extensions` at `bac77ac59` against release 0.5.0 (`ecf9e2c87`) on an
Apple M3 Max, macOS 27.2, Swift 6.4.3 (Release) and .NET 8.0.34 (Release, tiered PGO). Scratch data, traces and the
per-commit binaries are kept below ignored `artifacts/perf13`.

## Summary

- The Swift `ges bench` regression on `examples/compute-benchmark` (about 11.8 → 14.3 ms, +21 %) is a run-time effect:
  the bytecode is identical. About two thirds of it come from one code-generation change: since `18b1b84af` the Swift
  optimizer emits an out-of-line `Array._checkSubscript` call for every instruction fetch in
  `GesVirtualMachine.executeSlice`, although the loop already checks the range itself. Removing that redundant check
  brings HEAD back to 12.2 ms. C# has no regression at any of the same commits.
- The gates missed it because the Swift performance gate is opt-in and profile-bound and was already failing at 0.5.0
  (11 of 41 cases), the performance corpus has not changed since 0.5.0 and has no handle, store, schema or record-heavy
  workload, and `ges bench` is not a gate.
- Reading host data costs very different amounts per path. A resolver that answers with a Record costs 25–30 µs and
  20–25 KB per handler and object, 30–50 times a message argument, because every answer is printed to document text,
  read back, checked against the schema and normalized. Handlers of one message do not share these answers.
- After the fetch fix Swift remains about 14 % slower than C# on the compute benchmark; reference counting (about a
  third of the profile) and short-lived value objects (about a tenth) account for most of the rest.

## 1. Swift compute regression from 0.5.0 to HEAD

### Method

The prompt's 14 → 20 ms came from `hyperfine` over `ges run` of the compiled `.gesb`, which includes process start,
loading and linking. That figure moved from 17.7 ms at 0.5.0 to 20.6 ms at HEAD (281 → 306 M instructions); about
0.7 ms of each run is start, load and link. To isolate the VM, each commit's Swift CLI was built in Release in a
separate worktree and measured with `ges bench` (median of 50 runs after 20 warm-up runs, three processes each), and
with the instruction and cycle counters of `hyperfine` as the slope between 10 and 110 in-process iterations. The
program runs 50 messages and 1,232,318 instructions per iteration (checksum 2069276181). The GESA dumps of all commits
from `144f2aa81` to HEAD are identical.

### Bisection

| Commit | Change | `ges bench` median (ms) | M instructions | M cycles | ms per iteration (slope) |
| --- | --- | ---: | ---: | ---: | ---: |
| `ecf9e2c87` | 0.5.0 | 11.8–12.3 | 240.0 | 43.8 | 11.65 |
| `98946d405` | record field defaults | 11.9–12.1 | | | |
| `144f2aa81` | store limits, handle batching | 12.0–12.1 | 237.7 | 44.8 | 12.01 |
| `18b1b84af` | resolved handler parameters, handle meta members | 12.9–13.2 | 251.7 | 48.7 | 13.06 |
| `a9ee1cd34` | internal stores and transactions | 12.9–13.3 | 251.9 | 48.5 | 12.95 |
| `6e3eb0f6f` | handle ownership and native sources | 14.1–14.4 | 259.3 | 53.4 | 14.29 |
| `bac77ac59` | HEAD | 14.0–14.6 | 261.9 | 53.8 | 14.40 |

The regression has two steps, `18b1b84af` (+1.0 ms) and `6e3eb0f6f` (+1.3 ms); the commits between them and after
them stay within noise.

### Cause

From `18b1b84af` on, `executeSlice` in `Runtime/Vm/VirtualMachineDispatch.swift` calls
`specialized Array._checkSubscript(_:wasNativeTypeChecked:)` out of line on every instruction, right after the
explicit `ip < 0 || ip >= code.count` check that raises the runtime error; `144f2aa81` inlines the fetch without it.
The source of the fetch did not change: the dispatch function grew past an optimizer threshold (`runSlice` is about
22 KB) and the bounds check of `code[ip]` stopped being folded into the preceding range check. The `6e3eb0f6f` step
shows the same pattern (more instructions and lower IPC in the dispatch loop, no new opcodes executed) but could not
be pinned to one function; profile diffs at symbol level are misleading here because identical-code folding merges
small accessors.

Experiments on HEAD (each a Release build of the worktree):

| Experiment | M instructions | M cycles | ms per iteration | `ges bench` median |
| --- | ---: | ---: | ---: | ---: |
| HEAD | 261.9 | 53.8 | 14.40 | 14.33–14.35 ms |
| Fetch without the redundant check (unchecked access after the explicit range check) | 243.7 | 45.7 | 12.38 | 12.22–12.33 ms |
| … and `@inline(__always)` on the register accessors | 243.4 | 45.7 | 12.40 | |
| Member access in its 0.5.0 form | 258.9 | | 14.9 | |
| `-sil-inline-overall-caller-block-limit=4000` | | | | 14.5–14.9 ms |

The fetch alone recovers 2.1 ms with an unchanged checksum; the remainder to 0.5.0 is about 0.6 ms. The experiment
took the instruction buffer's base address out of `withUnsafeBufferPointer`, which is only acceptable as a
measurement. A product fix keeps the instructions in owned storage of `GesLinkedProgram`, the way `GesRegisterFile`
owns the registers, and reads them unchecked after the explicit range check.

### C# at the same commits

`dotnet ges bench`, three processes each:

| Commit | Medians (ms) | `ges run` wall time | M instructions per `ges run` |
| --- | --- | ---: | ---: |
| `ecf9e2c87` | 10.73 / 10.50 / 10.37 | 170.5 ms | 1945 |
| `144f2aa81` | 11.15 / 10.72 / 10.73 | 168.7 ms | 1985 |
| `18b1b84af` | 11.01 / 10.38 / 10.54 | 166.5 ms | 1998 |
| `6e3eb0f6f` | 11.26 / 10.45 / 10.72 | 167.4 ms | 2022 |
| `bac77ac59` | 10.86 / 10.69 / 10.67 | 170.1 ms | 2056 |

C# stays at 10.4–11.3 ms; the JIT's 170 ms start dominates `ges run`. One C# iteration allocates 6,922,536 bytes (17
gen0 and 2 gen1 collections over 40 runs).

### Swift against C#

At HEAD Swift needs 14.3 ms against C#'s 10.7 ms (+34 %), with the fetch fix 12.2 ms (+14 %). The Swift profile with
the fix applied:

| Share | Where |
| ---: | --- |
| about 34 % | `swift_retain`/`swift_release` and `swift_unknownObjectRetain`/`Release` (8.6 %) with their stubs, mostly in `runSlice`, `GesValue.registerValue`, `setValue`, `returnValue` and `GesValue.member` |
| 17.6 % | the dispatch loop itself |
| about 10 % | `malloc`/`free`: `Array.reserveCapacity` and `_consumeAndCreateNew`, `GesValueObject` from `setMap`, `setIntegerRange` and `setRecord`, `GesIntegerRangeIterator` from `GesIterator.make` |
| 5.5 % | register accessors called out of line (`setNothing`, `executeAdd`, `executeMultiply`, `executeModulo`) |
| 1.4 % | `GesRuntimeBudget.loop()` |

`GesValue` holds its payload as `AnyObject`, so every copy goes through the slower unknown-object entry points.

## 2. Why the gates did not catch it

| Gate | 0.5.0 | HEAD |
| --- | --- | --- |
| Swift performance gate (`scripts/test-swift-performance.sh --verify`) | fails 11 of 41 | fails 34 of 41 |
| C# native performance tests (`TestCategory=Performance`) | passes 14 of 14 | passes the same tests |
| C# shared performance corpus (`scripts/test-csharp-performance.sh`) | fails 10 of 36 | fails 10 of 36, with larger overruns |

Swift failures by metric (median and largest overrun of the budget):

| Metric | 0.5.0 | HEAD |
| --- | --- | --- |
| `compile.allocated` | 8 cases, +2.2 % | 12 cases, +10.3 % / +13.1 % |
| `compile.elapsed` | 2 cases, +14.7 % | |
| `program-load.allocated` | | 28 cases, +17.5 % / +35.6 % |
| `run.allocated`, `run.per-invoke-allocated` | 1 case, +1.2 % | 3 cases, +3.4 % / +4.1 % |
| `run.elapsed`, `run.per-invoke-elapsed` | | 21 cases, +7.7 % / +14.7 % |

C# corpus failures: at 0.5.0 only `ast-build` metrics (10 cases, at most +11.7 %) and two allocation overruns below
1 %; at HEAD `ast-build.allocated` up to +25.7 %, `ast-build.elapsed` up to +38.3 %, `binary-build.elapsed` up to
+19.5 %, `compile` up to +13.6 % and one `run.elapsed` overrun (`performance.core/case-0005`, 114.9 against 87.4 µs).
The `ges bench` series shows no C# run-time regression, so that single elapsed case is likely noise; the compiler and
binary-build growth is real and belongs to the same review item as Swift's loading allocations.

- The Swift gate would have reported the regression (21 elapsed failures of up to +14.7 %), but it runs only by hand on
  the calibrated profile and is not part of Swift CI. It was already red at 0.5.0, so a red run carried no signal.
- No budget was raised: `conformance/suites/performance` (core, low-allocation, maps, text conversion) is unchanged
  since 0.5.0.
- The corpus has no workload with handles, resolvers, internal stores, schemas or larger records, so the paths that
  grew in this branch (resolved parameters, handle members, stores) are not measured at all. Its loops are short
  enough that a per-instruction fetch cost shows only as 7–15 %, within the noise people learned to ignore.
- The compute benchmark in `examples` is measured with `ges bench` by hand and has no budget.
- Both gates are red at 0.5.0, so neither marks a regression by failing; only comparing overruns between revisions
  shows one.
- Allocation growth in loading and compiling (+10–36 %) comes from the larger Program model and validator of this
  branch; it is a separate review item and not the cause of the run-time regression.

## 3. Cost of reading host data per path

`HostDataReadBenchmarkTests` (C# `GameEventScript.Compiler/tests`, Swift `GameEventScriptConformanceTests`) runs the
same script in four forms. Each handler reads five numbers of a `:Body`: two of a nested `:Vec`, two stored fields and
one computed field. The host changes the data every frame (one message per frame, 300 warm-up and 3000 measured frames),
and each form runs with one and with three handlers. The figures are per handler and frame, minus the same handler
without the reads:

- **External**: an external value whose getters read the host's current object; the computed field is a getter.
- **Resolver**: a handle of a schema type that a resolver answers with a `:Body` Record.
- **Store**: an internal store that a `transaction` writes every frame, read through the handle.
- **Argument**: the complete Record as a message argument.

| Path | C# µs | C# bytes | Swift µs | Swift allocations | Swift bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| External ×1 / ×3 | 2.3 / 2.1 | 64 / 64 | 0.77 / 0.74 | 2 / 2 | 160 / 160 |
| Resolver ×1 / ×3 | 25.1–25.7 / 25.9–27.8 | 20,571 / 20,571 | 29.4–32.3 / 28.8–29.0 | 263.8 / 263.8 | 24,844 / 24,844 |
| Store ×1 / ×3 | 3.5–4.5 / 3.5–4.1 | 776 / 589 | 1.9 / 1.7 | 4 / 2.7 | 416 / 272 |
| Argument ×1 / ×3 | 0.7–1.6 / 0.7–1.6 | 0 / 0 | 0.6–0.9 / 0.6 | 0 / 0 | 0 / 0 |

The resolver costs the same per handler with three handlers as with one: every handler invocation owns its cache
(`specs/HostRuntime.md#handles`), so each handler resolves, prints, reads and checks the object again. Only `resolved`
arguments are resolved once per message into its snapshot. At 100 objects read by three handlers each, the resolver
path alone needs 7.5–9 ms per frame, half of a 60 Hz frame, and allocates about 7 MB.

The steps of one Record answer, as `GesHandleStates.Check` performs them (`ResolveStepBreakdown`, per answer):

| Step | C# µs | C# bytes | Swift µs | Swift allocations | Swift bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Shape the Record for printing | 1.61 | 1,144 | 2.13 | 23 | 2,048 |
| … and print it as document text | 3.68 | 2,272 | 3.69 | 31 | 2,600 |
| Read the document syntax | 4.73 | 3,968 | 5.64 | 63 | 3,210 |
| Build the values | 4.10 | 6,816 | 5.01 | 58 | 8,896 |
| Check against the schema | 2.83 | 2,648 | 1.78 | 9 | 1,024 |
| Shape the values for the schema | 1.17 | 1,240 | 2.59 | 29 | 2,400 |
| Normalize with defaults | 1.35 | 1,496 | 2.00 | 17 | 1,808 |
| Normalize with computed fields | 2.04 | 2,016 | 5.48 | 58 | 4,935 |

Printing, reading and checking the text take about 15 of C#'s 25 µs and 16 of Swift's 29 µs; normalizing, which a
direct check also needs, takes about 2–5 µs. The rest is the resolver call, the cache and the member reads.

The External path costs C# three times what it costs Swift: each getter goes through `GetField(string)` and the nested
external value is wrapped again for every read. The Store path allocates per handler for the state it materializes
for the read; this was not broken down further.

## 4. Audit: formatting, parsing and validation at run time

| Place | When | Assessment |
| --- | --- | --- |
| `GesHandleStates.Print` + `CheckedState` (Swift `HandleStates.swift`) | every Record answer of a resolver, per handler | hot: the document round trip of section 3 |
| `GesHandleStates.Normalized` | every commit of a `transaction` to an external type | same round trip, once per commit |
| `GesStore` reading of store documents, `GameEventScriptHostStoreLoading` | `LoadStores`, files | load time, acceptable |
| `GesSchemaDocument`, `GesSchemaSet` document reading | API calls by the embedding | load time, acceptable |
| `parse`, `parse strict` | script calls | explicit in the script, measured by the text-conversion corpus |

No other run-time path formats, parses or validates text. Steady-state allocations outside the handle paths: the
sixteen warmed dispatch workloads stay at zero in both ports (shared low-allocation corpus); the compute benchmark
allocates 6.9 MB per iteration in C# and spends about 10 % of its Swift time in `malloc`/`free` for collection growth,
value objects and range iterators.

## 5. Proposals, ordered by expected gain

### Without public API changes

| # | Proposal | Expected gain | Notes |
| ---: | --- | --- | --- |
| 1 | Check a resolver's Record answer directly against the schema, without printing and reading it, and normalize in the same pass; also for `Normalized` on commits | about 15 of 25–30 µs and most of 20–25 KB per handler and object | The acceptance rules must stay exactly those of the document check: the existing invalid-answer Conformance cases are the oracle, and both ports' document check and value check share one rule table. Document answers keep the reading step. |
| 2 | Swift: fetch instructions from owned storage without the redundant bounds check | 14.3 → 12.2 ms on the compute benchmark (−15 %); every Swift handler | `GesLinkedProgram` owns the instruction buffer like `GesRegisterFile`; one explicit range check remains. |
| 3 | Swift: reduce reference counting and short-lived objects | most of the remaining +14 % to C# | A native Swift class as the base of value payloads instead of `AnyObject` avoids the unknown-object retain path; borrow instead of copy in `registerValue`/`setValue`/`returnValue`; reuse range iterators and collection buffers; check why register accessors stay out of line in the large dispatch function. Each step needs its own before/after measurement. |
| 4 | Gates | catches the next regression | Make the new read benchmarks' allocation ratchets part of ordinary CI (they run in the C# Release and Swift Conformance tests already); add the compute benchmark and a handle/store workload to the shared performance corpus with elapsed budgets per profile; rebaseline the Swift gate once 2 and 3 land, so that a red run means something again; run the Swift profile gate on the self-hosted runner like the C# gate. |
| 5 | C# external getters: cache the nested external value's wrapper and avoid the per-read allocation | about 1.5 µs and 64 bytes per read | Runtime-internal. |

### With public API or contract additions

| # | Proposal | Expected gain | Notes |
| ---: | --- | --- | --- |
| 6 | States that last a frame: a resolver may mark an answer valid until the host's next frame (for example an epoch the embedding advances), and every handler in that frame reads it from one host cache | handlers − 1 resolves per object and frame | Changes `specs/HostRuntime.md#handles` (today nothing is shared between handlers) and needs a resolver API flag or epoch on the host; invalidation must stay explicit. |
| 7 | Schema-generated resolver answers: a resolver passes the generated model or wire value of the schema, which the host takes without a Record and without the check | the remaining check and Record construction, close to the Argument path | Builds on 1; the generated code already guarantees the ranges, so only the identity and version checks remain. |
| 8 | Schema-generated external fast path: generated external types expose fields by index instead of by name | C#: most of 2.3 µs per read; Swift: small | Needs a catalog form for generated types and a generated accessor in both generators. |

Proposals 1 and 2 are independent and give the largest gains for read-heavy and compute-heavy programs respectively;
4 should land with them so that their gains are kept.

## 6. Step 14: instruction fetch and gates

### Changes

- Swift instruction fetch (proposal 2): `GesInstructionStore` owns the linked Program's instructions in one manually
  allocated buffer, like `GesRegisterFile`; `executeSlice` checks the instruction pointer once per fetch and reads
  through the base pointer, so the out-of-line `Array._checkSubscript` call is gone.
- Hot/cold dispatch in both ports: the 65 opcodes that dominate the corpus and the compute benchmark stay in the
  `executeSlice`/`RunSlice` switch; the others go through one out-of-line `dispatchColdOpcode`/`DispatchColdOpcode`.
  The hot sets are equal in both ports. Swift `runSlice` shrinks from 5290 to 2354 instructions, which keeps the
  register accessors inline again.
- C#: `DispatchColdOpcode` is compiled at once with `AggressiveOptimization`. Without it, short workloads run the
  cold switch in tier-0 code, whose 4.8 KB frame is zeroed on every call (about 55–90 ns per cold opcode); this made
  case-0002 up to 28 % slower than before the split.
- Map and Record payloads (both ports) derive their text-key count from the key and handle arrays instead of storing
  it, which halves the per-payload regression of the handle-key reference (`f886f92e2`).
- Gates (proposal 4): the performance corpus has two new workloads, compute (case-0006, the `examples/compute-benchmark`
  kernel) and host data reads through handles and stores (case-0007), with budgets in both profiles.
  `scripts/verify-swift-dispatch.py` checks in the Release adapter that `runSlice` stays under 3000 instructions,
  calls `dispatchColdOpcode` and calls no bounds check, value copy or store accessor out of line; `test-swift.sh` runs
  it. `.github/workflows/swift-performance.yml` runs the Swift profile gate on the self-hosted performance runner, like
  the C# gate. The `HostDataReadBenchmarkTests` allocation ratchets already run in the ordinary Release test runs of
  both ports.

### Compute benchmark

`ges bench examples/compute-benchmark` (warm-up 20, 100 iterations, median ms, three processes) and a cold `ges run`
(instructions retired). 0.4.0 has no `bench`.

| Build | Swift bench | Swift cold run | C# JIT bench | C# NativeAOT bench |
| --- | ---: | ---: | ---: | ---: |
| 0.4.0 | — | 818 M | — | — |
| 0.5.0 | 11.64–12.00 | 283 M | 10.22–10.48 | — |
| `b9a3fb211` (before step 14) | 14.32–14.76 | 307 M | 10.25–10.67 | 15.29–16.14 |
| fetch fix only | 12.17–12.51 | 287 M | — | — |
| step 14 | 11.47–11.69 | 273 M | 7.42–7.68 | 11.76–12.26 |

Swift is back below 0.5.0. The hot/cold split helps C# more (JIT −27 %, NativeAOT −23 %), so Swift is now about 53 %
slower than C# JIT and on par with NativeAOT.

### Opcode profile

The compute benchmark executes 1,232,318 instructions per iteration. The largest counts are Add 315,641,
Multiply 208,896, Jump 138,606, IteratorNext 137,577, Modulo 110,592, LoadInteger 61,828 and StageRegister 49,344.
Cold opcodes make up about 5 %: ListBuilderAdd 14,346, IteratorCreateOrJump 6,480, CreateMap, ConstructData, Cast,
CreateRecordValue and CreateRecord about 6,144 each, OrderBuilderAdd and GroupBuilderAdd 4,101 each. The hot set has
65 cases; `runSlice` is 2354 instructions against a budget of 3000.

### Gate classification

0.4.0 cannot be gated on this machine: its Swift adapter requires macOS 26, and its C# gate ran only the native
performance tests, which pass. `Release040Performance.md` remains its reference.

| Gate | 0.5.0 | Before step 14 | After step 14 |
| --- | --- | --- | --- |
| C# | 10 of 36 red | 10 of 38 red | green (one rerun) |
| Swift | 10 of 41 red | 30 of 43 red | green |

| Port | Metric | Classification |
| --- | --- | --- |
| Swift | `run.elapsed` (17 cases, up to +13 %) | Regression from the instruction fetch (`18b1b84af`); fixed by the fetch and the split, no reference changed |
| Swift | `program-load.allocated` (28 cases, +12 % to +43 %) | Feature cost of the store, handle, network and change tables since 0.5.0; rebaselined |
| Swift | `compile.allocated` (12 cases, +8.7 % to +18.8 %) | Feature cost of the compiler passes; rebaselined |
| Swift | case-0001 `run.allocated` (128 → 136 B) | Wrong budget: 0.5.0 measures the same; rebaselined |
| Swift | record-fields `run.allocated` (432 → 456 B) | Regression from the handle-key reference (`f886f92e2`), halved by the derived text-key count; the rest is the reference itself; rebaselined |
| C# | case-0001, case-0005 `run.allocated` | Wrong budget: 0.5.0 measures the same (140.6 B, 2289 B); rebaselined |
| C# | map-entries `run.allocated` (12,008 → 12,602 B) | Handle-key field (`f886f92e2`); rebaselined |
| C# | `ast-build.allocated` (10 cases, about +11 %) | Budget already below 0.5.0, plus about 3 KB of syntax features since; rebaselined |
| C# | `compile.allocated`, `program-load.allocated` | Feature cost (load 8.75 → 13.7 KiB for the new tables); rebaselined |
| C# | `run.elapsed` of short workloads after the split | Regression from tier-0 cold dispatch; fixed by `AggressiveOptimization` |
| C# | `ast-build.elapsed`, `binary-build.elapsed`, `compile.elapsed` (sporadic, +2 % to +17 %) | Noise: three reruns of each case stay within budget |

Compile, load and AST growth is feature cost; none of it has a small local fix. Swift details:
`implementation/swift/Performance.md#step-14-refresh-after-the-050-feature-work`.

### Left for proposal 3

The remaining gap to C# JIT is reference counting (about a third of the Swift profile: unknown-object retains of
`AnyObject` payloads, copies in `registerValue`/`setValue`/`returnValue`) and short-lived objects (about a tenth:
range iterators, collection growth, value objects). Each needs its own before/after measurement.

## 7. Step 15: reference counting and short-lived objects

Measured on 2026-12-07 on the same machine (Swift 6.4.3 Release, .NET 8.0.34); scratch data, binaries, the ARC
counter and the log of every attempt are kept below ignored `artifacts/perf15`. Each change was measured on its own
against the previous one: `ges bench` (warm-up 20, 100 iterations, median of three processes, the noisier changes also
alternating with their predecessor), a cold `ges run` (hyperfine, 20 runs) and instructions and cycles of `run`
(`/usr/bin/time -l`, median of five). ARC calls come from an interposed counter around `swift_retain`,
`swift_release`, the unknown-object and bridge entry points, divided by the 1,232,318 VM instructions of one
iteration; one iteration is one handler.

### Changes (Swift)

- Native payload base: every object a value holds (`GesValueObject`, iterators, collection builders, external,
  message and signature storage) derives from the internal class `GesValue.Payload`, and `GesValue.object` has that
  type instead of `AnyObject`. ARC then uses the native `swift_retain`/`swift_release` instead of the unknown-object
  entry points, which first check for Objective-C objects. Handles still store their reference through
  `unsafeBitCast`; the comment at `setHandle` states why the bit pattern stays a valid native reference.
- Integer-range iteration reads the iterator through an unretained reference (`unretainedIntegerRangeIterator`):
  the register keeps the iterator alive for the whole instruction, so the loop's `IteratorNext` needs no retain and
  release per element.
- Member access on a Map or Record reads the field in place (`borrowedMapEntry`) and copies only the found entry,
  instead of copying the whole value and its payload first. The borrowed payload is kept alive by the register that
  holds it for the duration of the lookup.
- Payload-free copies: `value`, `setValue`, `move`, `stageRegister` and `returnRegister` copy a value without a payload
  field by field. Copying an Optional class field calls `swift_retain`/`swift_release` even when it is `nil` unless
  the compiler can prove it is, which was about half of all retain and release calls before.

C# has no counterpart: the CLR does not count references, its member access already borrows the register
(`in GesValue`), and the corresponding paths allocate nothing. Its numbers below are the unchanged step 14 build.

### Compute benchmark per change

| Change | `ges bench` (ms) | Cold run (ms) | Instructions (M) | Cycles (M) | ARC calls per VM instruction |
| --- | ---: | ---: | ---: | ---: | ---: |
| Step 14 | 11.39–11.54 | 16.05 | 272.4 | 56.9 | 1.489 (unknown-object 1.004) |
| Native payload base | 10.67–10.90 | 14.62 | 263.3 | 53.5 | 1.489 (unknown-object 0) |
| Unretained range iterator | 10.35–10.65 | 14.48 | 257.8 | 52.7 | 1.320 |
| Borrowed member access | 9.93–10.41 | 14.00 | 253.9 | 51.2 | 1.246 |
| Payload-free `move` and stage | 9.84–10.24 | 13.88 | 253.6 | 50.8 | 1.152 |
| Payload-free `setValue` and return | 9.92–10.18 | 13.93 | 254.4 | 50.9 | 1.099 |
| Payload-free `value` (step 15) | 9.63–10.18 | 13.68 | 252.4 | 50.0 | 1.040 |

The ARC total counts calls on a real object; calls on `nil` (0.271 per instruction at the end) are counted
separately. Per handler, retains and releases fall from about 1.83 million to 1.28 million. The remaining calls are
real retains of records and lists: array destruction, `setValue` of payload values, `GesListIterator.next`,
`GesValueMap.get`, `GesCollectionBuilder.add`, register clearing and `returnValue`.

Allocations did not change: none of the kept changes removes an object. A calibration of the step 14 commit
(`5684f3e96`) measures the same requested bytes and allocation counts as step 15 in all 38 workloads, and the
`HostDataReadBenchmarkTests` allocation counts stay the same.

### Dropped attempts

- Recycling the integer-range iterator through a spare slot in the register clear path: 9.74–10.02 ms against
  9.89–9.94 ms, no gain.
- Reserving 16 elements on the first list-builder append (the bytecode carries no capacity, so pre-sizing can only be
  a guess): 9.74–9.94 ms alternating with 9.76–9.86 ms, no gain, and it enlarges short lists.
- An integer range without an object, fewer objects in `setMap`/`setRecord` and moving the handle-key reference out
  of the container need new value or payload layouts; with the allocations above unchanged by every cheaper attempt,
  their gain does not justify that change here.

### Host data reads per path

`HostDataReadBenchmarkTests` (Swift, Release), reads minus nothing per handler, step 14 → step 15:

| Path | x1 time (µs) | x3 time (µs) | Allocations per handler |
| --- | ---: | ---: | ---: |
| External | 0.63 → 0.61 | 0.64 → 0.59 | 2.0 → 2.0 |
| Resolver | 29.28 → 28.37 | 28.60 → 28.37 | 263.83 → 263.83 |
| Store | 1.71 → 1.61 | 1.53 → 1.44 | 4.0 / 2.67 → unchanged |
| Argument | 0.40 → 0.25 | 0.44 → 0.25 | 0 → 0 |

The allocation ratchets (2, 264, 4 and 0 per handler) already equal the measured values and stay unchanged; the
resolver path's cost is the document roundtrip of section 3, which reference counting does not touch.

### Final profile and gap

| Build | `ges bench` (ms) | Cold run (ms) | Instructions (M) | Cycles (M) |
| --- | ---: | ---: | ---: | ---: |
| Swift step 15 | 9.63–10.18 | 13.68 | 252.4 | 50.0 |
| C# JIT | 7.27–7.72 | 132.58 | 1586.4 | 476.9 |
| C# NativeAOT | 11.74–12.08 | 18.25 | 393.4 | 101.7 |
| Lua (reference from the request) | 7–8 | — | — | — |

Swift is about 13 % faster than at step 14 and still about 33 % slower than C# JIT and Lua in steady state; it is
faster than NativeAOT and starts cold about ten times faster than the JIT. The rest of the gap is the reference
counting listed above, which remains on real objects, and the value objects of records, lists and maps.

### Gates

- `scripts/verify-swift-dispatch.py` resolves calls through symbol stubs with the binary's indirect symbol table and
  allows `runSlice` at most one `swift_unknownObjectRetain` and one `swift_unknownObjectRelease`: the prologue holds
  the optional instrumentation observer once per slice. The step 14 binary fails it with 16 and 22 such calls; the
  self-test covers both limits.
- Swift performance corpus: three calibrations lowered every Swift reference that measured lower (167 metrics,
  `implementation/swift/Performance.md#step-15-ratchet`); none was raised. `run.elapsed` falls in every case but one
  (within noise): compute (case-0006) −15 %, range/select −18 %, record fields −15 %, map lookup −29 %, the mixed
  workload −9 %, the warmed dispatch cases −1 % to −4 %. The lowered allocation references (for example the mixed
  workload 4124 → 2234 B per invocation) catch up with earlier commits whose bounds were never lowered; the step 14
  commit measures the same values.
- C# references and the `HostDataReadBenchmarkTests` ratchets stay: C# code did not change, and the Swift ratchets
  already equal the measured counts.

## 8. Step 16: host data reads without documents

Measured on 2026-12-07 on the same machine (Swift 6.4.3 Release, .NET 8.0.34). Step 16 targets a game server with 64
bots, each a host pumped at 60 frames per second, so every microsecond per handler counts 3,840 times a second. No
bytecode, opcode, language or wire format changed.

### Phases A–E

| Phase | Change | C# | Swift |
| --- | --- | --- | --- |
| A | Record answers are checked on the value with the rules the document check shares (`GesSchemaRules`), instead of printing and reading a document | resolver read 26 → 11 µs, 20,600 → 5,600 B | 30.5 → 13.5 µs, 264 → 113 allocations |
| B | Resolvers answer generated models (`IGesModel`, `GesModel`); the host trusts them after the schema identity check | model answer 10.4 → 4.5 µs | 12.9 → 3.3 µs |
| B addendum | Generated models leave absent optional fields out | sparse model 8.0 → 2.5 µs, 3,456 → 1,600 B | 9.0 → 2.2 µs, 22 → 11 allocations |
| C | Unchanged answers: `HeldVersion` and `SetUnchanged()` | — | — |
| D | The host holds versioned states across handlers (LRU, 1024 entries, pinned while read) | unchanged read 5.5 → ~1.5 µs, 1,832 → 0 B | 3.3 → 1.4 µs, 18 → 0 allocations |
| E | Network owners pass the held version and answer unchanged entries without check, hash or encoding | resolve request per unchanged entry 4.6 → 0.6 µs, 14.7 → 2.4 KB | 21.7 → 2.6 µs |

The repository test `HandleStateCheckPrintsNoDocuments` keeps document printing out of the state check, the state cache,
the VM's handle reads, the resolve call and the model API in both ports. A resolver that answers a document is still read,
since the document is its answer; no run-time path prints a value and reads it back.

### Phase F: small records and the frame

`HostDataFrameBenchmarkTests` (both runtimes, Release) measures:

- the small model answer: a `:BodyState` record (a point, a vector and four quantities) answered as a generated-style
  model with a new version on every read, split into `toGesValue()` alone, resolve without the VM (the host's check,
  call object, version compare and cache entry) and a handler that reads six of its fields;
- a frame-shaped handler: 1 entity view and 8 part views, both answered unchanged, and 8 small state records with a new
  version each, reached through the parts.

Changes, each measured on its own:

1. `GesHandleState` holds only state, version and visibility; a full state of a projection with its own version moves
   into a separate object that only projections create. The VM copies the smaller struct on every read.
2. Diagnostic symbols are kept as the handle and written as text only when a fault is raised; before, every check built
   the `@Type(id)` text.
3. One cache lookup per read: the entry found for the held version is reused for the per-invocation lookup and for
   storing the answer, instead of finding it again.
4. No version alias handle: the host no longer allocates a handle with the version for every new version; the
   invocation's states find a held entry by its unversioned handle and compare versions.
5. An unchanged answer touches the held entry (pin and use order) instead of storing it again; it is checked only
   against the version rule.
6. The last handle binding is remembered (same resolver set, same type name), so a frame of reads of one type looks up
   its binding once.
7. Swift: the fields of cache entries, the resolve call and the VM's handle bookkeeping are `@exclusivity(unchecked)`;
   only the VM touches them, serially, so the dynamic exclusivity checks (`swift_beginAccess`) were pure overhead.
8. C# external getters: the declared field type is applied by its resolved kind and unit instead of a switch over the
   type name text, as Swift already did (External path 2.3 → 2.1 µs per handler).

| Measure | C# before | C# after | Swift before | Swift after |
| --- | ---: | ---: | ---: | ---: |
| `toGesValue()` of the small record | 0.93 µs, 720 B | unchanged | 0.91 µs, 10 allocations | unchanged |
| Small model resolve without the VM | 1.9–2.4 µs, 864 B | 1.18 µs, 720 B | 1.47 µs | 1.26 µs |
| Handler reading six fields of it | 4.2 µs, 1,032 B | 3.6 µs, 720 B | 2.6 µs, 11 allocations | 2.1–2.2 µs, 10 allocations |
| Frame handler (1 + 8 unchanged views, 8 new states) | 32.1 µs, 8,256 B | 24.5 µs, 5,760 B | 27.0 µs, 90 allocations | 18.5–18.9 µs, 82 allocations |
| Unchanged path of `HostDataReadCostPerPath` | ~1.5 µs, 0 B | ~1.8 µs, 0 B (noise) | 1.31 µs | 0.80 µs |

The host now adds about 0.25 µs in C# and 0.35 µs in Swift around `toGesValue()` and allocates nothing beyond it in
either runtime: the cache entry is reused and the held state is the record itself. In the frame, every allocated byte in
C# is the 8 × 720 B of `toGesValue()`; in Swift 80 of 82 allocations are those of the 8 records.

Ratchets: `SmallModelAnswerCost` and `FrameCost` assert C# 720 B and 5,760 B and Swift 10 and 82 allocations per handler;
the per-path C# budgets fall to Model 1,350, SparseModel 1,300, Resolver 5,200, SparseResolver 4,100 and Store 450 B.

### Left above the targets

These are candidates for the lazy-values step:

- `toGesValue()` is most of a new small state: C# sorts and validates the field names of every Record it builds
  (`UniqueEntries`), and Swift allocates the point and vector objects, the record and its arrays (10 allocations). A
  model that the host reads lazily, field by field, would need none of it.
- Script member reads and quantity arithmetic dominate the rest of the frame handler (about 60 % in both runtimes):
  every `state.position.x` copies a value and checks units. That is VM cost, not host-read cost.
- Held states are still entered in the per-invocation state table on their first read in a handler. Reading through
  the pinned cache entry would save that insert, but the table also keeps the states of paused handlers across
  `ForgetHandleStates()` and of batches, which the change would have to preserve.
- Swift: releasing the replaced state of a changed entry and the reference counting of state copies remain; C#: the
  write barriers of copying states into the register file.
- External values (proposal 5): C# allocates a 32-byte wrapper whenever a getter returns a nested external value.
  Dropping the wrapper would make two reads of the same object equal, which the wrapper's identity now prevents in
  both ports, so it changes equality and is left for a decision. The remaining C# cost is the getters
  (`GetField(string)`), which proposal 8 addresses.
- The owner's hashed full-state check for entries its resolver cannot answer unchanged stays open, as agreed; it is
  listed in `BACKLOG.md` with the phase E numbers.

## Reproduction

```bash
dotnet test implementation/csharp/GameEventScript.Compiler/tests --configuration Release --filter "FullyQualifiedName~HostDataReadBenchmarkTests" --logger "console;verbosity=detailed"
```

```bash
dotnet test implementation/csharp/GameEventScript.Compiler/tests --configuration Release --filter "FullyQualifiedName~HostDataFrameBenchmarkTests" --logger "console;verbosity=detailed"
```

```bash
cd implementation/swift/GameEventScriptConformance && swift test -c release --disable-build-manifest-caching --filter HostDataReadBenchmarkTests
```

```bash
cd implementation/swift/GameEventScriptConformance && swift test -c release --disable-build-manifest-caching --filter HostDataFrameBenchmarkTests
```

```bash
sh scripts/test-swift-performance.sh
python3 scripts/verify-swift-dispatch.py
```

The tests print their tables. `HostDataReadCostPerPath`, `SmallModelAnswerCost` and `FrameCost` assert the allocation ratchets (C# bytes, Swift allocation
counts) and is part of the ordinary Release test runs; times are printed, not asserted.
