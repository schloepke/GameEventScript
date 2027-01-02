# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""The owner list of the repository's `artifacts` directory: every folder (or file) that current scripts, builds,
tests and workflows write below it, with its owners, its kind and how cleanup treats it.

Paths are relative to `artifacts`. A top-level entry with `children` is a container: its own children are listed too,
and anything else directly inside it is stale. Every other entry is a leaf, whose contents belong to its owners. A
name may be an fnmatch pattern (`*`, `?`, `[...]`) for names a script derives from a version or a random suffix.

Kinds:
  cache      reusable build cache; later runs build incrementally in it
  latest     latest output (results, reports, logs, staged files), overwritten by the next run
  workspace  parent of disposable verification workspaces; a failed run leaves its workspace for diagnosis
  release    release or packaging output (packages, archives, DLL sets) that a person may still want
  design     design drafts and notes kept by hand; never generated, never pruned

`scripts/clean.sh --stale` removes what this list does not name (see scripts/clean.py) and, in entries with
`workspaces`, the retained workspaces matching those patterns that are older than the age limit. Entries marked
`keep` are never touched by --stale, not even their workspaces. `scripts/test-artifacts-layout.py` keeps the list
complete: it scans the repository's scripts, workflows, projects and tests for `artifacts/...` paths and fails on a
written folder missing here and on a listed folder that no owner names.
"""

from dataclasses import dataclass, field
import fnmatch
import os
from pathlib import Path
import re
import subprocess

KINDS = ("cache", "latest", "workspace", "release", "design")


@dataclass(frozen=True)
class Entry:
    path: str
    kind: str
    owners: tuple
    note: str = ""
    keep: bool = False
    workspaces: tuple = ()
    evidence: str = ""
    children: tuple = field(default=(), compare=False)

    @property
    def name(self):
        return self.path.rsplit("/", 1)[-1]


def entry(path, kind, owners, note="", keep=False, workspaces=(), evidence=""):
    """`evidence` is text an owner file must contain when the repository scan cannot see the path (default: the
    entry's name)."""
    return Entry(path, kind, tuple(owners.split()) if isinstance(owners, str) else tuple(owners), note, keep,
                 tuple(workspaces), evidence)


def container(path, note, *children):
    return Entry(path, "latest", (), note, children=tuple(children))


# The owner names a script, project, test or workflow file below the repository root; `owner/` names a directory whose
# files own the folder together (C# test projects, for example).
LAYOUT = (
    entry("design", "design", "AGENTS.md", "design drafts and notes kept by hand", keep=True),
    entry("verify", "latest", "scripts/verify.sh scripts/step-timing.sh", "latest-logs: timing and summary of each tier"),
    entry("generated-schemas", "latest", "scripts/test-generated-schemas.py", "regenerated from scratch each run"),
    entry("generated-schemas-build", "cache", "scripts/test-generated-schemas.py",
          "C#, Swift and TypeScript builds of the generated schema code"),
    entry("compiler-comparison", "latest", "scripts/compare-compiler-output.py"),
    entry("hidden-findings", "latest", "scripts/test-hidden-findings.py"),
    container(
        "swift-api", "Swift API gate (scripts/verify-swift-api.py); it builds in artifacts/swift/packages",
        entry("swift-api/symbolgraphs", "latest", "scripts/verify-swift-api.py"),
        entry("swift-api/*.log", "latest", "scripts/verify-swift-api.py", evidence='".log"'),
        entry("swift-api/*.received.txt", "latest", "scripts/verify-swift-api.py", evidence='".received.txt"'),
    ),
    entry("swift-dependencies", "latest", "scripts/verify-swift-dependencies.py", "package descriptions"),
    entry("swift-incremental-tests", "workspace", "scripts/test-swift-incremental.py", workspaces=("source changes *",)),
    entry("swift-package", "workspace", "scripts/test-swift-package.py", workspaces=("release consumer *",)),
    entry("release-upgrade", "workspace", "scripts/test-release-upgrade.py .github/workflows/release-upgrade.yml",
          workspaces=("*/upgrade *",)),
    entry("release-performance", "workspace", "scripts/test-release-performance.py .github/workflows/csharp-performance.yml",
          workspaces=("run-*",)),
    entry("cli-editor-tests", "workspace", "scripts/test-cli-editor.py"),
    entry("publish-selection-tests", "workspace", "scripts/test-publish-csharp-packages.py"),
    entry("website-publication-tests", "workspace", "scripts/test-publish-website.py"),
    entry("npm-cache", "cache", "scripts/package-vscode.sh", "npm cache of the VS Code extension packaging"),
    entry("bench", "latest", "scripts/bench-compare.py", "builds and results of the CLI benchmark comparison"),
    entry("bench-packed-schemas", "latest", "scripts/bench-packed-schemas.py"),
    entry("inline-assembly-benchmark", "latest", "scripts/benchmark-inline-assembly.py"),
    container(
        "swift", "Swift builds and reports",
        entry("swift/packages", "cache", "scripts/test-swift.sh scripts/verify.sh scripts/verify-swift-api.py scripts/build-swift.sh "
              "scripts/test-swift-tool.sh .github/workflows/swift-ci.yml",
              "the shared Debug scratch path of every package but Conformance, and of the Debug CLI"),
        entry("swift/conformance", "cache", "scripts/test-swift.sh scripts/test-swift-bridge.sh scripts/test-swift-performance.sh "
              "scripts/test-number-text-roundtrip.py scripts/test-temporal-text-roundtrip.py scripts/test-syntax-roundtrip.py "
              ".github/workflows/swift-ci.yml",
              "Release scratch path of the Conformance adapter and its `swift test`, also of the Bridge integration tests"),
        entry("swift/swiftbridge-release", "cache", "scripts/test-swift-bridge.sh",
              "Release scratch path of SwiftBridge's own tests, a root of its own"),
        entry("swift/conformance-debug", "cache", "scripts/test-swift.sh scripts/verify.sh scripts/build-swift.sh",
              "Debug scratch path of the Conformance package"),
        entry("swift/release", "cache", "scripts/build-swift.sh", "the shared Release scratch path of build-swift.sh"),
        entry("swift/tool", "cache", "scripts/install-swift-tool.sh",
              "Release CLI for macOS 15 (its own target triple, so it shares no objects with another tree)"),
        entry("swift/wasm", "cache", "scripts/build-swift-wasm.py"),
        entry("swift/android", "cache", "scripts/build-swift-android.py"),
        entry("swift/linux", "cache", "scripts/test-swift-linux.sh", "Linux builds (Docker), never shared with macOS trees"),
        entry("swift/linux-build", "cache", "scripts/build-swift-linux.sh scripts/verify.sh .github/workflows/swift-ci.yml",
              "Linux library and consumer builds and the Syntax Release tests per toolchain (Docker)"),
        entry("swift/xcode", "cache", "scripts/open-swift-xcode.sh", "Xcode DerivedData of the workspace"),
        entry("swift/latest-logs", "latest", "scripts/test-swift.sh scripts/step-timing.sh"),
        entry("swift/runtime-fixtures", "latest", "scripts/test-swift.sh scripts/prepare-runtime-fixtures.py"),
        entry("swift/conformance-results", "latest", "scripts/test-swift.sh scripts/verify.sh .github/workflows/swift-ci.yml"),
        entry("swift/number-text-roundtrip", "latest", "scripts/test-number-text-roundtrip.py"),
        entry("swift/temporal-text-roundtrip", "latest", "scripts/test-temporal-text-roundtrip.py"),
        entry("swift/message-json-roundtrip", "latest", "scripts/test-message-json-roundtrip.py"),
        entry("swift/document-roundtrip", "latest", "scripts/test-document-roundtrip.py"),
        entry("swift/binary-reader-fuzz", "latest", "scripts/test-binary-reader-fuzz.py"),
        entry("swift/binary-roundtrip-properties", "latest", "scripts/test-binary-roundtrip-properties.py"),
        entry("swift/schema-roundtrip", "cache", "scripts/test-schema-roundtrip.py scripts/schema_generated_parties.py",
              "reports and the reusable build of the generated parties (generated-build)"),
        entry("swift/constructor-forms", "latest", "scripts/test-constructor-forms.py"),
        entry("swift/formatting", "latest", "scripts/format-swift-spacing.py"),
        entry("swift/tool-process-tests", "workspace", "scripts/test-swift-tool.py", workspaces=("process with spaces *",)),
        entry("swift/tool-tests", "workspace", "implementation/swift/GameEventScriptTool/Tests/"),
        entry("swift/performance", "latest", "scripts/test-swift-performance.sh"),
        entry("swift/performance-calibration", "latest", "scripts/test-swift-performance.sh"),
        entry("swift/calibration-*", "latest", "implementation/swift/Performance.md", "calibration runs the guide names",
              evidence="artifacts/swift/calibration-"),
        entry("swift/performance-baseline", "latest", "scripts/prepare-swift-performance-baseline.py"),
    ),
    container(
        "csharp", "C# builds, tests and release outputs",
        entry("csharp/tool", "cache", "implementation/csharp/GameEventScript.Tool/src/Directory.Build.props",
              "C# CLI build; install-build.* and aot-install.* are the install scripts' workspaces",
              workspaces=("install-build.*", "aot-install.*")),
        entry("csharp/conformance-adapter", "cache", "implementation/csharp/GameEventScript.Conformance/adapter/Directory.Build.props"),
        entry("csharp/runtime-fixture-exporter", "cache",
              "implementation/csharp/GameEventScript.Conformance/fixture-exporter/Directory.Build.props"),
        entry("csharp/compiler-worker", "cache", "implementation/csharp/GameEventScript.Compiler/worker/Directory.Build.props"),
        entry("csharp/debug-tests", "cache", "scripts/test-csharp-debug.sh", "Debug build of the tests that check only there"),
        entry("csharp/runtime-consumer", "cache",
              "implementation/csharp/verification/GameEventScript.RuntimeConsumer/Directory.Build.props "
              "implementation/csharp/verification/GameEventScript.Repository.Tests/"),
        entry("csharp/package-consumer", "cache", "implementation/csharp/verification/GameEventScript.PackageConsumer/Directory.Build.props"),
        entry("csharp/conformance-results", "latest", "scripts/verify.sh .github/workflows/csharp-ci.yml"),
        entry("csharp/latest-logs", "latest", "scripts/test-csharp.sh scripts/step-timing.sh"),
        entry("csharp/api", "latest", "implementation/csharp/verification/GameEventScript.Repository.Tests/",
              "received API snapshots"),
        entry("csharp/tests", "workspace", "implementation/csharp/GameEventScript.Tool/tests/ "
              "implementation/csharp/verification/GameEventScript.Repository.Tests/ implementation/csharp/GameEventScript.Compiler/tests/ "
              "implementation/csharp/GameEventScript.Generator/tests/ implementation/csharp/GameEventScript.Network/tests/",
              "per-test directories that each test removes"),
        entry("csharp/tool-package-controls", "workspace", "scripts/test-csharp-tool-packages.py"),
        entry("csharp/aot-checks", "workspace", "scripts/test-cli-aot.py"),
        entry("csharp/distribution-consumers", "workspace", "scripts/smoke-test-csharp-packages.sh scripts/smoke-test-csharp-unity-dlls.sh",
              workspaces=("packages.*", "dlls.*")),
        entry("csharp/reproducibility.*", "workspace", "scripts/verify-csharp-reproducibility.sh"),
        entry("csharp/packages", "release", "scripts/pack-csharp.sh scripts/release-csharp-dry-run.sh .github/workflows/csharp-ci.yml",
              "NuGet packages per version", keep=True),
        entry("csharp/dll", "release", "scripts/stage-csharp-dlls.sh .github/workflows/csharp-ci.yml", "DLL sets per version",
              keep=True),
        entry("csharp/tool-packages", "release", "scripts/pack-csharp-tool.py .github/workflows/csharp-tool-packages.yml",
              "CLI tool packages per version and target", keep=True),
        entry("csharp/tool-release", "release", ".github/workflows/csharp-tool-packages.yml", keep=True),
    ),
    container(
        "typescript", "TypeScript build output and fixtures (scripts/test-typescript.sh)",
        entry("typescript/packages", "cache", "implementation/typescript/packages/runtime/tsconfig.json scripts/test-typescript.sh",
              "tsc -b output"),
        entry("typescript/conformance-adapter", "cache", "implementation/typescript/conformance-adapter/tsconfig.json"),
        entry("typescript/node_modules", "latest", "implementation/typescript/scripts/link-output.mjs",
              "package links of the compiled output"),
        entry("typescript/package.json", "latest", "implementation/typescript/scripts/link-output.mjs"),
        entry("typescript/bundle", "latest", "scripts/test-typescript.sh .github/workflows/typescript-ci.yml"),
        entry("typescript/model-tests", "latest", "scripts/test-typescript.sh"),
        entry("typescript/conformance", "latest", "scripts/test-typescript.sh .github/workflows/typescript-ci.yml"),
        entry("typescript/latest-logs", "latest", "scripts/test-typescript.sh scripts/step-timing.sh"),
        entry("typescript/network-fixtures", "latest", "scripts/test-typescript.sh scripts/prepare-network-fixtures.py"),
        entry("typescript/schema-fixtures", "latest", "scripts/test-typescript.sh scripts/prepare-schema-fixtures.py"),
        entry("typescript/network-requests.json", "latest", "scripts/test-typescript.sh"),
        entry("typescript/schema-requests.json", "latest", "scripts/test-typescript.sh"),
        entry("typescript/npm", "release", "scripts/stage-typescript-packages.py", "staged npm packages (never published)"),
    ),
    container(
        "website", "website build (pr tier and the Website workflow)",
        entry("website/api", "latest", "scripts/build-api-docs.py scripts/stage-api-docs.py .github/workflows/website.yml"),
        entry("website/api-build", "cache", "scripts/build-api-docs.py", "DocFX and Swift builds of the API references"),
        entry("website/tools", "cache", "scripts/build-api-docs.py", "local DocFX installation"),
        entry("website/examples", "cache", "scripts/test-guide-examples.py", "guide example builds"),
        entry("website/content", "latest", "website/scripts/prepare.mjs website/src/content.config.ts"),
        entry("website/public", "latest", "website/scripts/prepare.mjs website/astro.config.mjs"),
        entry("website/dist", "latest", "website/astro.config.mjs website/scripts/check-links.py .github/workflows/website.yml"),
        entry("website/cache", "cache", "website/astro.config.mjs"),
        entry("website/brand", "latest", "website/scripts/package-brand.py", "private brand boards"),
        entry("website/transport", "latest", ".github/workflows/website.yml"),
        entry("website/api-swift.tar.gz", "latest", ".github/workflows/website.yml"),
        entry("website/website.tar.gz", "latest", ".github/workflows/website.yml"),
    ),
    container(
        "card-game", "card game example (pr tier)",
        entry("card-game/sdk", "cache", "examples/card-game/scripts/setup-wasm.py", "Swift Wasm SDK"),
        entry("card-game/toolchain", "cache", "examples/card-game/scripts/setup-wasm.py"),
        entry("card-game/web-deps", "cache", "examples/card-game/scripts/setup-wasm.py"),
        entry("card-game/npm-cache", "cache", "examples/card-game/scripts/setup-wasm.py"),
        entry("card-game/native", "cache", "examples/card-game/scripts/build.py"),
        entry("card-game/wasm-build", "cache", "examples/card-game/scripts/build.py"),
        entry("card-game/cache", "cache", "examples/card-game/scripts/build.py"),
        entry("card-game/clang-cache", "cache", "examples/card-game/scripts/build.py"),
        entry("card-game/web", "latest", "examples/card-game/scripts/site_assets.py examples/card-game/scripts/build.py"),
        entry("card-game/card-game.tar.gz", "latest", ".github/workflows/website.yml"),
    ),
    container(
        "cli", "CLI archives and their checks",
        entry("cli/build-tests", "workspace", "scripts/test-cli-build.py", workspaces=("self-test-*", "build-*")),
        entry("cli/format-tests", "workspace", "scripts/test-cli-format.py", workspaces=("format-*",)),
        entry("cli/lsp-tests", "workspace", "scripts/test-lsp.py", workspaces=("lsp-*",)),
        entry("cli/verification", "workspace", "scripts/verify-cli-archive.py"),
        entry("cli/swift-sdks", "cache", ".github/workflows/cli-distribution.yml scripts/package-cli.py"),
        entry("cli/release", "release", ".github/workflows/cli-distribution.yml scripts/collect-cli-release.py", keep=True),
        entry("cli/[0-9]*", "release", "scripts/package-cli.py scripts/verify.sh .github/workflows/cli-distribution.yml",
              "CLI archives per version", keep=True, evidence="artifacts/cli"),
    ),
    container(
        "conformance", "C# conformance reports",
        entry("conformance/python", "latest", "scripts/test-csharp-conformance.sh scripts/test-csharp-performance.sh"),
        entry("conformance/received", "workspace", "implementation/csharp/GameEventScript.Compiler/tests/",
              "per-test directories of C# compiler process tests"),
        entry("conformance/PerformanceMatrix.md", "latest", "scripts/write-performance-matrix.rb"),
    ),
    container(
        "editors", "VS Code extension package",
        entry("editors/vscode-package", "latest", "scripts/package-vscode.sh"),
        entry("editors/GameEventScript-VSCode.vsix", "latest", "scripts/package-vscode.sh"),
    ),
)

# Names that operating systems put into any directory; never stale, never listed.
SYSTEM_NAMES = {".DS_Store"}


def entries():
    """Every entry, containers first and then their children, in list order."""
    for item in LAYOUT:
        yield item
        yield from item.children


def top_level():
    return {item.name: item for item in LAYOUT}


def match(name, items):
    """The listed entry whose name or pattern matches `name`, or None."""
    for item in items:
        if item.name == name or fnmatch.fnmatchcase(name, item.name):
            return item
    return None


def classify(path):
    """The entry that owns an artifacts-relative path (string with `/`), or None when nothing owns it."""
    parts = [part for part in path.split("/") if part]
    if not parts:
        return None
    first = match(parts[0], LAYOUT)
    if first is None or not first.children or len(parts) == 1:
        return first
    return match(parts[1], first.children)


# --- Scanning the repository for artifacts paths (scripts/test-artifacts-layout.py) ---

# Files whose `artifacts/...` text is not a written path: the layout itself and its tests, and cleanup's fixtures.
SCAN_EXCLUDED = {"scripts/artifacts_layout.py", "scripts/test-artifacts-layout.py", "scripts/test-clean.py", "scripts/clean.py"}
SCAN_SUFFIXES = {".py", ".sh", ".mjs", ".cjs", ".js", ".ts", ".yml", ".yaml", ".json", ".props", ".targets", ".csproj",
                 ".cs", ".swift", ".rb", ".ps1"}
# Generated goldens and corpora name no artifacts paths that matter here.
SCAN_EXCLUDED_PARTS = ("node_modules/", "/Generated/", "conformance/suites/", "conformance/fixtures/", "website/brand/")

SEGMENT = r"[A-Za-z0-9_.*-]+"
DYNAMIC = r"(?:\$\{\{[^}]*\}\}|\$\{?\w+\}?|\{\w*\})"
TEXT_PATH = re.compile(r"(?<![\w.-])artifacts/((?:" + SEGMENT + "|" + DYNAMIC + r")(?:/(?:" + SEGMENT + "|" + DYNAMIC + r"))*)")
JOINED = re.compile(r"""["']artifacts["']((?:\s*[/,]\s*["'][^"'\n]+["'])+)""")
QUOTED = re.compile(r"""["']([^"'\n]+)["']""")
ASSIGNMENT = re.compile(r"""^\s*(?:export\s+|const\s+|let\s+|local\s+)?(\w+)\s*=.*$""", re.MULTILINE)


def repository_files(root):
    """Tracked and untracked, not ignored files that can name artifacts paths."""
    output = subprocess.run(["git", "-C", str(root), "ls-files", "--cached", "--others", "--exclude-standard", "-z"],
                            check=True, capture_output=True).stdout
    for name in sorted({os.fsdecode(path) for path in output.split(b"\0") if path}):
        if name in SCAN_EXCLUDED or name.startswith("artifacts/") or any(part in "/" + name for part in SCAN_EXCLUDED_PARTS):
            continue
        if Path(name).suffix in SCAN_SUFFIXES or Path(name).name in ("Package.swift",):
            yield name


def clean_segments(text):
    """The static leading segments of a path text: stops at the first dynamic segment."""
    segments = []
    for segment in text.split("/"):
        segment = segment.rstrip(".")
        if not segment or "$" in segment or "{" in segment or segment in (".", ".."):
            break
        segments.append(segment)
    return segments


def references_in(text):
    """Static artifacts-relative paths (lists of segments, at least one) named in one file's text."""
    found = []  # (segments, position, complete): complete when no dynamic segment cut the path short
    for match_ in TEXT_PATH.finditer(text):
        raw = [part for part in match_.group(1).split("/") if part.rstrip(".")]
        segments = clean_segments(match_.group(1))
        if segments:
            found.append((segments, match_.start(), len(segments) == len(raw)))
    for match_ in JOINED.finditer(text):
        segments, complete = [], True
        for part in QUOTED.findall(match_.group(1)):
            pieces = clean_segments(part)
            segments += pieces
            if len(pieces) != len([piece for piece in part.split("/") if piece]):
                complete = False
                break
        if segments:
            found.append((segments, match_.start(), complete))
    # A variable that holds a complete artifacts path, joined with further segments in the same file:
    # Python `NAME / "x"`, shell `$NAME/x` or `${NAME}/x`, JavaScript `path.join(NAME, 'x')`.
    for assignment in ASSIGNMENT.finditer(text):
        name = assignment.group(1)
        bases = [(segments, complete) for segments, position, complete in found
                 if assignment.start() <= position < assignment.end()]
        if not bases or len(name) < 3:
            continue
        base, complete = max(bases, key=lambda base: len(base[0]))
        if not complete:
            continue
        joins = re.compile(r"(?<![\w.])" + re.escape(name) + r"""\s*/\s*["']([^"'\n]+)["']|\$\{?""" + re.escape(name)
                           + r"""\}?/([A-Za-z0-9_.-]+)|path\.join\(\s*""" + re.escape(name) + r"""\s*,\s*["']([^"'\n]+)["']""")
        for join in joins.finditer(text):
            extra = clean_segments(join.group(1) or join.group(2) or join.group(3))
            if extra:
                found.append((base + extra, join.start(), False))
    return [segments for segments, _, _ in found]


def scan(root):
    """{artifacts-relative path of depth one or two: set of files that name it}."""
    result = {}
    for name in repository_files(root):
        path = root / name
        if path.is_symlink() or not path.is_file():
            continue
        try:
            text = path.read_text(encoding="utf-8")
        except (UnicodeDecodeError, OSError):
            continue
        if "artifacts" not in text:
            continue
        for segments in references_in(text):
            first = match(segments[0], LAYOUT)
            depth = 2 if first is not None and first.children and len(segments) > 1 else 1
            result.setdefault("/".join(segments[:depth]), set()).add(name)
    return result
