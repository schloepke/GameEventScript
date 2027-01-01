// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.RegularExpressions;
using GameEventScript.Api;
using GameEventScript.Syntax;

[assembly: DoNotParallelize]

namespace GameEventScript.Tests;

[TestClass]
public sealed class HighlightingTests
{
    [TestMethod]
    public void SharedMarkdownCasesMatchKindsAndDiagnostics()
    {
        var markdown = File.ReadAllText(Path.Combine(TestRepositoryPaths.Root, "conformance/highlighting/SyntaxHighlighting.md"));
        var cases = Regex.Matches(markdown, "```highlight\\s*\\n(.*?)\\n```", RegexOptions.Singleline);
        Assert.IsGreaterThanOrEqualTo(50, cases.Count);
        foreach (Match match in cases)
        {
            using var json = JsonDocument.Parse(match.Groups[1].Value);
            var data = json.RootElement;
            var name = data.GetProperty("name").GetString()!;
            var source = data.GetProperty("source").GetString()!;
            var language = data.GetProperty("language").GetString() switch { "ges" => GesSyntaxLanguage.Ges, "gesd" => GesSyntaxLanguage.Gesd, "gess" => GesSyntaxLanguage.Gess, _ => GesSyntaxLanguage.Gesa };
            var highlighter = new GesSyntaxHighlighter(language);
            var result = data.TryGetProperty("validation", out var validation) ? language == GesSyntaxLanguage.Gess ? highlighter.Highlight(ValidateSchemas(source, validation), "source.gess") : highlighter.Highlight(Validate(source, validation), "source.ges") : highlighter.Highlight(source);
            Assert.IsTrue(result.IsComplete, name);
            var units = Expand(result.Spans, source.Length);
            foreach (var expected in data.GetProperty("expect").EnumerateArray())
            {
                var (start, length) = Select(source, expected, name);
                var kind = Enum.Parse<GesSyntaxKind>(expected.GetProperty("kind").GetString()!, true);
                for (var i = start; i < start + length; i++) Assert.AreEqual(kind, units[i].Kind, name + ": " + expected.GetProperty("text").GetString());
            }

            var diagnostics = data.TryGetProperty("diagnostics", out var list) ? list.EnumerateArray().ToArray() : result.Diagnostics.Select(_ => default(JsonElement)).ToArray();
            Assert.HasCount(diagnostics.Length, result.Diagnostics, name + string.Concat(result.Diagnostics.Select(d => $"\n{d.Severity} {d.Code} {d.Start}+{d.Length} [{source.Substring(d.Start, d.Length)}] {d.Message}")));
            for (var i = 0; i < diagnostics.Length && diagnostics[i].ValueKind != JsonValueKind.Undefined; i++)
            {
                var (start, length) = Select(source, diagnostics[i], name);
                Assert.AreEqual(diagnostics[i].GetProperty("code").GetString(), result.Diagnostics[i].Code, name);
                Assert.AreEqual(start, result.Diagnostics[i].Start, name);
                Assert.AreEqual(length, result.Diagnostics[i].Length, name);
                var severity = diagnostics[i].TryGetProperty("severity", out var given) && given.GetString() == "warning" ? GesDiagnosticSeverity.Warning : GesDiagnosticSeverity.Error;
                Assert.AreEqual(severity, result.Diagnostics[i].Severity, name);
            }

            foreach (var span in result.Spans)
            {
                var overlapping = result.Diagnostics.Where(diagnostic => Overlaps(diagnostic, span, source.Length)).ToArray();
                CollectionAssert.AreEqual(overlapping, span.Diagnostics.ToArray(), name);
            }

            var ansi = GesAnsiRenderer.Render(source, result.Spans);
            Assert.AreEqual(source, Regex.Replace(ansi, "\u001b\\[[0-9;]*m", ""), name);
        }
    }

    private static GesSchemaValidation ValidateSchemas(string source, JsonElement validation)
    {
        var sources = new List<GesSchemaSource> { new("source.gess", source) };
        if (validation.TryGetProperty("sources", out var others)) sources.AddRange(others.EnumerateObject().Select(static other => new GesSchemaSource(other.Name, other.Value.GetString()!)));
        return GesSchemaSet.Validate(sources.ToArray());
    }

