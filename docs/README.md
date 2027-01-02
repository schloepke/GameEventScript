<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Game Event Script documentation

This directory is the canonical entry point for Game Event Script documentation. It separates normative, language-neutral contracts from non-normative learning material.

The project is distributed under the [Apache License 2.0](../LICENSE). The
repository header, attribution, and file-exclusion rules are defined by the
[licensing policy](../LICENSING.md); that policy is operational rather than part
of the language specification.

## Normative specification

Version notes such as **Since: 0.1.0** and **Since: Unreleased** are informative
availability hints, not additional language rules or a compatibility matrix.
A note below a document title identifies its baseline; a more specific feature
note takes precedence. A qualified note applies only to the feature it names.
The version refers to the behavior currently described, not necessarily the
first appearance of a similarly named feature. When behavior changes, update
the note to the new release rather than retaining old behavior here.
**Unreleased** requires a matching development build. Release history and
migration details belong in the [changelog](../CHANGELOG.md).

Every contract area has exactly one owning document. Other documents link to that owner instead of restating its rules.

| Contract area | Owning document | Responsibility | Status |
| --- | --- | --- | --- |
| Language | [Language](../specs/Language.md) | Lexical grammar, syntax, static semantics, and language constructs | Normative |
| Syntax module | [Syntax](../specs/Syntax.md) | Lossless tokens, syntax tree, error nodes, roles, fragments, single-source validation, document reading and the linking of schema sets | Normative |
| Syntax highlighting | [Highlighting](../specs/SyntaxHighlighting.md) | Optional editor/terminal categories and diagnostics for GES, GESA and GES documents | Normative |
| Public API | [Public API](../specs/PublicApi.md) | Language-neutral API responsibilities and per-language mappings | Normative |
| Product JSON | [Message format](../specs/MessageFormat.md) | Optional versioned message/value transport and external snapshots | Normative |
| GES documents | [Documents](../specs/Documents.md) | `.gesd` data files: schema header, strict reading, error positions and printing | Normative |
| GES schemas | [Schemas](../specs/Schemas.md) | `.gess` data formats, compact binary encoding and canonical hash | Normative |
| GES build files | [Build](../specs/Build.md) | `:GesBuild` build documents, running them with `ges build` and `ges launch`, and the built-in schemas of the CLIs | Normative |
| Layout of sources | [Layout](../specs/Layout.md) | How `ges format` and editors lay out scripts, schemas and documents, and the settings in `.editorconfig` | Normative |
| Language server | [Language server](../specs/LanguageServer.md) | How `dotnet ges lsp` finds the build of a file, which findings it shows, and its protocol | Normative |
| GES network | [Network](../specs/Network.md) | `network` declarations, sessions, packets, frames, limits and transports | Normative |
| Host runtime | [Host runtime](../specs/HostRuntime.md) | Host lifecycle, dispatch, execution, context, and outbound behavior | Normative |
| Program model | [Program model](../specs/ProgramModel.md) | Immutable transport data, ownership, validation, and linking boundary | Normative |
| Bytecode | [Bytecode](../specs/Bytecode.md) | Instruction model, opcode semantics, operands, and control flow | Normative |
| Binary format | [Binary format](../specs/BinaryFormat.md) | `.gesb` container, segments, encoding, retention, and decoding | Normative |
| Assembler format | [Assembler format](../specs/AssemblerFormat.md) | Human-readable `.gesa` dump syntax and presentation metadata | Normative |
| Inline assembly | [Inline assembly](../specs/InlineAssembly.md) | Syntax, operand forms, register scopes, and safety rules | Normative |
| Diagnostics | [Diagnostics](../specs/Diagnostics.md) | Stable phases, codes, locations, and propagation rules | Normative |
| Text semantics | [Text](../specs/Semantics/Text.md) | Unicode, source text, names, ordering, scalar operations, data formatting, and literal recognition | Normative |
| Number semantics | [Numbers](../specs/Semantics/Numbers.md) | Integer, Binary64, units, arithmetic, conversion, and equality | Normative |
| Date and time semantics | [Time](../specs/Semantics/Time.md) | Instants, dates, times, weeks, months and Durations: text forms, constructors, parts, offsets, arithmetic and comparison | Normative |
| Determinism | [Determinism](../specs/Semantics/Determinism.md) | Randomness, iteration, stable ordering, and deterministic dispatch | Normative |
| Conformance Markdown | [Markdown format](../specs/Conformance/MarkdownFormat.md) | Portable suite authoring syntax and normalized test model | Normative |
| Conformance runner | [Runner](../specs/Conformance/Runner.md) | Capabilities, execution, results, reports, and received updates | Normative |
| Independent runner protocol | [Python runner](../specs/Conformance/PythonRunner.md) | Standalone runner and internal implementation adapters | Normative |
| Conformance environment | [Environment](../specs/Conformance/Environment.md) | Fixed extensions, external types, sinks, observers, and resources | Normative |
| Conformance coverage | [Coverage](../specs/Conformance/Coverage.md) | Stable mapping from portable behavior to executable case IDs | Normative |
| Cross-language acceptance | [Cross-language acceptance](../specs/Conformance/CrossLanguageAcceptance.md) | Corpus identity and acceptance criteria for language ports | Normative |

All specification documents in the table are normative.

## Generated API references

