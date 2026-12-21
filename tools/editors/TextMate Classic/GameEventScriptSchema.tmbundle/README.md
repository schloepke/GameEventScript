<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GameEventScript Schema TextMate Classic Bundle

This bundle provides classic plist TextMate-compatible syntax highlighting for
GameEventScript schema files (`.gess`).

## Install

Copy or symlink `GameEventScriptSchema.tmbundle` into a TextMate-compatible
bundle location, then reload bundles in the editor.

The grammar highlights declarations, field names and types, clauses such as
limits, defaults and `computed by`, network and handle declarations, numbers
with units, tags, strings and comments. It does not validate schemas.

## Commands

With `ges` on the editor's PATH, Check (Command-B) runs `ges schema check` and
Format shows `ges schema format` for the saved file. See the
[editor guide](https://gameeventscript.org/docs/tools/editor-bundles/).