    private static GesScriptValidation Validate(string source, JsonElement setup)
    {
        var validator = new GesScriptValidator();
        string[]? Texts(string key) => setup.TryGetProperty(key, out var list) ? list.EnumerateArray().Select(item => item.GetString()!).ToArray() : null;
        if (Texts("schemas") is { } schemas) validator.WithSchemas(GesSchemaSet.Parse(schemas.Select((text, index) => new GesSchemaSource($"schema{index + 1}", text)).ToArray()), Texts("open"));
        validator.WithImports(Texts("imports") ?? []);
        if (setup.TryGetProperty("messages", out var strictness)) validator.WithMessageStrictness(Enum.Parse<GesMessageStrictness>(strictness.GetString()!, true));
        validator.AddScript(source, "source.ges");
        if (setup.TryGetProperty("sources", out var others))
            foreach (var other in others.EnumerateObject()) validator.AddScript(other.Value.GetString()!, other.Name);
        return validator.Validate();
    }

    [TestMethod]
    public void AValidationShowsOnlyASourceItHas()
    {
        var validation = new GesScriptValidator().AddScript("on Go() { emit Out(x) }").AddScript("on A() {}", "a.ges").AddScript("on B() { emit Out(y) }", "a.ges").Validate();
        var highlighter = new GesSyntaxHighlighter();
        Assert.AreEqual("validate.unresolvedVariable", highlighter.Highlight(validation, "UnknownSource").Diagnostics.Single(diagnostic => diagnostic.Severity == GesDiagnosticSeverity.Error).Code);
        Assert.IsEmpty(highlighter.Highlight(validation, "a.ges").Diagnostics.Where(diagnostic => diagnostic.Severity == GesDiagnosticSeverity.Error));
        Assert.ThrowsExactly<ArgumentException>(() => highlighter.Highlight(validation, "b.ges"));
        Assert.ThrowsExactly<InvalidOperationException>(() => new GesSyntaxHighlighter(GesSyntaxLanguage.Gesa).Highlight(validation, "a.ges"));
        Assert.IsFalse(new GesSyntaxHighlighter(maxInputLength: 4).Highlight(validation, "a.ges").IsComplete);
    }

    [TestMethod]
    public void AValidationOfSchemasShowsOnlyASourceItHas()
    {
        var set = GesSchemaSet.Parse(new GesSchemaSource("base.gess", "schema :A as { b: :Boolean }"));
        GesSchemaSource[] sources = [new("x.gess", "schema :B as { a: :A, c: :C }"), new("x.gess", "schema :D as { e: :E, f: :F }"), new("y.gess", "")];
        var validation = GesSchemaSet.Validate(set, sources);
        var highlighter = new GesSyntaxHighlighter(GesSyntaxLanguage.Gess);
        Assert.HasCount(3, validation.Diagnostics);
        // The first source with the name, with its own errors alone.
        var shown = highlighter.Highlight(validation, "x.gess").Diagnostics.Single();
        Assert.AreEqual((sources[0].Text.IndexOf(":C", StringComparison.Ordinal), 2), (shown.Start, shown.Length));
        Assert.IsEmpty(highlighter.Highlight(validation, "y.gess").Spans);
        Assert.IsEmpty(highlighter.Highlight(validation, "base.gess").Diagnostics);
        Assert.ThrowsExactly<ArgumentException>(() => highlighter.Highlight(validation, "z.gess"));
        Assert.ThrowsExactly<ArgumentNullException>(() => highlighter.Highlight((GesSchemaValidation)null!, "x.gess"));
        Assert.ThrowsExactly<InvalidOperationException>(() => new GesSyntaxHighlighter().Highlight(validation, "x.gess"));
        Assert.IsFalse(new GesSyntaxHighlighter(GesSyntaxLanguage.Gess, maxInputLength: 4).Highlight(validation, "x.gess").IsComplete);
        // A valid set, and a text that no UTF-8 file holds.
        Assert.IsEmpty(highlighter.Highlight(GesSchemaSet.Validate(set), "base.gess").Diagnostics);
        Assert.HasCount(1, highlighter.Highlight(GesSchemaSet.Validate(new GesSchemaSource("x.gess", "// \ud800\nschema :A as { b: :B }")), "x.gess").Diagnostics);
    }

