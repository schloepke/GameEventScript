#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Controls for the C#/Swift compiler output comparison."""

import importlib.util
import random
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
        rejection = [("a.ges", "1,3", "1,4", "error", "parse.syntax")]
        warning = ("a.ges", "1,3", "1,4", "warning", "validate.undeliverableSend: x")
        self.assertEqual(("rejected", rejection), compare.outcome(1, None, rejection))
        self.assertEqual("failed", compare.outcome(70, None, [])[0])
        self.assertEqual("failed", compare.outcome(1, None, [])[0])
        self.assertEqual("failed", compare.outcome(1, None, [("", None, None, "error", "cli.io")])[0])
        self.assertEqual("failed", compare.outcome(1, None, [(*rejection[0][:4], "compile.invariantViolation")])[0])
        self.assertEqual("failed", compare.outcome(1, None, [warning])[0])
        self.assertEqual(("rejected", [warning, *rejection]), compare.outcome(1, None, [warning, *rejection]))
        self.assertEqual("failed", compare.outcome(0, None, [])[0])
        self.assertEqual("both-failed", compare.run_verdict("failed", "exit 70", "failed", "exit 70"))
        self.assertEqual("swift-failed", compare.run_verdict("rejected", rejection, "failed", "timeout"))
        self.assertEqual("both-rejected", compare.run_verdict("rejected", rejection, "rejected", list(rejection)))
        self.assertEqual("csharp-only", compare.run_verdict("compiled", (b"x", []), "rejected", rejection))

    def test_warnings_compare_range_code_and_text(self):
        csharp = "/w/a.ges(4,3,4,9): warning validate.unreachableHandler: No message reaches the handler Hit(a). (line 4, col 3)\n"
        swift = "a.ges(4,3,4,9): warning validate.unreachableHandler: No message reaches the handler Hit(a). [program=main]\r\n"
        found = [("a.ges", "4,3", "4,9", "warning", "validate.unreachableHandler: No message reaches the handler Hit(a).")]
        self.assertEqual(found, compare.findings(csharp))
        self.assertEqual(found, compare.findings(swift))
        code = program((0x10, b"code"))
        self.assertEqual("identical", compare.run_verdict("compiled", (code, found), "compiled", (code, list(found))))
        for other in ([], [(*found[0][:4], "validate.unreachableHandler: No message reaches the handler Hit(b).")], [("a.ges", "4,3", "4,8", *found[0][3:])], found * 2):
            self.assertEqual("warnings", compare.run_verdict("compiled", (code, found), "compiled", (code, other)))
        self.assertEqual("different:code", compare.run_verdict("compiled", (code, found), "compiled", (program((0x10, b"edoc")), [])))
        result = {"case": "suite/case", "program": "main", "debug": True, "verdict": "warnings", "warnings": 1}
        self.assertEqual(([compare.baseline_line(result)], []), compare.ratchet([result], set()))
        self.assertEqual("1 warnings in 1 compiled programs", compare.warned([result, dict(result, warnings=0)]))

    def test_undeclared_extensions_compare_their_text_too(self):
        text = "validate.undeclaredExtension: No declaration has the extension :a.b(). The closest is :a.c()."
        csharp = f"/w/a.ges(4,3,4,7): error {text} (line 4, col 3)\na.ges(5,1,5,2): error parse.syntax: x\n"
        swift = f"a.ges(4,3,4,7): error {text} [symbol=a.b()]\r\na.ges(5,1,5,2): error parse.syntax: y\n"
        self.assertEqual([("a.ges", "4,3", "4,7", "error", text), ("a.ges", "5,1", "5,2", "error", "parse.syntax")], compare.findings(csharp))
        self.assertEqual(compare.findings(csharp), compare.findings(swift))
        self.assertEqual("diagnostics", compare.rejection_verdict(compare.findings(csharp), compare.findings(swift.replace(":a.c", ":a.d"))))

    def test_the_level_of_messages_is_compared(self):
        # At `error` the findings about messages are errors whose texts name declarations as those of the warnings do.
        text = "validate.undeliverableSend: Nothing takes the message Hit(). The closest is Hit(a)."
        self.assertEqual([("a.ges", "4,3", "4,7", "error", text)], compare.findings(f"a.ges(4,3,4,7): error {text} [symbol=Hit()]\n"))
        case = {"id": "s/c", "kind": "bytecode", "sources": [{"name": "a.ges", "text": "on Go {}"}]}
        cases = [case] + [dict(case, compile={"debugInfo": [], "messages": level}) for level in ("off", "warn", "error")]
        found = compare.programs({"cases": cases + [dict(case, compile={"debugInfo": []})]})
        self.assertEqual({None, "off", "warn", "error"}, {program.get("messages") for program in found.values()})

    def test_extension_mutants_change_one_name_or_label(self):
        source = "import :nav.core\non Go(x) { emit Out(a: :nav.core.near(from: x), b: x is :nav.far, c: ':no.text' ) }\n"
        rng = random.Random(1)
        mutants = {compare.mutate_extension(source, rng) for _ in range(400)} - {source}
        self.assertGreater(len(mutants), 40)
        for mutant in mutants:
            self.assertTrue(mutant.startswith("import :") and mutant.endswith(" ) }\n"), mutant)
        self.assertTrue(any("near(fromx: x)" in mutant for mutant in mutants))

    def test_the_setup_of_a_case_reaches_the_command_line(self):
        def case(name, kind="bytecode", **setup):
            return {"id": name, "kind": kind, "sources": [{"name": "a.ges", "text": "on Go {}"}], **setup}

        def handles(**marks):
            return {"schemas": ["handle @One of :S", "// handle @No\n  handle @Two of :S"], "access": {}, "enumerable": None, **marks}

        cases = [case("plain"), case("handles", handles=handles()), case("same", handles=handles()),
                 case("marked", handles=handles(access={"A": "cached"})), case("enumerable", handles=handles(enumerable=["A"])),
                 case("nothing", schemas=["one"], imports=[], open=[]), case("listed", schemas=["one"], imports=["@A"], open=None),
                 case("alone", schemas=None, imports=["@A"], open=None)]
        found = {program["case"]: program for program in compare.programs({"cases": cases}).values()}
        self.assertEqual(["plain", "handles", "marked", "enumerable", "nothing", "listed", "alone"], list(found))
        schemas = ["--schema", "schemas-1.gess", "--schema", "schemas-2.gess"]
        with tempfile.TemporaryDirectory() as directory:
            folder = Path(directory)
            arguments = {name: compare.import_arguments(program, folder) for name, program in found.items()}
        modules = ["--import", "ges.geometry", "--import", "ges.host"]
        schemas += ["--import", "@One", "--import", "@Two", *modules]
        self.assertEqual({"plain": [*schemas[:2], "--import", "conformance.environment", *modules], "handles": schemas, "marked": schemas,
                          "enumerable": schemas, "alone": ["--import", "@A"],
                          "nothing": [*schemas[:2], "--import", "", "--open", ""], "listed": [*schemas[:2], "--import", "@A"]}, arguments)
        with self.assertRaises(ValueError):
            compare.programs({"cases": [case("both", handles=handles(), schemas=["one"], imports=[], open=None)]})

    def test_what_the_command_line_cannot_express_is_counted(self):
        def reason(verdict, rejects=False, **marks):
            return compare.uncovered({"rejects": rejects, "setup": {"marks": marks}}, {"verdict": verdict})

        self.assertIsNone(compare.uncovered({"rejects": False}, {"verdict": "identical"}))
        self.assertIsNone(compare.uncovered({"rejects": True}, {"verdict": "both-rejected"}))
        self.assertIsNone(reason("identical", access={"A": "writable"}))
        self.assertIsNone(reason("different:code"))
        self.assertEqual("rejection with access marks", reason("identical", True, access={"A": "cached"}))
        self.assertEqual("warnings of enumerable types", reason("identical", enumerable=["A"]))
        self.assertEqual("unexpected rejection", reason("both-rejected"))
        self.assertEqual("rejection without an option", reason("identical", True))
        programs = {"a": {"rejects": False, "setup": compare.case_setup({})}, "b": {"rejects": False, "setup": {"imports": []}}}
        results = [{"verdict": "both-rejected"}, {"verdict": "identical"}]
        self.assertEqual("1 programs with a setup of their own; 1 programs not covered as their case sets them up: unexpected rejection 1", compare.coverage(programs, results))
        self.assertEqual(["unexpected rejection", None], [result["uncovered"] for result in results])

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

    def test_errors_compare_range_and_code_but_not_text(self):
        csharp = "/w/a.ges(4,3,4,6): error parse.syntax: Unexpected token 'let' (line 4, col 3)\n/w/a.ges: error validate.duplicateType: Type 'T'\n"
        swift = "a.ges(4,3,4,6): error parse.syntax: Unexpected token 'let'. [program=m]\na.ges: error validate.duplicateType: other text\n"
        self.assertEqual([("a.ges", "4,3", "4,6", "error", "parse.syntax"), ("a.ges", None, None, "error", "validate.duplicateType")], compare.findings(csharp))
        self.assertEqual(compare.findings(csharp), compare.findings(swift))
        self.assertNotEqual(compare.findings(csharp), compare.findings("a.ges(4,3,4,6): error parse.syntax: x\n"))

    def test_rejections_must_agree_in_severities_codes_and_positions(self):
        first = [("a.ges", "4,3", "4,4", "error", "parse.syntax"), ("a.ges", "6,1", "6,2", "error", "parse.syntax")]
        self.assertEqual("both-rejected", compare.rejection_verdict(first, list(first)))
        self.assertEqual("positions", compare.rejection_verdict(first, [first[0], ("a.ges", "6,1", "6,3", "error", "parse.syntax")]))
        self.assertEqual("diagnostics", compare.rejection_verdict(first, first[:1]))
        self.assertEqual("diagnostics", compare.rejection_verdict(first, [first[0], (*first[1][:4], "validate.duplicateType")]))
        self.assertEqual("diagnostics", compare.rejection_verdict(first, [first[0], (*first[1][:3], "warning", "parse.syntax")]))
        result = {"case": "suite/case", "program": "main", "debug": True, "verdict": "positions"}
        self.assertEqual(([compare.baseline_line(result)], []), compare.ratchet([result], set()))

    def test_limit_programs_need_the_expected_outcome_in_both_ports(self):
        found = [("limit.ges", "7,1", "7,5", "error", "compile.numericLimitExceeded")]
        rejected = {"verdict": "both-rejected", "workspace": "w", "rejection": found}
        compiled = {"verdict": "identical", "workspace": "w", "rejection": []}
        self.assertIsNone(compare.limit_failure("texts-above", (7, 1), rejected))
        self.assertIsNone(compare.limit_failure("texts-above", None, compiled))
        self.assertIn("got a Program", compare.limit_failure("texts-above", (7, 1), compiled))
        self.assertIn("expected a Program", compare.limit_failure("texts-above", None, rejected))
        self.assertIsNotNone(compare.limit_failure("texts-above", (3, 1), rejected))
        self.assertIsNotNone(compare.limit_failure("texts-above", (7, 1), dict(rejected, rejection=[(*found[0][:4], "validate.numericLimitExceeded")])))
        self.assertIsNone(compare.limit_failure("append-bound-above", (7, 1), dict(rejected, rejection=[(*found[0][:4], "validate.numericLimitExceeded")])))
        self.assertIn("csharp-failed", compare.limit_failure("texts-above", (7, 1), dict(rejected, verdict="csharp-failed")))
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
