// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Sensed.Model;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/sensed.gess, the model message of the message benchmark
// (GesSensedMessageBenchmarkTests), whose generated message passes the contact as a lazy Record, and the hand-written eager
// Record and external value that benchmark compares it with: scripts read the same field values from all of them.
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
            // An ordinary Record of the contact reads the same record.
            Assert.AreEqual(sensed, Model.Sensed.FromMessage(GesSensedMessageBenchmarkTests.EagerMessage("radar", contact)));
        }
    }

    // The generated message passes the contact as a lazy Record over a snapshot: changing the model afterwards changes
    // neither the message nor the record read back, which is a new record of the snapshot's fields.
    [TestMethod]
    public void TheGeneratedMessageHoldsASnapshot()
    {
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            var sensed = new Model.Sensed("radar", contact);
            var expected = Model.SensorContact.FromGesValue(contact.ToGesValue());
            var message = sensed.ToMessage();
            Assert.IsNotNull(message.Arguments.ValueAt(1).RecordSource);
            contact.Time += 1;
            contact.Label = "changed";
            var read = Model.Sensed.FromMessage(message);
            Assert.AreEqual(expected, read.Contact);
            Assert.AreNotSame(contact, read.Contact);
            Assert.AreNotSame(read.Contact, Model.Sensed.FromMessage(message).Contact);
            Assert.AreEqual(expected.ToGesValue(), message.Arguments.ValueAt(1));
        }
    }

    // Every field a script reads, of every contact: the eager Record, the generated lazy Record and the external value give
    // equal values.
    [TestMethod]
    public void ScriptsReadTheSameFieldsFromEveryForm()
    {
        var fields = string.Join(", ", GesSensedMessageBenchmarkTests.FieldNames.Select(name => $"{name}: contact.{name}"));
        var program = new GesProgramBuilder().AddScript($"module main\non Sensed(part, contact) {{ emit Out(sender: part, {fields}) }}").Compile();
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            var eager = Run(program, GesSensedMessageBenchmarkTests.EagerMessage("radar", contact));
            var generated = Run(program, new Model.Sensed("radar", contact).ToMessage());
            var external = Run(program, GesSensedMessageBenchmarkTests.ExternalMessage("radar", contact));
            Assert.AreEqual(eager, generated);
            Assert.AreEqual(eager, external);
            Assert.AreEqual(contact.Bearing, eager.Arguments.GetAsNumber(5));
        }
    }

    // The generated lazy contact is the eager Record of the same fields: equal, with the same hash, text and JSON.
    [TestMethod]
    public void TheGeneratedContactIsTheEagerRecord()
    {
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            var eager = GesSensedMessageBenchmarkTests.EagerMessage("radar", contact).Arguments.ValueAt(1);
            var lazy = new Model.Sensed("radar", contact).ToMessage().Arguments.ValueAt(1);
            Assert.IsNotNull(lazy.RecordSource);
            Assert.IsNull(eager.RecordSource);
            Assert.AreEqual(eager.Length, lazy.Length);
            Assert.AreEqual(eager.GetHashCode(), lazy.GetHashCode());
            Assert.IsTrue(eager.Equals(lazy));
            Assert.AreEqual(eager.ToString(), lazy.ToString());
            Assert.AreEqual(eager.ToJson(), lazy.ToJson());
        }
    }

    // The generated message, the hand-written message bound to a held signature and the eager message are one message: equal,
    // with the same hash, text and JSON.
    [TestMethod]
    public void TheGeneratedMessageIsTheEagerMessage()
    {
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            var eager = GesSensedMessageBenchmarkTests.EagerMessage("radar", contact);
            foreach (var message in new[] { new Model.Sensed("radar", contact).ToMessage(), GesSensedMessageBenchmarkTests.PreparedMessage("radar", contact) })
            {
                Assert.IsNotNull(message.Arguments.ValueAt(1).RecordSource);
                Assert.AreEqual(eager, message);
                Assert.AreEqual(eager.GetHashCode(), message.GetHashCode());
                Assert.AreEqual(eager.ToString(), message.ToString());
                Assert.AreEqual(eager.ToJson(), message.ToJson());
            }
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
