#!/usr/bin/env bash
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
#
# One entry point for local verification in four tiers, each containing the one before:
#   fast  while working: the C# build, tests and corpus, the Swift Debug packages and the Swift corpus with a Debug
#         adapter, the TypeScript port and the cheap gates, of which it runs only those the changed files select (see
#         below); it prints what it skipped, and `full` is required before a commit.
#   full  the standard verification before every commit: everything C# CI, the native Swift CI jobs and TypeScript CI
#         run, plus the cheap controls of the other workflows.
#   pr    full plus the Website workflow: API references, the card game and the website build (never published).
#   ci    pr plus the release, packaging, distribution and Linux checks of the other workflows that run on this machine
#         (Linux through `docker run --rm` with locally present images only).
#
# Usage: scripts/verify.sh [--keep-going] [--list] [--changed-since REV | --all] fast|full|pr|ci
#   --keep-going  run every check after a failure (default: stop at the first failing check)
#   --list        print the planned checks of the tier without running anything: one line per check,
#                 `run|skip<TAB>name<TAB>level<TAB>covered-by<TAB>command`
#   --changed-since REV  fast only: select by the files that differ between REV and the working tree, plus untracked
#                 files, instead of the default base, the merge base of HEAD with its upstream branch (the work not
#                 yet pushed; without an upstream, the merge base with origin/main)
#   --all         fast only: run every fast check, without selection
#
# Selection (fast only): scripts/verification_scope.py maps each changed file to the fast checks it affects (the same
# map decides the Swift CI scope); a file of specs, conformance, scripts, workflows, build files or an unknown path
# selects every check, as does an empty change set or a missing base. GES_VERIFY_CHANGED_FILES (one path per
# line) replaces the changed files, for example to preview a selection with --list. full, pr and ci run everything.
#
# Disk use: full, pr and ci first remove stale items below artifacts (scripts/clean.sh --stale: what the owner list
# scripts/artifacts_layout.py does not name, and retained verification workspaces older than a week) and print what they
# removed; fast deletes nothing and only warns. Every tier ends with the size of artifacts and its largest folders, a
# warning above GES_ARTIFACTS_BUDGET_GB (default 10).
#
# Checks run one at a time, so `dotnet test` never runs beside another build; test-swift.sh runs its two parts in
# parallel itself. Every step joins one timing table (scripts/step-timing.sh), printed at the end and written to
# artifacts/verify/latest-logs/verify-<tier>-timing.txt; the summary that follows it lists each check with its time,
# the failures and the checks the tier skipped, and is written beside it as verify-<tier>-summary.txt. The exit status
# is 1 when any check failed, 2 for a usage error.
set -euo pipefail

ges_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ges_root"

usage() {
    echo "usage: $0 [--keep-going] [--list] [--changed-since REV | --all] fast|full|pr|ci" >&2
    exit 2
}

ges_keep_going=0
ges_list=0
ges_tier=
ges_selection=()   # the arguments of `verification_scope.py select`
while [ "$#" -gt 0 ]; do
    case "$1" in
        --keep-going) ges_keep_going=1 ;;
        --list) ges_list=1 ;;
        --all)
            [ "${#ges_selection[@]}" = 0 ] || usage
            ges_selection=(--all)
            ;;
        --changed-since)
            [ "${#ges_selection[@]}" = 0 ] && [ -n "${2:-}" ] || usage
            ges_selection=(--changed-since "$2")
            shift
            ;;
        fast | full | pr | ci)
            [ -z "$ges_tier" ] || usage
            ges_tier=$1
            ;;
        *) usage ;;
    esac
    shift
done
[ -n "$ges_tier" ] || usage
# Selection applies to fast only; the other tiers always run every check.
[ "${#ges_selection[@]}" = 0 ] || [ "$ges_tier" = fast ] || usage

