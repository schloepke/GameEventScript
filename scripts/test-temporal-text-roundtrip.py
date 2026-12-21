#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Verify actual C# ↔ Swift date and time text exchange against an independent Python calendar oracle.

`--typescript` adds the TypeScript client runtime as a third party (built by scripts/test-typescript.sh, which needs
Node.js). It writes and reads text with its constructors and the readers of @gameeventscript/runtime/time; having no
literal parsing, it answers no `parsed`, which is compared only where an adapter gives it."""

import argparse
import datetime
import json
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "artifacts/swift/temporal-text-roundtrip"
PACKAGE = ROOT / "implementation/swift/GameEventScriptConformance"
SCRATCH = ROOT / "artifacts/swift/conformance"
PROJECT = ROOT / "implementation/csharp/GameEventScript.Conformance/fixture-exporter"
MASK = (1 << 64) - 1
SEED = 0x47455354494D4521
RANDOM_COUNT = 1024
TYPES = ("Instant", "DateTime", "Date", "Time", "YearWeek", "YearMonth", "Duration")
EPOCH = datetime.date(1970, 1, 1)
EPOCH_MONDAY = datetime.date(1969, 12, 29)
MS_PER_DAY = 86_400_000
MIN_DAY = (datetime.date(1, 1, 1) - EPOCH).days
MAX_DAY = (datetime.date(9999, 12, 31) - EPOCH).days
MIN_WEEK = (datetime.date.fromisocalendar(1, 1, 1) - EPOCH_MONDAY).days // 7
MAX_WEEK = (datetime.date.fromisocalendar(9999, 52, 1) - EPOCH_MONDAY).days // 7
MIN_MONTH = (1 - 1970) * 12
MAX_MONTH = (9999 - 1970) * 12 + 11
MAX_DURATION = (119_987, 3_652_058, 315_537_897_599_999)


def samples():
    # Fixed SplitMix64 stream, independent of the product RNG and Python's random module.
    state = SEED
    while True:
        state = (state + 0x9E3779B97F4A7C15) & MASK
        value = ((state ^ (state >> 30)) * 0xBF58476D1CE4E5B9) & MASK
        value = ((value ^ (value >> 27)) * 0x94D049BB133111EB) & MASK
        yield value ^ (value >> 31)


STREAM = samples()


def uniform(low, high):
    return low + next(STREAM) % (high - low + 1)


# The independent oracle: Python's proleptic Gregorian calendar and ISO weeks, never the product formatter.
def day_date(day):
    return EPOCH + datetime.timedelta(days=day)


def time_parts(milliseconds):
    return milliseconds // 3_600_000, milliseconds // 60_000 % 60, milliseconds // 1000 % 60, milliseconds % 1000


def time_text(milliseconds):
    hour, minute, second, fraction = time_parts(milliseconds)
    text = f"{hour:02d}:{minute:02d}"
    if second or fraction:
        text += f":{second:02d}"
        if fraction:
            text += f".{fraction:03d}"
    return text


def duration_text(months, days, milliseconds):
    if months == days == milliseconds == 0:
        return "PT0S"
    sign = "-" if min(months, days, milliseconds) < 0 else ""
    months, days, milliseconds = abs(months), abs(days), abs(milliseconds)
    text = sign + "P"
    if months >= 12:
        text += f"{months // 12}Y"
    if months % 12:
        text += f"{months % 12}M"
    if days:
        text += f"{days}D"
    if milliseconds:
        text += "T"
        hours, rest = divmod(milliseconds, 3_600_000)
        minutes, rest = divmod(rest, 60_000)
        seconds, fraction = divmod(rest, 1000)
        if hours:
            text += f"{hours}H"
        if minutes:
            text += f"{minutes}M"
        if seconds or fraction:
            text += str(seconds) + (f".{fraction:03d}".rstrip("0") if fraction else "") + "S"
    return text


def value(kind, *counts):
    """One sample: request parts, identity, canonical text and alternative valid readings."""
    if kind == "Duration":
        months, days, milliseconds = counts
        parts = {"type": kind, "months": months, "days": days, "milliseconds": milliseconds}
        return parts, f"Duration:{months}:{days}:{milliseconds}", duration_text(months, days, milliseconds), duration_forms(*counts)
    count = counts[0]
    identity = f"{kind}:{count}"
    if kind == "Date":
        date = day_date(count)
        return {"type": kind, "day": count}, identity, date.isoformat(), [form for form, _ in date_forms(date)]
    if kind == "Time":
        hour, minute, second, fraction = time_parts(count)
        parts = {"type": kind, "hour": hour, "minute": minute, "second": second, "millisecond": fraction}
        return parts, identity, time_text(count), [form for form, _ in time_forms(count)]
    if kind in ("DateTime", "Instant"):
        day, milliseconds = divmod(count, MS_PER_DAY)
        date = day_date(day)
        text = date.isoformat() + "T" + time_text(milliseconds)
        if kind == "Instant":
            return {"type": kind, "epoch": count}, identity, text + "Z", instant_forms(count)
        hour, minute, second, fraction = time_parts(milliseconds)
        parts = {"type": kind, "day": day, "hour": hour, "minute": minute, "second": second, "millisecond": fraction}
        times = time_forms(milliseconds)
        # A date-time joins forms of one style only.
        return parts, identity, text, [day + "T" + next(time for time, style in times[index:] + times if style == extended)
                                       for index, (day, extended) in enumerate(date_forms(date))]
    if kind == "YearWeek":
        week_year, week, _ = (EPOCH_MONDAY + datetime.timedelta(days=7 * count)).isocalendar()
        return {"type": kind, "weekYear": week_year, "week": week}, identity, f"{week_year:04d}-W{week:02d}", [f"{week_year:04d}W{week:02d}"]
    year, month = 1970 + count // 12, count % 12 + 1
    return {"type": kind, "year": year, "month": month}, identity, f"{year:04d}-{month:02d}", []


def date_forms(date):
    week_year, week, weekday = date.isocalendar()
    ordinal = date.timetuple().tm_yday
    # Each form with whether it is extended.
    return [(f"{date.year:04d}{date.month:02d}{date.day:02d}", False), (f"{week_year:04d}-W{week:02d}-{weekday}", True),
            (f"{week_year:04d}W{week:02d}{weekday}", False), (f"{date.year:04d}-{ordinal:03d}", True), (f"{date.year:04d}{ordinal:03d}", False)]


def time_forms(milliseconds):
    hour, minute, second, fraction = time_parts(milliseconds)
    forms = [f"{hour:02d}:{minute:02d}:{second:02d}.{fraction:03d}", f"{hour:02d}{minute:02d}{second:02d},{fraction:03d}"]
    if fraction % 10 == 0:
        forms.append(f"{hour:02d}:{minute:02d}:{second:02d}," + f"{fraction:03d}".rstrip("0").ljust(1, "0"))
    if fraction == 0:
        forms.append(f"{hour:02d}{minute:02d}{second:02d}")
        if second == 0:
            forms.append(f"{hour:02d}{minute:02d}")
    # Each form with whether it is extended.
    return [(form, ":" in form) for form in forms]


def instant_forms(epoch):
    forms = []
    for offset in (0, 330, -480, 840, -(23 * 60 + 59)):
        local = epoch + offset * 60_000
        day, milliseconds = divmod(local, MS_PER_DAY)
        if not MIN_DAY <= day <= MAX_DAY:
            continue
        date = day_date(day)
        sign = "-" if offset < 0 else "+"
        hours, minutes = divmod(abs(offset), 60)
        hour, minute, second, fraction = time_parts(milliseconds)
        extended = date.isoformat() + "T" + f"{hour:02d}:{minute:02d}:{second:02d}.{fraction:03d}"
        basic = f"{date.year:04d}{date.month:02d}{date.day:02d}T{hour:02d}{minute:02d}{second:02d}.{fraction:03d}"
        forms.append(extended + f"{sign}{hours:02d}:{minutes:02d}")
        forms.append(basic + f"{sign}{hours:02d}{minutes:02d}")
        if minutes == 0:
            forms.append(extended + f"{sign}{hours:02d}")
    return forms


def duration_forms(months, days, milliseconds):
    if months == days == milliseconds == 0:
        return ["P0D", "PT0.000S", "P0Y0M0W0DT0H0M0S"]
    sign = "-" if min(months, days, milliseconds) < 0 else ""
    months, days, milliseconds = abs(months), abs(days), abs(milliseconds)
    weeks, rest = divmod(days, 7)
    seconds, fraction = divmod(milliseconds, 1000)
    forms = [sign + f"P{months}M{days}DT{seconds}.{fraction:03d}S",
             sign + f"P{months // 12}Y{months % 12}M{weeks}W{rest}DT{milliseconds // 3_600_000}H{milliseconds // 60_000 % 60}M{milliseconds // 1000 % 60},{fraction:03d}S"]
    return forms


INVALID = ["", " 2026-12-16", "2026-12-16 ", "2026-12-16t10:00", "2026-12-16 10:00", "2026-12-16T10:00z", "2026-12-16T100000",
           "20261216T10:00:00", "2026-12-16T10:00-00:00", "2026-12-16T10:00-00", "2026-12-16T10:00+24:00", "2026-12-16T10:00+05:60",
           "2026-12-16T10:00+0530", "20261216T1000+05:30", "24:00", "23:60", "23:59:60", "10:00:00.1234", "10:00:00.", "10", "1000.5",
           "0000-01-01", "10000-01-01", "2026-13-01", "2026-00-10", "2026-02-29", "2026-04-31", "2025-W53", "2026-W00", "2025-W53-1",
           "2026-W01-8", "2026-366", "2026-000", "2026-5", "P", "PT", "-P", "P1.5D", "PT1.5M", "P1D1M", "PT1S1M", "P-1D",
           "+P1D", "P1DT", "p1d", "P1YT", "PT0.1234S", "P119988M", "P3652059D", "PT315537897600S", "2026-12-16Z", "T10:00", "10:00Z"]


def rows():
    """Samples per type: edges plus a fixed random stream."""
    result = []
    edges = {
        "Date": [MIN_DAY, MAX_DAY, 0, -1, 1, (datetime.date(2000, 2, 29) - EPOCH).days, (datetime.date(2026, 12, 16) - EPOCH).days,
                 (datetime.date(2020, 12, 31) - EPOCH).days, (datetime.date(2021, 1, 3) - EPOCH).days, (datetime.date(1, 1, 1) - EPOCH).days + 3],
        "Time": [0, 1, 999, 1000, 60_000, 3_600_000, MS_PER_DAY - 1, 9 * 3_600_000 + 15_250, 12 * 3_600_000 + 100],
        "DateTime": [MIN_DAY * MS_PER_DAY, (MAX_DAY + 1) * MS_PER_DAY - 1, 0, -1, 1, 1_734_000_000_123],
        "Instant": [MIN_DAY * MS_PER_DAY, (MAX_DAY + 1) * MS_PER_DAY - 1, 0, -1, 1, 1_734_000_000_120],
        "YearWeek": [MIN_WEEK, MAX_WEEK, 0, -1, 1, (datetime.date.fromisocalendar(2020, 53, 1) - EPOCH_MONDAY).days // 7],
        "YearMonth": [MIN_MONTH, MAX_MONTH, 0, -1, 1, 11, 12, 683],
    }
    ranges = {"Date": (MIN_DAY, MAX_DAY), "Time": (0, MS_PER_DAY - 1), "DateTime": (MIN_DAY * MS_PER_DAY, (MAX_DAY + 1) * MS_PER_DAY - 1),
              "Instant": (MIN_DAY * MS_PER_DAY, (MAX_DAY + 1) * MS_PER_DAY - 1), "YearWeek": (MIN_WEEK, MAX_WEEK), "YearMonth": (MIN_MONTH, MAX_MONTH)}
    for kind, (low, high) in ranges.items():
        counts = edges[kind] + [uniform(low, high) for _ in range(RANDOM_COUNT)]
        # Whole seconds, minutes and days exercise the shorter written forms.
        if kind in ("Time", "DateTime", "Instant"):
            counts += [count - count % 1000 for count in counts[-64:]] + [count - count % 60_000 for count in counts[-128:-64]]
        result += [value(kind, count) for count in counts]
    durations = [(0, 0, 0), (12, 0, 0), (14, 0, 0), (0, 14, 0), (0, 0, 129_600_000), (0, 0, 1), (0, 0, 10), (0, 0, 100), (0, 0, 1_500),
                 MAX_DURATION, tuple(-part for part in MAX_DURATION), (-1, 0, 0), (0, -1, 0), (0, 0, -1), (1, 1, 1), (0, 0, 86_400_000)]
    for _ in range(RANDOM_COUNT):
        sign = -1 if next(STREAM) & 1 else 1
        mask = next(STREAM) % 8
        parts = [uniform(0, bound) if mask >> index & 1 else 0 for index, bound in enumerate(MAX_DURATION)]
        if next(STREAM) & 1:
            parts = [part // 10 ** uniform(0, 6) for part in parts]
        durations.append(tuple(sign * part for part in parts))
    result += [value("Duration", *parts) for parts in durations]
    return result


def literal(kind, text):
    return f':{kind}("{text}")'


def expected_reads(identity):
    kind = identity.split(":", 1)[0] if identity != "nothing" else None
    return {name: identity if name == kind else "nothing" for name in TYPES}


def write_mismatches(sample, response):
    parts, identity, text, _ = sample
    errors = []
    if response.get("source") != identity:
        errors.append(f"source: expected {identity}, got {response.get('source')!r}")
    if response.get("iso") != text:
        errors.append(f"iso: expected {text!r}, got {response.get('iso')!r}")
    if response.get("formatted") != literal(parts["type"], text):
        errors.append(f"formatted: expected {literal(parts['type'], text)!r}, got {response.get('formatted')!r}")
    return errors


def read_mismatches(identity, response, literals=True):
    errors = []
    if response.get("reads") != expected_reads(identity):
        errors.append(f"reads: expected {expected_reads(identity)}, got {response.get('reads')!r}")
    if literals and response.get("parsed") != identity:
        errors.append(f"parsed: expected {identity}, got {response.get('parsed')!r}")
    return errors


def run_adapter(command, name, requests):
    source = OUTPUT / f"{name}.input.json"
    target = OUTPUT / f"{name}.output.json"
    source.write_text(json.dumps(requests), encoding="utf-8")
    # A failed/stale invocation must never reuse output from an earlier run.
    target.unlink(missing_ok=True)
    subprocess.run(command + ["--temporal-text", str(source), str(target)], cwd=ROOT, check=True, timeout=300)
    responses = json.loads(target.read_text(encoding="utf-8"))
    if not isinstance(responses, list) or len(responses) != len(requests):
        raise AssertionError(f"{name}: response count differs from {len(requests)} requests")
    return responses


def report(name, failures):
    failure_path = OUTPUT / f"{name}.failures.json"
    failure_path.unlink(missing_ok=True)
    if failures:
        failure_path.write_text(json.dumps(failures, indent=2), encoding="utf-8")
        raise AssertionError(f"{name}: {len(failures)} mismatches; first: {failures[0]}")


def read_requests(entries):
    """Read requests of (kind, text, identity): the cast reads text, parse strict its constructor form."""
    return [{"text": text, "literal": literal(kind, text)} for kind, text, _ in entries]


def check_reads(command, name, entries, literals=True):
    responses = run_adapter(command, name, read_requests(entries))
    failures = [{"index": index, "text": text, "errors": errors} for index, ((_, text, identity), response) in enumerate(zip(entries, responses, strict=True))
                if (errors := read_mismatches(identity, response, literals))]
    report(name, failures)


def controls(command, name, samples, literals=True):
    # Wrong count, wrong kind, a lost Duration part, a changed text and an accepted invalid text must all be rejected
    # by the same comparators as the real exchange.
    date = next(sample for sample in samples if sample[1] == "Date:0")
    entries = [("Date", "1970-01-02", "Date:0"), ("Date", "1970-01-01", "DateTime:0"), ("Duration", "P1Y", "Duration:1:0:0"),
               ("Duration", "P2W", "Duration:0:2:0"), ("Time", "10:00", "Time:36000001"), ("Date", "2026-02-29", "Date:20512")]
    responses = run_adapter(command, name + "-controls", read_requests(entries))
    for (kind, text, identity), response in zip(entries, responses, strict=True):
        if not read_mismatches(identity, response, literals):
            raise AssertionError(f"{name}: negative control was accepted: {kind} {text} as {identity}")
    response = run_adapter(command, name + "-write-controls", [{"value": date[0], "text": "", "literal": "nothing"}])[0]
    for wrong in ((date[0], "Date:1", date[2], []), (date[0], date[1], "1970-1-1", []), ({"type": "Time"}, date[1], date[2], [])):
        if not write_mismatches(wrong, response):
            raise AssertionError(f"{name}: negative write control was accepted: {wrong}")
    return len(entries) + 3


def self_test():
    """Qualifies the oracle on fixed points of the specification and the comparators without adapters."""
    fixed = [(("Date", 0), "1970-01-01"), (("Date", MIN_DAY), "0001-01-01"), (("Date", MAX_DAY), "9999-12-31"), (("Time", 9 * 3_600_000), "09:00"),
             (("Time", 9 * 3_600_000 + 15_000), "09:00:15"), (("Time", 9 * 3_600_000 + 15_250), "09:00:15.250"),
             (("DateTime", -1), "1969-12-31T23:59:59.999"), (("Instant", 0), "1970-01-01T00:00Z"), (("YearWeek", 0), "1970-W01"),
             (("YearWeek", -1), "1969-W52"), (("YearMonth", -1), "1969-12"), (("Duration", 0, 0, 0), "PT0S"), (("Duration", 14, 0, 0), "P1Y2M"),
             (("Duration", 0, 14, 0), "P14D"), (("Duration", 0, 0, 129_600_000), "PT36H"), (("Duration", 0, 0, 1_500), "PT1.5S"),
             (("Duration", -1, -2, -3), "-P1M2DT0.003S")]
    for (kind, *counts), text in fixed:
        sample = value(kind, *counts)
        if sample[2] != text:
            raise AssertionError(f"oracle writes {sample[2]!r} for {kind} {counts}, expected {text!r}")
        good = {"source": sample[1], "iso": text, "formatted": literal(kind, text)}
        if write_mismatches(sample, good):
            raise AssertionError(f"write comparator rejects a correct response for {kind} {counts}")
        for key, wrong in (("source", "nothing"), ("iso", text + "0"), ("formatted", text)):
            if not write_mismatches(sample, dict(good, **{key: wrong})):
                raise AssertionError(f"write comparator accepts a wrong {key} for {kind} {counts}")
        read = {"reads": expected_reads(sample[1]), "parsed": sample[1]}
        if read_mismatches(sample[1], read):
            raise AssertionError(f"read comparator rejects a correct response for {kind} {counts}")
        other = "Duration" if kind != "Duration" else "Date"
        for wrong in (dict(read, parsed="nothing"), dict(read, reads=dict(read["reads"], **{kind: "nothing"})), dict(read, reads=dict(read["reads"], **{other: sample[1]}))):
            if not read_mismatches(sample[1], wrong):
                raise AssertionError(f"read comparator accepts a wrong reading for {kind} {counts}")
    print(f"self-test: {len(fixed)} oracle fixed points and their comparator controls passed")
    return 0


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--skip-build", action="store_true", help="Use adapters already built by test-swift.sh")
    parser.add_argument("--self-test", action="store_true", help="Qualify the oracle and comparators without adapters")
    parser.add_argument("--typescript", action="store_true", help="Also exchange with the TypeScript client runtime")
    args = parser.parse_args()
    if args.self_test:
        return self_test()
    OUTPUT.mkdir(parents=True, exist_ok=True)
    summary = OUTPUT / "summary.json"
    summary.unlink(missing_ok=True)
    if not args.skip_build:
        subprocess.run(["dotnet", "build", str(PROJECT), "--configuration", "Release"], cwd=ROOT, check=True)
        subprocess.run(["swift", "build", "--package-path", str(PACKAGE), "--scratch-path", str(SCRATCH),
                        "--disable-build-manifest-caching", "--configuration", "release"], cwd=ROOT, check=True)
    adapters = {
        "csharp": ["dotnet", str(ROOT / "artifacts/csharp/runtime-fixture-exporter/bin/Release/net10.0/GameEventScript.RuntimeFixtureExporter.dll")],
        "swift": [str(SCRATCH / "release/ges-conformance-probe")],
    }
    if args.typescript:
        if not args.skip_build:
            subprocess.run(["sh", str(ROOT / "scripts/test-typescript.sh")], cwd=ROOT, check=True)
        adapters["typescript"] = ["node", str(ROOT / "artifacts/typescript/conformance-adapter/src/main.js")]
    # Parties without literal parsing answer no `parsed`.
    literals = {name: name != "typescript" for name in adapters}
    samples = rows()
    alternatives = [(parts["type"], form, identity) for parts, identity, _, forms in samples for form in forms]
    invalid = [(kind, text, "nothing") for text in INVALID for kind in ("Date",)]
    written = {}
    control_count = 0
    for name, command in adapters.items():
        control_count = controls(command, name, samples, literals[name])
        responses = run_adapter(command, name + "-write", [{"value": parts, "text": "", "literal": "nothing"} for parts, *_ in samples])
        report(name + "-write", [{"index": index, "input": sample[0], "errors": errors}
                                 for index, (sample, response) in enumerate(zip(samples, responses, strict=True)) if (errors := write_mismatches(sample, response))])
        written[name] = responses
        check_reads(command, name + "-forms", alternatives, literals[name])
        check_reads(command, name + "-invalid", invalid, literals[name])
    directions = [(writer, reader) for writer in adapters for reader in adapters if writer != reader]
    for writer, reader in directions:
        entries = [(parts["type"], response["iso"], identity) for (parts, identity, _, _), response in zip(samples, written[writer], strict=True)]
        name = writer + "-to-" + reader
        check_reads(adapters[reader], name, entries, literals[reader])
        print(f"{name}: {len(entries)}/{len(entries)} exact date and time text roundtrips passed", flush=True)
    summary.write_text(json.dumps({"status": "passed", "seed": f"{SEED:016x}", "valuesPerDirection": len(samples), "directions": len(directions),
                                   "alternativeForms": len(alternatives), "invalidTexts": len(invalid),
                                   "negativeControlsPerAdapter": control_count}, indent=2) + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
