<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Host data read performance and the 0.5.0 regression

Status: analysis. No runtime or compiler code changed in this step; only the read benchmarks described below were
added as tests. The proposals at the end are ordered by expected gain and wait for a decision.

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

## Reproduction

```bash
dotnet test implementation/csharp/GameEventScript.Compiler/tests --configuration Release --filter "FullyQualifiedName~HostDataReadBenchmarkTests" --logger "console;verbosity=detailed"
```

```bash
cd implementation/swift/GameEventScriptConformance && swift test -c release --disable-build-manifest-caching --filter HostDataReadBenchmarkTests
```

Both tests print their tables. `HostDataReadCostPerPath` asserts the allocation ratchets (C# bytes, Swift allocation
counts) and is part of the ordinary Release test runs; times are printed, not asserted.
