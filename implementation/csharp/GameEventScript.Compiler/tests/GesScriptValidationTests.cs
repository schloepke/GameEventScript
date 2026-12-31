// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using GameEventScript.Api;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace GameEventScript.Tests;

// What only the API of a validation shows; the findings belong to the corpus.
[TestClass]
public sealed class GesScriptValidationTests
{
    private const string Faulty = "import inbound Hit from game\non Never(a) { emit Out(value: missing) }\non Go { emit Out(value: $missing) }\n";

    private static GesProgramBuilder Builder(string source)
        => new GesProgramBuilder().WithSchemas(GesSchemaSet.Parse("module game\nmessage Hit(a: :Number)\n")).AddScript(source, "main.ges");

    // A script, `open` or `imports` with any error gives a result; compiling it throws its errors only.
    [TestMethod]
    public void ValidateReportsInsteadOfThrowing()
    {
        foreach (var source in new[] { "", "on", "on A { emit", "\"", "import", "import :No", "\u0001", Faulty })
        {
            var builder = Builder(source).WithImports("import", "ges.no");
            var validation = builder.Validate();
            Assert.IsTrue(validation.HasErrors, source);
            var errors = validation.Diagnostics.Where(item => item.Severity == GesDiagnosticSeverity.Error).ToArray();
            CollectionAssert.AreEqual(errors, Assert.ThrowsExactly<GesCompileException>(() => builder.Compile(validation)).Diagnostics.ToArray());
        }

        Assert.IsFalse(new GesProgramBuilder().Validate().HasErrors);
    }

    // One list holds errors and warnings by position; the exception holds the errors, and the warnings remain after it.
    [TestMethod]
    public void AFailureKeepsItsWarnings()
    {
        var builder = Builder(Faulty);
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile());
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.ValidateUnresolvedVariable, GesDiagnosticCodes.ValidateUnresolvedConstant }, error.Diagnostics.Select(item => item.Code).ToArray());
        CollectionAssert.AreEqual(new[] { (GesDiagnosticCodes.ValidateUnreachableHandler, 2), (GesDiagnosticCodes.ValidateUndeliverableSend, 2), (GesDiagnosticCodes.ValidateUnreachableHandler, 3), (GesDiagnosticCodes.ValidateUndeliverableSend, 3) },
            builder.Warnings.Select(item => (item.Code, item.SourceLocation?.Line ?? 0)).ToArray());
        CollectionAssert.AreEqual(new[] { 2, 2, 2, 3, 3, 3 }, builder.Validate().Diagnostics.Select(item => item.SourceLocation?.Line ?? 0).ToArray());
        Assert.IsTrue(builder.Warnings.All(item => item.Severity == GesDiagnosticSeverity.Warning));
    }

    // A validation gives the bytes of Compile, also later and again, and belongs to its builder.
    [TestMethod]
    public void AValidationCompilesWhatItChecked()
    {
        var builder = Builder("on Go(a) { emit Out(value: a) }\n");
        var validation = builder.Validate();
        var expected = builder.Compile().Encode().ToArray();
        builder.AddScript("on Later { emit }\n", "later.ges");
        CollectionAssert.AreEqual(expected, builder.Compile(validation).Encode().ToArray());
        CollectionAssert.AreEqual(expected, builder.Compile(validation).Encode().ToArray());
        Assert.IsNull(builder.Compile(validation, new GesCompileOptions { DebugInfo = GesDebugInfoOptions.None }).SourceArchive);
        Assert.IsTrue(builder.Validate().HasErrors);
        Assert.ThrowsExactly<ArgumentException>(() => new GesProgramBuilder().Compile(validation));
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.Compile((GesScriptValidation)null!));
    }

    // The same sources give the same list, whatever order hash tables have.
    [TestMethod]
    public void RepeatedValidationsAgree()
    {
        var source = string.Concat(Enumerable.Range(0, 60).Select(index => $"on M{index}(a) {{ emit Out(value: f{index}(a), other: g{index}()) }}\nfunction f{index}(_ x) be f{(index + 1) % 60}(x)\n"));
        var first = Builder(source).Validate().Diagnostics.Select(item => item.ToString()).ToArray();
        for (var run = 0; run < 5; run++) CollectionAssert.AreEqual(first, Builder(source).Validate().Diagnostics.Select(item => item.ToString()).ToArray());
        Assert.HasCount(181, first);
    }
}
