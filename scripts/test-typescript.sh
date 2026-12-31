#!/bin/sh
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
#
# Builds and verifies the TypeScript port: installs the pinned dev dependencies (`npm ci`, or the existing
# node_modules unless --ci), checks the generated unit table, compiles with `tsc -b` below artifacts/typescript, runs
# the node:test unit tests, stages the npm packages without publishing (scripts/stage-typescript-packages.py) and runs the
# shared valueApi, messageApi, networkApi and schemaApi corpus with the Node adapter.
# The networkApi replay and the schemaApi codec cases need .NET 10: the C# fixture exporter records the server side of
# each networkApi case below artifacts/typescript/network-fixtures (scripts/prepare-network-fixtures.py selects the
# cases) and writes the generation layout of each schemaApi codec case below artifacts/typescript/schema-fixtures
# (scripts/prepare-schema-fixtures.py). A runner exit of 3 passes only when every case that did not pass is a skip for a
# capability the client deliberately lacks (literal-parsing, external-values, network-datagram, network-encryption,
# network-client-stores, extension-check, external-declarations, message-check, and schema-api for the schemaApi cases outside the codec of schema-values); the server-end and
# resume cases run against recorded C# server ends.
# A static store test reads the checked-in store export with generated models, and model tests pin optional and
# required Lists, fixed Lists filled with their defaults, date and time values and the generated client of a network with several views. Finally it measures the min+gzip sizes of the runtime bundle, of runtime and network client bundled
# together, of runtime and the static store, of runtime with the encoder entry point, of runtime with the time entry point, of runtime, network client and lease
# view and of runtime, network client and encoder, and fails when the runtime exceeds 32,768 bytes (32 KiB), runtime and network client exceed 62,464 bytes
# (61 KiB) or runtime, network client and encoder exceed 67,584 bytes (66 KiB).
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

# Each step's wall time; the table goes to stderr and artifacts/typescript/latest-logs/test-typescript-timing.txt.
. "$root/scripts/step-timing.sh"
ges_timing_start "$root" typescript test-typescript

cd "$workspace"
if [ "$fresh" = 1 ] || [ ! -d node_modules/typescript ] || [ ! -d node_modules/esbuild ]; then
    ges_step "npm ci" npm ci --no-audit --no-fund
fi

ges_step "python3 generate-typescript-units.py --check" python3 "$root/scripts/generate-typescript-units.py" --check
ges_step "tsc -b" npx --no-install tsc -b
# The compiled output lies outside the workspace; mark it as ES modules for Node and resolve the package names.
ges_step "node link-output.mjs" node scripts/link-output.mjs