level_rank() {
    case "$1" in
        fast) echo 0 ;;
        full) echo 1 ;;
        pr) echo 2 ;;
        ci) echo 3 ;;
        *) echo "unknown level $1" >&2; exit 2 ;;
    esac
}
ges_tier_rank=$(level_rank "$ges_tier")

# Versions of the local release and packaging checks; they only name the outputs below artifacts.
ges_ci_version=0.0.0-local
ges_csharp_adapter="$ges_root/artifacts/csharp/conformance-adapter/bin/Release/net10.0/GameEventScript.ConformanceAdapter.dll"
ges_csharp_cli="$ges_root/artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"
ges_swift_debug_conformance="$ges_root/artifacts/swift/conformance-debug"
# The runtime identifier of this machine for the native packaging checks.
case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) ges_local_rid=osx-arm64 ;;
    Darwin-x86_64) ges_local_rid=osx-x64 ;;
    Linux-aarch64 | Linux-arm64) ges_local_rid=linux-arm64 ;;
    *) ges_local_rid=linux-x64 ;;
esac

# The selection of the fast tier by the changed files (scripts/verification_scope.py): ges_select_all=1 runs every
# check, else only the names in ges_selected; ges_selection_notes describe what drove it.
ges_select_all=1
ges_selected=()
ges_selection_notes=()

select_checks() {
    [ "$ges_tier" = fast ] || return 0
    local output line
    output=$(python3 "$ges_root/scripts/verification_scope.py" select ${ges_selection[@]+"${ges_selection[@]}"}) || exit 2
    while IFS= read -r line; do
        case "$line" in
            "mode"$'\t'selected) ges_select_all=0 ;;
            "check"$'\t'*) ges_selected+=("${line#*$'\t'}") ;;
            "note"$'\t'*) ges_selection_notes+=("${line#*$'\t'}") ;;
        esac
    done <<< "$output"
}

# Decides whether a check of the tier runs: in fast, the checks the changed files select; in the other tiers every
# check. A check it rejects is reported as skipped by selection.
verify_selected() {
    # verify_selected <name> <level>
    [ "$ges_select_all" = 1 ] && return 0
    local selected
    for selected in ${ges_selected[@]+"${ges_selected[@]}"}; do
        [ "$selected" != "$1" ] || return 0
    done
    return 1
}

ges_results=()   # "status<TAB>seconds<TAB>name" per check in plan order
ges_skipped=()   # "level<TAB>name" of checks outside the tier
ges_unselected=()   # names of checks of the tier that the selection rejected
ges_failed=()
ges_stopped=0

now() {
    python3 "$ges_root/scripts/step_timing.py" now
}

# run_check <level> <covered-by> <timed> <group> <name> <command...>
# level: the lowest tier that runs the check (fast, full, pr, ci), or fast-only for a quick subset that a fuller check
# of `covered-by` repeats, so higher tiers do not run it twice. timed=1 records the command as one step of the table;
# timed=0 runs a script that records its own steps in the same table.
run_check() {
    local level=$1 covered=$2 timed=$3 group=$4 name=$5
    shift 5
    local runs=1
    if [ "$level" = fast-only ]; then
        [ "$ges_tier" = fast ] || runs=0
    elif [ "$(level_rank "$level")" -gt "$ges_tier_rank" ]; then
        runs=0
    fi
    local unselected=0
    if [ "$runs" = 1 ] && ! verify_selected "$name" "$level"; then
        runs=0
        unselected=1
    fi
    if [ "$ges_list" = 1 ]; then
        printf '%s\t%s\t%s\t%s\t%s\n' "$([ "$runs" = 1 ] && echo run || echo skip)" "$name" "$level" "$covered" "$*"
        return 0
    fi
    if [ "$unselected" = 1 ]; then
        ges_unselected+=("$name")
        return 0
    fi
    if [ "$runs" = 0 ]; then
        # A fast-only check that a fuller tier repeats inside another check is not a skip there.
        [ "$level" = fast-only ] || ges_skipped+=("$(printf '%s\t%s' "$level" "$name")")
        return 0
    fi
    if [ "$ges_stopped" = 1 ]; then
        ges_results+=("$(printf 'not run\t-\t%s' "$name")")
        return 0
    fi
    echo "==> $name" >&2
    local start status=0 end
    start=$(now)
    if [ "$timed" = 1 ]; then
        GES_TIMING_GROUP=$group ges_step "$name" "$@" || status=$?
    else
        GES_TIMING_GROUP=$group "$@" || status=$?
    fi
    end=$(now)
    local seconds
    seconds=$(python3 -c "import sys; print(f'{float(sys.argv[2]) - float(sys.argv[1]):.1f}')" "$start" "$end")
    if [ "$status" = 0 ]; then
        ges_results+=("$(printf 'passed\t%s\t%s' "$seconds" "$name")")
    else
        echo "==> $name failed with exit $status" >&2
        ges_results+=("$(printf 'FAILED\t%s\t%s' "$seconds" "$name")")
        ges_failed+=("$name")
        [ "$ges_keep_going" = 1 ] || ges_stopped=1
    fi
}

