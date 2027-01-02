#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Require that computed schema fields give the values of the GES virtual machine.

Every schemaApi case of the corpus that decodes a record with computed fields is turned into a GES program: each schema
becomes a script record with the same computed expressions, the record is constructed from the case's input, and the
program prints each computed field. Both CLIs run it on their virtual machine, and every printed value must have the bits of
the corpus expectation, which the value path of both runtimes and the generated code of both languages already meet. A case
that compares binary64 within a number of ULPs, for functions of the platform's math library such as `sin` or `exp`, is
compared within that tolerance; square roots, rounding and arithmetic stay bit-exact.
A computed field without a result is a plain nothing in a schema and has a reason of GES, such as #invalidMath, in a script;
both print as nothing and count as equal.
A computed Boolean without a result is false in a schema and keeps its reason in a script, so the program prints it `as :Boolean`,
which gives the value a schema gives.
Closed tags and handles, which computed fields compare with `=` and `<>`, become Tag fields and internal handles of the
script, whose identity a handle compares as a schema handle does; a version is left out, since equality ignores it.
Date and time fields become fields of the same type, constructed from their text.
Records with spatial fields are counted apart: this check does not translate them, so the corpus suite
runtime.computed-spatial-records runs their expressions as script records on both virtual machines instead.
--self-test qualifies the comparison with negative controls.
"""
import argparse
import json
from pathlib import Path
import re
import struct
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "conformance/runner"))
from core.corpus import read_corpus  # noqa: E402

SWIFT_CLI = ROOT / "artifacts/swift/packages/debug/ges"
CSHARP_CLI = ROOT / "artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"
TIMEOUT_SECONDS = 120

# The symbols of the portable unit names, as literals spell them.
SYMBOLS = {"degree": "°", "meter": "m", "second": "s", "meterPerSecond": "m/s", "meterPerSecondSquared": "m/s²", "kilogram": "kg",
           "newton": "N", "joule": "J", "watt": "W", "volt": "V", "ampere": "A", "hertz": "Hz", "squareMeter": "m²", "cubicMeter": "m³",
           "wattPerSquareMeter": "W/m²", "kelvin": "K", "degreePerSecond": "°/s", "decibel": "dB", "wattPerKelvin": "W/K",
           "joulePerKelvin": "J/K", "pascal": "Pa", "kilogramPerCubicMeter": "kg/m³", "joulePerKilogram": "J/kg",
           "joulePerKilogramKelvin": "J/(kg·K)", "newtonMeter": "N·m", "kilogramSquareMeter": "kg·m²", "degreePerSecondSquared": "°/s²",
           "kilogramPerSecond": "kg/s", "ohm": "Ω", "coulomb": "C", "byte": "B", "bytePerSecond": "B/s", "displayPoint": "dp",
           "em": "em", "newtonSecond": "N·s", "newtonPerMeter": "N/m", "newtonSecondPerMeter": "N·s/m", "cubicMeterPerSecond": "m³/s",
           "kilogramPerSquareMeter": "kg/m²", "decibelPerMeter": "dB/m", "farad": "F", "lux": "lx", "lumen": "lm", "tesla": "T",
           "wattPerMeterKelvin": "W/(m·K)", "joulePerSquareMeter": "J/m²", "henry": "H", "sievert": "Sv",
           "character": "ch", "meterPerWatt": "m/W"}


def lines(text):
    """The source with one entry of a schema on each line: without comments, a bracketed part or a clause behind a line break on the line of its
    entry, and the entries of a schema on lines of their own."""
    text = re.sub(r'("(?:\\.|[^"\\])*")|//[^\n]*', lambda match: match.group(1) or "", text)
    result, brackets = [], []
    for part in re.findall(r'"(?:\\.|[^"\\])*"|\s*\n\s*|.', text, re.S):
        if part in ("(", "[", "{"):
            brackets.append(part)
            result.append("{\n" if part == "{" else part)
        elif part in (")", "]", "}"):
            brackets.pop()
            result.append("\n}" if part == "}" else part)
        elif part == "," and brackets and brackets[-1] == "{":
            result.append("\n")
        elif part.isspace() and "\n" in part:
            result.append(" " if brackets and brackets[-1] != "{" else "\n")
        else:
            result.append(part)
    return re.sub(r"\s*\n\s*(?=\||otherwise\b)", " ", re.sub(r"\s*\n\s*", "\n", "".join(result)))


def schemas(formatted):
    """The schemas of a source in the form of `lines`: name -> list of (field, type text, computed expression or None). Roles before
    `schema` are dropped, and a let's value replaces its name in the computed expressions."""
    result = {}
    for match in re.finditer(r"(?ms)^(?:[\w(), ]+ )?schema :(\w+) as \{\n(.*?)^\}", formatted):
        fields, lets = [], {}
        for line in match.group(2).splitlines():
            let = re.match(r"let (\w+) be (.*)$", line)
            if let:
                lets[let.group(1)] = let.group(2)
                continue
            entry = re.match(r"(\w+): (.*)$", line)
            if not entry:
                return None
            name, rest = entry.groups()
            computed = None
            if " computed by " in rest:
                rest, computed = rest.split(" computed by ", 1)
                for let_name, let_value in lets.items():
                    computed = re.sub(rf"(?<![\w.]){let_name}\b", f"({let_value})", computed)
            fields.append((name, rest, computed))
        result[match.group(1)] = fields
    return result


