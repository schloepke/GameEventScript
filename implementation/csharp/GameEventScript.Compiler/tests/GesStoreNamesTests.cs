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

    private static GesSchemaSet Set => GesSchemaSet.Parse([new GesSchemaSource("views.gess", Schemas)]);

    private static GesHandleType ViewType => Set.HandleType("View");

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

    [TestMethod]
    public void StoresPrintWithoutAHostAsTheHostPrintsThem()
    {
        // One schema set gives the host and the stores the same types.
        var set = GesSchemaSet.Parse([new GesSchemaSource("views.gess", Schemas)]);
        var view = set.HandleType("View");
        var generator = set.HandleType("Generator");
        var program = new GesProgramBuilder().ImportHandles(set, GesHandleAccess.Writable, "View").AddScript("on Read(view as @View) { }").Compile();
        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(view).WithHandleStorage(generator).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        Assert.AreEqual(GesTransactionReason.None, Load(host, """
            :Store(@Generator, @View)
            @Generator {
              3: [level: 40%, mode: #boost]
              1: [level: 0%, mode: #eco]
            }
            @View {
              main: [source: @Generator, actions: GeneratorActions, body: [path: level, send: SetLevel(level)], next: @other]
              other: [source: :Type(@Generator), actions: :HandlerSet(Stop()), label: 'mode']
            }
            """).Reason);
        var printed = host.PrintStores();
        var single = host.PrintStores(["View"]);

        // Read back and printed without a host, one type or several, the text is the host's.
        var files = new Files(("all", "all.gesd", printed), ("views", "views.gesd", single));
        var read = GesStore.Read([generator, view], [new GesStoreRoot("all", "all.gesd")], files);
        Assert.AreEqual(printed, GesStore.Print(read));
        Assert.AreEqual(single, GesStore.Read(view, [new GesStoreRoot("views", "views.gesd")], files).Print());
        Assert.AreEqual(single, read[1].Print());
        Assert.AreEqual(host.PrintStores(["View", "Generator"]), GesStore.Print([read[1], read[0]]));
        Assert.AreEqual("", GesStore.Print([]));

        // Stores created from handles and states print the same, in any entry order; a type without entries has no section.
        var created = read.Select(store => GesStore.Create(store.Type, store.Enumerate(null)!.Reverse())).ToArray();
        Assert.AreEqual(printed, GesStore.Print(created));
        CollectionAssert.AreEqual(read[1].Entries.Select(entry => (entry.Id, entry.Handle)).ToArray(), created[1].Entries.Select(entry => (entry.Id, entry.Handle)).ToArray());
        StringAssert.StartsWith(GesStore.Print([GesStore.Create(generator, []), created[1]]), ":Store(@Generator, @View)\n@View {\n  main: [\n");
        Assert.AreEqual(":Store(@View)\n", GesStore.Create(view, []).Print());

        // The format applies as in a document.
        StringAssert.StartsWith(GesStore.Print(created, new GesDocumentFormat { Indentation = 4 }), ":Store(@Generator, @View)\n@Generator {\n    1: [level: 0%, mode: #eco]\n");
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
        var program = new GesProgramBuilder().ImportHandles(Set, GesHandleAccess.Writable, "View").AddScript("on Read(view as @View) { }").Compile();
        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(ViewType).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return host;
    }

    private sealed class Files(params (string Root, string Path, string Text)[] files) : IGesStoreFiles
    {
        public string? Read(string root, string path)
        {
            foreach (var file in files)
                if (file.Root == root && file.Path == path) return file.Text;
            return null;
        }
    }
}
