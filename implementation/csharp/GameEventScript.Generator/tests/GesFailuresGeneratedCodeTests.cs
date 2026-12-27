// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Failures.Model;
using Wire = GameEventScript.Tests.Generator.Failures.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/failures.gess: failures in wire records, where one with details
// is a record of its tag and its details, and in models, which hold a tag or a GesModelFailure.
[TestClass]
public sealed class GesFailuresGeneratedCodeTests
{
    private static GesSchemaSet Set()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "failures.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("failures.gess", File.ReadAllText(fixture)));
    }

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space, bool model) => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true, Bindings = model, Documents = model };

    private static string Generated(string name) => File.ReadAllText(Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated", name));

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = Set();
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var wire = GesSchemaGenerator.WireRoots(set, "failures");
        var model = GesSchemaGenerator.ModelRoots(set, "failures");
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(Generated("FailuresWire.g.cs"), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Failures.Wire", false)));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "FailuresWire.swift")), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.Swift, "FailuresWire", false)));
        Assert.AreEqual(Generated("FailuresModel.g.cs"), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Failures.Model", true)));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "FailuresModel.swift")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.Swift, "FailuresModel", true)));
        // TypeScript wire code converts no GES values; its models always do.
        var typescript = Path.Combine(TestRepositoryPaths.Root, "implementation", "typescript", "Generated");
        var plain = new GesSchemaGenerateOptions { Language = GesSchemaLanguage.TypeScript };
        Assert.AreEqual(File.ReadAllText(Path.Combine(typescript, "FailuresWire.ts")), GesSchemaGenerator.Generate(set, wire, parameters, plain));
        Assert.AreEqual(File.ReadAllText(Path.Combine(typescript, "FailuresModel.ts")), GesSchemaGenerator.GenerateModels(set, model, plain));
    }

    // The bytes of Order with a best, which the Swift and TypeScript tests read and write too.
    private const string Bytes = "077b427217c6c63603cb363200";

    private static Wire.Order Order()
    {
        var order = new Wire.Order
        {
            Id = 7,
            Target = Wire.Order.TargetAlternative.Failure,
            TargetFailure = Wire.Order.TargetFailureTag.Gone,
            Path = Wire.Order.PathAlternative.Failure,
            Price = Wire.Order.PriceAlternative.Failure,
            PriceFailure = new Wire.Order.PriceFailureReason { Tag = Wire.Order.PriceFailureReason.TagTag.TooExpensive, DetailsOptional = new Wire.Lack { Missing = 12 } },
            Wish = Wire.Order.WishAlternative.Failure,
            WishFailure = Wire.Order.WishFailureTag.Late,
            Quote = Wire.Order.QuoteAlternative.Failure,
            QuoteFailure = new Wire.Order.QuoteFailureReason { Tag = Wire.Order.QuoteFailureReason.TagTag.Sold },
            Speed = Wire.Order.SpeedAlternative.Quantity,
            SpeedQuantity = 2.5
        };
        order.PathFailure.Tag = Wire.Order.PathFailureReason.TagTag.TooFar;
        order.PathFailure.HasDetails = true;
        order.PathFailure.Details.Cell = 9;
        order.PathFailure.Details.HasNote = true;
        order.PathFailure.Details.Note = "wall";
        order.Steps.Add(new Wire.Order.StepsItem { Value = Wire.Order.StepsItem.ValueAlternative.Boolean, ValueBoolean = true });
        order.Steps.Add(new Wire.Order.StepsItem { Value = Wire.Order.StepsItem.ValueAlternative.Failure });
        return order;
    }

    [TestMethod]
    public void FailuresRoundTripThroughBytesAndValues()
    {
        var order = Order();
        order.HasBest = true;
        order.Best = Wire.Order.BestAlternative.Failure;
        var bytes = order.ToBytes();
        Assert.AreEqual(Bytes, Convert.ToHexString(bytes).ToLowerInvariant());
        var read = new Wire.Order();
        read.Read(bytes);
        Assert.IsTrue(read.WireEquals(order));
        Assert.AreEqual(Wire.Order.PathFailureReason.TagTag.TooFar, read.PathFailure.Tag);
        Assert.AreEqual("wall", read.PathFailure.Details.Note);
        Assert.AreEqual(12, read.PriceFailure.DetailsOptional!.Value.Missing);
        Assert.IsNull(read.QuoteFailure.DetailsOptional);

        var value = read.ToGesValue();
        var fields = value.AsMap()!;
        var target = fields.Get("target")!.Value;
        Assert.IsTrue(target.IsNothing);
        Assert.AreEqual("gone", target.FailureTag);
        var path = fields.Get("path")!.Value;
        Assert.AreEqual(("tooFar", 9L), (path.FailureTag, path.FailureDetails.AsMap()!.Get("cell")!.Value.AsInteger()));
        Assert.AreEqual("late", fields.Get("wish")!.Value.FailureTag);
        Assert.AreEqual("closed", fields.Get("best")!.Value.FailureTag);
        var copy = new Wire.Order();
        copy.ReadGesValue(value);
        CollectionAssert.AreEqual(bytes, copy.ToBytes());

        // The model converts the value the same way, and gives an equal one, lazily and at once.
        var model = Model.Order.FromGesValue(value);
        Assert.AreEqual(new Model.Order.TargetAlternative.Failure(Model.Order.TargetFailureTag.Gone), model.Target);
        Assert.AreEqual(new Model.Order.PathAlternative.Failure(Model.Order.PathFailureTag.TooFar, new Model.Obstacle(9, "wall")), model.Path);
        Assert.AreEqual(Model.Order.WishTag.Late, model.Wish);
        Assert.AreEqual(new Model.Order.StepsItemAlternative.Failure(Model.Order.StepsItemFailureTag.Blocked), model.Steps[1]);
        Assert.AreEqual(new Model.Quote.Failure(Model.Quote.FailureTag.Sold), model.Quote);
        Assert.AreEqual(new Model.Quote.Failure(Model.Quote.FailureTag.Closed), model.Best);
        Assert.AreEqual(value.ToJson(), model.ToGesValue().ToJson());
        Assert.AreEqual(value.ToJson(), model.ToStoredValue().ToJson());
        Assert.AreEqual(model, Model.Order.FromGesValue(model.ToGesValue()));
    }

    [TestMethod]
    public void AReasonDistinguishesRecordsAndModels()
    {
        var first = Order();
        var second = Order();
        second.TargetFailure = Wire.Order.TargetFailureTag.Unseen;
        Assert.IsFalse(first.WireEquals(second));
        var details = Order();
        details.PriceFailure = new Wire.Order.PriceFailureReason { Tag = Wire.Order.PriceFailureReason.TagTag.TooExpensive, DetailsOptional = new Wire.Lack { Missing = 13 } };
        Assert.IsFalse(first.WireEquals(details));
        Assert.AreNotEqual(Model.Order.FromGesValue(first.ToGesValue()), Model.Order.FromGesValue(second.ToGesValue()));
        Assert.AreNotEqual(Model.Order.FromGesValue(first.ToGesValue()), Model.Order.FromGesValue(details.ToGesValue()));
        var failure = new GesModelFailure<Model.Order.PriceFailureTag, Model.Lack?>(Model.Order.PriceFailureTag.TooExpensive, new Model.Lack(1));
        Assert.IsTrue(failure == new GesModelFailure<Model.Order.PriceFailureTag, Model.Lack?>(Model.Order.PriceFailureTag.TooExpensive, new Model.Lack(1)));
        Assert.IsTrue(failure != new GesModelFailure<Model.Order.PriceFailureTag, Model.Lack?>(Model.Order.PriceFailureTag.TooExpensive));
    }

    [TestMethod]
    public void DeltasChangeTheTagAndTheDetails()
    {
        var baseline = Order();
        var changes = new Action<Wire.Order>[]
        {
            next => next.TargetFailure = Wire.Order.TargetFailureTag.Unseen,
            next => next.PathFailure.Tag = Wire.Order.PathFailureReason.TagTag.Blocked,
            next => next.PathFailure.Details.Cell = 10,
            next => next.PathFailure.HasDetails = false,
            next => next.Path = Wire.Order.PathAlternative.Nothing,
            next => next.PriceFailure = new Wire.Order.PriceFailureReason { Tag = Wire.Order.PriceFailureReason.TagTag.TooExpensive },
            next => next.Wish = Wire.Order.WishAlternative.Nothing,
            next => next.Steps[1].ValueFailure.HasDetails = true,
            next => { next.Quote = Wire.Order.QuoteAlternative.Number; next.QuoteNumber = 4; },
            next => { next.HasBest = true; next.Best = Wire.Order.BestAlternative.Failure; }
        };
        var bound = Set().Schema("Order").Bind();
        foreach (var change in changes)
        {
            var next = Order();
            change(next);
            var delta = next.ToDeltaBytes(baseline);
            var read = new Wire.Order();
            read.ReadDelta(delta, baseline);
            Assert.IsTrue(read.WireEquals(next));
            // The generated delta is that of the schema.
            var buffer = new byte[256];
            var length = GesSchemaDelta.Encode(bound, next.ToBytes(), baseline.ToBytes(), buffer);
            CollectionAssert.AreEqual(buffer[..length], delta);
        }
    }

    [TestMethod]
    public void MessagesCarryAFailure()
    {
        var answered = new Model.Answered(3, new Model.Answered.ResultAlternative.Failure(Model.Answered.ResultFailureTag.Refused, new Model.Obstacle(1, null)));
        var message = answered.ToMessage();
        Assert.AreEqual("refused", message.Arguments[1].FailureTag);
        Assert.AreEqual(answered, Model.Answered.FromMessage(message));
        var wire = new Wire.Answered();
        wire.ReadMessage(message);
        Assert.AreEqual(Wire.Answered.ResultFailureReason.TagTag.Refused, wire.ResultFailure.Tag);
        Assert.AreEqual(answered, Model.Answered.FromMessage(wire.ToMessage()));
        var plain = Model.Answered.FromMessage(new Model.Answered(3, new Model.Answered.ResultAlternative.Lack(new Model.Lack(2))).ToMessage());
        Assert.AreEqual(new Model.Answered.ResultAlternative.Lack(new Model.Lack(2)), plain.Result);
    }

    [TestMethod]
    public void OtherReasonsAreRefused()
    {
        var fields = Order().ToGesValue().AsMap()!;
        GesValue With(string name, GesValue value) => GesValue.GesRecord("Order", fields.Select(entry => (entry.Key, entry.Key == name ? value : entry.Value)).ToArray());
        foreach (var value in new[] { GesValue.Failure("lost"), GesValue.Failure("gone", GesValue.GesMap([new("cell", GesValue.GesInteger(1))])), GesValue.GesNothing() })
            Assert.ThrowsExactly<GesWireException>(() => Model.Order.FromGesValue(With("target", value)));
        Assert.IsNull(Model.Order.FromGesValue(With("path", GesValue.GesNothing())).Path);
        // A closed tag set without details refuses the tag at its place.
        var unknown = Assert.ThrowsExactly<GesWireException>(() => new Wire.Order().ReadGesValue(With("target", GesValue.Failure("lost"))));
        Assert.AreEqual((GesWireException.UnknownTag, "target:Failure"), (unknown.Code, unknown.Path));
    }

    private const string RemarkDocument = """
        :Schema(:Remark)
        cause: :Failure(#blocked, [cell: 3])
        text: :Failure(#anything)

        """;

    [TestMethod]
    public void ModelsReadTheirDocuments()
    {
        var remark = Model.Remark.FromDocument(RemarkDocument);
        Assert.AreEqual(new Model.Remark.TextAlternative.Failure("anything"), remark.Text);
        Assert.AreEqual(new GesModelFailure<string, Model.Obstacle?>("blocked", new Model.Obstacle(3, null)), remark.Cause);
        Assert.AreEqual(RemarkDocument, remark.ToDocument());
        var details = Assert.ThrowsExactly<GesDocumentException>(() => Model.Remark.FromDocument(RemarkDocument.Replace("#anything", "#anything, [cell: 1]")));
        Assert.AreEqual(("document.fieldType", 3), (details.Code, details.Line));
    }
}
