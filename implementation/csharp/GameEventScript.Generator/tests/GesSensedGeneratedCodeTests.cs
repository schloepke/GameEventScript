// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Sensed.Model;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/sensed.gess, the model message of the message benchmark
// (GesSensedMessageBenchmarkTests), and the hand-written external value that benchmark compares it with: scripts read the
// same field values from both.
[TestClass]
public sealed class GesSensedGeneratedCodeTests
{
    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "sensed.gess");
        var set = GesSchemaSet.Parse(new GesSchemaSource("sensed.gess", File.ReadAllText(fixture)));
        var model = GesSchemaGenerator.ModelRoots(set, "sensed");
        GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space) => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true };
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "SensedModel.g.cs")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Sensed.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "SensedModel.swift")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.Swift, "SensedModel")));
        Assert.AreEqual(Model.SensorContact.SchemaHash, set.Schema("SensorContact").Hash);
    }

    [TestMethod]
    public void TheMessageRoundTrips()
    {
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            var sensed = new Model.Sensed("radar", contact);
            Assert.AreEqual(sensed, Model.Sensed.FromMessage(sensed.ToMessage()));
        }
    }

    // Every field a script reads, of every contact: the eager Record and the external value give equal values.
    [TestMethod]
    public void ScriptsReadTheSameFieldsFromEveryForm()
    {
        var fields = string.Join(", ", GesSensedMessageBenchmarkTests.FieldNames.Select(name => $"{name}: contact.{name}"));
        var program = new GesProgramBuilder().AddScript($"module main\non Sensed(part, contact) {{ emit Out(sender: part, {fields}) }}").Compile();
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            var eager = Run(program, new Model.Sensed("radar", contact).ToMessage());
            var lazy = Run(program, GesSensedMessageBenchmarkTests.LazyMessage("radar", contact));
            var external = Run(program, GesSensedMessageBenchmarkTests.ExternalMessage("radar", contact));
            Assert.AreEqual(eager, lazy);
            Assert.AreEqual(eager, external);
            Assert.AreEqual(contact.Bearing, eager.Arguments.GetAsNumber(5));
        }
    }

    // The lazy contact is the eager Record of the same fields: equal, with the same hash, text and JSON.
    [TestMethod]
    public void TheLazyContactIsTheEagerRecord()
    {
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            var eager = new Model.Sensed("radar", contact).ToMessage().Arguments.ValueAt(1);
            var lazy = GesSensedMessageBenchmarkTests.LazyMessage("radar", contact).Arguments.ValueAt(1);
            Assert.IsNotNull(lazy.RecordSource);
            Assert.IsNull(eager.RecordSource);
            Assert.AreEqual(eager.Length, lazy.Length);
            Assert.AreEqual(eager.GetHashCode(), lazy.GetHashCode());
            Assert.IsTrue(eager.Equals(lazy));
            Assert.AreEqual(eager.ToString(), lazy.ToString());
            Assert.AreEqual(eager.ToJson(), lazy.ToJson());
        }
    }

    // The message bound to a held signature is the message the generated toMessage() builds: equal, with the same hash, text
    // and JSON.
    [TestMethod]
    public void ThePreparedMessageIsTheGeneratedMessage()
    {
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            var eager = new Model.Sensed("radar", contact).ToMessage();
            var prepared = GesSensedMessageBenchmarkTests.PreparedMessage("radar", contact);
            Assert.IsNotNull(prepared.Arguments.ValueAt(1).RecordSource);
            Assert.AreEqual(eager, prepared);
            Assert.AreEqual(eager.GetHashCode(), prepared.GetHashCode());
            Assert.AreEqual(eager.ToString(), prepared.ToString());
            Assert.AreEqual(eager.ToJson(), prepared.ToJson());
        }
    }

    private static GameEventScriptMessage Run(GameEventScriptProgram program, GameEventScriptMessage message)
    {
        var host = GameEventScriptHost.CreateBuilder().Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var output = new Out();
        host.Subscribe(GesMessageSignature.Create("Out", ["sender", .. GesSensedMessageBenchmarkTests.FieldNames]), output);
        host.Receive(message);
        host.RunToCompletion();
        return output.Message ?? throw new AssertFailedException("The handler sent nothing.");
    }

    private sealed class Out : IGesNativeMessageHandler
    {
        public GameEventScriptMessage? Message { get; private set; }

        public void Handle(GameEventScriptMessage message, GesContext context) => Message = message;
    }
}
