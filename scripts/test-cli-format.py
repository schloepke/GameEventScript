#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Checks `ges format`, `document format` and `schema format` of the CLIs against shared expectations (specs/Layout.md).

Each case is a folder of files, a command and what it must print, return and leave behind, so both CLIs say and do the same.
The layout itself belongs to the corpus (`conformance/suites/formatting`) and to `test-format-roundtrip.py`.

Usage: test-cli-format.py [--swift <ges>] [--csharp <dotnet-ges.dll>] [--self-test]
"""
import argparse
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "scripts"))
from verification_workspace import verification_workspace  # noqa: E402

LOOSE = "on A {\nemit B( )\n}"
SCRIPT = "on A {\n    emit B()\n}\n"
BROKEN = "on A {\n  emit B( }\n"
BROKEN_ERROR = "(2,11): error parse.syntax: (text of the parser)\n"
SCHEMA = "schema :S as {\n  a: :Number\n}\n"
LOOSE_SCHEMA = "schema :S as {\n      a : :Number\n}\n"
DOCUMENT = "a: 1\nb: [1, 2]\n"
LOOSE_DOCUMENT = "a:1\nb: [ 1,2 ]\n"
CONFIG = "root = true\n"

# What one indented line looks like for the settings of `[*]` in an `.editorconfig`.
SETTINGS = [
    ("", "    "),
    ("indent_size = 3", "   "),
    ("INDENT_SIZE=3", "   "),
    ("indent_size = 3 ; no comment", "    "),
    ("indent_style = tab", "\t"),
    ("indent_style = TAB", "\t"),
    ("indent_style = tabs\nindent_size = 1", " "),
    ("indent_size = tab\ntab_width = 6", " " * 6),
    ("indent_size = tab", "    "),
    ("tab_width = 6", "    "),
    ("indent_style = tab\nindent_size = 8\ntab_width = 4", "\t\t"),
    ("indent_style = tab\nindent_size = 6\ntab_width = 4", "\t  "),
    ("indent_size = 0", "    "),
    ("indent_size = -1", "    "),
    ("indent_size = 101", "    "),
    ("indent_size = many", "    "),
    ("indent_size = 2\nindent_size = unset", "    "),
    ("# indent_size = 2\n; indent_size = 2\n= 2\nindent_size", "    "),
    ("charset = utf-8\ntrim_trailing_whitespace = false\nges_indent = 2", "    "),
    ("indent_size = 2\n[*.gess]\nindent_size = 3", "  "),
    ("indent_size = 2\n[*.ges]\nindent_size = 3", "   "),
    ("indent_size = 2\r\n[*.ges]\r\nindent_size = 3\r", "   "),
]

# A pattern, a path and whether the section applies.
PATTERNS = [
    ("*", "a.ges", True), ("*", "x/y/a.ges", True), ("*.ges", "a.ges", True), ("*.ges", "x/a.ges", True), ("*.gess", "a.ges", False), ("a.ges", "x/a.ges", True), ("b.ges", "a.ges", False),
    ("/a.ges", "a.ges", True), ("/a.ges", "x/a.ges", False), ("x/a.ges", "x/a.ges", True), ("x/a.ges", "y/x/a.ges", False), ("/x/*.ges", "x/a.ges", True), ("x/*", "x/a.ges", True),
    ("x/*", "x/y/a.ges", False), ("x/**", "x/y/a.ges", True), ("x/**.ges", "x/y/a.ges", True), ("**/a.ges", "x/y/a.ges", True), ("x/**/a.ges", "x/y/z/a.ges", True), ("x**a.ges", "x/y/a.ges", True),
    ("?.ges", "a.ges", True), ("?.ges", "ab.ges", False), ("?.ges", "é.ges", True), ("x?a.ges", "x/a.ges", False), ("?.ges", "😀.ges", True),
    ("[abc].ges", "b.ges", True), ("[abc].ges", "d.ges", False), ("[!abc].ges", "d.ges", True), ("[!abc].ges", "a.ges", False), ("[a-c].ges", "b.ges", True), ("[a-c].ges", "d.ges", False), ("[a-].ges", "-.ges", True),
    ("[abc.ges", "[abc.ges", True), ("[]a].ges", "].ges", True),
    ("*.{ges,gess}", "a.ges", True), ("*.{gess,gesd}", "a.ges", False), ("{a,b}.ges", "b.ges", True), ("{a,b}/*.ges", "b/a.ges", True), ("{a,x/b}.ges", "x/b.ges", True), ("{a,{b,c}}.ges", "c.ges", True),
    ("a{,b}.ges", "a.ges", True), ("a{,b}.ges", "ab.ges", True), ("{a}.ges", "{a}.ges", True), ("{a}.ges", "a.ges", False), ("{}.ges", "{}.ges", True), ("{a,b.ges", "{a,b.ges", True),
    ("{1..12}.ges", "12.ges", True), ("{1..12}.ges", "13.ges", False), ("{1..12}.ges", "1a.ges", False), ("{-3..3}.ges", "-2.ges", True), ("{5..1}.ges", "3.ges", True), ("a{1..3}b.ges", "a2b.ges", True),
    ("\\*.ges", "*.ges", True), ("\\*.ges", "a.ges", False), ("\\{a,b\\}.ges", "{a,b}.ges", True), ("{*.ges,x}", "x/a.ges", True), ("a b.ges", "a b.ges", True), ("A.ges", "a.ges", False),
]


class Case:
    def __init__(self, name, files, arguments, code=0, out="", err="", after=None, links=None, modes=None, unix=False):
        self.name, self.files, self.arguments, self.code, self.out, self.err = name, files, arguments, code, out, err
        # The files that the command changed or wrote.
        self.after = after or {}
        self.links = links or {}
        self.modes = modes or {}
        self.unix = unix


def cases():
    usage = " Run 'ges format --help' for usage.\n"
    yield Case("a file", {"a.ges": LOOSE}, ["a.ges"], out="Formatted a.ges.\n1 file, 1 changed.\n", after={"a.ges": SCRIPT})
    yield Case("all kinds", {"a.ges": LOOSE, "b.gess": LOOSE_SCHEMA, "C.GESD": LOOSE_DOCUMENT}, ["a.ges", "b.gess", "C.GESD"], out="Formatted a.ges.\nFormatted b.gess.\nFormatted C.GESD.\n3 files, 3 changed.\n",
               after={"a.ges": SCRIPT, "b.gess": SCHEMA, "C.GESD": DOCUMENT})
    yield Case("nothing to do", {"a.ges": SCRIPT}, ["a.ges"], out="1 file, 0 changed.\n")
    yield Case("quiet", {"a.ges": LOOSE}, ["-q", "a.ges"], after={"a.ges": SCRIPT})
    yield Case("a folder", {"z.ges": LOOSE, "B.ges": LOOSE, "a/c.gesd": LOOSE_DOCUMENT, "a/b/d.gess": SCHEMA, ".hidden/e.ges": LOOSE, ".f.ges": LOOSE, "g.txt": LOOSE, "h.gesa": "x"}, ["."],
               out="Formatted ./B.ges.\nFormatted ./z.ges.\nFormatted ./a/c.gesd.\n4 files, 3 changed.\n", after={"z.ges": SCRIPT, "B.ges": SCRIPT, "a/c.gesd": DOCUMENT})
    yield Case("a folder with a slash", {"a/b.ges": LOOSE}, ["a/", "a/b.ges"], out="Formatted a/b.ges.\n1 file, 1 changed.\n", after={"a/b.ges": SCRIPT})
    yield Case("an empty folder", {"a/x.txt": ""}, ["a"], out="0 files, 0 changed.\n")
    yield Case("check", {"a.ges": LOOSE, "b.ges": SCRIPT, "c.gesd": LOOSE_DOCUMENT}, ["--check", "."], 1, "Not formatted: ./a.ges\nNot formatted: ./c.gesd\n3 files, 2 not formatted.\n")
    yield Case("a quiet check", {"a.ges": LOOSE, "b.ges": SCRIPT}, ["--check", "--quiet", "."], 1, "Not formatted: ./a.ges\n")
    yield Case("a check without a finding", {"b.ges": SCRIPT}, ["--check", "b.ges"], out="1 file, 0 not formatted.\n")
    yield Case("errors", {"a.ges": BROKEN, "b.ges": LOOSE, "c.gess": "schema :S as { a }\n", "d.gesd": "a: [1\n"}, ["."], 1, "Formatted ./b.ges.\n4 files, 1 changed, 3 with errors.\n",
               "./a.ges" + BROKEN_ERROR + "./c.gess(1,18): error schema.syntax: Expected ':'.\n./d.gesd(1,4): error document.unclosedBracket: This bracket is never closed.\n", after={"b.ges": SCRIPT})
    yield Case("a check with errors", {"a.ges": BROKEN}, ["a.ges", "--check"], 1, "1 file, 0 not formatted, 1 with errors.\n", "a.ges" + BROKEN_ERROR)
    yield Case("no UTF-8", {"a.ges": b"on A {\xff}\n", "b.ges": LOOSE}, ["a.ges", "b.ges"], 1, "Formatted b.ges.\n2 files, 1 changed, 1 with errors.\n", "a.ges: error cli.invalidEncoding: Expected valid UTF-8.\n", after={"b.ges": SCRIPT})
    yield Case("a byte order mark and line ends", {"a.ges": "\ufeff" + LOOSE.replace("\n", "\r\n")}, ["a.ges"], out="Formatted a.ges.\n1 file, 1 changed.\n", after={"a.ges": "\ufeff" + SCRIPT})
    yield Case("the line ends of Windows", {".editorconfig": CONFIG + "[*]\nend_of_line = crlf\n", "a.ges": SCRIPT}, ["a.ges"], out="Formatted a.ges.\n1 file, 1 changed.\n", after={"a.ges": SCRIPT.replace("\n", "\r\n")})
    yield Case("no final line break", {".editorconfig": CONFIG + "[*]\ninsert_final_newline = false\nend_of_line = cr\n", "a.ges": SCRIPT}, ["a.ges"], out="Formatted a.ges.\n1 file, 1 changed.\n",
               after={"a.ges": SCRIPT[:-1].replace("\n", "\r")})
    yield Case("options before the files", {".editorconfig": CONFIG + "[*]\nindent_size = 7\nmax_line_length = 10\nend_of_line = cr\ninsert_final_newline = false\n", "a.ges": "on A { emit B(c: 1, d: 2) }"},
               ["a.ges", "--indent-size", "1", "--max-line-length", "off", "--end-of-line", "lf", "--insert-final-newline", "true"], out="Formatted a.ges.\n1 file, 1 changed.\n", after={"a.ges": "on A { emit B(c: 1, d: 2) }\n"})
    yield Case("tabs", {"a.ges": SCRIPT, "b.gess": SCHEMA}, [".", "--indent-style", "tab"], out="Formatted ./a.ges.\nFormatted ./b.gess.\n2 files, 2 changed.\n", after={"a.ges": SCRIPT.replace("    ", "\t"), "b.gess": SCHEMA.replace("  ", "\t")})
    yield Case("a tab width", {"a.ges": SCRIPT}, ["a.ges", "--indent-style", "tab", "--indent-size", "4", "--tab-width", "2"], out="Formatted a.ges.\n1 file, 1 changed.\n", after={"a.ges": SCRIPT.replace("    ", "\t\t")})
    yield Case("a maximum", {"a.gesd": "list: [one: 1, two: 2, three: 3]\n"}, ["a.gesd", "--max-line-length", "20"], out="Formatted a.gesd.\n1 file, 1 changed.\n", after={"a.gesd": "list: [\n  one: 1,\n  two: 2,\n  three: 3\n]\n"})
    yield Case("the nearest file decides", {".editorconfig": CONFIG + "[*]\nindent_size = 1\ninsert_final_newline = false\n", "x/.editorconfig": "[*.ges]\nindent_size = 2\n", "x/y/a.ges": SCRIPT}, ["x"],
               out="Formatted x/y/a.ges.\n1 file, 1 changed.\n", after={"x/y/a.ges": SCRIPT[:-1].replace("    ", "  ")})
    yield Case("a root ends the search", {".editorconfig": CONFIG + "[*]\nindent_size = 1\n", "x/.editorconfig": "Root = TRUE\n", "x/a.ges": SCRIPT}, ["x"], out="1 file, 0 changed.\n")
    yield Case("a root behind a section counts as nothing", {".editorconfig": CONFIG + "[*]\nindent_size = 1\n", "x/.editorconfig": "[*.gess]\nroot = true\n", "x/a.ges": SCRIPT}, ["x"], out="Formatted x/a.ges.\n1 file, 1 changed.\n",
               after={"x/a.ges": SCRIPT.replace("    ", " ")})
    yield Case("names behind --", {"-a.ges": LOOSE}, ["--", "-a.ges"], out="Formatted -a.ges.\n1 file, 1 changed.\n", after={"-a.ges": SCRIPT})
    for name, arguments, message in (
            ("no file", ["--check"], "Specify a file or directory."), ("an unknown option", ["a.ges", "--indent"], "Unknown format option '--indent'."), ("an option of the file", ["a.ges", "--indent_size", "2"], "Unknown format option '--indent_size'."),
            ("no value", ["a.ges", "--indent-size"], "Specify a value after --indent-size."), ("a wrong value", ["a.ges", "--indent-size", "0"], "'0' is no value of --indent-size."),
            ("a wrong style", ["a.ges", "--indent-style", "both"], "'both' is no value of --indent-style."), ("a value twice", ["a.ges", "--tab-width", "2", "--tab-width", "2"], "--tab-width is given twice."),
            ("another kind of file", ["a.ges", "b.txt"], "'b.txt' is no .ges, .gess or .gesd file."), ("an empty path", [""], "Paths must not be empty.")):
        yield Case(name, {"a.ges": LOOSE, "b.txt": ""}, arguments, 2, err="error cli.usage: " + message + usage)
    yield Case("a missing file", {"a.ges": LOOSE}, ["a.ges", "no.ges"], 1, err="no.ges: error cli.io: There is no such file or directory.\n")
    yield Case("links in a folder", {"x/a.ges": LOOSE, "y/b.ges": LOOSE}, ["x"], out="Formatted x/a.ges.\n1 file, 1 changed.\n", after={"x/a.ges": SCRIPT}, links={"x/b.ges": "../y/b.ges", "x/y": "../y"}, unix=True)
    yield Case("a named link", {"y/b.ges": LOOSE}, ["b.ges"], out="Formatted b.ges.\n1 file, 1 changed.\n", after={"y/b.ges": SCRIPT}, links={"b.ges": "y/b.ges"}, unix=True)
    yield Case("the rights of a file", {"a.ges": LOOSE}, ["a.ges"], out="Formatted a.ges.\n1 file, 1 changed.\n", after={"a.ges": SCRIPT}, modes={"a.ges": 0o754}, unix=True)

    comment = "a:1 // one\n"
    yield Case("document format", {"a.gesd": comment}, ["document", "format", "a.gesd"], out="a: 1 // one\n")
    yield Case("document format into a file", {"a.gesd": comment}, ["document", "format", "a.gesd", "-o", "b.gesd"], out="Formatted a.gesd -> <b.gesd>.\n", after={"b.gesd": "a: 1 // one\n"})
    yield Case("document format with settings", {".editorconfig": CONFIG + "[*.gesd]\nindent_size = 3\n", "a.gesd": "a: [\n1\n]\n"}, ["document", "format", "a.gesd"], out="a: [\n   1\n]\n")
    yield Case("document format of an error", {"a.gesd": "a: [1\n"}, ["document", "format", "a.gesd"], 1, err="a.gesd(1,4): error document.unclosedBracket: This bracket is never closed.\n")
    blocks = {"v.gess": "schema :N as {\n  kind: :Tag(#row) block word\n  children: :List(:N) max 4 depth 2 optional block body\n}\nschema :V as { body: :N }\n", "a.gesd": ":Schema(:V)\nbody: [kind: #row, children: []]\n",
              "b.gesd": ":Schema(:V)\n\nbody: [kind: #row, children: []] // all\n", "c.gesd": ":Schema(:V)\nbody: row  {  }\n", "d.gesd": ":Schema(:V)\nbody: [kind: #no]\n"}
    yield Case("blocks", blocks, ["document", "format", "a.gesd", "--schema", "v.gess", "--blocks"], out=":Schema(:V)\nbody: row {}\n")
    yield Case("blocks that lose a comment", blocks, ["document", "format", "b.gesd", "--schema", "v.gess", "--blocks"], 1, err="b.gesd(3,34): error format.comment: --blocks prints the document anew and would lose this comment.\n")
    yield Case("blocks that stay", blocks, ["document", "format", "c.gesd", "--schema", "v.gess"], out=":Schema(:V)\nbody: row {}\n")
    yield Case("document format against a schema", blocks, ["document", "format", "d.gesd", "--schema", "v.gess"], 1, err="d.gesd(2,14): error document.*")
    yield Case("schema format", {"a.gess": "// S\nschema  :S as { a : :Number } // one\n"}, ["schema", "format", "a.gess"], out="// S\nschema :S as { a: :Number } // one\n")
    yield Case("schema format into a file", {"a.gess": LOOSE_SCHEMA}, ["schema", "format", "a.gess", "-o", "b.gess"], after={"b.gess": SCHEMA})


def put(folder, case):
    for name, content in case.files.items():
        path = folder / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content if isinstance(content, bytes) else content.encode("utf-8"))
    for name, target in case.links.items():
        os.symlink(target, folder / name, target_is_directory=(folder / name).parent.joinpath(target).is_dir())
    for name, mode in case.modes.items():
        (folder / name).chmod(mode)


def contents(folder):
    return {path.relative_to(folder).as_posix(): os.readlink(path) if path.is_symlink() else path.read_bytes() for path in sorted(folder.rglob("*")) if path.is_symlink() or path.is_file()}


def expected_contents(case):
    def data(content):
        return content if isinstance(content, bytes) else content.encode("utf-8")
    return {**{name: data(content) for name, content in case.files.items()}, **case.links, **{name: data(content) for name, content in case.after.items()}}


def execute(command, arguments, folder):
    words = arguments if arguments[:1] in (["document"], ["schema"]) else ["format", *arguments]
    result = subprocess.run([*command, *words], cwd=folder, capture_output=True, timeout=60)
    # The commands name themselves and absolute outputs.
    clean = lambda data: data.decode("utf-8").replace("\r\n", "\n").replace("dotnet ges ", "ges ")  # noqa: E731
    out = clean(result.stdout)
    for root in {str(folder), str(folder.resolve())}:
        out = out.replace(f"-> {root}{os.sep}b.", "-> <b.")
    # Each port has its own texts for the errors of its parser of scripts.
    err = re.sub(r"(?<=: error parse\.syntax: ).*", "(text of the parser)", clean(result.stderr))
    return result.returncode, out.replace("-> <b.gesd.", "-> <b.gesd>."), err


def differences(case, result, files, modes):
    code, out, err = result
    found = []
    if code != case.code:
        found.append(f"exit code {code}, expected {case.code}")
    if out != case.out:
        found.append(f"output {out!r}, expected {case.out!r}")
    if not (err.startswith(case.err[:-1]) if case.err.endswith("*") else err == case.err):
        found.append(f"errors {err!r}, expected {case.err!r}")
    wanted = expected_contents(case)
    for name in sorted(files.keys() | wanted.keys()):
        if files.get(name) != wanted.get(name):
            found.append(f"{name} is {files.get(name)!r}, expected {wanted.get(name)!r}")
    found += [f"{name} has the mode {modes[name]:o}, expected {mode:o}" for name, mode in case.modes.items() if modes[name] != mode]
    return found


def run_cases(name, command, workspace):
    failures = []
    count = 0
    for case in cases():
        if case.unix and os.name == "nt":
            continue
        folder = workspace / f"{name}-{count}"
        folder.mkdir()
        put(folder, case if ".editorconfig" in case.files else Case(case.name, {**case.files, ".editorconfig": CONFIG}, [], links=case.links, modes=case.modes))
        result = execute(command, case.arguments, folder)
        files = contents(folder)
        if ".editorconfig" not in case.files:
            del files[".editorconfig"]
        modes = {path: stat.S_IMODE((folder / path).stat().st_mode) for path in case.modes}
        failures += [f"{name}: {case.name}: {difference}" for difference in differences(case, result, files, modes)]
        shutil.rmtree(folder)
        count += 1
    return count, failures


def run_settings(name, command, workspace):
    """Every setting and pattern in a folder of its own, formatted with one command."""
    folder = workspace / f"{name}-settings"
    wanted = {}
    for index, (settings, indent) in enumerate(SETTINGS):
        place = folder / f"s{index}"
        place.mkdir(parents=True)
        (place / ".editorconfig").write_bytes(f"{CONFIG}[*]\n{settings}\n".encode())
        wanted[place / "a.ges"] = (f"the settings {settings!r}", indent)
    for index, (pattern, path, matches) in enumerate(PATTERNS):
        if os.name == "nt" and "*" in path:
            continue
        place = folder / f"p{index}"
        place.mkdir(parents=True)
        (place / ".editorconfig").write_bytes(f"\ufeff{CONFIG}[{pattern}]\nindent_size = 1\n".encode())
        wanted[place / path] = (f"[{pattern}] and {path}", " " if matches else "    ")
    for path in wanted:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(LOOSE, encoding="utf-8", newline="")
    code, _, err = execute(command, [str(folder)], workspace)
    failures = [f"{name}: {code} {err}"] if code else []
    for path, (what, indent) in wanted.items():
        text = path.read_text(encoding="utf-8")
        if text != f"on A {{\n{indent}emit B()\n}}\n":
            failures.append(f"{name}: {what} gives {text!r}, expected the indentation {indent!r}")
    shutil.rmtree(folder)
    return len(wanted), failures


def self_test():
    case = Case("x", {"a.ges": LOOSE, "b": "b"}, ["a.ges"], 1, "out\n", "err*", {"a.ges": SCRIPT}, modes={"a.ges": 0o644})
    good = ((1, "out\n", "error"), {"a.ges": SCRIPT.encode(), "b": b"b"}, {"a.ges": 0o644})
    assert differences(case, *good) == []
    for result, files, modes in (((0, "out\n", "err"), good[1], good[2]), ((1, "", "err"), good[1], good[2]), ((1, "out\n", "er"), good[1], good[2]), (good[0], {**good[1], "a.ges": LOOSE.encode()}, good[2]),
                                 (good[0], {"a.ges": SCRIPT.encode()}, good[2]), (good[0], {**good[1], "a.ges.tmp": b""}, good[2]), (good[0], good[1], {"a.ges": 0o600})):
        assert len(differences(case, result, files, modes)) == 1, (result, files, modes)
    exact = Case("y", {}, [], 0, "", "err")
    assert len(differences(exact, (0, "", "error"), {}, {})) == 1
    names = [case.name for case in cases()]
    assert len(names) == len(set(names)) > 40
    print("CLI format comparison: controls passed.")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--swift")
    parser.add_argument("--csharp")
    parser.add_argument("--self-test", action="store_true")
    options = parser.parse_args()
    if options.self_test:
        self_test()
    commands = {}
    if options.csharp:
        commands["C#"] = ["dotnet", str(Path(options.csharp).resolve())]
    if options.swift:
        commands["Swift"] = [str(Path(options.swift).resolve())]
    if not commands:
        if options.self_test:
            return 0
        parser.error("Give --swift, --csharp or --self-test.")
    failures = []
    with verification_workspace(ROOT / "artifacts/cli/format-tests", "format-") as workspace:
        for name, command in commands.items():
            count, found = run_cases(name.replace("#", ""), command, workspace)
            settings, wrong = run_settings(name.replace("#", ""), command, workspace)
            failures += found + wrong
            print(f"{name}: {count} commands, {settings} settings and patterns, {len(found) + len(wrong)} differences.")
        if failures:
            print("\n".join(failures[:60]), file=sys.stderr)
            raise SystemExit(1)
    return 0


if __name__ == "__main__":
    sys.exit(main())
