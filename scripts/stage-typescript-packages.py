#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Stage the npm packages of the TypeScript port and check them with `npm pack --dry-run`; never publishes.

After `tsc -b` has compiled the workspace below artifacts/typescript, this assembles each published package
(`@gameeventscript/runtime`, `@gameeventscript/network`) below artifacts/typescript/npm/<package>: its package.json and
README.md, the repository LICENSE and the compiled `.js` and `.d.ts` files as `dist`. It then requires:

- the version of each package to equal the shared release version of the C# projects (`<Version>`), and the network
  package to depend on exactly that runtime version;
- `npm pack --dry-run` to list exactly package.json, README.md, LICENSE and the dist files: no sources, tests, source
  maps or build information;
- every import in dist to stay inside its package or name a declared dependency;
- a disposable consumer to import both packages by name through their `exports` maps, and the encoder, the lease view,
  the handle ids and the date and time reader through their own entry points `@gameeventscript/runtime/encode`,
  `@gameeventscript/network/lease`, `@gameeventscript/runtime/handle-id` and `@gameeventscript/runtime/time`.

`--build` first installs the pinned dev dependencies when they are missing and compiles the workspace, so a checkout
needs no other step. `--pack` also writes the two tarballs `npm pack` would publish to artifacts/typescript/npm, for a
project that uses the packages before they are published: it installs both tarballs together, or adds both staged
folders as `file:` dependencies.
"""

import argparse

import json
import re
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WORKSPACE = ROOT / "implementation/typescript"
OUTPUT = ROOT / "artifacts/typescript"
PACKAGES = ("runtime", "network")
VERSION_SOURCE = ROOT / "implementation/csharp/GameEventScript.Runtime/src/GameEventScript.Runtime.csproj"
# Module specifiers of import and export statements (tsc emits them at the start of a line) and of dynamic imports.
IMPORT = re.compile(r"""^(?:import|export)\b[^;"'`]*?\bfrom\s*["']([^"']+)["']|^import\s*["']([^"']+)["']|\bimport\(\s*["']([^"']+)["']\s*\)""", re.M)


def release_version():
    match = re.search(r"<Version>([^<]+)</Version>", VERSION_SOURCE.read_text(encoding="utf-8"))
    if not match:
        raise SystemExit(f"No <Version> in {VERSION_SOURCE}")
    return match.group(1)


def stage(name, version, problems):
    source = WORKSPACE / "packages" / name
    manifest = json.loads((source / "package.json").read_text(encoding="utf-8"))
    if manifest.get("version") != version:
        problems.append(f"@gameeventscript/{name}: version {manifest.get('version')} differs from the release version {version}")
    for dependency, wanted in (manifest.get("dependencies") or {}).items():
        if dependency.startswith("@gameeventscript/") and wanted != version:
            problems.append(f"@gameeventscript/{name}: depends on {dependency} {wanted}, not {version}")
    compiled = OUTPUT / "packages" / name / "src"
    if not (compiled / "index.js").is_file():
        raise SystemExit(f"Missing compiled output {compiled}; run tsc -b in {WORKSPACE} first")

    target = OUTPUT / "npm" / name
    if target.exists():
        shutil.rmtree(target)
    (target / "dist").mkdir(parents=True)
    shutil.copy2(source / "package.json", target / "package.json")
    shutil.copy2(source / "README.md", target / "README.md")
    shutil.copy2(ROOT / "LICENSE", target / "LICENSE")
    dist = set()
    for path in sorted(compiled.rglob("*")):
        if path.is_file() and (path.name.endswith(".js") or path.name.endswith(".d.ts")):
            relative = path.relative_to(compiled)
            (target / "dist" / relative).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(path, target / "dist" / relative)
            dist.add("dist/" + relative.as_posix())

    allowed = {"@gameeventscript/" + name} | set(manifest.get("dependencies") or {})
    for relative in sorted(dist):
        path = target / relative
        for specifier in (next(filter(None, groups)) for groups in IMPORT.findall(path.read_text(encoding="utf-8"))):
            if specifier.startswith("."):
                resolved = (path.parent / specifier).resolve()
                if not resolved.is_relative_to((target / "dist").resolve()) or not resolved.is_file():
                    problems.append(f"@gameeventscript/{name}: {relative} imports {specifier} outside its dist files")
            elif specifier not in allowed:
                problems.append(f"@gameeventscript/{name}: {relative} imports {specifier}, which is no declared dependency")

    result = subprocess.run(["npm", "pack", "--dry-run", "--json", "--ignore-scripts"], cwd=target, capture_output=True, text=True)
    if result.returncode != 0:
        raise SystemExit(f"npm pack --dry-run failed for @gameeventscript/{name}:\n{result.stderr}")
    packed = json.loads(result.stdout)[0]
    files = {entry["path"] for entry in packed["files"]}
    expected = {"package.json", "README.md", "LICENSE"} | dist
    if files != expected:
        problems.append(f"@gameeventscript/{name}: npm pack lists unexpected {sorted(files - expected)} and lacks {sorted(expected - files)}")
    if packed.get("name") != manifest["name"] or packed.get("version") != version:
        problems.append(f"@gameeventscript/{name}: npm pack names {packed.get('name')}@{packed.get('version')}")
    print(f"{packed['name']}@{packed['version']}: {len(files)} files, {packed['size']} bytes packed, {packed['unpackedSize']} bytes unpacked")
    return target


