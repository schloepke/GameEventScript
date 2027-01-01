<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# C# Syntax module

> **Since: 0.5.0**

`GameEventScript.Syntax` is the .NET Standard 2.1 module with the GES lexer,
parser, script validator and GES document and schema readers that
Runtime and Compiler build on, the linked schema sets (`GesSchemaSet`, `GesSchema`,
`GesHandleType`, `GesNetwork` and what they describe, all in the namespace `GameEventScript.Api`)
and the diagnostic types they report with. For editors and terminals it highlights GES and GESA from the
lossless syntax tree and GES documents (`GesSyntaxLanguage.Gesd`) with their
first document error and GES schemas (`GesSyntaxLanguage.Gess`), with no third-party, Compiler, Runtime or UI dependency. The CLI and the Swift
product classify alike.

```csharp
using GameEventScript.Syntax;

var highlighter = new GesSyntaxHighlighter(); // GES by default
var result = highlighter.Highlight(source);
if (result.IsComplete)
{
    foreach (var span in result.Spans)
    {
        // UTF-16 offsets; map Kind to your editor's theme.
        ApplyStyle(span.Start, span.Length, span.Kind);
        // Diagnostics overlapping the span, such as a syntax error to underline.
        if (span.Diagnostics.Count > 0) Underline(span.Start, span.Length);
    }
}
```

Reuse the highlighter and highlight the whole document after each edit; input
may be a fragment with statements outside a handler, as console input is.
`result.Diagnostics` lists the syntax errors, or else the violated single-source
rules, with UTF-16 ranges. An incomplete result, for an input above the length
bound, has no spans: render plain text.

## Check a script without the Compiler

> **Since: Unreleased**

`GesScriptValidator` finds every error and warning that the Compiler's `Validate` finds, and the highlighter shows those of one source at their places:

```csharp
using GameEventScript.Api;
using GameEventScript.Syntax;

var schemas = GesSchemaSet.Parse(new GesSchemaSource("contract.gess", contractText));
var validation = new GesScriptValidator()
    .WithSchemas(schemas)
    .WithImports("inbound Hit from engine.combat")
    .WithMessageStrictness(GesMessageStrictness.Error)
    .AddScript(source, "Carrier.ges")
    .Validate();

foreach (var finding in new GesSyntaxHighlighter().Highlight(validation, "Carrier.ges").Diagnostics)
    Underline(finding.Start, finding.Length, isError: finding.Severity == GesDiagnosticSeverity.Error, finding.Message);
```

`validation.Diagnostics` also holds the findings in other sources and in the texts of `WithImports`, and `validation.Imports` the names the script may
use. A script without errors can only fail to compile for a limit of the whole Program or inline assembly.

Schemas are checked and shown the same way. `CheckImportSets` then finds wrong names in `imports` blocks, when the schemas have no other error:

```csharp
var check = GesSchemaSet.Validate(new GesSchemaSource("contract.gess", contractText), new GesSchemaSource("world.gess", worldText));
var shown = new GesSyntaxHighlighter(GesSyntaxLanguage.Gess).Highlight(check, "world.gess").Diagnostics;
var imports = check.Schemas?.CheckImportSets() ?? [];
```

## GESA

```csharp
var highlighter = new GesSyntaxHighlighter(GesSyntaxLanguage.Gesa);
var result = highlighter.Highlight(dump);
var displayed = result.IsComplete
    ? GesAnsiRenderer.Render(dump, result.Spans)
    : dump;
```

The ANSI renderer accepts an optional category-to-SGR-color callback. Terminal
capabilities, `NO_COLOR`, redirection and color enablement remain caller decisions.

Run `dotnet test implementation/csharp/GameEventScript.Syntax/tests`.
C# and Swift execute the same [Markdown cases](../../../conformance/highlighting/SyntaxHighlighting.md).
See the [contract](../../../specs/SyntaxHighlighting.md) for ranges, categories,
diagnostics and limits. The NuGet package is
available from the next release; a source checkout can reference the project now.
