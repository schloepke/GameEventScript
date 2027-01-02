#!/usr/bin/env bash
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

set -euo pipefail

ges_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
ges_scratch="$ges_root/artifacts/swift/conformance"
# The Debug packages share one scratch path, so Syntax, Runtime, Compiler and swift-syntax compile once for all of them.
# Each package resolves only from its Package.resolved: automatic resolution would remove the other packages' checkouts
# (swift-syntax, swift-nio) and rebuild them on every switch.
ges_packages="$ges_root/artifacts/swift/packages"
ges_cli="$ges_packages/debug/ges"
ges_csharp_cli="$ges_root/artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"

# Without an argument both parts run in parallel, as the two Swift CI jobs do:
# - packages: the Debug package and CLI tests and the cross-port checks that need only the two CLIs;
# - conformance: the Release Conformance adapter, the shared corpus and the cross-port checks that need the adapters.
# Unit-test packages build in Debug, which compiles several times faster and checks overflow and exclusivity at run time;
# the Conformance package, whose adapter runs the shared corpus and the cross-port checks, stays in Release; only its
# compiler stack-depth test also runs in Debug, in a scratch path of its own, so neither configuration rebuilds the other.
ges_part="${1:-all}"
case "$ges_part" in
    all | packages | conformance) ;;
    *)
        echo "usage: $0 [all|packages|conformance]" >&2
        exit 2
        ;;
esac

# Each step's wall time; the table goes to stderr and artifacts/swift/latest-logs/test-swift-<part>-timing.txt.
. "$ges_root/scripts/step-timing.sh"
ges_timing_start "$ges_root" swift "test-swift-$ges_part"

# In the shared scratch path a package builds only from its Package.resolved, which keeps the other packages' checkouts
# there. Package.resolved is not checked in, so a package that reaches a remote dependency resolves once while its file
# is missing; after a dependency change, `swift package resolve` in the package updates it.
resolve_shared() {
    local package="$ges_root/implementation/swift/$1"
    if [ -f "$package/Package.resolved" ]; then
        return 0
    fi
    if python3 "$ges_root/scripts/swift_packages.py" remote "$package"; then
        ges_step "swift package resolve $1" swift package resolve --package-path "$package" --scratch-path "$ges_packages"
    fi
}

# In Debug, builds a package's products and tests and then runs the tests without building again, so the timing
# separates compilation from testing; `swift test` builds exactly the same products. In Release only `swift test`
# enables testable imports, so `swift build --build-tests` would fail there and the step stays combined.
swift_test() {
    # swift_test <label> <package directory> <scratch directory> <configuration> [test options...]
    local label="$1" package="$2" scratch="$3" configuration="$4"
    shift 4
    local options=(--package-path "$ges_root/implementation/swift/$package" --scratch-path "$scratch"
        --disable-build-manifest-caching --configuration "$configuration")
    if [ "$scratch" = "$ges_packages" ]; then
        resolve_shared "$package"
        options+=(--disable-automatic-resolution)
    fi
    if [ "$configuration" = debug ]; then
        ges_step "swift build $label (debug, tests)" swift build "${options[@]}" --build-tests
        ges_step "swift test $label (debug)" swift test "${options[@]}" --skip-build "$@"
    else
        ges_step "swift test $label ($configuration, build and test)" swift test "${options[@]}" "$@"
    fi
}

# Both CLIs; in a parallel run the shared steps build them once before the parts start, and the parts only run them.
build_clis() {
    if [ -n "${GES_SWIFT_CLIS_BUILT:-}" ]; then
        return 0
    fi
    ges_step "swift build Tool (debug, ges)" swift build --package-path "$ges_root/implementation/swift/GameEventScriptTool" \
        --scratch-path "$ges_packages" --disable-build-manifest-caching --disable-automatic-resolution --configuration debug --product ges
    ges_step "dotnet build Tool (Release)" dotnet build "$ges_root/implementation/csharp/GameEventScript.Tool/src/GameEventScript.Tool.csproj" --configuration Release
}

# The generated-schema checks compile TypeScript with the workspace's pinned tools, which `npm ci` installs.
install_typescript_tools() {
    local tools="$ges_root/implementation/typescript/node_modules/.bin"
    if [ ! -x "$tools/tsc" ] || [ ! -x "$tools/esbuild" ]; then
        ges_step "npm ci (TypeScript tools)" npm ci --prefix "$ges_root/implementation/typescript" --no-fund --no-audit
    fi
}

