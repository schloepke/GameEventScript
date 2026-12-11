#!/bin/sh
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
#
# Builds and verifies the TypeScript port: installs the pinned dev dependencies (`npm ci`, or the existing
# node_modules unless --ci), checks the generated unit table, compiles with `tsc -b` below artifacts/typescript, runs
# the node:test unit tests, stages the npm packages without publishing (scripts/stage-typescript-packages.py) and runs the
# shared valueApi, messageApi and networkApi corpus with the Node adapter.
# The networkApi replay needs .NET 10: the C# fixture exporter records the server side of each case below
# artifacts/typescript/network-fixtures (scripts/prepare-network-fixtures.py selects the cases). A runner exit of 3
# passes only when every case that did not pass is a skip for an optional capability the client deliberately lacks
# (literal-parsing, external-values, network-datagram, network-encryption, network-client-stores, network-server-end). A static store test
# reads the checked-in store export with generated models, and a model test pins optional and required Lists. Finally it measures the min+gzip sizes of the runtime bundle, of
# runtime and network client bundled together, and of runtime and the static store, and fails when the runtime exceeds
# 28,672 bytes (28 KiB) or runtime and network client exceed 51,200 bytes (50 KiB).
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
# The compiled output lies outside the workspace; mark it as ES modules for Node and resolve the package names.
node scripts/link-output.mjs

node --test "$output"/packages/runtime/tests/*.test.js "$output"/packages/network/tests/*.test.js

# Stage the two npm packages (version, contents of `npm pack --dry-run`, imports, a consumer by package name); never
# publishes.
python3 "$root/scripts/stage-typescript-packages.py"

# The static store with generated models reads the export of conformance/fixtures/StoreExport, which
# compare-store-export.py keeps current. Generated code imports the package names, so this test has its own tsconfig that
# maps them to the sources; esbuild bundles it into one module with one copy of the runtime.
npx --no-install tsc -p packages/network/tests/model/tsconfig.json
"$workspace/node_modules/.bin/esbuild" packages/network/tests/model/static-store-model.test.ts --bundle --platform=node --format=esm \
    --target=es2022 --tsconfig=packages/network/tests/model/tsconfig.json --log-level=warning \
    --outfile="$output/model-tests/static-store-model.test.mjs"
node "$output/model-tests/static-store-model.test.mjs" "$root/conformance/fixtures/StoreExport/export.json"
# Optional Lists of generated models stay absent unless given; required ones start empty.
"$workspace/node_modules/.bin/esbuild" packages/network/tests/model/optional-list-model.test.ts --bundle --platform=node --format=esm \
    --target=es2022 --tsconfig=packages/network/tests/model/tsconfig.json --log-level=warning \
    --outfile="$output/model-tests/optional-list-model.test.mjs"
node "$output/model-tests/optional-list-model.test.mjs"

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

ALLOWED = {'literal-parsing', 'external-values', 'network-datagram', 'network-encryption', 'network-client-stores', 'network-server-end'}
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

# Size budgets in bytes min+gzip (gzip -9): the runtime alone, and runtime with the network client, which a browser
# game loads. Exceeding one fails; each report shows the remaining headroom.
runtime_budget=28672
client_budget=51200
measure() {
    # measure <label> <bundle> [budget]
    minified=$(wc -c < "$2" | tr -d ' ')
    gzipped=$(gzip -9 -c "$2" | wc -c | tr -d ' ')
    if [ -z "${3:-}" ]; then
        echo "$1: $minified bytes minified, $gzipped bytes min+gzip"
    elif [ "$gzipped" -gt "$3" ]; then
        echo "$1: $minified bytes minified, $gzipped bytes min+gzip exceeds the budget of $3 bytes by $((gzipped - $3))" >&2
        exit 1
    else
        echo "$1: $minified bytes minified, $gzipped bytes min+gzip (budget $3, headroom $(($3 - gzipped)))"
    fi
}

bundle="$output/bundle/runtime.min.js"
"$workspace/node_modules/.bin/esbuild" "$workspace/packages/runtime/src/index.ts" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime bundle" "$bundle" "$runtime_budget"
# The network package re-exports nothing of the runtime; bundling both entry points through one module measures them
# together, with the runtime code they share counted once. The network client is the network index without the static
# store, which a client that imports only the connection tree-shakes away; the static store is measured on its own.
combined="$output/bundle/runtime-network.ts"
client="$output/bundle/network-client.ts"
grep -v 'static-store\.js' "$workspace/packages/network/src/index.ts" | sed "s#\"\./#\"$workspace/packages/network/src/#" > "$client"
printf 'export * from "%s";\nexport * from "%s";\n' "$workspace/packages/runtime/src/index.js" "$client" > "$combined"
bundle="$output/bundle/runtime-network.min.js"
"$workspace/node_modules/.bin/esbuild" "$combined" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime and network bundle" "$bundle" "$client_budget"
static="$output/bundle/runtime-static-store.ts"
printf 'export * from "%s";\nexport { GesStaticStore, GesStoreError } from "%s";\n' "$workspace/packages/runtime/src/index.js" "$workspace/packages/network/src/index.js" > "$static"
bundle="$output/bundle/runtime-static-store.min.js"
"$workspace/node_modules/.bin/esbuild" "$static" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime and static store bundle" "$bundle"
