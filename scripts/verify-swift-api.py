#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Verify Swift public API snapshots and documentation of authored declarations.

The packages build in Debug in test-swift.sh's shared scratch path artifacts/swift/packages; symbol graphs, logs and
received snapshots stay below artifacts/swift-api. Snapshots retain
declarations, generic requirements, availability, and public type relationships;
source locations, documentation, compiler metadata, and synthesized members are
excluded. This script needs only Python's standard library and the Swift toolchain.
Authored public symbols must have nonempty documentation from their own module;
inherited standard-library comments do not document a handwritten implementation.
"""

import argparse
import difflib
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import swift_toolchains  # noqa: E402


ROOT = Path(__file__).resolve().parent.parent
PACKAGES = ("GameEventScriptRuntime", "GameEventScriptCompiler", "GameEventScriptSwiftBridge", "GameEventScriptSyntax",
            "GameEventScriptGenerator", "GameEventScriptNetwork", "GameEventScriptNetworkSockets")
SNAPSHOTS = ROOT / "implementation" / "swift" / "api"
ARTIFACTS = ROOT / "artifacts" / "swift-api"
SCRATCH = ROOT / "artifacts" / "swift" / "packages"
RELATIONSHIPS = {
    "conformsTo", "inheritsFrom", "overrides", "requirementOf",
    "optionalRequirementOf", "defaultImplementationOf", "extensionTo",
}


def canonical(value):
    """A deterministic, reviewable single-line representation."""
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def ordered_metadata(value):
    """Metadata list order carries no public semantic meaning."""
    if isinstance(value, list):
        return sorted((ordered_metadata(item) for item in value), key=canonical)
    if isinstance(value, dict):
        return {key: ordered_metadata(item) for key, item in value.items()}
    return value


def module_search_arguments(binary_path, scratch=None):
    """Support Swift Build products and the Modules directory of older SwiftPM."""
    directory = Path(binary_path)
    modules = directory / "Modules"
    # Never expose the legacy build root to Clang's module discovery: it
    # contains both Foo.build and Foo-tool.build with duplicate module maps.
    # Swift Build instead places its Swift modules directly in Products/Debug.
    return ["-I", str(modules if modules.is_dir() else directory), *c_module_arguments(directory, scratch)]


def c_module_arguments(directory, scratch=None):
    """Name the module maps of C dependencies such as SwiftNIO's, which Clang cannot discover on its own."""
    generated = directory.parent.parent / "Intermediates.noindex" / "GeneratedModuleMaps"
    # Swift Build collects generated maps in one directory; legacy SwiftPM keeps each beside its target's objects.
    # Older legacy SwiftPM (Swift 6.1) also writes maps for Swift targets, which their .swiftmodule already loads,
    # and a second copy of each in Foo-tool.build; naming those redefines the module, so keep only C targets' maps.
    maps = (sorted(generated.glob("*.modulemap")) if generated.is_dir() else
            [path for path in sorted(directory.glob("*.build/module.modulemap")) if not path.parent.name.endswith("-tool.build")
             and "-Swift.h" not in path.read_text(encoding="utf-8", errors="replace")])
    # C targets that ship their own map, such as swift-atomics' _AtomicsShims, keep it in their checkout.
    if scratch is not None:
        maps += sorted((Path(scratch) / "checkouts").glob("*/Sources/*/include/module.modulemap"))
    return [argument for path in maps for argument in ("-Xcc", f"-fmodule-map-file={path}")]


def command_failure(message, log, output):
    """Expose the tool diagnostic in CI, where the local log may not be uploaded."""
    output.flush()
    return RuntimeError(f"{message}; see {log}\n{log.read_text(encoding='utf-8', errors='replace')[-12000:]}")


def build_options(package):
    """The Debug build of a package in the shared scratch path of test-swift.sh, which builds and tests these packages
    there: SwiftBridge, Syntax, Generator, Network and NetworkSockets each in their own package, Runtime and Compiler in the
    CLI's. One path for all compiles every module once. It resolves only from Package.resolved, as in test-swift.sh, which
    keeps the other packages' checkouts there."""
    owner = package if package in ("GameEventScriptSwiftBridge", "GameEventScriptSyntax", "GameEventScriptGenerator",
                                   "GameEventScriptNetwork", "GameEventScriptNetworkSockets") else "GameEventScriptTool"
    return ["--package-path", str(ROOT / "implementation/swift" / owner),
            "--scratch-path", str(SCRATCH), "--disable-build-manifest-caching", "--disable-automatic-resolution",
            "--configuration", "debug"]


def remote_dependencies(package):
    """Whether a package or one of its local dependencies declares a remote dependency."""
    seen, pending = set(), [Path(package).resolve()]
    while pending:
        package = pending.pop()
        if package in seen:
            continue
        seen.add(package)
        manifest = (package / "Package.swift").read_text(encoding="utf-8")
        if ".package(url:" in manifest:
            return True
        pending += [(package / path).resolve() for path in re.findall(r'\.package\(path:\s*"([^"]+)"', manifest)]
    return False


