#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Compile and run the authored introductory guide examples against this checkout."""

import argparse
import re
import subprocess
from pathlib import Path
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parent.parent
OUTPUT = ROOT / "artifacts/website/examples"
CHECK = object()
FRAGMENTS = object()
IMPORTS = object()
# The schemas the import example of the language guide names, and what its host opens to scripts.
IMPORT_SCHEMAS = ["""module engine.damage
message Hit(part: :Tag, damage: :Number)
message Retreat(drone: :Number)
schema :Armor as { strength: :Number }
messages DamageEvents as (Hit)
messages LocomotionCommands as (Retreat)
""", """module engine.perception
schema :SensorContact as { distance: :Number }
handle @Target of :SensorContact with id :Number integer between 0 and 100
"""]
IMPORT_OPEN = ["engine.damage", "engine.perception", "inbound DamageEvents leading (drone)", "outbound LocomotionCommands"]
FUNCTION_OUTPUT = "Hit 21\n21\n#outOfRange"
HOST_FUNCTION_OUTPUT = "20\n-10\nDied @Unit:1"
SCHEMA_OUTPUT = "4 bytes: target 7, damage 25, critical True"
HANDLE_OUTPUT = "Alpha @Target:3"


def store_programs():
    """Group the store guide's GES blocks: a block starting with `module` begins a program."""
    programs = []
    for example in blocks("Stores.md", "ges"):
        if example.startswith("module ") or not programs:
            programs.append(example)
        else:
            programs[-1] += "\n" + example
    return programs


def store_output():
    """The host example's output: the last `text` block of the store guide."""
    return blocks("Stores.md", "text")[-1].strip()


def id_output():
    """The output of the example of an id of several values: the first `text` block of the handle guide."""
    return blocks("Handles.md", "text")[0].strip()


def registry_example(language):
    """The registry check of the schema guide, a whole program, and its output, the guide's last `text` block."""
    example = next(block for block in blocks("Schemas.md", language) if "heckExtensions(" in block)
    return example, blocks("Schemas.md", "text")[-1].strip()


def function_example(name, language, call="GesFunctionCaller("):
    """The whole program of an embedding guide that calls an exported function."""
    return next(block for block in blocks(name, language) if call in block)


def declared_example(name, language, builder):
    """The introductory example, compiled as the guide declares its messages: its builder statement becomes the one of that section."""
    example = function_example(name, language, builder)
    start = example.index(builder)
    end = re.search(r"\.[Cc]ompile\(\);?\n", example).end()
    source = re.search(r'"""\n(.*?)"""', example, re.DOTALL)[1]
    declared = function_example(name, language, '"inbound Calculate"').replace('System.IO.File.ReadAllText("contract.gess")', "contract")
    keyword, semicolon = ("var", ";") if language == "csharp" else ("let", "")
    # The text literals end at the indentation of their closing quotes, as in the example.
    indented = "".join("        " + line + "\n" for line in blocks(name, "gess")[0].splitlines())
    literals = "".join(f'{keyword} {variable} = """\n{text}"""{semicolon}\n' for variable, text in (("contract", indented + "        "), ("source", source)))
    return example[:start] + literals + declared + example[end:]


def blocks(name, language):
    source = (ROOT / "docs/guide" / name).read_text()
    return re.findall(r"^```" + language + r"\n(.*?)^```", source, re.MULTILINE | re.DOTALL)


def run(arguments, directory=ROOT):
    result = subprocess.run(arguments, cwd=directory, text=True, capture_output=True, timeout=900)
    if result.returncode:
        raise RuntimeError(f"{arguments!r}\n{result.stdout}\n{result.stderr}")
    return result.stdout.strip()


