#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Which verification a change needs: the one map from repository paths to what they affect.

The map serves two consumers:
- `scripts/verify.sh fast` runs only the fast checks the changed files select (`select` below);
- `scripts/ci-swift-scope.py` skips the native Swift CI jobs when no changed file needs them (`requires_swift`).

`RULES` is tried in order and the first rule whose pattern matches a path decides. A rule names the fast checks of
verify.sh it selects (or `EVERYTHING`) and whether the path needs the native Swift CI jobs. The implementation modules
are rules too, generated from `MODULES`: a change of a module selects the checks of the module itself and of every
module of the same port that builds on it. A path no rule matches selects everything and needs Swift CI, as do specs,
the conformance corpus, scripts, workflows and the build files. `scripts/test-verification-scope.py` requires every
tracked file to match an explicit rule, every named check to exist in verify.sh's fast plan (and every fast check to be
reachable) and the declared module dependencies to contain those of Package.swift and the C# project references.

Usage: verification_scope.py select [--changed-since REV | --all]
  Prints the selection for the fast tier as tab-separated lines: `mode<TAB>all|selected`, `check<TAB>name` per selected
  check and `note<TAB>text` lines describing what drove it. The changed files are, by default, those that differ between
  the merge base of HEAD with its upstream branch (without one, origin/main) and the working tree, plus untracked
  files; `--changed-since REV` compares with REV instead; the environment variable GES_VERIFY_CHANGED_FILES (one path
  per line) replaces both.