# check <level> <group> <name> <command...>: one command, timed as one step.
# script <level> <group> <name> <command...>: a script or function that times its own steps.
# fast_check / fast_script <covered-by> <group> <name> <command...>: a fast-only subset of the check `covered-by`.
check() { run_check "$1" - 1 "$2" "$3" "${@:4}"; }
script() { run_check "$1" - 0 "$2" "$3" "${@:4}"; }
fast_check() { run_check fast-only "$1" 1 "$2" "$3" "${@:4}"; }
fast_script() { run_check fast-only "$1" 0 "$2" "$3" "${@:4}"; }

# The functions below run as checks, where `set -e` does not apply, so each step returns on failure.

# The Swift corpus in fast: a Debug adapter in the Debug Conformance scratch path, which test-swift.sh also builds
# (CompilerStackDepthTests), compiles far faster than the Release adapter and leaves the Release build untouched.
swift_debug_corpus() {
    ges_step "swift build Conformance adapter (debug)" swift build --package-path implementation/swift/GameEventScriptConformance \
        --scratch-path "$ges_swift_debug_conformance" --disable-build-manifest-caching --configuration debug --product ges-conformance-adapter ||
        return
    ges_step "python3 conformance runner --kind supported (Swift debug)" python3 conformance/runner/main.py run --kind supported --omits editing \
        --output artifacts/swift/conformance-results/ConformanceResults-debug.json \
        --adapter "$ges_swift_debug_conformance/debug/ges-conformance-adapter"
}

# A Swift Debug package and its unit tests, as the packages part of test-swift.sh builds them.
swift_debug_package() {
    local options=(--package-path "implementation/swift/GameEventScript$1" --scratch-path artifacts/swift/packages
        --disable-build-manifest-caching --disable-automatic-resolution --configuration debug)
    # The shared scratch path resolves only from Package.resolved (see test-swift.sh), so a package that reaches a remote
    # dependency, itself or through a local package, resolves once while the file is missing.
    if [ ! -f "implementation/swift/GameEventScript$1/Package.resolved" ] &&
        python3 scripts/swift_packages.py remote "implementation/swift/GameEventScript$1"; then
        ges_step "swift package resolve $1" swift package resolve --package-path "implementation/swift/GameEventScript$1" \
            --scratch-path artifacts/swift/packages || return
    fi
    ges_step "swift build $1 (debug, tests)" swift build "${options[@]}" --build-tests || return
    ges_step "swift test $1 (debug)" swift test "${options[@]}" --skip-build
}

# Linux checks in the Swift CI images, only when the image is present locally (pull it explicitly to add a check).
docker_swift() {
    # docker_swift <image> <command>
    if ! docker image inspect "$1" > /dev/null 2>&1; then
        echo "Docker image $1 is missing; pull it first (docker pull $1)." >&2
        return 1
    fi
    docker run --rm --pull never -v "$ges_root:/ges" -w /ges "$1" bash -euc "$2"
}

