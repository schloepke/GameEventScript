#!/usr/bin/env sh
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

set -eu

repository_root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
cd "$repository_root"
# Times each step; inside test-csharp.sh the steps join its table.
. "$repository_root/scripts/step-timing.sh"
ges_timing_start "$repository_root" csharp test-csharp-conformance

ges_step "dotnet build ConformanceAdapter (Release)" \
    dotnet build implementation/csharp/GameEventScript.Conformance/adapter/GameEventScript.ConformanceAdapter.csproj --configuration Release
ges_step "python3 conformance runner --kind supported" python3 conformance/runner/main.py run --kind supported \
    --output artifacts/conformance/python/csharp-results.json \
    --adapter dotnet artifacts/csharp/conformance-adapter/bin/Release/net10.0/GameEventScript.ConformanceAdapter.dll
# Without tiered compilation: while it replaces code during the measured work, the runtime sometimes allocates 6192 bytes
# once on this thread (the size of its type cast table with 256 entries), which is no allocation of a message.
ges_step "python3 conformance runner low-allocation" env DOTNET_TieredCompilation=0 python3 conformance/runner/main.py run --corpus conformance/suites/performance/low-allocation.md \
    --performance-profile csharp-dotnet-release-managed \
    --output artifacts/conformance/python/csharp-allocation.json \
    --adapter dotnet artifacts/csharp/conformance-adapter/bin/Release/net10.0/GameEventScript.ConformanceAdapter.dll
