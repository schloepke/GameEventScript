<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Layout of sources

> **Since: Unreleased**

This document owns how GES lays out scripts (`.ges`), schemas (`.gess`) and documents (`.gesd`), and the settings of a layout. `ges format`
and the formatting of the [language server](LanguageServer.md#formatting) give this layout, and so do `ges document format` without `--blocks` and
`ges schema format`.

One formatter serves all three kinds of files. It changes only white space and line breaks. **No word, no comment and no order ever changes.**

```ges
on Hit(part,damage) { // from the engine
  if damage>10 {
  emit Fire( at: part )
  }
  else { stop }
}
```

becomes

```ges
on Hit(part, damage) { // from the engine
    if damage > 10 {
        emit Fire(at: part)
    } else { stop }
}
```

## Rules

| Rule | Layout |
| --- | --- |
| Indentation | One level for each line with an open bracket, brace or parenthesis. A line that goes on with a statement or entry stands one level deeper than it |
| Braces | `{` stands at the end of the line before it. A block on one line stays on one line |
| `else` | Beside the brace before it if that block has several lines, as in `} else {`. Behind a block on one line it stays where the author put it |
| Spaces | One around operators and `→`, behind `,`, `:` and `;`, and inside the braces of a block. None inside `(` and `[`, around a dot, behind a sign, in `{}` and at the end of a line |
| Empty lines | At most one. None at the start and the end of a file, behind an opening bracket and before a closing one. None is added |
| Line breaks | Those of the author stay. None is added without a [maximum](#long-lines), and only those before `{` and `else` are taken out |
| Never changed | Spelling of names, numbers and texts, kind of quotes, parentheses, commas, order, lines inside a text, a byte order mark at the start |

- Several brackets that open on one line make one level together.
- Code is never aligned: several spaces between two words become one.
- The space between a name and a bracket behind it stays as written, one at most.
- In brackets, `otherwise` and a further selector such as `:select` stand at the level of their entry, unless the entry has a label.
- A `{` or `else` behind a comment stays on its line.

### Comments

- The text of a comment stays, apart from white space at its end.
- A comment on a line of its own stands at the level of what follows it. Before a closing bracket it stands at the level of what the bracket holds.
- A comment behind code stays behind it, one space apart.
- Comments in one column stay in one column, on lines without an empty line between them. The column moves as the longest code before them does.
- A comment that misses such a column by one or two joins it. A single comment in a column that others of the file use stays in it.
- A comment on the line below one behind code, in the same column, belongs to it and moves with it.

### Long lines

Without `max_line_length` no line is broken. With it, a line that is longer, not counting a comment behind it, is broken at the first of
these places that the line has:

1. behind the commas of the bracket it stands in;
2. at its widest outermost bracket with a comma, each entry on a line of its own;
3. before `when`, `otherwise`, `and`, `or` and `|`;
4. at any other bracket.

New lines that are still too long are broken again. A line break is set only where the language goes on behind it; a line without such a
place stays long.

## Errors

A source with syntax errors is not formatted. The errors are those of [scripts](Syntax.md), [schemas](Schemas.md#source-errors) and
[documents](Documents.md#errors) with their places. Errors of other rules, such as a name that is not declared, do not matter.

Before the formatter gives a text, it reads it again and compares it with the source: words, comments, what each line break ends and the
[binding of names](Syntax.md). If something differs, it gives `format.changedSource` at the first difference and no text.

Three guarantees follow:

- A formatted script compiles to the same Program without debug information, a schema has the same canonical forms and hashes, and a
  document has the same value.
- Formatting a formatted text changes nothing.
- Every port gives the same bytes.

## Settings

Settings come from the [`.editorconfig`](https://editorconfig.org) files in the folder of a file and the folders above it, up to one with `root = true`. The
nearest file wins, and in a file the last section that matches.

| Key | Values | Without it |
| --- | --- | --- |
| `indent_style` | `space`, `tab` | `space` |
| `indent_size` | Columns of a level, 1 to 100, or `tab` for the width of a tab | 4 in scripts, 2 in schemas and documents |
| `tab_width` | Columns of a tab, 1 to 100 | `indent_size` |
| `max_line_length` | Unicode scalars, or `off` | `off` |
| `end_of_line` | `lf`, `crlf`, `cr` | `lf` |
| `insert_final_newline` | `true`, `false` | `true` |

- Every other key and every other value is ignored. There are no keys of GES: all GES code looks alike.
- Patterns follow the standard: `*`, `**`, `?`, `[name]`, `[!name]`, `{a,b}` and `{1..9}`. A pattern without `/` matches a name in every folder.
- An option of `ges format` comes before the files.
- The line ends inside a text belong to the text and stay.

## The command

`ges format FILE|DIRECTORY...` lays files out in place.

- It writes only files that change, each through a temporary file beside it that takes its place. Access rights stay.
- Of a directory it takes all `.ges`, `.gess` and `.gesd` files, also of the folders below. It skips names that begin with a dot and links.
  A link named on the command line is followed, and its target is written.
- `--check` writes nothing and names each file that is not formatted.
- `--indent-style`, `--indent-size`, `--tab-width`, `--max-line-length`, `--end-of-line` and `--insert-final-newline` are the settings.
- The exit code is 0, or 1 if a file has errors or `--check` found one that is not formatted, or 2 for a wrong command line. A file with errors does not
  stop the others.

`ges schema format` and `ges document format` print the layout of one file or write it with `-o`, with the same settings.