# The Swift CI linux-minimum job: the standalone Syntax module in Release and the library and consumer builds. The
# Syntax test uses a scratch path per toolchain below artifacts/swift/linux-build, never the macOS trees.
linux_minimum() {
    local version=$2
    docker_swift "$1" "swift test --package-path implementation/swift/GameEventScriptSyntax \
        --scratch-path artifacts/swift/linux-build/$version/syntax-test --disable-build-manifest-caching --configuration release
        ./scripts/build-swift-linux.sh"
}

plan() {
    # Cheap gates and controls.
    check fast gates "license headers (self-test)" python3 scripts/verify-license-headers.py --self-test
    check fast gates "license headers" python3 scripts/verify-license-headers.py
    check fast gates "port names (controls)" python3 scripts/test-port-names.py
    check fast gates "port names" python3 scripts/verify-port-names.py
    check fast gates "runtime codes (self-test)" python3 scripts/verify-runtime-codes.py --self-test
    check fast gates "runtime codes" python3 scripts/verify-runtime-codes.py
    check fast gates "Swift target dependencies" python3 scripts/verify-swift-dependencies.py
    fast_check "Swift (test-swift.sh)" gates "Swift bytecode registry" python3 scripts/verify-swift-bytecode.py
    fast_check "Swift (test-swift.sh)" gates "Swift parser tokens" python3 scripts/verify-swift-parser-tokens.py
    fast_check "Swift (test-swift.sh)" gates "Swift parser tokens (controls)" python3 scripts/test-swift-parser-tokens.py
    fast_check "Swift (test-swift.sh)" gates "Swift portable imports" python3 scripts/verify-swift-portable-imports.py
    fast_check "Swift (test-swift.sh)" gates "Swift portable imports (controls)" python3 scripts/test-swift-portable-imports.py
    fast_check "Swift (test-swift.sh)" gates "terminal widths" python3 scripts/generate-terminal-widths.py --check
    check full gates "verification tiers (controls)" python3 scripts/test-verify.py
    check full gates "verification scope (controls)" python3 scripts/test-verification-scope.py
    check full gates "repository cleanup (controls)" python3 scripts/test-clean.py
    check full gates "artifacts owner list" python3 scripts/test-artifacts-layout.py
    check full gates "verification workspaces (controls)" python3 scripts/test-verification-workspace.py
    check full gates "editor bundles current" python3 scripts/sync-editor-bundles.py --check
    check full gates "language server comparison (self-test)" python3 scripts/test-lsp.py --self-test
    check full gates "editor bundles" python3 scripts/test-editor-bundles.py
    check full gates "conformance runner unit tests" python3 -m unittest discover -s conformance/runner -p 'test_*.py'
    check full gates "runtime fixture requests (controls)" python3 scripts/test-prepare-runtime-fixtures.py
    check full gates "C# package publication (controls)" python3 scripts/test-publish-csharp-packages.py
    check full gates "C# tool packages (controls)" python3 scripts/test-csharp-tool-packages.py
    check full gates "C# tool install (controls)" python3 scripts/test-csharp-tool-install.py
    check full gates "release upgrade (controls)" python3 scripts/test-release-upgrade-controls.py
    check full gates "release performance (controls)" python3 scripts/test-release-performance-controls.py
    check full gates "verified release (controls)" python3 scripts/test-require-verified-release.py
    check full gates "CLI distribution (controls)" python3 scripts/test-cli-distribution.py
    check full gates "Swift CI scope (controls)" python3 scripts/test-ci-swift-scope.py
    check full gates "Swift CI result (controls)" python3 scripts/test-ci-swift-result.py

    # C#: the build and the tests in Release, as C# CI runs them; dotnet test runs alone.
    check full csharp "C# formatting" dotnet format GameEventScript.sln --verify-no-changes
    check full csharp "C# adapter formatting" dotnet format whitespace \
        implementation/csharp/GameEventScript.Conformance/adapter/GameEventScript.ConformanceAdapter.csproj --verify-no-changes
    check fast csharp "C# build (Release)" dotnet build GameEventScript.sln --configuration Release
    check fast csharp "C# tests (Release, non-performance and allocation)" dotnet test GameEventScript.sln --configuration Release \
        --no-build --filter "TestCategory!=Performance|TestCategory=Allocation"
    fast_check "C# language server and VS Code client" csharp "C# language server (quick)" python3 scripts/test-lsp.py --quick dotnet "$ges_csharp_cli"
    check fast csharp "C# tests that check in Debug" sh scripts/test-csharp-debug.sh
    script fast csharp "C# corpus and allocation gate" sh scripts/test-csharp-conformance.sh
    check fast csharp "C# help for editors (names and broken texts)" python3 scripts/test-editing.py
    check fast csharp "C# formatter (texts and mangled texts)" python3 scripts/test-format-roundtrip.py --port csharp
    check full csharp "C# formatter (self-test)" python3 scripts/test-format-roundtrip.py --self-test
    check full csharp "C# adapter tests" env GES_CSHARP_ADAPTER="$ges_csharp_adapter" \
        python3 -m unittest discover -s implementation/csharp/GameEventScript.Conformance/adapter/tests -p 'test_*.py'
    check full csharp "C# performance scenarios (correctness)" python3 scripts/test-performance-correctness.py \
        --profile csharp-dotnet-release-macos-arm64 --output artifacts/csharp/conformance-results/PerformanceCorrectness.json \
        --adapter dotnet "$ges_csharp_adapter"
    check full csharp "C# CLI build (Release)" dotnet build implementation/csharp/GameEventScript.Tool/src/GameEventScript.Tool.csproj --configuration Release
    check full csharp "C# CLI delayed input" python3 scripts/test-cli-delayed.py dotnet "$ges_csharp_cli"
    check full csharp "C# CLI editor" python3 scripts/test-cli-editor.py dotnet "$ges_csharp_cli"
    check full csharp "C# CLI format" python3 scripts/test-cli-format.py --self-test --csharp "$ges_csharp_cli"
    check full csharp "C# language server and VS Code client" python3 scripts/test-lsp.py dotnet "$ges_csharp_cli"
    check full csharp "C# guide examples" python3 scripts/test-guide-examples.py --language csharp

    # Swift.
    check full swift "Swift formatting" ./scripts/format-swift.sh
    check full swift "Swift declaration spacing (controls)" python3 scripts/test-swift-spacing.py
    check full swift "Swift incremental source discovery" python3 scripts/test-swift-incremental.py
    # One check per Swift Debug package, so the selection by changed files can pick them.
    local package
    for package in Syntax Editing SwiftBridge Generator Network NetworkSockets Tool; do
        fast_script "Swift (test-swift.sh)" swift "Swift Debug $package" swift_debug_package "$package"
    done
    fast_script "Swift (test-swift.sh)" swift "Swift corpus (Debug adapter)" swift_debug_corpus
    script full swift "Swift (test-swift.sh)" ./scripts/test-swift.sh
    check full swift "Swift API gate (controls)" python3 scripts/test-swift-api.py
    check full swift "Swift API surface and documentation" python3 scripts/verify-swift-api.py --reuse-local-builds
    check full swift "Swift guide examples" python3 scripts/test-guide-examples.py --language swift

    # TypeScript; the ci tier installs the tools afresh, as TypeScript CI does.
    if [ "$ges_tier" = ci ]; then
        script fast typescript "TypeScript (test-typescript.sh)" sh scripts/test-typescript.sh --ci
    else
        script fast typescript "TypeScript (test-typescript.sh)" sh scripts/test-typescript.sh
    fi

    # Website workflow: API references, the card game and the website build; never published.
    check pr website "C# API reference" python3 scripts/build-api-docs.py --language csharp
    check pr website "Swift API reference" python3 scripts/build-api-docs.py --language swift
    check pr website "card game Wasm tools" python3 examples/card-game/scripts/setup-wasm.py
    check pr website "card game native tests" python3 examples/card-game/scripts/build.py test
    check pr website "card game Wasm build" python3 examples/card-game/scripts/build.py wasm
    check pr website "card game browser tests" card_game_browser_tests
    check pr website "website publication (controls)" python3 scripts/test-publish-website.py
    check pr website "editor bundles with bat" python3 scripts/test-editor-bundles.py --require-bat
    check pr website "website assets (controls)" python3 scripts/test-website-assets.py
    check pr website "API staging (controls)" python3 scripts/test-api-docs.py
    check pr website "website tools" npm ci --prefix website --no-fund --no-audit
    check pr website "website build" website_build

    # Release, packaging and distribution, as the C# CI, C# Tool Packages, CLI Distribution, Swift CI distribution and
    # Release Upgrade workflows run them on this platform; nothing is published.
    check ci release "C# release dry run" ./scripts/release-csharp-dry-run.sh "$ges_ci_version"
    check ci release "C# package reproducibility" ./scripts/verify-csharp-reproducibility.sh "$ges_ci_version-repro"
    check ci release "C# tool package (portable)" python3 scripts/pack-csharp-tool.py "$ges_ci_version" portable
    check ci release "C# tool package ($ges_local_rid)" python3 scripts/pack-csharp-tool.py "$ges_ci_version" "$ges_local_rid"
    check ci release "Swift CLI archive ($ges_local_rid)" python3 scripts/package-cli.py swift "$ges_ci_version" "$ges_local_rid"
    check ci release "Swift CLI archive verification ($ges_local_rid)" python3 scripts/verify-cli-archive.py swift "$ges_ci_version" "$ges_local_rid" \
        --directory "artifacts/cli/$ges_ci_version"
    check ci release "SwiftPM distribution and tagged consumers" python3 scripts/test-swift-package.py
    check ci release "release upgrade (C#)" python3 scripts/test-release-upgrade.py --language csharp
    check ci release "release upgrade (Swift)" python3 scripts/test-release-upgrade.py --language swift
    check ci release "Swift libraries for WebAssembly" python3 scripts/build-swift-wasm.py
    check ci release "Swift libraries for Android" python3 scripts/build-swift-android.py

    # Linux in the Swift CI images (present locally; the tags stand in for CI's pinned digests).
    check ci linux "Swift on Linux (6.4.0)" docker_swift swift:6.4.0-jammy ./scripts/test-swift-linux.sh
    check ci linux "Swift libraries on Linux (6.1)" linux_minimum swift:6.1 6.1
    check ci linux "Swift libraries on Linux (6.2)" linux_minimum swift:6.2 6.2
}

