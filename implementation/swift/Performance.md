<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Swift performance baseline

The shared workloads and correctness expectations live in
[`conformance/suites/performance`](../../conformance/suites/performance).
Their Swift profile is `swift-6.4-release-macos27-arm64-m3max`. It was calibrated
on Apple M3 Max, macOS 26.6.2 (25G83), Apple Swift 6.4
(`swiftlang-6.4.0.34.1`, clang `2100.3.34.1`), SDK 27.0, Release, on 2026-09-19.
A selective refresh on 2026-10-10 resolves the reviewed
[0.4.0 findings](../../docs/development/Release040Performance.md): compact value
storage, mandatory loading validation and the reproduced compiler-time baseline.
Only the documented affected metrics changed; zero-dispatch budgets stay zero.
On 2026-10-16 the same machine moved to macOS 27.0.1 with a software update. The
profile now requires macOS 27; its references were kept, because hyperfine
measurements of the same binaries were unchanged across the update.
A full refresh on 2026-10-14 follows the manually owned register buffer and
runtime fast paths. Three independent production Release processes supplied the
references; a separate verification process checks the resulting budgets.
Existing allocation upper bounds were never increased, including the two
slightly higher measured references described below.
This is an implementation regression baseline. Other hardware/toolchains need
an explicitly calibrated profile; raw C# and Swift timings are not equivalence
criteria. The adapter rejects Debug builds and incompatible profile hosts.

## Verify

```bash
./scripts/test-swift-performance.sh
```

This builds Release and runs all shared performance documents, including their
GESA snapshots. Before measurement, each workload must pass ordinary correctness
verification. No reference is changed by this command. The process fails on a
regression, unavailable instrumentation, wrong profile or malformed measurement.

For a complete corpus report with measured performance, use the built tool:

```bash
python3 conformance/runner/main.py run \
  --performance-profile swift-6.4-release-macos27-arm64-m3max \
  --output artifacts/swift/measured-conformance/ConformanceResults.json \
  --adapter artifacts/swift/conformance/release/ges-conformance-adapter
```

Ordinary `scripts/test-swift.sh` is independent of the measurement host and
selects ordinary correctness cases with `--kind supported` and additionally checks
the 31 performance scenarios without measurement, producing `PerformanceCorrectness.json`. Python's runner tests
exercise performance-result validation using controlled readings; those tests
do not count as allocation evidence. Performance verification must
run separately, without concurrent benchmarks or builds.

## Measurement scope

