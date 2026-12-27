#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Require identical schema generation layouts and code from the C# and Swift CLIs.

Every distinct combination of sources, root and parameters in the schemaApi cases of the corpus runs `schema layout` in
both CLIs, once with its root and once with --all-roots, and `schema generate` for C#, Swift and TypeScript with its root.
Both must print the same text and the same warnings on stderr, or both must fail with the same error code. The SHA-256 of every output is also ratcheted
against scripts/schema-generation-baseline.txt, so a change that alters existing generated code or layouts is noticed;
--update-baseline records a deliberate change. The role fixture is also generated into directories, split by schema and
by file, where both CLIs must write the same files with the same bytes, in every language. A network whose client owns
stores must give the same TypeScript warnings in both CLIs, as must --access with TypeScript. --self-test qualifies the
comparison with negative controls.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "conformance/runner"))
from core.corpus import read_corpus  # noqa: E402

SWIFT_CLI = ROOT / "artifacts/swift/packages/debug/ges"
CSHARP_CLI = ROOT / "artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"
TIMEOUT_SECONDS = 60
BASELINE = ROOT / "scripts/schema-generation-baseline.txt"
CODE = re.compile(r"error ([a-z]+\.[A-Za-z]+)")


def inputs(paths):
    """The distinct (sources, root, parameters) of the schemaApi cases with literal parameters, in corpus order."""
    seen, result = set(), []
    for case in read_corpus(paths):
        api = case.metadata.get("schemaApi") if case.kind == "schemaApi" else None
        if not isinstance(api, dict) or not api.get("sources") or not api.get("root"):
            continue
        # Typed API values have no literal that the CLI could pass on.
        if not all(isinstance(value, str) for value in (api.get("parameters") or {}).values()):
            continue
        parameters = tuple(sorted((api.get("parameters") or {}).items()))
        key = (tuple(api["sources"]), api["root"], parameters)
        if key not in seen:
            seen.add(key)
            result.append(key)
    return result


def outcome(result):
    """What a run is compared by: the output of a success, or the error code of a failure."""
    if result.returncode == 0:
        return ("ok", result.stdout.decode("utf-8"))
    match = CODE.search(result.stderr.decode("utf-8", "replace"))
    return ("error", result.returncode, match.group(1) if match else "")


def difference(csharp, swift):
    """None when both ports agree, otherwise a short description."""
    if csharp == swift:
        return None
    if csharp[0] == "ok" and swift[0] == "ok":
        left, right = csharp[1].splitlines(), swift[1].splitlines()
        for line, (a, b) in enumerate(zip(left, right), 1):
            if a != b:
                return f"line {line}: C# {a.strip()!r}, Swift {b.strip()!r}"
        return f"C# has {len(left)} lines, Swift {len(right)}"
    return f"C# {csharp[:3]!r}, Swift {swift[:3]!r}"


def warning_difference(csharp, swift):
    """None when both runs fail or print the same warnings to stderr, otherwise a short description."""
    if csharp.returncode != 0 or swift.returncode != 0 or csharp.stderr == swift.stderr:
        return None
    return f"stderr: C# {csharp.stderr.decode('utf-8', 'replace').strip()!r}, Swift {swift.stderr.decode('utf-8', 'replace').strip()!r}"


def compare(index, item, csharp, swift, work):
    sources, root, parameters = item
    directory = work / str(index)
    directory.mkdir()
    files = []
    for number, text in enumerate(sources):
        path = directory / f"s{number}.gess"
        path.write_text(text, encoding="utf-8")
        files.append(path.name)
    options = [argument for name, value in parameters for argument in ("--param", f"{name}={value}")]
    differences = []
    digests = []
    # TypeScript wire code converts no GES values, so it is generated without --values.
    for selection in (["layout", "--root", root], ["layout", "--all-roots"], ["generate", "--root", root, "--language", "csharp", "--namespace", "Game.Wire", "--values"],
                      ["generate", "--root", root, "--language", "swift", "--namespace", "Wire", "--access", "internal", "--values"],
                      ["generate", "--root", root, "--language", "typescript"]):
        arguments = ["schema", selection[0], *files, *selection[1:], *options]
        runs = [subprocess.run([*command, *arguments], cwd=directory, capture_output=True, check=False, timeout=TIMEOUT_SECONDS) for command in (csharp, swift)]
        found = difference(outcome(runs[0]), outcome(runs[1])) or warning_difference(runs[0], runs[1])
        if found:
            differences.append(f"{' '.join(selection)}: {found}")
        digests.append((key(item) + " " + "/".join(selection[:1] + [part for part in selection[1:] if part in ("csharp", "swift", "typescript", "--all-roots")]), digest(outcome(runs[0]))))
    return differences, digests


def key(item):
    """A stable name of a schema input: the SHA-256 of its sources, root and parameters."""
    return hashlib.sha256(json.dumps(item, ensure_ascii=False).encode("utf-8")).hexdigest()[:16]


def digest(result):
    """The SHA-256 of an output, or of the error code of a failure."""
    return hashlib.sha256(json.dumps(result).encode("utf-8")).hexdigest()[:16]


def baseline_differences(digests, update, baseline=BASELINE):
    """The outputs whose digest differs from the recorded one, or every new and missing entry."""
    current = dict(digests)
    if update:
        baseline.write_text("".join(f"{name} {value}\n" for name, value in sorted(current.items())), encoding="utf-8")
        return []
    recorded = dict(line.rsplit(" ", 1) for line in baseline.read_text(encoding="utf-8").splitlines() if line)
    changed = [f"generation baseline: {name} changed" for name in sorted(recorded) if name in current and current[name] != recorded[name]]
    missing = [f"generation baseline: {name} is no longer generated" for name in sorted(recorded) if name not in current]
    new = [f"generation baseline: {name} is new" for name in sorted(current) if name not in recorded]
    return changed + missing + new


def directory_difference(csharp, swift):
    """None when two output directories hold the same files with the same bytes, otherwise a short description."""
    left = {path.name: path.read_bytes() for path in csharp.iterdir()} if csharp.is_dir() else {}
    right = {path.name: path.read_bytes() for path in swift.iterdir()} if swift.is_dir() else {}
    if sorted(left) != sorted(right):
        return f"C# writes {sorted(left)}, Swift {sorted(right)}"
    for name in sorted(left):
        if left[name] != right[name]:
            found = difference(("ok", left[name].decode("utf-8")), ("ok", right[name].decode("utf-8")))
            return f"{name}: {found}"
    return None


