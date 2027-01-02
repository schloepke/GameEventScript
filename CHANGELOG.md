<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Changelog

User-visible changes and migration guidance are collected here before each
release. Entries under **Unreleased** are available on the development branch;
they are not yet included in a published package. Published release notes are
available on [GitHub Releases](https://github.com/schloepke/GameEventScript/releases).

## Unreleased

### Performance
- Reading and checking store and schema documents (`GesStore.Read`, `GesSchemaDocument.Read`, `CheckDocument`, `ges document check`)
  takes about a quarter of the time in C#, with a fifth of the memory and without an exception inside for a valid document, and less
  than half the time in Swift, measured with seven nested documents of 207 KB. Hosts gain where they check and normalize a whole
  state. Values and errors are unchanged.
- Swift writes store frames and queues messages without a run-time exclusivity check per access and copies Text ids at once: a
  written entry costs about a sixth, a queued message likewise. An owner's push of few changed entries to many connections
  takes less time; bytes and behavior are unchanged.
- Swift hosts dispatch with fewer retains: queued messages are moved instead of copied, and a handler's start and end clear only
  what was used. Receiving a message and running its handler takes a little more than half the time in a host of 30 message
  names, and about a third less where 30 handlers of one name filter by tags; behavior is unchanged.
- Tags compare, order, hash and filter faster in both runtimes: a tag of up to ten characters is one integer inside, and a
  longer one is told from others by a number before its text is compared. Swift Tag values of up to ten characters no longer
  allocate and are not contended between threads. Choosing among 30 handlers of one name by tag filters takes about half
  the time. Swift Texts and Map keys compare several bytes at a time, Map reads by Text, Tag or a constant key take up to
  half the time, and `contains` on a List copies no element. C# builds a message from texts with about a quarter less memory. Swift makes the text of a short Tag when
  it is read, which costs a few nanoseconds; behavior is unchanged.
- Reads of Map entries and Record fields by name take less time in both runtimes: an instruction looks first where it found its last
  key, and maps of one literal are searched by numbers instead of texts for Tags and constant names of up to ten characters. A
  constant name costs the same in a Map of 4 and of 64 entries, up to half as much as before. Swift hosts find the handlers of a
  message and answer `wants` 3 to 11 percent faster, and `in` on a Map takes about a third less time for a Tag.
- Texts, tag names and Bytes of schema records, deltas and store frames are written, read and checked up to eight bytes at a time in
  C# and Swift and without intermediate arrays in TypeScript; the bytes on the wire are unchanged. Reading a Text of ten characters
  takes less than half the time in every port and writing it about half, longer ones gain more; a record with several texts encodes
  and decodes about 10 to 50 percent faster, and its delta takes about half the time or less. C# encodes Text values without allocating.
- Changing a Map takes less time and memory in both runtimes. `map | [k: v]` with keys the Map has shares its keys and copies only the
  values: for 64 entries it takes about a thirteenth of the time in C# (0.19 instead of 2.5 microseconds, a quarter of the memory)
  and half in Swift. A new key costs a tenth of the time or less in C# from 64 entries on and about a fifth less in Swift. `|`, `&` and
  `-` whose result is one of the two Maps, as with an empty Map or keys already there, give that Map without allocating. Results
  are unchanged.
- A server end encodes a published topic state once for all clients that need the same bytes instead of once per client, in both
  runtimes, whether the application publishes through the end or through each client's connection. With 64 clients that confirmed
  the same state, publishing and sending a record of 8 KiB of which 5 percent changed takes about a fortieth of the time and the end
  keeps one copy of a state instead of one per client. What it keeps to find a state again follows the number of clients. States
  that differ per client cost what they did; the bytes on the wire are unchanged. Two connections of one server end must not be
  driven in parallel (specs/Network.md#ends), which they now share memory for.
- A topic state that finds no room in a packet is no longer encoded for nothing, on client ends and single connections too.
- `PrintStores` takes about a tenth of the time in Swift and a quarter in C# for a type of 500 short entries, and about a sixth and
  a third for a few large nested ones; the printed bytes are unchanged. Printing a `GesDocument` gains as well.
- Loading store documents takes time in proportion to their size in both runtimes, and so do `GesStore.Read`, `ges document check` and
  `ges store export` of them; it grew with the square of the number of entries. A store of 65,000 small entries, 700 KB, loads in 0.3
  to 0.6 seconds instead of 28 in C# and 53 in Swift. Large transactions, change requests and cascades gain as well, and the
  suggestions for unknown references take less time. Positions, revisions and the order of changes stay the same.
- Change bases take less time and memory in both runtimes: that of an entry of 80 KB a half in C# and a third in Swift, of 200 bytes a
  sixteenth and about a third. A change request that replaces a large entry gains more than half, because its owner computes the base
  again. Swift also encodes values of schemas faster, records and messages about 20 to 35 percent. Bases and bytes are unchanged.
- A host accepts a change request whose base was made in the same process from the entry's current stored state without computing
  that base again: replacing an entry of 80 KB takes about a fifth less time in both runtimes. Every other base is compared as
  before. The transaction log and the host no longer keep the operands of settled change requests.
- A host takes less memory in both runtimes: its transaction log is created with the first transaction, which saves about 2.3 KB in
  C# and 3.5 KB in Swift per host without one. Reading a store takes about 2 KB less per entry in C# and 0.6 KB in Swift, and
  about 6 to 10 percent less time. Results and diagnostics are unchanged.
- `ges dump`, `dotnet ges dump` and `:dump` take time in proportion to the size of the program; it grew with the square of its
  source lines, debug symbols and handlers. A program of 32,766 locals takes about 0.2 seconds instead of 10 in C# and several
  minutes in Swift. The text is unchanged.
- The C# compiler takes time in proportion to the size of a program with many handlers, functions, records, constants or source files; it
  grew with the square of their number. `dotnet ges check` of 16,000 handlers takes 0.9 seconds instead of 2.3. The Swift compiler gains
  for handlers with many loops and for programs of many files, and loading many handlers of one message gains in both runtimes. Programs
  and diagnostics are unchanged.

### Added
- `ges format` of both CLIs lays out scripts, schemas and documents, files or whole directories, and changes only white space and line breaks: comments,
  spelling, order and the line breaks of the author stay ([Layout](specs/Layout.md)). Scripts get four spaces per level, schemas and documents two;
  `.editorconfig` files or options change that, and `max_line_length` breaks long lines. `--check` names the files that are not formatted and fails. A file
  with syntax errors stays as it is. Editors format a text or a selection in the same way through `dotnet ges lsp`.
- The language server offers the quick fix "Insert header" for a file without the lines of a `headers` step, and the VS Code extension gives a new empty
  file these lines (specs/LanguageServer.md#headers).
- `dotnet ges lsp` is a language server: editors show the errors and warnings of `ges build --check` while you type, in scripts,
  schemas, documents and build files, also for texts that are not saved. It finds the `build.gesd` that checks a file by itself
  ([Language server](specs/LanguageServer.md), [Editor setup](docs/guide/Editors.md)). It also helps while you write: completion of messages with
  their labels, fields, tags, types, extensions and visible names in scripts and of keys and values in documents and build files, declarations with
  their comments on hover, and definitions and uses across scripts, schemas and documents. The Swift CLI has no server yet.
- The VS Code extension starts this server in trusted workspaces and shows its version and the step that checks the open file in the
  status bar. Its completion replaces the syntax-only one, and declarations of GES open as read-only documents. `ges.languageServer` switches it off. Other editors with a client for the Language Server Protocol can use it too.
- `headers` steps in build files (specs/Build.md#headers-steps): `ges build` checks that files hold the lines of a header, such as a license, once each
  and in order within the first lines. Each file that does not is reported as `build.missingHeader`, and the step fails. `tracked: true` checks only the
  files that git tracks, without starting a program that the repository configures. The step changes no file.
- All errors of a GES document at once: behind a value, key, bracket or text that cannot be read, reading goes on, and every field, List
  element, Map entry and entry of a store is checked alone (specs/Documents.md#all-errors). What only follows from another error is left
  out. `ges document check`, the `documents` and `export` steps of `ges build`, build files and the console's `:show` print all of them, one line each, at most 100 of a file and a
  line with the number of the rest. `GesDocument.Validate(text)` and `GesSchemaSet.ValidateDocument(text, parameters)` (Swift `validate(_:)`,
  `validateDocument(_:parameters:)`) give them as a `GesDocumentValidation` with `Diagnostics` and `HasErrors`, without an exception;
  `GesStoreException.Diagnostics` holds all errors of all files, and the highlighter marks all reading errors. `GesDiagnostic` has the new phase
  `Document`. Reading and checking a document at run time still ends with its first error and costs what it did.
- All errors of all schema files at once: after a broken field, route, argument or declaration, reading goes on with the next one
  (specs/Schemas.md#reading-on-after-a-syntax-error), and every rule is checked for each part of a declaration (specs/Schemas.md#parts-of-a-declaration). What only follows
  from another error is left out (specs/Schemas.md#hidden-errors). `GesSchemaSet.Validate(sources)` and `Validate(baseSet, sources)` (Swift
  `validate(sources:)`, `validate(extending:sources:)`) give them as a `GesSchemaValidation` with `Diagnostics`, `HasErrors` and the set in `Schemas`,
  without an exception, for editors and tools that link only the Syntax module. Each error has its range, `GesSchemaException.Diagnostics` (Swift `GesSchemaError.diagnostics`)
  lists them too. `GesSyntaxHighlighter.Highlight(validation, sourceName)` (Swift `highlight(_:sourceName:)`) shows them in a `.gess` source, and without a validation
  the highlighter marks all syntax errors. `GesSchemaSet.CheckImportSets()` (Swift `checkImportSets()`) finds wrong names in sets of imports
  (specs/Schemas.md#check-of-sets-of-imports), as `ges schema check` does. `GesDiagnostic` has the new phase `Schema` and `Other`, the place of the earlier
  declaration of a conflict.
- `GesSchemaValues.CheckMessage(schema, message, parameters)` (Swift `checkMessage(_:_:parameters:)`) checks a message as it was sent against its
  schema and lists every issue at once: labels, kinds, units, ranges, lengths, tags and what stands inside Records and Lists
  (specs/Schemas.md#message-check). Each `GesSchemaIssue` has the code of encoding, the place, such as `entries[3].level`, its wire path
  and what the schema allows, such as `between 0 and 100`. A host that hands scripts' messages to generated models, which check no ranges,
  calls it first; a message that fits allocates nothing. It needs no binding and also takes messages without a wire form.
- Exported functions: `export function damage(base, armor) { ... }` is a function the application calls and gets a result from, without a message
  (specs/Language.md#exported-functions). It may contain what a handler may, and no script calls it (`validate.exportedCall`). `GesFunctionCaller`
  prepares and calls the functions of a Program without a host (specs/HostRuntime.md#function-calls): the result says `Completed`, `Failed`,
  `LimitReached`, `Faulted` or `Refused`, messages go to the context the call names once it completed, and a warmed call of a small function takes
  about a quarter of a microsecond and allocates nothing in either runtime. `Program.ExportedFunctions` lists the functions with what each needs: nothing, a context or a
  host; `ges check --verbose`, `ges compile --verbose` and `ges dump` show it. New binding kind `ExportedFunction` (0x15) in `.gesb` V1; Programs without exported functions
  keep their bytes. `PrepareFunction` of a loaded instance calls every exported function through its host (specs/HostRuntime.md#function-calls-of-a-host),
  while the host executes nothing, also beside a paused handler. A call is one transaction: each block is checked at once and seen by the rest of
  the function, and all commit together when it returns, with one call of the commit writer, or none (`Rejected` when the commit is refused).
  Messages, timers, subscriptions and change requests wait for that commit and answer as if they had been done at once. The observer has
  `FunctionCallStarted` and `FunctionCallCompleted`, change routes may answer `CanSubscribe`, and the runners of both bridges call functions from any thread.
- Failures: a `nothing` that says why (specs/Language.md#failures). `fail #noPath with [cell: cell]` ends a function or predicate with one, as
  a statement or inside an expression, `:Failure(#noPath, details)` builds one, and an extension gives one with `SetFailure`. An operation that gives
  `nothing` because an operand is `nothing` hands that operand on, so the reason survives arithmetic, member reads, casts and calls.
  Typed parameters and record fields keep a failure whatever their type, `:Text`, `:Boolean`, `:List`, `:Map` and `:Dice` included, so a
  transaction that writes such a record is rejected instead of storing the text `nothing` or `false`; only a cast written with `as` makes a value of a
  failure (specs/Language.md#declared-types-and-failures). A plain `nothing` is cast as before. The opcode `Cast` marks the casts of declared
  types with the new flag KeepFailure (`0x20`), so sources with such types compile to other bytes than in 0.7.0.
  GES gives reasons itself where present values have no result: `#invalidMath` for arithmetic such as `0 / 0` and `3m + 2s`, `#invalidText` for a
  Text that a cast or `parse strict` does not read, `#invalidCast` for every other failed cast or constructor
  (specs/Language.md#reasons-of-ges). A missing key, element or entry stays a plain `nothing`.
  `x is failure`, `failure of x` and `failure details of x` ask for it, and
  `try let path be route(...) on failure as reason, details { ... }` runs a block for it. Everything else treats a failure as `nothing`: text,
  `default`, `if let`, conditions, equality, order and hashes. Message and value JSON write `{"tag":"noPath","type":"Failure"}`, `parse` and
  documents read `:Failure(...)`. Hosts use `GesValue.Failure(tag, details)`, `IsFailure`, `FailureTag` and `FailureDetails` (Swift
  `failure(_:details:)`, `isFailure`, `failureTag`, `failureDetails`). New opcode `Failure` (0xF4) in Bytecode V1; new errors
  `validate.failOutsideFunction` and `validate.invalidTry`.
- Failures in schemas (specs/Schemas.md#failures): `:Failure(#noPath, #blocked) with :Obstacle` as an alternative of a union takes a failure with
  one of these tags and optional details, on the wire, in states, documents, deltas and generated models; `:Failure` without tags takes any and
  has no encoding. A `transaction` stores a failure where the type takes it, and a changed reason changes the entry, its revision and its hash.
  Generated C#, Swift and TypeScript models hold the tag's enum or the new `GesModelFailure`. The TypeScript client reads and writes failures in
  values, JSON, records and stores. Without the alternative nothing changes: a failure is a plain `nothing` there, and hashes, bytes and
  generated code stay the same.
- Functions and predicates may have a block of statements as body: `function rank(points) { … return "gold" }`, with `let`, `if`,
  `for`, `random with`, expression statements and `asm` (specs/Language.md#functions-and-predicates). `return expression` ends the function with a
  result from any depth of loops and `random with`, whose random state it restores; `return` alone and the end of the body give
  `nothing` (specs/Language.md#return). `be expression` means `{ return expression }` with the same instructions, and
  existing Programs keep their bytes. New errors: `validate.returnOutsideFunction` for a `return` in a handler, and
  `validate.unreachableStatement` for a statement behind a `return`. Highlighters, editor bundles and both compilers know it.
- Extension namespaces may have several segments: `:navigation.core.distance(a, b)`, `unit is :sensor.radar.visible`, also in inline
  assembly (specs/Language.md#extensions). `[GesExtension("navigation.core")]`, Swift `@GesExtension("navigation.core")`,
  `GesBridgeExtension` and `GesExtensionReference` take such a namespace. The longest dotted path is the name, so
  `:clock.now.id`, which was `parse.syntax`, names a function `id` in `clock.now` and fails to load with
  `link.missingExtension` if there is none; a field of the result is `:clock.now().id`, as before. Every namespace below `host` is reserved like `host` itself.
  Programs with such calls need this version to load; all others keep their bytes.
  Schemas declare what a namespace offers with `extension :navigation.core { function distance(from: :Point(m), to: :Point(m)) → :Quantity(m) }`,
  also predicates, overloads by label and `optional` results (specs/Schemas.md#extensions). `ges schema check` and `format`, the
  highlighters and the editor bundles know the block, and `GesSchemaSet.Extensions` (Swift `extensions`) lists the declarations. The compiler
  accepts only calls of declared and imported extensions (see Changed), and no schema, binding or network hash changes. New error: `schema.invalidExtension`.
  `GesSchemaSet.CheckExtensions(registry, namespaces)` (Swift `checkExtensions(_:namespaces:)`) compares the declarations with a registry,
  for a test of the game: it lists missing functions, and undeclared ones where the registry lists its members with the new
  `IGesExtensionRegistry.References` (Swift `references`). The Bridge registries do; others compile unchanged
  (specs/PublicApi.md#registry-check).
- Schema sources name their module: `module engine.damage` as the first declaration of a `.gess` file says where its declarations come from
  (specs/Schemas.md#schema-modules), with the names of script modules; `ges` and the modules below it are reserved. `GesSchemaSet.Modules` lists the
  modules, and `Module` of schemas, handle types, networks, extension declarations and external types names theirs. Names stay unique over the set, and no hash,
  encoding, document or generated type changes; only the `Hash` of a generated schema set follows the text. `ges schema format`, highlighting and
  the editors know the line.
- Schemas declare the types an application adds to scripts, with their fields and constructors:
  `external :Route as { length: :Quantity(m), stops: :List(:Point(m)), constructor (stops) }` (specs/Schemas.md#external-types). They stand only in
  such blocks and in `extension` declarations, where arguments and results may name them; anywhere else they are the new error `schema.invalidExternal`.
  In both blocks the word `unit` stands for any one unit, as in `:Point(unit)`, and `:Point(m) | :Point` are two alternatives.
  `GesSchemaSet.ExternalTypes` (Swift `externalTypes`) lists the declarations, and `CheckExternalTypes(registry, types)` (Swift
  `checkExternalTypes(_:types:)`) compares them with a registry, for a test of the game: missing and undeclared types, fields and constructors, and
  kinds and units that differ. Registries list their types with the new `IGesExternalTypeRegistry.Types` (Swift `types`); the Bridge registries do,
  others compile unchanged. `ges schema check` and `format`, the highlighters and the editors know the blocks. No schema, binding or network hash and no
  generated code changes. Scripts import the types with their fields and constructors, `import :Route` or its module (specs/Schemas.md#external-types-in-scripts), and
  `GesImports.ExternalTypes` (Swift `externalTypes`) lists what came. They replace the catalogs (see Changed).
- Every compiler ships the modules `ges.geometry` (`:Box`, `:Poly`, `:Disc` and `:geometry.*`) and `ges.host` (`:HostStorage`, `:host.now()` and
  `:host.storage()`) for `import`, also without schemas (specs/Schemas.md#modules-of-ges). `--import ges.geometry` works without `--schema`, and `imports` of a
  build step without `set`; `ges run`, the console and `ges bench` register both libraries, and `ges schema builtin` prints the declarations. The
  extension namespace `geometry` and those below it are reserved in schemas, like `host`.
- One check reports everything that is wrong with a script: `GesProgramBuilder.Validate()` (Swift `validate()`) returns a `GesScriptValidation` with every
  error and warning in one order, source by source and by position, also beside syntax errors, and with what the imports brought. It leaves out
  only what another error may have caused (specs/Diagnostics.md#hidden-findings) and never throws for what a script contains. `Compile(validation, options)`
  generates its Program without checking again. A `GesDiagnostic` has a `Severity` (`GesDiagnosticSeverity`), and where a finding ends is now
  as portable as where it starts. `--ranges` of `check` and `compile` prints both, `path(line,column,endLine,endColumn)`, in both CLIs.
- An editor or client checks scripts without the compiler: `GesScriptValidator` of the Syntax module takes sources, schemas, imports, access marks and the
  strictness of messages like `GesProgramBuilder` and finds the same errors and warnings (specs/PublicApi.md#script-validator).
  `GesSyntaxHighlighter.Highlight(validation, sourceName)` (Swift `highlight(_:sourceName:)`) shows them at their places in a source, and
  `GesHighlightDiagnostic` has a `Severity` (specs/SyntaxHighlighting.md#findings-of-a-validation).
- The compiler checks which messages a program exchanges (specs/Language.md#message-checks), with the closest declaration or the way out in the text:
  `validate.unreachableHandler` for a handler no message reaches and `validate.undeliverableSend` for a send nothing takes. A message is known when the
  program itself has it or an inbound or outbound import brings it from a schema. `GesProgramBuilder.WithMessageStrictness(GesMessageStrictness)`, Swift
  `withMessageStrictness(_:)`, says whether they are warnings (`Warn`, the default), errors (`Error`) or not looked for (`Off`); the bytes of a Program are the same.
  At `Error` programs with `parse` are judged too, and `validate.unfollowedSend` warns of a send whose message the compiler cannot tell. It follows
  `let m be Hit(part: 1)` to `emit m`, and a test that guards the send, `if m is Hit(part) or m is Gone(_) { emit m }` (specs/Language.md#guarded-sends).
  `--messages off|warn|error` of `check`, `compile` and `run`, and `messages` of `scripts` and `compile` steps and of `defaults` in a build file
  (specs/Build.md#checked-messages) set the level. The CLIs declare the messages of `ges run`, `Main(args)`, `ConsoleOut`, `ConsoleErr` and `ErrorCode`, in a
  module of their own, `ges.cli` (specs/Schemas.md#the-module-of-the-clis), which they import by themselves without `--import`, `run` always.
- Scripts import declarations of schemas: `import engine.damage`, `import :SensorContact, @Target from engine.perception`, `import :navigation.core`,
  `import inbound DamageEvents leading (drone)`, `import outbound LocomotionCommands` (specs/Language.md#imports). `GesProgramBuilder.WithSchemas(set, open)` gives
  the schemas and what scripts may import, `WithImports("@Target", ...)` imports for every source, and `GesScriptValidation.Imports` tells what all of them brought (Swift
  `withSchemas(_:open:)`, `withImports(_:)`, `imports`). Scripts and schemas are enough to compile, without a host or a registry. Schema types may now be
  known without a handle type, for `as :SensorContact`, `is` and checked field reads. An import changes no bytes of a Program but its embedded
  source text. `import outbound ConsoleOut by name` says that the host takes a message with any arguments. New errors:
  `validate.unknownImport`, `validate.importNotOpen`, `validate.invalidImport`, `validate.conflictingImport`, also reported
  beside syntax errors. `compile`, `check` and `run` of both CLIs take
  `--import` and `--open` beside `--schema`; without `--import` they import all handle types, external types and extension namespaces of the
  schemas. And the `scripts` and `compile` steps of a build file have the fields `imports` and `open` for the same lists
  (specs/Build.md#imports-of-scripts); an empty text or List means none. Highlighting, the editors and their completion know the form, and `ges-import` is
  its snippet.
- Schemas name what a host imports and opens: `imports DroneScripts { Common, @Target` … `open engine.perception }`
  (specs/Schemas.md#sets-of-imports). A host gives the name in place of the lists, `WithImports("DroneScripts")`, `--import DroneScripts` or `imports` of a build
  step; a list of what is open that it gives itself replaces what the set says. The Program has the same bytes as with the imports written out.
  Errors in a set are located in the schema, and `ges schema check` finds them without a script. `GesSchemaSet.ImportSets` (Swift
  `importSets`) lists the sets, which enter no hash and no generated code. Formatting, highlighting and the editors know the block, whose snippet is `gess-imports`.
- `GesSchemaSet.Extend(baseSet, sources)`, Swift `GesSchemaSet(extending: baseSet, sources: sources)`, builds a new schema set over the
  sources of another set, such as the generated one of a game, and further sources whose schemas may refer to it
  (specs/Schemas.md#building-on-a-set). The other set stays as it is.
- Schemas can take fields from other sources: `open schema :Components as { ... }` allows it and
  `extend schema :Components with { repairKit: :RepairKit optional }` adds them, always `optional` (specs/Schemas.md#added-fields). Documents, scripts,
  transactions and stores use them like declared fields. No schema, handle or link hash changes, so a Program and a host load each other's
  types when only one of them knows the fields; `GesSchema.ExtensionHash` and `GesHandleType.ExtensionHash` tell the sets apart, `IsOpen` and `AddedBy` describe
  them. A schema with added fields has no encoding (`schema.notEncodable`), and a value of an open schema with a field it does not declare
  is `wire.typeMismatch` instead of losing it. Generated C# and Swift models of an open schema keep such fields in `AddedFields` (Swift `addedFields`),
  at any depth, and write them back (specs/Schemas.md#models-of-open-schemas). Where a model root or store reaches one, `FromDocument`,
  `ToDocument`, the stores' `Read` and `Create` (Swift `init(document:schemas:)`, `document(format:schemas:)`, `read(...schemas:)` and
  `init(entries:schemas:)`) take a schema set in place of the embedded sources, so a server reads content that extends its contract
  and an editor writes such documents back. TypeScript models have no such member.
- An extension namespace may be spelled like a selector word everywhere: `items[:count.words(text)]` and `[:zip.f(1)]` were
  `parse.syntax` in brackets.
- `GesTagName` in both runtimes, a tag name checked once for native code that uses it again and again (specs/PublicApi.md#tag-names):
  `new GesTagName("tracked")`, Swift `try GesTagName("tracked")`, taken by `GesValue.GesTag` (Swift `GesValue.tag`),
  `GesMessageTags`, `Wants` and `HasTag` without checking it again. It gives its text, and is equal and ordered by it.
- A commit writer in both runtimes writes each transaction of a host's own storage before it counts
  (specs/HostRuntime.md#commit-writer): `GesHostBuilder.WithCommitWriter(writer, keepsTexts)`, Swift `withCommitWriter(_:keepsTexts:)`, with
  `IGesCommitWriter.Write(GesStorageCommit commit)`. The commit gives its kind (block, change request, compensation or load), its
  transaction id and author, the changed types, and every change in application order with its new state and revision, and
  `PrintStores` prints whole types as they will be, and `PrintStoresUtf8` (Swift `printStoresUtf8(_:format:)`) prints the same document
  as UTF-8 bytes for a file, without building the text. The host keeps the printed text of each entry until the entry changes, so a
  repeated print formats only the changes, unless `keepsTexts` is false. A throw rejects the whole transaction with `#sourceFailed`, or with
  `#documentLimit` when it is a print over the store document limits; a fatal error moves nothing and reaches the application.
  The writer's and a native source's `Commit` count as callbacks of the host, which refuses to pump, reset, load, print or
  snapshot stores in them, also during a load outside the pump.
- Store document limits in both runtimes (specs/HostRuntime.md#store-document-limits): `GesDocumentLimits` with `MaxInputScalars` and
  `MaxItems`, `GesHostBuilder.WithStoreDocumentLimits(limits)` and the property `StoreDocumentLimits`, which can change while the host
  runs (Swift `withStoreDocumentLimits(_:)`, `storeDocumentLimits`), and an optional `limits` of `GesStore.Read` and `ReadState`.
  `GesDocumentLimits.Measure(text)` (Swift `measure(_:)`) returns a `GesDocumentUsage` with the exact characters and items of a printed
  text and the percentage of the closer limit they use, so an application can warn before a save is refused.
- The transaction reason `#documentLimit` (`GesTransactionReason.DocumentLimit`, Swift and TypeScript `documentLimit`) in all three
  runtimes: a commit writer could not print a store document that its host could load again. Scripts, change request answers and
  the result of `LoadStores` carry it, and it leaves the key of a keyed transaction or change request free. Update server and
  clients together: a client of 0.7.0 does not know the reason and closes its session with `network.malformed` when a request is
  answered with it.

### Changed
- Breaking: `ges document format` and `ges schema format` keep comments and the author's layout, as `ges format` does, where they printed the content
  anew and lost both. They no longer sort, shorten, wrap or respell anything, and `document format --schema` no longer turns blocks into Maps or quoted
  values into bare names. `schema format` accepts sources whose names do not resolve, as before. `document format --blocks` still prints a document anew with
  blocks, and now refuses one with comments (`format.comment`). `GesDocument.Print` (Swift `text(format:)`) is unchanged, and no public API goes.
- The VS Code setting `ges.cliPath` is a user setting: a value in the settings of a workspace has no effect any more, so that a
  project cannot choose the program that the extension starts.
- `ges schema check` and every other command that reads schemas print one line for each error of all files, where they stopped at the first
  (specs/Schemas.md#source-errors); exit codes stay. `ges build` prints each error of a schema once, at the first step that finds it; further
  steps that fail for it print only their line `failed.`. What changes for code that reads schemas:
  - Breaking: with several errors, `Code`, `Line` and the other members of the thrown error describe the first in the order of sources and places, which may be another
    than before, where it was the first that loading met.
  - Breaking: a cycle of schemas, named types, sets of imports or defaults is one error at the first declaration in it; some stood at another one.
  - Breaking: a missing `}` or `)` is reported at the next line that begins like a declaration, `Expected '}'.`, not at the word that did not fit there.
  - Breaking: `GesSyntaxHighlighter` gives several diagnostics for a `.gess` source, each over its whole token, and empty ones at the end of a line, where it gave
    one over one character.
  - Breaking: `GesDiagnosticPhase` has the value `Schema` (7), which a Swift `switch` over all cases has to handle.
- Scripts whose messages no schema declares now give warnings, in `Warnings`, `Validate()` and on the standard error of `ges check`, `compile`, `run` and build steps,
  which then run with every build. They compile to the same bytes. Declare the messages of the host in a schema, `message Hit(part: :Text)`, and import them with their
  direction, `.WithImports("inbound Hit", "outbound Fire")`, or turn the check off with `WithMessageStrictness(GesMessageStrictness.Off)`, `--messages off` or
  `defaults: [messages: #off]`.
- Breaking: an extension call, a test such as `x is :sensor.visible` and `CallExternal` in inline assembly need a declaration that the program
  imports (specs/Language.md#undeclared-extensions). Any other is the error `validate.undeclaredExtension` with the closest declaration, where
  the compiler accepted every name before and `Host.Load` reported `link.missingExtension`. Unknown functions of `:host` are this error too, instead of
  `validate.missingCallable`. Programs compiled before load as before, and their bytes do not change. To migrate:
  - Declare the functions of the registry once in a `.gess` source: `extension :navigation { function distance(from: :Point(m), to: :Point(m)) → :Quantity(m) }`.
  - Import them in code, `.WithSchemas(set).WithImports(":navigation")`, Swift `.withSchemas(set).withImports(":navigation")`, in a script with
    `import :navigation`, or with `ges check --schema game.gess`, which imports them all.
  - `:geometry.*` comes from `import ges.geometry`, and `:host.now()` and `:host.storage()` from `import ges.host`, or both by `WithImports`.
- Breaking: catalogs are removed; scripts and the compiler know external types from the `external` declarations of schemas
  (specs/Schemas.md#external-types-in-scripts). `GesExternalTypeDefinition` and the registries stay, for the host. Compiled bytes stay the same for the same types. What is gone:
  - `GesProgramBuilder.WithExternalTypeCatalog`, `IGesExternalTypeCatalog` and `GesDeclaredExternalTypeCatalog` (Swift `withExternalTypeCatalog`,
    `GesExternalTypeCatalog`, `GesDeclaredExternalTypeCatalog`), also as a role of the Bridge registries. Declare
    `external :Route as { length: :Quantity(m), constructor (stops) }` in a schema and import it: `.WithSchemas(set).WithImports(":Route")`.
    `set.CheckExternalTypes(registry)` compares both in a test.
  - `GesGeometryLibrary.Catalog` and `GesHostLibrary.Catalog`: `.WithImports("ges.geometry", "ges.host")`, or the same `import` in the scripts.
  - `ges schema generate --bindings`, its field `bindings` in a build file, and the generated `GesTypes`, `ToExternalValue` and `FromExternalValue` (Swift
    `GesTypes`, `externalValue()`, `init(externalValue:)`): generate with `--values`, give models to scripts as Records with `ToGesValue()` (Swift `toGesValue()`),
    and import the schema types for `as :SensorContact` and `is`. A type with functions behind its fields is an `external` declaration with a
    registry of the Bridge.
- `link.missingHandleResolver` names the way out: a resolver that answers every read as missing is enough where only the ids of a type are used.
- Breaking: `GesProgramBuilder.WithHandleTypes` (Swift `withHandleTypes`) is removed in both forms; handle types come from
  imports only (specs/Language.md#imports). Compiled bytes stay the same for the same types. The replacements:
  - `.WithHandleTypes(set.HandleTypes)` becomes `.WithSchemas(set).WithImports("@Target", "@Drone")`, or a module, `.WithImports("engine.world")`. `WithSchemas`
    alone is enough where the scripts import the types themselves. All types of a set are
    `.WithImports(set.HandleTypes.Select(type => "@" + type.Name).ToArray())`, Swift `.withImports(set.handleTypes.map { "@" + $0.name })`.
  - `.WithHandleTypes(types, access)` becomes the same with `.WithHandleAccess(access, "Target", "Drone")`, Swift
    `.withHandleAccess(access, for: ["Target", "Drone"])`. A mark also holds for a type that only a script imports, and has no effect for a
    type that nothing imports (specs/PublicApi.md#access-marks).
  - Handle types of several sets come from one set over all sources: `GesSchemaSet.Extend(baseSet, sources)`, Swift
    `GesSchemaSet(extending: baseSet, sources: sources)`, or one `Parse`. A name that two of them declare is then `schema.duplicateName`, where
    equal fields were accepted before and different ones were `validate.duplicateType`.
- Breaking for embeddings that rely on the budget of `ExecuteFrame` as an upper bound: a handler no longer pauses inside a `transaction` block, in
  any host. A frame whose budget ends there runs on until the block ends, at most to the handler's `MaxExecutionSteps`, and `ExecutedOpcodes`
  reports what it executed (specs/HostRuntime.md#frames-and-transaction-blocks). The host carries nothing over; subtract the overrun from
  your next budget if frames should even out.
- Breaking: functions, predicates and the computed fields, defaults and bounds of records have no effects
  (specs/Language.md#functions-and-predicates). `emit` and `publish` in every form, `cancel`, `subscribe`, `unsubscribe` and
  `transaction` in them are `validate.functionEffect`, also in inline assembly, where a send was `compile.invalidAssembly`. Return the value
  and send or store it in the handler. Random draws and extension calls stay allowed. The Program validator of both runtimes checks the same, so a `.gesb`
  compiled from such a source no longer loads and fails with `InvalidProgram`.
- Breaking: `fail`, `try` and `failure` are words in the places of [failures](specs/Language.md#failures): `fail` before a Tag, name or constant
  on its line, `try` at the start of a statement, `failure` before `of`, `details of` and behind `is`. Backticks keep them names there. A
  predicate cannot be named `failure`, and a record, schema, message, named type or external type cannot be named `Failure`. `x as :Failure` and
  `x is :Failure`, which could name such a record, are `validate.invalidTypeConstructor`; write `x is failure`.
- Breaking for hosts that switch over `GesTransactionReason`: a `transaction` whose verb would write a failure, or whose target, index or key is one,
  is rejected with the new reason `#failedValue` (23), and `@Transaction` has it as `failure` with one issue. A plain `nothing` is written as before; drop the
  reason with `default nothing`. Sides of a network of an earlier version close at the new reason, so update them together.
- Breaking: a failed cast or calculation in a verb of a `transaction` rejects the block with `#failedValue`, where it wrote a plain `nothing` and so
  often the field's default before: `set P to text as :Number` with an unreadable Text, `set P to 0 / 0`. Write `… default nothing` or a value where
  that is fine. An arithmetic verb whose own result is no number, such as `subtract 1 / 0 from P` on an infinite field or List element, rejects the
  block the same way, with `#invalidMath` as reason, also in a change request; it kept the old value silently before.
- Breaking: `GameEventScriptHost.DroppedWrites` (Swift `droppedWrites`) is removed, since a transaction no longer drops a write.
- `return` at the start of a statement is a word now; a binding, parameter or field of that name stays valid everywhere else.
- `:Box`, `:Poly` and `:Disc` values never change, so they compare by content: `=` of two equal ones is `true` in scripts and hosts,
  where it was always `false` (specs/Semantics/Determinism.md#equality). They are free data as well: `GesDataMap`, `GesDataList` and `GesDataValue`
  take them, and Swift's `Codable` restores them (specs/PublicApi.md#free-data).
- `LoadStores` takes documents of up to 16,777,216 characters and 1,048,576 items in both runtimes instead of 1,048,576 and 65,536.
  The largest ones take gigabytes of memory, so an application that loads texts it did not write should set the host's
  `StoreDocumentLimits` to `GesDocumentLimits.Default`, the limits of all other documents, which stay as they are.
- `ges document check`, `store export` and the `documents` and `export` steps of `build` read store files, the files they import and
  documents of the state of a declared handle type with the same larger limits in both CLIs, so they accept what a host with default
  limits loads. Every other document keeps its limits in `document check`; `document format` and `:show` take all documents up to
  the larger ones (specs/Documents.md#limits).
- Transactions, change requests and commits of a host's own storage take less time in both runtimes, because a state is checked and
  normalized in one walk that keeps the parts the change leaves alone. A commit of a small entry takes about a fifth of the time in
  Swift and less than half in C#, both without allocating. For an entry of thousands of nested values the cost follows the change
  instead of the size: a commit takes microseconds instead of milliseconds. Checking a resolver's answer takes a third to a
  twentieth of the time in Swift and half to a tenth in C#, and loading stores about a quarter less. Results, diagnostics and
  failure places are unchanged.
- Only the first 100 unknown references of one store read, load or state document, in the order of the reported errors, carry a
  suggestion in both runtimes, also in `ges document check`, `store export` and `build`; later ones keep code and position
  (specs/Documents.md#references). Reading time so follows the size of the documents: 30,000 wrong references take 0.3 seconds
  instead of more than a minute.
- `#sourceFailed` leaves the key of a keyed transaction or change request free, so a repeat runs anew instead of repeating the
  failure (specs/HostRuntime.md#idempotency-keys). This includes a native source whose `Commit` throws, which so promises that it
  kept nothing.
- A native source that fails while a host checks a change request rejects the request with `#sourceFailed` in both runtimes: an
  ordinary error while it lists or resolves entries, or an invalid answer, as for `LoadStores` (specs/HostRuntime.md#change-requests).
  Nothing changes, the key stays free, and the rest of the frame goes on; the failure ended `RunToCompletion` with
  `runtime.handleResolveFailed` or `runtime.invalidHandleState`, and the host refused to load and print stores afterwards. A
  compensation whose source fails answers `#conflict`, `GesChangeCheck.Check` gives `SourceFailed` instead of throwing, and a failed
  source is no longer reported as `#conflict` when a base mismatched too. A fatal error still reaches the application with its own
  code, now with nothing left open.
- `ges bench` warms up with 50 instead of 20 runs by default in both CLIs, because the .NET JIT often reached its last tier only
  during the measured runs. `--warmup 20` gives the former measurement.
- Every error in a script but two is found by the validation, so `Compile` reports all of them at once and no longer the first `compile.*` alone.
  Handlers of codes adapt: `compile.cyclicCallGraph` is `validate.cyclicCallGraph`, once per cycle, also for one that never runs;
  `compile.unresolvedSymbol` for `$name` is `validate.unresolvedConstant` and for a call with labels `validate.missingCallable`; `compile.unsupportedConstruct` for an unknown
  unit is `validate.invalidTypeConstructor`; `compile.numericLimitExceeded` for a count, index or bound of one statement is
  `validate.numericLimitExceeded`. `compile.*` remains for limits of the whole Program (`compile.numericLimitExceeded`) and inline assembly
  (`compile.invalidAssembly`, now also a constant, and `compile.unresolvedSymbol`); `compile.invalidArity`,
  `compile.unsupportedConstruct`, `compile.cyclicCallGraph` and `compile.invalidResourceMetadata` and their constants are gone. The errors of a failed compilation
  stand in one order by position instead of six groups, `Warnings` keeps the warnings also after a failure, and an error no longer brings the errors that follow from it.
- `ges check`, `compile` and `run` print the compiler's warnings to standard error in both CLIs, also with `--quiet` and among the errors of a script that fails, as
  `path(line,column): warning code: message`; no command showed them before. The exit code stays the same, and the interactive
  console and `--scenario` print none. `ges build` prints the warnings of a step again with every build, because a step that
  printed warnings is no longer recorded as up to date (specs/Build.md#incremental-builds).
- The linked schema sets move from Runtime to the Syntax module, in C# to the assembly `GameEventScript.Syntax` with the unchanged namespace
  `GameEventScript.Api`: `GesSchemaSet`, `GesSchema`, `GesBoundSchema`, `GesHandleType`, `GesNetwork`, what describes them and
  `GesSchemaException` (specs/PublicApi.md#schemas). Source code needs no change; compiled C# code and generated schema assemblies must be built again. In C#
  `CheckDocument`, `CheckExtensions`, `CheckExternalTypes`, `GesHandleKey.Takes` and `GesHandleType.CreateHandle` and `IdValue` are extension
  methods now, which are called as before but found by reflection on `GesSchemaDocuments`, `GesRegistryChecks` and `GesHandleTypeValues`. The C#
  packages `GameEventScript.Network` and `GameEventScript.Network.Sockets` name their dependency on `GameEventScript.Syntax` directly. Swift
  Runtime re-exports the types.
- `GesHandleAccess` moves from Runtime to the Syntax module in the same way, and in Swift `GesMessageSignature` too, where it stands in C# already.

### Fixed
- `x is :Record`, a record field of the type `:Record` or `:List(:Record)` and a record named `:Quantity(m)` are errors at their place
  (`validate.invalidTypeConstructor`, `validate.duplicateType`). They passed the checks, and then the compiler ended with
  `GesProgramFormatException` (Swift `GesProgramFormatError`), the C# CLI with a stack trace. So did a wrong name in inline assembly, as in
  `LoadTag x, 'a b'` or `CastCustom x, a, 'record'`, which is `compile.invalidAssembly` now. `CastCustom`, `CheckCustomType` and `MemberAccess` import a
  handle type that nothing else names. A Program of the compiler that its own validator refuses is `compile.invariantViolation`.
- Both compilers accept the same line breaks: C# takes the `[` of `:List[...]` on the next line, as Swift and `:Dice[...]` did, and Swift takes a line
  break behind each word of `clamp a between b and c`, and between `-` and `9223372036854775808` in inline assembly, as C# did.
- Swift reports an error of a field inside a nested explicit form of a document at that form, as C# does: in `:Record('U', :Map([a: 9]))` at the
  `:Map`, no longer at the `:Record`.
- A compilation of several sources reports the errors of every source, in the order of the sources, instead of the syntax errors of the first
  broken one alone (specs/Diagnostics.md#compiler-diagnostic-collection).
- A constructor of an external type with labels no constructor of the type has, such as `:Box(lower: a, size: b)`, is
  `validate.invalidTypeConstructor` at the constructor in both ports, once for each and beside the other errors of the program; the text names the
  constructors of the type. C# reported `compile.unresolvedSymbol`, and both ports only the first one, after everything else was correct.
- An object pattern means the same in both compilers (specs/Language.md#dice-patterns-and-object-matching): only non-empty brackets such as
  `[a: 1]` directly behind the colon are a nested pattern, everything else is a value compared with `=`. C#: `units[:has [tags: []]]` finds only
  elements whose `tags` are the empty List; it found every element. Swift: `units[:has [at: ([a: 1])]]` finds only elements whose `at` equals
  the Map; it also found those with more keys, and `([:])` found every element. Both take Lists and `[:]` as values, as in `[tags: [1, 2]]`, which were `parse.syntax`.
  Swift refuses an entry without a value, as in `[:has [a:]]`, and an operator or selector behind a nested pattern, as C# does.
- Swift: a List or Map literal after `[:has [...]]` in the same source compiles; it was `parse.syntax`.
- Swift evaluates the arguments of an external constructor in the order they are written, as C# does, not in that of the declaration:
  random draws in the arguments give the same values in both ports, and both compile to the same bytes.
- A state whose schema has a `:List` without an element type no longer takes values in it that no document can hold, such as a `:Box`, in both
  runtimes, as it already was for a `:Map`: a `transaction` rejects with `#fieldRule`, and a resolver's answer is refused. The entry was stored,
  although no store file could give it back. The check of free data in a state now meets a part that occurs many times once; a `:Map` of nested Lists that share
  their parts could keep it busy without end.
- A value of a union with a handle Map, such as `:Map(@Target → :Number) max 4 | :Boolean`, encodes in all three runtimes. Encoding refused
  every such Map with `wire.typeMismatch`, and a Number without a unit was taken for one. A Map that fits no schema of a union with a
  handle type, such as `:Contact | @Target`, reports the error of the last schema instead of one about the handle, as specified.
- A source that passes a [numeric limit of the program format](specs/BinaryFormat.md#numeric-limits), such as 65,535 instructions, is
  `compile.numericLimitExceeded` in both compilers, at the declaration that passes it. The C# compiler ended with an unhandled
  exception, or reported `compile.invalidResourceMetadata` for too many registers; the Swift compiler refused programs of 65,535
  instructions and ones that fit only after optimization. A `transaction` verb on a List with a bound above 65,535 and a deferred send
  whose entry goes to an argument behind the first 255 are refused with `validate.numericLimitExceeded`: the Swift compiler cut the List bound to 16 bits,
  and both compilers dropped the entry.
- Swift: the message of a send in an expression and of `:Message(...)`, the expressions in the clauses of a selector, such as `a[:select x => …]`,
  and the range of a generated collection count as levels of [nesting](specs/Language.md#source-nesting-limits), as in C#, and the operands
  of an `assembly` block no longer count for the block; a source at the limit of 32 levels compiled in one port only. The tags of
  `:Message(...)` count in both ports. `parse.sourceNestingExceeded` stands at the same place in both.
- C#: a `:Quantity(s)` of the least Int64 is no Duration, as any other beyond the bounds of a Duration: converting or adding it gives `nothing`.
  It ended the handler with an overflow. `new GesDuration` with such a part throws an `ArgumentOutOfRangeException`.
- Both compilers emit the same bytes for a generated collection inside the source of another one and for selectors with one name over the rows of
  `[:cartesian ...]`, `[:zip ...]` and `[:entries]`, such as `[:select pair => pair]`; the results were the same. C# reads the bindings of
  `[:map x, y by key => value]` once instead of twice.
- C#: `emit on change of` takes a guarded choice and a `default` of handles, as Swift does, instead of `validate.invalidWatch`: their type is
  not known before they run.
- Swift: the value an `accept` or `reject` gives has no position in the SourceMap, as in C#; the code is unchanged.
- C#: a Program that reads the values or entries of a store only through a projection, as in `@Target(:Named)[:values]`, fails loading with
  `link.missingHandleResolver` on a host without a resolver for the type, as specified and as in Swift; it loaded.
- Swift: writing a Program with many debug symbols no longer takes quadratic time.
- Swift: a guarded choice may have a line break before the `when` of a later branch, as in `10 when a, 20` with `when b` on the next line, as
  specified and as in C#; it was refused.
- `ges build` of the Swift CLI prints compile errors of a failing step as `dotnet ges build` does, without `[program=…, symbol=…]` behind them.
- Generated C# code creates its schema set, bound schemas, networks and handle types once when several threads use it for the first
  time. Two threads could get two different sets, after which a projection, store or document of one set was refused by the other,
  such as with "is no projection of". Generate the C# files again; Swift and TypeScript output is unchanged.
- C#: `min of` and `max of` order Bytes byte by byte and behind Lists and Maps, as in Swift; they took the first of two Bytes and
  ranked Bytes like Ranges. C# also orders handles by their key there, and both runtimes keep the first of two values without an
  order, such as a Range and a Series or a handle (specs/Language.md#prefix-intrinsics-and-selectors).
- C#: `:Range(...)` takes a Percentage as its ratio, as in Swift and as `from 0 to 1 step 50%` does, also in `parse` and documents; it
  gave `nothing`.
- `in`, `∉`, `in values of`, `starts with` and `ends with` with the literal or constant `nothing` give the same as with a variable in both
  compilers: `nothing in [1]` is `false` and `nothing in [nothing]` is `true`; both were `nothing`
  (specs/Language.md#lookup-and-membership).
- `div` rounds down in both compilers where they compute it after other steps, as in `(min of -7) div 2`, which gave `-3` instead of `-4`.
- C#: a power with the constant base -9223372036854775808 compiles; the compiler ended with an unhandled exception.
- Generated C# models with a `:Map`, a `:List` without an element type, a `:HandlerSet` or a dependent field did not compile when generated without
  `--values` or `--bindings`: the file lacked `using GameEventScript.Runtime.Values;`.
- `validate.forbiddenInChangeRequest` of a send, `transaction` block or verb statement points at that statement in both compilers instead of
  the start of the source.
- A product or sum of constants beyond the binary64 range gives `infinity`, as the same calculation with variables does, instead of `nothing`.
- C#: a `.gesb` whose change request handler reaches a forbidden instruction fails with `InvalidProgram`, as specified and as in
  Swift, instead of `InvalidCallAddress`.
- A `transaction` block whose handler never reaches its end is closed at once in both runtimes: after a runtime error or a runtime limit
  inside the block, or a `Reset(keepStorage: true)` while its handler was paused there, `PrintStores` and `LoadStores` threw as if a
  handler were still paused, until another block ran. The block writes nothing, and the committed entries stay
  (specs/HostRuntime.md#transactions).
- A document longer than the limit of 1,048,576 characters that has no `:Store` header is no store file in both runtimes, whatever its
  length: a state document read alone or imported by a store reports `document.limitExceeded` instead of `store.importKind`, and
  `ges document check` names the limit instead of asking for `--schema`. For a store file over the limit `ges document check --schema`
  reports the limit; it reported nothing.
- `:show` of a valid store file no longer lists `document.invalidSchemaHeader` at its header in both CLIs. C#: with `--color` it
  prints the color codes of an error line once.
- `ges store export` names the entry whose state exceeds the limits of value JSON, with `message.resourceLimit`, in both CLIs; C# named
  only a file, and Swift reported `cli.io`.
- `PrintStores` of a host no longer returns a document that the same host cannot load, in both runtimes: one with too many characters or
  items, or a value nested more than 64 levels deep, is refused with `document.limitExceeded` as a `GesDocumentException` (Swift
  `GesDocumentError`). A file saved from it was unreadable at the next start. Inside a commit writer the error rejects
  the transaction with `#documentLimit`, unless the writer catches it (specs/HostRuntime.md#store-document-limits).
- `|`, `&` and `-` keep the handle keys of Maps in both runtimes; they turned them into Texts, so `(m | t)[h]` gave `nothing`. A handle
  and the Text of its characters are different keys, and an equal handle on the right of `|` replaces the left one with its version.
  `map - handle` removes the entry of the handle, and the key lists of `map | list`, `map & list` and `map - list` may hold handles; all
  of these gave `nothing`. `[:union]`, `[:intersect]` and `[:difference]` follow the same rules, and `for key, value in map[:entries]`
  binds the handle instead of its text. C#: `:contains any` and `:contains all` find the handle keys of a Map, and Records whose
  fields have handle keys compare them without versions inside Lists, as Maps do and as in Swift.
- A constant key that starts with `@` and an uppercase letter or a digit, such as `map["@Drone:2"]`, compiles in both compilers and reads
  like the same key in a variable; it failed with `decode.invalidOperand`. On a handle such a key gives `nothing` in both runtimes; in a
  variable it gave a handle that does not exist.
- A change request handler that computes something after a `refuse` in a loop keeps the issues collected so far, in both compilers; it
  could lose them and end as `#undecided`. Programs with such handlers have to be compiled again.
- C#: `emit` and `publish` of an existing Message value with a `with` clause replace the message's tags, as specified and as in
  Swift; they were added to them.
- Swift: a constant key that starts with `@`, such as `map["@id"]`, gives `nothing` on a Map that has such a Text key, as specified and
  as in C# and for a key in a variable; it gave the entry.
- `remove first` in a transaction removes the entry of a binding `first`, whatever the next line starts with; both compilers stopped
  with an internal error. `first` belongs to the verb only when `from` follows on the same line (specs/Language.md#transactions).
- A fatal error that a writable native source throws while `LoadStores` lists or resolves its entries reaches the caller in both
  runtimes, and the load changes nothing. Swift answered `#sourceFailed`; the C# host refused to load and print stores until its next transaction.
- C#: `LoadStores` rejects a load with `#sourceFailed` when a writable native source fails with an ordinary exception or gives an
  invalid answer while the load lists or resolves its entries, as specified and as in Swift; it threw the failure.
- Swift: a keyword as a quantity unit, such as `:Quantity(when)`, is `parse.syntax` at the parenthesis, as in C#, also inside a
  compound unit; it was reported as `compile.unsupportedConstruct` or `validate.invalidTypeConstructor` at another place.
- Extension calls are checked like calls of functions: a repeated argument label, as in `:a.f(a: 1, a: 2)`, is
  `validate.duplicatePublishArgument`, and a function name or label with a subscript suffix, as in `:a.f_1(1)`, `1 is :a.f_1` or
  `:a.f(a_1: 1)`, is `validate.invalidIdentifierCase`. Both compilers built an invalid program; the C# compiler ended with an unhandled exception.
- C#: `is` refuses the extension namespaces `integer` and `degree`, as in `1 is :integer.f`, with `parse.syntax`, as a call does and as in Swift.
- Swift: an extension call is an index in brackets, as in `y[:a.b(1)]`, and selector steps may follow an extension call without
  parentheses, as in `y[:select v => :a.b :reverse]`, as specified and as in C#; both were `parse.syntax`.
- A stored state keeps `nothing` in a required field whose type takes it, such as `a: :Number | :Nothing`, and a document or change may
  leave the field out, as specified (specs/Schemas.md#rules). Both runtimes rejected every load, transaction and change request on
  such an entry with `#fieldRule`. States that could be stored keep their bytes, hashes and printed form.
- Swift: a document or store printed with the line width `Int.max` puts a value with a line feed in block form, as in C#.
- A Map stays a Map in a union with a schema, such as `:Map | :Leaf` or `:Flags(#a, #b) | :Leaf`, where the `:Map` or `:Flags` alternative
  accepts it, as specified (specs/Schemas.md#document-checking): in the state a host keeps, in content hashes and in the bases of change
  requests, also when equal Maps occur at several places. Storing one with fields the schema does not declare failed in C#, and both
  runtimes made others a Record of the schema; TypeScript encodes the first alternative that holds the Map. Printed documents write
  a Record of such a schema as `:Record("Leaf", [...])` where the bare Map would read back as a Map. The hash of a state with such a
  Map changes.
- C#: a Text literal that begins with a colon stays a Text before a dot or a bracket, as in `":ab".length`, `[":count", 1]`, and as in
  Swift; it was read as an extension call or a selector.
- An extension call without parentheses and argument at the end of a line, such as `let now be :clock.now`, no longer takes the next
  line's statement, declaration or schema field as its argument in both parsers, which was `parse.syntax` (specs/Language.md#extensions).
- A test such as `let small be size is 2` ends at its line in both parsers; before a next line with a statement, declaration or
  field it was `parse.syntax`. `or less`, `or more` and an operator on the next line still continue it, as before
  (specs/Language.md#tests-at-the-end-of-a-line). Where such a test ends a function, a computed field or a guarded choice, its range in the
  SourceMap no longer covers the line break.
- In a record declaration, a default, bound or computed value that ends with an extension call without argument no longer takes the next
  field as its argument, and `clamped` and `computed` can name a field that follows another one; both were `parse.syntax`.
- Swift: a line break may stand between `is less` or `is more` and `than`, and after `is at`, as in C#; it was a compile error.
- `link.missingExtension` for a test such as `x is :a.b` covers the test up to the name instead of `x` alone, and a call without
  arguments ends at its name (specs/Diagnostics.md#link-call-sites). The SourceMap of such programs changes.
- Swift: loading a schema set frees what it resolved: a load that fails keeps nothing, and a dropped set is freed once nothing of it is
  used any more, also when its schemas or handle types name each other in a circle, as a recursive `:List` or a state with a handle of its
  own type does. Every failed load whose sources declare schemas, and every set with handle types or such a circle, kept memory. A schema,
  handle type, bound schema or network still works after its set is gone, on any thread.
- Swift: compiling a verb through a projection, such as `set v.name to 'x'` with `v as @Bot(:BotName)`, no longer ends the process when the
  schema set is gone and the state has a parameter or a type that no wire format holds.
- Reading a store whose entries pin each other in a long chain, such as `a: [next: @b~]`, `b: [next: @c~]` and so on, or whose files
  import each other in one, no longer overflows the native stack in both ports, which ended the process: on a stack of 512 KB from
  about 3,000 entries. This holds for `GesStore.Read`, `LoadStores` and `document check`.
- Swift: reading a store frees the entries it read; every load kept about 4 KB per entry.

## [0.7.0] — 2026-12-21

This release lets scripts work with objects that live outside a Program and share them over the network. Handles such
as `@Unit:scout` name objects of the embedding, and resolvers answer their state, typed by a schema and narrowed by
projections. Programs declare internal stores that the host keeps and that only `transaction` blocks change, all or
nothing; store documents (`.gesd`) load, check and print them. Network sessions carry stores: the owner answers
indexes, resolves and subscriptions, pushes only what changed, applies party values and visibility rules and takes
change requests; sessions reconnect and resume. Further themes:

- Leases record who works on an entry, and a host keeps its own storage of handle types that native code reads directly.
- Seven date and time types (`:Instant`, `:DateTime`, `:Date`, `:Time`, `:YearWeek`, `:YearMonth`, `:Duration`) in
  scripts, schemas and documents.
- Ids of several values, named types, type values, handler sets, block documents and many computed-field additions in
  schemas.
- A TypeScript client (runtime and network client end, prepared but not yet published to npm) and TypeScript output of
  `ges schema generate`.
- `ges build` and `ges launch` run the steps of a `build.gesd` file, incrementally and with `--watch`.
- Named timers, heartbeats and deferred sends (`emit on change of …`), `Host.Reset()`, twenty new physical units
  (UnitIds 31 to 50) and faster VMs, lazy Records and lazy model values.

The [feature stability](docs/guide/distribution/Packages.md#feature-stability) table states what is settled: network
ends, reconnecting and resuming, transports and pairs, handles and resolvers, stores over the network, store documents
and transactions on internal stores are stable; change requests, leases, the host's own storage of handle types and
reading it from native code, ids of several values and the date and time types are previews that may still change;
the bytecode format is not promised between releases.

### Added
- Date and time values (specs/Semantics/Time.md): seven built-in types `:Instant`, `:DateTime`,
  `:Date`, `:Time`, `:YearWeek`, `:YearMonth` and `:Duration`, without time zones, over the years 0001 to 9999 in
  milliseconds. They read the ISO 8601 extended and basic forms, week and ordinal dates and offsets (`:Date("2026-12-16")`,
  `"20261216" as :Date`, `:Instant("2026-12-16T10:30+01:00")`, `:Duration("P1Y2M3DT4H")`) and write only the extended form;
  `as :Text` gives the constructor form, the part `iso` the bare text. Constructors take numeric parts (`:Date(2026, 12,
  16)`, `:Duration(weeks: 2, hours: 36)`), combine a date and a time, and convert between a moment and a local date-time
  with an offset of ISO text, an exact Duration or a seconds Quantity. Parts include `weekday`, `week` and `weekYear` of the
  ISO week-numbering year. A Duration keeps months, days and milliseconds apart with one sign, so `P1D` and `PT24H` differ;
  dates add months clamped to the month's end, every other mix gives `nothing`, values of one type compare, sort after
  Bytes and hash by their parts, and `emit after`, named timers and `every` take an exact Duration. Product JSON writes
  `{"type":"Date","value":"2026-12-16"}` and reads only that canonical text. Constant arguments that make no value are
  `validate.invalidTypeConstructor`. C# has the value types `GesInstant`, `GesDateTime`, `GesDate`, `GesTime`, `GesYearWeek`,
  `GesYearMonth` and `GesDuration` with parsing, text, parts, arithmetic and `DateOnly`-compatible day numbers, and
  `GesValue` factories and accessors; Swift has the same value types as `Codable` structs with throwing initializers,
  `adding`/`subtracting` and `GesValue.date(_:)` and its siblings. Bytecode gains the type kinds `0x40..0x46` and
  `ConstructData` up to eight parameters; existing Programs stay byte-identical. In `.gess` (specs/Schemas.md#date-and-time),
  the seven types are field types with ISO text bounds and defaults (`due: :Date between '2026-01-01' and '2030-12-31'`,
  `remindAt: :Time default '17:00'`) and `:Duration exact` or `:Duration calendar`; each value encodes as its count with a
  range (a Date in 22 bits, a Time in 27), a Duration as its parts. Documents checked against a schema read such a field
  from quoted ISO text (`due: '2026-12-16'`) and print it so. The generation and model layouts describe the fields
  (`date`, `duration`, ...), and every CLI generates them in C#, Swift and TypeScript wire and model code as the runtime's
  value types, writing a value outside the field's range or a Duration part its form excludes as `wire.outOfRange`. Both
  bridges convert the value types in external fields and extension arguments and results, and Swift's `@GesField` infers
  their types. C# adds `GesDateTime.FromMillisecondCount`, `GesTime.FromMillisecondOfDay`, `GesYearWeek.FromWeekCount` and
  `GesYearMonth.FromMonthCount`, Swift the matching throwing initializers and `init()` at the zero count. The TypeScript
  client has the seven classes with canonical `parse` and parts, `GesValue` factories and accessors, product JSON and
  schema values; its entry point `@gameeventscript/runtime/time` reads every text form, makes values from their parts
  (`dateFrom`, ...), gives the ISO week and adds the arithmetic and comparison. Its runtime budget grows by 2 KiB to 32 KiB, the client budgets to 59 and 64 KiB.
  Transactions change date and time fields (specs/Language.md#date-and-time-verbs): `set` and `append` cast to the field's type,
  also on external types, whose owner casts routed operands; `add` and `subtract` take a Duration (`add :Duration('P1M') to
  task.due`), `raise` and `lower` keep the later or earlier value; a result that is `nothing` and an operand these verbs do not
  take are `#typeMismatch`, and `scale` is `validate.invalidVerb`. Change checks and change bases handle such fields, and printed
  stores load back. The standard host library gains `:host.now()`, the `:Instant` of the host's wall clock, read once per logical
  message (specs/HostRuntime.md#wall-clock); C# `IGesWallClock`, `GesSystemWallClock`, `GesVirtualWallClock` and
  `GesHostBuilder.WithWallClock`, Swift `GesWallClock`, `GesSystemWallClock`, `GesVirtualWallClock` and `withWallClock(_:)`.
  Computed schema fields compare date and time fields of one type and read their numeric parts as whole numbers with fixed
  ranges (specs/Schemas.md#computed-date-and-time): `late: :Boolean computed by done has value and done > due`, `weekday:
  :Number integer computed by due.weekday`; ordering Durations needs both `exact`. Both runtimes and the TypeScript schema value
  codec evaluate them, the TypeScript codec once `@gameeventscript/runtime/time` is imported, which `time` gains `days` for, and
  every generator emits them in all three languages; computed fields still never read `:host.now()`.
- Ids of several values (specs/Schemas.md#ids-of-several-values, guide "Name an object by several values"): in `.gess`, a handle
  type may have a List or a schema as its id, `handle @Page of :Page with id :PageQuery`, for a search result named by its
  tags, filters and page number. The fields are Texts, Tags, Booleans, whole numbers with a range, numbers, percentages and
  quantities with a range and a `step`, and Lists of them, which count as sets. `GesHandleType.CreateHandle(value)` (Swift
  `handle(_:)`) makes the handle and `IdValue` (Swift `idValue(_:)`) gives the value back. The id stays a Text, the JSON of
  the value in its one canonical spelling, and the wire, documents, store files, hosts and network stores refuse every
  other spelling, so one question never has two entries. Types with a root take such an id too. The generation layout
  carries the id's form, and handles generated by `ges schema generate` in C#, Swift and TypeScript hold the canonical text
  as `IdText` (`idText`), build from the id's value (`FromIdValue`) or a List's typed elements, give them back (`IdValue()`,
  `Id`), and their readers refuse another spelling with `wire.invalidText`. `GesHandleKey.Takes` (Swift `takes(_:)`) is public,
  and the TypeScript entry point `@gameeventscript/runtime/handle-id` offers `createHandle` and `idValue` over a layout's
  handle type; the TypeScript client runs the network cases of such ids. Scripts read `h.@id` as the List or the Record, with
  units, also a root's in `root`, and a statically typed read needs the type registered like a state read
  (`link.missingHandleResolver`); `h as :Text` gives the text form. Types with a Number
  or Text id keep their canonical form, hash, bytes and generated code.
- Computed fields of schemas that are whole numbers (specs/Schemas.md#computed-integers): `passed: :Number integer computed by
  checks[:count check where check.done]`, also for a `:Quantity(u)` and with `optional`. Loading proves from the declared
  ranges that the expression is whole and stays within Int64, and refuses any other with `schema.invalidExpression` at the
  part that is not. Generated code then gives the property an integer type: C# `long`, Swift models `Int` or `Int64` by its
  proven range and wire records `Int64`, TypeScript `number` or `bigint`. A `type at` value at such a field is whole. The
  descriptions have `IsInteger` (Swift `isInteger`) and the generation and model layouts `integer`, `lower` and `upper`.
  Schemas without the word keep their canonical form, hash, layout and generated code.
- Counts and tests with a condition in computed fields of schemas (specs/Schemas.md#computed-selectors): in `.gess`,
  `steps[:count step where step.active]` counts the elements that pass, and `steps[:any step where step.active]` and
  `steps[:all step where step.active]` test them, also in the rules of filtered projections and of visibility. They mean what
  they mean in scripts: a condition that gives nothing does not pass, and an empty List gives 0, false and true. All
  runtimes and the generated C#, Swift and TypeScript code evaluate them. `:filter` stays out of schemas, and its error names
  the count with a condition. Schemas without them keep their canonical form, hash and generated code.
- Leases (specs/HostRuntime.md#leases, guide "Let one client at a time edit an entry"): who works on an entry is now data of its owner.
  - In `.gess`, `handle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s` declares the *lease type* of `@Workflow`,
    with a record of the application for the holder. `idle` lies between 10 seconds and 24 hours, `grace` between 0 and 1 hour.
    Elsewhere the type is a keyed type with the same canonical form and hash, which the times are no part of.
  - `GesLeases` in the C# and the Swift Runtime keeps the leases of one type in memory, without a script host or a network. Sessions
    acquire, prolong, take over and release them with change requests, the application's `IGesLeasePolicy` (Swift `GesLeasePolicy`)
    decides who gets one with which record, and a lease ends after `idle` and `grace`, with its session and with its entry. A change
    request against another session's lease is rejected with the new reason `#leased` (`GesTransactionReason.Leased`) and issues.
  - A network server end takes the leases with `AddLeases` (Swift `addLeases(_:)`), a lone connection with `UseLeases` (Swift
    `useLeases(_:session:)`). Each client then has a session that follows its connection, resuming included, requests are checked
    for rights and leases, and every lease that begins or ends is pushed, but only to clients that see the leased entry. The side
    that owns a lease type must own its root, else `schema.invalidRoute`.
  - A script host takes them with `WithLeases` (Swift `withLeases(_:)`): scripts read and watch the lease type as a read-only source,
    the host checks each change request once more before its validators, with the session the request names (`LeaseSession`,
    `WithLeaseSession`), answers the compensation of a leased entry with `#conflict`, and ends the lease of an entry it removes.
  - `GesLeaseView` in the C# and the Swift Network package and in the TypeScript entry point `@gameeventscript/network/lease` shows
    a client whether it, somebody else or nobody holds the lease on an entry, why its own was lost and why a request was refused,
    and sends the requests with `acquire`, `takeOver`, `acted` and `release`.
- Checked slots for UI components (specs/Schemas.md#conditions-of-a-name): in `.gess`, `name in f` takes the
  conditions `when t (#a, …)` and `or first`, such as `slot: :Tag max 32 name in slots or first when kind (#slot)
  optional`. With `when` only a record whose closed Tag `t` holds a listed tag names an entry of the List, while every
  other record holds a plain Text or Tag; with `or first` a name left out stands for the first entry, which must
  exist. Documents, stores and host loads check both, neither decides which alternative a union takes, and bytes and
  generated types do not change. `h.l` names a List in the entry that the handle field `h` names
  (specs/Schemas.md#names-in-another-entry): `number: :Tag max 32 name in view.parameters` is a parameter of the used
  view, and `children: :List(…) covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)`
  has the children fill its slots, each once and every one that is not `optional`. `@X in :P`
  (specs/Schemas.md#restricted-handles) names only an entry that passes the rule of a filtered projection, such as a
  view that needs no slot filled, also in a union alternative, a List or with `when t (#a, …)`; another entry is the
  new `document.invalidEntry`, and the handle still reads the full state. Reading a store checks what names another
  entry after all entries, across files and in circles, and reports every misfit at its position with the place of the
  used entry, in `GesStore.Read`, `ReadState`, `ges document check`, `store export` and `build`; hosts, commits and
  the wire check none of these. `GesSchemaType.AnchorList` holds the List and `Within` the projection. Schemas without
  the clauses keep their canonical form and hash.
- Long fields in schemas (specs/Schemas.md#clauses-across-lines): in `.gess` a line break, comments and blank lines may
  precede each clause of a field and its type, such as `max`, `covering`, `path in`, `between`, `optional`, `block`, `default`
  and `computed by`, also in message arguments, named types and handle ids, and the `where` of a projection. A word before `:` at the start of a line stays
  the next field, so every schema keeps its meaning, canonical form and hash. `ges schema format` writes a schema field or
  named type that is wider than 100 characters with its clauses on lines of their own.
- Ordinals of generated Swift tag enums (specs/Schemas.md#model-types): every closed Tag's enum and the `Member` enum of a
  model message set has `ordinal`, its place in declared order (`UInt8`, above 256 cases `UInt16`), and hashes by it instead
  of by its text, so sets and dictionaries keyed by tags are faster; raw value, `Codable`, GES values and documents keep
  the text. C# promises the same place as `(int)tag`; C# and TypeScript output does not change. Regenerate checked-in Swift
  models; a hand-written `ordinal` or `hash(into:)` in an extension of a generated enum no longer compiles and is to be
  deleted. Generated Swift types may no longer be called `Hasher` or `UInt16`.
- Swift `GesTagSet<Tag>` (specs/PublicApi.md#tag-sets): a set of tags as one 64-bit word, a trivial value with array
  literals, the operations of `SetAlgebra` and conversion from and to `Set<Tag>`, which never allocates and tests a member
  with a shift and a mask. Its tags adopt the protocol `GesTag`, as generated tag enums of at most 64 cases do. In C# a
  mask of `1UL << (int)tag` serves the same purpose.
- Generic code over generated models (specs/Schemas.md#generic-code-over-models): every generated message model and every
  model of a message set with parameters adopts `IGesMessageModel` (Swift `GesMessageModel`) and names its message with
  `MessageName` (Swift `static let messageName`), the declared name without message suffix or namespace, so a library can
  register handlers by model type. Swift `GesModel` requires `init(gesValue:)`. In C# every message model and every schema
  model with values has a static `ModelReader`, a `GesMessageModelReader<T>` or `GesModelReader<T>`, which generic code
  takes as an argument, because a C# 9 interface cannot require a static method. A message argument or set parameter named
  `messageName`, and in C# also a field, argument or parameter `modelReader`, is `generate.nameCollision`. Regenerate
  checked-in models; hashes, layouts and bytes stay, and TypeScript output does not change.
- `GesNetworkServerEnd.PollValues` with `IGesNetworkValueHandler` (Swift `pollValues(_:)`,
  specs/Network.md#decoded-messages): a second poll of the untyped server end that reports the events of `Poll` with each
  message decoded as a `GesValue`, so a library can serve any network without generated wire code. A message that does not
  decode closes its client, as on a typed end, and never reaches the handler. The guide shows a
  [generic server](docs/guide/Network.md#11-generic-servers).
- `GameEventScriptHost.Wants(name, tags)` and `HandlerRevision` (Swift `wants(_:tags:)` and `handlerRevision`,
  specs/HostRuntime.md#message-semantics):
  asks whether a current registration of the name, or an `undeliverable` one, accepts the tags by dispatch's tag filters,
  without building or receiving a message; a false answer means `Receive` refuses every such message until
  `HandlerRevision` changes, which happens only on a successful Load, detach, native subscribe and unsubscribe, a successful Start and
  Reset. Tags are a `GesMessageTags` or tags as given; neither form allocates. C# dispatch now compares a message's
  normalized tags directly instead of normalizing each filter tag again, which makes tag-filtered dispatch faster (about
  190 to 115 ns per received and dispatched message with four filtered handlers).
- Lazy handle states and model values (specs/HostRuntime.md#model-answers, specs/Schemas.md#lazy-model-values): the
  generated `ToGesValue()` (Swift `toGesValue()`) of every model type of a schema gives a lazy Record over its generated
  source, a snapshot of the model taken when it is called (C# copies the fields, Swift the struct); computed fields are
  evaluated with the snapshot, and a record whose computed field or `:Nothing` union alternative gives `nothing` gives the
  eager Record, which keeps that entry. Every record of such a schema that a field holds directly, optionally or as a List
  element at any depth is a lazy Record of its own over a snapshot taken with the outer one, also in message arguments, so a
  List of records is a List of lazy Records whose `[:count]` converts no element; records in Maps, unions and handle Maps,
  `ToStoredValue()` and the TypeScript output stay eager. A
  resolver's model answer whose value is such a lazy Record stays lazy in the host: scripts read a handle member by the
  field index each linked Program caches per name and shape, without building the state (Swift no longer builds the full
  map on the first member read); an unfiltered projection of a lazy state is a lazy Record over it; a state versioned by
  value is never built by the host. A script's whole-record use of a lazy state costs one execution step per declared
  field, once per lazy Record and charged to the host that last received it or a lazy Record holding it, also when several
  Records share it, while maps the host builds for itself (checks,
  projections, filter rules) cost nothing and the `hash(#ges)` content hash builds none. Collecting the Lists of handles
  a message holds reads only the handle and nested fields of lazy Records. Scripted conformance resolvers answer `model`
  literals (capability `lazy-records`). Reading one field of a 19-field handle state with a new revision per tick now
  costs 312 instead of 1,672 bytes in C# (0.58 instead of 1.39 µs) and 4 instead of 12 allocations in Swift (2.0 instead of
  6.8 µs). A whole use of a nested lazy Record (`as :Text`, equality, storing it) costs one step per declared field of that
  record, once; field reads cost nothing. Reading one field of a nested 16-field record of a state with a new revision per
  tick now costs 1,656 instead of 3,624 bytes in C# (0.53 instead of 1.84 µs) and 14 instead of 30 allocations in Swift
  (1.8 instead of 8.1 µs); counting a List of eight such records reached through a Map of part handles costs 12,072 instead
  of 27,816 bytes in C# (2.4 instead of 12.2 µs) and 87 instead of 202 allocations in Swift (7.7 instead of 56.3 µs). A
  read the resolver answers unchanged allocates nothing in either port (0.21 µs in C#, 0.50 µs in Swift). Swift locates
  the parts of each handle type text once per linked Program, so a handler's handle parameters cost 0.12 instead of
  0.23 µs for three of them and a tick of 64 handlers with five handle parameters each 34 instead of 45 µs.
  Regenerate checked-in models.
- Lazy message arguments (specs/Schemas.md#lazy-model-values): a generated model message or set passes each model record
  an argument holds, directly, optionally or as a List element, as a lazy Record over a generated source
  (`<Schema>__Source`), a snapshot taken when the
  message is built (with computed fields as for model values above), and binds its values to a signature and tags held
  once (`GesMessageSignature.CreateMessage`, Swift `makeMessage`); closed tags convert through one checked Tag value per
  case. `init(message:)` and `FromMessage` take such a Record back without reading a map (Swift returns the held copy,
  C# a new model of the snapshot). Messages equal, hash and serialize as before. Building and queueing the 16-field
  `Sensed` message now costs about 0.45 µs and 760 bytes in C# (eager before: 0.9 µs, 2,636 bytes) and 0.7 µs and 8.5
  allocations in Swift (3.75 µs, 23.5); reading all fields still allocates nothing. Generated code now needs the runtime
  of this release; regenerate checked-in models.
- Message derivation (specs/PublicApi.md#message-derivation): `GesMessageTags` holds delivery tags checked once
  (`GesMessageTags.Create(tags)`, `GesMessageTags.Of(message)`; Swift `GesMessageTags(_:)`, `GesMessageTags(of:)`);
  `message.WithTags(GesMessageTags)` merges them without checking again, `message.WithLeadingArgument(name, value, tags)`
  (Swift `withLeadingArgument(name:value:tags:)`) puts one argument in front and checks only its label, and
  `GesMessageSignature.CreateMessage(values, tags)` (Swift `makeMessage(_:tags:)`) binds values to a held signature with
  checked tags. Derived messages equal, hash and serialize like messages created the ordinary way, and lazy Record
  arguments stay lazy. Deriving a delivery from a two-argument message allocates 352 bytes in C# (712 through
  `Create`) and 4 allocations in Swift (9); building the 16-field `Sensed` message from a held signature costs 0.31 µs
  and 784 bytes in C# (lazy through `Create` 0.39 µs, 1,256 bytes) and 0.8 µs and 9.5 allocations in Swift (1.45 µs,
  16.5).
- Lazy Records (specs/PublicApi.md#lazy-records): `GesValue.GesRecord(IGesRecordSource)` (Swift
  `GesValue.record(_: any GesRecordSource)`) creates a Record whose fields an immutable source reads on demand, described
  by a shared `GesRecordShape` with a `GesRecordFieldKind` per field; `RecordSource` (Swift `recordSource`) returns the
  source. Scripts and APIs see the eager Record of the same fields. A script's field read finds the field by an index each
  linked Program resolves once per name and shape and allocates nothing; a whole-record use builds the full map once and
  costs a script handler of the host it is charged to one execution step per declared field
  (specs/HostRuntime.md#lazy-records). Ref and internal-handle checks read only handle and nested fields.
- `--watch` (specs/Build.md#watching): `ges build --watch` and `ges launch --watch` keep running after the first build.
  Both CLIs poll the selected steps' input files, the build file and `build.local.gesd` every 250 ms (size,
  modification time and permissions, then SHA-256; an input named as a symbolic link as the file it points to; file
  patterns are expanded again only when a directory of a watched file changed and at least every 2 s) and, 200 ms after the last change, build the steps that read a changed file and their
  dependents again, skipping what is up to date (`watch: src/a.txt changed, rebuilding.`, `watch: waiting for changes.`).
  Files the build writes are not watched. A failed build keeps watching and builds its steps again with the next change;
  a changed build file is read again (`watch: build.gesd changed, reloading.`), and one with errors prints them and
  `watch: build.gesd has errors; the previous version stays in use.`. A launch restarts a process
  (`process server: restarting.`, then SIGINT, SIGTERM after 5 s, SIGKILL after another 5 s, and its start line again)
  when a step of its `restart` changed its output; a failed build restarts nothing, a process that ends is reported while
  the others keep running, and a reload restarts processes whose command changed, stops removed ones and starts new
  ones. SIGINT ends a watch with 130 (a launch also with 143 on SIGTERM) after stopping a running program or every
  process. `--watch` with `--check` or `--plan` (build) or with `--plan` or `--no-build` (launch) is a usage error.
- Incremental builds (specs/Build.md#incremental-builds): `ges build`, and `ges launch` when it builds, skip a step whose
  key is unchanged since its last successful run and print `<kind> <name>: up to date.`; the summary counts them
  (`Built target dist: 2 steps done, 8 up to date (0.3 s).`). A key is a SHA-256 over the CLI, its version and its
  program files (so a rebuilt development CLI runs the steps again), the step's resolved arguments with parameters and variables, and its input and output files with their
  contents and permissions (set sources, `files`, a `run` step's `inputs` and `outputs`, generated folders by their
  manifest, copy sources and destinations), so a changed source, a hand-edited or deleted output or another `--param`/`--set` runs the step again.
  An input named as a symbolic link counts as the file it finally points to, with that file's content hash and
  permissions, and one that points to nothing matches nothing (`build.noMatch`).
  A `run` step without `inputs` always runs. The keys live in canonical JSON in `.ges-build/state.json` beside the
  build file (with its own `.gitignore`), written atomically after each step; a failed step forgets its key, and a
  damaged or unknown state, also one with a single damaged entry, builds everything. A step's key holds its inputs as
  they were before it ran, so an input edited while the step runs (also by the step itself) runs it again in the next
  build or `--watch` round. Each record takes an exclusive lock on `.ges-build/state.lock`, reads `.ges-build/state.json`
  again and changes only its step's entry, so builds of one build file running at the same time, also from both CLIs,
  keep each other's steps. `--force` (build and launch) runs every step; `--check` and `--plan` ignore
  the state. `force` joins the names a launch parameter may not take.
- `GesStore.ReadState` (Swift `GesStore.readState`, specs/Documents.md#state-documents) reads a state document of a
  handle type alone, against stores already read: every reference names the complete id in the store of its type, the
  document's own type included (`[use: @chassis.rover.basic]`), pins carry the entry's content hash, and errors are
  reported together as for a store read (`store.unknownReference` with a suggestion; `store.importKind` and
  `store.importType` for a document that names no or another state). Both CLIs' `document check` reads a state
  document beside the store of its type, such as a loadout `:Schema(:Composition)` with `[use: @chassis.rover.basic]`
  checked together with `:Store(@Composition)`, after the stores this way, its references naming the entries of the
  stores read.
- `ges document check --param name=literal` (repeatable) binds the parameters of the schemas of `--schema`, checked
  like `ges build --param` (`build.unknownParameter`, `build.parameterType`, exit code 2); a `documents` step of
  `ges build` now passes every parameter value of its set.
- `ges launch` (specs/Build.md#launches): both CLIs build a launch's target (unless `--no-build`) and start its
  processes together, filtered by `systems`, each without a shell in a process group of its own, and print each output
  line as `<process> | <line>` on the stream it was written to. Parameters follow the launch's name (`--port 47100`,
  `--port=47100`, a flag as `--trace`) and replace `{name}` in the processes' texts beside the variables; an argument
  that is exactly an empty parameter is left out; arguments after `--` go to the process marked `rest`, otherwise to
  the first. When one process ends, or on Ctrl-C or SIGTERM, every process group receives SIGINT, after 5 s SIGTERM and
  after another 5 s SIGKILL (a second Ctrl-C kills at once); the launch waits until everything the processes started
  has ended. Exit codes: the ended process's code (`1` for a signal, reported as `build.processEnded`), `1` for file,
  build and start errors, `2` for usage errors and `build.unknownLaunch`, `130` and `143` for SIGINT and SIGTERM.
  A launched process that ended and whose process group was seen empty is never signalled again, so a reused process
  id of another group receives no signal. An argument ending in `.gesd` right after a parameter `--name` is the
  parameter's value when another `.gesd` argument or `build.gesd` in the current directory gives the build file (`ges
  launch play --map arena.gesd`); after a flag, an unknown name, or without another build file it is the build file, and
  the usage error then says so (`x.gesd was taken as the build file, so --name has no value; write --name=x.gesd if it
  is the value.`). Without a name it lists the launches; `--plan` prints the build's plan and the processes' command lines; `--watch` keeps the
  launch running (see `--watch` above). The build validation now also rejects a launch parameter named like a variable
  or `set`/`plan`, a flag without `value` or with `default`, a parameter with `value`, and more than one `rest` process.
- `ges build` (specs/Build.md#running-a-build): both CLIs run a build file's own steps (`generate`, `layout`, `hash`,
  `schemas`, `documents`, `scripts`, `compile`, `export`) in process, in dependency order (`after`, `useSchemas`,
  `useModels` and outputs that another step reads), for the named targets and steps, the target `default` or every
  step. `--check` writes nothing and fails on outdated files, `--plan` prints the equivalent `ges` commands,
  `--keep-going` continues past failed steps and `--param [set.]name=literal` overrides set parameters. File lists take
  `*`, `?` and `**` patterns; `compile` keeps each script's path below the pattern's fixed directory. The build
  validation reports `build.duplicateName`, `build.invalidStep`, `build.invalidReference`, `build.cycle` and
  `build.outputConflict` with line and column before any step runs; running reports `build.unknownTarget`,
  `build.unknownParameter`, `build.parameterType`, `build.noMatch` and `build.stepFailed`. Exit codes 0, 1, 2 and 130.
  Both CLIs print the same text; `scripts/test-cli-build.py` checks them against shared expectations. Steps, plans,
  errors, paths and `.ges-build/state.json` order text by Unicode scalar value (specs/Semantics/Determinism.md#text-order).
- `ges build` runs `run` and `copy` steps and replaces variables (specs/Build.md#run-steps, #variables): a `run` step
  starts its program without a shell (a bare name from `PATH`, on Windows with `PATHEXT`), in `directory` with its
  `environment` entries and standard input from the null device, prints `run <name>: <command>`, each output line as
  `<name> | <line>` on the stream the program wrote it to, and `run <name>: done.` or `failed with exit code N.`; under
  `--check` it is skipped unless it says `checks: true`. A `copy` step copies `files` less `exclude` into `folder`
  below `base` or the pattern's fixed directory, writes only files whose bytes or permissions changed, keeps the
  executable permission, and with `clean` removes what no copy step into that folder copies; copy steps may share a
  folder. `{name}` in texts and paths takes `--set name=value`, the declared environment variable, the gitignored
  `build.local.gesd` (`:Schema(:GesBuild_Local)`), the value for this system or the default; `{system}`,
  `{architecture}`, `{exe}` and `{root}` are built in, `{{` and `}}` escape braces. New codes `build.unknownVariable`,
  `build.missingVariable` (only for steps that run), `build.variableType`, `build.programNotFound`,
  `build.unsafeArgument` (Windows `.cmd`/`.bat` arguments with `"&|<>^%`) and `build.unsafeClean`; `build.unsupported`
  is gone. Ctrl-C kills the running program with everything it started, removes the build's temporary folder and exits
  with 130. `--plan` prints run steps as shell lines and copy steps as `copy <name>: … into <folder>`.
- Build files and built-in schemas (specs/Build.md): the schema `:GesBuild` with its `:GesBuild_…` types describes build
  files, documents with the header `:Schema(:GesBuild)` that list schema sets, steps (`generate`, `layout`, `hash`,
  `schemas`, `documents`, `scripts`, `compile`, `export`, `run`, `copy`), targets, launches and per-machine variables;
  a file-list entry that may match nothing is marked `[optional: 'path']`. Both CLIs embed the schema as generated
  models and resolve a header that names it without `--schema`: `document check`, `document format` (also `--blocks`)
  and the console's `:show` check build files, and a schema of `--schema` with the same name comes first. `ges schema
  builtin` lists the built-in schemas and `ges schema builtin GesBuild` prints the source.
- Keyed Lists of a union of schemas (specs/Schemas.md#dependent-fields): `name in f` may name a List whose element is a
  union of schemas, written in place or through a named union, such as `steps: :List(:Generate | :Run)`, when every
  alternative has one `key` field of the same name and kind (all `:Text` or all open `:Tag`); a key of another name or
  kind, an alternative without a key or one that is no schema stays `schema.invalidRoot`, now with a detail that names
  the reason. In documents an entry of any alternative declares its name, written as a block, a lone word or a Map,
  also before it is checked, names are unique across alternatives (`document.duplicateName`), an unknown name is
  `document.unknownName` at the value, and `type at` a name takes the `:Type` field of the entry's alternative. Root
  lists (`with roots`) stay Lists of one schema. Canonical forms, hashes, wire format and generated code are unchanged.
- Reconnecting and resuming network sessions (C#, Swift and TypeScript clients; C# and Swift servers;
  specs/Network.md#reconnecting, #resuming; guide: docs/guide/Network.md#10-reconnect-and-resume). **Reconnecting.** A
  client end created with a reconnect policy (C#, Swift and TypeScript `GesNetworkReconnect`) connects again when its
  established session loses the transport (`network.transportClosed`), times out (`network.timeout`) or the server
  closes it with the new code `network.restarting` (C# `GesNetworkServerEnd.Close(detail, reconnect: true)`, Swift
  `close(_:reconnect:)`); a kick, a refusal, every other error and a session that never reached `connected` stay final,
  and without a policy every drop is final. The policy holds whole microseconds: first delay (500 ms), growth factor in
  percent (200 %), largest delay (30 s), attempt limit (0 for none) and jitter (0 to 20 %, 20 % by default, drawn from
  the system random generator or deterministically from the options' insecure test key seed), and whether to resume
  (true). The connection is `suspended` meanwhile (new state) and every class of send, publish, tick, transfer, store
  and change request and subscription queues within the usual limits; the end reports the new events `reconnecting`
  (attempt, delay, the drop) and `reconnected` (security, `resumed`), or the ordinary final `disconnected` after its
  last attempt; `close` stops it. The token of the next attempt is set with `SetToken`/`setToken`, typically from the
  `reconnecting` event, not through a callback. The socket connectors open a new transport per attempt; the in-process
  pair and the simulated network gain `DropTransport`/`dropTransport()` for tests. **New sessions.** An attempt the
  server does not resume starts a new session: what the previous one queued, sent or partly received is dropped, every
  open change request is answered `#unreachable`, each cache is emptied with one `storeUpdated` whose `removed` list
  names every entry with the new removal reason `reset`, and the store subscriptions are sent again, so views show their
  loading state until the data returns. **Resuming.** A server with the new option
  `ResumeWindowMicroseconds`/`resumeWindowMicroseconds` (0 to one hour, 0 by default for none) gives its client a
  16-byte resume key in `welcome` and keeps the session of a client whose transport ended or timed out: the server end
  reports the new event `ClientSuspended`/`clientSuspended`, sends, pushes and answers queue for it, and it ends with
  the new code `network.notResumed` when the window passes or when more than `maxSuspended` (new server end argument,
  256 by default) clients wait. A reconnecting client end presents the key and its received counts in `hello`; the
  server end names the previous client in the `connecting` event (`Previous`/`previous`, -1 for none), and the host
  decides by its own token check: it resumes with the explicit call `Resume(client, previous)` /
  `resume(client:previous:)` rather than an accept option, accepts a new session by doing nothing, or refuses. Both sides then send again exactly
  what the other lacks, so every reliable message and transfer arrives once (a transfer restarts at offset 0); the
  client keeps its caches, subscriptions and open change requests and reports `reconnected` with resumed set, and the
  server end reports `ClientResumed`/`clientResumed` once the client's first packet commits the resumption. Keys are
  compared in constant time, rotated per resumption, sealed on encrypted sessions and never resume over a weaker
  session; the TypeScript client presents its key in the plain block. A send queue that overflows while suspended ends
  the client with `network.queueFull`, and it returns as a new session. A reloaded browser page or a restarted process
  never resumes: it connects as a new session with the token the embedding kept. **Wire.** Hello security bytes `3` and
  `4` carry the resume block; `welcome` gains a resume field only on servers with a window, so existing golden bytes are
  unchanged. Conformance: `network.reconnect` and `network.resume` (capability `network-resume`; the TypeScript client
  replays C# recordings, and its adapter also advertises `network-server-end`). **Typed ends.** The generated typed ends
  (specs/Schemas.md#typed-ends) report these events too: the C# client handler gains `OnReconnecting(attempt,
  delayMicroseconds, code, detail, byPeer)` and `OnReconnected(security, resumed)` and the typed client `SetToken(token)`;
  the server handler gains `OnClientSuspended(client, code, detail, byPeer)` and `OnClientResumed(client, security)` and
  the typed server `Resume(client, previous)`; Swift adds the cases `reconnecting`, `reconnected`, `clientSuspended` and
  `clientResumed` with `setToken(_:)` and `resume(client:previous:)`; the TypeScript client end adds the events
  `reconnecting` and `reconnected` and `setToken(token)`.
- Quantity unit `m/W` (UnitId 50, portable name `meterPerWatt`, C# `GesQuantityUnit.UnitMeterPerWatt`, Swift
  `.meterPerWatt`, TypeScript `GesQuantityUnit.meterPerWatt`): the meter per watt, for how far something reaches per power,
  such as a radar. `50m/kW` is the one prefixed spelling, 0.05 m/W, and `:Quantity(m/W)` the type. `m / W` gives `m/W`,
  `m/W × W` gives `m` and `m / (m/W)` gives `W`, for numbers and vectors; there are no other derivations, so `50m / 2kW`
  is now `0.025m/W` where it was `nothing`. An attached `5m/kW` is now this literal even where a binding `kW` is visible;
  before, it divided `5m` by that binding, which `5m / kW` still does. `50m/2kW` and `5m/kWh` parse as before. UnitId 51 is
  now the first reserved id. specs/Language.md#quantities, specs/Bytecode.md.
- Quantity unit `ch` (UnitId 49, portable name `character`, C# `GesQuantityUnit.UnitCharacter`, Swift `.character`,
  TypeScript `GesQuantityUnit.character`): the CSS character unit, a multiple of the advance width of the digit zero in
  the current font, for user-interface lengths beside `dp` and `em`. Like them it is a base unit of its own with no
  prefixes, no conversion into `em`, `dp` or meters and no derivations; `40ch` is a literal, `:Quantity(ch)` its type,
  and source, `parse`, documents, schemas and value JSON read and write `ch`.
  specs/Language.md#quantities, specs/Bytecode.md.
- A rejected change request names the operations it concerns: beside its one reason and detail, an answer carries
  issues, each the 0-based position of an operation and an optional detail tag (C# `GesChangeIssue`, Swift
  `GesChangeIssue`, `GesChangeAnswer.Issues`/`issues`), so that a writer can mark every field of a form at once. Owner
  hosts and `GesChangeCheck` fill them for their own checks with the reason's tag: every operation without a base on a
  `without overwrite` type, every conflicting operation (parked ones too), the operation whose replay failed and the
  first operation on an entry that breaks its record rules. Validators and participants reject with their own issues
  through `GesChangeDecision.Reject(reason, detail, issues)` (Swift `reject(_:detail:issues:)`); an issue for an
  operation the request does not have makes the decision `#undecided`, and `AnswerChangeRequest` rejects it as an
  argument error (Swift `answerChangeRequest(_:decision:)` now throws). Network frame 6 writes the issue count and per
  issue the operation and detail after the conflict count (a receiver closes malformed issues with `network.malformed`);
  `AnswerChange` (Swift `answerChange(_:reason:detail:conflicts:issues:)`), the `changeAnswered` event, the generated
  `OnChangeAnswered`/`.changeAnswered` handlers and `ReceiveChangeAnswer` (Swift
  `receiveChangeAnswer(_:reason:detail:conflicts:issues:)`) carry them, and the TypeScript `changeAnswered` store event
  has `issues: { operation, detail }[]` (type `GesChangeIssue`). A script reads them from its `@Transaction` entry as
  `issues`, a List of `ChangeIssue` Records with `entry`, `path` and `detail`, on the owner and on the writer, which
  keeps the operations of the blocks it sent. Conformance: host-made, native-decider and script issues in
  `runtime.change-requests`, `runtime.change-sends` and `runtime.change-checks`, frame 6 issues and their malformed
  forms in `network.stores` for C#, Swift and the TypeScript client.
- An owner without a script host checks change requests as a host does: C# `GesChangeCheck.Check(request, reader)` and
  Swift `GesChangeCheck.check(_:reader:)` run the owner's checks (route, `without overwrite`, the replay of every
  operation with its base and the merge-away of mismatched bases, the field, type and record rules) against the
  committed entries an `IGesChangeReader` (Swift `GesChangeReader`) gives, and return a `GesChangeCheckResult` with the
  reason or the proposed state and changed fields of each entry. Owner hosts run the same function, so there is one
  implementation; keys, validators, the read-only rule, parked conflicts, handlers, participants, the log and the commit
  stay in the host. The network guide shows both ways, a host without a Program pumped beside a server end and the
  direct call, in C# and Swift. Conformance: `runtime.change-checks` (the action `checkChangeRequest` beside the same
  submissions) and `network.stores` `change-request-owner-host` (an `own` step with `decide: host`).
- A writer without a script host computes change bases as a host does: C# `GesChangeBase.Of(type, state, path)`,
  Swift `GesChangeBase(of:state:path:)` and TypeScript `GesChangeBase.of(layout, typeName, state, path)` in the entry
  point `@gameeventscript/runtime/encode` give the base of an entry or a place in it, such as `card.bio`, from the state
  the writer read; below a List element (`steps[3].name`) it is that of the whole element. It is `Absent` for Nothing and
  below an optional record the state does not hold, up to 8 encoded bytes or their FNV-1a 64 hash, the hash of the
  normalized value JSON for a state that reaches parameters, and none for a computed or unknown field, an element beyond
  the List or a value that does not encode. A whole-entry base needs the state as the owner holds it: a Map or Record
  that lacks a stored field other than an optional one, such as a draft of the edited fields, is an argument error, as is
  a projection's Record, since the left-out fields would take their defaults and give a base that never matches; the base
  of a path in a projection's Record works for the fields the projection takes by name, also in the JSON form. The TypeScript type
  `GesChangeBase` moves from `@gameeventscript/network` to `@gameeventscript/runtime` (type only, so neither bundle
  grows); `test-typescript.sh` adds a third size budget, runtime, network client and encoder at most 64 KiB. The element
  base of a fixed List that the state holds shorter is its fill default, in hosts too, where it had none. Conformance:
  `api.change-bases` (75 vectors) for C#, Swift and the TypeScript client (optional capability `change-bases`).
- A tag set is a type value of its own name, as a named type is: a `:Type` field takes `type: :WorkflowActor` for
  `tags :WorkflowActor as (...)`, `value of` takes one of its members, and `:Type named` and `:Type of :WorkflowActor`
  take it too (`:Type of` a tag set was `schema.unknownName`). Documents, stores and `parse` also read a List type as a
  type value, bare where a `:Type` fits or explicit: `type: :List(:WorkflowActor) max 3`, `:Type(:List(:Username)
  exactly 2)`, with an element that is again a type value (also a List type, at most 32 deep) and an optional `max n` or
  `exactly n` (a positive decimal integer below 10^12). Only a plain `:Type` field takes one; `value of` and `type at`
  check a List of the element within the bound. Its canonical text, which equality, printing, value JSON and the
  schema-directed printer use, is `:List(:WorkflowActor) max 3`. In a store, a List type of handle types is written
  explicitly, `:Type(:List(@Generator))`. Source has no List type reference, and Programs hold none. `GesTypeReference`
  gains the kind `List` (Swift `.list`, TypeScript `"list"`) with `Element`, `Max` and `IsExact` (Swift and TypeScript
  `element`, `max`, `isExact`). An alias such as `type :ActorChoice as :WorkflowActor` or `type :WorkflowActors as
  :List(:WorkflowActor) max 3` is no longer needed only so that a document can name the type.
- A `:Text` field takes a text literal as its default, as in `dueTime: :Text max 5 default "17:00"` or `info: :Text
  max 512 default ""`, also in a record literal (`[note: ""]`), as the fill element of a fixed List and as a message
  argument's default. The literal follows the GES text rules (single or double quotes, the quote doubled inside) and ends
  on its line; it has at most `max` UTF-8 bytes, and a longer one, a text default of another type or of a dependent Text
  is `schema.invalidDefault`. The default enters the canonical form and the hash (`default "17:00"`, `"` doubled), both
  layouts write it as `{"kind": "text", "value": "17:00"}`, and values, documents, stores, store exports and printing,
  lenient message reads, generated C#, Swift and TypeScript models and message initializers and the TypeScript encoder
  apply it like the other literal defaults. `GesSchemaDefaultKind` gains `Text` (Swift `.text`), whose text
  `GesSchemaDefaultInfo.Name` holds. The schema highlighters and the TextMate grammars mark text literals as strings.
- A handle's `id` or `part` written as a named type (`with id :WorkflowQuery`) keeps its name in both layouts, as a
  field's type does: `{"kind": "text", "named": "WorkflowQuery", "max": 32}`. The model layout (`ges schema layout
  --model`) also lists `namedTypes` after `handles`: every named type of one alternative that a field, element,
  alternative, handle id or part or another listed named type names, each with the type it stands for, so a client finds
  the type and constraints of a declared name, such as a UI state holding the id it subscribes to, even when no field uses
  it. The TypeScript `GesLayoutHandleKey` reports the name as `named`. Generated code, hashes and encodings are unchanged.
- The TypeScript `GesSchemaLayout.parse` (and its constructor) also reads a model layout (`ges schema layout --model
  <group>`, `"model": 1`), reported by `isModel`. It carries each computed field's checked expression as the generation
  layout does, so `withComputedFields` and `GesStaticStore.read(json, layout)` derive the same computed fields from it,
  and a client that reads the model layout for its views needs no second generation layout for a store export. Binding,
  handle types and networks still need a generation layout and fail on a model layout with `GesApiError`.
- Several views of one handle type in a network (specs/Network.md#owns-blocks): `server owns @Workflow { as
  @Workflow visible where party.isAdmin, as :WorkflowPublic }` lists the full state and projections of a type, each line with
  its own `sending state` and `visible where`; a route without a block equals a block with its one line, network hash
  and generated code included. `client subscribes @Workflow(:WorkflowPublic)` subscribes one view. Each view is a store of
  its own: `GesNetwork.Subscriptions` lists `GesNetworkSubscription`s, `GesNetworkStore.Projection` names the view, and
  `GesBoundNetwork.FindStore(typeName, viewName)` (Swift `findStore(_:_:)`) finds it. The entries of a projection among
  several views carry no revision. Generated visibility functions of such a view name it
  (`IsWorkflowAsWorkflowPublicVisible`), and the generation layout lists the `stores`. Sessions serve every view: the owner
  registers one resolver per type and asks it once per changed entry for all views, which filter, project and encode the
  answer themselves; subscriptions, requests, sent state, limits and eviction work per view, and a commit arrives as one
  frame per subscribed view. `GesSubscriptionTarget` names a view with `Projection` (`ForStore(typeName, projection)`,
  `ForHandle(handle, root, projection)`), as do `Fetch`, `Resolve` and `Store` of a connection, and a view the network does
  not list is refused without a frame with the new `GesSubscriptionRefusal.NotShared`. The TypeScript client keeps a
  cache per view (`store(type, projection)`, `readStore(handle)`, `subscribeStore(target)`), reads the views from the
  generation layout, whose stores then list `readBy` and whose handle fields name their `projection`, and gets generated
  getters such as `workflowAsWorkflowPublicStore`. Scripts name a view too (specs/HostRuntime.md#several-views): `subscribe
  @Workflow(:ArchivedWorkflow)` and a projected handle subscribe exactly that view, watches and store reads belong to the view
  they name, and a change goes to the view of its handle. `IGesChangeRoute.SubscribesStore` takes the projection, the new
  `IGesChangeRoute.HasViews` and `ReadView`, `IGesHandleResolver.HasViews` and `Handles(root, projection)` describe a route and
  resolver with several views, and `GesHandleChange.Projection` names the view of a reported change. A line `attached
  @AccountPersonal accepting changes from client visible where self.@root = party.account` gives a type attached to the
  block's root a store with rights of its own (specs/Network.md#attached-types); one without a line is refused with `notShared`,
  and the generation layout lists the lines as `attached`. Attached entries live with their root: when an owner reports a root as
  removed, every client drops the attached entries it holds in the same push, also in networks without a block. A host whose own
  storage keeps both types (`WithHandleStorage`) removes them in the same commit and rejects an attached entry without its
  root, in blocks, change requests and loads, with the new `GesTransactionReason.MissingRoot` (17, `#missingRoot`; `Expired`, `NotFound`
  and `NotCompensable` move to 18 to 20) (specs/HostRuntime.md#entries-and-their-root). A script's change through
  the only view of a type, a projection, carries the base read through it on `conflicts keep` and `without overwrite` types, so
  the owner finds conflicts.
- `on remove cascade`, `on remove restrict` and `on remove keep` (the default) as the last clause of a `keyed by` handle type say what
  happens to its entries when their root is removed (specs/Schemas.md#handles, specs/HostRuntime.md#entries-and-their-root): they go with it in the same
  commit, they refuse it with `#missingRoot`, or they stay. Under the first two an entry also needs its root to be created.
  The rules hold where the host's own storage keeps both types, also for change requests, whose issue names the operation that removed the root, and for
  compensations; elsewhere the new observer callback `RootRuleInactive` (Swift `rootRuleInactive(_:rootName:)`) reports them at the host's start. The clause is
  owner policy without influence on any hash. `GesHandleType.OnRemove` gives the `GesRemovePolicy`, the `@Transaction` field `orphanType` names
  the type after `#missingRoot`, and `GesStoreLoadResult.Orphans` lists every entry a refused load would have left without its root, with its position
  in the document. The Swift `GesSourceLocation` is `Hashable`.
- Rights to change state over a network (specs/Network.md#rights-to-change): each line of an `owns` block has its own `accepting
  changes from client`, and `accepting changes from client where rule` names the entries the other side may change, as in
  `as :WorkflowPublic accepting changes from client where owner = party.account visible where isOpen`. The owner checks every
  operation against its one view: the entry must be visible through it and pass the rule, and a projection lets only its
  own root fields be written, never whole entries, `removeAll` or new entries. Otherwise the whole request is
  answered `#noRight` with an issue per such operation, which does not tell why. A key the host passed to `Own` already
  knows passes, so a repeat receives its first answer. `GesChangeOperation` and `GesCompensationRequest` name the view with
  `Projection`, the TypeScript operation with `projection`.
- Visibility rules read who an entry belongs to: `.@root`, `.@id` and `.@part` of `self`, of party values and of handle
  fields, as in `server owns @Loadout visible where self.@root = party.account`, without reading a state. `@root` gives a
  handle of the root type that compares by `=` and `<>`; `@id` and `@part` are read when they are Numbers, while a Text
  one, a missing root, id or part, another handle type and a use outside a visibility rule are `schema.invalidExpression`.
  The canonical form writes `(meta root (self))`, so rules without meta members keep their network hash and generated
  code. `GesSchemaValues.IsVisible` and the generated `Is<Type>Visible` functions of C#, Swift and TypeScript support
  them, and the highlighters and TextMate grammars color them like the meta members of scripts.
  specs/Network.md#visibility-meta-members, specs/Schemas.md#generated-visibility-rules.
- Networks declare party values and visibility rules: `party viewer: @Profile` declares a value the embedding will set
  per connection (a handle type, Boolean, closed Tag or number), and `server owns @Profile visible where card.isPublic
  or self = party.viewer` gives the owned store a rule that reads the full state, `self` (the entry's handle) and
  `party.name`. An entry is visible only when the rule is true, so an unset viewer still sees public cards. Both enter
  the network hash (`party` lines, `visible <rule>` on the `owns` line) and the generation layout (`parties`, an owner's
  `visible`); schema and wire hashes are unchanged. Both readers, formatters, highlighters and the TextMate grammars know
  the syntax; `self` and `party` are reserved in computed expressions, so fields of these names are read in backticks.
  Owners apply the rule on every read they answer, after the resolver: indexes leave hidden entries out, resolves,
  subscriptions and pushes answer them `notVisible` (which tells that the object exists), sent state leaves them out;
  a resolver's own `missing` and `notVisible` stand, and one that answers a projected store with the view instead of
  the full state fails with `network.storeFailed`. `SetParty(values)` on a connection (Swift `setParty(_:)`) and
  `SetParty(client, values)` on the server end set all values at once, checked against their declared types; a change
  re-tests, in every owned store (with a rule or not, since resolvers read the values too), what the other side holds or
  has subscribed and pushes what became visible or hidden in one frame per store with a change, before any message sent
  after the call; a resolver that lists entries or answers them cannot change the values. Clearing the values at logout is the embedding's duty. Resolvers read
  the values as `PartyValues` (Swift `partyValues`), and `GesSchemaValues.IsVisible` (Swift `isVisible`) tests a rule
  for one entry. The rule test of a warmed owner allocates nothing. Generated code holds the values in the network's
  `Party` type (C# `readonly struct`, Swift `struct`, TypeScript interface `<Network>_Party`), typed C# and Swift ends of
  either side set them with `SetParty(in Party)` or `SetParty(client, in Party)` (Swift `setParty(_:)`,
  `setParty(_:client:)`), and each rule whose state the generation holds becomes a static `Is<Type>Visible(state,
  handle, party)` (Swift and TypeScript `is<Type>Visible`) that answers as `IsVisible` does, in plain code where the
  analysis of computed fields proves it exact; networks without party values or rules generate unchanged code. The
  TypeScript layout reader reads `parties` and each owner's `visible`; the client sets no values and applies no rule.
  The guide explains party values beside stores (docs/guide/Network.md). specs/Network.md#party-values,
  specs/Network.md#visibility-rules, specs/Schemas.md#generated-party-values,
  specs/Schemas.md#generated-visibility-rules.
- Computed fields compare closed tags and handles with `=` and `<>`, which visibility rules build on: `kind = #boss`, `kind = rank` across two tag sets
  and `owner = viewer`, which compares the handles' identity and ignores the version, so a party view can write
  `(isPublic or owner = viewer) default false`. An absent operand gives nothing, which the three-valued `or` lets a true
  side decide, as in scripts. The runtimes of C#, Swift and TypeScript evaluate them, and both generators emit plain
  enum, name or handle comparisons, in the dynamic form too; tag literals are written `(tag name)` in the canonical
  form and the layouts. Another operator, a mix of kinds or handle types, tag sets without a shared tag, a literal
  outside the set, and a tag or handle as a choice value or `default` side are `schema.invalidExpression`.
  specs/Schemas.md#computed-comparisons-of-tags-and-handles.
- Paths of dependent fields (`path in`, `relative to`, roots) name computed fields, read-only and with their declared
  type, so a view checks `when canAddFavorite` against a schema whose `canAddFavorite` is `computed by`, and a `type
  at` field takes that type. A field of a single Vector, Point, Box or Disc type, stored or computed, continues in its
  parts as computed fields read them (`reach.x` of a `:Vector(m)` is a `:Quantity(m)`, `zone.center.x`, `bounds.size`);
  a path never continues through a computed field, and a computed field starts no relative path
  (`document.unknownName`). specs/Schemas.md#dependent-fields.
- The TypeScript client derives computed fields: `GesSchemaValues.decode` adds them to every decoded Record, nested ones
  first, from the checked expressions the generation layout carries, with the virtual machine's exact Int64 and
  binary64 rules and without generated code; `GesNetworkCache` entries hold them, `GesStaticStore.read(json, layout)`
  derives them for an export, and `GesSchemaLayout.withComputedFields(value)` adds them to any stored value. Content
  hashes and `decodeState` keep covering only stored fields. The evaluator adds about 3 KB min+gzip to every bundle
  that decodes. The
  runner's new optional capability `schema-computed` selects the codec cases that decode computed fields, which the
  TypeScript adapter now passes like C# and Swift.
- `ges schema layout` writes each computed field's expression in the canonical form beside its tree (`canonical`), in
  both CLIs; the generation layout documents the spatial computed types.
- Schema fields take block markers, `block word`, `block value` and `block body`, which give a schema a *block form*:
  the tags of its `block word` field (a closed Tag) are its head words, `block value` names the field of a positional
  value and `block body` the List of a body. The markers are read, checked, formatted and highlighted and described by
  C# `GesSchemaFieldInfo.Block` of the new `GesSchemaBlockPart` (Swift `block`). Markers break their rules with the new `schema.invalidBlock`, and two block forms of one union that share a head
  word are `schema.invalidUnion`. Like roles, markers are no part of the canonical form, so no hash, encoding or
  generated code changes. specs/Schemas.md#block-forms.
- Documents checked against a schema and store files read *blocks*, `head positional, label: value { body }`, the
  spelling of a record of a schema with a block form (specs/Documents.md#blocks). Reading and highlighting:
  in a document with a schema header and in a store file, a block is no highlighting error, its head word is a Tag and
  braces are Symbols; the `.gesd` TextMate grammars (also Sublime Text and TextMate Classic) mark head words at a value
  start and gain folding markers, and VS Code pairs `{ }` in documents.
- The schema check gives blocks their records (specs/Schemas.md#block-documents): where a schema with a block form is
  expected, or a union with one such alternative or several that the head word chooses among, a block, or a lone head
  word, is the record whose word field holds the head, whose value field holds the positional value, whose labels are
  its fields and whose body field holds the body's elements; a missing body leaves the field absent, `{}` is the empty
  List. `CheckDocument`, `GesSchemaDocument.Read`, generated `FromDocument` (Swift `init(document:)`), stores, the host's
  `LoadStores` and `ges document check --schema` read such documents to the same values as their record spelling. A
  positional value or body that the schema has no field for is the new `document.invalidBlock`; an unknown head word is
  `document.unknownName`, a label that repeats the head's, positional value's or body's field `document.duplicateKey`,
  and a label that names no field `document.unknownField`, whose hint says that the label was read as a part of a
  block when the record holding the block declares that label (a field written after a block on its line). Block parts
  take only lone words, at any depth: a block inside a List or Map that is a positional or labelled value, and a block
  anywhere else, is the error plain reading reports (`document.unexpectedToken` at the token after the head).
- Printing writes blocks on request (specs/Documents.md#recommended-layout): the new layout option C#
  `GesDocumentFormat.Blocks`, Swift `blocks:` (default off), and `ges document format --schema … --blocks` write a record
  of a schema with a block form as a block, or a record holding only its head word as a lone word, wherever reading it
  back gives the same record; elsewhere, and as a store entry's value, a record stays a Map, and the records of a List
  or Map that is a positional or labelled value print as Maps or lone words. Lists and Maps that hold a block print one
  entry per line. Schema-directed printing (`ges document format --schema`, `GesSchemaDocument.Print`, generated
  `ToDocument`, printed stores) keeps the quotes of an anchored Text or Tag, and the explicit form of a message set,
  whose word an earlier union alternative with a block form takes as a lone word, such as `'spacer'` in `:UI_Node |
  :Text path in source`, or an earlier dependent alternative may read first, such as `'label'` in `value of shape |
  :Text path in source` with `shape: :N`; it writes a Box, Poly or Disc field as the Map of its corners, the List of its
  points or the Map of its centre and radius, which reads back to the same value. The option applies to formatting against a schema, `GesStore.Print` (Swift `text`),
  `GesSchemaDocument.Print` (Swift `text`), generated `ToDocument` (Swift `document(format:)`) and the host's
  `PrintStores`, which takes a format now (C# `PrintStores(types, format)`, Swift `printStores(_:format:)`). Formatting
  a block document without the option writes its records as Maps in the order of the block's parts instead of
  alphabetically, so converting views to blocks and back is one command each. `GesSchemaDocument.Locate` (Swift `error(for:)`)
  locates paths inside blocks.
- Generated typed code writes what it reads. A model generated with `--documents` prints itself as a document of its
  schema: C# `unit.ToDocument(format)`, Swift `unit.document(format:)`, with the header `:Schema(:Unit)` that
  `FromDocument` (Swift `init(document:)`) requires and reads back to an equal model. A typed store generated with
  `--stores` is created from typed entries, C# `UnitStore.Create([(handle, unit)])`, Swift `UnitStore(entries:)`, checked
  and stored as the untyped `GesStore.Create` does with each model's stored value, and prints itself with C#
  `Print(format)`, Swift `text(format:)`; several typed stores print as one document with `GesStore.Print` of their
  `Store`. The Runtime adds `GesSchemaDocument.Print(schemas, record, format)` (Swift
  `GesSchemaDocument.text(_:schemas:format:)`), which prints a Record of a schema as such a document: it leaves out
  computed fields at the root and in every nested record whose schema it knows, as schema-directed printing of stores
  does, so a decoded value, a model's `ToGesValue` or an internal store's state prints, and it rejects a Record with a
  key its schema declares no field for (C# `ArgumentException`, Swift `GesApiError.invalidArgument`).
  specs/Schemas.md#model-documents, specs/Schemas.md#model-stores, specs/PublicApi.md#schemas.
- A document reports `document.ambiguousUnion` at a union value whose dependent alternative (`value of t`, `type at f`)
  selects a type that repeats a type name of another alternative under the union rules, such as `from: :Text max 128
  path in source | value: value of type` where `type` is `:Text`, whatever value is written; before, the value was
  accepted and `ges store export` lost which alternative it was. specs/Schemas.md#dependent-fields.
- Named types are type values: a `:Type` field of a document or store takes `:Username` for `type :Username as :Text
  max 24`, also a named union, and `value of` checks the value with the named type's constraints. The new kind `:Type
  named` takes only named types, and `:Type of :Name` also bounds a field to one named type (C# `GesSchemaTypeBound.Named`
  and `GesSchemaType.BoundType`, Swift `.named` and `boundType`). A handle's id or part may be a named type whose single
  alternative is an id, with the hash and encoding of the id written in place. A type value the set does not declare
  names schemas and types in its message. specs/Schemas.md#dependent-fields, specs/Schemas.md#handles.
- The generated typed server end forgets a reliable topic's kept state by topic: `Unpublish(Topic)` (Swift
  `unpublish(_:)`), for example `server.Unpublish(Game.Server.Topic.Lobby)`, instead of
  `server.End.Unpublish((int)Game.Server.Topic.Lobby)`. Both generators emit it when the server publishes a reliable
  topic; a latest topic is an argument error, as for the untyped end. specs/Schemas.md#typed-ends.
- The TypeScript client turns wire records into GES values and back: `GesSchemaValues.decode` now also decodes a
  message into a `GameEventScriptMessage` value (arguments in signature order under their labels, set tags) and a
  message set into the Message of its member (with parameters, a Message of the set's name with the argument
  `message`), and keeps an absent optional record field as Nothing, as C# and Swift do. The new entry point
  `@gameeventscript/runtime/encode` exports `GesSchemaEncoder.encode(schema, value)` and `encodeInto`, which write the
  full record of a schema, message or message set byte-identical to C# `GesSchemaValues.Encode` (defaults, optional
  fields, unions also by unit, Lists, Maps, handles, tags, flags, quantities) with the same `wire.*` codes and paths;
  a client that only receives does not bundle it. The TypeScript adapter answers the `schemaApi` codec cases of the
  corpus under the new optional capability `schema-values`, against generation layouts that the C# fixture exporter
  writes (`--schema`, `scripts/prepare-schema-fixtures.py`).
- A subscription to an entry the owner does not show learns when it becomes visible: it is accepted with a `notVisible`
  marker as its initial state instead of being refused, counts toward the subscription limits like any other, and holds
  the entry as an accepted subscription holds one that leaves the view, so the full state follows when the entry becomes
  visible. The receiver reports the entry in the `Removed` list of its first `StoreUpdated` event with the removal reason
  `NotVisible` (Swift `.notVisible`, TypeScript `"notVisible"`), also when its cache never held it, so a view tells a
  private entry from one still waiting for data. A subscription to an entry the owner has no object for is
  refused with `GesSubscriptionRefusal.Missing` (Swift `.missing`, TypeScript `"missing"`, subscription answer byte
  `2`), after a `missing` marker when the receiver holds the entry. An owner that does not want to reveal existence answers
  `notVisible` for missing objects too. specs/Network.md#store-subscriptions, specs/Network.md#cache-updates.
- `scripts/stage-typescript-packages.py --build --pack` compiles the TypeScript workspace, stages
  `@gameeventscript/runtime` and `@gameeventscript/network` and writes their npm tarballs to `artifacts/typescript/npm`,
  so a project can install both from a checkout before they are published (docs/guide/distribution/Packages.md).
- Store documents print without a host: `GesStore.Create(type, entries)` (Swift `GesStore(_:entries:)`) builds a store
  of an external handle type from handles and states, checked like a resolver's answer, and `store.Print(format)` (Swift
  `store.text(format:)`) or `GesStore.Print(stores, format)` (Swift `GesStore.text(_:format:)`) for several types prints
  exactly the document a host owning the same entries prints with `PrintStores`: defaults left out, nested records as
  Maps, one section per type, handles whose object is absent as written and Number ids by value. A server no longer needs a script-less host with a writable native source to write store
  documents, and a read store prints back. The host's `PrintStores` now shares this printer, unchanged.
  specs/Documents.md#creating-and-printing-stores.
- A store update tells why the cache dropped an entry: the `Removed` and `Evicted` lists of a `StoreUpdated` event (C#
  `GesNetworkEvent`, `GesNetworkEndEvent`; Swift `removed`, `evicted`; TypeScript `removed`, `evicted` of an `updated`
  store event) hold `GesStoreRemoval` values with the handle and a `GesStoreRemovalReason`: `missing`, `notVisible` or
  `removed` as the owner answered or pushed it, `unlisted` for an entry an index no longer lists, and `evicted`. A view
  can thus show a private object (`notVisible`) differently from a deleted one (`missing`). Generated
  `OnStoreUpdated` (Swift `storeUpdated`) passes the removals. No wire change; the
  conformance trace appends the reason to a `cacheRemoved` line. specs/Network.md#removal-reasons.
- The generation layout (`ges schema layout`) and the model layout (`--model`) keep the name of a named type of one
  alternative: a field, List element, Map value or union alternative written as `:FieldError`, with
  `type :FieldError as :Text max 128`, adds `"named": "FieldError"` after `kind`, so a data-driven renderer can tell such a
  Text from any other. Where one named type names another, the name written at the use stands (`type :Notice as
  :FieldError` gives `Notice`); types written in place have no `named`, and a named union keeps its model layout `union`.
  The C# `GesSchemaType.Named` and Swift `GesSchemaType.named` expose the name. Hashes, encodings and generated code are
  unchanged. specs/Schemas.md#generation-layout.
- Schema unions of Quantities that differ by unit, such as `type :UI_Size as :Quantity(dp) | :Quantity(em)`, are valid
  instead of `schema.invalidUnion`; a Number, whose unit is none, already stood beside a Quantity. A value selects the
  alternative of exactly its unit when it is encoded, checked in a document or converted to a model, and no unit
  converts. Two Quantities of one unit stay `schema.invalidUnion`, and only a Quantity's unit distinguishes alternatives
  (`:Point(m) | :Point(s)` stays invalid). Each Quantity beside another names its unit in its path
  (`size:Quantity(displayPoint)`) and, without a label, its alternative in generated C#, Swift and TypeScript code after
  the unit's portable name (`displayPoint`, `em`); other unions keep their paths and generated code. specs/Schemas.md#rules.
- Quantity UnitIds 31..48: byte `B`, byte per second `B/s`, display point `dp`, `em`, newton second `N·s`, newton per
  meter `N/m`, newton second per meter `N·s/m`, cubic meter per second `m³/s`, kilogram per square meter `kg/m²`,
  decibel per meter `dB/m`, farad `F`, lux `lx`, lumen `lm`, tesla `T`, watt per meter kelvin `W/(m·K)`, joule per
  square meter `J/m²`, henry `H` and sievert `Sv`, with ASCII spellings, portable names, `:Quantity(...)` types,
  derivations (for example `N * s`, `kg * m/s`, `N/m * m`, `C / V`, `lm / m²`, `B / s`) and prefixed spellings such as
  `kB`, `MiB`, `bit`, `Mbit/s`, `µF`, `mSv` and `J/cm²`. Every prefixed spelling is an exact integer times a power of
  ten. Existing units gain `µs`/`us`/`ns`, `µm`/`um`, `rpm` (6 °/s), `MHz`, `GHz`, `L`, `mL`, `cm³`, `mV` and `mA`;
  µ may be written as U+00B5, U+03BC or `u`, and U+22C5 reads as `·`. Spellings are case-sensitive (`2T` tesla, `2t`
  tonnes), the longest spelling wins, and `e` starts an exponent only before digits (`2em`, `1e2em`, `2e3`). The
  ambiguous `KB`, `Kb`, `kb` and their `/s` forms are rejected as `parse.ambiguousUnit` (source, symbol = spelling)
  and `document.ambiguousUnit`, pointing to `kB` or `KiB`. Swift, the `@GesField` macro, TypeScript units, both
  generators, GESA, highlighting and the editor grammars follow; specs/Language.md#quantities, specs/Bytecode.md.
- TypeScript client runtime (not published to npm): `@gameeventscript/runtime` under
  `implementation/typescript` holds the value model, messages, signatures, handles, type references and message/value
  JSON V1 for browsers and Node.js without dependencies, verified by the shared `valueApi` and `messageApi` corpus. The
  Conformance runner gains the optional capabilities `literal-parsing` and `external-values`, which the C# and Swift
  adapters advertise and the client runtime omits.
- TypeScript network client (not published to npm): `@gameeventscript/network` binds a network
  from the generation layout of `ges schema layout` and runs a client connection and client end over the message and
  stream transports: handshake, acknowledgements, keepalive, timeout and close, reliable, latest and bulk delivery,
  ticks, topics with deltas and transfers with Deflate, without GES encryption or datagrams. A WebSocket
  connector (binary messages, no subprotocol; a text message closes with `network.malformed`) and an in-memory
  transport come with it; the runtime gains the bit reader and writer, wire rules and schema deltas. A client without
  GES encryption closes a `retry` with a key with `network.insecure`. The networkApi corpus runs the TypeScript client
  against a server recorded from C#; the Conformance runner gains the optional capabilities `network-datagram` and
  `network-encryption`, which every network case that needs them declares.
- TypeScript client stores (not published to npm): the client receives the stores the server
  owns. `GesNetworkConnection.store(type)` returns a `GesNetworkCache` that a view reads as a `GesStoreSource`
  (entries with handle, view Record, full record, entry hash and native version; modules, handles of a root,
  listeners) and that fetches indexes, resolves handles, subscribes to a store, a root or an entry, sends change
  requests and compensations and evicts least recently used entries over `maxStoreBytes` with a forget frame; answers
  arrive as the store events `storeUpdated`, `changeAnswered`, `compensationAnswered` and `subscriptionRefused`. A
  store the client owns answers as an owner without objects: empty indexes, missing entries, waiting subscriptions
  and `noRight`/`notOwned`/`notFound` answers. The runtime gains `GesSchemaValues` (full records to Records and the
  content hash input). The fixture exporter records the server's store steps and events, so every networkApi store
  case runs against the TypeScript client; the optional capability `network-client-stores` replaces `network-stores`
  and marks only the cases whose client owns stores with objects (C# and Swift adapters advertise it).
- TypeScript schema code: `ges schema generate --language typescript` (both CLIs,
  C# `GesSchemaLanguage.TypeScript` and Swift `GesSchemaLanguage.typescript`, with identical output) writes strict ES modules that import only
  `@gameeventscript/runtime` and `@gameeventscript/network`: wire codecs with deltas, packed and keyed lists, recursion
  and geometry; models with defaults, computed fields (bit-exact binary64 through a generated `GesComputed`), GES value
  and V1 value JSON conversion; tag sets as string literal unions with a constant object; named unions and message sets as
  discriminated unions with typed creators and `dispatch`; handle types with projections; and the typed client end of a
  network (`Game.Client`) with its stores. Integers are `number` when their range lies within ±(2^53−1), otherwise
  `bigint`. Split output and the manifest work as for C# and Swift (specs/Schemas.md#typescript). Binary64 fields
  travel as `number` through `GesBitWriter.writeBinary64` and `GesBitReader.readBinary64`, without a `bigint`.
- Static stores of the TypeScript client: `ges store export <store files> --schema
  <schemas> [--store @Type] [--format json] [-o file]` in both CLIs reads store files as `document check` does and
  writes one store export, identical bytes in every port: per handle type its entries in id order with the handle and
  its version, the state as a value JSON V1 value object and the content hash (specs/Documents.md#store-exports). The
  TypeScript `GesStaticStore` reads it as a `GesStoreSource` with the requests of the network cache: requests answer at
  once, subscriptions are held without effect, listeners never fire and change requests and compensations fail with
  `store.readOnly`; the runtime gains `GesValueJson` for documents that embed value objects.
- TypeScript client packages (prepared, not published to npm): `@gameeventscript/runtime` and `@gameeventscript/network`
  carry npm metadata at the shared release version (ES module `exports` with type declarations, `sideEffects: false`,
  Node.js 20 or later, README, Apache-2.0); the network package imports the runtime by its package name.
  `scripts/stage-typescript-packages.py` stages both and checks `npm pack --dry-run`, imports and a consumer without
  publishing. `test-typescript.sh` fails when the runtime bundle exceeds 32 KiB, runtime and network client exceed
  61 KiB, or runtime, network client and encoder exceed 64 KiB min+gzip. A TypeScript CI workflow runs it on Node.js 20 and 22, and `verify-port-names.py` checks the
  exported TypeScript names against the C# types (specs/PublicApi.md#typescript).
- Generator warnings: `GesSchemaGenerator.Warnings(set, roots, parameters, options)` (Swift
  `warnings(_:roots:parameters:options:)`) returns `GesGeneratorWarning` values with a stable `generate.*` code and a
  message. TypeScript wire code for a network whose client owns stores (`client owns @X`) warns with
  `generate.clientOwnedStore`, since the TypeScript client holds no objects and answers those stores as an owner without
  objects (empty index, missing entries on resolve, refused change requests); generation still succeeds. Both CLIs print
  it as `schema: warning generate.clientOwnedStore: <message>` to stderr with exit code 0, `--check` included.
- `ges schema generate --language typescript --access ...` prints `warning cli.ignoredAccess: --access has no effect for
  TypeScript, whose generated modules export every type.` to stderr in both CLIs instead of ignoring the option silently.
- Optional Lists of TypeScript models are pinned: an `optional` List stays `undefined` unless given and never becomes
  `[]` (`toGesValue` omits it, `fromGesValue` and `equals` keep absent and empty apart), as in C# and Swift models; a
  required List starts empty. The specification now states that an absent or `nothing` optional covering List is not
  checked for `document.missingArgument`, while a present empty one is (specs/Schemas.md#dependent-fields), with
  corpus cases for both.
- WebSocket origin allowlist: `GesNetworkSocketListener.ListenWebSocket` (C#, optional `allowedOrigins`) and
  `listenWebSocket(...allowedOrigins:)` (Swift) answer an upgrade without exactly one `Origin` header naming an allowed
  origin with 403 and close it; without an allowlist, the default, every origin upgrades (specs/Network.md#api).
- Client addresses (specs/Network.md#client-addresses): `RemoteAddress(client)` (Swift `remoteAddress(client:)`) of
  `GesNetworkServerEnd` and of the generated typed server ends gives the IP address and port of a client's transport, and
  the events `Connecting`, `ClientConnected` and `ClientResumed` carry it. The new `GesNetworkAddress` reads, prints and
  compares IPv4 and IPv6 addresses and gives their network (`Prefix`, `IsIn`). An own `IGesNetworkLink` (Swift
  `GesNetworkLink`) may supply an address; without one there is none, as in process. An acceptor that wraps the socket
  listener can refuse an address before the handshake, and its server end waits with `Wait(listener)` and
  `WaitAsync(listener)` (Swift `wait(on:)`, specs/Network.md#waiting).
- Trusted proxies (specs/Network.md#trusted-proxies): `GesNetworkSocketListener.ListenWebSocket` takes `trustedProxies`,
  addresses and networks of proxies whose `X-Forwarded-For` header names the client. The bound of 8 waiting clients per
  address then counts the address of the client instead of that of the proxy. Name only the proxies themselves: each
  address in the list can claim any client address.
- Type-directed names in documents: checked against a schema, a document writes a `:Type` field's value as `@Generator`,
  `@Generator(:Display)` or `:Navigation`, a `:HandlerSet` field's as a message set name, a `:Handler` field's as
  `SetLevel(level)` and an anchored Text as `fault.text`; models read them as their explicit forms. Every other place,
  and plain reading, keeps today's error at the same position. A type value names a declared schema, projection or
  handle type of the field's bound; a name the set does not declare is the new `document.unknownName`
  (specs/Documents.md#type-directed-names).
- Stores read bare names too: entries and imported state documents of a type with a state schema write types, handler
  sets, handlers and anchored Text by name, where `@Generator` is the type wherever only a `:Type` fits and no handle;
  an internal type keeps its plain reading errors. `PrintStores` writes these values bare again, and nested records as
  Maps, so printed stores keep reading back (specs/Documents.md#stores).
- States that blocks, change requests and loads write check `:Type` values against the field's bound and accept
  handler sets and dependent values, whose anchors only documents follow; before, every such state was `#fieldRule`.
- Dependent fields for UI views: a path written `relative to enclosing g` continues the nearest enclosing record's
  `g`, so every field of a node can read below its parent's `path`; `relative to enclosing g or t (#a: :A, …)` also
  lets the nearest enclosing record whose `g` gives no start start the path at the schema, or the element of a List of
  one schema, that its Tag `t` lists for the tag it holds, such as `or kind (#empty: :GridCell)` for the cells of a
  grid; a path's anchor may be a plain `:Type` or a union of
  a `:Type` and a `:Handler in` alternative; keyed Lists may key their entries by an open Tag, `:Tag max n name in f`
  names one (bare `showAll` or `#showAll`); an enclosing path that selects a scalar keeps the start, so a `#when` on a
  Boolean or a button showing a Text does not change where paths below it start; and `name in` needs only a keyed List, while `with roots` still needs a
  `:Type` field. A named type of one alternative takes a label as a union alternative
  (specs/Schemas.md#dependent-fields).
- `ges document check --schema` reads the bare names of documents with a schema header; before, plain reading rejected
  them first. `ges document format --schema` formats such a document as its check reads it and writes its bare names
  bare again; a sibling path that selects no record reports that as its own document.unknownName.
- A field comes before the records nested in its siblings whose paths, handlers or roots name it, so a document may
  write `body: [path: level]` before `source: @Generator`.
- Generated models hold `:Type` fields as `GesTypeReference`, `:Handler` as `GesMessageSignature`, `:HandlerSet` as the
  new `GesHandlerSet` (distinct signatures; a repeat fails where program code creates it) and `type at`/`value of` values as
  the new `GesDataValue` (data of any kind, `nothing` by default); their
  documents may write bare names. Swift `GesTypeReference` and `GesMessageSignature` are `Codable`
  (specs/Schemas.md#model-types).
- Document checking of dependent fields: paths read in the type their anchor holds (a schema, a handle's state or
  projection, a handler's parameters), from a root entry or relative to the enclosing path; `type at` and `value of`
  check their value against the selected type; `:Handler in` checks membership; covering Lists name each label once.
  New codes `document.missingAnchor`, `document.unnamedParameter`, `document.missingArgument`,
  `document.duplicateArgument`, `document.duplicateName` and `document.ambiguousName`
  (specs/Schemas.md#dependent-fields). These rules hold alike for documents, schema-checked documents and stores, in
  Lists of such records too. A path `relative to g` whose optional sibling `g` the document leaves out or sets to
  `nothing` starts at its anchor, as a plain `path in` does, also for `type at` such a path and for paths `with roots`;
  only `g` decides, so a `g` that is itself `relative to` an absent `h` starts at the anchor and the path continues in
  it. A required `g` that is absent is `document.missingAnchor`, and a `g` that is present but selects no record, also
  one holding a value of another alternative of its union, is `document.unknownName`. A `g` that is one name a root
  declares (`with roots state, parameters`) whose type value is a List of one schema, written as a List type or a named
  one such as `type :WorkflowSteps as :List(:WorkflowStep) max 32`, selects its element, as a path to a field of that
  List does, also for `relative to enclosing g`; a root of a List of scalars selects no record. A `name in vars` value
  inside an element of the keyed List `vars`, at any depth, checks against the names of `vars` as a sibling's value
  does: it may name an earlier entry, a later one, one written as a block and its own entry (`[name: #a, follows:
  a]`), a name no entry declares is `document.unknownName`, and `type at` such a value takes the named entry's type. A
  path `with roots vars` inside an entry of `vars` does not see that List, so its first segment is a field of the
  anchor's type.
- Schema dependent fields: `:Type` (`handle`, `schema`, `of @X`, `of :X`), `:HandlerSet` and `:Handler in f` describe
  types and messages in documents, and a field may depend on another: `:Text path in f [with roots r] [relative [to g]]`,
  `:Text name in r`, `:Text argument of f`, `type at f`, `value of f` and `:List(...) covering f`. An anchor is looked up
  in the own record and then in the enclosing records, nearest first; binding a schema or checking a document checks
  its root. New codes `schema.invalidAnchor` and `schema.invalidRoot`; a missing anchor is `schema.unknownName`, a
  cycle of relative paths `schema.cycle`. Dependent fields make no key, take no default and are not encodable. API
  `GesSchemaTypeBound`, `GesSchemaAnchorKind` and the matching `GesSchemaType` properties (specs/Schemas.md#dependent-fields).
  `ges schema layout` and `ges schema generate` (both CLIs, C# and Swift Generator) bind each type a root reaches on its
  own, without the anchor check of a root, which the root that reaches it has made, so a reached schema may hold a
  dependent field whose anchor lies in the root, such as `ref: :Text max 8 name in vars` in a schema that a record with
  the keyed List `vars` reaches. `--all-roots` leaves out schemas whose anchors only an enclosing record holds; the
  declarations that hold their anchors reach them. Generated value code (`--values`: C# `ToGesValue`/`ReadGesValue`,
  Swift `toGesValue()`/`read(gesValue:)`, and the `Bind` of a generated schema set) binds every type the same way
  through the new `GesSchema.BindReached(parameters)` (Swift `bindReached(parameters:)`), which binds like `Bind`
  without checking the anchors only an enclosing record holds; standalone bytes are those the type has inside the
  record, since a dependent field encodes as its base type. Every generated `--values` helper changes by this one call.
- Handler sets: `:HandlerSet(SetLevel(level), Stop())` holds distinct message signatures in their order. `handler in
  set` tests a Handler (`type of message in set` a Message's signature), `set[:count]` counts and `for handler in set`
  yields the Handlers in order; equality takes the order into account. A repeated or message literal is
  `validate.invalidTypeConstructor`, a repeated signature at run time gives `nothing`. Text, `parse`, documents (a
  repeated signature is `document.duplicateKey`) and product JSON (`{"type":"HandlerSet","handlers":[...]}`); type kind
  0x14, built through `ConstructData`; API `GesValue.GesHandlerSet` and `HandlerSet` (Swift `.handlerSet(_:) throws`,
  `handlerSetValue`) (specs/Language.md#handler-sets).
- Type values: `:Type(ref)` holds a type reference (`:Number`, `:Quantity(m/s)`, `:Unit`, `@Drone`, `@Drone(:View)`)
  as an immutable value without resolving it; `type of x` gives the type of a value (a Message gives its Handler
  signature, `nothing` gives `nothing`). Type values compare by their canonical text, sort after Handles and Ranges,
  print, `parse`, read in documents and travel in product JSON as `{"type":"Type","value":":Quantity(m/s)"}`. `x is Hit`
  and `x is Hit(target, _)` check that a Message or Handler has that name and those ordered labels; `x is Hit(target: 1)`
  still compares with a Message. New opcodes `LoadType` (0x4E), `TypeOf` (0x4F) and `CheckSignature` (0xF2), type kind
  0x13; API `GesTypeReference`, `GesValue.GesType` and `TypeReference` (Swift `GesTypeReference`, `.type(_:)`,
  `typeReference`) (specs/Language.md#type-values).
- Text and open Tag keys: a schema `key` may also be a `:Text` or a `:Tag` without a set, such as
  `name: :Text max 32 key` (a Tag key spells every key as a name). Keyed lists compare such keys by their UTF-8 bytes,
  which is Unicode scalar order with a prefix first, so deltas keep their by-element form; a top-level key leads a
  delta in its full encoding. The reference delta codec and generated wire code in both ports; `ReadKey` stays for
  integer and Tag-set keys (specs/Schemas.md#keyed-lists).
- Named types in schemas: `type :Name as :A | label: :B` names a type of one or more alternatives in the data namespace.
  Wherever it stands (field, argument, List element, Map value), `:Name` is its alternatives written in place, with the
  same constraints, encoding, values, canonical form and hash; as an alternative of a bigger union it is flattened. A
  named type of one alternative, such as `type :Path as :Text max 128`, is that type and no union, so it also stands as a
  key, a handle's id or with a default. Generated models declare one type per named union of several alternatives that
  every field of it takes (shared through `--use-models` like a tag set), and `GesSchemaType.Union` (Swift `union`) names
  it. Its values are literals or constants; a name in a bound, step or maximum is `schema.invalidUnion`. Formatting and
  highlighting know the declaration, where `type` is a keyword only before the declared type name, so a field or label
  `type` stays a name (specs/Schemas.md#declarations).
- Shared models: `schema generate --model <group> --use-models <other>=<A.B>` (repeatable; Generator option `UseModels`,
  Swift `useModels`, a list of `GesSchemaUsedModels` with `Namespace` and `Roots`) uses the types that the model generation of `other` declared in the namespace
  `A.B` for every schema, protocol, handle type and tag set that both generations lay out alike, instead of declaring them
  again, so a value of one generation stands in a field of the other; the header names the used parts. `<other>=` uses
  models at the top level of the module, named unqualified in Swift and `global::` in C# (specs/Schemas.md#shared-models).
  Several used generations give each part from the first of them, in the order given, that declares it; a group given
  twice is `cli.usage`, two used generations in one namespace `generate.usage`, and the header names one line per used
  generation. The split manifest's `useModels` is a list of objects with `namespace` and `roots`, and a `generate` step
  of a build file may name several `useModels`.
- Shared schema constants: `shared constant $name be literal` declares a constant once for every `.gess` source of a
  set. A file constant with a shared constant's name, and two shared constants of one name, are `schema.duplicateName`;
  the error of a repeated constant also names the other declaration (`GesSchemaException.Other`, Swift
  `GesSchemaError.other`). The canonical form, the hash and generated code are those of the literal.
- Model answers: a resolver may answer a generated model itself (`GesHandleResolveCall.SetState(IGesModel)`, Swift
  `setState(_:version:)` with a `GesModel`); after checking the schema name and hash the host trusts its value and skips
  the field check, so an answer costs about half of a Record answer. `GesHostBuilder.WithModelChecks()` (Swift
  `withModelChecks(_:)`) checks models like Records while debugging. Generated models with `--values` implement
  `IGesModel` (Swift `GesModel`) with `SchemaName`, and `GesHandleResolveCall` has a public constructor for native
  tests; `Model` (Swift `model(as:)`) reads the model of the call (specs/HostRuntime.md#model-answers). Without model
  checks the host also trusts a content hash a resolver passes with a model answer and does not hash the state; with
  `WithModelChecks(true)` it hashes, and a differing passed hash fails with `runtime.handleVersionMismatch`. A
  projected view is always hashed. The host, the network owner and `GesSchemaValues.ContentHash` (Swift
  `contentHash`) stream the product JSON bytes of the `hash(#ges)` content hash straight into SHA-256, reading a lazy
  Record field by field, without building the normalized Record, the JSON value tree or the text (about 1.4 µs and
  120 bytes in C#, 7.0 µs and 8 allocations in Swift); since the hash builds no map, a script's later whole use of a
  lazy model state is charged its fields. Swift Runtime and Network share one allocation-free SHA-256 (`GesSha256`).
- Unchanged answers: a read of a versioned type passes the version of the answer the asker holds as
  `GesHandleResolveCall.HeldVersion` (Swift `heldVersion`), and the resolver may answer `SetUnchanged()` (Swift
  `setUnchanged()`) while that version is still current for the read; the host keeps what it holds. Native callers pass
  the held version to the call's constructor and read `Unchanged` (Swift `isUnchanged`). Unchanged without a held
  version fails with `runtime.invalidHandleState`; the conformance handle setup gains `unchanged: true`
  (specs/HostRuntime.md#unchanged-answers).
- State cache: a host holds the states of versioned types across handlers, per type, identity, projection and party, and
  the first read of an object in a later handler passes the held version, alone, in a batch or for `resolved`
  arguments; an unchanged answer reads the held state without a copy or allocation. Least recently used entries go
  beyond `GesHostBuilder.WithHandleCacheLimit(entries)` (Swift `withHandleCacheLimit(_:)`), 1024 by default; a running or
  paused handler keeps the ones it read. `HandleCacheCount`, `HandleCacheEvictions` and `ForgetHandleStates()`,
  `(typeName)` and `(handle)` (Swift `handleCacheCount`, `handleCacheEvictions`, `forgetHandleStates()` and
  `forgetHandleStates(of:)`) inspect and drop it; commits, reported changes and resets drop entries. A handler that reads
  a static object answered unchanged: C# 5.5 µs and 1,832 B → about 1.5 µs and 0 B, Swift 3.3 µs and 18 allocations →
  1.4 µs and none (specs/HostRuntime.md#state-cache).
- Network unchanged answers: a store owner passes the version its resolver answered for each entry the receiver holds as
  the held version, and an entry answered `unchanged` is listed or answered `unchanged` without being checked, hashed or
  encoded; the receiver's cache resolver answers `unchanged` for the version it holds. The wire format is unchanged.
  Answering a resolve request of unchanged entries: C# 4.6 µs and 14.7 KB → 0.6 µs and 2.4 KB per entry, Swift 21.7 µs
  → 2.6 µs (specs/Network.md#stores).
- Generated models with `--values` get `ToStoredValue()` (Swift `toStoredValue()`): their Record with only the stored
  fields at every depth, which a store resolver, `Commit` or `Put` takes as it is, while `ToGesValue()` keeps the computed
  fields (specs/HostRuntime.md#handles).
- Schema types as parameter hints: a program compiled with declared handle types knows their state schemas, projections
  and every schema their fields reach, and names them as parameter hints, in `as` and in `is` like script records; the
  validator knows their fields, a handle field as its handle type. A schema type has no constructor, an unreachable one
  is unknown (`validate.invalidTypeConstructor`), and handle types of different schema sets that declare one name with
  different field names, order or script types are `validate.duplicateType`, naming those handle types
  (specs/Schemas.md#schema-types-in-scripts). A script record or catalog type named like a schema type the declared
  handle types reach is `validate.duplicateType`. A stored schema type needs fields of bounded size and with a script
  type. Stored records nest at most 8 levels deep.
- Internal stores: the store type hash covers the fields of nested records and schema types, so Programs whose nested
  types differ no longer share a store (`link.mismatchedStoreType`, specs/BinaryFormat.md).
- Subscriptions: `subscribe @X`, `subscribe @X(root)` and `subscribe handle` (and `unsubscribe …`) ask the owner of a
  type this host only caches to keep it current; as an expression either yields a Boolean. The host counts holders per
  target and calls the new route members `IGesChangeRoute.Subscribe`/`Unsubscribe` (Swift `subscribe(_:)`,
  `unsubscribe(_:)`) only for the first and the last, with `GesSubscriptionTarget` and `GesSubscriptionKind`; detaching
  and `Reset` release them, and the host's own stores need none. A watch of a cache now compiles and is set up while a
  subscription covers it. `GesHandleAccess.Cached` marks a cache at compile time. Opcodes `Subscribe` (0xF0) and
  `Unsubscribe` (0xF1), `validate.invalidSubscription` (specs/Language.md#subscriptions,
  specs/HostRuntime.md#subscriptions).
- Network store subscriptions: a connection's change route sends subscribe and unsubscribe frames (store frame kinds
  9 to 12); the owner answers with the initial state and then pushes each covered change after a commit through the
  connection's or server end's `StoreListener` (Swift `storeListener`), within the new options `MaxSubscriptions` and
  `MaxSubscribedBytes`. Refusals (`GesSubscriptionRefusal`: limit, not visible, not enumerable) arrive as the event
  `SubscriptionRefused`; the connection itself ends the subscription in its `ReceivingHost` (Swift `receivingHost`)
  through `GameEventScriptHost.RefuseSubscription`, whose observer hears `SubscriptionRefused`, also for static
  subscriptions. An accepted answer reaches `GameEventScriptHost.AcceptSubscription` (Swift `acceptSubscription(_:)`),
  which takes the membership of covered filtered cache watches from the initial state without firing, at the next pump
  after the changes reported before it; a connection reports it once the embedding has taken the events received before
  it and drops it when the subscription ended meanwhile, and a second answer to an accepted subscription is
  `network.malformed`. The initial state reports no change of an entry an unanswered subscription covers, so a watch without a filter
  hears no change it brought. A subscription that
  arrives before `Own` waits for it instead of being refused. A host reset keeps the
  other side's owned subscriptions; detach and reset release in subscription order and raise the first fatal route
  error after releasing everything. `StoreUpdated` events carry the cache `Changes`, which `ReportChanges` now accepts
  for cached types to fire the watches of a cache. Subscribed entries are current and never evicted; a full cache,
  also one the pages of a pushed frame fill, refuses its newest subscription before it closes. `Own` takes an optional host that counts the other side's subscriptions as
  watches of its source (specs/Network.md#store-subscriptions, specs/HostRuntime.md#subscriptions).
- `StoreUpdated` network events carry the cache view `Added`, `Changed`, `Removed` and `Evicted` (Swift `added`,
  `changed`, `removed`, `evicted`): the entries the cache gained from any source, holds at another entry hash, lost to
  the owner and evicted, in handle order. The view is net: an identity stands in at most one list per event. Generated
  ends pass them to `OnStoreUpdated` (Swift `.storeUpdated`), whose signature changes accordingly
  (specs/Network.md#cache-updates).
- Watches through a filtered projection of a cached type: `emit on every creation of @Target(:Strong) …` and the other
  change, creation and removal watches are set up while a subscription covers them, and follow what the cache applies:
  entering the view is a creation, leaving it, a removal or `notVisible` a removal, a change inside it a change; an
  eviction never fires and keeps the membership, and a later creation enters afresh; such a watch never fires as it is
  set up (specs/Language.md#deferred-sends, specs/HostRuntime.md#subscriptions).
- Trimmed text input: a network says `trim text from client` for the Texts its client sends, whose white space at both ends
  does not count, and `untrimmed` after `max` marks the Text types where it does (`text: :Text max 128 untrimmed`). The
  server's connection trims those Texts in received messages, ticks and transfers and in the operands of change requests,
  before its rights, checks and handlers, so a name sent as `"Hornet "` arrives as `"Hornet"`; ids, tags, Bytes and what
  the server sends stay as they are. `GesSchemaValues.TrimText` (Swift `trimText`, TypeScript `GesSchemaEncoder.trimText`)
  trims a Text for a form by the same white space set, that of `[:split on whitespace]`. Both words are contextual. The
  line enters the network hash as `trim client`, the clause the canonical form of its schema; schemas and networks without
  them keep their hashes, bytes and generated code, and the words change no encoding. The layouts name them as `trimsText`
  and `untrimmed`, the description as `GesNetwork.TrimsText` and `GesSchemaType.IsUntrimmed`
  (specs/Schemas.md#untrimmed-text, specs/Network.md#trimmed-text, specs/Semantics/Text.md#white-space).
- Static subscriptions: `client subscribes @X` and `server subscribes @X` in a `.gess` network subscribe the whole
  store the other side owns after every handshake, with its `owns` view and outside the host count; they enter the
  canonical form and the network hash, `schema.invalidRoute` rejects one the other side does not own, and the layout
  lists them as `subscriptions`. The limits and the refusal of store subscriptions apply; the new route member
  `IGesChangeRoute.SubscribesStore` (Swift `subscribesStore(_:projection:)`) lets a watch of such a cache count as covered
  (specs/Network.md#static-subscriptions, specs/Schemas.md#generation-layout).
- Store listeners: `GesHostBuilder.WithStoreListener(type, listener)` (Swift `withStoreListener(_:for:)`) with
  `IGesStoreListener.StoreChanged` (Swift `GesStoreListener.storeChanged`) hears the entries each commit created,
  changed and removed in a type the host owns, in application order and before the watchers fire: blocks, accepted
  change requests, compensations, store loads and the batches a native source reports. A type takes several listeners,
  called in registration order with the same lists; the same object twice for one type is an argument error. A throwing
  listener is reported as `runtime.storeListenerFailure`, the commit stands and the next listener is still called.
  `Reset()` without the storage reports the entries it empties as removed, so subscribed clients drop them. Subscriptions
  of the host's own types now count as watches: they call the source's `WatchesChanged` for the first and the last holder
  and feed `IsWatched` and `WatchedHandles` (specs/HostRuntime.md#store-listeners).
- Reading a host's own storage: `GameEventScriptHost.StorageResolver(type)` (Swift `storageResolver(_:)`) gives the one
  authoritative resolver of a type registered with `WithHandleStorage`, with which network connections own it and check,
  encode and hash each changed entry once for all clients; `StoredState(handle)` and `StoredEntries(type, root)` (Swift
  `storedState(_:)`, `storedEntries(_:root:)`) read committed entries as `GesStoredEntry` without a copy, the state with
  its computed fields and the handle with its revision. An enumeration ends with its type's next change
  (specs/HostRuntime.md#reading-the-storage). An accepted change request commits its checked entries without checking and
  normalizing them a second time.
- Store reads `@X[:keys]`, `[:values]` and `[:entries]` (also `@X(root)[…]`) that feed a `for` loop or an iterator
  chain, directly or through a `let` used only there, read the entries one at a time in key order instead of listing
  them first (specs/Language.md#lazy-store-reads). Resolvers may enumerate entries with their states
  (`IGesHandleResolver.Enumerate`, Swift `enumerate(root:)` with `GesHandleEnumeration`, which may throw mid-way);
  `GesStore` and internal stores do. Reads of one store share a running enumeration, which ends when it completes, fails, loses
  its last lazy read, a commit changes an entry of its type or the invocation ends; a later read enumerates afresh. Bytecode flag
  Iterate (0x20) on the store reads of keys, values and entries.
- Handles refer to objects outside the host: `handle @Drone of :DroneState with id :Number integer between 0 and 255
  versioned by revision` in a schema source declares a handle type with a bounded id, an optional version
  (`revision [max n]`, `hash(#sha1)`, `hash(#sha256)` or `hash(#ges)`, which GES computes) and the schema of its state.
  `attached to @Unit [with part ...]` declares objects that belong to a root and share its version, `keyed by @Unit
  [with part ...] [versioned by ...]` objects identified by a root and a part with their own version, owner and
  source; a root that has a root is `schema.invalidHandle`. A type without `of` is stateless: a state read is a
  compile error naming the missing `of` (specs/Schemas.md#handles). Scripts name them `@Drone`
  and `@Drone~`, read `h.@id`, `h.@version`, `h.@root`, `h.@part` and the state's fields, which a host resolver delivers lazily per
  handler, compare them by type and identity, test them with `is`, and use them as Map keys and timer names
  (specs/Language.md#handles, specs/HostRuntime.md#handles). Text form `@Drone:7~120`, document literals with refs
  (`~#live`), product JSON `Handle` objects, wire encodings of ids and versions, network `owns` routes, generated
  `<Name>Handle` model types, `GesHandle`, `GesHash20`/`GesHash32`, `WithHandleTypes`, `WithHandleResolver`,
  `ResolveRef` and the `HandleType` import (0x22) (specs/PublicApi.md#handle-api).
- `resolved` handler parameters: `on Shoot(shotAt as @Target resolved)` holds a message until the state of the named
  handles is current and skips the handler, counted by `SkippedDispatchCount`, when one is missing or not visible, or
  when its resolver fails or answers invalidly: the failure is recorded once per skipped handler, `Receive` never
  throws, the other handlers run and a message whose handlers are all skipped counts as delivered. `DispatchSkipped`
  (Swift `dispatchSkipped(_:id:signatureID:argument:)`) reports the position of the skipping argument.
  Messages wait per route and closing a connection drops them. A newer `latest` message replaces a held one before the
  queue limit is checked and queues the complete messages that then lead its route, so a route mixing complete and
  held messages does not block; a route that empties is removed, so a later message is admitted as if the route had
  never held one. Nested
  handles are not resolved. A network receiver batches one resolve request and asks nothing when the state came with
  the message or a pinned version is cached (specs/HostRuntime.md#resolved-arguments). Handle meta members
  `.@id`, `.@version`, `.@root`, `.@part`, `.@cached`, `.@resolved` and `.@missing` chain; an unknown one or `.@` on
  another value is `validate.invalidHandleUse`, and state fields may now be named `id`, `version` or `root`
  (specs/Language.md#handles).
- A full network store cache evicts its least recently used entries that no held message waits for and tells the
  owner with a batched forget frame (store frame kind 4); `network.queueFull` remains only when eviction cannot free
  enough (specs/Network.md#cache-eviction).
- Stores collect content objects of one Text-id handle type in documents: `:Store(@Unit)` files hold entries,
  `module drone.heavy { ... }` blocks and `import 'path'` of further store files or of one entry's document; entries
  refer to each other with `@scout`, `@drone.heavy` or `@Unit:scout` and pin with `~`, which fills in the content hash
  of the target. Reading resolves every import within named roots and then checks ids, references and state schemas in
  one pass, reporting all errors at once, sorted by file and position, with `store.*` codes, an unknown reference with
  a suggestion; an entry with a rejected key is not checked further (specs/Documents.md#stores). Handles whose object
  is absent print and load, and a host loading its own stores accepts a part that names a removed root as written
  (specs/HostRuntime.md#loading-stores). `GesStore.Read` (Swift
  `GesStore.read`) reads one through a host file source and returns entries with handle, value and origin, sorted by
  id (specs/PublicApi.md#stores). `document check <store.gesd> ... --schema ...` checks stores in both CLIs;
  highlighting and the editor grammars know store files and references.
- One store file set can hold several handle types: `:Store(@Hull, @Unit)` files group their items in `@Hull { ... }`
  sections, and imports in a section add that type's part of another file. `GesStore.Read(types, roots, files)`
  (Swift `read(_:roots:files:)`) reads a subset of the types in one read, resolving complete handles and pins between
  them; sections of other types are dropped and their imports never requested. `store.sectionType` reports a section
  outside the header, `store.typeNotInHeader` a read type no root header names. `document check` reads every given
  store file in one read, of all header types or of the types of `--store @Type`; `--program` reads internal types
  against the record constructors of the given Programs.
- Stores can be read from versioned sources: the host passes root handles, such as `@Repository:content` of a
  stateless `handle @Repository with id :Text max 64 versioned by hash(#sha1)`, each with a path, and
  `GesStore.Read(type, roots, source)` (Swift `read(_:roots:source:)`) asks an `IGesStoreSource` (Swift
  `GesStoreSource`) for the text of every file per root and path, pins each root to the version of its first answer
  and reports the roots read as `Sources` (specs/Documents.md#reading-from-handles). A store is the
  handle resolver of its type, so a host can register it for scripts. `generate --model --stores` writes a typed
  `<Name>Store` for every model root that is a Text-id handle type's state, with typed entries, `module`, `index` and
  its dependencies as parameters (specs/Schemas.md#model-stores); it passes every resolver member on to the untyped
  store, its projection indices keep their projection, and a parameter named `source` or `dependencies` is
  `generate.nameCollision`.
- A store is one read API whatever its source: lookup by id, entries and modules in id order (ascending Unicode scalar
  value, a prefix first, as printed store documents, `ges store export`, generated model stores and network caches
  order them; specs/Semantics/Determinism.md#text-order), projection indexes with
  one version per entry and use as the resolver. A host holds at most one store per handle type, and its owner, the
  host that reads it or the side that `owns` the type, alone answers index and resolve requests
  (specs/Documents.md#the-store-model).
- Projections name the part of a state a handle may read: `projection :UnitDisplay of :Composition as { name, kinds,
  icon: presentation.icon }` in a schema source takes fields of a schema, also through Records under a new name
  (specs/Schemas.md#projections). Scripts declare `@Unit(:UnitDisplay)` and `@Unit(:UnitDisplay)~`, read only the
  projection's fields, convert to narrower projections and never widen, also not with `as`
  (`validate.invalidProjection`, `validate.handleWidening`); `c as :UnitDisplay` projects plain data too
  (specs/Language.md#projections). A `hash(#ges)` version hashes the projection. Resolvers see the asking
  `Projection` and `Party`, may answer `SetNotVisible()` (`runtime.handleNotVisible` for the observer) and resolve the
  handles of a List at once with `ResolveMany`; the cache keys by projection (specs/HostRuntime.md#handles). Generated
  projection models convert from their sources (`UnitDisplay(composition)`, C# `UnitDisplay.From`), and generated
  stores keep an index per projection (`units.index(UnitDisplay.self)`, C# `UnitDisplayIndex`), built on
  `GesStore.Index(projection)` (Swift `index(_:)`); `GesHandleType.Projections` and `GesSchema.Source` describe them.
- Filtered projections: `projection :Overheating of :HeatState as { temperature, limit } where temperature > limit`, or
  `projection :Hot of :HeatState where hot` with all stored fields, add a Boolean rule over the source's fields,
  computed fields included (`schema.invalidExpression`, `schema.computedMayBeAbsent`). The rule and the fields it reads
  enter the canonical form and hash, and generated source models test it with `MatchesHot` (Swift `matchesHot`)
  (specs/Schemas.md#filtered-projections).
- Scripts read through filtered projections: a handle outside the filter converts to `nothing` for `@X(:P)` and
  `as :P`, has no version there, and `as :P` on a Record that fails the rule gives `nothing`. Stores are read through
  projections with `@X(:P)[:count]`, `[:keys]`, `[:values]` and `[:entries]`, listing only the matching entries with
  handles that carry the view (`validate.invalidProjection`). `GesStore.Index(projection)` skips non-members, and
  `GesSchemaValues.ContentHash(handleType, projection, state)` returns `GesHash32?` (specs/Language.md#filtered-views).
- Deferred sends watch through filtered projections: `emit on every creation of @Reactor(:Overheating) …` and an entry
  handle that carries a projection fire on membership. Entering the view is a creation, leaving it a removal, a change
  inside it a change; a change outside fires nothing, and a cache eviction is no removal. A store watch through a
  filtered projection needs a source that lists its entries (`validate.invalidProjection`,
  specs/HostRuntime.md#deferred-sends).
- Verbs through projected bindings: in `on Cool(reactor as @Reactor(:Hot))`, `set reactor.title to 'Cooled'` writes
  the place of the state the projection's `title` takes, also one inside a Record, whether or not the entry stays in a
  filtered view. A field outside the projection and `set` of the whole entry are `validate.invalidVerb`, and reads
  through a filtered view after a commit see the new membership (specs/Language.md#transactions).
- Network stores of filtered projections: `server owns @Drone as :Heavy` lists only the entries that pass the rule,
  answers the others `notVisible`, sends a `notVisible` marker when a held entry leaves the view and the full entry
  when it enters again (specs/Network.md#stores).
- Network `owns` routes name the projection the other side reads and whether the owner sends state along:
  `server owns @Unit as :UnitPublic sending state`. Routes from the owner must carry that projection or a narrower one
  (`schema.invalidProjection`) and cannot pin revision handles (`schema.invalidHandle`); both enter the network hash
  and `GesNetworkOwner.Projection`/`SendsState` (Swift `projection`/`sendsState`) (specs/Network.md#declaration).
- Network sessions carry stores (specs/Network.md#stores): the receiver of an `owns` route holds a cache store of the
  owned type (`GesNetworkConnection.Store(type)`, Swift `store(_:)`) that it fills with `Fetch(type, module)`, which
  syncs the index of one module by identity and entry hash and loads only new or changed entries, and with a batched
  `Resolve(handles)`; `Resolver(type)` reads the cache. The owner registers its objects with `Own(type, resolver)` and
  answers with full entries or entry deltas (specs/Schemas.md#entry-deltas), remembering per connection what the
  receiver holds. `sending state` routes send the entries a message names before the message, and a `latest`
  message never arrives before the state it names. Store frames are reliable and travel on channels after the routes;
  `StoreUpdated` events, `MaxStoreBytes` (which also counts the store indices a connection holds open) and
  `network.storeFailed` report on them, and the network hash gains a `store` line per owned type. When an error closes
  an owner's connection with `network.storeFailed`, for example one its store resolver threw, the owner's `closed` event
  and the server end's `clientDisconnected` (or client end's `disconnected`) event carry the error's description in
  `Cause` (Swift `cause`); it stays local, and the peer receives only the type name as detail. Index items and entries
  carry the *entry hash*, SHA-256 over the full record of the view state (specs/Schemas.md#entry-deltas; TypeScript
  `GesStoreEntry.entryHash`), which the receiver checks over the record it rebuilds before decoding, so a resolver answer
  between the steps of a field travels rounded and a commit that rounds to the held state is not pushed. An entry of a
  type `versioned by hash(#ges)` carries its content hash as the native version (32 more bytes), computed by the owner
  over the state its own record decodes to; the receiver answers it without hashing. A server end pushes each store
  change in one push round over all its connections (specs/Network.md#push-work): the owner checks, encodes and hashes
  each changed entry's answer once per change, writes one delta per distinct base shared by every connection holding
  that base, and calls the resolver and the visibility rule once per group of connections with the same view, party and
  party values, passing the group's last pushed version; a failing resolver closes the group's connections, and a
  resolver's answer must depend only on its call inputs (specs/HostRuntime.md). An owner entry table numbers each entry
  once and keeps an entry while a connection holds it; an entry no connection took leaves it when an index of its module
  no longer lists it. Per changed entry and connection of a 12-field store, the owner's push costs about 3.6 µs at one
  connection and 0.18 µs at 1,000 in C# (15.7 and 0.83 µs in Swift), the receiver's apply 1.8 µs (Swift 6.0 µs). Store
  frames count toward the send queue's message and byte limits together with their message, and the derived send queue
  holds the largest message together with the store frames of one entry: a send that does not fit reports `queueFull`
  (or `messageTooLarge`) and queues neither, a message the connection refuses queues none of its store frames, and the
  owner keeps what it remembers of the receiver's entries. A `resolved` argument whose resolve request a full send queue
  left unsent waits until the request is sent once the queue has room and is answered. The cache keeps an entry's
  stored fields and the receiving host adds the computed ones, and a resolver fault while the host applies reported
  changes or an accepted subscription outside a handler, from reading an entry or from listing the store, reaches the
  runtime observer.
- Both CLIs take `--schema <file.gess>` (repeatable, with file-name patterns) for `compile`, `check` and `run`: the
  files are read as one schema set, and the handle types it declares reach every compilation, including scenarios,
  console input, `:load`, `:reload` and `:edit`. With `--schema`, every handle type a `.gesb` input imports must match
  the schemas, or loading fails with `link.mismatchedHandleType`; `:reload` reads the schema files again and keeps the
  session if they fail. The CLI registers no resolver, so a Program that reads handle state fails to load with
  `link.missingHandleResolver`. The guide [Refer to host objects with handles](docs/guide/Handles.md) walks through
  schema, script, resolvers in C# and Swift, text form, documents and refs.
- `document check --schema <file.gess>` (both CLIs; repeatable, with file-name patterns) reads the files as one schema
  set and checks each document against the schema its header names, as `GesSchemaSet.CheckDocument` does: a pinned
  reference such as `parts: [@Unit:x~#live]` in an unpinned handle field now fails with `document.unexpectedVersion`
  instead of passing as merely readable. `:Schema('file.gess')` resolves relative to the document and must be one of
  the given files; a schema the set does not hold is `schema.unknownName`, and documents without a header are only read.
  Without `--schema` the command is unchanged.
- Handle resolution details (specs/HostRuntime.md#handles): a state read without a static handle type resolves through
  the type's resolver when one is registered and otherwise reads Nothing; a resolver of a revision or hash type that
  passes no version answers for the carried version, and a handle without one fails with `runtime.invalidHandleState`;
  fatal runtime failures of a resolver propagate unchanged. A resolver's `SetState` or `SetDocument` (Swift
  `setState(_:version:)`, `setDocument(_:version:)`) with a version other than Nothing for a handle type without
  `versioned by` is rejected at the call as an invalid argument (C# `ArgumentException`, Swift
  `GesApiError.invalidArgument`) whose message names the type, such as `@Profile has no version.`; a host read whose
  resolver lets the error escape fails with `runtime.handleResolveFailed`. State answers given as a Record or Map are
  checked directly on the value, by the same rules as a store document. A resolver, store file or external store may
  answer a Record holding the geometry library's `:Box`, `:Poly` and `:Disc` values where the state schema declares
  them, checked like their document forms (unit, axes, radius); the host adds the state's computed fields, also after
  `h as :State`, while the content hash stays over the stored fields and a writable source commits only the stored
  fields at every depth (specs/HostRuntime.md#resolvers). A handle batch groups requests by type, projection and part
  shape, `Handles(root)` compares roots by identity, reading an identity without its declared part is malformed, and a
  cast creates the resolver duty only for a statically typed handle. A handler that reads 1 entity and 8 part views
  answered unchanged and 8 small state records with new versions costs about 24.5 µs and 5,760 B in C# and 18.9 µs and
  82 allocations in Swift, mostly the records' `ToGesValue()`
  (docs/development/HostDataReadPerformance.md#8-step-16-host-data-reads-without-documents).
  `ResolveRef` returns no handle (C# null, Swift nil) for an unknown ref, and resolvers of types without refs need not
  implement it. Programs link handle types by `LinkHash` (Swift `linkHash`), which also covers the state schema's
  hash. Documents reject a version or ref on a handle in an unpinned `@Name` field with `document.unexpectedVersion`,
  values in handle Maps take the union alternative the check chose, and schema state with a free `:Map` or `:List`
  field reads as unchecked data. In the text form a part that starts with `/` or contains `//` is quoted, `~#name`
  takes tag characters and every other ref is quoted Text (`~'1.0'`). Generated Swift handle types throw
  `GesApiError.invalidArgument` for an id or part out of range, and `init(_ handle: GesHandle)` throws for another
  type or form, like C# `FromHandle`. Split output (`-d`) puts each generated `<Name>Handle` into a file of its own
  (`--split schema`) or into the file of the source that declares the handle type (`--split file`). A model field of a
  handle type reaches only its `<Name>Handle` and, for a type with a root, the root's handle type, never the state schema, which
  the handle names in documentation only; a state model is generated only when it is selected or reached otherwise. Markdown Conformance scripts ref answers, `ResolveRef` results and input
  rejections such as `wire.unresolvedRef` (specs/Conformance/MarkdownFormat.md#handle-setup).
- Named timers and heartbeats: `emit after 30s named 'timeout' GiveUp()` names a delayed send so that a later send
  of the same name replaces it, and `emit every 1s named 'beat' Heartbeat()` (also `publish`) repeats one period after
  each completed firing. `cancel key`, `cancel named` and `cancel all` remove timers of the executing Program instance
  and yield whether anything was removed; `cancel` is a reserved keyword and can no longer name a function, predicate,
  binding or argument label except in backticks (`` `cancel` ``) (specs/Language.md#named-timers-and-heartbeats,
  specs/HostRuntime.md#named-timers). New opcodes `EmitNamed` (0xE1, with the `Repeat` flag 0x20), `PublishNamed`
  (0xE2) and `CancelTimers` (0xE3); `RuntimeLimits.MaxNamedTimers`; `Host.PendingTimers` with `GesTimerInfo`; observer
  `MessageScheduled` reports the timer name and period. Re-arming a repeating timer counts against
  `MaxQueuedMessages` and stops the timer when the queue is full.
- `Host.Reset()` (Swift `reset()`) discards queued, delayed and timer work, keeps the loaded Programs, handlers and the
  random generator, and requeues every instance's initialization for a new `Start`; the observer receives `HostReset`
  (specs/HostRuntime.md#host-reset). A reset is rejected from observer and publish-sink callbacks of host operations, and
  a failed start has already detached its Programs, so they are loaded again after the reset.
- Schema messages and message sets have a namespace of their own, so a message or set may share its name with a schema,
  tag set or network; a network route names a message or set without `:` (`client sends Move reliable`). Where a name
  is in both namespaces, a root is written `:Name` for the schema or network and `Name()` for the message or set; the
  plain name is `schema.ambiguousName` (specs/Schemas.md#declarations). Generated comments and close details also write
  messages and sets without `:` (`client sends Commands reliable`, `undecodable Commands`).
- `ges schema generate --message-suffix <text>` (`GesSchemaGenerateOptions.MessageSuffix`, Swift `messageSuffix`)
  appends a suffix to every generated message type name, such as `MoveMessage`. Hashes, documents and wire bytes keep the
  declared names, so generations with different suffixes interoperate; a message type that collides with another
  generated type is `generate.nameCollision` (specs/Schemas.md#message-type-names). Model code takes the suffix too, so
  a command `Shield` and its component `:Shield` may share a name in one model group (`ShieldMessage` beside `Shield`;
  set cases and GES message names stay `Shield`). With `--models`, suffixed wire messages convert to the models of the
  same suffix.
- Schema message arguments take `default <literal>` under the rules of field defaults; the default enters the canonical
  form and the hash, while the wire always carries every argument. `GesSchemaValues.CompleteMessage` (Swift
  `completeMessage(_:_:)`), for a `GesSchema` without binding as for a bound schema, fills left-out arguments with their defaults and optional ones with `nothing`, reporting
  `wire.missingField` or `wire.typeMismatch` otherwise; generated code with values offers it as `ReadMessageLenient`
  (Swift `read(lenientMessage:)`), and generated initializers take the defaults (specs/Schemas.md#lenient-read).
- Generated models hold free data: a `:Map` field is a `GesDataMap` and a `:List` without an element type a
  `GesDataList`. Reading takes a Map or List of data and reports any other value, an external one included, as
  `wire.typeMismatch`; Swift models that hold free data stay `Hashable`, `Codable` and `Sendable`. `[:]` and `[]` are the empty defaults of such fields and of typed Lists
  (`GesSchemaDefaultKind.Empty`), so `[]` is no longer a syntax error but `schema.invalidDefault` where it does not fit
  (specs/Schemas.md#model-types).
- `GesDataMap` and `GesDataList` are immutable Maps and Lists of data that reject external values when created; in
  Swift they are `Sendable`. Swift `GesValue`, `GesDataMap` and `GesDataList` are `Codable` as the value object of the
  V1 value JSON (specs/PublicApi.md#free-data).
- Message sets take parameters: `messages DroneCommands(ids: :List(:DroneId) max 64 default []) as (MoveTo, Hold)`
  writes the parameters before the member index, and its value form is a message named after the set with the
  parameters and the argument `message` holding the carried message. Generated wire sets expose the parameters next to
  the selected member (specs/Schemas.md#set-parameters).
- `model(group) messages Name` generates a model set: a value type with the set's parameters and `Case`, model types
  for the reached messages and conversions to and from Messages (Swift `toMessage()`, `init(message:)`,
  `init(lenientMessage:)`; C# `ToMessage()`, `FromMessage`, `FromMessageLenient`). Two model sets that share members
  convert into each other where the case fits (Swift `init?(_:)`, C# `From`) (specs/Schemas.md#model-message-sets).
  Wire code with `--models` counts only the model groups whose models it converts to, so a message `Shield` of one group
  no longer collides with a schema `:Shield` of a group generated elsewhere; a real collision names both groups and
  suggests separate wire generations.
- Message arguments and set parameters accept the empty defaults `[]` for a List and `[:]` for a Map.
- The VS Code extension offers the syntax completions of Sublime Text and TextMate: keywords, built-in types after
  `as`, `is` and `:`, and collection selectors after `[:`. The shared catalog now lists every selector and more keywords.
- Record fields take defaults: `bearing: :Number clamped between 0 and 360 default 0` gives the field its default when
  a constructor call, a Map cast or `parse` leaves it out or passes `nothing`; the default is cast and clamped like an
  argument (specs/Language.md#records-and-custom-types).
- A type with a root may omit its part: `handle @Enemy of :EnemyState keyed by @Bot` declares one object per root,
  identified by the root's id alone. Handles of different types are never equal; handles order by type, root and part.
  `h.root` is the root without its version, `h.id.root` and `h.id.part` read the identity. Keyed handles write
  `@Enemy:3`, `@Stats:3/7`, `@Enemy:3~12` and `@Stats:3/7~12`, a Text part containing `~` quoted; generated keyed
  handles hold the root's id, the part and their own version (specs/Schemas.md#handles).
- Scripts read stores: `@Hull[:count]`, `[:keys]`, `[:values]` and `[:entries]` list every object of a handle type in
  key order, `@Ship(fleet)[:keys]` the parts of one root. A resolver lists its objects through the new
  `IGesHandleResolver.Handles` (Swift `handles(root:)`), which `GesStore` implements; a type whose resolver does not
  list reads as `nothing`, and `GesProgramBuilder.WithEnumerableHandleTypes` lets the compiler warn about it with
  `validate.handleTypeNotEnumerable` in the new `Warnings` (specs/Language.md#stores).
- Bounded Lists: `:List(T) exactly n` is a fixed List of `n` elements next to `max n`, in schemas and script record
  fields alike. Its `default` is the fill element, so a left-out or shorter List is filled; without one a shorter List
  is `wire.tooShort` or `document.outOfRange`. It encodes without a count, generates code that fills it and reports
  `IsExact` (Swift `isExact`); record fields take `:List(T)` with `max n` or `exactly n`, giving `nothing` for a List
  that is too long or an element that does not convert (specs/Schemas.md#fixed-lists,
  specs/Language.md#records-and-custom-types). Generated C#, Swift and TypeScript models that read a GES value leaving
  out a fixed List with a tag default, such as `weapons: :List(:Tag(#none, #sword)) exactly 2 default #none`, fill it
  with `n` tags as the value path does.
- Internal stores: `handle @Unit of :Unit with id :Number integer between 1 and 999` (or `with id :Text max n`, or
  `keyed by @Root [with part ...]`) in a script source declares a handle type whose entries the host keeps, one
  bounded record per key; `@Unit(id)` and `@Part(root, part)` make their handles, a missing entry reads `nothing` with
  `.@missing` true while a field never written reads its record default, and Programs of one host share a store by name. A differing redeclaration or a resolver of the same name
  is `link.mismatchedStoreType`; an invalid declaration is `validate.invalidHandleDeclaration`, also for a stored
  record with an unlabeled field. Each type has one revision counter: every changed entry and every removal takes its
  next value (specs/Language.md#internal-stores, specs/HostRuntime.md#internal-stores).
- Transactions: `transaction { ... }` changes internal stores all or nothing with the verbs `set`, `add`, `subtract`,
  `scale`, `raise`, `lower`, `append` and `remove`. The body reads the state before the block and cannot send, cancel
  or nest (`validate.verbOutsideTransaction`, `validate.forbiddenInTransaction`, `validate.invalidVerb`); a commit
  normalizes each changed entry through its record type and checks the host's logical-byte storage limit, otherwise
  the block is rejected with a reason. `set ... to nothing` resets a field to its default, also where the value is
  cast to the field's type (an element rejects `nothing`). `let t be transaction { ... }` binds the block's `@Transaction` entry of the
  bounded host transaction log (`id`, `status`, `reason`, ...) (specs/Language.md#transactions,
  specs/HostRuntime.md#transaction-log). Internal handles never leave the host: publishing one is
  `validate.internalHandleOutbound` or `runtime.internalHandleOutbound`.
- `[:argmax]` and `[:argmin]` give the key of the largest or smallest value of a List or store, and `@X[:bytes]` and
  `@X[:entryBytes]` the logical size of a store and of its entries (specs/Language.md#transactions,
  specs/HostRuntime.md#logical-bytes).
- Host storage API: `GesHostBuilder.WithStorageLimit`, `StorageLimit`, `StorageBytes`, `StorageBytesOf`, `EntryBytesOf`
  (also on the Program, so a game can check before Start that one full entry of each internal type fits),
  `DroppedWrites`, `LastTransactionId`, `SnapshotStores()` with `GesStoreSnapshot`, `GesTransactionReason`,
  `GesRuntimeLimits.MaxTransactionLog`, the observer callbacks `TransactionCommitted` and `TransactionRejected`, and
  `Reset(keepStorage)` (specs/PublicApi.md#host-storage). `LoadStores(document, types)` (Swift
  `loadStores(_:types:)`) replaces the entries of the requested types with those of a store document as one ordinary
  transaction with id, log entry, observer callbacks and watcher sends, returning `GesStoreLoadResult`; internal types
  are read against the record constructor of their Program (specs/HostRuntime.md#loading-stores). `PrintStores(types)`
  (Swift `printStores(_:)`) prints owned types as a store document that `LoadStores` reads back, without `types` those
  of the host's own storage and none of a native source, so that the document always loads:
  sections in the given order or by name, entries in key order, without default-valued and computed fields
  (specs/HostRuntime.md#printing-stores). Bytecode adds opcodes `0xE4..0xED` and the `StoreType`
  binding (0x23) (specs/Bytecode.md#transactions, specs/BinaryFormat.md). The editor grammars, completions and
  snippets know `handle`, `transaction`, the verbs and the new selectors.
- Change requests: a host that owns a handle type takes the transactions of other parties with
  `SubmitChangeRequest(request, sink)` (Swift `submitChangeRequest(_:sink:)`), checks them between messages (route,
  native `IGesChangeValidator`, replay of the verbs, field rules) and commits each whole or rejects it whole, answering
  the sink once. A read-only type's `IGesChangeParticipant` decides proposals with the current and proposed records at
  once or later through `AnswerChangeRequest`; pending requests show as `#pending` in the log, expire with
  `#unreachable` after `WithChangeRequestTimeout` and are bounded by `GesRuntimeLimits.MaxPendingTransactions`.
  `GesTransactionReason` adds `NoRight`, `Refused`, `Undecided`, `OwnerLimit`, `Unreachable` and `PendingLimit`, and
  `@Transaction` entries read a `detail` tag (specs/HostRuntime.md#change-requests, specs/PublicApi.md#change-requests).
  A writer host routes a type another host owns with `WithChangeRoute(type, route)` (Swift `withChangeRoute(_:for:)`):
  a block that changes it sends its operations through `IGesChangeRoute.Send` and stays `#pending` until
  `ReceiveChangeAnswer` settles it, firing `success` and `failure` watchers then.
- Change request handlers: `on changeRequest(request) for @Type { ... }` lets a Program decide change requests to an
  owned type in GES. The handler reads `request.author`, `request.transaction`, `request.key` (always `nothing` for now)
  and `request.changes` with each entry's `current`, `proposed` and `fields`, and ends with `accept` or
  `reject [#tag]`; the host runs it after the type's field rules, rejecting with `#refused` or, when it faults or does
  not decide, `#undecided`. `current` and `proposed` include the computed fields of their schemas. `refuse entry [at
  place] [with #tag]` collects an issue at a checked place such as `card.displayName` or `steps[at].name`
  (`validate.invalidRefusal` for a place the state lacks, a computed field or a type without a state) and the handler
  goes on; `accept` with collected issues rejects with `#refused` and no detail, `reject` keeps its detail, and the host
  maps each issue to the operations whose paths contain the place or lie inside it, else to the nearest one on the
  entry (specs/HostRuntime.md#issues-at-places); an entry the request does not change is `#undecided`. Native
  validators and participants map places the same way with `GesChangeRequest.IssuesAt` (Swift `issues(at:)`) and
  `GesChangePlaceIssue`.
  Handlers cannot change stores, send, cancel or draw random values
  (`validate.forbiddenInChangeRequest`), must decide on every path (`validate.undecidedChangeRequest`), and each type
  has at most one (`validate.duplicateChangeRequestHandler`, `validate.invalidChangeRequestHandler`, at load
  `link.invalidChangeRequestHandler`) (specs/Language.md#change-requests, specs/HostRuntime.md#change-requests).
  Bytecode adds the `ChangeRequestHandler` binding (0x14) (specs/Bytecode.md#entry-tables). The editor grammars,
  completions, snippets and the `.gesb` viewer know the new form.
- Network `owns` routes accept change requests with `accepting changes from client` (or `server`), naming the side
  opposite the owner; without it the owner answers change requests to the store with `#noRight`. Accepting changes to
  a type without state is `schema.invalidHandle`, naming the owner's own side `schema.invalidRoute`. The network hash
  marks such `owns` and `store` lines with `accepting`, `GesNetworkOwner` and `GesNetworkStore` add `AcceptsChanges`,
  and the generation layout adds `acceptingChanges` (specs/Network.md#declaration). The editor grammars know the clause.
- Network connections carry change requests: `ChangeRoute` (Swift `changeRoute`) is the route a writer host
  registers for a received store, the owner reports `ChangeRequested` events with the request and answers through
  `ChangeAnswers` or `AnswerChange`, and the writer reports `ChangeAnswered` for `ReceiveChangeAnswer`. A store that does
  not accept changes answers `#noRight` and one without a resolver `#notOwned` at once; `Own` needs a party of at
  least 1 on a store that accepts changes. An operation names the place in the entry's state it changes as one text, its
  `Path` (Swift and TypeScript `path`): a field `health`, an element `tags[2]`, a place inside a record `card.bio` or in
  an element `steps[3].name`, at most 16 names and indices, none for the whole entry (specs/HostRuntime.md#change-paths).
  Frames carry the same text, and one that is no path closes the connection with `network.malformed`. Owner hosts and
  `GesChangeCheck` apply every verb at such a place: they create an absent record on the way, compare the base of the whole
  element below a List element, and name the operation nearest to a broken rule in their issues. A view gives the right to
  the places it shows, also to one it takes from inside a Record. Scripts write such places in a `transaction`
  block, of external types owned or routed and also through a projection: `set flow.steps[at].name to 'Refuel'`, `add 1 to
  profile.card.points` (specs/Language.md#places-inside-a-field). In an internal store, as in `set @Unit(1).weapon.power to 3`,
  the records on the path pass their constructors when the block ends, so their clamps, bounded Lists and computed fields hold.
  Bytecode adds the opcode
  `TransactionPath` (0xF3, specs/Bytecode.md#transactions). Store frames add kinds `5` and `6` (specs/Network.md#change-requests).
- Generated typed ends report the store events of their network's `owns` routes: `OnStoreUpdated` (Swift
  `storeUpdated`) on the side that holds a store the other side owns, `OnChangeRequested` and `OnCompensationRequested`
  on an owner that accepts changes, and `OnChangeAnswered` and `OnCompensationAnswered` on the side whose changes it
  accepts. Networks without owners generate unchanged code (specs/Schemas.md#typed-ends).
- Handle declarations in schema sources take a change policy after `versioned by`: `conflicts reject` (default),
  `conflicts keep [max n]` and `without overwrite`. The clauses are owner policy, not part of the canonical form or
  hash; `GesHandleType` reports them as `Conflicts` (`GesConflictPolicy`), `MaxConflicts` and `ForbidsOverwrite`
  (specs/Schemas.md#handles).
- Routed blocks send change bases: on a `conflicts keep` or `without overwrite` type each `set`, `remove first` and entry `remove` carries the
  value the handler read as a `GesChangeBase` (`Absent`, up to 8 canonical wire bytes, or their FNV-1a 64 hash), and a
  `transaction overwrite` block sends `Overwrite` and no bases. `GesChangeOperation` adds `Base`, `GesChangeRequest`
  adds `Overwrite` and `IGesChangeRoute.Send` (Swift `send(_:operations:overwrite:)`) takes the flag. Store frame `5`
  adds a flags byte and a base per operation (specs/HostRuntime.md#change-bases, specs/Network.md#store-frames).
- Owners check change bases: a base that no longer matches the owner's committed value rejects the request with
  `#conflict` unless the replay ends at the same value, and on a `without overwrite` type an overwrite request, a
  `RemoveAll` or a `set`, `remove first` or entry `remove` without a base is `#overwriteForbidden`.
  `GesTransactionReason` adds `Conflict` (15) and `OverwriteForbidden` (16) (specs/HostRuntime.md#change-requests).
- Parked conflicts: an owner rejects a conflicting request on `conflicts keep` types with `#conflict` and parks one
  entry per conflicting path in the built-in internal store `@Conflict` (author, transaction, entry, path and the printed
  base, current and proposed values). Scripts read it and only `remove` its entries; prints, loads and snapshots include
  it while it holds entries. `GesChangeAnswer.Conflicts`, `ReceiveChangeAnswer(..., conflicts)`, `@Transaction.conflicts`
  and the `conflict` watch report the count; `GesHostBuilder.WithConflictTextLimit` (default 4096 bytes) bounds a printed
  value, and `#ownerLimit` rejects what exceeds the limits. Store frame `6` adds a conflict count and
  `AnswerChange(..., conflicts)` sends it (specs/HostRuntime.md#parked-conflicts, specs/Language.md#parked-conflicts,
  specs/Network.md#store-frames). `transaction` is accepted as an argument label.
- Keyed transactions: `transaction keyed by expression { … }` (also with `overwrite` and `let t be`) evaluates a Text of
  1 to 128 UTF-8 bytes or an integral Number once before the block; a repeat of the key within the window
  (`GesHostBuilder.WithIdempotencyWindow`, 60 s by default) runs nothing and binds the first transaction's id, which
  stays readable while the key lives. Transient results leave the key free; `GesRuntimeLimits.MaxIdempotencyKeys`
  (1024) and `MaxIdempotencyKeysPerParty` (256) bound the table with `#ownerLimit`. New codes
  `validate.invalidTransactionKey` and `runtime.invalidTransactionKey`; `TransactionBegin` adds the `Keyed` flag `0x40`
  (specs/Language.md#transaction-keys, specs/HostRuntime.md#idempotency-keys).
- Routed keys: a keyed block on a routed type sends its key with the change request (`GesChangeRequest.Key`, Swift
  `key`; `IGesChangeRoute.Send(id, key, operations, overwrite)`, Swift `send(_:key:operations:overwrite:)`), and network
  frame 5 carries it with flags bit `2`. The owner answers a repeat of the same party and key with the first result, a
  pending one when it settles; repeats waiting for a pending keyed request count toward `MaxQueuedMessages`.
  `request.key` in `on changeRequest` reads it (specs/HostRuntime.md#change-requests,
  specs/Network.md#change-requests).
- Compensation of change requests: an owner with `GesHostBuilder.WithCompensationWindow` keeps the before-images of
  the requests it applies (bounded by `GesRuntimeLimits.MaxCompensationImages`, 4096) and
  `CompensateChangeRequest` undoes one as a new transaction, exempt from the storage limit: an exact Int64
  `add`/`subtract` is inverted, any other entry gets its before-image back when it has not moved since, else the answer
  is `#conflict`; `#expired`, `#notFound` and `#notCompensable` answer only a compensation. A writer within its window
  compensates a request the owner accepts after the writer reported it `#unreachable`
  (`IGesChangeRoute.Compensate`, `ReceiveCompensationAnswer`; it remembers at most `MaxCompensationImages` such
  requests); the transaction keeps `#unreachable`, the new
  `@Transaction` field `compensated` turns true on the owner's confirmation and a failure reaches
  `IGesRuntimeObserver.CompensationFailed`. Network store frames `7` and `8` carry the compensation and its answer
  (specs/HostRuntime.md#compensation, specs/Network.md#change-requests). Compensating checks the field rules of each
  inverse; an invalid inverse is skipped and the rest still compensates, and a compensation answer after its deadline
  ends the compensation as `#unreachable`. The window of a request a participant applies starts when it decides; while
  it still decides, compensation answers `#notCompensable`, and a repeated compensation keeps that first answer, also
  after the participant rejects the request. Each transaction id of a keyed repeat that shares a compensation counts
  as one image against `MaxCompensationImages`, and a repeat without room answers `#expired`. A late acceptance of a
  keyed request is not compensated while a retry with the same key is pending: an accepted retry keeps the owner's one
  application, a rejected one leaves it to its compensation.
- Deferred sends: `emit on change of @Unit(id) Changed(...)` (and `publish on`, with `creation`, `removal`,
  `success`, `failure` or `result` of a handle, store or transaction) sends the message once the event occurs;
  `every` with `named 'key'` repeats it until `cancel 'key'`, and `as name` binds the affected entry for the message
  arguments. The send yields a Boolean; a firing is queued at the commit and delivered after the current handler.
  Watchers count toward `MaxQueuedMessages`, end with their instance's detach and clear with `Reset`. Invalid targets
  are `validate.invalidWatch`, a misused binding is `validate.boundEntryArgument`
  (specs/Language.md#deferred-sends, specs/HostRuntime.md#deferred-sends). Bytecode adds `EmitOn` (0xEE) and
  `PublishOn` (0xEF); the reserved opcode range now starts at `0xF0` (specs/Bytecode.md#deferred-send-instructions). The editor
  grammars highlight the new form.
- Ownership: each handle type has one source, which is the host's own storage (`GesHostBuilder.WithHandleStorage`),
  a writable native source (`WithHandleSource` with `IGesHandleSource.Commit`) or a read-only resolver
  (`WithHandleResolver`); registering a second source for a type is an argument error. `WithHandleTypes` takes an access
  mark (`GesHandleAccess`), so writing a read-only type is a compile error. A transaction rejects writes to a
  read-only source with `#readOnly`, a throwing `Commit` with `#sourceFailed` and a block that changes entries of
  more than one source, the host's own storage counting as one, with `#severalSources`, so every block commits all or
  nothing (specs/Language.md#ownership,
  specs/HostRuntime.md#sources, specs/PublicApi.md#handle-sources).
- Native sources report changes in batches with `ReportChanges` (`GesHandleChange`, `GesHandleChangeKind`); each
  watcher fires at most once per batch. `IsWatched`, `WatchedHandles` and `IGesHandleResolver.WatchesChanged` tell a
  source which entries scripts watch. A watch works on every store the host owns: internal stores, its own storage of an
  external type, a writable source and an authoritative read-only source. A watch on a type the host does not own yields
  false and registers nothing; a type marked accepts changes or without a state is `validate.invalidWatch`.
- The standard host library `GesHostLibrary` offers `:host.storage()` with `:HostStorage(free:, bytes:, limit:)`; the
  `host` namespace is a compile error without it (specs/Language.md#standard-host-library).
- Network: the owning side of a store needs an authoritative resolver; a cache is an argument error
  (specs/Network.md#stores).

### Changed
- `ges document format` keeps the entry order of the document text in every Map instead of printing it in Map order;
  entries the text does not write, such as schema defaults, follow in Map order (specs/Documents.md#recommended-layout).
- Generated Swift models type integers by their range (specs/Schemas.md#integer-types). **Breaking for generated Swift
  code:** an `integer` field, List element, Map value, message argument, message set parameter, packed field or let is
  an `Int` only where both bounds of its range are literals within Int32, and an `Int64` where a bound is missing, names a
  parameter or lies beyond Int32, so models hold every value of their range on 32-bit platforms such as wasm32 too
  (before, every model integer was an `Int`, which trapped there beyond Int32 and failed to compile for larger lets).
  Wire records, handle ids, C# and TypeScript are unchanged. Regenerate checked-in Swift models and change the code that
  passes such values, for example `Int64(count)`.
- A schema-checked value of a union that satisfies none of its alternatives reports the error of the alternative that
  got furthest into it, among those that took its kind and failed with another error than `document.fieldType` at the
  value itself, at that error's own position and path, instead of `document.fieldType` at the value; a bare name that
  an alternative cannot take counts like `document.fieldType` (specs/Schemas.md#document-checking).
- An external value no longer passes as a Record type the Program knows, a script record, an internal store's record
  or a schema type of its handle types, in `as`, `is` and parameter hints, even when its type has that name: such a cast
  or hint gives `nothing` and `is` is false (specs/Schemas.md#schema-types-in-scripts).
- **Breaking:** names that begin with `Ges` and an uppercase letter are reserved for GES's own schemas (specs/Schemas.md#reserved-names):
  a schema, named type, tag set, network, message, message set or handle type of any other schema with such a name,
  such as `:GesUnit` or `@GesItem`, is the new error `schema.reservedName`; rename it, for example to `:Unit` or
  `:Ges_Unit`. In exchange the generators reject only the runtime type names that generated code actually names without
  qualification (such as `GesValue` or `IGesModel`) instead of every name of that form (`generate.nameCollision`).
- **Breaking:** generated typed server ends pass the previous client whose resume key a hello presented to `connecting`, -1 without
  one: C# `IServerHandler.OnConnecting(int client, ReadOnlySpan<byte> token, int previous)` and Swift
  `ServerEvent.connecting(client:token:previous:)`; handlers written for 0.6.0 add the parameter. A received route whose
  event would be named `Reconnecting`, `Reconnected`, `ClientSuspended` or `ClientResumed` now fails with
  `generate.nameCollision` (specs/Schemas.md#typed-ends).
- Network: every transport now keeps a sent reliable message, store frames included, and a transfer in its send queue
  until the peer acknowledges the packet that carried its last fragment (a cancelled transfer: its cancel frame), not
  only datagram transports; stream and message transports previously dropped it once written. Retained bytes count
  toward `MaxSendQueueBytes`, the 65536 reliable messages and the queued bulk bytes, so `QueuedSendBytes` (Swift
  `queuedSendBytes`, TypeScript `queuedSendBytes`) now reports them until acknowledged and a send right after a large
  one may report `queueFull` for about one round trip plus the acknowledgement delay; a written transfer can no longer
  be cancelled. Packets and their order are unchanged. Each connection also counts the reliable messages and transfers it
  has completely received per direction (64-bit) (specs/Network.md#retention). A cancel frame on a stream or message
  transport is likewise kept until acknowledged, so that a resumed session sends it again.
- Schemas read every number with the number reader of GES source, documents and `parse`: literals (bounds, defaults,
  fallbacks, lets, `step`, `delta within`, literals in `computed by`), `max` and `depth` accept hexadecimal integers with
  an optional sign on literals and `_` between digits, such as `between -0x80 and 0x7f` or `max 0x400`. A hexadecimal
  literal takes no unit or `%` (`0x10m` stays `schema.syntax`), a magnitude above `0x7fff_ffff_ffff_ffff` is
  `schema.syntax`, and a `max` is judged by its value, below 10^12. The canonical form, the hash and generated code stay
  decimal, so `0xffff` and `65535` give the same hash. A literal's exponent may now separate digits with `_` like source
  and is limited by value to four digits (specs/Schemas.md#grammar).
- **Breaking:** the second instruction byte `UnitAndFlags` is now `Modifiers` (C# `GesBytecodeInstruction.Modifiers`,
  Swift `GesBytecodeInstruction.modifiers` and the initializer label `modifiers:`); encoded bytes are unchanged. Its
  meaning is defined per opcode, without global flags: only `LoadInteger`, `LoadFloat`, `StageInteger`, `StageFloat`,
  `CastUnit` and `CheckUnit` carry a unit field, NormalizeResultAsPredicate (`0x20`) belongs to `Call` and
  `CallExternal` only, and every bit an opcode does not define must be zero (specs/Bytecode.md#modifiers). Both
  validators check the byte from one per-opcode table and now reject `InvalidOperand` for a unit or the `0x20` bit on
  any other opcode, which they used to accept; programs from both compilers are unaffected.
- The unit field of `LoadInteger`, `LoadFloat`, `StageInteger`, `StageFloat`, `CastUnit` and `CheckUnit` widens from
  five to six bits (Modifiers bits 0..5, UnitIds 0 to 63), making room for further units; bits 6 and 7 stay undefined
  for these opcodes. The defined UnitIds remain 0 to 30, ids 31 to 63 are reserved and `InvalidOperand`
  (specs/Bytecode.md#modifiers); encoded bytes of valid programs are unchanged.
- The WebSocket listeners of both ports accept an upgrade request head of up to 16384 bytes instead of 8192, so
  browsers with large cookies upgrade; a longer head is still answered 400 (specs/Network.md#api).
- Generated models leave absent optional fields out of `ToGesValue()` and `ToStoredValue()` (Swift `toGesValue()`,
  `toStoredValue()`) at every depth instead of holding them as `nothing`, as the host keeps a state, so a model answer
  needs no further pass: with 18 of 20 optional fields absent it costs 2.5 instead of 8.0 µs in C# and 2.2 instead of
  9.0 µs in Swift. Wire records keep `field: nothing`; reading takes either form (specs/Schemas.md#model-types).
- **Breaking:** generated value members are renamed so they say what they convert: models `ToValue`/`FromValue` →
  `ToGesValue`/`FromGesValue` (Swift `toValue()`/`init(value:)` → `toGesValue()`/`init(gesValue:)`), wire records
  `ToValue`/`ReadValue` → `ToGesValue`/`ReadGesValue` (Swift `toValue()`/`read(value:)` → `toGesValue()`/
  `read(gesValue:)`), and bindings `ToGesValue`/`FromGesValue` → `ToExternalValue`/`FromExternalValue` (Swift
  `gesValue()`/`init?(gesValue:)` → `externalValue()`/`init?(externalValue:)`). A field may no longer be named
  `SchemaName` (Swift `schemaName`) in a model with values (specs/Schemas.md#model-types).
- **Breaking:** message sets move into the message namespace: `messages Name as (...)` declares a set without `:`, a route names it
  as `client sends Name reliable`, and a set may no longer share its name with a message. The former spelling
  `messages :Name` is `schema.syntax` with a hint, and a route or root naming a set with `:` is `schema.unknownName`
  with a hint. A set without parameters keeps its canonical form, hash and bytes (specs/Schemas.md#declarations).
- **Breaking:** a network route that names a single message drops the `:` (`client sends Move reliable`); `:Name` in a route names
  only a schema, so the former `client sends :Move` is now `schema.unknownName`.
- **Breaking for Swift callers:** `receive(_:)`, `GesContext.emit(_:)` and `GesContext.publish(_:)` are now
  `throws(GesWireError)`, so callers add `try`: `Receive` and a native handler's `Emit` and `Publish` (both ports) reject
  a message whose argument holds a handle with a ref with `wire.unresolvedRef` (specs/PublicApi.md#handle-api).
- **Breaking for some non-BMP text:** every sorted text, such as schema layout lists, generated file names and the
  sorted inputs of the CLIs and generators, now orders by ascending Unicode scalar value, a prefix first
  (specs/Semantics/Determinism.md#text-order), in C#, Swift, TypeScript and both CLIs. Several of them sorted by UTF-16
  code unit before; the result differs only where a scalar above U+FFFF meets one in U+E000..U+FFFF at the first
  difference (U+FF01 now orders before U+1F600). Equality is unchanged, and no `.gesb`, GESA, schema hash, generation
  layout of valid names, wire byte or network recording changes.
- A reliable topic reaches a client that connects later: the server end keeps the last published state of every topic,
  and whenever a client's subscription to a reliable topic starts, as it connects or by a later `Subscribe` (Swift
  `subscribe(client:route:)`), it publishes that state to the client at once, after the reliable messages queued to it
  before. A lobby published as `server publishes :Lobby reliable` thus no longer stays unseen until the next change.
  `GesNetworkServerEnd.Unpublish(route)` (Swift `unpublish(route:)`) forgets a reliable topic's kept state, so later
  clients receive nothing until the next publish; clients that hold it keep it and nothing is sent. A server end
  now sends this state where it sent nothing before. A topic is a state, not a sequence of events; send
  events every client must see once as messages. Latest topics are unchanged: a later client receives them with the
  next tick that includes them. A replay that does not fit the client's send queue closes its connection with
  `network.queueFull`. The conformance network input gains `serverEnd` and the `unpublish` step, under the optional
  capability `network-server-end`. specs/Network.md#ends, specs/Network.md#topics.

### Fixed
- The C# TCP and WebSocket listeners go on after a client that resets its connection right after connecting. Such a client
  stopped the listener for good on macOS, or made `Accept` throw, so that no later client could join.
- Generated Swift code of three computed fields compiles, and without warnings: `not not x` gave `!!x`, an `integer` field
  read behind an optional record, as `spare.width` of `spare: :Lane optional`, called `map` on an `Int`, and a sum whose
  projection does not read its variable, as `items[:sum n => 2]`, had an unused variable.
- Generated code compiles when a field or type is named like something that code needs for itself. C# wire code declared a
  member twice for a Text field `same`, `busy`, `holds` or `readFields`, a computed field `busy` and a Text `nameLength` beside a Text
  `name`; C# models failed for a field `call` with `--bindings` and a type `:ArgumentException`, Swift ones for a field `await`,
  a packed field `container` and a type `:Encoder`. Private names derived from a declared one now end it with
  an underscore, so that they never equal an internal name (specs/Schemas.md#private-names). Public generated names, hashes
  and layouts are unchanged.
- Generated Swift code of a computed field that reads a Poly compiles with Swift 6.1 (`ambiguous use of 'readPoly'`).
- The root Swift package and the local SwiftBridge and NetworkSockets packages declare the minimums iOS 13, tvOS 13 and
  watchOS 6 beside macOS 10.15. 0.6.0 declared only macOS, so Xcode 26 (Swift 6.2 and 6.3) built iOS, tvOS and watchOS
  for its toolchain minimums iOS 12, tvOS 12 and watchOS 5, and `GameEventScriptNetworkSockets` failed there because its
  Swift Concurrency (`Task`, `CheckedContinuation`) needs iOS 13, tvOS 13 and watchOS 6. Consumers that build for these
  platforms must declare these or newer minimums.
- Swift on 32-bit platforms, WebAssembly (wasm32) and Apple Watch (arm64_32), behaves as on 64-bit platforms: the compiler keeps the operand
  layouts of different opcodes apart (their cache key lost the opcode above bit 31, which broke optimizing some
  programs), `roll dice NdM` with a huge count or side count fails with `compile.numericLimitExceeded`, the assembler
  truncates 16-bit operands without trapping, network ends reject received counts, lengths and channels above `Int.max`
  as malformed instead of trapping, and the Swift host runner waits for long delays in steps. The whole supported corpus
  now passes under wasm32.
- Both compilers check the operands of the geometric functions (`normalize`, `dot`, `cross`, `distance`, `distance squared`,
  `length squared`, `hypot`, `atan2`, `angle between`) like any other expression. Until now an invalid constructor, an
  unknown function or type and other mistakes in them were reported by later compiler steps with unfitting codes, or, as
  `normalize(:Vector(1, q: 4))` in Swift, not at all.
- `ges schema layout --all-roots` and `ges schema generate --all-roots` (both CLIs) leave out abstract schemas, which
  cannot be a root and failed with `schema.invalidAbstract`.
- A schema root or document header that names a named union, tag set or network, such as `:Schema(:Speed)` or the root
  `Speed`, reports that the name is that kind and no schema instead of `':Speed' is not declared.`, and `:Fire` for a
  message gets the spelling hint a message set gets (`schema.unknownName` either way).
- Two decoders of model values (`--values`, `--bindings`) of one name are `generate.nameCollision` in both ports instead
  of generated code that does not compile or decodes the wrong type: two fields such as `bC` of `:A` and `c` of `:AB`, a
  record `:SXAlternative` beside the union field `x` of `:S`, or the types of named unions and tag sets, such as the List
  alternative of a named union `:Reach` beside a union field `item` of `:ReachList` or a named union
  `:ABItemAlternative` beside the List alternative `b` of a named union `:A`. The rule follows the C# decoders and holds
  for Swift too (specs/Schemas.md#tools).
- A document whose data is deeper than a recursive List's `depth` reports `document.tooDeep` at the List where the
  depth runs out also inside a union, instead of `document.fieldType` at the outermost union element; the message names
  the depth (`deeper than depth 3`).
- Generated documentation of network routes spells each route as its network declares it, including its rate
  (`server publishes :World latest at most every 50ms`); message sets keep their bare name.
- `install-swift-tool.sh` builds the Swift `ges` for macOS 15 like the release archives, without the linker warnings
  about the SDK's Swift runtime libraries. The CLI
  package now requires macOS 13 (was 10.15.4), the target of those libraries, so source builds and tests link without
  warnings too.
- `a default b` evaluates `b` only when `a` has no value, and a chain stops at the first operand with a value, so an
  unchosen fallback no longer draws random numbers, sends, or calls extensions or functions; the guarded choice and its
  `otherwise` were already lazy (specs/Language.md#presence-and-emptiness). A literal fallback, a negated number literal
  such as `-2.5` included, keeps the single `Default` opcode, and a literal left operand is decided at compile time.
- Computed fields short-circuit like scripts: the runtimes and generated C# and Swift code evaluate the right side of
  `and`, `or` and `default` only when the left side does not decide, and a choice only the value it picks
  (specs/Schemas.md#computed-fields). Generated Swift helpers take it as an `@autoclosure`, generated C# holds the left
  side in a `switch`; a literal right side keeps the plain helper call. The unused C# helper `When` is gone.
- A computed field reads the computed fields of another schema whatever the order of declarations and files, in a
  selector such as `steps[:sum s => s.twice]` and on a path such as `main.twice`. Until now the other schema had to come
  first, else the read was `schema.unknownName`. Through a recursive List it also reads the computed fields of the elements
  that do not need it in turn; one that needs itself is `schema.cycle` (specs/Schemas.md#computed-field-order).
- Generated code for an aggregate over a List of the element within a selector, such as `steps[:sum s => s.notes[:count]]`
  or `steps[:sum s => s.notes[:sum]]`, reads that List. The generators looked it up in the record around it: they counted or
  added a List of the same name there, else wrote code that does not compile or crashed. An aggregate over an element that
  is a List itself, such as `rows[:sum row => row[:sum]]`, and over the points of a Poly made from a List of the element
  work in generated code too. The runtimes always gave the right values.
- The Swift compiler reports an assembly resource operand that is not a temporary before checking its reads, with the
  same code and position as C#.
- A record named after a built-in type, such as `record :Tag`, is `validate.duplicateType` instead of crashing
  both compilers.
- The Swift compiler maps a nested `for ... and` clause written after a line break to the same source range as the
  C# compiler, so both write identical source maps.
- The TextMate, Sublime Text and VS Code grammars highlight `between`, `step`, `ascending`/`descending`,
  `:contains any`/`all`, `:map … by`, `:split on whitespace` and `:has three of …` as keywords, and words such as
  `from`, `after` and `integer` as names when they are argument labels or variables.
- VS Code's default themes color GES word operators such as `and`, `is`, `default` and `parse` as keywords (scope
  `keyword.operator.wordlike`); the grammars highlight extension names such as `:math.distance` and function calls.
  The TextMate Classic grammars are generated from the JSON grammars and now match them again.
- Swift writes binary64 values from 1e15 up to below 1e17 in plain digits, as C# does, in product JSON, `as :Text`,
  `hash(#ges)` and hashed change bases; it used an exponent above 2^53. `MessageFormat.md` now states this
  number writing rule, and the content hash and change bases cite it.
- Swift frees the `GesSchema` of a recursive schema, one holding a List with `depth` of itself, once nothing holds it: its
  List element held the schema itself, so it was never freed. A field type's link that would close such a cycle of
  references between the schemas and handle types of a set is now weak; it gives the same object while the set or the
  object holding it lives, and nil only after both were freed.

### Performance
- The Swift VM fetches instructions from owned storage without a redundant bounds check, and both VMs
  keep frequent opcodes in the dispatch loop and the rest out of line. The compute benchmark drops from about 14.4 to
  11.5 ms in Swift (0.5.0: 11.8 ms), from 10.3 to 7.5 ms in C# JIT and from 15.4 to 12.0 ms in C# NativeAOT. Map and
  Record values store one word less (docs/development/HostDataReadPerformance.md).
- The Swift VM retains and releases less. Values hold their payloads as native Swift class references,
  integer-range loops and Map/Record member reads borrow instead of copy, and values without a payload are copied
  field by field. ARC calls per VM instruction fall from 1.49 to 1.04 and the compute benchmark from about 11.5 to
  9.9 ms (docs/development/HostDataReadPerformance.md#7-step-15-reference-counting-and-short-lived-objects).

### Migrating from 0.6.0

- Upgrade the GES libraries together and recompile scripts with the matching Compiler and Runtime. GESB remains V1,
  but Programs that use the new opcodes (transactions, named timers, deferred sends and others) need the 0.7.0 Runtime,
  and the bytecode format is not promised between releases: keep sources and recompile.
- `cancel` and `transaction` are reserved keywords. Rename functions, predicates, bindings and argument labels of these
  names or write them in backticks (`` `cancel` ``); `transaction` stays usable as an argument label.
- The bytecode instruction byte `UnitAndFlags` is now `Modifiers` (C# `GesBytecodeInstruction.Modifiers`, Swift
  `modifiers`); both validators now reject a unit or the `0x20` bit on opcodes that do not define them. Programs from
  either compiler are unaffected.
- `GesQuantityUnit` has new cases for UnitIds 31 to 50, so an exhaustive Swift `switch` over it must handle them (or add
  a `default`). Products and quotients that now derive one of the new units no longer give `nothing`, for example
  `50m / 2kW` (`0.025m/W`) or `2N * 3s` (`N·s`), and an attached `5m/kW` is now one literal even where a binding `kW` is
  visible; write `5m / kW` to divide by the binding.
- Schemas: names that begin with `Ges` and an uppercase letter are reserved (`schema.reservedName`); rename such
  declarations, for example `:GesUnit` to `:Unit`. Message sets are declared without `:` (`messages Name as (...)`),
  may no longer share a name with a message, and routes name messages and message sets without `:`
  (`client sends Move reliable`); `:Name` in a route names only a schema.
- Regenerate all checked-in generated code; it needs the 0.7.0 Runtime. Value members are renamed (models
  `ToValue`/`FromValue` → `ToGesValue`/`FromGesValue`, wire records `ToValue`/`ReadValue` → `ToGesValue`/`ReadGesValue`,
  bindings `ToGesValue`/`FromGesValue` → `ToExternalValue`/`FromExternalValue`, with the matching Swift spellings).
  Generated Swift models type an `integer` as `Int64` where its range may leave Int32, so callers may need `Int64(...)`
  conversions; Swift tag enums gain `ordinal` and hash by it, so delete hand-written `ordinal` or `hash(into:)`
  extensions. Generated typed server handlers take the previous client in `OnConnecting(client, token, previous)` (Swift
  `connecting(client:token:previous:)`). Fields, arguments or types named `SchemaName`, `messageName`, `modelReader`
  (C#), `Hasher` or `UInt16` (Swift), and received routes named `Reconnecting`, `Reconnected`, `ClientSuspended` or
  `ClientResumed`, now fail with `generate.nameCollision`; rename them. Models leave absent optional fields out of
  `ToGesValue()` instead of holding them as `nothing`.
- Swift `receive(_:)`, `GesContext.emit(_:)` and `GesContext.publish(_:)` now throw `GesWireError`; add `try`.
- Network: a sent reliable message or transfer stays in the send queue until the peer acknowledges it on every
  transport, so `QueuedSendBytes` includes unacknowledged bytes, a send right after a large one may report `QueueFull`
  for about one round trip, and a transfer that was written can no longer be cancelled. A server end now sends the last
  state of a reliable topic to every client whose subscription starts later; send events that every client must see
  once as messages, and call `Unpublish` to forget a topic's state.
- Swift consumers that build for iOS, tvOS or watchOS must declare at least iOS 13, tvOS 13 and watchOS 6. Building
  the Swift CLI from source requires macOS 13.
- Sorted text, such as layout lists, generated file names and sorted CLI inputs, now orders by Unicode scalar value;
  only texts where a scalar above U+FFFF meets one in U+E000..U+FFFF order differently.
- `a default b` evaluates `b` only when `a` has no value, so side effects of an unchosen fallback (random draws, sends,
  extension calls) no longer happen.
- Review document checks and tests that expect `document.fieldType` at a union value: such errors now report the
  error of the alternative that got furthest. An external value no longer passes `as`, `is` or a parameter hint of a
  Record type the Program knows. `ges document format` keeps the entry order of the document text.
- Perform a clean rebuild of C# consumers after updating packages.

## [0.6.0] — 2026-11-23

This release adds GES Network: a `network` declaration in `.gess` schemas, a portable session core with topics,
datagrams, bulk transfers, encryption, ends and ticks, socket transports over TCP, WebSocket and UDP, and typed
client and server ends generated for C# and Swift. It also adds ten physical units, tag alternatives in handler
filters and WebAssembly (WASI) and Android builds of every Swift library.

### Breaking
- The Swift packages require Swift 6.1 or newer (`swift-tools-version: 6.1`), the minimum of the SwiftNIO versions the
  Network Sockets package uses; CI builds every library with Swift 6.1.
- A quotient of a mass by a time such as `6kg / 2s` is now `3kg/s` instead of nothing; other products and quotients
  that now derive one of the new units change the same way (specs/Language.md#quantities).
- Swift `GesQuantityUnit` has new cases `pascal`, `kilogramPerCubicMeter`, `joulePerKilogram`,
  `joulePerKilogramKelvin`, `newtonMeter`, `kilogramSquareMeter`, `degreePerSecondSquared`, `kilogramPerSecond`, `ohm`
  and `coulomb`, so an exhaustive `switch` over it must handle them (or add a `default`); C# `GesQuantityUnit` gains
  the same members and existing values keep their numbers.

### Added
- Every library product of the root Swift package builds for WebAssembly (WASI); Swift CI builds it with the pinned
  6.4.0 Wasm SDK (`scripts/build-swift-wasm.py`). There the Swift `GesBridgeHostRunner` is absent, because WASI has
  no Dispatch, and `GameEventScriptNetworkSockets` is empty, because SwiftNIO SSL does not build for WASI. The Card
  Lab builds the repository packages without patching their sources.
- Every library product of the root Swift package, Network Sockets included, builds for Android with the Swift SDK for
  Android and an NDK r27 or newer (0.5.0 lacked the Android C library imports); Swift CI builds aarch64, x86_64 and
  armv7 at API level 23 with the pinned 6.4.0 SDK and NDK r30 (`scripts/build-swift-android.py`).
- GES network (specs/Network.md): a `network` declaration in `.gess` sources names the routes between a client and a
  server with their delivery class (`reliable`, `latest`, `bulk`) and an optional `at most every` rate; Runtime binds
  it and computes its hash (`GesSchemaSet.Network`, Swift `network(_:)`).
- The Network package (C# `GameEventScript.Network`, netstandard2.1; Swift `GameEventScriptNetwork`) holds a
  synchronous session state machine with a handshake over version and network hash, sequence numbers, acknowledgements,
  keepalive, timeout, a send budget, bounded options, at most 65536 untaken events and 65536 waiting reliable
  messages, and `network.*` codes, plus a seeded simulator.
- The Network Sockets package (C# `GameEventScript.Network.Sockets` on .NET 8; Swift `GameEventScriptNetworkSockets`
  over SwiftNIO) carries a session over TCP or WebSocket, including `wss` clients. Its listeners hold at most 64
  waiting clients, at most 8 per IP address. A session hands its socket about 256 KiB of unwritten packets, so a peer
  that reads slowly fills the send queue and `Send` reports `QueueFull`; the close packet still leaves.
- A stream or message connection takes no packet while its frame bucket holds less than one frame, and no packet may
  carry more frames than its frame limit (`network.rateExceeded`). `CanReceive` (Swift `canReceive`) reports this; the
  socket sessions, pairs and the simulator hold the bytes back until the bucket refills instead of closing a peer whose
  backlog arrives at once.
- `ges schema generate --root <Network>` writes the wire types of a network's routes and one type with the network
  hash, a route index per route, the rate of each `at most every` route and a typed function per route that encodes
  its root into a buffer and sends or publishes it (`ServerPublishWorld`, Swift `serverPublishWorld`;
  specs/Schemas.md#network-constants).
- `ges schema generate --schemas <Name>` writes one public schema set type (C# `static class`, Swift `enum`) with the
  embedded sources parsed once, the parameter values, a hash, `Bind`, `BindNetwork` and `ReadDocument` and, per
  network, the bound network as `Bound` (Swift `bound`); `--use-schemas <Qualified.Name>` lets another generation
  share it, and `--import <Module>` adds Swift import lines (specs/Schemas.md#schema-sets). A C# set may not take the
  name of one of its members, such as `Set` or `Hash` (`generate.nameCollision`).
- Public monotonic clocks in Runtime: `GesSystemClock` and the virtual test clock `GesVirtualClock` behind the existing
  `IGesClock` (Swift `GesClock`), for hosts and network ends.
- Network byte limits are optional (`long?`, Swift `Int64?`): an unset `MaxPendingReceiveBytes`, `MaxSendQueueBytes`,
  `MaxBaselineBytes` or `MaxTransferBytes` grows from its default to the largest message the bound network needs there,
  a topic state with its mode byte, up to its maximum; an explicit value stays as set (specs/Network.md#limits).
- Editor grammars highlight the `network` declaration's keywords in `.gess` sources.
- Network topics: `Publish` sends a `publishes` route's state as a full record or as a delta against the last
  acknowledged state held in a ring of up to 32 states per subscriber, bounded by `MaxBaselineBytes` (default 65536,
  agreed in the handshake); the server decides subscriptions with `Subscribe`/`Unsubscribe`, and publishing an
  unsubscribed topic reports `NotSubscribed`.
- Network datagrams: the `datagram` transport carries a session over UDP with datagrams of at most 1200 bytes by
  default, selective resends after loss detection by packet threshold, time threshold and probe timeout, fragmentation,
  receive windows that restore the order, confirmation frames for the delta bases of `latest` topics and a `hello`
  padded to 1200 bytes. A stateless address validation gate (`GesNetworkCookies`) answers unknown addresses with an
  HMAC-SHA256 cookie in a `retry`. `ListenUdp`/`ConnectUdpAsync` (Swift `listenUdp`/`connectUdp`) open UDP sockets over
  IPv4 and IPv6, and `GesNetworkSimulator` can lose, duplicate and reorder packets with a seed.
- Network transfers: a message on a `bulk` route carries a header with its compression, size and SHA-256 hash and is
  compressed with a portable Deflate encoder, byte-identical in both ports, when both sides allow it
  (`DeflateTransfers`) and the result is shorter. Both sides agree a transfer limit (`MaxTransferBytes`, default
  64 MiB) that the receiver checks before it allocates. `LastTransferId` reports a sent transfer's id and `Cancel`
  (Swift `cancel(route:transferId:code:)`) cancels it with an optional code without closing the session; the events
  `transferProgress` and `transferCancelled` and the codes `network.transferTooLarge`, `network.transferCorrupt` and
  `network.transferCancelled` report progress and failures.
- Network encryption: a server with a key (`GesNetworkKey`) encrypts its sessions with X25519, ChaCha20-Poly1305 and
  HKDF-SHA256, implemented in constant time in both ports, with a key change every 2^24 packets. Each side states its
  security: a client pins the server's public key (`GesNetworkClientSecurity.Pinned`) and reaches
  `GesNetworkSecurity.Verified`, takes the key from a `retry` in development mode (`Development`) and reaches
  `Encrypted`, or stays unencrypted (`None`, Swift `.unencrypted`); a server has a key
  (`GesNetworkServerSecurity.Key`) or none. `Security` reports the level reached, and the codes `network.insecure`
  and `network.authenticationFailed` report failures. A changed
  sealed datagram is dropped; on a stream or message transport it closes the session. `InsecureTestKeySeed` makes
  handshakes reproducible for tests. The default options set no security, so a
  connection or listener without the security of its side is a usage error.
- Network option presets: `GesNetworkOptions.InProcess()` (message transport, 65535-byte packets, no acknowledgement
  delay, timeout or keepalive, unencrypted) and `Message`, `Stream` and `Datagram` with a client or server security
  (Swift `inProcess()`, `message(client:)`, `stream(server:)` and so on). A timeout or keepalive of 0 means none.
- Ten physical units (UnitIds 21 to 30): `Pa` (with `kPa`, `hPa`, `MPa`), `kg/m³`, `J/kg` (`kJ/kg`, `MJ/kg`),
  `J/(kg·K)` (`kJ/(kg·K)`), `N·m` (also `N*m`, `Nm`; `kN·m`), `kg·m²`, `°/s²`, `kg/s`, `Ω` (also `ohm`; `mΩ`, `kΩ`,
  `MΩ`) and `C` (with `Ah` and `mAh`), with their `:Quantity(...)` types and derivations such as `N / m² → Pa`,
  `kg / m³`, `J / kg`, `A × s → C` and `V / A → Ω`. Newton times meter stays `J`; `N·m` arises only from a literal or a
  cast. Literals such as `5N*m` and `4J/(kg*K)` are read as one unit literal; in `.gess` computed expressions a shorter
  literal is read where the longer one would not complete a unit, as in `5m*x` (specs/Language.md#quantities).
- Network ends (specs/Network.md#ends): `GesNetworkClientEnd` and `GesNetworkServerEnd` drive their connections over a
  plug-in transport (`IGesNetworkConnector`, `IGesNetworkAcceptor`, `IGesNetworkLink`; Swift protocols) and an
  injectable clock, accept sends before the handshake within the connection's limits (a kept transfer beyond the
  peer's transfer limit is cancelled with `network.transferTooLarge`), report `MessageTooLarge` for a server broadcast
  beyond some client's limit, accept clients unless the
  handler refuses them, skip a connection's remaining events of a poll after the handler closes it and report
  everything as end events through `Poll`. `GesNetworkPair.Synchronous` and `Realtime` connect two ends in one process
  and replace the loopback; `GesNetworkSocketConnector` opens TCP, WebSocket and UDP ends, and `Wait`/`WaitAsync`
  (Swift `wait()`) sleep until the next socket packet or deadline. The send budget counts an encrypted packet's type
  byte and tag, and a synchronous pair acknowledges at once whatever acknowledgement delay its options set. Socket ends
  close in order: they write their last packets, end the stream or send the WebSocket close frame, and read until the
  peer's end for at most 10 s; a client's WebSocket upgrade also ends after 10 s.
- Network ticks (specs/Network.md#ticks): `BeginTick`, `Include` and `EndTick` publish several `latest` topics as one
  numbered tick, which the receiver reports with a `tick` event after the messages of its changed members. A newer tick
  replaces a waiting one, whose states become latest states; the generated C# tick closes once, however often it is
  disposed.
- Typed ends (specs/Schemas.md#typed-ends): `ges schema generate --root <Network>` adds `Game.Client` and `Game.Server`
  with typed `Send`/`Publish`, server ticks, a handler interface (Swift an event enum) with one method per received
  route; an undecodable payload closes the connection, whose later events the handler no longer sees. A root, tag set or
  network named like a type nested in the network (`Client`, `Topic`, ...), members of the network type that coincide in
  a language's spelling and, in C#, a member named like the network fail with `generate.nameCollision`; internal fields
  stay apart from received roots of any name. Message sets gain a `Case` type with `ToCase()` and `Assign`
  (Swift `enum Case`, `asCase`, `assign(_:)`).
- Tag alternatives in handler filters (specs/Language.md#messages-and-dispatch): `matching #lidar | #ultrasonic, #front`
  requires at least one tag of each `|` group besides every plain tag; `|` binds tighter than `,`, repeated clauses add
  groups, and `undeliverable` filters work the same way. `|` inside `without` fails with `validate.invalidTagFilter`.
  Handlers without `|` compile unchanged; `.gesb` stores the groups behind binding flag `0x01` in the former reserved
  field (`RequiredTagAlternatives`, Swift `requiredTagAlternatives`; GESA `tagAlternatives=[...]`).
- Guide: [GES Network](docs/guide/Network.md) walks from a `network` declaration to typed ends, including client and
  server on two machines over TCP; the website shows its C# and Swift examples as language tabs.

### Changed
- `ges schema generate -d <dir>` treats Godot's `.uid` files like Unity's `.meta` files: a run neither warns about
  them nor removes them, even when the manifest names them, and `--check` no longer fails on them in a Godot project.

### Migrating from 0.5.0

- Upgrade the GES libraries together and recompile scripts with the matching
  Compiler and Runtime. GESB remains V1; a Program with tag alternatives needs the
  0.6.0 Runtime, and the tested 0.5.0 upgrade covers selected consumers and frozen
  fixtures, not arbitrary old Programs.
- Build Swift consumers with Swift 6.1 or newer and handle the new
  `GesQuantityUnit` cases in exhaustive `switch` statements.
- Review scripts that relied on a product or quotient yielding nothing where it now
  derives one of the new units, such as `kg / s`.
- Perform a clean rebuild of C# consumers after updating packages.

## [0.5.0] — 2026-11-16

This release adds GES schemas (`.gess`) with exact bit-level encoding, deltas and
generated C# and Swift code, GES documents (`.gesd`), the Bytes type, the shared
Syntax module and the Generator package, and gives the C# and Swift ports the same
public names and byte-identical compiler output.

### Breaking
- Line breaks inside any parentheses or square brackets separate nothing, so parameter lists, selectors such as
  `[:take highest⏎1]` and parenthesized expressions may span lines in both ports; inside braces they separate
  statements as before.
- The Swift parser rejects what the C# reference rejects: an operator tighter than the type operation after `as`, `is`
  or `has value` (`a as :Number + 1`), a second superscript or `^` after a power (`a²²`, `a² ^ b`), `:Numeric` as a
  type, `5%abc` and `90°x`, `roll` without `dice`, and a dice count on the next line. Calls and lists count the
  nesting of their arguments and items, so deeply nested chains report `parse.sourceNestingExceeded` instead of
  exhausting the stack.
- Program segment and section types (`GesStringConstantSegment`, `GesCodeSegment`, `GesSourceMapSegment` and the
  others) have no public constructors and their `SliceEntry` values no public setters; Programs come only from the
  Compiler and the Reader. Swift keeps those initializers behind `@_spi(Compiler)`.
- Program validation rejects binding argument names with a `_number` suffix and a second Record binding of the same name
  or a Record binding without an ID (`InvalidProgram`). A message-name handler records the label `message` whatever its
  source binding is called.
- The new runtime limit `MaxValueDepth` (default 64) stops a handler that nests Lists, Maps, Records or Messages more
  than 64 levels deep, which could otherwise overflow the native stack when the value was converted, compared or
  released. Raise it in `GesRuntimeLimits` where deeper values are needed.
- `:contains any` and `:contains all` with a Range of candidates, `has any`/`has all` over a binary64 Range and
  `starts with`/`ends with` between two Ranges charge `MaxLoopIterations` for every Range item they visit, and
  shuffling a Range longer than `MaxRangeItems` reports that limit and gives an empty List, as `as :List` does.
- An external type's constructor parameter or field declared as a plain Number (`Float` without a unit) keeps a
  Quantity's unit instead of dropping it, as an unconstrained Point or Vector already did: `5m` stays `5m` as binary64.
  Declare a unit to convert, or convert the value in the host.
- Swift `[UInt8]` converts to and from GES Bytes instead of a List of numbers.
- Text such as `"0x10"` is now a hexadecimal number for `parse`, `as :Number`, `as :Percentage`,
  documents and Message JSON instead of Text or `nothing`.
- C# `GesValue.AsMap()` returns only stored Map and Record data, as in Swift; an external
  value gives `null`. `MaterializedMap()` reads its fields.
- `:Vector(value)` and `:Point(value)` with one positional argument are now the cast,
  so `:Vector([1, 2])` is 1, 2, 0 instead of `nothing` and `:Vector(:Dice[6, 3])` is
  6, 3, 0 instead of 9, 0, 0.
- `:Message` rejects the labels `value` and `tags` in source; use `with`.
- The literal `nothing` and a constant with that value are no tags: this is the new
  `validate.invalidTag`, and a tag value that is `nothing` at runtime makes the tag
  clause invalid instead of adding `#nothing`.
- A send with an invalid tag clause sends nothing and continues; a result-bearing send
  is false. A statement send used to end the handler, in C# always and in Swift for a
  Message value.
- Message names start uppercase: `initialization` and `undeliverable` are entry points
  only the host uses. `parse` and documents no longer recognize
  `:Message(initialization())` and `:Handler(undeliverable())`, and in source a lowercase
  name is a variable or a call of a function or predicate. `GameEventScriptMessage.Create`
  and `FromJson` reject those names, `CreateMessage` returns nothing for them, and
  loading a Program with such an outbound binding or message shape fails.
- A labeled `:Range` needs `from` and `to`, so `:Range(from: 1)` is an error.
- `value as :Record` is `validate.invalidTypeConstructor` instead of a compiler failure
  with `decode.invalidOperand`.
- Handlers print a space after each comma: `:Handler(Done(value, _))`.
- Labeled Vector and Point components must be a run without gaps:
  `:Vector(x: 1, z: 2)` is `validate.invalidTypeConstructor` in source, stays Text
  for `parse` and is `document.invalidLiteral` in documents. The literals `true`
  and `false` are no components either, though a Boolean variable counts as 0 or 1.
  `ConstructData` no longer accepts `vector` and `point`. `CreateVector` and
  `CreatePoint` use `ImmediateX` 3 for labeled `x`, which never lifts; values above
  3 fail validation. Recompile `.gesb` files to get the `:Vector(x: v, y: 3)` fix.
- A bare name without a visible binding of its own source is now the
  validation diagnostic `validate.unresolvedVariable` at the name, reported for
  every such name, instead of the first `compile.unresolvedSymbol` of lowering.
  The Syntax module reports it too, so editors see it while typing.
  `$constants`, calls, extension calls and inline-assembly operands are not
  affected; an unknown `$constant` remains `compile.unresolvedSymbol`.
- Validation reports the rules of each source on its own first, source by source
  and in source order of their positions: spelling of names and labels,
  repeated parameters, arguments, fields and bindings, shadowing, system
  endpoint forms and removed type names. The program-wide rules follow. A
  program with errors of both kinds therefore lists its diagnostics in a new
  order; their codes and positions are unchanged.

- The optional highlighter packages are renamed to the Syntax module, which
  will hold the shared lexer, parser and syntax tree: NuGet
  `GameEventScript.SyntaxHighlighter` becomes `GameEventScript.Syntax` (namespace
  `GameEventScript.Syntax`), and the SwiftPM product and module
  `GameEventScriptSyntaxHighlighter` become `GameEventScriptSyntax`. Type names
  such as `GesSyntaxHighlighter` are unchanged. Migrate by replacing the package
  reference and the `using`/`import`.
- Highlighting is derived from the lossless syntax tree instead of the bundled
  TextMate grammars, in both ports. Spans carry a category and the diagnostics
  overlapping them, and `GesHighlightResult.Diagnostics`/`diagnostics` lists the
  document's syntax errors or, without those, its violated single-source rules
  as new `GesHighlightDiagnostic` values with UTF-16 ranges. The line API
  (`HighlightLine`/`highlightLine`), `GesHighlightState`, `NextState`/`nextState`,
  `CreateState`/`makeState` and the TextMate `Scopes`/`scopes` are removed;
  highlight the whole document after an edit and theme by `Kind`/`kind`. Swift
  `GesHighlightingError` loses `expectedSingleLine` and `incompatibleState`. Some
  categories become more precise: function and predicate names are Function,
  contextual keywords such as `between`, `from` or `ascending` are Keyword,
  brackets and braces are Symbol, extension names are Builtin, and GESA label
  definitions are Label. Input with statements outside a handler, as console
  input has, keeps its statement categories. The Swift module no longer imports
  Foundation, and `scripts/sync-highlighter-grammars.py` is removed; the TextMate
  grammars remain for the editor bundles.
- Runtime now depends on the Syntax module, which owns the quantity unit table
  and the text and name rules. `GesQuantityUnit` and `GesQuantityUnits` move to
  the Syntax assembly in C# with the unchanged namespace `GameEventScript.Api`;
  Swift Runtime re-exports `GesQuantityUnit`, so source code is unchanged. The
  NuGet Runtime, Compiler and CSharpBridge packages declare the Syntax
  dependency, and the `runtime`, `compiler` and `unity` DLL sets now include
  `GameEventScript.Syntax.dll`, which manual DLL installations must copy too.
- `parse` materializes at most `MaxRangeItems` Range items into Lists per
  invocation in total, so many `:List(:Range(...))` forms in one Text cannot
  multiply the per-Range limit. Exceeding the total stops the handler with the
  `MaxRangeItems` runtime limit. This includes a single Range longer than the
  limit, such as `parse ":List(:Range(1, 10001))"` with the default limit, which
  previously produced an empty List and let the handler continue. Migrate by
  raising `MaxRangeItems` or keeping such Ranges lazy, for example
  `:Range(1, 10001)` without `:List(...)`.
- `strict` directly after `parse` is now the strict mode word. To parse a
  binding named `strict`, write `parse (strict)`; `parse strict` alone is a
  syntax error.
- A number directly followed by a unit spelling is now one quantity literal, so
  `10m/s`, `6m/s²` or `120°/s` are a speed, an acceleration and an angular speed
  rather than divisions by a binding `s`, `2/s` is the rate `2Hz`, and `2m²` or
  `2m^2` is an area rather than the square of `2m`. Write `10m / s` or `2 / s`
  with whitespace to divide and `(2m)²` to square. Text such as `'250ms'` now
  parses as `0.25s` instead of failing.
- `floor`, `ceil`, `truncate` and the three `round` forms keep the unit of a
  quantity, at runtime and in constant folding: `floor 2.5m` is now `2m` instead
  of the unitless `2`, and `round half even 2.5m/s` is `2m/s`. Percentages still
  round to unitless numbers. A rounded time such as `floor 1.5s` is therefore a
  valid send delay. Remove the unit explicitly with `as :Quantity(none)` where a
  plain number is needed.
- Swift `GesQuantityUnit` has new cases for the added physical units, so an
  exhaustive `switch` over it must handle `kilogram`, `newton`, `joule`, `watt`,
  `volt`, `ampere`, `hertz`, `squareMeter`, `cubicMeter`, `wattPerSquareMeter`,
  `kelvin`, `degreePerSecond`, `decibel`, `wattPerKelvin` and `joulePerKelvin`
  (or add a `default`).
  C# `GesQuantityUnit` gains the same members; existing values keep their numbers.
- Runtime observer callbacks report the host-local send ID of the message they
  describe: C# `MessageEmitted(message, id, accepted)`,
  `MessagePublished(message, id, result)`, `DispatchStarted(message, id,
  dispatchSignatureId)` and `DispatchCompleted(message, id, dispatchSignatureId)`;
  Swift `messageEmitted(_:id:accepted:)`, `messagePublished(_:id:result:)`,
  `dispatchStarted(_:id:signatureID:)` and `dispatchCompleted(_:id:signatureID:)`.
  Every queued emit or received message, processed publish, delayed send and
  initialization gets the next ID of its host, so a trace can match each dispatch
  to its emit, publish or delayed send; 0 marks an emit that was not queued or a
  publish the host did not accept. Messages themselves carry no ID.
  Migrate by adding the `id` parameter: every callback now has an empty default
  implementation in both ports, so an observer that keeps an old signature still
  compiles but no longer receives that callback.
- Public API types are renamed so that only the three edge types keep the
  `GameEventScript` prefix: `GameEventScriptHost`, `GameEventScriptProgram` and
  `GameEventScriptMessage`. All other public types use `Ges`, identically in C#
  and Swift, for example `GesContext`, `GesHostBuilder`, `GesMessageArgument`,
  `GesRuntimeLimits`, `IGesPublishSink` (Swift: `GesPublishSink`) and
  `GesSyntaxHighlighter`. Deviating names: `GameEventScriptBuilder` becomes
  `GesProgramBuilder`, `GameEventScriptInstance` becomes `GesProgramInstance`,
  the C# `GameEventScriptBytecodeInstructionUnit` and Swift `GesUnit` become
  `GesQuantityUnit`, the concrete `GameEventScriptExternalTypeCatalog` becomes
  `GesDeclaredExternalTypeCatalog` (the C# interface is `IGesExternalTypeCatalog`,
  the Swift protocol `GesExternalTypeCatalog`), Swift `GameEventScriptExtensionFault`
  becomes `GesExtensionFaultError` and Swift `GameEventScriptAPIError` becomes
  `GesApiError`. Behavior is unchanged; migrate by renaming references.
- Builders are created directly or through their target type, following each
  language's idiom. C#: `new GesProgramBuilder()` (the static `Create()` is
  removed) or, with C# 14, `GameEventScriptProgram.CreateBuilder()`; hosts via
  `new GesHostBuilder()` or `GameEventScriptHost.CreateBuilder()`. Swift:
  `GesProgramBuilder()` or `GameEventScriptProgram.makeBuilder()` (`create()` is
  removed); hosts via `GesHostBuilder()` or `GameEventScriptHost.makeBuilder()`
  (formerly `createBuilder()`). The Swift `GameEventScriptHost` initializer is no
  longer public; configure hosts through the builder. Swift factory methods use
  `make`: `GesMessageSignature.makeMessage(_:)` and `makeSignatureId(name:parameterNames:)`.
- Reading, encoding, validating and dumping Programs are members of
  `GameEventScriptProgram`; the separate reader, writer, validator and dumper
  types are no longer public. C#: `GameEventScriptProgram.Read(bytes, options)`,
  `program.Encode()` (formerly `ToArray`), `program.GetEncodedSize()`,
  `program.Write(destination)`, `program.Validate()` and `program.Dump(...)`.
  Swift: `GameEventScriptProgram.read(_:options:)`, `program.encode()` (formerly
  `bytes`), `program.encodedSize()`, `program.write(into:)`, `program.validate()`
  and `program.dump(includeInstructionAddresses:)`.
- The Swift Program exposes the same segments as C#: `metadata`,
  `stringConstants`, `uint16IndexLists`, `bindings`, `code`, `debugSymbols`,
  `sourceMap`, `sourceArchive` and `buildMetadata` are segment types
  (`GesStringConstantSegment`, `GesBindingSegment`, `GesCodeSegment`, …) that are
  also random-access collections over their entries. The binding entry type is
  `GesBindingSegment.Entry` in both languages (formerly C#
  `GameEventScriptBinaryBindEntry`, Swift `GameEventScriptBinding`); Swift
  `GameEventScriptSourceMap` and `GameEventScriptBuildMetadata` become
  `GesSourceMapSegment` and `GesBuildMetadataSegment`. Swift
  `GesDebugInfoOptions` moves from the Compiler to the Runtime module, as in C#.
- Message and value JSON are members of the encoded types; `GameEventScriptMessageJson`
  is removed. C#: `message.ToJson()`, `GameEventScriptMessage.FromJson(json)`,
  `value.ToJson()` and `GesValue.FromJson(json)`. Swift: `message.json()`,
  `GameEventScriptMessage(json:)`, `value.json()` and `GesValue(json:)`.
- `GesSymbolKind` is renamed to `GesDiagnosticSymbolKind` in both languages to
  separate it from `GesDebugSymbolKind`.
- Swift gains `GesDiagnosticCodes` with the same stable codes as C#, and
  `GesOpaqueSection.flags` is a `GesSectionFlags` option set instead of a raw
  `UInt16`, as in C#. The C# `GesInstructionFlag` enum is no longer public; both
  languages expose the raw `UnitAndFlags`/`unitAndFlags` byte.
- Bridge types use the `GesBridge` prefix and identical names for shared roles:
  `GesBridgeHostRunner`, `GesBridgeExtensionRegistry`,
  `GesBridgeExternalTypeRegistry`, `GesBridgeMessageHandler`,
  `GesBridgePublishSink` and `GesBridgeValueConversion` (formerly
  `GameEventScriptCSharp…`/`GameEventScriptSwift…`). C# registries are created with
  `GesBridgeExtensionRegistry.Create(types)`/`CreateBuilder()` and
  `GesBridgeExternalTypeRegistry.Create(types)`; the static `GameEventScriptCSharpExtensions`
  and `GameEventScriptCSharpExternalTypes` entry classes are removed. C# gains the
  public `GesBridgeMessageHandler` and `GesBridgePublishSink` delegate adapters.
  Swift descriptors become `GesBridgeFieldBinding<Root>`,
  `GesBridgeConstructorBinding<Root>`, `GesBridgeTypeBinding<Root>` and
  `GesBridgeAnyTypeBinding`; `GesBridgeValueConvertible`,
  `GesBridgeConversionError` and `GesBridgeHostRunnerRegistration` replace their
  `GameEventScriptSwift…` predecessors. Attributes and macros keep their names.
- Swift bridge members no longer name the language: `setSwiftValue(_:)`,
  `swiftValue(at:as:)`, `withSwiftArguments(_:)` and the `swiftArguments:` labels of
  message, emit and publish conveniences become `setNativeValue(_:)`,
  `nativeValue(at:as:)`, `withNativeArguments(_:)` and `nativeArguments:`.
- Swift no longer exposes runtime helper types that C# keeps internal:
  `GesNumber`, `GesText` and `GesSpatialValue` (use `GesValue.x`/`y`/`z`) are
  internal, and `GesSeriesValue` with `GesValue.series(_:)`/`seriesValue` is
  available only to the Compiler.
- Swift reports the public value kind as `GesValue.valueKind: GesBytecodeTypeKind`,
  the same single type C# uses for `ValueKind`; `GesValueKind` and `kind` are no
  longer public. Integer and binary64 ranges are both `.range` (use
  `integerRangeValue`/`floatRangeValue`), and records and external values are
  `.custom`. `GesMessageArguments.kindAt(_:)` returns `GesBytecodeTypeKind`.
- Swift maps follow the C# model of sorted keys with parallel values:
  `GesValue.map(keys:values:)` and `GesValue.record(typeName:keys:values:)` create
  them, and `GesValueMap.key(at:)`/`value(at:)` read them next to `length`,
  `get(_:)` and `containsKey(_:)`. `GesMapEntry`, `GesValueMap.entries` and
  `GesValue.mapEntries` are no longer public.
- C# `GesValueMap.StorageLength` is removed; it always equaled `Length`. Use
  `Length` instead.
- Attributed C# extension parameters check units: a `[GesParam]` with a unit requires exactly
  that unit, and one without a unit a unitless argument; another unit gives `nothing`.

- The C# `GesBridgeHostRunner` returns a runner-owned `GesBridgeHostRunnerRegistration` from `Load` and `Subscribe`, as
  the Swift runner does; its `IsAttached`, `StartResult` and `Detach()` take the runner's lock. `GetStartResult`,
  `Detach(instance)` and `Unsubscribe(subscription)` are removed, since the host's own handles bypassed the lock.
- C# attributed extensions convert arguments strictly, as Swift does: a fraction, a Boolean or a Percentage no longer
  converts to an integer or number parameter, and a number no longer to a `bool`; such a call gives `nothing`.
- C# `GesBridgeExternalTypeRegistry.Create` rejects fields and constructor parameters of CLR types without a conversion,
  such as `decimal` or enums, and external classes it does not register. A constructor argument that does not convert
  exactly, such as `2.7` for an `int`, is now `runtime.externalConstructorFailed` instead of a truncated value.

- The end of console input (EOF) delivers scheduled delayed messages before the CLI exits, as a batch `run` does, so
  piped console scripts lose no timer or delayed `ErrorCode`; `:quit` still discards them.

- Host configuration names now say what they configure, before 1.0 freezes them: `MaxProcessedEventsPerRun` is
  `MaxProcessedMessagesPerRun`, `MaxQueuedMessagesPerRun` is `MaxQueuedMessages` (it bounds the host's persistent queue,
  not one run), and `WithRegistry` / `withRegistry` is `WithExtensionRegistry` / `withExtensionRegistry`. Observer
  callbacks and diagnostics report the new limit names.
- C# removes `GesValue.AsNumeric`, which duplicated `AsNumber()`, and `GesValue.GesNumber`, an alias of `GesFloat`.
- Swift `GesContext.extensionRegistry` is no longer optional: a host without extensions has an empty registry, as in C#.
- C# `GesPoint` and `GesVector` compare components with binary64 equality, as Swift does, so a NaN component makes two
  values unequal.

### Added

- Schema computed fields take the script language's functions and powers: `sqrt`/`√`, `cbrt`/`∛`, `sin`, `cos`, `tan`,
  `asin`, `acos`, `atan`, `atan2`, `hypot`, `exp`, `ln`, `^`, `²`, `³`, `floor`, `ceil`, `truncate`, `round half …`, `rad`
  and `deg`, with the language's units (the root of m² is m). A square root is correctly rounded and bit-identical
  everywhere; the other functions may differ in their last bits between platforms, as in scripts. A field named like a
  GES keyword is read in backticks, such as `` `length` / 2 ``.
- Names in backticks: any GES keyword written in backticks is a plain name wherever a name stands (bindings, parameters,
  labels, record fields, member access, map keys), so a field named `length` or `if` can be declared and read, and a
  backticked `e` reads a field while plain `e` stays Euler's number. Argument-label words such as `length`, `e` or `abs` also
  name record fields and members without backticks.
- Extension functions declared with Swift `@GesFunction` or C# `[GesFunction]` may take one `GesRandomGenerator`
  parameter in any position, which receives the call's seeded generator; it is no script argument and does not count
  toward labels, arity or C#'s four-parameter limit.
- Packed schemas: `packed schema :Name` or `packed(8|16|32|64) schema :Name` declares a record of fixed-width fields
  (integers and stepped numbers with fixed ranges, Booleans, closed Tags, Flags, other packed schemas) of at most 64
  bits, `schema.packedField` and `schema.packedTooWide` otherwise. Its wire encoding is unchanged and equals the word in
  little-endian order; its delta changes the word as a whole. Generated code holds it as one word: a Swift struct over
  `rawValue` that is `Hashable`, `Sendable` and `Codable`, or a C# struct over `RawValue`, with checked field properties,
  checked and unchecked creation from a raw word, and Lists of them as arrays of words that read and write a word at a
  time. `GesSchema.PackedWidth`/`PackedBits` and `GesBitReader.RemainingBits` (Swift `packedWidth`, `packedBits`,
  `remainingBits`) are new.
- `ges schema generate --models <namespace>` (`GesSchemaGenerateOptions.Models`): wire code shares the packed types of
  model code in that namespace and converts every wire record with a model directly to and from it, without GES values:
  C# `ToModel()`/`CopyFrom(model)`, Swift `toModel()`/`read(model:)`/`init(wire:)`, guarded by the schema hash.
- Swift wire code generated with `--namespace` and `--models` converts to and from models at file scope, also in split
  files, and names wire and model types so that neither hides the other. A packed wire root shared with the models gets
  its wire members as static members of an enum `<Name>Wire` in the wire namespace, as C# does with its class, so that
  several wire generations of a module can share the model, with `copy` and `quantize` as in C#. A Swift file declares its
  namespace enums and then extends the whole namespace, as split files do, so that names of enclosing namespaces cannot
  hide the other side's. `--models` naming the wire namespace itself, a namespace that continues the other side's with the
  name of a type there (a `<Name>Wire` or a type of any model group included), a `<Name>Wire` that another type already
  names, a namespace starting with a Swift type name that generated code uses and, in Swift, a wire type or nested type
  that would hide a namespace the code names are `generate.nameCollision`; Swift namespaces of wire code with models and of
  its models start with an uppercase letter (`generate.invalidNamespace`).
- Swift wire code with `--models` extends the namespace components it shares with the models' namespace instead of
  declaring them again, and `ges schema generate --extend-namespace <A>` (`GesSchemaGenerateOptions.ExtendNamespace`)
  makes any Swift generation extend the leading part `A` of its namespace that another generation declares, so
  generations such as `Game.World` and `Game.Panels`, or two in `Game`, can share one module.
- Both CLIs have `bench`, an in-process benchmark of a compiled program: it loads the program once, warms it up and
  times every further run of the entry message, then reports min, median, mean, p95, max and standard deviation, a
  checksum of the console output, and on .NET the allocations and collections per run and the tiering settings, as
  text or JSON. `scripts/bench-compare.py` compares the Swift CLI, the .NET JIT with and without tiered compilation,
  ReadyToRun and NativeAOT on the same binary.
- `:Bytes`, an immutable byte sequence: literals `:Bytes[0xa0, 183]` and `:Bytes("a0b7")`, `as :Bytes`
  from integer Lists and hexadecimal Text, `as :Text`/`parse`/documents, count, `in`, indexing,
  iteration, equality and order, `:take`/`:drop` `first`/`last` slices, `+` concatenation and UTF-8
  conversion with `:Bytes(utf8: text)` and `:Text(utf8: bytes)`. Message JSON writes Bytes as Base64, schemas add `:Bytes max n` with
  generated `WriteBytes`/`ReadBytes` code, and the Bridges map C# `byte[]` and Swift `[UInt8]`.
- `ges schema generate --model <group> --values` gives every model type `toValue()` and `init(value:)` (C# `ToValue()` and
  `FromValue(value)`) with the plain Record that wire `--values` reads and writes, so models and wire records convert
  through one value instead of hand-written copies. A nested field that does not convert reports its path, such as
  `entries[].level`, as the wire value path does.
- Schema union alternatives take labels, as in `:Text max 64 | bind: :Loadout_UnitBind`: generated code names the
  alternative `.bind` (C# `Bind`) instead of after its type; the label changes no bytes and no hash.
- Schema tag sets `tags :Mount as (#front, #rear)`: a field, list element or alternative of type `:Mount` is that
  `:Tag(...)` in place, with the same bytes and hash, and generated code declares one `Mount` enum for every field of it
  instead of one per field.
- Schemas take the fields of another schema with `with :Unit_Common`, optionally `all optional` and
  `without (id)`; an `abstract schema` only lends its fields. The record stays flat and hashes like written fields.
  Generated models adopt a protocol (C# interface) per schema they take unchanged; `GesSchema.IsAbstract` and `Takes`
  (Swift `isAbstract`, `takes`) describe it, and misuse of an abstract schema is `schema.invalidAbstract`.
- Schema fields `computed by` an expression, as in script records: `power: :Quantity(W) computed by 0W when duration <= 0s,
  otherwise energy / duration`. The subset reads fields, lets and constants with arithmetic and comparisons in units,
  `when … otherwise`, `min of`, `max of`, `clamp`, `abs`, `default`, `has value` and list sums and counts; binding checks
  types and units, and the expression belongs to the hash. Computed fields are never encoded, decoding adds them, a
  document that sets one fails, and generated models and wire records give them as read-only properties that compute the
  bits of the virtual machine. `GesSchema.ComputedFields` (Swift `computedFields`) describes them; mistakes are
  `schema.invalidExpression`, and a required field that reads an optional field without `has value` or `default` is
  `schema.computedMayBeAbsent`. Generated code is plain binary64 and Boolean code in the language's own operators, such as
  `duration <= 0.0 ? 0.0 : energy / duration`, with a small `GesComputed` helper type for the rules plain code lacks;
  only a field where whole numbers beyond 2^53 could meet keeps the exact-value helpers.
- Computed fields may be spatial: `:Vector`, `:Point`, `:Box`, `:Disc` and `:Poly`, built with the constructors of scripts,
  as in `size: :Vector(m) computed by :Vector(x: (arena.columns - 1) * arena.spacing, y: (arena.rows - 1) * arena.spacing)`
  or `bounds: :Box(m) computed by :Box(lower: origin, upper: origin + size)`. Later fields read their parts (`size.x`,
  `bounds.center`, `zone.radius`, `shape.points[:count]`), vectors and points take the arithmetic of the virtual machine,
  `abs` of a vector is its correctly rounded length, and `:Poly(points:)` takes a list of points, a list field of Points or
  a projection `list[:select item => point]`. Generated models and wire records give them as `GesVector`, `GesPoint`,
  `GesBox`, `GesDisc` and `GesPoly` properties.
- A schema union may span lines: a `|` may end a line or start the next one, with comments and blank lines between the
  alternatives, in fields, arguments and List elements. `ges schema format` breaks a union before each further
  alternative once it no longer fits 100 columns or holds an axis block.
- `ges schema generate --model <group> --documents` (option `Documents`) lets models read GES document text: each root gets
  C# `FromDocument(text)` (Swift `init(document:)`) and the generation a type that reads any root by its `:Schema(:Name)`
  header: `Document` inside the namespace, `ModelDocument` without one. The document is checked against the embedded schemas, defaults apply, and errors carry their
  `document.*` or `wire.*` code, line, column and field path; a missing or other header is the new
  `document.schemaMismatch`. The Runtime's `GesSchemaDocument` does this for generated code, and `GesDocumentException.Path`
  (Swift `GesDocumentError.path`) names the field.
- Schema type `:Disc(unit) { x ..., y ..., radius ... }` holds the geometry library's `GesDisc`: its centre as a Point of
  the axes x and y, then its radius, binary64 without a block. The value path, documents (`[center: ..., radius: ...]`),
  deltas, dumps, generated wire code and models handle it like a Box.
- Schema types `:Box(unit) { ... }` and `:Poly(unit) max n { ... }` hold the geometry library's `GesBox` and `GesPoly`
  with per-axis constraints like `:Point`. A Box encodes its corners `lower` and `upper` as two Points and its value
  orders them; a Poly encodes its points in the plane z = 0 as a List of x and y. The value path converts the library's
  external values, documents write a Box as the Map of its corners and a Poly as the List of its points, generated wire code
  holds `GesBox` and the reusable Points of a Poly with a `GesPoly` view, and models hold `GesBox` and `GesPoly`.
  The built-in names `Box`, `Poly` and `Disc` are reserved: a schema, message or message set of that name is
  `schema.duplicateName`.
- Recursive schema Lists: `units: :List(:Loadout_Bind) max 16 depth 3` in `:Loadout_Bind` holds records of that schema
  up to three deep, so a tree needs one schema instead of one per level. The wire encoding is that of one schema per
  level; a record deeper than the depth fails with the new `wire.tooDeep`, whose message names the depth, such as
  `wire.tooDeep at 'units[].units[].units': deeper than depth 3` (`GesWireException.Detail`, Swift
  `GesWireError.detail`), and a document with `document.tooDeep`. Generated code of the recursive schema takes the level
  of each record; every other schema generates the same code as before. `GesSchemaType.Depth` (Swift `depth`) describes it.
  The element may also be a union of scalars and the schema itself, `units: :List(id: :Text max 64 | bind: :Loadout_Bind)
  max 16 depth 3`, so a document writes a unit as its id alone or as a bind; at the depth the List holds neither.
- `ges schema generate -d <dir>` (`--out-dir`) writes one file per declaration, or per `.gess` with `--split file`,
  plus a shared `_<Namespace>` file and the manifest `.ges-generated.json`; a later run removes files the manifest owns and
  no longer needs, warns about foreign files with `cli.unowned`, and `--check` compares the whole directory.
  `GesSchemaGenerator.GenerateFiles` and `GenerateModelFiles` (Swift `generateFiles`, `generateModelFiles`) return the
  files for build integrations, selected by `GesSchemaGenerateOptions.Split`.
- Schema fields take defaults, as in `efficiency: :Percentage default 100%` or `maxPower: :Quantity(W) default power`:
  a literal, a constant, a let or a sibling field of the same type fills in what a value, model value or document leaves
  out, while the wire still carries every field. Generated models take defaults as initializer arguments, describe them
  and add them to the layouts; `GesSchemaFieldInfo.Default` (Swift `defaultValue`) describes them. Invalid defaults are
  `schema.invalidDefault`.
- A schema field whose type is a schema takes a record literal as its default, as in
  `electricity: :Unit_Consumer default [efficiency: 90%]` or `default [:]`: the fields it names take its values, nested
  records take nested literals, and every other field takes its own default. Each value is checked like a default of its
  field, and a literal that leaves out a required field without a default is `schema.invalidDefault`. Generated models
  default such a field to an initializer call (Swift `Unit_Consumer(efficiency: 0.9)`, C#
  `new Unit_Consumer(efficiency: 0.9)`); `GesSchemaDefaultKind.Record` with `GesSchemaDefaultInfo.Entries` describes
  it, and layouts list its entries.
- Schemas declare constants with `let retention be 2s` inside their braces. Its fields can name a let as a bound, step,
  delta range or `max`; generated wire and model types declare it as a static member in base units, and it belongs to
  the hash. `GesSchema.Constants` (Swift `constants`) describes them.
- Generated model types carry their `SchemaHash` (Swift `schemaHash`), as wire records do.
- Generated model reading reports a required field without a key as `wire.missingField` and `nothing` where a value is
  required as `wire.nothingValue`, as the wire value path does, instead of `wire.typeMismatch`.
- Generated wire records fill a list of reused elements with `Set<Field>Count(count)` (Swift `set<Field>Count(_:)`), and
  a list of Text or open Tag elements also reads and sets as strings with `<Field>Values` (Swift `<field>Values`).
- Generated wire records count their exact size with `ByteCount()` and `DeltaByteCount(baseline)` (Swift
  `encodedByteCount()` and `deltaEncodedByteCount(against:)`), and `ToBytes`/`encoded()` and the delta forms allocate only
  that size instead of `MaxByteCount`: a record with a 4 MiB `:Bytes` limit that holds 1 KB allocates 1 KB. They build on
  the new counting `GesBitWriter.Counting()` (Swift `counting()`).
- Schema maximums accept digit separators, such as `:List(:Text max 1_024) max 10_000`.
- Schema `:Flags(#a, #b)` with up to 64 members: one bit per member on the wire, a script flag Map such as
  `[armed:]` in the value path and documents, `WriteFlags`/`ReadFlags` (Swift `writeFlags`/`readFlags`) masks, and
  generated C# `[Flags]` enums and Swift `OptionSet` types.
- Hexadecimal integer literals such as `0xff_88_00` in source, `parse`, numeric text casts and
  documents: exact Int64 values with `_` between digits, without unit or percentage suffix.
- Schema roles: `wire(group)` marks a schema, message or message set as a wire root and
  `model(group)` a schema as a model root, optionally in a group (`default` without one).
  `ges schema layout` and `generate` take `--wire <group>` and `--model <group>`, and the
  Generator adds `WireRoots`, `ModelRoots`, `ModelLayout` and `GenerateModels`. A wire root that
  reaches a document-only type fails reading with `schema.notEncodable`, so `ges schema check`
  reports it; `schema.invalidRole` and `schema.duplicateRole` report misplaced roles. Roles change
  no hash.
- `ges schema generate --model` writes plain model types: Swift `Hashable`, `Sendable`, `Codable`
  structs with a memberwise `init` (`Identifiable` with a key), C# 9 classes with value equality,
  with enums for closed tags and unions, and no ranges, steps or parameters needed.
- Swift extensions declared with macros: `@GesExtension`, `@GesFunction` and `@GesPredicate`
  generate `gesExtensions()` with signatures from the declarations, strict conversions, declared
  units and `nothing` for an argument that does not convert; instance methods yield an instance
  `gesExtensions()`. The C# attributes gain `[GesPredicate]`, nullable, Text, spatial and shape
  parameters and results, `[GesFunction(name, unit)]` and `AddInstance(instance)`.
- `ges schema generate --model --bindings` offers generated models to scripts as external types:
  a generated `GesTypes` catalog and registry, `ToGesValue`/`FromGesValue` (Swift `gesValue()`/
  `init?(gesValue:)`) and a `:Name(fields: map)` constructor, without the Bridge, macros or Reflection.
- `GesDisc` in both runtimes, a filled circle in the plane z = 0, which the geometry library offers to scripts as
  `:Disc(center: p, radius: r)` and `:Disc(radius: r)` around the origin (a Percentage radius is its unitless ratio,
  as the declared Number type converts it), with `center`, `bounds`, `area`, `distance`,
  `inset`, `nearest`, `contains` and `intersects` with discs, 2D boxes and polygons.
- `GesBox` and `GesPoly` in both runtimes, and `GesGeometryLibrary`, which offers them to
  scripts as the external types `:Box` and `:Poly` with the functions `:geometry.size`, `center`,
  `union`, `inset`, `nearest`, `bounds`, `area`, `distance`, `centroid`, `contains` and
  `intersects`; an invalid polygon gives `nothing`.
- `GesPoint` and `GesVector` in both runtimes: unitless spatial values with the language's
  affine arithmetic, `length`, `distance`, `normalized`, `dot` and `cross`, and conversions to
  and from `GesValue` with an explicit unit.
- Host conveniences on the spatial values: Swift `+=`, `-=`, `*=` and `/=` on `GesPoint` and `GesVector`
  (C# derives them from the operators), the component bounds `MinX` through `MaxZ` (Swift `minX` through `maxZ`) of
  `GesBox`, and `GesBox.FromSize` (Swift `init(size:)`), the box from the origin to a size. Scripts are unchanged.
- External values have three explicit read paths in both ports: `ExternalValue` returns the
  host object, `ReadField(name)` runs one getter and `MaterializedMap()` runs all of them.
  C# adds these and `GesValue.GesExternal(value)`; Swift adds `readField(_:)` and the protocol
  `GesFatalRuntimeError`, the counterpart of `GesFatalRuntimeException`, so a host can read
  the diagnostic of a failing getter, and a host's own conforming error keeps its diagnostic.
- Hosts build Maps and Records from ordered entries in the Runtime: C#
  `GesValue.GesMap(("a", x), ("b", y))` and `GesValue.GesRecord("Hit", ("a", x))`, Swift
  `.map([("a", x)])` and `.record(typeName: "Hit", [("a", x)])`.
- `value["name"]` reads the field of a Record, the entry of a Map or the coordinate of a
  Point or Vector and can be chained; everything else gives Nothing, without calling
  external field getters.
- `GesValueMap` can be traversed in canonical key order: `foreach` in C#, without
  allocating, and `for (key, value) in map` in Swift.
- `ges schema generate` (and `dotnet ges schema generate`) writes C# 9 or Swift 6 code for schema
  roots: a type per schema that writes and reads its records with the same bytes, error codes and
  paths as `GesSchemaWriter` and `GesSchemaReader`, without allocating, with parameters as constants.
  Schemas with Text, List or Dice become classes whose storage grows on demand and is reused;
  messages and message sets are supported too. Schemas write and read deltas with the bytes of
  `GesSchemaDelta`, lists with keyed elements included, and records compare by wire values
  (`WireEquals`), quantize and copy into existing storage. `--values` adds the conversion to and
  from GES values and messages through the value path. Generated Swift classes skip dynamic
  exclusivity checks, which halves their time; `--checked-exclusivity` keeps them. `--namespace`,
  `--access internal` and `--check` for checked-in output are supported.
- `ges schema layout` (and `dotnet ges schema layout`) prints the language-neutral generation
  layout of one or more roots, or of every declaration with `--all-roots`: every reached type with
  its bound encodings, hashes and the parameters its constants depend on. A type that several roots
  share appears once, and both CLIs print identical JSON.
- New Generator package: the NuGet package `GameEventScript.Generator` and the SwiftPM product
  `GameEventScriptGenerator` expose `GesSchemaGenerator.Layout` and `Generate` (Swift `layout` and
  `generate`) with `GesSchemaGenerateOptions`, so build integrations such as a Unity editor menu,
  an MSBuild target or a SwiftPM plugin generate schema code without the CLI. It depends on Runtime
  and Syntax only and games never ship it; the DLL distribution adds a `generator` set for a Unity
  `Editor` folder.
- Schema bit primitives: `GesBitWriter` and `GesBitReader` write and read values of 0 to 64
  bits in the wire format's bit order, and `GesWireRules` holds its Text, tag, quantization and
  wrapping rules and the delta range over plain operands. `GesWireException` (Swift `GesWireError`) can be created
  from a code and a path, and every `wire.*` code is a public constant. The schema writer and
  reader now build on these primitives, without loss in speed.
- Schema deltas work element by element for a list whose elements have a `key`, when the keys of
  baseline and record ascend strictly; otherwise the list is replaced as a whole. The limit of
  `MaxByteCount` rises from 1 MiB to 64 MiB. `GesSchemaDelta.Encode` uses its buffer as scratch
  space, so size it with `MaxByteCount`: a smaller buffer can fail with `wire.bufferTooSmall`
  even when the delta would fit.
- Schema deltas: `GesSchemaDelta` converts between full records and deltas against a baseline
  record without allocating, `GesSchemaValues` does so for values, and `ges schema dump --baseline`
  makes a delta readable. A decoder accepts only the canonical form (`wire.invalidDelta`), a
  record with another key is `wire.keyMismatch`, and a target buffer that overlaps an input is
  `wire.overlappingBuffers`.
- Type, message and handler names can join segments with single underscores, such
  as `:Unit_Weapon` and `Unit_Fire`. Each segment starts with an uppercase letter,
  so `:Unit_1` and `Unit__Fire` stay invalid; use `:Unit_Type1`. The underscore
  forms no hierarchy: `is :Unit` is false for a `:Unit_Weapon`.

- GES schemas (`.gess`) describe data formats and yield a very compact binary encoding for
  server-driven multiplayer games: ranges, steps and wrapping values with exact quantization,
  closed tag sets, tags, lists, Dice and text with hard limits, optional fields, unions, nested schemas, keys,
  messages and message sets, parameters bound per session, and a canonical FNV-1a 64 hash. In
  Runtime, `GesSchemaSet`, `GesSchema` (a read-only description with its fields), `GesBoundSchema`, `GesSchemaWriter`, `GesSchemaReader` and
  `GesSchemaDump` use no VM, and the writer and reader allocate nothing on success; `GesSchemaValues`
  converts Records and Messages. Schemas also check documents, including union types, through
  `CheckDocument`. The CLIs add `schema check`, `format`, `hash`, `canonical` and `dump`.
- `cm` is a prefixed literal spelling of the meter, like `km` and `mm`: `150cm` is
  `1.5m`. It adds no unit, `:Quantity(cm)` remains invalid, and printing documents
  does not choose it.
- Link failures of an import that the source calls carry one diagnostic per
  call site with its source location, in source order:
  `GesDynamicLinkException.Diagnostics` and Swift
  `GesDynamicLinkError.diagnostics`, whose first entry remains
  `Diagnostic`/`diagnostic`. The message names the import, for example
  `Unknown extension :navigation.nope(x)`. Columns need the SourceArchive;
  without a SourceMap the single diagnostic keeps only the symbol. Both CLIs
  print every call site.
- GES document highlighting: `GesSyntaxLanguage.Gesd` (Swift `.gesd`) categorizes
  `.gesd` text and reports its first document error as a diagnostic with a UTF-16
  range, in both Syntax packages. The CLIs add `document check` and `document
  format` for `.gesd` files and the console command `:show <file>`, which
  highlights a `.ges`, `.gesa` or `.gesd` file and marks its errors. TextMate,
  Sublime Text, bat and VS Code grammars cover `.gesd` files.
- The VS Code extension opens `.gesb` files in a read-only viewer: segments with
  offsets and sizes, inbound and outbound messages, functions, predicates, records,
  extensions, external types, embedded sources and texts. The viewer needs neither
  the CLI nor workspace trust; **GES: Show Assembler Dump** opens the `ges dump` output.
- `parse strict input` recognizes the same literals as `parse`, but produces
  `nothing` instead of the original Text when the input is not a complete data
  literal: `parse strict "standard"` and `parse strict "[1, 2"` are `nothing`,
  while `parse strict "'standard'"` is the Text `standard`. The bytecode encodes
  it as `ParseLiteral` with the Strict flag (`mode=Strict` in GESA, `#strict` in
  inline assembly).
- GES documents (`.gesd`): human-editable data files whose values are written
  like GES literals, such as `maxForce: 21.4kN` or `mount: :Vector(x: 0m, y: -0.8m)`.
  C# `GesDocument.Parse(text)`/`document.Print()` and Swift
  `GesDocument(parsing:)`/`document.text()` read and print them. The root is a
  Map or, with a `:Schema(:TypeName)` header, a Record; `:Schema('file.gess')`
  references a schema file. Entries are separated by commas or line breaks,
  `//` comments are allowed, and reading is strict: unquoted Text, duplicate
  keys and explicit forms or number tokens that construct nothing, such as
  `:Range(1)` or `NaN`, fail with
  a `GesDocumentException`/`GesDocumentError` carrying a stable `document.*`
  code, line and column. Printing writes exact prefixed units such
  as `1kW` or `250ms` and reads back bit-identically in every implementation;
  `GesValue.Format()`/`formatted()` print a single value. Schemas are only
  referenced, not validated.
- Literal parsing without a Host for extensions, configuration and other
  embedding code: C# `GesValue.ParseLiteral(text)` and
  `GesValue.ParseLiteralStrict(text)`, Swift `GesValue(literal:)` and
  `GesValue(strictLiteral:)`. They follow `parse` and `parse strict`, return
  `null`/`nil` for unrecognized strict input, never run constructors, and throw
  `GesLiteralLimitException`/`GesLiteralLimitError` when a parsing limit is
  exceeded, including more than 10,000 items materialized from Ranges in total.
- Physical units in C# and Swift: meter per second (`m/s`), meter per second
  squared (`m/s²`, ASCII `m/s^2`), kilogram (`kg`), newton (`N`), joule (`J`),
  watt (`W`), volt (`V`), ampere (`A`), hertz (`Hz`), square meter (`m²`, ASCII
  `m^2`), cubic meter (`m³`, ASCII `m^3`), watt per square meter (`W/m²`, ASCII
  `W/m^2`), kelvin (`K`), degree per second (`°/s`, ASCII `deg/s`), decibel
  (`dB`), watt per kelvin (`W/K`) and joule per kelvin (`J/K`), next to meters, seconds and degrees (ASCII `deg`). Literals accept the
  prefixed spellings `km`, `mm`, `cm²`, `km²`, `ms`, `t`, `kN`, `kJ`, `MJ`, `mW`,
  `kW`, `MW`, `mW/m²`, `kW/m²`, `mW/K`, `kW/K`, `MW/K`, `kJ/K`, `MJ/K`, `kV`,
  `kHz`, `Wh` and `kWh`, which normalize
  exactly to the base unit, and `/s` after a number for a rate such as `4/s`.
  Products and quotients follow a closed derivation table, for example
  `10m / 2s` is `5m/s`, `2kg * 3m/s²` is `6N`, `2m * 3m` is `6m²`, `10W / 2m²`
  is `5W/m²`, `10W / 2K` is `5W/K` and `1 / 2s` is `0.5Hz` (formerly `nothing`); other combinations of
  two units remain `nothing`. Squares and cubes follow the same table and roots
  invert them, so `(3m)²` is `9m²` and `sqrt 16m²` is `4m` (formerly `NaN`).
  Decibel levels add and scale by numbers but derive with no other unit and
  give `nothing` with a percentage. Every unit works in `:Quantity(...)`, text
  formatting and parsing, message JSON, vectors and points, inline assembly
  (`#meterPerSecond`) and host APIs, including Swift
  `@GesField(unit: .meterPerSecond)`. The UnitIds are 0 to 18; the formerly
  reserved bit, byte and bit-per-second ids 13 to 15 now hold the square meter,
  cubic meter and watt per square meter. Swift `GesQuantityUnit` is now
  `Sendable`.
- Runtime observers can follow delayed messages. C# `MessageScheduled(message, id,
  deadline, publish)` / Swift `messageScheduled(_:id:deadline:publish:)` reports
  each accepted `emit … after` or `publish … after` once, with its send ID and its
  absolute deadline in microseconds on the host clock.
  `MessageDiscarded(id)` / `messageDiscarded(id:)` reports every queued,
  pending-initialization or delayed message removed before it was dispatched,
  such as after a failed initialization, so each send ID ends in a dispatch or a
  discard. Hosts without an observer behave as before. `ges run --verbose`
  traces them as `schedule #<id> … at <local time>` and `discard #<id>` and shows
  the send ID on emit, publish and dispatch lines.
- C# `IGesRuntimeObserver` gives every callback an empty default implementation,
  like Swift, so an observer implements only the callbacks it needs.

- Swift `GesBitWriter.writeBytes(_:)` and `GesBitReader.readBytes(_:into:path:)` take a `[UInt8]`; generated Swift
  wire code uses them, so a counting writer skips the bytes of a Text or Bytes at once and byte-aligned reads copy them.

- The C# runner subscribes by exact signature with optional tag filters, as the Swift runner does.
- C# external-type fields and constructor parameters accept `float`, `GesPoint`, `GesVector`, `GesBox`, `GesPoly` and
  nullable value types, and a `[GesConstruct]` factory may return an instance of a derived class.

- Verbose traces and the paths of `:list`, `:source` and `:show` escape only quotes, backslashes and control characters
  in both CLIs, so Unicode text stays readable; the C# CLI escaped all non-ASCII text and `<`, `>`, `'` before.
- The Swift Runtime explains every Program format error and reached runtime limit with a specific message, as C#
  does, instead of a generic one.

### Changed

- A power with the exponent 0.5, as `sqrt` and `√` compute it, is now the correctly rounded square root in both virtual
  machines, so its bits no longer depend on the platform's `pow`.
- `Host.Load` and the writer no longer validate a Program again that the Reader, the Compiler or an earlier validation
  already accepted, so loading one Program into many hosts costs no repeated pass. A VM reset clears only the registers
  the last handler used instead of the whole register file.
- C# writes an extension's result into its destination register when the call returns, as Swift does, instead of during
  the call. `GesValueArguments` is valid only during the extension call: C# throws `InvalidOperationException` and
  Swift reads it as empty with Nothing items when it is kept longer.
- The `GesRuntimeLimits` documentation states what each limit counts; the unused call-depth bookkeeping of the runtime
  budget is gone. Swift `GesValue` and `GameEventScriptMessage` document why they are not `Sendable` and how to forward
  a message across isolation domains as a JSON snapshot.
- Swift Syntax, Runtime and Compiler no longer use Foundation. The Card Lab
  WebAssembly module shrinks from about 71 MB to about 19 MB. Highlighting the
  shared corpus is about 20 times faster in Swift and 3.5 times faster in C#.
- A delayed `emit after …` without recipients now behaves like the same emit
  without `after`: it is not scheduled and is observed as not queued, so it no
  longer keeps the host waiting, counts towards the queue limit or appears in
  `NextMessageDelay`. Its script result stays true. Delayed publishes are still
  scheduled for the outbound sink.
- The root SwiftPM package now exposes only the four libraries. Build `ges` from
  `implementation/swift/GameEventScriptTool`, or install it via Homebrew, the
  install script or standalone downloads. The root macOS minimum is now 10.15;
  the separate CLI retains its 10.15.4 minimum.
- Swift `GameEventScriptProgram` is now an immutable `final class`, so hosts and
  callers share a single Program instance. Program contents, binary encoding and
  copy-on-write isolation of returned arrays are unchanged.
- Script handlers execute faster in both runtimes. Integer arithmetic and
  integer range loops write results in place, constant map literals and data
  constructions no longer redo per-execution work, and sorting numeric keys is
  no longer quadratic. The Swift VM additionally mutates registers in place
  without per-access exclusivity checks or reference counting on integer paths.
  Behavior and results are unchanged.
- Both compilers move loop-invariant constant loads and arithmetic in front of
  their loop, so loops execute fewer instructions. Random draws, messages and
  host calls stay in place and results are unchanged; executed opcode counts
  drop and register requirements can grow slightly.
- The C# and Swift compilers now produce byte-identical Programs for the same
  sources and compilation options, including debug symbols, source maps and
  source archives. Only BuildMetadata differs to identify the producing compiler.
- The Swift compiler now writes the BuildMetadata section with compiler ID
  `steph.ges.compiler.swift` and version `0.1.0`, as the binary format requires
  of every port. Runtime behavior does not depend on it.

### Fixed
- A random scope that a handler leaves open is reported as `runtime.randomScopeImbalance` even when an earlier handler of
  the same message failed; before, any earlier error in the frame suppressed it.
- A publication that only an outbound sink would receive and that a failed initialization discards now reports
  `MessageDiscarded` with its send ID, so every issued send ID reaches an observer callback.
- The Swift parser leaves the token after a missing dice pattern unread, as C# does, so a closing brace there still ends
  the handler, and the Swift binder accepts a line break after the `_` of an unlabeled Record field.
- The source range of `random from … to …` starts at `random` in both ports, also when a line break follows it, so
  diagnostics and the SourceMap point at the whole expression.
- The Swift VM reports `runtime.invalidRecordConstructor` and `runtime.instructionPointerOutOfRange` like C#, and a
  Publish without an outbound binding is ignored as in C# instead of raising an uncatalogued code.
- `nothing = nothing` and `nothing <> nothing` fold to `nothing`, as the VM computes them, and C# folds dice pattern faces
  such as `[:has pair of (1.5 + 1.5)]` as Swift does; `(50%) / (true)` folds to `50%`.
- A negated decimal random bound such as `random from -20.0 to -10.0`, a decimal constant and `random 1 to pi` draw
  binary64 values in both ports.
- C# types constants in function and predicate bodies by their literal and `let` bindings by their value, as Swift does,
  so `predicate active() be $flag` compiles and `emit after $delay` with a unitless constant is
  `validate.invalidTypeConstructor` in both ports.
- Swift rejects `:Record` and unknown quantity units as parameter types like C#, lowers fold seeds and unit-literal
  indexes like C#, and reports an unresolved labeled call as `compile.unresolvedSymbol`.
- `emit emit Done()` compiles in both ports instead of crashing the syntax binder.
- The branch simplification inverts only exact branch pairs, so a `nothing` condition keeps its branch.
- `compare-compiler-output.py --mutants N` compiles seeded broken variants of corpus programs with both CLIs.
- C# compiles a call whose unlabeled first argument is followed by labeled ones, such as `scale(2, factor: 3)` for
  `scale(_ value, factor)`, as Swift does.
- Unparenthesized extension calls such as `:math.double pi` take the same operands in both ports.
- Both parsers report the same positions and recover alike for broken sources; `test-syntax-roundtrip.py --mutants`
  compares seeded broken variants of the corpus in `test-swift.sh`.
- `on Start as incoming_1` compiles to a Program that loads; before, linking failed with an argument exception.
- Program validation is linear in the Program size: a long register or label list shared by many instructions, many
  source lines and many mappings no longer make C# validation take minutes to hours. `Encode()`/`ToArray()` validate
  once, and the reader copies pools without per-element calls.
- `parse` of a form with many labels checks them through a set instead of quadratically, in both ports.
- The Swift Program reader rejects counts and lengths above `Int.max` on 32-bit targets such as wasm32 with the format
  error instead of trapping.
- `Start()` completes an initial group with more initializations than `MaxProcessedEventsPerRun` instead of failing
  with `runtime.initializationLimitReached`; the limit paces ordinary pumps only.
- Choosing items at random from a long Range no longer allocates one entry per Range item, and integer Ranges answer
  `has any`, `has all`, `starts with` and `ends with` from their bounds.
- Delayed messages are kept in a heap, so scheduling them in falling deadline order and delivering many at once no
  longer take quadratic time; equal deadlines still keep their scheduling order.
- C# `:distinct`, `:distinct by`, `:group by`, `:map by` and Map union index their keys once they hold sixteen, so large
  results no longer take quadratic time.
- The C# CLI builds with .NET SDK 10.0.404, so the Windows archives and the AOT tool packages
  contain .NET 8.0.34 instead of 8.0.25, which had known vulnerabilities such as CVE-2026-111497.
  The libraries keep their .NET Standard 2.1 target.
- The CLI overview lists `ges schema layout` and `generate`, and `ges run --help` lists the
  console commands `:edit`, `:save` and `:quit!`.
- External field values are no longer cached, so they can change between handlers. In C#,
  a script's field read runs only that field's getter instead of all of them, so a failing
  getter affects only its own field.
- Swift matches external field names by Unicode scalars, not by canonical equivalence.
- C# `GesValue.GesRecord(typeName, keys, values)` keeps the last value of a duplicate name,
  like `GesMap` and Swift; it used to keep both entries.
- `:Vector(x: 1)` and `:Point(x: 1m)` compile in C# like in Swift, and
  `:Vector(x: v, y: 3)` with a Vector `v` is `nothing` instead of writing 3 into `z`.
- The Swift compiler accepts the source short form `:Message(Done)`, like the C#
  compiler.
- `:Series(kind: fibonacci)` compiles without quotes, and `parse` and documents read
  `:Series(offset: 2, kind: fibonacci)`.
- In Swift, a statement `emit` or `publish` of a Handler value no longer sends a message,
  like in C#.
- A line break may stand before the comma of a further tag inside `:Message(...)`.
- `:Quantity(km)(1)` reports `validate.invalidTypeConstructor` in Swift like in C#, and
  a `:Quantity(m)` without a value reports at its start in C# like in Swift.
- `:Message(...)`, `:Handler(...)` and `:Series(...)` can span lines like other
  type constructors. Depending on the form, a line break made the value `nothing`
  in C# or was a syntax error in one or both compilers.
- Swift link diagnostics for exceeded register and call-stack limits and a full
  initialization queue now carry a message, as in C#, instead of an empty one.
- C# syntax errors that name an unexpected token, such as `Unexpected token '}'`,
  now range over that token, as in Swift, instead of having no length; their
  start positions are unchanged.
- Unbraced `for` and `random with` bodies open a scope of their own during
  validation, as braced bodies do: a binding there no longer escapes into the
  enclosing scope or repeats the loop binding, and shadows it instead.
- `:sum` and `:average` without a binding no longer report that they shadow an
  enclosing binding named `value`.
- A repeated parameter of a `:Handler(Msg(...))` data form is reported at the
  parameter instead of the start of the source.
- Swift no longer accepts `pair of a kind`, which only the counts from `three`
  take, and reads the face after `pair of` as an expression also when it starts
  with a binding named `a`.

- The Swift compiler treats a backslash in a source Text literal as ordinary
  text, as the language specifies and C# does, so `'C:\'` and `"path\"` compile.
  Before, the backslash escaped the closing quote and the literal failed with
  `parse.syntax`.
- The Swift compiler rejects a vertical tab or form feed between tokens with
  `parse.syntax`, like C#; only space, tab and the line breaks LF, CRLF and CR
  are source whitespace.
- C# `parse` and `GesValue.ParseLiteral` no longer accept whitespace between `:`
  and a type name, such as `: Number(5)`, matching Swift and the source type
  syntax; such input now fails recognition like any other malformed literal.

- C# external field reads now follow the field's declared type, as in Swift:
  a field declared `Float<Watt>` that returns the integer `3` reads as `3W`,
  and the same applies to Map conversion, keys, values, entries and iteration.
  Before, C# returned the raw field value.
- External type fields and constructor parameters declared as Tag keep a Tag
  value unchanged; before, C# turned it into `nothing` and Swift into the Tag
  `#nothing`. `nothing` stays `nothing` under every declared type, so a missing
  optional Tag field in Swift no longer reads as `#nothing`, and a Boolean
  constructor parameter no longer turns `nothing` into `false`.
- The Swift compiler no longer exhausts small thread stacks on deeply nested
  sources. Its parser and compiler passes need far less stack per nesting level,
  so sources at the expression and statement nesting limits compile on a 512 KB
  thread, the stack of Swift concurrency tasks, also in Debug builds. Before,
  about 25 nested calls could crash an unoptimized build there.
- The Swift compiler rejects reserved keywords such as `empty`, `record` or `if`
  as argument labels, map literal keys and extension function names with
  `parse.syntax`, like the C# compiler; `to`, `nothing`, the math constants and
  prefix intrinsic names stay valid labels. It also accepts `°` (`degree`)
  wherever an identifier is expected, such as a map key.
- The Swift compiler reports every diagnostic of a failing phase, as C# does,
  instead of only the first: the parser resumes after a syntax error at the next
  declaration or statement, and validation reports all semantic errors in the
  order that `specs/Diagnostics.md` defines. Call, arity and `is`-predicate
  checks now run during validation, so they appear in that list.
- The C# compiler rejects records with a repeated field name or an unknown field
  type, as Swift does. A field type may be a built-in type, a record of the
  program or a configured external type.
- Both compilers reject `:Integer` and `:Float` wherever a type is named; use
  `as :Number` to convert and `is integer` or `is fractional` to check. Casts and
  checks to other custom types bound only at run time remain valid.
- `ln`, `exp`, roots and powers without an exactly representable integer result
  are no longer folded at compile time; they run on the target platform's math
  library, so a constant such as `ln 2` and `ln x` for `x = 2` always agree
  within one execution. Their exact inner terms are still folded.
- Constant folding of integer products with a unit is exact like VM execution:
  `3000000000m * 3000000001` stays `9000000003000000000m` instead of being
  rounded through binary64; only an Int64 overflow falls back to binary64.
- When a source exceeds the nesting limit, both compilers still report the
  syntax errors found before it in that source.
- Both compilers no longer hang on a `module` declaration after another
  declaration or on a repeated one; it is now a `parse.syntax` error at the
  `module` keyword.
- Compiler diagnostics in C# and Swift start at the same, most specific source
  position: the offending token, the repeated or misnamed parameter, argument,
  condition or binding, the failing call or constructor, or the first construct
  that exceeds the nesting limit.
- A Swift `@GesFunction` or `@GesPredicate` with an Optional parameter receives `nil` for `nothing` instead of being
  skipped.
- A Swift runner delivers delayed work after the last outside reference to it is gone, as the C# runner does.
- The Swift console answers each piped line at once instead of waiting for 4096 bytes or the end of the input.
- The C# CLI ends with status 1 when stdout is a closed pipe, as Swift does, instead of returning the script's code.
- `:save` writes through a symbolic link to its target and keeps the file's permissions in both CLIs.
- C# diagnostics no longer end in an empty `[program=]`, and an I/O error without a file has no leading colon.
- The C# console's waiting prompt indents continuation lines without ` ... ` markers.
- The specifications define the typed value reads (`AsInteger`, `AsNumber`, `AsBoolean`, `AsText`) of both ports, why
  `ValueKind` uses the bytecode type kinds and which of them a host observes, the module graph with Syntax and
  Generator, the anonymous name of an empty Program, `InvalidProgram` for duplicate callable signatures and Record
  names, reserved section types as unknown sections, and the instruction flag bits; stale runner names and a Swift
  Host initializer are gone.
- The public C# Runtime types document what each member does instead of generated placeholder text.
- Swift CI runs the Swift port on Linux in the release image of the static CLI (package tests, the supported corpus,
  CLI process checks) and builds the libraries with the declared minimum Swift 6.0; a Linux-only Swift test that did
  not compile is fixed.
- Publication requires the tagged commit on main with successful C# CI and Swift CI runs, and the C# release workflow
  also runs the zero-allocation gate and the reproducibility check.
- An interrupted NuGet or CLI download publication can be resumed by running it again; identical published packages
  and downloads are skipped and differing ones stop the run.
- C# CI runs the guide examples, the timing-only performance scenarios without timing and a license header gate for
  Swift, C, Python, GES and web sources; Swift CI runs the Swift guide examples and treats guide example edits as
  code.
- The Conformance runner scales its batch deadline with the selected cases and prints how long a batch took.
- Workflow container images are pinned by digest and every job has a timeout.
- Swift `list + value` and `zip` check MaxValueDepth like every other construction, where a deep fold crashed the Swift
  process. C# Bytes answer `:contains any`, `:contains all`, `[:first]`, `[:last]` and `[:single]` as Swift does, and C#
  external type constructors take Bytes parameters.
- The C# CLI writes a script's output to a redirected file at the shared offset, so a later writer no longer overwrites
  it, and it formats canonical decimals, schema hashes and generated code culture-invariantly, where a locale with the
  minus sign U+2212 changed them. `bench --entry initialization` is `cli.missingEntry` instead of a crash.
- The release gate requires the native jobs of Swift CI to have run, not only a successful run that skipped them.
- The Swift compiler assigns binding IDs per kind with counters, as C# does, instead of in quadratic time.
- The DLLs in the C# packages carry the time of the packed commit, or the current time for uncommitted changes, instead
  of a fixed date, so MSBuild's copy into a build output replaces the DLL of an older package version of the same size.
- A unary intrinsic with a parenthesized operand, such as `floor(x)`, and an intrinsic call such as `atan2(y, x)` are power
  bases in both ports: `floor(x) ^ 2` is `(floor x) ^ 2`. C# rejected both, and Swift accepted `-x² ^ 2` and `floor x² ^ 2`,
  which are syntax errors.
- The compiler no longer overflows its native stack when a predicate, local binding or send delay takes its type from a
  long chain of function calls; result types are inferred iteratively and once per callable.
- `parse` and `parse strict` stop with MaxRangeItems when Range item counts near the Int64 maximum add up, instead of
  trapping (Swift) or returning a partial value (C#).
- Swift: `let pulse be pulse()` calls the function `pulse` instead of binding the new local as a Handler, and an alias of
  a Handler binding keeps its signature, so a call through it with a mismatched label yields `nothing`, as in C#.
- `:Number(0, "s")` and other literal time units are accepted as send delays.
- Floating Range selectors (take/drop first/last, highest/lowest, `:reverse`, `:sort`) return exactly the items of the
  materialized List; when no Range reproduces them, they return a List.
- `:sort`, `:order by` and `:take`/`:drop highest`/`lowest` order integers beyond 2^53 exactly, as `<` and `>` do.
- `parse` recognizes Record constructors whose names start with `Vector` or `Point`, such as `:VectorClock(1)`.
- Message JSON readers reject `\u` escapes that are not exactly four ASCII hex digits, such as `\u+061`.
- Generated models read a document union as the alternative its schema check chose, also inside explicit `:List` and
  `:Record` forms.
- Swift generation with `--models` no longer fails on an optional union without a `:Nothing` alternative, and the Swift
  direct wire-to-model conversion keeps an absent field absent when it defaults to a sibling.
- C# `--bindings` code for packed models compiles.
- An empty packed schema generates compiling C# and Swift code, and a packed root field named like a wire member, such as
  `encoded`, is `generate.nameCollision`.
- Packed models report a value outside a field's range as `wire.outOfRange` at the field's path in both languages.
- A `.gesd` file reference `:Schema('file.gess')` selects a single recursive root schema.
- Program validation takes linear time for call graphs with many repeated calls (C#) and for source maps with many
  archived sources (Swift).
- Program validation rejects a message-name handler binding whose argument names are not exactly `message` with
  `InvalidProgram`, instead of reading such a `.gesb` file without error.

### Migrating from 0.4.0

- Upgrade the GES libraries together and recompile scripts with the matching
  Compiler and Runtime. GESB remains V1; the tested 0.4.0 upgrade covers selected
  consumers and frozen fixtures, not arbitrary old Programs.
- Replace the optional highlighter packages with the Syntax module and apply the
  renamed public types listed under **Breaking**; the C# and Swift ports now use
  the same names for corresponding types.
- Perform a clean rebuild of C# consumers after updating packages.

## [0.4.0] — 2026-10-11

### Added

- Inline `asm` in C# and Swift: statement blocks, binding initializers, function
  and predicate bodies, and computed Record fields. Symbolic operands preserve
  compiler-owned signatures and addresses; definite-initialization and scope
  checks keep outer bindings immutable. GESA dumps are not assembler input.
- Compact nested loops, such as `for suit in suits and rank in ranks { ... }`,
  with the same ordering and scope as ordinary nested loops.
- Condition-first guarded choices, `when condition then value otherwise fallback`,
  alongside the existing value-first spelling. Parameterless predicates support
  `is name` and `is not name`.
- Inclusive `value is between lower and upper` and `is not between` comparisons,
  evaluating the value once and preserving short-circuit semantics.
- Parenthesized extension calls support direct member access and collection
  selectors, such as `:board.top(zone: #discard).id`.
- Combined collection pipelines: `cartesian`, `lockstep`/`zip`, `union`,
  `intersect` and `difference`, with source-less or leading-source forms.
  Multiple bindings work in loops and selectors; compact
  `[:entries :filter ... :select ...]` chains avoid repeated brackets.
  List `A * B` materializes a binary Cartesian product. `:foreach` evaluates an
  expression for each item and returns `nothing`.
- Compound iterator modes, component register outputs and the Cartesian opcode
  (`0xE0`) in both runtimes, validators, GESA and inline ASM. Pipeline component
  iteration avoids an intermediate pair allocation per row.
- Strict Numeric mode for arithmetic, Min/Max, Negate/Abs, Clamp and Move.
  Inline ASM uses a final `#numeric` operand; dumps display `mode=Numeric`.
  Accepted values match `is numeric`, including Boolean as 0/1 and Dice sums.
- Optional Host opcode instrumentation and `run --profile report.md` in both
  CLIs. Reports include opcode, source-line and instruction measurements, six
  VM loop phases, terminal loop checks and partial results on runtime failures.
- Browser Card Lab with editable Highest Card, Mau Mau, Skat and Blackjack rules.
  One shared Wasm instance serves the game and fullscreen editor. The editor
  loads examples, Draft and Saved sources, downloads source, checks diagnostics
  and restarts the game on close. Player-count changes also restart immediately.
- Card Lab source folding and a read-only highlighted GESA dump, with line numbers,
  region folding and inline source annotations. Full-document search includes
  folded content; Ctrl/Cmd+F adopts selected text and supports match navigation.
- Configurable Card Lab player layout, colored player/zone/table badges, titled
  notices and action buttons below cards or zones. Blackjack uses bottom seating
  and reports outcomes through badges and table text without a result popup.
- Bounded C#/Swift reader mutation fuzzing, independently generated canonical
  roundtrip properties, bidirectional binary exchange and pinned 0.3.0 consumer
  upgrade checks. Release documentation defines platform evidence and separate,
  revision-bound performance qualification without extra native Swift PR builds.

### Changed

- `sum` and `average` are strictly numeric, including singleton collections.
  Nonnumeric values make the result `nothing`; later projections still execute.
  Numeric strings are not converted implicitly. Use explicit conversions for
  numeric text and `fold` for concatenation.
- Combined collection sources evaluate every source expression once from left
  to right before validation, including invalid combinations. Construction no
  longer creates preliminary validation iterators.
- Qualified extension names must be contiguous (`:namespace.name`).
- Opcode values `0xF8..0xFF` are reserved for local experiments and rejected by
  standard compilers, validators and runtimes; they are not a plugin ABI.

### Fixed

- C# distribution smoke tests use fresh build and restore directories, preventing
  stale reproducible DLLs from a prior version contaminating package validation.
- Program validation rejects internal VM values escaping into script-visible
  data, including through inline assembly control flow.
- Swift compiler lowering now matches C# for constant Text-key access, collection
  guard branches and short-circuit expressions. Adjacent source mappings are
  compacted; inlined constants are attributed to their use sites.
- Combined pipelines preserve ordinary selector semantics: implicit numeric
  aggregates consume complete elements, Dice results retain their kind, Map
  restrictions remain enforced, and Dice difference rejects invalid face values.
- Card Lab browser assets and workers share a build version to prevent mixed
  cached revisions, including stale dump requests. Dump source names follow the
  loaded game instead of always using `rules.ges`.
- Removed Card Lab folding entries accidentally inserted into the historical
  0.2.0 and 0.3.0 notes; that feature belongs to this development release.

### Performance

- Swift uses compact value storage, inline dispatch and owner-local typed register
  writes, reducing register access and value-copy overhead while preserving exact
  Int64 arithmetic, units and runtime access checks. Dice sums use cached numeric
  storage; collection counts stay in payloads. Numeric operations use register
  fast paths. Profiler timestamps are captured at callback boundaries.
- C# single binders no longer allocate binding lists, and binding metadata is
  stored only on relevant AST nodes. Swift normal iterators reuse fixed operand
  descriptions during validation.
- Reviewed profile-specific reference updates distinguish deliberate storage and
  safety-validation costs from avoidable allocations. All zero-dispatch allocation
  budgets remain zero. See the [performance review](docs/development/Release040Performance.md).

### Migrating from 0.3.0

- Upgrade the GES libraries together and recompile scripts with the matching
  Compiler and Runtime. New Numeric modes, compound iterators and Cartesian
  instructions require the updated Runtime. GESB remains V1; this does not imply
  compatibility with every pre-1.0 binary. The tested 0.3.0 upgrade covers selected
  consumers and frozen fixtures, not arbitrary old Programs.
- Perform a clean rebuild of C# consumers after updating packages. Incremental
  CopyLocal can retain an old reproducible DLL with matching timestamp and size;
  the upgrade check uses `dotnet build -t:Rebuild`.
- Replace text/list accumulation through `[:sum]` with an explicit `fold`.
  Convert text deliberately, for example `values[:sum value => value as :Number]`.
  Boolean and Dice remain numeric; incompatible units still produce `nothing`.
  Recompile existing binaries to adopt the corrected aggregate contract.
- Remove spaces or comments inside qualified extension names; whitespace before
  arguments remains valid. The existing value-first `when` syntax, predicate
  calls and nested loops remain supported. Do not mix the two choice spellings
  within one chain.
- Do not depend on short-circuiting between combined source expressions: even
  when an earlier source is invalid, later source expressions execute. Native
  extension side effects are not rolled back.

### Known limitations

- Pre-1.0 compatibility remains subject to the
  [version policy](docs/guide/distribution/Packages.md#version-policy).
  [Platform coverage](docs/guide/distribution/Platforms.md) distinguishes full
  Conformance from package and CLI smoke checks; portable libraries do not imply
  full qualification on every OS, browser or embedding.
- Native effects remain application-owned and nontransactional. Profiling adds
  measurement overhead; profile numbers are not cross-machine speed promises.
  Card Lab is an example embedding, not a multiplayer service or a general WASM
  distribution of all SwiftPM products.
- Final candidate package, symbol, reproducibility, installation and platform
  evidence is required before publishing. See the
  [0.4.0 closing review](docs/development/Release040Review.md) for the distinction
  between completed development work and remaining publication gates.

## [0.3.0] — 2026-09-29

This release adds CLI editing, portable and native AOT NuGet tools, and Host
idle-duration observations in C# and Swift.

### Added

- Exposed the `ges` executable in the root SwiftPM package alongside the libraries.
  Homebrew and standalone downloads remain available. The root package now requires
  macOS 10.15.4 to cover CLI Foundation I/O.

- Host idle-duration observations in C# and Swift, including synchronized Bridge
  runner access, for application-defined inactivity recovery without host timers.

- Added Homebrew installation through `schloepke/gameeventscript/ges`. New standalone
  CLI releases provide C# for Windows and Swift for macOS/Linux; NuGet tools remain
  available across platforms. Previously published downloads remain available.

- Added external-editor REPL drafts with `:edit`, scratch ID `0`, explicit `:save`,
  conflict checks, in-memory reloads and unsaved-change protection on `:quit`.
  Clearing scratch removes its previous handlers. Explicit `:reload` refreshes
  clean file-backed drafts from disk while preserving unsaved edits.
  Editor selection supports GES_EDITOR before VISUAL/EDITOR, with nano (macOS/Linux)
  or notepad.exe (Windows) as the default.
  Terminal editors inherit the foreground terminal in Swift as well as .NET;
  `:help` lists editing, saving and forced exit directly.

- Added NuGet release preparation for the portable `GameEventScript.Tool` and
  native `GameEventScript.Tool.Aot` CLI, with verified Windows/macOS/Linux
  x64 and ARM64 package jobs and explicit manual publication.

- Added `--aot` to the local C# CLI installer for native macOS/Linux builds,
  including updates, switching installation modes and native uninstallation.

- Added generated GES/GESA Sublime Text and bat grammars, TextMate/Sublime CLI
  actions, and shared syntax-only completions and snippets with website downloads.

- Published the release version policy: compatible fixes in 0.x patches, features
  and contract changes in 0.x minor releases with migration notes, and Semantic
  Versioning for the declared compatibility surface from 1.0 onward.

- Defined source and binary compatibility within major release lines from 1.0,
  including message/conversion guarantees, recompilation exceptions for random
  and opcode-budget consumption, and no guaranteed support for pre-1.0 binaries.

- Recorded the current event-driven language as the 1.0 baseline after reviewing
  remaining language work; host-bound reconstruction and a portable
  standard-extension library are not required for that baseline.
- Recorded the C# and Swift embedding API baseline and source-API compatibility
  rules, including intentional native-language differences and API snapshot gates.

### Changed

- Both CLI multiline prompts use plain continuation indentation. Run diagnostics
  appear in red with `--color`, respecting `NO_COLOR`.

- CLI program selectors now use plain numeric IDs (`:source 1`, `:dump 1`,
  `:unload 1`). The previous `@1` spelling remains a compatibility alias.

- Clarified application ownership of state mutation and persistence, including
  native handler and extension effects, external-value stability and failure
  recovery. Existing runtime behavior is unchanged.

### Fixed

- Swift compiler diagnostics now explain validation and compilation failures
  instead of repeating their diagnostic codes, including unknown REPL types.

- Fixed native AOT C# CLI crashes when listing programs, showing source archives
  or tracing text arguments, using generated JSON serialization metadata.

- Fixed C# CLI interactive history and cursor editing without `--color`; color
  selection now affects highlighting only.

### Migrating from 0.2.0

- SwiftPM consumers on macOS must declare macOS 10.15.4 or newer when using the
  root package, which now also exposes the optional `ges` executable.

- Upgrade the GES library packages together to 0.3.0; SwiftPM consumers use the
  `0.3.0` tag. Idle-duration observations require this version or newer.
- NuGet CLI installations can use either `GameEventScript.Tool` or
  `GameEventScript.Tool.Aot`. Uninstall one before switching to the other because
  both provide `dotnet-ges`. Native tool installation requires .NET SDK 10+.
- New standalone C# archives target Windows. On macOS/Linux, use the Swift CLI
  through Homebrew or release downloads, or install a C# NuGet tool.
- REPL edits stay in memory until `:save`. Explicit `:reload` refreshes clean
  sources from disk and preserves unsaved drafts; rebuilding the session reruns
  initialization and clears queued work. Numeric selectors replace `@ID` in
  examples, while the old spelling remains accepted.

## [0.2.0] — 2026-09-26

This development release expands the language, native integration and tooling.
C# and Swift share the same release version. Compatibility may change during 0.x;
see the migration notes below before upgrading from 0.1.0.

### Added

- Website publication triggers the hosting pull webhook after changed output is
  successfully pushed to `site`, with bounded retries and a secret-backed URL.

- Standalone CLI release archives: C# for Windows, Linux and macOS; Swift for
  Linux and macOS; x64 and ARM64 for each. Downloads include runtime dependencies,
  license notices, release identity and checksums, with native relocation tests
  and an explicitly triggered GitHub Release upload.

- Pixel-Duo icons embedded in the NuGet library packages and local .NET CLI package.

- Root SwiftPM test targets reuse native SwiftBridge, macro and highlighter tests,
  making them discoverable by Swift Package Index and runnable with `swift test`.

- Generated C# DocFX and Swift DocC API references in the documentation website,
  with source identity checks, Swift Package Index metadata and compatibility badges.

- Informative feature-version notes in specifications and guides, distinguishing
  the published baseline from unreleased behavior.

- Pixel-Duo website identity with a shared blue/teal palette, repository-owned
  brand sources, and Mermaid diagrams for host startup and dispatch.

- Downloadable TextMate JSON and classic XML editor bundles for GES/GESA in the
  website's Tools section, generated from the canonical repository grammars.

- English language, C# and Swift introductory guides, plus a static documentation
  website with a landing page, local search and the existing normative references.
- Website CI verifies pull requests and publishes successful main builds to a
  separate `site` branch for pull-based deployment by existing webhosting.

- Standalone C# and Swift SyntaxHighlighter libraries, shared with both CLIs,
  using canonical TextMate rules. They expose UTF-16 ranges, semantic categories,
  scope stacks, incremental line states and an optional ANSI renderer.

- SwiftBridge annotations `@GesType`, `@GesField` and `@GesConstruct` generate
  native bindings, with inferred field types and explicit numeric units.

- Explicit portable type data forms, including Range, built-in Series, Handler,
  Message and immutable Record snapshots; `parse` reconstructs them and can run
  known script Record constructors after complete input recognition.
- Text splitting with `[:split on separator]` and `[:split on whitespace]`.
- Explicit Runtime-only V1 product JSON codecs in C# and Swift, preserving
  message argument order and exporting external values as Record snapshots.
- C# and Swift support conditional bindings with `if let`, including multiple
  bindings and conditions separated by semicolons. Checks short-circuit from
  left to right; successful bindings are available to subsequent checks and
  the then body.
- Collection selectors `[:fold acc be seed, value => expression]` and
  `[:reduce acc, value => expression]` accumulate values in iteration order.
  An empty fold returns its seed; an empty reduce returns `nothing`.
- `emit` and `publish` can return a Boolean indicating whether the host accepted
  the send. This does not guarantee delivery or outbound sink acceptance.
- `emit after duration Message(...)` and `publish after duration Message(...)`
  schedule messages using time quantities, including fractional seconds.
  Delayed publication invokes the outbound sink only when due.
- Hosts accept an injectable monotonic clock, expose `NextMessageDelay` /
  `nextMessageDelay`, and return `Waiting` / `.waiting` when only future work
  remains. Native bridge runners schedule wakeups automatically.
- CLI batch runs wait for delayed messages. Interactive sessions process due
  messages while preserving unfinished input and command history.
- Shared Markdown Conformance supports virtual-clock advancement and waiting
  assertions, with coverage for the new language and scheduling behavior.

### Changed

- Website navigation stays visible on desktop landing pages; mobile landing and
  documentation headers scroll with the page to leave more room for content.

- Record, Range, Series, Handler and Message text now uses reconstructible data
  forms. Integral Binary64 range inputs normalize to exact integer ranges.
- GESB V1 adds ConstructData and SplitText; older readers reject these opcodes.
- **Source compatibility:** every `if` header and then body share one local
  scope; else has a separate sibling scope. Bindings from either branch never
  escape the `if`, including unbraced bodies. For a binding needed afterward,
  use `let value be expression when condition otherwise nothing`.
- **Embedding:** `RunToCompletion()` / `runToCompletion()` never sleeps. A
  custom event loop must handle `Waiting` / `.waiting` and pump again when the
  next message is due. Delayed messages count toward the queue limit and keep
  `IsIdle` / `isIdle` false.
- **Bytecode compatibility:** four result-bearing send opcodes extend GESB V1.
  The original statement-send encodings remain unchanged. Programs using the
  new opcodes require an updated Runtime; older validators reject them.

### Fixed

- Website deployment uses the POST method required by Plesk webhooks and reports
  HTTP status or connection failure categories without exposing the webhook URL.

- SwiftPM distribution and SwiftBridge explicitly declare macOS 10.15, matching
  SwiftSyntax's minimum and fixing dependency planning with Swift 6.1.
- Swift highlighting preserves Unicode separators inside comments and GESA
  source-line strings without misclassifying subsequent assembler instructions.
- C# and Swift highlighting retain declaration keyword colors across line breaks
  and while declarations are incomplete.

- Swift CLI recognizes application-mode cursor keys used by Ghostty.
- C# CLI retains command history when switching between the ordinary prompt
  and delayed-message input handling.

### Migrating from 0.1.0

- Upgrade all GES library packages used by an application together to 0.2.0.
  SwiftPM consumers use the `0.2.0` tag. Syntax highlighting is an optional new
  product; add it only to targets that use it.
- Move bindings needed after an `if` outside its branches. Neither braced nor
  unbraced branch bindings escape; conditional expressions with
  `when ... otherwise ...` can initialize an outer binding.
- Custom host pumps must handle `Waiting` / `.waiting` and resume when
  `NextMessageDelay` / `nextMessageDelay` is due. `RunToCompletion()` /
  `runToCompletion()` does not wait for future messages; bridge runners and CLI
  batch execution handle this waiting for their callers.
- Deploy the updated Runtime before using binaries containing the new data,
  splitting or result-bearing send opcodes. The GESB format remains V1, but
  0.1.0 validators reject instructions they do not support.
- Update consumers that depend on the previous Text spelling of Records, Ranges,
  Series, Handlers or Messages. These values now use explicit reconstructible
  data forms; ordinary top-level Text remains unchanged. Integral Range inputs
  normalize to exact integer arithmetic even when supplied as Binary64.
- Product JSON is an explicit transport API. External values arrive as immutable
  Record snapshots, not native objects; decoding does not invoke constructors or
  restore host bindings. Local message delivery continues to use values directly.

## [0.1.0] — 2026-09-21

First public development release of the immutable, event-driven core.

- Published Runtime, Compiler and native Bridge libraries for C# on NuGet and
  Swift through one versioned SwiftPM package.
- Verified C# and Swift against the shared Markdown Conformance corpus, including
  portable GESB V1 program exchange and deterministic execution.
- Included serial Hosts, explicit startup, multiple loaded programs, native
  handlers, extensions and external types, with execution limits.
- Provided source-installed development CLIs for compilation, validation,
  execution, binary inspection and interactive use.
- Documented installation and the pre-1.0 compatibility policy.

[0.7.0]: https://github.com/schloepke/GameEventScript/compare/0.6.0...0.7.0
[0.6.0]: https://github.com/schloepke/GameEventScript/compare/0.5.0...0.6.0
[0.5.0]: https://github.com/schloepke/GameEventScript/compare/0.4.0...0.5.0
[0.4.0]: https://github.com/schloepke/GameEventScript/compare/0.3.0...0.4.0
[0.3.0]: https://github.com/schloepke/GameEventScript/compare/0.2.0...0.3.0
[0.2.0]: https://github.com/schloepke/GameEventScript/compare/0.1.0...0.2.0
[0.1.0]: https://github.com/schloepke/GameEventScript/releases/tag/0.1.0
