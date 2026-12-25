// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Tests.Native.Compiler;

// Chains as long as a store may have entries or files are read on a small stack: entries that pin each other and files that
// import each other stand in a list of the reading, not on the native stack. Mirrors the Swift tests (StoreChainTests).
[TestClass]
public sealed class GesStoreChainTests
{
    private const int StackBytes = 512 * 1024;

    // The longest chain a store file holds: 65,536 items, two for an entry with a pin and one for the last entry.
    private const int Entries = 32768;
    private const int Files = 5000;

    private static readonly GesHandleType Type = GesSchemaSet.Parse("""
        schema :Link as { next: @Link~ optional }
        handle @Link of :Link with id :Text max 16 versioned by hash(#ges)
        """).HandleTypes[0];

    [TestMethod]
    public void TheLongestPinChainIsReadInBothOrders()
    {
        var forwards = Chain(Entries, backwards: false, "[:]");
        var backwards = Chain(Entries, backwards: true, "[:]");
        OnSmallStack(() =>
        {
            var first = Read(forwards);
            var second = Read(backwards);
            Assert.HasCount(Entries, first.Entries);
            for (var index = 0; index < Entries; index++)
            {
                Assert.AreEqual(first.Entries[index].Handle, second.Entries[index].Handle);
                Assert.AreEqual(first.Entries[index].Value, second.Entries[index].Value);
            }

            // Every pin holds the content hash of the entry it names.
            for (var index = 0; index + 1 < Entries; index++)
                Assert.AreEqual(first[Id(index + 1)]!.Handle, first[Id(index)]!.Value.AsMap()!.Get("next")?.Handle);
        });
        Assert.AreEqual("document.limitExceeded", Error(Chain(Entries + 1, backwards: false, "[:]")).Code);
    }

    [TestMethod]
    public void AHostLoadsTheLongestPinChain()
    {
        var forwards = Chain(Entries, backwards: false, "[:]");
        var backwards = Chain(Entries, backwards: true, "[:]");
        OnSmallStack(() =>
        {
            var first = GameEventScriptHost.CreateBuilder().WithHandleStorage(Type).Build();
            var second = GameEventScriptHost.CreateBuilder().WithHandleStorage(Type).Build();
            Assert.IsTrue(first.LoadStores(forwards).IsCommitted);
            Assert.IsTrue(second.LoadStores(backwards).IsCommitted);
            Assert.AreEqual(first.PrintStores(), second.PrintStores());
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AFailureAtTheEndOfAPinChainIsTheOnlyError(bool backwards)
    {
        // A cycle is found where the walk from the first entry of the document meets it again.
        var cycle = Chain(Entries - 1, backwards, $"[next: @{Id(0)}~]");
        var broken = Chain(Entries - 1, backwards, "[next: @missing~]");
        OnSmallStack(() =>
        {
            var closing = Error(cycle);
            Assert.AreEqual(GesStoreException.DependencyCycle, closing.Code);
            Assert.AreEqual(backwards ? 3 : Entries, closing.Location.Line);
            var unknown = Error(broken);
            Assert.AreEqual(GesStoreException.UnknownReference, unknown.Code);
            Assert.AreEqual(backwards ? 2 : Entries, unknown.Location.Line);
        });
    }

    [TestMethod]
    public void ALongImportChainIsRead()
    {
        OnSmallStack(() =>
        {
            var store = GesStore.Read(Type, [new GesStoreRoot("r", "f0")], new Imports(last: null));
            Assert.HasCount(Files, store.Entries);
            Assert.AreEqual(store[Id(1)]!.Handle, store[Id(0)]!.Value.AsMap()!.Get("next")?.Handle);
            var error = Assert.ThrowsExactly<GesStoreException>(() => GesStore.Read(Type, [new GesStoreRoot("r", "f0")], new Imports(last: "f0")));
            Assert.HasCount(1, error.Diagnostics);
            Assert.AreEqual(GesStoreException.ImportCycle, error.Diagnostics[0].Code);
            Assert.AreEqual($"f{Files - 1}", error.Diagnostics[0].Location.SourceName);
        });
    }

    private static string Id(int number) => "k" + number.ToString("D5", CultureInfo.InvariantCulture);

    private static string Chain(int count, bool backwards, string last)
    {
        var text = new StringBuilder(":Store(@Link)\n");
        for (var place = 0; place < count; place++)
        {
            var number = backwards ? count - 1 - place : place;
            text.Append(Id(number)).Append(": ").Append(number + 1 < count ? $"[next: @{Id(number + 1)}~]" : last).Append('\n');
        }

        return text.ToString();
    }

    private static GesStore Read(string text) => GesStore.Read(Type, [new GesStoreRoot("r", "a")], new Text(text));

    private static GesStoreDiagnostic Error(string text)
    {
        var diagnostics = Assert.ThrowsExactly<GesStoreException>(() => Read(text)).Diagnostics;
        Assert.HasCount(1, diagnostics);
        return diagnostics[0];
    }

    private static void OnSmallStack(Action work)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                work();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, StackBytes);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new AssertFailedException(failure.Message, failure);
    }

    private sealed class Text(string text) : IGesStoreFiles
    {
        public string? Read(string root, string path) => text;
    }

    // Each file imports the next one and pins its entry; the last one imports `last`.
    private sealed class Imports(string? last) : IGesStoreFiles
    {
        public string? Read(string root, string path)
        {
            var number = int.Parse(path.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
            if (number + 1 < Files) return $":Store(@Link)\nimport 'f{number + 1}'\n{Id(number)}: [next: @{Id(number + 1)}~]\n";
            return $":Store(@Link)\n{(last is null ? "" : $"import '{last}'\n")}{Id(number)}: [:]\n";
        }
    }
}