The native executable uses a small C instrumentation target; Runtime and Compiler
do not depend on it; instrumentation is linked only into the internal adapter. It observes successful
allocation events through Apple's exported
[`libmalloc` logger](https://github.com/apple-oss-distributions/libmalloc/blob/main/src/malloc.c).
This is a platform instrumentation interface, not a Runtime dependency or a
public API guaranteed across future SDKs. A missing hook, an already installed
foreign logger or failed controls stops measurement.

- Allocation metrics sum **requested bytes**, including allocations freed during
  the measured interval. They do not report retained heap size, allocator size
  classes, RSS or peak memory. Successful reallocations count the new requested
  size as another allocation event.
- Scope is libmalloc events on the synchronous calling thread. Direct VM mappings,
  private allocators bypassing those entry points, other threads and stack storage
  are outside coverage. Swift uses ARC; freed objects still contribute to the sum.
- Controls check empty intervals, malloc/calloc/realloc, zone/aligned allocations,
  allocations freed within the interval and escaping Swift objects, Arrays and
  Strings. Counter overflow, nesting and hook replacement invalidate a sample.
- Each workload has five samples in fresh Hosts. Declared compiler and execution
  warmups are discarded. Elapsed time uses a monotonic clock and the median;
  allocations use the maximum independently of timing. Instrumentation is active
  during timing, so timings include its overhead.
- `compile.*` includes builder/source parsing, validation, lowering, optimization,
  Program validation and any requested binary roundtrip. `program-load.*` includes
  a fresh Host, linking and initialization. These scopes are defined independently
  of C#'s internal compilation phases.
- `run.*` includes enqueueing reused inputs and the declared completion or frame
  pumping. Compilation, linking, initialization, warmup, input creation and reports
  are outside this interval. Optional observers count callbacks without allocations.
- Per-invocation metrics divide by the declared iteration count. Each iteration
  executes all declared Steps. Counters for instructions, messages, emits,
  publishes, pauses and callbacks must match a prepared iteration scaled by that
  count; measurement cannot pass by skipping work.

`ConformanceResults.json` retains adapter evidence with environment identity,
all samples, allocation counts and work counters, together with Python-owned
measured/reference/allowed values and verdicts. Explicit calibration writes
`SwiftPerformance.measurement.json`, adding the exact Markdown hashes for baseline
preparation. No expectations or budgets are sent to the Swift adapter.
All generated evidence stays below ignored `artifacts`.

## Baseline review and refresh

Three independent process runs establish the baseline. Time references are the
median of the three process medians; allocation references and allocation counts are the largest values
observed in any sample. `run.allocations` additionally guards the number of
allocation events, including a hypothetical zero-byte request. Time tolerance is 25%, with a 0.05 ms absolute floor
(divided by iteration count for per-invocation values). Nonzero allocation budgets
allow 5%, rounded upward; zero remains exactly zero. Bounds are explicit in Markdown.

```bash
./scripts/test-swift-performance.sh --calibrate artifacts/swift/calibration-1
./scripts/test-swift-performance.sh --calibrate artifacts/swift/calibration-2
./scripts/test-swift-performance.sh --calibrate artifacts/swift/calibration-3
python3 scripts/prepare-swift-performance-baseline.py \
  artifacts/swift/calibration-1/SwiftPerformance.measurement.json \
  artifacts/swift/calibration-2/SwiftPerformance.measurement.json \
  artifacts/swift/calibration-3/SwiftPerformance.measurement.json
```

Calibration records evidence; it is not a regression pass. The preparation script
verifies matching source hashes and environments and writes reviewable
`*.received.md` candidates under `artifacts/swift/performance-baseline`. It never
edits the corpus. Inspect unexplained increases, review the candidate diff, then
copy approved profile changes into the original Markdown. Re-run regression
verification in a fresh process. A zero-dispatch target cannot be relaxed by the
preparation script.

All sixteen warmed dispatch cases still measure **zero bytes and zero allocations**.
The 2026-10-14 refresh compares the checked-in references with three fresh
process measurements (each containing five samples):

| Swift workload (1,000 invocations) | Run time, old → new (ms) | Requested run bytes, old → new |
| --- | ---: | ---: |
| Arithmetic | 1.918416 → 0.794375 | 192000 → 128000 |
| Range/select | 28.8175 → 8.206708 | 16641000 → 7988000 |
| Record construction/casts | 2.791708 → 1.347667 | 2984000 → 416000 |
| Filter/select/sum | 11.859583 → 3.283125 | 2465000 → 1380000 |
| Mixed pipelines/control/messages | 426.603 → 63.067334 | 4333000 → 4124000 |

These are comparisons with historical corpus references, not an isolated
before/after attribution to the latest commit or a cross-language ranking.
No run-allocation count increased. Range/select loading grows from 13544 to
13670 requested bytes (+126 B, 0.93%). Mixed-workload compilation grows from
864263 to 875838 bytes (+11575 B, 1.34%). These are load/compile costs, not
per-invocation VM costs. Exact causality was not isolated; their existing upper
bounds remain 14222 and 907477 bytes respectively.

Evidence is retained under `artifacts/swift/performance-refresh-{1,2,3}`;
reviewed candidates under `artifacts/swift/performance-refresh-candidates`;
fresh verification under `artifacts/swift/performance-after-refresh`.

### Follow-up calibration after loop hoisting and VM consolidation

A second 2026-10-14 refresh uses three independent production Release processes
with five samples per workload. Compared with the preceding references,
requested execution bytes and allocation counts remain unchanged for all 31
workloads; all sixteen warmed dispatch cases still allocate zero bytes and zero
objects. Compilation allocations increase by up to 4.42% (mixed workload:
875838 → 914510 B). Filter/select/sum loading increases from 17578 to 19114 B
(+1536 B, 8.74%). These increases are accepted as compile/load costs; this
comparison does not isolate the VM consolidation from the compiler changes.

The mixed-workload run-time reference changes from 63.067334 to 56.53575 ms
per 1,000 invocations. References use the median of three process medians for
time and the largest observed allocation values. Existing tolerances and exact
zero-allocation requirements remain unchanged; C# references are unaffected.

Evidence: `artifacts/swift/vm-unification-calibration-{1,2,3}`; reviewed candidates:
`artifacts/swift/vm-unification-candidates`; fresh regression verification:
`artifacts/swift/vm-unification-verified`.

### Step 14 refresh after the 0.5.0 feature work

The 2026-12-06 refresh (three production Release processes, five samples each)
replaces 44 references whose calibrated values exceeded their bounds. Every
change was classified against 0.5.0 and the commits since; no `run.elapsed`
reference changed, and all sixteen warmed dispatch cases still allocate zero
bytes and zero objects.

| Metric | Cases | Change | Classification |
| --- | ---: | --- | --- |
| `program-load.allocated` | 28 | +12 % to +43 % (about +3 to +4.3 KB per Program) | Feature cost: linked store, handle, network and change-tracking tables added between 0.5.0 and step 13; bisected over the merged features, no single regressing commit |
| `compile.allocated` | 12 | +8.7 % to +18.8 % | Feature cost of the same compiler passes (store/handle validation, schema-aware lowering) |
| `run.allocated`, `run.per-invoke-allocated` (case-0001) | 2 | 128 → 136 B per invocation | Wrong budget: 0.5.0 measures the same value |
| `run.allocated`, `run.per-invoke-allocated` (record-fields) | 2 | 432 → 456 B per invocation | Handle-key reference in every Map/Record payload (`f886f92e2`); its second added word (`textCount`) is now derived, which halved the regression |

Evidence: `artifacts/perf14/cal-{1,2,3}`; reviewed candidates:
`artifacts/swift/performance-baseline`. The new compute (case-0006) and host data
read (case-0007) references come from the same profile.

### Step 15 ratchet

The 2026-12-07 calibration (three production Release processes, five samples each, `artifacts/perf15/cal-{1,2,3}`)
follows the reference-counting changes of step 15
([report, section 7](../../docs/development/HostDataReadPerformance.md#7-step-15-reference-counting-and-short-lived-objects)).
Only references that measured lower were taken from the candidates (167 metrics); every higher measurement kept its
existing reference and bound, so no budget was relaxed. A calibration of the step 14 commit (`artifacts/perf15/cal-base`)
measures the same allocations as step 15, so the lowered allocation references catch up with earlier commits:

| Workload | `run.per-invoke-allocated`, old → new (B) | `run.elapsed`, step 14 → step 15 (ms) |
| --- | ---: | ---: |
| Range/select (case-0002) | 7988 → 7768 | 8.68 → 7.10 |
| Record construction/casts (case-0003) | 416 → 408 | 1.50 → 1.39 |
| Filter/select/sum (case-0004) | 1380 → 1136 | 3.23 → 3.00 |
| Mixed pipelines/control/messages (case-0005) | 4124 → 2234 | 53.72 → 48.96 |
| Compute (case-0006, 20 invocations) | 4607322 → 4507482 | 248.0 → 210.7 |
| Host data reads (case-0007) | 63793 → 63313 | 112.9 → 108.0 |
| Map lookup | unchanged | 14.58 → 10.39 |

The text-conversion casts also lose one counted allocation per invocation against their old references. Compile and
load references fall with them (for example case-0001 compilation 166707 → 128312 B). All sixteen warmed dispatch
cases still allocate zero bytes and zero objects.

Performance measurements use the production Release build made by
`scripts/test-swift-performance.sh`. Run that script after `swift test`, rather
than measuring its existing executable: a Release test build uses
`-enable-testing`, which exposes internal storage and changes Swift's optimization
of runtime access checks. Its timing is not comparable to this production profile.
