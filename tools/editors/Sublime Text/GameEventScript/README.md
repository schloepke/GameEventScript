<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GameEventScript for Sublime Text and bat

Copy this `GameEventScript` folder into Sublime's **Preferences → Browse Packages**
directory. Restart the editor. `.ges`, `.gesa`, `.gesd` and `.gess` are detected
automatically. For bat, copy only the four `.sublime-syntax` files to the `syntaxes` subdirectory
of `bat --config-dir`, then run `bat cache --build`.

CLI actions require `ges` on the editor's PATH. **Build** checks the current saved
source file; **Build With…** offers Compile, Run and Dump. Dump reads the sibling
`.gesb` from a previous compile. Compiler locations support build-result navigation.
Run uses `Main(args)` with no arguments; it is not an interactive terminal.
`.gesd` documents and `.gess` schemas have build systems of their own: **Build**
checks them with `ges document check` or `ges schema check`, the Format variant
prints `ges document format` or `ges schema format`.

Completions suggest built-in types after `as`/`is` or a type colon, selectors after
`[:`, and keywords otherwise. Strings and comments are excluded. No semantic
inference or host API discovery is performed. Snippet Tab triggers are `ges-on`,
`ges-iflet`, `ges-fold`, `ges-reduce`, `ges-after`, `ges-handle`, `ges-transaction` and
`ges-change-request` for GES, and `gess-block-word`, `gess-block-value`,
`gess-block-body` and `gess-trim-text` for schemas.

See the [editor guide](https://gameeventscript.org/docs/tools/editor-bundles/)
for installation, updates, removal and command behavior. Generated files follow
the current development grammar, not a fixed released language version.