run_packages() {
    export GES_TIMING_GROUP=packages
    install_typescript_tools
    swift_test Syntax GameEventScriptSyntax "$ges_packages" debug
    swift_test Editing GameEventScriptEditing "$ges_packages" debug
    swift_test SwiftBridge GameEventScriptSwiftBridge "$ges_packages" debug
    swift_test Generator GameEventScriptGenerator "$ges_packages" debug
    swift_test Network GameEventScriptNetwork "$ges_packages" debug
    swift_test NetworkSockets GameEventScriptNetworkSockets "$ges_packages" debug
    "$ges_root/scripts/test-swift-tool.sh" # times its own steps
    ges_step "python3 verify-swift-bytecode.py" python3 "$ges_root/scripts/verify-swift-bytecode.py"
    ges_step "python3 verify-swift-parser-tokens.py" python3 "$ges_root/scripts/verify-swift-parser-tokens.py"
    ges_step "python3 test-swift-parser-tokens.py" python3 "$ges_root/scripts/test-swift-parser-tokens.py"
    ges_step "python3 verify-swift-portable-imports.py" python3 "$ges_root/scripts/verify-swift-portable-imports.py"
    ges_step "python3 test-swift-portable-imports.py" python3 "$ges_root/scripts/test-swift-portable-imports.py"

    build_clis
    ges_step "python3 test-cli-bench.py (both CLIs)" python3 "$ges_root/scripts/test-cli-bench.py" --swift "$ges_cli" --csharp "$ges_csharp_cli"
    ges_step "python3 test-cli-build.py --self-test" python3 "$ges_root/scripts/test-cli-build.py" --self-test
    ges_step "python3 test-cli-build.py (both CLIs)" python3 "$ges_root/scripts/test-cli-build.py" --swift "$ges_cli" --csharp "$ges_csharp_cli"
    ges_step "python3 test-cli-format.py (both CLIs)" python3 "$ges_root/scripts/test-cli-format.py" --self-test --swift "$ges_cli" --csharp "$ges_csharp_cli"
    ges_step "python3 test-compiler-output-controls.py" python3 "$ges_root/scripts/test-compiler-output-controls.py"
    ges_step "python3 compare-compiler-output.py --mutants 1500 --limits" python3 "$ges_root/scripts/compare-compiler-output.py" --mutants 1500 --limits
    ges_step "python3 compare-schema-generation.py --self-test" python3 "$ges_root/scripts/compare-schema-generation.py" --self-test
    ges_step "python3 compare-schema-generation.py" python3 "$ges_root/scripts/compare-schema-generation.py"
    ges_step "python3 compare-store-export.py --self-test" python3 "$ges_root/scripts/compare-store-export.py" --self-test
    ges_step "python3 compare-store-export.py" python3 "$ges_root/scripts/compare-store-export.py"
    ges_step "python3 test-generated-schemas.py --self-test" python3 "$ges_root/scripts/test-generated-schemas.py" --self-test
    ges_step "python3 test-generated-schemas.py" python3 "$ges_root/scripts/test-generated-schemas.py"
    ges_step "python3 test-computed-fields.py --self-test" python3 "$ges_root/scripts/test-computed-fields.py" --self-test
    ges_step "python3 test-computed-fields.py" python3 "$ges_root/scripts/test-computed-fields.py"
    ges_step "python3 test-network-deflate.py --self-test" python3 "$ges_root/scripts/test-network-deflate.py" --self-test
    ges_step "python3 test-network-deflate.py" python3 "$ges_root/scripts/test-network-deflate.py"
    ges_step "python3 test-network-crypto.py --self-test" python3 "$ges_root/scripts/test-network-crypto.py" --self-test
    ges_step "python3 test-network-crypto.py" python3 "$ges_root/scripts/test-network-crypto.py"
}