    // Each error is placed from the one before, whatever of them share a line or a place.
    [TestMethod]
    public void AValidationOfSchemasPlacesEveryError()
    {
        var line = string.Concat(Enumerable.Range(0, 20000).Select(static index => $"schema :A{index} as {{ b: :B }} "));
        var validation = GesSchemaSet.Validate(new GesSchemaSource("x.gess", line));
        var shown = new GesSyntaxHighlighter(GesSyntaxLanguage.Gess, maxInputLength: 1 << 20).Highlight(validation, "x.gess").Diagnostics;
        Assert.HasCount(20000, shown);
        Assert.IsTrue(shown.All(diagnostic => diagnostic.Length == 2 && line.AsSpan(diagnostic.Start, 3) is ":B "));
    }

    [TestMethod]
    public void DiagnosticsWithoutLengthBelongToTheSpanAtTheirPosition()
    {
        var result = new GesSyntaxHighlighter().Highlight("on Start() {");
        Assert.IsNotEmpty(result.Diagnostics);
        Assert.IsTrue(result.Diagnostics.All(diagnostic => diagnostic.Start == 12 && diagnostic.Length == 0));
        CollectionAssert.AreEqual(result.Diagnostics.ToArray(), result.Spans[^1].Diagnostics.ToArray());
        Assert.IsTrue(result.Spans.Take(result.Spans.Count - 1).All(span => span.Diagnostics.Count == 0));
    }

    [TestMethod]
    public void BoundsAndInvalidApiInputsAreExplicit()
    {
        var small = new GesSyntaxHighlighter(maxInputLength: 4);
        Assert.IsFalse(small.Highlight("12345").IsComplete);
        Assert.HasCount(0, small.Highlight("12345").Spans);
        Assert.HasCount(0, small.Highlight("12345").Diagnostics);
        Assert.IsTrue(small.Highlight("").IsComplete);
        Assert.HasCount(0, small.Highlight("").Spans);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesSyntaxHighlighter(maxInputLength: 0));
        Assert.ThrowsExactly<ArgumentException>(() => small.Highlight("\ud800"));
        var spans = small.Highlight("1234").Spans;
        Assert.ThrowsExactly<ArgumentException>(() => GesAnsiRenderer.Render("1", spans));
        Assert.ThrowsExactly<ArgumentException>(() => GesAnsiRenderer.Render("1234", spans, _ => 123));
        Assert.AreEqual("\u001b[31m1234\u001b[0m", GesAnsiRenderer.Render("1234", spans, _ => 31));
    }

    private static (int Start, int Length) Select(string source, JsonElement expected, string name)
    {
        var text = expected.GetProperty("text").GetString()!;
        var occurrence = expected.TryGetProperty("occurrence", out var value) ? value.GetInt32() : 0;
        var start = -1;
        for (var i = 0; i <= occurrence; i++) start = source.IndexOf(text, start + 1, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, start, name + ": " + text);
        if (expected.TryGetProperty("after", out var after) && after.GetBoolean()) start += text.Length;
        return (start, expected.TryGetProperty("length", out var length) ? length.GetInt32() : text.Length);
    }

    private static bool Overlaps(GesHighlightDiagnostic diagnostic, GesHighlightSpan span, int length)
    {
        var start = Math.Min(diagnostic.Start, Math.Max(length - 1, 0));
        var end = Math.Max(diagnostic.Start + diagnostic.Length, start + 1);
        return start < span.Start + span.Length && span.Start < end;
    }

    private static GesHighlightSpan[] Expand(IReadOnlyList<GesHighlightSpan> spans, int length)
    {
        var units = new GesHighlightSpan[length];
        var cursor = 0;
        foreach (var span in spans)
        {
            Assert.AreEqual(cursor, span.Start);
            Assert.IsGreaterThan(0, span.Length);
            for (var i = 0; i < span.Length; i++) units[cursor++] = span;
        }
        Assert.AreEqual(length, cursor);
        return units;
    }
}
