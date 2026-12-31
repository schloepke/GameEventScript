// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Views.Model;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/views.gess: models that hold type values, handlers, handler
// sets and values whose type another field decides, read from documents that write them as bare names.
[TestClass]
public sealed class GesViewsGeneratedCodeTests
{
    private static GesSchemaSet Set()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "views.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("views.gess", File.ReadAllText(fixture)));
    }

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space) => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true, Documents = true };

    private static GesMessageSignature Signature(string name, params string[] labels) => GesMessageSignature.Create(name, labels);

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = Set();
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var model = GesSchemaGenerator.ModelRoots(set, "views");
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "ViewsModel.g.cs")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Views.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "ViewsModel.swift")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.Swift, "ViewsModel")));
        var typescript = Path.Combine(TestRepositoryPaths.Root, "implementation", "typescript", "Generated", "ViewsModel.ts");
        Assert.AreEqual(File.ReadAllText(typescript), GesSchemaGenerator.GenerateModels(set, model, new GesSchemaGenerateOptions { Language = GesSchemaLanguage.TypeScript }));
    }

    [TestMethod]
    public void OptionalListsStayAbsentUnlessGiven()
    {
        // An absent covering List is not checked against its handler, a present empty one is, so models keep them apart.
        var absent = new Model.UI_Node();
        Assert.IsNull(absent.Arguments);
        Assert.IsNull(absent.ToGesValue().AsMap()!.Get("arguments"));
        Assert.IsNull(Model.UI_Node.FromGesValue(absent.ToGesValue()).Arguments);
        var empty = new Model.UI_Node { Arguments = [] };
        Assert.AreEqual(GesValue.GesList([]), empty.ToGesValue().AsMap()!.Get("arguments"));
        Assert.IsEmpty(Model.UI_Node.FromGesValue(empty.ToGesValue()).Arguments!);
        Assert.AreNotEqual(absent, empty);
        Assert.AreEqual(absent, Model.UI_Node.FromGesValue(absent.ToGesValue()));
        Assert.AreEqual(empty, Model.UI_Node.FromGesValue(empty.ToGesValue()));
        Assert.IsNull(Model.UI_View.FromDocument(ViewDocument.Replace("arguments: [[name: level, value: 50%]]", "")).Body.Arguments);
    }

    private const string ViewDocument = """
        :Schema(:UI_View)
        source: @Generator
        actions: GeneratorActions
        state: [[name: "boost", type: :Boolean, initial: true]]
        body: [
          send: SetLevel(level)
          arguments: [[name: level, value: 50%]]
          children: [[path: level, initial: 20%], [path: boost]]
        ]

        """;

    [TestMethod]
    public void ModelsReadDocumentsWithBareNames()
    {
        var view = Model.UI_View.FromDocument(ViewDocument);
        Assert.AreEqual(GesTypeReference.Parse("@Generator"), view.Source);
        // The printed document writes the values its fields read by name bare and reads back to an equal model.
        Assert.AreEqual(view, Model.UI_View.FromDocument(view.ToDocument()));
        CollectionAssert.AreEqual(new[] { Signature("SetLevel", "level"), Signature("Stop") }, view.Actions!.Value.ToArray());
        Assert.AreEqual(GesTypeReference.Parse(":Boolean"), view.State![0].Type);
        Assert.AreEqual(GesValue.GesBoolean(true), view.State[0].Initial!.Value.ToValue());
        Assert.AreEqual(Signature("SetLevel", "level"), view.Body.Send);
        Assert.AreEqual(GesValue.GesPercentage(0.5), view.Body.Arguments![0].Value.ToValue());
        Assert.AreEqual("level", view.Body.Children![0].Path);
        Assert.AreEqual(GesValue.GesPercentage(0.2), view.Body.Children[0].Initial!.Value.ToValue());
        Assert.IsNull(view.Body.Children[1].Initial);

        var again = Model.UI_View.FromGesValue(view.ToGesValue());
        Assert.AreEqual(view, again);
        Assert.AreEqual(view.GetHashCode(), again.GetHashCode());
        again.Actions = new GesHandlerSet(again.Actions!.Value.Reverse());
        Assert.AreNotEqual(view, again);
    }

    [TestMethod]
    public void DocumentsCheckWhatTheirAnchorsSelect()
    {
        var error = Assert.ThrowsExactly<GesDocumentException>(() => Model.UI_View.FromDocument(ViewDocument.Replace("[path: level, initial: 20%]", "[path: level, initial: true]")));
        Assert.AreEqual(("document.fieldType", 8, 37), (error.Code, error.Line, error.Column));
        error = Assert.ThrowsExactly<GesDocumentException>(() => Model.UI_View.FromDocument(ViewDocument.Replace("arguments: [[name: level, value: 50%]]", "arguments: []")));
        Assert.AreEqual(("document.missingArgument", 7, 14), (error.Code, error.Line, error.Column));
    }

    [TestMethod]
    public void RecordsConvertTypeValuesAndHandlers()
    {
        var binding = new Model.UI_Binding(GesTypeReference.Parse("@Generator"), Signature("Stop"), new GesHandlerSet([Signature("Stop"), Signature("SetLevel", "level")]), new GesDataValue(GesValue.GesInteger(3)));
        var value = binding.ToGesValue();
        Assert.AreEqual(GesValue.GesType(GesTypeReference.Parse("@Generator")), value.AsMap()!.Get("kind"));
        Assert.AreEqual(GesValue.GesHandlerSet([Signature("Stop"), Signature("SetLevel", "level")]), value.AsMap()!.Get("events"));
        Assert.AreEqual(binding, Model.UI_Binding.FromGesValue(value));

        var fields = value.AsMap()!;
        var wrong = GesValue.GesRecord("UI_Binding", ("kind", GesValue.GesText("@Generator")), ("event", fields.Get("event")!.Value), ("events", fields.Get("events")!.Value), ("held", GesValue.GesInteger(3)));
        var error = Assert.ThrowsExactly<GesWireException>(() => Model.UI_Binding.FromGesValue(wrong));
        Assert.AreEqual((GesWireException.TypeMismatch, "kind"), (error.Code, error.Path));

    }

    [TestMethod]
    public void HandlerSetsHoldEachSignatureOnce()
    {
        // Program code that repeats a signature fails where it creates the set, as Dictionary.Add does.
        Assert.ThrowsExactly<ArgumentException>(() => new GesHandlerSet([Signature("Stop"), Signature("Stop")]));
        Assert.IsNull(GesHandlerSet.TryCreate([Signature("Stop"), Signature("Stop")]));
        Assert.AreEqual(1, GesHandlerSet.TryCreate([Signature("Stop")])!.Value.Length);
        var set = new GesHandlerSet([Signature("SetLevel", "level"), Signature("Stop")]);
        Assert.AreEqual(2, set.Length);
        Assert.IsTrue(set.Contains(Signature("Stop")));
        Assert.AreEqual(":HandlerSet(SetLevel(level), Stop())", set.ToString());
        Assert.AreEqual(set, GesHandlerSet.FromValue(set.ToValue()));
        Assert.IsNull(GesHandlerSet.FromValue(GesValue.GesText("Stop")));
        Assert.AreEqual(GesHandlerSet.Empty, new GesHandlerSet([]));
        Assert.AreEqual(GesValue.GesHandlerSet([]), default(GesHandlerSet).ToValue());

        // A document that repeats one reports it instead.
        var error = Assert.ThrowsExactly<GesDocumentException>(() => Model.UI_View.FromDocument(ViewDocument.Replace("actions: GeneratorActions", "actions: :HandlerSet(Stop(), Stop())")));
        Assert.AreEqual(("document.duplicateKey", 3, 30), (error.Code, error.Line, error.Column));
    }

    [TestMethod]
    public void DataValuesHoldNoExternalValues()
    {
        var external = GesValue.GesExternal(new Foreign());
        Assert.ThrowsExactly<ArgumentException>(() => new GesDataValue(GesValue.GesList([external])));
        Assert.IsNull(GesDataValue.FromValue(external));
        Assert.AreEqual(GesDataValue.Nothing, default(GesDataValue));
        Assert.IsTrue(GesDataValue.Nothing.ToValue().IsNothing);
        Assert.AreEqual("3", new GesDataValue(GesValue.GesInteger(3)).ToString());
    }

    private sealed class Foreign : IGesExternalValue
    {
        public GesExternalTypeDefinition Definition { get; } = new("Foreign", [], []);

        public GesValue? GetField(string fieldName) => null;
    }
}
