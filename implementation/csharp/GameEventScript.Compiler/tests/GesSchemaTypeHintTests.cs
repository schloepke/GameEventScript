// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Tests.Native.Compiler;

// The schema types in scripts (specs/Schemas.md#schema-types-in-scripts) are covered by the Conformance suites
// compile.schema-types and runtime.schema-types; these tests cover what one schema set cannot declare there: several
// schema sets, an external type catalog and a filtered list of handle types.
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

    // A field of a handle type the program does not declare reads as unknown, so its meta members are not checked.
    [TestMethod]
    public void AFieldOfAnUndeclaredHandleTypeIsUnknown()
    {
        var shipsOnly = Set.HandleTypes.Where(type => type.Name != "Pilot");
        var builder = new GesProgramBuilder().WithHandleTypes(shipsOnly, GesHandleAccess.Unknown);
        Assert.IsNotNull(builder.AddScript("module main\non Go(escort as :Escort) { emit Out(value: escort.pilot.@id) }").Compile());
    }

    // A catalog type named like a reachable schema type is a duplicate, as a script record is.
    [TestMethod]
    public void ACatalogTypeNamedLikeASchemaTypeIsADuplicate()
    {
        var catalog = new GesDeclaredExternalTypeCatalog([new GesExternalTypeDefinition("SensorContact", [new GesExternalTypeFieldDefinition("x", "Number")], [])]);
        var builder = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes, GesHandleAccess.Unknown).WithExternalTypeCatalog(catalog);
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.AddScript(Script).Compile());
        Assert.AreEqual(GesDiagnosticCodes.ValidateDuplicateType, error.Diagnostics[0].Code);
    }

    // Two schema sets may share a schema type only with the same fields, whatever their rules and List bounds; the diagnostic names the
    // handle types through which each declaration was reached.
    [TestMethod]
    public void SchemaSetsDeclaringATypeDifferentlyConflict()
    {
        var other = Buoys("schema :SensorContact as { hostile: :Boolean }");
        var builder = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes, GesHandleAccess.Unknown).WithHandleTypes(other.HandleTypes, GesHandleAccess.Unknown);
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.AddScript(Script).Compile());
        Assert.HasCount(1, error.Diagnostics);
        Assert.AreEqual(GesDiagnosticCodes.ValidateDuplicateType, error.Diagnostics[0].Code);
        Assert.AreEqual("SensorContact", error.Diagnostics[0].Symbol);
        StringAssert.Contains(error.Diagnostics[0].Message, "'@Buoy'");
        StringAssert.Contains(error.Diagnostics[0].Message, "'@Ship'");
        var same = Buoys("schema :SensorContact as { range: :Quantity(m) between 0m and 50m step 1m, hostile: :Boolean }");
        Assert.IsNotNull(new GesProgramBuilder().WithHandleTypes(Set.HandleTypes).WithHandleTypes(same.HandleTypes).AddScript(Script).Compile());
        Assert.IsNotNull(new GesProgramBuilder().WithHandleTypes(Set.HandleTypes).WithHandleTypes(Towers.HandleTypes).AddScript(Script).Compile());
    }

    // A store record field of a schema type counts its fields in `[:entryBytes]`, each List at the largest bound of the schema sets; the
    // towers' `max 4` is visited first, the ships' `max 8` wins.
    [TestMethod]
    public void EntryBytesCountASchemaTypeFieldAtItsLargestListBound()
    {
        static long EntryBytes(params GesSchemaSet[] sets)
        {
            var builder = new GesProgramBuilder();
            foreach (var set in sets) builder.WithHandleTypes(set.HandleTypes);
            return builder.AddScript(SlotScript).Compile().EntryBytesOf("Slot");
        }

        var ships = EntryBytes(Set);
        Assert.IsGreaterThan(EntryBytes(Towers), ships);
        Assert.AreEqual(ships, EntryBytes(Set, Towers));
    }

    // The store type hash covers the fields of a schema type a stored record names, as of a nested script record, so
    // Programs compiled against schema sets that order a type's fields differently cannot share a store.
    [TestMethod]
    public void TheStoreTypeHashCoversSchemaTypeFields()
    {
        static ulong Hash(GesSchemaSet set)
        {
            var program = new GesProgramBuilder().WithHandleTypes(set.HandleTypes).AddScript(SlotScript).Compile();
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
        var builder = new GesProgramBuilder().WithHandleTypes(set.HandleTypes).AddScript(SlotScript);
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
        var builder = new GesProgramBuilder().WithHandleTypes(set.HandleTypes).AddScript(SlotScript);
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.Compile());
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidHandleDeclaration, error.Diagnostics[0].Code);
    }

    private const string SlotScript = "module main\nrecord :Slot as { radar: :Radar }\nhandle @Slot of :Slot with id :Number integer between 0 and 9\non Go { emit Out(entry: @Slot[:entryBytes]) }";

    private static readonly GesSchemaSet Towers = GesSchemaSet.Parse([new GesSchemaSource("towers.gess", """
        schema :SensorContact as { range: :Quantity(m) between 0m and 50m step 1m, hostile: :Boolean }
        schema :Radar as { contacts: :List(:SensorContact) max 4 }
        schema :Tower as { radar: :Radar }
        handle @Tower of :Tower with id :Number integer between 0 and 65535
        """)]);

    private static GesSchemaSet Buoys(string contact) => GesSchemaSet.Parse([new GesSchemaSource("buoys.gess", contact + """

        schema :Buoy as { contact: :SensorContact }
        handle @Buoy of :Buoy with id :Number integer between 0 and 65535
        """)]);
}
