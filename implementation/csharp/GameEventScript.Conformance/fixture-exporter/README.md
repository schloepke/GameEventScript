<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Runtime fixture exporter

Development-only adapter for checking a runtime port before its own compiler
exists. It compiles source groups from the shared Markdown corpus using the C#
compiler and the existing Conformance external-type catalog. Python parses the
Markdown into source-only JSON requests; the C# exporter has no runner dependency.
It exports no expected messages or execution results.

```bash
python3 scripts/prepare-runtime-fixtures.py conformance/suites artifacts/swift/runtime-fixtures/requests.json
dotnet run --project implementation/csharp/GameEventScript.Conformance/fixture-exporter \
  --configuration Release -- \
  artifacts/swift/runtime-fixtures/requests.json artifacts/swift/runtime-fixtures
```

Outputs must be below an `artifacts` directory. `manifest.tsv` has the header
`GES-RUNTIME-FIXTURES-V1`; subsequent rows contain case ID, Program group ID,
binary filename, binary SHA-256, and complete Markdown-document SHA-256.
Sourceless scenarios use empty Program/binary columns. Compile options and
fixture ProgramVersion come from the Markdown. Equal binaries share a hash name.

Swift verifies the hashes and executes the unchanged Markdown expectations.
A stale manifest fails verification. The output is Runtime evidence using C#
compiler inputs, not evidence of a Swift compiler. Performance cases supply
behavior scenarios only; Swift measurement profiles are separate.

The additional `--number-text <input.json> <output.json>` mode is an executable
adapter for the [bidirectional numeric text gate](../../../../conformance/cross-language/NumberTextRoundtrip.md).
It executes casts in the VM and returns exact numeric identities and formatted
text; its caller writes all temporary inputs and results below `artifacts`.

`--temporal-text <input.json> <output.json>` is the matching adapter for the
[bidirectional date and time text gate](../../../../conformance/cross-language/TemporalTextRoundtrip.md),
used by `scripts/test-temporal-text-roundtrip.py`. It builds each value from its
parts through the public API, writes it with `.iso` and `as :Text` and reads texts
with every temporal cast and `parse strict` in the VM.

`--binary-fuzz <input.txt> <output.txt>` is an executable-only bounded reader
probe used by `scripts/test-binary-reader-fuzz.py`. Each input line is base64
binary data; each output line records controlled rejection or canonical accepted
bytes. Unexpected errors fail the process. See
`conformance/cross-language/BinaryReaderFuzz.md` for limits and reproduction.

`--network <requests.json> <output-directory>` records the server side of the networkApi
cases that `scripts/prepare-network-fixtures.py` selects for the TypeScript client, which
has no server. Each case runs as the C# adapter runs it and again over a recording proxy of
the server and a copy of the network simulator that records its drawn delays; both traces
must be equal. A case with `serverEnd` records the server end: the transport calls reach the
connection of the client's last attempt, which after a resumption carries the resumed session,
the session steps act through the end, and each poll's events are recorded as the C# adapter's
trace lines. Each fixture holds the unchanged case input, the client's generation layout
and the recorded server calls with their client-side arguments and results; `manifest.tsv`
(header `GES-NETWORK-FIXTURES-V1`) lists case ID, file and Markdown-document SHA-256. No
client result is exported. `scripts/test-typescript.sh` runs it.

`--schema <requests.json> <output-directory>` writes the generation layout of the schemaApi
cases that `scripts/prepare-schema-fixtures.py` selects for the TypeScript client, which has no
schema compiler: the codec cases of the `schema-values` capability
([runner](../../../../specs/Conformance/Runner.md#capabilities)). Each fixture holds the unchanged
case input and the layout of its root, bound with the case's parameters, or `null` when the sources
do not bind; `manifest.tsv` (header `GES-SCHEMA-FIXTURES-V1`) lists case ID, file and
Markdown-document SHA-256. No encoding or decoded value is exported. `scripts/test-typescript.sh`
runs it.
