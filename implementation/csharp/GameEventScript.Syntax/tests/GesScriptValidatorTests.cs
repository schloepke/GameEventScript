// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Tests;

// A validation where no compiler is loaded. That it finds what the compiler finds is checked for every case of the corpus by the adapter.
[TestClass]
public sealed class GesScriptValidatorTests
{
    private const string Schema = "module game\nmessage Hit(a: :Number)\nmessage Out(value: :Number)\nhandle @Ship of :Hull with id :Text max 8 versioned by revision\nschema :Hull as { points: :Number }\n";

    private static GesScriptValidator Validator(string source, string[]? open = null) => new GesScriptValidator().WithSchemas(GesSchemaSet.Parse(Schema), open).AddScript(source, "main.ges");

    private static string Codes(GesScriptValidator validator)
        => string.Join(", ", validator.Validate().Diagnostics.Select(finding => $"{finding.Severity} {finding.Code} {finding.SourceLocation?.SourceName} {finding.SourceLocation?.Line}"));

    [TestMethod]
    public void AScriptIsCheckedWithItsSchemas()
    {
        const string source = "import inbound Hit from game\nimport outbound Out from game\non Hit(a) { emit Out(value: a) }\n";
        var validation = Validator(source).Validate();
        Assert.IsFalse(validation.HasErrors);
        Assert.IsEmpty(validation.Diagnostics);
        CollectionAssert.AreEqual(new[] { "Hit", "Out" }, validation.Imports.Inbound.Concat(validation.Imports.Outbound).Select(message => message.Signature.Name).ToArray());
        Assert.AreEqual("Error validate.importNotOpen main.ges 1, Error validate.importNotOpen main.ges 2", Codes(Validator(source, [])));
    }

    [TestMethod]
    public void TheSettingsOfTheHostCount()
    {
        const string source = "on Hti(a as @Ship) { transaction { set a.points to 1 } }\n";
        Assert.AreEqual("Warning validate.unreachableHandler main.ges 1", Codes(Validator(source).WithImports("@Ship")));
        Assert.AreEqual("Error validate.unreachableHandler main.ges 1, Error validate.invalidVerb main.ges 1",
            Codes(Validator(source).WithImports("@Ship").WithMessageStrictness(GesMessageStrictness.Error).WithHandleAccess(GesHandleAccess.ReadOnly, "Ship")));
        Assert.AreEqual("Error validate.unknownImport imports 1", Codes(Validator("on Go() {}").WithMessageStrictness(GesMessageStrictness.Off).WithImports(":Missing from game")));
    }

    // Constant dates and offsets are judged without the runtime.
    [TestMethod]
    [DataRow(":Date(2026, 1 + 11, 1)", true)]
    [DataRow(":Date(2026, 1 + 12, 1)", false)]
    [DataRow(":Time(:Instant(0, offset: 'Z'), offset: 'Z')", false)]
    [DataRow(":DateTime(:Instant(epochMilliseconds: 0), offset: '+02:00')", true)]
    [DataRow(":DateTime(:Instant(epochMilliseconds: 0), offset: '+25:00')", false)]
    [DataRow("'2026-02-30' as :Date", false)]
    public void ConstantDatesAreJudged(string expression, bool isValid)
        => Assert.AreEqual(isValid, !new GesScriptValidator().AddScript($"on Go() {{ let x be {expression} }}").Validate().HasErrors, expression);

    // The binder and the validator recurse as deep as the source may nest.
    [TestMethod]
    public void SourcesAtTheNestingLimitAreCheckedOnASmallStack()
    {
        var chain = new StringBuilder("function c0() be true\n");
        for (var index = 1; index < 5000; index++) chain.Append($"function c{index}() be c{index - 1}()\n");
        chain.Append("predicate check() be c4999()\non Go() { let value be c4999() }\n");
        string[] sources =
        [
            "function f(_ x) be x\non Start(a) {\n" + Repeated("if a > 1 {\n", 31) + "emit Out(" + Repeated("f(", 30) + "a" + Repeated(")", 30) + ")\n" + Repeated("}\n", 31) + "}",
            "on Start() { emit Out(" + Repeated(":Vector(x: ", 30) + "1" + Repeated(", y: 1)", 30) + ") }",
            "on Start(a) { emit Out(" + string.Concat(Enumerable.Range(0, 30).Select(index => $"a[:select x{index} => ")) + "1" + Repeated("]", 30) + ") }",
            "on Start(a) {\n" + Repeated("if a > 1 {\n", 32) + "emit Out(a)\n" + Repeated("}\n", 32) + "}",
            chain.ToString()
        ];
        GesDiagnostic[][]? found = null;
        var thread = new Thread(() => found = sources.Select(source => new GesScriptValidator().WithMessageStrictness(GesMessageStrictness.Off).AddScript(source).Validate().Diagnostics.ToArray()).ToArray(), 512 * 1024);
        thread.Start();
        thread.Join();
        foreach (var diagnostics in found!) Assert.IsEmpty(diagnostics, Array.IndexOf(found, diagnostics) + string.Concat(diagnostics.Select(finding => " " + finding.Code)));
    }

    private static string Repeated(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    [TestMethod]
    public void InvalidArgumentsAreRefused()
    {
        var validator = new GesScriptValidator();
        Assert.ThrowsExactly<ArgumentNullException>(() => validator.AddScript(null!));
        Assert.ThrowsExactly<ArgumentException>(() => validator.AddScript("\ud800"));
        Assert.ThrowsExactly<ArgumentNullException>(() => validator.WithSchemas(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => validator.WithImports(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => validator.WithHandleAccess(GesHandleAccess.Writable, "Ship", null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => validator.WithEnumerableHandleTypes(null!));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => validator.WithMessageStrictness((GesMessageStrictness)7));
        Assert.IsFalse(validator.Validate().HasErrors);
    }
}
