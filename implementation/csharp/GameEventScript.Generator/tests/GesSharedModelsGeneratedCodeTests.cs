// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Data = GameEventScript.Tests.Generator.Shared.Data;
using View = GameEventScript.Tests.Generator.Shared.View;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/sharedmodels.gess: the data generation uses the models of the
// view generation (`--use-models`), so a shape, a weather, a tag set and a handle are one type in both.
[TestClass]
public sealed class GesSharedModelsGeneratedCodeTests
{
    private const string ViewSpace = "GameEventScript.Tests.Generator.Shared.View";

    private static GesSchemaSet Set()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "sharedmodels.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("sharedmodels.gess", File.ReadAllText(fixture)));
    }

    private static GesSchemaGenerateOptions DataOptions(GesSchemaSet set, GesSchemaLanguage language, string space, string used) => new()
    {
        Language = language,
        Namespace = space,
        Access = GesSchemaAccess.Internal,
        Documents = true,
        UseModels = [new GesSchemaUsedModels(used, GesSchemaGenerator.ModelRoots(set, "view"))]
    };

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = Set();
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var data = GesSchemaGenerator.ModelRoots(set, "data");
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "SharedData.g.cs")),
            GesSchemaGenerator.GenerateModels(set, data, DataOptions(set, GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Shared.Data", ViewSpace)));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "SharedData.swift")),
            GesSchemaGenerator.GenerateModels(set, data, DataOptions(set, GesSchemaLanguage.Swift, "SharedData", "SharedView")));
    }

    [TestMethod]
    public void ReadsADocumentIntoTheModelsOfTheOtherGeneration()
    {
        var entity = Data.Entity.FromDocument(":Schema(:Entity)\nbody: [shape: [name: 'Box', kind: #box, extent: 2m], mass: 5kg]\n"
            + "look: [shape: [name: 'Ball', kind: #sphere, size: 3m, extent: :Vector(x: 1m, y: 2m, z: 3m)]]\nmap: @Map:north\nrain: #snow\n"
            + "shapes: [[name: 'Cone', kind: #box, extent: 1m]]\nfootprint: [length: 4m, width: 2m, cornerRadius: 50cm]\ncourse: #hail\n");

        View.BodyShape shape = entity.Body.Shape;
        View.INamed named = shape;
        Assert.AreEqual("Box", named.Name);
        Assert.AreEqual(View.BodyShape.KindTag.Box, shape.Kind);
        Assert.AreEqual(new View.BodyShape.ExtentAlternative.Quantity(2), shape.Extent);
        Assert.AreEqual(2, shape.Span);
        Assert.AreEqual(new View.BodyShape.ExtentAlternative.Vector(new GesVector(1, 2, 3)), entity.Look.Shape.Extent);
        Assert.AreEqual(new View.Weather { Wind = 2 }, entity.Weather);
        Assert.AreEqual(View.Precipitation.Snow, entity.Rain);
        // The named union is the view generation's type too.
        Assert.AreEqual(new View.Heading.Tag(View.Precipitation.Hail), entity.Course);
        Assert.AreEqual(new View.MapHandle("north"), entity.Map);
        Assert.AreEqual("Cone", entity.Shapes[0].Name);
        // Computed fields of a used part, one reading another, are the other generation's and travel in this one's values.
        View.Footprint footprint = entity.Footprint!;
        Assert.AreEqual(1.5, footprint.InnerHalfLength);
        Assert.AreEqual(Math.Sqrt(2.5) + 0.5, footprint.Reach, 1e-12);

        // A view built from the parts holds them as they are, and both generations' values read each other's parts.
        var view = new View.EntityView(new View.BodyLook(entity.Body.Shape), entity.Weather, entity.Map, entity.Footprint);
        Assert.AreEqual(shape, View.BodyShape.FromGesValue(shape.ToGesValue()));
        Assert.AreEqual(entity, Data.Entity.FromGesValue(entity.ToGesValue()));
        Assert.AreEqual(view, View.EntityView.FromGesValue(view.ToGesValue()));
    }

    [TestMethod]
    public void ReadsADocumentWrittenWithBlocks()
    {
        // The shape's kind is its block word, so a shape may be written as a block: the same records, the same model.
        const string records = ":Schema(:Entity)\nbody: [shape: [name: 'Box', kind: #box, extent: 2m], mass: 5kg]\nlook: [shape: [name: 'Ball', kind: #sphere, extent: 1m]]\n"
            + "map: @Map:north\nrain: #snow\nshapes: [[name: 'Cone', kind: #box, extent: 1m], [name: 'Dot', kind: #sphere, size: 2m, extent: 1m]]\ncourse: #hail\n";
        const string blocks = ":Schema(:Entity)\nbody: [\n  shape: box name: 'Box', extent: 2m\n  mass: 5kg\n]\nlook: [shape: sphere name: 'Ball', extent: 1m]\n"
            + "map: @Map:north\nrain: #snow\nshapes: [\n  box name: 'Cone', extent: 1m\n  sphere name: 'Dot',\n    size: 2m, extent: 1m\n]\ncourse: #hail\n";
        var entity = Data.Entity.FromDocument(blocks);
        Assert.AreEqual(Data.Entity.FromDocument(records), entity);
        Assert.AreEqual(View.BodyShape.KindTag.Sphere, entity.Shapes[1].Kind);
        Assert.AreEqual(2, entity.Shapes[1].Size);

        // After a comma a label continues the block, so the Map's next field becomes a part of the shape.
        var error = Assert.ThrowsExactly<GesDocumentException>(() => Data.Entity.FromDocument(":Schema(:Entity)\nbody: [shape: box name: 'Box', extent: 2m, mass: 5kg]\n"));
        Assert.AreEqual("document.unknownField", error.Code);
        Assert.AreEqual("body.shape.mass", error.Path);
        StringAssert.Contains(error.Message, "'mass' was read as a part of the block 'box' that starts at line 2, column 15");

        // A label the enclosing record does not declare either, such as a typo, and a label of a block in a List, where the
        // comma could not have belonged to a record, get the plain message.
        foreach (var (text, path) in new[]
                 {
                     (":Schema(:Entity)\nbody: [shape: box name: 'Box', extent: 2m, mas: 5kg]\n", "body.shape.mas"),
                     (":Schema(:Entity)\nshapes: [box name: 'Cone', extent: 1m, rain: #snow]\n", "shapes[].rain")
                 })
        {
            var plain = Assert.ThrowsExactly<GesDocumentException>(() => Data.Entity.FromDocument(text));
            Assert.AreEqual("document.unknownField", plain.Code);
            Assert.AreEqual(path, plain.Path);
            Assert.IsFalse(plain.Message.Contains("was read as a part", StringComparison.Ordinal), plain.Message);
        }
    }

    [TestMethod]
    public void PrintsBlocksOnRequest()
    {
        // With blocks, the shapes print as blocks and read back to the same model; without, as Maps.
        var entity = Data.Entity.FromDocument(":Schema(:Entity)\nbody: [\n  shape: box name: 'Box', extent: 2m\n  mass: 5kg\n]\nshapes: [\n  sphere name: 'Dot', size: 2m, extent: 1m\n]\n"
            + "look: [shape: sphere name: 'Ball', extent: 1m]\nmap: @Map:north\nrain: #snow\ncourse: #hail\n");
        var blocks = entity.ToDocument(new GesDocumentFormat { Blocks = true });
        StringAssert.Contains(blocks, "shape: box name: \"Box\"");
        StringAssert.Contains(blocks, "  sphere name: \"Dot\"");
        Assert.AreEqual(entity, Data.Entity.FromDocument(blocks));
        Assert.IsFalse(entity.ToDocument().Contains("box name:", StringComparison.Ordinal));

        // An error of converting the value is located at the part of the block that holds its path.
        var document = GesSchemaDocument.Read(Set(), ":Schema(:Entity)\nbody: [\n  shape: box name: 'Box', extent: 2m\n  mass: 5kg\n]\nmap: @Map:north\nrain: #snow\ncourse: #hail\nlook: [shape: sphere name: 'Ball', extent: 1m]\nshapes: []\n", ["Entity"]);
        var located = document.Locate(new GesWireException(GesWireException.OutOfRange, "body.shape.extent"));
        Assert.AreEqual((3, 35), (located.Line, located.Column));

        // Printing rejects a key the schema declares no field for, whose text reading would reject.
        var extra = GesValue.ParseLiteral(":Record(\"Entity\", [rain: #snow, course: #hail, extra: 1])");
        var rejected = Assert.ThrowsExactly<ArgumentException>(() => GesSchemaDocument.Print(Set(), extra));
        StringAssert.Contains(rejected.Message, "extra");
    }

    [TestMethod]
    public void PrintingLeavesOutComputedFields()
    {
        // A value with computed fields, as decoding or an internal store's state gives it, prints its stored fields only, at
        // the root and in nested records, Lists and blocks, so that the text reads back.
        var entity = Data.Entity.FromDocument(":Schema(:Entity)\nbody: [shape: [name: 'Box', kind: #box, extent: 2m], mass: 5kg]\n"
            + "look: [shape: [name: 'Ball', kind: #sphere, extent: 1m]]\nmap: @Map:north\nrain: #snow\nshapes: [[name: 'Cone', kind: #box, extent: 1m]]\n"
            + "footprint: [length: 4m, width: 2m, cornerRadius: 50cm]\ncourse: #hail\n");
        var value = entity.ToGesValue();
        var footprint = value.AsMap()!.Get("footprint")!.Value.AsMap()!;
        Assert.IsNotNull(footprint.Get("reach"));
        foreach (var blocks in new[] { false, true })
        {
            var format = new GesDocumentFormat { Blocks = blocks };
            var printed = GesSchemaDocument.Print(Set(), value, format);
            Assert.AreEqual(entity.ToDocument(format), printed);
            Assert.IsFalse(printed.Contains("span", StringComparison.Ordinal), printed);
            Assert.IsFalse(printed.Contains("reach", StringComparison.Ordinal), printed);
            Assert.AreEqual(entity, Data.Entity.FromDocument(printed));
        }

        // A key that is neither a stored nor a computed field is still rejected.
        var extra = GesValue.ParseLiteral(":Record(\"Entity\", [rain: #snow, course: #hail, span: 1m])");
        StringAssert.Contains(Assert.ThrowsExactly<ArgumentException>(() => GesSchemaDocument.Print(Set(), extra)).Message, "span");
    }

    [TestMethod]
    public void KeepsWhatTheOtherGenerationLaysOutDifferently()
    {
        // The data generation's projection converts from the body, which the view generation does not reach, so each declares
        // its own; the body and the root stay with their generation.
        Assert.AreNotEqual(typeof(View.BodyLook), typeof(Data.BodyLook));
        Assert.AreEqual(typeof(View.BodyShape), typeof(Data.BodyLook).GetProperty("Shape")!.PropertyType);
        Assert.IsNull(typeof(Data.Entity).Assembly.GetType("GameEventScript.Tests.Generator.Shared.Data.BodyShape"));
        Assert.IsNull(typeof(Data.Entity).Assembly.GetType("GameEventScript.Tests.Generator.Shared.Data.Weather"));
        Assert.IsNotNull(typeof(Data.Entity).Assembly.GetType("GameEventScript.Tests.Generator.Shared.Data.Body"));
    }

    [TestMethod]
    public void RejectsWhatCannotShare()
    {
        var set = Set();
        var data = GesSchemaGenerator.ModelRoots(set, "data");
        var bound = DataOptions(set, GesSchemaLanguage.CSharp, "Data", "View");
        bound.Bindings = true;
        Assert.AreEqual("generate.usage", Assert.Throws<GesGeneratorException>(() => GesSchemaGenerator.GenerateModels(set, data, bound)).Code);
        var same = DataOptions(set, GesSchemaLanguage.CSharp, "Data", "Data");
        Assert.AreEqual("generate.nameCollision", Assert.Throws<GesGeneratorException>(() => GesSchemaGenerator.GenerateModels(set, data, same)).Code);
        var rootless = DataOptions(set, GesSchemaLanguage.CSharp, "Data", "View");
        rootless.UseModels = [new GesSchemaUsedModels("View", [])];
        Assert.AreEqual("generate.usage", Assert.Throws<GesGeneratorException>(() => GesSchemaGenerator.GenerateModels(set, data, rootless)).Code);
        var wire = new GesSchemaGenerateOptions { UseModels = [new GesSchemaUsedModels("View", ["EntityView"])] };
        Assert.AreEqual("generate.usage", Assert.Throws<GesGeneratorException>(() => GesSchemaGenerator.Generate(set, ["Weather"], new GesSchemaParameters(), wire)).Code);
        // A Swift type of the generation named like the first component of the used namespace would hide it.
        var hidden = DataOptions(set, GesSchemaLanguage.Swift, "Data", "Body.Models");
        Assert.AreEqual("generate.nameCollision", Assert.Throws<GesGeneratorException>(() => GesSchemaGenerator.GenerateModels(set, data, hidden)).Code);
    }

    [TestMethod]
    public void SharesOnlyWhatTheOtherGenerationReaches()
    {
        var set = Set();
        var data = GesSchemaGenerator.ModelRoots(set, "data");
        var weather = DataOptions(set, GesSchemaLanguage.CSharp, "Data", "View");
        weather.UseModels = [new GesSchemaUsedModels("View", ["Weather"])];
        var code = GesSchemaGenerator.GenerateModels(set, data, weather);
        StringAssert.Contains(code, "Uses the models in 'View' for :Heading, :Precipitation, :Weather.");
        StringAssert.Contains(code, "public global::View.Weather Weather { get; set; }");
        StringAssert.Contains(code, "internal sealed class BodyShape");
        Assert.DoesNotContain("enum Precipitation", code);
        Assert.DoesNotContain("class Heading", code);
    }

    [TestMethod]
    public void SeveralUsedGenerationsShareInTheirOrder()
    {
        // conformance/fixtures/SchemaGeneration/sharedchain.gess: each part comes from the first used generation that declares it.
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "sharedchain.gess");
        var set = GesSchemaSet.Parse(new GesSchemaSource("sharedchain.gess", File.ReadAllText(fixture)));
        var view = new GesSchemaUsedModels("View", GesSchemaGenerator.ModelRoots(set, "view"));
        var data = new GesSchemaUsedModels("Data", GesSchemaGenerator.ModelRoots(set, "data"));
        var events = GesSchemaGenerator.ModelRoots(set, "events");
        var ordered = GesSchemaGenerator.GenerateModels(set, events, new GesSchemaGenerateOptions { Namespace = "Events", UseModels = [view, data] });
        StringAssert.Contains(ordered, "//     Uses the models in 'View' for :Marker, :Mood, :Pose.\n//     Uses the models in 'Data' for :Crate, :Depot, :Stock.\n");
        StringAssert.Contains(ordered, "public global::Data.Crate Crate { get; set; }");
        StringAssert.Contains(ordered, "public global::View.Pose Pose { get; set; }");
        var reversed = GesSchemaGenerator.GenerateModels(set, events, new GesSchemaGenerateOptions { Namespace = "Events", UseModels = [data, view] });
        StringAssert.Contains(reversed, "//     Uses the models in 'Data' for :Crate, :Depot, :Mood, :Pose, :Stock.\n//     Uses the models in 'View' for :Marker.\n");
        var twice = new GesSchemaGenerateOptions { Namespace = "Events", UseModels = [view, new GesSchemaUsedModels("View", data.Roots)] };
        Assert.AreEqual("generate.usage", Assert.Throws<GesGeneratorException>(() => GesSchemaGenerator.GenerateModels(set, events, twice)).Code);
    }
}