"""

from dataclasses import dataclass
import os
from pathlib import Path
import re
import subprocess
import sys

ROOT = Path(__file__).resolve().parent.parent
EVERYTHING = "everything"

# The fast checks of scripts/verify.sh by name.
LICENSE = ("license headers (self-test)", "license headers")
PORT_NAMES = ("port names (controls)", "port names")
RUNTIME_CODES = ("runtime codes (self-test)", "runtime codes")
SWIFT_DEPENDENCIES = ("Swift target dependencies",)
SWIFT_BYTECODE = ("Swift bytecode registry",)
PARSER_TOKENS = ("Swift parser tokens", "Swift parser tokens (controls)")
PORTABLE_IMPORTS = ("Swift portable imports", "Swift portable imports (controls)")
TERMINAL_WIDTHS = ("terminal widths",)
# The C# tests also read the repository's Markdown (license headers, documentation links and consistency).
CSHARP = ("C# build (Release)", "C# tests (Release, non-performance and allocation)")
# Debug assertions of the Runtime, which tests of the Compiler project drive.
CSHARP_DEBUG = ("C# tests that check in Debug",)
LANGUAGE_SERVER = ("C# language server (quick)",)
EDITING = ("C# help for editors (names and broken texts)", "C# formatter (texts and mangled texts)")
CSHARP_CORPUS = ("C# corpus and allocation gate",)
SWIFT_CORPUS = ("Swift corpus (Debug adapter)",)
TYPESCRIPT = ("TypeScript (test-typescript.sh)",)
SWIFT_DEBUG_PACKAGES = ("Syntax", "Editing", "SwiftBridge", "Generator", "Network", "NetworkSockets", "Tool")


def swift_debug(package):
    return (f"Swift Debug {package}",)


# Every file may need a license header, so these run for every change.
ALWAYS = LICENSE


@dataclass(frozen=True)
class Module:
    port: str
    name: str
    prefix: str
    dependencies: tuple  # modules of the same port it builds on (production references, not test projects)
    checks: tuple  # the checks that verify the module itself


def _csharp(name, prefix, dependencies, checks=()):
    return Module("csharp", name, f"implementation/csharp/{prefix}/", dependencies, CSHARP + PORT_NAMES + checks)


def _swift(name, dependencies, checks=()):
    return Module("swift", name, f"implementation/swift/GameEventScript{name}/", dependencies,
                  PORT_NAMES + SWIFT_DEPENDENCIES + checks)


# The C# tests are one solution-wide check that every C# module selects, so test-only project references need no
# dependency here. The corpus runs through the Conformance adapter, the TypeScript port replays what the fixture
# exporter writes (network recordings, schema layouts).
MODULES = (
    _csharp("Syntax", "GameEventScript.Syntax", (), PARSER_TOKENS),
    _csharp("Runtime", "GameEventScript.Runtime", ("Syntax",), RUNTIME_CODES + SWIFT_BYTECODE),
    _csharp("Compiler", "GameEventScript.Compiler", ("Runtime", "Syntax"), CSHARP_DEBUG),
    _csharp("CSharpBridge", "GameEventScript.CSharpBridge", ("Runtime", "Syntax")),
    _csharp("Generator", "GameEventScript.Generator", ("Runtime", "Syntax")),
    _csharp("Network", "GameEventScript.Network", ("Runtime", "Syntax")),
    _csharp("Network.Sockets", "GameEventScript.Network.Sockets", ("Network", "Runtime", "Syntax")),
    _csharp("Editing", "GameEventScript.Editing", ("Syntax",)),
    _csharp("Tool", "GameEventScript.Tool", ("Syntax", "Runtime", "Compiler", "CSharpBridge", "Generator", "Editing"),
            TERMINAL_WIDTHS + LANGUAGE_SERVER),
    # Both Conformance projects compile the shared sources of GameEventScript.Conformance/fixtures.
    _csharp("Conformance adapter", "GameEventScript.Conformance/adapter",
            ("Compiler", "Runtime", "Network", "Editing", "Conformance"), CSHARP_CORPUS + EDITING),
    _csharp("Conformance fixture exporter", "GameEventScript.Conformance/fixture-exporter",
            ("Compiler", "Network", "Generator", "Conformance"), TYPESCRIPT),
    _csharp("Conformance", "GameEventScript.Conformance", ()),
    _swift("Syntax", (), swift_debug("Syntax") + PARSER_TOKENS + PORTABLE_IMPORTS),
    _swift("Editing", ("Syntax",), swift_debug("Editing") + PORTABLE_IMPORTS),
    _swift("Runtime", ("Syntax",), RUNTIME_CODES + SWIFT_BYTECODE + PORTABLE_IMPORTS),
    _swift("Compiler", ("Runtime", "Syntax"), PORTABLE_IMPORTS),
    _swift("SwiftBridge", ("Runtime", "Syntax"), swift_debug("SwiftBridge")),
    _swift("Generator", ("Runtime", "Syntax"), swift_debug("Generator") + PORTABLE_IMPORTS),
    _swift("Network", ("Runtime", "Syntax"), swift_debug("Network")),
    _swift("NetworkSockets", ("Runtime", "Network"), swift_debug("NetworkSockets")),
    _swift("Tool", ("Runtime", "Compiler", "Syntax", "Generator", "Editing"), swift_debug("Tool") + TERMINAL_WIDTHS),
    _swift("Conformance", ("Runtime", "Compiler", "SwiftBridge", "Syntax", "Network", "Editing"), SWIFT_CORPUS),
    Module("typescript", "TypeScript", "implementation/typescript/", (), TYPESCRIPT + PORT_NAMES),
)


def module_checks(module):
    """The checks of `module` and of every module of its port that builds on it, directly or transitively."""
    by_name = {m.name: m for m in MODULES if m.port == module.port}

    def depends(candidate, seen=()):
        return any(name == module.name or (name not in seen and depends(by_name[name], seen + (name,)))
                   for name in candidate.dependencies)

    checks = []
    for candidate in by_name.values():
        if candidate is module or depends(candidate):
            checks.extend(check for check in candidate.checks if check not in checks)
    return tuple(checks)


@dataclass(frozen=True)
class Rule:
    name: str
    patterns: tuple  # `dir/` is a prefix, `*` matches within one path segment, anything else is an exact path
    checks: object  # a tuple of fast check names, or EVERYTHING
    swift_ci: bool = True  # whether the native Swift CI jobs run for the path

    def matches(self, path):
        return any(_pattern(pattern).fullmatch(path) for pattern in self.patterns)


_patterns = {}


def _pattern(pattern):
    if pattern not in _patterns:
        expression = "".join("[^/]*" if part == "*" else re.escape(part) for part in re.split(r"(\*)", pattern))
        _patterns[pattern] = re.compile(expression + (".*" if pattern.endswith("/") else ""), re.DOTALL)
    return _patterns[pattern]


# Documentation whose changes do not need the native Swift CI jobs.
DOC_FILES = {"README.md", "CHANGELOG.md", "BACKLOG.md", "AGENTS.md", "LICENSING.md", "LICENSE", "NOTICE", ".spi.yml"}

# These assets are exercised by the always-selected Website workflow's Card Lab native/WASM build and browser tests.
# New files require an explicit scope review.
CARD_WEB_FILES = {"examples/card-game/web/" + name for name in (
    "app.mjs", "card-actions.mjs", "diagnostics.mjs", "dump.mjs",
    "editor.mjs", "editor-folding.mjs", "engine.mjs", "games.mjs",
    "loading.mjs", "search.mjs", "worker.mjs", "worker-client.mjs",
    "examples.json", "index.html", "style.css",
)}

# Guides whose code blocks scripts/test-guide-examples.py compiles and runs with the Swift tools.
GUIDE_EXAMPLES = {"docs/guide/Swift.md", "docs/guide/Schemas.md", "docs/guide/Language.md"}

RULES = (
    # Documentation and the website: only the C# repository tests read them in fast; everything else is in full/pr.
    Rule("guide examples", tuple(sorted(GUIDE_EXAMPLES)), CSHARP),
    Rule("documentation", tuple(sorted(DOC_FILES)), CSHARP, swift_ci=False),
    Rule("card game web assets", tuple(sorted(CARD_WEB_FILES)), (), swift_ci=False),
    Rule("documentation", ("docs/",), CSHARP, swift_ci=False),
    Rule("website", ("website/",), (), swift_ci=False),
    # Inputs of every port, the verification itself and the build: everything.
    Rule("specifications", ("specs/",), EVERYTHING),
    Rule("conformance corpus", ("conformance/",), EVERYTHING),
    Rule("scripts", ("scripts/",), EVERYTHING),
    Rule("workflows", (".github/",), EVERYTHING),
    Rule("build files", ("Package.swift", "GameEventScript.sln", "Directory.Build.props", "global.json",
                         ".editorconfig", ".gitignore"), EVERYTHING),
    # Examples: the card game belongs to the pr tier; the others feed compiler comparisons, tests and benchmarks.
    Rule("card game", ("examples/card-game/",), ()),
    Rule("examples", ("examples/",), EVERYTHING),
    *(Rule(f"{module.port} {module.name}", (module.prefix,), module_checks(module)) for module in MODULES),
    # The build schema is embedded in both CLIs.
    Rule("build schema", ("implementation/schemas/",), CSHARP + LANGUAGE_SERVER + swift_debug("Tool")),
    Rule("C# verification", ("implementation/csharp/verification/",), CSHARP),
    Rule("implementation notes", ("implementation/*.md", "implementation/csharp/*.md", "implementation/swift/*.md"),
         CSHARP + PORT_NAMES),
    # Checked only by full and ci: the Swift API snapshots and gate, the SwiftPM consumers, formatting, the workspace.
    Rule("Swift API, consumers and tooling", ("implementation/swift/api/", "implementation/swift/verification/",
                                              "implementation/swift/GameEventScript.xcworkspace/",
                                              "implementation/swift/.swift-format"), ()),
    # Editor bundles and distribution licenses: the C# repository tests check their headers; the bundles run in full.
    Rule("tools", ("tools/",), CSHARP),
)

DEFAULT = Rule("unknown path", (), EVERYTHING)


def rule_for(path):
    return next((rule for rule in RULES if rule.matches(path)), DEFAULT)


def requires_swift(paths):
    """Whether the native Swift CI jobs must run for the changed paths."""
    return any(rule_for(path).swift_ci for path in paths)


def select(paths):
    """The fast checks the changed paths select, or EVERYTHING, and the rule each path matched."""
    decisions = [(path, rule_for(path)) for path in paths]
    if not paths or any(rule.checks == EVERYTHING for _, rule in decisions):
        return EVERYTHING, decisions
    checks = list(ALWAYS)
    for _, rule in decisions:
        checks.extend(check for check in rule.checks if check not in checks)
    return tuple(checks), decisions


def named_checks():
    """Every fast check name the map can select."""
    names = list(ALWAYS)
    for rule in RULES:
        if rule.checks != EVERYTHING:
            names.extend(check for check in rule.checks if check not in names)
    return names


def _git(repository, *args):
    output = subprocess.check_output(["git", *args], cwd=repository, stderr=subprocess.PIPE)
    return [path.decode("utf-8", errors="surrogateescape") for path in output.split(b"\0") if path]


def changed_files(repository=ROOT, since=None):
    """(paths, description): the files that differ between a base and the working tree, plus untracked files.

    The base is `since`, or by default the merge base of HEAD with the branch it tracks, so the selection covers the
    work not yet pushed, also on a long-lived branch whose distance to main touches everything; a branch without an
    upstream compares with its merge base with origin/main. Renames count as a removal plus an addition, so moving a
    file cannot hide where it came from. Raises CalledProcessError for an unknown revision or without either base.
    """
    if since is None:
        upstream = subprocess.run(["git", "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}"],
                                  cwd=repository, capture_output=True, text=True, check=False).stdout.strip()
        reference = upstream or "origin/main"
        base = subprocess.check_output(["git", "merge-base", "HEAD", reference], cwd=repository, text=True,
                                       stderr=subprocess.PIPE).strip()
        description = f"since the merge base {base[:12]} with {reference}"
    else:
        base = since
        description = f"since {since}"
    paths = _git(repository, "diff", "--no-renames", "--name-only", "-z", base, "--")
    paths += _git(repository, "ls-files", "--others", "--exclude-standard", "-z")
    return sorted(set(paths)), description + ", with uncommitted and untracked files"


def selection_lines(paths, description, limit=25):
    """The tab-separated lines of the `select` command for the changed `paths`."""
    checks, decisions = select(paths)
    lines = [f"mode\t{'all' if checks == EVERYTHING else 'selected'}"]
    if checks != EVERYTHING:
        lines += [f"check\t{check}" for check in checks]
    notes = [f"Selection by {len(paths)} changed file{'' if len(paths) == 1 else 's'} {description}:"]
    if not paths:
        notes.append("  no changed files: every check runs")
    elif checks == EVERYTHING:
        count = sum(rule.checks == EVERYTHING for _, rule in decisions)
        notes.append(f"  every check runs: {count} of them select everything")
    # Paths that select everything first, so a truncated list still shows why.
    decisions.sort(key=lambda decision: decision[1].checks != EVERYTHING)
    for path, rule in decisions[:limit]:
        effect = "every check" if rule.checks == EVERYTHING else f"{len(rule.checks)} checks" if rule.checks else \
            "no fast check"
        notes.append(f"  {path} ({rule.name}: {effect})")
    if len(decisions) > limit:
        notes.append(f"  ... and {len(decisions) - limit} more")
    lines += [f"note\t{note}" for note in notes]
    return lines


def main(arguments):
    usage = "usage: verification_scope.py select [--changed-since REV | --all]"
    if not arguments or arguments[0] != "select":
        print(usage, file=sys.stderr)
        return 2
    arguments = arguments[1:]
    since = None
    if arguments == ["--all"]:
        print("mode\tall\nnote\tSelection: --all, every check runs")
        return 0
    if len(arguments) == 2 and arguments[0] == "--changed-since" and arguments[1]:
        since = arguments[1]
    elif arguments:
        print(usage, file=sys.stderr)
        return 2
    override = os.environ.get("GES_VERIFY_CHANGED_FILES")
    if override is not None:
        paths = sorted({line.strip() for line in override.splitlines() if line.strip()})
        description = "from GES_VERIFY_CHANGED_FILES"
    else:
        try:
            paths, description = changed_files(since=since)
        except subprocess.CalledProcessError as error:
            if since is not None:
                print(f"verification_scope.py: cannot compare with {since}: {error.stderr.decode().strip()}",
                      file=sys.stderr)
                return 2
            print("mode\tall\nnote\tSelection: no merge base with the upstream branch or origin/main, every check runs")
            return 0
    print("\n".join(selection_lines(paths, description)))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