card_game_browser_tests() {
    node examples/card-game/scripts/test-search.mjs || return
    node examples/card-game/scripts/test-editor-adapter.mjs || return
    node examples/card-game/scripts/test-editor-folding.mjs || return
    node examples/card-game/scripts/test-dump-view.mjs || return
    node examples/card-game/scripts/test-app-lifecycle.mjs || return
    node examples/card-game/scripts/test-worker-dispatch.mjs || return
    node examples/card-game/scripts/test-worker-client.mjs || return
    node examples/card-game/scripts/test-game-library.mjs || return
    node examples/card-game/scripts/test-wasm.mjs || return
    python3 examples/card-game/scripts/test-site-assets.py
}

# Stale items below artifacts before the checks: removed in full, pr and ci, only reported in fast. A failure of the
# cleanup is a warning, never a failed check.
prune_stale_artifacts() {
    if [ "$ges_tier" = fast ]; then
        python3 "$ges_root/scripts/clean.py" --stale --warn >&2 || echo "warning: the check for stale artifacts failed" >&2
    else
        echo "==> remove stale artifacts (scripts/clean.sh --stale)" >&2
        python3 "$ges_root/scripts/clean.py" --stale >&2 || echo "warning: removing stale artifacts failed" >&2
    fi
}

website_build() {
    (cd website && ASTRO_TELEMETRY_DISABLED=1 npm run build)
}

