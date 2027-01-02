<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Game Event Script for Visual Studio Code

## Errors while you type

> **Since: Unreleased**

With `dotnet-ges` installed, the extension shows errors and warnings while you type, in scripts, schemas, documents
and build files. They are those of `ges build --check`, also for texts you have not saved. Install the CLI with:

```sh
dotnet tool install --global GameEventScript.Tool
```

The extension starts `dotnet-ges lsp` in trusted workspaces. It uses `ges.cliPath` if you set it. Otherwise it looks for
`dotnet-ges`, then `ges`, on the PATH and in `~/.dotnet/tools`. The Swift `ges` has no language server yet.

With the server the editor completes names, shows their declaration and comment when you hover over them, and finds definitions (F12)
and references (Shift+F12) across scripts, schemas and documents. Declarations of GES itself open as read-only documents.

**Format Document** and **Format Selection** lay out scripts, schemas, documents and build files as `ges format` does: indentation and
spaces change, words, comments and your line breaks stay. A file with syntax errors is left as it is. Settings come from `.editorconfig`.
Without them scripts have four spaces per level, schemas and documents two, and the Tab key does the same. To format on save, set
`editor.formatOnSave` yourself.

If a `headers` step of `build.gesd` names a file, a new empty file gets its header lines as comments, and a file without them offers
the quick fix **Insert header**.

