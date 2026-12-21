<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Cross-language date and time text roundtrip gate

This is an integration verification guide, not a separate language contract.
The oracle is the text contract in [Date and time](../../specs/Semantics/Time.md#text-forms).
Portable behavior cases remain authored in shared Markdown; this additional
gate tests the actual exchange of written date and time text between two implementations.

Run from the repository root with .NET 10, Swift and Python 3.10 or later:

```bash
python3 scripts/test-temporal-text-roundtrip.py
```

The script builds the C# fixture-exporter adapter and Swift Conformance tool in
Release. `--skip-build` reuses already-built adapters; `scripts/test-swift.sh`
uses that option after its builds. `--self-test` qualifies the oracle on fixed
points of the specification and the comparators without any adapter.
`--typescript` adds the TypeScript client as a third party, exchanging in every
direction between the three; it needs Node.js and the adapter that
`scripts/test-typescript.sh` builds (which the option runs unless `--skip-build`
is given). The client has no compiler or literal parsing: it builds each value
through its constructors, writes `toString()` and the `GesValue` text, and reads
with the readers of `@gameeventscript/runtime/time` instead of the casts, so its
answers have no `parse strict` result.

## Inputs and checks

A fixed SplitMix64 stream with seed `47455354494d4521` draws 1,024 values of each
type from its whole range, Durations with every combination of nonzero parts and
both signs. Explicit edge inputs include the first and last day of the range, the
days around 1970-01-01, a leap day, ISO week-year boundaries, a week 53, the first
and last millisecond of a day and Durations at their bounds. Whole seconds and
minutes exercise the shorter written times.

Each value crosses the adapter boundary as its parts (day count, hour, minute,
week year and week, year and month, Duration parts) and is built through the
public API. Each adapter compiles a small handler with its native compiler and
executes `.iso`, `as :Text`, every temporal cast and `parse strict` in its VM.

- **Writing**: the written text must equal the one the harness computes with
  Python's proleptic Gregorian calendar and ISO weeks, and `as :Text` must be its
  constructor form.
- **Exchange**: the harness gives C#-written text to Swift and Swift-written text
  to C#. Exactly the cast of the written type must recover the identical count
  (or the three Duration parts); every other cast must give `nothing`, and
  `parse strict` of the constructor form must recover the same value.
- **Other forms**: each adapter also reads basic, week and ordinal dates, comma
  fractions, Instants at several offsets and Durations with weeks, unfolded years
  and fractional seconds, which the harness writes independently.
- **Invalid texts**: mixed forms, lowercase designators, `24:00`, leap seconds,
  `-00:00`, days and weeks a year lacks, out-of-bound Durations and similar texts
  must give `nothing` for every cast.

Negative controls require each adapter run to detect a changed count, a changed
kind, a Duration whose parts differ (`P1Y` is not one month, `P2W` not two days),
a changed time and an invalid day, and the write comparator to reject a changed
count, text or type.

## Artifacts

Inputs, both implementations' outputs, failure details and `summary.json` live in
`artifacts/swift/temporal-text-roundtrip`. CI uploads this directory with the
Conformance reports. Any mismatch, missing response, adapter failure or timeout
fails the gate. A success summary is written only after both directions, the
other forms, the invalid texts and the negative controls pass.

The development adapters accept `--temporal-text <input.json> <output.json>`.
They belong to executable verification tooling, not the portable libraries or
user-facing CLI.