def declarations(formatted):
    """The id types of the handle types of a source in the form of `lines`, by name, and the names of its tag sets."""
    handles = {name: identity for name, identity in re.findall(r"(?m)^handle @(\w+) of :\w+ with id (.*?)(?: versioned by .*)?$", formatted)}
    return handles, set(re.findall(r"(?m)^(?:shared )?tags :(\w+) as ", formatted))


def record_type(text, tags=()):
    """The script record field type of a schema type: its kind and unit, without constraints."""
    handle = re.match(r"@(\w+)", text)
    if handle:
        return f"@{handle.group(1)}"
    if re.match(r":Tag\(", text) or any(re.match(rf":{name}\b", text) for name in tags):
        return ":Tag"
    for pattern, kind in ((r":Quantity\(([^)]*)\)", None), (r":Number\b", ":Number"), (r":Percentage\b", ":Percentage"),
                          (r":Boolean\b", ":Boolean"), (r":List\b", ":List")):
        match = re.match(pattern, text)
        if match:
            return kind or f":Quantity({match.group(1)})"
    match = re.match(r":([A-Z]\w*)", text)
    return f":{match.group(1)}" if match else None


def literal(value):
    """A corpus value as GES source."""
    kind = value["type"]
    unit = SYMBOLS[value["unit"][1:]] if "unit" in value else ""
    if kind.endswith(".int64") or kind.endswith(".binary64"):
        # Source has no exponent or infinity literal: such a number is a converted text or the constant, scaled to its unit.
        text = value["value"]
        if text in ("Infinity", "-Infinity") or "e" in text.lower():
            number = text.replace("Infinity", "infinity") if "Infinity" in text else f'("{text}" as :Number)'
            return f"({number} * 1{unit})" if unit else number if number.startswith("(") else f"({number})"
        return f"{text}{unit}" if not text.startswith("-") else f"({text}{unit})"
    if kind == ":Percentage":
        return f"({value['value']} as :Percentage)"
    if kind == ":Boolean":
        return "true" if value["value"] in (True, "true") else "false"
    if kind == ":List":
        return "[" + ", ".join(literal(item) for item in value.get("items", [])) + "]"
    if kind == ":Nothing":
        return "nothing"
    if kind == ":Text":
        return json.dumps(value["value"], ensure_ascii=False)
    if kind == ":Tag":
        return "#" + value["value"]
    if kind in TEMPORAL:
        # A date and time value is constructed from its canonical text.
        return f"{kind}({json.dumps(value['value'])})"
    if kind == ":Handle":
        # An internal handle of the script: its numeric id, without the version that equality ignores.
        name, identity = re.fullmatch(r"@(\w+):(-?\d+)(?:~\w+)?", value["value"]).groups()
        return f"@{name}({identity})"
    entries = [f"{entry['key']}: {literal(entry['value'])}" for entry in value.get("entries", []) if entry["value"]["type"] != ":Nothing"]
    return f"{kind}({', '.join(entries)})"


TEMPORAL = (":Instant", ":DateTime", ":Date", ":Time", ":YearWeek", ":YearMonth", ":Duration")


def program(declared, root, value, handles=None, tags=()):
    """A program that constructs the record and prints its computed fields, each as its number, ratio or Boolean. A handle
    type that a field names becomes an internal handle of a stand-in state, since only its identity is compared."""
    lines = []
    named = sorted({kind[1:] for fields in declared.values() for _, text, _ in fields if (kind := record_type(text, tags) or "").startswith("@")})
    if named:
        lines.append("record :HandleState as { n: :Number }")
    for name in named:
        if name not in (handles or {}):
            return None, []
        lines.append(f"handle @{name} of :HandleState with id {handles[name]}")
    for name, fields in declared.items():
        parts = []
        for field, text, computed in fields:
            kind = record_type(text, tags)
            if kind is None:
                return None, []
            parts.append(f"  {field}: {kind}" + (f" computed by {computed}" if computed else ""))
        lines += [f"record :{name} as {{", ",\n".join(parts), "}"]
    printed = []
    lines += ["on Main(args) {", f"  let value be {literal(value)}"]
    for field, text, computed in declared[root]:
        if computed is None:
            continue
        kind = record_type(text, tags)
        shown = f"value.{field} as :Quantity(none)" if kind.startswith(":Quantity") else f"value.{field} as {kind}" if kind == ":Boolean" else f"value.{field} as :Number" if kind == ":Percentage" else f"value.{field}"
        lines.append(f"  emit ConsoleOut({shown})")
        printed.append(field)
    lines.append("}")
    return "\n".join(lines) + "\n", printed