def self_test():
    ok = subprocess.CompletedProcess([], 0, b'{\n  "a": 1\n}\n', b"")
    changed = subprocess.CompletedProcess([], 0, b'{\n  "a": 2\n}\n', b"")
    failed = subprocess.CompletedProcess([], 1, b"", b"schema: error schema.unknownName: x\n")
    other = subprocess.CompletedProcess([], 1, b"", b"schema: error schema.syntax: x\n")
    assert difference(outcome(ok), outcome(ok)) is None
    assert difference(outcome(failed), outcome(failed)) is None
    assert "line 2" in difference(outcome(ok), outcome(changed))
    assert difference(outcome(ok), outcome(failed))
    assert difference(outcome(failed), outcome(other))
    longer = subprocess.CompletedProcess([], 0, b'{\n  "a": 1\n}\n\n', b"")
    assert difference(outcome(ok), outcome(longer))
    # Warnings of a successful generation go to stderr, which both CLIs must print alike.
    warned = subprocess.CompletedProcess([], 0, b'{\n  "a": 1\n}\n', b"schema: warning generate.clientOwnedStore: x\n")
    reworded = subprocess.CompletedProcess([], 0, b'{\n  "a": 1\n}\n', b"schema: warning generate.clientOwnedStore: y\n")
    assert warning_difference(warned, warned) is None
    assert warning_difference(failed, failed) is None
    assert "stderr" in warning_difference(ok, warned)
    assert "stderr" in warning_difference(warned, reworded)
    with tempfile.TemporaryDirectory() as temporary:
        work = Path(temporary)
        for side in ("a", "b"):
            (work / side).mkdir()
            (work / side / "A.swift").write_text("one\n", encoding="utf-8")
        assert directory_difference(work / "a", work / "b") is None
        (work / "b" / "A.swift").write_text("two\n", encoding="utf-8")
        assert "A.swift: line 1" in directory_difference(work / "a", work / "b")
        (work / "b" / "A.swift").write_text("one\n", encoding="utf-8")
        (work / "b" / ".ges-generated.json").write_text("{}\n", encoding="utf-8")
        assert "Swift" in directory_difference(work / "a", work / "b")
        recorded = work / "baseline.txt"
        assert baseline_differences({"x layout": "1", "y layout": "2"}, True, recorded) == []
        assert baseline_differences({"y layout": "2", "x layout": "1"}, False, recorded) == []
        found = baseline_differences({"x layout": "1", "y layout": "3", "z layout": "4"}, False, recorded)
        assert found == ["generation baseline: y layout changed", "generation baseline: z layout is new"], found
        assert baseline_differences({"x layout": "1"}, False, recorded) == ["generation baseline: y layout is no longer generated"]
    sample = inputs([ROOT / "conformance/suites/api/schemas.md"])
    assert sample and all(len(item) == 3 for item in sample)
    print("Schema generation comparison controls passed.")


