<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# C# implementation

[Generated C# API reference](../../docs/guide/api/CSharp.md)


The C# implementation is the reference implementation for the shared,
language-neutral contracts. Runtime, Compiler and C# adapters are
separate libraries; the CLI and internal Conformance adapter are executables.

| Project / package | Responsibility | Dependencies |
| --- | --- | --- |
| [`GameEventScript.Runtime`](GameEventScript.Runtime) | Immutable values and Programs, `.gesb` codecs/validation, GESA dumping, Host, VM, random streams, extensions and external types, GES documents and schemas | Syntax |
| [`GameEventScript.Compiler`](GameEventScript.Compiler) | Binding of the Syntax tree, validation across sources, lowering, optimization, register allocation, immutable Programs and debug sections | Runtime and Syntax |
| [`GameEventScript.CSharpBridge`](GameEventScript.CSharpBridge) | Delegate adapters, Reflection/attribute bindings, CLR value conversion and optional automatic host pumping | Runtime |
| [`GameEventScript.Syntax`](GameEventScript.Syntax/README.md) | GES lexer, parser and single-source validator, document and schema readers, linking of schema sets, highlighting of whole documents with UTF-16 spans and ANSI rendering | .NET Standard library |
| [`GameEventScript.Generator`](GameEventScript.Generator/README.md) | Generation layout and typed C#, Swift and TypeScript code for `.gess` schemas, used at build time | Runtime and Syntax |
| `GameEventScript.Network` | Portable, synchronous network sessions over the routes of a `.gess` `network` declaration, with a deterministic simulated network | Runtime and Syntax |
| `GameEventScript.Network.Sockets` | TCP, WebSocket and UDP transports for Network sessions; background tasks move bytes only, the host drives the connection | Runtime, Syntax and Network; .NET 8 |
| [`GameEventScript.Conformance`](GameEventScript.Conformance/README.md) | Internal observation adapter for the independent Python runner | Runtime and Compiler |
| [`GameEventScript.Tool`](GameEventScript.Tool/README.md) / `dotnet ges` | Compile/check/run/dump/bench, `document`, `store`, `schema`, `build` and `launch` commands, interactive console, filesystem and terminal adapters | Runtime, Compiler, CSharpBridge, Syntax, Generator and PrettyPrompt |

Six libraries target **.NET Standard 2.1**; Network Sockets targets **.NET 8** and is not part
of the Unity DLL set. Runtime, CSharpBridge, Generator, Network and Network Sockets use
**C# 12**, Syntax and Compiler **C# 14**. Runtime and Compiler are synchronous,
fileless and independent of a test framework. CLR-specific adapters belong to
CSharpBridge. Runtime depends only on Syntax, and neither Runtime nor CSharpBridge
depends on Compiler, so a product executing precompiled
`.gesb` files can ship Runtime with optional C# adapters without shipping the
compiler or test infrastructure.

The public entry points use `GameEventScript.Api`; values use
`GameEventScript.Runtime.Values`. The compiler's builder also lives in
`GameEventScript.Api`, even though its assembly is separate. C# adapters use `GameEventScript.CSharpBridge`, the schema code generator `GameEventScript.Generator` and the network sessions `GameEventScript.Network` and `GameEventScript.Network.Sockets`. The internal Conformance adapter
is not a public library API.

## Module layout

Each module owns its production project in `src` and its native test project in
`tests`. The repository solution groups them by module, so a Runtime or Compiler
change and its implementation tests are visible together. Build or test one
module directly by passing its `.csproj` to `dotnet build` or `dotnet test`.

```text
implementation/csharp/
  GameEventScript.Runtime/         src/ + tests/
  GameEventScript.Compiler/        src/ + tests/ + worker/
  GameEventScript.CSharpBridge/    src/ + tests/
  GameEventScript.Syntax/          src/ + tests/
  GameEventScript.Generator/       src/ + tests/
  GameEventScript.Network/         src/ + tests/
  GameEventScript.Network.Sockets/ src/ + tests/
  GameEventScript.Tool/            src/ + tests/
  GameEventScript.Conformance/     adapter/ + fixtures/ + fixture-exporter/
  verification/                    Repository.Tests, consumers, package tool, test support
```

The internal C# Conformance adapter depends on Runtime and Compiler. The shared
Markdown corpus and portable fixtures stay in repository-level `conformance/`.
`verification/Tests.props` supplies common MSTest settings and linked helpers;
it contains no test cases. The nine test projects each discover their own tests
exactly once. Some native Runtime and Bridge tests use Compiler to build inputs;
these are test-only dependencies and do not change the product boundaries.

## Build and verify

### Solution and toolchain

Open [`GameEventScript.sln`](../../GameEventScript.sln) from the repository root
in an IDE supporting the repository's .NET SDK. The solution includes the
libraries, CLI, native tests and supporting verification projects.

Development uses the exact **.NET SDK 10.0.404** pinned in
[`global.json`](../../global.json). The tests and CLI target **.NET 8** and also
need its runtime installed. The SDK version does not change the libraries'
`.NET Standard 2.1` target.

The repository-wide verification entry point is `scripts/verify.sh fast|full|pr|ci`:
`fast` while working, `full` before every commit, `pr` adds the website build and
`ci` the release, packaging and Linux checks. The commands below check only the
C# port. Run them from the repository root; the scripts also resolve the
checkout correctly when invoked by absolute path from another directory:

| Command | Purpose |
| --- | --- |
| `./scripts/clean.sh [--dry-run] [--artifacts-only]` | Remove repository build outputs; preview with `--dry-run` ([scope](../../docs/guide/README.md#clean-build-outputs)) |
| `./scripts/build-csharp.sh` | Build the complete solution in Release |
| `./scripts/test-csharp.sh` | Run shared Conformance and native non-performance tests in the default Debug configuration |
| `./scripts/test-csharp-debug.sh` | Run the tests whose code checks itself only in Debug, built below `artifacts/csharp/debug-tests` |
| `./scripts/format-csharp.sh` | Verify solution formatting without modifying files |
| `./scripts/test-csharp-performance.sh` | Run Release allocation and elapsed-time gates; timing measurements require the matching calibrated profile |
| `./scripts/install-csharp-tool.sh` | Build the solution and install/update the global `dotnet ges` CLI |
| `./scripts/uninstall-csharp-tool.sh` | Remove the C# CLI installation; succeeds when already absent |
| `./scripts/pack-csharp.sh 0.1.0-rc1` | Build canonical NuGet and symbol packages for the seven public libraries |
| `./scripts/release-csharp-dry-run.sh 0.1.0-rc1` | Pack, stage DLL sets and verify artifact consumption without publishing |
| `./scripts/verify-csharp-reproducibility.sh 0.1.0-rc1` | Build packages independently twice and verify byte-identical results |

Normal library build and test intermediates use project-local `bin`/`obj`
directories. Packages, staged DLL sets, CLI build outputs and generated reports
stay under ignored `artifacts`. Handwritten C# follows
[`CodeStyle.md`](CodeStyle.md) and the root [`.editorconfig`](../../.editorconfig).
Public XML documentation and the approved API surface are checked by the build
and native tests.

### Conformance and native tests

For Release verification including the independent allocation gates:

```bash
dotnet test GameEventScript.sln \
  --configuration Release --filter "TestCategory!=Performance|TestCategory=Allocation"
```

Portable behavior is authored in the shared [Markdown corpus](../../conformance).
The independent Python runner evaluates observations from the internal C# adapter.
Run `sh scripts/test-csharp-conformance.sh` for correctness and managed allocations.
Each product module owns a separate native test project.
Native tests cover C# adapters, implementation details, public API boundaries,
CLI/process integration and measurements that require the CLR.

Performance is opt-in and always measured; no reference values are echoed.
Managed allocation checks use the `csharp-dotnet-release-managed` profile.
Elapsed-time benchmarks require their calibrated hardware/toolchain profile.
See the [test guide](verification/README.md) for measurement scope.

Reports are written below `artifacts/conformance/python`. Received Markdown is
explicitly generated with the Python runner's `received` command; it never
replaces approved references automatically. The shared
[CapabilityMatrix](../../conformance/cross-language/CapabilityMatrix.md) records
corpus identity and acceptance status across implementations.

## Use the CLI

Install or update from the checkout:

```bash
./scripts/install-csharp-tool.sh
dotnet ges --help
dotnet ges check game.ges
dotnet ges compile handlers.ges definitions.ges -o artifacts/game.gesb
dotnet ges dump artifacts/game.gesb
dotnet ges run artifacts/game.gesb --args 12 Hello 34
dotnet ges run --interactive --color
```

The package is `GameEventScript.Tool`; the installed executable is `dotnet-ges`,
invoked as **`dotnet ges`**. The global tool directory (normally
`$HOME/.dotnet/tools`) must be on `PATH`. The native Swift CLI is named `ges`, so
both implementations can be installed together.

Both installation and removal support `--tool-path DIRECTORY` for an isolated
installation. Run the installer again to update it, or
`./scripts/uninstall-csharp-tool.sh` to remove the global installation. For a
custom directory, use the same `--tool-path` when uninstalling.

By default, `run` drains initialization and sends `Main(args)` with a List of
Text values. `--interactive` selects the event console instead. Full command
syntax, scenarios, console handlers, multiline input and inspection commands
are documented in the [CLI guide](GameEventScript.Tool/README.md).

## Compile source text

For a local embedding, add a project reference to the compiler. Replace the
path with the checkout's location:

```xml
<ItemGroup>
  <ProjectReference Include="/path/to/GameEventScript/implementation/csharp/GameEventScript.Compiler/src/GameEventScript.Compiler.csproj" />
</ItemGroup>
```

Runtime is brought in transitively. The builder accepts source text and optional
diagnostic source names; file access remains with the embedding:

```csharp
using GameEventScript.Api;

var program = new GesProgramBuilder()
    .AddScript("""
        module example
        function double(_ value as :Number) be value + value
        on Start(value) { emit Done(value: double(value)) }
        """, "example.ges")
    .Compile();
byte[] bytes = program.Encode();
// The embedding can save bytes, or load program directly into a Host.
```

Repeated `AddScript` calls compile sources jointly. `Compile()` can be repeated;
previously returned Programs remain immutable. Debug symbols, source maps and
source archives are included by default. Use
`.WithDebugInfo(GesDebugInfoOptions.None)` for compact output,
`.WithProgramVersion(...)` to set the portable version, and
`.WithSchemas(...)` with `.WithImports(...)` for the external types, extensions, handle types and messages
of [schemas](../../specs/PublicApi.md#imports). Runtime bindings remain separate. `GesCompileException.Diagnostics` exposes stable
diagnostic codes and structured context, including source locations.

## Consume the Runtime

A product that receives precompiled Programs needs only the Runtime reference:

```xml
<ItemGroup>
  <ProjectReference Include="/path/to/GameEventScript/implementation/csharp/GameEventScript.Runtime/src/GameEventScript.Runtime.csproj" />
</ItemGroup>
```

The following example loads bytes supplied by the embedding, subscribes to
`Done(value)` and sends `Start(value)` to the program above. The native callback
prints `Done(value: 84)`:

```csharp
using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

static (GesStartResult Start, GesExecutionResult? Execution) Execute(byte[] bytes)
{
    var program = GameEventScriptProgram.Read(bytes);
    var host = GameEventScriptHost.CreateBuilder().WithRandomSeed(123).Build();
    var output = GesMessageSignature.Create("Done", ["value"]);
    var subscription = host.Subscribe(output, new Output());
    var instance = host.Load(program);
    try
    {
        var startup = host.Start();
        if (!host.IsReady) return (startup, null);

        host.Receive(GameEventScriptMessage.Create("Start", [
            new GesMessageArgument("value", GesValue.GesInteger(42))
        ]));
        return (startup, host.RunToCompletion());
    }
    finally
    {
        instance.Detach();
        subscription.Unsubscribe();
    }
}

sealed class Output : IGesNativeMessageHandler
{
    public void Handle(GameEventScriptMessage message, GesContext context)
    {
        // Console I/O belongs to this embedding callback, not Runtime.
        Console.WriteLine(message);
    }
}
```

Call `Execute(bytes)` and inspect the startup and execution results. The initial
flow is Build, Load all Programs, register native handlers, then Start. Start
initializes the group without draining its emitted messages. A later Load with initialization returns
an instance with a pending StartResult; ordinary pumping completes that init.
An init failure removes that instance and its pending deliveries while the host
remains ready. [Host runtime](../../specs/HostRuntime.md) defines the full startup and output rules.
`ExecuteFrame(opcodeBudget)` supports bounded stepping and resumption; a frame runs over its budget only to end a
`transaction` block, and its result reports what it executed. Retain
the Host and instance between frames when embedding it in a game loop. Dropping
an instance or subscription handle does not detach it; use `Detach()` or
`Unsubscribe()` explicitly. A Host is serial and requires one caller at a time.
The immutable Program can be reused in multiple independent Hosts.

Add `GameEventScript.CSharpBridge` when you need delegate handlers, CLR-backed
external types, attribute-based extensions or `GesBridgeHostRunner`
for synchronization and automatic pumping. It does not add a Compiler dependency.
The [public API specification](../../specs/PublicApi.md) documents the portable
contracts and C# mapping; [Host runtime](../../specs/HostRuntime.md) owns lifecycle,
ordering, execution limits and diagnostic behavior.

## Distribution

Runtime, Compiler, CSharpBridge, Syntax, Generator, Network and Network.Sockets are packaged independently with a shared
release version. Conformance stays internal. NuGet CLI tools (since 0.3.0) are
packaged separately as `GameEventScript.Tool` and `GameEventScript.Tool.Aot`;
see [CLI installation](../../docs/guide/distribution/Tools.md).
Local packages are written to
`artifacts/csharp/packages/<version>`; the release dry run also stages versioned DLL sets
below `artifacts/csharp/dll/<version>` for Syntax, Runtime, Compiler, Unity adapters and build-time generators.
XML documentation and portable symbols accompany the
assemblies. CLI packaging is handled separately by its installer.

Use the [C# distribution guide](../../docs/guide/distribution/CSharp.md) for local
NuGet consumption, direct DLL references, package validation, reproducibility
and the gated publication workflow. The dry run never publishes. The Unity DLL
set is checked with an external .NET consumer; validation in a real Unity project
remains deferred.

The [documentation index](../../docs/README.md) links the owning language-neutral
specifications. Deferred work is tracked only in [`BACKLOG.md`](../../BACKLOG.md).

## Explicit message JSON exchange

The Runtime provides explicit JSON members for optional product transport:
`message.ToJson()`/`GameEventScriptMessage.FromJson(json)` in C#, or
`message.json()`/`GameEventScriptMessage(json:)` in Swift; `GesValue` offers the
same pair for a standalone value. Decoding reconstructs immutable data and never runs Record or
native constructors. External objects export as typed Record snapshots. Local
Publish does not serialize; configure encoding explicitly at your I/O boundary.
The [message format](../../specs/MessageFormat.md) defines the envelope and errors.