ges_step "node --test runtime and network" node --test "$output"/packages/runtime/tests/*.test.js "$output"/packages/network/tests/*.test.js

# Stage the two npm packages (version, contents of `npm pack --dry-run`, imports, a consumer by package name); never
# publishes.
ges_step "python3 stage-typescript-packages.py" python3 "$root/scripts/stage-typescript-packages.py"

# The static store with generated models reads the export of conformance/fixtures/StoreExport, which
# compare-store-export.py keeps current. Generated code imports the package names, so this test has its own tsconfig that
# maps them to the sources; esbuild bundles it into one module with one copy of the runtime.
ges_step "tsc -p model tests" npx --no-install tsc -p packages/network/tests/model/tsconfig.json
ges_step "esbuild static-store-model test" "$workspace/node_modules/.bin/esbuild" packages/network/tests/model/static-store-model.test.ts --bundle --platform=node --format=esm \
    --target=es2022 --tsconfig=packages/network/tests/model/tsconfig.json --log-level=warning \
    --outfile="$output/model-tests/static-store-model.test.mjs"
ges_step "node static-store-model test" node "$output/model-tests/static-store-model.test.mjs" "$root/conformance/fixtures/StoreExport/export.json"
# Optional Lists of generated models stay absent unless given; required ones start empty.
ges_step "esbuild optional-list-model test" "$workspace/node_modules/.bin/esbuild" packages/network/tests/model/optional-list-model.test.ts --bundle --platform=node --format=esm \
    --target=es2022 --tsconfig=packages/network/tests/model/tsconfig.json --log-level=warning \
    --outfile="$output/model-tests/optional-list-model.test.mjs"
ges_step "node optional-list-model test" node "$output/model-tests/optional-list-model.test.mjs"
# A fixed List that a value leaves out is filled with its default, a tag default too.
ges_step "esbuild fills-model test" "$workspace/node_modules/.bin/esbuild" packages/network/tests/model/fills-model.test.ts --bundle --platform=node --format=esm \
    --target=es2022 --tsconfig=packages/network/tests/model/tsconfig.json --log-level=warning \
    --outfile="$output/model-tests/fills-model.test.mjs"
ges_step "node fills-model test" node "$output/model-tests/fills-model.test.mjs"
# Ranges per power in meters per watt, read from the bytes the other ports write.
ges_step "esbuild radar-model test" "$workspace/node_modules/.bin/esbuild" packages/network/tests/model/radar-model.test.ts --bundle --platform=node --format=esm \
    --target=es2022 --tsconfig=packages/network/tests/model/tsconfig.json --log-level=warning \
    --outfile="$output/model-tests/radar-model.test.mjs"
ges_step "node radar-model test" node "$output/model-tests/radar-model.test.mjs"
# Date and time values pass over the wire in the bytes of the other ports and convert to GES values.
ges_step "esbuild temporal-model test" "$workspace/node_modules/.bin/esbuild" packages/network/tests/model/temporal-model.test.ts --bundle --platform=node --format=esm \
    --target=es2022 --tsconfig=packages/network/tests/model/tsconfig.json --log-level=warning \
    --outfile="$output/model-tests/temporal-model.test.mjs"
ges_step "node temporal-model test" node "$output/model-tests/temporal-model.test.mjs"
# Failures pass over the wire in the bytes of the other ports and convert to GES values.
ges_step "esbuild failures-model test" "$workspace/node_modules/.bin/esbuild" packages/network/tests/model/failures-model.test.ts --bundle --platform=node --format=esm \
    --target=es2022 --tsconfig=packages/network/tests/model/tsconfig.json --log-level=warning \
    --outfile="$output/model-tests/failures-model.test.mjs"
ges_step "node failures-model test" node "$output/model-tests/failures-model.test.mjs"
# The generated client of a network with several views of a handle type.
ges_step "esbuild network-views test" "$workspace/node_modules/.bin/esbuild" packages/network/tests/model/network-views.test.ts --bundle --platform=node --format=esm \
    --target=es2022 --tsconfig=packages/network/tests/model/tsconfig.json --log-level=warning \
    --outfile="$output/model-tests/network-views.test.mjs"
ges_step "node network-views test" node "$output/model-tests/network-views.test.mjs"

cd "$root"
# Record the C# server of every networkApi case the client runs; expectations stay in the corpus.
ges_step "python3 prepare-network-fixtures.py" python3 scripts/prepare-network-fixtures.py conformance/suites "$output/network-requests.json"
ges_step "dotnet run fixture-exporter --network (Release, build and export)" \
    dotnet run --project implementation/csharp/GameEventScript.Conformance/fixture-exporter \
    --configuration Release -- \
    --network "$output/network-requests.json" "$output/network-fixtures"
ges_step "python3 prepare-network-fixtures.py --check" python3 scripts/prepare-network-fixtures.py --check conformance/suites "$output/network-fixtures"
# Write the generation layout of every schemaApi codec case, which the client binds in place of the schema sources.
ges_step "python3 prepare-schema-fixtures.py" python3 scripts/prepare-schema-fixtures.py conformance/suites "$output/schema-requests.json"
ges_step "dotnet run fixture-exporter --schema (no build)" \
    dotnet run --project implementation/csharp/GameEventScript.Conformance/fixture-exporter \
    --configuration Release --no-build -- \
    --schema "$output/schema-requests.json" "$output/schema-fixtures"
ges_step "python3 prepare-schema-fixtures.py --check" python3 scripts/prepare-schema-fixtures.py --check conformance/suites "$output/schema-fixtures"

mkdir -p "$output/conformance"
for kind in valueApi messageApi networkApi schemaApi; do
    report="$output/conformance/$kind.json"
    status=0
    ges_step "python3 conformance runner --kind $kind" python3 conformance/runner/main.py run --kind "$kind" --output "$report" \
        --adapter node "$output/conformance-adapter/src/main.js" || status=$?
    case "$status" in
        0) ;;
        3)
            ges_step "python3 check $kind skips" python3 - "$report" <<'EOF'
import json
import sys

ALLOWED = {'literal-parsing', 'external-values', 'lazy-records', 'message-derivation', 'extension-check', 'external-declarations', 'message-check', 'network-datagram', 'network-encryption', 'network-client-stores', 'network-id-spelling', 'schema-api'}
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

# Size budgets in bytes min+gzip (gzip -9): the runtime alone, runtime with the network client, which a browser game
# loads, and both with the encoder entry point, which a client that sends records or change bases adds. Exceeding one
# fails; each report shows the remaining headroom. The client budgets grew by 2 KiB each with reconnecting (the policy,
# the suspended state, the new-session reset of queues, numbering and caches and the end's attempt schedule), which
# every networked client needs and which cannot live in a separate entry point because the client end drives it. The
# client budget grew by 1 KiB with the views of a handle type, which the connection's store lookups and subscriptions read.
# All three grew by 2 KiB with the date and time values (their classes, canonical text, JSON and schema values), which every
# client that receives them decodes; their full reader and arithmetic live in the entry point @gameeventscript/runtime/time.
# The client budget grew by another 2 KiB at the 0.7.0 release, which left it 9 bytes of headroom, so fixes after the
# release do not each need a budget decision.
runtime_budget=32768
client_budget=62464
sending_budget=67584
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
ges_step "esbuild runtime bundle" "$workspace/node_modules/.bin/esbuild" "$workspace/packages/runtime/src/index.ts" --bundle --minify --format=esm \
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
ges_step "esbuild runtime and network bundle" "$workspace/node_modules/.bin/esbuild" "$combined" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime and network bundle" "$bundle" "$client_budget"
static="$output/bundle/runtime-static-store.ts"
printf 'export * from "%s";\nexport { GesStaticStore, GesStoreError } from "%s";\n' "$workspace/packages/runtime/src/index.js" "$workspace/packages/network/src/index.js" > "$static"
bundle="$output/bundle/runtime-static-store.min.js"
ges_step "esbuild runtime and static store bundle" "$workspace/node_modules/.bin/esbuild" "$static" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime and static store bundle" "$bundle"
# The encoder is an entry point of its own (@gameeventscript/runtime/encode), which a client that only receives does not
# bundle; it is measured with the runtime it builds on.
encoder="$output/bundle/runtime-encode.ts"
printf 'export * from "%s";\nexport * from "%s";\n' "$workspace/packages/runtime/src/index.js" "$workspace/packages/runtime/src/encode.js" > "$encoder"
bundle="$output/bundle/runtime-encode.min.js"
ges_step "esbuild runtime and encoder bundle" "$workspace/node_modules/.bin/esbuild" "$encoder" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime and encoder bundle" "$bundle"
# So are the handle ids (@gameeventscript/runtime/handle-id), which only clients with ids of several values bundle.
identifying="$output/bundle/runtime-handle-id.ts"
printf 'export * from "%s";\nexport * from "%s";\n' "$workspace/packages/runtime/src/index.js" "$workspace/packages/runtime/src/handle-id.js" > "$identifying"
bundle="$output/bundle/runtime-handle-id.min.js"
ges_step "esbuild runtime and handle id bundle" "$workspace/node_modules/.bin/esbuild" "$identifying" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime and handle id bundle" "$bundle"
# So are the full date and time reader and arithmetic (@gameeventscript/runtime/time).
timing="$output/bundle/runtime-time.ts"
printf 'export * from "%s";\nexport * from "%s";\n' "$workspace/packages/runtime/src/index.js" "$workspace/packages/runtime/src/time.js" > "$timing"
bundle="$output/bundle/runtime-time.min.js"
ges_step "esbuild runtime and time bundle" "$workspace/node_modules/.bin/esbuild" "$timing" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime and time bundle" "$bundle"
# So is the lease view (@gameeventscript/network/lease), measured with the runtime and the network client it builds on.
leasing="$output/bundle/runtime-network-lease.ts"
printf 'export * from "%s";\nexport * from "%s";\nexport * from "%s";\n' "$workspace/packages/runtime/src/index.js" "$client" "$workspace/packages/network/src/lease.js" > "$leasing"
bundle="$output/bundle/runtime-network-lease.min.js"
ges_step "esbuild runtime, network and lease view bundle" "$workspace/node_modules/.bin/esbuild" "$leasing" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime, network and lease view bundle" "$bundle"
# A client that sends records or change requests with bases bundles the encoder beside runtime and network client.
sending="$output/bundle/runtime-network-encode.ts"
printf 'export * from "%s";\nexport * from "%s";\nexport * from "%s";\n' "$workspace/packages/runtime/src/index.js" "$client" "$workspace/packages/runtime/src/encode.js" > "$sending"
bundle="$output/bundle/runtime-network-encode.min.js"
ges_step "esbuild runtime, network and encoder bundle" "$workspace/node_modules/.bin/esbuild" "$sending" --bundle --minify --format=esm \
    --target=es2022 --log-level=warning --outfile="$bundle"
measure "Runtime, network and encoder bundle" "$bundle" "$sending_budget"