def csharp():
    directory = OUTPUT / "csharp"
    directory.mkdir(parents=True, exist_ok=True)
    references = "\n".join(
        f'<ProjectReference Include="{escape(str(ROOT / "implementation/csharp" / module / "src" / (module + ".csproj")))}" />'
        for module in ("GameEventScript.Runtime", "GameEventScript.Compiler", "GameEventScript.CSharpBridge")
    )
    (directory / "GuideExample.csproj").write_text(f'''<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><LangVersion>12</LangVersion></PropertyGroup>
<ItemGroup>{references}</ItemGroup></Project>
''')
    (directory / "Program.cs").write_text(blocks("CSharp.md", "csharp")[0])
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")]) != "42":
        raise RuntimeError("C# guide did not print 42.")
    (directory / "Program.cs").write_text(declared_example("CSharp.md", "csharp", "var program = new GesProgramBuilder()"))
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")]) != "42":
        raise RuntimeError("C# guide with declared messages did not print 42.")
    (directory / "Program.cs").write_text(function_example("CSharp.md", "csharp"))
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if (actual := run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")])) != FUNCTION_OUTPUT:
        raise RuntimeError(f"C# function calls did not produce the documented output but {actual}")
    (directory / "Program.cs").write_text(function_example("CSharp.md", "csharp", ".PrepareFunction("))
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if (actual := run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")])) != HOST_FUNCTION_OUTPUT:
        raise RuntimeError(f"C# function calls through a host did not produce the documented output but {actual}")

    bridge_examples = blocks(ROOT / "implementation/csharp/GameEventScript.CSharpBridge/README.md", "csharp")
    bridge_source = bridge_examples[0].replace(
        ".WithExternalTypeRegistry(registry)",
        ".WithExternalTypeRegistry(registry)\n    .WithExtensionRegistry(GesBridgeExtensionRegistry.Create(typeof(CombatFunctions)))",
    )
    (directory / "Program.cs").write_text(bridge_source + "\n" + bridge_examples[1])
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")]) != "Energy: 100, near wall: True":
        raise RuntimeError("C# bridge attributes did not produce the documented output.")

    tool = ROOT / "implementation/csharp/GameEventScript.Tool/src/GameEventScript.Tool.csproj"
    run(["dotnet", "build", str(tool), "--configuration", "Release", "--nologo"])
    # A string is the expected Main output. CHECK compiles definitions without Main.
    # IMPORTS checks a source against IMPORT_SCHEMAS. FRAGMENTS evaluates each `expression // result` line against its comment.
    expectations = ["Damage: 42", "42\n42", "gold 8", "no weapon: #unarmed #civil\narmed: false, with bare hands", CHECK, "8 4 1", "Damage: 120",
                    "Due 2026-12-16, week 51, remind on 2026-12-13, meeting at 2026-12-16T08:30Z", CHECK, "Hello, player", "Energy: 100000W", "No player supplied",
                    "[20, 60, 40]\nTotal: 60", "160, 60", CHECK, "clubs 7\nclubs A\nhearts 7\nhearts A", CHECK, IMPORTS, CHECK, CHECK,
                    "Ready", FRAGMENTS]
    examples = blocks("Language.md", "ges")
    if len(examples) != len(expectations):
        raise RuntimeError("Update the expected outputs when adding language examples.")
    ges = ["dotnet", "run", "--project", str(tool), "--configuration", "Release", "--no-build", "--"]
    for index, (example, expected) in enumerate(zip(examples, expectations)):
        source = OUTPUT / f"language-{index + 1}.ges"
        if expected is CHECK:
            source.write_text(example)
            run(ges + ["check", str(source)])
            continue
        if expected is IMPORTS:
            source.write_text(example)
            schemas = []
            for number, text in enumerate(IMPORT_SCHEMAS):
                (OUTPUT / f"imports-{number + 1}.gess").write_text(text)
                schemas += ["--schema", str(OUTPUT / f"imports-{number + 1}.gess")]
            run(ges + ["check", str(source), "--import", "@Target"] + schemas + [part for entry in IMPORT_OPEN for part in ("--open", entry)])
            continue
        if expected is FRAGMENTS:
            lines = [line.split("//", 1) for line in example.splitlines() if line.strip()]
            example = "on Main(args) {\n" + "".join(f"    emit ConsoleOut({code.strip()})\n" for code, _ in lines) + "}\n"
            expected = "\n".join(comment.strip().strip("'") for _, comment in lines)
        source.write_text(example)
        actual = run(ges + ["run", str(source), "--quiet"])
        if actual != expected:
            raise RuntimeError(f"Language example {index + 1}: expected {expected!r}, got {actual!r}")
    schema_example = blocks("Schemas.md", "csharp")[0]
    (directory / "Program.cs").write_text(schema_example)
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")]) != SCHEMA_OUTPUT:
        raise RuntimeError("C# schema guide did not produce the documented output.")
    registry_check, expected = registry_example("csharp")
    (directory / "Program.cs").write_text(registry_check)
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if (actual := run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")])) != expected:
        raise RuntimeError(f"C# registry check did not produce the documented output but {actual}")
    for index, example in enumerate(blocks("Schemas.md", "gess")):
        source = OUTPUT / f"schema-{index + 1}.gess"
        source.write_text(example)
        run(ges + ["schema", "check", str(source)])
    (directory / "Program.cs").write_text(blocks("Handles.md", "csharp")[0])
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")]) != HANDLE_OUTPUT:
        raise RuntimeError("C# handle guide did not produce the documented output.")
    (directory / "Program.cs").write_text(blocks("Handles.md", "csharp")[1])
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if (actual := run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")])) != id_output():
        raise RuntimeError(f"C# id guide did not produce the documented output but {actual}")
    ids = OUTPUT / "handle-ids.gess"
    ids.write_text(blocks("Handles.md", "gess")[2])
    run(ges + ["schema", "check", str(ids)])
    store = OUTPUT / "handles.gess"
    store.write_text(blocks("Handles.md", "gess")[0])
    run(ges + ["schema", "check", str(store)])
    for index, example in enumerate(blocks("Handles.md", "ges")):
        source = OUTPUT / f"handles-{index + 1}.ges"
        source.write_text(example)
        run(ges + ["check", str(source), "--schema", str(store)])
    # Store guide: programs with Main print the next `text` block; the others compile against its schemas.
    designs = []
    for index, example in enumerate(blocks("Stores.md", "gess")):
        design = OUTPUT / f"stores-{index + 1}.gess"
        design.write_text(example)
        run(ges + ["schema", "check", str(design)])
        designs += ["--schema", str(design)]
    outputs = iter(blocks("Stores.md", "text"))
    for index, example in enumerate(store_programs()):
        source = OUTPUT / f"stores-{index + 1}.ges"
        source.write_text(example)
        if "on Main(" not in example:
            run(ges + ["check", str(source)] + designs)
            continue
        expected = next(outputs).strip()
        actual = run(ges + ["run", str(source), "--quiet"])
        if actual != expected:
            raise RuntimeError(f"Store example {index + 1}: expected {expected!r}, got {actual!r}")
        if index == 0:
            document = OUTPUT / "stores.gesd"
            document.write_text(blocks("Stores.md", "gesd")[0])
            run(ges + ["document", "check", str(document), "--program", str(source)])
    (directory / "Program.cs").write_text(blocks("Stores.md", "csharp")[0])
    run(["dotnet", "build", str(directory / "GuideExample.csproj"), "--configuration", "Release", "--nologo"])
    if run(["dotnet", str(directory / "bin/Release/net8.0/GuideExample.dll")]) != store_output():
        raise RuntimeError("C# store guide did not produce the documented output.")
    print(f"C# embedding, bridge annotations, {len(examples)} language examples, the schema, handle and store guides passed.")


def swift():
    directory = OUTPUT / "swift"
    source = directory / "Sources/GesExample"
    source.mkdir(parents=True, exist_ok=True)
    examples = blocks("Swift.md", "swift")
    # Consume the current root distribution rather than an unrelated published tag.
    manifest = examples[0].replace(
        '.package(url: "https://github.com/schloepke/GameEventScript.git", exact: "<release-version>")',
        '.package(path: "' + str(ROOT).replace('\\', '\\\\').replace('"', '\\"') + '")',
    )
    (directory / "Package.swift").write_text(manifest)
    annotations = function_example("Swift.md", "swift", "@GesType")
    (source / "main.swift").write_text(examples[1] + "\n" + annotations)
    scratch = OUTPUT / "swift-build"
    run(["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
         "--disable-build-manifest-caching", "--configuration", "release"])
    if run([str(scratch / "release/GesExample")]) != "42":
        raise RuntimeError("Swift guide did not print 42.")
    (source / "main.swift").write_text(declared_example("Swift.md", "swift", "let program = try GesProgramBuilder()"))
    run(["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
         "--disable-build-manifest-caching", "--configuration", "release"])
    if run([str(scratch / "release/GesExample")]) != "42":
        raise RuntimeError("Swift guide with declared messages did not print 42.")
    (source / "main.swift").write_text(function_example("Swift.md", "swift"))
    run(["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
         "--disable-build-manifest-caching", "--configuration", "release"])
    if (actual := run([str(scratch / "release/GesExample")])) != FUNCTION_OUTPUT:
        raise RuntimeError(f"Swift function calls did not produce the documented output but {actual}")
    (source / "main.swift").write_text(function_example("Swift.md", "swift", ".prepareFunction("))
    run(["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
         "--disable-build-manifest-caching", "--configuration", "release"])
    if (actual := run([str(scratch / "release/GesExample")])) != HOST_FUNCTION_OUTPUT:
        raise RuntimeError(f"Swift function calls through a host did not produce the documented output but {actual}")
    (source / "main.swift").write_text(blocks("Schemas.md", "swift")[0])
    run(["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
         "--disable-build-manifest-caching", "--configuration", "release"])
    if run([str(scratch / "release/GesExample")]) != SCHEMA_OUTPUT.replace("True", "true"):
        raise RuntimeError("Swift schema guide did not produce the documented output.")
    registry_check, expected = registry_example("swift")
    (source / "main.swift").write_text(registry_check)
    run(["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
         "--disable-build-manifest-caching", "--configuration", "release"])
    # Swift prints the kinds in lowercase, as the guide notes.
    if (actual := run([str(scratch / "release/GesExample")])) != expected.replace("Missing", "missing").replace("Undeclared", "undeclared"):
        raise RuntimeError(f"Swift registry check did not produce the documented output but {actual}")
    (source / "main.swift").write_text(blocks("Handles.md", "swift")[0])
    run(["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
         "--disable-build-manifest-caching", "--configuration", "release"])
    if run([str(scratch / "release/GesExample")]) != HANDLE_OUTPUT:
        raise RuntimeError("Swift handle guide did not produce the documented output.")
    (source / "main.swift").write_text(blocks("Handles.md", "swift")[1])
    run(["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
         "--disable-build-manifest-caching", "--configuration", "release"])
    if (actual := run([str(scratch / "release/GesExample")])) != id_output():
        raise RuntimeError(f"Swift id guide did not produce the documented output but {actual}")
    (source / "main.swift").write_text(blocks("Stores.md", "swift")[0])
    run(["swift", "build", "--package-path", str(directory), "--scratch-path", str(scratch),
         "--disable-build-manifest-caching", "--configuration", "release"])
    # Swift prints the status symbol with its `#`, as the guide notes.
    if run([str(scratch / "release/GesExample")]) != store_output().replace(", applied", ", #applied"):
        raise RuntimeError("Swift store guide did not produce the documented output.")
    print("Swift embedding, annotation, schema, handle and store guide examples passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--language", choices=("csharp", "swift", "all"), default="all")
    args = parser.parse_args()
    OUTPUT.mkdir(parents=True, exist_ok=True)
    if args.language in ("csharp", "all"):
        csharp()
    if args.language in ("swift", "all"):
        swift()