# The checked-in generated code: (fixture directory, files, selection, language, namespace, file). Both CLIs must find it
# current with --check.
GOLDEN_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/fleet.gess"
ROLES = ROOT / "conformance/fixtures/SchemaGeneration/roles"
TREE_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/tree.gess"
# Two store handle types whose states are model roots, one naming the other, for the typed stores of --stores.
STORE_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/stores.gess"
ARGUMENTS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/arguments.gess"
COMPUTED_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/computed.gess"
SPATIAL_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/spatial.gess"
GEOMETRY_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/geometry.gess"
FAILURES_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/failures.gess"
# Models that hold free data: Maps and Lists without an element type.
FREEDATA_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/freedata.gess"
# Models of documents with type values, handlers, handler sets and dependent values.
VIEWS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/views.gess"
PACKED_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/packed.gess"
NETWORK_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/network.gess"
# A network that lists several views of a type, whose layout lists its stores.
NETWORK_VIEWS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/networkviews.gess"
# Party values and visibility rules: a party struct, one rule function per held state and typed SetParty of the owning ends.
VISIBILITY_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/visibility.gess"
VISIBILITY_ROOTS = ["--root", "Account", "--root", "Profile", "--root", "Guild", "--root", "Hand", "--root", "Quest"]
# A schema and a message of one name, which generate side by side only with a message suffix.
MESSAGES_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/messages.gess"
# Message sets with parameters: a wire set beside its model, and two model sets that convert into each other.
SETS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/sets.gess"
# A message and a schema of one name in different model groups, which wire code with --models converts apart.
SHIELD_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/shield.gess"
# A component and a command of one name in one model group, which models and wire code tell apart with a message suffix.
NAMES_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/names.gess"
COMPONENTS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/components.gess"
# Two model groups that reach the same parts, whose second generation uses the first one's models (--use-models).
SHARED_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/sharedmodels.gess"
# Named unions, whose models declare one type per union that every field of it takes, and wire code converting to them.
UNIONS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/unions.gess"
UNIT_UNIONS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/unitunions.gess"
# A reached schema whose dependent field looks up an anchor in its root: its value code binds it as a reached type.
REACHED_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/reached.gess"
# Lists of exactly n elements whose tag, Boolean, number and text defaults fill every element of a model.
FILLS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/fills.gess"
# The model message of the message benchmark: a sensor contact of 16 fields carried by a message.
SENSED_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/sensed.gess"
# The handle states of the handle state benchmark: a scanner state, its projection, a computed state, a hashed definition and a part view.
SCANNER_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/scanner.gess"
# The sensor states of the nested model value benchmark: nested records, Lists of records, a Map of part handles and a message
# carrying a List of records.
CONTACTS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/contacts.gess"
# Integers at the bounds of Int32 and beyond, whose Swift type follows their range: models and wire code converting to them.
INTEGERS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/integers.gess"
ROLE_FILES = ["World.gess", "Panels.gess", "View.gess"]
CSHARP_GENERATED = ROOT / "implementation/csharp/GameEventScript.Generator/tests/Generated"
# Ranges per power in meters per watt, in models with documents and wire records that convert to them.
RADAR_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/radar.gess"
# Date and time values of every type, Duration forms and ranges, in models with documents and wire records that convert to them.
TEMPORAL_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/temporal.gess"
# Tag enums around the widths of an ordinal, whose Swift code alone has members beyond the cases.
TAGSETS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/tagsets.gess"
# Open schemas, whose models keep added fields: the contract, the wire roots over it, which stand apart because a set with added
# fields has none, and a content source that extends it.
OPEN = ROOT / "conformance/fixtures/SchemaGeneration"
OPEN_SPACE = "GameEventScript.Tests.Generator.Open."
SWIFT_GENERATED = ROOT / "implementation/swift/GameEventScriptConformance/Tests/GameEventScriptConformanceTests/Generated"
GOLDENS = (
    (GOLDEN_FIXTURE.parent, [GOLDEN_FIXTURE.name], ["--root", "Fleet", "--param", "worldSize=2km"], "csharp", "GameEventScript.Tests.Generator.Generated", CSHARP_GENERATED / "Fleet.g.cs"),
    (GOLDEN_FIXTURE.parent, [GOLDEN_FIXTURE.name], ["--root", "Fleet", "--param", "worldSize=2km"], "swift", "Generated", SWIFT_GENERATED / "Fleet.swift"),
    (ROLES, ROLE_FILES, ["--wire", "world", "--param", "worldWidth=2000m", "--values"], "csharp", "GameEventScript.Tests.Generator.Roles.Wire", CSHARP_GENERATED / "RolesWire.g.cs"),
    (ROLES, ROLE_FILES, ["--model", "view", "--values"], "csharp", "GameEventScript.Tests.Generator.Roles.Model", CSHARP_GENERATED / "RolesModel.g.cs"),
    (ROLES, ROLE_FILES, ["--wire", "world", "--param", "worldWidth=2000m", "--values"], "swift", "RolesWire", SWIFT_GENERATED / "RolesWire.swift"),
    (ROLES, ROLE_FILES, ["--model", "view", "--values"], "swift", "RolesModel", SWIFT_GENERATED / "RolesModel.swift"),
    (ROLES, ROLE_FILES, ["--model", "view", "--bindings", "--values"], "csharp", "GameEventScript.Tests.Generator.Roles.Bound", CSHARP_GENERATED / "RolesBound.g.cs"),
    (ROLES, ROLE_FILES, ["--model", "view", "--bindings", "--values"], "swift", "RolesBound", SWIFT_GENERATED / "RolesBound.swift"),
    (TREE_FIXTURE.parent, [TREE_FIXTURE.name], ["--wire", "tree", "--values"], "csharp", "GameEventScript.Tests.Generator.Tree.Wire", CSHARP_GENERATED / "TreeWire.g.cs"),
    (TREE_FIXTURE.parent, [TREE_FIXTURE.name], ["--wire", "tree", "--values"], "swift", "TreeWire", SWIFT_GENERATED / "TreeWire.swift"),
    (TREE_FIXTURE.parent, [TREE_FIXTURE.name], ["--model", "tree", "--values"], "csharp", "GameEventScript.Tests.Generator.Tree.Model", CSHARP_GENERATED / "TreeModel.g.cs"),
    (TREE_FIXTURE.parent, [TREE_FIXTURE.name], ["--model", "tree", "--values"], "swift", "TreeModel", SWIFT_GENERATED / "TreeModel.swift"),
    (STORE_FIXTURE.parent, [STORE_FIXTURE.name], ["--model", "store", "--stores"], "csharp", "GameEventScript.Tests.Generator.Store.Model", CSHARP_GENERATED / "StoreModel.g.cs"),
    (STORE_FIXTURE.parent, [STORE_FIXTURE.name], ["--model", "store", "--stores"], "swift", "StoreModel", SWIFT_GENERATED / "StoreModel.swift"),
    (ARGUMENTS_FIXTURE.parent, [ARGUMENTS_FIXTURE.name], ["--wire", "arguments", "--values"], "csharp", "GameEventScript.Tests.Generator.Arguments.Wire", CSHARP_GENERATED / "ArgumentsWire.g.cs"),
    (ARGUMENTS_FIXTURE.parent, [ARGUMENTS_FIXTURE.name], ["--wire", "arguments", "--values"], "swift", "ArgumentsWire", SWIFT_GENERATED / "ArgumentsWire.swift"),
    (COMPUTED_FIXTURE.parent, [COMPUTED_FIXTURE.name], ["--wire", "computed", "--values"], "csharp", "GameEventScript.Tests.Generator.Computed.Wire", CSHARP_GENERATED / "ComputedWire.g.cs"),
    (COMPUTED_FIXTURE.parent, [COMPUTED_FIXTURE.name], ["--wire", "computed", "--values"], "swift", "ComputedWire", SWIFT_GENERATED / "ComputedWire.swift"),
    (COMPUTED_FIXTURE.parent, [COMPUTED_FIXTURE.name], ["--model", "computed", "--values"], "csharp", "GameEventScript.Tests.Generator.Computed.Model", CSHARP_GENERATED / "ComputedModel.g.cs"),
    (COMPUTED_FIXTURE.parent, [COMPUTED_FIXTURE.name], ["--model", "computed", "--values"], "swift", "ComputedModel", SWIFT_GENERATED / "ComputedModel.swift"),
    (SPATIAL_FIXTURE.parent, [SPATIAL_FIXTURE.name], ["--wire", "spatial", "--values"], "csharp", "GameEventScript.Tests.Generator.Spatial.Wire", CSHARP_GENERATED / "SpatialWire.g.cs"),
    (SPATIAL_FIXTURE.parent, [SPATIAL_FIXTURE.name], ["--wire", "spatial", "--values"], "swift", "SpatialWire", SWIFT_GENERATED / "SpatialWire.swift"),
    (SPATIAL_FIXTURE.parent, [SPATIAL_FIXTURE.name], ["--model", "spatial", "--values", "--bindings"], "csharp", "GameEventScript.Tests.Generator.Spatial.Model", CSHARP_GENERATED / "SpatialModel.g.cs"),
    (SPATIAL_FIXTURE.parent, [SPATIAL_FIXTURE.name], ["--model", "spatial", "--values", "--bindings"], "swift", "SpatialModel", SWIFT_GENERATED / "SpatialModel.swift"),
    (GEOMETRY_FIXTURE.parent, [GEOMETRY_FIXTURE.name], ["--wire", "geometry", "--values"], "csharp", "GameEventScript.Tests.Generator.Geometry.Wire", CSHARP_GENERATED / "GeometryWire.g.cs"),
    (GEOMETRY_FIXTURE.parent, [GEOMETRY_FIXTURE.name], ["--wire", "geometry", "--values"], "swift", "GeometryWire", SWIFT_GENERATED / "GeometryWire.swift"),
    (GEOMETRY_FIXTURE.parent, [GEOMETRY_FIXTURE.name], ["--model", "geometry", "--bindings", "--documents"], "csharp", "GameEventScript.Tests.Generator.Geometry.Model", CSHARP_GENERATED / "GeometryModel.g.cs"),
    (GEOMETRY_FIXTURE.parent, [GEOMETRY_FIXTURE.name], ["--model", "geometry", "--bindings", "--documents"], "swift", "GeometryModel", SWIFT_GENERATED / "GeometryModel.swift"),
    (FAILURES_FIXTURE.parent, [FAILURES_FIXTURE.name], ["--wire", "failures", "--values"], "csharp", "GameEventScript.Tests.Generator.Failures.Wire", CSHARP_GENERATED / "FailuresWire.g.cs"),
    (FAILURES_FIXTURE.parent, [FAILURES_FIXTURE.name], ["--wire", "failures", "--values"], "swift", "FailuresWire", SWIFT_GENERATED / "FailuresWire.swift"),
    (FAILURES_FIXTURE.parent, [FAILURES_FIXTURE.name], ["--model", "failures", "--bindings", "--documents"], "csharp", "GameEventScript.Tests.Generator.Failures.Model", CSHARP_GENERATED / "FailuresModel.g.cs"),
    (FAILURES_FIXTURE.parent, [FAILURES_FIXTURE.name], ["--model", "failures", "--bindings", "--documents"], "swift", "FailuresModel", SWIFT_GENERATED / "FailuresModel.swift"),
    (FREEDATA_FIXTURE.parent, [FREEDATA_FIXTURE.name], ["--model", "freedata", "--values", "--bindings", "--documents"], "csharp", "GameEventScript.Tests.Generator.FreeData.Model", CSHARP_GENERATED / "FreeDataModel.g.cs"),
    (FREEDATA_FIXTURE.parent, [FREEDATA_FIXTURE.name], ["--model", "freedata", "--values", "--bindings", "--documents"], "swift", "FreeDataModel", SWIFT_GENERATED / "FreeDataModel.swift"),
    (VIEWS_FIXTURE.parent, [VIEWS_FIXTURE.name], ["--model", "views", "--values", "--bindings", "--documents"], "csharp", "GameEventScript.Tests.Generator.Views.Model", CSHARP_GENERATED / "ViewsModel.g.cs"),
    (VIEWS_FIXTURE.parent, [VIEWS_FIXTURE.name], ["--model", "views", "--values", "--bindings", "--documents"], "swift", "ViewsModel", SWIFT_GENERATED / "ViewsModel.swift"),
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--model", "packed", "--values"], "csharp", "GameEventScript.Tests.Generator.Packed.Model", CSHARP_GENERATED / "PackedModel.g.cs"),
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--model", "packed", "--values"], "swift", "PackedModel", SWIFT_GENERATED / "PackedModel.swift"),
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--wire", "packed", "--values", "--models", "GameEventScript.Tests.Generator.Packed.Model"], "csharp", "GameEventScript.Tests.Generator.Packed.Wire", CSHARP_GENERATED / "PackedWire.g.cs"),
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--wire", "packed", "--values", "--models", "PackedModel"], "swift", "PackedWire", SWIFT_GENERATED / "PackedWire.swift"),
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--wire", "packed"], "csharp", "GameEventScript.Tests.Generator.Packed.Own", CSHARP_GENERATED / "PackedOwn.g.cs"),
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--wire", "packed"], "swift", "PackedOwn", SWIFT_GENERATED / "PackedOwn.swift"),
    # Models in the global namespace beside wire code in a namespace, where a wire record and a model share a name.
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--model", "packed", "--values"], "csharp", "", CSHARP_GENERATED / "PackedGlobalModel.g.cs"),
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--model", "packed", "--values"], "swift", "", SWIFT_GENERATED / "PackedGlobalModel.swift"),
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--wire", "packed", "--values", "--models", ""], "csharp", "GameEventScript.Tests.Generator.Packed.Global", CSHARP_GENERATED / "PackedGlobalWire.g.cs"),
    (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--wire", "packed", "--values", "--models", ""], "swift", "PackedGlobal", SWIFT_GENERATED / "PackedGlobalWire.swift"),
    # The constants of a network beside the wire code of its route roots.
    (NETWORK_FIXTURE.parent, [NETWORK_FIXTURE.name], ["--root", "Game", "--param", "worldSize=2km"], "csharp", "GameEventScript.Tests.Generator.Network.Wire", CSHARP_GENERATED / "NetworkWire.g.cs"),
    (NETWORK_FIXTURE.parent, [NETWORK_FIXTURE.name], ["--root", "Game", "--param", "worldSize=2km"], "swift", "NetworkWire", SWIFT_GENERATED / "NetworkWire.swift"),
    (VISIBILITY_FIXTURE.parent, [VISIBILITY_FIXTURE.name], [*VISIBILITY_ROOTS, "--values"], "csharp", "GameEventScript.Tests.Generator.Visibility.Wire", CSHARP_GENERATED / "VisibilityWire.g.cs"),
    (VISIBILITY_FIXTURE.parent, [VISIBILITY_FIXTURE.name], [*VISIBILITY_ROOTS, "--values"], "swift", "VisibilityWire", SWIFT_GENERATED / "VisibilityWire.swift"),
    (SETS_FIXTURE.parent, [SETS_FIXTURE.name], ["--model", "sets", "--values"], "csharp", "GameEventScript.Tests.Generator.Sets.Model", CSHARP_GENERATED / "SetsModel.g.cs"),
    (SETS_FIXTURE.parent, [SETS_FIXTURE.name], ["--model", "sets", "--values"], "swift", "SetsModel", SWIFT_GENERATED / "SetsModel.swift"),
    (SETS_FIXTURE.parent, [SETS_FIXTURE.name], ["--wire", "sets", "--values", "--models", "GameEventScript.Tests.Generator.Sets.Model"], "csharp", "GameEventScript.Tests.Generator.Sets.Wire", CSHARP_GENERATED / "SetsWire.g.cs"),
    (SETS_FIXTURE.parent, [SETS_FIXTURE.name], ["--wire", "sets", "--values", "--models", "SetsModel"], "swift", "SetsWire", SWIFT_GENERATED / "SetsWire.swift"),
    # A message model whose type takes a suffix that its message's name does not.
    (SHIELD_FIXTURE.parent, [SHIELD_FIXTURE.name], ["--model", "commands", "--values", "--message-suffix", "Message"], "csharp", "GameEventScript.Tests.Generator.Shield.Model", CSHARP_GENERATED / "ShieldModel.g.cs"),
    (SHIELD_FIXTURE.parent, [SHIELD_FIXTURE.name], ["--model", "commands", "--values", "--message-suffix", "Message"], "swift", "ShieldModel", SWIFT_GENERATED / "ShieldModel.swift"),
    (SHARED_FIXTURE.parent, [SHARED_FIXTURE.name], ["--model", "view", "--values"], "csharp", "GameEventScript.Tests.Generator.Shared.View", CSHARP_GENERATED / "SharedView.g.cs"),
    (SHARED_FIXTURE.parent, [SHARED_FIXTURE.name], ["--model", "data", "--documents", "--use-models", "view=GameEventScript.Tests.Generator.Shared.View"], "csharp",
     "GameEventScript.Tests.Generator.Shared.Data", CSHARP_GENERATED / "SharedData.g.cs"),
    (SHARED_FIXTURE.parent, [SHARED_FIXTURE.name], ["--model", "view", "--values"], "swift", "SharedView", SWIFT_GENERATED / "SharedView.swift"),
    (SHARED_FIXTURE.parent, [SHARED_FIXTURE.name], ["--model", "data", "--documents", "--use-models", "view=SharedView"], "swift", "SharedData", SWIFT_GENERATED / "SharedData.swift"),
    (UNIONS_FIXTURE.parent, [UNIONS_FIXTURE.name], ["--model", "commands", "--values"], "csharp", "GameEventScript.Tests.Generator.Unions.Model", CSHARP_GENERATED / "UnionsModel.g.cs"),
    (UNIONS_FIXTURE.parent, [UNIONS_FIXTURE.name], ["--model", "commands", "--values"], "swift", "UnionsModel", SWIFT_GENERATED / "UnionsModel.swift"),
    (UNIONS_FIXTURE.parent, [UNIONS_FIXTURE.name], ["--wire", "commands", "--values", "--models", "GameEventScript.Tests.Generator.Unions.Model"], "csharp",
     "GameEventScript.Tests.Generator.Unions.Wire", CSHARP_GENERATED / "UnionsWire.g.cs"),
    (UNIONS_FIXTURE.parent, [UNIONS_FIXTURE.name], ["--wire", "commands", "--values", "--models", "UnionsModel"], "swift", "UnionsWire", SWIFT_GENERATED / "UnionsWire.swift"),
    # Quantities that differ by unit, each named after its unit.
    (UNIT_UNIONS_FIXTURE.parent, [UNIT_UNIONS_FIXTURE.name], ["--model", "ui", "--values"], "csharp", "GameEventScript.Tests.Generator.UnitUnions.Model", CSHARP_GENERATED / "UnitUnionsModel.g.cs"),
    (UNIT_UNIONS_FIXTURE.parent, [UNIT_UNIONS_FIXTURE.name], ["--model", "ui", "--values"], "swift", "UnitUnionsModel", SWIFT_GENERATED / "UnitUnionsModel.swift"),
    (UNIT_UNIONS_FIXTURE.parent, [UNIT_UNIONS_FIXTURE.name], ["--wire", "ui", "--values", "--models", "GameEventScript.Tests.Generator.UnitUnions.Model"], "csharp",
     "GameEventScript.Tests.Generator.UnitUnions.Wire", CSHARP_GENERATED / "UnitUnionsWire.g.cs"),
    (UNIT_UNIONS_FIXTURE.parent, [UNIT_UNIONS_FIXTURE.name], ["--wire", "ui", "--values", "--models", "UnitUnionsModel"], "swift", "UnitUnionsWire", SWIFT_GENERATED / "UnitUnionsWire.swift"),
    (REACHED_FIXTURE.parent, [REACHED_FIXTURE.name], ["--wire", "reached", "--values"], "csharp", "GameEventScript.Tests.Generator.Reached.Wire", CSHARP_GENERATED / "ReachedWire.g.cs"),
    (REACHED_FIXTURE.parent, [REACHED_FIXTURE.name], ["--wire", "reached", "--values"], "swift", "ReachedWire", SWIFT_GENERATED / "ReachedWire.swift"),
    (FILLS_FIXTURE.parent, [FILLS_FIXTURE.name], ["--model", "fills", "--values"], "csharp", "GameEventScript.Tests.Generator.Fills.Model", CSHARP_GENERATED / "FillsModel.g.cs"),
    (FILLS_FIXTURE.parent, [FILLS_FIXTURE.name], ["--model", "fills", "--values"], "swift", "FillsModel", SWIFT_GENERATED / "FillsModel.swift"),
    (SENSED_FIXTURE.parent, [SENSED_FIXTURE.name], ["--model", "sensed", "--values"], "csharp", "GameEventScript.Tests.Generator.Sensed.Model", CSHARP_GENERATED / "SensedModel.g.cs"),
    (SENSED_FIXTURE.parent, [SENSED_FIXTURE.name], ["--model", "sensed", "--values"], "swift", "SensedModel", SWIFT_GENERATED / "SensedModel.swift"),
    (TAGSETS_FIXTURE.parent, [TAGSETS_FIXTURE.name], ["--model", "tagsets", "--values"], "swift", "TagSetsModel", SWIFT_GENERATED / "TagSetsModel.swift"),
    (SCANNER_FIXTURE.parent, [SCANNER_FIXTURE.name], ["--model", "scanner", "--values"], "csharp", "GameEventScript.Tests.Generator.Scanner.Model", CSHARP_GENERATED / "ScannerModel.g.cs"),
    (SCANNER_FIXTURE.parent, [SCANNER_FIXTURE.name], ["--model", "scanner", "--values"], "swift", "ScannerModel", SWIFT_GENERATED / "ScannerModel.swift"),
    (CONTACTS_FIXTURE.parent, [CONTACTS_FIXTURE.name], ["--model", "contacts", "--values"], "csharp", "GameEventScript.Tests.Generator.Contacts.Model", CSHARP_GENERATED / "ContactsModel.g.cs"),
    (CONTACTS_FIXTURE.parent, [CONTACTS_FIXTURE.name], ["--model", "contacts", "--values"], "swift", "ContactsModel", SWIFT_GENERATED / "ContactsModel.swift"),
    (INTEGERS_FIXTURE.parent, [INTEGERS_FIXTURE.name], ["--model", "integers", "--values"], "csharp", "GameEventScript.Tests.Generator.Integers.Model", CSHARP_GENERATED / "IntegersModel.g.cs"),
    (INTEGERS_FIXTURE.parent, [INTEGERS_FIXTURE.name], ["--model", "integers", "--values"], "swift", "IntegersModel", SWIFT_GENERATED / "IntegersModel.swift"),
    (INTEGERS_FIXTURE.parent, [INTEGERS_FIXTURE.name], ["--wire", "integers", "--values", "--models", "GameEventScript.Tests.Generator.Integers.Model"], "csharp",
     "GameEventScript.Tests.Generator.Integers.Wire", CSHARP_GENERATED / "IntegersWire.g.cs"),
    (INTEGERS_FIXTURE.parent, [INTEGERS_FIXTURE.name], ["--wire", "integers", "--values", "--models", "IntegersModel"], "swift", "IntegersWire", SWIFT_GENERATED / "IntegersWire.swift"),
    (RADAR_FIXTURE.parent, [RADAR_FIXTURE.name], ["--model", "radar", "--documents"], "csharp", "GameEventScript.Tests.Generator.Radar.Model", CSHARP_GENERATED / "RadarModel.g.cs"),
    (RADAR_FIXTURE.parent, [RADAR_FIXTURE.name], ["--model", "radar", "--documents"], "swift", "RadarModel", SWIFT_GENERATED / "RadarModel.swift"),
    (RADAR_FIXTURE.parent, [RADAR_FIXTURE.name], ["--wire", "radar", "--values", "--models", "GameEventScript.Tests.Generator.Radar.Model"], "csharp",
     "GameEventScript.Tests.Generator.Radar.Wire", CSHARP_GENERATED / "RadarWire.g.cs"),
    (RADAR_FIXTURE.parent, [RADAR_FIXTURE.name], ["--wire", "radar", "--values", "--models", "RadarModel"], "swift", "RadarWire", SWIFT_GENERATED / "RadarWire.swift"),
    (TEMPORAL_FIXTURE.parent, [TEMPORAL_FIXTURE.name], ["--model", "temporal", "--values", "--documents"], "csharp", "GameEventScript.Tests.Generator.Temporal.Model", CSHARP_GENERATED / "TemporalModel.g.cs"),
    (TEMPORAL_FIXTURE.parent, [TEMPORAL_FIXTURE.name], ["--model", "temporal", "--values", "--documents"], "swift", "TemporalModel", SWIFT_GENERATED / "TemporalModel.swift"),
    (TEMPORAL_FIXTURE.parent, [TEMPORAL_FIXTURE.name], ["--wire", "temporal", "--values", "--models", "GameEventScript.Tests.Generator.Temporal.Model"], "csharp",
     "GameEventScript.Tests.Generator.Temporal.Wire", CSHARP_GENERATED / "TemporalWire.g.cs"),
    (TEMPORAL_FIXTURE.parent, [TEMPORAL_FIXTURE.name], ["--wire", "temporal", "--values", "--models", "TemporalModel"], "swift", "TemporalWire", SWIFT_GENERATED / "TemporalWire.swift"),
    (OPEN, ["open.gess"], ["--model", "open", "--bindings", "--stores"], "csharp", OPEN_SPACE + "Model", CSHARP_GENERATED / "OpenModel.g.cs"),
    (OPEN, ["open.gess"], ["--model", "open", "--bindings", "--stores"], "swift", "OpenModel", SWIFT_GENERATED / "OpenModel.swift"),
    (OPEN, ["open.gess", "openwire.gess"], ["--model", "openwire", "--values"], "csharp", OPEN_SPACE + "Full", CSHARP_GENERATED / "OpenFull.g.cs"),
    (OPEN, ["open.gess", "openwire.gess"], ["--model", "openwire", "--values"], "swift", "OpenFull", SWIFT_GENERATED / "OpenFull.swift"),
    (OPEN, ["open.gess", "openwire.gess"], ["--wire", "open", "--values", "--models", OPEN_SPACE + "Full"], "csharp", OPEN_SPACE + "Wire", CSHARP_GENERATED / "OpenWire.g.cs"),
    (OPEN, ["open.gess", "openwire.gess"], ["--wire", "open", "--values", "--models", "OpenFull"], "swift", "OpenWire", SWIFT_GENERATED / "OpenWire.swift"),
    (OPEN, ["open.gess", "opencontent.gess"], ["--model", "open", "--stores"], "csharp", OPEN_SPACE + "Content", CSHARP_GENERATED / "OpenContent.g.cs"),
    (OPEN, ["open.gess", "opencontent.gess"], ["--model", "open", "--stores"], "swift", "OpenContent", SWIFT_GENERATED / "OpenContent.swift"),
)
TYPESCRIPT_GENERATED = ROOT / "implementation/typescript/Generated"
# The checked-in TypeScript code, which both CLIs must find current: (directory, files, selection, file).
TYPESCRIPT_GOLDENS = (
    (GOLDEN_FIXTURE.parent, [GOLDEN_FIXTURE.name], ["--root", "Fleet", "--param", "worldSize=2km"], TYPESCRIPT_GENERATED / "Fleet.ts"),
    (NETWORK_FIXTURE.parent, [NETWORK_FIXTURE.name], ["--root", "Game", "--param", "worldSize=2km"], TYPESCRIPT_GENERATED / "NetworkWire.ts"),
    (VISIBILITY_FIXTURE.parent, [VISIBILITY_FIXTURE.name], VISIBILITY_ROOTS, TYPESCRIPT_GENERATED / "VisibilityWire.ts"),
    # A network of several views, whose client the network views test drives.
    (NETWORK_VIEWS_FIXTURE.parent, [NETWORK_VIEWS_FIXTURE.name], ["--root", "Office"], TYPESCRIPT_GENERATED / "NetworkViewsWire.ts"),
    (TREE_FIXTURE.parent, [TREE_FIXTURE.name], ["--wire", "tree"], TYPESCRIPT_GENERATED / "TreeWire.ts"),
    (TREE_FIXTURE.parent, [TREE_FIXTURE.name], ["--model", "tree"], TYPESCRIPT_GENERATED / "TreeModel.ts"),
    (GEOMETRY_FIXTURE.parent, [GEOMETRY_FIXTURE.name], ["--wire", "geometry"], TYPESCRIPT_GENERATED / "GeometryWire.ts"),
    (GEOMETRY_FIXTURE.parent, [GEOMETRY_FIXTURE.name], ["--model", "geometry"], TYPESCRIPT_GENERATED / "GeometryModel.ts"),
    (FAILURES_FIXTURE.parent, [FAILURES_FIXTURE.name], ["--wire", "failures"], TYPESCRIPT_GENERATED / "FailuresWire.ts"),
    (FAILURES_FIXTURE.parent, [FAILURES_FIXTURE.name], ["--model", "failures"], TYPESCRIPT_GENERATED / "FailuresModel.ts"),
    (COMPUTED_FIXTURE.parent, [COMPUTED_FIXTURE.name], ["--wire", "computed"], TYPESCRIPT_GENERATED / "ComputedWire.ts"),
    (COMPUTED_FIXTURE.parent, [COMPUTED_FIXTURE.name], ["--model", "computed"], TYPESCRIPT_GENERATED / "ComputedModel.ts"),
    # The models of the store states that the static store test reads from conformance/fixtures/StoreExport.
    (STORE_FIXTURE.parent, [STORE_FIXTURE.name], ["--model", "store"], TYPESCRIPT_GENERATED / "StoreModel.ts"),
    # Optional Lists that the model test keeps absent unless given.
    (VIEWS_FIXTURE.parent, [VIEWS_FIXTURE.name], ["--model", "views"], TYPESCRIPT_GENERATED / "ViewsModel.ts"),
    # Quantities that differ by unit, each named after its unit.
    (UNIT_UNIONS_FIXTURE.parent, [UNIT_UNIONS_FIXTURE.name], ["--wire", "ui"], TYPESCRIPT_GENERATED / "UnitUnionsWire.ts"),
    (UNIT_UNIONS_FIXTURE.parent, [UNIT_UNIONS_FIXTURE.name], ["--model", "ui"], TYPESCRIPT_GENERATED / "UnitUnionsModel.ts"),
    # Filled Lists that a model takes when a value leaves them out.
    (FILLS_FIXTURE.parent, [FILLS_FIXTURE.name], ["--model", "fills"], TYPESCRIPT_GENERATED / "FillsModel.ts"),
    # Ranges per power in meters per watt, which the radar model test reads from the bytes of the other ports.
    (RADAR_FIXTURE.parent, [RADAR_FIXTURE.name], ["--wire", "radar"], TYPESCRIPT_GENERATED / "RadarWire.ts"),
    (RADAR_FIXTURE.parent, [RADAR_FIXTURE.name], ["--model", "radar"], TYPESCRIPT_GENERATED / "RadarModel.ts"),
    # Date and time values, which the temporal model test reads from the bytes of the other ports.
    (TEMPORAL_FIXTURE.parent, [TEMPORAL_FIXTURE.name], ["--wire", "temporal"], TYPESCRIPT_GENERATED / "TemporalWire.ts"),
    (TEMPORAL_FIXTURE.parent, [TEMPORAL_FIXTURE.name], ["--model", "temporal"], TYPESCRIPT_GENERATED / "TemporalModel.ts"),
)
BUILD_SCHEMA = ROOT / "implementation/schemas/build/GesBuild.gess"
# The models of GES's own schemas that the CLIs embed, split by file, which both CLIs must find current:
# (directory, files, selection, language, namespace, output directory).
BUILTIN_GOLDENS = (
    (BUILD_SCHEMA.parent, [BUILD_SCHEMA.name], ["--model", "build", "--documents", "--schemas", "GesBuildSchemas"], "csharp", "GameEventScript.Tool.Build",
     ROOT / "implementation/csharp/GameEventScript.Tool/src/Generated/Build"),
    (BUILD_SCHEMA.parent, [BUILD_SCHEMA.name], ["--model", "build", "--documents", "--schemas", "GesBuildSchemas"], "swift", "Build",
     ROOT / "implementation/swift/GameEventScriptTool/Sources/GameEventScriptTool/Generated/Build"),
)
# The layouts of the role fixture, which both CLIs must print identically.
ROLE_LAYOUTS = (["--wire", "world", "--param", "worldWidth=2000m"], ["--wire", "panels"], ["--model", "view"])
# Handle ids and parts of named types, which both layouts name and the model layout lists: (files, selection).
NAMED_IDS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/namedids.gess"
# Ids of several values, whose layouts carry the form of the id.
IDS_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/ids.gess"
FIXTURE_LAYOUTS = (([NAMED_IDS_FIXTURE.name], ["--model", "view"]), ([NAMED_IDS_FIXTURE.name], ["--root", "View"]), ([NETWORK_VIEWS_FIXTURE.name], ["--root", "Office"]),
                   ([IDS_FIXTURE.name], ["--wire", "ids"]), ([IDS_FIXTURE.name], ["--model", "ids"]))


def stale_goldens(csharp, swift):
    """The checked-in files that a CLI does not find current."""
    stale = []
    for directory, files, selection, language, space, path in GOLDENS:
        for name, command in (("C#", csharp), ("Swift", swift)):
            run = subprocess.run([*command, "schema", "generate", *files, *selection, "--language", language, "--namespace", space, "--access", "internal", "-o", str(path), "--check"],
                                 cwd=directory, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
            if run.returncode != 0:
                stale.append(f"{name} CLI: {path.relative_to(ROOT)} is not current: {run.stderr.decode('utf-8', 'replace').strip()}")
    for directory, files, selection, language, space, path in BUILTIN_GOLDENS:
        for name, command in (("C#", csharp), ("Swift", swift)):
            run = subprocess.run([*command, "schema", "generate", *files, *selection, "--language", language, "--namespace", space, "--access", "internal", "-d", str(path),
                                  "--split", "file", "--check"], cwd=directory, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
            if run.returncode != 0:
                stale.append(f"{name} CLI: {path.relative_to(ROOT)} is not current: {run.stderr.decode('utf-8', 'replace').strip()}")
    for directory, files, selection, path in TYPESCRIPT_GOLDENS:
        for name, command in (("C#", csharp), ("Swift", swift)):
            run = subprocess.run([*command, "schema", "generate", *files, *selection, "--language", "typescript", "-o", str(path), "--check"],
                                 cwd=directory, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
            if run.returncode != 0:
                stale.append(f"{name} CLI: {path.relative_to(ROOT)} is not current: {run.stderr.decode('utf-8', 'replace').strip()}")
    return stale


# Split output of the role fixture: (selection, language, namespace), each split by schema and by file.
ROLE_SPLITS = ((["--wire", "world", "--param", "worldWidth=2000m", "--values"], "csharp", "Roles.Wire"),
               (["--wire", "world", "--param", "worldWidth=2000m", "--values"], "swift", "Roles.Wire"),
               (["--model", "view", "--bindings", "--values"], "csharp", "Roles.Model"),
               (["--model", "view", "--bindings", "--values"], "swift", "Roles.Model"),
               # TypeScript imports per file what each one names, and its models hold their own value conversions.
               (["--wire", "world", "--param", "worldWidth=2000m"], "typescript", "Roles.Wire"),
               (["--model", "view"], "typescript", "Roles.Model"),
               # Namespaces that another generation declares: the manifest names the option, and the files extend `Roles`.
               (["--model", "view", "--extend-namespace", "Roles"], "swift", "Roles.View"))
# Handle types declared in a source of their own, reached by roots of a third source directly and through a state: split
# output puts each `<Name>Handle` into the declaring source's file or into a file of its own, wire code beside models too.
HANDLE_SPLIT = ROOT / "conformance/fixtures/SchemaGeneration/handlesplit"
HANDLE_SPLIT_FILES = ["States.gess", "Handles.gess", "Commands.gess"]
HANDLE_SPLITS = tuple(entry for language in ("csharp", "swift") for entry in (
    (["--model", "commands", "--bindings", "--values"], language, "Handles.Model"),
    (["--wire", "commands", "--values"], language, "Handles.Wire"),
    (["--wire", "commands", "--values", "--models", "Handles.Model"], language, "Handles.Net"))) \
    + ((["--model", "commands", "--extend-namespace", "Handles"], "swift", "Handles.Copy"),
       (["--model", "commands"], "typescript", "Handles.Model"),
       (["--wire", "commands"], "typescript", "Handles.Wire"))
# Typed stores have no declaration of their own: split output puts each `<Name>Store` beside its `<Name>Handle`.
STORE_SPLITS = tuple((["--model", "store", "--stores"], language, "Stores.Model") for language in ("csharp", "swift"))
SPLIT_OUTPUTS = tuple((ROLES, ROLE_FILES, *entry) for entry in ROLE_SPLITS) + tuple((HANDLE_SPLIT, HANDLE_SPLIT_FILES, *entry) for entry in HANDLE_SPLITS) \
    + tuple((STORE_FIXTURE.parent, [STORE_FIXTURE.name], *entry) for entry in STORE_SPLITS)


def role_splits(csharp, swift, work):
    """The split output of the role and handle fixtures, compared between the CLIs file by file."""
    differences = []
    for index, (fixture, files, selection, language, space) in enumerate(SPLIT_OUTPUTS):
        for split in ("schema", "file"):
            directories = [work / f"split-{index}-{split}-{name}" for name in ("csharp", "swift")]
            for command, directory in zip((csharp, swift), directories):
                run = subprocess.run([*command, "schema", "generate", *files, *selection, "--language", language, "--namespace", space, "--out-dir", str(directory), "--split", split],
                                     cwd=fixture, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
                if run.returncode != 0:
                    differences.append(f"split {split} {language} {' '.join(selection)}: {run.stderr.decode('utf-8', 'replace').strip()}")
            found = directory_difference(*directories)
            if found:
                differences.append(f"split {split} {language} {' '.join(selection)}: {found}")
    return differences


# Named schema sets and suffixed message types: (directory, files, selection, language, namespace), each generated as one file by both CLIs.
SET_OUTPUTS = tuple((directory, files, selection, language, space)
                    for directory, files, selection, space in (
                        (ROLES, ROLE_FILES, ["--wire", "world", "--param", "worldWidth=2000m", "--values", "--schemas", "RoleSchemas"], "RoleSet.Wire"),
                        (ROLES, ROLE_FILES, ["--model", "view", "--values", "--use-schemas", "RoleSet.Wire.RoleSchemas"], "RoleModels"),
                        (ROLES, ROLE_FILES, ["--model", "view", "--documents", "--schemas", "ViewSchemas"], "RoleView"),
                        (NETWORK_FIXTURE.parent, [NETWORK_FIXTURE.name], ["--all-roots", "--param", "worldSize=64m", "--values", "--schemas", "GameSchemas"], "SetGame"),
                        (NETWORK_FIXTURE.parent, [NETWORK_FIXTURE.name], ["--root", "Game", "--param", "worldSize=64m", "--use-schemas", "SetGame.GameSchemas"], "SetGameUse"),
                        (NETWORK_VIEWS_FIXTURE.parent, [NETWORK_VIEWS_FIXTURE.name], ["--root", "Office", "--root", "Workflow", "--root", "Account", "--root", "Personal", "--values"], "NetworkViews"),
                        # Three model generations that build on each other through repeated --use-models.
                        (SHARED_FIXTURE.parent, ["sharedchain.gess"], ["--model", "data", "--values", "--use-models", "view=ChainView"], "ChainData"),
                        (SHARED_FIXTURE.parent, ["sharedchain.gess"], ["--model", "events", "--documents", "--use-models", "view=ChainView", "--use-models", "data=ChainData"],
                         "ChainEvents"),
                        # Open schemas behind an embedded set of their own, behind one of another generation, and with models of another generation.
                        (OPEN, ["open.gess"], ["--model", "open", "--values", "--schemas", "OpenSchemas"], "OpenSets"),
                        (OPEN, ["open.gess"], ["--model", "open", "--documents", "--use-schemas", "OpenSets.OpenSchemas"], "OpenUse"),
                        (OPEN, ["open.gess"], ["--model", "open"], "OpenPlain"),
                        (OPEN, ["open.gess", "openwire.gess"], ["--model", "openwire", "--values", "--use-models", "open=OpenSets"], "OpenOver"))
                    for language in ("csharp", "swift")) \
    + ((NETWORK_FIXTURE.parent, [NETWORK_FIXTURE.name], ["--root", "Game", "--param", "worldSize=64m", "--values", "--schemas", "GameSchemas", "--import", "Foundation", "--import", "Shared"], "swift", "SetImports"),) \
    + tuple((MESSAGES_FIXTURE.parent, [MESSAGES_FIXTURE.name], ["--root", ":Game", "--values", "--message-suffix", "Message"], language, "Suffixed") for language in ("csharp", "swift")) \
    + tuple((directory, files, selection, "typescript", "") for directory, files, selection in (
        (MESSAGES_FIXTURE.parent, [MESSAGES_FIXTURE.name], ["--root", ":Game", "--message-suffix", "Message"]),
        (NETWORK_FIXTURE.parent, [NETWORK_FIXTURE.name], ["--all-roots", "--param", "worldSize=64m"]),
        (NETWORK_VIEWS_FIXTURE.parent, [NETWORK_VIEWS_FIXTURE.name], ["--root", "Office", "--root", "Workflow", "--root", "Account", "--root", "Personal"]),
        (UNIONS_FIXTURE.parent, [UNIONS_FIXTURE.name], ["--model", "commands"]),
        (UNIONS_FIXTURE.parent, [UNIONS_FIXTURE.name], ["--wire", "commands"]),
        (SETS_FIXTURE.parent, [SETS_FIXTURE.name], ["--model", "sets"]),
        (SETS_FIXTURE.parent, [SETS_FIXTURE.name], ["--wire", "sets"]),
        (SPATIAL_FIXTURE.parent, [SPATIAL_FIXTURE.name], ["--model", "spatial"]),
        (SPATIAL_FIXTURE.parent, [SPATIAL_FIXTURE.name], ["--wire", "spatial"]),
        (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--model", "packed"]),
        (PACKED_FIXTURE.parent, [PACKED_FIXTURE.name], ["--wire", "packed"]),
        (STORE_FIXTURE.parent, [STORE_FIXTURE.name], ["--model", "store"]),
        (VIEWS_FIXTURE.parent, [VIEWS_FIXTURE.name], ["--model", "views"]),
        (FREEDATA_FIXTURE.parent, [FREEDATA_FIXTURE.name], ["--model", "freedata"]),
        (ARGUMENTS_FIXTURE.parent, [ARGUMENTS_FIXTURE.name], ["--wire", "arguments"]),
        (OPEN, ["open.gess"], ["--model", "open"]),
        (OPEN, ["open.gess", "openwire.gess"], ["--wire", "open"]))) \
    + tuple((SHIELD_FIXTURE.parent, [SHIELD_FIXTURE.name], [*selection, "--values", "--schemas", "Schemas", "--models", "Commands"], language, "Wire")
            for selection in (["--wire", "default"], ["--wire", "default", "--message-suffix", "Message"]) for language in ("csharp", "swift")) \
    + tuple((COMPONENTS_FIXTURE.parent, [COMPONENTS_FIXTURE.name], [*selection, "--message-suffix", "Message"], language, space)
            for selection, space in ((["--model", "default", "--values"], "ComponentModel"), (["--wire", "default", "--values", "--models", "ComponentModel"], "ComponentWire"))
            for language in ("csharp", "swift")) \
    + tuple((NAMES_FIXTURE.parent, [NAMES_FIXTURE.name], [*selection, *more], language, space)
            for selection, more, space in ((["--model", "names"], ["--values"], "NamesModel"), (["--model", "names"], ["--values", "--bindings"], "NamesBound"),
                                           (["--wire", "names"], ["--values", "--models", "NamesModel"], "NamesWire"))
            for language in ("csharp", "swift")) \
    + tuple((NAMES_FIXTURE.parent, [NAMES_FIXTURE.name], [role, "names"], "typescript", "") for role in ("--model", "--wire")) \
    + tuple((IDS_FIXTURE.parent, [IDS_FIXTURE.name], selection, language, space)
            for selection, space in ((["--wire", "ids", "--values"], "IdsWire"), (["--wire", "ids", "--values", "--schemas", "IdsSchemas"], "IdsSet"), (["--model", "ids", "--values"], "IdsModel"))
            for language in ("csharp", "swift")) \
    + tuple((IDS_FIXTURE.parent, [IDS_FIXTURE.name], [role, "ids"], "typescript", "") for role in ("--model", "--wire"))


def set_outputs(csharp, swift, work):
    """The generated code of named schema sets, compared between the CLIs."""
    differences = []
    for index, (directory, files, selection, language, space) in enumerate(SET_OUTPUTS):
        paths = [work / f"set-{index}-{name}.txt" for name in ("csharp", "swift")]
        for command, path in zip((csharp, swift), paths):
            run = subprocess.run([*command, "schema", "generate", *files, *selection, "--language", language, "--namespace", space, "-o", str(path)],
                                 cwd=directory, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
            if run.returncode != 0:
                differences.append(f"set {language} {' '.join(selection)}: {run.stderr.decode('utf-8', 'replace').strip()}")
        if all(path.exists() for path in paths) and paths[0].read_bytes() != paths[1].read_bytes():
            differences.append(f"set {language} {' '.join(selection)}: the generated code differs")
    return differences


def role_layouts(csharp, swift):
    """The role fixture's layouts by group and the fixture layouts, compared between the CLIs."""
    differences = []
    runs_of = [(ROLES, ROLE_FILES, selection) for selection in ROLE_LAYOUTS] + [(NAMED_IDS_FIXTURE.parent, files, selection) for files, selection in FIXTURE_LAYOUTS]
    for directory, files, selection in runs_of:
        runs = [subprocess.run([*command, "schema", "layout", *files, *selection], cwd=directory, capture_output=True, check=False, timeout=TIMEOUT_SECONDS) for command in (csharp, swift)]
        found = difference(outcome(runs[0]), outcome(runs[1])) or (None if runs[0].returncode == 0 else f"C# failed: {runs[0].stderr.decode('utf-8', 'replace').strip()}")
        if found:
            differences.append(f"layout {' '.join(selection)}: {found}")
    return differences


# A network whose client owns stores, which TypeScript generation warns about, and the runs whose stderr both CLIs must
# print alike: (selection, the warning codes stderr must hold).
WARNING_SOURCE = ("wire schema :World as { tick: :Number integer between 0 and 9 }\nschema :Contact as { label: :Text max 8 }\n"
                  "handle @Unit of :Contact with id :Number integer between 0 and 9\nhandle @Target of :Contact with id :Number integer between 0 and 9\n"
                  "handle @Far of :Contact with id :Number integer between 0 and 9\nmodel schema :Panel as { on: :Boolean }\n"
                  "network :Game as {\n  server publishes :World latest\n  server owns @Unit\n  client owns @Target\n  client owns @Far accepting changes from server\n}\n")
WARNING_RUNS = ((["--root", "Game", "--language", "typescript"], ["generate.clientOwnedStore"]),
                (["--root", "Game", "--language", "typescript", "--access", "internal"], ["cli.ignoredAccess", "generate.clientOwnedStore"]),
                (["--root", "Game", "--language", "typescript", "-d", "out"], ["generate.clientOwnedStore"]),
                (["--model", "default", "--language", "typescript", "--access", "public"], ["cli.ignoredAccess"]),
                (["--root", "Game", "--language", "csharp", "--access", "internal"], []),
                (["--root", "Game", "--language", "swift"], []))


def warning_outputs(csharp, swift, work):
    """The runs whose warnings differ between the CLIs or from the expected codes."""
    differences = []
    for index, (selection, codes) in enumerate(WARNING_RUNS):
        directory = work / f"warnings{index}"
        directory.mkdir()
        (directory / "game.gess").write_text(WARNING_SOURCE, encoding="utf-8")
        runs = [subprocess.run([*command, "schema", "generate", "game.gess", *selection], cwd=directory, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
                for command in (csharp, swift)]
        name = "warnings " + " ".join(selection)
        for label, run in zip(("C#", "Swift"), runs):
            found = re.findall(r"warning ([a-z]+\.[A-Za-z]+):", run.stderr.decode("utf-8", "replace"))
            if run.returncode != 0 or found != codes:
                differences.append(f"{name}: {label} CLI exits {run.returncode} with warnings {found}, expected 0 with {codes}")
        found = warning_difference(runs[0], runs[1])
        if found:
            differences.append(f"{name}: {found}")
    return differences


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--csharp", type=Path, default=CSHARP_CLI, help="C# GameEventScript.Tool.dll")
    parser.add_argument("--swift", type=Path, default=SWIFT_CLI, help="Swift ges executable")
    parser.add_argument("--self-test", action="store_true", help="only check the comparison with negative controls")
    parser.add_argument("--update-baseline", action="store_true", help="record the digests of the current outputs")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return 0
    paths = sorted((ROOT / "conformance/suites").rglob("*.md"))
    items = inputs(paths)
    with tempfile.TemporaryDirectory() as temporary, ThreadPoolExecutor(max_workers=os.cpu_count() or 4) as pool:
        work = Path(temporary)
        results = list(pool.map(lambda pair: compare(pair[0], pair[1], ["dotnet", str(args.csharp)], [str(args.swift)], work), enumerate(items)))
        splits = role_splits(["dotnet", str(args.csharp)], [str(args.swift)], work) + set_outputs(["dotnet", str(args.csharp)], [str(args.swift)], work) \
            + warning_outputs(["dotnet", str(args.csharp)], [str(args.swift)], work)
    differences = [line for result, _ in results for line in result] + baseline_differences([entry for _, found in results for entry in found], args.update_baseline) + stale_goldens(["dotnet", str(args.csharp)], [str(args.swift)]) \
        + role_layouts(["dotnet", str(args.csharp)], [str(args.swift)]) + splits
    for line in differences:
        print(line)
    print(f"{len(items)} schema inputs, {2 * len(items)} layouts and {3 * len(items)} generated sources, {len(ROLE_LAYOUTS) + len(FIXTURE_LAYOUTS)} role and fixture layouts, {2 * len(SPLIT_OUTPUTS)} split outputs, {len(SET_OUTPUTS)} schema set outputs, {len(WARNING_RUNS)} warning runs, {len(GOLDENS) + len(TYPESCRIPT_GOLDENS)} checked-in files, {len(BUILTIN_GOLDENS)} built-in model directories: {len(differences)} port differences")
    return 1 if differences else 0


if __name__ == "__main__":
    sys.exit(main())
