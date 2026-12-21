#!/usr/bin/env sh
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

set -eu

repository_root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
cd "$repository_root"
# Each step's wall time; the table goes to stderr and artifacts/csharp/latest-logs/test-csharp-timing.txt.
. "$repository_root/scripts/step-timing.sh"
ges_timing_start "$repository_root" csharp test-csharp

# Building first separates compilation from testing in the timing; `dotnet test` builds the same solution.
ges_step "dotnet build GameEventScript.sln (Debug)" dotnet build GameEventScript.sln
ges_step "dotnet test GameEventScript.sln (Debug)" dotnet test GameEventScript.sln --no-build --filter "TestCategory!=Performance"

sh scripts/test-csharp-conformance.sh
