// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Tests.Schema;

// What reading a valid document costs: a union tries its alternatives without an exception, and the check and the normal form
// of a state build no texts of paths. The corpus owns what reading gives.
[TestClass]
public sealed class GesDocumentReadCostTests
{
    private const int Entries = 40;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse("""
        tags :Kind as (#column, #row, #label)
        schema :Node as {
          kind: :Kind block word
          text: :Text max 32 optional block value
          children: :List(:Node) max 8 depth 4 optional block body
          gap: :Number integer between 0 and 8 optional
          width: :Quantity(m) between 0m and 100m | :Percentage | :Tag(#fill) optional
          padding: :Number between 0 and 8 default 1
        }
        schema :Named as { name: :Text max 20 key, type: :Type }
        schema :Point2 as { x: :Number, y: :Number }
        schema :Circle as { center: :Point2, radius: :Number }
        schema :Frame as { low: :Point2, high: :Point2 }
        schema :Panel as {
          fields: :List(:Named) max 8
          shows: :List(:Text name in fields) max 8
          root: :Node
          shapes: :List(:Frame | :Circle | :Number | :Text max 20) max 8
          links: :Map(@Panel → :Circle | :Frame | :Nothing) max 4
          hint: :Text max 20 | :Nothing
          notes: :Text max 100 optional
          state: :Tag(#on, #off) default #on
        }
        handle @Panel of :Panel with id :Number integer between 0 and 999
        """);

    private static string Fields(int id)
        => $$"""
            fields: [[name: "title", type: :Text], [name: "count", type: :Number]]
            shows: [title, count, title]
            root: column gap: 2 {
              label "one", width: 3m
              row { label "two", width: 50%
                label "three", width: #fill }
              label
            }
            shapes: [[low: [x: 1, y: 2], high: [x: 3, y: 4]], [center: [x: 1, y: 2], radius: 3], {{id}}, "text"]
            links: [@Panel:{{(id + 1) % Entries}}: [low: [x: 1, y: 2], high: [x: 3, y: 4]], @Panel:{{id}}: nothing]
            hint: nothing
            """;

    private static readonly string Store = ":Store(@Panel)\n" + string.Concat(Repeated(id => $"{id}: [\n{Fields(id)}\n]\n"));
    private static readonly string Document = ":Schema(:Panel)\n" + Fields(1);

    private static IEnumerable<string> Repeated(Func<int, string> text)
    {
        for (var id = 0; id < Entries; id++) yield return text(id);
    }

    private sealed class Files : IGesStoreFiles
    {
        public string Read(string root, string path) => Store;
    }

    private static void ReadStore() => Assert.HasCount(Entries, GesStore.Read(Set.HandleType("Panel"), [new GesStoreRoot("main", "panels.gesd")], new Files()).Entries);

    private static void ReadDocument() => Assert.AreEqual("Panel", GesSchemaDocument.Read(Set, Document, "Panel").Schema);

    private static void CheckDocument() => Set.CheckDocument(Document);

    [TestMethod]
    public void AValidDocumentReadsWithoutAnException()
    {
        var thrown = new StringBuilder();
        var thread = Environment.CurrentManagedThreadId;
        void Note(object? sender, FirstChanceExceptionEventArgs arguments)
        {
            if (Environment.CurrentManagedThreadId == thread) thrown.AppendLine(arguments.Exception.GetType().Name + " " + arguments.Exception.Message);
        }

        AppDomain.CurrentDomain.FirstChanceException += Note;
        try
        {
            ReadStore();
            ReadDocument();
            CheckDocument();
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Note;
        }

        Assert.AreEqual("", thrown.ToString());
    }

    // The bounds leave about a third over what was measured when they were set.
    [TestMethod]
    [TestCategory("Allocation")]
    public void AValidDocumentStaysWithinItsBytes()
    {
        Within(3_500_000, ReadStore, nameof(ReadStore));
        Within(85_000, ReadDocument, nameof(ReadDocument));
        Within(75_000, CheckDocument, nameof(CheckDocument));
    }

    private static void Within(long bound, Action read, string name)
    {
        for (var round = 0; round < 3; round++) read();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 10; round++) read();
        var bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / 10;
        Console.WriteLine($"{name}: {bytes} bytes");
        Assert.IsLessThanOrEqualTo(bound, bytes, name);
    }
}
