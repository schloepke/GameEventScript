// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Tests.Native.Compiler;

// The printed text of a store is a recommendation that only its round trip makes normative, so the Markdown corpus checks
// that printed stores load back; these tests pin the bare names a schema-typed store prints (specs/Documents.md#printing).
[TestClass]
public sealed class GesStoreNamesTests
{
    private const string Schemas = """
        schema :GeneratorState as { level: :Percentage, mode: :Tag(#eco, #boost) }
        handle @Generator of :GeneratorState with id :Number integer between 0 and 7
        message SetLevel(level: :Percentage)
        message Stop()
        messages GeneratorActions as (SetLevel, Stop)
        messages Halt as (Stop)
        schema :ViewState as {
          source: :Type handle
          actions: :HandlerSet optional
          label: :Text max 32 optional
          body: :Node optional
          nodes: :List(:Node) max 4 optional
          next: @View optional
        }
        schema :Node as {
          path: :Text max 64 path in source optional
          send: :Handler in actions optional
        }
        handle @View of :ViewState with id :Text max 32
        """;

    private static GesHandleType ViewType => GesSchemaSet.Parse([new GesSchemaSource("views.gess", Schemas)]).HandleType("View");

    [TestMethod]
    public void SchemaTypedStoresPrintBareNamesThatLoadBack()
    {
        var host = Start();
        var loaded = Load(host, """
            :Store(@View)
            main: [source: @Generator, actions: GeneratorActions, label: 'level', body: [path: level, send: SetLevel(level)], nodes: [[path: mode, send: Stop()]], next: @other]
            other: [source: :Type(@Generator), actions: :HandlerSet(Stop()), label: 'mode']
            plain: [source: :Type(@View), actions: :HandlerSet(Stop(), SetLevel(level)), body: [path: 'next']]
            """);
        Assert.AreEqual(GesTransactionReason.None, loaded.Reason);
        var printed = host.PrintStores();
        // Types, handlers, declared message sets and anchored Text print bare, also in nested records, which print as Maps; a
        // handler set no message set declares and a Text without an anchor keep their explicit forms.
        Assert.AreEqual("""
            :Store(@View)
            main: [
              actions: GeneratorActions
              body: [path: level, send: SetLevel(level)]
              label: "level"
              next: @View:other
              nodes: [[path: mode, send: Stop()]]
              source: @Generator
            ]
            other: [actions: Halt, label: "mode", source: @Generator]
            plain: [actions: :HandlerSet(Stop(), SetLevel(level)), body: [path: next], source: @View]

            """.Replace("\r\n", "\n"), printed);
        Assert.IsTrue(host.LoadStores(printed).IsCommitted);
        Assert.AreEqual(printed, host.PrintStores());
    }

    [TestMethod]
    public void AReferenceWhereOnlyATypeFitsNamesTheType()
    {
        var host = Start();
        // `@Generator` is the type under `source`, a reference under `next`, where `@Generator` names no entry.
        Assert.AreEqual(GesTransactionReason.None, Load(host, ":Store(@View)\nGenerator: [source: @Generator, next: @Generator]\n").Reason);
        var missing = Assert.ThrowsExactly<GesStoreException>(() => host.LoadStores(":Store(@View)\na: [source: @Generator, next: @missing]\n"));
        Assert.AreEqual("store.unknownReference", missing.Diagnostics.Single().Code);
        var unknown = Assert.ThrowsExactly<GesStoreException>(() => host.LoadStores(":Store(@View)\na: [source: @Missing]\n")).Diagnostics.Single();
        Assert.AreEqual(("document.unknownName", 2, 13), (unknown.Code, unknown.Location.Line, unknown.Location.Column));
    }

    private static GesStoreLoadResult Load(GameEventScriptHost host, string document)
    {
        try
        {
            return host.LoadStores(document);
        }
        catch (GesStoreException exception)
        {
            throw new AssertFailedException(string.Join("; ", exception.Diagnostics.Select(item => $"{item.Code} {item.Location.Line}:{item.Location.Column} {item.Message}")));
        }
    }

    private static GameEventScriptHost Start()
    {
        var program = new GesProgramBuilder().WithHandleTypes([ViewType], GesHandleAccess.Writable).AddScript("on Read(view as @View) { }").Compile();
        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(ViewType).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return host;
    }
}
