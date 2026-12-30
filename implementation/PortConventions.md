<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# C#, Swift and TypeScript port conventions

These conventions keep the C# and Swift ports structurally aligned, and the
TypeScript client subset named after them. `AGENTS.md` summarizes them;
`python3 scripts/verify-port-names.py` enforces the prefix, abbreviation, parity
and opcode-handler rules, and the names the TypeScript packages export, against
`scripts/port-names-baseline.txt`.

## Principle

Ports provide the same functionality, concepts and structure, so a developer who
knows one port finds their way in another. Each port nevertheless follows its
language's API design guidelines and should feel as native as possible, because
the usual case is one developer using one port in their own language. Idioms may
change spelling and mechanics (factories, errors, builders, literals), never the
primary concepts: every port works with the same edge types and roles. This holds for
what a user of a port sees and for behavior. Inside, each port uses its language fully
(`AGENTS.md`, Working rules).

## Prefixes

- `GameEventScript` is reserved for the three API edge types, the core nouns of
  the model (a Program runs in a Host and receives Messages):
  `GameEventScriptHost`, `GameEventScriptProgram` and `GameEventScriptMessage`.
- Edge types bundle their own input/output: Program reading/writing and Message
  JSON encoding/decoding are members of the edge type, not separate types.
- Every other library type, public or internal, uses `Ges`. Bridge types use
  `GesBridge`.
- Exempt: nested types, `private`/`fileprivate` types, executables (CLI,
  Conformance adapters) and tests, and technically required types such as
  C# `IsExternalInit`.
- Bridge attributes and macros keep their short names: `[GesType]`/`@GesType`,
  `[GesField]`/`@GesField`, `[GesConstruct]`/`@GesConstruct`, and so on. They
  mark user types and are not Bridge objects.
- Abbreviations are written as words: `Ges`, `Vm`, `Api`; never `GES`, `VM`, `API`.
- No type may share its name with a Swift module (for example
  `GameEventScriptCompiler`, `GameEventScriptSyntax`); such a type
  breaks module qualification.

## Identical names, idiomatic spelling

Corresponding types and members use identical names in both ports. C# files are
named after their main type or with a name that summarizes their content; partial
class files append an aspect (`GesBinaryBuilderOpcodes.cs`). Swift file names are free. Only these language-idiomatic mappings may differ:

| Concept | C# | Swift | TypeScript | Later Java/Kotlin |
|---|---|---|---|---|
| Error type | `GesXException` | `GesXError` | `GesXError` class | `GesXException` |
| Common base of error types | abstract class | protocol | abstract class `GesError` extending `Error` | abstract class or interface |
| Creating an instance through an interface | abstract reader class, `GesModelReader<T>`, `GesMessageModelReader<T>`, with one static instance per type | `init` requirement of the protocol | — (no model protocols in the client) | abstract reader class |
| Platform argument/state errors | BCL `ArgumentException`, `InvalidOperationException` | `GesApiError` | `GesApiError` with a `reason` | platform exceptions |
| Interface | `IGesX` | `GesX` (protocol) | `GesX` (interface) | `GesX` |
| Direct creation of data types | constructor or `Create(...)` | throwing or plain `init` | constructor | constructor |
| Value creation | `GesValue.GesInteger(5)`; with `using static`, `GesInteger(5)` | `GesValue.integer(5)`; in context, `.integer(5)` | `GesValue.integer(5n)` | `GesValue.integer(5)`; with static import, `integer(5)` |
| Builder creation | `new GesXBuilder()` | `GesXBuilder()` | — (no builders in the client) | constructor |
| Builder convenience on target type | `GameEventScriptHost.CreateBuilder()` | `GameEventScriptHost.makeBuilder()` | — | `newBuilder()` |
| Builder completion | `Build()` | `build()` | — | `build()` |
| Other factory methods | `CreateX(...)` | `makeX(...)` | static `x(...)` or `fromX(...)`, such as `GesNetworkOptions.message()`, `GesBoundNetwork.fromLayout(...)` | `newX(...)` / `createX(...)` |
| Immutable list exposure | `GesReadOnlyArray<T>` / read-only spans | `[T]` | `readonly T[]` | read-only list |
| Cross-package internals | `internal` + `InternalsVisibleTo` | `@_spi(Compiler)` / `@_spi(Bridge)` / `@_spi(Tool)` public | `/** @internal */` members, stripped from the published declarations | module-internal |
| Type-erased wrapper | object or interface | `GesAnyX` | interface or union type | interface |
| Map/Record from entries | `GesMap(params (string, GesValue)[])` | `.map([(String, GesValue)])` | `GesValue.map(Iterable<[string, GesValue]>)` | pair or entry class |
| Attempt that may fail without a reason | `bool TryX(..., out T)` | `x(...) -> T?` | `T \| undefined` | nullable result |
| Member lookup | `value["name"]` | `value["name"]` | `value.get("name")` | — |
| Map traversal | `IEnumerable<KeyValuePair<string, GesValue>>` | `Sequence` | `Iterable<[string, GesValue]>` | — |
| Set of a generated tag enum | `ulong` mask of `1UL << (int)tag` (no type: the enum is the number) | `GesTagSet<Tag>` over the protocol `GesTag`, since the enum's raw value is its text | — (tags are texts) | `EnumSet<Tag>` |
| Resolver entry enumeration that may fail mid-way | `IEnumerable<(GesHandle Handle, GesValue State)>` | `GesHandleEnumeration` (throwing `next()`) | — (no resolvers in the client) | — |
| Static member meaning none, when its type is stored in an Optional | `None` | `unencrypted` or another descriptive name, because `.none` would read as nil | `none`, as `undefined` marks absence | `NONE` |
| Overloads that differ only by parameter type | `Message(GesNetworkClientSecurity)` | argument labels, `message(client:)` | one member with a union-typed parameter, or distinct names | overloads |

An error type may be absent from a port that cannot produce that error.

C# value factories keep the `Ges` member prefix because C# methods and types share
PascalCase: after `using static`, `Integer(5)`, `List(...)` or `Range(...)` would
read like type names and collide with `List<T>` and `System.Range`. Swift and
Java/Kotlin factories are lower-case and resolve through the expected type or
the static import, so they omit the redundant prefix.

## Creation

- Root objects (`GameEventScriptHost`, `GameEventScriptProgram`) are created
  through builders. Their own constructors/initializers are internal.
- `GameEventScriptMessage` uses the idiomatic constructor/initializer and JSON
  members (C# `GameEventScriptMessage.FromJson(...)`/`message.ToJson()`, Swift
  `GameEventScriptMessage(json:)`/`message.json()`).
- Value literal parsing follows the same pattern: C# `GesValue.ParseLiteral(...)`
  and `GesValue.ParseLiteralStrict(...)`, Swift `GesValue(literal:)` and the
  failable `GesValue(strictLiteral:)`.
- GES documents read and print the same way: C# `GesDocument.Parse(...)`,
  `document.Print(...)` and `value.Format(...)`, Swift `GesDocument(parsing:)`,
  `document.text(format:)` and `value.formatted(_:)`. Swift additionally offers
  the `GesDocumentSchema.type(_:)`/`.file(_:)` factories for the C# constructor
  `new GesDocumentSchema(kind, name)`.
- Builders are directly creatable. A builder accessor on the target type is only
  a convenience.
- `GameEventScriptProgram.CreateBuilder()` is a C# 14 static extension member in
  the Compiler package. The Compiler project may use C# 14 while still targeting
  netstandard2.1; the compiler embeds the required marker attribute. C# 9
  consumers such as Unity cannot use the extension syntax and use
  `new GesProgramBuilder()`. Swift provides
  `GameEventScriptProgram.makeBuilder()` as a Compiler-module extension.
