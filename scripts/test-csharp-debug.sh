#!/usr/bin/env sh
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
#
# The C# tests whose code checks itself only in Debug builds: a host prints the texts it kept again and compares them, and a
# change base accepted by identity is compared with the encoded one. Everything is built below artifacts/csharp/debug-tests, so
# the Release outputs stay as they are. Allocations are measured in Release only.
set -eu

repository_root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
cd "$repository_root"
dotnet test implementation/csharp/GameEventScript.Compiler/tests/GameEventScript.Compiler.Tests.csproj --configuration Debug \
    --artifacts-path "$repository_root/artifacts/csharp/debug-tests" \
    --filter "(FullyQualifiedName~GesKeptTextTests|FullyQualifiedName~GesChangeBaseOriginTests)&TestCategory!=Performance" \
    -- RunConfiguration.TreatNoTestsAsError=true
