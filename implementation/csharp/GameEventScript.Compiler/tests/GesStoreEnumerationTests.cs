// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// The lifetime of a resolver's enumeration (specs/HostRuntime.md#stores), which the Markdown transport cannot observe: the
// host disposes the enumerator when it completes, fails, the read ends early or the invocation ends, and reads of the
// same store share one running enumeration.
[TestClass]
public sealed class GesStoreEnumerationTests
{
    private const string Schemas = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("targets.gess", Schemas)]);

    private static readonly IReadOnlyList<GesHandleType> HandleTypes = Set.HandleTypes;

    [TestMethod]
    public void ACompleteEnumerationIsDisposedAndAnsweredOnce()
    {
        var source = new Entries(3);
        var (host, seen, codes) = Start("on Go { for target in @Target[:values] { emit Out(value: target.label) }\n  emit Out(value: @Target[:count]) }", source);

        Run(host);

        CollectionAssert.AreEqual(new[] { "T1", "T2", "T3", "3" }, seen);
        Assert.IsEmpty(codes);
        Assert.AreEqual(1, source.Enumerations);
        Assert.AreEqual(1, source.Disposed);
        Assert.AreEqual(0, source.Listings);
    }

    [TestMethod]
    public void AnEarlyEndDisposesTheEnumeration()
    {
        var source = new Entries(3);
        var (host, seen, _) = Start("on Go { let hit be @Target[:values][:first c where c.label = 'T2']\n  emit Out(value: hit.label) }", source);

        Run(host);

        CollectionAssert.AreEqual(new[] { "T2" }, seen);
        Assert.AreEqual(2, source.Taken);
        Assert.AreEqual(1, source.Disposed);
    }

    [TestMethod]
    public void AThrowingEnumerationFailsTheHandlerAndIsDisposed()
    {
        var source = new Entries(3) { ThrowAt = 2 };
        var (host, seen, codes) = Start("on Go { for target in @Target[:values] { emit Out(value: target.label) } }", source);

        Run(host);

        CollectionAssert.AreEqual(new[] { "T1" }, seen);
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeHandleResolveFailed }, codes);
        Assert.AreEqual(1, source.Disposed);
    }

    [TestMethod]
    public void AnEntryOutOfKeyOrderFailsTheHandlerAndIsDisposed()
    {
        var source = new Entries(3) { Reversed = true };
        var (host, seen, codes) = Start("on Go { for target in @Target[:values] { emit Out(value: target.label) } }", source);

        Run(host);

        CollectionAssert.AreEqual(new[] { "T3" }, seen);
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeHandleResolveFailed }, codes);
        Assert.AreEqual(1, source.Disposed);
    }

    [TestMethod]
    public void NestedReadsShareTheRunningEnumeration()
    {
        var source = new Entries(3);
        var (host, seen, codes) = Start("""
            on Go {
              for target in @Target[:values] {
                for key in @Target[:keys] { emit Out(value: target.label, key: key) }
                emit Out(value: @Target[:count])
              }
            }
            """, source);

        Run(host);

        Assert.IsEmpty(codes);
        Assert.HasCount(12, seen);
        Assert.AreEqual(1, source.Enumerations);
        Assert.AreEqual(3, source.Taken);
        Assert.AreEqual(0, source.Listings);
        Assert.AreEqual(1, source.Disposed);
    }

    [TestMethod]
    public void AFaultInTheLoopBodyDisposesTheRunningEnumeration()
    {
        var source = new Entries(3);
        var (host, seen, codes) = Start("on Go(other as @Target) { for target in @Target[:values] { emit Out(value: other.label) } }", source);

        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Go", [new("other", GesValue.GesHandle(Target(99)))])));
        host.RunToCompletion();

        Assert.IsEmpty(seen);
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeHandleResolveFailed }, codes);
        Assert.AreEqual(1, source.Disposed);
    }

    [TestMethod]
    public void ACommitDuringAReadEndsTheEnumerationAndFailsTheReader()
    {
        var source = new Entries(3);
        var (host, seen, codes) = Start("on Go { for target in @Target[:values] { emit Out(value: target.label) } }", source);
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Go", [])));
        for (var frame = 0; frame < 1000 && source.Taken == 0; frame++) host.ExecuteFrame(1);
        Assert.AreEqual(1, source.Taken);

        // No public path commits while a handler is paused; the VM hook stands in for a commit to the type.
        host.VirtualMachine!.ForgetHandleState(Target(1), -1, false);
        Assert.AreEqual(1, source.Disposed);
        host.RunToCompletion();

        CollectionAssert.AreEqual(new[] { "T1" }, seen);
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeHandleResolveFailed }, codes);
        Assert.AreEqual(1, source.Taken);
        Assert.AreEqual(1, source.Enumerations);
    }

    private static (GameEventScriptHost Host, List<string> Seen, List<string> Codes) Start(string script, Entries source)
    {
        var program = new GesProgramBuilder().ImportHandles(Set).AddScript("module main\n" + script).Compile();
        var observer = new Errors();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(HandleTypes[0], source).WithRuntimeObserver(observer).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var seen = new List<string>();
        var handler = new SeenHandler(seen);
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), handler);
        host.Subscribe(GesMessageSignature.Create("Out", ["value", "key"]), handler);
        return (host, seen, observer.Codes);
    }

    private static void Run(GameEventScriptHost host)
    {
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Go", [])));
        host.RunToCompletion();
    }

    private static GesHandle Target(long id) => GesHandle.Create("Target", GesValue.GesInteger(id));

    // Targets 1 to `count` labelled T1, T2, …; it resolves no single object, so every state comes from the enumeration.
    private sealed class Entries(int count) : IGesHandleResolver
    {
        public int ThrowAt { get; init; }

        public bool Reversed { get; init; }

        public int Enumerations { get; private set; }

        public int Listings { get; private set; }

        public int Taken { get; private set; }

        public int Disposed { get; private set; }

        public void Resolve(GesHandleResolveCall call) => throw new InvalidOperationException("The source reads no single object.");

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root)
        {
            Listings++;
            return [.. Enumerable.Range(1, count).Select(id => Target(id))];
        }

        public IEnumerable<(GesHandle Handle, GesValue State)>? Enumerate(GesHandle? root)
        {
            Enumerations++;
            return Run();
        }

        private IEnumerable<(GesHandle Handle, GesValue State)> Run()
        {
            try
            {
                for (var index = 1; index <= count; index++)
                {
                    var id = Reversed ? count + 1 - index : index;
                    if (index == ThrowAt) throw new InvalidOperationException("The source went offline.");
                    Taken++;
                    yield return (Target(id), GesValue.GesRecord("Contact", ("label", GesValue.GesText("T" + id)), ("strength", GesValue.GesInteger(id))));
                }
            }
            finally
            {
                Disposed++;
            }
        }
    }

    private sealed class Errors : IGesRuntimeObserver
    {
        public List<string> Codes { get; } = [];

        public void RuntimeError(GesDiagnostic diagnostic) => Codes.Add(diagnostic.Code);
    }

    private sealed class SeenHandler(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context)
        {
            var text = "";
            for (var index = 0; index < message.Arguments.Count; index++) text += message.Arguments.GetAsText(index);
            seen.Add(text);
        }
    }
}
