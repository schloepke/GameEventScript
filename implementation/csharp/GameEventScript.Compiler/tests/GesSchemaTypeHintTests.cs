// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Tests.Native.Compiler;

// The schema types in scripts (specs/Schemas.md#schema-types-in-scripts) are covered by the Conformance suites
// compile.schema-types and runtime.schema-types; these tests cover what a case cannot set up there: an
// external type catalog, a set of which some handle types are imported, and store layouts.
[TestClass]
public sealed class GesSchemaTypeHintTests
{
    private const string Schemas = """
        schema :SensorContact as {
          range: :Quantity(m) between 0m and 1000m step 1cm
          hostile: :Boolean
        }
        schema :Radar as { contacts: :List(:SensorContact) max 8 }
        schema :Escort as { leader: @Ship, pilot: @Pilot }
        schema :Ship as { radar: :Radar, escort: :Escort }
        schema :Pilot as { name: :Text }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
        handle @Pilot of :Pilot with id :Number integer between 0 and 65535
        """;

    private const string Script = "module main\non Go { emit Out(value: 1) }";

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("ships.gess", Schemas)]);

    // A field of a handle type the program does not import reads as unknown, so its meta members are not checked.
    [TestMethod]
    public void AFieldOfAHandleTypeThatIsNotImportedIsUnknown()
    {
        var builder = new GesProgramBuilder().WithSchemas(Set).WithImports("@Ship");
        Assert.IsNotNull(builder.AddScript("module main\non Go(escort as :Escort) { emit Out(value: escort.pilot.@id) }").Compile());
    }

    // A catalog type named like a reachable schema type is a duplicate, as a script record is.
    [TestMethod]
    public void ACatalogTypeNamedLikeASchemaTypeIsADuplicate()
    {
        var catalog = new GesDeclaredExternalTypeCatalog([new GesExternalTypeDefinition("SensorContact", [new GesExternalTypeFieldDefinition("x", "Number")], [])]);
        var builder = new GesProgramBuilder().ImportHandles(Set).WithExternalTypeCatalog(catalog);
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.AddScript(Script).Compile());
        Assert.AreEqual(GesDiagnosticCodes.ValidateDuplicateType, error.Diagnostics[0].Code);
    }

    // A store record field of a schema type counts its fields in `[:entryBytes]`, a List at its bound.
    [TestMethod]
    public void EntryBytesCountASchemaTypeFieldAtItsListBound()
    {
        static long EntryBytes(GesSchemaSet set) => new GesProgramBuilder().ImportHandles(set).AddScript(SlotScript).Compile().EntryBytesOf("Slot");

        var smaller = GesSchemaSet.Parse(Schemas.Replace("max 8", "max 4", StringComparison.Ordinal));
        Assert.IsGreaterThan(EntryBytes(smaller), EntryBytes(Set));
    }

    // The store type hash covers the fields of a schema type a stored record names, as of a nested script record, so
    // Programs compiled against schema sets that order a type's fields differently cannot share a store.
    [TestMethod]
    public void TheStoreTypeHashCoversSchemaTypeFields()
    {
        static ulong Hash(GesSchemaSet set)
        {
            var program = new GesProgramBuilder().ImportHandles(set).AddScript(SlotScript).Compile();
            var entry = program.Bindings.Entries.ToArray().First(entry => entry.Kind == GesBinaryBindKind.StoreType && program.StringConstants.Resolve(entry.Name) == "Slot");
            return GesStoreTypeLayout.Read(entry.ArgumentNames).Hash;
        }

        var reordered = GesSchemaSet.Parse([new GesSchemaSource("ships.gess", Schemas.Replace(
            "range: :Quantity(m) between 0m and 1000m step 1cm\n  hostile: :Boolean", "hostile: :Boolean\n  range: :Quantity(m) between 0m and 1000m step 1cm", StringComparison.Ordinal))]);
        Assert.AreNotEqual(Hash(Set), Hash(reordered));
    }

    // A stored record may name a schema type only when the type's fields have a bounded size, as for a script record.
    [TestMethod]
    public void AStoredSchemaTypeNeedsBoundedFields()
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("open.gess", """
            schema :Radar as { contacts: :List(:Boolean) }
            schema :Tower as { radar: :Radar }
            handle @Tower of :Tower with id :Number integer between 0 and 65535
            """)]);
        var builder = new GesProgramBuilder().ImportHandles(set).AddScript(SlotScript);
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile());
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidHandleDeclaration, error.Diagnostics[0].Code);
    }

    // A schema type field without a script type, here a union holding an unbounded List, has no known size and cannot be stored.
    [TestMethod]
    public void AStoredSchemaTypeNeedsScriptTypedFields()
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("union.gess", """
            schema :Radar as { marks: :Number | :List(:Boolean) }
            schema :Tower as { radar: :Radar }
            handle @Tower of :Tower with id :Number integer between 0 and 65535
            """)]);
        var builder = new GesProgramBuilder().ImportHandles(set).AddScript(SlotScript);
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile());
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidHandleDeclaration, error.Diagnostics[0].Code);
    }

    private const string SlotScript = "module main\nrecord :Slot as { radar: :Radar }\nhandle @Slot of :Slot with id :Number integer between 0 and 9\non Go { emit Out(entry: @Slot[:entryBytes]) }";
}