def dump_graphs(swift, package, reuse_local_builds=False, built_paths=None):
    export = ARTIFACTS / "symbolgraphs" / package
    export.mkdir(parents=True, exist_ok=True)
    # Clear this script's previous graph output so removed extension graphs cannot
    # survive a rebuild and accidentally conceal an API removal.
    for graph in export.rglob("*.symbols.json"):
        graph.unlink()
    options = build_options(package)
    built_paths = {} if built_paths is None else built_paths
    log = ARTIFACTS / (package + ".log")
    print(f"Extracting {package} public symbols…", flush=True)
    with log.open("w", encoding="utf-8") as output:
        key = tuple(options)
        if key not in built_paths:
            # The shared path resolves only from Package.resolved, which is not checked in: resolve once while missing.
            package_path = Path(options[options.index("--package-path") + 1])
            if not (package_path / "Package.resolved").exists() and remote_dependencies(package_path):
                completed = subprocess.run([swift, "package", "resolve", "--package-path", str(package_path),
                                            "--scratch-path", str(SCRATCH)], cwd=ROOT, stdout=output, stderr=subprocess.STDOUT,
                                           check=False)
                if completed.returncode:
                    raise command_failure(f"Swift package resolution failed for {package}", log, output)
            # Always refresh through SwiftPM: cached modules are never trusted as
            # proof that current sources have been built. Tests ran in test-swift.sh.
            completed = subprocess.run([swift, "build", *options, *([] if reuse_local_builds else ["--build-tests"])], cwd=ROOT,
                                       stdout=output, stderr=subprocess.STDOUT, check=False)
            if completed.returncode:
                raise command_failure(f"Swift build failed for {package}", log, output)
            built_paths[key] = subprocess.check_output([swift, "build", *options, "--show-bin-path"], cwd=ROOT, text=True).strip()
        binary_path = built_paths[key]
        target = json.loads(subprocess.check_output([swift, "-print-target-info"], text=True))["target"]["triple"]
        # Swift Build's dump-symbol-graph currently emits extension blocks even
        # when explicitly asked to omit them. Invoke the same official extractor
        # directly to preserve our existing member/conformance snapshot model.
        # The extractor must come from the toolchain that built the modules (swiftly or Xcode), not xcrun's.
        extractor = swift_toolchains.toolchain_tool(swift, "swift-symbolgraph-extract")
        if not extractor:
            raise RuntimeError(f"swift-symbolgraph-extract must be available in the toolchain of {swift}")
        command = [extractor, "-module-name", package, *module_search_arguments(binary_path, options[options.index("--scratch-path") + 1]), "-target", target,
                   "-output-dir", str(export), "-skip-synthesized-members", "-minimum-access-level", "public"]
        if sys.platform == "darwin":
            sdk = subprocess.check_output(["xcrun", "--show-sdk-path"], text=True).strip()
            command += ["-sdk", sdk]
        completed = subprocess.run(command, cwd=ROOT, stdout=output, stderr=subprocess.STDOUT, check=False)
        if completed.returncode:
            raise command_failure(f"Swift symbol extraction failed for {package}", log, output)
    # Ignore intermediate graphs emitted by Swift Build with other options.
    paths = sorted(
        path for path in export.glob("*.symbols.json")
        if (path.name == package + ".symbols.json" or path.name.startswith(package + "@"))
    )
    if not paths:
        raise RuntimeError(f"Swift produced no symbol graph for {package}; see {log}")
    return [json.loads(path.read_text(encoding="utf-8")) for path in paths]