The status bar shows the version of the server and, in its tooltip, the step of `build.gesd` that checks the open
file. A click opens the log. **GES: Restart Language Server** starts it again, for example after an update.
`ges.languageServer` switches it off and `ges.trace.server` writes its messages to an output channel.
[Editor setup](https://gameeventscript.org/docs/tools/editor-setup/) describes the build file.

## Highlighting

Syntax highlighting for `.ges` source, `.gesa` assembler dumps (including
embedded GES source), `.gesd` documents and `.gess` schemas. Includes line comments, GES bracket pairing and
automatic bracket indentation, GESA `.region` folding, syntax completions
(keywords, built-in types and collection selectors, shared with Sublime Text and
TextMate) and snippets: `ges-on`, `ges-iflet`, `ges-fold`, `ges-reduce`,
`ges-after`, `ges-handle`, `ges-transaction` and `ges-change-request` for GES, and
`gess-block-word`, `gess-block-value`, `gess-block-body` and `gess-trim-text` for schemas.

Markdown fenced blocks tagged `ges`, `gesa`, `gesd` or `gess` are highlighted both in the source
editor and in VS Code's built-in Markdown preview. Backtick and tilde fences are
supported, including uppercase language names. The editor uses the selected
theme; the preview uses a light/dark palette and preserves high-contrast text.
Both use the same TextMate grammars, including GES embedded in dumps.

## Binary viewer

Opening a `.gesb` file shows the structure of the program instead of its bytes: the
module with its resource requirements and compiler, every segment with its offset and
size, inbound and outbound messages, functions, predicates, records, extensions and
external types, each with its entry address and source line where the file records
them, the embedded sources and the text constants. It updates when the file changes.

The viewer needs neither the CLI nor workspace trust. It reads the structure for
display and does not validate the Program, so it can show a file that a runtime
rejects; it lists what it could not read under Problems. It applies the format's
default reader limits and shows at most 4 MB of source text, of which it highlights
1 MB. The title bar's
**GES: Show Assembler Dump** opens the instructions through `ges dump`, which requires
the CLI and workspace trust. Use **Reopen Editor With…** for another editor.

Highlighting needs no CLI or account. Optional commands use the installed GES
CLI; no compiler or runtime is bundled. Without the language server completion knows only the syntax. Debugging is not
provided.

## CLI commands

For saved GES files, the editor title bar offers **Check**, **Run**, and **Dump**.
All three save pending changes first; cancelling a save cancels the command.
**GES: Compile** is additionally available in the Command Palette.

The editor title bar also provides buttons for running with arguments (`run-all`),
starting the REPL (`terminal`), and restarting it (`debug-restart`). All commands
are also available in the Command Palette. VS Code may move buttons into the
overflow menu when the editor is narrow.

- **GES: Run with Arguments…** asks for arguments delivered as Text values to
  `Main(args)`. Separate arguments with spaces; single or double quotes preserve
  spaces and `""` supplies an empty argument. A backslash escapes quotes,
  backslashes and unquoted whitespace. Other backslashes remain literal.
  Arguments follow CLI `--`; no shell expansion or commands are evaluated.
- **GES: Start Interactive Session** saves the source and opens
  `ges run <file> --interactive --color` in an interactive terminal. Use `:help`
  for CLI commands. Starting again focuses the existing session for that file.
- **GES: Restart Interactive Session** saves the current source, closes its old
  terminal and starts a fresh session. Runtime state is lost. Changes are not
  automatically reloaded; `:load` adds a program rather than replacing one.
  Closing the terminal ends the session. Different files have separate sessions.

- **Check** validates the source in a VS Code task terminal.
- **Run** executes it in a task terminal. Use VS Code's **Terminate Task** to stop it.
- **Compile** writes the sibling `.gesb` file in a task terminal.
- **Dump** compiles to a temporary binary and opens a read-only GESA document
  with highlighting. Compilation errors prevent opening stale dumps. Temporary
  files are removed afterwards; failures are shown in the **GES** output channel.

Each command works on the current file, with its directory as working directory.
Configure **GES: Cli Path** (`ges.cliPath`) to `ges` (default), `dotnet-ges`, or an
absolute executable path. This is an executable path, not a shell command with
arguments. It is a user setting: a workspace cannot set it. VS Code must have the CLI on its own PATH unless an absolute path is
configured. Commands require a trusted workspace; highlighting remains available
in Restricted Mode.

## Install locally

The prebuilt `GameEventScript-VSCode.vsix` is included
in this directory. Installation needs no Python, Node.js, or build step.

In VS Code:

1. Open the Command Palette (`Cmd+Shift+P` on macOS).
2. Choose **Extensions: Install from VSIX...** and select
   `tools/editors/VS Code/GameEventScript-VSCode.vsix`.
3. Reload the window if prompted and open a `.ges`, `.gesa`, `.gesd` or `.gess` file.
   The status bar should show the file's language, such as **Game Event Script**.

Alternatively, if `code` is available on your PATH:

```sh
code --install-extension "tools/editors/VS Code/GameEventScript-VSCode.vsix"
```

To update a locally installed copy, install the updated VSIX again (add `--force`
when using the CLI for the same version). To uninstall, remove **Game Event Script**
from the Extensions view. No Marketplace publication is required.

## Maintaining the extension

From the repository root, with Python 3 and Node.js/npm installed:

```sh
python3 scripts/sync-editor-bundles.py
bash scripts/package-vscode.sh
```

The packaging script downloads the pinned official `@vscode/vsce` build tool
and the lockfile-pinned preview dependencies through npm if needed. It stages
the extension and installs dependencies under `artifacts/editors`, then replaces the
prebuilt VSIX in this directory after successful packaging. Its npm cache stays
under `artifacts`. Commit the updated VSIX together with its sources. The script
does not publish or install the extension.

Edit the canonical JSON TextMate grammars under `tools/editors/TextMate` and
the completions and snippets in `tools/editors/support/completions.json` (the
provider is `tools/editors/support/ges-completions.js`), then run
`python3 scripts/sync-editor-bundles.py`. Do not hand-edit this extension's
generated `syntaxes`, `snippets`, `completions.json`, `ges-completions.js`, or
`LICENSE` files.

The manifest and language configurations are maintained here. Verify with
`python3 scripts/sync-editor-bundles.py --check` and
`python3 scripts/test-editor-bundles.py`. Strict JSON files inherit the copyright
and Apache-2.0 license notice above, as specified by the repository licensing policy.
Run `node --test scripts/test-vscode-extension.cjs` for CLI command and language server checks.
`python3 scripts/test-lsp.py --only client` runs the packaged client against the built C# CLI.
`node --test scripts/test-vscode-gesb.cjs` checks the `.gesb` viewer. Its reader follows
`specs/BinaryFormat.md`; a change of the binary format updates it too.
After packaging, `node --test scripts/test-vscode-markdown.cjs` checks preview
HTML escaping, grammar reuse and Markdown fence injection. The Python editor
checks also run these tests against the extracted VSIX when Node.js is available.

The language server client is Microsoft's MIT-licensed `vscode-languageclient` with the packages it needs (MIT and ISC).
The preview bundles Microsoft's MIT-licensed `vscode-textmate` and
`vscode-oniguruma` packages. Their licenses and Oniguruma's third-party notices
are retained inside the VSIX. These dependencies belong only to this editor
extension, not the GES libraries or CLI.
