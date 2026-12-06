// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// The schema types a program knows through its declared handle types serve as parameter hints, casts and tests like script
// records, with their fields known to the validator; they have no constructor (specs/Schemas.md#schema-types-in-scripts).
[TestClass]
public sealed class GesSchemaTypeHintTests
{
    private const string Schemas = """
        schema :SensorContact as {
          range: :Quantity(m) between 0m and 1000m step 1cm
          hostile: :Boolean
        }
        schema :Radar as { contacts: :List(:SensorContact) max 8 }
        schema :Ship as {
          speed: :Number integer between 0 and 100
          radar: :Radar
        }
        schema :Lonely as { value: :Number integer between 0 and 9 }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
        """;

    private const string Script = """
        module main
        on Seen(contact as :SensorContact) {
          if contact is :SensorContact { emit Out(value: contact.range as :Text) } else { emit Out(value: "nothing") }
        }
        on Probe(value) {
          let contact be value as :SensorContact
          emit Out(value: (value is :SensorContact) as :Text)
          emit Out(value: (contact is :SensorContact) as :Text)
        }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("ships.gess", Schemas)]);

    private static GesValue Contact(double range) => GesValue.GesRecord("SensorContact", ("range", GesValue.GesFloat(range, GesQuantityUnit.UnitMeter)), ("hostile", GesValue.GesBoolean(true)));

    [TestMethod]
    public void AHintReachableOnlyThroughAFieldPassesItsRecords()
        => CollectionAssert.AreEqual(new[] { "12.5m" }, Run("Seen", "contact", Contact(12.5)));

    [TestMethod]
    public void AHintTurnsAnotherSchemasRecordOrANumberIntoNothing()
    {
        CollectionAssert.AreEqual(new[] { "nothing" }, Run("Seen", "contact", GesValue.GesRecord("Radar", ("contacts", GesValue.GesList([])))));
        CollectionAssert.AreEqual(new[] { "nothing" }, Run("Seen", "contact", GesValue.GesInteger(3)));
    }

    [TestMethod]
    public void CastsAndTestsWorkAsForScriptRecords()
    {
        CollectionAssert.AreEqual(new[] { "true", "true" }, Run("Probe", "value", Contact(1)));
        CollectionAssert.AreEqual(new[] { "false", "false" }, Run("Probe", "value", GesValue.GesInteger(3)));
    }

    [TestMethod]
    public void AnUnreachableSchemaTypeIsUnknown()
        => Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidTypeConstructor, Failure("on Go(value as :Lonely) { emit Out(value: value) }"));

    [TestMethod]
    public void ASchemaTypeHasNoConstructor()
        => Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidTypeConstructor, Failure("on Go { emit Out(value: :SensorContact(range: 1m, hostile: true)) }"));

    [TestMethod]
    public void AScriptRecordNamedLikeASchemaTypeIsADuplicate()
        => Assert.AreEqual(GesDiagnosticCodes.ValidateDuplicateType, Failure("record :SensorContact as { range: :Number }\non Go { emit Out(value: 1) }"));

    // The validator knows the fields with their types: a predicate over a Quantity field fails as over a script record's.
    [TestMethod]
    public void FieldsAreCheckedAsForScriptRecords()
    {
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidPredicate, Failure("record :Contact as { range: :Quantity(m) }\npredicate far(contact as :Contact) be contact.range", false));
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidPredicate, Failure("predicate far(contact as :SensorContact) be contact.range"));
        Assert.IsNotNull(Compile("predicate hostile(contact as :SensorContact) be contact.hostile"));
    }

    private static GameEventScriptProgram Compile(string script, bool withHandles = true)
    {
        var builder = new GesProgramBuilder();
        if (withHandles) builder.WithHandleTypes(Set.HandleTypes, GesHandleAccess.Unknown);
        return builder.AddScript("module main\n" + script).Compile();
    }

    private static string Failure(string script, bool withHandles = true)
        => Assert.ThrowsExactly<GesCompileException>(() => Compile(script, withHandles)).Diagnostics[0].Code;

    private static List<string> Run(string message, string label, GesValue value)
    {
        var program = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes, GesHandleAccess.Unknown).AddScript(Script).Compile();
        var seen = new List<string>();
        var codes = new List<string>();
        var host = GameEventScriptHost.CreateBuilder().WithRuntimeObserver(new Errors(codes)).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), new SeenHandler(seen));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create(message, [new(label, value)])));
        host.RunToCompletion();
        Assert.IsEmpty(codes, string.Join("|", codes));
        return seen;
    }

    private sealed class Errors(List<string> codes) : IGesRuntimeObserver
    {
        public void RuntimeError(GesDiagnostic diagnostic) => codes.Add(diagnostic.Code);
    }

    private sealed class SeenHandler(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => seen.Add(message.Arguments.GetAsText(0));
    }
}