def snapshot(package, graphs):
    symbols = {}
    for graph in graphs:
        if graph.get("module", {}).get("name") != package:
            raise RuntimeError(f"Unexpected module identity in {package}'s graph")
        for symbol in graph.get("symbols", []):
            if symbol.get("accessLevel") not in ("public", "open"):
                continue
            precise = symbol["identifier"]["precise"]
            record = {
                "access": symbol["accessLevel"],
                "declaration": "".join(item["spelling"] for item in symbol.get("declarationFragments", [])),
                "kind": symbol["kind"]["identifier"],
                "path": package + "." + ".".join(symbol["pathComponents"]),
            }
            for field in ("swiftGenerics", "swiftExtension", "availability"):
                if symbol.get(field):
                    record[field] = ordered_metadata(symbol[field])
            # Precise identifiers are used only to resolve graph edges. Mangled
            # symbols are deliberately absent from the approval artifact.
            if precise in symbols and symbols[precise] != record:
                raise RuntimeError(f"Conflicting symbol graph entries for {record['path']}")
            symbols[precise] = record

    if not symbols:
        raise RuntimeError(f"Refusing to approve an empty public API for {package}")

    records = {"symbol " + canonical(record) for record in symbols.values()}
    sendable_sources = {
        relation["source"] for graph in graphs for relation in graph.get("relationships", [])
        if relation["kind"] == "conformsTo" and relation.get("targetFallback") == "Swift.Sendable"
    }
    for graph in graphs:
        for relation in graph.get("relationships", []):
            kind = relation["kind"]
            source = symbols.get(relation["source"])
            if kind not in RELATIONSHIPS or source is None:
                continue
            # Swift 6.2+ adds this transitive conformance to every Sendable type.
            # Sendable already captures the declared contract; the extra edge
            # would otherwise create toolchain-only drift against Swift 6.1.
            if (kind == "conformsTo" and relation.get("targetFallback") == "Swift.SendableMetatype"
                    and relation["source"] in sendable_sources):
                continue
            # Every type is implicitly Copyable and Escapable unless it declares ~Copyable or
            # ~Escapable. Which of these implicit edges a toolchain emits varies (Swift 6.4 adds
            # Escapable where 6.1 does not), so they carry no contract and are left out.
            if (kind == "conformsTo" and relation.get("targetFallback") in ("Swift.Copyable", "Swift.Escapable")
                    and "~" not in source["declaration"]):
                continue
            target_symbol = symbols.get(relation["target"])
            if target_symbol is not None:
                target = target_symbol["path"] + " :: " + target_symbol["declaration"]
            else:
                target = relation.get("targetFallback")
                if not target:
                    raise RuntimeError(f"Unresolved public {kind} target for {source['path']}")
            record = {
                "kind": kind,
                "source": source["path"] + " :: " + source["declaration"],
                "target": target,
            }
            if relation.get("swiftConstraints"):
                record["swiftConstraints"] = ordered_metadata(relation["swiftConstraints"])
            records.add("relationship " + canonical(record))

    header = [
        "# Copyright 2026 Stephan Schlöpke",
        "# SPDX-License-Identifier: Apache-2.0",
        "# Swift declared public API snapshot v1",
        f"# Module: {package}",
        "# Update explicitly with: python3 scripts/verify-swift-api.py --update",
        "",
    ]
    return "\n".join(header + sorted(records)) + "\n"


def documentation_issues(package, graphs):
    """Check actual public symbols, including enum cases and protocol requirements."""
    missing = set()
    for graph in graphs:
        for symbol in graph.get("symbols", []):
            if symbol.get("accessLevel") not in ("public", "open"):
                continue
            location = symbol.get("location")
            if not location:
                # Compiler-synthesized conformances and members have no authored declaration.
                continue
            comment = symbol.get("docComment", {})
            if (comment.get("module", package) == package
                    and any(line.get("text", "").strip() for line in comment.get("lines", []))):
                continue
            path = package + "." + ".".join(symbol["pathComponents"])
            line = location.get("position", {}).get("line", 0) + 1
            missing.add(f"{location['uri']}:{line}: missing Swift documentation for {path}")
    return sorted(missing)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--update", action="store_true", help="approve the current declarations after review")
    parser.add_argument("--reuse-local-builds", action="store_true",
                        help="refresh the local builds of test-swift.sh without building their tests again")
    arguments = parser.parse_args()
    swift = shutil.which("swift")
    if not swift:
        parser.error("swift must be available on PATH")

    built_paths = {}
    generated = []
    undocumented = []
    try:
        for package in PACKAGES:
            graphs = dump_graphs(swift, package, arguments.reuse_local_builds, built_paths)
            generated.append((package, snapshot(package, graphs)))
            undocumented.extend(documentation_issues(package, graphs))
    except (OSError, ValueError, KeyError, RuntimeError) as error:
        print(str(error), file=sys.stderr)
        return 2

    if undocumented:
        print("\n".join(undocumented), file=sys.stderr)
        print(f"{len(undocumented)} public Swift declarations lack documentation.", file=sys.stderr)
        return 1

    # Extract all packages successfully before changing any approved snapshot.
    if arguments.update:
        SNAPSHOTS.mkdir(parents=True, exist_ok=True)
        for package, content in generated:
            path = SNAPSHOTS / (package + ".approved.txt")
            with path.open("w", encoding="utf-8", newline="\n") as output:
                output.write(content)
            print(f"Approved {path.relative_to(ROOT)}")
        return 0

    changed = False
    for package, content in generated:
        path = SNAPSHOTS / (package + ".approved.txt")
        actual = ARTIFACTS / (package + ".received.txt")
        with actual.open("w", encoding="utf-8", newline="\n") as output:
            output.write(content)
        previous = path.read_text(encoding="utf-8") if path.exists() else ""
        if previous == content:
            print(f"Verified {package} public API")
            continue
        changed = True
        sys.stdout.writelines(difflib.unified_diff(
            previous.splitlines(keepends=True), content.splitlines(keepends=True),
            fromfile=str(path.relative_to(ROOT)), tofile=str(actual.relative_to(ROOT)),
        ))
    if changed:
        print("Swift public API changed. Review the diff, then explicitly approve with --update.", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
