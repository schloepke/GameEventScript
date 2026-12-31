// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using static GameEventScript.Api.GameEventScriptMessage;

namespace GameEventScript.Tests.Native.Runtime;

// The C# details of external declarations and of the check of external types, whose rules the shared corpus owns
// (api/schema-externals.md): the default interface member, thrown exceptions, that neither a load nor a call reads the list, and
// the geometry types, which only GES's own sources declare.
[TestClass]
public sealed class GesExternalTypeCheckTests
{
    private static readonly GesSchemaSet Schemas = GesSchemaSet.Parse("external :Arc as {\n  size: :Number\n  constructor (size)\n  constructor ()\n}\nexternal :Mark as { size: :Number }");

    private const string Geometry = "module ges.geometry\n"
        + "external :Box as {\n  lower: :Point(unit)\n  upper: :Point(unit)\n  center: :Point(unit)\n  size: :Vector(unit)\n  constructor (lower, upper)\n  constructor (center, size)\n}\n"
        + "external :Poly as { points: :List(:Point(unit)), constructor (points) }\n"
        + "external :Disc as {\n  center: :Point(unit)\n  radius: :Quantity(unit) | :Number\n  constructor (center, radius)\n  constructor (radius)\n}\n";

    [TestMethod]
    public void ARegistryWithoutTheListIsCheckedForConstructorsOnly()
    {
        IGesExternalTypeRegistry registry = new HandwrittenRegistry();
        foreach (var checkedRegistry in new[] { registry, GesGeometryLibrary.ExternalTypes(registry) })
        {
            Assert.IsNull(checkedRegistry.Types);
            var issue = Schemas.CheckExternalTypes(checkedRegistry).Single();
            Assert.AreEqual(GesExternalTypeIssueKind.Missing, issue.Kind);
            Assert.AreEqual("Arc", issue.TypeName);
            Assert.AreEqual("", issue.FieldName);
            Assert.AreSame(Schemas.ExternalTypes[0].Constructors[1].Reference, issue.Constructor);
        }

        Assert.IsEmpty(GesGeometryLibrary.ExternalTypes().Types!);
        Assert.AreEqual("", default(GesExternalTypeIssue).FieldName);
    }

    [TestMethod]
    public void NullArgumentsAndRegistryFailuresAreThrown()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => Schemas.CheckExternalTypes(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => Schemas.CheckExternalTypes(new HandwrittenRegistry(), null!));
        Assert.ThrowsExactly<ArgumentException>(() => Schemas.CheckExternalTypes(new HandwrittenRegistry(), "Arc", null!));
        Assert.ThrowsExactly<NotSupportedException>(() => Schemas.CheckExternalTypes(new UnlistableRegistry()));
    }

    [TestMethod]
    public void NeitherALoadNorACallReadsTheList()
    {
        var program = new GesProgramBuilder().WithSchemas(GesSchemaSet.Parse("external :Arc as {\n  size: :Number\n  constructor (size)\n}")).WithImports(":Arc").AddScript("on Start() { emit Done(value: :Arc(size: 7)) }").Compile();
        var host = GameEventScriptHost.CreateBuilder().WithExternalTypeRegistry(GesGeometryLibrary.ExternalTypes(new UnlistableRegistry())).Build().StartForTest();
        host.Load(program);
        Assert.IsTrue(host.Receive(Create("Start")));
        Assert.AreEqual(GesExecutionState.Completed, host.RunToCompletion().State);
    }

    [TestMethod]
    public void OnlyGesDeclaresTheGeometryTypesAndTheLibraryFitsThem()
    {
        foreach (var name in new[] { "Box", "Poly", "Disc", "Point" })
            Assert.AreEqual("schema.duplicateName", Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaSet.Parse($"external :{name} as {{}}")).Code);
        Assert.AreEqual("schema.duplicateName", Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaSet.ParseBuiltin(new GesSchemaSource("a.gess", "external :Point as {}"))).Code);

        var geometry = GesSchemaSet.ParseBuiltin(new GesSchemaSource("geometry.gess", Geometry));
        CollectionAssert.AreEqual(new[] { "Box", "Poly", "Disc" }, geometry.ExternalTypes.Select(type => type.Name).ToArray());
        Assert.IsTrue(geometry.ExternalTypes.All(type => type.Module == "ges.geometry"));
        Assert.IsEmpty(geometry.CheckExternalTypes(GesGeometryLibrary.ExternalTypes()), "The library resolves the constructors it does not list.");
        Assert.IsEmpty(geometry.CheckExternalTypes(new Listed(GesGeometryLibrary.Types)));
        // What extends the set is a project's source again.
        Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaSet.Extend(geometry, new GesSchemaSource("own.gess", "module ges.geometry\nexternal :Other as {}")));
    }

    [TestMethod]
    public void ExternalTypesChangeNoHashOfASchema()
    {
        const string plain = "schema :Unit as { name: :Text }\nhandle @Unit of :Unit with id :Text max 8\nwire message Hit(by: @Unit)\nnetwork :Game as { client sends Hit reliable }";
        var (without, with) = (GesSchemaSet.Parse(plain), GesSchemaSet.Parse(plain + "\nexternal :Arc as { unit: :Unit, constructor (unit) }"));
        Assert.AreEqual(without.Schemas.Count, with.Schemas.Count);
        Assert.AreEqual(without.Schema(":Unit").Hash, with.Schema(":Unit").Hash);
        Assert.AreEqual(without.HandleType("Unit").Hash, with.HandleType("Unit").Hash);
        Assert.AreEqual(without.Network("Game").Bind().Hash, with.Network("Game").Bind().Hash);
        Assert.AreSame(with.Schema(":Unit"), with.ExternalTypes[0].Fields[0].Alternatives[0].Schema);
    }

    // As written before the list existed: it resolves one constructor.
    private sealed class HandwrittenRegistry : IGesExternalTypeRegistry, IGesExternalTypeConstructor
    {
        internal static readonly GesExternalTypeDefinition Arc = new("Arc", [new GesExternalTypeFieldDefinition("size", "Number")],
            [new GesExternalTypeConstructorDefinition("Arc", [new GesExternalTypeParameterDefinition("size", "Number")])]);

        public GesExternalTypeConstructorDefinition Definition => Arc.Constructors[0];

        public IGesExternalTypeConstructor? Resolve(GesExternalTypeConstructorReference reference) => reference.SignatureId == "Arc(size)" ? this : null;

        public void Invoke(GesExternalTypeConstructorCall call) => call.SetNothing();
    }

    private sealed class UnlistableRegistry : IGesExternalTypeRegistry
    {
        public IReadOnlyList<GesExternalTypeDefinition>? Types => throw new NotSupportedException();

        public IGesExternalTypeConstructor? Resolve(GesExternalTypeConstructorReference reference) => new HandwrittenRegistry().Resolve(reference);
    }

    private sealed class Listed(IReadOnlyList<GesExternalTypeDefinition> types) : IGesExternalTypeRegistry
    {
        public IReadOnlyList<GesExternalTypeDefinition>? Types => types;

        public IGesExternalTypeConstructor? Resolve(GesExternalTypeConstructorReference reference) => GesGeometryLibrary.ExternalTypes().Resolve(reference);
    }
}