- Values are created through static factories on `GesValue`; its constructors are
  internal where the language allows it (the C# struct default value remains
  Nothing).
- Message arguments, signatures, options and limits use the idiomatic
  constructor/initializer.
- No central value factory and no `Host.createMessage`: factories stay on their
  type. Spellings that only use language features (tuples, literals, collection
  protocols) may live in the Core; conveniences that need platform services belong
  in the Bridge.

## TypeScript client

The TypeScript port (`implementation/typescript`, packages `@gameeventscript/runtime`
and `@gameeventscript/network`) is a client subset: values, messages, JSON, the schema
wire primitives and the network client end, without compiler, VM or host. It is not a
full port, so the C#/Swift parity rule does not apply in reverse: most C# types have no
TypeScript counterpart. In the other direction, every name its two `src/index.ts`
entry points export follows the prefix and abbreviation rules and names the C# type of
the same concept. Names without a C# type, such as the browser transports
(`GesNetworkWebSocketConnector`, `GesNetworkMessageTransport`), the common error base
`GesError` or the tree-shakable JSON helper `GesValueJson`, are listed with their
rationale in `TYPESCRIPT_ONLY` of `scripts/verify-port-names.py`. Members are lower
camel case as in Swift; Int64 is `bigint`; string unions replace enums whose cases carry
no data. Each package entry point exports names explicitly; `export *` is rejected so
that the check sees every name.

## Layers

- Core (Runtime, Compiler) is normative and portable. It has the same layers (`Api`,
  `Program`, `Runtime/Vm`, `Runtime/Values`), public types, opcodes and compiler phases
  in both ports. Internal helper types may differ where one language needs them and the
  other does not; `verify-port-names.py` records them in its baseline.
- Bridge adapts the Core to the platform (threads, locks, dispatchers,
  Reflection versus KeyPath/macros, delegates versus closures). The same role
  has the same name; platform-only types are allowed.
- Syntax is the base module below Runtime. It owns the lexical rules, such as
  the quantity unit table, and the highlighter entry type `GesSyntaxHighlighter`.
  C# reaches its internals through `InternalsVisibleTo`, Swift through
  `@_spi(Syntax)`.

## Tools and adapters

The CLIs and Conformance adapters are executables and exempt from the type-name
gate, but corresponding concepts keep the C# names in both ports: `RunSession`,
`RunWorkspace` (with `Draft`), `RunInventory` (with `LoadedProgram`),
`RunObserver`, `RunProfiler` (with `Measurement`), `RunPrompt`, `RunKeyReader`,
`RunHighlighting` and `ToolTextDisplay` in the CLIs; `HostScenario`,
`RuntimeObservations`, `RuntimeValues` and `VirtualClock` in the adapters.
Members that write console output use a `Write` prefix (`WritePrograms` /
`writePrograms`). Platform-only types, such as the Swift POSIX terminal keys or
the C# PrettyPrompt history, need no counterpart.

## Performance and size

- Optimize for performance first, then for library/binary size. Hot-path
  duplication is acceptable when it is measurably faster.
- Size reductions are welcome at any time if they do not noticeably reduce
  performance on the affected workloads, compared before and after the change;
  zero-allocation paths stay at zero.
- Inlining attributes (`AggressiveInlining`, `NoInlining`, `@inline(__always)`,
  `@inline(never)`) are added only with a measured benefit and a short rationale
  comment.
- Opcode handlers are `Execute<OpCode>` members of `GesVirtualMachine`, named after
  the `GesBytecodeOpCode` case and callable only from dispatch: C# `private`
  members of the partial class, Swift `internal` members whose calls the port gate
  restricts to the dispatch file and `Opcodes`. Trivial opcodes may stay in
  dispatch; the gate's `DISPATCH_INLINE` set lists them, and every other opcode
  needs a handler in each port (`handler-missing`, ratcheted by the baseline).
