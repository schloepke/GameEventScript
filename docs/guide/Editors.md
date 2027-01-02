<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Editor setup

> **Since: Unreleased**

The language server of `dotnet ges` shows errors and warnings while you type, in scripts, schemas, documents and build
files. It shows what `ges build --check` would report, also for texts you have not saved.

## Install the server

The server is part of the C# CLI. Install it with the .NET SDK, version 8 or later:

```sh
dotnet tool install --global GameEventScript.Tool
```

`GameEventScript.Tool.Aot` is the same CLI as a native program. It uses less memory. The Swift `ges` has no language
server yet; both CLIs can be installed side by side.

## Describe your project

The server takes sets, imports and message checks from the [build file](Build.md) of your project:

```gesd
:Schema(:GesBuild)
sets: [
  set #world, files: ['schemas/*.gess']
]
steps: [
  schemas #worldSchemas, set: world
  scripts #drones, set: world, files: ['drones/**/*.ges']
  documents #data, set: world, files: ['data/*.gesd']
]
```

Put `build.gesd` into the folder of the project or a folder above. Nothing else has to be configured. A file that no step
names shows `No step of build.gesd checks this file`; then only its syntax and its own rules are checked. Add it to
a step to get all findings.

If a build file uses [variables](../../specs/Build.md#variables), give their values in `build.local.gesd`. An editor
started from the Dock or the start menu does not see the environment of your shell.

## Visual Studio Code

1. Install the [extension](../../tools/editors/VS%20Code/README.md).
2. Open the folder of your project and trust it.

The status bar shows `GES` with the version of the server. Hover over it to see which step checks the open file. Click it
for the log. After you install or update the CLI, run **GES: Restart Language Server**.

| Setting | Meaning |
| --- | --- |
| `ges.cliPath` | The CLI to use. If it is not set, the extension looks for `dotnet-ges`, then `ges` |
| `ges.languageServer` | Switches the server off |
| `ges.trace.server` | Writes the messages to an output channel |

## Neovim

Neovim 0.11 and later:

```lua
vim.filetype.add({ extension = { ges = 'ges', gess = 'gess', gesd = 'gesd' } })
vim.lsp.config('ges', {
  cmd = { 'dotnet-ges', 'lsp' },
  filetypes = { 'ges', 'gess', 'gesd' },
  root_markers = { '.git', 'build.gesd' },
})
vim.lsp.enable('ges')
```

## Sublime Text

Install the [GES package](../../tools/editors/README.md#sublime-text-installation) and the package **LSP**. Then open
**Preferences: LSP Settings** and add:

```json
{
  "clients": {
    "ges": {
      "enabled": true,
      "command": ["dotnet-ges", "lsp"],
      "selector": "source.gameeventscript | source.gameeventscript.schema | source.gameeventscript.document"
    }
  }
}
```

## Other editors

Every editor with a client for the Language Server Protocol can use the server. Start `dotnet-ges lsp`, talk to it over
standard input and output, and open the folder of the project as workspace folder. The
[specification](../../specs/LanguageServer.md) lists the methods.

## If no findings appear

- Is `dotnet-ges` on the PATH of the editor? Otherwise give its full path, usually `~/.dotnet/tools/dotnet-ges`.
- Does `dotnet ges lsp --help` print a help text? Otherwise update the tool.
- Does `dotnet ges build --check` in the folder of the build file report what you expect? The server shows the same.
- The server writes its own errors to standard error, which editors show in their log.