def consume(targets, problems):
    """Import both packages by name from a disposable consumer, as an installation would."""
    consumer = OUTPUT / "npm" / "consumer"
    if consumer.exists():
        shutil.rmtree(consumer)
    for name, target in targets.items():
        shutil.copytree(target, consumer / "node_modules/@gameeventscript" / name)
    (consumer / "package.json").write_text('{"type": "module", "private": true}\n', encoding="utf-8")
    (consumer / "check.js").write_text(
        'import { createRequire } from "node:module";\n'
        'import { GesValue } from "@gameeventscript/runtime";\n'
        'import { GesSchemaEncoder } from "@gameeventscript/runtime/encode";\n'
        'import { createHandle, idValue } from "@gameeventscript/runtime/handle-id";\n'
        'import { readDate } from "@gameeventscript/runtime/time";\n'
        'import { GesNetworkClientEnd, GesStaticStore } from "@gameeventscript/network";\n'
        'import { GesLeaseView } from "@gameeventscript/network/lease";\n'
        'const manifest = createRequire(import.meta.url)("@gameeventscript/network/package.json");\n'
        'if (!GesValue.integer(5n).equals(GesValue.integer(5n)) || typeof GesStaticStore.read !== "function"'
        ' || typeof GesSchemaEncoder.encode !== "function" || typeof GesLeaseView !== "function"'
        ' || typeof createHandle !== "function" || typeof idValue !== "function" || readDate("2026W513")?.toString() !== "2026-12-16"'
        ' || typeof GesNetworkClientEnd !== "function" || manifest.name !== "@gameeventscript/network") process.exit(1);\n',
        encoding="utf-8")
    result = subprocess.run(["node", "check.js"], cwd=consumer, capture_output=True, text=True)
    if result.returncode != 0:
        problems.append(f"the staged packages cannot be imported by name: {result.stderr.strip() or 'check failed'}")


def build():
    """Install the pinned dev dependencies when missing and compile the workspace below artifacts/typescript."""
    if not (WORKSPACE / "node_modules/typescript").is_dir():
        subprocess.run(["npm", "ci", "--no-audit", "--no-fund"], cwd=WORKSPACE, check=True)
    subprocess.run(["npm", "run", "build"], cwd=WORKSPACE, check=True)


def pack(targets):
    """Write the tarballs `npm pack` would publish next to the staged folders and return their paths."""
    tarballs = []
    for name, target in targets.items():
        result = subprocess.run(["npm", "pack", "--json", "--ignore-scripts", "--pack-destination", str(OUTPUT / "npm")],
                                cwd=target, capture_output=True, text=True)
        if result.returncode != 0:
            raise SystemExit(f"npm pack failed for @gameeventscript/{name}:\n{result.stderr}")
        tarballs.append(OUTPUT / "npm" / json.loads(result.stdout)[0]["filename"])
    return tarballs


def main():
    parser = argparse.ArgumentParser(description="Stage the npm packages of the TypeScript port; never publishes.")
    parser.add_argument("--build", action="store_true", help="compile the workspace first (npm ci when needed, npm run build)")
    parser.add_argument("--pack", action="store_true", help="also write the package tarballs to artifacts/typescript/npm")
    arguments = parser.parse_args()
    if arguments.build:
        build()
    version = release_version()
    problems = []
    targets = {name: stage(name, version, problems) for name in PACKAGES}
    consume(targets, problems)
    for problem in problems:
        print(problem, file=sys.stderr)
    if problems:
        return 1
    if arguments.pack:
        for tarball in pack(targets):
            print(f"packed {tarball}")
    print(f"npm packages staged below {OUTPUT / 'npm'} at version {version}; nothing was published.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
