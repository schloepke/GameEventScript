#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Check generated schema code against the shared corpus in C# and Swift.

The schemaApi cases with literal parameters name a root and give bytes to decode, bytes a value encodes to, a key, or a
delta to encode or decode. For every such schema the C# CLI generates C# and Swift, which compile into one C# program
(C# 9, warnings as errors) and one Swift executable (Swift 6 language mode, warnings as errors). Each program decodes the
given bytes with the generated type and writes the record again: an expected error must have the same code and path, a
valid record the same byte count and the same bytes, or the encoded bytes of the case where it also encodes a value. A delta is encoded from the decoded record and baseline, and decoded
against the baseline into the expected record. Operations on types without delta methods are counted as skipped.
The programs check shared baselines (GES_CHECK_SHARING); the unchecked form of release builds also compiles in both
languages, and a small C# program holds its remaining guarantee on the fleet fixture, qualified by a control without the
guard that must fail. --self-test qualifies the comparison.

Every run regenerates all sources and projects into a fresh artifacts/generated-schemas. The C# and Swift builds run in the
reusable cache artifacts/generated-schemas-build, which receives only the generated files whose bytes changed, so unchanged
generated code and an unchanged Runtime rebuild incrementally; files the generation no longer writes leave the cache.
Deleting the cache forces a cold build.
"""
import argparse
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "conformance/runner"))
from core.corpus import read_corpus  # noqa: E402

sys.path.insert(0, str(ROOT / "scripts"))
from verification_workspace import sync_build_inputs  # noqa: E402

CSHARP_CLI = ROOT / "artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"
TYPESCRIPT_TOOLS = ROOT / "implementation/typescript/node_modules/.bin"
WORK = ROOT / "artifacts/generated-schemas"
# The reusable build cache: generated inputs mirrored from WORK, the C# artifacts of all projects and the Swift build.
BUILD = ROOT / "artifacts/generated-schemas-build"
CSHARP_BUILD = BUILD / "csharp-artifacts"
CODE = re.compile(r"error ([a-z]+\.[A-Za-z]+)")
FLEET_FIXTURE = ROOT / "conformance/fixtures/SchemaGeneration/fleet.gess"
GENERATED_CSHARP = ROOT / "implementation/csharp/GameEventScript.Generator/tests/Generated"
ROLES = ROOT / "conformance/fixtures/SchemaGeneration/roles"
ROLE_FILES = ["World.gess", "Panels.gess", "View.gess"]
PACKED = ROOT / "conformance/fixtures/SchemaGeneration/packed.gess"
SHARED = ROOT / "conformance/fixtures/SchemaGeneration/sharedmodels.gess"
# Split wire code in a namespace beside split models in the global namespace, which share packed types and convert directly:
# their extensions must stand at file scope, and a wire record and a model of one name must not hide each other.
# A second wire generation, split by schema, shares the same models: each declares the wire members of a shared packed
# root in its own namespace, and the models gain one init(wire:) per wire namespace.
PACKED_SPLITS = ((["--model", "packed", "--values"], "", "PackedSplitModel", "file"),
                 (["--wire", "packed", "--values", "--models", ""], "PackedSplit", "PackedSplitWire", "file"),
                 (["--wire", "packed", "--values", "--models", ""], "PackedSchemaSplit", "PackedSchemaSplitWire", "schema"),
                 # Namespaces that share their first component: the models declare `Game`, the wire code extends it as it
                 # shares it with the models, and a second model generation extends it as asked.
                 (["--model", "packed", "--values"], "Game.Model", "GameModel", "schema"),
                 (["--wire", "packed", "--values", "--models", "Game.Model"], "Game.Wire", "GameWire", "file"),
                 (["--model", "packed", "--extend-namespace", "Game"], "Game.Copy", "GameCopy", "file"),
                 # Wire code whose whole namespace the models' namespace begins with extends `Game` itself.
                 (["--wire", "packed", "--values", "--models", "Game.Model"], "Game", "GameRoot", "schema"),
                 # Script bindings of packed models, whose records are value types.
                 (["--model", "packed", "--values", "--bindings"], "Bound.Model", "BoundModel", "file"))
# Single Swift files whose names Swift lookup must not confuse, each group in a target of its own: wire code in a namespace
# that continues the models' one beside the model type Cell, a later wire component named like the models' namespace, and
# with models in the global namespace a later wire component named like the packed type that the wire code names bare.
HIDING = (("HidingPrefix", ((["--model", "packed"], "Cell"),
                            (["--wire", "packed", "--models", "Cell"], "Cell.Net"),
                            (["--model", "packed"], "Shared"),
                            (["--wire", "packed", "--models", "Shared"], "Net.Shared"))),
          ("HidingGlobal", ((["--model", "packed"], ""),
                            (["--wire", "packed", "--models", ""], "Wire.Cell"))),
          # Models at the top level of a module, whose parts a model generation in a namespace uses unqualified.
          ("SharedTop", ((["--model", "view", "--values"], "", SHARED),
                         (["--model", "data", "--documents", "--use-models", "view="], "SharedTop", SHARED))))
# Split output of the role fixture: each split once for wire code and once for models, so that the files of one generation
# reach each other's types and helpers and the shared file declares the namespace, nested for two of them.
SPLITS = (("schema", ["--wire", "world", "--param", "worldWidth=2000m", "--values"], "SchemaSplit.Wire"),
          ("file", ["--wire", "world", "--param", "worldWidth=2000m", "--values"], "FileSplitWire"),
          ("schema", ["--model", "view", "--bindings", "--values"], "SchemaSplitModel"),
          ("file", ["--model", "view", "--values"], "FileSplit.Model"))
# Split output of the handle fixture, whose handle types another source declares than the roots and states: each
# `<Name>Handle` lands in the declaring source's file or in a file of its own, and wire code reaches the models' handles.
HANDLE_SPLIT = ROOT / "conformance/fixtures/SchemaGeneration/handlesplit"
HANDLE_SPLIT_FILES = ["States.gess", "Handles.gess", "Commands.gess"]
HANDLE_SPLITS = (("file", ["--model", "commands", "--bindings", "--values"], "HandleSplit.Model"),
                 ("schema", ["--wire", "commands", "--values", "--models", "HandleSplit.Model"], "HandleSplit.Net"),
                 ("schema", ["--model", "commands", "--values"], "HandleSchemaSplitModel"),
                 ("file", ["--wire", "commands", "--values"], "HandleFileSplitWire"))
# Named schema sets: a wire generation declares the set, split output puts it into the shared file, and a model generation
# of the same sources in another namespace uses it for its documents.
SETS = ((ROLES, ROLE_FILES, ["--wire", "world", "--param", "worldWidth=2000m", "--values", "--schemas", "RoleSchemas"], "RoleSet.Wire", "SetRolesWire", "file"),
        (ROLES, ROLE_FILES, ["--model", "view", "--values", "--use-schemas", "RoleSet.Wire.RoleSchemas"], "RoleModels", "SetRolesModel", "schema"),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["network.gess"], ["--all-roots", "--param", "worldSize=64m", "--values", "--schemas", "GameSchemas"], "SetGame", "SetGame", None),
        # A network with several views of a type, whose rule functions name the projection.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["networkviews.gess"], ["--root", "Office", "--root", "Workflow", "--root", "Account", "--root", "Personal", "--values"], "NetworkViews", "NetworkViews", None),
        # Wire code that converts only to the model group of its roots, beside a schema of the same name in another group.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["shield.gess"], ["--model", "commands", "--values"], "ShieldModel", "ShieldModel", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["shield.gess"], ["--wire", "default", "--values", "--schemas", "Schemas", "--models", "ShieldModel"], "ShieldWire", "ShieldWire", None),
        # A component and a command of one name in one model group, whose models and wire code take a message suffix.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["components.gess"], ["--model", "default", "--message-suffix", "Message"], "ComponentModel", "ComponentModel", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["components.gess"], ["--wire", "default", "--message-suffix", "Message", "--models", "ComponentModel"], "ComponentWire", "ComponentWire", None),
        # Two model groups of one module that reach the same parts: the second generation, split by schema, takes the shape,
        # protocol, weather, tag set, named union and handle type from the first one's namespace and declares the rest itself.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["sharedmodels.gess"], ["--model", "view", "--values"], "SharedView", "SharedView", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["sharedmodels.gess"], ["--model", "data", "--documents", "--use-models", "view=SharedView"], "SharedData", "SharedData", "schema"),
        # Three model generations that build on each other: events uses the models of view and of data, which uses view's.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["sharedchain.gess"], ["--model", "view", "--values"], "ChainView", "ChainView", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["sharedchain.gess"], ["--model", "data", "--values", "--use-models", "view=ChainView"], "ChainData", "ChainData", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["sharedchain.gess"], ["--model", "events", "--documents", "--use-models", "view=ChainView", "--use-models", "data=ChainData"],
         "ChainEvents", "ChainEvents", "schema"),
        # Named unions as one model type beside the records, split by schema, and wire code that converts to them.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["unions.gess"], ["--model", "commands", "--values", "--documents"], "UnionsModel", "UnionsModel", "schema"),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["unions.gess"], ["--wire", "commands", "--values", "--models", "UnionsModel"], "UnionsWire", "UnionsWire", None),
        # Quantities that differ by unit, named after their units, and wire code that converts to their models.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["unitunions.gess"], ["--model", "ui", "--values", "--documents"], "UnitUnionsModel", "UnitUnionsModel", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["unitunions.gess"], ["--wire", "ui", "--values", "--models", "UnitUnionsModel"], "UnitUnionsWire", "UnitUnionsWire", None),
        # Tag enums of 64, 65 and 257 tags and one whose tags take the names of the enum's own members.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["tagsets.gess"], ["--model", "tagsets", "--values"], "TagSetsModel", "TagSetsModel", None),
        # Message sets whose parameters are required, defaulted and optional, and wire code that passes them to the models.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["sets.gess"], ["--model", "sets", "--values"], "SetsModel", "SetsModel", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["sets.gess"], ["--wire", "sets", "--values", "--models", "SetsModel"], "SetsWire", "SetsWire", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["integers.gess"], ["--model", "integers", "--values"], "IntegersModel", "IntegersModel", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["integers.gess"], ["--wire", "integers", "--values", "--models", "IntegersModel"], "IntegersWire", "IntegersWire", None),
        # Date and time values of every type, Duration forms and ranges, in models with documents and in wire code.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["temporal.gess"], ["--model", "temporal", "--values", "--documents"], "TemporalModel", "TemporalModel", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["temporal.gess"], ["--wire", "temporal", "--values", "--models", "TemporalModel"], "TemporalWire", "TemporalWire", None),
        # Names that generated code also needs for itself, in models with script bindings and in wire code that converts to them.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["names.gess"], ["--model", "names", "--values"], "NamesModel", "NamesModel", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["names.gess"], ["--wire", "names", "--values", "--models", "NamesModel"], "NamesWire", "NamesWire", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["names.gess"], ["--model", "names", "--values", "--bindings"], "NamesBound", "NamesBound", "schema"),
        # Ids of several values convert through the embedded sources, the schema set of a wire generation or split output's shared file.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["ids.gess"], ["--model", "ids", "--values"], "IdsModel", "IdsModel", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["ids.gess"], ["--wire", "ids", "--values", "--schemas", "IdsSchemas"], "IdsWire", "IdsWire", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["ids.gess"], ["--wire", "ids"], "IdsSplitWire", "IdsSplitWire", "file"),
        # Free data, type values and dependent fields in models without --values, whose types need their namespace.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["freedata.gess"], ["--model", "freedata"], "PlainFreeData", "PlainFreeData", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["views.gess"], ["--model", "views"], "PlainViews", "PlainViews", None),
        # Open schemas, whose models keep added fields: with stores and bindings, embedded blocks, wire records, shared sets and shared models.
        (ROOT / "conformance/fixtures/SchemaGeneration", ["open.gess"], ["--model", "open", "--stores", "--bindings"], "OpenModel", "OpenModel", "schema"),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["open.gess", "opencontent.gess"], ["--model", "open", "--stores"], "OpenContent", "OpenContent", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["open.gess", "openwire.gess"], ["--model", "openwire", "--values"], "OpenFull", "OpenFull", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["open.gess", "openwire.gess"], ["--wire", "open", "--values", "--models", "OpenFull"], "OpenWire", "OpenWire", "file"),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["open.gess"], ["--model", "open", "--values", "--schemas", "OpenSchemas"], "OpenSets", "OpenSets", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["open.gess"], ["--model", "open", "--documents", "--use-schemas", "OpenSets.OpenSchemas"], "OpenUse", "OpenUse", None),
        (ROOT / "conformance/fixtures/SchemaGeneration", ["open.gess", "openwire.gess"], ["--model", "openwire", "--values", "--use-models", "open=OpenSets"], "OpenOver", "OpenOver", "schema"))
# The message set fixtures as TypeScript models and wire code: (directory, files, selection, file name).
TYPESCRIPT_SETS = ((ROOT / "conformance/fixtures/SchemaGeneration", ["networkviews.gess"], ["--root", "Office", "--root", "Workflow", "--root", "Account", "--root", "Personal"], "NetworkViews"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["sets.gess"], ["--model", "sets"], "SetsModel"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["sets.gess"], ["--wire", "sets"], "SetsWire"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["integers.gess"], ["--model", "integers"], "IntegersModel"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["integers.gess"], ["--wire", "integers"], "IntegersWire"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["temporal.gess"], ["--model", "temporal"], "TemporalModel"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["temporal.gess"], ["--wire", "temporal"], "TemporalWire"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["names.gess"], ["--model", "names"], "NamesModel"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["names.gess"], ["--wire", "names"], "NamesWire"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["ids.gess"], ["--model", "ids"], "IdsModel"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["ids.gess"], ["--wire", "ids"], "IdsWire"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["open.gess"], ["--model", "open"], "OpenModel"),
                   (ROOT / "conformance/fixtures/SchemaGeneration", ["open.gess", "openwire.gess"], ["--wire", "open"], "OpenWire"))
GENERATED_SWIFT = ROOT / "implementation/swift/GameEventScriptConformance/Tests/GameEventScriptConformanceTests/Generated"
# A schema and a message of one name, told apart in generated code by a message suffix: two generations with different
# suffixes are the same code apart from the message type names, and each reads the other's bytes.
MESSAGES = ROOT / "conformance/fixtures/SchemaGeneration/messages.gess"
SUFFIXES = (("Message", "SuffixA"), ("Msg", "SuffixB"))
UNCHECKED_PROGRAM = """using System;
using Unchecked;

var source = new Fleet { Tick = 3 };
for (var index = 0; index < 3; index++) source.Ships.Add(new Ship { Id = index, Health = 10 });
var fleet = new Fleet();
fleet.Read(source.ToBytes());

// Without the check, a baseline that shares an unchanged list in the same place still keeps its values.
var shared = new Fleet { Tick = fleet.Tick, Ships = fleet.Ships };
var next = new Fleet();
next.CopyFrom(fleet);
next.Tick = 4;
fleet.ReadDelta(next.ToDeltaBytes(shared), shared);
if (fleet.Ships.Count != 3 || !fleet.WireEquals(next))
{
    Console.WriteLine("A shared unchanged list lost its values.");
    return 1;
}

return 0;
"""


def computed_names(sources, root):
    """The computed fields of the root schema, in declared order, read from its source."""
    for text in sources:
        match = re.search(r"schema :" + re.escape(root) + r" as \{(.*?)\n\}", text, re.S) or re.search(r"schema :" + re.escape(root) + r" as \{([^\n]*)\}", text)
        if match:
            return [name for name in re.findall(r"(?:^|[\n,{])\s*([a-z][A-Za-z0-9]*): [^\n,]*? computed by", match.group(1))]
    return []


def computed_integers(sources, root):
    """The computed fields of the root schema written `integer`, whose properties are integers."""
    return {name for name in computed_names(sources, root)
            if any(re.search(rf"(?:^|[\n,{{])\s*{name}: :(?:Number|Quantity\([^)\n]*\)) integer\b[^\n,]*? computed by", text) for text in sources)}


def bits(text):
    return format(struct.unpack(">Q", struct.pack(">d", float(text)))[0], "016x")


def property_text(value, integer=False):
    """A computed property as the harness prints it: the bits of a binary64, the digits of an integer, a Boolean, nothing, or
    the kind of a spatial value with the bits of its parts in one word."""
    kind = value["type"]
    if integer and kind != ":Nothing":
        return "integer:" + value["value"]
    if kind == ":Nothing":
        return "nothing"
    if kind == ":Boolean":
        return "true" if value["value"] in (True, "true") else "false"
    if kind in (":Vector", ":Point"):
        return f"{kind[1:].lower()}:{bits(value['x'])},{bits(value['y'])},{bits(value['z'])}"
    if kind == ":Box":
        corners = [value[corner][axis] for corner in ("lower", "upper") for axis in ("x", "y", "z")]
        return "box:" + ",".join(bits(part) for part in corners)
    if kind == ":Disc":
        center = value["center"]
        return "disc:" + ",".join(bits(part) for part in (center["x"], center["y"], center["z"], value["radius"]))
    if kind == ":Poly":
        return "poly:" + ";".join(",".join(bits(point[axis]) for axis in ("x", "y", "z")) for point in value["points"])
    return bits(value["value"])


def ulps(case):
    """The ULPs a case allows for binary64, 0 for its default exact comparison, as the runner reads them."""
    config = (case.metadata.get("comparison") or {}).get("binary64") or {"mode": "exact"}
    return config.get("maxUlps", 0) if config.get("mode") == "ulp" else 0


def close(want, got, tolerance):
    """Whether a printed property matches: exactly, or as finite binary64 within the tolerance, for platform math."""
    if want == got:
        return True
    words = ("true", "false", "nothing", "7ff0000000000000", "fff0000000000000")
    if ":" in want or ":" in got:
        return False
    if tolerance == 0 or want in words or got in words or len(got) != 16:
        return False

    def ordered(word):
        value = int(word, 16)
        return (~value & (2**64 - 1)) if value >> 63 else value | (1 << 63)

    return abs(ordered(want) - ordered(got)) <= tolerance


def failure(error):
    return ("error", error["code"], error.get("path"))


def cases(paths):
    """Schemas with their operations: (sources, root, parameters) -> list of (case id, operation, hex, second hex, limit, expected)."""
    result = {}
    for case in read_corpus(paths):
        api = case.metadata.get("schemaApi") if case.kind == "schemaApi" else None
        if not isinstance(api, dict) or not api.get("sources") or not api.get("root"):
            continue
        if not all(isinstance(value, str) for value in (api.get("parameters") or {}).values()):
            continue
        expected = (case.expected or {}).get("schema") or {}
        operations = []
        decoded = expected.get("decoded")
        if isinstance(api.get("decode"), str) and isinstance(decoded, dict) and "baseline" not in api:
            limit = api.get("decodeLimit")
            if "error" in decoded:
                operations.append(("decode", api["decode"], "", limit, failure(decoded["error"])))
            elif "value" in decoded:
                size = decoded.get("byteCount")
                # A case that also encodes a value gives the bytes the decoded record writes, which differ only where the value
                # orders its parts, as a Box its corners.
                written = (expected.get("encoded") or {}).get("bytes")
                outcome = ("ok", size if size is not None else len(api["decode"]) // 2) + ((written,) if isinstance(written, str) else ())
                operations.append(("decode", api["decode"], "", limit, outcome))
                names = computed_names(api["sources"], api["root"])
                integers = computed_integers(api["sources"], api["root"])
                if names:
                    entries = {entry["key"]: entry["value"] for entry in decoded["value"].get("entries", [])}
                    expect = ("computed", " ".join(property_text(entries[name], name in integers) for name in names), ulps(case))
                    operations.append(("computed", api["decode"], "", limit, expect))
        encoded = expected.get("encoded")
        if isinstance(encoded, dict) and isinstance(encoded.get("bytes"), str) and "baseline" not in api:
            operations.append(("decode", encoded["bytes"], "", None, ("ok", len(encoded["bytes"]) // 2)))
        if isinstance(api.get("key"), str) and isinstance(expected.get("key"), int):
            operations.append(("key", api["key"], "", None, ("key", expected["key"])))
        delta, outcome = api.get("deltaEncode"), expected.get("deltaEncoded")
        if isinstance(delta, dict) and isinstance(outcome, dict):
            operations.append(("deltaEncode", delta["record"], delta["baseline"], None, failure(outcome["error"]) if "error" in outcome else ("delta", outcome["bytes"])))
        delta, outcome = api.get("deltaDecode"), expected.get("deltaDecoded")
        if isinstance(delta, dict) and isinstance(outcome, dict):
            expectation = failure(outcome["error"]) if "error" in outcome else ("record", outcome["record"], outcome["deltaByteCount"])
            operations.append(("deltaDecode", delta["delta"], delta["baseline"], delta.get("byteLimit"), expectation))
        if operations:
            key = (tuple(api["sources"]), api["root"], tuple(sorted((api.get("parameters") or {}).items())))
            result.setdefault(key, []).extend((case.id, *operation) for operation in operations)
    return result


# Keyword names in both languages, a tag set beyond 256 tags and a type that two roots share.
GATE_SCHEMA = """schema :Shared as {
  class: :Boolean
  default: :Number integer between 0 and 3
}

schema :First as {
  struct: :Shared
  self: :Boolean
  init: :Text max 2
  operator: :Tag(""" + ", ".join(f"#t{index}" for index in range(300)) + """)
}

schema :Second as {
  in: :Shared
  internal: :Number optional
  var: :List(:Shared) max 2
}
"""

# A network whose roots are named like the internal members of a typed end, which both ends publish and receive; each side
# owns a store that accepts the other's changes, so both ends handle every store event.
NETWORK_GATE = "".join(f"wire schema :{root} as {{\n  x: :Number integer between 0 and 255\n}}\n" for root in ("Buffer", "Handle", "Ticks", "TickOpen")) + \
    "schema :Entry as {\n  x: :Number integer between 0 and 255\n}\n" + \
    "".join(f"handle @{store} of :Entry with id :Number integer between 0 and 255\n" for store in ("Near", "Far")) + \
    "network :Names as {\n" + "".join(f"  {side} publishes :{root} latest\n" for side in ("client", "server") for root in ("Buffer", "Handle", "Ticks", "TickOpen")) + \
    "  server owns @Near sending state accepting changes from client\n  client owns @Far accepting changes from server\n}\n"


def generate(directory, sources, root, parameters, language, space, more=(), values=True):
    directory.mkdir(parents=True, exist_ok=True)
    files = []
    for number, text in enumerate(sources):
        path = directory / f"s{number}.gess"
        path.write_text(text, encoding="utf-8")
        files.append(path.name)
    options = [argument for name, value in parameters for argument in ("--param", f"{name}={value}")]
    run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", *files, "--root", root, *more, *options, "--language", language, "--namespace", space, *(["--values"] if values else [])],
                         cwd=directory, capture_output=True, check=False)
    if run.returncode != 0:
        match = CODE.search(run.stderr.decode("utf-8", "replace"))
        return None, match.group(1) if match else run.stderr.decode("utf-8", "replace").strip()
    return run.stdout.decode("utf-8"), None


def with_model_role(sources, root):
    """The sources with the root marked as a model root, or None when its declaration has roles or another form."""
    pattern = re.compile(rf"(?m)^schema :{re.escape(root)} as\b")
    if sum(len(pattern.findall(text)) for text in sources) != 1:
        return None
    return [pattern.sub(f"model schema :{root} as", text) for text in sources]


def generate_models(directory, sources, language, space):
    """Model code of the default group, or None when the schemas do not generate as models."""
    directory.mkdir(parents=True, exist_ok=True)
    files = []
    for number, text in enumerate(sources):
        path = directory / f"s{number}.gess"
        path.write_text(text, encoding="utf-8")
        files.append(path.name)
    run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", *files, "--model", "default", "--language", language, "--namespace", space],
                         cwd=directory, capture_output=True, check=False)
    return run.stdout.decode("utf-8") if run.returncode == 0 else None


def declares(code, root, member):
    """Whether the generated C# root type declares a member, within its own declaration."""
    found = re.search(rf" {re.escape(root)}( : [^\n]*)?\n    {{", code)
    if found is None:
        return False
    end = code.find("\n    }\n", found.start())
    return member in code[found.start():end]


def has_delta(code, root):
    return declares(code, root, "public int ReadDelta(")


def member(name, owner, swift=False):
    """The property of a computed field: its name in Pascal case, with Value when it equals its type, and camel case in Swift."""
    pascal = name[0].upper() + name[1:]
    if pascal == owner:
        pascal += "Value"
    return pascal[0].lower() + pascal[1:] if swift else pascal


def csharp_program(entries):
    lines = ["using System;", "using GameEventScript.Api;", "", "internal static class Harness", "{",
             "    private static string Hex(ReadOnlySpan<byte> bytes) { var text = new System.Text.StringBuilder(); foreach (var b in bytes) text.Append(b.ToString(\"x2\")); return text.ToString(); }",
             "    private static string P(double value) => double.IsNaN(value) ? \"nothing\" : ((ulong)BitConverter.DoubleToInt64Bits(value)).ToString(\"x16\");",
             "    private static string P(double? value) => value is { } present ? P(present) : \"nothing\";",
             "    private static string P(long value) => \"integer:\" + value.ToString();",
             "    private static string P(long? value) => value is { } present ? P(present) : \"nothing\";",
             "    private static string P(bool value) => value ? \"true\" : \"false\";",
             "    private static string B(double value) => ((ulong)BitConverter.DoubleToInt64Bits(value)).ToString(\"x16\");",
             "    private static string P(GesVector value) => double.IsNaN(value.X) ? \"nothing\" : \"vector:\" + B(value.X) + \",\" + B(value.Y) + \",\" + B(value.Z);",
             "    private static string P(GesVector? value) => value is { } present ? P(present) : \"nothing\";",
             "    private static string P(GesPoint value) => double.IsNaN(value.X) ? \"nothing\" : \"point:\" + B(value.X) + \",\" + B(value.Y) + \",\" + B(value.Z);",
             "    private static string P(GesPoint? value) => value is { } present ? P(present) : \"nothing\";",
             "    private static string P(GesBox value) => double.IsNaN(value.Min.X) ? \"nothing\" : \"box:\" + B(value.Min.X) + \",\" + B(value.Min.Y) + \",\" + B(value.Min.Z) + \",\" + B(value.Max.X) + \",\" + B(value.Max.Y) + \",\" + B(value.Max.Z);",
             "    private static string P(GesBox? value) => value is { } present ? P(present) : \"nothing\";",
             "    private static string P(GesDisc value) => double.IsNaN(value.Radius) && double.IsNaN(value.Center.X) ? \"nothing\" : \"disc:\" + B(value.Center.X) + \",\" + B(value.Center.Y) + \",\" + B(value.Center.Z) + \",\" + B(value.Radius);",
             "    private static string P(GesDisc? value) => value is { } present ? P(present) : \"nothing\";",
             "    private static string P(GesPoly? value) => value is null ? \"nothing\" : \"poly:\" + string.Join(\";\", System.Linq.Enumerable.Select(value.Points, point => B(point.X) + \",\" + B(point.Y) + \",\" + B(point.Z)));",
             "    private static string Run(int schema, string operation, byte[] data, byte[] second, long limit)", "    {", "        switch (schema)", "        {"]
    for index, root, key, _, delta, conversion, computed, model in entries:
        name = f"Gen.Case{index}.{root}"
        lines += [f"            case {index}:", "            {"]
        read_key = f"{name}.ReadKey(data)" if key == "text" else f"((long){name}.ReadKey(data)).ToString()"
        lines += [f"                if (operation == \"key\") return \"ok \" + {read_key};" if key else "                if (operation == \"key\") return \"none\";"]
        lines += [f"                var record = new {name}();"]
        if computed:
            values = ", ".join(f"P(record.{member(field, root)})" for field in computed)
            lines += ["                if (operation == \"computed\")", "                {", "                    record.Read(data, limit);", f"                    return \"ok \" + string.Join(\" \", new[] {{ {values} }});", "                }"]
        if delta:
            lines += ["                if (operation != \"decode\")", "                {", f"                    var baseline = new {name}();", "                    baseline.Read(second);",
                      "                    if (operation == \"deltaDecode\")", "                    {", "                        var used = record.ReadDelta(data, baseline, limit);",
                      "                        return \"ok \" + used + \" \" + Hex(record.ToBytes());", "                    }", "                    record.Read(data);",
                      "                    return \"ok \" + Hex(record.ToDeltaBytes(baseline));", "                }"]
        else:
            lines += ["                if (operation != \"decode\") return \"none\";"]
        # A decoded record converts into a GES value, through the embedded schema sources, and that value back into an equal one;
        # equal, not the same bytes, since a Dice value orders its rolls. External values such as a Box compare by identity, so
        # two of them are alike when their JSON snapshots are.
        wrap = "" if conversion == "GesValue" else "GameEventScript.Runtime.Values.GesValue.GesMessage"
        lines += ["                var count = record.Read(data, limit);", f"                var copy = new {name}();", f"                var value = record.To{conversion}();",
                  f"                copy.Read{conversion}(value);", f"                if (!Same({wrap}(copy.To{conversion}()), {wrap}(value))) return \"value mismatch\";"]
        # A record with a model converts to it and back directly, to the same bytes.
        if model:
            lines += [f"                var round = new {name}();", "                round.CopyFrom(record.ToModel());",
                      "                if (Hex(round.ToBytes()) != Hex(record.ToBytes())) return \"model mismatch\";"]
        lines += [
                  "                return \"ok \" + count + \" \" + Hex(record.ToBytes());", "            }"]
    lines += ["            default: return \"none\";", "        }", "    }", "",
              "    private static byte[] Bytes(string text) => Convert.FromHexString(text == \".\" ? \"\" : text);", "",
              "    private static bool Same(GameEventScript.Runtime.Values.GesValue a, GameEventScript.Runtime.Values.GesValue b) => a.Equals(b) || a.ToJson() == b.ToJson();", "",
              "    // Generations with different message suffixes read each other's bytes, and suffixed model messages convert.",
              "    private static string Suffixes()", "    {",
              "        var shield = new SuffixA.ShieldMessage { Level = 7 };", "        var other = new SuffixB.ShieldMsg();", "        other.Read(shield.ToBytes());",
              "        if (other.Level != 7) return \"message mismatch\";",
              "        var actions = new SuffixB.Actions { Selected = SuffixB.Actions.Member.Move, Move = new SuffixB.MoveMsg { X = 200 } };",
              "        var read = new SuffixA.Actions();", "        read.Read(actions.ToBytes());",
              "        if (read.Selected != SuffixA.Actions.Member.Move || read.Move.X != 200) return \"message set mismatch\";",
              "        var schema = new SuffixA.Shield { Strength = 42 };", "        var copy = new SuffixB.Shield();", "        copy.Read(schema.ToBytes());",
              "        if (copy.Strength != 42) return \"schema mismatch\";",
              "        // Suffixed model messages beside a schema of their name: wire code converts to them, and they keep the GES name.",
              "        var wire = new ComponentWire.Actions { Selected = ComponentWire.Actions.Member.Shield, Shield = new ComponentWire.ShieldMessage { Level = 4 } };",
              "        var model = wire.ToModel();",
              "        if (!(model.Message is ComponentModel.Actions.Case.Shield held) || held.Value.Level != 4) return \"model message mismatch\";",
              "        var message = model.ToMessage();",
              "        if (message.Name != \"Shield\" || !ComponentModel.Actions.FromMessage(message).Equals(model)) return \"model message roundtrip mismatch\";",
              "        var back = new ComponentWire.Actions();", "        back.CopyFrom(model);",
              "        if (Hex(back.ToBytes()) != Hex(wire.ToBytes())) return \"model message bytes mismatch\";",
              "        return new ComponentModel.Components().Shield is null ? \"ok\" : \"component mismatch\";", "    }", "",
              "    private static void Main(string[] args)", "    {", "        if (args.Length > 0)", "        {", "            Console.WriteLine(Suffixes());", "            return;", "        }",
              "        string? line;", "        while ((line = Console.ReadLine()) != null)", "        {",
              "            var parts = line.Split(' ');", "            var limit = parts[4] == \"-\" ? long.MaxValue : long.Parse(parts[4]);",
              "            try { Console.WriteLine(Run(int.Parse(parts[0]), parts[1], Bytes(parts[2]), Bytes(parts[3]), limit)); }",
              "            catch (GameEventScript.Api.GesWireException error) { Console.WriteLine(\"error \" + error.Code + \" \" + error.Path); }", "        }", "    }", "}"]
    return "\n".join(lines) + "\n"


def swift_program(entries, throwing):
    lines = ["import GameEventScriptRuntime", "",
             "func hex(_ bytes: [UInt8]) -> String { bytes.map { ($0 < 16 ? \"0\" : \"\") + String($0, radix: 16) }.joined() }", "",
             "func bytes(_ text: Substring) -> [UInt8] {", "    if text == \".\" { return [] }", "    var result: [UInt8] = []", "    var index = text.startIndex",
             "    while index < text.endIndex {", "        let next = text.index(index, offsetBy: 2)", "        result.append(UInt8(text[index..<next], radix: 16)!)",
             "        index = next", "    }", "    return result", "}", "",
             "func p(_ value: Double) -> String { value.isNaN ? \"nothing\" : String(value.bitPattern, radix: 16).leftPadded() }",
             "func p(_ value: Double?) -> String { value.map { p($0) } ?? \"nothing\" }",
             "func p(_ value: Int64) -> String { \"integer:\" + String(value) }",
             "func p(_ value: Int64?) -> String { value.map { p($0) } ?? \"nothing\" }",
             "func p(_ value: Bool) -> String { value ? \"true\" : \"false\" }",
             "func b(_ value: Double) -> String { String(value.bitPattern, radix: 16).leftPadded() }",
             "func p(_ value: GesVector) -> String { value.x.isNaN ? \"nothing\" : \"vector:\" + [value.x, value.y, value.z].map(b).joined(separator: \",\") }",
             "func p(_ value: GesVector?) -> String { value.map { p($0) } ?? \"nothing\" }",
             "func p(_ value: GesPoint) -> String { value.x.isNaN ? \"nothing\" : \"point:\" + [value.x, value.y, value.z].map(b).joined(separator: \",\") }",
             "func p(_ value: GesPoint?) -> String { value.map { p($0) } ?? \"nothing\" }",
             "func p(_ value: GesBox) -> String { value.min.x.isNaN ? \"nothing\" : \"box:\" + [value.min.x, value.min.y, value.min.z, value.max.x, value.max.y, value.max.z].map(b).joined(separator: \",\") }",
             "func p(_ value: GesBox?) -> String { value.map { p($0) } ?? \"nothing\" }",
             "func p(_ value: GesDisc) -> String { value.radius.isNaN && value.center.x.isNaN ? \"nothing\" : \"disc:\" + [value.center.x, value.center.y, value.center.z, value.radius].map(b).joined(separator: \",\") }",
             "func p(_ value: GesDisc?) -> String { value.map { p($0) } ?? \"nothing\" }",
             "func p(_ value: GesPoly) -> String { \"poly:\" + value.points.map { [$0.x, $0.y, $0.z].map(b).joined(separator: \",\") }.joined(separator: \";\") }",
             "func p(_ value: GesPoly?) -> String { value.map { p($0) } ?? \"nothing\" }",
             "extension String { func leftPadded() -> String { String(repeating: \"0\", count: Swift.max(0, 16 - count)) + self } }", "",
             "func run(_ schema: Int, _ operation: Substring, _ data: [UInt8], _ second: [UInt8], _ limit: Int) throws(GesWireError) -> String {", "    switch schema {"]
    for index, root, key, is_class, delta, conversion, computed, model in entries:
        binding = "let" if is_class else "var"
        lines += [f"    case {index}:"]
        if computed:
            values = ", ".join(f"p(record.{member(field, root, swift=True)})" for field in computed)
            lines += ["        if operation == \"computed\" {", f"            {binding} record = Case{index}.{root}()", "            _ = try record.read(from: data, byteLimit: limit)",
                      f"            return \"ok \" + [{values}].joined(separator: \" \")", "        }"]
        if key:
            lines += ["        if operation == \"key\" {", "            let buffer = UnsafeMutableRawBufferPointer.allocate(byteCount: max(data.count, 1), alignment: 8)",
                      "            defer { buffer.deallocate() }", "            buffer.copyBytes(from: data)",
                      f"            let key = try Case{index}.{root}.readKey(from: UnsafeRawBufferPointer(rebasing: buffer[0..<data.count]))",
                      "            return \"ok \" + key" if key == "text" else "            return \"ok \" + String(Int64(key))", "        }"]
        else:
            lines += ["        if operation == \"key\" { return \"none\" }"]
        lines += [f"        {binding} record = Case{index}.{root}()"]
        if delta:
            lines += ["        if operation != \"decode\" {", f"            {binding} baseline = Case{index}.{root}()", "            try baseline.read(from: second)",
                      "            if operation == \"deltaDecode\" {", "                let used = try record.readDelta(from: data, against: baseline, byteLimit: limit)",
                      "                return \"ok \\(used) \" + hex(try record.encoded())", "            }", "            try record.read(from: data)",
                      "            return \"ok \" + hex(try record.deltaEncoded(against: baseline))", "        }"]
        else:
            lines += ["        if operation != \"decode\" { return \"none\" }"]
        label = "gesValue" if conversion == "GesValue" else "message"
        lines += ["        let count = try record.read(from: data, byteLimit: limit)", "        do {", f"            {binding} copy = Case{index}.{root}()",
                  f"            let value = try record.to{conversion}()", f"            try copy.read({label}: value)",
                  f"            if try copy.to{conversion}() != value, try copy.to{conversion}().json() != value.json() {{ return \"value mismatch\" }}",
                  "        } catch {", "            return \"value error \\(error)\"", "        }"]
        if model:
            lines += [f"        {binding} round = Case{index}.{root}()", f"        {'try ' if index in throwing else ''}round.read(model: record.toModel())",
                      "        if try round.encoded() != record.encoded() { return \"model mismatch\" }"]
        lines += ["        return \"ok \\(count) \" + hex(try record.encoded())"]
    lines += ["    default:", "        return \"none\"", "    }", "}", "",
              "// Generations with different message suffixes read each other's bytes, and suffixed model messages convert.",
              "func suffixes() throws(GesWireError) -> String {",
              "    var shield = SuffixA.ShieldMessage()", "    shield.level = 7", "    var other = SuffixB.ShieldMsg()", "    _ = try other.read(from: shield.encoded())",
              "    if other.level != 7 { return \"message mismatch\" }",
              "    var actions = SuffixB.Actions()", "    actions.selected = .move", "    actions.move.x = 200", "    var read = SuffixA.Actions()", "    _ = try read.read(from: actions.encoded())",
              "    if read.selected != .move || read.move.x != 200 { return \"message set mismatch\" }",
              "    var schema = SuffixA.Shield()", "    schema.strength = 42", "    var copy = SuffixB.Shield()", "    _ = try copy.read(from: schema.encoded())",
              "    if copy.strength != 42 { return \"schema mismatch\" }",
              "    // Suffixed model messages beside a schema of their name: wire code converts to them, and they keep the GES name.",
              "    var wire = ComponentWire.Actions()", "    wire.selected = .shield", "    wire.shield.level = 4",
              "    let model = wire.toModel()",
              "    guard case .shield(let held) = model.message, held.level == 4 else { return \"model message mismatch\" }",
              "    let message = model.toMessage()",
              "    let reread = try ComponentModel.Actions(message: message)",
              "    if message.name != \"Shield\" || reread != model { return \"model message roundtrip mismatch\" }",
              "    var back = ComponentWire.Actions()", "    back.read(model: model)",
              "    if try back.encoded() != wire.encoded() { return \"model message bytes mismatch\" }",
              "    return ComponentModel.Components().shield == nil ? \"ok\" : \"component mismatch\"", "}", "",
              "if CommandLine.arguments.count > 1 {", "    do { print(try suffixes()) } catch { print(\"error \\(error.code) \\(error.path)\") }", "} else {",
              "    while let line = readLine() {", "        let parts = line.split(separator: \" \", omittingEmptySubsequences: false)",
              "        let limit = parts[4] == \"-\" ? Int.max : Int(parts[4])!", "        do {",
              "            print(try run(Int(parts[0])!, parts[1], bytes(parts[2]), bytes(parts[3]), limit))", "        } catch {", "            print(\"error \\(error.code) \\(error.path)\")", "        }", "    }", "}"]
    return "\n".join(lines) + "\n"


def typescript_class(code, root):
    """The body of an exported TypeScript class, or an empty text."""
    found = re.search(rf"\nexport class {re.escape(root)} {{\n", code)
    if found is None:
        return ""
    end = code.find("\n}\n", found.start())
    return code[found.start():end]


def typescript_program(entries):
    """A Node program over the generated TypeScript of every schema, with the protocol of the C# and Swift harnesses."""
    lines = ['import { readFileSync } from "node:fs";', 'import { GesBox, GesDisc, GesPoint, GesPoly, GesVector, GesWireError } from "@gameeventscript/runtime";']
    lines += [f'import * as Case{index} from "./Case{index}.js";' for index, *_ in entries]
    lines += ["",
              'function hex(bytes: Uint8Array): string { return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join(""); }',
              'function bytes(text: string): Uint8Array {',
              '    if (text === ".") return new Uint8Array(0);',
              '    return Uint8Array.from(text.match(/../g) ?? [], (pair) => parseInt(pair, 16));',
              '}',
              'const scratch = new DataView(new ArrayBuffer(8));',
              'function b(value: number): string { scratch.setFloat64(0, value); return scratch.getBigUint64(0).toString(16).padStart(16, "0"); }',
              'function points(values: readonly GesPoint[]): string { return values.map((point) => [point.x, point.y, point.z].map(b).join(",")).join(";"); }',
              "// A computed property as the other harnesses print it.",
              'export function w(value: number | bigint | undefined): string { return value === undefined ? "nothing" : "integer:" + String(value); }',
              'export function p(value: unknown): string {',
              '    if (value === undefined) return "nothing";',
              '    if (typeof value === "boolean") return value ? "true" : "false";',
              '    if (typeof value === "number") return Number.isNaN(value) ? "nothing" : b(value);',
              '    if (value instanceof GesVector) return Number.isNaN(value.x) ? "nothing" : "vector:" + [value.x, value.y, value.z].map(b).join(",");',
              '    if (value instanceof GesPoint) return Number.isNaN(value.x) ? "nothing" : "point:" + [value.x, value.y, value.z].map(b).join(",");',
              '    if (value instanceof GesBox) return Number.isNaN(value.min.x) ? "nothing" : "box:" + [value.min.x, value.min.y, value.min.z, value.max.x, value.max.y, value.max.z].map(b).join(",");',
              '    if (value instanceof GesDisc) return Number.isNaN(value.radius) && Number.isNaN(value.center.x) ? "nothing" : "disc:" + [value.center.x, value.center.y, value.center.z, value.radius].map(b).join(",");',
              '    if (value instanceof GesPoly) return "poly:" + points(value.points);',
              '    return String(value);',
              '}', "",
              'function run(schema: number, operation: string, data: Uint8Array, second: Uint8Array, limit: number): string {',
              '    switch (schema) {']
    for index, root, key, delta, computed, integers in entries:
        name = f"Case{index}.{root}"
        lines += [f"        case {index}: {{"]
        lines += [f'            if (operation === "key") return "ok " + String({name}.readKey(data));' if key else '            if (operation === "key") return "none";']
        lines += [f"            const record = new {name}();"]
        if computed:
            values = ", ".join(f"{'w' if field in integers else 'p'}(record.{member(field, root, swift=True)})" for field in computed)
            lines += ['            if (operation === "computed") {', "                record.read(data, limit);", f'                return "ok " + [{values}].join(" ");', "            }"]
        if delta:
            lines += ['            if (operation !== "decode") {', f"                const baseline = new {name}();", "                baseline.read(second);",
                      '                if (operation === "deltaDecode") {', "                    const used = record.readDelta(data, baseline, limit);",
                      '                    return "ok " + used + " " + hex(record.encoded());', "                }", "                record.read(data);",
                      '                return "ok " + hex(record.deltaEncoded(baseline));', "            }"]
        else:
            lines += ['            if (operation !== "decode") return "none";']
        lines += ["            const count = record.read(data, limit);", '            return "ok " + count + " " + hex(record.encoded());', "        }"]
    lines += ["        default:", '            return "none";', "    }", "}", "",
              'for (const line of readFileSync(0, "utf8").split("\\n")) {',
              '    if (line === "") continue;',
              '    const parts = line.split(" ");',
              '    const limit = parts[4] === "-" ? Number.MAX_SAFE_INTEGER : Number(parts[4]);',
              "    try {",
              "        console.log(run(Number(parts[0]), parts[1]!, bytes(parts[2]!), bytes(parts[3]!), limit));",
              "    } catch (error) {",
              '        if (!(error instanceof GesWireError)) throw error;',
              '        console.log("error " + error.code + " " + error.path);',
              "    }", "}"]
    return "\n".join(lines) + "\n"


def typescript_project(directory):
    """The package and compiler settings of the TypeScript harness: the strict base settings, with the runtime packages mapped
    to their sources."""
    packages = ROOT / "implementation/typescript/packages"
    (directory / "package.json").write_text('{"type": "module"}\n', encoding="utf-8")
    (directory / "tsconfig.json").write_text(f"""{{
  "extends": "{ROOT / 'implementation/typescript/tsconfig.base.json'}",
  "compilerOptions": {{
    "composite": false,
    "declaration": false,
    "sourceMap": false,
    "noEmit": true,
    "paths": {{
      "@gameeventscript/runtime": ["{packages / 'runtime/src/index.ts'}"],
      "@gameeventscript/runtime/handle-id": ["{packages / 'runtime/src/handle-id.ts'}"],
      "@gameeventscript/runtime/time": ["{packages / 'runtime/src/time.ts'}"],
      "@gameeventscript/network": ["{packages / 'network/src/index.ts'}"]
    }}
  }},
  "include": ["**/*.ts"]
}}
""", encoding="utf-8")


def verdict(expected, observed, data):
    """None when an observation meets the corpus expectation, otherwise why not."""
    parts = observed.split(" ")
    if expected[0] == "error":
        # A case without a path leaves it open, as in the runner.
        actual = (parts[1], " ".join(parts[2:]) if expected[2] is not None else None) if parts[0] == "error" else None
        return None if actual == (expected[1], expected[2]) else f"expected {expected[1]} at '{expected[2]}', got {observed!r}"
    if expected[0] == "key":
        return None if parts[:2] == ["ok", str(expected[1])] else f"expected key {expected[1]}, got {observed!r}"
    if expected[0] == "delta":
        return None if parts == ["ok", expected[1]] else f"expected delta {expected[1]}, got {observed!r}"
    if expected[0] == "computed":
        wanted = expected[1].split(" ")
        seen = parts[1:] if parts[0] == "ok" else []
        same = len(seen) == len(wanted) and all(close(a, b, expected[2] if len(expected) > 2 else 0) for a, b in zip(wanted, seen))
        return None if same else f"expected computed {expected[1]}, got {observed!r}"
    if expected[0] == "record":
        return None if parts == ["ok", str(expected[2]), expected[1]] else f"expected record {expected[1]} after {expected[2]} bytes, got {observed!r}"
    if parts[0] != "ok" or int(parts[1]) != expected[1]:
        return f"expected {expected[1]} bytes, got {observed!r}"
    written = expected[2] if len(expected) > 2 else data[:2 * expected[1]]
    return None if parts[2] == written else f"wrote {parts[2]} instead of {written}"


def self_test():
    half, below = property_text({"type": ":Number.binary64", "value": "0.5"}), property_text({"type": ":Number.binary64", "value": "0.49999999999999994"})
    assert verdict(("computed", half + " true", 4), f"ok {below} true", "") is None
    assert verdict(("computed", half + " true", 0), f"ok {below} true", "")
    assert verdict(("computed", half + " true", 4), f"ok {below} false", "")
    assert verdict(("computed", half, 4), "ok nothing", "")
    assert property_text({"type": ":Number.int64", "value": "7"}, True) == "integer:7" and property_text({"type": ":Nothing"}, True) == "nothing"
    whole = ["schema :A as {\n  a: :Number integer optional computed by 1\n  b: :Quantity(m) integer computed by 1m\n  c: :Number computed by 2\n}\n"]
    assert computed_names(whole, "A") == ["a", "b", "c"] and computed_integers(whole, "A") == {"a", "b"}
    vector = property_text({"type": ":Vector", "x": "0.5", "y": "0", "z": "-1"})
    assert verdict(("computed", vector, 0), f"ok {vector}", "") is None
    assert verdict(("computed", vector, 4), "ok " + vector.replace(half, below), "")
    assert verdict(("computed", vector, 0), "ok nothing", "")
    assert verdict(("error", "wire.truncated", "x"), "error wire.truncated x", "") is None
    assert verdict(("error", "wire.truncated", "x"), "error wire.truncated y", "")
    assert verdict(("error", "wire.truncated", ""), "error wire.truncated ", "") is None
    assert verdict(("error", "wire.truncated", None), "error wire.truncated x", "") is None
    assert verdict(("error", "wire.truncated", None), "error wire.invalidIndex x", "")
    assert verdict(("ok", 2), "ok 2 0a0b", "0a0b0c") is None
    assert verdict(("ok", 2, "0b0a"), "ok 2 0b0a", "0a0b0c") is None
    assert verdict(("ok", 2, "0b0a"), "ok 2 0a0b", "0a0b0c")
    assert verdict(("ok", 2), "ok 2 0a0c", "0a0b0c")
    assert verdict(("ok", 2), "ok 3 0a0b0c", "0a0b0c")
    assert verdict(("ok", 2), "error wire.truncated x", "0a0b")
    assert verdict(("key", 7), "ok 7", "") is None
    assert verdict(("key", 7), "ok 8", "")
    assert verdict(("delta", "0741"), "ok 0741", "") is None
    assert verdict(("delta", "0741"), "ok 0742", "")
    assert verdict(("record", "0a0b", 3), "ok 3 0a0b", "") is None
    assert verdict(("record", "0a0b", 3), "ok 2 0a0b", "")
    assert verdict(("record", "0a0b", 3), "ok 3 0a0c", "")
    assert has_delta("    public partial struct S\n    {\n        public int ReadDelta(\n    }\n", "S")
    assert not has_delta("    public partial struct S\n    {\n    }\n    public partial struct T\n    {\n        public int ReadDelta(\n    }\n", "S")
    sample = cases([ROOT / "conformance/suites/api/schemas.md"])
    assert sample and all(operations for operations in sample.values())
    print("Generated schema controls passed.")


def remove_work():
    """Removes the previous workspace; a build service that still finishes writing into it gets a few more tries."""
    for attempt in range(5):
        if not WORK.exists():
            return
        try:
            shutil.rmtree(WORK)
            return
        except OSError:
            if attempt == 4:
                raise
            time.sleep(1 + attempt)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--self-test", action="store_true", help="only check the comparison with negative controls")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return 0
    remove_work()
    csharp, swift, typescript = WORK / "csharp", WORK / "swift/Sources/Harness", WORK / "typescript"
    csharp.mkdir(parents=True)
    swift.mkdir(parents=True)
    typescript.mkdir(parents=True)
    schemas = cases(sorted((ROOT / "conformance/suites").rglob("*.md")))
    entries, requests, skipped = [], [], {}
    # TypeScript generates no GES value conversions in wire code, so its records come without --values.
    typescript_entries, typescript_skipped = [], {}
    throwing = set()
    for index, ((sources, root, parameters), operations) in enumerate(schemas.items()):
        directory = WORK / "schemas" / str(index)
        directory.mkdir(parents=True)
        code, error = generate(directory, sources, root, parameters, "csharp", f"Gen.Case{index}")
        if code is None:
            skipped[error] = skipped.get(error, 0) + len(operations)
            continue
        swift_code, _ = generate(directory, sources, root, parameters, "swift", f"Case{index}")
        conversion = "GesValue" if declares(code, root, " ToGesValue(") else "Message"
        # A record root that also generates as a model converts to it directly: the wire code shares the models' namespace.
        model = False
        marked = with_model_role(sources, root) if conversion == "GesValue" else None
        if marked is not None:
            models = {language: generate_models(directory / f"models-{language}", marked, language, space)
                      for language, space in (("csharp", f"Gen.Case{index}M"), ("swift", f"Case{index}M"))}
            if all(text is not None for text in models.values()):
                wired = {language: generate(directory / f"wired-{language}", marked, root, parameters, language, space, ["--models", models_space])[0]
                         for language, space, models_space in (("csharp", f"Gen.Case{index}", f"Gen.Case{index}M"), ("swift", f"Case{index}", f"Case{index}M"))}
                if all(text is not None for text in wired.values()):
                    code, swift_code, model = wired["csharp"], wired["swift"], True
                    (csharp / f"Case{index}M.g.cs").write_text(models["csharp"], encoding="utf-8")
                    (swift / f"Case{index}M.swift").write_text(models["swift"], encoding="utf-8")
                # TypeScript models compile beside the wire code, which declares its own types.
                typescript_models = generate_models(directory / "models-typescript", marked, "typescript", "")
                if typescript_models is not None:
                    (typescript / f"Case{index}M.ts").write_text(typescript_models, encoding="utf-8")
        (csharp / f"Case{index}.g.cs").write_text(code, encoding="utf-8")
        (swift / f"Case{index}.swift").write_text(swift_code, encoding="utf-8")
        typescript_code, typescript_error = generate(directory / "typescript", sources, root, parameters, "typescript", "", values=False)
        if typescript_code is None:
            typescript_skipped[typescript_error] = typescript_skipped.get(typescript_error, 0) + len(operations)
        else:
            (typescript / f"Case{index}.ts").write_text(typescript_code, encoding="utf-8")
            body = typescript_class(typescript_code, root)
            typescript_entries.append((index, root, "static readKey(" in body, "readDelta(" in body, computed_names(sources, root), computed_integers(sources, root)))
        delta = has_delta(code, root)
        # A Text key, or a Tag key without a set, reads as a string; every other key as a number.
        key = "text" if declares(code, root, " string ReadKey(") else declares(code, root, " ReadKey(")
        entries.append((index, root, key, f"final class {root} {{" in swift_code, delta, conversion, computed_names(sources, root), model))
        # A record that reaches an open schema refuses a model with added fields, so taking one throws.
        if model and re.search(rf"func read\(model: \S*\.{re.escape(root)}\) throws", swift_code):
            throwing.add(index)
        for case_id, operation, data, second, limit, expected in operations:
            if operation.startswith("delta") and not delta:
                skipped["no delta methods"] = skipped.get("no delta methods", 0) + 1
                continue
            requests.append((case_id, index, operation, data.lower(), second.lower(), limit, expected))
    # The compilation gate: keyword names, a tag set beyond 256 tags and two roots sharing a type, in a namespace.
    gate = WORK / "schemas/gate"
    gate.mkdir(parents=True)
    for language, target, space in (("csharp", csharp / "Gate.g.cs", "Gen.Gate"), ("swift", swift / "Gate.swift", "Gate")):
        code, error = generate(gate, [GATE_SCHEMA], "First", [], language, space, ["--root", "Second"])
        if code is None:
            raise SystemExit(f"The gate schema does not generate: {error}")
        target.write_text(code, encoding="utf-8")
        code, error = generate(gate / "network", [NETWORK_GATE], "Names", [], language, space + "Network")
        if code is None:
            raise SystemExit(f"The network gate schema does not generate: {error}")
        target.with_name(target.name.replace("Gate", "NetworkGate")).write_text(code, encoding="utf-8")
    # The checked-in wire and model code of the role fixture, which compare-schema-generation.py keeps current, compiles
    # under the same rules: models of every field type, spatial wire fields in 2D and 3D, the constants and typed functions of a network,
    # models that hold free data, models of type values, handlers and dependent values, and the party values and visibility rules
    # of a network.
    for name in ("RolesWire", "RolesModel", "RolesBound", "NetworkWire", "FreeDataModel", "ViewsModel", "VisibilityWire"):
        shutil.copy(GENERATED_CSHARP / f"{name}.g.cs", csharp / f"{name}.g.cs")
        shutil.copy(GENERATED_SWIFT / f"{name}.swift", swift / f"{name}.swift")
    for split, selection, space in SPLITS:
        for language, target in (("csharp", csharp), ("swift", swift)):
            run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", *ROLE_FILES, *selection, "--language", language, "--namespace", space,
                                  "--access", "internal", "--out-dir", str(target / space), "--split", split], cwd=ROLES, capture_output=True, check=False)
            if run.returncode != 0:
                raise SystemExit(f"The role fixture does not generate split by {split}: {run.stderr.decode('utf-8', 'replace').strip()}")
    for split, selection, space in HANDLE_SPLITS:
        for language, target in (("csharp", csharp), ("swift", swift)):
            run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", *HANDLE_SPLIT_FILES, *selection, "--language", language, "--namespace", space,
                                  "--access", "internal", "--out-dir", str(target / space), "--split", split], cwd=HANDLE_SPLIT, capture_output=True, check=False)
            if run.returncode != 0:
                raise SystemExit(f"The handle fixture does not generate split by {split}: {run.stderr.decode('utf-8', 'replace').strip()}")
    for selection, space, directory, split in PACKED_SPLITS:
        for language, target in (("csharp", csharp), ("swift", swift)):
            # C# merges namespaces, so extending them is Swift's alone.
            if language == "csharp" and "--extend-namespace" in selection:
                continue
            run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", PACKED.name, *selection, "--language", language, "--namespace", space,
                                  "--access", "internal", "--out-dir", str(target / directory), "--split", split], cwd=PACKED.parent, capture_output=True, check=False)
            if run.returncode != 0:
                raise SystemExit(f"The packed fixture does not generate split: {run.stderr.decode('utf-8', 'replace').strip()}")
    for directory, files, selection, space, name, split in SETS:
        for language, target in (("csharp", csharp), ("swift", swift)):
            output = ["--out-dir", str(target / name), "--split", split] if split else ["-o", str(target / (f"{name}.g.cs" if language == "csharp" else f"{name}.swift"))]
            run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", *files, *selection, "--language", language, "--namespace", space,
                                  "--access", "internal", *output], cwd=directory, capture_output=True, check=False)
            if run.returncode != 0:
                raise SystemExit(f"The schema set {name} does not generate: {run.stderr.decode('utf-8', 'replace').strip()}")
    suffixed, mismatches = {}, []
    for suffix, space in SUFFIXES:
        for language, target in (("csharp", csharp / f"{space}.g.cs"), ("swift", swift / f"{space}.swift")):
            run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", MESSAGES.name, "--root", ":Game", "--values", "--message-suffix", suffix,
                                  "--language", language, "--namespace", space, "--access", "internal", "-o", str(target)], cwd=MESSAGES.parent, capture_output=True, check=False)
            if run.returncode != 0:
                raise SystemExit(f"The message fixture does not generate with the suffix {suffix}: {run.stderr.decode('utf-8', 'replace').strip()}")
            suffixed[suffix, language] = target.read_text(encoding="utf-8")
    for language in ("csharp", "swift"):
        renamed = suffixed["Message", language].replace("ShieldMessage", "ShieldMsg").replace("MoveMessage", "MoveMsg").replace("SuffixA", "SuffixB")
        if renamed != suffixed["Msg", language]:
            mismatches.append(f"{language}: the generations with the suffixes Message and Msg differ beyond the message type names")
    for target, generations in HIDING:
        for index, (selection, space, *source) in enumerate(generations):
            schema = source[0] if source else PACKED
            (WORK / "swift/Sources" / target).mkdir(parents=True, exist_ok=True)
            run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", schema.name, *selection, "--language", "swift", "--namespace", space,
                                  "--access", "internal", "-o", str(WORK / "swift/Sources" / target / f"Generation{index}.swift")], cwd=schema.parent, capture_output=True, check=False)
            if run.returncode != 0:
                raise SystemExit(f"The fixture {schema.name} does not generate for {target}: {run.stderr.decode('utf-8', 'replace').strip()}")
    # The TypeScript gate and the split output of the role and handle fixtures compile beside the corpus schemas.
    for name, sources, roots in (("Gate", [GATE_SCHEMA], ["First", "Second"]), ("NetworkGate", [NETWORK_GATE], ["Names"])):
        code, error = generate(typescript / "schemas" / name, sources, roots[0], [], "typescript", "", [argument for root in roots[1:] for argument in ("--root", root)], values=False)
        if code is None:
            raise SystemExit(f"The {name} schema does not generate as TypeScript: {error}")
        (typescript / f"{name}.ts").write_text(code, encoding="utf-8")
    for directory, files, selection, name in TYPESCRIPT_SETS:
        run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", *files, *selection, "--language", "typescript", "-o", str(typescript / f"{name}.ts")],
                             cwd=directory, capture_output=True, check=False)
        if run.returncode != 0:
            raise SystemExit(f"The schema set {name} does not generate as TypeScript: {run.stderr.decode('utf-8', 'replace').strip()}")
    # The checked-in party values and visibility rules of a network, which compare-schema-generation.py keeps current.
    shutil.copy(ROOT / "implementation/typescript/Generated/VisibilityWire.ts", typescript / "VisibilityWire.ts")
    for split, selection, space in SPLITS:
        # TypeScript wire code converts through models and models bind no external types.
        dropped = ("--bindings",) if "--model" in selection else ("--values", "--bindings")
        run = subprocess.run(["dotnet", str(CSHARP_CLI), "schema", "generate", *ROLE_FILES, *[item for item in selection if item not in dropped],
                              "--language", "typescript", "--namespace", space, "--out-dir", str(typescript / "split" / space), "--split", split], cwd=ROLES, capture_output=True, check=False)
        if run.returncode != 0:
            raise SystemExit(f"The role fixture does not generate as TypeScript split by {split}: {run.stderr.decode('utf-8', 'replace').strip()}")
    (typescript / "Harness.ts").write_text(typescript_program(typescript_entries), encoding="utf-8")
    (typescript / "node.d.ts").write_text('declare module "node:fs" {\n    export function readFileSync(file: number, encoding: "utf8"): string;\n}\n'
                                           "declare const console: { log(text: string): void };\n", encoding="utf-8")
    typescript_project(typescript)
    (csharp / "Harness.cs").write_text(csharp_program(entries), encoding="utf-8")
    (csharp / "Harness.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <LangVersion>9</LangVersion>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <!-- The harness checks shared baselines, so the conditional code of every schema compiles and runs; Unity below compiles without it. -->
    <DefineConstants>$(DefineConstants);GES_CHECK_SHARING</DefineConstants>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{ROOT / 'implementation/csharp/GameEventScript.Runtime/src/GameEventScript.Runtime.csproj'}" />
    <ProjectReference Include="{ROOT / 'implementation/csharp/GameEventScript.Network/src/GameEventScript.Network.csproj'}" />
  </ItemGroup>
</Project>
""", encoding="utf-8")
    (swift / "main.swift").write_text(swift_program(entries, throwing), encoding="utf-8")
    (WORK / "swift/Package.swift").write_text(f"""// swift-tools-version: 6.1
import PackageDescription

let package = Package(
    name: "Harness",
    platforms: [.macOS("10.15.4")],
    dependencies: [
        .package(path: "{ROOT / 'implementation/swift/GameEventScriptRuntime'}"),
        .package(path: "{ROOT / 'implementation/swift/GameEventScriptNetwork'}"),
    ],
    targets: [
        .executableTarget(
            name: "Harness",
            dependencies: [
                .product(name: "GameEventScriptRuntime", package: "GameEventScriptRuntime"),
                .product(name: "GameEventScriptNetwork", package: "GameEventScriptNetwork"),
            ],
            swiftSettings: [.unsafeFlags(["-warnings-as-errors"]), .define("GES_CHECK_SHARING")]
        ),
        .target(
            name: "HidingPrefix",
            dependencies: [.product(name: "GameEventScriptRuntime", package: "GameEventScriptRuntime")],
            swiftSettings: [.unsafeFlags(["-warnings-as-errors"])]
        ),
        .target(
            name: "HidingGlobal",
            dependencies: [.product(name: "GameEventScriptRuntime", package: "GameEventScriptRuntime")],
            swiftSettings: [.unsafeFlags(["-warnings-as-errors"])]
        ),
        .target(
            name: "SharedTop",
            dependencies: [.product(name: "GameEventScriptRuntime", package: "GameEventScriptRuntime")],
            swiftSettings: [.unsafeFlags(["-warnings-as-errors"])]
        ),
        // The same sources without the check, as release builds of users compile them; one build shares the Runtime.
        .executableTarget(
            name: "Unchecked",
            dependencies: [
                .product(name: "GameEventScriptRuntime", package: "GameEventScriptRuntime"),
                .product(name: "GameEventScriptNetwork", package: "GameEventScriptNetwork"),
            ],
            swiftSettings: [.unsafeFlags(["-warnings-as-errors"])]
        ),
    ]
)
""", encoding="utf-8")
    # Unity compiles C# 9 against .NET Standard 2.1, without unsafe code.
    unity = WORK / "csharp-unity"
    unity.mkdir()
    (unity / "Unity.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.1</TargetFramework>
    <LangVersion>9</LangVersion>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>false</AllowUnsafeBlocks>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../csharp/**/*.g.cs" />
    <ProjectReference Include="{ROOT / 'implementation/csharp/GameEventScript.Runtime/src/GameEventScript.Runtime.csproj'}" />
    <ProjectReference Include="{ROOT / 'implementation/csharp/GameEventScript.Network/src/GameEventScript.Network.csproj'}" />
  </ItemGroup>
</Project>
""", encoding="utf-8")
    # The unchecked Swift target compiles copies of the harness sources.
    unchecked_swift = WORK / "swift/Sources/Unchecked"
    shutil.copytree(swift, unchecked_swift)
    # Release builds of users skip the check of shared baselines; this program holds the guarantee that remains there. Its
    # control removes the guard of the unchanged list from the same code and must fail, so the program cannot pass vacuously.
    fleet_directory = WORK / "schemas/fleet"
    fleet_directory.mkdir(parents=True)
    fleet, error = generate(fleet_directory, [FLEET_FIXTURE.read_text(encoding="utf-8")], "Fleet", [("worldSize", "2km")], "csharp", "Unchecked")
    if fleet is None:
        raise SystemExit(f"The fleet fixture does not generate: {error}")
    reading = fleet.index("internal bool __ReadDelta(Fleet baseline")
    guard = fleet.find("if (!ReferenceEquals(Ships, baseline.Ships))", reading)
    if guard < 0:
        raise SystemExit("The fleet code has no guard for a shared list in its delta reader.")
    unguarded = fleet[:guard] + "if (true)" + fleet[guard + len("if (!ReferenceEquals(Ships, baseline.Ships))"):]
    # The projects share one artifacts directory in the cache, so each has a project name of its own.
    for name, project_name, code in (("csharp-unchecked", "Unchecked", fleet), ("csharp-unchecked-control", "UncheckedControl", unguarded)):
        project = WORK / name
        project.mkdir()
        (project / "Fleet.g.cs").write_text(code, encoding="utf-8")
        (project / "Program.cs").write_text(UNCHECKED_PROGRAM, encoding="utf-8")
        (project / f"{project_name}.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <LangVersion>9</LangVersion>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{ROOT / 'implementation/csharp/GameEventScript.Runtime/src/GameEventScript.Runtime.csproj'}" />
  </ItemGroup>
</Project>
""", encoding="utf-8")
    # The C# and Swift builds run on the cache's copy of exactly these inputs; the TypeScript check is cheap and stays here.
    for name in ("csharp", "csharp-unity", "csharp-unchecked", "csharp-unchecked-control"):
        sync_build_inputs(WORK / name, BUILD / name)
    sync_build_inputs(WORK / "swift", BUILD / "swift", keep=[".build"])
    csharp_options = ["-c", "Release", "--artifacts-path", str(CSHARP_BUILD), "-nologo"]
    for command in (["dotnet", "build", str(BUILD / "csharp-unity"), *csharp_options],
                    ["dotnet", "build", str(BUILD / "csharp"), *csharp_options],
                    ["dotnet", "build", str(BUILD / "csharp-unchecked"), *csharp_options],
                    ["dotnet", "build", str(BUILD / "csharp-unchecked-control"), *csharp_options],
                    ["swift", "build", "-c", "release", "--package-path", str(BUILD / "swift"), "--disable-build-manifest-caching"],
                    [str(TYPESCRIPT_TOOLS / "tsc"), "-p", str(typescript)],
                    [str(TYPESCRIPT_TOOLS / "esbuild"), str(typescript / "Harness.ts"), "--bundle", "--platform=node", "--format=esm", f"--tsconfig={typescript / 'tsconfig.json'}",
                     "--log-level=warning", f"--outfile={WORK / 'typescript-bin/harness.mjs'}"]):
        build = subprocess.run(command, capture_output=True, check=False)
        if build.returncode != 0:
            errors = [line for line in build.stdout.decode("utf-8", "replace").splitlines() + build.stderr.decode("utf-8", "replace").splitlines() if "error" in line]
            raise SystemExit("\n".join(dict.fromkeys(errors[:40])) or f"{command[0]} build failed")
    lines = "".join(f"{index} {operation} {data or '.'} {second or '.'} {'-' if limit is None else limit}\n" for _, index, operation, data, second, limit, _ in requests)
    runs = {"C#": ["dotnet", str(CSHARP_BUILD / "bin/Harness/release/Harness.dll")], "Swift": [str(BUILD / "swift/.build/release/Harness")]}
    typescript_indices = {entry[0] for entry in typescript_entries}
    failures = len(mismatches)
    for mismatch in mismatches:
        print(mismatch)
    guarantee = subprocess.run(["dotnet", str(CSHARP_BUILD / "bin/Unchecked/release/Unchecked.dll")], capture_output=True, check=False)
    if guarantee.returncode != 0:
        failures += 1
        print("C# unchecked:", (guarantee.stdout + guarantee.stderr).decode("utf-8", "replace").strip())
    control = subprocess.run(["dotnet", str(CSHARP_BUILD / "bin/UncheckedControl/release/UncheckedControl.dll")], capture_output=True, check=False)
    if control.returncode == 0:
        failures += 1
        print("C# unchecked control: the program passes without the guard of a shared list.")
    typescript_requests = [request for request in requests if request[1] in typescript_indices]
    typescript_lines = "".join(f"{index} {operation} {data or '.'} {second or '.'} {'-' if limit is None else limit}\n" for _, index, operation, data, second, limit, _ in typescript_requests)
    output = subprocess.run(["node", str(WORK / "typescript-bin/harness.mjs")], input=typescript_lines.encode(), capture_output=True, check=True).stdout.decode().splitlines()
    if len(output) != len(typescript_requests):
        raise SystemExit(f"TypeScript: {len(output)} results for {len(typescript_requests)} requests")
    for (case_id, _, operation, data, _, _, expected), observed in zip(typescript_requests, output):
        problem = verdict(expected, observed, data)
        if problem:
            failures += 1
            print(f"TypeScript {case_id} {operation}: {problem}")
    for port, command in runs.items():
        interop = subprocess.run([*command, "suffixes"], capture_output=True, check=False).stdout.decode().strip()
        if interop != "ok":
            failures += 1
            print(f"{port} message suffixes: {interop or 'no result'}")
        output = subprocess.run(command, input=lines.encode(), capture_output=True, check=True).stdout.decode().splitlines()
        if len(output) != len(requests):
            raise SystemExit(f"{port}: {len(output)} results for {len(requests)} requests")
        for (case_id, _, operation, data, _, _, expected), observed in zip(requests, output):
            problem = verdict(expected, observed, data)
            if problem:
                failures += 1
                print(f"{port} {case_id} {operation}: {problem}")
    skipped_text = ", ".join(f"{count} {code}" for code, count in sorted(skipped.items()))
    print(f"{len(entries)} generated schemas ({sum(1 for entry in entries if entry[-1])} with models), {len(requests)} operations in each port: {failures} failures; skipped {skipped_text or 'none'}")
    typescript_text = ", ".join(f"{count} {code}" for code, count in sorted(typescript_skipped.items()))
    print(f"TypeScript: {len(typescript_entries)} generated schemas, {len(typescript_requests)} operations; skipped {typescript_text or 'none'}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
