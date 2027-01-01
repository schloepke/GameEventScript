#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Consume the root distribution through a tagged Git URL, never sibling packages.

Copy current sources (including uncommitted edits) into an isolated repository
under artifacts. No tag, commit or remote in the working repository is changed.
"""

import json
from pathlib import Path
import shutil
import subprocess
import sys

# Keep generated Python bytecode out of the source tree.
sys.dont_write_bytecode = True
from verification_workspace import verification_workspace

ROOT = Path(__file__).resolve().parent.parent
MACROS = "GameEventScriptSwiftBridgeMacros"
MODULES = ("GameEventScriptRuntime", "GameEventScriptCompiler", "GameEventScriptSwiftBridge", "GameEventScriptSyntax",
           "GameEventScriptGenerator", "GameEventScriptNetwork", "GameEventScriptNetworkSockets")
TESTS = {
    "GameEventScriptSwiftBridgeTests": ("GameEventScriptSwiftBridge", ["GameEventScriptSwiftBridge", "GameEventScriptRuntime", "GameEventScriptSyntax"], []),
    "GameEventScriptSwiftBridgeMacrosTests": ("GameEventScriptSwiftBridge", [MACROS], ["SwiftSyntaxMacros", "SwiftSyntaxMacrosTestSupport"]),
    "GameEventScriptSyntaxTests": ("GameEventScriptSyntax", ["GameEventScriptSyntax"], []),
}


def run(arguments, cwd, log):
    with log.open("a") as output:
        result = subprocess.run(arguments, cwd=cwd, stdout=output, stderr=subprocess.STDOUT, timeout=900)
    if result.returncode:
        raise RuntimeError(f"Command failed: {arguments!r}\nSee {log}\n{log.read_text()[-8000:]}")


# Every manifest that builds the public libraries declares the same Apple minimums: macOS 10.15 for the SwiftSyntax
# macros, iOS 13, tvOS 13 and watchOS 6 for the Swift Concurrency of the socket transports.
PLATFORM_MINIMUMS = {"macos": "10.15", "ios": "13.0", "tvos": "13.0", "watchos": "6.0"}


def require_platform_minimums(description, owner):
    platforms = {item["name"]: item["version"] for item in description.get("platforms", [])}
    if platforms != PLATFORM_MINIMUMS:
        raise RuntimeError(f"{owner} must explicitly declare exactly {PLATFORM_MINIMUMS}, not {platforms}.")


def main():
    with verification_workspace(ROOT / "artifacts/swift-package", 'release consumer ') as workspace:
        verify(workspace)


def verify(workspace):
    repository = workspace / "GameEventScript"
    repository.mkdir()
    for name in ("Package.swift", "LICENSE", "README.md"):
        shutil.copy2(ROOT / name, repository / name)
    for module in (*MODULES, MACROS):
        owner = "GameEventScriptSwiftBridge" if module == MACROS else module
        relative = Path("implementation/swift") / owner / "Sources" / module
        shutil.copytree(ROOT / relative, repository / relative)
    for name, (owner, _, _) in TESTS.items():
        relative = Path("implementation/swift") / owner / "Tests" / name
        shutil.copytree(ROOT / relative, repository / relative)
    # The Syntax module's native test reads the canonical Markdown oracle. It does
    # not depend on the Conformance library or a separate copy of expectations.
    corpus = Path("conformance/highlighting/SyntaxHighlighting.md")
    (repository / corpus).parent.mkdir(parents=True)
    shutil.copy2(ROOT / corpus, repository / corpus)

    description = json.loads(subprocess.check_output([
        "swift", "package", "--package-path", str(repository),
        "--scratch-path", str(workspace / "describe"), "describe", "--type", "json",
    ], text=True))
    require_platform_minimums(description, "Root distribution")
    for local in ("GameEventScriptSwiftBridge", "GameEventScriptNetworkSockets"):
        local_description = json.loads(subprocess.check_output([
            "swift", "package", "--package-path", str(ROOT / "implementation/swift" / local),
            "--scratch-path", str(workspace / (local + "-describe")), "describe", "--type", "json",
        ], text=True))
        require_platform_minimums(local_description, f"Local {local} package")
    products = {item["name"]: item for item in description["products"]}
    targets = {item["name"]: item for item in description["targets"]}
    if set(products) - {MACROS} != set(MODULES) or set(targets) != {*MODULES, MACROS, *TESTS}:
        raise RuntimeError("Distribution must contain only the public libraries, one internal macro target and three shared native test targets.")
    for name, (owner, target_dependencies, product_dependencies) in TESTS.items():
        target = targets[name]
        expected_path = Path("implementation/swift") / owner / "Tests" / name
        if target.get("type") != "test" or target["path"] != str(expected_path):
            raise RuntimeError(f"{name} must reuse its owning module's native test sources.")
        if set(target.get("target_dependencies", [])) != set(target_dependencies) or set(target.get("product_dependencies", [])) != set(product_dependencies):
            raise RuntimeError(f"Unexpected test dependency graph for {name}")
        authored = {str(path.relative_to(repository / expected_path)) for path in (repository / expected_path).rglob("*.swift")}
        if set(target["sources"]) != authored:
            raise RuntimeError(f"Distribution omits native test sources from {name}")
    dependencies = description.get("dependencies", [])
    # swift-syntax builds the macros; SwiftNIO serves only the socket transport.
    if sorted(item.get("identity") for item in dependencies) != ["swift-nio", "swift-nio-ssl", "swift-syntax"]:
        raise RuntimeError("Only the official swift-syntax, swift-nio and swift-nio-ssl dependencies are permitted.")
    if targets[MACROS].get("type") != "macro":
        raise RuntimeError("Binding code generation must be a build-time macro target.")
    if set(targets[MACROS].get("product_dependencies", [])) != {"SwiftCompilerPlugin", "SwiftSyntax", "SwiftSyntaxBuilder", "SwiftSyntaxMacros"}:
        raise RuntimeError("Unexpected macro dependency graph.")
    for module in MODULES:
        if products[module]["type"] != {"library": ["automatic"]} or products[module]["targets"] != [module]:
            raise RuntimeError(f"Unexpected product definition for {module}")
        # Runtime builds on the Syntax module's lexical tables; Syntax depends on nothing.
        expected = {"GameEventScriptSyntax": [], "GameEventScriptRuntime": ["GameEventScriptSyntax"],
                    "GameEventScriptCompiler": ["GameEventScriptRuntime", "GameEventScriptSyntax"],
                    "GameEventScriptGenerator": ["GameEventScriptRuntime", "GameEventScriptSyntax"],
                    "GameEventScriptNetwork": ["GameEventScriptRuntime", "GameEventScriptSyntax"],
                    "GameEventScriptNetworkSockets": ["GameEventScriptRuntime", "GameEventScriptNetwork"]}.get(module, ["GameEventScriptRuntime"])
        if module == "GameEventScriptSwiftBridge":
            expected.append(MACROS)
        if targets[module].get("target_dependencies", []) != expected:
            raise RuntimeError(f"Unexpected dependency graph for {module}")
        # Only the socket transport reaches SwiftNIO; the portable modules use no package dependency.
        sockets = {"NIOCore", "NIOPosix", "NIOWebSocket", "NIOConcurrencyHelpers", "NIOSSL"}
        if set(targets[module].get("product_dependencies", [])) != (sockets if module == "GameEventScriptNetworkSockets" else set()):
            raise RuntimeError(f"Unexpected package dependencies for {module}")
        # Explicit source lists in one manifest must not silently omit future sources.
        authored = {str(path.relative_to(repository / targets[module]["path"]))
                    for path in (repository / targets[module]["path"]).rglob("*.swift")}
        if set(targets[module]["sources"]) != authored:
            raise RuntimeError(f"Distribution omits authored sources from {module}")

    log = workspace / "git.log"
    for args in (["init"], ["add", "."],
                 ["-c", "user.name=Package verification", "-c", "user.email=package-test@example.invalid",
                  "-c", "commit.gpgsign=false", "commit", "-m", "Distribution fixture"],
                 ["-c", "tag.gpgsign=false", "tag", "0.1.0-package-test"]):
        run(["git", *args], repository, log)

    fixture = workspace / "program.gesb"
    # Runtime is built first in its own clean scratch directory. Resolution may
    # fetch the whole repository; compiling Runtime must compile no GES module besides Syntax.
    binaries = {}
    for consumer, modules in (("RuntimeConsumer", MODULES[:1]), ("SwiftPMConsumer", MODULES)):
        directory = workspace / consumer
        source = directory / "Sources" / consumer
        source.mkdir(parents=True)
        shutil.copy2(ROOT / "implementation/swift/verification" / consumer / "main.swift", source / "main.swift")
        dependencies = ", ".join(f'.product(name: "{name}", package: "GameEventScript")' for name in modules)
        (directory / "Package.swift").write_text(f'''// swift-tools-version: 6.1
import PackageDescription
let package = Package(name: "{consumer}",
    platforms: [.macOS("10.15.4")],
    dependencies: [.package(url: {json.dumps(str(repository))}, exact: "0.1.0-package-test")],
    targets: [.executableTarget(name: "{consumer}", dependencies: [{dependencies}])])
''')
        scratch = workspace / (consumer + "-build")
        args = ["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
                "--disable-build-manifest-caching", "--configuration", "release"]
        run(args, directory, workspace / (consumer + ".log"))
        for module in (*TESTS, "SwiftSyntaxMacrosTestSupport", "GameEventScriptTool", "TerminalSupport"):
            objects = [path for directory in scratch.rglob(module + ".build") for path in directory.rglob("*.o")]
            if list(scratch.rglob(module + ".swiftmodule")) or objects:
                raise RuntimeError(f"Library consumption compiled test-only module {module}")
        if consumer == "RuntimeConsumer":
            for module in ("GameEventScriptCompiler", "GameEventScriptSwiftBridge", "GameEventScriptGenerator",
                           "GameEventScriptNetwork", "GameEventScriptNetworkSockets", MACROS, "SwiftSyntax", "NIOCore"):
                # SwiftPM creates planning directories even for unused products;
                # only emitted modules or compiled objects indicate a build.
                objects = [path for directory in scratch.rglob(module + ".build") for path in directory.rglob("*.o")]
                if list(scratch.rglob(module + ".swiftmodule")) or objects:
                    raise RuntimeError(f"Runtime-only consumption built {module}")
        binaries[consumer] = scratch / "release" / consumer
        resolved = json.loads((directory / "Package.resolved").read_text())
        pins = {pin["identity"].lower(): pin for pin in resolved["pins"]}
        if pins.get("gameeventscript", {}).get("state", {}).get("version") != "0.1.0-package-test":
            raise RuntimeError("Consumer did not resolve the tagged distribution.")
    for consumer in ("SwiftPMConsumer", "RuntimeConsumer"):
        run([str(binaries[consumer]), str(fixture)], workspace, workspace / (consumer + ".log"))
    run(["swift", "test", "--package-path", str(repository), "--scratch-path", str(workspace / "root-tests"),
         "--disable-build-manifest-caching", "--configuration", "release"],
        repository, workspace / "root-tests.log")
    print("SwiftPM tagged library distribution, shared root tests and Runtime-only consumption passed.")


if __name__ == "__main__":
    main()