def bits(text):
    """A printed value: the bits of a number, a Boolean, or nothing."""
    if text in ("true", "false", "nothing"):
        return text
    number = {"Infinity": "inf", "-Infinity": "-inf", "∞": "inf", "-∞": "-inf"}.get(text, text)
    return format(struct.unpack(">Q", struct.pack(">d", float(number)))[0], "016x")


def expected(value):
    kind = value["type"]
    if kind == ":Nothing":
        return "nothing"
    if kind == ":Boolean":
        return "true" if value["value"] in (True, "true") else "false"
    return bits(value["value"])


def ordered(word):
    """The position of binary64 bits in the order of the numbers, as the runner counts ULPs."""
    value = int(word, 16)
    return (~value & (2**64 - 1)) if value >> 63 else value | (1 << 63)


def close(want, got, ulps):
    """Whether two printed values match: exactly, or finite numbers within the case's ULP tolerance."""
    if want == got:
        return True
    if ulps == 0 or want in ("true", "false", "nothing") or got in ("true", "false", "nothing"):
        return False
    infinite = ("7ff0000000000000", "fff0000000000000")
    if want in infinite or got in infinite:
        return False
    return abs(ordered(want) - ordered(got)) <= ulps


def difference(wanted, seen, ulps=0):
    """None when the virtual machine printed the expected values, otherwise a short description."""
    if len(wanted) != len(seen):
        return f"expected {len(wanted)} values, got {seen}"
    for (name, want), got in zip(wanted, seen):
        if not close(want, got, ulps):
            return f"{name}: expected {want}, got {got}"
    return None


def tolerance(case):
    """The ULPs a case allows for binary64, 0 for its default exact comparison."""
    config = (case.metadata.get("comparison") or {}).get("binary64") or {"mode": "exact"}
    return config.get("maxUlps", 0) if config.get("mode") == "ulp" else 0


SPATIAL = re.compile(r":(?:Vector|Point|Box|Disc|Poly)\b")


def spatial(sources):
    """Whether a schema holds a spatial value, which the script records of this check cannot translate."""
    return any(SPATIAL.search(text) for text in sources)


def cases(paths, skipped=None):
    result = []
    for case in read_corpus(paths):
        api = case.metadata.get("schemaApi") if case.kind == "schemaApi" else None
        decoded = ((case.expected or {}).get("schema") or {}).get("decoded") or {}
        if not isinstance(api, dict) or "computed by" not in "".join(api.get("sources") or []) or "value" not in decoded or "encode" not in api:
            continue
        if spatial(api["sources"]):
            if skipped is not None:
                skipped.append(case.id)
            continue
        result.append((case.id, api["sources"], api["root"], api["encode"], decoded["value"], tolerance(case)))
    return result


