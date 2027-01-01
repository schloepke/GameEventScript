// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.CSharpBridge;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.RuntimeConsumer;

internal static class Program
{
    private static int Main(string[] arguments)
    {
        if (arguments.Length != 1) throw new ArgumentException("Supply the precompiled .gesb fixture path.");
        AssertRuntimeOnly();
        var bytes = File.ReadAllBytes(arguments[0]);
        var program = GameEventScriptProgram.Read(bytes);
        if (!bytes.AsSpan().SequenceEqual(program.Encode())) throw new InvalidOperationException("The Program codec changed the fixture bytes.");
        var host = GameEventScriptHost.CreateBuilder().WithRandomSeed(1).Build();
        long? result = null;
        host.Subscribe("Done", ["result"], (message, _) => result = message.Arguments.GetAsInteger("result"));
        host.Load(program);
        if (host.Start().State != GesStartState.Ready) throw new InvalidOperationException("Host startup failed.");
        if (!host.Receive(GesBridgeMessage.Create("Start", ("value", GesValue.GesText("41"))))) throw new InvalidOperationException("The host rejected the input message.");
        if (host.RunToCompletion().State != GesExecutionState.Completed || result != 42) throw new InvalidOperationException("The runtime/bridge pipeline did not produce 42.");
        ValidateScript();
        AssertRuntimeOnly();
        Console.WriteLine("Runtime and CSharpBridge loaded and executed .gesb without a compiler and checked a script.");
        return 0;
    }

    private static void ValidateScript()
    {
        const string source = "import inbound Hit from game\non Hit(a) { emit Out(value: b) }\non Hti(a) {}\n";
        var schemas = GesSchemaSet.Parse(new GesSchemaSource("game.gess", "module game\nmessage Hit(a: :Number)\nmessage Out(value: :Number)\n"));
        var validation = new GesScriptValidator().WithSchemas(schemas).WithImports("outbound Out from game").AddScript(source, "main.ges").Validate();
        var found = string.Join(" ", new GesSyntaxHighlighter().Highlight(validation, "main.ges").Diagnostics.Select(finding => $"{finding.Severity} {finding.Code} {finding.Start}"));
        if (found != "Error validate.unresolvedVariable 57 Warning validate.unreachableHandler 62") throw new InvalidOperationException($"The validation found: {found}");
    }

    private static void AssertRuntimeOnly()
    {
        foreach (var forbidden in new[] { "GameEventScript.Compiler", "GameEventScript.Conformance" })
        {
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, forbidden + ".dll"))) throw new InvalidOperationException($"Runtime distribution unexpectedly includes {forbidden}.");
            if (AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == forbidden)) throw new InvalidOperationException($"Runtime process unexpectedly loaded {forbidden}.");
            var dependencies = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "GameEventScript.RuntimeConsumer.deps.json"));
            if (dependencies.Contains(forbidden, StringComparison.Ordinal)) throw new InvalidOperationException($"Runtime dependency manifest unexpectedly includes {forbidden}.");
        }
    }
}
