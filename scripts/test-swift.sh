#!/usr/bin/env bash
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

set -euo pipefail

ges_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
ges_scratch="$ges_root/artifacts/swift/conformance"

# Without an argument both parts run. Swift CI runs them as two parallel jobs:
# - packages: the Debug package and CLI tests and the cross-port checks that need only the two CLIs;
# - conformance: the Release Conformance adapter, the shared corpus and the cross-port checks that need the adapters.
# Unit-test packages build in Debug, which compiles several times faster and checks overflow and exclusivity at run time;
# the Conformance package, whose adapter runs the shared corpus and the cross-port checks, stays in Release; only its compiler stack-depth test also runs in Debug.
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

# In Debug, builds a package's products and tests and then runs the tests without building again, so the timing
# separates compilation from testing; `swift test` builds exactly the same products. In Release only `swift test`
# enables testable imports, so `swift build --build-tests` would fail there and the step stays combined.
swift_test() {
    # swift_test <label> <package directory> <scratch directory> <configuration> [test options...]
    local label="$1" package="$2" scratch="$3" configuration="$4"
    shift 4
    local options=(--package-path "$ges_root/implementation/swift/$package" --scratch-path "$ges_root/artifacts/swift/$scratch"
        --disable-build-manifest-caching --configuration "$configuration")
    if [ "$configuration" = debug ]; then
        ges_step "swift build $label (debug, tests)" swift build "${options[@]}" --build-tests
        ges_step "swift test $label (debug)" swift test "${options[@]}" --skip-build "$@"
    else
        ges_step "swift test $label ($configuration, build and test)" swift test "${options[@]}" "$@"
    fi
}

build_csharp_tool() {
    ges_step "dotnet build Tool (Release)" dotnet build "$ges_root/implementation/csharp/GameEventScript.Tool/src/GameEventScript.Tool.csproj" --configuration Release
}

run_packages() {
    export GES_TIMING_GROUP=packages
    swift_test Syntax GameEventScriptSyntax syntax debug
    swift_test SwiftBridge GameEventScriptSwiftBridge swiftbridge debug
    swift_test Generator GameEventScriptGenerator generator debug
    swift_test Network GameEventScriptNetwork network debug
    swift_test NetworkSockets GameEventScriptNetworkSockets networksockets debug
    "$ges_root/scripts/test-swift-tool.sh" # times its own steps
    ges_step "python3 verify-swift-bytecode.py" python3 "$ges_root/scripts/verify-swift-bytecode.py"
    ges_step "python3 verify-swift-parser-tokens.py" python3 "$ges_root/scripts/verify-swift-parser-tokens.py"
    ges_step "python3 test-swift-parser-tokens.py" python3 "$ges_root/scripts/test-swift-parser-tokens.py"
    ges_step "python3 verify-swift-portable-imports.py" python3 "$ges_root/scripts/verify-swift-portable-imports.py"
    ges_step "python3 test-swift-portable-imports.py" python3 "$ges_root/scripts/test-swift-portable-imports.py"

    build_csharp_tool
    ges_step "python3 test-cli-bench.py (both CLIs)" python3 "$ges_root/scripts/test-cli-bench.py" --swift "$ges_root/artifacts/swift/tool/debug/ges" \
        --csharp "$ges_root/artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"
    ges_step "python3 test-cli-build.py --self-test" python3 "$ges_root/scripts/test-cli-build.py" --self-test
    ges_step "python3 test-cli-build.py (both CLIs)" python3 "$ges_root/scripts/test-cli-build.py" --swift "$ges_root/artifacts/swift/tool/debug/ges" \
        --csharp "$ges_root/artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"
    ges_step "python3 test-compiler-output-controls.py" python3 "$ges_root/scripts/test-compiler-output-controls.py"
    ges_step "python3 compare-compiler-output.py --mutants 1500" python3 "$ges_root/scripts/compare-compiler-output.py" --mutants 1500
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
    ges_step "python3 prepare-runtime-fixtures.py" python3 "$ges_root/scripts/prepare-runtime-fixtures.py" "$ges_root/conformance/suites" "$ges_root/artifacts/swift/runtime-fixtures/requests.json"
    ges_step "dotnet run fixture-exporter (Release, build and export)" dotnet run --project "$ges_root/implementation/csharp/GameEventScript.Conformance/fixture-exporter" \
        --configuration Release --artifacts-path "$ges_root/artifacts/swift/csharp-exporter" -- \
        "$ges_root/artifacts/swift/runtime-fixtures/requests.json" "$ges_root/artifacts/swift/runtime-fixtures"

    swift_test Conformance GameEventScriptConformance conformance release
    # Debug frames are several times larger, so the nesting limits must also fit the 512 KB stack there.
    swift_test Conformance GameEventScriptConformance conformance debug --filter CompilerStackDepthTests
    ges_step "python3 conformance runner --kind supported" python3 "$ges_root/conformance/runner/main.py" run --kind supported \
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

    ges_step "python3 test-message-json-roundtrip.py --skip-build" python3 "$ges_root/scripts/test-message-json-roundtrip.py" --skip-build

    # Builds the C# Conformance adapter; the Swift adapter is already current, and building it again without testing
    # support would recompile the whole package.
    ges_step "python3 test-document-roundtrip.py --skip-swift-build" python3 "$ges_root/scripts/test-document-roundtrip.py" --skip-swift-build
    ges_step "python3 test-syntax-roundtrip.py --trees csharp --trees swift --mutants 3000" python3 "$ges_root/scripts/test-syntax-roundtrip.py" --skip-build --trees csharp --trees swift --mutants 3000

    ges_step "python3 test-binary-reader-fuzz-controls.py" python3 "$ges_root/scripts/test-binary-reader-fuzz-controls.py"
    ges_step "python3 test-binary-reader-fuzz.py --skip-build" python3 "$ges_root/scripts/test-binary-reader-fuzz.py" --skip-build

    ges_step "python3 test-binary-roundtrip-controls.py" python3 "$ges_root/scripts/test-binary-roundtrip-controls.py"
    ges_step "python3 test-binary-roundtrip-properties.py --skip-build" python3 "$ges_root/scripts/test-binary-roundtrip-properties.py" --skip-build

    # The schema roundtrip's generated parties and the constructor forms run both CLIs; the packages part tests the
    # Swift CLI, which this part only builds.
    ges_step "swift build Tool (debug, ges)" swift build --package-path "$ges_root/implementation/swift/GameEventScriptTool" \
        --scratch-path "$ges_root/artifacts/swift/tool" --disable-build-manifest-caching --configuration debug --product ges
    build_csharp_tool
    # Needs the C# Conformance adapter built by the document roundtrip.
    ges_step "python3 test-schema-roundtrip.py --skip-build" python3 "$ges_root/scripts/test-schema-roundtrip.py" --skip-build
    ges_step "python3 test-constructor-forms.py" python3 "$ges_root/scripts/test-constructor-forms.py"
}

if [ "$ges_part" != conformance ]; then
    run_packages
fi
if [ "$ges_part" != packages ]; then
    run_conformance
fi