selection_report() {
    local line
    for line in ${ges_selection_notes[@]+"${ges_selection_notes[@]}"}; do
        echo "$line"
    done
}

summary() {
    local line passed=0 status
    echo "Verification tier $ges_tier: $([ "${#ges_failed[@]}" = 0 ] && echo passed || echo FAILED)"
    selection_report
    for line in ${ges_results[@]+"${ges_results[@]}"}; do
        status=${line%%$'\t'*}
        [ "$status" != passed ] || passed=$((passed + 1))
        printf '  %-8s %8s s  %s\n' "$status" "$(echo "$line" | cut -f 2)" "$(echo "$line" | cut -f 3-)"
    done
    echo "$passed of ${#ges_results[@]} checks passed."
    if [ "${#ges_failed[@]}" -gt 0 ]; then
        echo "Failed:"
        printf '  %s\n' "${ges_failed[@]}"
        if [ "$ges_stopped" = 1 ]; then
            echo "Stopped after the first failure; --keep-going runs the remaining checks."
        fi
    fi
    # The checks of the next tier by name; those of the tiers beyond only by count.
    local next skipped=0 others=0
    case "$ges_tier" in fast) next=full ;; full) next=pr ;; *) next=ci ;; esac
    for line in ${ges_skipped[@]+"${ges_skipped[@]}"}; do
        if [ "${line%%$'\t'*}" = "$next" ]; then
            [ "$skipped" -gt 0 ] || echo "Skipped here, run by $next:"
            skipped=$((skipped + 1))
            echo "  ${line#*$'\t'}"
        else
            others=$((others + 1))
        fi
    done
    [ "$others" = 0 ] || echo "$others further checks run only in higher tiers (scripts/verify.sh --list ci)."
    if [ "${#ges_unselected[@]}" -gt 0 ]; then
        echo "Skipped by selection, no changed file affects them (--all runs them):"
        printf '  %s\n' "${ges_unselected[@]}"
    fi
    if [ "$ges_tier" = fast ]; then
        echo "fast is a subset for work in progress: run scripts/verify.sh full before committing."
    fi
}

