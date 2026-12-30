#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Controls for the C#/Swift compiler output comparison."""

import importlib.util
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest

sys.dont_write_bytecode = True

spec = importlib.util.spec_from_file_location("compare", Path(__file__).with_name("compare-compiler-output.py"))
compare = importlib.util.module_from_spec(spec)
spec.loader.exec_module(compare)


def program(*sections):
    body = b"".join(struct.pack("<HHHHI", kind, 0, 1, 0, len(payload)) + payload for kind, payload in sections)
    return b"GESB" + struct.pack("<HHII", 1, 0, 16, 16 + len(body)) + body


class CompilerOutputTests(unittest.TestCase):
    def test_build_metadata_and_file_size_do_not_count(self):
        left = program((0x10, b"code"), (0x30, b"steph.ges.compiler.csharp"))
        right = program((0x10, b"code"), (0x30, b"steph.ges.compiler.swift"))
        self.assertNotEqual(left, right)
        self.assertEqual([], compare.differing_sections(left, right))

    def test_every_other_section_is_compared_byte_for_byte(self):
        left = program((0x02, b"a"), (0x10, b"code"), (0x21, b"map"))
        right = program((0x02, b"b"), (0x10, b"code"))
        self.assertEqual(["sourceMap", "strings"], compare.differing_sections(left, right))

    def test_section_order_is_compared(self):
        left = program((0x02, b"a"), (0x10, b"code"))
        right = program((0x10, b"code"), (0x02, b"a"))
        self.assertEqual(["sectionOrder"], compare.differing_sections(left, right))
        repeated = program((0x02, b"a"), (0x10, b"code"), (0x10, b"code"))
        self.assertEqual(["sectionOrder"], compare.differing_sections(left, repeated))

    def test_process_failures_never_agree_as_rejections(self):
        rejection = [("a.ges", "1", "3", "parse.syntax")]
        self.assertEqual(("rejected", rejection), compare.outcome(1, None, rejection))
        self.assertEqual("failed", compare.outcome(70, None, [])[0])
        self.assertEqual("failed", compare.outcome(1, None, [])[0])
        self.assertEqual("failed", compare.outcome(1, None, [("", None, None, "cli.io")])[0])
        self.assertEqual("failed", compare.outcome(0, None, [])[0])
        self.assertEqual("both-failed", compare.run_verdict("failed", "exit 70", "failed", "exit 70"))
        self.assertEqual("swift-failed", compare.run_verdict("rejected", rejection, "failed", "timeout"))
        self.assertEqual("both-rejected", compare.run_verdict("rejected", rejection, "rejected", list(rejection)))
        self.assertEqual("csharp-only", compare.run_verdict("compiled", (b"x", []), "rejected", rejection))

    def test_warnings_compare_position_code_and_text(self):
        csharp = "/w/a.ges(4,3): warning validate.unreachableHandler: No message reaches the handler Hit(a). (line 4, col 3)\na.ges(5,1): error parse.syntax: x\n"
        swift = "a.ges(4,3): warning validate.unreachableHandler: No message reaches the handler Hit(a). [program=main]\r\n"
        found = [("a.ges", "4", "3", "validate.unreachableHandler", "No message reaches the handler Hit(a).")]
        self.assertEqual(found, compare.warnings(csharp))
        self.assertEqual(found, compare.warnings(swift))
        self.assertEqual([("a.ges", "5", "1", "parse.syntax")], compare.diagnostics(csharp))
        code = program((0x10, b"code"))
        self.assertEqual("identical", compare.run_verdict("compiled", (code, found), "compiled", (code, list(found))))
        for other in ([], [(*found[0][:4], "No message reaches the handler Hit(b).")], [("a.ges", "4", "2", *found[0][3:])], found * 2):
            self.assertEqual("warnings", compare.run_verdict("compiled", (code, found), "compiled", (code, other)))
        self.assertEqual("different:code", compare.run_verdict("compiled", (code, found), "compiled", (program((0x10, b"edoc")), [])))
        result = {"case": "suite/case", "program": "main", "debug": True, "verdict": "warnings", "warnings": 1}
        self.assertEqual(([compare.baseline_line(result)], []), compare.ratchet([result], set()))
        self.assertEqual("1 warnings in 1 compiled programs", compare.warned([result, dict(result, warnings=0)]))

    def test_ratchet_reports_new_and_resolved_differences(self):
        result = {"case": "suite/case", "program": "main", "debug": True, "verdict": "different:code"}
        line = compare.baseline_line(result)
        self.assertEqual(([], []), compare.ratchet([result], {line}))
        self.assertEqual(([line], []), compare.ratchet([result], set()))
        self.assertEqual(([], [line]), compare.ratchet([dict(result, verdict="identical")], {line}))
        worse = dict(result, verdict="different:code,strings")
        self.assertEqual(([compare.baseline_line(worse)], [line]), compare.ratchet([worse], {line}))

    def test_regressions_separate_improvements_from_new_differences(self):
        old = "suite/case\tmain\tdebug\tdifferent:code,sourceMap"
        improved = "suite/case\tmain\tdebug\tdifferent:sourceMap"
        worse = "suite/case\tmain\tdebug\tdifferent:code,sourceMap,strings"
        fresh = "suite/other\tmain\tdebug\tdifferent:code"
        self.assertEqual([worse, fresh], compare.regressions([improved, worse, fresh], [old]))

    def test_diagnostics_compare_position_and_code_but_not_message(self):
        csharp = "/w/a.ges(4,3): error parse.syntax: Unexpected token 'let' (line 4, col 3)\n/w/a.ges: error validate.duplicateType: Type 'T'\n"
        swift = "a.ges(4,3): error parse.syntax: Unexpected token 'let'. [program=m]\na.ges: error validate.duplicateType: other text\n"
        self.assertEqual([("a.ges", "4", "3", "parse.syntax"), ("a.ges", None, None, "validate.duplicateType")], compare.diagnostics(csharp))
        self.assertEqual(compare.diagnostics(csharp), compare.diagnostics(swift))
        self.assertNotEqual(compare.diagnostics(csharp), compare.diagnostics("a.ges(4,3): error parse.syntax: x\n"))

    def test_rejections_must_agree_in_codes_and_positions(self):
        first = [("a.ges", "4", "3", "parse.syntax"), ("a.ges", "6", "1", "parse.syntax")]
        self.assertEqual("both-rejected", compare.rejection_verdict(first, list(first)))
        self.assertEqual("positions", compare.rejection_verdict(first, [first[0], ("a.ges", "6", "2", "parse.syntax")]))
        self.assertEqual("diagnostics", compare.rejection_verdict(first, first[:1]))
        self.assertEqual("diagnostics", compare.rejection_verdict(first, [first[0], ("a.ges", "6", "1", "validate.duplicateType")]))
        result = {"case": "suite/case", "program": "main", "debug": True, "verdict": "positions"}
        self.assertEqual(([compare.baseline_line(result)], []), compare.ratchet([result], set()))

    def test_limit_programs_need_the_expected_outcome_in_both_ports(self):
        found = [("limit.ges", "7", "1", "compile.numericLimitExceeded")]
        rejected = {"verdict": "both-rejected", "workspace": "w", "rejection": found}
        compiled = {"verdict": "identical", "workspace": "w", "rejection": []}
        self.assertIsNone(compare.limit_failure((7, 1), rejected))
        self.assertIsNone(compare.limit_failure(None, compiled))
        self.assertIn("got a Program", compare.limit_failure((7, 1), compiled))
        self.assertIn("expected a Program", compare.limit_failure(None, rejected))
        self.assertIsNotNone(compare.limit_failure((3, 1), rejected))
        self.assertIsNotNone(compare.limit_failure((7, 1), dict(rejected, rejection=[(*found[0][:3], "compile.invalidResourceMetadata")])))
        self.assertIn("csharp-failed", compare.limit_failure((7, 1), dict(rejected, verdict="csharp-failed")))
        names = [name for name, _, _ in compare.limit_programs()]
        self.assertEqual(len(names), len(set(names)))

    def test_example_binaries_must_match_a_fresh_compilation(self):
        with tempfile.TemporaryDirectory() as directory:
            folder = Path(directory)
            (folder / "a.gesb").write_bytes(program((0x10, b"code")))
            (folder / "b.gesb").write_bytes(program((0x10, b"old")))
            examples = [(folder / "a.gesb", folder / "a.ges"), (folder / "b.gesb", folder / "b.ges")]
            fresh = program((0x10, b"code"), (0x30, b"metadata"))
            self.assertEqual(["b.gesb: code"], compare.stale_examples(examples, lambda source: (fresh, None), folder))
            self.assertEqual(["a.gesb: compile failed (a.ges(1,1): error parse.syntax: x)", "b.gesb: compile failed (a.ges(1,1): error parse.syntax: x)"],
                             compare.stale_examples(examples, lambda source: (None, "a.ges(1,1): error parse.syntax: x"), folder))

    def test_only_tracked_example_binaries_are_checked(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            subprocess.run(["git", "init", "-q"], cwd=root, check=True)
            (root / "examples/a").mkdir(parents=True)
            for name in ("tracked", "untracked"):
                (root / "examples/a" / f"{name}.ges").write_text("on Main {}\n", encoding="utf-8")
                (root / "examples/a" / f"{name}.gesb").write_bytes(b"GESB")
            subprocess.run(["git", "add", "examples/a/tracked.ges", "examples/a/tracked.gesb"], cwd=root, check=True)
            self.assertEqual([(root / "examples/a/tracked.gesb", root / "examples/a/tracked.ges")], compare.example_programs(root))

    def test_rejection_by_one_compiler_is_a_difference(self):
        result = {"case": "suite/case", "program": "main", "debug": False, "verdict": "swift-only"}
        self.assertEqual(([compare.baseline_line(result)], []), compare.ratchet([result], set()))


if __name__ == "__main__":
    unittest.main()
