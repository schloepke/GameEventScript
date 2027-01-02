<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Language server

> **Since: Unreleased**

This document owns the language server of the CLI: how it finds the build file of an open file, which findings it
shows, and its use of the [Language Server Protocol](https://microsoft.github.io/language-server-protocol/) (LSP).
What a finding says is owned by [Diagnostics](Diagnostics.md), what a step checks by [Build](Build.md).

`dotnet ges lsp` runs the server. It reads requests from standard input and writes answers to standard output.
An editor starts one server per window. The Swift CLI has no language server.

The server has one rule: **it shows what `ges build` would report.** It has no check of its own.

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

## Protocol

Messages have a `Content-Length` header and a JSON body in UTF-8, as LSP says.

| Method | Use |
| --- | --- |
| `initialize`, `initialized`, `shutdown`, `exit` | As in LSP. `initialize` answers with `serverInfo.version`, the version of the CLI |
| `textDocument/didOpen`, `didChange`, `didSave`, `didClose` | Full and incremental changes |
| `textDocument/publishDiagnostics` | The findings of a file, with the `version` of an open text |
| `workspace/didChangeWatchedFiles` | Registered by the server if the client can do so. Without it, files on disk are read again when a file is opened, saved or closed |
| `workspace/didChangeWorkspaceFolders` | Adds and removes folders |
| `$/cancelRequest` | Ends a waiting request with error `-32800` |
| `ges/settled` | Request without parameters. Answers `null` as soon as every finding for the texts received so far is sent. For tests and scripts |
| `ges/status` | Notification from the server, see below |

Other requests get error `-32601`, other notifications are ignored.

A finding has the code, the text and the severity of the build, and `ges` as `source`. Positions are zero-based lines
and UTF-16 units. A finding about an entry of `imports` or `open` stands at this entry in the build file. A finding about a
step as a whole stands at the step. Second places are `relatedInformation`.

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