- [C# API reference](guide/api/CSharp.md): public assemblies and XML documentation.
- [Swift API reference](guide/api/Swift.md): public symbol graphs and DocC documentation.

These describe the development checkout and show their source revision. They
complement the portable specification with concrete language APIs.

## Non-normative guides

Guides explain usage and may simplify presentation. The linked normative specification defines exact behavior.

| Guide | Purpose |
| --- | --- |
| [Learn Game Event Script](guide/Language.md) | Introduction to the language and its use in game rules. |
| [Guide index](guide/README.md) | Tutorials, explanations and learning examples. |
| [C# embedding](guide/CSharp.md) | Embed GES in a C# application. |
| [Swift embedding](guide/Swift.md) | Embed GES in a Swift application. |
| [Schemas](guide/Schemas.md) | Describe data formats step by step, encode them compactly and check documents. |
| [Network](guide/Network.md) | Connect a client and a server and exchange schema records over a session. |
| [Handles](guide/Handles.md) | Refer to host objects from scripts, resolve their state in C# and Swift, and write them in documents. |
| [Stores](guide/Stores.md) | Keep state in stores, change it with transactions and take change requests from other parties. |
| [Inline assembly](guide/InlineAssembly.md) | Write explicit instruction sequences inside GES source; [collection opcode measurements](guide/InlineAssemblyBenchmarks.md) show an exploratory use. |
| [Build files](guide/Build.md) | Write a project's generate, check and compile commands into `build.gesd`, run them with `ges build` and start a server and its client with `ges launch`. |
| [Editor setup](guide/Editors.md) | Show errors while you type in VS Code, Neovim, Sublime Text and other editors. |
| [Standalone CLI downloads](guide/distribution/Tools.md) | C# and Swift archives, installation, checksums and manual release workflow. |
| [Editor packages and syntax highlighting](../tools/editors/README.md) | Editor integrations and downloadable JSON and classic XML grammars for `.ges`, `.gesa`, `.gesd` and `.gess`. |
| [C# implementation](../implementation/csharp/README.md) | Library boundaries, solution, toolchain, build/test commands and Compiler/Runtime integration. |
| [C# bridge](../implementation/csharp/GameEventScript.CSharpBridge/README.md) | Attribute-based external types, extension functions and native callbacks. |
| [C# CLI](../implementation/csharp/GameEventScript.Tool/README.md) | `dotnet ges` and the interactive event console. |
| [C# distribution](guide/distribution/CSharp.md) | Local packages, DLL sets and release verification. |
| [Swift implementation](../implementation/swift/README.md) | Package boundaries, port coverage, local verification and the [Xcode workspace](../implementation/swift/README.md#xcode-workspace). |
| [Swift CLI](../implementation/swift/GameEventScriptTool/README.md) | `ges`, installation/update, the event console and native CLI verification. |
| [SwiftBridge](../implementation/swift/GameEventScriptSwiftBridge/README.md) | Native closures, value conversions, typed external bindings and the optional synchronized Host runner; depends only on Runtime. |
| [Swift performance](../implementation/swift/Performance.md) | Measured profile, instrumentation scope and baseline review workflow. |
| [TypeScript client](../implementation/typescript/README.md) | The browser and Node.js client packages `@gameeventscript/runtime` and `@gameeventscript/network` (development only, not published), their scope and verification. |
| [Port conventions](../implementation/PortConventions.md) | Shared C#/Swift/TypeScript naming, creation, layer and performance conventions. |
| [Package releases](guide/distribution/Packages.md) | Shared NuGet/SwiftPM release scope, Xcode consumption, publisher setup, [version policy](guide/distribution/Packages.md#version-policy) and [feature stability](guide/distribution/Packages.md#feature-stability). |
| [Platform support](guide/distribution/Platforms.md) | Toolchain requirements, actual CI coverage and evidence required for release claims. |
| [Performance release checks](guide/distribution/Performance.md) | Checked-in performance and allocation budgets and the evidence a release collects. |
| [Changelog](../CHANGELOG.md) | User-visible changes and migration guidance. |
| [0.4.0 closing review](development/Release040Review.md) | Recorded limitations and publication gates for release 0.4.0. |
| [Host data read performance](development/HostDataReadPerformance.md) | The Swift compute regression since 0.5.0, why the gates missed it, read costs per host data path and ordered proposals. |
| [Numeric text roundtrip gate](../conformance/cross-language/NumberTextRoundtrip.md) | Exact Number, Quantity and Percentage text exchange between C# and Swift. |
| [Date and time text roundtrip gate](../conformance/cross-language/TemporalTextRoundtrip.md) | Exact date and time text exchange between C# and Swift against an independent calendar oracle. |
| [Product JSON roundtrip gate](../conformance/cross-language/MessageJsonRoundtrip.md) | Ordered message/value interchange checked against independent Markdown oracles. |

The generated performance baseline matrix (`artifacts/conformance/PerformanceMatrix.md`)
lists every performance case with C# and Swift time/allocation references side by
side. Create or refresh both tables with
`ruby --disable-gems scripts/write-performance-matrix.rb`; the report stays under
`artifacts`, and the shared Markdown remains the source of truth.

## Documentation rules

- Normative documents describe only the current contract.
- A rule is defined once. Cross-cutting documents use explicit links to the owning document.
- C#, Swift, Kotlin, Go, Rust, C++, and Unity integrations may be idiomatic, but their observable behavior must satisfy the same language-neutral contracts.
- Work plans, backlogs, test inventories, generated reports, and editor bundles remain outside the normative specification tree.
- Public API names shown in a language mapping are not automatically language-neutral requirements unless the public API specification says so explicitly.
