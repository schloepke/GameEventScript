<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# CLI transaction benchmark

[`transaction-benchmark.ges`](transaction-benchmark.ges) measures the commit of `transaction` blocks on existing
entries of an internal store without watchers. It needs no arguments, native extensions, random seed or custom
execution limits. `Main` creates or resets three `@Wave` entries, then 48 `Commit` messages each run 1,024 blocks
that add to one field, add the loop step to a second entry and scale a third, 49,152 commits in all. The last message
checks the final fields and reports:

```text
Benchmark OK: rounds=48, commits=49152, origin=25190400
```

Because `Main` resets the entries, repeated runs on one host compute alike, so the in-process benchmark of both CLIs
applies (see [In-process benchmark](../../implementation/csharp/GameEventScript.Tool/README.md#in-process-benchmark)):

```sh
dotnet ges bench examples/transaction-benchmark/transaction-benchmark.gesb
ges bench examples/transaction-benchmark/transaction-benchmark.gesb
python3 scripts/bench-compare.py examples/transaction-benchmark/transaction-benchmark.ges
```

Both CLIs must report the same checksum. The checked-in `.gesb` is the C# compilation without debug information,
which `scripts/compare-compiler-output.py` keeps current. The allocation-free steady state of a commit is a separate
native test in each port.