# Everything runs from this function, called on the last line, so bash has read the whole file before the first check
# starts and an edit of the script during a run cannot change the running one.
main() {
    select_checks
    if [ "$ges_list" = 1 ]; then
        selection_report >&2
        plan
        return 0
    fi
    . "$ges_root/scripts/step-timing.sh"
    ges_timing_start "$ges_root" verify "verify-$ges_tier"
    if [ -z "${GES_TIMING_RECORDS:-}" ]; then
        echo "warning: no step timing record; the summary still lists each check" >&2
    fi
    echo "Verification tier $ges_tier$([ "$ges_keep_going" = 1 ] && echo ' (keep going)')" >&2
    selection_report >&2
    prune_stale_artifacts

    plan

    local status=0
    [ "${#ges_failed[@]}" = 0 ] || status=1
    # The timing table first, then the summary, so the failures end the output.
    trap - EXIT
    if [ -n "${GES_TIMING_RECORDS:-}" ]; then
        python3 "$ges_root/scripts/step_timing.py" report "$GES_TIMING_RECORDS" "$status" ||
            echo "warning: step timing report failed" >&2
    fi
    mkdir -p "$ges_root/artifacts/verify/latest-logs"
    {
        summary
        python3 "$ges_root/scripts/clean.py" --budget || echo "warning: measuring artifacts failed"
    } | tee "$ges_root/artifacts/verify/latest-logs/verify-$ges_tier-summary.txt" >&2
    return "$status"
}

main; exit
