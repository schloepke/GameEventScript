#!/bin/sh
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
#
# Builds and verifies the TypeScript port: installs the pinned dev dependencies (`npm ci`, or the existing
# node_modules unless --ci), checks the generated unit table, compiles with `tsc -b` below artifacts/typescript, runs
# the node:test unit tests and runs the shared valueApi, messageApi and networkApi corpus with the Node adapter.
# The networkApi replay needs .NET 10: the C# fixture exporter records the server side of each case below
# artifacts/typescript/network-fixtures (scripts/prepare-network-fixtures.py selects the cases). A runner exit of 3
# passes only when every case that did not pass is a skip for an optional capability the client deliberately lacks
# (literal-parsing, external-values, network-datagram, network-encryption, network-client-stores). Finally it reports the
# min+gzip sizes of the runtime bundle and of runtime and network bundled together.
set -eu

root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
workspace="$root/implementation/typescript"
output="$root/artifacts/typescript"
fresh=0
for argument in "$@"; do
    case "$argument" in
        --ci) fresh=1 ;;
        *) echo "usage: $0 [--ci]   (needs Node.js, Python 3 and .NET 10 for the network fixtures)" >&2; exit 2 ;;
    esac
done

cd "$workspace"
if [ "$fresh" = 1 ] || [ ! -d node_modules/typescript ] || [ ! -d node_modules/esbuild ]; then
    npm ci --no-audit --no-fund
fi

python3 "$root/scripts/generate-typescript-units.py" --check
npx --no-install tsc -b
# The compiled output lies outside the workspace; mark it as ES modules for Node.
printf '{"type":"module"}\n' > "$output/package.json"

node --test "$output"/packages/runtime/tests/*.test.js "$output"/packages/network/tests/*.test.js

cd "$root"
# Record the C# server of every networkApi case the client runs; expectations stay in the corpus.
python3 scripts/prepare-network-fixtures.py conformance/suites "$output/network-requests.json"
dotnet run --project implementation/csharp/GameEventScript.Conformance/fixture-exporter \
    --configuration Release --artifacts-path "$root/artifacts/typescript/csharp-exporter" -- \
    --network "$output/network-requests.json" "$output/network-fixtures"
python3 scripts/prepare-network-fixtures.py --check conformance/suites "$output/network-fixtures"

mkdir -p "$output/conformance"
for kind in valueApi messageApi networkApi; do
    report="$output/conformance/$kind.json"
    status=0
    python3 conformance/runner/main.py run --kind "$kind" --output "$report" \
        --adapter node "$output/conformance-adapter/src/main.js" || status=$?
    case "$status" in
        0) ;;
        3)
            python3 - "$report" <<'EOF'
import json
import sys

ALLOWED = {'literal-parsing', 'external-values', 'network-datagram', 'network-encryption', 'network-client-stores'}
report = json.load(open(sys.argv[1], encoding='utf-8'))
unexpected = [case for case in report['cases'] if case['status'] != 'passed'
              and not (case['status'] == 'skipped' and case.get('missingCapabilities') and set(case['missingCapabilities']) <= ALLOWED)]
for case in unexpected:
    print(f"{case['id']}: {case['status']} {case.get('code')}", file=sys.stderr)
skipped = [case for case in report['cases'] if case['status'] == 'skipped']
counts = {}
for case in skipped:
    for capability in case.get('missingCapabilities') or []:
        counts[capability] = counts.get(capability, 0) + 1
detail = ', '.join(f'{capability} {count}' for capability, count in sorted(counts.items()))
print(f"{report['summary']['passed']} passed, {len(skipped)} skipped for capabilities the client lacks" + (f" ({detail})" if detail else ""))
sys.exit(1 if unexpected else 0)
EOF
            ;;
        *) echo "TypeScript $kind Conformance failed (runner exit $status); see $report" >&2; exit 1 ;;
    esac
done

bundle="$output/bundle/runtime.min.js"
"$workspace/node_modules/.bin/esbuild" "$workspace/packages/runtime/src/index.ts" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
echo "Runtime bundle: $(wc -c < "$bundle" | tr -d ' ') bytes minified, $(gzip -9 -c "$bundle" | wc -c | tr -d ' ') bytes min+gzip"
# The network package re-exports nothing of the runtime; bundling both entry points through one module measures them
# together, with the runtime code they share counted once.
combined="$output/bundle/runtime-network.ts"
printf 'export * from "%s";\nexport * from "%s";\n' "$workspace/packages/runtime/src/index.js" "$workspace/packages/network/src/index.js" > "$combined"
bundle="$output/bundle/runtime-network.min.js"
"$workspace/node_modules/.bin/esbuild" "$combined" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
echo "Runtime and network bundle: $(wc -c < "$bundle" | tr -d ' ') bytes minified, $(gzip -9 -c "$bundle" | wc -c | tr -d ' ') bytes min+gzip"
