<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Language server

> **Since: Unreleased**

This document owns the language server of the CLI: how it finds the build file of an open file, which findings it
shows, what [help](#help-while-writing) it gives while you write, how it [changes texts](#changing-texts), and its use of the [Language Server Protocol](https://microsoft.github.io/language-server-protocol/) (LSP).
What a finding says is owned by [Diagnostics](Diagnostics.md), what a step checks by [Build](Build.md).

`dotnet ges lsp` runs the server. It reads requests from standard input and writes answers to standard output.
An editor starts one server per window. The Swift CLI has no language server.

The server has one rule for findings: **it shows what `ges build` would report.** It has no check of its own.

## Finding the build

The server serves `.ges`, `.gess` and `.gesd` files. For each open file it looks for the checks that name it:

1. It looks for `build.gesd` in the folder of the file and in each folder above, up to the workspace folder. Without a
   workspace folder it goes up at most 32 folders.
2. The nearest build file that **names** the file is used. A build file names the files of its sets and the files of its
   `documents`, `scripts` and `compile` steps, without those that `exclude` takes out.
3. If none of them names the file, the server asks every other build file of the workspace. If several name the file, it
   is checked with all of them.
4. A document that no step names may be one that the stores of a `documents` step import. Then it belongs to that step.
5. Otherwise the file is [checked alone](#files-without-a-step).

The server searches the workspace folders for build files once, after the start. It skips links, folders whose name
begins with a dot, `node_modules`, `bin` and `obj`.

Paths are compared with all links resolved, on Windows and macOS without case.

## Checks

A file is checked as its steps check it: with the set, parameters, `imports`, `open`, `messages` and `together` of each
step. The text of an open file always counts instead of the file on disk, also for schemas, build files and imported
documents.

| Case | Behavior |
| --- | --- |
| Several steps or sets | The file is checked with each. An equal finding shows once. A finding that only some of them give ends with their names: `(scripts drones)`, or `(scripts drones in ../build.gesd)` with several build files |
| `together: true` | All sources of the step are checked as one program, and each gets its findings |
| Documents | All files of the step are checked together |
| A build file with errors | Its errors show. The last version without errors stays in use. Without one, files are checked alone |
| Schemas with errors | Their errors show. Scripts and documents are checked with the last version without errors. Without one, they are checked alone |
| `build.local.gesd` | Gives values of `variables`, as in a build. The environment is that of the server |
| A variable without a value | `build.missingVariable` at its use. Steps and sets that use it are left out |
| `systems` | A step for another system is used too |

Findings show for every open file, for the build files and schemas in use, and for the files checked together
with an open one.

### Differences from a build

- A build stops at a step whose schemas have errors. The server goes on with older schemas, as the table says.
- A build stops at a step with a pattern that matches no file. The server reports the pattern and checks the other files.
- A set that no step uses is checked too.
- The server starts no program and writes no file. `run` and `copy` steps do nothing. What `generate`, `layout`,
  `hash`, `export` and `compile` steps would report about their output, such as `cli.outdated`, is not shown.
- Of `headers` steps the server reports `build.missingHeader` for open files. It leaves out steps with
  `tracked: true`, because only git can tell their files. It does not report that their patterns match no file.
- `build.noMatch` is not reported for files that another step writes.

### Files without a step

A file that no step names gets an information at its start: `No step of build.gesd checks this file`, or
`No build.gesd checks this file`. Only what needs no other file is checked:

| File | Checks |
| --- | --- |
| `.ges` | Syntax and the [rules of one source](Syntax.md#validation) |
| `.gess` | Syntax and rules, without findings about names that are not declared |
| `.gesd` | Against a [schema of the CLI](Build.md#built-in-schemas) if the header names one, otherwise reading errors |

A text without a file, such as `untitled:`, is checked in the same way, without the information.

## Help while writing

The server completes names, explains them, finds their declarations and finds their uses. The help follows one rule: **no
answer is better than a wrong one.** Where the server does not know what a name means, it says nothing.

The help uses the texts as they are now, also texts with errors. While a schema has errors, names come from its current text, and
imports from the last version without errors.

### Completion

The list holds what may stand at the place. What the place expects comes first, then what is near, then the rest. Names of
the same rank are in alphabetical order.

| Place | Offered |
| --- | --- |
| Behind `emit`, `publish` | The messages the script may send. A snippet has a place for each required argument |
| Behind `on` | The messages that reach the script, with their arguments as parameters, `leading` ones first |
| In the brackets of a call | The labels that are missing |
| Behind a dot | The fields of the value. If its type is not known, the fields of all imported types, each with its types |
| Behind `as`, `is`, a type colon | Types, and where they fit handle types, tags and message patterns |
| Behind `=` and in an argument | The tags that the type allows, and variables of the type first |
| `import` | Modules, types, handle types, messages and extensions that the schemas have and the host opens |
| A statement or expression | Visible variables, constants, functions, predicates, constructors, extensions and the words of the language |
| A document | Keys, tags, names of other entries, types, messages and their arguments, as the schema of the header says |
| A build file | The same, with its sets and steps |
| A schema | Types, handle types, messages and constants of the set. In a broken declaration only types behind a colon and handle types |

The type of a value is known from a parameter hint, `as`, a guard `if x is :T`, a constructor, the handler of an imported
message and the types of fields.

What a host does not [open](Language.md#what-is-open) is never offered, and no answer tells that it exists. Names that the
script does not import are not offered either, except behind `import`.

Comments, texts and numbers have no completion.

### Hover

The declaration as it stands in the source, its type, the declaration it belongs to, and the comment lines directly above it.

### Definition and uses

The definition is the name in its declaration, also in a schema, in another source of a `together` step, or in the
document itself. The parameter of a handler leads to the argument of the message.

Uses are all places with the same declaration in the files of all build files in use, also in texts that are not saved.

### Several steps

If several steps check a file, completion offers what fits in each of them. Hover shows the first meaning. Definition and
uses give the places of all steps.

### Sources of GES

The modules `ges.geometry`, `ges.host` and `ges.cli` and the schema of build files have no file. Their places have a URI with the
scheme `ges`, such as `ges:/ges.geometry.gess`. `ges/source` gives the text, which an editor shows read-only. A client says
with `"gesSource": true` in `capabilities.experimental` that it can open them. Other clients do not get these places;
hover works for them.

### What has no answer

- Paths such as `draft.count` and references to entries of a store in documents.
- The names in the texts of `imports` and `open` in a build file.
- Names in a part of a broken statement that the parser skipped.
- A document whose header names its schema by file.

## Changing texts

The server answers with edits, and the editor makes them. The server writes no file.

### Formatting

The [layout](Layout.md) of a text and its settings are those of `ges format`.

- An edit covers only white space that changes, so the cursor and the marks of an editor stay.
- Formatting a range makes the edits of the whole text that touch its lines.
- The tab size and the other options of the request are not used, because editors send them also when nobody chose them.
- Line ends stay those of the text, whatever `end_of_line` says: an editor keeps them for a whole file.
- A text without a file gets the defaults.
- A text with syntax errors stays as it is. Its findings say why.

### Headers

A [`headers` step](Build.md#headers-steps) says which lines its files hold at their start. The server offers them as comments: each line gets
`// ` before it unless it begins with `//`.

- **A file without its header** has the finding `build.missingHeader`. Its quick fix "Insert header" puts the lines at the start, before an empty line.
- **A new, empty file**: a client asks with `ges/header` and inserts the text itself. The VS Code extension does so for files that the user
  creates in it, and leaves them unsaved.

If several steps name the file, it gets the lines of all that it lacks. Steps with `tracked: true` count for a new file, which the user will
track in time. They do not count for the quick fix, because only git can tell whether the step is about the file.

The header is offered only if the file then holds it as the step asks. A step whose lines cannot all stand in its first `within` lines
gives none.

## Protocol

Messages have a `Content-Length` header and a JSON body in UTF-8, as LSP says.

| Method | Use |
| --- | --- |
| `initialize`, `initialized`, `shutdown`, `exit` | As in LSP. `initialize` answers with `serverInfo.version`, the version of the CLI |
| `textDocument/didOpen`, `didChange`, `didSave`, `didClose` | Full and incremental changes |
| `textDocument/publishDiagnostics` | The findings of a file, with the `version` of an open text |
| `textDocument/completion` | With `textEdit`, `sortText` and `detail`. Snippets if the client has `snippetSupport`, otherwise the plain name. The server asks to be called after `.`, `:`, `@`, `#` and `$` |
| `textDocument/hover` | Markdown if the client can show it, otherwise plain text. `null` without an answer |
| `textDocument/definition`, `textDocument/references` | A list of places, empty without an answer. `includeDeclaration` is observed |
| `textDocument/formatting`, `textDocument/rangeFormatting` | The edits of the [layout](#formatting). `null` for a text with syntax errors or one that is not open |
| `textDocument/codeAction` | The quick fix for a [missing header](#headers) among the findings of the request, if the client takes `codeActionLiteralSupport` |
| `ges/header` | Request with `uri`, answers `{ "text": ... }`, the [header](#headers) of a new, empty file; an empty text without one |
| `ges/source` | Request with `uri`, answers `{ "text": ... }` of a [source of GES](#sources-of-ges). Another URI gets `-32602` |
| `workspace/didChangeWatchedFiles` | Registered by the server if the client can do so. Without it, files on disk are read again when a file is opened, saved or closed |
| `workspace/didChangeWorkspaceFolders` | Adds and removes folders |
| `$/cancelRequest` | Ends a waiting request with error `-32800` |
| `ges/settled` | Request without parameters. Answers `null` as soon as every finding for the texts received so far is sent. For tests and scripts |
| `ges/status` | Notification from the server, see below |

`capabilities.experimental.gesFeatures` of the answer to `initialize` names what the server can do: `findings`, `status`, `completion`, `hover`,
`definition`, `references`, `source`, `formatting` and `header`.

Other requests get error `-32601`, other notifications are ignored.

A finding has the code, the text and the severity of the build, and `ges` as `source`. Positions are zero-based lines
and UTF-16 units. A finding about an entry of `imports` or `open` stands at this entry in the build file. A finding about a
step as a whole stands at the step. Second places are `relatedInformation`.

Help counts for the last text the server received; it does not wait for findings. A document that is not open has no help.

After a change the server waits 100 ms for the next one, for `.gesd` files 250 ms. `initializationOptions.delay` replaces
both, in milliseconds.

### Status

A client that sends `"gesStatus": true` in `capabilities.experimental` gets a `ges/status` notification for each open
file when its state changes:

| Field | Content |
| --- | --- |
| `uri` | The file |
| `state` | `checked`, `schemaErrors`, `buildErrors`, `searching`, `noStep`, `noBuildFile` or `noFile` |
| `message` | One sentence for the user |
| `buildFiles` | URIs of the build files in use |
| `checks` | The sets and steps that check the file, for example `scripts drones` |

`schemaErrors` and `buildErrors` say that an older version is in use or that the file is checked alone. `searching` says that the
workspace is still searched for build files.

## Limits and errors

- The [limits of the CLI](Documents.md#limits) hold as in a build.
- A message over 64 MiB, a header over 8 KiB or a header without a valid `Content-Length` ends the server.
- The server ends at `exit`, at the end of its input, and when the process `processId` of `initialize` is gone. The
  exit code is 0 after `shutdown` and `exit`, otherwise 1.
- An error inside the server is answered with `-32603` and written to standard error as `lsp.internal`. The next change is checked from a fresh state.
- The server opens no network connection.