run_conformance() {
    export GES_TIMING_GROUP=conformance
    install_typescript_tools
    ges_step "python3 prepare-runtime-fixtures.py" python3 "$ges_root/scripts/prepare-runtime-fixtures.py" "$ges_root/conformance/suites" "$ges_root/artifacts/swift/runtime-fixtures/requests.json"
    # Builds the exporter where the cross-port checks with --skip-build run it (bin/Release/net10.0).
    ges_step "dotnet run fixture-exporter (Release, build and export)" dotnet run --project "$ges_root/implementation/csharp/GameEventScript.Conformance/fixture-exporter" \
        --configuration Release -- \
        "$ges_root/artifacts/swift/runtime-fixtures/requests.json" "$ges_root/artifacts/swift/runtime-fixtures"

    swift_test Conformance GameEventScriptConformance "$ges_scratch" release
    # Debug frames are several times larger, so the nesting limits and the longest chains of a store must also fit the 512 KB
    # stack there. The topic states assert there that nothing uses a pooled one, and hosts
    # compare kept entry texts and change bases accepted by identity with fresh ones.
    swift_test Conformance GameEventScriptConformance "$ges_root/artifacts/swift/conformance-debug" debug --filter "CompilerStackDepthTests|NetworkTopicSharingTests|StoreChainTests|KeptTextTests|ChangeBaseOriginTests"
    ges_step "python3 conformance runner --kind supported" python3 "$ges_root/conformance/runner/main.py" run --kind supported --omits editing \
        --output "$ges_root/artifacts/swift/conformance-results/ConformanceResults.json" \
        --adapter "$ges_scratch/release/ges-conformance-adapter"
    ges_step "python3 test-performance-correctness.py" python3 "$ges_root/scripts/test-performance-correctness.py" \
        --profile swift-6.4-release-macos27-arm64-m3max \
        --output "$ges_root/artifacts/swift/conformance-results/PerformanceCorrectness.json" \
        --adapter "$ges_scratch/release/ges-conformance-adapter"
    # The hot dispatch loop stays within its size budget, with fetch and accessors inlined.
    ges_step "python3 verify-swift-dispatch.py --self-test" python3 "$ges_root/scripts/verify-swift-dispatch.py" --self-test
    ges_step "python3 verify-swift-dispatch.py" python3 "$ges_root/scripts/verify-swift-dispatch.py" "$ges_scratch/release/ges-conformance-adapter"
    ges_step "python3 test-swift-runtime-controls.py" python3 "$ges_root/scripts/test-swift-runtime-controls.py"
    ges_step "python3 test-swift-runtime.py" python3 "$ges_root/scripts/test-swift-runtime.py"
    ges_step "python3 adapter/tests/test_adapter.py" python3 "$ges_root/implementation/swift/GameEventScriptConformance/adapter/tests/test_adapter.py" --adapter "$ges_scratch/release/ges-conformance-adapter"

    ges_step "python3 test-number-text-roundtrip.py --skip-build" python3 "$ges_root/scripts/test-number-text-roundtrip.py" --skip-build

    ges_step "python3 test-temporal-text-roundtrip.py --self-test" python3 "$ges_root/scripts/test-temporal-text-roundtrip.py" --self-test
    ges_step "python3 test-temporal-text-roundtrip.py --skip-build" python3 "$ges_root/scripts/test-temporal-text-roundtrip.py" --skip-build

    ges_step "python3 test-message-json-roundtrip.py --skip-build" python3 "$ges_root/scripts/test-message-json-roundtrip.py" --skip-build

    # Builds the C# Conformance adapter; the Swift adapter is already current, and building it again without testing
    # support would recompile the whole package.
    ges_step "python3 test-document-roundtrip.py --skip-swift-build" python3 "$ges_root/scripts/test-document-roundtrip.py" --skip-swift-build
    ges_step "python3 test-syntax-roundtrip.py --trees csharp --trees swift --mutants 3000 --nesting 4000" python3 "$ges_root/scripts/test-syntax-roundtrip.py" --skip-build --trees csharp --trees swift --mutants 3000 --nesting 4000
    ges_step "python3 test-hidden-findings.py --self-test" python3 "$ges_root/scripts/test-hidden-findings.py" --self-test
    ges_step "python3 test-hidden-findings.py --breaks 10000" python3 "$ges_root/scripts/test-hidden-findings.py" --port csharp --port swift --breaks 10000
    ges_step "python3 test-hidden-findings.py --schemas --breaks 10000" python3 "$ges_root/scripts/test-hidden-findings.py" --schemas --port csharp --port swift --breaks 10000
    ges_step "python3 test-hidden-findings.py --mutants 10000" python3 "$ges_root/scripts/test-hidden-findings.py" --port csharp --port swift --mutants 10000
    ges_step "python3 test-hidden-findings.py --documents --breaks 10000" python3 "$ges_root/scripts/test-hidden-findings.py" --documents --port csharp --port swift --breaks 10000
    ges_step "python3 test-hidden-findings.py --documents --mutants 10000" python3 "$ges_root/scripts/test-hidden-findings.py" --documents --port csharp --port swift --mutants 10000

    ges_step "python3 test-format-roundtrip.py --self-test" python3 "$ges_root/scripts/test-format-roundtrip.py" --self-test
    ges_step "python3 test-format-roundtrip.py --mutants 4000" python3 "$ges_root/scripts/test-format-roundtrip.py" --port csharp --port swift --mutants 4000

    ges_step "python3 test-binary-reader-fuzz-controls.py" python3 "$ges_root/scripts/test-binary-reader-fuzz-controls.py"
    ges_step "python3 test-binary-reader-fuzz.py --skip-build" python3 "$ges_root/scripts/test-binary-reader-fuzz.py" --skip-build

    ges_step "python3 test-binary-roundtrip-controls.py" python3 "$ges_root/scripts/test-binary-roundtrip-controls.py"
    ges_step "python3 test-binary-roundtrip-properties.py --skip-build" python3 "$ges_root/scripts/test-binary-roundtrip-properties.py" --skip-build

    # The schema roundtrip's generated parties and the constructor forms run both CLIs; the packages part tests the
    # Swift CLI, which this part only builds.
    build_clis
    # Needs the C# Conformance adapter built by the document roundtrip.
    ges_step "python3 test-schema-roundtrip.py --skip-build" python3 "$ges_root/scripts/test-schema-roundtrip.py" --skip-build
    ges_step "python3 test-constructor-forms.py" python3 "$ges_root/scripts/test-constructor-forms.py"
}

