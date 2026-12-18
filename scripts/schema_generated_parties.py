# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Generated schema code as the third and fourth party of the schema exchange.

Both CLIs generate C# and Swift code for the exchange's schemas. A C# and a Swift executable compile that code, and each
request runs through the generated type and through the interpreted path of its own port (`GesSchemaValues` and
`GesSchemaDelta`): an executable prints the generated result, or `mismatch` when the two paths differ in bytes, byte
counts, error codes, paths or, through `--values`, decoded values. The caller compares these lines with its oracle and the
two ports with each other. The Swift classes keep their exclusivity checks, so an overlapping access in generated code traps.
The C# CLI also generates TypeScript wire code, whose Node program joins as a further party: it has no interpreted path of
its own, so it prints the generated result, which the caller compares with its oracle and with the other ports.

Each build regenerates every source into a fresh work directory; the C# and Swift executables build in the reusable cache
beside it (`<work>-build`), which receives only the generated files whose bytes changed.
"""
from pathlib import Path
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'scripts'))
from verification_workspace import sync_build_inputs  # noqa: E402

CSHARP_CLI = ROOT / 'artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll'
SWIFT_CLI = ROOT / 'artifacts/swift/packages/debug/ges'
TYPESCRIPT_TOOLS = ROOT / 'implementation/typescript/node_modules/.bin'


def _generate(command, source, root, language, space):
    run = subprocess.run([*command, 'schema', 'generate', source.name, '--root', root, '--language', language, '--namespace', space, '--values', '--checked-exclusivity'],
                         cwd=source.parent, capture_output=True, check=False)
    if run.returncode != 0:
        raise SystemExit(f'generate {root} {language}: {run.stderr.decode("utf-8", "replace")}')
    return run.stdout.decode('utf-8')


def _csharp_program(schemas):
    cases = []
    for index, (root, _) in enumerate(schemas):
        name = f'Gen.S{index}.{root}'
        cases.append(f'''            case "{root}":
            {{
                var bound = Bound[{index}];
                if (operation == "decode")
                {{
                    var record = new {name}();
                    string generated;
                    var bytes = "";
                    try
                    {{
                        generated = "ok " + record.Read(first, limit);
                        bytes = " " + Hex(record.ToBytes());
                    }}
                    catch (GesWireException error) {{ generated = Error(error); }}
                    string interpreted;
                    try
                    {{
                        var decoded = GesSchemaValues.Decode(bound, first, limit);
                        interpreted = "ok " + decoded.ByteCount;
                        if (generated == interpreted && !record.ToGesValue().Equals(decoded.Value)) interpreted = "another value";
                    }}
                    catch (GesWireException error) {{ interpreted = Error(error); }}
                    return generated == interpreted ? generated + bytes : "mismatch " + generated + " | " + interpreted;
                }}

                var baseline = new {name}();
                baseline.Read(second);
                var buffer = new byte[bound.MaxByteCount];
                if (operation == "delta")
                {{
                    var record = new {name}();
                    string generated;
                    try {{ generated = "ok " + record.ReadDelta(first, baseline, limit) + " " + Hex(record.ToBytes()); }} catch (GesWireException error) {{ generated = Error(error); }}
                    string interpreted;
                    try
                    {{
                        var decoded = GesSchemaDelta.Decode(bound, first, second, buffer, limit);
                        interpreted = "ok " + decoded.DeltaByteCount + " " + Hex(buffer.AsSpan(0, decoded.ByteCount));
                    }}
                    catch (GesWireException error) {{ interpreted = Error(error); }}
                    return generated == interpreted ? generated : "mismatch " + generated + " | " + interpreted;
                }}

                var source = new {name}();
                source.Read(first);
                var delta = Hex(source.ToDeltaBytes(baseline));
                var reference = Hex(buffer.AsSpan(0, GesSchemaDelta.Encode(bound, first, second, buffer)));
                return delta == reference ? "ok " + delta : "mismatch " + delta + " | " + reference;
            }}''')
    sources = ', '.join(f'"{path}"' for _, path in schemas)
    roots = ', '.join(f'"{root}"' for root, _ in schemas)
    return f'''using System;
using System.IO;
using GameEventScript.Api;

internal static class Harness
{{
    private static readonly string[] Sources = {{ {sources} }};
    private static readonly string[] Roots = {{ {roots} }};
    private static readonly GesBoundSchema[] Bound = Array.ConvertAll(Roots, root => GesSchemaSet.Parse(File.ReadAllText(Sources[Array.IndexOf(Roots, root)])).Schema(root).Bind(new GesSchemaParameters()));

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    private static string Error(GesWireException error) => "error " + error.Code + " " + error.Path;

    private static string Run(string root, string operation, byte[] first, byte[] second, long limit)
    {{
        switch (root)
        {{
{chr(10).join(cases)}
            default: throw new ArgumentException(root);
        }}
    }}

    private static byte[] Bytes(string text) => Convert.FromHexString(text == "." ? "" : text);

    private static void Main()
    {{
        string? line;
        while ((line = Console.ReadLine()) != null)
        {{
            var parts = line.Split(' ');
            Console.WriteLine(Run(parts[0], parts[1], Bytes(parts[2]), Bytes(parts[3]), parts[4] == "-" ? long.MaxValue : long.Parse(parts[4])));
        }}
    }}
}}
'''


def _swift_program(schemas, classes):
    cases = []
    for index, (root, _) in enumerate(schemas):
        name = f'S{index}.{root}'
        binding = 'let' if classes[root] else 'var'
        cases.append(f'''    case "{root}":
        let bound = boundSchemas[{index}]
        if operation == "decode" {{
            {binding} record = {name}()
            var generated: String
            var bytes = ""
            do {{
                generated = "ok \\(try record.read(from: first, byteLimit: limit))"
                bytes = " " + hex(try record.encoded())
            }} catch {{ generated = failure(error) }}
            var interpreted: String
            do {{
                let decoded = try GesSchemaValues.decode(bound, first, byteLimit: limit)
                interpreted = "ok \\(decoded.byteCount)"
                if generated == interpreted, try record.toGesValue() != decoded.value {{ interpreted = "another value" }}
            }} catch {{ interpreted = failure(error) }}
            return generated == interpreted ? generated + bytes : "mismatch " + generated + " | " + interpreted
        }}
        {binding} baseline = {name}()
        try baseline.read(from: second)
        if operation == "delta" {{
            {binding} record = {name}()
            var generated: String
            do {{ generated = "ok \\(try record.readDelta(from: first, against: baseline, byteLimit: limit)) " + hex(try record.encoded()) }} catch {{ generated = failure(error) }}
            var interpreted: String
            do {{
                let target = UnsafeMutableRawBufferPointer.allocate(byteCount: max(bound.maxByteCount, 1), alignment: 8)
                defer {{ target.deallocate() }}
                let decoded = try first.withUnsafeBytes {{ delta in try second.withUnsafeBytes {{ held in try GesSchemaDelta.decode(bound, delta: delta, baseline: held, into: target, byteLimit: limit) }} }}
                interpreted = "ok \\(decoded.deltaByteCount) " + hex(Array(target[0..<decoded.byteCount]))
            }} catch {{ interpreted = failure(error) }}
            return generated == interpreted ? generated : "mismatch " + generated + " | " + interpreted
        }}
        {binding} source = {name}()
        try source.read(from: first)
        let bytes = hex(try source.deltaEncoded(against: baseline))
        let target = UnsafeMutableRawBufferPointer.allocate(byteCount: max(bound.maxByteCount, 1), alignment: 8)
        defer {{ target.deallocate() }}
        let count = try first.withUnsafeBytes {{ record in try second.withUnsafeBytes {{ held in try GesSchemaDelta.encode(bound, record: record, baseline: held, into: target) }} }}
        let reference = hex(Array(target[0..<count]))
        return bytes == reference ? "ok " + bytes : "mismatch " + bytes + " | " + reference''')
    sources = ', '.join(f'"{path}"' for _, path in schemas)
    roots = ', '.join(f'"{root}"' for root, _ in schemas)
    return f'''import Foundation
import GameEventScriptRuntime

let sourcePaths = [{sources}]
let boundSchemas = try zip(sourcePaths, [{roots}]).map {{ path, root in
    try GesSchemaSet(parsing: String(contentsOfFile: path, encoding: .utf8)).schema(root).bind()
}}

func hex(_ bytes: [UInt8]) -> String {{ bytes.map {{ ($0 < 16 ? "0" : "") + String($0, radix: 16) }}.joined() }}

func failure(_ error: any Error) -> String {{
    guard let error = error as? GesWireError else {{ return "unexpected \\(error)" }}
    return "error \\(error.code) \\(error.path)"
}}

func bytes(_ text: Substring) -> [UInt8] {{
    if text == "." {{ return [] }}
    var result: [UInt8] = []
    var index = text.startIndex
    while index < text.endIndex {{
        let next = text.index(index, offsetBy: 2)
        result.append(UInt8(text[index..<next], radix: 16)!)
        index = next
    }}
    return result
}}

func run(_ root: Substring, _ operation: Substring, _ first: [UInt8], _ second: [UInt8], _ limit: Int) throws -> String {{
    switch root {{
{chr(10).join(cases)}
    default:
        fatalError(String(root))
    }}
}}

while let line = readLine() {{
    let parts = line.split(separator: " ", omittingEmptySubsequences: false)
    print(try run(parts[0], parts[1], bytes(parts[2]), bytes(parts[3]), parts[4] == "-" ? Int.max : Int(parts[4])!))
}}
'''


def _typescript_program(schemas):
    cases = []
    for index, (root, _) in enumerate(schemas):
        cases.append(f'''        case "{root}": {{
            const record = new S{index}.{root}();
            if (operation === "decode") return "ok " + record.read(first, limit) + " " + hex(record.encoded());
            const baseline = new S{index}.{root}();
            baseline.read(second);
            if (operation === "delta") return "ok " + record.readDelta(first, baseline, limit) + " " + hex(record.encoded());
            record.read(first);
            return "ok " + hex(record.deltaEncoded(baseline));
        }}''')
    imports = '\n'.join(f'import * as S{index} from "./S{index}.js";' for index in range(len(schemas)))
    return f'''import {{ readFileSync }} from "node:fs";
import {{ GesWireError }} from "@gameeventscript/runtime";
{imports}

function hex(bytes: Uint8Array): string {{
    return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
}}

function bytes(text: string): Uint8Array {{
    const result = new Uint8Array(text === "." ? 0 : text.length / 2);
    for (let index = 0; index < result.length; index++) result[index] = parseInt(text.substring(2 * index, 2 * index + 2), 16);
    return result;
}}

function run(root: string, operation: string, first: Uint8Array, second: Uint8Array, limit: number): string {{
    switch (root) {{
{chr(10).join(cases)}
        default:
            throw new Error(root);
    }}
}}

for (const line of readFileSync(0, "utf8").split("\\n")) {{
    if (line.length === 0) continue;
    const parts = line.split(" ");
    try {{
        console.log(run(parts[0]!, parts[1]!, bytes(parts[2]!), bytes(parts[3]!), parts[4] === "-" ? Number.MAX_SAFE_INTEGER : Number(parts[4])));
    }} catch (error) {{
        if (!(error instanceof GesWireError)) throw error;
        console.log("error " + error.code + " " + error.path);
    }}
}}
'''


def _typescript_build(work, schemas):
    """Generates TypeScript wire code with the C# CLI and bundles the Node program; returns its command."""
    directory = work / 'typescript'
    directory.mkdir(parents=True)
    for index, (root, path) in enumerate(schemas):
        source = Path(path)
        run = subprocess.run(['dotnet', str(CSHARP_CLI), 'schema', 'generate', source.name, '--root', root, '--language', 'typescript'], cwd=source.parent, capture_output=True, check=False)
        if run.returncode != 0:
            raise SystemExit(f'generate {root} typescript: {run.stderr.decode("utf-8", "replace")}')
        (directory / f'S{index}.ts').write_text(run.stdout.decode('utf-8'), encoding='utf-8')
    (directory / 'Harness.ts').write_text(_typescript_program(schemas), encoding='utf-8')
    (directory / 'node.d.ts').write_text('declare module "node:fs" {\n    export function readFileSync(file: number, encoding: "utf8"): string;\n}\n'
                                         'declare const console: { log(text: string): void };\n', encoding='utf-8')
    packages = ROOT / 'implementation/typescript/packages'
    (directory / 'package.json').write_text('{"type": "module"}\n', encoding='utf-8')
    (directory / 'tsconfig.json').write_text(f'''{{
  "extends": "{ROOT / 'implementation/typescript/tsconfig.base.json'}",
  "compilerOptions": {{
    "composite": false,
    "declaration": false,
    "sourceMap": false,
    "noEmit": true,
    "paths": {{
      "@gameeventscript/runtime": ["{packages / 'runtime/src/index.ts'}"],
      "@gameeventscript/network": ["{packages / 'network/src/index.ts'}"]
    }}
  }},
  "include": ["**/*.ts"]
}}
''', encoding='utf-8')
    bundle = work / 'typescript-bin/harness.mjs'
    for command in ([str(TYPESCRIPT_TOOLS / 'tsc'), '-p', str(directory)],
                    [str(TYPESCRIPT_TOOLS / 'esbuild'), str(directory / 'Harness.ts'), '--bundle', '--platform=node', '--format=esm', f'--tsconfig={directory / "tsconfig.json"}',
                     '--log-level=warning', f'--outfile={bundle}']):
        result = subprocess.run(command, capture_output=True, check=False)
        if result.returncode != 0:
            lines = result.stdout.decode('utf-8', 'replace').splitlines() + result.stderr.decode('utf-8', 'replace').splitlines()
            raise SystemExit('\n'.join(dict.fromkeys(line for line in lines if 'error' in line)) or f'{command[0]} build failed')
    return ['node', str(bundle)]