def check(csharp, swift, skipped=None):
    failures = []
    items = cases(sorted((ROOT / "conformance/suites").rglob("*.md")), skipped)
    for case_id, sources, root, value, decoded, ulps in items:
        with tempfile.TemporaryDirectory() as temporary:
            work = Path(temporary)
            for index, text in enumerate(sources):
                (work / f"s{index}.gess").write_text(text, encoding="utf-8")
            formatted = ""
            for index in range(len(sources)):
                run = subprocess.run([*csharp, "schema", "format", f"s{index}.gess"], cwd=work, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
                if run.returncode != 0:
                    failures.append(f"{case_id}: format failed: {run.stderr.decode('utf-8', 'replace').strip()}")
                formatted += lines(run.stdout.decode("utf-8")) + "\n"
            declared = schemas(formatted)
            handles, tags = declarations(formatted)
            text, printed = program(declared, root, value, handles, tags) if declared and root in declared else (None, [])
            if text is None:
                failures.append(f"{case_id}: the schemas do not translate to script records")
                continue
            (work / "computed.ges").write_text(text, encoding="utf-8")
            entries = {entry["key"]: entry["value"] for entry in decoded["entries"]}
            wanted = [(name, expected(entries[name])) for name in printed]
            for port, command in (("C#", csharp), ("Swift", swift)):
                run = subprocess.run([*command, "run", "computed.ges"], cwd=work, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
                if run.returncode != 0:
                    failures.append(f"{port} {case_id}: {run.stderr.decode('utf-8', 'replace').strip()}")
                    continue
                found = difference(wanted, [bits(line) for line in run.stdout.decode("utf-8").splitlines()], ulps)
                if found:
                    failures.append(f"{port} {case_id}: {found}")
    return len(items), failures


def self_test():
    assert difference([("a", bits("1"))], [bits("1")]) is None
    assert difference([("a", bits("0.1"))], [bits("0.30000000000000004")])
    assert difference([("a", "nothing")], [bits("0")])
    assert difference([("a", "true")], ["false"])
    assert difference([("a", "true")], [])
    assert difference([("a", bits("0.5"))], [bits("0.49999999999999994")], 4) is None
    assert difference([("a", bits("0.5"))], [bits("0.49999999999999994")])
    assert difference([("a", bits("1"))], [bits("1.0000000000000011")], 4)
    assert difference([("a", "nothing")], [bits("0")], 4)
    assert difference([("a", bits("inf"))], [bits("1.7976931348623157e308")], 4)
    assert difference([("a", bits("-0.0"))], [bits("0")], 4) is None
    assert literal({"type": ":Quantity.binary64", "value": "0.25", "unit": ":second"}) == "0.25s"
    assert literal({"type": ":Percentage", "value": "0.25"}) == "(0.25 as :Percentage)"
    assert literal({"type": ":Number.binary64", "value": "5e-324"}) == '("5e-324" as :Number)'
    assert literal({"type": ":Quantity.binary64", "value": "-Infinity", "unit": ":meter"}) == "(-infinity * 1m)"
    assert record_type(":Quantity(W) between 0W and 1kW step 1W") == ":Quantity(W)"
    assert record_type(":Number integer optional") == ":Number" and record_type(":Quantity(m) integer") == ":Quantity(m)"
    assert record_type(":Tag(#a, #b) optional") == ":Tag" and record_type(":Rank optional", {"Rank"}) == ":Tag"
    assert record_type("@Profile~ optional") == "@Profile" and record_type(":Ranked", {"Rank"}) == ":Ranked"
    assert literal({"type": ":Handle", "value": "@Profile:4~9"}) == "@Profile(4)"
    assert literal({"type": ":Tag", "value": "boss"}) == "#boss"
    assert literal({"type": ":Date", "value": "2026-05-04"}) == ':Date("2026-05-04")'
    assert record_type(":Duration exact between 'PT0S' and 'PT40H'") == ":Duration" and record_type(":YearWeek optional") == ":YearWeek"
    assert declarations("handle @P of :S with id :Number integer between 0 and 9 versioned by revision max 9\ntags :R as (#a, #b)\n") == (
        {"P": ":Number integer between 0 and 9"}, {"R"})
    text, printed = program({"S": [("p", "@P", None), ("q", "@P~ optional", None), ("x", ":Boolean", "p = q default false")]}, "S",
                            {"type": ":S", "entries": [{"key": "p", "value": {"type": ":Handle", "value": "@P:1"}}]}, {"P": ":Number"})
    assert "handle @P of :HandleState with id :Number\n" in text and "p: @P(1)" in text and printed == ["x"]
    assert spatial(["schema :S as {\n  v: :Vector(m) computed by :Vector(x: 1m, y: 1m)\n}\n"])
    assert not spatial(["schema :S as {\n  vectorX: :Number\n}\n"])
    declared = {"S": [("a", ":Number | :Text", None), ("b", ":Number", "a * (1, 2)")]}
    for text in ("schema :S as {\n  a: :Number | :Text\n  b: :Number computed by a * (1, 2)\n}\n",
                 "schema :S as { a: :Number | :Text, b: :Number computed by a * (1, 2) } // c\n",
                 "schema :S as {\n  // }\n  a: :Number\n    | :Text, // c\n\n  b: :Number computed by a * (1,\n    2)\n}\n"):
        assert schemas(lines(text)) == declared
    assert schemas(lines("schema :S as { a: :Number }\n")) != declared
    print("Computed field comparison controls passed.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--csharp", type=Path, default=CSHARP_CLI, help="C# GameEventScript.Tool.dll")
    parser.add_argument("--swift", type=Path, default=SWIFT_CLI, help="Swift ges executable")
    parser.add_argument("--self-test", action="store_true", help="only check the comparison with negative controls")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return 0
    skipped = []
    count, failures = check(["dotnet", str(args.csharp)], [str(args.swift)], skipped)
    for line in failures:
        print(line)
    print(f"{count} records with computed fields on both virtual machines: {len(failures)} differences")
    print(f"{len(skipped)} records with spatial fields left to runtime.computed-spatial-records")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