# Runs both parts at once with a log each. The shared steps first install the TypeScript tools and build both CLIs, which
# the parts then only run; each part builds its C# projects in their own output directories and the conformance part its
# Swift packages in its own scratch paths. The packages part builds its packages in the scratch path of the Debug CLI,
# which the conformance part runs: those builds compile the same modules with the same flags as the shared step, so they
# find the CLI current and leave it untouched (checked by its inode and time across all of them).
run_parallel() {
    export GES_TIMING_GROUP=shared
    install_typescript_tools
    build_clis
    export GES_SWIFT_CLIS_BUILT=1
    local logs="$ges_root/artifacts/swift/latest-logs" status=0 part
    mkdir -p "$logs"
    # A non-interactive shell starts background commands with SIGINT and SIGQUIT ignored, which a child cannot undo
    # and the .NET CLI would inherit, so the interrupt checks would hang; each part therefore runs as this script again
    # with both signals restored, in the same process group, so Ctrl+C still reaches it. It joins this timing record.
    local restore='import os, signal, sys
signal.signal(signal.SIGINT, signal.SIG_DFL)
signal.signal(signal.SIGQUIT, signal.SIG_DFL)
os.execvp(sys.argv[1], sys.argv[1:])'
    python3 -c "$restore" bash "$ges_root/scripts/test-swift.sh" packages > "$logs/test-swift-packages.log" 2>&1 &
    local packages=$!
    python3 -c "$restore" bash "$ges_root/scripts/test-swift.sh" conformance > "$logs/test-swift-conformance.log" 2>&1 &
    local conformance=$!
    echo "Running the packages and conformance parts in parallel; logs: $logs/test-swift-{packages,conformance}.log" >&2
    local packages_status=0 conformance_status=0
    wait "$packages" || packages_status=$?
    wait "$conformance" || conformance_status=$?
    for part in packages conformance; do
        local part_status
        part_status=$([ "$part" = packages ] && echo "$packages_status" || echo "$conformance_status")
        if [ "$part_status" -ne 0 ]; then
            echo "The $part part failed with exit $part_status; end of $logs/test-swift-$part.log:" >&2
            tail -n 60 "$logs/test-swift-$part.log" >&2
            [ "$status" -ne 0 ] || status=$part_status
        else
            echo "The $part part passed." >&2
        fi
    done
    return "$status"
}

case "$ges_part" in
    packages) run_packages ;;
    conformance) run_conformance ;;
    all) run_parallel ;;
esac