def build(work, schemas):
    """Generates the schemas with both CLIs, checks that they write identical text and builds both executables. `schemas`
    lists (root, source text); returns the commands of the C# and the Swift executable, and of the TypeScript program where
    the TypeScript workspace is installed."""
    if work.exists():
        shutil.rmtree(work)
    csharp, swift = work / 'csharp', work / 'swift/Sources/Generated'
    csharp.mkdir(parents=True)
    swift.mkdir(parents=True)
    listed = []
    classes = {}
    for index, (root, text) in enumerate(schemas):
        source = work / f'S{index}.gess'
        source.write_text(text, encoding='utf-8')
        listed.append((root, str(source)))
        for language, target, space in (('csharp', csharp / f'S{index}.g.cs', f'Gen.S{index}'), ('swift', swift / f'S{index}.swift', f'S{index}')):
            code = _generate(['dotnet', str(CSHARP_CLI)], source, root, language, space)
            if code != _generate([str(SWIFT_CLI)], source, root, language, space):
                raise SystemExit(f'The CLIs generate different {language} code for {root}.')
            target.write_text(code, encoding='utf-8')
            if language == 'swift':
                classes[root] = f'final class {root} {{' in code
    (csharp / 'Harness.cs').write_text(_csharp_program(listed), encoding='utf-8')
    (csharp / 'Harness.csproj').write_text(f'''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <LangVersion>9</LangVersion>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{ROOT / 'implementation/csharp/GameEventScript.Runtime/src/GameEventScript.Runtime.csproj'}" />
  </ItemGroup>
</Project>
''', encoding='utf-8')
    (swift / 'main.swift').write_text(_swift_program(listed, classes), encoding='utf-8')
    (work / 'swift/Package.swift').write_text(f'''// swift-tools-version: 6.1
import PackageDescription

let package = Package(
    name: "Generated",
    platforms: [.macOS("10.15.4")],
    dependencies: [.package(path: "{ROOT / 'implementation/swift/GameEventScriptRuntime'}")],
    targets: [
        .executableTarget(
            name: "Generated",
            dependencies: [.product(name: "GameEventScriptRuntime", package: "GameEventScriptRuntime")],
            swiftSettings: [.unsafeFlags(["-warnings-as-errors"])]
        )
    ]
)
''', encoding='utf-8')
    cache = work.with_name(work.name + '-build')
    sync_build_inputs(work / 'csharp', cache / 'csharp')
    sync_build_inputs(work / 'swift', cache / 'swift', keep=['.build'])
    for command in (['dotnet', 'build', str(cache / 'csharp'), '-c', 'Release', '--artifacts-path', str(cache / 'csharp-artifacts'), '-nologo'],
                    ['swift', 'build', '-c', 'release', '--package-path', str(cache / 'swift'), '--disable-build-manifest-caching']):
        result = subprocess.run(command, capture_output=True, check=False)
        if result.returncode != 0:
            lines = result.stdout.decode('utf-8', 'replace').splitlines() + result.stderr.decode('utf-8', 'replace').splitlines()
            raise SystemExit('\n'.join(dict.fromkeys(line for line in lines if 'error' in line)) or f'{command[0]} build failed')
    commands = {'C#': ['dotnet', str(cache / 'csharp-artifacts/bin/Harness/release/Harness.dll')], 'Swift': [str(cache / 'swift/.build/release/Generated')]}
    if (TYPESCRIPT_TOOLS / 'tsc').exists():
        commands['TypeScript'] = _typescript_build(work, listed)
    return commands


def run(commands, requests):
    """Runs every request, a tuple (root, operation, first, second, limit), in both executables; returns the lines per port."""
    text = ''.join(f'{root} {operation} {first or "."} {second or "."} {"-" if limit is None else limit}\n' for root, operation, first, second, limit in requests)
    results = {}
    for port, command in commands.items():
        output = subprocess.run(command, input=text.encode(), capture_output=True, check=True, timeout=600).stdout.decode().splitlines()
        if len(output) != len(requests):
            raise SystemExit(f'{port}: {len(output)} results for {len(requests)} requests')
        results[port] = output
    return results
