#!/bin/sh
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
#
# Builds and verifies the TypeScript port without .NET or Swift: installs the pinned dev dependencies (`npm ci`, or the
# existing node_modules unless --ci), checks the generated unit table, compiles with `tsc -b` below
# artifacts/typescript, runs the node:test unit tests and runs the shared valueApi and messageApi corpus with the Node
# adapter. A runner exit of 3 passes only when every case that did not pass is a skip for an optional capability the
# client runtime deliberately lacks (literal-parsing, external-values). Finally it reports the min+gzip size of the
# runtime bundle.
set -eu

root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
workspace="$root/implementation/typescript"
output="$root/artifacts/typescript"
fresh=0
for argument in "$@"; do
    case "$argument" in
        --ci) fresh=1 ;;
        *) echo "usage: $0 [--ci]" >&2; exit 2 ;;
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

node --test "$output"/packages/runtime/tests/*.test.js

cd "$root"
mkdir -p "$output/conformance"
for kind in valueApi messageApi; do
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

ALLOWED = {'literal-parsing', 'external-values'}
report = json.load(open(sys.argv[1], encoding='utf-8'))
unexpected = [case for case in report['cases'] if case['status'] != 'passed'
              and not (case['status'] == 'skipped' and case.get('missingCapabilities') and set(case['missingCapabilities']) <= ALLOWED)]
for case in unexpected:
    print(f"{case['id']}: {case['status']} {case.get('code')}", file=sys.stderr)
skipped = sum(case['status'] == 'skipped' for case in report['cases'])
print(f"{report['summary']['passed']} passed, {skipped} skipped for literal-parsing or external-values")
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
